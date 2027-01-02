// CommsUnit - an emergency communications station for amateur radio, built on the Dire Wolf software TNC tools.
// (Formerly Dire Wolf Studio.)
// Small host process: runs the Dire Wolf command-line tools, streams their output to a
// local web UI (served on the loopback interface only) and opens that UI in an Edge app window.
// Targets .NET Framework 4.x, which ships with Windows 10 and 11, so no install is needed.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

[assembly: AssemblyTitle("CommsUnit")]
[assembly: AssemblyProduct("CommsUnit")]
[assembly: AssemblyDescription("CommsUnit, an emergency communications station for amateur radio, built on the Dire Wolf software TNC. Imagined by WA7JH, built by Claude.")]
[assembly: AssemblyCompany("Imagined by WA7JH, built by Claude")]
[assembly: AssemblyCopyright("Copyright (C) 2026 Jamie Hughes, WA7JH. GPL v3. Built by Claude. Dire Wolf by John Langner, WB2OSZ.")]
[assembly: AssemblyVersion("3.97.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.6", FrameworkDisplayName = ".NET Framework 4.6")]
[assembly: AssemblyFileVersion("3.97.0.0")]

namespace CommsUnit
{
    static class Program
    {
        public static readonly DateTime Started = DateTime.UtcNow;
        public static readonly string[] Tools = {
            "direwolf", "decode_aprs", "gen_packets", "atest", "kissutil", "text2tt", "tt2text",
            "ttcalc", "ll2utm", "utm2ll", "log2gpx", "cm108", "tnctest", "aclients", "appserver"
        };

        public static string ToolDir;
        public static bool Background;   // started at Windows sign-in: no window, TNC on, stay in the tray
        public static string Token;
        public static readonly string BootId = Guid.NewGuid().ToString("N").Substring(0, 12);   // tells a page this is a new start
        public static int Port;
        public static bool IsWindows = Environment.OSVersion.Platform == PlatformID.Win32NT;
        public static string AppDataDir; public static bool Portable;
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        static int sseClients = 0;
        static DateTime lastClientSeen = Mono.Utc;
        static bool everConnected = false;
        public static void ClientConnected() { Interlocked.Increment(ref sseClients); everConnected = true; lastClientSeen = Mono.Utc; }
        public static void ClientDisconnected() { Interlocked.Decrement(ref sseClients); lastClientSeen = Mono.Utc; }

        public static bool ServiceMode, StartMinimized, TrayOnly; public static string ToolDirArg, MyUrl;
        // 3.24: an unattended station (a server nobody watches): nothing waits on a click; choices are made for it and logged
        public static bool Unattended { get { return Settings.Get("unattended") == "true"; } }
        public static int RunPublic(string[] a) { return Run(a); }
        public static bool SelfTestPublic(string url) { return SelfTest(url); }
        [STAThread]
        static int Main(string[] args)
        {
            long steady = Mono.Ms;   // starts it, before anything looks at the time
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            AppDataDir = Path.Combine(local, "CommsUnit");
            // 3.44: run from a go-kit (portable.txt next to the exe): settings, mail and maps live in the kit's data folder
            Portable = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable.txt"));
            if (Portable) AppDataDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
            if (args.Length == 2 && args[0] == "--shift-clock") return GpsFeed.ShiftArg(args[1]);   // Set the clock now, with the administrator rights Windows just asked for
            if (args.Length == 6 && args[0] == "--check-map") return MapPack.Check(args);   // the release build tests map packs with this
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--data" && i + 1 < args.Length) AppDataDir = args[++i];   // the service: this user's folder
                else if (args[i] == "--service") ServiceMode = true;
            }
            // Formerly Dire Wolf Studio: copy its settings, maps, objects and backups over the first time (the old folder is left as it was).
            string oldDir = Path.Combine(local, "DireWolfStudio"); bool migrated = false;
            try { if (!Directory.Exists(AppDataDir) && Directory.Exists(oldDir)) { CopyDir(oldDir, AppDataDir); migrated = true; } } catch (Exception qx) { Noticed.Note(qx); }
            try { Directory.CreateDirectory(AppDataDir); } catch (Exception qx) { Noticed.Note(qx); }
            Log.Start(Path.Combine(AppDataDir, "studio.log"));
            if (migrated) Log.Write("Copied settings from the Dire Wolf Studio folder (" + oldDir + ")");
            if (IsWindows && Saver.IsSaverStart(args)) { try { return Saver.Run(args); } catch (Exception ex) { Log.Write("Screen saver: " + ex.Message); return 1; } }

            Jobs.DwLogPath = Path.Combine(AppDataDir, "direwolf.log");   // everything Dire Wolf prints, for troubleshooting
            try { if (File.Exists(Jobs.DwLogPath) && new FileInfo(Jobs.DwLogPath).Length > 2 * 1024 * 1024) { File.Copy(Jobs.DwLogPath, Jobs.DwLogPath + ".old", true); File.Delete(Jobs.DwLogPath); } } catch (Exception qx) { Noticed.Note(qx); }
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Fatal(e.ExceptionObject as Exception);
            if (ServiceMode && IsWindows && !Environment.UserInteractive) { Log.Write("Starting as a Windows service"); System.ServiceProcess.ServiceBase.Run(new CuService(args)); return 0; }
            try { return Run(args); }
            catch (Exception ex) { Fatal(ex); return 1; }
        }

