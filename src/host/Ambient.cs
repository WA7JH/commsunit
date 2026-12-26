using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace CommsUnit
{
    // 3.71.0: the Roku's ambient sound, for rest and sleep, as one MP3 stream without an end. The surf used to be a file that the Roku
    // started again every minute, with a pause each time, and the horn and the airliner were played beside it, which a Roku didn't do.
    // Now both are in the stream itself: src/ambient.bin (made by tools/make-roku-sounds.py) holds a minute of surf and stretches of
    // the same surf with a sound far off in it, which take its place frame for frame. What comes when is drawn here, for each TV.
    class Ambient
    {
        class Clip { public int Kind, At; public byte[][] Frames; }
        static Clip[] clips; static readonly object gate = new object();
        static Clip[] Load()
        {
            lock (gate)
            {
                if (clips != null) return clips;
                var b = HttpServer.Resource("ambient.bin"); if (b == null) return null;
                using (var r = new BinaryReader(new MemoryStream(b)))
                {
                    if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "CUA1") return null;
                    var l = new Clip[r.ReadInt32()];
                    for (int i = 0; i < l.Length; i++)
                    {
                        var c = l[i] = new Clip { Kind = r.ReadInt32(), At = r.ReadInt32() }; var len = new int[r.ReadInt32()];
                        for (int k = 0; k < len.Length; k++) len[k] = r.ReadUInt16();
                        c.Frames = new byte[len.Length][]; for (int k = 0; k < len.Length; k++) c.Frames[k] = r.ReadBytes(len[k]);
                    }
                    return clips = l;
                }
            }
        }

        public const double FrameMs = 1152 * 1000.0 / 44100;
        readonly Clip[] all; readonly Random rnd; int at, pos, last, same; long due, n; Clip now, next;
        public Action<int, long> Heard;   // for a check: the kind and frame of each sound
        Ambient(Clip[] l, int seed) { all = l; rnd = new Random(seed); due = Frames(35 + 55 * rnd.NextDouble()); }
        public static Ambient Open(int seed) { var l = Load(); return l == null ? null : new Ambient(l, seed); }
        static long Frames(double s) { return (long)(s * 1000 / FrameMs); }
        // Quiet between two sounds: at least 50 s, three minutes or so on average, now and then up to nine. Evenly spread chance, so there's no rhythm to it.
        double Quiet() { return Math.Min(540, 50 - 120 * Math.Log(1 - rnd.NextDouble())); }
        void Pick()
        {
            int kind = rnd.Next(2) + 1; if (kind == same / 10 && same % 10 >= 2) kind = 3 - kind;   // not the same three times running
            same = kind == same / 10 ? same + 1 : kind * 10 + 1;
            var l = new List<int>(); for (int i = 1; i < all.Length; i++) if (all[i].Kind == kind && i != last) l.Add(i);
            last = l[rnd.Next(l.Count)]; next = all[last];
        }
        public byte[] Next()
        {
            var surf = all[0].Frames; byte[] f;
            if (now == null && next == null && n >= due) Pick();
            if (now == null && next != null && at == next.At) { now = next; next = null; pos = 0; if (Heard != null) Heard(now.Kind, n); }
            if (now != null) { f = now.Frames[pos++]; if (pos == now.Frames.Length) { now = null; due = n + Frames(Quiet()); } }
            else f = surf[at];
            at = (at + 1) % surf.Length; n++;
            return f;
        }

        // Sends it to one TV until it hangs up: 20 seconds at once, so a slow moment on the network isn't heard, then as fast as it plays.
        public static void Send(TcpClient c)
        {
            try
            {
                using (c)
                {
                    c.SendTimeout = 120000; var s = c.GetStream();
                    var a = Open(Guid.NewGuid().GetHashCode());
                    if (a == null) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no sound in this build")); return; }
                    var h = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: audio/mpeg\r\nCache-Control: no-cache, no-store\r\nAccept-Ranges: none\r\nConnection: close\r\n\r\n");
                    s.Write(h, 0, h.Length); long start = Mono.Ms, sent = 0; var o = new MemoryStream();
                    while (MapShare.On)
                    {
                        double ahead = sent * FrameMs - (Mono.Ms - start);
                        if (ahead < -60000) { start = Mono.Ms; sent = 0; ahead = 0; }   // this computer slept: don't send the whole night at once
                        if (ahead > 20000) { Thread.Sleep(500); continue; }
                        o.SetLength(0); for (int i = 0; i < 38; i++) { var f = a.Next(); o.Write(f, 0, f.Length); }
                        s.Write(o.GetBuffer(), 0, (int)o.Length); sent += 38;
                    }
                }
            }
            catch (IOException) { }   // the TV hung up
            catch (Exception qx) { Noticed.Note(qx); }
        }
    }
}
