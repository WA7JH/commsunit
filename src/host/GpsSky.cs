using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CommsUnit
{
    // 3.74.0: the GPS sky over time, for the 3D sky view: where each satellite was in the last 3 hours, kept in memory, one
    // sample a minute; and which parts of the sky are blocked here, from satellites that ought to be heard there and aren't.
    // Blocked sky takes hours, so it's kept in gps-sky.txt and goes on after a restart, until the station moves.
    static class GpsSky
    {
        public class Sat { public string K; public int El, Az, Db; public bool Use; }
        class Shot { public long T; public int Mode; public List<Sat> S; }
        static readonly object gate = new object(); static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly List<Shot> shots = new List<Shot>(); static DateTime last = DateTime.MinValue; static int every = 60;
        // The sky in 24 directions by 9 heights (15 by 10 degrees): how many samples had a satellite there, and in how many it was weak or silent
        const int Dirs = 24, Highs = 9; static int[] seen = new int[Dirs * Highs], weak = new int[Dirs * Highs]; static int mins; static double la = double.NaN, lo; static bool loaded; static int unsaved;
        static string PathOf { get { return Path.Combine(Program.AppDataDir, "gps-sky.txt"); } }

        static void Load()
        {
            if (loaded) return; loaded = true;
            try
            {
                if (!File.Exists(PathOf)) return; var l = File.ReadAllLines(PathOf); if (l.Length < 3) return; var p = l[0].Split(' ');
                var a = l[1].Split(' ').Select(int.Parse).ToArray(); var b = l[2].Split(' ').Select(int.Parse).ToArray(); if (a.Length != seen.Length || b.Length != seen.Length) return;
                double y = double.Parse(p[0], Inv), x = double.Parse(p[1], Inv); mins = int.Parse(p[2]); la = y; lo = x; seen = a; weak = b;
            }
            catch (Exception qx) { Noticed.Note(qx); }
        }
        static void Save() { unsaved = 0; try { File.WriteAllLines(PathOf, new[] { la.ToString("0.00000", Inv) + " " + lo.ToString("0.00000", Inv) + " " + mins, string.Join(" ", seen), string.Join(" ", weak) }); } catch (Exception qx) { Noticed.Note(qx); } }
        static void Clear() { seen = new int[Dirs * Highs]; weak = new int[Dirs * Highs]; mins = 0; }

        // Called every second; takes one a minute.
        public static void Sample(List<Sat> sats, int mode, bool fix, double lat, double lon, bool moving)
        {
            lock (gate)
            {
                if (sats.Count == 0 || (Mono.Utc - last).TotalSeconds < every) return; last = Mono.Utc; Load(); long now = Jobs.Now();
                shots.RemoveAll(x => x.T > now || now - x.T > 3 * 3600000L + 60000); shots.Add(new Shot { T = now, Mode = fix ? mode : 0, S = sats });
                if (!fix || moving || double.IsNaN(lat)) return;
                if (double.IsNaN(la) || Airports.Km(la, lo, lat, lon) > .1) { Clear(); la = lat; lo = lon; }
                // Only systems this receiver really listens to. SBAS and QZSS are often listed and never used.
                var heard = new HashSet<char>(sats.Where(s => s.Db > 0).Select(s => s.K[0])); mins++;
                foreach (var s in sats) { if (s.El < 5 || s.Az < 0 || s.K[0] == 'S' || s.K[0] == 'J' || !heard.Contains(s.K[0])) continue; int c = s.Az % 360 / 15 + Math.Min(Highs - 1, s.El / 10) * Dirs; seen[c]++; if (s.Db < 20) weak[c]++; }
                if (++unsaved >= 10) Save();
            }
        }
        public static void Off() { lock (gate) { shots.Clear(); last = DateTime.MinValue; } }
        public static void FakeEvery(int s) { if (Devices.Fake) lock (gate) { every = s; last = DateTime.MinValue; } }

        static List<object> Blocked(out int known)
        {
            var bad = new List<object>(); known = 0;
            for (int i = 0; i < seen.Length; i++) { if (seen[i] < 10) continue; known++; if (weak[i] * 10 >= seen[i] * 6) bad.Add(new object[] { i % Dirs * 15, i / Dirs * 10 }); }
            return bad;
        }
        // ---- 3.76.0: a linked CommsUnit looking at this GPS gets what it hasn't got yet, one line a minute, packed
        public static Dictionary<string, object> ForLink(long since)
        {
            lock (gate)
            {
                Load(); int known; var bad = Blocked(out known);
                var t = string.Join("\n", shots.Where(x => x.T > since).Select(x => x.T + "|" + x.Mode + "|" + string.Join(";", x.S.Select(s => s.K + " " + s.El + " " + s.Az + " " + s.Db + " " + (s.Use ? 1 : 0)))));
                return new Dictionary<string, object> { { "now", Jobs.Now() }, { "mins", mins }, { "known", known }, { "blocked", bad }, { "shots", Zip(t) } };
            }
        }
        public static string Zip(string t)
        {
            if (t.Length == 0) return "";
            using (var ms = new MemoryStream())
            {
                using (var z = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Compress, true)) { var b = System.Text.Encoding.ASCII.GetBytes(t); z.Write(b, 0, b.Length); }
                return Convert.ToBase64String(ms.ToArray());
            }
        }
        // The same from a linked CommsUnit, in this computer's time
        class FarSky { public List<Shot> Shots = new List<Shot>(); public object Blocked = new object[0]; public int Mins, Known; public long Shift, Asked = -99999; }
        static readonly Dictionary<string, FarSky> far = new Dictionary<string, FarSky>();
        static List<Sat> Read(string t)
        {
            var l = new List<Sat>(); foreach (var x in (t ?? "").Split(';')) { var p = x.Split(' '); int e, a, d; if (p.Length == 5 && p[0].Length > 1 && int.TryParse(p[1], out e) && int.TryParse(p[2], out a) && int.TryParse(p[3], out d)) l.Add(new Sat { K = p[0], El = e, Az = a, Db = d, Use = p[4] == "1" }); }
            return l;
        }
        public static void FromLink(string id, Dictionary<string, object> d)
        {
            var got = new List<Shot>(); var b64 = Convert.ToString(d["shots"]);
            if (b64.Length > 0)
                using (var z = new System.IO.Compression.GZipStream(new MemoryStream(Convert.FromBase64String(b64)), System.IO.Compression.CompressionMode.Decompress)) using (var rd = new StreamReader(z))
                { string line; while (got.Count < 400 && (line = rd.ReadLine()) != null) { var p = line.Split('|'); long t; int m; if (p.Length == 3 && long.TryParse(p[0], out t) && int.TryParse(p[1], out m)) got.Add(new Shot { T = t, Mode = m, S = Read(p[2]) }); } }
            lock (gate)
            {
                FarSky f; if (!far.TryGetValue(id, out f)) far[id] = f = new FarSky();
                long now = Convert.ToInt64(d["now"]); f.Shift = Jobs.Now() - now; long last = f.Shots.Count > 0 ? f.Shots[f.Shots.Count - 1].T : 0;
                f.Shots.AddRange(got.Where(x => x.T > last)); f.Shots.RemoveAll(x => x.T > now + 60000 || now - x.T > 3 * 3600000L + 60000);
                f.Blocked = d["blocked"]; f.Mins = Convert.ToInt32(d["mins"]); f.Known = Convert.ToInt32(d["known"]);
            }
        }
        // What's known of a linked CommsUnit's sky. Looking asks it for more, at most every 4 seconds, so nothing is sent while nobody looks.
        public static Dictionary<string, object> GetFar(string id, bool all)
        {
            FarSky f; long since; bool ask;
            lock (gate) { if (!far.TryGetValue(id, out f)) far[id] = f = new FarSky(); ask = Mono.Ms - f.Asked > 4000; if (ask) f.Asked = Mono.Ms; since = f.Shots.Count > 0 ? f.Shots[f.Shots.Count - 1].T : 0; }
            if (ask) Links.AskSky(id, since);
            if (!all) return new Dictionary<string, object> { { "ok", true } };
            lock (gate) return new Dictionary<string, object> { { "now", Jobs.Now() }, { "mins", f.Mins }, { "known", f.Known }, { "blocked", f.Blocked }, { "shots", Pack(f.Shots, f.Shift) } };
        }
        static List<object> Pack(List<Shot> l, long shift) { return l.Select(x => (object)new Dictionary<string, object> { { "t", x.T + shift }, { "m", x.Mode }, { "s", x.S.Select(s => (object)new object[] { s.K, s.El, s.Az, s.Db, s.Use ? 1 : 0 }).ToList() } }).ToList(); }

        public static Dictionary<string, object> Get()
        {
            lock (gate)
            {
                Load(); int known; var bad = Blocked(out known);
                return new Dictionary<string, object> { { "now", Jobs.Now() }, { "mins", mins }, { "known", known }, { "blocked", bad },
                    { "shots", Pack(shots, 0) } };
            }
        }
    }
}
