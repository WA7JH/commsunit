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
[assembly: AssemblyVersion("3.21.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.6", FrameworkDisplayName = ".NET Framework 4.6")]
[assembly: AssemblyFileVersion("3.21.0.0")]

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
        public static string AppDataDir;
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        static int sseClients = 0;
        static DateTime lastClientSeen = DateTime.UtcNow;
        static bool everConnected = false;
        public static void ClientConnected() { Interlocked.Increment(ref sseClients); everConnected = true; lastClientSeen = DateTime.UtcNow; }
        public static void ClientDisconnected() { Interlocked.Decrement(ref sseClients); lastClientSeen = DateTime.UtcNow; }

        public static bool ServiceMode, StartMinimized, TrayOnly; public static string ToolDirArg, MyUrl;
        public static int RunPublic(string[] a) { return Run(a); }
        public static bool SelfTestPublic(string url) { return SelfTest(url); }
        [STAThread]
        static int Main(string[] args)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            AppDataDir = Path.Combine(local, "CommsUnit");
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--data" && i + 1 < args.Length) AppDataDir = args[++i];   // the service: this user's folder
                else if (args[i] == "--service") ServiceMode = true;
            }
            // Formerly Dire Wolf Studio: copy its settings, maps, objects and backups over the first time (the old folder is left as it was).
            string oldDir = Path.Combine(local, "DireWolfStudio"); bool migrated = false;
            try { if (!Directory.Exists(AppDataDir) && Directory.Exists(oldDir)) { CopyDir(oldDir, AppDataDir); migrated = true; } } catch { }
            try { Directory.CreateDirectory(AppDataDir); } catch { }
            Log.Start(Path.Combine(AppDataDir, "studio.log"));
            if (migrated) Log.Write("Copied settings from the Dire Wolf Studio folder (" + oldDir + ")");
            if (IsWindows && Saver.IsSaverStart(args)) { try { return Saver.Run(args); } catch (Exception ex) { Log.Write("Screen saver: " + ex.Message); return 1; } }

            Jobs.DwLogPath = Path.Combine(AppDataDir, "direwolf.log");   // everything Dire Wolf prints, for troubleshooting
            try { if (File.Exists(Jobs.DwLogPath) && new FileInfo(Jobs.DwLogPath).Length > 2 * 1024 * 1024) { File.Copy(Jobs.DwLogPath, Jobs.DwLogPath + ".old", true); File.Delete(Jobs.DwLogPath); } } catch { }
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Fatal(e.ExceptionObject as Exception);
            if (ServiceMode && IsWindows && !Environment.UserInteractive) { Log.Write("Starting as a Windows service"); System.ServiceProcess.ServiceBase.Run(new CuService(args)); return 0; }
            try { return Run(args); }
            catch (Exception ex) { Fatal(ex); return 1; }
        }

        static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) { var n = Path.GetFileName(f); if (n == "instance.txt") continue; try { File.Copy(f, Path.Combine(to, n), false); } catch { } }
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
                catch { }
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
                try { SetProcessDPIAware(); } catch { }
                try { System.Windows.Forms.Application.EnableVisualStyles(); } catch { }
            }

            // Just restarted (an update, or Restart the service): the same address and token as before.
            bool restarted = Updater.TakeRestart(ref fixedPort);
            if (restarted) Log.Write("Restarted: taking back port " + fixedPort);

            // CommsUnit is installed as a Windows service (3.17): a copy started by the tray icon, at sign-in or from the
            // shortcut never starts a second station. It waits for the service to answer, then shows its tray icon or window.
            if (!restarted && !ServiceMode && IsWindows && (openBrowser || TrayOnly || Background))
            {
                string svcState = "none"; try { svcState = Convert.ToString(WinService.Status()["state"]); } catch { }
                if (svcState != "none" && Background) try { if (Startup.Enabled) { Startup.Enabled = false; Log.Write("The CommsUnit service is installed: turned off the old \"start at sign-in\" (the service starts the station; the tray icon shows at sign-in)"); } } catch { }
                if (svcState == "running" || svcState == "starting")
                {
                    string instPath = Path.Combine(AppDataDir, "instance.txt"); bool up = false;
                    for (int i = 0; i < 120 && !up; i++)
                    {
                        string cur = ""; try { cur = File.ReadAllText(instPath).Trim(); } catch { }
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
                try { old = File.ReadAllText(instFile).Trim(); } catch { }
                if (old.Length > 0 && SelfTest(old))
                {
                    bool svc = false;
                    try { var u = new Uri(old); using (var wc = new WebClient()) svc = wc.DownloadString("http://127.0.0.1:" + u.Port + "/api/service" + u.Query).Contains("\"thisIsService\":true"); } catch { }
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
                string old = ""; try { old = File.ReadAllText(instFile).Trim(); } catch { }
                if (old.Length > 0 && SelfTest(old))
                {
                    Log.Write("Service: a copy started by hand is running; asking it to hand over");
                    try { var u = new Uri(old); using (var wc = new WebClient()) { wc.Headers["Content-Type"] = "application/json"; wc.UploadString("http://127.0.0.1:" + u.Port + "/api/service" + u.Query, "{\"action\":\"handover\"}"); } } catch (Exception ex) { Log.Write("Service: handover request failed: " + ex.Message); }
                    Thread.Sleep(6000);
                }
            }
            ToolDir = toolArg ?? Settings.Get("toolDir");
            if (ToolDir == null || !HasTool(ToolDir, "direwolf")) ToolDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!HasTool(ToolDir, "direwolf"))
            {
                // Common layout: the studio exe sits next to (or one level above) the direwolf folder.
                foreach (var d in SafeDirs(AppDomain.CurrentDomain.BaseDirectory))
                    if (HasTool(d, "direwolf")) { ToolDir = d; break; }
            }
            ToolDir = ToolDir.TrimEnd('\\', '/');
            try { foreach (var cf in Directory.GetFiles(ToolDir, "*.conf")) ConfMeta.Migrate(cf); } catch { }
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
                for (int t = 0; ; t++) { try { Port = server.Start(fixedPort); break; } catch (Exception ex) { if (t >= 40) { Log.Write("Couldn't take back port " + fixedPort + ": " + ex.Message); Port = server.Start(0); break; } Thread.Sleep(500); } }
            }
            else Port = server.Start(fixedPort);
            string url = "http://127.0.0.1:" + Port + "/?t=" + Token; MyUrl = url;
            Log.Write("Listening on 127.0.0.1:" + Port);
            ObjectBeacons.Init(); KillQueue.Init(); AcBeacons.Init(); MsgHost.Init(); Net.Init(); LightList.Init();
            IsCache.Init(); RfCache.Init(); History.Init(); AcTypes.Init(); Addr.Init();
            IsBeacon.Init();
            AprsIs.AutoStart();
            Adsb.AutoStart();
            AcRegistry.Init();
            Ais.AutoStart();
            Sdr.AutoStart();
            try { File.WriteAllText(instFile, url); } catch { }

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
                if (restarted) new Thread(() => { for (int i = 0; i < 60 && Ui.PageLoads == 0; i++) Thread.Sleep(500); if (Ui.PageLoads == 0) Ui.Launch(url); else Log.Write("Restarted: the open window reconnected"); }) { IsBackground = true }.Start();
                else Ui.Launch(url);
            }

            if (IsWindows && openBrowser) Tray.Run(url);   // message loop until the window closes or Quit is chosen
            else
            {
                while (true) Thread.Sleep(1000);
            }

            Log.Write("Exiting");
            Jobs.KillAll();
            try { File.Delete(instFile); } catch { }
            return 0;
        }

        // Should the app exit? True a few seconds after the last window closes.
        public static bool KeepRunning { get { return Background || ServiceMode || Settings.Get("keepRunning") == "true"; } }
        public static bool WindowsOpen { get { return sseClients > 0; } }
        public static bool WindowClosed
        {
            get { return everConnected && sseClients <= 0 && (DateTime.UtcNow - lastClientSeen).TotalSeconds > 8; }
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
            try { list.AddRange(Directory.GetDirectories(root)); } catch { }
            try { var p = Directory.GetParent(root.TrimEnd('\\', '/')); if (p != null) list.Add(p.FullName); } catch { }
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
            try { lock (gate) File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine); } catch { }
            try { Console.WriteLine(msg); } catch { }
        }
    }

    // ---------------------------------------------------------------- CAT push to talk (Dire Wolf for Windows has no hamlib)
    // The configuration carries a comment line such as
    //   # CommsUnit CAT PTT: protocol=anytone port=COM5 baud=115200 civ=94 channel=0
    // Dire Wolf runs with "-d o", prints "PTT 0 = 1" / "PTT 0 = 0", and we send the radio's own commands.
    class CatPtt
    {
        public string Protocol, Port; public int Baud = 115200, Channel = 0; byte Civ = 0x94;
        public void SetCiv(string hex) { int a; if (!string.IsNullOrEmpty(hex) && int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out a)) Civ = (byte)a; }
        System.IO.Ports.SerialPort sp; Stream fakeOut; System.Threading.Timer keepAlive;
        readonly object gate = new object(); bool keyed;
        static readonly System.Text.RegularExpressions.Regex PttLine = new System.Text.RegularExpressions.Regex(@"^\s*PTT\s+(\d+)\s*=\s*([01])\s*$");

        public string Describe
        {
            get { return Protocol == "anytone" ? "AnyTone mic protocol" : Protocol == "icom" ? "Icom CI-V, address " + Civ.ToString("X2") : Protocol == "yaesu" ? "Yaesu TX1;/TX0;" : "Kenwood/Elecraft TX;/RX;"; }
        }

        public static CatPtt ForConfig(string path)
        {
            try
            {
                ConfMeta.Migrate(path);
                var kept = ConfMeta.Value(path, "cat");
                var src = !string.IsNullOrEmpty(kept) ? new[] { "# CommsUnit CAT PTT: " + kept } : File.Exists(path) ? File.ReadAllLines(path) : new string[0];
                foreach (var raw in src)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(raw, @"^#\s*(?:CommsUnit|Dire Wolf Studio) CAT PTT:\s*(.*)$");
                    if (!m.Success) continue;
                    var c = new CatPtt();
                    foreach (System.Text.RegularExpressions.Match kv in System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, @"(\w+)=(\S+)"))
                    {
                        string k = kv.Groups[1].Value.ToLowerInvariant(), v = kv.Groups[2].Value;
                        if (k == "protocol") c.Protocol = v.ToLowerInvariant();
                        else if (k == "port") c.Port = v;
                        else if (k == "baud") int.TryParse(v, out c.Baud);
                        else if (k == "channel") int.TryParse(v, out c.Channel);
                        else if (k == "civ") { int a; if (int.TryParse(v, System.Globalization.NumberStyles.HexNumber, null, out a)) c.Civ = (byte)a; }
                    }
                    if (string.IsNullOrEmpty(c.Port) || string.IsNullOrEmpty(c.Protocol)) return null;
                    if (c.Protocol == "anytone") c.Baud = 115200;
                    return c;
                }
            }
            catch (Exception ex) { Log.Write("CAT PTT config: " + ex.Message); }
            return null;
        }

        public string Open()
        {
            try
            {
                if (Devices.Fake && Port.StartsWith("file:")) fakeOut = new FileStream(Port.Substring(5), FileMode.Create, FileAccess.Write, FileShare.Read);
                else
                {
                    sp = new System.IO.Ports.SerialPort(Port, Baud, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One)
                    { Handshake = System.IO.Ports.Handshake.None, WriteTimeout = 500 };
                    sp.Open();
                    try { sp.RtsEnable = false; sp.DtrEnable = false; } catch { }   // don't key anything by accident
                }
                if (Protocol == "anytone")   // the radio expects the mic's heartbeat about once a second
                    keepAlive = new System.Threading.Timer(_ => { lock (gate) { if (!keyed) Write(new byte[] { 0x06 }); } }, null, 0, 1000);
                Log.Write("CAT PTT open: " + Describe + " on " + Port + " at " + Baud);
                return null;
            }
            catch (Exception ex)
            {
                Log.Write("CAT PTT open failed on " + Port + ": " + ex.Message);
                Close();
                return ex is UnauthorizedAccessException ? "the port is in use by another program" : ex.Message;
            }
        }

        public void OnLine(string line)
        {
            var m = PttLine.Match(line);
            if (!m.Success || int.Parse(m.Groups[1].Value) != Channel) return;
            Key(m.Groups[2].Value == "1");
        }

        public void Key(bool on)
        {
            lock (gate)
            {
                keyed = on;
                switch (Protocol)
                {
                    case "anytone": Write(new byte[] { 0x41, (byte)(on ? 1 : 0), 0, 0, 0, 0, 0, 0x06 }); break;
                    case "icom": Write(new byte[] { 0xFE, 0xFE, Civ, 0xE0, 0x1C, 0x00, (byte)(on ? 1 : 0), 0xFD }); break;
                    case "yaesu": Write(Encoding.ASCII.GetBytes(on ? "TX1;" : "TX0;")); break;
                    default: Write(Encoding.ASCII.GetBytes(on ? "TX;" : "RX;")); break;
                }
            }
        }

        void Write(byte[] b)
        {
            try
            {
                if (fakeOut != null) { fakeOut.Write(b, 0, b.Length); fakeOut.Flush(); }
                else if (sp != null && sp.IsOpen) sp.Write(b, 0, b.Length);
            }
            catch (Exception ex) { Log.Write("CAT PTT write failed: " + ex.Message); }
        }

        public void Close()
        {
            try { if (keepAlive != null) keepAlive.Dispose(); } catch { }
            keepAlive = null;
            lock (gate)
            {
                if (sp != null || fakeOut != null) { Key(false); Thread.Sleep(50); }   // always leave the radio unkeyed
                try { if (sp != null) sp.Close(); } catch { }
                try { if (fakeOut != null) fakeOut.Close(); } catch { }
                sp = null; fakeOut = null;
            }
        }
    }

    // ---------------------------------------------------------------- Ctrl+C for console programs
    static class Console2
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(uint pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool FreeConsole();
        [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
        [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);
        static readonly object gate = new object();

        public static bool SendCtrlC(int pid)
        {
            lock (gate)
            {
                try
                {
                    FreeConsole();
                    if (!AttachConsole((uint)pid)) return false;
                    SetConsoleCtrlHandler(IntPtr.Zero, true);      // don't stop ourselves
                    bool ok = GenerateConsoleCtrlEvent(0, 0);
                    Thread.Sleep(300);
                    FreeConsole();
                    Thread.Sleep(200);
                    SetConsoleCtrlHandler(IntPtr.Zero, false);
                    return ok;
                }
                catch (Exception ex) { Log.Write("Ctrl+C failed: " + ex.Message); return false; }
            }
        }
    }


    // ---------------------------------------------------------------- Pseudo console for Dire Wolf
    // Dire Wolf never flushes its output. Through a pipe, Windows holds it back in 4 KB chunks, so the
    // level meter, packets and "PTT 0 = 1" (CAT keying) arrive late or only when it exits. Run in a
    // pseudo console (Windows 10 1809 and later), its output is treated as going to a screen and arrives at once.
    class VtLines
    {
        readonly Action<string> emit;
        readonly StringBuilder line = new StringBuilder();
        readonly StringBuilder param = new StringBuilder();
        int state;   // 0 text, 1 after ESC, 2 CSI, 3 OSC, 4 OSC after ESC, 5 skip one char
        public VtLines(Action<string> emit) { this.emit = emit; }

        public void Feed(string chunk)
        {
            foreach (char c in chunk)
            {
                switch (state)
                {
                    case 0:
                        if (c == '\x1b') state = 1;
                        else if (c == '\n') Flush(true);
                        else if (c == '\b') { if (line.Length > 0) line.Length--; }
                        else if (c >= ' ' || c == '\t') line.Append(c);
                        break;
                    case 1:
                        if (c == '[') { state = 2; param.Length = 0; }
                        else if (c == ']') state = 3;
                        else if (c == '(' || c == ')' || c == '#' || c == '%') state = 5;
                        else state = 0;
                        break;
                    case 2:
                        if (c >= '@' && c <= '~') { Csi(c, param.ToString()); state = 0; }
                        else param.Append(c);
                        break;
                    case 3:
                        if (c == '\x07') state = 0; else if (c == '\x1b') state = 4;
                        break;
                    case 4:
                        state = c == '\\' ? 0 : 3;
                        break;
                    case 5:
                        state = 0;
                        break;
                }
            }
        }

        void Csi(char final, string p)
        {
            int n = 1; int.TryParse(p.Split(new[] { ';' })[0].TrimStart('?'), out n); if (n < 1) n = 1;
            if (final == 'C') line.Append(' ', Math.Min(n, 400));          // the console sends runs of spaces as "move right"
            else if ((final == 'H' || final == 'f') && line.Length > 0) Flush(false);   // moved to another row
        }

        public void Flush(bool always)
        {
            string t = line.ToString().TrimEnd(' ');
            line.Length = 0;
            if (always || t.Length > 0) emit(t);
        }
    }

    class Pty
    {
        [StructLayout(LayoutKind.Sequential)] struct COORD { public short X, Y; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO
        {
            public int cb; public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)] struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }
        [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [DllImport("kernel32.dll", SetLastError = true)] static extern int CreatePseudoConsole(COORD size, SafeFileHandle hInput, SafeFileHandle hOutput, uint flags, out IntPtr hPC);
        [DllImport("kernel32.dll")] static extern void ClosePseudoConsole(IntPtr hPC);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr sa, int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr retSize);
        [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code);

        IntPtr hPC, hProcess;
        FileStream input;
        Thread reader;
        public int Pid;
        volatile bool exited;
        public int ExitCode = -1;
        readonly object inGate = new object();

        public static Pty Start(string exe, string args, string dir, Action<string> onLine, Action<int> onExit)
        {
            SafeFileHandle inRead, inWrite, outRead, outWrite;
            if (!CreatePipe(out inRead, out inWrite, IntPtr.Zero, 0)) throw new Win32Exception();
            if (!CreatePipe(out outRead, out outWrite, IntPtr.Zero, 0)) throw new Win32Exception();
            var t = new Pty();
            int hr = CreatePseudoConsole(new COORD { X = 1024, Y = 40 }, inRead, outWrite, 0, out t.hPC);
            if (hr != 0) throw new Exception("CreatePseudoConsole failed (0x" + hr.ToString("X") + ")");

            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            IntPtr list = Marshal.AllocHGlobal(size);
            try
            {
                if (!InitializeProcThreadAttributeList(list, 1, 0, ref size)) throw new Win32Exception();
                if (!UpdateProcThreadAttribute(list, 0, (IntPtr)0x00020016, t.hPC, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception();
                var si = new STARTUPINFOEX();
                si.StartupInfo.cb = Marshal.SizeOf(typeof(STARTUPINFOEX));
                si.lpAttributeList = list;
                PROCESS_INFORMATION pi;
                var cmd = new StringBuilder("\"" + exe + "\" " + args);
                if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x00080000 /* EXTENDED_STARTUPINFO_PRESENT */, IntPtr.Zero, dir, ref si, out pi))
                    throw new Win32Exception();
                CloseHandle(pi.hThread);
                t.hProcess = pi.hProcess; t.Pid = pi.dwProcessId;
            }
            catch { ClosePseudoConsole(t.hPC); inWrite.Dispose(); outRead.Dispose(); throw; }
            finally { DeleteProcThreadAttributeList(list); Marshal.FreeHGlobal(list); inRead.Dispose(); outWrite.Dispose(); }

            t.input = new FileStream(inWrite, FileAccess.Write, 1);
            var vt = new VtLines(onLine);
            t.reader = new Thread(() =>
            {
                var dec = new UTF8Encoding(false).GetDecoder();
                var buf = new byte[4096]; var chars = new char[4096 + 4];
                try
                {
                    using (var fs = new FileStream(outRead, FileAccess.Read, 1))
                        for (int n; (n = fs.Read(buf, 0, buf.Length)) > 0; )
                            vt.Feed(new string(chars, 0, dec.GetChars(buf, 0, n, chars, 0)));
                }
                catch { }
                vt.Flush(false);
            }) { IsBackground = true, Name = "pty reader" };
            t.reader.Start();

            new Thread(() =>
            {
                WaitForSingleObject(t.hProcess, 0xFFFFFFFF);
                uint code; t.ExitCode = GetExitCodeProcess(t.hProcess, out code) ? (int)code : -1;
                t.exited = true;
                Thread.Sleep(200);                 // let the last output arrive
                ClosePseudoConsole(t.hPC);         // ends the output pipe, so the reader finishes
                t.reader.Join(3000);
                try { t.input.Dispose(); } catch { }
                CloseHandle(t.hProcess);
                onExit(t.ExitCode);
            }) { IsBackground = true, Name = "pty wait" }.Start();
            return t;
        }

        public bool HasExited { get { return exited; } }
        public bool WaitForExit(int ms) { var end = DateTime.Now.AddMilliseconds(ms); while (!exited && DateTime.Now < end) Thread.Sleep(50); return exited; }
        public void Write(string text) { lock (inGate) { var b = Encoding.UTF8.GetBytes(text); input.Write(b, 0, b.Length); input.Flush(); } }
        public void CtrlC() { try { Write("\x03"); } catch { } }
        public void Kill() { if (!exited) TerminateProcess(hProcess, 1); }
    }

    // ---------------------------------------------------------------- GPS: Windows location or an NMEA receiver on a COM port
    static class Gps
    {
        public static Dictionary<string, object> Read(string source, int baud)
        {
            if (string.IsNullOrEmpty(source) || source == "windows") return Windows();
            if (Devices.Fake && source.StartsWith("file:")) return ParseFile(source.Substring(5));
            return Nmea(source, baud);
        }

        static Dictionary<string, object> Fix(double lat, double lon, string src, Dictionary<string, object> extra)
        {
            var d = new Dictionary<string, object> { { "lat", lat }, { "lon", lon }, { "source", src } };
            if (extra != null) foreach (var kv in extra) d[kv.Key] = kv.Value;
            return d;
        }

        // Windows location (built-in GPS, or Windows' Wi-Fi and network positioning).
        // System.Device is loaded by name so this builds without it; it is part of .NET Framework on Windows.
        static Dictionary<string, object> Windows()
        {
            if (Devices.Fake) return Fix(47.56501, -122.62402, "Windows location", new Dictionary<string, object> { { "accuracy", 18.0 } });
            if (!Program.IsWindows) throw new Exception("Windows location is only available on Windows.");
            Assembly asm;
            try { asm = Assembly.Load("System.Device, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089"); }
            catch { throw new Exception("Windows location isn't available on this computer."); }
            var wType = asm.GetType("System.Device.Location.GeoCoordinateWatcher");
            var accType = asm.GetType("System.Device.Location.GeoPositionAccuracy");
            object watcher = Activator.CreateInstance(wType, Enum.Parse(accType, "High"));
            try
            {
                wType.GetMethod("TryStart", new[] { typeof(bool), typeof(TimeSpan) }).Invoke(watcher, new object[] { false, TimeSpan.FromSeconds(10) });
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (DateTime.UtcNow < deadline)
                {
                    string perm = Convert.ToString(wType.GetProperty("Permission").GetValue(watcher, null));
                    string status = Convert.ToString(wType.GetProperty("Status").GetValue(watcher, null));
                    if (perm == "Denied" || status == "Disabled")
                        throw new Exception("Windows location is turned off for desktop apps. In Windows Settings, open Privacy & security > Location, turn on Location services and \"Let desktop apps access your location\", then try again.");
                    object pos = wType.GetProperty("Position").GetValue(watcher, null);
                    object loc = pos == null ? null : pos.GetType().GetProperty("Location").GetValue(pos, null);
                    if (loc != null && !(bool)loc.GetType().GetProperty("IsUnknown").GetValue(loc, null))
                    {
                        double lat = (double)loc.GetType().GetProperty("Latitude").GetValue(loc, null);
                        double lon = (double)loc.GetType().GetProperty("Longitude").GetValue(loc, null);
                        double acc = (double)loc.GetType().GetProperty("HorizontalAccuracy").GetValue(loc, null);
                        double alt = (double)loc.GetType().GetProperty("Altitude").GetValue(loc, null);
                        var extra = new Dictionary<string, object>();
                        if (!double.IsNaN(acc)) extra["accuracy"] = Math.Round(acc);
                        if (!double.IsNaN(alt)) extra["alt"] = Math.Round(alt);
                        return Fix(lat, lon, "Windows location", extra);
                    }
                    Thread.Sleep(500);
                }
                throw new Exception("Windows didn't report a position within 20 seconds. If this computer has no GPS, Windows uses nearby Wi-Fi networks, which needs Wi-Fi turned on.");
            }
            catch (TargetInvocationException ex) { throw new Exception("Windows location failed: " + (ex.InnerException ?? ex).Message); }
            finally { try { wType.GetMethod("Stop").Invoke(watcher, null); ((IDisposable)watcher).Dispose(); } catch { } }
        }

        // A GPS that sends NMEA sentences on a serial or USB COM port. Tries the common speeds when baud is 0.
        static Dictionary<string, object> Nmea(string port, int baud)
        {
            var bauds = baud > 0 ? new[] { baud } : new[] { 4800, 9600, 38400, 115200 };
            bool sawNmea = false; int sats = -1; string lastErr = null;
            foreach (int b in bauds)
            {
                System.IO.Ports.SerialPort sp = null;
                try
                {
                    sp = new System.IO.Ports.SerialPort(port, b) { ReadTimeout = 1500, NewLine = "\n" };
                    try { sp.Open(); }
                    catch (UnauthorizedAccessException) { throw new Exception(port + " is in use by another program. If the TNC is reading this GPS, stop the TNC first, or close other GPS software."); }
                    catch (IOException ex) { throw new Exception("Couldn't open " + port + ": " + ex.Message); }
                    try { sp.DtrEnable = true; } catch { }
                    var deadline = DateTime.UtcNow.AddSeconds(b == bauds[0] && bauds.Length > 1 ? 3 : (bauds.Length > 1 ? 2.5 : 8));
                    while (DateTime.UtcNow < deadline)
                    {
                        string line;
                        try { line = sp.ReadLine().Trim(); } catch (TimeoutException) { continue; }
                        if (!line.StartsWith("$") || line.Length < 10 || !ChecksumOk(line)) continue;
                        if (!sawNmea) { sawNmea = true; deadline = DateTime.UtcNow.AddSeconds(8); }   // found the right speed: wait for a fix
                        var fix = Parse(line, ref sats);
                        if (fix != null) { fix["source"] = "GPS on " + port; fix["baud"] = b; return fix; }
                    }
                    if (sawNmea) break;
                }
                catch (Exception ex) when (ex.Message.Contains(port)) { throw; }
                catch (Exception ex) { lastErr = ex.Message; }
                finally { if (sp != null) { try { sp.Close(); } catch { } } }
            }
            if (sawNmea) throw new Exception("The GPS on " + port + " is talking but doesn't have a position fix yet" + (sats >= 0 ? " (" + sats + " satellites)" : "") + ". Give it a clear view of the sky and try again in a minute.");
            throw new Exception("No GPS data on " + port + (baud > 0 ? " at " + baud + " baud" : " at 4800, 9600, 38400 or 115200 baud") + ". Check that this is the GPS's port." + (lastErr != null ? " (" + lastErr + ")" : ""));
        }

        // One NMEA sentence: returns a position for a GGA with a fix or an RMC marked valid, else null.
        public static Dictionary<string, object> Parse(string line, ref int sats)
        {
            string[] f = line.Split(new[] { '*' })[0].Split(new[] { ',' });
            string type = f[0].Length >= 6 ? f[0].Substring(3) : "";
            double la, lo;
            if (type == "GGA" && f.Length > 9)
            {
                int.TryParse(f[7], out sats);
                int q; int.TryParse(f[6], out q);
                if (q > 0 && Coord(f[2], f[3], out la) && Coord(f[4], f[5], out lo))
                {
                    var d = Fix(la, lo, "GPS", new Dictionary<string, object> { { "sats", sats } });
                    double alt; if (double.TryParse(f[9], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out alt)) d["alt"] = Math.Round(alt);
                    return d;
                }
            }
            else if (type == "RMC" && f.Length > 6 && f[2] == "A" && Coord(f[3], f[4], out la) && Coord(f[5], f[6], out lo))
                return Fix(la, lo, "GPS", new Dictionary<string, object> { { "sats", sats } });
            return null;
        }

        // Test hook (simulated devices only): run the parser over sentences in a text file.
        public static Dictionary<string, object> ParseFile(string path)
        {
            int sats = -1; bool saw = false;
            foreach (var raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (!line.StartsWith("$") || line.Length < 10 || !ChecksumOk(line)) continue;
                saw = true;
                var fix = Parse(line, ref sats);
                if (fix != null) { fix["source"] = "GPS file"; return fix; }
            }
            throw new Exception(saw ? "The GPS is talking but doesn't have a position fix yet (" + sats + " satellites)." : "No GPS data.");
        }

        static bool ChecksumOk(string line)
        {
            int star = line.IndexOf('*');
            if (star < 0) return true;
            if (star + 3 > line.Length) return false;
            int sum = 0;
            for (int i = 1; i < star; i++) sum ^= line[i];
            int want;
            return int.TryParse(line.Substring(star + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out want) && want == sum;
        }

        // NMEA ddmm.mmmm / dddmm.mmmm plus hemisphere to decimal degrees.
        static bool Coord(string v, string hemi, out double deg)
        {
            deg = 0;
            double raw;
            if (string.IsNullOrEmpty(v) || !double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out raw)) return false;
            double d = Math.Floor(raw / 100), m = raw - d * 100;
            deg = d + m / 60.0;
            if (hemi == "S" || hemi == "W") deg = -deg;
            return true;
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
            try { bool old; using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) old = k != null && k.GetValue("DireWolfStudio") != null; if (old) Enabled = true; } catch { }
        }
    }

    // ---------------------------------------------------------------- tray icon (Windows)
    static class Tray
    {
        static System.Windows.Forms.NotifyIcon current;
        public static void Hide() { var i = current; if (i != null) try { i.Visible = false; } catch { } }
        public static void Run(string url)
        {
            TaskbarId.Start();
            var ctx = new System.Windows.Forms.ApplicationContext();
            var icon = new System.Windows.Forms.NotifyIcon(); current = icon;
            try { icon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location); } catch { icon.Icon = System.Drawing.SystemIcons.Application; }
            icon.Text = "CommsUnit";
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open CommsUnit", null, (s, e) => Ui.Launch(url));
            menu.Items.Add("Open in my web browser", null, (s, e) => { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } });
            menu.Items.Add("Show log file", null, (s, e) => { try { Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true }); } catch { } });
            menu.Items.Add("Show Dire Wolf's log", null, (s, e) => { try { if (Jobs.DwLogPath != null && File.Exists(Jobs.DwLogPath)) Process.Start(new ProcessStartInfo(Jobs.DwLogPath) { UseShellExecute = true }); } catch { } });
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
                    try { icon.ShowBalloonTip(6000, "CommsUnit is still running", Jobs.TncRunning ? "The TNC keeps running. Right-click this icon to open the window or quit." : "Right-click this icon to open the window or quit.", System.Windows.Forms.ToolTipIcon.Info); } catch { }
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
                            if (!p.WaitForExit(10000)) { try { p.Kill(); } catch { } }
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
                var until = DateTime.UtcNow.AddMilliseconds(1200);
                while ((Marshal.ReadInt32(hdr, flagsOff) & 1) == 0 && DateTime.UtcNow < until) Thread.Sleep(20);   // WHDR_DONE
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
                ports.Add(Port("COM3", "Silicon Labs CP210x USB to UART Bridge (COM3)")); ports.Add(Port("COM4", "Silicon Labs Dual CP2105 USB to UART Bridge: Enhanced COM Port (COM4)")); ports.Add(Port("COM5", "Silicon Labs Dual CP2105 USB to UART Bridge: Standard COM Port (COM5)"));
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
            return new Dictionary<string, object> { { "inputs", ins }, { "outputs", outs }, { "ports", ports } };
        }

        static Dictionary<string, object> Dev(int n, string name, string full)
        {
            string f = string.IsNullOrEmpty(full) ? (name ?? "").TrimEnd() : full, hw;
            lock (Hardware) Hardware.TryGetValue(f, out hw);
            var d = new Dictionary<string, object> { { "num", n }, { "name", (name ?? "").TrimEnd() }, { "full", f } };
            if (hw != null) d["hw"] = hw;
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
        public static void WithCaptureDevice(string name, Action<IMMDevice, string> use, out string fullName)
        {
            fullName = null;
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            IMMDeviceCollection col;
            if (en.EnumAudioEndpoints(1, 1, out col) != 0) return;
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

        static List<object> ComPorts()
        {
            var result = new List<object>();
            var names = new List<string>();
            try { names.AddRange(System.IO.Ports.SerialPort.GetPortNames()); } catch { }
            var desc = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // Friendly names (e.g. "...: Standard COM Port (COM5)") come from WMI; give it a few seconds at most.
            var t = new Thread(() =>
            {
                try
                {
                    using (var q = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                        foreach (System.Management.ManagementBaseObject mo in q.Get())
                        {
                            string nm = Convert.ToString(mo["Name"]);
                            int a = nm.LastIndexOf("(COM");
                            if (a < 0) continue;
                            int b = nm.IndexOf(')', a);
                            if (b < 0) continue;
                            string port = nm.Substring(a + 1, b - a - 1);
                            lock (desc) desc[port] = nm;
                        }
                }
                catch (Exception ex) { Log.Write("COM port names failed: " + ex.Message); }
            }) { IsBackground = true };
            t.Start();
            t.Join(4000);
            lock (desc) foreach (var k in desc.Keys) if (!names.Contains(k)) names.Add(k);
            names = names.Distinct().OrderBy(x => { int v; return int.TryParse(x.Replace("COM", ""), out v) ? v : 999; }).ToList();
            foreach (var p in names)
            {
                string d; lock (desc) desc.TryGetValue(p, out d);
                result.Add(Port(p, d ?? p));
            }
            return result;
        }
    }

    // ---------------------------------------------------------------- settings
    // ---------------------------------------------------------------- Backups: CommsUnit's settings plus direwolf.conf in one file.
    // A dated copy is kept automatically once a day (the last 14), and before every restore.
    // ---------------------------------------------------------------- Bulletins: BLN0-BLN9 (general), BLNA-BLNZ (announcements),
    // and group bulletins (BLN1KARS). Heard ones are kept 48 hours; your own repeat on a schedule until they expire.
    static class Bulletins
    {
        static readonly object gate = new object();
        static List<Dictionary<string, object>> heard;
        static Timer timer;
        static string HeardPath { get { return Path.Combine(Program.AppDataDir, "bulletins-heard.json"); } }
        static string S(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static long L(Dictionary<string, object> o, string k) { long v; long.TryParse(S(o, k), out v); return v; }
        public static void Init() { timer = new Timer(_ => Tick(), null, 20000, 30000); }
        static List<Dictionary<string, object>> Heard0()
        {
            if (heard != null) return heard;
            try { heard = File.Exists(HeardPath) ? Program.Json.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(HeardPath)) : null; } catch { }
            return heard = heard ?? new List<Dictionary<string, object>>();
        }
        public static void Heard(string src, string to, string text, string via)
        {
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\{[A-Za-z0-9]{1,5}\}?$", "").Trim();
            if (text.Length == 0) return;
            long now = Jobs.Now();
            lock (gate)
            {
                var l = Heard0(); l.RemoveAll(x => now - L(x, "last") > 48 * 3600000L);
                var x0 = l.FirstOrDefault(x => S(x, "from") == src && S(x, "to") == to);
                bool isNew = x0 == null || S(x0, "text") != text;
                if (x0 == null) { x0 = new Dictionary<string, object> { { "from", src }, { "to", to }, { "first", now } }; l.Add(x0); }
                if (S(x0, "text") != text) x0["first"] = now;
                x0["text"] = text; x0["last"] = now; x0["via"] = S(x0, "via") == "" || S(x0, "via") == via ? via : "both";
                try { File.WriteAllText(HeardPath, Program.Json.Serialize(l)); } catch { }
                if (isNew) Events.Publish(new Dictionary<string, object> { { "type", "bulletin" }, { "from", src }, { "to", to }, { "text", text }, { "via", via }, { "ts", now } });
            }
        }
        public static List<Dictionary<string, object>> HeardList() { lock (gate) { long now = Jobs.Now(); var l = Heard0(); l.RemoveAll(x => now - L(x, "last") > 48 * 3600000L); return l.OrderByDescending(x => L(x, "first")).ToList(); } }
        public static List<Dictionary<string, object>> Mine()
        {
            try { var j = Settings.Get("bulletins"); return string.IsNullOrEmpty(j) ? new List<Dictionary<string, object>>() : Program.Json.Deserialize<List<Dictionary<string, object>>>(j); }
            catch { return new List<Dictionary<string, object>>(); }
        }
        static void SaveMine(List<Dictionary<string, object>> l) { Settings.Set("bulletins", Program.Json.Serialize(l)); }
        // Line: 0-9 for a bulletin, A-Z for an announcement; group: up to 5 letters (BLN1KARS).
        public static void Add(string line, string group, string text, string via, int every, int hours)
        {
            line = (line ?? "1").Trim().ToUpperInvariant(); group = (group ?? "").Trim().ToUpperInvariant();
            if (!System.Text.RegularExpressions.Regex.IsMatch(line, "^[0-9A-Z]$")) throw new Exception("Pick a bulletin line, 0 to 9, or a letter for an announcement.");
            if (!System.Text.RegularExpressions.Regex.IsMatch(group, "^[A-Z0-9]{0,5}$")) throw new Exception("A group name is up to 5 letters and numbers.");
            text = (text ?? "").Replace("|", " ").Replace("~", " ").Trim();
            if (text.Length == 0) throw new Exception("Type the bulletin.");
            if (text.Length > 67) throw new Exception("A bulletin is at most 67 characters; this one is " + text.Length + ".");
            if (Station.Call() == null) throw new Exception("Set your callsign (MYCALL) in Configuration first.");
            string to = "BLN" + line + group;
            lock (gate)
            {
                var l = Mine(); l.RemoveAll(x => S(x, "to") == to);
                l.Add(new Dictionary<string, object> { { "to", to }, { "text", text }, { "via", via == "is" || via == "both" ? via : "rf" }, { "every", Math.Max(5, Math.Min(240, every)) },
                    { "until", Jobs.Now() + Math.Max(1, Math.Min(72, hours)) * 3600000L }, { "last", 0L }, { "sent", 0 } });
                SaveMine(l);
            }
            ThreadPool.QueueUserWorkItem(_ => Tick());
        }
        public static void Remove(string to) { lock (gate) { var l = Mine(); l.RemoveAll(x => S(x, "to") == to); SaveMine(l); } }
        static void Tick()
        {
            try
            {
                if (Demo.Playing) return;
                List<Dictionary<string, object>> l; lock (gate) l = Mine();
                long now = Jobs.Now(); bool ch = false; string me = Station.Call(); if (me == null) return;
                foreach (var b in l.ToList())
                {
                    if (now > L(b, "until")) { l.Remove(b); ch = true; continue; }
                    // first few sends closer together, then on the schedule
                    int n = (int)L(b, "sent"); long gap = n == 0 ? 0 : n < 3 ? 5 * 60000L : L(b, "every") * 60000L;
                    if (now - L(b, "last") < gap) continue;
                    string info = ":" + S(b, "to").PadRight(9) + ":" + S(b, "text"), via = S(b, "via"); bool ok = false;
                    if (via != "is" && ObjectBeacons.SendPacket(me, MsgHost.Path, info)) ok = true;
                    if (via != "rf" && AprsIs.Send(me, info, "bulletin " + S(b, "to")) == null) ok = true;
                    if (ok) { b["last"] = now; b["sent"] = n + 1; ch = true; Events.Publish(new Dictionary<string, object> { { "type", "bulletinSent" }, { "to", S(b, "to") }, { "ts", now } }); }
                }
                if (ch) lock (gate) SaveMine(l);
            }
            catch (Exception ex) { Log.Write("Bulletins: " + ex.Message); }
        }
    }

    // ---------------------------------------------------------------- Tempest weather station
    // The Tempest hub broadcasts its readings on the local network (UDP port 50222): a full observation every
    // minute, wind every 3 seconds, and lightning strikes as they happen. CommsUnit listens (no internet needed),
    // keeps 48 hours of history, and can send standard APRS weather reports by radio and/or APRS-IS.
    static class Tempest
    {
        static readonly object gate = new object();
        static UdpClient udp; static Thread th; static volatile int gen; static Timer timer;
        public static string State = "off", Detail = "";
        static double[] obs; static long obsAt;            // latest obs_st values and when (ms)
        static double rwSpeed = double.NaN, rwDir = double.NaN; static long rwAt;
        static readonly List<double[]> hist = new List<double[]>();   // [ms, temp C, rh, wind avg, gust, dir, station mb, rain mm (that minute), lux, uv, solar, strikes]
        static readonly List<double[]> strikes = new List<double[]>(); // [ms, km, energy]
        static string serial = "", hub = ""; static double battery = double.NaN;
        static long lastSent; public static long LastSent { get { return lastSent; } }
        public static string LastPacket = "";
        static string HistPath { get { return Path.Combine(Program.AppDataDir, "weather-history.json"); } }

        public static bool On { get { return Settings.Get("wxOn") == "true"; } }
        public static int Port { get { int p; return int.TryParse(Settings.Get("wxPort"), out p) && p > 0 ? p : 50222; } }
        static string Cfg(string k, string d) { var v = Settings.Get(k); return string.IsNullOrEmpty(v) ? d : v; }
        // The weather station goes out as its own station: its own callsign (your call with SSID 13 unless you set one)
        // and, if you set one, its own location (where the Tempest is mounted).
        public static string WxCall()
        {
            var c = Settings.Get("wxCall"); if (!string.IsNullOrEmpty(c)) return c.Trim().ToUpperInvariant();
            var me = Station.Call(); if (string.IsNullOrEmpty(me)) return "";
            int d = me.IndexOf('-'); return (d > 0 ? me.Substring(0, d) : me).ToUpperInvariant() + "-13";
        }
        public static Dictionary<string, object> WxPos()
        {
            double la, lo;
            if (double.TryParse(Settings.Get("wxLat") ?? "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out la)
             && double.TryParse(Settings.Get("wxLon") ?? "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lo)
             && Math.Abs(la) <= 90 && Math.Abs(lo) <= 180 && !(la == 0 && lo == 0))
                return new Dictionary<string, object> { { "lat", la }, { "lon", lo } };
            return Station.Pos();
        }
        static double Num(string k, double d) { double v; return double.TryParse(Settings.Get(k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : d; }

        public static void Init()
        {
            try { if (File.Exists(HistPath)) foreach (System.Collections.ArrayList a in Program.Json.Deserialize<System.Collections.ArrayList>(File.ReadAllText(HistPath))) hist.Add(a.Cast<object>().Select(x => Convert.ToDouble(x)).ToArray()); } catch { }
            timer = new Timer(_ => Tick(), null, 30000, 30000);
            Apply();
        }
        public static void Apply()
        {
            int g = ++gen;
            try { if (udp != null) udp.Close(); } catch { } udp = null;
            if (!On) { Set("off", ""); return; }
            th = new Thread(() => Listen(g)) { IsBackground = true, Name = "tempest" }; th.Start();
        }
        static void Set(string st, string d) { State = st; Detail = d; Events.Publish(new Dictionary<string, object> { { "type", "wxStatus" }, { "state", st }, { "detail", d } }); }
        static void Listen(int g)
        {
            while (g == gen)
            {
                try
                {
                    var u = new UdpClient(); u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); u.EnableBroadcast = true;
                    u.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
                    lock (gate) { if (g != gen) { u.Close(); return; } udp = u; }
                    Set("listening", "Listening on UDP port " + Port + " for the Tempest hub");
                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    while (g == gen)
                    {
                        var data = u.Receive(ref ep);
                        try { Handle(Encoding.UTF8.GetString(data), ep.Address.ToString()); } catch (Exception ex) { Log.Write("Tempest: " + ex.Message); }
                    }
                }
                catch (Exception ex) { if (g != gen) return; Set("error", "Can't listen on UDP port " + Port + ": " + ex.Message); Thread.Sleep(10000); }
            }
        }
        static List<object> Seq(object o) { var a = o as System.Collections.IEnumerable; return a == null || o is string ? null : a.Cast<object>().ToList(); }
        static double[] Nums(object o) { var a = Seq(o); if (a == null) return null; return a.Select(x => x == null ? double.NaN : Convert.ToDouble(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); }
        public static void Handle(string json, string from)
        {
            var d = Program.Json.DeserializeObject(json) as Dictionary<string, object>; if (d == null) return;
            string type = d.ContainsKey("type") ? Convert.ToString(d["type"]) : "";
            long now = Jobs.Now();
            lock (gate)
            {
                if (d.ContainsKey("hub_sn")) hub = Convert.ToString(d["hub_sn"]);
                if (type == "obs_st" && d.ContainsKey("obs"))
                {
                    var rows = Seq(d["obs"]); if (rows == null || rows.Count == 0) return;
                    var o = Nums(rows[rows.Count - 1]); if (o == null || o.Length < 18) return;
                    serial = d.ContainsKey("serial_number") ? Convert.ToString(d["serial_number"]) : serial;
                    obs = o; obsAt = now; battery = o[16];
                    hist.Add(new[] { (double)now, o[7], o[8], o[2], o[3], o[4], o[6], double.IsNaN(o[12]) ? 0 : o[12], o[9], o[10], o[11], o[15] });
                    while (hist.Count > 0 && now - hist[0][0] > 48 * 3600000.0) hist.RemoveAt(0);
                    if (hist.Count % 10 == 0) try { File.WriteAllText(HistPath, Program.Json.Serialize(hist)); } catch { }
                    if (State != "receiving") Set("receiving", "Receiving from Tempest " + serial + " (" + from + ")");
                    Events.Publish(new Dictionary<string, object> { { "type", "wx" }, { "ts", now } });
                }
                else if (type == "rapid_wind" && d.ContainsKey("ob")) { var o = Nums(d["ob"]); if (o != null && o.Length >= 3) { rwSpeed = o[1]; rwDir = o[2]; rwAt = now; } }
                else if (type == "evt_strike" && d.ContainsKey("evt"))
                {
                    var o = Nums(d["evt"]); if (o == null || o.Length < 2) return;
                    strikes.Add(new[] { (double)now, o[1], o.Length > 2 ? o[2] : 0 });
                    while (strikes.Count > 0 && now - strikes[0][0] > 3 * 3600000.0) strikes.RemoveAt(0);
                    Events.Publish(new Dictionary<string, object> { { "type", "wxStrike" }, { "km", o[1] }, { "ts", now } });
                }
            }
        }
        // Lightning the Tempest heard in the last 30 minutes: the closest strike (it gives distance only, not direction).
        public static double[] NearStrike() { lock (gate) { long now = Jobs.Now(); var r = strikes.Where(x => now - x[0] < 30 * 60000.0).OrderBy(x => x[1]).FirstOrDefault(); return r; } }

        static double RainSince(long t0) { lock (gate) return hist.Where(x => x[0] >= t0).Sum(x => x[7]); }
        static double SeaLevel(double stationMb, double tempC)
        {
            double h = Num("wxElevFt", 0) * 0.3048; if (h <= 0 || double.IsNaN(stationMb)) return stationMb;
            return stationMb * Math.Pow(1 - 0.0065 * h / (tempC + 0.0065 * h + 273.15), -5.257);
        }
        public static Dictionary<string, object> Now()
        {
            var r = new Dictionary<string, object> { { "on", On }, { "state", State }, { "detail", Detail }, { "port", Port } };
            foreach (var k in new[] { "wxVia", "wxEvery", "wxCall", "wxPath", "wxComment", "wxElevFt", "wxPort", "wxLat", "wxLon" }) r[k] = Settings.Get(k) ?? "";
            r["call"] = WxCall(); r["pos"] = WxPos();
            lock (gate)
            {
                long now = Jobs.Now();
                if (obs != null)
                {
                    double slp = SeaLevel(obs[6], obs[7]);
                    double? p3 = null; var old = hist.LastOrDefault(x => now - x[0] >= 3 * 3600000.0); if (old != null) p3 = SeaLevel(old[6], old[1]);
                    var midnight = DateTime.Today; long mid = Jobs.Epoch(midnight.ToUniversalTime());
                    r["obs"] = new Dictionary<string, object> {
                        { "at", obsAt }, { "tempC", obs[7] }, { "rh", obs[8] }, { "lull", obs[1] }, { "wind", obs[2] }, { "gust", obs[3] }, { "dir", obs[4] },
                        { "stationMb", obs[6] }, { "slpMb", Math.Round(slp, 1) }, { "trend3h", p3.HasValue ? (object)Math.Round(slp - p3.Value, 1) : null },
                        { "lux", obs[9] }, { "uv", obs[10] }, { "solar", obs[11] }, { "rainMin", obs[12] }, { "precip", obs[13] },
                        { "rain1h", Math.Round(RainSince(now - 3600000L), 2) }, { "rain24h", Math.Round(RainSince(now - 86400000L), 2) }, { "rainToday", Math.Round(RainSince(mid), 2) },
                        { "battery", battery }, { "serial", serial }, { "hub", hub } };
                }
                if (!double.IsNaN(rwSpeed) && now - rwAt < 60000) r["rapid"] = new Dictionary<string, object> { { "speed", rwSpeed }, { "dir", rwDir }, { "at", rwAt } };
                r["strikes"] = strikes.Select(x => new object[] { (long)x[0], x[1] }).ToList();
                // history every 5 minutes for the graphs
                var h5 = new List<object>(); long bucket = -1;
                foreach (var x in hist) { long b = (long)(x[0] / 300000); if (b == bucket) continue; bucket = b; h5.Add(new object[] { (long)x[0], x[1], x[2], x[3], x[4], x[5], Math.Round(SeaLevel(x[6], x[1]), 1), x[7], x[10] }); }
                r["hist"] = h5;
            }
            r["lastSent"] = lastSent; r["lastPacket"] = LastPacket;
            try { var pk = Packet(); if (pk != null) r["preview"] = (WxCall().Length > 0 ? WxCall() : "N0CALL") + ">APDW18:" + pk; } catch { }
            return r;
        }

        // APRS weather report: position, then wind dir/speed (mph), gust, temp (F), rain (hundredths of an inch: last hour,
        // last 24 hours, since midnight), humidity, pressure (tenths of mb), luminosity (W/m2).
        public static string Packet()
        {
            double[] o; long at; lock (gate) { o = obs; at = obsAt; }
            if (o == null || Jobs.Now() - at > 10 * 60000) return null;
            var pos = WxPos(); if (pos == null) return null;
            double mph = 2.23694; long now = Jobs.Now(), mid = Jobs.Epoch(DateTime.Today.ToUniversalTime());
            double inch = 1 / 25.4 * 100;
            string wd = (double.IsNaN(o[4]) ? "..." : ((int)Math.Round(o[4]) % 360).ToString("000")) + "/" + (double.IsNaN(o[2]) ? "..." : ((int)Math.Round(o[2] * mph)).ToString("000"));
            string t = double.IsNaN(o[7]) ? "t..." : "t" + Tf(o[7] * 9 / 5 + 32);
            int rh = double.IsNaN(o[8]) ? -1 : (int)Math.Round(o[8]); string hs = rh < 0 ? "" : "h" + (rh >= 100 ? "00" : rh.ToString("00"));
            double slp = SeaLevel(o[6], o[7]); string bs = double.IsNaN(slp) ? "" : "b" + ((int)Math.Round(slp * 10)).ToString("00000");
            double sol = o[11]; string ls = double.IsNaN(sol) ? "" : sol < 1000 ? "L" + ((int)Math.Round(sol)).ToString("000") : "l" + ((int)Math.Round(sol - 1000)).ToString("000");
            string rain = "r" + Math.Min(999, (int)Math.Round(RainSince(now - 3600000L) * inch)).ToString("000") + "p" + Math.Min(999, (int)Math.Round(RainSince(now - 86400000L) * inch)).ToString("000") + "P" + Math.Min(999, (int)Math.Round(RainSince(mid) * inch)).ToString("000");
            var p2 = new Dictionary<string, object>(pos); p2["sym"] = "/_";
            return "@" + DateTime.UtcNow.ToString("ddHHmm") + "z" + ObjectBeacons.Position(p2).Substring(0, 18) + "_" + wd + "g" + (double.IsNaN(o[3]) ? "..." : ((int)Math.Round(o[3] * mph)).ToString("000")) + t + rain + hs + bs + ls + Cfg("wxComment", "Tempest");
        }
        static string Tf(double f) { int v = (int)Math.Round(f); return v < 0 ? "-" + Math.Abs(v).ToString("00") : v.ToString("000"); }
        public static string SendNow()
        {
            string info = Packet(); if (info == null) return WxPos() == null ? "set your station's location first (Configuration > Station)" : "no reading from the Tempest in the last 10 minutes";
            string call = WxCall(); if (call.Length == 0) return "set your callsign first";
            string via = Cfg("wxVia", "off"); bool ok = false; string err = null;
            if (via == "rf" || via == "both") { if (ObjectBeacons.SendPacket(call, Cfg("wxPath", "WIDE2-1"), info)) ok = true; else err = "the TNC isn't running"; }
            if (via == "is" || via == "both") { var e = AprsIs.Send(call, info, "weather report"); if (e == null) ok = true; else err = e; }
            if (ok) { lastSent = Jobs.Now(); LastPacket = call + ">APDW18:" + info; Events.Publish(new Dictionary<string, object> { { "type", "wx" }, { "ts", lastSent } }); return null; }
            return err ?? "sending is off";
        }
        static void Tick()
        {
            try
            {
                if (!On || Demo.Playing) return;
                string via = Cfg("wxVia", "off"); if (via == "off") return;
                double every = Math.Max(5, Num("wxEvery", 10));
                if (Jobs.Now() - lastSent < every * 60000 - 15000) return;
                var e = SendNow(); if (e != null && Jobs.Now() - lastSent > every * 60000 * 3) Log.Write("Weather report not sent: " + e);
            }
            catch (Exception ex) { Log.Write("Tempest: " + ex.Message); }
        }
    }

    static class Backup
    {
        public static string Dir { get { return Path.Combine(Program.AppDataDir, "backups"); } }
        static Timer timer;
        public static void Init() { timer = new Timer(_ => { try { Daily(); } catch (Exception ex) { Log.Write("Backup: " + ex.Message); } }, null, 60000, 3600000); }
        public static Dictionary<string, object> Make()
        {
            var d = new Dictionary<string, object> { { "kind", "CommsUnit backup" }, { "version", Assembly.GetExecutingAssembly().GetName().Version.ToString(3) }, { "made", DateTime.Now.ToString("yyyy-MM-dd HH:mm") } };
            try { d["settings"] = Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Settings.FilePath)); } catch { d["settings"] = new Dictionary<string, object>(); }
            try { var cp = Jobs.TncConfPath(); if (File.Exists(cp)) { d["direwolfConf"] = ConfMeta.Inject(cp, File.ReadAllText(cp)); /* with CommsUnit's lines, so older versions can restore it too */ d["confName"] = Path.GetFileName(cp); } } catch { }
            return d;
        }
        static void Save(string name, Dictionary<string, object> d)
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(Path.Combine(Dir, name), Program.Json.Serialize(d));
            var old = Directory.GetFiles(Dir, "auto-*.json").OrderByDescending(f => f).Skip(14).ToList();
            foreach (var f in old) try { File.Delete(f); } catch { }
        }
        static void Daily()
        {
            string name = "auto-" + DateTime.Now.ToString("yyyy-MM-dd") + ".json";
            if (!File.Exists(Path.Combine(Dir, name))) Save(name, Make());
        }
        public static List<object> List()
        {
            var r = new List<object>();
            try { Directory.CreateDirectory(Dir); } catch { }
            try { if (Directory.Exists(Dir)) foreach (var f in Directory.GetFiles(Dir, "*.json").OrderByDescending(x => File.GetLastWriteTime(x)))
                r.Add(new Dictionary<string, object> { { "name", Path.GetFileName(f) }, { "when", File.GetLastWriteTime(f).ToString("yyyy-MM-dd HH:mm") }, { "kind", Path.GetFileName(f).StartsWith("before-restore") ? "Before a restore" : "Daily" } }); } catch { }
            return r;
        }
        public static Dictionary<string, object> Read(string name)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name ?? "", @"^[\w.-]+\.json$")) throw new Exception("No such backup.");
            return Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(Dir, name)));
        }
        // Put a backup back: the settings, and direwolf.conf. The current state is saved first.
        public static void Restore(Dictionary<string, object> d)
        {
            object st; if (d == null || !d.TryGetValue("settings", out st) || !(st is Dictionary<string, object>)) throw new Exception("That isn't a CommsUnit backup file.");
            Save("before-restore-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".json", Make());
            var set = (Dictionary<string, object>)st;
            Settings.ReplaceAll(set);
            object conf; if (d.TryGetValue("direwolfConf", out conf) && conf is string && ((string)conf).Length > 0)
            {
                var cp = Jobs.TncConfPath();
                try { File.WriteAllText(cp, (string)conf); } catch (Exception ex) { throw new Exception("Settings restored, but direwolf.conf couldn't be written: " + ex.Message); }
                ConfMeta.Migrate(cp);   // a backup from any version: CommsUnit's lines move into its settings again
            }
            Log.Write("Restored settings from a backup made " + (d.ContainsKey("made") ? d["made"] : "?"));
        }
    }

    static class Settings
    {
        // Kept in memory and written whole to a temporary file that then replaces settings.json, with the previous file
        // kept as settings.json.bak. A crash or power cut mid-write can't leave a cut-off file, and if settings.json ever
        // can't be read, the backup is used, so settings are never silently lost.
        public static string FilePath { get { return Path.Combine(Program.AppDataDir, "settings.json"); } }
        static readonly object gate = new object();
        static Dictionary<string, object> cache;
        static Dictionary<string, object> Read(string path)
        {
            try { if (!File.Exists(path)) return null; var t = File.ReadAllText(path); if (string.IsNullOrWhiteSpace(t)) return null; return Program.Json.Deserialize<Dictionary<string, object>>(t); }
            catch { return null; }
        }
        static Dictionary<string, object> Load()
        {
            if (cache != null) return cache;
            var d = Read(FilePath);
            if (d == null && File.Exists(FilePath) && new FileInfo(FilePath).Length > 0)
            {
                d = Read(FilePath + ".bak");
                try { File.Copy(FilePath, FilePath + ".damaged", true); } catch { }
                Log.Write(d != null ? "Settings: settings.json couldn't be read; using the backup copy (the damaged file is kept as settings.json.damaged)" : "Settings: settings.json couldn't be read, and there's no usable backup");
            }
            cache = d ?? new Dictionary<string, object>();
            return cache;
        }
        static void Write()
        {
            var tmp = FilePath + ".tmp"; File.WriteAllText(tmp, Program.Json.Serialize(cache));
            if (File.Exists(FilePath)) { try { File.Replace(tmp, FilePath, FilePath + ".bak"); return; } catch { try { File.Copy(FilePath, FilePath + ".bak", true); } catch { } File.Delete(FilePath); } }
            File.Move(tmp, FilePath);
        }
        public static void ReplaceAll(Dictionary<string, object> d) { lock (gate) { cache = new Dictionary<string, object>(d); try { Write(); } catch (Exception ex) { Log.Write("Settings: couldn't save: " + ex.Message); } } }
        public static string Get(string key)
        {
            lock (gate) { object v; return Load().TryGetValue(key, out v) && v != null ? v.ToString() : null; }
        }
        public static void Set(string key, string value)
        {
            lock (gate)
            {
                var d = Load(); object old; if (d.TryGetValue(key, out old) && (old == null ? value == null : old.ToString() == value)) return;   // unchanged: no write
                d[key] = value;
                try { Write(); } catch (Exception ex) { Log.Write("Settings: couldn't save: " + ex.Message); }
            }
        }
    }

    // ---------------------------------------------------------------- events (SSE fan-out with replay buffer)
    static class Events
    {
        static readonly object gate = new object();
        static readonly List<KeyValuePair<long, string>> buffer = new List<KeyValuePair<long, string>>();
        static long seq = 0;
        const int MaxBuffer = 6000;

        // APRS-IS traffic goes in its own, smaller buffer so it can't push Dire Wolf's output out of the replay.
        static readonly List<KeyValuePair<long, string>> feed = new List<KeyValuePair<long, string>>();
        const int MaxFeed = 3000;

        public static void Publish(Dictionary<string, object> ev) { Publish(ev, false); }
        // After presentation mode: drop the replayed traffic and the presentation's own on/off events from the history a page
        // catches up from, or a reloaded page sees "playing, then stopped" again and reloads itself over and over.
        public static void PurgeReplay() { lock (gate) { Func<string, bool> gone = v => v.Contains("\"replay\":true") || v.Contains("\"type\":\"demo\"") || v.Contains("\"type\":\"demoLoop\""); buffer.RemoveAll(x => gone(x.Value)); feed.RemoveAll(x => gone(x.Value)); } }
        public static void Publish(Dictionary<string, object> ev, bool isFeed)
        {
            if (!ev.ContainsKey("replay"))
            {
                if (Demo.Recording) Demo.Capture(ev);
                // While replaying, live traffic stays off the screen so the recording isn't mixed with it.
                object t; if (Demo.Playing && ev.TryGetValue("type", out t) && (t as string == "adsb" || t as string == "ais" || t as string == "aton" || t as string == "is")) return;
            }
            lock (gate)
            {
                seq++;
                ev["seq"] = seq;
                var list = isFeed ? feed : buffer;
                list.Add(new KeyValuePair<long, string>(seq, Program.Json.Serialize(ev)));
                int max = isFeed ? MaxFeed : MaxBuffer;
                if (list.Count > max) list.RemoveRange(0, list.Count - max);
                Monitor.PulseAll(gate);
            }
        }

        // Blocks until events newer than 'since' exist (or timeout). Returns them.
        public static List<KeyValuePair<long, string>> Wait(long since, int timeoutMs)
        {
            lock (gate)
            {
                if (!buffer.Any(e => e.Key > since) && !feed.Any(e => e.Key > since)) Monitor.Wait(gate, timeoutMs);
                return buffer.Where(e => e.Key > since).Concat(feed.Where(e => e.Key > since)).OrderBy(e => e.Key).ToList();
            }
        }
        public static long Current { get { lock (gate) return seq; } }
    }


    // ---------------------------------------------------------------- Internet status
    // Watches the connections CommsUnit already makes (APRS-IS, map tiles, weather, downloads) and, only when
    // everything has been quiet for 2 minutes, tries one connection a minute to the map server to see if we're online.
    // ---------------------------------------------------------------- Aircraft types looked up online (hexdb.io), saved for offline use
    // Each aircraft is looked up once by its transponder code; answers (and "not known") are kept in aircraft-types.tsv.
    static class AcTypes
    {
        static readonly object gate = new object();
        static readonly Dictionary<string, string[]> known = new Dictionary<string, string[]>();   // hex -> { code, desc, ticks }
        static readonly Queue<string> queue = new Queue<string>(); static readonly HashSet<string> queued = new HashSet<string>();
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "aircraft-types.tsv"); } }
        static string Base { get { var v = Settings.Get("hexdbBase"); return string.IsNullOrEmpty(v) ? "https://hexdb.io/api/v2/aircraft/" : v; } }
        public static bool Enabled { get { return Settings.Get("acTypeLookup") != "false"; } }
        static bool dirty; static Timer saver; public static int Lookups;
        public static void Init()
        {
            try { if (File.Exists(FilePath)) foreach (var l in File.ReadAllLines(FilePath)) { var f = l.Split('\t'); if (f.Length >= 4) known[f[0]] = new[] { f[1], f[2], f[3] }; } } catch { }
            saver = new Timer(_ => Save(), null, 60000, 60000);
            new Thread(Worker) { IsBackground = true, Name = "actypes" }.Start();
        }
        public static int Count { get { lock (gate) return known.Count(k => k.Value[0].Length > 0); } }
        // The saved type, or null if not known (yet).
        public static string[] Get(string hex)
        {
            string[] v; lock (gate) if (known.TryGetValue(hex, out v) && v[0].Length > 0) return new[] { v[0], v[1] };
            return null;
        }
        public static void Want(string hex)
        {
            if (!Enabled) return;
            lock (gate)
            {
                string[] v; long t;
                if (known.TryGetValue(hex, out v) && (v[0].Length > 0 || (long.TryParse(v[2], out t) && (DateTime.UtcNow - new DateTime(t)).TotalDays < 7))) return;   // unknown answers are retried after a week
                if (queued.Contains(hex) || queue.Count > 500) return;
                queued.Add(hex); queue.Enqueue(hex); Monitor.Pulse(gate);
            }
        }
        static void Worker()
        {
            while (true)
            {
                string hex;
                lock (gate) { while (queue.Count == 0) Monitor.Wait(gate); hex = queue.Peek(); }
                if (Net.OfflineMode || Demo.Playing || !Enabled) { Thread.Sleep(5000); continue; }
                try
                {
                    string code = "", desc = "";
                    var url = Base + hex;
                    string text;
                    if (url.StartsWith("file:")) { var f = new Uri(url).LocalPath; text = File.Exists(f) ? File.ReadAllText(f) : null; }
                    else
                    {
                        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                        var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = Tiles.UserAgent; rq.Timeout = 15000; rq.Accept = "application/json"; if (rq.RequestUri.IsLoopback) rq.Proxy = null;
                        try { using (var rs = (HttpWebResponse)rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream())) text = rd.ReadToEnd(); }
                        catch (WebException wex) { var r = wex.Response as HttpWebResponse; if (r != null && (int)r.StatusCode == 404) text = null; else throw; }
                    }
                    if (text != null)
                    {
                        var d = Program.Json.DeserializeObject(text) as Dictionary<string, object>;
                        object v; if (d != null && d.TryGetValue("icao_type_code", out v) && v != null) code = v.ToString().Trim().ToUpperInvariant();
                        if (d != null) { object m, ty; d.TryGetValue("manufacturer", out m); d.TryGetValue("type", out ty); desc = ((m ?? "") + " " + (ty ?? "")).Trim(); }
                        if (!System.Text.RegularExpressions.Regex.IsMatch(code, @"^[A-Z0-9]{2,4}$")) code = "";
                    }
                    lock (gate) { known[hex] = new[] { code, desc.Replace('\t', ' '), DateTime.UtcNow.Ticks.ToString() }; queue.Dequeue(); queued.Remove(hex); dirty = true; }
                    Lookups++; Net.Ok("actypes"); if (code.Length > 0) Adsb.Touch(hex);   // redraw it with its shape now
                }
                catch (Exception ex) { Net.Fail("actypes", ex.Message); Thread.Sleep(60000); continue; }   // try again in a minute
                Thread.Sleep(1500);   // gently: one lookup every 1.5 seconds at most
            }
        }
        public static void Save()
        {
            List<string> lines; lock (gate) { if (!dirty) return; dirty = false; lines = known.Select(k => k.Key + "\t" + string.Join("\t", k.Value)).ToList(); }
            try { File.WriteAllLines(FilePath + ".tmp", lines); if (File.Exists(FilePath)) File.Delete(FilePath); File.Move(FilePath + ".tmp", FilePath); } catch { }
        }
    }

    // ---------------------------------------------------------------- Presentation mode: record traffic, then replay it with nothing transmitted
    // A recording is a folder under recordings/: events.jsonl (offset ms + the event as sent to the window), meta.json,
    // and optionally radar/<n>/z/x/y.png snapshots taken every 5 minutes around your station.
    static class Demo
    {
        static readonly object gate = new object();
        static string Root { get { return Path.Combine(Program.AppDataDir, "recordings"); } }
        static readonly HashSet<string> Traffic = new HashSet<string> { "adsb", "ais", "aton", "is", "line" };
        // ---- recording
        public static bool Recording; static StreamWriter rw; static DateTime recStart; static string recDir; static int recMinutes; static bool recRadar;
        static long recEvents; static Timer recTimer; static List<long> snaps = new List<long>();
        public static void StartRecording(int minutes, bool radar)
        {
            lock (gate)
            {
                if (Recording) throw new Exception("Already recording.");
                if (Playing) throw new Exception("Stop the replay first.");
                recStart = DateTime.UtcNow; recMinutes = Math.Max(1, Math.Min(240, minutes)); recRadar = radar; recEvents = 0; snaps = new List<long>();
                recDir = Path.Combine(Root, DateTime.Now.ToString("yyyy-MM-dd_HHmm"));
                if (Directory.Exists(recDir)) recDir += "-" + DateTime.Now.ToString("ss");
                Directory.CreateDirectory(recDir);
                rw = new StreamWriter(Path.Combine(recDir, "events.jsonl"), false, new UTF8Encoding(false));
                Recording = true;
                recTimer = new Timer(_ => RecTick(), null, 0, 30000);
            }
            Log.Write("Presentation mode: recording for up to " + recMinutes + " minutes" + (radar ? ", with weather radar" : ""));
            Changed();
        }
        static int lastSnapMin = -1;
        static void RecTick()
        {
            if (!Recording) return;
            var el = DateTime.UtcNow - recStart;
            if (el.TotalMinutes >= recMinutes) { StopRecording(); return; }
            lock (gate) try { rw.Flush(); } catch { }
            int m5 = (int)(el.TotalMinutes / 5);
            if (recRadar && m5 != lastSnapMin) { lastSnapMin = m5; long off = (long)el.TotalMilliseconds; ThreadPool.QueueUserWorkItem(_ => Snap(off)); }
            Changed();
        }
        // Radar around your station at zooms 6 to 9, about 50 tiles a snapshot.
        static void Snap(long off)
        {
            var pos = Station.Pos(); if (pos == null) return;
            double lat = Convert.ToDouble(pos["lat"]), lon = Convert.ToDouble(pos["lon"]);
            int idx; lock (gate) { idx = snaps.Count; snaps.Add(off); }
            int got = 0;
            for (int z = 6; z <= 9; z++)
            {
                int x0 = TileX(lon - 1.8, z), x1 = TileX(lon + 1.8, z), y0 = TileY(lat + 1.2, z), y1 = TileY(lat - 1.2, z);
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++)
                    try
                    {
                        var data = Weather.FetchTile("nexrad-n0q-900913", z, x, y);
                        if (data == null) continue;
                        var f = Path.Combine(recDir, "radar", idx.ToString(), z.ToString(), x.ToString(), y + ".png");
                        Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, data); got++;
                    }
                    catch { }
            }
            if (got == 0) Log.Write("Presentation mode: couldn't get the weather radar for this snapshot");
        }
        static int TileX(double lon, int z) { return (int)Math.Floor((lon + 180) / 360 * (1 << z)); }
        static int TileY(double lat, int z) { double r = lat * Math.PI / 180; return (int)Math.Floor((1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * (1 << z)); }
        public static void Capture(Dictionary<string, object> ev)
        {
            object t; if (!ev.TryGetValue("type", out t) || !Traffic.Contains(Convert.ToString(t))) return;
            if (Convert.ToString(t) == "line" && Convert.ToString(ev.ContainsKey("tool") ? ev["tool"] : "") != "direwolf") return;
            var copy = new Dictionary<string, object>(ev); copy.Remove("seq"); copy.Remove("job");
            string line = "{\"t\":" + (long)(DateTime.UtcNow - recStart).TotalMilliseconds + ",\"e\":" + Program.Json.Serialize(copy) + "}";
            lock (gate) { if (!Recording) return; try { rw.WriteLine(line); recEvents++; } catch { } }
        }
        public static void StopRecording()
        {
            lock (gate)
            {
                if (!Recording) return;
                Recording = false; try { recTimer.Dispose(); } catch { }
                try { rw.Close(); } catch { }
                var meta = new Dictionary<string, object> { { "created", DateTime.Now.ToString("o") }, { "ms", (long)(DateTime.UtcNow - recStart).TotalMilliseconds }, { "events", recEvents }, { "radar", recRadar && snaps.Count > 0 }, { "snaps", snaps } };
                File.WriteAllText(Path.Combine(recDir, "meta.json"), Program.Json.Serialize(meta));
            }
            Log.Write("Presentation mode: recording saved (" + recEvents + " events)");
            Changed();
        }
        // ---- playing
        public static bool Playing; static string playName; static double speed = 1; static int playGen; static bool wasTnc; static List<long> playSnaps = new List<long>(); static string playDir;
        static long playLen; static DateTime playStart;   // playStart: when offset 0 of this loop "began", in real time scaled by speed
        static bool simOn; static string simTod = "real";
        public static void PlaySim(double spd, string tod, bool emergency)
        {
            var pos = Station.Pos(); if (pos == null) throw new Exception("Set your station's location first (Configuration), so the simulation has somewhere to happen.");
            if (Recording) throw new Exception("Stop recording first.");
            var evs = Sim.Build(Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]), emergency);
            Start("simulation", null, Sim.Length, new List<long>(), evs, spd, true, tod == "day" || tod == "night" ? tod : "real");
        }
        public static void Play(string name, double spd)
        {
            string dir = Folder(name);
            var meta = Meta(dir); if (meta == null) throw new Exception("That recording is missing or still being made.");
            long len = Convert.ToInt64(meta["ms"]); if (len < 1000) throw new Exception("That recording is too short to play.");
            var evs = new List<KeyValuePair<long, Dictionary<string, object>>>();
            foreach (var l in File.ReadLines(Path.Combine(dir, "events.jsonl")))
                try { var d = Program.Json.Deserialize<Dictionary<string, object>>(l); evs.Add(new KeyValuePair<long, Dictionary<string, object>>(Convert.ToInt64(d["t"]), (Dictionary<string, object>)d["e"])); } catch { }
            if (Recording) throw new Exception("Stop recording first.");
            Start(name, dir, len, Convert.ToBoolean(meta["radar"]) ? ((System.Collections.IEnumerable)meta["snaps"]).Cast<object>().Select(Convert.ToInt64).ToList() : new List<long>(), evs, spd, false, "real");
        }
        static void Start(string name, string dir, long len, List<long> snapsIn, List<KeyValuePair<long, Dictionary<string, object>>> evs, double spd, bool sim, string tod)
        {
            int g;
            lock (gate)
            {
                g = ++playGen;
                if (!Playing) wasTnc = Jobs.TncRunning;
                Playing = true; playName = name; playDir = dir; speed = spd == 2 || spd == 4 ? spd : 1; playLen = len; simOn = sim; simTod = tod;
                playSnaps = snapsIn;
            }
            Log.Write("Presentation mode: " + (sim ? "running the simulation" : "replaying " + name) + " at " + speed + "x; nothing will be transmitted");
            if (Jobs.TncRunning) Jobs.StopTnc();      // no beacons, digipeating, igate or anything else on the air
            AprsIs.Reconnect();                        // parks the APRS-IS connection while replaying
            Changed();
            new Thread(() => Loop(g, evs)) { IsBackground = true, Name = "replay" }.Start();
        }
        public static void SetSpeed(double spd)
        {
            lock (gate) { if (!Playing) return; double now = Offset(); speed = spd == 2 || spd == 4 ? spd : 1; playStart = DateTime.UtcNow.AddMilliseconds(-now / speed); }
            Changed();
        }
        static double Offset() { return (DateTime.UtcNow - playStart).TotalMilliseconds * speed; }
        static void Loop(int g, List<KeyValuePair<long, Dictionary<string, object>>> evs)
        {
            while (Playing && g == playGen)
            {
                lock (gate) playStart = DateTime.UtcNow;
                Events.Publish(new Dictionary<string, object> { { "type", "demoLoop" }, { "ts", Jobs.Now() } });
                foreach (var kv in evs)
                {
                    while (Playing && g == playGen && Offset() < kv.Key) Thread.Sleep(Math.Max(5, Math.Min(250, (int)((kv.Key - Offset()) / speed))));
                    if (!Playing || g != playGen) return;
                    var e = new Dictionary<string, object>(kv.Value);
                    e["ts"] = Jobs.Now(); e["replay"] = true;
                    if (Convert.ToString(e["type"]) == "line") e["type"] = "rline";
                    Events.Publish(e, Convert.ToString(e["type"]) != "rline");
                }
                while (Playing && g == playGen && Offset() < playLen) Thread.Sleep(200);
            }
        }
        public static void StopPlaying()
        {
            bool restart;
            lock (gate) { if (!Playing) return; Playing = false; playGen++; restart = wasTnc; playSnaps = new List<long>(); }
            Log.Write("Presentation mode: replay stopped");
            Events.PurgeReplay();   // so the page that reloads on exit doesn't draw the replayed traffic again
            AprsIs.Reconnect();
            if (restart) ThreadPool.QueueUserWorkItem(_ => Jobs.StartTnc());
            Changed();
        }
        // Radar while replaying a recording that has it: the snapshot for the playback time (minus the loop frame's minutes).
        public static byte[] RadarTile(string layer, string z, string x, string y)
        {
            List<long> sn; string dir; double off;
            lock (gate) { if (!Playing || playSnaps.Count == 0) return null; sn = playSnaps; dir = playDir; off = Offset(); }
            var m = System.Text.RegularExpressions.Regex.Match(layer, @"-m(\d+)m$"); if (m.Success) off -= int.Parse(m.Groups[1].Value) * 60000;
            int idx = 0; for (int i = 0; i < sn.Count; i++) if (sn[i] <= off) idx = i;
            var f = Path.Combine(dir, "radar", idx.ToString(), z, x, y + ".png");
            try { return File.Exists(f) ? File.ReadAllBytes(f) : new byte[0]; } catch { return new byte[0]; }
        }
        public static string RadarValid() { lock (gate) return Playing && playSnaps.Count > 0 ? DateTime.UtcNow.AddMinutes(-2).ToString("yyyy-MM-ddTHH:mm:00Z") : null; }
        // ---- list, delete, status
        static string Folder(string name)
        {
            if (string.IsNullOrEmpty(name) || !System.Text.RegularExpressions.Regex.IsMatch(name, @"^[0-9A-Za-z_\-]+$")) throw new Exception("No such recording.");
            return Path.Combine(Root, name);
        }
        static Dictionary<string, object> Meta(string dir)
        {
            try { var f = Path.Combine(dir, "meta.json"); return File.Exists(f) ? Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)) : null; } catch { return null; }
        }
        public static List<object> List()
        {
            var r = new List<object>();
            if (!Directory.Exists(Root)) return r;
            foreach (var d in new DirectoryInfo(Root).GetDirectories().OrderByDescending(x => x.Name))
            {
                var m = Meta(d.FullName); if (m == null) continue;
                long bytes = 0; try { bytes = d.GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch { }
                r.Add(new Dictionary<string, object> { { "name", d.Name }, { "created", m["created"] }, { "ms", m["ms"] }, { "events", m["events"] }, { "radar", m["radar"] }, { "bytes", bytes } });
            }
            return r;
        }
        public static void Delete(string name)
        {
            if (Playing && playName == name) throw new Exception("Stop the replay first.");
            if (Recording && recDir != null && Path.GetFileName(recDir) == name) throw new Exception("Stop recording first.");
            var d = Folder(name); if (Directory.Exists(d)) Directory.Delete(d, true);
            Changed();
        }
        public static Dictionary<string, object> Status()
        {
            lock (gate)
            {
                var d = new Dictionary<string, object> { { "recording", Recording }, { "playing", Playing } };
                if (Recording) { d["elapsed"] = (long)(DateTime.UtcNow - recStart).TotalMilliseconds; d["minutes"] = recMinutes; d["events"] = recEvents; d["radar"] = recRadar; d["snaps"] = snaps.Count; try { d["bytes"] = new DirectoryInfo(recDir).GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch { } }
                if (Playing) { d["sim"] = simOn; d["tod"] = simTod; d["simNote"] = simOn ? Sim.Note : ""; d["name"] = playName; d["speed"] = speed; d["offset"] = (long)Offset(); d["length"] = playLen; d["radar"] = playSnaps.Count > 0; }
                return d;
            }
        }
        static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "demo" }, { "state", Status() }, { "ts", Jobs.Now() } }); }
    }

    // ---------------------------------------------------------------- Presentation mode simulation: five two-minute scenes around
    // your station that show the map's features one at a time, with captions. Ships and buoys are placed on water and vehicles
    // and buildings on land, read from the map tiles (saved, or fetched when online). Played like a recording: nothing is sent.
    static class Sim
    {
        const int LoopMs = 600000;
        static double lat0, lon0, cosl;
        public static string Note = "";
        static double[] At(double xKm, double yKm) { return new[] { lat0 + yKm / 111.32, lon0 + xKm / (111.32 * cosl) }; }
        static double[] Lerp(double[] a, double[] b, double f) { return new[] { a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f }; }
        static double Km(double[] a, double[] b) { double dy = (b[0] - a[0]) * 111.32, dx = (b[1] - a[1]) * 111.32 * cosl; return Math.Sqrt(dx * dx + dy * dy); }
        static double Brg(double[] a, double[] b) { double dy = (b[0] - a[0]), dx = (b[1] - a[1]) * cosl; return (Math.Atan2(dx, dy) * 180 / Math.PI + 360) % 360; }
        static double[] Run(double[] p, double hdg, double kt, double t) { double km = kt * 1.852 * t / 3600, r = hdg * Math.PI / 180; return new[] { p[0] + km * Math.Cos(r) / 111.32, p[1] + km * Math.Sin(r) / (111.32 * cosl) }; }
        // ---- land and water from the map tiles (zoom 12, about 38 m a pixel)
        static readonly Dictionary<string, System.Drawing.Bitmap> tiles = new Dictionary<string, System.Drawing.Bitmap>();
        static int known, unknown;
        static bool? Water(double[] p)
        {
            const int z = 12; double n = 1 << z;
            double px = (p[1] + 180) / 360 * n * 256, r = p[0] * Math.PI / 180, py = (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * n * 256;
            int tx = (int)(px / 256), ty = (int)(py / 256); string k = tx + "/" + ty;
            System.Drawing.Bitmap bmp;
            if (!tiles.TryGetValue(k, out bmp))
            {
                bmp = null;
                try { var data = Tiles.Get(z, tx, ty); if (data != null && data.Length > 0) bmp = new System.Drawing.Bitmap(new MemoryStream(data)); } catch { bmp = null; }
                tiles[k] = bmp;
            }
            if (bmp == null) { unknown++; return null; }
            known++;
            var c = bmp.GetPixel(Math.Min(255, Math.Max(0, (int)(px - tx * 256))), Math.Min(255, Math.Max(0, (int)(py - ty * 256))));
            return Math.Abs(c.R - 170) < 16 && Math.Abs(c.G - 211) < 16 && Math.Abs(c.B - 223) < 16;   // OpenStreetMap water
        }
        static bool Line(double[] a, double[] b, bool water)
        {
            int steps = Math.Max(4, (int)(Km(a, b) / 0.15));
            for (int i = 0; i <= steps; i++) { var w = Water(Lerp(a, b, (double)i / steps)); if (w == null || w.Value != water) return false; }
            return true;
        }
        class Map { public List<double[]> water = new List<double[]>(), land = new List<double[]>(), shore = new List<double[]>(); public bool ok; }
        static Map Survey()
        {
            var m = new Map(); known = unknown = 0;
            for (double y = -16; y <= 16; y += 0.8) for (double x = -16; x <= 16; x += 0.8)
                {
                    var p = At(x, y); var w = Water(p); if (w == null) continue;
                    (w.Value ? m.water : m.land).Add(p);
                }
            foreach (var p in m.water)
                if (m.land.Any(q => Km(p, q) < 0.9) && Water(Lerp(p, p, 0)) == true) m.shore.Add(p);
            m.ok = known > 300 && m.water.Count > 20 && m.land.Count > 20;
            return m;
        }
        // A straight run of the wanted kind, minKm to maxKm long, as near the station as possible.
        static double[][] Route(Map m, bool water, double minKm, double maxKm, Random rnd, List<double[][]> used)
        {
            var pool = water ? m.water : m.land; double[][] best = null; double bestD = 1e9;
            for (int i = 0; i < 400 && pool.Count > 1; i++)
            {
                var a = pool[rnd.Next(pool.Count)]; var b = pool[rnd.Next(pool.Count)]; double d = Km(a, b);
                if (d < minKm || d > maxKm) continue;
                double mid = Km(Lerp(a, b, .5), At(0, 0)); if (mid >= bestD) continue;
                if (used.Any(u => Km(Lerp(u[0], u[1], .5), Lerp(a, b, .5)) < 1.5)) continue;
                if (!Line(a, b, water)) continue;
                best = new[] { a, b }; bestD = mid;
            }
            if (best != null) used.Add(best);
            return best;
        }
        static double[] Spot(List<double[]> pool, Random rnd, List<double[]> used, double[] fallback)
        {
            for (int i = 0; i < 200 && pool.Count > 0; i++) { var p = pool[rnd.Next(pool.Count)]; if (Km(p, At(0, 0)) > 14 || used.Any(u => Km(u, p) < 1.2)) continue; used.Add(p); return p; }
            return fallback;
        }
        static string Lat(double v) { var h = v >= 0 ? 'N' : 'S'; v = Math.Abs(v); int d = (int)v; return d.ToString("00") + ((v - d) * 60).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture) + h; }
        static string Lon(double v) { var h = v >= 0 ? 'E' : 'W'; v = Math.Abs(v); int d = (int)v; return d.ToString("000") + ((v - d) * 60).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture) + h; }
        static void Add(List<KeyValuePair<long, Dictionary<string, object>>> evs, long t, Dictionary<string, object> e) { evs.Add(new KeyValuePair<long, Dictionary<string, object>>(t, e)); }
        static void Packet(List<KeyValuePair<long, Dictionary<string, object>>> evs, long t, string src, string info)
        {
            Add(evs, t, new Dictionary<string, object> { { "type", "line" }, { "tool", "direwolf" }, { "s", "out" }, { "text", src + " audio level = 42(12/9)   ___||||||___" } });
            Add(evs, t + 5, new Dictionary<string, object> { { "type", "line" }, { "tool", "direwolf" }, { "s", "out" }, { "text", "[0.4] " + src + ">APDW16,WIDE1-1:" + info } });
        }
        static string Ll(double[] p, char t, char s) { return Lat(p[0]) + t + Lon(p[1]) + s; }
        static string Cs(double hdg, double kt) { return kt > 0 ? ((int)Math.Round(hdg) % 360).ToString("000") + "/" + ((int)Math.Round(kt)).ToString("000") : ""; }
        // Vehicles are objects from SIM-1, so each scene can remove them when it ends.
        static void Obj(List<KeyValuePair<long, Dictionary<string, object>>> evs, long t, string name, double[] p, char tb, char sym, double hdg, double kt, string comment, bool kill = false)
        {
            Packet(evs, t, "SIM-1", ";" + name.PadRight(9) + (kill ? "_" : "*") + DateTime.UtcNow.ToString("ddHHmm") + "z" + Ll(p, tb, sym) + Cs(hdg, kt) + comment);
        }
        static void Caption(List<KeyValuePair<long, Dictionary<string, object>>> evs, long t, int scene, string title, string text, string focus)
        {
            Add(evs, t, new Dictionary<string, object> { { "type", "simCaption" }, { "scene", scene }, { "of", 5 }, { "title", title }, { "text", text }, { "focus", focus ?? "" } });
        }
        public static List<KeyValuePair<long, Dictionary<string, object>>> Build(double lat, double lon, bool emergency)
        {
            lat0 = lat; lon0 = lon; cosl = Math.Cos(lat * Math.PI / 180); tiles.Clear();
            var evs = new List<KeyValuePair<long, Dictionary<string, object>>>();
            var rnd = new Random(7); var map = Survey(); var usedR = new List<double[][]>(); var usedP = new List<double[]>();
            Note = map.ok ? "" : "The map around your station isn't saved and CommsUnit is offline, so ships and vehicles are placed without checking land and water.";
            Func<bool, double, double, double[], double[], double[][]> R = (water, mn, mx, fa, fb) => (map.ok ? Route(map, water, mn, mx, rnd, usedR) : null) ?? new[] { fa, fb };
            Func<bool, double[], double[]> P = (water, fb) => map.ok ? Spot(water ? map.water : map.land, rnd, usedP, fb) : fb;
            Func<double[]> ShoreSpot = () => map.ok && map.shore.Count > 0 ? Spot(map.shore, rnd, usedP, At(-1, .5)) : At(-1 + rnd.NextDouble() * 2, rnd.NextDouble() * 2);
            // ---- background for the whole loop: buoys, houses, EOC, hospital, a repeater tower, a weather station
            var buoys = new[] { ShoreSpot(), ShoreSpot(), ShoreSpot(), ShoreSpot() };
            string[] ch = { "Fl G 4s", "Fl R 2.5s", "Q R", "Fl W 6s" }, col = { "G", "R", "R", "W" };
            for (int ms = 0; ms < LoopMs; ms += 120000)
            {
                var al = new List<object>();
                for (int i = 0; i < 4; i++)
                    al.Add(new Dictionary<string, object> { { "mmsi", "99366990" + i }, { "name", "SIM LIGHTED BUOY " + (i + 1) }, { "atype", 22 }, { "lat", Math.Round(buoys[i][0], 6) }, { "lon", Math.Round(buoys[i][1], 6) }, { "virt", false }, { "off", false },
                        { "ll", new Dictionary<string, object> { { "name", "SIM LIGHTED BUOY " + (i + 1) }, { "char", ch[i] }, { "color", col[i] }, { "llnr", "" }, { "type", "Lighted buoy" }, { "struct", "" }, { "lat", buoys[i][0] }, { "lon", buoys[i][1] }, { "range", 4.0 }, { "height", 0.0 } } } });
                Add(evs, ms + 300, new Dictionary<string, object> { { "type", "aton" }, { "atons", al }, { "gone", new object[0] } });
            }
            var home1 = P(false, At(-5, 6)); var home2 = P(false, At(4, -5)); var eoc = P(false, At(2, 4)); var hosp = P(false, At(-7, -8)); var tower = P(false, At(6, 2)); var wx = P(false, At(6, 9));
            for (int ms = 0; ms < LoopMs; ms += 120000)
            {
                Packet(evs, ms + 1000, "W7HOME", "!" + Ll(home1, '/', '-') + "Home station");
                Packet(evs, ms + 1500, "KD7ABC", "!" + Ll(home2, '/', 'y') + "Yagi at home");
                Packet(evs, ms + 2000, "SIMEOC", "!" + Ll(eoc, '/', 'o') + "Emergency operations center");
                Packet(evs, ms + 2500, "SIMHOS", "!" + Ll(hosp, '/', 'h') + "Hospital net station");
                Packet(evs, ms + 3000, "W7RPT", "!" + Ll(tower, '/', 'r') + "146.980 repeater");
                Packet(evs, ms + 3500, "W7WX", "!" + Ll(wx, '/', '_') + "270/005g012t046r000p002P002h86b10142Sim weather");
            }
            // ---- aircraft helper: a list of planes per tick, with "gone" when a scene ends
            Func<string, string, string, string, double[], double, int, int, int, string, int, string, bool, string, Dictionary<string, object>> A =
                (hex, call, type, desc, pos, trk, kt, alt, vr, fam, bl, role, gnd, sq) => new Dictionary<string, object> {
                    { "hex", hex }, { "call", call }, { "lat", Math.Round(pos[0], 5) }, { "lon", Math.Round(pos[1], 5) }, { "n", null }, { "owner", null }, { "model", null }, { "role", role },
                    { "alt", alt }, { "spd", kt }, { "trk", (int)Math.Round(trk) % 360 }, { "bands", new[] { "1090" } }, { "rb", false }, { "sq", sq }, { "em", "" },
                    { "kind", fam == "small" ? "small" : fam.StartsWith("h") || fam == "v22" ? "heli" : "large" }, { "fam", fam }, { "bl", bl }, { "vr", vr }, { "gnd", gnd }, { "t", type }, { "tdesc", desc }, { "cat", fam.StartsWith("h") ? "A7" : "A3" } };
            Action<int, int, Func<double, List<object>>, string[]> Air = (from, to, gen, hexes) =>
            {
                for (int ms = from; ms < to; ms += 2000) Add(evs, ms, new Dictionary<string, object> { { "type", "adsb" }, { "planes", gen((ms - from) / 1000.0) }, { "gone", new object[0] } });
                Add(evs, to, new Dictionary<string, object> { { "type", "adsb" }, { "planes", new object[0] }, { "gone", hexes } });
            };
            Func<string, string, int, int, double[], double, double, int, Dictionary<string, object>> Sh = (mmsi, name, type, status, pos, cog, sog, len) => new Dictionary<string, object> {
                { "mmsi", mmsi }, { "name", name }, { "own", false }, { "call", "" }, { "dest", "" }, { "type", type }, { "status", status }, { "lat", Math.Round(pos[0], 5) }, { "lon", Math.Round(pos[1], 5) },
                { "sog", sog }, { "cog", Math.Round(cog % 360, 1) }, { "hdg", null }, { "len", len } };
            // ---- scene 1: aircraft lights (0-2 min)
            var dep = At(-6, -10); var arr = At(14, 16); var taxi = R(false, 1.5, 3, At(8, -8), At(10, -8));
            Caption(evs, 500, 1, "Aircraft lights", "Landing lights are on below 10,000 feet. ASA123 is climbing out; SWA456 is descending toward you.", "ac:A1B2C1");
            Caption(evs, 52000, 1, "Aircraft lights", "ASA123 climbs through 10,000 feet: its landing lights switch off.", "ac:A1B2C1");
            Caption(evs, 78000, 1, "Aircraft lights", "SWA456 is on final: brightest landing lights, with the wing lights flashing in turn (wig-wag).", "ac:A1B2C2");
            Caption(evs, 100000, 1, "Aircraft lights", "UAL789 is taxiing: on the ground it shows only a short taxi light.", "ac:A1B2C3");
            Air(0, 120000, t => {
                int a1 = (int)Math.Min(7000 + 3000 * t / 60, 14000), a2 = (int)Math.Max(6000 - 2500 * t / 60, 900); double tf = (t % 60) / 60;
                var tp = (int)(t / 60) % 2 == 0 ? Lerp(taxi[0], taxi[1], tf) : Lerp(taxi[1], taxi[0], tf); double th = (int)(t / 60) % 2 == 0 ? Brg(taxi[0], taxi[1]) : Brg(taxi[1], taxi[0]);
                return new List<object> {
                    A("A1B2C1", "ASA123", "B739", "BOEING 737-900", Run(dep, 20, 250, t), 20, 250, a1, a1 < 14000 ? 3000 : 0, "narrow", 0, "", false, "1200"),
                    A("A1B2C2", "SWA456", "B738", "BOEING 737-800", Run(arr, 215, 180, t), 215, 180, a2, a2 > 900 ? -2500 : 0, "narrow", 0, "", false, "3412"),
                    A("A1B2C3", "UAL789", "A320", "AIRBUS A-320", tp, th, 14, 0, 0, "narrow", 0, "", true, "2201") }; }, new[] { "A1B2C1", "A1B2C2", "A1B2C3" });
            // ---- scene 2: ferries and ships (2-4 min)
            var fr1 = R(true, 4, 9, At(-6, -2), At(6, 3)); var fr2 = R(true, 3, 7, At(-9, 8), At(-2, 12)); var cut = R(true, 3, 8, At(-4, -12), At(0, -4));
            var cargo = R(true, 4, 10, At(2, -20), At(2, -8)); var anch = P(true, At(-1.5, 6)); var late = R(true, 3, 8, At(-2, 20), At(-2, 10));
            Caption(evs, 120500, 2, "Ferries and ships", "Ferries are double-ended. The bridge at the front shows red and green; the one at the back shows white.", "sh:366772980");
            Caption(evs, 150000, 2, "Ferries and ships", "USCG ACTIVE: tagged Coast Guard vessels flash their hull orange and white.", "sh:366999101");
            Caption(evs, 180000, 2, "Ferries and ships", "This ship showed only its MMSI until its name arrived: now it's PACIFIC STAR.", "sh:366999107");
            Caption(evs, 205000, 2, "Ferries and ships", "PACIFIC TANKER is at anchor: white anchor lights fore and aft. Buoys flash their charted patterns.", "sh:538999103");
            for (int ms = 120000; ms < 240000; ms += 4000)
            {
                double t = (ms - 120000) / 1000.0, f1 = (t / 120.0), f2 = (t / 120.0);
                var ships = new List<object> {
                    Sh("366772980", "WENATCHEE", 60, 0, Lerp(fr1[0], fr1[1], f1), Brg(fr1[0], fr1[1]), 15, 140),
                    Sh("366773070", "KITSAP", 60, 0, Lerp(fr2[1], fr2[0], f2), Brg(fr2[1], fr2[0]), 13, 100),
                    Sh("366999101", "USCG ACTIVE", 35, 0, Lerp(cut[0], cut[1], t / 120), Brg(cut[0], cut[1]), 12, 64),
                    Sh("477999102", "EVER SIMULATED", 71, 0, Lerp(cargo[0], cargo[1], t / 120), Brg(cargo[0], cargo[1]), 14, 300),
                    Sh("538999103", "PACIFIC TANKER", 80, 1, anch, 160, 0, 220),
                    Sh("366999107", t >= 60 ? "PACIFIC STAR" : "", t >= 60 ? 70 : 0, 0, Lerp(late[0], late[1], t / 120), Brg(late[0], late[1]), 11, 190) };
                Add(evs, ms + 500, new Dictionary<string, object> { { "type", "ais" }, { "ships", ships }, { "gone", new object[0] } });
            }
            Add(evs, 240000, new Dictionary<string, object> { { "type", "ais" }, { "ships", new object[0] }, { "gone", new[] { "366772980", "366773070", "366999101", "477999102", "538999103", "366999107" } } });
            // ---- scene 3: emergency vehicles (4-6 min)
            var pol = R(false, 3, 8, At(-10, 2), At(-4, 4)); var amb = R(false, 3, 8, At(6, -10), At(2, -5)); var eng = R(false, 3, 8, At(12, 10), At(7, 6)); var work = P(false, At(8, 3));
            Caption(evs, 240500, 3, "Emergency vehicles", "APRS vehicles are drawn from above and turned to their course. KCSO-12 is on patrol.", "obj:KCSO-12");
            Caption(evs, 270000, 3, "Emergency vehicles", "KCSO-12's comment changes to \"Responding code 3\": its light bar starts flashing.", "obj:KCSO-12");
            Caption(evs, 300000, 3, "Emergency vehicles", "MEDIC31 and ENG41 are en route; DOT-5's amber beacon flashes at the work zone.", "obj:ENG41");
            for (int ms = 240000; ms < 360000; ms += 10000)
            {
                double t = (ms - 240000) / 1000.0, f = t / 120;
                Obj(evs, ms + 1000, "KCSO-12", Lerp(pol[0], pol[1], f), '/', 'P', Brg(pol[0], pol[1]), 30, t >= 30 ? "Responding code 3" : "Patrol");
                Obj(evs, ms + 2000, "MEDIC31", Lerp(amb[0], amb[1], f), '/', 'a', Brg(amb[0], amb[1]), 35, "En route to hospital");
                Obj(evs, ms + 3000, "ENG41", Lerp(eng[0], eng[1], f), '/', 'f', Brg(eng[0], eng[1]), 28, "Responding");
                Obj(evs, ms + 4000, "DOT-5", work, '\\', 'j', 0, 0, "Road work, emergency lights on");
            }
            foreach (var n in new[] { "KCSO-12", "MEDIC31", "ENG41", "DOT-5" }) Obj(evs, 359000, n, At(0, 0), '/', '>', 0, 0, "", true);
            // ---- scene 4: school bus (6-8 min)
            var bus = R(false, 2, 5, At(-4, -6), At(-3, -3)); var car = R(false, 3, 8, At(-14, -3), At(-8, -2)); var bike = R(false, 1, 3, At(-2, -3), At(-1, -5));
            Caption(evs, 360500, 4, "School bus", "BUS-7 is on its route. Other traffic keeps moving: a car and a bicycle.", "obj:BUS-7");
            Caption(evs, 400000, 4, "School bus", "BUS-7 slows for a stop: the amber lights flash.", "obj:BUS-7");
            Caption(evs, 430000, 4, "School bus", "BUS-7 has stopped for students: the red lights flash and the stop arm is out.", "obj:BUS-7");
            Caption(evs, 465000, 4, "School bus", "Doors closed: BUS-7 pulls away and the lights go off.", "obj:BUS-7");
            for (int ms = 360000; ms < 480000; ms += 5000)
            {
                double t = (ms - 360000) / 1000.0; double bf = t < 40 ? t / 40 * .6 : t < 70 ? .6 + (t - 40) / 30 * .1 : t < 105 ? .7 : .7 + (t - 105) / 15 * .3;
                double bk = t < 40 ? 22 : t < 70 ? 8 : t < 105 ? 0 : 20; string bc = t >= 40 && t < 105 ? "Loading students" : "Route 7";
                Obj(evs, ms + 1000, "BUS-7", Lerp(bus[0], bus[1], bf), '/', 'U', Brg(bus[0], bus[1]), bk, bc);
                if (ms % 10000 == 0) { Obj(evs, ms + 2000, "W7SIM-9", Lerp(car[0], car[1], t / 120), '/', '>', Brg(car[0], car[1]), 40, "Mobile"); Obj(evs, ms + 3000, "N7BIKE", Lerp(bike[0], bike[1], t / 120), '/', 'b', Brg(bike[0], bike[1]), 10, "Bike to work"); }
            }
            foreach (var n in new[] { "BUS-7", "W7SIM-9", "N7BIKE" }) Obj(evs, 479000, n, At(0, 0), '/', '>', 0, 0, "", true);
            // ---- scene 5: helicopters and the night (8-10 min)
            var hov = P(true, At(-3, 4));
            Caption(evs, 480500, 5, "Helicopters", "Rotors have the real number of blades for each type. C6541, a Coast Guard MH-65, hovers low over the water.", "ac:ADF7C8");
            Caption(evs, 515000, 5, "Helicopters", "PAT22 is a Chinook: two three-blade rotors turning opposite ways. VM22 is an Osprey.", "ac:AE1234");
            Caption(evs, 550000, 5, "Night lights", "After dark, houses show a porch light, the EOC and hospital light their windows, and W7RPT's tower flashes red.", "W7RPT");
            if (emergency) Caption(evs, 570000, 5, "Emergency", "N172SP squawks 7700: it flashes red and the alarm sounds.", "ac:A3C4D5");
            Air(480000, 600000, t => {
                double c = t / 30; var l = new List<object> {
                    A("ADF7C8", "C6541", "AS65", "AEROSPATIALE AS-365", new[] { hov[0] + .004 * Math.Sin(c), hov[1] + .006 * Math.Cos(c) }, (c * 180 / Math.PI + 90) % 360, 20, 300, 0, "h65", 4, "cg", false, "1277"),
                    A("AE1234", "PAT22", "H47", "BOEING CH-47", Run(At(-14, -10), 50, 130, t), 50, 130, 2500, 0, "h47", 3, "mil", false, "4012"),
                    A("AE5678", "VM22", "V22", "BELL-BOEING V-22", Run(At(14, -12), 320, 200, t), 320, 200, 3500, 0, "v22", 0, "mil", false, "4013"),
                    A("A2B3C5", "N44RH", "R44", "ROBINSON R-44", Run(At(10, 6), 290, 95, t), 290, 95, 1100, 0, "heli", 2, "", false, "1200") };
                if (emergency && t >= 90) l.Add(A("A3C4D5", "N172SP", "C172", "CESSNA 172", Run(At(-8, 10), 120, 105, t), 120, 105, 2500, -300, "small", 0, "", false, "7700"));
                return l; }, new[] { "ADF7C8", "AE1234", "AE5678", "A2B3C5", "A3C4D5" });
            evs.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (var b in tiles.Values) if (b != null) b.Dispose(); tiles.Clear();
            return evs;
        }
        public static long Length { get { return LoopMs; } }
    }

    // ---------------------------------------------------------------- Dire Wolf config helpers for working offline and presentation mode
    // ---------------------------------------------------------------- Connections
    // Radios besides the APRS one. APRS keeps its own radio (the Dire Wolf channel 0 setup). A data connection is a radio
    // that can carry packet (as another Dire Wolf channel), VARA FM and/or VARA HF. On a data radio CommsUnit holds the
    // push to talk itself and keys it for whichever program asks, so packet and VARA never transmit over each other.
    static class Connections
    {
        public static List<Dictionary<string, object>> List()
        {
            try { var raw = Settings.Get("connections"); if (string.IsNullOrEmpty(raw)) return new List<Dictionary<string, object>>();
                  var arr = Program.Json.DeserializeObject(raw) as System.Collections.IEnumerable; var o = new List<Dictionary<string, object>>();
                  if (arr != null) foreach (var x in arr) { var d = x as Dictionary<string, object>; if (d != null) o.Add(d); } return o; }
            catch { return new List<Dictionary<string, object>>(); }
        }
        public static string S(Dictionary<string, object> c, string k) { object v; return c != null && c.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        public static bool Has(Dictionary<string, object> c, string mode)
        {
            object v; if (c == null || !c.TryGetValue("modes", out v) || v == null) return false;
            var e = v as System.Collections.IEnumerable; if (e == null || v is string) return Convert.ToString(v) == mode;
            foreach (var x in e) if (Convert.ToString(x) == mode) return true; return false;
        }
        public static void Save(object list)
        {
            Settings.Set("connections", Program.Json.Serialize(list));
            DataLinks.Reload();
        }
        // Finding VARA: the usual install folders, or a path you chose.
        public static string FindVara(string kind)
        {
            string set = Settings.Get(kind == "hf" ? "varaHfExe" : "varaFmExe"); if (!string.IsNullOrEmpty(set) && File.Exists(set)) return set;
            var exe = kind == "hf" ? "VARA.exe" : "VARAFM.exe";
            var dirs = new List<string> { kind == "hf" ? @"C:\VARA" : @"C:\VARA FM" };
            foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
                if (!string.IsNullOrEmpty(pf)) dirs.Add(Path.Combine(pf, kind == "hf" ? "VARA" : "VARA FM"));
            foreach (var d in dirs) { try { var f = Path.Combine(d, exe); if (File.Exists(f)) return f; } catch { } }
            return null;
        }
        public static Dictionary<string, object> Get()
        {
            var st = new Dictionary<string, object>();
            foreach (var l in DataLinks.All()) st[l.Key] = l.Status();
            return new Dictionary<string, object> { { "list", List() }, { "status", st },
                { "vara", new Dictionary<string, object> { { "fm", FindVara("fm") }, { "hf", FindVara("hf") } } }, { "fake", Devices.Fake } };
        }
    }

    // One VARA modem (FM or HF) for one data connection: started by CommsUnit, driven over its command port, with the
    // radio keyed by CommsUnit when VARA asks (PTT ON / PTT OFF).
    class VaraLink
    {
        public string ConnId, Kind, Name, Exe, Call; public int Port;
        public string State = "stopped", Detail = "", Peer = "", Bitrate = "", LastError = "";
        public double Snr = double.NaN; public bool Busy, Listening, Connected, Keyed; public long Since, BytesOut, BytesIn, BufferLeft;
        public DataLinks.PttOwner Ptt;
        Process proc; TcpClient cmd, data; Thread reader, dreader; volatile bool stop;
        public bool ListenWanted = true; long listenPausedUntil;
        public string Key { get { return ConnId + ":" + Kind; } }

        public void Start()
        {
            stop = false;
            new Thread(Run) { IsBackground = true, Name = "vara-" + Key }.Start();
        }
        void Run()
        {
            try
            {
                if (!Devices.Fake)
                {
                    if (string.IsNullOrEmpty(Exe) || !File.Exists(Exe)) { Set("error", "VARA " + Kind.ToUpper() + " isn't installed (or CommsUnit can't find it)"); return; }
                    bool running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)).Any(p => { try { return string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase); } catch { return false; } });
                    if (!running) { proc = Process.Start(new ProcessStartInfo(Exe) { WorkingDirectory = Path.GetDirectoryName(Exe), WindowStyle = ProcessWindowStyle.Minimized, UseShellExecute = true }); Set("starting", "Starting VARA " + Kind.ToUpper()); }
                }
                for (int i = 0; i < 40 && !stop; i++) { try { cmd = new TcpClient(); cmd.Connect("127.0.0.1", Port); break; } catch { cmd = null; Thread.Sleep(500); } }
                if (cmd == null) { Set("error", "VARA " + Kind.ToUpper() + " didn't answer on port " + Port + ". Check its TCP command port in VARA's settings."); return; }
                try { data = new TcpClient(); data.Connect("127.0.0.1", Port + 1); dreader = new Thread(ReadData) { IsBackground = true }; dreader.Start(); } catch { data = null; }
                Send("MYCALL " + Call); Send("LISTEN " + (ListenWanted ? "ON" : "OFF")); Listening = ListenWanted;
                Set("ready", "Listening");
                // VARA ends each line with a bare CR: split on it ourselves (a .NET line reader waits for a possible LF).
                var st = cmd.GetStream(); var buf = new byte[1024]; var sb = new StringBuilder(); int n;
                while (!stop && (n = st.Read(buf, 0, buf.Length)) > 0)
                    for (int i = 0; i < n; i++) { char ch = (char)buf[i]; if (ch == '\r' || ch == '\n') { if (sb.Length > 0) { OnLine(sb.ToString().Trim()); sb.Length = 0; } } else sb.Append(ch); }
                if (!stop) Set("error", "VARA " + Kind.ToUpper() + " closed its command port");
            }
            catch (Exception ex) { if (!stop) Set("error", ex.Message); }
            finally { if (Keyed && Ptt != null) Ptt.Key(this, false); Keyed = false; }
        }
        void ReadData()
        {
            var buf = new byte[4096];
            try { var st = data.GetStream(); int n; while (!stop && (n = st.Read(buf, 0, buf.Length)) > 0) { BytesIn += n; Events.Publish(new Dictionary<string, object> { { "type", "varaData" }, { "key", Key }, { "text", Encoding.UTF8.GetString(buf, 0, n) } }); } } catch { }
        }
        public void Send(string c)
        {
            try { var b = Encoding.ASCII.GetBytes(c + "\r"); lock (this) cmd.GetStream().Write(b, 0, b.Length); } catch (Exception ex) { LastError = ex.Message; }
        }
        public string SendData(string text)
        {
            if (!Connected) return "not connected";
            try { var b = Encoding.UTF8.GetBytes(text); data.GetStream().Write(b, 0, b.Length); BytesOut += b.Length; return null; } catch (Exception ex) { return ex.Message; }
        }
        void OnLine(string l)
        {
            if (l.Length == 0) return;
            var w = l.Split(' ');
            switch (w[0].ToUpperInvariant())
            {
                case "PTT":
                    bool on = w.Length > 1 && w[1].ToUpperInvariant() == "ON";
                    Keyed = on && (Ptt == null || Ptt.Key(this, true)); if (!on && Ptt != null) Ptt.Key(this, false);
                    break;
                case "CONNECTED": Connected = true; Peer = w.Length > 1 ? w[1] : ""; Since = Jobs.Now(); BytesIn = BytesOut = 0; if (w.Length > 3) Peer = w[1] == Call ? w[2] : w[1];
                    DataLinks.SessionStarted(this); Set("session", "In a VARA " + Kind.ToUpper() + " session with " + Peer); break;
                case "DISCONNECTED": Connected = false; DataLinks.SessionEnded(this); Set("ready", "Listening"); Peer = ""; break;
                case "BUSY": Busy = w.Length > 1 && w[1].ToUpperInvariant() == "ON"; Changed(); break;
                case "SN": double sn; if (w.Length > 1 && double.TryParse(w[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sn)) { Snr = sn; Changed(); } break;
                case "BITRATE": { var bm = System.Text.RegularExpressions.Regex.Match(l, @"\((\d+)\)\s*(\d+)"); Bitrate = bm.Success ? bm.Groups[2].Value + " bps (level " + bm.Groups[1].Value + ")" : string.Join(" ", w.Skip(1)); Changed(); break; }
                case "BUFFER": long bl; if (w.Length > 1 && long.TryParse(w[1], out bl)) { BufferLeft = bl; Changed(); } break;
                case "LINK": if (w.Length > 1 && w[1].ToUpperInvariant() == "UNREGISTERED") { Detail = "VARA is running in its free (slower) mode"; Changed(); } break;
                case "REGISTERED": Detail = "Licensed (" + string.Join(" ", w.Skip(1)) + ")"; Changed(); break;
                case "MISSING": case "WRONG": LastError = l; Changed(); break;
            }
        }
        public void Listen(bool on) { Listening = on; Send("LISTEN " + (on ? "ON" : "OFF")); Changed(); }
        public void Connect(string to) { if (string.IsNullOrEmpty(to)) return; Send("CONNECT " + Call + " " + to.Trim().ToUpperInvariant()); Set("calling", "Calling " + to.Trim().ToUpperInvariant()); }
        public void Disconnect() { Send("DISCONNECT"); }
        public void Stop()
        {
            stop = true; try { if (Connected) Send("DISCONNECT"); } catch { }
            try { if (cmd != null) cmd.Close(); } catch { } try { if (data != null) data.Close(); } catch { }
            try { if (proc != null && !proc.HasExited) proc.CloseMainWindow(); } catch { }
            if (Keyed && Ptt != null) Ptt.Key(this, false); Keyed = false; State = "stopped"; Changed();
        }
        void Set(string st, string d) { State = st; if (st != "error") LastError = ""; else LastError = d; Detail = st == "error" ? "" : d; Changed(); if (st == "error") Log.Write("VARA " + Key + ": " + d); }
        public void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "conn" }, { "key", Key } }); }
        public Dictionary<string, object> Status()
        {
            return new Dictionary<string, object> { { "kind", Kind }, { "state", State }, { "detail", Detail }, { "error", LastError }, { "peer", Peer }, { "since", Since },
                { "snr", double.IsNaN(Snr) ? null : (object)Snr }, { "bitrate", Bitrate }, { "busy", Busy }, { "listening", Listening }, { "connected", Connected },
                { "keyed", Keyed }, { "bytesIn", BytesIn }, { "bytesOut", BytesOut }, { "port", Port }, { "exe", Exe } };
        }
    }

    static class DataLinks
    {
        static readonly Dictionary<string, VaraLink> links = new Dictionary<string, VaraLink>();
        static readonly Dictionary<int, PttOwner> byChannel = new Dictionary<int, PttOwner>();
        static readonly List<PttOwner> owners = new List<PttOwner>();
        static readonly System.Text.RegularExpressions.Regex PttLine = new System.Text.RegularExpressions.Regex(@"^\s*PTT\s+(\d+)\s*=\s*([01])\s*$");
        public static IEnumerable<VaraLink> All() { lock (links) return links.Values.ToList(); }
        public static VaraLink Get(string key) { VaraLink v; lock (links) links.TryGetValue(key, out v); return v; }
        public static bool NeedDwPttLines { get { lock (links) return byChannel.Count > 0; } }

        // Holds one data radio's push to talk (RTS/DTR on a COM port, or CAT) and lets one program key it at a time.
        public class PttOwner
        {
            public string ConnId, Method, Port, Proto; public int Baud; public string Civ; public int Channel = -1;
            System.IO.Ports.SerialPort sp; CatPtt cat; object holder; public long PacketUntil;
            public string Open()
            {
                try
                {
                    if (Method == "cat") { cat = new CatPtt { Protocol = Proto, Port = Port, Baud = Baud > 0 ? Baud : 19200 }; cat.SetCiv(Civ); return cat.Open(); }
                    if (Method == "rts" || Method == "dtr")
                    {
                        if (Devices.Fake) return null;
                        sp = new System.IO.Ports.SerialPort(Port); sp.Open(); try { sp.RtsEnable = false; sp.DtrEnable = false; } catch { }
                    }
                    return null;
                }
                catch (Exception ex) { return ex.Message; }
            }
            public void Close() { try { if (sp != null) { sp.RtsEnable = sp.DtrEnable = false; sp.Close(); } } catch { } try { if (cat != null) cat.Close(); } catch { } }
            // who: the VARA link or "dw" (Dire Wolf's packet channel). While one holds the radio the other is refused.
            public bool Key(object who, bool on)
            {
                lock (this)
                {
                    if (on && holder != null && holder != who) return false;
                    var dl = who as VaraLink;
                    if (on && dl == null && All().Any(v => v.ConnId == ConnId && v.Connected)) return false;   // a VARA session owns the radio
                    holder = on ? who : null;
                    if (sp != null) { if (Method == "rts") sp.RtsEnable = on; else sp.DtrEnable = on; }
                    if (cat != null) cat.Key(on);
                    Events.Publish(new Dictionary<string, object> { { "type", "conn" }, { "key", ConnId }, { "ptt", on } });
                    return true;
                }
            }
        }

        public static void Reload()
        {
            StopAll();
            var call = (Station.Call() ?? "N0CALL").ToUpperInvariant();
            int chan = 2;
            foreach (var c in Connections.List())
            {
                string id = Connections.S(c, "id"); if (id.Length == 0) continue;
                bool pk = Connections.Has(c, "packet");
                var owner = new PttOwner { ConnId = id, Method = Connections.S(c, "ptt"), Port = Connections.S(c, "pttPort"), Proto = Connections.S(c, "catProto"), Civ = Connections.S(c, "civ") };
                int bd; int.TryParse(Connections.S(c, "catBaud"), out bd); owner.Baud = bd;
                if (pk && chan <= 4) { owner.Channel = chan; chan += 2; }
                if (owner.Method == "rts" || owner.Method == "dtr" || owner.Method == "cat")
                {
                    var err = owner.Open(); if (err != null) Log.Write("Connection " + id + ": push to talk on " + owner.Port + " failed: " + err);
                    lock (links) { owners.Add(owner); if (owner.Channel >= 0) byChannel[owner.Channel] = owner; }
                }
                int n = 0;
                foreach (var kind in new[] { "fm", "hf" })
                {
                    if (!Connections.Has(c, kind == "fm" ? "varafm" : "varahf")) continue;
                    int port; if (!int.TryParse(Connections.S(c, kind + "Port"), out port) || port <= 0) port = 8300;
                    string exe = Connections.S(c, kind + "Exe"); if (exe.Length == 0) exe = Connections.FindVara(kind);
                    var v = new VaraLink { ConnId = id, Kind = kind, Name = Connections.S(c, "name"), Exe = exe, Port = port, Call = call, Ptt = owner.Method == "vox" || owner.Method == "" ? null : owner };
                    lock (links) links[v.Key] = v; v.Start(); n++;
                }
            }
        }
        public static void StopAll()
        {
            List<VaraLink> ls; List<PttOwner> os; lock (links) { ls = links.Values.ToList(); os = owners.ToList(); links.Clear(); owners.Clear(); byChannel.Clear(); }
            foreach (var l in ls) try { l.Stop(); } catch { }
            foreach (var o in os) try { o.Close(); } catch { }
        }
        // Dire Wolf (run with -do) prints "PTT n = 1/0" for every channel; data channels are keyed here.
        public static void OnDwLine(string text)
        {
            var m = PttLine.Match(text); if (!m.Success) return;
            PttOwner o; lock (links) byChannel.TryGetValue(int.Parse(m.Groups[1].Value), out o); if (o == null) return;
            bool on = m.Groups[2].Value == "1";
            if (o.Key("dw", on) && on)
            {
                // Packet is talking on this radio: VARA stops answering until it has been quiet a minute.
                o.PacketUntil = Jobs.Now() + 60000;
                foreach (var v in All().Where(x => x.ConnId == o.ConnId && x.Listening && !x.Connected)) v.Listen(false);
            }
        }
        public static void SessionStarted(VaraLink v)
        {
            foreach (var o in All().Where(x => x.ConnId == v.ConnId && x != v && x.Listening)) o.Listen(false);   // the other VARA on this radio
        }
        public static void SessionEnded(VaraLink v)
        {
            foreach (var o in All().Where(x => x.ConnId == v.ConnId && x.ListenWanted && !x.Listening)) o.Listen(true);
        }
        static Timer tick;
        public static void Init() { tick = new Timer(_ => { try { Tick(); } catch { } }, null, 5000, 5000); try { Reload(); } catch (Exception ex) { Log.Write("Connections: " + ex.Message); } }
        static void Tick()
        {
            long now = Jobs.Now(); List<PttOwner> os; lock (links) os = owners.ToList();
            foreach (var o in os)
                if (o.PacketUntil > 0 && now > o.PacketUntil)
                {
                    o.PacketUntil = 0;
                    if (!All().Any(v => v.ConnId == o.ConnId && v.Connected))
                        foreach (var v in All().Where(x => x.ConnId == o.ConnId && x.ListenWanted && !x.Listening)) v.Listen(true);
                }
        }
        public static IEnumerable<int> PacketChannels() { lock (links) return byChannel.Keys.ToList(); }
    }

    // ---------------------------------------------------------------- CommsUnit links
    // Two CommsUnits share what they hear over IP (LAN, an amateur data network such as AREDN or HamWAN, a VPN, or the
    // internet). Pairing: the station being asked shows a 6-digit code that is typed on the other; the two then hold a
    // shared key. Every frame is signed (HMAC-SHA256, numbered, so it can't be forged or replayed); encryption (AES) is a
    // per-connection switch. Each station decides what it sends and what it accepts.
    // 3.0 mesh: every item carries its origin and a unique id, is relayed to every other link (so A-B-C works), and is
    // dropped when seen again, so nothing loops or arrives twice. Recent items are kept and sent again when a link comes
    // up, so a station catches up after an outage. Each station shares its status (and what it's linked to) every 30 s.
    static class Links
    {
        public class Peer
        {
            public string Id, Call = "", Name = "", Addr = "", Network = "lan", Key = ""; public int Port = 7373; public bool Encrypt;
            public Dictionary<string, string> Share = new Dictionary<string, string> { { "map", "both" }, { "msgs", "both" }, { "chat", "both" }, { "forms", "both" }, { "wx", "send" } };
            public long PairedAt;
            [System.Web.Script.Serialization.ScriptIgnore] public Session Sess;
            [System.Web.Script.Serialization.ScriptIgnore] public string State = "offline", Error = ""; [System.Web.Script.Serialization.ScriptIgnore] public long Rtt = -1, Since, In, Out;
        }
        public class Found { public string Id, Call, Name, Addr; public int Port; public long Seen; }
        static readonly object gate = new object();
        static readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>();
        static readonly Dictionary<string, Found> found = new Dictionary<string, Found>();
        static TcpListener listener; static UdpClient disc; static Timer tick; static volatile bool on; static int ticks;
        [ThreadStatic] public static bool Relaying;
        public const int DiscPort = 7374;
        public static string MyId { get { var v = Settings.Get("linkId"); if (string.IsNullOrEmpty(v)) { v = Guid.NewGuid().ToString("N").Substring(0, 16); Settings.Set("linkId", v); } return v; } }
        public static string MyName { get { var v = Settings.Get("linkName"); return string.IsNullOrEmpty(v) ? (Station.Call() ?? "CommsUnit") : v; } }
        public static int MyPort { get { int p; return int.TryParse(Settings.Get("linkPort"), out p) && p > 0 ? p : 7373; } }
        static volatile bool suspended;
        public static bool Enabled { get { return Settings.Get("linkOn") == "true" && SignedOffAt == 0 && !suspended; } }
        public static void Suspend() { suspended = true; Apply(); }
        public static void Resume() { suspended = false; Apply(); }

        static void Load()
        {
            lock (gate)
            {
                peers.Clear();
                try { var raw = Settings.Get("linkPeers"); if (!string.IsNullOrEmpty(raw)) foreach (var p in Program.Json.Deserialize<List<Peer>>(raw)) if (!string.IsNullOrEmpty(p.Id)) peers[p.Id] = p; } catch (Exception ex) { Log.Write("Links: couldn't read saved links: " + ex.Message); }
            }
        }
        static void SavePeers() { lock (gate) Settings.Set("linkPeers", Program.Json.Serialize(peers.Values.ToList())); }
        // ---- mesh state
        public const int Proto = 3;
        static readonly Dictionary<string, long> seen = new Dictionary<string, long>();                       // item id -> forget after
        static readonly Dictionary<string, Dictionary<string, object>> store = new Dictionary<string, Dictionary<string, object>>();   // latest item per key
        static readonly Dictionary<string, Dictionary<string, object>> stations = new Dictionary<string, Dictionary<string, object>>(); // origin id -> status
        static long seqN; static volatile bool storeDirty; static double latency = -1; static long lastStatus;
        static string StorePath { get { return Path.Combine(Program.AppDataDir, "mesh-store.json"); } }
        static void LoadStore()
        {
            try
            {
                if (!File.Exists(StorePath)) return;
                var arr = Program.Json.DeserializeObject(File.ReadAllText(StorePath)) as System.Collections.IEnumerable; if (arr == null) return;
                lock (store) foreach (var x in arr)
                {
                    var e = x as Dictionary<string, object>; if (e == null || J(e, "id") == null || J(e, "key") == null) continue;
                    store[J(e, "key")] = e; lock (seen) seen[J(e, "id")] = Jobs.Now() + (Chatty(J(e, "k")) ? 8 * 86400000L : 3 * 3600000L);
                    if (J(e, "k") == "status" && J(e, "o") != MyId) { var d = e.ContainsKey("d") ? e["d"] as Dictionary<string, object> : null; if (d != null) lock (stations) stations[J(e, "o")] = Status(e, d, "", 0); }
                }
            }
            catch (Exception ex) { Log.Write("Links: couldn't read the saved mesh picture: " + ex.Message); }
        }
        static void SaveStore()
        {
            if (!storeDirty) return; storeDirty = false;
            try { List<Dictionary<string, object>> l; lock (store) l = store.Values.ToList(); var tmp = StorePath + ".tmp"; File.WriteAllText(tmp, Program.Json.Serialize(l)); if (File.Exists(StorePath)) File.Delete(StorePath); File.Move(tmp, StorePath); }
            catch (Exception ex) { Log.Write("Links: couldn't save the mesh picture: " + ex.Message); }
        }
        public static void Init() { Load(); LoadStore(); RestoreNc(); tick = new Timer(_ => { try { Tick(); } catch (Exception ex) { Log.Write("Links: " + ex.Message); } }, null, 3000, 15000); Apply(); }
        public static void Apply()
        {
            bool want = Enabled;
            if (want == on) return;
            on = want; onSince = Jobs.Now(); if (want) ThreadPool.QueueUserWorkItem(_ => MeasureLatency());   // ready before the first election
            if (want)
            {
                try { listener = new TcpListener(IPAddress.Any, MyPort); listener.Start(); new Thread(Accept) { IsBackground = true, Name = "link-accept" }.Start(); }
                catch (Exception ex) { Log.Write("Links: can't listen on port " + MyPort + ": " + ex.Message); }
                try { disc = new UdpClient(); disc.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); disc.EnableBroadcast = true; disc.Client.Bind(new IPEndPoint(IPAddress.Any, DiscPort)); new Thread(Discover) { IsBackground = true, Name = "link-discover" }.Start(); }
                catch (Exception ex) { Log.Write("Links: discovery off (" + ex.Message + ")"); }
                Log.Write("CommsUnit links on, port " + MyPort);
            }
            else
            {
                try { if (listener != null) listener.Stop(); } catch { } try { if (disc != null) disc.Close(); } catch { }
                List<Peer> ps; lock (gate) ps = peers.Values.ToList(); foreach (var p in ps) if (p.Sess != null) p.Sess.Close("links turned off");
            }
            Changed();
        }
        static void Tick()
        {
            if (!on) return;
            Announce();
            try { PublishMyTags(); } catch (Exception ex) { Log.Write("Shared tags: " + ex.Message); }
            try { AskFiles(); } catch { }
            List<Peer> ps; lock (gate) ps = peers.Values.ToList();
            foreach (var p in ps)
            {
                if (p.Sess != null) { p.Sess.Ping(); continue; }
                if (string.CompareOrdinal(MyId, p.Id) < 0 && !string.IsNullOrEmpty(p.Addr)) { var pp = p; ThreadPool.QueueUserWorkItem(_ => Dial(pp)); }   // one side dials
            }
            lock (gate) foreach (var k in found.Where(f => Jobs.Now() - f.Value.Seen > 60000).Select(f => f.Key).ToList()) found.Remove(k);
            // your Tempest, as an APRS weather report, once a minute; latency to the internet, once a minute
            if (++ticks % 4 == 0)
            {
                try { var pk = Tempest.On ? Tempest.Packet() : null; if (pk != null && Tempest.WxCall().Length > 0) Originate("wx", "wx", Tempest.WxCall() + ">APDW18,TCPIP*:" + pk, null, "w:" + MyId); } catch { }
                ThreadPool.QueueUserWorkItem(_ => MeasureLatency());
            }
            if (Jobs.Now() - lastStatus > 28000) SendStatus();
            if ((HostSelf || HostChosen == MyId) && (Jobs.Now() - hostCheckedAt > 55000)) { try { CheckHost(); } catch (Exception ex) { Log.Write("Services host check: " + ex.Message); } }
            Elect(); ElectNc();
            Expire(); SaveStore();
        }
        // Round trip to the APRS-IS servers: how close this station is to the internet (smoothed). -1: no internet.
        static void MeasureLatency()
        {
            if (Net.OfflineMode) { latency = -1; return; }
            string host = "rotate.aprs2.net"; int port = 14580; var ov = Settings.Get("aprsisServer");
            if (!string.IsNullOrEmpty(ov) && ov.Contains(":")) { host = ov.Substring(0, ov.LastIndexOf(':')); int.TryParse(ov.Substring(ov.LastIndexOf(':') + 1), out port); }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using (var c = new TcpClient()) { var ar = c.BeginConnect(host, port, null, null); if (!ar.AsyncWaitHandle.WaitOne(4000) || !c.Connected) { latency = -1; return; } c.EndConnect(ar); }
                double ms = sw.Elapsed.TotalMilliseconds; latency = latency < 0 ? ms : latency * 0.7 + ms * 0.3;
            }
            catch { latency = -1; }
        }
        static void Expire()
        {
            long now = Jobs.Now();
            lock (seen) foreach (var k in seen.Where(x => x.Value < now).Select(x => x.Key).ToList()) seen.Remove(k);
            lock (store) foreach (var k in store.Where(x => now - L(x.Value, "ts") > (J(x.Value, "k") == "status" ? 24 * 3600000L : J(x.Value, "k") == "tag" ? 400 * 86400000L : Chatty(J(x.Value, "k")) ? 7 * 86400000L : 2 * 3600000L)).Select(x => x.Key).ToList()) { store.Remove(k); storeDirty = true; }
            lock (stations) foreach (var k in stations.Where(x => now - L(x.Value, "heard") > 24 * 3600000L).Select(x => x.Key).ToList()) stations.Remove(k);
        }
        static long L(Dictionary<string, object> d, string k) { long v; return long.TryParse(J(d, k), out v) ? v : 0; }
        static void Announce()
        {
            try
            {
                var b = Encoding.UTF8.GetBytes(Program.Json.Serialize(new Dictionary<string, object> { { "cu", "CommsUnit" }, { "id", MyId }, { "call", Station.Call() ?? "" }, { "name", MyName }, { "port", MyPort } }));
                disc.Send(b, b.Length, new IPEndPoint(IPAddress.Broadcast, DiscPort));
                if (Devices.Fake) disc.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, DiscPort));
            }
            catch { }
        }
        static void Discover()
        {
            while (on)
            {
                try
                {
                    var ep = new IPEndPoint(IPAddress.Any, 0); var b = disc.Receive(ref ep);
                    var d = Program.Json.DeserializeObject(Encoding.UTF8.GetString(b)) as Dictionary<string, object>;
                    if (d == null || Convert.ToString(d.ContainsKey("cu") ? d["cu"] : "") != "CommsUnit") continue;
                    string id = Convert.ToString(d["id"]); if (id == MyId) continue;
                    int port; int.TryParse(Convert.ToString(d.ContainsKey("port") ? d["port"] : ""), out port);
                    bool isNew;
                    lock (gate)
                    {
                        isNew = !found.ContainsKey(id);
                        found[id] = new Found { Id = id, Call = Convert.ToString(d["call"]), Name = Convert.ToString(d["name"]), Addr = ep.Address.ToString(), Port = port > 0 ? port : 7373, Seen = Jobs.Now() };
                        Peer p; if (peers.TryGetValue(id, out p) && p.Network == "lan" && p.Addr != ep.Address.ToString()) { p.Addr = ep.Address.ToString(); p.Port = found[id].Port; }   // its LAN address changed
                    }
                    if (isNew) Changed();
                }
                catch (Exception) { if (!on) return; Thread.Sleep(500); }
            }
        }
        static void Accept()
        {
            var l = listener;
            while (on)
            {
                TcpClient c; try { c = l.AcceptTcpClient(); } catch { return; }
                ThreadPool.QueueUserWorkItem(_ => { try { Incoming(c); } catch (Exception ex) { Log.Write("Links: " + ex.Message); try { c.Close(); } catch { } } });
            }
        }

        // ---- framing
        public static void Write(Stream st, byte[] b) { var h = new byte[] { (byte)(b.Length >> 24), (byte)(b.Length >> 16), (byte)(b.Length >> 8), (byte)b.Length }; lock (st) { st.Write(h, 0, 4); st.Write(b, 0, b.Length); st.Flush(); } }
        public static byte[] Read(Stream st)
        {
            var h = ReadN(st, 4); if (h == null) return null; int n = (h[0] << 24) | (h[1] << 16) | (h[2] << 8) | h[3];
            if (n < 0 || n > 4 * 1024 * 1024) throw new Exception("frame too large"); return ReadN(st, n);
        }
        static byte[] ReadN(Stream st, int n) { var b = new byte[n]; int o = 0; while (o < n) { int r = st.Read(b, o, n - o); if (r <= 0) return null; o += r; } return b; }
        static void WriteJson(Stream st, object o) { Write(st, Encoding.UTF8.GetBytes(Program.Json.Serialize(o))); }
        static Dictionary<string, object> ReadJson(Stream st) { var b = Read(st); return b == null ? null : Program.Json.DeserializeObject(Encoding.UTF8.GetString(b)) as Dictionary<string, object>; }
        static string J(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : null; }
        public static byte[] Hmac(byte[] key, params byte[][] parts) { using (var h = new System.Security.Cryptography.HMACSHA256(key)) { foreach (var p in parts) h.TransformBlock(p, 0, p.Length, null, 0); h.TransformFinalBlock(new byte[0], 0, 0); return h.Hash; } }
        static byte[] U(string s) { return Encoding.UTF8.GetBytes(s ?? ""); }
        public static string Fingerprint(string key) { var h = Hmac(Convert.FromBase64String(key), U("commsunit-fingerprint")); return BitConverter.ToString(h, 0, 4).Replace("-", "").Insert(4, "-"); }

        // ---- pairing. The asking station sends its RSA-encrypted secret; the asked station shows a code; the asking
        // station's user types it; a proof over the secret and the code finishes it on both sides.
        class Pending { public string Code, Secret, Peer; public TcpClient C; public long At; public Peer P; }
        static readonly Dictionary<string, Pending> pending = new Dictionary<string, Pending>();
        public static string Pair(string addr, int port, string network)
        {
            var c = new TcpClient(); var ar = c.BeginConnect(addr, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(5000) || !c.Connected) { try { c.Close(); } catch { } throw new Exception("No CommsUnit answered at " + addr + ":" + port + ". Check the address, and that links are turned on there."); }
            c.EndConnect(ar);
            var st = c.GetStream(); c.ReceiveTimeout = 30000;
            WriteJson(st, new Dictionary<string, object> { { "op", "pair" }, { "id", MyId }, { "call", Station.Call() ?? "" }, { "name", MyName }, { "port", MyPort } });
            var r = ReadJson(st); if (r == null || J(r, "op") != "pairKey") { c.Close(); throw new Exception(J(r, "error") ?? "The other station didn't answer the pairing request."); }
            var secret = new byte[32]; using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(secret);
            byte[] enc; using (var rsa = new System.Security.Cryptography.RSACryptoServiceProvider()) { rsa.FromXmlString(J(r, "rsa")); enc = rsa.Encrypt(secret, true); }
            WriteJson(st, new Dictionary<string, object> { { "op", "pairSecret" }, { "s", Convert.ToBase64String(enc) } });
            string token = Guid.NewGuid().ToString("N");
            var p = new Peer { Id = J(r, "id"), Call = J(r, "call") ?? "", Name = J(r, "name") ?? "", Addr = addr, Port = port, Network = network ?? "lan", Encrypt = network == "vpn" || network == "internet" };
            lock (gate) pending[token] = new Pending { Secret = Convert.ToBase64String(secret), C = c, At = Jobs.Now(), P = p };
            return token;   // the UI now asks for the code shown on the other station
        }
        public static Dictionary<string, object> FinishPair(string token, string code)
        {
            Pending pd; lock (gate) { pending.TryGetValue(token, out pd); pending.Remove(token); }
            if (pd == null) throw new Exception("That pairing has expired. Start again.");
            var st = pd.C.GetStream(); var sec = Convert.FromBase64String(pd.Secret); code = (code ?? "").Replace(" ", "").Replace("-", "");
            try
            {
                WriteJson(st, new Dictionary<string, object> { { "op", "pairProof" }, { "m", Convert.ToBase64String(Hmac(U(code), sec, U("ask"))) } });
                var r = ReadJson(st);
                if (r == null || J(r, "op") != "paired" || J(r, "m") != Convert.ToBase64String(Hmac(U(code), sec, U("answer")))) throw new Exception(J(r, "error") ?? "The code didn't match. Pairing stopped; start again for a new code.");
                var p = pd.P; p.Key = Convert.ToBase64String(Hmac(sec, U(code), U("commsunit-link-key"))); p.PairedAt = Jobs.Now();
                lock (gate) peers[p.Id] = p; SavePeers(); Changed();
                return new Dictionary<string, object> { { "id", p.Id }, { "name", p.Name }, { "fingerprint", Fingerprint(p.Key) } };
            }
            finally { try { pd.C.Close(); } catch { } }
        }
        static void Incoming(TcpClient c)
        {
            var st = c.GetStream(); c.ReceiveTimeout = 120000;
            var h = ReadJson(st); if (h == null) { c.Close(); return; }
            if (J(h, "op") == "pair") { AnswerPair(c, st, h); return; }
            if (J(h, "op") == "hello") { Peer p; lock (gate) peers.TryGetValue(J(h, "id") ?? "", out p); if (p == null) { WriteJson(st, new Dictionary<string, object> { { "op", "error" }, { "error", "not paired" } }); c.Close(); return; }
                if (p.Network == "lan" || p.Network == "amateur") { var ep = c.Client.RemoteEndPoint as IPEndPoint; if (ep != null) p.Addr = ep.Address.ToString(); }
                new Session(p, c, false, h).Run(); return; }
            c.Close();
        }
        static void AnswerPair(TcpClient c, Stream st, Dictionary<string, object> h)
        {
            using (var rsa = new System.Security.Cryptography.RSACryptoServiceProvider(2048))
            {
                WriteJson(st, new Dictionary<string, object> { { "op", "pairKey" }, { "id", MyId }, { "call", Station.Call() ?? "" }, { "name", MyName }, { "rsa", rsa.ToXmlString(false) } });
                var s1 = ReadJson(st); if (s1 == null || J(s1, "op") != "pairSecret") { c.Close(); return; }
                var sec = rsa.Decrypt(Convert.FromBase64String(J(s1, "s")), true);
                string code; using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) { var b = new byte[4]; rng.GetBytes(b); code = ((BitConverter.ToUInt32(b, 0) % 900000) + 100000).ToString(); }
                string who = (J(h, "name") ?? "") + (string.IsNullOrEmpty(J(h, "call")) ? "" : " (" + J(h, "call") + ")");
                Events.Publish(new Dictionary<string, object> { { "type", "linkPairCode" }, { "code", code.Substring(0, 3) + " " + code.Substring(3) }, { "who", who } });
                if (Devices.Fake) Log.Write("Test: pairing code " + code);
                var pr = ReadJson(st);
                Events.Publish(new Dictionary<string, object> { { "type", "linkPairDone" } });
                if (pr == null || J(pr, "op") != "pairProof" || J(pr, "m") != Convert.ToBase64String(Hmac(U(code), sec, U("ask"))))
                { try { WriteJson(st, new Dictionary<string, object> { { "op", "error" }, { "error", "The code didn't match." } }); } catch { } c.Close(); Log.Write("Links: pairing from " + who + " failed (wrong code)"); return; }
                var ep = c.Client.RemoteEndPoint as IPEndPoint; int port; int.TryParse(J(h, "port"), out port);
                var p = new Peer { Id = J(h, "id"), Call = J(h, "call") ?? "", Name = J(h, "name") ?? "", Addr = ep != null ? ep.Address.ToString() : "", Port = port > 0 ? port : 7373, Network = "lan" };
                Found f; lock (gate) if (!found.TryGetValue(p.Id, out f)) f = null;
                p.Key = Convert.ToBase64String(Hmac(sec, U(code), U("commsunit-link-key"))); p.PairedAt = Jobs.Now();
                lock (gate) peers[p.Id] = p; SavePeers();
                WriteJson(st, new Dictionary<string, object> { { "op", "paired" }, { "m", Convert.ToBase64String(Hmac(U(code), sec, U("answer"))) } });
                Events.Publish(new Dictionary<string, object> { { "type", "toast" }, { "text", "Paired with " + who + ". Security code " + Fingerprint(p.Key) + " (it should match on both stations)." } });
                Changed(); c.Close();
            }
        }
        static void Dial(Peer p)
        {
            lock (p) { if (p.Sess != null || p.State == "connecting") return; p.State = "connecting"; }
            try
            {
                var c = new TcpClient(); var ar = c.BeginConnect(p.Addr, p.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(5000) || !c.Connected) { try { c.Close(); } catch { } p.State = "offline"; p.Error = "no answer at " + p.Addr + ":" + p.Port; Changed(); return; }
                c.EndConnect(ar); new Session(p, c, true, null).Run();
            }
            catch (Exception ex) { p.State = "offline"; p.Error = ex.Message; Changed(); }
        }

        // ---- a running link
        public class Session
        {
            readonly Peer p; readonly TcpClient c; readonly Stream st; readonly bool dialer; Dictionary<string, object> hello;
            byte[] mac, enc; long sendSeq, recvSeq = -1; long pingAt; volatile bool closed; readonly object sendLock = new object(); ulong recvWin;
            public Session(Peer p, TcpClient c, bool dialer, Dictionary<string, object> hello) { this.p = p; this.c = c; st = c.GetStream(); this.dialer = dialer; this.hello = hello; }
            public void Run()
            {
                try
                {
                    var key = Convert.FromBase64String(p.Key); var nMine = new byte[16]; using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(nMine);
                    byte[] nA, nB;
                    if (dialer)
                    {
                        WriteJson(st, new Dictionary<string, object> { { "op", "hello" }, { "id", MyId }, { "v", Proto }, { "n", Convert.ToBase64String(nMine) } });
                        var r = ReadJson(st); if (r == null || J(r, "op") != "hello2") throw new Exception(J(r, "error") ?? "the other station didn't accept the link");
                        int rv; int.TryParse(J(r, "v"), out rv); if (rv < Proto) throw new Exception("that station runs an older CommsUnit; both need 3.0 or newer to link");
                        nA = nMine; nB = Convert.FromBase64String(J(r, "n"));
                        if (J(r, "m") != Convert.ToBase64String(Hmac(key, nA, nB, U("B")))) throw new Exception("the other station couldn't prove it holds the link key (pair again)");
                        WriteJson(st, new Dictionary<string, object> { { "op", "hello3" }, { "m", Convert.ToBase64String(Hmac(key, nA, nB, U("A"))) } });
                    }
                    else
                    {
                        nA = Convert.FromBase64String(J(hello, "n")); nB = nMine;
                        int hv; int.TryParse(J(hello, "v"), out hv); if (hv < Proto) { try { WriteJson(st, new Dictionary<string, object> { { "op", "error" }, { "error", "this station runs CommsUnit 3.0 or newer; update to link with it" } }); } catch { } throw new Exception("that station runs an older CommsUnit; both need 3.0 or newer to link"); }
                        WriteJson(st, new Dictionary<string, object> { { "op", "hello2" }, { "v", Proto }, { "n", Convert.ToBase64String(nB) }, { "m", Convert.ToBase64String(Hmac(key, nA, nB, U("B"))) } });
                        var r = ReadJson(st); if (r == null || J(r, "m") != Convert.ToBase64String(Hmac(key, nA, nB, U("A")))) throw new Exception("the other station couldn't prove it holds the link key (pair again)");
                    }
                    var sk = Hmac(key, nA, nB, U("session")); mac = Hmac(sk, U("mac")); enc = Hmac(sk, U("enc"));
                    lock (p) { if (p.Sess != null) { p.Sess.Close("replaced by a new connection"); } p.Sess = this; p.State = "connected"; p.Error = ""; p.Since = Jobs.Now(); p.In = p.Out = 0; }
                    Changed(); Log.Write("Link to " + p.Name + " up (" + (p.Encrypt ? "signed and encrypted" : "signed") + ")");
                    c.ReceiveTimeout = 60000; Ping();
                    var me = this; ThreadPool.QueueUserWorkItem(_ => { SendStatus(); SyncTo(p, me); });
                    while (!closed) { var f = Read(st); if (f == null) break; OnFrame(f); }
                    Close("the other station closed the link");
                }
                catch (Exception ex) { Close(ex.Message); }
            }
            public void Close(string why)
            {
                if (closed) return; closed = true;
                try { c.Close(); } catch { }
                // also when the link never came up (refused, wrong key, older CommsUnit), so the reason shows
                bool was; lock (p) { was = p.Sess == this; if (was || p.Sess == null) { p.Sess = null; p.State = "offline"; p.Error = why ?? ""; } }
                if (was) Log.Write("Link to " + p.Name + " closed: " + (why ?? "no reason given"));
                Changed(); if (was) ThreadPool.QueueUserWorkItem(_ => SendStatus());
            }
            // frame: 8-byte sequence | 1 flag (1 = encrypted) | [16-byte IV] | body | 32-byte HMAC over everything before it
            public void Send(Dictionary<string, object> msg)
            {
                if (closed) return;
                try
                {
                    // Numbered and written under one lock: frames sent from two threads at once must leave in number order,
                    // or the other station refuses the lower number as a replay and drops the link.
                    lock (sendLock) {
                    var body = Encoding.UTF8.GetBytes(Program.Json.Serialize(msg)); long seq = ++sendSeq;
                    var ms = new MemoryStream(); ms.Write(BitConverter.GetBytes(seq), 0, 8); ms.WriteByte((byte)(p.Encrypt ? 1 : 0));
                    if (p.Encrypt)
                        using (var aes = new System.Security.Cryptography.AesManaged { Key = enc, Mode = System.Security.Cryptography.CipherMode.CBC })
                        { aes.GenerateIV(); ms.Write(aes.IV, 0, 16); using (var e = aes.CreateEncryptor()) { var ct = e.TransformFinalBlock(body, 0, body.Length); ms.Write(ct, 0, ct.Length); } }
                    else ms.Write(body, 0, body.Length);
                    var head = ms.ToArray(); var m = Hmac(mac, head); var all = new byte[head.Length + 32]; Buffer.BlockCopy(head, 0, all, 0, head.Length); Buffer.BlockCopy(m, 0, all, head.Length, 32);
                    Write(st, all); p.Out++;
                    }
                }
                catch (Exception ex) { Close(ex.Message); }
            }
            void OnFrame(byte[] f)
            {
                if (f.Length < 41) throw new Exception("short frame");
                var head = new byte[f.Length - 32]; Buffer.BlockCopy(f, 0, head, 0, head.Length);
                var m = new byte[32]; Buffer.BlockCopy(f, head.Length, m, 0, 32);
                if (!Hmac(mac, head).SequenceEqual(m)) throw new Exception("a frame failed its signature check, so the link was closed");
                // Replays are refused with a 64-frame window, so a frame that arrives just after a later one (as 3.4 and older
                // can send them) is still taken once.
                long seq = BitConverter.ToInt64(head, 0);
                if (seq > recvSeq) { int sh = (int)Math.Min(64, seq - recvSeq); recvWin = sh >= 64 ? 0 : recvWin << sh; recvWin |= 1; recvSeq = seq; }
                else { long back = recvSeq - seq; if (back >= 64 || (recvWin & (1UL << (int)back)) != 0) throw new Exception("a replayed frame was refused"); recvWin |= 1UL << (int)back; }
                byte[] body;
                if (head[8] == 1)
                {
                    var iv = new byte[16]; Buffer.BlockCopy(head, 9, iv, 0, 16);
                    using (var aes = new System.Security.Cryptography.AesManaged { Key = enc, IV = iv, Mode = System.Security.Cryptography.CipherMode.CBC }) using (var d = aes.CreateDecryptor()) body = d.TransformFinalBlock(head, 25, head.Length - 25);
                }
                else { body = new byte[head.Length - 9]; Buffer.BlockCopy(head, 9, body, 0, body.Length); }
                p.In++;
                var msg = Program.Json.DeserializeObject(Encoding.UTF8.GetString(body)) as Dictionary<string, object>; if (msg == null) return;
                Receive(p, msg, this);
            }
            public void Ping() { if (closed) return; pingAt = Jobs.Now(); Send(new Dictionary<string, object> { { "t", "ping" }, { "at", pingAt } }); }
            public void Pong(long at) { p.Rtt = Jobs.Now() - at; Changed(); }
            public bool Closed { get { return closed; } }
        }

        // ---- what's shared, as a mesh
        static string ShareOf(Peer p, string what) { string v; return p.Share.TryGetValue(what, out v) ? v : what == "chat" ? "both" : null; }   // links paired before chat existed: chat on
        static bool Sends(Peer p, string what) { if (what == "status") return true; var v = ShareOf(p, what); return v == "both" || v == "send"; }
        static bool Takes(Peer p, string what) { if (what == "status") return true; var v = ShareOf(p, what); return v == "both" || v == "recv"; }
        const int MaxHops = 8;
        static bool Live(string k) { return k == "sbs" || k == "ais" || k == "isRel" || k == "isRelAck" || k == "msgVia" || k == "netReq" || k == "netResp" || k == "fileQ" || k == "fileInfo" || k == "fileGet" || k == "fileChunk" || k == "addrList" || k == "addrListR"; }   // objEdit and objLog are kept: an owner that was offline applies the change when it comes back   // isRel: objects resend on their own schedule, so no catch-up   // relayed as they come, not kept for catch-up
        static bool Chatty(string k) { return k == "chat" || k == "chatAck" || k == "objReq" || k == "objResp" || k == "objPub" || k == "form" || k == "formAck" || k == "formRead" || k == "formReply" || k == "hl" || k == "objEdit" || k == "objLog" || k == "tag"; }   // kept 7 days, so a station away for days still gets them
        static bool FirstTime(string id, string kind)
        {
            lock (seen) { if (seen.ContainsKey(id)) return false; seen[id] = Jobs.Now() + (Live(kind) ? 120000L : Chatty(kind) ? 8 * 86400000L : 3 * 3600000L); return true; }
        }
        // Something this station has (heard, measured or made) goes out to every link.
        static Dictionary<string, object> Originate(string kind, string share, string line, Dictionary<string, object> data, string key)
        {
            if (!on || Relaying) return null;
            var env = new Dictionary<string, object> { { "t", "item" }, { "k", kind }, { "s", share }, { "id", MyId + ":" + Jobs.Now().ToString("x") + ":" + Interlocked.Increment(ref seqN).ToString("x") },
                { "o", MyId }, { "on", MyName }, { "oc", Station.Call() ?? "" }, { "ts", Jobs.Now() }, { "h", 0 } };
            if (line != null) env["l"] = line; if (data != null) env["d"] = data;
            FirstTime(J(env, "id"), kind);
            if (key != null) Keep(env, key.EndsWith(":") ? key + J(env, "id") : key);
            Forward(null, env);
            if (kind != "status" && kind != "isRelAck") HostAct(true, kind, data != null ? (J(data, "what") ?? J(data, "name")) : null, null);
            return env;
        }
        // ---- what this station sends to the services host (or, on the host, receives): shown on the top-bar chip.
        static readonly object actGate = new object();
        static readonly Queue<DateTime> actTimes = new Queue<DateTime>();
        static DateTime actLastAt = DateTime.MinValue, actPublished = DateTime.MinValue; static string actLastWhat = "", actLastFrom = "", actResult = "", actResultErr = "";
        static int actRelayed;
        static string ActWhat(string kind, string what)
        {
            if (!string.IsNullOrEmpty(what) && (kind == "isRel" || kind == "objReq" || kind == "objPub")) return what;
            switch (kind) { case "aprs": return "APRS heard by radio"; case "wx": return "weather"; case "sbs": return "aircraft"; case "ais": return "ships"; case "chat": return "a chat message"; case "chatAck": return "a chat receipt"; case "netReq": return "map and weather data"; case "form": return "an ICS form"; case "tag": return "a shared tag"; case "fileGet": return "the FAA registry or Light List"; case "formAck": case "formRead": case "formReply": return "a form receipt"; case "isRel": return "an object for APRS-IS"; case "msg": return "an APRS message"; case "msgAck": return "an APRS message ack"; case "objEdit": return "an object change"; case "objLog": return "the object log"; case "hl": return "a highlight"; case "msgVia": return "an APRS message or ack to send"; case "objReq": return "an object request"; case "objResp": return "an object answer"; case "objPub": return "an official object"; case "nc": return "Net Control"; default: return kind; }
        }
        static void HostAct(bool sent, string kind, string what, string from)
        {
            string gw = GatewayId; if (string.IsNullOrEmpty(gw)) return;
            if (sent && gw == MyId) return;          // the host itself counts what arrives
            if (!sent && gw != MyId) return;
            var now = DateTime.UtcNow; bool pub;
            lock (actGate)
            {
                actTimes.Enqueue(now); while (actTimes.Count > 0 && (now - actTimes.Peek()).TotalMinutes > 10) actTimes.Dequeue();
                actLastAt = now; actLastWhat = ActWhat(kind, what); actLastFrom = from ?? "";
                pub = (now - actPublished).TotalMilliseconds >= 900; if (pub) actPublished = now;
            }
            if (pub) Events.Publish(new Dictionary<string, object> { { "type", "hostAct" }, { "dir", sent ? "out" : "in" } });
        }
        static void HostResult(string err) { lock (actGate) { actResult = err == null ? "ok" : "err"; actResultErr = err ?? ""; } Events.Publish(new Dictionary<string, object> { { "type", "hostAct" }, { "dir", "result" } }); }
        public static Dictionary<string, object> HostActState()
        {
            lock (actGate)
            {
                var now = DateTime.UtcNow; while (actTimes.Count > 0 && (now - actTimes.Peek()).TotalMinutes > 10) actTimes.Dequeue();
                return new Dictionary<string, object> { { "count10", actTimes.Count }, { "lastAt", actLastAt == DateTime.MinValue ? 0 : (long)(actLastAt - new DateTime(1970, 1, 1)).TotalMilliseconds }, { "lastWhat", actLastWhat }, { "lastFrom", actLastFrom }, { "result", actResult }, { "err", actResultErr }, { "relayed10", actRelayed } };
            }
        }
        static void Keep(Dictionary<string, object> env, string key)
        {
            var e = new Dictionary<string, object>(env); e["key"] = key;
            lock (store) { Dictionary<string, object> old; if (store.TryGetValue(key, out old) && L(old, "ts") > L(e, "ts")) return; store[key] = e; } storeDirty = true;
        }
        static void Forward(Peer from, Dictionary<string, object> env)
        {
            string share = J(env, "s") ?? "map";
            List<Peer> ps; lock (gate) ps = peers.Values.Where(x => x != from && x.Sess != null && Sends(x, share)).ToList();
            foreach (var q in ps) q.Sess.Send(env);
        }
        // When a link comes up, send everything recent; the other side drops what it already has. That's the catch-up.
        static void SyncTo(Peer p, Session s)
        {
            List<Dictionary<string, object>> l; lock (store) l = store.Values.OrderBy(x => L(x, "ts")).ToList();
            int n = 0;
            foreach (var e in l)
            {
                if (s.Closed) return;
                if (!Sends(p, J(e, "s") ?? "map")) continue;
                var env = new Dictionary<string, object>(e); env.Remove("key"); s.Send(env); n++;
            }
            if (n > 0) Log.Write("Link to " + p.Name + ": caught it up with " + n + " recent item" + (n == 1 ? "" : "s"));
        }
        static string KeyFor(string origin, string kind, string pkt)
        {
            int c = pkt.IndexOf(':'); string src = c > 0 ? pkt.Substring(0, pkt.IndexOf('>') > 0 ? pkt.IndexOf('>') : c) : pkt; string info = c >= 0 ? pkt.Substring(c + 1) : "";
            if (info.StartsWith(":")) return null;                                  // messages: no key, kept as they are (below)
            if (info.Length >= 11 && info[0] == ';') return "a:" + origin + ":obj:" + info.Substring(1, 9).TrimEnd();
            if (info.Length >= 4 && info[0] == ')') { int e = info.IndexOfAny(new[] { '!', '_' }, 1); if (e > 1) return "a:" + origin + ":obj:" + info.Substring(1, e - 1); }
            return "a:" + origin + ":" + src;
        }
        static readonly System.Text.RegularExpressions.Regex RfLine = new System.Text.RegularExpressions.Regex(@"^\[0(L|\.\d+)?\]\s+(\S+>\S+?:.*)$");
        public static void OnRf(string text)
        {
            if (!on) return;
            var m = RfLine.Match(text); if (!m.Success) return;
            string pkt = m.Groups[2].Value.TrimEnd(); int c = pkt.IndexOf(':'); string info = c >= 0 ? pkt.Substring(c + 1) : "";
            bool msg = info.StartsWith(":");
            Originate("aprs", msg ? "msgs" : "map", pkt, null, msg ? "m:" + MyId + ":" + Jobs.Now().ToString("x") + ":" + Interlocked.Increment(ref seqN).ToString("x") : KeyFor(MyId, "aprs", pkt));
        }
        public static void OnSbs(string line) { if (on && !Relaying) Originate("sbs", "map", line, null, null); }
        public static void OnAis(string line) { if (on && !Relaying) Originate("ais", "map", line, null, null); }
        // A test hook (fake devices only): treat a line as heard by this station's radio.
        public static void TestRf(string text) { if (!Devices.Fake) return; var m = RfLine.Match(text); if (m.Success) RfCache.Add(m.Groups[2].Value.TrimEnd(), Jobs.Now()); OnRf(text); }

        // ---- station status
        static void SendStatus()
        {
            try { AprsIs.RefreshLinkFilter(); } catch { }
            if (!on) return; lastStatus = Jobs.Now();
            var pos = Station.Pos(); List<string> links; lock (gate) links = peers.Values.Where(x => x.Sess != null).Select(x => x.Id).ToList();
            var kt = KissTnc.Current;
            var d = new Dictionary<string, object> {
                { "call", Station.Call() ?? "" }, { "name", MyName }, { "ver", Assembly.GetExecutingAssembly().GetName().Version.ToString(3) },
                { "lat", pos != null ? pos["lat"] : null }, { "lon", pos != null ? pos["lon"] : null },
                { "tnc", Jobs.TncRunning || kt != null }, { "tncType", KissTnc.Enabled ? "KISS TNC" : "Dire Wolf" }, { "radios", Connections.List().Count },
                { "internet", latency >= 0 }, { "latency", latency >= 0 ? (object)Math.Round(latency) : null }, { "aprsis", AprsIs.State }, { "links", links },
                { "aircraft", Adsb.On }, { "ships", Ais.Source != "off" }, { "wx", Tempest.On }, { "signedOff", SignedOffAt },
                { "gw", IsGateway }, { "gwDecline", GwDeclined },
                { "nc", IsNc }, { "ncTerm", ncTerm }, { "ncSince", ncSince }, { "bk", on && iAmBk }, { "bkDecline", Settings.Get("bkDecline") == "true" },
                { "objCall", IsNc ? (Settings.Get("ncObjCall") ?? "") : "" }, { "myObjCall", ObjectCall() ?? "" },
                { "hostSelf", HostSelf }, { "hostOk", hostOk }, { "hostCheck", hostCheck }, { "hostPick", IsNc ? (Settings.Get("hostPick") ?? "") : "" } };
            Originate("status", "status", null, d, "s:" + MyId);
        }
        static Dictionary<string, object> Status(Dictionary<string, object> env, Dictionary<string, object> d, string via, int hops)
        {
            var s = new Dictionary<string, object>(d); s["id"] = J(env, "o"); s["heard"] = L(env, "ts"); s["via"] = via; s["hops"] = hops; return s;
        }

        // ---- receiving
        static void Receive(Peer p, Dictionary<string, object> msg, Session s)
        {
            string t = J(msg, "t");
            switch (t)
            {
                case "ping": s.Send(new Dictionary<string, object> { { "t", "pong" }, { "at", msg.ContainsKey("at") ? msg["at"] : 0 } }); return;
                case "pong": long at; if (long.TryParse(J(msg, "at"), out at)) s.Pong(at); return;
                case "item": break;
                default: return;
            }
            string id = J(msg, "id"), kind = J(msg, "k") ?? "", share = J(msg, "s") ?? "map", origin = J(msg, "o") ?? "";
            if (id == null || origin == MyId) return;
            if (!FirstTime(id, kind)) return;                                      // seen it already: a relayed copy
            int hops; int.TryParse(J(msg, "h"), out hops); hops++; if (hops > MaxHops) return;
            if (!Takes(p, share)) return;
            msg["h"] = hops;
            if (kind != "status") HostAct(false, kind, null, NameOf(origin));
            Deliver(p, msg, kind, origin);
            if (kind == "is") { string l = J(msg, "l") ?? ""; int gt = l.IndexOf('>'), cc = l.IndexOf(':'); bool im = cc >= 0 && l.Substring(cc + 1).StartsWith(":"); Keep(msg, im ? "im:" + id : "i:" + (gt > 0 ? l.Substring(0, gt) : id)); }
            else if (!Live(kind) && kind != "aprs") Keep(msg, kind == "objEdit" ? "oe:" + id : kind == "objLog" ? "ol:" + id : kind == "hl" ? "hl:" + HlKey(msg) : kind == "tag" ? "tg:" + TagKey(msg) : kind == "status" ? "s:" + origin : kind == "wx" ? "w:" + origin : kind == "chat" ? "c:" + id : kind == "chatAck" ? "k:" + id : kind == "objReq" ? "q:" + id : kind == "objResp" ? "r:" + id : kind == "objPub" ? "p:" + J(msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null, "name") : "x:" + id);
            if (kind == "aprs") { string l = J(msg, "l") ?? ""; int c = l.IndexOf(':'); bool m = c >= 0 && l.Substring(c + 1).StartsWith(":"); Keep(msg, m ? "m:" + id : KeyFor(origin, kind, l)); }
            Forward(p, msg);
        }
        static void Deliver(Peer p, Dictionary<string, object> msg, string kind, string origin)
        {
            string l = J(msg, "l");
            switch (kind)
            {
                case "aprs": case "wx":
                    if (string.IsNullOrEmpty(l)) return;
                    { var hm = RfLine.Match(l); History.Aprs(hm.Success ? hm.Groups[2].Value.TrimEnd() : l, L(msg, "ts")); }
                    Events.Publish(new Dictionary<string, object> { { "type", "link" }, { "line", l }, { "ts", L(msg, "ts") }, { "via", J(msg, "on") ?? "" }, { "vid", origin }, { "hops", msg["h"] } }, true);
                    return;
                case "is":
                    if (string.IsNullOrEmpty(l)) return;
                    History.Aprs(l, L(msg, "ts"));
                    Events.Publish(new Dictionary<string, object> { { "type", "link" }, { "line", l }, { "ts", L(msg, "ts") }, { "via", J(msg, "on") ?? "" }, { "vid", origin }, { "src", "is" } }, true);
                    return;
                case "chat": OnChat(msg, origin); return;
                case "nc": OnNc(msg, origin); return;
                case "objReq": OnObjReq(msg, origin); return;
                case "objResp": OnObjResp(msg); return;
                case "objPub": { var pd = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (pd != null) ApplyPub(pd); return; }
                case "chatAck": OnChatAck(msg); return;
                case "isRel": OnIsRel(msg, origin); return;
                case "netReq": OnNetReq(msg, origin); return;
                case "form": OnForm(msg, origin); return;
                case "tag": OnTag(msg, origin); return;
                case "fileQ": OnFileQ(msg, origin); return;
                case "fileInfo": OnFileInfo(msg, origin); return;
                case "fileGet": OnFileGet(msg, origin); return;
                case "fileChunk": OnFileChunk(msg); return;
                case "addrList": OnAddrList(msg, origin); return;
                case "addrListR": OnAddrListR(msg); return;
                case "formAck": case "formRead": case "formReply": OnFormReceipt(msg, kind); return;
                case "netResp": OnNetResp(msg); return;
                case "isRelAck": OnIsRelAck(msg); return;
                case "msgVia": OnMsgVia(msg, origin); return;
                case "objEdit": OnObjEdit(msg, origin); return;
                case "hl": { var hd = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var he = hd != null && hd.ContainsKey("entry") ? hd["entry"] as Dictionary<string, object> : null; if (he != null) Highlights.Store(he, true); return; }
                case "objLog": { var ld = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var le = ld != null && ld.ContainsKey("entry") ? ld["entry"] as Dictionary<string, object> : null; if (le != null) ObjLog.Store(le); return; }
                case "sbs": if (l != null) { Relaying = true; try { Adsb.Sbs(l); } finally { Relaying = false; } } return;
                case "ais": if (l != null) { Relaying = true; try { Ais.Line(l); } finally { Relaying = false; } } return;
                case "status":
                    var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null) return;
                    lock (stations) stations[origin] = Status(msg, d, p.Name, Convert.ToInt32(msg["h"]));
                    Changed(); ThreadPool.QueueUserWorkItem(_ => { Elect(); ElectNc(); }); return;
            }
        }
        // Recent items for the map when the window opens (linked stations' radio traffic).
        // Callsigns of the other linked stations (for the services host's APRS-IS filter: messages addressed to them).
        public static List<string> LinkedCalls()
        {
            var l = new List<string>(); if (!on) return l;
            lock (stations) foreach (var kv in stations) { if (kv.Key == MyId) continue; string c = (J(kv.Value, "call") ?? "").Trim().ToUpperInvariant(); if (c.Length > 0 && License.LooksAmateur(License.Base(c)) && !l.Contains(c)) l.Add(c); }
            return l;
        }
        public static List<Dictionary<string, object>> Recent()
        {
            List<Dictionary<string, object>> l; lock (store) l = store.Values.Where(x => (J(x, "k") == "aprs" || J(x, "k") == "wx" || J(x, "k") == "is") && J(x, "o") != MyId).OrderBy(x => L(x, "ts")).ToList();
            return l.Select(x => new Dictionary<string, object> { { "line", J(x, "l") }, { "ts", L(x, "ts") }, { "via", J(x, "on") ?? "" }, { "vid", J(x, "o") ?? "" }, { "src", J(x, "k") == "is" ? "is" : "rf" } }).ToList();
        }
        // ---- the link graph, from the link lists each station shares
        static Dictionary<string, HashSet<string>> Graph()
        {
            var g = new Dictionary<string, HashSet<string>>();
            Action<string, string> edge = (a, b) => { if (!g.ContainsKey(a)) g[a] = new HashSet<string>(); if (!g.ContainsKey(b)) g[b] = new HashSet<string>(); g[a].Add(b); g[b].Add(a); };
            lock (gate) foreach (var q in peers.Values) if (q.Sess != null) edge(MyId, q.Id);
            lock (stations) foreach (var st in stations.Values)
            {
                var ls = st.ContainsKey("links") ? st["links"] as System.Collections.IEnumerable : null; if (ls == null) continue;
                if (Jobs.Now() - L(st, "heard") > 120000) continue;               // stale: its links may be gone
                foreach (var x in ls) edge(J(st, "id"), Convert.ToString(x));
            }
            return g;
        }
        static Dictionary<string, int> Bfs(Dictionary<string, HashSet<string>> g, string from)
        {
            var dist = new Dictionary<string, int> { { from, 0 } }; var qq = new Queue<string>(); qq.Enqueue(from);
            while (qq.Count > 0) { var a = qq.Dequeue(); HashSet<string> ns; if (!g.TryGetValue(a, out ns)) continue; foreach (var b in ns) if (!dist.ContainsKey(b)) { dist[b] = dist[a] + 1; qq.Enqueue(b); } }
            return dist;
        }
        static Dictionary<string, int> Hops() { return Bfs(Graph(), MyId); }
        static string NameOf(string id) { if (id == MyId) return MyName; Dictionary<string, object> st; lock (stations) stations.TryGetValue(id ?? "", out st); return st != null ? (J(st, "name") ?? J(st, "call") ?? "another CommsUnit") : "another CommsUnit"; }

        // ---- Services host: the station that hosts everything shared between CommsUnits (today: APRS-IS). Chosen
        // automatically (above) unless a station volunteers ("Host services here") or Net Control assigns one; Net
        // Control's choice wins. A chosen station must pass its own checks, rechecked every minute: internet works, an
        // APRS-IS login works, and it can reach every linked CommsUnit. If a check fails, the automatic choice takes over.
        public static bool HostSelf { get { return Settings.Get("hostSelf") == "true"; } }
        static volatile bool hostOk; static volatile string hostCheck = ""; static long hostCheckedAt; static List<Dictionary<string, object>> hostChecks = new List<Dictionary<string, object>>();
        static string lastHostFail = "";
        static void CheckHost()
        {
            var cs = new List<Dictionary<string, object>>(); Action<string, bool, string> add = (what, ok, detail) => cs.Add(new Dictionary<string, object> { { "what", what }, { "ok", ok }, { "detail", detail } });
            add("Internet", latency >= 0, latency >= 0 ? Math.Round(latency) + " ms to the APRS-IS servers" : "can't reach the internet");
            string srv; string err = AprsIs.TestLogin(out srv);
            add("APRS-IS login", err == null, err == null ? "logged in to " + srv : err);
            var g = Graph(); var reach = Bfs(g, MyId); int fresh = 0, missing = 0;
            lock (stations) foreach (var st in stations.Values) { if (!Fresh(st, 90000)) continue; fresh++; if (!reach.ContainsKey(J(st, "id"))) missing++; }
            add("Reaches every station", fresh > 0 && missing == 0, fresh == 0 ? "no linked CommsUnits heard from" : missing == 0 ? "all " + fresh + " linked CommsUnit" + (fresh == 1 ? "" : "s") : missing + " of " + fresh + " can't be reached");
            add("Location", Station.Pos() != null, Station.Pos() != null ? "set" : "set the station's location (APRS-IS sends the traffic around it)");
            hostChecks = cs; hostOk = cs.All(c => (bool)c["ok"]); hostCheckedAt = Jobs.Now();
            hostCheck = hostOk ? "" : string.Join("; ", cs.Where(c => !(bool)c["ok"]).Select(c => c["what"] + ": " + c["detail"]));
        }
        // The station chosen to host, if any: Net Control's pick, else a volunteer (the best-placed one if several).
        static string ChosenHost(out string by)
        {
            by = "";
            string ncPick = null;
            if (IsNc) ncPick = Settings.Get("hostPick");
            else if (NcId != null) { Dictionary<string, object> st; lock (stations) stations.TryGetValue(NcId, out st); if (st != null) ncPick = J(st, "hostPick"); }
            if (!string.IsNullOrEmpty(ncPick)) { by = "nc"; return ncPick; }
            var vols = new List<string>(); if (HostSelf) vols.Add(MyId);
            lock (stations) foreach (var st in stations.Values) if (J(st, "hostSelf") == "True" && Fresh(st, 90000)) vols.Add(J(st, "id"));
            if (vols.Count == 0) return null;
            by = "self"; return vols.OrderBy(v => HostPasses(v) ? 0 : 1).ThenBy(v => v, StringComparer.Ordinal).First();   // a volunteer that passes its checks first
        }
        static bool HostPasses(string id)
        {
            if (id == MyId) return hostOk && !GwDeclined;
            Dictionary<string, object> st; lock (stations) stations.TryGetValue(id, out st);
            return st != null && Fresh(st, 90000) && J(st, "hostOk") == "True" && J(st, "gwDecline") != "True" && Hops().ContainsKey(id);
        }
        public static void SetHostSelf(bool on) { Settings.Set("hostSelf", on ? "true" : "false"); if (on) Settings.Set("gwDecline", "false"); if (on) ThreadPool.QueueUserWorkItem(_ => { CheckHost(); SendStatus(); Elect(); Changed(); }); else { SendStatus(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1500); Elect(); Changed(); }); } }
        public static void SetHostPick(string id)
        {
            if (!IsNc) throw new Exception("Only Net Control assigns the services host.");
            Settings.Set("hostPick", id ?? ""); SendStatus(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1500); Elect(); Changed(); });
        }

        // ---- APRS-IS gateway: exactly one station takes in APRS-IS and shares it with the mesh.
        // Every station runs the same election from the same shared status: lowest latency to the internet (within 20%
        // counts as a tie), then fewest hops to every other CommsUnit, then station ID. A sitting gateway stays until it
        // goes away, declines, or another station has been clearly better for 5 minutes.
        public static volatile string GatewayId, HostChosen, HostChosenBy;
        static volatile bool iAmGw; static long betterSince, onSince; static readonly object electGate = new object();
        public static bool IsGateway { get { return on && iAmGw; } }
        public static bool GwDeclined { get { return Settings.Get("gwDecline") == "true"; } }
        public static volatile bool GwAlone;                                   // declined, and no other station can do it
        class Cand { public string Id; public double Lat; public int HopSum; public bool Claims; }
        static void Elect()
        {
            lock (electGate)
            {
                long now = Jobs.Now();
                bool anyLink; lock (gate) anyLink = peers.Values.Any(x => x.Sess != null);
                if (!on || !anyLink) { GatewayId = null; GwAlone = false; if (iAmGw) StepDown(null, "no linked stations"); return; }
                if (now - onSince < 45000) return;                                // let every station's status arrive first
                var g = Graph(); var reach = Bfs(g, MyId); var cands = new List<Cand>();
                Func<string, int> hopSum = id => Bfs(g, id).Values.Sum();
                if (latency >= 0 && Station.Pos() != null && !GwDeclined) cands.Add(new Cand { Id = MyId, Lat = latency, HopSum = hopSum(MyId), Claims = iAmGw });
                lock (stations) foreach (var st in stations.Values)
                {
                    string id = J(st, "id"); if (id == null || L(st, "signedOff") > 0 || !reach.ContainsKey(id) || now - L(st, "heard") > 90000) continue;
                    object lo; if (J(st, "internet") != "True" || !st.TryGetValue("latency", out lo) || lo == null || J(st, "lat") == null || J(st, "gwDecline") == "True") continue;
                    double lt = Convert.ToDouble(lo, System.Globalization.CultureInfo.InvariantCulture);
                    cands.Add(new Cand { Id = id, Lat = lt, HopSum = 0, Claims = J(st, "gw") == "True" });
                }
                foreach (var c in cands) if (c.Id != MyId) c.HopSum = hopSum(c.Id);
                var ranked = Rank(cands);
                var claims = ranked.Where(c => c.Claims).ToList();
                string cur = claims.Count > 0 ? claims[0].Id : ranked.Count > 0 ? ranked[0].Id : null;
                string by, chosen = ChosenHost(out by); HostChosen = chosen; HostChosenBy = by;
                if (chosen != null)
                {
                    if (HostPasses(chosen)) { cur = chosen; betterSince = 0; lastHostFail = ""; }
                    else if (chosen == MyId && lastHostFail != hostCheck && hostCheckedAt > 0)
                    {
                        lastHostFail = hostCheck;
                        Events.Publish(new Dictionary<string, object> { { "type", "gateway" }, { "state", "hostFailed" }, { "why", hostCheck } });
                    }
                }
                if (iAmGw && cur == MyId && ranked.Count > 0 && ranked[0].Id != MyId && cur != chosen)
                {
                    var me = ranked.First(c => c.Id == MyId); var best = ranked[0];
                    if (best.Lat < me.Lat * 0.8 || best.HopSum < me.HopSum) { if (betterSince == 0) betterSince = now; else if (now - betterSince > 300000) { cur = best.Id; betterSince = 0; } }
                    else betterSince = 0;
                }
                else betterSince = 0;
                GatewayId = cur;
                GwAlone = GwDeclined && cur == null && latency >= 0;
                if (cur == MyId && !iAmGw) Become();
                else if (cur != MyId && iAmGw) StepDown(cur, cur == null ? "no station can be the gateway" : NameOf(cur) + " is better placed");
            }
        }
        static List<Cand> Rank(List<Cand> l)
        {
            if (l.Count == 0) return l;
            double l0 = l.Min(c => c.Lat), band = l0 * 1.2 + 2;
            return l.Where(c => c.Lat <= band).OrderBy(c => c.HopSum).ThenBy(c => c.Id, StringComparer.Ordinal)
                .Concat(l.Where(c => c.Lat > band).OrderBy(c => c.Lat).ThenBy(c => c.HopSum).ThenBy(c => c.Id, StringComparer.Ordinal)).ToList();
        }
        static void Become()
        {
            iAmGw = true; var pos = Station.Pos();
            if (pos != null) AprsIs.HoldForGateway(true, Station.Call() ?? "", Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]));
            Log.Write("Links: this station is now the APRS-IS gateway for the linked CommsUnits");
            Events.Publish(new Dictionary<string, object> { { "type", "gateway" }, { "state", "elected" } });
            ThreadPool.QueueUserWorkItem(_ => SendStatus()); Changed();
        }
        static void StepDown(string to, string why)
        {
            iAmGw = false; AprsIs.HoldForGateway(false, null, 0, 0);
            Log.Write("Links: no longer the APRS-IS gateway (" + why + ")");
            Events.Publish(new Dictionary<string, object> { { "type", "gateway" }, { "state", "stepped" }, { "to", to == null ? "" : NameOf(to) }, { "why", why ?? "" } });
            ThreadPool.QueueUserWorkItem(_ => SendStatus()); Changed();
        }
        public static void SetDecline(bool d)
        {
            Settings.Set("gwDecline", d ? "true" : "false");
            if (d && iAmGw) StepDown(null, "declined here");
            SendStatus(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1500); Elect(); Changed(); });
        }
        // What this station's APRS-IS connection receives goes to the mesh, if it's the gateway. Messages stay out.
        public static void OnIs(string line)
        {
            if (!IsGateway || string.IsNullOrEmpty(line) || line[0] == '#') return;
            int c = line.IndexOf(':'), gt = line.IndexOf('>'); if (c < 0 || gt < 0) return;
            // APRS messages go only to the linked station they're addressed to (it shows and acks them); others ride along as map data.
            if (line.Substring(c + 1).StartsWith(":"))
            {
                string info = line.Substring(c + 1); if (info.Length < 11) return;
                string to = info.Substring(1, 9).Trim().ToUpperInvariant(); if (!LinkedCalls().Contains(to)) return;
                Originate("is", "msgs", line, null, "im:" + MyId + ":" + Jobs.Now().ToString("x") + ":" + Interlocked.Increment(ref seqN).ToString("x"));
                return;
            }
            Originate("is", "map", line, null, "i:" + line.Substring(0, gt));
        }

        // ---- Net Control: any CommsUnit can claim it while nobody holds it; after that it changes hands only by a request
        // and a confirmed release. A backup is elected automatically and takes over if Net Control can't be reached for
        // 2 minutes (then a new backup is elected). Every claim carries a term: a takeover or handoff starts a new term, so a
        // Net Control that comes back after a takeover sees the newer term and steps aside instead of taking it back.
        static volatile bool iAmNc, iAmBk;
        // Net Control is remembered across a restart (a newer claim elsewhere still wins).
        static void SaveNc() { Settings.Set("ncHeld", iAmNc ? ncTerm + "|" + ncSince : ""); }
        public static void RestoreNc() { var v = Settings.Get("ncHeld") ?? ""; var p = v.Split('|'); long t, si; if (p.Length == 2 && long.TryParse(p[0], out t) && long.TryParse(p[1], out si)) { iAmNc = true; ncTerm = t; ncSince = si; NcId = MyId; } }
        static long ncSince, ncTerm; static volatile string pendingReq, myReqTo;
        public static volatile string NcId, BkId;
        static readonly object ncGate = new object();
        public static bool IsNc { get { return on && iAmNc; } }
        static bool Fresh(Dictionary<string, object> st, long ms) { return Jobs.Now() - L(st, "heard") < ms; }
        static void NcNotice(string state, Dictionary<string, object> more)
        {
            var ev = new Dictionary<string, object> { { "type", "nc" }, { "state", state } }; if (more != null) foreach (var kv in more) ev[kv.Key] = kv.Value;
            Events.Publish(ev);
        }
        static long MaxTerm() { long m = ncTerm; lock (stations) foreach (var st in stations.Values) m = Math.Max(m, L(st, "ncTerm")); return m; }
        static void ElectNc()
        {
            if (!on) return;
            lock (ncGate)
            {
                long now = Jobs.Now(); if (now - onSince < 45000) return;      // let every station's status arrive first
                var g = Graph(); var reach = Bfs(g, MyId);
                List<Dictionary<string, object>> all; lock (stations) all = stations.Values.ToList();
                // who holds Net Control: the newest term, then the earliest claim, then station ID
                var claims = all.Where(st => J(st, "nc") == "True" && Fresh(st, 120000) && reach.ContainsKey(J(st, "id")))
                    .Select(st => new { Id = J(st, "id"), Term = L(st, "ncTerm"), Since = L(st, "ncSince") }).ToList();
                if (iAmNc) claims.Add(new { Id = MyId, Term = ncTerm, Since = ncSince });
                var best = claims.OrderByDescending(c => c.Term).ThenBy(c => c.Since).ThenBy(c => c.Id, StringComparer.Ordinal).FirstOrDefault();
                if (iAmNc && best != null && best.Id != MyId)
                {
                    iAmNc = false; pendingReq = null; SaveNc();
                    bool took = best.Term > ncTerm;
                    Log.Write("Links: " + NameOf(best.Id) + " holds Net Control" + (took ? " (it took over while this station couldn't be reached)" : ""));
                    NcNotice(took ? "takenOver" : "yielded", new Dictionary<string, object> { { "by", NameOf(best.Id) } });
                    ThreadPool.QueueUserWorkItem(_ => SendStatus());
                }
                string oldNc = NcId; NcId = best != null ? best.Id : null;
                // the backup takes over when Net Control has been out of reach for 2 minutes
                if (NcId == null && iAmBk)
                {
                    var gone = all.Where(st => J(st, "nc") == "True" && L(st, "ncTerm") >= MaxTerm() && !Fresh(st, 120000)).OrderByDescending(st => L(st, "heard")).FirstOrDefault();
                    if (gone != null)   // only when Net Control went quiet; not when it handed off or stepped down
                    {
                        string was = J(gone, "name") ?? "Net Control"; Settings.Set("ncObjCall", J(gone, "objCall") ?? "");   // keep its callsign choice
                        iAmBk = false; iAmNc = true; ncTerm = MaxTerm() + 1; ncSince = now; NcId = MyId; SaveNc();
                        Log.Write("Links: took over Net Control from " + was + " (not reachable for 2 minutes)");
                        NcNotice("tookOver", new Dictionary<string, object> { { "from", was } });
                        ThreadPool.QueueUserWorkItem(_ => SendStatus());
                    }
                }
                if (NcId != oldNc) { Changed(); if (NcId != null) ThreadPool.QueueUserWorkItem(_ => ResendPending()); }
                // the backup: elected while there's a Net Control; it stays until it goes away or declines
                if (NcId == null) { BkId = iAmBk ? MyId : null; return; }
                Func<string, int> hopSum = id => Bfs(g, id).Values.Sum();
                var cands = new List<Tuple<string, int, double, bool>>();   // id, hop sum, latency (or big), claims
                if (NcId != MyId && Settings.Get("bkDecline") != "true") cands.Add(Tuple.Create(MyId, hopSum(MyId), latency >= 0 ? latency : 1e9, iAmBk));
                foreach (var st in all)
                {
                    string id = J(st, "id"); if (id == null || L(st, "signedOff") > 0 || id == NcId || !reach.ContainsKey(id) || !Fresh(st, 90000) || J(st, "bkDecline") == "True") continue;
                    object lo; double lt = st.TryGetValue("latency", out lo) && lo != null ? Convert.ToDouble(lo, System.Globalization.CultureInfo.InvariantCulture) : 1e9;
                    cands.Add(Tuple.Create(id, hopSum(id), lt, J(st, "bk") == "True"));
                }
                var ranked = cands.OrderBy(c => c.Item2).ThenBy(c => c.Item3 >= 1e9 ? 1 : 0).ThenBy(c => c.Item3).ThenBy(c => c.Item1, StringComparer.Ordinal).ToList();
                var bclaim = ranked.FirstOrDefault(c => c.Item4);
                string bk = bclaim != null ? bclaim.Item1 : ranked.Count > 0 ? ranked[0].Item1 : null;
                if (bk == MyId && !iAmBk) { iAmBk = true; Log.Write("Links: this station is now the Backup Net Control"); NcNotice("backup", null); ThreadPool.QueueUserWorkItem(_ => SendStatus()); }
                else if (bk != MyId && iAmBk) { iAmBk = false; ThreadPool.QueueUserWorkItem(_ => SendStatus()); }
                if (BkId != bk) { BkId = bk; Changed(); }
            }
        }
        // ---- Net Control actions (from this station's operator)
        public static void NcAction(string act, string note)
        {
            if (!on) throw new Exception("Turn on linking first (Configuration, Connections).");
            lock (ncGate)
            {
                switch (act)
                {
                    case "become":
                        if (NcId != null && NcId != MyId) throw new Exception(NameOf(NcId) + " holds Net Control. Use Request Net Control.");
                        iAmNc = true; iAmBk = false; ncTerm = MaxTerm() + 1; ncSince = Jobs.Now(); NcId = MyId; SaveNc();
                        Log.Write("Links: this station is now Net Control");
                        NcNotice("became", null); break;
                    case "request":
                        if (NcId == null || NcId == MyId) throw new Exception("Nobody else holds Net Control.");
                        myReqTo = NcId;
                        Originate("nc", "status", null, new Dictionary<string, object> { { "op", "req" }, { "to", NcId }, { "name", MyName } }, null);
                        NcNotice("requested", new Dictionary<string, object> { { "to", NameOf(NcId) } }); break;
                    case "release":
                        if (!iAmNc) throw new Exception("This station isn't Net Control.");
                        if (pendingReq == null) throw new Exception("No station has asked for Net Control.");
                        string to = pendingReq; pendingReq = null; iAmNc = false; NcId = to; SaveNc();
                        Originate("nc", "status", null, new Dictionary<string, object> { { "op", "give" }, { "to", to }, { "term", ncTerm + 1 }, { "call", Settings.Get("ncObjCall") ?? "" } }, null);
                        Log.Write("Links: handed Net Control to " + NameOf(to));
                        NcNotice("released", new Dictionary<string, object> { { "to", NameOf(to) } }); break;
                    case "keep":
                        if (!iAmNc || pendingReq == null) return;
                        Originate("nc", "status", null, new Dictionary<string, object> { { "op", "deny" }, { "to", pendingReq }, { "name", MyName } }, null);
                        pendingReq = null; break;
                    case "stepDown":
                        if (!iAmNc) return; iAmNc = false; NcId = null; pendingReq = null; SaveNc();
                        Log.Write("Links: this station stopped being Net Control"); NcNotice("steppedDown", null); break;
                    case "bkDecline": Settings.Set("bkDecline", note == "true" ? "true" : "false"); if (note == "true" && iAmBk) iAmBk = false; break;
                    default: throw new Exception("Unknown Net Control action.");
                }
            }
            SendStatus(); Changed(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1200); ElectNc(); Changed(); });
        }
        static void OnNc(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            switch (J(d, "op"))
            {
                case "req": if (!iAmNc) return; pendingReq = origin; NcNotice("request", new Dictionary<string, object> { { "from", J(d, "name") ?? NameOf(origin) } }); Changed(); return;
                case "give":
                    lock (ncGate) { iAmNc = true; iAmBk = false; ncTerm = Math.Max(MaxTerm(), L(d, "term")); ncSince = Jobs.Now(); NcId = MyId; myReqTo = null; SaveNc(); Settings.Set("ncObjCall", J(d, "call") ?? ""); }   // the callsign carries over
                    Log.Write("Links: Net Control handed to this station by " + NameOf(origin));
                    NcNotice("given", new Dictionary<string, object> { { "from", NameOf(origin) } }); SendStatus(); Changed(); return;
                case "deny": myReqTo = null; NcNotice("denied", new Dictionary<string, object> { { "by", J(d, "name") ?? NameOf(origin) } }); return;
            }
        }
        // The callsign objects go out under: Net Control's choice, else this station's own choice, else the object's own.
        public static string ObjectCall()
        {
            string nc = null;
            if (NcId == MyId && iAmNc) nc = Settings.Get("ncObjCall");
            else if (NcId != null) { Dictionary<string, object> st; lock (stations) stations.TryGetValue(NcId, out st); if (st != null) nc = J(st, "objCall"); }
            if (!string.IsNullOrEmpty(nc)) return nc.ToUpperInvariant();
            var own = Settings.Get("objCall"); return string.IsNullOrEmpty(own) ? null : own.ToUpperInvariant();
        }
        static string ObjectCallSource() { string nc = null; if (NcId == MyId && iAmNc) nc = Settings.Get("ncObjCall"); else if (NcId != null) { Dictionary<string, object> st; lock (stations) stations.TryGetValue(NcId, out st); if (st != null) nc = J(st, "objCall"); } return !string.IsNullOrEmpty(nc) ? "nc" : !string.IsNullOrEmpty(Settings.Get("objCall")) ? "own" : ""; }
        public static void SetObjectCall(string which, string call)
        {
            call = (call ?? "").Trim().ToUpperInvariant();
            if (call.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(call, @"^[A-Z0-9]{1,6}(-\d{1,2})?$")) throw new Exception("That doesn't look like a callsign (for example KC7Z or KC7Z-3).");
            if (call.Length > 0 && !License.LooksAmateur(call)) throw new Exception(call + " isn't an amateur callsign.");
            if (which == "nc") { if (!iAmNc) throw new Exception("Only Net Control sets the callsign for every station."); Settings.Set("ncObjCall", call); }
            else Settings.Set("objCall", call);
            SendStatus(); Changed();
            if (which == "nc") Events.Publish(new Dictionary<string, object> { { "type", "nc" }, { "state", "call" }, { "call", call } });
        }

        // ---- objects through Net Control (3.3). While there's a Net Control, an object made at another station goes to it
        // as a request. Net Control decides per station: publish automatically, or wait for its approval (a pop-up on its
        // map with Approve and Deny; a denial goes back with a note for correction). Net Control publishes by its own
        // settings: by radio, to APRS-IS (through the services host), both, or only on the shared map; and which station
        // transmits it on the air. The published object is the official version on every map.
        static readonly object objGate = new object(); static List<Dictionary<string, object>> objReqs;
        static string ObjReqPath { get { return Path.Combine(Program.AppDataDir, "object-requests.json"); } }
        static List<Dictionary<string, object>> Reqs()
        {
            lock (objGate)
            {
                if (objReqs != null) return objReqs; objReqs = new List<Dictionary<string, object>>();
                try { if (File.Exists(ObjReqPath)) { var arr = Program.Json.DeserializeObject(File.ReadAllText(ObjReqPath)) as System.Collections.IEnumerable; if (arr != null) foreach (var x in arr) { var d = x as Dictionary<string, object>; if (d != null) objReqs.Add(d); } } } catch { }
                return objReqs;
            }
        }
        static void SaveReqs() { lock (objGate) { try { var now = Jobs.Now(); objReqs.RemoveAll(x => now - L(x, "ts") > 7 * 86400000L); File.WriteAllText(ObjReqPath, Program.Json.Serialize(objReqs)); } catch { } } }
        static void ReqEvent() { Events.Publish(new Dictionary<string, object> { { "type", "objReq" } }); }
        public static bool CanRelayIs { get { if (!on || IsGateway) return false; string gw = GatewayId; return !string.IsNullOrEmpty(gw) && gw != MyId && Hops().ContainsKey(gw); } }
        public static bool ObjectsGoToNc { get { return on && NcId != null && NcId != MyId && !IsNc; } }
        public static bool NcPublishes { get { bool linked; lock (gate) linked = peers.Values.Any(x => x.Sess != null); return IsNc && linked; } }
        static Dictionary<string, object> ObjOf(Dictionary<string, object> o)
        {
            var keys = new[] { "name", "oldName", "lat", "lon", "sym", "comment", "path", "every", "via" }; var d = new Dictionary<string, object>();
            foreach (var k in keys) if (o.ContainsKey(k)) d[k] = o[k];
            string n = (J(d, "name") ?? "").Trim(); if (n.Length == 0 || n.Length > 9) throw new Exception("Give the object a name of 1 to 9 letters, numbers or symbols.");
            d["name"] = n; return d;
        }
        // From this station's object window, while another station is Net Control.
        public static Dictionary<string, object> RequestObject(Dictionary<string, object> o, bool kill)
        {
            var obj = ObjOf(o); string id = MyId + ":r" + Jobs.Now().ToString("x");
            var req = new Dictionary<string, object> { { "id", id }, { "dir", "out" }, { "name", J(obj, "name") }, { "obj", obj }, { "kill", kill }, { "state", "pending" }, { "ts", Jobs.Now() }, { "to", NcId }, { "toName", NameOf(NcId) } };
            lock (objGate) { Reqs().RemoveAll(x => J(x, "dir") == "out" && J(x, "name") == J(obj, "name") && J(x, "state") == "pending"); Reqs().Add(req); } SaveReqs();
            Originate("objReq", "status", null, new Dictionary<string, object> { { "to", NcId }, { "id", id }, { "obj", obj }, { "kill", kill }, { "name", MyName } }, "q:");
            ReqEvent(); return req;
        }
        public static void CancelRequest(string id)
        {
            Dictionary<string, object> r; lock (objGate) r = Reqs().FirstOrDefault(x => J(x, "id") == id && J(x, "dir") == "out"); if (r == null) return;
            r["state"] = "cancelled"; SaveReqs();
            Originate("objResp", "status", null, new Dictionary<string, object> { { "to", J(r, "to") }, { "id", id }, { "state", "cancelled" } }, "r:");
            ReqEvent();
        }
        static void ResendPending()
        {
            List<Dictionary<string, object>> l; lock (objGate) l = Reqs().Where(x => J(x, "dir") == "out" && J(x, "state") == "pending").ToList();
            foreach (var r in l)
            {
                if (IsNc) { r["state"] = "approved"; Publish(r["obj"] as Dictionary<string, object>, MyId, J(r, "kill") == "True"); continue; }   // this station is Net Control now
                r["to"] = NcId; r["toName"] = NameOf(NcId);
                Originate("objReq", "status", null, new Dictionary<string, object> { { "to", NcId }, { "id", J(r, "id") }, { "obj", r["obj"] }, { "kill", J(r, "kill") == "True" }, { "name", MyName } }, "q:");
            }
            if (l.Count > 0) { SaveReqs(); ReqEvent(); }
        }
        static string Policy(string station) { try { var d = Program.Json.DeserializeObject(Settings.Get("ncObjPolicy") ?? "{}") as Dictionary<string, object>; object v; return d != null && d.TryGetValue(station, out v) && Convert.ToString(v) == "auto" ? "auto" : "approve"; } catch { return "approve"; } }
        public static void SetPolicy(string station, string p)
        {
            Dictionary<string, object> d; try { d = Program.Json.DeserializeObject(Settings.Get("ncObjPolicy") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>(); } catch { d = new Dictionary<string, object>(); }
            d[station] = p == "auto" ? "auto" : "approve"; Settings.Set("ncObjPolicy", Program.Json.Serialize(d)); Changed();
        }
        static void OnObjReq(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId || !IsNc) return;
            string id = J(d, "id");
            Dictionary<string, object> rec;
            lock (objGate)
            {
                if (Reqs().Any(x => J(x, "id") == id && J(x, "dir") == "in")) return;
                rec = new Dictionary<string, object> { { "id", id }, { "dir", "in" }, { "from", origin }, { "fromName", J(d, "name") ?? NameOf(origin) }, { "obj", d["obj"] }, { "kill", J(d, "kill") == "True" }, { "name", J(d["obj"] as Dictionary<string, object>, "name") }, { "state", "pending" }, { "ts", Jobs.Now() } };
                Reqs().RemoveAll(x => J(x, "dir") == "in" && J(x, "from") == origin && J(x, "name") == J(rec, "name") && J(x, "state") == "pending");
                Reqs().Add(rec);
            }
            SaveReqs();
            if (Policy(origin) == "auto") { Decide(id, true, null, true); return; }
            Log.Write("Objects: " + J(rec, "fromName") + " asks to " + (J(rec, "kill") == "True" ? "remove " : "publish ") + J(rec, "name"));
            Events.Publish(new Dictionary<string, object> { { "type", "objReq" }, { "new", true }, { "from", J(rec, "fromName") }, { "name", J(rec, "name") } });
        }
        public static void Decide(string id, bool approve, string note, bool auto)
        {
            if (!IsNc) throw new Exception("Only Net Control approves objects.");
            Dictionary<string, object> r; lock (objGate) r = Reqs().FirstOrDefault(x => J(x, "id") == id && J(x, "dir") == "in"); if (r == null) throw new Exception("That request is gone.");
            if (J(r, "state") != "pending") return;
            r["state"] = approve ? "approved" : "denied"; r["note"] = note ?? ""; r["auto"] = auto; SaveReqs();
            if (approve) Publish(r["obj"] as Dictionary<string, object>, J(r, "from"), J(r, "kill") == "True");
            Originate("objResp", "status", null, new Dictionary<string, object> { { "to", J(r, "from") }, { "id", id }, { "state", approve ? "approved" : "denied" }, { "note", note ?? "" }, { "auto", auto }, { "by", MyName } }, "r:");
            Log.Write("Objects: " + (approve ? (auto ? "published automatically " : "approved ") : "denied ") + J(r, "name") + " from " + J(r, "fromName") + (string.IsNullOrEmpty(note) ? "" : " (" + note + ")"));
            ReqEvent();
        }
        static void OnObjResp(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string id = J(d, "id"), st = J(d, "state");
            Dictionary<string, object> r;
            lock (objGate) r = Reqs().FirstOrDefault(x => J(x, "id") == id && J(x, "dir") == (st == "cancelled" ? "in" : "out"));
            if (r == null || J(r, "state") == st) return;
            if (J(r, "state") != "pending") return;   // decided already
            r["state"] = st; r["note"] = J(d, "note") ?? ""; r["auto"] = J(d, "auto") == "True"; SaveReqs();
            if (st != "cancelled") Events.Publish(new Dictionary<string, object> { { "type", "objReq" }, { "decided", st }, { "name", J(r, "name") }, { "note", J(d, "note") ?? "" }, { "by", J(d, "by") ?? "" }, { "auto", J(d, "auto") == "True" } });
            else ReqEvent();
        }
        // Net Control publishes: decides how it goes out and which station transmits it, and tells every station.
        public static void Publish(Dictionary<string, object> obj, string requester, bool kill)
        {
            string via = Settings.Get("ncPubVia") ?? "rf", txRule = Settings.Get("ncPubTx") ?? "nearest";
            string name = J(obj, "name"), tx = MyId;
            if (txRule == "requester" && !string.IsNullOrEmpty(requester)) tx = requester;
            else if (txRule == "nearest")
            {
                double la = Convert.ToDouble(obj["lat"], System.Globalization.CultureInfo.InvariantCulture), lo = Convert.ToDouble(obj["lon"], System.Globalization.CultureInfo.InvariantCulture);
                Func<double, double, double> dist = (a, b) => { double dx = (b - lo) * Math.Cos(la * Math.PI / 180), dy = a - la; return dx * dx + dy * dy; };
                double best = double.MaxValue; var mp = Station.Pos();
                if (mp != null && Jobs.TncRunning) { best = dist(Convert.ToDouble(mp["lat"]), Convert.ToDouble(mp["lon"])); tx = MyId; }
                lock (stations) foreach (var st in stations.Values)
                {
                    if (!Fresh(st, 120000) || J(st, "tnc") != "True" || st["lat"] == null) continue;
                    double dd = dist(Convert.ToDouble(st["lat"], System.Globalization.CultureInfo.InvariantCulture), Convert.ToDouble(st["lon"], System.Globalization.CultureInfo.InvariantCulture));
                    if (dd < best) { best = dd; tx = J(st, "id"); }
                }
            }
            var pub = new Dictionary<string, object>(obj); pub["kill"] = kill; pub["pubVia"] = via; pub["tx"] = tx; pub["host"] = GatewayId ?? ""; pub["by"] = MyName; pub["requester"] = requester ?? MyId; pub["pts"] = Jobs.Now();
            Originate("objPub", "status", null, pub, "p:" + name);
            ApplyPub(pub);
        }
        // Every station: show the official object, and transmit it if this station's part of publishing it.
        static readonly object pubGate = new object();
        static void ApplyPub(Dictionary<string, object> p)
        {
            lock (pubGate)
            {
                string name = J(p, "name"), via = J(p, "pubVia") ?? "rf"; bool kill = J(p, "kill") == "True";
                bool rf = (via == "rf" || via == "both") && J(p, "tx") == MyId, isx = (via == "is" || via == "both") && J(p, "host") == MyId;
                if (!string.IsNullOrEmpty(J(p, "oldName")) && J(p, "oldName") != name) ObjectBeacons.Forget(J(p, "oldName"));
                var mine = ObjectBeacons.List().FirstOrDefault(x => S2(x, "name") == name && S2(x, "nc") == "1");
                if (kill) { if (mine != null) ObjectBeacons.Delete(name); }
                else if (rf || isx)
                {
                    var rec = new Dictionary<string, object> { { "name", name }, { "oldName", name }, { "lat", p["lat"] }, { "lon", p["lon"] }, { "sym", J(p, "sym") ?? "/r" }, { "comment", J(p, "comment") ?? "" },
                        { "path", J(p, "path") ?? "WIDE2-1" }, { "every", p.ContainsKey("every") ? p["every"] : 10 }, { "via", rf && isx ? "both" : rf ? "rf" : "is" }, { "from", Station.Call() ?? "" }, { "nc", "1" } };
                    try { ObjectBeacons.Save(rec); } catch (Exception ex) { Log.Write("Objects: couldn't send " + name + " for Net Control: " + ex.Message); }
                }
                else if (mine != null) ObjectBeacons.Forget(name);                // another station sends it now
                Events.Publish(new Dictionary<string, object> { { "type", "objPub" }, { "pub", p } });
            }
        }
        public static string S2(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }
        public static Dictionary<string, object> ObjState()
        {
            List<Dictionary<string, object>> l; lock (objGate) l = Reqs().ToList();
            List<Dictionary<string, object>> pubs; lock (store) pubs = store.Values.Where(x => J(x, "k") == "objPub").Select(x => x.ContainsKey("d") ? x["d"] as Dictionary<string, object> : null).Where(x => x != null).ToList();
            var pol = new Dictionary<string, object>(); lock (stations) foreach (var st in stations.Values) pol[J(st, "id")] = Policy(J(st, "id"));
            return new Dictionary<string, object> { { "reqs", l }, { "official", pubs }, { "policy", pol }, { "pubVia", Settings.Get("ncPubVia") ?? "rf" }, { "pubTx", Settings.Get("ncPubTx") ?? "nearest" },
                { "toNc", ObjectsGoToNc }, { "ncName", NcId == null ? null : NameOf(NcId) }, { "isNc", IsNc } };
        }

        // ---- operator chat between linked CommsUnits: to one station or to everyone, with receipts, kept 7 days
        static readonly object chatGate = new object(); static List<Dictionary<string, object>> chat;
        static string ChatPath { get { return Path.Combine(Program.AppDataDir, "chat-log.json"); } }
        static List<Dictionary<string, object>> Chat()
        {
            lock (chatGate)
            {
                if (chat != null) return chat;
                chat = new List<Dictionary<string, object>>();
                try { if (File.Exists(ChatPath)) { var arr = Program.Json.DeserializeObject(File.ReadAllText(ChatPath)) as System.Collections.IEnumerable; if (arr != null) foreach (var x in arr) { var d = x as Dictionary<string, object>; if (d != null) chat.Add(d); } } }
                catch (Exception ex) { Log.Write("Chat: couldn't read the log: " + ex.Message); }
                return chat;
            }
        }
        static void SaveChat() { lock (chatGate) { try { while (chat.Count > 3000) chat.RemoveAt(0); File.WriteAllText(ChatPath, Program.Json.Serialize(chat)); } catch (Exception ex) { Log.Write("Chat: couldn't save the log: " + ex.Message); } } }
        public static List<Dictionary<string, object>> ChatLog() { lock (chatGate) return Chat().ToList(); }
        // ---- objects to APRS-IS through the services host, for a station that can't reach APRS-IS itself.
        // Returns null when handed to the host, else why not (the caller then reports its own error).
        public static string RelayIs(string src, string info, string what)
        {
            if (!on) return "linking is off";
            string gw = GatewayId; if (string.IsNullOrEmpty(gw) || gw == MyId) return "no services host";
            if (!Hops().ContainsKey(gw)) return "the services host can't be reached";
            string sb = License.Base(src), pass = sb == License.Base(Station.Call() ?? "") ? AprsIs.Pass : AlsoIs.Matches(src) ? AlsoIs.Pass : "";
            Originate("isRel", "chat", null, new Dictionary<string, object> { { "to", gw }, { "src", src }, { "info", info }, { "what", what }, { "pass", pass }, { "fn", MyName } }, null);
            Log.Write("APRS-IS: " + what + " handed to the services host (" + NameOf(gw) + ") to send");
            return null;
        }
        static void OnIsRel(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string what = J(d, "what") ?? "object", fn = J(d, "fn") ?? NameOf(origin);
            string err = !IsGateway ? "this station isn't the services host any more" : IsRelay.Send(J(d, "src"), J(d, "info"), what, J(d, "pass"), fn);
            if (err != null) Log.Write("APRS-IS: couldn't send " + what + " for " + fn + ": " + err);
            else lock (actGate) actRelayed++;
            HostResult(err);
            Originate("isRelAck", "chat", null, new Dictionary<string, object> { { "to", origin }, { "what", what }, { "err", err ?? "" }, { "host", MyName } }, null);
        }
        // ---- Internet data for linked stations without internet (3.8): map tiles, radar, lightning and warnings are
        // fetched by the services host and passed back over the links. Only these services, never arbitrary addresses.
        [ThreadStatic] public static bool NetRelayed;
        class NetWait { public readonly ManualResetEventSlim Ev = new ManualResetEventSlim(false); public byte[] Data; public string Err; }
        static readonly Dictionary<string, NetWait> netWaits = new Dictionary<string, NetWait>();
        static readonly SemaphoreSlim netAsk = new SemaphoreSlim(8), netServe = new SemaphoreSlim(6);
        public static DateTime NetRelayOkAt = DateTime.MinValue; public static string NetRelayHost = ""; public static int NetRelayCount; public static long NetRelayBytes; public static string NetRelayErr = "";
        public static bool CanRelayNet { get { string gw = GatewayId; return on && !string.IsNullOrEmpty(gw) && gw != MyId && Hops().ContainsKey(gw); } }
        public static bool NetViaHost { get { return (DateTime.UtcNow - NetRelayOkAt).TotalMinutes < 3; } }
        static bool NetAllowed(string url)
        {
            Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http")) return false;
            var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tile.openstreetmap.org", "mesonet.agron.iastate.edu", "nowcoast.noaa.gov", "api.weather.gov", "nominatim.openstreetmap.org" };
            foreach (var k in new[] { "wxRadarBase", "wxNwsBase", "wxLtgBase", "tileBase", "nominatimBase", "netRelayAllow" }) { var v = Settings.Get(k); Uri b; if (!string.IsNullOrEmpty(v) && Uri.TryCreate(v, UriKind.Absolute, out b)) hosts.Add(b.Host); }
            return hosts.Contains(u.Host);
        }
        public static byte[] NetGet(string url, string accept)
        {
            if (!CanRelayNet) throw new Exception("no services host to fetch it");
            if (!netAsk.Wait(20000)) throw new Exception("too many requests waiting on the services host");
            string rid = Guid.NewGuid().ToString("N").Substring(0, 12), gw = GatewayId; var w = new NetWait();
            try
            {
                lock (netWaits) netWaits[rid] = w;
                Originate("netReq", "chat", null, new Dictionary<string, object> { { "to", gw }, { "rid", rid }, { "url", url }, { "accept", accept ?? "" }, { "fn", MyName } }, null);
                HostAct(true, "netReq", null, null);
                if (!w.Ev.Wait(25000)) { NetRelayErr = "the services host didn't answer"; throw new Exception(NetRelayErr); }
                if (!string.IsNullOrEmpty(w.Err)) { NetRelayErr = w.Err; throw new Exception("services host: " + w.Err); }
                bool first = !NetViaHost; NetRelayOkAt = DateTime.UtcNow; NetRelayHost = NameOf(gw); NetRelayErr = ""; Interlocked.Increment(ref NetRelayCount); Interlocked.Add(ref NetRelayBytes, w.Data.Length);
                if (first) { Log.Write("Internet data now comes through the services host (" + NetRelayHost + ")"); Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", Net.Online }, { "viaHost", NetRelayHost }, { "ts", Jobs.Now() } }); }
                return w.Data;
            }
            finally { lock (netWaits) netWaits.Remove(rid); netAsk.Release(); }
        }
        static void OnNetReq(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string rid = J(d, "rid"), url = J(d, "url") ?? "", accept = J(d, "accept"), fn = J(d, "fn") ?? NameOf(origin);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null; byte[] data = null;
                if (!IsGateway) err = "this station isn't the services host any more";
                else if (Net.OfflineMode) err = "the services host is working offline";
                else if (!NetAllowed(url)) err = "not a service the host fetches for other stations";
                else
                {
                    if (!netServe.Wait(20000)) err = "the services host is busy";
                    else try
                    {
                        Net.Guard(); ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                        var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = Tiles.UserAgent; rq.Timeout = 15000; rq.ReadWriteTimeout = 15000;
                        rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; if (!string.IsNullOrEmpty(accept)) rq.Accept = accept;
                        using (var rs = (HttpWebResponse)rq.GetResponse()) using (var ms = new MemoryStream())
                        {
                            var src = rs.GetResponseStream(); var buf = new byte[65536]; int n;
                            while ((n = src.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > 2500000) throw new Exception("too large to pass over the links"); }
                            data = ms.ToArray();
                        }
                    }
                    catch (Exception ex) { err = ex.Message; }
                    finally { netServe.Release(); }
                }
                HostAct(false, "netReq", null, fn);
                Originate("netResp", "chat", null, new Dictionary<string, object> { { "to", origin }, { "rid", rid }, { "err", err ?? "" }, { "b", data == null ? "" : Convert.ToBase64String(data) } }, null);
            });
        }
        static void OnNetResp(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            NetWait w; lock (netWaits) netWaits.TryGetValue(J(d, "rid") ?? "", out w); if (w == null) return;
            w.Err = J(d, "err"); if (string.IsNullOrEmpty(w.Err)) { try { w.Data = Convert.FromBase64String(J(d, "b") ?? ""); } catch { w.Err = "garbled reply"; } }
            w.Ev.Set();
        }
        // ---- Signing off (3.9): an operator leaving for somewhere off the network. Roles are handed on first; the last
        // status says "signed off", so the others show that instead of a "can't be reached" warning. Pairings stay.
        public static long SignedOffAt { get { long t; return long.TryParse(Settings.Get("signedOff") ?? "", out t) ? t : 0; } }
        public static string SignOff()
        {
            if (!on) throw new Exception("Linking is already off.");
            var did = new List<string>();
            lock (ncGate)
            {
                if (iAmNc)
                {
                    string bk = BkId;
                    if (!string.IsNullOrEmpty(bk) && bk != MyId) { pendingReq = bk; did.Add("Net Control to " + NameOf(bk)); }
                    else did.Add("Net Control released (no backup)");
                }
            }
            if (did.Count > 0 && did[0].StartsWith("Net Control to")) NcAction("release", null); else if (iAmNc) NcAction("stepDown", null);
            if (iAmBk) { NcAction("bkDecline", "true"); Settings.Set("bkDeclineSignoff", "true"); did.Add("backup Net Control declined"); }
            if (IsGateway) { Settings.Set("gwDeclineSignoff", GwDeclined ? "" : "true"); SetDecline(true); did.Add("services host handed on"); }
            Settings.Set("signedOff", Jobs.Now().ToString());
            SendStatus();
            Log.Write("Links: signed off from the linked network" + (did.Count > 0 ? " (" + string.Join(", ", did) + ")" : ""));
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(2500); Apply(); });
            return did.Count > 0 ? string.Join("; ", did) : "";
        }
        public static void Rejoin()
        {
            if (SignedOffAt == 0) return;
            Settings.Set("signedOff", "");
            if (Settings.Get("bkDeclineSignoff") == "true") { Settings.Set("bkDecline", "false"); Settings.Set("bkDeclineSignoff", ""); }
            if (Settings.Get("gwDeclineSignoff") == "true") { Settings.Set("gwDecline", "false"); Settings.Set("gwDeclineSignoff", ""); }
            Log.Write("Links: rejoined the linked network");
            Apply(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1500); SendStatus(); });
        }

        // ---- Shared tags (3.9): aircraft tags, ship tags and tactical callsigns. Each station's own lists stay as they are
        // ("My tags"); their entries are shared unless a line ends with "private". The newest change to a key wins.
        static readonly object tagGate = new object(); static Dictionary<string, Dictionary<string, object>> tags;
        static string TagsPath { get { return Path.Combine(Program.AppDataDir, "shared-tags.json"); } }
        static readonly string[] TagKinds = { "ac", "sh", "tac" };
        static string TagSetting(string kind) { return kind == "ac" ? "acRoles" : kind == "sh" ? "shRoles" : "tactical"; }
        static Dictionary<string, Dictionary<string, object>> Tags()
        {
            if (tags != null) return tags; tags = new Dictionary<string, Dictionary<string, object>>();
            try { if (File.Exists(TagsPath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(TagsPath)) as object[]; if (a != null) foreach (var x in a.OfType<Dictionary<string, object>>()) tags[J(x, "kind") + ":" + J(x, "key")] = x; } } catch { }
            return tags;
        }
        static void SaveTags() { lock (tagGate) { try { File.WriteAllText(TagsPath, Program.Json.Serialize(Tags().Values.ToList())); } catch (Exception ex) { Log.Write("Shared tags: couldn't save: " + ex.Message); } } }
        static readonly System.Text.RegularExpressions.Regex privRx = new System.Text.RegularExpressions.Regex(@"[\s,]+private\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        public static string StripPrivate(string line, out bool priv) { priv = privRx.IsMatch(line ?? ""); return priv ? privRx.Replace(line, "") : line; }
        // My entries from one of my lists: key -> value (private ones left out)
        static Dictionary<string, string> MyTags(string kind, bool withPrivate)
        {
            var d = new Dictionary<string, string>();
            foreach (var raw in (Settings.Get(TagSetting(kind)) ?? "").Split('\n'))
            {
                bool priv; var l = StripPrivate(raw.Trim(), out priv).Trim(); if (l.Length == 0 || l.StartsWith("#") || (priv && !withPrivate)) continue;
                string key, val;
                if (kind == "tac") { var f = l.Split(','); key = f[0].Trim().ToUpperInvariant(); val = (f.Length > 1 ? f[1].Trim() : "") + "," + (f.Length > 2 ? f[2].Trim() : ""); if (key.Length == 0 || val.StartsWith(",") || key == "CALL" || key == "CALLSIGN") continue; }
                else if (kind == "ac") { var p = l.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 2) continue; key = p[0].ToUpperInvariant(); val = p[1].ToLowerInvariant(); }
                else { int sp = l.LastIndexOfAny(new[] { ' ', '\t', ',' }); if (sp < 1) continue; key = l.Substring(0, sp).Trim().TrimEnd(',').ToUpperInvariant(); val = Ais.NormRole(l.Substring(sp + 1)); if (val == null) continue; }
                d[key] = val;
            }
            return d;
        }
        // Publish what changed in my lists since last time (runs every 15 s, and when linking comes up).
        static void PublishMyTags()
        {
            if (!on) return;
            Dictionary<string, string> pub; try { pub = (Program.Json.DeserializeObject(Settings.Get("tagPub") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>()).ToDictionary(x => x.Key, x => Convert.ToString(x.Value)); } catch { pub = new Dictionary<string, string>(); }
            bool changed = false;
            foreach (var kind in TagKinds)
            {
                var mine = MyTags(kind, false);
                foreach (var kv in mine) { string pk = kind + ":" + kv.Key; string old; if (!pub.TryGetValue(pk, out old) || old != kv.Value) { SendTag(kind, kv.Key, kv.Value, false, null); pub[pk] = kv.Value; changed = true; } }
                foreach (var pk in pub.Keys.Where(k => k.StartsWith(kind + ":") && !mine.ContainsKey(k.Substring(kind.Length + 1))).ToList()) { SendTag(kind, pk.Substring(kind.Length + 1), "", true, null); pub.Remove(pk); changed = true; }
            }
            if (changed) Settings.Set("tagPub", Program.Json.Serialize(pub));
        }
        static void SendTag(string kind, string key, string val, bool removed, string owner)
        {
            Dictionary<string, object> old; lock (tagGate) Tags().TryGetValue(kind + ":" + key, out old);
            string own = owner ?? (old != null && !removed && J(old, "owner") != MyId && J(old, "removed") != "True" ? J(old, "owner") : MyId);
            var e = new Dictionary<string, object> { { "kind", kind }, { "key", key }, { "value", val ?? "" }, { "removed", removed }, { "owner", removed && old != null ? J(old, "owner") ?? MyId : own },
                { "ownerName", own == MyId ? MyName : NameOf(own) }, { "byId", MyId }, { "byName", MyName }, { "byCall", Station.Call() ?? "" }, { "ts", Jobs.Now() } };
            lock (tagGate) Tags()[kind + ":" + key] = e; SaveTags();
            Originate("tag", "chat", null, new Dictionary<string, object> { { "entry", e } }, "tg:" + kind + ":" + key);
            TagsChanged();
        }
        static void TagsChanged() { try { Adsb.Reclassify(); } catch { } Events.Publish(new Dictionary<string, object> { { "type", "tags" } }); }
        static void OnTag(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var e = d != null && d.ContainsKey("entry") ? d["entry"] as Dictionary<string, object> : null;
            if (e == null || origin == MyId) return;
            string kind = J(e, "kind"), key = J(e, "key"); if (!TagKinds.Contains(kind) || string.IsNullOrEmpty(key)) return;
            lock (tagGate) { Dictionary<string, object> old; if (Tags().TryGetValue(kind + ":" + key, out old) && L(old, "ts") >= L(e, "ts")) return; Tags()[kind + ":" + key] = e; }
            SaveTags();
            // another station changed or removed one of my shared tags: my own list follows
            if (J(e, "owner") == MyId && J(e, "byId") != MyId) ApplyToMine(kind, key, J(e, "value"), J(e, "removed") == "True");
            TagsChanged();
        }
        static void ApplyToMine(string kind, string key, string val, bool removed)
        {
            var lines = (Settings.Get(TagSetting(kind)) ?? "").Split('\n').Select(x => x.TrimEnd('\r')).ToList();
            int idx = -1;
            for (int i = 0; i < lines.Count; i++) { bool pv; var l = StripPrivate(lines[i].Trim(), out pv); string k = kind == "tac" ? l.Split(',')[0].Trim().ToUpperInvariant() : kind == "ac" ? (l.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").ToUpperInvariant() : (l.LastIndexOfAny(new[] { ' ', '\t', ',' }) > 0 ? l.Substring(0, l.LastIndexOfAny(new[] { ' ', '\t', ',' })).Trim().TrimEnd(',').ToUpperInvariant() : ""); if (k == key) { idx = i; break; } }
            string line = removed ? null : kind == "tac" ? key + "," + val : key + " " + val;
            if (idx >= 0) { if (line == null) lines.RemoveAt(idx); else lines[idx] = line; } else if (line != null) lines.Add(line);
            Settings.Set(TagSetting(kind), string.Join("\n", lines.Where(x => x.Trim().Length > 0)));
            Dictionary<string, string> pub; try { pub = (Program.Json.DeserializeObject(Settings.Get("tagPub") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>()).ToDictionary(x => x.Key, x => Convert.ToString(x.Value)); } catch { pub = new Dictionary<string, string>(); }
            if (removed) pub.Remove(kind + ":" + key); else pub[kind + ":" + key] = val; Settings.Set("tagPub", Program.Json.Serialize(pub));
        }
        // A change made in the Shared tags list (any station's tag).
        public static void EditShared(string kind, string key, string val, bool remove)
        {
            if (!TagKinds.Contains(kind)) throw new Exception("Which list?"); key = (key ?? "").Trim().ToUpperInvariant(); if (key.Length == 0) throw new Exception("Which tag?");
            if (!on) throw new Exception("Turn on linking first.");
            Dictionary<string, object> old; lock (tagGate) Tags().TryGetValue(kind + ":" + key, out old);
            string owner = old != null ? J(old, "owner") ?? MyId : MyId;
            SendTag(kind, key, remove ? "" : val, remove, owner);
            if (owner == MyId) ApplyToMine(kind, key, val, remove);
        }
        // What a shared entry says for a key (null when none, or removed). Used where this station has no tag of its own.
        public static string SharedTag(string kind, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            lock (tagGate) { Dictionary<string, object> e; if (Tags().TryGetValue(kind + ":" + key.ToUpperInvariant(), out e) && J(e, "removed") != "True") return J(e, "value"); }
            return null;
        }
        public static List<Dictionary<string, object>> TagList() { lock (tagGate) return Tags().Values.Where(x => J(x, "removed") != "True").Select(x => new Dictionary<string, object>(x)).ToList(); }

        // ---- The FAA registry and the Light List from the services host (3.9): a station without them, or with an older
        // copy, gets the host's over the links in the background, compressed, in pieces, picking up where it stopped.
        class Prep { public long Ts; public byte[] Gz; public string Sha, Districts; public int Chunks; public long Raw; }
        static readonly Dictionary<string, Prep> preps = new Dictionary<string, Prep>();
        const int ChunkSize = 393216;
        public static string FilePathOf(string name) { if (name == "update") return Updater.ZipPath; if (name.StartsWith("addr:")) return Addr.FileOf(name.Substring(5)); return Path.Combine(Program.AppDataDir, name == "faa" ? "faa-registry.tsv" : "lightlist.json"); }
        public static string WhatOf(string name) { if (name == "update") return "CommsUnit update"; if (name.StartsWith("addr:")) { var m = Addr.SourceMeta(name.Substring(5)); var pm = PendingAddr(name.Substring(5)); return "addresses for " + (m != null ? Convert.ToString(m["name"]) : pm != null ? Convert.ToString(pm["name"]) : name.Substring(5)); } return name == "faa" ? "FAA registry" : "Light List"; }
        static bool FileName(string n) { return n == "faa" || n == "lightlist" || n == "update" || System.Text.RegularExpressions.Regex.IsMatch(n ?? "", @"^addr:[a-z0-9-]{3,80}$"); }
        static readonly Dictionary<string, Dictionary<string, object>> addrPending = new Dictionary<string, Dictionary<string, object>>();
        static Dictionary<string, object> PendingAddr(string id) { lock (addrPending) { Dictionary<string, object> m; return addrPending.TryGetValue(id, out m) ? m : null; } }
        public static List<string> XferNames() { lock (xfers) return xfers.Keys.ToList(); }
        static long FileTs(string name) { var p = FilePathOf(name); try { return File.Exists(p) ? (long)(File.GetLastWriteTimeUtc(p) - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds : 0; } catch { return 0; } }
        static Prep Prepare(string name)
        {
            long ts = FileTs(name); if (ts == 0) return null;
            lock (preps) { Prep p; if (preps.TryGetValue(name, out p) && p.Ts == ts) return p; }
            byte[] raw = File.ReadAllBytes(FilePathOf(name)); byte[] gz;
            using (var ms = new MemoryStream()) { using (var z = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Compress, true)) z.Write(raw, 0, raw.Length); gz = ms.ToArray(); }
            string sha; using (var h = System.Security.Cryptography.SHA256.Create()) sha = Convert.ToBase64String(h.ComputeHash(gz));
            var np = new Prep { Ts = ts, Gz = gz, Sha = sha, Chunks = (gz.Length + ChunkSize - 1) / ChunkSize, Raw = raw.Length, Districts = name == "lightlist" ? LightList.SavedDistricts() : "" };
            lock (preps) preps[name] = np; return np;
        }
        public class Xfer { public string Name, From, Sha, State = ""; public long Ts, Size; public int Chunks, Next; public DateTime Done; }
        static readonly Dictionary<string, Xfer> xfers = new Dictionary<string, Xfer>();
        public static Xfer XferOf(string name) { lock (xfers) { Xfer x; return xfers.TryGetValue(name, out x) ? x : null; } }
        static readonly Dictionary<string, ManualResetEventSlim> chunkWait = new Dictionary<string, ManualResetEventSlim>(); static readonly Dictionary<string, byte[]> chunkGot = new Dictionary<string, byte[]>();
        static DateTime fileAskAt = DateTime.MinValue;
        static void AskFiles()
        {
            if (!CanRelayNet || (DateTime.UtcNow - fileAskAt).TotalMinutes < 10) return; fileAskAt = DateTime.UtcNow;
            foreach (var name in new[] { "faa", "lightlist" })
            {
                var x = XferOf(name); if (x != null && x.State == "copying") continue;
                Originate("fileQ", "chat", null, new Dictionary<string, object> { { "to", GatewayId }, { "name", name }, { "have", FileTs(name) }, { "districts", name == "lightlist" ? LightList.WantDistricts() : "" } }, null);
            }
            Originate("addrList", "chat", null, new Dictionary<string, object> { { "to", GatewayId } }, null);
            var ux = XferOf("update");
            if (ux == null || ux.State != "copying") Originate("fileQ", "chat", null, new Dictionary<string, object> { { "to", GatewayId }, { "name", "update" }, { "have", FileTs("update") }, { "districts", "" }, { "ver", Updater.CurrentText }, { "hasVer", Updater.ZipVersion ?? "" } }, null);
        }
        static void OnFileQ(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId || !IsGateway) return;
            string name = J(d, "name"); if (!FileName(name)) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Prep p; try { p = Prepare(name); } catch (Exception ex) { Log.Write("Sharing " + name + ": " + ex.Message); return; }
                if (name == "update")
                {
                    // only a newer CommsUnit than the station has, and than the one it already has waiting
                    Version zv, sv, hv; if (!Version.TryParse(Updater.ZipVersion ?? "", out zv) || !Version.TryParse(J(d, "ver") ?? "", out sv) || zv <= sv) return;
                    if (Version.TryParse(J(d, "hasVer") ?? "", out hv) && hv >= zv) return;
                }
                else if (p == null || p.Ts <= L(d, "have") + 60000) return;
                if (p == null) return;
                if (name == "lightlist") { var want = (J(d, "districts") ?? "").Split(',').Where(x => x.Length > 0); var have = (p.Districts ?? "").Split(','); if (want.Any(w => !have.Contains(w))) return; }
                Originate("fileInfo", "chat", null, new Dictionary<string, object> { { "to", origin }, { "name", name }, { "ts", p.Ts }, { "size", p.Gz.Length }, { "raw", p.Raw }, { "chunks", p.Chunks }, { "sha", p.Sha }, { "host", MyName } }, null);
            });
        }
        // The host's address files: the station asks for the ones it hasn't got (or has older), unless it removed them.
        static void OnAddrList(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId || !IsGateway) return;
            var list = Addr.Sources().Select(x => { var m = new Dictionary<string, object>(x); m["ts"] = FileTs("addr:" + J(x, "id")); return m; }).Where(m => L(m, "ts") > 0).ToList();
            if (list.Count > 0) Originate("addrListR", "chat", null, new Dictionary<string, object> { { "to", origin }, { "list", list } }, null);
        }
        static void OnAddrListR(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            var list = (d.ContainsKey("list") ? d["list"] as System.Collections.IEnumerable : null)?.Cast<object>().ToList() ?? new List<object>();
            foreach (var m in list.OfType<Dictionary<string, object>>())
            {
                string id = J(m, "id"); if (string.IsNullOrEmpty(id) || !FileName("addr:" + id) || Addr.Ignored(id)) continue;
                var mine = Addr.SourceMeta(id); if (mine != null && J(mine, "fromHost") != "True" && J(mine, "kind") != "oa") continue;   // one of this station's own files
                lock (addrPending) addrPending[id] = m;
                var x = XferOf("addr:" + id); if (x != null && x.State == "copying") continue;
                if (FileTs("addr:" + id) + 60000 >= L(m, "ts")) continue;
                Originate("fileQ", "chat", null, new Dictionary<string, object> { { "to", GatewayId }, { "name", "addr:" + id }, { "have", FileTs("addr:" + id) }, { "districts", "" } }, null);
            }
        }
        static void OnFileGet(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId || !IsGateway) return;
            string name = J(d, "name"); int i = (int)L(d, "i");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Prep p; lock (preps) preps.TryGetValue(name ?? "", out p);
                if (p == null || p.Ts != L(d, "ts") || i < 0 || i >= p.Chunks) { Originate("fileChunk", "chat", null, new Dictionary<string, object> { { "to", origin }, { "name", name }, { "ts", L(d, "ts") }, { "i", i }, { "gone", true } }, null); return; }
                int n = Math.Min(ChunkSize, p.Gz.Length - i * ChunkSize); var part = new byte[n]; Array.Copy(p.Gz, i * ChunkSize, part, 0, n);
                Originate("fileChunk", "chat", null, new Dictionary<string, object> { { "to", origin }, { "name", name }, { "ts", p.Ts }, { "i", i }, { "b", Convert.ToBase64String(part) } }, null);
                HostAct(false, "fileGet", null, NameOf(origin));
            });
        }
        static void OnFileChunk(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string k = J(d, "name") + ":" + L(d, "ts") + ":" + L(d, "i"); ManualResetEventSlim w; lock (chunkWait) chunkWait.TryGetValue(k, out w); if (w == null) return;
            byte[] b = null; if (J(d, "gone") != "True") try { b = Convert.FromBase64String(J(d, "b") ?? ""); } catch { }
            lock (chunkWait) chunkGot[k] = b; w.Set();
        }
        static void OnFileInfo(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string name = J(d, "name"); if (!FileName(name)) return;
            var x = new Xfer { Name = name, From = J(d, "host") ?? NameOf(origin), Ts = L(d, "ts"), Size = L(d, "size"), Chunks = (int)L(d, "chunks"), Sha = J(d, "sha"), State = "copying" };
            lock (xfers) { Xfer cur; if (xfers.TryGetValue(name, out cur) && cur.State == "copying") return; xfers[name] = x; }
            new Thread(() => Copy(x, origin)) { IsBackground = true, Name = "file-" + name }.Start();
        }
        static string PartDir { get { return Path.Combine(Program.AppDataDir, "incoming"); } }
        static void Copy(Xfer x, string host)
        {
            // (names like "addr:wa-kitsap" have a colon, which Windows doesn't allow in a file name)
            string part = Path.Combine(PartDir, string.Join("_", x.Name.Split(Path.GetInvalidFileNameChars().Concat(new[] { ':' }).ToArray())) + ".part"), meta = part + ".json";
            try
            {
                Directory.CreateDirectory(PartDir);
                // resume: the same file (by date and checksum) already partly copied
                try { if (File.Exists(meta)) { var m = Program.Json.DeserializeObject(File.ReadAllText(meta)) as Dictionary<string, object>; if (m != null && L(m, "ts") == x.Ts && J(m, "sha") == x.Sha && File.Exists(part)) x.Next = (int)Math.Min(L(m, "next"), new FileInfo(part).Length / ChunkSize); } } catch { }
                if (x.Next == 0 && File.Exists(part)) File.Delete(part);
                using (var fs = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write))
                {
                    fs.SetLength((long)x.Next * ChunkSize); fs.Position = fs.Length;
                    Log.Write("Copying the " + WhatOf(x.Name) + " from " + x.From + (x.Next > 0 ? " (picking up at " + (x.Next * 100 / Math.Max(1, x.Chunks)) + "%)" : ""));
                    DateTime lastPub = DateTime.MinValue;
                    while (x.Next < x.Chunks)
                    {
                        if (!on || GatewayId != host) throw new Exception("the services host changed or linking stopped; it will pick up later");
                        string k = x.Name + ":" + x.Ts + ":" + x.Next; var w = new ManualResetEventSlim(false); lock (chunkWait) chunkWait[k] = w;
                        byte[] b = null; bool got = false;
                        for (int tries = 0; tries < 3 && !got; tries++)
                        {
                            Originate("fileGet", "chat", null, new Dictionary<string, object> { { "to", host }, { "name", x.Name }, { "ts", x.Ts }, { "i", x.Next } }, null);
                            if (w.Wait(60000)) { lock (chunkWait) chunkGot.TryGetValue(k, out b); got = true; }
                        }
                        lock (chunkWait) { chunkWait.Remove(k); chunkGot.Remove(k); }
                        if (!got) throw new Exception("the services host stopped answering; it will pick up later");
                        if (b == null) throw new Exception("the host has a newer copy now; starting over later");
                        fs.Write(b, 0, b.Length); fs.Flush(); x.Next++;
                        File.WriteAllText(meta, Program.Json.Serialize(new Dictionary<string, object> { { "ts", x.Ts }, { "sha", x.Sha }, { "next", x.Next } }));
                        if ((DateTime.UtcNow - lastPub).TotalSeconds > 2) { lastPub = DateTime.UtcNow; Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", Net.Online } }); }
                        Thread.Sleep(150);   // leave room on the links for everything else
                    }
                }
                byte[] gz = File.ReadAllBytes(part); string sha; using (var h = System.Security.Cryptography.SHA256.Create()) sha = Convert.ToBase64String(h.ComputeHash(gz));
                if (sha != x.Sha) { File.Delete(part); File.Delete(meta); throw new Exception("the copy didn't check out; it will start over later"); }
                string target = FilePathOf(x.Name), tmp = target + ".new"; Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var src = new System.IO.Compression.GZipStream(new MemoryStream(gz), System.IO.Compression.CompressionMode.Decompress)) using (var o = File.Create(tmp)) src.CopyTo(o);
                if (File.Exists(target)) File.Delete(target); File.Move(tmp, target);
                File.SetLastWriteTimeUtc(target, new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(x.Ts));
                File.Delete(part); File.Delete(meta);
                if (x.Name == "update") Updater.Adopt(target, "the services host, " + x.From); else if (x.Name == "faa") AcRegistry.Reload(); else if (x.Name == "lightlist") LightList.Reload(); else Addr.Adopt(x.Name.Substring(5), PendingAddr(x.Name.Substring(5)));
                x.State = "done"; x.Done = DateTime.UtcNow;
                Log.Write("Copied the " + WhatOf(x.Name) + " from " + x.From + " (" + (x.Size / 1048576.0).ToString("0.0") + " MB over the links)");
            }
            catch (Exception ex) { x.State = "stopped: " + ex.Message; Log.Write("Copying the " + WhatOf(x.Name) + " from " + x.From + " stopped: " + ex.Message); fileAskAt = DateTime.UtcNow.AddMinutes(-8); }
            Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", Net.Online } });
        }
        // ---- APRS messages across linked stations: the addressed station sends its ack (and replies) back the way the
        // message came, through the linked station that heard it by radio, or through the services host for APRS-IS.
        // On the radio it goes out as third-party traffic from that station's own callsign, carrying the addressed call inside.
        public static string MsgVia(string vid, string route, string to, string info, string pass)
        {
            if (!on) return "linking is off";
            if (string.IsNullOrEmpty(vid) || vid == MyId) return "no route";
            if (route == "is") { vid = GatewayId; if (string.IsNullOrEmpty(vid)) return "no services host"; if (vid == MyId) return "this station is the services host"; }
            if (!Hops().ContainsKey(vid)) return NameOf(vid) + " can't be reached";
            Originate("msgVia", "chat", null, new Dictionary<string, object> { { "to", vid }, { "route", route }, { "src", Station.Call() ?? "" }, { "dst", to }, { "info", info }, { "pass", pass ?? "" }, { "fn", MyName } }, null);
            return null;
        }
        static void OnMsgVia(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string route = J(d, "route") ?? "rf", src = (J(d, "src") ?? "").ToUpperInvariant(), info = J(d, "info") ?? "", fn = J(d, "fn") ?? NameOf(origin), err = null;
            string what = (info.Contains(":ack") ? "ack" : "message") + " for " + fn;
            if (src.Length == 0 || info.Length == 0 || info.IndexOfAny(new[] { '\r', '\n' }) >= 0) return;
            string me = Station.Call() ?? "";
            if (route == "is")
            {
                if (!IsGateway) err = "this station isn't the services host any more";
                else if (License.Base(src) == License.Base(me) && AprsIs.TxEnabled && AprsIs.Verified) err = AprsIs.Send(src, info, what);
                else if (!string.IsNullOrEmpty(J(d, "pass"))) err = IsRelay.Send(src, info, what, J(d, "pass"), fn);
                else if (AprsIs.TxEnabled && AprsIs.Verified) err = AprsIs.Send(me, "}" + src + ">APDW18,TCPIP," + me + "*:" + info, what);   // third-party, from this station's own login
                else err = "this station can't send to APRS-IS";
            }
            else
            {
                if (!(Jobs.TncRunning && ObjectBeacons.KissPort != 0)) err = "the TNC isn't running at " + MyName;
                else if (License.Base(src) == License.Base(me)) ObjectBeacons.SendPacket(src, MsgHost.Path, info);
                else ObjectBeacons.SendPacket(me, MsgHost.Path, "}" + src + ">APDW18,TCPIP," + me + "*:" + info);
            }
            Log.Write("Messages: " + (err == null ? "sent " : "couldn't send ") + what + (route == "is" ? " to APRS-IS" : " by radio") + (err == null ? "" : ": " + err));
            if (err != null) Originate("isRelAck", "chat", null, new Dictionary<string, object> { { "to", origin }, { "what", what }, { "err", err }, { "host", MyName } }, null);
        }

        // ---- changes to objects across linked stations: a change to another station's object goes to that station, which
        // sends it under its own call. The change log is shared with everyone.
        public static string MyIdPublic { get { return MyId; } }
        public static bool On { get { return on; } }
        public static string NameOfPublic(string id) { return string.IsNullOrEmpty(id) ? null : NameOf(id); }
        // Shared highlights: kept by item, so a station that was off catches up to the latest state (on or cleared).
        public static void ShareHl(Dictionary<string, object> e) { if (on) Originate("hl", "chat", null, new Dictionary<string, object> { { "entry", e }, { "what", "a highlight" } }, "hl:" + J(e, "key")); }
        static string TagKey(Dictionary<string, object> msg) { var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var e = d != null && d.ContainsKey("entry") ? d["entry"] as Dictionary<string, object> : null; return e == null ? J(msg, "id") : J(e, "kind") + ":" + J(e, "key"); }
        static string HlKey(Dictionary<string, object> msg) { var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var e = d != null && d.ContainsKey("entry") ? d["entry"] as Dictionary<string, object> : null; return J(e, "key") ?? J(msg, "id"); }
        public static string MyNamePublic { get { return MyName; } }
        public static void ShareObjLog(Dictionary<string, object> e) { if (on) Originate("objLog", "chat", null, new Dictionary<string, object> { { "entry", e } }, "ol:"); }
        // Which linked station sends objects under this callsign: one id, "*" if several might (a shared club call), or null.
        public static string OwnerIdFor(string call)
        {
            if (!on || string.IsNullOrEmpty(call)) return null;
            string c = call.Trim().ToUpperInvariant(), b = License.Base(c); var exact = new List<string>(); var byBase = new List<string>();
            lock (stations) foreach (var kv in stations)
            {
                if (kv.Key == MyId) continue; string sc = (J(kv.Value, "call") ?? "").ToUpperInvariant(), oc = (J(kv.Value, "myObjCall") ?? J(kv.Value, "objCall") ?? "").ToUpperInvariant();
                if (sc == c) exact.Add(kv.Key); else if (License.Base(sc) == b || License.Base(oc) == b) byBase.Add(kv.Key);
            }
            if (exact.Count == 1) return exact[0];
            if (exact.Count + byBase.Count > 0) return "*";
            return null;
        }
        public static void ObjEdit(string ownerId, string op, string name, Dictionary<string, object> obj, string note, string logId)
        {
            Originate("objEdit", "chat", null, new Dictionary<string, object> { { "to", ownerId }, { "op", op }, { "name", name }, { "obj", obj }, { "note", note ?? "" }, { "fn", MyName }, { "fc", Station.Call() ?? "" }, { "logId", logId ?? "" } }, "oe:");
        }
        static void OnObjEdit(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null) return;
            string to = J(d, "to"); if (to != MyId && to != "*") return;
            string name = J(d, "name") ?? "", op = J(d, "op") ?? "edit", fn = J(d, "fn") ?? NameOf(origin), fc = J(d, "fc") ?? "", note = J(d, "note") ?? "";
            var mine = ObjectBeacons.Get(name);
            if (mine == null && op != "restore") return;                         // not this station's object (a shared call): another station has it
            if (mine == null && to == "*") return;
            var obj = d.ContainsKey("obj") ? d["obj"] as Dictionary<string, object> : null;
            try
            {
                if (op == "remove")
                {
                    ObjectBeacons.RemoveEverywhere(name);
                    ObjLog.Add("removed", name, mine, null, fn, fc, origin, S2(mine, "from"), MyId, note);
                }
                else if (obj != null)
                {
                    var n = new Dictionary<string, object>(mine ?? obj);
                    foreach (var k in new[] { "lat", "lon", "sym", "comment", "every", "via", "path" }) if (obj.ContainsKey(k) && obj[k] != null) n[k] = obj[k];
                    n["name"] = name; n["oldName"] = name; if (string.IsNullOrEmpty(S2(n, "from"))) n["from"] = Station.Call() ?? "";
                    n.Remove("paused");
                    var rec = ObjectBeacons.Save(n);
                    ObjLog.Add(op == "restore" ? "restored" : "changed", name, mine, rec, fn, fc, origin, S2(rec, "from"), MyId, note);
                }
                Log.Write("Object " + name + ": " + (op == "remove" ? "removed" : op == "restore" ? "restored" : "changed") + " at the request of " + fn);
            }
            catch (Exception ex) { Log.Write("Object " + name + ": couldn't apply the change from " + fn + ": " + ex.Message); }
        }

        static readonly Dictionary<string, DateTime> relayErrShown = new Dictionary<string, DateTime>();
        static void OnIsRelAck(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string err = J(d, "err") ?? "", what = J(d, "what") ?? "object", host = J(d, "host") ?? "the services host";
            HostResult(err.Length == 0 ? null : err);
            if (err.Length == 0) { Log.Write("APRS-IS: " + host + " sent " + what); Events.Publish(new Dictionary<string, object> { { "type", "isRelay" }, { "what", what }, { "host", host }, { "ok", true } }); return; }
            Log.Write("APRS-IS: " + host + " couldn't send " + what + ": " + err);
            lock (relayErrShown) { DateTime t; if (relayErrShown.TryGetValue(err, out t) && (DateTime.UtcNow - t).TotalMinutes < 10) return; relayErrShown[err] = DateTime.UtcNow; }
            Events.Publish(new Dictionary<string, object> { { "type", "isRelay" }, { "what", what }, { "host", host }, { "ok", false }, { "err", err } });
        }

        // ---- ICS forms between linked stations (3.8): delivered once each, with delivery and read receipts, and the
        // ICS-213 reply. Kept for catch-up like chat. Drafts stay on this station.
        static readonly object formGate = new object(); static List<Dictionary<string, object>> forms;
        static string FormsPath { get { return Path.Combine(Program.AppDataDir, "forms.json"); } }
        static List<Dictionary<string, object>> Forms()
        {
            if (forms != null) return forms;
            forms = new List<Dictionary<string, object>>();
            try { if (File.Exists(FormsPath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(FormsPath)) as object[]; if (a != null) forms = a.OfType<Dictionary<string, object>>().ToList(); } } catch { }
            return forms;
        }
        static void SaveForms() { lock (formGate) { try { while (forms.Count > 2000) forms.RemoveAt(0); var tmp = FormsPath + ".tmp"; File.WriteAllText(tmp, Program.Json.Serialize(forms)); if (File.Exists(FormsPath)) File.Replace(tmp, FormsPath, null); else File.Move(tmp, FormsPath); } catch (Exception ex) { Log.Write("Forms: couldn't save: " + ex.Message); } } }
        static Dictionary<string, object> FormById(string id) { lock (formGate) return Forms().FirstOrDefault(x => J(x, "id") == id); }
        static void FormEvent(Dictionary<string, object> f) { Events.Publish(new Dictionary<string, object> { { "type", "form" }, { "form", f } }); }
        static List<string> StrList(Dictionary<string, object> f, string k) { return (f.ContainsKey(k) ? f[k] as System.Collections.IEnumerable : null)?.Cast<object>().Select(Convert.ToString).ToList() ?? new List<string>(); }
        public static List<Dictionary<string, object>> FormList() { lock (formGate) return Forms().ToList(); }
        // Save a draft (no "to"), or send it.
        public static Dictionary<string, object> FormSave(Dictionary<string, object> b, bool send)
        {
            string type = J(b, "type") ?? ""; if (!System.Text.RegularExpressions.Regex.IsMatch(type, @"^[0-9A-Za-z]{2,6}$")) throw new Exception("Which form?");
            var data = b.ContainsKey("data") ? b["data"] as Dictionary<string, object> : null; if (data == null) throw new Exception("The form is empty.");
            string to = J(b, "to"); if (send && string.IsNullOrEmpty(to)) throw new Exception("Choose who it goes to.");
            if (send && !on) throw new Exception("Turn on linking first (Configuration, Connections): forms go to linked CommsUnits.");
            if (Program.Json.Serialize(data).Length > 200000) throw new Exception("The form is too large.");
            string id = J(b, "id"); Dictionary<string, object> f = string.IsNullOrEmpty(id) ? null : FormById(id);
            if (f != null && J(f, "dir") != "draft") { f = null; id = null; }       // a sent form is never changed: sending again makes a new one
            if (string.IsNullOrEmpty(id)) id = Guid.NewGuid().ToString("N").Substring(0, 16);
            long now = Jobs.Now();
            lock (formGate)
            {
                if (f == null) { f = new Dictionary<string, object> { { "id", id } }; Forms().Add(f); }
                f["type"] = type; f["data"] = data; f["ts"] = now; f["subject"] = J(b, "subject") ?? ""; f["from"] = MyId; f["fromName"] = MyName; f["fromCall"] = Station.Call() ?? "";
                f["dir"] = send ? "out" : "draft"; f["to"] = to ?? ""; f["toName"] = string.IsNullOrEmpty(to) ? "" : to == "*" ? "Everyone" : NameOf(to); f["acks"] = new List<string>(); f["reads"] = new List<string>();
            }
            SaveForms();
            if (send)
            {
                Originate("form", "chat", null, new Dictionary<string, object> { { "fid", id }, { "to", to }, { "type", type }, { "subject", J(f, "subject") }, { "data", data }, { "fn", MyName }, { "fc", Station.Call() ?? "" }, { "fts", now } }, "f:" + id);
                Log.Write("Forms: ICS-" + type + " \"" + J(f, "subject") + "\" sent to " + J(f, "toName"));
            }
            FormEvent(f); return f;
        }
        public static void FormDelete(string id) { lock (formGate) Forms().RemoveAll(x => J(x, "id") == id); SaveForms(); Events.Publish(new Dictionary<string, object> { { "type", "formGone" }, { "id", id } }); }
        public static Dictionary<string, object> FormRead(string id)
        {
            var f = FormById(id); if (f == null) throw new Exception("That form is gone.");
            if (J(f, "dir") != "in" || J(f, "readAt") != null) return f;
            lock (formGate) f["readAt"] = Jobs.Now(); SaveForms();
            if (on) Originate("formRead", "chat", null, new Dictionary<string, object> { { "fid", id }, { "to", J(f, "from") }, { "by", MyName } }, "fr:" + id + ":" + MyId);
            FormEvent(f); return f;
        }
        public static Dictionary<string, object> FormReply(string id, Dictionary<string, object> reply)
        {
            var f = FormById(id); if (f == null) throw new Exception("That form is gone.");
            if (J(f, "dir") != "in") throw new Exception("Only a form you received can be replied to.");
            if (reply == null || Program.Json.Serialize(reply).Length > 50000) throw new Exception("The reply is empty or too large.");
            if (!on) throw new Exception("Turn on linking first.");
            lock (formGate) { f["reply"] = reply; f["replyBy"] = MyName; f["replyAt"] = Jobs.Now(); }
            SaveForms();
            Originate("formReply", "chat", null, new Dictionary<string, object> { { "fid", id }, { "to", J(f, "from") }, { "reply", reply }, { "by", MyName }, { "at", Jobs.Now() } }, "fy:" + id + ":" + MyId);
            FormRead(id); FormEvent(f); return f;
        }
        static void OnForm(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null) return;
            string to = J(d, "to") ?? "*", id = J(d, "fid"); if ((to != "*" && to != MyId) || string.IsNullOrEmpty(id) || origin == MyId) return;
            Dictionary<string, object> f;
            lock (formGate)
            {
                if (Forms().Any(x => J(x, "id") == id)) f = null;
                else
                {
                    f = new Dictionary<string, object> { { "id", id }, { "type", J(d, "type") ?? "" }, { "subject", J(d, "subject") ?? "" }, { "data", d.ContainsKey("data") ? d["data"] : new Dictionary<string, object>() },
                        { "ts", L(d, "fts") > 0 ? L(d, "fts") : L(msg, "ts") }, { "got", Jobs.Now() }, { "from", origin }, { "fromName", J(d, "fn") ?? NameOf(origin) }, { "fromCall", J(d, "fc") ?? "" },
                        { "to", to }, { "toName", to == "*" ? "Everyone" : MyName }, { "dir", "in" } };
                    Forms().Add(f);
                }
            }
            if (f != null) { SaveForms(); Log.Write("Forms: ICS-" + J(f, "type") + " \"" + J(f, "subject") + "\" received from " + J(f, "fromName")); FormEvent(f); }
            Originate("formAck", "chat", null, new Dictionary<string, object> { { "fid", id }, { "to", origin }, { "by", MyName } }, "fk:" + id + ":" + MyId);   // delivered (again, if the first receipt was lost)
        }
        static void OnFormReceipt(Dictionary<string, object> msg, string kind)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            var f = FormById(J(d, "fid") ?? ""); if (f == null) return;
            string by = J(d, "by") ?? "?"; bool changed = false;
            lock (formGate)
            {
                if (kind == "formReply")
                {
                    if (!f.ContainsKey("replies")) f["replies"] = new List<object>();
                    var rs = (f["replies"] as System.Collections.IEnumerable).Cast<object>().ToList();
                    if (!rs.OfType<Dictionary<string, object>>().Any(x => J(x, "by") == by && L(x, "at") == L(d, "at"))) { rs.Add(new Dictionary<string, object> { { "by", by }, { "at", L(d, "at") }, { "reply", d.ContainsKey("reply") ? d["reply"] : null } }); f["replies"] = rs; changed = true; }
                    var reads = StrList(f, "reads"); if (!reads.Contains(by)) { reads.Add(by); f["reads"] = reads; }
                }
                if (J(f, "to") != "*" && J(f, "to") == J(msg, "o") && by != "?") f["toName"] = by;   // the name may not have been known when it was sent
                string k = kind == "formAck" ? "acks" : "reads";
                var l = StrList(f, k); if (!l.Contains(by)) { l.Add(by); f[k] = l; changed = true; }
                if (kind != "formAck") { var a = StrList(f, "acks"); if (!a.Contains(by)) { a.Add(by); f["acks"] = a; } }
            }
            if (changed) { SaveForms(); FormEvent(f); if (kind == "formReply") Log.Write("Forms: " + by + " replied to \"" + J(f, "subject") + "\""); }
        }
        public static Dictionary<string, object> SendChat(string to, string text)
        {
            if (!on) throw new Exception("Turn on linking first (Configuration, Connections).");
            text = (text ?? "").Trim(); if (text.Length == 0) throw new Exception("Type a message first."); if (text.Length > 2000) text = text.Substring(0, 2000);
            to = string.IsNullOrEmpty(to) ? "*" : to;
            var env = Originate("chat", "chat", null, new Dictionary<string, object> { { "to", to }, { "text", text }, { "fn", MyName }, { "fc", Station.Call() ?? "" } }, "c:");
            var e = new Dictionary<string, object> { { "id", J(env, "id") }, { "ts", L(env, "ts") }, { "from", MyId }, { "fromName", MyName }, { "fromCall", Station.Call() ?? "" }, { "to", to }, { "toName", to == "*" ? "Everyone" : NameOf(to) }, { "text", text }, { "dir", "out" }, { "acks", new List<object>() } };
            lock (chatGate) Chat().Add(e); SaveChat();
            Events.Publish(new Dictionary<string, object> { { "type", "chat" }, { "entry", e } });
            return e;
        }
        static void OnChat(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null) return;
            string to = J(d, "to") ?? "*", id = J(msg, "id"); if (to != "*" && to != MyId) return;
            lock (chatGate) { if (Chat().Any(x => J(x, "id") == id)) return; }
            var e = new Dictionary<string, object> { { "id", id }, { "ts", L(msg, "ts") }, { "from", origin }, { "fromName", J(d, "fn") ?? J(msg, "on") ?? "" }, { "fromCall", J(d, "fc") ?? "" }, { "to", to }, { "toName", to == "*" ? "Everyone" : MyName }, { "text", J(d, "text") ?? "" }, { "dir", "in" } };
            lock (chatGate) Chat().Add(e); SaveChat();
            Events.Publish(new Dictionary<string, object> { { "type", "chat" }, { "entry", e } });
            Originate("chatAck", "chat", null, new Dictionary<string, object> { { "ack", id }, { "to", origin }, { "by", MyName } }, "k:" + id + ":" + MyId);   // a receipt back to the sender
        }
        static void OnChatAck(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string ack = J(d, "ack"), by = J(d, "by") ?? ""; bool changed = false;
            lock (chatGate)
            {
                var e = Chat().FirstOrDefault(x => J(x, "id") == ack); if (e == null) return;
                var acks = (e.ContainsKey("acks") ? e["acks"] as System.Collections.IEnumerable : null)?.Cast<object>().Select(Convert.ToString).ToList() ?? new List<string>();
                if (!acks.Contains(by)) { acks.Add(by); e["acks"] = acks; changed = true; }
            }
            if (changed) { SaveChat(); Events.Publish(new Dictionary<string, object> { { "type", "chatAck" }, { "id", ack }, { "by", by } }); }
        }

        // ---- for the Connections page
        public static Dictionary<string, object> Get()
        {
            List<Dictionary<string, object>> ps, fs;
            lock (gate)
            {
                ps = peers.Values.Select(p => new Dictionary<string, object> { { "id", p.Id }, { "call", p.Call }, { "name", p.Name }, { "addr", p.Addr }, { "port", p.Port }, { "network", p.Network },
                    { "encrypt", p.Encrypt }, { "share", p.Share }, { "state", p.State }, { "error", p.Error }, { "rtt", p.Rtt }, { "since", p.Since }, { "in", p.In }, { "out", p.Out },
                    { "fingerprint", string.IsNullOrEmpty(p.Key) ? "" : Fingerprint(p.Key) } }).ToList();
                fs = found.Values.Where(f => !peers.ContainsKey(f.Id)).Select(f => new Dictionary<string, object> { { "id", f.Id }, { "call", f.Call }, { "name", f.Name }, { "addr", f.Addr }, { "port", f.Port } }).ToList();
            }
            // every CommsUnit in the mesh, with how far away it is and what it's doing
            var hops = Hops(); var ms = new List<Dictionary<string, object>>();
            lock (stations) foreach (var st in stations.Values)
            {
                var x = new Dictionary<string, object>(st); int h; x["reach"] = hops.TryGetValue(J(st, "id"), out h) ? (object)h : null;
                x["age"] = Jobs.Now() - L(st, "heard"); ms.Add(x);
            }
            return new Dictionary<string, object> { { "on", Enabled }, { "linkOn", Settings.Get("linkOn") == "true" }, { "signedOff", SignedOffAt }, { "listening", on }, { "port", MyPort }, { "name", MyName }, { "id", MyId }, { "peers", ps }, { "found", fs },
                { "gateway", GatewayId == null ? null : new Dictionary<string, object> { { "id", GatewayId }, { "name", NameOf(GatewayId) }, { "me", GatewayId == MyId }, { "reach", GatewayId == MyId || Hops().ContainsKey(GatewayId) } } },
                { "hostAct", HostActState() }, { "linkedCount", Hops().Keys.Count(x => x != MyId) },
                { "gwDecline", GwDeclined }, { "gwAlone", GwAlone },
                { "hostSelf", HostSelf }, { "hostChosen", HostChosen == null ? null : new Dictionary<string, object> { { "id", HostChosen }, { "name", NameOf(HostChosen) }, { "me", HostChosen == MyId }, { "by", HostChosenBy }, { "ok", HostPasses(HostChosen) } } },
                { "hostChecks", hostChecks }, { "hostCheckedAt", hostCheckedAt }, { "hostPick", Settings.Get("hostPick") ?? "" },
                { "nc", NcId == null ? null : new Dictionary<string, object> { { "id", NcId }, { "name", NameOf(NcId) }, { "me", NcId == MyId }, { "term", ncTerm } } },
                { "backup", BkId == null ? null : new Dictionary<string, object> { { "id", BkId }, { "name", NameOf(BkId) }, { "me", BkId == MyId } } },
                { "ncRequest", pendingReq == null ? null : NameOf(pendingReq) }, { "ncRequested", myReqTo != null && myReqTo == NcId },
                { "bkDecline", Settings.Get("bkDecline") == "true" }, { "objCall", ObjectCall() ?? "" }, { "objCallFrom", ObjectCallSource() },
                { "ownObjCall", Settings.Get("objCall") ?? "" }, { "ncObjCall", Settings.Get("ncObjCall") ?? "" },
                { "stations", ms.OrderBy(x => x["reach"] == null ? 99 : Convert.ToInt32(x["reach"])).ThenBy(x => J(x, "name")).ToList() }, { "latency", latency >= 0 ? (object)Math.Round(latency) : null } };
        }
        public static void Update(string id, Dictionary<string, object> b)
        {
            Peer p; lock (gate) peers.TryGetValue(id ?? "", out p); if (p == null) throw new Exception("That link isn't paired.");
            if (b.ContainsKey("network")) p.Network = J(b, "network");
            if (b.ContainsKey("encrypt")) p.Encrypt = J(b, "encrypt") == "True" || J(b, "encrypt") == "true";
            if (b.ContainsKey("addr")) p.Addr = J(b, "addr"); int port; if (int.TryParse(J(b, "port"), out port) && port > 0) p.Port = port;
            if (b.ContainsKey("name")) p.Name = J(b, "name");
            var sh = b.ContainsKey("share") ? b["share"] as Dictionary<string, object> : null; if (sh != null) foreach (var kv in sh) p.Share[kv.Key] = Convert.ToString(kv.Value);
            SavePeers(); Changed();
        }
        public static void Unpair(string id) { Peer p; lock (gate) { peers.TryGetValue(id ?? "", out p); peers.Remove(id ?? ""); } if (p != null && p.Sess != null) p.Sess.Close("unpaired"); SavePeers(); Changed(); }
        static long lastChanged;
        public static void Changed() { long n = Jobs.Now(); if (n - lastChanged < 200) return; lastChanged = n; Events.Publish(new Dictionary<string, object> { { "type", "links" } }); }
    }

    // ---------------------------------------------------------------- digipeater and IGate, run by CommsUnit
    // They work from what the TNC hears (Dire Wolf or a KISS TNC) and send through it, so they work with either.
    class RfPkt
    {
        static readonly System.Text.RegularExpressions.Regex Line = new System.Text.RegularExpressions.Regex(@"^\[0(\.\d+)?\]\s+([A-Z0-9\-]+)>([A-Z0-9\-]+)((?:,[A-Za-z0-9\-]+\*?)*):(.*)$");
        public string Src, Dst, Info; public List<string> Path; public int Used = -1;   // index of the last used digi
        public static RfPkt Parse(string text)
        {
            var m = Line.Match(text.TrimEnd()); if (!m.Success) return null;
            var p = new RfPkt { Src = m.Groups[2].Value.ToUpperInvariant(), Dst = m.Groups[3].Value.ToUpperInvariant(), Info = Unescape(m.Groups[5].Value), Path = new List<string>() };
            foreach (var d in m.Groups[4].Value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) { if (d.EndsWith("*")) p.Used = p.Path.Count; p.Path.Add(d.TrimEnd('*').ToUpperInvariant()); }
            return p;
        }
        // Dire Wolf shows unprintable bytes as <0xNN>; put them back.
        static string Unescape(string s) { return System.Text.RegularExpressions.Regex.Replace(s, @"<0x([0-9a-fA-F]{2})>", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString()); }
        public string PathText(bool withStar) { var o = new List<string>(); for (int i = 0; i < Path.Count; i++) o.Add(Path[i] + (withStar && i == Used ? "*" : "")); return string.Join(",", o); }
        public byte[] Frame()
        {
            var ms = new MemoryStream();
            ms.Write(ObjectBeacons.Addr(Dst, false, true), 0, 7);
            ms.Write(ObjectBeacons.Addr(Src, Path.Count == 0, false), 0, 7);
            for (int i = 0; i < Path.Count; i++) { var a = ObjectBeacons.Addr(Path[i], i == Path.Count - 1, false); if (i <= Used) a[6] |= 0x80; ms.Write(a, 0, 7); }   // H bit: already repeated
            ms.WriteByte(0x03); ms.WriteByte(0xF0);
            var ib = Encoding.GetEncoding(28591).GetBytes(Info); ms.Write(ib, 0, ib.Length);
            return ms.ToArray();
        }
    }

    static class Digi
    {
        public static string Mode { get { var v = Settings.Get("digiMode"); return v == "fill" || v == "wide" ? v : ""; } }
        public static string Detail = ""; public static long Count; public static long LastAt;
        static readonly Dictionary<string, long> seen = new Dictionary<string, long>();
        static readonly System.Text.RegularExpressions.Regex Wide = new System.Text.RegularExpressions.Regex(@"^WIDE([1-7])-([1-7])$");
        public static bool DireWolfDigiOn()
        {
            try { var p = Path.Combine(Program.ToolDir ?? "", "direwolf.conf"); return File.Exists(p) && File.ReadAllLines(p).Any(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*DIGIPEAT\s", System.Text.RegularExpressions.RegexOptions.IgnoreCase)); } catch { return false; }
        }
        public static void OnRf(string text)
        {
            string mode = Mode; if (mode == "") return;
            var p = RfPkt.Parse(text); if (p == null) return;
            string me = (Station.Call() ?? "").ToUpperInvariant(); if (me.Length == 0 || me == "N0CALL") return;
            if (p.Src == me) return;
            if (DireWolfDigiOn()) { Detail = "Dire Wolf's own digipeater is still on in direwolf.conf, so CommsUnit isn't repeating"; return; }
            int next = p.Used + 1; if (next >= p.Path.Count) return;
            string hop = p.Path[next];
            var aliases = (Settings.Get("digiAliases") ?? "").ToUpperInvariant().Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int maxN; if (!int.TryParse(Settings.Get("digiMaxHops"), out maxN) || maxN < 1) maxN = 2;
            if (hop == me || aliases.Contains(hop)) { p.Path[next] = me; p.Used = next; }
            else
            {
                var m = Wide.Match(hop); if (!m.Success) return;
                int n = int.Parse(m.Groups[1].Value), left = int.Parse(m.Groups[2].Value);
                if (left > n) return;                                      // not a valid New-N hop
                if (mode == "fill" ? !(n == 1 && left == 1) : n > maxN) return;
                if (p.Path.Count >= 8) return;
                // Traced, as Dire Wolf's TRACE does: put our call in front, used; count the hop down.
                p.Path.Insert(next, me);
                if (left - 1 > 0) { p.Path[next + 1] = "WIDE" + n + "-" + (left - 1); p.Used = next; }
                else { p.Path[next + 1] = "WIDE" + n; p.Used = next + 1; }
            }
            string key = p.Src + ">" + p.Dst + ":" + p.Info; long now = Jobs.Now();
            lock (seen)
            {
                long t; if (seen.TryGetValue(key, out t) && now - t < 30000) return;
                seen[key] = now; if (seen.Count > 500) foreach (var k in seen.Where(x => now - x.Value > 30000).Select(x => x.Key).ToList()) seen.Remove(k);
            }
            if (ObjectBeacons.SendFrame(p.Frame(), "a digipeated packet")) { Count++; LastAt = now; Detail = ""; Log.Write("Digipeated " + p.Src + ">" + p.Dst + "," + p.PathText(true)); Events.Publish(new Dictionary<string, object> { { "type", "digi" }, { "src", p.Src }, { "path", p.PathText(true) } }); }
        }
    }

    static class Igate
    {
        public static bool On { get { return Settings.Get("igOn") == "true"; } }
        public static bool TxOn { get { return Settings.Get("igTx") == "true"; } }
        public static long Up, Down; public static string Detail = "";
        static readonly Dictionary<string, long> seen = new Dictionary<string, long>(), heardRf = new Dictionary<string, long>(), sentRf = new Dictionary<string, long>();
        static long lastRfTx;
        public static bool DireWolfIgateOn()
        {
            try { var p = Path.Combine(Program.ToolDir ?? "", "direwolf.conf"); return File.Exists(p) && File.ReadAllLines(p).Any(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*IGSERVER\s", System.Text.RegularExpressions.RegexOptions.IgnoreCase)); } catch { return false; }
        }
        static readonly string[] NoGate = { "TCPIP", "TCPXX", "NOGATE", "RFONLY" };
        public static void OnRf(string text)
        {
            var p = RfPkt.Parse(text); if (p == null) return;
            long now = Jobs.Now();
            lock (heardRf) heardRf[p.Src] = now;
            if (!On) return;
            if (DireWolfIgateOn()) { Detail = "Dire Wolf's own IGate is still on in direwolf.conf, so CommsUnit isn't gating"; return; }
            if (p.Path.Any(d => NoGate.Contains(d) || d.StartsWith("Q"))) return;
            if (p.Info.Length == 0 || p.Info[0] == '}' || p.Info[0] == '?') return;   // third-party and general queries stay on RF
            string key = p.Src + ">" + p.Dst + ":" + p.Info;
            lock (seen) { long t; if (seen.TryGetValue(key, out t) && now - t < 30000) return; seen[key] = now; if (seen.Count > 1000) foreach (var k in seen.Where(x => now - x.Value > 30000).Select(x => x.Key).ToList()) seen.Remove(k); }
            string err = AprsIs.Gate(p.Src + ">" + p.Dst + (p.Path.Count > 0 ? "," + p.PathText(true) : "") + ":" + p.Info);
            if (err == null) { Up++; Detail = ""; } else Detail = err;
        }
        // From the internet to radio: messages for stations heard here by radio in the last 30 minutes.
        public static void OnIs(string line)
        {
            if (!On || !TxOn) return;
            int gt = line.IndexOf('>'), colon = line.IndexOf(':'); if (gt <= 0 || colon < gt) return;
            string src = line.Substring(0, gt).ToUpperInvariant(), info = line.Substring(colon + 1);
            if (info.Length < 11 || info[0] != ':' || info[10] != ':') return;
            string to = info.Substring(1, 9).Trim().ToUpperInvariant(); long now = Jobs.Now();
            string me = (Station.Call() ?? "").ToUpperInvariant();
            if (to == me || src == me || to.StartsWith("BLN") || to.StartsWith("NWS")) return;
            lock (heardRf)
            {
                long t; if (!heardRf.TryGetValue(to, out t) || now - t > 30 * 60000) return;   // not near us
                if (heardRf.TryGetValue(src, out t) && now - t < 30 * 60000) return;            // the sender is on RF too
                if (sentRf.TryGetValue(line, out t) && now - t < 5 * 60000) return;
                if (now - lastRfTx < 5000) return;                                              // at most one every 5 seconds
                sentRf[line] = now; lastRfTx = now;
            }
            string path = (Settings.Get("igTxPath") ?? "").Trim(); if (path.Length == 0) path = "WIDE1-1";
            // Third-party format: }SOURCE>DEST,TCPIP,OURCALL*:message
            int comma = line.IndexOf(',', gt); string dst = line.Substring(gt + 1, (comma > 0 && comma < colon ? comma : colon) - gt - 1);
            string third = "}" + src + ">" + dst + ",TCPIP," + me + "*:" + info;
            if (ObjectBeacons.SendPacket(me, path, third)) { Down++; Log.Write("IGate sent to radio: " + third); }
        }
    }

    // ---------------------------------------------------------------- CommsUnit's own lines, kept out of direwolf.conf (3.11)
    // Older versions kept three comment lines in Dire Wolf's file: the radio setup, the CAT push-to-talk settings and the
    // station location. They now live in CommsUnit's settings, per file. A file that still has them (from an older version,
    // or a restored backup) is moved over the first time it's read, so older settings always come in.
    static class ConfMeta
    {
        static readonly System.Text.RegularExpressions.Regex Tag = new System.Text.RegularExpressions.Regex(@"^#\s*(?:CommsUnit|Dire Wolf Studio) (CAT PTT|radio setup|location):\s*(.*)$");
        static string Key(string path) { return "confMeta:" + Path.GetFileName(path ?? "direwolf.conf").ToLowerInvariant(); }
        public static bool IsConf(string path) { return (path ?? "").EndsWith(".conf", StringComparison.OrdinalIgnoreCase); }
        static Dictionary<string, string> Get(string path)
        {
            try { var d = Program.Json.DeserializeObject(Settings.Get(Key(path)) ?? "{}") as Dictionary<string, object>; return (d ?? new Dictionary<string, object>()).ToDictionary(x => x.Key, x => Convert.ToString(x.Value)); }
            catch { return new Dictionary<string, string>(); }
        }
        static string Name(string tag) { return tag == "CAT PTT" ? "cat" : tag == "radio setup" ? "radio" : "location"; }
        // Takes the lines out of a file's text; returns the text without them, and what they said.
        public static string Strip(string text, out Dictionary<string, string> found)
        {
            found = new Dictionary<string, string>(); var keep = new List<string>();
            foreach (var l in (text ?? "").Replace("\r\n", "\n").Split('\n')) { var m = Tag.Match(l.TrimEnd('\r')); if (m.Success) found[Name(m.Groups[1].Value)] = m.Groups[2].Value.Trim(); else keep.Add(l); }
            return string.Join("\n", keep);
        }
        // What the page edits: the file's text with the lines put back in, where the page expects them.
        public static string Inject(string path, string text)
        {
            var m = Get(path); if (m.Count == 0) return text;
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n').ToList();
            Func<string, bool> isAdev = l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*ADEVICE\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Func<string, bool> isCh0 = l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*CHANNEL\s+0\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var head = new List<string>(); string v;
            if (m.TryGetValue("radio", out v) && v.Length > 0) head.Add("# CommsUnit radio setup: " + v);
            if (m.TryGetValue("location", out v) && v.Length > 0) head.Add("# CommsUnit location: " + v);
            if (head.Count > 0) { int at = lines.FindIndex(l => isAdev(l)); if (at < 0) at = lines.FindIndex(l => isCh0(l)); lines.InsertRange(at >= 0 ? at : 0, head); }
            if (m.TryGetValue("cat", out v) && v.Length > 0) { int c = lines.FindIndex(l => isCh0(l)); lines.Insert(c >= 0 ? c + 1 : lines.Count, "# CommsUnit CAT PTT: " + v); }
            return string.Join("\n", lines);
        }
        // Saving from the page: the lines it sent become the settings (a line it left out was removed there).
        public static string FromPage(string path, string text)
        {
            Dictionary<string, string> f; var clean = Strip(text, out f);
            Settings.Set(Key(path), Program.Json.Serialize(f));
            return clean;
        }
        // A file on disk that still has the lines: move them into the settings and take them out of the file.
        public static void Migrate(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                var raw = File.ReadAllText(path); Dictionary<string, string> f; var clean = Strip(raw, out f);
                if (f.Count == 0) return;
                var cur = Get(path); foreach (var kv in f) cur[kv.Key] = kv.Value;   // the file's lines win: they're from an older version or a restored backup
                Settings.Set(Key(path), Program.Json.Serialize(cur));
                try { File.Copy(path, path + ".before-3.11", true); } catch { }
                if (Program.IsWindows) clean = clean.Replace("\n", "\r\n");
                File.WriteAllText(path, clean, new UTF8Encoding(false));
                Log.Write("Moved CommsUnit's own lines (" + string.Join(", ", f.Keys) + ") out of " + Path.GetFileName(path) + " into CommsUnit's settings; the old file is " + Path.GetFileName(path) + ".before-3.11");
            }
            catch (Exception ex) { Log.Write("Couldn't move CommsUnit's lines out of " + path + ": " + ex.Message); }
        }
        public static string Value(string path, string name) { string v; return Get(path).TryGetValue(name, out v) ? v : null; }
    }
    static class DwConf
    {
        static readonly System.Text.RegularExpressions.Regex IgLine = new System.Text.RegularExpressions.Regex(@"^\s*(IGSERVER|IGLOGIN)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        public static bool HasIgate(string path)
        {
            try { return path != null && File.Exists(path) && File.ReadAllLines(path).Any(l => IgLine.IsMatch(l) && l.TrimStart().StartsWith("IGSERVER", StringComparison.OrdinalIgnoreCase)); } catch { return false; }
        }
        // Data connections are written as sections at the end of direwolf.conf. If a data radio's sound card isn't plugged
        // in, Dire Wolf would refuse to start at all, so APRS starts from a copy without that radio.
        public const string DataBegin = "# CommsUnit data connection:";
        public static string WithoutMissingData(string path, out List<string> skipped)
        {
            skipped = new List<string>();
            if (path == null || !File.Exists(path)) return null;
            var lines = File.ReadAllLines(path).ToList();
            if (!lines.Any(l => l.StartsWith(DataBegin))) return null;
            var names = new List<string>();
            try { var d = Devices.Get(); foreach (var key in new[] { "inputs", "outputs" }) { object v; if (d.TryGetValue(key, out v)) foreach (var x in (System.Collections.IEnumerable)v) { var dd = x as Dictionary<string, object>; if (dd != null) foreach (var k in new[] { "name", "full" }) { object nm; if (dd.TryGetValue(k, out nm) && nm != null) names.Add(nm.ToString()); } } } } catch { }
            bool any = false; bool skipping = false; string label = "";
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                if (l.StartsWith(DataBegin)) { skipping = false; label = l.Substring(DataBegin.Length).Trim(); continue; }
                if (l.StartsWith("# CommsUnit data connections end")) { skipping = false; continue; }
                var m = System.Text.RegularExpressions.Regex.Match(l, @"^\s*ADEVICE[1-9]\s+(""([^""]+)""|(\S+))", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    string dev = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                    int num; bool isNum = int.TryParse(dev, out num);
                    if (!isNum && names.Count > 0 && !names.Any(n => n.IndexOf(dev, StringComparison.OrdinalIgnoreCase) >= 0)) { skipping = true; skipped.Add(label); any = true; }
                }
                if (skipping && !l.TrimStart().StartsWith("#")) lines[i] = "# (sound card not plugged in) " + l;
            }
            if (!any) return null;
            string outp = Path.Combine(Program.AppDataDir, "direwolf-running.conf");
            File.WriteAllLines(outp, new[] { "# Made by CommsUnit from " + path + " without data radios whose sound card isn't plugged in. Edit the original, not this copy." }.Concat(lines));
            return outp;
        }
        // A copy of the config with the igate lines turned into comments, so Dire Wolf makes no internet connection.
        public static string WithoutIgate(string path)
        {
            var lines = File.ReadAllLines(path).Select(l => IgLine.IsMatch(l) ? "# (off while working offline) " + l : l);
            string outp = Path.Combine(Program.AppDataDir, "direwolf-offline.conf");
            File.WriteAllLines(outp, new[] { "# Made by CommsUnit from " + path + " while working offline. Edit the original, not this copy." }.Concat(lines));
            return outp;
        }
    }

    static class Net
    {
        // TCP keepalive (3.15): a feed whose far end went away without closing (a network outage, a rebooted Pi) is noticed
        // in about a minute, and the feed reconnects by itself, even on a quiet feed that legitimately sends nothing for a while.
        public static void KeepAlive(TcpClient c)
        {
            try
            {
                var so = c.Client; so.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                var v = new byte[12]; BitConverter.GetBytes(1u).CopyTo(v, 0); BitConverter.GetBytes(30000u).CopyTo(v, 4); BitConverter.GetBytes(5000u).CopyTo(v, 8);
                if (Program.IsWindows) so.IOControl(IOControlCode.KeepAliveValues, v, null);   // first probe after 30 s idle, then every 5 s
            }
            catch { }
        }

        static readonly object gate = new object();
        class Svc { public DateTime Ok, Fail; public string Err = ""; }
        static readonly Dictionary<string, Svc> svcs = new Dictionary<string, Svc>();
        static Timer timer;
        static bool online = true; static DateTime since = DateTime.UtcNow;
        public static void Init() { timer = new Timer(_ => Probe(), null, 15000, 60000); }
        // Working offline (your choice): CommsUnit makes no internet connections at all until you turn it off.
        public static bool OfflineMode { get { return Settings.Get("offlineMode") == "true"; } }
        public static void Guard() { if (OfflineMode) throw new Exception("working offline"); }
        public static void SetOffline(bool off)
        {
            if (off == OfflineMode) return;
            Settings.Set("offlineMode", off ? "true" : "false");
            Log.Write(off ? "Working offline: no internet connections until you turn this off" : "Back online: internet connections allowed again");
            Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", online }, { "offline", off }, { "ts", Jobs.Now() } });
            AprsIs.Reconnect();
            if (Jobs.TncRunning && DwConf.HasIgate(Jobs.TncConfPath())) ThreadPool.QueueUserWorkItem(_ => Jobs.RestartTnc(off ? "working offline: Dire Wolf's igate is off" : "back online: Dire Wolf's igate is on again"));
        }
        // The buttons on the Network page.
        public static string Act(string what)
        {
            bool needsNet = what == "aprsis" || what == "radar" || what == "alerts" || what == "faa" || what == "lightlist" || what == "igate" || what == "tiles";
            if (needsNet && OfflineMode) throw new Exception("Not available while you're working offline.");
            switch (what)
            {
                case "aprsis": if (Settings.Get("aprsis") != "true") throw new Exception("APRS-IS is turned off in Configuration."); AprsIs.Reconnect(); return "Reconnecting to APRS-IS";
                case "radar": case "alerts": Weather.ForceRefresh(); return "Getting the latest weather";
                case "tiles": return "Refreshing the map in view";
                case "faa": AcRegistry.CheckNow(); return "Checking for a newer FAA registry";
                case "lightlist": ThreadPool.QueueUserWorkItem(_ => LightList.Refresh()); return "Checking for a newer Light List";
                case "igate":
                    if (!Jobs.TncRunning) throw new Exception("Start the TNC first: Dire Wolf runs the igate.");
                    ThreadPool.QueueUserWorkItem(_ => Jobs.RestartTnc("reconnecting Dire Wolf's igate")); return "Restarting Dire Wolf to reconnect its igate";
                case "adsb": Adsb.Reconnect(); return "Reconnecting to the aircraft source";
                case "ais": Ais.Apply(); return "Reconnecting to the ship source";
                case "tnc": if (Jobs.TncRunning) { ThreadPool.QueueUserWorkItem(_ => Jobs.RestartTnc("restarted from the Network page")); return "Restarting the TNC"; } Jobs.StartTnc(); return "Starting the TNC";
            }
            if (what.StartsWith("feed:")) { Adsb.Feeds.StartAll(); return "Reconnecting the aircraft lists"; }
            throw new Exception("Unknown action");
        }
        static Svc Get(string n) { Svc s; if (!svcs.TryGetValue(n, out s)) svcs[n] = s = new Svc(); return s; }
        public static void Ok(string name) { if (Links.NetRelayed) { lock (gate) Get(name).Err = "through the services host"; return; } lock (gate) Get(name).Ok = DateTime.UtcNow; SetOnline(true); }   // relayed data doesn't mean this station's internet works
        public static void Fail(string name, string err) { lock (gate) { var s = Get(name); s.Fail = DateTime.UtcNow; s.Err = err ?? ""; } }
        public static bool Online { get { return online; } }
        static DateTime LastAnyOk() { lock (gate) return svcs.Values.Select(s => s.Ok).DefaultIfEmpty(DateTime.MinValue).Max(); }
        static void SetOnline(bool on)
        {
            bool changed; lock (gate) { changed = online != on; if (changed) { online = on; since = DateTime.UtcNow; } }
            if (!changed) return;
            Log.Write(on ? "Internet is back" : "Internet unreachable: using saved data");
            Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", on }, { "ts", Jobs.Now() } });
        }
        static int probing;
        static void Probe()
        {
            if (OfflineMode || Demo.Playing) return;
            if ((DateTime.UtcNow - LastAnyOk()).TotalSeconds < 120) return;
            if (Interlocked.Exchange(ref probing, 1) == 1) return;
            try
            {
                using (var c = new TcpClient())
                {
                    var ar = c.BeginConnect(Settings.Get("netProbeHost") ?? "tile.openstreetmap.org", 443, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(6000) && c.Connected) { c.EndConnect(ar); Ok("probe"); }
                    else throw new Exception("no answer");
                }
            }
            catch (Exception ex) { Fail("probe", ex.Message); SetOnline(false); }
            finally { Interlocked.Exchange(ref probing, 0); }
        }
        static object Row(string name, string label, string state, string detail, string saved)
        {
            if (OfflineMode && state != "unused") { state = "paused"; detail = "Paused: you're working offline"; }
            Svc s; lock (gate) svcs.TryGetValue(name, out s);
            return new Dictionary<string, object> { { "name", name }, { "label", label }, { "state", state }, { "detail", detail ?? "" }, { "saved", saved ?? "" },
                { "ok", s == null || s.Ok == DateTime.MinValue ? (object)null : Jobs.Epoch(s.Ok) }, { "fail", s == null || s.Fail == DateTime.MinValue ? (object)null : Jobs.Epoch(s.Fail) }, { "err", s == null ? "" : s.Err } };
        }
        static string Svc2(string name, bool used)
        {
            if (!used) return "unused";
            Svc s; lock (gate) svcs.TryGetValue(name, out s);
            if (s == null || (s.Ok == DateTime.MinValue && s.Fail == DateTime.MinValue)) return online ? "idle" : "down";
            if (s.Fail > s.Ok) return "down";
            return "ok";
        }
        static string Age(DateTime t) { if (t == DateTime.MinValue) return ""; var m = (DateTime.UtcNow - t).TotalMinutes; return m < 1 ? "just now" : m < 60 ? (int)m + " min ago" : m < 2880 ? (int)(m / 60) + " h ago" : (int)(m / 1440) + " days ago"; }
        static DateTime tileStatAt; static string tileStat = "";
        static string TileStat()
        {
            if ((DateTime.UtcNow - tileStatAt).TotalSeconds < 60) return tileStat;
            tileStatAt = DateTime.UtcNow;
            try { var d = new DirectoryInfo(Path.Combine(Program.AppDataDir, "tiles")); if (!d.Exists) return tileStat = "none yet"; var f = d.GetFiles("*.png", SearchOption.AllDirectories); tileStat = f.Length.ToString("N0") + " saved, " + (f.Sum(x => x.Length) / 1048576.0).ToString("0.#") + " MB"; }
            catch { tileStat = ""; }
            return tileStat;
        }
        public static Dictionary<string, object> Status()
        {
            var rows = new List<object>();
            bool isOn = Settings.Get("aprsis") == "true";
            rows.Add(Row("aprsis", "APRS-IS (stations, objects, messages by internet)", !isOn ? "unused" : AprsIs.State == "offline" ? "paused" : AprsIs.State == "connected" ? "ok" : AprsIs.State == "connecting" ? "idle" : "down",
                isOn ? (AprsIs.State == "connected" ? "Connected to " + AprsIs.Server + (AprsIs.Verified ? ", can send" : ", receive only") : AprsIs.Detail) : "Turned off",
                File.Exists(Path.Combine(Program.AppDataDir, "aprsis-cache.txt")) ? File.ReadAllLines(Path.Combine(Program.AppDataDir, "aprsis-cache.txt")).Length + " stations and objects, saved " + Age(File.GetLastWriteTimeUtc(Path.Combine(Program.AppDataDir, "aprsis-cache.txt"))) : ""));
            if (Links.NetViaHost || (!online && Links.CanRelayNet)) rows.Add(Row("relay", "Through the services host (" + (Links.NetRelayHost.Length > 0 ? Links.NetRelayHost : "linked") + ")", Links.NetViaHost ? "ok" : Links.NetRelayErr.Length > 0 ? "down" : "idle",
                Links.NetViaHost ? "Map tiles, radar, lightning and warnings come through it: " + Links.NetRelayCount + " items, " + (Links.NetRelayBytes / 1048576.0).ToString("0.0") + " MB" : Links.NetRelayErr.Length > 0 ? Links.NetRelayErr : "Used when this station has no internet", ""));
            rows.Add(Row("tiles", "Map tiles (OpenStreetMap)", Svc2("tiles", true), "", TileStat()));
            rows.Add(Row("radar", "Weather radar (NWS, through Iowa Environmental Mesonet)", Svc2("radar", Weather.RadarUsed), Weather.RadarUsed ? "" : "Weather is off on the map", Weather.RadarSaved()));
            bool ltgUsed = (DateTime.UtcNow - Weather.LtgAt).TotalMinutes < 30;
            rows.Add(Row("lightning", "Lightning (NOAA nowCOAST)", Svc2("lightning", ltgUsed), ltgUsed ? "" : "Lightning is off on the map", ""));
            rows.Add(Row("alerts", "Weather warnings (National Weather Service)", Svc2("alerts", Weather.AlertsUsed), Weather.AlertsUsed ? "" : "Warnings are off on the map", Weather.AlertsSaved()));
            var faa = Path.Combine(Program.AppDataDir, "faa-registry.tsv");
            rows.Add(Row("faa", "FAA aircraft registry", Svc2("faa", AcRegistry.State == "downloading" || File.Exists(faa)), AcRegistry.State == "downloading" ? "Downloading" : "Checked monthly", File.Exists(faa) ? "Saved " + Age(File.GetLastWriteTimeUtc(faa)) + ", " + (new FileInfo(faa).Length / 1048576.0).ToString("0") + " MB" : ""));
            rows.Add(Row("lightlist", "Coast Guard Light List (buoys and lights)", Svc2("lightlist", LightList.Count > 0 || LightList.State == "downloading"), LightList.State == "downloading" ? "Downloading " + LightList.Detail : LightList.Districts.Length > 0 ? "District " + LightList.Districts + ", checked weekly" : "", LightList.Count > 0 ? LightList.Count.ToString("N0") + " aids, saved " + Age(LightList.Fetched) : ""));
            foreach (var nm in Links.XferNames())
            {
                var x = Links.XferOf(nm); if (x == null) continue; string what = nm == "faa" ? "FAA registry" : nm == "lightlist" ? "Light List" : "A" + Links.WhatOf(nm).Substring(1);
                string det = x.State == "copying" ? (x.Next * 100 / Math.Max(1, x.Chunks)) + "% of " + (x.Size / 1048576.0).ToString("0.0") + " MB over the links"
                    : x.State == "done" ? "Copy of " + new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(x.Ts).ToLocalTime().ToString("d MMM yyyy") + " received " + x.Done.ToLocalTime().ToString("HH:mm") : x.State.Replace("stopped: ", "Stopped: ");
                rows.Add(Row("share:" + nm, what + " from " + x.From, x.State == "copying" ? "copying" : x.State == "done" ? "ok" : "down", det, ""));
            }
            string conf = Jobs.TncConfPath(); bool ig = DwConf.HasIgate(conf);
            rows.Add(Row("igate", "Dire Wolf igate", !ig ? "unused" : !Jobs.TncRunning ? "idle" : Svc2("igate", true), !ig ? "No igate in direwolf.conf" : !Jobs.TncRunning ? "Runs when the TNC is started" : "", ""));
            rows.Add(Row("actypes", "Aircraft types (hexdb.io)", Svc2("actypes", AcTypes.Enabled && (AcTypes.Lookups > 0 || svcs.ContainsKey("actypes"))), AcTypes.Enabled ? "Each aircraft looked up once, for its shape on the map" : "Turned off in Configuration", AcTypes.Count > 0 ? AcTypes.Count.ToString("N0") + " aircraft types saved" : ""));
            rows.Add(Row("github", "GitHub (SDR decoder downloads)", Svc2("github", svcs.ContainsKey("github")), "Only when you install SDR tools", ""));
            var local = new List<object>();
            // Each local source: is it set up, connected, and has data arrived recently? ("quiet" thresholds suit each kind of source)
            Func<string, string, string, string, DateTime, int, string, Dictionary<string, object>> L = (key, label, st, detail, last, quietSec, act) =>
            {
                string state = st == "connected" ? "ok" : st == "off" ? "unused" : st == "connecting" ? "idle" : "down";
                if (state == "ok" && quietSec > 0 && (last == DateTime.MinValue ? (DateTime.UtcNow - Program.Started).TotalSeconds > quietSec : (DateTime.UtcNow - last).TotalSeconds > quietSec)) { state = "quiet"; detail = "No data for " + Age(last == DateTime.MinValue ? Program.Started : last).Replace(" ago", ""); }
                return new Dictionary<string, object> { { "key", key }, { "label", label }, { "state", state }, { "detail", detail ?? "" }, { "last", last == DateTime.MinValue ? (object)null : Jobs.Epoch(last) }, { "act", act } };
            };
            bool tnc = Jobs.TncRunning;
            local.Add(L("tnc", "Radio (Dire Wolf TNC)", tnc ? "connected" : "off", tnc ? (Jobs.LastRx == DateTime.MinValue ? "Running, nothing heard yet" : "Running") : "Stopped", Jobs.LastRx, 0, "tnc"));
            if (Adsb.Source != "off") local.Add(L("adsb", "Aircraft: " + (Adsb.Source == "sdr" ? "SDR on this computer" : Adsb.Detail.Length > 0 && Adsb.State == "connected" ? Adsb.Detail : "main source"), Adsb.State, Adsb.State == "connected" ? "" : Adsb.Detail, Adsb.LastData, 120, "adsb"));
            foreach (var f in Adsb.Feeds.Snapshot(true).Cast<Dictionary<string, object>>())
            {
                if (!Convert.ToBoolean(f["on"])) continue;
                object ago = f.ContainsKey("ago") ? f["ago"] : null; var last = ago == null ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(-Convert.ToDouble(ago));
                local.Add(L("feed:" + f["id"], "Aircraft" + (Convert.ToBoolean(f["uat"]) ? " (978)" : "") + ": " + (Convert.ToString(f["type"]) == "json" ? Convert.ToString(f["url"]) : Convert.ToString(f["host"]) + ":" + Convert.ToString(f["port"])), Convert.ToString(f["state"]), Convert.ToString(f["state"]) == "connected" ? "" : Convert.ToString(f["detail"]), last, 60, "feed:" + f["id"]));
            }
            if (Ais.Source != "off") local.Add(L("ais", "Ships: " + (Ais.Source == "sdr" ? "SDR on this computer" : "AIS"), Ais.State, Ais.State == "connected" ? "" : Ais.Detail, Ais.LastData, 600, "ais"));
            return new Dictionary<string, object> { { "online", online }, { "offline", OfflineMode }, { "viaHost", Links.NetViaHost ? Links.NetRelayHost : "" }, { "igate", ig }, { "tnc", tnc }, { "since", Jobs.Epoch(since) }, { "services", rows }, { "local", local }, { "demo", Demo.Status() } };
        }
    }

    // ---------------------------------------------------------------- Weather: radar tiles and NWS warnings, kept for offline use
    static class Weather
    {
        static string Dir { get { return Path.Combine(Program.AppDataDir, "weather"); } }
        static readonly System.Text.RegularExpressions.Regex Rx = new System.Text.RegularExpressions.Regex(@"^/wx/(nexrad-n0q-900913(?:-m(?:05|10|15|20|25|30|35|40|45|50)m)?)/(\d{1,2})/(\d{1,7})/(\d{1,7})\.png$");
        public static DateTime RadarAt, AlertsAt; public static bool RadarUsedFlag, AlertsUsedFlag;
        public static bool RadarUsed { get { return RadarUsedFlag || (DateTime.UtcNow - RadarAt).TotalMinutes < 30; } }
        public static bool AlertsUsed { get { return AlertsUsedFlag || (DateTime.UtcNow - AlertsAt).TotalMinutes < 30; } }
        static string Base { get { var v = Settings.Get("wxRadarBase"); return string.IsNullOrEmpty(v) ? "https://mesonet.agron.iastate.edu/cache/tile.py/1.0.0/" : v; } }
        static string NwsBase { get { var v = Settings.Get("wxNwsBase"); return string.IsNullOrEmpty(v) ? "https://api.weather.gov" : v.TrimEnd('/'); } }
        static string Ua { get { return "CommsUnit/" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + " (github.com/WA7JH/commsunit)"; } }
        static byte[] Http(string url, string accept)
        {
            Links.NetRelayed = false;
            if (url.StartsWith("file:")) return File.ReadAllBytes(new Uri(url).LocalPath);
            Net.Guard();
            if (!Net.Online && Links.CanRelayNet) { var rd = Links.NetGet(url, accept); Links.NetRelayed = true; return rd; }   // no internet here: through the services host
            try { return HttpHere(url, accept); }
            catch { if (!Links.CanRelayNet) throw; var rd = Links.NetGet(url, accept); Links.NetRelayed = true; return rd; }
        }
        static byte[] HttpHere(string url, string accept)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = Ua; rq.Timeout = 15000; rq.ReadWriteTimeout = 15000;
            if (rq.RequestUri.IsLoopback) rq.Proxy = null;
            rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; if (accept != null) rq.Accept = accept;
            using (var rs = (HttpWebResponse)rq.GetResponse()) using (var ms = new MemoryStream()) { rs.GetResponseStream().CopyTo(ms); return ms.ToArray(); }
        }
        // A radar tile: fresh if fetched in the last 4 minutes, otherwise fetched again; when that fails, the saved copy (any age).
        public static void Tile(string path, Stream s)
        {
            var m = Rx.Match(path);
            if (!m.Success || int.Parse(m.Groups[2].Value) > 12) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no such tile")); return; }
            RadarAt = DateTime.UtcNow;
            string layer = m.Groups[1].Value, file = Path.Combine(Dir, "radar", layer, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value + ".png");
            var rec = Demo.RadarTile(layer, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value);
            if (rec != null) { if (rec.Length == 0) HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("not in the recording")); else HttpServer.Send(s, 200, "image/png", rec); return; }
            try { if (File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalMinutes < 4 && DateTime.UtcNow > forceUntil) { HttpServer.Send(s, 200, "image/png", File.ReadAllBytes(file)); return; } } catch { }
            try
            {
                var data = Http(Base + layer + "/" + m.Groups[2].Value + "/" + m.Groups[3].Value + "/" + m.Groups[4].Value + ".png", null);
                Net.Ok("radar");
                try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file, data); } catch { }
                HttpServer.Send(s, 200, "image/png", data);
            }
            catch (Exception ex)
            {
                Net.Fail("radar", ex.Message);
                if (File.Exists(file)) { HttpServer.Send(s, 200, "image/png", File.ReadAllBytes(file)); return; }
                HttpServer.Send(s, 502, "text/plain", Encoding.ASCII.GetBytes("radar unavailable"));
            }
        }
        // ---- Lightning: NOAA nowCOAST's 15-minute lightning strike density (about an 8 km grid, the Americas and Pacific),
        // fetched as map tiles from its WMS and kept for offline use like the radar.
        static readonly System.Text.RegularExpressions.Regex LtgRx = new System.Text.RegularExpressions.Regex(@"^/wxl/(\d{1,2})/(\d{1,7})/(\d{1,7})\.png$");
        static string LtgBase { get { var v = Settings.Get("wxLtgBase"); return string.IsNullOrEmpty(v) ? "https://nowcoast.noaa.gov/geoserver/observations/lightning_detection/ows" : v; } }
        static string ltgLayer; static DateTime ltgLayerAt;
        static readonly byte[] EmptyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
        // The layer's name is read from the service's own list once a day, so a rename at NOAA doesn't break it.
        static string LtgLayer()
        {
            var fixedName = Settings.Get("wxLtgLayer"); if (!string.IsNullOrEmpty(fixedName)) return fixedName;
            if (ltgLayer != null && (DateTime.UtcNow - ltgLayerAt).TotalHours < 24) return ltgLayer;
            try
            {
                var xml = Encoding.UTF8.GetString(Http(LtgBase + "?service=WMS&version=1.1.1&request=GetCapabilities", "application/xml"));
                var names = System.Text.RegularExpressions.Regex.Matches(xml, @"<Name>([^<]+)</Name>").Cast<System.Text.RegularExpressions.Match>().Select(x => x.Groups[1].Value.Trim()).ToList();
                var pick = names.FirstOrDefault(n => n.IndexOf("lightning", StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("density", StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? names.FirstOrDefault(n => n.IndexOf("lightning", StringComparison.OrdinalIgnoreCase) >= 0 && n.Contains("_"));
                if (pick != null) { ltgLayer = pick; ltgLayerAt = DateTime.UtcNow; return pick; }
            }
            catch { }
            return ltgLayer ?? "ldn_lightning_strike_density";
        }
        public static DateTime LtgAt;
        public static void LightningTile(string path, Stream s)
        {
            var m = LtgRx.Match(path);
            int z = m.Success ? int.Parse(m.Groups[1].Value) : 99;
            if (z > 10) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no such tile")); return; }
            LtgAt = DateTime.UtcNow;
            int x = int.Parse(m.Groups[2].Value), y = int.Parse(m.Groups[3].Value);
            string file = Path.Combine(Dir, "lightning", z.ToString(), x.ToString(), y + ".png");
            try { if (File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalMinutes < 4 && DateTime.UtcNow > forceUntil) { HttpServer.Send(s, 200, "image/png", File.ReadAllBytes(file)); return; } } catch { }
            try
            {
                // the tile's corners in Web Mercator metres
                double n = Math.Pow(2, z), w = 40075016.68557849 / n, o = 20037508.342789244;
                double minx = -o + x * w, maxx = minx + w, maxy = o - y * w, miny = maxy - w;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string url = LtgBase + "?service=WMS&version=1.1.1&request=GetMap&layers=" + Uri.EscapeDataString(LtgLayer()) + "&styles=&srs=EPSG:3857&bbox="
                    + string.Join(",", new[] { minx, miny, maxx, maxy }.Select(v => v.ToString("0.###", inv))) + "&width=256&height=256&format=image/png&transparent=true";
                var data = Http(url, "image/png");
                if (data.Length < 8 || data[0] != 0x89 || data[1] != 0x50) { ltgLayerAt = DateTime.MinValue; throw new Exception("NOAA lightning service answered: " + Encoding.UTF8.GetString(data, 0, Math.Min(200, data.Length))); }
                Net.Ok("lightning");
                try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file, data); } catch { }
                HttpServer.Send(s, 200, "image/png", data);
            }
            catch (Exception ex)
            {
                Net.Fail("lightning", ex.Message);
                // Saved lightning shows while offline only while it's under 30 minutes old, so old strikes don't look current.
                if (File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalMinutes < 30) { HttpServer.Send(s, 200, "image/png", File.ReadAllBytes(file)); return; }
                HttpServer.Send(s, 200, "image/png", EmptyPng);
            }
        }
        // Where the busiest lightning is in a map view (for the flashing bolts), and the nearest lightning to a point
        // (for the distance line). Reads one NOAA picture of the area and looks at its colored pixels.
        class LtgView { public DateTime At; public List<double[]> Px = new List<double[]>(); public int W, H; }
        static readonly Dictionary<string, LtgView> ltgViews = new Dictionary<string, LtgView>();
        static DateTime ltgNearAt = DateTime.MinValue;   // last time lightning was inside 10 miles of your station
        static double Y3857(double lat) { lat = Math.Max(-85, Math.Min(85, lat)); return Math.Log(Math.Tan(Math.PI / 4 + lat * Math.PI / 360)) * 6378137; }
        static double Lat3857(double y) { return (2 * Math.Atan(Math.Exp(y / 6378137)) - Math.PI / 2) * 180 / Math.PI; }
        static LtgView LtgRead(double s, double w, double n, double e)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string key = string.Join(",", new[] { s, w, n, e }.Select(v => v.ToString("0.00", inv)));
            LtgView v0;
            lock (ltgViews) { if (ltgViews.TryGetValue(key, out v0) && (DateTime.UtcNow - v0.At).TotalMinutes < 4 && DateTime.UtcNow > forceUntil) return v0; }
            double minx = w * 20037508.342789244 / 180, maxx = e * 20037508.342789244 / 180, miny = Y3857(s), maxy = Y3857(n);
            int W = 512, H = Math.Max(64, Math.Min(768, (int)Math.Round(512 * (maxy - miny) / Math.Max(1, maxx - minx))));
            string url = LtgBase + "?service=WMS&version=1.1.1&request=GetMap&layers=" + Uri.EscapeDataString(LtgLayer()) + "&styles=&srs=EPSG:3857&bbox="
                + string.Join(",", new[] { minx, miny, maxx, maxy }.Select(x => x.ToString("0.###", inv))) + "&width=" + W + "&height=" + H + "&format=image/png&transparent=true";
            try
            {
                var data = Http(url, "image/png");
                if (data.Length < 8 || data[0] != 0x89) throw new Exception("not a picture");
                Net.Ok("lightning");
                var v = new LtgView { At = DateTime.UtcNow, W = W, H = H };
                using (var ms = new MemoryStream(data)) using (var bmp = new System.Drawing.Bitmap(ms))
                    for (int y = 0; y < bmp.Height; y += 2) for (int x = 0; x < bmp.Width; x += 2)
                    {
                        var c = bmp.GetPixel(x, y); if (c.A < 60) continue;
                        double lon = (minx + (x + .5) / bmp.Width * (maxx - minx)) * 180 / 20037508.342789244, lat = Lat3857(maxy - (y + .5) / bmp.Height * (maxy - miny));
                        v.Px.Add(new[] { lat, lon, x, y });
                    }
                lock (ltgViews) { if (ltgViews.Count > 40) ltgViews.Clear(); ltgViews[key] = v; }
                return v;
            }
            catch (Exception ex)
            {
                Net.Fail("lightning", ex.Message);
                lock (ltgViews) { if (ltgViews.TryGetValue(key, out v0) && (DateTime.UtcNow - v0.At).TotalMinutes < 30) return v0; }
                return null;
            }
        }
        public static Dictionary<string, object> LightningSpots(double s, double w, double n, double e, double lat, double lon)
        {
            LtgAt = DateTime.UtcNow;
            var res = new Dictionary<string, object>();
            var spots = new List<object>();
            if (!double.IsNaN(s) && n > s && e > w && n - s < 40 && e - w < 60)
            {
                var v = LtgRead(s, w, n, e);
                if (v != null)
                {
                    // count colored pixels in 32 px cells; keep the busiest cells, spread apart
                    var cells = v.Px.GroupBy(p => ((int)p[2] / 32) * 1000 + (int)p[3] / 32).Select(g => new { n = g.Count(), lat = g.Average(p => p[0]), lon = g.Average(p => p[1]), cx = g.Average(p => p[2]), cy = g.Average(p => p[3]) })
                        .Where(c => c.n >= 12).OrderByDescending(c => c.n).ToList();
                    var keep = cells.Take(0).ToList();
                    foreach (var c in cells) { if (keep.Count >= 8) break; if (keep.All(k => Math.Abs(k.cx - c.cx) + Math.Abs(k.cy - c.cy) > 90)) keep.Add(c); }
                    foreach (var c in keep) spots.Add(new Dictionary<string, object> { { "lat", Math.Round(c.lat, 4) }, { "lon", Math.Round(c.lon, 4) }, { "n", c.n } });
                    res["at"] = Jobs.Epoch(v.At);
                }
            }
            res["spots"] = spots;
            if (!double.IsNaN(lat) && !double.IsNaN(lon))
            {
                // about 55 miles each way around your station, enough for the 30 mile ring
                double dLat = .8, dLon = .8 / Math.Max(.2, Math.Cos(lat * Math.PI / 180));
                var v = LtgRead(lat - dLat, lon - dLon, lat + dLat, lon + dLon);
                if (v != null)
                {
                    double best = double.MaxValue; double[] bp = null;
                    foreach (var p in v.Px) { double d = Miles(lat, lon, p[0], p[1]); if (d < best) { best = d; bp = p; } }
                    if (bp != null)
                    {
                        double y = Math.Sin((bp[1] - lon) * Math.PI / 180) * Math.Cos(bp[0] * Math.PI / 180), x = Math.Cos(lat * Math.PI / 180) * Math.Sin(bp[0] * Math.PI / 180) - Math.Sin(lat * Math.PI / 180) * Math.Cos(bp[0] * Math.PI / 180) * Math.Cos((bp[1] - lon) * Math.PI / 180);
                        double brg = (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
                        if (best < 10 && v.At > ltgNearAt) ltgNearAt = v.At;
                        res["near"] = new Dictionary<string, object> { { "mi", Math.Round(best, 1) }, { "brg", Math.Round(brg) }, { "lat", Math.Round(bp[0], 4) }, { "lon", Math.Round(bp[1], 4) } };
                    }
                    res["checked"] = Jobs.Epoch(v.At);
                }
                var ts = Tempest.NearStrike();
                if (ts != null)
                {
                    double mi = ts[1] * 0.621371;
                    res["tempest"] = new Dictionary<string, object> { { "mi", Math.Round(mi, 1) }, { "at", (long)ts[0] } };
                    var at = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ts[0]);
                    if (mi < 10 && at > ltgNearAt) ltgNearAt = at;
                }
                if (ltgNearAt > DateTime.MinValue) res["within10At"] = Jobs.Epoch(ltgNearAt);
            }
            return res;
        }
        static double Miles(double a1, double o1, double a2, double o2)
        {
            double r = 3958.8, p1 = a1 * Math.PI / 180, p2 = a2 * Math.PI / 180, dp = p2 - p1, dl = (o2 - o1) * Math.PI / 180;
            double h = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
            return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(h)));
        }
        public static byte[] FetchTile(string layer, int z, int x, int y)
        {
            var data = Http(Base + layer + "/" + z + "/" + x + "/" + y + ".png", null); Net.Ok("radar"); return data;
        }
        // The Refresh button: fetch radar and warnings again now instead of waiting.
        static DateTime forceUntil = DateTime.MinValue;
        public static void ForceRefresh() { radarValidAt = DateTime.MinValue; forceUntil = DateTime.UtcNow.AddSeconds(90); lock (ag) alertsFetched = DateTime.MinValue; ThreadPool.QueueUserWorkItem(_ => { try { RadarInfo(); Refresh(); } catch { } }); }
        // When the current radar picture was made (from IEM's metadata), saved for offline.
        static DateTime radarValidAt; static string radarValid;
        public static Dictionary<string, object> RadarInfo()
        {
            RadarUsedFlag = true;
            var demo = Demo.RadarValid(); if (demo != null) return new Dictionary<string, object> { { "valid", demo }, { "online", true }, { "recorded", true } };
            if ((DateTime.UtcNow - radarValidAt).TotalMinutes >= 2 || radarValid == null)
            {
                try
                {
                    var j = Encoding.UTF8.GetString(Http(Settings.Get("wxRadarMeta") ?? "https://mesonet.agron.iastate.edu/data/gis/images/4326/USCOMP/n0q_0.json", "application/json"));
                    var d = Program.Json.DeserializeObject(j) as Dictionary<string, object>; var meta = d != null && d.ContainsKey("meta") ? d["meta"] as Dictionary<string, object> : null;
                    if (meta != null && meta.ContainsKey("valid")) { radarValid = Convert.ToString(meta["valid"]); radarValidAt = DateTime.UtcNow; Net.Ok("radar"); try { Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "radar-valid.txt"), radarValid); } catch { } }
                }
                catch (Exception ex) { Net.Fail("radar", ex.Message); radarValidAt = DateTime.UtcNow.AddMinutes(-1); try { if (radarValid == null && File.Exists(Path.Combine(Dir, "radar-valid.txt"))) radarValid = File.ReadAllText(Path.Combine(Dir, "radar-valid.txt")).Trim(); } catch { } }
            }
            return new Dictionary<string, object> { { "valid", radarValid }, { "online", Net.Online } };
        }
        public static string RadarSaved()
        {
            try { var f = Path.Combine(Dir, "radar-valid.txt"); if (!File.Exists(f)) return ""; DateTime v; return DateTime.TryParse(File.ReadAllText(f).Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out v) ? "Last picture " + v.ToLocalTime().ToString("HH:mm") : ""; }
            catch { return ""; }
        }
        // ---- NWS warnings: all active alerts (fetched at most every 5 minutes), filtered to the map view; plus the ones at your station.
        static readonly object ag = new object();
        static List<Dictionary<string, object>> alerts; static DateTime alertsFetched;
        static string AlertFile { get { return Path.Combine(Dir, "alerts.json"); } }
        public static string AlertsSaved() { lock (ag) return alerts == null ? "" : alerts.Count(Live) + " active, saved " + (alertsFetched == DateTime.MinValue ? "" : alertsFetched.ToLocalTime().ToString("HH:mm")); }
        static string S(Dictionary<string, object> o, string k) { object v; return o != null && o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static bool Live(Dictionary<string, object> f)
        {
            var p = f["properties"] as Dictionary<string, object>; DateTime t;
            string end = S(p, "ends").Length > 0 ? S(p, "ends") : S(p, "expires");
            return !DateTime.TryParse(end, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out t) || t > DateTime.UtcNow;
        }
        static void Refresh()
        {
            lock (ag)
            {
                if (alerts != null && (DateTime.UtcNow - alertsFetched).TotalMinutes < 5) return;
                if (alerts == null) try { if (File.Exists(AlertFile)) { alerts = Parse(File.ReadAllText(AlertFile)); alertsFetched = File.GetLastWriteTimeUtc(AlertFile); if ((DateTime.UtcNow - alertsFetched).TotalMinutes < 5) return; } } catch { }
            }
            try
            {
                var text = Encoding.UTF8.GetString(Http(NwsBase + "/alerts/active?status=actual", "application/geo+json"));
                var list = Parse(text); Net.Ok("alerts");
                lock (ag) { alerts = list; alertsFetched = DateTime.UtcNow; }
                try { Directory.CreateDirectory(Dir); File.WriteAllText(AlertFile, text); } catch { }
            }
            catch (Exception ex) { Net.Fail("alerts", ex.Message); lock (ag) { alertsFetched = DateTime.UtcNow.AddMinutes(-4); if (alerts == null) alerts = new List<Dictionary<string, object>>(); } }
        }
        static List<Dictionary<string, object>> Parse(string text)
        {
            var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 400 };
            var d = ser.DeserializeObject(text) as Dictionary<string, object>;
            var f = d != null && d.ContainsKey("features") ? d["features"] as object[] : null;
            return f == null ? new List<Dictionary<string, object>>() : f.OfType<Dictionary<string, object>>().ToList();
        }
        static void Box(object coords, ref double s, ref double w, ref double n, ref double e)
        {
            var a = coords as object[]; if (a == null) return;
            if (a.Length >= 2 && !(a[0] is object[])) { double lon = Convert.ToDouble(a[0]), lat = Convert.ToDouble(a[1]); s = Math.Min(s, lat); n = Math.Max(n, lat); w = Math.Min(w, lon); e = Math.Max(e, lon); return; }
            foreach (var x in a) Box(x, ref s, ref w, ref n, ref e);
        }
        static Dictionary<string, object> Slim(Dictionary<string, object> f)
        {
            var p = f["properties"] as Dictionary<string, object>;
            Func<string, int, string> cut = (k, max) => { var v = S(p, k); return v.Length > max ? v.Substring(0, max) + "…" : v; };
            return new Dictionary<string, object> { { "id", S(f, "id") }, { "event", S(p, "event") }, { "headline", cut("headline", 300) }, { "severity", S(p, "severity") }, { "area", cut("areaDesc", 300) },
                { "expires", S(p, "ends").Length > 0 ? S(p, "ends") : S(p, "expires") }, { "desc", cut("description", 900) }, { "instr", cut("instruction", 500) }, { "geometry", f.ContainsKey("geometry") ? f["geometry"] : null } };
        }
        public static Dictionary<string, object> Alerts(double s0, double w0, double n0, double e0, double? lat, double? lon)
        {
            AlertsUsedFlag = true; AlertsAt = DateTime.UtcNow;
            Refresh();
            List<Dictionary<string, object>> all; DateTime at; lock (ag) { all = alerts ?? new List<Dictionary<string, object>>(); at = alertsFetched; }
            var inView = new List<object>();
            foreach (var f in all.Where(Live))
            {
                var g = f.ContainsKey("geometry") ? f["geometry"] as Dictionary<string, object> : null; if (g == null || !g.ContainsKey("coordinates")) continue;
                double s = 90, w = 180, n = -90, e = -180; Box(g["coordinates"], ref s, ref w, ref n, ref e);
                if (n < s0 || s > n0 || e < w0 || w > e0) continue;
                inView.Add(Slim(f)); if (inView.Count >= 150) break;
            }
            return new Dictionary<string, object> { { "alerts", inView }, { "atStation", lat.HasValue ? AtPoint(lat.Value, lon.Value) : new List<object>() }, { "fetched", at == DateTime.MinValue ? (object)null : Jobs.Epoch(at) }, { "online", Net.Online } };
        }
        // Alerts covering your station, including county/zone-wide ones without an outline (asked separately, every 5 minutes).
        static List<object> atPt = new List<object>(); static DateTime atPtAt; static string atPtKey = "";
        static List<object> AtPoint(double lat, double lon)
        {
            string key = lat.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "," + lon.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            if (key == atPtKey && (DateTime.UtcNow - atPtAt).TotalMinutes < 5) return atPt.Cast<Dictionary<string, object>>().Where(x => { DateTime t; return !DateTime.TryParse(S(x, "expires"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out t) || t > DateTime.UtcNow; }).Cast<object>().ToList();
            try
            {
                var list = Parse(Encoding.UTF8.GetString(Http(NwsBase + "/alerts/active?status=actual&point=" + key, "application/geo+json")));
                atPt = list.Where(Live).Select(f => { var x = Slim(f); x.Remove("geometry"); return (object)x; }).ToList(); atPtAt = DateTime.UtcNow; atPtKey = key; Net.Ok("alerts");
            }
            catch (Exception ex) { Net.Fail("alerts", ex.Message); atPtAt = DateTime.UtcNow.AddMinutes(-4); }
            return atPt;
        }
    }

    // ---------------------------------------------------------------- Dire Wolf's version, from its banner (cached per file date)
    static class DwVersion
    {
        static string cachedFor, cached;
        public static string Get()
        {
            try
            {
                string exe = Path.Combine(Program.ToolDir ?? "", Program.IsWindows ? "direwolf.exe" : "direwolf");
                if (!File.Exists(exe)) return null;
                string key = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks;
                if (key == cachedFor) return cached;
                var psi = new ProcessStartInfo(exe, "-h") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Program.ToolDir };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync(); var errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(4000)) { try { p.Kill(); } catch { } }
                    string text = (outTask.Wait(1000) ? outTask.Result : "") + (errTask.Wait(500) ? errTask.Result : "");
                    var m = System.Text.RegularExpressions.Regex.Match(text, @"Dire Wolf (?:DEVELOPMENT )?version (\d+\.\d+(?:\.\d+)?[A-Za-z]?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    cached = m.Success ? m.Groups[1].Value : null; cachedFor = key;
                }
                return cached;
            }
            catch { return null; }
        }
    }

    // ---------------------------------------------------------------- Coast Guard Light List (aids to navigation with their light characteristics)
    // Downloaded as GeoJSON by Coast Guard district (only the districts near your station), refreshed weekly when
    // online, and kept compact in lightlist.json for offline use.
    static class LightList
    {
        static readonly object gate = new object();
        public class Aid { public string Name, Char, Color, Llnr, Type, Struct; public double Lat, Lon, Range, Height; }
        static List<Aid> aids; public static DateTime Fetched; public static string State = "none", Detail = "", Districts = "";
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "lightlist.json"); } }
        static string Base { get { var v = Settings.Get("lightListBase"); return string.IsNullOrEmpty(v) ? "https://navcen.uscg.gov/sites/default/files/msi/" : v; } }
        static readonly Dictionary<string, int> Parts = new Dictionary<string, int> { { "01", 10 }, { "05", 9 }, { "07", 15 }, { "08", 10 }, { "09", 5 }, { "11", 2 }, { "13", 3 }, { "14", 1 }, { "17", 2 } };
        // Which districts cover a position (rough boxes; neighbours included near the edges).
        public static string SavedDistricts() { Load(); return Districts ?? ""; }
        public static string WantDistricts() { var pos = Station.Pos(); return pos == null ? "" : string.Join(",", DistrictsFor(Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]))); }
        public static void Reload() { lock (gate) { aids = null; } Load(); }
        static List<string> DistrictsFor(double lat, double lon)
        {
            var o = Settings.Get("lightListDistricts"); if (!string.IsNullOrEmpty(o)) return o.Split(',').Select(x => x.Trim().PadLeft(2, '0')).Where(Parts.ContainsKey).ToList();
            var d = new List<string>();
            if (lat > 51 && lon < -129) d.Add("17");
            else if (lat < 30 && lon < -150) d.Add("14");
            else if (lon < -116 && lat >= 41.5) d.Add("13");
            else if (lon < -114 && lat < 42.5) d.Add("11");
            else if (lon < -104 && lat >= 40) d.Add("13");
            else if (lat > 40.5 && lon > -93 && lon < -75 && lat < 49.5 && !(lon > -80 && lat < 42)) d.Add("09");
            else if (lon > -82 && lat >= 40.5) d.Add("01");
            else if (lon > -82 && lat >= 33.5) d.Add("05");
            else if (lon > -87.6 && lat < 33.5) d.Add("07");
            else d.Add("08");
            if (d[0] == "13" && lat < 42.5) d.Add("11"); if (d[0] == "11" && lat > 41) d.Add("13");
            return d;
        }
        static string S(Dictionary<string, object> p, string k) { object v; return p != null && p.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).Trim() : ""; }
        static double D(Dictionary<string, object> p, string k) { double v; return double.TryParse(S(p, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0; }
        static List<Aid> Load()
        {
            if (aids != null) return aids;
            aids = new List<Aid>();
            try
            {
                if (File.Exists(FilePath))
                {
                    var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    var d = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(FilePath));
                    Districts = S(d, "districts"); DateTime.TryParse(S(d, "fetched"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out Fetched);
                    foreach (var o in (d["aids"] as System.Collections.ArrayList ?? new System.Collections.ArrayList()).OfType<Dictionary<string, object>>())
                        aids.Add(new Aid { Name = S(o, "n"), Char = S(o, "c"), Color = S(o, "col"), Llnr = S(o, "l"), Type = S(o, "t"), Struct = S(o, "s"), Lat = D(o, "la"), Lon = D(o, "lo"), Range = D(o, "r"), Height = D(o, "h") });
                    State = "ready"; Detail = aids.Count + " aids";
                }
            }
            catch (Exception ex) { Log.Write("Light List: couldn't read the saved copy: " + ex.Message); }
            return aids;
        }
        public static void Init()
        {
            ThreadPool.QueueUserWorkItem(_ => { lock (gate) Load(); MaybeRefresh(); });
            new Timer(_ => MaybeRefresh(), null, 3600000, 3600000);
        }
        static int busy;
        static void MaybeRefresh()
        {
            var pos = Station.Pos(); if (pos == null) return;
            var want = DistrictsFor(Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]));
            string key = string.Join(",", want);
            if (key == Districts && (DateTime.UtcNow - Fetched).TotalDays < 7) return;
            Refresh(want);
        }
        public static void Refresh(List<string> want = null)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                if (want == null) { var pos = Station.Pos(); if (pos == null) { Detail = "Set your station's position first"; return; } want = DistrictsFor(Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"])); }
                State = "downloading"; Detail = "District " + string.Join(", ", want);
                var list = new List<Aid>();
                var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
                foreach (var d in want)
                    for (int i = 1; i <= Parts[d]; i++)
                    {
                        string url = Base + "lightListD" + d + "_" + i + ".geojson", text;
                        if (url.StartsWith("file:")) text = File.ReadAllText(new Uri(url).LocalPath);
                        else
                        {
                            Net.Guard();
                            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                            var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = Tiles.UserAgent; rq.Timeout = 60000; rq.ReadWriteTimeout = 60000;
                            rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; if (rq.RequestUri.IsLoopback) rq.Proxy = null;
                            using (var rs = (HttpWebResponse)rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) text = rd.ReadToEnd();
                        }
                        var fc = ser.DeserializeObject(text) as Dictionary<string, object>;
                        foreach (var f in ((fc != null && fc.ContainsKey("features") ? fc["features"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>())
                        {
                            var p = f.ContainsKey("properties") ? f["properties"] as Dictionary<string, object> : null; if (p == null) continue;
                            if (S(p, "INACTIVE").ToUpperInvariant() == "TRUE" || S(p, "INACTIVE") == "1" || S(p, "INACTIVE").ToUpperInvariant() == "Y") continue;
                            double la = D(p, "DECIMAL_LATITUDE"), lo = D(p, "DECIMAL_LONGITUDE");
                            if (la == 0 && lo == 0) { var g = f.ContainsKey("geometry") ? f["geometry"] as Dictionary<string, object> : null; var c = g != null && g.ContainsKey("coordinates") ? g["coordinates"] as object[] : null; if (c != null && c.Length >= 2) { lo = Convert.ToDouble(c[0]); la = Convert.ToDouble(c[1]); } }
                            if (la == 0 && lo == 0) continue;
                            list.Add(new Aid { Name = S(p, "NAME"), Char = S(p, "LIGHT_CHAR"), Color = S(p, "COLOR"), Llnr = S(p, "LIGHT_LIST_NUMBER"), Type = S(p, "AID_TYPE"), Struct = S(p, "STRUCTURE_REMARK"), Lat = la, Lon = lo, Range = D(p, "LIGHT_NOM_RANGE"), Height = D(p, "LIGHT_FOCAL_PLANE") });
                        }
                    }
                Net.Ok("lightlist");
                lock (gate) { aids = list; Fetched = DateTime.UtcNow; Districts = string.Join(",", want); }
                try
                {
                    var ser2 = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    File.WriteAllText(FilePath + ".tmp", ser2.Serialize(new Dictionary<string, object> { { "districts", Districts }, { "fetched", Fetched.ToString("o") },
                        { "aids", list.Select(a => new Dictionary<string, object> { { "n", a.Name }, { "c", a.Char }, { "col", a.Color }, { "l", a.Llnr }, { "t", a.Type }, { "s", a.Struct }, { "la", Math.Round(a.Lat, 6) }, { "lo", Math.Round(a.Lon, 6) }, { "r", a.Range }, { "h", a.Height } }).ToList() } }));
                    if (File.Exists(FilePath)) File.Delete(FilePath); File.Move(FilePath + ".tmp", FilePath);
                }
                catch (Exception ex) { Log.Write("Light List: couldn't save: " + ex.Message); }
                State = "ready"; Detail = list.Count + " aids"; Log.Write("Light List: " + list.Count + " aids from district " + Districts);
                Events.Publish(new Dictionary<string, object> { { "type", "lightList" }, { "count", list.Count }, { "ts", Jobs.Now() } });
            }
            catch (Exception ex) { Net.Fail("lightlist", ex.Message); lock (gate) State = aids != null && aids.Count > 0 ? "ready" : "error"; Detail = "Download failed: " + ex.Message; Log.Write("Light List download failed: " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }
        static Dictionary<string, object> J(Aid a) { return new Dictionary<string, object> { { "name", a.Name }, { "char", a.Char }, { "color", a.Color }, { "llnr", a.Llnr }, { "type", a.Type }, { "struct", a.Struct }, { "lat", a.Lat }, { "lon", a.Lon }, { "range", a.Range }, { "height", a.Height } }; }
        public static Dictionary<string, object> InBox(double s, double w, double n, double e, bool lightedOnly)
        {
            List<Aid> l; lock (gate) l = Load();
            var r = l.Where(a => a.Lat >= s && a.Lat <= n && a.Lon >= w && a.Lon <= e && (!lightedOnly || a.Char.Length > 0)).Take(900).Select(a => (object)J(a)).ToList();
            return new Dictionary<string, object> { { "aids", r }, { "state", State }, { "detail", Detail }, { "fetched", Fetched == DateTime.MinValue ? (object)null : Jobs.Epoch(Fetched) }, { "districts", Districts } };
        }
        // The Light List entry for an AIS aid: nearest within 120 m, or within 1 km whose name shares the aid's number/words.
        public static Dictionary<string, object> Match(double lat, double lon, string name)
        {
            List<Aid> l; lock (gate) l = Load(); if (l.Count == 0) return null;
            Func<Aid, double> dist = a => { double dy = (a.Lat - lat) * 111320, dx = (a.Lon - lon) * 111320 * Math.Cos(lat * Math.PI / 180); return Math.Sqrt(dx * dx + dy * dy); };
            var near = l.Where(a => Math.Abs(a.Lat - lat) < 0.01 && Math.Abs(a.Lon - lon) < 0.015).Select(a => new { a, d = dist(a) }).Where(x => x.d < 1000).OrderBy(x => x.d).ToList();
            if (near.Count == 0) return null;
            if (near[0].d < 120) return J(near[0].a);
            var words = new HashSet<string>(System.Text.RegularExpressions.Regex.Split((name ?? "").ToUpperInvariant(), @"[^A-Z0-9]+").Where(w => w.Length > 0 && w != "LT" && w != "LIGHTED" && w != "BUOY" && w != "LIGHT"));
            var byName = near.FirstOrDefault(x => System.Text.RegularExpressions.Regex.Split(x.a.Name.ToUpperInvariant(), @"[^A-Z0-9]+").Count(w => words.Contains(w)) >= 2);
            return byName != null ? J(byName.a) : null;
        }
        public static int Count { get { lock (gate) return Load().Count; } }
    }

    // ---------------------------------------------------------------- Your station: callsign and position (for answering queries)
    static class Station
    {
        static string S(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static string Conf() { try { var p = Path.Combine(Program.ToolDir ?? "", "direwolf.conf"); return File.Exists(p) ? File.ReadAllText(p) : ""; } catch { return ""; } }
        public static string Call()
        {
            var m = System.Text.RegularExpressions.Regex.Match(Conf(), @"^\s*MYCALL\s+(\S+)", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string c = m.Success ? m.Groups[1].Value.ToUpperInvariant() : S(IsBeacon.Cfg(), "call").ToUpperInvariant();
            return System.Text.RegularExpressions.Regex.IsMatch(c, @"^[A-Z0-9]{1,6}(-\d{1,2})?$") && !c.StartsWith("N0CALL") ? c : null;
        }
        // Position as an object record for ObjectBeacons.Position, or null if none is set.
        public static Dictionary<string, object> Pos()
        {
            var c = IsBeacon.Cfg(); double lat, lon; var inv = System.Globalization.CultureInfo.InvariantCulture; var f = System.Globalization.NumberStyles.Float;
            string sym = S(c, "sym"); if (sym.Length != 2) sym = "/-";
            if (!(double.TryParse(S(c, "lat"), f, inv, out lat) && double.TryParse(S(c, "lon"), f, inv, out lon)))
            {
                var kept = ConfMeta.Value(Path.Combine(Program.ToolDir ?? "", "direwolf.conf"), "location");
                var m = System.Text.RegularExpressions.Regex.Match(kept != null ? "# CommsUnit location: " + kept : Conf(), @"^# (?:CommsUnit|Dire Wolf Studio) location: (\S+) (\S+)", System.Text.RegularExpressions.RegexOptions.Multiline);
                if (!m.Success || !double.TryParse(m.Groups[1].Value, f, inv, out lat) || !double.TryParse(m.Groups[2].Value, f, inv, out lon)) return null;
            }
            return new Dictionary<string, object> { { "lat", lat }, { "lon", lon }, { "sym", sym }, { "comment", S(c, "comment") } };
        }
    }

    // ---------------------------------------------------------------- Messages CommsUnit handles itself, even with the window closed:
    // answers to queries sent to your callsign, and the groups you host. Sees every message heard by radio (Dire Wolf's output)
    // and from APRS-IS, acknowledges them, and sends its own messages from an outbox with retries.
    static class MsgHost
    {
        static readonly object gate = new object();
        static Timer timer;
        public const string Path = "WIDE1-1,WIDE2-1";
        public static void Init() { timer = new Timer(_ => Tick(), null, 1000, 1000); }
        public static bool RfReady { get { return Jobs.TncRunning && ObjectBeacons.KissPort != 0; } }
        public static bool IsReady { get { return AprsIs.Verified && AprsIs.TxEnabled; } }
        public static bool AutoAnswer { get { return Settings.Get("autoAnswer") != "false"; } }

        static readonly System.Text.RegularExpressions.Regex Hdr = new System.Text.RegularExpressions.Regex(@"^\[\d+(\.\d+)?\]\s+(?:\d\d:\d\d:\d\d\s+)?([A-Z0-9\-]+)\*?>([^:]+):(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static readonly System.Text.RegularExpressions.Regex IsHdr = new System.Text.RegularExpressions.Regex(@"^([A-Z0-9\-]+)>([^:]+):(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        public static void OnRf(string line) { try { var m = Hdr.Match(line.Trim()); if (m.Success) Handle(m.Groups[2].Value, m.Groups[3].Value, Unescape(m.Groups[4].Value), "rf"); } catch (Exception ex) { Log.Write("Message handling: " + ex.Message); } }
        public static void OnIs(string line) { try { if (line.StartsWith("#")) return; var m = IsHdr.Match(line.Trim()); if (m.Success) Handle(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, "is"); } catch (Exception ex) { Log.Write("Message handling: " + ex.Message); } }
        static string Unescape(string s) { return System.Text.RegularExpressions.Regex.Replace(s, @"<0x([0-9a-fA-F]{2})>", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString()).TrimEnd('\r', '\n'); }

        static readonly Dictionary<string, DateTime> seen = new Dictionary<string, DateTime>(), acked = new Dictionary<string, DateTime>();
        static void Handle(string src, string dstPath, string info, string via)
        {
            src = src.ToUpperInvariant();
            if (info.StartsWith("}"))   // third-party (internet message gated to radio): handle the inner packet
            {
                var m = IsHdr.Match(info.Substring(1));
                if (m.Success) Handle(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, via);
                return;
            }
            if (info.Length < 11 || info[0] != ':' || info[10] != ':') return;
            { string to0 = info.Substring(1, 9).Trim().ToUpperInvariant(); if (to0.StartsWith("BLN")) { Bulletins.Heard(src, to0, info.Substring(11), via); return; } }
            string me = Station.Call(); if (me == null) return;
            if (src == me) return;
            string to = info.Substring(1, 9).Trim().ToUpperInvariant(), body = info.Substring(11);
            var am = System.Text.RegularExpressions.Regex.Match(body, @"^(ack|rej)([A-Za-z0-9]{1,5})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (am.Success) { if (to == me) Outbox.Acked(src, am.Groups[2].Value); return; }
            var nm = System.Text.RegularExpressions.Regex.Match(body, @"^(.*?)\{([A-Za-z0-9]{1,5})(\}.*)?$");
            string text = (nm.Success ? nm.Groups[1].Value : body).Trim(), no = nm.Success ? nm.Groups[2].Value : "";

            bool query = to == me && System.Text.RegularExpressions.Regex.IsMatch(text, @"^\?(APRSP|APRST|PING\??|APRS\?|VER|APRSV|ABOUT)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && AutoAnswer;
            string grp = Groups.Find(to);
            bool memberReply = grp == null && to == me && !query && Groups.MemberReplyGroup(src) != null;
            if (memberReply) grp = Groups.MemberReplyGroup(src);
            if (!query && grp == null) return;

            // Acknowledge each copy (at most every 10 s), but act only once per message.
            if (no.Length > 0) { string k = src + "|" + to + "|" + no; bool send; lock (gate) { DateTime t; send = !acked.TryGetValue(k, out t) || (DateTime.UtcNow - t).TotalSeconds > 10; if (send) acked[k] = DateTime.UtcNow; } if (send) SendNow(me, src, "ack" + no, via, true); }
            string key = src + "|" + to + "|" + (no.Length > 0 ? no : text);
            lock (gate)
            {
                DateTime t; if (seen.TryGetValue(key, out t) && (DateTime.UtcNow - t).TotalMinutes < 30) return;
                seen[key] = DateTime.UtcNow;
                foreach (var k in seen.Where(x => (DateTime.UtcNow - x.Value).TotalMinutes > 60).Select(x => x.Key).ToList()) seen.Remove(k);
                foreach (var k in acked.Where(x => (DateTime.UtcNow - x.Value).TotalMinutes > 60).Select(x => x.Key).ToList()) acked.Remove(k);
            }
            if (query) Answer(me, src, dstPath, text, via);
            else Groups.Incoming(grp, src, text, via, memberReply);
        }

        // ---- answering ?APRSP, ?APRST / ?PING?, ?APRS?, ?VER
        static readonly Dictionary<string, DateTime> answered = new Dictionary<string, DateTime>();
        static void Answer(string me, string src, string dstPath, string text, string via)
        {
            if (via == "rf" ? !RfReady : !IsReady) return;
            string q = text.ToUpperInvariant().Split(' ')[0];
            if (q == "?PING" || q == "?PING?") q = "?APRST"; if (q == "?APRSV" || q == "?ABOUT") q = "?VER";
            lock (gate) { DateTime t; string k = src + q; if (answered.TryGetValue(k, out t) && (DateTime.UtcNow - t).TotalMinutes < 5) { Log.Write("Query " + q + " from " + src + " ignored: answered less than 5 minutes ago"); return; } answered[k] = DateTime.UtcNow; }
            string reply = null;
            if (q == "?APRSP")
            {
                var pos = Station.Pos();
                if (pos == null) reply = "No position is set for this station.";
                else
                {
                    string info = "=" + ObjectBeacons.Position(pos) + Convert.ToString(pos["comment"]);
                    if (via == "rf") ObjectBeacons.SendPacket(me, Path, info); else AprsIs.Send(me, info, "position (answering " + src + ")");
                }
            }
            else if (q == "?APRST") reply = src + ">" + dstPath;
            else if (q == "?APRS?") reply = "?APRSP ?APRST ?PING? ?VER";
            else if (q == "?VER") reply = "CommsUnit " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + " with Dire Wolf";
            if (reply != null) SendNow(me, src, reply.Length > 67 ? reply.Substring(0, 67) : reply, via, false);
            Log.Write("Answered " + q + " from " + src + " by " + (via == "rf" ? "radio" : "internet"));
            Events.Publish(new Dictionary<string, object> { { "type", "autoAnswer" }, { "from", src }, { "q", q }, { "via", via }, { "ts", Jobs.Now() } });
        }

        // ---- sending
        static readonly Queue<DateTime> rfTimes = new Queue<DateTime>();
        public static bool SendNow(string from, string to, string text, string via, bool isAck)
        {
            string info = ":" + to.PadRight(9) + ":" + text;
            if (via == "is") return AprsIs.Send(from, info, (isAck ? "ack to " : "message to ") + to) == null;
            lock (rfTimes)
            {
                while (rfTimes.Count > 0 && (DateTime.UtcNow - rfTimes.Peek()).TotalSeconds > 60) rfTimes.Dequeue();
                if (rfTimes.Count >= 20 && !isAck) return false;   // radio: at most 20 of our messages a minute
                rfTimes.Enqueue(DateTime.UtcNow);
            }
            return ObjectBeacons.SendPacket(from, Path, info);
        }

        // Messages that want an acknowledgement: resent after 30, 60 and 120 s, one transmission per second at most.
        public static class Outbox
        {
            class Item { public string From, To, Text, No, Via; public int Tries; public DateTime Next, Added = DateTime.UtcNow; }
            static readonly List<Item> items = new List<Item>();
            static int seq = new Random().Next(0, 1296);
            static readonly int[] Waits = { 30, 60, 120 };
            public static void Add(string from, string to, string text, string via)
            {
                lock (items)
                {
                    if (items.Count > 400) { Log.Write("Group outbox full; message to " + to + " dropped"); return; }
                    seq = (seq + 1) % 1296;
                    string no = "G" + B36(seq);
                    items.Add(new Item { From = from, To = to, Text = text.Length > 67 ? text.Substring(0, 67) : text, No = no, Via = via, Next = DateTime.UtcNow });
                }
            }
            static string B36(int v) { const string d = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"; return "" + d[v / 36 % 36] + d[v % 36]; }
            public static void Cancel(string to) { lock (items) items.RemoveAll(x => x.To == to); }
            public static void Acked(string from, string no) { lock (items) items.RemoveAll(x => x.To == from && x.No.Equals(no, StringComparison.OrdinalIgnoreCase)); }
            public static int Count { get { lock (items) return items.Count; } }
            public static void Tick()
            {
                Item it;
                lock (items)
                {
                    int stale = items.RemoveAll(x => (DateTime.UtcNow - x.Added).TotalMinutes > 30);   // e.g. waiting for a radio that never came back
                    if (stale > 0) Log.Write("Dropped " + stale + " group message(s) that couldn't be sent within 30 minutes");
                    it = items.Where(x => x.Next <= DateTime.UtcNow && (x.Via == "rf" ? RfReady : IsReady)).OrderBy(x => x.Next).FirstOrDefault();
                    if (it == null) return;
                    if (it.Tries >= 4) { items.Remove(it); Log.Write("Message to " + it.To + " not acknowledged after 4 tries: " + it.Text); return; }
                    it.Tries++; it.Next = DateTime.UtcNow.AddSeconds(Waits[Math.Min(it.Tries - 1, 2)]);
                }
                if (!SendNow(it.From, it.To, it.Text + "{" + it.No, it.Via, false)) lock (items) { it.Tries--; it.Next = DateTime.UtcNow.AddSeconds(5); }
            }
        }

        static int busy;
        static void Tick()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try { Outbox.Tick(); Groups.Expire(); } catch (Exception ex) { Log.Write("Message outbox: " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }
    }

    // ---------------------------------------------------------------- Groups you host (like a small ANSRVR on your own station)
    // Members message the group name (up to 9 characters): J or CI joins, U or CO leaves, L or ? lists members,
    // anything else goes to every member. Relayed messages come from your callsign, labelled [NAME].
    static class Groups
    {
        static readonly object gate = new object();
        static string S(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static double D(Dictionary<string, object> o, string k, double def) { double v; return double.TryParse(S(o, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : def; }
        static bool B(Dictionary<string, object> o, string k, bool def) { var s = S(o, k).ToLowerInvariant(); return s == "true" ? true : s == "false" ? false : def; }
        public static readonly string[] Reserved = { "ANSRVR", "CQSRVR", "WXBOT", "WHO-IS", "WHO-15", "WHERE", "WHERE-IS", "SMSGTE", "SMS", "WLNK-1", "QRU", "AVRS", "EMAIL", "EMAIL-2", "FIND", "BLN", "NWS", "CQ", "QST", "ALL", "APRS", "ID", "BEACON" };

        public static List<Dictionary<string, object>> Cfg()
        {
            var j = Settings.Get("groups");
            if (j == null)   // first run: the starter group
                return new List<Dictionary<string, object>> { new Dictionary<string, object> { { "name", "KITSAPDEM" }, { "welcome", "KITSAPDEM: CI or J joins, CO or U leaves, other text goes to all." },
                    { "open", true }, { "allow", "" }, { "via", "both" }, { "hours", 12 }, { "max", 20 }, { "paused", false } } };
            try { return Program.Json.Deserialize<List<Dictionary<string, object>>>(j) ?? new List<Dictionary<string, object>>(); } catch { return new List<Dictionary<string, object>>(); }
        }
        public static IEnumerable<string> Names() { return Cfg().Where(g => !B(g, "paused", false)).Select(g => S(g, "name")).Where(n => n.Length > 0); }
        public static string Find(string to) { return Names().FirstOrDefault(n => n == to); }
        static Dictionary<string, object> Get(string name) { return Cfg().FirstOrDefault(g => S(g, "name") == name); }

        // members[group][call] = {via, last, joined}
        static Dictionary<string, Dictionary<string, Dictionary<string, object>>> Mem()
        {
            try { return Program.Json.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, object>>>>(Settings.Get("groupMembers") ?? "{}") ?? new Dictionary<string, Dictionary<string, Dictionary<string, object>>>(); }
            catch { return new Dictionary<string, Dictionary<string, Dictionary<string, object>>>(); }
        }
        static void SaveMem(Dictionary<string, Dictionary<string, Dictionary<string, object>>> m) { Settings.Set("groupMembers", Program.Json.Serialize(m)); }

        static string LogPath { get { return System.IO.Path.Combine(Program.AppDataDir, "groups-log.json"); } }
        static Dictionary<string, List<Dictionary<string, object>>> log;
        static Dictionary<string, List<Dictionary<string, object>>> Log2()
        {
            if (log != null) return log;
            try { log = File.Exists(LogPath) ? Program.Json.Deserialize<Dictionary<string, List<Dictionary<string, object>>>>(File.ReadAllText(LogPath)) : null; } catch { }
            return log ?? (log = new Dictionary<string, List<Dictionary<string, object>>>());
        }
        static void AddLog(string grp, string from, string text, string kind)
        {
            var l = Log2(); List<Dictionary<string, object>> list;
            if (!l.TryGetValue(grp, out list)) l[grp] = list = new List<Dictionary<string, object>>();
            list.Add(new Dictionary<string, object> { { "ts", Jobs.Now() }, { "from", from }, { "text", text }, { "kind", kind } });
            if (list.Count > 300) list.RemoveRange(0, list.Count - 300);
            try { File.WriteAllText(LogPath, Program.Json.Serialize(l)); } catch { }
        }

        static readonly Dictionary<string, Tuple<string, DateTime>> lastRelay = new Dictionary<string, Tuple<string, DateTime>>();
        // A member replying to your callsign (instead of the group name) within 30 minutes of a relay from one group.
        public static string MemberReplyGroup(string call)
        {
            lock (gate)
            {
                Tuple<string, DateTime> t;
                if (!lastRelay.TryGetValue(call, out t) || (DateTime.UtcNow - t.Item2).TotalMinutes > 30) return null;
                if (Find(t.Item1) == null) return null;
                var m = Mem(); Dictionary<string, Dictionary<string, object>> g;
                return m.TryGetValue(t.Item1, out g) && g.ContainsKey(call) ? t.Item1 : null;
            }
        }

        static string ChanFor(Dictionary<string, object> g, string memberVia)
        {
            string gv = S(g, "via"); if (gv != "rf" && gv != "is") gv = "both";
            return gv == "both" ? (memberVia == "is" ? "is" : "rf") : gv;
        }
        static void Reply(Dictionary<string, object> g, string to, string memberVia, string text)
        {
            string me = Station.Call(); if (me == null) return;
            MsgHost.Outbox.Add(me, to, text, ChanFor(g, memberVia));
        }

        public static void Incoming(string grp, string src, string text, string via, bool viaReply)
        {
            Dictionary<string, object> g = Get(grp); if (g == null) return;
            string me = Station.Call(); if (me == null) return;
            string t = text.Trim(), u = t.ToUpperInvariant();
            if (u.StartsWith("CQ " + grp + " ")) { t = t.Substring(4 + grp.Length).Trim(); u = t.ToUpperInvariant(); }
            else if (u.StartsWith("CQ ")) { t = t.Substring(3).Trim(); u = t.ToUpperInvariant(); }
            string cmd = u.Split(' ')[0];
            if (u.Split(' ').Length == 2 && u.Split(' ')[1] == grp) u = cmd;   // "J KITSAPDEM"
            lock (gate)
            {
                var m = Mem(); Dictionary<string, Dictionary<string, object>> mem;
                if (!m.TryGetValue(grp, out mem)) m[grp] = mem = new Dictionary<string, Dictionary<string, object>>();
                bool isMember = mem.ContainsKey(src);
                if (isMember) { mem[src]["last"] = Jobs.Now(); mem[src]["via"] = via; }
                if (u == "J" || u == "CI" || u == "JOIN" || u == "CHECKIN" || u == "CHECK IN")
                {
                    if (isMember) { Reply(g, src, via, "You're already in " + grp + " (" + mem.Count + " member" + (mem.Count == 1 ? "" : "s") + ")."); SaveMem(m); Changed(); return; }
                    string why = CanJoin(g, src, mem.Count);
                    if (why != null) { Reply(g, src, via, why); AddLog(grp, src, "asked to join: " + why, "sys"); Changed(); return; }
                    mem[src] = new Dictionary<string, object> { { "via", via }, { "last", Jobs.Now() }, { "joined", Jobs.Now() } }; SaveMem(m);
                    Reply(g, src, via, S(g, "welcome").Length > 0 ? S(g, "welcome") : "Joined " + grp + ".");
                    AddLog(grp, src, "joined (" + (via == "rf" ? "radio" : "internet") + ")", "sys"); Changed(); return;
                }
                if (u == "U" || u == "CO" || u == "LEAVE" || u == "CHECKOUT" || u == "CHECK OUT")
                {
                    if (isMember) { mem.Remove(src); SaveMem(m); AddLog(grp, src, "left", "sys"); MsgHost.Outbox.Cancel(src); }
                    Reply(g, src, via, "You've left " + grp + ". 73!"); Changed(); return;
                }
                if (u == "L" || u == "?" || u == "LIST" || u == "WHO")
                {
                    string list = grp + " (" + mem.Count + "): " + string.Join(" ", mem.Keys.OrderBy(x => x));
                    for (int i = 0; i < list.Length && i < 67 * 3; i += 67) Reply(g, src, via, list.Substring(i, Math.Min(67, list.Length - i)));
                    SaveMem(m); Changed(); return;
                }
                if (t.Length == 0) return;
                if (!isMember)
                {
                    string why = CanJoin(g, src, mem.Count);
                    if (why != null) { Reply(g, src, via, why); AddLog(grp, src, "message refused: " + why, "sys"); Changed(); return; }
                    mem[src] = new Dictionary<string, object> { { "via", via }, { "last", Jobs.Now() }, { "joined", Jobs.Now() } };
                    Reply(g, src, via, S(g, "welcome").Length > 0 ? S(g, "welcome") : "Joined " + grp + ".");
                    AddLog(grp, src, "joined by sending a message", "sys");
                }
                SaveMem(m);
                // Flood guard: at most 6 posts per member in 10 minutes.
                string fk = grp + "|" + src; Queue<DateTime> q; if (!posts.TryGetValue(fk, out q)) posts[fk] = q = new Queue<DateTime>();
                while (q.Count > 0 && (DateTime.UtcNow - q.Peek()).TotalMinutes > 10) q.Dequeue();
                if (q.Count >= 6) { if (q.Count == 6) Reply(g, src, via, "Slow down: " + grp + " takes 6 messages per 10 minutes."); q.Enqueue(DateTime.UtcNow); AddLog(grp, src, t + "  (held back: too many)", "sys"); Changed(); return; }
                q.Enqueue(DateTime.UtcNow);
                Relay(g, grp, src, t, mem);
            }
        }
        static readonly Dictionary<string, Queue<DateTime>> posts = new Dictionary<string, Queue<DateTime>>();
        static string CanJoin(Dictionary<string, object> g, string call, int count)
        {
            if (!B(g, "open", true))
            {
                var allow = S(g, "allow").ToUpperInvariant().Split(new[] { ' ', ',', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (!allow.Any(a => a == call || a == call.Split('-')[0])) return "Sorry, " + S(g, "name") + " is a closed group.";
            }
            if (count >= (int)D(g, "max", 20)) return "Sorry, " + S(g, "name") + " is full.";
            return null;
        }
        static void Relay(Dictionary<string, object> g, string grp, string src, string text, Dictionary<string, Dictionary<string, object>> mem)
        {
            string me = Station.Call(); if (me == null) return;
            string line = "[" + grp + "] " + (src == me ? "" : src + ": ") + text;
            int n = 0;
            foreach (var kv in mem.Where(x => x.Key != src))
            {
                MsgHost.Outbox.Add(me, kv.Key, line, ChanFor(g, S(kv.Value, "via")));
                lastRelay[kv.Key] = Tuple.Create(grp, DateTime.UtcNow); n++;
            }
            AddLog(grp, src, text, src == me ? "me" : "in");
            Log.Write("Group " + grp + ": " + src + " → " + n + " member(s): " + text);
            Changed();
        }

        // ---- from the window
        public static void Post(string grp, string text)
        {
            string me = Station.Call(); if (me == null) throw new Exception("Set your callsign (MYCALL) in Configuration first.");
            var g = Get(grp); if (g == null) throw new Exception("There's no group named " + grp + ".");
            text = (text ?? "").Replace("{", "").Replace("|", "").Replace("~", "").Trim(); if (text.Length == 0) return;
            lock (gate) { var m = Mem(); Dictionary<string, Dictionary<string, object>> mem; if (!m.TryGetValue(grp, out mem)) mem = new Dictionary<string, Dictionary<string, object>>(); Relay(g, grp, me, text, mem); }
        }
        public static void Remove(string grp, string call)
        {
            lock (gate)
            {
                var m = Mem(); Dictionary<string, Dictionary<string, object>> mem;
                if (!m.TryGetValue(grp, out mem) || !mem.ContainsKey(call)) return;
                var g = Get(grp); string via = S(mem[call], "via");
                mem.Remove(call); SaveMem(m); AddLog(grp, call, "removed by you", "sys"); MsgHost.Outbox.Cancel(call);
                if (g != null) Reply(g, call, via, "You've been removed from " + grp + ".");
            }
            Changed();
        }
        public static void Save(List<Dictionary<string, object>> list)
        {
            string me = (Station.Call() ?? "").Split('-')[0];
            var clean = new List<Dictionary<string, object>>(); var names = new HashSet<string>();
            foreach (var g in list ?? new List<Dictionary<string, object>>())
            {
                string name = S(g, "name").Trim().ToUpperInvariant();
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Z0-9]{1,9}$")) throw new Exception("Group names are 1 to 9 letters and numbers (\"" + name + "\" isn't).");
                if (Reserved.Contains(name)) throw new Exception(name + " is already an APRS service. Choose another group name.");
                if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Z]{1,2}\d[A-Z]{1,4}$") || name == me) throw new Exception(name + " looks like a callsign. Choose a name that isn't one.");
                if (!names.Add(name)) throw new Exception("Two groups are named " + name + ".");
                string via = S(g, "via"); if (via != "rf" && via != "is") via = "both";
                string welcome = S(g, "welcome").Replace("{", "").Replace("|", "").Replace("~", "").Trim(); if (welcome.Length > 67) welcome = welcome.Substring(0, 67);
                clean.Add(new Dictionary<string, object> { { "name", name }, { "welcome", welcome }, { "open", B(g, "open", true) }, { "allow", S(g, "allow").ToUpperInvariant() },
                    { "via", via }, { "hours", Math.Max(1, Math.Min(72, D(g, "hours", 12))) }, { "max", Math.Max(1, Math.Min(50, (int)D(g, "max", 20))) }, { "paused", B(g, "paused", false) }, { "was", S(g, "was").ToUpperInvariant() } });
            }
            string before = string.Join(" ", Names().OrderBy(x => x));
            lock (gate)
            {
                var m = Mem();
                foreach (var g in clean)   // renamed: move the members and tell them
                {
                    string was = S(g, "was"); g.Remove("was");
                    if (was.Length > 0 && was != S(g, "name") && m.ContainsKey(was))
                    {
                        var mem = m[was]; m.Remove(was); m[S(g, "name")] = mem;
                        foreach (var kv in mem) Reply(g, kv.Key, S(kv.Value, "via"), was + " is now called " + S(g, "name") + ". Send messages to " + S(g, "name") + ".");
                        var l = Log2(); if (l.ContainsKey(was)) { l[S(g, "name")] = l[was]; l.Remove(was); }
                    }
                }
                foreach (var k in m.Keys.Where(k => !clean.Any(g => S(g, "name") == k)).ToList()) m.Remove(k);
                SaveMem(m);
                Settings.Set("groups", Program.Json.Serialize(clean));
            }
            if (string.Join(" ", Names().OrderBy(x => x)) != before) AprsIs.Reconnect();   // the internet feed asks for messages to the group names
            Log.Write("Groups saved: " + string.Join(", ", clean.Select(g => S(g, "name") + (B(g, "paused", false) ? " (paused)" : ""))));
            Changed();
        }
        static DateTime lastExpire;
        public static void Expire()
        {
            if ((DateTime.UtcNow - lastExpire).TotalSeconds < 60) return; lastExpire = DateTime.UtcNow;
            bool ch = false;
            lock (gate)
            {
                var m = Mem(); var cfg = Cfg();
                foreach (var g in cfg)
                {
                    Dictionary<string, Dictionary<string, object>> mem; if (!m.TryGetValue(S(g, "name"), out mem)) continue;
                    long cutoff = Jobs.Now() - (long)(D(g, "hours", 12) * 3600000);
                    foreach (var k in mem.Where(x => (long)D(x.Value, "last", 0) < cutoff).Select(x => x.Key).ToList()) { mem.Remove(k); AddLog(S(g, "name"), k, "dropped after " + D(g, "hours", 12) + " hours quiet", "sys"); ch = true; }
                }
                if (ch) SaveMem(m);
            }
            if (ch) Changed();
        }
        public static Dictionary<string, object> State()
        {
            lock (gate)
            {
                var m = Mem(); var l = Log2();
                return new Dictionary<string, object> { { "groups", Cfg() }, { "members", m },
                    { "log", Cfg().ToDictionary(g => S(g, "name"), g => { List<Dictionary<string, object>> x; return l.TryGetValue(S(g, "name"), out x) ? (object)x.Skip(Math.Max(0, x.Count - 150)).ToList() : new List<object>(); }) },
                    { "replyWindow", lastRelay.Where(x => (DateTime.UtcNow - x.Value.Item2).TotalMinutes < 30).Select(x => x.Key).ToList() },
                    { "autoAnswer", MsgHost.AutoAnswer }, { "me", Station.Call() }, { "outbox", MsgHost.Outbox.Count } };
            }
        }
        static void Changed() { ThreadPool.QueueUserWorkItem(_ => { try { Events.Publish(new Dictionary<string, object> { { "type", "groups" }, { "state", State() }, { "ts", Jobs.Now() } }); } catch { } }); }
    }

    // ---------------------------------------------------------------- Aircraft sent to APRS as objects
    // Chosen aircraft (or, optionally, every law, fire, medical and Coast Guard aircraft) are sent as APRS objects
    // named by callsign or tail number, with course, speed and altitude. When an aircraft hasn't had a position
    // for 3 minutes, or you stop it, its object is killed (through KillQueue).
    static class AcBeacons
    {
        static readonly object gate = new object();
        static Timer timer;
        public const int MaxAtOnce = 10;
        public static void Init() { timer = new Timer(_ => Tick(), null, 10000, 10000); }
        static string S(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static long L(Dictionary<string, object> o, string k) { double v; double.TryParse(S(o, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v); return (long)v; }
        public static List<Dictionary<string, object>> List()
        {
            try { return Program.Json.Deserialize<List<Dictionary<string, object>>>(Settings.Get("acSend") ?? "[]") ?? new List<Dictionary<string, object>>(); }
            catch { return new List<Dictionary<string, object>>(); }
        }
        static void SaveList(List<Dictionary<string, object>> l) { Settings.Set("acSend", Program.Json.Serialize(l)); Changed(l); }
        public static Dictionary<string, object> Auto()
        {
            try { return Program.Json.Deserialize<Dictionary<string, object>>(Settings.Get("acSendAuto") ?? "{}") ?? new Dictionary<string, object>(); }
            catch { return new Dictionary<string, object>(); }
        }
        // Ships have their own automatic settings (before 1.27 they were part of the aircraft ones: carried over once).
        public static Dictionary<string, object> ShipAuto()
        {
            try
            {
                var j = Settings.Get("shSendAuto");
                if (j == null)
                {
                    var a = Auto(); bool sh = S(a, "ships") == "True" || S(a, "ships") == "true", w = S(a, "wsf") == "True" || S(a, "wsf") == "true";
                    var d = new Dictionary<string, object> { { "on", (sh || w) && (S(a, "on") == "True" || S(a, "on") == "true") }, { "via", Via(S(a, "via")) }, { "every", Every(L(a, "every")) }, { "from", S(a, "from") }, { "path", S(a, "path") }, { "ships", sh }, { "wsf", w } };
                    Settings.Set("shSendAuto", Program.Json.Serialize(d)); return d;
                }
                return Program.Json.Deserialize<Dictionary<string, object>>(j) ?? new Dictionary<string, object>();
            }
            catch { return new Dictionary<string, object>(); }
        }
        public static void SetShipAuto(bool on, string via, long every, string from, string path, bool ships, bool wsf)
        {
            on = on && (ships || wsf);
            Settings.Set("shSendAuto", Program.Json.Serialize(new Dictionary<string, object> { { "on", on }, { "via", Via(via) }, { "every", Every(every) }, { "from", on ? From(from) : (from ?? "") }, { "path", Path(path) }, { "ships", ships }, { "wsf", wsf } }));
            List<Dictionary<string, object>> gone;
            lock (gate) { var l = List(); gone = l.Where(x => Convert.ToBoolean(x.ContainsKey("auto") ? x["auto"] : false) && S(x, "hex").StartsWith("S:") && (!on || (S(x, "role") == "wsf" ? !wsf : !ships))).ToList(); l.RemoveAll(gone.Contains); SaveList(l); }
            foreach (var e in gone) Kill(e, "automatic sending changed");
            ThreadPool.QueueUserWorkItem(_ => Tick());
        }
        static double AngleDiff(double a, double b) { double d = Math.Abs(a - b) % 360; return d > 180 ? 360 - d : d; }
        // Smart updates: a turn, a climb or descent, or a big speed change sends an update early (never more than once a minute).
        static bool Changed(Dictionary<string, object> e, Adsb.Snap a)
        {
            if (!e.ContainsKey("sTrk") || a.Trk < 0) return false;
            double trk = L(e, "sTrk"), spd = L(e, "sSpd"), alt = L(e, "sAlt");
            if (a.Ship) return (a.Spd >= 2 && AngleDiff(a.Trk, trk) > 20) || Math.Abs(a.Spd - spd) >= Math.Max(3, spd * 0.3);
            return (a.Spd >= 30 && AngleDiff(a.Trk, trk) > 20) || (a.Alt != int.MinValue && Math.Abs(a.Alt - alt) >= 1000) || Math.Abs(a.Spd - spd) >= Math.Max(30, spd * 0.2);
        }
        static bool Parked(Adsb.Snap a) { return a.Ship ? a.Spd >= 0 && a.Spd < 1 : a.Spd >= 0 && a.Spd < 5; }
        static void Changed(List<Dictionary<string, object>> l) { Events.Publish(new Dictionary<string, object> { { "type", "acSend" }, { "list", l }, { "ts", Jobs.Now() } }, true); }

        static string Via(string v) { return v == "is" || v == "both" ? v : "rf"; }
        static int Every(long m) { return m < 1 ? 2 : m > 30 ? 30 : (int)m; }
        static string From(string f)
        {
            f = (f ?? "").Trim().ToUpperInvariant();
            if (!System.Text.RegularExpressions.Regex.IsMatch(f, @"^[A-Z0-9]{1,6}(-\d{1,2})?$")) throw new Exception("Set your callsign (MYCALL) in Configuration first.");
            return f;
        }
        static string Path(string p)
        {
            p = (p ?? "").Trim().ToUpperInvariant().Replace(" ", "");
            if (p.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(p, @"^[A-Z0-9\-]+(,[A-Z0-9\-]+){0,7}$")) throw new Exception("The path should look like WIDE2-1.");
            return p;
        }
        public static string NameFor(Adsb.Snap a)
        {
            string n = (a.Call ?? "").Trim().ToUpperInvariant();
            if (n.Length == 0) n = (a.N ?? "").ToUpperInvariant();
            if (n.Length == 0) n = a.Hex.Replace("S:", "").TrimStart('~');
            n = System.Text.RegularExpressions.Regex.Replace(n, @"[^A-Z0-9\-]", "");
            return n.Length > 9 ? n.Substring(0, 9) : n;
        }
        // APRS symbols: helicopter, small aircraft, glider, balloon, large aircraft.
        static string Sym(string kind) { return kind == "heli" ? "/X" : kind == "small" ? "/'" : kind == "glider" ? "/g" : kind == "balloon" ? "/O" : "/^"; }
        // The object record that ObjectBeacons sends.
        static Dictionary<string, object> Rec(Dictionary<string, object> e, Adsb.Snap a)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string ext = (a.Trk >= 0 && a.Spd >= 0 ? (a.Trk == 0 ? 360 : a.Trk).ToString("000") + "/" + Math.Min(a.Spd, 999).ToString("000") : "");
            string alt = a.Alt != int.MinValue ? "/A=" + Math.Max(0, a.Alt).ToString("000000") : "";
            string what = (a.Role == "cg" ? "Coast Guard " : "") + (a.Model != null ? a.Model.Trim() + " " : "");
            string comment = ext + alt + " " + (a.Ship ? (a.Role == "cg" ? "Coast Guard " : a.Role == "wsf" ? "WA State Ferry " : "") + "MMSI " + a.N + " via AIS" : (what + "via ADS-B").Trim());
            if (comment.Length > 43) comment = comment.Substring(0, 43);
            return new Dictionary<string, object> { { "name", S(e, "name") }, { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) }, { "sym", a.Ship ? (a.Sail ? "/Y" : "/s") : Sym(a.Kind) },
                { "comment", comment.Trim() }, { "from", S(e, "from") }, { "path", S(e, "path") }, { "via", S(e, "via") }, { "ac", "1" } };
        }

        public static Dictionary<string, object> Start(string hex, string via, long every, string from, string path)
        {
            hex = (hex ?? "").Trim().ToUpperInvariant();
            var a = All().FirstOrDefault(x => x.Hex == hex);
            if (a == null) throw new Exception(hex.StartsWith("S:") ? "That ship has no recent position." : "That aircraft has no recent position.");
            from = From(from); path = Path(path); via = Via(via);
            Dictionary<string, object> e;
            lock (gate)
            {
                var l = List();
                e = l.FirstOrDefault(x => S(x, "hex") == hex);
                if (e == null)
                {
                    if (l.Count >= MaxAtOnce) throw new Exception("At most " + MaxAtOnce + " aircraft can be sent to APRS at once. Stop one first.");
                    e = new Dictionary<string, object> { { "hex", hex }, { "name", NameFor(a) } }; l.Add(e);
                }
                e["via"] = via; e["every"] = Every(every); e["from"] = from; e["path"] = path; e["auto"] = false; e["last"] = 0L;
                KillQueue.Cancel(S(e, "name"));
                SaveList(l);
            }
            Log.Write("Sending aircraft " + hex + " to APRS as object " + S(e, "name") + " by " + via + " every " + S(e, "every") + " min");
            ThreadPool.QueueUserWorkItem(_ => Tick());
            return e;
        }
        public static void Stop(string hex)
        {
            Dictionary<string, object> e = null;
            lock (gate)
            {
                var l = List(); e = l.FirstOrDefault(x => S(x, "hex") == (hex ?? "").ToUpperInvariant());
                if (e == null) return;
                l.Remove(e);
                if (Convert.ToBoolean(e.ContainsKey("auto") ? e["auto"] : false)) { var skip = SkipList(); skip.Add(S(e, "hex")); Settings.Set("acSendSkip", string.Join(",", skip)); }
                SaveList(l);
            }
            Kill(e, "stopped");
        }
        static HashSet<string> SkipList() { return new HashSet<string>((Settings.Get("acSendSkip") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)); }
        static List<Adsb.Snap> All() { var l = Adsb.All(); l.AddRange(Ais.Snaps()); return l; }
        static bool AutoRole(Adsb.Snap a, bool ships, bool wsf)
        {
            if (!a.Ship) return a.Role == "law" || a.Role == "fire" || a.Role == "med" || a.Role == "cg";
            return (ships && (a.Role == "cg" || a.Role == "law" || a.Role == "sar")) || (wsf && a.Role == "wsf");
        }
        public static void SetAuto(bool on, string via, long every, string from, string path) { SetAuto(on, via, every, from, path, true, false, false); }
        public static void SetAuto(bool on, string via, long every, string from, string path, bool planes, bool ships, bool wsf)
        {
            on = on && (planes || ships || wsf);
            ShipAuto();   // carry any old ship choices over first
            var d = new Dictionary<string, object> { { "on", on && planes }, { "via", Via(via) }, { "every", Every(every) }, { "from", on ? From(from) : (from ?? "") }, { "path", Path(path) }, { "planes", true } };
            Settings.Set("acSendAuto", Program.Json.Serialize(d));
            if (!(on && planes))
            {
                List<Dictionary<string, object>> gone;
                lock (gate) { var l = List(); gone = l.Where(x => Convert.ToBoolean(x.ContainsKey("auto") ? x["auto"] : false) && !S(x, "hex").StartsWith("S:")).ToList(); l.RemoveAll(gone.Contains); SaveList(l); }
                foreach (var e in gone) Kill(e, "automatic sending turned off");
            }
            Settings.Set("acSendSkip", "");
            ThreadPool.QueueUserWorkItem(_ => Tick());
        }
        static void Kill(Dictionary<string, object> e, string why)
        {
            var rec = new Dictionary<string, object> { { "name", S(e, "name") }, { "lat", e.ContainsKey("lat") ? e["lat"] : 0 }, { "lon", e.ContainsKey("lon") ? e["lon"] : 0 },
                { "sym", e.ContainsKey("sym") ? e["sym"] : "/^" }, { "comment", "" }, { "from", S(e, "from") }, { "path", S(e, "path") }, { "via", S(e, "via") }, { "ac", "1" } };
            if (S(e, "sent") == "True" || S(e, "sent") == "true") KillQueue.Add(rec);
            Log.Write("Stopped sending aircraft " + S(e, "hex") + " (" + S(e, "name") + ") to APRS: " + why);
        }

        static int busy;
        static void Tick()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                var planes = All().ToDictionary(x => x.Hex);
                var auto = Auto(); bool autoOn = S(auto, "on") == "True" || S(auto, "on") == "true";
                var sauto = ShipAuto(); bool shipOn = S(sauto, "on") == "True" || S(sauto, "on") == "true";
                bool aShips = shipOn && (S(sauto, "ships") == "True" || S(sauto, "ships") == "true"), aWsf = shipOn && (S(sauto, "wsf") == "True" || S(sauto, "wsf") == "true");
                var toKill = new List<Tuple<Dictionary<string, object>, string>>(); var toSend = new List<Tuple<Dictionary<string, object>, Adsb.Snap>>();
                lock (gate)
                {
                    var l = List(); bool changed = false;
                    if (autoOn || shipOn)
                    {
                        var skip = SkipList();
                        foreach (var a in planes.Values.Where(x => (x.Ship ? shipOn : autoOn) && AutoRole(x, aShips, aWsf) && x.Age < (x.Ship ? 600 : 60) && !skip.Contains(x.Hex)))
                        {
                            if (l.Any(x => S(x, "hex") == a.Hex) || l.Count >= MaxAtOnce) continue;
                            var c = a.Ship ? sauto : auto;
                            l.Add(new Dictionary<string, object> { { "hex", a.Hex }, { "name", NameFor(a) }, { "via", Via(S(c, "via")) }, { "every", Every(L(c, "every")) },
                                { "from", S(c, "from") }, { "path", S(c, "path") }, { "auto", true }, { "last", 0L }, { "role", a.Role ?? "" } });
                            changed = true;
                        }
                    }
                    foreach (var e in l.ToList())
                    {
                        Adsb.Snap a; planes.TryGetValue(S(e, "hex"), out a);
                        bool isAuto = Convert.ToBoolean(e.ContainsKey("auto") ? e["auto"] : false);
                        bool isShip = S(e, "hex").StartsWith("S:");
                        string why = a == null || a.Age > (isShip ? 600 : 180) ? (isShip ? "not heard for 10 minutes" : "no position for 3 minutes") : isAuto && ((isShip && !shipOn) || (!isShip && !autoOn) || !AutoRole(a, aShips, aWsf)) ? "no longer tagged" : null;
                        if (why != null) { l.Remove(e); toKill.Add(Tuple.Create(e, why)); changed = true; continue; }
                        double every = L(e, "every"), since = Jobs.Now() - L(e, "last");
                        // Parked aircraft and ships at anchor slow down: 2, 4, 8, 16 then 30 minutes (or your rate if slower).
                        if (Parked(a)) every = Math.Min(30, Math.Max(every, Math.Pow(2, Math.Max(1, Math.Min(5, L(e, "still") + 1)))));
                        bool timer = since >= every * 60000 - 5000, smart = since >= 60000 && Changed(e, a);
                        if (timer || smart) { e["why"] = smart && !timer ? "change" : "timer"; toSend.Add(Tuple.Create(e, a)); }
                    }
                    if (changed) SaveList(l);
                }
                foreach (var k in toKill) Kill(k.Item1, k.Item2);
                foreach (var t in toSend)
                {
                    var rec = Rec(t.Item1, t.Item2);
                    bool ok = ObjectBeacons.SendRaw(rec);
                    lock (gate)
                    {
                        var l = List(); var e = l.FirstOrDefault(x => S(x, "hex") == S(t.Item1, "hex")); if (e == null) continue;
                        e["last"] = ok ? Jobs.Now() : Jobs.Now() - L(e, "every") * 60000 + 30000;   // not sent (TNC off / APRS-IS not ready): try again in 30 s
                        if (ok)
                        {
                            e["sent"] = true; e["lat"] = rec["lat"]; e["lon"] = rec["lon"]; e["sym"] = rec["sym"]; e["lastSent"] = Jobs.Now();
                            var a = t.Item2; e["sTrk"] = a.Trk; e["sSpd"] = a.Spd; e["sAlt"] = a.Alt == int.MinValue ? 0 : a.Alt;
                            e["still"] = Parked(a) ? L(e, "still") + 1 : 0;
                            if (S(t.Item1, "why") == "change") Log.Write("Sent " + S(e, "name") + " early: it turned, climbed or changed speed");
                        }
                        e["err"] = ok ? "" : (S(e, "via") == "is" ? "APRS-IS transmit isn't ready" : "the TNC isn't running");
                        SaveList(l);
                    }
                }
            }
            catch (Exception ex) { Log.Write("Aircraft to APRS: " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }
    }

    // ---------------------------------------------------------------- Kill packets, repeated so other stations really remove the object
    // Each removed object is sent as killed three times: right away, after about 1 minute and after about 5 minutes,
    // separately for radio and internet. A radio kill waits while the TNC is stopped (kept in settings across restarts).
    static class KillQueue
    {
        static readonly object gate = new object();
        static Timer timer;
        static readonly int[] Steps = { 0, 60, 300 };   // seconds after the removal
        public static void Init() { timer = new Timer(_ => Tick(), null, 5000, 10000); }
        static List<Dictionary<string, object>> Load()
        {
            try { return Program.Json.Deserialize<List<Dictionary<string, object>>>(Settings.Get("killQueue") ?? "[]") ?? new List<Dictionary<string, object>>(); }
            catch { return new List<Dictionary<string, object>>(); }
        }
        static void Save(List<Dictionary<string, object>> l) { Settings.Set("killQueue", Program.Json.Serialize(l)); }
        static string S(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static long L(Dictionary<string, object> o, string k) { long v; long.TryParse(S(o, k), out v); return v; }

        // Queue the kills for an object record (name, lat, lon, sym, from, path, via).
        public static void Add(Dictionary<string, object> rec)
        {
            string via = S(rec, "via"); long now = Jobs.Now();
            lock (gate)
            {
                var l = Load();
                l.RemoveAll(x => S(x, "name") == S(rec, "name"));
                foreach (var ch in via == "both" ? new[] { "rf", "is" } : new[] { via == "is" ? "is" : "rf" })
                {
                    var e = new Dictionary<string, object>(rec); e["via"] = ch; e["step"] = 0; e["due"] = now; e["queued"] = now;
                    l.Add(e);
                }
                Save(l);
            }
            ThreadPool.QueueUserWorkItem(_ => { for (int i = 0; i < 40 && busy == 1; i++) Thread.Sleep(250); Tick(); });   // the first kill right away, even if a round is running
        }
        // A new object with the same name cancels kills still waiting for the old one.
        public static void Cancel(string name) { lock (gate) { var l = Load(); if (l.RemoveAll(x => S(x, "name") == name) > 0) Save(l); } }
        public static int Pending() { lock (gate) return Load().Count; }

        static int busy;
        static void Tick()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                List<Dictionary<string, object>> due; long now = Jobs.Now();
                bool rf = Jobs.TncRunning && ObjectBeacons.KissPort != 0, inet = AprsIs.Verified && AprsIs.TxEnabled;
                lock (gate)
                {
                    var l = Load();
                    int before = l.Count;
                    l.RemoveAll(x => now - L(x, "queued") > 3L * 24 * 3600 * 1000);   // give up after 3 days
                    if (l.Count != before) Save(l);
                    due = l.Where(x => L(x, "due") <= now && (S(x, "via") == "is" ? inet : rf)).ToList();
                }
                foreach (var e in due)
                {
                    bool ok = ObjectBeacons.SendKill(e);
                    // Our own map doesn't hear our own transmissions: tell it the object is gone.
                    if (ok) Events.Publish(new Dictionary<string, object> { { "type", "objKill" }, { "name", S(e, "name") }, { "ts", Jobs.Now() } });
                    lock (gate)
                    {
                        var l = Load();
                        var x = l.FirstOrDefault(y => S(y, "name") == S(e, "name") && S(y, "via") == S(e, "via"));
                        if (x == null) continue;
                        if (!ok) continue;                                   // try again on the next tick
                        int step = (int)L(x, "step") + 1;
                        if (step >= Steps.Length) l.Remove(x);
                        else { x["step"] = step; x["due"] = Jobs.Now() + (Steps[step] - Steps[step - 1]) * 1000L; }
                        Save(l);
                    }
                }
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        }
    }

    // ---------------------------------------------------------------- APRS objects sent by CommsUnit
    // Objects are kept in settings.json and sent through Dire Wolf's KISS port: when created or changed,
    // then on their own schedule while the TNC runs, even with the window closed. Deleting one sends it
    // marked as killed (repeated by KillQueue), so other stations remove it.
    static class ObjectBeacons
    {
        public static volatile int KissPort = 0;
        static readonly object gate = new object();
        static Timer timer;

        public static void Init() { timer = new Timer(_ => Tick(), null, 15000, 15000); }

        public static List<Dictionary<string, object>> List()
        {
            try
            {
                string j = Settings.Get("objects");
                if (string.IsNullOrEmpty(j)) return new List<Dictionary<string, object>>();
                return Program.Json.Deserialize<List<Dictionary<string, object>>>(j) ?? new List<Dictionary<string, object>>();
            }
            catch { return new List<Dictionary<string, object>>(); }
        }
        static void SaveList(List<Dictionary<string, object>> l) { Settings.Set("objects", Program.Json.Serialize(l)); }
        static string S(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static double D(Dictionary<string, object> o, string k) { double d; double.TryParse(S(o, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d); return d; }

        public static string CleanName(string n) { n = (n ?? "").Trim(); return n.Length > 9 ? n.Substring(0, 9) : n; }

        // Add or change an object (matched by its old name), then send it.
        public static Dictionary<string, object> Get(string name) { lock (gate) { var x = List().FirstOrDefault(y => S(y, "name") == name); return x == null ? null : new Dictionary<string, object>(x); } }
        // Remove everywhere: one last update with "CLEARED" in front of the comment (for maps such as aprs.fi that keep
        // showing a killed object for a while), then the usual kill.
        public static void RemoveEverywhere(string name)
        {
            var o = Get(name); if (o == null) return;
            var c = new Dictionary<string, object>(o); c["oldName"] = name;
            // Keep a drawing's own parts in place: an area object's Tyy/Cxx stays first, a multiline's " }…{id}" stays last.
            string oc = S(o, "comment"), head = "", tail = "", stamp = "CLEARED " + DateTime.Now.ToString("HH:mm") + " ";
            var am = System.Text.RegularExpressions.Regex.Match(oc, @"^\d\d\d[/1]\d\d\d(\{\d+\})?"); if (S(o, "sym") == "\\l" && am.Success) { head = am.Value; oc = oc.Substring(head.Length); }
            var mm = System.Text.RegularExpressions.Regex.Match(oc, @"\s?\}[a-l][0-9?][!-~][!-z]*\{[0-9A-Za-z]{5}\s*$"); if (mm.Success) { tail = mm.Value; oc = oc.Substring(0, mm.Index); }
            string cm = stamp + oc.Trim(); int room = (tail.Length > 0 ? 200 : 43) - head.Length - tail.Length; if (cm.Length > room) cm = cm.Substring(0, Math.Max(0, room));
            c["comment"] = head + cm + tail;
            c.Remove("paused");
            try { Save(c); } catch { }
            new Thread(() => { Thread.Sleep(4000); Delete(name); }) { IsBackground = true }.Start();
        }
        // Another station (not linked) sent one of this station's objects under its own call, or killed it: it took the
        // object over. Stop sending ours so the two don't fight, and log it with Restore.
        static readonly System.Text.RegularExpressions.Regex ObjPos = new System.Text.RegularExpressions.Regex(@"^;(.{9})([*_])\d{6}[zh/](\d{2})(\d{2}\.\d{2})([NS]).(\d{3})(\d{2}\.\d{2})([EW])(.)(.*)$");
        public static void CheckHeard(string line)
        {
            int gt = line.IndexOf('>'), c = line.IndexOf(':'); if (gt < 1 || c < gt) return;
            string info = line.Substring(c + 1); if (!info.StartsWith(";")) return;
            var m = ObjPos.Match(info); if (!m.Success) return;
            string name = m.Groups[1].Value.TrimEnd(), src = line.Substring(0, gt).TrimEnd('*').ToUpperInvariant();
            var o = Get(name); if (o == null || S(o, "paused") == "1") return;
            string sb = License.Base(src);
            if (sb == License.Base(S(o, "from")) || sb == License.Base(Station.Call() ?? "") || sb == License.Base(Links.ObjectCall() ?? "")) return;
            if (Links.LinkedCalls().Any(x => License.Base(x) == sb)) return;   // a linked station: its change comes over the link
            double lat = int.Parse(m.Groups[3].Value) + double.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture) / 60; if (m.Groups[5].Value == "S") lat = -lat;
            double lon = int.Parse(m.Groups[6].Value) + double.Parse(m.Groups[7].Value, System.Globalization.CultureInfo.InvariantCulture) / 60; if (m.Groups[8].Value == "W") lon = -lon;
            double dLat = (lat - D(o, "lat")) * 111.0, dLon = (lon - D(o, "lon")) * 111.0 * Math.Cos(lat * Math.PI / 180);
            if (Math.Sqrt(dLat * dLat + dLon * dLon) > 1.0) return;   // same name somewhere else (frequency objects are reused): not ours
            bool kill = m.Groups[2].Value == "_"; string comment = m.Groups[10].Value.Trim();
            if (!kill && comment == S(o, "comment") && m.Groups[9].Value == S(o, "sym").Substring(1)) return;   // just someone repeating ours
            lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == name); if (x == null) return; x["paused"] = "1"; x["takenBy"] = src; SaveList(l); }
            ObjLog.Add(kill ? "removed" : "takenOver", name, o, null, src, src, "", S(o, "from"), Links.MyIdPublic, kill ? "Killed by " + src + " (not a linked station)" : "Taken over by " + src + ": " + (comment.Length > 0 ? "“" + comment + "”" : "changed"));
            Log.Write("Object " + name + (kill ? " was killed by " : " was taken over by ") + src + "; this station stopped sending it (Restore in My objects)");
        }

        public static Dictionary<string, object> Save(Dictionary<string, object> o) { return Save(o, -1); }
        // Objects from a CSV file: saved without a burst of transmissions; they go out one a minute, in order.
        public static Dictionary<string, object> Import(List<Dictionary<string, object>> rows, bool replace)
        {
            var errs = new List<string>(); int n = 0;
            if (replace) foreach (var o in List().ToList()) Delete(S(o, "name"));
            foreach (var o in rows)
            {
                try { Save(o, n); n++; } catch (Exception ex) { errs.Add((S(o, "name").Length > 0 ? S(o, "name") : "a row") + ": " + ex.Message); }
            }
            return new Dictionary<string, object> { { "added", n }, { "errors", errs } };
        }
        static Dictionary<string, object> Save(Dictionary<string, object> o, int queued)
        {
            string name = CleanName(S(o, "name")), old = CleanName(S(o, "oldName"));
            if (name.Length == 0 || !System.Text.RegularExpressions.Regex.IsMatch(name, @"^[\x20-\x7E]+$")) throw new Exception("Give the object a name of 1 to 9 letters, numbers or symbols.");
            double lat = D(o, "lat"), lon = D(o, "lon");
            if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) throw new Exception("That position isn't valid.");
            string sym = S(o, "sym"); if (sym.Length != 2) sym = "/r";
            string from = S(o, "from").Trim().ToUpperInvariant();
            if (!System.Text.RegularExpressions.Regex.IsMatch(from, @"^[A-Z0-9]{1,6}(-\d{1,2})?$")) throw new Exception("Set your callsign (MYCALL) in Configuration first.");
            string path = S(o, "path").Trim().ToUpperInvariant().Replace(" ", "");
            if (path.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(path, @"^[A-Z0-9\-]+(,[A-Z0-9\-]+){0,7}$")) throw new Exception("The path should look like WIDE2-1.");
            int every = (int)D(o, "every"); if (every < 0) every = 0; if (every > 0 && every < 5) every = 5;
            // A multiline drawing (" }…{id}" at the end) needs more room than the usual 43 characters; a packet still fits in 256.
            string comment = S(o, "comment"); int maxC = System.Text.RegularExpressions.Regex.IsMatch(comment, @"\}[a-l][0-9?][!-~][!-z]*\{[0-9A-Za-z]{5}\s*$") ? 200 : 43; if (comment.Length > maxC) comment = comment.Substring(0, maxC);
            var rec = new Dictionary<string, object> {
                { "name", name }, { "lat", Math.Round(lat, 5) }, { "lon", Math.Round(lon, 5) }, { "sym", sym }, { "comment", comment },
                { "path", path }, { "every", every }, { "from", from }, { "last", Jobs.Now() }, { "step", 0 },   // being sent now; the timer mustn't send it again
                { "via", S(o, "via") == "is" || S(o, "via") == "both" ? S(o, "via") : "rf" } };
            if (S(o, "nc") == "1") rec["nc"] = "1";   // sent for Net Control
            if (S(o, "taken").Length > 0) rec["taken"] = S(o, "taken");   // taken over from another station's object
            Dictionary<string, object> killed = null;
            KillQueue.Cancel(name);
            lock (gate)
            {
                var l = List();
                if (l.Any(x => S(x, "name") == name && name != old)) throw new Exception("There's already an object named " + name + ".");
                int i = l.FindIndex(x => S(x, "name") == (old.Length > 0 ? old : name));
                if (i >= 0) { if (S(l[i], "name") != name) killed = l[i]; l[i] = rec; } else l.Add(rec);
                SaveList(l);
            }
            if (killed != null) KillQueue.Add(killed);    // renamed: remove the old name from other maps
            if (queued >= 0)
            {
                // due in "queued" minutes (the timer sends anything 2 minutes old at step 0)
                rec["last"] = Jobs.Now() - 105000 + queued * 60000L; rec["step"] = 0;
                lock (gate) { var l = List(); int i = l.FindIndex(x => S(x, "name") == name); if (i >= 0) { l[i] = rec; SaveList(l); } }
            }
            else Send(rec, false);
            return rec;
        }

        public static void Delete(string name)
        {
            Dictionary<string, object> o = null;
            lock (gate)
            {
                var l = List();
                int i = l.FindIndex(x => S(x, "name") == name);
                if (i < 0) return;
                o = l[i]; l.RemoveAt(i); SaveList(l);
            }
            KillQueue.Add(o);
        }
        public static bool SendKill(Dictionary<string, object> o) { return Send(o, true); }
        // Stop sending an object without removing it from maps (another station sends it now).
        public static void Forget(string name) { lock (gate) { var l = List(); int i = l.FindIndex(x => S(x, "name") == name); if (i < 0) return; l.RemoveAt(i); SaveList(l); } }
        // Any packet by radio through Dire Wolf's KISS port.
        public static bool SendPacket(string from, string path, string info)
        {
            if (Demo.Playing || !Jobs.TncRunning || KissPort == 0) return false;
            try
            {
                using (var c = new TcpClient())
                {
                    c.Connect(IPAddress.Loopback, KissPort);
                    var st = c.GetStream(); var frame = Kiss(Ax25(from, "APDW18", path, info));
                    st.Write(frame, 0, frame.Length); st.Flush(); Thread.Sleep(200);
                }
                Log.Write("Sent " + from + ">APDW18" + (path.Length > 0 ? "," + path : "") + ":" + info);
                return true;
            }
            catch (Exception ex) { Log.Write("Couldn't send by radio: " + ex.Message); return false; }
        }
        public static bool SendRaw(Dictionary<string, object> o) { return Send(o, false); }
        // Send an AX.25 frame exactly as given (the digipeater keeps the source, destination and used digis).
        public static bool SendFrame(byte[] ax25, string what)
        {
            if (Demo.Playing || !Jobs.TncRunning || KissPort == 0) return false;
            try
            {
                using (var c = new TcpClient()) { c.Connect(IPAddress.Loopback, KissPort); var st = c.GetStream(); var f = Kiss(ax25); st.Write(f, 0, f.Length); st.Flush(); Thread.Sleep(150); }
                return true;
            }
            catch (Exception ex) { Log.Write("Couldn't send " + what + " by radio: " + ex.Message); return false; }
        }

        public static void TncReady() { ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(3000); Tick(); }); }

        static void Tick()
        {
            bool rf = Jobs.TncRunning && KissPort != 0, inet = (AprsIs.Verified && AprsIs.TxEnabled) || Links.CanRelayIs;
            if (!rf && !inet) return;
            List<Dictionary<string, object>> due;
            long now = Jobs.Now();
            // Decay: after a change the object goes out again after 2, 4, 8, 16 minutes..., settling at its own rate.
            Func<Dictionary<string, object>, double> gap = o => Math.Min(D(o, "every"), Math.Pow(2, Math.Max(1, Math.Min(5, D(o, "step")))));
            lock (gate) due = List().Where(o => S(o, "paused") != "1" && D(o, "every") > 0 && now - (long)D(o, "last") >= gap(o) * 60000 - 15000)
                .Where(o => S(o, "via") == "is" ? inet : S(o, "via") == "both" ? (rf || inet) : rf).ToList();
            foreach (var o in due) Send(o, false);
        }

        // "DDMM.mmN/DDDMM.mmW>" style position with the symbol's table and code.
        public static string Position(Dictionary<string, object> o)
        {
            double lat = D(o, "lat"), lon = D(o, "lon");
            string sym = S(o, "sym");
            string la = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:00}{1:00.00}{2}", (int)Math.Abs(lat), (Math.Abs(lat) - (int)Math.Abs(lat)) * 60, lat < 0 ? 'S' : 'N');
            string lo = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:000}{1:00.00}{2}", (int)Math.Abs(lon), (Math.Abs(lon) - (int)Math.Abs(lon)) * 60, lon < 0 ? 'W' : 'E');
            if (la.Contains("60.00")) la = la.Replace("60.00", "59.99");
            if (lo.Contains("60.00")) lo = lo.Replace("60.00", "59.99");
            return la + sym[0] + lo + sym[1];
        }

        public static string Info(Dictionary<string, object> o, bool kill)
        {
            double lat = D(o, "lat"), lon = D(o, "lon");
            string sym = S(o, "sym");
            var t = DateTime.UtcNow;
            string la = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:00}{1:00.00}{2}", (int)Math.Abs(lat), (Math.Abs(lat) - (int)Math.Abs(lat)) * 60, lat < 0 ? 'S' : 'N');
            string lo = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:000}{1:00.00}{2}", (int)Math.Abs(lon), (Math.Abs(lon) - (int)Math.Abs(lon)) * 60, lon < 0 ? 'W' : 'E');
            if (la.Contains("60.00")) la = la.Replace("60.00", "59.99");
            if (lo.Contains("60.00")) lo = lo.Replace("60.00", "59.99");
            return ";" + S(o, "name").PadRight(9) + (kill ? "_" : "*") + t.ToString("ddHHmm") + "z" + la + sym[0] + lo + sym[1] + S(o, "comment");
        }

        // Send now: one object right away (at most once every 30 seconds each), or all of them a few seconds apart.
        static readonly Dictionary<string, DateTime> sentNow = new Dictionary<string, DateTime>();
        public static string SendNow(string name)
        {
            Dictionary<string, object> o; lock (gate) o = List().FirstOrDefault(x => S(x, "name") == name);
            if (o == null) throw new Exception("There's no object named " + name + ".");
            lock (sentNow) { DateTime t; if (sentNow.TryGetValue(name, out t) && (DateTime.UtcNow - t).TotalSeconds < 30) return name + " was sent " + (int)(DateTime.UtcNow - t).TotalSeconds + " seconds ago; it can go again in " + (30 - (int)(DateTime.UtcNow - t).TotalSeconds) + " seconds."; sentNow[name] = DateTime.UtcNow; }
            if (Links.ObjectsGoToNc && S(o, "nc") != "1") { Links.RequestObject(o, false); return "Asked Net Control to send " + name + "."; }
            string via = S(o, "via");
            bool ok = Send(o, false);
            string how = via == "is" ? "to APRS-IS" : via == "both" ? "by radio and APRS-IS" : "by radio";
            if (ok) return "Sent " + name + " " + how + ".";
            return "Couldn't send " + name + " now: " + (via != "is" && !(Jobs.TncRunning && KissPort != 0) ? "the TNC isn't running" : "APRS-IS isn't available") + ". It goes out as soon as it can.";
        }
        public static string SendAllNow()
        {
            List<string> names; lock (gate) names = List().Select(x => S(x, "name")).ToList();
            if (names.Count == 0) return "There are no objects to send.";
            new Thread(() => { foreach (var n in names) { try { Log.Write("Send all now: " + SendNow(n)); } catch { } Thread.Sleep(3000); } }) { IsBackground = true, Name = "objects-sendall" }.Start();
            return "Sending " + names.Count + " object" + (names.Count == 1 ? "" : "s") + ", 3 seconds apart.";
        }

        static bool Send(Dictionary<string, object> o, bool kill)
        {
            if (Demo.Playing) return false;   // presentation mode: nothing is transmitted
            string from = Links.ObjectCall() ?? S(o, "from"), path = S(o, "path"), via = S(o, "via");   // Net Control's (or this station's) object callsign
            string info = Info(o, kill);
            bool toIs = via == "is" || via == "both", toRf = via != "is";
            bool isOk = false;
            History.Aprs((from ?? "N0CALL") + ">APDW18:" + info, Jobs.Now());   // your own objects are in the playback history too
            if (toIs)
            {
                var err = AprsIs.Send(from, info, (kill ? "removed object " : "object ") + S(o, "name"));
                if (err != null) Log.Write("Object " + S(o, "name") + " not sent to APRS-IS: " + err); else isOk = true;
            }
            if (!toRf)
            {
                if (isOk && !kill) lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { x["last"] = Jobs.Now(); x["step"] = D(x, "step") + 1; SaveList(l); } }
                else if (!isOk && !kill) lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { x["last"] = 0L; SaveList(l); } }
                if (!S(o, "ac").Equals("1")) Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", S(o, "name") }, { "sent", isOk }, { "kill", kill }, { "ts", Jobs.Now() } });
                return isOk;
            }
            string text = from + ">APDW18" + (path.Length > 0 ? "," + path : "") + ":" + info;
            if (!Jobs.TncRunning || KissPort == 0)
            {
                Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", S(o, "name") }, { "sent", false }, { "kill", kill }, { "ts", Jobs.Now() } });
                if (kill) Log.Write("Object " + S(o, "name") + " removed while the TNC is stopped; the kill will be sent when it starts");
                else lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { x["last"] = 0L; SaveList(l); } }   // send when the TNC starts
                return false;
            }
            try
            {
                using (var c = new TcpClient())
                {
                    c.Connect(IPAddress.Loopback, KissPort);
                    var st = c.GetStream();
                    var frame = Kiss(Ax25(from, "APDW18", path, info));
                    st.Write(frame, 0, frame.Length); st.Flush();
                    Thread.Sleep(300);
                }
                if (!kill) lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { x["last"] = Jobs.Now(); x["step"] = D(x, "step") + 1; SaveList(l); } }
                Log.Write("Sent object " + text);
                if (!S(o, "ac").Equals("1")) Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", S(o, "name") }, { "sent", true }, { "kill", kill }, { "ts", Jobs.Now() } });
                return true;
            }
            catch (Exception ex) { Log.Write("Couldn't send object " + S(o, "name") + ": " + ex.Message); return false; }
        }

        public static byte[] Addr(string call, bool last, bool cmd)
        {
            string c = call; int ssid = 0;
            int dash = call.IndexOf('-');
            if (dash >= 0) { c = call.Substring(0, dash); int.TryParse(call.Substring(dash + 1), out ssid); }
            var b = new byte[7];
            c = c.PadRight(6).Substring(0, 6);
            for (int i = 0; i < 6; i++) b[i] = (byte)(c[i] << 1);
            b[6] = (byte)(0x60 | ((ssid & 15) << 1) | (last ? 1 : 0) | (cmd ? 0x80 : 0));
            return b;
        }

        public static byte[] Ax25(string src, string dst, string path, string info)
        {
            var digis = path.Length > 0 ? path.Split(new[] { ',' }) : new string[0];
            var ms = new MemoryStream();
            ms.Write(Addr(dst, false, true), 0, 7);
            ms.Write(Addr(src, digis.Length == 0, false), 0, 7);
            for (int i = 0; i < digis.Length; i++) ms.Write(Addr(digis[i], i == digis.Length - 1, false), 0, 7);
            ms.WriteByte(0x03); ms.WriteByte(0xF0);
            var ib = Encoding.UTF8.GetBytes(info); ms.Write(ib, 0, ib.Length);
            return ms.ToArray();
        }

        public static byte[] Kiss(byte[] frame)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0xC0); ms.WriteByte(0x00);
            foreach (byte x in frame)
            {
                if (x == 0xC0) { ms.WriteByte(0xDB); ms.WriteByte(0xDC); }
                else if (x == 0xDB) { ms.WriteByte(0xDB); ms.WriteByte(0xDD); }
                else ms.WriteByte(x);
            }
            ms.WriteByte(0xC0);
            return ms.ToArray();
        }
    }


    // ---------------------------------------------------------------- Position beacon to APRS-IS
    static class IsBeacon
    {
        static Timer timer;
        public static void Init() { timer = new Timer(_ => Tick(), null, 60000, 60000); KissTnc.InitBeacon(); Backup.Init(); Bulletins.Init(); Tempest.Init(); Startup.Migrate(); DataLinks.Init(); Links.Init(); Updater.Init(); MapShare.Init(); Geofences.Init(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(5000); Saver.Refresh(); try { WinService.FixLinks(); } catch (Exception ex) { Log.Write("Shortcuts: couldn't check them: " + ex.Message); } }); }
        public static Dictionary<string, object> Cfg()
        {
            try { var j = Settings.Get("isBeacon"); return string.IsNullOrEmpty(j) ? new Dictionary<string, object>() : Program.Json.Deserialize<Dictionary<string, object>>(j); }
            catch { return new Dictionary<string, object>(); }
        }
        static string S(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        public static string SendNow()
        {
            var c = Cfg();
            double lat, lon;
            if (!double.TryParse(S(c, "lat"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lat) ||
                !double.TryParse(S(c, "lon"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lon)) return "set your station's location under Beacon first";
            string sym = S(c, "sym"); if (sym.Length != 2) sym = "/-";
            var o = new Dictionary<string, object> { { "lat", lat }, { "lon", lon }, { "sym", sym }, { "name", "" }, { "comment", S(c, "comment") } };
            string info = "=" + ObjectBeacons.Position(o) + S(c, "comment");
            string err = AprsIs.Send(S(c, "call"), info, "position beacon");
            if (err == null) { c["last"] = Jobs.Now(); Settings.Set("isBeacon", Program.Json.Serialize(c)); }
            return err;
        }
        static void Tick()
        {
            var c = Cfg();
            int every; int.TryParse(S(c, "every"), out every);
            if (every <= 0 || !AprsIs.TxEnabled || !AprsIs.Verified) return;
            long last; long.TryParse(S(c, "last"), out last);
            if (Jobs.Now() - last < every * 60000L - 30000) return;
            var err = SendNow(); if (err != null) Log.Write("APRS-IS beacon: " + err);
        }
    }

    // ---------------------------------------------------------------- APRS-IS receive-only feed for the map
    // Callsign checks before CommsUnit sends anything to APRS-IS.
    // Every call must look like an amateur callsign; US calls are also looked up in the FCC license data (callook.info).
    static class License
    {
        static readonly object gate = new object();
        public static string Base(string call) { return ((call ?? "").Trim().ToUpperInvariant().Split('-')[0]); }
        // prefix (1-2 characters, at least one letter), a digit, then a 1-4 letter suffix ending in a letter
        public static bool LooksAmateur(string call)
        {
            string c = Base(call);
            if (c == "N0CALL" || c == "NOCALL" || c == "MYCALL") return false;
            return System.Text.RegularExpressions.Regex.IsMatch(c, @"^(?:[A-Z]{1,2}|[A-Z][0-9]|[0-9][A-Z])[0-9][A-Z]{1,4}$");
        }
        public static bool IsUs(string call) { return System.Text.RegularExpressions.Regex.IsMatch(Base(call), @"^(?:A[A-L]|[KNW][A-Z]?)[0-9][A-Z]{1,3}$"); }

        // The last answer for each callsign: ok, what it said, and when it was checked.
        static Dictionary<string, object> Cache()
        {
            try { var d = Program.Json.DeserializeObject(Settings.Get("licCache") ?? "{}") as Dictionary<string, object>; if (d != null) return d; } catch { }
            return new Dictionary<string, object>();
        }
        public static Dictionary<string, object> Last(string call)
        {
            object v; return Cache().TryGetValue(Base(call), out v) ? v as Dictionary<string, object> : null;
        }
        static void Remember(string call, bool ok, string detail)
        {
            lock (gate)
            {
                var c = Cache();
                c[Base(call)] = new Dictionary<string, object> { { "ok", ok }, { "detail", detail }, { "ts", Jobs.Now() } };
                Settings.Set("licCache", Program.Json.Serialize(c));
            }
        }

        // Returns null when the callsign may send, or the reason it may not.
        public static string Check(string call, out string note)
        {
            note = "";
            string c = Base(call);
            if (!LooksAmateur(c)) return c.Length == 0 ? "no callsign is set" : c + " isn't an amateur callsign";
            if (!IsUs(c)) { note = "Callsign format checked (no license lookup outside the US)"; return null; }
            string err = null; bool? ok = null; string detail = "";
            try
            {
                Net.Guard();
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                string url = (Settings.Get("licenseUrl") ?? "https://callook.info/{0}/json").Replace("{0}", Uri.EscapeDataString(c));
                var rq = (HttpWebRequest)WebRequest.Create(url); rq.Timeout = 10000; rq.ReadWriteTimeout = 10000;
                rq.UserAgent = "CommsUnit/" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
                string json; using (var rs = rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) json = rd.ReadToEnd();
                var d = Program.Json.DeserializeObject(json) as Dictionary<string, object>;
                string st = d != null && d.ContainsKey("status") ? Convert.ToString(d["status"]).ToUpperInvariant() : "";
                if (st == "VALID")
                {
                    ok = true; detail = "Active US license"; bool club = d.ContainsKey("type") && Convert.ToString(d["type"]).ToUpperInvariant() == "CLUB";
                    var oi = d.ContainsKey("otherInfo") ? d["otherInfo"] as Dictionary<string, object> : null;
                    DateTime exp;
                    if (oi != null && oi.ContainsKey("expiryDate") && DateTime.TryParseExact(Convert.ToString(oi["expiryDate"]), "MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out exp))
                    {
                        if (exp.Date < DateTime.Today) { ok = false; detail = c + "'s license expired " + exp.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture); }
                        else detail = "Active US license, expires " + exp.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
                    }
                    if (club && ok == true) { detail = detail.Replace("Active US license", "Active US club license");
                    }
                }
                else if (st == "INVALID") { ok = false; detail = c + " isn't an active US amateur license"; }
                else err = "the license lookup is updating";
            }
            catch (Exception ex) { err = ex.Message; }
            if (ok.HasValue) { Remember(c, ok.Value, detail); note = detail; Log.Write("License check for " + c + ": " + detail); return ok.Value ? null : detail; }
            // The lookup couldn't be reached: a call that passed in the last 30 days keeps working.
            var last = Last(c);
            if (last != null && last.ContainsKey("ok") && (bool)last["ok"] && Jobs.Now() - Convert.ToInt64(last["ts"]) < 30L * 86400 * 1000)
            {
                note = "License lookup unreachable; using the check from " + new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(Convert.ToInt64(last["ts"])).ToLocalTime().ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture);
                Log.Write("License check for " + c + " couldn't be done (" + err + "); passed within 30 days, so allowed");
                return null;
            }
            Log.Write("License check for " + c + " couldn't be done: " + err);
            return "the license lookup couldn't be reached (" + err + "), so " + c + " can't be checked yet";
        }
    }

    // An extra APRS-IS login for one callsign, used only to send: a club or group call (Also send as), or, on the
    // services host, a linked station's own call for objects it relays. APRS-IS takes packets only from the call that
    // logged in, so each call needs its own login. The connection opens when needed and stays open.
    class IsLogin
    {
        readonly object gate = new object();
        public readonly string Call; string pass;
        TcpClient client; Stream stream; bool verified;
        public string State = "idle", Detail = "", LicenseNote = "", LicenseBlock = "";
        DateTime lastLic = DateTime.MinValue, lastTry = DateTime.MinValue;
        readonly Dictionary<string, DateTime> recent = new Dictionary<string, DateTime>();
        public DateTime LastUse = DateTime.UtcNow;
        public IsLogin(string call, string pass) { Call = License.Base(call); this.pass = (pass ?? "").Trim(); }
        public string Pass { get { return pass; } }
        public void SetPass(string p) { lock (gate) { if (p != pass) { pass = p ?? ""; CloseLocked(); } } }
        public void Close() { lock (gate) CloseLocked(); }
        void CloseLocked() { try { if (client != null) client.Close(); } catch { } client = null; stream = null; verified = false; }
        public void Recheck() { lock (gate) { lastLic = DateTime.MinValue; lastTry = DateTime.MinValue; CloseLocked(); Ensure(); } }
        string Ensure()
        {
            if (Call.Length == 0) return "no callsign";
            if (pass.Length == 0) return "APRS-IS needs " + Call + "'s passcode";
            if (pass != AprsIs.Passcode(Call).ToString()) return "the passcode for " + Call + " isn't right";
            if (lastLic == DateTime.MinValue || (DateTime.UtcNow - lastLic).TotalHours >= 12)
            {
                string note; var why = License.Check(Call, out note); lastLic = DateTime.UtcNow;
                LicenseNote = note; LicenseBlock = why ?? "";
                if (why != null) { State = "blocked"; Detail = why; }
            }
            if (LicenseBlock.Length > 0) return "sending as " + Call + " is blocked: " + LicenseBlock;
            if (client != null && client.Connected && verified) return null;
            if ((DateTime.UtcNow - lastTry).TotalSeconds < 20) return Detail.Length > 0 && State == "error" ? Detail : "connecting to APRS-IS as " + Call;
            lastTry = DateTime.UtcNow;
            if (Net.OfflineMode) { State = "error"; Detail = "working offline"; return Detail; }
            try
            {
                CloseLocked();
                string host = "rotate.aprs2.net"; int port = 14580; var ov = Settings.Get("aprsisServer");
                if (!string.IsNullOrEmpty(ov) && ov.Contains(":")) { host = ov.Substring(0, ov.LastIndexOf(':')); int.TryParse(ov.Substring(ov.LastIndexOf(':') + 1), out port); }
                State = "connecting"; Detail = host;
                var c = new TcpClient(); var ar = c.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(10000)) { try { c.Close(); } catch { } throw new Exception("no APRS-IS server answered"); }
                c.EndConnect(ar); c.ReceiveTimeout = 10000;
                var st = c.GetStream(); var rd = new StreamReader(st, Encoding.ASCII);
                var login = Encoding.ASCII.GetBytes("user " + Call + " pass " + pass + " vers CommsUnit " + Assembly.GetExecutingAssembly().GetName().Version.ToString(2) + "\r\n");
                st.Write(login, 0, login.Length);
                bool ok = false, got = false;
                for (int i = 0; i < 8; i++) { var l = rd.ReadLine(); if (l == null) break; if (l.Contains("logresp")) { got = true; ok = l.Contains(" verified") && !l.Contains("unverified"); break; } }
                if (!got) { c.Close(); throw new Exception("the APRS-IS server didn't answer the login"); }
                if (!ok) { c.Close(); State = "error"; Detail = "APRS-IS didn't accept the passcode for " + Call; return Detail; }
                client = c; stream = st; verified = true; State = "connected"; Detail = "Logged in to APRS-IS as " + Call;
                Log.Write("APRS-IS: logged in as " + Call + " (verified), to send objects under that call");
                new Thread(() => { try { c.ReceiveTimeout = 0; while (rd.ReadLine() != null) { } } catch { } lock (gate) { if (client == c) { client = null; stream = null; verified = false; State = "idle"; Detail = "Disconnected; reconnects for the next object"; } } }) { IsBackground = true, Name = "aprsis-extra" }.Start();
                return null;
            }
            catch (Exception ex) { State = "error"; Detail = ex.Message; return "APRS-IS as " + Call + ": " + ex.Message; }
        }
        public string Send(string src, string info, string what)
        {
            if (string.IsNullOrEmpty(info) || info.IndexOfAny(new[] { '\r', '\n' }) >= 0 || info.Length > 256) return "that packet isn't valid";
            src = (src ?? "").Trim().ToUpperInvariant(); if (License.Base(src) != Call) return "packets must come from " + Call;
            string line = src + ">APDW18,TCPIP*:" + info;
            lock (gate)
            {
                LastUse = DateTime.UtcNow;
                var e = Ensure(); if (e != null) return e;
                var now = DateTime.UtcNow; DateTime last;
                if (recent.TryGetValue(line, out last) && (now - last).TotalSeconds < 20) return null;
                try { var b = Encoding.UTF8.GetBytes(line + "\r\n"); stream.Write(b, 0, b.Length); stream.Flush(); }
                catch (Exception ex) { CloseLocked(); return "couldn't send as " + Call + ": " + ex.Message; }
                recent[line] = now; foreach (var k in recent.Where(x => (now - x.Value).TotalMinutes > 5).Select(x => x.Key).ToList()) recent.Remove(k);
            }
            Log.Write("APRS-IS sent as " + Call + " (" + what + "): " + line);
            Events.Publish(new Dictionary<string, object> { { "type", "isTx" }, { "line", line }, { "what", what }, { "ts", Jobs.Now() } });
            return null;
        }
    }

    // Also send as: a club or group callsign (for example KC7Z) set under Internet (APRS-IS), for objects only.
    static class AlsoIs
    {
        static IsLogin club;
        public static string Call { get { return License.Base(Settings.Get("isAlsoCall") ?? ""); } }
        public static string Pass { get { return (Settings.Get("isAlsoPass") ?? "").Trim(); } }
        public static bool Ready { get { return Call.Length > 0 && Pass.Length > 0; } }
        public static bool Matches(string src) { return Call.Length > 0 && License.Base(src) == Call; }
        static IsLogin Login() { var c = club; if (c == null || c.Call != Call) { if (c != null) c.Close(); club = c = new IsLogin(Call, Pass); } else c.SetPass(Pass); return c; }
        public static string Configure(string call, string pass)
        {
            call = License.Base(call); pass = (pass ?? "").Trim();
            if (pass == "__keep") pass = call == Call ? Pass : "";
            if (call.Length > 0 && !License.LooksAmateur(call)) return call + " isn't an amateur callsign";
            if (call.Length > 0 && pass.Length > 0 && pass != AprsIs.Passcode(call).ToString()) return "that passcode isn't the one for " + call;
            Settings.Set("isAlsoCall", call); Settings.Set("isAlsoPass", call.Length > 0 ? pass : "");
            if (club != null) { club.Close(); club = null; }
            if (call.Length > 0 && pass.Length > 0) { var l = Login(); ThreadPool.QueueUserWorkItem(_ => l.Recheck()); }
            return null;
        }
        public static string Send(string src, string info, string what) { if (!Ready) return "APRS-IS needs " + Call + "'s passcode"; return Login().Send(src, info, what); }
        public static Dictionary<string, object> Status()
        {
            var l = Ready ? Login() : null;
            return new Dictionary<string, object> { { "call", Call }, { "hasPass", Pass.Length > 0 }, { "state", Call.Length == 0 ? "off" : Pass.Length == 0 ? "nopass" : l.State }, { "detail", l != null ? l.Detail : "" }, { "lic", l != null ? l.LicenseNote : "" }, { "licBlock", l != null ? l.LicenseBlock : "" } };
        }
        public static Dictionary<string, object> CheckNow() { if (Ready) Login().Recheck(); return Status(); }
    }

    // On the services host: objects from linked stations that can't reach APRS-IS themselves.
    // Under the host's club call when one is set (Also send as), else under the station's own call with its passcode.
    static class IsRelay
    {
        static readonly Dictionary<string, IsLogin> logins = new Dictionary<string, IsLogin>();
        public static string Send(string src, string info, string what, string pass, string fromName)
        {
            src = (src ?? "").Trim().ToUpperInvariant();
            if (AlsoIs.Ready)
            {
                // Sent under the club call: the object keeps its name; only the packet's source changes.
                string club = AlsoIs.Call; string csrc = License.Base(src) == club ? src : club;
                return AlsoIs.Send(csrc, info, what + " for " + fromName);
            }
            string call = License.Base(src);
            if (!License.LooksAmateur(call)) return call + " isn't an amateur callsign";
            if (call == License.Base(Station.Call() ?? "") && AprsIs.TxEnabled && AprsIs.Verified) return AprsIs.Send(src, info, what + " for " + fromName);   // same call as the host's own login
            if (string.IsNullOrEmpty(pass)) return "APRS-IS needs " + call + "'s passcode: enter it under Internet (APRS-IS) at " + fromName;
            IsLogin l;
            lock (logins)
            {
                foreach (var k in logins.Where(x => (DateTime.UtcNow - x.Value.LastUse).TotalHours > 2).Select(x => x.Key).ToList()) { logins[k].Close(); logins.Remove(k); }
                if (!logins.TryGetValue(call, out l)) logins[call] = l = new IsLogin(call, pass); else l.SetPass(pass);
            }
            return l.Send(src, info, what + " for " + fromName);
        }
    }

    static class AprsIs
    {
        static readonly object gate = new object();
        static Thread thread;
        static volatile bool want;
        static int gen;
        static TcpClient client;
        static Stream stream;                       // open connection, for sending
        static readonly object sendGate = new object();
        public static string State = "off", Detail = "";
        public static string Server = "";
        public static bool Verified;                // the server accepted our passcode, so it takes our packets
        public static string LicenseNote = "", LicenseBlock = "";   // the callsign check before logging in to send
        public static bool TxEnabled { get { return Settings.Get("isTx") == "true"; } }
        public static string Pass { get { return (Settings.Get("isPass") ?? "").Trim(); } }
        static readonly Queue<DateTime> sentTimes = new Queue<DateTime>();
        static readonly Dictionary<string, DateTime> recent = new Dictionary<string, DateTime>();
        static string loginCall = "";

        // The APRS-IS passcode: a published hash of the callsign without its SSID.
        public static int Passcode(string call)
        {
            string c = (call ?? "").ToUpperInvariant().Split('-')[0];
            int h = 0x73e2;
            for (int i = 0; i < c.Length; i += 2)
            {
                h ^= c[i] << 8;
                if (i + 1 < c.Length) h ^= c[i + 1];
            }
            return h & 0x7fff;
        }

        // Send one packet we originated. src must be our login callsign (any SSID). Returns an error or null.
        // The services host also takes in APRS messages addressed to the linked stations; the filter follows the mesh.
        static string baseFilter = "", curFilter = "";
        static string LinkPart() { var l = Links.IsGateway ? Links.LinkedCalls() : new List<string>(); return string.Concat(l.Select(c => " g/" + c)); }
        public static void RefreshLinkFilter()
        {
            if (!Verified && State != "connected") return;
            string f = baseFilter + LinkPart(); if (f == curFilter || baseFilter.Length == 0) return;
            try { lock (sendGate) { if (stream == null) return; var b = Encoding.ASCII.GetBytes("#filter " + f + "\r\n"); stream.Write(b, 0, b.Length); } curFilter = f; Log.Write("APRS-IS: filter now " + f); } catch { }
        }
        public static string Send(string src, string info, string what)
        {
            bool isObj = what != null && (what.StartsWith("object ") || what.StartsWith("removed object "));
            string srcBase = License.Base(src), mine = License.Base(string.IsNullOrEmpty(loginCall) ? Station.Call() : loginCall);
            // A linked station that can't reach APRS-IS itself hands its objects to the services host.
            if (isObj && !Links.IsGateway && !(TxEnabled && State == "connected" && Verified && LicenseBlock.Length == 0) && Links.RelayIs(src, info, what) == null) return null;
            if (!TxEnabled) return "sending to APRS-IS is turned off";
            // Objects under a club or group call go through that call's own APRS-IS login (Also send as).
            if (srcBase.Length > 0 && srcBase != mine && isObj)
                return AlsoIs.Matches(src) ? AlsoIs.Send(src, info, what) : "APRS-IS needs " + srcBase + "'s passcode: add it under Internet (APRS-IS), Also send as";
            if (LicenseBlock.Length > 0) return "sending is blocked: " + LicenseBlock;
            if (!Verified) return State == "connected" ? "APRS-IS didn't accept the passcode" : "not connected to APRS-IS";
            src = (src ?? "").Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(info) || info.IndexOfAny(new[] { '\r', '\n' }) >= 0 || info.Length > 256) return "that packet isn't valid";
            string line = src + ">APDW18,TCPIP*:" + info;
            lock (sendGate)
            {
                var now = DateTime.UtcNow;
                DateTime last;
                if (recent.TryGetValue(line, out last) && (now - last).TotalSeconds < 20) return null;   // same packet just went out
                while (sentTimes.Count > 0 && (now - sentTimes.Peek()).TotalSeconds > 60) sentTimes.Dequeue();
                if (sentTimes.Count >= 20) return "held back: more than 20 packets a minute";
                try
                {
                    var b = Encoding.UTF8.GetBytes(line + "\r\n");
                    stream.Write(b, 0, b.Length); stream.Flush();
                }
                catch (Exception ex) { return "couldn't send: " + ex.Message; }
                sentTimes.Enqueue(now); recent[line] = now;
                foreach (var k in recent.Where(x => (now - x.Value).TotalMinutes > 5).Select(x => x.Key).ToList()) recent.Remove(k);
            }
            Log.Write("APRS-IS sent (" + what + "): " + line);
            Events.Publish(new Dictionary<string, object> { { "type", "isTx" }, { "line", line }, { "what", what }, { "ts", Jobs.Now() } });
            return null;
        }

        // Gate a packet heard by radio: sent as heard, with the q construct and our login (the IGate's callsign).
        public static string Gate(string pkt)
        {
            if (LicenseBlock.Length > 0) return "gating is blocked: " + LicenseBlock;
            if (!Verified) return State == "connected" ? "APRS-IS didn't accept the passcode" : "not connected to APRS-IS";
            int cut = pkt.IndexOfAny(new[] { '\r', '\n' }); if (cut >= 0) pkt = pkt.Substring(0, cut);   // APRS-IS lines end at the first CR or LF
            int c = pkt.IndexOf(':'); if (c < 0) return "bad packet";
            string line = pkt.Substring(0, c) + ",qAR," + loginCall + pkt.Substring(c);
            try { var b = Encoding.GetEncoding(28591).GetBytes(line + "\r\n"); lock (sendGate) { stream.Write(b, 0, b.Length); stream.Flush(); } }
            catch (Exception ex) { return "couldn't send: " + ex.Message; }
            return null;
        }
        public static void Configure(bool on, string call, double lat, double lon, int km)
        {
            string filter = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}|{1:0.####}|{2:0.####}|{3}", call, lat, lon, km);
            // Reconnect only when something actually changed; settings pages re-send the same details often.
            if (on && want && filter == Settings.Get("aprsisFilter") && (State == "connected" || State == "connecting") && loginKey == (TxEnabled || Igate.On) + Pass) return;
            if (!on && !want) return;
            if (!on && gwHold) { Settings.Set("aprsis", "false"); return; }   // the mesh's gateway keeps its feed
            Settings.Set("aprsis", on ? "true" : "false");
            if (on) { Settings.Set("aprsisFilter", filter); Restart(); }
            else Stop();
        }

        static string loginKey = "";
        // The receive-only internet connection on the Connections page (before 2.7 the feed ran in the background on its own).
        public static bool RxConn { get { var v = Settings.Get("isRxConn"); return v == null ? Settings.Get("aprsis") == "true" : v == "true"; } }
        // The mesh's APRS-IS gateway needs a feed even when this station's own internet connection is off.
        static volatile bool gwHold;
        public static void HoldForGateway(bool hold, string call, double lat, double lon)
        {
            gwHold = hold;
            if (hold) { if (!want) { if (string.IsNullOrEmpty(Settings.Get("aprsisFilter"))) Settings.Set("aprsisFilter", string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}|{1:0.####}|{2:0.####}|{3}", call, lat, lon, 80)); Restart(); } }
            else if (want && Settings.Get("aprsis") != "true" && !TxEnabled && !Igate.On) Stop();
        }
        // Can this station log in to APRS-IS? Uses the running connection if there is one, else a short test login.
        public static string TestLogin(out string server)
        {
            server = "";
            if (State == "connected" && !string.IsNullOrEmpty(Server)) { server = Server; return null; }
            if (Net.OfflineMode) return "working offline";
            string host = "rotate.aprs2.net"; int port = 14580; var ov = Settings.Get("aprsisServer");
            if (!string.IsNullOrEmpty(ov) && ov.Contains(":")) { host = ov.Substring(0, ov.LastIndexOf(':')); int.TryParse(ov.Substring(ov.LastIndexOf(':') + 1), out port); }
            try
            {
                using (var c = new TcpClient())
                {
                    var ar = c.BeginConnect(host, port, null, null); if (!ar.AsyncWaitHandle.WaitOne(6000) || !c.Connected) return "no APRS-IS server answered";
                    c.EndConnect(ar); c.ReceiveTimeout = 8000; var st = c.GetStream(); var rd = new StreamReader(st, Encoding.ASCII);
                    var login = Encoding.ASCII.GetBytes("user N0CALL-T pass -1 vers CommsUnit-check 1 filter r/0/0/1\r\n"); st.Write(login, 0, login.Length);
                    for (int i = 0; i < 6; i++) { var l = rd.ReadLine(); if (l == null) break; var m = System.Text.RegularExpressions.Regex.Match(l, @"logresp \S+ \S+, server (\S+)"); if (m.Success) { server = m.Groups[1].Value; return null; } }
                    return "the APRS-IS server didn't answer the login";
                }
            }
            catch (Exception ex) { return "APRS-IS: " + ex.Message; }
        }
        public static int FilterKm() { var p = (Settings.Get("aprsisFilter") ?? "").Split('|'); int k; return p.Length >= 4 && int.TryParse(p[3], out k) ? k : 0; }
        public static void Reconnect() { if (want) Restart(); }
        public static void AutoStart() { if (Settings.Get("aprsis") == "true" && !string.IsNullOrEmpty(Settings.Get("aprsisFilter"))) Restart(); }

        static void Stop()
        {
            lock (gate) { want = false; gen++; try { if (client != null) client.Close(); } catch { } }
            SetState("off", "");
        }

        static void Restart()
        {
            int g;
            lock (gate) { want = true; g = ++gen; try { if (client != null) client.Close(); } catch { } }
            thread = new Thread(() => Loop(g)) { IsBackground = true, Name = "aprs-is" };
            thread.Start();
        }

        static void SetState(string st, string detail)
        {
            State = st; Detail = detail ?? "";
            Events.Publish(new Dictionary<string, object> { { "type", "isStatus" }, { "state", st }, { "detail", detail }, { "verified", Verified }, { "tx", TxEnabled }, { "lic", LicenseNote }, { "licBlock", LicenseBlock }, { "ts", Jobs.Now() } }, true);
        }

        static void Loop(int g)
        {
            int wait = 5;
            while (want && g == gen)
            {
                if (Net.OfflineMode || Demo.Playing)
                {
                    SetState("offline", Demo.Playing ? "Paused for presentation mode" : "Paused: you're working offline");
                    while (want && g == gen && (Net.OfflineMode || Demo.Playing)) Thread.Sleep(1000);
                    continue;
                }
                var parts = (Settings.Get("aprsisFilter") ?? "").Split('|');
                if (parts.Length < 4) return;
                string call = parts[0].Trim().ToUpperInvariant(); if (call.Length == 0 || call == "N0CALL") call = "N0CALL-S";
                string filter = "r/" + parts[1] + "/" + parts[2] + "/" + parts[3];
                string pass = (TxEnabled || Igate.On) && Pass.Length > 0 && call != "N0CALL-S" ? Pass : "-1";
                if (pass != "-1")
                {
                    // sending needs an amateur callsign, and a US call needs an active license (checked before connecting)
                    string note; string why = License.Check(call, out note);
                    if (!want || g != gen) return;
                    LicenseNote = note; LicenseBlock = why ?? "";
                    if (why != null) { pass = "-1"; Log.Write("APRS-IS: receiving only, because " + why); }
                }
                else { LicenseNote = ""; LicenseBlock = ""; }
                try
                {
                    SetState("connecting", "rotate.aprs2.net");
                    var c = new TcpClient();
                    lock (gate) { if (g != gen) return; client = c; }
                    string host = "rotate.aprs2.net"; int port = 14580;
                    var ov = Settings.Get("aprsisServer");   // for testing: host:port
                    if (!string.IsNullOrEmpty(ov) && ov.Contains(":")) { host = ov.Substring(0, ov.LastIndexOf(':')); int.TryParse(ov.Substring(ov.LastIndexOf(':') + 1), out port); }
                    var ar = c.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(15000)) throw new Exception("timed out connecting");
                    c.EndConnect(ar);
                    c.ReceiveTimeout = 90000;   // the server sends a comment line every 20 seconds
                    var st = c.GetStream();
                    lock (sendGate) stream = st;
                    var rd = new StreamReader(st, new UTF8Encoding(false));
                    loginCall = call; loginKey = (TxEnabled || Igate.On) + Pass; Verified = false;
                    if (call != "N0CALL-S") filter += " g/" + call.Split('-')[0] + "*";   // messages addressed to you
                    foreach (var gn in Groups.Names()) filter += " g/" + gn;                  // and to the groups you host
                    baseFilter = filter; filter += LinkPart(); curFilter = filter;   // and, as services host, to the linked stations
                    var login = Encoding.ASCII.GetBytes("user " + call + " pass " + pass + " vers CommsUnit " + Assembly.GetExecutingAssembly().GetName().Version.ToString(2) + " filter " + filter + "\r\n");
                    st.Write(login, 0, login.Length);
                    string line;
                    bool loggedIn = false;
                    while (want && g == gen && (line = rd.ReadLine()) != null)
                    {
                        if (line.StartsWith("#"))
                        {
                            var m = System.Text.RegularExpressions.Regex.Match(line, @"logresp \S+ \S+, server (\S+)");
                            if (m.Success)
                            {
                                Server = m.Groups[1].Value; loggedIn = true; wait = 5; Net.Ok("aprsis");
                                Verified = line.Contains(" verified");
                                SetState("connected", Server);
                                Log.Write("APRS-IS: receiving from " + Server + " with filter " + filter + (Verified ? " (verified, can send)" : ""));
                                if (TxEnabled && !Verified) Log.Write("APRS-IS: the server didn't accept the passcode for " + call + ", so nothing can be sent");
                            }
                            continue;
                        }
                        if (!loggedIn) continue;
                        long now = Jobs.Now();
                        IsCache.Add(line, now);
                        Events.Publish(new Dictionary<string, object> { { "type", "is" }, { "line", line }, { "ts", now } }, true);
                        try { Igate.OnIs(line); } catch (Exception ex) { Log.Write("IGate: " + ex.Message); }
                        try { Links.OnIs(line); } catch (Exception ex) { Log.Write("Links: " + ex.Message); }
                        if (line.Contains("::")) MsgHost.OnIs(line);
                    }
                }
                catch (Exception ex)
                {
                    if (want && g == gen) { Log.Write("APRS-IS: " + ex.Message); SetState("error", ex.Message); Net.Fail("aprsis", ex.Message); }
                }
                finally { lock (gate) { try { if (client != null) client.Close(); } catch { } client = null; } lock (sendGate) stream = null; Verified = false; }
                if (!want || g != gen) break;
                for (int i = 0; i < wait * 10 && want && g == gen; i++) Thread.Sleep(100);
                wait = Math.Min(wait * 2, 120);
            }
        }
    }



    // ---------------------------------------------------------------- OpenStreetMap tiles, cached on disk
    // Follows the OSM tile usage policy: only tiles the user is looking at are fetched (no prefetching),
    // each is kept at least 7 days, then revalidated with If-None-Match / If-Modified-Since, and requests
    // carry an app-specific User-Agent. If the internet is down, the saved copy is used however old.
    static class Tiles
    {
        static string Dir { get { return Path.Combine(Program.AppDataDir, "tiles"); } }
        static readonly System.Text.RegularExpressions.Regex Rx = new System.Text.RegularExpressions.Regex(@"^/tile/(\d{1,2})/(\d{1,7})/(\d{1,7})\.png$");
        static readonly TimeSpan MinAge = TimeSpan.FromDays(7);
        static int prunedOnce;
        public static string UserAgent { get { return "CommsUnit/" + Assembly.GetExecutingAssembly().GetName().Version.ToString(2) + " (amateur radio APRS map; Windows app)"; } }

        // A tile's PNG for CommsUnit's own use (the simulation's land and water check): saved, or fetched like the map would.
        public static byte[] Get(int z, long x, long y)
        {
            using (var ms = new MemoryStream())
            {
                Serve("/tile/" + z + "/" + x + "/" + y + ".png", ms);
                var all = ms.ToArray(); if (all.Length < 16 || Encoding.ASCII.GetString(all, 0, 12) != "HTTP/1.1 200") return null;
                for (int i = 0; i + 3 < all.Length; i++) if (all[i] == 13 && all[i + 1] == 10 && all[i + 2] == 13 && all[i + 3] == 10) { var b = new byte[all.Length - i - 4]; Array.Copy(all, i + 4, b, 0, b.Length); return b; }
                return null;
            }
        }
        public static void Serve(string path, Stream s, bool fresh = false)
        {
            var m = Rx.Match(path);
            int z = m.Success ? int.Parse(m.Groups[1].Value) : -1;
            if (!m.Success || z > 19) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no such tile")); return; }
            long x = long.Parse(m.Groups[2].Value), y = long.Parse(m.Groups[3].Value);
            if (x >= (1L << z) || y >= (1L << z)) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no such tile")); return; }
            if (Interlocked.Exchange(ref prunedOnce, 1) == 0) ThreadPool.QueueUserWorkItem(_ => Prune());

            string file = Path.Combine(Dir, z.ToString(), x.ToString(), y + ".png"), meta = file + ".meta";
            byte[] cached = null; string etag = null, lastMod = null; DateTime fetched = DateTime.MinValue; TimeSpan maxAge = TimeSpan.Zero;
            try
            {
                if (File.Exists(file)) cached = File.ReadAllBytes(file);
                if (File.Exists(meta))
                    foreach (var l in File.ReadAllLines(meta))
                    {
                        int i = l.IndexOf('='); if (i < 0) continue;
                        string k = l.Substring(0, i), v = l.Substring(i + 1);
                        if (k == "etag") etag = v; else if (k == "lastmod") lastMod = v;
                        else if (k == "fetched") DateTime.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out fetched);
                        else if (k == "maxage") { long sec; if (long.TryParse(v, out sec)) maxAge = TimeSpan.FromSeconds(sec); }
                    }
            }
            catch { cached = null; }

            TimeSpan keep = maxAge > MinAge ? maxAge : MinAge;
            if (cached != null && DateTime.UtcNow - fetched < keep && !fresh) { HttpServer.Send(s, 200, "image/png", cached); return; }
            if (Net.OfflineMode) { if (cached != null) HttpServer.Send(s, 200, "image/png", cached); else HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("working offline")); return; }
            string osm = (string.IsNullOrEmpty(Settings.Get("tileBase")) ? "https://tile.openstreetmap.org/" : Settings.Get("tileBase")) + z + "/" + x + "/" + y + ".png";
            // No internet here: the services host fetches it (an hour's freshness is enough over the links).
            bool triedHost = false;
            Func<bool> viaHost = () =>
            {
                if (triedHost || !Links.CanRelayNet) return false; triedHost = true;
                try
                {
                    var d = Links.NetGet(osm, "image/png");
                    try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file + ".tmp", d); if (File.Exists(file)) File.Delete(file); File.Move(file + ".tmp", file); WriteMeta(meta, null, null, 3600); } catch { }
                    HttpServer.Send(s, 200, "image/png", d); return true;
                }
                catch { return false; }
            };
            if (!Net.Online && Links.CanRelayNet) { if (cached != null && DateTime.UtcNow - fetched < TimeSpan.FromHours(1)) { HttpServer.Send(s, 200, "image/png", cached); return; } if (viaHost()) return; if (cached != null) { HttpServer.Send(s, 200, "image/png", cached); return; } }

            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                var req = (HttpWebRequest)WebRequest.Create(osm);
                req.UserAgent = UserAgent; req.Timeout = 15000; req.ReadWriteTimeout = 15000;
                if (cached != null && etag != null) req.Headers[HttpRequestHeader.IfNoneMatch] = etag;
                if (cached != null && lastMod != null) req.Headers[HttpRequestHeader.IfModifiedSince] = lastMod;
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException wex) { resp = wex.Response as HttpWebResponse; if (resp == null) throw; }
                using (resp)
                {
                    long ma = 0;
                    var cc = resp.Headers["Cache-Control"] ?? "";
                    var mm = System.Text.RegularExpressions.Regex.Match(cc, @"max-age=(\d+)"); if (mm.Success) long.TryParse(mm.Groups[1].Value, out ma);
                    Net.Ok("tiles");
                    if (resp.StatusCode == HttpStatusCode.NotModified && cached != null)
                    {
                        WriteMeta(meta, etag, lastMod, ma);
                        HttpServer.Send(s, 200, "image/png", cached); return;
                    }
                    if (resp.StatusCode != HttpStatusCode.OK) throw new WebException("HTTP " + (int)resp.StatusCode);
                    byte[] data; using (var ms = new MemoryStream()) { resp.GetResponseStream().CopyTo(ms); data = ms.ToArray(); }
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        File.WriteAllBytes(file + ".tmp", data);
                        if (File.Exists(file)) File.Delete(file);
                        File.Move(file + ".tmp", file);
                        WriteMeta(meta, resp.Headers["ETag"], resp.Headers["Last-Modified"], ma);
                    }
                    catch { }
                    HttpServer.Send(s, 200, "image/png", data);
                }
            }
            catch (Exception ex)
            {
                Net.Fail("tiles", ex.Message);
                if (cached == null && viaHost()) return;
                if (cached != null) { HttpServer.Send(s, 200, "image/png", cached); return; }   // offline: an old copy beats a blank square
                HttpServer.Send(s, 502, "text/plain", Encoding.ASCII.GetBytes("tile unavailable: " + ex.Message));
            }
        }

        static void WriteMeta(string meta, string etag, string lastMod, long maxAge)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("fetched=").Append(DateTime.UtcNow.ToString("o")).Append('\n');
                if (!string.IsNullOrEmpty(etag)) sb.Append("etag=").Append(etag).Append('\n');
                if (!string.IsNullOrEmpty(lastMod)) sb.Append("lastmod=").Append(lastMod).Append('\n');
                if (maxAge > 0) sb.Append("maxage=").Append(maxAge).Append('\n');
                File.WriteAllText(meta, sb.ToString());
            }
            catch { }
        }

        // Tiles nobody has looked at for 90 days are removed.
        static void Prune()
        {
            try
            {
                if (!Directory.Exists(Dir)) return;
                int n = 0;
                foreach (var f in Directory.GetFiles(Dir, "*.png", SearchOption.AllDirectories))
                    if (DateTime.UtcNow - File.GetLastAccessTimeUtc(f) > TimeSpan.FromDays(90) && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromDays(90))
                    { try { File.Delete(f); File.Delete(f + ".meta"); n++; } catch { } }
                if (n > 0) Log.Write("Map cache: removed " + n + " tiles not used in 90 days");
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- Aircraft registry and roles
    // US tail numbers come straight from the ICAO address. Owner and model come from the FAA's public
    // aircraft registry (ReleasableAircraft.zip), downloaded on request and refreshed monthly.
    static class AcRegistry
    {
        // The Check now button: download only if the FAA has published a newer file than the one saved.
        public static void CheckNow()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string src = Settings.Get("faaRegistryUrl"); if (string.IsNullOrEmpty(src)) src = "https://registry.faa.gov/database/ReleasableAircraft.zip";
                string have = Settings.Get("faaRegistryModified"), now = null;
                if (!src.StartsWith("file:"))
                    try
                    {
                        Net.Guard(); ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                        var rq = (HttpWebRequest)WebRequest.Create(src); rq.Method = "HEAD"; rq.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + Tiles.UserAgent; rq.Timeout = 20000;
                        using (var rs = (HttpWebResponse)rq.GetResponse()) now = rs.Headers[HttpResponseHeader.LastModified];
                        Net.Ok("faa");
                    }
                    catch (Exception ex) { Net.Fail("faa", ex.Message); Log.Write("FAA registry check failed: " + ex.Message); return; }
                if (now != null && now == have && File.Exists(FilePath)) { Log.Write("FAA registry: already up to date"); return; }
                Download();
            });
        }
        static readonly object gate = new object();
        static bool NeedsKinds;
        static Dictionary<string, string[]> byHex;           // hex -> [N-number, owner, model, registrant type]
        public static string State = "none";                  // none, loading, ready, downloading, error
        public static string Detail = "";
        public static int Count;
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "faa-registry.tsv"); } }
        public static DateTime FileDate { get { try { return File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue; } catch { return DateTime.MinValue; } } }

        const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ", Digits = "0123456789";
        // ICAO address to US N-number (the US block runs A00001 to ADF7C7).
        public static string NNumber(string hex)
        {
            int v; if (!int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out v)) return null;
            int i = v - 0xA00001; if (i < 0 || v > 0xADF7C7) return null;
            int suffix = 1 + Letters.Length * (1 + Letters.Length);   // 601
            int b4 = 1 + Letters.Length + Digits.Length;             // 35
            int b3 = Digits.Length * b4 + suffix;                    // 951
            int b2 = Digits.Length * b3 + suffix;                    // 10111
            int b1 = Digits.Length * b2 + suffix;                    // 101711
            var sb = new StringBuilder("N");
            sb.Append(i / b1 + 1); int rem = i % b1;
            if (rem < suffix) return sb + Suffix(rem);
            rem -= suffix; sb.Append(rem / b2); rem %= b2;
            if (rem < suffix) return sb + Suffix(rem);
            rem -= suffix; sb.Append(rem / b3); rem %= b3;
            if (rem < suffix) return sb + Suffix(rem);
            rem -= suffix; sb.Append(rem / b4); rem %= b4;
            if (rem == 0) return sb.ToString();
            return sb.ToString() + (Letters + Digits)[rem - 1];
        }
        static string Suffix(int off)
        {
            if (off == 0) return "";
            char c0 = Letters[(off - 1) / (Letters.Length + 1)];
            int r = (off - 1) % (Letters.Length + 1);
            return r == 0 ? c0.ToString() : c0.ToString() + Letters[r - 1];
        }

        public static string[] Find(string hex)
        {
            lock (gate)
            {
                if (byHex == null && State == "none" && File.Exists(FilePath)) { State = "loading"; ThreadPool.QueueUserWorkItem(_ => Load()); }
                string[] r; return byHex != null && byHex.TryGetValue(hex, out r) ? r : null;
            }
        }

        public static void Init()
        {
            if (File.Exists(FilePath)) { lock (gate) State = "loading"; ThreadPool.QueueUserWorkItem(_ => { Load(); if ((DateTime.UtcNow - FileDate).TotalDays > 31 || NeedsKinds) Download(); }); }
        }

        public static void Reload() { lock (gate) { byHex = null; State = "none"; Count = 0; } ThreadPool.QueueUserWorkItem(_ => { lock (gate) State = "loading"; Load(); }); }
        static void Load()
        {
            try
            {
                var d = new Dictionary<string, string[]>(400000); bool oldFormat = false;
                foreach (var l in File.ReadLines(FilePath))
                {
                    var f = l.Split(new[] { '\t' });
                    if (f.Length >= 5) d[f[0]] = new[] { f[1], f[2], f[3], f[4], f.Length >= 6 ? f[5] : "" };
                    else continue;
                    if (f.Length < 6) oldFormat = true;
                }
                lock (gate) { byHex = d; Count = d.Count; State = "ready"; Detail = ""; }
                NeedsKinds = oldFormat;   // saved before 1.29: download again once to learn which aircraft are helicopters, gliders and balloons
                Log.Write("FAA registry loaded: " + d.Count + " aircraft");
            }
            catch (Exception ex) { lock (gate) { State = "error"; Detail = ex.Message; } }
        }

        public static void Download()
        {
            lock (gate) { if (State == "downloading") return; State = "downloading"; Detail = "starting"; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string zip = Path.Combine(Program.AppDataDir, "faa-registry.zip");
                try
                {
                    string src = Settings.Get("faaRegistryUrl");
                    if (string.IsNullOrEmpty(src)) src = "https://registry.faa.gov/database/ReleasableAircraft.zip";
                    if (src.StartsWith("file:")) File.Copy(src.Substring(5), zip, true);     // for testing
                    else
                    {
                        Net.Guard();
                        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                        var req = (HttpWebRequest)WebRequest.Create(src);
                        req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + Tiles.UserAgent;
                        req.Timeout = 30000; req.ReadWriteTimeout = 60000;
                        using (var resp = (HttpWebResponse)req.GetResponse())
                        using (var rs = resp.GetResponseStream())
                        using (var fs = File.Create(zip))
                        {
                            try { var lm = resp.Headers[HttpResponseHeader.LastModified]; if (!string.IsNullOrEmpty(lm)) Settings.Set("faaRegistryModified", lm); } catch { }
                            var buf = new byte[65536]; long total = 0, len = resp.ContentLength; int n; DateTime last = DateTime.MinValue;
                            while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                            {
                                fs.Write(buf, 0, n); total += n;
                                if ((DateTime.UtcNow - last).TotalMilliseconds > 500) { last = DateTime.UtcNow; lock (gate) Detail = (total / 1048576) + (len > 0 ? " of " + (len / 1048576) : "") + " MB"; }
                            }
                        }
                    }
                    lock (gate) Detail = "reading";
                    Net.Ok("faa");
                    BuildTsv(zip);
                    try { File.Delete(zip); } catch { }
                    Load();
                }
                catch (Exception ex)
                {
                    lock (gate) { State = byHex != null ? "ready" : "error"; Detail = "Download failed: " + ex.Message; }
                    Log.Write("FAA registry download failed: " + ex.Message); Net.Fail("faa", ex.Message);
                }
            });
        }

        static List<string> Csv(string line)
        {
            var r = new List<string>(); var sb = new StringBuilder(); bool q = false;
            foreach (char c in line)
            {
                if (c == '"') q = !q;
                else if (c == ',' && !q) { r.Add(sb.ToString().Trim()); sb.Length = 0; }
                else sb.Append(c);
            }
            r.Add(sb.ToString().Trim());
            return r;
        }

        // FAA aircraft type (1 glider, 2 balloon, 3 blimp, 4/5 fixed wing, 6 rotorcraft, 7 weight-shift, 8 powered parachute, 9 gyroplane)
        // and weight class (CLASS 1 up to 12,499 lb).
        static string KindFromFaa(string type, string weight)
        {
            type = (type ?? "").Trim().ToUpperInvariant(); weight = (weight ?? "").Trim().ToUpperInvariant();
            if (type == "6" || type == "9") return "heli";
            if (type == "1") return "glider";
            if (type == "2" || type == "3") return "balloon";
            if (type == "7" || type == "8") return "small";
            if (type == "4" || type == "5" || type == "H") return weight.EndsWith("1") || weight.EndsWith("4") ? "small" : weight.Length > 0 ? "large" : "";
            return "";
        }
        static void BuildTsv(string zipPath)
        {
            var models = new Dictionary<string, string>(); var kinds = new Dictionary<string, string>();
            using (var z = System.IO.Compression.ZipFile.OpenRead(zipPath))
            {
                var acft = z.Entries.FirstOrDefault(e => e.Name.Equals("ACFTREF.txt", StringComparison.OrdinalIgnoreCase));
                if (acft != null)
                    using (var rd = new StreamReader(acft.Open(), Encoding.UTF8))
                    {
                        var head = Csv(rd.ReadLine().TrimStart('﻿'));
                        int iCode = head.IndexOf("CODE"), iMfr = head.IndexOf("MFR"), iModel = head.IndexOf("MODEL"), iTyp = head.IndexOf("TYPE-ACFT"), iWt = head.IndexOf("AC-WEIGHT");
                        string l;
                        while ((l = rd.ReadLine()) != null)
                        {
                            var f = Csv(l); if (f.Count <= Math.Max(iCode, Math.Max(iMfr, iModel)) || iCode < 0) continue;
                            models[f[iCode]] = (f[iMfr] + " " + f[iModel]).Trim();
                            kinds[f[iCode]] = KindFromFaa(iTyp >= 0 && iTyp < f.Count ? f[iTyp] : "", iWt >= 0 && iWt < f.Count ? f[iWt] : "");
                        }
                    }
                var master = z.Entries.FirstOrDefault(e => e.Name.Equals("MASTER.txt", StringComparison.OrdinalIgnoreCase));
                if (master == null) throw new Exception("MASTER.txt isn't in the download");
                string tmp = FilePath + ".tmp"; int count = 0;
                using (var rd = new StreamReader(master.Open(), Encoding.UTF8))
                using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                {
                    var head = Csv(rd.ReadLine().TrimStart('﻿'));
                    int iN = head.IndexOf("N-NUMBER"), iName = head.IndexOf("NAME"), iMdl = head.IndexOf("MFR MDL CODE"), iHex = head.IndexOf("MODE S CODE HEX"), iType = head.IndexOf("TYPE REGISTRANT"), iAcft = head.IndexOf("TYPE AIRCRAFT");
                    if (iN < 0 || iName < 0 || iHex < 0) throw new Exception("MASTER.txt has unexpected columns");
                    string l;
                    while ((l = rd.ReadLine()) != null)
                    {
                        var f = Csv(l); if (f.Count <= iHex) continue;
                        string hex = f[iHex].ToUpperInvariant(); if (hex.Length != 6) continue;
                        string mdl; models.TryGetValue(iMdl >= 0 ? f[iMdl] : "", out mdl);
                        w.Write(hex); w.Write('\t'); w.Write("N" + f[iN]); w.Write('\t'); w.Write(f[iName].Replace('\t', ' ')); w.Write('\t');
                        string kind; if (!kinds.TryGetValue(iMdl >= 0 ? f[iMdl] : "", out kind) || kind == "") kind = KindFromFaa(iAcft >= 0 && iAcft < f.Count ? f[iAcft] : "", "");
                        w.Write((mdl ?? "").Replace('\t', ' ')); w.Write('\t'); w.Write(iType >= 0 ? f[iType] : ""); w.Write('\t'); w.Write(kind ?? ""); w.Write('\n');
                        count++;
                    }
                }
                if (count < 1000 && !Settings.Get("faaRegistryUrl").StartsWith("file:")) throw new Exception("only " + count + " aircraft in the download");
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
        }

        // law, fire, med, mil, or "" from overrides, owner and callsign.
        static readonly System.Text.RegularExpressions.Regex Law = new System.Text.RegularExpressions.Regex(@"\b(SHERIFF|POLICE|STATE PATROL|HIGHWAY PATROL|CUSTOMS|BORDER PROTECTION|PUBLIC SAFETY|LAW ENFORCEMENT|MARSHALS?|FEDERAL BUREAU OF INVESTIGATION|DRUG ENFORCEMENT|CONSTABLE|STATE TROOPERS?)\b");
        static readonly System.Text.RegularExpressions.Regex Fire = new System.Text.RegularExpressions.Regex(@"\b(FIRE|FIREFIGHTING|FORESTRY|FOREST SERVICE|NATURAL RESOURCES|CAL FIRE|AIR TANKER|TANKER|FIRE PROTECTION|SMOKEJUMPERS?|AERIAL FIRE)\b");
        static readonly System.Text.RegularExpressions.Regex Med = new System.Text.RegularExpressions.Regex(@"\b(AIRLIFT NORTHWEST|LIFE ?FLIGHT|AIR METHODS|AMBULANCE|MEDEVAC|MED ?FLIGHT|MEDICAL|AIR EVAC|CARE ?FLIGHT|MERCY|PHI HEALTH|HEALTH|HOSPITAL|LIFE ?LINE|LIFESTAR|LIFE ?NET|REACH AIR)\b");
        static readonly string[] MilCalls = { "RCH", "REACH", "CNV", "NAVY", "PAT", "EVAC", "SPAR", "SAM", "VV", "BOXER", "KNIFE", "TOPCAT", "RRR", "CFC", "ASCOT", "HKY", "IAM", "GAF", "ROF", "CGX" };

        public static string Role(string hex, string n, string owner, string call, string regType)
        {
            string ov = Override(n, hex); if (ov != null) return ov;
            string c = (call ?? "").ToUpperInvariant(), o = (owner ?? "").ToUpperInvariant();
            // US Coast Guard: flight ID "C" + 4-digit side number (C6051, C2004), or CG / COASTGUARD prefixes.
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^(C\d{4}|CG\d{3,4}|COASTGUARD\d*|COAST GUARD.*)$") || o.Contains("COAST GUARD")) return "cg";
            if (o.Length > 0 && Law.IsMatch(o)) return "law";
            if (o.Length > 0 && Med.IsMatch(o)) return "med";
            if (o.Length > 0 && Fire.IsMatch(o) && !o.Contains("FIRESTONE")) return "fire";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^(TNKR|TANKER|TKR|AIRATTACK|ATTACK|CALFIRE|CDF)\d*")) return "fire";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^(LIFEGUARD|LIFE|MEDEVAC|LN\d)")) return "med";
            int v; int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out v);
            if (v >= 0xADF7C8 && v <= 0xAFFFFF) return "mil";
            foreach (var p in MilCalls) if (c.StartsWith(p) && c.Length > p.Length && char.IsDigit(c[p.Length])) return "mil";
            return "";
        }

        static string Override(string n, string hex)
        {
            var mine = OwnOverride(n, hex); if (mine != null) return mine;
            // a tag shared by a linked CommsUnit, when this station has none of its own
            string sv = Links.SharedTag("ac", hex) ?? (n != null ? Links.SharedTag("ac", n) ?? (n.StartsWith("N") ? Links.SharedTag("ac", n.Substring(1)) : null) : null);
            if (sv == null) return null; sv = sv.ToLowerInvariant();
            return sv == "law" || sv == "fire" || sv == "med" || sv == "mil" || sv == "cg" || sv == "hl" ? sv : null;
        }
        static string OwnOverride(string n, string hex)
        {
            string text = Settings.Get("acRoles"); if (string.IsNullOrEmpty(text)) return null;
            foreach (var raw in text.Split(new[] { '\n' }))
            {
                var parts = raw.Trim().Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                string key = parts[0].ToUpperInvariant(), role = parts[1].ToLowerInvariant();
                if (role == "medical") role = "med"; if (role == "military") role = "mil"; if (role == "police") role = "law";
                if (role == "coastguard" || role == "uscg" || role == "coast") role = "cg"; if (role == "highlight" || role == "hi") role = "hl";
                if ((n != null && key == n.ToUpperInvariant()) || key == hex.ToUpperInvariant() || (n != null && "N" + key == n.ToUpperInvariant()))
                    return role == "law" || role == "fire" || role == "med" || role == "mil" || role == "cg" || role == "hl" ? role : "";
            }
            return null;
        }
    }

    // ---------------------------------------------------------------- Ships (AIS)
    // From an existing AIS receiver (NMEA !AIVDM lines over TCP, or UDP sent to us), or from AIS-catcher
    // running on an SDR here (which serves NMEA on TCP port 10110).
    class Ship
    {
        public string Mmsi, Name = "", Call = "", Dest = "";
        public int Type = -1, Status = -1, Heading = -1, Length = 0;
        public double Lat = double.NaN, Lon = double.NaN, Sog = -1, Cog = -1;
        public DateTime Seen; public bool Dirty;
        public Dictionary<string, object> Ev;   // what the page was last sent about it (the shared map draws from the same)
    }

    static class Ais
    {
        public static List<Ship> Snapshot() { lock (gate) return ships.Values.ToList(); }

        static readonly object gate = new object();
        static readonly Dictionary<string, Ship> ships = new Dictionary<string, Ship>();
        // Aids to navigation (AIS message 21): buoys, beacons, lights; virtual ones exist only in AIS.
        class Aton { public string Mmsi, Name = ""; public int Type; public double Lat = double.NaN, Lon = double.NaN; public bool Virt, Off, Dirty; public DateTime Seen; public Dictionary<string, object> Ll; public bool LlTried; public Dictionary<string, object> Ev; }
        // Aids to navigation for the shared map: as the page gets them.
        public static List<Dictionary<string, object>> AtonEvs() { lock (gate) return atons.Values.Where(a => a.Ev != null && !double.IsNaN(a.Lat)).Select(a => a.Ev).ToList(); }
        static readonly Dictionary<string, Aton> atons = new Dictionary<string, Aton>();
        static readonly Dictionary<string, string[]> parts = new Dictionary<string, string[]>();
        static volatile bool want; static int gen; static IDisposable sock; static Timer pub;
        public static string State = "off", Detail = "";
        public static long Messages;

        public static string Source { get { var v = Settings.Get("aisSource"); return v == "remote" || v == "sdr" ? v : "off"; } }
        public static string Host { get { return Settings.Get("aisHost") ?? "127.0.0.1"; } }
        public static int Port { get { int p; return int.TryParse(Settings.Get("aisPort"), out p) && p > 0 ? p : 10110; } }
        public static string Proto { get { return Settings.Get("aisProto") == "udp" ? "udp" : "tcp"; } }
        public static bool Show { get { return Settings.Get("aisShow") != "false"; } }

        public static void AutoStart() { if (pub == null) pub = new Timer(_ => Publish(), null, 3000, 3000); Apply(); }

        // Start or stop the connection to match the settings. For the SDR source the decoder serves TCP 10110 here.
        public static void Apply()
        {
            lock (gate) { want = false; gen++; try { if (sock != null) sock.Dispose(); } catch { } sock = null; }
            if (Source == "off" || !Show) { SetState("off", ""); return; }
            int g; lock (gate) { want = true; g = gen; }
            string host = Source == "sdr" ? "127.0.0.1" : Host; int port = Source == "sdr" ? 10110 : Port; string proto = Source == "sdr" ? "tcp" : Proto;
            new Thread(() => Loop(g, host, port, proto)) { IsBackground = true, Name = "ais" }.Start();
            new Thread(() => WebLoop(g)) { IsBackground = true, Name = "ais-web" }.Start();
        }

        // ---- Ship names from AIS-catcher's web view. Ships send their name only about every 6 minutes, so a ship
        // never seen before shows its MMSI until then. AIS-catcher's web view lists every ship it already knows,
        // so CommsUnit reads that list when it connects and every 3 minutes, and new ships are named right away.
        public const int SdrWebPort = 8110;
        public static bool WebOn { get { return Settings.Get("aisWebOn") != "false"; } }
        public static string WebDefault { get { return Source == "sdr" ? "http://127.0.0.1:" + SdrWebPort : "http://" + Host + ":8100"; } }
        public static string WebUrl { get { var v = (Settings.Get("aisWeb") ?? "").Trim(); return v.Length > 0 ? v.TrimEnd('/') : WebDefault; } }
        public static string WebState = "", WebDetail = "";
        static void WebSet(string st, string d) { WebState = st; WebDetail = d; Events.Publish(new Dictionary<string, object> { { "type", "aisWeb" }, { "state", st }, { "detail", d } }); }
        static void WebLoop(int g)
        {
            Thread.Sleep(Source == "sdr" ? 8000 : 1500);   // give a just-started AIS-catcher a moment
            while (want && g == gen)
            {
                if (!WebOn) WebSet("off", "");
                else
                {
                    string url = WebUrl;
                    try { int n = WebNames(url); WebSet("ok", n + " ship" + (n == 1 ? "" : "s") + " from " + url); }
                    catch (Exception ex) { WebSet("error", url + ": " + ex.Message); }
                }
                for (int i = 0; i < 180 && want && g == gen; i++) Thread.Sleep(1000);
            }
        }
        static string WebGet(string url)
        {
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.Timeout = 8000; q.ReadWriteTimeout = 15000; q.Proxy = null; q.UserAgent = "CommsUnit"; q.Accept = "application/json";
            using (var r = (HttpWebResponse)q.GetResponse()) using (var rd = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) return rd.ReadToEnd();
        }
        // Newer AIS-catcher: /api/v1/vessels (name, callsign, ship_type, length_m). Older: /api/ships.json
        // (shipname, callsign, shiptype, to_bow and to_stern). Either way, find the rows that carry an MMSI.
        static int WebNames(string url)
        {
            object doc = null; Exception last = null;
            foreach (var path in new[] { "/api/v1/vessels?view=brief", "/api/ships.json", "/ships.json" })
            {
                try { var t = WebGet(url + path).TrimStart(); if (t.StartsWith("{") || t.StartsWith("[")) { doc = Program.Json.DeserializeObject(t); if (Rows(doc).Any()) break; } }
                catch (Exception ex) { last = ex; }
            }
            if (doc == null) throw new Exception(last is WebException ? "can't reach AIS-catcher's web view (" + last.Message + ")" : "no ship list there");
            int n = 0;
            foreach (var row in Rows(doc))
            {
                Func<string[], string> str = ks => { foreach (var k in ks) { object v; if (row.TryGetValue(k, out v) && v != null) { var x = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).Trim(); if (x.Length > 0) return x; } } return ""; };
                Func<string[], double> num = ks => { double d; var x = str(ks); return double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : -1; };
                string mmsi = str(new[] { "mmsi", "MMSI" }); if (!System.Text.RegularExpressions.Regex.IsMatch(mmsi, @"^\d{9}$")) continue;
                string name = str(new[] { "name", "shipname" }).Trim('@', ' '), call = str(new[] { "callsign" }).Trim('@', ' ');
                if (name.Length == 0) continue;
                int type = (int)num(new[] { "ship_type", "shiptype" });
                double len = num(new[] { "length_m" }); if (len <= 0) { double b = num(new[] { "to_bow_m", "to_bow" }), st = num(new[] { "to_stern_m", "to_stern" }); if (b > 0 && st > 0) len = b + st; }
                Learn(mmsi, name, call, type, len > 0 ? (int)Math.Round(len) : 0); n++;
            }
            return n;
        }
        static IEnumerable<Dictionary<string, object>> Rows(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d != null)
            {
                if (d.ContainsKey("mmsi") || d.ContainsKey("MMSI")) { yield return d; yield break; }
                foreach (var v in d.Values) if (v is System.Collections.IEnumerable && !(v is string)) foreach (var r in Rows(v)) yield return r;
                yield break;
            }
            var a = o as System.Collections.IEnumerable;
            if (a != null && !(o is string)) foreach (var x in a) foreach (var r in Rows(x)) yield return r;
        }
        // A name from the list fills a ship that has none yet, and goes into the name memory; a name heard over
        // the air is never replaced.
        static void Learn(string mmsi, string name, string call, int type, int len)
        {
            lock (gate)
            {
                Ship s;
                if (ships.TryGetValue(mmsi, out s))
                {
                    bool ch = false;
                    if (s.Name.Length == 0) { s.Name = name; ch = true; }
                    if (s.Call.Length == 0 && call.Length > 0) { s.Call = call; ch = true; }
                    if (s.Type < 0 && type > 0) { s.Type = type; ch = true; }
                    if (s.Length <= 0 && len > 0) { s.Length = len; ch = true; }
                    if (ch) { Remember(s); s.Dirty = true; }
                }
                else
                {
                    var k = Known(); string[] old;
                    if (!k.TryGetValue(mmsi, out old) || old[0].Length == 0)
                    { k[mmsi] = new[] { name.Replace("\t", " "), call.Replace("\t", " "), type.ToString(), len.ToString(), DateTime.UtcNow.ToString("yyyy-MM-dd") }; knownDirty = true; }
                }
                SaveKnown();
            }
        }

        static void SetState(string st, string d) { State = st; Detail = d; Events.Publish(new Dictionary<string, object> { { "type", "aisStatus" }, { "state", st }, { "detail", d }, { "ts", Jobs.Now() } }, true); }

        static void Loop(int g, string host, int port, string proto)
        {
            int wait = 3;
            while (want && g == gen)
            {
                try
                {
                    if (proto == "udp")
                    {
                        var u = new UdpClient(new IPEndPoint(IPAddress.Any, port));
                        lock (gate) { if (g != gen) { u.Close(); return; } sock = u; }
                        SetState("connected", "listening for UDP on port " + port);
                        var ep = new IPEndPoint(IPAddress.Any, 0);
                        while (want && g == gen)
                        {
                            var data = u.Receive(ref ep);
                            foreach (var l in Encoding.ASCII.GetString(data).Split(new[] { '\n' })) Line(l);
                        }
                    }
                    else
                    {
                        SetState("connecting", host + ":" + port);
                        var c = new TcpClient();
                        lock (gate) { if (g != gen) return; sock = c; }
                        var ar = c.BeginConnect(host, port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new Exception("no answer from " + host + ":" + port);
                        c.EndConnect(ar); Net.KeepAlive(c); c.ReceiveTimeout = 600000;   // and, as a backup, reconnect after 10 quiet minutes
                        SetState("connected", host + ":" + port);
                        Log.Write("Ships: connected to " + host + ":" + port);
                        wait = 3;
                        var rd = new StreamReader(c.GetStream(), Encoding.ASCII);
                        string l;
                        while (want && g == gen && (l = rd.ReadLine()) != null) Line(l);
                        if (want && g == gen) throw new Exception("the receiver closed the connection");
                    }
                }
                catch (Exception ex)
                {
                    if (want && g == gen)
                    {
                        string msg = ex is SocketException && proto == "tcp" ? "nothing is listening on " + host + ":" + port : ex.Message;
                        if (Source == "sdr" && !Sdr.Running("ais")) msg = "the AIS decoder isn't running";
                        SetState("error", msg);
                    }
                }
                finally { lock (gate) { try { if (sock != null) sock.Dispose(); } catch { } sock = null; } }
                if (!want || g != gen) break;
                for (int i = 0; i < wait * 10 && want && g == gen; i++) Thread.Sleep(100);
                wait = Math.Min(wait * 2, 30);
            }
        }

        // One NMEA line: !AIVDM,count,num,seq,channel,payload,fill*CS (an optional \tag block\ in front is skipped).
        public static DateTime LastData = DateTime.MinValue;
        public static void Line(string line)
        {
            LastData = DateTime.UtcNow;
            string t = line.Trim();
            if (t.StartsWith("\\")) { int e = t.IndexOf('\\', 1); if (e < 0) return; t = t.Substring(e + 1); }
            if (t.Length < 15 || t[0] != '!' || !(t.Substring(3, 3) == "VDM" || t.Substring(3, 3) == "VDO")) return;
            Links.OnAis(line);
            int star = t.IndexOf('*'); if (star > 0) t = t.Substring(0, star);
            var f = t.Split(new[] { ',' });
            if (f.Length < 7) return;
            int count, num, fill; if (!int.TryParse(f[1], out count) || !int.TryParse(f[2], out num)) return;
            int.TryParse(f[6], out fill);
            Messages++;
            if (count == 1) { Decode(f[5], fill); return; }
            string key = f[3] + "/" + f[4];
            string[] buf;
            lock (gate)
            {
                if (num == 1 || !parts.TryGetValue(key, out buf) || buf.Length != count) parts[key] = buf = new string[count];
                if (num < 1 || num > count) return;
                buf[num - 1] = f[5];
                if (buf.Any(x => x == null)) return;
                parts.Remove(key);
            }
            Decode(string.Concat(buf), fill);
        }

        sealed class Bits
        {
            readonly byte[] b; public readonly int Len;
            public Bits(string payload, int fill)
            {
                b = new byte[payload.Length];
                for (int i = 0; i < payload.Length; i++) { int v = payload[i] - 48; if (v > 40) v -= 8; b[i] = (byte)(v & 63); }
                Len = payload.Length * 6 - fill;
            }
            public long U(int start, int len)
            {
                long v = 0;
                for (int i = start; i < start + len; i++) { int bit = i < Len ? (b[i / 6] >> (5 - i % 6)) & 1 : 0; v = (v << 1) | (long)bit; }
                return v;
            }
            public long S(int start, int len) { long v = U(start, len); if ((v & (1L << (len - 1))) != 0) v -= 1L << len; return v; }
            public string T(int start, int chars)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < chars && start + i * 6 + 6 <= Len; i++) { int v = (int)U(start + i * 6, 6); sb.Append((char)(v < 32 ? v + 64 : v)); }
                return sb.ToString().Replace("@", "").Trim();
            }
        }

        static Ship Get(string mmsi)
        {
            Ship s;
            if (!ships.TryGetValue(mmsi, out s))
            {
                ships[mmsi] = s = new Ship { Mmsi = mmsi };
                string[] k; if (Known().TryGetValue(mmsi, out k)) { s.Name = k[0]; s.Call = k[1]; int t; if (int.TryParse(k[2], out t)) s.Type = t; int l; if (int.TryParse(k[3], out l)) s.Length = l; }
            }
            s.Seen = DateTime.UtcNow; return s;
        }

        // Your own ship names (Configuration, or the Name this ship button): "MMSI name" per line. Used until the
        // ship sends its own name over AIS, and never expire.
        static Dictionary<string, string> userNames; static string userNamesText;
        public static string UserName(string mmsi)
        {
            string text = Settings.Get("shNames") ?? "";
            if (userNames == null || text != userNamesText)
            {
                var d = new Dictionary<string, string>();
                foreach (var raw in text.Split('\n'))
                {
                    var l = raw.Trim(); var m = System.Text.RegularExpressions.Regex.Match(l, @"^(\d{9})[\s,;:=-]+(.+)$");
                    if (m.Success) d[m.Groups[1].Value] = m.Groups[2].Value.Trim().ToUpperInvariant();
                }
                userNames = d; userNamesText = text;
            }
            string n; return userNames.TryGetValue(mmsi ?? "", out n) ? n : "";
        }
        static string NameOf(Ship s) { return s.Name.Length > 0 ? s.Name : UserName(s.Mmsi); }
        public static void SetUserName(string mmsi, string name)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(mmsi ?? "", @"^\d{9}$")) return;
            name = (name ?? "").Replace("\t", " ").Replace("\n", " ").Trim().ToUpperInvariant();
            var lines = (Settings.Get("shNames") ?? "").Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Trim().Length > 0 && !x.Trim().StartsWith(mmsi)).ToList();
            if (name.Length > 0) lines.Add(mmsi + " " + name);
            Settings.Set("shNames", string.Join("\n", lines)); Renamed();
        }
        public static void Renamed() { lock (gate) foreach (var x in ships.Values) x.Dirty = true; }
        // Ship name memory: name, call sign, type and length by MMSI, so ships heard before are named right away.
        // Kept in ships-known.tsv; ships not heard for 90 days are dropped.
        static Dictionary<string, string[]> known; static bool knownDirty; static DateTime knownSaved;
        static string KnownPath { get { return Path.Combine(Program.AppDataDir, "ships-known.tsv"); } }
        static Dictionary<string, string[]> Known()
        {
            if (known != null) return known;
            known = new Dictionary<string, string[]>();
            try
            {
                if (File.Exists(KnownPath))
                    foreach (var l in File.ReadAllLines(KnownPath))
                    {
                        var f = l.Split('\t'); if (f.Length < 5) continue;
                        DateTime seen; if (!DateTime.TryParse(f[5 < f.Length ? 5 : 4], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out seen) || (DateTime.UtcNow - seen).TotalDays > 90) { knownDirty = true; continue; }
                        known[f[0]] = new[] { f[1], f[2], f[3], f[4], f.Length > 5 ? f[5] : DateTime.UtcNow.ToString("o") };
                    }
            }
            catch (Exception ex) { Log.Write("Ship name memory: " + ex.Message); }
            return known;
        }
        static void Remember(Ship s)
        {
            if (s.Name.Length == 0) return;
            var k = Known(); string[] old; k.TryGetValue(s.Mmsi, out old);
            var rec = new[] { s.Name.Replace("\t", " "), s.Call.Replace("\t", " "), s.Type.ToString(), s.Length.ToString(), DateTime.UtcNow.ToString("yyyy-MM-dd") };
            if (old == null || old[0] != rec[0] || old[1] != rec[1] || old[2] != rec[2] || old[3] != rec[3] || old[4] != rec[4]) { k[s.Mmsi] = rec; knownDirty = true; }
        }
        static void SaveKnown()
        {
            if (!knownDirty || (DateTime.UtcNow - knownSaved).TotalSeconds < 60) return;
            knownSaved = DateTime.UtcNow; knownDirty = false;
            try { var lines = Known().Select(x => x.Key + "\t" + string.Join("\t", x.Value)).ToArray(); File.WriteAllLines(KnownPath + ".tmp", lines); if (File.Exists(KnownPath)) File.Delete(KnownPath); File.Move(KnownPath + ".tmp", KnownPath); }
            catch (Exception ex) { Log.Write("Ship name memory: " + ex.Message); }
        }
        public static int KnownCount { get { lock (gate) return Known().Count; } }
        public static List<Adsb.Snap> Snaps()
        {
            var r = new List<Adsb.Snap>();
            lock (gate)
                foreach (var s in ships.Values)
                {
                    if (double.IsNaN(s.Lat)) continue;
                    string n = NameOf(s).ToUpperInvariant().Trim(), role = ShipTag(s.Mmsi, n) ??
                        (System.Text.RegularExpressions.Regex.IsMatch(n, @"^USCG|COAST ?GUARD|^CG ?\d{3,}") ? "cg" : s.Type == 55 ? "law" : s.Type == 51 ? "sar" : WsfMmsi.Contains(s.Mmsi) || IsWsf(n, s.Type) ? "wsf" : "");
                    r.Add(new Adsb.Snap { Hex = "S:" + s.Mmsi, Call = NameOf(s), N = s.Mmsi, Role = role, Lat = s.Lat, Lon = s.Lon, Age = (DateTime.UtcNow - s.Seen).TotalSeconds,
                        Alt = int.MinValue, Spd = s.Sog < 0 ? -1 : (int)Math.Round(s.Sog), Trk = s.Cog < 0 ? -1 : (int)Math.Round(s.Cog), Ship = true, Sail = s.Type == 36 || s.Status == 8 });
                }
            return r;
        }
        // Your own ship tags (Configuration, or the Highlight button): "MMSI-or-name role" per line.
        // Roles: hl (highlight), cg, law, sar, wsf. Returns null when the ship isn't tagged.
        public static string ShipTag(string mmsi, string name)
        {
            var mine = OwnShipTag(mmsi, name); if (mine != null) return mine;
            name = (name ?? "").ToUpperInvariant().Trim();
            var sv = Links.SharedTag("sh", mmsi) ?? (name.Length > 0 ? Links.SharedTag("sh", name) : null);
            return sv == null ? null : NormRole(sv);
        }
        static string OwnShipTag(string mmsi, string name)
        {
            string text = Settings.Get("shRoles"); if (string.IsNullOrEmpty(text)) return null;
            name = (name ?? "").ToUpperInvariant().Trim();
            foreach (var raw in text.Split('\n'))
            {
                bool pv; var l = Links.StripPrivate(raw.Trim(), out pv).Trim(); if (l.Length == 0 || l.StartsWith("#")) continue;
                int sp = l.LastIndexOfAny(new[] { ' ', '\t', ',' }); if (sp < 1) continue;
                string key = l.Substring(0, sp).Trim().TrimEnd(',').ToUpperInvariant(), role = NormRole(l.Substring(sp + 1));
                if (role == null) continue;
                if (key == mmsi || (name.Length > 0 && key == name)) return role;
            }
            return null;
        }
        public static string NormRole(string r)
        {
            r = (r ?? "").Trim().ToLowerInvariant();
            if (r == "highlight" || r == "hi" || r == "hl") return "hl"; if (r == "coastguard" || r == "uscg" || r == "coast" || r == "cg") return "cg";
            if (r == "police" || r == "law") return "law"; if (r == "sar" || r == "rescue") return "sar"; if (r == "ferry" || r == "wsf") return "wsf";
            return null;
        }
        // The Highlight button: add or remove one ship's line.
        public static void SetShipTag(string mmsi, string role)
        {
            var lines = (Settings.Get("shRoles") ?? "").Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Trim().Length > 0)
                .Where(x => { var t = x.Trim(); int sp = t.LastIndexOfAny(new[] { ' ', '\t', ',' }); return sp < 1 || t.Substring(0, sp).Trim().TrimEnd(',') != mmsi; }).ToList();
            if (!string.IsNullOrEmpty(role)) lines.Add(mmsi + " " + role);
            Settings.Set("shRoles", string.Join("\n", lines));
        }
        // A Washington State Ferry: "WSF KALEETAN", "M/V KALEETAN" or just "KALEETAN" (passenger type, or type not known yet).
        public static bool IsWsf(string name, int type)
        {
            if (type > 0 && (type < 60 || type >= 70)) return false;
            string n = System.Text.RegularExpressions.Regex.Replace((name ?? "").ToUpperInvariant().Trim(), @"\s+", " ");
            bool tagged = System.Text.RegularExpressions.Regex.IsMatch(n, @"^WSF\b");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"^((WSF|M/?V)\b[ ./-]*)+", "").Trim();
            return Wsf.Contains(n) || (tagged && n.Length > 0);
        }
        // The fleet by MMSI, from WSDOT's VesselWatch (December 2026): known from the first position, whatever the name says.
        public static readonly HashSet<string> WsfMmsi = new HashSet<string> { "366709770", "366772750", "367649320", "366710820", "367480010", "368027230", "367608860",
            "366772780", "366709780", "366772760", "366749710", "366772990", "367712660", "366772960", "366773070", "366773040", "367463060", "366772980", "366759130", "366773090", "367479990" };
        static readonly string[] Wsf = { "CATHLAMET", "CHELAN", "CHETZEMOKA", "CHIMACUM", "ISSAQUAH", "KALEETAN", "KENNEWICK", "KITSAP", "KITTITAS", "PUYALLUP", "SALISH", "SAMISH", "SEALTH", "SPOKANE", "SUQUAMISH", "TACOMA", "TILLIKUM", "TOKITAE", "WALLA WALLA", "WENATCHEE", "YAKIMA" };

        public static void Decode(string payload, int fill)
        {
            if (payload.Length < 2) return;
            var b = new Bits(payload, fill);
            int type = (int)b.U(0, 6);
            string mmsi = b.U(8, 30).ToString("000000000");
            lock (gate)
            {
                if (type >= 1 && type <= 3 && b.Len >= 137)
                {
                    var s = Get(mmsi);
                    s.Status = (int)b.U(38, 4);
                    Pos(s, b.S(61, 28) / 600000.0, b.S(89, 27) / 600000.0);
                    long sog = b.U(50, 10); if (sog != 1023) s.Sog = sog / 10.0;
                    long cog = b.U(116, 12); if (cog < 3600) s.Cog = cog / 10.0;
                    long hd = b.U(128, 9); if (hd < 360) s.Heading = (int)hd;
                    s.Dirty = true;
                }
                else if ((type == 18 || type == 19) && b.Len >= 133)
                {
                    var s = Get(mmsi);
                    Pos(s, b.S(57, 28) / 600000.0, b.S(85, 27) / 600000.0);
                    long sog = b.U(46, 10); if (sog != 1023) s.Sog = sog / 10.0;
                    long cog = b.U(112, 12); if (cog < 3600) s.Cog = cog / 10.0;
                    long hd = b.U(124, 9); if (hd < 360) s.Heading = (int)hd;
                    if (type == 19 && b.Len >= 271) { var n = b.T(143, 20); if (n.Length > 0) s.Name = n; s.Type = (int)b.U(263, 8); if (b.Len >= 289) Dim(s, b.U(271, 9), b.U(280, 9)); }
                    if (type == 19) Remember(s);
                    s.Dirty = true;
                }
                else if (type == 5 && b.Len >= 422)
                {
                    var s = Get(mmsi);
                    var c = b.T(70, 7); if (c.Length > 0) s.Call = c;
                    var n = b.T(112, 20); if (n.Length > 0) s.Name = n;
                    s.Type = (int)b.U(232, 8);
                    s.Dest = b.T(302, 20);
                    Dim(s, b.U(240, 9), b.U(249, 9));
                    Remember(s); s.Dirty = true;
                }
                else if (type == 24 && b.Len >= 160)
                {
                    var s = Get(mmsi);
                    if (b.U(38, 2) == 0) { var n = b.T(40, 20); if (n.Length > 0) s.Name = n; }
                    else { s.Type = (int)b.U(40, 8); var c = b.T(90, 7); if (c.Length > 0) s.Call = c; Dim(s, b.U(132, 9), b.U(141, 9)); }
                    Remember(s); s.Dirty = true;
                }
                else if (type == 21 && b.Len >= 272)
                {
                    Aton a; if (!atons.TryGetValue(mmsi, out a)) atons[mmsi] = a = new Aton { Mmsi = mmsi };
                    a.Seen = DateTime.UtcNow; a.Type = (int)b.U(38, 5);
                    string n = b.T(43, 20); if (b.Len > 272) n += b.T(272, (b.Len - 272) / 6); n = n.Trim();
                    if (n.Length > 0 && n != a.Name) { a.Name = n; a.LlTried = false; }
                    double lon = b.S(164, 28) / 600000.0, lat = b.S(192, 27) / 600000.0;
                    if (Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 && !(lat == 0 && lon == 0)) { if (lat != a.Lat || lon != a.Lon) a.LlTried = false; a.Lat = lat; a.Lon = lon; }
                    a.Off = b.U(259, 1) == 1 && b.U(253, 6) < 60;   // the off-position flag only counts when the time stamp is valid
                    a.Virt = b.U(269, 1) == 1;
                    a.Dirty = true;
                }
                else if (type == 27 && b.Len >= 96)
                {
                    var s = Get(mmsi);
                    s.Status = (int)b.U(40, 4);
                    Pos(s, b.S(44, 18) / 600.0, b.S(62, 17) / 600.0);
                    long sog = b.U(79, 6); if (sog != 63) s.Sog = sog;
                    long cog = b.U(85, 9); if (cog != 511) s.Cog = cog;
                    s.Dirty = true;
                }
            }
        }
        // Overall length in metres = distance from the GPS antenna to the bow plus to the stern (0 means not reported).
        static void Dim(Ship s, long bow, long stern) { if (bow > 0 && stern > 0) s.Length = (int)(bow + stern); }
        static void Pos(Ship s, double lon, double lat)
        {
            if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180 || (lat == 0 && lon == 0)) return;   // 91 / 181 mean "not available"
            s.Lat = lat; s.Lon = lon;
        }

        static void Publish()
        {
            var list = new List<object>(); var gone = new List<object>();
            lock (gate)
            {
                foreach (var s in ships.Values.ToList())
                {
                    if ((DateTime.UtcNow - s.Seen).TotalMinutes > 20) { ships.Remove(s.Mmsi); gone.Add(s.Mmsi); continue; }
                    if (!s.Dirty || double.IsNaN(s.Lat)) continue;
                    s.Dirty = false;
                    History.Sample("sh:" + s.Mmsi, Jobs.Now(), 30000, new Dictionary<string, object> { { "lat", Math.Round(s.Lat, 5) }, { "lon", Math.Round(s.Lon, 5) }, { "sog", s.Sog < 0 ? (object)null : s.Sog }, { "cog", s.Cog < 0 ? (object)null : s.Cog }, { "hdg", s.Heading < 0 || s.Heading == 511 ? (object)null : s.Heading }, { "name", NameOf(s) } });
                    s.Ev = new Dictionary<string, object> { { "mmsi", s.Mmsi }, { "name", NameOf(s) }, { "own", s.Name.Length == 0 && UserName(s.Mmsi).Length > 0 }, { "call", s.Call }, { "dest", s.Dest }, { "type", s.Type }, { "status", s.Status },
                        { "lat", Math.Round(s.Lat, 5) }, { "lon", Math.Round(s.Lon, 5) }, { "sog", s.Sog < 0 ? (object)null : s.Sog }, { "cog", s.Cog < 0 ? (object)null : s.Cog }, { "hdg", s.Heading < 0 ? (object)null : s.Heading }, { "len", s.Length > 0 ? (object)s.Length : null } };
                    list.Add(s.Ev);
                }
            }
            if (list.Count > 0 || gone.Count > 0) Events.Publish(new Dictionary<string, object> { { "type", "ais" }, { "ships", list }, { "gone", gone }, { "ts", Jobs.Now() } }, true);
            var al = new List<object>(); var ag = new List<object>(); var match = new List<Aton>();
            lock (gate)
            {
                SaveKnown();
                foreach (var a in atons.Values.ToList())
                {
                    if ((DateTime.UtcNow - a.Seen).TotalMinutes > 60) { atons.Remove(a.Mmsi); ag.Add(a.Mmsi); continue; }
                    if (!a.Dirty || double.IsNaN(a.Lat)) continue;
                    if (!a.LlTried) match.Add(a);
                }
            }
            foreach (var a in match) { a.Ll = LightList.Match(a.Lat, a.Lon, a.Name); a.LlTried = true; }
            lock (gate)
                foreach (var a in atons.Values.Where(x => x.Dirty && !double.IsNaN(x.Lat)))
                {
                    a.Dirty = false;
                    a.Ev = new Dictionary<string, object> { { "mmsi", a.Mmsi }, { "name", a.Name }, { "atype", a.Type }, { "lat", Math.Round(a.Lat, 6) }, { "lon", Math.Round(a.Lon, 6) }, { "virt", a.Virt }, { "off", a.Off }, { "ll", a.Ll } };
                    al.Add(a.Ev);
                }
            if (al.Count > 0 || ag.Count > 0) Events.Publish(new Dictionary<string, object> { { "type", "aton" }, { "atons", al }, { "gone", ag }, { "ts", Jobs.Now() } }, true);
        }

        public static List<Dictionary<string, object>> DecodeFile(string path)
        {
            foreach (var l in File.ReadAllLines(path)) Line(l);
            lock (gate) return ships.Values.Select(s => new Dictionary<string, object> { { "mmsi", s.Mmsi }, { "name", NameOf(s) }, { "call", s.Call }, { "type", s.Type }, { "status", s.Status }, { "lat", Math.Round(s.Lat, 6) }, { "lon", Math.Round(s.Lon, 6) }, { "sog", s.Sog }, { "cog", s.Cog }, { "hdg", s.Heading }, { "dest", s.Dest }, { "len", s.Length } }).ToList();
        }
    }

    // ---------------------------------------------------------------- SDR receivers on this computer
    // Finds SDR dongles, checks their driver, downloads the decoders from their official releases on first use,
    // and runs them: dump1090 for aircraft (serves 30002/30003 here) and AIS-catcher for ships (serves 10110).
    static class Sdr
    {
        static readonly object gate = new object();
        public static string Dir { get { return Path.Combine(Program.AppDataDir, "sdr"); } }
        static string Api { get { var v = Settings.Get("githubApi"); return string.IsNullOrEmpty(v) ? "https://api.github.com" : v.TrimEnd('/'); } }
        static readonly Dictionary<string, Process> procs = new Dictionary<string, Process>();
        static readonly Dictionary<string, Queue<string>> tails = new Dictionary<string, Queue<string>>();
        public static readonly Dictionary<string, string> ToolState = new Dictionary<string, string>();

        // Known SDR USB IDs. RTL-SDR covers the RTL2832U dongles (RTL-SDR Blog, NooElec, FlightAware Pro Stick ...).
        static readonly string[][] Known = {
            new[] { "0BDA", "2838", "rtlsdr", "RTL-SDR" }, new[] { "0BDA", "2832", "rtlsdr", "RTL-SDR" },
            new[] { "0CCD", "00A9", "rtlsdr", "RTL-SDR (Terratec)" }, new[] { "0CCD", "00B3", "rtlsdr", "RTL-SDR (Terratec)" },
            new[] { "185B", "0620", "rtlsdr", "RTL-SDR (Compro)" }, new[] { "1F4D", "B803", "rtlsdr", "RTL-SDR (GTek)" },
            new[] { "1D50", "60A1", "airspy", "Airspy R2 or Mini" }, new[] { "03EB", "800C", "airspyhf", "Airspy HF+" },
            new[] { "1D50", "6089", "hackrf", "HackRF One" }, new[] { "1D50", "CC15", "hackrf", "HackRF (rad1o)" },
            new[] { "1DF7", "2500", "sdrplay", "SDRplay RSP1" }, new[] { "1DF7", "3000", "sdrplay", "SDRplay RSP1A" }, new[] { "1DF7", "3010", "sdrplay", "SDRplay RSP2" },
            new[] { "1DF7", "3020", "sdrplay", "SDRplay RSPduo" }, new[] { "1DF7", "3050", "sdrplay", "SDRplay RSPdx" }, new[] { "1DF7", "3060", "sdrplay", "SDRplay RSP1B" }
        };

        public static List<Dictionary<string, object>> Devices()
        {
            var list = new List<Dictionary<string, object>>();
            if (CommsUnit.Devices.Fake)
            {
                list.Add(Dev("rtlsdr", "RTL-SDR", "RTL2838UHIDIR", "0BDA", "2838", "00000001", "WinUSB", @"USB\VID_0BDA&PID_2838\00000001"));
                if (!File.Exists("/tmp/fake_sdr2_gone")) list.Add(Dev("rtlsdr", "RTL-SDR", "Bulk-In, Interface", "0BDA", "2838", "00001090", Settings.Get("fakeSdrDriver") ?? "RTL2832UUSB", @"USB\VID_0BDA&PID_2838\00001090"));
                return list;
            }
            if (!Program.IsWindows) return list;
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT DeviceID, Name, Service, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB\\\\VID_%'"))
                foreach (System.Management.ManagementObject o in q.Get())
                {
                    string id = Convert.ToString(o["DeviceID"]) ?? "";
                    var m = System.Text.RegularExpressions.Regex.Match(id, @"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(&MI_(\d\d))?\\(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    var k = Known.FirstOrDefault(x => x[0] == m.Groups[1].Value.ToUpperInvariant() && x[1] == m.Groups[2].Value.ToUpperInvariant());
                    if (k == null) continue;
                    string mi = m.Groups[4].Value;
                    if (mi.Length > 0 && mi != "00") continue;          // only interface 0 matters for the driver
                    // a composite device lists its parent too; skip the parent when the interface entry exists
                    string serial = m.Groups[5].Value;
                    string svc = Convert.ToString(o["Service"]) ?? "";
                    list.Add(Dev(k[2], k[3], Convert.ToString(o["Name"]) ?? "", k[0], k[1], serial.Contains("&") ? "" : serial, svc, id));
                }
            }
            catch (Exception ex) { Log.Write("SDR scan failed: " + ex.Message); }
            // when both the composite parent and interface 0 are listed, keep the interface (its driver is the one that counts)
            var withMi = list.Where(d => ((string)d["id"]).ToUpperInvariant().Contains("&MI_00")).Select(d => ((string)d["vidpid"])).ToList();
            list = list.Where(d => !(withMi.Contains((string)d["vidpid"]) && !((string)d["id"]).ToUpperInvariant().Contains("&MI_00") && (string)d["kind"] == "rtlsdr" && ((string)d["driver"]).Equals("usbccgp", StringComparison.OrdinalIgnoreCase))).ToList();
            return list;
        }
        static Dictionary<string, object> Dev(string kind, string model, string name, string vid, string pid, string serial, string svc, string id)
        {
            bool needsWinUsb = kind == "rtlsdr" || kind == "hackrf" || kind == "airspy" || kind == "airspyhf";
            bool ok = kind == "sdrplay" ? svc.Length > 0 : svc.Equals("WinUSB", StringComparison.OrdinalIgnoreCase);
            string note = ok ? "Driver ready" : kind == "sdrplay" ? "Needs SDRplay's API installer" : needsWinUsb ? (svc.Length == 0 ? "No driver installed" : "Has the " + svc + " driver; needs WinUSB") : "";
            return new Dictionary<string, object> { { "kind", kind }, { "model", model }, { "name", name }, { "vidpid", vid + ":" + pid }, { "serial", serial }, { "driver", svc }, { "ok", ok }, { "note", note }, { "id", id } };
        }

        // ---- downloading the decoders and Zadig from their GitHub releases
        static readonly Dictionary<string, string[]> Tools = new Dictionary<string, string[]> {
            // tool: repo, asset pattern, exe name
            { "ais", new[] { "jvde-github/AIS-catcher", @"^AIS-catcher\.x64\.zip$", "AIS-catcher.exe" } },
            { "ais-sdrplay", new[] { "jvde-github/AIS-catcher", @"^AIS-catcher\.SDRPLAY\.x64\.zip$", "AIS-catcher.exe" } },
            { "adsb", new[] { "gvanem/Dump1090", @"(?i)(x64|win64|64).*\.zip$|\.zip$", "dump1090.exe" } },
            { "zadig", new[] { "pbatard/libwdi", @"(?i)^zadig-[\d.]+\.exe$", "zadig.exe" } },
        };

        public static string ExePath(string tool)
        {
            string d = Path.Combine(Dir, tool), exe = Tools[tool][2];
            if (!Directory.Exists(d)) return null;
            return Directory.GetFiles(d, exe, SearchOption.AllDirectories).FirstOrDefault()
                ?? (tool == "zadig" ? Directory.GetFiles(d, "*.exe").FirstOrDefault() : null);
        }
        public static string Status(string tool) { lock (gate) { string s; return ToolState.TryGetValue(tool, out s) ? s : ExePath(tool) != null ? "ready" : "missing"; } }

        public static void Install(string tool)
        {
            lock (gate) { string s; if (ToolState.TryGetValue(tool, out s) && s.StartsWith("downloading")) return; ToolState[tool] = "downloading"; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var t = Tools[tool];
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                    var rel = Get(Api + "/repos/" + t[0] + "/releases/latest");
                    var json = Program.Json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(rel));
                    var assets = ((System.Collections.ArrayList)json["assets"]).Cast<Dictionary<string, object>>().ToList();
                    var rx = new System.Text.RegularExpressions.Regex(t[1]);
                    var a = assets.FirstOrDefault(x => rx.IsMatch(Convert.ToString(x["name"])));
                    if (a == null)
                    {
                        // Some builds skip a release (AIS-catcher's SDRplay version isn't in every one), so look back through recent releases.
                        var all = Program.Json.Deserialize<System.Collections.ArrayList>(Encoding.UTF8.GetString(Get(Api + "/repos/" + t[0] + "/releases?per_page=15")));
                        foreach (Dictionary<string, object> r2 in all)
                        {
                            if (r2.ContainsKey("prerelease") && r2["prerelease"] is bool && (bool)r2["prerelease"]) continue;
                            var a2 = ((System.Collections.ArrayList)r2["assets"]).Cast<Dictionary<string, object>>().FirstOrDefault(x => rx.IsMatch(Convert.ToString(x["name"])));
                            if (a2 != null) { a = a2; json = r2; break; }
                        }
                    }
                    if (a == null) throw new Exception("no Windows download found in " + t[0] + "'s recent releases");
                    string name = Convert.ToString(a["name"]), url = Convert.ToString(a["browser_download_url"]);
                    lock (gate) ToolState[tool] = "downloading " + name;
                    var data = Get(url);
                    string d = Path.Combine(Dir, tool);
                    if (Directory.Exists(d)) Directory.Delete(d, true);
                    Directory.CreateDirectory(d);
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        string zp = Path.Combine(Dir, tool + ".zip"); File.WriteAllBytes(zp, data);
                        System.IO.Compression.ZipFile.ExtractToDirectory(zp, d); File.Delete(zp);
                    }
                    else File.WriteAllBytes(Path.Combine(d, tool == "zadig" ? "zadig.exe" : name), data);
                    File.WriteAllText(Path.Combine(d, "SOURCE.txt"), "Downloaded from https://github.com/" + t[0] + " (" + name + ", " + Convert.ToString(json["tag_name"]) + ") on " + DateTime.Now.ToString("yyyy-MM-dd") + ".\r\n");
                    if (ExePath(tool) == null) throw new Exception(t[2] + " wasn't in " + name);
                    if (!Program.IsWindows) try { Process.Start("chmod", "-R +x \"" + d + "\"").WaitForExit(); } catch { }   // test machine only
                    lock (gate) ToolState.Remove(tool);
                    Log.Write("SDR: installed " + tool + " from " + t[0] + " " + Convert.ToString(json["tag_name"])); Net.Ok("github");
                }
                catch (Exception ex) { lock (gate) ToolState[tool] = "error: " + ex.Message; Log.Write("SDR: couldn't download " + tool + ": " + ex.Message); Net.Fail("github", ex.Message); }
                Events.Publish(new Dictionary<string, object> { { "type", "sdrChanged" }, { "ts", Jobs.Now() } }, true);
            });
        }
        static byte[] Get(string url)
        {
            if (url.StartsWith("file:")) return File.ReadAllBytes(url.Substring(5));
            Net.Guard();
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = Tiles.UserAgent; req.Accept = "application/vnd.github+json, */*"; req.Timeout = 30000; req.ReadWriteTimeout = 120000;
            using (var resp = (HttpWebResponse)req.GetResponse()) using (var ms = new MemoryStream()) { resp.GetResponseStream().CopyTo(ms); return ms.ToArray(); }
        }

        // Opens Zadig (it asks Windows for administrator permission itself).
        public static void OpenZadig()
        {
            var exe = ExePath("zadig"); if (exe == null) throw new Exception("Zadig isn't downloaded yet.");
            if (!Program.IsWindows) { Log.Write("Would open " + exe); return; }
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
        }

        // ---- running the decoders
        public static bool Running(string which) { lock (gate) { Process p; return procs.TryGetValue(which, out p) && !p.HasExited; } }
        public static string[] Tail(string which) { lock (gate) { Queue<string> q; return tails.TryGetValue(which, out q) ? q.ToArray() : new string[0]; } }

        public static string DefaultArgs(string which, int index)
        {
            return which == "adsb" ? "--device " + index + " --net" : "-d:" + index + " -S 10110 -N " + Ais.SdrWebPort + " -q";
        }

        public static void Start(string which)
        {
            Stop(which);
            string tool = which == "ais" && Settings.Get("aisSdrKind") == "sdrplay" ? "ais-sdrplay" : which;
            string exe = ExePath(tool);
            if (exe == null) throw new Exception("The " + (which == "ais" ? "ship" : "aircraft") + " decoder isn't downloaded yet.");
            int idx; int.TryParse(Settings.Get(which + "SdrIndex"), out idx);
            string args = Settings.Get(which + "SdrArgs"); if (string.IsNullOrEmpty(args)) args = DefaultArgs(which, idx);
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe) };
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var q = new Queue<string>();
            DataReceivedEventHandler h = (s, e) => { if (e.Data == null) return; lock (gate) { q.Enqueue(e.Data); while (q.Count > 40) q.Dequeue(); } };
            p.OutputDataReceived += h; p.ErrorDataReceived += h;
            p.Exited += (s, e) =>
            {
                int code = -1; try { code = p.ExitCode; } catch { }
                Log.Write("SDR: " + which + " decoder stopped (exit code " + code + ")");
                Events.Publish(new Dictionary<string, object> { { "type", "sdrChanged" }, { "ts", Jobs.Now() } }, true);
            };
            p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
            lock (gate) { procs[which] = p; tails[which] = q; }
            Log.Write("SDR: started " + which + " decoder: " + exe + " " + args);
            Events.Publish(new Dictionary<string, object> { { "type", "sdrChanged" }, { "ts", Jobs.Now() } }, true);
        }
        public static void Stop(string which)
        {
            Process p; lock (gate) { procs.TryGetValue(which, out p); procs.Remove(which); }
            if (p == null) return;
            try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch { }
        }
        public static void StopAll() { Stop("ais"); Stop("adsb"); }

        // At launch, start whichever decoders are set to use an SDR here.
        public static void AutoStart()
        {
            foreach (var w in new[] { "adsb", "ais" })
            {
                bool sdr = w == "adsb" ? Settings.Get("adsbSource") == "sdr" : Settings.Get("aisSource") == "sdr";
                if (sdr) { try { Start(w); } catch (Exception ex) { Log.Write("SDR: " + ex.Message); } }
            }
        }
    }

    // ---------------------------------------------------------------- APRS-IS cache: the latest position packet per station or object
    // Saved to disk every minute and at exit, so the map comes back complete after a restart.
    // Changes to objects: who created, changed, removed or took over an object, with the object as it was before, so it
    // can be restored. Shared with linked stations (7 days), so the owner, the station that made the change and Net Control all see it.
    // Highlights shared by every linked CommsUnit: who highlighted what, when, and an optional note.
    // Cleared highlights are kept for a day so a station coming back online learns they were cleared, and by whom.
    // Packet terminal: connected-mode AX.25 through Dire Wolf's AGW port (AGWPE protocol). Several sessions at once;
    // optionally accepts incoming connections to the station's call. Everything shown is kept for the session.
    static class Agw
    {
        public static volatile int Port = 0;           // learned from Dire Wolf's "Ready to accept AGW client" line
        static readonly object gate = new object();
        static TcpClient cli; static NetworkStream ns; static Thread rd;
        static string registered = "";
        static long seq = 0;
        public static bool Accept = false;
        public class Sess { public string Id, Remote, Local, Via; public int RadioPort; public string State = "connecting"; public long Started, Ended; public List<Dictionary<string, object>> Lines = new List<Dictionary<string, object>>(); public bool Incoming; }
        static readonly Dictionary<string, Sess> sessions = new Dictionary<string, Sess>();
        static readonly List<Dictionary<string, object>> radioPorts = new List<Dictionary<string, object>>();
        static string lastError = "";
        static byte[] Hdr(int port, char kind, byte pid, string from, string to, int len)
        {
            var h = new byte[36]; h[0] = (byte)port; h[4] = (byte)kind; h[6] = pid;
            var f = Encoding.ASCII.GetBytes((from ?? "").ToUpperInvariant()); Array.Copy(f, 0, h, 8, Math.Min(9, f.Length));
            var t = Encoding.ASCII.GetBytes((to ?? "").ToUpperInvariant()); Array.Copy(t, 0, h, 18, Math.Min(9, t.Length));
            BitConverter.GetBytes(len).CopyTo(h, 28); return h;
        }
        static string Cs(byte[] b, int off) { int n = 0; while (n < 10 && b[off + n] != 0) n++; return Encoding.ASCII.GetString(b, off, n).Trim().ToUpperInvariant(); }
        static void Write(int port, char kind, byte pid, string from, string to, byte[] data)
        {
            data = data ?? new byte[0]; var h = Hdr(port, kind, pid, from, to, data.Length);
            lock (gate) { if (ns == null) throw new IOException("not connected to Dire Wolf's AGW port"); ns.Write(h, 0, 36); if (data.Length > 0) ns.Write(data, 0, data.Length); ns.Flush(); }
        }
        static bool Ensure()
        {
            lock (gate)
            {
                if (cli != null && cli.Connected && ns != null) return true;
                int p = Port; if (p == 0) { lastError = "Start the TNC first: the terminal uses Dire Wolf's AGW port."; return false; }
                try
                {
                    cli = new TcpClient(); var ar = cli.BeginConnect("127.0.0.1", p, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(3000) || !cli.Connected) { cli.Close(); cli = null; lastError = "Dire Wolf's AGW port " + p + " didn't answer."; return false; }
                    cli.EndConnect(ar); cli.NoDelay = true; ns = cli.GetStream(); registered = ""; lastError = "";
                    rd = new Thread(Reader) { IsBackground = true, Name = "agw" }; rd.Start();
                }
                catch (Exception e) { cli = null; ns = null; lastError = "Couldn't reach Dire Wolf's AGW port: " + e.Message; return false; }
            }
            try { Write(0, 'G', 0, "", "", null); } catch { }
            Register();
            return true;
        }
        static void Register()
        {
            string me = Station.Call(); if (string.IsNullOrEmpty(me) || registered == me) return;
            try { if (registered.Length > 0) Write(0, 'x', 0, registered, "", null); Write(0, 'X', 0, me, "", null); registered = me; } catch { }
        }
        public static void Reset() { lock (gate) { try { if (cli != null) cli.Close(); } catch { } cli = null; ns = null; registered = ""; } lock (sessions) foreach (var s in sessions.Values) if (s.State != "closed") { s.State = "closed"; s.Ended = Jobs.Now(); Line(s, "sys", "*** Link to Dire Wolf closed"); } Push(null); }
        static string Key(int port, string remote, string local) { return port + ":" + remote + ":" + local; }
        static void Line(Sess s, string dir, string text)
        {
            var l = new Dictionary<string, object> { { "n", Interlocked.Increment(ref seq) }, { "ts", Jobs.Now() }, { "dir", dir }, { "text", text } };
            lock (sessions) { s.Lines.Add(l); if (s.Lines.Count > 4000) s.Lines.RemoveRange(0, 500); }
            Events.Publish(new Dictionary<string, object> { { "type", "agwLine" }, { "id", s.Id }, { "line", l } });
        }
        static void Push(Sess s) { Events.Publish(new Dictionary<string, object> { { "type", "agwState" }, { "state", State(false) } }); }
        static void Reader()
        {
            var h = new byte[36];
            try
            {
                while (true)
                {
                    NetworkStream st; lock (gate) st = ns; if (st == null) return;
                    if (!ReadAll(st, h, 36)) break;
                    int len = BitConverter.ToInt32(h, 28); if (len < 0 || len > 65536) break;
                    var data = new byte[len]; if (len > 0 && !ReadAll(st, data, len)) break;
                    try { OnFrame((int)h[0], (char)h[4], Cs(h, 8), Cs(h, 18), data); } catch (Exception e) { Log.Write("Packet terminal: " + e.Message); }
                }
            }
            catch { }
            lock (gate) { try { if (cli != null) cli.Close(); } catch { } cli = null; ns = null; registered = ""; }
            lock (sessions) foreach (var s in sessions.Values.ToList()) if (s.State != "closed") { s.State = "closed"; s.Ended = Jobs.Now(); Line(s, "sys", "*** Link to Dire Wolf closed (the TNC stopped?)"); }
            Push(null);
        }
        static bool ReadAll(NetworkStream st, byte[] b, int n) { int got = 0; while (got < n) { int r = st.Read(b, got, n - got); if (r <= 0) return false; got += r; } return true; }
        static string Text(byte[] d) { return Encoding.GetEncoding(28591).GetString(d).Replace("\r\n", "\n").Replace('\r', '\n'); }
        static void OnFrame(int port, char kind, string from, string to, byte[] data)
        {
            switch (kind)
            {
                case 'G':
                    {
                        var t = Text(data).Split(';'); lock (radioPorts) { radioPorts.Clear(); int n; if (int.TryParse(t[0], out n)) for (int i = 0; i < n && i + 1 < t.Length; i++) radioPorts.Add(new Dictionary<string, object> { { "n", i }, { "name", t[i + 1].Trim() } }); }
                        Push(null); return;
                    }
                case 'X': if (data.Length > 0 && data[0] != 1) Log.Write("Packet terminal: Dire Wolf refused callsign " + from); return;
                case 'C':
                    {
                        // Dire Wolf sends 'C' both for our own connects (from = remote) and incoming ones (from = remote, to = us)
                        string remote = from, local = to; Sess s;
                        bool known; lock (sessions) known = sessions.ContainsKey(Key(port, remote, local));
                        if (!known && !Accept) { try { Write(port, 'd', 0, local, remote, null); } catch { } Log.Write("Packet terminal: turned away " + remote + " (incoming connections are off)"); return; }
                        lock (sessions)
                        {
                            sessions.TryGetValue(Key(port, remote, local), out s);
                            if (s == null) { s = new Sess { Id = Guid.NewGuid().ToString("N").Substring(0, 10), Remote = remote, Local = local, RadioPort = port, Started = Jobs.Now(), Incoming = true }; sessions[Key(port, remote, local)] = s; }
                            s.State = "connected";
                        }
                        Line(s, "sys", Text(data).Trim().Length > 0 ? Text(data).Trim() : "*** CONNECTED with " + remote);
                        if (s.Incoming) Log.Write("Packet terminal: " + remote + " connected to " + local);
                        Push(s); return;
                    }
                case 'D':
                    {
                        Sess s; lock (sessions) sessions.TryGetValue(Key(port, from, to), out s); if (s == null) return;
                        Line(s, "rx", Text(data)); return;
                    }
                case 'd':
                    {
                        Sess s; lock (sessions) sessions.TryGetValue(Key(port, from, to), out s); if (s == null) return;
                        lock (sessions) { s.State = "closed"; s.Ended = Jobs.Now(); }
                        Line(s, "sys", Text(data).Trim().Length > 0 ? Text(data).Trim() : "*** DISCONNECTED from " + from); Push(s); return;
                    }
                case 'y': return;
            }
        }
        static readonly System.Text.RegularExpressions.Regex callRe = new System.Text.RegularExpressions.Regex(@"^[A-Z0-9]{1,6}(-([0-9]|1[0-5]))?$");
        public static Dictionary<string, object> Connect(string to, string via, int port)
        {
            to = (to ?? "").Trim().ToUpperInvariant(); var digis = (via ?? "").ToUpperInvariant().Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (!callRe.IsMatch(to)) return Err("Type the call to connect to, for example W7XYZ-1.");
            if (digis.Count > 7 || digis.Any(d => !callRe.IsMatch(d))) return Err("Via: up to 7 calls, separated by commas or spaces.");
            string me = Station.Call(); if (string.IsNullOrEmpty(me)) return Err("Set your callsign in Configuration first.");
            if (!Ensure()) return Err(lastError);
            Register();
            Sess s; string k = Key(port, to, me);
            lock (sessions)
            {
                if (sessions.TryGetValue(k, out s) && s.State != "closed") return Err("Already connected to " + to + " on that port.");
                s = new Sess { Id = Guid.NewGuid().ToString("N").Substring(0, 10), Remote = to, Local = me, Via = string.Join(",", digis), RadioPort = port, Started = Jobs.Now() };
                sessions[k] = s;
            }
            Line(s, "sys", "*** Connecting to " + to + (digis.Count > 0 ? " via " + string.Join(",", digis) : "") + "…");
            try
            {
                if (digis.Count == 0) Write(port, 'C', 0xF0, me, to, null);
                else { var b = new byte[1 + 10 * digis.Count]; b[0] = (byte)digis.Count; for (int i = 0; i < digis.Count; i++) { var d = Encoding.ASCII.GetBytes(digis[i]); Array.Copy(d, 0, b, 1 + 10 * i, Math.Min(9, d.Length)); } Write(port, 'v', 0xF0, me, to, b); }
            }
            catch (Exception e) { lock (sessions) s.State = "closed"; Line(s, "sys", "*** Couldn't connect: " + e.Message); }
            Log.Write("Packet terminal: connecting to " + to + (digis.Count > 0 ? " via " + string.Join(",", digis) : ""));
            Push(s); return Ok(s);
        }
        static Sess Find(string id) { lock (sessions) return sessions.Values.FirstOrDefault(x => x.Id == id); }
        public static Dictionary<string, object> Send(string id, string text)
        {
            var s = Find(id); if (s == null) return Err("That session is gone.");
            if (s.State != "connected") return Err("Not connected. Connect again first.");
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            try { foreach (var ln in lines) { var b = Encoding.GetEncoding(28591).GetBytes(ln + "\r"); for (int i = 0; i < b.Length; i += 256) { int n = Math.Min(256, b.Length - i); var part = new byte[n]; Array.Copy(b, i, part, 0, n); Write(s.RadioPort, 'D', 0xF0, s.Local, s.Remote, part); } } }
            catch (Exception e) { return Err("Couldn't send: " + e.Message); }
            Line(s, "tx", string.Join("\n", lines)); return Ok(s);
        }
        public static Dictionary<string, object> Disconnect(string id)
        {
            var s = Find(id); if (s == null) return Err("That session is gone.");
            if (s.State == "closed") return Ok(s);
            try { Write(s.RadioPort, 'd', 0, s.Local, s.Remote, null); lock (sessions) s.State = "disconnecting"; Line(s, "sys", "*** Disconnecting…"); }
            catch { lock (sessions) { s.State = "closed"; s.Ended = Jobs.Now(); } Line(s, "sys", "*** Disconnected"); }
            Push(s); return Ok(s);
        }
        public static Dictionary<string, object> Forget(string id) { var s = Find(id); if (s != null && s.State == "closed") lock (sessions) { foreach (var k in sessions.Where(x => x.Value == s).Select(x => x.Key).ToList()) sessions.Remove(k); } Push(null); return new Dictionary<string, object> { { "ok", true } }; }
        public static Dictionary<string, object> SetAccept(bool on)
        {
            Accept = on;
            if (on) { if (!Ensure()) return Err(lastError); Register(); }
            Push(null); return new Dictionary<string, object> { { "ok", true }, { "state", State(false) } };
        }
        static Dictionary<string, object> Err(string m) { return new Dictionary<string, object> { { "error", m } }; }
        static Dictionary<string, object> Ok(Sess s) { return new Dictionary<string, object> { { "ok", true }, { "id", s.Id }, { "state", State(false) } }; }
        static Dictionary<string, object> SessInfo(Sess s, bool lines)
        {
            var d = new Dictionary<string, object> { { "id", s.Id }, { "remote", s.Remote }, { "local", s.Local }, { "via", s.Via ?? "" }, { "port", s.RadioPort }, { "state", s.State }, { "started", s.Started }, { "ended", s.Ended }, { "incoming", s.Incoming } };
            if (lines) lock (sessions) d["lines"] = s.Lines.ToList();
            return d;
        }
        public static Dictionary<string, object> State(bool lines)
        {
            bool up; lock (gate) up = cli != null && ns != null;
            List<Dictionary<string, object>> ss; lock (sessions) ss = sessions.Values.OrderBy(x => x.Started).Select(x => SessInfo(x, lines)).ToList();
            List<Dictionary<string, object>> rp; lock (radioPorts) rp = radioPorts.ToList();
            return new Dictionary<string, object> { { "agwPort", Port }, { "linked", up }, { "tnc", Jobs.TncRunning }, { "call", Station.Call() ?? "" }, { "accept", Accept }, { "radioPorts", rp }, { "sessions", ss }, { "error", lastError } };
        }
    }
    // Reference documents kept on this computer for use without internet: the NIFOG and AUXFOG (downloaded from
    // CISA when there's internet) and any PDF the operator adds, such as a state FOG or a county TICP.
    static class RefDocs
    {
        static readonly object gate = new object();
        static string Dir { get { return Path.Combine(Program.AppDataDir, "reference"); } }
        static string IndexPath { get { return Path.Combine(Dir, "index.json"); } }
        public class Preset { public string Id, Title, Desc, Url, Version, Page; }
        public static readonly Preset[] Presets = {
            new Preset { Id = "nifog", Title = "NIFOG: National Interoperability Field Operations Guide", Desc = "Nationwide interoperability channels and frequencies, programming, and radio references (CISA).",
                Url = "https://www.cisa.gov/sites/default/files/2023-02/NIFOG%202.01%20508%20FINAL.pdf", Version = "2.01", Page = "https://www.cisa.gov/safecom/field-operations-guides" },
            new Preset { Id = "auxfog", Title = "AUXFOG: Auxiliary Communications Field Operations Guide", Desc = "Amateur and auxiliary communications references for supporting public safety (CISA).",
                Url = "https://www.cisa.gov/sites/default/files/publications/AUXFOG%20June%202016%20-%20508%20Reviewed%20-%20Final%20(2-16-17).pdf", Version = "1.1", Page = "https://www.cisa.gov/safecom/field-operations-guides" } };
        static List<Dictionary<string, object>> idx;
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : null; }
        static List<Dictionary<string, object>> Index()
        {
            if (idx != null) return idx; idx = new List<Dictionary<string, object>>();
            try { if (File.Exists(IndexPath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(IndexPath)) as object[]; if (a != null) idx = a.OfType<Dictionary<string, object>>().ToList(); } } catch { }
            return idx;
        }
        static void Save() { try { Directory.CreateDirectory(Dir); File.WriteAllText(IndexPath, Program.Json.Serialize(idx)); } catch (Exception e) { Log.Write("Reference: couldn't save the list: " + e.Message); } }
        static readonly Dictionary<string, string> busy = new Dictionary<string, string>();
        static string FileOf(string id) { return Path.Combine(Dir, id + ".pdf"); }
        public static Dictionary<string, object> List()
        {
            var docs = new List<object>();
            lock (gate)
            {
                foreach (var p in Presets)
                {
                    var e = Index().FirstOrDefault(x => S(x, "id") == p.Id); string b; busy.TryGetValue(p.Id, out b);
                    docs.Add(new Dictionary<string, object> { { "id", p.Id }, { "title", p.Title }, { "desc", p.Desc }, { "preset", true }, { "page", p.Page }, { "saved", e != null && File.Exists(FileOf(p.Id)) },
                        { "version", S(e, "version") ?? p.Version }, { "size", e != null ? e["size"] : 0 }, { "added", e != null ? e["added"] : 0 }, { "source", S(e, "source") ?? "" }, { "busy", b ?? "" } });
                }
                foreach (var e in Index().Where(x => !Presets.Any(p => p.Id == S(x, "id"))))
                    if (File.Exists(FileOf(S(e, "id")))) docs.Add(new Dictionary<string, object> { { "id", S(e, "id") }, { "title", S(e, "title") }, { "desc", S(e, "desc") ?? "" }, { "preset", false }, { "saved", true }, { "version", S(e, "version") ?? "" }, { "size", e["size"] }, { "added", e["added"] }, { "source", S(e, "source") ?? "" }, { "busy", "" } });
            }
            return new Dictionary<string, object> { { "docs", docs } };
        }
        static void Record(string id, string title, string version, string source, long size, string desc)
        {
            lock (gate)
            {
                Index().RemoveAll(x => S(x, "id") == id);
                Index().Add(new Dictionary<string, object> { { "id", id }, { "title", title }, { "version", version ?? "" }, { "source", source ?? "" }, { "size", size }, { "added", Jobs.Now() }, { "desc", desc ?? "" } });
                Save();
            }
            Events.Publish(new Dictionary<string, object> { { "type", "ref" } });
        }
        static void Busy(string id, string what) { lock (gate) { if (what == null) busy.Remove(id); else busy[id] = what; } Events.Publish(new Dictionary<string, object> { { "type", "ref" } }); }
        public static void Download(string id)
        {
            var p = Presets.FirstOrDefault(x => x.Id == id); if (p == null) throw new Exception("Unknown document.");
            if (Net.OfflineMode) throw new Exception("Not available while you're working offline.");
            lock (gate) if (busy.ContainsKey(id)) return;
            Busy(id, "Downloading");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string url = Settings.Get("refUrl." + id); if (string.IsNullOrEmpty(url)) url = p.Url;
                try
                {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                    var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + Tiles.UserAgent; rq.Timeout = 30000; rq.ReadWriteTimeout = 60000;
                    if (rq.RequestUri.IsLoopback) rq.Proxy = null;
                    byte[] data; using (var rs = (HttpWebResponse)rq.GetResponse()) using (var ms = new MemoryStream()) { var src = rs.GetResponseStream(); var buf = new byte[65536]; int n; while ((n = src.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > 60L * 1024 * 1024) throw new Exception("too large"); } data = ms.ToArray(); }
                    if (data.Length < 5 || Encoding.ASCII.GetString(data, 0, 5) != "%PDF-") throw new Exception("CISA's site didn't send a PDF (the address may have changed)");
                    Directory.CreateDirectory(Dir); File.WriteAllBytes(FileOf(id) + ".tmp", data); if (File.Exists(FileOf(id))) File.Delete(FileOf(id)); File.Move(FileOf(id) + ".tmp", FileOf(id));
                    Record(id, p.Title, p.Version, url, data.Length, p.Desc); Log.Write("Reference: saved " + p.Title.Split(':')[0] + " (" + (data.Length / 1048576.0).ToString("0.0") + " MB)");
                    Busy(id, null);
                }
                catch (Exception ex) { Log.Write("Reference: couldn't download " + p.Title.Split(':')[0] + ": " + ex.Message); Busy(id, null); Events.Publish(new Dictionary<string, object> { { "type", "ref" }, { "error", "Couldn't download " + p.Title.Split(':')[0] + ": " + ex.Message } }); }
            });
        }
        // A PDF the operator chose. For a preset (a newer NIFOG, say) it replaces the saved copy.
        public static void Import(string id, string title, string version, string name, string b64)
        {
            byte[] data; try { data = Convert.FromBase64String(b64 ?? ""); } catch { throw new Exception("Couldn't read that file."); }
            if (data.Length < 5 || Encoding.ASCII.GetString(data, 0, 5) != "%PDF-") throw new Exception("That isn't a PDF.");
            var p = Presets.FirstOrDefault(x => x.Id == id);
            if (p == null) { id = "doc-" + Guid.NewGuid().ToString("N").Substring(0, 8); title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(name ?? "Document") : title.Trim(); }
            Directory.CreateDirectory(Dir); File.WriteAllBytes(FileOf(id), data);
            Record(id, p != null ? p.Title : title, string.IsNullOrWhiteSpace(version) ? (p != null ? "" : "") : version.Trim(), "Added from " + (name ?? "a file"), data.Length, p != null ? p.Desc : "");
            Log.Write("Reference: added " + (p != null ? p.Title.Split(':')[0] : title));
        }
        public static void Delete(string id)
        {
            lock (gate) { Index().RemoveAll(x => S(x, "id") == id); Save(); }
            try { if (File.Exists(FileOf(id))) File.Delete(FileOf(id)); } catch { }
            Events.Publish(new Dictionary<string, object> { { "type", "ref" } });
        }
        public static void Serve(string path, Stream s)
        {
            var m = System.Text.RegularExpressions.Regex.Match(path, @"^/ref/([a-z0-9-]{2,20})\.pdf$");
            if (!m.Success || !File.Exists(FileOf(m.Groups[1].Value))) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("not saved on this computer")); return; }
            HttpServer.Send(s, 200, "application/pdf", File.ReadAllBytes(FileOf(m.Groups[1].Value)));
        }
    }
    // ---------------------------------------------------------------- Address search (3.10)
    // Address points kept on this computer and searched offline: county files from OpenAddresses (each user's own free
    // key), files the operator adds, and copies from the services host. Online lookups (OpenStreetMap's Nominatim) only
    // when asked, one at a time, cached, following its usage policy.
    static class Addr
    {
        static readonly object gate = new object();
        static string Dir { get { return Path.Combine(Program.AppDataDir, "addresses"); } }
        static string IndexPath { get { return Path.Combine(Dir, "index.json"); } }
        public static string FileOf(string id) { return Path.Combine(Dir, id + ".tsv"); }
        const string OaHost = "https://batch.openaddresses.io";
        static string OaBase { get { var v = Settings.Get("oaBase"); return string.IsNullOrEmpty(v) ? OaHost : v.TrimEnd('/'); } }
        public static string State = "", Detail = "";
        class Rec { public double Lat, Lon; public string A, City, Zip, T; public string Src; }
        static List<Rec> recs; static List<Dictionary<string, object>> idx;
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null; }
        static long L(Dictionary<string, object> d, string k) { long v; long.TryParse(S(d, k) ?? "", out v); return v; }
        static List<Dictionary<string, object>> Index()
        {
            if (idx != null) return idx; idx = new List<Dictionary<string, object>>();
            try { if (File.Exists(IndexPath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(IndexPath)) as object[]; if (a != null) idx = a.OfType<Dictionary<string, object>>().ToList(); } } catch { }
            return idx;
        }
        static void SaveIndex() { try { Directory.CreateDirectory(Dir); File.WriteAllText(IndexPath, Program.Json.Serialize(idx)); } catch (Exception e) { Log.Write("Addresses: couldn't save the list: " + e.Message); } }
        public static List<Dictionary<string, object>> Sources() { lock (gate) return Index().Select(x => new Dictionary<string, object>(x)).ToList(); }
        public static Dictionary<string, object> SourceMeta(string id) { lock (gate) { var e = Index().FirstOrDefault(x => S(x, "id") == id); return e == null ? null : new Dictionary<string, object>(e); } }

        // ---- the words of an address, one spelling each, so "Avenue" finds "AVE"
        static readonly Dictionary<string, string> Abbr = new Dictionary<string, string> {
            {"STREET","ST"},{"AVENUE","AVE"},{"AV","AVE"},{"ROAD","RD"},{"DRIVE","DR"},{"LANE","LN"},{"COURT","CT"},{"PLACE","PL"},{"BOULEVARD","BLVD"},{"HIGHWAY","HWY"},{"PARKWAY","PKWY"},{"CIRCLE","CIR"},
            {"TERRACE","TER"},{"TRAIL","TRL"},{"POINT","PT"},{"NORTH","N"},{"SOUTH","S"},{"EAST","E"},{"WEST","W"},{"NORTHEAST","NE"},{"NORTHWEST","NW"},{"SOUTHEAST","SE"},{"SOUTHWEST","SW"},
            {"APARTMENT","APT"},{"SUITE","STE"},{"MOUNT","MT"},{"FIRST","1ST"},{"SECOND","2ND"},{"THIRD","3RD"},{"FOURTH","4TH"},{"FIFTH","5TH"},{"SIXTH","6TH"},{"SEVENTH","7TH"},{"EIGHTH","8TH"},{"NINTH","9TH"},{"TENTH","10TH"},
            {"SQUARE","SQ"},{"EXPRESSWAY","EXPY"},{"FREEWAY","FWY"},{"CROSSING","XING"},{"HEIGHTS","HTS"},{"JUNCTION","JCT"},{"LOOP","LOOP"},{"WAY","WAY"},{"KEY","KY"},{"CANYON","CYN"},{"CREEK","CRK"},{"LAKE","LK"},{"VIEW","VW"}};
        static readonly HashSet<string> Dirs = new HashSet<string> { "N", "S", "E", "W", "NE", "NW", "SE", "SW" };
        static List<string> Norm(string s)
        {
            var l = new List<string>();
            foreach (var w in System.Text.RegularExpressions.Regex.Split((s ?? "").ToUpperInvariant(), @"[\s,.#]+")) { if (w.Length == 0) continue; string a; l.Add(Abbr.TryGetValue(w, out a) ? a : w); }
            return l;
        }
        static List<Rec> Recs()
        {
            if (recs != null) return recs;
            var all = new List<Rec>();
            foreach (var e in Sources())
            {
                string id = S(e, "id"), f = FileOf(id); if (!File.Exists(f)) continue;
                try
                {
                    foreach (var line in File.ReadLines(f))
                    {
                        var p = line.Split('\t'); if (p.Length < 3) continue; double la, lo;
                        if (!double.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out la) || !double.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lo)) continue;
                        var r = new Rec { Lat = la, Lon = lo, A = p[2], City = p.Length > 3 ? p[3] : "", Zip = p.Length > 4 ? p[4] : "", Src = id };
                        r.T = " " + string.Join(" ", Norm(r.A + " " + r.City + " " + r.Zip)) + " ";
                        all.Add(r);
                    }
                }
                catch (Exception ex) { Log.Write("Addresses: couldn't read " + id + ": " + ex.Message); }
            }
            lock (gate) recs = all;
            return all;
        }
        static void Reload() { lock (gate) recs = null; ThreadPool.QueueUserWorkItem(_ => { try { Recs(); } catch { } }); Events.Publish(new Dictionary<string, object> { { "type", "addr" } }); }
        public static void Init() { ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(8000); try { Recs(); } catch { } }); new Timer(_ => { try { AutoUpdate(); } catch { } }, null, 120000, 6 * 3600000); }

        // Every word typed has to start a word of the address (a house number has to match exactly), except directions
        // (N, NE...), which match when they're there and are ignored when the file doesn't have them.
        public static Dictionary<string, object> Search(string q, int max)
        {
            var words = Norm(q); var list = Recs(); var hits = new List<Tuple<double, Rec>>();
            var sw = System.Diagnostics.Stopwatch.StartNew(); int found = 0;
            if (words.Count > 0)
                foreach (var r in list)
                {
                    bool ok = true; double score = 0;
                    foreach (var w in words)
                    {
                        bool num = w.All(char.IsDigit) && w.Length > 0;
                        bool m = num ? r.T.Contains(" " + w + " ") : r.T.Contains(" " + w);
                        if (m) { if (r.T.Contains(" " + w + " ")) score += 1; continue; }
                        if (Dirs.Contains(w)) { score -= 0.2; continue; }
                        ok = false; break;
                    }
                    if (!ok) continue;
                    found++; if (hits.Count < 4000) hits.Add(Tuple.Create(score - r.T.Length * 0.002, r));
                }
            var pos = Station.Pos(); double plat = pos != null ? Convert.ToDouble(pos["lat"]) : double.NaN, plon = pos != null ? Convert.ToDouble(pos["lon"]) : double.NaN;
            var top = hits.OrderByDescending(h => h.Item1).ThenBy(h => double.IsNaN(plat) ? 0 : Math.Abs(h.Item2.Lat - plat) + Math.Abs(h.Item2.Lon - plon)).Take(max)
                .Select(h => new Dictionary<string, object> { { "a", h.Item2.A }, { "city", h.Item2.City }, { "zip", h.Item2.Zip }, { "lat", h.Item2.Lat }, { "lon", h.Item2.Lon }, { "src", h.Item2.Src } }).ToList();
            return new Dictionary<string, object> { { "results", top }, { "found", found }, { "ms", sw.ElapsedMilliseconds }, { "total", list.Count }, { "loading", recs == null } };
        }

        // ---- sources the operator adds: the page reads the file and sends rows "lat lon address city zip"
        public static Dictionary<string, object> Import(string name, string rows, string license)
        {
            name = (name ?? "").Trim(); if (name.Length == 0) name = "My addresses";
            var lines = (rows ?? "").Split('\n').Where(l => l.Split('\t').Length >= 3).ToList();
            if (lines.Count == 0) throw new Exception("No addresses with a position in that file.");
            string id = "my-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Directory.CreateDirectory(Dir); File.WriteAllText(FileOf(id), string.Join("\n", lines));
            var bb = Bbox(lines);
            Record(new Dictionary<string, object> { { "id", id }, { "name", name }, { "kind", "file" }, { "count", lines.Count }, { "updated", Jobs.Now() }, { "added", Jobs.Now() }, { "license", license ?? "" }, { "bbox", bb } });
            Log.Write("Addresses: added " + name + " (" + lines.Count + " addresses)");
            return SourceMeta(id);
        }
        static object Bbox(IEnumerable<string> lines)
        {
            double a = 90, b = 180, c = -90, d = -180; var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var l in lines) { var p = l.Split('\t'); double la, lo; if (p.Length < 2 || !double.TryParse(p[0], System.Globalization.NumberStyles.Float, ci, out la) || !double.TryParse(p[1], System.Globalization.NumberStyles.Float, ci, out lo)) continue; a = Math.Min(a, la); c = Math.Max(c, la); b = Math.Min(b, lo); d = Math.Max(d, lo); }
            return new object[] { Math.Round(b, 4), Math.Round(a, 4), Math.Round(d, 4), Math.Round(c, 4) };
        }
        static void Record(Dictionary<string, object> e) { lock (gate) { Index().RemoveAll(x => S(x, "id") == S(e, "id")); Index().Add(e); SaveIndex(); } Reload(); }
        public static void Remove(string id)
        {
            lock (gate) { Index().RemoveAll(x => S(x, "id") == id); SaveIndex(); }
            try { if (File.Exists(FileOf(id))) File.Delete(FileOf(id)); } catch { }
            var ig = (Settings.Get("addrIgnore") ?? "").Split(',').Where(x => x.Length > 0).ToList(); if (!ig.Contains(id)) { ig.Add(id); Settings.Set("addrIgnore", string.Join(",", ig)); }   // not copied back from the host
            Reload();
        }
        public static bool Ignored(string id) { return (Settings.Get("addrIgnore") ?? "").Split(',').Contains(id); }

        // ---- OpenAddresses: the list of sources (anyone can read it), and downloads (with the operator's free key)
        static List<Dictionary<string, object>> oaList; static DateTime oaListAt;
        static readonly Dictionary<string, double[]> bboxes = new Dictionary<string, double[]>();
        static byte[] Get(string url, bool auth, int timeout)
        {
            Net.Guard(); ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = "CommsUnit/" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + " (github.com/WA7JH/commsunit)"; rq.Timeout = timeout; rq.ReadWriteTimeout = timeout;
            if (rq.RequestUri.IsLoopback) rq.Proxy = null;
            if (auth) { var k = (Settings.Get("oaToken") ?? "").Trim(); if (k.Length == 0) throw new Exception("Paste your OpenAddresses key first."); rq.Headers["Authorization"] = "Bearer " + k; }
            try { using (var rs = (HttpWebResponse)rq.GetResponse()) using (var ms = new MemoryStream()) { rs.GetResponseStream().CopyTo(ms); return ms.ToArray(); } }
            catch (WebException wex) { var hr = wex.Response as HttpWebResponse; if (hr != null && (hr.StatusCode == HttpStatusCode.Unauthorized || hr.StatusCode == HttpStatusCode.Forbidden)) throw new Exception("OpenAddresses didn't accept the key. Check it on batch.openaddresses.io (Profile, Tokens)."); throw; }
        }
        static List<Dictionary<string, object>> OaList()
        {
            lock (gate) if (oaList != null && (DateTime.UtcNow - oaListAt).TotalHours < 12) return oaList;
            var a = Program.Json.DeserializeObject(Encoding.UTF8.GetString(Get(OaBase + "/api/data?layer=addresses", false, 60000))) as object[];
            var l = (a ?? new object[0]).OfType<Dictionary<string, object>>().Where(x => (S(x, "source") ?? "").StartsWith("us/") && S(x, "layer") == "addresses").ToList();
            lock (gate) { oaList = l; oaListAt = DateTime.UtcNow; }
            return l;
        }
        static double[] BboxOf(string map)
        {
            if (string.IsNullOrEmpty(map)) return null;
            lock (bboxes) { double[] b; if (bboxes.TryGetValue(map, out b)) return b; }
            var cache = Path.Combine(Dir, "coverage.json"); Dictionary<string, object> c = null;
            try { if (File.Exists(cache)) c = Program.Json.DeserializeObject(File.ReadAllText(cache)) as Dictionary<string, object>; } catch { }
            c = c ?? new Dictionary<string, object>();
            double[] r = null;
            if (c.ContainsKey(map)) r = (c[map] as object[] ?? new object[0]).Select(Convert.ToDouble).ToArray();
            else
            {
                try
                {
                    var m = Program.Json.DeserializeObject(Encoding.UTF8.GetString(Get(OaBase + "/api/map/" + map, false, 20000))) as Dictionary<string, object>;
                    var bb = m != null && m.ContainsKey("bbox") ? m["bbox"] as object[] : null; if (bb != null && bb.Length == 4) r = bb.Select(Convert.ToDouble).ToArray();
                }
                catch { }
                if (r != null) { c[map] = r; try { Directory.CreateDirectory(Dir); File.WriteAllText(cache, Program.Json.Serialize(c)); } catch { } }
            }
            if (r != null) lock (bboxes) bboxes[map] = r;
            return r;
        }
        // The state's sources, with which ones cover (or neighbor, within ~40 km) this station: those are suggested.
        public static Dictionary<string, object> Available(string state)
        {
            state = (state ?? "").Trim().ToLowerInvariant(); if (!System.Text.RegularExpressions.Regex.IsMatch(state, "^[a-z]{2}$")) throw new Exception("Choose a state.");
            var list = OaList().Where(x => S(x, "source").StartsWith("us/" + state + "/")).ToList();
            var pos = Station.Pos(); double la = pos != null ? Convert.ToDouble(pos["lat"]) : double.NaN, lo = pos != null ? Convert.ToDouble(pos["lon"]) : double.NaN;
            var have = Sources().Where(x => S(x, "kind") == "oa").ToDictionary(x => S(x, "source"), x => x);
            var outL = new List<Dictionary<string, object>>();
            System.Threading.Tasks.Parallel.ForEach(list, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, x => { BboxOf(S(x, "map")); });
            foreach (var x in list.OrderBy(x => S(x, "name") == "state" ? 2 : S(x, "name") == "county" ? 0 : 1).ThenBy(x => S(x, "source")))
            {
                var bb = BboxOf(S(x, "map")); double km = double.NaN;
                if (bb != null && !double.IsNaN(la)) { double dy = la < bb[1] ? bb[1] - la : la > bb[3] ? la - bb[3] : 0, dx = lo < bb[0] ? bb[0] - lo : lo > bb[2] ? lo - bb[2] : 0; km = Math.Sqrt(Math.Pow(dy * 111, 2) + Math.Pow(dx * 111 * Math.Cos(la * Math.PI / 180), 2)); }
                Dictionary<string, object> h; have.TryGetValue(S(x, "source"), out h);
                outL.Add(new Dictionary<string, object> { { "source", S(x, "source") }, { "kind", S(x, "name") }, { "label", Label(S(x, "source"), S(x, "name")) }, { "count", L(x, "count") }, { "size", L(x, "size") }, { "updated", S(x, "updated") }, { "job", L(x, "job") },
                    { "km", double.IsNaN(km) ? null : (object)Math.Round(km) }, { "suggested", S(x, "name") == "county" && !double.IsNaN(km) && km <= 40 }, { "have", h != null }, { "haveJob", h != null ? L(h, "job") : 0 } });
            }
            return new Dictionary<string, object> { { "sources", outL }, { "state", state } };
        }
        static string Label(string source, string kind)
        {
            var p = source.Split('/'); string n = p.Length > 2 ? p[2] : source; n = n.Replace("city_of_", "").Replace("_county", "").Replace('_', ' ');
            n = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n);
            return kind == "county" ? n + " County" : kind == "state" ? "Whole state (" + p[1].ToUpperInvariant() + ")" : kind == "city" ? "City of " + n : n;
        }
        static readonly HashSet<string> busy = new HashSet<string>();
        public static void Download(IEnumerable<string> sources)
        {
            if (string.IsNullOrEmpty(Settings.Get("oaToken"))) throw new Exception("Paste your OpenAddresses key first.");
            var want = sources.Where(s => !string.IsNullOrEmpty(s)).ToList(); if (want.Count == 0) throw new Exception("Tick at least one area.");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (var s in want)
                {
                    lock (busy) { if (busy.Contains(s)) continue; busy.Add(s); }
                    try { Fetch(s); } catch (Exception ex) { Log.Write("Addresses: couldn't download " + s + ": " + ex.Message); Events.Publish(new Dictionary<string, object> { { "type", "addr" }, { "error", "Couldn't download " + s + ": " + ex.Message } }); }
                    finally { lock (busy) busy.Remove(s); State = ""; Detail = ""; Events.Publish(new Dictionary<string, object> { { "type", "addr" } }); }
                }
            });
        }
        static void Fetch(string source)
        {
            var x = OaList().FirstOrDefault(e => S(e, "source") == source); if (x == null) throw new Exception("OpenAddresses no longer lists it");
            string label = Label(source, S(x, "name")); State = "downloading"; Detail = label; Events.Publish(new Dictionary<string, object> { { "type", "addr" } });
            var gz = Get(OaBase + "/api/job/" + L(x, "job") + "/output/source.geojson.gz", true, 300000);
            Detail = label + ": indexing"; Events.Publish(new Dictionary<string, object> { { "type", "addr" } });
            var sb = new StringBuilder(); int n = 0; var ci = System.Globalization.CultureInfo.InvariantCulture; var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            using (var z = new System.IO.Compression.GZipStream(new MemoryStream(gz), System.IO.Compression.CompressionMode.Decompress)) using (var rd = new StreamReader(z, Encoding.UTF8))
            {
                string line;
                while ((line = rd.ReadLine()) != null)
                {
                    line = line.Trim().TrimEnd(','); if (!line.StartsWith("{") || line.Contains("\"FeatureCollection\"")) continue;
                    Dictionary<string, object> f; try { f = ser.DeserializeObject(line) as Dictionary<string, object>; } catch { continue; }
                    var g = f != null && f.ContainsKey("geometry") ? f["geometry"] as Dictionary<string, object> : null; var c = g != null && g.ContainsKey("coordinates") ? g["coordinates"] as object[] : null;
                    while (c != null && c.Length > 0 && c[0] is object[]) c = (object[])c[0];
                    var p = f != null && f.ContainsKey("properties") ? f["properties"] as Dictionary<string, object> : null; if (c == null || c.Length < 2 || p == null) continue;
                    string num = S(p, "number") ?? "", st = S(p, "street") ?? "", unit = S(p, "unit") ?? "";
                    string a = (num + " " + st + (unit.Length > 0 ? " #" + unit : "")).Trim(); if (a.Length == 0) continue;
                    sb.Append(Convert.ToDouble(c[1]).ToString("0.######", ci)).Append('\t').Append(Convert.ToDouble(c[0]).ToString("0.######", ci)).Append('\t').Append(Clean(a)).Append('\t').Append(Clean(S(p, "city") ?? "")).Append('\t').Append(Clean(S(p, "postcode") ?? "")).Append('\n'); n++;
                }
            }
            if (n == 0) throw new Exception("the file had no addresses");
            string id = "oa-" + source.Replace("/", "-"); Directory.CreateDirectory(Dir);
            File.WriteAllText(FileOf(id) + ".tmp", sb.ToString()); if (File.Exists(FileOf(id))) File.Delete(FileOf(id)); File.Move(FileOf(id) + ".tmp", FileOf(id));
            string lic = "";
            try
            {
                var def = Program.Json.DeserializeObject(Encoding.UTF8.GetString(Get("https://raw.githubusercontent.com/openaddresses/openaddresses/master/sources/" + source + ".json", false, 20000))) as Dictionary<string, object>;
                var layers = def != null && def.ContainsKey("layers") ? def["layers"] as Dictionary<string, object> : null; var al = layers != null && layers.ContainsKey("addresses") ? (layers["addresses"] as object[] ?? new object[0]).OfType<Dictionary<string, object>>().FirstOrDefault() : null;
                var li = al != null && al.ContainsKey("license") ? al["license"] : null;
                if (li is string) lic = (string)li; else if (li is Dictionary<string, object>) { var ld = (Dictionary<string, object>)li; lic = string.Join(" · ", new[] { S(ld, "text"), S(ld, "attribution"), S(ld, "url") }.Where(v => !string.IsNullOrEmpty(v))); }
            }
            catch { }
            Record(new Dictionary<string, object> { { "id", id }, { "name", label }, { "kind", "oa" }, { "source", source }, { "job", L(x, "job") }, { "count", n }, { "updated", Jobs.Now() }, { "oaUpdated", S(x, "updated") ?? "" }, { "added", Jobs.Now() },
                { "license", lic.Length > 0 ? lic : "See the source on github.com/openaddresses/openaddresses" }, { "bbox", Bbox(sb.ToString().Split('\n')) } });
            Log.Write("Addresses: saved " + label + " from OpenAddresses (" + n + " addresses, " + (gz.Length / 1048576.0).ToString("0.0") + " MB)");
        }
        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim(); }
        // Monthly: a newer OpenAddresses run for any county saved here is downloaded again.
        static void AutoUpdate()
        {
            if (Net.OfflineMode || string.IsNullOrEmpty(Settings.Get("oaToken"))) return;
            long last; long.TryParse(Settings.Get("addrChecked") ?? "0", out last); if (Jobs.Now() - last < 30L * 86400000) return;
            var mine = Sources().Where(x => S(x, "kind") == "oa").ToList(); if (mine.Count == 0) return;
            List<Dictionary<string, object>> list; try { list = OaList(); } catch { return; }
            Settings.Set("addrChecked", Jobs.Now().ToString());
            var newer = mine.Where(m => { var x = list.FirstOrDefault(e => S(e, "source") == S(m, "source")); return x != null && L(x, "job") != L(m, "job"); }).Select(m => S(m, "source")).ToList();
            if (newer.Count > 0) { Log.Write("Addresses: newer OpenAddresses files for " + string.Join(", ", newer)); Download(newer); }
        }
        // A copy that came over the links from the services host.
        public static void Adopt(string id, Dictionary<string, object> meta)
        {
            if (meta == null) return; var m = new Dictionary<string, object>(meta); m["id"] = id; m["fromHost"] = true;
            Record(m);
        }

        // ---- online lookups (Nominatim), when the operator asks: one at a time, at most one a second, remembered
        static readonly object nomGate = new object(); static DateTime nomLast = DateTime.MinValue;
        static readonly Dictionary<string, Dictionary<string, object>> nomCache = new Dictionary<string, Dictionary<string, object>>();
        public static Dictionary<string, object> Online(string q)
        {
            q = (q ?? "").Trim(); if (q.Length < 3) throw new Exception("Type more of the address.");
            if (Net.OfflineMode) throw new Exception("You're working offline.");
            string key = q.ToUpperInvariant(); lock (nomCache) { Dictionary<string, object> c; if (nomCache.TryGetValue(key, out c)) return c; }
            var pos = Station.Pos(); string vb = "";
            if (pos != null) { double la = Convert.ToDouble(pos["lat"]), lo = Convert.ToDouble(pos["lon"]); vb = "&viewbox=" + (lo - 1.5).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," + (la + 1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," + (lo + 1.5).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," + (la - 1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }
            string b = Settings.Get("nominatimBase"); if (string.IsNullOrEmpty(b)) b = "https://nominatim.openstreetmap.org";
            string url = b.TrimEnd('/') + "/search?format=jsonv2&addressdetails=1&limit=8&countrycodes=us&q=" + Uri.EscapeDataString(q) + vb;
            byte[] data;
            lock (nomGate)
            {
                var wait = 1100 - (DateTime.UtcNow - nomLast).TotalMilliseconds; if (wait > 0) Thread.Sleep((int)wait);
                try
                {
                    if (!Net.Online && Links.CanRelayNet) data = Links.NetGet(url, "application/json");
                    else { try { data = Get(url, false, 15000); } catch { if (!Links.CanRelayNet) throw; data = Links.NetGet(url, "application/json"); } }
                }
                finally { nomLast = DateTime.UtcNow; }
            }
            var arr = Program.Json.DeserializeObject(Encoding.UTF8.GetString(data)) as object[] ?? new object[0];
            var res = arr.OfType<Dictionary<string, object>>().Select(x =>
            {
                var ad = x.ContainsKey("address") ? x["address"] as Dictionary<string, object> : null;
                string a = ad != null ? ((S(ad, "house_number") ?? "") + " " + (S(ad, "road") ?? "")).Trim() : ""; if (a.Length == 0) a = (S(x, "display_name") ?? "").Split(',')[0];
                string city = ad != null ? S(ad, "city") ?? S(ad, "town") ?? S(ad, "village") ?? S(ad, "hamlet") ?? S(ad, "county") ?? "" : "";
                return new Dictionary<string, object> { { "a", a.ToUpperInvariant() }, { "city", city.ToUpperInvariant() }, { "zip", ad != null ? S(ad, "postcode") ?? "" : "" }, { "lat", Convert.ToDouble(S(x, "lat"), System.Globalization.CultureInfo.InvariantCulture) }, { "lon", Convert.ToDouble(S(x, "lon"), System.Globalization.CultureInfo.InvariantCulture) }, { "src", "online" }, { "full", S(x, "display_name") ?? "" } };
            }).ToList();
            var r = new Dictionary<string, object> { { "results", res }, { "found", res.Count }, { "online", true } };
            lock (nomCache) { nomCache[key] = r; if (nomCache.Count > 500) nomCache.Remove(nomCache.Keys.First()); }
            return r;
        }
        public static Dictionary<string, object> Status()
        {
            List<string> b; lock (busy) b = busy.ToList();
            return new Dictionary<string, object> { { "sources", Sources() }, { "total", recs == null ? -1 : recs.Count }, { "hasKey", !string.IsNullOrEmpty(Settings.Get("oaToken")) }, { "busy", b }, { "state", State }, { "detail", Detail }, { "position", Station.Pos() != null } };
        }
    }
    // ---------------------------------------------------------------- Windows service (3.11), for unattended stations
    // Installed from Configuration with one administrator prompt. It runs as the system account but uses this user's
    // CommsUnit folder (passed as --data), so settings, maps and files stay where they are and no password is needed.
    // Windows starts it at boot and restarts it if it stops. The CommsUnit shortcut opens a window onto it.
    class CuService : System.ServiceProcess.ServiceBase
    {
        readonly string[] args; Thread main;
        public static CuService Current;
        public CuService(string[] a) { Current = this; args = a; ServiceName = WinService.Name; CanStop = true; CanShutdown = true; AutoLog = false; }
        protected override void OnStart(string[] a) { main = new Thread(() => { try { Program.RunPublic(args); } catch (Exception ex) { Log.Write("Service: " + ex); } }) { IsBackground = true, Name = "service" }; main.Start(); }
        protected override void OnStop() { Log.Write("Service stopping"); try { Jobs.KillAll(); } catch { } try { File.Delete(Path.Combine(Program.AppDataDir, "instance.txt")); } catch { } }
        protected override void OnShutdown() { OnStop(); }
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
        // CommsUnit's windows: app-mode browser windows titled with CommsUnit (an ordinary browser window's title ends
        // with the browser's name, and is left alone).
        static List<IntPtr> Windows()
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

    // ---------------------------------------------------------------- Map screen saver (3.21): "CommsUnit Map.scr", a copy of
    // CommsUnit.exe that Windows runs as the screen saver. It shows the shared map full screen in a kiosk browser window and
    // ends at the first key, click or real mouse movement; with "On resume, display logon screen", Windows then asks for
    // the password. It reads from Share the map, so it's view-only.
    static class Saver
    {
        const string ScrName = "CommsUnit Map.scr";
        public static string ScrPath { get { return Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), ScrName); } }
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint a, uint u, IntPtr p, uint f);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetShortPathName(string l, StringBuilder s, uint n);
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint cb; public uint t; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput li);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        const string Desk = @"Control Panel\Desktop";

        // Started by Windows as the screen saver? (/s show, /p preview, /c settings; a .scr opened with nothing is settings)
        public static bool IsSaverStart(string[] args)
        {
            bool scr = Path.GetExtension(Assembly.GetExecutingAssembly().Location).Equals(".scr", StringComparison.OrdinalIgnoreCase);
            string a = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            return scr || a.StartsWith("/s") || a.StartsWith("/p") || a.StartsWith("/c") && a.Length <= 2 + 12 && !a.StartsWith("/c:\\");
        }
        public static int Run(string[] args)
        {
            string a = args.Length > 0 ? args[0].ToLowerInvariant() : "/c";
            if (a.StartsWith("/p")) return 0;   // the little preview in Windows' settings: nothing to draw there
            if (!a.StartsWith("/s"))
            {
                System.Windows.Forms.MessageBox.Show("This is CommsUnit's map screen saver.\n\nTurn it on, and choose when it starts, in CommsUnit: Configuration > Station > Share the map > Screen saver.", "CommsUnit Map", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information);
                return 0;
            }
            Show();
            return 0;
        }

        static void Show()
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            string url = null;
            if (MapShare.On)
            {
                string u = "http://127.0.0.1:" + MapShare.Port + "/";
                try { var rq = (HttpWebRequest)WebRequest.Create(u + "items.json?pin=" + MapShare.Pin); rq.Timeout = 3000; rq.Proxy = null; using (var rs = (HttpWebResponse)rq.GetResponse()) if ((int)rs.StatusCode == 200) url = u + "?pin=" + MapShare.Pin + "&saver=1"; } catch { }
            }
            Process browser = null; var before = MinWin.Windows();
            if (url != null)
            {
                string profile = Path.Combine(Program.AppDataDir, "SaverView");
                foreach (var exe in Ui.Browsers())
                {
                    if (!File.Exists(exe)) continue;
                    try
                    {
                        string kiosk = exe.EndsWith("msedge.exe", StringComparison.OrdinalIgnoreCase) ? "--kiosk \"" + url + "\" --edge-kiosk-type=fullscreen" : "--kiosk \"" + url + "\"";
                        browser = Process.Start(new ProcessStartInfo(exe, kiosk + " --user-data-dir=\"" + profile + "\" --no-first-run --no-default-browser-check --hide-crash-restore-bubble --disable-features=Translate,msEdgeSidebarV2 --disable-sync") { UseShellExecute = true });
                        break;
                    }
                    catch { }
                }
            }
            // Over every screen, a window that catches input: almost clear over the map, black on other screens (or on
            // all of them, with a note, when there's no map to show).
            var forms = new List<System.Windows.Forms.Form>();
            System.Windows.Forms.Label note = null;
            foreach (var sc in System.Windows.Forms.Screen.AllScreens)
            {
                var f = new System.Windows.Forms.Form { FormBorderStyle = System.Windows.Forms.FormBorderStyle.None, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Bounds = sc.Bounds, TopMost = true, ShowInTaskbar = false, BackColor = System.Drawing.Color.Black, Text = "CommsUnit Map" };
                if (sc.Primary && browser != null) f.Opacity = 0.01;
                if (sc.Primary && browser == null)
                {
                    note = new System.Windows.Forms.Label { AutoSize = true, ForeColor = System.Drawing.Color.FromArgb(120, 130, 140), Font = new System.Drawing.Font("Segoe UI", 16), Text = "CommsUnit Map\r\nThe map shows here when CommsUnit is running and Share the map is on." };
                    f.Controls.Add(note);
                }
                forms.Add(f);
            }
            System.Windows.Forms.Cursor.Hide();
            var start = System.Windows.Forms.Cursor.Position; var li = new LastInput { cb = 8 }; GetLastInputInfo(ref li); uint last = li.t;
            var began = DateTime.UtcNow; var rnd = new Random();
            var timer = new System.Windows.Forms.Timer { Interval = 150 };
            Action end = () => { timer.Stop(); foreach (var f in forms) try { f.Close(); } catch { } System.Windows.Forms.Application.ExitThread(); };
            int tick = 0;
            timer.Tick += (s, e) =>
            {
                tick++;
                if ((DateTime.UtcNow - began).TotalMilliseconds < 1500) { var l0 = new LastInput { cb = 8 }; GetLastInputInfo(ref l0); last = l0.t; start = System.Windows.Forms.Cursor.Position; return; }
                var p = System.Windows.Forms.Cursor.Position; var l = new LastInput { cb = 8 }; GetLastInputInfo(ref l);
                double moved = Math.Sqrt(Math.Pow(p.X - start.X, 2) + Math.Pow(p.Y - start.Y, 2));
                if (moved > 12 || (l.t != last && moved < 1)) { end(); return; }   // a real move, or a key or click (a nudge of the mouse alone doesn't count)
                last = l.t;
                if (tick % 7 == 0) foreach (var f in forms) { f.TopMost = true; f.BringToFront(); }   // stay over the kiosk window
                if (note != null && tick % 200 == 0) { var b = forms[0].ClientSize; note.Location = new System.Drawing.Point(rnd.Next(20, Math.Max(21, b.Width - note.Width - 20)), rnd.Next(20, Math.Max(21, b.Height - note.Height - 20))); }   // moves now and then (burn-in)
            };
            foreach (var f in forms) { f.KeyDown += (s, e) => end(); f.MouseDown += (s, e) => end(); f.Show(); }
            if (note != null) note.Location = new System.Drawing.Point(60, 60);
            timer.Start();
            System.Windows.Forms.Application.Run();
            // close the kiosk window politely, then make sure
            try { foreach (var h in MinWin.Windows().Except(before)) PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); } catch { }   // WM_CLOSE
            try { if (browser != null && !browser.HasExited && !browser.WaitForExit(2000)) browser.Kill(); } catch { }
        }

        // ---- the setting (in the person's own Windows settings, so not from the service)
        static Microsoft.Win32.RegistryKey Key(bool write) { return Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Desk, write); }
        static string Short(string p) { var sb = new StringBuilder(520); return GetShortPathName(p, sb, 520) > 0 ? sb.ToString() : p; }
        static bool IsOurs(string v) { if (string.IsNullOrEmpty(v)) return false; try { return string.Equals(Path.GetFullPath(v), Path.GetFullPath(ScrPath), StringComparison.OrdinalIgnoreCase) || string.Equals(v, Short(ScrPath), StringComparison.OrdinalIgnoreCase) || Path.GetFileName(v).Equals(ScrName, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(v).ToUpperInvariant().StartsWith("COMMSU~"); } catch { return false; } }
        public static Dictionary<string, object> Status()
        {
            var d = new Dictionary<string, object> { { "windows", Program.IsWindows && !Program.ServiceMode }, { "on", false }, { "minutes", 10 }, { "policy", false } };
            if (!Program.IsWindows || Program.ServiceMode) return d;
            try
            {
                using (var k = Key(false))
                {
                    string scr = k == null ? null : Convert.ToString(k.GetValue("SCRNSAVE.EXE"));
                    int secs; int.TryParse(k == null ? null : Convert.ToString(k.GetValue("ScreenSaveTimeOut")), out secs);
                    d["on"] = IsOurs(scr) && (k == null || Convert.ToString(k.GetValue("ScreenSaveActive")) != "0");
                    if (secs >= 60) d["minutes"] = secs / 60;
                    d["secure"] = k != null && Convert.ToString(k.GetValue("ScreenSaverIsSecure")) == "1";
                }
                using (var p = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Policies\Microsoft\Windows\Control Panel\Desktop")) d["policy"] = p != null && p.GetValue("SCRNSAVE.EXE") != null;
            }
            catch { }
            return d;
        }
        public static void Set(bool on, int minutes)
        {
            if (!Program.IsWindows) throw new Exception("The screen saver is for Windows.");
            if (Program.ServiceMode) throw new Exception("The screen saver is set for the person signed in. Open CommsUnit from its shortcut (not through the Windows service) to set it.");
            minutes = Math.Max(1, Math.Min(120, minutes));
            using (var k = Key(true))
            {
                if (k == null) throw new Exception("Couldn't open the Windows screen saver settings.");
                string cur = Convert.ToString(k.GetValue("SCRNSAVE.EXE"));
                if (on)
                {
                    if (!MapShare.On) throw new Exception("Turn on Share the map first: the screen saver shows the shared map.");
                    File.Copy(Assembly.GetExecutingAssembly().Location, ScrPath, true);
                    if (!IsOurs(cur))   // keep what was set before, to put back when it's turned off
                        Settings.Set("saverPrev", Program.Json.Serialize(new Dictionary<string, object> { { "scr", cur }, { "active", Convert.ToString(k.GetValue("ScreenSaveActive")) }, { "secure", Convert.ToString(k.GetValue("ScreenSaverIsSecure")) }, { "timeout", Convert.ToString(k.GetValue("ScreenSaveTimeOut")) } }));
                    k.SetValue("SCRNSAVE.EXE", Short(ScrPath));
                    k.SetValue("ScreenSaveActive", "1"); k.SetValue("ScreenSaverIsSecure", "1"); k.SetValue("ScreenSaveTimeOut", (minutes * 60).ToString());
                    SystemParametersInfo(15, (uint)(minutes * 60), IntPtr.Zero, 3);   // SPI_SETSCREENSAVETIMEOUT
                    SystemParametersInfo(0x77, 1, IntPtr.Zero, 3);                    // SPI_SETSCREENSAVESECURE
                    SystemParametersInfo(17, 1, IntPtr.Zero, 3);                      // SPI_SETSCREENSAVEACTIVE
                    Log.Write("Screen saver: the CommsUnit map after " + minutes + " min, then the Windows sign-in");
                }
                else
                {
                    if (!IsOurs(cur)) return;
                    Dictionary<string, object> prev = null; try { prev = Program.Json.DeserializeObject(Settings.Get("saverPrev") ?? "") as Dictionary<string, object>; } catch { }
                    Func<string, string> pv = n => prev != null && prev.ContainsKey(n) ? Convert.ToString(prev[n]) : "";
                    if (pv("scr").Length > 0) k.SetValue("SCRNSAVE.EXE", pv("scr")); else k.DeleteValue("SCRNSAVE.EXE", false);
                    string act = pv("scr").Length > 0 ? (pv("active").Length > 0 ? pv("active") : "1") : "0";
                    k.SetValue("ScreenSaveActive", act);
                    if (pv("secure").Length > 0) k.SetValue("ScreenSaverIsSecure", pv("secure"));
                    if (pv("timeout").Length > 0) k.SetValue("ScreenSaveTimeOut", pv("timeout"));
                    SystemParametersInfo(17, act == "1" ? 1u : 0u, IntPtr.Zero, 3);
                    Log.Write("Screen saver: turned off" + (pv("scr").Length > 0 ? "; put back " + Path.GetFileName(pv("scr")) : ""));
                }
            }
        }
        // After an update: the screen saver file is a copy of CommsUnit.exe, so bring it up to date.
        public static void Refresh()
        {
            if (!Program.IsWindows || Program.ServiceMode || !File.Exists(ScrPath)) return;
            try
            {
                bool on = (bool)Status()["on"];
                var a = FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).FileVersion; var b = FileVersionInfo.GetVersionInfo(ScrPath).FileVersion;
                if (on && a != b) { File.Copy(Assembly.GetExecutingAssembly().Location, ScrPath, true); Log.Write("Screen saver: updated to " + a); }
            }
            catch (Exception ex) { Log.Write("Screen saver: couldn't update it: " + ex.Message); }
        }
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
            try { EnumWindows((h, l) => { if (IsWindowVisible(h)) { var sb = new StringBuilder(64); GetClassName(h, sb, 64); if (sb.ToString() == "Chrome_WidgetWin_1") r.Add(h); } return true; }, IntPtr.Zero); } catch { }
            return r;
        }
        public static void MinimizeNew(HashSet<IntPtr> before, int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until)
            {
                Thread.Sleep(250);
                var now = Windows(); now.ExceptWith(before);
                if (now.Count > 0) { Thread.Sleep(400); foreach (var h in now) ShowWindow(h, 7); return; }   // 7: minimized, not activated
            }
        }
    }

    // ---------------------------------------------------------------- Updates (3.14): checks GitHub about once a day, or gets the
    // update from the services host over the links. Installing swaps the program file (Windows lets a running .exe be renamed),
    // keeps the old one for Roll back, and restarts on the same address so open windows reconnect by themselves.
    static class Updater
    {
        const string Latest = "https://api.github.com/repos/WA7JH/commsunit/releases/latest";
        public static string Dir { get { return Path.Combine(Program.AppDataDir, "updates"); } }
        public static string ZipPath { get { return Path.Combine(Dir, "CommsUnit-update.zip"); } }
        static string InfoPath { get { return Path.Combine(Dir, "update.json"); } }
        static string Staged { get { return Path.Combine(Dir, "staged"); } }
        static readonly object gate = new object();
        static Timer timer; static volatile bool busy; static string lastErr = "", detail = "";
        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }
        public static string CurrentText { get { return Current.ToString(3); } }
        public static bool AutoCheck { get { return Settings.Get("updCheck") != "false"; } }
        public static bool AutoInstall { get { return Settings.Get("updAuto") == "true"; } }
        static Version V(string s) { try { s = (s ?? "").Trim().TrimStart('v', 'V'); var v = new Version(s); return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); } catch { return null; } }
        static Version Cur3 { get { var c = Current; return new Version(c.Major, c.Minor, Math.Max(0, c.Build)); } }

        public static Dictionary<string, object> Info()
        {
            try { return File.Exists(InfoPath) ? Program.Json.DeserializeObject(File.ReadAllText(InfoPath)) as Dictionary<string, object> : null; } catch { return null; }
        }
        // The version waiting in the update file, whether or not it's newer than this one (the services host shares it either way).
        public static string ZipVersion { get { var i = Info(); return i != null && File.Exists(ZipPath) ? Convert.ToString(i["ver"]) : null; } }
        public static string Available
        {
            get { var z = ZipVersion; var v = V(z); return v != null && v > Cur3 ? z : null; }
        }

        public static void Init()
        {
            try { var exe = Assembly.GetExecutingAssembly().Location; if (File.Exists(exe + ".bad")) Clear(exe + ".bad"); } catch { }
            CleanUp();
            timer = new Timer(_ => Tick(), null, 120000, 3600000);
        }
        static void Tick()
        {
            try
            {
                long last; long.TryParse(Settings.Get("updLast") ?? "0", out last);
                if (AutoCheck && Jobs.Now() - last > 23L * 3600000) Check(false);
                if (AutoInstall && Available != null && !busy) { Log.Write("Updates: installing " + Available + " automatically"); Install(); }
            }
            catch (Exception ex) { Log.Write("Updates: " + ex.Message); }
        }

        static void Pub() { Events.Publish(new Dictionary<string, object> { { "type", "update" }, { "ts", Jobs.Now() } }); }
        static WebResponse Get(string url, int timeoutMs)
        {
            var rq = (HttpWebRequest)WebRequest.Create(url);
            rq.UserAgent = "CommsUnit/" + CurrentText + " (+https://github.com/WA7JH/commsunit)"; rq.Accept = url.Contains("api.github.com") ? "application/vnd.github+json" : "*/*";
            rq.Timeout = timeoutMs; rq.ReadWriteTimeout = timeoutMs; rq.AllowAutoRedirect = true;
            return rq.GetResponse();
        }

        // Ask GitHub for the latest release; download it when it's newer than this version.
        public static string Check(bool manual)
        {
            if (busy) return "Already checking.";
            busy = true; detail = "Checking for updates"; Pub();
            try
            {
                if (Net.OfflineMode) throw new Exception("working offline");
                string json; using (var r = Get(Settings.Get("updBase") ?? Latest, 20000)) using (var sr = new StreamReader(r.GetResponseStream())) json = sr.ReadToEnd();
                var rel = Program.Json.DeserializeObject(json) as Dictionary<string, object>;
                string tag = Convert.ToString(rel["tag_name"]); var ver = V(tag);
                Settings.Set("updLast", Jobs.Now().ToString()); lastErr = "";
                if (ver == null) throw new Exception("GitHub's latest release has no version number");
                Settings.Set("updLatest", ver.ToString(3));
                if (!(ver > Cur3)) { Log.Write("Updates: " + CurrentText + " is the latest"); return "CommsUnit " + CurrentText + " is the latest version."; }
                var i = Info(); if (i != null && Convert.ToString(i["ver"]) == ver.ToString(3) && File.Exists(ZipPath)) return "CommsUnit " + ver.ToString(3) + " is ready to install.";
                Dictionary<string, object> asset = null;
                foreach (var a in ((System.Collections.IEnumerable)rel["assets"]).OfType<Dictionary<string, object>>())
                    if (Convert.ToString(a["name"]).EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { asset = a; break; }
                if (asset == null) throw new Exception("the " + ver.ToString(3) + " release has no zip");
                detail = "Downloading CommsUnit " + ver.ToString(3); Pub();
                Directory.CreateDirectory(Dir); string tmp = ZipPath + ".part";
                using (var r = Get(Convert.ToString(asset["browser_download_url"]), 120000)) using (var o = File.Create(tmp)) r.GetResponseStream().CopyTo(o);
                object dg; string digest = asset.TryGetValue("digest", out dg) ? Convert.ToString(dg) : "";
                if (digest.StartsWith("sha256:"))
                {
                    string have; using (var h = System.Security.Cryptography.SHA256.Create()) using (var f = File.OpenRead(tmp)) have = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                    if (have != digest.Substring(7).ToLowerInvariant()) { File.Delete(tmp); throw new Exception("the download didn't match GitHub's checksum; it will try again later"); }
                }
                Adopt(tmp, "GitHub");
                return Available != null ? "CommsUnit " + Available + " is ready to install." : "Checked.";
            }
            catch (Exception ex) { lastErr = ex.Message; Log.Write("Updates: couldn't check: " + ex.Message); if (manual) throw new Exception("Couldn't check for updates: " + ex.Message); return null; }
            finally { busy = false; detail = ""; Pub(); }
        }

        // A downloaded (or copied) zip: unpack it, make sure it's CommsUnit and newer, and keep it ready.
        public static void Adopt(string zip, string from)
        {
            lock (gate)
            {
                string ver = Stage(zip);
                string notes = Notes(ver);
                if (Path.GetFullPath(zip) != Path.GetFullPath(ZipPath)) { if (File.Exists(ZipPath)) File.Delete(ZipPath); File.Move(zip, ZipPath); }
                File.WriteAllText(InfoPath, Program.Json.Serialize(new Dictionary<string, object> { { "ver", ver }, { "from", from }, { "notes", notes }, { "got", Jobs.Now() } }));
                var v = V(ver);
                Log.Write("Updates: CommsUnit " + ver + " from " + from + (v > Cur3 ? " is ready to install" : " saved (this station already has " + CurrentText + ")"));
            }
            Pub();
            if (AutoInstall && Available != null) ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(5000); try { Install(); } catch (Exception ex) { Log.Write("Updates: " + ex.Message); } });
        }
        static string Stage(string zip)
        {
            if (Directory.Exists(Staged)) Directory.Delete(Staged, true);
            Directory.CreateDirectory(Staged);
            using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
                foreach (var e in z.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name) || e.FullName.Contains("..")) continue;
                    using (var src = e.Open()) using (var o = File.Create(Path.Combine(Staged, e.Name))) src.CopyTo(o);   // flat: the release zip has no folders
                }
            string exe = Path.Combine(Staged, "CommsUnit.exe");
            if (!File.Exists(exe)) throw new Exception("the update has no CommsUnit.exe");
            var an = AssemblyName.GetAssemblyName(exe);
            if (an.Name != "CommsUnit") throw new Exception("the update isn't CommsUnit");
            return new Version(an.Version.Major, an.Version.Minor, Math.Max(0, an.Version.Build)).ToString(3);
        }
        static string Notes(string ver)
        {
            try
            {
                var lines = File.ReadAllLines(Path.Combine(Staged, "README - CommsUnit.txt")).ToList();
                int a = lines.IndexOf("What's new in " + ver); if (a < 0) return "";
                var o = new List<string>(); for (int i = a + 1; i < lines.Count && !lines[i].StartsWith("What's new in "); i++) o.Add(lines[i]);
                return string.Join("\n", o).Trim();
            }
            catch { return ""; }
        }

        public static Dictionary<string, object> Status()
        {
            var i = Info(); long last; long.TryParse(Settings.Get("updLast") ?? "0", out last);
            string exe = Assembly.GetExecutingAssembly().Location; string prev = null;
            try { if (File.Exists(exe + ".old")) { var an = AssemblyName.GetAssemblyName(exe + ".old"); prev = new Version(an.Version.Major, an.Version.Minor, Math.Max(0, an.Version.Build)).ToString(3); } } catch { }
            var x = Links.XferOf("update");
            return new Dictionary<string, object> {
                { "current", CurrentText }, { "available", Available }, { "notes", Available != null && i != null ? i["notes"] : "" }, { "from", Available != null && i != null ? i["from"] : "" },
                { "checking", busy }, { "detail", x != null && x.State == "copying" ? "Copying the update from " + x.From : detail }, { "last", last }, { "latest", Settings.Get("updLatest") ?? "" }, { "error", lastErr },
                { "autoCheck", AutoCheck }, { "autoInstall", AutoInstall }, { "previous", prev }, { "service", Program.ServiceMode } };
        }

        // ---- installing, rolling back and restarting
        // A file that may still be in use (the tray icon keeps running from the copy an earlier update set aside): delete it,
        // or if Windows won't, move it out of the way; it's cleaned up at the next start.
        static void Clear(string path)
        {
            if (!File.Exists(path)) return;
            try { File.Delete(path); }
            catch { File.Move(path, path + "-" + DateTime.UtcNow.Ticks + ".del"); }
        }
        static void CleanUp()
        {
            try { foreach (var f in Directory.GetFiles(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "CommsUnit.exe.*.del")) try { File.Delete(f); } catch { } } catch { }
            try { foreach (var f in Directory.GetFiles(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "CommsUnit.exe.old-*.del")) try { File.Delete(f); } catch { } } catch { }
        }
        public static void Install()
        {
            lock (gate)
            {
                var avail = Available; if (avail == null) throw new Exception("No update is waiting.");
                Stage(ZipPath);   // unpack again: the staged copy may be from an earlier check
                string exe = Assembly.GetExecutingAssembly().Location, dir = Path.GetDirectoryName(exe);
                try
                {
                    Clear(exe + ".old");
                    File.Move(exe, exe + ".old");
                }
                catch (Exception ex)
                {
                    // Windows refused the quick swap: finish it with a helper once CommsUnit has closed.
                    Log.Write("Updates: couldn't set " + Path.GetFileName(exe) + " aside (" + ex.Message + "); finishing the update after CommsUnit closes");
                    if (!Program.IsWindows) throw new Exception("Couldn't replace " + exe + ": " + ex.Message);
                    var copies = Directory.GetFiles(Staged).ToDictionary(f => f, f => Path.Combine(dir, Path.GetFileName(f)));
                    SwapLater(copies, exe, "Updating to CommsUnit " + avail); return;
                }
                try
                {
                    foreach (var f in Directory.GetFiles(Staged))
                    {
                        string name = Path.GetFileName(f), dest = Path.Combine(dir, name);
                        if (name == "CommsUnit.exe") File.Copy(f, exe, true); else try { File.Copy(f, dest, true); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(exe)) File.Delete(exe); File.Move(exe + ".old", exe); } catch { }
                    throw new Exception("Couldn't put the new version in " + dir + ": " + ex.Message);
                }
                Log.Write("Updates: installed CommsUnit " + avail + " (the previous version is kept as " + Path.GetFileName(exe) + ".old); restarting");
                Restart("Updating to CommsUnit " + avail);
            }
        }
        public static void Rollback()
        {
            lock (gate)
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                if (!File.Exists(exe + ".old")) throw new Exception("There's no previous version to go back to.");
                try
                {
                    Clear(exe + ".bad");
                    File.Move(exe, exe + ".bad"); File.Move(exe + ".old", exe);
                }
                catch (Exception ex)
                {
                    Log.Write("Updates: couldn't swap the versions (" + ex.Message + "); finishing after CommsUnit closes");
                    if (!Program.IsWindows) throw new Exception("Couldn't go back: " + ex.Message);
                    SwapLater(new Dictionary<string, string> { { exe + ".old", exe } }, null, "Going back to the previous version"); return;
                }
                Log.Write("Updates: went back to the previous version; restarting");
                Restart("Going back to the previous version");
            }
        }
        // The helper (Windows): a script that waits for this CommsUnit to close, keeps the current program as .old (when
        // backup is given), copies the files in, and starts CommsUnit again. If the copy fails, it starts the old one again
        // and says why in the log. It asks for administrator permission only when this account can't write the folder.
        static void SwapLater(Dictionary<string, string> copies, string backup, string why)
        {
            string exe = Assembly.GetExecutingAssembly().Location, dir = Path.GetDirectoryName(exe), log = Log.FilePath;
            int pid = Process.GetCurrentProcess().Id;
            bool canWrite = false;
            try { var t = Path.Combine(dir, "commsunit-write-test.tmp"); File.WriteAllText(t, "x"); File.Delete(t); canWrite = true; } catch { }
            try { File.WriteAllText(RestartFile, Program.Json.Serialize(new Dictionary<string, object> { { "port", Program.Port }, { "token", Program.Token }, { "ts", Jobs.Now() + 60000 } })); } catch { }
            string start = Program.ServiceMode ? "sc.exe start " + WinService.Name : "explorer.exe \"" + exe + "\"";   // explorer: started as the signed-in person, not as administrator
            var sb = new StringBuilder();
            sb.Append("@echo off\r\nset n=0\r\n:wait\r\ntasklist /FI \"PID eq " + pid + "\" 2>nul | find \" " + pid + " \" >nul\r\nif errorlevel 1 goto copy\r\nset /a n+=1\r\nif %n% GEQ 90 goto copy\r\nping -n 2 127.0.0.1 >nul\r\ngoto wait\r\n");
            sb.Append(":copy\r\nping -n 2 127.0.0.1 >nul\r\n");
            if (backup != null) sb.Append("copy /Y \"" + backup + "\" \"" + backup + ".old\" >nul\r\n");
            foreach (var kv in copies)
                sb.Append("copy /Y \"" + kv.Key + "\" \"" + kv.Value + "\" >nul || (echo %date% %time%  Updates: couldn't copy " + (Path.GetFileName(kv.Value) + " into " + dir).Replace("(", "^(").Replace(")", "^)").Replace("%", "%%") + "; starting the version you had >> \"" + log + "\" & goto start)\r\n");
            sb.Append("echo %date% %time%  Updates: " + why.Replace("%", "%%") + ": files copied >> \"" + log + "\"\r\n");
            sb.Append(":start\r\n" + start + "\r\n");
            string cmd = Path.Combine(Dir, "finish-update.cmd");
            Directory.CreateDirectory(Dir);
            File.WriteAllText(cmd, sb.ToString());
            var psi = new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            if (!canWrite && !Program.ServiceMode) { psi.UseShellExecute = true; psi.Verb = "runas"; Log.Write("Updates: " + dir + " needs administrator permission; Windows will ask"); }
            else psi.UseShellExecute = false;
            try { Process.Start(psi); }
            catch (Exception ex) { throw new Exception("Couldn't start the update helper" + (psi.Verb == "runas" ? " (administrator permission wasn't given)" : "") + ": " + ex.Message); }
            Events.Publish(new Dictionary<string, object> { { "type", "restarting" }, { "why", why }, { "ts", Jobs.Now() } });
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(1200);
                try { Jobs.KillAll(); } catch { }
                try { Tray.Hide(); } catch { }
                Log.Write("Closing so the update can finish: " + why);
                if (Program.ServiceMode && CuService.Current != null) { try { CuService.Current.Stop(); } catch { } Thread.Sleep(3000); }   // a clean stop: Windows doesn't restart the old version
                Environment.Exit(0);
            });
        }
        // Restart on the same address and token, so windows (and the tray icon) reconnect on their own. As a service,
        // Windows starts it again (the service's recovery setting, and a scheduled "sc start" as a backup).
        public static void Restart(string why)
        {
            try { File.WriteAllText(RestartFile, Program.Json.Serialize(new Dictionary<string, object> { { "port", Program.Port }, { "token", Program.Token }, { "ts", Jobs.Now() } })); } catch { }
            Events.Publish(new Dictionary<string, object> { { "type", "restarting" }, { "why", why }, { "ts", Jobs.Now() } });
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(1200);
                try { Jobs.KillAll(); } catch { }
                string exe = Assembly.GetExecutingAssembly().Location;
                try
                {
                    if (Program.ServiceMode)
                    {
                        if (Program.IsWindows) Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 9 127.0.0.1 >nul & sc.exe start " + WinService.Name) { UseShellExecute = false, CreateNoWindow = true });
                    }
                    else
                    {
                        var args = string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Where((a, k) => true).Select(a => a.Contains(" ") ? "\"" + a + "\"" : a));
                        args = System.Text.RegularExpressions.Regex.Replace(args, @"--(port|token) \S+", "").Trim();
                        if (Program.IsWindows) Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });   // ShellExecute: the new copy mustn't inherit this one's listening socket
                        else Process.Start(new ProcessStartInfo("mono", "\"" + exe + "\" " + args) { UseShellExecute = false });
                    }
                }
                catch (Exception ex) { Log.Write("Restart: " + ex.Message); }
                try { Tray.Hide(); } catch { }
                Log.Write("Restarting: " + why);
                Environment.Exit(Program.ServiceMode ? 1 : 0);   // a service ending this way is restarted by Windows
            });
        }
        public static string RestartFile { get { return Path.Combine(Program.AppDataDir, "restart.json"); } }
        // At start: just restarted? Take the same address and token back.
        public static bool TakeRestart(ref int port)
        {
            try
            {
                if (!File.Exists(RestartFile)) return false;
                var d = Program.Json.DeserializeObject(File.ReadAllText(RestartFile)) as Dictionary<string, object>; File.Delete(RestartFile);
                if (d == null || Jobs.Now() - Convert.ToInt64(d["ts"]) > 180000) return false;
                port = Convert.ToInt32(d["port"]); Program.Token = Convert.ToString(d["token"]);
                return true;
            }
            catch { return false; }
        }
    }

    // ---------------------------------------------------------------- tray icon for the Windows service (3.14)
    // A service can't show anything on the desktop, so a small helper runs in the signed-in person's session: an icon
    // in the tray that opens the window and shows how the service is doing. Closing it never stops the station.
    static class ServiceTray
    {
        public static void Run(bool openWindow)
        {
            bool mine; var mx = new Mutex(true, "Local\\CommsUnitTray", out mine);
            if (!mine) { if (openWindow) { var u = Url(); if (u != null) Ui.Launch(u); } return; }
            if (openWindow) { var u = Url(); if (u != null) Ui.Launch(u); }
            TaskbarId.Start();
            var ctx = new System.Windows.Forms.ApplicationContext();
            var icon = new System.Windows.Forms.NotifyIcon();
            try { icon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { icon.Icon = System.Drawing.SystemIcons.Application; }
            icon.Text = "CommsUnit (Windows service)";
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open CommsUnit", null, (s, e) => { var u = Url(); if (u != null) Ui.Launch(u); });
            menu.Items.Add("Show log file", null, (s, e) => { try { Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true }); } catch { } });
            var upd = new System.Windows.Forms.ToolStripMenuItem("Install the update") { Visible = false };
            upd.Click += (s, e) => { if (System.Windows.Forms.MessageBox.Show("Install " + upd.Tag + " now? CommsUnit restarts, which takes about 15 seconds. The TNC stops while it does.", "CommsUnit", System.Windows.Forms.MessageBoxButtons.OKCancel) == System.Windows.Forms.DialogResult.OK) Post("/api/update", "{\"action\":\"install\"}"); };
            menu.Items.Add(upd);
            menu.Items.Add("Restart the service", null, (s, e) => { if (System.Windows.Forms.MessageBox.Show("Restart the CommsUnit service? It takes about 15 seconds. The TNC stops while it does.", "CommsUnit", System.Windows.Forms.MessageBoxButtons.OKCancel) == System.Windows.Forms.DialogResult.OK) Post("/api/service", "{\"action\":\"restart\"}"); });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Hide this icon (the station keeps running)", null, (s, e) => ctx.ExitThread());
            icon.ContextMenuStrip = menu;
            icon.DoubleClick += (s, e) => { var u = Url(); if (u != null) Ui.Launch(u); };
            icon.Visible = true;
            var timer = new System.Windows.Forms.Timer { Interval = 5000 };
            string told = null;
            int gone = 0; bool relaunch = false;
            Action refresh = () =>
            {
                // The service removed itself: start CommsUnit as an ordinary program (it has its own tray icon), and go.
                if (File.Exists(WinService.RemovedFlag))
                {
                    bool answers = false; try { answers = GetJson("/api/ping") != null; } catch { }
                    if (!answers && ++gone >= 1)
                    {
                        try { File.Delete(WinService.RemovedFlag); } catch { }
                        Log.Write("The service was removed; starting CommsUnit as a program");
                        try { File.Delete(Path.Combine(Program.AppDataDir, "instance.txt")); } catch { }
                        try { Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "") { UseShellExecute = true }); } catch (Exception ex) { Log.Write("Couldn't start CommsUnit: " + ex.Message); }
                        ctx.ExitThread(); return;
                    }
                }
                try
                {
                    var st = GetJson("/api/service"); var up = GetJson("/api/update");
                    // The service is on another version (an update): start this icon again from the new program file.
                    if (up != null && Convert.ToString(up["current"]) != Updater.CurrentText && Convert.ToString(up["current"]).Length > 0) { relaunch = true; ctx.ExitThread(); return; }
                    string state = st == null ? "not answering" : Convert.ToString(st["state"]) == "running" ? "running" : Convert.ToString(st["state"]);
                    string av = up != null && up["available"] != null ? Convert.ToString(up["available"]) : null;
                    string tip = "CommsUnit service: " + state + (av != null ? ". Update " + av + " ready" : "");
                    icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                    upd.Visible = av != null; upd.Text = av != null ? "Install CommsUnit " + av : ""; upd.Tag = "CommsUnit " + av;
                    if (av != null && told != av) { told = av; try { icon.ShowBalloonTip(8000, "CommsUnit " + av + " is available", "Right-click this icon, or open CommsUnit, to install it.", System.Windows.Forms.ToolTipIcon.Info); } catch { } }
                }
                catch { }
            };
            timer.Tick += (s, e) => refresh();
            timer.Start(); refresh();
            Log.Write("Tray icon for the service is showing");
            System.Windows.Forms.Application.Run(ctx);
            timer.Stop(); icon.Visible = false; icon.Dispose(); mx.ReleaseMutex();
            if (relaunch) { Log.Write("Tray icon: the service was updated; starting the icon again from the new version"); try { Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--tray") { UseShellExecute = true }); } catch { } }
        }
        static string Url() { try { var u = File.ReadAllText(Path.Combine(Program.AppDataDir, "instance.txt")).Trim(); return u.Length > 0 ? u : null; } catch { return null; } }
        static Dictionary<string, object> GetJson(string path)
        {
            var u = Url(); if (u == null) return null; var uri = new Uri(u);
            using (var wc = new WebClient()) { return Program.Json.DeserializeObject(wc.DownloadString("http://127.0.0.1:" + uri.Port + path + uri.Query)) as Dictionary<string, object>; }
        }
        static void Post(string path, string body)
        {
            try { var u = Url(); if (u == null) return; var uri = new Uri(u); using (var wc = new WebClient()) { wc.Headers["Content-Type"] = "application/json"; wc.UploadString("http://127.0.0.1:" + uri.Port + path + uri.Query, body); } }
            catch (Exception ex) { System.Windows.Forms.MessageBox.Show("The service didn't answer: " + ex.Message, "CommsUnit"); }
        }
    }

    // ---------------------------------------------------------------- Share the map (3.16): a view-only map on the local network
    // A separate listener on all addresses (default port 8750) that serves only the map: a page, the map items as JSON,
    // map tiles and symbols. Nothing it serves can change anything or transmit. It needs its own PIN (not the app's key).
    // The CommsUnit Roku channel reads the same items and tiles.
    static class MapShare
    {
        static TcpListener listener; static readonly object gate = new object();
        public static string State = "off", Detail = "";
        public static bool On { get { return Settings.Get("shareOn") == "true"; } }
        public static int Port { get { int p; return int.TryParse(Settings.Get("sharePort"), out p) && p > 1024 && p < 65536 ? p : 8750; } }
        public static string Pin
        {
            get
            {
                var p = Settings.Get("sharePin");
                if (string.IsNullOrEmpty(p)) { p = NewPin(); Settings.Set("sharePin", p); }
                return p;
            }
        }
        static string NewPin() { var b = new byte[4]; using (var r = System.Security.Cryptography.RandomNumberGenerator.Create()) r.GetBytes(b); return (BitConverter.ToUInt32(b, 0) % 900000 + 100000).ToString(); }
        public static int MaxAgeMin { get { int m; return int.TryParse(Settings.Get("shareAge"), out m) && m >= 10 && m <= 1440 ? m : 120; } }

        public static void Init() { if (On) Start(); }
        public static void Start()
        {
            lock (gate)
            {
                Stop();
                try
                {
                    var l = new TcpListener(IPAddress.Any, Port); l.Start(); listener = l;
                    State = "on"; Detail = "";
                    new Thread(() => Accept(l)) { IsBackground = true, Name = "map-share" }.Start();
                    Log.Write("Map sharing: view-only map on port " + Port + " (" + string.Join(", ", Addresses()) + ")");
                }
                catch (Exception ex) { State = "error"; Detail = "port " + Port + " is in use or blocked: " + ex.Message; Log.Write("Map sharing: " + Detail); }
            }
        }
        public static void Stop() { lock (gate) { if (listener != null) { try { listener.Stop(); } catch { } listener = null; } State = "off"; } }
        // This computer's IPv4 addresses, best first for a local viewer: a real network adapter with a gateway (Ethernet,
        // Wi-Fi) on a private range; VPN and tunnel adapters and AMPRNet (44.x) addresses last.
        public static List<string> Addresses() { return Nics().Select(x => x.Key).ToList(); }
        public static List<KeyValuePair<string, string>> Nics()
        {
            var r = new List<Tuple<int, string, string>>();
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    var props = ni.GetIPProperties(); bool gw = false; try { gw = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)); } catch { }
                    string nm = (ni.Name + " " + ni.Description);
                    bool tunnel = ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Tunnel || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ppp
                        || System.Text.RegularExpressions.Regex.IsMatch(nm, @"VPN|Tailscale|ZeroTier|WireGuard|TAP-|OpenVPN|Hyper-V|vEthernet|VirtualBox|VMware|WSL|Loopback", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    bool wired = ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211;
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString(); if (ip.StartsWith("169.254.")) continue;
                        var o = ua.Address.GetAddressBytes(); bool priv = o[0] == 10 || (o[0] == 172 && o[1] >= 16 && o[1] < 32) || (o[0] == 192 && o[1] == 168);
                        int score = (tunnel ? 0 : 40) + (wired ? 20 : 0) + (gw ? 20 : 0) + (priv ? 10 : 0) - (o[0] == 44 ? 30 : 0);
                        r.Add(Tuple.Create(score, ip, ni.Name));
                    }
                }
            }
            catch { }
            return r.OrderByDescending(x => x.Item1).GroupBy(x => x.Item2).Select(g => new KeyValuePair<string, string>(g.Key, g.First().Item3)).ToList();
        }
        public static Dictionary<string, object> Status()
        {
            return new Dictionary<string, object> { { "on", On }, { "state", State }, { "detail", Detail }, { "port", Port }, { "pin", Pin }, { "age", MaxAgeMin }, { "saver", Saver.Status() },
                { "urls", Addresses().Select(a => "http://" + a + ":" + Port + "/").ToList() }, { "nics", Nics().Select(x => new Dictionary<string, object> { { "ip", x.Key }, { "name", x.Value } }).ToList() }, { "rokuHost", Settings.Get("rokuHost") ?? "" }, { "defaults", Defaults() }, { "roku", Settings.Get("rokuIp") ?? "" }, { "windows", Program.IsWindows } };
        }
        public static void Configure(Dictionary<string, object> b)
        {
            Func<string, string> S = k => { object v; return b.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null; };
            if (S("port") != null) { int p; if (int.TryParse(S("port"), out p) && p > 1024 && p < 65536) Settings.Set("sharePort", p.ToString()); else throw new Exception("Use a port from 1025 to 65535."); }
            if (S("age") != null) Settings.Set("shareAge", S("age"));
            object dv; if (b.TryGetValue("defaults", out dv) && dv is Dictionary<string, object>) Settings.Set("shareDefaults", Program.Json.Serialize(dv));
            if (S("newPin") == "True" || S("newPin") == "true") { Settings.Set("sharePin", NewPin()); Log.Write("Map sharing: new PIN; viewers need the new one"); }
            if (S("on") != null) Settings.Set("shareOn", S("on") == "True" || S("on") == "true" ? "true" : "false");
            if (On) Start(); else { Stop(); Log.Write("Map sharing: off"); }
        }
        // Windows Firewall: allow the port on private networks only (one administrator prompt; none as the service).
        public static void AllowFirewall()
        {
            if (!Program.IsWindows) throw new Exception("Only on Windows.");
            string args = "advfirewall firewall add rule name=\"CommsUnit map sharing\" dir=in action=allow protocol=TCP localport=" + Port + " profile=private,domain";
            var psi = new ProcessStartInfo("netsh.exe", "advfirewall firewall delete rule name=\"CommsUnit map sharing\"") { CreateNoWindow = true, UseShellExecute = false };
            try { if (Program.ServiceMode) Process.Start(psi).WaitForExit(10000); } catch { }
            psi = new ProcessStartInfo("netsh.exe", args) { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            if (Program.ServiceMode) psi.UseShellExecute = false; else { psi.UseShellExecute = true; psi.Verb = "runas"; }
            var p = Process.Start(psi); p.WaitForExit(30000);
            Log.Write("Map sharing: Windows Firewall allows port " + Port + " on private networks");
        }

        // ---- serving
        static void Accept(TcpListener l)
        {
            while (true)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); } catch { if (listener != l) return; Thread.Sleep(200); continue; }
                ThreadPool.QueueUserWorkItem(_ => { try { using (c) Handle(c); } catch { } });
            }
        }
        static void Handle(TcpClient c)
        {
            c.ReceiveTimeout = 10000; c.SendTimeout = 30000;
            var s = c.GetStream();
            // read the request head (GET only; no body)
            var head = new StringBuilder(); int prev = -1, cur, n = 0; var last4 = new Queue<int>();
            while ((cur = s.ReadByte()) >= 0 && n++ < 8192)
            {
                head.Append((char)cur);
                if (head.Length >= 4 && head.ToString(head.Length - 4, 4) == "\r\n\r\n") break;
                prev = cur;
            }
            var lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length < 2) return;
            if (first[0] != "GET" && first[0] != "HEAD") { HttpServer.Send(s, 405, "text/plain", Encoding.ASCII.GetBytes("view-only")); return; }
            string target = first[1], path = target, query = "";
            int qi = target.IndexOf('?'); if (qi >= 0) { path = target.Substring(0, qi); query = target.Substring(qi + 1); }
            var q = new Dictionary<string, string>();
            foreach (var kv in query.Split('&')) { int e = kv.IndexOf('='); if (e > 0) q[Uri.UnescapeDataString(kv.Substring(0, e))] = Uri.UnescapeDataString(kv.Substring(e + 1).Replace('+', ' ')); }
            string cookiePin = null;
            foreach (var h in lines.Skip(1))
                if (h.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
                    foreach (var part in h.Substring(7).Split(';')) { var p = part.Trim(); if (p.StartsWith("cupin=")) cookiePin = p.Substring(6); }
            string given; q.TryGetValue("pin", out given);
            bool ok = (given ?? cookiePin) == Pin;
            string setCookie = given != null && ok ? "Set-Cookie: cupin=" + Pin + "; HttpOnly; SameSite=Strict; Path=/; Max-Age=31536000\r\n" : "";
            if (path == "/leaflet.js") { HttpServer.Send(s, 200, "text/javascript; charset=utf-8", HttpServer.Resource("leaflet.js")); return; }
            if (path == "/leaflet.css") { HttpServer.Send(s, 200, "text/css; charset=utf-8", HttpServer.Resource("leaflet.css")); return; }
            // CommsUnit's own map drawing code and its animations, so the shared map looks and moves like the app's
            if (path == "/mapdraw.js") { HttpServer.Send(s, 200, "text/javascript; charset=utf-8", HttpServer.Resource("mapdraw.js")); return; }
            if (path == "/mapdraw.css") { HttpServer.Send(s, 200, "text/css; charset=utf-8", HttpServer.Resource("mapdraw.css")); return; }
            if (path == "/sym0.png" || path == "/sym1.png" || path == "/sym2.png" || path == "/icon.png") { HttpServer.Send(s, 200, "image/png", HttpServer.Resource(path.Substring(1)), "Cache-Control: max-age=86400\r\n"); return; }
            if (!ok)
            {
                if (path == "/" || path == "/map") { HttpServer.Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(PinPage(given != null))); return; }
                HttpServer.Send(s, 403, "text/plain", Encoding.ASCII.GetBytes("PIN needed")); return;
            }
            if (path == "/" || path == "/map") { HttpServer.Send(s, 200, "text/html; charset=utf-8", HttpServer.Resource("share.html"), setCookie); return; }
            if (path == "/items.json") { HttpServer.Send(s, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Program.Json.Serialize(Items()))); return; }
            if (path.StartsWith("/tile/") && q.ContainsKey("dark") && q["dark"] == "1") { DarkTile(path, s); return; }
            if (path.StartsWith("/tile/")) { Tiles.Serve(path, s); return; }
            if (path.StartsWith("/symbol/")) { Symbol(path, s); return; }
            if (path.StartsWith("/icon/") && path.EndsWith(".png")) { var ib = MapIcons.Get(path.Substring(6, path.Length - 10)); if (ib != null) { HttpServer.Send(s, 200, "image/png", ib, "Cache-Control: max-age=86400\r\n"); return; } }
            HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("not here"));
        }
        // The dark map, for screens that can't recolor it themselves (the Roku): the same look as CommsUnit's dark map
        // (invert, turn the colors back, a little darker, softer and less saturated), made here from the saved tiles.
        static readonly Dictionary<string, byte[]> darkCache = new Dictionary<string, byte[]>(); static readonly Queue<string> darkOrder = new Queue<string>();
        static System.Drawing.Imaging.ColorMatrix darkMatrix;
        static System.Drawing.Imaging.ColorMatrix DarkMatrix()
        {
            if (darkMatrix != null) return darkMatrix;
            Func<double[,], double[], double[,], double[], Tuple<double[,], double[]>> then = (A1, o1, A2, o2) =>   // apply 1, then 2
            {
                var A = new double[3, 3]; var o = new double[3];
                for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) A[i, j] += A2[i, k] * A1[k, j]; o[i] = o2[i]; for (int k = 0; k < 3; k++) o[i] += A2[i, k] * o1[k]; }
                return Tuple.Create(A, o);
            };
            Func<double, double[,]> diag = d => new double[,] { { d, 0, 0 }, { 0, d, 0 }, { 0, 0, d } };
            double c = Math.Cos(Math.PI), sn = Math.Sin(Math.PI), sat = 0.7;
            var hue = new double[,] { { 0.213 + c * 0.787 - sn * 0.213, 0.715 - c * 0.715 - sn * 0.715, 0.072 - c * 0.072 + sn * 0.928 },
                                      { 0.213 - c * 0.213 + sn * 0.143, 0.715 + c * 0.285 + sn * 0.140, 0.072 - c * 0.072 - sn * 0.283 },
                                      { 0.213 - c * 0.213 - sn * 0.787, 0.715 - c * 0.715 + sn * 0.715, 0.072 + c * 0.928 + sn * 0.072 } };
            var satm = new double[,] { { 0.213 + 0.787 * sat, 0.715 - 0.715 * sat, 0.072 - 0.072 * sat }, { 0.213 - 0.213 * sat, 0.715 + 0.285 * sat, 0.072 - 0.072 * sat }, { 0.213 - 0.213 * sat, 0.715 - 0.715 * sat, 0.072 + 0.928 * sat } };
            var z = new double[3];
            var t = then(diag(-1), new double[] { 1, 1, 1 }, hue, z);                       // invert(1) hue-rotate(180deg)
            t = then(t.Item1, t.Item2, diag(0.92), z);                                       // brightness(.92)
            t = then(t.Item1, t.Item2, diag(0.88), new double[] { 0.06, 0.06, 0.06 });       // contrast(.88)
            t = then(t.Item1, t.Item2, satm, z);                                             // saturate(.7)
            var m = new float[5][]; for (int i = 0; i < 5; i++) m[i] = new float[5];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) m[i][j] = (float)t.Item1[j, i];
            for (int j = 0; j < 3; j++) m[4][j] = (float)t.Item2[j];
            m[3][3] = 1;
            return darkMatrix = new System.Drawing.Imaging.ColorMatrix(m);
        }
        static void DarkTile(string path, Stream s)
        {
            var mt = System.Text.RegularExpressions.Regex.Match(path, @"^/tile/(\d+)/(\d+)/(\d+)\.png$");
            if (!mt.Success) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
            byte[] png; lock (darkCache) darkCache.TryGetValue(path, out png);
            if (png == null)
            {
                var src = Tiles.Get(int.Parse(mt.Groups[1].Value), long.Parse(mt.Groups[2].Value), long.Parse(mt.Groups[3].Value));
                if (src == null) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
                using (var im = new System.Drawing.Bitmap(new MemoryStream(src)))
                using (var bmp = new System.Drawing.Bitmap(im.Width, im.Height))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                using (var ia = new System.Drawing.Imaging.ImageAttributes())
                {
                    ia.SetColorMatrix(DarkMatrix());
                    g.DrawImage(im, new System.Drawing.Rectangle(0, 0, im.Width, im.Height), 0, 0, im.Width, im.Height, System.Drawing.GraphicsUnit.Pixel, ia);
                    using (var ms = new MemoryStream()) { bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); png = ms.ToArray(); }
                }
                lock (darkCache) { if (!darkCache.ContainsKey(path)) { darkCache[path] = png; darkOrder.Enqueue(path); while (darkOrder.Count > 600) darkCache.Remove(darkOrder.Dequeue()); } }
            }
            HttpServer.Send(s, 200, "image/png", png, "Cache-Control: max-age=3600\r\n");
        }
        // What new screens show at first (each screen then keeps its own choices).
        public static Dictionary<string, object> Defaults()
        {
            Dictionary<string, object> d = null;
            try { d = Program.Json.DeserializeObject(Settings.Get("shareDefaults") ?? "") as Dictionary<string, object>; } catch { }
            var r = new Dictionary<string, object> { { "dark", true }, { "labels", true }, { "s", true }, { "o", true }, { "a", true }, { "v", true }, { "n", true }, { "shapes", true }, { "anim", true } };
            if (d != null) foreach (var k in r.Keys.ToList()) { object v; if (d.TryGetValue(k, out v) && v is bool) r[k] = v; }
            return r;
        }

        static string PinPage(bool wrong)
        {
            return "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>CommsUnit map</title><style>body{font:16px system-ui,sans-serif;background:#141b21;color:#e7edf1;display:flex;align-items:center;justify-content:center;height:100vh;margin:0}form{background:#1d262d;padding:28px;border-radius:10px;border:1px solid #2c3840;text-align:center}input{font-size:24px;width:7em;text-align:center;letter-spacing:4px;padding:8px;border-radius:6px;border:1px solid #445;background:#0f1418;color:#fff}button{font-size:16px;margin-top:14px;padding:9px 22px;border:0;border-radius:6px;background:#f0b03c;color:#111;font-weight:600}p{color:#9fb0ba;font-size:14px}.bad{color:#ff7a7a}</style></head><body><form method=\"get\" action=\"/\"><h2 style=\"margin:0 0 6px\">CommsUnit map</h2><p>View-only. Enter the map PIN from the station's Configuration.</p>" + (wrong ? "<p class=\"bad\">That PIN isn't right.</p>" : "") + "<input name=\"pin\" inputmode=\"numeric\" autocomplete=\"off\" autofocus aria-label=\"Map PIN\"><br><button>Show the map</button></form></body></html>";
        }
        // One APRS symbol as its own 48 px PNG (for the Roku channel, which can't crop a sprite sheet).
        static readonly Dictionary<string, byte[]> symCache = new Dictionary<string, byte[]>();
        static void Symbol(string path, Stream s)
        {
            // /symbol/<table hex>/<code hex>.png
            var m = System.Text.RegularExpressions.Regex.Match(path, @"^/symbol/([0-9a-f]{2})/([0-9a-f]{2})\.png$");
            if (!m.Success) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
            int t = Convert.ToInt32(m.Groups[1].Value, 16), code = Convert.ToInt32(m.Groups[2].Value, 16) - 33;
            if (code < 0 || code >= 94) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
            string key = path; byte[] png;
            lock (symCache) symCache.TryGetValue(key, out png);
            if (png == null)
            {
                Func<string, System.Drawing.Bitmap> sheet = name => new System.Drawing.Bitmap(new MemoryStream(HttpServer.Resource(name)));
                using (var sh = sheet(t == '/' ? "sym0.png" : "sym1.png"))
                using (var bmp = new System.Drawing.Bitmap(48, 48))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    int cw = sh.Width / 16, ch = sh.Height / 6;
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(sh, new System.Drawing.Rectangle(0, 0, 48, 48), new System.Drawing.Rectangle((code % 16) * cw, (code / 16) * ch, cw, ch), System.Drawing.GraphicsUnit.Pixel);
                    if (t != '/' && t != '\\' && t - 33 >= 0 && t - 33 < 94)
                        using (var ov = sheet("sym2.png")) { int o = t - 33; g.DrawImage(ov, new System.Drawing.Rectangle(0, 0, 48, 48), new System.Drawing.Rectangle((o % 16) * cw, (o / 16) * ch, cw, ch), System.Drawing.GraphicsUnit.Pixel); }
                    using (var ms = new MemoryStream()) { bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); png = ms.ToArray(); }
                }
                lock (symCache) symCache[key] = png;
            }
            HttpServer.Send(s, 200, "image/png", png, "Cache-Control: max-age=86400\r\n");
        }

        // ---- what's on the map: stations and objects heard (radio, internet, linked stations), your objects, aircraft, ships
        public static Dictionary<string, object> Items() { return Items(false); }
        public static Dictionary<string, object> Items(bool fences)
        {
            long now = Jobs.Now(), cut = now - (fences ? 30 : MaxAgeMin) * 60000L;   // geofences look at the last 30 minutes
            var byKey = new Dictionary<string, KeyValuePair<long, string>>();
            foreach (var kv in IsCache.Snapshot().Concat(RfCache.Snapshot()))
            {
                if (kv.Value.Key < cut) continue;
                KeyValuePair<long, string> have;
                if (!byKey.TryGetValue(kv.Key, out have) || have.Key < kv.Value.Key) byKey[kv.Key] = kv.Value;
            }
            var items = new List<Dictionary<string, object>>();
            var killed = new HashSet<string>();
            foreach (var kv in byKey)
            {
                var p = Aprs.Parse(kv.Value.Value); if (p == null || p.Lat == null) continue;
                if (p.Kill) { killed.Add(kv.Key); continue; }
                items.Add(p.ToItem(kv.Key, kv.Value.Key));
            }
            foreach (var o in ObjectBeacons.List())
            {
                object v; if (o.TryGetValue("paused", out v) && Convert.ToString(v) == "1") continue;
                string name = Convert.ToString(o.ContainsKey("name") ? o["name"] : ""), sym = Convert.ToString(o.ContainsKey("sym") ? o["sym"] : "/r");
                double la, lo; if (!double.TryParse(Convert.ToString(o["lat"], System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out la) || !double.TryParse(Convert.ToString(o["lon"], System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lo)) continue;
                string key = "obj:" + name.Trim(); items.RemoveAll(x => (string)x["id"] == key);
                var line = "ME>APDW18:;" + name.PadRight(9).Substring(0, 9) + "*000000z" + ObjectBeacons.Position(o) + Convert.ToString(o.ContainsKey("comment") ? o["comment"] : "");
                var p = Aprs.Parse(line);
                if (p != null && p.Lat != null) { var it = p.ToItem(key, now); it["own"] = true; items.Add(it); }
            }
            foreach (var a in Adsb.Snapshot())
            {
                if (double.IsNaN(a.Lat) || (DateTime.UtcNow - a.PosTime).TotalSeconds > 90) continue;
                items.Add(new Dictionary<string, object> { { "id", "ac:" + a.Hex }, { "k", "a" }, { "name", string.IsNullOrEmpty(a.Call) ? a.Hex.ToUpperInvariant() : a.Call.Trim() },
                    { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) }, { "crs", a.Track }, { "spd", a.Speed < 0 ? -1 : (int)Math.Round(a.Speed * 1.852) }, { "alt", a.Alt == int.MinValue ? (object)null : a.Alt },
                    { "st", "/" }, { "sc", a.Cat == "A7" ? "X" : "^" }, { "emerg", !string.IsNullOrEmpty(a.Emerg) && a.Emerg != "none" }, { "ts", now }, { "icon", Adsb.IconName(a) }, { "rot", a.Track < 0 ? 0 : a.Track }, { "e", a.Ev } });
                if (!fences) MapIcons.AircraftLights(items[items.Count - 1], a.Ev);
            }
            foreach (var v in Ais.Snapshot())
            {
                if (double.IsNaN(v.Lat) || (DateTime.UtcNow - v.Seen).TotalMinutes > 20) continue;
                items.Add(new Dictionary<string, object> { { "id", "ship:" + v.Mmsi }, { "k", "v" }, { "name", string.IsNullOrEmpty(v.Name) ? v.Mmsi : v.Name.Trim() },
                    { "lat", Math.Round(v.Lat, 5) }, { "lon", Math.Round(v.Lon, 5) }, { "crs", v.Cog < 0 ? (v.Heading >= 0 && v.Heading < 360 ? v.Heading : -1) : (int)v.Cog }, { "spd", v.Sog < 0 ? -1 : (int)Math.Round(v.Sog * 1.852) },
                    { "st", "/" }, { "sc", "s" }, { "ts", now }, { "icon", "ship-" + MapIcons.ShipKind(v) }, { "rot", v.Heading >= 0 && v.Heading < 360 ? v.Heading : v.Cog >= 0 ? (int)v.Cog : 0 }, { "e", v.Ev } });
                if (!fences && v.Status != 5) { var nv = "shnv-" + MapIcons.ShipKind(v) + (v.Sog > 0.5 && v.Status != 1 ? "-way" : "-still"); if (MapIcons.Has(nv)) items[items.Count - 1]["ov"] = new List<object> { nv }; }
            }
            if (!fences)
                foreach (var a in Ais.AtonEvs())
                {
                    var ll = a["ll"] as Dictionary<string, object>; object ch = null; if (ll != null) ll.TryGetValue("char", out ch);
                    int at = Convert.ToInt32(a["atype"]); bool virt = Convert.ToBoolean(a["virt"]);
                    string lc = virt ? null : !string.IsNullOrEmpty(Convert.ToString(ch)) ? Convert.ToString(ch) : Lights.Default(at);
                    var it = new Dictionary<string, object> { { "id", "aton:" + a["mmsi"] }, { "k", "n" }, { "name", Convert.ToString(a["name"]).Trim().Length > 0 ? Convert.ToString(a["name"]).Trim() : "Aid " + a["mmsi"] },
                        { "lat", a["lat"] }, { "lon", a["lon"] }, { "ts", now }, { "icon", "aton-" + (at >= 0 && at < 32 ? at : 0) + (virt ? "-v" : "") }, { "e", a } };
                    var lamp = Lights.Char(lc); if (lamp != null) it["lamp"] = lamp;   // the Roku flashes it in this pattern
                    items.Add(it);
                }
            var me = Station.Pos();
            return new Dictionary<string, object> { { "ts", now }, { "name", Links.MyName ?? "" }, { "call", Station.Call() ?? "" },
                { "home", me == null ? null : new Dictionary<string, object> { { "lat", me["lat"] }, { "lon", me["lon"] } } }, { "items", items }, { "defaults", Defaults() } };
        }

        // ---- the Roku channel: the channel's files with this station's address and PIN, as the zip Roku installs
        static readonly string[] RokuFiles = { "manifest", "source/main.brs", "components/MapScene.xml", "components/MapScene.brs", "components/Fetch.xml", "components/Fetch.brs", "images/icon_hd.png", "images/icon_fhd.png", "images/splash_fhd.png" };
        public static string AddressFor(string rokuIp)
        {
            var pick = Settings.Get("rokuHost"); if (!string.IsNullOrEmpty(pick)) return pick;   // chosen in Configuration
            var all = Addresses(); if (all.Count == 0) return "127.0.0.1";
            if (!string.IsNullOrEmpty(rokuIp)) { var pre = string.Join(".", rokuIp.Split('.').Take(3)) + "."; var same = all.FirstOrDefault(a => a.StartsWith(pre)); if (same != null) return same; }
            return all[0];
        }
        public static byte[] RokuZip(string rokuIp)
        {
            var me = Station.Pos();
            var cfg = new Dictionary<string, object> { { "host", AddressFor(rokuIp) }, { "port", Port }, { "pin", Pin }, { "defaults", Defaults() } };
            if (me != null) { cfg["lat"] = me["lat"]; cfg["lon"] = me["lon"]; }
            using (var ms = new MemoryStream())
            {
                using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                {
                    foreach (var f in RokuFiles) { var e = z.CreateEntry(f); using (var o = e.Open()) { var b = HttpServer.Resource("roku/" + f); o.Write(b, 0, b.Length); } }
                    var c = z.CreateEntry("config.json"); using (var o = c.Open()) { var b = Encoding.UTF8.GetBytes(Program.Json.Serialize(cfg)); o.Write(b, 0, b.Length); }
                }
                return ms.ToArray();
            }
        }
        // Install it on a Roku in developer mode: its installer page takes the zip (user rokudev, the developer password).
        public static string InstallRoku(string ip, string password)
        {
            if (string.IsNullOrWhiteSpace(ip)) throw new Exception("Type the Roku's IP address (Settings > Network > About on the Roku).");
            if (!On) throw new Exception("Turn on Share the map first: the Roku reads the map from it.");
            ip = ip.Trim(); Settings.Set("rokuIp", ip);
            Log.Write("Roku: installing CommsUnit Map on " + ip + "; it will read the map from " + AddressFor(ip) + ":" + Port);
            var zip = RokuZip(ip); string boundary = "----CommsUnit" + DateTime.UtcNow.Ticks.ToString("x");
            var body = new MemoryStream();
            Action<string> w = t => { var b = Encoding.UTF8.GetBytes(t); body.Write(b, 0, b.Length); };
            w("--" + boundary + "\r\nContent-Disposition: form-data; name=\"mysubmit\"\r\n\r\nInstall\r\n");
            w("--" + boundary + "\r\nContent-Disposition: form-data; name=\"archive\"; filename=\"commsunit-map.zip\"\r\nContent-Type: application/zip\r\n\r\n"); body.Write(zip, 0, zip.Length); w("\r\n--" + boundary + "--\r\n");
            var rq = (HttpWebRequest)WebRequest.Create("http://" + ip + "/plugin_install");
            rq.Method = "POST"; rq.ContentType = "multipart/form-data; boundary=" + boundary; rq.Timeout = 60000;
            rq.Credentials = new NetworkCredential("rokudev", password ?? ""); rq.PreAuthenticate = false; rq.AllowWriteStreamBuffering = true;
            var data = body.ToArray(); rq.ContentLength = data.Length;
            try
            {
                using (var o = rq.GetRequestStream()) o.Write(data, 0, data.Length);
                using (var r = (HttpWebResponse)rq.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream()))
                {
                    var page = sr.ReadToEnd();
                    if (page.Contains("Install Success") || page.Contains("Identical to previous version")) { Log.Write("Roku: CommsUnit Map installed on " + ip); return "Installed on the Roku. It reads the map from " + AddressFor(ip) + ":" + Port + ", opens now, and stays on the Roku's home screen."; }
                    var m = System.Text.RegularExpressions.Regex.Match(page, @"<font color=""red"">([^<]+)</font>");
                    throw new Exception(m.Success ? m.Groups[1].Value : "the Roku didn't say it installed");
                }
            }
            catch (WebException ex)
            {
                var hr = ex.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.Unauthorized) throw new Exception("The Roku refused the developer password.");
                throw new Exception("Couldn't reach the Roku's installer at " + ip + ". Is developer mode on? (" + ex.Message + ")");
            }
        }
    }


    // CommsUnit's own map icons as pictures (made from the page's own drawing code by tools/make_icons.py), for the
    // shared map and the Roku channel, which can't draw the page's icons themselves.
    // A light's flashing pattern from its published characteristic ("Fl G 4s", "Fl (2+1) R 6s", "VQ (6) + LFl W 10s",
    // "Mo (A) W 8s"): on and off times with colors, as the page's lightChar works it out. For the Roku, which can't run it.
    static class Lights
    {
        static readonly Dictionary<string, string> Col = new Dictionary<string, string> { { "W", "#FFF6D8" }, { "R", "#FF3B3B" }, { "G", "#2BDC5A" }, { "Y", "#FFD84A" }, { "Bu", "#4DA3FF" } };
        // The standard light for an AIS aid type (when the Light List doesn't have it), as the page's atonStyle.
        public static string Default(int t)
        {
            if (t == 24 || t == 13) return "Fl G 4s"; if (t == 25 || t == 14) return "Fl R 4s";
            if (t == 26 || t == 15) return "Fl (2+1) G 6s"; if (t == 27 || t == 16) return "Fl (2+1) R 6s";
            if (t == 20 || t == 9) return "VQ W"; if (t == 21 || t == 10) return "VQ (3) W 5s"; if (t == 22 || t == 11) return "VQ (6) + LFl W 10s"; if (t == 23 || t == 12) return "VQ (9) W 10s";
            if (t == 28 || t == 17) return "Fl (2) W 5s"; if (t == 29 || t == 18) return "Mo (A) W 8s"; if (t == 30 || t == 19) return "Fl Y 4s";
            if (t >= 5 && t <= 8) return "Fl W 4s"; if (t == 31) return "Fl W 10s";
            return "";
        }
        // -> {"p": period ms, "s": [[ms, "#color" or ""], ...]}, or null
        public static Dictionary<string, object> Char(string str)
        {
            var R = System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(str ?? "", @"\(\s*", "("), @"\s*\)", ")").Trim();
            if (R.Length == 0) return null;
            var k = System.Text.RegularExpressions.Regex.Match(R, @"^(Al\.?\s*)?(LFl|FFl|IVQ|IQ|UQ|VQ|Q|Fl|Iso|Oc|Mo|F|Al)(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!k.Success) return null;
            string rest = R.Substring(k.Length), kind = k.Groups[2].Value.ToUpperInvariant();
            var gm = System.Text.RegularExpressions.Regex.Match(rest, @"^\s*\(([^)]*)\)"); string grp = gm.Success ? gm.Groups[1].Value : "";
            var pm = System.Text.RegularExpressions.Regex.Match(rest, @"\+\s*(LFl|Fl)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase); string plus = pm.Success ? pm.Groups[1].Value.ToUpperInvariant() : "";
            var perm = System.Text.RegularExpressions.Regex.Match(rest, @"(\d+(?:\.\d+)?)\s*s\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            double per = perm.Success ? double.Parse(perm.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * 1000 : 0;
            string cr = System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(rest, @"\([^)]*\)", " "), @"\+\s*(LFl|Fl)\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var cols = System.Text.RegularExpressions.Regex.Matches(cr, @"\b(W|R|G|Y|Bu)\b").Cast<System.Text.RegularExpressions.Match>().Select(x => x.Value == "Bu" ? "Bu" : x.Value.ToUpperInvariant()).ToList();
            if (cols.Count == 0) cols.Add("W");
            bool alt = k.Groups[1].Success && k.Groups[1].Value.Length > 0 || kind == "AL";
            var seq = new List<object[]>(); int ci = 0;
            Func<string> col = () => Col[cols[alt ? (ci++ % cols.Count) : 0]];
            Action<double> on = ms => seq.Add(new object[] { ms, col() }), off = ms => seq.Add(new object[] { ms, "" });
            Func<double> used = () => seq.Sum(x => (double)x[0]);
            Func<double, double> fill = p => { var u = used(); if (p > u) off(p - u); return Math.Max(p, u); };
            double period;
            var USCG = new Dictionary<string, double[]> { { "FL||2500", new[] { .3, 2.2 } }, { "FL||4000", new[] { .4, 3.6 } }, { "FL||6000", new[] { .6, 5.4 } }, { "FL|2+1|6000", new[] { .3, .4, .3, 1.2, .3, 3.5 } },
                { "FL|2|5000", new[] { .4, .6, .4, 3.6 } }, { "FL|2|6000", new[] { 1.0, 1, 1, 3 } }, { "ISO||6000", new[] { 3.0, 3 } }, { "MO|A|8000", new[] { .4, .6, 2, 5 } } };
            double[] spec;
            if (!alt && USCG.TryGetValue(kind + "|" + grp.Replace(" ", "").ToUpperInvariant() + "|" + per.ToString(System.Globalization.CultureInfo.InvariantCulture), out spec))
            { for (int i = 0; i < spec.Length; i++) { if (i % 2 == 1) off(spec[i] * 1000); else on(spec[i] * 1000); } period = per; }
            else if (kind == "F") { on(1000); period = 1000; }
            else if (kind == "ISO") { period = per > 0 ? per : 4000; on(period / 2); off(period / 2); }
            else if (kind == "OC")
            {
                period = per > 0 ? per : 4000; int n; if (!int.TryParse(grp, out n) || n < 1) n = 1; double dark = Math.Min(1000, period / (n * 3));
                for (int i = 0; i < n; i++) { off(dark); if (i < n - 1) on(dark); }
                on(period - used());
            }
            else if (kind == "MO")
            {
                var M = new Dictionary<string, string> { { "A", ".-" }, { "B", "-..." }, { "C", "-.-." }, { "D", "-.." }, { "E", "." }, { "F", "..-." }, { "G", "--." }, { "H", "...." }, { "I", ".." }, { "J", ".---" }, { "K", "-.-" }, { "L", ".-.." }, { "M", "--" }, { "N", "-." }, { "O", "---" }, { "P", ".--." }, { "Q", "--.-" }, { "R", ".-." }, { "S", "..." }, { "T", "-" }, { "U", "..-" }, { "V", "...-" }, { "W", ".--" }, { "X", "-..-" }, { "Y", "-.--" }, { "Z", "--.." } };
                string code; if (!M.TryGetValue((grp.Length > 0 ? grp : "A").Trim().ToUpperInvariant(), out code)) code = ".-";
                for (int i = 0; i < code.Length; i++) { if (i > 0) off(600); on(code[i] == '.' ? 400 : 2000); }
                period = fill(per > 0 ? per : 8000);
            }
            else if (kind == "Q" || kind == "VQ" || kind == "UQ" || kind == "IQ" || kind == "IVQ")
            {
                double cyc = kind == "VQ" || kind == "IVQ" ? 500 : kind == "UQ" ? 250 : 1000, f = cyc * 0.3; int n; int.TryParse(grp, out n);
                if (n == 0 && per == 0 && !kind.StartsWith("I")) { on(f); off(cyc - f); period = cyc; }
                else
                {
                    int cnt = n > 0 ? n : Math.Max(3, (int)Math.Round(((per > 0 ? per : 10000) * 0.6) / cyc, MidpointRounding.AwayFromZero));
                    for (int i = 0; i < cnt; i++) { on(f); off(cyc - f); }
                    if (plus == "LFL") { on(2000); off(500); }
                    period = fill(per > 0 ? per : cnt * cyc + 3000);
                }
            }
            else
            {
                bool comp = grp.Contains("+");
                var groups = comp ? grp.Split('+').Select(x => { int v; return int.TryParse(x.Trim(), out v) && v > 0 ? v : 1; }).ToList() : new List<int> { (int.TryParse(grp.Trim(), out ci) && ci > 0 ? ci : 1) };
                ci = 0;
                bool single = !comp && groups[0] == 1;
                double fl = kind == "LFL" ? 2000 : single ? Math.Max(300, Math.Min(1000, (per > 0 ? per : 4000) * .1)) : comp ? 300 : 400, gap = comp ? 400 : 600;
                for (int gi = 0; gi < groups.Count; gi++) { if (gi > 0) off(1200); for (int i = 0; i < groups[gi]; i++) { if (i > 0) off(gap); on(fl); } }
                if (alt && cols.Count > 1 && grp.Length == 0) { double half = (per > 0 ? per : 2000) / 2; off(Math.Max(300, half - fl)); on(fl); }
                period = fill(per > 0 ? per : 4000);
            }
            return new Dictionary<string, object> { { "p", (int)Math.Round(period) }, { "s", seq.Select(x => new object[] { (int)Math.Round((double)x[0]), x[1] }).ToList() } };
        }
    }

    static class MapIcons
    {
        static Dictionary<string, byte[]> files; static Dictionary<string, object> tables;
        static readonly object gate = new object();
        static void Load()
        {
            lock (gate)
            {
                if (files != null) return;
                var f = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                try
                {
                    using (var z = new System.IO.Compression.ZipArchive(new MemoryStream(HttpServer.Resource("icons.zip")), System.IO.Compression.ZipArchiveMode.Read))
                        foreach (var e in z.Entries) using (var st = e.Open()) using (var ms = new MemoryStream()) { st.CopyTo(ms); f[e.Name] = ms.ToArray(); }
                }
                catch (Exception ex) { Log.Write("Map icons: " + ex.Message); }
                files = f;
                try { tables = Program.Json.DeserializeObject(Encoding.UTF8.GetString(f["ships.json"])) as Dictionary<string, object>; } catch { tables = new Dictionary<string, object>(); }
            }
        }
        // The Roku's light layers for an aircraft (from what the page was sent about it): landing lights by what it's
        // doing (as the page decides), and the strobe, beacon and wig-wag pictures it flashes.
        public static void AircraftLights(Dictionary<string, object> it, Dictionary<string, object> ev)
        {
            if (ev == null) return;
            string icon = Convert.ToString(it["icon"]); var m = System.Text.RegularExpressions.Regex.Match(icon, @"^ac-(.+)-[a-z]+$"); if (!m.Success) return;
            string fam = m.Groups[1].Value;
            Func<string, double?> num = k => { object v; return ev.TryGetValue(k, out v) && v != null ? (double?)Convert.ToDouble(v) : null; };
            double? alt = num("alt"), vr = num("vr"), spd = num("spd"); object gv; ev.TryGetValue("gnd", out gv);
            bool heli = Has("acll-" + fam + "-heli") && !Has("acll-" + fam + "-on");
            bool gnd = (gv is bool && (bool)gv) || (gv == null && alt.HasValue && alt.Value == 0);
            string mode = null;
            if (fam == "drone" || fam == "glider" || fam == "balloon") mode = null;
            else if (gnd) mode = (spd ?? 0) >= 3 && !heli ? "taxi" : null;
            else if (!alt.HasValue || alt.Value >= 10000) mode = null;
            else if (heli) mode = alt.Value < 1000 && (!spd.HasValue || spd.Value < 60) ? "heli" : null;
            else mode = alt.Value < 2500 && vr.HasValue && vr.Value <= -300 ? "final" : "on";
            if (mode != null && Has("acll-" + fam + "-" + mode)) it["ov"] = new List<object> { "acll-" + fam + "-" + mode };
            var fl = new Dictionary<string, object>();
            if (Has("acst-" + fam)) fl["st"] = "acst-" + fam;
            if (Has("acbc-" + fam)) fl["bc"] = "acbc-" + fam;
            if (mode == "final" && Has("acww-" + fam + "-a")) { fl["wa"] = "acww-" + fam + "-a"; fl["wb"] = "acww-" + fam + "-b"; }
            if (fl.Count > 0) it["fl"] = fl;
        }
        public static byte[] Get(string name) { Load(); byte[] b; return files.TryGetValue(name + ".png", out b) ? b : null; }
        public static bool Has(string name) { Load(); return files.ContainsKey(name + ".png"); }
        static IEnumerable<string> List(string k) { Load(); object v; return tables.TryGetValue(k, out v) && v is System.Collections.IEnumerable ? ((System.Collections.IEnumerable)v).Cast<object>().Select(x => Convert.ToString(x)) : new string[0]; }
        static string Map(string k, string key) { Load(); object v; var d = tables.TryGetValue(k, out v) ? v as Dictionary<string, object> : null; object r; return d != null && d.TryGetValue(key, out r) ? Convert.ToString(r) : null; }
        // An APRS symbol: the page's picture of it, turned to the course for vehicles and aircraft symbols.
        public static void ForSymbol(Dictionary<string, object> it, string t, string c, int course)
        {
            string tab = t == "/" ? "/" : "\\";   // overlays use the alternate table's picture, as the page does
            string name = string.Format("sym-{0:x2}-{1:x2}", (int)tab[0], c.Length > 0 ? (int)c[0] : 0x2f);
            if (Has(name)) it["icon"] = name;
            string key = tab + c;
            if (course >= 0 && (List("vehSym").Contains(key) || List("apacSym").Contains(key))) it["rot"] = course;
        }
        public static string ShipKind(Ship v)
        {
            string n = (v.Name ?? "").ToUpperInvariant().Trim(); string kn = System.Text.RegularExpressions.Regex.Replace(n, @"^((M/?V)\b[ ./-]*)+", "").Trim();
            // Washington State Ferries
            bool wsf = List("wsfMmsi").Contains(v.Mmsi);
            if (!wsf && !(v.Type > 0 && (v.Type < 60 || v.Type >= 70)))
            {
                string w = System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " "); bool tagged = w.StartsWith("WSF");
                w = System.Text.RegularExpressions.Regex.Replace(w, @"^((WSF|M/?V)\b[ ./-]*)+", "").Trim();
                wsf = List("wsf").Contains(w) || (tagged && w.Length > 0);
            }
            if (wsf) { string w = System.Text.RegularExpressions.Regex.Replace(n, @"^((WSF|M/?V)\b[ ./-]*)+", "").Trim(); return List("wsfTwo").Contains(w) ? "wsfB" : "wsfA"; }
            var kt = Map("ktMmsi", v.Mmsi) ?? Map("ktFerry", kn); if (kt != null) return kt;
            int t = v.Type;
            if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^USCG|COAST ?GUARD|^CG ?\d{3,}")) return "cg";
            if (t == 55) return "law"; if (t == 51) return "sar"; if (t == 36 || v.Status == 8) return "sail";
            if (t >= 70 && t < 80) return "cargo"; if (t >= 80 && t < 90) return "tanker"; if (t >= 60 && t < 70) return "pass";
            if (t == 52 || t == 31 || t == 32) return "tug"; if (t == 30) return "fish"; if (t == 37) return "pleasure";
            if (t >= 40 && t < 50) return "hsc"; if (t == 50) return "pilot"; if (t == 35) return "mil"; if (t == 33) return "dredge";
            return "other";
        }
    }

    // ---------------------------------------------------------------- Geofences (3.17)
    // Zones on the map (a circle, a drawn area, or one of the drawings on the map) and what to watch in them. Checked
    // every 10 seconds on the host, so they work with no window open and as the Windows service. Alerts on entering,
    // leaving, or staying longer than a set time: in the window (with a sound), to linked stations, and by APRS message.
    static class Geofences
    {
        static readonly object gate = new object();
        static Timer timer;
        static readonly Dictionary<string, bool> inside = new Dictionary<string, bool>();
        static readonly Dictionary<string, long> since = new Dictionary<string, long>();
        static readonly HashSet<string> dwelled = new HashSet<string>();
        static readonly List<Dictionary<string, object>> log = new List<Dictionary<string, object>>();
        static string LogPath { get { return Path.Combine(Program.AppDataDir, "geofence-log.json"); } }
        public static void Init()
        {
            try { if (File.Exists(LogPath)) { var l = Program.Json.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(LogPath)); if (l != null) log.AddRange(l); } } catch { }
            timer = new Timer(_ => { try { Check(); } catch (Exception ex) { Log.Write("Geofences: " + ex.Message); } }, null, 15000, 10000);
        }
        public static List<Dictionary<string, object>> List()
        {
            try { return Program.Json.Deserialize<List<Dictionary<string, object>>>(Settings.Get("geofences") ?? "[]") ?? new List<Dictionary<string, object>>(); }
            catch { return new List<Dictionary<string, object>>(); }
        }
        static string S(Dictionary<string, object> o, string k) { object v; return o != null && o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static double D(Dictionary<string, object> o, string k) { double d; double.TryParse(S(o, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d); return d; }
        static bool B(Dictionary<string, object> o, string k) { return S(o, k) == "True" || S(o, k) == "true"; }
        public static Dictionary<string, object> Status()
        {
            lock (gate) return new Dictionary<string, object> { { "fences", List() }, { "log", log.AsEnumerable().Reverse().Take(100).ToList() },
                { "inside", inside.Where(x => x.Value).Select(x => x.Key).ToList() } };
        }
        public static void Save(Dictionary<string, object> f)
        {
            var l = List(); string id = S(f, "id"); if (id == "") { id = Guid.NewGuid().ToString("N").Substring(0, 10); f["id"] = id; }
            if (S(f, "name").Trim() == "") throw new Exception("Give the geofence a name.");
            l.RemoveAll(x => S(x, "id") == id); l.Add(f);
            Settings.Set("geofences", Program.Json.Serialize(l));
            lock (gate) foreach (var k in inside.Keys.Where(k => k.StartsWith(id + "|")).ToList()) { inside.Remove(k); since.Remove(k); dwelled.Remove(k); }   // start fresh: no alert for what's already inside
            Events.Publish(new Dictionary<string, object> { { "type", "geofences" } });
        }
        public static void Delete(string id)
        {
            var l = List(); l.RemoveAll(x => S(x, "id") == id); Settings.Set("geofences", Program.Json.Serialize(l));
            Events.Publish(new Dictionary<string, object> { { "type", "geofences" } });
        }
        public static void ClearLog() { lock (gate) log.Clear(); try { File.Delete(LogPath); } catch { } Events.Publish(new Dictionary<string, object> { { "type", "geofences" } }); }

        // The zone's outline: a circle (center and radius), its own points, or a drawing on the map by its object's name.
        static List<double[]> Outline(Dictionary<string, object> f, List<Dictionary<string, object>> items, out bool circle, out double clat, out double clon, out double rM)
        {
            circle = false; clat = clon = rM = 0; string kind = S(f, "kind");
            if (kind == "circle") { circle = true; clat = D(f, "lat"); clon = D(f, "lon"); rM = D(f, "r"); return null; }
            if (kind == "poly") { var pts = f["pts"] as System.Collections.IEnumerable; return pts == null ? null : pts.Cast<object>().Select(p => ((System.Collections.IEnumerable)p).Cast<object>().Select(x => Convert.ToDouble(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList(); }
            if (kind == "drawing")
            {
                var it = items.FirstOrDefault(x => S(x, "k") == "o" && S(x, "name").Equals(S(f, "obj"), StringComparison.OrdinalIgnoreCase) && x.ContainsKey("shapes"));
                if (it == null) return null;
                var sh = ((System.Collections.IEnumerable)it["shapes"]).Cast<Dictionary<string, object>>().FirstOrDefault(); if (sh == null) return null;
                return ((System.Collections.IEnumerable)sh["pts"]).Cast<object>().Select(p => ((System.Collections.IEnumerable)p).Cast<object>().Select(x => Convert.ToDouble(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList();
            }
            return null;
        }
        static bool In(double lat, double lon, List<double[]> poly)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i][0] > lat) != (poly[j][0] > lat) && lon < (poly[j][1] - poly[i][1]) * (lat - poly[i][0]) / (poly[j][0] - poly[i][0]) + poly[i][1]) c = !c;
            return c;
        }
        static double Meters(double la1, double lo1, double la2, double lo2)
        {
            double r = Math.PI / 180, a = Math.Pow(Math.Sin((la2 - la1) * r / 2), 2) + Math.Cos(la1 * r) * Math.Cos(la2 * r) * Math.Pow(Math.Sin((lo2 - lo1) * r / 2), 2);
            return 6371000 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }
        // What the fence watches: kinds (stations, objects, aircraft, ships) and, optionally, a list of names or calls (* wildcards).
        // Tactical names (CALL,Name[,symbol] lines, as in Configuration)
        static string TactOf(string call)
        {
            foreach (var l in (Settings.Get("tactical") ?? "").Split('\n'))
            {
                var f = System.Text.RegularExpressions.Regex.Replace(l, @"[\s,]+private\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Split(',');
                if (f.Length >= 2 && f[0].Trim().ToUpperInvariant() == call) return f[1].Trim();
            }
            return null;
        }
        static bool Watches(Dictionary<string, object> f, Dictionary<string, object> it)
        {
            string k = S(it, "k"), kinds = S(f, "kinds"); if (kinds == "") kinds = "s";
            if (!kinds.Contains(k)) return false;
            if (S(it, "own") == "True" && k == "o" && S(f, "obj") != "" && S(it, "name").Equals(S(f, "obj"), StringComparison.OrdinalIgnoreCase)) return false;   // not the zone's own drawing
            var who = S(f, "who").Split(new[] { ',', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (who.Length == 0) return true;
            string name = S(it, "name").ToUpperInvariant(), tact = TactOf(name);
            foreach (var w in who)
            {
                var rx = "^" + System.Text.RegularExpressions.Regex.Escape(w.Trim().ToUpperInvariant()).Replace("\\*", ".*") + "$";
                if (System.Text.RegularExpressions.Regex.IsMatch(name, rx) || (tact != null && System.Text.RegularExpressions.Regex.IsMatch(tact.ToUpperInvariant(), rx))) return true;
            }
            return false;
        }
        static void Check()
        {
            var fences = List().Where(f => S(f, "off") != "True").ToList(); if (fences.Count == 0) return;
            var items = ((System.Collections.IEnumerable)MapShare.Items(true)["items"]).Cast<Dictionary<string, object>>().ToList();
            long now = Jobs.Now();
            foreach (var f in fences)
            {
                bool circle; double clat, clon, rM;
                var poly = Outline(f, items, out circle, out clat, out clon, out rM);
                if (!circle && (poly == null || poly.Count < 3)) continue;
                string id = S(f, "id"); int dwellMin = (int)D(f, "dwell");
                foreach (var it in items.Where(x => Watches(f, x)))
                {
                    double lat = D(it, "lat"), lon = D(it, "lon");
                    bool isIn = circle ? Meters(lat, lon, clat, clon) <= rM : In(lat, lon, poly);
                    string key = id + "|" + S(it, "id"); bool was; bool known;
                    lock (gate) { known = inside.TryGetValue(key, out was); inside[key] = isIn; if (!known || was != isIn) since[key] = now; if (!isIn) dwelled.Remove(key); }
                    if (!known) continue;   // first sight: no alert, just note where it is
                    if (isIn && !was && B(f, "onEnter")) Alert(f, it, "entered");
                    if (!isIn && was && B(f, "onLeave")) Alert(f, it, "left");
                    if (isIn && dwellMin > 0)
                    {
                        long t0; bool fire = false;
                        lock (gate) { if (since.TryGetValue(key, out t0) && now - t0 >= dwellMin * 60000L && !dwelled.Contains(key)) { dwelled.Add(key); fire = true; } }
                        if (fire) Alert(f, it, "has been in for " + dwellMin + " min");
                    }
                }
            }
        }
        static void Alert(Dictionary<string, object> f, Dictionary<string, object> it, string what)
        {
            string who = S(it, "name"), zone = S(f, "name");
            string text = who + " " + what + " " + zone;
            var e = new Dictionary<string, object> { { "ts", Jobs.Now() }, { "fence", S(f, "id") }, { "zone", zone }, { "who", who }, { "what", what }, { "text", text }, { "lat", it["lat"] }, { "lon", it["lon"] }, { "item", S(it, "id") }, { "sound", B(f, "sound") } };
            lock (gate) { log.Add(e); if (log.Count > 500) log.RemoveRange(0, log.Count - 500); try { File.WriteAllText(LogPath, Program.Json.Serialize(log)); } catch { } }
            Log.Write("Geofence: " + text);
            Events.Publish(new Dictionary<string, object> { { "type", "geofence" }, { "alert", e } });
            if (B(f, "linked")) try { if (Links.Enabled) Links.SendChat("*", "Geofence: " + text); } catch (Exception ex) { Log.Write("Geofence: couldn't tell linked stations: " + ex.Message); }
            var to = S(f, "aprs").Trim().ToUpperInvariant();
            if (to.Length > 0)
                try { var me = Station.Call(); if (me != null) MsgHost.Outbox.Add(me, to, ("Geofence: " + text).Substring(0, Math.Min(67, ("Geofence: " + text).Length)), MsgHost.IsReady ? "is" : "rf"); }
                catch (Exception ex) { Log.Write("Geofence: couldn't queue the APRS message: " + ex.Message); }
        }
    }

    // APRS position parsing on the host (ported from the page's parser): positions, objects, items, compressed, Mic-E,
    // and drawings (area objects and multiline polygons).
    class Aprs
    {
        public string Src, Name, SymT = "/", SymC = "/", Comment = "";
        public double? Lat, Lon; public int Course = -1, Speed = -1; public bool Kill, IsObj, Emerg, ViaIs;
        public List<Dictionary<string, object>> Shapes;
        static readonly System.Text.RegularExpressions.Regex PosRx = new System.Text.RegularExpressions.Regex(@"^(\d{2})([\d ]{2}\.[\d ]{2})([NS])(.)(\d{3})([\d ]{2}\.[\d ]{2})([EW])(.)");
        static readonly string[] Colors = { "#111111", "#2f6bff", "#29b34a", "#22c3d6", "#e5484d", "#b05ce0", "#f0d020", "#b8c2c8", "#3a3a3a", "#1f3f8f", "#1f6e33", "#1a7380", "#8c2b2e", "#6b3a87", "#8f7d14", "#6d767c" };
        static double P(string s) { return double.Parse(s, System.Globalization.CultureInfo.InvariantCulture); }
        public static Aprs Parse(string raw)
        {
            try
            {
                int c = raw.IndexOf(':'); if (c < 0) return null;
                string head = raw.Substring(0, c), info = raw.Substring(c + 1);
                int gt = head.IndexOf('>'); if (gt < 1 || info.Length == 0) return null;
                var r = new Aprs { Src = head.Substring(0, gt).TrimEnd('*') };
                var rest = head.Substring(gt + 1).Split(',');
                r.ViaIs = rest.Skip(1).Any(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"^(TCPIP|TCPXX|qA.)\*?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                char t = info[0];
                if (t == '}') return Parse(info.Substring(1));
                bool got = false;
                if (t == '!' || t == '=') got = r.Pos(info.Substring(1));
                else if ((t == '/' || t == '@') && info.Length > 8) got = r.Pos(info.Substring(8));
                else if (t == ';' && info.Length >= 18) { r.Name = info.Substring(1, 9).TrimEnd(); r.Kill = info[10] == '_'; r.IsObj = true; got = r.Pos(info.Substring(18)); }
                else if (t == ')')
                {
                    var m = System.Text.RegularExpressions.Regex.Match(info, @"^\)([\x20-\x7e]{3,9}?)([!_])");
                    if (m.Success) { r.Name = m.Groups[1].Value.Trim(); r.Kill = m.Groups[2].Value == "_"; r.IsObj = true; got = r.Pos(info.Substring(m.Length)); }
                }
                else if ((t == '`' || t == '\'' || t == '\x1c' || t == '\x1d') && info.Length >= 9) got = r.MicE(rest[0], info);
                if (!got && !r.Kill) return r;
                if (r.Comment != null && r.Shapes == null) r.Multi(r.Comment);
                return r;
            }
            catch { return null; }
        }
        bool Pos(string s)
        {
            var m = PosRx.Match(s);
            if (m.Success)
            {
                double lat = (P(m.Groups[1].Value) + P(m.Groups[2].Value.Replace(' ', '0')) / 60) * (m.Groups[3].Value == "S" ? -1 : 1);
                double lon = (P(m.Groups[5].Value) + P(m.Groups[6].Value.Replace(' ', '0')) / 60) * (m.Groups[7].Value == "W" ? -1 : 1);
                Lat = lat; Lon = lon; SymT = m.Groups[4].Value; SymC = m.Groups[8].Value; Comment = s.Length > 19 ? s.Substring(19) : "";
                if (SymT == "\\" && SymC == "l" && Area(lat, lon, Comment)) return true;
                var cs = System.Text.RegularExpressions.Regex.Match(Comment, @"^(\d{3})/(\d{3})");
                if (cs.Success && SymC != "_") { Course = int.Parse(cs.Groups[1].Value); Speed = (int)Math.Round(int.Parse(cs.Groups[2].Value) * 1.852); Comment = Comment.Substring(7); }
                return true;
            }
            if (s.Length >= 10 && System.Text.RegularExpressions.Regex.IsMatch(s.Substring(0, 1), @"^[/\\A-Za-j]$") && System.Text.RegularExpressions.Regex.IsMatch(s.Substring(1, 8), @"^[!-{]{8}$"))
            {
                Func<string, double> b91 = x => x.Aggregate(0.0, (a, ch) => a * 91 + ch - 33);
                double lat = 90 - b91(s.Substring(1, 4)) / 380926, lon = -180 + b91(s.Substring(5, 4)) / 190463;
                if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) return false;
                char tab = s[0]; if (tab >= 'a' && tab <= 'j') tab = (char)(tab - 49);
                Lat = lat; Lon = lon; SymT = tab.ToString(); SymC = s[9].ToString(); Comment = s.Length > 13 ? s.Substring(13) : "";
                return true;
            }
            return false;
        }
        bool MicE(string dst, string info)
        {
            string d = dst.Split('-')[0]; if (d.Length < 6) return false;
            Func<char, int> dig = ch => ch >= '0' && ch <= '9' ? ch - '0' : ch >= 'A' && ch <= 'J' ? ch - 'A' : ch >= 'P' && ch <= 'Y' ? ch - 'P' : (ch == 'K' || ch == 'L' || ch == 'Z') ? 0 : -1;
            var n = d.Substring(0, 6).Select(dig).ToArray(); if (n.Any(x => x < 0)) return false;
            double lat = n[0] * 10 + n[1] + (n[2] * 10 + n[3] + (n[4] * 10 + n[5]) / 100.0) / 60;
            Func<char, bool> hi = ch => ch >= 'P' && ch <= 'Z';
            if (!hi(d[3])) lat = -lat;
            int off = hi(d[4]) ? 100 : 0; bool west = hi(d[5]);
            Func<int, int> b = i => info[i] - 28;
            int deg = b(1) + off; if (deg >= 180 && deg <= 189) deg -= 80; else if (deg >= 190 && deg <= 199) deg -= 190;
            int min = b(2); if (min >= 60) min -= 60;
            double lon = deg + (min + b(3) / 100.0) / 60; if (west) lon = -lon;
            int sp = b(4) * 10 + b(5) / 10, course = (b(5) % 10) * 100 + b(6);
            if (sp >= 800) sp -= 800; if (course >= 400) course -= 400;
            if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) return false;
            Lat = lat; Lon = lon; SymC = info[7].ToString(); SymT = info[8].ToString(); Speed = (int)Math.Round(sp * 1.852); Course = course; Comment = info.Length > 9 ? info.Substring(9) : "";
            Emerg = d.Substring(0, 3).All(ch => (ch >= '0' && ch <= '9') || ch == 'L');
            return true;
        }
        // Area object (APRS 1.0.1): Tyy/Cxx after the symbol. Turned into a point list.
        bool Area(double lat, double lon, string c)
        {
            var m = System.Text.RegularExpressions.Regex.Match(c ?? "", @"^(\d)(\d\d)([/1])(\d)(\d\d)(\{(\d{1,4})\})?");
            if (!m.Success) return false;
            int color = (m.Groups[3].Value == "1" ? 10 : 0) + int.Parse(m.Groups[4].Value); if (color > 15) return false;
            int t = int.Parse(m.Groups[1].Value); double dy = Math.Pow(int.Parse(m.Groups[2].Value), 2) / 1500, dx = Math.Pow(int.Parse(m.Groups[5].Value), 2) / 1500;
            Comment = c.Substring(m.Length).Trim();
            var pts = new List<double[]>(); bool closed = true;
            Action<double, double> ell = (ry, rx) => { for (int i = 0; i < 48; i++) { double a = i / 48.0 * 2 * Math.PI; pts.Add(new[] { lat + ry * Math.Sin(a), lon + rx * Math.Cos(a) }); } };
            if (t == 0 || t == 5) ell(dy, dy / Math.Cos(lat * Math.PI / 180));
            else if (t == 2 || t == 7) ell(dy, dx);
            else if (t == 4 || t == 9) pts.AddRange(new[] { new[] { lat, lon }, new[] { lat, lon + dx }, new[] { lat - dy, lon + dx }, new[] { lat - dy, lon } });
            else if (t == 3 || t == 8) pts.AddRange(new[] { new[] { lat, lon }, new[] { lat - dy, lon + dx }, new[] { lat - dy, lon - dx } });
            else { pts.Add(new[] { lat, lon }); pts.Add(new[] { lat - dy, t == 1 ? lon + dx : lon - dx }); closed = false; }
            Shapes = new List<Dictionary<string, object>> { Shape(pts, closed, Colors[color], t >= 5 && t != 6) };
            return true;
        }
        // Multiline polygon or line at the end of the comment: " }<color><shape><scale><points>{<id>"
        void Multi(string c)
        {
            var m = System.Text.RegularExpressions.Regex.Match(c ?? "", @"\s?\}([a-l])([0-9?])([!-~])([!-z]*)\{([0-9A-Za-z]{5})\s*$");
            if (!m.Success || m.Groups[4].Value.Length < 4 || m.Groups[4].Value.Length % 2 == 1 || Lat == null) return;
            double scale = 0.0001 * Math.Pow(10, (m.Groups[3].Value[0] - 33) / 20.0); string p = m.Groups[4].Value;
            var pts = new List<double[]>();
            for (int i = 0; i < p.Length; i += 2) pts.Add(new[] { Lat.Value + (p[i] - 78) * scale, Lon.Value - (p[i + 1] - 78) * scale });
            string lt = m.Groups[1].Value; string col = "abc".Contains(lt) ? "#e5484d" : "def".Contains(lt) ? "#f0d020" : "ghi".Contains(lt) ? "#2f6bff" : "#29b34a";
            Shapes = new List<Dictionary<string, object>> { Shape(pts, m.Groups[2].Value == "0", col, false) };
            Comment = c.Substring(0, m.Index).Trim();
        }
        static Dictionary<string, object> Shape(List<double[]> pts, bool closed, string color, bool fill)
        {
            return new Dictionary<string, object> { { "pts", pts.Select(x => new[] { Math.Round(x[0], 5), Math.Round(x[1], 5) }).ToList() }, { "closed", closed }, { "color", color }, { "fill", fill } };
        }
        public Dictionary<string, object> ToItem(string key, long ts)
        {
            var d = new Dictionary<string, object> { { "id", key }, { "k", IsObj ? "o" : "s" }, { "name", IsObj ? Name : Src }, { "lat", Math.Round(Lat.Value, 5) }, { "lon", Math.Round(Lon.Value, 5) },
                { "st", SymT }, { "sc", SymC }, { "crs", Course }, { "spd", Speed }, { "cmt", (Comment ?? "").Trim() }, { "ts", ts }, { "src", ViaIs ? "is" : "rf" } };
            if (IsObj) d["by"] = Src;
            if (Emerg) d["emerg"] = true;
            if (Shapes != null) d["shapes"] = Shapes;
            MapIcons.ForSymbol(d, SymT, SymC, Course);
            return d;
        }
    }

    static class WinService
    {
        public const string Name = "CommsUnit";
        public static volatile string AudioProblem = "";
        static string Sc(string args)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo("sc.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd(); p.WaitForExit(15000); return o;
            }
            catch (Exception ex) { return "ERROR " + ex.Message; }
        }
                // "Open the window at sign-in, minimized": a shortcut in the Startup folder of the person whose files these are.
        static string StartupLink() { return StartupLink("CommsUnit window.lnk"); }
        static string TrayLink() { return StartupLink("CommsUnit tray.lnk"); }
        public static bool TrayOn { get { try { var l = TrayLink(); return l != null && File.Exists(l); } catch { return false; } } }
        // The tray icon at sign-in: a shortcut that starts CommsUnit with --tray, which shows the icon and nothing else.
        public static void SetTray(bool on)
        {
            if (!Program.IsWindows) return;
            var link = TrayLink(); if (link == null) throw new Exception("Couldn't find your Startup folder.");
            if (!on) { if (File.Exists(link)) File.Delete(link); Log.Write("Service: no tray icon at sign-in"); return; }
            MakeLink(link, "--tray", 1, "Shows the CommsUnit tray icon when you sign in");
            Log.Write("Service: the tray icon shows at sign-in (" + link + ")");
        }
        static void MakeLink(string link, string args, int style, string desc)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(link));
            string exe = Assembly.GetExecutingAssembly().Location;
            var t = Type.GetTypeFromProgID("WScript.Shell"); var sh = Activator.CreateInstance(t);
            var sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { link });
            var st = sc.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exe });
            st.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { args });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exe) });
            st.InvokeMember("WindowStyle", BindingFlags.SetProperty, null, sc, new object[] { style });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            try { TaskbarId.TagLink(link); } catch (Exception ex) { Log.Write("Taskbar: couldn't tag " + link + ": " + ex.Message); }
        }
        // The person's own profile folder. As a service (the system account), it's found from where the files are:
        // <profile>\AppData\Local\CommsUnit.
        static string Profile()
        {
            if (!Program.ServiceMode) return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var local = Directory.GetParent(Program.AppDataDir); var appdata = local == null ? null : local.Parent; var profile = appdata == null ? null : appdata.Parent;
            return profile == null ? null : profile.FullName;
        }
        // "Make a desktop shortcut": CommsUnit.lnk on the person's desktop.
        public static string MakeDesktopLink()
        {
            if (!Program.IsWindows) throw new Exception("Available on Windows.");
            string desk = Program.ServiceMode ? (Profile() == null ? null : Path.Combine(Profile(), "Desktop")) : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desk)) throw new Exception("Couldn't find your desktop folder.");
            var link = Path.Combine(desk, "CommsUnit.lnk");
            MakeLink(link, "", 1, "Opens CommsUnit");
            Log.Write("Made a desktop shortcut: " + link);
            return link;
        }
        // Shortcuts keep working after an update. An update renames the running program to CommsUnit.exe.old and puts the
        // new one in its place, and Windows can then point a shortcut at the .old file (which the next update removes).
        // So after each update, shortcuts on the desktop, in the Start menu and on the taskbar that point at this folder's
        // CommsUnit.exe (or its .old, .bad or set-aside copies) are pointed at the new CommsUnit.exe and saved again.
        public static void FixLinks()
        {
            if (!Program.IsWindows) return;
            string exe = Assembly.GetExecutingAssembly().Location, dir = Path.GetDirectoryName(exe), ver = Updater.CurrentText;
            bool newVersion = Settings.Get("linksFixedFor") != ver;
            var roots = new List<string>();
            try
            {
                string prof = Profile();
                if (prof != null)
                {
                    string roam = Program.ServiceMode ? Path.Combine(prof, @"AppData\Roaming") : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                    roots.Add(Program.ServiceMode ? Path.Combine(prof, "Desktop") : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                    roots.Add(Path.Combine(prof, @"OneDrive\Desktop"));
                    roots.Add(Path.Combine(roam, @"Microsoft\Windows\Start Menu"));
                    roots.Add(Path.Combine(roam, @"Microsoft\Internet Explorer\Quick Launch"));   // includes the taskbar's pinned shortcuts
                }
                roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
                roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            }
            catch { }
            int fixedN = 0, seen = 0;
            Type t = null; object sh = null;
            foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                IEnumerable<string> links;
                if (!Directory.Exists(root)) continue; links = LinksIn(root, 0, new List<string>());
                foreach (var link in links)
                {
                    try
                    {
                        if (t == null) { t = Type.GetTypeFromProgID("WScript.Shell"); sh = Activator.CreateInstance(t); }
                        var sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { link }); var st = sc.GetType();
                        string target = Convert.ToString(st.InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null)) ?? "";
                        if (target.Length == 0) continue;
                        string tdir = Path.GetDirectoryName(target) ?? "", tname = Path.GetFileName(target);
                        // A pin of CommsUnit's window made before 3.21 points at the browser with the window's one-time
                        // address: make it start CommsUnit, with its icon.
                        if (System.Text.RegularExpressions.Regex.IsMatch(tname, @"^(msedge|chrome|brave)\.exe$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        {
                            string args = Convert.ToString(st.InvokeMember("Arguments", BindingFlags.GetProperty, null, sc, null)) ?? "";
                            if (args.IndexOf("--app=", StringComparison.OrdinalIgnoreCase) < 0 || !(args.IndexOf(@"CommsUnit\WebView", StringComparison.OrdinalIgnoreCase) >= 0 || (args.Contains("127.0.0.1:") && args.Contains("?t=")))) continue;
                            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exe });
                            st.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { "" });
                            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { dir });
                            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { exe + ",0" });
                            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                            try { TaskbarId.TagLink(link); } catch { }
                            fixedN++; seen++; Log.Write("Shortcuts: " + link + " opened the browser; now it opens CommsUnit.exe");
                            continue;
                        }
                        if (!string.Equals(tdir.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                        if (!tname.StartsWith("CommsUnit.exe", StringComparison.OrdinalIgnoreCase)) continue;
                        seen++;
                        bool wrong = !string.Equals(target, exe, StringComparison.OrdinalIgnoreCase);
                        if (!wrong && !newVersion) continue;   // already right, and saved since the last update
                        st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exe });
                        string wd = Convert.ToString(st.InvokeMember("WorkingDirectory", BindingFlags.GetProperty, null, sc, null)) ?? "";
                        if (wd.Length == 0 || !Directory.Exists(wd)) st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { dir });
                        st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                        try { TaskbarId.TagLink(link); } catch (Exception ex) { Log.Write("Taskbar: couldn't tag " + link + ": " + ex.Message); }
                        if (wrong) { fixedN++; Log.Write("Shortcuts: " + link + " pointed at " + tname + "; now it opens CommsUnit.exe"); }
                    }
                    catch { }
                }
            }
            Settings.Set("linksFixedFor", ver);
            if (seen > 0 && newVersion) Log.Write("Shortcuts: checked " + seen + " shortcut(s) to CommsUnit after the update" + (fixedN > 0 ? ", fixed " + fixedN : ""));
        }
        // .lnk files in a folder and the folders under it (skipping any Windows won't let us read)
        static List<string> LinksIn(string folder, int depth, List<string> found)
        {
            if (depth > 6 || found.Count > 3000) return found;
            try { found.AddRange(Directory.GetFiles(folder, "*.lnk")); } catch { }
            try { foreach (var d in Directory.GetDirectories(folder)) LinksIn(d, depth + 1, found); } catch { }
            return found;
        }
        static string StartupLink(string file)
        {
            string startup;
            if (Program.ServiceMode)
            {
                // The service runs as the system account; the files are in <profile>\AppData\Local\CommsUnit.
                var local = Directory.GetParent(Program.AppDataDir); var appdata = local == null ? null : local.Parent; var profile = appdata == null ? null : appdata.Parent;
                if (profile == null) return null;
                startup = Path.Combine(profile.FullName, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup");
            }
            else startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            return string.IsNullOrEmpty(startup) ? null : Path.Combine(startup, file);
        }
        public static bool SignInOn { get { try { var l = StartupLink(); return l != null && File.Exists(l); } catch { return false; } } }
        public static void SetSignIn(bool on)
        {
            if (!Program.IsWindows) throw new Exception("Available on Windows.");
            var link = StartupLink(); if (link == null) throw new Exception("Couldn't find your Startup folder.");
            if (!on) { if (File.Exists(link)) File.Delete(link); Log.Write("Service: the window no longer opens at sign-in"); return; }
            MakeLink(link, "--minimized", 7, "Opens the CommsUnit window, minimized, when you sign in");
            Log.Write("Service: the window opens at sign-in, minimized (" + link + ")");
        }
        public static Dictionary<string, object> Status()
        {
            string state = "none";
            if (Program.IsWindows)
            {
                var q = Sc("query " + Name);
                if (q.Contains("RUNNING")) state = "running"; else if (q.Contains("STOPPED")) state = "stopped"; else if (q.Contains("START_PENDING")) state = "starting"; else if (q.Contains("STOP_PENDING")) state = "stopping"; else if (q.Contains("1060") || q.Contains("does not exist")) state = "none"; else if (q.Length > 0 && !q.StartsWith("ERROR")) state = "other";
            }
            return new Dictionary<string, object> { { "installed", state != "none" }, { "state", state }, { "thisIsService", Program.ServiceMode }, { "signin", SignInOn }, { "tray", TrayOn }, { "windows", Program.IsWindows }, { "audio", AudioProblem }, { "dataDir", Program.AppDataDir } };
        }
        // Runs the given sc.exe lines elevated (one administrator prompt) and waits for them.
        static void Elevated(IEnumerable<string> lines, string what)
        {
            if (!Program.IsWindows) throw new Exception("Windows services exist only on Windows.");
            string cmd = Path.Combine(Path.GetTempPath(), "commsunit-service.cmd");
            File.WriteAllText(cmd, "@echo off\r\n" + string.Join("\r\n", lines) + "\r\n");
            try
            {
                var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
                if (p != null) p.WaitForExit(60000);
            }
            catch (System.ComponentModel.Win32Exception) { throw new Exception("Windows didn't allow it (the administrator prompt was declined). Nothing was changed."); }
            finally { try { File.Delete(cmd); } catch { } }
            Log.Write("Service: " + what);
        }
        public static void Install()
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            string bin = "\\\"" + exe + "\\\" --service --data \\\"" + Program.AppDataDir + "\\\"" + (string.IsNullOrEmpty(Program.ToolDirArg) ? "" : " --tools \\\"" + Program.ToolDirArg + "\\\"");
            Elevated(new[] {
                "sc.exe create " + Name + " binPath= \"" + bin + "\" start= auto DisplayName= \"CommsUnit\"",
                "sc.exe description " + Name + " \"CommsUnit EmComm station: Dire Wolf, links, maps and feeds, running without anyone signed in.\"",
                "sc.exe failure " + Name + " reset= 86400 actions= restart/5000/restart/15000/restart/60000",
                "sc.exe start " + Name }, "installed and started");
            if (!(bool)Status()["installed"]) throw new Exception("The service wasn't created. The log has details.");
            if (Settings.Get("svcTray") != "false") try { SetTray(true); } catch (Exception ex) { Log.Write("Service: tray icon at sign-in: " + ex.Message); }
            try { if (Startup.Enabled) { Startup.Enabled = false; Log.Write("Service: turned off the old \"start at sign-in\"; the service starts CommsUnit now"); } } catch { }
        }
        public static void Uninstall()
        {
            Elevated(new[] { "sc.exe stop " + Name, "ping -n 4 127.0.0.1 >nul", "sc.exe delete " + Name }, "stopped and removed");
            try { SetTray(false); SetSignIn(false); } catch { }
        }
        // The service removing itself (Stop running as a service, from a window connected to it). It answers the window
        // first; the tray icon then starts CommsUnit again as an ordinary program, as the signed-in person.
        public static string RemovedFlag { get { return Path.Combine(Program.AppDataDir, "service-removed.flag"); } }
        public static void RemoveSelf()
        {
            Log.Write("Service: removing itself, as asked from the window");
            try { File.WriteAllText(RemovedFlag, Jobs.Now().ToString()); } catch { }
            try { SetSignIn(false); } catch { }
            Events.Publish(new Dictionary<string, object> { { "type", "serviceRemoving" }, { "ts", Jobs.Now() } });
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(2000);
                try { Jobs.KillAll(); } catch { }
                try
                {
                    // delete first (Windows removes it once it stops), then stop: stopping ends this process
                    string cmd = Path.Combine(Path.GetTempPath(), "commsunit-remove.cmd");
                    File.WriteAllText(cmd, "@echo off\r\nsc.exe delete " + Name + "\r\nsc.exe stop " + Name + "\r\n");
                    Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = true });
                    Log.Write("Service: removed; stopping now");
                }
                catch (Exception ex) { Log.Write("Service: couldn't remove itself: " + ex.Message); try { File.Delete(RemovedFlag); } catch { } Events.Publish(new Dictionary<string, object> { { "type", "serviceRemoving" }, { "error", ex.Message } }); }
            });
        }
        // A copy started by hand hands the station over to the service: it stops the TNC and links, then opens a
        // window onto the service once it's up, and exits.
        public static void HandOver()
        {
            Log.Write("Handing the station over to the Windows service");
            try { Jobs.KillAll(); } catch { }
            Links.Suspend();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string inst = Path.Combine(Program.AppDataDir, "instance.txt"), mine = Program.MyUrl;
                for (int i = 0; i < 120; i++)
                {
                    Thread.Sleep(1000);
                    string now = ""; try { now = File.ReadAllText(inst).Trim(); } catch { }
                    if (now.Length > 0 && now != mine && Program.SelfTestPublic(now))
                    {
                        // Open windows move over to the service by themselves; open one only if none was open.
                        bool windows = Program.WindowsOpen;
                        Events.Publish(new Dictionary<string, object> { { "type", "moved" }, { "url", now }, { "ts", Jobs.Now() } });
                        Thread.Sleep(2500);
                        if (!Program.ServiceMode && Program.IsWindows)
                        {
                            // this copy's tray icon goes; the service's tray icon takes its place
                            try { Tray.Hide(); } catch { }
                            try { Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, windows ? "--tray" : "") { UseShellExecute = true }); } catch (Exception ex) { Log.Write("Service: tray icon: " + ex.Message); if (!windows) Ui.Launch(now); }
                        }
                        else if (!Program.ServiceMode && !windows) Ui.Launch(now);
                        Environment.Exit(0);
                    }
                }
                Log.Write("The service didn't come up within 2 minutes; this copy keeps running");
                Links.Resume();
            });
        }
        // Dire Wolf can't open the sound card: say so (services are sometimes blocked by Windows privacy settings).
        public static void OnDwLine(string text)
        {
            if (!Program.ServiceMode || AudioProblem.Length > 0) return;
            if (System.Text.RegularExpressions.Regex.IsMatch(text, @"(Could not open audio device|audio input device.*(could not|failed)|waveInOpen|Pointless to continue without audio)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                AudioProblem = "Dire Wolf couldn't open the sound card while running as a service. In Windows Settings, Privacy and security, Microphone, turn on \"Microphone access\" and \"Let desktop apps access your microphone\", then restart the service. A serial KISS TNC isn't affected.";
                Log.Write("Service: " + AudioProblem);
                Events.Publish(new Dictionary<string, object> { { "type", "service" }, { "audio", AudioProblem } });
            }
        }
    }
    static class Highlights
    {
        static readonly object gate = new object();
        static Dictionary<string, Dictionary<string, object>> map;
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "highlights.json"); } }
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null; }
        static long T(Dictionary<string, object> d) { long t; long.TryParse(S(d, "ts"), out t); return t; }
        static Dictionary<string, Dictionary<string, object>> M()
        {
            if (map != null) return map;
            map = new Dictionary<string, Dictionary<string, object>>();
            try { if (File.Exists(FilePath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(FilePath)) as object[]; if (a != null) foreach (var x in a.OfType<Dictionary<string, object>>()) if (S(x, "key") != null) map[S(x, "key")] = x; } } catch { }
            return map;
        }
        static void Save() { try { var tmp = FilePath + ".tmp"; File.WriteAllText(tmp, Program.Json.Serialize(M().Values.ToList())); if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath); } catch (Exception e) { Log.Write("Couldn't save highlights: " + e.Message); } }
        public static Dictionary<string, object> Set(string key, bool on, string note, string label)
        {
            var e = new Dictionary<string, object> { { "key", key }, { "on", on }, { "note", (note ?? "").Length > 120 ? note.Substring(0, 120) : (note ?? "") }, { "label", label ?? "" },
                { "byName", Links.MyNamePublic ?? "" }, { "byCall", Station.Call() ?? "" }, { "byId", Links.MyIdPublic ?? "local" }, { "ts", Jobs.Now() } };
            if (!on) { lock (gate) { Dictionary<string, object> old; if (M().TryGetValue(key, out old) && old.ContainsKey("on") && old["on"] is bool && (bool)old["on"]) { e["was"] = S(old, "byName"); if (string.IsNullOrEmpty(S(e, "label"))) e["label"] = S(old, "label") ?? ""; } } }
            Store(e, false); Links.ShareHl(e);
            return e;
        }
        public static void Store(Dictionary<string, object> e, bool remote)
        {
            string k = S(e, "key"); if (string.IsNullOrEmpty(k)) return;
            lock (gate)
            {
                Dictionary<string, object> old; if (M().TryGetValue(k, out old) && T(old) >= T(e)) return;   // the newest change wins
                M()[k] = e; long cut = Jobs.Now() - 86400000L;
                foreach (var dead in M().Where(x => !(x.Value.ContainsKey("on") && x.Value["on"] is bool && (bool)x.Value["on"]) && T(x.Value) < cut).Select(x => x.Key).ToList()) M().Remove(dead);
                Save();
            }
            bool on = e.ContainsKey("on") && e["on"] is bool && (bool)e["on"];
            if (remote) Log.Write((on ? "Highlight on " : "Highlight removed from ") + (S(e, "label") ?? k) + " by " + (S(e, "byName") ?? "?") + (string.IsNullOrEmpty(S(e, "byCall")) ? "" : " (" + S(e, "byCall") + ")"));
            Events.Publish(new Dictionary<string, object> { { "type", "hl" }, { "entry", e }, { "remote", remote } });
        }
        public static List<Dictionary<string, object>> All() { lock (gate) return M().Values.ToList(); }
    }
    static class ObjLog
    {
        public static bool Differs(Dictionary<string, object> a, Dictionary<string, object> b) { foreach (var k in new[] { "name", "lat", "lon", "sym", "comment", "every", "via", "path" }) { object x, y; a.TryGetValue(k, out x); b.TryGetValue(k, out y); if (Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture) != Convert.ToString(y, System.Globalization.CultureInfo.InvariantCulture)) return true; } return false; }
        static readonly object gate = new object();
        static List<Dictionary<string, object>> list;
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "object-log.json"); } }
        static List<Dictionary<string, object>> L()
        {
            if (list != null) return list;
            list = new List<Dictionary<string, object>>();
            try { if (File.Exists(FilePath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(FilePath)) as object[]; if (a != null) list = a.OfType<Dictionary<string, object>>().ToList(); } } catch { }
            return list;
        }
        static void Save() { try { var tmp = FilePath + ".tmp"; File.WriteAllText(tmp, Program.Json.Serialize(list)); if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath); } catch (Exception ex) { Log.Write("Object log: " + ex.Message); } }
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static string Diff(Dictionary<string, object> a, Dictionary<string, object> b)
        {
            if (a == null || b == null) return "";
            var parts = new List<string>();
            if (S(a, "comment") != S(b, "comment")) parts.Add("comment “" + S(a, "comment") + "” → “" + S(b, "comment") + "”");
            if (S(a, "sym") != S(b, "sym")) parts.Add("symbol " + S(a, "sym") + " → " + S(b, "sym"));
            double da, db, oa, ob; double.TryParse(S(a, "lat"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out da); double.TryParse(S(b, "lat"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out db);
            double.TryParse(S(a, "lon"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out oa); double.TryParse(S(b, "lon"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ob);
            if (Math.Abs(da - db) > 0.00005 || Math.Abs(oa - ob) > 0.00005) parts.Add("moved");
            if (S(a, "every") != S(b, "every")) parts.Add("every " + S(a, "every") + " → " + S(b, "every") + " min");
            if (S(a, "via") != S(b, "via")) parts.Add("sent by " + S(b, "via"));
            return string.Join(", ", parts);
        }
        static Dictionary<string, object> Snap(Dictionary<string, object> o)
        {
            if (o == null) return null; var d = new Dictionary<string, object>();
            foreach (var k in new[] { "name", "lat", "lon", "sym", "comment", "path", "every", "from", "via", "nc", "taken" }) if (o.ContainsKey(k) && o[k] != null) d[k] = o[k];
            return d;
        }
        // action: created, changed, removed, takenOver, restored. by*: who made the change; owner*: whose object it is.
        public static Dictionary<string, object> Add(string action, string name, Dictionary<string, object> before, Dictionary<string, object> after, string byName, string byCall, string byId, string ownerCall, string ownerId, string note)
        {
            var e = new Dictionary<string, object> {
                { "id", (Links.MyIdPublic ?? "local") + ":" + Jobs.Now().ToString("x") + ":" + Guid.NewGuid().ToString("N").Substring(0, 6) }, { "ts", Jobs.Now() },
                { "action", action }, { "name", name }, { "byName", byName ?? "" }, { "byCall", byCall ?? "" }, { "byId", byId ?? "" },
                { "ownerCall", ownerCall ?? "" }, { "ownerId", ownerId ?? "" }, { "ownerName", Links.NameOfPublic(ownerId) ?? "" },
                { "before", Snap(before) }, { "after", Snap(after) }, { "changes", action == "changed" || action == "takenOver" ? Diff(before, after) : "" }, { "note", note ?? "" } };
            Store(e); Links.ShareObjLog(e);
            return e;
        }
        public static void Store(Dictionary<string, object> e)
        {
            lock (gate)
            {
                var l = L(); if (l.Any(x => S(x, "id") == S(e, "id"))) return;
                l.Add(e); long cut = Jobs.Now() - 7L * 86400000; l.RemoveAll(x => { long t; return long.TryParse(S(x, "ts"), out t) && t < cut; });
                if (l.Count > 2000) l.RemoveRange(0, l.Count - 2000);
                Save();
            }
            Events.Publish(new Dictionary<string, object> { { "type", "objLog" }, { "entry", e } });
        }
        public static Dictionary<string, object> Find(string id) { lock (gate) return L().FirstOrDefault(x => S(x, "id") == id); }
        public static List<Dictionary<string, object>> Recent() { lock (gate) return L().OrderByDescending(x => S(x, "ts").PadLeft(15, '0')).Take(300).ToList(); }
    }

    // Position history for playback: everything heard on the map, kept for historyDays (default 7) in daily files.
    // Lines: ms <tab> key <tab> data. key is the map's key: a callsign, "obj:NAME", "ac:HEX" or "sh:MMSI".
    // APRS keeps the raw packet; aircraft and ships keep a sampled position (every 15 and 30 seconds).
    static class History
    {
        static readonly object gate = new object();
        static readonly List<string> pending = new List<string>();
        static readonly Dictionary<string, long> lastAt = new Dictionary<string, long>();
        static readonly Dictionary<string, string> lastLine = new Dictionary<string, string>();
        static Timer timer; static DateTime pruned = DateTime.MinValue;
        public static string Dir { get { return Path.Combine(Program.AppDataDir, "history"); } }
        public static int Days { get { int d; return int.TryParse(Settings.Get("historyDays"), out d) && d >= 1 && d <= 90 ? d : 7; } }
        public static void Init() { try { Directory.CreateDirectory(Dir); } catch { } timer = new Timer(_ => Flush(), null, 5000, 5000); }
        static void Put(long ms, string key, string data)
        {
            if (Demo.Playing || string.IsNullOrEmpty(key)) return;
            lock (gate) { pending.Add(ms + "\t" + key.Replace("\t", " ") + "\t" + data.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ")); if (pending.Count > 50000) pending.RemoveRange(0, 10000); }
        }
        public static void Aprs(string line, long ms)
        {
            if (string.IsNullOrEmpty(line)) return;
            string k = IsCache.Key(line); if (k == null) return;
            string info = line.Substring(line.IndexOf(':') + 1);
            lock (gate) { string prev; long t; if (lastLine.TryGetValue(k, out prev) && prev == info && lastAt.TryGetValue(k, out t) && ms - t < 60000) return; lastLine[k] = info; lastAt[k] = ms; }
            Put(ms, k, "a " + line);
        }
        public static void Sample(string key, long ms, int everyMs, Dictionary<string, object> d)
        {
            lock (gate) { long t; if (lastAt.TryGetValue(key, out t) && ms - t < everyMs) return; lastAt[key] = ms; }
            Put(ms, key, "j " + Program.Json.Serialize(d));
        }
        static string FileFor(DateTime utcDay) { return Path.Combine(Dir, utcDay.ToString("yyyy-MM-dd") + ".tsv"); }
        static void Flush()
        {
            List<string> l; lock (gate) { if (pending.Count == 0) { Prune(); return; } l = new List<string>(pending); pending.Clear(); if (lastAt.Count > 200000) { lastAt.Clear(); lastLine.Clear(); } }
            try
            {
                Directory.CreateDirectory(Dir);
                foreach (var g in l.GroupBy(x => new DateTime(1970, 1, 1).AddMilliseconds(long.Parse(x.Substring(0, x.IndexOf('\t')))).Date))
                    File.AppendAllLines(FileFor(g.Key), g, Encoding.UTF8);
            }
            catch (Exception ex) { Log.Write("History: " + ex.Message); }
            Prune();
        }
        static void Prune()
        {
            if ((DateTime.UtcNow - pruned).TotalHours < 6) return; pruned = DateTime.UtcNow;
            try { var cut = DateTime.UtcNow.Date.AddDays(-Days); foreach (var f in Directory.GetFiles(Dir, "*.tsv")) { DateTime d; if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) && d < cut) File.Delete(f); } }
            catch { }
        }
        // Entries for the given keys between from and to (ms), oldest first, at most max.
        public static Dictionary<string, object> Query(HashSet<string> keys, long from, long to, int max)
        {
            Flush();
            var outl = new List<object>(); long oldest = 0; bool cut = false;
            try
            {
                var files = Directory.Exists(Dir) ? Directory.GetFiles(Dir, "*.tsv").OrderBy(x => x).ToList() : new List<string>();
                if (files.Count > 0) { DateTime d0; if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(files[0]), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d0)) oldest = (long)(d0 - new DateTime(1970, 1, 1)).TotalMilliseconds; }
                var e0 = new DateTime(1970, 1, 1);
                foreach (var f in files)
                {
                    DateTime d; if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) continue;
                    long dStart = (long)(d - e0).TotalMilliseconds, dEnd = dStart + 86400000;
                    if (dEnd < from || dStart > to) continue;
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var rd = new StreamReader(fs, Encoding.UTF8))
                    {
                        string ln;
                        while ((ln = rd.ReadLine()) != null)
                        {
                            int a = ln.IndexOf('\t'); if (a < 0) continue; int b = ln.IndexOf('\t', a + 1); if (b < 0) continue;
                            string key = ln.Substring(a + 1, b - a - 1); if (keys != null && !keys.Contains(key)) continue;
                            long ms; if (!long.TryParse(ln.Substring(0, a), out ms) || ms < from || ms > to) continue;
                            outl.Add(new object[] { ms, key, ln.Substring(b + 1) });
                            if (outl.Count >= max) { cut = true; break; }
                        }
                    }
                    if (cut) break;
                }
            }
            catch (Exception ex) { Log.Write("History: " + ex.Message); }
            return new Dictionary<string, object> { { "entries", outl }, { "oldest", oldest }, { "days", Days }, { "cut", cut } };
        }
    }

    static class IsCache
    {
        public static List<KeyValuePair<string, KeyValuePair<long, string>>> Snapshot() { lock (gate) return latest.ToList(); }

        static readonly object gate = new object();
        static readonly Dictionary<string, KeyValuePair<long, string>> latest = new Dictionary<string, KeyValuePair<long, string>>();
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "aprsis-cache.txt"); } }
        static Timer timer; static bool dirty;
        const int MaxEntries = 30000;

        public static void Init()
        {
            try
            {
                if (File.Exists(FilePath))
                    foreach (var l in File.ReadAllLines(FilePath))
                    {
                        int tab = l.IndexOf('\t'); long ts;
                        if (tab > 0 && long.TryParse(l.Substring(0, tab), out ts)) { string line = l.Substring(tab + 1); string k = Key(line); if (k != null) latest[k] = new KeyValuePair<long, string>(ts, line); }
                    }
            }
            catch (Exception ex) { Log.Write("APRS-IS cache: " + ex.Message); }
            timer = new Timer(_ => Save(), null, 60000, 60000);
        }

        // Station callsign, or "obj:NAME" for objects and items; null for packets without a position.
        public static string Key(string line)
        {
            int c = line.IndexOf(':'), gt = line.IndexOf('>');
            if (c < 0 || gt < 1 || gt > c || c + 1 >= line.Length) return null;
            string info = line.Substring(c + 1);
            char t = info[0];
            if (t == '}') return Key(info.Substring(1));
            if (t == ';' && info.Length >= 11) return "obj:" + info.Substring(1, 9).TrimEnd();
            if (t == ')') { int e = info.IndexOfAny(new[] { '!', '_' }, 1); return e > 1 && e <= 10 ? "obj:" + info.Substring(1, e - 1).Trim() : null; }
            if ("!=/@`'\x1c\x1d".IndexOf(t) >= 0) return line.Substring(0, gt).TrimEnd('*');
            return null;
        }

        public static void Add(string line, long ts)
        {
            History.Aprs(line, ts); try { ObjectBeacons.CheckHeard(line); } catch { }
            string k = Key(line); if (k == null) return;
            lock (gate)
            {
                latest[k] = new KeyValuePair<long, string>(ts, line); dirty = true;
                if (latest.Count > MaxEntries) foreach (var old in latest.OrderBy(x => x.Value.Key).Take(latest.Count - MaxEntries).Select(x => x.Key).ToList()) latest.Remove(old);
            }
        }

        public static List<object> Since(long minTs)
        {
            lock (gate) return latest.Values.Where(v => v.Key >= minTs).OrderBy(v => v.Key).Select(v => (object)new Dictionary<string, object> { { "ts", v.Key }, { "line", v.Value } }).ToList();
        }

        public static void Save()
        {
            List<KeyValuePair<long, string>> snap;
            lock (gate) { if (!dirty) return; dirty = false; long cut = Jobs.Now() - 48L * 3600 * 1000; snap = latest.Values.Where(v => v.Key >= cut).ToList(); }
            try
            {
                var sb = new StringBuilder();
                foreach (var v in snap) sb.Append(v.Key).Append('\t').Append(v.Value.Replace("\r", "").Replace("\n", "")).Append('\n');
                File.WriteAllText(FilePath + ".tmp", sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(FilePath + ".tmp", FilePath);
            }
            catch { }
        }
    }

    // Stations and objects heard on the radio, kept like the APRS-IS ones so a new window (the pop-out map) or a restart shows them.
    static class RfCache
    {
        public static List<KeyValuePair<string, KeyValuePair<long, string>>> Snapshot() { lock (gate) return latest.ToList(); }

        static readonly object gate = new object();
        static readonly Dictionary<string, KeyValuePair<long, string>> latest = new Dictionary<string, KeyValuePair<long, string>>();
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "radio-cache.txt"); } }
        static Timer timer; static bool dirty;
        const int MaxEntries = 10000;

        public static void Init()
        {
            try
            {
                if (File.Exists(FilePath))
                    foreach (var l in File.ReadAllLines(FilePath))
                    {
                        int tab = l.IndexOf('\t'); long ts;
                        if (tab > 0 && long.TryParse(l.Substring(0, tab), out ts)) { string line = l.Substring(tab + 1); string k = Key(line); if (k != null) latest[k] = new KeyValuePair<long, string>(ts, line); }
                    }
            }
            catch (Exception ex) { Log.Write("Radio cache: " + ex.Message); }
            timer = new Timer(_ => Save(), null, 60000, 60000);
        }

        // Same keys as the APRS-IS cache.
        public static string Key(string line) { return IsCache.Key(line); }
        static string KeyUnused(string line)
        {
            int c = line.IndexOf(':'), gt = line.IndexOf('>');
            if (c < 0 || gt < 1 || gt > c || c + 1 >= line.Length) return null;
            string info = line.Substring(c + 1);
            char t = info[0];
            if (t == '}') return Key(info.Substring(1));
            if (t == ';' && info.Length >= 11) return "obj:" + info.Substring(1, 9).TrimEnd();
            if (t == ')') { int e = info.IndexOfAny(new[] { '!', '_' }, 1); return e > 1 && e <= 10 ? "obj:" + info.Substring(1, e - 1).Trim() : null; }
            if ("!=/@`'\x1c\x1d".IndexOf(t) >= 0) return line.Substring(0, gt).TrimEnd('*');
            return null;
        }

        public static void Add(string line, long ts)
        {
            History.Aprs(line, ts); try { ObjectBeacons.CheckHeard(line); } catch { }
            string k = Key(line); if (k == null) return;
            lock (gate)
            {
                latest[k] = new KeyValuePair<long, string>(ts, line); dirty = true;
                if (latest.Count > MaxEntries) foreach (var old in latest.OrderBy(x => x.Value.Key).Take(latest.Count - MaxEntries).Select(x => x.Key).ToList()) latest.Remove(old);
            }
        }

        public static List<object> Since(long minTs)
        {
            lock (gate) return latest.Values.Where(v => v.Key >= minTs).OrderBy(v => v.Key).Select(v => (object)new Dictionary<string, object> { { "ts", v.Key }, { "line", v.Value } }).ToList();
        }

        public static void Save()
        {
            List<KeyValuePair<long, string>> snap;
            lock (gate) { if (!dirty) return; dirty = false; long cut = Jobs.Now() - 48L * 3600 * 1000; snap = latest.Values.Where(v => v.Key >= cut).ToList(); }
            try
            {
                var sb = new StringBuilder();
                foreach (var v in snap) sb.Append(v.Key).Append('\t').Append(v.Value.Replace("\r", "").Replace("\n", "")).Append('\n');
                File.WriteAllText(FilePath + ".tmp", sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(FilePath + ".tmp", FilePath);
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- ADS-B aircraft from a local feeder (dump1090 and similar)
    // Port 30003 (BaseStation/SBS): decoded positions, one CSV line per message.
    // Port 30002 (raw): Mode S frames like "*8D4840D6202CC371C32CE0576098;" that we decode ourselves (DF17/18).
    class Aircraft
    {
        public Dictionary<string, object> Ev;   // what the page was last sent about it (the shared map draws from the same)
        public string Hex, Call = "";
        public double Lat = double.NaN, Lon = double.NaN;
        public int Alt = int.MinValue, Speed = -1, Track = -1;
        public DateTime Seen, PosTime;
        public bool Dirty;
        public string Role = "", RoleCall; public bool RoleReg;
        public DateTime[] BandTime = new DateTime[2];   // [0] 1090 MHz, [1] 978 MHz UAT
        public string FieldSrc = ""; public DateTime FieldTime;
        public string Cat = "";                         // ADS-B emitter category: A1 light ... A7 rotorcraft, B1 glider, B2 balloon...
        public string TypeCode = "", TypeDesc = "";      // ICAO type designator (E145, H60...) from the feed, if it sends one
        public int VRate = int.MinValue; public DateTime VRateTime;   // vertical rate, feet per minute (+ climbing), and when it was heard
        public int Ground = -1; public DateTime GroundTime;          // 1 on the ground, 0 airborne, -1 unknown
        public string Squawk = "", Emerg = "";              // Mode A code, and the ADS-B emergency state (general, unlawful, nordo, lifeguard, minfuel, downed) // which source last set callsign/altitude/speed, so two sources don't fight
        public DateTime DirectTime;                     // last heard from the aircraft itself (not a TIS-B / ADS-R rebroadcast)
        public bool Rebroadcast;                        // only known from ground rebroadcasts
        // raw CPR halves: [0] even, [1] odd
        public int[] CprLat = new int[2], CprLon = new int[2];
        public DateTime[] CprTime = new DateTime[2];
    }

    static class Adsb
    {
        // The page's aircraft picture for one aircraft: its family shape, in its color (emergency, Coast Guard, police
        // and fire, medical, military, registered or airline, or the usual amber).
        public static string IconName(Aircraft a)
        {
            bool icao = a.Hex.Length == 6;
            var reg = icao ? AcRegistry.Find(a.Hex) : null;
            string n = reg != null ? reg[0] : icao ? AcRegistry.NNumber(a.Hex) : null;
            var ty = TypeOf(a);
            string k0 = KindOf(a.Cat, reg, a.Call), fam = FamilyOf(ty != null ? ty[0] : "", ty != null ? ty[1] : "", a.Call, k0);
            fam = HeliRefine(fam, ty != null ? ty[0] : "", reg != null ? reg[2] : null);
            if (string.IsNullOrEmpty(fam) || !MapIcons.Has("ac-" + fam + "-amber")) fam = k0 == "heli" ? "heli" : k0 == "small" ? "small" : "large";
            string role = a.Role ?? "", call = (a.Call ?? "").Trim();
            string col = (!string.IsNullOrEmpty(a.Emerg) && a.Emerg != "none") || a.Squawk == "7500" || a.Squawk == "7600" || a.Squawk == "7700" ? "emg"
                : role == "cg" ? "cg" : role == "law" || role == "fire" ? "red" : role == "med" ? "med" : role == "mil" ? "gray"
                : System.Text.RegularExpressions.Regex.IsMatch(call, @"^[A-Z]{3}\d") || n != null ? "white" : "amber";
            return "ac-" + fam + "-" + col;
        }

        public static List<Aircraft> Snapshot() { lock (gate) return planes.Values.ToList(); }

        static readonly object gate = new object();
        static readonly Dictionary<string, Aircraft> planes = new Dictionary<string, Aircraft>();
        static volatile bool want;
        static int gen;
        static TcpClient client;
        static Timer pub;
        public static string State = "off", Detail = "";
        public static long Messages;

        public static string Source { get { var v = Settings.Get("adsbSource"); return v == "sdr" ? "sdr" : v == "off" ? "off" : "remote"; } }
        public static string Host { get { return Source == "sdr" ? "127.0.0.1" : Settings.Get("adsbHost") ?? "127.0.0.1"; } }
        public static int Port { get { if (Source == "sdr") return 30003; int p; return int.TryParse(Settings.Get("adsbPort"), out p) && p > 0 ? p : 30003; } }
        public static string Mode { get { return Source == "sdr" ? "sbs" : Settings.Get("adsbMode") == "raw" ? "raw" : "sbs"; } }
        public static bool On { get { return Settings.Get("adsb") == "true"; } }

        public static void Configure(bool on, string host, int port, string mode)
        {
            if (!string.IsNullOrEmpty(host)) Settings.Set("adsbHost", host.Trim());
            if (port > 0) Settings.Set("adsbPort", port.ToString());
            if (mode == "raw" || mode == "sbs") Settings.Set("adsbMode", mode);
            if (Source == "off" && !Feeds.Any()) on = false;
            Settings.Set("adsb", on ? "true" : "false");
            if (on) Restart(); else Stop();
        }
        public static void Reclassify() { lock (gate) foreach (var a in planes.Values) { a.RoleCall = null; a.Dirty = true; } }
        public static void Touch(string hex) { lock (gate) { Aircraft a; if (planes.TryGetValue(hex, out a)) a.Dirty = true; } }
        // The Highlight button in an aircraft's window: add or remove its line in your own tags.
        public static void SetTag(string hex, string role)
        {
            hex = (hex ?? "").ToUpperInvariant();
            var lines = (Settings.Get("acRoles") ?? "").Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Trim().Length > 0)
                .Where(x => { var p = x.Trim().Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries); return p.Length == 0 || p[0].ToUpperInvariant() != hex; }).ToList();
            if (!string.IsNullOrEmpty(role)) lines.Add(hex + " " + role);
            Settings.Set("acRoles", string.Join("\n", lines));
        }
        public static void AutoStart() { if (pub == null) pub = new Timer(_ => Publish(), null, 2000, 2000); if (On) Restart(); }

        static void Stop()
        {
            lock (gate) { want = false; gen++; try { if (client != null) client.Close(); } catch { } planes.Clear(); }
            SetState("off", "");
            Feeds.StopAll();
        }
        public static DateTime LastData = DateTime.MinValue;
        public static void Reconnect() { Restart(); }
        static void Restart()
        {
            int g; lock (gate) { want = Source != "off"; g = ++gen; try { if (client != null) client.Close(); } catch { } planes.Clear(); }
            if (Source != "off") new Thread(() => Loop(g)) { IsBackground = true, Name = "adsb" }.Start(); else SetState("off", "");
            Feeds.StartAll();
        }
        static void SetState(string st, string d)
        {
            State = st; Detail = d;
            Events.Publish(new Dictionary<string, object> { { "type", "adsbStatus" }, { "state", st }, { "detail", d }, { "ts", Jobs.Now() } }, true);
        }

        static void Loop(int g)
        {
            int wait = 3;
            while (want && g == gen)
            {
                string host = Host, mode = Mode; int port = Port;
                try
                {
                    SetState("connecting", host + ":" + port);
                    var c = new TcpClient();
                    lock (gate) { if (g != gen) return; client = c; }
                    var ar = c.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new Exception("no answer from " + host + ":" + port);
                    c.EndConnect(ar); Net.KeepAlive(c);
                    c.ReceiveTimeout = 120000;
                    var rd = new StreamReader(c.GetStream(), Encoding.ASCII);
                    SetState("connected", host + ":" + port + (mode == "raw" ? " (raw)" : ""));
                    Log.Write("ADS-B: connected to " + host + ":" + port + " (" + mode + ")");
                    wait = 3;
                    string line;
                    while (want && g == gen && (line = rd.ReadLine()) != null)
                    {
                        Messages++; LastData = DateTime.UtcNow;
                        try { if (mode == "raw") Raw(line); else Sbs(line); } catch { }
                    }
                    if (want && g == gen) throw new Exception("the feeder closed the connection");
                }
                catch (Exception ex)
                {
                    if (want && g == gen)
                    {
                        string msg = ex is SocketException ? "nothing is listening on " + host + ":" + port : ex.Message;
                        SetState("error", msg); Log.Write("ADS-B: " + msg);
                    }
                }
                finally { lock (gate) { try { if (client != null) client.Close(); } catch { } client = null; } }
                if (!want || g != gen) break;
                for (int i = 0; i < wait * 10 && want && g == gen; i++) Thread.Sleep(100);
                wait = Math.Min(wait * 2, 60);
            }
        }

        static void Heard(Aircraft a, int band, bool direct) { Heard(a, band, direct, "tcp" + band); }
        static void Heard(Aircraft a, int band, bool direct, string src)
        {
            var now = DateTime.UtcNow;
            if (src.StartsWith("tcp")) { a.FieldSrc = src; a.FieldTime = now; }
            if ((now - a.BandTime[band]).TotalSeconds > 60) a.Dirty = true;   // a band newly heard changes the tag
            a.BandTime[band] = now;
            if (direct) { if (a.Rebroadcast) a.Dirty = true; a.DirectTime = now; a.Rebroadcast = false; }
        }
        static Aircraft Get(string hex)
        {
            Aircraft a;
            if (!planes.TryGetValue(hex, out a)) planes[hex] = a = new Aircraft { Hex = hex };
            a.Seen = DateTime.UtcNow;
            return a;
        }

        public static void Sbs(string line) { Sbs(line, 0); }
        public static void Sbs(string line, int band)
        {
            var f = line.Split(new[] { ',' });
            if (f.Length < 16 || f[0] != "MSG" || f[4].Length != 6) return;
            if (band == 0) Links.OnSbs(line);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            lock (gate)
            {
                var a = Get(f[4].ToUpperInvariant());
                Heard(a, band, true);
                if (f[10].Trim().Length > 0) { a.Call = f[10].Trim(); a.Dirty = true; }
                int alt; if (int.TryParse(f[11], out alt)) { a.Alt = alt; a.Dirty = true; }
                double v;
                if (double.TryParse(f[12], System.Globalization.NumberStyles.Float, inv, out v)) { a.Speed = (int)Math.Round(v); a.Dirty = true; }
                if (double.TryParse(f[13], System.Globalization.NumberStyles.Float, inv, out v)) { a.Track = (int)Math.Round(v) % 360; a.Dirty = true; }
                double la, lo;
                if (double.TryParse(f[14], System.Globalization.NumberStyles.Float, inv, out la) && double.TryParse(f[15], System.Globalization.NumberStyles.Float, inv, out lo) && (la != 0 || lo != 0))
                { a.Lat = la; a.Lon = lo; a.PosTime = DateTime.UtcNow; a.Dirty = true; }
                int vr; if (f.Length > 16 && int.TryParse(f[16].Trim(), out vr)) { if (vr != a.VRate) a.Dirty = true; a.VRate = vr; a.VRateTime = DateTime.UtcNow; }
                if (f[1] == "2") SetGround(a, 1);
                else if (f.Length > 21) { var g = f[21].Trim(); if (g == "-1" || g == "1") SetGround(a, 1); else if (g == "0" && (f[1] == "3" || f[1] == "4")) SetGround(a, 0); }
                if (f.Length > 17) { var sq = f[17].Trim(); if (System.Text.RegularExpressions.Regex.IsMatch(sq, @"^[0-7]{4}$") && sq != a.Squawk) { a.Squawk = sq; a.Dirty = true; } }
                if (f.Length > 19 && f[1] == "6") { var em = f[19].Trim(); string e2 = em == "-1" || em == "1" ? "general" : em == "0" ? "" : a.Emerg; if (e2 != a.Emerg) { a.Emerg = e2; a.Dirty = true; } }
            }
        }

        // ---- raw Mode S
        static readonly string Chars = "#ABCDEFGHIJKLMNOPQRSTUVWXYZ##### ###############0123456789######";

        public static bool CrcOk(byte[] m)
        {
            // CRC-24 over all 112 bits with generator 0xFFF409 (plus the leading 1); a good frame leaves 0.
            uint gen = 0x1FFF409; ulong reg = 0;
            int bits = m.Length * 8;
            for (int i = 0; i < bits; i++)
            {
                reg = (reg << 1) | (ulong)((m[i / 8] >> (7 - i % 8)) & 1);
                if ((reg & 0x1000000) != 0) reg ^= gen;
            }
            return (reg & 0xFFFFFF) == 0;
        }

        public static void Raw(string line) { Raw(line, 0); }
        public static void Raw(string line, int band)
        {
            string t = line.Trim();
            if (t.StartsWith("@") && t.Length > 13) t = t.Substring(13);       // "@" + 12-digit timestamp (mlat format)
            else if (t.StartsWith("*")) t = t.Substring(1);
            else return;
            t = t.TrimEnd(';');
            if (t.Length != 28) return;                                          // only 112-bit extended squitters carry ADS-B
            var m = new byte[14];
            for (int i = 0; i < 14; i++) m[i] = Convert.ToByte(t.Substring(i * 2, 2), 16);
            int df = m[0] >> 3;
            if (df != 17 && !(df == 18 && (m[0] & 7) == 0)) return;
            if (!CrcOk(m)) return;
            string hex = t.Substring(2, 6).ToUpperInvariant();
            ulong me = 0; for (int i = 4; i < 11; i++) me = (me << 8) | m[i];
            Func<int, int, int> bitsOf = (a, b) => (int)((me >> (56 - b)) & ((1UL << (b - a + 1)) - 1));
            int tc = bitsOf(1, 5);
            lock (gate)
            {
                var ac = Get(hex);
                Heard(ac, band, true);
                if (tc >= 1 && tc <= 4)
                {
                    var sb = new StringBuilder();
                    for (int i = 0; i < 8; i++) sb.Append(Chars[bitsOf(9 + i * 6, 14 + i * 6)]);
                    string call = sb.ToString().Replace("#", "").Trim();
                    if (call.Length > 0) { ac.Call = call; ac.Dirty = true; }
                    int ca = bitsOf(6, 8);   // emitter category: type code 4 = set A, 3 = B, 2 = C
                    if (ca > 0 && tc >= 2) { string cat = (tc == 4 ? "A" : tc == 3 ? "B" : "C") + ca; if (cat != ac.Cat) { ac.Cat = cat; ac.Dirty = true; } }
                }
                else if (tc >= 5 && tc <= 8) SetGround(ac, 1);   // surface position message
                else if ((tc >= 9 && tc <= 18) || (tc >= 20 && tc <= 22))
                {
                    SetGround(ac, 0);
                    int a12 = bitsOf(9, 20);
                    if (tc <= 18 && (a12 & 0x10) != 0) { int n = ((a12 & 0xFE0) >> 1) | (a12 & 0xF); ac.Alt = n * 25 - 1000; ac.Dirty = true; }
                    int odd = bitsOf(22, 22);
                    ac.CprLat[odd] = bitsOf(23, 39); ac.CprLon[odd] = bitsOf(40, 56); ac.CprTime[odd] = DateTime.UtcNow;
                    double la, lo;
                    bool haveRef = !double.IsNaN(ac.Lat) && (DateTime.UtcNow - ac.PosTime).TotalSeconds < 30;
                    if (haveRef && CprLocal(ac.Lat, ac.Lon, odd, ac.CprLat[odd] / 131072.0, ac.CprLon[odd] / 131072.0, out la, out lo) && Dist(la, lo, ac.Lat, ac.Lon) < 30)
                    { ac.Lat = la; ac.Lon = lo; ac.PosTime = DateTime.UtcNow; ac.Dirty = true; }
                    else if (Math.Abs((ac.CprTime[0] - ac.CprTime[1]).TotalSeconds) < 10 && ac.CprTime[0] != DateTime.MinValue && ac.CprTime[1] != DateTime.MinValue
                             && CprGlobal(ac.CprLat[0] / 131072.0, ac.CprLon[0] / 131072.0, ac.CprLat[1] / 131072.0, ac.CprLon[1] / 131072.0, odd, out la, out lo))
                    { ac.Lat = la; ac.Lon = lo; ac.PosTime = DateTime.UtcNow; ac.Dirty = true; }
                }
                else if (tc == 28 && bitsOf(6, 8) == 1)
                {
                    // Emergency / priority status with the Mode A code (13-bit identity, order C1 A1 C2 A2 C4 A4 X B1 D1 B2 D2 B4 D4).
                    int st = bitsOf(9, 11), id = bitsOf(12, 24);
                    Func<int, int> bit = i => (id >> (12 - i)) & 1;
                    int A = bit(1) | bit(3) << 1 | bit(5) << 2, B = bit(7) | bit(9) << 1 | bit(11) << 2, C = bit(0) | bit(2) << 1 | bit(4) << 2, D = bit(8) | bit(10) << 1 | bit(12) << 2;
                    string sq = "" + A + B + C + D;
                    string em = new[] { "", "general", "lifeguard", "minfuel", "nordo", "unlawful", "downed", "" }[st];
                    if (sq != ac.Squawk || em != ac.Emerg) { ac.Squawk = sq; ac.Emerg = em; ac.Dirty = true; }
                }
                else if (tc == 19)
                {
                    int st = bitsOf(6, 8);
                    if (st == 1 || st == 2)
                    {
                        int dew = bitsOf(14, 14), vew = bitsOf(15, 24) - 1, dns = bitsOf(25, 25), vns = bitsOf(26, 35) - 1;
                        if (vew >= 0 && vns >= 0)
                        {
                            int k = st == 2 ? 4 : 1;
                            double ve = (dew == 1 ? -vew : vew) * k, vn = (dns == 1 ? -vns : vns) * k;
                            ac.Speed = (int)Math.Round(Math.Sqrt(ve * ve + vn * vn));
                            ac.Track = (int)Math.Round((Math.Atan2(ve, vn) * 180 / Math.PI + 360) % 360) % 360;
                            ac.Dirty = true;
                        }
                    }
                    if (st >= 1 && st <= 4)
                    {
                        int svr = bitsOf(37, 37), vr = bitsOf(38, 46);
                        if (vr > 0) { int fpm = (vr - 1) * 64 * (svr == 1 ? -1 : 1); if (fpm != ac.VRate) ac.Dirty = true; ac.VRate = fpm; ac.VRateTime = DateTime.UtcNow; }
                        SetGround(ac, 0);
                    }
                }
            }
        }

        static void SetGround(Aircraft a, int g) { if (g != a.Ground) a.Dirty = true; a.Ground = g; a.GroundTime = DateTime.UtcNow; }
        static double Mod(double a, double b) { double r = a % b; return r < 0 ? r + b : r; }
        public static int NL(double lat)
        {
            if (Math.Abs(lat) < 1e-9) return 59;
            if (Math.Abs(Math.Abs(lat) - 87) < 1e-9) return 2;
            if (Math.Abs(lat) > 87) return 1;
            double a = 1 - Math.Cos(Math.PI / 30);
            double b = Math.Pow(Math.Cos(Math.PI / 180 * Math.Abs(lat)), 2);
            return (int)Math.Floor(2 * Math.PI / Math.Acos(1 - a / b));
        }
        public static bool CprGlobal(double latE, double lonE, double latO, double lonO, int newest, out double lat, out double lon)
        {
            lat = lon = 0;
            double dE = 360.0 / 60, dO = 360.0 / 59;
            double j = Math.Floor(59 * latE - 60 * latO + 0.5);
            double rE = dE * (Mod(j, 60) + latE), rO = dO * (Mod(j, 59) + latO);
            if (rE >= 270) rE -= 360; if (rO >= 270) rO -= 360;
            if (NL(rE) != NL(rO)) return false;
            lat = newest == 0 ? rE : rO;
            int nl = NL(lat);
            int ni = Math.Max(nl - newest, 1);
            double m = Math.Floor(lonE * (nl - 1) - lonO * nl + 0.5);
            lon = 360.0 / ni * (Mod(m, ni) + (newest == 0 ? lonE : lonO));
            if (lon >= 180) lon -= 360;
            return Math.Abs(lat) <= 90;
        }
        public static bool CprLocal(double refLat, double refLon, int odd, double cLat, double cLon, out double lat, out double lon)
        {
            double dLat = 360.0 / (60 - odd);
            double j = Math.Floor(refLat / dLat) + Math.Floor(0.5 + Mod(refLat, dLat) / dLat - cLat);
            lat = dLat * (j + cLat);
            int ni = Math.Max(NL(lat) - odd, 1);
            double dLon = 360.0 / ni;
            double m = Math.Floor(refLon / dLon) + Math.Floor(0.5 + Mod(refLon, dLon) / dLon - cLon);
            lon = dLon * (m + cLon);
            if (lon >= 180) lon -= 360;
            return Math.Abs(lat) <= 90;
        }
        static double Dist(double a, double b, double c, double d)
        {
            double r = Math.PI / 180, x = Math.Sin((c - a) * r / 2), y = Math.Sin((d - b) * r / 2);
            return 2 * 6371 * Math.Asin(Math.Sqrt(x * x + Math.Cos(a * r) * Math.Cos(c * r) * y * y));
        }

        // One aircraft.json (dump1090-fa, dump978-fa / skyaware978, readsb, tar1090). band 1 = 978 MHz UAT.
        // Returns how many aircraft with a recent position it held.
        public static int Json(string text, int band) { return Json(text, band, "json" + band); }
        public static int Json(string text, int band, string src)
        {
            var root = Program.Json.DeserializeObject(text) as Dictionary<string, object>;
            if (root == null) throw new Exception("not an aircraft.json file");
            object lo; var list = root.TryGetValue("aircraft", out lo) ? lo as object[] : null;
            if (list == null) throw new Exception("no aircraft list in the reply");
            var now = DateTime.UtcNow; int count = 0;
            Func<Dictionary<string, object>, string, double> num = (d, k) => { object v; if (d.TryGetValue(k, out v) && v != null && !(v is string)) { try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { } } return double.NaN; };
            lock (gate)
            {
                foreach (var o in list)
                {
                    var d = o as Dictionary<string, object>; if (d == null) continue;
                    object hv; if (!d.TryGetValue("hex", out hv) || hv == null) continue;
                    string hex = hv.ToString().Trim().ToUpperInvariant();
                    if (hex.Length < 6 || hex.Length > 7) continue;
                    double seen = num(d, "seen"); if (double.IsNaN(seen)) seen = 0;
                    if (seen > 60) continue;
                    object tv; string type = d.TryGetValue("type", out tv) && tv != null ? tv.ToString() : "";
                    if (type == "uat") band = 1;
                    bool rebroadcast = type.StartsWith("tisb") || type.StartsWith("adsr");
                    Aircraft a; bool known = planes.TryGetValue(hex, out a);
                    // A rebroadcast copy of an aircraft we are hearing directly would only add a second, older track.
                    if (rebroadcast && known && (now - a.DirectTime).TotalSeconds < 30) continue;
                    if (!known) { a = planes[hex] = new Aircraft { Hex = hex }; }
                    var heardAt = now.AddSeconds(-seen);
                    if (heardAt > a.Seen) a.Seen = heardAt;
                    if (rebroadcast) { if (!a.Rebroadcast && (now - a.DirectTime).TotalSeconds >= 30) { a.Rebroadcast = true; a.Dirty = true; } }   // the ground station's band says nothing about the aircraft's own
                    else Heard(a, band, true, src);
                    // An emergency is taken from any source; ordinary squawk changes follow the field-source rule below.
                    object sqv; string jsq = d.TryGetValue("squawk", out sqv) && sqv != null ? sqv.ToString().Trim() : "";
                    object emv; string jem = d.TryGetValue("emergency", out emv) && emv != null ? emv.ToString().Trim().ToLowerInvariant() : null;
                    if (jem == "none" || jem == "reserved") jem = "";
                    bool urgent = jsq == "7500" || jsq == "7600" || jsq == "7700" || !string.IsNullOrEmpty(jem);
                    if (urgent) { if (jsq.Length == 4 && jsq != a.Squawk) { a.Squawk = jsq; a.Dirty = true; } if (jem != null && jem != a.Emerg) { a.Emerg = jem; a.Dirty = true; } }
                    object tcv; if (d.TryGetValue("t", out tcv) && tcv != null) { var t = tcv.ToString().Trim().ToUpperInvariant(); if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^[A-Z0-9]{2,4}$") && t != a.TypeCode) { a.TypeCode = t; a.Dirty = true; } }
                    object dv; if (d.TryGetValue("desc", out dv) && dv != null) { var t = dv.ToString().Trim(); if (t.Length > 0 && t != a.TypeDesc) a.TypeDesc = t; }
                    object catv; if (d.TryGetValue("category", out catv) && catv != null) { var cat = catv.ToString().Trim().ToUpperInvariant(); if (System.Text.RegularExpressions.Regex.IsMatch(cat, @"^[A-D][1-7]$") && cat != a.Cat) { a.Cat = cat; a.Dirty = true; } }
                    // Callsign, altitude, speed and track come from one source at a time: keep the one already in use unless it has gone quiet.
                    if (a.FieldSrc != src && (now - a.FieldTime).TotalSeconds < 5) { PosOnly(a, d, num, now, seen, ref count); continue; }
                    a.FieldSrc = src; a.FieldTime = heardAt;
                    if (!urgent) { if (System.Text.RegularExpressions.Regex.IsMatch(jsq, @"^[0-7]{4}$") && jsq != a.Squawk) { a.Squawk = jsq; a.Dirty = true; } if (jem != null && jem != a.Emerg) { a.Emerg = jem; a.Dirty = true; } }
                    object fv; if (d.TryGetValue("flight", out fv) && fv != null) { var c = fv.ToString().Trim(); if (c.Length > 0 && c != a.Call) { a.Call = c; a.Dirty = true; } }
                    object ab; double alt = num(d, "alt_baro");
                    if (double.IsNaN(alt) && d.TryGetValue("alt_baro", out ab) && "ground".Equals(ab)) alt = 0;
                    if (double.IsNaN(alt)) alt = num(d, "alt_geom");
                    if (double.IsNaN(alt)) alt = num(d, "altitude");
                    if (!double.IsNaN(alt) && (int)alt != a.Alt) { a.Alt = (int)alt; a.Dirty = true; }
                    if (d.TryGetValue("alt_baro", out ab) && "ground".Equals(ab)) SetGround(a, 1); else if (!double.IsNaN(num(d, "alt_baro"))) SetGround(a, 0);
                    else { object agv; if (d.TryGetValue("airGround", out agv) && agv != null) { var ag = agv.ToString(); if (ag == "ground" || ag == "G") SetGround(a, 1); else if (ag == "airborne" || ag == "A") SetGround(a, 0); } }
                    double vrj = num(d, "baro_rate"); if (double.IsNaN(vrj)) vrj = num(d, "geom_rate"); if (double.IsNaN(vrj)) vrj = num(d, "vert_rate"); if (double.IsNaN(vrj)) vrj = num(d, "vrt");
                    if (!double.IsNaN(vrj)) { int vi = (int)Math.Round(vrj); if (vi != a.VRate) a.Dirty = true; a.VRate = vi; a.VRateTime = DateTime.UtcNow; }
                    double gs = num(d, "gs"); if (double.IsNaN(gs)) gs = num(d, "speed");
                    if (!double.IsNaN(gs) && (int)Math.Round(gs) != a.Speed) { a.Speed = (int)Math.Round(gs); a.Dirty = true; }
                    double trk = num(d, "track"); if (double.IsNaN(trk)) trk = num(d, "true_heading");
                    if (!double.IsNaN(trk) && (int)Math.Round(trk) % 360 != a.Track) { a.Track = (int)Math.Round(trk) % 360; a.Dirty = true; }
                    PosOnly(a, d, num, now, seen, ref count);
                }
            }
            return count;
        }
        // The freshest position wins, whichever source it came from.
        static void PosOnly(Aircraft a, Dictionary<string, object> d, Func<Dictionary<string, object>, string, double> num, DateTime now, double seen, ref int count)
        {
            double la = num(d, "lat"), ln = num(d, "lon");
            if (double.IsNaN(la) || double.IsNaN(ln) || (la == 0 && ln == 0)) return;
            double sp = num(d, "seen_pos"); if (double.IsNaN(sp)) sp = seen;
            if (sp > 60) return;
            var posAt = now.AddSeconds(-sp);
            if (posAt > a.PosTime) { if (la != a.Lat || ln != a.Lon) a.Dirty = true; a.Lat = la; a.Lon = ln; a.PosTime = posAt; }
            count++;
        }

        // Additional aircraft sources, all merged into the same list by ICAO address.
        public class Feed
        {
            public string Id = "", Type = "json", Url = "", Host = "", State = "off", Detail = "";
            public int Port, Count; public bool Uat, Enabled = true; public DateTime LastOk;
            public int Gen;
            public Dictionary<string, object> ToJson(bool withState)
            {
                var d = new Dictionary<string, object> { { "id", Id }, { "type", Type }, { "url", Url }, { "host", Host }, { "port", Port }, { "uat", Uat }, { "on", Enabled } };
                if (withState) { d["state"] = State; d["detail"] = Detail; d["count"] = Count; d["ago"] = LastOk == DateTime.MinValue ? (object)null : (int)(DateTime.UtcNow - LastOk).TotalSeconds; }
                return d;
            }
        }
        public static class Feeds
        {
            static readonly object fg = new object();
            static List<Feed> list;
            static int runGen;
            static List<Feed> Load()
            {
                if (list != null) return list;
                list = new List<Feed>();
                try
                {
                    var arr = Program.Json.DeserializeObject(Settings.Get("adsbFeeds") ?? "[]") as object[];
                    if (arr != null) foreach (var o in arr) { var f = Parse(o as Dictionary<string, object>); if (f != null) list.Add(f); }
                }
                catch { }
                return list;
            }
            static Feed Parse(Dictionary<string, object> d)
            {
                if (d == null) return null;
                Func<string, string> str = k => { object v; return d.TryGetValue(k, out v) && v != null ? v.ToString().Trim() : ""; };
                var f = new Feed { Id = str("id"), Type = str("type") == "sbs" || str("type") == "raw" || str("type") == "uat978" ? str("type") : "json", Url = str("url"), Host = str("host"), Uat = str("uat") == "True" || str("uat") == "true", Enabled = str("on") != "False" && str("on") != "false" };
                int p; int.TryParse(str("port"), out p); f.Port = p;
                if (f.Id == "") f.Id = Guid.NewGuid().ToString("N").Substring(0, 8);
                if (f.Type == "json")
                {
                    if (f.Url == "") return null;
                    if (!f.Url.Contains("://")) f.Url = "http://" + f.Url;
                    var u = f.Url.ToLowerInvariant();
                    if (!u.StartsWith("http://") && !u.StartsWith("https://") && !(u.StartsWith("file:") && Devices.Fake)) throw new Exception("An aircraft list address must start with http:// or https://.");
                }
                else
                {
                    var h = f.Host;
                    int c = h.LastIndexOf(':'); if (c > 0 && f.Port == 0 && int.TryParse(h.Substring(c + 1), out p)) { f.Host = h.Substring(0, c); f.Port = p; }
                    if (f.Host == "") return null;
                    if (f.Port <= 0 || f.Port > 65535) f.Port = f.Type == "raw" ? 30002 : f.Type == "uat978" ? 30979 : 30003;
                    if (f.Type == "uat978") f.Uat = true;
                }
                return f;
            }
            public static bool Any() { lock (fg) return Load().Any(f => f.Enabled); }
            public static List<object> Snapshot(bool withState) { lock (fg) return Load().Select(f => (object)f.ToJson(withState)).ToList(); }
            public static void Set(object[] arr)
            {
                var fresh = new List<Feed>();
                foreach (var o in arr ?? new object[0]) { var f = Parse(o as Dictionary<string, object>); if (f != null) fresh.Add(f); }
                if (fresh.Count > 8) throw new Exception("At most 8 extra aircraft sources.");
                StopAll();
                lock (fg) list = fresh;
                Settings.Set("adsbFeeds", Program.Json.Serialize(fresh.Select(f => f.ToJson(false)).ToList()));
                Log.Write("ADS-B: " + fresh.Count + " extra source(s): " + string.Join(", ", fresh.Select(f => f.Type == "json" ? f.Url + (f.Uat ? " (UAT)" : "") : f.Host + ":" + f.Port + " (" + f.Type + ")")));
            }
            public static void StopAll() { lock (fg) { runGen++; foreach (var f in Load()) { f.State = "off"; f.Detail = ""; f.Count = 0; } } Changed(); }
            public static void StartAll()
            {
                List<Feed> run; int g;
                lock (fg) { g = ++runGen; run = Load().Where(f => f.Enabled).ToList(); foreach (var f in run) f.Gen = g; }
                foreach (var f in run) { var ff = f; new Thread(() => { if (ff.Type == "json") PollLoop(ff, g); else if (ff.Type == "uat978") UatLoop(ff, g); else TcpLoop(ff, g); }) { IsBackground = true, Name = "adsb-feed" }.Start(); }
                Changed();
            }
            static bool Alive(int g) { return runGen == g; }
            static void St(Feed f, string st, string d) { bool ch = f.State != st || f.Detail != d; f.State = st; f.Detail = d; if (ch) Changed(); }
            public static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "adsbFeeds" }, { "feeds", Snapshot(true) }, { "ts", Jobs.Now() } }, true); }

            static void PollLoop(Feed f, int g)
            {
                int band = f.Uat ? 1 : 0, fails = 0;
                St(f, "connecting", f.Url);
                while (Alive(g))
                {
                    var t0 = DateTime.UtcNow;
                    try
                    {
                        string text;
                        if (f.Url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) text = File.ReadAllText(new Uri(f.Url).LocalPath);
                        else
                        {
                            var rq = (HttpWebRequest)WebRequest.Create(f.Url);
                            rq.Timeout = 5000; rq.ReadWriteTimeout = 5000; rq.UserAgent = "CommsUnit";
                            rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                            if (IsLocal(rq.RequestUri.Host)) rq.Proxy = null;   // a feeder on your own network: no proxy
                            using (var rs = (HttpWebResponse)rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) text = rd.ReadToEnd();
                        }
                        if (!Alive(g)) break;
                        int n = Adsb.Json(text, band, "json:" + f.Id);
                        f.Count = n; f.LastOk = DateTime.UtcNow; fails = 0;
                        if (f.State != "connected") Log.Write("ADS-B: reading " + f.Url);
                        St(f, "connected", f.Url);
                    }
                    catch (Exception ex)
                    {
                        if (!Alive(g)) break;
                        fails++;
                        var we = ex as WebException; var hr = we != null ? we.Response as HttpWebResponse : null;
                        string msg = hr != null ? "the receiver answered " + (int)hr.StatusCode + " " + hr.StatusDescription + " (check the address)" : we != null && we.Status == WebExceptionStatus.Timeout ? "no answer from " + f.Url : ex.Message;
                        if (fails == 1 || fails % 30 == 0) Log.Write("ADS-B: " + f.Url + ": " + msg);
                        St(f, "error", msg);
                    }
                    int wait = fails == 0 ? 1000 : Math.Min(1000 * fails, 15000);
                    int spent = (int)(DateTime.UtcNow - t0).TotalMilliseconds;
                    for (int i = 0; i < Math.Max(wait - spent, 100) / 100 && Alive(g); i++) Thread.Sleep(100);
                }
            }
            static bool IsLocal(string host)
            {
                IPAddress ip;
                if (host == "localhost" || host.EndsWith(".local") || host.EndsWith(".lan") || !host.Contains(".")) return true;
                if (!IPAddress.TryParse(host, out ip)) return false;
                var b = ip.GetAddressBytes();
                return IPAddress.IsLoopback(ip) || b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
            }
            // Find an extra aircraft source on a host: the usual aircraft.json places (978 first), then dump978-fa's JSON port.
            // skip: addresses already in use (the main source and other rows), so the same list isn't added twice.
            public static Dictionary<string, object> Probe(string host, string skip, string main)
            {
                host = (host ?? "").Trim();
                var m = System.Text.RegularExpressions.Regex.Match(host, @"^(?:[a-z]+://)?([^/:\s]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var res = new Dictionary<string, object> { { "host", m.Success ? m.Groups[1].Value : "" } };
                if (!m.Success) { res["found"] = null; return res; }
                string h = m.Groups[1].Value;
                var skipSet = new HashSet<string>((skip ?? "").Split('\n').Select(x => x.Trim().TrimEnd('/').ToLowerInvariant()).Where(x => x.Length > 0));
                var paths = new[] { "/skyaware978/data/aircraft.json", "/dump978-fa/data/aircraft.json", "/978/data/aircraft.json", "/tar1090/data/aircraft.json", "/skyaware/data/aircraft.json", "/dump1090-fa/data/aircraft.json", "/data/aircraft.json" };
                var urls = new List<string>();
                foreach (var pth in paths) urls.Add("http://" + h + pth);
                foreach (var pth in new[] { "/data/aircraft.json" }) { urls.Add("http://" + h + ":8978" + pth); urls.Add("http://" + h + ":8080" + pth); }
                var tried = new List<object>(); string other = null;
                bool sameAsMain = string.Equals(h, (main ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
                foreach (var u in urls)
                {
                    if (skipSet.Contains(u.ToLowerInvariant())) continue;
                    try
                    {
                        var rq = (HttpWebRequest)WebRequest.Create(u); rq.Timeout = 2500; rq.ReadWriteTimeout = 2500; rq.UserAgent = "CommsUnit";
                        if (IsLocal(h)) rq.Proxy = null;
                        string text; using (var rs = (HttpWebResponse)rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) text = rd.ReadToEnd();
                        var root = Program.Json.DeserializeObject(text) as Dictionary<string, object>;
                        if (root == null || !root.ContainsKey("aircraft")) { tried.Add(u + ": not an aircraft list"); continue; }
                        object al; bool uat = u.Contains("978") || (root.TryGetValue("aircraft", out al) && al is object[] && ((object[])al).OfType<Dictionary<string, object>>().Any(x => { object t; return x.TryGetValue("type", out t) && "uat".Equals(t); }));
                        if (uat) { res["found"] = new Dictionary<string, object> { { "type", "json" }, { "url", u }, { "uat", true } }; res["tried"] = tried; return res; }
                        if (other == null) other = u;   // a 1090 list: used only if there's no 978 one and it isn't the main receiver's
                    }
                    catch (WebException ex) { var hr = ex.Response as HttpWebResponse; tried.Add(u + ": " + (hr != null ? ((int)hr.StatusCode).ToString() : ex.Status.ToString())); if (ex.Status == WebExceptionStatus.ConnectFailure && u == urls[0]) break; }
                    catch (Exception ex) { tried.Add(u + ": " + ex.Message); }
                }
                // dump978-fa's own JSON port
                if (!skipSet.Contains((h + ":30979").ToLowerInvariant()))
                {
                    try
                    {
                        using (var c = new TcpClient())
                        {
                            var ar = c.BeginConnect(h, 30979, null, null);
                            if (ar.AsyncWaitHandle.WaitOne(2500)) { c.EndConnect(ar); res["found"] = new Dictionary<string, object> { { "type", "uat978" }, { "host", h }, { "port", 30979 }, { "uat", true } }; res["tried"] = tried; return res; }
                        }
                    }
                    catch { }
                    tried.Add(h + ":30979: nothing listening");
                }
                res["found"] = other != null && !sameAsMain ? new Dictionary<string, object> { { "type", "json" }, { "url", other }, { "uat", false } } : null;
                res["tried"] = tried; return res;
            }
            // dump978-fa's decoded JSON (one aircraft report per line, usually port 30979): no skyaware978 needed.
            // Reports are gathered into an aircraft.json-style list and read once a second, like the other sources.
            public static string Uat978ToJson(IEnumerable<string> lines, Dictionary<string, Dictionary<string, object>> keep, DateTime now)
            {
                foreach (var line in lines)
                {
                    var d = Program.Json.DeserializeObject(line) as Dictionary<string, object>; if (d == null) continue;
                    object av; if (!d.TryGetValue("address", out av) || av == null) continue;
                    string hex = av.ToString().Trim().ToLowerInvariant(); if (hex.Length != 6) continue;
                    object qv; string q = d.TryGetValue("address_qualifier", out qv) && qv != null ? qv.ToString() : "";
                    if (q != "" && q != "adsb_icao" && q != "tisb_icao" && q != "adsr_icao" && q != "adsb_icao_nt") continue;   // self-assigned addresses change every flight
                    Dictionary<string, object> a; if (!keep.TryGetValue(hex, out a)) keep[hex] = a = new Dictionary<string, object> { { "hex", hex } };
                    a["type"] = q.StartsWith("tisb") ? "tisb_icao" : q.StartsWith("adsr") ? "adsr_icao" : "uat";
                    a["_t"] = now;
                    object pv; var pos = d.TryGetValue("position", out pv) ? pv as Dictionary<string, object> : null;
                    if (pos != null && pos.ContainsKey("lat") && pos.ContainsKey("lon")) { a["lat"] = pos["lat"]; a["lon"] = pos["lon"]; a["_p"] = now; }
                    Action<string, string> cp = (from, to) => { object v; if (d.TryGetValue(from, out v) && v != null) a[to] = v; };
                    cp("pressure_altitude", "alt_baro"); cp("geometric_altitude", "alt_geom"); cp("ground_speed", "gs");
                    cp("true_track", "track"); cp("vertical_velocity_barometric", "baro_rate"); cp("vertical_velocity_geometric", "geom_rate");
                    cp("callsign", "flight"); cp("emergency", "emergency");
                    object ev; if (d.TryGetValue("emitter_category", out ev) && ev != null) a["category"] = ev;
                    object fp; if (d.TryGetValue("flightplan_id", out fp) && fp != null && System.Text.RegularExpressions.Regex.IsMatch(fp.ToString(), @"^[0-7]{4}$")) a["squawk"] = fp.ToString();
                    object ag; if (d.TryGetValue("airground_state", out ag) && ag != null && ag.ToString() == "ground") a["alt_baro"] = "ground";
                }
                var list = new List<object>();
                foreach (var k in keep.Keys.ToList())
                {
                    var a = keep[k]; double age = (now - (DateTime)a["_t"]).TotalSeconds;
                    if (age > 300) { keep.Remove(k); continue; }
                    var o = new Dictionary<string, object>();
                    foreach (var kv in a) if (!kv.Key.StartsWith("_") && (kv.Key != "lat" && kv.Key != "lon" || (now - (DateTime)a["_p"]).TotalSeconds < 60)) o[kv.Key] = kv.Value;
                    o["seen"] = Math.Round(age, 1);
                    if (a.ContainsKey("_p")) o["seen_pos"] = Math.Round((now - (DateTime)a["_p"]).TotalSeconds, 1);
                    list.Add(o);
                }
                return Program.Json.Serialize(new Dictionary<string, object> { { "now", (now - new DateTime(1970, 1, 1)).TotalSeconds }, { "aircraft", list } });
            }
            static void UatLoop(Feed f, int g)
            {
                int wait = 3;
                while (Alive(g))
                {
                    TcpClient c = null;
                    try
                    {
                        St(f, "connecting", f.Host + ":" + f.Port);
                        c = new TcpClient();
                        var ar = c.BeginConnect(f.Host, f.Port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new Exception("no answer from " + f.Host + ":" + f.Port);
                        c.EndConnect(ar); c.ReceiveTimeout = 0; Net.KeepAlive(c);
                        var rd = new StreamReader(c.GetStream(), Encoding.ASCII);
                        St(f, "connected", f.Host + ":" + f.Port); Log.Write("ADS-B: connected to dump978-fa JSON at " + f.Host + ":" + f.Port);
                        wait = 3; var keep = new Dictionary<string, Dictionary<string, object>>(); var batch = new List<string>(); bool any = false;
                        // Once a second, whatever arrived is added to the map (also when nothing did, so old aircraft age out).
                        using (var flush = new Timer(_ => {
                            string text; lock (batch) { text = Uat978ToJson(batch, keep, DateTime.UtcNow); batch.Clear(); }
                            try { if (Alive(g)) f.Count = Adsb.Json(text, 1, "uat978:" + f.Id); } catch { }
                        }, null, 1000, 1000))
                        {
                            string line;
                            while (Alive(g) && (line = rd.ReadLine()) != null)
                            {
                                line = line.Trim();
                                if (line.StartsWith("{")) { lock (batch) batch.Add(line); Messages++; f.LastOk = DateTime.UtcNow; any = true; }
                                else if (!any && line.Length > 0 && (line[0] == '-' || line[0] == '+'))
                                    throw new Exception("that port sends raw UAT messages, not JSON: dump978-fa's JSON port is usually 30979");
                            }
                        }
                        if (Alive(g)) throw new Exception("the feeder closed the connection");
                    }
                    catch (Exception ex)
                    {
                        if (Alive(g)) { string msg = ex is SocketException ? "nothing is listening on " + f.Host + ":" + f.Port : ex.Message; St(f, "error", msg); Log.Write("ADS-B: " + msg); }
                    }
                    finally { try { if (c != null) c.Close(); } catch { } }
                    for (int i = 0; i < wait * 10 && Alive(g); i++) Thread.Sleep(100);
                    wait = Math.Min(wait * 2, 60);
                }
            }
            static void TcpLoop(Feed f, int g)
            {
                int wait = 3, band = f.Uat ? 1 : 0;
                while (Alive(g))
                {
                    TcpClient c = null;
                    try
                    {
                        St(f, "connecting", f.Host + ":" + f.Port);
                        c = new TcpClient();
                        var ar = c.BeginConnect(f.Host, f.Port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new Exception("no answer from " + f.Host + ":" + f.Port);
                        c.EndConnect(ar); c.ReceiveTimeout = 120000; Net.KeepAlive(c);
                        var rd = new StreamReader(c.GetStream(), Encoding.ASCII);
                        St(f, "connected", f.Host + ":" + f.Port); Log.Write("ADS-B: connected to " + f.Host + ":" + f.Port + " (" + f.Type + ")");
                        wait = 3; string line; var tick = DateTime.UtcNow; var seen = new HashSet<string>();
                        while (Alive(g) && (line = rd.ReadLine()) != null)
                        {
                            Messages++;
                            try { if (f.Type == "raw") Raw(line, band); else Sbs(line, band); } catch { }
                            f.LastOk = DateTime.UtcNow;
                            if (f.Type == "sbs") { var p = line.Split(','); if (p.Length > 4) seen.Add(p[4]); }
                            if ((DateTime.UtcNow - tick).TotalSeconds >= 5) { f.Count = seen.Count; seen.Clear(); tick = DateTime.UtcNow; }
                        }
                        if (Alive(g)) throw new Exception("the feeder closed the connection");
                    }
                    catch (Exception ex)
                    {
                        if (Alive(g)) { string msg = ex is SocketException ? "nothing is listening on " + f.Host + ":" + f.Port : ex.Message; St(f, "error", msg); Log.Write("ADS-B: " + msg); }
                    }
                    finally { try { if (c != null) c.Close(); } catch { } }
                    for (int i = 0; i < wait * 10 && Alive(g); i++) Thread.Sleep(100);
                    wait = Math.Min(wait * 2, 60);
                }
            }
        }

        // What kind of aircraft: heli, small, large, glider, balloon, or "" if unknown.
        // Its own ADS-B category first, then the FAA registry, then the model name.
        // The aircraft's type: the feed's own type code first, then the saved online lookup.
        public static string[] TypeOf(Aircraft a)
        {
            if (!string.IsNullOrEmpty(a.TypeCode)) return new[] { a.TypeCode, a.TypeDesc ?? "" };
            var t = AcTypes.Get(a.Hex); return t;
        }
        // Which silhouette: narrow, wide, quad, rj, bizjet, tprop, c130, twin, small, smalllo, fighter,
        // heli, h65, h60, h47, v22, drone, glider, balloon; or "" to fall back to the general kind.
        public static string FamilyOf(string code, string desc, string call, string kind)
        {
            code = (code ?? "").ToUpperInvariant(); string c = (call ?? "").ToUpperInvariant();
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^C65\d\d$")) return "h65";     // Coast Guard MH-65 Dolphins are 65xx
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^C60\d\d$")) return "h60";     // and MH-60 Jayhawks 60xx
            if (code.Length > 0) { string f; if (Families.TryGetValue(code, out f)) return f; }
            if (code == "GLID") return "glider"; if (code == "BALL" || code == "SHIP") return "balloon";
            var dd = (desc ?? "").ToUpperInvariant();
            if (code.Length > 0)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(A3[0-5]\d|A35K|B7[6-8]\d|B77[LW]|B78X|A33[0-9]|MD11|DC10|L101)$")) return "wide";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(A31[89]|A32\d|A[12][019]N|B73\d|B3[789]M|B3XM|B7[12]\d|B75\d|E1[79]\d|E2[79]\d|E75[LS]|BCS[13]|A220)$")) return "narrow";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(B74\d|B74[SR]|A38\d|A34\d)$")) return "quad";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(CRJ\d|CRJX|E1[34]5|E135|E145|E35L|DC9\d?|MD8\d|MD9\d|F70|F100)$")) return "rj";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(C5\d\d|C5\dM|C[2-7]\dX|C25[ABCM]|C6[58]\d|C68A|C7[05]\d|CL[36]\d|GL[FX]\d|GLEX|GL[57]T|LJ\d\d|FA\d\w|F2TH|F900|E5[05]P|HDJT|PC24|SF50|G[12][58]0|BE40|H25[AB]|PRM1|EA50|C510)$")) return "bizjet";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^H\d\d|^(R22|R44|R66|B0[56]|B[24][0-9]{2}|EC\d\d|AS\d\d|A1[0-9]{2}|S76|S92|MD[56]\d|H500|BK17|EXPL|AW\d+)$")) return "heli";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(F1[4-8]|F18[SH]?|F22|F35|EA18|F5|T38|A10|EUFI|RFAL|TOR|F16|F15)$")) return "fighter";
            }
            if (dd.Contains("HELICOPTER")) return "heli";
            if (kind == "heli") return "heli"; if (kind == "glider") return "glider"; if (kind == "balloon") return "balloon";
            return "";
        }
        // Helicopters with a shrouded tail rotor (fenestron) get the slim Dolphin body: AS365/MH-65, EC120, EC130,
        // EC135, EC145 T2/H145, EC155, H160. Matched on the type code, or on the FAA model name when offline.
        static readonly HashSet<string> Fenestron = new HashSet<string> { "AS65", "EC20", "EC30", "EC35", "EC45", "EC55", "H160" };
        public static string HeliRefine(string fam, string code, string model)
        {
            if (fam != "heli") return fam;
            code = (code ?? "").ToUpperInvariant(); var m = (model ?? "").ToUpperInvariant();
            if (Fenestron.Contains(code)) return "h65";
            if (code.Length == 0 && System.Text.RegularExpressions.Regex.IsMatch(m, @"AS[ -]?365|EC[ -]?1[235]0|EC[ -]?155|EC[ -]?135|H160|BK[ -]?117 D-[23]|\bH1[23]5\b")) return "h65";
            return fam;
        }
        // Main rotor blades for each type. Built in, so it works offline. Where a type code covers versions with
        // different counts (MD 500, EC145), the lowest count is used. 0 = unknown, draw the default.
        static readonly Dictionary<string, int> Blades = new Dictionary<string, int>
        {
            { "R22", 2 }, { "R44", 2 }, { "R66", 2 }, { "B06", 2 }, { "B06T", 2 }, { "B505", 2 }, { "B204", 2 }, { "B205", 2 }, { "UH1", 2 }, { "B212", 2 }, { "B214", 2 }, { "B222", 2 }, { "B230", 2 }, { "AH1", 2 }, { "B47G", 2 }, { "H12", 2 },
            { "AS50", 3 }, { "AS55", 3 }, { "EC30", 3 }, { "EC20", 3 }, { "H269", 3 }, { "S300", 3 }, { "EN28", 3 }, { "EN48", 3 }, { "G2CA", 3 }, { "H47", 3 }, { "V22", 3 }, { "AS15", 3 }, { "ALO3", 3 }, { "ALO2", 3 },
            { "B407", 4 }, { "B412", 4 }, { "B427", 4 }, { "B429", 4 }, { "B430", 4 }, { "EC35", 4 }, { "EC45", 4 }, { "BK17", 4 }, { "AS65", 4 }, { "AS32", 4 }, { "S76", 4 }, { "S92", 4 }, { "H60", 4 }, { "S70", 4 }, { "A109", 4 }, { "A119", 4 }, { "B105", 4 }, { "NH90", 4 }, { "H64", 4 }, { "A129", 4 }, { "H500", 4 }, { "S61", 5 }, { "S58", 4 }, { "H1Z", 4 },
            { "A139", 5 }, { "A169", 5 }, { "A189", 5 }, { "EC55", 5 }, { "H160", 5 }, { "EC75", 5 }, { "EC25", 5 }, { "MD52", 5 }, { "MD53", 5 }, { "EXPL", 5 }, { "MD90", 5 }, { "B525", 5 }, { "MI8", 5 }, { "MI17", 5 }, { "EH10", 5 }, { "A149", 5 },
            { "MD60", 6 }, { "H53", 6 }, { "S64", 6 }, { "H53S", 7 }, { "MI26", 8 }
        };
        // Same idea from the FAA model name ("MFR MODEL"), for US aircraft whose type code isn't known.
        static readonly System.Text.RegularExpressions.Regex[] BladeNames = {
            new System.Text.RegularExpressions.Regex(@"MD ?600|\b600N\b|S-?64"),                                           // 6
            new System.Text.RegularExpressions.Regex(@"AW ?1[3-8]9|AB ?139|EC ?155|EC ?175|EC ?225|H160|H175|H225|MD ?90[02]|369[EF]|500E|520N|530F|BELL 525|MI-?(8|17)"), // 5
            new System.Text.RegularExpressions.Regex(@"BELL 4(07|12|27|29|30)|\b4(07|12|27|29|30)\b|EC ?135|H135|EC ?145|H145|BK ?117|AS ?365|AS ?332|S-?76|S-?92|S-?70|UH-?60|MH-?60|HH-?60|A ?109|AW ?109|A ?119|AW ?119|BO-?105|369|500[CD]?\b"), // 4
            new System.Text.RegularExpressions.Regex(@"AS ?350|AS ?355|EC ?1[23]0|H125|H130|\b269|SCHWEIZER|ENSTROM|CABRI|CH-?47|V-?22"), // 3
            new System.Text.RegularExpressions.Regex(@"ROBINSON|\bR(22|44|66)\b|BELL 20[56]|\b20[56]B|BELL 505|BELL 21[24]|UH-?1|BELL 2(22|30)|\b47G")   // 2
        };
        static readonly int[] BladeNameCounts = { 6, 5, 4, 3, 2 };
        public static int BladesOf(string fam, string code, string model, string call)
        {
            if (fam != "heli" && fam != "h65" && fam != "h60" && fam != "h47") return 0;
            if (fam == "h47") return 3;
            code = (code ?? "").ToUpperInvariant(); int n;
            if (code.Length > 0 && Blades.TryGetValue(code, out n)) return n;
            var c = (call ?? "").ToUpperInvariant();
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^C6[05]\d\d$")) return 4;   // Coast Guard MH-65 / MH-60
            var m = (model ?? "").ToUpperInvariant();
            if (m.Length > 0) for (int i = 0; i < BladeNames.Length; i++) if (BladeNames[i].IsMatch(m)) return BladeNameCounts[i];
            if (fam == "h65" || fam == "h60") return 4;
            return 0;
        }
        // Common types by family (codes not covered by the patterns above, and local regulars).
        static readonly Dictionary<string, string> Families = new Dictionary<string, string>
        {
            { "AS65", "h65" }, { "EC55", "h65" }, { "H60", "h60" }, { "S70", "h60" }, { "H47", "h47" }, { "V22", "v22" },
            { "C130", "c130" }, { "C30J", "c130" }, { "L100", "c130" }, { "P3", "c130" }, { "E2", "c130" },
            { "C27J", "tprop" }, { "DH8A", "tprop" }, { "DH8B", "tprop" }, { "DH8C", "tprop" }, { "DH8D", "tprop" }, { "AT43", "tprop" }, { "AT45", "tprop" }, { "AT72", "tprop" }, { "AT75", "tprop" }, { "AT76", "tprop" }, { "DHC6", "tprop" }, { "SW4", "tprop" }, { "JS41", "tprop" }, { "SF34", "tprop" }, { "D328", "tprop" }, { "B190", "tprop" }, { "C212", "tprop" }, { "CN35", "tprop" }, { "C295", "tprop" },
            { "BE20", "twin" }, { "BE9L", "twin" }, { "BE30", "twin" }, { "B350", "twin" }, { "BE10", "twin" }, { "BE55", "twin" }, { "BE58", "twin" }, { "BE95", "twin" }, { "PA34", "twin" }, { "PA31", "twin" }, { "PA44", "twin" }, { "PA23", "twin" }, { "PA27", "twin" }, { "C310", "twin" }, { "C340", "twin" }, { "C414", "twin" }, { "C421", "twin" }, { "DA42", "twin" }, { "DA62", "twin" }, { "AC50", "twin" }, { "AC90", "twin" }, { "MU2", "twin" }, { "P68", "twin" }, { "PAY2", "twin" }, { "PAY3", "twin" },
            { "C150", "small" }, { "C152", "small" }, { "C170", "small" }, { "C172", "small" }, { "C177", "small" }, { "C180", "small" }, { "C182", "small" }, { "C185", "small" }, { "C206", "small" }, { "C207", "small" }, { "C210", "small" }, { "C208", "small" }, { "PC6", "small" }, { "DHC2", "small" }, { "DHC3", "small" }, { "AN2", "small" }, { "CH7A", "small" }, { "CH7B", "small" }, { "BL8", "small" }, { "KODI", "small" }, { "GA8", "small" },
            { "P28A", "smalllo" }, { "P28B", "smalllo" }, { "P28R", "smalllo" }, { "P28T", "smalllo" }, { "P32R", "smalllo" }, { "PA32", "smalllo" }, { "P46T", "smalllo" }, { "PA46", "smalllo" }, { "SR20", "smalllo" }, { "SR22", "smalllo" }, { "S22T", "smalllo" }, { "BE33", "smalllo" }, { "BE35", "smalllo" }, { "BE36", "smalllo" }, { "M20P", "smalllo" }, { "M20T", "smalllo" }, { "DA40", "smalllo" }, { "TBM7", "smalllo" }, { "TBM8", "smalllo" }, { "TBM9", "smalllo" }, { "PC12", "smalllo" }, { "COL4", "smalllo" }, { "RV7", "smalllo" }, { "RV8", "smalllo" }, { "RV10", "smalllo" }, { "AA5", "smalllo" }, { "T6", "smalllo" }, { "TEX2", "smalllo" },
            { "P8", "narrow" }, { "K35R", "quad" }, { "K35E", "quad" }, { "E3TF", "quad" }, { "E3CF", "quad" }, { "C17", "quad" }, { "C5M", "quad" }, { "E6", "quad" }, { "KC46", "wide" }, { "K46", "wide" }, { "C40", "narrow" }, { "C32", "narrow" }, { "C2", "c130" },
            { "Q4", "drone" }, { "Q9", "drone" }, { "MQ9", "drone" }, { "RQ4", "drone" }, { "UAV", "drone" }
        };
        public static string KindFromFamily(string fam, string kind)
        {
            switch (fam)
            {
                case "heli": case "h65": case "h60": case "h47": case "v22": return "heli";
                case "small": case "smalllo": case "twin": return "small";
                case "glider": return "glider"; case "balloon": return "balloon";
                case "": return kind;
                default: return "large";
            }
        }
        public static string KindOf(string cat, string[] reg, string call)
        {
            cat = cat ?? ""; string rk = reg != null && reg.Length > 4 ? reg[4] : "";
            if (cat == "A7") return "heli";
            if (cat == "B1") return "glider";
            if (cat == "B2") return "balloon";
            if (rk == "heli" || rk == "glider" || rk == "balloon") return rk;
            if (cat == "A1" || cat == "B4" || cat == "B6") return "small";
            if (cat.Length == 2 && cat[0] == 'A' && cat[1] >= '2' && cat[1] <= '6') return "large";
            if (rk == "small" || rk == "large") return rk;
            string m = reg != null ? (reg[2] ?? "").ToUpperInvariant() : "", c = (call ?? "").ToUpperInvariant();
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^C6[05]\d\d$")) return "heli";   // Coast Guard MH-60 / MH-65
            if (System.Text.RegularExpressions.Regex.IsMatch(m, @"HELI|ROBINSON|\bR[2-6][246]\b|EC1[2-4]|EC135|EC145|AS3[35]|AS-3[35]|BELL|\bS-?76|\bS-?70|AW1[0-9]|A109|A119|MD ?[59]00|MD369|BK ?117|\bH1[2-6]5|UH-?60|MH-?6|HH-?6|SCHWEIZER|ENSTROM")) return "heli";
            return "";
        }
        public class Snap { public string Kind; public string Hex, Call, N, Model, Role; public double Lat, Lon, Age; public int Alt, Spd, Trk; public bool Ship, Sail; }
        public static List<Snap> All()
        {
            var r = new List<Snap>();
            lock (gate)
                foreach (var a in planes.Values)
                {
                    if (double.IsNaN(a.Lat)) continue;
                    var reg = a.Hex.Length == 6 ? AcRegistry.Find(a.Hex) : null;
                    var ty = TypeOf(a); string k0 = KindOf(a.Cat, reg, a.Call);
                    r.Add(new Snap { Kind = KindFromFamily(FamilyOf(ty != null ? ty[0] : "", ty != null ? ty[1] : "", a.Call, k0), k0), Hex = a.Hex, Call = a.Call, N = reg != null ? reg[0] : a.Hex.Length == 6 ? AcRegistry.NNumber(a.Hex) : null, Model = reg != null ? reg[2] : null, Role = a.Role,
                        Lat = a.Lat, Lon = a.Lon, Age = (DateTime.UtcNow - a.PosTime).TotalSeconds, Alt = a.Alt, Spd = a.Speed, Trk = a.Track });
                }
            return r;
        }

        // Every 2 seconds, send the aircraft that changed and forget ones not heard for a minute.
        static void Publish()
        {
            var list = new List<object>(); var gone = new List<object>();
            lock (gate)
            {
                foreach (var a in planes.Values.ToList())
                {
                    if ((DateTime.UtcNow - a.Seen).TotalSeconds > 60) { planes.Remove(a.Hex); gone.Add(a.Hex); continue; }
                    if (!a.Dirty || double.IsNaN(a.Lat)) continue;
                    a.Dirty = false;
                    bool icao = a.Hex.Length == 6;   // "~ABC123" = a non-ICAO (TIS-B) address: no registry entry
                    var reg = icao ? AcRegistry.Find(a.Hex) : null;
                    string n = reg != null ? reg[0] : icao ? AcRegistry.NNumber(a.Hex) : null;
                    if (a.RoleCall != a.Call || a.RoleReg != (reg != null)) { a.Role = AcRegistry.Role(a.Hex, n, reg != null ? reg[1] : null, a.Call, reg != null ? reg[3] : null); a.RoleCall = a.Call; a.RoleReg = reg != null; }
                    var ty = TypeOf(a); if (ty == null && icao && string.IsNullOrEmpty(a.TypeCode)) AcTypes.Want(a.Hex);
                    string k0 = KindOf(a.Cat, reg, a.Call), fam = FamilyOf(ty != null ? ty[0] : "", ty != null ? ty[1] : "", a.Call, k0);
                    string mdl = reg != null ? reg[2] : null; fam = HeliRefine(fam, ty != null ? ty[0] : "", mdl); int blades = BladesOf(fam, ty != null ? ty[0] : "", mdl, a.Call);
                    History.Sample("ac:" + a.Hex, Jobs.Now(), 15000, new Dictionary<string, object> { { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) }, { "alt", a.Alt == int.MinValue ? (object)null : a.Alt }, { "spd", a.Speed < 0 ? (object)null : a.Speed }, { "trk", a.Track < 0 ? (object)null : a.Track }, { "call", a.Call }, { "n", n } });
                    list.Add(a.Ev = new Dictionary<string, object> { { "hex", a.Hex }, { "call", a.Call }, { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) },
                        { "n", n }, { "owner", reg != null ? reg[1] : null }, { "model", reg != null ? reg[2] : null }, { "role", a.Role },
                        { "alt", a.Alt == int.MinValue ? (object)null : a.Alt }, { "spd", a.Speed < 0 ? (object)null : a.Speed }, { "trk", a.Track < 0 ? (object)null : a.Track },
                        { "bands", Bands(a) }, { "rb", a.Rebroadcast }, { "sq", a.Squawk }, { "em", a.Emerg }, { "kind", KindFromFamily(fam, k0) }, { "fam", fam }, { "bl", blades },
                        { "vr", a.VRate != int.MinValue && (DateTime.UtcNow - a.VRateTime).TotalSeconds < 30 ? (object)a.VRate : null },
                        { "gnd", a.Ground >= 0 && (DateTime.UtcNow - a.GroundTime).TotalSeconds < 30 ? (object)(a.Ground == 1) : null }, { "t", ty != null ? ty[0] : "" }, { "tdesc", ty != null ? ty[1] : "" }, { "cat", a.Cat } });
                }
            }
            if (list.Count > 0 || gone.Count > 0)
                Events.Publish(new Dictionary<string, object> { { "type", "adsb" }, { "planes", list }, { "gone", gone }, { "ts", Jobs.Now() } }, true);
            if (Feeds.Any() && On) Feeds.Changed();   // refresh the per-source counts on the Configuration page
        }
        static List<object> Bands(Aircraft a)
        {
            var r = new List<object>(); var now = DateTime.UtcNow;
            if ((now - a.BandTime[0]).TotalSeconds < 60) r.Add("1090");
            if ((now - a.BandTime[1]).TotalSeconds < 60) r.Add("uat");
            return r;
        }

        // For testing the decoder: one frame per line in a file.
        public static List<Dictionary<string, object>> DecodeFile(string path, string mode)
        {
            if (mode == "json") Json(File.ReadAllText(path), 1);
            else foreach (var l in File.ReadAllLines(path)) { if (mode == "raw") Raw(l); else Sbs(l); Thread.Sleep(5); }
            lock (gate) return planes.Values.Select(a => new Dictionary<string, object> { { "hex", a.Hex }, { "call", a.Call }, { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) }, { "alt", a.Alt }, { "spd", a.Speed }, { "trk", a.Track }, { "sq", a.Squawk }, { "em", a.Emerg }, { "cat", a.Cat }, { "kind", KindOf(a.Cat, a.Hex.Length == 6 ? AcRegistry.Find(a.Hex) : null, a.Call) } }).ToList();
        }
    }

    // ---------------------------------------------------------------- Windows recording level of a sound device
    static class RecLevel
    {
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr p);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr p);
            [PreserveSig] int GetChannelCount(out uint n);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float v, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float v);
            [PreserveSig] int SetMute(bool mute, ref Guid ctx);
            [PreserveSig] int GetMute(out bool mute);
            [PreserveSig] int GetVolumeStepInfo(out uint step, out uint count);
            [PreserveSig] int VolumeStepUp(ref Guid ctx);
            [PreserveSig] int VolumeStepDown(ref Guid ctx);
            [PreserveSig] int QueryHardwareSupport(out uint mask);
            [PreserveSig] int GetVolumeRange(out float min, out float max, out float inc);
        }
        static double fakeDb = 6;

        // name: the (possibly shortened) device name Dire Wolf shows; matched against the full Windows names.
        // delta: change in dB (0 to just read). Returns the level before and after.
        public static Dictionary<string, object> Change(string name, double delta)
        {
            if (Devices.Fake)
            {
                double before = fakeDb; fakeDb = Math.Max(-10, Math.Min(30, fakeDb + delta));
                return Result("Microphone (" + name + ")", before, fakeDb, -10, 30, (float)((fakeDb + 10) / 40));
            }
            IAudioEndpointVolume vol = null; string full;
            Devices.WithCaptureDevice(name, (dev, fn) =>
            {
                var iid = typeof(IAudioEndpointVolume).GUID; IntPtr p;
                if (dev.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out p) == 0) { vol = (IAudioEndpointVolume)Marshal.GetObjectForIUnknown(p); Marshal.Release(p); }
            }, out full);
            if (vol == null) throw new Exception("Couldn't find the recording device \"" + name + "\" in Windows.");
            try
            {
                float db, min, max, inc, sc; Guid ctx = Guid.Empty;
                vol.GetMasterVolumeLevel(out db); vol.GetVolumeRange(out min, out max, out inc);
                double before = db;
                if (delta != 0)
                {
                    float target = (float)Math.Max(min, Math.Min(max, db + delta));
                    int hr = vol.SetMasterVolumeLevel(target, ref ctx);
                    if (hr != 0) throw new Exception("Windows didn't accept the new recording level (0x" + hr.ToString("X") + ").");
                    vol.GetMasterVolumeLevel(out db);
                    Log.Write(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Recording level of {0}: {1:0.0} dB -> {2:0.0} dB", full, before, db));
                }
                vol.GetMasterVolumeLevelScalar(out sc);
                return Result(full, before, db, min, max, sc);
            }
            finally { Marshal.ReleaseComObject(vol); }
        }
        static Dictionary<string, object> Result(string name, double before, double db, double min, double max, float scalar)
        {
            return new Dictionary<string, object> { { "name", name }, { "before", Math.Round(before, 1) }, { "db", Math.Round(db, 1) }, { "min", Math.Round(min, 1) }, { "max", Math.Round(max, 1) }, { "percent", (int)Math.Round(scalar * 100) } };
        }
    }

    // ---------------------------------------------------------------- process jobs
    class Job
    {
        public bool IsCalibration;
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

    // ---------------------------------------------------------------- KISS TNC on a COM port
    // Talks KISS to the TNC, shows what it hears the way Dire Wolf does ("[0] CALL>DEST,PATH:info"), and serves a
    // KISS TCP port so CommsUnit and other programs (APRSIS32, YAAC, Winlink Express...) can send and receive
    // through it, on this computer or, with remote access on, from other computers too. CommsUnit sends the
    // station's position beacon itself, from the beacon settings in Configuration.
    // A plain text terminal on a COM port, for a TNC's own command mode (a TinyTrak4's settings, KISS ON, and so on).
    // If the KISS TNC is running on that port it's stopped first (only one program can hold a port) and started again on Disconnect.
    static class SerialTerm
    {
        static readonly object gate = new object();
        static System.IO.Ports.SerialPort sp; static Stream fakeIo;
        static readonly StringBuilder buf = new StringBuilder(); static long baseOff;   // text received, and how much was dropped from the front
        static bool resumeTnc; static string com = ""; static int baud;
        static volatile bool escRun;
        public static bool Open { get { return sp != null || fakeIo != null; } }
        public static string Connect(string port, int rate)
        {
            lock (gate)
            {
                if (Open) Disconnect();
                com = port; baud = rate > 0 ? rate : 19200; resumeTnc = false;
                if (KissTnc.Current != null && string.Equals(KissTnc.Com, com, StringComparison.OrdinalIgnoreCase)) { resumeTnc = true; Jobs.StopTnc(); Thread.Sleep(700); }
                try
                {
                    if (Devices.Fake && com.StartsWith("tcp:")) { var tc = new TcpClient(); var hp = com.Substring(4).Split(':'); tc.Connect(hp[0], int.Parse(hp[1])); fakeIo = tc.GetStream(); }
                    else
                    {
                        string err = null;
                        foreach (bool lines in new[] { true, false })
                        {
                            var p = new System.IO.Ports.SerialPort(com, baud, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One) { Handshake = System.IO.Ports.Handshake.None, ReadTimeout = 300, WriteTimeout = 2000, DtrEnable = lines, RtsEnable = lines };
                            try { p.Open(); sp = p; break; } catch (Exception ex) { err = ex.Message; try { p.Dispose(); } catch { } }
                        }
                        if (sp == null) { if (resumeTnc) { resumeTnc = false; ThreadPool.QueueUserWorkItem(_ => Jobs.StartTnc()); } return KissTest.PortProblem(com, err); }
                    }
                }
                catch (Exception ex) { if (resumeTnc) { resumeTnc = false; ThreadPool.QueueUserWorkItem(_ => Jobs.StartTnc()); } return ex.Message; }
                Add("\r\n[Connected to " + com + " at " + baud + " baud" + (resumeTnc ? "; the KISS TNC was stopped and starts again when you disconnect" : "") + "]\r\n");
                Log.Write("Serial terminal: opened " + com + " at " + baud);
                var myPort = sp; var myIo = fakeIo;
                new Thread(() => ReadLoop(myPort, myIo)) { IsBackground = true, Name = "serial-term" }.Start();
                return null;
            }
        }
        static void ReadLoop(System.IO.Ports.SerialPort p, Stream io)
        {
            var b = new byte[512];
            while (true)
            {
                int n;
                try { n = p != null ? p.Read(b, 0, b.Length) : io.Read(b, 0, b.Length); if (n <= 0 && io != null) break; }
                catch (TimeoutException) { continue; }
                catch { break; }
                var sb = new StringBuilder();
                for (int i = 0; i < n; i++) { char c = (char)b[i]; if (c == '\r' || c == '\n' || c == '\t' || (c >= 32 && c < 127)) sb.Append(c); else if (c == 0xC0) sb.Append("·"); }
                Add(sb.ToString());
            }
            lock (gate) { if ((p != null && p == sp) || (io != null && io == fakeIo)) { Add("\r\n[" + com + " closed]\r\n"); sp = null; fakeIo = null; Resume(); } }
        }
        static void Add(string t) { lock (buf) { buf.Append(t); if (buf.Length > 200000) { int cut = buf.Length - 150000; buf.Remove(0, cut); baseOff += cut; } } }
        static void Write(byte[] b) { lock (gate) { if (sp != null) sp.Write(b, 0, b.Length); else if (fakeIo != null) fakeIo.Write(b, 0, b.Length); else throw new Exception("Not connected."); } }
        public static void Send(string line) { Write(Encoding.ASCII.GetBytes((line ?? "") + "\r")); Add(""); }
        // TinyTrak4: Esc three times during its start-up prompt opens command mode. Esc is sent every 300 ms for 10 seconds
        // so the prompt is caught while the TT4 is power-cycled.
        public static void EscBurst()
        {
            if (!Open) throw new Exception("Not connected.");
            if (escRun) return; escRun = true;
            Add("\r\n[Sending Esc for 10 seconds: power-cycle the TinyTrak4 now]\r\n");
            new Thread(() => { try { var t0 = DateTime.UtcNow; while ((DateTime.UtcNow - t0).TotalSeconds < 10 && Open) { try { Write(new byte[] { 27 }); } catch { break; } Thread.Sleep(300); } } finally { escRun = false; } }) { IsBackground = true }.Start();
        }
        static void Resume() { if (resumeTnc) { resumeTnc = false; ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(500); try { Jobs.StartTnc(); Log.Write("Serial terminal: started the KISS TNC again"); } catch { } }); } }
        public static void Disconnect()
        {
            lock (gate)
            {
                try { if (sp != null) sp.Close(); } catch { } try { if (fakeIo != null) fakeIo.Close(); } catch { }
                bool was = Open; sp = null; fakeIo = null;
                if (was) { Add("\r\n[Disconnected]\r\n"); Log.Write("Serial terminal: closed " + com); }
                Resume();
            }
        }
        public static Dictionary<string, object> Read(long since)
        {
            string text; long end;
            lock (buf) { end = baseOff + buf.Length; long from = Math.Max(since, baseOff); text = from >= end ? "" : buf.ToString((int)(from - baseOff), (int)(end - from)); }
            return new Dictionary<string, object> { { "open", Open }, { "com", com }, { "baud", baud }, { "resume", resumeTnc }, { "text", text }, { "next", end } };
        }
    }

    // Test for a serial KISS TNC: does the port open, is the TNC in KISS mode (not its text command mode),
    // does it hear packets, and (only when asked) does it transmit. Runs in the background; the page polls State().
    static class KissTest
    {
        static readonly object gate = new object();
        static Dictionary<string, object> st = new Dictionary<string, object> { { "phase", "idle" } };
        static List<object> heard = new List<object>(); static int heardCount; static volatile bool listening;
        static string banner = "";
        public static Dictionary<string, object> State()
        {
            lock (gate) { var d = new Dictionary<string, object>(st); d["heard"] = heard.ToList(); d["count"] = heardCount; return d; }
        }
        static void Set(string k, object v) { lock (gate) st[k] = v; }
        public static void Heard(string tnc2)
        {
            if (!listening) return;
            lock (gate) { heardCount++; heard.Add(tnc2); if (heard.Count > 5) heard.RemoveAt(0); }
        }
        static System.IO.Ports.SerialPort Open(string com, int baud, out string err)
        {
            err = null;
            foreach (bool lines in new[] { true, false })
            {
                var sp = new System.IO.Ports.SerialPort(com, baud, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One)
                { Handshake = System.IO.Ports.Handshake.None, ReadTimeout = 300, WriteTimeout = 2000, DtrEnable = lines, RtsEnable = lines };
                try { sp.Open(); return sp; } catch (Exception ex) { err = ex.Message; try { sp.Dispose(); } catch { } }
            }
            return null;
        }
        public static string PortProblem(string com, string msg)
        {
            msg = msg ?? "";
            if (System.Text.RegularExpressions.Regex.IsMatch(msg, "denied|in use|busy", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return "Another program has " + com + " open (YAAC, PuTTY or another CommsUnit). Close it and test again.";
            if (System.Text.RegularExpressions.Regex.IsMatch(msg, "does not exist|not found|cannot find|no such|isn't|invalid", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return com + " isn't on this computer right now. Check the TNC is plugged in and its USB driver is installed, or pick another port.";
            return "Windows said: " + msg.TrimEnd('.') + ".";
        }
        static string ReadText(System.IO.Ports.SerialPort sp, int ms)
        {
            var sb = new StringBuilder(); var t0 = DateTime.UtcNow; var buf = new byte[512];
            while ((DateTime.UtcNow - t0).TotalMilliseconds < ms)
            {
                try { int n = sp.Read(buf, 0, buf.Length); for (int i = 0; i < n; i++) sb.Append((char)buf[i]); } catch (TimeoutException) { } catch { break; }
            }
            return sb.ToString();
        }
        // Text a TNC sends in its command mode: mostly printable characters, often a "cmd:" prompt.
        static bool LooksLikeText(string t)
        {
            if (t.Length < 2) return false;
            if (t.IndexOf("cmd:", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            int printable = t.Count(c => c == '\r' || c == '\n' || (c >= 32 && c < 127)), letters = t.Count(char.IsLetter);
            return t.IndexOf((char)0xC0) < 0 && printable >= t.Length * 0.9 && letters >= 3;
        }
        public static string Start(string com, int baud, int listenSec)
        {
            lock (gate)
            {
                if ((st["phase"] as string) == "running") return "A test is already running.";
                st = new Dictionary<string, object> { { "phase", "running" }, { "com", com }, { "baud", baud }, { "step", "port" }, { "listen", listenSec }, { "t0", Jobs.Now() } };
                heard.Clear(); heardCount = 0; banner = "";
            }
            new Thread(() => Run(com, baud, listenSec)) { IsBackground = true, Name = "kiss-test" }.Start();
            return null;
        }
        static void Run(string com, int baud, int listenSec)
        {
            System.IO.Ports.SerialPort sp = null;
            try
            {
                var cur = KissTnc.Current; bool viaTnc = cur != null && string.Equals(KissTnc.Com, com, StringComparison.OrdinalIgnoreCase);
                if (viaTnc) { Set("port", "ok"); Set("portDetail", com + " is open: the TNC is running on it, so the test listens through it."); Set("mode", "skip"); Set("modeDetail", "The TNC is running in KISS mode."); }
                else
                {
                    string err = null; sp = Devices.Fake && com.StartsWith("fake") ? null : Open(com, baud, out err);
                    if (sp == null && !(Devices.Fake && com.StartsWith("fake"))) { Set("port", "bad"); Set("portDetail", PortProblem(com, err)); Set("phase", "done"); return; }
                    Set("port", "ok"); Set("portDetail", com + " opened at " + baud + " baud.");
                    Set("step", "mode");
                    string text = sp == null ? (com == "fakecmd" ? "\r\ncmd:" : "") : null;
                    if (sp != null) { try { sp.DiscardInBuffer(); sp.Write("\r"); } catch { } text = ReadText(sp, 1500); }
                    if (LooksLikeText(text))
                    {
                        banner = text; string clean = System.Text.RegularExpressions.Regex.Replace(text, @"[^\x20-\x7E\r\n]", "").Trim();
                        Set("mode", "text"); Set("modeText", clean.Length > 120 ? clean.Substring(clean.Length - 120) : clean);
                        Set("modeDetail", "The TNC answered in text, so it's in its command mode, not KISS. CommsUnit needs it in KISS mode.");
                        Set("fix", Kind(text));
                        Set("phase", "done"); return;
                    }
                    Set("mode", "ok"); Set("modeDetail", "No text reply, which is what a TNC in KISS mode does.");
                }
                Set("step", "listen"); listening = true;
                var t0 = DateTime.UtcNow; var frame = new MemoryStream(); bool inFrame = false, esc = false; var buf = new byte[512];
                while ((DateTime.UtcNow - t0).TotalSeconds < listenSec)
                {
                    Set("left", listenSec - (int)(DateTime.UtcNow - t0).TotalSeconds);
                    if (sp == null) { Thread.Sleep(250); continue; }
                    int n = 0; try { n = sp.Read(buf, 0, buf.Length); } catch (TimeoutException) { continue; }
                    for (int i = 0; i < n; i++)
                    {
                        byte x = buf[i];
                        if (x == 0xC0) { if (inFrame && frame.Length > 1 && (frame.GetBuffer()[0] & 0x0F) == 0) { var d = frame.ToArray(); var data = new byte[d.Length - 1]; Array.Copy(d, 1, data, 0, data.Length); var t = KissTnc.Tnc2(data); if (t != null) Heard(t); } frame.SetLength(0); inFrame = true; esc = false; continue; }
                        if (!inFrame) continue;
                        if (esc) { frame.WriteByte(x == 0xDC ? (byte)0xC0 : x == 0xDD ? (byte)0xDB : x); esc = false; } else if (x == 0xDB) esc = true; else frame.WriteByte(x);
                        if (frame.Length > 4096) { frame.SetLength(0); inFrame = false; }
                    }
                }
                listening = false;
                int c; lock (gate) c = heardCount;
                Set("listenResult", c > 0 ? "ok" : "none");
                Set("listenDetail", c > 0 ? "Heard " + c + " packet" + (c == 1 ? "" : "s") + " in " + listenSec + " seconds: receive works."
                    : "Nothing heard in " + listenSec + " seconds. Check the baud rate matches the TNC's serial setting (often 9600 or 19200), the radio's squelch and volume, and that the channel has traffic (144.390 MHz for APRS).");
                Set("phase", "done");
            }
            catch (Exception ex) { listening = false; Set("error", ex.Message); Set("phase", "done"); }
            finally { try { if (sp != null) sp.Close(); } catch { } }
        }
        // Which commands switch this TNC to KISS, from what it printed.
        static string Kind(string text)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(text, "TinyTrak|TT4", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return "tt4";
            if (System.Text.RegularExpressions.Regex.IsMatch(text, "Kantronics|KPC|KAM", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return "kantronics";
            return "tnc2";
        }
        public static string[] FixCommands(string kind)
        {
            return kind == "tt4" ? new[] { "AMODE KISS" } : kind == "kantronics" ? new[] { "INTFACE KISS", "RESET" } : new[] { "KISS ON", "RESTART" };
        }
        public static string SwitchToKiss(string com, int baud, string kind)
        {
            if (KissTnc.Current != null && string.Equals(KissTnc.Com, com, StringComparison.OrdinalIgnoreCase)) return "The TNC is running on " + com + ". Stop it first.";
            string err; var sp = Open(com, baud, out err); if (sp == null) return PortProblem(com, err);
            try { foreach (var cmd in FixCommands(kind)) { sp.Write(cmd + "\r"); Thread.Sleep(600); } Thread.Sleep(1500); }
            catch (Exception ex) { return ex.Message; }
            finally { try { sp.Close(); } catch { } }
            Set("mode", "switched"); Set("modeDetail", "Sent " + string.Join(", then ", FixCommands(kind)) + ". Test again to check it's in KISS mode now.");
            return null;
        }
        // A short status packet from your callsign, no path (heard locally only). Keys the radio.
        public static string Transmit(string com, int baud)
        {
            var call = Station.Call(); if (string.IsNullOrEmpty(call) || call == "N0CALL") return "Set your callsign under Station first.";
            var frame = ObjectBeacons.Kiss(ObjectBeacons.Ax25(call, "APDW18", "", ">CommsUnit KISS TNC test"));
            var cur = KissTnc.Current;
            if (cur != null && string.Equals(KissTnc.Com, com, StringComparison.OrdinalIgnoreCase)) { cur.SendRaw(frame); }
            else
            {
                string err; var sp = Open(com, baud, out err); if (sp == null) return PortProblem(com, err);
                try { sp.Write(frame, 0, frame.Length); Thread.Sleep(300); } finally { try { sp.Close(); } catch { } }
            }
            Set("tx", "sent"); Set("txDetail", "Sent \"" + call + ">APDW18:>CommsUnit KISS TNC test\" to the TNC. Your radio should have keyed for about a second. If it didn't, check the TNC's PTT wiring and its transmit settings.");
            return null;
        }
    }

    class KissTnc
    {
        public static bool Enabled { get { return Settings.Get("tncType") == "kiss"; } }
        public static string Com { get { var v = Settings.Get("kissCom"); return string.IsNullOrEmpty(v) ? "COM3" : v; } }
        public static int Baud { get { int b; return int.TryParse(Settings.Get("kissBaud"), out b) && b > 0 ? b : 19200; } }
        public static int TcpPort { get { int b; return int.TryParse(Settings.Get("kissTcp"), out b) && b > 0 && b < 65536 ? b : 8001; } }
        public static bool Remote { get { return Settings.Get("kissRemote") != "false"; } }
        static int Num(string k, int d) { int v; return int.TryParse(Settings.Get(k), out v) && v >= 0 ? v : d; }

        readonly Action<string> say; readonly Action<int> finish;
        System.IO.Ports.SerialPort sp; Stream io; TcpListener lst; readonly List<TcpClient> clients = new List<TcpClient>();
        volatile bool stopping; readonly ManualResetEvent done = new ManualResetEvent(false); readonly object wgate = new object();
        public bool Exited { get { return done.WaitOne(0); } }
        public bool Wait(int ms) { return done.WaitOne(ms); }
        public static volatile KissTnc Current;
        public KissTnc(Action<string> say, Action<int> finish) { this.say = say; this.finish = finish; }

        public void Start()
        {
            new Thread(() =>
            {
                int code = 0;
                try
                {
                    // DTR and RTS on (some USB TNCs want them); ports that can't set them are opened without.
                    Exception openErr = null;
                    if (Devices.Fake && Com.StartsWith("tcp:")) { var tc = new TcpClient(); var hp = Com.Substring(4).Split(':'); tc.Connect(hp[0], int.Parse(hp[1])); io = tc.GetStream(); }   // tests only
                    else foreach (bool lines in new[] { true, false })
                    {
                        sp = new System.IO.Ports.SerialPort(Com, Baud, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One)
                        { Handshake = System.IO.Ports.Handshake.None, ReadTimeout = 500, WriteTimeout = 2000, DtrEnable = lines, RtsEnable = lines };
                        try { sp.Open(); openErr = null; break; } catch (Exception ex) { openErr = ex; try { sp.Dispose(); } catch { } }
                    }
                    if (openErr != null) { say("KISS TNC: couldn't open " + Com + ": " + openErr.Message.TrimEnd('.') + ". Check the COM port in Configuration > TNC, and that no other program has it open."); code = 1; return; }
                    say("CommsUnit KISS TNC on " + Com + " at " + Baud + " baud.");
                    // Optional text commands first, for TNCs that need switching into KISS mode (one per line).
                    var init = Settings.Get("kissInit") ?? "";
                    foreach (var l in init.Replace("\r\n", "\n").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0))
                    { say("KISS TNC: sending \"" + l + "\""); WriteSerial(Encoding.ASCII.GetBytes(l + "\r")); Thread.Sleep(500); }
                    if (init.Trim().Length > 0) { Thread.Sleep(1000); try { if (sp != null && io == null) sp.DiscardInBuffer(); } catch { } }
                    // KISS timing: TX delay and slot time in 10 ms steps, persistence 0-255. TNCs that set these themselves ignore them.
                    if (Settings.Get("kissParams") != "false")
                    {
                        WriteSerial(new byte[] { 0xC0, 0x01, (byte)Math.Min(255, Num("kissTxDelay", 300) / 10), 0xC0 });
                        WriteSerial(new byte[] { 0xC0, 0x02, (byte)Math.Min(255, Num("kissPersist", 63)), 0xC0 });
                        WriteSerial(new byte[] { 0xC0, 0x03, (byte)Math.Min(255, Num("kissSlot", 100) / 10), 0xC0 });
                    }
                    lst = new TcpListener(Remote ? IPAddress.Any : IPAddress.Loopback, TcpPort);
                    try { lst.Start(); }
                    catch (Exception ex) { say("KISS TNC: couldn't open KISS TCP port " + TcpPort + ": " + ex.Message + ". Is Dire Wolf or another program using it?"); code = 1; return; }
                    new Thread(AcceptLoop) { IsBackground = true, Name = "kiss-accept" }.Start();
                    Current = this;
                    say("Ready to accept KISS TCP client application 0 on port " + TcpPort + (Remote ? " (from this computer and others on your network)" : " (from this computer only)") + ".");
                    ReadLoop();
                    if (!stopping) { say("KISS TNC: lost " + Com + ". Was the TNC unplugged or turned off?"); code = 1; }
                }
                catch (Exception ex) { if (!stopping) { say("KISS TNC: " + ex.Message); code = 1; } }
                finally
                {
                    if (Current == this) Current = null;
                    try { if (lst != null) lst.Stop(); } catch { }
                    lock (clients) { foreach (var c in clients) try { c.Close(); } catch { } clients.Clear(); }
                    try { if (sp != null && sp.IsOpen) sp.Close(); } catch { } try { if (io != null) io.Close(); } catch { }
                    done.Set();
                    finish(stopping ? 0 : code);
                }
            }) { IsBackground = true, Name = "kiss-tnc" }.Start();
        }
        public void Stop() { stopping = true; try { if (sp != null) sp.Close(); } catch { } try { if (io != null) io.Close(); } catch { } try { if (lst != null) lst.Stop(); } catch { } done.WaitOne(3000); }

        public void SendRaw(byte[] kissFrame) { WriteSerial(kissFrame); }
        void WriteSerial(byte[] b) { lock (wgate) { if (io != null) io.Write(b, 0, b.Length); else sp.Write(b, 0, b.Length); } }
        bool PortOpen { get { return io != null || (sp != null && sp.IsOpen); } }

        void ReadLoop()
        {
            var frame = new MemoryStream(); bool inFrame = false, esc = false; var buf = new byte[1024];
            while (!stopping && PortOpen)
            {
                int n;
                try { n = io != null ? io.Read(buf, 0, buf.Length) : sp.Read(buf, 0, buf.Length); if (n <= 0 && io != null) return; }
                catch (TimeoutException) { continue; }
                catch (Exception) { if (stopping) return; throw; }
                for (int i = 0; i < n; i++)
                {
                    byte x = buf[i];
                    if (x == 0xC0) { if (inFrame && frame.Length > 0) FromTnc(frame.ToArray()); frame.SetLength(0); inFrame = true; esc = false; continue; }
                    if (!inFrame) continue;
                    if (esc) { frame.WriteByte(x == 0xDC ? (byte)0xC0 : x == 0xDD ? (byte)0xDB : x); esc = false; }
                    else if (x == 0xDB) esc = true;
                    else frame.WriteByte(x);
                    if (frame.Length > 4096) { frame.SetLength(0); inFrame = false; }
                }
            }
        }
        // A frame from the TNC: show it and pass it to every KISS TCP client.
        void FromTnc(byte[] k)
        {
            if ((k[0] & 0x0F) != 0) return;   // only data frames
            var data = new byte[k.Length - 1]; Array.Copy(k, 1, data, 0, data.Length);
            var t = Tnc2(data); if (t != null) { say("[0] " + t); Jobs.LastRx = DateTime.UtcNow; KissTest.Heard(t); }
            var wire = ObjectBeacons.Kiss(data);
            lock (clients)
                foreach (var c in clients.ToList())
                    try { c.GetStream().Write(wire, 0, wire.Length); } catch { clients.Remove(c); try { c.Close(); } catch { } }
        }
        void AcceptLoop()
        {
            while (!stopping)
            {
                TcpClient c;
                try { c = lst.AcceptTcpClient(); } catch { return; }
                c.NoDelay = true;
                lock (clients) clients.Add(c);
                var ep = c.Client.RemoteEndPoint as IPEndPoint;
                if (ep != null && !IPAddress.IsLoopback(ep.Address)) say("KISS TNC: client connected from " + ep.Address + ".");
                new Thread(() => ClientLoop(c)) { IsBackground = true, Name = "kiss-client" }.Start();
            }
        }
        // Frames from a KISS TCP client (CommsUnit itself or another program) go to the TNC.
        void ClientLoop(TcpClient c)
        {
            try
            {
                var st = c.GetStream(); var frame = new MemoryStream(); bool inFrame = false, esc = false; var buf = new byte[1024];
                while (!stopping)
                {
                    int n = st.Read(buf, 0, buf.Length); if (n <= 0) break;
                    for (int i = 0; i < n; i++)
                    {
                        byte x = buf[i];
                        if (x == 0xC0) { if (inFrame && frame.Length > 0) ToTnc(frame.ToArray()); frame.SetLength(0); inFrame = true; esc = false; continue; }
                        if (!inFrame) continue;
                        if (esc) { frame.WriteByte(x == 0xDC ? (byte)0xC0 : x == 0xDD ? (byte)0xDB : x); esc = false; }
                        else if (x == 0xDB) esc = true;
                        else frame.WriteByte(x);
                        if (frame.Length > 4096) { frame.SetLength(0); inFrame = false; }
                    }
                }
            }
            catch { }
            finally { lock (clients) clients.Remove(c); try { c.Close(); } catch { } }
        }
        void ToTnc(byte[] k)
        {
            if ((k[0] & 0x0F) == 0x0F) return;   // a client's "leave KISS mode" would cut everyone off
            byte[] data = new byte[k.Length - 1]; Array.Copy(k, 1, data, 0, data.Length);
            var wire = ObjectBeacons.Kiss(data); wire[1] = (byte)(k[0] & 0x0F);   // keep the command (data or a timing setting)
            try { WriteSerial(wire); } catch (Exception ex) { say("KISS TNC: couldn't send to " + Com + ": " + ex.Message); return; }
            if ((k[0] & 0x0F) == 0) { var t = Tnc2(data); if (t != null) say("[0L] " + t); }
        }

        // An AX.25 frame as text, the way Dire Wolf shows it: SRC>DEST,DIGI*,DIGI:info
        public static string Tnc2(byte[] f)
        {
            if (f.Length < 16) return null;
            var calls = new List<string>(); int p = 0; bool last = false; var used = new List<bool>();
            while (!last && p + 7 <= f.Length && calls.Count < 10)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < 6; i++) { char ch = (char)(f[p + i] >> 1); if (ch != ' ') sb.Append(ch); }
                int ssid = (f[p + 6] >> 1) & 15; if (ssid > 0) sb.Append("-" + ssid);
                calls.Add(sb.ToString()); used.Add((f[p + 6] & 0x80) != 0); last = (f[p + 6] & 1) != 0; p += 7;
            }
            if (!last || calls.Count < 2 || p + 2 > f.Length) return null;
            var head = new StringBuilder(calls[1] + ">" + calls[0]);
            int lastUsed = -1; for (int i = 2; i < calls.Count; i++) if (used[i]) lastUsed = i;
            for (int i = 2; i < calls.Count; i++) head.Append("," + calls[i] + (i == lastUsed ? "*" : ""));
            byte ctl = f[p];
            if ((ctl & 0xEF) != 0x03) return head + ":<" + ((ctl & 1) == 0 ? "I" : (ctl & 3) == 1 ? "S" : "U") + " frame>";
            if (p + 2 > f.Length) return null;
            var info = new StringBuilder();
            for (int i = p + 2; i < f.Length; i++) { byte b = f[i]; if (b == 0x0D && i == f.Length - 1) break; if (b < 0x20 || b == 0x7F) info.Append("<0x" + b.ToString("x2") + ">"); else info.Append((char)b); }
            string s = info.ToString();
            try { var u = Encoding.UTF8.GetString(f, p + 2, f.Length - p - 2).TrimEnd('\r'); if (!u.Contains('\uFFFD') && !u.Any(ch => ch < 0x20)) s = u; } catch { }
            return head + ":" + s;
        }

        // CommsUnit's own position beacon by radio, from the PBEACON line in Configuration (Dire Wolf isn't there to send it).
        static Timer beaconTimer; static DateTime nextBeacon = DateTime.MinValue;
        public static void InitBeacon() { beaconTimer = new Timer(_ => BeaconTick(), null, 30000, 30000); }
        static void BeaconTick()
        {
            try
            {
                if (Current == null || Demo.Playing) { nextBeacon = DateTime.MinValue; return; }
                string conf = ""; try { var cp = Jobs.TncConfPath(); if (File.Exists(cp)) conf = File.ReadAllText(cp); } catch { }
                var m = System.Text.RegularExpressions.Regex.Match(conf, @"^\s*PBEACON\s+(.+)$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!m.Success) return;
                var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (System.Text.RegularExpressions.Match a in System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, "(\\w+)=(\"[^\"]*\"|\\S+)"))
                    kv[a.Groups[1].Value] = a.Groups[2].Value.Trim('"');
                string v; if (kv.TryGetValue("sendto", out v) && v.ToUpperInvariant().StartsWith("IG")) return;   // that beacon goes to the internet only
                double every = 10; if (kv.TryGetValue("every", out v)) every = Mins(v, 10);
                if (DateTime.UtcNow < nextBeacon) return;
                if (nextBeacon == DateTime.MinValue) { nextBeacon = DateTime.UtcNow.AddMinutes(kv.TryGetValue("delay", out v) ? Mins(v, 1) : 1); return; }
                nextBeacon = DateTime.UtcNow.AddMinutes(Math.Max(1, every));
                var inv = System.Globalization.CultureInfo.InvariantCulture; double lat, lon;
                if (!kv.TryGetValue("lat", out v) || !double.TryParse(v, System.Globalization.NumberStyles.Float, inv, out lat)) return;
                if (!kv.TryGetValue("long", out v) || !double.TryParse(v, System.Globalization.NumberStyles.Float, inv, out lon)) return;
                string sym = kv.TryGetValue("symbol", out v) ? v.Replace("\\\\", "\\") : "/-"; if (sym.Length != 2) sym = "/-";
                string ov; if (kv.TryGetValue("overlay", out ov) && ov.Length == 1) sym = ov + sym.Substring(1);
                string call = Station.Call(); if (call == null) return;
                var o = new Dictionary<string, object> { { "lat", lat }, { "lon", lon }, { "sym", sym }, { "name", "" } };
                string info = "=" + ObjectBeacons.Position(o) + (kv.TryGetValue("comment", out v) ? v : "");
                ObjectBeacons.SendPacket(call, kv.TryGetValue("via", out v) ? v.ToUpperInvariant() : "", info);
            }
            catch (Exception ex) { Log.Write("KISS TNC beacon: " + ex.Message); }
        }
        static double Mins(string v, double d) { var p = v.Split(':'); double a, b = 0; if (!double.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out a)) return d; if (p.Length > 1) double.TryParse(p[1], out b); return a + b / 60; }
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
            Log.Write("Dire Wolf stopped on its own (exit code " + code + "). Last words: " + last + ". Restarting in " + delay + " s.");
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
            try { lock (dwGate) File.AppendAllText(DwLogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + text + Environment.NewLine); } catch { }
        }

        public static Job Start(string tool, List<string> args, string stdin, bool keepStdin, string cwd)
        {
            return Start(tool, args, stdin, keepStdin, cwd, false);
        }

        public static Job Start(string tool, List<string> args, string stdin, bool keepStdin, string cwd, bool auto)
        {
            if (!Program.Tools.Contains(tool)) throw new Exception("Unknown tool: " + tool);
            if (tool == "direwolf" && Demo.Playing) throw new Exception("Presentation mode is replaying a recording, so the radio stays off. Exit presentation mode to start the TNC.");
            if (tool == "direwolf" && KissTnc.Enabled && !args.Any(a => a.StartsWith("-x"))) return StartKiss(args, auto);
            if (tool == "direwolf")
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
                    string trimmed = null; try { trimmed = DwConf.WithoutMissingData(srcConf, out skipped); } catch (Exception ex) { skipped = new List<string>(); Log.Write("Data connections check: " + ex.Message); }
                    if (trimmed != null)
                    {
                        if (runArgs == null) runArgs = new List<string>(args);
                        int ci = runArgs.IndexOf("-c"); if (ci >= 0 && ci + 1 < runArgs.Count) runArgs[ci + 1] = trimmed; else { runArgs.Insert(0, trimmed); runArgs.Insert(0, "-c"); }
                        Log.Write("Starting Dire Wolf without data radios whose sound card isn't plugged in: " + string.Join(", ", skipped));
                        Events.Publish(new Dictionary<string, object> { { "type", "toast" }, { "text", "Started without " + string.Join(", ", skipped) + ": its sound card isn't plugged in." } });
                    }
                }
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
                if (tool == "direwolf") DataLinks.OnDwLine(text);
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
                else Line(job, "out", "CommsUnit: CAT push to talk (" + cat.Describe + ") on " + cat.Port + " at " + cat.Baud + " baud.");
            }

            if (tool == "direwolf" && Program.IsWindows && Settings.Get("usePty") != "false")
            {
                try
                {
                    job.Pty = Pty.Start(exe, psi.Arguments, psi.WorkingDirectory, onOut, code => { if (cat != null) cat.Close(); finish(code); });
                    Log.Write("Started " + tool + " (job " + job.Id + ", pid " + job.Pid + ", pseudo console): " + psi.Arguments + (auto ? " [automatic restart]" : ""));
                    DwLog("--- Started direwolf " + psi.Arguments + (auto ? " (automatic restart)" : ""));
                    if (!string.IsNullOrEmpty(stdin)) { try { job.Pty.Write(stdin.Replace("\r\n", "\n").Replace("\n", "\r")); } catch { } }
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
                if (cat != null) cat.Close();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    // Give the output a moment to drain, but never wait on it indefinitely.
                    try { p.WaitForExit(3000); } catch { }
                    Thread.Sleep(300);
                    int code = -1; try { code = p.ExitCode; } catch { }
                    finish(code);
                });
            };
            p.Start();
            Log.Write("Started " + tool + " (job " + job.Id + ", pid " + p.Id + "): " + psi.Arguments + (auto ? " [automatic restart]" : ""));
            if (tool == "direwolf") DwLog("--- Started direwolf " + psi.Arguments + (auto ? " (automatic restart)" : ""));
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            if (!string.IsNullOrEmpty(stdin))
            {
                try { p.StandardInput.Write(stdin.Replace("\r\n", "\n").Replace("\n", Program.IsWindows ? "\r\n" : "\n")); p.StandardInput.Flush(); } catch { }
            }
            if (!keepStdin) { try { p.StandardInput.Close(); } catch { } }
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

        public static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds; }
        public static long Epoch(DateTime utc) { return (long)(utc - new DateTime(1970, 1, 1)).TotalMilliseconds; }

        static void Line(Job job, string stream, string text)
        {
            if (job.Tool == "direwolf")
            {
                DwLog(text); WinService.OnDwLine(text);
                if (!job.IsCalibration)
                {
                    var km = System.Text.RegularExpressions.Regex.Match(text, @"Ready to accept KISS TCP client.* on port (\d+)");
                    if (km.Success) { ObjectBeacons.KissPort = int.Parse(km.Groups[1].Value); ObjectBeacons.TncReady(); }
                    var am = System.Text.RegularExpressions.Regex.Match(text, @"Ready to accept AGW client.* on port (\d+)");
                    if (am.Success) { Agw.Port = int.Parse(am.Groups[1].Value); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(500); Agw.Reset(); if (Agw.Accept) Agw.SetAccept(true); }); }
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
                else if (!Program.IsWindows) { try { Process.Start("kill", "-INT " + j.Pid); if (j.WaitForExit(4000)) return; } catch { } }
                Log.Write("Stopping " + j.Tool + " the hard way");
                j.Kill();
            }
            catch { }
        }

        public static bool TncRunning { get { lock (jobs) return jobs.Values.Any(x => x.Tool == "direwolf" && !x.IsCalibration); } }
        public static DateTime LastRx = DateTime.MinValue;   // last packet heard on the radio
        // The config the TNC uses (or will use): the -c from the last start, in the Dire Wolf folder.
        public static string TncConfPath()
        {
            var args = new List<string>();
            try { var saved = Settings.Get("lastStart"); if (saved != null) foreach (var o in Program.Json.Deserialize<List<object>>(saved)) args.Add(Convert.ToString(o)); } catch { }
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
            try { if (saved != null) foreach (var o in Program.Json.Deserialize<List<object>>(saved)) args.Add(Convert.ToString(o)); } catch { }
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
            try { Demo.StopRecording(); } catch { }   // a recording in progress is saved, not lost
            try { Sdr.StopAll(); } catch { }
            try { IsCache.Save(); } catch { }
            try { RfCache.Save(); } catch { }
            try { AcTypes.Save(); } catch { }
            List<Job> all; lock (jobs) all = jobs.Values.ToList();
            foreach (var j in all.Where(x => x.Tool == "direwolf")) StopProcess(j);   // release PTT first
            foreach (var j in all) { j.StopRequested = true; try { if (!j.HasExited) j.Kill(); } catch { } }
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
        public static int PageLoads;   // pages served since this copy started
        public static void Launch(string url) { Launch(url, null); }
        public static void Launch(string url, string kind)
        {
            if (!Program.IsWindows) { Log.Write("Would open window: " + url); return; }
            string profile = Path.Combine(Program.AppDataDir, "WebView");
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

        // Native Windows file / folder pickers (must run on an STA thread).
        public static string Pick(string kind, string filter, string initial, string title)
        {
            if (!Program.IsWindows) return null;
            string result = null;
            var t = new Thread(() =>
            {
                try
                {
                    var owner = new System.Windows.Forms.Form { TopMost = true, ShowInTaskbar = false, Width = 0, Height = 0, StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen };
                    owner.Show(); owner.Activate();
                    if (kind == "folder")
                    {
                        bool done = false;
                        try { result = FolderPicker.Show(owner.Handle, initial, title ?? "Choose a folder"); done = true; } catch { }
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
                                else { try { d.InitialDirectory = Path.GetDirectoryName(full); d.FileName = Path.GetFileName(full); } catch { } }
                            }
                            else d.InitialDirectory = Program.ToolDir;
                            if (d.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK) result = d.FileName;
                        }
                    }
                    owner.Close();
                }
                catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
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
                        try { IShellItem f; SHCreateItemFromParsingName(full, IntPtr.Zero, new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), out f); dlg.SetFolder(f); } catch { }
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

    // ---------------------------------------------------------------- minimal HTTP server (loopback only)
    class HttpServer
    {
        TcpListener listener;

        public int Start(int port)
        {
            if (port == 0)
            {
                // Prefer a fixed port so the address is predictable; fall back to any free one.
                for (int p = 8740; p < 8750 && listener == null; p++)
                {
                    try { var l = new TcpListener(IPAddress.Loopback, p); l.Start(); listener = l; }
                    catch (Exception ex) { Log.Write("Port " + p + " unavailable: " + ex.Message); }
                }
            }
            if (listener == null) { var l = new TcpListener(IPAddress.Loopback, port); l.Start(); listener = l; }
            int actual = ((IPEndPoint)listener.LocalEndpoint).Port;
            new Thread(AcceptLoop) { IsBackground = true }.Start();
            return actual;
        }

        void AcceptLoop()
        {
            while (true)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception ex) { Log.Write("Accept failed: " + ex.Message); Thread.Sleep(200); continue; }
                new Thread(() => Handle(c)) { IsBackground = true }.Start();
            }
        }

        class Request
        {
            public string Method, Path, Query;
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Q = new Dictionary<string, string>();
            public string Body;
        }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            int b;
            while ((b = s.ReadByte()) >= 0)
            {
                if (b == '\n') break;
                if (b != '\r') sb.Append((char)b);
                if (sb.Length > 16384) throw new Exception("header too long");
            }
            if (b < 0 && sb.Length == 0) return null;
            return sb.ToString();
        }

        void Handle(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.NoDelay = true;
                    var stream = client.GetStream();
                    string first = ReadLine(stream);
                    if (string.IsNullOrEmpty(first)) return;
                    var parts = first.Split(new[] { ' ' });
                    if (parts.Length < 2) return;
                    var req = new Request { Method = parts[0] };
                    string target = parts[1];
                    int qi = target.IndexOf('?');
                    req.Path = qi >= 0 ? target.Substring(0, qi) : target;
                    req.Query = qi >= 0 ? target.Substring(qi + 1) : "";
                    foreach (var kv in req.Query.Split(new[] { '&' }))
                    {
                        if (kv.Length == 0) continue;
                        int e = kv.IndexOf('=');
                        string k = Uri.UnescapeDataString(e >= 0 ? kv.Substring(0, e) : kv);
                        string v = e >= 0 ? Uri.UnescapeDataString(kv.Substring(e + 1).Replace('+', ' ')) : "";
                        req.Q[k] = v;
                    }
                    string line;
                    while (!string.IsNullOrEmpty(line = ReadLine(stream)))
                    {
                        int c = line.IndexOf(':');
                        if (c > 0) req.Headers[line.Substring(0, c).Trim()] = line.Substring(c + 1).Trim();
                    }
                    string cl;
                    if (req.Headers.TryGetValue("Content-Length", out cl))
                    {
                        int len = int.Parse(cl);
                        if (len > 64 * 1024 * 1024) throw new Exception("body too large");
                        var buf = new byte[len];
                        int read = 0;
                        while (read < len) { int n = stream.Read(buf, read, len - read); if (n <= 0) break; read += n; }
                        req.Body = Encoding.UTF8.GetString(buf, 0, read);
                    }
                    Route(req, stream);
                }
                catch (Exception ex) { if (!(ex is IOException)) Log.Write("Request error: " + ex.Message); }
            }
        }

        internal static void Send(Stream s, int code, string type, byte[] body, string extra = "")
        {
            string status = code == 200 ? "OK" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : code == 400 ? "Bad Request" : "Error";
            string head = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                          "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n" + extra + "\r\n";
            var h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length);
            s.Write(body, 0, body.Length);
            s.Flush();
        }

        static void SendJson(Stream s, object o, int code = 200)
        {
            Send(s, code, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Program.Json.Serialize(o)));
        }

        bool Authorized(Request r)
        {
            // The UI is only reachable on 127.0.0.1, and every call must carry the per-launch token,
            // so other web pages open in a browser can't drive the tools.
            string host;
            if (r.Headers.TryGetValue("Host", out host))
            {
                string h = host.Split(new[] { ':' })[0];
                if (h != "127.0.0.1" && h != "localhost") return false;
            }
            string t;
            if (r.Headers.TryGetValue("X-Token", out t) && t == Program.Token) return true;
            if (r.Q.TryGetValue("t", out t) && t == Program.Token) return true;
            return false;
        }

        void Route(Request r, Stream s)
        {
            if (!Authorized(r))
            {
                Log.Write("Refused request " + r.Method + " " + r.Path + " (missing key or wrong host)");
                Send(s, 403, "text/plain", Encoding.UTF8.GetBytes("CommsUnit: open this app from its shortcut."));
                return;
            }
            try
            {
                if (r.Path.StartsWith("/tile/")) { Tiles.Serve(r.Path, s, r.Q.ContainsKey("fresh")); return; }
                if (r.Path.StartsWith("/ref/")) { RefDocs.Serve(r.Path, s); return; }
                if (r.Path.StartsWith("/wx/")) { Weather.Tile(r.Path, s); return; }
                if (r.Path.StartsWith("/wxl/")) { Weather.LightningTile(r.Path, s); return; }
                switch (r.Path)
                {
                    case "/": Interlocked.Increment(ref Ui.PageLoads); Log.Write("Window loaded the page"); ServeIndex(s); return;
                    case "/api/ping": { var pong = Ok(); pong["boot"] = Program.BootId; SendJson(s, pong); return; }
                    case "/api/geofences":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                if (a == "save") { var f = b["fence"] as Dictionary<string, object>; if (f == null) throw new Exception("No geofence."); Geofences.Save(f); }
                                else if (a == "delete") Geofences.Delete(Str(b, "id"));
                                else if (a == "clearLog") Geofences.ClearLog();
                                else throw new Exception("Unknown action.");
                            }
                            SendJson(s, Geofences.Status()); return;
                        }
                    case "/api/share":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                if (a == "set") { MapShare.Configure(b); SendJson(s, MapShare.Status()); return; }
                                if (a == "firewall") { MapShare.AllowFirewall(); SendJson(s, MapShare.Status()); return; }
                                if (a == "saver") { int mins; if (!int.TryParse(Str(b, "minutes") ?? "", out mins)) mins = 10; Saver.Set(Bool(b, "on"), mins); SendJson(s, MapShare.Status()); return; }
                                if (a == "rokuHost") { Settings.Set("rokuHost", Str(b, "host") ?? ""); SendJson(s, MapShare.Status()); return; }
                                if (a == "roku") { var msg = MapShare.InstallRoku(Str(b, "ip"), Str(b, "password")); var st = MapShare.Status(); st["message"] = msg; SendJson(s, st); return; }
                                throw new Exception("Unknown action.");
                            }
                            SendJson(s, MapShare.Status()); return;
                        }
                    case "/roku-channel.zip":
                        Send(s, 200, "application/zip", MapShare.RokuZip(r.Q.ContainsKey("ip") ? r.Q["ip"] : Settings.Get("rokuIp")), "Content-Disposition: attachment; filename=\"commsunit-map-roku.zip\"\r\n"); return;
                    case "/api/update":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                if (a == "check") { string msg = Updater.Check(true); var st = Updater.Status(); st["message"] = msg; SendJson(s, st); return; }
                                if (a == "install") { SendJson(s, Ok()); ThreadPool.QueueUserWorkItem(_ => { try { Updater.Install(); } catch (Exception ex) { Log.Write("Updates: " + ex.Message); Events.Publish(new Dictionary<string, object> { { "type", "update" }, { "error", ex.Message } }); } }); return; }
                                if (a == "rollback") { Updater.Rollback(); SendJson(s, Ok()); return; }
                                if (a == "settings") { if (b.ContainsKey("autoCheck")) Settings.Set("updCheck", Bool(b, "autoCheck") ? "true" : "false"); if (b.ContainsKey("autoInstall")) Settings.Set("updAuto", Bool(b, "autoInstall") ? "true" : "false"); SendJson(s, Updater.Status()); return; }
                                throw new Exception("Unknown action.");
                            }
                            SendJson(s, Updater.Status()); return;
                        }
                    case "/api/service":
                        {
                            try
                            {
                                if (r.Method == "POST")
                                {
                                    var b = Body(r); string a = Str(b, "action") ?? "";
                                    if (a == "install") { WinService.Install(); var st = WinService.Status(); st["handover"] = true; SendJson(s, st); return; }
                                    if (a == "uninstall")
                                    {
                                        // From a window connected to the service, the service is removing itself: answer first, then go.
                                        if (Program.ServiceMode) { var st = WinService.Status(); st["removing"] = true; SendJson(s, st); WinService.RemoveSelf(); return; }
                                        WinService.Uninstall(); SendJson(s, WinService.Status()); return;
                                    }
                                    if (a == "restart") { if (!Program.ServiceMode) throw new Exception("This copy isn't the service."); SendJson(s, Ok()); Updater.Restart("Restarting the service"); return; }
                                    if (a == "tray") { Settings.Set("svcTray", Bool(b, "on") ? "true" : "false"); WinService.SetTray(Bool(b, "on")); SendJson(s, WinService.Status()); return; }
                                    if (a == "desktopLink") { var l = WinService.MakeDesktopLink(); var st = WinService.Status(); st["link"] = l; SendJson(s, st); return; }
                                    if (a == "signin") { WinService.SetSignIn(Bool(b, "on")); SendJson(s, WinService.Status()); return; }
                                    if (a == "handover") { if (Program.ServiceMode) throw new Exception("This is the service."); SendJson(s, Ok()); WinService.HandOver(); return; }
                                    throw new Exception("Unknown action");
                                }
                                SendJson(s, WinService.Status()); return;
                            }
                            catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                        }
                    case "/mc.js": ServeResource(s, "markercluster.js", "application/javascript"); return;
                    case "/mc.css": ServeResource(s, "markercluster.css", "text/css"); return;
                    case "/api/rfcache":
                        {
                            int mins; if (!r.Q.ContainsKey("minutes") || !int.TryParse(r.Q["minutes"], out mins)) mins = 2880;
                            SendJson(s, new Dictionary<string, object> { { "items", RfCache.Since(Jobs.Now() - mins * 60000L) } }); return;
                        }
                    case "/api/iscache":
                        {
                            long mins = 120; if (r.Q.ContainsKey("minutes")) long.TryParse(r.Q["minutes"], out mins);
                            SendJson(s, new Dictionary<string, object> { { "items", IsCache.Since(mins <= 0 ? 0 : Jobs.Now() - mins * 60000) } }); return;
                        }
                    case "/sym0.png": ServeResource(s, "sym0.png", "image/png"); return;
                    case "/sym1.png": ServeResource(s, "sym1.png", "image/png"); return;
                    case "/sym2.png": ServeResource(s, "sym2.png", "image/png"); return;
                    case "/api/reclevel":
                        {
                            var b = r.Method == "POST" ? Body(r) : new Dictionary<string, object>();
                            string nm = r.Method == "POST" ? Str(b, "name") : (r.Q.ContainsKey("name") ? r.Q["name"] : "");
                            double delta = 0; if (b.ContainsKey("delta")) delta = Convert.ToDouble(b["delta"], System.Globalization.CultureInfo.InvariantCulture);
                            SendJson(s, RecLevel.Change(nm, Math.Max(-12, Math.Min(12, delta)))); return;
                        }
                    case "/api/demo":
                        if (r.Method == "POST")
                        {
                            var b = Body(r); string a = Str(b, "action");
                            if (a == "record") Demo.StartRecording((int)Convert.ToDouble(b.ContainsKey("minutes") ? b["minutes"] : 30), Bool(b, "radar"));
                            else if (a == "stop") Demo.StopRecording();
                            else if (a == "sim") Demo.PlaySim(b.ContainsKey("speed") ? Convert.ToDouble(b["speed"]) : 1, Str(b, "tod"), Bool(b, "emergency"));
                            else if (a == "play") Demo.Play(Str(b, "name"), b.ContainsKey("speed") ? Convert.ToDouble(b["speed"]) : 1);
                            else if (a == "speed") Demo.SetSpeed(Convert.ToDouble(b["speed"]));
                            else if (a == "exit") Demo.StopPlaying();
                            else if (a == "delete") Demo.Delete(Str(b, "name"));
                        }
                        SendJson(s, new Dictionary<string, object> { { "state", Demo.Status() }, { "list", Demo.List() } }); return;
                    case "/api/net":
                        if (r.Method == "POST")
                        {
                            var b = Body(r);
                            if (b.ContainsKey("offline")) Net.SetOffline(Bool(b, "offline"));
                            if (b.ContainsKey("act")) { var msg = Net.Act(Str(b, "act")); var st = Net.Status(); st["message"] = msg; SendJson(s, st); return; }
                        }
                        SendJson(s, Net.Status()); return;
                    case "/api/lights":
                        {
                            if (r.Method == "POST") { ThreadPool.QueueUserWorkItem(_ => LightList.Refresh()); }
                            Func<string, double> q = k => { double v; string t; return r.Q.TryGetValue(k, out t) && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : double.NaN; };
                            double s0 = q("s"), w0 = q("w"), n0 = q("n"), e0 = q("e"); if (double.IsNaN(s0)) { s0 = 0; w0 = 0; n0 = 0; e0 = 0; }
                            SendJson(s, LightList.InBox(s0, w0, n0, e0, !r.Q.ContainsKey("all"))); return;
                        }
                    case "/api/wx/radar": SendJson(s, Weather.RadarInfo()); return;
                    case "/api/bulletins":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("remove")) Bulletins.Remove(Str(b, "remove"));
                                else Bulletins.Add(Str(b, "line"), Str(b, "group"), Str(b, "text"), Str(b, "via"), Int(b, "every"), Int(b, "hours"));
                            }
                            SendJson(s, new Dictionary<string, object> { { "heard", Bulletins.HeardList() }, { "mine", Bulletins.Mine() } }); return;
                        }
                    case "/api/weather":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("sendNow")) { var e = Tempest.SendNow(); if (e != null) throw new Exception("Not sent: " + e + "."); }
                                else if (b.ContainsKey("test") && Devices.Fake) Tempest.Handle(Str(b, "test"), "test");
                                else
                                {
                                    foreach (var k in new[] { "wxOn", "wxPort", "wxVia", "wxEvery", "wxCall", "wxPath", "wxComment", "wxElevFt", "wxLat", "wxLon" }) if (b.ContainsKey(k)) Settings.Set(k, Str(b, k) ?? "");
                                    if (b.ContainsKey("wxOn") || b.ContainsKey("wxPort")) Tempest.Apply();
                                }
                            }
                            SendJson(s, Tempest.Now()); return;
                        }
                    case "/api/addr":
                        {
                            try
                            {
                                if (r.Method == "POST")
                                {
                                    var b = Body(r); string a = Str(b, "action") ?? "";
                                    if (a == "key") { Settings.Set("oaToken", (Str(b, "key") ?? "").Trim()); SendJson(s, Addr.Status()); return; }
                                    if (a == "available") { SendJson(s, Addr.Available(Str(b, "state"))); return; }
                                    if (a == "download") { var l = (b.ContainsKey("sources") ? b["sources"] as System.Collections.IEnumerable : null)?.Cast<object>().ToList() ?? new List<object>(); Addr.Download(l.Select(Convert.ToString)); SendJson(s, Addr.Status()); return; }
                                    if (a == "import") { Addr.Import(Str(b, "name"), Str(b, "rows"), Str(b, "license")); SendJson(s, Addr.Status()); return; }
                                    if (a == "remove") { Addr.Remove(Str(b, "id")); SendJson(s, Addr.Status()); return; }
                                    if (a == "online") { SendJson(s, Addr.Online(Str(b, "q"))); return; }
                                    throw new Exception("Unknown action");
                                }
                                string q; if (r.Q.TryGetValue("q", out q)) { SendJson(s, Addr.Search(q, 30)); return; }
                                SendJson(s, Addr.Status()); return;
                            }
                            catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                        }
                    case "/api/tags":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                try { Links.EditShared(Str(b, "kind"), Str(b, "key"), Str(b, "value"), Str(b, "action") == "remove"); }
                                catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                            }
                            SendJson(s, new Dictionary<string, object> { { "shared", Links.TagList() }, { "me", Links.MyIdPublic ?? "" }, { "on", Links.On } }); return;
                        }
                    case "/api/tactical":
                        {
                            if (r.Method == "POST") { var b = Body(r); Settings.Set("tactical", Str(b, "list") ?? ""); }
                            SendJson(s, new Dictionary<string, object> { { "list", Settings.Get("tactical") ?? "" } }); return;
                        }
                    case "/api/backup":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string act = Str(b, "action") ?? "";
                                if (act == "restore") { Backup.Restore(b.ContainsKey("file") ? b["file"] as Dictionary<string, object> : Backup.Read(Str(b, "name"))); SendJson(s, new Dictionary<string, object> { { "ok", true } }); return; }
                                if (act == "get") { SendJson(s, Backup.Read(Str(b, "name"))); return; }
                            }
                            if (r.Q.ContainsKey("make")) { SendJson(s, Backup.Make()); return; }
                            SendJson(s, new Dictionary<string, object> { { "list", Backup.List() }, { "dir", Backup.Dir } }); return;
                        }
                    case "/api/agw":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? ""; int rp; int.TryParse(Str(b, "port") ?? "0", out rp);
                                Dictionary<string, object> res;
                                if (a == "connect") res = Agw.Connect(Str(b, "call"), Str(b, "via"), rp);
                                else if (a == "send") res = Agw.Send(Str(b, "id"), Str(b, "text"));
                                else if (a == "disconnect") res = Agw.Disconnect(Str(b, "id"));
                                else if (a == "forget") res = Agw.Forget(Str(b, "id"));
                                else if (a == "accept") res = Agw.SetAccept(Str(b, "on") == "True" || Str(b, "on") == "true");
                                else if (a == "testPort") { Agw.Port = rp; Agw.Reset(); res = new Dictionary<string, object> { { "ok", true } }; }
                                else res = new Dictionary<string, object> { { "error", "Unknown action" } };
                                SendJson(s, res, res.ContainsKey("error") ? 400 : 200); return;
                            }
                            SendJson(s, Agw.State(true)); return;
                        }
                    case "/api/highlights":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string k = Str(b, "key") ?? "";
                                if (k.Length == 0 || k.Length > 80) { SendJson(s, new Dictionary<string, object> { { "error", "Which item?" } }, 400); return; }
                                object ov; bool hon = b.TryGetValue("on", out ov) && ov is bool && (bool)ov;
                                SendJson(s, Highlights.Set(k, hon, Str(b, "note"), Str(b, "label"))); return;
                            }
                            SendJson(s, new Dictionary<string, object> { { "list", Highlights.All() } }); return;
                        }
                    case "/api/history":
                        {
                            string kq; HashSet<string> hk = null;
                            if (r.Q.TryGetValue("keys", out kq) && kq.Length > 0) hk = new HashSet<string>(kq.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0));
                            long hf = 0, ht = long.MaxValue; string q;
                            if (r.Q.TryGetValue("from", out q)) long.TryParse(q, out hf); if (r.Q.TryGetValue("to", out q)) long.TryParse(q, out ht);
                            if (hk == null) { SendJson(s, History.Query(new HashSet<string>(), 0, 0, 0)); return; }
                            SendJson(s, History.Query(hk, hf, ht, 60000)); return;
                        }
                    case "/api/serterm":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                if (a == "connect") { var e = SerialTerm.Connect(Str(b, "com") ?? "", Int(b, "baud")); if (e != null) { SendJson(s, new Dictionary<string, object> { { "error", e } }, 400); return; } }
                                else if (a == "send") SerialTerm.Send(Str(b, "line"));
                                else if (a == "esc") SerialTerm.EscBurst();
                                else if (a == "disconnect") SerialTerm.Disconnect();
                            }
                            long since = 0; string sq; if (r.Q.TryGetValue("since", out sq)) long.TryParse(sq, out since);
                            SendJson(s, SerialTerm.Read(since)); return;
                        }
                    case "/api/kisstnc":
                        {
                            if (r.Method == "POST")
                            {
                                var tb = Body(r); string ta = Str(tb, "action") ?? "";
                                string tcom = Str(tb, "com"); if (string.IsNullOrEmpty(tcom)) tcom = KissTnc.Com;
                                int tbaud = tb.ContainsKey("baud") ? Int(tb, "baud") : KissTnc.Baud; if (tbaud <= 0) tbaud = 19200;
                                string terr = null; bool isTest = true;
                                if (ta == "test") terr = KissTest.Start(tcom, tbaud, tb.ContainsKey("listen") ? Math.Max(5, Math.Min(120, Int(tb, "listen"))) : 30);
                                else if (ta == "kisson") terr = KissTest.SwitchToKiss(tcom, tbaud, Str(tb, "kind") ?? "tnc2");
                                else if (ta == "tx") terr = KissTest.Transmit(tcom, tbaud);
                                else isTest = false;
                                if (isTest) { if (terr != null) { SendJson(s, new Dictionary<string, object> { { "error", terr } }, 400); return; } SendJson(s, KissTest.State()); return; }
                            }
                            else if (r.Q.ContainsKey("test")) { SendJson(s, KissTest.State()); return; }
                            var keys = new[] { "tncType", "kissCom", "kissBaud", "kissTcp", "kissRemote", "kissTxDelay", "kissPersist", "kissSlot", "kissParams", "kissInit" };
                            if (r.Method == "POST") { var b = Body(r); foreach (var k in keys) if (b.ContainsKey(k)) Settings.Set(k, Str(b, k) ?? ""); }
                            var o = new Dictionary<string, object>();
                            foreach (var k in keys) o[k] = Settings.Get(k) ?? "";
                            o["type"] = KissTnc.Enabled ? "kiss" : "direwolf"; o["com"] = KissTnc.Com; o["baud"] = KissTnc.Baud; o["tcp"] = KissTnc.TcpPort; o["remote"] = KissTnc.Remote; o["running"] = KissTnc.Current != null;
                            SendJson(s, o); return;
                        }
                    case "/api/wx/lightning":
                        {
                            Func<string, double> q = k => { double v; string t; return r.Q.TryGetValue(k, out t) && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : double.NaN; };
                            SendJson(s, Weather.LightningSpots(q("s"), q("w"), q("n"), q("e"), q("lat"), q("lon"))); return;
                        }
                    case "/api/wx/alerts":
                        {
                            Func<string, double> q = k => { double v; string t; return r.Q.TryGetValue(k, out t) && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : double.NaN; };
                            double s0 = q("s"), w0 = q("w"), n0 = q("n"), e0 = q("e"), la = q("lat"), lo = q("lon");
                            if (double.IsNaN(s0) || double.IsNaN(w0) || double.IsNaN(n0) || double.IsNaN(e0)) { s0 = -90; w0 = -180; n0 = 90; e0 = 180; }
                            SendJson(s, Weather.Alerts(s0, w0, n0, e0, double.IsNaN(la) || double.IsNaN(lo) ? (double?)null : la, double.IsNaN(lo) ? (double?)null : lo)); return;
                        }
                    case "/api/groups":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string act = Str(b, "action") ?? "";
                                if (act == "save") { var l = b["groups"] as System.Collections.IEnumerable; Groups.Save(l == null ? new List<Dictionary<string, object>>() : l.Cast<object>().Select(x => x as Dictionary<string, object>).Where(x => x != null).ToList()); }
                                else if (act == "post") Groups.Post(Str(b, "name"), Str(b, "text"));
                                else if (act == "remove") Groups.Remove(Str(b, "name"), Str(b, "call"));
                                else if (act == "autoAnswer") Settings.Set("autoAnswer", Bool(b, "on") ? "true" : "false");
                            }
                            SendJson(s, Groups.State()); return;
                        }
                    case "/api/acsend":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                string act = Str(b, "action") ?? "";
                                Func<string, long> num = k => b.ContainsKey(k) && b[k] != null ? Convert.ToInt64(b[k]) : 0;
                                if (act == "start") AcBeacons.Start(Str(b, "hex"), Str(b, "via"), num("every"), Str(b, "from"), Str(b, "path"));
                                else if (act == "stop") AcBeacons.Stop(Str(b, "hex"));
                                else if (act == "autoShips") AcBeacons.SetShipAuto(Bool(b, "on"), Str(b, "via"), num("every"), Str(b, "from"), Str(b, "path"), Bool(b, "ships"), Bool(b, "wsf"));
                                else if (act == "auto") AcBeacons.SetAuto(Bool(b, "on"), Str(b, "via"), num("every"), Str(b, "from"), Str(b, "path"), !b.ContainsKey("planes") || Bool(b, "planes"), Bool(b, "ships"), Bool(b, "wsf"));
                            }
                            SendJson(s, new Dictionary<string, object> { { "list", AcBeacons.List() }, { "auto", AcBeacons.Auto() }, { "shipAuto", AcBeacons.ShipAuto() }, { "max", AcBeacons.MaxAtOnce }, { "killsPending", KillQueue.Pending() } }); return;
                        }
                    case "/api/objects":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("foreign"))
                                {
                                    // Edit or remove another station's object. A linked owner applies it and sends it under its own call;
                                    // otherwise this station takes the object over and sends it under its own call.
                                    string op = Str(b, "foreign"), fname = (Str(b, "target") ?? "").Trim(), owner = (Str(b, "owner") ?? "").Trim().ToUpperInvariant(), note = Str(b, "note") ?? "";
                                    if (fname.Length == 0) throw new Exception("Which object?");
                                    var before = new Dictionary<string, object> { { "name", fname }, { "lat", b.ContainsKey("oldLat") ? b["oldLat"] : b["lat"] }, { "lon", b.ContainsKey("oldLon") ? b["oldLon"] : b["lon"] }, { "sym", Str(b, "oldSym") ?? Str(b, "sym") }, { "comment", Str(b, "oldComment") ?? "" }, { "from", owner }, { "every", 10 }, { "via", "rf" }, { "path", "WIDE2-1" } };
                                    string oid = Links.OwnerIdFor(owner);
                                    if (oid != null)
                                    {
                                        var obj = new Dictionary<string, object>(); foreach (var k in new[] { "lat", "lon", "sym", "comment", "every", "via", "path" }) if (b.ContainsKey(k)) obj[k] = b[k];
                                        Links.ObjEdit(oid, op == "remove" ? "remove" : "edit", fname, obj, note, null);
                                        SendJson(s, new Dictionary<string, object> { { "routed", oid == "*" ? "the linked station that sends it" : Links.NameOfPublic(oid) }, { "objects", ObjectBeacons.List() } }); return;
                                    }
                                    string me = Links.ObjectCall() ?? Station.Call() ?? "";
                                    if (op == "remove")
                                    {
                                        KillQueue.Add(new Dictionary<string, object> { { "name", fname }, { "lat", Convert.ToDouble(before["lat"], System.Globalization.CultureInfo.InvariantCulture) }, { "lon", Convert.ToDouble(before["lon"], System.Globalization.CultureInfo.InvariantCulture) }, { "sym", Str(before, "sym").Length == 2 ? Str(before, "sym") : "//" }, { "from", me }, { "via", Str(b, "via") ?? "rf" } });
                                        ObjLog.Add("removed", fname, before, null, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, owner, "", (note.Length > 0 ? note + " · " : "") + "taken over from " + owner + " and killed under " + me);
                                    }
                                    else
                                    {
                                        var n = new Dictionary<string, object>(b); n["name"] = fname; n["oldName"] = ""; n["from"] = me; n["taken"] = owner; if (!n.ContainsKey("every")) n["every"] = 10; if (!n.ContainsKey("path")) n["path"] = "WIDE2-1";
                                        var rec = ObjectBeacons.Save(n);
                                        ObjLog.Add("takenOver", fname, before, rec, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, owner, "", (note.Length > 0 ? note + " · " : "") + "taken over from " + owner);
                                    }
                                    SendJson(s, new Dictionary<string, object> { { "taken", true }, { "objects", ObjectBeacons.List() } }); return;
                                }
                                if (b.ContainsKey("restore"))
                                {
                                    var e = ObjLog.Find(Str(b, "restore")); if (e == null) throw new Exception("That change isn't in the log any more.");
                                    var snap = e.ContainsKey("before") ? e["before"] as Dictionary<string, object> : null; if (snap == null) throw new Exception("There's nothing to restore for that change.");
                                    string rname = Links.S2(snap, "name"), oid = Links.S2(e, "ownerId");
                                    var mine = ObjectBeacons.Get(rname);
                                    bool here = mine != null || oid == Links.MyIdPublic || string.IsNullOrEmpty(oid) || !Links.On;
                                    if (!here && oid != Links.MyIdPublic) { Links.ObjEdit(oid, "restore", rname, snap, "restored", null); SendJson(s, new Dictionary<string, object> { { "routed", Links.NameOfPublic(oid) }, { "objects", ObjectBeacons.List() } }); return; }
                                    var n = new Dictionary<string, object>(snap); n["oldName"] = rname; n.Remove("taken");
                                    if (Links.S2(e, "action") == "takenOver" && Links.S2(e, "byId") == Links.MyIdPublic) { ObjectBeacons.Delete(rname); ObjLog.Add("restored", rname, mine, null, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, Links.S2(e, "ownerCall"), "", "gave " + rname + " back to " + Links.S2(e, "ownerCall")); }
                                    else
                                    {
                                        if (string.IsNullOrEmpty(Links.S2(n, "from"))) n["from"] = Links.ObjectCall() ?? Station.Call() ?? "";
                                        var rec = ObjectBeacons.Save(n);
                                        ObjLog.Add("restored", rname, mine, rec, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, Links.S2(rec, "from"), Links.MyIdPublic, "");
                                    }
                                    SendJson(s, new Dictionary<string, object> { { "restored", true }, { "objects", ObjectBeacons.List() } }); return;
                                }
                                if (b.ContainsKey("killName"))
                                {
                                    // A one-off kill for an object your callsign sent from elsewhere.
                                    string kn = (Str(b, "killName") ?? "").Trim(), sym = Str(b, "sym") ?? "//", via = Str(b, "via") ?? "rf";
                                    if (kn.Length == 0 || kn.Length > 9 || sym.Length != 2) throw new Exception("That object can't be killed from here.");
                                    if (!System.Text.RegularExpressions.Regex.IsMatch((Str(b, "from") ?? "").ToUpperInvariant(), @"^[A-Z0-9]{1,6}(-\d{1,2})?$")) throw new Exception("That object wasn't sent by a callsign CommsUnit can send as.");
                                    KillQueue.Add(new Dictionary<string, object> { { "name", kn }, { "lat", Convert.ToDouble(b["lat"]) }, { "lon", Convert.ToDouble(b["lon"]) }, { "sym", sym }, { "from", Str(b, "from") ?? "" }, { "path", "WIDE2-1" }, { "via", via == "is" || via == "both" ? via : "rf" }, { "comment", "" } });
                                }
                                else if (b.ContainsKey("delete") && Links.ObjectsGoToNc)
                                {
                                    var o = ObjectBeacons.List().FirstOrDefault(x => Links.S2(x, "name") == Str(b, "delete"));
                                    if (o != null && Links.S2(o, "nc") != "1") ObjectBeacons.Delete(Str(b, "delete"));   // this station's own, sent before Net Control
                                    else { var rq = Links.RequestObject(o ?? new Dictionary<string, object> { { "name", Str(b, "delete") }, { "lat", b.ContainsKey("lat") ? b["lat"] : 0 }, { "lon", b.ContainsKey("lon") ? b["lon"] : 0 } }, true); SendJson(s, new Dictionary<string, object> { { "requested", rq }, { "objects", ObjectBeacons.List() } }); return; }
                                }
                                else if (b.ContainsKey("delete") && Links.NcPublishes && ObjectBeacons.List().Any(x => Links.S2(x, "name") == Str(b, "delete") && Links.S2(x, "nc") == "1"))
                                {
                                    var o = ObjectBeacons.List().First(x => Links.S2(x, "name") == Str(b, "delete")); Links.Publish(o, null, true);
                                }
                                else if (b.ContainsKey("sendNow")) { string sn = Str(b, "sendNow") ?? ""; SendJson(s, new Dictionary<string, object> { { "message", sn == "*" ? ObjectBeacons.SendAllNow() : ObjectBeacons.SendNow(sn) } }); return; }
                                else if (b.ContainsKey("delete")) { var dn = Str(b, "delete"); var bef = ObjectBeacons.Get(dn); ObjectBeacons.Delete(dn); if (bef != null) ObjLog.Add("removed", dn, bef, null, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, Links.S2(bef, "from"), Links.MyIdPublic, ""); }
                                else if (b.ContainsKey("objRequest"))
                                {
                                    string act = Str(b, "objRequest");
                                    if (act == "approve") Links.Decide(Str(b, "id"), true, null, false);
                                    else if (act == "deny") Links.Decide(Str(b, "id"), false, Str(b, "note"), false);
                                    else if (act == "cancel") Links.CancelRequest(Str(b, "id"));
                                    else if (act == "policy") Links.SetPolicy(Str(b, "station"), Str(b, "policy"));
                                    else if (act == "pubVia") Settings.Set("ncPubVia", Str(b, "value") ?? "rf");
                                    else if (act == "pubTx") Settings.Set("ncPubTx", Str(b, "value") ?? "nearest");
                                    var st = Links.ObjState(); st["objects"] = ObjectBeacons.List(); SendJson(s, st); return;
                                }
                                else if (b.ContainsKey("import"))
                                {
                                    var rows = ((System.Collections.IEnumerable)b["import"]).Cast<object>().OfType<Dictionary<string, object>>().ToList();
                                    var res = ObjectBeacons.Import(rows, Bool(b, "replace"));
                                    res["objects"] = ObjectBeacons.List(); res["tnc"] = Jobs.TncRunning && ObjectBeacons.KissPort > 0;
                                    SendJson(s, res); return;
                                }
                                else if (Links.ObjectsGoToNc) { var rq = Links.RequestObject(b, false); SendJson(s, new Dictionary<string, object> { { "requested", rq }, { "objects", ObjectBeacons.List() } }); return; }
                                else if (Links.NcPublishes) { Links.Publish(b, null, false); SendJson(s, new Dictionary<string, object> { { "published", true }, { "objects", ObjectBeacons.List() }, { "tnc", Jobs.TncRunning && ObjectBeacons.KissPort > 0 } }); return; }
                                else
                                {
                                    string on0 = (Str(b, "oldName") ?? "").Trim(); var bef = ObjectBeacons.Get(on0.Length > 0 ? on0 : (Str(b, "name") ?? "").Trim());
                                    var rec = ObjectBeacons.Save(b);
                                    if (bef == null || ObjLog.Differs(bef, rec)) ObjLog.Add(bef == null ? "created" : "changed", Links.S2(rec, "name"), bef, rec, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, Links.S2(rec, "from"), Links.MyIdPublic, "");
                                }
                            }
                            if (r.Q.ContainsKey("log")) { SendJson(s, new Dictionary<string, object> { { "log", ObjLog.Recent() }, { "me", Links.MyIdPublic }, { "nc", Links.IsNc } }); return; }
                            if (r.Q.ContainsKey("nc")) { var st = Links.ObjState(); st["objects"] = ObjectBeacons.List(); SendJson(s, st); return; }
                            SendJson(s, new Dictionary<string, object> { { "objects", ObjectBeacons.List() }, { "tnc", Jobs.TncRunning && ObjectBeacons.KissPort > 0 } }); return;
                        }
                    case "/api/acreg":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (Bool(b, "download")) AcRegistry.Download();
                                if (b.ContainsKey("roles")) { Settings.Set("acRoles", Str(b, "roles") ?? ""); Adsb.Reclassify(); }
                                if (b.ContainsKey("tagHex")) { Adsb.SetTag(Str(b, "tagHex"), Str(b, "tagRole")); Adsb.Reclassify(); }
                                if (b.ContainsKey("typeLookup")) Settings.Set("acTypeLookup", Bool(b, "typeLookup") ? "true" : "false");
                            }
                            var fd = AcRegistry.FileDate;
                            SendJson(s, new Dictionary<string, object> { { "state", AcRegistry.State }, { "detail", AcRegistry.Detail }, { "count", AcRegistry.Count },
                                { "date", fd == DateTime.MinValue ? "" : fd.ToString("yyyy-MM-dd") }, { "roles", Settings.Get("acRoles") ?? "" }, { "typeLookup", AcTypes.Enabled }, { "types", AcTypes.Count } }); return;
                        }
                    case "/api/popout":
                        {
                            Ui.Launch("http://127.0.0.1:" + Program.Port + "/?t=" + Program.Token + "&view=map", "map");
                            SendJson(s, Ok()); return;
                        }
                    case "/api/ais":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("testFile") && Devices.Fake) { SendJson(s, Ais.DecodeFile(Str(b, "testFile"))); return; }
                                if (b.ContainsKey("tagMmsi")) { Ais.SetShipTag(Str(b, "tagMmsi"), Ais.NormRole(Str(b, "tagRole"))); SendJson(s, new Dictionary<string, object> { { "roles", Settings.Get("shRoles") ?? "" } }); return; }
                                if (b.ContainsKey("nameMmsi")) { Ais.SetUserName(Str(b, "nameMmsi"), Str(b, "name")); SendJson(s, new Dictionary<string, object> { { "names", Settings.Get("shNames") ?? "" } }); return; }
                                if (b.ContainsKey("shNames")) { Settings.Set("shNames", Str(b, "shNames") ?? ""); Ais.Renamed(); SendJson(s, new Dictionary<string, object> { { "names", Settings.Get("shNames") ?? "" } }); return; }
                                if (b.ContainsKey("shRoles")) { Settings.Set("shRoles", Str(b, "shRoles") ?? ""); SendJson(s, new Dictionary<string, object> { { "roles", Settings.Get("shRoles") ?? "" } }); return; }
                                foreach (var k in new[] { "aisSource", "aisHost", "aisProto", "aisShow", "aisWeb", "aisWebOn" }) if (b.ContainsKey(k)) Settings.Set(k, Str(b, k));
                                if (b.ContainsKey("aisPort")) Settings.Set("aisPort", Int(b, "aisPort").ToString());
                                Ais.Apply();
                            }
                            SendJson(s, new Dictionary<string, object> { { "web", Settings.Get("aisWeb") ?? "" }, { "webDefault", Ais.WebDefault }, { "webOn", Ais.WebOn }, { "webState", Ais.WebState }, { "webDetail", Ais.WebDetail }, { "source", Ais.Source }, { "on", (Ais.Source ?? "off") != "off" }, { "host", Settings.Get("aisHost") ?? "127.0.0.1" }, { "port", Ais.Port }, { "proto", Ais.Proto }, { "show", Ais.Show }, { "state", Ais.State }, { "detail", Ais.Detail }, { "roles", Settings.Get("shRoles") ?? "" }, { "names", Settings.Get("shNames") ?? "" } }); return;
                        }
                    case "/api/sdr":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                string act = Str(b, "action") ?? "";
                                if (act == "install") Sdr.Install(Str(b, "tool"));
                                else if (act == "installAll") { foreach (var t in new[] { "zadig", "ais", "ais-sdrplay", "adsb" }) if (Sdr.Status(t) != "ready") Sdr.Install(t); }
                                else if (act == "zadig") Sdr.OpenZadig();
                                else if (act == "start") Sdr.Start(Str(b, "which"));
                                else if (act == "stop") Sdr.Stop(Str(b, "which"));
                                else if (act == "set")
                                {
                                    string w = Str(b, "which");
                                    if (w != "ais" && w != "adsb") throw new Exception("unknown decoder");
                                    if (b.ContainsKey("index")) Settings.Set(w + "SdrIndex", Int(b, "index").ToString());
                                    if (b.ContainsKey("args")) Settings.Set(w + "SdrArgs", Str(b, "args") ?? "");
                                    if (b.ContainsKey("kind") && w == "ais") Settings.Set("aisSdrKind", Str(b, "kind") ?? "");
                                }
                            }
                            int ai, di; int.TryParse(Settings.Get("aisSdrIndex"), out ai); int.TryParse(Settings.Get("adsbSdrIndex"), out di);
                            SendJson(s, new Dictionary<string, object> {
                                { "devices", Sdr.Devices() },
                                { "tools", new Dictionary<string, object> { { "ais", Sdr.Status(Settings.Get("aisSdrKind") == "sdrplay" ? "ais-sdrplay" : "ais") }, { "adsb", Sdr.Status("adsb") }, { "zadig", Sdr.Status("zadig") } } },
                                { "all", new Dictionary<string, object> { { "zadig", Sdr.Status("zadig") }, { "ais", Sdr.Status("ais") }, { "ais-sdrplay", Sdr.Status("ais-sdrplay") }, { "adsb", Sdr.Status("adsb") } } },
                                { "running", new Dictionary<string, object> { { "ais", Sdr.Running("ais") }, { "adsb", Sdr.Running("adsb") } } },
                                { "index", new Dictionary<string, object> { { "ais", ai }, { "adsb", di } } },
                                { "args", new Dictionary<string, object> { { "ais", Settings.Get("aisSdrArgs") ?? "" }, { "adsb", Settings.Get("adsbSdrArgs") ?? "" } } },
                                { "defaults", new Dictionary<string, object> { { "ais", Sdr.DefaultArgs("ais", ai) }, { "adsb", Sdr.DefaultArgs("adsb", di) } } },
                                { "tail", new Dictionary<string, object> { { "ais", Sdr.Tail("ais") }, { "adsb", Sdr.Tail("adsb") } } } }); return;
                        }
                    case "/api/adsb":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("testFile") && Devices.Fake) { SendJson(s, Adsb.DecodeFile(Str(b, "testFile"), Str(b, "mode") ?? "raw")); return; }
                                if (Str(b, "action") == "probe") { SendJson(s, Adsb.Feeds.Probe(Str(b, "host") ?? "", Str(b, "skip") ?? "", Str(b, "main") ?? "")); return; }
                                if (b.ContainsKey("source")) Settings.Set("adsbSource", Str(b, "source"));
                                if (b.ContainsKey("feeds")) { var fl = b["feeds"] as System.Collections.IEnumerable; Adsb.Feeds.Set(fl == null ? new object[0] : fl.Cast<object>().ToArray()); }
                                Adsb.Configure(Bool(b, "on"), Str(b, "host"), b.ContainsKey("port") ? Int(b, "port") : 0, Str(b, "mode"));
                            }
                            SendJson(s, new Dictionary<string, object> { { "on", Adsb.On }, { "source", Adsb.Source }, { "host", Settings.Get("adsbHost") ?? "127.0.0.1" }, { "port", Settings.Get("adsbPort") ?? "30003" }, { "mode", Settings.Get("adsbMode") == "raw" ? "raw" : "sbs" }, { "state", Adsb.State }, { "detail", Adsb.Detail }, { "feeds", Adsb.Feeds.Snapshot(true) } }); return;
                        }
                    case "/api/istx":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("gen")) { if (!License.LooksAmateur(Str(b, "gen"))) throw new Exception("A passcode can only be made for an amateur callsign."); SendJson(s, new Dictionary<string, object> { { "pass", AprsIs.Passcode(Str(b, "gen")) } }); return; }
                                if (b.ContainsKey("send"))
                                {
                                    var err = AprsIs.Send(Str(b, "src"), Str(b, "send"), Str(b, "what") ?? "packet");
                                    if (err != null) throw new Exception("Not sent to APRS-IS: " + err + ".");
                                    SendJson(s, Ok()); return;
                                }
                                if (b.ContainsKey("alsoCall")) { var err = AlsoIs.Configure(Str(b, "alsoCall"), Str(b, "alsoPass")); if (err != null) throw new Exception(err[0].ToString().ToUpperInvariant() + err.Substring(1) + "."); }
                                if (b.ContainsKey("alsoCheck")) AlsoIs.CheckNow();
                                if (b.ContainsKey("beaconNow")) { var err = IsBeacon.SendNow(); if (err != null) throw new Exception("Not sent: " + err + "."); SendJson(s, Ok()); return; }
                                bool changed = false;
                                if (b.ContainsKey("tx")) { string v = Bool(b, "tx") ? "true" : "false"; if (v != Settings.Get("isTx")) { Settings.Set("isTx", v); changed = true; } }
                                if (b.ContainsKey("pass")) { string v = (Str(b, "pass") ?? "").Trim(); if (v.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(v, @"^-?\d{1,5}$")) throw new Exception("The passcode is a number, up to 5 digits."); if (v != (Settings.Get("isPass") ?? "")) { Settings.Set("isPass", v); changed = true; } }
                                if (b.ContainsKey("beacon")) Settings.Set("isBeacon", Program.Json.Serialize(b["beacon"]));
                                if (changed) AprsIs.Reconnect();
                            }
                            var bc = IsBeacon.Cfg(); object every; bc.TryGetValue("every", out every);
                            SendJson(s, new Dictionary<string, object> { { "also", AlsoIs.Status() }, { "tx", AprsIs.TxEnabled }, { "hasPass", AprsIs.Pass.Length > 0 }, { "verified", AprsIs.Verified }, { "state", AprsIs.State }, { "server", AprsIs.Server }, { "lic", AprsIs.LicenseNote }, { "licBlock", AprsIs.LicenseBlock }, { "rx", Settings.Get("aprsis") == "true" }, { "rxConn", AprsIs.RxConn }, { "rxKm", AprsIs.FilterKm() }, { "igOn", Igate.On }, { "beaconEvery", every ?? 0 } }); return;
                        }
                    case "/api/aprsis":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("conn")) Settings.Set("isRxConn", Bool(b, "conn") ? "true" : "false");
                                AprsIs.Configure(Bool(b, "on"), Str(b, "call") ?? "", Convert.ToDouble(b.ContainsKey("lat") ? b["lat"] : 0, System.Globalization.CultureInfo.InvariantCulture),
                                    Convert.ToDouble(b.ContainsKey("lon") ? b["lon"] : 0, System.Globalization.CultureInfo.InvariantCulture), Math.Max(5, Math.Min(20000, Int(b, "km"))));
                            }
                            SendJson(s, new Dictionary<string, object> { { "state", AprsIs.State }, { "server", AprsIs.Server }, { "conn", AprsIs.RxConn } }); return;
                        }
                    case "/api/digi":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); bool wasOn = Igate.On; string wasPass = AprsIs.Pass;
                                foreach (var k in new[] { "digiMode", "digiAliases", "digiMaxHops", "igOn", "igTx", "igTxPath" }) if (b.ContainsKey(k)) Settings.Set(k, Str(b, k) ?? "");
                                if (Igate.On && b.ContainsKey("pass")) { Settings.Set("isPass", Str(b, "pass") ?? ""); }
                                if (Igate.On != wasOn && !Igate.On) AprsIs.Reconnect();   // log back in without the passcode if nothing else needs it
                                if (Igate.On && (!wasOn || AprsIs.Pass != wasPass))
                                {
                                    // the IGate needs CommsUnit's APRS-IS connection, logged in with the passcode
                                    var pos = Station.Pos(); string call = Station.Call() ?? "";
                                    if (pos != null && call.Length > 0 && Settings.Get("aprsis") != "true") AprsIs.Configure(true, call, Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]), 50);
                                    else AprsIs.Reconnect();
                                }
                            }
                            SendJson(s, new Dictionary<string, object> { { "digiMode", Digi.Mode }, { "digiAliases", Settings.Get("digiAliases") ?? "" }, { "digiMaxHops", Settings.Get("digiMaxHops") ?? "2" },
                                { "digiCount", Digi.Count }, { "digiLast", Digi.LastAt }, { "digiDetail", Digi.Detail }, { "dwDigi", Digi.DireWolfDigiOn() },
                                { "igOn", Igate.On }, { "igTx", Igate.TxOn }, { "igTxPath", Settings.Get("igTxPath") ?? "WIDE1-1" }, { "igUp", Igate.Up }, { "igDown", Igate.Down }, { "igDetail", Igate.Detail }, { "dwIgate", Igate.DireWolfIgateOn() },
                                { "isState", AprsIs.State }, { "isVerified", AprsIs.Verified }, { "isServer", AprsIs.Server }, { "hasPass", AprsIs.Pass.Length > 0 } });
                            return;
                        }
                    case "/api/ref":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                try
                                {
                                    if (a == "download") RefDocs.Download(Str(b, "id"));
                                    else if (a == "import") RefDocs.Import(Str(b, "id"), Str(b, "title"), Str(b, "version"), Str(b, "name"), Str(b, "data"));
                                    else if (a == "delete") RefDocs.Delete(Str(b, "id"));
                                    else throw new Exception("Unknown action");
                                }
                                catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                            }
                            SendJson(s, RefDocs.List()); return;
                        }
                    case "/api/forms":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                try
                                {
                                    if (a == "send" || a == "save") { SendJson(s, Links.FormSave(b, a == "send")); return; }
                                    if (a == "read") { SendJson(s, Links.FormRead(Str(b, "id"))); return; }
                                    if (a == "reply") { SendJson(s, Links.FormReply(Str(b, "id"), b.ContainsKey("reply") ? b["reply"] as Dictionary<string, object> : null)); return; }
                                    if (a == "delete") { Links.FormDelete(Str(b, "id")); SendJson(s, new Dictionary<string, object> { { "ok", true } }); return; }
                                    SendJson(s, new Dictionary<string, object> { { "error", "Unknown action" } }, 400); return;
                                }
                                catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                            }
                            SendJson(s, new Dictionary<string, object> { { "list", Links.FormList() }, { "me", Links.MyId }, { "myName", Links.MyNamePublic ?? "" } }); return;
                        }
                    case "/api/chat":
                        {
                            if (r.Method == "POST") { var b = Body(r); SendJson(s, Links.SendChat(Str(b, "to"), Str(b, "text"))); return; }
                            SendJson(s, new Dictionary<string, object> { { "list", Links.ChatLog() }, { "me", Links.MyId } }); return;
                        }
                    case "/api/links":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string act = Str(b, "action") ?? "";
                                if (act == "on") { Settings.Set("linkOn", Str(b, "on") == "true" ? "true" : "false"); if (!string.IsNullOrEmpty(Str(b, "name"))) Settings.Set("linkName", Str(b, "name")); int lp; if (int.TryParse(Str(b, "port"), out lp) && lp > 0) Settings.Set("linkPort", lp.ToString()); if (Str(b, "on") == "true" && Links.SignedOffAt > 0) Links.Rejoin(); else Links.Apply(); }
                                else if (act == "pair") { var tok = Links.Pair(Str(b, "addr"), Int(b, "port") > 0 ? Int(b, "port") : 7373, Str(b, "network")); var res = Links.Get(); res["token"] = tok; SendJson(s, res); return; }
                                else if (act == "code") { var res = Links.Get(); res["paired"] = Links.FinishPair(Str(b, "token"), Str(b, "code")); SendJson(s, res); return; }
                                else if (act == "update") Links.Update(Str(b, "id"), b);
                                else if (act == "unpair") Links.Unpair(Str(b, "id"));
                                else if (act == "signoff") { string did; try { did = Links.SignOff(); } catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; } var res = Links.Get(); res["handed"] = did; SendJson(s, res); return; }
                                else if (act == "rejoin") Links.Rejoin();
                                else if (act == "testRf") { Links.TestRf(Str(b, "line") ?? ""); SendJson(s, Ok()); return; }
                                else if (act == "gwDecline") Links.SetDecline(Str(b, "on") == "true");
                                else if (act == "nc") Links.NcAction(Str(b, "op"), Str(b, "on"));
                                else if (act == "objCall") Links.SetObjectCall(Str(b, "which"), Str(b, "call"));
                                else if (act == "hostSelf") Links.SetHostSelf(Str(b, "on") == "true");
                                else if (act == "hostPick") Links.SetHostPick(Str(b, "id"));
                                else if (act == "msgVia")
                                {
                                    var e = Links.MsgVia(Str(b, "vid"), Str(b, "route") ?? "rf", Str(b, "to") ?? "", Str(b, "info") ?? "", AprsIs.Pass);
                                    SendJson(s, new Dictionary<string, object> { { "ok", e == null }, { "error", e ?? "" } }); return;
                                }
                            }
                            if (r.Q.ContainsKey("recent")) { SendJson(s, new Dictionary<string, object> { { "items", Links.Recent() } }); return; }
                            SendJson(s, Links.Get()); return;
                        }
                    case "/api/connections":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string act = Str(b, "action");
                                if (b.ContainsKey("list")) Connections.Save(b["list"]);
                                else if (act != null)
                                {
                                    var v = DataLinks.Get(Str(b, "key") ?? ""); if (v == null) throw new Exception("That VARA modem isn't running.");
                                    if (act == "connect") v.Connect(Str(b, "to")); else if (act == "disconnect") v.Disconnect();
                                    else if (act == "listen") { v.ListenWanted = Str(b, "on") != "false"; v.Listen(v.ListenWanted); }
                                    else if (act == "send") { var e = v.SendData(Str(b, "text") ?? ""); if (e != null) throw new Exception(e); }
                                    else if (act == "restart") { DataLinks.Reload(); }
                                }
                                else if (b.ContainsKey("varaExe")) { Settings.Set(Str(b, "kind") == "hf" ? "varaHfExe" : "varaFmExe", Str(b, "varaExe")); }
                            }
                            SendJson(s, Connections.Get()); return;
                        }
                    case "/api/devices": SendJson(s, Devices.Get()); return;
                    case "/api/levels": SendJson(s, Levels.All()); return;
                    case "/api/adapters": SendJson(s, Adapters.List()); return;
                    case "/api/settings": AppSettings(r, s); return;
                    case "/api/geocode": Geocode(r, s); return;
                    case "/api/gps": { int bd = 0; if (r.Q.ContainsKey("baud")) int.TryParse(r.Q["baud"], out bd); SendJson(s, Gps.Read(r.Q.ContainsKey("source") ? r.Q["source"] : "windows", bd)); return; }
                    case "/leaflet.js": ServeResource(s, "leaflet.js", "text/javascript; charset=utf-8"); return;
                    case "/leaflet.css": ServeResource(s, "leaflet.css", "text/css; charset=utf-8"); return;
                    case "/icon.png": ServeResource(s, "icon.png", "image/png"); return;
                    case "/api/events": Sse(r, s); return;
                    case "/api/info": SendJson(s, Info()); return;
                    case "/api/run": Run(r, s); return;
                    case "/api/input": { var b = Body(r); Jobs.Input(Int(b, "job"), Str(b, "text") ?? ""); SendJson(s, Ok()); return; }
                    case "/api/stop": { var b = Body(r); Jobs.Stop(Int(b, "job")); SendJson(s, Ok()); return; }
                    case "/api/jobs": SendJson(s, Jobs.List()); return;
                    case "/api/read": ReadFile(r, s); return;
                    case "/api/write": WriteFile(r, s); return;
                    case "/api/list": ListDir(r, s); return;
                    case "/api/pick": Pick(r, s); return;
                    case "/api/open": OpenThing(r, s); return;
                    case "/api/tooldir": SetToolDir(r, s); return;
                    case "/api/mkdir": { var b = Body(r); string p = Program.ResolvePath(Str(b, "path")); Directory.CreateDirectory(p); SendJson(s, new Dictionary<string, object> { { "ok", true }, { "path", p } }); return; }
                }
                Send(s, 404, "text/plain", Encoding.UTF8.GetBytes("not found"));
            }
            catch (Exception ex)
            {
                Log.Write("API " + r.Path + ": " + ex.Message);
                SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400);
            }
        }

        static Dictionary<string, object> Ok() { return new Dictionary<string, object> { { "ok", true } }; }
        static Dictionary<string, object> Body(Request r)
        {
            return string.IsNullOrEmpty(r.Body) ? new Dictionary<string, object>() : Program.Json.Deserialize<Dictionary<string, object>>(r.Body);
        }
        static string Str(Dictionary<string, object> b, string k) { object v; return b.TryGetValue(k, out v) && v != null ? v.ToString() : null; }
        static int Int(Dictionary<string, object> b, string k) { return Convert.ToInt32(b[k]); }
        static bool Bool(Dictionary<string, object> b, string k) { object v; return b.TryGetValue(k, out v) && v is bool && (bool)v; }

        internal static byte[] Resource(string name)
        {
            var asm = Assembly.GetExecutingAssembly();
            string res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(name));
            if (res == null) return null;
            using (var st = asm.GetManifestResourceStream(res))
            using (var ms = new MemoryStream()) { st.CopyTo(ms); return ms.ToArray(); }
        }

        void ServeIndex(Stream s)
        {
            // Allow a side-loaded ui.html (next to the exe) to override the built-in one, for easy tweaking.
            string side = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui.html");
            string html = File.Exists(side) ? File.ReadAllText(side) : Encoding.UTF8.GetString(Resource("ui.html"));
            html = html.Replace("__TOKEN__", Program.Token);
            Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html),
                 "Content-Security-Policy: default-src 'self' 'unsafe-inline' data:; connect-src 'self'; img-src 'self' data: https://tile.openstreetmap.org\r\n");
        }

        void ServeResource(Stream s, string name, string type)
        {
            var b = Resource(name);
            if (b == null) { Send(s, 404, "text/plain", new byte[0]); return; }
            Send(s, 200, type, b);
        }

        void Sse(Request r, Stream s)
        {
            long since = 0;
            string v;
            if (r.Q.TryGetValue("since", out v)) long.TryParse(v, out since);
            if (r.Headers.TryGetValue("Last-Event-ID", out v)) { long le; if (long.TryParse(v, out le)) since = Math.Max(since, le); }
            var head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\nConnection: keep-alive\r\n\r\n");
            s.Write(head, 0, head.Length);
            s.Flush();
            Program.ClientConnected();
            try
            {
                var hello = Encoding.UTF8.GetBytes("retry: 1000\n\n");
                s.Write(hello, 0, hello.Length); s.Flush();
                while (true)
                {
                    var evs = Events.Wait(since, 15000);
                    var sb = new StringBuilder();
                    if (evs.Count == 0) sb.Append(": ping\n\n");
                    foreach (var e in evs) { sb.Append("id: ").Append(e.Key).Append("\ndata: ").Append(e.Value).Append("\n\n"); since = e.Key; }
                    var b = Encoding.UTF8.GetBytes(sb.ToString());
                    s.Write(b, 0, b.Length);
                    s.Flush();
                }
            }
            catch { }
            finally { Program.ClientDisconnected(); }
        }

        object Info()
        {
            var tools = new Dictionary<string, object>();
            foreach (var t in Program.Tools) tools[t] = Program.HasTool(Program.ToolDir, t);
            var confs = new List<string>();
            var docs = new List<string>();
            try { confs = Directory.GetFiles(Program.ToolDir, "*.conf").Select(Path.GetFileName).OrderBy(x => x).ToList(); } catch { }
            try { docs = Directory.GetFiles(Path.Combine(Program.ToolDir, "doc")).Select(Path.GetFileName).OrderBy(x => x).ToList(); } catch { }
            return new Dictionary<string, object> {
                { "toolDir", Program.ToolDir }, { "tools", tools }, { "confs", confs }, { "docs", docs },
                { "studioVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3) }, { "direwolfVersion", DwVersion.Get() }, { "online", Net.Online },
                { "windows", Program.IsWindows }, { "seq", Events.Current }, { "jobs", Jobs.List() },
                { "home", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) },
                { "sep", Path.DirectorySeparatorChar.ToString() }
            };
        }

        void Run(Request r, Stream s)
        {
            var b = Body(r);
            var args = new List<string>();
            object a;
            if (b.TryGetValue("args", out a) && a is System.Collections.ArrayList)
                foreach (var x in (System.Collections.ArrayList)a) args.Add(Convert.ToString(x));
            var job = Jobs.Start(Str(b, "tool"), args, Str(b, "stdin"), Bool(b, "keepStdin"), Str(b, "cwd"));
            SendJson(s, new Dictionary<string, object> { { "job", job.Id } });
        }

        void ReadFile(Request r, Stream s)
        {
            string p = Program.ResolvePath(r.Q["path"]);
            if (!File.Exists(p)) { SendJson(s, new Dictionary<string, object> { { "exists", false }, { "path", p } }); return; }
            var fi = new FileInfo(p);
            if (fi.Length > 32 * 1024 * 1024) throw new Exception("File is too large to open here.");
            if (ConfMeta.IsConf(p)) { ConfMeta.Migrate(p); SendJson(s, new Dictionary<string, object> { { "exists", true }, { "path", p }, { "text", ConfMeta.Inject(p, File.ReadAllText(p)) } }); return; }
            SendJson(s, new Dictionary<string, object> { { "exists", true }, { "path", p }, { "text", File.ReadAllText(p) } });
        }

        void WriteFile(Request r, Stream s)
        {
            var b = Body(r);
            string p = Program.ResolvePath(Str(b, "path"));
            string text = Str(b, "text") ?? "";
            if (ConfMeta.IsConf(p)) text = ConfMeta.FromPage(p, text);   // CommsUnit's own lines go to its settings, not Dire Wolf's file
            if (Bool(b, "backup") && File.Exists(p))
            {
                try { File.Copy(p, p + ".bak", true); } catch { }
            }
            try
            {
                string dir = Path.GetDirectoryName(p);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (Program.IsWindows && !Bool(b, "lf")) text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
                File.WriteAllText(p, text, new UTF8Encoding(false));
            }
            catch (UnauthorizedAccessException)
            {
                throw new Exception("Windows would not let me save " + p + ". If Dire Wolf is under Program Files, move the folder somewhere like Documents.");
            }
            SendJson(s, new Dictionary<string, object> { { "ok", true }, { "path", p } });
        }

        void ListDir(Request r, Stream s)
        {
            string p = Program.ResolvePath(r.Q.ContainsKey("path") ? r.Q["path"] : "");
            string pattern = r.Q.ContainsKey("pattern") ? r.Q["pattern"] : "*";
            var files = new List<object>();
            if (Directory.Exists(p))
                foreach (var f in Directory.GetFiles(p, pattern).OrderByDescending(File.GetLastWriteTime))
                {
                    var fi = new FileInfo(f);
                    files.Add(new Dictionary<string, object> { { "name", fi.Name }, { "path", fi.FullName }, { "size", fi.Length }, { "modified", fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm") } });
                }
            SendJson(s, new Dictionary<string, object> { { "path", p }, { "exists", Directory.Exists(p) }, { "files", files } });
        }

        void Pick(Request r, Stream s)
        {
            var b = Body(r);
            if (!Program.IsWindows) { SendJson(s, new Dictionary<string, object> { { "unsupported", true } }); return; }
            string path = Ui.Pick(Str(b, "kind") ?? "open", Str(b, "filter"), Str(b, "initial"), Str(b, "title"));
            SendJson(s, new Dictionary<string, object> { { "path", path } });
        }

        void OpenThing(Request r, Stream s)
        {
            var b = Body(r);
            string target = Str(b, "target") ?? "";
            if (target.StartsWith("http://") || target.StartsWith("https://"))
            {
                if (Program.IsWindows)
                {
                    try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); Log.Write("Opened " + target); }
                    catch (Exception ex) { Log.Write("Couldn't open " + target + ": " + ex.Message); throw new Exception("Windows couldn't open the web page: " + ex.Message); }
                }
            }
            else
            {
                string p = Program.ResolvePath(target);
                if (!File.Exists(p) && !Directory.Exists(p)) throw new Exception("Not found: " + p);
                if (Program.IsWindows)
                {
                    if (Bool(b, "reveal") && File.Exists(p)) Process.Start("explorer.exe", "/select,\"" + p + "\"");
                    else Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
                }
            }
            SendJson(s, Ok());
        }

        void AppSettings(Request r, Stream s)
        {
            if (r.Method == "POST")
            {
                var b = Body(r);
                foreach (var kv in b)
                {
                    bool on = kv.Value is bool && (bool)kv.Value;
                    if (kv.Key == "runAtLogin") Startup.Enabled = on;
                    else if (kv.Key == "keepRunning" || kv.Key == "autoStart" || kv.Key == "autoRestart") Settings.Set(kv.Key, on ? "true" : "false");
                    else if (kv.Key == "units" || kv.Key == "msgState") Settings.Set(kv.Key, Convert.ToString(kv.Value));
                }
            }
            SendJson(s, new Dictionary<string, object> {
                { "keepRunning", Settings.Get("keepRunning") == "true" }, { "autoStart", Settings.Get("autoStart") == "true" },
                { "autoRestart", Jobs.AutoRestart }, { "dwLog", Jobs.DwLogPath ?? "" },
                { "runAtLogin", Startup.Enabled }, { "background", Program.Background }, { "units", Settings.Get("units") ?? "mi" },
                { "msgState", Settings.Get("msgState") ?? "" }
            });
        }

        // Address or place lookup through OpenStreetMap's Nominatim service (needs internet).
        void Geocode(Request r, Stream s)
        {
            string q = r.Q.ContainsKey("q") ? r.Q["q"] : "";
            if (q.Trim().Length < 3) throw new Exception("Type at least a few characters of the address or place.");
            if (Net.OfflineMode) throw new Exception("Looking up an address needs the internet, and you're working offline.");
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                using (var wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    wc.Headers[HttpRequestHeader.UserAgent] = Tiles.UserAgent;
                    string json = wc.DownloadString("https://nominatim.openstreetmap.org/search?format=json&limit=5&q=" + Uri.EscapeDataString(q));
                    Send(s, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
                }
            }
            catch (WebException ex) { throw new Exception("Address lookup needs an internet connection (" + ex.Message + ")."); }
        }

        void SetToolDir(Request r, Stream s)
        {
            var b = Body(r);
            string p = Str(b, "path");
            if (string.IsNullOrEmpty(p) || !Program.HasTool(p, "direwolf"))
                throw new Exception("direwolf" + (Program.IsWindows ? ".exe" : "") + " is not in that folder.");
            Program.ToolDir = p.TrimEnd('\\', '/');
            Settings.Set("toolDir", Program.ToolDir);
            SendJson(s, Info());
        }
    }
}
