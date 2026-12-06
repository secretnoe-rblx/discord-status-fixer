# StatusFixer for Discord (Vencord)

> 🇷🇺 Russian step-by-step installation guide: **[GUIDE.ru.md](GUIDE.ru.md)**

Shows the application you are actually using as your Discord status.

- Chrome focused → **Google Chrome**
- A game focused → the game (with its normal Discord icon when Discord knows it)
- VS Code focused while the VS Code Discord extension is active → **the presence sent by VS Code** (file, project, etc.)
- VS Code in the background and Chrome focused → **Google Chrome**, not the stale VS Code presence
- Discord focused → **Discord**

Discord's built-in game detection normally keeps showing a game that is running
in the background. StatusFixer hides that detection from your status and uses the
currently focused window instead. An application's own Rich Presence wins while
that application is focused.

The status is updated through Vencord, so your Discord client must already use
Vencord. `Install.bat` installs/updates Vencord and the plugin automatically.

---

## Requirements

- Windows 10 or 11
- The regular **Discord desktop app** and/or **Discord Web** in Chrome/Edge/Firefox
- Internet connection during installation
- About 5 minutes

The installer installs Node.js and Git automatically if they are missing.

---

## Installation

1. Extract the whole `StatusFixer` folder anywhere.
2. Run **`Install.bat`**.
3. Wait for the installer to finish. It will close Discord, build Vencord,
   compile the native helper and patch Discord.
4. Discord starts again. Open **Settings → Vencord → Plugins → StatusFixer** and
   make sure the plugin is enabled. It is enabled by default.

If Windows shows the blue "Windows protected your PC" window, click
**More info → Run anyway**. The helper is compiled locally from the source in
`native\StatusFixerHelper.cs`; it is not downloaded as a binary.

### After a Discord update

Run `Install.bat` again. Discord replaces its `app.asar` on updates, so Vencord
has to be patched again.

---

## How priority works

StatusFixer polls the focused Windows window every 2 seconds.

1. If the focused app has its own local Rich Presence (for example VS Code with
   a Discord Presence extension), that presence is shown unchanged.
2. Otherwise StatusFixer creates a "Playing" activity with the app's name (and
   optionally the window/tab title).
3. Rich Presence from background apps is hidden while those apps are not
   focused. That is why VS Code's stale presence no longer replaces Chrome.
4. Discord's background game detection is hidden. Only the game in the focused
   window is shown.
5. Spotify/Last.fm listening activities are kept, because they are a separate
   "Listening" card and are not the "currently playing" status.

The plugin patches Discord's `LocalActivityStore.getActivities()` method, which
is the list Discord uses for outgoing presence. This also means other people see
the same focused app, not just you.

### Icons

The status card uses the focused app's real icon:

- Games use Discord's own game artwork (application ID).
- By default, the app's executable icon is extracted by the local helper. It is
  centered on a square canvas with a small transparent margin, so it fits the
  status card instead of touching or overflowing the edges.
- That PNG is uploaded once to `pomf2.lain.la` (a public file host), because
  Discord's image proxy must be able to reach it. Only the icon is uploaded;
  window contents and titles are never part of the upload.
- If uploading is disabled or fails, common apps use a public icon set
  (normalized to a square with transparent padding) and the rest use a generated
  icon with the app's initials, so you do not get a question mark.

The uploaded icon URLs are cached in `%APPDATA%\Vencord\statusFixer-icons.json`
and reused. You can disable executable icons in the plugin settings.

If you also use Vencord's **CustomRPC** or another plugin that publishes a
"Playing" activity, StatusFixer may hide that activity while a different window
is focused. Disable one of them if they conflict.

---

## Browser (Discord Web)

A browser version is included in the `browser` folder:

- `browser/extension-chrome.zip` — Chrome / Edge / Opera
- `browser/extension-firefox.zip` — Firefox
- `browser/Vencord.user.js` — Tampermonkey / Violentmonkey

