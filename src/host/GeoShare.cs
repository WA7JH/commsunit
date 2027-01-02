// CommsUnit. 3.96.0: geofences shown on linked CommsUnits. The one that made a geofence changes or removes it; the others show it, and
// each decides whether to alert for it (off at first). It goes over the links only. Another station's geofence never sends an APRS
// message or a chat message from here: the station that made it does that, once.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CommsUnit
{
    static partial class Geofences
    {
        // "theirs" holds what linked stations shared, by id. "sent" holds the last thing said about each of this station's own, with the removals, until 30 days later.
        static readonly object shareGate = new object(); static Dictionary<string, Dictionary<string, object>> theirs, sent; static HashSet<string> alerts;
        static string SharePath { get { return Path.Combine(Program.AppDataDir, "geofences-linked.json"); } }
        static long T(Dictionary<string, object> d) { long t; long.TryParse(S(d, "ts"), out t); return t; }
        static void LoadShared()
        {
            if (theirs != null) return; theirs = new Dictionary<string, Dictionary<string, object>>(); sent = new Dictionary<string, Dictionary<string, object>>(); alerts = new HashSet<string>();
            try
            {
                if (!File.Exists(SharePath)) return; var d = (Dictionary<string, object>)Program.Json.DeserializeObject(File.ReadAllText(SharePath));
                foreach (var x in ((object[])d["theirs"]).OfType<Dictionary<string, object>>()) theirs[S(x, "id")] = x; foreach (var x in ((object[])d["sent"]).OfType<Dictionary<string, object>>()) sent[S(x, "id")] = x; foreach (var x in (object[])d["alerts"]) alerts.Add(Convert.ToString(x));
            }
            catch (Exception ex) { Log.Write("Geofences: couldn't read the shared ones: " + ex.Message); }
        }
        static void SaveShared()
        {
            long old = Jobs.Now() - 30 * 86400000L; foreach (var d in new[] { theirs, sent }) foreach (var k in d.Values.Where(x => S(x, "gone") == "True" && T(x) < old).Select(x => S(x, "id")).ToList()) d.Remove(k);
            alerts.RemoveWhere(x => !theirs.ContainsKey(x) || S(theirs[x], "gone") == "True");
            try { File.WriteAllText(SharePath, Program.Json.Serialize(new Dictionary<string, object> { { "theirs", theirs.Values.ToList() }, { "sent", sent.Values.ToList() }, { "alerts", alerts.ToList() } })); } catch (Exception ex) { Log.Write("Geofences: couldn't save the shared ones: " + ex.Message); }
        }
        static readonly string[] Kept = { "id", "name", "kind", "lat", "lon", "r", "pts", "obj", "kinds", "who", "onEnter", "onLeave", "dwell", "maxAlt", "off" };
        // After one of this station's own was saved (f) or removed (f null): tell the others, if it's shared or was.
        static void Tell(string id, Dictionary<string, object> f)
        {
            Dictionary<string, object> m;
            lock (shareGate)
            {
                LoadShared(); Dictionary<string, object> was; sent.TryGetValue(id, out was); bool share = f != null && B(f, "shared"); if (!share && (was == null || S(was, "gone") == "True")) return;
                m = new Dictionary<string, object> { { "id", id } }; if (share) foreach (var k in Kept) if (f.ContainsKey(k)) m[k] = f[k]; m["gone"] = !share;
                m["byName"] = Links.MyNamePublic ?? ""; m["ts"] = Math.Max(Jobs.Now(), T(was) + 1); sent[id] = m; SaveShared();   // always later than what it replaces, whatever the clock says
            }
            Links.ShareFence(m);
        }
        public static void ShareAll() { List<Dictionary<string, object>> l; lock (shareGate) { LoadShared(); l = sent.Values.ToList(); } foreach (var m in l) Links.ShareFence(m); }

        // ---- from a linked station. It comes over the network, so only what's expected is kept.
        static double Num(Dictionary<string, object> d, string k, double lo, double hi) { double v; return double.TryParse(S(d, k), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= lo && v <= hi ? v : double.NaN; }
        static string Cut(string s, int n) { s = new string((s ?? "").Where(c => c >= 32 && c != 127).ToArray()).Trim(); return s.Length > n ? s.Substring(0, n) : s; }
        static Dictionary<string, object> Clean(Dictionary<string, object> d, string origin)
        {
            string id = S(d, "id"); if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[0-9a-zA-Z]{4,40}$")) return null;
            var r = new Dictionary<string, object> { { "id", id }, { "gone", B(d, "gone") }, { "ts", T(d) }, { "byId", origin }, { "byName", Cut(S(d, "byName"), 40) } }; if (B(d, "gone")) return r;
            string kind = S(d, "kind"); r["name"] = Cut(S(d, "name"), 40); r["kind"] = kind; r["off"] = B(d, "off"); if ((string)r["name"] == "") return null;
            if (kind == "circle") { double la = Num(d, "lat", -90, 90), lo = Num(d, "lon", -180, 180), rad = Num(d, "r", 1, 5e6); if (double.IsNaN(la) || double.IsNaN(lo) || double.IsNaN(rad)) return null; r["lat"] = la; r["lon"] = lo; r["r"] = rad; }
            else if (kind == "poly")
            {
                var pts = new List<object>(); foreach (var p in ((d.ContainsKey("pts") ? d["pts"] : null) as IEnumerable ?? new object[0]).Cast<object>().OfType<IEnumerable>().Take(500)) { var q = p.Cast<object>().Select(x => { double v; return double.TryParse(Convert.ToString(x, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN; }).ToArray(); if (q.Length == 2 && Math.Abs(q[0]) <= 90 && Math.Abs(q[1]) <= 180) pts.Add(q); }
                if (pts.Count < 3) return null; r["pts"] = pts;
            }
            else if (kind == "drawing") { r["obj"] = Cut(S(d, "obj"), 9); if ((string)r["obj"] == "") return null; }
            else return null;
            r["kinds"] = new string(S(d, "kinds").Where(c => "soavd".IndexOf(c) >= 0).Distinct().ToArray()); r["who"] = Cut(S(d, "who"), 400); r["onEnter"] = B(d, "onEnter"); r["onLeave"] = B(d, "onLeave");
            double dw = Num(d, "dwell", 0, 100000), ma = Num(d, "maxAlt", 0, 60000); r["dwell"] = double.IsNaN(dw) ? 0 : dw; r["maxAlt"] = double.IsNaN(ma) ? 0 : ma; return r;
        }
        public static void FromLink(Dictionary<string, object> d, string origin)
        {
            var m = d == null ? null : Clean(d, origin); if (m == null) return; string id = S(m, "id");
            lock (shareGate)
            {
                LoadShared(); Dictionary<string, object> old; if (sent.ContainsKey(id) || List().Any(x => S(x, "id") == id)) return;   // this station's own
                if (theirs.TryGetValue(id, out old) && (S(old, "byId") != origin || T(old) >= T(m))) return;   // only the one that made it changes it
                theirs[id] = m; SaveShared();
            }
            Fresh(id); Events.Publish(new Dictionary<string, object> { { "type", "geofences" } });
        }
        // Changed or just turned on: what's inside now doesn't alert
        static void Fresh(string id) { lock (gate) { foreach (var k in spots.Keys.Where(k => k.StartsWith(id + "|")).ToList()) spots.Remove(k); quietNew[id] = true; quietApart[id] = true; } }
        // What linked stations share now, each with this station's own choice
        public static List<Dictionary<string, object>> Linked()
        {
            if (!Links.On) return new List<Dictionary<string, object>>();
            lock (shareGate) { LoadShared(); return theirs.Values.Where(x => S(x, "gone") != "True" && Links.IsKnown(S(x, "byId"))).OrderBy(x => S(x, "name"), StringComparer.OrdinalIgnoreCase).Select(x => new Dictionary<string, object>(x) { { "alert", alerts.Contains(S(x, "id")) }, { "sound", true } }).ToList(); }
        }
        public static void AlertHere(string id, bool on)
        {
            lock (shareGate) { LoadShared(); if (!theirs.ContainsKey(id)) throw new Exception("That geofence is gone."); if (on) alerts.Add(id); else alerts.Remove(id); SaveShared(); }
            Fresh(id); Events.Publish(new Dictionary<string, object> { { "type", "geofences" } });
        }
    }

    static partial class Links
    {
        static Dictionary<string, object> FenceOf(Dictionary<string, object> msg) { var d = msg != null && msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; return d != null && d.ContainsKey("g") ? d["g"] as Dictionary<string, object> : null; }
        static string FenceKey(Dictionary<string, object> msg) { return "gf:" + J(FenceOf(msg), "id"); }
        public static void ShareFence(Dictionary<string, object> g) { if (on) Originate("geof", "map", null, new Dictionary<string, object> { { "g", g } }, "gf:" + J(g, "id")); }
        static bool OldFence(Dictionary<string, object> msg, string kind)
        {
            if (kind != "geof") return false; var g = FenceOf(msg); if (g == null || J(g, "id") == null) return true;
            Dictionary<string, object> s; lock (store) if (!store.TryGetValue(FenceKey(msg), out s)) return false; return L(FenceOf(s), "ts") >= L(g, "ts");
        }
    }
}
