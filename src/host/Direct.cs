// CommsUnit. Winlink straight between two stations (3.92.0): call another station, let others call this one, and hand mail to a
// linked CommsUnit over the link. No gateway and no internet in any of them.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace CommsUnit
{
    static partial class WlMail
    {
        static List<Dictionary<string, object>> SavedList(string key) { try { return ((System.Collections.IEnumerable)Program.Json.DeserializeObject(Settings.Get(key) ?? "[]")).OfType<Dictionary<string, object>>().ToList(); } catch { return new List<Dictionary<string, object>>(); } }
        static double D(Dictionary<string, object> d, string k) { double v; return d != null && d.ContainsKey(k) && d[k] != null && double.TryParse(Convert.ToString(d[k], CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0; }
        static bool Yes(Dictionary<string, object> a, string k) { var v = Str(a, k); return v == "True" || v == "true"; }

        // ---- messages marked Send directly only: Pat's own header, which it takes off when the message goes. It never offers one to a gateway.
        const string DirectHeader = "X-P2POnly: true";
        static bool IsDirect(string file)
        {
            try { using (var f = File.OpenRead(file)) { var b = new byte[2048]; int n = f.Read(b, 0, b.Length); var t = Latin1.GetString(b, 0, n); int e = t.IndexOf("\r\n\r\n"); return (e > 0 ? t.Substring(0, e) : t).IndexOf(DirectHeader, StringComparison.OrdinalIgnoreCase) >= 0; } }
            catch { return false; }
        }
        // What a gateway could take: a message waiting for a direct call doesn't make CommsUnit try one.
        static int OutForGateways() { try { var d = BoxDir("out"); return Directory.Exists(d) ? Directory.GetFiles(d, "*.b2f").Count(f => !IsDirect(f)) : 0; } catch { return 0; } }
        static void CheckDirect(List<string> to, List<string> cc)
        {
            if (to.Count != 1 || cc.Count > 0) throw new Exception("A message sent directly has one station it's for, and no copies.");
            if (!Regex.IsMatch(to[0].ToUpperInvariant(), @"^[A-Z0-9]{3,7}$|^[A-Z]{3,}-[A-Z0-9]+$")) throw new Exception("A message sent directly goes to a callsign without an SSID, like W7ABC, or a tactical address.");
        }

        // ---- calling another station
        static volatile bool directCall;
        static readonly Regex CallRx = new Regex(@"^[A-Z0-9]{3,7}(-\d{1,2})?$");
        static void Remember(string call, string path, double mhz, bool ok)
        {
            var l = SavedList("wlDirect"); var old = l.FirstOrDefault(x => Str(x, "call") == call); l.RemoveAll(x => Str(x, "call") == call);
            l.Insert(0, new Dictionary<string, object> { { "call", call }, { "path", path }, { "mhz", mhz }, { "at", Jobs.Now() }, { "ok", ok }, { "okAt", ok ? Jobs.Now() : old != null && old.ContainsKey("okAt") ? old["okAt"] : 0 } });
            Settings.Set("wlDirect", Program.Json.Serialize(l.Take(12).ToList()));
        }
        static List<Dictionary<string, object>> WaitingFor(Func<string, bool> to)
        {
            var r = new List<Dictionary<string, object>>(); var d = BoxDir("out"); if (!Directory.Exists(d)) return r;
            foreach (var f in Directory.GetFiles(d, "*.b2f"))
                try { var m = Parse(File.ReadAllBytes(f), false); var all = m.All("To").Concat(m.All("Cc")).Select(Addr).ToList(); if (all.Count != 1 || !to(all[0].ToUpperInvariant())) continue; r.Add(new Dictionary<string, object> { { "mid", Path.GetFileNameWithoutExtension(f) }, { "subject", DecodeWords(m.Get("Subject")) }, { "size", new FileInfo(f).Length }, { "to", all[0].ToUpperInvariant() }, { "direct", IsDirect(f) } }); }
                catch (Exception qx) { Noticed.Note(qx); }
            return r;
        }
        // For the page: who was called before, who is linked, which radios can do it, and what waits for whom.
        static Dictionary<string, object> DirectState()
        {
            return new Dictionary<string, object> { { "list", SavedList("wlDirect") }, { "linked", Links.WlPeers() }, { "waiting", WaitingFor(x => true) }, { "listen", ListenState() },
                { "radios", Paths().Where(p => Str(p, "kind") != "telnet" && Str(p, "kind") != "po" && !p.ContainsKey("manual")).ToList() } };
        }

        // ---- to a linked CommsUnit, over the link: straight into its Winlink Inbox, with its number, so a copy by radio isn't shown twice
        static Dictionary<string, object> LinkMail(string station)
        {
            if (busy) throw new Exception("A Winlink session is running; try again when it's done.");
            var p = Links.WlPeers().FirstOrDefault(x => Str(x, "id") == station); if (p == null) throw new Exception("That CommsUnit can't be reached over the link right now. Your messages are still in the Outbox.");
            var addr = new HashSet<string>(((IEnumerable<string>)p["addr"]), StringComparer.OrdinalIgnoreCase); string name = Str(p, "name"); int n = 0;
            foreach (var w in WaitingFor(addr.Contains))
            {
                string mid = Str(w, "mid"), f = FileOf("out", mid); var b = File.ReadAllBytes(f); if (b.Length > 200000) throw new Exception("\"" + Str(w, "subject") + "\" is too big to pass over the link.");
                Links.SvcCall(station, "inbox", new Dictionary<string, object> { { "mid", mid }, { "b64", Convert.ToBase64String(b) } }, "mail");
                lock (gate) { Directory.CreateDirectory(BoxDir("sent")); if (File.Exists(FileOf("sent", mid))) File.Delete(FileOf("sent", mid)); File.Move(f, FileOf("sent", mid)); Sub("link")[mid] = "Delivered over the link to " + name; SaveMeta(); }
                Log.Write("Winlink: delivered \"" + Str(w, "subject") + "\" to " + name + " over the link"); n++;
            }
            if (n == 0) throw new Exception("There's nothing in the Outbox for " + name + "."); Changed("move"); return new Dictionary<string, object> { { "sent", n } };
        }
        // The other end of it. op is "inbox".
        public static object FromLink(string op, Dictionary<string, object> a, string name)
        {
            if (op != "inbox") throw new Exception("This CommsUnit doesn't know that request."); if (!Holder || Call.Length == 0) throw new Exception(Links.MyNamePublic + " has no Winlink mailbox of its own right now.");
            string mid = Str(a, "mid") ?? ""; if (!Regex.IsMatch(mid, "^[A-Z0-9]{12}$")) throw new Exception("That message has no proper number."); var b = Convert.FromBase64String(Str(a, "b64") ?? ""); if (b.Length == 0 || b.Length > 200000) throw new Exception("That message is too big.");
            var m = Parse(b, false); var mine = new HashSet<string>(Tacticals, StringComparer.OrdinalIgnoreCase); mine.Add(Call); if (!m.All("To").Concat(m.All("Cc")).Select(Addr).Any(mine.Contains)) throw new Exception("That message isn't for " + Call + ".");
            lock (gate)
            {
                if (Boxes.Where(x => x != "out" && x != "review").Concat(Sub("folders").Keys).Any(x => File.Exists(FileOf(x, mid)))) return "have";
                Directory.CreateDirectory(BoxDir("in")); File.WriteAllBytes(FileOf("in", mid), Strip(b)); Sub("link")[mid] = "Came over the link from " + name; SaveMeta();
            }
            Log.Write("Winlink: a message came over the link from " + name); inSeen = Count("in"); Changed("session"); return "ok";
        }
        static byte[] Strip(byte[] b) { var t = Latin1.GetString(b); int e = t.IndexOf("\r\n\r\n"), i = t.IndexOf(DirectHeader + "\r\n", StringComparison.OrdinalIgnoreCase); return e > 0 && i >= 0 && i < e ? Latin1.GetBytes(t.Remove(i, DirectHeader.Length + 2)) : b; }
        // In this station's status: the addresses whose mail it can take over the link
        public static Dictionary<string, object> AddrForLinks() { return Holder && Call.Length > 0 ? new Dictionary<string, object> { { "addr", new[] { Call }.Concat(Tacticals).ToList() } } : null; }

        // ---- letting stations call this one. Pat does the listening; CommsUnit keeps the radio and the modem for it.
        static Process listener; static readonly object lstGate = new object(); static volatile string lstWhy = ""; static volatile bool lstTalking;
        static VaraLink lstVara; static DataLinks.PttOwner lstOwn; static bool lstHeld; static CatPtt.RigMode lstMode; static double lstHome; static long lstEnd = -1, lstCallAt; static string lstWho = ""; static int lstIn, lstOut;
        static Dictionary<string, object> ListenCfg
        {
            get
            {
                try { var d = Program.Json.DeserializeObject(Settings.Get("wlListen") ?? "null") as Dictionary<string, object>; if (d != null) return d; } catch (Exception qx) { Noticed.Note(qx); }
                string old = Settings.Get("wlP2P") ?? "";   // set up before 3.92.0: packet, always on
                return old.Length > 0 ? new Dictionary<string, object> { { "on", true }, { "path", old }, { "mhz", 0 }, { "hours", 0 }, { "until", 0 }, { "who", "" } } : new Dictionary<string, object> { { "on", false } };
            }
        }
        static bool ListenOn { get { return Yes(ListenCfg, "on"); } }
        static Dictionary<string, object> ListenState()
        {
            var c = ListenCfg; bool on = Yes(c, "on"), up = listener != null && !listener.HasExited;
            return new Dictionary<string, object> { { "on", on }, { "path", Str(c, "path") ?? "" }, { "mhz", D(c, "mhz") }, { "hours", c.ContainsKey("hours") ? D(c, "hours") : 4 }, { "until", D(c, "until") }, { "up", up }, { "why", on && !up ? (busy ? "Paused while this station's own Winlink session runs." : lstWhy.Length > 0 ? lstWhy : "Starting…") : "" }, { "talking", lstTalking ? lstWho : "" }, { "as", Call }, { "calls", SavedList("wlCalls") } };
        }
        static Dictionary<string, object> SetListen(Dictionary<string, object> a)
        {
            if (!Yes(a, "on")) { ListenOff("turned off"); return ListenState(); }
            if (Operator.Deny() != null) throw new Exception(Operator.Deny()); if (!File.Exists(PatExe)) throw new Exception("Download Pat first, in Winlink settings."); if (Call.Length == 0) throw new Exception("Set your callsign first.");
            var p = Paths().FirstOrDefault(x => Str(x, "id") == Str(a, "path")); if (p == null) throw new Exception("Pick a radio.");
            if (p.ContainsKey("aprs")) throw new Exception("The APRS radio has to stay on the APRS frequency, so other stations can't call you on it. Pick another radio."); if (p.ContainsKey("far") || p.ContainsKey("manual") || !p.ContainsKey("conn")) throw new Exception("Stations can call you only on a radio at this computer that's set up for Winlink.");
            double mhz = D(a, "mhz"), at = mhz > 0 ? mhz : DialMhz(p); int hours = (int)D(a, "hours");
            if (Yes(p, "cat") && mhz <= 0) throw new Exception("Type the frequency to listen on, in MHz."); var g = Operator.Gate(at, KindName(Str(p, "kind"))); if (g != null) throw new Exception(GateText(g));
            StopListener(); lstWhy = "";
            Settings.Set("wlListen", Program.Json.Serialize(new Dictionary<string, object> { { "on", true }, { "path", Str(p, "id") }, { "mhz", mhz }, { "hours", hours }, { "until", hours > 0 ? Jobs.Now() + hours * 3600000L : 0 }, { "who", Operator.In ? Operator.Tag : "" } })); Settings.Set("wlP2P", null);
            lstEnd = hours > 0 ? Mono.Ms + hours * 3600000L : 0; OpLog.Add("listen", "Other stations can connect to this one by " + Str(p, "name") + (hours > 0 ? ", for " + hours + " hours" : ""), at, KindName(Str(p, "kind")));
            ThreadPool.QueueUserWorkItem(_ => StartListener()); return ListenState();
        }
        static void ListenOff(string why)
        {
            bool was = ListenOn; var c = ListenCfg; c["on"] = false; Settings.Set("wlListen", Program.Json.Serialize(c)); Settings.Set("wlP2P", null); lstEnd = -1; StopListener();
            if (was) { Log.Write("Winlink: stations can't call this one any more (" + why + ")"); OpLog.Add("listen", "Other stations can't connect any more: " + why, 0, ""); } Changed("listen");
        }
        public static void StartListener()
        {
            if (!Monitor.TryEnter(lstGate)) return;
            try
            {
                var c = ListenCfg; if (!Yes(c, "on") || busy || !Holder || !File.Exists(PatExe) || Call.Length == 0 || (listener != null && !listener.HasExited)) return;
                Release(); string id = Str(c, "path") ?? ""; var p = Paths().FirstOrDefault(x => Str(x, "id") == id); if (p == null || p.ContainsKey("aprs")) { lstWhy = "That radio isn't set up any more. Pick another."; return; }
                string kind = Str(p, "kind"), conn = Str(p, "conn"); if (p["ready"] is bool && !(bool)p["ready"]) { lstWhy = Str(p, "name") + " isn't ready" + (string.IsNullOrEmpty(Str(p, "note")) ? "." : ": " + Str(p, "note")); return; }
                int port = 8300; double mhz = D(c, "mhz");
                var own = DataLinks.OwnerOf(conn);
                if (own != null)
                {
                    if (own.Lazy) { var e = own.Hold(); if (e != null) { lstWhy = DataLinks.PttOwner.Busy(e) ? BusyText(conn) + ". Listening starts when the radio is free." : "The radio's port (" + own.Port + ") didn't open: " + e; return; } lstHeld = true; }
                    lstOwn = own;
                    if (mhz > 0 && own.CanTune)
                    {
                        if (own.Cat != null && own.Cat.CanMode) lstMode = own.Cat.ReadMode(); if (own.Cat != null && (own.Proto == "icom" || own.Proto == "kenwood" || own.Proto == "yaesu")) lstHome = own.Cat.ReadFreq();
                        if (!own.Tune(mhz)) { lstWhy = "The radio wasn't tuned. " + (own.TuneError ?? "Check its CAT settings."); Release(); return; }
                        if (lstMode != null) { var cn = Connections.List().FirstOrDefault(x => Connections.S(x, "id") == conn); bool fm = kind == "varafm" || (kind == "packet" && Connections.S(cn, "baud") != "300" && mhz >= 28); var me = own.Cat.DataMode(fm, lstMode); if (me != null) { lstWhy = me; Release(); return; } }
                    }
                }
                if (kind != "packet")
                {
                    var v = DataLinks.Get(conn + ":" + (kind == "ardop" ? kind : kind.Substring(4))); if (v == null) { lstWhy = "That modem isn't set up."; Release(); return; }
                    if (v.Connected) { lstWhy = v.Label + " is in a session with " + v.Peer + "."; Release(); return; }
                    if (!v.Ready) v.Open(() => busy || !ListenOn); lstVara = v; port = v.BeginProxy();
                    if (Operator.In) { var idn = Operator.Ident(); if ((Str(idn, "second") ?? "").Length > 0 && Str(idn, "call") == License.Base(Call)) v.Ids = new TwoCalls(Str(idn, "say"), v is ArdopLink); }
                }
                WriteConfig(null, kind == "packet" ? Convert.ToInt32(p["ch"]) : 0, port, p.ContainsKey("agw") ? Convert.ToInt32(p["agw"]) : 0, kind == "ardop");
                var psi = new ProcessStartInfo(PatExe, "--config \"" + ConfigPath + "\" --mbox \"" + MboxRoot + "\" --mycall " + Call + " --listen " + (kind == "packet" ? "ax25" : kind) + " http --addr 127.0.0.1:8099") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true, WorkingDirectory = Dir };
                lstTalking = false; listener = Process.Start(psi); listener.OutputDataReceived += (s, e) => OnListenLine(e.Data); listener.ErrorDataReceived += (s, e) => OnListenLine(e.Data); listener.BeginOutputReadLine(); listener.BeginErrorReadLine();
                lstWhy = ""; Log.Write("Winlink: other stations can connect by " + Str(p, "name")); Changed("listen");
            }
            catch (Exception ex) { lstWhy = ex.Message; Log.Write("Winlink: couldn't listen for other stations: " + ex.Message); Release(); }
            finally { Monitor.Exit(lstGate); }
        }
        // Gives back the modem and the radio, as they were
        static void Release()
        {
            var v = lstVara; lstVara = null; if (v != null) try { v.EndProxy(); v.Release(); } catch (Exception qx) { Noticed.Note(qx); }
            var own = lstOwn; lstOwn = null; var m = lstMode; lstMode = null; double h = lstHome; lstHome = 0; bool held = lstHeld; lstHeld = false; if (own == null) return;
            if (m != null) try { var e = own.Cat.Restore(m); if (e != null) Log.Write("Winlink: " + e); } catch (Exception qx) { Noticed.Note(qx); }
            if (h > 0) try { own.Tune(h); } catch (Exception qx) { Noticed.Note(qx); } if (held) own.Free();
        }
        public static void StopListener()
        {
            lock (lstGate) { var l = listener; listener = null; if (l != null) try { if (!l.HasExited) { l.Kill(); l.WaitForExit(3000); } } catch (Exception qx) { Noticed.Note(qx); } if (lstTalking) CallOver("This station ended the call."); Release(); }
        }
        static int inSeen = -1;
        static void OnListenLine(string l)
        {
            if (string.IsNullOrEmpty(l)) return; var x = Regex.Replace(l, @"^\d{4}/\d\d/\d\d \d\d:\d\d:\d\d ", "").Trim();
            var m = Regex.Match(x, @"^Got connect \((\w[\w+]*):([^)]+)\)");
            if (m.Success) { lstWho = m.Groups[2].Value.Trim().ToUpperInvariant(); lstIn = Count("in"); lstOut = Count("out"); lstCallAt = Mono.Ms; lstTalking = true; Log.Write("Winlink: " + lstWho + " connected to this station"); Changed("listen"); return; }
            if (!lstTalking) return; if (x.StartsWith("Exchange failed")) CallOver(x.IndexOf(':') > 0 ? "The link dropped" : "It didn't finish"); else if (x.StartsWith("Disconnected")) CallOver(null);
        }
        static void CallOver(string wrong)
        {
            lstTalking = false; int got = Count("in") - lstIn, sent = lstOut - Count("out"); Func<int, string> msgs = n => n + " message" + (n == 1 ? "" : "s");
            string t = got > 0 && sent > 0 ? "Left " + msgs(got) + ", picked up " + sent : got > 0 ? "Left " + msgs(got) : sent > 0 ? "Picked up " + msgs(sent) : wrong == null ? "Nothing waiting either way" : ""; if (wrong != null) t = (t.Length > 0 ? t + ". " : "") + wrong;
            var l = SavedList("wlCalls"); l.Insert(0, new Dictionary<string, object> { { "who", lstWho }, { "at", Jobs.Now() }, { "text", t }, { "bad", wrong != null } }); Settings.Set("wlCalls", Program.Json.Serialize(l.Take(20).ToList()));
            Log.Write("Winlink: " + lstWho + ": " + t); OpLog.Add("tx", lstWho + " connected to this station: " + t, D(ListenCfg, "mhz"), ""); inSeen = Count("in"); Changed("session"); Changed("listen");
        }
        // Every minute: off when its time is up or the operator who turned it on has signed out; otherwise kept going
        static void ListenTick()
        {
            try
            {
                var c = ListenCfg;
                if (Yes(c, "on"))
                {
                    if (lstEnd < 0) { double u = D(c, "until"); double left = u - Jobs.Now(); lstEnd = u <= 0 ? 0 : Mono.Ms + (long)Math.Max(0, Math.Min(left, D(c, "hours") * 3600000)); }   // after a restart
                    string who = Str(c, "who") ?? "";
                    if (lstEnd > 0 && Mono.Ms >= lstEnd && !lstTalking) ListenOff("its " + D(c, "hours") + " hours are up");
                    else if (who.Length > 0 && !lstTalking && (!Operator.In || Operator.Tag != who)) ListenOff(who + " signed out");
                    else if (!busy) StartListener();
                }
                int n = Count("in"); if (inSeen >= 0 && n > inSeen && !busy && !lstTalking) { Log.Write("Winlink: " + (n - inSeen) + " new message(s)"); Changed("session"); } inSeen = n;
            }
            catch (Exception qx) { Noticed.Note(qx); }
        }

        // ---- Ways to send mail: does the radio answer? Nothing is transmitted.
        static Dictionary<string, object> TestWay(string id)
        {
            Func<bool, string, Dictionary<string, object>> R = (ok, t) => new Dictionary<string, object> { { "ok", ok }, { "text", t } };
            var p = Paths().FirstOrDefault(x => Str(x, "id") == id); if (p == null) return R(false, "Not set up any more"); string note = Str(p, "note") ?? "";
            if (p["ready"] is bool && !(bool)p["ready"]) return R(false, note.Length > 0 ? note : "Not ready"); if (busy || lstTalking) return R(true, "In use right now"); if (p.ContainsKey("far")) return R(true, "Offered by " + Str(p, "farName"));
            var own = p.ContainsKey("conn") ? DataLinks.OwnerOf(Str(p, "conn")) : null; if (own == null) return R(true, "Ready");
            bool held = false; try { if (own.Lazy) { var e = own.Hold(); if (e != null) return R(false, DataLinks.PttOwner.Busy(e) ? BusyText(Str(p, "conn")) : "The radio's port (" + own.Port + ") didn't open: " + e); held = true; } double f = own.Cat != null && own.CanTune ? own.Cat.ReadFreq() : 0; return own.Cat != null && own.CanTune && f <= 0 && own.Proto != "anytone" ? R(false, "The radio doesn't answer on " + own.Port) : R(true, f > 0 ? "Radio answers: " + f.ToString("0.000###", CultureInfo.InvariantCulture) + " MHz" : "Ready"); }
            finally { if (held) own.Free(); }
        }
    }
}
