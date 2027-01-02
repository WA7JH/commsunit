// CommsUnit. A GPS plugged into a Pi SkyHarbor Feeder (2.16.0 and newer), read over the network (3.83.0).
// Only reading: nothing is sent to the Pi. Its time is never used for this computer's clock, because how long the network took isn't known.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace CommsUnit
{
    static class PiGps
    {
        public const string Id = "pi";   // in gpsPosFrom, and in /api/gpssky?from=
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture; static readonly object gate = new object(); static volatile int gen;
        public static string Host { get { return (Settings.Get("gpsPi") ?? "").Trim(); } }
        public static bool On { get { return Host.Length > 0; } }

        // state: the Feeder's own (ok, lost, quiet, error, starting, stopped), or off, connecting, none (no GPS set up on that Pi) and away (no answer)
        static string state = "off", detail = "", name = ""; static bool fix; static int mode, inUse; static double lat = double.NaN, lon = double.NaN, alt = double.NaN, hdop = double.NaN, spd, crs;
        static List<object> sats = new List<object>(); static long okAt;
        static double posLat = double.NaN, posLon = double.NaN;   // the last place it had a fix, held still while parked
        static List<object> shots = new List<object>(), blocked = new List<object>(); static int mins, known;
        static long watched; static bool Watching { get { return Mono.Ms - watched < 5000; } }
        public static void Watch() { watched = Mono.Ms; }   // its window is open: once a second

        public static void Apply()
        {
            int g; string host = Host;
            lock (gate)
            {
                g = ++gen; state = host == "" ? "off" : "connecting"; detail = name = ""; fix = false; mode = inUse = mins = known = 0; lat = lon = alt = hdop = posLat = posLon = double.NaN; spd = crs = 0; okAt = 0;
                sats = new List<object>(); shots = new List<object>(); blocked = new List<object>();
            }
            if (host != "") new Thread(() => Run(g, host)) { IsBackground = true, Name = "gps-pi" }.Start();
        }
        static string HostOf(string typed)
        {
            typed = (typed ?? "").Trim(); if (typed == "") return ""; Uri u;
            if (!Uri.TryCreate(typed.Contains("://") ? typed : "http://" + typed, UriKind.Absolute, out u) || u.Host == "") throw new Exception("That isn't an address. Type the Pi's, for example 192.168.1.50.");
            return u.Host.Trim('[', ']');
        }
        public static void Configure(string typed)
        {
            string h = HostOf(typed); if (string.Equals(h, Host, StringComparison.OrdinalIgnoreCase)) return;
            if (Settings.Get("gpsPosFrom") == Id) Settings.Set("gpsPosFrom", "");   // another Pi is another place: that's asked again
            Settings.Set("gpsPi", h); Apply();
        }
        static bool NotThere(Exception ex) { var we = ex as WebException; var r = we != null ? we.Response as HttpWebResponse : null; return r != null && r.StatusCode == HttpStatusCode.NotFound; }

        static void Run(int g, string host)
        {
            string told = ""; long skyTry = 0;
            while (g == gen)
            {
                bool good = false;
                try { Take(g, Drones.Fetch(Drones.PiUrl(host, "/gps.json"))); good = true; }
                catch (Exception ex)
                {
                    bool none = NotThere(ex); var we = ex as WebException;
                    lock (gate) { if (g != gen) return; state = none ? "none" : "away"; detail = none ? "That Pi has no GPS set up, or its Feeder is older than 2.16.0" : we != null && we.Status == WebExceptionStatus.Timeout ? "no answer" : ex is ArgumentException ? "that isn't a Feeder's GPS" : ex.Message.TrimEnd('.'); }
                }
                if (good && (skyTry == 0 || Mono.Ms - skyTry >= 60000))
                {
                    skyTry = Mono.Ms;
                    try { string date = ""; var t = Drones.Fetch(Drones.PiUrl(host, "/gps-sky.json"), r => date = r.Headers["Date"]); TakeSky(g, t, date); } catch (Exception qx) { Noticed.Note(qx); }
                }
                string now; lock (gate) now = state == "away" || state == "none" ? state + ": " + detail : state; if (now != told) { told = now; Log.Write("GPS on Sky Harbor: " + now); }
                bool w = Watching; int wait = good ? (w ? 1000 : 10000) : w ? 3000 : 15000;
                for (int i = 0; i < wait / 100 && g == gen && (w || !Watching); i++) Thread.Sleep(100);   // opening its window doesn't wait
            }
        }

        // ---- what it says. It comes over the network, so only what's expected is kept.
        static object V(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? v : null; }
        static double N(object v) { double x; return v != null && !(v is bool) && double.TryParse(Convert.ToString(v, Inv), NumberStyles.Float, Inv, out x) && Math.Abs(x) < 1e15 ? x : double.NaN; }
        static int I(object v, int lo, int hi, int none) { double x = N(v); return double.IsNaN(x) || x < lo || x > hi ? none : (int)Math.Round(x); }
        static bool B(object v) { return v is bool ? (bool)v : N(v) == 1; }
        static string S(object v, int max) { var s = new string(((v as string) ?? "").Where(c => c >= 32 && c != 127).ToArray()).Trim(); return s.Length > max ? s.Substring(0, max) : s; }
        static IEnumerable<object> L(object v) { var e = v as IEnumerable; return e == null || v is string || v is IDictionary ? Enumerable.Empty<object>() : e.Cast<object>(); }
        static readonly string[] States = { "ok", "lost", "quiet", "error", "starting", "stopped" };

        static void Take(int g, string json)
        {
            var d = Program.Json.DeserializeObject(json) as Dictionary<string, object>; string st = d == null ? "" : S(V(d, "state"), 20); if (!States.Contains(st)) throw new ArgumentException("no GPS in it");
            var l = new List<object>();
            foreach (var x in L(V(d, "sats")).OfType<Dictionary<string, object>>().Take(150))
            {
                string s = S(V(x, "s"), 2); int n = I(V(x, "n"), 1, 999, 0); if (s.Length != 1 || "GRECJS".IndexOf(s[0]) < 0 || n == 0) continue;
                l.Add(new Dictionary<string, object> { { "s", s }, { "n", n }, { "el", I(V(x, "el"), 0, 90, -1) }, { "az", I(V(x, "az"), 0, 360, -1) }, { "db", I(V(x, "db"), 0, 99, 0) }, { "use", B(V(x, "use")) } });
            }
            lock (gate)
            {
                if (g != gen) return;
                state = st; detail = S(V(d, "detail"), 120); name = S(V(d, "name"), 80); sats = l; inUse = I(V(d, "inUse"), 0, 200, 0); okAt = Mono.Ms;
                double la = N(V(d, "lat")), lo = N(V(d, "lon")); bool real = Math.Abs(la) <= 90 && Math.Abs(lo) <= 180;   // false for NaN
                lat = real ? la : double.NaN; lon = real ? lo : double.NaN; alt = N(V(d, "alt")); hdop = N(V(d, "hdop"));
                fix = st == "ok" && B(V(d, "fix")) && real; mode = fix ? I(V(d, "mode"), 0, 3, 0) : 0; double k = N(V(d, "spd")), c = N(V(d, "crs")); spd = fix && k >= 2 ? k : 0; if (!double.IsNaN(c)) crs = c;
                // Without a fix, lat and lon are only the last good ones, so they're not taken as news.
                if (fix && (double.IsNaN(posLat) || spd >= 2 || Airports.Km(posLat, posLon, lat, lon) * 1000 > Math.Max(15, (double.IsNaN(hdop) ? 2 : hdop) * 10))) { posLat = lat; posLon = lon; }
            }
        }
        // Its times are the Pi's. The reply's Date says what time it is there: "now" can be old, since the list stops when the GPS is unplugged.
        static void TakeSky(int g, string json, string date)
        {
            var d = Program.Json.DeserializeObject(json) as Dictionary<string, object>; if (d == null || V(d, "shots") == null) throw new ArgumentException("no sky in it");
            double there = N(V(d, "now")); DateTime at; if (DateTime.TryParse(date, Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out at)) there = (at - new DateTime(1970, 1, 1)).TotalMilliseconds; if (double.IsNaN(there)) return;
            long shift = Jobs.Now() - (long)there; var l = new List<object>();
            foreach (var x in L(V(d, "shots")).OfType<Dictionary<string, object>>().Take(400))
            {
                double t = N(V(x, "t")); if (double.IsNaN(t) || t > there + 60000 || there - t > 3 * 3600000.0 + 60000) continue;
                var s = L(V(x, "s")).Select(q => L(q).ToArray()).Where(q => q.Length == 5 && Regex.IsMatch(S(q[0], 5), @"^[GRECJS]\d{1,3}$")).Take(150)
                    .Select(q => (object)new object[] { S(q[0], 5), I(q[1], 0, 90, -1), I(q[2], 0, 360, -1), I(q[3], 0, 99, 0), B(q[4]) ? 1 : 0 }).ToList();
                l.Add(new Dictionary<string, object> { { "t", (long)t + shift }, { "m", I(V(x, "m"), 0, 3, 0) }, { "s", s } });
            }
            var bad = L(V(d, "blocked")).Select(q => L(q).ToArray()).Where(q => q.Length == 2).Select(q => new[] { I(q[0], 0, 359, -1), I(q[1], 0, 89, -1) }).Where(q => q[0] >= 0 && q[1] >= 0).Take(300).Select(q => (object)new object[] { q[0], q[1] }).ToList();
            lock (gate) { if (g != gen) return; shots = l; blocked = bad; mins = I(V(d, "mins"), 0, 100000000, 0); known = I(V(d, "known"), 0, 10000, 0); }
        }

        // ---- for the GPS window
        static object O(double v, int n) { return double.IsNaN(v) ? null : (object)Math.Round(v, n); }
        public static Dictionary<string, object> Get()
        {
            if (!On) return null;
            lock (gate)
            {
                long age = okAt == 0 ? -1 : Mono.Ms - okAt; bool f = fix && age < 30000;
                return new Dictionary<string, object> { { "host", Host }, { "state", state }, { "detail", detail }, { "name", name }, { "age", age < 0 ? null : (object)age }, { "fix", f }, { "mode", f ? mode : 0 }, { "inUse", f ? inUse : 0 }, { "sats", sats },
                    { "lat", O(lat, 6) }, { "lon", O(lon, 6) }, { "alt", f ? O(alt, 1) : null }, { "hdop", f ? O(hdop, 1) : null }, { "spd", f ? Math.Round(spd, 1) : 0.0 }, { "crs", Math.Round(crs) },
                    { "pos", double.IsNaN(posLat) ? null : new Dictionary<string, object> { { "lat", Math.Round(posLat, 6) }, { "lon", Math.Round(posLon, 6) } } } };
            }
        }
        public static Dictionary<string, object> Sky() { lock (gate) return new Dictionary<string, object> { { "now", Jobs.Now() }, { "mins", mins }, { "known", known }, { "blocked", blocked }, { "shots", shots } }; }
        // 3.96.0: passed on to linked CommsUnits, when this computer has no GPS of its own. "pi" says whose it is: its place is where the
        // Pi is, so a map doesn't take it for this station's unless "here" says that's how it's used.
        public static bool Shared { get { lock (gate) return On && okAt != 0 && Mono.Ms - okAt < 60000 && state != "none"; } }
        public static void ForLinks(Dictionary<string, object> d)
        {
            if (!Shared) return;
            lock (gate)
            {
                bool f = fix && Mono.Ms - okAt < 30000; d["has"] = true; d["pi"] = true; d["here"] = Settings.Get("gpsPosFrom") == Id; d["fix"] = f; d["mode"] = f ? mode : 0; d["sats"] = f ? inUse : 0; d["spd"] = f ? Math.Round(spd, 1) : 0.0; d["crs"] = Math.Round(crs); d["lat"] = O(posLat, 6); d["lon"] = O(posLon, 6);
                d["sky"] = string.Join(";", sats.Cast<Dictionary<string, object>>().Select(s => s["s"] + "" + s["n"] + " " + s["el"] + " " + s["az"] + " " + s["db"] + " " + ((bool)s["use"] ? 1 : 0)));
            }
        }
        // Its last 3 hours of satellites, the way GpsSky.ForLink sends this computer's own
        public static Dictionary<string, object> ForLink(long since)
        {
            lock (gate)
            {
                var t = string.Join("\n", shots.Cast<Dictionary<string, object>>().Where(x => (long)x["t"] > since).Select(x => x["t"] + "|" + x["m"] + "|" + string.Join(";", ((List<object>)x["s"]).Cast<object[]>().Select(s => string.Join(" ", s)))));
                return new Dictionary<string, object> { { "now", Jobs.Now() }, { "mins", mins }, { "known", known }, { "blocked", blocked }, { "shots", GpsSky.Zip(t) } };
            }
        }
        // For the station's own place, only when that was chosen. Without a fix, the last good place, standing still.
        public static Dictionary<string, object> Where()
        {
            lock (gate) { if (!On || double.IsNaN(posLat)) return null; bool f = fix && Mono.Ms - okAt < 30000; return new Dictionary<string, object> { { "lat", Math.Round(posLat, 6) }, { "lon", Math.Round(posLon, 6) }, { "spd", f ? spd : 0.0 }, { "crs", crs } }; }
        }

        // Find Sky Harbor: the address typed, and the receivers CommsUnit already uses, as for the drone list
        public static Dictionary<string, object> Find(string typed)
        {
            var hosts = Drones.Receivers(typed); Uri u; if (Uri.TryCreate(Drones.SavedUrl, UriKind.Absolute, out u) && Adsb.Feeds.IsLocal(u.Host) && !hosts.Contains(u.Host, StringComparer.OrdinalIgnoreCase)) hosts.Add(u.Host);
            if (hosts.Count == 0) throw new Exception("Type the Pi's address in the box first, for example 192.168.1.50.");
            var found = new Dictionary<string, object>[hosts.Count]; var th = new List<Thread>();
            for (int i = 0; i < hosts.Count; i++)
            {
                int n = i; var t = new Thread(() =>
                {
                    try
                    {
                        bool has = false;
                        try { var d = Program.Json.DeserializeObject(Drones.Fetch(Drones.PiUrl(hosts[n], "/gps.json"))) as Dictionary<string, object>; has = d != null && States.Contains(S(V(d, "state"), 20)); }
                        catch (WebException ex) { if (!NotThere(ex)) return; }
                        if (!has) { var m = Drones.PiMap(hosts[n]); if (m == null || !m.ContainsKey("aircraft")) return; }   // a Feeder, without a GPS
                        found[n] = new Dictionary<string, object> { { "host", hosts[n] }, { "on", has } };
                    }
                    catch (Exception qx) { Noticed.Note(qx); }
                }) { IsBackground = true };
                t.Start(); th.Add(t);
            }
            foreach (var t in th) t.Join(12000);
            return found.Where(x => x != null).OrderByDescending(x => (bool)x["on"]).FirstOrDefault() ?? new Dictionary<string, object> { { "host", "" }, { "tried", string.Join(", ", hosts) } };
        }
    }
}