Run `Install.bat` once: it compiles the helper and adds a Windows Startup entry
so the helper also runs when only Chrome is open. Then load the extension once
(Chrome does not allow a page to install an unpacked extension silently):

1. Unzip `browser/extension-chrome.zip`.
2. Open `chrome://extensions` → enable **Developer mode** → **Load unpacked**.
3. Open https://discord.com/app and enable **StatusFixer** in Vencord settings.

The browser plugin polls the same helper on `127.0.0.1:47823`, so the priority
rules, app names and icons are the same as in the desktop app. The Discord Web
tab must stay open.

If the helper is not running, double-click `browser/Start-Helper.vbs`.
`browser/Stop-Helper.bat` stops it. Full instructions are in
[`browser/README.md`](browser/README.md).

---

## Settings

**Discord → Settings → Vencord → Plugins → StatusFixer**

| Setting | Default | Description |
|---|---|---|
| Poll interval | 2 s | How often the focused window is checked |
| Show window/tab title | off | Adds the current document/tab name to the status. Can reveal private information. |
| Hide when idle | on | Clears the status after the computer has been idle |
| Idle minutes | 10 | Idle threshold |
| Show Discord | on | Shows "Discord" when the Discord window is focused |
| Use app icons | on | Shows the focused app's icon on the status card |
| Use executable icons | on | Extracts the icon from the app's `.exe`, centers it with a margin and uploads it once to `pomf2.lain.la` so Discord can display it. Only the icon is uploaded. Turn off to use the public icon set / generated initials instead. |
| Excluded processes | empty | One process per line that should never be shown (for example `explorer.exe`) |
| Custom names | empty | Override display names, one per line: `chrome.exe=Google Chrome` |
| Debug | off | Logs decisions to the Vencord console |

### Important Discord setting

Discord → **Settings → Activity Privacy → Activity Status** must be **on**.
Without it, Discord hides all activities, including StatusFixer. The plugin
shows a warning in its settings if this is disabled.

You do **not** need to disable Discord's "Game Activity" detection manually;
StatusFixer filters it out. If you prefer a completely clean fallback, you can
disable detection for individual games in Discord's Registered Games list, but
it is not required.

---

## How it is built

```
StatusFixer/
  Install.bat                  starts install.ps1
  install.ps1                  installs Vencord, compiles helper, builds plugin
  README.md
  plugins/
    statusFixer.tsx            Vencord renderer plugin
    statusFixer.native.ts      Electron main-process bridge to the helper
    statusFixer.types.ts       shared TypeScript types
    statusFixer.icons.ts       known app icon mappings
  native/
    StatusFixerHelper.cs       Win32 foreground-window helper (C#)
  browser/
    extension-chrome.zip       prebuilt Vencord Web (Chrome/Edge/Opera)
    extension-firefox.zip      prebuilt Vencord Web (Firefox)
    Vencord.user.js            prebuilt userscript
    build-browser.ps1          rebuilds the browser files
    Start-Helper.vbs           starts the helper hidden
    Stop-Helper.bat            stops the helper
    README.md                  browser installation
```

After installation:

```
%LOCALAPPDATA%\Vencord\src\userplugins\statusFixer\
%LOCALAPPDATA%\Vencord\bin\StatusFixerHelper.exe
%APPDATA%\Vencord\bin\StatusFixerHelper.exe
%APPDATA%\Vencord\statusFixer-icons.json
%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\StatusFixerHelper.vbs
```

The helper listens only on `127.0.0.1` (port `47823`, or the next free port).
It writes the chosen port to `%LOCALAPPDATA%\Vencord\statusFixer.port`.
`Install.bat` adds a Startup entry that starts it hidden, so it can also serve
Discord Web in Chrome. The desktop Vencord bridge uses that helper and leaves it
alive; if no startup helper exists, the bridge starts it and leaves it running
too. Use `browser\Stop-Helper.bat` to stop it.

For debugging you can query it from a browser or PowerShell:

