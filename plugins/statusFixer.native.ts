import { spawn, type ChildProcess } from "child_process";
import { createHash, randomBytes } from "crypto";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "fs";
import { request as httpRequest } from "http";
import { request as httpsRequest } from "https";
import { join } from "path";

import type { IpcMainInvokeEvent } from "electron";

import type { HelperState, HelperStatus } from "./types";

const DEFAULT_PORT = 47823;
const HELPER_NAME = "StatusFixerHelper.exe";

let helper: ChildProcess | null = null;
let helperPort = DEFAULT_PORT;
let ensurePromise: Promise<HelperStatus> | null = null;

function delay(ms: number) {
    return new Promise<void>(resolve => setTimeout(resolve, ms));
}

function dataDirs(): string[] {
    const dirs: string[] = [];
    if (process.env.LOCALAPPDATA) dirs.push(join(process.env.LOCALAPPDATA, "Vencord"));
    if (process.env.APPDATA) dirs.push(join(process.env.APPDATA, "Vencord"));
    return dirs;
}

function helperPaths(): string[] {
    const paths: string[] = [];
    for (const dir of dataDirs()) {
        paths.push(join(dir, "bin", HELPER_NAME));
        paths.push(join(dir, "statusFixer", HELPER_NAME));
    }
    return paths;
}

function findHelper(): string | null {
    for (const path of helperPaths()) {
        try {
            if (existsSync(path)) return path;
        } catch { }
    }
    return null;
}

function readPortFile(): number | null {
    for (const dir of dataDirs()) {
        try {
            const value = readFileSync(join(dir, "statusFixer.port"), "utf8").trim();
            const port = Number.parseInt(value, 10);
            if (Number.isFinite(port) && port > 0 && port < 65536) return port;
        } catch { }
    }
    return null;
}

interface IconCacheEntry {
    url: string;
    time: number;
}

type IconCache = Record<string, IconCacheEntry>;

const ICON_CACHE_TTL = 30 * 24 * 60 * 60 * 1000;
const iconUploads = new Map<string, Promise<string | null>>();
let iconCache: IconCache | null = null;
let iconCacheFile: string | null | undefined;

function iconCachePath(): string | null {
    if (iconCacheFile !== undefined) return iconCacheFile;

    const dir = process.env.APPDATA
        ? join(process.env.APPDATA, "Vencord")
        : process.env.LOCALAPPDATA
            ? join(process.env.LOCALAPPDATA, "Vencord")
            : null;

    if (!dir) {
        iconCacheFile = null;
        return null;
    }

    try {
        mkdirSync(dir, { recursive: true });
    } catch { }

    iconCacheFile = join(dir, "statusFixer-icons.json");
    return iconCacheFile;
}

function loadIconCache(): IconCache {
    if (iconCache) return iconCache;

    const file = iconCachePath();
    if (!file) {
        iconCache = {};
        return iconCache;
    }

    try {
        const parsed = JSON.parse(readFileSync(file, "utf8"));
        iconCache = parsed && typeof parsed === "object" ? parsed as IconCache : {};
    } catch {
        iconCache = {};
    }

    return iconCache;
}

function saveIconCache() {
    const file = iconCachePath();
    if (!file || !iconCache) return;

    try {
        writeFileSync(file, JSON.stringify(iconCache, null, 2), "utf8");
    } catch { }
}

function requestBuffer(port: number, path: string, timeoutMs = 5000): Promise<Buffer> {
    return new Promise((resolve, reject) => {
        const req = httpRequest({
            host: "127.0.0.1",
            port,
            path,
            method: "GET",
            timeout: timeoutMs,
            headers: { Accept: "image/png" }
        }, response => {
            if (!response.statusCode || response.statusCode < 200 || response.statusCode >= 300) {
                response.resume();
                reject(new Error(`HTTP ${response.statusCode ?? 0}`));
                return;
            }

            const chunks: Buffer[] = [];
            response.on("data", chunk => chunks.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk)));
            response.on("end", () => resolve(Buffer.concat(chunks)));
        });

        req.on("timeout", () => req.destroy(new Error("Icon request timed out")));
        req.on("error", reject);
        req.end();
    });
}

