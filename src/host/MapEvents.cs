// CommsUnit. 3.87.0: events. An event is a name and a color. Anything on the map can be put in one or more of them, and every
// linked CommsUnit gets the same ones. Which event a map shows is each station's own choice and isn't shared.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CommsUnit
{
    static class MapEvents
    {
        static readonly object gate = new object(); static Dictionary<string, Dictionary<string, object>> evs, things;
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "map-events.json"); } }
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static long T(Dictionary<string, object> d) { long t; long.TryParse(S(d, "ts"), out t); return t; }
        static readonly string[] Colors = { "#F5A623", "#4DA3FF", "#E86BD0", "#45D0B0", "#FF7A59", "#B58CFF", "#C9E265", "#FFFFFF" };
        static void Load()
        {
            if (evs != null) return; evs = new Dictionary<string, Dictionary<string, object>>(); things = new Dictionary<string, Dictionary<string, object>>();
            try
            {
                if (!File.Exists(FilePath)) return; var d = (Dictionary<string, object>)Program.Json.DeserializeObject(File.ReadAllText(FilePath));
                foreach (var x in ((object[])d["events"]).OfType<Dictionary<string, object>>()) evs[S(x, "id")] = x; foreach (var x in ((object[])d["things"]).OfType<Dictionary<string, object>>()) things[S(x, "key")] = x;
            }
            catch (Exception ex) { Log.Write("Events: couldn't read them: " + ex.Message); }
        }
        static void Save() { try { File.WriteAllText(FilePath, Program.Json.Serialize(new Dictionary<string, object> { { "events", evs.Values.ToList() }, { "things", things.Values.ToList() } })); } catch (Exception ex) { Log.Write("Events: couldn't save them: " + ex.Message); } }
        static Dictionary<string, object> By(Dictionary<string, object> d, Dictionary<string, object> old) { d["byName"] = Links.MyNamePublic ?? ""; d["byId"] = Links.MyIdPublic ?? "local"; d["ts"] = Math.Max(Jobs.Now(), T(old) + 1); return d; }   // always later than what it replaces, whatever the clock says
        static List<string> Ids(object o) { return (o as System.Collections.IEnumerable ?? new object[0]).Cast<object>().Select(Convert.ToString).Where(x => x.Length > 0).Distinct().Take(20).ToList(); }

        public static Dictionary<string, object> Get()
        {
            lock (gate) { Load(); var live = new HashSet<string>(evs.Values.Where(e => S(e, "done") != "True").Select(e => S(e, "id"))); return new Dictionary<string, object> { { "events", evs.Values.Where(e => live.Contains(S(e, "id"))).OrderBy(e => S(e, "name"), StringComparer.OrdinalIgnoreCase).ToList() }, { "things", things.Values.Where(t => Ids(t["evs"]).Any(live.Contains)).ToList() } }; }
        }
        public static Dictionary<string, object> Do(Dictionary<string, object> b)
        {
            string a = S(b, "action"); Dictionary<string, object> e = null, t = null;
            lock (gate)
            {
                Load(); var live = evs.Values.Where(x => S(x, "done") != "True").ToList();
                if (a == "event")
                {
                    string id = S(b, "id"), name = S(b, "name").Trim(), color = S(b, "color"); if (name.Length == 0) throw new Exception("Give the event a name."); if (name.Length > 30) name = name.Substring(0, 30);
                    if (live.Any(x => S(x, "id") != id && name.Equals(S(x, "name"), StringComparison.OrdinalIgnoreCase))) throw new Exception("There's already an event named " + name + "."); Dictionary<string, object> old; evs.TryGetValue(id, out old); if (id.Length > 0 && old == null) throw new Exception("That event is gone."); if (old == null && live.Count >= 30) throw new Exception("There are 30 events already. Finish one first.");
                    if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$")) color = old != null ? S(old, "color") : Colors.OrderBy(c => live.Count(x => S(x, "color") == c)).First();   // the one used least
                    e = By(new Dictionary<string, object> { { "id", id.Length > 0 ? id : Guid.NewGuid().ToString("N").Substring(0, 12) }, { "name", name }, { "color", color }, { "done", false } }, old); evs[S(e, "id")] = e;
                }
                else if (a == "finish") { Dictionary<string, object> old; if (!evs.TryGetValue(S(b, "id"), out old)) throw new Exception("That event is gone."); e = new Dictionary<string, object>(old); e["done"] = true; e = By(e, old); evs[S(e, "id")] = e; Log.Write("Event finished: " + S(e, "name")); }
                else if (a == "thing")
                {
                    string key = S(b, "key"); if (key.Length == 0 || key.Length > 80) throw new Exception("Which item?"); Dictionary<string, object> old; things.TryGetValue(key, out old); var ids = Ids(old == null ? null : old["evs"]); string ev = S(b, "event"); if (!evs.ContainsKey(ev) || S(evs[ev], "done") == "True") throw new Exception("That event is finished.");
                    if (S(b, "on") == "True") { if (!ids.Contains(ev)) ids.Add(ev); } else ids.Remove(ev);
                    t = By(new Dictionary<string, object> { { "key", key }, { "label", S(b, "label").Length > 40 ? S(b, "label").Substring(0, 40) : S(b, "label") }, { "evs", ids } }, old); things[key] = t;
                }
                else throw new Exception("Unknown request.");
                Trim(); Save();
            }
            if (e != null) Links.ShareEvent(e, null); if (t != null) Links.ShareEvent(null, t); Events.Publish(new Dictionary<string, object> { { "type", "mapEvents" } }); var r = Get(); if (e != null) r["id"] = S(e, "id"); return r;
        }
        static void Trim()
        {
            long old = Jobs.Now() - 30 * 86400000L; foreach (var k in evs.Values.Where(x => S(x, "done") == "True" && T(x) < old).Select(x => S(x, "id")).ToList()) evs.Remove(k);
            foreach (var k in things.Values.Where(x => T(x) < old && !Ids(x["evs"]).Any(evs.ContainsKey)).Select(x => S(x, "key")).ToList()) things.Remove(k);
        }
        static bool Later(Dictionary<string, object> a, Dictionary<string, object> b) { return b == null || T(a) > T(b) || (T(a) == T(b) && string.CompareOrdinal(S(a, "byId"), S(b, "byId")) > 0); }
        // From a linked station: the later change wins, the same at every station
        public static void FromLink(Dictionary<string, object> e, Dictionary<string, object> t)
        {
            bool fresh = false;
            lock (gate)
            {
                Load(); Dictionary<string, object> old;
                if (e != null && S(e, "id").Length > 0 && System.Text.RegularExpressions.Regex.IsMatch(S(e, "color"), "^#[0-9A-Fa-f]{6}$")) { evs.TryGetValue(S(e, "id"), out old); if (Later(e, old)) { evs[S(e, "id")] = e; fresh = true; } }
                if (t != null && S(t, "key").Length > 0 && t.ContainsKey("evs")) { things.TryGetValue(S(t, "key"), out old); if (Later(t, old)) { things[S(t, "key")] = t; fresh = true; } }
                if (fresh) Save();
            }
            if (fresh) Events.Publish(new Dictionary<string, object> { { "type", "mapEvents" } });
        }
        public static bool LaterThan(Dictionary<string, object> a, Dictionary<string, object> b) { return Later(a, b); }
        // For a link that has just been turned on: what was made before it
        public static void ShareAll() { List<Dictionary<string, object>> a, b; lock (gate) { Load(); a = evs.Values.ToList(); b = things.Values.ToList(); } foreach (var e in a) Links.ShareEvent(e, null); foreach (var t in b) Links.ShareEvent(null, t); }
    }

    static partial class Links
    {
        static string EvKey(Dictionary<string, object> d) { var e = d != null && d.ContainsKey("e") ? d["e"] as Dictionary<string, object> : null; var t = d != null && d.ContainsKey("t") ? d["t"] as Dictionary<string, object> : null; return e != null ? "me:" + J(e, "id") : t != null ? "mt:" + J(t, "key") : null; }
        static Dictionary<string, object> EvOf(Dictionary<string, object> msg) { var d = msg != null && msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; return d == null ? null : (d.ContainsKey("e") ? d["e"] as Dictionary<string, object> : null) ?? (d.ContainsKey("t") ? d["t"] as Dictionary<string, object> : null); }
        public static void ShareEvent(Dictionary<string, object> e, Dictionary<string, object> t) { if (!on) return; var d = new Dictionary<string, object>(); if (e != null) d["e"] = e; if (t != null) d["t"] = t; Originate("mapEv", "map", null, d, EvKey(d)); }
        static void OnMapEvent(Dictionary<string, object> msg) { var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d != null) MapEvents.FromLink(d.ContainsKey("e") ? d["e"] as Dictionary<string, object> : null, d.ContainsKey("t") ? d["t"] as Dictionary<string, object> : null); }
        static bool OldEvent(Dictionary<string, object> msg, string kind) { if (kind != "mapEv") return false; var x = EvOf(msg); if (x == null) return true; Dictionary<string, object> s; lock (store) if (!store.TryGetValue(EvKey((Dictionary<string, object>)msg["d"]), out s)) return false; return !MapEvents.LaterThan(x, EvOf(s)); }
    }
}