```
http://127.0.0.1:47823/health
http://127.0.0.1:47823/state
http://127.0.0.1:47823/state?pids=1234,5678
http://127.0.0.1:47823/icon?pid=1234
http://127.0.0.1:47823/icon-url?pid=1234
```

Logs:

```
%LOCALAPPDATA%\Vencord\statusFixer.log
```

---

## Troubleshooting

**The status does not change**
- Check that StatusFixer is enabled in Vencord settings.
- Check that Activity Status is enabled in Discord.
- Run `Install.bat` again after a Discord update.
- Look at `%LOCALAPPDATA%\Vencord\statusFixer.log`; the helper should log
  `Started on 127.0.0.1:47823`.

**"StatusFixerHelper.exe was not found"**
- Run `Install.bat` again. The helper is compiled into
  `%LOCALAPPDATA%\Vencord\bin\StatusFixerHelper.exe`.

**VS Code still wins when Chrome is focused**
- Make sure Vencord was restarted after installation.
- Enable the plugin's **Debug** setting, restart Discord and check the Vencord
  console. Background RPC activities should be filtered by PID/process name.
- Some apps send Rich Presence from a helper process with a completely different
  name. Add a custom name mapping for the app so StatusFixer can match it, or
  open an issue with the app name.

**A background game still appears**
- Make sure the plugin is enabled and Discord was restarted.
- The plugin filters `LocalActivityStore`; if Discord changes that store, the
  patch may need an update. Run `Install.bat` again after a Vencord/Discord
  update.

**The icon is missing or still shows a question mark**
- Make sure **Use app icons** is enabled.
- The first time an app is focused, extracting and uploading its icon can take a
  few seconds. Wait for the next status refresh.
- Check `%APPDATA%\Vencord\statusFixer-icons.json`; a successful upload adds an
  entry there.
- If `pomf2.lain.la` is unreachable, turn on **Use executable icons** later or
  accept the generated initials / public icon.
- If executable icons are disabled, common apps use a square public icon; if
  `cdn.jsdelivr.net` or `wsrv.nl` is blocked, StatusFixer falls back to the
  generic Windows icon instead of a question mark.

**I don't want window titles to be visible**
- Keep **Show window/tab title** off. Only the application name is sent.

**I don't want app icons uploaded anywhere**
- Turn off **Use executable icons**. Common apps still use the public icon set;
  other apps get a generated initials icon instead. You can also delete
  `%APPDATA%\Vencord\statusFixer-icons.json` to remove the cache.

---

## Uninstall

1. Disable **StatusFixer** in Vencord settings, or run the Vencord uninstaller
   (Discord → Settings → Vencord → Uninstall).
2. Stop the helper: run `browser\Stop-Helper.bat` (or delete
   `StatusFixerHelper.exe` in Task Manager).
3. Remove the Startup entry:
   `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\StatusFixerHelper.vbs`
4. Optionally delete the helper:
   `%LOCALAPPDATA%\Vencord\bin\StatusFixerHelper.exe`
5. If you also want to remove the plugin source and icon cache:
   `%LOCALAPPDATA%\Vencord\src\userplugins\statusFixer`
   `%APPDATA%\Vencord\statusFixer-icons.json`
6. For the browser version, remove the Vencord extension from
   `chrome://extensions` (or `about:debugging` in Firefox).

Removing Vencord itself removes the plugin and the status.

---

## Notes

- This is an unofficial Vencord plugin. Discord generally does not ban for
  Vencord, but use it at your own risk.
- The helper is a local-only HTTP server on `127.0.0.1`. It never asks for
  administrator rights. It is kept running by a Startup entry so Discord Web in
  Chrome can use it; use `browser\Stop-Helper.bat` to stop it.
- Window titles are only sent to Discord if you enable them. The extracted
  executable icon may be uploaded to `pomf2.lain.la` as described above; this can
  be disabled in the settings.
- The source code is intentionally small and readable; the C# helper is compiled
  by the installer with the .NET Framework compiler that ships with Windows.
