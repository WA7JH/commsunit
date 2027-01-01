// CommsUnit. Tunes the antenna before a call by radio, and stops the call when there's no match.
//
// Off for every radio until its connection says how the antenna is tuned. Icom radios first. The steps, for Winlink and SHARES alike:
// nothing changed since the last good tune, no tuning; otherwise listen, tune, and check the SWR with a short low-power tone. Under
// 3 to 1 the call goes out. Anything else, or an SWR that can't be read, is NO MATCH! CHECK ANTENNA, and the radio stays in receive.
// The SWR is also watched as the call starts. Frequencies never go in the log from here: one could be a SHARES channel.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CommsUnit
{
    static class AntTune
    {
        public class NoMatch : WlMail.NoTxException { public NoMatch(string why) : base("NO MATCH! CHECK ANTENNA. " + why) { } }
        public const double Limit = 3, TopMhz = 60;   // 3 to 1; no tuner here works above 6 meters
        static readonly string[] Kinds = { "in", "sock", "auto", "hand", "none" };
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).Trim() : ""; }
        static double N(Dictionary<string, object> d, string k) { double v; return double.TryParse(S(d, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0; }
        static Dictionary<string, object> Conn(string id) { return Connections.List().FirstOrDefault(c => S(c, "id") == id); }
        static string KindOf(Dictionary<string, object> c) { var k = S(c, "tuner"); return Kinds.Contains(k) && S(c, "ptt") == "cat" && (S(c, "catProto") == "icom" || S(c, "catProto") == "") ? k : ""; }
        public static string Kind(string conn) { return string.IsNullOrEmpty(conn) ? "" : KindOf(Conn(conn)); }
        public static bool On(string conn) { return Kind(conn).Length > 0; }
        // A radio with a frequency of its own (APRS, packet) goes back to it after each call, as before
        public static bool Stays(string conn) { if (!On(conn)) return false; var c = Conn(conn); return Connections.HomeMhz(conn) <= 0 && !Connections.HasFn(c, "aprs") && !Connections.HasFn(c, "packet"); }

        // ---- what's remembered for each radio: how it was before CommsUnit took it, where CommsUnit left it, and the last good tune
        static readonly object gate = new object(); static Dictionary<string, object> mem;
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CommsUnit radio state");
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "radio-state.dat"); } }
        static Dictionary<string, object> Mem
        {
            get
            {
                if (mem != null) return mem;
                try { if (File.Exists(FilePath)) mem = Program.Json.DeserializeObject(Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, System.Security.Cryptography.DataProtectionScope.LocalMachine))) as Dictionary<string, object>; }
                catch (Exception qx) { Noticed.Note(qx); }
                return mem = mem ?? new Dictionary<string, object>();
            }
        }
        // Encrypted, because a frequency here can be a SHARES channel
        static void Save()
        {
            try { var tmp = FilePath + ".tmp"; File.WriteAllBytes(tmp, System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(Program.Json.Serialize(Mem)), Entropy, System.Security.Cryptography.DataProtectionScope.LocalMachine)); if (File.Exists(FilePath)) File.Delete(FilePath); File.Move(tmp, FilePath); }
            catch (Exception ex) { Log.Write("Antenna tuning: what the radio was set to couldn't be saved: " + ex.Message); }
        }
        static Dictionary<string, object> Of(string conn, string what) { lock (gate) { object o, v; return Mem.TryGetValue(conn, out o) && o is Dictionary<string, object> && ((Dictionary<string, object>)o).TryGetValue(what, out v) ? v as Dictionary<string, object> : null; } }
        static void Put(string conn, string what, Dictionary<string, object> v)
        {
            lock (gate) { object o; Mem.TryGetValue(conn, out o); var d = o as Dictionary<string, object> ?? new Dictionary<string, object>(); if (v == null) d.Remove(what); else d[what] = v; if (d.Count == 0) Mem.Remove(conn); else Mem[conn] = d; Save(); }
        }

        // How the radio is set right now. null when it doesn't say.
        internal class Now { public double Mhz; public CatPtt.RigMode Mode; public int Tuner; public Dictionary<string, object> D(string kind) { return new Dictionary<string, object> { { "mhz", Mhz }, { "mode", (int)Mode.Mode }, { "data", (int)Mode.Data }, { "filt", (int)Mode.Filt }, { "c26", Mode.Cmd26 }, { "tuner", Tuner }, { "kind", kind } }; } }
        static Now Read(CatPtt cat)
        {
            double f = cat.ReadFreq(); if (f <= 0) return null; var m = cat.ReadMode(); if (m == null) return null; return new Now { Mhz = f, Mode = m, Tuner = cat.Tuner() };
        }
        static bool Same(Now n, Dictionary<string, object> d, bool tuner) { return n != null && d != null && Math.Abs(n.Mhz - N(d, "mhz")) < 0.00001 && n.Mode.Mode == (int)N(d, "mode") && (n.Mode.Data > 0) == (N(d, "data") > 0) && (!tuner || n.Tuner == (int)N(d, "tuner")); }

        // ---- a call
        public class Call { public string Conn, Kind; public DataLinks.PttOwner Own; public bool Same, Auto; public Action<string> Say; public Action Check; internal Now Was; }
        // Before the radio is tuned for a call: is it where CommsUnit left it after the last good tune, and is that where the call goes?
        public static Call Before(string conn, DataLinks.PttOwner own, double mhz, bool auto, Action<string> say, Action check)
        {
            string kind = Kind(conn); if (kind.Length == 0 || own == null || own.Cat == null || !own.Cat.CanMode) return null;
            var c = new Call { Conn = conn, Kind = kind, Own = own, Auto = auto, Say = say, Check = check };
            if (auto) { lock (gate) if (noMatch.Contains(conn)) throw new WlMail.NoTxException("The antenna on " + NameOf(conn) + " had no match, so CommsUnit won't call by itself on it. Check the antenna, then press Try again or make a call."); }
            else lock (gate) noMatch.Remove(conn);
            var low = Of(conn, "low"); if (low != null) { own.Cat.Power((int)N(low, "power")); Put(conn, "low", null); }   // CommsUnit ended in the middle of a check, with the power turned down
            c.Was = Read(own.Cat); double to = mhz > 0 ? mhz : c.Was == null ? 0 : c.Was.Mhz;
            if (c.Was != null && Stays(conn) && Of(conn, "orig") == null) Put(conn, "orig", c.Was.D(kind));
            var g = Of(conn, "good"); c.Same = Same(c.Was, g, kind == "in" || kind == "sock") && S(g, "kind") == kind && Math.Abs(to - N(g, "mhz")) < 0.00001;
            return c;
        }
        // The radio is on the call's frequency and the channel is clear. Returns when the call can go out; throws when it can't.
        public static void Ready(Call c, double mhz)
        {
            if (c == null) return; var cat = c.Own.Cat; var now = Read(cat); double at = now != null ? now.Mhz : mhz;
            if (at > TopMhz) { c.Say("No antenna tuning above " + TopMhz.ToString("0") + " MHz."); return; }
            if (c.Same && now != null && Same(now, Of(c.Conn, "good"), c.Kind == "in" || c.Kind == "sock")) { c.Say("The radio is where it was after the last good tune, so the antenna isn't tuned again."); return; }
            Put(c.Conn, "good", null); double swr = -1; string why = null;
            try
            {
                if (c.Kind == "in" || c.Kind == "sock")
                {
                    Show(c.Conn, "tuning", "Tuning the antenna", 0); c.Say("Tuning the antenna."); why = TuneStart(c, cat);
                }
                else if (c.Kind == "hand") { ByHand(c); }
                if (why == null)
                {
                    bool auto = c.Kind == "auto"; Show(c.Conn, auto ? "tuning" : "check", auto ? "Tuning the antenna" : "Checking the SWR", 0); c.Say(auto ? "Sending a low-power tone for the antenna tuner." : "Checking the SWR at low power.");
                    swr = Carrier(c, auto ? 15000 : 1500, auto, null, out why);
                }
            }
            catch { Hide(c.Conn); throw; }
            if (why == null && swr >= 0 && swr < Limit)
            {
                now = Read(cat); if (now != null) Put(c.Conn, "good", now.D(c.Kind)); Hide(c.Conn); c.Say("SWR " + F(swr) + " to 1. The antenna is ready."); return;
            }
            Fail(c, why ?? (swr < 0 ? "The radio didn't say what the SWR is. Nothing was sent." : "SWR is " + F(swr) + " to 1. Nothing was sent."));
        }
        static string F(double swr) { return swr > 5 ? "over 5" : swr.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture); }
        static readonly HashSet<string> noMatch = new HashSet<string>();
        static void Fail(Call c, string why)
        {
            lock (gate) noMatch.Add(c.Conn); Put(c.Conn, "good", null); Show(c.Conn, "nomatch", why, 0); Log.Write("Antenna tuning on " + NameOf(c.Conn) + ": no match. " + why); throw new NoMatch(why);
        }
        // The radio's own tuner, or an Icom one on its tuner socket: both start with the same command.
        static string TuneStart(Call c, CatPtt cat)
        {
            if (!cat.TunerSet(2)) return "The radio didn't start its tuner. Nothing was sent.";
            long until = Mono.Ms + 30000; bool done = false; int got = -1;
            try
            {
                Thread.Sleep(Devices.Fake ? 50 : 500);
                while (Mono.Ms < until) { c.Check(); got = cat.Tuner(); if (got == 0 || got == 1) { done = true; break; } Thread.Sleep(Devices.Fake ? 50 : 300); }
            }
            finally { if (!done) cat.TunerSet(0); }   // stopped, or too long: this also ends its carrier
            if (!done) return "The tuner didn't finish in 30 seconds, so it was stopped. Nothing was sent.";
            Thread.Sleep(Devices.Fake ? 20 : 300); return null;
        }
        // Keys the radio at low power with a steady tone and reads the SWR. Returns the last steady reading, or -1. The power goes back after.
        // settle: an external tuner is working, so wait until the SWR holds under the limit. live: where to show each reading.
        static double Carrier(Call c, int ms, bool settle, Func<double, bool> live, out string why)
        {
            why = null; var own = c.Own; var cat = own.Cat; int power = cat.Power(-1); if (power < 0) { why = "The radio didn't say how its power is set, so nothing was sent."; return -1; }
            Put(c.Conn, "low", new Dictionary<string, object> { { "power", power } }); var conn = Conn(c.Conn); string dev = S(conn, "adevOut").Length > 0 ? S(conn, "adevOut") : S(conn, "adevIn"); double swr = -1; var l = new List<double>(); long good = 0;
            try
            {
                int low = Math.Min(power, 26); cat.Power(low); if (cat.Power(-1) != low) { why = "The radio didn't go to low power, so nothing was sent."; return -1; }   // about 10 %: 10 watts on a 100-watt radio
                c.Check(); if (!own.Key("tune", true)) { why = "The radio is in use, so nothing was sent."; return -1; }
                long from = Mono.Ms;
                using (Devices.Fake ? null : new TonePlayer(dev, 1500))
                    while (Mono.Ms - from < ms)
                    {
                        Thread.Sleep(Devices.Fake ? 40 : 150); c.Check(); if (Mono.Ms - from < (Devices.Fake ? 80 : 400)) continue;
                        var r = cat.Swr(); if (r < 0) continue; l.Add(r); swr = r; if (live != null && !live(r)) break;
                        if (settle) { if (r >= Limit) good = 0; else if (good == 0) good = Mono.Ms; else if (Mono.Ms - good > (Devices.Fake ? 200 : 1500)) break; }
                        else if (live == null && l.Count >= 4) break;
                    }
            }
            finally
            {
                try { own.Key("tune", false); } catch (Exception qx) { Noticed.Note(qx); } Thread.Sleep(Devices.Fake ? 20 : 150);
                cat.Power(power); if (cat.Power(-1) == power) Put(c.Conn, "low", null); else Log.Write("Antenna tuning on " + NameOf(c.Conn) + ": the radio's power didn't go back. CommsUnit tries again at the next call.");
            }
            return l.Count < 2 ? -1 : l.Skip(Math.Max(0, l.Count - 3)).Max();
        }
        // A tuner with knobs: the operator tunes it, with a low-power tone when they ask for one, and says when it's done.
        static volatile string hand = ""; static volatile string waiting = "";
        static void ByHand(Call c)
        {
            if (c.Auto) throw new WlMail.NoTxException("The antenna on " + NameOf(c.Conn) + " is tuned by hand, and the radio isn't where it was last tuned. Somebody has to start this call.");
            hand = ""; waiting = c.Conn; c.Say("Waiting for you to tune the antenna by hand."); Show(c.Conn, "hand", "", 0); long until = Mono.Ms + 10 * 60000;
            try
            {
                while (true)
                {
                    c.Check(); if (Mono.Ms > until) throw new WlMail.NoTxException("Nobody said the antenna was tuned, so nothing was sent."); string h = hand;
                    if (h == "done") return; if (h != "tx") { Thread.Sleep(100); continue; }
                    string why; Show(c.Conn, "handtx", "", 0); long last = 0;
                    Carrier(c, 30000, false, r => { if (Mono.Ms - last > 250) { last = Mono.Ms; Show(c.Conn, "handtx", "", r); } return hand == "tx"; }, out why); if (hand == "tx") hand = ""; if (hand != "done") Show(c.Conn, "hand", why ?? "", 0);
                }
            }
            finally { waiting = ""; hand = ""; }
        }

        // ---- the start of the call: the first seconds on the air, at full power
        public class Watcher
        {
            internal volatile bool Over; public volatile string Bad;
            public void Stop() { Over = true; }
        }
        public static Watcher Watch(Call c, Action stop)
        {
            if (c == null) return null; var w = new Watcher(); var cat = c.Own.Cat; var now = Read(cat); if (now != null && now.Mhz > TopMhz) return null;
            new Thread(() =>
            {
                try
                {
                    int high = 0, miss = 0, keys = 0; bool on = false; long since = 0;
                    while (!w.Over)
                    {
                        Thread.Sleep(Devices.Fake ? 40 : 120); if (!cat.Keyed) { on = false; high = 0; if (keys >= 3) return; continue; }
                        if (!on) { on = true; keys++; since = Mono.Ms; if (keys > 3) return; }
                        if (Mono.Ms - since < (Devices.Fake ? 40 : 250)) continue;
                        double r = cat.Swr(); if (!cat.Keyed) continue; if (r < 0) { if (++miss >= 20) { Log.Write("Antenna tuning: the SWR couldn't be read during the call"); return; } continue; }
                        high = r >= Limit ? high + 1 : 0; if (high < 2) continue;
                        c.Own.Blocked = true; cat.Key(false); w.Bad = "SWR went to " + F(r) + " to 1 as the call started, so it was stopped."; stop(); return;
                    }
                }
                catch (Exception qx) { Noticed.Note(qx); }
            }) { IsBackground = true, Name = "swr" }.Start();
            return w;
        }
        public static void Tripped(Call c, Watcher w) { if (w != null && w.Bad != null) Fail(c, w.Bad); }
        // After a call: where CommsUnit leaves the radio
        public static void Left(Call c) { if (c == null || !Stays(c.Conn)) return; var n = Read(c.Own.Cat); if (n != null) Put(c.Conn, "left", n.D(c.Kind)); }

        // ---- the radio goes back to how it was when its connection is removed, its tuning is turned off, or CommsUnit quits
        static void GoBack(string conn)
        {
            var o = Of(conn, "orig"); if (o == null) return; var left = Of(conn, "left"); var own = DataLinks.OwnerOf(conn); if (own == null || own.Cat == null) { Forget(conn); return; }
            if (own.Hold() != null) { Forget(conn); return; }   // another program has it
            try
            {
                var n = Read(own.Cat); if (n == null) return; if (left != null && !Same(n, left, false)) { Log.Write("Antenna tuning: " + NameOf(conn) + " was used since, so it's left as it is"); return; }
                var low = Of(conn, "low"); if (low != null) own.Cat.Power((int)N(low, "power"));
                own.Tune(N(o, "mhz")); own.Cat.Restore(new CatPtt.RigMode { Mode = (byte)N(o, "mode"), Data = (byte)N(o, "data"), Filt = (byte)N(o, "filt"), Cmd26 = S(o, "c26") == "True" }); int t = (int)N(o, "tuner"); if (t == 0 || t == 1) own.Cat.TunerSet(t);
                Log.Write("Antenna tuning: " + NameOf(conn) + " is back the way it was");
            }
            catch (Exception qx) { Noticed.Note(qx); }
            finally { own.Free(); Forget(conn); }
        }
        static void Forget(string conn) { lock (gate) { noMatch.Remove(conn); if (Mem.Remove(conn)) Save(); } }
        public static void Quit() { List<string> l; lock (gate) l = Mem.Keys.ToList(); foreach (var k in l) if (Of(k, "orig") != null) GoBack(k); }
        // Before a changed list of connections takes effect
        public static void Saving(System.Collections.IEnumerable list)
        {
            List<string> l; lock (gate) l = Mem.Keys.ToList(); if (l.Count == 0) return; var left = list.OfType<Dictionary<string, object>>().ToList();
            foreach (var k in l) { var c = left.FirstOrDefault(x => S(x, "id") == k); if (c == null || KindOf(c).Length == 0) { Hide(k); if (!WlMail.Busy) GoBack(k); Forget(k); } else lock (gate) noMatch.Remove(k); }
        }

        // ---- where the radio says it can transmit, kept with its connection
        public static string Pack(List<double[]> l) { return l == null ? "" : string.Join(",", l.Select(r => r[0].ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) + "-" + r[1].ToString("0.######", System.Globalization.CultureInfo.InvariantCulture))); }
        public static List<double[]> Ranges(string conn)
        {
            var t = S(Conn(conn), "txRanges"); if (t.Length == 0) return null;
            try { return t.Split(',').Select(x => x.Split('-').Select(y => double.Parse(y, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).Where(x => x.Length == 2).ToList(); } catch (Exception qx) { Noticed.Note(qx); return null; }
        }
        public static bool CanSend(string conn, double lo, double hi) { var l = Ranges(conn); return l == null || l.Count == 0 || l.Any(r => lo >= r[0] - 1e-9 && hi <= r[1] + 1e-9); }

        // ---- the window
        static Dictionary<string, object> shown; public static Action Again;
        static string NameOf(string conn) { var c = Conn(conn); return c == null ? "the radio" : S(c, "name"); }
        static void Show(string conn, string state, string text, double swr) { shown = new Dictionary<string, object> { { "conn", conn }, { "radio", NameOf(conn) }, { "state", state }, { "text", text }, { "swr", swr > 0 ? F(swr) : "" }, { "high", swr >= Limit } }; Tell(); }
        static void Hide(string conn) { var s = shown; if (s != null && S(s, "conn") == conn) { shown = null; Tell(); } }
        static void Tell() { Events.Publish(new Dictionary<string, object> { { "type", "antTune" }, { "tune", shown } }); }
        public static Dictionary<string, object> Do(Dictionary<string, object> b)
        {
            string a = S(b, "action"); var s = shown;
            if (a == "close") { if (s != null && S(s, "state") == "nomatch") { shown = null; Tell(); } }
            else if (a == "again") { var g = Again; if (s == null || S(s, "state") != "nomatch" || g == null) throw new Exception("There's no call to try again."); if (Operator.Support) throw new Exception("A radio operator does this. You're signed in as Support."); shown = null; Again = null; Tell(); g(); }
            else if (a == "stop") { Shares.StopCall(); WlMail.StopSession(); }
            else if (a == "tx" || a == "done" || a == "quiet") { if (waiting.Length == 0) throw new Exception("No call is waiting for the antenna."); hand = a == "quiet" ? "" : a; }
            return new Dictionary<string, object> { { "tune", shown } };
        }
    }
}
