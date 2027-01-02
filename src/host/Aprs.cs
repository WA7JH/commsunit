// CommsUnit. APRS: messages, beacons, objects, groups and APRS-IS.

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
            try { heard = File.Exists(HeardPath) ? Program.Json.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(HeardPath)) : null; } catch (Exception qx) { Noticed.Note(qx); }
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
                try { File.WriteAllText(HeardPath, Program.Json.Serialize(l)); } catch (Exception qx) { Noticed.Note(qx); }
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
        static long wall;
        static void Tick()
        {
            try
            {
                if (Demo.Playing) return;
                List<Dictionary<string, object>> l; lock (gate) l = Mine();
                long now = Jobs.Now(); bool ch = false; string me = Station.Call(); if (me == null) return;
                long back = Mono.WentBack(ref wall); if (back > 0) { foreach (var b in l) b["until"] = L(b, "until") - back; ch = true; }
                foreach (var b in l.ToList())
                {
                    if (now > L(b, "until")) { l.Remove(b); ch = true; continue; }
                    // first few sends closer together, then on the schedule
                    int n = (int)L(b, "sent"); long gap = n == 0 ? 0 : n < 3 ? 5 * 60000L : L(b, "every") * 60000L;
                    if (Mono.Since(L(b, "last")) < gap) continue;
                    string info = ":" + S(b, "to").PadRight(9) + ":" + S(b, "text"), via = S(b, "via"); bool ok = false;
                    if (via != "is" && AprsNet.Send(me, MsgHost.Path, info).Count > 0) ok = true;
                    if (via != "rf" && AprsIs.Send(me, info, "bulletin " + S(b, "to")) == null) ok = true;
                    if (ok) { b["last"] = now; b["sent"] = n + 1; ch = true; Events.Publish(new Dictionary<string, object> { { "type", "bulletinSent" }, { "to", S(b, "to") }, { "ts", now } }); }
                }
                if (ch) lock (gate) SaveMine(l);
            }
            catch (Exception ex) { Log.Write("Bulletins: " + ex.Message); }
        }
    }

    // 3.29: CommsUnit sends the beacons from direwolf.conf itself (PBEACON, OBEACON, CBEACON, and TBEACON with its GPS and
    // SmartBeaconing), so Dire Wolf never transmits on its own: pausing for Winlink or a beacon change needs no restart.
    // A beacon line using something CommsUnit doesn't do (a named symbol, compressed, a command for the comment...) stays
    // with Dire Wolf, exactly as before.
    static class Beacons
    {
        static readonly System.Text.RegularExpressions.Regex Line = new System.Text.RegularExpressions.Regex(@"^\s*(PBEACON|OBEACON|CBEACON|TBEACON)\s+(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static readonly HashSet<string> Common = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "delay", "every", "via", "sendto" };
        static readonly HashSet<string> Pos = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "symbol", "overlay", "comment", "messaging" };
        public class B { public string Kind, Text; public Dictionary<string, string> Kv; }
        public static Dictionary<string, string> Kv(string args)
        {
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Text.RegularExpressions.Match a in System.Text.RegularExpressions.Regex.Matches(args, "(\\w+)=(\"[^\"]*\"|\\S+)")) kv[a.Groups[1].Value] = a.Groups[2].Value.Trim('"');
            return kv;
        }
        public static string Sym(Dictionary<string, string> kv)
        {
            string v, sym = kv.TryGetValue("symbol", out v) ? v.Replace("\\\\", "\\") : "/-";
            string ov; if (kv.TryGetValue("overlay", out ov)) { if (ov.Length != 1 || sym.Length != 2) return null; sym = ov + sym.Substring(1); }
            return sym.Length == 2 && (sym[0] == '/' || sym[0] == '\\' || char.IsLetterOrDigit(sym[0])) ? sym : null;
        }
        public static bool Num(Dictionary<string, string> kv, string k) { string v; double d; return kv.TryGetValue(k, out v) && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d); }
        // Which beacon lines CommsUnit sends. hasGps: the config reads a GPS on a serial port (GPSNMEA).
        public static List<B> Taken(IEnumerable<string> lines, out bool tracker)
        {
            tracker = false; var all = lines.ToList(); var outp = new List<B>();
            string gps = all.Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^\s*GPSNMEA\s+(\S+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Where(m => m.Success).Select(m => m.Groups[1].Value).FirstOrDefault();
            foreach (var l in all)
            {
                var m = Line.Match(l); if (!m.Success) continue;
                string kind = m.Groups[1].Value.ToUpperInvariant(); var kv = Kv(m.Groups[2].Value); string v;
                if (kv.TryGetValue("sendto", out v) && !(v == "0" || v.ToUpperInvariant() == "IG")) continue;
                var ok = new HashSet<string>(Common, StringComparer.OrdinalIgnoreCase);
                if (kind == "CBEACON") ok.Add("info"); else ok.UnionWith(Pos);
                if (kind == "PBEACON" || kind == "OBEACON") { ok.Add("lat"); ok.Add("long"); }
                if (kind == "OBEACON") ok.Add("objname");
                if (kv.Keys.Any(k => !ok.Contains(k))) continue;
                if (kind == "CBEACON" && !kv.ContainsKey("info")) continue;
                if (kind != "CBEACON" && Sym(kv) == null) continue;
                if ((kind == "PBEACON" || kind == "OBEACON") && !(Num(kv, "lat") && Num(kv, "long"))) continue;
                if (kind == "OBEACON" && (!kv.ContainsKey("objname") || kv["objname"].Length > 9)) continue;
                if (kind == "TBEACON") { if (gps == null || gps.ToUpperInvariant().StartsWith("GPSD")) continue; tracker = true; }
                outp.Add(new B { Kind = kind, Text = l.Trim(), Kv = kv });
            }
            return outp;
        }
        // The config Dire Wolf runs from: without the beacons CommsUnit sends (and the GPS, when CommsUnit reads it).
        public static string Runtime(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n'); bool tracker; var taken = new HashSet<string>(Taken(lines, out tracker).Select(b => b.Text));
            if (taken.Count == 0) return null;
            bool allTrackers = !lines.Any(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*TBEACON\s", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && !taken.Contains(l.Trim()));
            return string.Join("\n", lines.Select(l => taken.Contains(l.Trim()) || (tracker && allTrackers && System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*(GPSNMEA|SMARTBEACON(ING)?)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                ? "# (sent by CommsUnit) " + l : l));
        }

        // ---- sending
        static Timer timer; static readonly Dictionary<string, DateTime> next = new Dictionary<string, DateTime>();
        public static string Detail = "";
        public static void Init() { timer = new Timer(_ => Tick(), null, 15000, 15000); }
        static double Mins(string v, double d)
        {
            if (string.IsNullOrEmpty(v)) return d; var p = v.Split(':'); double a, b = 0; var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (!double.TryParse(p[0], System.Globalization.NumberStyles.Float, inv, out a)) return d;
            if (p.Length > 1) double.TryParse(p[1], System.Globalization.NumberStyles.Float, inv, out b);
            return p.Length > 1 ? a + b / 60 : a;
        }
        // Your position already goes to the internet from here (Send to: Internet or Both), so the separate internet beacon isn't needed
        public static bool PositionToInternet { get { string v; return (KissTnc.Current != null || Jobs.TncRunning && Jobs.RunsBeaconsHere) && current.Any(b => (b.Kind == "PBEACON" || b.Kind == "TBEACON") && b.Kv.TryGetValue("sendto", out v) && v.ToUpperInvariant() == "IG"); } }
        static List<B> current = new List<B>(); static string gpsPort; static int gpsBaud; static string[] smart;
        static void Tick()
        {
            try
            {
                if (Demo.Playing) return;
                bool kiss = KissTnc.Current != null;
                bool main = kiss || Jobs.TncRunning; if (!main && !AprsRadios.Beaconing) { lock (next) next.Clear(); return; }
                string text = ""; try { var cp = Jobs.TncConfPath(); if (File.Exists(cp)) text = File.ReadAllText(cp); } catch (Exception qx) { Noticed.Note(qx); }
                var lines = text.Replace("\r\n", "\n").Split('\n'); bool tracker;
                var list = Taken(lines, out tracker); current = list;
                // a Dire Wolf started before 3.29 (or from a config CommsUnit couldn't make a copy of) still sends its own
                if (main && !kiss && !Jobs.RunsBeaconsHere) return;
                var gm = lines.Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^\s*GPSNMEA\s+(\S+)(?:\s+(\d+))?", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success);
                gpsPort = tracker && gm != null ? gm.Groups[1].Value : null; gpsBaud = gm != null && gm.Groups[2].Success ? int.Parse(gm.Groups[2].Value) : 4800;
                var sm = lines.Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^\s*SMARTBEACON(?:ING)?\s+(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success);
                smart = sm != null ? sm.Groups[1].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries) : null;
                if (gpsPort != null && !GpsFeed.Owns(gpsPort)) GpsReader.Want(gpsPort, gpsBaud); else GpsReader.Want(null, 0);
                var now = Mono.Utc;
                foreach (var b in list)
                {
                    string v; DateTime t;
                    lock (next) { if (!next.TryGetValue(b.Text, out t)) { next[b.Text] = now.AddMinutes(Mins(b.Kv.TryGetValue("delay", out v) ? v : null, 1)); continue; } }
                    if (b.Kind == "TBEACON") { TrackerTick(b, now); continue; }
                    // 3.65.0: with a GPS feed the position beacon goes out from where you are, more often on the move
                    var live = b.Kind == "PBEACON" ? GpsFeed.Where() : null;
                    if (live != null && GpsFeed.Smart && GpsFeed.Follow) { if (GpsFeed.BeaconDue(b.Text, live, now)) Send(b, InfoFor(b, live)); continue; }
                    if (now < t) continue;
                    lock (next) next[b.Text] = now.AddMinutes(Math.Max(0.5, Mins(b.Kv.TryGetValue("every", out v) ? v : null, 10)));
                    Send(b, InfoFor(b, live));
                }
                lock (next) foreach (var k in next.Keys.Where(k => !list.Any(b => b.Text == k)).ToList()) next.Remove(k);
            }
            catch (Exception ex) { Log.Write("Beacons: " + ex.Message); }
        }
        static string InfoFor(B b, Dictionary<string, object> fix)
        {
            string v; var kv = b.Kv; var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (b.Kind == "CBEACON") return kv["info"];
            double lat, lon;
            if (fix != null) { lat = Convert.ToDouble(fix["lat"]); lon = Convert.ToDouble(fix["lon"]); }
            else { lat = double.Parse(kv["lat"], inv); lon = double.Parse(kv["long"], inv); }
            var o = new Dictionary<string, object> { { "lat", lat }, { "lon", lon }, { "sym", Sym(kv) }, { "name", kv.TryGetValue("objname", out v) ? v : "" }, { "comment", kv.TryGetValue("comment", out v) ? v : "" } };
            if (b.Kind == "OBEACON") return ObjectBeacons.Info(o, false);
            string ext = "";
            if (fix != null && fix.ContainsKey("crs") && fix.ContainsKey("spd"))
            { int c = (int)Math.Round(Convert.ToDouble(fix["crs"])) % 360; if (c == 0) c = 360; ext = c.ToString("000") + "/" + Math.Min(999, (int)Math.Round(Convert.ToDouble(fix["spd"]))).ToString("000"); }
            return (kv.TryGetValue("messaging", out v) && v == "1" ? "=" : "!") + ObjectBeacons.Position(o) + ext + (kv.TryGetValue("comment", out v) ? v : "");
        }
        static void Send(B b, string info)
        {
            string call = Station.Call(); if (string.IsNullOrEmpty(call) || call == "N0CALL") return;
            string v; bool ig = b.Kv.TryGetValue("sendto", out v) && v.ToUpperInvariant() == "IG";
            // 3.66.0: your position goes out on every APRS radio ticked for it (once, when it goes both by radio and to the internet)
            Func<B, bool> pos = x => x.Kind == "PBEACON" || x.Kind == "TBEACON"; Func<B, bool> net = x => { string w; return x.Kv.TryGetValue("sendto", out w) && w.ToUpperInvariant() == "IG"; };
            if (pos(b) && (!ig || !current.Any(x => pos(x) && !net(x)))) AprsRadios.Beacon(b.Kv.TryGetValue("via", out v) ? v.ToUpperInvariant() : "WIDE1-1,WIDE2-1", info);
            if (ig) { var e = AprsIs.Send(call, info, "beacon"); Detail = e ?? ""; return; }
            if (RadioShare.Quiet) { Detail = "Paused: Winlink is using the APRS radio"; return; }
            if (ObjectBeacons.SendPacket(call, b.Kv.TryGetValue("via", out v) ? v.ToUpperInvariant() : "", info)) Detail = "";
        }
        // TBEACON: SmartBeaconing (speeds in mph, times m:ss), or a fixed rate, from the GPS CommsUnit reads
        static DateTime lastTrack = DateTime.MinValue; static double lastCrs = -1;
        static void TrackerTick(B b, DateTime now)
        {
            var fix = GpsFeed.Owns(gpsPort) ? GpsFeed.Where() : GpsReader.Fix; if (fix == null) { Detail = GpsReader.Error ?? "Waiting for a GPS fix"; return; }
            double mph = fix.ContainsKey("spd") ? Convert.ToDouble(fix["spd"]) * 1.15078 : 0, crs = fix.ContainsKey("crs") ? Convert.ToDouble(fix["crs"]) : -1;
            double gapMin; string v; bool turn = false;
            if (smart != null && smart.Length >= 7)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture; Func<int, double> n = i => { double d; double.TryParse(smart[i], System.Globalization.NumberStyles.Float, inv, out d); return d; };
                double fast = n(0), fastRate = Mins(smart[1], 1.5), slow = n(2), slowRate = Mins(smart[3], 15), turnTime = Mins(smart[4], 0.25), turnAngle = n(5), turnSlope = n(6);
                gapMin = mph <= slow ? slowRate : mph >= fast ? fastRate : fastRate * fast / mph;
                if (mph > slow && crs >= 0 && lastCrs >= 0)
                {
                    double d = Math.Abs(crs - lastCrs); if (d > 180) d = 360 - d;
                    turn = d > turnAngle + turnSlope / mph && (now - lastTrack).TotalMinutes >= turnTime;
                }
            }
            else gapMin = Math.Max(0.5, Mins(b.Kv.TryGetValue("every", out v) ? v : null, 10));
            if (!turn && (now - lastTrack).TotalMinutes < gapMin) return;
            lastTrack = now; lastCrs = crs;
            Send(b, InfoFor(b, fix));
        }
        public static Dictionary<string, object> Status()
        {
            return new Dictionary<string, object> { { "count", current.Count }, { "detail", Detail }, { "here", KissTnc.Current != null || Jobs.RunsBeaconsHere }, { "gps", GpsReader.Port } };
        }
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
        // Position as an object record for ObjectBeacons.Position, or null if none is set. It comes from the Station settings, in the
        // order the page reads them. The copy kept with the internet beacon is only a last resort: it's as old as its last save (3.62.4).
        // 3.65.0: a GPS feed moves the station; live: false gives the fixed place in the settings.
        public static Dictionary<string, object> Pos(bool live = true)
        {
            var gps = live ? GpsFeed.Where() : null;
            var c = IsBeacon.Cfg(); double lat = 0, lon = 0; var inv = System.Globalization.CultureInfo.InvariantCulture; var f = System.Globalization.NumberStyles.Float;
            string sym = S(c, "sym"), comment = S(c, "comment"), conf = Conf(), v; bool got = false;
            var pb = System.Text.RegularExpressions.Regex.Match(conf, @"^[ \t]*PBEACON[ \t]+(.*)$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (pb.Success)
            {
                var kv = Beacons.Kv(pb.Groups[1].Value);
                if (kv.ContainsKey("symbol")) sym = Beacons.Sym(kv) ?? sym;
                comment = kv.TryGetValue("comment", out v) ? v : "";
                if (Beacons.Num(kv, "lat") && Beacons.Num(kv, "long")) { lat = double.Parse(kv["lat"], f, inv); lon = double.Parse(kv["long"], f, inv); got = true; }
            }
            if (!got)
            {
                var kept = ConfMeta.Value(Path.Combine(Program.ToolDir ?? "", "direwolf.conf"), "location");
                var m = System.Text.RegularExpressions.Regex.Match(kept != null ? "# CommsUnit location: " + kept : conf, @"^# (?:CommsUnit|Dire Wolf Studio) location: (\S+) (\S+)", System.Text.RegularExpressions.RegexOptions.Multiline);
                got = m.Success && double.TryParse(m.Groups[1].Value, f, inv, out lat) && double.TryParse(m.Groups[2].Value, f, inv, out lon);
            }
            if (!got && !(double.TryParse(S(c, "lat"), f, inv, out lat) && double.TryParse(S(c, "lon"), f, inv, out lon)) && gps == null) return null;
            if (gps != null) { lat = Convert.ToDouble(gps["lat"]); lon = Convert.ToDouble(gps["lon"]); }
            if (sym.Length != 2) sym = "/-";
            return new Dictionary<string, object> { { "lat", lat }, { "lon", lon }, { "sym", sym }, { "comment", comment.Length > 43 ? comment.Substring(0, 43) : comment } };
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
        public static void OnRadio(string via, string line) { var m = Hdr.Match(line.Trim()); if (m.Success) Handle(m.Groups[2].Value, m.Groups[3].Value, Unescape(m.Groups[4].Value), via); }
        static bool CanSend(string via) { return AprsRadios.IsVia(via) ? AprsRadios.Ready(via) : via == "rf" ? RfReady : IsReady; }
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
            { string to0 = info.Substring(1, 9).Trim().ToUpperInvariant(); if (to0.StartsWith("BLN")) { Bulletins.Heard(src, to0, info.Substring(11), AprsRadios.IsVia(via) ? "rf" : via); return; } }
            string me = AprsRadios.IsVia(via) ? AprsRadios.CallFor(via) : Station.Call(); if (string.IsNullOrEmpty(me)) return;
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
            if (grp != null && AprsRadios.IsVia(via)) return;   // groups go to members on other frequencies and the internet: not from a radio that's kept apart
            if (!query && grp == null) return;

            // Acknowledge each copy (at most every 10 s), but act only once per message.
            if (no.Length > 0) { string k = src + "|" + to + "|" + no; bool send; lock (gate) { DateTime t; send = !acked.TryGetValue(k, out t) || (Mono.Utc - t).TotalSeconds > 10; if (send) acked[k] = Mono.Utc; } if (send) SendNow(me, src, "ack" + no, via, true); }
            string key = src + "|" + to + "|" + (no.Length > 0 ? no : text);
            lock (gate)
            {
                DateTime t; if (seen.TryGetValue(key, out t) && (Mono.Utc - t).TotalMinutes < 30) return;
                seen[key] = Mono.Utc;
                foreach (var k in seen.Where(x => (Mono.Utc - x.Value).TotalMinutes > 60).Select(x => x.Key).ToList()) seen.Remove(k);
                foreach (var k in acked.Where(x => (Mono.Utc - x.Value).TotalMinutes > 60).Select(x => x.Key).ToList()) acked.Remove(k);
            }
            if (query) Answer(me, src, dstPath, text, via);
            else Groups.Incoming(grp, src, text, via, memberReply);
        }

        // ---- answering ?APRSP, ?APRST / ?PING?, ?APRS?, ?VER
        static readonly Dictionary<string, DateTime> answered = new Dictionary<string, DateTime>();
        static void Answer(string me, string src, string dstPath, string text, string via)
        {
            if (!CanSend(via)) return;
            string q = text.ToUpperInvariant().Split(' ')[0];
            if (q == "?PING" || q == "?PING?") q = "?APRST"; if (q == "?APRSV" || q == "?ABOUT") q = "?VER";
            lock (gate) { DateTime t; string k = src + q; if (answered.TryGetValue(k, out t) && (Mono.Utc - t).TotalMinutes < 5) { Log.Write("Query " + q + " from " + src + " ignored: answered less than 5 minutes ago"); return; } answered[k] = Mono.Utc; }
            string reply = null;
            if (q == "?APRSP")
            {
                var pos = Station.Pos();
                if (pos == null) reply = "No position is set for this station.";
                else
                {
                    string info = "=" + ObjectBeacons.Position(pos) + Convert.ToString(pos["comment"]);
                    if (AprsRadios.IsVia(via)) AprsRadios.Send(via, me, Path, info); else if (via == "rf") ObjectBeacons.SendPacket(me, Path, info); else AprsIs.Send(me, info, "position (answering " + src + ")");
                }
            }
            else if (q == "?APRST") reply = src + ">" + dstPath;
            else if (q == "?APRS?") reply = "?APRSP ?APRST ?PING? ?VER";
            else if (q == "?VER") reply = "CommsUnit " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + " with Dire Wolf";
            if (reply != null) SendNow(me, src, reply.Length > 67 ? reply.Substring(0, 67) : reply, via, false);
            Log.Write("Answered " + q + " from " + src + " by " + (via == "is" ? "internet" : "radio"));
            Events.Publish(new Dictionary<string, object> { { "type", "autoAnswer" }, { "from", src }, { "q", q }, { "via", via == "is" ? "is" : "rf" }, { "ts", Jobs.Now() } });
        }

        // ---- sending
        static readonly Queue<DateTime> rfTimes = new Queue<DateTime>();
        public static bool SendNow(string from, string to, string text, string via, bool isAck)
        {
            string info = ":" + to.PadRight(9) + ":" + text;
            if (via == "is") return AprsIs.Send(from, info, (isAck ? "ack to " : "message to ") + to) == null;
            lock (rfTimes)
            {
                while (rfTimes.Count > 0 && (Mono.Utc - rfTimes.Peek()).TotalSeconds > 60) rfTimes.Dequeue();
                if (rfTimes.Count >= 20 && !isAck) return false;   // radio: at most 20 of our messages a minute
                rfTimes.Enqueue(Mono.Utc);
            }
            return AprsRadios.IsVia(via) ? AprsRadios.Send(via, from, Path, info) : isAck && AprsNet.Here ? ObjectBeacons.SendPacket(from, Path, info) : AprsNet.Send(from, Path, info).Count > 0;
        }

        // Messages that want an acknowledgement: resent after 30, 60 and 120 s, one transmission per second at most.
        public static class Outbox
        {
            class Item { public string From, To, Text, No, Via; public int Tries; public DateTime Next, Added = Mono.Utc; }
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
                    items.Add(new Item { From = from, To = to, Text = text.Length > 67 ? text.Substring(0, 67) : text, No = no, Via = via, Next = Mono.Utc });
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
                    int stale = items.RemoveAll(x => (Mono.Utc - x.Added).TotalMinutes > 30);   // e.g. waiting for a radio that never came back
                    if (stale > 0) Log.Write("Dropped " + stale + " group message(s) that couldn't be sent within 30 minutes");
                    it = items.Where(x => x.Next <= Mono.Utc && (x.Via == "rf" ? RfReady : IsReady)).OrderBy(x => x.Next).FirstOrDefault();
                    if (it == null) return;
                    if (it.Tries >= 4) { items.Remove(it); Log.Write("Message to " + it.To + " not acknowledged after 4 tries: " + it.Text); return; }
                    it.Tries++; it.Next = Mono.Utc.AddSeconds(Waits[Math.Min(it.Tries - 1, 2)]);
                }
                if (!SendNow(it.From, it.To, it.Text + "{" + it.No, it.Via, false)) lock (items) { it.Tries--; it.Next = Mono.Utc.AddSeconds(5); }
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
            try { log = File.Exists(LogPath) ? Program.Json.Deserialize<Dictionary<string, List<Dictionary<string, object>>>>(File.ReadAllText(LogPath)) : null; } catch (Exception qx) { Noticed.Note(qx); }
            return log ?? (log = new Dictionary<string, List<Dictionary<string, object>>>());
        }
        static void AddLog(string grp, string from, string text, string kind)
        {
            var l = Log2(); List<Dictionary<string, object>> list;
            if (!l.TryGetValue(grp, out list)) l[grp] = list = new List<Dictionary<string, object>>();
            list.Add(new Dictionary<string, object> { { "ts", Jobs.Now() }, { "from", from }, { "text", text }, { "kind", kind } });
            if (list.Count > 300) list.RemoveRange(0, list.Count - 300);
            try { File.WriteAllText(LogPath, Program.Json.Serialize(l)); } catch (Exception qx) { Noticed.Note(qx); }
        }

        static readonly Dictionary<string, Tuple<string, DateTime>> lastRelay = new Dictionary<string, Tuple<string, DateTime>>();
        // A member replying to your callsign (instead of the group name) within 30 minutes of a relay from one group.
        public static string MemberReplyGroup(string call)
        {
            lock (gate)
            {
                Tuple<string, DateTime> t;
                if (!lastRelay.TryGetValue(call, out t) || (Mono.Utc - t.Item2).TotalMinutes > 30) return null;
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
                while (q.Count > 0 && (Mono.Utc - q.Peek()).TotalMinutes > 10) q.Dequeue();
                if (q.Count >= 6) { if (q.Count == 6) Reply(g, src, via, "Slow down: " + grp + " takes 6 messages per 10 minutes."); q.Enqueue(Mono.Utc); AddLog(grp, src, t + "  (held back: too many)", "sys"); Changed(); return; }
                q.Enqueue(Mono.Utc);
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
                lastRelay[kv.Key] = Tuple.Create(grp, Mono.Utc); n++;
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
            if ((Mono.Utc - lastExpire).TotalSeconds < 60) return; lastExpire = Mono.Utc;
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
                    { "replyWindow", lastRelay.Where(x => (Mono.Utc - x.Value.Item2).TotalMinutes < 30).Select(x => x.Key).ToList() },
                    { "autoAnswer", MsgHost.AutoAnswer }, { "me", Station.Call() }, { "outbox", MsgHost.Outbox.Count } };
            }
        }
        static void Changed() { ThreadPool.QueueUserWorkItem(_ => { try { Events.Publish(new Dictionary<string, object> { { "type", "groups" }, { "state", State() }, { "ts", Jobs.Now() } }); } catch (Exception qx) { Noticed.Note(qx); } }); }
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
        static void SaveList(List<Dictionary<string, object>> l) { Settings.Set("acSend", Program.Json.Serialize(l)); Links.MineDirty = true; Changed(l); }
        public static Dictionary<string, object> Auto()
        {
            try { return Smarter(Program.Json.Deserialize<Dictionary<string, object>>(Settings.Get("acSendAuto") ?? "{}") ?? new Dictionary<string, object>()); }
            catch { return new Dictionary<string, object>(); }
        }
        // 3.97.0: "smart" goes by speed. Settings from before it that still have the 2 minutes they came with get it; a rate somebody chose stays.
        static Dictionary<string, object> Smarter(Dictionary<string, object> d) { if (!d.ContainsKey("smart")) d["smart"] = Every(L(d, "every")) == 2; d["every"] = Every(L(d, "every")); return d; }
        static bool On(Dictionary<string, object> d, string k) { return S(d, k) == "True" || S(d, k) == "true"; }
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
                    Settings.Set("shSendAuto", Program.Json.Serialize(d)); return ShipsOnly(d);
                }
                return ShipsOnly(Program.Json.Deserialize<Dictionary<string, object>>(j) ?? new Dictionary<string, object>());
            }
            catch { return new Dictionary<string, object>(); }
        }
        // 3.97.0: the ferries' own switch is gone (Jamie), and with it the one beside it. On with only the ferries ticked is off now: nothing starts that wasn't chosen.
        static Dictionary<string, object> ShipsOnly(Dictionary<string, object> d) { if (d.ContainsKey("ships") && !On(d, "ships")) d["on"] = false; d.Remove("ships"); d.Remove("wsf"); return Smarter(d); }
        public static void SetShipAuto(bool on, string via, long every, string from, string path)
        {
            Settings.Set("shSendAuto", Program.Json.Serialize(new Dictionary<string, object> { { "on", on }, { "via", Via(via) }, { "every", Every(every) }, { "smart", every == 0 }, { "from", on ? From(from) : (from ?? "") }, { "path", Path(path) } }));
            List<Dictionary<string, object>> gone;
            lock (gate) { var l = List(); gone = l.Where(x => Convert.ToBoolean(x.ContainsKey("auto") ? x["auto"] : false) && S(x, "hex").StartsWith("S:") && !on).ToList(); Rate(l, true, every); l.RemoveAll(gone.Contains); SaveList(l); }
            foreach (var e in gone) Kill(e, "automatic sending changed");
            ThreadPool.QueueUserWorkItem(_ => Tick());
        }
        // A new rate for the ones already going out by themselves
        static void Rate(List<Dictionary<string, object>> l, bool ships, long every) { foreach (var x in l.Where(x => On(x, "auto") && S(x, "hex").StartsWith("S:") == ships)) { x["smart"] = every == 0; if (every != 0) x["every"] = Every(every); } }
        // How long until the next one, with nothing changing. Smart: as SmartBeaconing for this station's own GPS, by speed: 1.5 minutes at 60 mph and up, 4 for a ship at
        // 20 knots, 10 when slow. Parked aircraft and ships at anchor slow down either way: 2, 4, 8, 16 then 30 minutes (or the chosen rate if slower).
        static double Gap(Dictionary<string, object> e, Adsb.Snap a)
        {
            bool smart = On(e, "smart"); double every = L(e, "every"), mph = a.Spd * 1.15078;
            if (Parked(a)) return Math.Min(30, Math.Max(smart ? 2 : every, Math.Pow(2, Math.Max(1, Math.Min(5, L(e, "still") + 1)))));
            return !smart ? every : a.Spd < 0 ? 2 : Math.Max(1.5, Math.Min(10, 90 / Math.Max(1, mph)));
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
            string comment = ext + alt + " " + (a.Ship ? (a.Role == "cg" ? "Coast Guard " : a.Role == "wsf" ? "WA State Ferry " : a.Role == "med" ? "Medical " : a.Role == "fire" ? "Fireboat " : "") + "MMSI " + a.N + " via AIS" : (what + "via ADS-B").Trim());
            // 3.81.0: who it belongs to comes first, then the model if all of it fits. Without an owner to name, as before.
            if (!a.Ship)
            {
                string head = (ext + alt + " ").TrimStart(), who = AcRegistry.OwnerText(a.Owner, a.OwnerType, a.Role, 43 - head.Length), mdl = (a.Model ?? "").Trim();
                if (who.Length > 0) comment = head + who + (mdl.Length > 0 && head.Length + who.Length + 2 + mdl.Length <= 43 ? ", " + mdl : "");
            }
            if (comment.Length > 43) comment = comment.Substring(0, 43);
            return new Dictionary<string, object> { { "name", S(e, "name") }, { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) }, { "sym", a.Ship ? (a.Sail ? "/Y" : "/s") : Sym(a.Kind) },
                { "comment", comment.Trim() }, { "from", S(e, "from") }, { "path", S(e, "path") }, { "via", S(e, "via") }, { "ac", "1" } };
        }

        // What each one's comment says now
        public static Dictionary<string, object> Says()
        {
            var all = All(); var d = new Dictionary<string, object>();
            foreach (var e in List()) { var a = all.FirstOrDefault(x => x.Hex == S(e, "hex")); if (a != null) d[a.Hex] = S(Rec(e, a), "comment"); } return d;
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
                    if (l.Count >= MaxAtOnce) throw new Exception("At most " + MaxAtOnce + " aircraft and ships can be sent to APRS at once. Stop one first.");
                    e = new Dictionary<string, object> { { "hex", hex }, { "name", NameFor(a) } }; l.Add(e);
                }
                e["via"] = via; e["every"] = Every(every); e["smart"] = every == 0; e["from"] = from; e["path"] = path; e["auto"] = false; e["last"] = 0L;
                KillQueue.Cancel(S(e, "name"));
                SaveList(l);
            }
            Log.Write("Sending aircraft " + hex + " to APRS as object " + S(e, "name") + " by " + via + (every == 0 ? ", smart rate" : " every " + S(e, "every") + " min"));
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
        // For linked stations: what this one could send right now, and how
        public static Dictionary<string, object> Offers()
        {
            bool rf = Jobs.TncRunning && !RadioShare.Quiet, inet = (AprsIs.Verified && AprsIs.TxEnabled) || Links.CanRelayIs; var d = new Dictionary<string, object>();
            foreach (var e in List()) { string v = S(e, "via"); bool r = v != "is" && rf, i = v != "rf" && inet; if (r || i) d[S(e, "hex")] = r && i ? "both" : r ? "rf" : "is"; } return d;
        }
        static HashSet<string> SkipList() { return new HashSet<string>((Settings.Get("acSendSkip") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)); }
        static List<Adsb.Snap> All() { var l = Adsb.All(); l.AddRange(Ais.Snaps()); return l; }
        // 3.97.0: medical ships and fireboats too, as medical and firefighting aircraft already were; ferries no longer
        static bool AutoRole(Adsb.Snap a) { return a.Role == "law" || a.Role == "fire" || a.Role == "med" || a.Role == "cg" || (a.Ship && a.Role == "sar"); }
        public static void SetAuto(bool on, string via, long every, string from, string path) { SetAuto(on, via, every, from, path, true, false, false); }
        public static void SetAuto(bool on, string via, long every, string from, string path, bool planes, bool ships, bool wsf)
        {
            on = on && (planes || ships || wsf);
            ShipAuto();   // carry any old ship choices over first
            var d = new Dictionary<string, object> { { "on", on && planes }, { "via", Via(via) }, { "every", Every(every) }, { "smart", every == 0 }, { "from", on ? From(from) : (from ?? "") }, { "path", Path(path) }, { "planes", true } };
            Settings.Set("acSendAuto", Program.Json.Serialize(d));
            if (on && planes) lock (gate) { var l = List(); Rate(l, false, every); SaveList(l); }
            else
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

        static readonly Dictionary<string, long> lastHeard = new Dictionary<string, long>();
        static int busy;
        static void Tick()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                var planes = All().ToDictionary(x => x.Hex);
                var auto = Auto(); bool autoOn = S(auto, "on") == "True" || S(auto, "on") == "true";
                var sauto = ShipAuto(); bool shipOn = S(sauto, "on") == "True" || S(sauto, "on") == "true";
                var toKill = new List<Tuple<Dictionary<string, object>, string>>(); var toSend = new List<Tuple<Dictionary<string, object>, Adsb.Snap>>();
                lock (gate)
                {
                    var l = List(); bool changed = false;
                    if (autoOn || shipOn)
                    {
                        var skip = SkipList();
                        foreach (var a in planes.Values.Where(x => (x.Ship ? shipOn : autoOn) && AutoRole(x) && x.Age < (x.Ship ? 600 : 60) && !skip.Contains(x.Hex)))
                        {
                            if (l.Any(x => S(x, "hex") == a.Hex) || l.Count >= MaxAtOnce) continue;
                            var c = a.Ship ? sauto : auto;
                            l.Add(new Dictionary<string, object> { { "hex", a.Hex }, { "name", NameFor(a) }, { "via", Via(S(c, "via")) }, { "every", Every(L(c, "every")) }, { "smart", On(c, "smart") },
                                { "from", S(c, "from") }, { "path", S(c, "path") }, { "auto", true }, { "last", 0L }, { "role", a.Role ?? "" } });
                            changed = true;
                        }
                    }
                    foreach (var e in l.ToList())
                    {
                        Adsb.Snap a; planes.TryGetValue(S(e, "hex"), out a);
                        bool isAuto = Convert.ToBoolean(e.ContainsKey("auto") ? e["auto"] : false);
                        bool isShip = S(e, "hex").StartsWith("S:");
                        // 3.97.0: a ship that was lying still when last sent is kept for an hour: with patchy reception it was removed after 10 minutes, and began again at 2.
                        // What isn't heard isn't sent either. Measured here, because a ship leaves the list before the hour is up.
                        long heardAt; string id = S(e, "hex"); if (a != null) lastHeard[id] = Mono.Ms - (long)(a.Age * 1000); else if (!lastHeard.ContainsKey(id)) lastHeard[id] = Mono.Ms; heardAt = lastHeard[id];
                        bool lying = isShip && L(e, "still") > 0 && (a == null || Parked(a)); double quiet = (Mono.Ms - heardAt) / 1000.0, most = (!isShip ? 180 : lying ? 3600 : 600) / (Devices.Fake && Settings.Get("quietFast") == "true" ? 60.0 : 1);   // the checks can't wait an hour
                        string why = quiet > most ? (!isShip ? "no position for 3 minutes" : lying ? "not heard for an hour" : "not heard for 10 minutes") : isAuto && ((isShip && !shipOn) || (!isShip && !autoOn) || (a != null && !AutoRole(a))) ? "no longer tagged" : null;
                        if (why != null) { l.Remove(e); lastHeard.Remove(id); toKill.Add(Tuple.Create(e, why)); changed = true; continue; }
                        if (a == null || a.Age > (isShip ? 600 : 180)) continue;
                        double every = Gap(e, a), since = Mono.Since(L(e, "last")); if (On(e, "smart") && L(e, "every") != (long)Math.Ceiling(every)) { e["every"] = (long)Math.Ceiling(every); changed = true; }   // what the cards say
                        bool timer = since >= every * 60000 - 5000, smart = since >= 60000 && Changed(e, a);
                        if (timer || smart) { e["why"] = smart && !timer ? "change" : "timer"; toSend.Add(Tuple.Create(e, a)); }
                    }
                    if (changed) SaveList(l);
                }
                foreach (var k in toKill) Kill(k.Item1, k.Item2);
                foreach (var t in toSend)
                {
                    var rec = Rec(t.Item1, t.Item2);
                    // 3.77.0: linked stations with the same one: it goes out once on each channel, and once to APRS-IS
                    string by, how = OneSender.Mine(S(t.Item1, "hex"), S(t.Item1, "via"), out by);
                    lock (gate) { var l0 = List(); var e0 = l0.FirstOrDefault(x => S(x, "hex") == S(t.Item1, "hex")); if (e0 != null && (S(e0, "by") != by || !e0.ContainsKey("how") || S(e0, "how") != how)) { e0["by"] = by; e0["how"] = how; SaveList(l0); } }
                    if (how.Length == 0) continue; rec["via"] = how;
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
                foreach (var ch in via == "both" ? new[] { "rf", "is" } : new[] { via == "is" || AprsRadios.IsVia(via) ? via : "rf" })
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
                    due = l.Where(x => (L(x, "due") <= now || L(x, "due") > now + Steps[Steps.Length - 1] * 1000L + 1500) && (S(x, "via") == "is" ? inet : AprsRadios.IsVia(S(x, "via")) ? AprsRadios.Ready(S(x, "via")) : rf)).ToList();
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
        static void SaveList(List<Dictionary<string, object>> l) { Settings.Set("objects", Program.Json.Serialize(l)); Links.MineDirty = true; }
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
            try { Save(c); } catch (Exception qx) { Noticed.Note(qx); }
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
            if (S(o, "via") != "is") { string no = NotByRadio(Links.ObjectCall() ?? from) ?? path.Split(',').Select(NotByRadio).FirstOrDefault(x => x != null); if (no != null) throw new Exception(no); }
            int every = (int)D(o, "every"); if (every < 0) every = 0; if (every > 0 && every < 5) every = 5;
            // A multiline drawing (" }…{id}" at the end) needs more room than the usual 43 characters; a packet still fits in 256.
            string comment = S(o, "comment"); int maxC = System.Text.RegularExpressions.Regex.IsMatch(comment, @"\}[a-l][0-9?][!-~][!-z]*\{[0-9A-Za-z]{5}\s*$") ? 200 : 43; if (comment.Length > maxC) comment = comment.Substring(0, maxC);
            var rec = new Dictionary<string, object> {
                { "name", name }, { "lat", Math.Round(lat, 5) }, { "lon", Math.Round(lon, 5) }, { "sym", sym }, { "comment", comment },
                { "path", path }, { "every", every }, { "from", from }, { "last", Jobs.Now() }, { "step", 0 },   // being sent now; the timer mustn't send it again
                { "via", S(o, "via") == "is" || S(o, "via") == "both" || AprsRadios.IsVia(S(o, "via")) ? S(o, "via") : "rf" } };
            // 3.66.0: an object on a second APRS radio stays on it when a linked station edits it (that station doesn't know this one's radios)
            if (S(o, "routed") == "1") { var ex = List().FirstOrDefault(x => S(x, "name") == (old.Length > 0 ? old : name)); if (ex != null && AprsRadios.IsVia(S(ex, "via"))) rec["via"] = S(ex, "via"); }
            if (AprsRadios.IsVia(S(rec, "via")) && !AprsRadios.Known(S(rec, "via"))) throw new Exception("The radio this object goes out on isn't set up any more. Pick another under Send by.");
            if (S(o, "nc") == "1") rec["nc"] = "1";   // sent for the Control Station
            if (S(o, "taken").Length > 0) rec["taken"] = S(o, "taken");   // taken over from another station's object
            Dictionary<string, object> killed = null;
            KillQueue.Cancel(name);
            lock (gate)
            {
                var l = List();
                if (l.Any(x => S(x, "name") == name && name != old)) throw new Exception("There's already an object named " + name + ".");
                int i = l.FindIndex(x => S(x, "name") == (old.Length > 0 ? old : name));
                if (D(o, "until") > 0) rec["until"] = (long)D(o, "until"); else if (i >= 0 && D(l[i], "until") > 0 && !o.ContainsKey("until")) rec["until"] = (long)D(l[i], "until");
                rec["sentAt"] = i >= 0 && S(l[i], "name") == name ? SentAt(l[i]) : 0L;   // a new name hasn't been sent yet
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
        // 3.90.0: the station's ID while Winlink has the APRS radio on a gateway's frequency
        public static bool IdPacket(string info)
        {
            if (Demo.Playing || !Jobs.TncRunning || KissPort == 0) return false;
            try { using (var c = new TcpClient()) { c.Connect(IPAddress.Loopback, KissPort); var st = c.GetStream(); var f = Kiss(Ax25(Station.Call(), "ID", "", info)); st.Write(f, 0, f.Length); st.Flush(); Thread.Sleep(200); } return true; }
            catch (Exception ex) { Log.Write("Couldn't send the station's ID: " + ex.Message); return false; }
        }
        // Any packet by radio through Dire Wolf's KISS port.
        public static bool SendPacket(string from, string path, string info)
        {
            if (RadioShare.Quiet) { Log.Write("Not sent by radio (Winlink is using the APRS radio): " + from + ":" + info); return false; }
            if (Demo.Playing || !Jobs.TncRunning || KissPort == 0) return false;
            try
            {
                using (var c = new TcpClient())
                {
                    c.Connect(IPAddress.Loopback, KissPort);
                    var st = c.GetStream(); var frame = Kiss(Ax25(from, "APDW18", path, info));
                    st.Write(frame, 0, frame.Length); st.Flush(); Thread.Sleep(200); if (info.Length > 0 && ":;)>=!@".IndexOf(info[0]) >= 0) Operator.IdAfter();
                }
                OneSender.Sent(); Log.Write("Sent " + from + ">APDW18" + (path.Length > 0 ? "," + path : "") + ":" + info);
                return true;
            }
            catch (Exception ex) { Log.Write("Couldn't send by radio: " + ex.Message); return false; }
        }
        public static bool SendRaw(Dictionary<string, object> o) { return Send(o, false); }
        // Send an AX.25 frame exactly as given (the digipeater keeps the source, destination and used digis).
        public static bool SendFrame(byte[] ax25, string what)
        {
            if (RadioShare.Quiet) return false;
            if (Demo.Playing || !Jobs.TncRunning || KissPort == 0) return false;
            try
            {
                using (var c = new TcpClient()) { c.Connect(IPAddress.Loopback, KissPort); var st = c.GetStream(); var f = Kiss(ax25); st.Write(f, 0, f.Length); st.Flush(); Thread.Sleep(150); }
                return true;
            }
            catch (Exception ex) { Log.Write("Couldn't send " + what + " by radio: " + ex.Message); return false; }
        }

        public static void TncReady() { ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(3000); Tick(); Links.StatusNow(); }); }

        // 3.88.0: an object with an end is removed from every map when its time is up, whether or not it can be sent now
        static long wallE;
        static void Ended()
        {
            long now = Jobs.Now(), back = Mono.WentBack(ref wallE); List<string> names;
            lock (gate)
            {
                var l = List(); var u = l.Where(o => D(o, "until") > 0).ToList(); if (u.Count == 0) return; if (back > 0) { foreach (var o in u) o["until"] = (long)D(o, "until") - back; SaveList(l); }
                names = u.Where(o => D(o, "until") < now).Select(o => S(o, "name")).ToList();
            }
            foreach (var n in names)
            {
                var o = Get(n); if (o == null) continue; Log.Write("Object " + n + " removed: its time is up"); if (S(o, "nc") != "1" || !Links.EndPub(n)) Delete(n);
                Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", n }, { "kill", true }, { "ts", now } });
            }
        }
        static long wall;
        static void Tick()
        {
            try { Ended(); } catch (Exception qx) { Noticed.Note(qx); }
            bool rf = AprsNet.Any, inet = (AprsIs.Verified && AprsIs.TxEnabled) || Links.CanRelayIs;
            if (!rf && !inet && !AprsRadios.Any) return;
            List<Dictionary<string, object>> due;
            long now = Jobs.Now(), back = Mono.WentBack(ref wall);
            // Decay: after a change the object goes out again after 2, 4, 8, 16 minutes..., settling at its own rate.
            Func<Dictionary<string, object>, double> gap = o => Math.Min(D(o, "every"), Math.Pow(2, Math.Max(1, Math.Min(5, D(o, "step")))));
            lock (gate)
            {
                // The clock was set back: the waits stay as long as they were. One far ahead even so was saved before a change made while
                // CommsUnit was closed (a minute apart is normal for several sent in turn): it's due.
                var l = List(); bool ch = false; long far = now + 60000L * (l.Count + 2);
                foreach (var o in l) { long t = (long)D(o, "last"), u = t > 0 ? t - back : t; if (u > far) u = 1; if (u != t) { o["last"] = u; ch = true; } }
                if (ch) SaveList(l);
            }
            lock (gate) due = List().Where(o => S(o, "paused") != "1" && D(o, "every") > 0 && now - (long)D(o, "last") >= gap(o) * 60000 - 15000)
                .Where(o => AprsRadios.IsVia(S(o, "via")) ? AprsRadios.Ready(S(o, "via")) : S(o, "via") == "is" ? inet : S(o, "via") == "both" ? (rf || inet) : rf).ToList();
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
            lock (sentNow) { DateTime t; if (sentNow.TryGetValue(name, out t) && (Mono.Utc - t).TotalSeconds < 30) return name + " was sent " + (int)(Mono.Utc - t).TotalSeconds + " seconds ago; it can go again in " + (30 - (int)(Mono.Utc - t).TotalSeconds) + " seconds."; sentNow[name] = Mono.Utc; }
            if (Links.ObjectsGoToNc && S(o, "nc") != "1" && !AprsRadios.IsVia(S(o, "via"))) { Links.RequestObject(o, false); return "Asked the Control Station to send " + name + "."; }
            string via = S(o, "via");
            bool ok = Send(o, false);
            string how = via == "is" ? "to APRS-IS" : via == "both" ? "by radio and APRS-IS" : "by radio";
            if (ok) return "Sent " + name + " " + how + ".";
            return "Couldn't send " + name + " now: " + (AprsRadios.IsVia(via) ? "that radio isn't ready" : via != "is" && !AprsNet.Any ? "no APRS radio is running here or at a linked CommsUnit" : "APRS-IS isn't available") + ". It goes out as soon as it can.";
        }
        public static string SendAllNow()
        {
            List<string> names; lock (gate) names = List().Select(x => S(x, "name")).ToList();
            if (names.Count == 0) return "There are no objects to send.";
            new Thread(() => { foreach (var n in names) { try { Log.Write("Send all now: " + SendNow(n)); } catch (Exception qx) { Noticed.Note(qx); } Thread.Sleep(3000); } }) { IsBackground = true, Name = "objects-sendall" }.Start();
            return "Sending " + names.Count + " object" + (names.Count == 1 ? "" : "s") + ", 3 seconds apart.";
        }

        // 3.58.0: when an object last went out ("sentAt"), kept apart from "last", which the timer sets to 0 to try again.
        // 0: it hasn't been sent. Objects saved by older versions have only "last", which counts once a send has gone through.
        public static long SentAt(Dictionary<string, object> x) { return x.ContainsKey("sentAt") ? (long)D(x, "sentAt") : D(x, "step") >= 1 ? (long)D(x, "last") : 0; }
        static void KeepSent(Dictionary<string, object> x, bool sentNow) { x["sentAt"] = sentNow ? Jobs.Now() : SentAt(x); }

        static bool Send(Dictionary<string, object> o, bool kill)
        {
            if (Demo.Playing) return false;   // presentation mode: nothing is transmitted
            string from = Links.ObjectCall() ?? S(o, "from"), path = S(o, "path"), via = S(o, "via");   // the Control Station's (or this station's) object callsign
            string info = Info(o, kill);
            bool toIs = via == "is" || via == "both", toRf = via != "is";
            bool isOk = false;
            if (!AprsRadios.IsVia(via)) History.Aprs((from ?? "N0CALL") + ">APDW18:" + info, Jobs.Now());   // your own objects are in the playback history too
            if (toIs)
            {
                var err = AprsIs.Send(from, info, (kill ? "removed object " : "object ") + S(o, "name"));
                if (err != null) Log.Write("Object " + S(o, "name") + " not sent to APRS-IS: " + err); else isOk = true;
            }
            if (!toRf)
            {
                if (isOk && !kill) lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { x["last"] = x["sentAt"] = Jobs.Now(); x["step"] = D(x, "step") + 1; SaveList(l); } }
                else if (!isOk && !kill) lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { KeepSent(x, false); x["last"] = 0L; SaveList(l); } }
                if (!S(o, "ac").Equals("1")) Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", S(o, "name") }, { "sent", isOk }, { "kill", kill }, { "ts", Jobs.Now() } });
                return isOk;
            }
            if (AprsRadios.IsVia(via))   // 3.66.0: on a second APRS radio
            {
                bool sent = AprsRadios.Send(via, from, path, info); if (sent && !kill) HeardBack.Out(S(o, "name"), from, new[] { Connections.List().Where(c => "c:" + Connections.S(c, "id") == via).Select(c => Connections.S(c, "name")).FirstOrDefault() ?? "" });
                if (!kill) lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { if (sent) { x["last"] = x["sentAt"] = Jobs.Now(); x["step"] = D(x, "step") + 1; } else { KeepSent(x, false); x["last"] = 0L; } SaveList(l); } }
                if (!S(o, "ac").Equals("1")) Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", S(o, "name") }, { "sent", sent }, { "kill", kill }, { "ts", Jobs.Now() } });
                return sent;
            }
            if (!S(o, "ac").Equals("1") && Links.AnyReach)   // 3.77.0: on the linked stations' radios too, one for each area
            {
                var outs = AprsNet.Send(from, path, info); bool went = outs.Count > 0; if (went && !kill) HeardBack.Out(S(o, "name"), from, outs.Select(x => x.Length == 0 ? Links.MyNamePublic : x));
                if (kill && !went) Log.Write("Object " + S(o, "name") + " removed, but no APRS radio is running to say so");
                if (!kill) lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { if (went) { x["last"] = x["sentAt"] = Jobs.Now(); x["step"] = D(x, "step") + 1; } else { KeepSent(x, isOk); x["last"] = 0L; } SaveList(l); } }
                Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", S(o, "name") }, { "sent", went || isOk }, { "kill", kill }, { "ts", Jobs.Now() } });
                return went || isOk;
            }
            string text = from + ">APDW18" + (path.Length > 0 ? "," + path : "") + ":" + info;
            if (!Jobs.TncRunning || KissPort == 0 || RadioShare.Quiet)
            {
                Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", S(o, "name") }, { "sent", false }, { "kill", kill }, { "ts", Jobs.Now() } });
                if (kill) Log.Write("Object " + S(o, "name") + " removed while the TNC is stopped; the kill will be sent when it starts");
                else lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { KeepSent(x, isOk); x["last"] = 0L; SaveList(l); } }   // send when the TNC starts
                return false;
            }
            try
            {
                using (var c = new TcpClient())
                {
                    c.Connect(IPAddress.Loopback, KissPort);
                    var st = c.GetStream();
                    var frame = Kiss(Ax25(from, "APDW18", path, info));
                    st.Write(frame, 0, frame.Length); st.Flush(); if (!kill && !S(o, "ac").Equals("1")) HeardBack.Out(S(o, "name"), from, new[] { Links.MyNamePublic });
                    Thread.Sleep(300);
                }
                if (!kill) lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { x["last"] = x["sentAt"] = Jobs.Now(); x["step"] = D(x, "step") + 1; SaveList(l); } }
                Log.Write("Sent object " + text);
                if (!S(o, "ac").Equals("1")) Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", S(o, "name") }, { "sent", true }, { "kill", kill }, { "ts", Jobs.Now() } });
                return true;
            }
            catch (Exception ex) { Log.Write("Couldn't send object " + S(o, "name") + ": " + ex.Message); if (isOk && !kill) lock (gate) { var l = List(); var x = l.FirstOrDefault(y => S(y, "name") == S(o, "name")); if (x != null) { KeepSent(x, true); SaveList(l); } } return false; }
        }

        public static byte[] Addr(string call, bool last, bool cmd)
        {
            string c = call; int ssid = 0;
            int dash = call.IndexOf('-');
            bool used = call.EndsWith("*"); if (used) c = call = call.TrimEnd('*');   // already sent by that digipeater
            if (dash >= 0) { c = call.Substring(0, dash); int.TryParse(call.Substring(dash + 1), out ssid); }
            var b = new byte[7];
            c = c.PadRight(6).Substring(0, 6);
            for (int i = 0; i < 6; i++) b[i] = (byte)(c[i] << 1);
            b[6] = (byte)(0x60 | ((ssid & 15) << 1) | (last ? 1 : 0) | (cmd || used ? 0x80 : 0));
            return b;
        }

        // 3.84.0: a packet by radio has room for an SSID of 0 to 15. A higher one would go out as another number (-20 as -4), so it
        // isn't sent at all. APRS-IS can carry them, and ones heard from there still show. null, or why not.
        public static string NotByRadio(string call)
        {
            int n, d = (call ?? "").IndexOf('-'); if (d < 0 || !int.TryParse(call.Substring(d + 1).TrimEnd('*'), out n) || n <= 15) return null;
            return call.ToUpperInvariant().TrimEnd('*') + " can't go out by radio: packet radio only has room for an SSID of 0 to 15. Pick one of those.";
        }
        public static byte[] Ax25(string src, string dst, string path, string info)
        {
            foreach (var x in new[] { src, dst }.Concat(path.Split(','))) { var why = NotByRadio(x); if (why != null) throw new Exception(why); }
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
        public static void Init() { timer = new Timer(_ => Tick(), null, 60000, 30000); KissTnc.InitBeacon(); Backup.Init(); Bulletins.Init(); Tempest.Init(); Startup.Migrate(); DataLinks.Init(); Links.Init(); Updater.Init(); MapShare.Init(); Geofences.Init(); WlMail.Init(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(5000); Saver.Refresh(); try { WinService.FixLinks(); } catch (Exception ex) { Log.Write("Shortcuts: couldn't check them: " + ex.Message); } }); }
        public static Dictionary<string, object> Cfg()
        {
            try { var j = Settings.Get("isBeacon"); return string.IsNullOrEmpty(j) ? new Dictionary<string, object>() : Program.Json.Deserialize<Dictionary<string, object>>(j); }
            catch { return new Dictionary<string, object>(); }
        }
        static string S(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        public static string SendNow()
        {
            // Callsign and position as they are under Station now, not as they were when these settings were last saved (3.62.4)
            var c = Cfg(); var o = Station.Pos(); if (o == null) return "set your station's location first (Configuration, Basics)";
            string call = Station.Call() ?? S(c, "call"); o["name"] = "";
            string info = "=" + ObjectBeacons.Position(o) + S(o, "comment");
            string err = AprsIs.Send(call, info, "position beacon");
            if (err == null) { c["last"] = Jobs.Now(); Settings.Set("isBeacon", Program.Json.Serialize(c)); }
            return err;
        }
        static void Tick()
        {
            var c = Cfg();
            int every; int.TryParse(S(c, "every"), out every);
            if (every <= 0 || !AprsIs.TxEnabled || !AprsIs.Verified || Beacons.PositionToInternet) return;
            long last; long.TryParse(S(c, "last"), out last);
            var live = GpsFeed.Follow && GpsFeed.Smart ? GpsFeed.Where() : null;
            if (live != null) { if (!GpsFeed.BeaconDue("is", live, Mono.Utc)) return; }
            else if (Mono.Since(last) < every * 60000L - 30000) return;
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
            try { var d = Program.Json.DeserializeObject(Settings.Get("licCache") ?? "{}") as Dictionary<string, object>; if (d != null) return d; } catch (Exception qx) { Noticed.Note(qx); }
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
        public DateTime LastUse = Mono.Utc;
        public IsLogin(string call, string pass) { Call = License.Base(call); this.pass = (pass ?? "").Trim(); }
        public string Pass { get { return pass; } }
        public void SetPass(string p) { lock (gate) { if (p != pass) { pass = p ?? ""; CloseLocked(); } } }
        public void Close() { lock (gate) CloseLocked(); }
        void CloseLocked() { try { if (client != null) client.Close(); } catch (Exception qx) { Noticed.Note(qx); } client = null; stream = null; verified = false; }
        public void Recheck() { lock (gate) { lastLic = DateTime.MinValue; lastTry = DateTime.MinValue; CloseLocked(); Ensure(); } }
        string Ensure()
        {
            if (Call.Length == 0) return "no callsign";
            if (pass.Length == 0) return "APRS-IS needs " + Call + "'s passcode";
            if (pass != AprsIs.Passcode(Call).ToString()) return "the passcode for " + Call + " isn't right";
            if (lastLic == DateTime.MinValue || (Mono.Utc - lastLic).TotalHours >= 12)
            {
                string note; var why = License.Check(Call, out note); lastLic = Mono.Utc;
                LicenseNote = note; LicenseBlock = why ?? "";
                if (why != null) { State = "blocked"; Detail = why; }
            }
            if (LicenseBlock.Length > 0) return "sending as " + Call + " is blocked: " + LicenseBlock;
            if (client != null && client.Connected && verified) return null;
            if ((Mono.Utc - lastTry).TotalSeconds < 20) return Detail.Length > 0 && State == "error" ? Detail : "connecting to APRS-IS as " + Call;
            lastTry = Mono.Utc;
            if (Net.OfflineMode) { State = "error"; Detail = "working offline"; return Detail; }
            try
            {
                CloseLocked();
                string host = "rotate.aprs2.net"; int port = 14580; var ov = Settings.Get("aprsisServer");
                if (!string.IsNullOrEmpty(ov) && ov.Contains(":")) { host = ov.Substring(0, ov.LastIndexOf(':')); int.TryParse(ov.Substring(ov.LastIndexOf(':') + 1), out port); }
                State = "connecting"; Detail = host;
                var c = new TcpClient(); var ar = c.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(10000)) { try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); } throw new Exception("no APRS-IS server answered"); }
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
                new Thread(() => { try { c.ReceiveTimeout = 0; while (rd.ReadLine() != null) { } } catch (Exception qx) { Noticed.Note(qx); } lock (gate) { if (client == c) { client = null; stream = null; verified = false; State = "idle"; Detail = "Disconnected; reconnects for the next object"; } } }) { IsBackground = true, Name = "aprsis-extra" }.Start();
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
                LastUse = Mono.Utc;
                var e = Ensure(); if (e != null) return e;
                var now = Mono.Utc; DateTime last;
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
                foreach (var k in logins.Where(x => (Mono.Utc - x.Value.LastUse).TotalHours > 2).Select(x => x.Key).ToList()) { logins[k].Close(); logins.Remove(k); }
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
            try { lock (sendGate) { if (stream == null) return; var b = Encoding.ASCII.GetBytes("#filter " + f + "\r\n"); stream.Write(b, 0, b.Length); } curFilter = f; Log.Write("APRS-IS: filter now " + f); } catch (Exception qx) { Noticed.Note(qx); }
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
                var now = Mono.Utc;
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
            lock (gate) { want = false; gen++; try { if (client != null) client.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
            SetState("off", "");
        }

        static void Restart()
        {
            int g;
            lock (gate) { want = true; g = ++gen; try { if (client != null) client.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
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
                    SetState("offline", Demo.Playing ? "Paused for Demo Mode" : "Paused: you're working offline");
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
                finally { lock (gate) { try { if (client != null) client.Close(); } catch (Exception qx) { Noticed.Note(qx); } client = null; } lock (sendGate) stream = null; Verified = false; }
                if (!want || g != gen) break;
                for (int i = 0; i < wait * 10 && want && g == gen; i++) Thread.Sleep(100);
                wait = Math.Min(wait * 2, 120);
            }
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
                // Dire Wolf prints unprintable bytes as <0xNN>; Mic-E longitude bytes often are, so put them back first (3.46.0)
                if (raw.IndexOf("<0x", StringComparison.Ordinal) >= 0) raw = System.Text.RegularExpressions.Regex.Replace(raw, @"<0x([0-9a-fA-F]{2})>", m0 => ((char)Convert.ToInt32(m0.Groups[1].Value, 16)).ToString());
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
            // the radio-type marks Kenwood (] or > first, = or ^ last) and Yaesu (` or ' first, _ and one more last) put round the comment
            if (Comment.Length > 0 && (Comment[0] == ']' || Comment[0] == '>')) { Comment = Comment.Substring(1); if (Comment.EndsWith("=") || Comment.EndsWith("^")) Comment = Comment.Substring(0, Comment.Length - 1); }
            else if (Comment.Length > 0 && (Comment[0] == '`' || Comment[0] == '\'')) { Comment = Comment.Substring(1); if (Comment.Length >= 2 && Comment[Comment.Length - 2] == '_') Comment = Comment.Substring(0, Comment.Length - 2); }
            Comment = Comment.Trim();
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
            try { if (File.Exists(FilePath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(FilePath)) as object[]; if (a != null) foreach (var x in a.OfType<Dictionary<string, object>>()) if (S(x, "key") != null) map[S(x, "key")] = x; } } catch (Exception qx) { Noticed.Note(qx); }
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
            try { if (File.Exists(FilePath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(FilePath)) as object[]; if (a != null) list = a.OfType<Dictionary<string, object>>().ToList(); } } catch (Exception qx) { Noticed.Note(qx); }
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
            History.Aprs(line, ts); try { ObjectBeacons.CheckHeard(line); } catch (Exception qx) { Noticed.Note(qx); }
            WxCache.Add(line, ts);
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
            catch (Exception qx) { Noticed.Note(qx); }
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
            History.Aprs(line, ts); try { ObjectBeacons.CheckHeard(line); } catch (Exception qx) { Noticed.Note(qx); }
            WxCache.Add(line, ts);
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
            catch (Exception qx) { Noticed.Note(qx); }
        }
    }
}
