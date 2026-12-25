using System;
using System.Diagnostics;
using System.IO;

namespace CommsUnit
{
    // 3.66.2: a clock nobody can set. DateTime.UtcNow and Jobs.Now() follow Windows' clock, which a GPS, Windows or the user can set
    // back; a wait or a limit measured by them then lasts that much longer (a transmit tone didn't stop). Measure every wait, limit
    // and "how long ago" with this one. Use the PC's clock only for times that are shown, saved or sent.
    static class Mono
    {
        static readonly DateTime start = DateTime.UtcNow; static readonly Stopwatch run = Stopwatch.StartNew();
        public static DateTime Utc { get { return start + run.Elapsed; } }                       // about the time of day, but it only goes forward
        public static long Ms { get { return (long)(Utc - new DateTime(1970, 1, 1)).TotalMilliseconds; } }
        public static long Wall(long ms) { return ms + Jobs.Now() - Ms; }                        // one of Ms's times, as the PC's clock would show it
        public static long FakeSkew;                                                             // for the tests: Jobs.Now() that much off

        // How long since a time that was saved by the PC's clock. One later than now was saved before the clock was set back: long ago.
        public static long Since(long at) { long d = Jobs.Now() - at; return d < -1500 ? long.MaxValue / 2 : d; }
        public static double FileMinutes(string file) { double m = (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalMinutes; return m < -.1 ? double.MaxValue : m; }
        // How far the PC's clock was set back since the last call with the same variable (0 at first, so one since CommsUnit started counts), in ms; otherwise 0.
        public static long WentBack(ref long seen)
        {
            long off = Jobs.Now() - Ms, was = seen; seen = off;
            return was - off > 1500 ? was - off : 0;
        }
    }
}
