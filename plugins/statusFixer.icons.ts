export const DASHBOARD_ICON_BASE = "https://cdn.jsdelivr.net/gh/homarr-labs/dashboard-icons/png/";
export const GENERIC_ICON_URL = DASHBOARD_ICON_BASE + "windows-11.png";

const SQUARE_PROXY = "https://wsrv.nl/?url=";

function squareIconUrl(url: string): string {
    return `${SQUARE_PROXY}${encodeURIComponent(url)}&w=256&h=256&fit=contain&output=png&bg=transparent`;
}

const KNOWN_ICONS: Record<string, string> = {
    "chrome.exe": "google-chrome",
    "chromium.exe": "chromium",
    "msedge.exe": "microsoft-edge",
    "firefox.exe": "firefox",
    "brave.exe": "brave",
    "opera.exe": "opera",
    "opera_gx.exe": "opera",
    "vivaldi.exe": "vivaldi",

    "code.exe": "visual-studio-code",
    "code - insiders.exe": "visual-studio-code",
    "devenv.exe": "visual-studio-2022",
    "idea64.exe": "intellij",

    "discord.exe": "discord",
    "discordcanary.exe": "discord",
    "discordptb.exe": "discord",
    "telegram.exe": "telegram",
    "whatsapp.exe": "whatsapp",
    "slack.exe": "slack",
    "teams.exe": "microsoft-teams",
    "ms-teams.exe": "microsoft-teams",
    "teamspeak3.exe": "teamspeak",
    "zoom.exe": "zoom",

    "spotify.exe": "spotify",
    "steam.exe": "steam",
    "epicgameslauncher.exe": "epic-games",

    "explorer.exe": "windows-explorer",
    "windowsterminal.exe": "terminal",
    "wt.exe": "terminal",
    "powershell.exe": "powershell",
    "pwsh.exe": "powershell",
    "systemsettings.exe": "settings",
    "applicationframehost.exe": "windows-11",

    "thunderbird.exe": "thunderbird",
    "outlook.exe": "microsoft-outlook",
    "winword.exe": "microsoft-word",
    "excel.exe": "microsoft-excel",
    "powerpnt.exe": "microsoft-powerpoint",
    "foxitreader.exe": "foxit",

    "onedrive.exe": "microsoft-onedrive",
    "dropbox.exe": "dropbox",
    "googledrivefs.exe": "google-drive",
    "anydesk.exe": "anydesk",

    "filezilla.exe": "filezilla",
    "putty.exe": "putty",
    "7zfm.exe": "7zip",
    "qbittorrent.exe": "qbittorrent",
    "virtualbox.exe": "virtualbox",
    "vmware.exe": "vmware",

    "postman.exe": "postman",
    "figma.exe": "figma",
    "blender.exe": "blender",
    "unity.exe": "unity-dark",
    "godot.exe": "godot",
    "audacity.exe": "audacity",
    "gimp-2.10.exe": "gimp",
    "libreoffice.exe": "libreoffice",
    "wireshark.exe": "wireshark",
    "nvidia app.exe": "nvidia",
    "nvidia geforce experience.exe": "nvidia",
    "docker desktop.exe": "docker"
};

export function knownIconUrl(processName: string): string | null {
    const slug = KNOWN_ICONS[(processName ?? "").toLowerCase()];
    return slug ? squareIconUrl(DASHBOARD_ICON_BASE + slug + ".png") : null;
}

export function initialsIconUrl(name: string): string {
    const seed = encodeURIComponent((name || "App").slice(0, 60));
    return `https://api.dicebear.com/9.x/initials/png?seed=${seed}&backgroundColor=1e1f22&textColor=ffffff&fontWeight=600`;
}
