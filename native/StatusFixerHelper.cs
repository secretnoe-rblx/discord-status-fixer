using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace StatusFixer
{
    internal static class Program
    {
        public const string Version = "1.0.0";
        public const int DefaultPort = 47823;
        public const int MaxPort = 47832;

        private static readonly ManualResetEvent ShutdownEvent = new ManualResetEvent(false);
        private static readonly object LogLock = new object();
        private static string _logFile;
        private static bool _console;
        private static int _port;
        private static ForegroundWatcher _watcher;

        private static int Main(string[] args)
        {
            int parentPid = 0;
            int port = DefaultPort;
            bool once = false;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--parent-pid":
                        if (i + 1 < args.Length)
                        {
                            int.TryParse(args[++i], out parentPid);
                        }
                        break;
                    case "--port":
                        if (i + 1 < args.Length)
                        {
                            int.TryParse(args[++i], out port);
                        }
                        break;
                    case "--console":
                        _console = true;
                        break;
                    case "--once":
                        once = true;
                        break;
                }
            }

            InitLog();

            if (once)
            {
                try { Console.OutputEncoding = new UTF8Encoding(false); }
                catch { }
                ForegroundState snapshot = ForegroundWatcher.CaptureOnce();
                Console.WriteLine(StateJson(snapshot, new int[0]));
                return 0;
            }

            if (_console)
            {
                try { Console.OutputEncoding = new UTF8Encoding(false); }
                catch { }
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\StatusFixerHelper", out createdNew))
            {
                if (!createdNew)
                {
                    Log("Another StatusFixerHelper instance is already running.");
                    return 0;
                }

                _watcher = new ForegroundWatcher();
                _watcher.Start();

                TcpListener listener;
                if (!TryListen(port, out listener, out _port))
                {
                    Log("Could not bind a local port.");
                    return 1;
                }

                WritePortFile(_port);
                Log("Started on 127.0.0.1:" + _port.ToString(CultureInfo.InvariantCulture));

                var server = new HttpServer(listener, _watcher);
                server.Start();

                if (parentPid > 0)
                {
                    StartParentWatch(parentPid);
                }

                if (_console)
                {
                    Console.WriteLine("StatusFixerHelper " + Version + " listening on http://127.0.0.1:" + _port + "/");
                    Console.WriteLine("Press Enter to stop.");
                    Console.ReadLine();
                    ShutdownEvent.Set();
                }
                else
                {
                    ShutdownEvent.WaitOne();
                }

                server.Stop();
                _watcher.Stop();
                DeletePortFile();
                Log("Stopped.");
            }

            return 0;
        }

        public static void RequestShutdown()
        {
            ShutdownEvent.Set();
        }

        private static bool TryListen(int startPort, out TcpListener listener, out int actualPort)
        {
            for (int p = startPort; p <= MaxPort; p++)
            {
                try
                {
                    var l = new TcpListener(IPAddress.Loopback, p);
                    l.Start();
                    listener = l;
                    actualPort = p;
                    return true;
                }
                catch
                {
                    // Port busy, try the next one.
                }
            }

            listener = null;
            actualPort = 0;
            return false;
        }

        private static void StartParentWatch(int parentPid)
        {
            var thread = new Thread(delegate()
            {
                try
                {
                    Process parent = Process.GetProcessById(parentPid);
                    parent.WaitForExit();
                }
                catch
                {
                }

                Log("Parent process exited; shutting down.");
                ShutdownEvent.Set();
            });
            thread.IsBackground = true;
            thread.Name = "ParentWatch";
            thread.Start();
        }

        private static void InitLog()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vencord");
                Directory.CreateDirectory(dir);
                _logFile = Path.Combine(dir, "statusFixer.log");
            }
            catch
            {
                _logFile = Path.Combine(Path.GetTempPath(), "statusFixer.log");
            }
        }

        public static void Log(string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + message;
            if (_console)
            {
                Console.WriteLine(line);
            }

            if (_logFile == null)
            {
                return;
            }

            try
            {
                lock (LogLock)
                {
                    var info = new FileInfo(_logFile);
                    if (info.Exists && info.Length > 2 * 1024 * 1024)
                    {
                        try { File.Delete(_logFile); }
                        catch { }
                    }
                    File.AppendAllText(_logFile, line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch
            {
            }
        }

        private static string PortFile()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vencord");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "statusFixer.port");
            }
            catch
            {
                return null;
            }
        }

        private static void WritePortFile(int port)
        {
            string text = port.ToString(CultureInfo.InvariantCulture);
            string path = PortFile();
            if (path != null)
            {
                try { File.WriteAllText(path, text, new UTF8Encoding(false)); }
                catch { }
            }

            try
            {
                string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vencord");
                Directory.CreateDirectory(roaming);
                File.WriteAllText(Path.Combine(roaming, "statusFixer.port"), text, new UTF8Encoding(false));
            }
            catch { }
        }

        private static void DeletePortFile()
        {
            string path = PortFile();
            if (path != null)
            {
                try { File.Delete(path); }
                catch { }
            }

            try
            {
                string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vencord", "statusFixer.port");
                File.Delete(roaming);
            }
            catch { }
        }

        public static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static string StateJson(ForegroundState state, int[] pids)
        {
            var sb = new StringBuilder(2048);
            sb.Append('{');
            sb.Append("\"ok\":true");
            sb.Append(",\"version\":\"").Append(Version).Append('"');
            sb.Append(",\"time\":").Append(NowMs().ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"idleSeconds\":").Append(state == null ? 0 : state.IdleSeconds);
            sb.Append(",\"locked\":").Append(state != null && state.Locked ? "true" : "false");
            sb.Append(",\"foreground\":");

            if (state == null || state.Foreground == null)
            {
                sb.Append("null");
            }
            else
            {
                ProcessSnapshot fg = state.Foreground;
                sb.Append('{');
                AppendProcessFields(sb, fg);
                sb.Append(",\"title\":\"").Append(JsonEscape(fg.Title)).Append('"');
                sb.Append(",\"cleanTitle\":\"").Append(JsonEscape(fg.CleanTitle)).Append('"');
                sb.Append(",\"windowClass\":\"").Append(JsonEscape(fg.WindowClass)).Append('"');
                sb.Append(",\"fullscreen\":").Append(fg.Fullscreen ? "true" : "false");
                sb.Append(",\"isDesktop\":").Append(fg.IsDesktop ? "true" : "false");
                sb.Append('}');
            }

            sb.Append(",\"processes\":{");
            bool first = true;
            var seen = new HashSet<int>();
            if (pids != null)
            {
                foreach (int pid in pids)
                {
                    if (pid <= 0 || seen.Contains(pid))
                    {
                        continue;
                    }
                    seen.Add(pid);
                    ProcessDetails info = ProcessResolver.Resolve(pid);
                    if (info == null)
                    {
                        continue;
                    }
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    sb.Append('"').Append(pid.ToString(CultureInfo.InvariantCulture)).Append("\":{");
                    AppendProcessFields(sb, info);
                    sb.Append('}');
                }
            }
            sb.Append("}}");
            return sb.ToString();
        }

        private static void AppendProcessFields(StringBuilder sb, ProcessDetails info)
        {
            sb.Append("\"pid\":").Append(info.Pid.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"process\":\"").Append(JsonEscape(info.Process)).Append('"');
            sb.Append(",\"path\":\"").Append(JsonEscape(info.Path)).Append('"');
            sb.Append(",\"name\":\"").Append(JsonEscape(info.Name)).Append('"');
            sb.Append(",\"description\":\"").Append(JsonEscape(info.Description)).Append('"');
            sb.Append(",\"parentPid\":").Append(info.ParentPid.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"startTime\":").Append(info.StartTime.ToString(CultureInfo.InvariantCulture));
        }

        public static string JsonEscape(string value)
        {
            if (value == null)
            {
                return "";
            }

            var sb = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            return sb.ToString();
        }
    }

    internal sealed class ForegroundState
    {
        public ProcessSnapshot Foreground;
        public int IdleSeconds;
        public bool Locked;
    }

    internal class ProcessDetails
    {
        public int Pid;
        public string Process = "";
        public string Path = "";
        public string Name = "";
        public string Description = "";
        public int ParentPid;
        public long StartTime;
    }

    internal sealed class ProcessSnapshot : ProcessDetails
    {
        public string Title = "";
        public string CleanTitle = "";
        public string WindowClass = "";
        public bool Fullscreen;
        public bool IsDesktop;
    }

    internal static class ProcessResolver
    {
        private const int CacheMs = 5000;
        private static readonly Dictionary<int, CacheEntry> Cache = new Dictionary<int, CacheEntry>();
        private static readonly object CacheLock = new object();

        private sealed class CacheEntry
        {
            public ProcessDetails Details;
            public long ExpiresAt;
        }

        public static ProcessDetails Resolve(int pid)
        {
            if (pid <= 0)
            {
                return null;
            }

            long now = Program.NowMs();
            lock (CacheLock)
            {
                CacheEntry entry;
                if (Cache.TryGetValue(pid, out entry) && entry.ExpiresAt > now)
                {
                    return entry.Details;
                }
            }

            ProcessDetails details = ResolveUncached(pid);

            lock (CacheLock)
            {
                var entry = new CacheEntry();
                entry.Details = details;
                entry.ExpiresAt = now + (details == null ? 1000 : CacheMs);
                Cache[pid] = entry;
            }

            return details;
        }

        private static ProcessDetails ResolveUncached(int pid)
        {
            Process process = null;
            string processName = "";
            long startTime = 0;

            try
            {
                process = Process.GetProcessById(pid);
                processName = process.ProcessName + ".exe";
            }
            catch
            {
            }

            try
            {
                if (process != null)
                {
                    startTime = (long)(process.StartTime.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                }
            }
            catch
            {
                startTime = 0;
            }

            NativeMethods.ToolhelpEntry toolhelp = NativeMethods.GetToolhelpEntry(pid);
            if (toolhelp != null)
            {
                if (!string.IsNullOrEmpty(toolhelp.ExeName))
                {
                    processName = toolhelp.ExeName;
                }
            }

            if (process == null && toolhelp == null)
            {
                return null;
            }

            string path = NativeMethods.GetProcessPath(pid);
            if (string.IsNullOrEmpty(path) && process != null)
            {
                try { path = process.MainModule.FileName; }
                catch { }
            }

            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    processName = Path.GetFileName(path);
                }
                catch
                {
                }
            }

            if (string.IsNullOrEmpty(processName))
            {
                processName = "unknown.exe";
            }

            string description = "";
            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    FileVersionInfo version = FileVersionInfo.GetVersionInfo(path);
                    description = version.FileDescription;
                    if (string.IsNullOrEmpty(description))
                    {
                        description = version.ProductName;
                    }
                }
                catch
                {
                }
            }

            var info = new ProcessDetails();
            info.Pid = pid;
            info.Process = processName;
            info.Path = path ?? "";
            info.Description = description ?? "";
            info.Name = FriendlyNames.Get(processName, info.Description);
            info.StartTime = startTime;
            info.ParentPid = toolhelp == null ? 0 : toolhelp.ParentPid;
            return info;
        }
    }

    internal static class FriendlyNames
    {
        private static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "chrome.exe", "Google Chrome" },
            { "msedge.exe", "Microsoft Edge" },
            { "firefox.exe", "Firefox" },
            { "brave.exe", "Brave" },
            { "opera.exe", "Opera" },
            { "opera_gx.exe", "Opera GX" },
            { "vivaldi.exe", "Vivaldi" },
            { "code.exe", "Visual Studio Code" },
            { "code - insiders.exe", "Visual Studio Code Insiders" },
            { "devenv.exe", "Visual Studio" },
            { "idea64.exe", "IntelliJ IDEA" },
            { "pycharm64.exe", "PyCharm" },
            { "webstorm64.exe", "WebStorm" },
            { "rider64.exe", "Rider" },
            { "clion64.exe", "CLion" },
            { "goland64.exe", "GoLand" },
            { "phpstorm64.exe", "PhpStorm" },
            { "studio64.exe", "Android Studio" },
            { "discord.exe", "Discord" },
            { "discordcanary.exe", "Discord Canary" },
            { "discordptb.exe", "Discord PTB" },
            { "telegram.exe", "Telegram" },
            { "whatsapp.exe", "WhatsApp" },
            { "slack.exe", "Slack" },
            { "teams.exe", "Microsoft Teams" },
            { "ms-teams.exe", "Microsoft Teams" },
            { "zoom.exe", "Zoom" },
            { "spotify.exe", "Spotify" },
            { "steam.exe", "Steam" },
            { "epicgameslauncher.exe", "Epic Games Launcher" },
            { "battle.net.exe", "Battle.net" },
            { "galaxyclient.exe", "GOG Galaxy" },
            { "eadesktop.exe", "EA app" },
            { "ubisoftconnect.exe", "Ubisoft Connect" },
            { "explorer.exe", "File Explorer" },
            { "notepad.exe", "Notepad" },
            { "notepad++.exe", "Notepad++" },
            { "sublime_text.exe", "Sublime Text" },
            { "obs64.exe", "OBS Studio" },
            { "obs32.exe", "OBS Studio" },
            { "vlc.exe", "VLC media player" },
            { "mpc-hc64.exe", "MPC-HC" },
            { "microsoft.photos.exe", "Photos" },
            { "mspaint.exe", "Paint" },
            { "calc.exe", "Calculator" },
            { "applicationframehost.exe", "Windows app" },
            { "systemsettings.exe", "Settings" },
            { "taskmgr.exe", "Task Manager" },
            { "cmd.exe", "Command Prompt" },
            { "powershell.exe", "Windows PowerShell" },
            { "pwsh.exe", "PowerShell" },
            { "windowsterminal.exe", "Windows Terminal" },
            { "wt.exe", "Windows Terminal" },
            { "openconsole.exe", "Windows Terminal" }
        };

        private static readonly HashSet<string> GenericDescriptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "electron",
            "java(tm) platform se binary",
            "microsoft windows application",
            "application",
            "setup",
            "installer",
            "update",
            "launcher",
            "node.js",
            "node.js javascript runtime"
        };

        public static string Get(string processName, string description)
        {
            string key = (processName ?? "").Trim();
            string value;
            if (Map.TryGetValue(key, out value))
            {
                return value;
            }

            string cleaned = CleanDescription(description);
            if (!string.IsNullOrEmpty(cleaned) && !GenericDescriptions.Contains(cleaned))
            {
                return cleaned;
            }

            string name = key;
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - 4);
            }
            name = name.Replace('_', ' ').Replace('-', ' ').Trim();
            if (name.Length == 0)
            {
                return "Unknown app";
            }

            // Preserve names like "OpenCode" instead of turning them into
            // "Opencode". Only apply title casing to all-lowercase names.
            bool hasInnerUppercase = false;
            for (int i = 1; i < name.Length; i++)
            {
                if (char.IsUpper(name[i]))
                {
                    hasInnerUppercase = true;
                    break;
                }
            }
            if (hasInnerUppercase)
            {
                return name;
            }

            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant());
        }

        private static string CleanDescription(string description)
        {
            if (string.IsNullOrEmpty(description))
            {
                return "";
            }

            string text = description.Replace("®", "").Replace("™", "").Replace("(R)", "").Replace("(TM)", "");
            text = text.Replace("  ", " ").Trim();
            return text;
        }
    }

    internal static class IconExtractor
    {
        private const int CacheMs = 10 * 60 * 1000;

        private sealed class CacheEntry
        {
            public byte[] Data;
            public long ExpiresAt;
        }

        private static readonly Dictionary<string, CacheEntry> Cache = new Dictionary<string, CacheEntry>();
        private static readonly object CacheLock = new object();

        public static byte[] GetIcon(int pid)
        {
            if (pid <= 0)
            {
                return null;
            }

            ProcessDetails info = ProcessResolver.Resolve(pid);
            string path = info == null ? "" : (info.Path ?? "");
            string key = (string.IsNullOrEmpty(path) ? "pid:" + pid.ToString(CultureInfo.InvariantCulture) : path.ToLowerInvariant()) + "|" + pid.ToString(CultureInfo.InvariantCulture);

            long now = Program.NowMs();
            lock (CacheLock)
            {
                CacheEntry existing;
                if (Cache.TryGetValue(key, out existing) && existing.ExpiresAt > now)
                {
                    return existing.Data;
                }
            }

            byte[] png = null;
            if (!string.IsNullOrEmpty(path))
            {
                png = ExtractFromFile(path);
            }

            if (png == null)
            {
                png = ExtractFromWindow(pid);
            }

            lock (CacheLock)
            {
                var entry = new CacheEntry();
                entry.Data = png;
                entry.ExpiresAt = now + (png == null ? 30 * 1000 : CacheMs);
                Cache[key] = entry;
            }

            return png;
        }

        private static byte[] ExtractFromFile(string path)
        {
            int[] sizes = new int[] { 256, 128, 64, 48, 32, 16 };
            foreach (int size in sizes)
            {
                IntPtr[] icons = new IntPtr[1];
                uint[] ids = new uint[1];
                uint count = 0;
                try
                {
                    count = NativeMethods.PrivateExtractIcons(path, 0, size, size, icons, ids, 1, 0);
                }
                catch
                {
                    count = 0;
                }

                if (count > 0 && icons[0] != IntPtr.Zero)
                {
                    try
                    {
                        byte[] png = IconToPng(icons[0]);
                        if (png != null && png.Length > 0)
                        {
                            return png;
                        }
                    }
                    finally
                    {
                        NativeMethods.DestroyIcon(icons[0]);
                    }
                }
            }

            try
            {
                using (Icon icon = Icon.ExtractAssociatedIcon(path))
                {
                    if (icon != null)
                    {
                        return IconToPng(icon);
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        private static byte[] ExtractFromWindow(int pid)
        {
            IntPtr hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return null;
            }

            uint windowPid;
            NativeMethods.GetWindowThreadProcessId(hwnd, out windowPid);
            if ((int)windowPid != pid)
            {
                return null;
            }

            IntPtr hIcon = NativeMethods.GetWindowIcon(hwnd);
            if (hIcon == IntPtr.Zero)
            {
                return null;
            }

            return IconToPng(hIcon);
        }

        private static byte[] IconToPng(IntPtr hIcon)
        {
            try
            {
                using (Icon icon = Icon.FromHandle(hIcon))
                {
                    return IconToPng(icon);
                }
            }
            catch
            {
                return null;
            }
        }

        private static byte[] IconToPng(Icon icon)
        {
            try
            {
                const int canvasSize = 256;
                const int innerSize = 224;

                using (Bitmap source = icon.ToBitmap())
                using (Bitmap canvas = new Bitmap(canvasSize, canvasSize, PixelFormat.Format32bppArgb))
                using (Graphics graphics = Graphics.FromImage(canvas))
                {
                    graphics.Clear(Color.Transparent);
                    graphics.CompositingMode = CompositingMode.SourceOver;
                    graphics.CompositingQuality = CompositingQuality.HighQuality;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.SmoothingMode = SmoothingMode.HighQuality;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

                    int offset = (canvasSize - innerSize) / 2;
                    graphics.DrawImage(source, new Rectangle(offset, offset, innerSize, innerSize));

                    using (MemoryStream stream = new MemoryStream())
                    {
                        canvas.Save(stream, ImageFormat.Png);
                        return stream.ToArray();
                    }
                }
            }
            catch
            {
                return null;
            }
        }
    }

    internal sealed class IconCacheEntry
    {
        public string url { get; set; }
        public long time { get; set; }
    }

    internal static class IconUploader
    {
        private const long CacheTtlMs = 30L * 24 * 60 * 60 * 1000;

        private static readonly object CacheLock = new object();
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();
        private static Dictionary<string, IconCacheEntry> _cache;
        private static string _cacheFile;
        private static bool _tlsConfigured;

        public static string GetUrl(byte[] icon)
        {
            if (icon == null || icon.Length == 0)
            {
                return null;
            }

            string hash;
            using (SHA256 sha = SHA256.Create())
            {
                hash = ToHex(sha.ComputeHash(icon));
            }

            Dictionary<string, IconCacheEntry> cache;
            IconCacheEntry cached = null;
            lock (CacheLock)
            {
                cache = LoadCache();
                if (cache.TryGetValue(hash, out cached) &&
                    cached != null &&
                    !string.IsNullOrEmpty(cached.url) &&
                    Program.NowMs() - cached.time < CacheTtlMs)
                {
                    return cached.url;
                }
            }

            string url = Upload(icon, hash);
            if (!string.IsNullOrEmpty(url))
            {
                lock (CacheLock)
                {
                    cache = LoadCache();
                    cache[hash] = new IconCacheEntry();
                    cache[hash].url = url;
                    cache[hash].time = Program.NowMs();
                    SaveCache(cache);
                }
                return url;
            }

            return cached == null ? null : cached.url;
        }

        private static string Upload(byte[] icon, string hash)
        {
            ConfigureTls();
            string[] hosts = new string[]
            {
                "https://pomf.lain.la/upload.php",
                "https://pomf2.lain.la/upload.php"
            };

            foreach (string host in hosts)
            {
                try
                {
                    string boundary = "----StatusFixer" + Guid.NewGuid().ToString("N");
                    byte[] head = Encoding.UTF8.GetBytes(
                        "--" + boundary + "\r\n" +
                        "Content-Disposition: form-data; name=\"files[]\"; filename=\"statusfixer-" + hash.Substring(0, 12) + ".png\"\r\n" +
                        "Content-Type: image/png\r\n\r\n");
                    byte[] tail = Encoding.UTF8.GetBytes("\r\n--" + boundary + "--\r\n");

                    byte[] body;
                    using (MemoryStream bodyStream = new MemoryStream())
                    {
                        bodyStream.Write(head, 0, head.Length);
                        bodyStream.Write(icon, 0, icon.Length);
                        bodyStream.Write(tail, 0, tail.Length);
                        body = bodyStream.ToArray();
                    }

                    HttpWebRequest request = (HttpWebRequest)WebRequest.Create(host);
                    request.Method = "POST";
                    request.ContentType = "multipart/form-data; boundary=" + boundary;
                    request.UserAgent = "StatusFixer/1.0";
                    request.Timeout = 15000;
                    request.ReadWriteTimeout = 15000;
                    request.KeepAlive = false;
                    request.Proxy = null;
                    request.ContentLength = body.Length;

                    using (Stream requestStream = request.GetRequestStream())
                    {
                        requestStream.Write(body, 0, body.Length);
                    }

                    string text;
                    using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                    using (Stream responseStream = response.GetResponseStream())
                    using (StreamReader reader = new StreamReader(responseStream, Encoding.UTF8))
                    {
                        text = reader.ReadToEnd();
                    }

                    var json = Serializer.Deserialize<Dictionary<string, object>>(text);
                    object filesObject;
                    if (json == null || !json.TryGetValue("files", out filesObject))
                    {
                        continue;
                    }

                    ArrayList files = filesObject as ArrayList;
                    if (files == null || files.Count == 0)
                    {
                        continue;
                    }

                    var first = files[0] as Dictionary<string, object>;
                    object urlObject;
                    if (first == null || !first.TryGetValue("url", out urlObject))
                    {
                        continue;
                    }

                    string url = urlObject as string;
                    if (!string.IsNullOrEmpty(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        return url;
                    }
                }
                catch (Exception ex)
                {
                    Program.Log("Icon upload failed (" + host + "): " + ex.Message);
                }
            }

            return null;
        }

        private static void ConfigureTls()
        {
            if (_tlsConfigured)
            {
                return;
            }

            _tlsConfigured = true;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }
        }

        private static Dictionary<string, IconCacheEntry> LoadCache()
        {
            if (_cache != null)
            {
                return _cache;
            }

            string file = CacheFile();
            if (file == null)
            {
                _cache = new Dictionary<string, IconCacheEntry>();
                return _cache;
            }

            try
            {
                string text = File.ReadAllText(file);
                var parsed = Serializer.Deserialize<Dictionary<string, IconCacheEntry>>(text);
                _cache = parsed ?? new Dictionary<string, IconCacheEntry>();
            }
            catch
            {
                _cache = new Dictionary<string, IconCacheEntry>();
            }

            return _cache;
        }

        private static void SaveCache(Dictionary<string, IconCacheEntry> cache)
        {
            string file = CacheFile();
            if (file == null)
            {
                return;
            }

            try
            {
                string text = Serializer.Serialize(cache);
                File.WriteAllText(file, text, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Program.Log("Could not save icon cache: " + ex.Message);
            }
        }

        private static string CacheFile()
        {
            if (_cacheFile != null)
            {
                return _cacheFile;
            }

            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vencord");
                Directory.CreateDirectory(dir);
                _cacheFile = Path.Combine(dir, "statusFixer-icons.json");
                return _cacheFile;
            }
            catch
            {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vencord");
                    Directory.CreateDirectory(dir);
                    _cacheFile = Path.Combine(dir, "statusFixer-icons.json");
                    return _cacheFile;
                }
                catch
                {
                    _cacheFile = "";
                    return null;
                }
            }
        }

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte value in bytes)
            {
                sb.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }

    internal sealed class ForegroundWatcher
    {
        private readonly object _stateLock = new object();
        private ForegroundState _state;
        private Thread _thread;
        private volatile bool _running;

        public ForegroundState Current
        {
            get
            {
                lock (_stateLock)
                {
                    return _state;
                }
            }
        }

        public void Start()
        {
            _running = true;
            _thread = new Thread(delegate()
            {
                while (_running)
                {
                    try
                    {
                        ForegroundState next = CaptureInternal(Current);
                        if (next != null)
                        {
                            lock (_stateLock)
                            {
                                _state = next;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Program.Log("Foreground watcher error: " + ex.Message);
                    }

                    Thread.Sleep(700);
                }
            });
            _thread.IsBackground = true;
            _thread.Name = "ForegroundWatcher";
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
        }

        public static ForegroundState CaptureOnce()
        {
            return CaptureInternal(null);
        }

        private static ForegroundState CaptureInternal(ForegroundState previous)
        {
            int idle = NativeMethods.GetIdleSeconds();
            IntPtr hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                var empty = new ForegroundState();
                empty.IdleSeconds = idle;
                empty.Locked = true;
                return empty;
            }

            uint pid;
            NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
            string windowClass = NativeMethods.GetWindowClassName(hwnd);
            string title = NativeMethods.GetWindowText(hwnd);

            ProcessDetails info = ProcessResolver.Resolve((int)pid);
            if (info == null)
            {
                var empty = new ForegroundState();
                empty.IdleSeconds = idle;
                return empty;
            }

            if (string.Equals(info.Process, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                IntPtr coreWindow = NativeMethods.FindCoreWindowChild(hwnd);
                if (coreWindow != IntPtr.Zero)
                {
                    uint corePid;
                    NativeMethods.GetWindowThreadProcessId(coreWindow, out corePid);
                    ProcessDetails coreInfo = ProcessResolver.Resolve((int)corePid);
                    if (coreInfo != null && !string.Equals(coreInfo.Process, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        info = coreInfo;
                        string coreTitle = NativeMethods.GetWindowText(coreWindow);
                        if (!string.IsNullOrEmpty(coreTitle))
                        {
                            title = coreTitle;
                        }
                        windowClass = NativeMethods.GetWindowClassName(coreWindow);
                    }
                }
            }

            if (string.Equals(info.Process, "LockApp.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(info.Process, "LogonUI.exe", StringComparison.OrdinalIgnoreCase))
            {
                var locked = new ForegroundState();
                locked.IdleSeconds = idle;
                locked.Locked = true;
                return locked;
            }

            if (NativeMethods.IsShellNoiseProcess(info.Process, windowClass))
            {
                // Keep the previous foreground app so the status does not flicker
                // when the Start menu, search or the taskbar gets focus.
                return null;
            }

            bool isDesktop =
                string.Equals(info.Process, "explorer.exe", StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(windowClass, "Progman", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(windowClass, "WorkerW", StringComparison.OrdinalIgnoreCase));

            var snapshot = new ProcessSnapshot();
            snapshot.Pid = info.Pid;
            snapshot.Process = info.Process;
            snapshot.Path = info.Path;
            snapshot.Name = info.Name;
            snapshot.Description = info.Description;
            snapshot.ParentPid = info.ParentPid;
            snapshot.StartTime = info.StartTime;
            snapshot.Title = title ?? "";
            snapshot.WindowClass = windowClass ?? "";
            snapshot.IsDesktop = isDesktop;
            snapshot.Fullscreen = NativeMethods.IsFullscreen(hwnd);

            if (snapshot.StartTime <= 0 && previous != null && previous.Foreground != null &&
                previous.Foreground.Pid == snapshot.Pid)
            {
                snapshot.StartTime = previous.Foreground.StartTime;
            }
            if (snapshot.StartTime <= 0)
            {
                snapshot.StartTime = Program.NowMs();
            }

            snapshot.CleanTitle = CleanTitle(snapshot.Title, snapshot.Name, snapshot.Process, snapshot.WindowClass);

            var state = new ForegroundState();
            state.Foreground = snapshot;
            state.IdleSeconds = idle;
            state.Locked = false;
            return state;
        }

        private static string CleanTitle(string title, string name, string process, string windowClass)
        {
            if (string.IsNullOrEmpty(title))
            {
                return "";
            }

            string result = title.Trim();
            string noExt = process ?? "";
            if (noExt.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                noExt = noExt.Substring(0, noExt.Length - 4);
            }

            string[] suffixes = new string[] { name, process, noExt };
            string[] separators = new string[] { " - ", " — ", " – ", " | ", " · ", " • ", " — ", " – " };

            foreach (string separator in separators)
            {
                foreach (string suffix in suffixes)
                {
                    if (string.IsNullOrEmpty(suffix))
                    {
                        continue;
                    }
                    string ending = separator + suffix;
                    if (result.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
                    {
                        result = result.Substring(0, result.Length - ending.Length).Trim();
                    }
                }
            }

            if (string.Equals(result, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(result, process, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(result, noExt, StringComparison.OrdinalIgnoreCase))
            {
                return "";
            }

            var sb = new StringBuilder(result.Length);
            bool lastSpace = false;
            foreach (char c in result)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!lastSpace)
                    {
                        sb.Append(' ');
                        lastSpace = true;
                    }
                }
                else if (!char.IsControl(c))
                {
                    sb.Append(c);
                    lastSpace = false;
                }
            }

            string cleaned = sb.ToString().Trim();
            if (cleaned.Length > 120)
            {
                cleaned = cleaned.Substring(0, 117) + "...";
            }
            return cleaned;
        }
    }

    internal sealed class HttpServer
    {
        private readonly TcpListener _listener;
        private readonly ForegroundWatcher _watcher;
        private Thread _thread;
        private volatile bool _running;

        [ThreadStatic]
        private static string _corsOrigin;

        [ThreadStatic]
        private static bool _corsPrivateNetwork;

        public HttpServer(TcpListener listener, ForegroundWatcher watcher)
        {
            _listener = listener;
            _watcher = watcher;
        }

        public void Start()
        {
            _running = true;
            _thread = new Thread(delegate()
            {
                while (_running)
                {
                    TcpClient client = null;
                    try
                    {
                        client = _listener.AcceptTcpClient();
                    }
                    catch
                    {
                        break;
                    }

                    ThreadPool.QueueUserWorkItem(delegate(object state)
                    {
                        Handle((TcpClient)state);
                    }, client);
                }
            });
            _thread.IsBackground = true;
            _thread.Name = "HttpServer";
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { _listener.Stop(); }
            catch { }
        }

        private void Handle(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 5000;
                    NetworkStream stream = client.GetStream();

                    HttpRequest request = ReadRequest(stream);
                    if (request == null)
                    {
                        return;
                    }

                    _corsOrigin = AllowedOrigin(request.Origin);
                    _corsPrivateNetwork = string.Equals(
                        request.AccessControlRequestPrivateNetwork,
                        "true",
                        StringComparison.OrdinalIgnoreCase);

                    if (string.Equals(request.Method, "OPTIONS", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(_corsOrigin))
                        {
                            WriteJson(stream, 403, "{\"ok\":false,\"error\":\"Origin not allowed\"}");
                            return;
                        }

                        WriteOptionsResponse(stream, _corsOrigin, _corsPrivateNetwork);
                        return;
                    }

                    string path = request.Path;
                    if (string.Equals(path, "/health", StringComparison.OrdinalIgnoreCase))
                    {
                        WriteJson(stream, 200, "{\"ok\":true,\"version\":\"" + Program.Version + "\"}");
                        return;
                    }

                    if (string.Equals(path, "/state", StringComparison.OrdinalIgnoreCase))
                    {
                        int[] pids = ParsePids(request.Query);
                        string json = Program.StateJson(_watcher.Current, pids);
                        WriteJson(stream, 200, json);
                        return;
                    }

                    if (string.Equals(path, "/process", StringComparison.OrdinalIgnoreCase))
                    {
                        int pid = 0;
                        string raw;
                        if (request.Query.TryGetValue("pid", out raw))
                        {
                            int.TryParse(raw, out pid);
                        }
                        ProcessDetails info = ProcessResolver.Resolve(pid);
                        if (info == null)
                        {
                            WriteJson(stream, 404, "{\"ok\":false,\"error\":\"Process not found\"}");
                            return;
                        }
                        var sb = new StringBuilder();
                        sb.Append('{');
                        AppendProcessJson(sb, info);
                        sb.Append('}');
                        WriteJson(stream, 200, sb.ToString());
                        return;
                    }

                    if (string.Equals(path, "/icon", StringComparison.OrdinalIgnoreCase))
                    {
                        int pid = 0;
                        string raw;
                        if (request.Query.TryGetValue("pid", out raw))
                        {
                            int.TryParse(raw, out pid);
                        }

                        byte[] icon = IconExtractor.GetIcon(pid);
                        if (icon == null || icon.Length == 0)
                        {
                            WriteJson(stream, 404, "{\"ok\":false,\"error\":\"Icon not found\"}");
                            return;
                        }

                        WriteBytes(stream, 200, "OK", icon, "image/png");
                        return;
                    }

                    if (string.Equals(path, "/icon-url", StringComparison.OrdinalIgnoreCase))
                    {
                        int pid = 0;
                        string raw;
                        if (request.Query.TryGetValue("pid", out raw))
                        {
                            int.TryParse(raw, out pid);
                        }

                        byte[] icon = IconExtractor.GetIcon(pid);
                        if (icon == null || icon.Length == 0)
                        {
                            WriteJson(stream, 404, "{\"ok\":false,\"error\":\"Icon not found\"}");
                            return;
                        }

                        string url = IconUploader.GetUrl(icon);
                        if (string.IsNullOrEmpty(url))
                        {
                            WriteJson(stream, 502, "{\"ok\":false,\"error\":\"Icon upload failed\"}");
                            return;
                        }

                        WriteJson(stream, 200, "{\"ok\":true,\"url\":\"" + Program.JsonEscape(url) + "\"}");
                        return;
                    }

                    if (string.Equals(path, "/shutdown", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase))
                    {
                        WriteJson(stream, 200, "{\"ok\":true}");
                        Program.RequestShutdown();
                        return;
                    }

                    WriteJson(stream, 404, "{\"ok\":false,\"error\":\"Not found\"}");
                }
            }
            catch (Exception ex)
            {
                Program.Log("HTTP error: " + ex.Message);
            }
        }

        private static void AppendProcessJson(StringBuilder sb, ProcessDetails info)
        {
            sb.Append("\"pid\":").Append(info.Pid.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"process\":\"").Append(Program.JsonEscape(info.Process)).Append('"');
            sb.Append(",\"path\":\"").Append(Program.JsonEscape(info.Path)).Append('"');
            sb.Append(",\"name\":\"").Append(Program.JsonEscape(info.Name)).Append('"');
            sb.Append(",\"description\":\"").Append(Program.JsonEscape(info.Description)).Append('"');
            sb.Append(",\"parentPid\":").Append(info.ParentPid.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"startTime\":").Append(info.StartTime.ToString(CultureInfo.InvariantCulture));
        }

        private static int[] ParsePids(Dictionary<string, string> query)
        {
            string raw;
            if (!query.TryGetValue("pids", out raw) || string.IsNullOrEmpty(raw))
            {
                return new int[0];
            }

            var result = new List<int>();
            foreach (string part in raw.Split(','))
            {
                int pid;
                if (int.TryParse(part.Trim(), out pid) && pid > 0)
                {
                    result.Add(pid);
                }
            }
            return result.ToArray();
        }

        private static HttpRequest ReadRequest(NetworkStream stream)
        {
            var headerBytes = new List<byte>(1024);
            byte[] buffer = new byte[4096];
            int headerEnd = -1;

            while (headerBytes.Count < 65536)
            {
                int read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    return null;
                }

                for (int i = 0; i < read; i++)
                {
                    headerBytes.Add(buffer[i]);
                }

                headerEnd = IndexOfHeaderEnd(headerBytes);
                if (headerEnd >= 0)
                {
                    break;
                }
            }

            if (headerEnd < 0)
            {
                return null;
            }

            byte[] headerArray = headerBytes.ToArray();
            string headerText = Encoding.ASCII.GetString(headerArray, 0, headerEnd);
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0)
            {
                return null;
            }

            string[] requestLine = lines[0].Split(' ');
            if (requestLine.Length < 2)
            {
                return null;
            }

            var request = new HttpRequest();
            request.Method = requestLine[0];
            string rawPath = requestLine[1];
            int queryIndex = rawPath.IndexOf('?');
            if (queryIndex >= 0)
            {
                request.Path = rawPath.Substring(0, queryIndex);
                request.Query = ParseQuery(rawPath.Substring(queryIndex + 1));
            }
            else
            {
                request.Path = rawPath;
                request.Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            int contentLength = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }
                string key = lines[i].Substring(0, colon).Trim();
                string value = lines[i].Substring(colon + 1).Trim();
                if (string.Equals(key, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(value, out contentLength);
                }
                else if (string.Equals(key, "Origin", StringComparison.OrdinalIgnoreCase))
                {
                    request.Origin = value;
                }
                else if (string.Equals(key, "Access-Control-Request-Private-Network", StringComparison.OrdinalIgnoreCase))
                {
                    request.AccessControlRequestPrivateNetwork = value;
                }
            }

            int bodyStart = headerEnd + 4;
            int bodyBytesAvailable = headerArray.Length - bodyStart;
            if (contentLength > 65536)
            {
                return null;
            }

            if (contentLength > 0)
            {
                var body = new byte[contentLength];
                int copied = Math.Min(bodyBytesAvailable, contentLength);
                Array.Copy(headerArray, bodyStart, body, 0, copied);
                int remaining = contentLength - copied;
                int offset = copied;
                while (remaining > 0)
                {
                    int read = stream.Read(body, offset, remaining);
                    if (read <= 0)
                    {
                        break;
                    }
                    offset += read;
                    remaining -= read;
                }
                request.Body = Encoding.UTF8.GetString(body);
            }
            else
            {
                request.Body = "";
            }

            return request;
        }

        private static int IndexOfHeaderEnd(List<byte> bytes)
        {
            for (int i = 0; i + 3 < bytes.Count; i++)
            {
                if (bytes[i] == 13 && bytes[i + 1] == 10 && bytes[i + 2] == 13 && bytes[i + 3] == 10)
                {
                    return i;
                }
            }
            return -1;
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query))
            {
                return result;
            }

            foreach (string part in query.Split('&'))
            {
                if (part.Length == 0)
                {
                    continue;
                }
                int equals = part.IndexOf('=');
                string key;
                string value;
                if (equals >= 0)
                {
                    key = part.Substring(0, equals);
                    value = part.Substring(equals + 1);
                }
                else
                {
                    key = part;
                    value = "";
                }
                try
                {
                    key = Uri.UnescapeDataString(key.Replace("+", " "));
                    value = Uri.UnescapeDataString(value.Replace("+", " "));
                }
                catch
                {
                }
                result[key] = value;
            }
            return result;
        }

        private static void WriteJson(NetworkStream stream, int status, string json)
        {
            WriteResponse(stream, status, status == 200 ? "OK" : "Error", json, "application/json; charset=utf-8");
        }

        private static string AllowedOrigin(string origin)
        {
            if (string.IsNullOrEmpty(origin))
            {
                return null;
            }

            try
            {
                var uri = new Uri(origin);
                string host = uri.Host.ToLowerInvariant();
                if ((string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)) &&
                    (host == "discord.com" || host.EndsWith(".discord.com", StringComparison.OrdinalIgnoreCase)))
                {
                    return origin;
                }

                if (origin.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) ||
                    origin.StartsWith("moz-extension://", StringComparison.OrdinalIgnoreCase))
                {
                    return origin;
                }
            }
            catch
            {
            }

            return null;
        }

        private static void WriteOptionsResponse(NetworkStream stream, string origin, bool privateNetwork)
        {
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 204 No Content\r\n");
            sb.Append("Content-Length: 0\r\n");
            sb.Append("Access-Control-Allow-Origin: ").Append(origin).Append("\r\n");
            sb.Append("Vary: Origin\r\n");
            sb.Append("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n");
            sb.Append("Access-Control-Allow-Headers: Content-Type\r\n");
            sb.Append("Access-Control-Max-Age: 600\r\n");
            if (privateNetwork)
            {
                sb.Append("Access-Control-Allow-Private-Network: true\r\n");
            }
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("Connection: close\r\n\r\n");
            byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(head, 0, head.Length);
            stream.Flush();
        }

        private static void WriteResponse(NetworkStream stream, int status, string statusText, string body, string contentType)
        {
            WriteBytes(stream, status, statusText, Encoding.UTF8.GetBytes(body ?? ""), contentType);
        }

        private static void WriteBytes(NetworkStream stream, int status, string statusText, byte[] bytes, string contentType)
        {
            if (bytes == null)
            {
                bytes = new byte[0];
            }

            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(status.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(statusText).Append("\r\n");
            sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(bytes.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            if (!string.IsNullOrEmpty(_corsOrigin))
            {
                sb.Append("Access-Control-Allow-Origin: ").Append(_corsOrigin).Append("\r\n");
                sb.Append("Vary: Origin\r\n");
                if (_corsPrivateNetwork)
                {
                    sb.Append("Access-Control-Allow-Private-Network: true\r\n");
                }
            }
            sb.Append("Connection: close\r\n\r\n");
            byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(head, 0, head.Length);
            if (bytes.Length > 0)
            {
                stream.Write(bytes, 0, bytes.Length);
            }
            stream.Flush();
        }
    }

    internal sealed class HttpRequest
    {
        public string Method = "";
        public string Path = "";
        public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string Body = "";
        public string Origin = "";
        public string AccessControlRequestPrivateNetwork = "";
    }

    internal static class NativeMethods
    {
        public const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const int TH32CS_SNAPPROCESS = 0x00000002;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO
        {
            public int cbSize;
            public uint dwTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct PROCESSENTRY32
        {
            public int dwSize;
            public int cntUsage;
            public int th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public int th32ModuleID;
            public int cntThreads;
            public int th32ParentProcessID;
            public int pcPriClassBase;
            public int dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        public sealed class ToolhelpEntry
        {
            public int Pid;
            public int ParentPid;
            public string ExeName;
        }

        private static readonly object ToolhelpLock = new object();
        private static Dictionary<int, ToolhelpEntry> _toolhelp;
        private static long _toolhelpExpires;

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

        [DllImport("user32.dll")]
        public static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern uint PrivateExtractIcons(string fileName, int iconIndex, int cxIcon, int cyIcon, IntPtr[] icons, uint[] iconIds, uint iconCount, uint flags);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetClassLongPtr(IntPtr hWnd, int index);

        [DllImport("user32.dll", EntryPoint = "GetClassLongW", CharSet = CharSet.Unicode)]
        public static extern uint GetClassLong(IntPtr hWnd, int index);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

        public delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hWnd, int flags);

        [DllImport("user32.dll")]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO monitorInfo);

        [DllImport("user32.dll")]
        public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("kernel32.dll")]
        public static extern uint GetTickCount();

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(int access, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateToolhelp32Snapshot(int flags, int processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        public static extern bool Process32First(IntPtr snapshot, ref PROCESSENTRY32 entry);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        public static extern bool Process32Next(IntPtr snapshot, ref PROCESSENTRY32 entry);

        public static string GetWindowText(IntPtr hWnd)
        {
            int length = GetWindowTextLength(hWnd);
            if (length <= 0)
            {
                return "";
            }

            var sb = new StringBuilder(length + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string GetWindowClassName(IntPtr hWnd)
        {
            var sb = new StringBuilder(256);
            GetClassName(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }

        public static IntPtr GetWindowIcon(IntPtr hWnd)
        {
            const int WM_GETICON = 0x007F;
            const int ICON_SMALL = 0;
            const int ICON_BIG = 1;
            const int ICON_SMALL2 = 2;
            const int GCLP_HICON = -14;

            IntPtr icon = SendMessage(hWnd, WM_GETICON, new IntPtr(ICON_BIG), IntPtr.Zero);
            if (icon == IntPtr.Zero)
            {
                icon = SendMessage(hWnd, WM_GETICON, new IntPtr(ICON_SMALL2), IntPtr.Zero);
            }
            if (icon == IntPtr.Zero)
            {
                icon = SendMessage(hWnd, WM_GETICON, new IntPtr(ICON_SMALL), IntPtr.Zero);
            }
            if (icon == IntPtr.Zero)
            {
                try
                {
                    if (IntPtr.Size == 8)
                    {
                        icon = GetClassLongPtr(hWnd, GCLP_HICON);
                    }
                    else
                    {
                        icon = new IntPtr(unchecked((int)GetClassLong(hWnd, GCLP_HICON)));
                    }
                }
                catch
                {
                    icon = IntPtr.Zero;
                }
            }

            return icon;
        }

        public static IntPtr FindCoreWindowChild(IntPtr parent)
        {
            IntPtr found = IntPtr.Zero;
            EnumChildWindows(parent, delegate(IntPtr child, IntPtr lParam)
            {
                string cls = GetWindowClassName(child);
                if (string.Equals(cls, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase))
                {
                    found = child;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static int GetIdleSeconds()
        {
            LASTINPUTINFO info = new LASTINPUTINFO();
            info.cbSize = Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref info))
            {
                return 0;
            }

            uint idle = unchecked(GetTickCount() - info.dwTime);
            return (int)(idle / 1000u);
        }

        public static bool IsFullscreen(IntPtr hwnd)
        {
            RECT rect;
            if (!GetWindowRect(hwnd, out rect))
            {
                return false;
            }

            IntPtr monitor = MonitorFromWindow(hwnd, 2);
            if (monitor == IntPtr.Zero)
            {
                return false;
            }

            MONITORINFO info = new MONITORINFO();
            info.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetMonitorInfo(monitor, ref info))
            {
                return false;
            }

            return Math.Abs(rect.Left - info.rcMonitor.Left) <= 2 &&
                   Math.Abs(rect.Top - info.rcMonitor.Top) <= 2 &&
                   Math.Abs(rect.Right - info.rcMonitor.Right) <= 2 &&
                   Math.Abs(rect.Bottom - info.rcMonitor.Bottom) <= 2;
        }

        public static bool IsShellNoiseProcess(string process, string windowClass)
        {
            if (string.Equals(process, "StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(process, "SearchHost.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(process, "SearchApp.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(process, "ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(process, "TextInputHost.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(process, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(windowClass, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(windowClass, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(windowClass, "NotifyIconOverflowWindow", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(windowClass, "TopLevelWindowForOverflowXamlIsland", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public static string GetProcessPath(int pid)
        {
            IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero)
            {
                return "";
            }

            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(handle, 0, sb, ref size))
                {
                    return sb.ToString();
                }
                return "";
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        public static ToolhelpEntry GetToolhelpEntry(int pid)
        {
            EnsureToolhelp();
            ToolhelpEntry entry;
            if (_toolhelp != null && _toolhelp.TryGetValue(pid, out entry))
            {
                return entry;
            }
            return null;
        }

        private static void EnsureToolhelp()
        {
            long now = Program.NowMs();
            lock (ToolhelpLock)
            {
                if (_toolhelp != null && _toolhelpExpires > now)
                {
                    return;
                }

                var map = new Dictionary<int, ToolhelpEntry>();
                IntPtr snapshot = IntPtr.Zero;
                try
                {
                    snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
                    if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
                    {
                        return;
                    }

                    var entry = new PROCESSENTRY32();
                    entry.dwSize = Marshal.SizeOf(typeof(PROCESSENTRY32));
                    if (Process32First(snapshot, ref entry))
                    {
                        do
                        {
                            var item = new ToolhelpEntry();
                            item.Pid = entry.th32ProcessID;
                            item.ParentPid = entry.th32ParentProcessID;
                            item.ExeName = entry.szExeFile;
                            map[item.Pid] = item;
                        }
                        while (Process32Next(snapshot, ref entry));
                    }
                }
                finally
                {
                    if (snapshot != IntPtr.Zero && snapshot != new IntPtr(-1))
                    {
                        CloseHandle(snapshot);
                    }
                }

                _toolhelp = map;
                _toolhelpExpires = now + 2000;
            }
        }
    }
}
