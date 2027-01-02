// CommsUnit. Linked CommsUnits.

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
    // ---------------------------------------------------------------- CommsUnit links
    // Two CommsUnits share what they hear over IP (LAN, an amateur data network such as AREDN or HamWAN, a VPN, or the
    // internet). Pairing: the station being asked shows a 6-digit code that is typed on the other; the two then hold a
    // shared key. Every frame is signed (HMAC-SHA256, numbered, so it can't be forged or replayed); encryption (AES) is a
    // per-connection switch. Each station decides what it sends and what it accepts.
    // 3.0 mesh: every item carries its origin and a unique id, is relayed to every other link (so A-B-C works), and is
    // dropped when seen again, so nothing loops or arrives twice. Recent items are kept and sent again when a link comes
    // up, so a station catches up after an outage. Each station shares its status (and what it's linked to) every 30 s.
    static partial class Links
    {
        public class Peer
        {
            public string Id, Call = "", Name = "", Addr = "", Network = "lan", Key = ""; [System.Web.Script.Serialization.ScriptIgnore] public long Skew; public int Port = 7373; public bool Encrypt;
            public Dictionary<string, string> Share = new Dictionary<string, string> { { "map", "both" }, { "msgs", "both" }, { "chat", "both" }, { "forms", "both" }, { "wx", "send" } };
            public long PairedAt;
            [System.Web.Script.Serialization.ScriptIgnore] public Session Sess;
            [System.Web.Script.Serialization.ScriptIgnore] public string State = "offline", Error = ""; [System.Web.Script.Serialization.ScriptIgnore] public long Rtt = -1, Since, In, Out;
            [System.Web.Script.Serialization.ScriptIgnore] public int Missed;   // checks in a row without a link
            // 3.76.0: a name (DDNS) typed for a station is kept; only a numeric address follows the station around
            public bool ByName { get { IPAddress ip; return !string.IsNullOrEmpty(Addr) && !IPAddress.TryParse(Addr, out ip); } }
        }
        public class Found { public string Id, Call, Name, Addr; public int Port; public long Seen; }
        static readonly object gate = new object();
        static readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>();
        static readonly Dictionary<string, Found> found = new Dictionary<string, Found>();
        static TcpListener listener; static UdpClient disc; static Timer tick; static volatile bool on; static int ticks;
        [ThreadStatic] public static bool Relaying;
        public const int DiscPort = 7374;
        public static string MyId { get { var v = Settings.Get("linkId"); if (string.IsNullOrEmpty(v)) { v = Guid.NewGuid().ToString("N").Substring(0, 16); Settings.Set("linkId", v); } return v; } }
        public static string MyName { get { var v = Settings.Get("linkName"); return string.IsNullOrEmpty(v) ? (Station.Call() ?? "CommsUnit") : v; } }
        public static int MyPort { get { int p; return int.TryParse(Settings.Get("linkPort"), out p) && p > 0 ? p : 7373; } }
        static volatile bool suspended;
        public static bool Enabled { get { return Settings.Get("linkOn") == "true" && SignedOffAt == 0 && !suspended; } }
        public static void Suspend() { suspended = true; Apply(); }
        public static void Resume() { suspended = false; Apply(); }

        static void Load()
        {
            lock (gate)
            {
                peers.Clear();
                try { var raw = Settings.Get("linkPeers"); if (!string.IsNullOrEmpty(raw)) foreach (var p in Program.Json.Deserialize<List<Peer>>(raw)) if (!string.IsNullOrEmpty(p.Id)) peers[p.Id] = p; } catch (Exception ex) { Log.Write("Links: couldn't read saved links: " + ex.Message); }
            }
        }
        static void SavePeers() { lock (gate) Settings.Set("linkPeers", Program.Json.Serialize(peers.Values.ToList())); }
        // ---- mesh state
        public const int Proto = 3;
        static readonly Dictionary<string, long> seen = new Dictionary<string, long>();                       // item id -> forget after
        static readonly Dictionary<string, Dictionary<string, object>> store = new Dictionary<string, Dictionary<string, object>>();   // latest item per key
        static readonly Dictionary<string, Dictionary<string, object>> stations = new Dictionary<string, Dictionary<string, object>>(); // origin id -> status
        static long seqN; static volatile bool storeDirty; static double latency = -1; static long lastStatus;
        static string StorePath { get { return Path.Combine(Program.AppDataDir, "mesh-store.json"); } }
        static void LoadStore()
        {
            try
            {
                if (!File.Exists(StorePath)) return;
                var arr = Program.Json.DeserializeObject(File.ReadAllText(StorePath)) as System.Collections.IEnumerable; if (arr == null) return;
                lock (store) foreach (var x in arr)
                {
                    var e = x as Dictionary<string, object>; if (e == null || J(e, "id") == null || J(e, "key") == null) continue;
                    store[J(e, "key")] = e; lock (seen) seen[J(e, "id")] = Jobs.Now() + (Chatty(J(e, "k")) ? 8 * 86400000L : 3 * 3600000L);
                    if (J(e, "k") == "status" && J(e, "o") != MyId) { var d = e.ContainsKey("d") ? e["d"] as Dictionary<string, object> : null; if (d != null) lock (stations) stations[J(e, "o")] = Status(e, d, "", 0); }
                }
            }
            catch (Exception ex) { Log.Write("Links: couldn't read the saved mesh picture: " + ex.Message); }
        }
        // A second APRS radio's stations at linked units are on their own map again after a restart.
        static void LoadLayers()
        {
            List<Dictionary<string, object>> l; lock (store) l = store.Values.Where(x => J(x, "k") == "aprs2" && J(x, "o") != MyId).OrderBy(x => L(x, "ts")).ToList();
            foreach (var x in l) try { var d = x["d"] as Dictionary<string, object>; if (d != null) AprsRadios.FromLink(J(d, "layer"), J(d, "name"), J(x, "l"), L(x, "ts"), J(x, "on")); } catch (Exception qx) { Noticed.Note(qx); }
        }
        static void SaveStore()
        {
            if (!storeDirty) return; storeDirty = false;
            try { List<Dictionary<string, object>> l; lock (store) l = store.Values.ToList(); var tmp = StorePath + ".tmp"; File.WriteAllText(tmp, Program.Json.Serialize(l)); if (File.Exists(StorePath)) File.Delete(StorePath); File.Move(tmp, StorePath); }
            catch (Exception ex) { Log.Write("Links: couldn't save the mesh picture: " + ex.Message); }
        }
        public static void Init() { Load(); LoadStore(); RestoreNc(); LoadLayers(); picTimer = new Timer(_ => PicTick(), null, 4000, 1000); tick = new Timer(_ => { try { Tick(); } catch (Exception ex) { Log.Write("Links: " + ex.Message); } }, null, 3000, 15000); Apply(); }
        public static void Apply()
        {
            bool want = Enabled;
            if (want == on) return;
            on = want; onSince = Mono.Ms; if (want) { ThreadPool.QueueUserWorkItem(_ => MeasureLatency()); ThreadPool.QueueUserWorkItem(_ => { try { MapEvents.ShareAll(); } catch (Exception qx) { Noticed.Note(qx); } try { Geofences.ShareAll(); } catch (Exception qx) { Noticed.Note(qx); } }); }   // ready before the first election
            if (want)
            {
                try { listener = new TcpListener(IPAddress.Any, MyPort); listener.Start(); new Thread(Accept) { IsBackground = true, Name = "link-accept" }.Start(); }
                catch (Exception ex) { Log.Write("Links: can't listen on port " + MyPort + ": " + ex.Message); }
                try { disc = new UdpClient(); disc.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); disc.EnableBroadcast = true; disc.Client.Bind(new IPEndPoint(IPAddress.Any, DiscPort)); new Thread(Discover) { IsBackground = true, Name = "link-discover" }.Start(); }
                catch (Exception ex) { Log.Write("Links: discovery off (" + ex.Message + ")"); }
                Log.Write("CommsUnit links on, port " + MyPort);
            }
            else
            {
                try { if (listener != null) listener.Stop(); } catch (Exception qx) { Noticed.Note(qx); } try { if (disc != null) disc.Close(); } catch (Exception qx) { Noticed.Note(qx); }
                List<Peer> ps; lock (gate) ps = peers.Values.ToList(); foreach (var p in ps) if (p.Sess != null) p.Sess.Close("links turned off");
            }
            Changed();
        }
        static void Tick()
        {
            if (!on) return;
            Announce();
            try { PublishMyTags(); } catch (Exception ex) { Log.Write("Shared tags: " + ex.Message); }
            try { AskFiles(); } catch (Exception qx) { Noticed.Note(qx); }
            List<Peer> ps; lock (gate) ps = peers.Values.ToList();
            foreach (var p in ps)
            {
                if (p.Sess != null) { p.Missed = 0; p.Sess.Ping(); continue; }
                // One side calls first. The other calls too when that hasn't worked for a while (3.76.0), so only one end has to be reachable.
                if ((First(p) || ++p.Missed > 2) && !string.IsNullOrEmpty(p.Addr)) { var pp = p; ThreadPool.QueueUserWorkItem(_ => Dial(pp)); }   // one side dials
            }
            lock (gate) foreach (var k in found.Where(f => Mono.Ms - f.Value.Seen > 60000).Select(f => f.Key).ToList()) found.Remove(k);
            // your Tempest, as an APRS weather report, once a minute; latency to the internet, once a minute
            if (++ticks % 4 == 0)
            {
                try { var pk = Tempest.On ? Tempest.Packet() : null; if (pk != null && Tempest.WxCall().Length > 0) Originate("wx", "wx", Tempest.WxCall() + ">APDW18,TCPIP*:" + pk, null, "w:" + MyId); } catch (Exception qx) { Noticed.Note(qx); }
                ThreadPool.QueueUserWorkItem(_ => MeasureLatency());
            }
            if (Mono.Ms - lastStatus > 28000) SendStatus();
            if ((HostSelf || HostChosen == MyId) && (Mono.Ms - hostCheckedAt > 55000)) { try { CheckHost(); } catch (Exception ex) { Log.Write("Services host check: " + ex.Message); } }
            Elect(); ElectNc(); try { Adopt(); Incident.Follow(); } catch (Exception qx) { Noticed.Note(qx); }
            Expire(); SaveStore();
        }
        // Round trip to the APRS-IS servers: how close this station is to the internet (smoothed). -1: no internet.
        static void MeasureLatency()
        {
            if (Net.OfflineMode) { latency = -1; return; }
            string host = "rotate.aprs2.net"; int port = 14580; var ov = Settings.Get("aprsisServer");
            if (!string.IsNullOrEmpty(ov) && ov.Contains(":")) { host = ov.Substring(0, ov.LastIndexOf(':')); int.TryParse(ov.Substring(ov.LastIndexOf(':') + 1), out port); }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using (var c = new TcpClient()) { var ar = c.BeginConnect(host, port, null, null); if (!ar.AsyncWaitHandle.WaitOne(4000) || !c.Connected) { latency = -1; return; } c.EndConnect(ar); }
                double ms = sw.Elapsed.TotalMilliseconds; latency = latency < 0 ? ms : latency * 0.7 + ms * 0.3;
            }
            catch { latency = -1; }
        }
        static void Expire()
        {
            long now = Jobs.Now();
            lock (seen) foreach (var k in seen.Where(x => x.Value < now).Select(x => x.Key).ToList()) seen.Remove(k);
            lock (store) foreach (var k in store.Where(x => now - L(x.Value, "ts") > KeepMs(J(x.Value, "k"), x.Key)).Select(x => x.Key).ToList()) { store.Remove(k); storeDirty = true; }
            lock (stations) foreach (var k in stations.Where(x => now - L(x.Value, "heard") > 24 * 3600000L).Select(x => x.Key).ToList()) stations.Remove(k);
        }
        static long L(Dictionary<string, object> d, string k) { long v; return long.TryParse(J(d, k), out v) ? v : 0; }
        static void Announce()
        {
            try
            {
                var b = Encoding.UTF8.GetBytes(Program.Json.Serialize(new Dictionary<string, object> { { "cu", "CommsUnit" }, { "id", MyId }, { "call", Station.Call() ?? "" }, { "name", MyName }, { "port", MyPort } }));
                disc.Send(b, b.Length, new IPEndPoint(IPAddress.Broadcast, DiscPort));
                if (Devices.Fake) disc.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, DiscPort));
            }
            catch (Exception qx) { Noticed.Note(qx); }
        }
        static void Discover()
        {
            while (on)
            {
                try
                {
                    var ep = new IPEndPoint(IPAddress.Any, 0); var b = disc.Receive(ref ep);
                    var d = Program.Json.DeserializeObject(Encoding.UTF8.GetString(b)) as Dictionary<string, object>;
                    if (d == null || Convert.ToString(d.ContainsKey("cu") ? d["cu"] : "") != "CommsUnit") continue;
                    string id = Convert.ToString(d["id"]); if (id == MyId) continue;
                    int port; int.TryParse(Convert.ToString(d.ContainsKey("port") ? d["port"] : ""), out port);
                    bool isNew;
                    lock (gate)
                    {
                        isNew = !found.ContainsKey(id);
                        found[id] = new Found { Id = id, Call = Convert.ToString(d["call"]), Name = Convert.ToString(d["name"]), Addr = ep.Address.ToString(), Port = port > 0 ? port : 7373, Seen = Mono.Ms };
                        Peer p; if (peers.TryGetValue(id, out p) && p.Network == "lan" && !p.ByName && p.Addr != ep.Address.ToString()) { p.Addr = ep.Address.ToString(); p.Port = found[id].Port; }   // its LAN address changed
                    }
                    if (isNew) Changed();
                }
                catch (Exception) { if (!on) return; Thread.Sleep(500); }
            }
        }
        static void Accept()
        {
            var l = listener;
            while (on)
            {
                TcpClient c; try { c = l.AcceptTcpClient(); } catch { return; }
                ThreadPool.QueueUserWorkItem(_ => { try { Incoming(c); } catch (Exception ex) { Log.Write("Links: " + ex.Message); try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); } } });
            }
        }

        // ---- framing
        public static void Write(Stream st, byte[] b) { var h = new byte[] { (byte)(b.Length >> 24), (byte)(b.Length >> 16), (byte)(b.Length >> 8), (byte)b.Length }; lock (st) { st.Write(h, 0, 4); st.Write(b, 0, b.Length); st.Flush(); } }
        public static byte[] Read(Stream st)
        {
            var h = ReadN(st, 4); if (h == null) return null; int n = (h[0] << 24) | (h[1] << 16) | (h[2] << 8) | h[3];
            if (n < 0 || n > 4 * 1024 * 1024) throw new Exception("frame too large"); return ReadN(st, n);
        }
        static byte[] ReadN(Stream st, int n) { var b = new byte[n]; int o = 0; while (o < n) { int r = st.Read(b, o, n - o); if (r <= 0) return null; o += r; } return b; }
        static void WriteJson(Stream st, object o) { Write(st, Encoding.UTF8.GetBytes(Program.Json.Serialize(o))); }
        static Dictionary<string, object> ReadJson(Stream st) { var b = Read(st); return b == null ? null : Program.Json.DeserializeObject(Encoding.UTF8.GetString(b)) as Dictionary<string, object>; }
        static string J(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : null; }
        public static byte[] Hmac(byte[] key, params byte[][] parts) { using (var h = new System.Security.Cryptography.HMACSHA256(key)) { foreach (var p in parts) h.TransformBlock(p, 0, p.Length, null, 0); h.TransformFinalBlock(new byte[0], 0, 0); return h.Hash; } }
        static byte[] U(string s) { return Encoding.UTF8.GetBytes(s ?? ""); }
        public static string Fingerprint(string key) { var h = Hmac(Convert.FromBase64String(key), U("commsunit-fingerprint")); return BitConverter.ToString(h, 0, 4).Replace("-", "").Insert(4, "-"); }

        // ---- pairing. The asking station sends its RSA-encrypted secret; the asked station shows a code; the asking
        // station's user types it; a proof over the secret and the code finishes it on both sides.
        class Pending { public string Code, Secret, Peer; public TcpClient C; public long At; public Peer P; }
        static readonly Dictionary<string, Pending> pending = new Dictionary<string, Pending>();
        public static string Pair(string addr, int port, string network)
        {
            var c = new TcpClient(); var ar = c.BeginConnect(addr, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(5000) || !c.Connected) { try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); } throw new Exception("No CommsUnit answered at " + addr + ":" + port + ". Check the address, and that links are turned on there."); }
            c.EndConnect(ar);
            var st = c.GetStream(); c.ReceiveTimeout = 30000;
            WriteJson(st, new Dictionary<string, object> { { "op", "pair" }, { "id", MyId }, { "call", Station.Call() ?? "" }, { "name", MyName }, { "port", MyPort }, { "network", network ?? "lan" } });
            var r = ReadJson(st); if (r == null || J(r, "op") != "pairKey") { c.Close(); throw new Exception(J(r, "error") ?? "The other station didn't answer the pairing request."); }
            var secret = new byte[32]; using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(secret);
            byte[] enc; using (var rsa = new System.Security.Cryptography.RSACryptoServiceProvider()) { rsa.FromXmlString(J(r, "rsa")); enc = rsa.Encrypt(secret, true); }
            WriteJson(st, new Dictionary<string, object> { { "op", "pairSecret" }, { "s", Convert.ToBase64String(enc) } });
            string token = Guid.NewGuid().ToString("N");
            var p = new Peer { Id = J(r, "id"), Call = J(r, "call") ?? "", Name = J(r, "name") ?? "", Addr = addr, Port = port, Network = network ?? "lan", Encrypt = network == "vpn" || network == "internet" };
            lock (gate) pending[token] = new Pending { Secret = Convert.ToBase64String(secret), C = c, At = Jobs.Now(), P = p };
            return token;   // the UI now asks for the code shown on the other station
        }
        public static Dictionary<string, object> FinishPair(string token, string code)
        {
            Pending pd; lock (gate) { pending.TryGetValue(token, out pd); pending.Remove(token); }
            if (pd == null) throw new Exception("That pairing has expired. Start again.");
            var st = pd.C.GetStream(); var sec = Convert.FromBase64String(pd.Secret); code = (code ?? "").Replace(" ", "").Replace("-", "");
            try
            {
                WriteJson(st, new Dictionary<string, object> { { "op", "pairProof" }, { "m", Convert.ToBase64String(Hmac(U(code), sec, U("ask"))) } });
                var r = ReadJson(st);
                if (r == null || J(r, "op") != "paired" || J(r, "m") != Convert.ToBase64String(Hmac(U(code), sec, U("answer")))) throw new Exception(J(r, "error") ?? "The code didn't match. Pairing stopped; start again for a new code.");
                var p = pd.P; p.Key = Convert.ToBase64String(Hmac(sec, U(code), U("commsunit-link-key"))); p.PairedAt = Jobs.Now();
                lock (gate) peers[p.Id] = p; SavePeers(); Changed();
                return new Dictionary<string, object> { { "id", p.Id }, { "name", p.Name }, { "fingerprint", Fingerprint(p.Key) } };
            }
            finally { try { pd.C.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
        }
        static void Incoming(TcpClient c)
        {
            var st = c.GetStream(); c.ReceiveTimeout = 120000;
            var h = ReadJson(st); if (h == null) { c.Close(); return; }
            if (J(h, "op") == "pair") { AnswerPair(c, st, h); return; }
            if (J(h, "op") == "hello") { Peer p; lock (gate) peers.TryGetValue(J(h, "id") ?? "", out p); if (p == null) { WriteJson(st, new Dictionary<string, object> { { "op", "error" }, { "error", "not paired" } }); c.Close(); return; }
                if ((p.Network == "lan" || p.Network == "amateur") && !p.ByName) { var ep = c.Client.RemoteEndPoint as IPEndPoint; if (ep != null) p.Addr = ep.Address.ToString(); }
                new Session(p, c, false, h).Run(); return; }
            c.Close();
        }
        static void AnswerPair(TcpClient c, Stream st, Dictionary<string, object> h)
        {
            using (var rsa = new System.Security.Cryptography.RSACryptoServiceProvider(2048))
            {
                WriteJson(st, new Dictionary<string, object> { { "op", "pairKey" }, { "id", MyId }, { "call", Station.Call() ?? "" }, { "name", MyName }, { "rsa", rsa.ToXmlString(false) } });
                var s1 = ReadJson(st); if (s1 == null || J(s1, "op") != "pairSecret") { c.Close(); return; }
                var sec = rsa.Decrypt(Convert.FromBase64String(J(s1, "s")), true);
                string code; using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) { var b = new byte[4]; rng.GetBytes(b); code = ((BitConverter.ToUInt32(b, 0) % 900000) + 100000).ToString(); }
                string who = (J(h, "name") ?? "") + (string.IsNullOrEmpty(J(h, "call")) ? "" : " (" + J(h, "call") + ")");
                Events.Publish(new Dictionary<string, object> { { "type", "linkPairCode" }, { "code", code.Substring(0, 3) + " " + code.Substring(3) }, { "who", who } });
                if (Devices.Fake) Log.Write("Test: pairing code " + code);
                var pr = ReadJson(st);
                Events.Publish(new Dictionary<string, object> { { "type", "linkPairDone" } });
                if (pr == null || J(pr, "op") != "pairProof" || J(pr, "m") != Convert.ToBase64String(Hmac(U(code), sec, U("ask"))))
                { try { WriteJson(st, new Dictionary<string, object> { { "op", "error" }, { "error", "The code didn't match." } }); } catch (Exception qx) { Noticed.Note(qx); } c.Close(); Log.Write("Links: pairing from " + who + " failed (wrong code)"); return; }
                var ep = c.Client.RemoteEndPoint as IPEndPoint; int port; int.TryParse(J(h, "port"), out port);
                var p = new Peer { Id = J(h, "id"), Call = J(h, "call") ?? "", Name = J(h, "name") ?? "", Addr = ep != null ? ep.Address.ToString() : "", Port = port > 0 ? port : 7373, Network = "lan" };
                // 3.76.0: the kind of network, and so whether to encrypt, is the one picked on the station that asked
                string nw = J(h, "network"); if (nw == "amateur" || nw == "vpn" || nw == "internet") { p.Network = nw; p.Encrypt = nw != "amateur"; }
                Found f; lock (gate) if (!found.TryGetValue(p.Id, out f)) f = null;
                p.Key = Convert.ToBase64String(Hmac(sec, U(code), U("commsunit-link-key"))); p.PairedAt = Jobs.Now();
                lock (gate) peers[p.Id] = p; SavePeers();
                WriteJson(st, new Dictionary<string, object> { { "op", "paired" }, { "m", Convert.ToBase64String(Hmac(U(code), sec, U("answer"))) } });
                Events.Publish(new Dictionary<string, object> { { "type", "toast" }, { "text", "Paired with " + who + ". Security code " + Fingerprint(p.Key) + " (it should match on both stations)." } });
                Changed(); c.Close();
            }
        }
        static bool First(Peer p) { return string.CompareOrdinal(MyId, p.Id) < 0; }
        static void Dial(Peer p)
        {
            lock (p) { if (p.Sess != null || p.State == "connecting") return; p.State = "connecting"; }
            try
            {
                // a station known by name that's on this network right now is called here: many routers can't reach their own public address
                Found f = null; if (p.ByName) lock (gate) found.TryGetValue(p.Id, out f);
                var c = f != null ? Reach(f.Addr, f.Port) : null; if (c == null) c = Reach(p.Addr, p.Port);
                if (c == null) { lock (p) { if (p.Sess != null) return; p.State = "offline"; p.Error = "no answer at " + p.Addr + ":" + p.Port; } Changed(); return; }
                new Session(p, c, true, null).Run();
            }
            catch (Exception ex) { lock (p) { if (p.Sess != null) return; p.State = "offline"; p.Error = ex.Message; } Changed(); }
        }
        static TcpClient Reach(string addr, int port)
        {
            var c = new TcpClient();
            try { var ar = c.BeginConnect(addr, port, null, null); if (ar.AsyncWaitHandle.WaitOne(5000) && c.Connected) { c.EndConnect(ar); return c; } }
            catch (Exception ex) { Noticed.Note(ex); }   // a name that can't be looked up, for one
            try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); }
            return null;
        }

        // ---- a running link
        public class Session
        {
            readonly Peer p; readonly TcpClient c; readonly Stream st; readonly bool dialer; Dictionary<string, object> hello;
            byte[] mac, enc; long sendSeq, recvSeq = -1; long pingAt; volatile bool closed; bool lead; long upAt; readonly object sendLock = new object(); ulong recvWin;
            public volatile bool Pic;   // the other end is 3.80.0 or newer: it takes the whole map
            public Session(Peer p, TcpClient c, bool dialer, Dictionary<string, object> hello) { this.p = p; this.c = c; st = c.GetStream(); this.dialer = dialer; this.hello = hello; }
            public void Run()
            {
                try
                {
                    var key = Convert.FromBase64String(p.Key); var nMine = new byte[16]; using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(nMine);
                    byte[] nA, nB;
                    if (dialer)
                    {
                        WriteJson(st, new Dictionary<string, object> { { "op", "hello" }, { "id", MyId }, { "v", Proto }, { "n", Convert.ToBase64String(nMine) } });
                        var r = ReadJson(st); if (r == null || J(r, "op") != "hello2") throw new Exception(J(r, "error") ?? "the other station didn't accept the link");
                        int rv; int.TryParse(J(r, "v"), out rv); if (rv < Proto) throw new Exception("that station runs an older CommsUnit; both need 3.0 or newer to link");
                        nA = nMine; nB = Convert.FromBase64String(J(r, "n"));
                        if (J(r, "m") != Convert.ToBase64String(Hmac(key, nA, nB, U("B")))) throw new Exception("the other station couldn't prove it holds the link key (pair again)");
                        WriteJson(st, new Dictionary<string, object> { { "op", "hello3" }, { "m", Convert.ToBase64String(Hmac(key, nA, nB, U("A"))) } });
                    }
                    else
                    {
                        nA = Convert.FromBase64String(J(hello, "n")); nB = nMine;
                        int hv; int.TryParse(J(hello, "v"), out hv); if (hv < Proto) { try { WriteJson(st, new Dictionary<string, object> { { "op", "error" }, { "error", "this station runs CommsUnit 3.0 or newer; update to link with it" } }); } catch (Exception qx) { Noticed.Note(qx); } throw new Exception("that station runs an older CommsUnit; both need 3.0 or newer to link"); }
                        WriteJson(st, new Dictionary<string, object> { { "op", "hello2" }, { "v", Proto }, { "n", Convert.ToBase64String(nB) }, { "m", Convert.ToBase64String(Hmac(key, nA, nB, U("B"))) } });
                        var r = ReadJson(st); if (r == null || J(r, "m") != Convert.ToBase64String(Hmac(key, nA, nB, U("A")))) throw new Exception("the other station couldn't prove it holds the link key (pair again)");
                    }
                    var sk = Hmac(key, nA, nB, U("session")); mac = Hmac(sk, U("mac")); enc = Hmac(sk, U("enc"));
                    lock (p)
                    {
                        // Both stations called at once: both keep the call from the one that goes first. An older link is replaced, since the other end wouldn't call again if it still had it.
                        bool mine = dialer == First(p);
                        if (p.Sess != null && !mine && p.Sess.lead && Mono.Ms - p.Sess.upAt < 10000) { closed = true; try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); } return; }
                        if (p.Sess != null) { p.Sess.Close("replaced by a new connection"); }
                        lead = mine; upAt = Mono.Ms; p.Missed = 0; p.Sess = this; p.State = "connected"; p.Error = ""; p.Since = Jobs.Now(); p.In = p.Out = 0; }
                    Changed(); Log.Write("Link to " + p.Name + " up (" + (p.Encrypt ? "signed and encrypted" : "signed") + ")");
                    c.ReceiveTimeout = 60000; Ping();
                    var me = this; ThreadPool.QueueUserWorkItem(_ => { SendStatus(); SyncTo(p, me); });
                    while (!closed) { var f = Read(st); if (f == null) break; OnFrame(f); }
                    Close("the other station closed the link");
                }
                catch (Exception ex) { Close(ex.Message); }
            }
            public void Close(string why)
            {
                if (closed) return; closed = true;
                try { c.Close(); } catch (Exception qx) { Noticed.Note(qx); }
                // also when the link never came up (refused, wrong key, older CommsUnit), so the reason shows
                bool was; lock (p) { was = p.Sess == this; if (was || p.Sess == null) { p.Sess = null; p.State = "offline"; p.Error = why ?? ""; } }
                if (was) Log.Write("Link to " + p.Name + " closed: " + (why ?? "no reason given"));
                Changed(); if (was) ThreadPool.QueueUserWorkItem(_ => SendStatus());
            }
            // frame: 8-byte sequence | 1 flag (1 = encrypted) | [16-byte IV] | body | 32-byte HMAC over everything before it
            public void Send(Dictionary<string, object> msg)
            {
                if (closed) return;
                try
                {
                    // Numbered and written under one lock: frames sent from two threads at once must leave in number order,
                    // or the other station refuses the lower number as a replay and drops the link.
                    lock (sendLock) {
                    var body = Encoding.UTF8.GetBytes(Program.Json.Serialize(msg)); long seq = ++sendSeq;
                    var ms = new MemoryStream(); ms.Write(BitConverter.GetBytes(seq), 0, 8); ms.WriteByte((byte)(p.Encrypt ? 1 : 0));
                    if (p.Encrypt)
                        using (var aes = new System.Security.Cryptography.AesManaged { Key = enc, Mode = System.Security.Cryptography.CipherMode.CBC })
                        { aes.GenerateIV(); ms.Write(aes.IV, 0, 16); using (var e = aes.CreateEncryptor()) { var ct = e.TransformFinalBlock(body, 0, body.Length); ms.Write(ct, 0, ct.Length); } }
                    else ms.Write(body, 0, body.Length);
                    var head = ms.ToArray(); var m = Hmac(mac, head); var all = new byte[head.Length + 32]; Buffer.BlockCopy(head, 0, all, 0, head.Length); Buffer.BlockCopy(m, 0, all, head.Length, 32);
                    Write(st, all); p.Out++;
                    }
                }
                catch (Exception ex) { Close(ex.Message); }
            }
            void OnFrame(byte[] f)
            {
                if (f.Length < 41) throw new Exception("short frame");
                var head = new byte[f.Length - 32]; Buffer.BlockCopy(f, 0, head, 0, head.Length);
                var m = new byte[32]; Buffer.BlockCopy(f, head.Length, m, 0, 32);
                if (!Hmac(mac, head).SequenceEqual(m)) throw new Exception("a frame failed its signature check, so the link was closed");
                // Replays are refused with a 64-frame window, so a frame that arrives just after a later one (as 3.4 and older
                // can send them) is still taken once.
                long seq = BitConverter.ToInt64(head, 0);
                if (seq > recvSeq) { int sh = (int)Math.Min(64, seq - recvSeq); recvWin = sh >= 64 ? 0 : recvWin << sh; recvWin |= 1; recvSeq = seq; }
                else { long back = recvSeq - seq; if (back >= 64 || (recvWin & (1UL << (int)back)) != 0) throw new Exception("a replayed frame was refused"); recvWin |= 1UL << (int)back; }
                byte[] body;
                if (head[8] == 1)
                {
                    var iv = new byte[16]; Buffer.BlockCopy(head, 9, iv, 0, 16);
                    using (var aes = new System.Security.Cryptography.AesManaged { Key = enc, IV = iv, Mode = System.Security.Cryptography.CipherMode.CBC }) using (var d = aes.CreateDecryptor()) body = d.TransformFinalBlock(head, 25, head.Length - 25);
                }
                else { body = new byte[head.Length - 9]; Buffer.BlockCopy(head, 9, body, 0, body.Length); }
                p.In++;
                var msg = Program.Json.DeserializeObject(Encoding.UTF8.GetString(body)) as Dictionary<string, object>; if (msg == null) return;
                Receive(p, msg, this);
            }
            public void Ping() { if (closed) return; pingAt = Mono.Ms; Send(new Dictionary<string, object> { { "t", "ping" }, { "at", pingAt } }); }
            public void Pong(long at) { p.Rtt = Mono.Ms - at; Changed(); }
            public bool Closed { get { return closed; } }
        }

        // ---- what's shared, as a mesh
        static string ShareOf(Peer p, string what) { string v; return p.Share.TryGetValue(what, out v) ? v : what == "chat" ? "both" : null; }   // links paired before chat existed: chat on
        static bool Sends(Peer p, string what) { if (what == "status") return true; var v = ShareOf(p, what); return v == "both" || v == "send"; }
        static bool Takes(Peer p, string what) { if (what == "status") return true; var v = ShareOf(p, what); return v == "both" || v == "recv"; }
        const int MaxHops = 8;
        static bool Live(string k) { return k == "docGet" || k == "docPart" || k == "wlReq" || k == "wlResp" || k == "wlState" || k == "sbs" || k == "ais" || k == "isRel" || k == "isRelAck" || k == "msgVia" || k == "netReq" || k == "netResp" || k == "fileQ" || k == "fileInfo" || k == "fileGet" || k == "fileChunk" || k == "addrList" || k == "addrListR" || k == "skyQ" || k == "skyA" || k == "tun" || k == "aprsTx" || k == "pic"; }   // objEdit and objLog are kept: an owner that was offline applies the change when it comes back   // isRel: objects resend on their own schedule, so no catch-up   // relayed as they come, not kept for catch-up
        static bool Chatty(string k) { return k == "chatGrp" || k == "mapEv" || k == "geof" || k == "incDoc" || k == "wlFile" || k == "chat" || k == "chatDel" || k == "chatAck" || k == "objReq" || k == "objResp" || k == "objPub" || k == "form" || k == "formAck" || k == "formRead" || k == "formReply" || k == "hl" || k == "objEdit" || k == "objLog" || k == "tag"; }   // kept 7 days, so a station away for days still gets them
        static bool FirstTime(string id, string kind)
        {
            lock (seen) { if (seen.ContainsKey(id)) return false; seen[id] = Jobs.Now() + (Live(kind) ? 120000L : Chatty(kind) ? 8 * 86400000L : 3 * 3600000L); return true; }
        }
        // Something this station has (heard, measured or made) goes out to every link.
        static Dictionary<string, object> Originate(string kind, string share, string line, Dictionary<string, object> data, string key)
        {
            if (!on || Relaying) return null;
            var env = new Dictionary<string, object> { { "t", "item" }, { "k", kind }, { "s", share }, { "id", MyId + ":" + Jobs.Now().ToString("x") + ":" + Interlocked.Increment(ref seqN).ToString("x") },
                { "o", MyId }, { "on", MyName }, { "oc", Station.Call() ?? "" }, { "ts", Jobs.Now() }, { "h", 0 } };
            if (line != null) env["l"] = line; if (data != null) env["d"] = data;
            FirstTime(J(env, "id"), kind);
            if (key != null) Keep(env, key.EndsWith(":") ? key + J(env, "id") : key);
            Forward(null, env);
            if (kind != "status" && kind != "isRelAck" && kind != "skyQ" && kind != "skyA") HostAct(true, kind, data != null ? (J(data, "what") ?? J(data, "name")) : null, null);
            return env;
        }
        // ---- what this station sends to the services host (or, on the host, receives): shown on the top-bar chip.
        static readonly object actGate = new object();
        static readonly Queue<DateTime> actTimes = new Queue<DateTime>();
        static DateTime actLastAt = DateTime.MinValue, actPublished = DateTime.MinValue; static string actLastWhat = "", actLastFrom = "", actResult = "", actResultErr = "";
        static int actRelayed;
        static string ActWhat(string kind, string what)
        {
            if (!string.IsNullOrEmpty(what) && (kind == "isRel" || kind == "objReq" || kind == "objPub")) return what;
            switch (kind) { case "aprs": case "aprs2": return "APRS heard by radio"; case "wx": return "weather"; case "sbs": return "aircraft"; case "ais": return "ships"; case "pic": return "aircraft, ships and drones"; case "mine": return "its objects"; case "chat": return "a chat message"; case "chatDel": return "a deleted chat message"; case "chatGrp": return "a chat group"; case "mapEv": return "an event"; case "geof": return "a geofence"; case "incDoc": return "an incident document"; case "chatAck": return "a chat receipt"; case "netReq": return "map and weather data"; case "form": return "an ICS form"; case "tag": return "a shared tag"; case "fileGet": return "the FAA registry or Light List"; case "formAck": case "formRead": case "formReply": return "a form receipt"; case "isRel": return "an object for APRS-IS"; case "msg": return "an APRS message"; case "msgAck": return "an APRS message ack"; case "objEdit": return "an object change"; case "objLog": return "the object log"; case "hl": return "a highlight"; case "msgVia": return "an APRS message or ack to send"; case "objReq": return "an object request"; case "objResp": return "an object answer"; case "objPub": return "an official object"; case "nc": return "Control Station"; case "wlReq": case "wlResp": case "wlState": return "the Winlink mailbox"; default: return kind; }
        }
        static void HostAct(bool sent, string kind, string what, string from)
        {
            string gw = GatewayId; if (string.IsNullOrEmpty(gw)) return;
            if (sent && gw == MyId) return;          // the host itself counts what arrives
            if (!sent && gw != MyId) return;
            var now = DateTime.UtcNow; bool pub;
            lock (actGate)
            {
                actTimes.Enqueue(now); while (actTimes.Count > 0 && (now - actTimes.Peek()).TotalMinutes > 10) actTimes.Dequeue();
                actLastAt = now; actLastWhat = ActWhat(kind, what); actLastFrom = from ?? "";
                pub = (Mono.Utc - actPublished).TotalMilliseconds >= 900; if (pub) actPublished = Mono.Utc;
            }
            if (pub) Events.Publish(new Dictionary<string, object> { { "type", "hostAct" }, { "dir", sent ? "out" : "in" } });
        }
        static void HostResult(string err) { lock (actGate) { actResult = err == null ? "ok" : "err"; actResultErr = err ?? ""; } Events.Publish(new Dictionary<string, object> { { "type", "hostAct" }, { "dir", "result" } }); }
        public static Dictionary<string, object> HostActState()
        {
            lock (actGate)
            {
                var now = DateTime.UtcNow; while (actTimes.Count > 0 && (now - actTimes.Peek()).TotalMinutes > 10) actTimes.Dequeue();
                return new Dictionary<string, object> { { "count10", actTimes.Count }, { "lastAt", actLastAt == DateTime.MinValue ? 0 : (long)(actLastAt - new DateTime(1970, 1, 1)).TotalMilliseconds }, { "lastWhat", actLastWhat }, { "lastFrom", actLastFrom }, { "result", actResult }, { "err", actResultErr }, { "relayed10", actRelayed } };
            }
        }
        static void Keep(Dictionary<string, object> env, string key)
        {
            var e = new Dictionary<string, object>(env); e["key"] = key;
            lock (store) { Dictionary<string, object> old; if (store.TryGetValue(key, out old) && L(old, "ts") > L(e, "ts")) return; store[key] = e; } storeDirty = true;
        }
        static void Forward(Peer from, Dictionary<string, object> env)
        {
            string share = J(env, "s") ?? "map";
            List<Peer> ps; lock (gate) ps = peers.Values.Where(x => x != from && x.Sess != null && Sends(x, share) && (!Newer(J(env, "k")) || x.Sess.Pic)).ToList(); if (ps.Count == 0) return;
            PutAge(env);
            foreach (var q in ps) { var qs = q.Sess; if (qs != null) qs.Send(env); }
        }
        // When a link comes up, send everything recent; the other side drops what it already has. That's the catch-up.
        static void SyncTo(Peer p, Session s)
        {
            SeedStore(); List<Dictionary<string, object>> l; lock (store) l = store.Values.Where(x => !Newer(J(x, "k"))).OrderBy(x => L(x, "ts")).ToList();   // the newer kinds go in SendPicture
            int n = 0;
            foreach (var e in l)
            {
                if (s.Closed) return;
                if (!Sends(p, J(e, "s") ?? "map")) continue;
                var env = new Dictionary<string, object>(e); env.Remove("key"); PutAge(env); s.Send(env); n++;
            }
            if (n > 0) Log.Write("Link to " + p.Name + ": caught it up with " + n + " recent item" + (n == 1 ? "" : "s"));
        }
        static string KeyFor(string origin, string kind, string pkt)
        {
            int c = pkt.IndexOf(':'); string src = c > 0 ? pkt.Substring(0, pkt.IndexOf('>') > 0 ? pkt.IndexOf('>') : c) : pkt; string info = c >= 0 ? pkt.Substring(c + 1) : "";
            if (info.StartsWith(":")) return null;                                  // messages: no key, kept as they are (below)
            if (info.Length >= 11 && info[0] == ';') return "a:" + origin + ":obj:" + info.Substring(1, 9).TrimEnd();
            if (info.Length >= 4 && info[0] == ')') { int e = info.IndexOfAny(new[] { '!', '_' }, 1); if (e > 1) return "a:" + origin + ":obj:" + info.Substring(1, e - 1); }
            if (info.StartsWith("}")) return KeyFor(origin, kind, info.Substring(1));
            // 3.80.0: a status or telemetry packet doesn't take the place of the station's position
            return "a:" + origin + ":" + src + (IsCache.Key(pkt) != null || info.Length == 0 ? "" : ":" + info[0]);
        }
        static readonly System.Text.RegularExpressions.Regex RfLine = new System.Text.RegularExpressions.Regex(@"^\[0(L|\.\d+)?\]\s+(\S+>\S+?:.*)$");
        public static void OnRf(string text)
        {
            var m = RfLine.Match(text); if (!m.Success) return; if (m.Groups[1].Value != "L") { OneSender.Heard(m.Groups[2].Value); HeardBack.Heard(m.Groups[2].Value, null); }   // "0L" is one this station sent
            if (!on) return;
            string pkt = m.Groups[2].Value.TrimEnd(); int c = pkt.IndexOf(':'); string info = c >= 0 ? pkt.Substring(c + 1) : "";
            bool msg = info.StartsWith(":");
            Originate("aprs", msg ? "msgs" : "map", pkt, null, msg ? "m:" + MyId + ":" + Jobs.Now().ToString("x") + ":" + Interlocked.Increment(ref seqN).ToString("x") : KeyFor(MyId, "aprs", pkt));
        }
        // 3.66.0: a packet from a second APRS radio on another frequency. A kind of its own, so older versions don't put it on their main map or gate it.
        public static void ShareLayer(string line, string layer, string name, string subject)
        {
            HeardBack.Heard(line, null);
            int c = line.IndexOf(':'); if (!on || c < 0 || (c + 1 < line.Length && line[c + 1] == ':')) return;   // messages stay on their own frequency
            Originate("aprs2", "map", line, new Dictionary<string, object> { { "layer", layer }, { "name", name } }, "a2:" + MyId + ":" + layer + ":" + subject);
        }
        public static void OnSbs(string line) { if (on && !Relaying) Originate("sbs", "map", line, null, null); }
        public static void OnAis(string line) { if (on && !Relaying) Originate("ais", "map", line, null, null); }
        // A test hook (fake devices only): treat a line as heard by this station's radio.
        public static void TestRf(string text) { if (!Devices.Fake) return; var m = RfLine.Match(text); if (m.Success) RfCache.Add(m.Groups[2].Value.TrimEnd(), Jobs.Now()); OnRf(text); }

        // ---- station status
        public static bool Linked { get { if (!on) return false; lock (gate) return peers.Values.Any(x => x.Sess != null); } }
        public static void StatusNow() { SendStatus(); }
        // 3.92.0: linked CommsUnits in reach with a Winlink mailbox of their own, and the addresses it takes mail for
        public static List<Dictionary<string, object>> WlPeers()
        {
            var r = new List<Dictionary<string, object>>(); if (!on) return r; var h = Hops();
            lock (stations) foreach (var s in stations.Values) { var w = s.ContainsKey("wl") ? s["wl"] as Dictionary<string, object> : null; if (w == null || J(s, "id") == MyId || !h.ContainsKey(J(s, "id")) || !Fresh(s, 150000)) continue; var l = (w.ContainsKey("addr") ? w["addr"] as System.Collections.IEnumerable : null ?? new object[0]); if (l == null) continue; r.Add(new Dictionary<string, object> { { "id", J(s, "id") }, { "name", J(s, "name") }, { "call", J(s, "call") }, { "addr", l.Cast<object>().Select(Convert.ToString).ToList() } }); }
            return r;
        }
        static Dictionary<string, object> GpsField(Dictionary<string, object> st) { return st != null && st.ContainsKey("gps") ? st["gps"] as Dictionary<string, object> : null; }
        // A linked station's shared GPS, while it's fresh.
        public static Dictionary<string, object> GpsOf(string id)
        {
            lock (stations) { Dictionary<string, object> s; if (!stations.TryGetValue(id, out s)) return null; var g = GpsField(s); return g != null && J(g, "has") == "True" && g.ContainsKey("lat") && g["lat"] != null && Jobs.Now() - L(s, "heard") < 150000 ? g : null; }
        }
        // 3.76.0: the sky over a linked station with a GPS. Its satellites come with its status; somebody looking at them asks for
        // the newest and for what they've missed of the last 3 hours.
        public static void AskSky(string id, long since) { if (on) Originate("skyQ", "map", null, new Dictionary<string, object> { { "to", id }, { "since", since } }, null); }
        static void OnSky(Dictionary<string, object> msg, string kind, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            if (kind == "skyQ")
            {
                long since = L(d, "since"); bool own = GpsFeed.On; if (!GpsFeed.Share || (!own && !PiGps.Shared)) return; if (!own) PiGps.Watch();
                ThreadPool.QueueUserWorkItem(_ => { try { var a = own ? GpsSky.ForLink(since) : PiGps.ForLink(since); a["to"] = origin; a["gps"] = GpsFeed.ForLinks(); Originate("skyA", "map", null, a, null); } catch (Exception ex) { Log.Write("GPS: couldn't send the sky to a linked station: " + ex.Message); } });
                return;
            }
            var g = d.ContainsKey("gps") ? d["gps"] as Dictionary<string, object> : null; if (g == null || J(g, "has") != "True") return;
            lock (stations) { Dictionary<string, object> s; if (stations.TryGetValue(origin, out s)) { s["gps"] = g; s["heard"] = L(msg, "ts"); } }
            GpsSky.FromLink(origin, d);
        }
        public static List<object> GpsPeers()
        {
            var hops = on ? Hops() : new Dictionary<string, int>(); var res = new List<object>();
            // one with a GPS that went out of reach stays listed for 2 hours (3.76.0), marked as gone
            lock (stations) foreach (var s in stations.Values.Where(x => J(x, "id") != MyId && (hops.ContainsKey(J(x, "id")) || on && L(x, "signedOff") == 0 && J(GpsField(x), "has") == "True" && Jobs.Now() - L(x, "heard") < 7200000)).OrderBy(x => J(x, "name")))
                res.Add(new Dictionary<string, object> { { "gone", !hops.ContainsKey(J(s, "id")) }, { "id", J(s, "id") }, { "name", J(s, "name") }, { "call", J(s, "call") }, { "age", Jobs.Now() - L(s, "heard") }, { "gps", GpsField(s) } });
            return res;
        }
        // 3.90.0: a directly linked CommsUnit's clock and this one's don't agree.
        public static bool ClocksDiffer { get { lock (gate) return peers.Values.Any(x => x.Sess != null && Math.Abs(x.Skew) > TrueTime.Wrong); } }
        public static void ClockMoved(double ms) { lock (gate) foreach (var p in peers.Values) p.Skew -= (long)ms; }   // this one's was set: how far apart they are changed with it
        class TimeTry { public double Rtt, Off; } static readonly Dictionary<string, List<TimeTry>> tries = new Dictionary<string, List<TimeTry>>();
        static double NowMs { get { return (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds + Mono.FakeSkew; } }
        // Asks a directly linked CommsUnit with a GPS for the time, eight times, and keeps the answer with the shortest trip.
        public static void AskTime()
        {
            if (!on) return; Peer p = null; List<Peer> ps; lock (gate) ps = peers.Values.Where(x => x.Sess != null).OrderBy(x => x.Rtt < 0 ? 9999 : x.Rtt).ToList();
            lock (stations) foreach (var x in ps) { Dictionary<string, object> st; if (!stations.TryGetValue(x.Id, out st)) continue; var g = GpsField(st); if (g != null && J(g, "time") == "True" && Fresh(st, 150000)) { p = x; break; } } if (p == null) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (tries) tries[p.Id] = new List<TimeTry>();
                for (int i = 0; i < 8; i++) { var s = p.Sess; if (s == null) return; s.Send(new Dictionary<string, object> { { "t", "timeQ" }, { "a", NowMs } }); Thread.Sleep(200); }
                Thread.Sleep(1200); TimeTry best; lock (tries) { best = tries[p.Id].OrderBy(x => x.Rtt).FirstOrDefault(); tries.Remove(p.Id); }
                if (best != null && best.Rtt < 2000) GpsFeed.PeerTime(p.Name, best.Off);
            });
        }
        static void OnTime(Peer p, Dictionary<string, object> m)
        {
            double t4 = NowMs, a = Convert.ToDouble(m["a"]), b = Convert.ToDouble(m["b"]), c = Convert.ToDouble(m["c"]);
            lock (tries) { List<TimeTry> l; if (tries.TryGetValue(p.Id, out l)) l.Add(new TimeTry { Rtt = (t4 - a) - (c - b), Off = ((b - a) + (c - t4)) / 2 }); }
        }
        static void SendStatus()
        {
            try { AprsIs.RefreshLinkFilter(); } catch (Exception qx) { Noticed.Note(qx); }
            if (!on) return; lastStatus = Mono.Ms;
            var pos = Station.Pos(GpsFeed.Share); List<string> links;   // not the live place when this GPS isn't shared
             lock (gate) links = peers.Values.Where(x => x.Sess != null).Select(x => x.Id).ToList();
            var kt = KissTnc.Current;
            var d = new Dictionary<string, object> {
                { "call", Station.Call() ?? "" }, { "name", MyName }, { "ver", Assembly.GetExecutingAssembly().GetName().Version.ToString(3) },
                { "lat", pos != null ? pos["lat"] : null }, { "lon", pos != null ? pos["lon"] : null },
                { "tnc", Jobs.TncRunning || kt != null }, { "tncType", KissTnc.Enabled ? "KISS TNC" : "Dire Wolf" }, { "radios", Connections.List().Count },
                { "internet", latency >= 0 }, { "latency", latency >= 0 ? (object)Math.Round(latency) : null }, { "aprsis", AprsIs.State }, { "links", links },
                { "aircraft", Adsb.On }, { "ships", Ais.Source != "off" }, { "wx", Tempest.On }, { "signedOff", SignedOffAt },
                { "gw", IsGateway }, { "gwDecline", GwDeclined },
                { "nc", IsNc }, { "ncTerm", ncTerm }, { "ncSince", ncSince }, { "bk", on && iAmBk }, { "bkDecline", Settings.Get("bkDecline") == "true" || Program.Unattended },
                { "objCall", IsNc ? (Settings.Get("ncObjCall") ?? "") : "" }, { "myObjCall", ObjectCall() ?? "" },
                { "hostSelf", HostSelf }, { "hostOk", hostOk }, { "hostCheck", hostCheck }, { "hostPick", IsNc ? (Settings.Get("hostPick") ?? "") : "" }, { "gps", GpsFeed.ForLinks() },
                { "op", Operator.ForLinks() }, { "inc", Incident.ForLinks() }, { "held", WlMail.HeldForLinks() }, { "wl", WlMail.AddrForLinks() }, { "shares", Shares.ForLinks() }, { "lend", Lend.ForLinks() }, { "myMaps", MyMaps.ForLinks() }, { "changing", Changing() }, { "one", OneSender.ForLinks(StationCalls()) } };
            Originate("status", "status", null, d, "s:" + MyId);
        }
        static Dictionary<string, object> Status(Dictionary<string, object> env, Dictionary<string, object> d, string via, int hops)
        {
            var s = new Dictionary<string, object>(d); s["id"] = J(env, "o"); s["heard"] = L(env, "ts"); s["via"] = via; s["hops"] = hops; return s;
        }

        // ---- receiving
        static void Receive(Peer p, Dictionary<string, object> msg, Session s)
        {
            string t = J(msg, "t");
            switch (t)
            {
                case "ping": s.Send(new Dictionary<string, object> { { "t", "pong" }, { "at", msg.ContainsKey("at") ? msg["at"] : 0 } }); return;
                case "pong": long at; if (long.TryParse(J(msg, "at"), out at)) s.Pong(at); return;
                // 3.65.0: the time from a GPS on this station, asked for the way NTP does: when it was asked, when it arrived here,
                // when the answer left. The one asking takes the network's delay out. Older CommsUnits ignore the question.
                case "timeQ": { double t2, t3; bool ok = GpsFeed.Time(out t2); if (ok) { GpsFeed.Time(out t3); s.Send(new Dictionary<string, object> { { "t", "timeR" }, { "a", msg["a"] }, { "b", t2 }, { "c", t3 } }); } return; }
                case "timeR": OnTime(p, msg); return;
                // 3.94.0: a piece of a map, straight between two linked stations, never passed on. Older CommsUnits ignore the question.
                case "mapQ": ThreadPool.QueueUserWorkItem(_ => { try { var r = MyMaps.Serve(p.Id, msg); r["t"] = "mapR"; r["q"] = J(msg, "q"); s.Send(r); } catch (Exception qx) { Noticed.Note(qx); } }); return;
                case "mapR": { KeyValuePair<string, ManualResetEventSlim> w; string q = J(msg, "q") ?? ""; lock (nearWait) if (!nearWait.TryGetValue(q, out w) || w.Key != p.Id) return; lock (nearWait) nearGot[q] = msg; w.Value.Set(); return; }
                case "item": break;
                default: return;
            }
            string id = J(msg, "id"), kind = J(msg, "k") ?? "", share = J(msg, "s") ?? "map", origin = J(msg, "o") ?? "";
            if (id == null || origin == MyId) return;
            if (kind == "status" && origin == p.Id && !s.Pic && TakesPic(msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null)) { s.Pic = true; ThreadPool.QueueUserWorkItem(_ => SendPicture(p, s)); }
            if (!FirstTime(id, kind)) return;                                      // seen it already: a relayed copy
            if (kind == "status" && origin == p.Id && s.Pic && msg.ContainsKey("age") && J(msg, "h") == "0") p.Skew = L(msg, "ts") + L(msg, "age") + Math.Max(0, p.Rtt) / 2 - Jobs.Now();   // 3.90.0: its clock against this one's
            TakeAge(msg, kind, s);
            int hops; int.TryParse(J(msg, "h"), out hops); hops++; if (hops > MaxHops) return;
            if (!Takes(p, share)) return;
            msg["h"] = hops; if (HaveNewer(msg, kind, origin, id) || OldGroup(msg, kind) || OldEvent(msg, kind) || OldFence(msg, kind)) return;
            if (kind != "status" && kind != "skyQ" && kind != "skyA") HostAct(false, kind, null, NameOf(origin));
            Deliver(p, msg, kind, origin);
            if (kind == "is") Keep(msg, KeyOf(kind, origin, id, J(msg, "l") ?? ""));
            else if (!Live(kind) && kind != "aprs") Keep(msg, kind == "mine" ? "mine:" + origin : kind == "objEdit" ? "oe:" + id : kind == "objLog" ? "ol:" + id : kind == "hl" ? "hl:" + HlKey(msg) : kind == "tag" ? "tg:" + TagKey(msg) : kind == "status" ? "s:" + origin : kind == "wx" ? "w:" + origin : kind == "chat" ? "c:" + id : kind == "chatAck" ? "k:" + id : kind == "incDoc" ? IncKey((Dictionary<string, object>)msg["d"]) : kind == "geof" ? FenceKey(msg) : kind == "mapEv" ? EvKey((Dictionary<string, object>)msg["d"]) : kind == "chatGrp" ? "cg:" + J(GroupIn(msg), "id") : kind == "chatDel" ? "cd:" + J(msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null, "mid") : kind == "objReq" ? "q:" + id : kind == "objResp" ? "r:" + id : kind == "objPub" ? "p:" + J(msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null, "name") : "x:" + id);
            if (kind == "aprs") Keep(msg, KeyOf(kind, origin, id, J(msg, "l") ?? "") ?? "m:" + id);
            Forward(p, msg);
        }
        static void Deliver(Peer p, Dictionary<string, object> msg, string kind, string origin)
        {
            string l = J(msg, "l");
            switch (kind)
            {
                case "aprs": case "wx":
                    if (string.IsNullOrEmpty(l)) return;
                    if (kind == "aprs" && Jobs.Now() - L(msg, "ts") < 600000) HeardBack.Heard(l, J(msg, "on") ?? "a linked station");
                    { var hm = RfLine.Match(l); History.Aprs(hm.Success ? hm.Groups[2].Value.TrimEnd() : l, L(msg, "ts")); }
                    Events.Publish(new Dictionary<string, object> { { "type", "link" }, { "line", l }, { "ts", L(msg, "ts") }, { "via", J(msg, "on") ?? "" }, { "vid", origin }, { "hops", msg["h"] } }, true);
                    return;
                case "aprs2": { var ad = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (ad != null) AprsRadios.FromLink(J(ad, "layer"), J(ad, "name"), l, L(msg, "ts"), J(msg, "on")); return; }
                case "is":
                    if (string.IsNullOrEmpty(l)) return;
                    History.Aprs(l, L(msg, "ts"));
                    Events.Publish(new Dictionary<string, object> { { "type", "link" }, { "line", l }, { "ts", L(msg, "ts") }, { "via", J(msg, "on") ?? "" }, { "vid", origin }, { "src", "is" } }, true);
                    return;
                case "pic": OnPic(msg, origin); return;
                case "mine": OnMine(msg, origin); return;
                case "chat": OnChat(msg, origin); return;
                case "chatDel": OnChatDel(msg, origin); return;
                case "chatGrp": OnChatGroup(msg); return;
                case "mapEv": OnMapEvent(msg); return;
                case "geof": Geofences.FromLink(FenceOf(msg), origin); return;
                case "incDoc": OnIncDoc(msg); return;
                case "docGet": OnDocGet(msg, origin); return;
                case "docPart": OnDocPart(msg); return;
                case "nc": OnNc(msg, origin); return;
                case "objReq": OnObjReq(msg, origin); return;
                case "objResp": OnObjResp(msg); return;
                case "objPub": { var pd = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (pd != null) ApplyPub(pd); return; }
                case "chatAck": OnChatAck(msg); return;
                case "wlReq": OnWlReq(msg, origin); return;
                case "wlResp": OnWlResp(msg); return;
                case "tun": { var td = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (td != null && J(td, "to") == MyId) { string tb = J(td, "b"), ti = J(td, "id"); int tn; int.TryParse(J(td, "n"), out tn); long ts = L(td, "s"); ThreadPool.QueueUserWorkItem(_ => { try { Lend.OnTun(origin, ti, tn, ts, tb); } catch (Exception qx) { Noticed.Note(qx); } }); } return; }
                case "shState": { var sd = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (sd != null && J(sd, "to") == MyId && sd["args"] is Dictionary<string, object>) FormShares((Dictionary<string, object>)sd["args"]); return; }
                case "wlFile": { var fd = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (fd != null && origin != MyId) WlMail.OnSharedFile(fd, origin, J(msg, "on") ?? NameOf(origin)); return; }
                case "wlState": { var wd = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var ws = wd != null && wd.ContainsKey("state") ? wd["state"] as Dictionary<string, object> : null; if (ws != null && origin == NcId) WlMail.OnRemoteState(ws); return; }
                case "isRel": OnIsRel(msg, origin); return;
                case "netReq": OnNetReq(msg, origin); return;
                case "form": OnForm(msg, origin); return;
                case "tag": OnTag(msg, origin); return;
                case "fileQ": OnFileQ(msg, origin); return;
                case "fileInfo": OnFileInfo(msg, origin); return;
                case "fileGet": OnFileGet(msg, origin); return;
                case "fileChunk": OnFileChunk(msg); return;
                case "addrList": OnAddrList(msg, origin); return;
                case "addrListR": OnAddrListR(msg); return;
                case "formAck": case "formRead": case "formReply": OnFormReceipt(msg, kind); return;
                case "netResp": OnNetResp(msg); return;
                case "skyQ": case "skyA": OnSky(msg, kind, origin); return;
                case "isRelAck": OnIsRelAck(msg); return;
                case "msgVia": OnMsgVia(msg, origin); return;
                case "aprsTx": { var ad = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (ad != null && J(ad, "to") == MyId) ThreadPool.QueueUserWorkItem(_ => { try { AprsNet.Pass(ad, origin); } catch (Exception qx) { Noticed.Note(qx); } }); return; }
                case "objEdit": OnObjEdit(msg, origin); return;
                case "hl": { var hd = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var he = hd != null && hd.ContainsKey("entry") ? hd["entry"] as Dictionary<string, object> : null; if (he != null) Highlights.Store(he, true); return; }
                case "objLog": { var ld = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var le = ld != null && ld.ContainsKey("entry") ? ld["entry"] as Dictionary<string, object> : null; if (le != null) ObjLog.Store(le); return; }
                case "sbs": if (l != null) { Relaying = true; try { Adsb.Sbs(l); } finally { Relaying = false; } } return;
                case "ais": if (l != null) { Relaying = true; try { Ais.Line(l); } finally { Relaying = false; } } return;
                case "status":
                    var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null) return;
                    lock (stations) stations[origin] = Status(msg, d, p.Name, Convert.ToInt32(msg["h"]));
                    Changed(); ThreadPool.QueueUserWorkItem(_ => { Elect(); ElectNc(); }); return;
            }
        }
        // Recent items for the map when the window opens (linked stations' radio traffic).
        // Callsigns of the other linked stations (for the services host's APRS-IS filter: messages addressed to them).
        public static List<string> LinkedCalls()
        {
            var l = new List<string>(); if (!on) return l;
            lock (stations) foreach (var kv in stations) { if (kv.Key == MyId) continue; string c = (J(kv.Value, "call") ?? "").Trim().ToUpperInvariant(); if (c.Length > 0 && License.LooksAmateur(License.Base(c)) && !l.Contains(c)) l.Add(c); }
            return l;
        }
        public static List<Dictionary<string, object>> Recent()
        {
            List<Dictionary<string, object>> l; lock (store) l = store.Values.Where(x => (J(x, "k") == "aprs" || J(x, "k") == "wx" || J(x, "k") == "is") && J(x, "o") != MyId).OrderBy(x => L(x, "ts")).ToList();
            return l.Select(x => new Dictionary<string, object> { { "line", J(x, "l") }, { "ts", L(x, "ts") }, { "via", J(x, "on") ?? "" }, { "vid", J(x, "o") ?? "" }, { "src", J(x, "k") == "is" ? "is" : "rf" } }).ToList();
        }
        // ---- the link graph, from the link lists each station shares
        static Dictionary<string, HashSet<string>> Graph()
        {
            var g = new Dictionary<string, HashSet<string>>();
            Action<string, string> edge = (a, b) => { if (!g.ContainsKey(a)) g[a] = new HashSet<string>(); if (!g.ContainsKey(b)) g[b] = new HashSet<string>(); g[a].Add(b); g[b].Add(a); };
            lock (gate) foreach (var q in peers.Values) if (q.Sess != null) edge(MyId, q.Id);
            lock (stations) foreach (var st in stations.Values)
            {
                var ls = st.ContainsKey("links") ? st["links"] as System.Collections.IEnumerable : null; if (ls == null) continue;
                if (Jobs.Now() - L(st, "heard") > 120000) continue;               // stale: its links may be gone
                foreach (var x in ls) edge(J(st, "id"), Convert.ToString(x));
            }
            return g;
        }
        static Dictionary<string, int> Bfs(Dictionary<string, HashSet<string>> g, string from)
        {
            var dist = new Dictionary<string, int> { { from, 0 } }; var qq = new Queue<string>(); qq.Enqueue(from);
            while (qq.Count > 0) { var a = qq.Dequeue(); HashSet<string> ns; if (!g.TryGetValue(a, out ns)) continue; foreach (var b in ns) if (!dist.ContainsKey(b)) { dist[b] = dist[a] + 1; qq.Enqueue(b); } }
            return dist;
        }
        static Dictionary<string, int> Hops() { return Bfs(Graph(), MyId); }
        static string NameOf(string id) { if (id == MyId) return MyName; Dictionary<string, object> st; lock (stations) stations.TryGetValue(id ?? "", out st); return st != null ? (J(st, "name") ?? J(st, "call") ?? "another CommsUnit") : "another CommsUnit"; }

        // ---- Services host: the station that hosts everything shared between CommsUnits (today: APRS-IS). Chosen
        // automatically (above) unless a station volunteers ("Host services here") or Control Station assigns one; Net
        // Control's choice wins. A chosen station must pass its own checks, rechecked every minute: internet works, an
        // APRS-IS login works, and it can reach every linked CommsUnit. If a check fails, the automatic choice takes over.
        public static bool HostSelf { get { return Settings.Get("hostSelf") == "true"; } }
        static volatile bool hostOk; static volatile string hostCheck = ""; static long hostCheckedAt; static List<Dictionary<string, object>> hostChecks = new List<Dictionary<string, object>>();
        static string lastHostFail = "";
        static void CheckHost()
        {
            var cs = new List<Dictionary<string, object>>(); Action<string, bool, string> add = (what, ok, detail) => cs.Add(new Dictionary<string, object> { { "what", what }, { "ok", ok }, { "detail", detail } });
            add("Internet", latency >= 0, latency >= 0 ? Math.Round(latency) + " ms to the APRS-IS servers" : "can't reach the internet");
            string srv; string err = AprsIs.TestLogin(out srv);
            add("APRS-IS login", err == null, err == null ? "logged in to " + srv : err);
            var g = Graph(); var reach = Bfs(g, MyId); int fresh = 0, missing = 0;
            lock (stations) foreach (var st in stations.Values) { if (!Fresh(st, 90000)) continue; fresh++; if (!reach.ContainsKey(J(st, "id"))) missing++; }
            add("Reaches every station", fresh > 0 && missing == 0, fresh == 0 ? "no linked CommsUnits heard from" : missing == 0 ? "all " + fresh + " linked CommsUnit" + (fresh == 1 ? "" : "s") : missing + " of " + fresh + " can't be reached");
            add("Location", Station.Pos() != null, Station.Pos() != null ? "set" : "set the station's location (APRS-IS sends the traffic around it)");
            hostChecks = cs; hostOk = cs.All(c => (bool)c["ok"]); hostCheckedAt = Mono.Ms;
            hostCheck = hostOk ? "" : string.Join("; ", cs.Where(c => !(bool)c["ok"]).Select(c => c["what"] + ": " + c["detail"]));
        }
        // The station chosen to host, if any: The Control Station's pick, else a volunteer (the best-placed one if several).
        static string ChosenHost(out string by)
        {
            by = "";
            string ncPick = null;
            if (IsNc) ncPick = Settings.Get("hostPick");
            else if (NcId != null) { Dictionary<string, object> st; lock (stations) stations.TryGetValue(NcId, out st); if (st != null) ncPick = J(st, "hostPick"); }
            if (!string.IsNullOrEmpty(ncPick)) { by = "nc"; return ncPick; }
            var vols = new List<string>(); if (HostSelf) vols.Add(MyId);
            lock (stations) foreach (var st in stations.Values) if (J(st, "hostSelf") == "True" && Fresh(st, 90000)) vols.Add(J(st, "id"));
            if (vols.Count == 0) return null;
            by = "self"; return vols.OrderBy(v => HostPasses(v) ? 0 : 1).ThenBy(v => v, StringComparer.Ordinal).First();   // a volunteer that passes its checks first
        }
        static bool HostPasses(string id)
        {
            if (id == MyId) return hostOk && !GwDeclined;
            Dictionary<string, object> st; lock (stations) stations.TryGetValue(id, out st);
            return st != null && Fresh(st, 90000) && J(st, "hostOk") == "True" && J(st, "gwDecline") != "True" && Hops().ContainsKey(id);
        }
        public static void SetHostSelf(bool on) { Settings.Set("hostSelf", on ? "true" : "false"); if (on) Settings.Set("gwDecline", "false"); if (on) ThreadPool.QueueUserWorkItem(_ => { CheckHost(); SendStatus(); Elect(); Changed(); }); else { SendStatus(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1500); Elect(); Changed(); }); } }
        public static void SetHostPick(string id)
        {
            if (!IsNc) throw new Exception("Only the Control Station assigns the services host.");
            Settings.Set("hostPick", id ?? ""); SendStatus(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1500); Elect(); Changed(); });
        }

        // ---- APRS-IS gateway: exactly one station takes in APRS-IS and shares it with the mesh.
        // Every station runs the same election from the same shared status: lowest latency to the internet (within 20%
        // counts as a tie), then fewest hops to every other CommsUnit, then station ID. A sitting gateway stays until it
        // goes away, declines, or another station has been clearly better for 5 minutes.
        public static volatile string GatewayId, HostChosen, HostChosenBy;
        static volatile bool iAmGw; static long betterSince, onSince; static readonly object electGate = new object();
        public static bool IsGateway { get { return on && iAmGw; } }
        public static bool GwDeclined { get { return Settings.Get("gwDecline") == "true"; } }
        public static volatile bool GwAlone;                                   // declined, and no other station can do it
        class Cand { public string Id; public double Lat; public int HopSum; public bool Claims; }
        static void Elect()
        {
            lock (electGate)
            {
                long now = Jobs.Now();
                bool anyLink; lock (gate) anyLink = peers.Values.Any(x => x.Sess != null);
                if (!on || !anyLink) { GatewayId = null; GwAlone = false; if (iAmGw) StepDown(null, "no linked stations"); return; }
                if (Mono.Ms - onSince < 45000) return;                                // let every station's status arrive first
                var g = Graph(); var reach = Bfs(g, MyId); var cands = new List<Cand>();
                Func<string, int> hopSum = id => Bfs(g, id).Values.Sum();
                if (latency >= 0 && Station.Pos() != null && !GwDeclined) cands.Add(new Cand { Id = MyId, Lat = latency, HopSum = hopSum(MyId), Claims = iAmGw });
                lock (stations) foreach (var st in stations.Values)
                {
                    string id = J(st, "id"); if (id == null || L(st, "signedOff") > 0 || !reach.ContainsKey(id) || now - L(st, "heard") > 90000) continue;
                    object lo; if (J(st, "internet") != "True" || !st.TryGetValue("latency", out lo) || lo == null || J(st, "lat") == null || J(st, "gwDecline") == "True") continue;
                    double lt = Convert.ToDouble(lo, System.Globalization.CultureInfo.InvariantCulture);
                    cands.Add(new Cand { Id = id, Lat = lt, HopSum = 0, Claims = J(st, "gw") == "True" });
                }
                foreach (var c in cands) if (c.Id != MyId) c.HopSum = hopSum(c.Id);
                var ranked = Rank(cands);
                var claims = ranked.Where(c => c.Claims).ToList();
                string cur = claims.Count > 0 ? claims[0].Id : ranked.Count > 0 ? ranked[0].Id : null;
                string by, chosen = ChosenHost(out by); HostChosen = chosen; HostChosenBy = by;
                if (chosen != null)
                {
                    if (HostPasses(chosen)) { cur = chosen; betterSince = 0; lastHostFail = ""; }
                    else if (chosen == MyId && lastHostFail != hostCheck && hostCheckedAt > 0)
                    {
                        lastHostFail = hostCheck;
                        Events.Publish(new Dictionary<string, object> { { "type", "gateway" }, { "state", "hostFailed" }, { "why", hostCheck } });
                    }
                }
                if (iAmGw && cur == MyId && ranked.Count > 0 && ranked[0].Id != MyId && cur != chosen)
                {
                    var me = ranked.First(c => c.Id == MyId); var best = ranked[0];
                    if (best.Lat < me.Lat * 0.8 || best.HopSum < me.HopSum) { if (betterSince == 0) betterSince = Mono.Ms; else if (Mono.Ms - betterSince > 300000) { cur = best.Id; betterSince = 0; } }
                    else betterSince = 0;
                }
                else betterSince = 0;
                GatewayId = cur;
                GwAlone = GwDeclined && cur == null && latency >= 0;
                if (cur == MyId && !iAmGw) Become();
                else if (cur != MyId && iAmGw) StepDown(cur, cur == null ? "no station can be the gateway" : NameOf(cur) + " is better placed");
            }
        }
        static List<Cand> Rank(List<Cand> l)
        {
            if (l.Count == 0) return l;
            double l0 = l.Min(c => c.Lat), band = l0 * 1.2 + 2;
            return l.Where(c => c.Lat <= band).OrderBy(c => c.HopSum).ThenBy(c => c.Id, StringComparer.Ordinal)
                .Concat(l.Where(c => c.Lat > band).OrderBy(c => c.Lat).ThenBy(c => c.HopSum).ThenBy(c => c.Id, StringComparer.Ordinal)).ToList();
        }
        static void Become()
        {
            iAmGw = true; var pos = Station.Pos();
            if (pos != null) AprsIs.HoldForGateway(true, Station.Call() ?? "", Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]));
            Log.Write("Links: this station is now the APRS-IS gateway for the linked CommsUnits");
            Events.Publish(new Dictionary<string, object> { { "type", "gateway" }, { "state", "elected" } });
            ThreadPool.QueueUserWorkItem(_ => SendStatus()); Changed();
        }
        static void StepDown(string to, string why)
        {
            iAmGw = false; AprsIs.HoldForGateway(false, null, 0, 0);
            Log.Write("Links: no longer the APRS-IS gateway (" + why + ")");
            Events.Publish(new Dictionary<string, object> { { "type", "gateway" }, { "state", "stepped" }, { "to", to == null ? "" : NameOf(to) }, { "why", why ?? "" } });
            ThreadPool.QueueUserWorkItem(_ => SendStatus()); Changed();
        }
        public static void SetDecline(bool d)
        {
            Settings.Set("gwDecline", d ? "true" : "false");
            if (d && iAmGw) StepDown(null, "declined here");
            SendStatus(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1500); Elect(); Changed(); });
        }
        // What this station's APRS-IS connection receives goes to the mesh, if it's the gateway. Messages stay out.
        public static void OnIs(string line)
        {
            if (!IsGateway || string.IsNullOrEmpty(line) || line[0] == '#') return;
            int c = line.IndexOf(':'), gt = line.IndexOf('>'); if (c < 0 || gt < 0) return;
            // APRS messages go only to the linked station they're addressed to (it shows and acks them); others ride along as map data.
            if (line.Substring(c + 1).StartsWith(":"))
            {
                string info = line.Substring(c + 1); if (info.Length < 11) return;
                string to = info.Substring(1, 9).Trim().ToUpperInvariant(); if (!LinkedCalls().Contains(to)) return;
                Originate("is", "msgs", line, null, "im:" + MyId + ":" + Jobs.Now().ToString("x") + ":" + Interlocked.Increment(ref seqN).ToString("x"));
                return;
            }
            Originate("is", "map", line, null, IsKey(line));
        }

        // ---- The Control Station: any CommsUnit can claim it while nobody holds it; after that it changes hands only by a request
        // and a confirmed release. A backup is elected automatically and takes over if the Control Station can't be reached for
        // 2 minutes (then a new backup is elected). Every claim carries a term: a takeover or handoff starts a new term, so a
        // the Control Station that comes back after a takeover sees the newer term and steps aside instead of taking it back.
        static volatile bool iAmNc, iAmBk;
        // the Control Station is remembered across a restart (a newer claim elsewhere still wins).
        static void SaveNc() { Settings.Set("ncHeld", iAmNc ? ncTerm + "|" + ncSince : ""); }
        public static void RestoreNc() { var v = Settings.Get("ncHeld") ?? ""; var p = v.Split('|'); long t, si; if (p.Length == 2 && long.TryParse(p[0], out t) && long.TryParse(p[1], out si)) { iAmNc = true; ncTerm = t; ncSince = si; NcId = MyId; } }
        static long ncSince, ncTerm; static volatile string pendingReq, myReqTo;
        public static volatile string NcId, BkId;
        static readonly object ncGate = new object();
        public static bool IsNc { get { return on && iAmNc; } }
        static bool Fresh(Dictionary<string, object> st, long ms) { return Jobs.Now() - L(st, "heard") < ms; }
        static void NcNotice(string state, Dictionary<string, object> more)
        {
            var ev = new Dictionary<string, object> { { "type", "nc" }, { "state", state } }; if (more != null) foreach (var kv in more) ev[kv.Key] = kv.Value;
            Events.Publish(ev);
        }
        static long MaxTerm() { long m = ncTerm; lock (stations) foreach (var st in stations.Values) m = Math.Max(m, L(st, "ncTerm")); return m; }
        static void ElectNc()
        {
            if (!on) return;
            lock (ncGate)
            {
                long now = Jobs.Now(); if (Mono.Ms - onSince < 45000) return;      // let every station's status arrive first
                var g = Graph(); var reach = Bfs(g, MyId);
                List<Dictionary<string, object>> all; lock (stations) all = stations.Values.ToList();
                // who is the Control Station: the newest term, then the earliest claim, then station ID
                var claims = all.Where(st => J(st, "nc") == "True" && Fresh(st, 120000) && reach.ContainsKey(J(st, "id")))
                    .Select(st => new { Id = J(st, "id"), Term = L(st, "ncTerm"), Since = L(st, "ncSince") }).ToList();
                if (iAmNc) claims.Add(new { Id = MyId, Term = ncTerm, Since = ncSince });
                var best = claims.OrderByDescending(c => c.Term).ThenBy(c => c.Since).ThenBy(c => c.Id, StringComparer.Ordinal).FirstOrDefault();
                if (iAmNc && best != null && best.Id != MyId)
                {
                    iAmNc = false; pendingReq = null; SaveNc();
                    bool took = best.Term > ncTerm;
                    Log.Write("Links: " + NameOf(best.Id) + " is the Control Station" + (took ? " (it took over while this station couldn't be reached)" : ""));
                    NcNotice(took ? "takenOver" : "yielded", new Dictionary<string, object> { { "by", NameOf(best.Id) } });
                    ThreadPool.QueueUserWorkItem(_ => SendStatus());
                }
                string oldNc = NcId; NcId = best != null ? best.Id : null;
                // the backup takes over when the Control Station has been out of reach for 2 minutes
                if (NcId == null && iAmBk)
                {
                    var gone = all.Where(st => J(st, "nc") == "True" && L(st, "ncTerm") >= MaxTerm() && !Fresh(st, 120000)).OrderByDescending(st => L(st, "heard")).FirstOrDefault();
                    if (gone != null)   // only when the Control Station went quiet; not when it handed off or stepped down
                    {
                        string was = J(gone, "name") ?? "Control Station"; Settings.Set("ncObjCall", J(gone, "objCall") ?? "");   // keep its callsign choice
                        iAmBk = false; iAmNc = true; ncTerm = MaxTerm() + 1; ncSince = now; NcId = MyId; SaveNc();
                        Log.Write("Links: took over as the Control Station from " + was + " (not reachable for 2 minutes)");
                        NcNotice("tookOver", new Dictionary<string, object> { { "from", was } });
                        ThreadPool.QueueUserWorkItem(_ => SendStatus());
                    }
                }
                if (NcId != oldNc) { Changed(); if (NcId != null) ThreadPool.QueueUserWorkItem(_ => ResendPending()); }
                // the backup: elected while there's a Control Station; it stays until it goes away or declines
                if (NcId == null) { BkId = iAmBk ? MyId : null; return; }
                Func<string, int> hopSum = id => Bfs(g, id).Values.Sum();
                var cands = new List<Tuple<string, int, double, bool>>();   // id, hop sum, latency (or big), claims
                if (NcId != MyId && Settings.Get("bkDecline") != "true" && !Program.Unattended) cands.Add(Tuple.Create(MyId, hopSum(MyId), latency >= 0 ? latency : 1e9, iAmBk));
                foreach (var st in all)
                {
                    string id = J(st, "id"); if (id == null || L(st, "signedOff") > 0 || id == NcId || !reach.ContainsKey(id) || !Fresh(st, 90000) || J(st, "bkDecline") == "True") continue;
                    object lo; double lt = st.TryGetValue("latency", out lo) && lo != null ? Convert.ToDouble(lo, System.Globalization.CultureInfo.InvariantCulture) : 1e9;
                    cands.Add(Tuple.Create(id, hopSum(id), lt, J(st, "bk") == "True"));
                }
                var ranked = cands.OrderBy(c => c.Item2).ThenBy(c => c.Item3 >= 1e9 ? 1 : 0).ThenBy(c => c.Item3).ThenBy(c => c.Item1, StringComparer.Ordinal).ToList();
                var bclaim = ranked.FirstOrDefault(c => c.Item4);
                string bk = bclaim != null ? bclaim.Item1 : ranked.Count > 0 ? ranked[0].Item1 : null;
                if (bk == MyId && !iAmBk) { iAmBk = true; Log.Write("Links: this station is now the Backup Control Station"); NcNotice("backup", null); ThreadPool.QueueUserWorkItem(_ => SendStatus()); }
                else if (bk != MyId && iAmBk) { iAmBk = false; ThreadPool.QueueUserWorkItem(_ => SendStatus()); }
                if (BkId != bk) { BkId = bk; Changed(); }
            }
        }
        // ---- The Control Station actions (from this station's operator)
        public static void NcAction(string act, string note)
        {
            if (!on) throw new Exception("Turn on linking first (Configuration, Radios and feeds).");
            lock (ncGate)
            {
                switch (act)
                {
                    case "become":
                        if (NcId != null && NcId != MyId) throw new Exception(NameOf(NcId) + " is the Control Station. Use Request Control Station.");
                        iAmNc = true; iAmBk = false; ncTerm = MaxTerm() + 1; ncSince = Jobs.Now(); NcId = MyId; SaveNc();
                        Log.Write("Links: this station is now the Control Station");
                        NcNotice("became", null); break;
                    case "request":
                        if (NcId == null || NcId == MyId) throw new Exception("Nobody else is the Control Station.");
                        myReqTo = NcId;
                        Originate("nc", "status", null, new Dictionary<string, object> { { "op", "req" }, { "to", NcId }, { "name", MyName } }, null);
                        NcNotice("requested", new Dictionary<string, object> { { "to", NameOf(NcId) } }); break;
                    case "release":
                        if (!iAmNc) throw new Exception("This station isn't the Control Station.");
                        if (pendingReq == null) throw new Exception("No station has asked to be the Control Station.");
                        string to = pendingReq; pendingReq = null; iAmNc = false; NcId = to; SaveNc();
                        Originate("nc", "status", null, new Dictionary<string, object> { { "op", "give" }, { "to", to }, { "term", ncTerm + 1 }, { "call", Settings.Get("ncObjCall") ?? "" } }, null);
                        Log.Write("Links: handed the Control Station to " + NameOf(to));
                        NcNotice("released", new Dictionary<string, object> { { "to", NameOf(to) } }); break;
                    case "give":   // 3.78.0: to a station picked here, at a change of operators
                        if (!iAmNc) throw new Exception("This station isn't the Control Station."); if (!LiveStations().Any(x => J(x, "id") == note)) throw new Exception("That station can't be reached now.");
                        pendingReq = note; NcAction("release", null); return;
                    case "keep":
                        if (!iAmNc || pendingReq == null) return;
                        Originate("nc", "status", null, new Dictionary<string, object> { { "op", "deny" }, { "to", pendingReq }, { "name", MyName } }, null);
                        pendingReq = null; break;
                    case "stepDown":
                        if (!iAmNc) return; iAmNc = false; NcId = null; pendingReq = null; SaveNc();
                        Log.Write("Links: this station stopped being the Control Station"); NcNotice("steppedDown", null); break;
                    case "bkDecline": Settings.Set("bkDecline", note == "true" ? "true" : "false"); if (note == "true" && iAmBk) iAmBk = false; break;
                    default: throw new Exception("Unknown Control Station action.");
                }
            }
            SendStatus(); Changed(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1200); ElectNc(); Changed(); });
        }
        static void OnNc(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            switch (J(d, "op"))
            {
                case "req":
                    if (!iAmNc) return; pendingReq = origin; NcNotice("request", new Dictionary<string, object> { { "from", J(d, "name") ?? NameOf(origin) } }); Changed();
                    if (Program.Unattended) { Log.Write("Unattended station: " + NameOf(origin) + " asked to be the Control Station; handing it over"); ThreadPool.QueueUserWorkItem(_ => { try { NcAction("release", null); } catch (Exception ex) { Log.Write("Unattended station: " + ex.Message); } }); }
                    return;
                case "give":
                    lock (ncGate) { iAmNc = true; iAmBk = false; ncTerm = Math.Max(MaxTerm(), L(d, "term")); ncSince = Jobs.Now(); NcId = MyId; myReqTo = null; SaveNc(); Settings.Set("ncObjCall", J(d, "call") ?? ""); }   // the callsign carries over
                    Log.Write("Links: The Control Station handed to this station by " + NameOf(origin));
                    NcNotice("given", new Dictionary<string, object> { { "from", NameOf(origin) } }); SendStatus(); Changed(); return;
                case "deny": myReqTo = null; NcNotice("denied", new Dictionary<string, object> { { "by", J(d, "name") ?? NameOf(origin) } }); return;
            }
        }
        // The callsign objects go out under: The Control Station's choice, else this station's own choice, else the object's own.
        public static string ObjectCall()
        {
            string nc = null;
            if (NcId == MyId && iAmNc) nc = Settings.Get("ncObjCall");
            else if (NcId != null) { Dictionary<string, object> st; lock (stations) stations.TryGetValue(NcId, out st); if (st != null) nc = J(st, "objCall"); }
            if (!string.IsNullOrEmpty(nc)) return nc.ToUpperInvariant();
            var own = Settings.Get("objCall"); return string.IsNullOrEmpty(own) ? null : own.ToUpperInvariant();
        }
        static string ObjectCallSource() { string nc = null; if (NcId == MyId && iAmNc) nc = Settings.Get("ncObjCall"); else if (NcId != null) { Dictionary<string, object> st; lock (stations) stations.TryGetValue(NcId, out st); if (st != null) nc = J(st, "objCall"); } return !string.IsNullOrEmpty(nc) ? "nc" : !string.IsNullOrEmpty(Settings.Get("objCall")) ? "own" : ""; }
        public static void SetObjectCall(string which, string call)
        {
            call = (call ?? "").Trim().ToUpperInvariant();
            if (call.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(call, @"^[A-Z0-9]{1,6}(-\d{1,2})?$")) throw new Exception("That doesn't look like a callsign (for example KC7Z or KC7Z-3).");
            if (call.Length > 0 && !License.LooksAmateur(call)) throw new Exception(call + " isn't an amateur callsign.");
            if (which == "nc") { if (!iAmNc) throw new Exception("Only the Control Station sets the callsign for every station."); Settings.Set("ncObjCall", call); }
            else Settings.Set("objCall", call);
            SendStatus(); Changed();
            if (which == "nc") Events.Publish(new Dictionary<string, object> { { "type", "nc" }, { "state", "call" }, { "call", call } });
        }

        // ---- objects through the Control Station (3.3). While there's a Control Station, an object made at another station goes to it
        // as a request. The Control Station decides per station: publish automatically, or wait for its approval (a pop-up on its
        // map with Approve and Deny; a denial goes back with a note for correction). The Control Station publishes by its own
        // settings: by radio, to APRS-IS (through the services host), both, or only on the shared map; and which station
        // transmits it on the air. The published object is the official version on every map.
        static readonly object objGate = new object(); static List<Dictionary<string, object>> objReqs;
        static string ObjReqPath { get { return Path.Combine(Program.AppDataDir, "object-requests.json"); } }
        static List<Dictionary<string, object>> Reqs()
        {
            lock (objGate)
            {
                if (objReqs != null) return objReqs; objReqs = new List<Dictionary<string, object>>();
                try { if (File.Exists(ObjReqPath)) { var arr = Program.Json.DeserializeObject(File.ReadAllText(ObjReqPath)) as System.Collections.IEnumerable; if (arr != null) foreach (var x in arr) { var d = x as Dictionary<string, object>; if (d != null) objReqs.Add(d); } } } catch (Exception qx) { Noticed.Note(qx); }
                return objReqs;
            }
        }
        static void SaveReqs() { lock (objGate) { try { var now = Jobs.Now(); objReqs.RemoveAll(x => now - L(x, "ts") > 7 * 86400000L); File.WriteAllText(ObjReqPath, Program.Json.Serialize(objReqs)); } catch (Exception qx) { Noticed.Note(qx); } } }
        static void ReqEvent() { Events.Publish(new Dictionary<string, object> { { "type", "objReq" } }); }
        public static bool CanRelayIs { get { if (!on || IsGateway) return false; string gw = GatewayId; return !string.IsNullOrEmpty(gw) && gw != MyId && Hops().ContainsKey(gw); } }
        public static bool ObjectsGoToNc { get { return on && NcId != null && NcId != MyId && !IsNc; } }
        public static bool NcPublishes { get { bool linked; lock (gate) linked = peers.Values.Any(x => x.Sess != null); return IsNc && linked; } }
        public static Dictionary<string, object> PubOf(Dictionary<string, object> o) { double la = Convert.ToDouble(o["lat"], System.Globalization.CultureInfo.InvariantCulture), lo = Convert.ToDouble(o["lon"], System.Globalization.CultureInfo.InvariantCulture); if (Math.Abs(la) > 90 || Math.Abs(lo) > 180) throw new Exception("That position isn't valid."); var d = ObjOf(o); if (S2(d, "comment").Length > 200) throw new Exception("The comment is too long."); return d; }
        static Dictionary<string, object> ObjOf(Dictionary<string, object> o)
        {
            var keys = new[] { "name", "oldName", "lat", "lon", "sym", "comment", "path", "every", "via", "until" }; var d = new Dictionary<string, object>();
            foreach (var k in keys) if (o.ContainsKey(k)) d[k] = o[k];
            string n = (J(d, "name") ?? "").Trim(); if (n.Length == 0 || n.Length > 9) throw new Exception("Give the object a name of 1 to 9 letters, numbers or symbols.");
            d["name"] = n; return d;
        }
        // From this station's object window, while another station is the Control Station.
        static int reqNo;
        public static Dictionary<string, object> RequestObject(Dictionary<string, object> o, bool kill)
        {
            var obj = ObjOf(o); string id = MyId + ":r" + Jobs.Now().ToString("x") + "." + Interlocked.Increment(ref reqNo).ToString("x");
            var req = new Dictionary<string, object> { { "id", id }, { "dir", "out" }, { "name", J(obj, "name") }, { "obj", obj }, { "kill", kill }, { "state", "pending" }, { "ts", Jobs.Now() }, { "to", NcId }, { "toName", NameOf(NcId) } };
            lock (objGate) { Reqs().RemoveAll(x => J(x, "dir") == "out" && J(x, "name") == J(obj, "name") && J(x, "state") == "pending"); Reqs().Add(req); } SaveReqs();
            Originate("objReq", "status", null, new Dictionary<string, object> { { "to", NcId }, { "id", id }, { "obj", obj }, { "kill", kill }, { "name", MyName } }, "q:");
            ReqEvent(); return req;
        }
        public static void CancelRequest(string id)
        {
            Dictionary<string, object> r; lock (objGate) r = Reqs().FirstOrDefault(x => J(x, "id") == id && J(x, "dir") == "out"); if (r == null) return;
            r["state"] = "cancelled"; SaveReqs();
            Originate("objResp", "status", null, new Dictionary<string, object> { { "to", J(r, "to") }, { "id", id }, { "state", "cancelled" } }, "r:");
            ReqEvent();
        }
        static void ResendPending()
        {
            List<Dictionary<string, object>> l; lock (objGate) l = Reqs().Where(x => J(x, "dir") == "out" && J(x, "state") == "pending").ToList();
            foreach (var r in l)
            {
                if (IsNc) { r["state"] = "approved"; Publish(r["obj"] as Dictionary<string, object>, MyId, J(r, "kill") == "True"); continue; }   // this station is the Control Station now
                r["to"] = NcId; r["toName"] = NameOf(NcId);
                Originate("objReq", "status", null, new Dictionary<string, object> { { "to", NcId }, { "id", J(r, "id") }, { "obj", r["obj"] }, { "kill", J(r, "kill") == "True" }, { "name", MyName } }, "q:");
            }
            if (l.Count > 0) { SaveReqs(); ReqEvent(); }
        }
        static string Policy(string station) { try { var d = Program.Json.DeserializeObject(Settings.Get("ncObjPolicy") ?? "{}") as Dictionary<string, object>; object v; return d != null && d.TryGetValue(station, out v) && Convert.ToString(v) == "auto" ? "auto" : "approve"; } catch { return "approve"; } }
        public static void SetPolicy(string station, string p)
        {
            Dictionary<string, object> d; try { d = Program.Json.DeserializeObject(Settings.Get("ncObjPolicy") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>(); } catch { d = new Dictionary<string, object>(); }
            d[station] = p == "auto" ? "auto" : "approve"; Settings.Set("ncObjPolicy", Program.Json.Serialize(d)); Changed();
        }
        static void OnObjReq(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId || !IsNc) return;
            string id = J(d, "id");
            Dictionary<string, object> rec;
            lock (objGate)
            {
                if (Reqs().Any(x => J(x, "id") == id && J(x, "dir") == "in")) return;
                rec = new Dictionary<string, object> { { "id", id }, { "dir", "in" }, { "from", origin }, { "fromName", J(d, "name") ?? NameOf(origin) }, { "obj", d["obj"] }, { "kill", J(d, "kill") == "True" }, { "name", J(d["obj"] as Dictionary<string, object>, "name") }, { "state", "pending" }, { "ts", Jobs.Now() } };
                Reqs().RemoveAll(x => J(x, "dir") == "in" && J(x, "from") == origin && J(x, "name") == J(rec, "name") && J(x, "state") == "pending");
                Reqs().Add(rec);
            }
            SaveReqs();
            if (Policy(origin) == "auto") { Decide(id, true, null, true); return; }
            Log.Write("Objects: " + J(rec, "fromName") + " asks to " + (J(rec, "kill") == "True" ? "remove " : "publish ") + J(rec, "name"));
            Events.Publish(new Dictionary<string, object> { { "type", "objReq" }, { "new", true }, { "from", J(rec, "fromName") }, { "name", J(rec, "name") } });
        }
        public static void Decide(string id, bool approve, string note, bool auto)
        {
            if (!IsNc) throw new Exception("Only the Control Station approves objects.");
            Dictionary<string, object> r; lock (objGate) r = Reqs().FirstOrDefault(x => J(x, "id") == id && J(x, "dir") == "in"); if (r == null) throw new Exception("That request is gone.");
            if (J(r, "state") != "pending") return;
            r["state"] = approve ? "approved" : "denied"; r["note"] = note ?? ""; r["auto"] = auto; SaveReqs();
            if (approve) Publish(r["obj"] as Dictionary<string, object>, J(r, "from"), J(r, "kill") == "True");
            Originate("objResp", "status", null, new Dictionary<string, object> { { "to", J(r, "from") }, { "id", id }, { "state", approve ? "approved" : "denied" }, { "note", note ?? "" }, { "auto", auto }, { "by", MyName } }, "r:");
            Log.Write("Objects: " + (approve ? (auto ? "published automatically " : "approved ") : "denied ") + J(r, "name") + " from " + J(r, "fromName") + (string.IsNullOrEmpty(note) ? "" : " (" + note + ")"));
            ReqEvent();
        }
        static void OnObjResp(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string id = J(d, "id"), st = J(d, "state");
            Dictionary<string, object> r;
            lock (objGate) r = Reqs().FirstOrDefault(x => J(x, "id") == id && J(x, "dir") == (st == "cancelled" ? "in" : "out"));
            if (r == null || J(r, "state") == st) return;
            if (J(r, "state") != "pending") return;   // decided already
            r["state"] = st; r["note"] = J(d, "note") ?? ""; r["auto"] = J(d, "auto") == "True"; SaveReqs();
            if (st != "cancelled") Events.Publish(new Dictionary<string, object> { { "type", "objReq" }, { "decided", st }, { "name", J(r, "name") }, { "note", J(d, "note") ?? "" }, { "by", J(d, "by") ?? "" }, { "auto", J(d, "auto") == "True" } });
            else ReqEvent();
        }
        // the Control Station publishes: decides how it goes out and which station transmits it, and tells every station.
        // 3.77.0: with no Control Station, somebody who can't transmit (Support, or no callsign on this computer) still puts
        // objects on every map. A station with an APRS radio sends them under its own callsign.
        public static bool OpenObjects { get { return on && !ObjectsGoToNc && !IsNc && AnyReach && (Operator.Deny() != null || string.IsNullOrEmpty(Station.Call())); } }
        public static Dictionary<string, object> Official(string name) { lock (store) return store.Values.Where(x => J(x, "k") == "objPub").Select(x => x.ContainsKey("d") ? x["d"] as Dictionary<string, object> : null).FirstOrDefault(x => x != null && J(x, "name") == name && J(x, "kill") != "True" && !Over(x)); }
        // 3.88.0: an object can have an end ("until"). Past it, every station counts it as removed.
        public static bool Over(Dictionary<string, object> p) { long u = L(p, "until"); return u > 0 && u < Jobs.Now(); }
        public static bool EndPub(string name)
        {
            Dictionary<string, object> p; lock (store) p = store.Values.Where(x => J(x, "k") == "objPub").Select(x => x.ContainsKey("d") ? x["d"] as Dictionary<string, object> : null).FirstOrDefault(x => x != null && J(x, "name") == name && J(x, "kill") != "True");
            if (p == null) return false; var n = new Dictionary<string, object>(p); n["kill"] = true; n["pts"] = Jobs.Now(); Originate("objPub", "status", null, n, "p:" + name); ApplyPub(n); return true;
        }
        // An object whose sender went away, or that nobody could send, is taken on by the first station with an APRS radio.
        static long adoptAt;
        static void Adopt()
        {
            if (!on || !AprsNet.Here || !AprsNet.Shared || string.IsNullOrEmpty(Station.Call()) || Mono.Ms - onSince < 60000 || Mono.Ms - adoptAt < 20000) return; adoptAt = Mono.Ms;
            var live = LiveStations(); if (live.Any(st => string.CompareOrdinal(J(st, "id"), MyId) < 0 && st.ContainsKey("one") && S2(st["one"] as Dictionary<string, object>, "radio") == "True")) return;
            List<Dictionary<string, object>> l; lock (store) l = store.Values.Where(x => J(x, "k") == "objPub").Select(x => x.ContainsKey("d") ? x["d"] as Dictionary<string, object> : null).Where(x => x != null && J(x, "kill") != "True" && !Over(x) && (J(x, "pubVia") == "rf" || J(x, "pubVia") == "both")).ToList();
            foreach (var p in l)
            {
                string tx = J(p, "tx") ?? ""; if (tx == MyId || live.Any(st => J(st, "id") == tx)) continue; Dictionary<string, object> was; lock (stations) stations.TryGetValue(tx, out was); if (was != null && L(was, "signedOff") == 0 && Fresh(was, 300000)) continue;
                var n = new Dictionary<string, object>(p); n["tx"] = MyId; n["pts"] = Jobs.Now(); Log.Write("Objects: this station sends " + J(p, "name") + " now" + (tx.Length > 0 ? ", since " + NameOf(tx) + " can't be reached" : "")); Originate("objPub", "status", null, n, "p:" + J(p, "name")); ApplyPub(n);
            }
        }
        public static void Publish(Dictionary<string, object> obj, string requester, bool kill)
        {
            string via = Settings.Get("ncPubVia") ?? "rf", txRule = Settings.Get("ncPubTx") ?? "nearest"; bool open = !IsNc; if (open) { txRule = "nearest"; via = J(obj, "via"); if (via != "is" && via != "both") via = "rf"; }   // those two are the Control Station's settings
            string name = J(obj, "name"), tx = AprsNet.Here && !string.IsNullOrEmpty(Station.Call()) ? MyId : "";
            if (txRule == "requester" && !string.IsNullOrEmpty(requester)) tx = requester;
            else if (txRule == "nearest")
            {
                double la = Convert.ToDouble(obj["lat"], System.Globalization.CultureInfo.InvariantCulture), lo = Convert.ToDouble(obj["lon"], System.Globalization.CultureInfo.InvariantCulture);
                Func<double, double, double> dist = (a, b) => { double dx = (b - lo) * Math.Cos(la * Math.PI / 180), dy = a - la; return dx * dx + dy * dy; };
                double best = double.MaxValue; var mp = Station.Pos();
                if (mp != null && (open ? tx.Length > 0 : Jobs.TncRunning)) { best = dist(Convert.ToDouble(mp["lat"]), Convert.ToDouble(mp["lon"])); tx = MyId; }
                lock (stations) foreach (var st in stations.Values)
                {
                    if (!Fresh(st, 120000) || J(st, "tnc") != "True" || st["lat"] == null || (open && (!st.ContainsKey("one") || S2(st["one"] as Dictionary<string, object>, "radio") != "True"))) continue;
                    double dd = dist(Convert.ToDouble(st["lat"], System.Globalization.CultureInfo.InvariantCulture), Convert.ToDouble(st["lon"], System.Globalization.CultureInfo.InvariantCulture));
                    if (dd < best) { best = dd; tx = J(st, "id"); }
                }
            }
            if (tx == "") tx = LiveStations().Where(st => st.ContainsKey("one") && S2(st["one"] as Dictionary<string, object>, "radio") == "True").Select(st => J(st, "id")).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault() ?? "";   // its place isn't known, but it has a radio
            var pub = new Dictionary<string, object>(obj); pub["kill"] = kill; pub["open"] = !IsNc; pub["pubVia"] = via; pub["tx"] = tx; pub["host"] = GatewayId ?? ""; pub["by"] = MyName; pub["requester"] = requester ?? MyId; pub["pts"] = Jobs.Now();
            Originate("objPub", "status", null, pub, "p:" + name);
            ApplyPub(pub);
        }
        // Every station: show the official object, and transmit it if this station's part of publishing it.
        static readonly object pubGate = new object();
        static void ApplyPub(Dictionary<string, object> p)
        {
            lock (pubGate)
            {
                string name = J(p, "name"), via = J(p, "pubVia") ?? "rf"; bool kill = J(p, "kill") == "True" || Over(p);
                bool rf = (via == "rf" || via == "both") && J(p, "tx") == MyId, isx = (via == "is" || via == "both") && J(p, "host") == MyId;
                if (!string.IsNullOrEmpty(J(p, "oldName")) && J(p, "oldName") != name) ObjectBeacons.Forget(J(p, "oldName"));
                var mine = ObjectBeacons.List().FirstOrDefault(x => S2(x, "name") == name && S2(x, "nc") == "1");
                if (kill) { if (mine != null) ObjectBeacons.Delete(name); }
                else if (rf || isx)
                {
                    var rec = new Dictionary<string, object> { { "name", name }, { "oldName", name }, { "lat", p["lat"] }, { "lon", p["lon"] }, { "sym", J(p, "sym") ?? "/r" }, { "comment", J(p, "comment") ?? "" },
                        { "path", J(p, "path") ?? "WIDE2-1" }, { "every", p.ContainsKey("every") ? p["every"] : 10 }, { "via", rf && isx ? "both" : rf ? "rf" : "is" }, { "from", Station.Call() ?? "" }, { "nc", "1" } }; if (L(p, "until") > 0) rec["until"] = L(p, "until");
                    try { ObjectBeacons.Save(rec); } catch (Exception ex) { Log.Write("Objects: couldn't send " + name + " for the Control Station: " + ex.Message); }
                }
                else if (mine != null) ObjectBeacons.Forget(name);                // another station sends it now
                Events.Publish(new Dictionary<string, object> { { "type", "objPub" }, { "pub", p } });
            }
        }
        public static string S2(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }
        public static Dictionary<string, object> ObjState()
        {
            List<Dictionary<string, object>> l; lock (objGate) l = Reqs().ToList();
            List<Dictionary<string, object>> pubs; lock (store) pubs = store.Values.Where(x => J(x, "k") == "objPub").Select(x => x.ContainsKey("d") ? x["d"] as Dictionary<string, object> : null).Where(x => x != null && (J(x, "kill") == "True" || !Over(x))).ToList();
            var pol = new Dictionary<string, object>(); lock (stations) foreach (var st in stations.Values) pol[J(st, "id")] = Policy(J(st, "id"));
            return new Dictionary<string, object> { { "reqs", l }, { "official", pubs }, { "policy", pol }, { "pubVia", Settings.Get("ncPubVia") ?? "rf" }, { "pubTx", Settings.Get("ncPubTx") ?? "nearest" },
                { "toNc", ObjectsGoToNc }, { "ncName", NcId == null ? null : NameOf(NcId) }, { "isNc", IsNc } };
        }

        // ---- operator chat between linked CommsUnits: to one station or to everyone, with receipts, kept 7 days
        static readonly object chatGate = new object(); static List<Dictionary<string, object>> chat;
        static string ChatPath { get { return Path.Combine(Program.AppDataDir, "chat-log.json"); } }
        static List<Dictionary<string, object>> Chat()
        {
            lock (chatGate)
            {
                if (chat != null) return chat;
                chat = new List<Dictionary<string, object>>();
                try { if (File.Exists(ChatPath)) { var arr = Program.Json.DeserializeObject(File.ReadAllText(ChatPath)) as System.Collections.IEnumerable; if (arr != null) foreach (var x in arr) { var d = x as Dictionary<string, object>; if (d != null) chat.Add(d); } } }
                catch (Exception ex) { Log.Write("Chat: couldn't read the log: " + ex.Message); }
                return chat;
            }
        }
        // 3.84.0: kept 7 days, as the guide says (before, the last 3,000 whatever their age)
        const long ChatKeep = 7 * 86400000L;
        static void SaveChat() { lock (chatGate) { try { long old = Jobs.Now() - ChatKeep; chat.RemoveAll(x => L(x, "ts") < old); while (chat.Count > 3000) chat.RemoveAt(0); File.WriteAllText(ChatPath, Program.Json.Serialize(chat)); } catch (Exception ex) { Log.Write("Chat: couldn't save the log: " + ex.Message); } } }
        public static List<Dictionary<string, object>> ChatLog() { lock (chatGate) { long old = Jobs.Now() - ChatKeep; if (Chat().Any(x => L(x, "ts") < old)) SaveChat(); return Chat().Where(x => J(x, "del") != "True").ToList(); } }
        // A deleted message leaves its ID, without the text, so a linked station that catches this one up doesn't bring it back.
        static void Gone(string id, long ts)
        {
            lock (chatGate) { var c = Chat(); int i = c.FindIndex(x => J(x, "id") == id); var d = new Dictionary<string, object> { { "id", id }, { "ts", i >= 0 ? L(c[i], "ts") : ts }, { "del", true } }; if (i >= 0) c[i] = d; else c.Add(d); }
            lock (store) if (store.Remove("c:" + id)) storeDirty = true;
        }
        // One message, or a whole conversation ("thread": a station's ID, or "*" for everyone). Your own single message is deleted at every
        // linked station; anything else only here.
        public static void DeleteChat(string id, string thread)
        {
            List<Dictionary<string, object>> l; lock (chatGate) l = Chat().Where(x => J(x, "del") != "True" && (!string.IsNullOrEmpty(id) ? J(x, "id") == id : (J(x, "dir") == "out" || J(x, "to") == "*" || IsGroup(J(x, "to")) ? J(x, "to") : J(x, "from")) == thread)).ToList();
            if (l.Count == 0) return; foreach (var e in l) Gone(J(e, "id"), L(e, "ts")); SaveChat(); Log.Write("CommsUnit chat: deleted " + l.Count + " message" + (l.Count == 1 ? "" : "s"));
            if (!string.IsNullOrEmpty(id) && J(l[0], "dir") == "out") Originate("chatDel", "chat", null, new Dictionary<string, object> { { "mid", id } }, "cd:" + id);
            Events.Publish(new Dictionary<string, object> { { "type", "chatGone" }, { "ids", l.Select(x => J(x, "id")).ToList() } });
        }
        static void OnChatDel(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; string id = J(d, "mid"); if (id == null || !id.StartsWith(origin + ":")) return;   // only the station that wrote it
            Gone(id, L(msg, "ts")); SaveChat(); Events.Publish(new Dictionary<string, object> { { "type", "chatGone" }, { "ids", new List<string> { id } } });
        }
        // ---- objects to APRS-IS through the services host, for a station that can't reach APRS-IS itself.
        // Returns null when handed to the host, else why not (the caller then reports its own error).
        public static string RelayIs(string src, string info, string what)
        {
            if (!on) return "linking is off";
            string gw = GatewayId; if (string.IsNullOrEmpty(gw) || gw == MyId) return "no services host";
            if (!Hops().ContainsKey(gw)) return "the services host can't be reached";
            string sb = License.Base(src), pass = sb == License.Base(Station.Call() ?? "") ? AprsIs.Pass : AlsoIs.Matches(src) ? AlsoIs.Pass : "";
            Originate("isRel", "chat", null, new Dictionary<string, object> { { "to", gw }, { "src", src }, { "info", info }, { "what", what }, { "pass", pass }, { "fn", MyName } }, null);
            Log.Write("APRS-IS: " + what + " handed to the services host (" + NameOf(gw) + ") to send");
            return null;
        }
        static void OnIsRel(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string what = J(d, "what") ?? "object", fn = J(d, "fn") ?? NameOf(origin);
            string err = !IsGateway ? "this station isn't the services host any more" : IsRelay.Send(J(d, "src"), J(d, "info"), what, J(d, "pass"), fn);
            if (err != null) Log.Write("APRS-IS: couldn't send " + what + " for " + fn + ": " + err);
            else lock (actGate) actRelayed++;
            HostResult(err);
            Originate("isRelAck", "chat", null, new Dictionary<string, object> { { "to", origin }, { "what", what }, { "err", err ?? "" }, { "host", MyName } }, null);
        }
        // ---- Internet data for linked stations without internet (3.8): map tiles, radar, lightning and warnings are
        // fetched by the services host and passed back over the links. Only these services, never arbitrary addresses.
        [ThreadStatic] public static bool NetRelayed;
        class NetWait { public readonly ManualResetEventSlim Ev = new ManualResetEventSlim(false); public byte[] Data; public string Err; }
        static readonly Dictionary<string, NetWait> netWaits = new Dictionary<string, NetWait>();
        static readonly SemaphoreSlim netAsk = new SemaphoreSlim(8), netServe = new SemaphoreSlim(6);
        public static DateTime NetRelayOkAt = DateTime.MinValue; public static string NetRelayHost = ""; public static int NetRelayCount; public static long NetRelayBytes; public static string NetRelayErr = "";
        public static bool CanRelayNet { get { string gw = GatewayId; return on && !string.IsNullOrEmpty(gw) && gw != MyId && Hops().ContainsKey(gw); } }
        public static bool NetViaHost { get { return (Mono.Utc - NetRelayOkAt).TotalMinutes < 3; } }
        static bool NetAllowed(string url)
        {
            Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http")) return false;
            var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tile.openstreetmap.org", "mesonet.agron.iastate.edu", "nowcoast.noaa.gov", "mrms.ncep.noaa.gov", "mapservices.weather.noaa.gov", "api.weather.gov", "earthquake.usgs.gov", "nominatim.openstreetmap.org" };
            foreach (var k in new[] { "wxRadarBase", "wxNwsBase", "wxLtgBase", "wxTypeBase", "wxSnowBase", "eqBase", "tileBase", "nominatimBase", "netRelayAllow" }) { var v = Settings.Get(k); Uri b; if (!string.IsNullOrEmpty(v) && Uri.TryCreate(v, UriKind.Absolute, out b)) hosts.Add(b.Host); }
            return hosts.Contains(u.Host);
        }
        public static byte[] NetGet(string url, string accept)
        {
            if (!CanRelayNet) throw new Exception("no services host to fetch it");
            if (!netAsk.Wait(20000)) throw new Exception("too many requests waiting on the services host");
            string rid = Guid.NewGuid().ToString("N").Substring(0, 12), gw = GatewayId; var w = new NetWait();
            try
            {
                lock (netWaits) netWaits[rid] = w;
                Originate("netReq", "chat", null, new Dictionary<string, object> { { "to", gw }, { "rid", rid }, { "url", url }, { "accept", accept ?? "" }, { "fn", MyName } }, null);
                HostAct(true, "netReq", null, null);
                if (!w.Ev.Wait(25000)) { NetRelayErr = "the services host didn't answer"; throw new Exception(NetRelayErr); }
                if (!string.IsNullOrEmpty(w.Err)) { NetRelayErr = w.Err; throw new Exception("services host: " + w.Err); }
                bool first = !NetViaHost; NetRelayOkAt = Mono.Utc; NetRelayHost = NameOf(gw); NetRelayErr = ""; Interlocked.Increment(ref NetRelayCount); Interlocked.Add(ref NetRelayBytes, w.Data.Length);
                if (first) { Log.Write("Internet data now comes through the services host (" + NetRelayHost + ")"); Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", Net.Online }, { "viaHost", NetRelayHost }, { "ts", Jobs.Now() } }); }
                return w.Data;
            }
            finally { lock (netWaits) netWaits.Remove(rid); netAsk.Release(); }
        }
        static void OnNetReq(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string rid = J(d, "rid"), url = J(d, "url") ?? "", accept = J(d, "accept"), fn = J(d, "fn") ?? NameOf(origin);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null; byte[] data = null;
                if (!IsGateway) err = "this station isn't the services host any more";
                else if (Net.OfflineMode) err = "the services host is working offline";
                else if (!NetAllowed(url)) err = "not a service the host fetches for other stations";
                else
                {
                    if (!netServe.Wait(20000)) err = "the services host is busy";
                    else try
                    {
                        Net.Guard(); ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                        var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = Tiles.UserAgent; rq.Timeout = 15000; rq.ReadWriteTimeout = 15000;
                        rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; if (!string.IsNullOrEmpty(accept)) rq.Accept = accept;
                        using (var rs = (HttpWebResponse)rq.GetResponse()) using (var ms = new MemoryStream())
                        {
                            var src = rs.GetResponseStream(); var buf = new byte[65536]; int n;
                            while ((n = src.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > 2500000) throw new Exception("too large to pass over the links"); }
                            data = ms.ToArray();
                        }
                    }
                    catch (Exception ex) { err = ex.Message; }
                    finally { netServe.Release(); }
                }
                HostAct(false, "netReq", null, fn);
                Originate("netResp", "chat", null, new Dictionary<string, object> { { "to", origin }, { "rid", rid }, { "err", err ?? "" }, { "b", data == null ? "" : Convert.ToBase64String(data) } }, null);
            });
        }
        static void OnNetResp(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            NetWait w; lock (netWaits) netWaits.TryGetValue(J(d, "rid") ?? "", out w); if (w == null) return;
            w.Err = J(d, "err"); if (string.IsNullOrEmpty(w.Err)) { try { w.Data = Convert.FromBase64String(J(d, "b") ?? ""); } catch { w.Err = "garbled reply"; } }
            w.Ev.Set();
        }
        // ---- Signing off (3.9): an operator leaving for somewhere off the network. Roles are handed on first; the last
        // status says "signed off", so the others show that instead of a "can't be reached" warning. Pairings stay.
        public static long SignedOffAt { get { long t; return long.TryParse(Settings.Get("signedOff") ?? "", out t) ? t : 0; } }
        public static string SignOff()
        {
            if (!on) throw new Exception("Linking is already off.");
            var did = new List<string>();
            lock (ncGate)
            {
                if (iAmNc)
                {
                    string bk = BkId;
                    if (!string.IsNullOrEmpty(bk) && bk != MyId) { pendingReq = bk; did.Add("The Control Station to " + NameOf(bk)); }
                    else did.Add("The Control Station released (no backup)");
                }
            }
            if (did.Count > 0 && did[0].StartsWith("The Control Station to")) NcAction("release", null); else if (iAmNc) NcAction("stepDown", null);
            if (iAmBk) { NcAction("bkDecline", "true"); Settings.Set("bkDeclineSignoff", "true"); did.Add("backup Control Station declined"); }
            if (IsGateway) { Settings.Set("gwDeclineSignoff", GwDeclined ? "" : "true"); SetDecline(true); did.Add("services host handed on"); }
            Settings.Set("signedOff", Jobs.Now().ToString());
            SendStatus();
            Log.Write("Links: signed off from the linked network" + (did.Count > 0 ? " (" + string.Join(", ", did) + ")" : ""));
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(2500); Apply(); });
            return did.Count > 0 ? string.Join("; ", did) : "";
        }
        public static void Rejoin()
        {
            if (SignedOffAt == 0) return;
            Settings.Set("signedOff", "");
            if (Settings.Get("bkDeclineSignoff") == "true") { Settings.Set("bkDecline", "false"); Settings.Set("bkDeclineSignoff", ""); }
            if (Settings.Get("gwDeclineSignoff") == "true") { Settings.Set("gwDecline", "false"); Settings.Set("gwDeclineSignoff", ""); }
            Log.Write("Links: rejoined the linked network");
            Apply(); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1500); SendStatus(); });
        }

        // ---- Shared tags (3.9): aircraft tags, ship tags and tactical callsigns. Each station's own lists stay as they are
        // ("My tags"); their entries are shared unless a line ends with "private". The newest change to a key wins.
        static readonly object tagGate = new object(); static Dictionary<string, Dictionary<string, object>> tags;
        static string TagsPath { get { return Path.Combine(Program.AppDataDir, "shared-tags.json"); } }
        static readonly string[] TagKinds = { "ac", "sh", "tac", "shi" };   // shi (3.59.0): a ship's name and type
        static string TagSetting(string kind) { return kind == "ac" ? "acRoles" : kind == "sh" ? "shRoles" : kind == "shi" ? "shInfo" : "tactical"; }
        static Dictionary<string, Dictionary<string, object>> Tags()
        {
            if (tags != null) return tags; tags = new Dictionary<string, Dictionary<string, object>>();
            try { if (File.Exists(TagsPath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(TagsPath)) as object[]; if (a != null) foreach (var x in a.OfType<Dictionary<string, object>>()) tags[J(x, "kind") + ":" + J(x, "key")] = x; } } catch (Exception qx) { Noticed.Note(qx); }
            return tags;
        }
        static void SaveTags() { lock (tagGate) { try { File.WriteAllText(TagsPath, Program.Json.Serialize(Tags().Values.ToList())); } catch (Exception ex) { Log.Write("Shared tags: couldn't save: " + ex.Message); } } }
        static readonly System.Text.RegularExpressions.Regex privRx = new System.Text.RegularExpressions.Regex(@"[\s,]+private\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        public static string StripPrivate(string line, out bool priv) { priv = privRx.IsMatch(line ?? ""); return priv ? privRx.Replace(line, "") : line; }
        // My entries from one of my lists: key -> value (private ones left out)
        static Dictionary<string, string> MyTags(string kind, bool withPrivate)
        {
            var d = new Dictionary<string, string>();
            foreach (var raw in (Settings.Get(TagSetting(kind)) ?? "").Split('\n'))
            {
                bool priv; var l = StripPrivate(raw.Trim(), out priv).Trim(); if (l.Length == 0 || l.StartsWith("#") || (priv && !withPrivate)) continue;
                string key, val;
                if (kind == "shi") { int c = l.IndexOf(','); if (c != 9) continue; key = l.Substring(0, 9); val = l.Substring(10); }
                else if (kind == "tac") { var f = l.Split(','); key = f[0].Trim().ToUpperInvariant(); val = (f.Length > 1 ? f[1].Trim() : "") + "," + (f.Length > 2 ? f[2].Trim() : ""); if (key.Length == 0 || val.StartsWith(",") || key == "CALL" || key == "CALLSIGN") continue; }
                else if (kind == "ac") { var p = l.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 2) continue; key = p[0].ToUpperInvariant(); val = p[1].ToLowerInvariant(); }
                else { int sp = l.LastIndexOfAny(new[] { ' ', '\t', ',' }); if (sp < 1) continue; key = l.Substring(0, sp).Trim().TrimEnd(',').ToUpperInvariant(); val = Ais.NormRole(l.Substring(sp + 1)); if (val == null) continue; }
                d[key] = val;
            }
            return d;
        }
        // Publish what changed in my lists since last time (runs every 15 s, and when linking comes up).
        static readonly object tagPubGate = new object();
        static void PublishMyTags() { if (on) lock (tagPubGate) PublishMine(); }
        static void PublishMine()
        {
            var copied = Copied(); bool cch = false;
            Dictionary<string, string> pub; try { pub = (Program.Json.DeserializeObject(Settings.Get("tagPub") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>()).ToDictionary(x => x.Key, x => Convert.ToString(x.Value)); } catch { pub = new Dictionary<string, string>(); }
            bool changed = false;
            foreach (var kind in TagKinds)
            {
                var mine = MyTags(kind, false);
                foreach (var pk in copied.Keys.Where(k => k.StartsWith(kind + ":") && !mine.ContainsKey(k.Substring(kind.Length + 1))).ToList()) { copied.Remove(pk); cch = true; }   // a copy I took off: nobody else's business
                foreach (var kv in mine) { string pk = kind + ":" + kv.Key; string old; if (copied.TryGetValue(pk, out old)) { if (old == kv.Value) continue; copied.Remove(pk); cch = true; } if (!pub.TryGetValue(pk, out old) || old != kv.Value) { SendTag(kind, kv.Key, kv.Value, false, null); pub[pk] = kv.Value; changed = true; } }
                foreach (var pk in pub.Keys.Where(k => k.StartsWith(kind + ":") && !mine.ContainsKey(k.Substring(kind.Length + 1))).ToList()) { SendTag(kind, pk.Substring(kind.Length + 1), "", true, null); pub.Remove(pk); changed = true; }
            }
            if (changed) Settings.Set("tagPub", Program.Json.Serialize(pub)); if (cch) Settings.Set("tagCopied", Program.Json.Serialize(copied));
        }
        // ---- 3.82.0: "Copy to mine". A copy is this station's own: it stays when the other station changes or removes its tag. It isn't
        // shared again while it says what it said when copied, so copying never changes, or removes, anything at the others.
        static Dictionary<string, string> Copied() { try { return (Program.Json.DeserializeObject(Settings.Get("tagCopied") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>()).ToDictionary(x => x.Key, x => Convert.ToString(x.Value)); } catch { return new Dictionary<string, string>(); } }
        public static bool IsCopy(string kind, string key) { return Copied().ContainsKey(kind + ":" + (key ?? "").ToUpperInvariant()); }
        static string TagWord(string kind, string v) { v = v ?? ""; if (kind == "sh") return v == "hl" ? "highlight" : v == "wsf" ? "ferry" : v; return kind == "ac" && v == "hl" ? "highlight" : v; }
        // items: kind and key. Without replace, ones that say something else in my list are left alone and come back in "conflicts".
        public static Dictionary<string, object> CopyToMine(IEnumerable<KeyValuePair<string, string>> items, bool replace)
        {
            int n = 0, same = 0; var conflicts = new List<object>();
            lock (tagPubGate)
            {
                foreach (var it in items)
                {
                    string kind = it.Key, key = (it.Value ?? "").Trim().ToUpperInvariant(); if (!TagKinds.Contains(kind)) continue;
                    Dictionary<string, object> e; lock (tagGate) if (!Tags().TryGetValue(kind + ":" + key, out e) || J(e, "removed") == "True" || J(e, "owner") == MyId) continue;
                    string val = TagWord(kind, J(e, "value")), have; bool has = MyTags(kind, true).TryGetValue(key, out have);
                    if (has && TagWord(kind, have) == val) { same++; continue; }
                    if (has && !replace) { conflicts.Add(new Dictionary<string, object> { { "kind", kind }, { "key", key }, { "mine", have }, { "theirs", J(e, "value") } }); continue; }
                    ApplyToMine(kind, key, val, false);
                    var pub = Program.Json.DeserializeObject(Settings.Get("tagPub") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>(); pub.Remove(kind + ":" + key); Settings.Set("tagPub", Program.Json.Serialize(pub));
                    string now; if (MyTags(kind, true).TryGetValue(key, out now)) { var c = Copied(); c[kind + ":" + key] = now; Settings.Set("tagCopied", Program.Json.Serialize(c)); n++; }
                }
            }
            if (n > 0) TagsChanged();
            return new Dictionary<string, object> { { "copied", n }, { "same", same }, { "conflicts", conflicts } };
        }
        static void SendTag(string kind, string key, string val, bool removed, string owner)
        {
            Dictionary<string, object> old; lock (tagGate) Tags().TryGetValue(kind + ":" + key, out old);
            string own = owner ?? (old != null && !removed && J(old, "owner") != MyId && J(old, "removed") != "True" ? J(old, "owner") : MyId);
            var e = new Dictionary<string, object> { { "kind", kind }, { "key", key }, { "value", val ?? "" }, { "removed", removed }, { "owner", removed && old != null ? J(old, "owner") ?? MyId : own },
                { "ownerName", own == MyId ? MyName : NameOf(own) }, { "byId", MyId }, { "byName", MyName }, { "byCall", Station.Call() ?? "" }, { "ts", Jobs.Now() } };
            lock (tagGate) Tags()[kind + ":" + key] = e; SaveTags();
            Originate("tag", "chat", null, new Dictionary<string, object> { { "entry", e } }, "tg:" + kind + ":" + key);
            TagsChanged();
        }
        static void TagsChanged() { try { Adsb.Reclassify(); Ais.Renamed(); } catch (Exception qx) { Noticed.Note(qx); } Events.Publish(new Dictionary<string, object> { { "type", "tags" } }); }
        static void OnTag(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var e = d != null && d.ContainsKey("entry") ? d["entry"] as Dictionary<string, object> : null;
            if (e == null || origin == MyId) return;
            string kind = J(e, "kind"), key = J(e, "key"); if (!TagKinds.Contains(kind) || string.IsNullOrEmpty(key)) return;
            lock (tagGate) { Dictionary<string, object> old; if (Tags().TryGetValue(kind + ":" + key, out old) && L(old, "ts") >= L(e, "ts")) return; Tags()[kind + ":" + key] = e; }
            SaveTags();
            // another station changed or removed one of my shared tags: my own list follows
            if (J(e, "owner") == MyId && J(e, "byId") != MyId) ApplyToMine(kind, key, J(e, "value"), J(e, "removed") == "True");
            TagsChanged();
        }
        static void ApplyToMine(string kind, string key, string val, bool removed)
        {
            var lines = (Settings.Get(TagSetting(kind)) ?? "").Split('\n').Select(x => x.TrimEnd('\r')).ToList();
            int idx = -1;
            for (int i = 0; i < lines.Count; i++) { bool pv; var l = StripPrivate(lines[i].Trim(), out pv); string k = kind == "tac" || kind == "shi" ? l.Split(',')[0].Trim().ToUpperInvariant() : kind == "ac" ? (l.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").ToUpperInvariant() : (l.LastIndexOfAny(new[] { ' ', '\t', ',' }) > 0 ? l.Substring(0, l.LastIndexOfAny(new[] { ' ', '\t', ',' })).Trim().TrimEnd(',').ToUpperInvariant() : ""); if (k == key) { idx = i; break; } }
            string line = removed ? null : kind == "tac" || kind == "shi" ? key + "," + val : key + " " + val;
            if (idx >= 0) { if (line == null) lines.RemoveAt(idx); else lines[idx] = line; } else if (line != null) lines.Add(line);
            Settings.Set(TagSetting(kind), string.Join("\n", lines.Where(x => x.Trim().Length > 0)));
            Dictionary<string, string> pub; try { pub = (Program.Json.DeserializeObject(Settings.Get("tagPub") ?? "{}") as Dictionary<string, object> ?? new Dictionary<string, object>()).ToDictionary(x => x.Key, x => Convert.ToString(x.Value)); } catch { pub = new Dictionary<string, string>(); }
            if (removed) pub.Remove(kind + ":" + key); else pub[kind + ":" + key] = val; Settings.Set("tagPub", Program.Json.Serialize(pub));
        }
        // A change made in the Shared tags list (any station's tag).
        public static void EditShared(string kind, string key, string val, bool remove)
        {
            if (!TagKinds.Contains(kind)) throw new Exception("Which list?"); key = (key ?? "").Trim().ToUpperInvariant(); if (key.Length == 0) throw new Exception("Which tag?");
            if (!on) throw new Exception("Turn on linking first.");
            Dictionary<string, object> old; lock (tagGate) Tags().TryGetValue(kind + ":" + key, out old);
            string owner = old != null ? J(old, "owner") ?? MyId : MyId;
            SendTag(kind, key, remove ? "" : val, remove, owner);
            if (owner == MyId) ApplyToMine(kind, key, val, remove);
        }
        public static string SharedBy(string kind, string key) { lock (tagGate) { Dictionary<string, object> e; return Tags().TryGetValue(kind + ":" + key, out e) && J(e, "removed") != "True" ? J(e, "byName") : null; } }
        public static void TagsSoon() { ThreadPool.QueueUserWorkItem(_ => { try { PublishMyTags(); } catch (Exception qx) { Noticed.Note(qx); } }); }
        // What a shared entry says for a key (null when none, or removed). Used where this station has no tag of its own.
        public static string SharedTag(string kind, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            lock (tagGate) { Dictionary<string, object> e; if (Tags().TryGetValue(kind + ":" + key.ToUpperInvariant(), out e) && J(e, "removed") != "True") return J(e, "value"); }
            return null;
        }
        public static List<Dictionary<string, object>> TagList() { lock (tagGate) return Tags().Values.Where(x => J(x, "removed") != "True").Select(x => new Dictionary<string, object>(x)).ToList(); }

        // ---- The FAA registry and the Light List from the services host (3.9): a station without them, or with an older
        // copy, gets the host's over the links in the background, compressed, in pieces, picking up where it stopped.
        class Prep { public long Ts; public byte[] Gz; public string Sha, Districts; public int Chunks; public long Raw; }
        static readonly Dictionary<string, Prep> preps = new Dictionary<string, Prep>();
        const int ChunkSize = 393216;
        public static string FilePathOf(string name) { if (name == "update") return Updater.ZipPath; if (name.StartsWith("addr:")) return Addr.FileOf(name.Substring(5)); return Path.Combine(Program.AppDataDir, name == "faa" ? "faa-registry.tsv" : "lightlist.json"); }
        public static string WhatOf(string name) { if (name == "update") return "CommsUnit update"; if (name.StartsWith("addr:")) { var m = Addr.SourceMeta(name.Substring(5)); var pm = PendingAddr(name.Substring(5)); return "addresses for " + (m != null ? Convert.ToString(m["name"]) : pm != null ? Convert.ToString(pm["name"]) : name.Substring(5)); } return name == "faa" ? "FAA registry" : "Light List"; }
        static bool FileName(string n) { return n == "faa" || n == "lightlist" || n == "update" || System.Text.RegularExpressions.Regex.IsMatch(n ?? "", @"^addr:[a-z0-9-]{3,80}$"); }
        static readonly Dictionary<string, Dictionary<string, object>> addrPending = new Dictionary<string, Dictionary<string, object>>();
        static Dictionary<string, object> PendingAddr(string id) { lock (addrPending) { Dictionary<string, object> m; return addrPending.TryGetValue(id, out m) ? m : null; } }
        public static List<string> XferNames() { lock (xfers) return xfers.Keys.ToList(); }
        static long FileTs(string name) { var p = FilePathOf(name); try { return File.Exists(p) ? (long)(File.GetLastWriteTimeUtc(p) - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds : 0; } catch { return 0; } }
        static Prep Prepare(string name)
        {
            long ts = FileTs(name); if (ts == 0) return null;
            lock (preps) { Prep p; if (preps.TryGetValue(name, out p) && p.Ts == ts) return p; }
            byte[] raw = File.ReadAllBytes(FilePathOf(name)); byte[] gz;
            using (var ms = new MemoryStream()) { using (var z = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Compress, true)) z.Write(raw, 0, raw.Length); gz = ms.ToArray(); }
            string sha; using (var h = System.Security.Cryptography.SHA256.Create()) sha = Convert.ToBase64String(h.ComputeHash(gz));
            var np = new Prep { Ts = ts, Gz = gz, Sha = sha, Chunks = (gz.Length + ChunkSize - 1) / ChunkSize, Raw = raw.Length, Districts = name == "lightlist" ? LightList.SavedDistricts() : "" };
            lock (preps) preps[name] = np; return np;
        }
        public class Xfer { public string Name, From, Sha, State = ""; public long Ts, Size; public int Chunks, Next; public DateTime Done; }
        static readonly Dictionary<string, Xfer> xfers = new Dictionary<string, Xfer>();
        public static Xfer XferOf(string name) { lock (xfers) { Xfer x; return xfers.TryGetValue(name, out x) ? x : null; } }
        static readonly Dictionary<string, ManualResetEventSlim> chunkWait = new Dictionary<string, ManualResetEventSlim>(); static readonly Dictionary<string, byte[]> chunkGot = new Dictionary<string, byte[]>();
        static DateTime fileAskAt = DateTime.MinValue;
        static void AskFiles()
        {
            if (!CanRelayNet || (Mono.Utc - fileAskAt).TotalMinutes < 10) return; fileAskAt = Mono.Utc;
            foreach (var name in new[] { "faa", "lightlist" })
            {
                var x = XferOf(name); if (x != null && x.State == "copying") continue;
                Originate("fileQ", "chat", null, new Dictionary<string, object> { { "to", GatewayId }, { "name", name }, { "have", FileTs(name) }, { "districts", name == "lightlist" ? LightList.WantDistricts() : "" } }, null);
            }
            Originate("addrList", "chat", null, new Dictionary<string, object> { { "to", GatewayId } }, null);
            var ux = XferOf("update");
            if (ux == null || ux.State != "copying") Originate("fileQ", "chat", null, new Dictionary<string, object> { { "to", GatewayId }, { "name", "update" }, { "have", FileTs("update") }, { "districts", "" }, { "ver", Updater.CurrentText }, { "hasVer", Updater.ZipVersion ?? "" } }, null);
        }
        static void OnFileQ(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId || !IsGateway) return;
            string name = J(d, "name"); if (!FileName(name)) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Prep p; try { p = Prepare(name); } catch (Exception ex) { Log.Write("Sharing " + name + ": " + ex.Message); return; }
                if (name == "update")
                {
                    // only a newer CommsUnit than the station has, and than the one it already has waiting
                    Version zv, sv, hv; if (!Version.TryParse(Updater.ZipVersion ?? "", out zv) || !Version.TryParse(J(d, "ver") ?? "", out sv) || zv <= sv) return;
                    if (Version.TryParse(J(d, "hasVer") ?? "", out hv) && hv >= zv) return;
                }
                else if (p == null || p.Ts <= L(d, "have") + 60000) return;
                if (p == null) return;
                if (name == "lightlist") { var want = (J(d, "districts") ?? "").Split(',').Where(x => x.Length > 0); var have = (p.Districts ?? "").Split(','); if (want.Any(w => !have.Contains(w))) return; }
                Originate("fileInfo", "chat", null, new Dictionary<string, object> { { "to", origin }, { "name", name }, { "ts", p.Ts }, { "size", p.Gz.Length }, { "raw", p.Raw }, { "chunks", p.Chunks }, { "sha", p.Sha }, { "host", MyName } }, null);
            });
        }
        // The host's address files: the station asks for the ones it hasn't got (or has older), unless it removed them.
        static void OnAddrList(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId || !IsGateway) return;
            var list = Addr.Sources().Select(x => { var m = new Dictionary<string, object>(x); m["ts"] = FileTs("addr:" + J(x, "id")); return m; }).Where(m => L(m, "ts") > 0).ToList();
            if (list.Count > 0) Originate("addrListR", "chat", null, new Dictionary<string, object> { { "to", origin }, { "list", list } }, null);
        }
        static void OnAddrListR(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            var list = (d.ContainsKey("list") ? d["list"] as System.Collections.IEnumerable : null)?.Cast<object>().ToList() ?? new List<object>();
            foreach (var m in list.OfType<Dictionary<string, object>>())
            {
                string id = J(m, "id"); if (string.IsNullOrEmpty(id) || !FileName("addr:" + id) || Addr.Ignored(id)) continue;
                var mine = Addr.SourceMeta(id); if (mine != null && J(mine, "fromHost") != "True" && J(mine, "kind") != "oa") continue;   // one of this station's own files
                lock (addrPending) addrPending[id] = m;
                var x = XferOf("addr:" + id); if (x != null && x.State == "copying") continue;
                if (FileTs("addr:" + id) + 60000 >= L(m, "ts")) continue;
                Originate("fileQ", "chat", null, new Dictionary<string, object> { { "to", GatewayId }, { "name", "addr:" + id }, { "have", FileTs("addr:" + id) }, { "districts", "" } }, null);
            }
        }
        static void OnFileGet(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId || !IsGateway) return;
            string name = J(d, "name"); int i = (int)L(d, "i");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Prep p; lock (preps) preps.TryGetValue(name ?? "", out p);
                if (p == null || p.Ts != L(d, "ts") || i < 0 || i >= p.Chunks) { Originate("fileChunk", "chat", null, new Dictionary<string, object> { { "to", origin }, { "name", name }, { "ts", L(d, "ts") }, { "i", i }, { "gone", true } }, null); return; }
                int n = Math.Min(ChunkSize, p.Gz.Length - i * ChunkSize); var part = new byte[n]; Array.Copy(p.Gz, i * ChunkSize, part, 0, n);
                Originate("fileChunk", "chat", null, new Dictionary<string, object> { { "to", origin }, { "name", name }, { "ts", p.Ts }, { "i", i }, { "b", Convert.ToBase64String(part) } }, null);
                HostAct(false, "fileGet", null, NameOf(origin));
            });
        }
        static void OnFileChunk(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string k = J(d, "name") + ":" + L(d, "ts") + ":" + L(d, "i"); ManualResetEventSlim w; lock (chunkWait) chunkWait.TryGetValue(k, out w); if (w == null) return;
            byte[] b = null; if (J(d, "gone") != "True") try { b = Convert.FromBase64String(J(d, "b") ?? ""); } catch (Exception qx) { Noticed.Note(qx); }
            lock (chunkWait) chunkGot[k] = b; w.Set();
        }
        static void OnFileInfo(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string name = J(d, "name"); if (!FileName(name)) return;
            var x = new Xfer { Name = name, From = J(d, "host") ?? NameOf(origin), Ts = L(d, "ts"), Size = L(d, "size"), Chunks = (int)L(d, "chunks"), Sha = J(d, "sha"), State = "copying" };
            lock (xfers) { Xfer cur; if (xfers.TryGetValue(name, out cur) && cur.State == "copying") return; xfers[name] = x; }
            new Thread(() => Copy(x, origin)) { IsBackground = true, Name = "file-" + name }.Start();
        }
        static string PartDir { get { return Path.Combine(Program.AppDataDir, "incoming"); } }
        static void Copy(Xfer x, string host)
        {
            // (names like "addr:wa-kitsap" have a colon, which Windows doesn't allow in a file name)
            string part = Path.Combine(PartDir, string.Join("_", x.Name.Split(Path.GetInvalidFileNameChars().Concat(new[] { ':' }).ToArray())) + ".part"), meta = part + ".json";
            try
            {
                Directory.CreateDirectory(PartDir);
                // resume: the same file (by date and checksum) already partly copied
                try { if (File.Exists(meta)) { var m = Program.Json.DeserializeObject(File.ReadAllText(meta)) as Dictionary<string, object>; if (m != null && L(m, "ts") == x.Ts && J(m, "sha") == x.Sha && File.Exists(part)) x.Next = (int)Math.Min(L(m, "next"), new FileInfo(part).Length / ChunkSize); } } catch (Exception qx) { Noticed.Note(qx); }
                if (x.Next == 0 && File.Exists(part)) File.Delete(part);
                using (var fs = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write))
                {
                    fs.SetLength((long)x.Next * ChunkSize); fs.Position = fs.Length;
                    Log.Write("Copying the " + WhatOf(x.Name) + " from " + x.From + (x.Next > 0 ? " (picking up at " + (x.Next * 100 / Math.Max(1, x.Chunks)) + "%)" : ""));
                    DateTime lastPub = DateTime.MinValue;
                    while (x.Next < x.Chunks)
                    {
                        if (!on || GatewayId != host) throw new Exception("the services host changed or linking stopped; it will pick up later");
                        string k = x.Name + ":" + x.Ts + ":" + x.Next; var w = new ManualResetEventSlim(false); lock (chunkWait) chunkWait[k] = w;
                        byte[] b = null; bool got = false;
                        for (int tries = 0; tries < 3 && !got; tries++)
                        {
                            Originate("fileGet", "chat", null, new Dictionary<string, object> { { "to", host }, { "name", x.Name }, { "ts", x.Ts }, { "i", x.Next } }, null);
                            if (w.Wait(60000)) { lock (chunkWait) chunkGot.TryGetValue(k, out b); got = true; }
                        }
                        lock (chunkWait) { chunkWait.Remove(k); chunkGot.Remove(k); }
                        if (!got) throw new Exception("the services host stopped answering; it will pick up later");
                        if (b == null) throw new Exception("the host has a newer copy now; starting over later");
                        fs.Write(b, 0, b.Length); fs.Flush(); x.Next++;
                        File.WriteAllText(meta, Program.Json.Serialize(new Dictionary<string, object> { { "ts", x.Ts }, { "sha", x.Sha }, { "next", x.Next } }));
                        if ((Mono.Utc - lastPub).TotalSeconds > 2) { lastPub = Mono.Utc; Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", Net.Online } }); }
                        Thread.Sleep(150);   // leave room on the links for everything else
                    }
                }
                byte[] gz = File.ReadAllBytes(part); string sha; using (var h = System.Security.Cryptography.SHA256.Create()) sha = Convert.ToBase64String(h.ComputeHash(gz));
                if (sha != x.Sha) { File.Delete(part); File.Delete(meta); throw new Exception("the copy didn't check out; it will start over later"); }
                string target = FilePathOf(x.Name), tmp = target + ".new"; Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var src = new System.IO.Compression.GZipStream(new MemoryStream(gz), System.IO.Compression.CompressionMode.Decompress)) using (var o = File.Create(tmp)) src.CopyTo(o);
                if (File.Exists(target)) File.Delete(target); File.Move(tmp, target);
                File.SetLastWriteTimeUtc(target, new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(x.Ts));
                File.Delete(part); File.Delete(meta);
                if (x.Name == "update") Updater.Adopt(target, "the services host, " + x.From); else if (x.Name == "faa") AcRegistry.Reload(); else if (x.Name == "lightlist") LightList.Reload(); else Addr.Adopt(x.Name.Substring(5), PendingAddr(x.Name.Substring(5)));
                x.State = "done"; x.Done = DateTime.UtcNow;
                Log.Write("Copied the " + WhatOf(x.Name) + " from " + x.From + " (" + (x.Size / 1048576.0).ToString("0.0") + " MB over the links)");
            }
            catch (Exception ex) { x.State = "stopped: " + ex.Message; Log.Write("Copying the " + WhatOf(x.Name) + " from " + x.From + " stopped: " + ex.Message); fileAskAt = Mono.Utc.AddMinutes(-8); }
            Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", Net.Online } });
        }
        // ---- APRS messages across linked stations: the addressed station sends its ack (and replies) back the way the
        // message came, through the linked station that heard it by radio, or through the services host for APRS-IS.
        // On the radio it goes out as third-party traffic from that station's own callsign, carrying the addressed call inside.
        public static string MsgVia(string vid, string route, string to, string info, string pass)
        {
            if (!on) return "linking is off";
            if (string.IsNullOrEmpty(vid) || vid == MyId) return "no route";
            if (route == "is") { vid = GatewayId; if (string.IsNullOrEmpty(vid)) return "no services host"; if (vid == MyId) return "this station is the services host"; }
            if (!Hops().ContainsKey(vid)) return NameOf(vid) + " can't be reached";
            Originate("msgVia", "chat", null, new Dictionary<string, object> { { "to", vid }, { "route", route }, { "src", Station.Call() ?? "" }, { "dst", to }, { "info", info }, { "pass", pass ?? "" }, { "fn", MyName } }, null);
            return null;
        }
        static void OnMsgVia(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string route = J(d, "route") ?? "rf", src = (J(d, "src") ?? "").ToUpperInvariant(), info = J(d, "info") ?? "", fn = J(d, "fn") ?? NameOf(origin), err = null;
            string what = (info.Contains(":ack") ? "ack" : "message") + " for " + fn;
            if (src.Length == 0 || info.Length == 0 || info.IndexOfAny(new[] { '\r', '\n' }) >= 0) return;
            string me = Station.Call() ?? "";
            if (route == "is")
            {
                if (!IsGateway) err = "this station isn't the services host any more";
                else if (License.Base(src) == License.Base(me) && AprsIs.TxEnabled && AprsIs.Verified) err = AprsIs.Send(src, info, what);
                else if (!string.IsNullOrEmpty(J(d, "pass"))) err = IsRelay.Send(src, info, what, J(d, "pass"), fn);
                else if (AprsIs.TxEnabled && AprsIs.Verified) err = AprsIs.Send(me, "}" + src + ">APDW18,TCPIP," + me + "*:" + info, what);   // third-party, from this station's own login
                else err = "this station can't send to APRS-IS";
            }
            else
            {
                if (!(Jobs.TncRunning && ObjectBeacons.KissPort != 0)) err = "the TNC isn't running at " + MyName;
                else if (License.Base(src) == License.Base(me)) ObjectBeacons.SendPacket(src, MsgHost.Path, info);
                else ObjectBeacons.SendPacket(me, MsgHost.Path, "}" + src + ">APDW18,TCPIP," + me + "*:" + info);
            }
            Log.Write("Messages: " + (err == null ? "sent " : "couldn't send ") + what + (route == "is" ? " to APRS-IS" : " by radio") + (err == null ? "" : ": " + err));
            if (err != null) Originate("isRelAck", "chat", null, new Dictionary<string, object> { { "to", origin }, { "what", what }, { "err", err }, { "host", MyName } }, null);
        }

        // ---- changes to objects across linked stations: a change to another station's object goes to that station, which
        // sends it under its own call. The change log is shared with everyone.
        public static string MyIdPublic { get { return MyId; } }
        public static bool On { get { return on; } }
        // Linked with directly, or heard through the others in the last day
        public static bool IsKnown(string id) { lock (gate) if (peers.ContainsKey(id)) return true; lock (stations) return stations.ContainsKey(id); }
        public static string NameOfPublic(string id) { return string.IsNullOrEmpty(id) ? null : NameOf(id); }
        // Shared highlights: kept by item, so a station that was off catches up to the latest state (on or cleared).
        public static void ShareHl(Dictionary<string, object> e) { if (on) Originate("hl", "chat", null, new Dictionary<string, object> { { "entry", e }, { "what", "a highlight" } }, "hl:" + J(e, "key")); }
        static string TagKey(Dictionary<string, object> msg) { var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var e = d != null && d.ContainsKey("entry") ? d["entry"] as Dictionary<string, object> : null; return e == null ? J(msg, "id") : J(e, "kind") + ":" + J(e, "key"); }
        static string HlKey(Dictionary<string, object> msg) { var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var e = d != null && d.ContainsKey("entry") ? d["entry"] as Dictionary<string, object> : null; return J(e, "key") ?? J(msg, "id"); }
        public static string MyNamePublic { get { return MyName; } }
        public static string NcIdPublic { get { return NcId; } }
        public static bool IAmNcPublic { get { return iAmNc; } }
        public static bool IAmBkPublic { get { return iAmBk; } }
        public static string NcNamePublic { get { return NcId == null ? null : NameOf(NcId); } }
        // ---- the shared Winlink mailbox (3.23): requests to the station holding it (Control Station), and its state to everyone
        static readonly Dictionary<string, ManualResetEventSlim> wlWait = new Dictionary<string, ManualResetEventSlim>();
        static readonly Dictionary<string, object> wlGot = new Dictionary<string, object>();
        public static object WlCall(string op, Dictionary<string, object> args) { string to = NcId; if (!on || to == null || to == MyId) throw new Exception("No Control Station holds the mailbox."); return Ask(to, op, args, "Control Station (" + NameOf(to) + ")", null); }
        // 3.77.0: SHARES requests go to the station that has the channel, the same way
        public static object SvcCall(string to, string op, Dictionary<string, object> args, string svc = "shares") { if (!on || string.IsNullOrEmpty(to)) throw new Exception("Linking is off."); return Ask(to, op, args, NameOf(to), svc); }
        public static void SvcTun(string to, string id, int n, long seq, string data) { Originate("tun", "chat", null, new Dictionary<string, object> { { "to", to }, { "id", id }, { "n", n }, { "s", seq }, { "b", data } }, null); }
        static readonly Dictionary<string, KeyValuePair<string, ManualResetEventSlim>> nearWait = new Dictionary<string, KeyValuePair<string, ManualResetEventSlim>>(); static readonly Dictionary<string, Dictionary<string, object>> nearGot = new Dictionary<string, Dictionary<string, object>>();
        // Asks a station that's linked directly, and waits for its answer
        public static Dictionary<string, object> AskNear(string id, Dictionary<string, object> q, int ms)
        {
            Session s; lock (gate) { Peer p; s = peers.TryGetValue(id, out p) ? p.Sess : null; } if (s == null || s.Closed) throw new Exception(NameOf(id) + " isn't linked right now.");
            string k = Guid.NewGuid().ToString("N"); var ev = new ManualResetEventSlim(); lock (nearWait) nearWait[k] = new KeyValuePair<string, ManualResetEventSlim>(id, ev);
            try { q["t"] = "mapQ"; q["q"] = k; s.Send(q); var w = Stopwatch.StartNew(); while (!ev.Wait(500)) if (s.Closed || w.ElapsedMilliseconds > ms) throw new Exception(NameOf(id) + " didn't answer."); lock (nearWait) return nearGot[k]; }
            finally { lock (nearWait) { nearWait.Remove(k); nearGot.Remove(k); } }
        }
        // Stations linked directly, with the maps they have
        public static List<Dictionary<string, object>> Near()
        {
            Dictionary<string, string> d; lock (gate) d = peers.Values.Where(p => p.Sess != null && !p.Sess.Closed).ToDictionary(p => p.Id, p => p.Network ?? "lan"); string n; lock (stations) return stations.Values.Where(s => d.ContainsKey(J(s, "id") ?? "")).Select(s => new Dictionary<string, object> { { "id", J(s, "id") }, { "name", J(s, "name") }, { "net", d.TryGetValue(J(s, "id"), out n) ? n : "" }, { "maps", s.ContainsKey("myMaps") ? s["myMaps"] : null } }).ToList();
        }
        public static bool AnyReach { get { return on && Hops().Count > 1; } }
        public static void AprsPass(string to, Dictionary<string, object> d) { d["to"] = to; Originate("aprsTx", "chat", null, d, null); }
        public static List<string> StationCalls() { lock (stations) return stations.Values.Where(s => J(s, "id") != MyId).Select(s => J(s, "call") ?? "").ToList(); }
        // linked stations that can be reached and were heard from in the last minute and a half
        public static List<Dictionary<string, object>> LiveStations() { if (!on) return new List<Dictionary<string, object>>(); var h = Hops(); lock (stations) return stations.Values.Where(s => J(s, "id") != MyId && h.ContainsKey(J(s, "id")) && L(s, "signedOff") == 0 && Fresh(s, 90000)).ToList(); }
        public static List<Dictionary<string, object>> Lenders() { return LiveStations().Where(s => s.ContainsKey("lend") && s["lend"] is System.Collections.IEnumerable).Select(s => new Dictionary<string, object> { { "id", J(s, "id") }, { "name", J(s, "name") }, { "lend", s["lend"] } }).ToList(); }
        public static void SvcTell(string to, string op, Dictionary<string, object> args) { if (on && !string.IsNullOrEmpty(to)) Originate("shState", "chat", null, new Dictionary<string, object> { { "to", to }, { "what", "a form's SHARES status" }, { "args", args } }, "sh:" + J(args, "id")); }
        // Linked stations with SHARES set up, with their channel names
        public static List<object> SharesStations()
        {
            var hops = Hops(); var l = new List<object>(); lock (stations) foreach (var s in stations.Values) { object v; var x = s.TryGetValue("shares", out v) ? v as Dictionary<string, object> : null; if (x == null || J(s, "id") == MyId || L(s, "signedOff") > 0 || !hops.ContainsKey(J(s, "id"))) continue; l.Add(new Dictionary<string, object> { { "id", J(s, "id") }, { "name", J(s, "name") }, { "open", J(x, "open") == "True" }, { "only", J(x, "only") != "False" }, { "chans", (x["chans"] as System.Collections.IEnumerable ?? new object[0]).Cast<object>().ToList() } }); } return l;
        }
        public static Dictionary<string, string> StationNames() { var d = new Dictionary<string, string>(); lock (gate) foreach (var p in peers.Values) d[p.Id] = p.Name; lock (stations) foreach (var s in stations.Values) if (J(s, "id") != MyId) d[J(s, "id")] = J(s, "name") ?? J(s, "id"); return d; }
        // The class of whoever is signed in at the Control Station: its rank, -1 when nobody signed in (the station's own license), -2 when nothing can be approved there
        public static int NcClass() { Dictionary<string, object> s; lock (stations) if (NcId == null || !stations.TryGetValue(NcId, out s) || !s.ContainsKey("op")) return -2; var o = s["op"] as Dictionary<string, object>; return o == null ? -1 : J(o, "kind") == "support" || string.IsNullOrEmpty(J(o, "cls")) ? -2 : HamBands.Rank(J(o, "cls")); }
        // 3.77.0: what became of a form that went to SHARES. Sent back, it's a draft again with the note.
        public static Dictionary<string, object> FormShares(Dictionary<string, object> b)
        {
            string id = J(b, "id"), st = J(b, "state"); var f = FormById(id); if (f == null) return null; if (st == null) return f;
            lock (formGate)
            {
                if (b.ContainsKey("data")) { f["dir"] = "out"; f["via"] = "sh"; f["from"] = MyId; f["fromName"] = MyName; f["ts"] = Jobs.Now(); f["type"] = J(b, "type"); f["subject"] = J(b, "subject") ?? ""; f["data"] = b["data"]; f["to"] = "sh:" + J(b, "ch"); f["toName"] = "SHARES, " + J(b, "ch"); f["acks"] = new List<string>(); f["reads"] = new List<string>(); f.Remove("shNote"); f.Remove("shAt"); }
                else if (J(f, "via") != "sh") return f;
                if (st == "back") { f["dir"] = "draft"; f["shNote"] = J(b, "note") ?? ""; f["to"] = ""; f["toName"] = ""; f.Remove("via"); f.Remove("shState"); }
                else { f["shState"] = st; foreach (var k in new[] { "station", "stationName", "ch", "auto", "moved", "only", "tried" }) if (b.ContainsKey(k) && b[k] != null) f["sh_" + k] = b[k]; f["toName"] = "SHARES, " + J(b, "ch"); if (st == "sent") f["shAt"] = b.ContainsKey("at") ? b["at"] : Jobs.Now(); }
            }
            SaveForms(); FormEvent(f); return f;
        }
        static object Ask(string to, string op, Dictionary<string, object> args, string who, string svc)
        {
            string rid = Guid.NewGuid().ToString("N").Substring(0, 12); var w = new ManualResetEventSlim(false);
            lock (wlWait) wlWait[rid] = w;
            try
            {
                Originate("wlReq", "chat", null, new Dictionary<string, object> { { "to", to }, { "rid", rid }, { "op", op }, { "args", args ?? new Dictionary<string, object>() }, { "name", MyName }, { "svc", svc } }, null);
                if (!w.Wait(25000)) throw new Exception(who + " didn't answer. Check the link to it.");
                object r; lock (wlWait) wlGot.TryGetValue(rid, out r);
                var d = r as Dictionary<string, object>; object err;
                if (d != null && d.TryGetValue("error", out err) && err != null) throw new Exception(Convert.ToString(err));
                return d != null && d.ContainsKey("result") ? d["result"] : null;
            }
            finally { lock (wlWait) { wlWait.Remove(rid); wlGot.Remove(rid); } }
        }
        static void OnWlReq(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string rid = J(d, "rid"), op = J(d, "op"), name = J(d, "name") ?? NameOf(origin); var args = d.ContainsKey("args") ? d["args"] as Dictionary<string, object> : null;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Dictionary<string, object> res;
                try { if (J(d, "svc") == "shares") res = new Dictionary<string, object> { { "result", Shares.From(op, args ?? new Dictionary<string, object>(), origin, name) } }; else if (J(d, "svc") == "mail") res = new Dictionary<string, object> { { "result", WlMail.FromLink(op, args ?? new Dictionary<string, object>(), name) } }; else if (J(d, "svc") == "radio") res = new Dictionary<string, object> { { "result", Lend.From(op, args ?? new Dictionary<string, object>(), origin, name) } }; else if (!WlMail.Holder) throw new Exception("This station doesn't hold the shared mailbox."); else res = new Dictionary<string, object> { { "result", WlMail.Handle(op, args ?? new Dictionary<string, object>(), origin, name) } }; }
                catch (Exception ex) { res = new Dictionary<string, object> { { "error", ex.Message } }; }
                res["to"] = origin; res["rid"] = rid;
                Originate("wlResp", "chat", null, res, null);
            });
        }
        static void OnWlResp(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string rid = J(d, "rid"); ManualResetEventSlim w; lock (wlWait) { if (!wlWait.TryGetValue(rid ?? "", out w)) return; wlGot[rid] = d; } w.Set();
        }
        public static void ShareWlState(Dictionary<string, object> st) { if (on && iAmNc) Originate("wlState", "chat", null, new Dictionary<string, object> { { "state", st } }, null); }
        public static void ShareWlFile(Dictionary<string, object> d) { if (!on) return; var e = Originate("wlFile", "chat", null, d, "wf:" + J(d, "fid") + ":" + J(d, "mid")); Log.Write("Winlink folders: shared " + J(d, "mid") + (Convert.ToString(d["removed"]) == "True" ? " (taken out)" : "") + " with linked stations" + (e == null ? " (not sent)" : "")); }
        public static void ShareObjLog(Dictionary<string, object> e) { if (on) Originate("objLog", "chat", null, new Dictionary<string, object> { { "entry", e } }, "ol:"); }
        // Which linked station sends objects under this callsign: one id, "*" if several might (a shared club call), or null.
        public static string OwnerIdFor(string call)
        {
            if (!on || string.IsNullOrEmpty(call)) return null;
            string c = call.Trim().ToUpperInvariant(), b = License.Base(c); var exact = new List<string>(); var byBase = new List<string>();
            lock (stations) foreach (var kv in stations)
            {
                if (kv.Key == MyId) continue; string sc = (J(kv.Value, "call") ?? "").ToUpperInvariant(), oc = (J(kv.Value, "myObjCall") ?? J(kv.Value, "objCall") ?? "").ToUpperInvariant();
                if (sc == c) exact.Add(kv.Key); else if (License.Base(sc) == b || License.Base(oc) == b) byBase.Add(kv.Key);
            }
            if (exact.Count == 1) return exact[0];
            if (exact.Count + byBase.Count > 0) return "*";
            return null;
        }
        // The linked stations' calls and names, so the map knows whose objects can be dragged (3.59.0).
        public static List<object> OwnerCalls()
        {
            var r = new List<object>(); if (!on) return r;
            lock (stations) foreach (var kv in stations) { if (kv.Key == MyId) continue; foreach (var c in new[] { J(kv.Value, "call"), J(kv.Value, "myObjCall"), J(kv.Value, "objCall") }.Where(x => !string.IsNullOrEmpty(x)).Select(x => x.ToUpperInvariant()).Distinct()) r.Add(new Dictionary<string, object> { { "call", c }, { "name", NameOf(kv.Key) } }); }
            return r;
        }
        public static void ObjEdit(string ownerId, string op, string name, Dictionary<string, object> obj, string note, string logId)
        {
            Originate("objEdit", "chat", null, new Dictionary<string, object> { { "to", ownerId }, { "op", op }, { "name", name }, { "obj", obj }, { "note", note ?? "" }, { "fn", MyName }, { "fc", Station.Call() ?? "" }, { "logId", logId ?? "" } }, "oe:");
        }
        static void OnObjEdit(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null) return;
            string to = J(d, "to"); if (to != MyId && to != "*") return;
            string name = J(d, "name") ?? "", op = J(d, "op") ?? "edit", fn = J(d, "fn") ?? NameOf(origin), fc = J(d, "fc") ?? "", note = J(d, "note") ?? "";
            var mine = ObjectBeacons.Get(name);
            if (mine == null && op != "restore") return;                         // not this station's object (a shared call): another station has it
            if (mine == null && to == "*") return;
            var obj = d.ContainsKey("obj") ? d["obj"] as Dictionary<string, object> : null;
            try
            {
                if (op == "remove")
                {
                    ObjectBeacons.RemoveEverywhere(name);
                    ObjLog.Add("removed", name, mine, null, fn, fc, origin, S2(mine, "from"), MyId, note);
                }
                else if (obj != null)
                {
                    var n = new Dictionary<string, object>(mine ?? obj);
                    foreach (var k in new[] { "lat", "lon", "sym", "comment", "every", "via", "path" }) if (obj.ContainsKey(k) && obj[k] != null) n[k] = obj[k];
                    n["name"] = name; n["oldName"] = name; if (string.IsNullOrEmpty(S2(n, "from"))) n["from"] = Station.Call() ?? "";
                    n.Remove("paused");
                    n["routed"] = "1"; var rec = ObjectBeacons.Save(n);
                    ObjLog.Add(op == "restore" ? "restored" : "changed", name, mine, rec, fn, fc, origin, S2(rec, "from"), MyId, note);
                }
                Log.Write("Object " + name + ": " + (op == "remove" ? "removed" : op == "restore" ? "restored" : "changed") + " at the request of " + fn);
            }
            catch (Exception ex) { Log.Write("Object " + name + ": couldn't apply the change from " + fn + ": " + ex.Message); }
        }

        static readonly Dictionary<string, DateTime> relayErrShown = new Dictionary<string, DateTime>();
        static void OnIsRelAck(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string err = J(d, "err") ?? "", what = J(d, "what") ?? "object", host = J(d, "host") ?? "the services host";
            HostResult(err.Length == 0 ? null : err);
            if (err.Length == 0) { Log.Write("APRS-IS: " + host + " sent " + what); Events.Publish(new Dictionary<string, object> { { "type", "isRelay" }, { "what", what }, { "host", host }, { "ok", true } }); return; }
            Log.Write("APRS-IS: " + host + " couldn't send " + what + ": " + err);
            lock (relayErrShown) { DateTime t; if (relayErrShown.TryGetValue(err, out t) && (Mono.Utc - t).TotalMinutes < 10) return; relayErrShown[err] = Mono.Utc; }
            Events.Publish(new Dictionary<string, object> { { "type", "isRelay" }, { "what", what }, { "host", host }, { "ok", false }, { "err", err } });
        }

        // ---- ICS forms between linked stations (3.8): delivered once each, with delivery and read receipts, and the
        // ICS-213 reply. Kept for catch-up like chat. Drafts stay on this station.
        static readonly object formGate = new object(); static List<Dictionary<string, object>> forms;
        static string FormsPath { get { return Path.Combine(Program.AppDataDir, "forms.json"); } }
        static List<Dictionary<string, object>> Forms()
        {
            if (forms != null) return forms;
            forms = new List<Dictionary<string, object>>();
            try { if (File.Exists(FormsPath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(FormsPath)) as object[]; if (a != null) forms = a.OfType<Dictionary<string, object>>().ToList(); } } catch (Exception qx) { Noticed.Note(qx); }
            return forms;
        }
        static void SaveForms() { lock (formGate) { try { while (forms.Count > 2000) forms.RemoveAt(0); var tmp = FormsPath + ".tmp"; File.WriteAllText(tmp, Program.Json.Serialize(forms)); if (File.Exists(FormsPath)) File.Replace(tmp, FormsPath, null); else File.Move(tmp, FormsPath); } catch (Exception ex) { Log.Write("Forms: couldn't save: " + ex.Message); } } }
        static Dictionary<string, object> FormById(string id) { lock (formGate) return Forms().FirstOrDefault(x => J(x, "id") == id); }
        static void FormEvent(Dictionary<string, object> f) { Events.Publish(new Dictionary<string, object> { { "type", "form" }, { "form", f } }); }
        static List<string> StrList(Dictionary<string, object> f, string k) { return (f.ContainsKey(k) ? f[k] as System.Collections.IEnumerable : null)?.Cast<object>().Select(Convert.ToString).ToList() ?? new List<string>(); }
        public static List<Dictionary<string, object>> FormList() { lock (formGate) return Forms().ToList(); }
        static string FormName(string type) { return !string.IsNullOrEmpty(type) && char.IsDigit(type[0]) ? "ICS-" + type : type; }   // 3.72.0: NETLOG and EMD078 aren't ICS forms
        // Save a draft (no "to"), or send it.
        public static Dictionary<string, object> FormSave(Dictionary<string, object> b, bool send)
        {
            string type = J(b, "type") ?? ""; if (!System.Text.RegularExpressions.Regex.IsMatch(type, @"^[0-9A-Za-z]{2,6}$")) throw new Exception("Which form?");
            var data = b.ContainsKey("data") ? b["data"] as Dictionary<string, object> : null; if (data == null) throw new Exception("The form is empty.");
            string to = J(b, "to"); if (send && string.IsNullOrEmpty(to)) throw new Exception("Choose who it goes to.");
            if (send && !on) throw new Exception("Turn on linking first (Configuration, Radios and feeds): forms go to linked CommsUnits.");
            if (Program.Json.Serialize(data).Length > 200000) throw new Exception("The form is too large.");
            string id = J(b, "id"); Dictionary<string, object> f = string.IsNullOrEmpty(id) ? null : FormById(id);
            if (f != null && J(f, "dir") != "draft") { f = null; id = null; }       // a sent form is never changed: sending again makes a new one
            if (string.IsNullOrEmpty(id)) id = Guid.NewGuid().ToString("N").Substring(0, 16);
            long now = Jobs.Now();
            lock (formGate)
            {
                if (f == null) { f = new Dictionary<string, object> { { "id", id } }; Forms().Add(f); }
                f["type"] = type; f["data"] = data; f["ts"] = now; f["subject"] = J(b, "subject") ?? ""; f["from"] = MyId; f["fromName"] = MyName; f["fromCall"] = Station.Call() ?? ""; Marks(f, b);
                f["dir"] = send ? "out" : "draft"; f["to"] = to ?? ""; f["toName"] = string.IsNullOrEmpty(to) ? "" : to == "*" ? "Everyone" : NameOf(to); f["acks"] = new List<string>(); f["reads"] = new List<string>();
            }
            SaveForms();
            if (send)
            {
                Originate("form", "chat", null, new Dictionary<string, object> { { "fid", id }, { "to", to }, { "type", type }, { "subject", J(f, "subject") }, { "data", data }, { "fn", MyName }, { "fc", Station.Call() ?? "" }, { "fts", now }, { "tn", J(f, "toName") }, { "inc", J(f, "inc") }, { "root", J(f, "root") }, { "ver", L(f, "ver") }, { "who", J(f, "who") } }, "f:" + id);
                Log.Write("Forms: " + FormName(type) + " \"" + J(f, "subject") + "\" sent to " + J(f, "toName"));
            }
            FormEvent(f); if (!string.IsNullOrEmpty(J(f, "root"))) StatusNow();   // others see at once that it's being changed, or no longer
            return f;
        }
        // 3.89.0: the incident it's for, and which version of which form
        static void Marks(Dictionary<string, object> f, Dictionary<string, object> b)
        {
            if (b.ContainsKey("inc")) f["inc"] = J(b, "inc") ?? ""; f["who"] = Operator.Tag ?? "";
            if (!string.IsNullOrEmpty(J(b, "root"))) { f["root"] = J(b, "root"); f["ver"] = Math.Max(2, Math.Min(999, L(b, "ver"))); }
        }
        // 3.73.0: a form that went to the Winlink Outbox. It's a sent form that follows its message (wlMid): in the Outbox or waiting for
        // review, sent, or withdrawn, which makes it a draft again. The page asks the mailbox, which may be the Control Station's.
        public static Dictionary<string, object> FormWinlink(Dictionary<string, object> b)
        {
            string type = J(b, "type") ?? "", mid = J(b, "mid"), to = (J(b, "to") ?? "").Trim(); var data = b.ContainsKey("data") ? b["data"] as Dictionary<string, object> : null;
            if (!System.Text.RegularExpressions.Regex.IsMatch(type, @"^[0-9A-Za-z]{2,6}$") || data == null || string.IsNullOrEmpty(mid) || Program.Json.Serialize(data).Length > 400000) throw new Exception("That form couldn't be kept.");
            string id = J(b, "id"); var f = string.IsNullOrEmpty(id) ? null : FormById(id); if (f != null && J(f, "dir") != "draft") f = null;
            lock (formGate)
            {
                if (f == null) { f = new Dictionary<string, object> { { "id", Guid.NewGuid().ToString("N").Substring(0, 16) } }; Forms().Add(f); }
                f["type"] = type; f["data"] = data; f["ts"] = Jobs.Now(); f["subject"] = J(b, "subject") ?? ""; f["from"] = MyId; f["fromName"] = MyName; f["fromCall"] = Station.Call() ?? ""; Marks(f, b); f["dir"] = "out"; f["to"] = "wl:" + to; f["toName"] = to;
                f["acks"] = new List<string>(); f["reads"] = new List<string>(); f["wlMid"] = mid; f["wlBox"] = J(b, "box") == "review" ? "review" : "out"; f.Remove("wlAt");
            }
            SaveForms(); FormEvent(f); return f;
        }
        public static Dictionary<string, object> FormWlState(string id, string box, long at)
        {
            var f = FormById(id); if (f == null) throw new Exception("That form is gone."); string was = J(f, "wlBox"); if (string.IsNullOrEmpty(J(f, "wlMid")) || (was != "out" && was != "review") || box == was) return f;
            lock (formGate)
            {
                if (box == "sent") { f["wlBox"] = "sent"; f["wlAt"] = at > 0 ? at : Jobs.Now(); }
                else if (box == "out" || box == "review") f["wlBox"] = box;
                else if (J(f, "type") == "WINLNK") f["wlBox"] = "withdrawn";
                else { f["dir"] = "draft"; f["to"] = ""; f["toName"] = ""; f.Remove("wlMid"); f.Remove("wlBox"); }
            }
            SaveForms(); FormEvent(f); if (box == "sent") PublishForm(f); return f;
        }
        // One that came in by Winlink, or out of a package from another CommsUnit: kept with the received forms, once
        public static Dictionary<string, object> FormKeep(Dictionary<string, object> b)
        {
            string id = System.Text.RegularExpressions.Regex.Replace(J(b, "id") ?? "", "[^A-Za-z0-9-]", ""), type = J(b, "type") ?? ""; var data = b.ContainsKey("data") ? b["data"] as Dictionary<string, object> : null;
            if (id.Length < 4 || id.Length > 60 || data == null || !System.Text.RegularExpressions.Regex.IsMatch(type, @"^[0-9A-Za-z]{2,6}$") || Program.Json.Serialize(data).Length > 400000) throw new Exception("That form couldn't be read.");
            var f = FormById(id); if (f != null) return f; long now = Jobs.Now(), ts = L(b, "ts");
            f = new Dictionary<string, object> { { "id", id }, { "type", type }, { "subject", J(b, "subject") ?? "" }, { "data", data }, { "ts", ts > 0 && ts < now + 86400000L ? ts : now }, { "got", now }, { "from", "" }, { "fromName", J(b, "fromName") ?? "" }, { "fromCall", "" }, { "to", "" }, { "toName", MyName }, { "dir", "in" }, { "readAt", now }, { "via", J(b, "via") == "pkg" ? "pkg" : "wl" } };
            foreach (var k in new[] { "wlMid", "wlFrom", "replyBy" }) if (!string.IsNullOrEmpty(J(b, k))) f[k] = J(b, k);
            var rp = b.ContainsKey("reply") ? b["reply"] as Dictionary<string, object> : null; if (rp != null && rp.Count > 0) { f["reply"] = rp; f["replyAt"] = f["ts"]; }
            if (b.ContainsKey("inc")) f["inc"] = J(b, "inc") ?? ""; foreach (var k in new[] { "root", "who" }) if (!string.IsNullOrEmpty(J(b, k))) f[k] = J(b, k); if (L(b, "ver") > 1) f["ver"] = L(b, "ver");
            lock (formGate) Forms().Add(f); SaveForms(); FormEvent(f); if (J(f, "via") == "wl") PublishForm(f); return f;
        }
        public static Dictionary<string, object> FormReplied(string id, Dictionary<string, object> reply)
        {
            var f = FormById(id); if (f == null || reply == null) throw new Exception("That form is gone."); lock (formGate) { f["reply"] = reply; f["replyBy"] = MyName; f["replyAt"] = Jobs.Now(); } SaveForms(); FormEvent(f); return f;
        }
        public static int FormDeleteAll(List<string> ids)
        {
            int n; lock (formGate) n = Forms().RemoveAll(x => ids.Contains(J(x, "id"))); SaveForms(); foreach (var id in ids) Events.Publish(new Dictionary<string, object> { { "type", "formGone" }, { "id", id } }); return n;
        }
        public static void FormDelete(string id) { lock (formGate) Forms().RemoveAll(x => J(x, "id") == id); SaveForms(); Events.Publish(new Dictionary<string, object> { { "type", "formGone" }, { "id", id } }); }
        public static Dictionary<string, object> FormRead(string id)
        {
            var f = FormById(id); if (f == null) throw new Exception("That form is gone.");
            if (J(f, "dir") != "in" || J(f, "readAt") != null) return f;
            lock (formGate) f["readAt"] = Jobs.Now(); SaveForms();
            if (on) Originate("formRead", "chat", null, new Dictionary<string, object> { { "fid", id }, { "to", J(f, "from") }, { "by", MyName } }, "fr:" + id + ":" + MyId);
            FormEvent(f); return f;
        }
        public static Dictionary<string, object> FormReply(string id, Dictionary<string, object> reply)
        {
            var f = FormById(id); if (f == null) throw new Exception("That form is gone.");
            if (J(f, "dir") != "in") throw new Exception("Only a form you received can be replied to.");
            if (reply == null || Program.Json.Serialize(reply).Length > 50000) throw new Exception("The reply is empty or too large.");
            if (!on) throw new Exception("Turn on linking first.");
            lock (formGate) { f["reply"] = reply; f["replyBy"] = MyName; f["replyAt"] = Jobs.Now(); }
            SaveForms();
            Originate("formReply", "chat", null, new Dictionary<string, object> { { "fid", id }, { "to", J(f, "from") }, { "reply", reply }, { "by", MyName }, { "at", Jobs.Now() } }, "fy:" + id + ":" + MyId);
            FormRead(id); FormEvent(f); return f;
        }
        static void OnForm(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null) return;
            string to = J(d, "to") ?? "*", id = J(d, "fid"); bool mine = to == "*" || to == MyId; if ((!mine && string.IsNullOrEmpty(J(d, "inc"))) || string.IsNullOrEmpty(id) || origin == MyId) return;   // 3.89.0: one for somebody else goes on the incident's calendar only
            Dictionary<string, object> f;
            lock (formGate)
            {
                if (Forms().Any(x => J(x, "id") == id)) f = null;
                else
                {
                    f = new Dictionary<string, object> { { "id", id }, { "type", J(d, "type") ?? "" }, { "subject", J(d, "subject") ?? "" }, { "data", d.ContainsKey("data") ? d["data"] : new Dictionary<string, object>() },
                        { "ts", L(d, "fts") > 0 ? L(d, "fts") : L(msg, "ts") }, { "got", Jobs.Now() }, { "from", origin }, { "fromName", J(d, "fn") ?? NameOf(origin) }, { "fromCall", J(d, "fc") ?? "" },
                        { "to", to }, { "toName", to == "*" ? "Everyone" : mine ? MyName : J(d, "tn") ?? NameOf(to) }, { "dir", mine ? "in" : "cal" }, { "inc", J(d, "inc") ?? "" }, { "who", J(d, "who") ?? "" } };
                    if (!string.IsNullOrEmpty(J(d, "root"))) { f["root"] = J(d, "root"); f["ver"] = Math.Max(2, L(d, "ver")); } if (J(d, "wl") == "True") f["wl"] = true;
                    Forms().Add(f);
                }
            }
            if (f != null) { SaveForms(); if (mine) Log.Write("Forms: " + FormName(J(f, "type")) + " \"" + J(f, "subject") + "\" received from " + J(f, "fromName")); FormEvent(f); } if (!mine) return;
            Originate("formAck", "chat", null, new Dictionary<string, object> { { "fid", id }, { "to", origin }, { "by", MyName } }, "fk:" + id + ":" + MyId);   // delivered (again, if the first receipt was lost)
        }
        static void OnFormReceipt(Dictionary<string, object> msg, string kind)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            var f = FormById(J(d, "fid") ?? ""); if (f == null) return;
            string by = J(d, "by") ?? "?"; bool changed = false;
            lock (formGate)
            {
                if (kind == "formReply")
                {
                    if (!f.ContainsKey("replies")) f["replies"] = new List<object>();
                    var rs = (f["replies"] as System.Collections.IEnumerable).Cast<object>().ToList();
                    if (!rs.OfType<Dictionary<string, object>>().Any(x => J(x, "by") == by && L(x, "at") == L(d, "at"))) { rs.Add(new Dictionary<string, object> { { "by", by }, { "at", L(d, "at") }, { "reply", d.ContainsKey("reply") ? d["reply"] : null } }); f["replies"] = rs; changed = true; }
                    var reads = StrList(f, "reads"); if (!reads.Contains(by)) { reads.Add(by); f["reads"] = reads; }
                }
                if (J(f, "to") != "*" && J(f, "to") == J(msg, "o") && by != "?") f["toName"] = by;   // the name may not have been known when it was sent
                string k = kind == "formAck" ? "acks" : "reads";
                var l = StrList(f, k); if (!l.Contains(by)) { l.Add(by); f[k] = l; changed = true; }
                if (kind != "formAck") { var a = StrList(f, "acks"); if (!a.Contains(by)) { a.Add(by); f["acks"] = a; } }
            }
            if (changed) { SaveForms(); FormEvent(f); if (kind == "formReply") Log.Write("Forms: " + by + " replied to \"" + J(f, "subject") + "\""); }
        }
        public static Dictionary<string, object> SendChat(string to, string text)
        {
            if (!on) throw new Exception("Turn on linking first (Configuration, Radios and feeds).");
            text = (text ?? "").Trim(); if (text.Length == 0) throw new Exception("Type a message first."); if (text.Length > 2000) text = text.Substring(0, 2000);
            to = string.IsNullOrEmpty(to) ? "*" : to; if (IsGroup(to) && !InGroup(to)) throw new Exception("You're not in that group any more.");
            var env = Originate("chat", "chat", null, new Dictionary<string, object> { { "to", to }, { "text", text }, { "fn", MyName }, { "fc", Station.Call() ?? "" }, { "gn", IsGroup(to) ? GroupName(to) : null }, { "gm", IsGroup(to) ? GroupMembers(to) : null } }, "c:");
            var e = new Dictionary<string, object> { { "id", J(env, "id") }, { "ts", L(env, "ts") }, { "from", MyId }, { "fromName", MyName }, { "fromCall", Station.Call() ?? "" }, { "to", to }, { "toName", to == "*" ? "Everyone" : IsGroup(to) ? GroupName(to) : NameOf(to) }, { "text", text }, { "dir", "out" }, { "acks", new List<object>() } };
            lock (chatGate) Chat().Add(e); SaveChat();
            Events.Publish(new Dictionary<string, object> { { "type", "chat" }, { "entry", e } });
            return e;
        }
        static void OnChat(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null) return;
            string to = J(d, "to") ?? "*", id = J(msg, "id"); if ((to != "*" && to != MyId && !(IsGroup(to) && (InGroup(to) || (NewGroup(to) && StrList(d, "gm").Contains(MyId))))) || L(msg, "ts") < Jobs.Now() - ChatKeep) return;
            lock (chatGate) { if (Chat().Any(x => J(x, "id") == id)) return; }
            var e = new Dictionary<string, object> { { "id", id }, { "ts", L(msg, "ts") }, { "from", origin }, { "fromName", J(d, "fn") ?? J(msg, "on") ?? "" }, { "fromCall", J(d, "fc") ?? "" }, { "to", to }, { "toName", to == "*" ? "Everyone" : IsGroup(to) ? (InGroup(to) ? GroupName(to) : J(d, "gn") ?? "") : MyName }, { "text", J(d, "text") ?? "" }, { "dir", "in" } };
            lock (chatGate) Chat().Add(e); SaveChat();
            Events.Publish(new Dictionary<string, object> { { "type", "chat" }, { "entry", e } });
            Originate("chatAck", "chat", null, new Dictionary<string, object> { { "ack", id }, { "to", origin }, { "by", MyName } }, "k:" + id + ":" + MyId);   // a receipt back to the sender
        }
        static void OnChatAck(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            string ack = J(d, "ack"), by = J(d, "by") ?? ""; bool changed = false;
            lock (chatGate)
            {
                var e = Chat().FirstOrDefault(x => J(x, "id") == ack); if (e == null) return;
                var acks = (e.ContainsKey("acks") ? e["acks"] as System.Collections.IEnumerable : null)?.Cast<object>().Select(Convert.ToString).ToList() ?? new List<string>();
                if (!acks.Contains(by)) { acks.Add(by); e["acks"] = acks; changed = true; }
            }
            if (changed) { SaveChat(); Events.Publish(new Dictionary<string, object> { { "type", "chatAck" }, { "id", ack }, { "by", by } }); }
        }

        // ---- for the Connections page
        public static Dictionary<string, object> Get()
        {
            List<Dictionary<string, object>> ps, fs;
            lock (gate)
            {
                ps = peers.Values.Select(p => new Dictionary<string, object> { { "id", p.Id }, { "call", p.Call }, { "name", p.Name }, { "addr", p.Addr }, { "port", p.Port }, { "network", p.Network },
                    { "encrypt", p.Encrypt }, { "share", p.Share }, { "state", p.State }, { "error", p.Error }, { "rtt", p.Rtt }, { "skew", p.Sess != null ? p.Skew : 0 }, { "since", p.Since }, { "in", p.In }, { "out", p.Out },
                    { "fingerprint", string.IsNullOrEmpty(p.Key) ? "" : Fingerprint(p.Key) } }).ToList();
                fs = found.Values.Where(f => !peers.ContainsKey(f.Id)).Select(f => new Dictionary<string, object> { { "id", f.Id }, { "call", f.Call }, { "name", f.Name }, { "addr", f.Addr }, { "port", f.Port } }).ToList();
            }
            // every CommsUnit in the mesh, with how far away it is and what it's doing
            var hops = Hops(); var ms = new List<Dictionary<string, object>>();
            lock (stations) foreach (var st in stations.Values)
            {
                var x = new Dictionary<string, object>(st); int h; x["reach"] = hops.TryGetValue(J(st, "id"), out h) ? (object)h : null;
                x["age"] = Jobs.Now() - L(st, "heard"); ms.Add(x);
            }
            return new Dictionary<string, object> { { "on", Enabled }, { "linkOn", Settings.Get("linkOn") == "true" }, { "signedOff", SignedOffAt }, { "listening", on }, { "port", MyPort }, { "name", MyName }, { "id", MyId }, { "peers", ps }, { "found", fs },
                { "gateway", GatewayId == null ? null : new Dictionary<string, object> { { "id", GatewayId }, { "name", NameOf(GatewayId) }, { "me", GatewayId == MyId }, { "reach", GatewayId == MyId || Hops().ContainsKey(GatewayId) } } },
                { "hostAct", HostActState() }, { "linkedCount", Hops().Keys.Count(x => x != MyId) },
                { "gwDecline", GwDeclined }, { "gwAlone", GwAlone },
                { "hostSelf", HostSelf }, { "hostChosen", HostChosen == null ? null : new Dictionary<string, object> { { "id", HostChosen }, { "name", NameOf(HostChosen) }, { "me", HostChosen == MyId }, { "by", HostChosenBy }, { "ok", HostPasses(HostChosen) } } },
                { "hostChecks", hostChecks }, { "hostCheckedAt", hostCheckedAt == 0 ? 0 : Mono.Wall(hostCheckedAt) }, { "hostPick", Settings.Get("hostPick") ?? "" },
                { "nc", NcId == null ? null : new Dictionary<string, object> { { "id", NcId }, { "name", NameOf(NcId) }, { "me", NcId == MyId }, { "term", ncTerm } } },
                { "backup", BkId == null ? null : new Dictionary<string, object> { { "id", BkId }, { "name", NameOf(BkId) }, { "me", BkId == MyId } } },
                { "ncRequest", pendingReq == null ? null : NameOf(pendingReq) }, { "ncRequested", myReqTo != null && myReqTo == NcId },
                { "bkDecline", Settings.Get("bkDecline") == "true" }, { "unattended", Program.Unattended }, { "objCall", ObjectCall() ?? "" }, { "objCallFrom", ObjectCallSource() },
                { "ownObjCall", Settings.Get("objCall") ?? "" }, { "ncObjCall", Settings.Get("ncObjCall") ?? "" },
                { "stations", ms.OrderBy(x => x["reach"] == null ? 99 : Convert.ToInt32(x["reach"])).ThenBy(x => J(x, "name")).ToList() }, { "latency", latency >= 0 ? (object)Math.Round(latency) : null } };
        }
        public static void Update(string id, Dictionary<string, object> b)
        {
            Peer p; lock (gate) peers.TryGetValue(id ?? "", out p); if (p == null) throw new Exception("That link isn't paired.");
            if (b.ContainsKey("network")) p.Network = J(b, "network");
            if (b.ContainsKey("encrypt")) p.Encrypt = J(b, "encrypt") == "True" || J(b, "encrypt") == "true";
            if (b.ContainsKey("addr")) p.Addr = J(b, "addr"); int port; if (int.TryParse(J(b, "port"), out port) && port > 0) p.Port = port;
            if (b.ContainsKey("name")) p.Name = J(b, "name");
            var sh = b.ContainsKey("share") ? b["share"] as Dictionary<string, object> : null; if (sh != null) foreach (var kv in sh) p.Share[kv.Key] = Convert.ToString(kv.Value);
            SavePeers(); Changed();
            if (on && p.Sess == null && !string.IsNullOrEmpty(p.Addr)) ThreadPool.QueueUserWorkItem(_ => Dial(p));   // a new address is tried right away
        }
        public static void Unpair(string id) { Peer p; lock (gate) { peers.TryGetValue(id ?? "", out p); peers.Remove(id ?? ""); } if (p != null && p.Sess != null) p.Sess.Close("unpaired"); SavePeers(); Changed(); }
        static long lastChanged;
        public static void Changed() { long n = Mono.Ms; if (n - lastChanged < 200) return; lastChanged = n; Events.Publish(new Dictionary<string, object> { { "type", "links" } }); }
    }
}
