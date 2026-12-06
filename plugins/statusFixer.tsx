import { definePluginSettings } from "@api/Settings";
import { getUserSettingLazy } from "@api/UserSettings";
import { Button } from "@components/Button";
import { Card } from "@components/Card";
import { Flex } from "@components/Flex";
import { Heading } from "@components/Heading";
import { Paragraph } from "@components/Paragraph";
import { Logger } from "@utils/Logger";
import definePlugin, { OptionType } from "@utils/types";
import { Activity } from "@vencord/discord-types";
import { ActivityType } from "@vencord/discord-types/enums";
import { findStoreLazy } from "@webpack";
import { ApplicationAssetUtils, FluxDispatcher, RunningGameStore, showToast } from "@webpack/common";

import { GENERIC_ICON_URL, initialsIconUrl, knownIconUrl } from "./icons";
import type { ForegroundInfo, HelperState } from "./types";

interface LocalActivityStore {
    getActivities(): Activity[];
    getPrimaryActivity(): Activity | undefined;
    getApplicationActivities(): Record<string, [number | undefined, Activity, unknown]>;
    emitChange(): void;
}

interface NativeHelpers {
    ensureHelper(): Promise<{ ok: boolean; error?: string; }>;
    getState(pids: number[]): Promise<HelperState>;
    getIconUrl(pid: number, allowUpload: boolean): Promise<string | null>;
    stopHelper(): Promise<void>;
}

type RunningGame = NonNullable<ReturnType<typeof RunningGameStore.getVisibleGame>>;

const LocalActivityStore = findStoreLazy("LocalActivityStore") as unknown as LocalActivityStore;
const ShowCurrentGame = getUserSettingLazy<boolean>("status", "showCurrentGame")!;
const logger = new Logger("StatusFixer");

const settings = definePluginSettings({
    pollInterval: {
        type: OptionType.NUMBER,
        description: "How often to check which window is focused (seconds)",
        default: 2,
        min: 1,
        max: 10,
        onChange: () => restartPolling()
    },
    showWindowTitle: {
        type: OptionType.BOOLEAN,
        description: "Show the current window/tab title in the status (can reveal private information)",
        default: false
    },
    hideWhenIdle: {
        type: OptionType.BOOLEAN,
        description: "Clear the status while the computer is idle",
        default: true
    },
    idleMinutes: {
        type: OptionType.NUMBER,
        description: "Idle time before the status is cleared (minutes)",
        default: 10,
        min: 1,
        max: 120
    },
    showDiscord: {
        type: OptionType.BOOLEAN,
        description: "Show \"Discord\" when the Discord window itself is focused",
        default: true
    },
    useAppIcons: {
        type: OptionType.BOOLEAN,
        description: "Show the focused app's icon on the status card",
        default: true
    },
    useExecutableIcons: {
        type: OptionType.BOOLEAN,
        description: "Use the real icon extracted from the app's .exe (recommended). It is uploaded once to pomf2.lain.la so Discord can display it; only the icon is uploaded, never window contents. Disable to use the public icon set instead.",
        default: true
    },
    excludedProcesses: {
        type: OptionType.STRING,
        description: "Process names that should never be shown, one per line (for example explorer.exe)",
        default: "",
        multiline: true
    },
    customNames: {
        type: OptionType.STRING,
        description: "Custom display names, one per line: process.exe=Display Name",
        default: "",
        multiline: true
    },
    debug: {
        type: OptionType.BOOLEAN,
        description: "Log decisions to the Vencord console",
        default: false
    }
});

let nativeHelpers: NativeHelpers | null | undefined;
let pollTimer: ReturnType<typeof setInterval> | null = null;
let pollInFlight = false;
let missingHelperWarningAt = 0;
let pollStarted = false;

