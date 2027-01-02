// CommsUnit. Ships and buoys by AIS.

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
    // ---------------------------------------------------------------- Ships (AIS)
    // From an existing AIS receiver (NMEA !AIVDM lines over TCP, or UDP sent to us), or from AIS-catcher
    // running on an SDR here (which serves NMEA on TCP port 10110).
    class Ship
    {
        public string Mmsi, Name = "", Call = "", Dest = "";
        public int Type = -1, Status = -1, Heading = -1, Length = 0;
        public double Lat = double.NaN, Lon = double.NaN, Sog = -1, Cog = -1;
        public DateTime Seen, PosAt; public bool Dirty;   // PosAt: when its position was heard
        public Dictionary<string, object> Ev;   // what the page was last sent about it (the shared map draws from the same)
    }

    static class Ais
    {
        public static List<Ship> Snapshot() { lock (gate) return ships.Values.ToList(); }

        static readonly object gate = new object();
        static readonly Dictionary<string, Ship> ships = new Dictionary<string, Ship>();
        // Aids to navigation (AIS message 21): buoys, beacons, lights; virtual ones exist only in AIS.
        class Aton { public string Mmsi, Name = ""; public int Type; public double Lat = double.NaN, Lon = double.NaN; public bool Virt, Off, Dirty; public DateTime Seen; public Dictionary<string, object> Ll; public bool LlTried; public Dictionary<string, object> Ev; }
        // Aids to navigation for the shared map: as the page gets them.
        public static List<Dictionary<string, object>> AtonEvs() { lock (gate) return atons.Values.Where(a => a.Ev != null && !double.IsNaN(a.Lat)).Select(a => a.Ev).ToList(); }
        static readonly Dictionary<string, Aton> atons = new Dictionary<string, Aton>();
        static readonly Dictionary<string, string[]> parts = new Dictionary<string, string[]>();
        static volatile bool want; static int gen; static IDisposable sock; static Timer pub;
        public static string State = "off", Detail = "";
        public static long Messages;

        public static string Source { get { var v = Settings.Get("aisSource"); return v == "remote" || v == "sdr" ? v : "off"; } }
        public static string Host { get { return Settings.Get("aisHost") ?? "127.0.0.1"; } }
        public static int Port { get { int p; return int.TryParse(Settings.Get("aisPort"), out p) && p > 0 ? p : 10110; } }
        public static string Proto { get { return Settings.Get("aisProto") == "udp" ? "udp" : "tcp"; } }
        public static bool Show { get { return Settings.Get("aisShow") != "false"; } }

        public static void AutoStart() { if (pub == null) { LoadNow(); pub = new Timer(_ => Publish(), null, 1000, 3000); } Apply(); }

        // ---- 3.80.0: the ships and buoys on the map now, as linked units and the file for the next start get them. Ages in seconds.
        static double Ago(DateTime t) { return Math.Round(Math.Max(0, (DateTime.UtcNow - t).TotalSeconds), 1); }
        static double Num(Dictionary<string, object> d, string k) { object v; double x; return d.TryGetValue(k, out v) && v != null && double.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x) ? x : double.NaN; }
        static string Text(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).Trim() : ""; }
        public static List<Dictionary<string, object>> ShipsForLinks()
        {
            lock (gate) return ships.Values.Where(s => !double.IsNaN(s.Lat) && Ago(s.Seen) < 1200).Select(s => new Dictionary<string, object> { { "mmsi", s.Mmsi }, { "seen", Ago(s.Seen) }, { "seen_pos", Ago(s.PosAt) }, { "lat", Math.Round(s.Lat, 6) }, { "lon", Math.Round(s.Lon, 6) },
                { "sog", s.Sog }, { "cog", s.Cog }, { "hdg", s.Heading }, { "status", s.Status }, { "name", s.Name }, { "call", s.Call }, { "dest", s.Dest }, { "type", s.Type }, { "len", s.Length } }).ToList();
        }
        public static List<Dictionary<string, object>> AtonsForLinks()
        {
            lock (gate) return atons.Values.Where(a => !double.IsNaN(a.Lat) && Ago(a.Seen) < 3600).Select(a => new Dictionary<string, object> { { "mmsi", a.Mmsi }, { "seen", Ago(a.Seen) }, { "lat", Math.Round(a.Lat, 6) }, { "lon", Math.Round(a.Lon, 6) }, { "name", a.Name }, { "type", a.Type }, { "virt", a.Virt }, { "off", a.Off } }).ToList();
        }
        // The newest report wins; an older one only fills in what isn't known yet. older: seconds to add to every age.
        public static void ShipsFromLink(List<Dictionary<string, object>> l, double older)
        {
            var now = DateTime.UtcNow;
            lock (gate)
                foreach (var d in l)
                {
                    string mmsi = Text(d, "mmsi"); double age = Num(d, "seen") + older, posAge = Num(d, "seen_pos") + older, lat = Num(d, "lat"), lon = Num(d, "lon");
                    if (!System.Text.RegularExpressions.Regex.IsMatch(mmsi, @"^\d{9}$") || !(age >= 0 && age < 1200) || !(posAge >= 0) || !(Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180) || (lat == 0 && lon == 0)) continue;
                    Ship s; var was = ships.TryGetValue(mmsi, out s) ? s.Seen : DateTime.MinValue; var heard = now.AddSeconds(-age); bool newer = heard > was;
                    s = Get(mmsi); s.Seen = newer ? heard : was; if (newer) s.Dirty = true;
                    string name = Text(d, "name"), call = Text(d, "call"), dest = Text(d, "dest"); double type = Num(d, "type"), len = Num(d, "len");
                    if (name.Length > 0 && name != s.Name && (newer || s.Name.Length == 0)) { s.Name = name; s.Dirty = true; }
                    if (call.Length > 0 && call != s.Call && (newer || s.Call.Length == 0)) { s.Call = call; s.Dirty = true; }
                    if (dest.Length > 0 && dest != s.Dest && (newer || s.Dest.Length == 0)) { s.Dest = dest; s.Dirty = true; }
                    if (type > 0 && (int)type != s.Type && (newer || s.Type <= 0)) { s.Type = (int)type; s.Dirty = true; }
                    if (len > 0 && (int)len != s.Length && (newer || s.Length <= 0)) { s.Length = (int)len; s.Dirty = true; }
                    var at = now.AddSeconds(-posAge);
                    if (double.IsNaN(s.Lat) || at > s.PosAt)   // these belong together
                    {
                        s.Lat = lat; s.Lon = lon; s.PosAt = at; double x; s.Dirty = true;
                        x = Num(d, "sog"); if (x >= 0) s.Sog = x; x = Num(d, "cog"); if (x >= 0) s.Cog = x; x = Num(d, "hdg"); if (x >= 0) s.Heading = (int)x; x = Num(d, "status"); if (x >= 0) s.Status = (int)x;
                    }
                    Remember(s);
                }
        }
        public static void AtonsFromLink(List<Dictionary<string, object>> l, double older)
        {
            var now = DateTime.UtcNow;
            lock (gate)
                foreach (var d in l)
                {
                    string mmsi = Text(d, "mmsi"), name = Text(d, "name"); double age = Num(d, "seen") + older, lat = Num(d, "lat"), lon = Num(d, "lon");
                    if (!System.Text.RegularExpressions.Regex.IsMatch(mmsi, @"^\d{9}$") || !(age >= 0 && age < 3600) || !(Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180) || (lat == 0 && lon == 0)) continue;
                    Aton a; var heard = now.AddSeconds(-age); if (atons.TryGetValue(mmsi, out a) && a.Seen >= heard) continue;
                    if (a == null) atons[mmsi] = a = new Aton { Mmsi = mmsi };
                    if (name != a.Name || lat != a.Lat || lon != a.Lon) a.LlTried = false;
                    a.Name = name; a.Type = Math.Max(0, (int)Num(d, "type")); a.Lat = lat; a.Lon = lon; a.Virt = Text(d, "virt") == "True"; a.Off = Text(d, "off") == "True"; a.Seen = heard; a.Dirty = true;
                }
        }
        // For a page that just opened: everything on the map, however long ago it last changed.
        public static Dictionary<string, object> AllNow() { lock (gate) return new Dictionary<string, object> { { "ships", ships.Values.Where(s => s.Ev != null).Select(s => s.Ev).ToList() }, { "atons", atons.Values.Where(a => a.Ev != null).Select(a => a.Ev).ToList() } }; }
        // Kept across a restart, so the map doesn't wait for every moored ship to speak again.
        static string NowPath { get { return Path.Combine(Program.AppDataDir, "ships-now.json"); } }
        static long nowSaved; static readonly object nowGate = new object();
        public static void SaveNow()
        {
            lock (nowGate)
                try
                {
                    nowSaved = Mono.Ms; var d = new Dictionary<string, object> { { "ts", Jobs.Now() }, { "ships", ShipsForLinks() }, { "atons", AtonsForLinks() } };
                    File.WriteAllText(NowPath + ".tmp", Program.Json.Serialize(d)); if (File.Exists(NowPath)) File.Delete(NowPath); File.Move(NowPath + ".tmp", NowPath);
                }
                catch (Exception ex) { Log.Write("Ships: couldn't save the list: " + ex.Message); }
        }
        static void LoadNow()
        {
            nowSaved = Mono.Ms; if (Source == "off" && !Links.Enabled) return;
            try
            {
                if (!File.Exists(NowPath)) return; var d = Program.Json.DeserializeObject(File.ReadAllText(NowPath)) as Dictionary<string, object>; if (d == null) return;
                double older = Mono.Since(Convert.ToInt64(d["ts"])) / 1000.0; if (older > 3600) return; if (older < 0) older = 0;
                Func<string, List<Dictionary<string, object>>> l = k => (d[k] as System.Collections.IEnumerable ?? new object[0]).Cast<object>().OfType<Dictionary<string, object>>().ToList();
                ShipsFromLink(l("ships"), older); AtonsFromLink(l("atons"), older);
            }
            catch (Exception ex) { Log.Write("Ships: couldn't read the saved list: " + ex.Message); }
        }


        // Start or stop the connection to match the settings. For the SDR source the decoder serves TCP 10110 here.
        public static void Apply()
        {
            lock (gate) { want = false; gen++; try { if (sock != null) sock.Dispose(); } catch (Exception qx) { Noticed.Note(qx); } sock = null; }
            if (Source == "off" || !Show) { SetState("off", ""); return; }
            int g; lock (gate) { want = true; g = gen; }
            string host = Source == "sdr" ? "127.0.0.1" : Host; int port = Source == "sdr" ? 10110 : Port; string proto = Source == "sdr" ? "tcp" : Proto;
            new Thread(() => Loop(g, host, port, proto)) { IsBackground = true, Name = "ais" }.Start();
            new Thread(() => WebLoop(g)) { IsBackground = true, Name = "ais-web" }.Start();
        }

        // ---- Ship names from AIS-catcher's web view. Ships send their name only about every 6 minutes, so a ship
        // never seen before shows its MMSI until then. AIS-catcher's web view lists every ship it already knows,
        // so CommsUnit reads that list when it connects and every 3 minutes, and new ships are named right away.
        public const int SdrWebPort = 8110;
        public static bool WebOn { get { return Settings.Get("aisWebOn") != "false"; } }
        public static string WebDefault { get { return Source == "sdr" ? "http://127.0.0.1:" + SdrWebPort : "http://" + Host + ":8100"; } }
        public static string WebUrl { get { var v = (Settings.Get("aisWeb") ?? "").Trim(); return v.Length > 0 ? v.TrimEnd('/') : WebDefault; } }
        public static string WebState = "", WebDetail = "";
        static void WebSet(string st, string d) { WebState = st; WebDetail = d; Events.Publish(new Dictionary<string, object> { { "type", "aisWeb" }, { "state", st }, { "detail", d } }); }
        static void WebLoop(int g)
        {
            Thread.Sleep(Source == "sdr" ? 8000 : 1500);   // give a just-started AIS-catcher a moment
            while (want && g == gen)
            {
                if (!WebOn) WebSet("off", "");
                else
                {
                    string url = WebUrl;
                    try { int n = WebNames(url); WebSet("ok", n + " ship" + (n == 1 ? "" : "s") + " from " + url); }
                    catch (Exception ex) { WebSet("error", url + ": " + ex.Message); }
                }
                for (int i = 0; i < 180 && want && g == gen; i++) Thread.Sleep(1000);
            }
        }
        static string WebGet(string url)
        {
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.Timeout = 8000; q.ReadWriteTimeout = 15000; q.Proxy = null; q.UserAgent = "CommsUnit"; q.Accept = "application/json";
            using (var r = (HttpWebResponse)q.GetResponse()) using (var rd = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) return rd.ReadToEnd();
        }
        // Newer AIS-catcher: /api/v1/vessels (name, callsign, ship_type, length_m). Older: /api/ships.json
        // (shipname, callsign, shiptype, to_bow and to_stern). Either way, find the rows that carry an MMSI.
        static int WebNames(string url)
        {
            object doc = null; Exception last = null;
            foreach (var path in new[] { "/api/ships.json", "/ships.json", "/api/v1/vessels?view=brief" })   // the first two have positions as well (3.90.0)
            {
                try { var t = WebGet(url + path).TrimStart(); if (t.StartsWith("{") || t.StartsWith("[")) { doc = Program.Json.DeserializeObject(t); if (Rows(doc).Any()) break; } }
                catch (Exception ex) { last = ex; }
            }
            if (doc == null) throw new Exception(last is WebException ? "can't reach AIS-catcher's web view (" + last.Message + ")" : "no ship list there");
            int n = 0;
            foreach (var row in Rows(doc))
            {
                Func<string[], string> str = ks => { foreach (var k in ks) { object v; if (row.TryGetValue(k, out v) && v != null) { var x = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).Trim(); if (x.Length > 0) return x; } } return ""; };
                Func<string[], double> num = ks => { double d; var x = str(ks); return double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : -1; };
                string mmsi = str(new[] { "mmsi", "MMSI" }); if (!System.Text.RegularExpressions.Regex.IsMatch(mmsi, @"^\d{9}$")) continue;
                string name = str(new[] { "name", "shipname" }).Trim('@', ' '), call = str(new[] { "callsign" }).Trim('@', ' ');
                if (name.Length == 0) continue;
                int type = (int)num(new[] { "ship_type", "shiptype" });
                double len = num(new[] { "length_m" }); if (len <= 0) { double b = num(new[] { "to_bow_m", "to_bow" }), st = num(new[] { "to_stern_m", "to_stern" }); if (b > 0 && st > 0) len = b + st; }
                Learn(mmsi, name, call, type, len > 0 ? (int)Math.Round(len) : 0); n++;
            }
            try { WebPlaces(url, Rows(doc).ToList()); } catch (Exception ex) { Log.Write("Ships: couldn't read the positions in AIS-catcher's list: " + ex.Message); }
            return n;
        }
        // 3.90.0: positions from the same list, so a ship that's moored, or was heard before CommsUnit started, is on the map at once.
        // Its "last_signal" is the seconds since ANY message, so an old position can look new. "last_position" is the position's own age
        // (AIS-catcher after v0.71). Without it, the ship's track has the time of each position. With neither, no position is taken.
        static void WebPlaces(string url, List<Dictionary<string, object>> rows)
        {
            var l = new List<Dictionary<string, object>>(); var ask = new List<Dictionary<string, object>>();
            foreach (var r in rows)
            {
                string mmsi = Text(r, "mmsi"); double sig = Num(r, "last_signal"), la = Num(r, "lat"), lo = Num(r, "lon"), kind = Num(r, "mmsi_type");
                if (!System.Text.RegularExpressions.Regex.IsMatch(mmsi, @"^[2-7]\d{8}$") || !(sig >= 0 && sig < 1200) || !(Math.Abs(la) <= 90 && Math.Abs(lo) <= 180) || (la == 0 && lo == 0) || Text(r, "approx") == "True" || kind > 2) continue;   // ships only, and no rough positions
                var d = new Dictionary<string, object> { { "mmsi", mmsi }, { "seen", sig }, { "lat", la }, { "lon", lo }, { "name", Text(r, "shipname").Trim('@', ' ') }, { "call", Text(r, "callsign").Trim('@', ' ') }, { "dest", Text(r, "destination").Trim('@', ' ') }, { "type", r.ContainsKey("shiptype") ? r["shiptype"] : null } };
                double b = Num(r, "to_bow"), st = Num(r, "to_stern"); if (b > 0 && st > 0) d["len"] = b + st;
                foreach (var k in new[] { "speed:sog", "cog:cog", "heading:hdg", "status:status" }) { var f = k.Split(':'); if (r.ContainsKey(f[0])) d[f[1]] = r[f[0]]; }
                if (r.ContainsKey("last_position")) { double p = Num(r, "last_position"); if (!double.IsNaN(p)) { d["seen_pos"] = Math.Max(p, sig); l.Add(d); } }
                else ask.Add(d);
            }
            lock (gate) ask = ask.Where(d => { Ship s; return !ships.TryGetValue(Text(d, "mmsi"), out s) || double.IsNaN(s.Lat); }).ToList();   // the tracks are big: only for a ship that isn't on the map
            if (ask.Count > 0)
            {
                Dictionary<string, object> tr = null; try { tr = Program.Json.DeserializeObject(WebGet(url + "/api/allpath.json")) as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); }
                if (tr != null)
                {
                    // Times there are by the receiver's clock. A ship's newest position is never newer than its last message, and for most
                    // ships it was the last message, so the latest "position's time + seconds since the last message" is the receiver's time now.
                    var ends = new Dictionary<string, double[]>(); double now = 0;
                    foreach (var r in rows)
                    {
                        object o; string m = Text(r, "mmsi"); double sig = Num(r, "last_signal"); if (!(sig >= 0) || !tr.TryGetValue(m, out o)) continue; double[] best = null;
                        foreach (var p in (o as System.Collections.IEnumerable ?? new object[0]).Cast<object>().OfType<System.Collections.IEnumerable>())
                        {
                            var v = p.Cast<object>().Select(x => { double y; return x != null && double.TryParse(Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y) ? y : double.NaN; }).ToArray();
                            if (v.Length >= 4 && v[3] > 0 && (best == null || v[3] > best[3])) best = v;
                        }
                        if (best != null) { ends[m] = best; now = Math.Max(now, best[3] + sig); }
                    }
                    foreach (var d in ask) { double[] e; if (!ends.TryGetValue(Text(d, "mmsi"), out e)) continue; d["lat"] = e[0]; d["lon"] = e[1]; d["seen_pos"] = Math.Max(now - e[3], Num(d, "seen")); l.Add(d); }
                }
            }
            l = l.Where(d => Num(d, "seen_pos") < 1200).ToList();
            lock (gate) l = l.Where(d => { Ship s; return !ships.TryGetValue(Text(d, "mmsi"), out s) || double.IsNaN(s.Lat) || Ago(s.PosAt) > Num(d, "seen_pos") + 5; }).ToList();
            if (l.Count == 0) return;
            if (l.Count > 20) Geofences.Settling();   // what was there already is only noted
            ShipsFromLink(l, 0); Links.SendShips(l); Log.Write("Ships: " + l.Count + " position" + (l.Count == 1 ? "" : "s") + " from AIS-catcher's list");
        }
        static IEnumerable<Dictionary<string, object>> Rows(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d != null)
            {
                if (d.ContainsKey("mmsi") || d.ContainsKey("MMSI")) { yield return d; yield break; }
                foreach (var v in d.Values) if (v is System.Collections.IEnumerable && !(v is string)) foreach (var r in Rows(v)) yield return r;
                yield break;
            }
            var a = o as System.Collections.IEnumerable;
            if (a != null && !(o is string)) foreach (var x in a) foreach (var r in Rows(x)) yield return r;
        }
        // A name from the list fills a ship that has none yet, and goes into the name memory; a name heard over
        // the air is never replaced.
        static void Learn(string mmsi, string name, string call, int type, int len)
        {
            lock (gate)
            {
                Ship s;
                if (ships.TryGetValue(mmsi, out s))
                {
                    bool ch = false;
                    if (s.Name.Length == 0) { s.Name = name; ch = true; }
                    if (s.Call.Length == 0 && call.Length > 0) { s.Call = call; ch = true; }
                    if (s.Type < 0 && type > 0) { s.Type = type; ch = true; }
                    if (s.Length <= 0 && len > 0) { s.Length = len; ch = true; }
                    if (ch) { Remember(s); s.Dirty = true; }
                }
                else
                {
                    var k = Known(); string[] old;
                    if (!k.TryGetValue(mmsi, out old) || old[0].Length == 0)
                    { k[mmsi] = new[] { name.Replace("\t", " "), call.Replace("\t", " "), type.ToString(), len.ToString(), DateTime.UtcNow.ToString("yyyy-MM-dd") }; knownDirty = true; }
                }
                SaveKnown();
            }
        }

        static void SetState(string st, string d) { State = st; Detail = d; Events.Publish(new Dictionary<string, object> { { "type", "aisStatus" }, { "state", st }, { "detail", d }, { "ts", Jobs.Now() } }, true); }

        static void Loop(int g, string host, int port, string proto)
        {
            int wait = 3;
            while (want && g == gen)
            {
                try
                {
                    if (proto == "udp")
                    {
                        var u = new UdpClient(new IPEndPoint(IPAddress.Any, port));
                        lock (gate) { if (g != gen) { u.Close(); return; } sock = u; }
                        SetState("connected", "listening for UDP on port " + port);
                        var ep = new IPEndPoint(IPAddress.Any, 0);
                        while (want && g == gen)
                        {
                            var data = u.Receive(ref ep);
                            foreach (var l in Encoding.ASCII.GetString(data).Split(new[] { '\n' })) Line(l);
                        }
                    }
                    else
                    {
                        SetState("connecting", host + ":" + port);
                        var c = new TcpClient();
                        lock (gate) { if (g != gen) return; sock = c; }
                        var ar = c.BeginConnect(host, port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new Exception("no answer from " + host + ":" + port);
                        c.EndConnect(ar); Net.KeepAlive(c); c.ReceiveTimeout = 600000;   // and, as a backup, reconnect after 10 quiet minutes
                        SetState("connected", host + ":" + port);
                        Log.Write("Ships: connected to " + host + ":" + port);
                        wait = 3;
                        var rd = new StreamReader(c.GetStream(), Encoding.ASCII);
                        string l;
                        while (want && g == gen && (l = rd.ReadLine()) != null) Line(l);
                        if (want && g == gen) throw new Exception("the receiver closed the connection");
                    }
                }
                catch (Exception ex)
                {
                    if (want && g == gen)
                    {
                        string msg = ex is SocketException && proto == "tcp" ? "nothing is listening on " + host + ":" + port : ex.Message;
                        if (Source == "sdr" && !Sdr.Running("ais")) msg = "the AIS decoder isn't running";
                        SetState("error", msg);
                    }
                }
                finally { lock (gate) { try { if (sock != null) sock.Dispose(); } catch (Exception qx) { Noticed.Note(qx); } sock = null; } }
                if (!want || g != gen) break;
                for (int i = 0; i < wait * 10 && want && g == gen; i++) Thread.Sleep(100);
                wait = Math.Min(wait * 2, 30);
            }
        }

        // One NMEA line: !AIVDM,count,num,seq,channel,payload,fill*CS (an optional \tag block\ in front is skipped).
        public static DateTime LastData = DateTime.MinValue;
        public static void Line(string line)
        {
            LastData = DateTime.UtcNow;
            string t = line.Trim();
            if (t.StartsWith("\\")) { int e = t.IndexOf('\\', 1); if (e < 0) return; t = t.Substring(e + 1); }
            if (t.Length < 15 || t[0] != '!' || !(t.Substring(3, 3) == "VDM" || t.Substring(3, 3) == "VDO")) return;
            Links.OnAis(line);
            int star = t.IndexOf('*'); if (star > 0) t = t.Substring(0, star);
            var f = t.Split(new[] { ',' });
            if (f.Length < 7) return;
            int count, num, fill; if (!int.TryParse(f[1], out count) || !int.TryParse(f[2], out num)) return;
            int.TryParse(f[6], out fill);
            Messages++;
            if (count == 1) { Decode(f[5], fill); return; }
            string key = f[3] + "/" + f[4];
            string[] buf;
            lock (gate)
            {
                if (num == 1 || !parts.TryGetValue(key, out buf) || buf.Length != count) parts[key] = buf = new string[count];
                if (num < 1 || num > count) return;
                buf[num - 1] = f[5];
                if (buf.Any(x => x == null)) return;
                parts.Remove(key);
            }
            Decode(string.Concat(buf), fill);
        }

        sealed class Bits
        {
            readonly byte[] b; public readonly int Len;
            public Bits(string payload, int fill)
            {
                b = new byte[payload.Length];
                for (int i = 0; i < payload.Length; i++) { int v = payload[i] - 48; if (v > 40) v -= 8; b[i] = (byte)(v & 63); }
                Len = payload.Length * 6 - fill;
            }
            public long U(int start, int len)
            {
                long v = 0;
                for (int i = start; i < start + len; i++) { int bit = i < Len ? (b[i / 6] >> (5 - i % 6)) & 1 : 0; v = (v << 1) | (long)bit; }
                return v;
            }
            public long S(int start, int len) { long v = U(start, len); if ((v & (1L << (len - 1))) != 0) v -= 1L << len; return v; }
            public string T(int start, int chars)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < chars && start + i * 6 + 6 <= Len; i++) { int v = (int)U(start + i * 6, 6); sb.Append((char)(v < 32 ? v + 64 : v)); }
                return sb.ToString().Replace("@", "").Trim();
            }
        }

        static Ship Get(string mmsi)
        {
            Ship s;
            if (!ships.TryGetValue(mmsi, out s))
            {
                ships[mmsi] = s = new Ship { Mmsi = mmsi };
                string[] k; if (Known().TryGetValue(mmsi, out k)) { s.Name = k[0]; s.Call = k[1]; int t; if (int.TryParse(k[2], out t)) s.Type = t; int l; if (int.TryParse(k[3], out l)) s.Length = l; }
            }
            s.Seen = DateTime.UtcNow; return s;
        }

        // Your own ship names (Configuration, or the Name this ship button): "MMSI name" per line. Used until the
        // ship sends its own name over AIS, and never expire.
        static Dictionary<string, string> userNames; static string userNamesText;
        public static string UserName(string mmsi)
        {
            string text = Settings.Get("shNames") ?? "";
            if (userNames == null || text != userNamesText)
            {
                var d = new Dictionary<string, string>();
                foreach (var raw in text.Split('\n'))
                {
                    var l = raw.Trim(); var m = System.Text.RegularExpressions.Regex.Match(l, @"^(\d{9})[\s,;:=-]+(.+)$");
                    if (m.Success) d[m.Groups[1].Value] = m.Groups[2].Value.Trim().ToUpperInvariant();
                }
                userNames = d; userNamesText = text;
            }
            string n; return userNames.TryGetValue(mmsi ?? "", out n) ? n : "";
        }
        // 3.59.0: your own name and type for a ship, each either filling in until the ship sends its own over AIS, or always
        // used. One line a ship in "shInfo": MMSI,NAME,fill|always,type,fill|always (then "private" to keep it off linked
        // stations). Yours first, then one shared by a linked station; the older "Your own ship names" list fills in after those.
        public class Mine { public string Name = "", Kind = ""; public bool NameAlways, KindAlways, Private; }
        // The kinds to choose from: the map's icon for each, and the AIS type number that stands for it.
        public static readonly Dictionary<string, int> Kinds = new Dictionary<string, int> { { "tug", 52 }, { "fish", 30 }, { "cargo", 70 }, { "tanker", 80 }, { "pass", 60 }, { "wsfA", 60 }, { "sail", 36 }, { "pleasure", 37 }, { "hsc", 40 }, { "pilot", 50 }, { "wig", 20 }, { "dredge", 33 },
            { "sar", 51 }, { "law", 55 }, { "fire", 90 }, { "mil", 35 }, { "cg", 35 }, { "cgIce", 35 }, { "cgBuoy", 35 }, { "hosp", 58 }, { "other", 90 } };
        public static Mine ParseMine(string val)
        {
            var f = (val ?? "").Split(','); Func<int, string> g = i => f.Length > i ? f[i].Trim() : "";
            return new Mine { Name = g(0).ToUpperInvariant(), NameAlways = g(1) == "always", Kind = Kinds.ContainsKey(g(2)) ? g(2) : "", KindAlways = g(3) == "always" };
        }
        static Dictionary<string, Mine> mineOwn; static string mineText;
        public static Mine OwnMine(string mmsi)
        {
            string text = Settings.Get("shInfo") ?? ""; var have = mineOwn;
            if (have == null || text != mineText)
            {
                have = new Dictionary<string, Mine>();
                foreach (var raw in text.Split('\n')) { bool pv; var l = Links.StripPrivate(raw.Trim(), out pv); int c = l.IndexOf(','); if (c != 9) continue; var m = ParseMine(l.Substring(10)); m.Private = pv; have[l.Substring(0, 9)] = m; }
                mineText = text; mineOwn = have;
            }
            Mine r; return have.TryGetValue(mmsi ?? "", out r) ? r : null;
        }
        public static Mine MineOf(string mmsi) { var m = OwnMine(mmsi); if (m != null) return m; var sv = Links.SharedTag("shi", mmsi); return sv == null ? null : ParseMine(sv); }
        public static string NameOf(Ship s)
        {
            var m = MineOf(s.Mmsi); if (m != null && m.Name.Length > 0 && (m.NameAlways || s.Name.Length == 0)) return m.Name;
            return s.Name.Length > 0 ? s.Name : UserName(s.Mmsi);
        }
        // Your type for a ship when it's the one in use, else null. AIS type 0 means "not available".
        public static string KindOf(Ship s) { var m = MineOf(s.Mmsi); return m != null && m.Kind.Length > 0 && (m.KindAlways || s.Type <= 0) ? m.Kind : null; }
        public static int TypeOf(Ship s) { var k = KindOf(s); return k == null ? s.Type : Kinds[k]; }
        public static void SetMine(string mmsi, Mine m)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(mmsi ?? "", @"^\d{9}$")) throw new Exception("That isn't a ship's MMSI number.");
            string name = System.Text.RegularExpressions.Regex.Replace(m.Name ?? "", @"[,\s]+", " ").Trim().ToUpperInvariant(); if (name.Length > 30) name = name.Substring(0, 30);
            string kind = Kinds.ContainsKey(m.Kind ?? "") ? m.Kind : "";
            var lines = (Settings.Get("shInfo") ?? "").Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Trim().Length > 0 && !x.Trim().StartsWith(mmsi)).ToList();
            if (name.Length > 0 || kind.Length > 0) lines.Add(mmsi + "," + name + "," + (m.NameAlways ? "always" : "fill") + "," + kind + "," + (m.KindAlways ? "always" : "fill") + (m.Private ? " private" : ""));
            Settings.Set("shInfo", string.Join("\n", lines));
            SetUserName(mmsi, "");   // it's in the new list now
        }
        public static Dictionary<string, object> MineInfo(string mmsi)
        {
            Ship s; lock (gate) ships.TryGetValue(mmsi ?? "", out s); var own = OwnMine(mmsi); var m = own ?? MineOf(mmsi) ?? new Mine { Name = UserName(mmsi) };
            return new Dictionary<string, object> { { "mmsi", mmsi }, { "kindType", m.Kind.Length > 0 && Kinds.ContainsKey(m.Kind) ? (object)Kinds[m.Kind] : null }, { "aisName", s == null ? "" : s.Name }, { "aisType", s == null ? -1 : s.Type }, { "name", m.Name }, { "nameAlways", m.NameAlways }, { "kind", m.Kind }, { "kindAlways", m.KindAlways }, { "private", m.Private }, { "from", own == null ? Links.SharedBy("shi", mmsi) : null }, { "linked", Links.On } };
        }
        public static void SetUserName(string mmsi, string name)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(mmsi ?? "", @"^\d{9}$")) return;
            name = (name ?? "").Replace("\t", " ").Replace("\n", " ").Trim().ToUpperInvariant();
            var lines = (Settings.Get("shNames") ?? "").Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Trim().Length > 0 && !x.Trim().StartsWith(mmsi)).ToList();
            if (name.Length > 0) lines.Add(mmsi + " " + name);
            Settings.Set("shNames", string.Join("\n", lines)); Renamed();
        }
        public static void Renamed() { lock (gate) foreach (var x in ships.Values) x.Dirty = true; }
        // Ship name memory: name, call sign, type and length by MMSI, so ships heard before are named right away.
        // Kept in ships-known.tsv; ships not heard for 90 days are dropped.
        static Dictionary<string, string[]> known; static bool knownDirty; static DateTime knownSaved;
        static string KnownPath { get { return Path.Combine(Program.AppDataDir, "ships-known.tsv"); } }
        static Dictionary<string, string[]> Known()
        {
            if (known != null) return known;
            known = new Dictionary<string, string[]>();
            try
            {
                if (File.Exists(KnownPath))
                    foreach (var l in File.ReadAllLines(KnownPath))
                    {
                        var f = l.Split('\t'); if (f.Length < 5) continue;
                        DateTime seen; if (!DateTime.TryParse(f[5 < f.Length ? 5 : 4], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out seen) || (DateTime.UtcNow - seen).TotalDays > 90) { knownDirty = true; continue; }
                        known[f[0]] = new[] { f[1], f[2], f[3], f[4], f.Length > 5 ? f[5] : DateTime.UtcNow.ToString("o") };
                    }
            }
            catch (Exception ex) { Log.Write("Ship name memory: " + ex.Message); }
            return known;
        }
        static void Remember(Ship s)
        {
            if (s.Name.Length == 0) return;
            var k = Known(); string[] old; k.TryGetValue(s.Mmsi, out old);
            var rec = new[] { s.Name.Replace("\t", " "), s.Call.Replace("\t", " "), s.Type.ToString(), s.Length.ToString(), DateTime.UtcNow.ToString("yyyy-MM-dd") };
            if (old == null || old[0] != rec[0] || old[1] != rec[1] || old[2] != rec[2] || old[3] != rec[3] || old[4] != rec[4]) { k[s.Mmsi] = rec; knownDirty = true; }
        }
        static void SaveKnown()
        {
            if (!knownDirty || (DateTime.UtcNow - knownSaved).TotalSeconds < 60) return;
            knownSaved = DateTime.UtcNow; knownDirty = false;
            try { var lines = Known().Select(x => x.Key + "\t" + string.Join("\t", x.Value)).ToArray(); File.WriteAllLines(KnownPath + ".tmp", lines); if (File.Exists(KnownPath)) File.Delete(KnownPath); File.Move(KnownPath + ".tmp", KnownPath); }
            catch (Exception ex) { Log.Write("Ship name memory: " + ex.Message); }
        }
        public static int KnownCount { get { lock (gate) return Known().Count; } }
        // What your own type for a ship counts as, for sending ships to APRS (null: go by AIS).
        static string MineRole(string k) { return k == null || k == "wsfA" ? null : k.StartsWith("cg") ? "cg" : k == "law" || k == "sar" || k == "fire" ? k : k == "hosp" ? "med" : ""; }
        public static List<Adsb.Snap> Snaps()
        {
            var r = new List<Adsb.Snap>();
            lock (gate)
                foreach (var s in ships.Values)
                {
                    if (double.IsNaN(s.Lat)) continue;
                    string n = NameOf(s).ToUpperInvariant().Trim(), role = ShipTag(s.Mmsi, n) ?? MineRole(KindOf(s)) ??
                        (MapIcons.IsCg(s.Mmsi, n, s.Type) ? "cg" : s.Type == 55 ? "law" : s.Type == 51 ? "sar" : MapIcons.IsHosp(s.Mmsi, n, s.Type) ? "med" : WsfMmsi.Contains(s.Mmsi) || IsWsf(n, s.Type) ? "wsf" : "");
                    r.Add(new Adsb.Snap { Hex = "S:" + s.Mmsi, Call = NameOf(s), N = s.Mmsi, Role = role, Lat = s.Lat, Lon = s.Lon, Age = (DateTime.UtcNow - s.PosAt).TotalSeconds,
                        Alt = int.MinValue, Spd = s.Sog < 0 ? -1 : (int)Math.Round(s.Sog), Trk = s.Cog < 0 ? -1 : (int)Math.Round(s.Cog), Ship = true, Sail = TypeOf(s) == 36 || s.Status == 8 });
                }
            return r;
        }
        // Your own ship tags (Configuration, or the Highlight button): "MMSI-or-name role" per line.
        // Roles: hl (highlight), cg, law, sar, wsf. Returns null when the ship isn't tagged.
        public static string ShipTag(string mmsi, string name)
        {
            var mine = OwnShipTag(mmsi, name); if (mine != null) return mine;
            name = (name ?? "").ToUpperInvariant().Trim();
            var sv = Links.SharedTag("sh", mmsi) ?? (name.Length > 0 ? Links.SharedTag("sh", name) : null);
            return sv == null ? null : NormRole(sv);
        }
        // The word on your own tag line for this ship (icebreaker, tender, cutter...), for the Coast Guard ship's class.
        public static string ShipClassWord(string mmsi, string name)
        {
            string text = Settings.Get("shRoles"); if (string.IsNullOrEmpty(text)) return null;
            name = (name ?? "").ToUpperInvariant().Trim();
            foreach (var raw in text.Split('\n'))
            {
                bool pv; var l = Links.StripPrivate(raw.Trim(), out pv).Trim(); if (l.Length == 0 || l.StartsWith("#")) continue;
                int sp = l.LastIndexOfAny(new[] { ' ', '\t', ',' }); if (sp < 1) continue;
                string key = l.Substring(0, sp).Trim().TrimEnd(',').ToUpperInvariant();
                if (key == mmsi || (name.Length > 0 && key == name)) return l.Substring(sp + 1).Trim().ToLowerInvariant();
            }
            return null;
        }
        static string OwnShipTag(string mmsi, string name)
        {
            string text = Settings.Get("shRoles"); if (string.IsNullOrEmpty(text)) return null;
            name = (name ?? "").ToUpperInvariant().Trim();
            foreach (var raw in text.Split('\n'))
            {
                bool pv; var l = Links.StripPrivate(raw.Trim(), out pv).Trim(); if (l.Length == 0 || l.StartsWith("#")) continue;
                int sp = l.LastIndexOfAny(new[] { ' ', '\t', ',' }); if (sp < 1) continue;
                string key = l.Substring(0, sp).Trim().TrimEnd(',').ToUpperInvariant(), role = NormRole(l.Substring(sp + 1));
                if (role == null) continue;
                if (key == mmsi || (name.Length > 0 && key == name)) return role;
            }
            return null;
        }
        public static string NormRole(string r)
        {
            r = (r ?? "").Trim().ToLowerInvariant();
            if (r == "highlight" || r == "hi" || r == "hl") return "hl"; if (r == "coastguard" || r == "uscg" || r == "coast" || r == "cg" || r == "cutter" || r == "icebreaker" || r == "tender" || r == "buoytender") return "cg";
            if (r == "police" || r == "law") return "law"; if (r == "fire" || r == "fireboat") return "fire"; if (r == "sar" || r == "rescue") return "sar"; if (r == "medical" || r == "med" || r == "hospital") return "med"; if (r == "ferry" || r == "wsf") return "wsf";
            return null;
        }
        // 3.96.0: the form under Tags and names. A ship goes by its MMSI, or by its name when that's all there is. With both, the name is
        // kept as your name for it, the same as with Name and type.
        static string LineKey(string raw) { bool pv; var l = Links.StripPrivate((raw ?? "").Trim(), out pv).Trim(); if (l.StartsWith("#")) return null; int sp = l.LastIndexOfAny(new[] { ' ', '\t', ',' }); return sp < 1 ? l.ToUpperInvariant() : l.Substring(0, sp).Trim().TrimEnd(',').ToUpperInvariant(); }
        static string TagName(string s) { s = System.Text.RegularExpressions.Regex.Replace(s ?? "", @"[,\s]+", " ").Trim().ToUpperInvariant(); return s.Length > 30 ? s.Substring(0, 30).Trim() : s; }
        public static void UntagShip(string key)
        {
            key = (key ?? "").Trim(); Settings.Set("shRoles", string.Join("\n", (Settings.Get("shRoles") ?? "").Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Trim().Length > 0 && !key.Equals(LineKey(x), StringComparison.OrdinalIgnoreCase) && !key.Equals(x.Trim(), StringComparison.OrdinalIgnoreCase))));
        }
        // 3.98.0: one form for a ship's name, type and tag. Changing one (was) takes the boxes as they are, so an empty one clears; adding keeps what's there.
        public static void TagShip(string mmsi, string name, string word, bool priv, string was, string kind, string when)
        {
            mmsi = (mmsi ?? "").Trim(); name = TagName(name); word = (word ?? "").Trim().ToLowerInvariant(); kind = (kind ?? "").Trim(); was = (was ?? "").Trim(); bool num = mmsi.Length > 0, tag = word.Length > 0, change = was.Length > 0;
            if (num && !System.Text.RegularExpressions.Regex.IsMatch(mmsi, @"^\d{9}$")) throw new Exception("An MMSI is 9 digits.");
            if (!num && name.Length == 0) throw new Exception("Type the ship's MMSI, its name, or both."); if (tag && NormRole(word) == null) throw new Exception("Pick a tag."); if (kind.Length > 0 && !Kinds.ContainsKey(kind)) throw new Exception("Pick a type.");
            if (!num && kind.Length > 0) throw new Exception("A type needs the ship's MMSI."); if (!num && !tag) throw new Exception("Pick a tag, or type the ship's MMSI to give it a name."); if (!tag && name.Length == 0 && kind.Length == 0) throw new Exception("Give the ship a name, a type or a tag.");
            string key = num ? mmsi : name; if (change) UntagShip(was); if (tag || change) UntagShip(key);
            if (tag) { var have = Settings.Get("shRoles") ?? ""; Settings.Set("shRoles", (have.Length > 0 ? have + "\n" : "") + key + " " + word + (priv ? " private" : "")); }
            if (change && was != mmsi && OwnMine(was) != null) { SetMine(was, new Mine()); Told(was); }
            if (!num) return; var m = OwnMine(mmsi); var n = new Mine { Name = name.Length > 0 || change || m == null ? name : m.Name, Kind = kind.Length > 0 || change || m == null ? kind : m.Kind, Private = priv };
            n.NameAlways = when != null ? when == "always" : m == null || m.NameAlways; n.KindAlways = when != null ? when == "always" : m == null || m.KindAlways;
            // The same as a linked station's: nothing of one's own is needed
            var their = m == null ? MineOf(mmsi) : null; if (their != null && !priv && (n.Name.Length == 0 || n.Name == their.Name) && (n.Kind.Length == 0 || n.Kind == their.Kind) && (when == null || (their.NameAlways || their.Name.Length == 0) == (when == "always"))) return;
            if (m == null && n.Name.Length == 0 && n.Kind.Length == 0) return; SetMine(mmsi, n); Told(mmsi);
        }
        static void Told(string mmsi) { Renamed(); Links.TagsSoon(); Events.Publish(new Dictionary<string, object> { { "type", "shMine" }, { "mine", MineInfo(mmsi) } }); }
        // Remove, in the list: the tag, the name and the type
        public static void ForgetShip(string key) { key = (key ?? "").Trim(); UntagShip(key); if (System.Text.RegularExpressions.Regex.IsMatch(key, @"^\d{9}$") && (OwnMine(key) != null || UserName(key).Length > 0)) { SetMine(key, new Mine()); Told(key); } }
        // Undo
        public static void PutBack(string roles, string info, string names) { Settings.Set("shRoles", roles ?? ""); Settings.Set("shInfo", info ?? ""); Settings.Set("shNames", names ?? ""); Renamed(); Links.TagsSoon(); }
        // The list "Your own ship names" is part of the other one now: each name fills in until the ship sends its own, as it did. Where a linked station's name is already
        // the one in use, the old line stays behind it, so nothing of theirs is changed. What the list said is kept in shNamesOld.
        static void MoveNames()
        {
            var text = Settings.Get("shNames") ?? ""; if (text.Trim().Length == 0) return; int n = 0; if (Settings.Get("shNamesOld") == null) Settings.Set("shNamesOld", text);
            foreach (var raw in text.Split('\n'))
            {
                var g = System.Text.RegularExpressions.Regex.Match(raw.Trim(), @"^(\d{9})[\s,;:=-]+(.+)$"); if (!g.Success) continue; string id = g.Groups[1].Value; var m = OwnMine(id); if (m == null && Links.SharedTag("shi", id) != null) continue;
                if (m != null && m.Name.Length > 0) { SetUserName(id, ""); continue; }   // the newer one was the one in use
                SetMine(id, new Mine { Name = g.Groups[2].Value, NameAlways = false, Kind = m == null ? "" : m.Kind, KindAlways = m != null && m.KindAlways, Private = m != null && m.Private }); n++;
            }
            if (n > 0) { Log.Write("Ship names: " + n + " moved into the one list of ships"); Renamed(); Links.TagsSoon(); }
        }
        static void NameIt(string mmsi, string name, bool priv)
        {
            var m = OwnMine(mmsi); if (m != null && m.Name == name) return; if (m == null && MineOf(mmsi) != null && MineOf(mmsi).Name == name) return;
            SetMine(mmsi, new Mine { Name = name, NameAlways = true, Kind = m == null ? "" : m.Kind, KindAlways = m != null && m.KindAlways, Private = m == null ? priv : m.Private });
            Renamed(); Links.TagsSoon(); Events.Publish(new Dictionary<string, object> { { "type", "shMine" }, { "mine", MineInfo(mmsi) } });
        }
        // "338561673 BFD Marine 20 fire" matched no ship, and nothing said so: it's the MMSI, its name and its tag
        static readonly object tidyGate = new object(); static bool tidied; public static void TidyOnce() { lock (tidyGate) { if (tidied) return; tidied = true; try { TidyTags(); } catch (Exception qx) { Noticed.Note(qx); } try { MoveNames(); } catch (Exception qx) { Noticed.Note(qx); } } }
        public static void TidyTags()
        {
            var text = Settings.Get("shRoles") ?? ""; var names = new List<KeyValuePair<string, string>>(); var secret = new HashSet<string>();
            var l = text.Split('\n').Select(x => x.TrimEnd('\r')).Select(x =>
            {
                bool pv; var t = Links.StripPrivate(x.Trim(), out pv).Trim(); var m = System.Text.RegularExpressions.Regex.Match(t, @"^(\d{9})[\s,]+(\S.*?)[\s,]+([^\s,]+)$"); if (!m.Success || NormRole(m.Groups[3].Value) == null) return x;
                string id = m.Groups[1].Value; if (OwnMine(id) == null || OwnMine(id).Name.Length == 0) { names.Add(new KeyValuePair<string, string>(id, TagName(m.Groups[2].Value))); if (pv) secret.Add(id); } return id + " " + m.Groups[3].Value.ToLowerInvariant() + (pv ? " private" : "");
            }).ToList();
            var now = string.Join("\n", l); if (now != text) { Settings.Set("shRoles", now); foreach (var n in names) NameIt(n.Key, n.Value, secret.Contains(n.Key)); }
        }
        public static Dictionary<string, object> TagsSaved() { Links.TagsSoon(); return new Dictionary<string, object> { { "roles", Settings.Get("shRoles") ?? "" }, { "info", Settings.Get("shInfo") ?? "" }, { "names", Settings.Get("shNames") ?? "" }, { "known", KnownNames() } }; }
        // What the ships in the list were last heard to be called
        public static Dictionary<string, object> KnownNames()
        {
            var ids = new HashSet<string>(); foreach (var k in new[] { "shRoles", "shInfo" }) foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(Settings.Get(k) ?? "", @"(?m)^\s*(\d{9})\b")) ids.Add(m.Groups[1].Value);
            foreach (var x in Links.TagList()) if (Convert.ToString(x["kind"]).StartsWith("sh")) ids.Add(Convert.ToString(x["key"]));
            var d = new Dictionary<string, object>(); lock (gate) foreach (var id in ids) { string[] r; Ship s; string n = ships.TryGetValue(id, out s) && s.Name.Length > 0 ? s.Name : Known().TryGetValue(id, out r) ? r[0] : ""; if (n.Length > 0) d[id] = n; } return d;
        }
        // The Highlight button: add or remove one ship's line.
        public static void SetShipTag(string mmsi, string role)
        {
            var lines = (Settings.Get("shRoles") ?? "").Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Trim().Length > 0)
                .Where(x => { var t = x.Trim(); int sp = t.LastIndexOfAny(new[] { ' ', '\t', ',' }); return sp < 1 || t.Substring(0, sp).Trim().TrimEnd(',') != mmsi; }).ToList();
            if (!string.IsNullOrEmpty(role)) lines.Add(mmsi + " " + role);
            Settings.Set("shRoles", string.Join("\n", lines));
        }
        // A Washington State Ferry: "WSF KALEETAN", "M/V KALEETAN" or just "KALEETAN" (passenger type, or type not known yet).
        public static bool IsWsf(string name, int type)
        {
            if (type > 0 && (type < 60 || type >= 70)) return false;
            string n = System.Text.RegularExpressions.Regex.Replace((name ?? "").ToUpperInvariant().Trim(), @"\s+", " ");
            bool tagged = System.Text.RegularExpressions.Regex.IsMatch(n, @"^WSF\b");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"^((WSF|M/?V)\b[ ./-]*)+", "").Trim();
            return Wsf.Contains(n) || (tagged && n.Length > 0);
        }
        // The fleet by MMSI, from WSDOT's VesselWatch (December 2026): known from the first position, whatever the name says.
        public static readonly HashSet<string> WsfMmsi = new HashSet<string> { "366709770", "366772750", "367649320", "366710820", "367480010", "368027230", "367608860",
            "366772780", "366709780", "366772760", "366749710", "366772990", "367712660", "366772960", "366773070", "366773040", "367463060", "366772980", "366759130", "366773090", "367479990" };
        static readonly string[] Wsf = { "CATHLAMET", "CHELAN", "CHETZEMOKA", "CHIMACUM", "ISSAQUAH", "KALEETAN", "KENNEWICK", "KITSAP", "KITTITAS", "PUYALLUP", "SALISH", "SAMISH", "SEALTH", "SPOKANE", "SUQUAMISH", "TACOMA", "TILLIKUM", "TOKITAE", "WALLA WALLA", "WENATCHEE", "YAKIMA" };

        public static void Decode(string payload, int fill)
        {
            if (payload.Length < 2) return;
            var b = new Bits(payload, fill);
            int type = (int)b.U(0, 6);
            string mmsi = b.U(8, 30).ToString("000000000");
            lock (gate)
            {
                if (type >= 1 && type <= 3 && b.Len >= 137)
                {
                    var s = Get(mmsi);
                    s.Status = (int)b.U(38, 4);
                    Pos(s, b.S(61, 28) / 600000.0, b.S(89, 27) / 600000.0);
                    long sog = b.U(50, 10); if (sog != 1023) s.Sog = sog / 10.0;
                    long cog = b.U(116, 12); if (cog < 3600) s.Cog = cog / 10.0;
                    long hd = b.U(128, 9); if (hd < 360) s.Heading = (int)hd;
                    s.Dirty = true;
                }
                else if ((type == 18 || type == 19) && b.Len >= 133)
                {
                    var s = Get(mmsi);
                    Pos(s, b.S(57, 28) / 600000.0, b.S(85, 27) / 600000.0);
                    long sog = b.U(46, 10); if (sog != 1023) s.Sog = sog / 10.0;
                    long cog = b.U(112, 12); if (cog < 3600) s.Cog = cog / 10.0;
                    long hd = b.U(124, 9); if (hd < 360) s.Heading = (int)hd;
                    if (type == 19 && b.Len >= 271) { var n = b.T(143, 20); if (n.Length > 0) s.Name = n; s.Type = (int)b.U(263, 8); if (b.Len >= 289) Dim(s, b.U(271, 9), b.U(280, 9)); }
                    if (type == 19) Remember(s);
                    s.Dirty = true;
                }
                else if (type == 5 && b.Len >= 422)
                {
                    var s = Get(mmsi);
                    var c = b.T(70, 7); if (c.Length > 0) s.Call = c;
                    var n = b.T(112, 20); if (n.Length > 0) s.Name = n;
                    s.Type = (int)b.U(232, 8);
                    s.Dest = b.T(302, 20);
                    Dim(s, b.U(240, 9), b.U(249, 9));
                    Remember(s); s.Dirty = true;
                }
                else if (type == 24 && b.Len >= 160)
                {
                    var s = Get(mmsi);
                    if (b.U(38, 2) == 0) { var n = b.T(40, 20); if (n.Length > 0) s.Name = n; }
                    else { s.Type = (int)b.U(40, 8); var c = b.T(90, 7); if (c.Length > 0) s.Call = c; Dim(s, b.U(132, 9), b.U(141, 9)); }
                    Remember(s); s.Dirty = true;
                }
                else if (type == 21 && b.Len >= 272)
                {
                    Aton a; if (!atons.TryGetValue(mmsi, out a)) atons[mmsi] = a = new Aton { Mmsi = mmsi };
                    a.Seen = DateTime.UtcNow; a.Type = (int)b.U(38, 5);
                    string n = b.T(43, 20); if (b.Len > 272) n += b.T(272, (b.Len - 272) / 6); n = n.Trim();
                    if (n.Length > 0 && n != a.Name) { a.Name = n; a.LlTried = false; }
                    double lon = b.S(164, 28) / 600000.0, lat = b.S(192, 27) / 600000.0;
                    if (Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 && !(lat == 0 && lon == 0)) { if (lat != a.Lat || lon != a.Lon) a.LlTried = false; a.Lat = lat; a.Lon = lon; }
                    a.Off = b.U(259, 1) == 1 && b.U(253, 6) < 60;   // the off-position flag only counts when the time stamp is valid
                    a.Virt = b.U(269, 1) == 1;
                    a.Dirty = true;
                }
                else if (type == 27 && b.Len >= 96)
                {
                    var s = Get(mmsi);
                    s.Status = (int)b.U(40, 4);
                    Pos(s, b.S(44, 18) / 600.0, b.S(62, 17) / 600.0);
                    long sog = b.U(79, 6); if (sog != 63) s.Sog = sog;
                    long cog = b.U(85, 9); if (cog != 511) s.Cog = cog;
                    s.Dirty = true;
                }
            }
        }
        // Overall length in metres = distance from the GPS antenna to the bow plus to the stern (0 means not reported).
        static void Dim(Ship s, long bow, long stern) { if (bow > 0 && stern > 0) s.Length = (int)(bow + stern); }
        static void Pos(Ship s, double lon, double lat)
        {
            if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180 || (lat == 0 && lon == 0)) return;   // 91 / 181 mean "not available"
            s.Lat = lat; s.Lon = lon; s.PosAt = DateTime.UtcNow;
        }

        static void Publish()
        {
            var list = new List<object>(); var gone = new List<object>(); if (Mono.Ms - nowSaved > 60000) SaveNow();
            lock (gate)
            {
                foreach (var s in ships.Values.ToList())
                {
                    if (s.Seen > DateTime.UtcNow.AddSeconds(1)) s.Seen = DateTime.UtcNow;   // the clock was set back
                    if (s.PosAt > DateTime.UtcNow.AddSeconds(1)) s.PosAt = DateTime.UtcNow;
                    if ((DateTime.UtcNow - s.Seen).TotalMinutes > 20) { ships.Remove(s.Mmsi); gone.Add(s.Mmsi); continue; }
                    if (!s.Dirty || double.IsNaN(s.Lat)) continue;
                    s.Dirty = false;
                    History.Sample("sh:" + s.Mmsi, (DateTime.UtcNow - s.PosAt).TotalSeconds < 10 ? Jobs.Now() : Jobs.Epoch(s.PosAt), 30000, new Dictionary<string, object> { { "lat", Math.Round(s.Lat, 5) }, { "lon", Math.Round(s.Lon, 5) }, { "sog", s.Sog < 0 ? (object)null : s.Sog }, { "cog", s.Cog < 0 ? (object)null : s.Cog }, { "hdg", s.Heading < 0 || s.Heading == 511 ? (object)null : s.Heading }, { "name", NameOf(s) } });
                    s.Ev = new Dictionary<string, object> { { "mmsi", s.Mmsi }, { "last", Jobs.Epoch(s.Seen) }, { "name", NameOf(s) }, { "own", NameOf(s).Length > 0 && NameOf(s) != s.Name }, { "aisName", s.Name }, { "aisType", s.Type }, { "mk", KindOf(s) }, { "call", s.Call }, { "dest", s.Dest }, { "type", TypeOf(s) }, { "status", s.Status },
                        { "lat", Math.Round(s.Lat, 5) }, { "lon", Math.Round(s.Lon, 5) }, { "sog", s.Sog < 0 ? (object)null : s.Sog }, { "cog", s.Cog < 0 ? (object)null : s.Cog }, { "hdg", s.Heading < 0 ? (object)null : s.Heading }, { "len", s.Length > 0 ? (object)s.Length : null } };
                    list.Add(s.Ev);
                }
            }
            if (list.Count > 0 || gone.Count > 0) Events.Publish(new Dictionary<string, object> { { "type", "ais" }, { "ships", list }, { "gone", gone }, { "ts", Jobs.Now() } }, true);
            var al = new List<object>(); var ag = new List<object>(); var match = new List<Aton>();
            lock (gate)
            {
                SaveKnown();
                foreach (var a in atons.Values.ToList())
                {
                    if (a.Seen > DateTime.UtcNow.AddSeconds(1)) a.Seen = DateTime.UtcNow;
                    if ((DateTime.UtcNow - a.Seen).TotalMinutes > 60) { atons.Remove(a.Mmsi); ag.Add(a.Mmsi); continue; }
                    if (!a.Dirty || double.IsNaN(a.Lat)) continue;
                    if (!a.LlTried) match.Add(a);
                }
            }
            foreach (var a in match) { a.Ll = LightList.Match(a.Lat, a.Lon, a.Name); a.LlTried = true; }
            lock (gate)
                foreach (var a in atons.Values.Where(x => x.Dirty && !double.IsNaN(x.Lat)))
                {
                    a.Dirty = false;
                    a.Ev = new Dictionary<string, object> { { "mmsi", a.Mmsi }, { "last", Jobs.Epoch(a.Seen) }, { "name", a.Name }, { "atype", a.Type }, { "lat", Math.Round(a.Lat, 6) }, { "lon", Math.Round(a.Lon, 6) }, { "virt", a.Virt }, { "off", a.Off }, { "ll", a.Ll } };
                    al.Add(a.Ev);
                }
            if (al.Count > 0 || ag.Count > 0) Events.Publish(new Dictionary<string, object> { { "type", "aton" }, { "atons", al }, { "gone", ag }, { "ts", Jobs.Now() } }, true);
        }

        public static List<Dictionary<string, object>> DecodeFile(string path)
        {
            foreach (var l in File.ReadAllLines(path)) Line(l);
            lock (gate) return ships.Values.Select(s => new Dictionary<string, object> { { "mmsi", s.Mmsi }, { "name", NameOf(s) }, { "call", s.Call }, { "type", s.Type }, { "status", s.Status }, { "lat", Math.Round(s.Lat, 6) }, { "lon", Math.Round(s.Lon, 6) }, { "sog", s.Sog }, { "cog", s.Cog }, { "hdg", s.Heading }, { "dest", s.Dest }, { "len", s.Length } }).ToList();
        }
    }
}
