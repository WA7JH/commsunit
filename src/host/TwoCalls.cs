// CommsUnit. Both calls in a Winlink radio session (3.90.0), when the control operator's class is higher than the station licensee's:
// W7CLB/WA7JH (47 CFR 97.119(e)). Operator.Ident says when that's needed; any other session is left exactly as it was.
//
// The modem's own ID has room for one call, so the two go inside the session, as a comment line of Winlink's protocol (B2F: a line
// that starts with ";" is ignored by the other end). Pat already sends one, "; GATEWAY DE CALL (GRID)"; ours goes just before it,
// then every 10 minutes and at the end, always where the protocol expects a line, never inside a message.

using System;
using System.Collections.Generic;
using System.Text;

namespace CommsUnit
{
    sealed class TwoCalls
    {
        readonly string say; readonly bool framed; readonly List<byte> raw = new List<byte>(), head = new List<byte>(); bool begun; long last;
        public int Said;
        // framed: ARDOP's data port, where every piece has its length in front (two bytes)
        public TwoCalls(string calls, bool framed) { say = "; " + calls + " control operator\r"; this.framed = framed; }

        // Takes what Pat wrote, gives what goes to the modem.
        public byte[] Pass(byte[] buf, int n)
        {
            var o = new List<byte>();
            if (!framed) { var b = new byte[n]; Array.Copy(buf, b, n); o.AddRange(Piece(b)); return o.ToArray(); }
            for (int i = 0; i < n; i++) raw.Add(buf[i]);
            while (raw.Count >= 2 && raw.Count >= 2 + (raw[0] << 8 | raw[1]))
            {
                int len = raw[0] << 8 | raw[1]; var b = raw.GetRange(2, len).ToArray(); raw.RemoveRange(0, 2 + len);
                var p = Piece(b); for (int i = 0; i < p.Length; i += 65535) { int m = Math.Min(65535, p.Length - i); o.Add((byte)(m >> 8)); o.Add((byte)m); for (int j = 0; j < m; j++) o.Add(p[i + j]); }
            }
            return o.ToArray();
        }
        byte[] Piece(byte[] b)
        {
            if (begun)
            {
                // Between messages Pat sends exactly "FF" (nothing more here) or "FQ" (goodbye): the only places a line can go in
                bool bye = b.Length == 3 && b[0] == 'F' && b[1] == 'Q' && b[2] == '\r', turn = b.Length == 3 && b[0] == 'F' && b[1] == 'F' && b[2] == '\r';
                return bye || (turn && Mono.Ms - last > 540000) ? With(b) : b;
            }
            head.AddRange(b); var all = head.ToArray(); string t = Encoding.ASCII.GetString(all); int at = 0;
            while (true)
            {
                int cr = t.IndexOf('\r', at); if (cr < 0) break; string line = t.Substring(at, cr - at);
                if (line.StartsWith("; ") && line.Contains(" DE ")) { begun = true; head.Clear(); var r = new List<byte>(); for (int i = 0; i < at; i++) r.Add(all[i]); var rest = new byte[all.Length - at]; Array.Copy(all, at, rest, 0, rest.Length); r.AddRange(With(rest)); return r.ToArray(); }
                at = cr + 1;
            }
            if (all.Length > 4096) { begun = true; head.Clear(); return all; }   // not the greeting we know: leave it alone
            // whole lines go on; the start of one waits for the rest, unless it can't be the line we look for
            bool hold = at < all.Length && all[at] == ';'; int go = hold ? at : all.Length; head.Clear(); for (int i = go; i < all.Length; i++) head.Add(all[i]);
            var outp = new byte[go]; Array.Copy(all, outp, go); return outp;
        }
        byte[] With(byte[] b) { last = Mono.Ms; Said++; var s = Encoding.ASCII.GetBytes(say); var r = new byte[s.Length + b.Length]; s.CopyTo(r, 0); b.CopyTo(r, s.Length); return r; }
    }
}