function uploadToHost(host: string, data: Buffer, filename: string): Promise<string | null> {
    return new Promise((resolve, reject) => {
        const boundary = "----StatusFixer" + randomBytes(8).toString("hex");
        const head = Buffer.from(
            `--${boundary}\r\n` +
            `Content-Disposition: form-data; name="files[]"; filename="${filename}"\r\n` +
            "Content-Type: image/png\r\n\r\n",
            "utf8"
        );
        const tail = Buffer.from(`\r\n--${boundary}--\r\n`, "utf8");
        const body = Buffer.concat([head, data, tail]);
        const target = new URL(host);

        const req = httpsRequest({
            hostname: target.hostname,
            path: target.pathname + target.search,
            method: "POST",
            timeout: 15000,
            headers: {
                "Content-Type": `multipart/form-data; boundary=${boundary}`,
                "Content-Length": String(body.length),
                "User-Agent": "StatusFixer/1.0"
            }
        }, response => {
            const chunks: Buffer[] = [];
            response.on("data", chunk => chunks.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk)));
            response.on("end", () => {
                const text = Buffer.concat(chunks).toString("utf8");
                if (!response.statusCode || response.statusCode < 200 || response.statusCode >= 300) {
                    reject(new Error(`HTTP ${response.statusCode}: ${text.slice(0, 200)}`));
                    return;
                }

                try {
                    const json = JSON.parse(text);
                    const url = json?.files?.[0]?.url;
                    resolve(typeof url === "string" && /^https:\/\//.test(url) ? url : null);
                } catch (error) {
                    reject(new Error(`Invalid upload response: ${text.slice(0, 200)}`));
                }
            });
        });

        req.on("timeout", () => req.destroy(new Error("Icon upload timed out")));
        req.on("error", reject);
        req.end(body);
    });
}

async function uploadIcon(data: Buffer, hash: string): Promise<string | null> {
    const filename = `statusfixer-${hash.slice(0, 12)}.png`;
    for (const host of ["https://pomf.lain.la/upload.php", "https://pomf2.lain.la/upload.php"]) {
        try {
            const url = await uploadToHost(host, data, filename);
            if (url) return url;
        } catch (error) {
            console.info("[StatusFixer] Icon upload failed:", host, String(error));
        }
    }
    return null;
}

function requestJson(port: number, path: string, method = "GET", timeoutMs = 2500): Promise<any> {
    return new Promise((resolve, reject) => {
        const req = httpRequest({
            host: "127.0.0.1",
            port,
            path,
            method,
            timeout: timeoutMs,
            headers: { Accept: "application/json" }
        }, response => {
            let data = "";
            response.setEncoding("utf8");
            response.on("data", chunk => data += chunk);
            response.on("end", () => {
                if (!response.statusCode || response.statusCode < 200 || response.statusCode >= 300) {
                    reject(new Error(`HTTP ${response.statusCode ?? 0}: ${data.slice(0, 200)}`));
                    return;
                }

                try {
                    resolve(JSON.parse(data));
                } catch (error) {
                    reject(new Error(`Invalid JSON from helper: ${data.slice(0, 200)}`));
                }
            });
        });

        req.on("timeout", () => req.destroy(new Error("Helper request timed out")));
        req.on("error", reject);
        req.end();
    });
}

async function health(port: number): Promise<boolean> {
    try {
        const result = await requestJson(port, "/health", "GET", 800);
        return result?.ok === true;
    } catch {
        return false;
    }
}

