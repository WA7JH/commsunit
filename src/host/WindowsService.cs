// CommsUnit. Running as a Windows service, its tray icon, and the screen saver.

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

namespace CommsUnit
{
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
        protected override void OnStop() { Log.Write("Service stopping"); try { Jobs.KillAll(); } catch (Exception qx) { Noticed.Note(qx); } try { File.Delete(Path.Combine(Program.AppDataDir, "instance.txt")); } catch (Exception qx) { Noticed.Note(qx); } }
        protected override void OnShutdown() { OnStop(); }
    }

    // ---------------------------------------------------------------- Map screen saver (3.21): "CommsUnit Map.scr", a copy of
    // CommsUnit.exe that Windows runs as the screen saver. It shows the shared map full screen in a kiosk browser window and
    // ends at the first key, click or real mouse movement; with "On resume, display logon screen", Windows then asks for
    // the password. It reads from Share the map, so it's view-only.
    // 3.24: things the Windows service asks its tray icon to do on the signed-in person's desktop (open a folder or a
    // file). The tray icon collects them every few seconds.
    static class TrayJobs
    {
        static readonly List<Dictionary<string, object>> jobs = new List<Dictionary<string, object>>();
        static long lastPoll;
        public static bool TrayAlive { get { return Jobs.Now() - Interlocked.Read(ref lastPoll) < 20000; } }
        public static bool Add(string kind, string target)
        {
            if (!TrayAlive) return false;
            lock (jobs) { jobs.Add(new Dictionary<string, object> { { "kind", kind }, { "target", target }, { "ts", Jobs.Now() } }); if (jobs.Count > 20) jobs.RemoveAt(0); }
            return true;
        }
        public static List<object> Take()
        {
            Interlocked.Exchange(ref lastPoll, Jobs.Now());
            lock (jobs) { var l = jobs.Where(j => Jobs.Now() - Convert.ToInt64(j["ts"]) < 60000).Cast<object>().ToList(); jobs.Clear(); return l; }
        }
        // 3.59.1: Browse on a service. The service has no desktop, so the tray icon shows the window there and sends the answer back.
        class Ask { public readonly ManualResetEvent Done = new ManualResetEvent(false); public string Path, Error; }
        static readonly Dictionary<string, Ask> asks = new Dictionary<string, Ask>();
        public static string Pick(string kind, string filter, string initial, string title)
        {
            if (!TrayAlive) throw new Exception("CommsUnit runs as a Windows service, which can't open a Browse window by itself. Turn on its tray icon (Configuration > Station > Windows service), or paste the full path in the box.");
            string id = Guid.NewGuid().ToString("N"); var a = new Ask();
            lock (jobs)
            {
                asks[id] = a;
                jobs.Add(new Dictionary<string, object> { { "kind", "pick" }, { "target", "" }, { "ts", Jobs.Now() }, { "id", id }, { "pick", kind }, { "filter", filter }, { "initial", initial }, { "title", title } });
            }
            try
            {
                // closing the tray icon while the window is open ends the wait
                while (!a.Done.WaitOne(1000)) if (!TrayAlive) throw new Exception("The CommsUnit tray icon stopped answering. Paste the full path in the box instead.");
            }
            finally { lock (jobs) asks.Remove(id); }
            if (!string.IsNullOrEmpty(a.Error)) throw new Exception(a.Error);
            return a.Path;
        }
        public static void Answer(string id, string path, string error)
        {
            Ask a; lock (jobs) if (id == null || !asks.TryGetValue(id, out a)) return;
            a.Path = path; a.Error = error; a.Done.Set();
        }
        // in the tray icon's process
        static void ShowPick(Dictionary<string, object> j)
        {
            Func<string, string> g = k => j.ContainsKey(k) && j[k] != null ? Convert.ToString(j[k]) : null;
            string path = null, err = null;
            try { path = Ui.Pick(g("pick") ?? "open", g("filter"), g("initial"), g("title")); } catch (Exception ex) { err = ex.Message; }
            ServiceTray.Answer(Program.Json.Serialize(new Dictionary<string, object> { { "id", g("id") }, { "path", path }, { "error", err } }));
        }
        public static void Run(Dictionary<string, object> j)
        {
            string kind = Convert.ToString(j["kind"]), t = Convert.ToString(j["target"]);
            try
            {
                if (kind == "pick") ThreadPool.QueueUserWorkItem(_ => ShowPick(j));
                else if (kind == "reveal") Process.Start("explorer.exe", "/select,\"" + t + "\"");
                else if (kind == "open") Process.Start(new ProcessStartInfo(t) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Write("Tray icon: couldn't open " + t + ": " + ex.Message); }
        }
    }

    static class Saver
    {
        const string ScrName = "CommsUnit Map.scr";
        // Next to CommsUnit.exe when that folder can be written (3.24: else in CommsUnit's data folder, as for a service
        // installed in C:\CommsUnit, where the signed-in person can't write)
        static string ExeScr { get { return Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), ScrName); } }
        static string DataScr { get { return Path.Combine(Program.AppDataDir, ScrName); } }
        public static string ScrPath
        {
            get
            {
                if (File.Exists(ExeScr)) return ExeScr; if (File.Exists(DataScr)) return DataScr;
                try { string t = Path.Combine(Path.GetDirectoryName(ExeScr), ".cu-write-test"); File.WriteAllText(t, ""); File.Delete(t); return ExeScr; } catch { return DataScr; }
            }
        }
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
                try { var rq = (HttpWebRequest)WebRequest.Create(u + "items.json?pin=" + MapShare.Pin); rq.Timeout = 3000; rq.Proxy = null; using (var rs = (HttpWebResponse)rq.GetResponse()) if ((int)rs.StatusCode == 200) url = u + "?pin=" + MapShare.Pin + "&saver=1"; } catch (Exception qx) { Noticed.Note(qx); }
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
                    catch (Exception qx) { Noticed.Note(qx); }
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
            Action end = () => { timer.Stop(); foreach (var f in forms) try { f.Close(); } catch (Exception qx) { Noticed.Note(qx); } System.Windows.Forms.Application.ExitThread(); };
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
            try { foreach (var h in MinWin.Windows().Except(before)) PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); } catch (Exception qx) { Noticed.Note(qx); }   // WM_CLOSE
            try { if (browser != null && !browser.HasExited && !browser.WaitForExit(2000)) browser.Kill(); } catch (Exception qx) { Noticed.Note(qx); }
        }

        // ---- the setting (in the person's own Windows settings, so not from the service)
        static Microsoft.Win32.RegistryKey Key(bool write) { return Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Desk, write); }
        static string Short(string p) { var sb = new StringBuilder(520); return GetShortPathName(p, sb, 520) > 0 ? sb.ToString() : p; }
        static bool IsOurs(string v) { if (string.IsNullOrEmpty(v)) return false; try { return string.Equals(Path.GetFullPath(v), Path.GetFullPath(ScrPath), StringComparison.OrdinalIgnoreCase) || string.Equals(v, Short(ScrPath), StringComparison.OrdinalIgnoreCase) || Path.GetFileName(v).Equals(ScrName, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(v).ToUpperInvariant().StartsWith("COMMSU~"); } catch { return false; } }
        public static Dictionary<string, object> Status()
        {
            var d = new Dictionary<string, object> { { "windows", Program.IsWindows }, { "on", false }, { "minutes", 10 }, { "policy", false } };
            if (!Program.IsWindows) return d;
            if (Program.ServiceMode)
            {
                var w = Wanted(); d["on"] = w["on"]; d["minutes"] = w["minutes"]; d["viaTray"] = true; d["trayAlive"] = TrayJobs.TrayAlive;
                d["applied"] = Settings.Get("saverApplied") ?? ""; return d;
            }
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
            catch (Exception qx) { Noticed.Note(qx); }
            return d;
        }
        // What the service wants; the tray icon applies it in the signed-in person's own Windows settings.
        public static Dictionary<string, object> Wanted()
        {
            int m; if (!int.TryParse(Settings.Get("saverWantMin"), out m)) m = 10;
            return new Dictionary<string, object> { { "on", Settings.Get("saverWant") == "true" }, { "minutes", m }, { "set", Settings.Get("saverWant") != null } };
        }
        // In the tray icon's process: make the person's screen saver match what the service was asked for.
        public static void Apply(Dictionary<string, object> want)
        {
            if (want == null || !(want["set"] is bool) || !(bool)want["set"]) return;
            bool on = (bool)want["on"]; int min = Convert.ToInt32(want["minutes"]);
            try
            {
                var st = Status(); bool cur = (bool)st["on"]; int curMin = Convert.ToInt32(st["minutes"]);
                if (cur == on && (!on || curMin == min)) return;
                Set(on, min); Settings.Set("saverApplied", Jobs.Now() + " " + Environment.UserName);
            }
            catch (Exception ex) { Log.Write("Tray icon: couldn't set the screen saver: " + ex.Message); }
        }
        public static void Set(bool on, int minutes)
        {
            if (!Program.IsWindows) throw new Exception("The screen saver is for Windows.");
            minutes = Math.Max(1, Math.Min(120, minutes));
            if (Program.ServiceMode)
            {
                if (on && !MapShare.On) throw new Exception("Turn on Share the map first: the screen saver shows the shared map.");
                Settings.Set("saverWant", on ? "true" : "false"); Settings.Set("saverWantMin", minutes.ToString());
                Log.Write("Screen saver: " + (on ? "the map after " + minutes + " min" : "off") + ", set by the tray icon for the person signed in");
                return;
            }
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
                    Dictionary<string, object> prev = null; try { prev = Program.Json.DeserializeObject(Settings.Get("saverPrev") ?? "") as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); }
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
            menu.Items.Add("Show log file", null, (s, e) => { try { Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true }); } catch (Exception qx) { Noticed.Note(qx); } });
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
                    bool answers = false; try { answers = GetJson("/api/ping") != null; } catch (Exception qx) { Noticed.Note(qx); }
                    if (!answers && ++gone >= 1)
                    {
                        try { File.Delete(WinService.RemovedFlag); } catch (Exception qx) { Noticed.Note(qx); }
                        Log.Write("The service was removed; starting CommsUnit as a program");
                        try { File.Delete(Path.Combine(Program.AppDataDir, "instance.txt")); } catch (Exception qx) { Noticed.Note(qx); }
                        try { Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "") { UseShellExecute = true }); } catch (Exception ex) { Log.Write("Couldn't start CommsUnit: " + ex.Message); }
                        ctx.ExitThread(); return;
                    }
                }
                // 3.24: jobs from the service for this desktop (open a folder), and its screen saver setting
                try
                {
                    var tj = GetJson("/api/trayjobs");
                    if (tj != null)
                    {
                        foreach (var j in ((tj.ContainsKey("jobs") ? tj["jobs"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>()) TrayJobs.Run(j);
                        if (tj.ContainsKey("saver")) Saver.Apply(tj["saver"] as Dictionary<string, object>);
                    }
                }
                catch (Exception qx) { Noticed.Note(qx); }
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
                    if (av != null && told != av) { told = av; try { icon.ShowBalloonTip(8000, "CommsUnit " + av + " is available", "Right-click this icon, or open CommsUnit, to install it.", System.Windows.Forms.ToolTipIcon.Info); } catch (Exception qx) { Noticed.Note(qx); } }
                }
                catch (Exception qx) { Noticed.Note(qx); }
            };
            timer.Tick += (s, e) => refresh();
            timer.Start(); refresh();
            // jobs alone, more often, so a Browse window opens within about a second (3.59.1)
            int polling = 0;
            var quick = new System.Threading.Timer(_ =>
            {
                if (Interlocked.Exchange(ref polling, 1) == 1) return;
                try { var tj = GetJson("/api/trayjobs"); if (tj != null) foreach (var j in ((tj.ContainsKey("jobs") ? tj["jobs"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>()) TrayJobs.Run(j); }
                catch (Exception qx) { Noticed.Note(qx); }
                finally { Interlocked.Exchange(ref polling, 0); }
            }, null, 1000, 1000);
            Log.Write("Tray icon for the service is showing"); ThreadPool.QueueUserWorkItem(_ => { try { Saver.Refresh(); } catch (Exception qx) { Noticed.Note(qx); } });
            System.Windows.Forms.Application.Run(ctx);
            quick.Dispose(); timer.Stop(); icon.Visible = false; icon.Dispose(); mx.ReleaseMutex();
            if (relaunch) { Log.Write("Tray icon: the service was updated; starting the icon again from the new version"); try { Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--tray") { UseShellExecute = true }); } catch (Exception qx) { Noticed.Note(qx); } }
        }
        static string Url() { try { var u = File.ReadAllText(Path.Combine(Program.AppDataDir, "instance.txt")).Trim(); return u.Length > 0 ? u : null; } catch { return null; } }
        static Dictionary<string, object> GetJson(string path)
        {
            var u = Url(); if (u == null) return null; var uri = new Uri(u);
            using (var wc = new WebClient()) { return Program.Json.DeserializeObject(wc.DownloadString("http://127.0.0.1:" + uri.Port + path + uri.Query)) as Dictionary<string, object>; }
        }
        public static void Answer(string body)
        {
            try { var u = Url(); if (u == null) return; var uri = new Uri(u); using (var wc = new WebClient { Encoding = Encoding.UTF8 }) { wc.Headers["Content-Type"] = "application/json"; wc.UploadString("http://127.0.0.1:" + uri.Port + "/api/trayjobs" + uri.Query, body); } }
            catch (Exception ex) { Log.Write("Tray icon: couldn't answer the service: " + ex.Message); }
        }
        static void Post(string path, string body)
        {
            try { var u = Url(); if (u == null) return; var uri = new Uri(u); using (var wc = new WebClient()) { wc.Headers["Content-Type"] = "application/json"; wc.UploadString("http://127.0.0.1:" + uri.Port + path + uri.Query, body); } }
            catch (Exception ex) { System.Windows.Forms.MessageBox.Show("The service didn't answer: " + ex.Message, "CommsUnit"); }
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
            catch (Exception qx) { Noticed.Note(qx); }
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
                            try { TaskbarId.TagLink(link); } catch (Exception qx) { Noticed.Note(qx); }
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
                    catch (Exception qx) { Noticed.Note(qx); }
                }
            }
            Settings.Set("linksFixedFor", ver);
            if (seen > 0 && newVersion) Log.Write("Shortcuts: checked " + seen + " shortcut(s) to CommsUnit after the update" + (fixedN > 0 ? ", fixed " + fixedN : ""));
        }
        // .lnk files in a folder and the folders under it (skipping any Windows won't let us read)
        static List<string> LinksIn(string folder, int depth, List<string> found)
        {
            if (depth > 6 || found.Count > 3000) return found;
            try { found.AddRange(Directory.GetFiles(folder, "*.lnk")); } catch (Exception qx) { Noticed.Note(qx); }
            try { foreach (var d in Directory.GetDirectories(folder)) LinksIn(d, depth + 1, found); } catch (Exception qx) { Noticed.Note(qx); }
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
            return new Dictionary<string, object> { { "installed", state != "none" }, { "state", state }, { "thisIsService", Program.ServiceMode }, { "unattended", Program.Unattended }, { "signin", SignInOn }, { "tray", TrayOn }, { "windows", Program.IsWindows }, { "audio", AudioProblem }, { "dataDir", Program.AppDataDir } };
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
            finally { try { File.Delete(cmd); } catch (Exception qx) { Noticed.Note(qx); } }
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
            try { if (Startup.Enabled) { Startup.Enabled = false; Log.Write("Service: turned off the old \"start at sign-in\"; the service starts CommsUnit now"); } } catch (Exception qx) { Noticed.Note(qx); }
        }
        public static void Uninstall()
        {
            Elevated(new[] { "sc.exe stop " + Name, "ping -n 4 127.0.0.1 >nul", "sc.exe delete " + Name }, "stopped and removed");
            try { SetTray(false); SetSignIn(false); } catch (Exception qx) { Noticed.Note(qx); }
        }
        // The service removing itself (Stop running as a service, from a window connected to it). It answers the window
        // first; the tray icon then starts CommsUnit again as an ordinary program, as the signed-in person.
        public static string RemovedFlag { get { return Path.Combine(Program.AppDataDir, "service-removed.flag"); } }
        public static void RemoveSelf()
        {
            Log.Write("Service: removing itself, as asked from the window");
            try { File.WriteAllText(RemovedFlag, Jobs.Now().ToString()); } catch (Exception qx) { Noticed.Note(qx); }
            try { File.WriteAllText(Updater.RestartFile, Program.Json.Serialize(new Dictionary<string, object> { { "port", Program.Port }, { "token", Program.Token }, { "ts", Jobs.Now() + 30000 } })); } catch (Exception qx) { Noticed.Note(qx); }
            try { SetSignIn(false); } catch (Exception qx) { Noticed.Note(qx); }
            Events.Publish(new Dictionary<string, object> { { "type", "serviceRemoving" }, { "ts", Jobs.Now() } });
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(2000);
                try { Jobs.KillAll(); } catch (Exception qx) { Noticed.Note(qx); }
                try
                {
                    // delete first (Windows removes it once it stops), then stop: stopping ends this process
                    string cmd = Path.Combine(Path.GetTempPath(), "commsunit-remove.cmd");
                    File.WriteAllText(cmd, "@echo off\r\nsc.exe delete " + Name + "\r\nsc.exe stop " + Name + "\r\n");
                    Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = true });
                    Log.Write("Service: removed; stopping now");
                }
                catch (Exception ex) { Log.Write("Service: couldn't remove itself: " + ex.Message); try { File.Delete(RemovedFlag); } catch (Exception qx) { Noticed.Note(qx); } Events.Publish(new Dictionary<string, object> { { "type", "serviceRemoving" }, { "error", ex.Message } }); }
            });
        }
        // A copy started by hand hands the station over to the service: it stops the TNC and links, then opens a
        // window onto the service once it's up, and exits.
        public static void HandOver()
        {
            Log.Write("Handing the station over to the Windows service");
            try { Jobs.KillAll(); } catch (Exception qx) { Noticed.Note(qx); }
            Links.Suspend();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string inst = Path.Combine(Program.AppDataDir, "instance.txt"), mine = Program.MyUrl;
                for (int i = 0; i < 120; i++)
                {
                    Thread.Sleep(1000);
                    string now = ""; try { now = File.ReadAllText(inst).Trim(); } catch (Exception qx) { Noticed.Note(qx); }
                    if (now.Length > 0 && now != mine && Program.SelfTestPublic(now))
                    {
                        // Open windows move over to the service by themselves; open one only if none was open.
                        bool windows = Program.WindowsOpen;
                        Events.Publish(new Dictionary<string, object> { { "type", "moved" }, { "url", now }, { "ts", Jobs.Now() } });
                        Thread.Sleep(2500);
                        if (!Program.ServiceMode && Program.IsWindows)
                        {
                            // this copy's tray icon goes; the service's tray icon takes its place
                            try { Tray.Hide(); } catch (Exception qx) { Noticed.Note(qx); }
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
}
