import { spawn, type ChildProcess } from "child_process";
import { createHash, randomBytes } from "crypto";
import { appendFileSync, mkdirSync, readFileSync, statSync, writeFileSync } from "fs";
import { request as httpsRequest } from "https";
import { tmpdir } from "os";
import { join } from "path";
import { createInterface } from "readline";

import type { IpcMainInvokeEvent } from "electron";

import { FOREGROUND_SCRIPT } from "./powershell";
import type { HelperState, HelperStatus } from "./types";

interface IconCacheEntry {
    url: string;
    time: number;
}

type IconCache = Record<string, IconCacheEntry>;

const ICON_CACHE_TTL = 30 * 24 * 60 * 60 * 1000;
const iconUploads = new Map<string, Promise<string | null>>();

let worker: ChildProcess | null = null;
let workerReady: Promise<void> | null = null;
let workerLines: ReturnType<typeof createInterface> | null = null;
let requestChain: Promise<unknown> = Promise.resolve();
let logFile: string | null | undefined;
let lastLoggedForeground = "";

const pending = new Array<{
    resolve(value: string): void;
    reject(error: Error): void;
    timer: ReturnType<typeof setTimeout>;
}>();

let iconCache: IconCache | null = null;
let iconCacheFile: string | null | undefined;

function delay(ms: number) {
    return new Promise<void>(resolve => setTimeout(resolve, ms));
}

function dataDir(): string | null {
    if (process.env.LOCALAPPDATA) return join(process.env.LOCALAPPDATA, "Vencord");
    if (process.env.APPDATA) return join(process.env.APPDATA, "Vencord");
    return null;
}

function log(message: string) {
    if (logFile === undefined) {
        const dir = dataDir();
        if (!dir) {
            logFile = null;
        } else {
            try {
                mkdirSync(dir, { recursive: true });
                logFile = join(dir, "statusFixer-native.log");
            } catch {
                logFile = null;
            }
        }
    }

    if (!logFile) return;

    try {
        try {
            if (statSync(logFile).size > 1024 * 1024) {
                writeFileSync(logFile, "", "utf8");
            }
        } catch { }

        appendFileSync(logFile, `${new Date().toISOString()} ${message}\n`, "utf8");
    } catch { }
}

function scriptPath(): string {
    const dir = dataDir();
    if (dir) {
        try {
            const folder = join(dir, "statusFixer");
            mkdirSync(folder, { recursive: true });
            return join(folder, "foreground.ps1");
        } catch { }
    }

    return join(tmpdir(), "StatusFixer-foreground.ps1");
}

function rejectPending(error: Error) {
    for (const item of pending.splice(0)) {
        clearTimeout(item.timer);
        item.reject(error);
    }
}

function startWorker(): Promise<void> {
    if (worker && !worker.killed) return Promise.resolve();
    if (workerReady) return workerReady;

    workerReady = new Promise<void>((resolve, reject) => {
        try {
            const path = scriptPath();
            writeFileSync(path, FOREGROUND_SCRIPT, "utf8");

            const child = spawn("powershell.exe", [
                "-NoLogo",
                "-NoProfile",
                "-NonInteractive",
                "-ExecutionPolicy", "Bypass",
                "-File", path
            ], {
                windowsHide: true,
                stdio: ["pipe", "pipe", "pipe"]
            });

            worker = child;
            workerLines = createInterface({ input: child.stdout! });

            workerLines.on("line", line => {
                const item = pending.shift();
                if (!item) {
                    if (line && line !== "{}") {
                        log(`unexpected output: ${line.slice(0, 200)}`);
                    }
                    return;
                }
                clearTimeout(item.timer);
                item.resolve(line);
            });

            child.stderr?.on("data", data => {
                const text = String(data).trim();
                if (text) log(`PowerShell: ${text.slice(0, 1000)}`);
            });

            child.once("error", error => {
                if (worker === child) {
                    worker = null;
                    workerReady = null;
                }
                log(`worker failed: ${String(error)}`);
                rejectPending(new Error(`PowerShell worker failed: ${String(error)}`));
                reject(error);
            });

            child.once("exit", (code, signal) => {
                if (worker === child) {
                    worker = null;
                    workerReady = null;
                }
                log(`worker exited: ${code ?? signal ?? "unknown"}`);
                rejectPending(new Error(`PowerShell worker exited: ${code ?? signal ?? "unknown"}`));
            });

            log(`worker started: ${path}`);
            resolve();
        } catch (error) {
            worker = null;
            workerReady = null;
            log(`worker could not start: ${String(error)}`);
            reject(error);
        }
    });

    return workerReady;
}

function request(command: string, timeoutMs = 30000): Promise<string> {
    const run = requestChain.then(async () => {
        await startWorker();
        if (!worker || !worker.stdin) throw new Error("PowerShell worker is not available");

        return new Promise<string>((resolve, reject) => {
            const timer = setTimeout(() => {
                try { worker?.kill(); } catch { }
                reject(new Error("PowerShell worker timeout"));
            }, timeoutMs);

            pending.push({ resolve, reject, timer });
            worker!.stdin!.write(command + "\n");
        });
    });

    requestChain = run.catch(() => { });
    return run;
}

function iconCachePath(): string | null {
    if (iconCacheFile !== undefined) return iconCacheFile;

    const dir = dataDir();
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

export async function ensureHelper(_: IpcMainInvokeEvent): Promise<HelperStatus> {
    try {
        const line = await request("ping", 30000);
        if (line !== '{"ok":true}') throw new Error(`Unexpected readiness response: ${line.slice(0, 120)}`);
        return { ok: true };
    } catch (error) {
        log(`not ready: ${String(error)}`);
        return { ok: false, error: String(error) };
    }
}

export async function getState(_: IpcMainInvokeEvent, pids: number[]): Promise<HelperState> {
    const uniquePids = Array.from(new Set((pids ?? []).filter(pid => Number.isFinite(pid) && pid > 0)));
    const line = await request(`state ${uniquePids.join(",")}`);

    if (!line) throw new Error("Empty response from the PowerShell worker");
    const state = JSON.parse(line) as HelperState;
    if (state.foreground) {
        const signature = `${state.foreground.process}|${state.foreground.pid}`;
        if (signature !== lastLoggedForeground) {
            lastLoggedForeground = signature;
            log(`state: ${state.foreground.process} (${state.foreground.pid})`);
        }
    }
    return state;
}

export async function getIconUrl(_: IpcMainInvokeEvent, pid: number, allowUpload: boolean): Promise<string | null> {
    if (!pid || pid <= 0) return null;

    const base64 = await request(`icon ${pid}`, 15000);
    if (!base64) return null;

    const icon = Buffer.from(base64, "base64");
    if (icon.length < 8 || icon.length > 4 * 1024 * 1024) return null;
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
    const current = worker;
    worker = null;
    workerReady = null;
    lastLoggedForeground = "";

    rejectPending(new Error("PowerShell worker stopped"));

    if (current && current.exitCode === null) {
        try { current.kill(); } catch { }
        await delay(100);
    }
}