let currentState: HelperState | null = null;
let currentForeground: ForegroundInfo | null = null;
let currentGame: RunningGame | null = null;
let currentForegroundSignature = "";
let lastOwnSignature = "";
let excludedCache: { raw: string; values: Set<string>; } | null = null;
let customNameCache: { raw: string; values: Map<string, string>; } | null = null;

const ownActivities = new WeakSet<Activity>();
const iconAssetCache = new Map<string, string | null>();
const iconAssetInFlight = new Map<string, Promise<string | null>>();
const iconUrlCache = new Map<string, { url: string | null; at: number; }>();
const webIconRequests = new Map<string, Promise<string | null>>();
let genericIconAsset: string | null = null;
let genericIconPromise: Promise<string | null> | null = null;

const WEB_HELPER_PORTS = Array.from({ length: 10 }, (_, index) => 47823 + index);
let webHelperPort: number | null = null;
let webHelperLastCheck = 0;

function getNative(): NativeHelpers | null {
    if (IS_WEB) return null;

    if (nativeHelpers === undefined) {
        try {
            nativeHelpers = (VencordNative.pluginHelpers?.StatusFixer as unknown as NativeHelpers) ?? null;
        } catch {
            nativeHelpers = null;
        }
    }

    return nativeHelpers;
}

function webHelperBase(): string | null {
    return webHelperPort ? `http://127.0.0.1:${webHelperPort}` : null;
}

async function webFetch(url: string, timeoutMs: number): Promise<Response> {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);

    try {
        return await fetch(url, {
            cache: "no-store",
            signal: controller.signal
        });
    } finally {
        clearTimeout(timer);
    }
}

async function ensureWebHelper(force = false): Promise<string | null> {
    if (webHelperPort) return webHelperBase();

    const now = Date.now();
    if (!force && now - webHelperLastCheck < 5000) return null;
    webHelperLastCheck = now;

    for (const port of WEB_HELPER_PORTS) {
        try {
            const response = await webFetch(`http://127.0.0.1:${port}/health`, 800);
            if (!response.ok) continue;

            const data = await response.json();
            if (data?.ok === true) {
                webHelperPort = port;
                return webHelperBase();
            }
        } catch { }
    }

    webHelperPort = null;
    return null;
}

async function webJson(path: string, timeoutMs = 3000): Promise<any> {
    const base = await ensureWebHelper();
    if (!base) throw new Error("StatusFixer helper is not running");

    const response = await webFetch(base + path, timeoutMs);
    if (!response.ok) throw new Error(`Helper HTTP ${response.status}`);

    return await response.json();
}

async function getWebState(pids: number[]): Promise<HelperState | null> {
    try {
        const query = pids.length > 0 ? `?pids=${encodeURIComponent(pids.join(","))}` : "";
        return await webJson("/state" + query);
    } catch {
        webHelperPort = null;
        return null;
    }
}

async function getWebIconUrl(pid: number): Promise<string | null> {
    try {
        const data = await webJson(`/icon-url?pid=${pid}`, 20000);
        return typeof data?.url === "string" ? data.url : null;
    } catch {
        webHelperPort = null;
        return null;
    }
}

function splitLines(value: string): string[] {
    return (value ?? "")
        .split(/[\r\n;]+/)
        .map(line => line.trim())
        .filter(Boolean);
}

function excludedValues(): Set<string> {
    const raw = settings.store.excludedProcesses ?? "";
    if (excludedCache?.raw === raw) return excludedCache.values;

    const values = new Set<string>();
    for (const item of splitLines(raw)) {
        values.add(item.toLowerCase());
        values.add(stripExe(item).toLowerCase());
    }

    excludedCache = { raw, values };
    return values;
}

function customNameValues(): Map<string, string> {
    const raw = settings.store.customNames ?? "";
    if (customNameCache?.raw === raw) return customNameCache.values;

    const values = new Map<string, string>();
    for (const line of splitLines(raw)) {
        const index = line.indexOf("=");
        if (index <= 0) continue;
        const key = stripExe(line.slice(0, index).trim()).toLowerCase();
        const value = line.slice(index + 1).trim();
        if (key && value) values.set(key, value);
    }

    customNameCache = { raw, values };
    return values;
}

