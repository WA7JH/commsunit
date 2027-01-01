// CommsUnit. My maps: gets a map of an area with one button, keeps it up to date, and shares maps between linked CommsUnits.
//
// The area is cut from Protomaps' daily map of the world with their own free program, pmtiles. A map is replaced about once a month, by
// itself, and never on a connection Windows marks as metered. Linked CommsUnits that have the same map share the work: one downloads the
// new one and the others copy it. A copy goes only over a direct link, in small pieces with pauses between them, and one at a time
// across all linked CommsUnits, so messages and forms always come first.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CommsUnit
{
    static class MyMaps
    {
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, Inv).Trim() : ""; }
        static long L(Dictionary<string, object> d, string k) { double v; return double.TryParse(S(d, k), System.Globalization.NumberStyles.Float, Inv, out v) ? (long)v : 0; }
        static List<Dictionary<string, object>> Rows(object o) { return (o as System.Collections.IEnumerable ?? new object[0]).Cast<object>().OfType<Dictionary<string, object>>().ToList(); }

        // ---- the maps on this computer: id (the same area has the same one everywhere), name, file, bbox, date (the map's own day), bytes, sha
        static readonly object gate = new object(); static List<Dictionary<string, object>> all;
        static string Dir { get { return Path.Combine(Program.AppDataDir, "maps"); } }
        static List<Dictionary<string, object>> Maps { get { lock (gate) { if (all == null) try { all = Rows(Program.Json.DeserializeObject(Settings.Get("myMaps") ?? "[]")); } catch (Exception qx) { Noticed.Note(qx); all = new List<Dictionary<string, object>>(); } return all; } } }
        static void Save() { lock (gate) Settings.Set("myMaps", Program.Json.Serialize(Maps)); }
        public static List<string> Files() { lock (gate) return Maps.Select(m => S(m, "file")).Where(f => f.Length > 0).ToList(); }
        static Dictionary<string, object> Get(string id) { lock (gate) return Maps.FirstOrDefault(m => S(m, "id") == id); }
        static string IdOf(string bbox) { using (var h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.ASCII.GetBytes("map|" + string.Join(",", Box(bbox).Select(v => v.ToString("0.00", Inv)))))).Replace("-", "").Substring(0, 12).ToLowerInvariant(); }
        static double[] Box(string t)
        {
            var b = (t ?? "").Split(',').Select(x => { double v; return double.TryParse(x, System.Globalization.NumberStyles.Float, Inv, out v) ? v : double.NaN; }).ToArray();
            if (b.Length != 4 || b.Any(double.IsNaN) || b[0] >= b[2] || b[1] >= b[3] || b[0] < -180 || b[2] > 180 || b[1] < -85.06 || b[3] > 85.06) throw new Exception("Pick an area on the map."); if ((b[2] - b[0]) * (b[3] - b[1]) > 150) throw new Exception("That area is too big. Pick one smaller than a few states.");
            return b;
        }
        static string Pack(double[] b) { return string.Join(",", b.Select(v => v.ToString("0.0000", Inv))); }
        static int Age(Dictionary<string, object> m) { DateTime d; return DateTime.TryParseExact(S(m, "date"), "yyyyMMdd", Inv, System.Globalization.DateTimeStyles.None, out d) ? Math.Max(0, (int)(DateTime.UtcNow.Date - d).TotalDays) : -1; }
        static bool Yes(string k) { return Settings.Get(k) != "no"; }   // on unless it's turned off

        // ---- the connection: Windows knows which ones cost money
        [ComImport, Guid("DCB00008-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface INetworkCostManager { void GetCost(out uint cost, IntPtr dest); }
        static bool Metered
        {
            get
            {
                if (Devices.Fake) return Settings.Get("testMetered") == "true"; if (!Program.IsWindows) return false;
                try { uint c; ((INetworkCostManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")))).GetCost(out c, IntPtr.Zero); return (c & (2 | 4 | 0x10000 | 0x40000 | 0x80000)) != 0; }
                catch (Exception qx) { Noticed.Note(qx); return false; }
            }
        }
        static bool Internet { get { return Devices.Fake ? Settings.Get("testNoNet") != "true" : CommsUnit.Net.Online && !CommsUnit.Net.OfflineMode; } }

        // ---- the free program that cuts the map
        static string ToolDir { get { return Path.Combine(Program.AppDataDir, "pmtiles"); } }
        static string Tool { get { var t = Devices.Fake ? Settings.Get("testPmtiles") : null; return !string.IsNullOrEmpty(t) ? t : Path.Combine(ToolDir, Program.IsWindows ? "pmtiles.exe" : "pmtiles"); } }
        static void GetTool()
        {
            if (File.Exists(Tool)) return; if (!Program.IsWindows) throw new Exception("CommsUnit gets the pmtiles program on Windows only."); Directory.CreateDirectory(ToolDir);
            Dictionary<string, object> rel; var rq = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/protomaps/go-pmtiles/releases/latest"); rq.UserAgent = "CommsUnit"; rq.Accept = "application/vnd.github+json"; rq.Timeout = 20000;
            using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream())) rel = Program.Json.DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
            string arch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") == "ARM64" ? "arm64" : "x86_64"; var a = Rows(rel != null && rel.ContainsKey("assets") ? rel["assets"] : null).FirstOrDefault(x => S(x, "name").ToLowerInvariant().Contains("windows_" + arch) && S(x, "name").EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (a == null) throw new Exception("The pmtiles program has no download for this Windows."); string zip = Path.Combine(ToolDir, "pmtiles.zip");
            var dq = (HttpWebRequest)WebRequest.Create(S(a, "browser_download_url")); dq.UserAgent = "CommsUnit"; dq.Timeout = 60000; dq.ReadWriteTimeout = 120000;
            using (var rs = dq.GetResponse()) using (var fs = File.Create(zip)) rs.GetResponseStream().CopyTo(fs);
            string want = S(a, "digest"); if (want.StartsWith("sha256:") && !want.Substring(7).Equals(Sha(zip), StringComparison.OrdinalIgnoreCase)) { File.Delete(zip); throw new Exception("The pmtiles download wasn't complete. Try again."); }
            bool got = false; using (var z = System.IO.Compression.ZipFile.OpenRead(zip)) foreach (var e in z.Entries) if (e.Name.Equals("pmtiles.exe", StringComparison.OrdinalIgnoreCase)) { using (var i = e.Open()) using (var o = File.Create(Tool + ".new")) i.CopyTo(o); got = true; break; }
            File.Delete(zip); if (!got) throw new Exception("The pmtiles download didn't have the program in it."); File.Move(Tool + ".new", Tool); Log.Write("My maps: got pmtiles " + S(rel, "tag_name"));
        }
        static string Sha(string f) { using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant(); }
        static string Source(string day) { var t = Devices.Fake ? Settings.Get("testMapSource") : null; return (string.IsNullOrEmpty(t) ? "https://build.protomaps.com/" : t) + day + ".pmtiles"; }
        // Their newest day: today's may not be there yet, and old ones are removed
        static string newest = ""; static long newestAt;
        static string Newest()
        {
            if (!Devices.Fake && newest.Length > 0 && Mono.Ms - newestAt < 6 * 3600000L) return newest;
            for (int i = 0; i < 8; i++)
            {
                string d = DateTime.UtcNow.AddDays(-i).ToString("yyyyMMdd");
                try { var rq = (HttpWebRequest)WebRequest.Create(Source(d)); rq.Method = "HEAD"; rq.UserAgent = "CommsUnit"; rq.Timeout = 15000; using (var rs = (HttpWebResponse)rq.GetResponse()) if ((int)rs.StatusCode == 200) { newest = d; newestAt = Mono.Ms; return d; } }
                catch (WebException ex) { if (!(ex.Response is HttpWebResponse)) throw new Exception("Protomaps' map server can't be reached right now."); }
            }
            throw new Exception("Protomaps has no map from the last week.");
        }
        // Runs it and reads what it says. Returns the last lines.
        static string Run(string args, Action<string> line)
        {
            var psi = new ProcessStartInfo(Tool, args) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() }; var said = new List<string>(); object lk = new object();
            using (var p = Process.Start(psi))
            {
                Action<StreamReader> read = r => { var sb = new StringBuilder(); int c; try { while ((c = r.Read()) >= 0) { if (c != '\r' && c != '\n') { sb.Append((char)c); continue; } var t = sb.ToString(); sb.Length = 0; if (t.Trim().Length == 0) continue; lock (lk) { said.Add(t); if (said.Count > 200) said.RemoveAt(0); } if (line != null) line(t); } } catch (Exception qx) { Noticed.Note(qx); } if (sb.Length > 0) lock (lk) said.Add(sb.ToString()); };
                var a = new Thread(() => read(p.StandardOutput)) { IsBackground = true }; var b = new Thread(() => read(p.StandardError)) { IsBackground = true }; a.Start(); b.Start(); long quiet = Mono.Ms;
                while (!p.WaitForExit(200)) { if (halt) { try { p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } throw new OperationCanceledException(); } }
                a.Join(3000); b.Join(3000); string t2; lock (lk) t2 = string.Join("\n", said); if (p.ExitCode != 0) throw new Exception("The map couldn't be downloaded: " + (said.LastOrDefault(x => x.Trim().Length > 0) ?? "pmtiles ended with " + p.ExitCode)); return t2;
            }
        }
        static double Bytes(string t) { var m = System.Text.RegularExpressions.Regex.Match(t, @"archive size of ([\d.]+)\s*(k|M|G)?B"); double v; return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, Inv, out v) ? v * (m.Groups[2].Value == "G" ? 1e9 : m.Groups[2].Value == "M" ? 1e6 : m.Groups[2].Value == "k" ? 1e3 : 1) : 0; }

        // ---- one thing at a time: getting a map, or copying one
        static volatile bool halt; static string job = ""; static Dictionary<string, object> now; static string lastErr = "";
        static void Say(string id, string name, string step, int pct, string sub) { now = new Dictionary<string, object> { { "id", id }, { "name", name }, { "step", step }, { "pct", pct }, { "sub", sub } }; Tell(); }
        static long toldAt; static void Tell() { toldAt = Mono.Ms; Events.Publish(new Dictionary<string, object> { { "type", "mymaps" }, { "now", now } }); }
        static void Start(string what, Action f) { lock (gate) { if (job.Length > 0) throw new Exception("Another map is on its way. Wait for it, or stop it."); job = what; halt = false; lastErr = ""; } ThreadPool.QueueUserWorkItem(_ => { try { f(); } catch (OperationCanceledException) { } catch (Exception ex) { lastErr = ex.Message; Log.Write("My maps: " + ex.Message); } finally { now = null; lock (gate) job = ""; Tell(); StatusSoon(); } }); }
        static void StatusSoon() { ThreadPool.QueueUserWorkItem(_ => { try { Links.StatusNow(); } catch (Exception qx) { Noticed.Note(qx); } }); }

        static readonly Dictionary<string, double> sizes = new Dictionary<string, double>(); static readonly object sizeGate = new object();
        static double Size(string bbox)
        {
            bbox = Pack(Box(bbox)); lock (sizeGate) { double v; if (sizes.TryGetValue(bbox, out v)) return v; halt = false; GetTool(); string f = Path.Combine(Path.GetTempPath(), "commsunit-size.pmtiles"); v = Bytes(Run("extract \"" + Source(Newest()) + "\" \"" + f + "\" --bbox=" + bbox + " --dry-run", null)); if (v <= 0) throw new Exception("The size isn't known."); return sizes[bbox] = v; }
        }
        static void Room(double bytes) { try { var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Dir))); if (d.AvailableFreeSpace < bytes * 1.05 + 3e8) throw new Exception("There isn't enough room on " + d.Name + " for this map."); } catch (ArgumentException qx) { Noticed.Note(qx); } }
        static void Extract(string id, string name, string bbox)
        {
            Directory.CreateDirectory(Dir); Say(id, name, File.Exists(Tool) ? "Finding the newest map" : "Getting the download tool (first time only)", 0, ""); GetTool(); string day = Newest(); var old = Get(id); if (old != null && S(old, "date") == day && File.Exists(S(old, "file"))) return;
            double size = 0; try { size = Size(bbox); } catch (OperationCanceledException) { throw; } catch (Exception qx) { Noticed.Note(qx); } if (size > 0) Room(size); string part = Path.Combine(Dir, id + "-" + day + ".part");
            try
            {
                if (File.Exists(part)) File.Delete(part); Say(id, name, "Downloading the map", 1, size > 0 ? Mb(size) : "");
                Run("extract \"" + Source(day) + "\" \"" + part + "\" --bbox=" + Pack(Box(bbox)), t => { var m = System.Text.RegularExpressions.Regex.Match(t, @"(\d{1,3})%"); if (m.Success && t.IndexOf("chunk", StringComparison.OrdinalIgnoreCase) >= 0 && Mono.Ms - toldAt > 400) Say(id, name, "Downloading the map", Math.Max(1, Math.Min(98, int.Parse(m.Groups[1].Value))), size > 0 ? Mb(size) : ""); });
                Say(id, name, "Checking that the map opens", 99, ""); Keep(id, name, bbox, day, part, Sha(part), null); Log.Write("My maps: got " + name + ", " + day + ", " + Mb(new FileInfo(S(Get(id), "file")).Length));
            }
            finally { try { if (File.Exists(part)) File.Delete(part); } catch (Exception qx) { Noticed.Note(qx); } }
        }
        static string Mb(double b) { return b >= 1e9 ? (b / 1e9).ToString("0.0", Inv) + " GB" : Math.Max(1, Math.Round(b / 1e6)).ToString(Inv) + " MB"; }
        // The new one is opened before it takes the old one's place
        static void Keep(string id, string name, string bbox, string day, string part, string sha, string from)
        {
            using (var p = MapPack.Open(part)) { if (p.Bounds == null) throw new Exception("The new map couldn't be read, so the old one stays."); }
            string file = Path.Combine(Dir, id + "-" + day + ".pmtiles"), was; if (File.Exists(file)) { MapPack.LetGo(); File.Delete(file); } File.Move(part, file);
            lock (gate)
            {
                var m = Get(id); was = S(m, "file"); if (m == null) Maps.Add(m = new Dictionary<string, object> { { "id", id }, { "auto", true }, { "offer", true } });
                m["name"] = name; m["bbox"] = bbox; m["date"] = day; m["file"] = file; m["bytes"] = new FileInfo(file).Length; m["sha"] = sha; m["at"] = Jobs.Now(); if (from != null) m["from"] = from; Save();
            }
            MapPack.LetGo(); if (was.Length > 0 && was != file) try { File.Delete(was); } catch (Exception qx) { Noticed.Note(qx); }
            Events.Publish(new Dictionary<string, object> { { "type", "mappack" }, { "ts", Jobs.Now() } });
        }

        // ---- at linked CommsUnits
        public static object ForLinks()
        {
            lock (gate) { if (!Yes("mapsOffer") && job.Length == 0 && Maps.Count == 0) return null; return new Dictionary<string, object> { { "busy", job.StartsWith("copy") }, { "maps", Maps.Where(m => File.Exists(S(m, "file"))).Select(m => (object)new Dictionary<string, object> { { "id", S(m, "id") }, { "name", S(m, "name") }, { "bbox", S(m, "bbox") }, { "date", S(m, "date") }, { "bytes", L(m, "bytes") }, { "sha", S(m, "sha") }, { "auto", S(m, "auto") == "True" }, { "offer", Yes("mapsOffer") && S(m, "offer") != "False" } }).ToList() } }; }
        }
        class Far { public string Id, Name, Net; public Dictionary<string, object> Map; public bool Busy; }
        static List<Far> Others()
        {
            var r = new List<Far>(); foreach (var s in Links.Near()) { var x = s["maps"] as Dictionary<string, object>; if (x == null) continue; foreach (var m in Rows(x["maps"])) r.Add(new Far { Id = S(s, "id"), Name = S(s, "name"), Net = S(s, "net"), Map = m, Busy = S(x, "busy") == "True" }); } return r;
        }
        static readonly Dictionary<string, KeyValuePair<long, double>> speed = new Dictionary<string, KeyValuePair<long, double>>();   // bytes a second, measured with one small piece
        static double Speed(string st) { KeyValuePair<long, double> v; lock (speed) if (speed.TryGetValue(st, out v) && Mono.Ms - v.Key < 15 * 60000) return v.Value; return 0; }
        static string Time(Far f) { double v = Speed(f.Id); if (v <= 0) return f.Net == "amateur" ? "Slow link" : ""; double s = L(f.Map, "bytes") / v * 1.6; return (s < 90 ? "About 1 minute" : s < 5400 ? "About " + Math.Round(s / 60) + " minutes" : "About " + Math.Round(s / 3600) + " hours") + (v < 400000 ? ": slow link" : ""); }
        static void Measure(Far f) { if (Speed(f.Id) > 0) return; try { var t = Stopwatch.StartNew(); var b = Piece(f.Id, S(f.Map, "id"), S(f.Map, "sha"), 0, 32768); double v = b.Length / Math.Max(.002, t.Elapsed.TotalSeconds); lock (speed) speed[f.Id] = new KeyValuePair<long, double>(Mono.Ms, v); } catch (Exception qx) { Noticed.Note(qx); } }
        static byte[] Piece(string st, string id, string sha, long at, int n)
        {
            var r = Links.AskNear(st, new Dictionary<string, object> { { "map", id }, { "sha", sha }, { "at", at }, { "n", n } }, 30000); string e = S(r, "err"); if (e.Length > 0) throw new Exception(e); return Convert.FromBase64String(S(r, "b"));
        }
        // The other end: one piece of one of this computer's maps
        static string serving = ""; static long servedAt;
        public static Dictionary<string, object> Serve(string from, Dictionary<string, object> q)
        {
            try
            {
                string id = S(q, "map"); var m = Get(id); if (m == null || S(m, "sha") != S(q, "sha") || !File.Exists(S(m, "file"))) return Err("That map isn't there any more."); if (!Yes("mapsOffer") || S(m, "offer") == "False") return Err("That map isn't offered any more.");
                lock (gate) { if (L(q, "at") > 0 || L(q, "n") > 32768) { if (serving.Length > 0 && serving != from && Mono.Ms - servedAt < 20000) return Err("busy"); serving = from; servedAt = Mono.Ms; } }
                int n = (int)Math.Max(1, Math.Min(262144, L(q, "n"))); using (var f = new FileStream(S(m, "file"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { f.Position = Math.Max(0, L(q, "at")); var b = new byte[n]; int k = 0, j; while (k < n && (j = f.Read(b, k, n - k)) > 0) k += j; return new Dictionary<string, object> { { "b", Convert.ToBase64String(b, 0, k) } }; }
            }
            catch (Exception ex) { return Err(ex.Message); }
        }
        static Dictionary<string, object> Err(string t) { return new Dictionary<string, object> { { "err", t } }; }
        static string PartOf(string id, string sha) { return Path.Combine(Dir, "copy-" + id + "-" + sha.Substring(0, Math.Min(12, sha.Length)) + ".part"); }
        static void Copy(string id, string sha)
        {
            Directory.CreateDirectory(Dir); var f = Others().FirstOrDefault(x => S(x.Map, "id") == id && (sha.Length == 0 || S(x.Map, "sha") == sha) && S(x.Map, "offer") == "True"); if (f == null) throw new Exception("No linked CommsUnit has that map right now."); sha = S(f.Map, "sha"); string name = S(f.Map, "name"), part = PartOf(id, sha); long size = L(f.Map, "bytes"); if (size <= 0 || sha.Length != 64) throw new Exception("That map can't be copied."); if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[0-9a-f]{6,16}$") || !System.Text.RegularExpressions.Regex.IsMatch(S(f.Map, "date"), @"^\d{8}$")) throw new Exception("That map can't be copied."); Box(S(f.Map, "bbox")); Room(size);
            // one copy at a time across all linked CommsUnits; when two start together, the lower number goes first
            long waited = Mono.Ms; while (Links.Near().Any(s => { var x = s["maps"] as Dictionary<string, object>; return x != null && S(x, "busy") == "True" && string.CompareOrdinal(S(s, "id"), Links.MyIdPublic) < 0; }) && Mono.Ms - waited < 6 * 3600000L) { Say(id, name, "Waiting: another map is being copied", 0, "From " + f.Name); Nap(2000); }
            long at = File.Exists(part) ? new FileInfo(part).Length : 0; if (at > size) { File.Delete(part); at = 0; } int n = 32768, bad = 0; double best = 0, ms = 0;
            using (var o = new FileStream(part, FileMode.Append, FileAccess.Write, FileShare.Read))
                while (at < size)
                {
                    if (halt) throw new OperationCanceledException(); byte[] b; var t = Stopwatch.StartNew();
                    try { b = Piece(f.Id, id, sha, at, n); bad = 0; }
                    catch (Exception ex)
                    {
                        if (ex.Message.StartsWith("That map isn't")) { var g = Others().FirstOrDefault(x => x.Id != f.Id && S(x.Map, "id") == id && S(x.Map, "sha") == sha && S(x.Map, "offer") == "True"); if (g == null) throw; f = g; continue; }
                        if (++bad > 60) throw new Exception("The copy of " + name + " stopped: " + f.Name + " can't be reached. Press Keep a copy to go on from there."); Say(id, name, ex.Message == "busy" ? "Waiting: " + f.Name + " is giving it to another station" : "Waiting for " + f.Name, (int)(at * 100 / size), "It goes on where it stopped"); Nap(ex.Message == "busy" ? 5000 : 3000); continue;
                    }
                    if (b.Length == 0) throw new Exception("The copy ended early. Try again."); o.Write(b, 0, b.Length); o.Flush(); at += b.Length; ms = t.Elapsed.TotalMilliseconds; double v = b.Length / Math.Max(1, ms) * 1000; if (v > best) best = v; lock (speed) speed[f.Id] = new KeyValuePair<long, double>(Mono.Ms, v);
                    n = ms > 250 ? Math.Max(4096, n / 2) : ms < 90 ? Math.Min(196608, n * 2) : n;   // pieces of about a tenth of a second, so a message never waits long
                    bool crowded = v < best / 4; if (Mono.Ms - toldAt > 500) Say(id, name, crowded ? "Copying slowly: the network is busy" : "Copying from " + f.Name, (int)Math.Min(98, at * 100 / size), Mb(at) + " of " + Mb(size));
                    int rest = (int)Math.Min(3000, ms * (crowded ? 3 : .6)); if (Devices.Fake && Settings.Get("testMapNap") != null) rest = int.Parse(Settings.Get("testMapNap")); if (rest > 0) Thread.Sleep(rest);   // and the network gets a rest between them
                }
            Say(id, name, "Checking the copy", 99, ""); if (Sha(part) != sha) { File.Delete(part); throw new Exception("The copy of " + name + " wasn't complete, so it isn't used. Try again."); }
            Keep(id, name, S(f.Map, "bbox"), S(f.Map, "date"), part, sha, f.Name); Log.Write("My maps: copied " + name + " from " + f.Name);
        }
        static void Nap(int ms) { for (int i = 0; i < ms; i += 200) { if (halt) throw new OperationCanceledException(); Thread.Sleep(200); } }

        // ---- a new one about every month, by itself
        public static int Days { get { int d; return Devices.Fake && int.TryParse(Settings.Get("testMapDays"), out d) ? d : 30; } }
        static Timer tick; static readonly Dictionary<string, long> tried = new Dictionary<string, long>();
        public static void Init()
        {
            try { if (Directory.Exists(Dir)) foreach (var f in Directory.GetFiles(Dir, "*.part")) if (!Path.GetFileName(f).StartsWith("copy-") || (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalDays > 7) File.Delete(f); } catch (Exception qx) { Noticed.Note(qx); }
            int first = Devices.Fake ? 2000 : 180000; tick = new Timer(_ => { try { Look(); } catch (Exception qx) { Noticed.Note(qx); } }, null, first, Devices.Fake ? 1000 : 600000);
        }
        static string Wait(Dictionary<string, object> m) { return S(m, "auto") == "True" && Age(m) >= Days && Metered ? "metered" : ""; }
        static void Look()
        {
            var others = Others(); foreach (var g in others.GroupBy(o => o.Id)) Measure(g.First());
            List<Dictionary<string, object>> due; lock (gate) { if (job.Length > 0) return; due = Maps.Where(m => S(m, "auto") == "True" && S(m, "bbox").Length > 0).ToList(); } if (Metered) return;
            foreach (var m in due)
            {
                string id = S(m, "id"); long t; lock (tried) if (tried.TryGetValue(id, out t) && Mono.Ms - t < (Devices.Fake ? 3000 : 6 * 3600000L)) continue;
                // somebody has a newer one: copy that, and leave the internet alone
                var newer = others.Where(o => S(o.Map, "id") == id && S(o.Map, "offer") == "True" && string.CompareOrdinal(S(o.Map, "date"), S(m, "date")) > 0).OrderByDescending(o => S(o.Map, "date")).FirstOrDefault(); string sha = newer == null ? "" : S(newer.Map, "sha");
                if (newer != null) { lock (tried) tried[id] = Mono.Ms; Start("copy " + id, () => Copy(id, sha)); return; }
                // one of the stations with this map downloads it. The others wait three more days for it.
                bool mine = !others.Any(o => S(o.Map, "id") == id && S(o.Map, "auto") == "True" && string.CompareOrdinal(o.Id, Links.MyIdPublic) < 0); if (Age(m) < Days + (mine ? 0 : 3) || !Internet) continue;
                lock (tried) tried[id] = Mono.Ms; Start("get " + id, () => Extract(id, S(m, "name"), S(m, "bbox"))); return;
            }
        }

        // ---- the window
        static List<string> NotNow { get { return (Settings.Get("mapsNotNow") ?? "").Split(',').Where(x => x.Length > 0).ToList(); } }
        public static Dictionary<string, object> State()
        {
            List<Dictionary<string, object>> mine; lock (gate) mine = Maps.ToList(); var have = new HashSet<string>(mine.Select(m => S(m, "id"))); var not = NotNow;
            var far = Others().Where(o => S(o.Map, "offer") == "True" && !have.Contains(S(o.Map, "id"))).GroupBy(o => S(o.Map, "id")).Select(g => { var b = g.OrderByDescending(o => S(o.Map, "date")).ThenByDescending(o => Speed(o.Id)).First(); return (object)new Dictionary<string, object> { { "id", g.Key }, { "sha", S(b.Map, "sha") }, { "name", S(b.Map, "name") }, { "bytes", L(b.Map, "bytes") }, { "age", Age(b.Map) }, { "who", g.Select(o => o.Name).Distinct().ToList() }, { "net", b.Net }, { "time", Time(b) }, { "ask", Yes("mapsTell") && !not.Contains(g.Key) }, { "part", File.Exists(PartOf(g.Key, S(b.Map, "sha"))) } }; }).ToList();
            return new Dictionary<string, object> { { "mine", mine.Select(m => (object)new Dictionary<string, object> { { "id", S(m, "id") }, { "name", S(m, "name") }, { "bbox", S(m, "bbox") }, { "bytes", L(m, "bytes") }, { "age", Age(m) }, { "date", S(m, "date") }, { "auto", S(m, "auto") == "True" }, { "offer", S(m, "offer") != "False" }, { "there", File.Exists(S(m, "file")) }, { "wait", Wait(m) }, { "from", S(m, "from") } }).ToList() },
                { "far", far }, { "now", now }, { "err", lastErr }, { "offer", Yes("mapsOffer") }, { "tell", Yes("mapsTell") }, { "tool", File.Exists(Tool) }, { "metered", Metered }, { "net", Internet }, { "days", Days }, { "mode", Settings.Get("mapPackMode") == "always" ? "always" : "" } };
        }
        public static Dictionary<string, object> Do(Dictionary<string, object> b)
        {
            string a = S(b, "action"), id = S(b, "id");
            switch (a)
            {
                case "test": if (Devices.Fake) foreach (var kv in (Dictionary<string, object>)b["set"]) Settings.Set(kv.Key, Convert.ToString(kv.Value, Inv)); break;   // for the checks
                case "size": return new Dictionary<string, object> { { "bytes", Size(S(b, "bbox")) } };
                case "county": return County();
                case "get":
                    {
                        string bb = Pack(Box(S(b, "bbox"))), name = S(b, "name"); if (name.Length == 0) name = "My area"; if (name.Length > 60) name = name.Substring(0, 60); string k = IdOf(bb); if (!Internet) throw new Exception("There's no internet right now.");
                        bool auto = S(b, "auto") != "False", offer = S(b, "offer") != "False"; if (b.ContainsKey("mode")) Settings.Set("mapPackMode", S(b, "mode") == "always" ? "always" : ""); Start("get " + k, () => { Extract(k, name, bb); lock (gate) { var m = Get(k); if (m != null) { m["auto"] = auto; m["offer"] = offer; Save(); } } }); break;
                    }
                case "update": { var m = Get(id); if (m == null) throw new Exception("That map is gone."); string n = S(m, "name"), bb = S(m, "bbox"); var o = Others().Where(x => S(x.Map, "id") == id && S(x.Map, "offer") == "True" && string.CompareOrdinal(S(x.Map, "date"), S(m, "date")) > 0).OrderByDescending(x => S(x.Map, "date")).FirstOrDefault(); if (o != null) { string sh = S(o.Map, "sha"); Start("copy " + id, () => Copy(id, sh)); } else { if (!Internet) throw new Exception("There's no internet right now."); Start("get " + id, () => Extract(id, n, bb)); } break; }
                case "copy": Start("copy " + id, () => Copy(id, S(b, "sha"))); Not(id); StatusSoon(); break;
                case "notNow": Not(id); Tell(); break;
                case "stop": halt = true; break;
                case "set": { lock (gate) { var m = Get(id); if (m == null) throw new Exception("That map is gone."); foreach (var k in new[] { "auto", "offer" }) if (b.ContainsKey(k)) m[k] = S(b, k) == "True"; Save(); } StatusSoon(); break; }
                case "remove": { string f = ""; lock (gate) { var m = Get(id); if (m != null) { f = S(m, "file"); Maps.Remove(m); Save(); } } Not(id); MapPack.LetGo(); if (f.Length > 0 && File.Exists(f)) File.Delete(f); Events.Publish(new Dictionary<string, object> { { "type", "mappack" }, { "ts", Jobs.Now() } }); StatusSoon(); break; }
                case "options": foreach (var k in new[] { "offer", "tell" }) if (b.ContainsKey(k)) Settings.Set(k == "offer" ? "mapsOffer" : "mapsTell", S(b, k) == "True" ? null : "no"); if (b.ContainsKey("mode")) MapPack.Set(null, S(b, "mode")); StatusSoon(); break;
                default: if (a.Length > 0) throw new Exception("Unknown request."); break;
            }
            return State();
        }
        static void Not(string id) { var l = NotNow; if (!l.Contains(id)) { l.Add(id); Settings.Set("mapsNotNow", string.Join(",", l.Skip(Math.Max(0, l.Count - 200)))); } }
        // The county around the station, from the National Weather Service: its name and the box around it
        static Dictionary<string, object> county; static string countyAt = "";
        static Dictionary<string, object> County()
        {
            var p = Station.Pos(); if (p == null) throw new Exception("Set where you are first, under Configuration > Basics."); string at = Convert.ToDouble(p["lat"], Inv).ToString("0.####", Inv) + "," + Convert.ToDouble(p["lon"], Inv).ToString("0.####", Inv); if (county != null && countyAt == at) return county;
            var t = Devices.Fake ? Settings.Get("testNws") : null; string nws = string.IsNullOrEmpty(t) ? "https://api.weather.gov" : t;
            Func<string, Dictionary<string, object>> get = u => { var rq = (HttpWebRequest)WebRequest.Create(u); rq.UserAgent = "CommsUnit (github.com/WA7JH/commsunit)"; rq.Accept = "application/geo+json"; rq.Timeout = 15000; using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream())) return Program.Json.DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>; };
            try
            {
                var pr = get(nws + "/points/" + at)["properties"] as Dictionary<string, object>; string z = S(pr, "county"); z = z.Substring(z.LastIndexOf('/') + 1); var c = get(nws + "/zones/county/" + z); var cp = c["properties"] as Dictionary<string, object>; double w = 180, s = 90, e = -180, n = -90;
                Action<object> walk = null; walk = o => { var l = o as System.Collections.IList; if (l == null) return; if (l.Count >= 2 && !(l[0] is System.Collections.IList)) { double x = Convert.ToDouble(l[0], Inv), y = Convert.ToDouble(l[1], Inv); w = Math.Min(w, x); e = Math.Max(e, x); s = Math.Min(s, y); n = Math.Max(n, y); return; } foreach (var i in l) walk(i); }; walk(((Dictionary<string, object>)c["geometry"])["coordinates"]);
                if (w >= e || s >= n) throw new Exception("no outline"); string nm = S(cp, "name"); if (nm.Length == 0) nm = "My"; if (!System.Text.RegularExpressions.Regex.IsMatch(nm, "(county|parish|borough|city|area|municipality)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) nm += S(cp, "state") == "LA" ? " Parish" : S(cp, "state") == "AK" ? "" : " County";
                countyAt = at; return county = new Dictionary<string, object> { { "name", nm }, { "bbox", Pack(new[] { w - .01, s - .01, e + .01, n + .01 }) } };
            }
            catch (Exception ex) { Noticed.Note(ex); throw new Exception("The county isn't known here. Pick another way."); }
        }
    }
}
