// CommsUnit. Presentation mode and the simulation.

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
    // ---------------------------------------------------------------- Presentation mode: record traffic, then replay it with nothing transmitted
    // A recording is a folder under recordings/: events.jsonl (offset ms + the event as sent to the window), meta.json,
    // and optionally radar/<n>/z/x/y.png snapshots taken every 5 minutes around your station.
    static class Demo
    {
        static readonly object gate = new object();
        static string Root { get { return Path.Combine(Program.AppDataDir, "recordings"); } }
        static readonly HashSet<string> Traffic = new HashSet<string> { "adsb", "ais", "aton", "is", "line", "drones" };
        // ---- recording
        public static bool Recording; static StreamWriter rw; static DateTime recStart; static string recDir; static int recMinutes; static bool recRadar;
        static long recEvents; static Timer recTimer; static List<long> snaps = new List<long>();
        public static void StartRecording(int minutes, bool radar)
        {
            lock (gate)
            {
                if (Recording) throw new Exception("Already recording.");
                if (Playing) throw new Exception("Stop the replay first.");
                recStart = DateTime.UtcNow; recMinutes = Math.Max(1, Math.Min(240, minutes)); recRadar = radar; recEvents = 0; snaps = new List<long>();
                recDir = Path.Combine(Root, DateTime.Now.ToString("yyyy-MM-dd_HHmm"));
                if (Directory.Exists(recDir)) recDir += "-" + DateTime.Now.ToString("ss");
                Directory.CreateDirectory(recDir);
                rw = new StreamWriter(Path.Combine(recDir, "events.jsonl"), false, new UTF8Encoding(false));
                Recording = true;
                recTimer = new Timer(_ => RecTick(), null, 0, 30000);
            }
            Log.Write("Presentation mode: recording for up to " + recMinutes + " minutes" + (radar ? ", with weather radar" : ""));
            Changed();
        }
        static int lastSnapMin = -1;
        static void RecTick()
        {
            if (!Recording) return;
            var el = DateTime.UtcNow - recStart;
            if (el.TotalMinutes >= recMinutes) { StopRecording(); return; }
            lock (gate) try { rw.Flush(); } catch (Exception qx) { Noticed.Note(qx); }
            int m5 = (int)(el.TotalMinutes / 5);
            if (recRadar && m5 != lastSnapMin) { lastSnapMin = m5; long off = (long)el.TotalMilliseconds; ThreadPool.QueueUserWorkItem(_ => Snap(off)); }
            Changed();
        }
        // Radar around your station at zooms 6 to 9, about 50 tiles a snapshot.
        static void Snap(long off)
        {
            var pos = Station.Pos(); if (pos == null) return;
            double lat = Convert.ToDouble(pos["lat"]), lon = Convert.ToDouble(pos["lon"]);
            int idx; lock (gate) { idx = snaps.Count; snaps.Add(off); }
            int got = 0;
            for (int z = 6; z <= 9; z++)
            {
                int x0 = TileX(lon - 1.8, z), x1 = TileX(lon + 1.8, z), y0 = TileY(lat + 1.2, z), y1 = TileY(lat - 1.2, z);
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++)
                    try
                    {
                        var data = Weather.FetchTile("nexrad-n0q-900913", z, x, y);
                        if (data == null) continue;
                        var f = Path.Combine(recDir, "radar", idx.ToString(), z.ToString(), x.ToString(), y + ".png");
                        Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, data); got++;
                    }
                    catch (Exception qx) { Noticed.Note(qx); }
            }
            if (got == 0) Log.Write("Presentation mode: couldn't get the weather radar for this snapshot");
        }
        static int TileX(double lon, int z) { return (int)Math.Floor((lon + 180) / 360 * (1 << z)); }
        static int TileY(double lat, int z) { double r = lat * Math.PI / 180; return (int)Math.Floor((1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * (1 << z)); }
        public static void Capture(Dictionary<string, object> ev)
        {
            object t; if (!ev.TryGetValue("type", out t) || !Traffic.Contains(Convert.ToString(t))) return;
            if (Convert.ToString(t) == "line" && Convert.ToString(ev.ContainsKey("tool") ? ev["tool"] : "") != "direwolf") return;
            var copy = new Dictionary<string, object>(ev); copy.Remove("seq"); copy.Remove("job");
            if (Convert.ToString(t) == "drones") copy["drones"] = ((System.Collections.IEnumerable)ev["drones"]).Cast<Dictionary<string, object>>().Select(d => { var c = new Dictionary<string, object>(d); c["pilot"] = null; return c; }).ToList();   // recordings don't keep where pilots were
            string line = "{\"t\":" + (long)(DateTime.UtcNow - recStart).TotalMilliseconds + ",\"e\":" + Program.Json.Serialize(copy) + "}";
            lock (gate) { if (!Recording) return; try { rw.WriteLine(line); recEvents++; } catch (Exception qx) { Noticed.Note(qx); } }
        }
        public static void StopRecording()
        {
            lock (gate)
            {
                if (!Recording) return;
                Recording = false; try { recTimer.Dispose(); } catch (Exception qx) { Noticed.Note(qx); }
                try { rw.Close(); } catch (Exception qx) { Noticed.Note(qx); }
                var meta = new Dictionary<string, object> { { "created", DateTime.Now.ToString("o") }, { "ms", (long)(DateTime.UtcNow - recStart).TotalMilliseconds }, { "events", recEvents }, { "radar", recRadar && snaps.Count > 0 }, { "snaps", snaps } };
                File.WriteAllText(Path.Combine(recDir, "meta.json"), Program.Json.Serialize(meta));
            }
            Log.Write("Presentation mode: recording saved (" + recEvents + " events)");
            Changed();
        }
        // ---- playing
        public static bool Playing; static string playName; static double speed = 1; static int playGen; static bool wasTnc; static List<long> playSnaps = new List<long>(); static string playDir;
        static long playLen; static DateTime playStart;   // playStart: when offset 0 of this loop "began", in real time scaled by speed
        static bool simOn; static string simTod = "real";
        public static void PlaySim(double spd, string tod, bool emergency)
        {
            var pos = Station.Pos(); if (pos == null) throw new Exception("Set your station's location first (Configuration), so the simulation has somewhere to happen.");
            if (Recording) throw new Exception("Stop recording first.");
            var evs = Sim.Build(Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]), emergency);
            Start("simulation", null, Sim.Length, new List<long>(), evs, spd, true, tod == "day" || tod == "night" ? tod : "real");
        }
        public static void Play(string name, double spd)
        {
            string dir = Folder(name);
            var meta = Meta(dir); if (meta == null) throw new Exception("That recording is missing or still being made.");
            long len = Convert.ToInt64(meta["ms"]); if (len < 1000) throw new Exception("That recording is too short to play.");
            var evs = new List<KeyValuePair<long, Dictionary<string, object>>>();
            foreach (var l in File.ReadLines(Path.Combine(dir, "events.jsonl")))
                try { var d = Program.Json.Deserialize<Dictionary<string, object>>(l); evs.Add(new KeyValuePair<long, Dictionary<string, object>>(Convert.ToInt64(d["t"]), (Dictionary<string, object>)d["e"])); } catch (Exception qx) { Noticed.Note(qx); }
            if (Recording) throw new Exception("Stop recording first.");
            Start(name, dir, len, Convert.ToBoolean(meta["radar"]) ? ((System.Collections.IEnumerable)meta["snaps"]).Cast<object>().Select(Convert.ToInt64).ToList() : new List<long>(), evs, spd, false, "real");
        }
        static void Start(string name, string dir, long len, List<long> snapsIn, List<KeyValuePair<long, Dictionary<string, object>>> evs, double spd, bool sim, string tod)
        {
            int g;
            lock (gate)
            {
                g = ++playGen;
                if (!Playing) wasTnc = Jobs.TncRunning;
                Playing = true; playName = name; playDir = dir; speed = spd == 2 || spd == 4 ? spd : 1; playLen = len; simOn = sim; simTod = tod;
                playSnaps = snapsIn;
            }
            Log.Write("Presentation mode: " + (sim ? "running the simulation" : "replaying " + name) + " at " + speed + "x; nothing will be transmitted");
            if (Jobs.TncRunning) Jobs.StopTnc();      // no beacons, digipeating, igate or anything else on the air
            AprsIs.Reconnect();                        // parks the APRS-IS connection while replaying
            Changed();
            new Thread(() => Loop(g, evs)) { IsBackground = true, Name = "replay" }.Start();
        }
        public static void SetSpeed(double spd)
        {
            lock (gate) { if (!Playing) return; double now = Offset(); speed = spd == 2 || spd == 4 ? spd : 1; playStart = DateTime.UtcNow.AddMilliseconds(-now / speed); }
            Changed();
        }
        static double Offset() { return (DateTime.UtcNow - playStart).TotalMilliseconds * speed; }
        static void Loop(int g, List<KeyValuePair<long, Dictionary<string, object>>> evs)
        {
            while (Playing && g == playGen)
            {
                lock (gate) playStart = DateTime.UtcNow;
                Events.Publish(new Dictionary<string, object> { { "type", "demoLoop" }, { "ts", Jobs.Now() } });
                foreach (var kv in evs)
                {
                    while (Playing && g == playGen && Offset() < kv.Key) Thread.Sleep(Math.Max(5, Math.Min(250, (int)((kv.Key - Offset()) / speed))));
                    if (!Playing || g != playGen) return;
                    var e = new Dictionary<string, object>(kv.Value);
                    e["ts"] = Jobs.Now(); e["replay"] = true;
                    if (Convert.ToString(e["type"]) == "line") e["type"] = "rline";
                    Events.Publish(e, Convert.ToString(e["type"]) != "rline");
                }
                while (Playing && g == playGen && Offset() < playLen) Thread.Sleep(200);
            }
        }
        public static void StopPlaying()
        {
            bool restart;
            lock (gate) { if (!Playing) return; Playing = false; playGen++; restart = wasTnc; playSnaps = new List<long>(); }
            Log.Write("Presentation mode: replay stopped");
            Events.PurgeReplay();   // so the page that reloads on exit doesn't draw the replayed traffic again
            AprsIs.Reconnect();
            if (restart) ThreadPool.QueueUserWorkItem(_ => Jobs.StartTnc());
            Changed();
        }
        // Radar while replaying a recording that has it: the snapshot for the playback time (minus the loop frame's minutes).
        public static byte[] RadarTile(string layer, string z, string x, string y)
        {
            List<long> sn; string dir; double off;
            lock (gate) { if (!Playing || playSnaps.Count == 0) return null; sn = playSnaps; dir = playDir; off = Offset(); }
            var m = System.Text.RegularExpressions.Regex.Match(layer, @"-m(\d+)m$"); if (m.Success) off -= int.Parse(m.Groups[1].Value) * 60000;
            int idx = 0; for (int i = 0; i < sn.Count; i++) if (sn[i] <= off) idx = i;
            var f = Path.Combine(dir, "radar", idx.ToString(), z, x, y + ".png");
            try { return File.Exists(f) ? File.ReadAllBytes(f) : new byte[0]; } catch { return new byte[0]; }
        }
        public static string RadarValid() { lock (gate) return Playing && playSnaps.Count > 0 ? DateTime.UtcNow.AddMinutes(-2).ToString("yyyy-MM-ddTHH:mm:00Z") : null; }
        // ---- list, delete, status
        static string Folder(string name)
        {
            if (string.IsNullOrEmpty(name) || !System.Text.RegularExpressions.Regex.IsMatch(name, @"^[0-9A-Za-z_\-]+$")) throw new Exception("No such recording.");
            return Path.Combine(Root, name);
        }
        static Dictionary<string, object> Meta(string dir)
        {
            try { var f = Path.Combine(dir, "meta.json"); return File.Exists(f) ? Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)) : null; } catch { return null; }
        }
        public static List<object> List()
        {
            var r = new List<object>();
            if (!Directory.Exists(Root)) return r;
            foreach (var d in new DirectoryInfo(Root).GetDirectories().OrderByDescending(x => x.Name))
            {
                var m = Meta(d.FullName); if (m == null) continue;
                long bytes = 0; try { bytes = d.GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch (Exception qx) { Noticed.Note(qx); }
                r.Add(new Dictionary<string, object> { { "name", d.Name }, { "created", m["created"] }, { "ms", m["ms"] }, { "events", m["events"] }, { "radar", m["radar"] }, { "bytes", bytes } });
            }
            return r;
        }
        public static void Delete(string name)
        {
            if (Playing && playName == name) throw new Exception("Stop the replay first.");
            if (Recording && recDir != null && Path.GetFileName(recDir) == name) throw new Exception("Stop recording first.");
            var d = Folder(name); if (Directory.Exists(d)) Directory.Delete(d, true);
            Changed();
        }
        public static Dictionary<string, object> Status()
        {
            lock (gate)
            {
                var d = new Dictionary<string, object> { { "recording", Recording }, { "playing", Playing } };
                if (Recording) { d["elapsed"] = (long)(DateTime.UtcNow - recStart).TotalMilliseconds; d["minutes"] = recMinutes; d["events"] = recEvents; d["radar"] = recRadar; d["snaps"] = snaps.Count; try { d["bytes"] = new DirectoryInfo(recDir).GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch (Exception qx) { Noticed.Note(qx); } }
                if (Playing) { d["sim"] = simOn; d["tod"] = simTod; d["simNote"] = simOn ? Sim.Note : ""; d["name"] = playName; d["speed"] = speed; d["offset"] = (long)Offset(); d["length"] = playLen; d["radar"] = playSnaps.Count > 0; }
                return d;
            }
        }
        static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "demo" }, { "state", Status() }, { "ts", Jobs.Now() } }); }
    }

    // ---------------------------------------------------------------- Presentation mode simulation: five two-minute scenes around
    // your station that show the map's features one at a time, with captions. Ships and buoys are placed on water and vehicles
    // and buildings on land, read from the map tiles (saved, or fetched when online). Played like a recording: nothing is sent.
    static class Sim
    {
        const int LoopMs = 600000;
        static double lat0, lon0, cosl;
        public static string Note = "";
        static double[] At(double xKm, double yKm) { return new[] { lat0 + yKm / 111.32, lon0 + xKm / (111.32 * cosl) }; }
        static double[] Lerp(double[] a, double[] b, double f) { return new[] { a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f }; }
        static double Km(double[] a, double[] b) { double dy = (b[0] - a[0]) * 111.32, dx = (b[1] - a[1]) * 111.32 * cosl; return Math.Sqrt(dx * dx + dy * dy); }
        static double Brg(double[] a, double[] b) { double dy = (b[0] - a[0]), dx = (b[1] - a[1]) * cosl; return (Math.Atan2(dx, dy) * 180 / Math.PI + 360) % 360; }
        static double[] Run(double[] p, double hdg, double kt, double t) { double km = kt * 1.852 * t / 3600, r = hdg * Math.PI / 180; return new[] { p[0] + km * Math.Cos(r) / 111.32, p[1] + km * Math.Sin(r) / (111.32 * cosl) }; }
        // ---- land and water from the map tiles (zoom 12, about 38 m a pixel)
        static readonly Dictionary<string, System.Drawing.Bitmap> tiles = new Dictionary<string, System.Drawing.Bitmap>();
        static int known, unknown;
        static bool? Water(double[] p)
        {
            const int z = 12; double n = 1 << z;
            double px = (p[1] + 180) / 360 * n * 256, r = p[0] * Math.PI / 180, py = (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * n * 256;
            int tx = (int)(px / 256), ty = (int)(py / 256); string k = tx + "/" + ty;
            System.Drawing.Bitmap bmp;
            if (!tiles.TryGetValue(k, out bmp))
            {
                bmp = null;
                try { var data = Tiles.Get(z, tx, ty); if (data != null && data.Length > 0) bmp = new System.Drawing.Bitmap(new MemoryStream(data)); } catch { bmp = null; }
                tiles[k] = bmp;
            }
            if (bmp == null) { unknown++; return null; }
            known++;
            var c = bmp.GetPixel(Math.Min(255, Math.Max(0, (int)(px - tx * 256))), Math.Min(255, Math.Max(0, (int)(py - ty * 256))));
            return Math.Abs(c.R - 170) < 16 && Math.Abs(c.G - 211) < 16 && Math.Abs(c.B - 223) < 16;   // OpenStreetMap water
        }
        static bool Line(double[] a, double[] b, bool water)
        {
            int steps = Math.Max(4, (int)(Km(a, b) / 0.15));
            for (int i = 0; i <= steps; i++) { var w = Water(Lerp(a, b, (double)i / steps)); if (w == null || w.Value != water) return false; }
            return true;
        }
        class Map { public List<double[]> water = new List<double[]>(), land = new List<double[]>(), shore = new List<double[]>(); public bool ok; }
        static Map Survey()
        {
            var m = new Map(); known = unknown = 0;
            for (double y = -16; y <= 16; y += 0.8) for (double x = -16; x <= 16; x += 0.8)
                {
                    var p = At(x, y); var w = Water(p); if (w == null) continue;
                    (w.Value ? m.water : m.land).Add(p);
                }
            foreach (var p in m.water)
                if (m.land.Any(q => Km(p, q) < 0.9) && Water(Lerp(p, p, 0)) == true) m.shore.Add(p);
            m.ok = known > 300 && m.water.Count > 20 && m.land.Count > 20;
            return m;
        }
        // A straight run of the wanted kind, minKm to maxKm long, as near the station as possible.
        static double[][] Route(Map m, bool water, double minKm, double maxKm, Random rnd, List<double[][]> used)
        {
            var pool = water ? m.water : m.land; double[][] best = null; double bestD = 1e9;
            for (int i = 0; i < 400 && pool.Count > 1; i++)
            {
                var a = pool[rnd.Next(pool.Count)]; var b = pool[rnd.Next(pool.Count)]; double d = Km(a, b);
                if (d < minKm || d > maxKm) continue;
                double mid = Km(Lerp(a, b, .5), At(0, 0)); if (mid >= bestD) continue;
                if (used.Any(u => Km(Lerp(u[0], u[1], .5), Lerp(a, b, .5)) < 1.5)) continue;
                if (!Line(a, b, water)) continue;
                best = new[] { a, b }; bestD = mid;
            }
            if (best != null) used.Add(best);
            return best;
        }
        static double[] Spot(List<double[]> pool, Random rnd, List<double[]> used, double[] fallback)
        {
            for (int i = 0; i < 200 && pool.Count > 0; i++) { var p = pool[rnd.Next(pool.Count)]; if (Km(p, At(0, 0)) > 14 || used.Any(u => Km(u, p) < 1.2)) continue; used.Add(p); return p; }
            return fallback;
        }
        static string Lat(double v) { var h = v >= 0 ? 'N' : 'S'; v = Math.Abs(v); int d = (int)v; return d.ToString("00") + ((v - d) * 60).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture) + h; }
        static string Lon(double v) { var h = v >= 0 ? 'E' : 'W'; v = Math.Abs(v); int d = (int)v; return d.ToString("000") + ((v - d) * 60).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture) + h; }
        static void Add(List<KeyValuePair<long, Dictionary<string, object>>> evs, long t, Dictionary<string, object> e) { evs.Add(new KeyValuePair<long, Dictionary<string, object>>(t, e)); }
        static void Packet(List<KeyValuePair<long, Dictionary<string, object>>> evs, long t, string src, string info)
        {
            Add(evs, t, new Dictionary<string, object> { { "type", "line" }, { "tool", "direwolf" }, { "s", "out" }, { "text", src + " audio level = 42(12/9)   ___||||||___" } });
            Add(evs, t + 5, new Dictionary<string, object> { { "type", "line" }, { "tool", "direwolf" }, { "s", "out" }, { "text", "[0.4] " + src + ">APDW16,WIDE1-1:" + info } });
        }
        static string Ll(double[] p, char t, char s) { return Lat(p[0]) + t + Lon(p[1]) + s; }
        static string Cs(double hdg, double kt) { return kt > 0 ? ((int)Math.Round(hdg) % 360).ToString("000") + "/" + ((int)Math.Round(kt)).ToString("000") : ""; }
        // Vehicles are objects from SIM-1, so each scene can remove them when it ends.
        static void Obj(List<KeyValuePair<long, Dictionary<string, object>>> evs, long t, string name, double[] p, char tb, char sym, double hdg, double kt, string comment, bool kill = false)
        {
            Packet(evs, t, "SIM-1", ";" + name.PadRight(9) + (kill ? "_" : "*") + DateTime.UtcNow.ToString("ddHHmm") + "z" + Ll(p, tb, sym) + Cs(hdg, kt) + comment);
        }
        static void Caption(List<KeyValuePair<long, Dictionary<string, object>>> evs, long t, int scene, string title, string text, string focus)
        {
            Add(evs, t, new Dictionary<string, object> { { "type", "simCaption" }, { "scene", scene }, { "of", 5 }, { "title", title }, { "text", text }, { "focus", focus ?? "" } });
        }
        public static List<KeyValuePair<long, Dictionary<string, object>>> Build(double lat, double lon, bool emergency)
        {
            lat0 = lat; lon0 = lon; cosl = Math.Cos(lat * Math.PI / 180); tiles.Clear();
            var evs = new List<KeyValuePair<long, Dictionary<string, object>>>();
            var rnd = new Random(7); var map = Survey(); var usedR = new List<double[][]>(); var usedP = new List<double[]>();
            Note = map.ok ? "" : "The map around your station isn't saved and CommsUnit is offline, so ships and vehicles are placed without checking land and water.";
            Func<bool, double, double, double[], double[], double[][]> R = (water, mn, mx, fa, fb) => (map.ok ? Route(map, water, mn, mx, rnd, usedR) : null) ?? new[] { fa, fb };
            Func<bool, double[], double[]> P = (water, fb) => map.ok ? Spot(water ? map.water : map.land, rnd, usedP, fb) : fb;
            Func<double[]> ShoreSpot = () => map.ok && map.shore.Count > 0 ? Spot(map.shore, rnd, usedP, At(-1, .5)) : At(-1 + rnd.NextDouble() * 2, rnd.NextDouble() * 2);
            // ---- background for the whole loop: buoys, houses, EOC, hospital, a repeater tower, a weather station
            var buoys = new[] { ShoreSpot(), ShoreSpot(), ShoreSpot(), ShoreSpot() };
            string[] ch = { "Fl G 4s", "Fl R 2.5s", "Q R", "Fl W 6s" }, col = { "G", "R", "R", "W" };
            for (int ms = 0; ms < LoopMs; ms += 120000)
            {
                var al = new List<object>();
                for (int i = 0; i < 4; i++)
                    al.Add(new Dictionary<string, object> { { "mmsi", "99366990" + i }, { "name", "SIM LIGHTED BUOY " + (i + 1) }, { "atype", 22 }, { "lat", Math.Round(buoys[i][0], 6) }, { "lon", Math.Round(buoys[i][1], 6) }, { "virt", false }, { "off", false },
                        { "ll", new Dictionary<string, object> { { "name", "SIM LIGHTED BUOY " + (i + 1) }, { "char", ch[i] }, { "color", col[i] }, { "llnr", "" }, { "type", "Lighted buoy" }, { "struct", "" }, { "lat", buoys[i][0] }, { "lon", buoys[i][1] }, { "range", 4.0 }, { "height", 0.0 } } } });
                Add(evs, ms + 300, new Dictionary<string, object> { { "type", "aton" }, { "atons", al }, { "gone", new object[0] } });
            }
            var home1 = P(false, At(-5, 6)); var home2 = P(false, At(4, -5)); var eoc = P(false, At(2, 4)); var hosp = P(false, At(-7, -8)); var tower = P(false, At(6, 2)); var wx = P(false, At(6, 9));
            for (int ms = 0; ms < LoopMs; ms += 120000)
            {
                Packet(evs, ms + 1000, "W7HOME", "!" + Ll(home1, '/', '-') + "Home station");
                Packet(evs, ms + 1500, "KD7ABC", "!" + Ll(home2, '/', 'y') + "Yagi at home");
                Packet(evs, ms + 2000, "SIMEOC", "!" + Ll(eoc, '/', 'o') + "Emergency operations center");
                Packet(evs, ms + 2500, "SIMHOS", "!" + Ll(hosp, '/', 'h') + "Hospital net station");
                Packet(evs, ms + 3000, "W7RPT", "!" + Ll(tower, '/', 'r') + "146.980 repeater");
                Packet(evs, ms + 3500, "W7WX", "!" + Ll(wx, '/', '_') + "270/005g012t046r000p002P002h86b10142Sim weather");
            }
            // ---- aircraft helper: a list of planes per tick, with "gone" when a scene ends
            Func<string, string, string, string, double[], double, int, int, int, string, int, string, bool, string, Dictionary<string, object>> A =
                (hex, call, type, desc, pos, trk, kt, alt, vr, fam, bl, role, gnd, sq) => new Dictionary<string, object> {
                    { "hex", hex }, { "call", call }, { "lat", Math.Round(pos[0], 5) }, { "lon", Math.Round(pos[1], 5) }, { "n", null }, { "owner", null }, { "model", null }, { "role", role },
                    { "alt", alt }, { "spd", kt }, { "trk", (int)Math.Round(trk) % 360 }, { "bands", new[] { "1090" } }, { "rb", false }, { "sq", sq }, { "em", "" },
                    { "kind", fam == "small" ? "small" : fam.StartsWith("h") || fam == "v22" ? "heli" : "large" }, { "fam", fam }, { "bl", bl }, { "vr", vr }, { "gnd", gnd }, { "t", type }, { "tdesc", desc }, { "cat", fam.StartsWith("h") ? "A7" : "A3" } };
            Action<int, int, Func<double, List<object>>, string[]> Air = (from, to, gen, hexes) =>
            {
                for (int ms = from; ms < to; ms += 2000) Add(evs, ms, new Dictionary<string, object> { { "type", "adsb" }, { "planes", gen((ms - from) / 1000.0) }, { "gone", new object[0] } });
                Add(evs, to, new Dictionary<string, object> { { "type", "adsb" }, { "planes", new object[0] }, { "gone", hexes } });
            };
            Func<string, string, int, int, double[], double, double, int, Dictionary<string, object>> Sh = (mmsi, name, type, status, pos, cog, sog, len) => new Dictionary<string, object> {
                { "mmsi", mmsi }, { "name", name }, { "own", false }, { "call", "" }, { "dest", "" }, { "type", type }, { "status", status }, { "lat", Math.Round(pos[0], 5) }, { "lon", Math.Round(pos[1], 5) },
                { "sog", sog }, { "cog", Math.Round(cog % 360, 1) }, { "hdg", null }, { "len", len } };
            // ---- scene 1: aircraft lights (0-2 min)
            var dep = At(-6, -10); var arr = At(14, 16); var taxi = R(false, 1.5, 3, At(8, -8), At(10, -8));
            Caption(evs, 500, 1, "Aircraft lights", "Landing lights are on below 10,000 feet. ASA123 is climbing out; SWA456 is descending toward you.", "ac:A1B2C1");
            Caption(evs, 52000, 1, "Aircraft lights", "ASA123 climbs through 10,000 feet: its landing lights switch off.", "ac:A1B2C1");
            Caption(evs, 78000, 1, "Aircraft lights", "SWA456 is on final: brightest landing lights, with the wing lights flashing in turn (wig-wag).", "ac:A1B2C2");
            Caption(evs, 100000, 1, "Aircraft lights", "UAL789 is taxiing: on the ground it shows only a short taxi light.", "ac:A1B2C3");
            Air(0, 120000, t => {
                int a1 = (int)Math.Min(7000 + 3000 * t / 60, 14000), a2 = (int)Math.Max(6000 - 2500 * t / 60, 900); double tf = (t % 60) / 60;
                var tp = (int)(t / 60) % 2 == 0 ? Lerp(taxi[0], taxi[1], tf) : Lerp(taxi[1], taxi[0], tf); double th = (int)(t / 60) % 2 == 0 ? Brg(taxi[0], taxi[1]) : Brg(taxi[1], taxi[0]);
                return new List<object> {
                    A("A1B2C1", "ASA123", "B739", "BOEING 737-900", Run(dep, 20, 250, t), 20, 250, a1, a1 < 14000 ? 3000 : 0, "narrow", 0, "", false, "1200"),
                    A("A1B2C2", "SWA456", "B738", "BOEING 737-800", Run(arr, 215, 180, t), 215, 180, a2, a2 > 900 ? -2500 : 0, "narrow", 0, "", false, "3412"),
                    A("A1B2C3", "UAL789", "A320", "AIRBUS A-320", tp, th, 14, 0, 0, "narrow", 0, "", true, "2201") }; }, new[] { "A1B2C1", "A1B2C2", "A1B2C3" });
            // ---- scene 2: ferries and ships (2-4 min)
            var fr1 = R(true, 4, 9, At(-6, -2), At(6, 3)); var fr2 = R(true, 3, 7, At(-9, 8), At(-2, 12)); var cut = R(true, 3, 8, At(-4, -12), At(0, -4));
            var cargo = R(true, 4, 10, At(2, -20), At(2, -8)); var anch = P(true, At(-1.5, 6)); var late = R(true, 3, 8, At(-2, 20), At(-2, 10));
            Caption(evs, 120500, 2, "Ferries and ships", "Ferries are double-ended. The bridge at the front shows red and green; the one at the back shows white.", "sh:366772980");
            Caption(evs, 150000, 2, "Ferries and ships", "USCG ACTIVE: Coast Guard ships show their real colors: cutters white with the red and blue stripe, icebreakers red, buoy tenders black.", "sh:366999101");
            Caption(evs, 180000, 2, "Ferries and ships", "This ship showed only its MMSI until its name arrived: now it's PACIFIC STAR.", "sh:366999107");
            Caption(evs, 205000, 2, "Ferries and ships", "PACIFIC TANKER is at anchor: white anchor lights fore and aft. Buoys flash their charted patterns.", "sh:538999103");
            for (int ms = 120000; ms < 240000; ms += 4000)
            {
                double t = (ms - 120000) / 1000.0, f1 = (t / 120.0), f2 = (t / 120.0);
                var ships = new List<object> {
                    Sh("366772980", "WENATCHEE", 60, 0, Lerp(fr1[0], fr1[1], f1), Brg(fr1[0], fr1[1]), 15, 140),
                    Sh("366773070", "KITSAP", 60, 0, Lerp(fr2[1], fr2[0], f2), Brg(fr2[1], fr2[0]), 13, 100),
                    Sh("366999101", "USCG ACTIVE", 35, 0, Lerp(cut[0], cut[1], t / 120), Brg(cut[0], cut[1]), 12, 64),
                    Sh("477999102", "EVER SIMULATED", 71, 0, Lerp(cargo[0], cargo[1], t / 120), Brg(cargo[0], cargo[1]), 14, 300),
                    Sh("538999103", "PACIFIC TANKER", 80, 1, anch, 160, 0, 220),
                    Sh("366999107", t >= 60 ? "PACIFIC STAR" : "", t >= 60 ? 70 : 0, 0, Lerp(late[0], late[1], t / 120), Brg(late[0], late[1]), 11, 190) };
                Add(evs, ms + 500, new Dictionary<string, object> { { "type", "ais" }, { "ships", ships }, { "gone", new object[0] } });
            }
            Add(evs, 240000, new Dictionary<string, object> { { "type", "ais" }, { "ships", new object[0] }, { "gone", new[] { "366772980", "366773070", "366999101", "477999102", "538999103", "366999107" } } });
            // ---- scene 3: emergency vehicles (4-6 min)
            var pol = R(false, 3, 8, At(-10, 2), At(-4, 4)); var amb = R(false, 3, 8, At(6, -10), At(2, -5)); var eng = R(false, 3, 8, At(12, 10), At(7, 6)); var work = P(false, At(8, 3));
            Caption(evs, 240500, 3, "Emergency vehicles", "APRS vehicles are drawn from above and turned to their course. KCSO-12 is on patrol.", "obj:KCSO-12");
            Caption(evs, 270000, 3, "Emergency vehicles", "KCSO-12's comment changes to \"Responding code 3\": its light bar starts flashing.", "obj:KCSO-12");
            Caption(evs, 300000, 3, "Emergency vehicles", "MEDIC31 and ENG41 are en route; DOT-5's amber beacon flashes at the work zone.", "obj:ENG41");
            for (int ms = 240000; ms < 360000; ms += 10000)
            {
                double t = (ms - 240000) / 1000.0, f = t / 120;
                Obj(evs, ms + 1000, "KCSO-12", Lerp(pol[0], pol[1], f), '/', 'P', Brg(pol[0], pol[1]), 30, t >= 30 ? "Responding code 3" : "Patrol");
                Obj(evs, ms + 2000, "MEDIC31", Lerp(amb[0], amb[1], f), '/', 'a', Brg(amb[0], amb[1]), 35, "En route to hospital");
                Obj(evs, ms + 3000, "ENG41", Lerp(eng[0], eng[1], f), '/', 'f', Brg(eng[0], eng[1]), 28, "Responding");
                Obj(evs, ms + 4000, "DOT-5", work, '\\', 'j', 0, 0, "Road work, emergency lights on");
            }
            Caption(evs, 330000, 3, "Emergency vehicles", "A drone is up over the work zone. The dashed line leads to its pilot, as the drone broadcasts it (Remote ID).", "dr:SIMDRONE0001");
            for (int ms = 240000; ms < 360000; ms += 1000)
            {
                double t = (ms - 240000) / 1000.0, a = t * 3.6 % 360, r = a * Math.PI / 180;
                var dp = new[] { work[0] + 0.25 * Math.Cos(r) / 111.32, work[1] + 0.25 * Math.Sin(r) / (111.32 * cosl) };
                Add(evs, ms + 700, new Dictionary<string, object> { { "type", "drones" }, { "gone", new object[0] }, { "drones", new List<object> { new Dictionary<string, object> { { "id", "SIMDRONE0001" }, { "idt", "serial" }, { "ua", "Helicopter or multirotor" },
                    { "lat", Math.Round(dp[0], 6) }, { "lon", Math.Round(dp[1], 6) }, { "alt", 350 }, { "hgt", 200 }, { "hgtRef", "takeoff" }, { "spd", 30 }, { "trk", (int)(a + 90) % 360 }, { "vr", 0 }, { "status", "airborne" }, { "op", "" }, { "desc", "Simulated" }, { "rssi", null },
                    { "from", new[] { "Simulation" } }, { "lost", false }, { "pilot", new Dictionary<string, object> { { "lat", Math.Round(work[0], 6) }, { "lon", Math.Round(work[1], 6) }, { "kind", "live" } } } } } } });
            }
            Add(evs, 360000, new Dictionary<string, object> { { "type", "drones" }, { "drones", new object[0] }, { "gone", new[] { "SIMDRONE0001" } } });
            foreach (var n in new[] { "KCSO-12", "MEDIC31", "ENG41", "DOT-5" }) Obj(evs, 359000, n, At(0, 0), '/', '>', 0, 0, "", true);
            // ---- scene 4: school bus (6-8 min)
            var bus = R(false, 2, 5, At(-4, -6), At(-3, -3)); var car = R(false, 3, 8, At(-14, -3), At(-8, -2)); var bike = R(false, 1, 3, At(-2, -3), At(-1, -5));
            Caption(evs, 360500, 4, "School bus", "BUS-7 is on its route. Other traffic keeps moving: a car and a bicycle.", "obj:BUS-7");
            Caption(evs, 400000, 4, "School bus", "BUS-7 slows for a stop: the amber lights flash.", "obj:BUS-7");
            Caption(evs, 430000, 4, "School bus", "BUS-7 has stopped for students: the red lights flash and the stop arm is out.", "obj:BUS-7");
            Caption(evs, 465000, 4, "School bus", "Doors closed: BUS-7 pulls away and the lights go off.", "obj:BUS-7");
            for (int ms = 360000; ms < 480000; ms += 5000)
            {
                double t = (ms - 360000) / 1000.0; double bf = t < 40 ? t / 40 * .6 : t < 70 ? .6 + (t - 40) / 30 * .1 : t < 105 ? .7 : .7 + (t - 105) / 15 * .3;
                double bk = t < 40 ? 22 : t < 70 ? 8 : t < 105 ? 0 : 20; string bc = t >= 40 && t < 105 ? "Loading students" : "Route 7";
                Obj(evs, ms + 1000, "BUS-7", Lerp(bus[0], bus[1], bf), '/', 'U', Brg(bus[0], bus[1]), bk, bc);
                if (ms % 10000 == 0) { Obj(evs, ms + 2000, "W7SIM-9", Lerp(car[0], car[1], t / 120), '/', '>', Brg(car[0], car[1]), 40, "Mobile"); Obj(evs, ms + 3000, "N7BIKE", Lerp(bike[0], bike[1], t / 120), '/', 'b', Brg(bike[0], bike[1]), 10, "Bike to work"); }
            }
            foreach (var n in new[] { "BUS-7", "W7SIM-9", "N7BIKE" }) Obj(evs, 479000, n, At(0, 0), '/', '>', 0, 0, "", true);
            // ---- scene 5: helicopters and the night (8-10 min)
            var hov = P(true, At(-3, 4));
            Caption(evs, 480500, 5, "Helicopters", "Rotors have the real number of blades for each type. C6541, a Coast Guard MH-65, hovers low over the water.", "ac:ADF7C8");
            Caption(evs, 515000, 5, "Helicopters", "PAT22 is a Chinook: two three-blade rotors turning opposite ways. VM22 is an Osprey.", "ac:AE1234");
            Caption(evs, 550000, 5, "Night lights", "After dark, houses show a porch light, the EOC and hospital light their windows, and W7RPT's tower flashes red.", "W7RPT");
            if (emergency) Caption(evs, 570000, 5, "Emergency", "N172SP squawks 7700: it flashes red and the alarm sounds.", "ac:A3C4D5");
            Air(480000, 600000, t => {
                double c = t / 30; var l = new List<object> {
                    A("ADF7C8", "C6541", "AS65", "AEROSPATIALE AS-365", new[] { hov[0] + .004 * Math.Sin(c), hov[1] + .006 * Math.Cos(c) }, (c * 180 / Math.PI + 90) % 360, 20, 300, 0, "h65", 4, "cg", false, "1277"),
                    A("AE1234", "PAT22", "H47", "BOEING CH-47", Run(At(-14, -10), 50, 130, t), 50, 130, 2500, 0, "h47", 3, "mil", false, "4012"),
                    A("AE5678", "VM22", "V22", "BELL-BOEING V-22", Run(At(14, -12), 320, 200, t), 320, 200, 3500, 0, "v22", 0, "mil", false, "4013"),
                    A("A2B3C5", "N44RH", "R44", "ROBINSON R-44", Run(At(10, 6), 290, 95, t), 290, 95, 1100, 0, "heli", 2, "", false, "1200") };
                if (emergency && t >= 90) l.Add(A("A3C4D5", "N172SP", "C172", "CESSNA 172", Run(At(-8, 10), 120, 105, t), 120, 105, 2500, -300, "small", 0, "", false, "7700"));
                return l; }, new[] { "ADF7C8", "AE1234", "AE5678", "A2B3C5", "A3C4D5" });
            evs.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (var b in tiles.Values) if (b != null) b.Dispose(); tiles.Clear();
            return evs;
        }
        public static long Length { get { return LoopMs; } }
    }
}