function stripExe(value: string): string {
    return (value ?? "").replace(/\.exe$/i, "");
}

function samePath(a: string | undefined, b: string | undefined): boolean {
    if (!a || !b) return false;
    return a.replace(/\//g, "\\").toLowerCase() === b.replace(/\//g, "\\").toLowerCase();
}

function normalizeName(value: string | undefined): string {
    return (value ?? "")
        .toLowerCase()
        .replace(/\.exe$/i, "")
        .replace(/\b(microsoft|google|mozilla|the)\b/g, " ")
        .replace(/[^a-z0-9]+/g, " ")
        .replace(/\s+/g, " ")
        .trim();
}

function customName(processName: string): string | undefined {
    return customNameValues().get(stripExe(processName).toLowerCase());
}

function truncate(value: string, length: number): string {
    const text = (value ?? "").trim();
    return text.length > length ? text.slice(0, length - 3) + "..." : text;
}

function currentProcessName(): string {
    return (currentForeground?.process ?? "").toLowerCase();
}

function isIgnored(): boolean {
    const state = currentState;
    const fg = currentForeground;
    if (!state || !fg) return true;

    if (state.locked || fg.isDesktop) return true;

    if (settings.store.hideWhenIdle && state.idleSeconds >= settings.store.idleMinutes * 60) {
        return true;
    }

    const processName = currentProcessName();
    if (!settings.store.showDiscord && processName === "discord.exe") return true;

    const excluded = excludedValues();
    return excluded.has(processName) || excluded.has(stripExe(processName));
}

function withTimeout<T>(promise: Promise<T>, ms: number, fallback: T): Promise<T> {
    return Promise.race([
        promise,
        new Promise<T>(resolve => setTimeout(() => resolve(fallback), ms))
    ]);
}

async function getExternalAsset(url: string): Promise<string | null> {
    if (!url) return null;

    if (iconAssetCache.has(url)) return iconAssetCache.get(url) ?? null;

    const existing = iconAssetInFlight.get(url);
    if (existing) return existing;

    const promise = (async () => {
        try {
            const [asset] = await ApplicationAssetUtils.fetchAssetIds("0", [url]);
            const result = asset || null;
            iconAssetCache.set(url, result);
            return result;
        } catch (error) {
            if (settings.store.debug) logger.warn("Could not resolve icon asset", error);
            iconAssetCache.set(url, null);
            return null;
        } finally {
            iconAssetInFlight.delete(url);
        }
    })();

    iconAssetInFlight.set(url, promise);
    return promise;
}

async function ensureGenericIcon(): Promise<string | null> {
    if (genericIconAsset) return genericIconAsset;

    if (!genericIconPromise) {
        genericIconPromise = getExternalAsset(GENERIC_ICON_URL).then(asset => {
            genericIconAsset = asset;
            return asset;
        });
    }

    return genericIconPromise;
}

function iconCacheKey(fg: ForegroundInfo): string {
    return [fg.pid, fg.path, fg.startTime, fg.process].join("|");
}

async function resolveIconUrl(fg: ForegroundInfo): Promise<string | null> {
    if (settings.store.useExecutableIcons) {
        const key = iconCacheKey(fg);
        const now = Date.now();
        const cached = iconUrlCache.get(key);

        if (cached?.url) return cached.url;

        if (!cached || now - cached.at >= 5 * 60 * 1000) {
            if (IS_WEB) {
                let request = webIconRequests.get(key);
                if (!request) {
                    request = getWebIconUrl(fg.pid);
                    webIconRequests.set(key, request);
                    void request.finally(() => webIconRequests.delete(key));
                }

                const url = await request;
                iconUrlCache.set(key, { url, at: now });
                if (url) return url;
            } else {
                const native = getNative();
                if (native) {
                    try {
                        const url = await native.getIconUrl(fg.pid, true);
                        iconUrlCache.set(key, { url, at: now });
                        if (url) return url;
                    } catch (error) {
                        if (settings.store.debug) logger.warn("Could not upload app icon", error);
                        iconUrlCache.set(key, { url: null, at: now });
                    }
                }
            }
        }
    }

    const known = knownIconUrl(fg.process);
    if (known) return known;

    return initialsIconUrl(fg.name || stripExe(fg.process) || "App");
}

async function attachAppIcon(activity: Activity, fg: ForegroundInfo): Promise<void> {
    if (!settings.store.useAppIcons) return;
    if (currentGame?.id) return;

    try {
        const actual = resolveIconUrl(fg).then(url => url ? getExternalAsset(url) : null);
        let asset = await withTimeout(actual, 3000, null);

        if (!asset) {
            asset = await withTimeout(ensureGenericIcon(), 800, null);
        }

        if (asset) {
            activity.assets = {
                ...(activity.assets ?? {}),
                large_image: asset,
                large_text: activity.name
            };
        }
    } catch (error) {
        if (settings.store.debug) logger.warn("Could not attach app icon", error);
    }
}

function getRpcActivities(): Array<{ pid: number | undefined; activity: Activity; }> {
    try {
        const map = LocalActivityStore.getApplicationActivities();
        const result: Array<{ pid: number | undefined; activity: Activity; }> = [];

        for (const value of Object.values(map)) {
            if (!Array.isArray(value) || !value[1]) continue;
            const pid = typeof value[0] === "number" ? value[0] : undefined;
            result.push({ pid, activity: value[1] });
        }

        return result;
    } catch (error) {
        if (settings.store.debug) logger.warn("Could not read RPC activities", error);
        return [];
    }
}

function findForegroundGame(fg: ForegroundInfo): RunningGame | null {
    try {
        const byPid = RunningGameStore.getGameForPID(fg.pid)
            ?? RunningGameStore.getGameOrTransformedSubgameForPID(fg.pid);
        if (byPid) return byPid;

        if (fg.path) {
            const games = RunningGameStore.getRunningGames();
            const byPath = games.find(game => samePath(game.exePath, fg.path));
            if (byPath) return byPath;
        }
    } catch (error) {
        if (settings.store.debug) logger.warn("Could not read running games", error);
    }

    return null;
}

function sameProcess(pid: number | undefined, fg: ForegroundInfo): boolean {
    if (!pid || pid <= 0) return false;
    if (pid === fg.pid) return true;

    const info = currentState?.processes[String(pid)];
    if (!info) return false;

    if (samePath(info.path, fg.path)) return true;
    if (info.process && fg.process && info.process.toLowerCase() === fg.process.toLowerCase()) return true;
    if (info.parentPid && info.parentPid === fg.pid) return true;

    return false;
}

function nameMatchesForeground(activity: Activity, fg: ForegroundInfo): boolean {
    const activityName = normalizeName(activity.name);
    if (!activityName) return false;

    const candidates = [
        fg.name,
        fg.description,
        stripExe(fg.process),
        customName(fg.process)
    ];

    for (const candidate of candidates) {
        const name = normalizeName(candidate);
        if (!name) continue;
        if (name === activityName) return true;
        if (name.length >= 3 && activityName.includes(name)) return true;
        if (activityName.length >= 3 && name.includes(activityName)) return true;
    }

    return false;
}

function isOwnedByForeground(pid: number | undefined, activity: Activity): boolean {
    const fg = currentForeground;
    if (!fg) return false;

    if (sameProcess(pid, fg)) return true;

    // If we have a live process for the RPC PID and it is a different app,
    // do not fall back to a name match.
    if (pid && pid > 0 && currentState?.processes[String(pid)]) {
        return false;
    }

    return nameMatchesForeground(activity, fg);
}

function visibleGameMatches(game: RunningGame): boolean {
    try {
        const visible = RunningGameStore.getVisibleGame();
        if (!visible) return false;

        if (visible.pid && game.pid && visible.pid === game.pid) return true;
        if (visible.id && game.id && visible.id === game.id) return true;
        if (visible.name && game.name && visible.name === game.name) return true;
        return samePath(visible.exePath, game.exePath);
    } catch {
        return false;
    }
}

function activityMatchesGame(activity: Activity, game: RunningGame): boolean {
    if (activity.application_id && game.id && activity.application_id === game.id) return true;
    if (activity.name && game.name && activity.name === game.name) return true;
    return !!currentForeground && nameMatchesForeground(activity, currentForeground);
}

function foregroundHasOwnPresence(): boolean {
    if (isIgnored()) return false;

    for (const item of getRpcActivities()) {
        if (!item.activity) continue;
        if (ownActivities.has(item.activity)) continue;
        if (isOwnedByForeground(item.pid, item.activity)) return true;
    }

    return !!currentGame && visibleGameMatches(currentGame);
}

function buildOwnActivity(): Activity | null {
    const state = currentState;
    const fg = currentForeground;
    if (!state || !fg || isIgnored()) return null;

    const processName = currentProcessName();
    const game = currentGame;
    const name = game?.name || customName(processName) || fg.name || stripExe(fg.process) || "Unknown app";

    const activity: Activity = {
        application_id: game?.id || "0",
        name: truncate(name, 128),
        type: ActivityType.PLAYING,
        flags: 1 << 0,
        timestamps: {
            start: fg.startTime > 0 ? fg.startTime : Date.now()
        }
    };

    if (!game && settings.store.showWindowTitle) {
        const details = (fg.cleanTitle || "").trim();
        if (details) {
            const normalizedDetails = normalizeName(details);
            const normalizedName = normalizeName(name);
            if (normalizedDetails && normalizedDetails !== normalizedName) {
                activity.details = truncate(details, 128);
            }
        }
    }

    return activity;
}

function notifyForegroundChanged() {
    try {
        LocalActivityStore.emitChange();
    } catch (error) {
        if (settings.store.debug) logger.warn("Could not notify LocalActivityStore", error);
    }
}

function updateRuntime(state: HelperState) {
    const fg = state.foreground;
    currentState = state;
    currentForeground = fg;
    currentGame = fg ? findForegroundGame(fg) : null;

    const foregroundSignature = fg
        ? [fg.pid, fg.path, fg.process, fg.cleanTitle, fg.startTime, fg.isDesktop].join("|")
        : "none";
    const gameSignature = currentGame ? `${currentGame.id ?? ""}:${currentGame.name ?? ""}` : "";
    const processSignature = Object.keys(state.processes)
        .sort()
        .map(key => `${key}:${state.processes[key].process}:${state.processes[key].parentPid}`)
        .join(",");

    const signature = [foregroundSignature, gameSignature, processSignature, state.locked ? 1 : 0].join("|");
    if (signature === currentForegroundSignature) return;

    currentForegroundSignature = signature;
    notifyForegroundChanged();
}

function setOwnActivity(activity: Activity | null) {
    const signature = activity
        ? [
            activity.application_id,
            activity.name,
            activity.details ?? "",
            activity.type,
            activity.timestamps?.start ?? 0,
            activity.assets?.large_image ?? ""
        ].join("|")
        : "none";

    if (signature === lastOwnSignature) return;
    lastOwnSignature = signature;

    if (activity) ownActivities.add(activity);

    if (settings.store.debug) {
        logger.info(activity
            ? `Showing: ${activity.name}${activity.details ? " (" + activity.details + ")" : ""}`
            : "Clearing own activity");
    }

    FluxDispatcher.dispatch({
        type: "LOCAL_ACTIVITY_UPDATE",
        socketId: "StatusFixer",
        activity: activity ?? null
    });
}

function filterActivities(activities: Activity[]): Activity[] {
    try {
        if (!currentState) return activities;

        const rpcByActivity = new Map<Activity, number | undefined>();
        for (const item of getRpcActivities()) {
            if (item.activity) rpcByActivity.set(item.activity, item.pid);
        }

        return activities.filter(activity => {
            if (!activity) return false;

            if (activity.type === ActivityType.LISTENING) return true;
            if (activity.type === ActivityType.CUSTOM_STATUS || activity.type === ActivityType.HANG_STATUS) return true;
            if (activity.type === ActivityType.STREAMING) return true;

            if (isIgnored()) return false;
            if (ownActivities.has(activity)) return true;

            if (rpcByActivity.has(activity)) {
                return isOwnedByForeground(rpcByActivity.get(activity), activity);
            }

            // Detected game / first-party activity.
            if (currentGame && activityMatchesGame(activity, currentGame)) return true;

            return false;
        });
    } catch (error) {
        logger.error("filterActivities failed", error);
        return activities;
    }
}

function warnMissingHelper(message: string) {
    const now = Date.now();
    if (now - missingHelperWarningAt < 5 * 60 * 1000) return;
    missingHelperWarningAt = now;

    logger.warn(message);
    showToast({
        text: "StatusFixer: " + message,
        variant: "critical"
    });
}

async function poll() {
    if (pollInFlight) return;
    pollInFlight = true;

    try {
        const rpcPids = getRpcActivities()
            .map(item => item.pid)
            .filter((pid): pid is number => !!pid && pid > 0);
        const pids = Array.from(new Set(rpcPids));

        let state: HelperState | null;
        if (IS_WEB) {
            state = await getWebState(pids);
            if (!state?.ok) {
                warnMissingHelper("helper is not running. Start browser\\Start-Helper.vbs or run Install.bat again.");
                return;
            }
        } else {
            const native = getNative();
            if (!native) return;

            try {
                state = await native.getState(pids);
            } catch (firstError) {
                if (settings.store.debug) logger.warn("Native detection request failed", firstError);
                const status = await native.ensureHelper();
                if (!status.ok) {
                    warnMissingHelper("built-in native detection did not start. Restart Discord or run Install.bat again.");
                    return;
                }
                state = await native.getState(pids);
            }
        }

        if (!state?.ok) return;

        updateRuntime(state);

        let own: Activity | null = null;
        if (!foregroundHasOwnPresence()) {
            own = buildOwnActivity();
            if (own && currentForeground) {
                await attachAppIcon(own, currentForeground);
            }
        }

        setOwnActivity(own);
    } catch (error) {
        logger.error("Poll failed", error);
    } finally {
        pollInFlight = false;
    }
}

function startPolling() {
    if (pollTimer) clearInterval(pollTimer);

    const seconds = Math.max(1, Math.min(10, Number(settings.store.pollInterval) || 2));
    pollTimer = setInterval(() => { void poll(); }, seconds * 1000);
    void poll();
}

function restartPolling() {
    if (!pollStarted) return;
    startPolling();
}

export default definePlugin({
    name: "StatusFixer",
    description: "Shows the app you are currently using as your Discord status. Rich Presence from the focused app (for example VS Code) takes priority, and background game detection is hidden.",
    tags: ["Activity", "Utility"],
    authors: [{ name: "StatusFixer", id: 0n }],
    dependencies: ["UserSettingsAPI"],
    enabledByDefault: true,
    settings,

    patches: [
        {
            find: '"LocalActivityStore"',
            replacement: {
                // Both methods sit next to each other in LocalActivityStore.
                // Matching them together makes this replacement unique.
                match: /getActivities\(\)\s*\{\s*return ([\w$]+)\s*\}\s*getPrimaryActivity\(\)\s*\{\s*return \1\[0\]\s*\}/,
                replace: "getActivities(){return $self.filterActivities($1)}getPrimaryActivity(){return $self.filterActivities($1)[0]}"
            }
        }
    ],

    filterActivities,

    settingsAboutComponent: () => {
        const gameActivityEnabled = ShowCurrentGame.useSetting();
        const { pollInterval } = settings.use(["pollInterval"]);

        return (
            <Flex flexDirection="column" gap=".5em">
                {!gameActivityEnabled && (
                    <Card variant="danger">
                        <Flex flexDirection="column" gap=".5em" alignItems="flex-start">
                            <Heading tag="h4" weight="bold">Activity Sharing is disabled</Heading>
                            <Paragraph>
                                Discord will not show any activity, including StatusFixer, until
                                "Activity Status" is enabled in your Discord settings.
                            </Paragraph>
                            <Button
                                variant="overlayPrimary"
                                onClick={() => ShowCurrentGame.updateSetting(true)}
                            >
                                Enable Activity Sharing
                            </Button>
                        </Flex>
                    </Card>
                )}

                <Card>
                    <Heading>How it works</Heading>
                    <Paragraph>
                        Every {pollInterval} seconds StatusFixer asks Windows which window is focused.
                        If that app sends its own Rich Presence (for example VS Code with the Discord
                        Presence extension), the app's presence is shown. Otherwise the focused app
                        itself is shown.
                    </Paragraph>
                    <Paragraph>
                        {IS_WEB
                            ? "In the browser, a small local helper supplies the focused-window information and listens only on 127.0.0.1."
                            : "Desktop detection runs inside Discord itself. There is no separate StatusFixer app, background service, or local HTTP server."}
                    </Paragraph>
                    <Paragraph>
                        Discord's own game detection is hidden, so a game running in the background no longer
                        replaces the app you are actually using.
                    </Paragraph>
                    <Paragraph>
                        The status icon is extracted from the app's executable by default and uploaded
                        once to pomf2.lain.la (only the icon, never window contents) so Discord can show
                        it. Icons are centered with a small margin so they fit the status card. If
                        "Use executable icons" is disabled or the upload fails, a public icon set or a
                        generated icon is used instead.
                    </Paragraph>
                    <Paragraph>
                        Window titles are not shared unless you enable "Show the current window/tab title".
                    </Paragraph>
                </Card>
            </Flex>
        );
    },

    start() {
        const native = IS_WEB ? null : getNative();
        if (!IS_WEB && !native) {
            warnMissingHelper("built-in native detection is not available. Restart Discord or run Install.bat again.");
            return;
        }

        if (ShowCurrentGame.getSetting() === false) {
            showToast({
                text: "StatusFixer: Activity Sharing is disabled in Discord settings, so your status will not be visible.",
                variant: "critical"
            });
        }

        void ensureGenericIcon();

        pollStarted = true;
        if (IS_WEB) {
            void ensureWebHelper(true).then(base => {
                if (!base) {
                    warnMissingHelper("helper is not running. Start browser\\Start-Helper.vbs or run Install.bat again.");
                }
            });
        } else if (native) {
            void native.ensureHelper().then(status => {
                if (!status.ok) {
                    warnMissingHelper("built-in native detection did not start. Restart Discord or run Install.bat again.");
                }
            });
        }

        startPolling();
    },

    stop() {
        pollStarted = false;
        if (pollTimer) {
            clearInterval(pollTimer);
            pollTimer = null;
        }

        setOwnActivity(null);

        currentState = null;
        currentForeground = null;
        currentGame = null;
        currentForegroundSignature = "";
        notifyForegroundChanged();

        webHelperPort = null;
        webHelperLastCheck = 0;

        if (!IS_WEB) {
            const native = getNative();
            if (native) {
                void native.stopHelper().catch(() => { });
            }
        }
    }
});
