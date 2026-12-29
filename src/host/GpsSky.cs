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

        public static Dictionary<string, object> Get()
        {
            lock (gate)
            {
                Load(); var bad = new List<object>(); int known = 0;
                for (int i = 0; i < seen.Length; i++) { if (seen[i] < 10) continue; known++; if (weak[i] * 10 >= seen[i] * 6) bad.Add(new object[] { i % Dirs * 15, i / Dirs * 10 }); }
                return new Dictionary<string, object> { { "now", Jobs.Now() }, { "mins", mins }, { "known", known }, { "blocked", bad },
                    { "shots", shots.Select(x => (object)new Dictionary<string, object> { { "t", x.T }, { "m", x.Mode }, { "s", x.S.Select(s => (object)new object[] { s.K, s.El, s.Az, s.Db, s.Use ? 1 : 0 }).ToList() } }).ToList() } };
            }
        }
    }
}
