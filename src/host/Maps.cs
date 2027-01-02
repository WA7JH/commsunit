// CommsUnit. Map tiles, map packs, the shared map, icons, geofences and history.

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
    // ---------------------------------------------------------------- Coast Guard Light List (aids to navigation with their light characteristics)
    // Downloaded as GeoJSON by Coast Guard district (only the districts near your station), refreshed weekly when
    // online, and kept compact in lightlist.json for offline use.
    static class LightList
    {
        static readonly object gate = new object();
        public class Aid { public string Name, Char, Color, Llnr, Type, Struct; public double Lat, Lon, Range, Height; }
        static List<Aid> aids; public static DateTime Fetched; public static string State = "none", Detail = "", Districts = "";
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "lightlist.json"); } }
        static string Base { get { var v = Settings.Get("lightListBase"); return string.IsNullOrEmpty(v) ? "https://navcen.uscg.gov/sites/default/files/msi/" : v; } }
        static readonly Dictionary<string, int> Parts = new Dictionary<string, int> { { "01", 10 }, { "05", 9 }, { "07", 15 }, { "08", 10 }, { "09", 5 }, { "11", 2 }, { "13", 3 }, { "14", 1 }, { "17", 2 } };
        // Which districts cover a position (rough boxes; neighbours included near the edges).
        public static string SavedDistricts() { Load(); return Districts ?? ""; }
        public static string WantDistricts() { var pos = Station.Pos(); return pos == null ? "" : string.Join(",", DistrictsFor(Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]))); }
        public static void Reload() { lock (gate) { aids = null; } Load(); }
        static List<string> DistrictsFor(double lat, double lon)
        {
            var o = Settings.Get("lightListDistricts"); if (!string.IsNullOrEmpty(o)) return o.Split(',').Select(x => x.Trim().PadLeft(2, '0')).Where(Parts.ContainsKey).ToList();
            var d = new List<string>();
            if (lat > 51 && lon < -129) d.Add("17");
            else if (lat < 30 && lon < -150) d.Add("14");
            else if (lon < -116 && lat >= 41.5) d.Add("13");
            else if (lon < -114 && lat < 42.5) d.Add("11");
            else if (lon < -104 && lat >= 40) d.Add("13");
            else if (lat > 40.5 && lon > -93 && lon < -75 && lat < 49.5 && !(lon > -80 && lat < 42)) d.Add("09");
            else if (lon > -82 && lat >= 40.5) d.Add("01");
            else if (lon > -82 && lat >= 33.5) d.Add("05");
            else if (lon > -87.6 && lat < 33.5) d.Add("07");
            else d.Add("08");
            if (d[0] == "13" && lat < 42.5) d.Add("11"); if (d[0] == "11" && lat > 41) d.Add("13");
            return d;
        }
        static string S(Dictionary<string, object> p, string k) { object v; return p != null && p.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).Trim() : ""; }
        static double D(Dictionary<string, object> p, string k) { double v; return double.TryParse(S(p, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0; }
        static List<Aid> Load()
        {
            if (aids != null) return aids;
            aids = new List<Aid>();
            try
            {
                if (File.Exists(FilePath))
                {
                    var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    var d = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(FilePath));
                    Districts = S(d, "districts"); DateTime.TryParse(S(d, "fetched"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out Fetched);
                    foreach (var o in (d["aids"] as System.Collections.ArrayList ?? new System.Collections.ArrayList()).OfType<Dictionary<string, object>>())
                        aids.Add(new Aid { Name = S(o, "n"), Char = S(o, "c"), Color = S(o, "col"), Llnr = S(o, "l"), Type = S(o, "t"), Struct = S(o, "s"), Lat = D(o, "la"), Lon = D(o, "lo"), Range = D(o, "r"), Height = D(o, "h") });
                    State = "ready"; Detail = aids.Count + " aids";
                }
            }
            catch (Exception ex) { Log.Write("Light List: couldn't read the saved copy: " + ex.Message); }
            return aids;
        }
        public static void Init()
        {
            ThreadPool.QueueUserWorkItem(_ => { lock (gate) Load(); MaybeRefresh(); });
            new Timer(_ => MaybeRefresh(), null, 3600000, 3600000);
        }
        static int busy;
        static void MaybeRefresh()
        {
            var pos = Station.Pos(); if (pos == null) return;
            var want = DistrictsFor(Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]));
            string key = string.Join(",", want);
            if (key == Districts && (DateTime.UtcNow - Fetched).TotalDays < 7) return;
            Refresh(want);
        }
        public static void Refresh(List<string> want = null)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                if (want == null) { var pos = Station.Pos(); if (pos == null) { Detail = "Set your station's position first"; return; } want = DistrictsFor(Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"])); }
                State = "downloading"; Detail = "District " + string.Join(", ", want);
                var list = new List<Aid>();
                var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
                foreach (var d in want)
                    for (int i = 1; i <= Parts[d]; i++)
                    {
                        string url = Base + "lightListD" + d + "_" + i + ".geojson", text;
                        if (url.StartsWith("file:")) text = File.ReadAllText(new Uri(url).LocalPath);
                        else
                        {
                            Net.Guard();
                            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                            var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = Tiles.UserAgent; rq.Timeout = 60000; rq.ReadWriteTimeout = 60000;
                            rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; if (rq.RequestUri.IsLoopback) rq.Proxy = null;
                            using (var rs = (HttpWebResponse)rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) text = rd.ReadToEnd();
                        }
                        var fc = ser.DeserializeObject(text) as Dictionary<string, object>;
                        foreach (var f in ((fc != null && fc.ContainsKey("features") ? fc["features"] as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>())
                        {
                            var p = f.ContainsKey("properties") ? f["properties"] as Dictionary<string, object> : null; if (p == null) continue;
                            if (S(p, "INACTIVE").ToUpperInvariant() == "TRUE" || S(p, "INACTIVE") == "1" || S(p, "INACTIVE").ToUpperInvariant() == "Y") continue;
                            double la = D(p, "DECIMAL_LATITUDE"), lo = D(p, "DECIMAL_LONGITUDE");
                            if (la == 0 && lo == 0) { var g = f.ContainsKey("geometry") ? f["geometry"] as Dictionary<string, object> : null; var c = g != null && g.ContainsKey("coordinates") ? g["coordinates"] as object[] : null; if (c != null && c.Length >= 2) { lo = Convert.ToDouble(c[0]); la = Convert.ToDouble(c[1]); } }
                            if (la == 0 && lo == 0) continue;
                            list.Add(new Aid { Name = S(p, "NAME"), Char = S(p, "LIGHT_CHAR"), Color = S(p, "COLOR"), Llnr = S(p, "LIGHT_LIST_NUMBER"), Type = S(p, "AID_TYPE"), Struct = S(p, "STRUCTURE_REMARK"), Lat = la, Lon = lo, Range = D(p, "LIGHT_NOM_RANGE"), Height = D(p, "LIGHT_FOCAL_PLANE") });
                        }
                    }
                Net.Ok("lightlist");
                lock (gate) { aids = list; Fetched = DateTime.UtcNow; Districts = string.Join(",", want); }
                try
                {
                    var ser2 = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    File.WriteAllText(FilePath + ".tmp", ser2.Serialize(new Dictionary<string, object> { { "districts", Districts }, { "fetched", Fetched.ToString("o") },
                        { "aids", list.Select(a => new Dictionary<string, object> { { "n", a.Name }, { "c", a.Char }, { "col", a.Color }, { "l", a.Llnr }, { "t", a.Type }, { "s", a.Struct }, { "la", Math.Round(a.Lat, 6) }, { "lo", Math.Round(a.Lon, 6) }, { "r", a.Range }, { "h", a.Height } }).ToList() } }));
                    if (File.Exists(FilePath)) File.Delete(FilePath); File.Move(FilePath + ".tmp", FilePath);
                }
                catch (Exception ex) { Log.Write("Light List: couldn't save: " + ex.Message); }
                State = "ready"; Detail = list.Count + " aids"; Log.Write("Light List: " + list.Count + " aids from district " + Districts);
                Events.Publish(new Dictionary<string, object> { { "type", "lightList" }, { "count", list.Count }, { "ts", Jobs.Now() } });
            }
            catch (Exception ex) { Net.Fail("lightlist", ex.Message); lock (gate) State = aids != null && aids.Count > 0 ? "ready" : "error"; Detail = "Download failed: " + ex.Message; Log.Write("Light List download failed: " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }
        static Dictionary<string, object> J(Aid a) { return new Dictionary<string, object> { { "name", a.Name }, { "char", a.Char }, { "color", a.Color }, { "llnr", a.Llnr }, { "type", a.Type }, { "struct", a.Struct }, { "lat", a.Lat }, { "lon", a.Lon }, { "range", a.Range }, { "height", a.Height } }; }
        public static Dictionary<string, object> InBox(double s, double w, double n, double e, bool lightedOnly)
        {
            List<Aid> l; lock (gate) l = Load();
            var r = l.Where(a => a.Lat >= s && a.Lat <= n && a.Lon >= w && a.Lon <= e && (!lightedOnly || a.Char.Length > 0)).Take(900).Select(a => (object)J(a)).ToList();
            return new Dictionary<string, object> { { "aids", r }, { "state", State }, { "detail", Detail }, { "fetched", Fetched == DateTime.MinValue ? (object)null : Jobs.Epoch(Fetched) }, { "districts", Districts } };
        }
        // The Light List entry for an AIS aid: nearest within 120 m, or within 1 km whose name shares the aid's number/words.
        public static Dictionary<string, object> Match(double lat, double lon, string name)
        {
            List<Aid> l; lock (gate) l = Load(); if (l.Count == 0) return null;
            Func<Aid, double> dist = a => { double dy = (a.Lat - lat) * 111320, dx = (a.Lon - lon) * 111320 * Math.Cos(lat * Math.PI / 180); return Math.Sqrt(dx * dx + dy * dy); };
            var near = l.Where(a => Math.Abs(a.Lat - lat) < 0.01 && Math.Abs(a.Lon - lon) < 0.015).Select(a => new { a, d = dist(a) }).Where(x => x.d < 1000).OrderBy(x => x.d).ToList();
            if (near.Count == 0) return null;
            if (near[0].d < 120) return J(near[0].a);
            var words = new HashSet<string>(System.Text.RegularExpressions.Regex.Split((name ?? "").ToUpperInvariant(), @"[^A-Z0-9]+").Where(w => w.Length > 0 && w != "LT" && w != "LIGHTED" && w != "BUOY" && w != "LIGHT"));
            var byName = near.FirstOrDefault(x => System.Text.RegularExpressions.Regex.Split(x.a.Name.ToUpperInvariant(), @"[^A-Z0-9]+").Count(w => words.Contains(w)) >= 2);
            return byName != null ? J(byName.a) : null;
        }
        public static int Count { get { lock (gate) return Load().Count; } }
    }

    // ---------------------------------------------------------------- OpenStreetMap tiles, cached on disk
    // Follows the OSM tile usage policy: only tiles the user is looking at are fetched (no prefetching),
    // each is kept at least 7 days, then revalidated with If-None-Match / If-Modified-Since, and requests
    // carry an app-specific User-Agent. If the internet is down, the saved copy is used however old.
    static class Tiles
    {
        static string Dir { get { return Path.Combine(Program.AppDataDir, "tiles"); } }
        static string FileOf(int z, long x, long y) { return Path.Combine(Dir, z.ToString(), x.ToString(), y + ".png"); }
        public static bool Saved(int z, long x, long y) { return File.Exists(FileOf(z, x, y)); }
        static readonly System.Text.RegularExpressions.Regex Rx = new System.Text.RegularExpressions.Regex(@"^/tile/(\d{1,2})/(\d{1,7})/(\d{1,7})\.png$");
        static readonly TimeSpan MinAge = TimeSpan.FromDays(7);
        static int prunedOnce;
        public static string UserAgent { get { return "CommsUnit/" + Assembly.GetExecutingAssembly().GetName().Version.ToString(2) + " (amateur radio APRS map; Windows app)"; } }

        // A tile's PNG for CommsUnit's own use (the simulation's land and water check): saved, or fetched like the map would.
        public static byte[] Get(int z, long x, long y)
        {
            using (var ms = new MemoryStream())
            {
                Serve("/tile/" + z + "/" + x + "/" + y + ".png", ms);
                var all = ms.ToArray(); if (all.Length < 16 || Encoding.ASCII.GetString(all, 0, 12) != "HTTP/1.1 200") return null;
                for (int i = 0; i + 3 < all.Length; i++) if (all[i] == 13 && all[i + 1] == 10 && all[i + 2] == 13 && all[i + 3] == 10) { var b = new byte[all.Length - i - 4]; Array.Copy(all, i + 4, b, 0, b.Length); return b; }
                return null;
            }
        }
        // 3.41.4: .NET allows only 2 connections to a host unless told otherwise, so a map, a shared screen and a Roku asking
        // for dozens of tiles at once queued until their 15 second timeout and came back blank. Six at a time (what a
        // browser uses), and one fetch per tile however many screens ask for it.
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> inFlight = new System.Collections.Concurrent.ConcurrentDictionary<string, object>();
        static int limitSet;
        public static void Serve(string path, Stream s, bool fresh = false)
        {
            if (Interlocked.Exchange(ref limitSet, 1) == 0) { if (ServicePointManager.DefaultConnectionLimit < 6) ServicePointManager.DefaultConnectionLimit = 6; }
            var gate = inFlight.GetOrAdd(path, _ => new object());
            lock (gate) ServeOne(path, s, fresh);
            object rm; inFlight.TryRemove(path, out rm);
        }
        static void ServeOne(string path, Stream s, bool fresh)
        {
            var m = Rx.Match(path);
            int z = m.Success ? int.Parse(m.Groups[1].Value) : -1;
            if (!m.Success || z > 19) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no such tile")); return; }
            long x = long.Parse(m.Groups[2].Value), y = long.Parse(m.Groups[3].Value);
            if (x >= (1L << z) || y >= (1L << z)) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no such tile")); return; }
            if (Interlocked.Exchange(ref prunedOnce, 1) == 0) ThreadPool.QueueUserWorkItem(_ => Prune());

            // 3.52.0: a map pack, always or where there's nothing else to show
            Func<bool> fromPack = () => { string type; var d = MapPack.Tile(z, x, y, out type); if (d == null) return false; HttpServer.Send(s, 200, type, d); return true; };
            if (MapPack.Always && fromPack()) return;

            string file = FileOf(z, x, y), meta = file + ".meta";
            byte[] cached = null; string etag = null, lastMod = null; DateTime fetched = DateTime.MinValue; TimeSpan maxAge = TimeSpan.Zero;
            try
            {
                if (File.Exists(file)) cached = File.ReadAllBytes(file);
                if (File.Exists(meta))
                    foreach (var l in File.ReadAllLines(meta))
                    {
                        int i = l.IndexOf('='); if (i < 0) continue;
                        string k = l.Substring(0, i), v = l.Substring(i + 1);
                        if (k == "etag") etag = v; else if (k == "lastmod") lastMod = v;
                        else if (k == "fetched") DateTime.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out fetched);
                        else if (k == "maxage") { long sec; if (long.TryParse(v, out sec)) maxAge = TimeSpan.FromSeconds(sec); }
                    }
            }
            catch { cached = null; }

            TimeSpan keep = maxAge > MinAge ? maxAge : MinAge;
            if (cached != null && DateTime.UtcNow - fetched < keep && !fresh) { HttpServer.Send(s, 200, "image/png", cached); return; }
            if (Net.OfflineMode) { if (cached != null) HttpServer.Send(s, 200, "image/png", cached); else if (fromPack()) return; else HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("working offline")); return; }
            string osm = (string.IsNullOrEmpty(Settings.Get("tileBase")) ? "https://tile.openstreetmap.org/" : Settings.Get("tileBase")) + z + "/" + x + "/" + y + ".png";
            // No internet here: the services host fetches it (an hour's freshness is enough over the links).
            bool triedHost = false;
            Func<bool> viaHost = () =>
            {
                if (triedHost || !Links.CanRelayNet) return false; triedHost = true;
                try
                {
                    var d = Links.NetGet(osm, "image/png");
                    try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file + ".tmp", d); if (File.Exists(file)) File.Delete(file); File.Move(file + ".tmp", file); WriteMeta(meta, null, null, 3600); } catch (Exception qx) { Noticed.Note(qx); }
                    HttpServer.Send(s, 200, "image/png", d); return true;
                }
                catch { return false; }
            };
            if (!Net.Online && Links.CanRelayNet) { if (cached != null && DateTime.UtcNow - fetched < TimeSpan.FromHours(1)) { HttpServer.Send(s, 200, "image/png", cached); return; } if (viaHost()) return; if (cached != null) { HttpServer.Send(s, 200, "image/png", cached); return; } }
            if (!Net.Online && cached == null && fromPack()) return;

            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                var req = (HttpWebRequest)WebRequest.Create(osm);
                req.UserAgent = UserAgent; req.Timeout = 20000; req.ReadWriteTimeout = 20000;
                if (cached != null && etag != null) req.Headers[HttpRequestHeader.IfNoneMatch] = etag;
                if (cached != null && lastMod != null) req.Headers[HttpRequestHeader.IfModifiedSince] = lastMod;
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException wex) { resp = wex.Response as HttpWebResponse; if (resp == null) throw; }
                using (resp)
                {
                    long ma = 0;
                    var cc = resp.Headers["Cache-Control"] ?? "";
                    var mm = System.Text.RegularExpressions.Regex.Match(cc, @"max-age=(\d+)"); if (mm.Success) long.TryParse(mm.Groups[1].Value, out ma);
                    Net.Ok("tiles");
                    if (resp.StatusCode == HttpStatusCode.NotModified && cached != null)
                    {
                        WriteMeta(meta, etag, lastMod, ma);
                        HttpServer.Send(s, 200, "image/png", cached); return;
                    }
                    if (resp.StatusCode != HttpStatusCode.OK) throw new WebException("HTTP " + (int)resp.StatusCode);
                    byte[] data; using (var ms = new MemoryStream()) { resp.GetResponseStream().CopyTo(ms); data = ms.ToArray(); }
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        File.WriteAllBytes(file + ".tmp", data);
                        if (File.Exists(file)) File.Delete(file);
                        File.Move(file + ".tmp", file);
                        WriteMeta(meta, resp.Headers["ETag"], resp.Headers["Last-Modified"], ma);
                    }
                    catch (Exception qx) { Noticed.Note(qx); }
                    HttpServer.Send(s, 200, "image/png", data);
                }
            }
            catch (Exception ex)
            {
                Net.Fail("tiles", ex.Message);
                if (cached == null && viaHost()) return;
                if (cached != null) { HttpServer.Send(s, 200, "image/png", cached); return; }   // offline: an old copy beats a blank square
                if (fromPack()) return;
                HttpServer.Send(s, 502, "text/plain", Encoding.ASCII.GetBytes("tile unavailable: " + ex.Message));
            }
        }

        static void WriteMeta(string meta, string etag, string lastMod, long maxAge)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("fetched=").Append(DateTime.UtcNow.ToString("o")).Append('\n');
                if (!string.IsNullOrEmpty(etag)) sb.Append("etag=").Append(etag).Append('\n');
                if (!string.IsNullOrEmpty(lastMod)) sb.Append("lastmod=").Append(lastMod).Append('\n');
                if (maxAge > 0) sb.Append("maxage=").Append(maxAge).Append('\n');
                File.WriteAllText(meta, sb.ToString());
            }
            catch (Exception qx) { Noticed.Note(qx); }
        }

        // Tiles nobody has looked at for 90 days are removed.
        static void Prune()
        {
            try
            {
                if (!Directory.Exists(Dir)) return;
                int n = 0;
                foreach (var f in Directory.GetFiles(Dir, "*.png", SearchOption.AllDirectories))
                    if (DateTime.UtcNow - File.GetLastAccessTimeUtc(f) > TimeSpan.FromDays(90) && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromDays(90))
                    { try { File.Delete(f); File.Delete(f + ".meta"); n++; } catch (Exception qx) { Noticed.Note(qx); } }
                if (n > 0) Log.Write("Map cache: removed " + n + " tiles not used in 90 days");
            }
            catch (Exception qx) { Noticed.Note(qx); }
        }
    }

    // ---------------------------------------------------------------- Map packs (3.52.0): a whole area's map in one file, for working without internet
    // Two kinds of file:
    //   .mbtiles  ready-made pictures (PNG, JPEG or WebP), read with Windows' own SQLite (winsqlite3.dll, Windows 10 and later);
    //   .pmtiles  ready-made pictures, or a vector map with Protomaps' layers, which is drawn here in OpenStreetMap's colors.
    // The file is read where it is, never changed. The main map, the shared map, the screen saver and the Roku all get their
    // tiles through Tiles, so they all have it.
    static class MapPack
    {
        public const string Folder = "mappack";   // in the data folder: where a go-kit carries its pack
        static readonly object gate = new object(), drawGate = new object();
        class Slot { public Pack P; public string Err = ""; public long At; }
        static readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>(StringComparer.OrdinalIgnoreCase);

        public abstract class Pack : IDisposable
        {
            public int MinZ, MaxZ = 14; public string Kind = "", Name = "", Credit = ""; public double[] Bounds;   // west, south, east, north
            public bool Vector { get { return Kind == "vector"; } }
            public abstract byte[] Read(int z, long x, long y);   // null: not in the pack
            public abstract void Dispose();
        }

        public static bool Always { get { return Settings.Get("mapPackMode") == "always" && Paths().Count > 0; } }
        // 3.94.0: every map here, used together as one: the file chosen by hand, the ones from My maps, and in a go-kit the ones it carries
        public static List<string> Paths()
        {
            var l = new List<string>(); string own = FilePath; if (own != null) l.Add(own); l.AddRange(MyMaps.Files().Where(f => !Program.Portable || File.Exists(f)));
            if (Program.Portable) try { var d = Path.Combine(Program.AppDataDir, Folder); if (Directory.Exists(d)) l.AddRange(Directory.GetFiles(d).Where(IsPack)); } catch (Exception qx) { Noticed.Note(qx); }
            return l.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        // The file chosen, or in a go-kit the one in its data folder (the path chosen on the other PC doesn't exist here).
        public static string FilePath
        {
            get
            {
                string p = Settings.Get("mapPack"); if (!string.IsNullOrEmpty(p) && (!Program.Portable || File.Exists(p))) return p;
                if (Program.Portable) try { var d = Path.Combine(Program.AppDataDir, Folder); if (Directory.Exists(d)) return Directory.GetFiles(d).FirstOrDefault(IsPack); } catch (Exception qx) { Noticed.Note(qx); }
                return null;
            }
        }
        static bool IsPack(string f) { return f.EndsWith(".pmtiles", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".mbtiles", StringComparison.OrdinalIgnoreCase); }

        public static Pack Open(string path)
        {
            if (!File.Exists(path)) throw new Exception("The map pack isn't there: " + path);
            var head = new byte[16]; using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) f.Read(head, 0, 16);
            string h = Encoding.ASCII.GetString(head);
            if (h.StartsWith("PMTiles")) return new PmFile(path);
            if (h.StartsWith("SQLite format 3")) return new MbFile(path);
            throw new Exception("That isn't a map pack. CommsUnit reads .mbtiles and .pmtiles files.");
        }
        // Opens one, and keeps it open. null while it can't be read: a USB drive that's out is looked at again now and then.
        static Pack Of(string p)
        {
            lock (gate)
            {
                Slot s; if (!slots.TryGetValue(p, out s)) slots[p] = s = new Slot(); if (s.P != null) return s.P; if (s.At > 0 && Mono.Ms - s.At < 30000) return null; s.At = Math.Max(1, Mono.Ms);
                try { s.P = Open(p); s.Err = ""; Log.Write("Map pack: " + p + " (" + s.P.Kind + ", zoom " + s.P.MinZ + " to " + s.P.MaxZ + ")"); }
                catch (Exception ex) { if (s.Err != ex.Message) Log.Write("Map pack: " + ex.Message); s.Err = ex.Message; }
                return s.P;
            }
        }
        // Closes them all: one was added, replaced or removed
        public static void LetGo() { lock (gate) { lock (cache) { cache.Clear(); order.Clear(); } foreach (var s in slots.Values) if (s.P != null) try { s.P.Dispose(); } catch (Exception qx) { Noticed.Note(qx); } slots.Clear(); } }

        public static void Set(string path, string mode)
        {
            if (path != null)
            {
                path = path.Trim().Trim('"');
                if (path != "") { if (!Path.IsPathRooted(path)) throw new Exception("Type the file's full path, like D:\\Maps\\kitsap.pmtiles."); using (Open(path)) { } }   // says what's wrong before anything is saved
                Settings.Set("mapPack", path); LetGo();
                Log.Write(path == "" ? "Map pack: removed" : "Map pack: " + path);
            }
            if (mode != null) Settings.Set("mapPackMode", mode == "always" ? "always" : "");
            Events.Publish(new Dictionary<string, object> { { "type", "mappack" }, { "ts", Jobs.Now() } });
        }
        public static Dictionary<string, object> Status()
        {
            string fp = FilePath; var p = fp == null ? null : Of(fp); string err = ""; if (fp != null) lock (gate) { Slot s; if (slots.TryGetValue(fp, out s)) err = s.Err; } var d = new Dictionary<string, object> { { "path", fp ?? "" }, { "mode", Settings.Get("mapPackMode") == "always" ? "always" : "" }, { "ok", p != null }, { "error", err } };
            if (p != null)
            {
                d["kind"] = p.Kind; d["name"] = p.Name; d["credit"] = p.Credit; d["minZoom"] = p.MinZ; d["maxZoom"] = p.MaxZ; d["bounds"] = p.Bounds;
                try { d["mb"] = Math.Round(new FileInfo(FilePath).Length / 1048576.0, 1); } catch (Exception qx) { Noticed.Note(qx); }
            }
            return d;
        }

        public static string TypeOf(byte[] b)
        {
            if (b != null && b.Length > 12)
            {
                if (b[0] == 0x89 && b[1] == 'P') return "image/png"; if (b[0] == 0xFF && b[1] == 0xD8) return "image/jpeg";
                if (b[0] == 'R' && b[1] == 'I' && b[8] == 'W' && b[9] == 'E') return "image/webp";
            }
            return null;
        }
        // One map tile as a picture, or null when the pack doesn't have that place.
        static readonly Dictionary<string, byte[]> cache = new Dictionary<string, byte[]>(); static readonly Queue<string> order = new Queue<string>();
        public static byte[] Tile(int z, long x, long y, out string type)
        {
            type = "image/png";
            foreach (var f in Paths())
                try
                {
                    var p = Of(f); if (p == null) continue;
                    var b = TileOf(p, z, x, y); if (b == null) continue; type = TypeOf(b) ?? type; return b;
                }
                catch (ObjectDisposedException) { return null; }   // changed while this was being drawn
                catch (Exception ex)
                {
                    Log.Write("Map pack: tile " + z + "/" + x + "/" + y + ": " + ex.Message);
                    if (ex is IOException) lock (gate) { Slot s; if (slots.TryGetValue(f, out s)) { if (s.P != null) try { s.P.Dispose(); } catch (Exception qx) { Noticed.Note(qx); } s.P = null; s.At = Mono.Ms; s.Err = ex.Message; } }   // the drive went away
                }
            return null;
        }
        static byte[] TileOf(Pack p, int z, long x, long y)
        {
            if (p.Vector && z > 0 ? !Covers(p, z - 1, x >> 1, y >> 1) : !Covers(p, z, x, y)) return null;   // vector tiles are drawn four at a time
            if (!p.Vector)
            {
                if (z < p.MinZ) return null;
                if (z <= p.MaxZ) return p.Read(z, x, y);
                // closer than the pack goes: enlarge part of its closest picture
                int up = z - p.MaxZ; if (up > 5) return null; var src = p.Read(p.MaxZ, x >> up, y >> up); var t = TypeOf(src); if (t == null || t == "image/webp") return null;
                using (var im = new System.Drawing.Bitmap(new MemoryStream(src))) using (var bmp = new System.Drawing.Bitmap(256, 256)) using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    float w = im.Width / (float)(1 << up), h = im.Height / (float)(1 << up); long mask = (1L << up) - 1;
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    g.DrawImage(im, new System.Drawing.RectangleF(0, 0, 256, 256), new System.Drawing.RectangleF((x & mask) * w, (y & mask) * h, w, h), System.Drawing.GraphicsUnit.Pixel);
                    return Png(bmp);
                }
            }
            string key = p.GetHashCode() + ":" + z + "/" + x + "/" + y; byte[] got;
            lock (cache) if (cache.TryGetValue(key, out got)) return got;
            lock (drawGate)   // four tiles are drawn at once, so their three neighbors are usually ready by their turn
            {
                lock (cache) if (cache.TryGetValue(key, out got)) return got;
                foreach (var kv in Draw(p, z, x, y)) { string k = p.GetHashCode() + ":" + kv.Key; lock (cache) { if (!cache.ContainsKey(k)) order.Enqueue(k); cache[k] = kv.Value; while (order.Count > 800) cache.Remove(order.Dequeue()); } if (k == key) got = kv.Value; }
                return got;
            }
        }
        static bool Covers(Pack p, int z, long x, long y)
        {
            if (p.Bounds == null) return true; double n = Math.Pow(2, z);
            Func<double, double> lat = r => Math.Atan(Math.Sinh(Math.PI * (1 - 2 * r / n))) * 180 / Math.PI;
            return x / n * 360 - 180 < p.Bounds[2] && (x + 1) / n * 360 - 180 > p.Bounds[0] && lat(y) > p.Bounds[1] && lat(y + 1) < p.Bounds[3];
        }
        static byte[] Png(System.Drawing.Bitmap b) { using (var ms = new MemoryStream()) { b.Save(ms, System.Drawing.Imaging.ImageFormat.Png); return ms.ToArray(); } }

        // CommsUnit.exe --check-map <pack> <z> <x> <y> <picture to write>. Returns 0 when the tile came out.
        public static int Check(string[] a)
        {
            try
            {
                using (var p = Open(a[1]))
                {
                    var b = TileOf(p, int.Parse(a[2]), long.Parse(a[3]), long.Parse(a[4])); if (b == null) { File.WriteAllText(a[5] + ".txt", "no such tile"); return 2; }
                    File.WriteAllBytes(a[5], b); return 0;
                }
            }
            catch (Exception ex) { File.WriteAllText(a[5] + ".txt", ex.ToString()); return 1; }
        }

        static byte[] Gunzip(byte[] b, int max)
        {
            using (var i = new System.IO.Compression.GZipStream(new MemoryStream(b), System.IO.Compression.CompressionMode.Decompress)) using (var o = new MemoryStream())
            {
                var buf = new byte[65536]; int n; while ((n = i.Read(buf, 0, buf.Length)) > 0) { o.Write(buf, 0, n); if (o.Length > max) throw new Exception("a piece of the map pack is too big"); }
                return o.ToArray();
            }
        }
        static bool Zipped(byte[] b) { return b != null && b.Length > 2 && b[0] == 0x1F && b[1] == 0x8B; }
        static string Plain(string s) { s = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]*>", "")).Trim(); return s.Length > 200 ? s.Substring(0, 200) : s; }

        // ---- PMTiles, version 3: a 127-byte header, a directory (with leaf directories), and the tiles
        class PmFile : Pack
        {
            readonly FileStream f; readonly long rootAt, rootLen, leafAt, dataAt; readonly bool dirZip, tileZip;
            class Entry { public ulong Id; public long Run, Len, At; }
            Entry[] root; readonly Dictionary<long, Entry[]> leaves = new Dictionary<long, Entry[]>();
            public PmFile(string path)
            {
                f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
                try
                {
                    var h = Bytes(0, 127); if (h[7] != 3) throw new Exception("This PMTiles file is version " + h[7] + ". CommsUnit reads version 3.");
                    rootAt = I64(h, 8); rootLen = I64(h, 16); leafAt = I64(h, 40); dataAt = I64(h, 56);
                    if (dataAt + I64(h, 64) > f.Length) throw new Exception("This map pack isn't complete. The download or copy may have stopped early.");
                    if (h[97] != 1 && h[97] != 2) throw new Exception("This PMTiles file's index is packed in a way CommsUnit can't read (only gzip).");
                    if (h[98] > 2) throw new Exception("This PMTiles file's map is packed in a way CommsUnit can't read (only gzip).");
                    dirZip = h[97] == 2; tileZip = h[98] == 2; MinZ = h[100]; MaxZ = h[101];
                    if (h[99] < 1 || h[99] > 4) throw new Exception("This PMTiles file holds a kind of map CommsUnit can't show. It shows PNG, JPEG, WebP and vector maps.");
                    Kind = h[99] == 1 ? "vector" : "pictures";
                    Bounds = new[] { BitConverter.ToInt32(h, 102) / 1e7, BitConverter.ToInt32(h, 106) / 1e7, BitConverter.ToInt32(h, 110) / 1e7, BitConverter.ToInt32(h, 114) / 1e7 };
                    if (!(Bounds[0] < Bounds[2] && Bounds[1] < Bounds[3])) Bounds = null;
                    root = Dir(rootAt, rootLen);
                    try
                    {
                        long ml = I64(h, 32); var m = ml > 0 && ml < 5000000 ? Bytes(I64(h, 24), (int)ml) : new byte[0]; if (Zipped(m)) m = Gunzip(m, 20000000);
                        var d = m.Length > 0 ? Program.Json.DeserializeObject(Encoding.UTF8.GetString(m)) as Dictionary<string, object> : null;
                        if (d != null)
                        {
                            object v; if (d.TryGetValue("name", out v)) Name = Plain(Convert.ToString(v)); if (d.TryGetValue("attribution", out v)) Credit = Plain(Convert.ToString(v));
                            object ls; if (Vector && d.TryGetValue("vector_layers", out ls) && ls is System.Collections.IEnumerable)
                            {
                                var ids = ((System.Collections.IEnumerable)ls).OfType<Dictionary<string, object>>().Select(l => Convert.ToString(l.ContainsKey("id") ? l["id"] : "")).ToList();
                                if (ids.Count > 0 && !ids.Contains("roads")) throw new NotSupportedException("This vector map doesn't use Protomaps' layers, so CommsUnit can't draw it. Make one from Protomaps' map (the user guide says how), or use one made of pictures.");
                            }
                        }
                    }
                    catch (NotSupportedException) { throw; }
                    catch (Exception qx) { Noticed.Note(qx); }   // the map works without its description
                }
                catch { f.Dispose(); throw; }
            }
            static long I64(byte[] b, int o) { return BitConverter.ToInt64(b, o); }
            byte[] Bytes(long at, int n)
            {
                var b = new byte[n]; int got = 0;
                lock (f) { if (at < 0 || at + n > f.Length) throw new Exception("The map pack is cut off or damaged."); f.Seek(at, SeekOrigin.Begin); while (got < n) { int k = f.Read(b, got, n - got); if (k <= 0) throw new Exception("The map pack is cut off or damaged."); got += k; } }
                return b;
            }
            Entry[] Dir(long at, long len)
            {
                if (len <= 0 || len > 20000000) throw new Exception("The map pack's index is damaged.");
                var b = Bytes(at, (int)len); if (dirZip) b = Gunzip(b, 200000000); int p = 0;
                Func<ulong> v = () => { ulong r = 0; int sh = 0; while (true) { if (p >= b.Length || sh > 63) throw new Exception("The map pack's index is damaged."); byte c = b[p++]; r |= (ulong)(c & 127) << sh; if (c < 128) return r; sh += 7; } };
                ulong n = v(); if (n > (ulong)b.Length) throw new Exception("The map pack's index is damaged.");
                var e = new Entry[n]; ulong id = 0;
                for (int i = 0; i < e.Length; i++) { id += v(); e[i] = new Entry { Id = id }; }
                foreach (var x in e) x.Run = (long)v();
                foreach (var x in e) x.Len = (long)v();
                for (int i = 0; i < e.Length; i++) { ulong o = v(); e[i].At = o == 0 && i > 0 ? e[i - 1].At + e[i - 1].Len : (long)o - 1; }
                return e;
            }
            // A tile's number along the Hilbert curve, after all the tiles of the zooms before it.
            static ulong Id(int z, long x, long y)
            {
                ulong acc = 0; for (int i = 0; i < z; i++) acc += 1UL << (2 * i);
                ulong d = 0;
                for (long s = (1L << z) / 2; s > 0; s /= 2)
                {
                    long rx = (x & s) > 0 ? 1 : 0, ry = (y & s) > 0 ? 1 : 0; d += (ulong)s * (ulong)s * (ulong)((3 * rx) ^ ry);
                    if (ry == 0) { if (rx == 1) { x = s - 1 - (x & (s - 1)); y = s - 1 - (y & (s - 1)); } long t = x; x = y; y = t; }
                }
                return acc + d;
            }
            public override byte[] Read(int z, long x, long y)
            {
                ulong id = Id(z, x, y); var dir = root;
                for (int depth = 0; depth < 4; depth++)
                {
                    int lo = 0, hi = dir.Length - 1, at = -1;
                    while (lo <= hi) { int m = (lo + hi) / 2; if (dir[m].Id <= id) { at = m; lo = m + 1; } else hi = m - 1; }
                    if (at < 0) return null; var e = dir[at];
                    if (e.Run > 0)
                    {
                        if (id >= e.Id + (ulong)e.Run) return null; if (e.Len > 20000000) throw new Exception("The map pack is damaged.");
                        var b = Bytes(dataAt + e.At, (int)e.Len); return tileZip || Zipped(b) ? Gunzip(b, 60000000) : b;
                    }
                    lock (leaves) { Entry[] l; if (!leaves.TryGetValue(e.At, out l)) { l = Dir(leafAt + e.At, e.Len); if (leaves.Count > 40) leaves.Clear(); leaves[e.At] = l; } dir = l; }
                }
                return null;
            }
            public override void Dispose() { f.Dispose(); }
        }

        // ---- MBTiles: an SQLite file of pictures
        class MbFile : Pack
        {
            readonly object sq = new object(); IntPtr db, q;
            [System.Runtime.InteropServices.DllImport("winsqlite3", EntryPoint = "sqlite3_open_v2", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)] static extern int WOpen(byte[] f, out IntPtr db, int flags, IntPtr vfs);
            [System.Runtime.InteropServices.DllImport("winsqlite3", EntryPoint = "sqlite3_close_v2", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)] static extern int WClose(IntPtr db);
            [System.Runtime.InteropServices.DllImport("winsqlite3", EntryPoint = "sqlite3_prepare_v2", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)] static extern int WPrepare(IntPtr db, byte[] sql, int n, out IntPtr st, IntPtr tail);
            [System.Runtime.InteropServices.DllImport("winsqlite3", EntryPoint = "sqlite3_bind_int64", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)] static extern int WBind(IntPtr st, int i, long v);
            [System.Runtime.InteropServices.DllImport("winsqlite3", EntryPoint = "sqlite3_step", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)] static extern int WStep(IntPtr st);
            [System.Runtime.InteropServices.DllImport("winsqlite3", EntryPoint = "sqlite3_reset", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)] static extern int WReset(IntPtr st);
            [System.Runtime.InteropServices.DllImport("winsqlite3", EntryPoint = "sqlite3_finalize", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)] static extern int WFinal(IntPtr st);
            [System.Runtime.InteropServices.DllImport("winsqlite3", EntryPoint = "sqlite3_column_blob", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)] static extern IntPtr WBlob(IntPtr st, int c);
            [System.Runtime.InteropServices.DllImport("winsqlite3", EntryPoint = "sqlite3_column_bytes", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)] static extern int WBytes(IntPtr st, int c);
            public MbFile(string path)
            {
                try { if (WOpen(Z(path), out db, 1 | 0x8000, IntPtr.Zero) != 0) { Dispose(); throw new Exception("The map pack can't be opened. It may be damaged, or in use by another program."); } }   // read only
                catch (DllNotFoundException) { throw new Exception("MBTiles map packs need Windows 10 or later. A .pmtiles file works on any Windows."); }
                try
                {
                    var m = new Dictionary<string, string>(); foreach (var r in Rows("SELECT name, value FROM metadata", 2)) m[Encoding.UTF8.GetString(r[0]).ToLowerInvariant()] = Encoding.UTF8.GetString(r[1]);
                    string fmt, v; m.TryGetValue("format", out fmt); fmt = (fmt ?? "").ToLowerInvariant();
                    var first = Rows("SELECT tile_data FROM tiles LIMIT 1", 1).FirstOrDefault(); if (first == null) throw new Exception("The map pack has no map in it.");
                    if (fmt == "pbf" || fmt == "mvt" || TypeOf(first[0]) == null) throw new Exception("This MBTiles file is a vector map. CommsUnit reads vector maps as .pmtiles, and MBTiles made of pictures (PNG, JPEG or WebP).");
                    Kind = "pictures"; if (m.TryGetValue("name", out v)) Name = Plain(v); if (m.TryGetValue("attribution", out v)) Credit = Plain(v);
                    int lo, hi; string a, b;
                    if (m.TryGetValue("minzoom", out a) && m.TryGetValue("maxzoom", out b) && int.TryParse(a, out lo) && int.TryParse(b, out hi)) { MinZ = lo; MaxZ = hi; }
                    else { var z = Rows("SELECT min(zoom_level), max(zoom_level) FROM tiles", 2)[0]; MinZ = int.Parse(Encoding.ASCII.GetString(z[0])); MaxZ = int.Parse(Encoding.ASCII.GetString(z[1])); }
                    if (m.TryGetValue("bounds", out v))
                    {
                        var c = System.Globalization.CultureInfo.InvariantCulture; var p = v.Split(','); double d; if (p.Length == 4 && p.All(x => double.TryParse(x, System.Globalization.NumberStyles.Float, c, out d))) Bounds = p.Select(x => double.Parse(x, c)).ToArray();
                        if (Bounds != null && !(Bounds[0] < Bounds[2] && Bounds[1] < Bounds[3])) Bounds = null;
                    }
                    if (WPrepare(db, Z("SELECT tile_data FROM tiles WHERE zoom_level=? AND tile_column=? AND tile_row=?"), -1, out q, IntPtr.Zero) != 0) throw new Exception("The map pack is damaged.");
                }
                catch { Dispose(); throw; }
            }
            static byte[] Z(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }
            static byte[] Col(IntPtr st, int i) { var p = WBlob(st, i); int n = WBytes(st, i); var b = new byte[p == IntPtr.Zero ? 0 : n]; if (b.Length > 0) System.Runtime.InteropServices.Marshal.Copy(p, b, 0, n); return b; }
            List<byte[][]> Rows(string sql, int cols)
            {
                var r = new List<byte[][]>(); IntPtr st;
                if (WPrepare(db, Z(sql), -1, out st, IntPtr.Zero) != 0) { if (sql.Contains("metadata")) return r; throw new Exception("That SQLite file isn't a map pack."); }
                try { while (WStep(st) == 100 && r.Count < 1000) r.Add(Enumerable.Range(0, cols).Select(i => Col(st, i)).ToArray()); } finally { WFinal(st); }
                return r;
            }
            public override byte[] Read(int z, long x, long y)
            {
                lock (sq)
                {
                    if (q == IntPtr.Zero) throw new ObjectDisposedException("map pack");
                    try { WBind(q, 1, z); WBind(q, 2, x); WBind(q, 3, (1L << z) - 1 - y); return WStep(q) == 100 ? Col(q, 0) : null; }   // MBTiles counts rows from the south
                    finally { WReset(q); }
                }
            }
            public override void Dispose() { lock (sq) { if (q != IntPtr.Zero) WFinal(q); q = IntPtr.Zero; if (db != IntPtr.Zero) WClose(db); db = IntPtr.Zero; } }
        }

        // ---- vector tiles: layers of points, lines and areas, each with a few facts about it
        class Feat { public int Type; public Dictionary<string, object> P; public List<System.Drawing.PointF[]> G; public string this[string k] { get { object v; return P.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; } } public string Kind { get { var k = this["kind"]; return k != "" ? k : this["pmap:kind"]; } } public string Detail { get { var k = this["kind_detail"]; return k != "" ? k : this["pmap:kind_detail"]; } } }
        class Bits
        {
            readonly byte[] b; public int P; readonly int end; public int F, W;
            public Bits(byte[] b, int at, int len) { this.b = b; P = at; end = at + len; if (len < 0 || end > b.Length) throw new Exception("damaged tile"); }
            public bool More { get { return P < end; } }
            public ulong V() { ulong r = 0; int sh = 0; while (true) { if (P >= end || sh > 63) throw new Exception("damaged tile"); byte c = b[P++]; r |= (ulong)(c & 127) << sh; if (c < 128) return r; sh += 7; } }
            public bool Next() { if (P >= end) return false; ulong k = V(); F = (int)(k >> 3); W = (int)(k & 7); return true; }
            public Bits Sub() { int n = checked((int)V()); var s = new Bits(b, P, n); P += n; if (P > end) throw new Exception("damaged tile"); return s; }
            public string Str() { int n = checked((int)V()); if (n < 0 || P + n > end) throw new Exception("damaged tile"); var s = Encoding.UTF8.GetString(b, P, n); P += n; return s; }
            public byte[] Raw(int n) { if (P + n > end) throw new Exception("damaged tile"); var r = new byte[n]; Buffer.BlockCopy(b, P, r, 0, n); P += n; return r; }
            public void Skip() { if (W == 0) V(); else if (W == 1) P += 8; else if (W == 2) Sub(); else if (W == 5) P += 4; else throw new Exception("damaged tile"); }
        }
        static long Zig(ulong v) { return (long)(v >> 1) ^ -(long)(v & 1); }
        // scale and shift: from the tile's own units to the picture's pixels
        static Dictionary<string, List<Feat>> Decode(byte[] data, double size, double dx, double dy)
        {
            var layers = new Dictionary<string, List<Feat>>(); var top = new Bits(data, 0, data.Length);
            while (top.Next())
            {
                if (top.F != 3 || top.W != 2) { top.Skip(); continue; }
                var l = top.Sub(); string name = ""; double ext = 4096; var keys = new List<string>(); var vals = new List<object>(); var raw = new List<Bits>();
                while (l.Next())
                {
                    if (l.F == 1 && l.W == 2) name = l.Str(); else if (l.F == 2 && l.W == 2) raw.Add(l.Sub()); else if (l.F == 3 && l.W == 2) keys.Add(l.Str()); else if (l.F == 5 && l.W == 0) ext = Math.Max(1, l.V());
                    else if (l.F == 4 && l.W == 2)
                    {
                        var v = l.Sub(); object o = null;
                        while (v.Next())
                        {
                            if (v.F == 1 && v.W == 2) o = v.Str(); else if (v.F == 2 && v.W == 5) o = (double)BitConverter.ToSingle(v.Raw(4), 0); else if (v.F == 3 && v.W == 1) o = BitConverter.ToDouble(v.Raw(8), 0);
                            else if ((v.F == 4 || v.F == 5) && v.W == 0) o = (long)v.V(); else if (v.F == 6 && v.W == 0) o = Zig(v.V()); else if (v.F == 7 && v.W == 0) o = v.V() != 0; else v.Skip();
                        }
                        vals.Add(o);
                    }
                    else l.Skip();
                }
                List<Feat> fs; if (!layers.TryGetValue(name, out fs)) layers[name] = fs = new List<Feat>(); double k = size / ext;
                foreach (var r in raw)
                {
                    var f = new Feat { P = new Dictionary<string, object>(), G = new List<System.Drawing.PointF[]>() };
                    while (r.Next())
                    {
                        if (r.F == 3 && r.W == 0) f.Type = (int)r.V();
                        else if (r.F == 2 && r.W == 2) { var t = r.Sub(); while (t.More) { int a = (int)t.V(); if (!t.More) break; int b = (int)t.V(); if (a >= 0 && a < keys.Count && b >= 0 && b < vals.Count) f.P[keys[a]] = vals[b]; } }
                        else if (r.F == 4 && r.W == 2)
                        {
                            var g = r.Sub(); long x = 0, y = 0; List<System.Drawing.PointF> cur = null;
                            while (g.More)
                            {
                                ulong c = g.V(); int cmd = (int)(c & 7); long n = (long)(c >> 3);
                                if (cmd == 7) continue; if (cmd != 1 && cmd != 2) throw new Exception("damaged tile");
                                for (long i = 0; i < n; i++)
                                {
                                    x += Zig(g.V()); y += Zig(g.V());
                                    if (cmd == 1) { if (cur != null) f.G.Add(cur.ToArray()); cur = new List<System.Drawing.PointF>(); } if (cur == null) cur = new List<System.Drawing.PointF>();
                                    var pt = new System.Drawing.PointF((float)(x * k - dx), (float)(y * k - dy)); if (cur.Count == 0 || cur[cur.Count - 1] != pt) cur.Add(pt);
                                }
                            }
                            if (cur != null) f.G.Add(cur.ToArray());
                        }
                        else r.Skip();
                    }
                    if (f.G.Count > 0) fs.Add(f);
                }
            }
            return layers;
        }

        // ---- the drawing, in the colors of OpenStreetMap's own map, so the dark map and night mode treat it the same
        static System.Drawing.Color C(string hex) { return System.Drawing.ColorTranslator.FromHtml(hex); }
        static string LandColor(string k)
        {
            switch (k)
            {
                case "forest": case "wood": return "#add19e"; case "park": case "village_green": case "recreation_ground": case "playground": case "dog_park": case "garden": return "#c8facc";
                case "nature_reserve": case "national_park": case "protected_area": return "#d5ecc9"; case "golf_course": return "#def6c0"; case "grass": case "grassland": case "meadow": return "#cdebb0";
                case "scrub": return "#c8d7ab"; case "farmland": case "farm": case "orchard": case "allotments": return "#eef0d5"; case "wetland": return "#cfe3d2"; case "cemetery": return "#aacbaf";
                case "beach": case "sand": return "#fff1ba"; case "glacier": return "#ddecec"; case "bare_rock": case "barren": return "#eee5dc"; case "urban_area": case "residential": return "#e0dfdf";
                case "commercial": case "retail": return "#f2dad9"; case "industrial": case "railway": return "#ebdbe8"; case "hospital": case "school": case "university": case "college": case "kindergarten": return "#ffffe5";
                case "military": case "naval_base": case "airfield": return "#f3e3dd"; case "aerodrome": return "#e9e7e2"; case "runway": case "taxiway": case "apron": return "#bbbbcc"; case "pedestrian": case "pier": return "#dddde8"; case "stadium": case "pitch": case "zoo": return "#aae0cb"; case "parking": return "#eeeeee";
            }
            return null;
        }
        // 0 motorway, 1 trunk, 2 primary, 3 secondary, 4 tertiary, 5 street, 6 service, 7 path, 8 rail, 9 ferry, -1 not drawn
        static int RoadClass(Feat f)
        {
            string k = f.Kind, d = f.Detail; if (d == "") d = f["highway"];
            if (k == "rail" || d == "rail" || d == "light_rail" || d == "subway") return 8; if (k == "ferry" || f["route"] == "ferry") return 9; if (k == "aeroway" || k == "aerialway") return -1;
            if (d.StartsWith("motorway")) return 0; if (d.StartsWith("trunk")) return 1; if (d.StartsWith("primary")) return 2; if (d.StartsWith("secondary")) return 3; if (d.StartsWith("tertiary")) return 4;
            if (d == "service" || d == "track") return 6; if (k == "path" || k == "other" && d != "" && d != "residential" && d != "unclassified") return 7;
            return k == "highway" ? 0 : k == "major_road" ? 2 : k == "medium_road" ? 4 : k == "minor_road" ? 5 : k == "other" ? 7 : -1;
        }
        static readonly string[] RoadFill = { "#e892a2", "#f9b29c", "#fcd6a4", "#f7fabf", "#ffffff", "#ffffff", "#ffffff", "#fa8072", "#8b8b8b", "#6f7fd6" }, RoadEdge = { "#dc2a67", "#c84e2f", "#a06b00", "#707d05", "#8f8f8f", "#bbbbbb", "#c8c8c8" };
        static readonly int[] RoadFrom = { 5, 6, 8, 9, 10, 12, 14, 14, 9, 7 };
        static float RoadWidth(int c, int z)
        {
            double[] at16 = { 16, 14, 13, 12, 11, 9, 5, 1.4, 2, 1.2 }; if (c >= 7) return (float)at16[c];
            double w = at16[c] * Math.Pow(z >= 16 ? 1.55 : z >= 13 ? 1.42 : 1.2, z >= 13 ? z - 16 : -3 * Math.Log(1.42) / Math.Log(1.2) + (z - 13)); return (float)Math.Max(c < 5 ? 1.1 : .8, Math.Min(w, 60));
        }
        static System.Drawing.Font Face(float px, bool bold) { return new System.Drawing.Font(Program.IsWindows ? "Segoe UI" : "DejaVu Sans", px, bold ? System.Drawing.FontStyle.Bold : System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel); }

        // Draws the tile asked for and its three neighbors as one 512-pixel picture, and cuts it up. Names stay inside it, so none is cut in half.
        static Dictionary<string, byte[]> Draw(Pack p, int z, long x, long y)
        {
            int bz = Math.Max(z - 1, 0); long bx = z == 0 ? 0 : x >> 1, by = z == 0 ? 0 : y >> 1; int up = Math.Max(0, bz - p.MaxZ); var res = new Dictionary<string, byte[]>();
            if (bz < p.MinZ) return res;
            var raw = p.Read(bz - up, bx >> up, by >> up); if (raw == null) return res;
            double size = 512.0 * (1 << up); long mask = (1L << up) - 1; var L = Decode(raw, size, (bx & mask) * 512.0, (by & mask) * 512.0);
            using (var bmp = new System.Drawing.Bitmap(512, 512, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                Func<string, List<Feat>> layer = n => { List<Feat> l; return L.TryGetValue(n, out l) ? l : new List<Feat>(); };
                // Without a land layer the background is land; with one, whatever land doesn't cover is sea.
                g.Clear(C(layer("earth").Any(f => f.Type == 3) ? "#aad3df" : "#f2efe9"));
                Action<Feat, string> area = (f, col) =>
                {
                    if (f.Type != 3 || col == null) return;
                    using (var path = new System.Drawing.Drawing2D.GraphicsPath(System.Drawing.Drawing2D.FillMode.Alternate)) using (var br = new System.Drawing.SolidBrush(C(col)))
                    { bool any = false; foreach (var r in f.G) if (r.Length > 2 && Near(r, 0)) { path.AddPolygon(r); any = true; } if (any) g.FillPath(br, path); }
                };
                Action<Feat, string, float, float[]> line = (f, col, w, dash) =>
                {
                    using (var pen = new System.Drawing.Pen(C(col), w) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
                    {
                        if (dash != null) pen.DashPattern = dash; else pen.StartCap = pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                        foreach (var r in f.G) if (r.Length > 1 && Near(r, w)) g.DrawLines(pen, r);
                    }
                };
                foreach (var f in layer("earth")) area(f, "#f2efe9");
                foreach (var f in layer("landcover")) area(f, LandColor(f.Kind));
                foreach (var f in layer("natural")) area(f, LandColor(f.Kind));
                foreach (var f in layer("landuse")) area(f, LandColor(f.Kind));
                foreach (var f in layer("water")) area(f, "#aad3df");
                foreach (var f in layer("water").Concat(layer("physical_line"))) if (f.Type == 2) line(f, "#aad3df", f.Kind == "river" ? (z >= 13 ? 4f : 2f) : 1.2f, null);
                if (z >= 14) foreach (var f in layer("buildings")) area(f, "#d9d0c9");
                foreach (var f in layer("boundaries")) if (f.Type == 2) line(f, "#ac8bb5", z >= 10 ? 1.6f : 1.1f, new[] { 6f, 3f, 1.5f, 3f });
                var roads = layer("roads").Concat(layer("transit")).Where(f => f.Type == 2).Select(f => new { f, c = RoadClass(f) }).Where(r => r.c >= 0 && z >= RoadFrom[r.c]).OrderByDescending(r => r.c).ToList();
                foreach (var r in roads.Where(r => r.c <= 6 && z >= 11 && !Tunnel(r.f))) line(r.f, RoadEdge[r.c], RoadWidth(r.c, z) + (z >= 14 ? 2f : 1.2f), null);
                foreach (var r in roads) line(r.f, r.c <= 6 && z < 11 && r.c >= 3 ? "#c9b98f" : RoadFill[r.c], RoadWidth(r.c, z), r.c == 7 ? new[] { 3f, 2f } : r.c == 8 ? new[] { 6f, 2f } : r.c == 9 ? new[] { 5f, 4f } : null);
                Names(g, layer, roads.Where(r => r.c < 7).OrderBy(r => r.c).Select(r => r.f).ToList(), z);
                if (z == 0) { using (var one = new System.Drawing.Bitmap(bmp, 256, 256)) res["0/0/0"] = Png(one); return res; }
                for (int i = 0; i < 4; i++)
                    using (var part = bmp.Clone(new System.Drawing.Rectangle(i % 2 * 256, i / 2 * 256, 256, 256), bmp.PixelFormat)) res[z + "/" + (bx * 2 + i % 2) + "/" + (by * 2 + i / 2)] = Png(part);
            }
            return res;
        }
        static bool Tunnel(Feat f) { return f["is_tunnel"] == "True" || f["pmap:level"] == "-1"; }
        static bool Near(System.Drawing.PointF[] r, float pad)
        {
            float a = float.MaxValue, b = float.MinValue, c = float.MaxValue, d = float.MinValue; foreach (var p in r) { a = Math.Min(a, p.X); b = Math.Max(b, p.X); c = Math.Min(c, p.Y); d = Math.Max(d, p.Y); }
            return b >= -pad && a <= 512 + pad && d >= -pad && c <= 512 + pad;
        }
        static string NameOf(Feat f) { var n = f["name"]; if (n == "" || n.Any(ch => ch > 0x24F)) { var en = f["name:en"]; if (en != "") n = en; } return n.Length > 60 ? "" : n; }
        static double Num(Feat f, string k, double no) { double v; return double.TryParse(f[k], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : no; }

        static void Names(System.Drawing.Graphics g, Func<string, List<Feat>> layer, List<Feat> roads, int z)
        {
            var taken = new List<System.Drawing.RectangleF>();
            Func<System.Drawing.RectangleF, bool> free = r => r.Left >= 1 && r.Top >= 1 && r.Right <= 511 && r.Bottom <= 511 && !taken.Any(t => t.IntersectsWith(r));
            Action<string, System.Drawing.Font, string, float, float, float> write = (s, font, col, cx, cy, turn) =>
            {
                using (var path = new System.Drawing.Drawing2D.GraphicsPath()) using (var halo = new System.Drawing.Pen(System.Drawing.Color.FromArgb(215, 255, 255, 255), 3f) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round }) using (var br = new System.Drawing.SolidBrush(C(col))) using (var fmt = new System.Drawing.StringFormat { Alignment = System.Drawing.StringAlignment.Center, LineAlignment = System.Drawing.StringAlignment.Center })
                {
                    path.AddString(s, font.FontFamily, (int)font.Style, font.Size, new System.Drawing.PointF(0, 0), fmt); var st = g.Save();
                    g.TranslateTransform(cx, cy); g.RotateTransform(turn); g.DrawPath(halo, path); g.FillPath(br, path); g.Restore(st);
                }
            };
            Func<Feat, string, float, bool, string, float, bool> at = (f, s, px, bold, col, below) =>
            {
                if (s == "" || f.G[0].Length == 0) return false; var pt = f.G[0][0]; if (pt.X < 0 || pt.Y < 0 || pt.X >= 512 || pt.Y >= 512) return false;
                using (var font = Face(px, bold))
                {
                    var m = g.MeasureString(s, font); float w = m.Width + 4, h = m.Height; float cx = Math.Max(w / 2 + 2, Math.Min(510 - w / 2, pt.X)), cy = Math.Max(h / 2 + 2, Math.Min(510 - h / 2, pt.Y + below));
                    var r = new System.Drawing.RectangleF(cx - w / 2, cy - h / 2, w, h); if (!free(r)) return false; taken.Add(r); write(s, font, col, cx, cy, 0); return true;
                }
            };
            // places, the biggest first
            foreach (var f in layer("places").Where(f => f.Type == 1).Select(f => new { f, r = Rank(f) }).Where(a => z >= From(a.f, a.r)).OrderByDescending(a => a.r).Select(a => a.f))
            {
                string k = f.Kind; double r = Rank(f); bool wide = k == "country" || k == "region" || k == "state";
                at(f, NameOf(f), wide ? 13 : (float)Math.Min(20, 10 + r * .6 + Math.Max(0, z - 9) * .5), wide || r >= 9, wide ? "#8a6d91" : "#333333", 0);
            }
            foreach (var f in layer("water").Concat(layer("physical_point"))) if (f.Type == 1 && z >= Num(f, "min_zoom", Num(f, "pmap:min_zoom", 9))) at(f, NameOf(f), 12, false, f.Kind == "peak" ? "#8a5a33" : "#3f74a3", 0);
            // hospitals, fire and police stations, ferries and airports: what an EOC looks for
            if (z >= 13) foreach (var f in layer("pois"))
            {
                if (f.Type != 1) continue; string k = f.Kind == "" ? f["amenity"] : f.Kind; bool big = k == "hospital" || k == "aerodrome" || k == "ferry_terminal", svc = k == "fire_station" || k == "police"; if (!(big || svc && z >= 14)) continue;
                var pt = f.G[0][0]; string col = k == "hospital" ? "#c5202a" : k == "fire_station" ? "#b3401f" : k == "police" ? "#2b4fa8" : "#6a5acd"; var dot = new System.Drawing.RectangleF(pt.X - 4, pt.Y - 4, 8, 8); if (!free(dot)) continue; taken.Add(dot);
                using (var br = new System.Drawing.SolidBrush(C(col))) using (var pen = new System.Drawing.Pen(System.Drawing.Color.White, 1.5f)) { g.FillEllipse(br, dot); g.DrawEllipse(pen, dot); }
                at(f, NameOf(f) != "" ? NameOf(f) : k == "hospital" ? "Hospital" : k == "fire_station" ? "Fire station" : k == "police" ? "Police" : "", 11, false, col, 13);
            }
            // road names along the road, where it runs straight enough; highway numbers in a small box
            var done = new List<KeyValuePair<string, System.Drawing.PointF>>();
            Func<string, System.Drawing.PointF, float, bool> again = (s, pt, d) => done.Any(o => o.Key == s && Math.Abs(o.Value.X - pt.X) + Math.Abs(o.Value.Y - pt.Y) < d);
            foreach (var f in roads)
            {
                int c = RoadClass(f); string no = f["shield_text"]; if (no == "") no = f["ref"].Split(';')[0]; if (no == "") no = f["shield_text_1"];
                if (c <= 3 && no != "" && no.Length <= 7 && z >= 9)
                    foreach (var r in f.G)
                    {
                        var pt = r[r.Length / 2]; if (again("#" + no, pt, 260)) continue;
                        using (var font = Face(10, true)) { var m = g.MeasureString(no, font); var box = new System.Drawing.RectangleF(pt.X - m.Width / 2 - 1, pt.Y - m.Height / 2, m.Width + 2, m.Height); if (!free(box)) continue; taken.Add(box); done.Add(new KeyValuePair<string, System.Drawing.PointF>("#" + no, pt));
                            using (var br = new System.Drawing.SolidBrush(System.Drawing.Color.White)) using (var ink = new System.Drawing.SolidBrush(C("#3c4a53"))) using (var pen = new System.Drawing.Pen(C("#7d8a93"), 1)) using (var fmt = new System.Drawing.StringFormat { Alignment = System.Drawing.StringAlignment.Center, LineAlignment = System.Drawing.StringAlignment.Center }) { g.FillRectangle(br, box); g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height); g.DrawString(no, font, ink, box, fmt); } }
                        break;
                    }
                string s = NameOf(f); if (s == "" || z < (c <= 2 ? 13 : c <= 4 ? 14 : 15)) continue;
                using (var font = Face(c <= 4 ? 11 : 10.5f, false))
                {
                    var m = g.MeasureString(s, font);
                    foreach (var r in f.G)
                    {
                        System.Drawing.PointF a, b; if (!Straight(r, m.Width + 6, out a, out b)) continue;
                        var mid = new System.Drawing.PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2); if (again(s, mid, 300)) continue;
                        double t = Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI; if (t > 90) t -= 180; if (t < -90) t += 180; double q = t * Math.PI / 180;
                        float w = (float)(Math.Abs(Math.Cos(q)) * m.Width + Math.Abs(Math.Sin(q)) * m.Height), h = (float)(Math.Abs(Math.Sin(q)) * m.Width + Math.Abs(Math.Cos(q)) * m.Height);
                        var box = new System.Drawing.RectangleF(mid.X - w / 2, mid.Y - h / 2, w, h); if (!free(box)) continue; taken.Add(box); done.Add(new KeyValuePair<string, System.Drawing.PointF>(s, mid));
                        write(s, font, "#333333", mid.X, mid.Y, (float)t); break;
                    }
                }
            }
        }
        // A stretch at least this long that never bends far from a straight line.
        static bool Straight(System.Drawing.PointF[] r, float need, out System.Drawing.PointF a, out System.Drawing.PointF b)
        {
            a = b = System.Drawing.PointF.Empty; float best = 0;
            for (int i = 0; i < r.Length - 1; i++)
            {
                if (r[i].X < 0 || r[i].Y < 0 || r[i].X > 512 || r[i].Y > 512) continue;
                for (int j = i + 1; j < r.Length && j < i + 40; j++)
                {
                    float dx = r[j].X - r[i].X, dy = r[j].Y - r[i].Y, len = (float)Math.Sqrt(dx * dx + dy * dy); if (len < 1) continue; bool ok = true;
                    for (int k = i + 1; k < j && ok; k++) ok = Math.Abs((r[k].X - r[i].X) * dy - (r[k].Y - r[i].Y) * dx) / len < 3.5f;
                    if (!ok) break; if (len > best) { best = len; a = r[i]; b = r[j]; }
                }
                if (best >= need * 1.5f) break;
            }
            return best >= need;
        }
        static double Rank(Feat f)
        {
            string k = f.Kind; if (k == "country") return 20; if (k == "region" || k == "state") return 18;
            double r = Num(f, "population_rank", Num(f, "pmap:population_rank", -1)); string d = f.Detail != "" ? f.Detail : f["place"];
            double least = d == "city" ? 9 : d == "town" ? 7 : d == "village" ? 5 : d == "hamlet" ? 3 : k == "locality" || k == "city" ? 4 : 1; return Math.Max(r, least);
        }
        static double From(Feat f, double r)
        {
            string k = f.Kind; if (k == "country") return z0(f, 2); if (k == "region" || k == "state") return z0(f, 5); if (k == "neighbourhood" || k == "macrohood" || k == "suburb") return Math.Max(13, z0(f, 13));
            return z0(f, r >= 11 ? 6 : r >= 9 ? 8 : r >= 7 ? 10 : r >= 5 ? 11 : 12);
        }
        static double z0(Feat f, double no) { return Num(f, "min_zoom", Num(f, "pmap:min_zoom", no)); }
    }

    // ---------------------------------------------------------------- Share the map (3.16): a view-only map on the local network
    // A separate listener on all addresses (default port 8750) that serves only the map: a page, the map items as JSON,
    // map tiles and symbols. Nothing it serves can change anything or transmit. It needs its own PIN (not the app's key).
    // The CommsUnit Roku channel reads the same items and tiles.
    static class MapShare
    {
        static TcpListener listener; static readonly object gate = new object();
        public static string State = "off", Detail = "";
        public static bool On { get { return Settings.Get("shareOn") == "true"; } }
        public static int Port { get { int p; return int.TryParse(Settings.Get("sharePort"), out p) && p > 1024 && p < 65536 ? p : 8750; } }
        public static string Pin
        {
            get
            {
                var p = Settings.Get("sharePin");
                if (string.IsNullOrEmpty(p)) { p = NewPin(); Settings.Set("sharePin", p); }
                return p;
            }
        }
        static string NewPin() { var b = new byte[4]; using (var r = System.Security.Cryptography.RandomNumberGenerator.Create()) r.GetBytes(b); return (BitConverter.ToUInt32(b, 0) % 900000 + 100000).ToString(); }
        public static int MaxAgeMin { get { int m; return int.TryParse(Settings.Get("shareAge"), out m) && m >= 10 && m <= 1440 ? m : 120; } }

        public static void Init() { if (On) Start(); }
        public static void Start() { Start(false); }
        static void Start(bool retry)
        {
            lock (gate)
            {
                if (!retry) retries = 0;
                Stop();
                try
                {
                    var l = new TcpListener(IPAddress.Any, Port); l.Start(); listener = l; retries = 0;
                    State = "on"; Detail = "";
                    new Thread(() => Accept(l)) { IsBackground = true, Name = "map-share" }.Start();
                    Log.Write("Map sharing: view-only map on port " + Port + " (" + string.Join(", ", Addresses()) + ")");
                }
                catch (Exception ex)
                {
                    // 3.24: right after a restart (an update, the service starting or stopping) the copy before may still hold
                    // the port for a few seconds: wait for it quietly before calling it an error
                    if (retries < 15) { State = "starting"; Detail = "waiting for port " + Port; int n = ++retries; ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(2000); if (On && listener == null && retries == n) Start(true); }); return; }
                    State = "error"; Detail = "port " + Port + " is in use or blocked: " + ex.Message; Log.Write("Map sharing: " + Detail);
                }
            }
        }
        static int retries;
        public static void Stop() { lock (gate) { if (listener != null) { try { listener.Stop(); } catch (Exception qx) { Noticed.Note(qx); } listener = null; } State = "off"; } }
        // This computer's IPv4 addresses, best first for a local viewer: a real network adapter with a gateway (Ethernet,
        // Wi-Fi) on a private range; VPN and tunnel adapters and AMPRNet (44.x) addresses last.
        public static List<string> Addresses() { return Nics().Select(x => x.Key).ToList(); }
        public static List<KeyValuePair<string, string>> Nics()
        {
            var r = new List<Tuple<int, string, string>>();
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    var props = ni.GetIPProperties(); bool gw = false; try { gw = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)); } catch (Exception qx) { Noticed.Note(qx); }
                    string nm = (ni.Name + " " + ni.Description);
                    bool tunnel = ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Tunnel || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ppp
                        || System.Text.RegularExpressions.Regex.IsMatch(nm, @"VPN|Tailscale|ZeroTier|WireGuard|TAP-|OpenVPN|Hyper-V|vEthernet|VirtualBox|VMware|WSL|Loopback", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    bool wired = ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211;
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString(); if (ip.StartsWith("169.254.")) continue;
                        var o = ua.Address.GetAddressBytes(); bool priv = o[0] == 10 || (o[0] == 172 && o[1] >= 16 && o[1] < 32) || (o[0] == 192 && o[1] == 168);
                        int score = (tunnel ? 0 : 40) + (wired ? 20 : 0) + (gw ? 20 : 0) + (priv ? 10 : 0) - (o[0] == 44 ? 30 : 0);
                        r.Add(Tuple.Create(score, ip, ni.Name));
                    }
                }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            return r.OrderByDescending(x => x.Item1).GroupBy(x => x.Item2).Select(g => new KeyValuePair<string, string>(g.Key, g.First().Item3)).ToList();
        }
        public static Dictionary<string, object> Status()
        {
            return new Dictionary<string, object> { { "on", On }, { "state", State }, { "detail", Detail }, { "port", Port }, { "pin", Pin }, { "age", MaxAgeMin }, { "saver", Saver.Status() },
                { "urls", Addresses().Select(a => "http://" + a + ":" + Port + "/").ToList() }, { "nics", Nics().Select(x => new Dictionary<string, object> { { "ip", x.Key }, { "name", x.Value } }).ToList() }, { "rokuHost", Settings.Get("rokuHost") ?? "" }, { "defaults", Defaults() }, { "roku", Settings.Get("rokuIp") ?? "" }, { "windows", Program.IsWindows } };
        }
        public static void Configure(Dictionary<string, object> b)
        {
            Func<string, string> S = k => { object v; return b.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null; };
            if (S("port") != null) { int p; if (int.TryParse(S("port"), out p) && p > 1024 && p < 65536) Settings.Set("sharePort", p.ToString()); else throw new Exception("Use a port from 1025 to 65535."); }
            if (S("age") != null) Settings.Set("shareAge", S("age"));
            object dv; if (b.TryGetValue("defaults", out dv) && dv is Dictionary<string, object>) Settings.Set("shareDefaults", Program.Json.Serialize(dv));
            if (S("newPin") == "True" || S("newPin") == "true") { Settings.Set("sharePin", NewPin()); Log.Write("Map sharing: new PIN; viewers need the new one"); }
            if (S("on") != null) Settings.Set("shareOn", S("on") == "True" || S("on") == "true" ? "true" : "false");
            if (On) Start(); else { Stop(); Log.Write("Map sharing: off"); }
        }
        // Windows Firewall: allow the port on private networks only (one administrator prompt; none as the service).
        public static void AllowFirewall()
        {
            if (!Program.IsWindows) throw new Exception("Only on Windows.");
            string args = "advfirewall firewall add rule name=\"CommsUnit map sharing\" dir=in action=allow protocol=TCP localport=" + Port + " profile=private,domain";
            var psi = new ProcessStartInfo("netsh.exe", "advfirewall firewall delete rule name=\"CommsUnit map sharing\"") { CreateNoWindow = true, UseShellExecute = false };
            try { if (Program.ServiceMode) Process.Start(psi).WaitForExit(10000); } catch (Exception qx) { Noticed.Note(qx); }
            psi = new ProcessStartInfo("netsh.exe", args) { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            if (Program.ServiceMode) psi.UseShellExecute = false; else { psi.UseShellExecute = true; psi.Verb = "runas"; }
            var p = Process.Start(psi); p.WaitForExit(30000);
            Log.Write("Map sharing: Windows Firewall allows port " + Port + " on private networks");
        }

        // ---- serving
        static void Accept(TcpListener l)
        {
            while (true)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); } catch { if (listener != l) return; Thread.Sleep(200); continue; }
                ThreadPool.QueueUserWorkItem(_ => { bool kept = false; try { kept = Handle(c); } catch (Exception qx) { Noticed.Note(qx); } finally { if (!kept) c.Close(); } });
            }
        }
        // -> true when the connection was handed on and must stay open
        static bool Handle(TcpClient c)
        {
            c.ReceiveTimeout = 10000; c.SendTimeout = 30000;
            var s = c.GetStream();
            // read the request head (GET only; no body)
            var head = new StringBuilder(); int prev = -1, cur, n = 0; var last4 = new Queue<int>();
            while ((cur = s.ReadByte()) >= 0 && n++ < 8192)
            {
                head.Append((char)cur);
                if (head.Length >= 4 && head.ToString(head.Length - 4, 4) == "\r\n\r\n") break;
                prev = cur;
            }
            var lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length < 2) return false;
            if (first[0] != "GET" && first[0] != "HEAD") { HttpServer.Send(s, 405, "text/plain", Encoding.ASCII.GetBytes("view-only")); return false; }
            string target = first[1], path = target, query = "";
            int qi = target.IndexOf('?'); if (qi >= 0) { path = target.Substring(0, qi); query = target.Substring(qi + 1); }
            var q = new Dictionary<string, string>();
            foreach (var kv in query.Split('&')) { int e = kv.IndexOf('='); if (e > 0) q[Uri.UnescapeDataString(kv.Substring(0, e))] = Uri.UnescapeDataString(kv.Substring(e + 1).Replace('+', ' ')); }
            string cookiePin = null;
            foreach (var h in lines.Skip(1))
                if (h.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
                    foreach (var part in h.Substring(7).Split(';')) { var p = part.Trim(); if (p.StartsWith("cupin=")) cookiePin = p.Substring(6); }
            string given; q.TryGetValue("pin", out given);
            bool ok = (given ?? cookiePin) == Pin;
            string setCookie = given != null && ok ? "Set-Cookie: cupin=" + Pin + "; HttpOnly; SameSite=Strict; Path=/; Max-Age=31536000\r\n" : "";
            if (path == "/leaflet.js") { HttpServer.Send(s, 200, "text/javascript; charset=utf-8", HttpServer.Resource("leaflet.js")); return false; }
            if (path == "/leaflet.css") { HttpServer.Send(s, 200, "text/css; charset=utf-8", HttpServer.Resource("leaflet.css")); return false; }
            // CommsUnit's own map drawing code and its animations, so the shared map looks and moves like the app's
            if (path == "/mapdraw.js") { HttpServer.Send(s, 200, "text/javascript; charset=utf-8", HttpServer.Resource("mapdraw.js")); return false; }
            if (path == "/mapdraw.css") { HttpServer.Send(s, 200, "text/css; charset=utf-8", HttpServer.Resource("mapdraw.css")); return false; }
            if (path == "/sym0.png" || path == "/sym1.png" || path == "/sym2.png" || path == "/icon.png") { HttpServer.Send(s, 200, "image/png", HttpServer.Resource(path.Substring(1)), "Cache-Control: max-age=86400\r\n"); return false; }
            if (!ok)
            {
                if (path == "/" || path == "/map") { HttpServer.Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(PinPage(given != null))); return false; }
                HttpServer.Send(s, 403, "text/plain", Encoding.ASCII.GetBytes("PIN needed")); return false;
            }
            if (path == "/" || path == "/map") { HttpServer.Send(s, 200, "text/html; charset=utf-8", HttpServer.Resource("share.html"), setCookie); return false; }
            if (path == "/ambient.mp3" && first[0] == "GET") { new Thread(() => Ambient.Send(c)) { IsBackground = true, Name = "roku-sound" }.Start(); return true; }   // 3.71.0: goes on until the TV hangs up
            if (path == "/items.json") { HttpServer.Send(s, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Program.Json.Serialize(Items()))); return false; }
            if (path.StartsWith("/tile/") && q.ContainsKey("dark") && q["dark"] == "1") { DarkTile(path, s); return false; }
            if (path.StartsWith("/tile/")) { Tiles.Serve(path, s); return false; }
            if (path.StartsWith("/wxr/") || path.StartsWith("/wxg/")) { Weather.TvTile(path, s); return false; }   // 3.59.0: radar and snow for the Roku, and the shared map since 3.59.1
            if (path.StartsWith("/names/")) { Weather.NamesTile(path, s, q.ContainsKey("dark")); return false; }
            if (path.StartsWith("/symbol/")) { Symbol(path, s); return false; }
            if (path.StartsWith("/icon/") && path.EndsWith(".png")) { var ib = MapIcons.Get(path.Substring(6, path.Length - 10)); if (ib != null) { HttpServer.Send(s, 200, "image/png", ib, "Cache-Control: max-age=86400\r\n"); return false; } }
            HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("not here"));
            return false;
        }
        // The dark map, for screens that can't recolor it themselves (the Roku): the same look as CommsUnit's dark map
        // (invert, turn the colors back, a little darker, softer and less saturated), made here from the saved tiles.
        static readonly Dictionary<string, byte[]> darkCache = new Dictionary<string, byte[]>(); static readonly Queue<string> darkOrder = new Queue<string>();
        static System.Drawing.Imaging.ColorMatrix darkMatrix;
        static System.Drawing.Imaging.ColorMatrix DarkMatrix()
        {
            if (darkMatrix != null) return darkMatrix;
            Func<double[,], double[], double[,], double[], Tuple<double[,], double[]>> then = (A1, o1, A2, o2) =>   // apply 1, then 2
            {
                var A = new double[3, 3]; var o = new double[3];
                for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) A[i, j] += A2[i, k] * A1[k, j]; o[i] = o2[i]; for (int k = 0; k < 3; k++) o[i] += A2[i, k] * o1[k]; }
                return Tuple.Create(A, o);
            };
            Func<double, double[,]> diag = d => new double[,] { { d, 0, 0 }, { 0, d, 0 }, { 0, 0, d } };
            double c = Math.Cos(Math.PI), sn = Math.Sin(Math.PI), sat = 0.7;
            var hue = new double[,] { { 0.213 + c * 0.787 - sn * 0.213, 0.715 - c * 0.715 - sn * 0.715, 0.072 - c * 0.072 + sn * 0.928 },
                                      { 0.213 - c * 0.213 + sn * 0.143, 0.715 + c * 0.285 + sn * 0.140, 0.072 - c * 0.072 - sn * 0.283 },
                                      { 0.213 - c * 0.213 - sn * 0.787, 0.715 - c * 0.715 + sn * 0.715, 0.072 + c * 0.928 + sn * 0.072 } };
            var satm = new double[,] { { 0.213 + 0.787 * sat, 0.715 - 0.715 * sat, 0.072 - 0.072 * sat }, { 0.213 - 0.213 * sat, 0.715 + 0.285 * sat, 0.072 - 0.072 * sat }, { 0.213 - 0.213 * sat, 0.715 - 0.715 * sat, 0.072 + 0.928 * sat } };
            var z = new double[3];
            var t = then(diag(-1), new double[] { 1, 1, 1 }, hue, z);                       // invert(1) hue-rotate(180deg)
            t = then(t.Item1, t.Item2, diag(0.92), z);                                       // brightness(.92)
            t = then(t.Item1, t.Item2, diag(0.88), new double[] { 0.06, 0.06, 0.06 });       // contrast(.88)
            t = then(t.Item1, t.Item2, satm, z);                                             // saturate(.7)
            var m = new float[5][]; for (int i = 0; i < 5; i++) m[i] = new float[5];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) m[i][j] = (float)t.Item1[j, i];
            for (int j = 0; j < 3; j++) m[4][j] = (float)t.Item2[j];
            m[3][3] = 1;
            return darkMatrix = new System.Drawing.Imaging.ColorMatrix(m);
        }
        static void DarkTile(string path, Stream s)
        {
            var mt = System.Text.RegularExpressions.Regex.Match(path, @"^/tile/(\d+)/(\d+)/(\d+)\.png$");
            if (!mt.Success) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
            byte[] png = null; if (!MapPack.Always) lock (darkCache) darkCache.TryGetValue(path, out png);
            if (png == null)
            {
                var src = Tiles.Get(int.Parse(mt.Groups[1].Value), long.Parse(mt.Groups[2].Value), long.Parse(mt.Groups[3].Value));
                if (src == null) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
                if (MapPack.TypeOf(src) == "image/webp") { HttpServer.Send(s, 200, "image/webp", src); return; }   // Windows can't redraw WebP, so it stays light
                using (var im = new System.Drawing.Bitmap(new MemoryStream(src)))
                using (var bmp = new System.Drawing.Bitmap(im.Width, im.Height))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                using (var ia = new System.Drawing.Imaging.ImageAttributes())
                {
                    ia.SetColorMatrix(DarkMatrix());
                    g.DrawImage(im, new System.Drawing.Rectangle(0, 0, im.Width, im.Height), 0, 0, im.Width, im.Height, System.Drawing.GraphicsUnit.Pixel, ia);
                    using (var ms = new MemoryStream()) { bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); png = ms.ToArray(); }
                }
                // a piece from a map pack isn't kept: the real one takes its place when the internet is back
                if (Tiles.Saved(int.Parse(mt.Groups[1].Value), long.Parse(mt.Groups[2].Value), long.Parse(mt.Groups[3].Value)) && !MapPack.Always) lock (darkCache) { if (!darkCache.ContainsKey(path)) { darkCache[path] = png; darkOrder.Enqueue(path); while (darkOrder.Count > 600) darkCache.Remove(darkOrder.Dequeue()); } }
            }
            HttpServer.Send(s, 200, "image/png", png, "Cache-Control: max-age=3600\r\n");
        }
        // What new screens show at first (each screen then keeps its own choices).
        public static Dictionary<string, object> Defaults()
        {
            Dictionary<string, object> d = null;
            try { d = Program.Json.DeserializeObject(Settings.Get("shareDefaults") ?? "") as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); }
            var r = new Dictionary<string, object> { { "dark", true }, { "labels", true }, { "s", true }, { "o", true }, { "a", true }, { "v", true }, { "n", true }, { "shapes", true }, { "anim", true }, { "inet", true } };
            if (d != null) foreach (var k in r.Keys.ToList()) { object v; if (d.TryGetValue(k, out v) && v is bool) r[k] = v; }
            return r;
        }

        static string PinPage(bool wrong)
        {
            return "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>CommsUnit map</title><style>body{font:16px system-ui,sans-serif;background:#141b21;color:#e7edf1;display:flex;align-items:center;justify-content:center;height:100vh;margin:0}form{background:#1d262d;padding:28px;border-radius:10px;border:1px solid #2c3840;text-align:center}input{font-size:24px;width:7em;text-align:center;letter-spacing:4px;padding:8px;border-radius:6px;border:1px solid #445;background:#0f1418;color:#fff}button{font-size:16px;margin-top:14px;padding:9px 22px;border:0;border-radius:6px;background:#f0b03c;color:#111;font-weight:600}p{color:#9fb0ba;font-size:14px}.bad{color:#ff7a7a}</style></head><body><form method=\"get\" action=\"/\"><h2 style=\"margin:0 0 6px\">CommsUnit map</h2><p>View-only. Enter the map PIN from the station's Configuration.</p>" + (wrong ? "<p class=\"bad\">That PIN isn't right.</p>" : "") + "<input name=\"pin\" inputmode=\"numeric\" autocomplete=\"off\" autofocus aria-label=\"Map PIN\"><br><button>Show the map</button></form></body></html>";
        }
        // One APRS symbol as its own 48 px PNG (for the Roku channel, which can't crop a sprite sheet).
        static readonly Dictionary<string, byte[]> symCache = new Dictionary<string, byte[]>();
        static void Symbol(string path, Stream s)
        {
            // /symbol/<table hex>/<code hex>.png
            var m = System.Text.RegularExpressions.Regex.Match(path, @"^/symbol/([0-9a-f]{2})/([0-9a-f]{2})\.png$");
            if (!m.Success) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
            int t = Convert.ToInt32(m.Groups[1].Value, 16), code = Convert.ToInt32(m.Groups[2].Value, 16) - 33;
            if (code < 0 || code >= 94) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
            string key = path; byte[] png;
            lock (symCache) symCache.TryGetValue(key, out png);
            if (png == null)
            {
                Func<string, System.Drawing.Bitmap> sheet = name => new System.Drawing.Bitmap(new MemoryStream(HttpServer.Resource(name)));
                using (var sh = sheet(t == '/' ? "sym0.png" : "sym1.png"))
                using (var bmp = new System.Drawing.Bitmap(48, 48))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    int cw = sh.Width / 16, ch = sh.Height / 6;
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(sh, new System.Drawing.Rectangle(0, 0, 48, 48), new System.Drawing.Rectangle((code % 16) * cw, (code / 16) * ch, cw, ch), System.Drawing.GraphicsUnit.Pixel);
                    if (t != '/' && t != '\\' && t - 33 >= 0 && t - 33 < 94)
                        using (var ov = sheet("sym2.png")) { int o = t - 33; g.DrawImage(ov, new System.Drawing.Rectangle(0, 0, 48, 48), new System.Drawing.Rectangle((o % 16) * cw, (o / 16) * ch, cw, ch), System.Drawing.GraphicsUnit.Pixel); }
                    using (var ms = new MemoryStream()) { bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); png = ms.ToArray(); }
                }
                lock (symCache) symCache[key] = png;
            }
            HttpServer.Send(s, 200, "image/png", png, "Cache-Control: max-age=86400\r\n");
        }

        // ---- what's on the map: stations and objects heard (radio, internet, linked stations), your objects, aircraft, ships
        public static Dictionary<string, object> Items() { return Items(false); }
        // moving: only aircraft, drones and ships, which geofences look at more often than APRS
        public static Dictionary<string, object> Items(bool fences, bool moving = false)
        {
            long now = Jobs.Now(), cut = now - (fences ? 30 : MaxAgeMin) * 60000L;   // geofences look at the last 30 minutes
            var byKey = new Dictionary<string, KeyValuePair<long, string>>();
            if (!moving) foreach (var kv in IsCache.Snapshot().Concat(RfCache.Snapshot()))
            {
                if (kv.Value.Key < cut) continue;
                KeyValuePair<long, string> have;
                if (!byKey.TryGetValue(kv.Key, out have) || have.Key < kv.Value.Key) byKey[kv.Key] = kv.Value;
            }
            // 3.80.0: what linked units hear is on the shared map and the Roku too. Not for geofences: each unit watches what it hears itself.
            var linkRf = new HashSet<string>();
            if (!moving && !fences) foreach (var x in Links.Recent())
            {
                string ln = Convert.ToString(x["line"]), k = IsCache.Key(ln); long ts = Convert.ToInt64(x["ts"]); if (k == null || ts < cut) continue;
                KeyValuePair<long, string> have; if (byKey.TryGetValue(k, out have) && have.Key >= ts) continue;
                byKey[k] = new KeyValuePair<long, string>(ts, ln); if ((string)x["src"] == "rf") linkRf.Add(k);
            }
            var rfKeys = moving ? new HashSet<string>() : new HashSet<string>(RfCache.Snapshot().Where(kv => kv.Value.Key >= cut).Select(kv => kv.Key));
            var items = new List<Dictionary<string, object>>();
            var killed = new HashSet<string>();
            foreach (var kv in byKey)
            {
                var p = Aprs.Parse(kv.Value.Value); if (p == null || p.Lat == null) continue;
                if (p.Kill) { killed.Add(kv.Key); continue; }
                var item = p.ToItem(kv.Key, kv.Value.Key); item["src"] = rfKeys.Contains(kv.Key) || linkRf.Contains(kv.Key) ? "rf" : "is"; items.Add(item);   // 3.40: screens can hide APRS-IS
                WxCache.Attach(item, p, kv.Value.Key);   // 3.46.0: weather readings for the shared map
            }
            if (!moving && !fences) foreach (var o in Links.LinkedObjects())
            {
                string name = (Links.S2(o, "n") + "         ").Substring(0, 9), key = "obj:" + name.Trim(); if (Links.S2(o, "v").StartsWith("c:") || killed.Contains(key) || items.Any(x => (string)x["id"] == key)) continue;   // already heard, or removed
                var p = Aprs.Parse("LINKED>APDW18:;" + name + "*000000z" + ObjectBeacons.Position(new Dictionary<string, object> { { "lat", o["la"] }, { "lon", o["lo"] }, { "sym", o["sy"] } }) + Links.S2(o, "co"));
                if (p != null && p.Lat != null) { var it = p.ToItem(key, Convert.ToInt64(o["at"])); it["by"] = Links.S2(o, "f"); it["src"] = "rf"; items.Add(it); }
            }
            if (!moving) foreach (var o in ObjectBeacons.List())
            {
                object v; if (o.TryGetValue("paused", out v) && Convert.ToString(v) == "1") continue;
                string name = Convert.ToString(o.ContainsKey("name") ? o["name"] : ""), sym = Convert.ToString(o.ContainsKey("sym") ? o["sym"] : "/r");
                double la, lo; if (!double.TryParse(Convert.ToString(o["lat"], System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out la) || !double.TryParse(Convert.ToString(o["lon"], System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lo)) continue;
                string key = "obj:" + name.Trim(); items.RemoveAll(x => (string)x["id"] == key);
                var line = "ME>APDW18:;" + name.PadRight(9).Substring(0, 9) + "*000000z" + ObjectBeacons.Position(o) + Convert.ToString(o.ContainsKey("comment") ? o["comment"] : "");
                var p = Aprs.Parse(line);
                if (p != null && p.Lat != null) { var it = p.ToItem(key, now); it["own"] = true; it["sent"] = ObjectBeacons.SentAt(o); items.Add(it); }
            }
            foreach (var a in Adsb.Snapshot())
            {
                if (double.IsNaN(a.Lat) || (DateTime.UtcNow - a.PosTime).TotalSeconds > 90) continue;
                items.Add(new Dictionary<string, object> { { "id", "ac:" + a.Hex }, { "k", "a" }, { "name", string.IsNullOrEmpty(a.Call) ? a.Hex.ToUpperInvariant() : a.Call.Trim() },
                    { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) }, { "crs", a.Track }, { "spd", a.Speed < 0 ? -1 : (int)Math.Round(a.Speed * 1.852) }, { "alt", a.Alt == int.MinValue ? (object)null : a.Alt },
                    { "st", "/" }, { "sc", a.Cat == "A7" ? "X" : "^" }, { "emerg", !string.IsNullOrEmpty(a.Emerg) && a.Emerg != "none" }, { "ts", now }, { "last", Jobs.Epoch(a.Seen) }, { "icon", Adsb.IconName(a) }, { "rot", a.Track < 0 ? 0 : a.Track }, { "e", a.Ev } });
                if (!fences) MapIcons.AircraftLights(items[items.Count - 1], a.Ev);
            }
            items.AddRange(Drones.Items(fences));
            foreach (var v in Ais.Snapshot())
            {
                if (double.IsNaN(v.Lat) || (DateTime.UtcNow - v.Seen).TotalMinutes > 20) continue;
                items.Add(new Dictionary<string, object> { { "id", "ship:" + v.Mmsi }, { "k", "v" }, { "name", Ais.NameOf(v).Trim().Length == 0 ? v.Mmsi : Ais.NameOf(v).Trim() },
                    { "lat", Math.Round(v.Lat, 5) }, { "lon", Math.Round(v.Lon, 5) }, { "crs", v.Cog < 0 ? (v.Heading >= 0 && v.Heading < 360 ? v.Heading : -1) : (int)v.Cog }, { "spd", v.Sog < 0 ? -1 : (int)Math.Round(v.Sog * 1.852) },
                    { "st", "/" }, { "sc", "s" }, { "ts", now }, { "last", Jobs.Epoch(v.Seen) }, { "icon", "ship-" + MapIcons.ShipKind(v) }, { "rot", v.Heading >= 0 && v.Heading < 360 ? v.Heading : v.Cog >= 0 ? (int)v.Cog : 0 }, { "e", v.Ev } });
                string lb = "shlb-" + MapIcons.ShipKind(v); if (!fences && MapIcons.Has(lb + "-a")) items[items.Count - 1]["fl"] = new Dictionary<string, object> { { "wa", lb + "-a" }, { "wb", lb + "-b" } };   // light bars
                if (!fences && v.Status != 5) { var nv = "shnv-" + MapIcons.ShipKind(v) + (v.Sog > 0.5 && v.Status != 1 ? "-way" : "-still"); if (MapIcons.Has(nv)) items[items.Count - 1]["ov"] = new List<object> { nv };
                    string hb = nv == "shnv-hosp-way" ? "shhb-hosp" : nv == "shnv-wig-way" && v.Sog > 30 ? "shhb-wig" : ""; if (hb != "" && MapIcons.Has(hb)) items[items.Count - 1]["fl"] = new Dictionary<string, object> { { "wa", hb } }; }
            }
            if (!fences)
                foreach (var a in Ais.AtonEvs())
                {
                    var ll = a["ll"] as Dictionary<string, object>; object ch = null; if (ll != null) ll.TryGetValue("char", out ch);
                    int at = Convert.ToInt32(a["atype"]); bool virt = Convert.ToBoolean(a["virt"]);
                    string lc = virt ? null : !string.IsNullOrEmpty(Convert.ToString(ch)) ? Convert.ToString(ch) : Lights.Default(at);
                    var it = new Dictionary<string, object> { { "id", "aton:" + a["mmsi"] }, { "k", "n" }, { "name", Convert.ToString(a["name"]).Trim().Length > 0 ? Convert.ToString(a["name"]).Trim() : "Aid " + a["mmsi"] },
                        { "lat", a["lat"] }, { "lon", a["lon"] }, { "ts", now }, { "last", a["last"] }, { "icon", "aton-" + (at >= 0 && at < 32 ? at : 0) + (virt ? "-v" : "") }, { "e", a } };
                    var lamp = Lights.Char(lc); if (lamp != null) it["lamp"] = lamp;   // the Roku flashes it in this pattern
                    items.Add(it);
                }
            var me = Station.Pos();
            return new Dictionary<string, object> { { "ts", now }, { "name", Links.MyName ?? "" }, { "call", Station.Call() ?? "" },
                { "home", me == null ? null : new Dictionary<string, object> { { "lat", me["lat"] }, { "lon", me["lon"] } } }, { "items", items }, { "defaults", Defaults() }, { "clock", HttpServer.Clock }, { "utc", HttpServer.ClockUtc }, { "clocks", Settings.Get("clocks") ?? "" }, { "wx", Tempest.Summary() } };
        }

        // ---- the Roku channel: the channel's files with this station's address and PIN, as the zip Roku installs
        static readonly string[] RokuFiles = { "manifest", "source/main.brs", "components/MapScene.xml", "components/MapScene.brs", "components/Fetch.xml", "components/Fetch.brs", "images/icon_hd.png", "images/icon_fhd.png", "images/splash_fhd.png", "images/corner_l.png", "images/corner_r.png", "sounds/surf.mp3" };
        public static string AddressFor(string rokuIp)
        {
            var pick = Settings.Get("rokuHost"); if (!string.IsNullOrEmpty(pick)) return pick;   // chosen in Configuration
            var all = Addresses(); if (all.Count == 0) return "127.0.0.1";
            if (!string.IsNullOrEmpty(rokuIp)) { var pre = string.Join(".", rokuIp.Split('.').Take(3)) + "."; var same = all.FirstOrDefault(a => a.StartsWith(pre)); if (same != null) return same; }
            return all[0];
        }
        public static byte[] RokuZip(string rokuIp)
        {
            var me = Station.Pos();
            var cfg = new Dictionary<string, object> { { "host", AddressFor(rokuIp) }, { "port", Port }, { "pin", Pin }, { "defaults", Defaults() }, { "clock", HttpServer.Clock }, { "utc", HttpServer.ClockUtc } };
            if (me != null) { cfg["lat"] = me["lat"]; cfg["lon"] = me["lon"]; }
            using (var ms = new MemoryStream())
            {
                using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                {
                    foreach (var f in RokuFiles) { var b = HttpServer.Resource("roku/" + f); if (b == null) { Log.Write("Roku channel: " + f + " is missing from this build; left out"); continue; } var e = z.CreateEntry(f); using (var o = e.Open()) o.Write(b, 0, b.Length); }
                    var c = z.CreateEntry("config.json"); using (var o = c.Open()) { var b = Encoding.UTF8.GetBytes(Program.Json.Serialize(cfg)); o.Write(b, 0, b.Length); }
                }
                return ms.ToArray();
            }
        }
        // Install it on a Roku in developer mode: its installer page takes the zip (user rokudev, the developer password).
        public static string InstallRoku(string ip, string password)
        {
            if (string.IsNullOrWhiteSpace(ip)) throw new Exception("Type the Roku's IP address (Settings > Network > About on the Roku).");
            if (!On) throw new Exception("Turn on Share the map first: the Roku reads the map from it.");
            ip = ip.Trim(); Settings.Set("rokuIp", ip);
            Log.Write("Roku: installing CommsUnit Map on " + ip + "; it will read the map from " + AddressFor(ip) + ":" + Port);
            var zip = RokuZip(ip); string boundary = "----CommsUnit" + DateTime.UtcNow.Ticks.ToString("x");
            var body = new MemoryStream();
            Action<string> w = t => { var b = Encoding.UTF8.GetBytes(t); body.Write(b, 0, b.Length); };
            w("--" + boundary + "\r\nContent-Disposition: form-data; name=\"mysubmit\"\r\n\r\nInstall\r\n");
            w("--" + boundary + "\r\nContent-Disposition: form-data; name=\"archive\"; filename=\"commsunit-map.zip\"\r\nContent-Type: application/zip\r\n\r\n"); body.Write(zip, 0, zip.Length); w("\r\n--" + boundary + "--\r\n");
            var rq = (HttpWebRequest)WebRequest.Create("http://" + ip + "/plugin_install");
            rq.Method = "POST"; rq.ContentType = "multipart/form-data; boundary=" + boundary; rq.Timeout = 60000;
            rq.Credentials = new NetworkCredential("rokudev", password ?? ""); rq.PreAuthenticate = false; rq.AllowWriteStreamBuffering = true;
            var data = body.ToArray(); rq.ContentLength = data.Length;
            try
            {
                using (var o = rq.GetRequestStream()) o.Write(data, 0, data.Length);
                using (var r = (HttpWebResponse)rq.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream()))
                {
                    var page = sr.ReadToEnd();
                    if (page.Contains("Install Success") || page.Contains("Identical to previous version")) { Log.Write("Roku: CommsUnit Map installed on " + ip); return "Installed on the Roku. It reads the map from " + AddressFor(ip) + ":" + Port + ", opens now, and stays on the Roku's home screen."; }
                    var m = System.Text.RegularExpressions.Regex.Match(page, @"<font color=""red"">([^<]+)</font>");
                    throw new Exception(m.Success ? m.Groups[1].Value : "the Roku didn't say it installed");
                }
            }
            catch (WebException ex)
            {
                var hr = ex.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.Unauthorized) throw new Exception("The Roku refused the developer password.");
                throw new Exception("Couldn't reach the Roku's installer at " + ip + ". Is developer mode on? (" + ex.Message + ")");
            }
        }
    }

    // CommsUnit's own map icons as pictures (made from the page's own drawing code by tools/make_icons.py), for the
    // shared map and the Roku channel, which can't draw the page's icons themselves.
    // A light's flashing pattern from its published characteristic ("Fl G 4s", "Fl (2+1) R 6s", "VQ (6) + LFl W 10s",
    // "Mo (A) W 8s"): on and off times with colors, as the page's lightChar works it out. For the Roku, which can't run it.
    static class Lights
    {
        static readonly Dictionary<string, string> Col = new Dictionary<string, string> { { "W", "#FFF6D8" }, { "R", "#FF3B3B" }, { "G", "#2BDC5A" }, { "Y", "#FFD84A" }, { "Bu", "#4DA3FF" } };
        // The standard light for an AIS aid type (when the Light List doesn't have it), as the page's atonStyle.
        public static string Default(int t)
        {
            if (t == 24 || t == 13) return "Fl G 4s"; if (t == 25 || t == 14) return "Fl R 4s";
            if (t == 26 || t == 15) return "Fl (2+1) G 6s"; if (t == 27 || t == 16) return "Fl (2+1) R 6s";
            if (t == 20 || t == 9) return "VQ W"; if (t == 21 || t == 10) return "VQ (3) W 5s"; if (t == 22 || t == 11) return "VQ (6) + LFl W 10s"; if (t == 23 || t == 12) return "VQ (9) W 10s";
            if (t == 28 || t == 17) return "Fl (2) W 5s"; if (t == 29 || t == 18) return "Mo (A) W 8s"; if (t == 30 || t == 19) return "Fl Y 4s";
            if (t >= 5 && t <= 8) return "Fl W 4s"; if (t == 31) return "Fl W 10s";
            return "";
        }
        // -> {"p": period ms, "s": [[ms, "#color" or ""], ...]}, or null
        public static Dictionary<string, object> Char(string str)
        {
            var R = System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(str ?? "", @"\(\s*", "("), @"\s*\)", ")").Trim();
            if (R.Length == 0) return null;
            var k = System.Text.RegularExpressions.Regex.Match(R, @"^(Al\.?\s*)?(LFl|FFl|IVQ|IQ|UQ|VQ|Q|Fl|Iso|Oc|Mo|F|Al)(?![a-z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!k.Success) return null;
            string rest = R.Substring(k.Length), kind = k.Groups[2].Value.ToUpperInvariant();
            var gm = System.Text.RegularExpressions.Regex.Match(rest, @"^\s*\(([^)]*)\)"); string grp = gm.Success ? gm.Groups[1].Value : "";
            var pm = System.Text.RegularExpressions.Regex.Match(rest, @"\+\s*(LFl|Fl)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase); string plus = pm.Success ? pm.Groups[1].Value.ToUpperInvariant() : "";
            var perm = System.Text.RegularExpressions.Regex.Match(rest, @"(\d+(?:\.\d+)?)\s*s\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            double per = perm.Success ? double.Parse(perm.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * 1000 : 0;
            string cr = System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(rest, @"\([^)]*\)", " "), @"\+\s*(LFl|Fl)\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var cols = System.Text.RegularExpressions.Regex.Matches(cr, @"\b(W|R|G|Y|Bu)\b").Cast<System.Text.RegularExpressions.Match>().Select(x => x.Value == "Bu" ? "Bu" : x.Value.ToUpperInvariant()).ToList();
            if (cols.Count == 0) cols.Add("W");
            bool alt = k.Groups[1].Success && k.Groups[1].Value.Length > 0 || kind == "AL";
            var seq = new List<object[]>(); int ci = 0;
            Func<string> col = () => Col[cols[alt ? (ci++ % cols.Count) : 0]];
            Action<double> on = ms => seq.Add(new object[] { ms, col() }), off = ms => seq.Add(new object[] { ms, "" });
            Func<double> used = () => seq.Sum(x => (double)x[0]);
            Func<double, double> fill = p => { var u = used(); if (p > u) off(p - u); return Math.Max(p, u); };
            double period;
            var USCG = new Dictionary<string, double[]> { { "FL||2500", new[] { .3, 2.2 } }, { "FL||4000", new[] { .4, 3.6 } }, { "FL||6000", new[] { .6, 5.4 } }, { "FL|2+1|6000", new[] { .3, .4, .3, 1.2, .3, 3.5 } },
                { "FL|2|5000", new[] { .4, .6, .4, 3.6 } }, { "FL|2|6000", new[] { 1.0, 1, 1, 3 } }, { "ISO||6000", new[] { 3.0, 3 } }, { "MO|A|8000", new[] { .4, .6, 2, 5 } } };
            double[] spec;
            if (!alt && USCG.TryGetValue(kind + "|" + grp.Replace(" ", "").ToUpperInvariant() + "|" + per.ToString(System.Globalization.CultureInfo.InvariantCulture), out spec))
            { for (int i = 0; i < spec.Length; i++) { if (i % 2 == 1) off(spec[i] * 1000); else on(spec[i] * 1000); } period = per; }
            else if (kind == "F") { on(1000); period = 1000; }
            else if (kind == "ISO") { period = per > 0 ? per : 4000; on(period / 2); off(period / 2); }
            else if (kind == "OC")
            {
                period = per > 0 ? per : 4000; int n; if (!int.TryParse(grp, out n) || n < 1) n = 1; double dark = Math.Min(1000, period / (n * 3));
                for (int i = 0; i < n; i++) { off(dark); if (i < n - 1) on(dark); }
                on(period - used());
            }
            else if (kind == "MO")
            {
                var M = new Dictionary<string, string> { { "A", ".-" }, { "B", "-..." }, { "C", "-.-." }, { "D", "-.." }, { "E", "." }, { "F", "..-." }, { "G", "--." }, { "H", "...." }, { "I", ".." }, { "J", ".---" }, { "K", "-.-" }, { "L", ".-.." }, { "M", "--" }, { "N", "-." }, { "O", "---" }, { "P", ".--." }, { "Q", "--.-" }, { "R", ".-." }, { "S", "..." }, { "T", "-" }, { "U", "..-" }, { "V", "...-" }, { "W", ".--" }, { "X", "-..-" }, { "Y", "-.--" }, { "Z", "--.." } };
                string code; if (!M.TryGetValue((grp.Length > 0 ? grp : "A").Trim().ToUpperInvariant(), out code)) code = ".-";
                for (int i = 0; i < code.Length; i++) { if (i > 0) off(600); on(code[i] == '.' ? 400 : 2000); }
                period = fill(per > 0 ? per : 8000);
            }
            else if (kind == "Q" || kind == "VQ" || kind == "UQ" || kind == "IQ" || kind == "IVQ")
            {
                double cyc = kind == "VQ" || kind == "IVQ" ? 500 : kind == "UQ" ? 250 : 1000, f = cyc * 0.3; int n; int.TryParse(grp, out n);
                if (n == 0 && per == 0 && !kind.StartsWith("I")) { on(f); off(cyc - f); period = cyc; }
                else
                {
                    int cnt = n > 0 ? n : Math.Max(3, (int)Math.Round(((per > 0 ? per : 10000) * 0.6) / cyc, MidpointRounding.AwayFromZero));
                    for (int i = 0; i < cnt; i++) { on(f); off(cyc - f); }
                    if (plus == "LFL") { on(2000); off(500); }
                    period = fill(per > 0 ? per : cnt * cyc + 3000);
                }
            }
            else
            {
                bool comp = grp.Contains("+");
                var groups = comp ? grp.Split('+').Select(x => { int v; return int.TryParse(x.Trim(), out v) && v > 0 ? v : 1; }).ToList() : new List<int> { (int.TryParse(grp.Trim(), out ci) && ci > 0 ? ci : 1) };
                ci = 0;
                bool single = !comp && groups[0] == 1;
                double fl = kind == "LFL" ? 2000 : single ? Math.Max(300, Math.Min(1000, (per > 0 ? per : 4000) * .1)) : comp ? 300 : 400, gap = comp ? 400 : 600;
                for (int gi = 0; gi < groups.Count; gi++) { if (gi > 0) off(1200); for (int i = 0; i < groups[gi]; i++) { if (i > 0) off(gap); on(fl); } }
                if (alt && cols.Count > 1 && grp.Length == 0) { double half = (per > 0 ? per : 2000) / 2; off(Math.Max(300, half - fl)); on(fl); }
                period = fill(per > 0 ? per : 4000);
            }
            return new Dictionary<string, object> { { "p", (int)Math.Round(period) }, { "s", seq.Select(x => new object[] { (int)Math.Round((double)x[0]), x[1] }).ToList() } };
        }
    }

    static class MapIcons
    {
        static Dictionary<string, byte[]> files; static Dictionary<string, object> tables;
        static readonly object gate = new object();
        static void Load()
        {
            lock (gate)
            {
                if (files != null) return;
                var f = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                try
                {
                    using (var z = new System.IO.Compression.ZipArchive(new MemoryStream(HttpServer.Resource("icons.zip")), System.IO.Compression.ZipArchiveMode.Read))
                        foreach (var e in z.Entries) using (var st = e.Open()) using (var ms = new MemoryStream()) { st.CopyTo(ms); f[e.Name] = ms.ToArray(); }
                }
                catch (Exception ex) { Log.Write("Map icons: " + ex.Message); }
                files = f;
                try { tables = Program.Json.DeserializeObject(Encoding.UTF8.GetString(f["ships.json"])) as Dictionary<string, object>; } catch { tables = new Dictionary<string, object>(); }
            }
        }
        // The Roku's light layers for an aircraft (from what the page was sent about it): landing lights by what it's
        // doing (as the page decides), and the strobe, beacon and wig-wag pictures it flashes.
        public static void AircraftLights(Dictionary<string, object> it, Dictionary<string, object> ev)
        {
            if (ev == null) return;
            string icon = Convert.ToString(it["icon"]); var m = System.Text.RegularExpressions.Regex.Match(icon, @"^ac-(.+)-[a-z]+$"); if (!m.Success) return;
            string fam = m.Groups[1].Value;
            Func<string, double?> num = k => { object v; return ev.TryGetValue(k, out v) && v != null ? (double?)Convert.ToDouble(v) : null; };
            double? alt = num("alt"), vr = num("vr"), spd = num("spd"); object gv; ev.TryGetValue("gnd", out gv);
            bool heli = Has("acll-" + fam + "-heli") && !Has("acll-" + fam + "-on");
            bool gnd = (gv is bool && (bool)gv) || (gv == null && alt.HasValue && alt.Value == 0);
            string mode = null;
            if (fam == "drone" || fam == "glider" || fam == "balloon") mode = null;
            else if (gnd) mode = (spd ?? 0) >= 3 && !heli ? "taxi" : null;
            else if (!alt.HasValue || alt.Value >= 10000) mode = null;
            else if (heli) mode = alt.Value < 1000 && (!spd.HasValue || spd.Value < 60) ? "heli" : null;
            else mode = alt.Value < 2500 && vr.HasValue && vr.Value <= -300 ? "final" : "on";
            if (mode != null && Has("acll-" + fam + "-" + mode)) it["ov"] = new List<object> { "acll-" + fam + "-" + mode };
            var fl = new Dictionary<string, object>();
            if (Has("acst-" + fam)) fl["st"] = "acst-" + fam;
            if (Has("acbc-" + fam)) fl["bc"] = "acbc-" + fam;
            if (mode == "final" && Has("acww-" + fam + "-a")) { fl["wa"] = "acww-" + fam + "-a"; fl["wb"] = "acww-" + fam + "-b"; }
            if (fl.Count > 0) it["fl"] = fl;
        }
        public static byte[] Get(string name) { Load(); byte[] b; return files.TryGetValue(name + ".png", out b) ? b : null; }
        public static bool Has(string name) { Load(); return files.ContainsKey(name + ".png"); }
        static IEnumerable<string> List(string k) { Load(); object v; return tables.TryGetValue(k, out v) && v is System.Collections.IEnumerable ? ((System.Collections.IEnumerable)v).Cast<object>().Select(x => Convert.ToString(x)) : new string[0]; }
        static string Map(string k, string key) { Load(); object v; var d = tables.TryGetValue(k, out v) ? v as Dictionary<string, object> : null; object r; return d != null && d.TryGetValue(key, out r) ? Convert.ToString(r) : null; }
        // An APRS symbol: the page's picture of it, turned to the course for vehicles and aircraft symbols.
        public static void ForSymbol(Dictionary<string, object> it, string t, string c, int course)
        {
            string tab = t == "/" ? "/" : "\\";   // overlays use the alternate table's picture, as the page does
            string name = string.Format("sym-{0:x2}-{1:x2}", (int)tab[0], c.Length > 0 ? (int)c[0] : 0x2f);
            if (Has(name)) it["icon"] = name;
            string key = tab + c;
            if (course >= 0 && (List("vehSym").Contains(key) || List("apacSym").Contains(key))) it["rot"] = course;
            // 3.71.0: canoes, boats, ATVs and snowmobiles turn too, once they move, as on the page
            object sp; if (course >= 0 && List("aprsTurn").Contains(key) && it.TryGetValue("spd", out sp) && sp != null && Convert.ToDouble(sp) >= 3) it["rot"] = course;
            // 3.44.3: a repeater tower's lights flash on the TV too: the white strobe by day, the red beacons at night
            if (key == "/r" && it.ContainsKey("lat") && Has("twr-night") && Has("twr-day"))
            {
                bool night = Sun.IsNight(Convert.ToDouble(it["lat"]), Convert.ToDouble(it["lon"]), DateTime.UtcNow);
                it["fl"] = night ? new Dictionary<string, object> { { "bc", "twr-night" } } : new Dictionary<string, object> { { "st", "twr-day" } };
            }
        }
        // 3.48.0: Coast Guard ships by class (icebreaker, buoy tender, cutter), from the page's lists (CG_MMSI, CG_CLASS) and your ship tags.
        public static bool IsCg(string mmsi, string n, int type)
        {
            if (Map("cgMmsi", mmsi ?? "") != null || System.Text.RegularExpressions.Regex.IsMatch(n, @"^USCG|COAST ?GUARD|^CG ?\d{3,}")) return true;
            return System.Text.RegularExpressions.Regex.IsMatch(n, @"^CGC?\b[ .-]*[A-Z]") && (type <= 0 || type == 35 || type == 55 || type >= 90 || Map("cgClass", CgBare(n)) != null);
        }
        // A ship that says it's medical transport, or the Navy's hospital ships
        public static bool IsHosp(string mmsi, string n, int t) { return t == 58 || mmsi == "367816000" || (System.Text.RegularExpressions.Regex.IsMatch(n, @"^(USNS )?(MERCY|COMFORT)\b") && (t == 35 || n.StartsWith("USNS"))); }
        static string CgBare(string n) { return System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " "), @"^((USCGC?|CGC?|COAST ?GUARD)\b[ ./-]*)+", "").Trim(); }
        static string CgKind(string mmsi, string n)
        {
            string w = Ais.ShipClassWord(mmsi, n);
            if (w == "icebreaker") return "cgIce"; if (w == "tender" || w == "buoytender") return "cgBuoy"; if (w == "cutter") return "cg";
            return Map("cgMmsi", mmsi ?? "") ?? Map("cgClass", CgBare(n)) ?? "cg";
        }
        public static string ShipKind(Ship v)
        {
            var mk = Ais.KindOf(v); if (mk != null && mk != "wsfA") return mk;   // 3.59.0: your own type for it (a ferry keeps its own class below)
            string n = (v.Name ?? "").ToUpperInvariant().Trim(); string kn = System.Text.RegularExpressions.Regex.Replace(n, @"^((M/?V)\b[ ./-]*)+", "").Trim();
            // Washington State Ferries
            bool wsf = List("wsfMmsi").Contains(v.Mmsi);
            if (!wsf && !(v.Type > 0 && (v.Type < 60 || v.Type >= 70)))
            {
                string w = System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " "); bool tagged = w.StartsWith("WSF");
                w = System.Text.RegularExpressions.Regex.Replace(w, @"^((WSF|M/?V)\b[ ./-]*)+", "").Trim();
                wsf = List("wsf").Contains(w) || (tagged && w.Length > 0);
            }
            if (wsf) { string w = System.Text.RegularExpressions.Regex.Replace(n, @"^((WSF|M/?V)\b[ ./-]*)+", "").Trim(); return List("wsfTwo").Contains(w) ? "wsfB" : "wsfA"; }
            var kt = Map("ktMmsi", v.Mmsi) ?? Map("ktFerry", kn); if (kt != null) return kt;
            if (mk != null) return mk;
            int t = v.Type;
            if (IsCg(v.Mmsi, n, t) || Ais.ShipTag(v.Mmsi, n) == "cg") return CgKind(v.Mmsi, n);
            var tag = Ais.ShipTag(v.Mmsi, n); if (tag == "fire" || tag == "law" || tag == "sar") return tag; if (tag == "med") return "hosp";
            if (t == 55) return "law"; if (t == 51) return "sar";
            if (IsHosp(v.Mmsi, n, t)) return "hosp";
            if (t == 36 || v.Status == 8) return "sail";
            if (t >= 70 && t < 80) return "cargo"; if (t >= 80 && t < 90) return "tanker"; if (t >= 60 && t < 70) return "pass";
            if (t == 52 || t == 31 || t == 32) return "tug"; if (t == 30) return "fish"; if (t == 37) return "pleasure";
            if (t >= 40 && t < 50) return "hsc"; if (t == 50) return "pilot"; if (t == 35) return "mil"; if (t == 33) return "dredge";
            if (t >= 20 && t < 30) return "wig";
            return "other";
        }
    }

    // ---------------------------------------------------------------- Geofences (3.17)
    // Zones on the map (a circle, a drawn area, or one of the drawings on the map) and what to watch in them. Checked
    // every 10 seconds on the host, so they work with no window open and as the Windows service. Alerts on entering,
    // leaving, or staying longer than a set time: in the window (with a sound), to linked stations, and by APRS message.
    static partial class Geofences
    {
        static readonly object gate = new object();
        static Timer timer;
        // What's known about one thing and one zone: in or out, since when, whether "stays too long" was sent, and when it was last heard.
        class Spot { public bool In, Told; public long Since, Seen; }
        static readonly Dictionary<string, Spot> spots = new Dictionary<string, Spot>();
        static readonly List<Dictionary<string, object>> log = new List<Dictionary<string, object>>();
        static string LogPath { get { return Path.Combine(Program.AppDataDir, "geofence-log.json"); } }
        public static void Init()
        {
            try { if (File.Exists(LogPath)) { var l = Program.Json.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(LogPath)); if (l != null) log.AddRange(l); } } catch (Exception qx) { Noticed.Note(qx); }
            timer = new Timer(_ => { try { Check(); } catch (Exception ex) { Log.Write("Geofences: " + ex.Message); } }, null, 15000, 2000);
        }
        public static List<Dictionary<string, object>> List()
        {
            try { return Program.Json.Deserialize<List<Dictionary<string, object>>>(Settings.Get("geofences") ?? "[]") ?? new List<Dictionary<string, object>>(); }
            catch { return new List<Dictionary<string, object>>(); }
        }
        static string S(Dictionary<string, object> o, string k) { object v; return o != null && o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static double D(Dictionary<string, object> o, string k) { double d; double.TryParse(S(o, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d); return d; }
        static bool B(Dictionary<string, object> o, string k) { return S(o, k) == "True" || S(o, k) == "true"; }
        public static Dictionary<string, object> Status()
        {
            var linked = Linked(); bool can = Links.On;
            lock (gate) return new Dictionary<string, object> { { "linked", linked }, { "linking", can }, { "fences", List() }, { "log", log.AsEnumerable().Reverse().Take(100).ToList() },
                { "inside", spots.Where(x => x.Value.In).Select(x => x.Key).ToList() } };
        }
        public static void Save(Dictionary<string, object> f)
        {
            var l = List(); string id = S(f, "id"); if (id == "") { id = Guid.NewGuid().ToString("N").Substring(0, 10); f["id"] = id; }
            if (S(f, "name").Trim() == "") throw new Exception("Give the geofence a name.");
            l.RemoveAll(x => S(x, "id") == id); l.Add(f);
            Settings.Set("geofences", Program.Json.Serialize(l));
            lock (gate) { foreach (var k in spots.Keys.Where(k => k.StartsWith(id + "|")).ToList()) spots.Remove(k); quietNew[id] = true; quietApart[id] = true; }   // start fresh: no alert for what's already inside
            Tell(id, f);
            Events.Publish(new Dictionary<string, object> { { "type", "geofences" } });
        }
        public static void Delete(string id)
        {
            var l = List(); l.RemoveAll(x => S(x, "id") == id); Settings.Set("geofences", Program.Json.Serialize(l)); Tell(id, null);
            Events.Publish(new Dictionary<string, object> { { "type", "geofences" } });
        }
        public static void ClearLog() { lock (gate) log.Clear(); try { File.Delete(LogPath); } catch (Exception qx) { Noticed.Note(qx); } Events.Publish(new Dictionary<string, object> { { "type", "geofences" } }); }

        // The zone's outline: a circle (center and radius), its own points, or a drawing on the map by its object's name.
        static List<double[]> Outline(Dictionary<string, object> f, List<Dictionary<string, object>> items, out bool circle, out double clat, out double clon, out double rM)
        {
            circle = false; clat = clon = rM = 0; string kind = S(f, "kind");
            if (kind == "circle") { circle = true; clat = D(f, "lat"); clon = D(f, "lon"); rM = D(f, "r"); return null; }
            if (kind == "poly") { var pts = f["pts"] as System.Collections.IEnumerable; return pts == null ? null : pts.Cast<object>().Select(p => ((System.Collections.IEnumerable)p).Cast<object>().Select(x => Convert.ToDouble(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList(); }
            if (kind == "drawing")
            {
                var it = items.FirstOrDefault(x => S(x, "k") == "o" && S(x, "name").Equals(S(f, "obj"), StringComparison.OrdinalIgnoreCase) && x.ContainsKey("shapes"));
                if (it == null) return null;
                var sh = ((System.Collections.IEnumerable)it["shapes"]).Cast<Dictionary<string, object>>().FirstOrDefault(); if (sh == null) return null;
                return ((System.Collections.IEnumerable)sh["pts"]).Cast<object>().Select(p => ((System.Collections.IEnumerable)p).Cast<object>().Select(x => Convert.ToDouble(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList();
            }
            return null;
        }
        static bool In(double lat, double lon, List<double[]> poly)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i][0] > lat) != (poly[j][0] > lat) && lon < (poly[j][1] - poly[i][1]) * (lat - poly[i][0]) / (poly[j][0] - poly[i][0]) + poly[i][1]) c = !c;
            return c;
        }
        static double Meters(double la1, double lo1, double la2, double lo2)
        {
            double r = Math.PI / 180, a = Math.Pow(Math.Sin((la2 - la1) * r / 2), 2) + Math.Cos(la1 * r) * Math.Cos(la2 * r) * Math.Pow(Math.Sin((lo2 - lo1) * r / 2), 2);
            return 6371000 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }
        // What the fence watches: kinds (stations, objects, aircraft, ships) and, optionally, a list of names or calls (* wildcards).
        // Tactical names (CALL,Name[,symbol] lines, as in Configuration)
        static string TactOf(string call)
        {
            foreach (var l in (Settings.Get("tactical") ?? "").Split('\n'))
            {
                var f = System.Text.RegularExpressions.Regex.Replace(l, @"[\s,]+private\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Split(',');
                if (f.Length >= 2 && f[0].Trim().ToUpperInvariant() == call) return f[1].Trim();
            }
            return null;
        }
        static bool Watches(Dictionary<string, object> f, Dictionary<string, object> it)
        {
            string k = S(it, "k"), kinds = S(f, "kinds"); if (kinds == "") kinds = "s";
            if (!kinds.Contains(k)) return false;
            if (S(it, "own") == "True" && k == "o" && S(f, "obj") != "" && S(it, "name").Equals(S(f, "obj"), StringComparison.OrdinalIgnoreCase)) return false;   // not the zone's own drawing
            var who = S(f, "who").Split(new[] { ',', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (who.Length == 0) return true;
            string name = S(it, "name").ToUpperInvariant(), tact = TactOf(name);
            foreach (var w in who)
            {
                var rx = "^" + System.Text.RegularExpressions.Regex.Escape(w.Trim().ToUpperInvariant()).Replace("\\*", ".*") + "$";
                if (System.Text.RegularExpressions.Regex.IsMatch(name, rx) || (tact != null && System.Text.RegularExpressions.Regex.IsMatch(tact.ToUpperInvariant(), rx))) return true;
            }
            return false;
        }
        // 3.52.0. Aircraft, drones and ships are looked at every 2 seconds, stations and objects every 10.
        const double OutM = 50, OutFt = 200;             // how far outside something has to be before it has left
        const long Settle = 60000, SettleShips = 360000;  // after CommsUnit starts, what's heard first is only noted. A moored ship reports every 3 to 6 minutes.
        const long Forget = 600000, ForgetAprs = 86400000; // gone quiet for longer than this, it starts over
        static readonly Dictionary<string, bool> quietNew = new Dictionary<string, bool>(), quietApart = new Dictionary<string, bool>();   // just saved: the next look (at moving things, and at APRS) only notes what's there
        static readonly Dictionary<string, List<double[]>> drawn = new Dictionary<string, List<double[]>>();   // outlines that follow a drawing on the map
        static long started, slowAt, shipsQuietTo, shipsAt, linkQuietTo; static int checking;
        // 3.80.0: a link came up and everything on the other unit's map arrives at once: note it without alerts.
        public static void Settling() { Interlocked.Exchange(ref linkQuietTo, Mono.Ms + 10000); }
        static void Check()
        {
            if (Interlocked.Exchange(ref checking, 1) == 1) return;
            try
            {
                long now = Mono.Ms; if (started == 0) started = now;
                lock (gate) foreach (var k in spots.Where(x => now - x.Value.Seen > (Moves(x.Key) ? Forget : ForgetAprs)).Select(x => x.Key).ToList()) spots.Remove(k);
                var fences = List().Concat(Linked().Where(f => B(f, "alert"))).Where(f => S(f, "off") != "True").ToList();   // 3.96.0: a linked station's, when alerts for it are on here if (fences.Count == 0) return;
                bool slow = now - slowAt >= 9500; if (slow) slowAt = now;
                if (!slow && !fences.Any(f => S(f, "kinds").IndexOfAny(new[] { 'a', 'v', 'd' }) >= 0)) return;
                var items = ((System.Collections.IEnumerable)MapShare.Items(true, !slow)["items"]).Cast<Dictionary<string, object>>().ToList();
                // When the ship feed comes back after an outage, every ship at the dock is "new" again: note them without alerts.
                if (items.Any(x => S(x, "k") == "v")) { if (now - shipsAt > Settle) shipsQuietTo = now + SettleShips; shipsAt = now; }
                foreach (var f in fences) Look(f, items, slow, now);
            }
            finally { Interlocked.Exchange(ref checking, 0); }
        }
        static bool Moves(string key) { int i = key.IndexOf('|') + 1; return string.CompareOrdinal(key, i, "ac:", 0, 3) == 0 || string.CompareOrdinal(key, i, "dr:", 0, 3) == 0 || string.CompareOrdinal(key, i, "ship:", 0, 5) == 0; }
        static void Look(Dictionary<string, object> f, List<Dictionary<string, object>> items, bool slow, long now)
        {
            string id = S(f, "id"); bool circle; double clat, clon, rM; List<double[]> poly;
            if (S(f, "kind") == "drawing" && !slow) { circle = false; clat = clon = rM = 0; drawn.TryGetValue(id, out poly); }
            else { poly = Outline(f, items, out circle, out clat, out clon, out rM); if (S(f, "kind") == "drawing") drawn[id] = poly; }
            if (!circle && (poly == null || poly.Count < 3)) return;
            int dwellMin = (int)D(f, "dwell"); double limit = D(f, "maxAlt");
            bool hush, hushAprs; lock (gate) { hush = quietNew.Remove(id); hushAprs = slow && quietApart.Remove(id); }
            foreach (var it in items.Where(x => Watches(f, x)))
            {
                string kind = S(it, "k"), key = id + "|" + S(it, "id"); double lat = D(it, "lat"), lon = D(it, "lon");
                bool moves = kind == "a" || kind == "d" || kind == "v", was; Spot sp;
                lock (gate) { spots.TryGetValue(key, out sp); was = sp != null && sp.In; }
                double off = circle ? Math.Max(0, Meters(lat, lon, clat, clon) - rM) : In(lat, lon, poly) ? 0 : EdgeMeters(lat, lon, poly);
                bool isIn = off <= (was ? OutM : 0);
                if (isIn && limit > 0 && (kind == "a" || kind == "d")) { double? alt = AltOf(it); if (alt != null && alt.Value > limit + (was ? OutFt : 0)) isIn = false; }   // no altitude heard: it counts as low
                string say = null, stay = null;
                lock (gate)
                {
                    if (sp == null)
                    {
                        spots[key] = sp = new Spot { In = isIn, Since = now };
                        // A helicopter low behind a hill can already be in the zone when it's first heard.
                        bool quiet = !moves || hush || now < Interlocked.Read(ref linkQuietTo) || now - started < (kind == "v" ? SettleShips : Settle) || (kind == "v" && now < shipsQuietTo);
                        if (isIn && !quiet && B(f, "onEnter")) say = "first heard inside";
                    }
                    else if (sp.In != isIn)
                    {
                        sp.In = isIn; sp.Since = now; sp.Told = false;
                        if (B(f, isIn ? "onEnter" : "onLeave") && !(moves ? hush : hushAprs)) say = isIn ? "entered" : "left";
                    }
                    sp.Seen = now;
                    if (isIn && dwellMin > 0 && !sp.Told && now - sp.Since >= dwellMin * 60000L) { sp.Told = true; stay = "has been in for " + dwellMin + " min"; }
                }
                if (say != null) Alert(f, it, say);
                if (stay != null) Alert(f, it, stay);
            }
        }
        // A drone first shown by its radio address now has an ID: the same visit goes on under the new name (3.53.0). The old name's
        // entry stays until it's forgotten, in case a check with it is under way.
        public static void Renamed(string old, string now)
        {
            lock (gate)
                foreach (var kv in spots.Where(x => x.Key.EndsWith("|" + old)).ToList())
                {
                    string to = kv.Key.Substring(0, kv.Key.Length - old.Length) + now;
                    if (!spots.ContainsKey(to)) spots[to] = new Spot { In = kv.Value.In, Told = kv.Value.Told, Since = kv.Value.Since, Seen = kv.Value.Seen };
                }
        }
        static double? AltOf(Dictionary<string, object> it)
        {
            object e, g, a; var ev = it.TryGetValue("e", out e) ? e as Dictionary<string, object> : null;
            if (ev != null && ev.TryGetValue("gnd", out g) && g is bool && (bool)g) return 0;
            if (!it.TryGetValue("alt", out a) || a == null) return null;
            return Convert.ToDouble(a, System.Globalization.CultureInfo.InvariantCulture);
        }
        // Meters to the nearest side of an area, on a flat map around the point (zones are small enough for that).
        static double EdgeMeters(double lat, double lon, List<double[]> pts)
        {
            double kLat = 111320, kLon = 111320 * Math.Cos(lat * Math.PI / 180), best = double.MaxValue;
            for (int i = 0; i < pts.Count; i++)
            {
                var p = pts[i]; var q = pts[(i + 1) % pts.Count];
                double px = (p[1] - lon) * kLon, py = (p[0] - lat) * kLat, vx = (q[1] - lon) * kLon - px, vy = (q[0] - lat) * kLat - py, len = vx * vx + vy * vy;
                double t = len == 0 ? 0 : Math.Min(1, Math.Max(0, -(px * vx + py * vy) / len)), cx = px + t * vx, cy = py + t * vy;
                best = Math.Min(best, Math.Sqrt(cx * cx + cy * cy));
            }
            return best;
        }
        static void Alert(Dictionary<string, object> f, Dictionary<string, object> it, string what)
        {
            string who = S(it, "name"), zone = S(f, "name");
            bool drone = S(it, "k") == "d"; string text = (drone ? "Drone " : "") + who + " " + what + " " + zone;
            var e = new Dictionary<string, object> { { "ts", Jobs.Now() }, { "fence", S(f, "id") }, { "zone", zone }, { "who", who }, { "what", what }, { "text", text }, { "lat", it["lat"] }, { "lon", it["lon"] }, { "item", S(it, "id") }, { "sound", B(f, "sound") } };
            lock (gate) { log.Add(e); if (log.Count > 500) log.RemoveRange(0, log.Count - 500); try { File.WriteAllText(LogPath, Program.Json.Serialize(log)); } catch (Exception qx) { Noticed.Note(qx); } }
            Log.Write("Geofence: " + text);
            Events.Publish(new Dictionary<string, object> { { "type", "geofence" }, { "alert", e } });
            if (B(f, "linked")) try { if (Links.Enabled) Links.SendChat("*", "Geofence: " + text); } catch (Exception ex) { Log.Write("Geofence: couldn't tell linked stations: " + ex.Message); }
            var to = S(f, "aprs").Trim().ToUpperInvariant();
            if (to.Length > 0 && !drone)   // nothing about a drone goes out by APRS
                try { var me = Station.Call(); if (me != null) MsgHost.Outbox.Add(me, to, ("Geofence: " + text).Substring(0, Math.Min(67, ("Geofence: " + text).Length)), MsgHost.IsReady ? "is" : "rf"); }
                catch (Exception ex) { Log.Write("Geofence: couldn't queue the APRS message: " + ex.Message); }
        }
    }

    // Position history for playback: everything heard on the map, kept for historyDays (default 7) in daily files.
    // Lines: ms <tab> key <tab> data. key is the map's key: a callsign, "obj:NAME", "ac:HEX" or "sh:MMSI".
    // APRS keeps the raw packet; aircraft and ships keep a sampled position (every 15 and 30 seconds).
    static class History
    {
        static readonly object gate = new object();
        static readonly List<string> pending = new List<string>();
        static readonly Dictionary<string, long> lastAt = new Dictionary<string, long>();
        static readonly Dictionary<string, string> lastLine = new Dictionary<string, string>();
        static Timer timer; static DateTime pruned = DateTime.MinValue;
        public static string Dir { get { return Path.Combine(Program.AppDataDir, "history"); } }
        public static int Days { get { int d; return int.TryParse(Settings.Get("historyDays"), out d) && d >= 1 && d <= 90 ? d : 7; } }
        public static void Init() { try { Directory.CreateDirectory(Dir); } catch (Exception qx) { Noticed.Note(qx); } timer = new Timer(_ => Flush(), null, 5000, 5000); }
        static void Put(long ms, string key, string data)
        {
            if (Demo.Playing || string.IsNullOrEmpty(key)) return;
            lock (gate) { pending.Add(ms + "\t" + key.Replace("\t", " ") + "\t" + data.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ")); if (pending.Count > 50000) pending.RemoveRange(0, 10000); }
        }
        public static void Aprs(string line, long ms)
        {
            if (string.IsNullOrEmpty(line)) return;
            string k = IsCache.Key(line); if (k == null) return;
            string info = line.Substring(line.IndexOf(':') + 1);
            lock (gate) { string prev; long t; if (lastLine.TryGetValue(k, out prev) && prev == info && lastAt.TryGetValue(k, out t) && ms - t < 60000) return; lastLine[k] = info; lastAt[k] = ms; }
            Put(ms, k, "a " + line);
        }
        public static void Sample(string key, long ms, int everyMs, Dictionary<string, object> d)
        {
            lock (gate) { long t; if (lastAt.TryGetValue(key, out t) && ms >= t && ms - t < everyMs) return; lastAt[key] = ms; }
            Put(ms, key, "j " + Program.Json.Serialize(d));
        }
        static string FileFor(DateTime utcDay) { return Path.Combine(Dir, utcDay.ToString("yyyy-MM-dd") + ".tsv"); }
        static void Flush()
        {
            List<string> l; lock (gate) { if (pending.Count == 0) { Prune(); return; } l = new List<string>(pending); pending.Clear(); if (lastAt.Count > 200000) { lastAt.Clear(); lastLine.Clear(); } }
            try
            {
                Directory.CreateDirectory(Dir);
                foreach (var g in l.GroupBy(x => new DateTime(1970, 1, 1).AddMilliseconds(long.Parse(x.Substring(0, x.IndexOf('\t')))).Date))
                    File.AppendAllLines(FileFor(g.Key), g, Encoding.UTF8);
            }
            catch (Exception ex) { Log.Write("History: " + ex.Message); }
            Prune();
        }
        static void Prune()
        {
            if ((DateTime.UtcNow - pruned).TotalHours < 6) return; pruned = DateTime.UtcNow;
            try { var cut = DateTime.UtcNow.Date.AddDays(-Days); foreach (var f in Directory.GetFiles(Dir, "*.tsv")) { DateTime d; if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) && d < cut) File.Delete(f); } }
            catch (Exception qx) { Noticed.Note(qx); }
        }
        // Entries for the given keys between from and to (ms), oldest first, at most max.
        public static Dictionary<string, object> Query(HashSet<string> keys, long from, long to, int max)
        {
            Flush();
            var outl = new List<object>(); long oldest = 0; bool cut = false;
            try
            {
                var files = Directory.Exists(Dir) ? Directory.GetFiles(Dir, "*.tsv").OrderBy(x => x).ToList() : new List<string>();
                if (files.Count > 0) { DateTime d0; if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(files[0]), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d0)) oldest = (long)(d0 - new DateTime(1970, 1, 1)).TotalMilliseconds; }
                var e0 = new DateTime(1970, 1, 1);
                foreach (var f in files)
                {
                    DateTime d; if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) continue;
                    long dStart = (long)(d - e0).TotalMilliseconds, dEnd = dStart + 86400000;
                    if (dEnd < from || dStart > to) continue;
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var rd = new StreamReader(fs, Encoding.UTF8))
                    {
                        string ln;
                        while ((ln = rd.ReadLine()) != null)
                        {
                            int a = ln.IndexOf('\t'); if (a < 0) continue; int b = ln.IndexOf('\t', a + 1); if (b < 0) continue;
                            string key = ln.Substring(a + 1, b - a - 1); if (keys != null && !keys.Contains(key)) continue;
                            long ms; if (!long.TryParse(ln.Substring(0, a), out ms) || ms < from || ms > to) continue;
                            outl.Add(new object[] { ms, key, ln.Substring(b + 1) });
                            if (outl.Count >= max) { cut = true; break; }
                        }
                    }
                    if (cut) break;
                }
            }
            catch (Exception ex) { Log.Write("History: " + ex.Message); }
            return new Dictionary<string, object> { { "entries", outl }, { "oldest", oldest }, { "days", Days }, { "cut", cut } };
        }
    }
}