async function ensureHelperInner(): Promise<HelperStatus> {
    const candidates: number[] = [];
    for (const port of [readPortFile(), helperPort, DEFAULT_PORT]) {
        if (port && !candidates.includes(port)) candidates.push(port);
    }

    for (const port of candidates) {
        if (await health(port)) {
            helperPort = port;
            return { ok: true, port };
        }
    }

    const exe = findHelper();
    if (!exe) {
        return {
            ok: false,
            error: `StatusFixerHelper.exe was not found. Run Install.bat again (expected in ${helperPaths().join(" or ")}).`
        };
    }

    console.info("[StatusFixer] Starting native helper:", exe);

    let child: ChildProcess;
    try {
        // Keep the helper alive after Discord exits so Discord Web in Chrome
        // can continue to use it. The Startup entry starts it at login too.
        child = spawn(exe, [], {
            windowsHide: true,
            stdio: "ignore",
            detached: true
        });
        child.unref();
    } catch (error) {
        return { ok: false, error: `Could not start StatusFixerHelper.exe: ${String(error)}` };
    }

    helper = child;
    let exitCode: number | null = null;
    let spawnError: string | null = null;

    child.once("exit", (code, signal) => {
        exitCode = code;
        if (helper === child) helper = null;
        console.info("[StatusFixer] Native helper exited:", code, signal);
    });
    child.once("error", error => {
        spawnError = String(error);
        if (helper === child) helper = null;
    });

    for (let attempt = 0; attempt < 60; attempt++) {
        await delay(100);

        if (spawnError) {
            return { ok: false, error: `Could not start StatusFixerHelper.exe: ${spawnError}` };
        }

        const port = readPortFile() ?? DEFAULT_PORT;
        if (await health(port)) {
            helperPort = port;
            return { ok: true, port };
        }

        if (exitCode !== null) {
            return { ok: false, error: `StatusFixerHelper.exe exited with code ${exitCode}. See %LOCALAPPDATA%\\Vencord\\statusFixer.log.` };
        }
    }

    return { ok: false, error: "StatusFixerHelper.exe did not start in time. See %LOCALAPPDATA%\\Vencord\\statusFixer.log." };
}

export async function ensureHelper(_: IpcMainInvokeEvent): Promise<HelperStatus> {
    if (ensurePromise) return ensurePromise;

    ensurePromise = ensureHelperInner()
        .catch(error => ({ ok: false, error: String(error) }))
        .finally(() => {
            ensurePromise = null;
        });

    return ensurePromise;
}

export async function getState(_: IpcMainInvokeEvent, pids: number[]): Promise<HelperState> {
    const uniquePids = Array.from(new Set((pids ?? []).filter(pid => Number.isFinite(pid) && pid > 0)));
    const query = uniquePids.length > 0 ? `?pids=${encodeURIComponent(uniquePids.join(","))}` : "";

    try {
        return await requestJson(helperPort, "/state" + query);
    } catch (error) {
        const status = await ensureHelper(_);
        if (!status.ok) {
            throw new Error(status.error ?? String(error));
        }
        return await requestJson(status.port ?? helperPort, "/state" + query);
    }
}

export async function getIconUrl(_: IpcMainInvokeEvent, pid: number, allowUpload: boolean): Promise<string | null> {
    if (!pid || pid <= 0) return null;

    let icon: Buffer;
    try {
        icon = await requestBuffer(helperPort, `/icon?pid=${pid}`);
    } catch (error) {
        const status = await ensureHelper(_);
        if (!status.ok) return null;

        try {
            icon = await requestBuffer(status.port ?? helperPort, `/icon?pid=${pid}`);
        } catch {
            return null;
        }
    }

    if (!icon || icon.length < 8 || icon.length > 4 * 1024 * 1024) return null;
    if (icon[0] !== 0x89 || icon[1] !== 0x50 || icon[2] !== 0x4E || icon[3] !== 0x47) return null;

    const hash = createHash("sha256").update(icon).digest("hex");
    const cache = loadIconCache();
    const cached = cache[hash];
    const fresh = cached && cached.url && Date.now() - cached.time < ICON_CACHE_TTL;
    if (fresh) return cached.url;
    if (!allowUpload) return cached?.url ?? null;

    const existing = iconUploads.get(hash);
    if (existing) return existing;

    const upload = (async () => {
        const url = await uploadIcon(icon, hash);
        if (url) {
            cache[hash] = { url, time: Date.now() };
            saveIconCache();
            return url;
        }
        return cached?.url ?? null;
    })();

    iconUploads.set(hash, upload);
    try {
        return await upload;
    } finally {
        iconUploads.delete(hash);
    }
}

export async function stopHelper(_: IpcMainInvokeEvent): Promise<void> {
    // The helper is shared with Discord Web in Chrome, so it is intentionally
    // left running when the desktop plugin stops. Use browser\Stop-Helper.bat
    // to stop it manually.
}
