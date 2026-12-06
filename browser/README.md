# StatusFixer for Discord Web (Chrome / Edge / Firefox)

Prebuilt Vencord Web builds with the **StatusFixer** plugin included:

- `extension-chrome.zip` — Chrome / Edge / Opera
- `extension-firefox.zip` — Firefox
- `Vencord.user.js` — Tampermonkey / Violentmonkey

The browser version needs a small local `StatusFixerHelper.exe`. Unlike the
desktop app (which detects the focused window inside Discord itself), a Chrome
extension cannot read Win32 foreground-window information, so this helper serves
the data to the Discord Web page on `127.0.0.1:47823`.

## Before installing the extension

Run **`Install-Helper.bat`** once from this folder. It will:

- compile the small web helper;
- install a Windows Startup entry that keeps it running in the background
  (also when only Chrome is open);
- start it immediately.

You do **not** need to run the desktop `Install.bat` for the web version. If the
helper is not running, start it manually with `Start-Helper.vbs`. `Stop-Helper.bat`
stops it.

## Chrome / Edge

If you already have another Vencord Web extension loaded (for example the
AutoCompress browser build), disable/remove it first — two Vencord Web copies
conflict.

1. Unzip `extension-chrome.zip`.
2. Open `chrome://extensions` (or `edge://extensions`).
3. Enable **Developer mode**.
4. Click **Load unpacked** and select the unzipped folder (the one with
   `manifest.json`).
5. Open https://discord.com/app and reload the tab.
6. Discord → **Settings → Vencord → Plugins → StatusFixer** — it is enabled by
   default.

Chrome does not allow a page to install an unpacked extension silently, so this
one-time step cannot be fully automated. After it is loaded, Chrome keeps it.

If Chrome asks whether Discord may access devices on your local network, allow
it — the helper listens on `127.0.0.1:47823`.

## Firefox

1. Unzip `extension-firefox.zip`.
2. Open `about:debugging#/runtime/this-firefox`.
3. Click **Load Temporary Add-on** and select `manifest.json` in the unzipped
   folder. This disappears after a Firefox restart; a permanent install requires
   a signed add-on.
4. Open https://discord.com/app and reload the tab.

## Userscript

Install Tampermonkey or Violentmonkey, add `Vencord.user.js`, then open
https://discord.com/app.

## How the web version works

- The helper runs locally and reports the focused Windows application.
- The StatusFixer web plugin polls the helper and publishes the activity through
  Vencord Web (the normal Discord Web client).
- Rich Presence from background apps and Discord's game detection are filtered
  exactly like the desktop version.
- Executable icons are extracted by the helper and uploaded once to
  `pomf2.lain.la`; the browser plugin only receives the resulting URL. Only the
  icon is uploaded, never window contents.
- If the helper is not running, Vencord shows a warning and the status stays
  unchanged.

## Requirements and limitations

- Windows 10/11 and the local helper from `Install-Helper.bat`.
- The Discord Web tab must stay open while you want the status to update.
- Chrome/Edge need the extension loaded once (Developer mode → Load unpacked).
- If Chrome shows a local-network permission prompt for Discord, allow it.
- The userscript version may hit Discord's CSP for the local helper; the Chrome or
  Firefox extension is recommended.
- Firefox temporary add-ons disappear after a browser restart.
- The first focus on a new app may take a couple of seconds while its icon is
  extracted and uploaded; later it comes from the cache.
- Discord → **Settings → Activity Privacy → Activity Status** must be on.

## Rebuilding

After changing the plugin:

1. Run `Install.bat` (desktop) or copy `plugins/*` into
   `%LOCALAPPDATA%\Vencord\src\userplugins\statusFixer\`. The desktop bridge
   needs `statusFixer.powershell.ts` copied as `powershell.ts` too.
2. Run `browser\build-browser.ps1`.
3. The updated `extension-chrome.zip`, `extension-firefox.zip` and
   `Vencord.user.js` appear in this folder.
