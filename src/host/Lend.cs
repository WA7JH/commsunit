// CommsUnit. 3.77.0: radios shared between linked CommsUnits, and one sender for each automatic APRS object.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace CommsUnit
{
    // A linked station can run its Winlink session through this station's radio and modem, when the radio's owner allows it.
    // Pat, the password and the mail stay where they are: only what Pat and the modem say to each other crosses the link. The
    // station with the radio tunes it, keys it, can stop it at any time, and ends it by itself if the link goes away.
    static class Lend
    {
        static readonly object gate = new object();
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static double N(Dictionary<string, object> d, string k) { double v; return double.TryParse(S(d, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0; }
        static Dictionary<string, object> Choices { get { try { return Program.Json.DeserializeObject(Settings.Get("lend") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>(); } catch (Exception qx) { Noticed.Note(qx); return new Dictionary<string, object>(); } } }
        static string Choice(string conn) { var c = S(Choices, conn); return c == "ask" || c == "on" ? c : "off"; }
        static bool Tunable(string conn) { var o = DataLinks.OwnerOf(conn); return (o != null && o.CanTune) || (Devices.Fake && Settings.Get("lendNoCat") == "true"); }
        static readonly string[] Kinds = { "varahf", "varafm", "ardop" };
        static List<Dictionary<string, object>> Radios() { return WlMail.Paths().Where(p => p.ContainsKey("conn") && !p.ContainsKey("far") && Kinds.Contains(S(p, "kind"))).ToList(); }

        // ---- the station with the radio
        class Loan { public string Id, Conn, Kind, To, ToName, Who, State = "asking", Why = ""; public double Mhz; public int Port; public VaraLink Modem; public DataLinks.PttOwner Own; public CatPtt.RigMode Mode; public double Home; public long Seen = Mono.Ms, Since = Mono.Ms; public bool Held; public AntTune.Call Ant; public AntTune.Watcher Swr; public Tun[] T = new Tun[2]; }
        static Loan loan;
        public static object ForLinks()
        {
            var by = Radios().Where(p => Choice(S(p, "conn")) != "off" && Tunable(S(p, "conn"))).GroupBy(p => S(p, "conn")).ToList(); if (by.Count == 0) return null;
            return by.Select(g => (object)new Dictionary<string, object> { { "conn", g.Key }, { "name", S(g.First(), "name").Substring(S(g.First(), "name").IndexOf(" on ") + 4) }, { "kinds", g.Where(p => S(p, "ready") == "True").Select(p => S(p, "kind")).ToList() }, { "ask", Choice(g.Key) == "ask" }, { "busy", loan != null || WlMail.Busy } }).ToList();
        }
        public static Dictionary<string, object> Get()
        {
            var l = loan; return new Dictionary<string, object> { { "radios", Radios().GroupBy(p => S(p, "conn")).Select(g => (object)new Dictionary<string, object> { { "conn", g.Key }, { "share", Choice(g.Key) }, { "can", Tunable(g.Key) } }).ToList() },
                { "loan", l == null ? null : new Dictionary<string, object> { { "id", l.Id }, { "state", l.State }, { "to", l.ToName }, { "who", l.Who }, { "radio", Connections.List().Where(c => Connections.S(c, "id") == l.Conn).Select(c => Connections.S(c, "name")).FirstOrDefault() ?? "radio" }, { "mhz", l.Mhz }, { "kind", l.Kind } } } };
        }
        static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "lend" }, { "lend", Get() } }); ThreadPool.QueueUserWorkItem(_ => { try { Links.StatusNow(); } catch (Exception qx) { Noticed.Note(qx); } }); }
        public static Dictionary<string, object> Do(Dictionary<string, object> b)
        {
            string a = S(b, "action"); var l = loan;
            if (a == "testNet" && Devices.Fake) return AprsNet.Test(((System.Collections.IEnumerable)b["l"]).Cast<object>());
            if (a == "testPass" && Devices.Fake) { AprsNet.Pass(b, "test"); return new Dictionary<string, object>(); }
            if (a == "testOne" && Devices.Fake) { string by; if (S(b, "heard").Length > 0) { OneSender.Heard(S(b, "heard")); HeardBack.Heard(S(b, "heard"), null); } return new Dictionary<string, object> { { "how", OneSender.Pick(new List<Dictionary<string, object>> { (Dictionary<string, object>)b["st"] }, S(b, "hex"), S(b, "via"), out by) } }; }
            if (a == "share") { string c = S(b, "conn"), v = S(b, "share"); if (v != "off" && !Tunable(c)) throw new Exception("Only a radio that CommsUnit can tune (CAT) can be shared."); var d = Choices; d[c] = v; Settings.Set("lend", Program.Json.Serialize(d)); if (v == "off" && l != null && l.Conn == c) End(l, "The radio isn't shared any more."); Changed(); }
            else if (a == "allow" && l != null && l.State == "asking") ThreadPool.QueueUserWorkItem(_ => Grant(l));
            else if (a == "deny" && l != null && l.State == "asking") End(l, "They said not now."); else if (a == "stop" && l != null) End(l, "The station with the radio stopped it.");
            return Get();
        }
        // Requests over the link
        public static object From(string op, Dictionary<string, object> a, string from, string name)
        {
            if (op == "borrow")
            {
                string conn = S(a, "conn"), kind = S(a, "kind"); double f = N(a, "mhz"); string ch = Choice(conn); if (ch == "off" || Radios().All(p => S(p, "conn") != conn || S(p, "kind") != kind)) throw new Exception("That radio isn't shared.");
                if (HamBands.Need(f) < 0) throw new Exception("That isn't an amateur frequency."); Loan l;
                lock (gate) { if (loan != null) throw new Exception(loan.To == from ? "You're already using a radio there." : "Another station is using that radio."); if (WlMail.Busy) throw new Exception("The station with the radio is using it."); loan = l = new Loan { Id = Guid.NewGuid().ToString("N").Substring(0, 10), Conn = conn, Kind = kind, To = from, ToName = name, Who = S(a, "who"), Mhz = f }; }
                Watch(l); Changed(); if (ch == "on") ThreadPool.QueueUserWorkItem(_ => Grant(l)); return Reply(l);
            }
            var x = loan; if (x == null || x.Id != S(a, "id") || x.To != from) return new Dictionary<string, object> { { "state", "ended" }, { "why", lastWhy } };
            x.Seen = Mono.Ms; if (op == "return") { End(x, ""); return new Dictionary<string, object> { { "state", "ended" } }; } return Reply(x);
        }
        static Dictionary<string, object> Reply(Loan l) { return new Dictionary<string, object> { { "id", l.Id }, { "state", l.State }, { "why", l.Why } }; }
        static string lastWhy = "";
        static void Grant(Loan l)
        {
            try
            {
                if (l.State != "asking") return; l.State = "opening"; Changed(); if (!WlMail.TakeRadio()) throw new Exception("The station with the radio is using it."); l.Held = true;
                l.Modem = DataLinks.Get(l.Conn + ":" + (l.Kind == "ardop" ? "ardop" : l.Kind.Substring(4))); if (l.Modem == null) throw new Exception("The modem there isn't set up."); if (l.Modem.Connected) throw new Exception("The modem there is in a session.");
                if (!l.Modem.Ready) l.Modem.Open(() => loan != l); if (loan != l) { l.Modem.Release(); return; }
                l.Own = DataLinks.OwnerOf(l.Conn); if (l.Own != null) { var pe = l.Own.Hold(); if (pe != null) { l.Own = null; throw new Exception(DataLinks.PttOwner.Busy(pe) ? (OtherPrograms.Name ?? "Another program") + " is using the radio there." : "The radio there didn't open: " + pe); } }
                if (l.Own != null && l.Own.CanTune)
                {
                    if (l.Own.Cat != null) { l.Home = l.Own.Cat.ReadFreq(); if (l.Own.Cat.CanMode) l.Mode = l.Own.Cat.ReadMode(); } double hm = Connections.HomeMhz(l.Conn); if (hm > 0) l.Home = hm; if (l.Own.Cat != null) l.Ant = AntTune.Before(l.Conn, l.Own, l.Mhz, true, t => { }, () => { if (loan != l) throw new Exception("Stopped."); });
                    if (!l.Own.Tune(l.Mhz)) throw new Exception("The radio there wasn't tuned. " + (l.Own.TuneError ?? "")); if (l.Mode != null) { var e = l.Own.Cat.DataMode(l.Kind == "varafm", l.Mode); if (e != null) throw new Exception("The radio there: " + e); }
                    Thread.Sleep(1200);
                }
                if (l.Ant != null)
                {
                    if (!l.Ant.Same) { Thread.Sleep(Devices.Fake ? 200 : 4000); for (int i = 0; i < 60 && l.Modem.Busy && loan == l; i++) Thread.Sleep(1000); if (l.Modem.Busy) throw new Exception("The channel is busy, so the antenna there wasn't tuned."); }
                    AntTune.Ready(l.Ant, l.Mhz); l.Swr = AntTune.Watch(l.Ant, () => End(l, "NO MATCH! CHECK ANTENNA at the station with the radio: the SWR was too high."));
                }
                if (loan != l) return; l.Port = l.Modem.BeginProxy(); l.Seen = Mono.Ms; l.State = "ok";
                OpLog.Add("lend", l.ToName + " started using " + l.Modem.Name + (l.Who.Length > 0 ? " (" + l.Who + ")" : ""), l.Mhz, l.Modem.Label); Changed();
            }
            catch (Exception ex) { End(l, ex.Message); }
        }
        static void End(Loan l, string why)
        {
            lock (gate) { if (loan != l) return; loan = null; lastWhy = why; } bool was = l.State == "ok"; l.State = "ended"; foreach (var t in l.T) if (t != null) t.Close();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { if (l.Modem != null && l.Port > 0) { l.Modem.Hangup(); for (int i = 0; i < 40 && l.Modem.Connected; i++) Thread.Sleep(250); if (l.Modem.Connected) l.Modem.Send("ABORT"); l.Modem.EndProxy(); } if (l.Modem != null) l.Modem.Release(); } catch (Exception qx) { Noticed.Note(qx); }
                try { if (l.Own != null && l.Own.CanTune) { if (l.Mode != null) l.Own.Cat.Restore(l.Mode); if (l.Home > 0) l.Own.Tune(l.Home); } } catch (Exception qx) { Noticed.Note(qx); }
                if (l.Swr != null) l.Swr.Stop(); if (l.Own != null) { l.Own.Blocked = false; l.Own.Free(); }
                if (l.Held) WlMail.FreeRadio(); if (was) OpLog.Add("lend", l.ToName + " finished with " + l.Modem.Name + (why.Length > 0 ? ": " + why : ""), 0, ""); Changed();
            });
        }
        static void Watch(Loan l)
        {
            ThreadPool.QueueUserWorkItem(_ => { while (loan == l) { Thread.Sleep(1000); if (l.State == "asking" && Mono.Ms - l.Since > 90000) End(l, "Nobody answered there."); else if (Mono.Ms - l.Seen > 40000 && l.State == "ok") End(l, "The link was lost."); else if (Mono.Ms - l.Since > 25 * 60000) End(l, "It took more than 25 minutes."); } });
        }

        // ---- the station that asks
        public static List<Dictionary<string, object>> Paths()
        {
            var res = new List<Dictionary<string, object>>();
            foreach (var st in Links.Lenders()) foreach (var r in ((System.Collections.IEnumerable)st["lend"]).Cast<object>().OfType<Dictionary<string, object>>()) foreach (var k in (r["kinds"] as System.Collections.IEnumerable ?? new object[0]).Cast<object>().Select(Convert.ToString))
            {
                bool bz = S(r, "busy") == "True", ask = S(r, "ask") == "True";
                res.Add(new Dictionary<string, object> { { "id", k + ":far:" + st["id"] + ":" + S(r, "conn") }, { "kind", k }, { "name", (k == "ardop" ? "ARDOP" : "VARA " + k.Substring(4).ToUpper()) + " on " + S(r, "name") + " at " + st["name"] }, { "ready", !bz || (cur != null && cur.Station == S(st, "id")) }, { "why", "in use" }, { "far", st["id"] }, { "farConn", S(r, "conn") }, { "farName", st["name"] }, { "cat", true }, { "note", bz ? "That radio is in use." : ask ? "They'll be asked first." : "" } });
            }
            return res;
        }
        public class Lease { public string Station, Id; public int Port; public volatile string Ended; internal TcpListener A, B; internal Tun[] T = new Tun[2]; internal bool Done; }
        static volatile Lease cur;
        public static Lease Borrow(Dictionary<string, object> path, double mhz, Func<bool> quit)
        {
            string st = S(path, "far"), nm = S(path, "farName"); var r = (Dictionary<string, object>)Links.SvcCall(st, "borrow", new Dictionary<string, object> { { "conn", S(path, "farConn") }, { "kind", S(path, "kind") }, { "mhz", mhz }, { "who", Operator.Who } }, "radio"); var l = new Lease { Station = st, Id = S(r, "id") }; bool said = false;
            try
            {
                for (int i = 0; S(r, "state") != "ok"; i++)
                {
                    if (S(r, "state") == "ended") throw new Exception(nm + ": " + (S(r, "why").Length > 0 ? S(r, "why") : "the radio isn't available.")); if (S(r, "state") == "asking" && !said) { said = true; WlSession.Add("me", "Asking " + nm + " for its radio."); }
                    if (quit()) throw new Exception("Stopped."); if (i > 150) throw new Exception(nm + " didn't answer."); Thread.Sleep(1000); r = (Dictionary<string, object>)Links.SvcCall(st, "loan", new Dictionary<string, object> { { "id", l.Id } }, "radio");
                }
                for (int p = 29200; p < 29400 && l.A == null; p += 2) try { l.A = new TcpListener(IPAddress.Loopback, p); l.A.Start(); l.B = new TcpListener(IPAddress.Loopback, p + 1); l.B.Start(); l.Port = p; } catch { try { l.A.Stop(); } catch (Exception qx) { Noticed.Note(qx); } l.A = null; }
                if (l.A == null) throw new Exception("No free port for the shared radio."); cur = l;
                for (int k = 0; k < 2; k++) { int n = k; var ls = n == 0 ? l.A : l.B; new Thread(() => { try { var c = ls.AcceptTcpClient(); l.T[n] = new Tun(st, l.Id, n, c); Links.SvcTun(st, l.Id, n, 0, "open"); l.T[n].Pump(); } catch (Exception qx) { Noticed.Note(qx); } }) { IsBackground = true, Name = "lend" }.Start(); }
                ThreadPool.QueueUserWorkItem(_ => { int miss = 0; while (!l.Done) { for (int i = 0; i < 8 && !l.Done; i++) Thread.Sleep(1000); if (l.Done) break; try { var x = (Dictionary<string, object>)Links.SvcCall(st, "loan", new Dictionary<string, object> { { "id", l.Id } }, "radio"); miss = 0; if (S(x, "state") == "ended") { l.Ended = S(x, "why"); Drop(l); break; } } catch (Exception) { if (++miss > 1) { l.Ended = "The link to " + nm + " was lost."; Drop(l); break; } } } });
                WlSession.Add("me", "Using " + S(path, "name") + "."); return l;
            }
            catch { Return(l); throw; }
        }
        static void Drop(Lease l) { foreach (var t in l.T) if (t != null) t.Close(); try { if (l.A != null) l.A.Stop(); if (l.B != null) l.B.Stop(); } catch (Exception qx) { Noticed.Note(qx); } }
        public static void Return(Lease l) { if (l == null || l.Done) return; l.Done = true; Thread.Sleep(300); Drop(l); if (cur == l) cur = null; try { if (l.Id.Length > 0) Links.SvcCall(l.Station, "return", new Dictionary<string, object> { { "id", l.Id } }, "radio"); } catch (Exception ex) { Log.Write("Shared radio: " + ex.Message); } }

        // ---- bytes between Pat here and the modem there, in order
        internal class Tun
        {
            readonly string to, id; readonly int n; readonly TcpClient c; long sent; long next = 1; readonly Dictionary<long, byte[]> early = new Dictionary<long, byte[]>(); volatile bool gone;
            public Tun(string to, string id, int n, TcpClient c) { this.to = to; this.id = id; this.n = n; this.c = c; c.NoDelay = true; }
            public void Pump() { var b = new byte[4096]; int k; try { var st = c.GetStream(); while (!gone && (k = st.Read(b, 0, b.Length)) > 0) Links.SvcTun(to, id, n, ++sent, Convert.ToBase64String(b, 0, k)); } catch (Exception qx) { Noticed.Note(qx); } }
            public void Got(long seq, byte[] d) { lock (early) { early[seq] = d; byte[] x; while (early.TryGetValue(next, out x)) { early.Remove(next); next++; try { c.GetStream().Write(x, 0, x.Length); } catch (Exception qx) { Noticed.Note(qx); } } } }
            public void Close() { gone = true; try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
        }
        static readonly ConcurrentDictionary<string, List<Tuple<long, byte[]>>> before = new ConcurrentDictionary<string, List<Tuple<long, byte[]>>>();
        public static void OnTun(string from, string id, int n, long seq, string data)
        {
            if (n < 0 || n > 1) return; var l = loan; var m = cur;
            if (l != null && l.Id == id && l.To == from && l.State == "ok")
            {
                lock (l.T)
                {
                    if (l.T[n] == null) { try { var c = new TcpClient(); c.Connect(IPAddress.Loopback, l.Port + n); var t = new Tun(from, id, n, c); l.T[n] = t; new Thread(t.Pump) { IsBackground = true, Name = "lend" }.Start(); } catch (Exception ex) { End(l, "The modem there didn't answer: " + ex.Message); return; } }
                    if (data != "open") l.T[n].Got(seq, Convert.FromBase64String(data));
                }
            }
            else if (m != null && m.Id == id && m.Station == from && data != "open") { for (int i = 0; i < 50 && m.T[n] == null && !m.Done; i++) Thread.Sleep(20); if (m.T[n] != null) m.T[n].Got(seq, Convert.FromBase64String(data)); }
        }
    }

    // Several linked stations can be set to send the same aircraft and ships to APRS. Each one goes out once: one station
    // sends it on a channel, unless the two can't hear each other, and one sends it to APRS-IS. Another takes over at once if
    // the sender goes away.
    static class OneSender
    {
        static readonly object gate = new object(); static readonly Dictionary<string, long> heard = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); static readonly List<long> tx = new List<long>(); static readonly Dictionary<string, long> packets = new Dictionary<string, long>();
        // this station's radio heard this very packet in the last while, whoever sent it
        public static bool HeardPacket(string src, string info, long since) { long t; lock (gate) return packets.TryGetValue(src.ToUpperInvariant() + "|" + info.TrimEnd(), out t) && t >= since; }
        const long Window = 2 * 3600000L;
        // a packet this station's radio heard: straight from the station, or through a digipeater. One a linked station sent
        // for another counts for the station that sent it.
        public static void Heard(string line)
        {
            int i = line.IndexOf('>'), c = line.IndexOf(':'); if (i < 3 || i > 9 || c < i) return; string src = line.Substring(0, i); var p = line.Substring(i + 1, c - i - 1).Split(',').Skip(1).ToList(); int last = p.FindLastIndex(x => x.EndsWith("*"));
            var used = p.Take(last + 1).Select(x => x.TrimEnd('*')).ToList(); string me = Station.Call() ?? ""; bool passed = used.Count > 0 && (used[0].Equals(me, StringComparison.OrdinalIgnoreCase) || Links.StationCalls().Contains(used[0], StringComparer.OrdinalIgnoreCase));
            lock (gate) { if (!passed) heard[src] = Mono.Ms; foreach (var u in used) heard[u] = Mono.Ms; packets[src.ToUpperInvariant() + "|" + line.Substring(c + 1).TrimEnd()] = Mono.Ms; if (packets.Count > 400) foreach (var k in packets.Where(x => Mono.Ms - x.Value > 300000).Select(x => x.Key).ToList()) packets.Remove(k); }
        }
        public static void Sent() { lock (gate) { tx.Add(Mono.Ms); tx.RemoveAll(t => Mono.Ms - t > Window); } }
        public static Dictionary<string, object> ForLinks(IEnumerable<string> calls)
        {
            lock (gate) return new Dictionary<string, object> { { "tx", tx.Count(t => Mono.Ms - t < Window) }, { "rx", heard.Values.Any(t => Mono.Ms - t < Window) }, { "hears", calls.Where(c => { long t; return c.Length > 0 && heard.TryGetValue(c, out t) && Mono.Ms - t < Window; }).ToList() }, { "acs", AcBeacons.Offers() }, { "eq", Quakes.ForLinks() }, { "radio", AprsNet.Here && AprsNet.Shared } };
        }
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static bool Hears(Dictionary<string, object> one, string call) { return call.Length > 0 && (one["hears"] as System.Collections.IEnumerable ?? new object[0]).Cast<object>().Any(c => Convert.ToString(c).Equals(call, StringComparison.OrdinalIgnoreCase)); }
        // It's settled that neither hears the other: both have sent, and both radios were hearing other things
        public static bool Apart(Dictionary<string, object> a, string aCall, Dictionary<string, object> b, string bCall)
        {
            if (Hears(a, bCall) || Hears(b, aCall)) return false; int at, bt; int.TryParse(S(a, "tx"), out at); int.TryParse(S(b, "tx"), out bt); return at >= 3 && bt >= 3 && S(a, "rx") == "True" && S(b, "rx") == "True";
        }
        public static HashSet<string> HearSet(Dictionary<string, object> one) { return new HashSet<string>((one["hears"] as System.Collections.IEnumerable ?? new object[0]).Cast<object>().Select(Convert.ToString), StringComparer.OrdinalIgnoreCase); }
        // How this station sends an aircraft or a ship now: rf, is, both, or "" when others send it. by: one of those that do.
        public static string Mine(string hex, string via, out string by) { return Pick(Links.LiveStations(), hex, via, out by); }
        public static string Pick(List<Dictionary<string, object>> near, string hex, string via, out string by)
        {
            by = ""; bool rf = via != "is", inet = via != "rf"; string me = Links.MyIdPublic; var l = new List<AprsNet.Node>();
            foreach (var st in near)
            {
                var one = st.ContainsKey("one") ? st["one"] as Dictionary<string, object> : null; if (one == null) continue; var o = one.ContainsKey("acs") ? one["acs"] as Dictionary<string, object> : null; string v = S(o, hex); if (v.Length == 0) continue;
                if (v != "is") l.Add(new AprsNet.Node { Id = S(st, "id"), Name = S(st, "name"), Call = S(st, "call"), One = one }); if (inet && v != "rf" && string.CompareOrdinal(S(st, "id"), me) < 0) { inet = false; by = S(st, "name"); }
            }
            if (rf && l.Count > 0)   // every station works this out from the same reports, so they agree
            {
                l.Add(new AprsNet.Node { Id = me, Name = "", Call = Station.Call() ?? "", One = ForLinks(l.Select(n => n.Call)) }); var go = AprsNet.Pick(l.OrderBy(n => n.Id, StringComparer.Ordinal).ToList());
                if (go.All(n => n.Id != me)) { rf = false; by = go[0].Name; }
            }
            return rf && inet ? "both" : rf ? "rf" : inet ? "is" : "";
        }
    }

    // 3.84.0: what became of an object sent by radio: which stations sent it, and who was heard repeating it, here or at a linked
    // station. Hearing nothing back doesn't prove it wasn't repeated.
    static class HeardBack
    {
        class Obj { public string From; public List<string> Outs; public long At; public Dictionary<string, long> By = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); }
        static readonly Dictionary<string, Obj> objs = new Dictionary<string, Obj>();
        public static void Out(string name, string from, IEnumerable<string> outs) { lock (objs) { Obj o; if (!objs.TryGetValue(name, out o)) objs[name] = o = new Obj(); o.From = from; o.Outs = outs.Distinct().ToList(); o.At = Mono.Ms; } Links.MineDirty = true; }
        static readonly System.Text.RegularExpressions.Regex Alias = new System.Text.RegularExpressions.Regex(@"^(WIDE|TRACE|RELAY|TEMP|ECHO|GATE|NOGATE|RFONLY|CQ)\d*(-\d+)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        // A packet heard by radio. station: the linked one that heard it, null for this one.
        public static void Heard(string line, string station)
        {
            int c = line.IndexOf(':'), gt = line.IndexOf('>'); if (gt < 3 || c < gt || c + 11 > line.Length || line[c + 1] != ';') return; string name = line.Substring(c + 2, 9).TrimEnd();
            lock (objs)
            {
                Obj o; if (!objs.TryGetValue(name, out o) || Mono.Ms - o.At > 600000 || !line.Substring(0, gt).Equals(o.From, StringComparison.OrdinalIgnoreCase)) return;
                var path = line.Substring(gt + 1, c - gt - 1).Split(',').Skip(1).ToList(); var used = path.Take(path.FindLastIndex(x => x.EndsWith("*")) + 1).Select(x => x.TrimEnd('*')).ToList(); var ours = Links.StationCalls().Concat(new[] { Station.Call() ?? "" }).ToList();
                var by = used.Where(x => !Alias.IsMatch(x) && !ours.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList(); if (by.Count == 0 && used.Any(x => Alias.IsMatch(x))) by.Add("a digipeater that gives no name");
                if (by.Count == 0 && station != null && !o.Outs.Contains(station)) by.Add("=" + station);   // straight from the sender, at a linked station
                foreach (var b in by) o.By[b] = Mono.Ms; if (by.Count == 0) return;
            }
            Links.MineDirty = true; Events.Publish(new Dictionary<string, object> { { "type", "heardBack" }, { "name", name } });
        }
        // For the card: how long ago, in ms, so a PC clock that's wrong doesn't matter
        public static void Fill(Dictionary<string, object> x, string name)
        {
            lock (objs) { Obj o; if (!objs.TryGetValue(name, out o)) return; x["outs"] = o.Outs.ToList(); x["outAgo"] = Mono.Ms - o.At; x["reps"] = o.By.Where(b => b.Value >= o.At - 1000).OrderBy(b => b.Value).Select(b => b.Key).ToList(); x["repAgo"] = o.By.Count == 0 ? -1 : Mono.Ms - o.By.Values.Max(); }
        }
    }

    // Linked stations share their APRS radios (Jamie's rule). With one radio, everybody uses it. With several, a message or
    // an object goes out on each one that can't hear the others, and on one of those that can. For any number of stations:
    // each one either sends, or its radio hears one that does. In a chain where A hears B, B hears C and C hears D, one
    // sender isn't enough, so being linked to a sender through others doesn't count.
    // Two stations count as out of range until one hears the other: a second copy costs little, and a report that never goes
    // out in a valley costs a lot. They take turns, and a station whose radio hears the packet while it waits leaves it out.
    static class AprsNet
    {
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        // this station's own APRS radio is on the air
        public static bool Here { get { return Jobs.TncRunning && ObjectBeacons.KissPort != 0 && !RadioShare.Quiet && !Demo.Playing; } }
        public static bool Shared { get { return Settings.Get("aprsLinked") != "false"; } }
        public class Node { public string Id, Name, Call; public Dictionary<string, object> One; }
        static List<Node> Others() { return Links.LiveStations().Where(st => st.ContainsKey("one") && S(st["one"] as Dictionary<string, object>, "radio") == "True").Select(st => new Node { Id = S(st, "id"), Name = S(st, "name"), Call = S(st, "call"), One = (Dictionary<string, object>)st["one"] }).OrderBy(n => n.Id, StringComparer.Ordinal).ToList(); }
        public static bool Any { get { return Here || Others().Count > 0; } }
        // The one most others can hear goes first; the rest follow for whoever is left. Ties go to the first in the list.
        public static List<Node> Pick(List<Node> l)
        {
            var res = new List<Node>(); var left = l.ToList(); var hears = l.ToDictionary(n => n, n => OneSender.HearSet(n.One));
            while (left.Count > 0)
            {
                Node best = null; int most = -1; foreach (var n in left) { int k = n.Call.Length == 0 ? 0 : left.Count(x => x != n && hears[x].Contains(n.Call)); if (k > most) { most = k; best = n; } }
                res.Add(best); left.RemoveAll(x => x == best || (best.Call.Length > 0 && hears[x].Contains(best.Call)));
            }
            return res;
        }
        // Turns, so stations that may be in range of each other, or of one in between, don't send at the same moment
        static List<int> Turns(List<Node> go, List<Node> all)
        {
            var t = new List<int>(); var hears = all.ToDictionary(n => n, n => OneSender.HearSet(n.One));
            for (int i = 0; i < go.Count; i++) { var used = new HashSet<int>(); for (int k = 0; k < i; k++) if (!OneSender.Apart(go[i].One, go[i].Call, go[k].One, go[k].Call) || all.Any(x => hears[x].Contains(go[i].Call) && hears[x].Contains(go[k].Call))) used.Add(t[k]); int s = 0; while (used.Contains(s)) s++; t.Add(s); }
            return t;
        }
        static List<Node> All() { var o = Others(); if (Here) o.Insert(0, new Node { Id = "", Name = Links.MyNamePublic, Call = Station.Call() ?? "", One = OneSender.ForLinks(o.Select(n => n.Call)) }); return o; }
        // for the checks: who would send, from what stations report
        public static Dictionary<string, object> Test(IEnumerable<object> l) { var all = l.Cast<Dictionary<string, object>>().Select(d => new Node { Id = S(d, "id"), Name = S(d, "name"), Call = S(d, "call"), One = (Dictionary<string, object>)d["one"] }).ToList(); var go = Pick(all); return new Dictionary<string, object> { { "who", go.Select(n => n.Name).ToList() }, { "turns", Turns(go, all) } }; }

        // The names of the stations it went out from; empty when no radio could take it. "" stands for this station.
        public static List<string> Send(string from, string path, string info)
        {
            var res = new List<string>(); if (Demo.Playing || string.IsNullOrEmpty(from)) return res; var no = ObjectBeacons.NotByRadio(from); if (no != null) { Log.Write("Not sent by radio: " + no); return res; }
            var all = All(); var go = Pick(all).OrderBy(n => n.Id.Length).ToList(); var turn = Turns(go, all); int at = 0;   // this station's own radio takes the first turn
            foreach (var n in go)
            {
                int wait = turn[at++]; if (n.Id.Length == 0) { if (ObjectBeacons.SendPacket(from, path, info)) res.Add(""); }
                else { Links.AprsPass(n.Id, new Dictionary<string, object> { { "src", from }, { "path", path }, { "info", info }, { "turn", wait } }); Log.Write("Sent through " + n.Name + "'s radio: " + from + ">APDW18:" + info); res.Add(n.Name); }
            }
            return res;
        }
        // For a linked station. It keeps the writer's callsign, with this station's in the path the way a digipeater puts it,
        // so the packet says who transmitted it, replies work, and an IGate passes it on.
        public static void Pass(Dictionary<string, object> d, string origin)
        {
            string src = S(d, "src").ToUpperInvariant(), path = S(d, "path").ToUpperInvariant(), info = S(d, "info"), me = Station.Call() ?? "", why = null;
            if (!Shared || !Here) why = "the APRS radio isn't available"; else if (!License.LooksAmateur(License.Base(src)) || me.Length == 0) why = "no callsign"; else if (ObjectBeacons.NotByRadio(src) != null || ObjectBeacons.NotByRadio(me) != null) why = ObjectBeacons.NotByRadio(src) ?? ObjectBeacons.NotByRadio(me);
            else if (info.Length < 2 || info.Length > 250 || ":;".IndexOf(info[0]) < 0 || info.IndexOfAny(new[] { '\r', '\n' }) >= 0 || !System.Text.RegularExpressions.Regex.IsMatch(path, @"^([A-Z0-9]{1,6}(-\d{1,2})?(,[A-Z0-9]{1,6}(-\d{1,2})?){0,3})?$")) why = "it couldn't be read";
            if (why != null) { Log.Write("Not sent for " + Links.NameOfPublic(origin) + ": " + why); return; }
            int turn; int.TryParse(S(d, "turn"), out turn); turn = Math.Max(0, Math.Min(12, turn)); string key = src + "|" + (info[0] == ';' && info.Length > 10 ? info.Substring(0, 10) : info);
            lock (wait)
            {
                wait.RemoveAll(w => w.Key == key);   // a newer version of the same object replaces the one still waiting
                if (wait.Count >= 300) { Log.Write("Not sent for " + Links.NameOfPublic(origin) + ": 300 are waiting already"); return; }
                wait.Add(new Waiting { Key = key, Src = src, Path = path, Info = info, From = origin, In = Mono.Ms, Due = Mono.Ms + turn * TurnMs }); if (!running) { running = true; new Thread(Run) { IsBackground = true, Name = "aprsnet" }.Start(); }
            }
        }
        class Waiting { public string Key, Src, Path, Info, From; public long In, Due; }
        static readonly List<Waiting> wait = new List<Waiting>(); static bool running; const int TurnMs = 4000;
        // One at a time with a gap, so a pile of reports leaves room on the channel for others
        static void Run()
        {
            while (true)
            {
                Waiting w; lock (wait) { if (wait.Count == 0) { running = false; return; } w = wait.OrderBy(x => x.Due).First(); if (w.Due > Mono.Ms) w = null; else wait.Remove(w); } if (w == null) { Thread.Sleep(200); continue; }
                try
                {
                    if (OneSender.HeardPacket(w.Src, w.Info, w.In - 1000)) { Log.Write("APRS for " + Links.NameOfPublic(w.From) + ": heard it from another station, so it wasn't sent again"); continue; }
                    string me = (Station.Call() ?? "").ToUpperInvariant(), path = w.Path; if (w.Src != me) path = me + "*" + (path.Length > 0 ? "," + path : ""); ObjectBeacons.SendPacket(w.Src, path, w.Info); Thread.Sleep(1500);
                }
                catch (Exception qx) { Noticed.Note(qx); }
            }
        }
    }
}
