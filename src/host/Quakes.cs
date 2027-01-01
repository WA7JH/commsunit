// CommsUnit. 3.88.0: earthquakes from the US Geological Survey, over the internet. One can be sent to APRS as an ordinary object with
// an end 2 hours later, so everything that holds for objects holds for it: the Control Station, one sender for each area, the waits.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CommsUnit
{
    static class Quakes
    {
        class Q { public string Id, Place; public double Mag, Lat, Lon, Km; public long At; }
        static readonly object gate = new object(); static Dictionary<string, Q> all = new Dictionary<string, Q>(); static Timer timer; static int busy; static long hourAt = -1, weekAt = -1, offerAt; static long okAt; static string err = "", note = ""; static bool weekSmall;
        static readonly List<string> alerts = new List<string>(); static readonly Dictionary<string, long> first = new Dictionary<string, long>(); static Dictionary<string, object> offers = new Dictionary<string, object>();
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        const int AtOnce = 3; const long Hour = 3600000L, For = 2 * Hour;
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, Inv) : ""; }
        static double N(string k, double or) { double v; return double.TryParse(Settings.Get(k), System.Globalization.NumberStyles.Float, Inv, out v) ? v : or; }
        static bool On { get { return Settings.Get("eqOn") == "true"; } }
        static double Min { get { return N("eqMin", 2.5); } } static double Far { get { return N("eqFar", 300); } } static double AutoMag { get { return N("eqAuto", 0); } } static double AutoFar { get { return N("eqAutoFar", 100); } }
        static string Via { get { var v = Settings.Get("eqVia"); return v == "is" || v == "both" ? v : "rf"; } }
        static string Base { get { var v = Settings.Get("eqBase"); return string.IsNullOrEmpty(v) ? "https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/" : v; } }
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "earthquakes.json"); } }
        public static void Init() { try { if (On && File.Exists(FilePath)) Take(File.ReadAllText(FilePath), true); } catch (Exception qx) { Noticed.Note(qx); } timer = new Timer(_ => Tick(), null, 6000, 10000); }

        static void Take(string json, bool whole)
        {
            var root = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>; var fs = root != null && root.ContainsKey("features") ? root["features"] as object[] : null; if (fs == null) throw new Exception("the answer wasn't a list of earthquakes");
            var got = new Dictionary<string, Q>();
            foreach (var f in fs.OfType<Dictionary<string, object>>())
            {
                var p = f.ContainsKey("properties") ? f["properties"] as Dictionary<string, object> : null; var g = f.ContainsKey("geometry") ? f["geometry"] as Dictionary<string, object> : null; var c = g != null && g.ContainsKey("coordinates") ? g["coordinates"] as object[] : null;
                if (p == null || c == null || c.Length < 2 || c[0] == null || c[1] == null || S(p, "type") != "earthquake" || S(p, "mag").Length == 0 || S(p, "status") == "deleted") continue;   // not quarry blasts and the like
                var q = new Q { Id = S(f, "id"), Place = S(p, "place"), Mag = Convert.ToDouble(p["mag"], Inv), At = Convert.ToInt64(p["time"], Inv), Lon = Convert.ToDouble(c[0], Inv), Lat = Convert.ToDouble(c[1], Inv), Km = c.Length > 2 && c[2] != null ? Math.Max(0, Convert.ToDouble(c[2], Inv)) : 0 }; if (q.Id.Length > 0 && Math.Abs(q.Lat) <= 90 && Math.Abs(q.Lon) <= 180) got[q.Id] = q;
            }
            lock (gate) { if (whole) all = got; else foreach (var q in got.Values) all[q.Id] = q; }
        }
        static double Miles(Q q, Dictionary<string, object> pos)
        {
            if (pos == null) return -1; double la = Convert.ToDouble(pos["lat"], Inv) * Math.PI / 180, lb = q.Lat * Math.PI / 180, dl = (q.Lon - Convert.ToDouble(pos["lon"], Inv)) * Math.PI / 180, a = Math.Sin((lb - la) / 2), b = Math.Sin(dl / 2);
            return 3958.8 * 2 * Math.Asin(Math.Min(1, Math.Sqrt(a * a + Math.Cos(la) * Math.Cos(lb) * b * b)));
        }
        // ---- what this station has sent: kept across a restart. state: sent, asked (the Control Station decides), done
        static List<Dictionary<string, object>> Sent() { try { return Program.Json.Deserialize<List<Dictionary<string, object>>>(Settings.Get("eqSent") ?? "[]") ?? new List<Dictionary<string, object>>(); } catch { return new List<Dictionary<string, object>>(); } }
        static void SaveSent(List<Dictionary<string, object>> l) { Settings.Set("eqSent", Program.Json.Serialize(l)); }
        static long Num(Dictionary<string, object> d, string k) { double v; double.TryParse(S(d, k), System.Globalization.NumberStyles.Float, Inv, out v); return (long)v; }
        static string Comment(Q q) { return "M" + q.Mag.ToString("0.0", Inv) + " " + Math.Round(q.Km / 1.609344).ToString(Inv) + " mi deep " + Local(q) + " local, USGS"; }
        static string Local(Q q) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(q.At).ToLocalTime().ToString("HHmm", Inv); }
        static string NameFor(Q q)
        {
            string n = "EQ-" + Local(q); var used = new HashSet<string>(Sent().Where(x => S(x, "id") != q.Id && S(x, "state") != "done").Select(x => S(x, "name")).Concat(ObjectBeacons.List().Select(o => S(o, "name")))); if (!used.Contains(n)) return n;
            for (char c = 'A'; c <= 'Z'; c++) if (!used.Contains(n + c)) return n + c; throw new Exception("There are too many earthquakes at that minute already.");
        }
        static Dictionary<string, object> Obj(Q q, string name, long until) { return new Dictionary<string, object> { { "name", name }, { "oldName", name }, { "lat", Math.Round(q.Lat, 5) }, { "lon", Math.Round(q.Lon, 5) }, { "sym", "\\Q" }, { "comment", Comment(q) }, { "every", 30 }, { "path", "WIDE2-1" }, { "via", Via }, { "from", Station.Call() ?? "" }, { "until", until } }; }
        // the same way as an object made in its window. "asked": the Control Station approves it first.
        static string Put(Dictionary<string, object> o)
        {
            if (Links.ObjectsGoToNc) { Links.RequestObject(o, false); return "asked"; }
            if (Links.OpenObjects || Links.NcPublishes) { Links.Publish(Links.PubOf(o), null, false); return "sent"; }
            if (string.IsNullOrEmpty(Station.Call())) throw new Exception("Set your callsign in Configuration first.");
            if (Operator.Deny() != null) throw new Exception(Operator.Deny());
            string name = S(o, "name"); var was = ObjectBeacons.Get(name); var rec = ObjectBeacons.Save(o); ObjLog.Add(was == null ? "created" : "changed", name, was, rec, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, S(rec, "from"), Links.MyIdPublic, ""); return "sent";
        }
        static void Remove(string name)
        {
            var own = ObjectBeacons.Get(name); if (own != null && S(own, "nc") != "1") { ObjectBeacons.Delete(name); ObjLog.Add("removed", name, own, null, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, S(own, "from"), Links.MyIdPublic, ""); }
            else { var pub = Links.Official(name); if (Links.ObjectsGoToNc) { if (pub != null || own != null) Links.RequestObject(pub ?? own, true); } else if (pub != null) Links.EndPub(name); }
            Events.Publish(new Dictionary<string, object> { { "type", "object" }, { "name", name }, { "kill", true }, { "ts", Jobs.Now() } });
        }
        static void Send(Q q, bool auto)
        {
            string name = NameFor(q); long now = Jobs.Now(); string state = Put(Obj(q, name, now + For)); var l = Sent(); l.RemoveAll(x => S(x, "id") == q.Id || Num(x, "at") < now - 24 * Hour);
            l.Add(new Dictionary<string, object> { { "id", q.Id }, { "name", name }, { "mag", q.Mag }, { "at", now }, { "until", now + For }, { "auto", auto }, { "state", state } }); SaveSent(l);
            Log.Write("Earthquake: " + name + " " + Comment(q) + (state == "asked" ? " sent to the Control Station to approve" : " goes to APRS for 2 hours") + (auto ? ", automatically" : ""));
        }
        static void Stop(string id, string why) { var l = Sent(); var x = l.FirstOrDefault(y => S(y, "id") == id && S(y, "state") != "done"); if (x == null) return; x["state"] = "done"; SaveSent(l); Remove(S(x, "name")); Log.Write("Earthquake: stopped sending " + S(x, "name") + (why.Length > 0 ? ": " + why : "")); }

        // What linked stations need so that only one of them sends an earthquake: "sent", "done", or "will" for one this station would send
        public static Dictionary<string, object> ForLinks() { lock (gate) return new Dictionary<string, object>(offers); }
        static Dictionary<string, string> Others(string id, List<Dictionary<string, object>> live)   // station id to state
        {
            var d = new Dictionary<string, string>(); foreach (var st in live) { var one = st.ContainsKey("one") ? st["one"] as Dictionary<string, object> : null; var eq = one != null && one.ContainsKey("eq") ? one["eq"] as Dictionary<string, object> : null; var v = S(eq, id); if (v.Length > 0) d[S(st, "id")] = v; } return d;
        }
        static void Offer(List<string> will) { var d = new Dictionary<string, object>(); foreach (var i in will) d[i] = "will"; foreach (var x in Sent().Where(x => Num(x, "at") > Jobs.Now() - 3 * Hour)) d[S(x, "id")] = S(x, "state") == "done" ? "done" : "sent"; bool diff; lock (gate) { diff = Program.Json.Serialize(offers) != Program.Json.Serialize(d); offers = d; } if (diff) Links.StatusNow(); }

        static void Tick()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try { if (Demo.Playing) return; Keep(); if (!On) { Offer(new List<string>()); return; } Fetch(); Tell(); Auto(); }
            catch (Exception ex) { Log.Write("Earthquakes: " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }
        static bool Fetch()
        {
            // the last hour every minute, and the whole week now and then: that one has the late reports, and leaves out what USGS withdrew
            bool small = Min < 2.5; long now = Mono.Ms; bool week = weekAt < 0 || weekSmall != small || now - weekAt > (small ? 30 : 10) * 60000, hour = hourAt < 0 || now - hourAt > 55000; if (!week && !hour) return false; if (week && hourAt >= 0 && err.Length > 0 && now - hourAt < 55000) return false; hourAt = now;
            try
            {
                string j = Encoding.UTF8.GetString(Weather.Http(Base + (small ? "1.0" : "2.5") + (week ? "_week" : "_hour") + ".geojson", "application/geo+json, application/json")); Take(j, week); if (week) { weekAt = now; weekSmall = small; try { File.WriteAllText(FilePath, j); } catch (Exception qx) { Noticed.Note(qx); } Withdrawn(); }
                Net.Ok("quakes"); err = ""; okAt = Jobs.Now(); Changed(); return true;
            }
            catch (Exception ex) { bool was = err.Length > 0; err = ex.Message; Net.Fail("quakes", ex.Message); if (!was) Changed(); return false; }
        }
        static void Withdrawn()
        {
            foreach (var x in Sent().Where(x => S(x, "state") != "done")) { Q q; lock (gate) all.TryGetValue(S(x, "id"), out q); if (q == null) { Stop(S(x, "id"), "USGS no longer lists it"); continue; }
                double m = Convert.ToDouble(x["mag"], Inv); if (S(x, "state") == "sent" && Math.Abs(q.Mag - m) >= .25) { var l = Sent(); var y = l.First(z => S(z, "id") == q.Id); y["mag"] = q.Mag; SaveSent(l); Put(Obj(q, S(x, "name"), Num(x, "until"))); Log.Write("Earthquake: USGS changed " + S(x, "name") + " to " + Comment(q)); } }
        }
        // one whose time is up, or that was removed in the object's own window, is done
        static void Keep()
        {
            var l = Sent(); bool ch = false; foreach (var x in l.Where(x => S(x, "state") != "done")) { long at = Num(x, "at"); string n = S(x, "name"); bool there = ObjectBeacons.Get(n) != null || Links.Official(n) != null; if (there && S(x, "state") == "asked") { x["state"] = "sent"; ch = true; } else if (Num(x, "until") < Jobs.Now() || (!there && S(x, "state") == "sent" && Mono.Since(at) > 60000)) { if (Num(x, "until") < Jobs.Now()) Links.EndPub(n); x["state"] = "done"; ch = true; } }   // EndPub: an older CommsUnit that sends it doesn't know it has an end
            if (ch) { SaveSent(l); Changed(); }
        }
        static List<Q> Recent(Dictionary<string, object> pos, double mag, double miles) { long now = Jobs.Now(); lock (gate) return all.Values.Where(q => q.Mag >= mag - .001 && now - q.At < Hour && q.At - now < 5 * 60000 && Miles(q, pos) <= miles).OrderByDescending(q => q.Mag).ThenBy(q => q.Id, StringComparer.Ordinal).ToList(); }
        static void Tell()
        {
            var pos = Station.Pos(); if (Settings.Get("eqTell") == "false" || pos == null) return; var told = (Settings.Get("eqTold") ?? "").Split(',').ToList();
            foreach (var q in Recent(pos, 4, 100).Where(q => !told.Contains(q.Id))) { told.Add(q.Id); Settings.Set("eqTold", string.Join(",", told.Skip(Math.Max(0, told.Count - 30)))); lock (gate) { alerts.Add(q.Id); if (alerts.Count > 5) alerts.RemoveAt(0); } Log.Write("Earthquake alert: magnitude " + q.Mag.ToString("0.0", Inv) + ", " + q.Place); Changed(); }
        }
        static void Auto()
        {
            note = ""; if (AutoMag <= 0) { Offer(new List<string>()); return; } var pos = Station.Pos(); if (pos == null) { note = "Set your station's location first: distance is measured from it."; Offer(new List<string>()); return; }
            string no = string.IsNullOrEmpty(Station.Call()) ? "Set your callsign first." : Operator.Deny(); if (no != null) { note = "Nothing goes out now. " + no; Offer(new List<string>()); return; }   // Support never sends
            long since = (long)N("eqAutoSince", 0); var mine = Sent(); var c = Recent(pos, AutoMag, AutoFar).Where(q => q.At >= since && mine.All(x => S(x, "id") != q.Id)).ToList(); var live = Links.LiveStations(); Offer(c.Select(q => q.Id).ToList());
            foreach (var q in c)
            {
                long t; if (!first.TryGetValue(q.Id, out t)) { first[q.Id] = t = Mono.Ms; } var o = Others(q.Id, live); if (o.Values.Any(v => v != "will") || o.Any(x => string.CompareOrdinal(x.Key, Links.MyIdPublic) < 0)) continue;   // another station sends it
                if (live.Count > 0 && Mono.Ms - t < 25000) continue;   // time for linked stations to say that they would, or did
                var act = Sent().Where(x => S(x, "state") != "done").ToList(); int others = live.SelectMany(st => { var one = st.ContainsKey("one") ? st["one"] as Dictionary<string, object> : null; var eq = one != null && one.ContainsKey("eq") ? one["eq"] as Dictionary<string, object> : null; return eq == null ? new List<string>() : eq.Where(x => Convert.ToString(x.Value) == "sent").Select(x => x.Key).ToList(); }).Distinct().Count(i => act.All(x => S(x, "id") != i));
                if (act.Count + others >= AtOnce) { var weak = act.Where(x => S(x, "auto") == "True" && Convert.ToDouble(x["mag"], Inv) < q.Mag).OrderBy(x => Convert.ToDouble(x["mag"], Inv)).FirstOrDefault(); if (weak == null) continue; Stop(S(weak, "id"), "a stronger one takes its place"); }
                try { Send(q, true); } catch (Exception ex) { note = ex.Message; continue; } Changed();
            }
            Offer(c.Where(q => Sent().All(x => S(x, "id") != q.Id)).Select(q => q.Id).ToList()); if (first.Count > 200) first.Clear();
        }
        static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "quakes" } }); }

        public static Dictionary<string, object> Get()
        {
            var pos = Station.Pos(); var sent = Sent().GroupBy(x => S(x, "id")).ToDictionary(g => g.Key, g => g.Last()); var live = Links.LiveStations(); List<Q> l; List<string> al; lock (gate) { l = all.Values.ToList(); al = alerts.ToList(); } double min = Min, far = Far; long week = Jobs.Now() - 7 * 24 * Hour;
            Func<Q, object> one = q =>
            {
                Dictionary<string, object> x; sent.TryGetValue(q.Id, out x); var o = Others(q.Id, live).FirstOrDefault(y => y.Value == "sent"); double mi = Miles(q, pos); string st = S(x, "state");
                return new Dictionary<string, object> { { "id", q.Id }, { "mag", Math.Round(q.Mag, 1) }, { "place", q.Place }, { "at", q.At }, { "lat", q.Lat }, { "lon", q.Lon }, { "km", Math.Round(q.Km, 1) }, { "mi", mi < 0 ? (object)null : Math.Round(mi, 1) }, { "state", st }, { "auto", S(x, "auto") == "True" }, { "sentAt", Num(x, "at") }, { "by", o.Key == null ? "" : Links.NameOfPublic(o.Key) }, { "name", st == "sent" || st == "asked" ? S(x, "name") : "EQ-" + Local(q) }, { "text", Comment(q) } };
            };
            var show = On ? l.Where(q => q.Mag >= min - .001 && q.At >= week && (pos == null || far > 9000 || Miles(q, pos) <= far)).OrderByDescending(q => q.At).Take(1000).Select(one).ToList() : new List<object>();
            return new Dictionary<string, object> { { "on", On }, { "min", min }, { "far", far }, { "tell", Settings.Get("eqTell") != "false" }, { "auto", AutoMag }, { "autoFar", AutoFar }, { "via", Via }, { "okAt", okAt }, { "err", err }, { "note", note }, { "pos", pos != null }, { "list", show }, { "alerts", On ? l.Where(q => al.Contains(q.Id)).OrderByDescending(q => q.Mag).Select(one).ToList() : new List<object>() } };
        }
        public static Dictionary<string, object> Do(Dictionary<string, object> b)
        {
            string a = S(b, "action"), id = S(b, "id");
            if (a == "set")
            {
                string k = S(b, "key"), v = S(b, "value"); double n; bool num = double.TryParse(v, System.Globalization.NumberStyles.Float, Inv, out n);
                if (k == "on") { Settings.Set("eqOn", v == "true" ? "true" : "false"); Settings.Set("eqAutoSince", Jobs.Now().ToString(Inv)); hourAt = weekAt = -1; if (v != "true") lock (gate) alerts.Clear(); }
                else if (k == "tell") Settings.Set("eqTell", v == "true" ? "true" : "false"); else if (k == "via") Settings.Set("eqVia", v == "is" || v == "both" ? v : "rf");
                else if (k == "min" && num && n >= 1 && n <= 9) Settings.Set("eqMin", n.ToString(Inv)); else if (k == "far" && num && n >= 10) Settings.Set("eqFar", n.ToString(Inv)); else if (k == "autoFar" && num && n >= 10 && n <= 300) Settings.Set("eqAutoFar", n.ToString(Inv));
                else if (k == "auto" && num && (n == 0 || n >= 3 && n <= 9)) { Settings.Set("eqAuto", n.ToString(Inv)); Settings.Set("eqAutoSince", Jobs.Now().ToString(Inv)); }   // only ones from now on
                else throw new Exception("That setting isn't possible."); ThreadPool.QueueUserWorkItem(_ => Tick());
            }
            else if (a == "seen") lock (gate) alerts.Clear();
            else if (a == "stop") { Stop(id, "stopped by hand"); ThreadPool.QueueUserWorkItem(_ => Tick()); }
            else if (a == "send")
            {
                Q q; lock (gate) all.TryGetValue(id, out q); if (q == null) throw new Exception("USGS no longer lists that earthquake."); if (Sent().Any(x => S(x, "id") == id && S(x, "state") != "done")) throw new Exception("This station sends it already.");
                var o = Others(id, Links.LiveStations()).FirstOrDefault(x => x.Value == "sent"); if (o.Key != null) throw new Exception(Links.NameOfPublic(o.Key) + " sends it already."); if (Sent().Count(x => S(x, "state") != "done") >= AtOnce) throw new Exception("Three earthquakes at a time is the most. Stop one first."); Send(q, false); ThreadPool.QueueUserWorkItem(_ => Tick());
            }
            else throw new Exception("Unknown request."); Changed(); return Get();
        }
    }
}
