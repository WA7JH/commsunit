// CommsUnit. The whole map between linked CommsUnits (3.80.0).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CommsUnit
{
    // Until 3.79 a unit only passed on what it heard while the link was up, so one that started later waited for each ship to
    // speak again. Now each end of a new link sends everything on its map, and the newest report wins.
    // Two kinds of link items, for 3.80.0 and newer only (an older one would keep each of them as an unknown item):
    //   pic   aircraft, ships, buoys or drones: "what" and "items". All of them when a link comes up ("full"), then what this
    //         unit hears from sources that aren't passed on line by line.
    //   mine  the objects this unit sends, and the aircraft and ships it sends to APRS: for the map and the To APRS line.
    // Everything carries how long ago it was heard, never a clock time, so a wrong clock can't win.
    static partial class Links
    {
        static bool Newer(string k) { return k == "pic" || k == "mine"; }
        static bool Aged(string k) { return k == "aprs" || k == "aprs2" || k == "wx" || k == "is" || k == "status" || Newer(k); }
        static bool TakesPic(Dictionary<string, object> status) { Version v; return status != null && Version.TryParse(J(status, "ver") ?? "", out v) && v >= new Version(3, 80, 0); }
        static bool AnyPic { get { lock (gate) return peers.Values.Any(x => x.Sess != null && x.Sess.Pic); } }
        static void PutAge(Dictionary<string, object> env) { if (Aged(J(env, "k"))) env["age"] = Math.Max(0, Jobs.Now() - L(env, "ts")); }
        // "age" is only believed from a unit that sets it on every send: an older one keeps it, and passes it on as it was.
        static void TakeAge(Dictionary<string, object> msg, string kind, Session s)
        {
            if (s.Pic && Aged(kind) && msg.ContainsKey("age")) msg["ts"] = Jobs.Now() - Math.Max(0, L(msg, "age"));
            msg.Remove("age");
        }

        // ---- when a link comes up
        static void SendPicture(Peer p, Session s)
        {
            try
            {
                ShareMine(true);
                List<Dictionary<string, object>> kept; lock (store) kept = store.Values.Where(x => Newer(J(x, "k"))).ToList();
                foreach (var e in kept) { if (!Sends(p, J(e, "s") ?? "map")) continue; var env = new Dictionary<string, object>(e); env.Remove("key"); PutAge(env); s.Send(env); }
                if (!Sends(p, "map")) return;
                int n = 0;
                foreach (var part in new[] { Tuple.Create("ac", Adsb.ForLinks(true)), Tuple.Create("sh", Ais.ShipsForLinks()), Tuple.Create("bu", Ais.AtonsForLinks()), Tuple.Create("dr", Drones.ForLinks(true)) })
                    for (int i = 0; i < part.Item2.Count; i += 100)
                    {
                        if (s.Closed) return;
                        s.Send(Pic(part.Item1, part.Item2.Skip(i).Take(100).ToList(), true)); n += Math.Min(100, part.Item2.Count - i);
                    }
                Log.Write("Link to " + p.Name + ": sent it " + n + " aircraft, ships, buoys and drones");
            }
            catch (Exception ex) { Log.Write("Links: couldn't send the map: " + ex.Message); }
        }
        // 3.90.0: ships that didn't come as lines
        public static void SendShips(List<Dictionary<string, object>> l)
        {
            if (!on || !AnyPic) return; for (int i = 0; i < l.Count; i += 100) Originate("pic", "map", null, new Dictionary<string, object> { { "what", "sh" }, { "items", l.Skip(i).Take(100).ToList() } }, null);
        }
        static Dictionary<string, object> Pic(string what, List<Dictionary<string, object>> items, bool full)
        {
            var env = new Dictionary<string, object> { { "t", "item" }, { "k", "pic" }, { "s", "map" }, { "id", MyId + ":" + Jobs.Now().ToString("x") + ":" + Interlocked.Increment(ref seqN).ToString("x") },
                { "o", MyId }, { "on", MyName }, { "oc", Station.Call() ?? "" }, { "ts", Jobs.Now() }, { "h", 0 }, { "age", 0 }, { "d", new Dictionary<string, object> { { "what", what }, { "full", full }, { "items", items } } } };
            FirstTime(J(env, "id"), "pic"); return env;
        }
        static void OnPic(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || !d.ContainsKey("items")) return;
            var items = (d["items"] as System.Collections.IEnumerable ?? new object[0]).Cast<object>().OfType<Dictionary<string, object>>().ToList();
            if (J(d, "full") == "True") Geofences.Settling();   // what's already there when a link comes up is only noted
            Relaying = true;
            try
            {
                switch (J(d, "what"))
                {
                    case "ac": Adsb.FromLink(items, origin); break;
                    case "sh": Ais.ShipsFromLink(items, 0); break;
                    case "bu": Ais.AtonsFromLink(items, 0); break;
                    case "dr": Drones.FromLink(items, d.ContainsKey("gone") ? d["gone"] as System.Collections.IEnumerable : null, J(msg, "on") ?? ""); break;
                }
            }
            finally { Relaying = false; }
        }

        // ---- while linked: aircraft from sources that don't come as lines (raw, aircraft.json, 978 MHz) and drones
        static Timer picTimer; static int picN, picBusy;
        static void PicTick()
        {
            if (Interlocked.Exchange(ref picBusy, 1) == 1) return;
            try
            {
                if (!on || !AnyPic) { Adsb.ForLinks(false); Drones.ForLinks(false); Drones.GoneForLinks(); return; }
                var gone = Drones.GoneForLinks(); var dr = Drones.ForLinks(false);
                if (dr.Count > 0 || gone.Count > 0) Originate("pic", "map", null, new Dictionary<string, object> { { "what", "dr" }, { "items", dr }, { "gone", gone } }, null);
                if (++picN % 2 == 0) { var ac = Adsb.ForLinks(false); for (int i = 0; i < ac.Count; i += 100) Originate("pic", "map", null, new Dictionary<string, object> { { "what", "ac" }, { "items", ac.Skip(i).Take(100).ToList() } }, null); }
                if (MineDirty && Mono.Ms - mineAt > 2000) ShareMine(false);
            }
            catch (Exception ex) { Log.Write("Links: " + ex.Message); }
            finally { Interlocked.Exchange(ref picBusy, 0); }
        }

        // ---- what this unit sends
        public static volatile bool MineDirty = true;
        static readonly object mineGate = new object(); static string mineSig = "[]", mineTimes = ""; static long mineAt, mineFullAt;
        static readonly Dictionary<string, KeyValuePair<string, long>> objChanged = new Dictionary<string, KeyValuePair<string, long>>();   // object -> what it said, and since when
        static List<Dictionary<string, object>> MyList()
        {
            var r = new List<Dictionary<string, object>>(); long now = Jobs.Now();
            foreach (var o in ObjectBeacons.List())
            {
                string n = J(o, "name"); if (string.IsNullOrEmpty(n) || J(o, "paused") == "1") continue;
                string says = J(o, "lat") + "|" + J(o, "lon") + "|" + J(o, "sym") + "|" + J(o, "comment"); long sent = ObjectBeacons.SentAt(o), at; KeyValuePair<string, long> c;
                lock (objChanged) { if (!objChanged.TryGetValue(n, out c)) objChanged[n] = c = new KeyValuePair<string, long>(says, sent > 0 ? sent : now); else if (c.Key != says) objChanged[n] = c = new KeyValuePair<string, long>(says, now); at = Math.Max(c.Value, sent); }
                r.Add(new Dictionary<string, object> { { "n", n }, { "la", o["lat"] }, { "lo", o["lon"] }, { "sy", J(o, "sym") }, { "co", J(o, "comment") ?? "" }, { "v", J(o, "via") ?? "rf" }, { "e", L(o, "every") }, { "f", ObjectCall() ?? J(o, "from") ?? "" }, { "sent", sent }, { "at", at }, { "nc", J(o, "nc") == "1" } }); HeardBack.Fill(r[r.Count - 1], n);
            }
            foreach (var a in AcBeacons.List())
            {
                string how = a.ContainsKey("how") ? J(a, "how") ?? "" : J(a, "via") ?? "rf"; if (how.Length == 0 || J(a, "sent") != "True") continue;   // a linked unit sends it, or nothing went out yet
                r.Add(new Dictionary<string, object> { { "n", J(a, "name") }, { "h", J(a, "hex") }, { "v", how }, { "e", L(a, "every") }, { "f", ObjectCall() ?? J(a, "from") ?? "" }, { "sent", L(a, "lastSent") }, { "at", L(a, "lastSent") } });
            }
            return r;
        }
        static void ShareMine(bool now)
        {
            lock (mineGate)
            {
                MineDirty = false; mineAt = Mono.Ms; var l = MyList(); long t = Jobs.Now();
                string sig = Program.Json.Serialize(l.Select(x => new[] { J(x, "n"), J(x, "h"), J(x, "la"), J(x, "lo"), J(x, "sy"), J(x, "co"), J(x, "v"), J(x, "e"), J(x, "f") })), times = string.Join(",", l.Select(x => J(x, "sent") + (x.ContainsKey("reps") ? "r" + string.Join("+", (List<string>)x["reps"]) : "")));
                bool changed = sig != mineSig; if (!changed && l.Count == 0) return;
                if (!changed && (times == mineTimes || !now && Mono.Ms - mineFullAt < 60000) && Mono.Ms - mineFullAt < 3600000) { if (times != mineTimes) MineDirty = true; return; }   // the times alone go once a minute at most
                foreach (var x in l) { long s = L(x, "sent"); x["sent"] = s > 0 ? Math.Max(0, t - s) : -1; x["at"] = Math.Max(0, t - L(x, "at")); }   // how long ago
                mineSig = sig; mineTimes = times; mineFullAt = Mono.Ms;
                Originate("mine", "map", null, new Dictionary<string, object> { { "list", l } }, "mine:" + MyId);
            }
        }
        static List<Dictionary<string, object>> ListOf(Dictionary<string, object> env)
        {
            var d = env != null && env.ContainsKey("d") ? env["d"] as Dictionary<string, object> : null; if (d == null || !d.ContainsKey("list")) return new List<Dictionary<string, object>>();
            long ts = L(env, "ts");
            return (d["list"] as System.Collections.IEnumerable ?? new object[0]).Cast<object>().OfType<Dictionary<string, object>>().Select(x =>
            {
                var y = new Dictionary<string, object>(x); long s = L(x, "sent"); y["sent"] = s < 0 ? 0 : ts - s; y["at"] = ts - L(x, "at"); y["from"] = J(env, "on") ?? ""; y["fid"] = J(env, "o") ?? ""; if (y.ContainsKey("outAgo")) { y["outAt"] = ts - L(x, "outAgo"); y["repAt"] = ts - L(x, "repAgo"); } return y;
            }).ToList();
        }
        static List<Dictionary<string, object>> Lists() { lock (store) return store.Values.Where(x => J(x, "k") == "mine" && J(x, "o") != MyId).ToList(); }
        static bool IsObj(Dictionary<string, object> x) { return J(x, "h") == null && J(x, "la") != null; }
        // A linked unit's list: new and changed objects go on the map. One that's no longer in it was removed, unless somebody else sends it now.
        static void OnMine(Dictionary<string, object> msg, string origin)
        {
            Dictionary<string, object> old; lock (store) store.TryGetValue("mine:" + origin, out old);
            var l = ListOf(msg).Where(IsObj).ToList(); var names = new HashSet<string>(l.Select(x => J(x, "n")));
            foreach (var o in ObjectBeacons.List()) names.Add(J(o, "name")); foreach (var e in Lists().Where(x => J(x, "o") != origin)) foreach (var x in ListOf(e).Where(IsObj)) names.Add(J(x, "n"));
            var gone = ListOf(old).Where(x => IsObj(x) && !names.Contains(J(x, "n")) && Official(J(x, "n")) == null).Select(x => new Dictionary<string, object> { { "n", J(x, "n") }, { "f", J(x, "f") } }).ToList();
            Events.Publish(new Dictionary<string, object> { { "type", "linkObjs" }, { "objs", l }, { "gone", gone }, { "ts", Jobs.Now() } });
        }
        // 3.95.2: the linked station that sends this object, by what each one says it sends. The callsign isn't enough: several stations can
        // be the same operator's, and one can send an object as another. One in reach comes first. null when none does.
        public static string SenderOf(string name)
        {
            if (!on || string.IsNullOrEmpty(name)) return null; var l = Lists().Where(e => ListOf(e).Any(x => IsObj(x) && J(x, "n") == name)).Select(e => J(e, "o")).ToList(); if (l.Count < 2) return l.FirstOrDefault();
            var live = new HashSet<string>(LiveStations().Select(x => J(x, "id"))); return l.FirstOrDefault(live.Contains) ?? l[0];
        }
        // For a page that just opened.
        public static List<Dictionary<string, object>> LinkedObjects() { return Lists().SelectMany(ListOf).Where(IsObj).ToList(); }
        // For the To APRS line: everything this unit and the linked ones send, and the objects that only go on the linked maps.
        public static Dictionary<string, object> ToAprs()
        {
            var live = new HashSet<string>(LiveStations().Select(x => J(x, "id")));
            var l = MyList(); foreach (var x in l) { x["me"] = true; x["from"] = MyName; if (x.ContainsKey("outAgo")) { x["outAt"] = Jobs.Now() - L(x, "outAgo"); x["repAt"] = Jobs.Now() - L(x, "repAgo"); } }
            l.AddRange(Lists().Where(x => live.Contains(J(x, "o"))).SelectMany(ListOf));
            List<string> maps; lock (store) maps = store.Values.Where(x => J(x, "k") == "objPub").Select(x => x.ContainsKey("d") ? x["d"] as Dictionary<string, object> : null).Where(x => x != null && J(x, "kill") != "True" && J(x, "pubVia") == "map").Select(x => J(x, "name")).ToList();
            return new Dictionary<string, object> { { "items", l }, { "maps", maps } };
        }

        // ---- the APRS catch-up: each object and each station's position kept apart from its other packets, the same at both ends
        static string IsKey(string line)
        {
            int c = line.IndexOf(':'), gt = line.IndexOf('>'); string k = IsCache.Key(line); if (k != null) return "i:" + k;
            return "i:" + (gt > 0 ? line.Substring(0, gt) : line) + ":" + (c >= 0 && c + 1 < line.Length ? line.Substring(c + 1, 1) : "");
        }
        static string KeyOf(string kind, string origin, string id, string line)
        {
            int c = line.IndexOf(':'); if (c >= 0 && c + 1 < line.Length && line[c + 1] == ':') return (kind == "is" ? "im:" : "m:") + id;
            return kind == "is" ? IsKey(line) : KeyFor(origin, kind, line);
        }
        // In a catch-up: already here, or something newer is.
        static bool HaveNewer(Dictionary<string, object> msg, string kind, string origin, string id)
        {
            if ((kind != "aprs" && kind != "is") || Jobs.Now() - L(msg, "ts") < 60000) return false;
            Dictionary<string, object> old; lock (store) if (!store.TryGetValue(KeyOf(kind, origin, id, J(msg, "l") ?? "") ?? "", out old)) return false;
            return J(old, "id") == id || L(old, "ts") > L(msg, "ts") + 5000;
        }
        // What was heard before linking was turned on, or before this unit became the services host, goes along too.
        static void SeedStore()
        {
            long now = Jobs.Now(); var add = new List<Tuple<string, string, long>>();
            foreach (var kv in RfCache.Snapshot()) add.Add(Tuple.Create("aprs", kv.Value.Value, kv.Value.Key));
            if (IsGateway) foreach (var kv in IsCache.Snapshot()) add.Add(Tuple.Create("is", kv.Value.Value, kv.Value.Key));
            foreach (var x in add)
            {
                string key = KeyOf(x.Item1, MyId, "", x.Item2); if (key == null || x.Item3 > now || now - x.Item3 > KeepMs(x.Item1, key)) continue;
                lock (store) if (store.ContainsKey(key)) continue;
                string id = MyId + ":" + x.Item3.ToString("x") + ":s" + Interlocked.Increment(ref seqN).ToString("x"); FirstTime(id, x.Item1);
                Keep(new Dictionary<string, object> { { "t", "item" }, { "k", x.Item1 }, { "s", "map" }, { "id", id }, { "o", MyId }, { "on", MyName }, { "oc", Station.Call() ?? "" }, { "ts", x.Item3 }, { "h", 0 }, { "l", x.Item2 } }, key);
            }
        }
        // How long an item is kept for units that link later. An object may be sent only now and then, so those stay a day.
        static long KeepMs(string kind, string key)
        {
            return kind == "status" ? 24 * 3600000L : kind == "tag" || kind == "chatGrp" || kind == "mapEv" || kind == "geof" ? 400 * 86400000L : kind == "incDoc" ? 60 * 86400000L : Chatty(kind) ? 7 * 86400000L : key.Contains("obj:") ? 24 * 3600000L : 2 * 3600000L;
        }
    }
}
