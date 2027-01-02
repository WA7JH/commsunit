// CommsUnit. A GPS receiver as a feed: where you are, the satellites, the time, your track, and sharing it with linked CommsUnits (3.65.0).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CommsUnit
{
    static class GpsFeed
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture; static readonly object gate = new object();
        class Sat { public string Sys; public int Prn, El = -1, Az = -1, Snr; }
        // ---- settings
        static bool Flag(string k, bool d) { var v = Settings.Get(k); return string.IsNullOrEmpty(v) ? d : v == "true"; }
        public static string Com { get { return (Settings.Get("gpsCom") ?? "").Trim(); } }
        static int BaudSet { get { int b; return int.TryParse(Settings.Get("gpsBaud"), out b) ? b : 0; } }
        public static bool On { get { return Com.Length > 0; } }
        public static bool Follow { get { return On && Flag("gpsFollow", true); } }
        public static bool Smart { get { return Flag("gpsSmart", true); } }
        static bool Tracks { get { return Flag("gpsTrack", false); } }
        public static bool Share { get { return Flag("gpsShare", true); } }
        static bool ShareTime { get { return Share && Flag("gpsShareTime", true); } }
        static bool SetClock { get { return Settings.Get("gpsClock") == "set"; } }
        static string PosFrom { get { return Settings.Get("gpsPosFrom") ?? ""; } }   // a linked CommsUnit at the same place, or PiGps.Id
        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        // Its port, or the one it had before CommsUnit followed it to another: a beacon set to that port still means this GPS.
        public static bool Owns(string port) { return On && !string.IsNullOrEmpty(port) && (Same(port, Com) || Same(port, Settings.Get("gpsComWas"))); }

        // ---- 3.68.1: the same GPS on another COM port. Windows gives it a new number in another USB socket.
        static string hint = "", looked; static int looks;
        // Only a GPS maker's own USB ID, or a port Windows calls a GPS, is opened without asking. Others (CP210x, CH340, FTDI,
        // Prolific...) are also in radio cables, and opening one of those could key a transmitter.
        public static bool LooksGps(string usb, string desc)
        {
            usb = (usb ?? "").ToUpperInvariant();
            return usb.StartsWith("1546:") || usb.StartsWith("091E:") || usb == "0E8D:3329" || System.Text.RegularExpressions.Regex.IsMatch(desc ?? "", @"\bGPS\b|GNSS|u-?blox", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        static string V(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? Convert.ToString(v) : ""; }
        // A port picked by hand: forget the last receiver.
        public static void Picked(string com) { if (Same(com, Com)) return; GpsSky.Off(); Settings.Set("gpsUsb", ""); Settings.Set("gpsComWas", ""); }
        // Once it's heard: which USB device it is.
        static void Learn(string port, int g)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var p = ((List<object>)Devices.Get()["ports"]).OfType<Dictionary<string, object>>().FirstOrDefault(x => Same(V(x, "port"), port)); string usb = p == null ? "" : V(p, "usb");
                    if (g == gen && usb.Length > 0 && Settings.Get("gpsUsb") != usb) Settings.Set("gpsUsb", usb);
                }
                catch (Exception qx) { Noticed.Note(qx); }
            });
        }
        // Its port is gone: is it on another one? Asked again only when the ports change (three times, as Windows takes a moment to name a new one).
        static void Look(string port, int g)
        {
            var names = string.Join(",", DeviceWatch.Now().OrderBy(x => x)); if (names != looked) { looked = names; looks = 3; } if (looks <= 0) return; looks--;
            string usb = Settings.Get("gpsUsb") ?? "", drone = Settings.Get("droneCom") ?? "";
            var l = ((List<object>)Devices.Get()["ports"]).OfType<Dictionary<string, object>>().Where(p => !Same(V(p, "port"), port) && !p.ContainsKey("bt") && !(p.ContainsKey("present") && !(bool)p["present"]) && !Same(V(p, "port"), drone)
                && (usb.Length > 0 ? V(p, "usb") == usb : LooksGps(V(p, "usb"), V(p, "desc"))) && Connections.PortUser(V(p, "port")) == null).ToList();
            string np = l.Count == 1 ? V(l[0], "port") : "";
            if (np.Length == 0 || !LooksGps(V(l[0], "usb"), V(l[0], "desc"))) { lock (gate) hint = np; return; }
            lock (gate) { if (g != gen || !Same(port, Com)) return; if (string.IsNullOrEmpty(Settings.Get("gpsComWas"))) Settings.Set("gpsComWas", port); Settings.Set("gpsCom", np); }
            Log.Write("GPS: it's on " + np + " now (was " + port + ")"); Apply();
            Events.Publish(new Dictionary<string, object> { { "type", "gpsMoved" }, { "port", np }, { "was", port } });
        }

        // ---- what the receiver says
        static Thread th; static volatile int gen; static string state = "off", detail = ""; static int baud;
        static double lat = double.NaN, lon = double.NaN, spd, crs, alt = double.NaN, hdop = double.NaN; static int inUse, mode; static bool valid; static DateTime fixAt, heardAt, utc;
        static double posLat = double.NaN, posLon = double.NaN;   // the station's place: held still while parked, so it doesn't wander
        static readonly Dictionary<string, List<Sat>> sky = new Dictionary<string, List<Sat>>(), skyNew = new Dictionary<string, List<Sat>>(); static HashSet<string> used = new HashSet<string>(), usedNew = new HashSet<string>();
        static readonly List<double> offs = new List<double>(); static int good;
        static bool HasFix { get { return valid && (Mono.Utc - fixAt).TotalSeconds < 10; } }

        static Timer timer;
        public static void Init() { LoadTrack(); LoadLast(); Apply(); timer = new Timer(_ => Tick(), null, 2000, 1000); }
        public static void Apply()
        {
            int g = ++gen; lock (gate) { hint = ""; looked = null; state = On ? "starting" : "off"; detail = ""; valid = false; sky.Clear(); used.Clear(); offs.Clear(); good = 0; mode = 0; inUse = 0; }
            if (!On) return;
            th = new Thread(() => Run(g)) { IsBackground = true, Name = "gps-feed" }; th.Start();
        }
        static bool Present(string port)
        {
            if (Devices.Fake) return port.StartsWith("file:") ? File.Exists(port.Substring(5)) : DeviceWatch.Now().Contains(port);
            try { return System.IO.Ports.SerialPort.GetPortNames().Any(p => string.Equals(p, port, StringComparison.OrdinalIgnoreCase)); } catch { return true; }
        }
        static void Run(int g)
        {
            string port = Com; int[] all = BaudSet > 0 ? new[] { BaudSet } : new[] { 9600, 4800, 38400, 115200 }; int at = 0; bool told = false;
            while (g == gen)
            {
                System.IO.Ports.SerialPort sp = null;
                try
                {
                    string fake = !Devices.Fake ? "" : port.StartsWith("file:") ? port.Substring(5) : Devices.FakePlugged().Where(f => Same(f[0], port)).Select(f => f[3]).FirstOrDefault() ?? "";
                    if (fake.Length > 0)   // tests: the sentences of one second, sent again every second with the time filled in
                    {
                        if (!Present(port)) throw new IOException("gone");
                        baud = 9600; Learn(port, g);
                        while (g == gen)
                        {
                            Thread.Sleep(1000 - DateTime.UtcNow.Millisecond); var t = DateTime.UtcNow.AddMilliseconds(fakeSlow); if (!Present(port)) throw new IOException("gone");
                            var now = DateTime.UtcNow; foreach (var l in File.ReadAllLines(fake)) Line(l.Replace("{T}", t.ToString("HHmmss.fff", Inv)).Replace("{D}", t.ToString("ddMMyy", Inv)), now);
                        }
                        return;
                    }
                    if (!Present(port)) { if (state == "lost") { Look(port, g); if (g != gen) return; } Set("lost", port + " isn't there"); for (int i = 0; i < 20 && g == gen; i++) Thread.Sleep(100); continue; }
                    int b = all[at % all.Length]; sp = new System.IO.Ports.SerialPort(port, b) { ReadTimeout = 1500, NewLine = "\n" }; sp.Open(); try { sp.DtrEnable = true; } catch (Exception qx) { Noticed.Note(qx); }
                    bool any = false; var until = Mono.Utc.AddSeconds(3); DateTime last = DateTime.MinValue, epoch = DateTime.MinValue;
                    while (g == gen)
                    {
                        string l; try { l = sp.ReadLine().Trim(); } catch (TimeoutException) { if (!any && Mono.Utc > until) break; if (any && (Mono.Utc - heardAt).TotalSeconds > 8) { Set("quiet", "nothing from the receiver"); break; } continue; }
                        var now = DateTime.UtcNow; if ((now - last).TotalMilliseconds > 150) epoch = now; last = now;   // the first sentence of each second tells the time best
                        if (l.StartsWith("$") && l.Length > 9 && l.IndexOf('*') > 0 && Gps.ChecksumOk(l)) { if (!any) { any = true; baud = b; told = false; Learn(port, g); Log.Write("GPS on " + port + " at " + b + " baud"); } Line(l, epoch); }
                        else if (!any && Mono.Utc > until) break;
                    }
                    if (!any) { at++; if (at >= all.Length && !told) { told = true; Set("quiet", "no GPS data. Check that this is the GPS's port"); Log.Write("GPS on " + port + ": no GPS data at " + string.Join(", ", all) + " baud"); } }
                }
                catch (UnauthorizedAccessException) { Set("error", port + " is in use by another program"); }
                catch (Exception ex)
                {
                    // Windows can keep listing a port for a minute after its device is gone; opening it says so
                    if (Present(port) && ex.Message.IndexOf("does not exist", StringComparison.OrdinalIgnoreCase) < 0) Set("error", ex.Message.Trim().TrimEnd('.'));
                    else { try { if (g == gen && state == "lost") Look(port, g); } catch (Exception qx) { Noticed.Note(qx); } if (g == gen) Set("lost", port + " isn't there"); }
                }
                finally { if (sp != null) Serial.Drop(sp); }
                for (int i = 0; i < 20 && g == gen; i++) Thread.Sleep(100);
            }
        }
        static void Set(string s, string d)
        {
            lock (gate) { if (state == s && detail == d) return; if (s != "ok") { valid = false; good = 0; offs.Clear(); sky.Clear(); used.Clear(); inUse = 0; mode = 0; } bool log = s == "lost" || s == "error" || s == "ok"; state = s; detail = d; if (log) Log.Write("GPS: " + (s == "ok" ? "receiving" : d)); }
        }
        static double D(string v) { double d; return double.TryParse(v, NumberStyles.Float, Inv, out d) ? d : double.NaN; }
        static bool Co(string v, string h, out double deg) { deg = double.NaN; double raw = D(v); if (double.IsNaN(raw)) return false; double w = Math.Floor(raw / 100); deg = w + (raw - w * 100) / 60; if (h == "S" || h == "W") deg = -deg; return Math.Abs(deg) <= 180; }
        static string Sys(string talker, int prn, string id)
        {
            if (id != null) switch (id) { case "1": return prn >= 33 && prn <= 64 ? "S" : "G"; case "2": return "R"; case "3": return "E"; case "4": return "C"; case "5": return "J"; }
            if (talker == "GL") return "R"; if (talker == "GA") return "E"; if (talker == "GB" || talker == "BD") return "C"; if (talker == "GQ") return "J";
            return prn >= 65 && prn <= 96 ? "R" : prn >= 33 && prn <= 64 ? "S" : prn >= 301 && prn <= 336 ? "E" : "G";
        }
        static void Line(string line, DateTime at)
        {
            Set("ok", ""); var f = line.Split('*')[0].Split(','); if (f[0].Length < 6) return; string talker = f[0].Substring(1, 2), type = f[0].Substring(3);
            lock (gate)
            {
                heardAt = Mono.Utc; double la, lo;
                if (type == "RMC" && f.Length > 9)
                {
                    bool was = valid; valid = f[2] == "A" && Co(f[3], f[4], out la) && Co(f[5], f[6], out lo); Co(f[3], f[4], out la); Co(f[5], f[6], out lo);
                    DateTime t = DateTime.MinValue; bool timed = f[1].Length >= 6 && f[9].Length == 6 && DateTime.TryParseExact(f[9] + f[1].Substring(0, 6), "ddMMyyHHmmss", Inv, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t);
                    if (timed) { double fr = D("0" + (f[1].Length > 6 ? f[1].Substring(6) : "")); if (!double.IsNaN(fr)) t = t.AddSeconds(fr); utc = t; }
                    if (!valid) { good = 0; offs.Clear(); return; }
                    lat = la; lon = lo; spd = double.IsNaN(D(f[7])) ? 0 : D(f[7]); if (!double.IsNaN(D(f[8]))) crs = D(f[8]); fixAt = Mono.Utc; good++;
                    // Sentences always come a little late, never early, so the sample that makes the PC look slowest is the closest.
                    if (timed && good > 3) { offs.Add((t - at).TotalMilliseconds); if (offs.Count > 40) offs.RemoveAt(0); }
                    double moved = double.IsNaN(posLat) ? 1e9 : Airports.Km(posLat, posLon, lat, lon) * 1000, room = Math.Max(15, (double.IsNaN(hdop) ? 2 : hdop) * 10);
                    if (spd >= 2 || moved > room) { posLat = lat; posLon = lon; }
                    AddTrack();
                }
                else if (type == "GGA" && f.Length > 9) { int n; int.TryParse(f[7], out n); inUse = f[6] == "0" ? 0 : n; double h = D(f[8]); if (!double.IsNaN(h)) hdop = h; double a = D(f[9]); if (f[6] != "0" && !double.IsNaN(a)) alt = a; }
                else if (type == "GSA" && f.Length > 17)
                {
                    int m; int.TryParse(f[2], out m); mode = m; string id = f.Length > 18 && f[18].Length > 0 ? f[18] : null; bool first = (Mono.Utc - gsaAt).TotalMilliseconds > 300; gsaAt = Mono.Utc; if (first) usedNew = new HashSet<string>();
                    for (int i = 3; i <= 14; i++) { int p; if (int.TryParse(f[i], out p) && p > 0) usedNew.Add(Sys(talker, p, id) + p); } used = usedNew;
                }
                else if (type == "GSV" && f.Length > 3)
                {
                    int msgs, n; int.TryParse(f[1], out msgs); int.TryParse(f[2], out n); int extra = (f.Length - 4) % 4; string key = talker + (extra == 1 ? f[f.Length - 1] : ""); List<Sat> l;
                    if (n == 1 || !skyNew.TryGetValue(key, out l)) skyNew[key] = l = new List<Sat>();
                    for (int i = 4; i + 3 < f.Length; i += 4) { int p, e, a, s; if (!int.TryParse(f[i], out p)) continue; if (!int.TryParse(f[i + 1], out e)) e = -1; if (!int.TryParse(f[i + 2], out a)) a = -1; int.TryParse(f[i + 3], out s); l.Add(new Sat { Sys = Sys(talker, p, null), Prn = p, El = e, Az = a, Snr = s }); }
                    if (n >= msgs) { sky[key] = l; skyNew.Remove(key); }
                }
            }
        }
        static DateTime gsaAt;

        // ---- where the station is. Null when there's no GPS to go by. While the fix is lost, the last good place, standing still.
        public static Dictionary<string, object> Where()
        {
            if (Follow) lock (gate) { if (double.IsNaN(posLat)) return null; bool ok = HasFix; return new Dictionary<string, object> { { "lat", Math.Round(posLat, 6) }, { "lon", Math.Round(posLon, 6) }, { "spd", ok && spd >= 2 ? spd : 0.0 }, { "crs", crs } }; }
            if (PosFrom == PiGps.Id) return PiGps.Where();   // 3.83.0: the Pi's place, only when chosen
            if (PosFrom.Length > 0) { var g = Links.GpsOf(PosFrom); if (g != null) return new Dictionary<string, object> { { "lat", Convert.ToDouble(g["lat"]) }, { "lon", Convert.ToDouble(g["lon"]) }, { "spd", Convert.ToDouble(g["spd"]) }, { "crs", Convert.ToDouble(g["crs"]) } }; }
            return null;
        }
        static string LastPath { get { return Path.Combine(Program.AppDataDir, "gps-last.txt"); } }
        static void LoadLast() { try { if (File.Exists(LastPath)) { var p = File.ReadAllText(LastPath).Split(' '); posLat = D(p[0]); posLon = D(p[1]); if (double.IsNaN(posLon)) posLat = double.NaN; } } catch (Exception qx) { Noticed.Note(qx); } }

        // ---- SmartBeaconing: more often when moving fast, at each turn, and every 30 minutes when parked
        static readonly Dictionary<string, KeyValuePair<DateTime, double>> sent = new Dictionary<string, KeyValuePair<DateTime, double>>();
        public static bool BeaconDue(string key, Dictionary<string, object> w, DateTime now)
        {
            double mph = Convert.ToDouble(w["spd"]) * 1.15078, c = Convert.ToDouble(w["crs"]); KeyValuePair<DateTime, double> l;
            lock (sent)
            {
                if (!sent.TryGetValue(key, out l)) { sent[key] = new KeyValuePair<DateTime, double>(now, c); return true; }
                double gap = mph < 3 ? 30 : mph >= 60 ? 1.5 : Math.Min(10, 1.5 * 60 / mph), since = (now - l.Key).TotalMinutes, d = Math.Abs(c - l.Value) % 360; if (d > 180) d = 360 - d;
                if (since < gap && !(mph >= 5 && since >= .25 && d > 30 + 255 / mph)) return false;
                sent[key] = new KeyValuePair<DateTime, double>(now, c); return true;
            }
        }

        // ---- the track, kept on this computer
        class Pt { public DateTime T; public double La, Lo, Al, Sp, Cr; }
        static readonly List<Pt> track = new List<Pt>(); static double trackKm; static string trackDay = "";
        static string TrackDir { get { return Path.Combine(Program.AppDataDir, "tracks"); } }
        static string DayFile(string day) { return Path.Combine(TrackDir, day + ".csv"); }
        static void LoadTrack()
        {
            lock (gate)
            {
                trackDay = DateTime.Now.ToString("yyyy-MM-dd", Inv); track.Clear(); trackKm = 0;
                try { if (File.Exists(DayFile(trackDay))) foreach (var l in File.ReadAllLines(DayFile(trackDay))) { var p = l.Split(','); if (p.Length < 5) continue; Put(new Pt { T = DateTime.Parse(p[0], Inv, DateTimeStyles.AdjustToUniversal), La = D(p[1]), Lo = D(p[2]), Al = D(p[3]), Sp = D(p[4]) }); } } catch (Exception qx) { Noticed.Note(qx); }
                try { if (Directory.Exists(TrackDir)) foreach (var f in Directory.GetFiles(TrackDir, "*.csv")) if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-31)) File.Delete(f); } catch (Exception qx) { Noticed.Note(qx); }
            }
        }
        static void Put(Pt p) { if (track.Count > 0) { var q = track[track.Count - 1]; double k = Airports.Km(q.La, q.Lo, p.La, p.Lo); if (k < 5 || (p.T - q.T).TotalMinutes < 10) trackKm += k; } track.Add(p); }
        static void AddTrack()
        {
            if (!Tracks || Demo.Playing) return; if (DateTime.Now.ToString("yyyy-MM-dd", Inv) != trackDay) LoadTrack();
            var q = track.Count > 0 ? track[track.Count - 1] : null; double m = q == null ? 1e9 : Airports.Km(q.La, q.Lo, posLat, posLon) * 1000, turn = q == null ? 0 : Math.Abs(q.Cr - crs) % 360; if (turn > 180) turn = 360 - turn;
            if (q != null && !(m >= 50 || (m >= 10 && turn > 20) || (m >= 10 && Math.Abs((DateTime.UtcNow - q.T).TotalSeconds) > 60))) return;
            var p = new Pt { T = DateTime.UtcNow, La = posLat, Lo = posLon, Al = alt, Sp = spd, Cr = crs }; Put(p);
            try { Directory.CreateDirectory(TrackDir); File.AppendAllText(DayFile(trackDay), string.Join(",", p.T.ToString("yyyy-MM-ddTHH:mm:ssZ", Inv), p.La.ToString("0.000000", Inv), p.Lo.ToString("0.000000", Inv), double.IsNaN(p.Al) ? "" : p.Al.ToString("0.0", Inv), p.Sp.ToString("0.0", Inv)) + "\r\n"); } catch (Exception qx) { Noticed.Note(qx); }
        }
        public static string Gpx()
        {
            lock (gate)
            {
                if (track.Count == 0) throw new Exception("There's no track to save yet today.");
                var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<gpx version=\"1.1\" creator=\"CommsUnit\" xmlns=\"http://www.topografix.com/GPX/1/1\">\n<trk><name>" + System.Security.SecurityElement.Escape((Station.Call() ?? "CommsUnit") + " " + trackDay) + "</name>\n<trkseg>\n"); Pt q = null;
                foreach (var p in track) { if (q != null && (p.T - q.T).TotalMinutes > 30 && Airports.Km(q.La, q.Lo, p.La, p.Lo) > 1) sb.Append("</trkseg>\n<trkseg>\n"); q = p; sb.Append("<trkpt lat=\"" + p.La.ToString("0.000000", Inv) + "\" lon=\"" + p.Lo.ToString("0.000000", Inv) + "\">" + (double.IsNaN(p.Al) ? "" : "<ele>" + p.Al.ToString("0.0", Inv) + "</ele>") + "<time>" + p.T.ToString("yyyy-MM-ddTHH:mm:ssZ", Inv) + "</time></trkpt>\n"); }
                return sb + "</trkseg></trk>\n</gpx>\n";
            }
        }
        public static void FakeSlow(double ms) { if (Devices.Fake) { fakeSlow = ms; lock (gate) offs.Clear(); } }
        public static void NewTrack() { lock (gate) { track.Clear(); trackKm = 0; try { if (File.Exists(DayFile(trackDay))) File.Move(DayFile(trackDay), Path.Combine(TrackDir, trackDay + "-" + DateTime.Now.ToString("HHmmss", Inv) + ".csv")); } catch (Exception qx) { Noticed.Note(qx); } } }

        // ---- the time: how far this computer's clock is off (positive: slow), from the GPS here or a linked CommsUnit's
        static double fakeSlow, peerOff = double.NaN; static DateTime peerAt; static string peerName = "", clockNote = ""; static bool needAdmin; static DateTime lastSet = DateTime.MinValue, asked = DateTime.MinValue; static string lastSrc = "";
        static double OwnOff { get { lock (gate) return HasFix && offs.Count >= 8 ? offs.Max() : double.NaN; } }
        // 3.90.0: internet time first, then a Pi Feeder's, this GPS, and a linked CommsUnit that has one of them.
        static double Best(out string src) { double o = TrueTime.Off(out src); return double.IsNaN(o) ? Off(out src) : o; }
        static double Off(out string src)
        {
            double o = OwnOff; src = "this GPS"; if (!double.IsNaN(o)) return o;
            if ((Mono.Utc - peerAt).TotalSeconds < 200) { src = peerName; return peerOff; }
            src = ""; return double.NaN;
        }
        // For the notice about a wrong clock: how far this one is off, and by what.
        public static Dictionary<string, object> Clock() { string src; double o = Best(out src); return new Dictionary<string, object> { { "off", double.IsNaN(o) ? null : (object)Math.Round(o) }, { "src", src } }; }
        // What a linked CommsUnit asks for: this computer's time, corrected by the internet's or the GPS. Not without a good fix.
        public static bool Time(out double ms) { ms = 0; string ts; double o = TrueTime.Off(out ts); if (!double.IsNaN(o)) { ms = Jobs.Now() + o; return true; } o = OwnOff; if (!ShareTime || double.IsNaN(o) || Math.Abs(o) > 86400000.0) return false; ms = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds + o; return true; }
        public static void PeerTime(string name, double off) { lock (gate) { peerOff = off; peerAt = Mono.Utc; peerName = name; } }

        [StructLayout(LayoutKind.Sequential)] struct SYSTEMTIME { public ushort Y, M, W, D, H, Mi, S, Ms; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetSystemTime(ref SYSTEMTIME t);
        static bool Shift(double ms, out int err)
        {
            err = 0; if (Devices.Fake) { if (Mono.FakeSkew != 0) Mono.FakeSkew += (long)ms; else fakeSlow -= ms; return true; }
            var t = DateTime.UtcNow.AddMilliseconds(ms); var s = new SYSTEMTIME { Y = (ushort)t.Year, M = (ushort)t.Month, D = (ushort)t.Day, H = (ushort)t.Hour, Mi = (ushort)t.Minute, S = (ushort)t.Second, Ms = (ushort)t.Millisecond };
            if (SetSystemTime(ref s)) return true; err = Marshal.GetLastWin32Error(); return false;
        }
        // CommsUnit.exe --shift-clock <ms>: run once with administrator rights when the user presses Set the clock now
        public static int ShiftArg(string v) { double ms; int e; return double.TryParse(v, NumberStyles.Float, Inv, out ms) && Math.Abs(ms) < 50 * 366 * 86400000.0 && Shift(ms, out e) ? 0 : 1; }
        static void AfterSet(double ms, string src) { Links.ClockMoved(ms); lock (gate) { offs.Clear(); peerAt = DateTime.MinValue; asked = DateTime.MinValue; lastSet = Mono.Utc; } clockNote = ""; needAdmin = false; lastSrc = src; Log.Write("Clock: moved " + (ms / 1000).ToString("+0.00;-0.00", Inv) + " s, from " + src); }
        public static void SetNow()
        {
            string src; double o = Best(out src); if (double.IsNaN(o)) throw new Exception("There's nothing to set the clock by right now: no internet time, no GPS, and no linked CommsUnit that has either."); if (Math.Abs(o) > 86400000.0 && src != TrueTime.Internet && src != TrueTime.Pi) throw new Exception("The GPS gives a date more than a day away from this computer's. Check the date first: some older receivers send a wrong one.");
            int err; if (Shift(o, out err)) { AfterSet(o, src); ThreadPool.QueueUserWorkItem(_ => { try { Links.StatusNow(); } catch (Exception qx) { Noticed.Note(qx); } }); return; }
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--shift-clock " + o.ToString("0", Inv)) { UseShellExecute = true, Verb = "runas" }))
                { if (!p.WaitForExit(60000) || p.ExitCode != 0) throw new Exception("Windows didn't change the clock."); }
            }
            catch (System.ComponentModel.Win32Exception) { throw new Exception("Windows needs your permission to change the clock, and it wasn't given."); }
            AfterSet(o, src); ThreadPool.QueueUserWorkItem(_ => { try { Links.StatusNow(); } catch (Exception qx) { Noticed.Note(qx); } });   // the linked ones see it's right again
        }
        static void ClockTick()
        {
            string src; double o = Off(out src); if (double.IsNaN(o)) return;
            if (Math.Abs(o) > 86400000.0) { clockNote = "The GPS gives a date more than a day away, so the clock is left alone. Some older receivers send a wrong date."; return; } clockNote = "";
            lock (gate) if (!SetClock || needAdmin || Math.Abs(o) < 500 || (src == "this GPS" && offs.Count < 20) || (Mono.Utc - lastSet).TotalSeconds < 60) return;
            int err; if (Shift(o, out err)) AfterSet(o, src); else { needAdmin = true; Log.Write("Clock: Windows didn't allow the change (error " + err + "); it needs administrator rights"); }
        }

        static int ticks; static double sentLat = double.NaN, sentLon; static DateTime sentAt = DateTime.MinValue; static bool sentFix; static int busy;
        static void Tick()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            try
            {
                ticks++; if (ticks > (Devices.Fake ? 3 : 20)) TrueTime.Tick(Links.ClocksDiffer); ClockTick(); Keep(); bool fix; double la, lo; lock (gate) { fix = HasFix; la = posLat; lo = posLon; if (!fix && state == "ok") { good = 0; } }
                // linked CommsUnits hear about a move within 10 seconds, and at once when the fix comes or goes
                if (On && Share && Links.Linked && (fix != sentFix && (Mono.Utc - sentAt).TotalSeconds > 3 || fix && (Mono.Utc - sentAt).TotalSeconds >= 10 && (double.IsNaN(sentLat) || Airports.Km(sentLat, sentLon, la, lo) > .03))) { sentFix = fix; sentLat = la; sentLon = lo; sentAt = Mono.Utc; ThreadPool.QueueUserWorkItem(_ => Links.StatusNow()); }
                string ts; if (double.IsNaN(OwnOff) && double.IsNaN(TrueTime.Off(out ts)) && (Mono.Utc - asked).TotalSeconds > (double.IsNaN(peerOff) || (Mono.Utc - peerAt).TotalSeconds > 200 ? 10 : 60)) { asked = Mono.Utc; Links.AskTime(); }
                if (ticks % 60 == 0 && fix) try { File.WriteAllText(LastPath, la.ToString("0.000000", Inv) + " " + lo.ToString("0.000000", Inv)); } catch (Exception qx) { Noticed.Note(qx); }
            }
            catch (Exception ex) { Log.Write("GPS: " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }

        // ---- for linked CommsUnits and the window
        public static Dictionary<string, object> ForLinks()
        {
            string src; double o = Best(out src); var d = new Dictionary<string, object> { { "clk", double.IsNaN(o) ? null : (object)Math.Round(o) }, { "clkSrc", src == "this GPS" ? "own" : src }, { "clkSet", SetClock }, { "time", src == TrueTime.Internet || src == TrueTime.Pi } };
            lock (gate) { d["has"] = On && Share; if (On && Share) { bool f = HasFix; d["fix"] = f; d["mode"] = mode; d["sats"] = inUse; d["spd"] = f && spd >= 2 ? Math.Round(spd, 1) : 0.0; d["crs"] = Math.Round(crs); if (ShareTime && f) d["time"] = true; d["lat"] = double.IsNaN(posLat) ? null : (object)Math.Round(posLat, 6); d["lon"] = double.IsNaN(posLat) ? null : (object)Math.Round(posLon, 6); d["sky"] = SkyText(); } }
            if (!On && Share) PiGps.ForLinks(d);   // 3.96.0: no GPS here, but one on a Pi
            return d;
        }
        // 3.76.0: the satellites, short enough for the link: "G5 71 40 46 1;..." is GPS 5, 71 degrees up, bearing 40, 46 dB, in use
        static string SkyText() { return string.Join(";", Overhead().Values.OrderBy(s => s.Sys).ThenBy(s => s.Prn).Select(s => s.Sys + s.Prn + " " + s.El + " " + s.Az + " " + s.Snr + " " + (used.Contains(s.Sys + s.Prn) ? 1 : 0))); }
        // Each satellite once, with its best signal when the receiver hears it on two bands
        static Dictionary<string, Sat> Overhead() { var sats = new Dictionary<string, Sat>(); foreach (var s in sky.Values.SelectMany(x => x)) { Sat q; if (!sats.TryGetValue(s.Sys + s.Prn, out q) || q.Snr < s.Snr) sats[s.Sys + s.Prn] = s; } return sats; }
        static void Keep()
        {
            List<GpsSky.Sat> l; bool f, mv; int m; double la, lo;
            lock (gate) { if (state != "ok") return; l = Overhead().Values.Select(s => new GpsSky.Sat { K = s.Sys + s.Prn, El = s.El, Az = s.Az, Db = s.Snr, Use = used.Contains(s.Sys + s.Prn) }).ToList(); f = HasFix; m = mode; la = posLat; lo = posLon; mv = spd >= 2; }
            GpsSky.Sample(l, m, f, la, lo, mv);
        }
        public static Dictionary<string, object> Get()
        {
            string src; double o = Best(out src); Func<double, int, object> N = (v, n) => double.IsNaN(v) ? null : (object)Math.Round(v, n);
            lock (gate)
            {
                bool f = HasFix; var sats = Overhead();
                return new Dictionary<string, object> {
                    { "cfg", new Dictionary<string, object> { { "com", Com }, { "baud", BaudSet }, { "follow", Flag("gpsFollow", true) }, { "smart", Smart }, { "track", Tracks }, { "clock", SetClock ? "set" : "warn" }, { "share", Share }, { "shareTime", Flag("gpsShareTime", true) }, { "posFrom", PosFrom } } },
                    { "state", state }, { "detail", detail }, { "hint", state == "lost" ? hint : "" }, { "baud", baud }, { "fix", f }, { "mode", mode }, { "inUse", inUse }, { "lat", N(posLat, 6) }, { "lon", N(posLon, 6) }, { "alt", f ? N(alt, 1) : null }, { "spd", f ? (object)(spd >= 2 ? Math.Round(spd, 1) : 0.0) : null }, { "crs", Math.Round(crs) }, { "acc", f && !double.IsNaN(hdop) ? (object)Math.Round(hdop * 5) : null },
                    { "utc", state == "ok" && utc > DateTime.MinValue && (Mono.Utc - heardAt).TotalSeconds < 5 ? utc.ToString("yyyy-MM-ddTHH:mm:ssZ", Inv) : null },
                    { "sats", sats.Values.OrderBy(s => s.Sys == "G" ? 0 : s.Sys == "R" ? 1 : s.Sys == "E" ? 2 : 3).ThenBy(s => s.Prn).Select(s => (object)new Dictionary<string, object> { { "s", s.Sys }, { "n", s.Prn }, { "el", s.El }, { "az", s.Az }, { "db", s.Snr }, { "use", used.Contains(s.Sys + s.Prn) } }).ToList() },
                    { "clock", new Dictionary<string, object> { { "off", double.IsNaN(o) ? null : (object)Math.Round(o) }, { "src", src }, { "admin", needAdmin }, { "note", clockNote }, { "set", lastSet > DateTime.MinValue ? (object)Jobs.Epoch(lastSet) : null }, { "setFrom", lastSrc } } },
                    { "track", new Dictionary<string, object> { { "km", Math.Round(trackKm, 2) }, { "pts", track.Count } } }, { "peers", Links.GpsPeers() }, { "pi", PiGps.Get() } };
            }
        }
    }
}
