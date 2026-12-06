export interface ProcessInfo {
    pid: number;
    process: string;
    path: string;
    name: string;
    description: string;
    parentPid: number;
    startTime: number;
}

export interface ForegroundInfo extends ProcessInfo {
    title: string;
    cleanTitle: string;
    windowClass: string;
    fullscreen: boolean;
    isDesktop: boolean;
}

export interface HelperState {
    ok: boolean;
    version: string;
    time: number;
    idleSeconds: number;
    locked: boolean;
    foreground: ForegroundInfo | null;
    processes: Record<string, ProcessInfo>;
}

export interface HelperStatus {
    ok: boolean;
    port?: number;
    error?: string;
}
