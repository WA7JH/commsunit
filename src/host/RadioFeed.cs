// CommsUnit. What each radio hears: its receive level and traffic, and what to do when its interface is unplugged (3.64.0).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CommsUnit
{
    // The receive level of every radio whose sound goes through this computer, and the Windows recording level that goes
    // with it. It runs here, not in the window, so it works with the window closed.
    static class RadioLevels
    {
        class R
        {
            public string Id, Note = "", Who = ""; public int Last = -1, Since; public long At, ChangedAt; public bool Limit, Busy;
            public readonly List<KeyValuePair<string, int>> Heard = new List<KeyValuePair<string, int>>();
        }
        static readonly Dictionary<string, R> all = new Dictionary<string, R>();
        static readonly Regex Ansi = new Regex(@"\x1b\[[0-9;?]*[ -/]*[@-~]");
        // 3.74.0: "Digipeater WIDE2 (probably BALDI) audio level = 50(14/14)" counts too: Dire Wolf writes that when the last hop is only a WIDEn
        static readonly Regex LevelLine = new Regex(@"^(?:Digipeater\s+)?([A-Z0-9\-]+)(?:\s+\(probably ([A-Z0-9\-]+)\))?\s+audio level = (\d+)\(", RegexOptions.IgnoreCase);
        static readonly Regex Header = new Regex(@"^\[([^\]]+)\]\s+(?:\d\d:\d\d:\d\d\s+)?([A-Z0-9\-]+\*?>[^:]+:.*)$", RegexOptions.IgnoreCase);
        static readonly Dictionary<string, int> pending = new Dictionary<string, int>();
        static string aprsDev = ""; static bool inList;
        static R Of(string id) { R r; if (!all.TryGetValue(id, out r)) all[id] = r = new R { Id = id }; return r; }

        // ---- whether CommsUnit adjusts a radio's level: yes, unless it's unticked or the level was set by hand
        static Dictionary<string, object> Saved() { try { return Program.Json.DeserializeObject(Settings.Get("levelAuto") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>(); } catch { return new Dictionary<string, object>(); } }
        public static bool Auto(string id) { object v; return !Saved().TryGetValue(id ?? "", out v) || Convert.ToBoolean(v); }
        public static void SetAuto(string id, bool on) { lock (all) { var s = Saved(); s[id] = on; Settings.Set("levelAuto", Program.Json.Serialize(s)); var r = Of(id); r.Note = ""; r.Since = 0; r.Limit = false; r.ChangedAt = 0; } Pub(id); }

        public static string Dev(string id)
        {
            if (id == "aprs")
            {
                if (KissTnc.Enabled) return "";
                try
                {
                    var p = Jobs.TncConfPath();
                    if (File.Exists(p)) foreach (var l in File.ReadAllLines(p))
                    {
                        var m = Regex.Match(l, "^\\s*ADEVICE0?\\s+(?:\"([^\"]+)\"|(\\S+))", RegexOptions.IgnoreCase); if (!m.Success) continue;
                        string d = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                        return Regex.IsMatch(d, @"^\d+$") ? aprsDev : d.StartsWith("UDP:", StringComparison.OrdinalIgnoreCase) || d == "-" || d == "stdin" ? "" : d;   // a number: the name Dire Wolf printed for it
                    }
                }
                catch (Exception qx) { Noticed.Note(qx); }
                return "";
            }
            var c = Connections.List().FirstOrDefault(x => Connections.S(x, "id") == id);
            return c == null || Connections.S(c, "iface") == "tnc" ? "" : Connections.S(c, "adevIn");
        }
        // The middle of the newest level of each station heard, so one loud digipeater doesn't decide it.
        static int Typical(R r)
        {
            if (r.Heard.Count < 4) return -1;
            var by = new Dictionary<string, List<int>>(); foreach (var h in r.Heard.Skip(Math.Max(0, r.Heard.Count - 20))) { List<int> l; if (!by.TryGetValue(h.Key, out l)) by[h.Key] = l = new List<int>(); l.Add(h.Value); }
            var a = by.Values.Select(l => l.OrderBy(x => x).ElementAt(l.Count / 2)).OrderBy(x => x).ToList(); return a[a.Count / 2];
        }
        static void Pub(string id) { Events.Publish(new Dictionary<string, object> { { "type", "rlevel" }, { "radio", One(id) } }); }
        static Dictionary<string, object> One(string id)
        {
            lock (all) { var r = Of(id); return new Dictionary<string, object> { { "id", id }, { "level", r.Last }, { "who", r.Who }, { "at", r.At }, { "typ", Typical(r) }, { "auto", Auto(id) }, { "note", r.Note }, { "limit", r.Limit } }; }
        }

        public static void Level(string id, string who, int level)
        {
            double delta = 0; int typ = -1; string dev;
            lock (all)
            {
                var r = Of(id); long now = Jobs.Now();
                r.Last = level; r.Who = who; r.At = now; r.Since++; r.Heard.Add(new KeyValuePair<string, int>(who, level)); if (r.Heard.Count > 40) r.Heard.RemoveAt(0);
                typ = Typical(r); if (typ >= 0 && typ <= 85) r.Limit = r.Limit && typ < 25;
                if (!r.Busy && Auto(id))
                {
                    // Far too loud: don't wait. Otherwise only after a good number of packets, at most every 10 minutes, and only half
                    // of the way, so the level doesn't swing with whoever happens to be on the air.
                    var last3 = r.Heard.Skip(Math.Max(0, r.Heard.Count - 3)).ToList();
                    if (r.Since >= 3 && last3.All(h => h.Value > 110) && Mono.Ms - r.ChangedAt > 15000) { delta = -6; typ = last3.Min(h => h.Value); }
                    else if (r.Since >= 8 && typ >= 0 && (typ > 75 || (typ < 30 && typ > 0)) && Mono.Ms - r.ChangedAt > 600000) delta = Math.Max(-4, Math.Min(4, 10 * Math.Log10(50.0 / typ)));
                    if (delta != 0) { delta = Math.Round(delta * 2) / 2; if (Math.Abs(delta) < 1) delta = Math.Sign(delta); r.Busy = true; }
                }
            }
            if (delta != 0) ThreadPool.QueueUserWorkItem(_ => { try { Move(id, delta, typ); } catch (Exception qx) { Noticed.Note(qx); } });
            Pub(id);
        }
        static void Move(string id, double delta, int typ)
        {
            try
            {
                var dev = Dev(id); if (dev.Length == 0) return;
                var x = RecLevel.Change(dev, delta); double was = Convert.ToDouble(x["before"]), db = Convert.ToDouble(x["db"]); bool moved = Math.Abs(db - was) >= 0.25;
                lock (all)
                {
                    var r = Of(id); r.ChangedAt = Mono.Ms; r.Since = 0;
                    if (moved) { r.Heard.Clear(); r.Limit = false; r.Note = "Packets were typically " + typ + ", so the Windows recording level went " + (db < was ? "down" : "up") + " " + Math.Abs(db - was).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " dB."; }
                    else { r.Limit = true; r.Note = delta < 0 ? "Windows is already at its lowest recording level." : "Windows is already at its highest recording level. Turn the radio's volume up a little."; }
                }
            }
            finally { lock (all) Of(id).Busy = false; Pub(id); }
        }
        // By hand: CommsUnit stops adjusting that radio, or it would undo the choice.
        public static Dictionary<string, object> ByHand(string id, double delta)
        {
            var dev = Dev(id); if (dev.Length == 0) throw new Exception("This radio has no sound card on this computer.");
            var x = RecLevel.Change(dev, Math.Max(-12, Math.Min(12, delta)));
            SetAuto(id, false); lock (all) { var r = Of(id); r.Heard.Clear(); r.Note = "Set by hand, so CommsUnit leaves it alone until you tick the box again."; } Pub(id); return x;
        }
        public static Dictionary<string, object> Get()
        {
            var ids = new List<string>(); if (!KissTnc.Enabled) ids.Add("aprs");
            ids.AddRange(Connections.List().Where(c => Connections.S(c, "id").Length > 0 && Connections.S(c, "iface") != "tnc").Select(c => Connections.S(c, "id")));
            var res = new List<object>();
            foreach (var id in ids)
            {
                var o = One(id); var dev = Dev(id); o["dev"] = dev;
                if (dev.Length > 0) try { o["rec"] = RecLevel.Change(dev, 0)["percent"]; } catch (Exception qx) { Noticed.Note(qx); }
                res.Add(o);
            }
            return new Dictionary<string, object> { { "radios", res }, { "conns", Connections.List().Where(c => Connections.S(c, "id").Length > 0).Select(c => (object)new Dictionary<string, object> { { "id", Connections.S(c, "id") }, { "name", Connections.S(c, "name") }, { "radio", Connections.S(c, "radio") }, { "packet", Connections.Has(c, "packet") }, { "aprs", AprsRadios.Is(c) } }).ToList() }, { "aprsName", Connections.AprsName }, { "aprsRadio", Settings.Get("aprsRadio") ?? "" }, { "kiss", KissTnc.Enabled } };
        }

        // ---- a line from a Dire Wolf: the APRS radio's (levels only; the window reads the rest) or a connection's own
        public static void OnLine(string id, string raw)
        {
            var t = Ansi.Replace(raw ?? "", "").TrimEnd('\r', '\n', ' '); if (t.Length == 0) return;
            if (id == "aprs")
            {
                if (t.StartsWith("Available audio input devices", StringComparison.OrdinalIgnoreCase)) { inList = true; return; }
                if (inList) { var d = Regex.Match(t, @"^\s*(\*?)\s*(\*?)\s*\d+:\s+(.*?)\s*(\(channel[^)]*\))?$"); if (d.Success) { if (d.Groups[1].Length + d.Groups[2].Length > 0) aprsDev = d.Groups[3].Value; } else inList = false; }
            }
            var m = LevelLine.Match(t);
            if (m.Success) { int lv = int.Parse(m.Groups[3].Value); Level(id, m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value, lv); lock (pending) pending[id] = lv; return; }
            if (id == "aprs") return;
            m = Header.Match(t); if (!m.Success) return;
            string tag = m.Groups[1].Value; int lev = -1; bool tx = Regex.IsMatch(tag, "[LHR>]"); lock (pending) { if (!tx && pending.TryGetValue(id, out lev)) pending.Remove(id); else lev = -1; }
            Packet(id, tx, m.Groups[2].Value, lev);
        }
        public static void Packet(string id, bool tx, string line, int level) { if (!tx) try { AprsRadios.OnPacket(id, line); } catch (Exception qx) { Noticed.Note(qx); } Events.Publish(new Dictionary<string, object> { { "type", "rpkt" }, { "conn", id }, { "tx", tx }, { "line", line }, { "level", level }, { "ts", Jobs.Now() } }); }

        // An AX.25 frame as text, with the control frames named the way Dire Wolf names them.
        public static string Text(byte[] f)
        {
            if (f.Length < 15) return null; int p = 0; while (p + 7 <= f.Length && (f[p + 6] & 1) == 0) p += 7; p += 7; if (p >= f.Length) return null;
            if ((f[p] & 0xEF) == 0x03) return KissTnc.Tnc2(f);
            var t = KissTnc.Tnc2(f.Concat(new byte[2]).ToArray()); if (t == null) return null; int i = t.LastIndexOf(":<"); if (i < 0) return t;   // the shortest ones have no more than their addresses and one byte
            byte c = f[p]; bool cmd = (f[6] & 0x80) != 0, pf = (c & 0x10) != 0; int nr = c >> 5, ns = (c >> 1) & 7; string n;
            if ((c & 1) == 0) return t.Substring(0, i + 1) + "(I " + (cmd ? "cmd" : "res") + ", n(s)=" + ns + ", n(r)=" + nr + ", p=" + (pf ? 1 : 0) + ")" + (f.Length > p + 2 ? Clean(f, p + 2) : "");
            if ((c & 3) == 1) n = new[] { "RR", "RNR", "REJ", "SREJ" }[(c >> 2) & 3] + " " + (cmd ? "cmd" : "res") + ", n(r)=" + nr;
            else { int u = c & 0xEF; n = (u == 0x2F ? "SABM" : u == 0x6F ? "SABME" : u == 0x43 ? "DISC" : u == 0x63 ? "UA" : u == 0x0F ? "DM" : u == 0x87 ? "FRMR" : "U") + " " + (cmd ? "cmd" : "res"); }
            return t.Substring(0, i + 1) + "(" + n + ", " + (cmd ? "p" : "f") + "=" + (pf ? 1 : 0) + ")";
        }
        static string Clean(byte[] f, int at) { var sb = new StringBuilder(); for (int i = at; i < f.Length; i++) { byte b = f[i]; if (b == 0x0D && i == f.Length - 1) break; if (b < 0x20 || b >= 0x7F) sb.Append("<0x" + b.ToString("x2") + ">"); else sb.Append((char)b); } return sb.ToString(); }
    }

    // A Digirig, radio or TNC that's unplugged and comes back. Its COM port has to be closed and opened again, so the
    // connection is stopped when the port goes and started again when it returns.
    static class DeviceWatch
    {
        static Timer timer; static int busy; static HashSet<string> had; static readonly Dictionary<string, int> missing = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> lost = new Dictionary<string, string>(), hint = new Dictionary<string, string>();
        static readonly Dictionary<string, string> kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static bool aprsLost; static DateTime aprsUp = DateTime.MinValue;
        public static void Init() { if (timer == null) timer = new Timer(_ => Tick(), null, 3000, 2000); }
        public static bool IsLost(string id) { lock (lost) return lost.ContainsKey(id ?? ""); }
        public static Dictionary<string, object> Lost() { lock (lost) return lost.ToDictionary(k => k.Key, k => (object)new Dictionary<string, object> { { "port", k.Value }, { "hint", hint.ContainsKey(k.Key) ? hint[k.Key] : "" } }); }
        // A saved change: the port may be another one now, so forget what was missing.
        public static void Forget(string id) { lock (lost) { lost.Remove(id); hint.Remove(id); } }

        public static void Saved()
        {
            var list = Connections.List(); List<KeyValuePair<string, string>> l; lock (lost) l = lost.ToList();
            foreach (var k in l) { var c = list.FirstOrDefault(x => Connections.S(x, "id") == k.Key); if (c == null || !PortsOf(c).Contains(k.Value, StringComparer.OrdinalIgnoreCase)) Forget(k.Key); }
        }

        // 3.68.1: what was plugged in while CommsUnit runs, until it's set up, unplugged or waved away. The page leaves out what's in use.
        static readonly List<Dictionary<string, object>> fresh = new List<Dictionary<string, object>>(); static HashSet<string> sounds, soundsNext;
        public static List<object> Fresh() { lock (fresh) return fresh.Select(x => (object)new Dictionary<string, object>(x)).ToList(); }
        public static void Seen(string key) { lock (fresh) fresh.RemoveAll(x => string.Equals(Convert.ToString(x["key"]), key, StringComparison.OrdinalIgnoreCase)); }
        static void Plugged(string key, string kind, Dictionary<string, object> d, string desc)
        {
            object v; string usb = d != null && d.TryGetValue("usb", out v) ? Convert.ToString(v) : "", unit = d != null && d.TryGetValue("unit", out v) ? Convert.ToString(v) : "";
            if (d != null && d.ContainsKey("btIn") && (bool)d["btIn"]) return;
            Log.Write("Plugged in: " + desc); lock (fresh) { fresh.RemoveAll(x => Convert.ToString(x["key"]) == key); fresh.Add(new Dictionary<string, object> { { "key", key }, { "kind", kind }, { "desc", desc }, { "usb", usb }, { "unit", unit }, { "gps", kind == "port" && GpsFeed.LooksGps(usb, desc) } }); }
        }
        // Sound cards that came or went, once Windows has said the same twice in a row.
        static bool SoundsChanged(out List<string> added)
        {
            added = new List<string>(); var n = Devices.SoundNames(); if (sounds == null) { sounds = n; return false; }
            if (n.SetEquals(sounds)) { soundsNext = null; return false; }
            if (soundsNext == null || !n.SetEquals(soundsNext)) { soundsNext = n; return false; }
            added = n.Where(x => !sounds.Contains(x)).ToList(); foreach (var x in sounds.Where(x => !n.Contains(x))) Seen(x); sounds = n; soundsNext = null; return true;
        }

        public static HashSet<string> Now()
        {
            var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Devices.Fake)
            {
                foreach (Dictionary<string, object> p in (List<object>)Devices.Get()["ports"]) s.Add(Convert.ToString(p["port"]));
                var f = Path.Combine(Program.AppDataDir, "fake-unplugged.txt"); if (File.Exists(f)) foreach (var l in File.ReadAllLines(f)) s.Remove(l.Trim());
            }
            else foreach (var n in System.IO.Ports.SerialPort.GetPortNames()) s.Add(n);
            return s;
        }
        // Asks Windows itself before a radio is stopped: a few drivers leave their ports out of the list.
        static bool Exists(string port)
        {
            if (Devices.Fake) return false;
            try { using (var sp = new System.IO.Ports.SerialPort(port)) sp.Open(); return true; }
            catch (UnauthorizedAccessException) { return true; }   // in use, so it's there
            catch { return false; }
        }
        static void Gone(Dictionary<string, object> c, string p, string how)
        {
            string id = Connections.S(c, "id"); lock (lost) { lost[id] = p; hint.Remove(id); }
            Log.Write("Connection " + Connections.S(c, "name") + ": " + p + " " + how + ". It starts when it's back"); DataLinks.Pause(id); Pub(id);
        }
        static Dictionary<string, object> Kinds()
        {
            Dictionary<string, object> all = null;
            try { all = Devices.Get(); foreach (Dictionary<string, object> p in (List<object>)all["ports"]) if (p.ContainsKey("usb")) lock (kinds) kinds[Convert.ToString(p["port"])] = Convert.ToString(p["usb"]); } catch (Exception qx) { Noticed.Note(qx); }
            return all;
        }
        // The COM ports a connection holds open.
        static List<string> PortsOf(Dictionary<string, object> c)
        {
            var l = new List<string>(); string ptt = Connections.S(c, "ptt");
            if (Connections.S(c, "iface") == "tnc") l.Add(Connections.S(c, "tncCom"));
            if (ptt == "cat" || (Connections.S(c, "iface") != "tnc" && (ptt == "rts" || ptt == "dtr"))) l.Add(Connections.S(c, "pttPort"));
            return l.Where(p => p.StartsWith("COM", StringComparison.OrdinalIgnoreCase)).ToList();
        }
        public static string AprsPort()
        {
            if (KissTnc.Enabled) return KissTnc.Com;
            try
            {
                var p = Jobs.TncConfPath(); var c = CatPtt.ForConfig(p); if (c != null) return c.Port;
                if (File.Exists(p)) foreach (var l in File.ReadAllLines(p)) { var m = Regex.Match(l, @"^\s*PTT\s+(COM\d+)\b", RegexOptions.IgnoreCase); if (m.Success) return m.Groups[1].Value; }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            return "";
        }
        static void Tick()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            try
            {
                if (Jobs.ShuttingDown) return;
                var now = Now(); var list = Connections.List().Where(c => Connections.S(c, "id").Length > 0).ToList(); if (Jobs.TncRunning) aprsUp = Mono.Utc;
                if (had == null)
                {
                    had = now; Kinds(); List<string> none; SoundsChanged(out none);
                    // Not there when CommsUnit started: the same as unplugged
                    foreach (var c in list) { var p = PortsOf(c).FirstOrDefault(x => !now.Contains(x) && !Exists(x)); if (p != null) Gone(c, p, "isn't plugged in"); }
                    return;
                }
                // Gone only when it's missing twice in a row: some devices blink while Windows sets them up
                var gone = new List<string>(); foreach (var p in had.ToList()) if (now.Contains(p)) missing.Remove(p); else { int n; missing.TryGetValue(p, out n); missing[p] = ++n; if (n >= 2) { had.Remove(p); missing.Remove(p); if (!Exists(p)) gone.Add(p); } }
                var back = now.Where(p => !had.Contains(p)).ToList(); foreach (var p in back) had.Add(p);
                List<string> cards; bool snd = SoundsChanged(out cards); if (gone.Count + back.Count == 0 && !snd) return;
                Devices.ForgetUnits();
                foreach (var p in gone)
                {
                    Seen(p); Log.Write("Unplugged: " + p);
                    foreach (var c in list.Where(x => PortsOf(x).Contains(p, StringComparer.OrdinalIgnoreCase))) Gone(c, p, "was unplugged");
                    if (string.Equals(AprsPort(), p, StringComparison.OrdinalIgnoreCase) && (Mono.Utc - aprsUp).TotalSeconds < 30) { aprsLost = true; Log.Write("The APRS radio's " + p + " was unplugged"); }
                }
                if (back.Count > 0)
                {
                    Thread.Sleep(Devices.Fake ? 100 : 1500);   // its sound card shows up a moment after the port
                    bool start = false;
                    foreach (var c in list)
                    {
                        string id = Connections.S(c, "id"), p; lock (lost) if (!lost.TryGetValue(id, out p)) continue;
                        if (!PortsOf(c).All(now.Contains)) continue;
                        Forget(id); DataLinks.Pause(id); start = true; Log.Write("Connection " + Connections.S(c, "name") + ": " + p + " is back, starting it again"); Pub(id);
                    }
                    if (start) DataLinks.Reload();
                    if (aprsLost && back.Contains(AprsPort(), StringComparer.OrdinalIgnoreCase)) { aprsLost = false; Log.Write("The APRS radio's " + AprsPort() + " is back"); if (Jobs.TncRunning) Jobs.RestartTnc("plugged in again"); else Jobs.StartTnc(); }
                    // The same kind of device on another port: say so, but leave the choice to the user. It keys a transmitter.
                    Dictionary<string, string> old; lock (kinds) old = new Dictionary<string, string>(kinds, StringComparer.OrdinalIgnoreCase); var all = Kinds();
                    foreach (var p in back) { var d = all == null ? null : ((List<object>)all["ports"]).OfType<Dictionary<string, object>>().FirstOrDefault(x => string.Equals(Convert.ToString(x["port"]), p, StringComparison.OrdinalIgnoreCase)); Plugged(p, "port", d, d == null ? p : Convert.ToString(d["desc"])); }
                    var used = new HashSet<string>(list.SelectMany(PortsOf), StringComparer.OrdinalIgnoreCase); used.Add(AprsPort());
                    lock (lost) foreach (var id in lost.Keys.ToList()) { string k; if (!old.TryGetValue(lost[id], out k)) continue; string np; lock (kinds) np = back.FirstOrDefault(b => !used.Contains(b) && kinds.ContainsKey(b) && kinds[b] == k); if (np != null) { hint[id] = np; Pub(id); } }
                }
                if (cards.Count > 0)
                {
                    var all = Devices.Get(); var l = ((List<object>)all["inputs"]).Concat((List<object>)all["outputs"]).OfType<Dictionary<string, object>>().ToList();
                    foreach (var c in cards) Plugged(c, "sound", l.FirstOrDefault(x => Convert.ToString(x["full"]) == c), c);
                }
                Events.Publish(new Dictionary<string, object> { { "type", "devices" }, { "ts", Jobs.Now() } });
            }
            catch (Exception ex) { Log.Write("Watching for unplugged devices: " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }
        static void Pub(string id) { Events.Publish(new Dictionary<string, object> { { "type", "conn" }, { "key", id } }); }
    }
}