        static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) { var n = Path.GetFileName(f); if (n == "instance.txt") continue; try { File.Copy(f, Path.Combine(to, n), false); } catch (Exception qx) { Noticed.Note(qx); } }
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }

        static void Fatal(Exception ex)
        {
            Log.Write("FATAL: " + ex);
            Jobs.KillAll();
            if (IsWindows && !ServiceMode)
            {
                try
                {
                    System.Windows.Forms.MessageBox.Show(
                        "CommsUnit stopped because of an error:\n\n" + (ex == null ? "unknown" : ex.Message) +
                        "\n\nDetails are in " + Log.FilePath, "CommsUnit",
                        System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
                }
                catch (Exception qx) { Noticed.Note(qx); }
            }
            Environment.Exit(1);
        }

        static int Run(string[] args)
        {
            bool openBrowser = true;
            int fixedPort = 0;
            string toolArg = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--no-browser") openBrowser = false;
                else if (args[i] == "--port" && i + 1 < args.Length) fixedPort = int.Parse(args[++i]);
                else if (args[i] == "--tools" && i + 1 < args.Length) toolArg = args[++i];
                else if (args[i] == "--token" && i + 1 < args.Length) Token = args[++i];
                else if (args[i] == "--fake-devices") Devices.Fake = true;
                else if (args[i] == "--background") Background = true;
                else if (args[i] == "--minimized") StartMinimized = true;
                else if (args[i] == "--tray") TrayOnly = true;
                else if (args[i] == "--service") { ServiceMode = true; Background = true; openBrowser = false; }
                else if (args[i] == "--data" && i + 1 < args.Length) i++;
            }
            ToolDirArg = toolArg;
            Log.Write("Starting CommsUnit " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + " on " + Environment.OSVersion + ", .NET " + Environment.Version + ", exe in " + AppDomain.CurrentDomain.BaseDirectory);

            if (IsWindows)
            {
                try { SetProcessDPIAware(); } catch (Exception qx) { Noticed.Note(qx); }
                try { System.Windows.Forms.Application.EnableVisualStyles(); } catch (Exception qx) { Noticed.Note(qx); }
            }

            // Just restarted (an update, or Restart the service): the same address and token as before.
            bool restarted = Updater.TakeRestart(ref fixedPort);
            if (restarted) Log.Write("Restarted: taking back port " + fixedPort);

            // CommsUnit is installed as a Windows service (3.17): a copy started by the tray icon, at sign-in or from the
            // shortcut never starts a second station. It waits for the service to answer, then shows its tray icon or window.
            if (!restarted && !ServiceMode && IsWindows && (openBrowser || TrayOnly || Background))
            {
                string svcState = "none"; try { svcState = Convert.ToString(WinService.Status()["state"]); } catch (Exception qx) { Noticed.Note(qx); }
                if (svcState != "none" && Background) try { if (Startup.Enabled) { Startup.Enabled = false; Log.Write("The CommsUnit service is installed: turned off the old \"start at sign-in\" (the service starts the station; the tray icon shows at sign-in)"); } } catch (Exception qx) { Noticed.Note(qx); }
                if (svcState == "running" || svcState == "starting")
                {
                    string instPath = Path.Combine(AppDataDir, "instance.txt"); bool up = false;
                    for (int i = 0; i < 120 && !up; i++)
                    {
                        string cur = ""; try { cur = File.ReadAllText(instPath).Trim(); } catch (Exception qx) { Noticed.Note(qx); }
                        up = cur.Length > 0 && SelfTest(cur);
                        if (!up) { if (i == 0) Log.Write("Waiting for the CommsUnit service to answer"); Thread.Sleep(1000); }
                    }
                    if (!up)
                    {
                        Log.Write("The CommsUnit service didn't answer within 2 minutes; not starting a second station");
                        if (!(TrayOnly || Background)) System.Windows.Forms.MessageBox.Show("CommsUnit is running as a Windows service, but it isn't answering yet. Try again in a minute; if it keeps happening, restart the CommsUnit service in Windows Services.", "CommsUnit");
                        return 0;
                    }
                }
                else if (svcState != "none" && (TrayOnly || Background))
                {
                    Log.Write("The CommsUnit service is installed but " + svcState + "; not starting a second station at sign-in");
                    return 0;
                }
            }

            // If another copy is already running and answering, just show its window. When that copy is the Windows
            // service, this one stays as its tray icon (one per signed-in person).
            string instFile = Path.Combine(AppDataDir, "instance.txt");
            if (!restarted && (openBrowser || TrayOnly || Background) && !ServiceMode && File.Exists(instFile))
            {
                string old = "";
                try { old = File.ReadAllText(instFile).Trim(); } catch (Exception qx) { Noticed.Note(qx); }
                if (old.Length > 0 && SelfTest(old))
                {
                    bool svc = false;
                    try { var u = new Uri(old); using (var wc = new WebClient()) svc = wc.DownloadString("http://127.0.0.1:" + u.Port + "/api/service" + u.Query).Contains("\"thisIsService\":true"); } catch (Exception qx) { Noticed.Note(qx); }
                    if (svc && IsWindows && Settings.Get("svcTray") != "false") { Log.Write("The Windows service is running; showing its tray icon" + (TrayOnly || Background ? "" : " and opening its window")); ServiceTray.Run(!(TrayOnly || Background)); return 0; }
                    if (Background || TrayOnly) { Log.Write("Already running; background start skipped."); return 0; }
                    Log.Write("Another copy is running at " + old + "; opening its window.");
                    Ui.Launch(old);
                    return 0;
                }
                if (TrayOnly) { Log.Write("--tray: CommsUnit isn't running; nothing to show"); return 0; }
            }

            if (ServiceMode && !restarted && File.Exists(instFile))
            {
                string old = ""; try { old = File.ReadAllText(instFile).Trim(); } catch (Exception qx) { Noticed.Note(qx); }
                if (old.Length > 0 && SelfTest(old))
                {
                    Log.Write("Service: a copy started by hand is running; asking it to hand over");
                    try { var u = new Uri(old); using (var wc = new WebClient()) { wc.Headers["Content-Type"] = "application/json"; wc.UploadString("http://127.0.0.1:" + u.Port + "/api/service" + u.Query, "{\"action\":\"handover\"}"); } } catch (Exception ex) { Log.Write("Service: handover request failed: " + ex.Message); }
                    Thread.Sleep(6000);
                }
            }
            ToolDir = toolArg ?? (Portable ? null : Settings.Get("toolDir"));   // a portable CommsUnit uses the Dire Wolf beside it
            if (ToolDir == null || !HasTool(ToolDir, "direwolf")) ToolDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!HasTool(ToolDir, "direwolf"))
            {
                // Common layout: the studio exe sits next to (or one level above) the direwolf folder.
                foreach (var d in SafeDirs(AppDomain.CurrentDomain.BaseDirectory))
                    if (HasTool(d, "direwolf")) { ToolDir = d; break; }
            }
            ToolDir = ToolDir.TrimEnd('\\', '/');
            try { foreach (var cf in Directory.GetFiles(ToolDir, "*.conf")) ConfMeta.Migrate(cf); } catch (Exception qx) { Noticed.Note(qx); }
            Log.Write("Dire Wolf folder: " + ToolDir + (HasTool(ToolDir, "direwolf") ? "" : " (direwolf not found here)"));

            if (Token == null)
            {
                var rnd = new byte[16];
                new System.Security.Cryptography.RNGCryptoServiceProvider().GetBytes(rnd);
                Token = BitConverter.ToString(rnd).Replace("-", "").ToLowerInvariant();
            }

            var server = new HttpServer();
            if (restarted)
            {
                // the old copy may still be letting go of the port
                for (int t = 0; ; t++) { try { Port = server.Start(fixedPort); break; } catch (Exception ex) { if (t >= 40) { if (SelfTest("http://127.0.0.1:" + fixedPort + "/?t=" + Token)) { Log.Write("Another copy already took over port " + fixedPort + " after the restart; closing this one"); return 0; } Log.Write("Couldn't take back port " + fixedPort + ": " + ex.Message); Port = server.Start(0); break; } Thread.Sleep(500); } }
            }
            else Port = server.Start(fixedPort);
            string url = "http://127.0.0.1:" + Port + "/?t=" + Token; MyUrl = url;
            Log.Write("Listening on 127.0.0.1:" + Port);
            ObjectBeacons.Init(); KillQueue.Init(); AcBeacons.Init(); MsgHost.Init(); Net.Init(); LightList.Init();
            IsCache.Init(); RfCache.Init(); History.Init(); AcTypes.Init(); Addr.Init();
            IsBeacon.Init();
            AprsIs.AutoStart();
            Adsb.AutoStart();
            AcRegistry.Init(); Shares.Init(); Quakes.Init(); MyMaps.Init(); IncDocs.Init();
            Ais.AutoStart();
            Drones.AutoStart();
            Sdr.AutoStart();
            try { File.WriteAllText(instFile, url); } catch (Exception qx) { Noticed.Note(qx); }

            if (!SelfTest(url))
            {
                Log.Write("Self-test failed: could not load the page from 127.0.0.1:" + Port);
                if (IsWindows && !ServiceMode)
                    System.Windows.Forms.MessageBox.Show(
                        "CommsUnit started its local server on 127.0.0.1:" + Port + " but could not reach it.\n\n" +
                        "Security software on this computer may be blocking local connections for programs that aren't signed. " +
                        "Ask your IT team to allow CommsUnit.exe, or try running it from a different folder.\n\nLog: " + Log.FilePath,
                        "CommsUnit", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
            }
            else Log.Write("Self-test OK");

            DeviceWatch.Init(); GpsFeed.Init(); PiGps.Apply(); Ais.TidyOnce();
            try { Connections.Migrate(); } catch (Exception ex) { Log.Write("Connections: couldn't move to the 3.32 layout: " + ex.Message); }
            // A serial KISS TNC that's been set up starts on its own, like Dire Wolf with a sound card.
            if (Background || Settings.Get("autoStart") == "true" || (KissTnc.Enabled && !string.IsNullOrEmpty(Settings.Get("kissCom")) && Settings.Get("kissAuto") != "false"))
            {
                try { Jobs.StartTnc(); Log.Write("Started the TNC automatically"); }
                catch (Exception ex) { Log.Write("Automatic TNC start failed: " + ex.Message); }
            }

            if (openBrowser && !Background)
            {
                // After an update or restart, the window that was open reconnects by itself; open a new one only if
                // none comes back (otherwise there'd be two windows).
                // 3.46.3: a minimized window can take minutes to notice, so one that's still there counts too, and stays as it is.
                if (restarted) new Thread(() =>
                {
                    for (int i = 0; i < 60 && Ui.PageLoads == 0 && !WindowsOpen; i++) Thread.Sleep(500);
                    if (Ui.PageLoads > 0 || WindowsOpen) { Log.Write("Restarted: the open window reconnected"); Ui.Remember(url); }
                    else if (OwnWin.Find(false) != IntPtr.Zero) Log.Write("Restarted: the window is still open and hasn't reconnected yet; leaving it as it is");
                    else Ui.Launch(url);
                }) { IsBackground = true }.Start();
                else Ui.Launch(url);
            }

            if (IsWindows && openBrowser) Tray.Run(url);   // message loop until the window closes or Quit is chosen
            else
            {
                while (true) Thread.Sleep(1000);
            }

            Log.Write("Exiting");
            Jobs.KillAll();
            try { File.Delete(instFile); } catch (Exception qx) { Noticed.Note(qx); }
            return 0;
        }

        // Should the app exit? True a few seconds after the last window closes.
        public static bool KeepRunning { get { return Background || ServiceMode || Settings.Get("keepRunning") == "true"; } }
        public static bool WindowsOpen { get { return sseClients > 0; } }
        public static bool WindowClosed
        {
            get { return everConnected && sseClients <= 0 && (Mono.Utc - lastClientSeen).TotalSeconds > 8; }
        }
        public static bool ShouldExit()
        {
            if (KeepRunning) return false;                 // stays in the tray until Quit
            return WindowClosed;
        }

        // Load our own page over the loopback interface to prove the server answers.
        static bool SelfTest(string url)
        {
            try
            {
                var u = new Uri(url);
                using (var c = new TcpClient())
                {
                    var ar = c.BeginConnect(IPAddress.Loopback, u.Port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(3000)) return false;
                    c.EndConnect(ar);
                    c.ReceiveTimeout = 3000;
                    var st = c.GetStream();
                    var req = Encoding.ASCII.GetBytes("GET /api/ping" + u.Query + " HTTP/1.1\r\nHost: 127.0.0.1:" + u.Port + "\r\nConnection: close\r\n\r\n");
                    st.Write(req, 0, req.Length);
                    var buf = new byte[64];
                    int n = st.Read(buf, 0, buf.Length);
                    return n > 12 && Encoding.ASCII.GetString(buf, 0, n).StartsWith("HTTP/1.1 200");
                }
            }
            catch (Exception ex) { Log.Write("Self-test error: " + ex.Message); return false; }
        }

        static IEnumerable<string> SafeDirs(string root)
        {
            var list = new List<string>();
            try { list.AddRange(Directory.GetDirectories(root)); } catch (Exception qx) { Noticed.Note(qx); }
            try { var p = Directory.GetParent(root.TrimEnd('\\', '/')); if (p != null) list.Add(p.FullName); } catch (Exception qx) { Noticed.Note(qx); }
            return list;
        }

        public static bool HasTool(string dir, string tool)
        {
            try { return File.Exists(ToolPath(dir, tool)); } catch { return false; }
        }

        public static string ToolPath(string dir, string tool)
        {
            return Path.Combine(dir, IsWindows ? tool + ".exe" : tool);
        }

        public static string ResolvePath(string p)
        {
            if (string.IsNullOrEmpty(p)) return ToolDir;
            p = Environment.ExpandEnvironmentVariables(p);
            return Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(ToolDir, p));
        }
    }

    // ---------------------------------------------------------------- log file
    static class Log
    {
        public static string FilePath;
        static readonly object gate = new object();
        public static void Start(string path)
        {
            FilePath = path;
            try { if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path); } catch { }
        }
        public static void Write(string msg)
        {
            msg = Shares.Mask(msg);
            try { lock (gate) File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine); } catch { }
            try { Console.WriteLine(msg); } catch { }
        }
    }

    // 3.60.0: problems CommsUnit works around by itself. Each is counted with where it happened and the last message, for the
    // problem report; nothing is shown for them, and the log isn't filled with them.
    static class Noticed
    {
        class Seen { public long N; public string Last; public DateTime At; }
        static readonly Dictionary<string, Seen> all = new Dictionary<string, Seen>();
        public static void Note(Exception ex, [System.Runtime.CompilerServices.CallerMemberName] string who = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            try
            {
                string k = who + " (" + line + ")";
                lock (all) { Seen v; if (!all.TryGetValue(k, out v)) all[k] = v = new Seen(); v.N++; v.At = DateTime.Now; v.Last = ex.GetType().Name + ": " + ex.Message; }
            }
            catch { }
        }
        public static List<string> Lines()
        {
            lock (all) return all.OrderByDescending(x => x.Value.At).Take(80).Select(x => x.Value.N + " x  " + x.Value.At.ToString("HH:mm:ss") + "  " + x.Key + "  " + (x.Value.Last.Length > 200 ? x.Value.Last.Substring(0, 200) : x.Value.Last).Replace("\r", " ").Replace("\n", " ")).ToList();
        }
    }

    // 3.60.0: the problem report: versions, what's connected, what went wrong, and the end of the log, as plain text to paste to
    // whoever is helping. Secrets are taken out twice: only settings known to be harmless are listed, and every saved
    // password, key and PIN is searched for in the whole text and blanked.
    static class ProblemReport
    {
        static readonly System.Text.RegularExpressions.Regex Secret = new System.Text.RegularExpressions.Regex("pass|pin|token|secret|licen|^wlMps$|key", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static readonly string[] Plain = { "acTypeLookup", "adsb", "adsbMode", "adsbSource", "aisProto", "aisShow", "aisSource", "aisWebOn", "autoAnswer", "autoRestart", "autoStart", "clock", "clockSecs", "clockUtc", "digiMode", "droneSource", "gpsClock", "gpsCom", "gpsFollow", "gpsShare", "gpsSmart", "gpsTrack", "historyDays", "igOn", "igTx",
            "isRxConn", "isTx", "keepRunning", "kissBaud", "linkOn", "mapPackMode", "offlineMode", "purpose", "shareOn", "sharePort", "stdPorts", "svcTray", "tncType", "unattended", "units", "updAuto", "wlAprsShare", "wlArdop", "wlAuto", "wlVia", "wxOn" };
        static string Scrub(string t)
        {
            foreach (var kv in Settings.All())
            {
                if (!Secret.IsMatch(kv.Key) || kv.Value == null) continue; string v = kv.Value.ToString().Trim();
                if (v.Length >= 4 && v != "true" && v != "false") t = t.Replace(v, "[hidden]");
            }
            if (Program.Token != null && Program.Token.Length >= 8) t = t.Replace(Program.Token, "[hidden]");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"([?&](?:t|pin|token|key|pass\w*)=)[^&\s""']+", "$1[hidden]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            t = System.Text.RegularExpressions.Regex.Replace(t, @"\b(pass(?:word|code)?|pin|passphrase|registration(?: key| code)?|IGLOGIN\s+\S+)(\s*[:=]\s*|\s+(?=[A-Z0-9-]*\d))\S+", "$1$2[hidden]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            t = System.Text.RegularExpressions.Regex.Replace(t, @"(?<![\d.:])(-?\d{1,3}\.\d)\d{2,}(?=[^\d.]|$)", "$1");   // positions to about 6 miles
            t = System.Text.RegularExpressions.Regex.Replace(t, @"\b\d{4}\.\d{2}[NS](.)\d{5}\.\d{2}[EW]", "[position]");
            try { var h = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); if (!string.IsNullOrEmpty(h) && h.Length > 4) t = t.Replace(h, "[your folder]"); } catch (Exception qx) { Noticed.Note(qx); }
            return t;
        }
        public static string Text()
        {
            var b = new StringBuilder(); Action<string> line = x => b.Append(x).Append('\n');
            Action<string, Action> part = (name, f) => { line(""); line("== " + name); try { f(); } catch (Exception ex) { line("(couldn't read this: " + ex.Message + ")"); } };
            line("CommsUnit " + Updater.CurrentText + " problem report, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " (" + DateTime.UtcNow.ToString("HH:mm") + " UTC)");
            line(Environment.OSVersion + (Environment.Is64BitProcess ? ", 64-bit" : ", 32-bit") + (Program.ServiceMode ? ", running as a Windows service" : "") + ", up " + Math.Round((DateTime.Now - Process.GetCurrentProcess().StartTime).TotalHours, 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " h, " + Process.GetCurrentProcess().WorkingSet64 / 1048576 + " MB");
            part("Radio", () => line("TNC " + (Jobs.TncRunning ? "running" : "stopped") + ", kind " + (Settings.Get("tncType") ?? "Dire Wolf")));
            part("Connections", () => { foreach (var g in new[] { "services", "local" }) { var st = Net.Status(); if (st.ContainsKey(g)) foreach (var o in (System.Collections.IEnumerable)st[g]) { var d = o as Dictionary<string, object>; if (d == null) continue; Func<string, string> v = k => d.ContainsKey(k) && d[k] != null ? d[k].ToString() : ""; if (v("state") != "unused") line(v("label") + ": " + v("state") + (v("detail").Length > 0 ? " (" + v("detail") + ")" : "") + (v("err").Length > 0 ? " " + v("err") : "")); } } });
            part("Settings", () => { var all = Settings.All(); foreach (var k in Plain) if (all.ContainsKey(k) && all[k] != null && all[k].ToString().Length > 0) line(k + " = " + all[k]); });
            part("Worked around by itself", () => { var l = Noticed.Lines(); if (l.Count == 0) line("Nothing"); foreach (var x in l) line(x); });
            part("End of the log", () =>
            {
                string txt; using (var fs = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { fs.Seek(-Math.Min(fs.Length, 30000), SeekOrigin.End); using (var sr = new StreamReader(fs, Encoding.UTF8)) txt = sr.ReadToEnd(); }
                var ls = txt.Replace("\r", "").Split('\n'); foreach (var x in ls.Skip(Math.Max(1, ls.Length - 200))) line(x);
            });
            return Scrub(b.ToString());
        }
    }

    // ---------------------------------------------------------------- start with Windows
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool Enabled
        {
            get
            {
                if (!Program.IsWindows) return Settings.Get("runAtLogin") == "true";
                try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && (k.GetValue("CommsUnit") != null || k.GetValue("DireWolfStudio") != null); }
                catch { return false; }
            }
            set
            {
                if (!Program.IsWindows) { Settings.Set("runAtLogin", value ? "true" : "false"); return; }
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    k.DeleteValue("DireWolfStudio", false);   // the old name
                    if (value) k.SetValue("CommsUnit", "\"" + Assembly.GetExecutingAssembly().Location + "\" --background");
                    else k.DeleteValue("CommsUnit", false);
                }
            }
        }
        // Formerly Dire Wolf Studio: if it was set to start at sign-in, point that at CommsUnit instead.
        public static void Migrate()
        {
            if (!Program.IsWindows) return;
            try { bool old; using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) old = k != null && k.GetValue("DireWolfStudio") != null; if (old) Enabled = true; } catch (Exception qx) { Noticed.Note(qx); }
        }
    }

    // ---------------------------------------------------------------- tray icon (Windows)
    static class Tray
    {
        static System.Windows.Forms.NotifyIcon current;
        public static void Hide() { var i = current; if (i != null) try { i.Visible = false; } catch (Exception qx) { Noticed.Note(qx); } }
        public static void Run(string url)
        {
            TaskbarId.Start();
            var ctx = new System.Windows.Forms.ApplicationContext();
            var icon = new System.Windows.Forms.NotifyIcon(); current = icon;
            try { icon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location); } catch { icon.Icon = System.Drawing.SystemIcons.Application; }
            icon.Text = "CommsUnit";
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open CommsUnit", null, (s, e) => Ui.Launch(url));
            menu.Items.Add("Open in my web browser", null, (s, e) => { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception qx) { Noticed.Note(qx); } });
            menu.Items.Add("Show log file", null, (s, e) => { try { Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true }); } catch (Exception qx) { Noticed.Note(qx); } });
            menu.Items.Add("Show Dire Wolf's log", null, (s, e) => { try { if (Jobs.DwLogPath != null && File.Exists(Jobs.DwLogPath)) Process.Start(new ProcessStartInfo(Jobs.DwLogPath) { UseShellExecute = true }); } catch (Exception qx) { Noticed.Note(qx); } });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Start or stop the TNC", null, (s, e) => { try { if (Jobs.TncRunning) Jobs.StopTnc(); else Jobs.StartTnc(); } catch (Exception ex) { Log.Write("Tray TNC toggle: " + ex.Message); } });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Quit (stops the TNC)", null, (s, e) => ctx.ExitThread());
            icon.ContextMenuStrip = menu;
            icon.DoubleClick += (s, e) => Ui.Launch(url);
            icon.Visible = true;

            var timer = new System.Windows.Forms.Timer { Interval = 1000 };
            bool told = false;
            timer.Tick += (s, e) =>
            {
                if (Program.ShouldExit()) { Log.Write("Window closed"); ctx.ExitThread(); return; }
                if (Program.WindowClosed && !told)
                {
                    told = true;
                    try { icon.ShowBalloonTip(6000, "CommsUnit is still running", Jobs.TncRunning ? "The TNC keeps running. Right-click this icon to open the window or quit." : "Right-click this icon to open the window or quit.", System.Windows.Forms.ToolTipIcon.Info); } catch (Exception qx) { Noticed.Note(qx); }
                }
                if (!Program.WindowClosed) told = false;
            };
            timer.Start();
            System.Windows.Forms.Application.Run(ctx);
            timer.Stop();
            icon.Visible = false;
            icon.Dispose();
        }
    }

    // ---------------------------------------------------------------- USB sound adapters (cm108 list + friendly names)
    static class Adapters
    {
        static readonly System.Text.RegularExpressions.Regex Row = new System.Text.RegularExpressions.Regex(@"^(\*\*|  )?\s*([0-9a-fA-F]{4})\s+([0-9a-fA-F]{4})\s+(.*?)\s+(\\\\\?\\hid\S*)\s*$");

        public static string Chip(int vid, int pid)
        {
            if (vid == 0x0d8c)
            {
                if (pid >= 0x08 && pid <= 0x0f) return "C-Media CM108/CM119";
                switch (pid) { case 0x12: return "C-Media CM108B"; case 0x13: return "C-Media CM119B"; case 0x139: return "C-Media CM108AH"; case 0x13a: return "C-Media CM119A"; case 0x13c: return "C-Media CM108AH"; }
                return "C-Media";
            }
            if (vid == 0x0c76) return "SSS1621/1623";
            if (vid == 0x1209 && pid == 0x7388) return "AIOC (All-In-One Cable)";
            if (vid == 0x08bb) return "TI/Burr-Brown USB Audio CODEC";
            return null;
        }

        // "\\?\hid#vid_0d8c&pid_0012&mi_03#7&2a5c3d1&0&0000#{...}" -> "7&2A5C3D1&0" (the USB device both share)
        static string ParentFromHid(string path)
        {
            var parts = path.Split(new[] { '#' });
            if (parts.Length < 3) return null;
            string inst = parts[2]; int k = inst.LastIndexOf('&');
            return (k > 0 ? inst.Substring(0, k) : inst).ToUpperInvariant();
        }
        static string ParentFromHw(string hw)
        {
            int k = hw.LastIndexOf('\\'); if (k < 0) return null;
            string inst = hw.Substring(k + 1); int a = inst.LastIndexOf('&');
            return (a > 0 ? inst.Substring(0, a) : inst).ToUpperInvariant();
        }
        static bool VidPid(string hw, int vid, int pid)
        {
            string u = (hw ?? "").ToUpperInvariant();
            return u.Contains("VID_" + vid.ToString("X4")) && u.Contains("PID_" + pid.ToString("X4"));
        }

        public static Dictionary<string, object> List()
        {
            var lines = new List<string>(); string error = null;
            if (Devices.Fake)
            {
                lines.Add("** 0d8c 0012  USB PnP Sound Device             \\\\?\\hid#vid_0d8c&pid_0012&mi_03#7&2a5c3d1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}");
                lines.Add("   046d c52b  USB Receiver                     \\\\?\\hid#vid_046d&pid_c52b&mi_00#8&1f2e3d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}");
                lines.Add("** 0d8c 013a  USB Audio Device                 \\\\?\\hid#vid_0d8c&pid_013a&mi_03#7&99aa11&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}");
                lines.Add("   08bb 2901  USB Audio CODEC                  \\\\?\\hid#vid_08bb&pid_2901&mi_03#6&11ab22&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}");
            }
            else
            {
                try
                {
                    string exe = Program.ToolPath(Program.ToolDir, "cm108");
                    if (!File.Exists(exe)) error = "cm108 isn't in the Dire Wolf folder.";
                    else
                    {
                        var psi = new ProcessStartInfo(exe, "") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Program.ToolDir };
                        using (var p = Process.Start(psi))
                        {
                            var outTask = p.StandardOutput.ReadToEndAsync();
                            if (!p.WaitForExit(10000)) { try { p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } }
                            lines.AddRange(outTask.Result.Replace("\r", "").Split(new[] { '\n' }));
                        }
                    }
                }
                catch (Exception ex) { error = ex.Message; }
            }

            var dev = Devices.Get();
            var ins = (List<object>)dev["inputs"]; var outs = (List<object>)dev["outputs"];
            var adapters = new List<object>();
            foreach (var line in lines)
            {
                var m = Row.Match(line);
                if (!m.Success) continue;
                int vid = Convert.ToInt32(m.Groups[2].Value, 16), pid = Convert.ToInt32(m.Groups[3].Value, 16);
                string product = m.Groups[4].Value.Trim(), path = m.Groups[5].Value;
                bool good = m.Groups[1].Value == "**";
                string chip = Chip(vid, pid);
                bool audioish = good || chip != null || System.Text.RegularExpressions.Regex.IsMatch(product, "audio|sound|codec|pnp|aioc|all-in-one|signalink|radio", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!audioish) continue;
                string parent = ParentFromHid(path);
                Func<object, bool> mine = o =>
                {
                    var d = (Dictionary<string, object>)o; object hw; if (!d.TryGetValue("hw", out hw)) return false;
                    string h = (string)hw; string pp = ParentFromHw(h);
                    return (parent != null && pp != null && pp == parent) || false;
                };
                var mi = ins.Where(mine).ToList(); var mo = outs.Where(mine).ToList();
                if (mi.Count == 0 && mo.Count == 0)   // no exact match: fall back to the same VID/PID, if that's unique
                {
                    Func<object, bool> sameId = o => { var d = (Dictionary<string, object>)o; object hw; return d.TryGetValue("hw", out hw) && VidPid((string)hw, vid, pid); };
                    var ci = ins.Where(sameId).ToList(); var co = outs.Where(sameId).ToList();
                    if (ci.Count <= 1 && co.Count <= 1) { mi = ci; mo = co; }
                }
                adapters.Add(new Dictionary<string, object> {
                    { "vid", vid.ToString("x4") }, { "pid", pid.ToString("x4") }, { "product", product }, { "chip", chip ?? product },
                    { "gpio", good }, { "hid", path }, { "inputs", mi }, { "outputs", mo } });
            }
            return new Dictionary<string, object> { { "adapters", adapters }, { "raw", lines }, { "error", error } };
        }
    }

    // ---------------------------------------------------------------- a steady tone on one sound card (3.46.3)
    class TonePlayer : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }
        [DllImport("winmm.dll")] static extern uint waveOutOpen(out IntPtr h, UIntPtr dev, ref WAVEFORMATEX f, IntPtr cb, IntPtr inst, uint fl);
        [DllImport("winmm.dll")] static extern uint waveOutPrepareHeader(IntPtr h, IntPtr hdr, uint n);
        [DllImport("winmm.dll")] static extern uint waveOutUnprepareHeader(IntPtr h, IntPtr hdr, uint n);
        [DllImport("winmm.dll")] static extern uint waveOutWrite(IntPtr h, IntPtr hdr, uint n);
        [DllImport("winmm.dll")] static extern uint waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern uint waveOutClose(IntPtr h);
        const int Rate = 48000, N = 2400, Count = 4;   // 50 ms a buffer, four in the queue
        IntPtr h; readonly IntPtr[] hdr = new IntPtr[Count], buf = new IntPtr[Count]; volatile bool stop; Thread th; double ph;
        static int Number(string name)
        {
            int byStart = -1;
            foreach (Dictionary<string, object> d in (List<object>)Devices.Get()["outputs"])
            {
                string n = Convert.ToString(d["name"]), full = Convert.ToString(d.ContainsKey("full") ? d["full"] : "");
                if (n == name || full == name) return Convert.ToInt32(d["num"]);
                if (byStart < 0 && name.Length > 0 && n.StartsWith(name.Length > 31 ? name.Substring(0, 31) : name)) byStart = Convert.ToInt32(d["num"]);
            }
            return byStart;
        }
        public TonePlayer(string name, double hz)
        {
            if (Devices.Fake) return;
            int num = Number(name ?? ""); if (num < 0) throw new Exception("Couldn't find the sound card " + name + " in Windows.");
            WAVEFORMATEX f = new WAVEFORMATEX(); uint rc = 1; int ch = 1;
            foreach (int c in new[] { 1, 2 }) { ch = c; f = new WAVEFORMATEX { wFormatTag = 1, nChannels = (ushort)c, nSamplesPerSec = Rate, wBitsPerSample = 16, nBlockAlign = (ushort)(2 * c), nAvgBytesPerSec = (uint)(Rate * 2 * c) }; rc = waveOutOpen(out h, new UIntPtr((uint)num), ref f, IntPtr.Zero, IntPtr.Zero, 0); if (rc == 0) break; }
            if (rc != 0) { h = IntPtr.Zero; throw new Exception(rc == 4 ? name + " is in use by another program." : "Couldn't open " + name + " (code " + rc + ")."); }
            int size = Marshal.SizeOf(typeof(WAVEHDR)), bytes = N * 2 * ch, fl = (int)Marshal.OffsetOf(typeof(WAVEHDR), "dwFlags");
            for (int i = 0; i < Count; i++)
            {
                buf[i] = Marshal.AllocHGlobal(bytes); hdr[i] = Marshal.AllocHGlobal(size);
                Marshal.StructureToPtr((object)new WAVEHDR { lpData = buf[i], dwBufferLength = (uint)bytes }, hdr[i], false);
                waveOutPrepareHeader(h, hdr[i], (uint)size); Fill(buf[i], ch, hz); waveOutWrite(h, hdr[i], (uint)size);
            }
            th = new Thread(() =>
            {
                int i = 0;
                while (!stop)
                {
                    if ((Marshal.ReadInt32(hdr[i], fl) & 1) == 0) { Thread.Sleep(5); continue; }   // not played yet
                    Fill(buf[i], ch, hz); waveOutWrite(h, hdr[i], (uint)size); i = (i + 1) % Count;
                }
            }) { IsBackground = true, Name = "tone", Priority = ThreadPriority.AboveNormal };
            th.Start();
        }
        void Fill(IntPtr p, int ch, double hz)
        {
            var s = new short[N * ch];   // half scale, like Dire Wolf's packets
            for (int i = 0; i < N; i++) { short v = (short)(16000 * Math.Sin(ph)); ph += 2 * Math.PI * hz / Rate; if (ph > 2 * Math.PI) ph -= 2 * Math.PI; for (int c = 0; c < ch; c++) s[i * ch + c] = v; }
            Marshal.Copy(s, 0, p, s.Length);
        }
        public void Dispose()
        {
            stop = true; if (th != null) th.Join(1000); if (h == IntPtr.Zero) return;
            waveOutReset(h); int size = Marshal.SizeOf(typeof(WAVEHDR));
            for (int i = 0; i < Count; i++) { waveOutUnprepareHeader(h, hdr[i], (uint)size); Marshal.FreeHGlobal(hdr[i]); Marshal.FreeHGlobal(buf[i]); }
            waveOutClose(h); h = IntPtr.Zero;
        }
    }

    // ---------------------------------------------------------------- live input levels, to tell which sound card the radio is on
    static class Levels
    {
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }
        [DllImport("winmm.dll")] static extern uint waveInOpen(out IntPtr hwi, UIntPtr uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
        [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")] static extern uint waveInAddBuffer(IntPtr hwi, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")] static extern uint waveInStart(IntPtr hwi);
        [DllImport("winmm.dll")] static extern uint waveInReset(IntPtr hwi);
        [DllImport("winmm.dll")] static extern uint waveInClose(IntPtr hwi);
        static int fakeTick = 0;

        // Sample every recording device for about a third of a second, all at once.
        public static Dictionary<string, object> All()
        {
            var devs = (List<object>)Devices.Get()["inputs"];
            var result = new List<object>();
            if (Devices.Fake)
            {
                fakeTick++;
                var rnd = new Random();
                foreach (Dictionary<string, object> d in devs)
                {
                    var r = new Dictionary<string, object>(d);
                    int n = Convert.ToInt32(d["num"]);
                    r["level"] = n == 3 ? ((fakeTick / 3) % 2 == 0 ? 40 + rnd.Next(30) : 3) : rnd.Next(4);
                    result.Add(r);
                }
                return new Dictionary<string, object> { { "inputs", result } };
            }
            var threads = new List<Thread>();
            foreach (Dictionary<string, object> d in devs)
            {
                var r = new Dictionary<string, object>(d);
                result.Add(r);
                int num = Convert.ToInt32(d["num"]);
                var t = new Thread(() =>
                {
                    string err;
                    int lvl = Peak(num, out err);
                    lock (r) { r["level"] = lvl; if (err != null) r["error"] = err; }
                }) { IsBackground = true };
                threads.Add(t); t.Start();
            }
            foreach (var t in threads) t.Join(2500);
            return new Dictionary<string, object> { { "inputs", result } };
        }

        // 3.39: the loudest peak heard on one recording device over a few seconds (the quick test), or -1.
        public static int Listen(string name, int ms)
        {
            if (Devices.Fake) return name.IndexOf("PnP", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("CODEC", StringComparison.OrdinalIgnoreCase) >= 0 ? 37 : 0;
            var devs = (List<object>)Devices.Get()["inputs"]; int num = -1;
            foreach (Dictionary<string, object> d in devs)
            {
                string n = Convert.ToString(d["name"]), f = Convert.ToString(d.ContainsKey("full") ? d["full"] : "");
                if (n == name || f == name || (int.TryParse(name, out num) && Convert.ToInt32(d["num"]) == num)) { num = Convert.ToInt32(d["num"]); break; }
                num = -1;
            }
            if (num < 0) foreach (Dictionary<string, object> d in devs) if (Convert.ToString(d["name"]).StartsWith(name.Length > 31 ? name.Substring(0, 31) : name)) { num = Convert.ToInt32(d["num"]); break; }
            if (num < 0) return -1;
            int best = -1; var until = Mono.Utc.AddMilliseconds(ms);
            while (Mono.Utc < until) { string err; int p = Peak(num, out err); if (p < 0 && best < 0) return -1; best = Math.Max(best, p); }
            return best;
        }

        // Peak level 0-100 of a short recording from one device, or -1 if it couldn't be opened.
        static int Peak(int device, out string error)
        {
            error = null;
            if (!Program.IsWindows) { error = "Windows only"; return -1; }
            int[][] formats = { new[] { 44100, 1 }, new[] { 48000, 1 }, new[] { 48000, 2 }, new[] { 44100, 2 }, new[] { 22050, 1 } };
            IntPtr h = IntPtr.Zero; WAVEFORMATEX wf = new WAVEFORMATEX(); uint rc = 1;
            foreach (var f in formats)
            {
                wf = new WAVEFORMATEX { wFormatTag = 1, nChannels = (ushort)f[1], nSamplesPerSec = (uint)f[0], wBitsPerSample = 16, nBlockAlign = (ushort)(2 * f[1]), nAvgBytesPerSec = (uint)(f[0] * 2 * f[1]), cbSize = 0 };
                rc = waveInOpen(out h, new UIntPtr((uint)device), ref wf, IntPtr.Zero, IntPtr.Zero, 0);
                if (rc == 0) break;
            }
            if (rc != 0) { error = rc == 4 ? "in use by another program" : "couldn't open (code " + rc + ")"; return -1; }
            int bytes = (int)(wf.nAvgBytesPerSec * 35 / 100); bytes -= bytes % wf.nBlockAlign;
            IntPtr data = Marshal.AllocHGlobal(bytes);
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            IntPtr hdr = Marshal.AllocHGlobal(hdrSize);
            int flagsOff = (int)Marshal.OffsetOf(typeof(WAVEHDR), "dwFlags"), recOff = (int)Marshal.OffsetOf(typeof(WAVEHDR), "dwBytesRecorded");
            try
            {
                Marshal.StructureToPtr((object)new WAVEHDR { lpData = data, dwBufferLength = (uint)bytes }, hdr, false);
                if (waveInPrepareHeader(h, hdr, (uint)hdrSize) != 0) { error = "couldn't prepare"; return -1; }
                waveInAddBuffer(h, hdr, (uint)hdrSize);
                waveInStart(h);
                var until = Mono.Utc.AddMilliseconds(1200);
                while ((Marshal.ReadInt32(hdr, flagsOff) & 1) == 0 && Mono.Utc < until) Thread.Sleep(20);   // WHDR_DONE
                waveInReset(h);
                int got = Math.Min(Marshal.ReadInt32(hdr, recOff), bytes);
                var buf = new byte[got];
                Marshal.Copy(data, buf, 0, got);
                int peak = 0;
                for (int i = 0; i + 1 < got; i += 2) { int v = Math.Abs((int)BitConverter.ToInt16(buf, i)); if (v > peak) peak = v; }
                waveInUnprepareHeader(h, hdr, (uint)hdrSize);
                return Math.Min(100, peak * 100 / 32767);
            }
            finally
            {
                waveInClose(h);
                Marshal.FreeHGlobal(hdr);
                Marshal.FreeHGlobal(data);
            }
        }
    }

    // ---------------------------------------------------------------- sound cards and COM ports
    static class Devices
    {
        public static bool Fake;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WAVEINCAPS
        {
            public ushort wMid, wPid; public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwFormats; public ushort wChannels, wReserved1;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WAVEOUTCAPS
        {
            public ushort wMid, wPid; public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwFormats; public ushort wChannels, wReserved1; public uint dwSupport;
        }
        [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
        [DllImport("winmm.dll")] static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "waveInGetDevCapsW")] static extern uint waveInGetDevCaps(UIntPtr id, ref WAVEINCAPS caps, uint size);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "waveOutGetDevCapsW")] static extern uint waveOutGetDevCaps(UIntPtr id, ref WAVEOUTCAPS caps, uint size);

        // Same list, numbering and (31 character) names that direwolf.exe sees.
        public static Dictionary<string, object> Get()
        {
            var ins = new List<object>(); var outs = new List<object>(); var ports = new List<object>();
            if (Fake)
            {
                lock (Hardware)
                {
                    Hardware["Microphone (2- USB PnP Sound Device)"] = Hardware["Speakers (2- USB PnP Sound Device)"] = "{1}.USB\\VID_0D8C&PID_0012&MI_00\\7&2A5C3D1&0&0000";
                    Hardware["Microphone (USB Audio CODEC )"] = Hardware["Speakers (USB Audio CODEC )"] = "{1}.USB\\VID_08BB&PID_2901&MI_00\\6&11AB22&0&0000";
                }
                bool unplugged = File.Exists("/tmp/fake_unplugged");   // test hook: the PnP adapter is "unplugged"
                ins.Add(Dev(0, "Microphone Array (Realtek(R) Au", "Microphone Array (Realtek(R) Audio)")); ins.Add(Dev(1, "Microphone (USB Audio CODEC )", "Microphone (USB Audio CODEC )"));
                ins.Add(Dev(2, "Microphone (C922 Pro Stream Web", "Microphone (C922 Pro Stream Webcam)"));
                if (!unplugged) ins.Add(Dev(3, "Microphone (2- USB PnP Sound De", "Microphone (2- USB PnP Sound Device)"));
                outs.Add(Dev(0, "Speakers (Realtek(R) Audio)", "Speakers (Realtek(R) Audio)")); outs.Add(Dev(1, "Speakers (USB Audio CODEC )", "Speakers (USB Audio CODEC )"));
                outs.Add(Dev(2, "HP 27sv (HD Audio Driver for Di", "HP 27sv (HD Audio Driver for Display Audio)"));
                if (!unplugged) outs.Add(Dev(3, "Speakers (2- USB PnP Sound Devi", "Speakers (2- USB PnP Sound Device)"));
                ports.Add(Port("COM3", "Silicon Labs CP210x USB to UART Bridge (COM3)")); ports.Add(Port("COM4", "Silicon Labs Dual CP2105 USB to UART Bridge: Enhanced COM Port (COM4)")); ports.Add(Port("COM5", "Silicon Labs Dual CP2105 USB to UART Bridge: Standard COM Port (COM5)")); { var bt = Describe("COM6", "Standard Serial over Bluetooth link (COM6)", @"BTHENUM\{00001101-0000-1000-8000-00805F9B34FB}_LOCALMFG&0002\8&1A2B&0&38D20001C95D_C00000000", true); bt["btName"] = "UV-PRO"; bt["desc"] = "UV-PRO (Bluetooth) (COM6)"; ports.Add(bt); ports.Add(Describe("COM7", "Standard Serial over Bluetooth link (COM7)", @"BTHENUM\{00001101-0000-1000-8000-00805F9B34FB}_LOCALMFG&0000\8&1A2B&0&000000000000_00000000", true)); ports.Add(Describe("COM9", "BTech UV Pro (COM9)", @"BTHENUM\{00001101-0000-1000-8000-00805F9B34FB}_LOCALMFG&0002\8&9F&0&38D20001C95D_C00000000", false)); }
            }
            else if (Program.IsWindows)
            {
                List<string> fullIn = FriendlyNames(1), fullOut = FriendlyNames(0);
                try
                {
                    uint n = waveInGetNumDevs();
                    for (uint i = 0; i < n; i++)
                    {
                        var c = new WAVEINCAPS();
                        if (waveInGetDevCaps(new UIntPtr(i), ref c, (uint)Marshal.SizeOf(typeof(WAVEINCAPS))) == 0) ins.Add(Dev((int)i, c.szPname, Full(c.szPname, fullIn)));
                    }
                    n = waveOutGetNumDevs();
                    for (uint i = 0; i < n; i++)
                    {
                        var c = new WAVEOUTCAPS();
                        if (waveOutGetDevCaps(new UIntPtr(i), ref c, (uint)Marshal.SizeOf(typeof(WAVEOUTCAPS))) == 0) outs.Add(Dev((int)i, c.szPname, Full(c.szPname, fullOut)));
                    }
                }
                catch (Exception ex) { Log.Write("Sound device list failed: " + ex.Message); }
                ports = ComPorts();
            }
            if (Fake)   // 3.39: a Digirig (COM3 with the PnP sound device), a radio with its own USB (COM4, COM5 and the CODEC), a TH-D75 and a Mobilinkd
            {
                foreach (Dictionary<string, object> p in ports)
                {
                    var pn = Convert.ToString(p["port"]);
                    if (pn == "COM3") { p["usb"] = "10C4:EA60"; p["chip"] = "CP210x (Digirig, many radio cables)"; p["unit"] = @"USB\VID_1A40&PID_0101\5&DIGIRIG"; }
                    if (pn == "COM4" || pn == "COM5") { p["usb"] = "10C4:EA70"; p["unit"] = @"USB\VID_08BB&PID_2901\FT991"; }
                }
                if (File.Exists("/tmp/fake_esp")) { var ep = File.ReadAllText("/tmp/fake_esp").Trim(); var e = Port(ep, "USB Serial Device (" + ep + ")"); e["usb"] = "303A:1001"; e["present"] = true; ports.Add(e); }
                if (!File.Exists("/tmp/fake_no_d75"))
                {
                    var d75 = Describe("COM10", "Standard Serial over Bluetooth link (COM10)", @"BTHENUM\{00001101-0000-1000-8000-00805F9B34FB}_LOCALMFG&0002\8&1A2B&0&001A2B3C4D5E_C00000000", true); d75["btName"] = "TH-D75"; d75["desc"] = "TH-D75 (Bluetooth) (COM10)"; ports.Add(d75);
                    var mob = Describe("COM12", "Standard Serial over Bluetooth link (COM12)", @"BTHENUM\{00001101-0000-1000-8000-00805F9B34FB}_LOCALMFG&0002\8&1A2B&0&34C9F0112233_C00000000", true); mob["btName"] = "Mobilinkd TNC4"; mob["desc"] = "Mobilinkd TNC4 (Bluetooth) (COM12)"; ports.Add(mob);
                }
            }
            if (Fake) foreach (var f in FakePlugged()) if (f[0] == "sound") ins.Add(Dev(ins.Count, f[1], f[1])); else ports.Add(Describe(f[0], f[1], f[2], true));
            return new Dictionary<string, object> { { "inputs", ins }, { "outputs", outs }, { "ports", ports } };
        }
        // Tests: devices plugged in while CommsUnit runs, one a line: port|name|device ID|file of GPS sentences, or sound|name
        public static List<string[]> FakePlugged()
        {
            try { var f = Path.Combine(Program.AppDataDir, "fake-plugged.txt"); if (File.Exists(f)) return File.ReadAllLines(f).Where(l => l.Contains("|")).Select(l => (l + "|||").Split('|')).ToList(); } catch (IOException qx) { Noticed.Note(qx); }
            return new List<string[]>();
        }
        // The sound cards there now, by full name (3.68.1: a device with no COM port is noticed too)
        public static HashSet<string> SoundNames()
        {
            var l = new List<string>();
            if (Fake) l.AddRange(FakePlugged().Where(f => f[0] == "sound").Select(f => f[1])); else if (Program.IsWindows) { l.AddRange(FriendlyNames(1)); l.AddRange(FriendlyNames(0)); }
            return new HashSet<string>(l);
        }
        static string FakeUnit(string hw)
        {
            if (hw.Contains("VID_0D8C")) return @"USB\VID_1A40&PID_0101\5&DIGIRIG";
            if (hw.Contains("VID_08BB")) return @"USB\VID_08BB&PID_2901\FT991";
            return null;
        }

        static Dictionary<string, object> Dev(int n, string name, string full)
        {
            string f = string.IsNullOrEmpty(full) ? (name ?? "").TrimEnd() : full, hw;
            lock (Hardware) Hardware.TryGetValue(f, out hw);
            var d = new Dictionary<string, object> { { "num", n }, { "name", (name ?? "").TrimEnd() }, { "full", f } };
            if (hw != null) { d["hw"] = hw; Vid(d, hw); var un = Fake ? FakeUnit(hw) : Unit(hw); if (un != null) d["unit"] = un; }
            return d;
        }

        // The old wave API cuts names to 31 characters. The full name starts with the same text,
        // so take the first unused full name that begins with it.
        static string Full(string shortName, List<string> fulls)
        {
            string s = (shortName ?? "").TrimEnd();
            if (s.Length == 0) return s;
            for (int i = 0; i < fulls.Count; i++)
            {
                if (fulls[i] != null && fulls[i].StartsWith(s, StringComparison.Ordinal))
                {
                    string f = fulls[i]; fulls[i] = null; return f;
                }
            }
            return s;
        }

        // ----- Core Audio (the names shown in Windows Sound settings)
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr iface);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore properties);
        }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        }
        [StructLayout(LayoutKind.Sequential)] internal struct PROPERTYKEY { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        internal struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr p;
            [FieldOffset(16)] public long pad;
        }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pvar);

        public static readonly Dictionary<string, string> Hardware = new Dictionary<string, string>();   // full name -> hardware path

        // dataFlow: 0 = playback (render), 1 = recording (capture). Active devices only.
        static List<string> FriendlyNames(int dataFlow)
        {
            var list = new List<string>();
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(dataFlow, 1, out col) != 0) return list;
                int count; col.GetCount(out count);
                var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                for (int i = 0; i < count; i++)
                {
                    IMMDevice dev;
                    if (col.Item(i, out dev) != 0) continue;
                    IPropertyStore ps;
                    if (dev.OpenPropertyStore(0, out ps) != 0) continue;
                    PROPVARIANT v;
                    if (ps.GetValue(ref key, out v) == 0)
                    {
                        if (v.vt == 31 && v.p != IntPtr.Zero)
                        {
                            string name = Marshal.PtrToStringUni(v.p);
                            list.Add(name);
                            // {b3f8fa53-...},2 holds the hardware path, e.g. "{1}.USB\VID_0D8C&PID_0012&MI_00\7&2A5C3D1&0&0000"
                            var ik = new PROPERTYKEY { fmtid = new Guid("b3f8fa53-0004-438e-9003-51a46e139bfc"), pid = 2 };
                            PROPVARIANT iv;
                            if (ps.GetValue(ref ik, out iv) == 0)
                            {
                                if (iv.vt == 31 && iv.p != IntPtr.Zero) lock (Hardware) Hardware[name] = Marshal.PtrToStringUni(iv.p);
                                PropVariantClear(ref iv);
                            }
                        }
                        PropVariantClear(ref v);
                    }
                    Marshal.ReleaseComObject(ps);
                    Marshal.ReleaseComObject(dev);
                }
                Marshal.ReleaseComObject(col);
                Marshal.ReleaseComObject(en);
            }
            catch (Exception ex) { Log.Write("Full sound device names unavailable: " + ex.Message); }
            return list;
        }
        // Finds the active recording endpoint whose Windows name contains 'name' (Dire Wolf shows names cut to 31 characters).
        public static void WithCaptureDevice(string name, Action<IMMDevice, string> use, out string fullName, int flow = 1)
        {
            fullName = null;
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            IMMDeviceCollection col;
            if (en.EnumAudioEndpoints(flow, 1, out col) != 0) return;
            int count; col.GetCount(out count);
            var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
            string want = (name ?? "").Trim();
            for (int i = 0; i < count && fullName == null; i++)
            {
                IMMDevice dev;
                if (col.Item(i, out dev) != 0) continue;
                IPropertyStore ps;
                if (dev.OpenPropertyStore(0, out ps) == 0)
                {
                    PROPVARIANT v;
                    if (ps.GetValue(ref key, out v) == 0)
                    {
                        string n = v.vt == 31 && v.p != IntPtr.Zero ? Marshal.PtrToStringUni(v.p) : "";
                        PropVariantClear(ref v);
                        if (want.Length > 0 && (n.StartsWith(want, StringComparison.OrdinalIgnoreCase) || n.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0)) { fullName = n; use(dev, n); }
                    }
                    Marshal.ReleaseComObject(ps);
                }
                Marshal.ReleaseComObject(dev);
            }
            Marshal.ReleaseComObject(col); Marshal.ReleaseComObject(en);
        }

        static Dictionary<string, object> Port(string p, string d) { return new Dictionary<string, object> { { "port", p }, { "desc", d } }; }

        // 3.39: which physical box a device belongs to, so a COM port and a sound card in the same Digirig, radio or
        // interface can be paired. A function of a composite USB device (MI_xx) counts as the device; a device behind a
        // hub inside the box (Digirig, IC-7300) counts as that hub. Root hubs and Bluetooth don't count.
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint inst, string id, int flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint inst, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint inst, StringBuilder buf, int len, int flags);
        static string IdOf(uint inst) { var sb = new StringBuilder(512); return CM_Get_Device_IDW(inst, sb, sb.Capacity, 0) == 0 ? sb.ToString() : null; }
        static readonly Dictionary<string, string> units = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static string Unit(string devId)
        {
            if (string.IsNullOrEmpty(devId) || !Program.IsWindows) return null;
            var id = System.Text.RegularExpressions.Regex.Replace(devId.Trim(), @"^\{\d+\}\.", "");
            if (id.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase)) return null;
            lock (units) { string u; if (units.TryGetValue(id, out u)) return u; }
            string res = null;
            try
            {
                uint n; if (CM_Locate_DevNodeW(out n, id, 0) == 0)
                {
                    string cur = IdOf(n);
                    for (int i = 0; i < 4 && cur != null && (cur.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0 || !cur.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase)); i++)
                    { uint p; if (CM_Get_Parent(out p, n, 0) != 0) break; n = p; cur = IdOf(n); }
                    if (cur != null && cur.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) && cur.IndexOf("ROOT_HUB", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        res = cur; uint par;
                        if (CM_Get_Parent(out par, n, 0) == 0)
                        {
                            var pid = IdOf(par);
                            if (pid != null && pid.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) && pid.IndexOf("ROOT_HUB", StringComparison.OrdinalIgnoreCase) < 0) res = pid;
                        }
                    }
                }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            if (res != null) lock (units) units[id] = res;   // 3.64.0: not a miss, or a device looked up while unplugged stayed unknown
            return res;
        }
        public static void ForgetUnits() { lock (units) units.Clear(); }
        static void Vid(Dictionary<string, object> d, string id)
        {
            var u = System.Text.RegularExpressions.Regex.Match((id ?? "").ToUpperInvariant(), @"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})");
            if (u.Success) d["usb"] = u.Groups[1].Value + ":" + u.Groups[2].Value;
        }

        // 3.34: what each port is. A Bluetooth port's device ID carries the paired device's address (all zeros for an
        // incoming port), and Windows keeps the device's name by that address. USB ports carry the adapter's VID and PID.
        public static Dictionary<string, object> Describe(string port, string name, string devId, bool present)
        {
            var d = Port(port, name ?? port); d["present"] = present;
            var id = (devId ?? "").ToUpperInvariant();
            var un = Unit(devId); if (un != null) d["unit"] = un;
            if (id.StartsWith("BTHENUM"))
            {
                d["bt"] = true;
                var m = System.Text.RegularExpressions.Regex.Match(id, @"&([0-9A-F]{12})_");
                string mac = m.Success ? m.Groups[1].Value : "";
                bool incoming = mac.Length == 0 || mac.Trim('0').Length == 0;
                d["btIn"] = incoming;
                if (!incoming)
                {
                    d["mac"] = string.Join(":", Enumerable.Range(0, 6).Select(i => mac.Substring(i * 2, 2)));
                    var bn = BtName(mac); if (bn != null) { d["btName"] = bn; d["desc"] = bn + " (Bluetooth) (" + port + ")"; }
                }
                else d["desc"] = "Incoming Bluetooth port, not used by CommsUnit (" + port + ")";
            }
            else
            {
                var u = System.Text.RegularExpressions.Regex.Match(id, @"VID_([0-9A-F]{4})[&+]PID_([0-9A-F]{4})");   // FTDI writes a +
                if (u.Success)
                {
                    string vp = u.Groups[1].Value + ":" + u.Groups[2].Value; d["usb"] = vp;
                    string chip = vp == "10C4:EA60" ? "CP210x (Digirig, many radio cables)" : u.Groups[1].Value == "0403" ? "FTDI" : u.Groups[1].Value == "1A86" ? "CH340" : u.Groups[1].Value == "067B" ? "Prolific" : null;
                    if (chip != null) d["chip"] = chip;
                }
            }
            return d;
        }
        static string BtName(string mac)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices\" + mac.ToLowerInvariant()))
                {
                    var v = k == null ? null : k.GetValue("Name") as byte[]; if (v == null) return null;
                    int n = Array.IndexOf(v, (byte)0); var t = Encoding.UTF8.GetString(v, 0, n < 0 ? v.Length : n).Trim();
                    return t.Length > 0 ? t : null;
                }
            }
            catch { return null; }
        }

        static List<object> ComPorts()
        {
            var result = new List<object>();
            var names = new List<string>();
            try { names.AddRange(System.IO.Ports.SerialPort.GetPortNames()); } catch (Exception qx) { Noticed.Note(qx); }
            var desc = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var present = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            // Friendly names (e.g. "...: Standard COM Port (COM5)") come from WMI; give it a few seconds at most.
            var t = new Thread(() =>
            {
                try
                {
                    using (var q = new System.Management.ManagementObjectSearcher("SELECT Name, DeviceID, Present FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                        foreach (System.Management.ManagementBaseObject mo in q.Get())
                        {
                            string nm = Convert.ToString(mo["Name"]);
                            int a = nm.LastIndexOf("(COM");
                            if (a < 0) continue;
                            int b = nm.IndexOf(')', a);
                            if (b < 0) continue;
                            string port = nm.Substring(a + 1, b - a - 1);
                            lock (desc) { desc[port] = nm; ids[port] = Convert.ToString(mo["DeviceID"]); try { var pr = mo["Present"]; if (pr != null) present[port] = Convert.ToBoolean(pr); } catch (Exception qx) { Noticed.Note(qx); } }
                        }
                }
                catch (Exception ex) { Log.Write("COM port names failed: " + ex.Message); }
            }) { IsBackground = true };
            t.Start();
            t.Join(4000);
            lock (desc) foreach (var k in desc.Keys) if (!names.Contains(k)) names.Add(k);
            names = names.Distinct().OrderBy(x => { int v; return int.TryParse(x.Replace("COM", ""), out v) ? v : 999; }).ToList();
            var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase); try { foreach (var n in System.IO.Ports.SerialPort.GetPortNames()) live.Add(n); } catch (Exception qx) { Noticed.Note(qx); }
            foreach (var p in names)
            {
                string d, id; bool pr; lock (desc) { desc.TryGetValue(p, out d); ids.TryGetValue(p, out id); if (!present.TryGetValue(p, out pr)) pr = live.Contains(p); }
                result.Add(Describe(p, d ?? p, id, pr || live.Contains(p)));
            }
            return result;
        }
    }

    // Opening the window minimized (at sign-in): Edge doesn't always honor the minimized start, so CommsUnit minimizes
    // the new Edge/Chrome window itself once it appears.
    // ---------------------------------------------------------------- Taskbar (3.21): CommsUnit's window is an Edge window in
    // app mode, so Windows would group it with Edge and pin Edge. Tagging the window with CommsUnit's own taskbar ID, and what
    // to start and which icon to show when it's pinned, makes it one CommsUnit button with the CU icon. CommsUnit's
    // shortcuts carry the same ID, so a pinned shortcut and the open window share a button.
    static class TaskbarId
    {
        public const string Id = "WA7JH.CommsUnit";
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint c);
            [PreserveSig] int GetAt(uint i, out PropertyKey k);
            [PreserveSig] int GetValue(ref PropertyKey k, [Out] PropVariant v);
            [PreserveSig] int SetValue(ref PropertyKey k, [In] PropVariant v);
            [PreserveSig] int Commit();
        }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PropertyKey { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Explicit)] class PropVariant { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; [FieldOffset(16)] public IntPtr pad; }
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, [Out, MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
        [DllImport("ole32.dll")] static extern int PropVariantClear([In, Out] PropVariant v);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        static readonly Guid AppModel = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
        static PropertyKey Key(uint pid) { return new PropertyKey { fmtid = AppModel, pid = pid }; }
        const uint PidId = 5, PidRelaunchCommand = 2, PidRelaunchIcon = 3, PidRelaunchName = 4;

        static void Set(IPropertyStore ps, uint pid, string value)
        {
            var k = Key(pid); var v = new PropVariant { vt = 31, p = Marshal.StringToCoTaskMemUni(value) };   // VT_LPWSTR
            try { ps.SetValue(ref k, v); } finally { Marshal.FreeCoTaskMem(v.p); }
        }
        static string Get(IPropertyStore ps, uint pid)
        {
            var k = Key(pid); var v = new PropVariant();
            if (ps.GetValue(ref k, v) != 0) return null;
            try { return v.vt == 31 && v.p != IntPtr.Zero ? Marshal.PtrToStringUni(v.p) : null; } finally { PropVariantClear(v); }
        }
        static string Exe { get { return Assembly.GetExecutingAssembly().Location; } }

        // Tag one window (once; again if the browser changes it back).
        static bool Tag(IntPtr h)
        {
            var iid = typeof(IPropertyStore).GUID; IPropertyStore ps;
            if (SHGetPropertyStoreForWindow(h, ref iid, out ps) != 0 || ps == null) return false;
            try
            {
                if (Get(ps, PidId) == Id) return true;
                Set(ps, PidRelaunchCommand, "\"" + Exe + "\"");
                Set(ps, PidRelaunchIcon, Exe + ",0");
                Set(ps, PidRelaunchName, "CommsUnit");
                Set(ps, PidId, Id);   // last: the taskbar reads the others when the ID changes
                ps.Commit();
                return true;
            }
            finally { Marshal.ReleaseComObject(ps); }
        }
        static void Untag(IntPtr h)   // 3.46.3: give back a window tagged by mistake (up to 3.46.2 the title was enough)
        {
            var iid = typeof(IPropertyStore).GUID; IPropertyStore ps;
            if (SHGetPropertyStoreForWindow(h, ref iid, out ps) != 0 || ps == null) return;
            try
            {
                if (Get(ps, PidId) != Id) return;
                foreach (var pid in new[] { PidRelaunchCommand, PidRelaunchIcon, PidRelaunchName, PidId }) { var k = Key(pid); var v = new PropVariant(); ps.SetValue(ref k, v); }
                ps.Commit(); Log.Write("Taskbar: released a window that isn't CommsUnit's");
            }
            finally { Marshal.ReleaseComObject(ps); }
        }
        // CommsUnit's windows: the ones running on CommsUnit's own browser profile. Others titled with CommsUnit are let go.
        static List<IntPtr> Windows()
        {
            var r = Titled(); foreach (var h in r.Where(x => !OwnWin.IsOurs(x)).ToList()) { r.Remove(h); try { Untag(h); } catch (Exception qx) { Noticed.Note(qx); } }
            return r;
        }
        static List<IntPtr> Titled()
        {
            var r = new List<IntPtr>();
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h)) return true;
                var c = new StringBuilder(64); GetClassName(h, c, 64); if (c.ToString() != "Chrome_WidgetWin_1") return true;
                var t = new StringBuilder(256); GetWindowText(h, t, 256); string title = t.ToString();
                if (title.IndexOf("CommsUnit", StringComparison.OrdinalIgnoreCase) < 0) return true;
                if (title.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0 || title.IndexOf("Google Chrome", StringComparison.OrdinalIgnoreCase) >= 0 || title.IndexOf("Brave", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                r.Add(h); return true;
            }, IntPtr.Zero);
            return r;
        }
        static int started;
        // Every few seconds, tag CommsUnit's windows (new ones, and any the browser changed back).
        public static void Start()
        {
            if (!Program.IsWindows || Program.ServiceMode || Interlocked.Exchange(ref started, 1) == 1) return;
            var t = new Thread(() =>
            {
                bool told = false;
                while (true)
                {
                    try { foreach (var h in Windows()) if (!Tag(h) && !told) { told = true; Log.Write("Taskbar: couldn't tag a CommsUnit window"); } }
                    catch (Exception ex) { if (!told) { told = true; Log.Write("Taskbar: " + ex.Message); } }
                    Thread.Sleep(3000);
                }
            }) { IsBackground = true, Name = "taskbar" };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }
        // Put CommsUnit's taskbar ID on a shortcut file.
        public static void TagLink(string lnk)
        {
            if (!Program.IsWindows) return;
            object o = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));   // ShellLink
            try
            {
                var pf = (System.Runtime.InteropServices.ComTypes.IPersistFile)o;
                pf.Load(lnk, 2);   // read and write
                var ps = (IPropertyStore)o;
                if (Get(ps, PidId) == Id) return;
                Set(ps, PidId, Id); ps.Commit();
                pf.Save(lnk, true);
            }
            finally { Marshal.ReleaseComObject(o); }
        }
    }

    // 3.46.3: which windows are CommsUnit's own: browser windows running on CommsUnit's own browser profile. Another
    // program's window can have CommsUnit in its title (the Claude app, with a project of that name) and isn't touched.
    static class OwnWin
    {
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        static readonly Dictionary<uint, KeyValuePair<DateTime, bool>> known = new Dictionary<uint, KeyValuePair<DateTime, bool>>();
        public static string Title(IntPtr h) { var t = new StringBuilder(256); GetWindowText(h, t, 256); return t.ToString(); }
        public static bool IsOurs(IntPtr h)
        {
            uint pid; GetWindowThreadProcessId(h, out pid); if (pid == 0) return false;
            DateTime began = DateTime.MinValue; string exe = "";
            try { using (var p = Process.GetProcessById((int)pid)) { exe = p.ProcessName.ToLowerInvariant(); try { began = p.StartTime; } catch (Exception qx) { Noticed.Note(qx); } } } catch { return false; }
            if (exe != "msedge" && exe != "chrome" && exe != "brave") return false;
            lock (known) { KeyValuePair<DateTime, bool> k; if (known.TryGetValue(pid, out k) && k.Key == began) return k.Value; }
            string cmd = null;
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + pid))
                using (var rs = q.Get()) foreach (System.Management.ManagementObject o in rs) using (o) cmd = Convert.ToString(o["CommandLine"]);
            }
            catch (Exception qx) { Noticed.Note(qx); }
            if (string.IsNullOrEmpty(cmd)) return false;   // can't tell this time: ask again next time
            bool ours = cmd.IndexOf(Path.Combine(Program.AppDataDir, "WebView"), StringComparison.OrdinalIgnoreCase) >= 0;
            lock (known) { if (known.Count > 200) known.Clear(); known[pid] = new KeyValuePair<DateTime, bool>(began, ours); }
            return ours;
        }
        public static IntPtr Find(bool map)
        {
            if (!Program.IsWindows) return IntPtr.Zero;
            foreach (var h in MinWin.Windows())
            {
                string t = Title(h); if (t.IndexOf("CommsUnit", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (t.StartsWith("Map - ", StringComparison.OrdinalIgnoreCase) == map && IsOurs(h)) return h;
            }
            return IntPtr.Zero;
        }
        public static void Front(IntPtr h)
        {
            if (IsIconic(h)) ShowWindow(h, 9);   // restore
            SetForegroundWindow(h); Thread.Sleep(80);
            if (GetForegroundWindow() != h) { ShowWindow(h, 6); ShowWindow(h, 9); SetForegroundWindow(h); }   // Windows refused: minimize and restore brings it up
        }
        public static void Close(IntPtr h) { PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); Thread.Sleep(400); }
    }

    static class MinWin
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        public static HashSet<IntPtr> Windows()
        {
            var r = new HashSet<IntPtr>();
            if (!Program.IsWindows) return r;
            try { EnumWindows((h, l) => { if (IsWindowVisible(h)) { var sb = new StringBuilder(64); GetClassName(h, sb, 64); if (sb.ToString() == "Chrome_WidgetWin_1") r.Add(h); } return true; }, IntPtr.Zero); } catch (Exception qx) { Noticed.Note(qx); }
            return r;
        }
        public static void MinimizeNew(HashSet<IntPtr> before, int ms)
        {
            var until = Mono.Utc.AddMilliseconds(ms);
            while (Mono.Utc < until)
            {
                Thread.Sleep(250);
                var now = Windows(); now.ExceptWith(before);
                if (now.Count > 0) { Thread.Sleep(400); foreach (var h in now) ShowWindow(h, 7); return; }   // 7: minimized, not activated
            }
        }
    }

    // ---------------------------------------------------------------- process jobs
    class Job
    {
        public bool IsCalibration;
        public bool AgwUp;              // its AGW port has been announced once: this Dire Wolf is running
        public bool StopRequested;      // we asked it to stop, so an exit isn't a crash
        public bool AutoRestarted;
        public List<string> Args;
        public readonly Queue<string> Tail = new Queue<string>();
        public int Id;
        public string Tool;
        public Process Proc;           // when run with pipes
        public Pty Pty;                // when run in a pseudo console (Dire Wolf on Windows)
        public KissTnc Kiss;           // when the TNC is a KISS TNC on a COM port, run by CommsUnit itself
        public int Pid { get { return Kiss != null ? 0 : Pty != null ? Pty.Pid : Proc.Id; } }
        public bool HasExited { get { return Kiss != null ? Kiss.Exited : Pty != null ? Pty.HasExited : Proc.HasExited; } }
        public bool WaitForExit(int ms) { return Kiss != null ? Kiss.Wait(ms) : Pty != null ? Pty.WaitForExit(ms) : Proc.WaitForExit(ms); }
        public void Kill() { if (Kiss != null) Kiss.Stop(); else if (Pty != null) Pty.Kill(); else Proc.Kill(); }
        public DateTime Started;
    }

    static class Jobs
    {
        static int nextId = 1;
        static readonly Dictionary<int, Job> jobs = new Dictionary<int, Job>();

        // Dire Wolf quits for good when the sound card goes quiet for 2 seconds ("Terminating after
        // audio device 0 input failure"). That happens when a USB interface drops out for a moment,
        // often while transmitting. Other programs ride through it, so we restart Dire Wolf for the user.
        static int restartGen;          // bumped by any manual start or stop, cancelling a pending restart
        static int quickFails;          // restarts in a row that died again within 20 seconds
        public static volatile bool ShuttingDown;
        public static bool AutoRestart { get { return Settings.Get("autoRestart") != "false"; } }
        static readonly int[] RestartDelays = { 3, 5, 10, 15, 30, 60 };
        public static string DwLogPath;
        static readonly object dwGate = new object();

        static void ScheduleRestart(Job old, int code)
        {
            bool quick = (DateTime.Now - old.Started).TotalSeconds < 20;
            quickFails = quick ? quickFails + 1 : 0;
            string last; lock (old.Tail) last = string.Join(" | ", old.Tail.Skip(Math.Max(0, old.Tail.Count - 3)).ToArray());
            if (quickFails >= RestartDelays.Length)
            {
                Log.Write("Gave up restarting Dire Wolf after " + quickFails + " quick failures");
                Events.Publish(new Dictionary<string, object> { { "type", "restartGaveUp" }, { "job", old.Id }, { "tool", "direwolf" }, { "ts", Now() }, { "last", last } });
                quickFails = 0;
                return;
            }
            int delay = RestartDelays[quickFails];
            int gen = restartGen;
            Log.Write((KissTnc.Enabled ? "The KISS TNC" : "Dire Wolf") + " stopped on its own (exit code " + code + "). Last words: " + last + ". Restarting in " + delay + " s.");
            Events.Publish(new Dictionary<string, object> { { "type", "restart" }, { "job", old.Id }, { "tool", "direwolf" }, { "ts", Now() }, { "in", delay }, { "attempt", quickFails + 1 }, { "last", last } });
            var args = old.Args;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(delay * 1000);
                if (gen != restartGen || ShuttingDown || TncRunning) return;
                try { Start("direwolf", args, null, false, null, true); }
                catch (Exception ex) { Log.Write("Automatic restart failed: " + ex.Message); }
            });
        }

        static void DwLog(string text)
        {
            if (DwLogPath == null) return;
            try { lock (dwGate) File.AppendAllText(DwLogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + text + Environment.NewLine); } catch (Exception qx) { Noticed.Note(qx); }
        }

        public static Job Start(string tool, List<string> args, string stdin, bool keepStdin, string cwd)
        {
            return Start(tool, args, stdin, keepStdin, cwd, false);
        }

        public static Job Start(string tool, List<string> args, string stdin, bool keepStdin, string cwd, bool auto)
        {
            if (!Program.Tools.Contains(tool)) throw new Exception("Unknown tool: " + tool);
            if (tool == "direwolf" && Demo.Playing) throw new Exception("Demo Mode is replaying a recording, so the radio stays off. Exit Demo Mode to start APRS.");
            bool sdrAprs = tool == "direwolf" && SdrAprs.On && !args.Any(a => a.StartsWith("-x"));   // 3.48.0: APRS, receive only, from an SDR
            if (sdrAprs && Sdr.ExePath("rtlfm") == null) throw new Exception("rtl_fm isn't downloaded yet. Download it under Configuration > Radios and feeds > APRS from an SDR.");
            if (tool == "direwolf" && KissTnc.Enabled && !sdrAprs && !args.Any(a => a.StartsWith("-x"))) return StartKiss(args, auto);
            if (tool == "direwolf" && !sdrAprs)
            {
                // Without a sound card in the configuration, Dire Wolf uses the Windows default devices: it would transmit
                // into the PC speakers and listen to a webcam microphone. Don't start it until one is chosen.
                string why = NoSoundCard(ConfPath(args, cwd));
                if (why != null)
                {
                    Log.Write("TNC not started: " + why);
                    Events.Publish(new Dictionary<string, object> { { "type", "tncBlocked" }, { "text", why } });
                    throw new Exception(why);
                }
            }
            string exe = Program.ToolPath(Program.ToolDir, tool);
            if (!File.Exists(exe)) throw new Exception(Path.GetFileName(exe) + " was not found in " + Program.ToolDir);

            CatPtt cat = null;
            List<string> runArgs = null;
            if (tool == "direwolf")
            {
                cat = CatPtt.ForConfig(ConfPath(args, cwd));
                if (cat != null) { args = new List<string>(args); args.Add("-do"); }   // Dire Wolf prints "PTT 0 = 1/0" for us to act on
                if (DataLinks.NeedDwPttLines && !args.Contains("-do")) { args = new List<string>(args); args.Add("-do"); }   // data radios: CommsUnit keys them
                // Working offline: run Dire Wolf from a copy of the config without its igate.
                string cp = ConfPath(args, cwd);
                if (Net.OfflineMode && !args.Any(a => a.StartsWith("-x")) && DwConf.HasIgate(cp))
                {
                    runArgs = new List<string>(args); int ci = runArgs.IndexOf("-c");
                    string off = DwConf.WithoutIgate(cp);
                    if (ci >= 0 && ci + 1 < runArgs.Count) runArgs[ci + 1] = off; else { runArgs.Insert(0, off); runArgs.Insert(0, "-c"); }
                    Log.Write("Working offline: starting Dire Wolf without its igate");
                }
                if (!args.Any(a => a.StartsWith("-x")))
                {
                    var srcConf = runArgs != null ? runArgs[runArgs.IndexOf("-c") + 1] : cp; List<string> skipped;
                    string trimmed = null; skipped = new List<string>();   // 3.33: data radios run their own Dire Wolf, so nothing to leave out here
                    if (trimmed != null)
                    {
                        if (runArgs == null) runArgs = new List<string>(args);
                        int ci = runArgs.IndexOf("-c"); if (ci >= 0 && ci + 1 < runArgs.Count) runArgs[ci + 1] = trimmed; else { runArgs.Insert(0, trimmed); runArgs.Insert(0, "-c"); }
                        Log.Write("Starting Dire Wolf without data radios whose sound card isn't plugged in: " + string.Join(", ", skipped));
                        Events.Publish(new Dictionary<string, object> { { "type", "toast" }, { "text", "Started without " + string.Join(", ", skipped) + ": its sound card isn't plugged in." } });
                    }
                }
            }
            if (tool == "direwolf" && !args.Any(a => a.StartsWith("-x")))
            {
                // 3.29: Dire Wolf on a short leash: it runs from a copy without the beacons CommsUnit sends itself
                RunsBeaconsHere = false;
                try
                {
                    string userConf = ConfPath(args, cwd), userText = File.Exists(userConf) ? File.ReadAllText(userConf) : "";
                    RunningRuntime = Ports.ForDw(Beacons.Runtime(userText) ?? userText);
                    string from = ConfPath(runArgs ?? args, cwd); var rt = File.Exists(from) ? Beacons.Runtime(File.ReadAllText(from)) : null;
                    if (rt != null)
                    {
                        string outp = Path.Combine(Program.AppDataDir, "direwolf-run.conf");
                        File.WriteAllText(outp, "# Made by CommsUnit from " + userConf + ": CommsUnit sends the beacons itself. Edit the original, not this copy.\n" + rt);
                        if (runArgs == null) runArgs = new List<string>(args);
                        int ci = runArgs.IndexOf("-c"); if (ci >= 0 && ci + 1 < runArgs.Count) runArgs[ci + 1] = outp; else { runArgs.Insert(0, outp); runArgs.Insert(0, "-c"); }
                        RunsBeaconsHere = true;
                    }
                }
                catch (Exception ex) { Log.Write("Couldn't make Dire Wolf's run copy, so it sends its own beacons: " + ex.Message); }
                // 3.33: data radios have their own Dire Wolf, and CommsUnit's links use private ports
                try
                {
                    string from = ConfPath(runArgs ?? args, cwd), t0 = File.Exists(from) ? File.ReadAllText(from) : null, t1 = Ports.ForDw(t0);
                    if (t0 != null && t1 != t0.Replace("\r\n", "\n"))
                    {
                        string outp = Path.Combine(Program.AppDataDir, "direwolf-run.conf");
                        if (!string.Equals(Path.GetFullPath(from), Path.GetFullPath(outp), StringComparison.OrdinalIgnoreCase)) t1 = "# Made by CommsUnit from " + from + ". Edit the original, not this copy.\n" + t1;
                        File.WriteAllText(outp, t1);
                        if (runArgs == null) runArgs = new List<string>(args);
                        int ci = runArgs.IndexOf("-c"); if (ci >= 0 && ci + 1 < runArgs.Count) runArgs[ci + 1] = outp; else { runArgs.Insert(0, outp); runArgs.Insert(0, "-c"); }
                    }
                }
                catch (Exception ex) { Log.Write("Couldn't make Dire Wolf's run copy for its ports: " + ex.Message); }
            }
            if (tool == "direwolf" && RadioShare.Quiet && !args.Any(a => a.StartsWith("-x")))
            {
                if (runArgs == null) runArgs = new List<string>(args);
                string q = DwConf.WithoutTx(ConfPath(runArgs, cwd));
                int ci = runArgs.IndexOf("-c"); if (ci >= 0 && ci + 1 < runArgs.Count) runArgs[ci + 1] = q; else { runArgs.Insert(0, q); runArgs.Insert(0, "-c"); }
                Log.Write("Starting Dire Wolf without beacons, digipeating or igate transmit: " + (RadioShare.Held ?? "Winlink is using the APRS radio"));
            }
            if (sdrAprs)
            {
                if (runArgs == null) runArgs = new List<string>(args);
                string sc = SdrAprs.MakeConf(ConfPath(runArgs, cwd));
                int ci = runArgs.IndexOf("-c"); if (ci >= 0 && ci + 1 < runArgs.Count) runArgs[ci + 1] = sc; else { runArgs.Insert(0, sc); runArgs.Insert(0, "-c"); }
                cat = null; keepStdin = true; stdin = null;
            }
            var psi = new ProcessStartInfo(exe, BuildArgs(runArgs ?? args))
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
                WorkingDirectory = string.IsNullOrEmpty(cwd) ? Program.ToolDir : Program.ResolvePath(cwd),
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
            };
            if (tool == "direwolf" && !args.Any(a => a.StartsWith("-x")))
                Settings.Set("lastStart", Program.Json.Serialize(args.Where(a => a != "-do").ToList()));
            var job = new Job { Tool = tool, Started = DateTime.Now, IsCalibration = tool == "direwolf" && args.Any(a => a.StartsWith("-x")),
                                AutoRestarted = auto, Args = args.Where(a => a != "-do").ToList() };
            if (tool == "direwolf" && !auto) { restartGen++; quickFails = 0; }
            lock (jobs) { job.Id = nextId++; jobs[job.Id] = job; }

            Action<string> onOut = text =>
            {
                if (cat != null) cat.OnLine(text);      // key or unkey first, then report
                if (tool == "direwolf") { DataLinks.OnDwLine(text); try { foreach (var ln in (text ?? "").Split('\n')) WlSession.OnDw(ln, "aprs"); } catch (Exception qx) { Noticed.Note(qx); } }
                Line(job, "out", text);
            };
            int finished = 0;
            Action<int> finish = code =>
            {
                if (Interlocked.Exchange(ref finished, 1) == 1) return;
                Log.Write("Stopped " + tool + " (job " + job.Id + ", exit code " + code + ")");
                if (tool == "direwolf") DwLog("--- Dire Wolf stopped (exit code " + code + (job.StopRequested ? ", asked to stop" : "") + ")");
                Events.Publish(new Dictionary<string, object> { { "type", "exit" }, { "job", job.Id }, { "tool", tool }, { "code", code }, { "ts", Now() } });
                lock (jobs) jobs.Remove(job.Id);
                if (tool == "direwolf" && !job.IsCalibration && code != 0 && !job.StopRequested && !ShuttingDown && AutoRestart)
                    ScheduleRestart(job, code);
            };

            Events.Publish(new Dictionary<string, object> {
                { "type", "start" }, { "job", job.Id }, { "tool", tool }, { "ts", Now() }, { "auto", auto },
                { "cmd", Path.GetFileName(exe) + " " + psi.Arguments }
            });
            if (cat != null)
            {
                string err = cat.Open();
                if (err != null) Line(job, "out", "CommsUnit: couldn't open " + cat.Port + " for CAT push to talk: " + err);
                else { Line(job, "out", "CommsUnit: CAT push to talk (" + cat.Describe + ") on " + cat.Port + " at " + cat.Baud + " baud."); if (!job.IsCalibration) { AprsCat = cat; RadioShare.OnCatReady(); } }
            }

            if (tool == "direwolf" && Program.IsWindows && Settings.Get("usePty") != "false" && !sdrAprs)
            {
                try
                {
                    job.Pty = Pty.Start(exe, psi.Arguments, psi.WorkingDirectory, onOut, code => { if (cat != null) { cat.Close(); if (AprsCat == cat) AprsCat = null; } finish(code); });
                    Log.Write("Started " + tool + " (job " + job.Id + ", pid " + job.Pid + ", pseudo console): " + psi.Arguments + (auto ? " [automatic restart]" : ""));
                    DwLog("--- Started direwolf " + psi.Arguments + (auto ? " (automatic restart)" : ""));
                    if (!string.IsNullOrEmpty(stdin)) { try { job.Pty.Write(stdin.Replace("\r\n", "\n").Replace("\n", "\r")); } catch (Exception qx) { Noticed.Note(qx); } }
                    return job;
                }
                catch (Exception ex) { Log.Write("Pseudo console unavailable (" + ex.Message + "), using pipes"); job.Pty = null; }
            }

            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            job.Proc = p;
            p.OutputDataReceived += (s, e) => { if (e.Data != null) onOut(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) Line(job, "err", e.Data); };
            p.Exited += (s, e) =>
            {
                if (cat != null) { cat.Close(); if (AprsCat == cat) AprsCat = null; }
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    // Give the output a moment to drain, but never wait on it indefinitely.
                    try { p.WaitForExit(3000); } catch (Exception qx) { Noticed.Note(qx); }
                    Thread.Sleep(300);
                    int code = -1; try { code = p.ExitCode; } catch (Exception qx) { Noticed.Note(qx); }
                    finish(code);
                });
            };
            // 3.76.0: a program that can't be started (blocked, or not a program) was left on the list, so the TNC showed as running
            try { p.Start(); } catch { job.StopRequested = true; if (cat != null) { cat.Close(); if (AprsCat == cat) AprsCat = null; } finish(-1); throw; }
            Log.Write("Started " + tool + " (job " + job.Id + ", pid " + p.Id + "): " + psi.Arguments + (auto ? " [automatic restart]" : ""));
            if (sdrAprs) { try { SdrAprs.Feed(p, job.Id); } catch { try { p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } throw; } }
            if (tool == "direwolf") DwLog("--- Started direwolf " + psi.Arguments + (auto ? " (automatic restart)" : ""));
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            if (!string.IsNullOrEmpty(stdin))
            {
                try { p.StandardInput.Write(stdin.Replace("\r\n", "\n").Replace("\n", Program.IsWindows ? "\r\n" : "\n")); p.StandardInput.Flush(); } catch (Exception qx) { Noticed.Note(qx); }
            }
            if (!keepStdin) { try { p.StandardInput.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
            return job;
        }

        // The TNC is a KISS TNC on a COM port (TinyTrak4, TNC-Pi, Mobilinkd, NinoTNC, a radio in KISS mode):
        // CommsUnit runs it in place of Dire Wolf, and everything else works the same way.
        static Job StartKiss(List<string> args, bool auto)
        {
            var job = new Job { Tool = "direwolf", Started = DateTime.Now, AutoRestarted = auto, Args = args.ToList() };
            if (!auto) { restartGen++; quickFails = 0; }
            Settings.Set("lastStart", Program.Json.Serialize(args.ToList()));
            lock (jobs) { job.Id = nextId++; jobs[job.Id] = job; }
            int finished = 0;
            Action<int> finish = code =>
            {
                if (Interlocked.Exchange(ref finished, 1) == 1) return;
                Log.Write("Stopped the KISS TNC (job " + job.Id + ", exit code " + code + ")");
                DwLog("--- KISS TNC stopped (exit code " + code + (job.StopRequested ? ", asked to stop" : "") + ")");
                Events.Publish(new Dictionary<string, object> { { "type", "exit" }, { "job", job.Id }, { "tool", "direwolf" }, { "code", code }, { "ts", Now() } });
                lock (jobs) jobs.Remove(job.Id);
                if (code != 0 && !job.StopRequested && !ShuttingDown && AutoRestart) ScheduleRestart(job, code);
            };
            var k = job.Kiss = new KissTnc(t => Line(job, "out", t), finish);
            Events.Publish(new Dictionary<string, object> { { "type", "start" }, { "job", job.Id }, { "tool", "direwolf" }, { "ts", Now() }, { "auto", auto }, { "cmd", "KISS TNC on " + KissTnc.Com + " at " + KissTnc.Baud + " baud" } });
            Log.Write("Started the KISS TNC (job " + job.Id + ") on " + KissTnc.Com + (auto ? " [automatic restart]" : ""));
            DwLog("--- Started the KISS TNC on " + KissTnc.Com + (auto ? " (automatic restart)" : ""));
            k.Start();
            return job;
        }

        public static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds + Mono.FakeSkew; }
        public static long Epoch(DateTime utc) { return (long)(utc - new DateTime(1970, 1, 1)).TotalMilliseconds; }

        static void Line(Job job, string stream, string text)
        {
            if (job.Tool == "direwolf")
            {
                DwLog(text); WinService.OnDwLine(text); if (!job.IsCalibration && job.Kiss == null) RadioLevels.OnLine("aprs", text);
                if (!job.IsCalibration)
                {
                    var km = System.Text.RegularExpressions.Regex.Match(text, @"Ready to accept KISS TCP client.* on port (\d+)");
                    if (km.Success) { ObjectBeacons.KissPort = int.Parse(km.Groups[1].Value); ObjectBeacons.TncReady(); }
                    var am = System.Text.RegularExpressions.Regex.Match(text, @"Ready to accept AGW client.* on port (\d+)");
                    // 3.63.2: Dire Wolf says this again each time a program attaches, CommsUnit too. Only the first one means it started.
                    if (am.Success && !job.AgwUp) { job.AgwUp = true; Agw.Port = int.Parse(am.Groups[1].Value); Agw.MainStarted(); }
                }
                if (text.Trim().Length > 0) lock (job.Tail) { job.Tail.Enqueue(text); while (job.Tail.Count > 20) job.Tail.Dequeue(); }
                if (!job.IsCalibration && text.Length > 0 && text[0] == '[') { var t = text; ThreadPool.QueueUserWorkItem(_ => MsgHost.OnRf(t)); Links.OnRf(t); ThreadPool.QueueUserWorkItem(_ => { try { Digi.OnRf(t); } catch (Exception ex) { Log.Write("Digipeater: " + ex.Message); } try { Igate.OnRf(t); } catch (Exception ex) { Log.Write("IGate: " + ex.Message); } }); var rm = System.Text.RegularExpressions.Regex.Match(text, @"^\[\d+(\.\d+)?\]\s+(\S+>\S+?:.*)$"); if (rm.Success) { LastRx = DateTime.UtcNow; RfCache.Add(rm.Groups[2].Value.TrimEnd(), Now()); } }
                if (!job.IsCalibration)
                {
                    if (text.IndexOf("Now connected to IGate server", StringComparison.OrdinalIgnoreCase) >= 0) Net.Ok("igate");
                    else if (System.Text.RegularExpressions.Regex.IsMatch(text, @"(Unable to connect to|Lost connection to|Error.*connect.*) IGate server", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) Net.Fail("igate", text.Trim());
                }
            }
            Events.Publish(new Dictionary<string, object> { { "type", "line" }, { "job", job.Id }, { "tool", job.Tool }, { "s", stream }, { "text", text }, { "ts", Now() } });
        }

        static string NoSoundCard(string conf)
        {
            try
            {
                if (!File.Exists(conf)) return null;   // Dire Wolf says what's wrong itself
                foreach (var l in File.ReadAllLines(conf))
                    if (System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*ADEVICE0?\s+\S", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return null;
                return "Choose the radio's sound card first (Configuration, Radio and interface). Without one, Dire Wolf would use the Windows default sound devices: it would transmit into the PC speakers instead of the radio";
            }
            catch { return null; }
        }
        static string ConfPath(List<string> args, string cwd)
        {
            int i = args.IndexOf("-c");
            string name = i >= 0 && i + 1 < args.Count ? args[i + 1] : "direwolf.conf";
            string dir = string.IsNullOrEmpty(cwd) ? Program.ToolDir : Program.ResolvePath(cwd);
            return Path.IsPathRooted(name) ? name : Path.Combine(dir, name);
        }

        public static void Input(int id, string text)
        {
            Job j; lock (jobs) jobs.TryGetValue(id, out j);
            if (j == null) throw new Exception("That program is no longer running.");
            if (j.Kiss != null) return;
            if (j.Pty != null) { j.Pty.Write(text + "\r"); return; }
            j.Proc.StandardInput.Write(text + (Program.IsWindows ? "\r\n" : "\n"));
            j.Proc.StandardInput.Flush();
        }

        public static void Stop(int id)
        {
            Job j; lock (jobs) jobs.TryGetValue(id, out j);
            if (j == null) return;
            if (j.Tool == "direwolf") restartGen++;
            StopProcess(j);
        }

        // Ask the program to quit the way Ctrl+C would, so Dire Wolf releases PTT and closes its
        // ports cleanly. Ending it outright could leave a USB sound adapter's PTT pin keyed.
        static void StopProcess(Job j)
        {
            j.StopRequested = true;
            try
            {
                if (j.HasExited) return;
                if (j.Kiss != null) { j.Kiss.Stop(); return; }
                if (j.Pty != null) { j.Pty.CtrlC(); if (j.WaitForExit(4000)) return; }
                else if (Program.IsWindows && Console2.SendCtrlC(j.Pid) && j.WaitForExit(4000)) return;
                else if (!Program.IsWindows) { try { Process.Start("kill", "-INT " + j.Pid); if (j.WaitForExit(4000)) return; } catch (Exception qx) { Noticed.Note(qx); } }
                Log.Write("Stopping " + j.Tool + " the hard way");
                j.Kill();
            }
            catch (Exception qx) { Noticed.Note(qx); }
        }

        public static bool TncRunning { get { lock (jobs) return jobs.Values.Any(x => x.Tool == "direwolf" && !x.IsCalibration); } }
        public static volatile CatPtt AprsCat;
        public static volatile bool RunsBeaconsHere;   // 3.29: the running Dire Wolf leaves the beacons to CommsUnit
        public static string RunningRuntime;           // what the running Dire Wolf was started with, to tell whether a save needs a restart
        static string Norm(string t) { return string.Join("\n", t.Replace("\r\n", "\n").Split('\n').Select(l => System.Text.RegularExpressions.Regex.Replace(l.Trim(), @"\s+", " ")).Where(l => l.Length > 0 && !l.StartsWith("#"))); }
        public static bool NeedsRestartFor(string newText) { var rt = Ports.ForDw(Beacons.Runtime(newText) ?? newText); return RunningRuntime == null || Norm(rt) != Norm(RunningRuntime); }   // the APRS radio's CAT control while Dire Wolf runs (3.28: tuned for Winlink)
        public static DateTime LastRx = DateTime.MinValue;   // last packet heard on the radio
        // The config the TNC uses (or will use): the -c from the last start, in the Dire Wolf folder.
        public static string TncConfPath()
        {
            var args = new List<string>();
            try { var saved = Settings.Get("lastStart"); if (saved != null) foreach (var o in Program.Json.Deserialize<List<object>>(saved)) args.Add(Convert.ToString(o)); } catch (Exception qx) { Noticed.Note(qx); }
            return ConfPath(args, null);
        }
        // Stop the TNC and start it again the same way (to switch its igate on or off, or reconnect it).
        static readonly object tncGate = new object();
        public static void RestartTnc(string why)
        {
            lock (tncGate)   // one restart at a time, so two quick ones can't start Dire Wolf twice
            {
                Log.Write("Restarting the TNC: " + why);
                StopTnc();
                for (int i = 0; i < 100 && TncRunning; i++) Thread.Sleep(100);
                if (!TncRunning) StartTnc();
            }
        }

        public static void StartTnc()
        {
            lock (tncGate) StartTncLocked();
        }
        static void StartTncLocked()
        {
            if (TncRunning || Demo.Playing) return;
            var args = new List<string>();
            string saved = Settings.Get("lastStart");
            try { if (saved != null) foreach (var o in Program.Json.Deserialize<List<object>>(saved)) args.Add(Convert.ToString(o)); } catch (Exception qx) { Noticed.Note(qx); }
            if (args.Count == 0) args.AddRange(new[] { "-t", "0", "-c", "direwolf.conf", "-a", "30" });
            Start("direwolf", args, null, false, null);
        }

        public static void StopTnc()
        {
            restartGen++;
            List<Job> all; lock (jobs) all = jobs.Values.Where(x => x.Tool == "direwolf" && !x.IsCalibration).ToList();
            foreach (var j in all) StopProcess(j);
        }

        public static List<Dictionary<string, object>> List()
        {
            lock (jobs) return jobs.Values.Select(j => new Dictionary<string, object> {
                { "job", j.Id }, { "tool", j.Tool }, { "started", j.Started.ToString("o") }, { "cmd", j.Tool + " " + string.Join(" ", j.Args ?? new List<string>()) }, { "calib", j.IsCalibration }, { "ts", Epoch(j.Started.ToUniversalTime()) } }).ToList();
        }

        public static void KillAll()
        {
            ShuttingDown = true;
            try { Demo.StopRecording(); } catch (Exception qx) { Noticed.Note(qx); }   // a recording in progress is saved, not lost
            try { Ais.SaveNow(); } catch (Exception qx) { Noticed.Note(qx); }
            try { Sdr.StopAll(); } catch (Exception qx) { Noticed.Note(qx); }
            try { SdrAprs.Stop(); } catch (Exception qx) { Noticed.Note(qx); }
            try { AntTune.Quit(); } catch (Exception qx) { Noticed.Note(qx); }   // 3.93.0: before their ports are closed
            try { DataLinks.StopAll(); } catch (Exception qx) { Noticed.Note(qx); }   // 3.33: the connections' own Dire Wolfs and VARAs
            try { IsCache.Save(); } catch (Exception qx) { Noticed.Note(qx); }
            try { RfCache.Save(); } catch (Exception qx) { Noticed.Note(qx); }
            try { AcTypes.Save(); } catch (Exception qx) { Noticed.Note(qx); }
            List<Job> all; lock (jobs) all = jobs.Values.ToList();
            foreach (var j in all.Where(x => x.Tool == "direwolf")) StopProcess(j);   // release PTT first
            foreach (var j in all) { j.StopRequested = true; try { if (!j.HasExited) j.Kill(); } catch (Exception qx) { Noticed.Note(qx); } }
        }

        // Quote arguments using the rules the Microsoft C runtime uses to split a command line.
        public static string BuildArgs(List<string> args)
        {
            var sb = new StringBuilder();
            foreach (var a in args ?? new List<string>())
            {
                if (sb.Length > 0) sb.Append(' ');
                if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"', '\n' }) < 0) { sb.Append(a); continue; }
                sb.Append('"');
                int bs = 0;
                foreach (char c in a)
                {
                    if (c == '\\') { bs++; continue; }
                    if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
                    sb.Append('\\', bs); bs = 0; sb.Append(c);
                }
                sb.Append('\\', bs * 2);
                sb.Append('"');
            }
            return sb.ToString();
        }
    }

    // ---------------------------------------------------------------- UI window
    static class Ui
    {
        static bool BrowserRunning(string profile) { try { return File.Exists(Path.Combine(profile, "lockfile")) && IsLocked(Path.Combine(profile, "lockfile")); } catch { return false; } }
        static bool IsLocked(string f) { try { using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false; } catch { return true; } }
        public static int PageLoads;   // pages served since this copy started
        public static void Launch(string url) { Launch(url, null); }
        public static void Remember(string url) { try { var d = Path.Combine(Program.AppDataDir, "WebView"); if (Program.IsWindows && Directory.Exists(d)) File.WriteAllText(Path.Combine(d, "commsunit-window.txt"), url); } catch (Exception qx) { Noticed.Note(qx); } }
        public static void Launch(string url, string kind)
        {
            if (!Program.IsWindows) { Log.Write("Would open window: " + url); return; }
            string profile = Path.Combine(Program.AppDataDir, "WebView");
            // 3.46.3: one main window and one pop-out map. One that's open is brought forward; one left over from a
            // CommsUnit that has ended (another address) is closed first.
            string urlFile = Path.Combine(profile, kind == "map" ? "commsunit-map.txt" : "commsunit-window.txt");
            try
            {
                var open = OwnWin.Find(kind == "map");
                if (open != IntPtr.Zero)
                {
                    string was = null; try { was = File.ReadAllText(urlFile).Trim(); } catch (Exception qx) { Noticed.Note(qx); }
                    if (was == url) { OwnWin.Front(open); Log.Write("Brought the open " + (kind == "map" ? "map " : "") + "window forward"); return; }
                    OwnWin.Close(open); Log.Write("Closed a window left over from an earlier start");
                }
                Directory.CreateDirectory(profile); File.WriteAllText(urlFile, url);
            }
            catch (Exception ex) { Log.Write("Window check: " + ex.Message); }
            // 3.44.1: the window's taskbar picture is the page's icon, which the browser keeps in its profile. After the
            // 3.42 logo it kept showing the old one, so forget the stored icons once per version (before the browser starts).
            if (Settings.Get("iconReset") != Updater.CurrentText && !BrowserRunning(profile))
            {
                foreach (var f in new[] { "Favicons", "Favicons-journal" }) try { var fp = Path.Combine(profile, "Default", f); if (File.Exists(fp)) File.Delete(fp); } catch (Exception qx) { Noticed.Note(qx); }
                Settings.Set("iconReset", Updater.CurrentText);
            }
            string common = "--app=\"" + url + "\" --user-data-dir=\"" + profile + "\" --no-first-run --no-default-browser-check " +
                            (kind == "map" ? "--window-size=1280,860 " : "--window-size=1440,920 ") + "--disable-features=Translate,msEdgeSidebarV2 --disable-sync --autoplay-policy=no-user-gesture-required";   // the emergency squawk alarm must sound without a click first
            foreach (var exe in BrowserCandidates())
            {
                if (!File.Exists(exe)) continue;
                try
                {
                    // ShellExecute so the browser doesn't inherit our handles (such as the listening socket).
                    var before = Program.StartMinimized ? MinWin.Windows() : null;
                    Process.Start(new ProcessStartInfo(exe, common) { UseShellExecute = true, WindowStyle = Program.StartMinimized ? ProcessWindowStyle.Minimized : ProcessWindowStyle.Normal });
                    Log.Write("Opened window with " + exe + (Program.StartMinimized ? ", minimized" : ""));
                    if (before != null) MinWin.MinimizeNew(before, 20000);
                    return;
                }
                catch (Exception ex) { Log.Write("Could not start " + exe + ": " + ex.Message); }
            }
            Log.Write("No Edge or Chrome found; opening the default browser");
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { Log.Write("Default browser failed: " + ex.Message); }
        }

        public static IEnumerable<string> Browsers() { return BrowserCandidates(); }
        static IEnumerable<string> BrowserCandidates()
        {
            string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)";
            string pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files";
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe");
            yield return Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe");
            yield return Path.Combine(local, @"Microsoft\Edge\Application\msedge.exe");
            yield return Path.Combine(pf, @"Google\Chrome\Application\chrome.exe");
            yield return Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe");
            yield return Path.Combine(local, @"Google\Chrome\Application\chrome.exe");
            yield return Path.Combine(pf, @"BraveSoftware\Brave-Browser\Application\brave.exe");
        }

        // 3.59.1: Windows opens a background program's window behind the one in use, so the Browse window could be hidden under
        // CommsUnit. While it's open, it's kept above other windows; a second click on Browse brings it up again.
        delegate bool EachWindow(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, EachWindow f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        static int pickThread;
        static bool RaisePick()
        {
            uint t = (uint)Volatile.Read(ref pickThread); bool any = false; if (t == 0) return false;
            EnumThreadWindows(t, (h, l) => { if (IsWindowVisible(h)) { SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040); SetForegroundWindow(h); any = true; } return true; }, IntPtr.Zero);   // topmost; size and place unchanged
            return any;
        }
        // Native Windows file / folder pickers (must run on an STA thread).
        public static string Pick(string kind, string filter, string initial, string title)
        {
            if (!Program.IsWindows) return null;
            if (Volatile.Read(ref pickThread) != 0) { try { RaisePick(); } catch (Exception qx) { Noticed.Note(qx); } return null; }
            string result = null, failed = null;
            var t = new Thread(() =>
            {
                System.Threading.Timer up = null;
                try
                {
                    Volatile.Write(ref pickThread, (int)GetCurrentThreadId());
                    int n = 0; up = new System.Threading.Timer(_ => { if (Interlocked.Increment(ref n) <= 6) try { RaisePick(); } catch (Exception qx) { Noticed.Note(qx); } }, null, 250, 250);   // the first second and a half, as it appears
                    var owner = new System.Windows.Forms.Form { TopMost = true, ShowInTaskbar = false, Width = 0, Height = 0, StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen };
                    owner.Show(); owner.Activate();
                    if (kind == "folder")
                    {
                        bool done = false;
                        try { result = FolderPicker.Show(owner.Handle, initial, title ?? "Choose a folder"); done = true; } catch (Exception qx) { Noticed.Note(qx); }
                        if (!done)
                        using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = title ?? "Choose a folder", ShowNewFolderButton = true })
                        {
                            if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial)) d.SelectedPath = initial;
                            if (d.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK) result = d.SelectedPath;
                        }
                    }
                    else
                    {
                        System.Windows.Forms.FileDialog d = kind == "save"
                            ? (System.Windows.Forms.FileDialog)new System.Windows.Forms.SaveFileDialog { OverwritePrompt = true }
                            : new System.Windows.Forms.OpenFileDialog { CheckFileExists = true };
                        using (d)
                        {
                            d.Filter = string.IsNullOrEmpty(filter) ? "All files (*.*)|*.*" : filter;
                            if (!string.IsNullOrEmpty(title)) d.Title = title;
                            if (!string.IsNullOrEmpty(initial))
                            {
                                string full = Program.ResolvePath(initial);
                                if (Directory.Exists(full)) d.InitialDirectory = full;
                                else { try { d.InitialDirectory = Path.GetDirectoryName(full); d.FileName = Path.GetFileName(full); } catch (Exception qx) { Noticed.Note(qx); } }
                            }
                            else d.InitialDirectory = Program.ToolDir;
                            if (d.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK) result = d.FileName;
                        }
                    }
                    owner.Close();
                }
                catch (Exception ex) { failed = ex.Message; Log.Write("Browse window: " + ex.Message); }
                finally { if (up != null) up.Dispose(); Volatile.Write(ref pickThread, 0); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (failed != null) throw new Exception("The Browse window couldn't open (" + failed + "). Paste the full path in the box instead.");
            return result;
        }
    }

    // ---------------------------------------------------------------- modern Windows folder picker (IFileOpenDialog)
    static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogCo { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string pszPath, IntPtr pbc, [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem ppv);

        public static string Show(IntPtr owner, string initial, string title)
        {
            var dlg = (IFileOpenDialog)new FileOpenDialogCo();
            try
            {
                uint opts; dlg.GetOptions(out opts);
                dlg.SetOptions(opts | 0x20 /*PICKFOLDERS*/ | 0x40 /*FORCEFILESYSTEM*/);
                dlg.SetTitle(title);
                if (!string.IsNullOrEmpty(initial))
                {
                    string full = Program.ResolvePath(initial);
                    if (Directory.Exists(full))
                    {
                        try { IShellItem f; SHCreateItemFromParsingName(full, IntPtr.Zero, new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), out f); dlg.SetFolder(f); } catch (Exception qx) { Noticed.Note(qx); }
                    }
                }
                int hr = dlg.Show(owner);
                if (hr != 0) return null; // cancelled
                IShellItem item; dlg.GetResult(out item);
                string path; item.GetDisplayName(0x80058000 /*SIGDN_FILESYSPATH*/, out path);
                return path;
            }
            finally { Marshal.ReleaseComObject(dlg); }
        }
    }
}
