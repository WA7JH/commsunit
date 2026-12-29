using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace CommsUnit
{
    // 3.75.0: an ARDOP modem for one data connection, run the way VARA is: opened for a session, closed after, with CommsUnit
    // keying and tuning the radio. Commands go over one TCP port and data over the next (ARDOP TNC Interface Specification).
    // Two programs work: ARDOP_Win, which comes with Winlink Express (ARDOP Burst in the ones from December 2026 on), and ardopcf.
    class ArdopLink : VaraLink
    {
        public string Own = "", AdevIn = "", AdevOut = "", Bw = "", Version = ""; public int Drive = 100; public bool Burst;
        public override string Label { get { return "ARDOP"; } }
        readonly object ag = new object(); string want, got; long keyedAt; readonly List<byte> pend = new List<byte>();
        // Sends a command and waits for its answer. Only while Pat isn't connected.
        string Ask(string c, int ms)
        {
            lock (ag) { want = c.Split(' ')[0]; got = null; }
            Send(c); long until = Mono.Ms + ms;
            lock (ag) { while (got == null && Mono.Ms < until && !stop) Monitor.Wait(ag, 100); want = null; return got ?? ""; }
        }
        static bool Answers(int port) { try { using (var c = new TcpClient()) { c.Connect("127.0.0.1", port); return true; } } catch { return false; } }
        protected override void Run()
        {
            int my = gen; Func<bool> off = () => stop || gen != my;
            try
            {
                if (!Devices.Fake || File.Exists(Exe))
                {
                    try { if (proc == null || proc.HasExited) Exe = ArdopCopy.Make(ConnId, Own, Port, Call, AdevIn, AdevOut, Drive) ?? ""; } catch (Exception ex) { Log.Write("ARDOP for " + Name + ": couldn't refresh its copy: " + ex.Message); }   // Winlink Express may have updated it
                    if (Exe.Length == 0 || !File.Exists(Exe)) { Set("error", "there's no ARDOP modem on this computer. Press Change on this connection to get one"); return; }
                    bool cf = ArdopCopy.IsCf(Exe);
                    bool running = !cf && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)).Any(p => { try { return string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase); } catch { return false; } });
                    if (!running)
                    {
                        Set("starting", "Starting ARDOP"); var dir = Path.GetDirectoryName(Exe);
                        proc = cf ? Process.Start(new ProcessStartInfo(Exe, "-m " + Port + " \"" + ArdopCopy.Short(AdevIn) + "\" \"" + ArdopCopy.Short(string.IsNullOrEmpty(AdevOut) ? AdevIn : AdevOut) + "\"") { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true })
                            : Process.Start(new ProcessStartInfo(Exe, "TCPIP " + Port + " 127.0.0.1") { WorkingDirectory = dir, WindowStyle = ProcessWindowStyle.Minimized, UseShellExecute = true });
                    }
                }
                for (int i = 0; i < 40 && !off(); i++) { try { var c = new TcpClient(); c.Connect("127.0.0.1", Port); c.NoDelay = true; cmd = c; break; } catch { Thread.Sleep(500); } }
                if (off()) return;
                if (cmd == null) { Set("error", "ARDOP didn't answer on port " + Port + ". " + (proc != null && Gone(proc) ? "It closed as soon as it started." : "Check that nothing else uses that port.")); return; }
                for (int i = 0; i < 10 && data == null; i++) { try { var c = new TcpClient(); c.Connect("127.0.0.1", Port + 1); c.NoDelay = true; data = c; } catch { Thread.Sleep(300); } }
                if (data == null) { Set("error", "ARDOP didn't answer on its data port, " + (Port + 1)); return; }
                pend.Clear(); new Thread(ReadData) { IsBackground = true, Name = "ardop-data" }.Start();
                var reader = new Thread(() => ReadLines(off)) { IsBackground = true, Name = "ardop-cmd" }; reader.Start();
                var no = Setup(off);
                if (off()) return;
                if (no != null) { Set("error", no); return; }
                Set("ready", "Ready" + (Burst ? ", with ARDOP Burst" : ""));
                reader.Join();
                if (!off()) Lost("ARDOP closed its command port");
            }
            catch (Exception ex) { if (!off()) Lost(ex.Message); }
            finally { if (gen == my) { if (Keyed && Ptt != null) Ptt.Key(this, false); Keyed = false; } }
        }
        static bool Gone(Process p) { try { return p.HasExited; } catch { return true; } }
        void ReadLines(Func<bool> off)
        {
            try
            {
                var st = cmd.GetStream(); var buf = new byte[2048]; var sb = new StringBuilder(); int n;
                while (!off() && (n = st.Read(buf, 0, buf.Length)) > 0)
                    for (int i = 0; i < n; i++) { char ch = (char)buf[i]; if (ch == '\r' || ch == '\n') { if (sb.Length > 0) { var ln = sb.ToString().Trim(); sb.Length = 0; OnLine(ln); if (ForPat(ln)) ToProxy(ln); } } else sb.Append(ch); }
            }
            catch (Exception qx) { if (!off()) Noticed.Note(qx); }
        }
        // Reports Pat doesn't know would only fill its log
        static bool ForPat(string l) { var w = l.Split(' ')[0].ToUpperInvariant(); return w != "SPEED" && w != "SN" && w != "BW" && w != "INPUTPEAKS" && w != "RDY"; }
        // Null when the modem is set and has the sound card; otherwise what's wrong.
        string Setup(Func<bool> off)
        {
            if (Ask("INITIALIZE", 8000).Length == 0) return proc != null && Gone(proc) ? "ARDOP closed as soon as it started. Check that the sound card " + AdevIn + " is plugged in and nothing else has it" : "ARDOP opened its port but doesn't answer";
            Version = Ask("VERSION", 4000); Version = Version.StartsWith("VERSION ", StringComparison.OrdinalIgnoreCase) ? Version.Substring(8).Trim() : ""; Burst = (" " + Version + " ").IndexOf(" BURSTCALL=1 ", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!ArdopCopy.IsCf(Exe)) Ask("RADIOCTRL FALSE", 2000);   // CommsUnit keys the radio
            string sc = ArdopCopy.IsCf(Exe) ? "CODEC TRUE" : Ask("CODEC", 3000);   // ardopcf opens it as it starts, and has no such command
            if (ArdopCopy.IsCf(Exe)) { Thread.Sleep(300); if (proc != null && Gone(proc)) sc = ""; }
            for (int i = 0; i < 6 && !Yes(sc) && !off() && !ArdopCopy.IsCf(Exe); i++) { Thread.Sleep(500); sc = Ask("CODEC", 3000); }   // it opens the sound card a moment after it starts
            if (!Yes(sc) && !ArdopCopy.IsCf(Exe)) sc = Ask("CODEC TRUE", 8000);
            if (!Yes(sc)) return "ARDOP couldn't open the sound card " + (AdevIn.Length > 0 ? AdevIn : "(none chosen)") + ". Check that it's plugged in and nothing else has it" + (sc.StartsWith("FAULT") ? " (" + sc.Substring(5).Trim() + ")" : "");
            foreach (var c in Mine()) { if (off()) return null; var a = Ask(c, 3000); if (a.StartsWith("FAULT", StringComparison.OrdinalIgnoreCase)) Log.Write("ARDOP " + Key + ": " + c.Split(' ')[0] + ": " + a); }
            Log.Write("ARDOP " + Key + ": " + (Version.Length > 0 ? Version.Split(' ')[0] : "ready") + (Burst ? ", with Burst" : ", classic"));
            return null;
        }
        static bool Yes(string a) { return a.StartsWith("CODEC", StringComparison.OrdinalIgnoreCase) && a.EndsWith("TRUE", StringComparison.OrdinalIgnoreCase); }
        public string Width { get { return Bw == "200" || Bw == "500" || Bw == "1000" || Bw == "2000" ? Bw + "MAX" : Burst ? "2400MAX" : "2000MAX"; } }
        IEnumerable<string> Mine()
        {
            var grid = WlMail.Grid(); yield return "PROTOCOLMODE ARQ"; yield return "MYCALL " + Call; if (grid.Length >= 4) yield return "GRIDSQUARE " + grid;
            yield return "ARQBW " + Width; yield return "DRIVELEVEL " + Math.Max(0, Math.Min(100, Drive)); yield return "LISTEN " + (ListenWanted ? "TRUE" : "FALSE"); if (Burst) yield return "SPEEDREPORT TRUE";
        }
        // Pat has gone: back to CommsUnit's own settings
        protected override void Restore() { Send("MYCALL " + Call); Send("ARQBW " + Width); Listening = ListenWanted; Send("LISTEN " + (ListenWanted ? "TRUE" : "FALSE")); Changed(); }

        protected override void OnLine(string l)
        {
            if (l.Length == 0) return; var w = l.Split(' '); string k = w[0].ToUpperInvariant(), rest = l.Length > w[0].Length ? l.Substring(w[0].Length + 1).Trim() : "";
            lock (ag) if (want != null && got == null && (k == want || k == "FAULT")) { got = l; Monitor.PulseAll(ag); }
            bool yes = rest.Equals("TRUE", StringComparison.OrdinalIgnoreCase);
            switch (k)
            {
                case "PTT":
                    if (yes) keyedAt = Mono.Ms;
                    Keyed = yes && (Ptt == null || Ptt.Key(this, true)); if (!yes && Ptt != null) Ptt.Key(this, false);
                    if (proxying) try { WlSession.VaraPtt(yes, !yes || Keyed); } catch (Exception qx) { Noticed.Note(qx); }
                    break;
                case "CONNECTED":
                    Connected = true; LastUse = Mono.Ms; Peer = w.Length > 1 ? w[1] : ""; Since = Jobs.Now(); BytesIn = BytesOut = 0; Bitrate = w.Length > 2 ? w[2] + " Hz wide" : "";
                    DataLinks.SessionStarted(this); Set("session", "In an ARDOP session with " + Peer); if (proxying && Bitrate.Length > 0) WlSession.VaraRate(Bitrate); break;
                case "DISCONNECTED": Ended(); break;
                case "NEWSTATE": if (rest.Equals("DISC", StringComparison.OrdinalIgnoreCase)) { if (Connected) Ended(); else if (State == "calling") Set("ready", "No answer from " + Peer); } break;   // a link that only times out says no more than this
                case "BUSY": Busy = yes; Changed(); break;
                case "BUFFER": long bl; if (long.TryParse(rest, out bl)) { BufferLeft = bl; Changed(); if (proxying) WlSession.VaraBuffer(bl); } break;
                case "SN": double sn; if (w.Length > 1 && double.TryParse(w[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sn)) { Snr = sn; Changed(); if (proxying) WlSession.VaraSn(sn); } break;
                case "SPEED": if (rest.Length > 0) { Bitrate = rest; Changed(); if (proxying) WlSession.VaraRate(rest); } break;
                case "STATUS":
                    if (!proxying) break;
                    if (rest.IndexOf("BURST-STREAM CONNECTED", StringComparison.OrdinalIgnoreCase) >= 0) WlSession.Add("me", "Both ends have ARDOP Burst, so the session uses it.");
                    else WlSession.Add("vr", "ARDOP: " + rest);
                    break;
                case "FAULT": LastError = rest; break;
            }
        }
        void Ended() { Connected = false; LastUse = Mono.Ms; DataLinks.SessionEnded(this); Set("ready", "Ready"); Peer = ""; }
        // Data comes as a two-byte length, a three-letter kind (ARQ for a session's own data), then the data.
        protected override void GotData(byte[] buf, int n)
        {
            for (int i = 0; i < n; i++) pend.Add(buf[i]);
            while (pend.Count >= 2)
            {
                int len = pend[0] << 8 | pend[1]; if (pend.Count < len + 2) return;
                var f = pend.GetRange(2, len).ToArray(); pend.RemoveRange(0, len + 2);
                if (len > 3 && Encoding.ASCII.GetString(f, 0, 3) == "ARQ" && Connected) Text(Encoding.UTF8.GetString(f, 3, len - 3));
            }
        }
        public override string SendData(string text)
        {
            if (!Connected) return "not connected";
            try { var b = Encoding.UTF8.GetBytes(text); if (b.Length == 0) return null; if (b.Length > 60000) return "too long"; var f = new byte[b.Length + 2]; f[0] = (byte)(b.Length >> 8); f[1] = (byte)b.Length; Buffer.BlockCopy(b, 0, f, 2, b.Length); data.GetStream().Write(f, 0, f.Length); BytesOut += b.Length; return null; }
            catch (Exception ex) { return ex.Message; }
        }
        public override void Listen(bool on) { if (!Ready) return; Listening = on; Send("LISTEN " + (on ? "TRUE" : "FALSE")); Changed(); }
        public override void Connect(string to) { if (string.IsNullOrEmpty(to)) return; Peer = to.Trim().ToUpperInvariant(); Send("ARQCALL " + Peer + " 10"); Set("calling", "Calling " + Peer); }
        // It may still have its callsign to send after a session: let it finish, then close it.
        protected override void Bye(bool wait) { if (wait) for (int i = 0; i < 60 && Keyed; i++) Thread.Sleep(250); Send("CLOSE"); Thread.Sleep(wait ? 500 : 100); }
        public override void Stop() { base.Stop(); var p = proc; proc = null; try { if (p != null && ArdopCopy.IsCf(Exe) && !p.WaitForExit(700)) p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } }
        // A transmission can run half a minute with Burst. Three minutes is a modem that has hung.
        public void Watch()
        {
            if (!Keyed || Mono.Ms - keyedAt < 180000) return;
            Log.Write("ARDOP " + Key + ": still transmitting after 3 minutes. Stopped."); Send("ABORT"); if (Ptt != null) Ptt.Key(this, false); Keyed = false; if (proxying) WlSession.Add("err", "ARDOP was still transmitting after 3 minutes, so CommsUnit stopped it.");
        }
    }

    // Finding ARDOP, and a copy of ARDOP_Win for each connection, so Winlink Express's own is never touched.
    static class ArdopCopy
    {
        public static bool IsCf(string exe) { return Path.GetFileName(exe ?? "").IndexOf("ardopcf", StringComparison.OrdinalIgnoreCase) >= 0; }
        public static string CfPath { get { return Path.Combine(Program.AppDataDir, "winlink", "ardopcf", Program.IsWindows ? "ardopcf.exe" : "ardopcf"); } }
        public static string Dir(string connId) { return Path.Combine(Program.AppDataDir, "ardop", connId); }
        // Windows' older sound names stop at 31 characters, and that's what ardopcf goes by
        public static string Short(string n) { n = (n ?? "").Replace("\"", ""); return Program.IsWindows && n.Length > 31 ? n.Substring(0, 31) : n; }
        public static string Express()
        {
            var l = new List<string>(); try { var x = WlForms.ExpressDir(); if (!string.IsNullOrEmpty(x)) l.Add(x); } catch (Exception qx) { Noticed.Note(qx); }
            if (Program.IsWindows)
            {
                try { foreach (var d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady)) l.Add(Path.Combine(d.RootDirectory.FullName, "RMS Express")); } catch (Exception qx) { Noticed.Note(qx); }
                foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }) if (!string.IsNullOrEmpty(pf)) l.Add(Path.Combine(pf, "RMS Express"));
            }
            foreach (var d in l) { try { var f = Path.Combine(d, "ARDOP_Win.exe"); if (File.Exists(f)) return f; } catch (Exception qx) { Noticed.Note(qx); } }
            return null;
        }
        public static string Find() { return Express() ?? (File.Exists(CfPath) ? CfPath : null); }
        public static string Make(string connId, string own, int port, string call, string adevIn, string adevOut, int drive)
        {
            var src = !string.IsNullOrEmpty(own) ? own : Find(); if (string.IsNullOrEmpty(src) || !File.Exists(src)) return null;
            if (IsCf(src)) return src;
            string from = Path.GetDirectoryName(src), to = Dir(connId), exe = Path.Combine(to, Path.GetFileName(src));
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return src;
            if (!File.Exists(exe) || File.GetLastWriteTimeUtc(src) != File.GetLastWriteTimeUtc(exe) || new FileInfo(src).Length != new FileInfo(exe).Length)
            {
                Directory.CreateDirectory(to);
                foreach (var f in Directory.GetFiles(from)) { var n = Path.GetFileName(f); if (n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || (n.StartsWith("ARDOP", StringComparison.OrdinalIgnoreCase) && (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".config", StringComparison.OrdinalIgnoreCase)))) File.Copy(f, Path.Combine(to, n), true); }
                File.Copy(src, exe, true); File.SetLastWriteTimeUtc(exe, File.GetLastWriteTimeUtc(src)); Log.Write("ARDOP for connection " + connId + ": copied from " + from);
            }
            Ini(Path.Combine(to, "ARDOP_Win TNC.ini"), port, call, Full("inputs", adevIn), Full("outputs", string.IsNullOrEmpty(adevOut) ? adevIn : adevOut), drive);
            return exe;
        }
        // ARDOP_Win compares the whole name, as Windows gives it now, letter case included
        static string Full(string key, string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            try { foreach (var o in ((System.Collections.IEnumerable)Devices.Get()[key]).OfType<Dictionary<string, object>>()) { string n = Connections.S(o, "name"), f = Connections.S(o, "full"); if (f.Length > 0 && (string.Equals(n, name, StringComparison.OrdinalIgnoreCase) || string.Equals(f, name, StringComparison.OrdinalIgnoreCase))) return f; } } catch (Exception qx) { Noticed.Note(qx); }
            return name;
        }
        public static void Ini(string path, int port, string call, string cin, string cout, int drive)
        {
            var L = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>(); const string s = "ARDOP_Win TNC";
            Action<string, string> set = (k, v) => VaraCopy.Set(L, s, k, v);
            set("TCPIP Port", port.ToString()); set("TCPIP Address", "127.0.0.1"); set("HostTCPIP", "True"); set("Callsign", call ?? ""); set("StartMinimized", "True"); set("DebugLog", "False"); set("Protoco Mode", "ARQ");   // spelled as ARDOP_Win spells it
            if (cin.Length > 0) set("CaptureDevice", cin); if (cout.Length > 0) set("PlaybackDevice", cout); set("DriveLevel", drive.ToString());
            VaraCopy.Set(L, "Radio", "Enable Radio Control", "False");
            File.WriteAllLines(path, L);
        }
        static int getting;
        // ardopcf, from its own GitHub page: for a computer without Winlink Express
        public static void GetCf()
        {
            if (!Program.IsWindows) throw new Exception("CommsUnit downloads ardopcf on Windows. Elsewhere, type the path to your own.");
            if (Interlocked.CompareExchange(ref getting, 1, 0) != 0) throw new Exception("ardopcf is already downloading.");
            try
            {
                var rq = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/pflarue/ardop/releases/latest"); rq.UserAgent = "CommsUnit"; rq.Accept = "application/vnd.github+json"; rq.Timeout = 20000; string json;
                using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream())) json = sr.ReadToEnd();
                var rel = Program.Json.DeserializeObject(json) as Dictionary<string, object>; if (rel == null) throw new Exception("GitHub didn't describe ardopcf's release.");
                object ao; var assets = ((rel.TryGetValue("assets", out ao) ? ao as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>().Where(x => { var n = Connections.S(x, "name").ToLowerInvariant(); return n.Contains("windows") && n.EndsWith(".exe"); }).ToList();
                var pick = assets.FirstOrDefault(x => Connections.S(x, "name").Contains(Environment.Is64BitOperatingSystem ? "64.exe" : "32.exe")) ?? assets.FirstOrDefault(); if (pick == null) throw new Exception("ardopcf's newest release has no Windows download.");
                Directory.CreateDirectory(Path.GetDirectoryName(CfPath)); string tmp = CfPath + ".part"; long size; long.TryParse(Connections.S(pick, "size"), out size);
                var dq = (HttpWebRequest)WebRequest.Create(Connections.S(pick, "browser_download_url")); dq.UserAgent = "CommsUnit"; dq.Timeout = 60000; dq.ReadWriteTimeout = 120000;
                using (var rs = dq.GetResponse()) using (var fs = File.Create(tmp)) rs.GetResponseStream().CopyTo(fs);
                if (size > 0 && new FileInfo(tmp).Length != size) { File.Delete(tmp); throw new Exception("The download of ardopcf was cut short. Try again."); }
                if (File.Exists(CfPath)) File.Delete(CfPath); File.Move(tmp, CfPath); Log.Write("ARDOP: downloaded ardopcf " + Connections.S(rel, "tag_name"));
            }
            finally { getting = 0; }
            DataLinks.Reload();
        }
    }
}
