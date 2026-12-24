// CommsUnit. Where the station is: GPS, addresses, airports, sunrise and sunset.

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
    // ---------------------------------------------------------------- GPS: Windows location or an NMEA receiver on a COM port
    static class Gps
    {
        public static Dictionary<string, object> Read(string source, int baud)
        {
            if (string.IsNullOrEmpty(source) || source == "windows") return Windows();
            if (Devices.Fake && source.StartsWith("file:")) return ParseFile(source.Substring(5));
            return Nmea(source, baud);
        }

        static Dictionary<string, object> Fix(double lat, double lon, string src, Dictionary<string, object> extra)
        {
            var d = new Dictionary<string, object> { { "lat", lat }, { "lon", lon }, { "source", src } };
            if (extra != null) foreach (var kv in extra) d[kv.Key] = kv.Value;
            return d;
        }

        // Windows location (built-in GPS, or Windows' Wi-Fi and network positioning).
        // System.Device is loaded by name so this builds without it; it is part of .NET Framework on Windows.
        static Dictionary<string, object> Windows()
        {
            if (Devices.Fake) return Fix(47.56501, -122.62402, "Windows location", new Dictionary<string, object> { { "accuracy", 18.0 } });
            if (!Program.IsWindows) throw new Exception("Windows location is only available on Windows.");
            Assembly asm;
            try { asm = Assembly.Load("System.Device, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089"); }
            catch { throw new Exception("Windows location isn't available on this computer."); }
            var wType = asm.GetType("System.Device.Location.GeoCoordinateWatcher");
            var accType = asm.GetType("System.Device.Location.GeoPositionAccuracy");
            object watcher = Activator.CreateInstance(wType, Enum.Parse(accType, "High"));
            try
            {
                wType.GetMethod("TryStart", new[] { typeof(bool), typeof(TimeSpan) }).Invoke(watcher, new object[] { false, TimeSpan.FromSeconds(10) });
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (DateTime.UtcNow < deadline)
                {
                    string perm = Convert.ToString(wType.GetProperty("Permission").GetValue(watcher, null));
                    string status = Convert.ToString(wType.GetProperty("Status").GetValue(watcher, null));
                    if (perm == "Denied" || status == "Disabled")
                        throw new Exception("Windows location is turned off for desktop apps. In Windows Settings, open Privacy & security > Location, turn on Location services and \"Let desktop apps access your location\", then try again.");
                    object pos = wType.GetProperty("Position").GetValue(watcher, null);
                    object loc = pos == null ? null : pos.GetType().GetProperty("Location").GetValue(pos, null);
                    if (loc != null && !(bool)loc.GetType().GetProperty("IsUnknown").GetValue(loc, null))
                    {
                        double lat = (double)loc.GetType().GetProperty("Latitude").GetValue(loc, null);
                        double lon = (double)loc.GetType().GetProperty("Longitude").GetValue(loc, null);
                        double acc = (double)loc.GetType().GetProperty("HorizontalAccuracy").GetValue(loc, null);
                        double alt = (double)loc.GetType().GetProperty("Altitude").GetValue(loc, null);
                        var extra = new Dictionary<string, object>();
                        if (!double.IsNaN(acc)) extra["accuracy"] = Math.Round(acc);
                        if (!double.IsNaN(alt)) extra["alt"] = Math.Round(alt);
                        return Fix(lat, lon, "Windows location", extra);
                    }
                    Thread.Sleep(500);
                }
                throw new Exception("Windows didn't report a position within 20 seconds. If this computer has no GPS, Windows uses nearby Wi-Fi networks, which needs Wi-Fi turned on.");
            }
            catch (TargetInvocationException ex) { throw new Exception("Windows location failed: " + (ex.InnerException ?? ex).Message); }
            finally { try { wType.GetMethod("Stop").Invoke(watcher, null); ((IDisposable)watcher).Dispose(); } catch (Exception qx) { Noticed.Note(qx); } }
        }

        // A GPS that sends NMEA sentences on a serial or USB COM port. Tries the common speeds when baud is 0.
        static Dictionary<string, object> Nmea(string port, int baud)
        {
            var bauds = baud > 0 ? new[] { baud } : new[] { 4800, 9600, 38400, 115200 };
            bool sawNmea = false; int sats = -1; string lastErr = null;
            foreach (int b in bauds)
            {
                System.IO.Ports.SerialPort sp = null;
                try
                {
                    sp = new System.IO.Ports.SerialPort(port, b) { ReadTimeout = 1500, NewLine = "\n" };
                    try { sp.Open(); }
                    catch (UnauthorizedAccessException) { throw new Exception(port + " is in use by another program. If the TNC is reading this GPS, stop the TNC first, or close other GPS software."); }
                    catch (IOException ex) { throw new Exception("Couldn't open " + port + ": " + ex.Message); }
                    try { sp.DtrEnable = true; } catch (Exception qx) { Noticed.Note(qx); }
                    var deadline = DateTime.UtcNow.AddSeconds(b == bauds[0] && bauds.Length > 1 ? 3 : (bauds.Length > 1 ? 2.5 : 8));
                    while (DateTime.UtcNow < deadline)
                    {
                        string line;
                        try { line = sp.ReadLine().Trim(); } catch (TimeoutException) { continue; }
                        if (!line.StartsWith("$") || line.Length < 10 || !ChecksumOk(line)) continue;
                        if (!sawNmea) { sawNmea = true; deadline = DateTime.UtcNow.AddSeconds(8); }   // found the right speed: wait for a fix
                        var fix = Parse(line, ref sats);
                        if (fix != null) { fix["source"] = "GPS on " + port; fix["baud"] = b; return fix; }
                    }
                    if (sawNmea) break;
                }
                catch (Exception ex) when (ex.Message.Contains(port)) { throw; }
                catch (Exception ex) { lastErr = ex.Message; }
                finally { if (sp != null) { try { sp.Close(); } catch (Exception qx) { Noticed.Note(qx); } } }
            }
            if (sawNmea) throw new Exception("The GPS on " + port + " is talking but doesn't have a position fix yet" + (sats >= 0 ? " (" + sats + " satellites)" : "") + ". Give it a clear view of the sky and try again in a minute.");
            throw new Exception("No GPS data on " + port + (baud > 0 ? " at " + baud + " baud" : " at 4800, 9600, 38400 or 115200 baud") + ". Check that this is the GPS's port." + (lastErr != null ? " (" + lastErr + ")" : ""));
        }

        // One NMEA sentence: returns a position for a GGA with a fix or an RMC marked valid, else null.
        public static Dictionary<string, object> Parse(string line, ref int sats)
        {
            string[] f = line.Split(new[] { '*' })[0].Split(new[] { ',' });
            string type = f[0].Length >= 6 ? f[0].Substring(3) : "";
            double la, lo;
            if (type == "GGA" && f.Length > 9)
            {
                int.TryParse(f[7], out sats);
                int q; int.TryParse(f[6], out q);
                if (q > 0 && Coord(f[2], f[3], out la) && Coord(f[4], f[5], out lo))
                {
                    var d = Fix(la, lo, "GPS", new Dictionary<string, object> { { "sats", sats } });
                    double alt; if (double.TryParse(f[9], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out alt)) d["alt"] = Math.Round(alt);
                    return d;
                }
            }
            else if (type == "RMC" && f.Length > 6 && f[2] == "A" && Coord(f[3], f[4], out la) && Coord(f[5], f[6], out lo))
            {
                var d = Fix(la, lo, "GPS", new Dictionary<string, object> { { "sats", sats } }); double sp, cr; var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (f.Length > 7 && double.TryParse(f[7], System.Globalization.NumberStyles.Float, inv, out sp)) { d["spd"] = sp; d["crs"] = f.Length > 8 && double.TryParse(f[8], System.Globalization.NumberStyles.Float, inv, out cr) ? cr : 0.0; }
                return d;
            }
            return null;
        }

        // Test hook (simulated devices only): run the parser over sentences in a text file.
        public static Dictionary<string, object> ParseFile(string path)
        {
            int sats = -1; bool saw = false;
            foreach (var raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (!line.StartsWith("$") || line.Length < 10 || !ChecksumOk(line)) continue;
                saw = true;
                var fix = Parse(line, ref sats);
                if (fix != null) { fix["source"] = "GPS file"; return fix; }
            }
            throw new Exception(saw ? "The GPS is talking but doesn't have a position fix yet (" + sats + " satellites)." : "No GPS data.");
        }

        public static bool ChecksumOk(string line)
        {
            int star = line.IndexOf('*');
            if (star < 0) return true;
            if (star + 3 > line.Length) return false;
            int sum = 0;
            for (int i = 1; i < star; i++) sum ^= line[i];
            int want;
            return int.TryParse(line.Substring(star + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out want) && want == sum;
        }

        // NMEA ddmm.mmmm / dddmm.mmmm plus hemisphere to decimal degrees.
        static bool Coord(string v, string hemi, out double deg)
        {
            deg = 0;
            double raw;
            if (string.IsNullOrEmpty(v) || !double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out raw)) return false;
            double d = Math.Floor(raw / 100), m = raw - d * 100;
            deg = d + m / 60.0;
            if (hemi == "S" || hemi == "W") deg = -deg;
            return true;
        }
    }

    // ---------------------------------------------------------------- Airports near the station that report weather (METAR), for the
    // WXBOT airport-weather button (3.22): from aviationweather.gov's station list, kept in airports.json so it works offline.
    static class Airports
    {
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "airports.json"); } }
        public static double Km(double a1, double o1, double a2, double o2) { double r = Math.PI / 180, dA = (a2 - a1) * r, dO = (o2 - o1) * r; double h = Math.Sin(dA / 2) * Math.Sin(dA / 2) + Math.Cos(a1 * r) * Math.Cos(a2 * r) * Math.Sin(dO / 2) * Math.Sin(dO / 2); return 6371 * 2 * Math.Atan2(Math.Sqrt(h), Math.Sqrt(1 - h)); }
        static readonly object gate = new object();
        public static List<Dictionary<string, object>> Near(double lat, double lon)
        {
            lock (gate)
            {
                string key = Math.Round(lat, 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + Math.Round(lon, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                Dictionary<string, object> cache = null;
                try { cache = Program.Json.DeserializeObject(File.ReadAllText(FilePath)) as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); }
                if (cache != null && Convert.ToString(cache.ContainsKey("key") ? cache["key"] : "") == key && cache.ContainsKey("list"))
                    return ((object[])cache["list"]).Cast<Dictionary<string, object>>().ToList();
                var list = new List<Dictionary<string, object>>();
                for (double span = 0.8; span <= 3.2 && list.Count < 6; span *= 2)
                {
                    string url = string.Format(System.Globalization.CultureInfo.InvariantCulture, "https://aviationweather.gov/api/data/stationinfo?bbox={0:0.###},{1:0.###},{2:0.###},{3:0.###}&format=json", lat - span, lon - span * 1.5, lat + span, lon + span * 1.5);
                    var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = Tiles.UserAgent; rq.Timeout = 15000; rq.ReadWriteTimeout = 15000; rq.Accept = "application/json";
                    string json; using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream())) json = sr.ReadToEnd();
                    var arr = Program.Json.DeserializeObject(json) as object[]; if (arr == null) break;
                    list = arr.OfType<Dictionary<string, object>>()
                        .Where(x => { object t; return x.TryGetValue("siteType", out t) && t is object[] && ((object[])t).Any(v => Convert.ToString(v) == "METAR") && x.ContainsKey("icaoId") && Convert.ToString(x["icaoId"]).Length == 4; })
                        .Select(x => { double la = Convert.ToDouble(x["lat"]), lo = Convert.ToDouble(x["lon"]); return new Dictionary<string, object> { { "id", Convert.ToString(x["icaoId"]) }, { "name", Convert.ToString(x.ContainsKey("site") ? x["site"] : "") }, { "km", Math.Round(Airports.Km(lat, lon, la, lo), 1) } }; })
                        .OrderBy(x => (double)x["km"]).Take(12).ToList();
                }
                try { File.WriteAllText(FilePath, Program.Json.Serialize(new Dictionary<string, object> { { "key", key }, { "list", list } })); } catch (Exception qx) { Noticed.Note(qx); }
                return list;
            }
        }
    }

    // The GPS for tracker beacons, kept open while CommsUnit sends them (Dire Wolf doesn't read it then).
    static class GpsReader
    {
        public static volatile Dictionary<string, object> Fix; public static string Error, Port; static int baud; static Thread th; static volatile bool stop;
        static DateTime fixAt;
        public static void Want(string port, int b)
        {
            if (port == Port && b == baud) { if (Fix != null && (DateTime.UtcNow - fixAt).TotalMinutes > 2) Fix = null; return; }
            stop = true; if (th != null) th.Join(3000); Port = port; baud = b; Fix = null; Error = null;
            if (port == null) return;
            stop = false; th = new Thread(Run) { IsBackground = true, Name = "gps" }; th.Start();
        }
        static void Run()
        {
            string port = Port; int sats = -1;
            while (!stop)
            {
                try
                {
                    if (Devices.Fake && port.StartsWith("file:"))
                    {
                        foreach (var l in File.ReadAllLines(port.Substring(5))) { if (stop) return; var f = Gps.Parse(l.Trim(), ref sats); if (f != null && f.ContainsKey("spd")) { Fix = f; fixAt = DateTime.UtcNow; } Thread.Sleep(200); }
                        Thread.Sleep(1000); continue;
                    }
                    using (var sp = new System.IO.Ports.SerialPort(port, baud) { ReadTimeout = 2000, NewLine = "\n" })
                    {
                        sp.Open(); try { sp.DtrEnable = true; } catch (Exception qx) { Noticed.Note(qx); } Error = null;
                        while (!stop)
                        {
                            string l; try { l = sp.ReadLine().Trim(); } catch (TimeoutException) { continue; }
                            if (!l.StartsWith("$") || !Gps.ChecksumOk(l)) continue;
                            var f = Gps.Parse(l, ref sats); if (f != null && f.ContainsKey("spd")) { Fix = f; fixAt = DateTime.UtcNow; }
                        }
                    }
                }
                catch (Exception ex) { Error = "GPS on " + port + ": " + ex.Message; Fix = null; for (int i = 0; i < 20 && !stop; i++) Thread.Sleep(500); }
            }
        }
    }

    // ---------------------------------------------------------------- Address search (3.10)
    // Address points kept on this computer and searched offline: county files from OpenAddresses (each user's own free
    // key), files the operator adds, and copies from the services host. Online lookups (OpenStreetMap's Nominatim) only
    // when asked, one at a time, cached, following its usage policy.
    static class Addr
    {
        static readonly object gate = new object();
        static string Dir { get { return Path.Combine(Program.AppDataDir, "addresses"); } }
        static string IndexPath { get { return Path.Combine(Dir, "index.json"); } }
        public static string FileOf(string id) { return Path.Combine(Dir, id + ".tsv"); }
        const string OaHost = "https://batch.openaddresses.io";
        static string OaBase { get { var v = Settings.Get("oaBase"); return string.IsNullOrEmpty(v) ? OaHost : v.TrimEnd('/'); } }
        public static string State = "", Detail = "";
        class Rec { public double Lat, Lon; public string A, City, Zip, T; public string Src; }
        static List<Rec> recs; static List<Dictionary<string, object>> idx;
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null; }
        static long L(Dictionary<string, object> d, string k) { long v; long.TryParse(S(d, k) ?? "", out v); return v; }
        static List<Dictionary<string, object>> Index()
        {
            if (idx != null) return idx; idx = new List<Dictionary<string, object>>();
            try { if (File.Exists(IndexPath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(IndexPath)) as object[]; if (a != null) idx = a.OfType<Dictionary<string, object>>().ToList(); } } catch (Exception qx) { Noticed.Note(qx); }
            return idx;
        }
        static void SaveIndex() { try { Directory.CreateDirectory(Dir); File.WriteAllText(IndexPath, Program.Json.Serialize(idx)); } catch (Exception e) { Log.Write("Addresses: couldn't save the list: " + e.Message); } }
        public static List<Dictionary<string, object>> Sources() { lock (gate) return Index().Select(x => new Dictionary<string, object>(x)).ToList(); }
        public static Dictionary<string, object> SourceMeta(string id) { lock (gate) { var e = Index().FirstOrDefault(x => S(x, "id") == id); return e == null ? null : new Dictionary<string, object>(e); } }

        // ---- the words of an address, one spelling each, so "Avenue" finds "AVE"
        static readonly Dictionary<string, string> Abbr = new Dictionary<string, string> {
            {"STREET","ST"},{"AVENUE","AVE"},{"AV","AVE"},{"ROAD","RD"},{"DRIVE","DR"},{"LANE","LN"},{"COURT","CT"},{"PLACE","PL"},{"BOULEVARD","BLVD"},{"HIGHWAY","HWY"},{"PARKWAY","PKWY"},{"CIRCLE","CIR"},
            {"TERRACE","TER"},{"TRAIL","TRL"},{"POINT","PT"},{"NORTH","N"},{"SOUTH","S"},{"EAST","E"},{"WEST","W"},{"NORTHEAST","NE"},{"NORTHWEST","NW"},{"SOUTHEAST","SE"},{"SOUTHWEST","SW"},
            {"APARTMENT","APT"},{"SUITE","STE"},{"MOUNT","MT"},{"FIRST","1ST"},{"SECOND","2ND"},{"THIRD","3RD"},{"FOURTH","4TH"},{"FIFTH","5TH"},{"SIXTH","6TH"},{"SEVENTH","7TH"},{"EIGHTH","8TH"},{"NINTH","9TH"},{"TENTH","10TH"},
            {"SQUARE","SQ"},{"EXPRESSWAY","EXPY"},{"FREEWAY","FWY"},{"CROSSING","XING"},{"HEIGHTS","HTS"},{"JUNCTION","JCT"},{"LOOP","LOOP"},{"WAY","WAY"},{"KEY","KY"},{"CANYON","CYN"},{"CREEK","CRK"},{"LAKE","LK"},{"VIEW","VW"}};
        static readonly HashSet<string> Dirs = new HashSet<string> { "N", "S", "E", "W", "NE", "NW", "SE", "SW" };
        static List<string> Norm(string s)
        {
            var l = new List<string>();
            foreach (var w in System.Text.RegularExpressions.Regex.Split((s ?? "").ToUpperInvariant(), @"[\s,.#]+")) { if (w.Length == 0) continue; string a; l.Add(Abbr.TryGetValue(w, out a) ? a : w); }
            return l;
        }
        static List<Rec> Recs()
        {
            if (recs != null) return recs;
            var all = new List<Rec>();
            foreach (var e in Sources())
            {
                string id = S(e, "id"), f = FileOf(id); if (!File.Exists(f)) continue;
                try
                {
                    foreach (var line in File.ReadLines(f))
                    {
                        var p = line.Split('\t'); if (p.Length < 3) continue; double la, lo;
                        if (!double.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out la) || !double.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lo)) continue;
                        var r = new Rec { Lat = la, Lon = lo, A = p[2], City = p.Length > 3 ? p[3] : "", Zip = p.Length > 4 ? p[4] : "", Src = id };
                        r.T = " " + string.Join(" ", Norm(r.A + " " + r.City + " " + r.Zip)) + " ";
                        all.Add(r);
                    }
                }
                catch (Exception ex) { Log.Write("Addresses: couldn't read " + id + ": " + ex.Message); }
            }
            lock (gate) recs = all;
            return all;
        }
        static void Reload() { lock (gate) recs = null; ThreadPool.QueueUserWorkItem(_ => { try { Recs(); } catch (Exception qx) { Noticed.Note(qx); } }); Events.Publish(new Dictionary<string, object> { { "type", "addr" } }); }
        public static void Init() { ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(8000); try { Recs(); } catch (Exception qx) { Noticed.Note(qx); } }); new Timer(_ => { try { AutoUpdate(); } catch (Exception qx) { Noticed.Note(qx); } }, null, 120000, 6 * 3600000); }

        // Every word typed has to start a word of the address (a house number has to match exactly), except directions
        // (N, NE...), which match when they're there and are ignored when the file doesn't have them.
        public static Dictionary<string, object> Search(string q, int max)
        {
            var words = Norm(q); var list = Recs(); var hits = new List<Tuple<double, Rec>>();
            var sw = System.Diagnostics.Stopwatch.StartNew(); int found = 0;
            if (words.Count > 0)
                foreach (var r in list)
                {
                    bool ok = true; double score = 0;
                    foreach (var w in words)
                    {
                        bool num = w.All(char.IsDigit) && w.Length > 0;
                        bool m = num ? r.T.Contains(" " + w + " ") : r.T.Contains(" " + w);
                        if (m) { if (r.T.Contains(" " + w + " ")) score += 1; continue; }
                        if (Dirs.Contains(w)) { score -= 0.2; continue; }
                        ok = false; break;
                    }
                    if (!ok) continue;
                    found++; if (hits.Count < 4000) hits.Add(Tuple.Create(score - r.T.Length * 0.002, r));
                }
            var pos = Station.Pos(); double plat = pos != null ? Convert.ToDouble(pos["lat"]) : double.NaN, plon = pos != null ? Convert.ToDouble(pos["lon"]) : double.NaN;
            var top = hits.OrderByDescending(h => h.Item1).ThenBy(h => double.IsNaN(plat) ? 0 : Math.Abs(h.Item2.Lat - plat) + Math.Abs(h.Item2.Lon - plon)).Take(max)
                .Select(h => new Dictionary<string, object> { { "a", h.Item2.A }, { "city", h.Item2.City }, { "zip", h.Item2.Zip }, { "lat", h.Item2.Lat }, { "lon", h.Item2.Lon }, { "src", h.Item2.Src } }).ToList();
            return new Dictionary<string, object> { { "results", top }, { "found", found }, { "ms", sw.ElapsedMilliseconds }, { "total", list.Count }, { "loading", recs == null } };
        }

        // ---- sources the operator adds: the page reads the file and sends rows "lat lon address city zip"
        public static Dictionary<string, object> Import(string name, string rows, string license)
        {
            name = (name ?? "").Trim(); if (name.Length == 0) name = "My addresses";
            var lines = (rows ?? "").Split('\n').Where(l => l.Split('\t').Length >= 3).ToList();
            if (lines.Count == 0) throw new Exception("No addresses with a position in that file.");
            string id = "my-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Directory.CreateDirectory(Dir); File.WriteAllText(FileOf(id), string.Join("\n", lines));
            var bb = Bbox(lines);
            Record(new Dictionary<string, object> { { "id", id }, { "name", name }, { "kind", "file" }, { "count", lines.Count }, { "updated", Jobs.Now() }, { "added", Jobs.Now() }, { "license", license ?? "" }, { "bbox", bb } });
            Log.Write("Addresses: added " + name + " (" + lines.Count + " addresses)");
            return SourceMeta(id);
        }
        static object Bbox(IEnumerable<string> lines)
        {
            double a = 90, b = 180, c = -90, d = -180; var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var l in lines) { var p = l.Split('\t'); double la, lo; if (p.Length < 2 || !double.TryParse(p[0], System.Globalization.NumberStyles.Float, ci, out la) || !double.TryParse(p[1], System.Globalization.NumberStyles.Float, ci, out lo)) continue; a = Math.Min(a, la); c = Math.Max(c, la); b = Math.Min(b, lo); d = Math.Max(d, lo); }
            return new object[] { Math.Round(b, 4), Math.Round(a, 4), Math.Round(d, 4), Math.Round(c, 4) };
        }
        static void Record(Dictionary<string, object> e) { lock (gate) { Index().RemoveAll(x => S(x, "id") == S(e, "id")); Index().Add(e); SaveIndex(); } Reload(); }
        public static void Remove(string id)
        {
            lock (gate) { Index().RemoveAll(x => S(x, "id") == id); SaveIndex(); }
            try { if (File.Exists(FileOf(id))) File.Delete(FileOf(id)); } catch (Exception qx) { Noticed.Note(qx); }
            var ig = (Settings.Get("addrIgnore") ?? "").Split(',').Where(x => x.Length > 0).ToList(); if (!ig.Contains(id)) { ig.Add(id); Settings.Set("addrIgnore", string.Join(",", ig)); }   // not copied back from the host
            Reload();
        }
        public static bool Ignored(string id) { return (Settings.Get("addrIgnore") ?? "").Split(',').Contains(id); }

        // ---- OpenAddresses: the list of sources (anyone can read it), and downloads (with the operator's free key)
        static List<Dictionary<string, object>> oaList; static DateTime oaListAt;
        static readonly Dictionary<string, double[]> bboxes = new Dictionary<string, double[]>();
        static byte[] Get(string url, bool auth, int timeout)
        {
            Net.Guard(); ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = "CommsUnit/" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + " (github.com/WA7JH/commsunit)"; rq.Timeout = timeout; rq.ReadWriteTimeout = timeout;
            if (rq.RequestUri.IsLoopback) rq.Proxy = null;
            if (auth) { var k = (Settings.Get("oaToken") ?? "").Trim(); if (k.Length == 0) throw new Exception("Paste your OpenAddresses key first."); rq.Headers["Authorization"] = "Bearer " + k; }
            try { using (var rs = (HttpWebResponse)rq.GetResponse()) using (var ms = new MemoryStream()) { rs.GetResponseStream().CopyTo(ms); return ms.ToArray(); } }
            catch (WebException wex) { var hr = wex.Response as HttpWebResponse; if (hr != null && (hr.StatusCode == HttpStatusCode.Unauthorized || hr.StatusCode == HttpStatusCode.Forbidden)) throw new Exception("OpenAddresses didn't accept the key. Check it on batch.openaddresses.io (Profile, Tokens)."); throw; }
        }
        static List<Dictionary<string, object>> OaList()
        {
            lock (gate) if (oaList != null && (DateTime.UtcNow - oaListAt).TotalHours < 12) return oaList;
            var a = Program.Json.DeserializeObject(Encoding.UTF8.GetString(Get(OaBase + "/api/data?layer=addresses", false, 60000))) as object[];
            var l = (a ?? new object[0]).OfType<Dictionary<string, object>>().Where(x => (S(x, "source") ?? "").StartsWith("us/") && S(x, "layer") == "addresses").ToList();
            lock (gate) { oaList = l; oaListAt = DateTime.UtcNow; }
            return l;
        }
        static double[] BboxOf(string map)
        {
            if (string.IsNullOrEmpty(map)) return null;
            lock (bboxes) { double[] b; if (bboxes.TryGetValue(map, out b)) return b; }
            var cache = Path.Combine(Dir, "coverage.json"); Dictionary<string, object> c = null;
            try { if (File.Exists(cache)) c = Program.Json.DeserializeObject(File.ReadAllText(cache)) as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); }
            c = c ?? new Dictionary<string, object>();
            double[] r = null;
            if (c.ContainsKey(map)) r = (c[map] as object[] ?? new object[0]).Select(Convert.ToDouble).ToArray();
            else
            {
                try
                {
                    var m = Program.Json.DeserializeObject(Encoding.UTF8.GetString(Get(OaBase + "/api/map/" + map, false, 20000))) as Dictionary<string, object>;
                    var bb = m != null && m.ContainsKey("bbox") ? m["bbox"] as object[] : null; if (bb != null && bb.Length == 4) r = bb.Select(Convert.ToDouble).ToArray();
                }
                catch (Exception qx) { Noticed.Note(qx); }
                if (r != null) { c[map] = r; try { Directory.CreateDirectory(Dir); File.WriteAllText(cache, Program.Json.Serialize(c)); } catch (Exception qx) { Noticed.Note(qx); } }
            }
            if (r != null) lock (bboxes) bboxes[map] = r;
            return r;
        }
        // The state's sources, with which ones cover (or neighbor, within ~40 km) this station: those are suggested.
        public static Dictionary<string, object> Available(string state)
        {
            state = (state ?? "").Trim().ToLowerInvariant(); if (!System.Text.RegularExpressions.Regex.IsMatch(state, "^[a-z]{2}$")) throw new Exception("Choose a state.");
            var list = OaList().Where(x => S(x, "source").StartsWith("us/" + state + "/")).ToList();
            var pos = Station.Pos(); double la = pos != null ? Convert.ToDouble(pos["lat"]) : double.NaN, lo = pos != null ? Convert.ToDouble(pos["lon"]) : double.NaN;
            var have = Sources().Where(x => S(x, "kind") == "oa").ToDictionary(x => S(x, "source"), x => x);
            var outL = new List<Dictionary<string, object>>();
            System.Threading.Tasks.Parallel.ForEach(list, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, x => { BboxOf(S(x, "map")); });
            foreach (var x in list.OrderBy(x => S(x, "name") == "state" ? 2 : S(x, "name") == "county" ? 0 : 1).ThenBy(x => S(x, "source")))
            {
                var bb = BboxOf(S(x, "map")); double km = double.NaN;
                if (bb != null && !double.IsNaN(la)) { double dy = la < bb[1] ? bb[1] - la : la > bb[3] ? la - bb[3] : 0, dx = lo < bb[0] ? bb[0] - lo : lo > bb[2] ? lo - bb[2] : 0; km = Math.Sqrt(Math.Pow(dy * 111, 2) + Math.Pow(dx * 111 * Math.Cos(la * Math.PI / 180), 2)); }
                Dictionary<string, object> h; have.TryGetValue(S(x, "source"), out h);
                outL.Add(new Dictionary<string, object> { { "source", S(x, "source") }, { "kind", S(x, "name") }, { "label", Label(S(x, "source"), S(x, "name")) }, { "count", L(x, "count") }, { "size", L(x, "size") }, { "updated", S(x, "updated") }, { "job", L(x, "job") },
                    { "km", double.IsNaN(km) ? null : (object)Math.Round(km) }, { "suggested", S(x, "name") == "county" && !double.IsNaN(km) && km <= 40 }, { "have", h != null }, { "haveJob", h != null ? L(h, "job") : 0 } });
            }
            return new Dictionary<string, object> { { "sources", outL }, { "state", state } };
        }
        static string Label(string source, string kind)
        {
            var p = source.Split('/'); string n = p.Length > 2 ? p[2] : source; n = n.Replace("city_of_", "").Replace("_county", "").Replace('_', ' ');
            n = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n);
            return kind == "county" ? n + " County" : kind == "state" ? "Whole state (" + p[1].ToUpperInvariant() + ")" : kind == "city" ? "City of " + n : n;
        }
        static readonly HashSet<string> busy = new HashSet<string>();
        public static void Download(IEnumerable<string> sources)
        {
            if (string.IsNullOrEmpty(Settings.Get("oaToken"))) throw new Exception("Paste your OpenAddresses key first.");
            var want = sources.Where(s => !string.IsNullOrEmpty(s)).ToList(); if (want.Count == 0) throw new Exception("Tick at least one area.");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (var s in want)
                {
                    lock (busy) { if (busy.Contains(s)) continue; busy.Add(s); }
                    try { Fetch(s); } catch (Exception ex) { Log.Write("Addresses: couldn't download " + s + ": " + ex.Message); Events.Publish(new Dictionary<string, object> { { "type", "addr" }, { "error", "Couldn't download " + s + ": " + ex.Message } }); }
                    finally { lock (busy) busy.Remove(s); State = ""; Detail = ""; Events.Publish(new Dictionary<string, object> { { "type", "addr" } }); }
                }
            });
        }
        static void Fetch(string source)
        {
            var x = OaList().FirstOrDefault(e => S(e, "source") == source); if (x == null) throw new Exception("OpenAddresses no longer lists it");
            string label = Label(source, S(x, "name")); State = "downloading"; Detail = label; Events.Publish(new Dictionary<string, object> { { "type", "addr" } });
            var gz = Get(OaBase + "/api/job/" + L(x, "job") + "/output/source.geojson.gz", true, 300000);
            Detail = label + ": indexing"; Events.Publish(new Dictionary<string, object> { { "type", "addr" } });
            var sb = new StringBuilder(); int n = 0; var ci = System.Globalization.CultureInfo.InvariantCulture; var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            using (var z = new System.IO.Compression.GZipStream(new MemoryStream(gz), System.IO.Compression.CompressionMode.Decompress)) using (var rd = new StreamReader(z, Encoding.UTF8))
            {
                string line;
                while ((line = rd.ReadLine()) != null)
                {
                    line = line.Trim().TrimEnd(','); if (!line.StartsWith("{") || line.Contains("\"FeatureCollection\"")) continue;
                    Dictionary<string, object> f; try { f = ser.DeserializeObject(line) as Dictionary<string, object>; } catch { continue; }
                    var g = f != null && f.ContainsKey("geometry") ? f["geometry"] as Dictionary<string, object> : null; var c = g != null && g.ContainsKey("coordinates") ? g["coordinates"] as object[] : null;
                    while (c != null && c.Length > 0 && c[0] is object[]) c = (object[])c[0];
                    var p = f != null && f.ContainsKey("properties") ? f["properties"] as Dictionary<string, object> : null; if (c == null || c.Length < 2 || p == null) continue;
                    string num = S(p, "number") ?? "", st = S(p, "street") ?? "", unit = S(p, "unit") ?? "";
                    string a = (num + " " + st + (unit.Length > 0 ? " #" + unit : "")).Trim(); if (a.Length == 0) continue;
                    sb.Append(Convert.ToDouble(c[1]).ToString("0.######", ci)).Append('\t').Append(Convert.ToDouble(c[0]).ToString("0.######", ci)).Append('\t').Append(Clean(a)).Append('\t').Append(Clean(S(p, "city") ?? "")).Append('\t').Append(Clean(S(p, "postcode") ?? "")).Append('\n'); n++;
                }
            }
            if (n == 0) throw new Exception("the file had no addresses");
            string id = "oa-" + source.Replace("/", "-"); Directory.CreateDirectory(Dir);
            File.WriteAllText(FileOf(id) + ".tmp", sb.ToString()); if (File.Exists(FileOf(id))) File.Delete(FileOf(id)); File.Move(FileOf(id) + ".tmp", FileOf(id));
            string lic = "";
            try
            {
                var def = Program.Json.DeserializeObject(Encoding.UTF8.GetString(Get("https://raw.githubusercontent.com/openaddresses/openaddresses/master/sources/" + source + ".json", false, 20000))) as Dictionary<string, object>;
                var layers = def != null && def.ContainsKey("layers") ? def["layers"] as Dictionary<string, object> : null; var al = layers != null && layers.ContainsKey("addresses") ? (layers["addresses"] as object[] ?? new object[0]).OfType<Dictionary<string, object>>().FirstOrDefault() : null;
                var li = al != null && al.ContainsKey("license") ? al["license"] : null;
                if (li is string) lic = (string)li; else if (li is Dictionary<string, object>) { var ld = (Dictionary<string, object>)li; lic = string.Join(" · ", new[] { S(ld, "text"), S(ld, "attribution"), S(ld, "url") }.Where(v => !string.IsNullOrEmpty(v))); }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            Record(new Dictionary<string, object> { { "id", id }, { "name", label }, { "kind", "oa" }, { "source", source }, { "job", L(x, "job") }, { "count", n }, { "updated", Jobs.Now() }, { "oaUpdated", S(x, "updated") ?? "" }, { "added", Jobs.Now() },
                { "license", lic.Length > 0 ? lic : "See the source on github.com/openaddresses/openaddresses" }, { "bbox", Bbox(sb.ToString().Split('\n')) } });
            Log.Write("Addresses: saved " + label + " from OpenAddresses (" + n + " addresses, " + (gz.Length / 1048576.0).ToString("0.0") + " MB)");
        }
        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim(); }
        // Monthly: a newer OpenAddresses run for any county saved here is downloaded again.
        static void AutoUpdate()
        {
            if (Net.OfflineMode || string.IsNullOrEmpty(Settings.Get("oaToken"))) return;
            long last; long.TryParse(Settings.Get("addrChecked") ?? "0", out last); if (Jobs.Now() - last < 30L * 86400000) return;
            var mine = Sources().Where(x => S(x, "kind") == "oa").ToList(); if (mine.Count == 0) return;
            List<Dictionary<string, object>> list; try { list = OaList(); } catch { return; }
            Settings.Set("addrChecked", Jobs.Now().ToString());
            var newer = mine.Where(m => { var x = list.FirstOrDefault(e => S(e, "source") == S(m, "source")); return x != null && L(x, "job") != L(m, "job"); }).Select(m => S(m, "source")).ToList();
            if (newer.Count > 0) { Log.Write("Addresses: newer OpenAddresses files for " + string.Join(", ", newer)); Download(newer); }
        }
        // A copy that came over the links from the services host.
        public static void Adopt(string id, Dictionary<string, object> meta)
        {
            if (meta == null) return; var m = new Dictionary<string, object>(meta); m["id"] = id; m["fromHost"] = true;
            Record(m);
        }

        // ---- online lookups (Nominatim), when the operator asks: one at a time, at most one a second, remembered
        static readonly object nomGate = new object(); static DateTime nomLast = DateTime.MinValue;
        static readonly Dictionary<string, Dictionary<string, object>> nomCache = new Dictionary<string, Dictionary<string, object>>();
        public static Dictionary<string, object> Online(string q)
        {
            q = (q ?? "").Trim(); if (q.Length < 3) throw new Exception("Type more of the address.");
            if (Net.OfflineMode) throw new Exception("You're working offline.");
            string key = q.ToUpperInvariant(); lock (nomCache) { Dictionary<string, object> c; if (nomCache.TryGetValue(key, out c)) return c; }
            var pos = Station.Pos(); string vb = "";
            if (pos != null) { double la = Convert.ToDouble(pos["lat"]), lo = Convert.ToDouble(pos["lon"]); vb = "&viewbox=" + (lo - 1.5).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," + (la + 1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," + (lo + 1.5).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," + (la - 1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }
            string b = Settings.Get("nominatimBase"); if (string.IsNullOrEmpty(b)) b = "https://nominatim.openstreetmap.org";
            string url = b.TrimEnd('/') + "/search?format=jsonv2&addressdetails=1&limit=8&countrycodes=us&q=" + Uri.EscapeDataString(q) + vb;
            byte[] data;
            lock (nomGate)
            {
                var wait = 1100 - (DateTime.UtcNow - nomLast).TotalMilliseconds; if (wait > 0) Thread.Sleep((int)wait);
                try
                {
                    if (!Net.Online && Links.CanRelayNet) data = Links.NetGet(url, "application/json");
                    else { try { data = Get(url, false, 15000); } catch { if (!Links.CanRelayNet) throw; data = Links.NetGet(url, "application/json"); } }
                }
                finally { nomLast = DateTime.UtcNow; }
            }
            var arr = Program.Json.DeserializeObject(Encoding.UTF8.GetString(data)) as object[] ?? new object[0];
            var res = arr.OfType<Dictionary<string, object>>().Select(x =>
            {
                var ad = x.ContainsKey("address") ? x["address"] as Dictionary<string, object> : null;
                string a = ad != null ? ((S(ad, "house_number") ?? "") + " " + (S(ad, "road") ?? "")).Trim() : ""; if (a.Length == 0) a = (S(x, "display_name") ?? "").Split(',')[0];
                string city = ad != null ? S(ad, "city") ?? S(ad, "town") ?? S(ad, "village") ?? S(ad, "hamlet") ?? S(ad, "county") ?? "" : "";
                return new Dictionary<string, object> { { "a", a.ToUpperInvariant() }, { "city", city.ToUpperInvariant() }, { "zip", ad != null ? S(ad, "postcode") ?? "" : "" }, { "lat", Convert.ToDouble(S(x, "lat"), System.Globalization.CultureInfo.InvariantCulture) }, { "lon", Convert.ToDouble(S(x, "lon"), System.Globalization.CultureInfo.InvariantCulture) }, { "src", "online" }, { "full", S(x, "display_name") ?? "" } };
            }).ToList();
            var r = new Dictionary<string, object> { { "results", res }, { "found", res.Count }, { "online", true } };
            lock (nomCache) { nomCache[key] = r; if (nomCache.Count > 500) nomCache.Remove(nomCache.Keys.First()); }
            return r;
        }
        public static Dictionary<string, object> Status()
        {
            List<string> b; lock (busy) b = busy.ToList();
            return new Dictionary<string, object> { { "sources", Sources() }, { "total", recs == null ? -1 : recs.Count }, { "hasKey", !string.IsNullOrEmpty(Settings.Get("oaToken")) }, { "busy", b }, { "state", State }, { "detail", Detail }, { "position", Station.Pos() != null } };
        }
    }

    // Night at a place: the sun more than 0.833 degrees below the horizon (the same rule as the page's isNight).
    static class Sun
    {
        public static bool IsNight(double lat, double lon, DateTime utc)
        {
            double d = (utc - new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)).TotalDays, rad = Math.PI / 180;
            double g = (357.529 + 0.98560028 * d) % 360, q = (280.459 + 0.98564736 * d) % 360;
            double L = q + 1.915 * Math.Sin(g * rad) + 0.020 * Math.Sin(2 * g * rad), e = 23.439 - 0.00000036 * d;
            double ra = Math.Atan2(Math.Cos(e * rad) * Math.Sin(L * rad), Math.Cos(L * rad)) / rad, dec = Math.Asin(Math.Sin(e * rad) * Math.Sin(L * rad)) / rad;
            double gmst = (18.697374558 + 24.06570982441908 * d) % 24, ha = (gmst * 15 + lon - ra) * rad;
            double alt = Math.Asin(Math.Sin(lat * rad) * Math.Sin(dec * rad) + Math.Cos(lat * rad) * Math.Cos(dec * rad) * Math.Cos(ha)) / rad;
            return alt < -0.833;
        }
    }
}
