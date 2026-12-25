// CommsUnit. Dire Wolf and KISS TNCs, digipeater and IGate.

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
        public static void OnRf(string text) { Run(text, Mode, (Station.Call() ?? "").ToUpperInvariant(), "", f => ObjectBeacons.SendFrame(f, "a digipeated packet")); }
        // conn: a second APRS radio, which repeats only what it heard itself, on its own frequency ("" is the main one)
        public static void Run(string text, string mode, string me, string conn, Func<byte[], bool> send)
        {
            if (string.IsNullOrEmpty(mode)) return;
            var p = RfPkt.Parse(text); if (p == null) return;
            if (me.Length == 0 || me == "N0CALL") return;
            if (p.Src == me) return;
            if (conn == "" && DireWolfDigiOn()) { Detail = "Dire Wolf's own digipeater is still on in direwolf.conf, so CommsUnit isn't repeating"; return; }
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
            string key = conn + "|" + p.Src + ">" + p.Dst + ":" + p.Info; long now = Jobs.Now();
            lock (seen)
            {
                long t; if (seen.TryGetValue(key, out t) && now - t < 30000) return;
                seen[key] = now; if (seen.Count > 500) foreach (var k in seen.Where(x => now - x.Value > 30000).Select(x => x.Key).ToList()) seen.Remove(k);
            }
            if (send(p.Frame())) { Count++; LastAt = now; Detail = ""; Log.Write("Digipeated " + p.Src + ">" + p.Dst + "," + p.PathText(true)); Events.Publish(new Dictionary<string, object> { { "type", "digi" }, { "src", p.Src }, { "path", p.PathText(true) } }); }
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
                try { File.Copy(path, path + ".before-3.11", true); } catch (Exception qx) { Noticed.Note(qx); }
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
            try { var d = Devices.Get(); foreach (var key in new[] { "inputs", "outputs" }) { object v; if (d.TryGetValue(key, out v)) foreach (var x in (System.Collections.IEnumerable)v) { var dd = x as Dictionary<string, object>; if (dd != null) foreach (var k in new[] { "name", "full" }) { object nm; if (dd.TryGetValue(k, out nm) && nm != null) names.Add(nm.ToString()); } } } } catch (Exception qx) { Noticed.Note(qx); }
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
        // 3.28: Winlink on the APRS radio: everything that transmits on its own (beacons, digipeating, igate to radio) off
        static readonly System.Text.RegularExpressions.Regex TxLine = new System.Text.RegularExpressions.Regex(@"^\s*(PBEACON|OBEACON|TBEACON|CBEACON|IBEACON|DIGIPEAT|CDIGIPEAT|IGTXVIA|IGTXLIMIT)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        public static bool HasOwnTx(string path)
        {
            try { var t = File.ReadAllText(path); var rt = Beacons.Runtime(t) ?? t; return rt.Replace("\r\n", "\n").Split('\n').Any(l => TxLine.IsMatch(l)); } catch { return true; }
        }
        public static string WithoutTx(string path)
        {
            var lines = File.ReadAllLines(path).Select(l => TxLine.IsMatch(l) ? "# (off during Winlink on the APRS radio) " + l : l);
            string outp = Path.Combine(Program.AppDataDir, "direwolf-quiet.conf");
            File.WriteAllLines(outp, new[] { "# Made by CommsUnit from " + path + " for a Winlink session on the APRS radio. Edit the original, not this copy." }.Concat(lines));
            return outp;
        }
        public static string WithoutIgate(string path)
        {
            var lines = File.ReadAllLines(path).Select(l => IgLine.IsMatch(l) ? "# (off while working offline) " + l : l);
            string outp = Path.Combine(Program.AppDataDir, "direwolf-offline.conf");
            File.WriteAllLines(outp, new[] { "# Made by CommsUnit from " + path + " while working offline. Edit the original, not this copy." }.Concat(lines));
            return outp;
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
                    if (!p.WaitForExit(4000)) { try { p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } }
                    string text = (outTask.Wait(1000) ? outTask.Result : "") + (errTask.Wait(500) ? errTask.Result : "");
                    var m = System.Text.RegularExpressions.Regex.Match(text, @"Dire Wolf (?:DEVELOPMENT )?version (\d+\.\d+(?:\.\d+)?[A-Za-z]?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    cached = m.Success ? m.Groups[1].Value : null; cachedFor = key;
                }
                return cached;
            }
            catch { return null; }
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
                try { sp.Open(); return sp; } catch (Exception ex) { err = ex.Message; try { sp.Dispose(); } catch (Exception qx) { Noticed.Note(qx); } }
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
                    if (sp != null) { try { sp.DiscardInBuffer(); sp.Write("\r"); } catch (Exception qx) { Noticed.Note(qx); } text = ReadText(sp, 1500); }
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
            finally { try { if (sp != null) sp.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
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
            finally { try { sp.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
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
                try { sp.Write(frame, 0, frame.Length); Thread.Sleep(300); } finally { try { sp.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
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
                        try { sp.Open(); openErr = null; break; } catch (Exception ex) { openErr = ex; try { sp.Dispose(); } catch (Exception qx) { Noticed.Note(qx); } }
                    }
                    if (openErr != null) { say("KISS TNC: couldn't open " + Com + ": " + openErr.Message.TrimEnd('.') + ". Check the COM port in Configuration > TNC, and that no other program has it open."); code = 1; return; }
                    say("CommsUnit KISS TNC on " + Com + " at " + Baud + " baud.");
                    AgwKiss.Start();   // 3.31: connected packet (Winlink, the terminal) over this TNC
                    if (TunePort.Length > 0)   // 3.33: the TH-D74/D75's other interface tunes it
                    {
                        var tc = new CatPtt { Protocol = "thd75", Port = TunePort, Baud = 9600 }; var te = tc.Open();
                        if (te == null) { tuneCat = tc; Jobs.AprsCat = tc; say("KISS TNC: tuning by CAT on " + TunePort + " (Kenwood TH-D74/D75)."); RadioShare.OnCatReady(); }
                        else say("KISS TNC: couldn't open the tuning port " + TunePort + ": " + te + ". Winlink can't borrow this radio until it opens.");
                    }
                    // Optional text commands first, for TNCs that need switching into KISS mode (one per line).
                    var init = Settings.Get("kissInit") ?? "";
                    foreach (var l in init.Replace("\r\n", "\n").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0))
                    { say("KISS TNC: sending \"" + l + "\""); WriteSerial(Encoding.ASCII.GetBytes(l + "\r")); Thread.Sleep(500); }
                    if (init.Trim().Length > 0) { Thread.Sleep(1000); try { if (sp != null && io == null) sp.DiscardInBuffer(); } catch (Exception qx) { Noticed.Note(qx); } }
                    // KISS timing: TX delay and slot time in 10 ms steps, persistence 0-255. TNCs that set these themselves ignore them.
                    if (Settings.Get("kissParams") != "false")
                    {
                        WriteSerial(new byte[] { 0xC0, 0x01, (byte)Math.Min(255, Num("kissTxDelay", 300) / 10), 0xC0 });
                        int tl; if (int.TryParse(Settings.Get("kissTxTail"), out tl) && tl >= 0) WriteSerial(new byte[] { 0xC0, 0x04, (byte)Math.Min(255, tl / 10), 0xC0 });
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
                    try { if (lst != null) lst.Stop(); } catch (Exception qx) { Noticed.Note(qx); }
                    lock (clients) { foreach (var c in clients) try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); } clients.Clear(); }
                    try { if (sp != null && sp.IsOpen) sp.Close(); } catch (Exception qx) { Noticed.Note(qx); } try { if (io != null) io.Close(); } catch (Exception qx) { Noticed.Note(qx); }
                    done.Set();
                    finish(stopping ? 0 : code);
                }
            }) { IsBackground = true, Name = "kiss-tnc" }.Start();
        }
        static CatPtt tuneCat;
        public static string TunePort { get { return (Settings.Get("kissCatPort") ?? "").Trim(); } }
        public void Stop() { AgwKiss.Stop(); if (tuneCat != null) { try { tuneCat.Close(); } catch (Exception qx) { Noticed.Note(qx); } if (Jobs.AprsCat == tuneCat) Jobs.AprsCat = null; tuneCat = null; } stopping = true; try { if (sp != null) sp.Close(); } catch (Exception qx) { Noticed.Note(qx); } try { if (io != null) io.Close(); } catch (Exception qx) { Noticed.Note(qx); } try { if (lst != null) lst.Stop(); } catch (Exception qx) { Noticed.Note(qx); } done.WaitOne(3000); }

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
            try { AgwKiss.Heard(data); } catch (Exception ex) { Log.Write("AX.25: " + ex.Message); }
            var wire = ObjectBeacons.Kiss(data);
            lock (clients)
                foreach (var c in clients.ToList())
                    try { c.GetStream().Write(wire, 0, wire.Length); } catch { clients.Remove(c); try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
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
            catch (Exception qx) { Noticed.Note(qx); }
            finally { lock (clients) clients.Remove(c); try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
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
            try { var u = Encoding.UTF8.GetString(f, p + 2, f.Length - p - 2).TrimEnd('\r'); if (!u.Contains('\uFFFD') && !u.Any(ch => ch < 0x20)) s = u; } catch (Exception qx) { Noticed.Note(qx); }
            return head + ":" + s;
        }

        // CommsUnit's own position beacon by radio, from the PBEACON line in Configuration (Dire Wolf isn't there to send it).
        static Timer beaconTimer; static DateTime nextBeacon = DateTime.MinValue;
        public static void InitBeacon() { Beacons.Init(); }   // 3.29: one beacon engine for the KISS TNC and Dire Wolf
        static void BeaconTick()
        {
            try
            {
                if (Current == null || Demo.Playing) { nextBeacon = DateTime.MinValue; return; }
                string conf = ""; try { var cp = Jobs.TncConfPath(); if (File.Exists(cp)) conf = File.ReadAllText(cp); } catch (Exception qx) { Noticed.Note(qx); }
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
}
