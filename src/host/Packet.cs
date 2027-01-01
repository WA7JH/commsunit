// CommsUnit. Packet and VARA connections, and sharing the APRS radio.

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
                  if (arr != null) foreach (var x in arr) { var d = x as Dictionary<string, object>; if (d != null) o.Add(d); }
                  // 3.30: connections saved before names were required get one, never the same as another
                  var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { (Settings.Get("aprsConnName") ?? "APRS radio").Trim() };
                  foreach (var d in o) { string n = Convert.ToString(d.ContainsKey("name") ? d["name"] : "").Trim(), b0 = n.Length > 0 ? n : "Data radio", nm = b0; for (int i = 2; !used.Add(nm); i++) nm = b0 + " " + i; d["name"] = nm; Shape(d); }
                  return o; }
            catch { return new List<Dictionary<string, object>>(); }
        }
        // 3.32: a connection = a radio + an interface + its functions. Older data connections only listed modes
        // (packet, varafm, varahf); their functions come from those, keeping everything they did before.
        public static readonly string[] Functions = { "aprs", "winlink", "packet" };   // 3.66.0: APRS here is a radio besides the main APRS one
        static List<string> Strs(object v)
        {
            var l = new List<string>(); if (v == null) return l;
            if (v is string) { if (((string)v).Length > 0) l.Add((string)v); return l; }
            var e = v as System.Collections.IEnumerable; if (e != null) foreach (var x in e) if (x != null) l.Add(Convert.ToString(x));
            return l;
        }
        // VARA and ARDOP: a modem of its own, for Winlink
        public static bool IsModem(string m) { return m != null && (m.StartsWith("vara") || m == "ardop"); }
        public static void Shape(Dictionary<string, object> d)
        {
            var modes = Strs(d.ContainsKey("modes") ? d["modes"] : null);
            if (!d.ContainsKey("functions") || Strs(d["functions"]).Count == 0)
            {
                var f = new List<string>();
                if (modes.Any(IsModem) || modes.Contains("packet")) f.Add("winlink");
                if (modes.Contains("packet")) f.Add("packet");
                d["functions"] = f.ToArray();
                if (f.Count > 1) d["kept"] = true;   // did both before 3.32 on one frequency: kept, and the card says so
            }
            if (!d.ContainsKey("wlModes")) d["wlModes"] = HasFn(d, "winlink") ? modes.ToArray() : new string[0];
            if (!d.ContainsKey("iface") || S(d, "iface").Length == 0) d["iface"] = "sound";
            d["tunable"] = S(d, "ptt") == "cat";
        }
        public static bool WlHas(Dictionary<string, object> c, string mode) { return c != null && (c.ContainsKey("wlModes") ? Strs(c["wlModes"]) : Strs(c.ContainsKey("modes") ? c["modes"] : null)).Contains(mode); }
        public static bool HasFn(Dictionary<string, object> c, string fn) { return c != null && Strs(c.ContainsKey("functions") ? c["functions"] : null).Contains(fn); }
        public static double HomeMhz(string id)
        {
            var c = List().FirstOrDefault(x => S(x, "id") == id); double v;
            return c != null && double.TryParse(S(c, "homeFreq"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v > 1 && v < 3000 ? v : 0;
        }
        public static string Notice { get { return Settings.Get("connNotice") ?? ""; } }
        // Once, on the first start of 3.32: functions written into the saved list (the old list is kept as connectionsV1),
        // and the 3.31 "Winlink packet too, you tune the radio by hand" option on a KISS TNC retired.
        public static void Migrate()
        {
            if (Settings.Get("connModel") == "2") return;
            var raw = Settings.Get("connections");
            if (!string.IsNullOrEmpty(raw) && string.IsNullOrEmpty(Settings.Get("connectionsV1"))) Settings.Set("connectionsV1", raw);
            var l = List(); if (l.Count > 0) Settings.Set("connections", Program.Json.Serialize(l));
            if (KissTnc.Enabled && KissTnc.TunePort.Length == 0 && Settings.Get("wlAprsShare") == "1")
            {
                Settings.Set("wlAprsShare", null);
                Settings.Set("connNotice", "Winlink by hand-tuning on " + AprsName + " was turned off: CommsUnit now shares a radio only when it can tune it. " + AprsName + " carries APRS. For Winlink, add a connection for a radio CommsUnit can tune, or one that only does Winlink.");
                Log.Write("Connections: turned off Winlink by hand-tuning on the KISS TNC (3.32 shares only radios CommsUnit can tune)");
            }
            Settings.Set("connModel", "2");
            Log.Write("Connections: moved to the 3.32 layout (" + l.Count + " data connection" + (l.Count == 1 ? "" : "s") + ")");
        }
        // One device, one connection: a sound card or COM port belongs to one connection.
        static string Dev(string v) { return (v ?? "").Trim().ToLowerInvariant(); }
        public static string AprsDevice()
        {
            try
            {
                if (KissTnc.Enabled) return null;
                var cp = Jobs.TncConfPath(); if (cp == null || !File.Exists(cp)) return null;
                foreach (var l in File.ReadAllLines(cp))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(l, @"^\s*ADEVICE0?\s+(""[^""]*""|\S+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (m.Success) return m.Groups[1].Value.Trim('"');
                }
            } catch (Exception qx) { Noticed.Note(qx); }
            return null;
        }
        // The APRS radio's sound cards by their full Windows names (direwolf.conf may hold only a part of one). Empty when
        // they can't be told apart or aren't plugged in: then VARA keeps the ones chosen in it.
        public static void AprsCards(out string ain, out string aout)
        {
            ain = aout = "";
            try
            {
                if (KissTnc.Enabled) return; var cp = Jobs.TncConfPath(); if (cp == null || !File.Exists(cp)) return; string a = null, b = null;
                foreach (var l in File.ReadAllLines(cp))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(l, @"^\s*ADEVICE0?\s+(""[^""]*""|\S+)(?:\s+(""[^""]*""|\S+))?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (m.Success) { a = m.Groups[1].Value.Trim('"'); b = m.Groups[2].Success ? m.Groups[2].Value.Trim('"') : a; break; }
                }
                if (string.IsNullOrEmpty(a)) return; var d = Devices.Get();
                ain = Card(d, "inputs", a); aout = Card(d, "outputs", b);
                if (aout.Length == 0 && a == b && ain.IndexOf('(') >= 0) aout = Card(d, "outputs", ain.Substring(ain.IndexOf('(')));   // one name for both: the same box's other half
            }
            catch (Exception ex) { Log.Write("APRS sound card: " + ex.Message); }
        }
        static string Card(Dictionary<string, object> d, string key, string want)
        {
            int n; if (string.IsNullOrEmpty(want) || int.TryParse(want, out n)) return "";
            var names = new List<string>(); object v; if (!d.TryGetValue(key, out v)) return "";
            foreach (var x in (System.Collections.IEnumerable)v) { var o = x as Dictionary<string, object>; if (o != null && S(o, "name").Length > 0) names.Add(S(o, "name")); }
            var same = names.Where(x => string.Equals(x, want, StringComparison.OrdinalIgnoreCase)).ToList(); if (same.Count > 0) return same[0];
            var part = names.Where(x => x.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0).Distinct().ToList(); return part.Count == 1 ? part[0] : "";
        }
        // The connection a COM port belongs to, or null (3.65.0: for the GPS).
        public static string PortUser(string port)
        {
            foreach (var c in List()) foreach (var k in new[] { "tncCom", "pttPort" }) if (string.Equals(S(c, k), port, StringComparison.OrdinalIgnoreCase) && (k == "tncCom" ? S(c, "iface") == "tnc" : S(c, "ptt") != "vox")) return S(c, "name");
            return string.Equals(DeviceWatch.AprsPort(), port, StringComparison.OrdinalIgnoreCase) ? AprsName : null;
        }
        public static string DeviceClash(System.Collections.IEnumerable list)
        {
            var cards = new Dictionary<string, string>(); var ports = new Dictionary<string, string>();
            var aprsDev = Dev(AprsDevice()); if (aprsDev.Length > 0 && aprsDev != "udp:7355") cards[aprsDev] = AprsName;
            if (KissTnc.Enabled && !KissTnc.Com.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) ports[Dev(KissTnc.Com)] = AprsName;
            if (GpsFeed.On) ports[Dev(GpsFeed.Com)] = "the GPS";
            foreach (var c in list.OfType<Dictionary<string, object>>())
            {
                string nm = S(c, "name"), a = Dev(S(c, "adevIn")), p = S(c, "iface") == "tnc" ? Dev(S(c, "tncCom")) : S(c, "ptt") == "vox" ? "" : Dev(S(c, "pttPort")); string other;
                string tp = S(c, "iface") == "tnc" && S(c, "ptt") == "cat" ? Dev(S(c, "pttPort")) : "";
                if (tp.Length > 0 && tp != p) { if (ports.TryGetValue(tp, out other)) return nm + " and " + other + " can't both use " + S(c, "pttPort") + ". One device, one connection."; ports[tp] = nm; }
                if (a.Length > 0) { if (cards.TryGetValue(a, out other)) return nm + " and " + other + " can't both use the sound card " + S(c, "adevIn") + ". One device, one connection."; cards[a] = nm; }
                if (p.Length > 0) { if (ports.TryGetValue(p, out other)) return nm + " and " + other + " can't both use " + (S(c, "iface") == "tnc" ? S(c, "tncCom") : S(c, "pttPort")) + ". One device, one connection."; ports[p] = nm; }
            }
            return null;
        }
        public static string S(Dictionary<string, object> c, string k) { object v; return c != null && c.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        public static bool Has(Dictionary<string, object> c, string mode)
        {
            object v; if (c == null || !c.TryGetValue("modes", out v) || v == null) return false;
            var e = v as System.Collections.IEnumerable; if (e == null || v is string) return Convert.ToString(v) == mode;
            foreach (var x in e) if (Convert.ToString(x) == mode) return true; return false;
        }
        // 3.30: every connection has a name its owner chose, used everywhere it shows; no two alike (APRS's included)
        public static string AprsName { get { var n = (Settings.Get("aprsConnName") ?? "").Trim(); return n.Length > 0 ? n : "APRS radio"; } }
        static string NameKey(string n) { return System.Text.RegularExpressions.Regex.Replace((n ?? "").Trim().ToLowerInvariant(), @"\s+", " "); }
        // Where the radio says it can transmit, kept without restarting the connection
        public static void SetRanges(string id, string v) { var l = List(); var c = l.FirstOrDefault(x => S(x, "id") == id); if (c == null || S(c, "txRanges") == v) return; c["txRanges"] = v; Settings.Set("connections", Program.Json.Serialize(l)); }
        public static void SetAprsName(string name)
        {
            name = (name ?? "").Trim(); if (name.Length == 0) throw new Exception("Give the connection a name.");
            if (name.Length > 40) throw new Exception("Keep the name to 40 characters.");
            foreach (var c in List().OfType<Dictionary<string, object>>()) if (NameKey(Convert.ToString(c.ContainsKey("name") ? c["name"] : "")) == NameKey(name)) throw new Exception("Another connection is already called " + name + ".");
            Settings.Set("aprsConnName", name);
        }
        public static void Save(object list)
        {
            var seen = new HashSet<string> { NameKey(AprsName) };
            foreach (var c in ((System.Collections.IEnumerable)list).OfType<Dictionary<string, object>>())
            {
                string n = Convert.ToString(c.ContainsKey("name") ? c["name"] : "").Trim();
                if (n.Length == 0) throw new Exception("Every connection needs a name.");
                if (!seen.Add(NameKey(n))) throw new Exception("Two connections can't both be called " + n + ".");
                var fns = Strs(c.ContainsKey("functions") ? c["functions"] : null).Where(f => Functions.Contains(f)).Distinct().ToList();
                if (fns.Count == 0) throw new Exception("Pick what " + n + " is for: APRS, Winlink or Packet.");
                bool isTnc = S(c, "iface") == "tnc";
                if (isTnc && S(c, "tncCom").Length == 0) throw new Exception("Pick the COM port of " + n + "'s TNC.");
                if (isTnc) { if (S(c, "ptt") != "cat" || S(c, "pttPort").Length == 0) { c["ptt"] = ""; c["pttPort"] = ""; } else c["catProto"] = "thd75"; c["adevIn"] = ""; c["adevOut"] = ""; }   // 3.39: a TH-D74/D75 TNC can have a tuning port
                bool tunable = S(c, "ptt") == "cat", kept = c.ContainsKey("kept") && Convert.ToString(c["kept"]) == "True";
                AprsRadios.Tidy(c, fns, n);
                if (fns.Count > 1 && !tunable && !kept) throw new Exception(n + " can only have one function: CommsUnit can share a radio only when it can tune it (CAT push to talk).");
                c["functions"] = fns.ToArray();
                var modes = Strs(c.ContainsKey("modes") ? c["modes"] : null);
                if ((fns.Contains("packet") || fns.Contains("aprs")) && !modes.Contains("packet")) modes.Insert(0, "packet");
                if (!fns.Contains("winlink")) modes.RemoveAll(IsModem);
                var wlm = c.ContainsKey("wlModes") ? Strs(c["wlModes"]) : modes.ToList();
                wlm = fns.Contains("winlink") ? wlm.Where(m => m == "packet" || (IsModem(m) && !isTnc)).Distinct().ToList() : new List<string>();
                if (isTnc) modes.RemoveAll(IsModem);
                if (fns.Contains("winlink") && wlm.Count == 0) throw new Exception("Pick how " + n + " reaches Winlink: packet, VARA FM, VARA HF or ARDOP.");
                foreach (var m in wlm) if (!modes.Contains(m)) modes.Add(m);
                c["wlModes"] = wlm.ToArray();
                c["modes"] = modes.ToArray();
                Shape(c);
            }
            var clash = DeviceClash((System.Collections.IEnumerable)list); if (clash != null) throw new Exception(clash);
            try { AntTune.Saving((System.Collections.IEnumerable)list); } catch (Exception qx) { Noticed.Note(qx); }
            Settings.Set("connections", Program.Json.Serialize(list)); DeviceWatch.Saved(); if (!WlMail.Busy) WlSession.Free(WlSession.HeldBy, true);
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
            foreach (var d in dirs) { try { var f = Path.Combine(d, exe); if (File.Exists(f)) return f; } catch (Exception qx) { Noticed.Note(qx); } }
            return null;
        }
        public static Dictionary<string, object> Get()
        {
            var st = new Dictionary<string, object>();
            foreach (var l in DataLinks.All()) st[l.Key] = l.Status();
            return new Dictionary<string, object> { { "list", List() }, { "status", st }, { "aprsName", AprsName }, { "aprsRadio", Settings.Get("aprsRadio") ?? "" }, { "aprsIfc", Settings.Get("aprsIfc") ?? "" },
                { "vara", new Dictionary<string, object> { { "fm", FindVara("fm") }, { "hf", FindVara("hf") }, { "ardop", ArdopCopy.Find() } } }, { "varaFmNow", List().Where(c => S(c, "id").Length > 0).GroupBy(c => S(c, "id")).ToDictionary(g => g.Key, g => (object)VaraCopy.FmNow(VaraCopy.Dir(g.Key, "fm"))) }, { "varaFmBase", FindVara("fm") == null ? "" : VaraCopy.GetFm(Path.GetDirectoryName(FindVara("fm"))) }, { "fake", Devices.Fake }, { "notice", Notice }, { "lost", DeviceWatch.Lost() }, { "fresh", DeviceWatch.Fresh() },
                { "dw", DataLinks.Copies().Select(d => Tuple.Create(d.ConnId, d.Status())).Concat(DataLinks.Tncs().Select(t => Tuple.Create(t.ConnId, t.Status()))).ToDictionary(x => x.Item1, x => (object)x.Item2) }, { "ports", new Dictionary<string, object> { { "base", Ports.Base }, { "vara", Ports.VaraBase }, { "std", Ports.Std }, { "aprsAgw", Agw.Port } } } };
        }
    }

    // One VARA modem (FM or HF) for one data connection: started by CommsUnit, driven over its command port, with the
    // radio keyed by CommsUnit when VARA asks (PTT ON / PTT OFF).
    class VaraLink
    {
        public virtual string Label { get { return "VARA " + Kind.ToUpper(); } }   // 3.75.0: ArdopLink is one of these too
        public string ConnId, Kind, Name, Exe, Call, FmSystem = ""; public int Port;
        public string State = "stopped", Detail = "", Peer = "", Bitrate = "", LastError = "";
        public double Snr = double.NaN; public bool Busy, Listening, Connected, Keyed; public long Since, BytesOut, BytesIn, BufferLeft;
        public DataLinks.PttOwner Ptt;
        protected Process proc; protected TcpClient cmd, data; Thread dreader; protected volatile bool stop; protected volatile int gen;
        // 3.47.1: opened for a session or a call and closed after, unless the connection keeps it running to answer calls
        public bool OnDemand; public string Lic = ""; public long LastUse; int closing;
        public bool CanOpen { get { return Devices.Fake || (!string.IsNullOrEmpty(Exe) && File.Exists(Exe)); } }
        public bool InUse { get { return Connected || proxying || State == "calling" || State == "starting"; } }
        // Opens VARA if it isn't running and waits until it answers. quit: the operator pressed Stop.
        public void Open(Func<bool> quit)
        {
            LastUse = Mono.Ms; if (Ready) return;
            for (int i = 0; i < 40 && closing != 0; i++) Thread.Sleep(250);   // one just closing: let it finish
            State = "starting"; LastError = ""; Start();
            for (int i = 0; i < 80 && !Ready && State != "error"; i++) { if (quit != null && quit()) { Release(); return; } Thread.Sleep(500); }
            LastUse = Mono.Ms;
            if (!Ready) { var why = LastError.Length > 0 ? LastError : "no answer on port " + Port; Release(); throw new Exception(Label + " on " + Name + " didn't open: " + why); }
        }
        // Closes a VARA that's only open when needed. One that was already open (you opened it) is left alone.
        public void Release()
        {
            if (!OnDemand || Interlocked.CompareExchange(ref closing, 1, 0) != 0) return;
            var p = proc; proc = null;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    bool was = Connected; if (was) { Send("DISCONNECT"); for (int i = 0; i < (Kind == "ardop" ? 120 : 20) && Connected; i++) Thread.Sleep(250); }
                    if (cmd != null) Bye(true);
                    gen++; StopLinks(); Connected = false; Busy = false; Listening = false; Peer = "";
                    if (p != null) try { if (!p.HasExited) { p.CloseMainWindow(); if (!p.WaitForExit(5000)) p.Kill(); } } catch (Exception qx) { Noticed.Note(qx); }
                    Idle();
                }
                finally { closing = 0; }
            });
        }
        public void Idle() { State = "idle"; Detail = "opens when needed"; Changed(); }
        void StopLinks()
        {
            stop = true;
            try { if (cmd != null) cmd.Close(); } catch (Exception qx) { Noticed.Note(qx); } try { if (data != null) data.Close(); } catch (Exception qx) { Noticed.Note(qx); }
            cmd = data = null;
            if (Keyed && Ptt != null) Ptt.Key(this, false); Keyed = false;
        }
        public bool ListenWanted = true; long listenPausedUntil;
        public string Key { get { return ConnId + ":" + Kind; } }

        public void Start()
        {
            stop = false; gen++;
            new Thread(Run) { IsBackground = true, Name = "vara-" + Key }.Start();
        }
        protected virtual void Run()
        {
            int my = gen; Func<bool> off = () => stop || gen != my;   // a later start or a close ends this one
            try
            {
                if (!Devices.Fake)
                {
                    if (string.IsNullOrEmpty(Exe) || !File.Exists(Exe)) { Set("error", Label + " isn't installed (or CommsUnit can't find it)"); return; }
                    bool running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)).Any(p => { try { return string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase); } catch { return false; } });
                    if (!running && FmSystem != "") try { VaraCopy.SetFm(Path.GetDirectoryName(Exe), FmSystem); } catch (Exception ex) { Log.Write("VARA FM " + Key + ": couldn't set FM System: " + ex.Message); }
                    if (!running) { proc = Process.Start(new ProcessStartInfo(Exe) { WorkingDirectory = Path.GetDirectoryName(Exe), WindowStyle = ProcessWindowStyle.Minimized, UseShellExecute = true }); Set("starting", "Starting VARA " + Kind.ToUpper()); }
                }
                int iniPort = 0;
                for (int i = 0; i < 40 && !off(); i++)
                {
                    try { cmd = new TcpClient(); cmd.Connect("127.0.0.1", Port); break; } catch { cmd = null; Thread.Sleep(500); }
                    if (i == 16 && (iniPort = VaraCopy.PortIn(Exe, Kind)) > 0 && iniPort != Port) { Log.Write("VARA " + Key + ": its own settings say port " + iniPort + ", not " + Port + "; using that"); Port = iniPort; }   // 3.46.3: it's been changed in VARA
                }
                if (cmd == null)
                {
                    if (off()) return;
                    iniPort = VaraCopy.PortIn(Exe, Kind);
                    Set("error", Label + " didn't answer on port " + Port + ". " + (iniPort == 0 ? "VARA's own settings show port 0: in VARA, open Settings > " + (Kind == "hf" ? "VARA Setup" : "VaraFM Setup") + " and set TCP Ports, Command to " + Port + "." : "Check that VARA is open and its command port is " + Port + " (Settings in VARA).")); return;
                }
                if (off()) { try { cmd.Close(); } catch (Exception qx) { Noticed.Note(qx); } return; }
                try { data = new TcpClient(); data.Connect("127.0.0.1", Port + 1); dreader = new Thread(ReadData) { IsBackground = true }; dreader.Start(); } catch { data = null; }
                Send("MYCALL " + Call); Send("LISTEN " + (ListenWanted ? "ON" : "OFF")); Listening = ListenWanted;
                Set("ready", "Listening");
                // VARA ends each line with a bare CR: split on it ourselves (a .NET line reader waits for a possible LF).
                var st = cmd.GetStream(); var buf = new byte[1024]; var sb = new StringBuilder(); int n;
                while (!off() && (n = st.Read(buf, 0, buf.Length)) > 0)
                    for (int i = 0; i < n; i++) { char ch = (char)buf[i]; if (ch == '\r' || ch == '\n') { if (sb.Length > 0) { var ln = sb.ToString().Trim(); OnLine(ln); ToProxy(ln); sb.Length = 0; } } else sb.Append(ch); }
                if (!off()) Lost(Label + " closed its command port");
            }
            catch (Exception ex) { if (!off()) Lost(ex.Message); }
            finally { if (gen == my) { if (Keyed && Ptt != null) Ptt.Key(this, false); Keyed = false; } }
        }
        // VARA went away: a problem, unless it's one that's only open when needed and nothing was going on (you closed it)
        protected void Lost(string why)
        {
            bool use = InUse; Connected = false; Listening = false;
            try { if (cmd != null) cmd.Close(); } catch (Exception qx) { Noticed.Note(qx); } cmd = null;
            if (OnDemand && !use) Idle(); else Set("error", why);
        }
        protected void ReadData()
        {
            var buf = new byte[4096];
            try { var st = data.GetStream(); int n; while (!stop && (n = st.Read(buf, 0, buf.Length)) > 0) { BytesIn += n; if (ProxyData(buf, n)) continue; GotData(buf, n); } } catch (Exception qx) { Noticed.Note(qx); }
        }
        protected virtual void GotData(byte[] buf, int n) { Text(Encoding.UTF8.GetString(buf, 0, n)); }
        protected void Text(string t) { Events.Publish(new Dictionary<string, object> { { "type", "varaData" }, { "key", Key }, { "text", t } }); }
        protected virtual void Bye(bool wait) { }   // before its ports are closed
        public void Send(string c)
        {
            try { var b = Encoding.ASCII.GetBytes(c + "\r"); lock (this) cmd.GetStream().Write(b, 0, b.Length); } catch (Exception ex) { LastError = ex.Message; }
        }
        public virtual string SendData(string text)
        {
            if (!Connected) return "not connected";
            try { var b = Encoding.UTF8.GetBytes(text); data.GetStream().Write(b, 0, b.Length); BytesOut += b.Length; return null; } catch (Exception ex) { return ex.Message; }
        }
        protected virtual void OnLine(string l)
        {
            if (l.Length == 0) return;
            var w = l.Split(' ');
            switch (w[0].ToUpperInvariant())
            {
                case "PTT":
                    bool on = w.Length > 1 && w[1].ToUpperInvariant() == "ON";
                    Keyed = on && (Ptt == null || Ptt.Key(this, true)); if (!on && Ptt != null) Ptt.Key(this, false);
                    if (proxying) try { WlSession.VaraPtt(on, !on || Keyed); } catch (Exception qx) { Noticed.Note(qx); }
                    break;
                case "CONNECTED": Connected = true; LastUse = Mono.Ms; Peer = w.Length > 1 ? w[1] : ""; Since = Jobs.Now(); BytesIn = BytesOut = 0; if (w.Length > 3) Peer = w[1] == Call ? w[2] : w[1];
                    DataLinks.SessionStarted(this); Set("session", "In a VARA " + Kind.ToUpper() + " session with " + Peer); break;
                case "DISCONNECTED": Connected = false; LastUse = Mono.Ms; DataLinks.SessionEnded(this); Set("ready", "Listening"); Peer = ""; break;
                case "BUSY": Busy = w.Length > 1 && w[1].ToUpperInvariant() == "ON"; Changed(); break;
                case "SN": double sn; if (w.Length > 1 && double.TryParse(w[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sn)) { Snr = sn; Changed(); if (proxying) WlSession.VaraSn(sn); } break;
                case "BITRATE": { var bm = System.Text.RegularExpressions.Regex.Match(l, @"\((\d+)\)\s*(\d+)"); Bitrate = bm.Success ? bm.Groups[2].Value + " bps (level " + bm.Groups[1].Value + ")" : string.Join(" ", w.Skip(1)); Changed(); if (proxying) WlSession.VaraRate(Bitrate); break; }
                case "BUFFER": long bl; if (w.Length > 1 && long.TryParse(w[1], out bl)) { BufferLeft = bl; Changed(); if (proxying) WlSession.VaraBuffer(bl); } break;
                case "LINK": if (w.Length > 1 && w[1].ToUpperInvariant() == "UNREGISTERED") { Lic = Detail = "VARA is running in its free (slower) mode"; Changed(); } break;
                case "REGISTERED": Lic = Detail = "Licensed (" + string.Join(" ", w.Skip(1)) + ")"; Changed(); break;
                case "MISSING": case "WRONG": LastError = l; Changed(); break;
            }
        }
        public virtual void Listen(bool on) { if (!Ready) return; Listening = on; Send("LISTEN " + (on ? "ON" : "OFF")); Changed(); }

        // ---- Winlink through Pat (3.25): VARA takes one client on its command port, and CommsUnit is it. For a Winlink
        // session CommsUnit opens a stand-in pair of ports for Pat and passes everything through both ways, still keying
        // the radio itself when VARA asks (PTT ON / OFF), as it does for its own sessions.
        TcpListener pxCmdL, pxDataL; TcpClient pxCmd, pxData; protected volatile bool proxying; public volatile TwoCalls Ids;   // 3.90.0: set for a session that has to give two calls
        public bool Ready { get { var c = cmd; return closing == 0 && c != null && c.Connected && State != "error" && State != "stopped" && State != "starting" && State != "idle"; } }
        public int BeginProxy()
        {
            if (!Ready) throw new Exception(Label + " on " + Name + " isn't running. Check Configuration > Radios and feeds.");
            if (Connected) throw new Exception(Label + " on " + Name + " is in a session with " + Peer + ".");
            EndProxy();
            int p = Port + 100;
            for (; p < Port + 160; p += 2)
            {
                try { pxCmdL = new TcpListener(IPAddress.Loopback, p); pxCmdL.Start(); pxDataL = new TcpListener(IPAddress.Loopback, p + 1); pxDataL.Start(); break; }
                catch { try { pxCmdL.Stop(); } catch (Exception qx) { Noticed.Note(qx); } try { if (pxDataL != null) pxDataL.Stop(); } catch (Exception qx) { Noticed.Note(qx); } pxCmdL = pxDataL = null; }
            }
            if (pxCmdL == null) throw new Exception("No free port for Pat to reach VARA through.");
            proxying = true; var cl = pxCmdL; var dl = pxDataL;
            new Thread(() =>
            {
                try
                {
                    pxCmd = cl.AcceptTcpClient(); var st = pxCmd.GetStream(); var buf = new byte[1024]; var sb = new StringBuilder(); int n;
                    while (proxying && (n = st.Read(buf, 0, buf.Length)) > 0)
                        for (int i = 0; i < n; i++) { char ch = (char)buf[i]; if (ch == '\r' || ch == '\n') { if (sb.Length > 0) { Send(sb.ToString().Trim()); sb.Length = 0; } } else sb.Append(ch); }
                }
                catch (Exception qx) { Noticed.Note(qx); }
            }) { IsBackground = true, Name = "vara-px-cmd" }.Start();
            new Thread(() =>
            {
                try
                {
                    pxData = dl.AcceptTcpClient(); var st = pxData.GetStream(); var buf = new byte[4096]; int n;
                    while (proxying && (n = st.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (data == null) continue; var ids = Ids; if (ids == null) { data.GetStream().Write(buf, 0, n); BytesOut += n; continue; }
                        var b = ids.Pass(buf, n); if (b.Length > 0) { data.GetStream().Write(b, 0, b.Length); BytesOut += b.Length; }
                    }
                }
                catch (Exception qx) { Noticed.Note(qx); }
            }) { IsBackground = true, Name = "vara-px-data" }.Start();
            Log.Write(Label + " " + Key + ": passing port " + p + " through for a Winlink session");
            return p;
        }
        public void EndProxy()
        {
            if (!proxying && pxCmdL == null) return;
            proxying = false; Ids = null; LastUse = Mono.Ms;
            try { if (pxCmd != null) pxCmd.Close(); } catch (Exception qx) { Noticed.Note(qx); } try { if (pxData != null) pxData.Close(); } catch (Exception qx) { Noticed.Note(qx); }
            try { if (pxCmdL != null) pxCmdL.Stop(); } catch (Exception qx) { Noticed.Note(qx); } try { if (pxDataL != null) pxDataL.Stop(); } catch (Exception qx) { Noticed.Note(qx); }
            pxCmd = pxData = null; pxCmdL = pxDataL = null;
            if (Connected) Send("DISCONNECT");
            Restore();
        }
        protected virtual void Restore() { Send("MYCALL " + Call); Send("LISTEN " + (ListenWanted ? "ON" : "OFF")); Listening = ListenWanted; Changed(); }   // back to CommsUnit's own setup
        protected void ToProxy(string line)
        {
            var c = pxCmd; if (!proxying || c == null) return;
            try { var b = Encoding.ASCII.GetBytes(line + "\r"); c.GetStream().Write(b, 0, b.Length); } catch (Exception qx) { Noticed.Note(qx); }
        }
        bool ProxyData(byte[] buf, int n)
        {
            var c = pxData; if (!proxying || c == null) return false;
            try { c.GetStream().Write(buf, 0, n); } catch (Exception qx) { Noticed.Note(qx); }
            return true;
        }
        public virtual void Connect(string to) { if (string.IsNullOrEmpty(to)) return; Send("CONNECT " + Call + " " + to.Trim().ToUpperInvariant()); Set("calling", "Calling " + to.Trim().ToUpperInvariant()); }
        public void Disconnect() { Send("DISCONNECT"); }
        public void Hangup() { Send(Connected ? "DISCONNECT" : "ABORT"); }   // 3.46.2: a call still going out is dropped at once
        public virtual void Stop()
        {
            try { if (Connected) Send("DISCONNECT"); if (cmd != null) Bye(false); } catch (Exception qx) { Noticed.Note(qx); } stop = true;
            try { if (cmd != null) cmd.Close(); } catch (Exception qx) { Noticed.Note(qx); } try { if (data != null) data.Close(); } catch (Exception qx) { Noticed.Note(qx); }
            try { if (proc != null && !proc.HasExited) proc.CloseMainWindow(); } catch (Exception qx) { Noticed.Note(qx); }
            if (Keyed && Ptt != null) Ptt.Key(this, false); Keyed = false; State = "stopped"; Changed();
        }
        protected void Set(string st, string d) { State = st; if (st != "error") LastError = ""; else LastError = d; Detail = st == "error" ? "" : d; Changed(); if (st == "error") Log.Write(Label + " " + Key + ": " + d); }
        public void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "conn" }, { "key", Key } }); }
        public Dictionary<string, object> Status()
        {
            return new Dictionary<string, object> { { "kind", Kind }, { "state", State }, { "detail", Detail }, { "error", LastError }, { "peer", Peer }, { "since", Since }, { "onDemand", OnDemand },
                { "snr", double.IsNaN(Snr) ? null : (object)Snr }, { "bitrate", Bitrate }, { "busy", Busy }, { "listening", Listening }, { "connected", Connected },
                { "keyed", Keyed }, { "bytesIn", BytesIn }, { "bytesOut", BytesOut }, { "port", Port }, { "exe", Exe } };
        }
    }

    // 3.33: CommsUnit's own ports. Its links to Dire Wolf and VARA use private ports (47100 and up, set under Advanced),
    // so the standard ones (AGWPE 8000, KISS 8001) stay free for other programs. One connection at a time can share
    // the standard ports, for YAAC, Winlink Express and the like: the APRS connection unless you pick another.
    static class Ports
    {
        public static int Base { get { int p; return int.TryParse(Settings.Get("privPortBase"), out p) && p > 1024 && p < 64000 ? p : 47100; } }
        public static string Std { get { var v = Settings.Get("stdPorts"); return string.IsNullOrEmpty(v) ? "aprs" : v; } }   // "aprs", a connection id, or "none"
        // 3.46.3: VARA loses a command port above 32767 when it starts (it shows 0), so its ports stay below that.
        public static int VaraBase { get { int b = Base + 100; return b + 900 < 32767 ? b : 28200; } }
        const string B = "# CommsUnit data connections begin", E = "# CommsUnit data connections end";
        // The APRS Dire Wolf's run copy: no data radio channels (they have their own Dire Wolf now), and private ports
        // unless the APRS connection shares the standard ones.
        public static string ForDw(string text)
        {
            if (text == null) return null;
            var L = text.Replace("\r\n", "\n").Split('\n').ToList();
            int a = L.FindIndex(l => l.StartsWith(B)), b = L.FindIndex(l => l.StartsWith(E));
            if (a >= 0 && b > a) L.RemoveRange(a, b - a + 1);
            if (Std != "aprs")
            {
                L.RemoveAll(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*(AGWPORT|KISSPORT)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                L.Add("# CommsUnit: private ports, so 8000 and 8001 stay free for other programs");
                L.Add("AGWPORT " + Base); L.Add("KISSPORT " + (Base + 1));
            }
            // 3.46.3: call other stations with plain SABM at once. Dire Wolf asks for AX.25 v2.2 first, which most gateways
            // and nodes never answer, so every call began with half a minute of silence. A MAXV22 or V20 of your own stays.
            if (!L.Any(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*(MAXV22|V20)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))) L.Add("MAXV22 0");
            return string.Join("\n", L);
        }
        // A connection's TX delay or tail in ms, or -1 when it's left alone.
        public static int Ms(Dictionary<string, object> c, string key, int max) { int v; return int.TryParse(Connections.S(c, key), out v) && v >= 0 ? Math.Min(max, v) : -1; }
    }

    // 3.37: a TNC connection for Winlink or Packet only, without APRS: a KISS TNC on its own COM port (or Bluetooth
    // serial port), with CommsUnit's own connected-packet engine and AGWPE server in front of it. Packet only; no VARA.
    class TncConn
    {
        public string ConnId, Name, Com, Sig, State = "stopped", Detail = ""; public int Index, Baud, AgwPort, TxDelay = -1, TxTail = -1; public volatile bool Ready;
        public AgwServer Server; volatile bool stop; Thread th; System.IO.Ports.SerialPort sp; Stream io; readonly object wgate = new object();
        public void Start()
        {
            Server = new AgwServer { Tx = Send, Desc = () => Name + " (KISS TNC on " + Com + ")" };
            stop = false; th = new Thread(Run) { IsBackground = true, Name = "tnc-" + ConnId }; th.Start();
        }
        public bool Send(byte[] raw)
        {
            if (!Ready) return false; if (raw == null) return true;
            lock (wgate) { if (io != null) { io.Write(raw, 0, raw.Length); io.Flush(); } else if (sp != null) sp.Write(raw, 0, raw.Length); else return false; }
            Sent(raw);
            return true;
        }
        // 3.64.0: a frame on its way out, for Traffic and the TX chip. The TNC keys the radio, so how long it's on the air is worked out.
        int airing;
        void Sent(byte[] raw)
        {
            if (raw.Length < 18 || raw[0] != 0xC0 || (raw[1] & 0x0F) != 0) return;
            var ax = new MemoryStream(); for (int i = 2; i < raw.Length && raw[i] != 0xC0; i++) { if (raw[i] == 0xDB && i + 1 < raw.Length) { i++; ax.WriteByte(raw[i] == 0xDC ? (byte)0xC0 : (byte)0xDB); } else ax.WriteByte(raw[i]); }
            var t = RadioLevels.Text(ax.ToArray()); if (t != null) RadioLevels.Packet(ConnId, true, t, -1);
            Keyed(true); Interlocked.Increment(ref airing); int ms = 400 + (int)(raw.Length * 8 / 1.2);
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(ms); if (Interlocked.Decrement(ref airing) == 0) Keyed(false); });
        }
        void Keyed(bool on) { Events.Publish(new Dictionary<string, object> { { "type", "conn" }, { "key", ConnId }, { "ptt", on }, { "ts", Jobs.Now() } }); }
        void Pub() { Events.Publish(new Dictionary<string, object> { { "type", "conn" }, { "key", ConnId } }); }
        void Run()
        {
            int fails = 0;
            while (!stop)
            {
                try
                {
                    State = "starting"; Pub();
                    if (Devices.Fake && Com.StartsWith("tcp:")) { var tc = new TcpClient(); var hp = Com.Substring(4).Split(':'); tc.Connect(hp[0], int.Parse(hp[1])); io = tc.GetStream(); }   // tests only
                    else
                    {
                        sp = new System.IO.Ports.SerialPort(Com, Baud > 0 ? Baud : 9600, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One) { Handshake = System.IO.Ports.Handshake.None, ReadTimeout = 500, WriteTimeout = 2000, DtrEnable = true, RtsEnable = true };
                        sp.Open();
                    }
                    Ready = true; fails = 0;
                    Send(new byte[] { 0xC0, 0x01, (byte)(TxDelay >= 0 ? Math.Min(255, TxDelay / 10) : 30), 0xC0 }); if (TxTail >= 0) Send(new byte[] { 0xC0, 0x04, (byte)Math.Min(255, TxTail / 10), 0xC0 }); Send(new byte[] { 0xC0, 0x02, 63, 0xC0 }); Send(new byte[] { 0xC0, 0x03, 10, 0xC0 });   // TX delay 300 ms, persistence 63, slot 100 ms
                    Server.Start(AgwPort);
                    State = "ready"; Detail = "KISS TNC on " + Com; Pub();
                    Log.Write("TNC connection " + Name + ": KISS TNC on " + Com + ", AGWPE on port " + AgwPort);
                    ReadLoop();
                    if (!stop) throw new Exception("lost " + Com + ". Was the TNC unplugged or turned off?");
                }
                catch (Exception ex)
                {
                    if (stop) break;
                    fails++; State = "error"; Detail = ex.Message.TrimEnd('.'); Pub();
                    Log.Write("TNC connection " + Name + ": " + Detail + "; trying again");
                }
                finally { Ready = false; try { Server.Stop(); } catch (Exception qx) { Noticed.Note(qx); } Close(); }
                for (int i = 0; i < Math.Min(60, 5 * fails) * 10 && !stop; i++) Thread.Sleep(100);
            }
            State = "stopped"; Pub();
        }
        void ReadLoop()
        {
            var frame = new MemoryStream(); bool esc = false, inFrame = false; var buf = new byte[1024];
            while (!stop)
            {
                int n;
                try { n = io != null ? io.Read(buf, 0, buf.Length) : sp.Read(buf, 0, buf.Length); }
                catch (TimeoutException) { continue; }
                if (n <= 0) return;
                for (int i = 0; i < n; i++)
                {
                    byte b = buf[i];
                    if (b == 0xC0) { if (inFrame && frame.Length > 1) { var f = frame.ToArray(); if ((f[0] & 0x0F) == 0) { var ax = new byte[f.Length - 1]; Array.Copy(f, 1, ax, 0, ax.Length); try { var tx = RadioLevels.Text(ax); if (tx != null) RadioLevels.Packet(ConnId, false, tx, -1); Server.Heard(ax); } catch (Exception qx) { Noticed.Note(qx); } } } frame.SetLength(0); inFrame = true; esc = false; continue; }
                    if (!inFrame) continue;
                    if (esc) { frame.WriteByte(b == 0xDC ? (byte)0xC0 : b == 0xDD ? (byte)0xDB : b); esc = false; }
                    else if (b == 0xDB) esc = true; else frame.WriteByte(b);
                }
            }
        }
        void Close() { Serial.Drop(sp); sp = null; try { if (io != null) io.Close(); } catch (Exception qx) { Noticed.Note(qx); } io = null; }
        public void Stop() { stop = true; Close(); try { Server.Stop(); } catch (Exception qx) { Noticed.Note(qx); } if (th != null) th.Join(3000); }
        public Dictionary<string, object> Status() { return new Dictionary<string, object> { { "state", State }, { "detail", Detail }, { "agw", AgwPort }, { "ready", Ready }, { "index", Index }, { "tnc", true } }; }
    }

    // 3.33: one Dire Wolf per sound modem connection that carries packet, each with its own config, AGW port and push to
    // talk. Changing one connection restarts only its copy, and the 3-sound-card limit of one Dire Wolf no longer applies.
    class DwCopy
    {
        public string ConnId, Name, Sig, State = "stopped", Detail = ""; public int Index, AgwPort, KissPort; public DataLinks.PttOwner Ptt;
        public volatile bool Ready; volatile bool stop; Process proc; Pty pty; Thread th;
        static readonly System.Text.RegularExpressions.Regex PttLine = new System.Text.RegularExpressions.Regex(@"^\s*PTT\s+(\d+)\s*=\s*([01])\s*$");
        public string ConfPath { get { return Path.Combine(Program.AppDataDir, "direwolf-" + ConnId + ".conf"); } }
        static string Q(string d) { d = (d ?? "").Trim(); return d.Contains(" ") && !d.StartsWith("\"") ? "\"" + d + "\"" : d; }
        public static string Signature(Dictionary<string, object> c, string call)
        {
            return string.Join("|", new[] { "adevIn", "adevOut", "baud", "ptt", "pttPort", "catProto", "civ", "catBaud", "txDelay", "txTail" }.Select(k => Connections.S(c, k))) + "|" + call + "|" + Ports.Std + "|" + Ports.Base;
        }
        public void Write(Dictionary<string, object> c, string call)
        {
            string ain = Connections.S(c, "adevIn"), aout = Connections.S(c, "adevOut");
            var sb = new StringBuilder();
            sb.AppendLine("# Made by CommsUnit for the connection " + Name + ". Change it on Configuration > Radios and feeds, not here.");
            if (Devices.Fake && !Program.IsWindows) sb.AppendLine("ADEVICE UDP:" + (7360 + Index) + " null");   // tests
            else sb.AppendLine("ADEVICE " + Q(ain) + (aout.Length > 0 && aout != ain ? " " + Q(aout) : ""));
            sb.AppendLine("CHANNEL 0"); sb.AppendLine("MYCALL " + call);
            var bd = Connections.S(c, "baud"); sb.AppendLine("MODEM " + (bd.Length > 0 ? bd : "1200"));
            sb.AppendLine("# push to talk: CommsUnit keys this radio (shared with VARA)");
            sb.AppendLine("MAXV22 0");   // 3.46.3: plain SABM at once; most gateways never answer a v2.2 call
            int txd = Ports.Ms(c, "txDelay", 2550), txt = Ports.Ms(c, "txTail", 2550);
            if (txd >= 0) sb.AppendLine("TXDELAY " + txd / 10); if (txt >= 0) sb.AppendLine("TXTAIL " + txt / 10);
            sb.AppendLine("AGWPORT " + AgwPort); sb.AppendLine("KISSPORT " + KissPort);
            File.WriteAllText(ConfPath, sb.ToString());
        }
        public void Start() { stop = false; th = new Thread(Run) { IsBackground = true, Name = "dw-" + ConnId }; th.Start(); }
        void OnOut(string text)
        {
            if (text == null) return;
            try { foreach (var ln in text.Split('\n')) { WlSession.OnDw(ln, ConnId); RadioLevels.OnLine(ConnId, ln); } } catch (Exception qx) { Noticed.Note(qx); }
            if (!Ready && text.IndexOf("Ready to accept AGW client", StringComparison.Ordinal) >= 0) { Ready = true; State = "ready"; Detail = "Dire Wolf ready on port " + AgwPort; Pub(); var cid = ConnId; ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(500); try { Agw.CopyReady(cid); } catch (Exception qx) { Noticed.Note(qx); } }); }
            var m = PttLine.Match(text);
            if (m.Success && Ptt == null) Events.Publish(new Dictionary<string, object> { { "type", "conn" }, { "key", ConnId }, { "ptt", m.Groups[2].Value == "1" }, { "ts", Jobs.Now() } });
            if (m.Success && Ptt != null)
            {
                bool on = m.Groups[2].Value == "1";
                if (Ptt.Key("dw", on) && on)
                {
                    Ptt.PacketUntil = Mono.Ms + 60000;
                    foreach (var v in DataLinks.All().Where(x => x.ConnId == ConnId && x.Listening && !x.Connected)) v.Listen(false);
                }
            }
            if (text.IndexOf("Could not open audio device", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Pointless to continue", StringComparison.OrdinalIgnoreCase) >= 0) Detail = text.Trim();
        }
        void Pub() { Events.Publish(new Dictionary<string, object> { { "type", "conn" }, { "key", ConnId } }); }
        void Run()
        {
            int fails = 0;
            while (!stop)
            {
                string exe = Program.ToolPath(Program.ToolDir, "direwolf");
                if (!File.Exists(exe)) { State = "error"; Detail = "Dire Wolf isn't installed."; Pub(); return; }
                string args = "-t 0 -a 0 -do -c \"" + ConfPath + "\"";
                long started = Mono.Ms; Ready = false; State = "starting"; Pub();
                var done = new ManualResetEvent(false);
                try
                {
                    if (Program.IsWindows && Settings.Get("usePty") != "false")
                        pty = Pty.Start(exe, args, Program.AppDataDir, OnOut, code => done.Set());
                    else
                    {
                        proc = new Process { StartInfo = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Program.AppDataDir }, EnableRaisingEvents = true };
                        proc.OutputDataReceived += (s, e) => OnOut(e.Data); proc.ErrorDataReceived += (s, e) => OnOut(e.Data);
                        proc.Exited += (s, e) => done.Set();
                        proc.Start(); proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
                    }
                    Log.Write("Dire Wolf for " + Name + ": started on AGW port " + AgwPort);
                }
                catch (Exception ex) { State = "error"; Detail = "Dire Wolf didn't start: " + ex.Message; Pub(); done.Set(); }
                done.WaitOne();
                Ready = false; if (Ptt != null) try { Ptt.Key("dw", false); } catch (Exception qx) { Noticed.Note(qx); }
                if (stop) break;
                fails = Mono.Ms - started < 30000 ? fails + 1 : 0;
                State = "error"; if (Detail.Length == 0 || Detail.StartsWith("Dire Wolf ready")) Detail = "Dire Wolf stopped"; Pub();
                Log.Write("Dire Wolf for " + Name + " stopped" + (fails > 0 ? " (" + Detail + ")" : "") + "; starting it again");
                for (int i = 0; i < Math.Min(60, 5 * (fails + 1)) * 10 && !stop; i++) Thread.Sleep(100);
            }
            State = "stopped"; Pub();
        }
        public void Stop()
        {
            stop = true;
            try { if (pty != null) pty.Kill(); } catch (Exception qx) { Noticed.Note(qx); }
            try { if (proc != null && !proc.HasExited) proc.Kill(); } catch (Exception qx) { Noticed.Note(qx); }
            if (th != null) th.Join(3000);
            if (Ptt != null) try { Ptt.Key("dw", false); } catch (Exception qx) { Noticed.Note(qx); }
        }
        public Dictionary<string, object> Status() { return new Dictionary<string, object> { { "state", State }, { "detail", Detail }, { "agw", AgwPort }, { "kiss", KissPort }, { "ready", Ready }, { "index", Index } }; }
    }

    // 3.33: each VARA connection runs its own copy of VARA, made by CommsUnit in its own folder from the VARA you installed.
    // The copy's settings file starts as a copy of yours (so your registration carries over, untouched, on this computer)
    // with only its ports and sound card changed, and VARA's own push to talk off: CommsUnit keys the radio.
    static class VaraCopy
    {
        public static string Dir(string connId, string kind) { return Path.Combine(Program.AppDataDir, "vara", connId + "-" + kind); }
        public static string Make(string connId, string kind, int port, string adevIn, string adevOut) { return MakeIn(Dir(connId, kind), connId, kind, port, adevIn, adevOut); }
        public static string MakeIn(string to, string connId, string kind, int port, string adevIn, string adevOut)
        {
            var src = Connections.FindVara(kind); if (string.IsNullOrEmpty(src) || !File.Exists(src)) return null;
            string from = Path.GetDirectoryName(src), exeName = Path.GetFileName(src), exe = Path.Combine(to, exeName);
            bool fresh = !File.Exists(exe) || File.GetLastWriteTimeUtc(src) > File.GetLastWriteTimeUtc(exe);
            if (fresh)
            {
                foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                {
                    var rel = f.Substring(from.Length).TrimStart('\\', '/'); if (rel.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(to, rel))) continue;
                    var dst = Path.Combine(to, rel); Directory.CreateDirectory(Path.GetDirectoryName(dst)); File.Copy(f, dst, true);
                }
                Log.Write("VARA " + kind.ToUpperInvariant() + " for connection " + connId + ": copied from " + from);
            }
            string iniName = kind == "hf" ? "VARA.ini" : "VARAFM.ini", ini = Path.Combine(to, iniName);
            if (!File.Exists(ini) && File.Exists(Path.Combine(from, iniName))) File.Copy(Path.Combine(from, iniName), ini);
            Setup(to, kind, port, adevIn, adevOut);
            return exe;
        }
        // A copy's own settings file: ports, sound card, and no push to talk port of its own.
        public static void Setup(string dir, string kind, int port, string adevIn, string adevOut)
        {
            var ini = Path.Combine(dir, kind == "hf" ? "VARA.ini" : "VARAFM.ini");
            var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
            Set(lines, "Setup", "TCP Command Port", port.ToString());
            Set(lines, "Setup", "KISS Port", (port + 2).ToString()); Set(lines, "Setup", "Enable KISS", "0");
            if (kind == "fm") Set(lines, "Setup", "TCP Scan Port", (port + 3).ToString());
            if (!string.IsNullOrEmpty(adevIn)) Set(lines, "Soundcard", "Input Device Name", adevIn);
            if (!string.IsNullOrEmpty(adevOut ?? adevIn)) Set(lines, "Soundcard", "Output Device Name", string.IsNullOrEmpty(adevOut) ? adevIn : adevOut);
            Set(lines, "PTT", "PTTPort", ""); Set(lines, "PTT", "CATPort", "");   // CommsUnit keys the radio, and holds its COM port
            File.WriteAllLines(ini, lines);
        }
        // 3.46.3: the command port in a VARA's own settings file: 0 when it lost it, -1 when there's no telling.
        public static int PortIn(string exe, string kind)
        {
            try
            {
                var ini = Path.Combine(Path.GetDirectoryName(exe), kind == "hf" ? "VARA.ini" : "VARAFM.ini"); if (!File.Exists(ini)) return -1;
                foreach (var l in File.ReadAllLines(ini)) { var m = System.Text.RegularExpressions.Regex.Match(l, @"^\s*TCP Command Port\s*=\s*(-?\d+)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase); if (m.Success) { int p = int.Parse(m.Groups[1].Value); return p > 0 && p < 65535 ? p : 0; } }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            return -1;
        }
        // 3.56.0: VARA FM's FM System, "FM Mode" in its settings file: 1 is NARROW, 2 is WIDE (checked against VARA FM's own window).
        public static string NormFm(string v) { v = (v ?? "").Trim().ToLowerInvariant(); return v == "narrow" || v == "wide" ? v : ""; }
        public static void SetFm(string dir, string v)
        {
            v = NormFm(v); if (v == "") return;   // not chosen here: it stays as set in VARA's own window
            var ini = Path.Combine(dir, "VARAFM.ini"); var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
            Set(lines, "Setup", "FM Mode", v == "wide" ? "2" : "1"); File.WriteAllLines(ini, lines);
        }
        // What a VARA FM is set to: narrow, wide, or "" when there's no telling.
        public static string GetFm(string dir)
        {
            try
            {
                var ini = Path.Combine(dir ?? "", "VARAFM.ini"); if (string.IsNullOrEmpty(dir) || !File.Exists(ini)) return "";
                foreach (var l in File.ReadAllLines(ini)) { var m = System.Text.RegularExpressions.Regex.Match(l, @"^\s*FM Mode\s*=\s*(\d+)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase); if (m.Success) return m.Groups[1].Value == "1" ? "narrow" : m.Groups[1].Value == "2" ? "wide" : ""; }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            return "";
        }
        // The copy's own, or the installed VARA FM's while there's no copy yet.
        public static string FmNow(string copyDir)
        {
            if (File.Exists(Path.Combine(copyDir, "VARAFM.ini"))) return GetFm(copyDir);
            var src = Connections.FindVara("fm"); return string.IsNullOrEmpty(src) ? "" : GetFm(Path.GetDirectoryName(src));
        }
        // Sets key=value in [section], adding the section or the key if missing. Every other line is kept as it was.
        public static void Set(List<string> L, string section, string key, string value)
        {
            int s = L.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (s < 0) { L.Add("[" + section + "]"); L.Add(key + "=" + value); return; }
            int e = L.FindIndex(s + 1, l => l.TrimStart().StartsWith("[")); if (e < 0) e = L.Count;
            for (int i = s + 1; i < e; i++) { int q = L[i].IndexOf('='); if (q > 0 && L[i].Substring(0, q).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { L[i] = key + "=" + value; return; } }
            L.Insert(e, key + "=" + value);
        }
    }

    // 3.39: the quick tests when a connection is set up: read the radio's frequency over CAT, key it for a second,
    // listen to the receive audio, or open a TNC's port and wait for a packet. A connection being changed is paused for
    // the test and started again after; APRS's radio is paused the same way (3.40).
    static class ConnTest
    {
        static string S(Dictionary<string, object> b, string k) { return Connections.S(b, k); }
        static string Holder(string port, string self)
        {
            if (string.IsNullOrEmpty(port)) return null;
            foreach (var c in Connections.List())
            {
                if (Connections.S(c, "id") == self) continue;
                string p = Connections.S(c, "iface") == "tnc" ? Connections.S(c, "tncCom") : Connections.S(c, "pttPort");
                if (string.Equals(p, port, StringComparison.OrdinalIgnoreCase) && DataLinks.Running(Connections.S(c, "id"))) return Connections.S(c, "name");
            }
            if (self != "aprs" && KissTnc.Enabled && string.Equals(KissTnc.Com, port, StringComparison.OrdinalIgnoreCase)) return Connections.AprsName;
            return null;
        }
        // 3.46.3: the transmit test tone: keys the radio and plays 1500 Hz on the connection's sound card, for up to ten
        // seconds, while the level can be adjusted. Icom radios report their own power, SWR and ALC; a high SWR ends it.
        static volatile bool toneStop; static int toneBusy; static string toneDev = ""; static long toneAt;
        static Dictionary<string, object> tone = new Dictionary<string, object> { { "on", false } };
        public const int ToneMs = 10000;
        public static bool ToneOn { get { return toneBusy != 0; } }
        public static Dictionary<string, object> Tone(Dictionary<string, object> b)
        {
            string act = S(b, "action");
            if (act == "start") ToneStart(b);
            else if (act == "stop") toneStop = true;
            else if (act == "level") { int v; if (int.TryParse(S(b, "level"), out v) && S(b, "dev").Length > 0) { int now = RecLevel.Out(S(b, "dev"), Math.Max(0, Math.Min(100, v))); return new Dictionary<string, object> { { "level", now } }; } }
            else if (act == "read") return new Dictionary<string, object> { { "level", RecLevel.Out(S(b, "dev"), -1) } };
            lock (tone) { var o = new Dictionary<string, object>(tone); if (ToneOn && toneAt > 0) o["left"] = Math.Max(0, (int)((toneAt + ToneMs - Mono.Ms) / 1000.0 + 0.9)); return o; }
        }
        static void Put(string k, object v) { lock (tone) tone[k] = v; }
        static void ToneStart(Dictionary<string, object> b)
        {
            string id = S(b, "id"), dev = S(b, "adevOut").Length > 0 ? S(b, "adevOut") : S(b, "adevIn"), method = S(b, "ptt"), com = S(b, "pttPort"), proto = S(b, "catProto");
            if (dev.Length == 0) throw new Exception("No sound card chosen.");
            if (WlMail.Busy) throw new Exception("A Winlink session is running. Try again when it's over.");
            var who = method == "vox" || method == "" ? null : Holder(com, id); if (who != null) throw new Exception(com + " belongs to " + who + ", which is running. One device, one connection.");
            if (DataLinks.All().Any(v => v.ConnId == id && v.Connected)) throw new Exception("This radio is in a VARA session.");
            if (Interlocked.CompareExchange(ref toneBusy, 1, 0) != 0) throw new Exception("The tone is already on.");
            toneStop = false; toneAt = 0; toneDev = dev; lock (tone) { tone.Clear(); tone["on"] = true; tone["dev"] = dev; }
            int cb; int.TryParse(S(b, "catBaud"), out cb);
            new Thread(() =>
            {
                bool paused = false, aprs = false; DataLinks.PttOwner o = null; CatPtt.RigMode was = null; string end = null; bool ok = false;
                try
                {
                    if (id.Length > 0 && id != "aprs" && DataLinks.Running(id)) { DataLinks.Pause(id); paused = true; Thread.Sleep(600); }
                    if (id == "aprs") aprs = AprsPause();
                    o = new DataLinks.PttOwner { ConnId = "tone", Method = method, Port = Fk(com), Proto = proto, Baud = cb, Civ = S(b, "civ") };
                    var err = o.Open(); if (err != null) throw new Exception(com + ": " + err);
                    was = DataModeFor(o.Cat);
                    if (was != null) Put("mode", was.Name);
                    if (toneStop) return;
                    o.Key("tone", true); Thread.Sleep(150);
                    using (new TonePlayer(dev, 1500))
                    {
                        toneAt = Mono.Ms; int high = 0;
                        while (!toneStop && Mono.Ms - toneAt < ToneMs)
                        {
                            Thread.Sleep(200); var m = o.Cat == null ? null : o.Cat.Meters(); if (m == null) continue;
                            lock (tone) foreach (var kv in m) if (kv.Value != null) tone[kv.Key] = kv.Value;
                            bool bad = m["swr"] != null && Convert.ToDouble(m["swr"]) >= 3 && m["power"] != null && Convert.ToInt32(m["power"]) > 0; high = bad ? high + 1 : 0;
                            if (high >= 2) { end = "Stopped: SWR is " + Convert.ToDouble(m["swr"]).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ". Check the antenna, or tune it, before transmitting."; break; }
                        }
                    }
                    ok = end == null;
                }
                catch (Exception ex) { end = ex.Message; }
                finally
                {
                    if (o != null) { try { o.Key("tone", false); } catch (Exception qx) { Noticed.Note(qx); } Thread.Sleep(150); if (was != null) { var e = o.Cat.Restore(was); if (e != null) { end = (end == null ? "" : end + " ") + "After the test " + e; ok = false; } } try { o.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
                    lock (tone) { tone["on"] = false; tone["ok"] = ok; tone["detail"] = end ?? (toneStop ? "Stopped." : "Done: ten seconds."); }
                    Log.Write("Transmit test tone on " + dev + ": " + (end ?? (toneStop ? "stopped" : "ran ten seconds")));
                    toneBusy = 0;
                    if (paused) try { DataLinks.Reload(); } catch (Exception qx) { Noticed.Note(qx); }
                    if (aprs) try { AprsResume(); } catch (Exception qx) { Noticed.Note(qx); }
                }
            }) { IsBackground = true, Name = "tonetest" }.Start();
        }
        static string Fk(string com) { return Devices.Fake && !com.StartsWith("/") && !com.StartsWith("tcp:") ? "file:/tmp/conntest.cat" : com; }
        // USB-D below 30 MHz, FM-D above, for a test; returns how the radio was set, to put it back (null when it can't be asked).
        static CatPtt.RigMode DataModeFor(CatPtt cat)
        {
            if (cat == null || !cat.CanMode) return null;
            var was = cat.ReadMode(); if (was == null) return null;
            double mhz = cat.ReadFreq(); var e = cat.DataMode(mhz >= 30, was);
            if (e != null) { cat.Restore(was); throw new Exception("Nothing was transmitted: " + e); }
            return was;
        }
        public static Dictionary<string, object> Run(Dictionary<string, object> b)
        {
            if (S(b, "test") == "ptt" && WlMail.Busy) return new Dictionary<string, object> { { "test", "ptt" }, { "ok", false }, { "detail", "A Winlink session is running. Try again when it's over." } };
            if (ToneOn) return new Dictionary<string, object> { { "test", S(b, "test") }, { "ok", false }, { "detail", "The transmit tone is on. Stop it first." } };
            string test = S(b, "test"), id = S(b, "id"), port = test == "kiss" ? S(b, "tncCom") : S(b, "pttPort");
            var r = new Dictionary<string, object> { { "test", test } };
            var who = Holder(port, id);
            if (who != null && test != "level") { r["ok"] = false; r["detail"] = port + " belongs to " + who + ", which is running. One device, one connection."; return r; }
            bool paused = false, aprsPaused = false;
            if (id.Length > 0 && id != "aprs" && DataLinks.Running(id)) { DataLinks.Pause(id); paused = true; Thread.Sleep(400); }
            if (id == "aprs") aprsPaused = AprsPause();
            try { Do(test, b, r); }
            catch (Exception ex) { r["ok"] = false; r["detail"] = ex is UnauthorizedAccessException ? (port + " is in use by another program.") : ex.Message; }
            finally
            {
                if (paused) ThreadPool.QueueUserWorkItem(_ => { try { DataLinks.Reload(); } catch (Exception qx) { Noticed.Note(qx); } });
                if (aprsPaused) ThreadPool.QueueUserWorkItem(_ => { try { AprsResume(); } catch (Exception qx) { Noticed.Note(qx); } });
            }
            Log.Write("Connection test (" + test + (id.Length > 0 ? ", " + id : "") + "): " + (!Convert.ToBoolean(r.ContainsKey("ok") ? r["ok"] : false) ? "didn't pass" : r.ContainsKey("warn") ? "needs a look" : "passed") + ". " + S(r, "detail"));
            return r;
        }
        static bool AprsPause()   // the APRS TNC (Dire Wolf or the KISS TNC) runs as one job
        {
            if (!Jobs.TncRunning) return false;
            Jobs.StopTnc(); for (int i = 0; i < 50 && Jobs.TncRunning; i++) Thread.Sleep(100);
            Thread.Sleep(300); return true;
        }
        static void AprsResume() { Jobs.StartTnc(); }
        static void Do(string test, Dictionary<string, object> b, Dictionary<string, object> r)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            if (test == "level")
            {
                string dev = S(b, "adevIn"); if (dev.Length == 0) { r["ok"] = false; r["detail"] = "No sound card chosen."; return; }
                int peak = Levels.Listen(dev, 3000);
                // 3.64.0: too loud: turn the Windows recording level down here, before anything is decoded
                double down = 0; bool lowest = false; string idv = S(b, "id");
                if (RadioLevels.Auto(idv.Length > 0 ? idv : "new"))
                    for (int i = 0; i < 5 && peak > 80; i++)
                    {
                        var x = RecLevel.Change(dev, peak >= 98 ? -6 : Math.Max(-6, 20 * Math.Log10(60.0 / peak))); double by = Convert.ToDouble(x["before"], ci) - Convert.ToDouble(x["db"], ci);
                        if (by < 0.25) { lowest = true; break; }
                        down += by; Thread.Sleep(200); int p2 = Levels.Listen(dev, 1200); if (p2 < 0) break; peak = p2;
                    }
                r["level"] = peak;
                if (peak < 0) { r["ok"] = false; r["detail"] = "Couldn't open " + dev + " (in use by another program, or unplugged)."; return; }
                r["ok"] = true;
                r["detail"] = peak < 2 ? "Nothing heard. Open the radio's squelch or tune to a busy frequency, then test again. If it stays silent, check the cable and the sound card's recording level." : peak > 80 ? "Too loud (" + peak + "%). " + (lowest ? "Windows is already at its lowest recording level. " : "") + "Turn the radio's volume down" + (S(b, "radio") == "d878" ? " to only 1 bar" : "") + ", then test again."
                    : "Hearing the radio (" + peak + "% peak)." + (down > 0 ? " It was too loud, so CommsUnit turned the Windows recording level down " + down.ToString("0.0", ci) + " dB." : "");
                if (peak < 2 || peak > 80) r["warn"] = true;
                return;
            }
            if (test == "kiss")
            {
                string com = S(b, "tncCom"); int baud; int.TryParse(S(b, "tncBaud"), out baud); if (baud <= 0) baud = 9600;
                if (com.Length == 0) { r["ok"] = false; r["detail"] = "No COM port chosen."; return; }
                if (Devices.Fake) { r["ok"] = true; r["frames"] = 0; r["detail"] = com + " opened (test)."; return; }
                using (var sp = Serial.OpenReady(com, baud, 2000))   // 3.46.2: opened like the real connection, or a USB radio sends nothing
                {
                    sp.ReadTimeout = 200;
                    int frames = 0, fend = 0; var until = Mono.Utc.AddSeconds(Math.Max(3, Math.Min(30, Convert.ToInt32(S(b, "secs") == "" ? "10" : S(b, "secs")))));
                    var buf = new byte[512];
                    while (Mono.Utc < until)
                    {
                        int n = 0; try { n = sp.Read(buf, 0, buf.Length); } catch (TimeoutException) { }
                        for (int i = 0; i < n; i++) if (buf[i] == 0xC0) { fend++; if (fend % 2 == 0) frames++; }
                    }
                    r["ok"] = true; r["frames"] = frames; bool own = S(b, "ifc").StartsWith("mobilinkd") || S(b, "ifc") == "tnc-other";   // a TNC of its own, not one in a radio
                    if (frames == 0) r["warn"] = true;
                    r["detail"] = com + " opened" + (frames > 0 ? " and " + frames + " packet" + (frames == 1 ? " came" : "s came") + " in from the TNC."
                        : ", but no packets in 10 seconds. That's normal on a quiet channel. " + (own ? "To hear some, put the radio on a busy frequency with its squelch off and its volume up a little, and check the cable." : "Make sure the radio is in KISS mode."));
                }
                return;
            }
            string method = S(b, "ptt"), proto = S(b, "catProto"), com2 = S(b, "pttPort"); int cb; int.TryParse(S(b, "catBaud"), out cb);
            if (test == "cat")
            {
                if (method != "cat" && S(b, "catPort").Length == 0) { r["ok"] = false; r["detail"] = "This connection has no CAT control."; return; }
                if (S(b, "catPort").Length > 0) com2 = S(b, "catPort");
                var cat = new CatPtt { Protocol = proto, Port = Fk(com2), Baud = proto == "anytone" ? 115200 : cb > 0 ? cb : 19200 }; cat.SetCiv(S(b, "civ"));
                var err = cat.Open(); if (err != null) { r["ok"] = false; r["detail"] = com2 + ": " + err; return; }
                try
                {
                    double mhz = cat.ReadFreq();
                    if (mhz <= 0) { r["ok"] = false; r["detail"] = "The radio didn't answer: " + cat.TuneError; return; }
                    if (proto == "icom") { var rg = cat.TxRanges(); if (rg != null) r["ranges"] = AntTune.Pack(rg); }   // 3.93.0: read without transmitting
                    r["ok"] = true; r["mhz"] = mhz; r["detail"] = "The radio is on " + mhz.ToString("0.000###", ci) + " MHz." + (cat.TuneError != null ? " Note: " + cat.TuneError : "");
                }
                finally { cat.Close(); }
                return;
            }
            if (test == "ptt")
            {
                if (method == "vox" || method == "") { r["ok"] = true; r["detail"] = "VOX: the radio keys itself when CommsUnit sends sound, so there's nothing to test here."; return; }
                if (method == "cat" && proto == "thd75") { r["ok"] = true; r["detail"] = "The radio's own TNC keys it."; return; }
                if (method == "cat")
                {
                    var cat = new CatPtt { Protocol = proto, Port = Fk(com2), Baud = proto == "anytone" ? 115200 : cb > 0 ? cb : 19200 }; cat.SetCiv(S(b, "civ"));
                    var err = cat.Open(); if (err != null) { r["ok"] = false; r["detail"] = com2 + ": " + err; return; }
                    CatPtt.RigMode was = null; string back = null;
                    try { was = DataModeFor(cat); Thread.Sleep(proto == "anytone" ? 1200 : 100); cat.Key(true); Thread.Sleep(1000); }
                    finally { cat.Key(false); Thread.Sleep(150); if (was != null) back = cat.Restore(was); cat.Close(); }
                    if (back != null) { r["ok"] = false; r["detail"] = "Keyed for one second, but " + back; return; }
                }
                else if (!Devices.Fake)
                {
                    using (var sp = new System.IO.Ports.SerialPort(com2))
                    {
                        sp.Open(); sp.RtsEnable = false; sp.DtrEnable = false;
                        try { if (method == "dtr") sp.DtrEnable = true; else sp.RtsEnable = true; Thread.Sleep(1000); }
                        finally { sp.RtsEnable = false; sp.DtrEnable = false; }
                    }
                }
                r["ok"] = true; r["asked"] = true; r["detail"] = "Keyed for one second on " + com2 + ". Did the radio transmit?";
                return;
            }
            r["ok"] = false; r["detail"] = "Unknown test.";
        }
    }

    static class DataLinks
    {
        static readonly Dictionary<string, VaraLink> links = new Dictionary<string, VaraLink>();
        static readonly Dictionary<int, PttOwner> byChannel = new Dictionary<int, PttOwner>();
        static readonly List<PttOwner> owners = new List<PttOwner>();
        static readonly System.Text.RegularExpressions.Regex PttLine = new System.Text.RegularExpressions.Regex(@"^\s*PTT\s+(\d+)\s*=\s*([01])\s*$");
        public static IEnumerable<VaraLink> All() { lock (links) return links.Values.ToList(); }
        public static PttOwner OwnerOf(string connId) { lock (links) return owners.FirstOrDefault(o => o.ConnId == connId); }
        public static VaraLink Get(string key) { VaraLink v; lock (links) links.TryGetValue(key, out v); return v; }
        public static bool NeedDwPttLines { get { lock (links) return byChannel.Count > 0; } }

        // Holds one data radio's push to talk (RTS/DTR on a COM port, or CAT) and lets one program key it at a time.
        public class PttOwner
        {
            public string ConnId, Method, Port, Proto; public int Baud; public string Civ; public int Channel = -1;
            System.IO.Ports.SerialPort sp; CatPtt cat; object holder; public long PacketUntil; public volatile bool Blocked;   // Blocked: a bad SWR, so nothing keys it until the call is over
            // 3.84.0: a radio that only makes calls is opened for a call and let go after it, so WSJT-X and others can have it in
            // between. One that listens all the time (APRS, packet) keeps its port.
            public bool Lazy; readonly object holdGate = new object(); int holds; bool isOpen;
            public const string InUse = "the port is in use by another program";
            public static bool Busy(string why) { return why == InUse; }
            void MakeCat() { if (cat == null) { cat = new CatPtt { Protocol = Proto, Port = Port, Baud = Proto == "anytone" ? 115200 : Baud > 0 ? Baud : 19200 }; cat.SetCiv(Civ); } }
            public void Later() { Lazy = true; MakeCat(); }   // what the radio can do is known without opening its port
            public string Open() { lock (holdGate) { if (isOpen) return null; var e = OpenNow(); isOpen = e == null; return e; } }
            // For a call, or for listening to a channel: null, or why the radio can't be used. Every Hold needs a Free.
            public string Hold() { lock (holdGate) { var e = Open(); if (e == null) holds++; return e; } }
            public void Free() { lock (holdGate) { if (holds > 0) holds--; if (holds == 0 && Lazy) Close(); } }
            // Nobody holds it and no modem is open on this radio: let go
            public void LetGo() { lock (holdGate) { if (Lazy && isOpen && holds == 0 && holder == null && !All().Any(v => v.ConnId == ConnId && (v.Ready || v.InUse))) Close(); } }
            string OpenNow()
            {
                try
                {
                    if (Devices.Fake && File.Exists(Path.Combine(Program.AppDataDir, "port-busy.txt"))) return InUse;   // for the checks
                    if (Method == "cat") { MakeCat(); return cat.Open(); }
                    if (Method == "rts" || Method == "dtr")
                    {
                        if (Devices.Fake) return null;
                        sp = new System.IO.Ports.SerialPort(Port); sp.Open(); try { sp.RtsEnable = false; sp.DtrEnable = false; } catch (Exception qx) { Noticed.Note(qx); }
                    }
                    return null;
                }
                catch (Exception ex) { return ex is UnauthorizedAccessException ? InUse : ex.Message; }
            }
            public void Close() { isOpen = false; try { if (sp != null) sp.RtsEnable = sp.DtrEnable = false; } catch (Exception qx) { Noticed.Note(qx); } Serial.Drop(sp); sp = null; try { if (cat != null) cat.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
            public bool CanTune { get { return cat != null && cat.CanTune; } }
            public bool Tune(double mhz) { return cat != null && cat.Tune(mhz); }
            public string TuneError { get { return cat == null ? null : cat.TuneError; } }
            public CatPtt Cat { get { return cat; } }
            // who: the VARA link or "dw" (Dire Wolf's packet channel). While one holds the radio the other is refused.
            public bool Key(object who, bool on)
            {
                if (on && Lazy) { var e = Open(); if (e != null) { Log.Write("The radio wasn't keyed: " + e); return false; } }
                lock (this)
                {
                    if (on && Blocked) return false;
                    if (on && holder != null && holder != who) return false;
                    var dl = who as VaraLink;
                    if (on && dl == null && All().Any(v => v.ConnId == ConnId && v.Connected)) return false;   // a VARA session owns the radio
                    holder = on ? who : null;
                    if (sp != null) { if (Method == "rts") sp.RtsEnable = on; else sp.DtrEnable = on; }
                    if (cat != null) cat.Key(on);
                    Events.Publish(new Dictionary<string, object> { { "type", "conn" }, { "key", ConnId }, { "ptt", on }, { "ts", Jobs.Now() } });
                    return true;
                }
            }
        }

        // 3.33: connections are started and stopped one by one. Saving restarts only the connections that changed.
        static readonly Dictionary<string, DwCopy> copies = new Dictionary<string, DwCopy>();
        static readonly Dictionary<string, TncConn> tncs = new Dictionary<string, TncConn>();
        public static TncConn TncOf(string connId) { TncConn d; lock (links) tncs.TryGetValue(connId ?? "", out d); return d; }
        public static List<TncConn> Tncs() { lock (links) return tncs.Values.OrderBy(x => x.Index).ToList(); }
        // A connection's packet port: its own Dire Wolf, or its KISS TNC.
        public static bool PacketReady(string connId, out int agw, out string detail)
        {
            var d = CopyOf(connId); if (d != null) { agw = d.AgwPort; detail = d.Detail; return d.Ready; }
            var t = TncOf(connId); if (t != null) { agw = t.AgwPort; detail = t.Detail; return t.Ready; }
            agw = 0; detail = "it isn't running."; return false;
        }
        static readonly Dictionary<string, string> sigs = new Dictionary<string, string>();
        static readonly Dictionary<string, int> index = new Dictionary<string, int>();
        public static List<DwCopy> Copies() { lock (links) return copies.Values.OrderBy(x => x.Index).ToList(); }
        public static DwCopy CopyOf(string connId) { DwCopy d; lock (links) copies.TryGetValue(connId ?? "", out d); return d; }
        static string FullSig(Dictionary<string, object> c, string call)
        {
            var m = Connections.Has(c, "packet") ? "p" : ""; foreach (var k in new[] { "varafm", "varahf", "ardop" }) if (Connections.Has(c, k)) m += k;
            return m + "|" + DwCopy.Signature(c, call) + "|" + string.Join("|", new[] { "fmExe", "hfExe", "fmPort", "hfPort", "fmSystem", "iface", "tncCom", "tncBaud" }.Select(k => Connections.S(c, k))) + "|" + KeepVara(c) + (Connections.Has(c, "ardop") ? "|" + string.Join("|", new[] { "ardopExe", "ardopBw", "ardopDrive" }.Select(k => Connections.S(c, k))) + "|" + ArdopCopy.Find() : "");
        }
        // "Keep VARA running so other stations can call me" (off unless it's ticked)
        static bool KeepVara(Dictionary<string, object> c) { var v = Connections.S(c, "varaKeep"); return v == "True" || v == "true" || v == "1"; }
        public static void Reload()
        {
            var call = (Station.Call() ?? "N0CALL").ToUpperInvariant();
            var list = Connections.List().Where(c => Connections.S(c, "id").Length > 0).ToList();
            var want = new Dictionary<string, string>(); foreach (var c in list) want[Connections.S(c, "id")] = FullSig(c, call);
            List<string> gone; lock (links) gone = sigs.Keys.Where(id => !want.ContainsKey(id) || want[id] != sigs[id]).ToList();
            foreach (var id in gone) StopConn(id);
            foreach (var c in list) { string id = Connections.S(c, "id"); bool have; lock (links) have = sigs.ContainsKey(id); if (!have && !DeviceWatch.IsLost(id)) StartConn(c, call, want[id]); }
            lock (links) foreach (var c in list) { DwCopy d; TncConn tn; if (tncs.TryGetValue(Connections.S(c, "id"), out tn)) tn.Name = Connections.S(c, "name"); if (copies.TryGetValue(Connections.S(c, "id"), out d)) d.Name = Connections.S(c, "name"); foreach (var v in links.Values.Where(v => v.ConnId == Connections.S(c, "id"))) v.Name = Connections.S(c, "name"); }
            Agw.SetCopies(Copies(), Tncs());
        }
        public static bool Running(string id) { lock (links) return sigs.ContainsKey(id ?? ""); }
        public static void Pause(string id) { StopConn(id); }   // 3.39: for a quick test; Reload starts it again
        static void StopConn(string id)
        {
            List<VaraLink> ls; DwCopy d; PttOwner o; TncConn tn;
            lock (links)
            {
                tncs.TryGetValue(id, out tn); tncs.Remove(id);
                ls = links.Values.Where(v => v.ConnId == id).ToList(); foreach (var v in ls) links.Remove(v.Key);
                copies.TryGetValue(id, out d); copies.Remove(id);
                o = owners.FirstOrDefault(x => x.ConnId == id); if (o != null) owners.Remove(o);
                sigs.Remove(id);
            }
            foreach (var v in ls) try { v.Stop(); } catch (Exception qx) { Noticed.Note(qx); }
            if (d != null) try { d.Stop(); } catch (Exception qx) { Noticed.Note(qx); }
            if (tn != null) try { tn.Stop(); } catch (Exception qx) { Noticed.Note(qx); }
            if (o != null) try { o.Close(); } catch (Exception qx) { Noticed.Note(qx); }
        }
        static void StartConn(Dictionary<string, object> c, string call, string sig)
        {
            string id = Connections.S(c, "id"), nm = Connections.S(c, "name");
            int k; lock (links) { if (!index.TryGetValue(id, out k)) { k = 1; while (index.ContainsValue(k)) k++; index[id] = k; } }
            if (Connections.S(c, "iface") == "tnc")
            {
                int bd2; int.TryParse(Connections.S(c, "tncBaud"), out bd2);
                if (Connections.S(c, "ptt") == "cat" && Connections.S(c, "pttPort").Length > 0)   // 3.39: the TH-D74/D75's tuning port
                {
                    var to = new PttOwner { ConnId = id, Method = "cat", Port = Connections.S(c, "pttPort"), Proto = "thd75", Baud = 9600 };
                    var terr = to.Open(); if (terr != null) Log.Write("Connection " + nm + ": tuning port " + to.Port + " failed: " + terr);
                    lock (links) owners.Add(to);
                }
                var t = new TncConn { ConnId = id, Name = nm, Index = k, Com = Connections.S(c, "tncCom"), Baud = bd2, TxDelay = Ports.Ms(c, "txDelay", 2550), TxTail = Ports.Ms(c, "txTail", 2550), AgwPort = Ports.Std == id ? 8000 : Ports.Base + 10 * k, Sig = sig };
                lock (links) { tncs[id] = t; sigs[id] = sig; } t.Start(); return;
            }
            var owner = new PttOwner { ConnId = id, Method = Connections.S(c, "ptt"), Port = Connections.S(c, "pttPort"), Proto = Connections.S(c, "catProto"), Civ = Connections.S(c, "civ") };
            int bd; int.TryParse(Connections.S(c, "catBaud"), out bd); owner.Baud = bd;
            if (owner.Method == "rts" || owner.Method == "dtr" || owner.Method == "cat")
            {
                bool calls = owner.Method == "cat" && (owner.Proto == "icom" || owner.Proto == "kenwood" || owner.Proto == "yaesu") && !Connections.Has(c, "packet") && !KeepVara(c);
                string err = null; if (calls) owner.Later(); else err = owner.Open(); if (err != null) Log.Write("Connection " + nm + ": push to talk on " + owner.Port + " failed: " + err);
                lock (links) owners.Add(owner);
            }
            var ptt = owner.Method == "vox" || owner.Method == "" ? null : owner;
            if (Connections.Has(c, "packet"))
            {
                bool std = Ports.Std == id;
                var d = new DwCopy { ConnId = id, Name = nm, Index = k, AgwPort = std ? 8000 : Ports.Base + 10 * k, KissPort = std ? 8001 : 0, Ptt = ptt, Sig = sig };
                try { d.Write(c, call); lock (links) copies[id] = d; d.Start(); }
                catch (Exception ex) { Log.Write("Dire Wolf for " + nm + ": " + ex.Message); }
            }
            foreach (var kind in new[] { "fm", "hf" })
            {
                if (!Connections.Has(c, kind == "fm" ? "varafm" : "varahf")) continue;
                string exe = Connections.S(c, kind + "Exe"), fm = kind == "fm" && exe.Length == 0 ? VaraCopy.NormFm(Connections.S(c, "fmSystem")) : ""; int port;
                if (exe.Length > 0) { if (!int.TryParse(Connections.S(c, kind + "Port"), out port) || port <= 0) port = 8300; }   // a copy you made yourself, as before 3.33
                else
                {
                    port = Ports.VaraBase + 10 * k + (kind == "hf" ? 5 : 0);
                    try { exe = VaraCopy.Make(id, kind, port, Connections.S(c, "adevIn"), Connections.S(c, "adevOut")) ?? ""; if (exe.Length > 0) VaraCopy.SetFm(Path.GetDirectoryName(exe), fm); } catch (Exception ex) { Log.Write("VARA " + kind.ToUpperInvariant() + " for " + nm + ": couldn't make its copy: " + ex.Message); exe = ""; }
                }
                var v = new VaraLink { ConnId = id, Kind = kind, Name = nm, Exe = exe, Port = port, Call = call, Ptt = ptt, FmSystem = fm, OnDemand = !KeepVara(c) };
                if (v.OnDemand) v.ListenWanted = false;
                lock (links) links[v.Key] = v;
                if (v.OnDemand) { if (v.CanOpen) v.Idle(); else { v.State = "error"; v.LastError = "VARA " + kind.ToUpperInvariant() + " isn't installed (or CommsUnit can't find it)"; } }
                else v.Start();
            }
            if (Connections.Has(c, "ardop"))
            {
                int dr; if (!int.TryParse(Connections.S(c, "ardopDrive"), out dr)) dr = 100; string own = Connections.S(c, "ardopExe"), exe = ""; int port = Ports.VaraBase + 10 * k + 8;
                try { exe = ArdopCopy.Make(id, own, port, call, Connections.S(c, "adevIn"), Connections.S(c, "adevOut"), dr) ?? ""; } catch (Exception ex) { Log.Write("ARDOP for " + nm + ": couldn't make its copy: " + ex.Message); }
                var v = new ArdopLink { ConnId = id, Kind = "ardop", Name = nm, Exe = exe, Own = own, Port = port, Call = call, Ptt = ptt, AdevIn = Connections.S(c, "adevIn"), AdevOut = Connections.S(c, "adevOut"), Bw = Connections.S(c, "ardopBw"), Drive = dr, OnDemand = true, ListenWanted = false };
                lock (links) links[v.Key] = v;
                if (v.CanOpen) v.Idle(); else { v.State = "error"; v.LastError = "there's no ARDOP modem on this computer. Press Change to get one"; }
            }
            lock (links) sigs[id] = sig;
        }
        public static void StopAll()
        {
            List<string> ids; lock (links) ids = sigs.Keys.ToList();
            foreach (var id in ids) StopConn(id);
            List<VaraLink> ls; List<PttOwner> os; lock (links) { ls = links.Values.ToList(); os = owners.ToList(); links.Clear(); owners.Clear(); byChannel.Clear(); }
            foreach (var l in ls) try { l.Stop(); } catch (Exception qx) { Noticed.Note(qx); }
            foreach (var o in os) try { o.Close(); } catch (Exception qx) { Noticed.Note(qx); }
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
                o.PacketUntil = Mono.Ms + 60000;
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
        public static void Init() { tick = new Timer(_ => { try { Tick(); } catch (Exception qx) { Noticed.Note(qx); } }, null, 5000, 5000); try { Reload(); } catch (Exception ex) { Log.Write("Connections: " + ex.Message); } }
        static void Tick()
        {
            long now = Mono.Ms; List<PttOwner> os; lock (links) os = owners.ToList();
            foreach (var a in All().OfType<ArdopLink>()) a.Watch();
            foreach (var v in All().Where(x => x.OnDemand && x.Ready && !x.InUse && now - x.LastUse > 60000)) v.Release();   // after a station call
            foreach (var o in os) o.LetGo();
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

    // 3.28/3.29: Winlink on the APRS radio. For the session all APRS transmitting stops (CommsUnit holds its own sends;
    // Dire Wolf is restarted without its own only when it still has some), the radio is tuned to the gateway over CAT,
    // then tuned back and APRS comes on again. VARA FM (3.29): Dire Wolf is stopped so VARA can have the sound card,
    // CommsUnit holds the radio's COM port for tuning and push to talk, and starts Dire Wolf again afterwards.
    // Before a session starts, a note is saved: if CommsUnit stops mid-session, the next start keeps APRS off and puts
    // the radio back by itself. If the radio can't be put back, APRS stays off (even across restarts) until it is.
    static class RadioShare
    {
        public static volatile bool Quiet = Settings.Get("wlAprsHeld") != null;
        public static volatile bool InSession;
        public static string Held { get { return Settings.Get("wlAprsHeld"); } set { Settings.Set("wlAprsHeld", value); } }
        public static bool On { get { return Settings.Get("wlAprsShare") == "1"; } }
        public static bool VaraOn { get { return Settings.Get("wlAprsVara") == "1"; } }
        public static double Back
        {
            get { double v; return double.TryParse(Settings.Get("wlAprsFreq") ?? "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v >= 28 && v < 1300 ? v : 144.390; }
        }
        public static string BackText { get { return Back.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz"; } }
        public static bool CanTune { get { if (KissTnc.Enabled) return KissTnc.TunePort.Length > 0; var c = Jobs.AprsCat; if (c != null) return c.CanTune; var k = CatPtt.ForConfig(Jobs.TncConfPath()); return k != null && k.CanTune; } }
        // 3.31: a KISS TNC radio (Bluetooth HT and the like) has no CAT here: APRS pauses, you tune it, and say when it's back
        public static bool Manual { get { return false; } }   // 3.32: no sharing by hand
        public static void Pause()
        {
            lock (gate) { Quiet = true; Held = "Waiting for you to put " + Connections.AprsName + " back on " + BackText + "."; }
            Log.Write("Winlink on " + Connections.AprsName + ": APRS transmitting paused while you tune the radio by hand"); Pub();
        }
        public static int Channel { get { var c = Jobs.AprsCat; return c != null ? c.Channel : 0; } }
        public static int VaraPort { get { int p; return int.TryParse(Settings.Get("wlAprsVaraPort"), out p) && p > 1024 && p < 65000 ? p : Ports.VaraBase; } }   // 3.47.1: CommsUnit's own range, out of the way of the VARA you installed
        public static string VaraDir { get { return Path.Combine(Program.AppDataDir, "vara-aprs"); } }
        public static string VaraFm { get { return VaraCopy.NormFm(Settings.Get("wlAprsVaraFm")); } }
        public static string VaraExe { get { return Path.Combine(VaraDir, "VARAFM.exe"); } }
        public static bool VaraReady { get { return Devices.Fake || File.Exists(VaraExe) || Connections.FindVara("fm") != null; } }
        public static string Mode;   // "packet" or "vara" while a session runs
        static bool restarted; static VaraLink vlink; static DataLinks.PttOwner owner;
        static readonly object gate = new object();
        static void Pub() { Events.Publish(new Dictionary<string, object> { { "type", "aprsShare" }, { "quiet", Quiet }, { "held", InSession ? null : Held }, { "mode", InSession ? Mode : null }, { "name", Connections.AprsName }, { "manual", Manual } }); }

        // A copy of VARA FM just for the APRS radio, with its own settings, so the VARA FM you use yourself is left alone.
        // 3.47.1: made and kept up to date by CommsUnit like the other connections' copies: its ports, the APRS radio's
        // sound card, and no push to talk port of its own (it kept the installed VARA's, and failed on "Unable to open
        // radio serial port"). Done before every start, so a copy made earlier is put right too.
        public static string Prepare()
        {
            if (Devices.Fake && !Program.IsWindows && Connections.FindVara("fm") == null) return VaraExe;   // tests
            lock (copyGate)
            {
                string adIn, adOut; Connections.AprsCards(out adIn, out adOut); string exe = null;
                if (!CopyRunning())
                {
                    try { exe = VaraCopy.MakeIn(VaraDir, "aprs", "fm", VaraPort, adIn, adOut); }
                    catch (Exception ex) { Log.Write("VARA FM for the APRS radio: couldn't refresh its copy: " + ex.Message); }
                    if (exe != null && !string.Equals(exe, VaraExe, StringComparison.OrdinalIgnoreCase)) File.Copy(exe, VaraExe, true);
                    if (exe == null && File.Exists(VaraExe)) VaraCopy.Setup(VaraDir, "fm", VaraPort, adIn, adOut);
                    if (File.Exists(VaraExe)) VaraCopy.SetFm(VaraDir, VaraFm);
                }
                if (!File.Exists(VaraExe)) throw new Exception("VARA FM isn't installed (or CommsUnit can't find it). Install it from rosmodem.wordpress.com, then try again.");
                return VaraExe;
            }
        }
        static readonly object copyGate = new object();
        static bool CopyRunning()
        {
            if (Devices.Fake) return false;
            try { return Process.GetProcessesByName("VARAFM").Any(p => { try { return string.Equals(p.MainModule.FileName, VaraExe, StringComparison.OrdinalIgnoreCase); } catch { return false; } }); } catch { return false; }
        }
        public static string SetupVara(bool open)
        {
            if (InSession) throw new Exception("A Winlink session is using it right now.");
            if (open && CopyRunning()) return "The APRS radio's VARA FM is already open. Look for it on the taskbar.";
            Prepare();
            if (!open) return "VARA FM for the APRS radio is ready.";
            if (!Devices.Fake) Process.Start(new ProcessStartInfo(VaraExe) { WorkingDirectory = VaraDir, UseShellExecute = true });
            return "Opened the APRS radio's VARA FM. CommsUnit has set its ports and sound card and turned its push to talk off. Close it when you're done.";
        }

        public static VaraLink Begin(double mhz, bool vara)
        {
            lock (gate)
            {
                InSession = true; Mode = vara ? "vara" : "packet"; restarted = false; vlink = null; owner = null;
                Held = "A Winlink session on the APRS radio was running when CommsUnit stopped, so APRS stays off until the radio is back on " + BackText + ".";
                Quiet = true; Pub();
                Log.Write("Winlink on " + Connections.AprsName + " (the APRS connection)" + (vara ? " by VARA FM" : "") + ": APRS transmitting is off for the session");
                if (vara)
                {
                    KillCopy(); Prepare();   // one left open for its settings would still have the old ones
                    var k = CatPtt.ForConfig(Jobs.TncConfPath()); if (k == null || !k.CanTune) throw new Exception("The APRS radio needs CAT push to talk so CommsUnit can tune and key it for VARA.");
                    foreach (var l in DataLinks.All().Where(l => l.Kind == "fm" && (l.Port == VaraPort || l.Port + 1 == VaraPort || l.Port == VaraPort + 1)))
                        throw new Exception("VARA FM on " + l.Name + " uses TCP port " + l.Port + ". Give the APRS radio's VARA FM another port in its settings, and the same port in Configuration > Radios and feeds.");
                    Jobs.StopTnc(); for (int i = 0; i < 100 && Jobs.TncRunning; i++) Thread.Sleep(100);
                    if (Jobs.TncRunning) throw new Exception("Dire Wolf didn't stop, so VARA can't have the sound card.");
                    Thread.Sleep(1000);   // the sound card and COM port are free a moment after Dire Wolf exits
                    owner = new DataLinks.PttOwner { ConnId = "aprs", Method = "cat", Port = k.Port, Proto = k.Protocol, Baud = k.Baud, Civ = k.CivHex };
                    var err = owner.Open(); if (err != null) throw new Exception("Couldn't open the APRS radio's COM port " + k.Port + ": " + err);
                    if (!owner.Tune(mhz)) throw new Exception("The APRS radio wasn't tuned, so nothing was sent. " + (owner.TuneError ?? "Check its CAT settings."));
                    vlink = new VaraLink { ConnId = "aprs", Kind = "fm", Name = "the APRS radio", Exe = VaraExe, Port = VaraPort, Call = (Station.Call() ?? "N0CALL").ToUpperInvariant(), Ptt = owner, ListenWanted = false };
                    vlink.Start();
                    for (int i = 0; i < 60 && !vlink.Ready && vlink.State != "error"; i++) Thread.Sleep(500);
                    if (!vlink.Ready) throw new Exception("VARA FM for the APRS radio didn't start: " + (vlink.LastError.Length > 0 ? vlink.LastError : "no answer on port " + VaraPort));
                    return vlink;
                }
                if (!KissTnc.Enabled && DwConf.HasOwnTx(Jobs.TncConfPath()))
                {
                    restarted = true;
                    Jobs.RestartTnc("Winlink on the APRS radio: Dire Wolf without its own beacons, digipeating or igate transmit");
                    for (int i = 0; i < 150 && !(Jobs.TncRunning && Jobs.AprsCat != null && Agw.Port != 0); i++) Thread.Sleep(100);
                    Thread.Sleep(2500);
                }
                var cat = Jobs.AprsCat;
                if (cat == null || !cat.CanTune) throw new Exception("The APRS radio's CAT control isn't running, so nothing was sent. Check APRS is running.");
                if (!cat.Tune(mhz)) throw new Exception("The APRS radio wasn't tuned, so nothing was sent. " + (cat.TuneError ?? "Check its CAT settings."));
                Thread.Sleep(1000);
                return null;
            }
        }

        // After the session (or a failed start): back to the APRS frequency, then APRS on again. Returns null when it worked.
        public static string End()
        {
            lock (gate)
            {
                string err = null;
                try
                {
                    if (Mode == "vara" && InSession)
                    {
                        if (vlink != null) { try { vlink.Stop(); } catch (Exception qx) { Noticed.Note(qx); } vlink = null; KillCopy(); }
                        if (owner != null) { if (!owner.Tune(Back)) err = owner.TuneError ?? "the radio didn't answer."; owner.Close(); owner = null; }
                        Thread.Sleep(800);
                        if (err == null) { Held = null; Quiet = false; }
                        else Hold(err);
                        Jobs.StartTnc();   // receiving again either way; it starts without transmitting while APRS is held
                    }
                    else
                    {
                        var cat = Jobs.AprsCat;
                        if (cat == null) err = "Dire Wolf (and with it the CAT control) isn't running.";
                        else if (!cat.Tune(Back)) err = cat.TuneError ?? "the radio didn't answer.";
                        if (err != null) Hold(err);
                        else { Held = null; Quiet = false; if (restarted) Jobs.RestartTnc("Winlink session over: APRS back on " + BackText); }
                    }
                }
                finally { InSession = false; Mode = null; restarted = false; }
                if (err == null) Log.Write("Winlink on " + Connections.AprsName + ": back on " + BackText + ", APRS transmitting is on again");
                Pub();
                return err == null ? null : Held;
            }
        }
        static void Hold(string why)
        {
            Held = "The APRS radio couldn't be put back on " + BackText + ": " + why; Quiet = true;
            Log.Write("Winlink on the APRS radio: " + Held + " APRS transmitting stays off until it is.");
            Events.Publish(new Dictionary<string, object> { { "type", "toast" }, { "text", Held + " APRS transmitting stays off. Put the radio back on " + BackText + ", then click Try again on the Winlink page." }, { "error", true } });
        }
        // the copy of VARA FM is CommsUnit's own: one left running by a crash is closed so the sound card is free
        static void KillCopy()
        {
            if (Devices.Fake) return;
            try { foreach (var p in Process.GetProcessesByName("VARAFM")) { try { if (string.Equals(p.MainModule.FileName, VaraExe, StringComparison.OrdinalIgnoreCase)) { p.CloseMainWindow(); if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(2000); } } } catch (Exception qx) { Noticed.Note(qx); } } } catch (Exception qx) { Noticed.Note(qx); }
        }

        // "Try again", and by itself whenever Dire Wolf starts while APRS is held (after a failed return or a crash)
        public static string Retry()
        {
            if (!Quiet || InSession) return null;
            if (Manual) { lock (gate) { Held = null; Quiet = false; } Log.Write("Winlink on " + Connections.AprsName + ": back on " + BackText + " (you said so), APRS transmitting is on again"); Pub(); return null; }
            KillCopy();
            if (!Jobs.TncRunning) { Jobs.StartTnc(); for (int i = 0; i < 150 && Jobs.AprsCat == null; i++) Thread.Sleep(100); Thread.Sleep(1500); }
            lock (gate)
            {
                var cat = Jobs.AprsCat; string err = cat == null ? (KissTnc.Enabled ? "The radio's CAT port isn't open." : "Dire Wolf (and with it the CAT control) isn't running.") : !cat.Tune(Back) ? (cat.TuneError ?? "the radio didn't answer.") : null;
                if (err != null) { Hold(err); Pub(); return Held; }
                Held = null; Quiet = false; Log.Write("Winlink on " + Connections.AprsName + ": back on " + BackText + ", APRS transmitting is on again");
                if (!KissTnc.Enabled && DwConf.HasOwnTx(Jobs.TncConfPath())) Jobs.RestartTnc("APRS back on " + BackText);
                Pub(); return null;
            }
        }
        // 3.76.0: the radio was taken out, so there's nothing left to put back on the APRS frequency
        public static void Forget() { lock (gate) { if (InSession) return; Held = null; Quiet = false; } Pub(); }
        static int autoTries;
        public static void OnCatReady()
        {
            if (!Quiet || InSession || Held == null || autoTries >= 3) return;
            autoTries++;
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(4000); try { if (Retry() == null) { autoTries = 0; Log.Write("Winlink on the APRS radio: put the radio back by itself after a restart"); } } catch (Exception qx) { Noticed.Note(qx); } });
        }

        public static Dictionary<string, object> Status()
        {
            return new Dictionary<string, object> { { "name", Connections.AprsName }, { "manual", Manual }, { "on", On }, { "vara", VaraOn }, { "varaReady", VaraReady }, { "varaPort", VaraPort }, { "varaFm", VaraFm }, { "varaFmNow", VaraCopy.FmNow(VaraDir) }, { "can", CanTune }, { "tnc", Jobs.TncRunning }, { "freq", Back }, { "quiet", Quiet }, { "held", InSession ? null : Held }, { "mode", InSession ? Mode : null } };
        }
    }

    // 3.31: AX.25 connected mode for a KISS TNC (Bluetooth TNCs, a UV-PRO, Mobilinkd, TH-D74/D75...). A KISS TNC only
    // moves frames; this does what Dire Wolf does in software: connect, number and acknowledge frames, resend what
    // wasn't heard, and disconnect (AX.25 v2.0, modulo 8). Programs reach it the way they reach Dire Wolf, over AGWPE,
    // so Pat runs Winlink packet over the TNC and the packet terminal works too.
    class Ax25Link
    {
        public string Me, Peer; public string[] Via = new string[0]; public int Port;
        public string State = "off";   // off, connecting, up, closing
        int vs, vr, va, retries, lastRej = -1; DateTime lastRejAt; bool remoteBusy, rejSent; DateTime t1Due = DateTime.MaxValue, ackDue = DateTime.MaxValue;
        readonly Queue<byte[]> queue = new Queue<byte[]>(); readonly Dictionary<int, byte[]> sent = new Dictionary<int, byte[]>();
        public Action<string, byte[]> Up;   // ("C"|"D"|"d", data) to the AGWPE client
        public const int Window = 4, Paclen = 128, N2 = 10;
        public object Owner;
        public readonly object Gate = new object();
        int T1ms { get { return 4000 + 4000 * Via.Length; } }
        public int Outstanding { get { lock (Gate) return queue.Count + sent.Count; } }

        // ---- addresses
        public static byte[] Addr(string call, bool cBit, bool last, bool hBit = false)
        {
            var p = call.ToUpperInvariant().Split('-'); string c = p[0].PadRight(6).Substring(0, 6); int ssid = p.Length > 1 ? int.Parse(p[1]) & 15 : 0;
            var b = new byte[7]; for (int i = 0; i < 6; i++) b[i] = (byte)(c[i] << 1);
            b[6] = (byte)(0x60 | (ssid << 1) | (cBit || hBit ? 0x80 : 0) | (last ? 1 : 0)); return b;
        }
        public static string Call(byte[] f, int at)
        {
            var sb = new StringBuilder(); for (int i = 0; i < 6; i++) { char ch = (char)(f[at + i] >> 1); if (ch != ' ') sb.Append(ch); }
            int ssid = (f[at + 6] >> 1) & 15; return ssid > 0 ? sb + "-" + ssid : sb.ToString();
        }
        public static bool Same(string a, string b)
        {
            Func<string, string> n = x => { x = (x ?? "").Trim().ToUpperInvariant(); return x.EndsWith("-0") ? x.Substring(0, x.Length - 2) : x; };
            return n(a) == n(b);
        }
        byte[] Frame(bool command, byte ctl, byte[] info, bool withPid)
        {
            var ms = new MemoryStream();
            ms.Write(Addr(Peer, command, false), 0, 7);
            ms.Write(Addr(Me, !command, Via.Length == 0), 0, 7);
            for (int i = 0; i < Via.Length; i++) ms.Write(Addr(Via[i], false, i == Via.Length - 1), 0, 7);
            ms.WriteByte(ctl); if (withPid) ms.WriteByte(0xF0); if (info != null) ms.Write(info, 0, info.Length);
            return ms.ToArray();
        }
        public Func<byte[], bool> TxRaw;
        void Tx(byte[] f) { try { if (TxRaw != null) TxRaw(ObjectBeacons.Kiss(f)); else { var k = KissTnc.Current; if (k != null) k.SendRaw(ObjectBeacons.Kiss(f)); } } catch (Exception ex) { Log.Write("AX.25: couldn't send to the TNC: " + ex.Message); } }
        void U(bool cmd, byte ctl) { Tx(Frame(cmd, ctl, null, false)); }
        void S(bool cmd, int type, bool pf) { Tx(Frame(cmd, (byte)((vr << 5) | (pf ? 0x10 : 0) | type), null, false)); ackDue = DateTime.MaxValue; }

        // ---- from the AGWPE client
        public void Connect()
        {
            lock (Gate) { State = "connecting"; retries = 0; vs = vr = va = 0; sent.Clear(); queue.Clear(); U(true, 0x3F); t1Due = Mono.Utc.AddMilliseconds(T1ms); }
            Log.Write("AX.25: connecting to " + Peer + (Via.Length > 0 ? " via " + string.Join(",", Via) : "") + " on the KISS TNC");
        }
        public void Send(byte[] data)
        {
            lock (Gate)
            {
                for (int i = 0; i < data.Length; i += Paclen) { var c = new byte[Math.Min(Paclen, data.Length - i)]; Array.Copy(data, i, c, 0, c.Length); queue.Enqueue(c); }
                Pump();
            }
        }
        public void Disconnect()
        {
            lock (Gate)
            {
                if (State == "off") { Up("d", Encoding.ASCII.GetBytes("*** DISCONNECTED From Station " + Peer + "\r")); return; }
                // 3.46.2: a call nobody answered ends now, with one sign-off in case it was heard (as Dire Wolf does), not a
                // round of retries. Asking again while a sign-off waits for its answer gives up on the answer.
                if (State == "connecting") { U(true, 0x53); Down("the call was stopped"); return; }
                if (State == "closing") { Down("disconnected"); return; }
                State = "closing"; retries = 0; queue.Clear(); U(true, 0x53); t1Due = Mono.Utc.AddMilliseconds(T1ms);
            }
        }
        void Pump()
        {
            if (State != "up" || remoteBusy) return;
            while (queue.Count > 0 && sent.Count < Window)
            {
                var info = queue.Dequeue(); sent[vs] = info;
                Tx(Frame(true, (byte)((vr << 5) | (vs << 1)), info, true)); ackDue = DateTime.MaxValue;
                vs = (vs + 1) & 7;
                if (t1Due == DateTime.MaxValue) t1Due = Mono.Utc.AddMilliseconds(T1ms);
            }
        }
        void Down(string why)
        {
            State = "off"; t1Due = ackDue = DateTime.MaxValue; queue.Clear(); sent.Clear();
            Log.Write("AX.25: " + Peer + " " + why);
            Up("d", Encoding.ASCII.GetBytes("*** DISCONNECTED " + (why.StartsWith("retry") ? "RETRYOUT With " : "From Station ") + Peer + "\r"));
        }
        void Acked(int nr)
        {
            // everything before N(R) has been heard
            bool any = false;
            while (va != nr && sent.ContainsKey(va)) { sent.Remove(va); va = (va + 1) & 7; any = true; }
            if (any) { retries = 0; t1Due = sent.Count > 0 ? Mono.Utc.AddMilliseconds(T1ms) : DateTime.MaxValue; }
        }
        void Resend(int from)
        {
            int n = from; var keys = new List<int>(); while (n != vs) { if (sent.ContainsKey(n)) keys.Add(n); n = (n + 1) & 7; }
            foreach (var k in keys) Tx(Frame(true, (byte)((vr << 5) | (k << 1)), sent[k], true));
            t1Due = Mono.Utc.AddMilliseconds(T1ms);
        }

        // ---- from the radio: a frame between Peer and Me
        public void Heard(byte[] f, int ctlAt, bool command)
        {
            lock (Gate)
            {
                byte ctl = f[ctlAt]; bool pf = (ctl & 0x10) != 0;
                if ((ctl & 1) == 0)   // I frame
                {
                    if (State != "up") { if (command && State == "off") U(false, 0x1F); return; }
                    int ns = (ctl >> 1) & 7, nr = (ctl >> 5) & 7; Acked(nr);
                    if (ns == vr)
                    {
                        int at = ctlAt + 2; var info = new byte[Math.Max(0, f.Length - at)]; Array.Copy(f, at, info, 0, info.Length);
                        vr = (vr + 1) & 7; rejSent = false;
                        if (info.Length > 0) Up("D", info);
                        if (pf) S(false, 0x01, true); else if (ackDue == DateTime.MaxValue) ackDue = Mono.Utc.AddMilliseconds(1200);
                    }
                    else
                    {
                        int ahead = (ns - vr) & 7;
                        if (ahead < 1 || ahead > Window - 1) S(false, 0x01, pf);   // heard it before: our ack was lost, so say it again
                        else if (!rejSent) { rejSent = true; S(false, 0x09, pf); }  // a gap: ask once for what's missing
                        else if (pf) S(false, 0x01, true);
                    }
                    Pump(); return;
                }
                if ((ctl & 3) == 1)   // S frame
                {
                    if (State != "up") return;
                    int type = ctl & 0x0F, nr = (ctl >> 5) & 7;
                    Acked(nr);
                    if (type == 0x05) remoteBusy = true; else remoteBusy = false;
                    if (type == 0x09 && !(lastRej == nr && (Mono.Utc - lastRejAt).TotalMilliseconds < T1ms / 2)) { lastRej = nr; lastRejAt = Mono.Utc; Resend(va); }   // REJ: go back to the first frame not heard (once per gap)
                    if (command && pf) S(false, 0x01, true);
                    else if (!command && pf && sent.Count > 0 && type != 0x09) Resend(va);
                    Pump(); return;
                }
                int u = ctl & 0xEF;   // U frame
                if (u == 0x2F || u == 0x6F)   // SABM, SABME (answered as v2.0 by refusing SABME)
                {
                    if (u == 0x6F) { U(false, (byte)(0x0F | (pf ? 0x10 : 0))); return; }
                    if (State == "up") { vs = vr = va = 0; sent.Clear(); U(false, (byte)(0x63 | (pf ? 0x10 : 0))); return; }
                    U(false, (byte)(0x0F | (pf ? 0x10 : 0))); return;   // no incoming connections here
                }
                if (u == 0x63)   // UA
                {
                    if (State == "connecting") { State = "up"; t1Due = DateTime.MaxValue; retries = 0; Log.Write("AX.25: connected to " + Peer); Up("C", Encoding.ASCII.GetBytes("*** CONNECTED With Station " + Peer + "\r")); Pump(); }
                    else if (State == "closing") Down("disconnected");
                    return;
                }
                if (u == 0x0F) { if (State != "off") Down(State == "connecting" ? "is busy or refused the connection" : "disconnected"); return; }   // DM
                if (u == 0x43) { U(false, (byte)(0x63 | (pf ? 0x10 : 0))); if (State != "off") Down("disconnected"); return; }   // DISC
                if (u == 0x87) { if (State != "off") Down("reported a frame error"); return; }   // FRMR
            }
        }

        // ---- every 200 ms
        public void Tick()
        {
            lock (Gate)
            {
                var now = Mono.Utc;
                if (ackDue <= now && State == "up") S(false, 0x01, false);
                if (t1Due > now) return;
                if (++retries > (State == "closing" ? 3 : N2)) { Down("retry limit reached: " + (State == "connecting" ? "no answer" : "the link dropped")); return; }
                if (State == "connecting") U(true, 0x3F);
                else if (State == "closing") U(true, 0x53);
                else if (State == "up" && sent.Count > 0) { S(true, 0x01, true); }   // poll: what did you hear?
                t1Due = now.AddMilliseconds(T1ms);
            }
        }
    }

    // AGWPE on 127.0.0.1 for the KISS TNC: the subset Pat and the packet terminal use.
    // 3.37: the AGWPE server CommsUnit puts in front of a KISS TNC (connected packet done by Ax25Link). One for the APRS
    // connection's TNC (AgwKiss.Main, as before) and one for each TNC connection for Winlink or Packet.
    // Tx(null) only asks whether the TNC is there.
    static class AgwKiss
    {
        public static readonly AgwServer Main = new AgwServer { IsMain = true, Tx = raw => { var k = KissTnc.Current; if (k == null) return false; if (raw != null) k.SendRaw(raw); return true; }, Desc = () => "KISS TNC on " + KissTnc.Com };
        public static int Port { get { return Main.Port; } }
        public static int Wanted { get { int p; return int.TryParse(Settings.Get("kissAgw"), out p) && p > 1024 && p < 65536 ? p : 8010; } }
        public static void Start() { Main.Start(Wanted); }
        public static void Stop() { Main.Stop(); }
        public static void Heard(byte[] f) { Main.Heard(f); }
    }

    class AgwServer
    {
        public bool IsMain; public Func<byte[], bool> Tx; public Func<string> Desc;
        TcpListener lst; Timer tick; public int Port;
        readonly List<Ax25Link> links = new List<Ax25Link>();
        static readonly object Orphan = new object();
        // 3.46.2: links whose program is gone and that are still signing off. Dropped before the radio changes frequency,
        // so a sign-off meant for a gateway never goes out on the APRS frequency.
        public bool Closing { get { lock (links) return links.Any(l => l.Owner == Orphan && l.State == "closing"); } }
        public void DropClosing() { lock (links) links.RemoveAll(l => l.Owner == Orphan); }
        readonly Dictionary<object, HashSet<string>> calls = new Dictionary<object, HashSet<string>>();
        public void Start(int wanted)
        {
            Stop();
            try { lst = new TcpListener(IPAddress.Loopback, wanted); lst.Start(); Port = wanted; }
            catch (Exception ex) { Log.Write("AGWPE for " + Desc() + " couldn't use port " + wanted + ": " + ex.Message); lst = null; return; }
            if (IsMain) { Agw.Port = Port; Agw.MainStarted(); }
            new Thread(Accept) { IsBackground = true, Name = "agw-kiss" }.Start();
            tick = new Timer(_ => { Ax25Link[] ls; lock (links) ls = links.ToArray(); foreach (var l in ls) try { l.Tick(); } catch (Exception qx) { Noticed.Note(qx); } }, null, 200, 200);
            Log.Write("Packet over " + Desc() + ": AGWPE on port " + Port + " (Winlink and the packet terminal use it)");
        }
        public void Stop()
        {
            try { if (lst != null) lst.Stop(); } catch (Exception qx) { Noticed.Note(qx); } lst = null;
            if (tick != null) { tick.Dispose(); tick = null; }
            lock (links) links.Clear();
        }
        // a frame the TNC heard
        public void Heard(byte[] f)
        {
            if (f.Length < 15) return;
            int at = 14; bool last = (f[13] & 1) != 0;
            while (!last && at + 7 <= f.Length) { last = (f[at + 6] & 1) != 0; if ((f[at + 6] & 0x80) == 0) return; at += 7; }   // not yet repeated by every digi
            if (at >= f.Length) return;
            string dst = Ax25Link.Call(f, 0), src = Ax25Link.Call(f, 7); bool command = (f[6] & 0x80) != 0 && (f[13] & 0x80) == 0;
            WlSession.Note(src);
            Ax25Link hit; lock (links) hit = links.FirstOrDefault(l => Ax25Link.Same(l.Me, dst) && Ax25Link.Same(l.Peer, src));
            if (hit != null) { hit.Heard(f, at, command); return; }
            // someone calling a registered callsign, or an I frame for a link we don't have: refuse politely
            bool mine; lock (calls) mine = calls.Values.Any(s => s.Any(c => Ax25Link.Same(c, dst)));
            if (mine && command && ((f[at] & 0xEF) == 0x2F || (f[at] & 1) == 0))
            {
                var tmp = new Ax25Link { Me = dst, Peer = src, Up = (k, d) => { }, TxRaw = Tx };
                tmp.Heard(f, at, true);
            }
        }
        void Accept()
        {
            var l = lst;
            while (l != null)
            {
                TcpClient c; try { c = l.AcceptTcpClient(); } catch { return; }
                c.NoDelay = true; new Thread(() => Client(c)) { IsBackground = true, Name = "agw-kiss-client" }.Start();
            }
        }
        static byte[] Hdr(int port, char kind, string from, string to, int len)
        {
            var h = new byte[36]; h[0] = (byte)port; h[4] = (byte)kind; h[6] = 0xF0;
            var fb = Encoding.ASCII.GetBytes((from ?? "").ToUpperInvariant()); Array.Copy(fb, 0, h, 8, Math.Min(9, fb.Length));
            var tb = Encoding.ASCII.GetBytes((to ?? "").ToUpperInvariant()); Array.Copy(tb, 0, h, 18, Math.Min(9, tb.Length));
            BitConverter.GetBytes(len).CopyTo(h, 28); return h;
        }
        static string Field(byte[] h, int at) { int n = 0; while (n < 10 && h[at + n] != 0) n++; return Encoding.ASCII.GetString(h, at, n).Trim(); }
        void Client(TcpClient c)
        {
            var st = c.GetStream(); var wgate = new object(); var mine = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (calls) calls[c] = mine;
            Action<int, char, string, string, byte[]> send = (port, kind, from, to, data) =>
            {
                data = data ?? new byte[0]; var h = Hdr(port, kind, from, to, data.Length);
                lock (wgate) { try { st.Write(h, 0, 36); if (data.Length > 0) st.Write(data, 0, data.Length); } catch (Exception qx) { Noticed.Note(qx); } }
            };
            try
            {
                var h = new byte[36];
                while (true)
                {
                    if (!ReadFull(st, h, 36)) break;
                    int port = h[0]; char kind = (char)h[4]; string from = Field(h, 8), to = Field(h, 18); int len = BitConverter.ToInt32(h, 28);
                    if (len < 0 || len > 65536) break;
                    var data = new byte[len]; if (len > 0 && !ReadFull(st, data, len)) break;
                    switch (kind)
                    {
                        case 'R': { var d = new byte[8]; BitConverter.GetBytes(2005).CopyTo(d, 0); BitConverter.GetBytes(127).CopyTo(d, 4); send(0, 'R', "", "", d); break; }
                        case 'G': send(0, 'G', "", "", Encoding.ASCII.GetBytes("1;Port1 " + Desc() + ";\0")); break;
                        case 'g': { var d = new byte[12]; d[1] = 0xFF; d[2] = 30; d[4] = 63; d[5] = 10; d[6] = Ax25Link.Window; send(port, 'g', "", "", d); break; }
                        case 'X': mine.Add(from); send(port, 'X', from, "", new byte[] { 1 }); break;
                        case 'x': mine.Remove(from); break;
                        case 'm': case 'k': case 'K': break;
                        case 'y': { int n; lock (links) n = links.Where(x => x.Owner == c).Sum(x => x.Outstanding); send(port, 'y', "", "", BitConverter.GetBytes(n)); break; }
                        case 'Y': { Ax25Link l; lock (links) l = links.FirstOrDefault(x => x.Owner == c && ((Ax25Link.Same(x.Me, from) && Ax25Link.Same(x.Peer, to)) || (Ax25Link.Same(x.Me, to) && Ax25Link.Same(x.Peer, from)))); send(port, 'Y', from, to, BitConverter.GetBytes(l == null ? 0 : l.Outstanding)); break; }
                        case 'C': case 'v':
                        {
                            var via = new List<string>();
                            if (kind == 'v' && data.Length > 0) for (int i = 0; i < data[0] && 1 + i * 10 + 10 <= data.Length; i++) via.Add(Encoding.ASCII.GetString(data, 1 + i * 10, 10).TrimEnd('\0', ' '));
                            if (!Tx(null)) { send(port, 'd', to, from, Encoding.ASCII.GetBytes("*** DISCONNECTED From Station " + to + " (the KISS TNC isn't connected)\r")); break; }
                            Ax25Link old; lock (links) { old = links.FirstOrDefault(x => Ax25Link.Same(x.Me, from) && Ax25Link.Same(x.Peer, to)); if (old != null) links.Remove(old); }
                            string me = from, peer = to; int pt = port;
                            var link = new Ax25Link { Me = me, Peer = peer, Via = via.ToArray(), Port = pt, Owner = c, TxRaw = Tx };
                            link.Up = (k, d) =>
                            {
                                send(pt, k[0], peer, me, d);
                                if (k == "d") lock (links) links.Remove(link);
                            };
                            lock (links) links.Add(link);
                            link.Connect(); break;
                        }
                        case 'D': { Ax25Link l; lock (links) l = links.FirstOrDefault(x => x.Owner == c && Ax25Link.Same(x.Me, from) && Ax25Link.Same(x.Peer, to)); if (l != null) l.Send(data); break; }
                        case 'd': { Ax25Link l; lock (links) l = links.FirstOrDefault(x => x.Owner == c && Ax25Link.Same(x.Me, from) && Ax25Link.Same(x.Peer, to)); if (l != null) l.Disconnect(); else send(port, 'd', to, from, Encoding.ASCII.GetBytes("*** DISCONNECTED From Station " + to + "\r")); break; }
                        case 'M': case 'V':
                        {
                            // unproto (UI) frames: a beacon or a terminal's unproto text
                            if (IsMain && RadioShare.Quiet && !RadioShare.InSession) break;
                            var via = new List<string>(); int off = 0;
                            if (kind == 'V' && data.Length > 0) { for (int i = 0; i < data[0] && 1 + i * 10 + 10 <= data.Length; i++) via.Add(Encoding.ASCII.GetString(data, 1 + i * 10, 10).TrimEnd('\0', ' ')); off = 1 + data[0] * 10; }
                            var info = new byte[Math.Max(0, data.Length - off)]; Array.Copy(data, off, info, 0, info.Length);
                            var ms = new MemoryStream(); ms.Write(Ax25Link.Addr(to, true, false), 0, 7); ms.Write(Ax25Link.Addr(from, false, via.Count == 0), 0, 7);
                            for (int i = 0; i < via.Count; i++) ms.Write(Ax25Link.Addr(via[i], false, i == via.Count - 1), 0, 7);
                            ms.WriteByte(0x03); ms.WriteByte(0xF0); ms.Write(info, 0, info.Length);
                            Tx(ObjectBeacons.Kiss(ms.ToArray()));
                            break;
                        }
                    }
                }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            finally
            {
                Ax25Link[] mineLinks; lock (links) mineLinks = links.Where(x => x.Owner == c).ToArray();
                foreach (var l in mineLinks) try { l.Up = (k, d) => { }; l.Disconnect(); if (l.State == "off") lock (links) links.Remove(l); else l.Owner = Orphan; } catch (Exception qx) { Noticed.Note(qx); }
                ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(30000); lock (links) foreach (var l in mineLinks) links.Remove(l); });
                lock (calls) calls.Remove(c); try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); }
            }
        }
        static bool ReadFull(Stream s, byte[] b, int n) { int got = 0; while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) return false; got += r; } return true; }
    }

    // ---------------------------------------------------------------- APRS-IS cache: the latest position packet per station or object
    // Saved to disk every minute and at exit, so the map comes back complete after a restart.
    // Changes to objects: who created, changed, removed or took over an object, with the object as it was before, so it
    // can be restored. Shared with linked stations (7 days), so the owner, the station that made the change and the Control Station all see it.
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
        // 3.32: Dire Wolf names its radio ports "PortN ..." where N-1 is the radio channel, which is also the AGW port
        // number. Each is shown by the name of the connection on that channel.
        static Dictionary<string, object> PortInfo(int i, string nm, int off)
        {
            int ch = i; var m = System.Text.RegularExpressions.Regex.Match(nm, @"^Port(\d+)\b"); if (m.Success) ch = int.Parse(m.Groups[1].Value) - 1;
            string conn = null; bool fn = false;
            if (off > 0)
            {
                var b = BackFor(off); var c = b == null ? null : Connections.List().FirstOrDefault(x => Connections.S(x, "id") == b.ConnId);
                return new Dictionary<string, object> { { "n", off + ch }, { "name", c != null ? Connections.S(c, "name") : nm }, { "dw", nm }, { "packet", c != null && Connections.HasFn(c, "packet") }, { "aprs", false } };
            }
            if (ch == 0) conn = Connections.AprsName;
            else
            {
                int pk = 0;
                foreach (var c in Connections.List())
                    if (Connections.Has(c, "packet") && pk < 2) { pk++; if (pk * 2 == ch) { conn = Connections.S(c, "name"); fn = Connections.HasFn(c, "packet"); break; } }
            }
            return new Dictionary<string, object> { { "n", ch }, { "name", conn ?? nm }, { "dw", nm }, { "packet", fn }, { "aprs", ch == 0 } };
        }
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
            if (port >= 10)   // 3.33: a connection's own Dire Wolf
            {
                var bk = BackFor(port); if (bk == null) throw new IOException("That connection's Dire Wolf isn't running.");
                data = data ?? new byte[0]; var hb = Hdr(port % 10, kind, pid, from, to, data.Length);
                lock (bk) { if (bk.ns == null) throw new IOException(bk.Err.Length > 0 ? bk.Err : "not connected to that connection's Dire Wolf"); bk.ns.Write(hb, 0, 36); if (data.Length > 0) bk.ns.Write(data, 0, data.Length); bk.ns.Flush(); }
                return;
            }
            if (RadioShare.Quiet && "CvDMVK".IndexOf(kind) >= 0) throw new IOException("Winlink is using the APRS radio right now, so the packet terminal can't transmit.");
            data = data ?? new byte[0]; var h = Hdr(port, kind, pid, from, to, data.Length);
            lock (gate) { if (ns == null) throw new IOException("not connected to Dire Wolf's AGW port"); ns.Write(h, 0, 36); if (data.Length > 0) ns.Write(data, 0, data.Length); ns.Flush(); }
        }
        // 3.63.2: the APRS radio's TNC has started. The old link is dropped at once, and made again after a moment if it's wanted.
        public static void MainStarted()
        {
            Reset();
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(500); try { if (Accept) SetAccept(true); else if (wanted) Link(); } catch (Exception qx) { Noticed.Note(qx); } });
        }
        // 3.63.2: the packet terminal is open, so link to every radio: the page then lists them before a call. This doesn't
        // register the callsign with the APRS radio's Dire Wolf; a call or Let stations connect to me does.
        static volatile bool wanted;
        public static void Link() { wanted = true; Ensure(false); Push(null); }
        static bool Ensure(bool register = true)
        {
            bool fresh = false, main = false;
            lock (gate)
            {
                if (cli != null && cli.Connected && ns != null) main = true;
                else
                {
                    int p = Port;
                    if (p == 0) lastError = "Start the TNC first: the terminal uses Dire Wolf's AGW port.";
                    else
                        try
                        {
                            cli = new TcpClient(); var ar = cli.BeginConnect("127.0.0.1", p, null, null);
                            if (!ar.AsyncWaitHandle.WaitOne(3000) || !cli.Connected) { cli.Close(); cli = null; lastError = "Dire Wolf's AGW port " + p + " didn't answer."; }
                            else
                            {
                                cli.EndConnect(ar); cli.NoDelay = true; ns = cli.GetStream(); registered = ""; lastError = "";
                                var mine = cli; rd = new Thread(() => Reader(mine)) { IsBackground = true, Name = "agw" }; rd.Start(); main = fresh = true;
                            }
                        }
                        catch (Exception e) { cli = null; ns = null; lastError = "Couldn't reach Dire Wolf's AGW port: " + e.Message; }
                }
            }
            if (fresh) { try { Write(0, 'G', 0, "", "", null); } catch (Exception qx) { Noticed.Note(qx); } if (register) Register(); }
            bool backs = EnsureBacks();   // 3.33: the connections' own Dire Wolfs, outside the main lock
            if (!main && backs) lastError = "";
            return main || backs;
        }
        static bool EnsureBacks() { bool any = false; foreach (var bk in Backs()) if (EnsureBack(bk)) any = true; return any; }
        // 3.84.0: the terminal's own SSID: empty is the same as APRS, otherwise 0 to 15
        public static string Me { get { string c = Station.Call(), s = Settings.Get("termSsid"); int n; return string.IsNullOrEmpty(c) || string.IsNullOrEmpty(s) || !int.TryParse(s, out n) ? c : License.Base(c) + (n > 0 ? "-" + n : ""); } }
        public static Dictionary<string, object> SetSsid(string v)
        {
            v = (v ?? "").Trim(); int n; if (v.Length > 0 && (!int.TryParse(v, out n) || n < 0 || n > 15)) return Err("The SSID is 0 to 15.");
            lock (sessions) if (sessions.Values.Any(s => s.State != "closed")) return Err("Disconnect first. The callsign can't change during a connection.");
            Settings.Set("termSsid", v.Length > 0 ? v : null); Register(); foreach (var b in Backs()) RegisterBack(b); Push(null); return new Dictionary<string, object> { { "ok", true }, { "state", State(false) } };
        }
        static void RegisterBack(Back b)
        {
            string me = Me; if (string.IsNullOrEmpty(me) || b.ns == null || b.Reg == me) return;
            try { if (b.Reg.Length > 0) Write(b.Base, 'x', 0, b.Reg, "", null); Write(b.Base, 'X', 0, me, "", null); b.Reg = me; } catch (Exception qx) { Noticed.Note(qx); }
        }
        static void Register()
        {
            string me = Me; if (string.IsNullOrEmpty(me) || registered == me) return;
            try { if (ns != null) { if (registered.Length > 0) Write(0, 'x', 0, registered, "", null); Write(0, 'X', 0, me, "", null); registered = me; } } catch (Exception qx) { Noticed.Note(qx); }
        }
        public static void Reset() { lock (gate) { try { if (cli != null) cli.Close(); } catch (Exception qx) { Noticed.Note(qx); } cli = null; ns = null; registered = ""; } lock (radioPorts) radioPorts.RemoveAll(r => Convert.ToInt32(r["n"]) < 10); lock (sessions) foreach (var s in sessions.Values) if (s.RadioPort < 10 && s.State != "closed") { s.State = "closed"; s.Ended = Jobs.Now(); Line(s, "sys", "*** Link to Dire Wolf closed"); } Push(null); }
        static string Key(int port, string remote, string local) { return port + ":" + remote + ":" + local; }
        // 3.33: each connection with packet has its own Dire Wolf. The terminal reaches copy k as ports 10k to 10k+9.
        class Back { public int Base, Port; public string ConnId, Err = "", Reg = ""; public TcpClient cli; public NetworkStream ns; }
        static readonly List<Back> backs = new List<Back>();
        static List<Back> Backs() { lock (backs) return backs.ToList(); }
        static Back BackFor(int port) { lock (backs) return backs.FirstOrDefault(b => b.Base == port / 10 * 10); }
        public static int PortFor(string connId) { lock (backs) { var b = backs.FirstOrDefault(x => x.ConnId == connId); return b == null ? -1 : b.Base; } }
        public static void SetCopies(List<DwCopy> dws, List<TncConn> tns)
        {
            var cs = dws.Select(c => Tuple.Create(c.Index, c.AgwPort, c.ConnId)).Concat(tns.Select(t => Tuple.Create(t.Index, t.AgwPort, t.ConnId))).ToList();
            List<Back> drop;
            lock (backs)
            {
                drop = backs.Where(b => !cs.Any(c => c.Item1 * 10 == b.Base && c.Item2 == b.Port && c.Item3 == b.ConnId)).ToList();
                foreach (var b in drop) backs.Remove(b);
                foreach (var c in cs) if (!backs.Any(b => b.Base == c.Item1 * 10)) backs.Add(new Back { Base = c.Item1 * 10, Port = c.Item2, ConnId = c.Item3 });
            }
            foreach (var b in drop) CloseBack(b, "*** That connection's Dire Wolf stopped");
            lock (radioPorts) radioPorts.RemoveAll(r => { int n = Convert.ToInt32(r["n"]); return n >= 10 && !Backs().Any(b => b.Base == n / 10 * 10); });
            Push(null);
        }
        public static void CopyReady(string connId) { var b = Backs().FirstOrDefault(x => x.ConnId == connId); if (b == null) return; CloseBack(b, null); EnsureBack(b); if (Accept) try { SetAccept(true); } catch (Exception qx) { Noticed.Note(qx); } }
        static void CloseBack(Back b, string why)
        {
            lock (b) { try { if (b.cli != null) b.cli.Close(); } catch (Exception qx) { Noticed.Note(qx); } b.cli = null; b.ns = null; b.Reg = ""; }
            if (why != null) lock (sessions) foreach (var s in sessions.Values.ToList()) if (s.RadioPort / 10 * 10 == b.Base && s.State != "closed") { s.State = "closed"; s.Ended = Jobs.Now(); Line(s, "sys", why); }
        }
        static bool EnsureBack(Back b)
        {
            int agwP; string det; bool rdy = DataLinks.PacketReady(b.ConnId, out agwP, out det);
            lock (b)
            {
                if (b.cli != null && b.cli.Connected && b.ns != null) return true;
                if (!rdy) { b.Err = "That connection's packet port isn't ready yet: " + det; return false; }
                try
                {
                    b.cli = new TcpClient(); var ar = b.cli.BeginConnect("127.0.0.1", b.Port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(3000) || !b.cli.Connected) { b.cli.Close(); b.cli = null; b.Err = "Dire Wolf's AGW port " + b.Port + " didn't answer."; return false; }
                    b.cli.EndConnect(ar); b.cli.NoDelay = true; b.ns = b.cli.GetStream(); b.Reg = ""; b.Err = "";
                    var bb = b; var mine = b.cli; new Thread(() => BackReader(bb, mine)) { IsBackground = true, Name = "agw-" + b.Base }.Start();
                }
                catch (Exception e) { b.cli = null; b.ns = null; b.Err = "Couldn't reach Dire Wolf's AGW port: " + e.Message; return false; }
            }
            try { Write(b.Base, 'G', 0, "", "", null); } catch (Exception qx) { Noticed.Note(qx); }
            RegisterBack(b);
            return true;
        }
        // 3.64.0: a reader belongs to one link. A link that had already been replaced used to take the new one down with it, and the radio
        // stayed "getting ready".
        static void BackReader(Back b, TcpClient mine)
        {
            var h = new byte[36];
            try
            {
                while (true)
                {
                    NetworkStream st; lock (b) st = b.cli == mine ? b.ns : null; if (st == null) return;
                    if (!ReadAll(st, h, 36)) break;
                    int len = BitConverter.ToInt32(h, 28); if (len < 0 || len > 65536) break;
                    var data = new byte[len]; if (len > 0 && !ReadAll(st, data, len)) break;
                    try { OnFrame(b.Base + (int)h[0] % 10, (char)h[4], Cs(h, 8), Cs(h, 18), data); } catch (Exception e) { Log.Write("Packet terminal: " + e.Message); }
                }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            lock (b) if (b.cli != mine) return;
            CloseBack(b, "*** Link to that connection's Dire Wolf closed");
            lock (radioPorts) radioPorts.RemoveAll(r => Convert.ToInt32(r["n"]) / 10 * 10 == b.Base);
            Push(null);
        }
        static void Line(Sess s, string dir, string text)
        {
            var l = new Dictionary<string, object> { { "n", Interlocked.Increment(ref seq) }, { "ts", Jobs.Now() }, { "dir", dir }, { "text", text } };
            lock (sessions) { s.Lines.Add(l); if (s.Lines.Count > 4000) s.Lines.RemoveRange(0, 500); }
            Events.Publish(new Dictionary<string, object> { { "type", "agwLine" }, { "id", s.Id }, { "line", l } });
        }
        static void Push(Sess s) { Events.Publish(new Dictionary<string, object> { { "type", "agwState" }, { "state", State(false) } }); }
        static void Reader(TcpClient mine)
        {
            var h = new byte[36];
            try
            {
                while (true)
                {
                    NetworkStream st; lock (gate) st = cli == mine ? ns : null; if (st == null) return;
                    if (!ReadAll(st, h, 36)) break;
                    int len = BitConverter.ToInt32(h, 28); if (len < 0 || len > 65536) break;
                    var data = new byte[len]; if (len > 0 && !ReadAll(st, data, len)) break;
                    try { OnFrame((int)h[0], (char)h[4], Cs(h, 8), Cs(h, 18), data); } catch (Exception e) { Log.Write("Packet terminal: " + e.Message); }
                }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            lock (gate) { if (cli != mine) return; try { if (cli != null) cli.Close(); } catch (Exception qx) { Noticed.Note(qx); } cli = null; ns = null; registered = ""; }
            lock (radioPorts) radioPorts.RemoveAll(r => Convert.ToInt32(r["n"]) < 10);
            lock (sessions) foreach (var s in sessions.Values.ToList()) if (s.RadioPort < 10 && s.State != "closed") { s.State = "closed"; s.Ended = Jobs.Now(); Line(s, "sys", "*** Link to Dire Wolf closed (the TNC stopped?)"); }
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
                        var t = Text(data).Split(';'); int off = port / 10 * 10; lock (radioPorts) { radioPorts.RemoveAll(r => Convert.ToInt32(r["n"]) / 10 * 10 == off); int n; if (int.TryParse(t[0], out n)) for (int i = 0; i < n && i + 1 < t.Length; i++) { var nm = t[i + 1].Trim(); if (nm.Length == 0) continue; radioPorts.Add(PortInfo(i, nm, off)); } radioPorts.Sort((x, y) => Convert.ToInt32(x["n"]).CompareTo(Convert.ToInt32(y["n"]))); }
                        Push(null); return;
                    }
                case 'X': if (data.Length > 0 && data[0] != 1) Log.Write("Packet terminal: Dire Wolf refused callsign " + from); return;
                case 'C':
                    {
                        // Dire Wolf sends 'C' both for our own connects (from = remote) and incoming ones (from = remote, to = us)
                        string remote = from, local = to; Sess s;
                        bool known; lock (sessions) known = sessions.ContainsKey(Key(port, remote, local));
                        if (!known && !Accept) { try { Write(port, 'd', 0, local, remote, null); } catch (Exception qx) { Noticed.Note(qx); } Log.Write("Packet terminal: turned away " + remote + " (incoming connections are off)"); return; }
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
            if (port < 0) return Err("That radio isn't ready yet.");
            if (!callRe.IsMatch(to)) return Err("Type the call to connect to, for example W7XYZ-1.");
            if (digis.Count > 7 || digis.Any(d => !callRe.IsMatch(d))) return Err("Via: up to 7 calls, separated by commas or spaces.");
            string me = Me; if (string.IsNullOrEmpty(me)) return Err("Set your callsign in Configuration first."); if (ObjectBeacons.NotByRadio(me) != null) return Err(ObjectBeacons.NotByRadio(me));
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
            try { bool calling; lock (sessions) { calling = s.State == "connecting"; s.State = "disconnecting"; } Line(s, "sys", calling ? "*** Stopping the call…" : "*** Disconnecting…"); Write(s.RadioPort, 'd', 0, s.Local, s.Remote, null); }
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
        static long version = Jobs.Now();   // 3.64.0: two updates at once could reach the window in the wrong order, and it kept the older one
        public static Dictionary<string, object> State(bool lines)
        {
            long v = Interlocked.Increment(ref version);
            bool up; lock (gate) up = cli != null && ns != null;
            List<Dictionary<string, object>> ss; lock (sessions) ss = sessions.Values.OrderBy(x => x.Started).Select(x => SessInfo(x, lines)).ToList();
            List<Dictionary<string, object>> rp; lock (radioPorts) rp = radioPorts.ToList();
            // 3.63.2: radios that are set up but not linked are listed too, with the reason
            if (!rp.Any(r => Convert.ToInt32(r["n"]) < 10)) rp.Add(new Dictionary<string, object> { { "n", 0 }, { "name", Connections.AprsName }, { "packet", false }, { "aprs", true }, { "off", Jobs.TncRunning ? "getting ready" : "start the TNC on the Station page" } });
            int none = 0;
            foreach (var c in Connections.List().Where(x => Connections.HasFn(x, "packet")))
            {
                string id = Connections.S(c, "id"); int bs = PortFor(id); if (bs >= 0 && rp.Any(r => Convert.ToInt32(r["n"]) / 10 * 10 == bs && !r.ContainsKey("off"))) continue;
                int ag; string why; bool rdy = DataLinks.PacketReady(id, out ag, out why);
                rp.Add(new Dictionary<string, object> { { "n", bs >= 0 ? bs : --none }, { "name", Connections.S(c, "name") }, { "packet", true }, { "aprs", false }, { "off", rdy || why.Length == 0 ? "getting ready" : why } });
            }
            return new Dictionary<string, object> { { "v", v }, { "agwPort", Port }, { "linked", up }, { "tnc", Jobs.TncRunning }, { "call", Me ?? "" }, { "ssid", Settings.Get("termSsid") ?? "" }, { "aprsCall", Station.Call() ?? "" }, { "accept", Accept }, { "radioPorts", rp }, { "sessions", ss }, { "error", lastError } };
        }
    }
}
