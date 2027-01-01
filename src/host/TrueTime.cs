// CommsUnit. The right time, to tell whether this computer's clock is wrong (3.90.0).
// Asked the NTP way, which takes the network's delay out: the internet first, then a Pi SkyHarbor Feeder whose GPS has a fix.
// Nothing here changes the clock. GpsFeed.SetNow does that, when somebody presses the button.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace CommsUnit
{
    static class TrueTime
    {
        public const double Wrong = 10000;                    // off by more than this is worth a notice: linked units, logs and digital modes suffer
        public const string Internet = "internet time", Pi = "the Pi's GPS";
        static readonly string[] Servers = { "time.windows.com", "time.cloudflare.com" };   // the first is the one Windows itself uses
        static readonly object gate = new object(); static double right = double.NaN; static long at, askedAt = -1; static string src = ""; static int busy;

        static double PcMs { get { return Jobs.Now(); } }
        // How far this computer's clock is off, in ms (positive: slow). NaN when nothing has said lately.
        // The right time is carried on by the steady clock, so it stays right when somebody changes Windows' clock.
        public static double Off(out string from) { lock (gate) { from = src; return double.IsNaN(right) || Mono.Ms - at > 8 * 3600000L ? double.NaN : right + (Mono.Ms - at) - PcMs; } }

        // From the timer, once a second: at the start, every 6 hours, and every 5 minutes while linked clocks disagree.
        public static void Tick(bool disagree)
        {
            long wait = askedAt < 0 ? 0 : double.IsNaN(right) ? 600000 : 6 * 3600000L; if (disagree) wait = Math.Min(wait, Devices.Fake ? 3000 : 300000);
            if (askedAt >= 0 && Mono.Ms - askedAt < wait) return; if (Interlocked.Exchange(ref busy, 1) == 1) return; askedAt = Mono.Ms;
            ThreadPool.QueueUserWorkItem(_ => { try { Ask(); } catch (Exception qx) { Noticed.Note(qx); } finally { busy = 0; } });
        }
        static void Ask()
        {
            string test = Devices.Fake ? Settings.Get("ntpTest") ?? "" : null;   // the checks never ask the internet
            if (test != null) { int c = test.LastIndexOf(':'); if (c > 0) Try(test.Substring(0, c), int.Parse(test.Substring(c + 1)), Internet); return; }
            foreach (var s in Servers) if (Try(s, 123, Internet)) return;
            if (PiGps.On) Try(PiGps.Host, 123, Pi);
        }
        static bool Try(string host, int port, string name)
        {
            double best = double.NaN, rtt = 2000; long when = 0;
            for (int i = 0; i < 3; i++) { double r, t; if (!Query(host, port, out t, out r)) { if (i == 0) return false; continue; } if (r < rtt) { rtt = r; best = t; when = Mono.Ms; } }
            if (double.IsNaN(best)) return false; lock (gate) { right = best; at = when; src = name; } return true;
        }
        // One question and answer (RFC 4330). now: the right time the moment the answer came, in ms since 1970.
        static bool Query(string host, int port, out double now, out double rtt)
        {
            now = rtt = 0;
            try
            {
                var q = new byte[48]; q[0] = 0x23; var mark = new byte[8]; new Random().NextBytes(mark); mark.CopyTo(q, 40);   // a mark of our own instead of our time: the answer has to bring it back
                using (var u = new UdpClient())
                {
                    u.Client.ReceiveTimeout = 2500; u.Connect(host, port); var sw = System.Diagnostics.Stopwatch.StartNew(); u.Send(q, 48);
                    var ep = new IPEndPoint(IPAddress.Any, 0); var a = u.Receive(ref ep); double took = sw.Elapsed.TotalMilliseconds;
                    if (a.Length < 48 || (a[0] & 7) != 4 || a[0] >> 6 == 3 || a[1] == 0 || a[1] > 15) return false;   // not a server, or one that doesn't know the time itself
                    for (int i = 0; i < 8; i++) if (a[24 + i] != mark[i]) return false;
                    double got = Ms(a, 32), left = Ms(a, 40); if (left <= 0 || left < got) return false; rtt = Math.Max(0, took - (left - got)); now = left + rtt / 2; return true;
                }
            }
            catch (SocketException) { return false; }
        }
        static double Ms(byte[] b, int i)
        {
            ulong s = (ulong)b[i] << 24 | (ulong)b[i + 1] << 16 | (ulong)b[i + 2] << 8 | b[i + 3], f = (ulong)b[i + 4] << 24 | (ulong)b[i + 5] << 16 | (ulong)b[i + 6] << 8 | b[i + 7];
            if (s < 0x80000000UL) s += 0x100000000UL;   // the seconds start again in 2036
            return (s - 2208988800.0) * 1000 + f * 1000.0 / 4294967296.0;
        }
    }
}
