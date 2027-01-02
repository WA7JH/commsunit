// CommsUnit. Winlink mail.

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
    // ---------------------------------------------------------------- Winlink password (3.22): kept encrypted on this computer (Windows'
    // data protection, tied to this computer), never shown again, never in backups or sent to linked stations. Used to answer
    // APRSLink's login challenge: Winlink asks for the characters at three positions of the password, and the answer is those
    // three plus three more of our choosing (random, so a login gives away only the three asked for).
    static class Winlink
    {
        public const string Key = "wlPassEnc";
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CommsUnit-Winlink-password");
        static readonly object gate = new object();
        static string lastChallenge = ""; static DateTime lastAt = DateTime.MinValue;
        public static bool HasPassword { get { return !string.IsNullOrEmpty(Settings.Get(Key)); } }
        public static Dictionary<string, object> Status() { return new Dictionary<string, object> { { "hasPassword", HasPassword } }; }
        public static void SetPassword(string pw)
        {
            pw = (pw ?? "").Trim();
            if (pw.Length < 6 || pw.Length > 12) throw new Exception("Winlink passwords are 6 to 12 characters.");
            var enc = System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(pw), Entropy, System.Security.Cryptography.DataProtectionScope.LocalMachine);
            Settings.Set(Key, Convert.ToBase64String(enc));
            Log.Write("Winlink: password saved (encrypted on this computer)");
        }
        public static void Clear() { Settings.Set(Key, null); Log.Write("Winlink: password removed"); }
        public static string StoredPassword() { return Password(); }
        static string Password()
        {
            var e = Settings.Get(Key); if (string.IsNullOrEmpty(e)) return null;
            try { return Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(e), Entropy, System.Security.Cryptography.DataProtectionScope.LocalMachine)); }
            catch { throw new Exception("The stored Winlink password can't be read on this computer. Enter it again in Configuration."); }
        }
        // The six characters for a challenge like "425". Once per challenge, so two open windows don't both answer.
        public static Dictionary<string, object> Answer(string challenge)
        {
            var m = System.Text.RegularExpressions.Regex.Match(challenge ?? "", @"^([1-9])([1-9])([1-9])$");
            if (!m.Success) throw new Exception("That isn't a Winlink login challenge.");
            lock (gate)
            {
                if (challenge == lastChallenge && (Mono.Utc - lastAt).TotalSeconds < 90) return new Dictionary<string, object> { { "dup", true } };
                string pw = Password(); if (pw == null) return new Dictionary<string, object> { { "noPassword", true } };
                var chars = new List<char>();
                for (int i = 1; i <= 3; i++) { int pos = m.Groups[i].Value[0] - '0'; if (pos > pw.Length) throw new Exception("Winlink asked for character " + pos + ", but the stored password has " + pw.Length + ". Check it in Configuration."); chars.Add(pw[pos - 1]); }
                const string pool = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
                using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
                {
                    var b = new byte[16]; rng.GetBytes(b);
                    for (int i = 0; i < 3; i++) chars.Add(pool[b[i] % pool.Length]);
                    for (int i = chars.Count - 1; i > 0; i--) { int j = b[4 + i] % (i + 1); var t = chars[i]; chars[i] = chars[j]; chars[j] = t; }   // any order
                }
                lastChallenge = challenge; lastAt = Mono.Utc;
                Log.Write("Winlink: answered a login challenge");
                return new Dictionary<string, object> { { "response", new string(chars.ToArray()) } };
            }
        }
    }

    // ---------------------------------------------------------------- Winlink mail (3.23, phase 1): Pat, the open-source Winlink client,
    // does the Winlink sessions; CommsUnit downloads and sets it up, keeps the mailbox, and shows it. Messages are files in Pat's
    // mailbox folders (in, out, sent, archive), in Winlink's own B2F format, which CommsUnit reads and writes. Phase 1 sends and
    // receives over the internet (telnet to the Winlink servers).
    // While a linked station is the Control Station, its mailbox is everyone's: linked stations read it, see who else has a message
    // open, claim a message to reply to it (one at a time; a claim lapses after 10 quiet minutes), and send messages that
    // wait for the Control Station's review before they go out under the Control Station's callsign or tactical address.
    static partial class WlMail
    {
        static bool NetUp { get { return Net.Online && !Net.OfflineMode; } }   // 3.26: working offline means no internet sessions
        public static string Dir { get { return Path.Combine(Program.AppDataDir, "winlink"); } }
        static string PatDir { get { return Path.Combine(Dir, "pat"); } }
        // 3.33.1: Windows Security sometimes quarantines pat.exe (a false positive). Say so plainly.
        public static string Blocked(string msg)
        {
            if (msg == null) return null;
            if (msg.IndexOf("virus", StringComparison.OrdinalIgnoreCase) >= 0 || msg.IndexOf("unwanted software", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Windows Security blocked Pat (pat.exe), most likely a false positive. Open Windows Security › Virus & threat protection › Protection history, find pat.exe and choose Allow on device. If it happens again, add an exclusion for the folder " + PatDir + ".";
            return null;
        }
        public static string PatExe
        {
            get
            {
                var own = Settings.Get("wlPatPath"); if (!string.IsNullOrEmpty(own) && File.Exists(own)) return own;
                return Path.Combine(PatDir, Program.IsWindows ? "pat.exe" : "pat");
            }
        }
        // 3.77.0: SHARES mail has a call sign, password and mailbox of its own. While a SHARES session runs, its thread uses these.
        public class Box { public string Call, Pw, Dir, Ch; public bool Lsb, Auto; }
        public class NoTxException : Exception { public NoTxException(string m) : base(m) { } }
        // 3.84.0: another program has the radio. A call nobody clicked isn't made: it's tried again each minute.
        class PortBusyException : Exception { public PortBusyException(string m) : base(m) { } }
        static volatile Dictionary<string, object> portWait; public static Dictionary<string, object> PortWait { get { return portWait; } }   // the call that's waiting for the radio: who has it
        static string ConnName(string id) { return Connections.List().Where(c => Connections.S(c, "id") == id).Select(c => Connections.S(c, "name")).FirstOrDefault() ?? "the radio"; }
        static string BusyText(string conn) { var o = OtherPrograms.Name; return (o ?? "Another program") + " is using " + ConnName(conn); }
        // Takes the radio for a call, waiting while another program has it
        static void TakePort(DataLinks.PttOwner own, string conn)
        {
            string e = own.Hold(); if (e == null) return; if (!DataLinks.PttOwner.Busy(e)) { Log.Write("Connection " + ConnName(conn) + ": the radio's port didn't open: " + e); throw new NoTxException("The radio's port (" + own.Port + ") didn't open, so nothing was sent: " + e); }
            string said = null;
            try
            {
                while (true)
                {
                    string t = BusyText(conn); if (t != said) { said = t; portWait = new Dictionary<string, object> { { "text", t }, { "prog", OtherPrograms.Name ?? "" }, { "radio", ConnName(conn) } }; WlSession.Add("me", t + ". The call starts when the radio is free."); Changed("session"); if (box_ != null) Events.Publish(new Dictionary<string, object> { { "type", "shares" } }); }
                    for (int i = 0; i < 4; i++) { Thread.Sleep(250); CheckStop(); }
                    e = own.Hold(); if (e == null) break; if (!DataLinks.PttOwner.Busy(e)) throw new NoTxException("The radio's port didn't open, so nothing was sent: " + e);
                }
                WlSession.Add("me", ConnName(conn) + " is free."); Thread.Sleep(Devices.Fake ? 100 : 1000);
            }
            finally { portWait = null; Changed("session"); if (box_ != null) Events.Publish(new Dictionary<string, object> { { "type", "shares" } }); }
        }
        static void CheckPort(Dictionary<string, object> path) { var own = path.ContainsKey("conn") ? DataLinks.OwnerOf(Str(path, "conn")) : null; if (own == null || !own.Lazy) return; var e = own.Hold(); if (e == null) own.Free(); else if (DataLinks.PttOwner.Busy(e)) throw new PortBusyException(BusyText(Str(path, "conn")) + ", so the call waits."); }
        [ThreadStatic] static Box box_; [ThreadStatic] static bool txAny, byHand;
        static string ConfigPath { get { return Path.Combine(box_ != null ? box_.Dir : Dir, "pat-config.json"); } }
        static string MboxRoot { get { return Path.Combine(box_ != null ? box_.Dir : Dir, "mailbox"); } }
        static string ReviewDir { get { return Path.Combine(Dir, "review"); } }
        static string MetaPath { get { return Path.Combine(Dir, "meta.json"); } }
        public static string Call
        {
            get
            {
                if (box_ != null) return box_.Call;
                var c = (Settings.Get("wlCall") ?? "").Trim().ToUpperInvariant();
                if (c.Length == 0) c = (Station.Call() ?? "").Split('-')[0];
                return c;
            }
        }
        public static List<string> Tacticals { get { return (Settings.Get("wlTactical") ?? "").Split(new[] { ',', ' ', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToList(); } }
        public static string SendAs { get { var s = (Settings.Get("wlSendAs") ?? "").Trim().ToUpperInvariant(); return s.Length > 0 && (s == Call || Tacticals.Contains(s)) ? s : Call; } }
        public static int AutoMin { get { int m; return int.TryParse(Settings.Get("wlAuto"), out m) ? m : 15; } }
        static string BoxDir(string box) { return box == "review" ? ReviewDir : Path.Combine(MboxRoot, Call, box); }
        static readonly string[] Boxes = { "in", "review", "out", "sent", "archive" };
        static readonly object gate = new object(), sessGate = new object();
        static volatile bool busy; public static bool Busy { get { return busy; } } static string lastResult = "", lastPath = ""; static long lastRun, lastOk;
        static Timer timer;
        public static void Init()
        {
            try { foreach (var b in Boxes) if (Call.Length > 0) Directory.CreateDirectory(BoxDir(b)); } catch (Exception qx) { Noticed.Note(qx); }
            timer = new Timer(_ => { Auto(); ListenTick(); }, null, 90000, 60000); handTimer = new Timer(_ => HandOver(), null, 10000, 8000);
        }

        // ---- who holds the mailbox
        public static bool Remote { get { return Links.On && Links.NcIdPublic != null && Links.NcIdPublic != Links.MyIdPublic; } }
        public static bool Holder { get { return !Remote; } }

        // ---- meta: read marks, replies, who sent what for review, decline notes
        static Dictionary<string, object> meta;
        static Dictionary<string, object> Meta()
        {
            if (meta != null) return meta;
            try { meta = Program.Json.DeserializeObject(File.ReadAllText(MetaPath)) as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); }
            return meta = meta ?? new Dictionary<string, object>();
        }
        static void SaveMeta() { try { Directory.CreateDirectory(Dir); File.WriteAllText(MetaPath, Program.Json.Serialize(meta)); } catch (Exception ex) { Log.Write("Winlink: couldn't save the mailbox notes: " + ex.Message); } }
        static Dictionary<string, object> Sub(string k) { var m = Meta(); object v; if (!m.TryGetValue(k, out v) || !(v is Dictionary<string, object>)) m[k] = v = new Dictionary<string, object>(); return (Dictionary<string, object>)v; }
        static string Str(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null; }

        // ---- B2F message files: headers ("Key: value" lines), a blank line, the body, then any attached files.
        public class Msg { public Dictionary<string, List<string>> H = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase); public byte[] Body = new byte[0]; public List<Tuple<string, byte[]>> Files = new List<Tuple<string, byte[]>>(); public string Box, Mid; public DateTime Mtime;
            public string Get(string k) { List<string> l; return H.TryGetValue(k, out l) && l.Count > 0 ? l[0] : ""; }
            public List<string> All(string k) { List<string> l; return H.TryGetValue(k, out l) ? l : new List<string>(); } }
        static Encoding Latin1 { get { return Encoding.GetEncoding(28591); } }
        public static Msg Parse(byte[] data, bool full)
        {
            var m = new Msg(); int end = -1;
            for (int i = 0; i + 3 < data.Length; i++) if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) { end = i; break; }
            string head = Latin1.GetString(data, 0, end < 0 ? data.Length : end);
            foreach (var line in head.Split(new[] { "\r\n" }, StringSplitOptions.None))
            {
                int c = line.IndexOf(':'); if (c <= 0) continue;
                string k = line.Substring(0, c).Trim(), v = line.Substring(c + 1).Trim();
                List<string> l; if (!m.H.TryGetValue(k, out l)) m.H[k] = l = new List<string>(); l.Add(v);
            }
            if (!full || end < 0) return m;
            int pos = end + 4, blen; int.TryParse(m.Get("Body"), out blen);
            blen = Math.Max(0, Math.Min(blen, data.Length - pos)); m.Body = new byte[blen]; Array.Copy(data, pos, m.Body, 0, blen); pos += blen;
            var files = m.All("File");
            if (files.Count > 0) pos += 2;
            foreach (var f in files)
            {
                int sp = f.IndexOf(' '); int size; if (sp < 0 || !int.TryParse(f.Substring(0, sp), out size)) continue;
                size = Math.Max(0, Math.Min(size, data.Length - pos)); var b = new byte[size]; Array.Copy(data, pos, b, 0, size); pos += size + 2;
                m.Files.Add(Tuple.Create(DecodeWords(f.Substring(sp + 1)), b));
            }
            return m;
        }
        // =?charset?Q?...?= and =?charset?B?...?= words, as Winlink writes subjects and file names
        public static string DecodeWords(string s)
        {
            return System.Text.RegularExpressions.Regex.Replace(s ?? "", @"=\?([^?]+)\?([QqBb])\?([^?]*)\?=\s*", m =>
            {
                Encoding enc; try { enc = Encoding.GetEncoding(m.Groups[1].Value); } catch { enc = Latin1; }
                try
                {
                    if (m.Groups[2].Value.ToUpperInvariant() == "B") return enc.GetString(Convert.FromBase64String(m.Groups[3].Value));
                    var bytes = new List<byte>(); string q = m.Groups[3].Value.Replace('_', ' ');
                    for (int i = 0; i < q.Length; i++) { if (q[i] == '=' && i + 2 < q.Length) { bytes.Add(Convert.ToByte(q.Substring(i + 1, 2), 16)); i += 2; } else bytes.Add((byte)q[i]); }
                    return enc.GetString(bytes.ToArray());
                }
                catch { return m.Value; }
            });
        }
        static string BodyText(Msg m)
        {
            var ct = m.Get("Content-Type"); var cs = System.Text.RegularExpressions.Regex.Match(ct, @"charset=""?([\w-]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Encoding enc = Latin1; if (cs.Success) try { enc = Encoding.GetEncoding(cs.Groups[1].Value); } catch (Exception qx) { Noticed.Note(qx); }
            return enc.GetString(m.Body).Replace("\r\n", "\n");
        }
        static string Addr(string a) { a = (a ?? "").Trim(); if (a.StartsWith("SMTP:", StringComparison.OrdinalIgnoreCase)) return a.Substring(5); return a; }
        static string ToAddr(string a)
        {
            a = (a ?? "").Trim(); if (a.Length == 0) return a;
            if (a.EndsWith("@winlink.org", StringComparison.OrdinalIgnoreCase)) return a.Substring(0, a.Length - 12).ToUpperInvariant();
            if (a.Contains("@")) return "SMTP:" + a;
            return a.ToUpperInvariant();
        }
        static string NewMid()
        {
            const string b32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"; var r = new byte[12];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(r);
            return new string(r.Select(x => b32[x % 32]).ToArray());
        }
        static string QSubject(string s)
        {
            if (s.All(ch => ch >= 32 && ch < 127)) return s;
            var sb = new StringBuilder("=?ISO-8859-1?Q?");
            foreach (var b in Latin1.GetBytes(s)) { if (b == 32) sb.Append('_'); else if (b > 32 && b < 127 && b != '=' && b != '?' && b != '_') sb.Append((char)b); else sb.Append('=').Append(b.ToString("X2")); }
            return sb.Append("?=").ToString();
        }
        static byte[] Build(string mid, string from, IEnumerable<string> to, IEnumerable<string> cc, string subject, string body, List<Tuple<string, byte[]>> files = null, bool direct = false)
        {
            var bodyBytes = Latin1.GetBytes(System.Text.RegularExpressions.Regex.Replace(body ?? "", "\r?\n", "\r\n"));
            var h = new StringBuilder();
            h.Append("Mid: " + mid + "\r\n");
            h.Append("Body: " + bodyBytes.Length + "\r\n");
            h.Append("Content-Transfer-Encoding: 8bit\r\nContent-Type: text/plain; charset=ISO-8859-1\r\n");
            h.Append("Date: " + DateTime.UtcNow.ToString("yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + "\r\n");
            h.Append("From: " + from + "\r\n");
            h.Append("Mbo: " + Call + "\r\n");
            h.Append("Subject: " + QSubject(subject) + "\r\n");
            foreach (var t in to) h.Append("To: " + ToAddr(t) + "\r\n");
            foreach (var c in cc) h.Append("Cc: " + ToAddr(c) + "\r\n");
            if (files != null) foreach (var f in files) h.Append("File: " + f.Item2.Length + " " + QSubject(f.Item1) + "\r\n");
            if (direct) h.Append(DirectHeader + "\r\n");
            h.Append("Type: Private\r\n\r\n");
            var ms = new MemoryStream(); var hb = Latin1.GetBytes(h.ToString()); ms.Write(hb, 0, hb.Length); ms.Write(bodyBytes, 0, bodyBytes.Length);
            if (files != null && files.Count > 0) { ms.Write(new byte[] { 13, 10 }, 0, 2); foreach (var f in files) { ms.Write(f.Item2, 0, f.Item2.Length); ms.Write(new byte[] { 13, 10 }, 0, 2); } }
            return ms.ToArray();
        }
        static string FileOf(string box, string mid)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(mid ?? "", @"^[A-Za-z0-9_-]{1,40}$") || !IsBox(box)) throw new Exception("That message isn't in the mailbox.");
            return Path.Combine(BoxDir(box), mid + ".b2f");
        }
        static Msg Load(string box, string mid, bool full)
        {
            var f = FileOf(box, mid); if (!File.Exists(f)) throw new Exception("That message isn't in the mailbox any more.");
            var m = Parse(File.ReadAllBytes(f), full); m.Box = box; m.Mid = mid; m.Mtime = File.GetLastWriteTimeUtc(f); return m;
        }
        static long Ts(Msg m)
        {
            DateTime d; if (DateTime.TryParseExact(m.Get("Date"), "yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out d)) return (long)(d - new DateTime(1970, 1, 1)).TotalMilliseconds;
            return (long)(m.Mtime - new DateTime(1970, 1, 1)).TotalMilliseconds;
        }
        static Dictionary<string, object> Summary(Msg m)
        {
            var read = Sub("read"); var by = Sub("by"); var note = Sub("note"); var replies = Sub("replies");
            return new Dictionary<string, object> { { "mid", m.Mid }, { "box", m.Box }, { "from", Addr(m.Get("From")) }, { "to", m.All("To").Select(Addr).ToList() }, { "cc", m.All("Cc").Select(Addr).ToList() },
                { "subject", DecodeWords(m.Get("Subject")) }, { "ts", Ts(m) }, { "size", m.Get("Body") }, { "files", m.All("File").Count },
                { "unread", m.Box == "in" && !read.ContainsKey(m.Mid) }, { "by", Str(by, m.Mid) }, { "note", Str(note, m.Mid) }, { "replies", replies.ContainsKey(m.Mid) ? replies[m.Mid] : null } };
        }

        // ---- reading chips and reply claims (kept by the mailbox holder, sent to every linked station)
        class Claim { public string Id, Name; public DateTime Last; }
        static readonly Dictionary<string, Claim> claims = new Dictionary<string, Claim>();
        static readonly Dictionary<string, Dictionary<string, Claim>> readers = new Dictionary<string, Dictionary<string, Claim>>();
        const int ClaimMinutes = 10;
        static void Prune()
        {
            foreach (var k in claims.Where(x => (Mono.Utc - x.Value.Last).TotalMinutes > ClaimMinutes).Select(x => x.Key).ToList()) { Log.Write("Winlink: " + claims[k].Name + "'s reply claim lapsed (" + ClaimMinutes + " quiet minutes)"); claims.Remove(k); }
            foreach (var r in readers.Values) foreach (var k in r.Where(x => (Mono.Utc - x.Value.Last).TotalSeconds > 75).Select(x => x.Key).ToList()) r.Remove(k);
            foreach (var k in readers.Where(x => x.Value.Count == 0).Select(x => x.Key).ToList()) readers.Remove(k);
        }
        public static Dictionary<string, object> Presence()
        {
            lock (gate)
            {
                Prune();
                return new Dictionary<string, object> {
                    { "claims", claims.ToDictionary(x => x.Key, x => (object)new Dictionary<string, object> { { "id", x.Value.Id }, { "name", x.Value.Name }, { "since", (long)(x.Value.Last - new DateTime(1970, 1, 1)).TotalMilliseconds } }) },
                    { "readers", readers.ToDictionary(x => x.Key, x => (object)x.Value.Values.Select(c => (object)new Dictionary<string, object> { { "id", c.Id }, { "name", c.Name } }).ToList()) } };
            }
        }
        // Something changed: tell this station's windows and the linked stations.
        static void Changed(string what) { var keep = box_; box_ = null; try { Changed_(what); } finally { box_ = keep; } }
        static void Changed_(string what)
        {
            var st = Presence(); st["what"] = what; st["holder"] = Links.MyNamePublic;
            Events.Publish(new Dictionary<string, object> { { "type", "wl" }, { "state", st } });
            if (Links.On) Links.ShareWlState(st);
        }
        // From a linked the Control Station: its state, for this station's windows
        public static void OnRemoteState(Dictionary<string, object> st) { Events.Publish(new Dictionary<string, object> { { "type", "wl" }, { "state", st }, { "remote", true } }); }

        // ---- the operations (the same for this station's windows and for linked stations through the links)
        public static object Handle(string op, Dictionary<string, object> a, string fromId, string fromName)
        {
            bool local = fromId == Links.MyIdPublic;
            switch (op)
            {
                case "status": return Status();
                case "list":
                    {
                        string box = Str(a, "box") ?? "in"; if (!IsBox(box)) throw new Exception("No such folder.");
                        var list = new List<object>();
                        lock (gate)
                        {
                            var dir = BoxDir(box);
                            if (Directory.Exists(dir))
                                foreach (var f in Directory.GetFiles(dir, "*.b2f"))
                                    try { var m = Parse(File.ReadAllBytes(f), false); m.Box = box; m.Mid = Path.GetFileNameWithoutExtension(f); m.Mtime = File.GetLastWriteTimeUtc(f); list.Add(WithFiled(Summary(m))); } catch (Exception qx) { Noticed.Note(qx); }
                        }
                        var counts = Boxes.Concat(Sub("folders").Keys).ToDictionary(b => b, b => (object)Count(b));
                        counts["unread"] = UnreadCount();
                        return new Dictionary<string, object> { { "box", box }, { "list", list.Cast<Dictionary<string, object>>().OrderByDescending(x => (long)x["ts"]).Cast<object>().ToList() }, { "counts", counts }, { "presence", Presence() } };
                    }
                case "get":
                    {
                        var m = Load(Str(a, "box"), Str(a, "mid"), true); var s = WithFiled(Summary(m));
                        s["body"] = BodyText(m); s["fileNames"] = m.Files.Select(f => (object)new Dictionary<string, object> { { "name", f.Item1 }, { "size", f.Item2.Length } }).ToList();
                        if (m.Box == "in") lock (gate) { var read = Sub("read"); if (!read.ContainsKey(m.Mid)) { read[m.Mid] = Jobs.Now(); SaveMeta(); } }
                        // the replies to it, in order
                        var rep = new List<object>();
                        var ids = (s["replies"] as System.Collections.IEnumerable)?.Cast<object>().Select(x => Convert.ToString(x)).ToList() ?? new List<string>();
                        foreach (var id in ids) foreach (var b in new[] { "sent", "out", "review", "archive" }) { try { if (File.Exists(FileOf(b, id))) { var r = Load(b, id, true); var rs = Summary(r); rs["body"] = BodyText(r); rep.Add(rs); break; } } catch (Exception qx) { Noticed.Note(qx); } }
                        s["thread"] = rep; if (m.Box == "review") { s["finds"] = MsgCheck.Find(s["subject"] + "\n" + s["body"]); s["cant"] = Operator.CantApprove(Str(HeldOf(m.Mid), "need")) ?? ""; }
                        return s;
                    }
                case "reading":
                    {
                        string mid = Str(a, "mid"); bool open = Str(a, "open") != "False" && Str(a, "open") != "false";
                        lock (gate) { Dictionary<string, Claim> r; if (!readers.TryGetValue(mid ?? "", out r)) readers[mid ?? ""] = r = new Dictionary<string, Claim>(); if (open) r[fromId] = new Claim { Id = fromId, Name = fromName, Last = DateTime.UtcNow }; else r.Remove(fromId); }
                        Changed("reading"); return Presence();
                    }
                case "claim":
                    {
                        string mid = Str(a, "mid"); if (string.IsNullOrEmpty(mid)) throw new Exception("Which message?");
                        lock (gate)
                        {
                            Prune(); Claim c;
                            if (claims.TryGetValue(mid, out c) && c.Id != fromId) throw new Exception(c.Name + " is replying to this message. You can reply once theirs is sent, or after " + ClaimMinutes + " quiet minutes.");
                            claims[mid] = new Claim { Id = fromId, Name = fromName, Last = DateTime.UtcNow };
                        }
                        Changed("claim"); return Presence();
                    }
                case "touch": { string mid = Str(a, "mid"); lock (gate) { Claim c; if (claims.TryGetValue(mid ?? "", out c) && c.Id == fromId) c.Last = DateTime.UtcNow; } return Presence(); }
                case "release":
                    {
                        string mid = Str(a, "mid"); bool force = Str(a, "force") == "True" || Str(a, "force") == "true";
                        lock (gate) { Claim c; if (claims.TryGetValue(mid ?? "", out c) && (c.Id == fromId || (force && local && Links.IAmNcPublic))) claims.Remove(mid); }
                        Changed("claim"); return Presence();
                    }
                case "compose":
                    {
                        var to = Split(Str(a, "to")); var cc = Split(Str(a, "cc")); string subject = (Str(a, "subject") ?? "").Trim(), body = Str(a, "body") ?? "", replyTo = Str(a, "replyTo");
                        if (to.Count == 0) throw new Exception("Who is it to?"); if (subject.Length == 0) throw new Exception("Give it a subject."); if (subject.Length > 128) throw new Exception("The subject is too long (128 characters at most)."); bool direct = Yes(a, "direct"); if (direct) CheckDirect(to, cc);
                        bool sup = local && Operator.Deny() != null, review = !local || sup;   // 3.77.0: written by Support: a radio operator sends it. From a linked station: The Control Station reviews it first
                        string from = local ? (Str(a, "from") ?? SendAs).ToUpperInvariant() : SendAs;
                        if (local && from != Call && !Tacticals.Contains(from)) throw new Exception(from + " isn't this station's callsign or one of its tactical addresses.");
                        string mid = Str(a, "mid") ?? "", held = Str(a, "need") ?? ""; if (local || !System.Text.RegularExpressions.Regex.IsMatch(mid, "^[A-Z0-9]{12}$") || new[] { "review", "out", "sent" }.Any(x => File.Exists(FileOf(x, mid)))) mid = NewMid();   // a held message handed on keeps its number, so its form still follows it
                        // 3.27: attachments (an ICS form from the ICS forms page), base64, 120 KB in all
                        var files = new List<Tuple<string, byte[]>>(); long fsz = 0;
                        if (a != null && a.ContainsKey("files") && a["files"] is System.Collections.IEnumerable)
                            foreach (var fo in ((System.Collections.IEnumerable)a["files"]).OfType<Dictionary<string, object>>())
                            {
                                var nm = System.Text.RegularExpressions.Regex.Replace(Str(fo, "name") ?? "file", @"[^A-Za-z0-9._ -]", "_"); var data = Convert.FromBase64String(Str(fo, "b64") ?? "");
                                fsz += data.Length; if (fsz > 120000) throw new Exception("Attachments are limited to 120 KB: Winlink by radio is slow.");
                                files.Add(Tuple.Create(nm, data));
                            }
                        lock (gate)
                        {
                            if (!string.IsNullOrEmpty(replyTo)) { Claim c; if (claims.TryGetValue(replyTo, out c) && c.Id != fromId) throw new Exception(c.Name + " is replying to this message."); }
                            Directory.CreateDirectory(BoxDir(review ? "review" : "out"));
                            File.WriteAllBytes(FileOf(review ? "review" : "out", mid), Build(mid, from, to, cc, subject, body, files, direct));
                            string who = Str(a, "who") ?? (local ? Operator.Who : ""); Sub("by")[mid] = fromName; if (who.Length > 0) Sub("who")[mid] = who; if (!string.IsNullOrEmpty(Str(a, "reason"))) Sub("reason")[mid] = Str(a, "reason"); if (held.Length > 0) Sub("held")[mid] = new Dictionary<string, object> { { "need", held }, { "at", Str(a, "at") ?? "" } };
                            if (!string.IsNullOrEmpty(replyTo))
                            {
                                var rp = Sub("replies"); var l = (rp.ContainsKey(replyTo) ? (rp[replyTo] as System.Collections.IEnumerable)?.Cast<object>().ToList() : null) ?? new List<object>(); l.Add(mid); rp[replyTo] = l;
                                claims.Remove(replyTo);
                            }
                            SaveMeta();
                        }
                        Log.Write("Winlink: " + fromName + (review ? " sent a message for review: " : " put a message in the outbox: ") + subject);
                        if (!string.IsNullOrEmpty(Str(a, "reason"))) OpLog.Add("flag", "Submitted a flagged message. Reason: " + Str(a, "reason"), 0, "", Str(a, "who") ?? fromName);
                        Changed("compose");
                        if (!review && !direct) Kick();
                        return new Dictionary<string, object> { { "mid", mid }, { "review", review } };
                    }
                case "approve":
                    {
                        if (!local) throw new Exception("Only the Control Station approves messages.");
                        string mid = Str(a, "mid"), no = Operator.CantApprove(Str(HeldOf(mid), "need")); if (no != null) throw new Exception(no); var m = Load("review", mid, true); bool life = Str(a, "life") == "True" || Str(a, "life") == "true";
                        string from = (Str(a, "from") ?? SendAs).ToUpperInvariant(); if (from != Call && !Tacticals.Contains(from)) from = SendAs;
                        lock (gate)
                        {
                            File.WriteAllBytes(FileOf("out", mid), Build(mid, from, m.All("To").Select(Addr), m.All("Cc").Select(Addr), DecodeWords(m.Get("Subject")), BodyText(m), m.Files));
                            File.Delete(FileOf("review", mid));
                        }
                        Log.Write("Winlink: approved a message from " + (Str(Sub("by"), mid) ?? "a linked station") + ": " + DecodeWords(m.Get("Subject")));
                        var fl = MsgCheck.Find(DecodeWords(m.Get("Subject")) + "\n" + BodyText(m)).Select(x => Str((Dictionary<string, object>)x, "t")).ToList(); lock (gate) { Sub("held").Remove(mid); SaveMeta(); }
                        OpLog.Add("approve", (life ? "Life safety: sent a message from " : "Approved a message from ") + (Str(Sub("who"), mid) ?? Str(Sub("by"), mid) ?? "a linked station") + (fl.Count > 0 ? ". Flagged: " + string.Join(", ", fl).ToLowerInvariant() : ""), 0, "");
                        Changed("approve"); if (life && NetUp && !busy) ThreadPool.QueueUserWorkItem(_ => { try { SendReceive("life safety"); } catch (Exception ex) { Log.Write("Winlink: " + ex.Message); } }); else Kick(); return "OK";
                    }
                case "decline":
                    {
                        if (!local) throw new Exception("Only the Control Station declines messages.");
                        string mid = Str(a, "mid"), why = (Str(a, "why") ?? "").Trim(), no = Operator.CantApprove(""); if (no != null) throw new Exception(no);
                        OpLog.Add("back", "Sent a message back to " + (Str(Sub("who"), mid) ?? Str(Sub("by"), mid) ?? "a linked station"), 0, "");
                        lock (gate) { Sub("held").Remove(mid); File.Move(FileOf("review", mid), FileOf("archive", mid)); Sub("note")[mid] = "Sent back" + (why.Length > 0 ? ": " + why : ""); SaveMeta(); }
                        Changed("decline"); return "OK";
                    }
                case "where":   // 3.73.0: which box each of these messages is in now, for the forms they carry
                    {
                        var res = new Dictionary<string, object>();
                        foreach (var mid in ((a["mids"] as System.Collections.IEnumerable) ?? new object[0]).Cast<object>().Select(x => Convert.ToString(x)).Take(100))
                            foreach (var box in new[] { "sent", "out", "review", "archive" }) { string f; try { f = FileOf(box, mid); } catch { break; } if (File.Exists(f)) { res[mid] = new Dictionary<string, object> { { "box", box }, { "at", (long)(File.GetLastWriteTimeUtc(f) - new DateTime(1970, 1, 1)).TotalMilliseconds } }; break; } }
                        return res;
                    }
                case "test": if (!local) throw new Exception("Test Winlink at the station that holds the mailbox."); return Test(Str(a, "step"));
                case "archive":
                case "delete":
                    {
                        string box = Str(a, "box"), mid = Str(a, "mid"); var f = FileOf(box, mid);
                        if (box == "review" && !local && Str(Sub("by"), mid) != fromName) throw new Exception("Only the Control Station or the station that sent it can remove it.");
                        if (box == "out" && busy) throw new Exception("A Winlink session is running; try again when it's done.");
                        if (box.StartsWith("f-")) { Unfile(mid, box, "archive", fromName, local); return "OK"; }
                        lock (gate) { if (op == "delete" && box == "archive") File.Delete(f); else { Directory.CreateDirectory(BoxDir("archive")); File.Move(f, FileOf("archive", mid)); } }
                        Changed("move"); return "OK";
                    }
                case "emptyArchive":   // 3.90.0: only what the person was shown, so mail archived meanwhile stays
                    {
                        if (!local) throw new Exception("Empty the Archive at the station that holds the mailbox."); int gone = 0;
                        lock (gate) foreach (var m in ((a.ContainsKey("mids") ? a["mids"] as System.Collections.IEnumerable : null) ?? new object[0]).Cast<object>().Select(x => Convert.ToString(x)).ToList()) { var f = FileOf("archive", m); if (File.Exists(f)) { File.Delete(f); gone++; } }
                        Log.Write("Winlink: emptied the Archive (" + gone + " message" + (gone == 1 ? "" : "s") + ")"); Changed("move"); return new Dictionary<string, object> { { "gone", gone } };
                    }
                case "toInbox":   // 3.46.3: out of the archive again
                    {
                        string mid = Str(a, "mid"); lock (gate) { Directory.CreateDirectory(BoxDir("in")); File.Move(FileOf("archive", mid), FileOf("in", mid)); }
                        Changed("move"); return "OK";
                    }
                case "folders": return FolderList();
                case "folderSave":
                    {
                        string id = Str(a, "id") ?? "", name = (Str(a, "name") ?? "").Trim(), share = Str(a, "share") ?? "none";
                        if (name.Length == 0 || name.Length > 40) throw new Exception("Give the folder a name, up to 40 characters.");
                        var fs = Sub("folders");
                        lock (gate)
                        {
                            if (fs.Values.OfType<Dictionary<string, object>>().Any(x => Str(x, "name").Equals(name, StringComparison.OrdinalIgnoreCase)) && !(id.Length > 0 && Str(fs[id] as Dictionary<string, object>, "name").Equals(name, StringComparison.OrdinalIgnoreCase))) throw new Exception("There's already a folder called " + name + ".");
                            if (id.Length == 0)
                            {
                                var slug = System.Text.RegularExpressions.Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-'); if (slug.Length == 0) slug = "folder";
                                id = "f-" + slug; for (int i = 2; fs.ContainsKey(id); i++) id = "f-" + slug + "-" + i;
                                fs[id] = new Dictionary<string, object> { { "name", name }, { "share", share }, { "owner", fromName }, { "ts", Jobs.Now() } };
                                Directory.CreateDirectory(BoxDir(id));
                            }
                            else
                            {
                                var f = fs.ContainsKey(id) ? fs[id] as Dictionary<string, object> : null; if (f == null) throw new Exception("No such folder.");
                                if (!local && Str(f, "owner") != fromName) throw new Exception("Only " + Str(f, "owner") + ", who made this folder, can change it.");
                                f["name"] = name; bool wasShared = Str(f, "share") != "none"; f["share"] = share;
                                if (!wasShared && share != "none") foreach (var mid in FiledIn(id)) ShareFiled(id, mid, false);
                            }
                            SaveMeta();
                        }
                        Changed("folders"); return FolderList();
                    }
                case "folderDel":
                    {
                        string id = Str(a, "id") ?? ""; var fs = Sub("folders");
                        lock (gate)
                        {
                            if (!fs.ContainsKey(id)) throw new Exception("No such folder.");
                            if (Count(id) > 0) throw new Exception("Move the messages out of the folder first.");
                            fs.Remove(id); try { Directory.Delete(BoxDir(id)); } catch (Exception qx) { Noticed.Note(qx); } SaveMeta();
                        }
                        Changed("folders"); return FolderList();
                    }
                case "fileTo":
                    {
                        string box = Str(a, "box"), mid = Str(a, "mid"), fid = Str(a, "folder") ?? "";
                        if (!Sub("folders").ContainsKey(fid)) throw new Exception("No such folder.");
                        if (box == "out" || box == "review") throw new Exception("Messages waiting to go out can't be filed; file them after they're sent.");
                        if (box.StartsWith("f-")) { var by0 = Str(Sub("filed")[mid] as Dictionary<string, object>, "by"); if (by0.Length > 0 && by0 != fromName && !(local && by0 == Links.MyNamePublic)) throw new Exception("Only " + by0 + ", who filed it, can move it."); }
                        lock (gate)
                        {
                            var src = FileOf(box, mid); Directory.CreateDirectory(BoxDir(fid)); File.Move(src, FileOf(fid, mid));
                            Sub("filed")[mid] = new Dictionary<string, object> { { "f", fid }, { "by", local ? Links.MyNamePublic : fromName }, { "at", Jobs.Now() } }; SaveMeta();
                        }
                        if (box.StartsWith("f-") && IsShared(box)) ShareFiled(box, mid, true);
                        if (IsShared(fid)) ShareFiled(fid, mid, false);
                        Changed("move"); return "OK";
                    }
                case "unfile": Unfile(Str(a, "mid"), Str(a, "folder"), Str(a, "to") ?? "in", fromName, local); return "OK";
                case "paths": return Paths();
                case "plan": return new Dictionary<string, object> { { "route", Route }, { "plan", Plan() }, { "asking", asking }, { "nextTry", nextTry } };
                case "route":
                    {
                        if (busy) return new Dictionary<string, object> { { "busy", true } };
                        var plan = Plan(); var first = plan.FirstOrDefault(c => (bool)c["auto"]) ?? plan.FirstOrDefault(c => Str(c, "kind") == "telnet" || Str(c, "kind") == "po");
                        if (first == null) { var rp = plan.Where(c => Str(c, "kind") != "telnet" && Str(c, "kind") != "po").Take(3).ToList(); if (rp.Count > 0) { asking = rp; Changed("ask"); } return new Dictionary<string, object> { { "ask", rp } }; }
                        ThreadPool.QueueUserWorkItem(_ => { try { SendReceive(fromName, Str(first, "path"), Str(first, "url"), Str(first, "gw")); attempt = 0; nextTry = 0; asking = null; } catch (Exception ex) { Log.Write("Winlink: " + ex.Message); } });
                        return new Dictionary<string, object> { { "started", true }, { "label", first["label"] } };
                    }
                case "askDismiss": asking = null; Changed("ask"); return "OK";
                case "mps": return Mps(Str(a, "act") ?? "list", Str(a, "call"));
                case "aprsVaraSetup": return new Dictionary<string, object> { { "message", RadioShare.SetupVara(Str(a, "open") != "False" && Str(a, "open") != "false") }, { "aprsShare", RadioShare.Status() } };
                case "aprsPause": { if (!RadioShare.Manual) throw new Exception("Only a hand-tuned radio needs this."); if (busy) throw new Exception("A Winlink session is running."); RadioShare.Pause(); return RadioShare.Status(); }
                case "aprsRetry": { if (busy) throw new Exception("A Winlink session is running."); var e = RadioShare.Retry(); if (e != null) throw new Exception(e); Changed("session"); return RadioShare.Status(); }
                case "file": { string nm; int i; int.TryParse(Str(a, "i"), out i); var data = File_(Str(a, "box"), Str(a, "mid"), i, out nm); if (data.Length > 200000) throw new Exception("That attachment is too big to pass over the links."); return new Dictionary<string, object> { { "name", nm }, { "b64", Convert.ToBase64String(data) } }; }
                case "direct": return DirectState();
                case "linkMail": if (!local || Operator.Deny() != null) throw new Exception("A radio operator at this station sends its mail."); return LinkMail(Str(a, "station"));
                case "listen": if (!local) throw new Exception("Only the operator at this station can turn that on or off."); return SetListen(a);
                case "testWay": return TestWay(Str(a, "path"));
                case "gateways": return Gateways(Str(a, "refresh") == "True" || Str(a, "refresh") == "true");
                case "gate": return GateFor(Str(a, "path"), Str(a, "url"));
                case "hold":   // 3.77.0: Hold for higher class: what's in the Outbox waits for someone whose license covers it
                    {
                        if (!local) throw new Exception("Only this station can hold its messages."); int n = 0; string need = Str(a, "need") ?? "", at = Str(a, "at") ?? ""; Directory.CreateDirectory(ReviewDir);
                        lock (gate) { var d = BoxDir("out"); if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d, "*.b2f")) { var id = Path.GetFileNameWithoutExtension(f); File.Move(f, FileOf("review", id)); Sub("held")[id] = new Dictionary<string, object> { { "need", need }, { "at", at } }; if (!Sub("who").ContainsKey(id) && Operator.In) Sub("who")[id] = Operator.Who; n++; } SaveMeta(); }
                        OpLog.Add("hold", "Held " + n + " message" + (n == 1 ? "" : "s") + " for " + (need.Length > 0 ? need + " class" : "an amateur frequency") + (at.Length > 0 ? " (" + at + ")" : ""), 0, ""); Changed("hold"); Links.StatusNow(); HandOver(); return new Dictionary<string, object> { { "held", n } };
                    }
                case "dontTx": if (local) OpLog.Add("dont", "Don't TX" + (string.IsNullOrEmpty(Str(a, "need")) ? "" : ": needs " + Str(a, "need") + " class") + (Str(a, "at") != null ? " (" + Str(a, "at") + ")" : ""), 0, ""); return "OK";
                case "connect":
                    {
                        bool any = local && (Str(a, "any") == "True" || Str(a, "any") == "true"); if (!local) { var g0 = GateFor(Str(a, "path"), Str(a, "url")); if (g0 != null) throw new Exception(GateText(g0)); }
                        string path = Str(a, "path") ?? "telnet", url = Str(a, "url"), gw = Str(a, "gw"); bool dir = Yes(a, "direct");   // 3.92.0: another station, not a gateway
                        if (dir) { gw = (gw ?? "").Trim().ToUpperInvariant(); if (!CallRx.IsMatch(gw)) throw new Exception("Type a callsign, like W7ABC or W7ABC-7."); if (License.Base(gw) == License.Base(Call) && gw == Call) throw new Exception("That's this station."); var pk = PathOf(path); if (Yes(pk, "cat") && !(url ?? "").Contains("freq=")) throw new Exception("Type the frequency you agreed on, in MHz."); }
                        if ((Str(a, "radioOnly") == "True" || Str(a, "radioOnly") == "true") && url != null && !url.Contains("radio_only")) url += (url.Contains("?") ? "&" : "?") + "radio_only=true";
                        if (busy) return new Dictionary<string, object> { { "busy", true } };
                        ThreadPool.QueueUserWorkItem(_ => { txAny = any; byHand = true; directCall = dir; try { SendReceive(fromName, path, url, gw); asking = null; attempt = 0; nextTry = 0; } catch (Exception ex) { Log.Write("Winlink: " + ex.Message); } finally { txAny = false; byHand = false; directCall = false; } });
                        return new Dictionary<string, object> { { "started", true } };
                    }
                case "stop":
                    if (!local) throw new Exception("Only the station running the Winlink session can stop it.");
                    return new Dictionary<string, object> { { "stopped", StopSession() } };
                case "closeOther":   // 3.84.0: close WSJT-X and call: the call is already waiting for the radio
                    {
                        if (!local) throw new Exception("Only the station with the radio can do that."); var w = portWait; if (w == null) return "OK"; if (Str(w, "prog").Length == 0) throw new Exception("Close the program that uses the radio. The call starts by itself after that.");
                        var why = OtherPrograms.Close(Str(w, "prog")); if (why != null) throw new Exception(why); return "OK";
                    }
                case "sendNow":
                    {
                        if (busy) return new Dictionary<string, object> { { "busy", true } };
                        ThreadPool.QueueUserWorkItem(_ => { try { SendReceive(fromName); } catch (Exception ex) { Log.Write("Winlink: " + ex.Message); } });
                        return new Dictionary<string, object> { { "started", true } };
                    }
            }
            throw new Exception("Unknown Winlink request.");
        }
        static List<string> Split(string s) { return (s ?? "").Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList(); }
        // ---- 3.35: your own folders. A shared folder's messages are copied to linked CommsUnits (over the link, never by
        // radio); everyone can add to it, and only the station that filed a message can take it out.
        static bool IsBox(string box) { return Boxes.Contains(box) || (box != null && box.StartsWith("f-") && Sub("folders").ContainsKey(box)); }
        static bool IsShared(string fid) { var f = Sub("folders").ContainsKey(fid ?? "") ? Sub("folders")[fid] as Dictionary<string, object> : null; return f != null && Str(f, "share") != "none" && Str(f, "share").Length > 0; }
        static IEnumerable<string> FiledIn(string fid) { var d = BoxDir(fid); return Directory.Exists(d) ? Directory.GetFiles(d, "*.b2f").Select(Path.GetFileNameWithoutExtension).ToList() : new List<string>(); }
        static object FolderList()
        {
            return Sub("folders").Select(kv => { var f = kv.Value as Dictionary<string, object>; return (object)new Dictionary<string, object> { { "id", kv.Key }, { "name", Str(f, "name") }, { "share", Str(f, "share") }, { "owner", Str(f, "owner") }, { "from", Str(f, "from") }, { "count", Count(kv.Key) } }; })
                .OrderBy(x => Str((Dictionary<string, object>)x, "name")).ToList();
        }
        static void Unfile(string mid, string fid, string to, string fromName, bool local)
        {
            if (string.IsNullOrEmpty(mid) || string.IsNullOrEmpty(fid) || !Sub("folders").ContainsKey(fid)) throw new Exception("No such message in that folder.");
            var rec = Sub("filed").ContainsKey(mid) ? Sub("filed")[mid] as Dictionary<string, object> : null; string by = Str(rec, "by");
            string me = local ? Links.MyNamePublic : fromName;
            if (by.Length > 0 && by != me && !(local && by == fromName)) throw new Exception("Only " + by + ", who filed it, can take it out of the folder.");
            if (to != "in" && to != "archive") to = "in";
            lock (gate) { var src = FileOf(fid, mid); if (File.Exists(src)) { Directory.CreateDirectory(BoxDir(to)); var dst = FileOf(to, mid); if (File.Exists(dst)) File.Delete(src); else File.Move(src, dst); } Sub("filed").Remove(mid); SaveMeta(); }
            if (IsShared(fid)) ShareFiled(fid, mid, true, by);
            Changed("move");
        }
        static void ShareFiled(string fid, string mid, bool removed, string byWas = null)
        {
            try
            {
                var f = Sub("folders")[fid] as Dictionary<string, object>; var rec = Sub("filed").ContainsKey(mid) ? Sub("filed")[mid] as Dictionary<string, object> : null;
                string b64 = null;
                if (!removed) { var raw = File.ReadAllBytes(FileOf(fid, mid)); if (raw.Length > 512 * 1024) { Log.Write("Winlink folders: " + mid + " is over 512 KB, so it isn't shared"); return; } b64 = Convert.ToBase64String(raw); }
                Links.ShareWlFile(new Dictionary<string, object> { { "fid", fid }, { "fname", Str(f, "name") }, { "share", Str(f, "share") }, { "mid", mid }, { "b64", b64 }, { "by", byWas ?? Str(rec, "by") }, { "at", rec != null ? rec["at"] : Jobs.Now() }, { "removed", removed } });
            }
            catch (Exception ex) { Log.Write("Winlink folders: couldn't share " + mid + ": " + ex.Message); }
        }
        // A filed message from a linked station.
        public static void OnSharedFile(Dictionary<string, object> d, string origin, string originName)
        {
            string share = Str(d, "share"), fid = Str(d, "fid"), mid = Str(d, "mid");
            if (string.IsNullOrEmpty(fid) || string.IsNullOrEmpty(mid) || !fid.StartsWith("f-") || mid.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Call.Length == 0) return;
            if (share != "all" && !share.Split(',').Contains(Links.MyIdPublic)) return;
            bool removed = Convert.ToString(d.ContainsKey("removed") ? d["removed"] : "") == "True";
            Log.Write("Winlink folders: " + (removed ? "taken out of" : "filed in") + " " + Str(d, "fname") + " by " + Str(d, "by") + " (from " + originName + ")");
            lock (gate)
            {
                var fs = Sub("folders");
                if (!fs.ContainsKey(fid)) fs[fid] = new Dictionary<string, object> { { "name", Str(d, "fname") }, { "share", share }, { "owner", originName }, { "from", originName }, { "ts", Jobs.Now() } };
                Directory.CreateDirectory(BoxDir(fid));
                var path = FileOf(fid, mid);
                if (removed) { var rec = Sub("filed").ContainsKey(mid) ? Sub("filed")[mid] as Dictionary<string, object> : null; if (rec == null || Str(rec, "by") == Str(d, "by")) { try { File.Delete(path); } catch (Exception qx) { Noticed.Note(qx); } Sub("filed").Remove(mid); } }
                else if (!File.Exists(path) && !string.IsNullOrEmpty(Str(d, "b64"))) { File.WriteAllBytes(path, Convert.FromBase64String(Str(d, "b64"))); Sub("filed")[mid] = new Dictionary<string, object> { { "f", fid }, { "by", Str(d, "by") }, { "at", d.ContainsKey("at") ? d["at"] : Jobs.Now() } }; }
                SaveMeta();
            }
            Changed("move");
        }
        static Dictionary<string, object> HeldOf(string mid) { return Sub("held").ContainsKey(mid ?? "") ? Sub("held")[mid] as Dictionary<string, object> : null; }
        // For linked stations: how many wait here for a higher class, and which one is enough for all of them
        public static Dictionary<string, object> HeldForLinks()
        {
            try { if (!Holder || !Directory.Exists(ReviewDir)) return null; var l = Directory.GetFiles(ReviewDir, "*.b2f").Select(f => Str(HeldOf(Path.GetFileNameWithoutExtension(f)), "need") ?? "").Where(x => x.Length > 0).ToList(); return l.Count == 0 ? null : new Dictionary<string, object> { { "n", l.Count }, { "need", l.OrderByDescending(HamBands.Rank).First() } }; } catch (Exception qx) { Noticed.Note(qx); return null; }
        }
        // Messages held here go to a Control Station whose operator may approve them
        static int handing; static Timer handTimer;
        static void HandOver()
        {
            if (!Remote || !Directory.Exists(ReviewDir) || Interlocked.Exchange(ref handing, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    int rank = Links.NcClass(); if (rank < -1) return;
                    foreach (var f in Directory.GetFiles(ReviewDir, "*.b2f"))
                    {
                        string mid = Path.GetFileNameWithoutExtension(f); var h = HeldOf(mid); if (h == null || HamBands.Rank(Str(h, "need")) > rank) continue; var m = Load("review", mid, true);
                        Links.WlCall("compose", new Dictionary<string, object> { { "mid", mid }, { "to", string.Join(" ", m.All("To").Select(Addr)) }, { "cc", string.Join(" ", m.All("Cc").Select(Addr)) }, { "subject", DecodeWords(m.Get("Subject")) }, { "body", BodyText(m) }, { "who", Str(Sub("who"), mid) ?? "" }, { "reason", Str(Sub("reason"), mid) ?? "" }, { "need", Str(h, "need") }, { "at", Str(h, "at") },
                            { "files", m.Files.Select(x => (object)new Dictionary<string, object> { { "name", x.Item1 }, { "b64", Convert.ToBase64String(x.Item2) } }).ToList() } });
                        lock (gate) { File.Move(f, FileOf("archive", mid)); Sub("note")[mid] = "Handed to the Control Station (" + Links.NcNamePublic + ")"; Sub("held").Remove(mid); SaveMeta(); } OpLog.Add("hold", "Handed a held message to the Control Station (" + Links.NcNamePublic + ")", 0, "");
                    }
                }
                catch (Exception ex) { Log.Write("Winlink: held messages stay here for now (" + ex.Message + ")"); } finally { handing = 0; }
            });
        }
        static Dictionary<string, object> WithFiled(Dictionary<string, object> s) { var mid0 = Str(s, "mid") ?? ""; if (Sub("link").ContainsKey(mid0)) s["link"] = Sub("link")[mid0]; if (Str(s, "box") == "out") try { if (IsDirect(FileOf("out", mid0))) s["direct"] = true; } catch (Exception qx) { Noticed.Note(qx); } if (Sub("who").ContainsKey(mid0)) s["who"] = Sub("who")[mid0]; if (Sub("reason").ContainsKey(mid0)) s["reason"] = Sub("reason")[mid0]; if (Sub("held").ContainsKey(mid0)) s["held"] = Sub("held")[mid0]; var rec = Sub("filed").ContainsKey(Str(s, "mid") ?? "") ? Sub("filed")[Str(s, "mid")] as Dictionary<string, object> : null; if (rec != null) { s["filedBy"] = Str(rec, "by"); s["filedAt"] = rec["at"]; } return s; }
        static int Count(string box) { try { var d = BoxDir(box); return Directory.Exists(d) ? Directory.GetFiles(d, "*.b2f").Length : 0; } catch { return 0; } }
        static int UnreadCount() { try { var read = Sub("read"); var d = BoxDir("in"); return Directory.Exists(d) ? Directory.GetFiles(d, "*.b2f").Count(f => !read.ContainsKey(Path.GetFileNameWithoutExtension(f))) : 0; } catch { return 0; } }

        static string WillGo()
        {
            try
            {
                var plan = Plan(); var a = plan.FirstOrDefault(c => (bool)c["auto"] && !(EffRoute == "ask" && !Program.Unattended && Str(c, "kind") != "telnet" && Str(c, "kind") != "po"));
                if (a != null) return Str(a, "label") + (Str(a, "dial").Length > 0 ? " (" + Str(a, "dial") + ")" : "");
                return plan.Count > 0 ? "" : "nothing: no way out right now";
            }
            catch { return ""; }
        }
        public static Dictionary<string, object> Status()
        {
            return new Dictionary<string, object> {
                { "call", Call }, { "tacticals", Tacticals }, { "sendAs", SendAs }, { "auto", AutoMin }, { "hasPassword", Winlink.HasPassword },
                { "pat", File.Exists(PatExe) }, { "patGone", !File.Exists(PatExe) && string.IsNullOrEmpty(Settings.Get("wlPatPath")) && !string.IsNullOrEmpty(Settings.Get("wlPatVer")) }, { "patPath", PatExe }, { "patVersion", Settings.Get("wlPatVer") ?? "" }, { "ownPat", !string.IsNullOrEmpty(Settings.Get("wlPatPath")) },
                { "busy", busy }, { "portWait", portWait }, { "lastRun", lastRun }, { "lastOk", lastOk }, { "lastResult", lastResult }, { "sessLog", WlSession.Lines() }, { "online", NetUp },
                { "holder", Links.MyNamePublic }, { "isNc", Links.IAmNcPublic }, { "ardop", Settings.Get("wlArdop") ?? "" }, { "paths", Paths() }, { "route", Route }, { "via", Via }, { "lastGws", LastGws(Paths()) }, { "approved", Settings.Get("wlApproved") ?? "" }, { "listen", ListenState() }, { "aprsShare", RadioShare.Status() },
                { "mps", Settings.Get("wlMps") == null ? null : Program.Json.DeserializeObject(Settings.Get("wlMps")) }, { "postOffice", Settings.Get("wlPostOffice") ?? "" },
                { "fixed", Program.Json.DeserializeObject(Settings.Get("wlFixed") ?? "{}") }, { "willGo", WillGo() }, { "asking", asking }, { "nextTry", nextTry }, { "nextCheck", NextCheck() }, { "timerNo", TimerBlock() }, { "lastPath", lastPath }, { "unattended", Program.Unattended }, { "counts", Boxes.ToDictionary(b => b, b => (object)Count(b)) }, { "unread", UnreadCount() }, { "outGw", OutForGateways() } };
        }

        // ---- settings (this station's own)
        public static Dictionary<string, object> Configure(Dictionary<string, object> b)
        {
            Func<string, string> S = k => Str(b, k);
            if (S("call") != null) { var c = S("call").Trim().ToUpperInvariant(); if (c.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(c, @"^[A-Z0-9]{3,7}$")) throw new Exception("The Winlink account is a callsign without an SSID, like WA7JH."); Settings.Set("wlCall", c); }
            if (S("tactical") != null) { var t = Split(S("tactical")).Select(x => x.ToUpperInvariant()).ToList(); foreach (var x in t) if (!Tacticals.Contains(x, StringComparer.OrdinalIgnoreCase) && (x.Length > 24 || !System.Text.RegularExpressions.Regex.IsMatch(x, @"^[A-Z]{3,}(-[A-Z0-9]+)?$"))) throw new Exception(x + " isn't a Winlink tactical address. Use 3 to 24 characters: at least 3 letters, then, if you like, a dash and letters or numbers, like KARS-EOC1."); /* 3.74.0: Winlink's own rule. One saved before stays. */ Settings.Set("wlTactical", string.Join(",", t)); }
            if (S("route") != null) Settings.Set("wlRoute", S("route") == "fixed" || S("route") == "ask" || S("route") == "radio" ? S("route") : "auto");
            if (S("via") != null)
            {
                var v = S("via"); if (v != "default" && v != "auto" && !Paths().Any(p => Str(p, "id") == v)) throw new Exception("That way out isn't set up any more.");
                Settings.Set("wlVia", v == "default" ? null : v); asking = null; nextTry = 0; attempt = 0; waitFrom = Jobs.Now(); if (Count("out") > 0) Kick();
            }
            if (S("sendAs") != null) Settings.Set("wlSendAs", S("sendAs").Trim().ToUpperInvariant());
            if (S("auto") != null) { int m; if (int.TryParse(S("auto"), out m) && m >= 0 && m <= 240 && m != AutoMin) { Settings.Set("wlAuto", m.ToString()); waitFrom = Jobs.Now(); } }
            if (S("aprsVara") != null) Settings.Set("wlAprsVara", S("aprsVara") == "True" || S("aprsVara") == "true" || S("aprsVara") == "1" ? "1" : null);
            if (S("aprsVaraFm") != null) { var fm = VaraCopy.NormFm(S("aprsVaraFm")); Settings.Set("wlAprsVaraFm", fm == "" ? null : fm); }
            if ((S("aprsVara") != null || S("aprsVaraFm") != null) && RadioShare.VaraOn && !RadioShare.InSession) ThreadPool.QueueUserWorkItem(_ => { try { RadioShare.Prepare(); } catch (Exception ex) { Log.Write("VARA FM for the APRS radio: " + ex.Message); } });   // ticking the box is the setup
            if (S("aprsVaraPort") != null) { int vp; if (S("aprsVaraPort").Trim().Length == 0) Settings.Set("wlAprsVaraPort", null); else if (int.TryParse(S("aprsVaraPort"), out vp) && vp > 1024 && vp < 65000) Settings.Set("wlAprsVaraPort", vp.ToString()); else throw new Exception("VARA's TCP port is a number like 8300."); }
            if (S("aprsShare") != null && KissTnc.Enabled && !RadioShare.CanTune && (S("aprsShare") == "True" || S("aprsShare") == "true" || S("aprsShare") == "1")) throw new Exception("CommsUnit can't tune a radio on a KISS TNC, so it can't share it with Winlink. A TNC connection carries one function.");
            if (S("aprsShare") != null) Settings.Set("wlAprsShare", S("aprsShare") == "True" || S("aprsShare") == "true" || S("aprsShare") == "1" ? "1" : null);
            if (S("aprsFreq") != null) { double f; if (S("aprsFreq").Trim().Length == 0) Settings.Set("wlAprsFreq", null); else if (double.TryParse(S("aprsFreq"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) && f >= 28 && f < 1300) Settings.Set("wlAprsFreq", f.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture)); else throw new Exception("The APRS frequency is in MHz, like 144.390."); }
            if (S("star") != null) { double m = Mhz(S("starDial")); var st = Stars; string sk = StarKey(S("star"), S("starKind"), m); if (S("starOn") == "true" || S("starOn") == "True") { if (m <= 0) throw new Exception("The list has no frequency for that gateway."); st.Add(sk); } else st.Remove(sk); Settings.Set("wlStars", string.Join("\n", st)); }
            if (S("approved") != null)
            {
                var bad = S("approved").Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(t => { double f; return !double.TryParse(t.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) || f < 1 || f > 3000; }).ToList();
                if (bad.Count > 0) throw new Exception("Approved frequencies are in MHz, like 145.050. These aren't: " + string.Join(", ", bad));
                Settings.Set("wlApproved", S("approved").Trim());
            }
            if (S("postOffice") != null) { var po = S("postOffice").Trim(); if (po.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(po, @"^[A-Za-z0-9.\-]+:\d{2,5}$")) throw new Exception("The post office address is host:port, like 10.0.0.5:8772."); Settings.Set("wlPostOffice", po.Length > 0 ? po : null); }
            if (S("fixedPath") != null) Settings.Set("wlFixed", Program.Json.Serialize(new Dictionary<string, object> { { "path", S("fixedPath") }, { "gw", (S("fixedGw") ?? "").Trim().ToUpperInvariant() }, { "dial", (S("fixedDial") ?? "").Trim() } }));
            if (S("ardop") != null) { var ad = S("ardop").Trim(); if (ad.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(ad, @"^[A-Za-z0-9.\-]+:\d{2,5}$")) throw new Exception("The ARDOP modem address is host:port, like 127.0.0.1:8515."); Settings.Set("wlArdop", ad.Length > 0 ? ad : null); }
            if (S("patPath") != null) { var p = S("patPath").Trim(); if (p.Length > 0 && !File.Exists(p)) throw new Exception("There's no file at " + p + "."); Settings.Set("wlPatPath", p.Length > 0 ? p : null); }
            try { foreach (var x in Boxes) Directory.CreateDirectory(BoxDir(x)); } catch (Exception qx) { Noticed.Note(qx); }
            Changed("settings");
            return Status();
        }

        // ---- Pat: download the newest Windows build from its GitHub releases
        static int patBusy;
        // 3.74.0: Update everything, and building the Go-kit, bring Pat up to date too. Downloads only when there's a newer one.
        public static string UpdatePat() { if (!string.IsNullOrEmpty(Settings.Get("wlPatPath"))) return "Your own copy of Pat is used, so it isn't updated."; onlyNewer = true; try { return InstallPat(); } finally { onlyNewer = false; } }
        [ThreadStatic] static bool onlyNewer;
        public static string InstallPat()
        {
            if (Interlocked.CompareExchange(ref patBusy, 1, 0) != 0) throw new Exception("Pat is already downloading.");
            try { return InstallPatOnce(); } finally { patBusy = 0; }
        }
        static string InstallPatOnce()
        {
            if (!Program.IsWindows) throw new Exception("CommsUnit downloads Pat on Windows. Elsewhere, choose your own pat program.");
            Directory.CreateDirectory(PatDir);
            var rq = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/la5nta/pat/releases/latest"); rq.UserAgent = "CommsUnit"; rq.Accept = "application/vnd.github+json"; rq.Timeout = 20000;
            string json; using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream())) json = sr.ReadToEnd();
            var rel = Program.Json.DeserializeObject(json) as Dictionary<string, object>; if (rel == null) throw new Exception("GitHub didn't describe Pat's release.");
            if (onlyNewer && File.Exists(PatExe) && Str(rel, "tag_name") == Settings.Get("wlPatVer")) return Str(rel, "tag_name");
            if (busy) throw new Exception("A Winlink session is running. Update Pat afterwards.");
            var assets = ((rel.ContainsKey("assets") ? rel["assets"] : null) as object[] ?? new object[0]).OfType<Dictionary<string, object>>().ToList();
            Func<Dictionary<string, object>, string> nm = x => (Str(x, "name") ?? "").ToLowerInvariant();
            var pick = assets.FirstOrDefault(x => nm(x).Contains("windows") && (nm(x).Contains("amd64") || nm(x).Contains("x86_64") || nm(x).Contains("64")) && nm(x).EndsWith(".zip"))
                    ?? assets.FirstOrDefault(x => nm(x).Contains("windows") && nm(x).EndsWith(".zip"));
            if (pick == null) throw new Exception("Pat's newest release (" + Str(rel, "tag_name") + ") has no Windows download. Choose a pat.exe you already have instead.");
            string zip = Path.Combine(PatDir, "pat.zip");
            var dq = (HttpWebRequest)WebRequest.Create(Str(pick, "browser_download_url")); dq.UserAgent = "CommsUnit"; dq.Timeout = 60000; dq.ReadWriteTimeout = 120000;
            using (var rs = dq.GetResponse()) using (var fs = File.Create(zip)) rs.GetResponseStream().CopyTo(fs);
            bool found = false;
            using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
                foreach (var e in z.Entries)
                    if (e.Name.Equals("pat.exe", StringComparison.OrdinalIgnoreCase)) { using (var src = e.Open()) using (var dst = File.Create(Path.Combine(PatDir, "pat.exe"))) src.CopyTo(dst); found = true; break; }
            try { File.Delete(zip); } catch (Exception qx) { Noticed.Note(qx); }
            if (!found) throw new Exception("Pat's download didn't contain pat.exe.");
            Settings.Set("wlPatVer", Str(rel, "tag_name") ?? "");
            Log.Write("Winlink: installed Pat " + Str(rel, "tag_name") + " (" + Str(pick, "name") + ")");
            Changed("pat"); return Str(rel, "tag_name");
        }

        // ---- a session: Pat sends the outbox and fetches new mail (phase 1: over the internet)
        internal static string Grid()
        {
            var p = Station.Pos(); if (p == null) return "";
            double lon = Convert.ToDouble(p["lon"]) + 180, lat = Convert.ToDouble(p["lat"]) + 90;
            var sb = new StringBuilder(); sb.Append((char)('A' + (int)(lon / 20))).Append((char)('A' + (int)(lat / 10)));
            lon %= 20; lat %= 10; sb.Append((int)(lon / 2)).Append((int)lat); lon %= 2; lat %= 1;
            sb.Append((char)('a' + (int)(lon * 12))).Append((char)('a' + (int)(lat * 24))); return sb.ToString();
        }
        // 3.75.0: the gateway list and pickup stations have a settings file of their own. They used the session's, and one of them
        // running during a session could take its password and modem away before Pat read them.
        static string QuickConfig { get { return Path.Combine(Dir, "config-list.json"); } }
        static void WriteConfig(string password, int agwChannel = 0, int varaPort = 8300, int agwPort = 0, bool ardop = false, string to = null, bool leaveMail = false)
        {
            Directory.CreateDirectory(Dir);
            var aux = box_ != null ? new List<object>() : Tacticals.Select(t => (object)t).ToList();
            var cfg = new Dictionary<string, object> { { "mycall", Call }, { "secure_login_password", password ?? "" }, { "auxiliary_addresses", aux }, { "locator", Grid() }, { "http_addr", "localhost:8099" },
                { "connect_aliases", new Dictionary<string, object> { { "telnet", "telnet://{mycall}:CMSTelnet@cms.winlink.org:8772/wl2k" } } }, { "motd", new List<object>() },
                // 3.25 radio paths: packet through Dire Wolf's AGW port on the data radio's own channel; VARA through
                // CommsUnit's pass-through (CommsUnit keys the radio), and ARDOP the same way (3.75.0)
                { "ax25", new Dictionary<string, object> { { "engine", "agwpe" } } },
                { "agwpe", new Dictionary<string, object> { { "addr", "127.0.0.1:" + (agwPort > 0 ? agwPort : Agw.Port > 0 ? Agw.Port : 8000) }, { "radio_port", agwChannel } } },
                { "varafm", new Dictionary<string, object> { { "addr", "127.0.0.1:" + varaPort }, { "ptt_ctrl", false } } },
                { "varahf", new Dictionary<string, object> { { "addr", "127.0.0.1:" + varaPort }, { "bandwidth", 2300 }, { "ptt_ctrl", false } } },
                { "ardop", new Dictionary<string, object> { { "addr", ardop ? "127.0.0.1:" + varaPort : ArdopAddr }, { "ptt_ctrl", false }, { "cwid_enabled", true } } } };
            if (leaveMail) cfg["auto_download_size_limit"] = 0;   // 3.85.0: Pat asks before each message; nobody answers, so after a minute it leaves them all at Winlink
            File.WriteAllText(to ?? ConfigPath, Program.Json.Serialize(cfg));
        }
        public static string ArdopAddr { get { var a = (Settings.Get("wlArdop") ?? "").Trim(); return a.Length > 0 ? a : "127.0.0.1:8515"; } }

        // ---- the ways out: the internet, and the radios set up in Configuration > Radios and feeds
        public static List<Dictionary<string, object>> Paths()
        {
            var l = new List<Dictionary<string, object>> { new Dictionary<string, object> { { "id", "telnet" }, { "kind", "telnet" }, { "name", "Internet" }, { "ready", NetUp } } };
            if (RadioShare.On && KissTnc.Enabled && RadioShare.CanTune)   // 3.33: a TNC on a radio CommsUnit tunes (TH-D74/D75)
                l.Add(new Dictionary<string, object> { { "id", "packet:aprs" }, { "kind", "packet" }, { "name", "Packet on " + Connections.AprsName }, { "ch", 0 }, { "ready", KissTnc.Current != null && AgwKiss.Port > 0 && Jobs.AprsCat != null },
                    { "aprs", true }, { "cat", true }, { "note", KissTnc.Current == null ? "Start the KISS TNC first." : Jobs.AprsCat == null ? "The radio's CAT port (" + KissTnc.TunePort + ") isn't open." : "" } });
            if (RadioShare.On && !KissTnc.Enabled)
                l.Add(new Dictionary<string, object> { { "id", "packet:aprs" }, { "kind", "packet" }, { "name", "Packet on " + Connections.AprsName }, { "ch", RadioShare.Channel }, { "ready", Jobs.TncRunning && RadioShare.CanTune },
                    { "aprs", true }, { "cat", RadioShare.CanTune }, { "note", !Jobs.TncRunning ? "Start APRS first." : !RadioShare.CanTune ? "The APRS radio needs CAT push to talk (Icom, Kenwood, Yaesu or AnyTone AT-D578) for CommsUnit to tune it." : "" } });
            if (RadioShare.VaraOn && !KissTnc.Enabled)
                l.Add(new Dictionary<string, object> { { "id", "varafm:aprs" }, { "kind", "varafm" }, { "name", "VARA FM on " + Connections.AprsName }, { "ready", RadioShare.CanTune && RadioShare.VaraReady }, { "aprs", true }, { "cat", RadioShare.CanTune },
                    { "note", !RadioShare.CanTune ? "The APRS radio needs CAT push to talk for CommsUnit to tune and key it." : !RadioShare.VaraReady ? "VARA FM isn't installed on this computer, or CommsUnit can't find it." : "" }, { "why", !RadioShare.CanTune ? "needs CAT push to talk" : "VARA FM not installed" } });
            int pk = 0;
            foreach (var c in Connections.List())
            {
                string id = Connections.S(c, "id"), nm = Connections.S(c, "name"); if (string.IsNullOrEmpty(nm)) nm = "Data radio";
                bool wl = Connections.HasFn(c, "winlink"), wlPk = wl && Connections.WlHas(c, "packet");
                int pagw; string pdet; bool prdy = DataLinks.PacketReady(id, out pagw, out pdet);   // 3.33: its own Dire Wolf; 3.37: or its KISS TNC
                if (wlPk && pagw > 0) l.Add(new Dictionary<string, object> { { "id", "packet:" + id }, { "kind", "packet" }, { "name", "Packet on " + nm }, { "ch", 0 }, { "agw", pagw }, { "ready", prdy }, { "conn", id }, { "cat", CanTuneConn(id) }, { "note", prdy ? "" : pdet } });
                foreach (var k in new[] { "fm", "hf", "ardop" })
                    if (wl && Connections.Has(c, k == "ardop" ? k : "vara" + k))
                    {
                        var v = DataLinks.Get(id + ":" + k); string kd = k == "ardop" ? k : "vara" + k;
                        l.Add(new Dictionary<string, object> { { "id", kd + ":" + id }, { "kind", kd }, { "name", (k == "ardop" ? "ARDOP" : "VARA " + k.ToUpper()) + " on " + nm }, { "ready", v != null && (v.OnDemand ? v.CanOpen : v.Ready) }, { "why", v != null && !v.CanOpen ? "not installed" : "not running" },
                            { "conn", id }, { "cat", CanTuneConn(id) }, { "licensed", v != null && v.Lic.StartsWith("Licensed") }, { "unlicensed", v != null && v.Lic.Contains("free (slower) mode") }, { "note", v == null ? "not started" : v.LastError.Length > 0 ? v.LastError : v.Detail ?? "" } });
                    }
            }
            try { l.AddRange(Lend.Paths()); } catch (Exception qx) { Noticed.Note(qx); }   // 3.77.0: radios linked stations share
            if (!string.IsNullOrEmpty(Settings.Get("wlPostOffice"))) l.Insert(1, new Dictionary<string, object> { { "id", "po" }, { "kind", "po" }, { "name", "Post office at " + Settings.Get("wlPostOffice") }, { "ready", true } });
            if (!string.IsNullOrEmpty(Settings.Get("wlArdop"))) l.Add(new Dictionary<string, object> { { "id", "ardop" }, { "kind", "ardop" }, { "name", "ARDOP modem at " + ArdopAddr }, { "ready", true } });
            return l;
        }
        static bool CanTuneConn(string connId) { var o = DataLinks.OwnerOf(connId); return o != null && o.CanTune; }
        static Dictionary<string, object> PathOf(string id) { return Paths().FirstOrDefault(p => Str(p, "id") == (id ?? "telnet")) ?? throw new Exception("That way out isn't set up any more."); }

        // ---- 3.27: run a short Pat command (gateway list, Message Pickup Stations) and get what it printed
        static string RunPat(string args, int ms)
        {
            WriteConfig(null, to: QuickConfig);
            var psi = new ProcessStartInfo(PatExe, "--config \"" + QuickConfig + "\" --mbox \"" + MboxRoot + "\" --mycall " + Call + " " + args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Dir };
            using (var p = Process.Start(psi))
            {
                var t = p.StandardError.ReadToEndAsync(); var o = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(ms)) { try { p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } throw new Exception("Pat took too long."); }
                var e = t.Result ?? "";
                if (p.ExitCode != 0 || o.StartsWith("ERROR")) throw new Exception(((o.StartsWith("ERROR") ? o : e).Trim().Split('\n').LastOrDefault() ?? "Pat failed.").Replace("ERROR: ", ""));
                return o;
            }
        }

        // ---- 3.73.0: Test Winlink, one step at a time. The login is a real one, through Pat with an empty mailbox of its own, so the
        // Outbox stays where it is. Winlink may hand over new mail during it: that goes to the Inbox, as always.
        static object Test(string step)
        {
            Func<bool, string, Dictionary<string, object>> R = (ok, say) => new Dictionary<string, object> { { "ok", ok }, { "say", say } };
            try
            {
                if (step == "call") return Call.Length == 0 ? R(false, "No callsign yet. Type it above and save.") : R(true, Call);
                if (step == "pat") { if (!File.Exists(PatExe)) return R(false, "Pat isn't here yet. Click Download Pat below."); var v = RunPat("version", 20000).Trim(); return R(true, v.Split('\n')[0].Trim()); }
                if (step == "password") { if (!Winlink.HasPassword) return R(false, "No password saved yet. Type it above and click Save password."); Winlink.StoredPassword(); return R(true, "Saved on this computer."); }
                if (step == "server")
                {
                    if (Net.OfflineMode) return R(false, "You're working offline. Click Online at the top to change that."); if (!NetUp) return R(false, "No internet right now. Radio still works.");
                    using (var c = new System.Net.Sockets.TcpClient()) { var ar = c.BeginConnect("cms.winlink.org", 8772, null, null); if (!ar.AsyncWaitHandle.WaitOne(10000)) return R(false, "Winlink's server didn't answer within 10 seconds. A firewall may be blocking port 8772."); c.EndConnect(ar); return R(true, "Winlink's server answers."); }
                }
                if (step == "login")
                {
                    if (busy) return R(false, "A Winlink session is running. Try again when it's done."); string pw = Winlink.StoredPassword(); if (pw == null) return R(false, "No password saved yet."); if (!NetUp) return R(false, "Needs the internet.");
                    string tmp = Path.Combine(Dir, "test-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp); busy = true; Changed("session");
                    try
                    {
                        WriteConfig(pw, leaveMail: true); string o, e2;
                        var psi = new ProcessStartInfo(PatExe, "--config \"" + ConfigPath + "\" --mbox \"" + tmp + "\" --mycall " + Call + " connect telnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true, WorkingDirectory = Dir };
                        using (var p = Process.Start(psi)) { p.StandardInput.Close(); var t = p.StandardError.ReadToEndAsync(); var so = p.StandardOutput.ReadToEndAsync(); if (!p.WaitForExit(150000)) { try { p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } return R(false, "Winlink didn't finish the login within 2 and a half minutes. Try again later."); } o = (so.Result ?? "") + "\n" + (t.Result ?? ""); e2 = p.ExitCode.ToString(); }
                        int got = 0; var ind = Path.Combine(tmp, Call, "in"); if (Directory.Exists(ind)) { Directory.CreateDirectory(BoxDir("in")); foreach (var f in Directory.GetFiles(ind, "*.b2f")) { var to = Path.Combine(BoxDir("in"), Path.GetFileName(f)); if (!File.Exists(to)) { File.Move(f, to); got++; } } }
                        if (got > 0) Changed("session"); Log.Write("Winlink: login test " + (e2 == "0" ? "passed" : "failed") + (got > 0 ? ", " + got + " received" : ""));
                        if (e2 == "0") return R(true, "Winlink accepts " + Call + "'s password." + (got > 0 ? " " + got + " new message" + (got == 1 ? " is" : "s are") + " in your Inbox: this version of Pat can't leave mail waiting." : " Any new mail is still waiting there."));
                        if (o.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0 && o.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0) return R(false, "Winlink didn't accept the password. Type it again above (capitals matter) and click Save password.");
                        return R(false, "The login didn't work: " + (o.Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.Length > 0 && !x.StartsWith("Exiting")) ?? "no reason given"));
                    }
                    finally { WriteConfig(null); busy = false; Changed("session"); try { if (Directory.Exists(tmp) && (!Directory.Exists(Path.Combine(tmp, Call, "in")) || Directory.GetFiles(Path.Combine(tmp, Call, "in")).Length == 0)) Directory.Delete(tmp, true); } catch (Exception qx) { Noticed.Note(qx); } }
                }
            }
            catch (Exception ex) { return R(false, Blocked(ex.Message) ?? ex.Message); }
            throw new Exception("Unknown test.");
        }

        // ---- Message Pickup Stations: the HF gateways that hold your mail when the internet is down (radio-only, the Hybrid network)
        public static Dictionary<string, object> Mps(string act, string call)
        {
            if (!File.Exists(PatExe)) throw new Exception("Download Pat first.");
            if (act == "add" || act == "clear")
            {
                if (!NetUp) throw new Exception("Changing your Message Pickup Stations needs the internet.");
                if (act == "add") { call = (call ?? "").Trim().ToUpperInvariant(); if (!System.Text.RegularExpressions.Regex.IsMatch(call, @"^[A-Z0-9]{3,7}$")) throw new Exception("A Message Pickup Station is a callsign without an SSID, like W7SRZ."); }
                RunPat("mps " + act + (act == "add" ? " " + call : ""), 60000);
                Log.Write("Winlink: Message Pickup Stations: " + (act == "add" ? "added " + call : "cleared"));
            }
            List<object> mine = null, hybrid = null; string err = null;
            if (NetUp)
            {
                try
                {
                    mine = RunPat("mps list", 60000).Split('\n').Select(l => l.Trim()).Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^[A-Z0-9]{3,7}(\s|$)") && !l.StartsWith("No ")).Select(l => (object)l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)[0]).Distinct().ToList();
                    Settings.Set("wlMps", Program.Json.Serialize(mine));
                }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    var hl = RunPat("mps list --all", 60000).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("mps callsign") && !l.StartsWith("No ")).Select(l => l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                        .Where(w => w.Length >= 1 && System.Text.RegularExpressions.Regex.IsMatch(w[0], @"^[A-Z0-9]{3,7}$")).Select(w => (object)new Dictionary<string, object> { { "call", w[0] }, { "fwd", w.Length > 1 ? w[1] : "" } }).ToList();
                    if (hl.Count > 0) { hybrid = hl; File.WriteAllText(Path.Combine(Dir, "hybrid.json"), Program.Json.Serialize(hl)); }
                }
                catch (Exception qx) { Noticed.Note(qx); }
            }
            if (mine == null) try { mine = ((object[])Program.Json.DeserializeObject(Settings.Get("wlMps") ?? "[]")).ToList(); } catch { mine = new List<object>(); }
            if (hybrid == null) hybrid = HybridList().Cast<object>().ToList();
            return new Dictionary<string, object> { { "mine", mine }, { "hybrid", hybrid.Count }, { "error", err }, { "online", NetUp } };
        }
        static List<Dictionary<string, object>> HybridList()
        {
            try { return ((System.Collections.IEnumerable)Program.Json.DeserializeObject(File.ReadAllText(Path.Combine(Dir, "hybrid.json")))).OfType<Dictionary<string, object>>().ToList(); }
            catch { return new List<Dictionary<string, object>>(); }
        }

        // ---- the gateway list (RMS gateways from Winlink, through Pat), kept for working offline
        static bool Voacap { get { return Devices.Fake ? Settings.Get("testVoacap") == "true" : Path.DirectorySeparatorChar == '\\' ? File.Exists(@"c:\itshfbc\bin_win\voacapw.exe") : new[] { "/usr/bin/voacapl", "/usr/local/bin/voacapl" }.Any(File.Exists); } }
        static string GwPath { get { return Path.Combine(Dir, "gateways.json"); } }
        static readonly object gwGate = new object();
        public static Dictionary<string, object> Gateways(bool refresh)
        {
            lock (gwGate)
            {
                Dictionary<string, object> cache = null;
                try { cache = Program.Json.DeserializeObject(File.ReadAllText(GwPath)) as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); }
                long ts = cache != null && cache.ContainsKey("ts") ? Convert.ToInt64(cache["ts"]) : 0;
                string err = null;
                // 3.85.0: with VOACAP on this computer, Pat works out how well each HF gateway should hear you this hour
                if (!refresh && cache != null && Voacap && File.Exists(PatExe) && Jobs.Now() - (cache.ContainsKey("qts") ? Convert.ToInt64(cache["qts"]) : 0) > 3600000L)
                    try { var list = FetchGateways(false); if (list.Count > 0) { cache["list"] = list; cache["qts"] = Jobs.Now(); File.WriteAllText(GwPath, Program.Json.Serialize(cache)); } } catch (Exception ex) { Log.Write("Winlink: couldn't work out the HF forecast: " + ex.Message); }
                if ((refresh || cache == null || Jobs.Now() - ts > 24 * 3600000L) && File.Exists(PatExe) && NetUp)
                {
                    try { var list = FetchGateways(refresh); cache = new Dictionary<string, object> { { "ts", Jobs.Now() }, { "qts", Jobs.Now() }, { "list", list } }; File.WriteAllText(GwPath, Program.Json.Serialize(cache)); }
                    catch (Exception ex) { err = ex.Message; Log.Write("Winlink: couldn't get the gateway list: " + ex.Message); }
                }
                else if (cache == null) err = !File.Exists(PatExe) ? "Download Pat first: it fetches the gateway list." : "No gateway list yet. It downloads the first time you're online.";
                var hist = Sub("gwHist"); var stars = Stars;
                var outl = new List<object>();
                if (cache != null && cache["list"] is System.Collections.IEnumerable)
                    foreach (var o in (System.Collections.IEnumerable)cache["list"]) { var g = o as Dictionary<string, object>; if (g == null) continue; var c = Str(g, "call") + "|" + Str(g, "kind"); g["hist"] = hist.ContainsKey(c) ? hist[c] : null; g["star"] = stars.Contains(StarKey(Str(g, "call"), Str(g, "kind"), Mhz(Str(g, "dial")))); outl.Add(g); }
                return new Dictionary<string, object> { { "ts", ts == 0 && cache != null ? cache["ts"] : (object)ts }, { "list", outl }, { "error", err }, { "voacap", Voacap } };
            }
        }
        // `pat rmslist -s` prints one channel a line: callsign [grid] distance azimuth modes dial-freq center-freq quality url
        static List<object> FetchGateways(bool force)
        {
            WriteConfig(null, to: QuickConfig);
            var psi = new ProcessStartInfo(PatExe, "--config \"" + QuickConfig + "\" --mbox \"" + MboxRoot + "\" rmslist -s" + (force ? " -d" : "")) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Dir };
            string outp, errp;
            using (var p = Process.Start(psi))
            {
                var t = p.StandardError.ReadToEndAsync(); outp = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(90000)) { try { p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } throw new Exception("Pat took too long to get the gateway list."); }
                errp = t.Result;
                if (p.ExitCode != 0) throw new Exception((errp ?? "").Trim().Split('\n').LastOrDefault() ?? "Pat couldn't get the gateway list.");
            }
            return ParseRmsList(outp);
        }
        public static List<object> ParseRmsList(string text)
        {
            var l = new List<object>();
            var re = new System.Text.RegularExpressions.Regex(@"^(\S+)\s+\[(.{0,6})\]\s+(\S*)\s+(\S*)\s+(.{15})\s+(.{14})\s+(.{14})\s+(\S+)\s+(\S+)\s*$");
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var m = re.Match(raw.TrimEnd('\r')); if (!m.Success || m.Groups[1].Value == "callsign") continue;
                string url = m.Groups[9].Value, scheme = url.Contains(":") ? url.Substring(0, url.IndexOf(':')).ToLowerInvariant() : "";
                string kind = scheme.StartsWith("ax25") ? "packet" : scheme == "varafm" ? "varafm" : scheme == "varahf" ? "varahf" : scheme == "ardop" ? "ardop" : scheme == "pactor" ? "pactor" : scheme;
                double dist; double.TryParse(m.Groups[3].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dist);
                l.Add(new Dictionary<string, object> { { "call", m.Groups[1].Value.Trim() }, { "grid", m.Groups[2].Value.Trim() }, { "km", dist }, { "az", m.Groups[4].Value.Trim() }, { "modes", m.Groups[5].Value.Trim() },
                    { "dial", m.Groups[6].Value.Trim() }, { "freq", m.Groups[7].Value.Trim() }, { "qual", m.Groups[8].Value.Trim() }, { "url", url }, { "kind", kind } });
            }
            return l;
        }
        // 3.46.3: the last gateway that worked on each radio, for the one-click Connect. Kept with its address, so the same
        // frequency is used again.
        static void LastGood(string pathId, string gw, string url, double mhz)
        {
            lock (gate) { Sub("lastGw")[pathId] = new Dictionary<string, object> { { "gw", gw }, { "url", url }, { "mhz", mhz }, { "at", Jobs.Now() } }; SaveMeta(); }
        }
        static Dictionary<string, object> LastGws(List<Dictionary<string, object>> paths)
        {
            var o = new Dictionary<string, object>(); Dictionary<string, object> last, hist;
            lock (gate) { last = new Dictionary<string, object>(Sub("lastGw")); hist = new Dictionary<string, object>(Sub("gwHist")); }
            foreach (var p in paths)
            {
                string id = Str(p, "id"), k = Str(p, "kind"); if (k == "telnet" || k == "po") continue;
                if (last.ContainsKey(id)) { o[id] = last[id]; continue; }
                // from before 3.46.3: the history by callsign, when there's one radio for that mode and one frequency in the list
                if (paths.Count(x => Str(x, "kind") == k) != 1) continue;
                var h = hist.Where(x => x.Key.EndsWith("|" + k) && x.Value is Dictionary<string, object> && ((Dictionary<string, object>)x.Value).ContainsKey("lastGood")).OrderByDescending(x => Convert.ToInt64(((Dictionary<string, object>)x.Value)["lastGood"])).Select(x => x.Key).FirstOrDefault();
                if (h == null) continue;
                string call = h.Substring(0, h.IndexOf('|')); var g = Cached().Where(x => Str(x, "call") == call && Str(x, "kind") == k).ToList();
                if (g.Select(x => Str(x, "url")).Distinct().Count() == 1) o[id] = new Dictionary<string, object> { { "gw", call }, { "url", Str(g[0], "url") }, { "mhz", Mhz(Str(g[0], "dial")) } };
            }
            return o;
        }
        static List<Dictionary<string, object>> cached = new List<Dictionary<string, object>>(); static DateTime cachedAt;
        static List<Dictionary<string, object>> Cached()   // the saved gateway list, without fetching it
        {
            try
            {
                var t = File.Exists(GwPath) ? File.GetLastWriteTimeUtc(GwPath) : DateTime.MinValue; if (t == cachedAt) return cached;
                var c = t == DateTime.MinValue ? null : Program.Json.DeserializeObject(File.ReadAllText(GwPath)) as Dictionary<string, object>;
                cached = c != null && c["list"] is System.Collections.IEnumerable ? ((System.Collections.IEnumerable)c["list"]).OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>(); cachedAt = t;
            }
            catch (Exception qx) { Noticed.Note(qx); }
            return cached;
        }
        static void History(string gw, bool ok, string how)
        {
            if (string.IsNullOrEmpty(gw)) return;
            lock (gate)
            {
                var h = Sub("gwHist"); var e = (h.ContainsKey(gw + "|" + how) ? h[gw + "|" + how] as Dictionary<string, object> : null) ?? new Dictionary<string, object>();
                Func<string, long> N = k => e.ContainsKey(k) ? Convert.ToInt64(e[k]) : 0;
                e[ok ? "ok" : "fail"] = N(ok ? "ok" : "fail") + 1; e["last"] = Jobs.Now(); e["lastOk"] = ok; e["how"] = how; if (ok) e["lastGood"] = Jobs.Now();
                h[gw + "|" + how] = e; SaveMeta();
            }
        }
        // ---- 3.26: how mail goes out. Automatic tries every way out in order (the internet, a post office, VHF/UHF gateways,
        // then HF), retrying on the next way each time; radio sessions with nobody at the controls only on frequencies the
        // operator approved. "Always use my post office" uses one way and gateway. "Ask me each time" sends by the internet
        // or a post office by itself and asks before any radio session.
        public static string Route { get { var r = Settings.Get("wlRoute"); return r == "fixed" || r == "ask" || r == "radio" ? r : "auto"; } }
        // 3.46.3: "Send/receive by" on the Winlink page, for everything: the button, new mail and the scheduled checks.
        // "default" follows How mail goes out; "auto"; "telnet"; "po"; or one radio, which waits for Connect.
        public static string Via
        {
            get { var v = Settings.Get("wlVia"); return string.IsNullOrEmpty(v) ? "default" : v == "auto" || v == "telnet" || v == "default" || Paths().Any(p => Str(p, "id") == v) ? v : "default"; }
        }
        static bool ViaRadio { get { var v = Via; return v != "default" && v != "auto" && v != "telnet" && v != "po"; } }
        static string EffRoute { get { return Via == "auto" ? "auto" : Route; } }
        static List<double> Approved()
        {
            var l = new List<double>();
            foreach (var t in (Settings.Get("wlApproved") ?? "").Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries)) { double f; if (double.TryParse(t.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) && f > 1 && f < 3000) l.Add(f); }
            return l;
        }
        // "145.050 MHz", "7.101.500 MHz", "145050" (kHz) to MHz
        public static double Mhz(string dial)
        {
            var t = System.Text.RegularExpressions.Regex.Replace(dial ?? "", @"[^0-9.]", ""); if (t.Length == 0) return 0;
            int i = t.IndexOf('.'); if (i >= 0) t = t.Substring(0, i + 1) + t.Substring(i + 1).Replace(".", "");
            double f; if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)) return 0;
            return f > 3000 ? f / 1000.0 : f;
        }
        // 3.74.0: starred gateways, one "CALL|kind|MHz" each. They come first in the list, and they're the ones CommsUnit may call by
        // itself. Frequencies typed in before 3.74 (wlApproved) still count.
        static HashSet<string> Stars { get { return new HashSet<string>((Settings.Get("wlStars") ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)); } }
        static string StarKey(string call, string kind, double mhz) { return (call ?? "").ToUpperInvariant() + "|" + kind + "|" + mhz.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture); }
        static bool Allowed(string call, string kind, string dial) { return IsApproved(dial) || Stars.Contains(StarKey(call, kind, Mhz(dial))); }
        static bool IsApproved(string dial) { double f = Mhz(dial); return f > 0 && Approved().Any(a => Math.Abs(a - f) < 0.0006); }
        static Dictionary<string, object> Cand(string path, string url, string gw, string label, bool auto, string dial, double km, string kind)
        {
            return new Dictionary<string, object> { { "path", path }, { "url", url }, { "gw", gw }, { "label", label }, { "auto", auto }, { "dial", dial ?? "" }, { "km", km }, { "kind", kind } };
        }
        public static List<Dictionary<string, object>> Plan()
        {
            var plan = new List<Dictionary<string, object>>();
            var paths = Paths().Where(x => !x.ContainsKey("manual") && !x.ContainsKey("far")).ToList();   // a radio tuned by hand needs someone there, and a linked station's radio is used only when it's picked
            string via = Via;
            if (via == "telnet") { if (NetUp) plan.Add(Cand("telnet", null, null, "Internet", true, null, 0, "telnet")); return plan; }
            if (via == "po") { var pp = paths.FirstOrDefault(x => Str(x, "id") == "po"); if (pp != null) plan.Add(Cand("po", null, null, Str(pp, "name"), true, null, 0, "po")); return plan; }
            if (ViaRadio) return plan;   // one radio picked: nothing goes by itself, Connect starts the session
            if (EffRoute == "fixed")
            {
                var f = Program.Json.DeserializeObject(Settings.Get("wlFixed") ?? "{}") as Dictionary<string, object>;
                var pid = Str(f, "path"); var p = paths.FirstOrDefault(x => Str(x, "id") == pid);
                if (p != null)
                {
                    string k = Str(p, "kind"), gwc = Str(f, "gw");
                    if (k == "telnet" || k == "po") plan.Add(Cand(pid, null, null, Str(p, "name"), k == "po" || NetUp, null, 0, k));
                    else if (!string.IsNullOrEmpty(gwc)) plan.Add(Cand(pid, (k == "packet" ? "ax25" : k) + ":///" + gwc, gwc, Str(p, "name") + ", " + gwc, Allowed(gwc, k, Str(f, "dial")), Str(f, "dial"), 0, k));
                }
                return plan;
            }
            foreach (var p in paths)
            {
                string k = Str(p, "kind");
                if (EffRoute == "radio" && (k == "telnet" || k == "po")) continue;   // 3.92.0: radio only
                if (k == "telnet" && NetUp) plan.Add(Cand("telnet", null, null, "Internet", true, null, 0, k));
                if (k == "po") plan.Add(Cand("po", null, null, Str(p, "name"), true, null, 0, k));
            }
            List<Dictionary<string, object>> gws;
            try { gws = ((System.Collections.IEnumerable)Gateways(false)["list"]).OfType<Dictionary<string, object>>().ToList(); } catch { gws = new List<Dictionary<string, object>>(); }
            foreach (var k in new[] { "packet", "varafm", "varahf", "ardop" })
                foreach (var p in paths.Where(x => Str(x, "kind") == k && !(x["ready"] is bool && !(bool)x["ready"])))
                {
                    Func<Dictionary<string, object>, double> score = g =>
                    {
                        var h = g.ContainsKey("hist") ? g["hist"] as Dictionary<string, object> : null; double sc = Convert.ToDouble(g.ContainsKey("km") ? g["km"] : 999);
                        if (h != null)
                        {
                            if (h.ContainsKey("lastOk") && h["lastOk"] is bool && (bool)h["lastOk"]) sc -= 500;
                            sc += 40 * (h.ContainsKey("fail") ? Convert.ToDouble(h["fail"]) : 0) - 20 * (h.ContainsKey("ok") ? Convert.ToDouble(h["ok"]) : 0);
                        }
                        if (Allowed(Str(g, "call"), k, Str(g, "dial"))) sc -= 2000;   // starred ones first
                        return sc;
                    };
                    foreach (var g in gws.Where(g => Str(g, "kind") == k).OrderBy(score).Take(3))
                    {
                        double km = Convert.ToDouble(g.ContainsKey("km") ? g["km"] : 0);
                        plan.Add(Cand(Str(p, "id"), Str(g, "url"), Str(g, "call"), Str(p, "name") + ", " + Str(g, "call"), Allowed(Str(g, "call"), k, Str(g, "dial")), Str(g, "dial"), km, k));
                    }
                }
            // 3.27: with no internet at all, the Hybrid network: radio-only to your Message Pickup Stations (or other Hybrid gateways)
            if (!NetUp)
            {
                var hyb = new HashSet<string>(HybridList().Select(h => Str(h, "call")));
                List<string> mps; try { mps = ((object[])Program.Json.DeserializeObject(Settings.Get("wlMps") ?? "[]")).Select(x => Convert.ToString(x)).ToList(); } catch { mps = new List<string>(); }
                foreach (var k in new[] { "varahf", "ardop", "varafm" })
                    foreach (var p in paths.Where(x => Str(x, "kind") == k && !(x["ready"] is bool && !(bool)x["ready"])))
                        foreach (var g in gws.Where(g => Str(g, "kind") == k && (hyb.Contains(Str(g, "call").Split('-')[0]) || mps.Contains(Str(g, "call").Split('-')[0])))
                                             .OrderBy(g => mps.Contains(Str(g, "call").Split('-')[0]) ? 0 : 1).ThenBy(g => Convert.ToDouble(g.ContainsKey("km") ? g["km"] : 999)).Take(2))
                        {
                            var u = Str(g, "url"); u += (u.Contains("?") ? "&" : "?") + "radio_only=true";
                            plan.Add(Cand(Str(p, "id"), u, Str(g, "call"), Str(p, "name") + ", " + Str(g, "call") + " (radio-only)", Allowed(Str(g, "call"), k, Str(g, "dial")), Str(g, "dial"), Convert.ToDouble(g.ContainsKey("km") ? g["km"] : 0), k));
                        }
            }
            return plan;
        }
        static int attempt; static long nextTry; static List<Dictionary<string, object>> asking;
        // 3.49.0: the timer ("Connect every" on the Winlink page). waitFrom restarts the wait when the interval or the way is
        // changed, so picking 15 minutes means in 15 minutes, not right away.
        static long waitFrom; static long upSince = Jobs.Now(), wall;
        static long NextCheck()
        {
            if (AutoMin <= 0) return 0;
            if (nextTry > 0 && !ViaRadio && OutForGateways() > 0) return nextTry;
            long from = Math.Max(lastRun, waitFrom); if (ViaRadio) from = Math.Max(from, upSince);
            return Math.Max(from + AutoMin * 60000L, nextTry);
        }
        // With one radio picked, the timer calls the last gateway that worked on it, and only on an approved frequency. Null when
        // it can; otherwise why it can't.
        static string RadioBlock(out string id, out string url, out string gw)
        {
            id = Via; url = gw = null; string pid = id; var paths = Paths(); var p = paths.FirstOrDefault(x => Str(x, "id") == pid);
            if (p == null) return "that radio isn't set up any more.";
            if (p.ContainsKey("manual")) return "this radio is tuned by hand."; if (p.ContainsKey("far")) return "it's a linked station's radio, so it's used only when you connect.";
            if (Route == "ask" && !Program.Unattended) return "you picked Automatic, ask before radio. To allow it, pick Automatic once.";
            object o; LastGws(paths).TryGetValue(id, out o); var g = o as Dictionary<string, object>;
            if (g == null || string.IsNullOrEmpty(Str(g, "url"))) return "no gateway has worked on this radio yet. Connect to one first.";
            url = Str(g, "url"); gw = Str(g, "gw"); double f = 0; try { if (g.ContainsKey("mhz")) f = Convert.ToDouble(g["mhz"], System.Globalization.CultureInfo.InvariantCulture); } catch (Exception qx) { Noticed.Note(qx); }
            var m = System.Text.RegularExpressions.Regex.Match(url, @"[?&]freq=([0-9.]+)"); double khz;   // what the session will really tune to
            if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out khz)) f = khz / 1000.0;
            if (f <= 0) return "CommsUnit doesn't know " + gw + "'s frequency. Pick a gateway from the list.";
            if (!Approved().Any(a => Math.Abs(a - f) < 0.0006) && !Stars.Contains(StarKey(gw, Str(p, "kind"), f))) return gw + " on " + f.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz isn't starred. Star it under Choose gateway to allow it.";
            if (p.ContainsKey("aprs") && RadioShare.Held != null) return "APRS is held off on that radio.";
            if (p["ready"] is bool && !(bool)p["ready"]) return "that radio isn't ready" + (string.IsNullOrEmpty(Str(p, "note")) ? "." : ": " + Str(p, "note"));
            return null;
        }
        static string TimerBlock() { try { string a, b, c; return AutoMin > 0 && ViaRadio ? RadioBlock(out a, out b, out c) : null; } catch { return null; } }
        static void RadioTimer()
        {
            string id, url, gw; if (RadioBlock(out id, out url, out gw) != null) return;
            nextTry = 0;
            try { SendReceive("schedule", id, url, gw); }
            catch (StoppedException) { }
            catch (PortBusyException ex) { if (lastResult != ex.Message) { Log.Write("Winlink: " + ex.Message); lastResult = ex.Message; Changed("session"); } return; }   // still due: tried again in a minute
            catch (Exception ex)   // one call each time round: no quick retries by radio
            {
                Log.Write("Winlink: the timer's call to " + gw + " didn't work (" + ex.Message + ")"); lastResult = Blocked(ex.Message) ?? ex.Message;
            }
            waitFrom = Jobs.Now(); Changed("session");
        }
        // Nobody clicked: the schedule, a retry, or new mail in the outbox.
        static void RouteSend(string why)
        {
            if (busy || ConnTest.ToneOn || !Holder || !File.Exists(PatExe) || !Winlink.HasPassword || Call.Length == 0) return;
            if (ViaRadio) { asking = null; if (why == "schedule") RadioTimer(); else nextTry = 0; return; }
            var plan = Plan();
            bool ask = EffRoute == "ask" && !Program.Unattended;
            var allowed = plan.Where(c => (bool)c["auto"] && !(ask && Str(c, "kind") != "telnet" && Str(c, "kind") != "po") && GateFor(Str(c, "path"), Str(c, "url")) == null).ToList();
            if (allowed.Count == 0)
            {
                if (OutForGateways() == 0) { nextTry = 0; return; }   // nothing waiting: just no check this time
                var radio = plan.Where(c => Str(c, "kind") != "telnet" && Str(c, "kind") != "po").Take(3).ToList();
                if (radio.Count > 0 && !Program.Unattended) { asking = radio; Log.Write("Winlink: no automatic way out for " + Count("out") + " message(s); asking which radio path to use"); Changed("ask"); }
                lastResult = "Waiting: no way out right now (no internet" + ", and no starred gateway to call by itself" + ")";
                nextTry = Jobs.Now() + 5 * 60000L; Changed("session"); return;
            }
            var pick = allowed[attempt % allowed.Count];
            try
            {
                SendReceive(why, Str(pick, "path"), Str(pick, "url"), Str(pick, "gw"));
                attempt = 0; nextTry = 0; asking = null;
            }
            catch (PortBusyException ex) { attempt++; nextTry = Jobs.Now() + 60000L; if (lastResult != ex.Message) { Log.Write("Winlink: " + ex.Message); lastResult = ex.Message; } Changed("session"); }   // another way next time, if there is one
            catch (StoppedException)   // stopped on purpose: no automatic retry until the next regular check
            {
                nextTry = Jobs.Now() + Math.Max(15, AutoMin) * 60000L; asking = null;
            }
            catch (Exception ex)
            {
                attempt++; nextTry = Jobs.Now() + Math.Min(15, 3 + 3 * attempt) * 60000L;
                string when = DateTime.Now.AddMilliseconds(nextTry - Jobs.Now()).ToString("HH:mm");
                Log.Write("Winlink: " + Str(pick, "label") + " didn't work (" + ex.Message + "); " + (allowed.Count > 1 ? "next try by " + Str(allowed[attempt % allowed.Count], "label") : "trying again") + " at " + when);
                lastResult = (Blocked(ex.Message) ?? ex.Message) + " Next try " + (allowed.Count > 1 ? "by " + Str(allowed[attempt % allowed.Count], "label") + " " : "") + "at " + when + ".";
                Changed("session");
            }
        }
        static void Kick() { if (AutoMin > 0 && Holder && !busy) ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(3000); try { RouteSend("outbox"); } catch (Exception ex) { Log.Write("Winlink: " + ex.Message); } }); }
        static void Auto()
        {
            try
            {
                long back = Mono.WentBack(ref wall);   // the clock was set back: the waits stay as long as they were
                if (back > 0) { if (nextTry > 0) nextTry -= back; if (waitFrom > 0) waitFrom -= back; if (lastRun > 0) lastRun -= back; upSince -= back; Changed("session"); }
                if (AutoMin <= 0 || !Holder || busy || !File.Exists(PatExe) || !Winlink.HasPassword || Call.Length == 0) return;
                bool retry = !ViaRadio && OutForGateways() > 0 && nextTry > 0 && Jobs.Now() >= nextTry;
                bool check = Jobs.Now() >= NextCheck();
                if (!retry && !check) return;
                RouteSend(retry ? "retry" : "schedule");
            }
            catch (Exception ex) { Log.Write("Winlink: " + ex.Message); }
        }
        // 3.46.2: Stop. Ends the session that's running: Pat is closed, the link signs off, and the radio goes back to its home
        // frequency the same way as after any session.
        class StoppedException : Exception { public StoppedException() : base("You ended the session.") { } }
        static volatile bool stopAsked; static Process patNow; static readonly object patGate = new object();
        static void CheckStop() { if (stopAsked) throw new StoppedException(); }
        public static bool StopSession()
        {
            lock (sessGate) { if (!busy) return false; stopAsked = true; }
            Log.Write("Winlink: session stopped by the operator"); try { WlSession.Add("me", "Stopping…"); } catch (Exception qx) { Noticed.Note(qx); }
            lock (patGate) { try { if (patNow != null && !patNow.HasExited) patNow.Kill(); } catch (Exception qx) { Noticed.Note(qx); } }
            Changed("session"); return true;
        }
        // After a stop: give the radio a moment to send its sign-off before it's tuned away.
        static void SignOff(string kind, Dictionary<string, object> path, VaraLink vara)
        {
            try
            {
                if (kind == "packet")
                {
                    Thread.Sleep(2500); var t = DataLinks.TncOf(Str(path, "conn")); var srv = path.ContainsKey("aprs") ? AgwKiss.Main : t == null ? null : t.Server;
                    if (srv != null) { for (int i = 0; i < 24 && srv.Closing; i++) Thread.Sleep(250); srv.DropClosing(); }
                }
                else if (vara != null) { vara.Hangup(); for (int i = 0; i < (kind == "ardop" ? 120 : 40) && vara.Connected; i++) Thread.Sleep(250); if (vara.Connected && kind == "ardop") vara.Send("ABORT"); Thread.Sleep(500); }
                else if (kind == "ardop")   // Pat's gone, so tell the modem itself
                {
                    var hp = ArdopAddr.Split(':');
                    using (var c = new TcpClient()) { var ar = c.BeginConnect(hp[0], int.Parse(hp[1]), null, null); if (ar.AsyncWaitHandle.WaitOne(2000) && c.Connected) { var b = Encoding.ASCII.GetBytes("ABORT\r"); c.GetStream().Write(b, 0, b.Length); Thread.Sleep(500); } }
                }
            }
            catch (Exception ex) { Log.Write("Winlink: signing off after Stop: " + ex.Message); }
        }
        // 3.77.0: a linked station borrows this one's radio: nothing here uses it meanwhile
        public static bool TakeRadio() { lock (sessGate) { if (busy) return false; busy = true; stopAsked = false; return true; } }
        public static void FreeRadio() { busy = false; Changed("session"); }
        static string KindName(string k) { return k == "varahf" ? "VARA HF" : k == "varafm" ? "VARA FM" : k == "ardop" ? "ARDOP" : k; }
        // where a radio that's tuned by hand is now, if it says
        static double DialMhz(Dictionary<string, object> path) { try { var own = path.ContainsKey("conn") ? DataLinks.OwnerOf(Str(path, "conn")) : null; if (own == null || own.Cat == null || (own.Proto != "icom" && own.Proto != "kenwood" && own.Proto != "yaesu") || own.Hold() != null) return 0; try { return own.Cat.ReadFreq(); } finally { own.Free(); } } catch (Exception qx) { Noticed.Note(qx); return 0; } }
        public static string GateText(Dictionary<string, object> g) { string w = Str(g, "why"); return w == "band" ? Str(g, "at") + " isn't an amateur frequency, so nothing was sent." : w == "class" ? Str(g, "at") + " needs " + Str(g, "need") + " class, and " + Operator.Name + " is " + Str(g, "cls") + ". Nothing was sent." : Str(g, "text"); }
        // For the window, before it connects: null, or what to ask
        static Dictionary<string, object> GateFor(string pathId, string url)
        {
            if (string.IsNullOrEmpty(pathId) || pathId == "telnet" || pathId == "po") return null; var path = PathOf(pathId); double f = 0; var m = System.Text.RegularExpressions.Regex.Match(url ?? "", @"[?&]freq=([0-9.]+)");
            if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)) f /= 1000; else f = DialMhz(path);
            return Operator.Gate(f, KindName(Str(path, "kind")));
        }
        // One SHARES call: one form (or none, for a test), one channel, on SHARES' own call sign and mailbox
        public static Dictionary<string, object> SharesSession(Box b, Tuple<string, string, string, string, List<Tuple<string, byte[]>>> m, string kind, string conn, string gw, double mhz, bool lsb)
        {
            // never on a frequency CommsUnit didn't set itself: a radio it can't tune could be anywhere
            if (!CanTuneConn(conn) && !(Devices.Fake && Settings.Get("sharesNoCat") == "true")) throw new NoTxException("The radio has to be one that CommsUnit can tune (CAT), so nothing was sent.");
            var own = DataLinks.OwnerOf(conn); if (lsb && !(own != null && own.Cat != null && own.Cat.CanMode) && !Devices.Fake) throw new NoTxException("The radio can't be put on lower sideband by CommsUnit, so nothing was sent. An Icom with CI-V can.");
            long run = lastRun, ok = lastOk; string res = lastResult, lp = lastPath; b.Lsb = lsb; box_ = b;
            try
            {
                foreach (var x in new[] { "in", "out", "sent", "archive" }) Directory.CreateDirectory(BoxDir(x)); foreach (var f in Directory.GetFiles(BoxDir("out"), "*.b2f")) File.Delete(f);
                if (m != null) { string mid = NewMid(); File.WriteAllBytes(FileOf("out", mid), Build(mid, Call, new[] { m.Item2 }, new string[0], m.Item3, m.Item4, m.Item5)); }
                return SendReceive("SHARES", kind + ":" + conn, (kind == "packet" ? "ax25" : kind) + ":///" + gw + "?freq=" + (mhz * 1000).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "the SHARES channel " + b.Ch);
            }
            finally { box_ = null; lastRun = run; lastOk = ok; lastResult = res; lastPath = lp; Changed("session"); }
        }
        public static List<object> SharesInbox(Box b)
        {
            box_ = b; try { var d = BoxDir("in"); return !Directory.Exists(d) ? new List<object>() : Directory.GetFiles(d, "*.b2f").Select(f => { var m = Parse(File.ReadAllBytes(f), false); m.Box = "in"; m.Mid = Path.GetFileNameWithoutExtension(f); m.Mtime = File.GetLastWriteTimeUtc(f); return Summary(m); }).OrderByDescending(x => (long)x["ts"]).Take(100).Cast<object>().ToList(); }
            catch (Exception qx) { Noticed.Note(qx); return new List<object>(); } finally { box_ = null; }
        }
        public static Dictionary<string, object> SharesRead(Box b, string mid) { box_ = b; try { var m = Load("in", mid, true); var s = Summary(m); s["body"] = BodyText(m); s["fileNames"] = m.Files.Select(f => (object)f.Item1).ToList(); return s; } finally { box_ = null; } }
        public static Dictionary<string, object> SendReceive(string why) { return SendReceive(why, "telnet", null, null); }
        public static Dictionary<string, object> SendReceive(string why, string pathId, string url, string gw)
        {
            pathId = string.IsNullOrEmpty(pathId) ? "telnet" : pathId; double tuneMhz = 0; string dialUrl = url;
            if (!Holder && box_ == null) throw new Exception("The Control Station holds the mailbox and runs the Winlink sessions.");
            if (Call.Length == 0) throw new Exception("Set this station's callsign first.");
            if (!File.Exists(PatExe)) throw new Exception("Pat isn't set up yet: click Download Pat in the Winlink settings.");
            string pw = box_ != null ? box_.Pw : Winlink.StoredPassword(); if (pw == null) throw new Exception("Save your Winlink password first (Winlink settings).");
            var path = PathOf(pathId); string kind = Str(path, "kind");
            if (kind == "telnet") { if (!NetUp) throw new Exception("No internet right now. Choose one of your radios under Send/receive."); url = "telnet"; gw = "CMS (internet)"; }
            else if (kind == "po") { url = "telnet://" + Call + ":CMSTelnet@" + Settings.Get("wlPostOffice") + "/wl2k"; gw = "the post office at " + Settings.Get("wlPostOffice"); }
            else
            {
                if (string.IsNullOrEmpty(url)) throw new Exception("Choose a gateway to connect to.");
                var um = System.Text.RegularExpressions.Regex.Match(url, @"^(ax25|ax25\+agwpe|varafm|varahf|ardop):///([A-Za-z0-9-]{3,12})(\?[A-Za-z0-9=&._\-]*)?$");
                if (!um.Success) throw new Exception("That gateway address isn't one CommsUnit can dial.");
                string sch = um.Groups[1].Value.ToLowerInvariant(); if (sch.StartsWith("ax25")) sch = "packet";
                if (sch != kind) throw new Exception("That gateway is for " + sch + ", and this radio does " + kind + ".");
                // 3.27: Pat would try to retune the radio itself (through hamlib, not set up here) and give up; CommsUnit tunes
                // it over CAT instead, so the frequency comes off the address
                string q = um.Groups[3].Value; var fm = System.Text.RegularExpressions.Regex.Match(q, @"[?&]freq=([0-9.]+)");
                if (fm.Success) { double khz; if (double.TryParse(fm.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out khz)) tuneMhz = khz / 1000.0; }
                q = System.Text.RegularExpressions.Regex.Replace(q, @"([?&])freq=[^&]*&?", "$1").TrimEnd('?', '&');
                bool ro = System.Text.RegularExpressions.Regex.IsMatch(q, @"[?&]radio_only=true");
                if (ro && kind == "packet") throw new Exception("Radio-only works on VARA and ARDOP, not packet.");
                url = (kind == "packet" ? "ax25" : kind) + ":///" + um.Groups[2].Value + q;
                bool manual = path.ContainsKey("manual");
                if (manual) { if (KissTnc.Current == null) throw new Exception("Start the KISS TNC first."); if (!RadioShare.Quiet) throw new Exception("Pause APRS and tune the radio first (the Connect button does both)."); }
                else if (kind == "packet" && path.ContainsKey("agw")) { int ag; string dt; if (!DataLinks.PacketReady(Str(path, "conn"), out ag, out dt)) throw new Exception(Str(path, "name").Replace("Packet on ", "") + " isn't ready: " + dt); }
                else if (kind == "packet" && !Jobs.TncRunning) throw new Exception("Start APRS first: packet Winlink goes through Dire Wolf.");
                if (path.ContainsKey("aprs") && !manual && RadioShare.Held != null) throw new Exception("APRS is held off: " + RadioShare.Held + " Use Try again on the Winlink page first.");
                if (path.ContainsKey("aprs") && !path.ContainsKey("manual"))
                {
                    if (!RadioShare.CanTune) throw new Exception("The APRS radio needs CAT push to talk (Icom, Kenwood, Yaesu or AnyTone AT-D578) so CommsUnit can tune it to the gateway.");
                    if (tuneMhz <= 0) throw new Exception("On the APRS radio, choose a gateway from the list: CommsUnit needs its frequency to tune the radio off the APRS frequency. Peer-to-peer and typed callsigns aren't offered on the APRS radio.");
                }
                if (string.IsNullOrEmpty(gw)) gw = um.Groups[2].Value.ToUpperInvariant();
            }
            // 3.77.0: a frequency outside the amateur bands, or outside the operator's class. The window asks before it gets here.
            bool byRadio = kind != "telnet" && kind != "po", over = false; string opId = null, twoCalls = ""; DataLinks.PttOwner held = null;
            if (byRadio && !byHand && box_ == null) CheckPort(path);
            if (byRadio && box_ == null)
            {
                var g = Operator.Gate(tuneMhz > 0 ? tuneMhz : DialMhz(path), KindName(kind));
                if (g != null) { if (!txAny || Str(g, "why") != "class") throw new NoTxException(GateText(g)); over = true; opId = OpLog.Add("over", "TX ANYWAY, OUTSIDE LICENSE CLASS: needs " + Str(g, "need"), Convert.ToDouble(g["mhz"]), KindName(kind)); }
                else if (Operator.In) { double at = tuneMhz > 0 ? tuneMhz : DialMhz(path); opId = OpLog.Add("tx", "Winlink by radio" + (byHand ? "" : ", automatic") + (at > 0 ? "" : ", " + KindName(kind)), at, KindName(kind), byHand ? null : Links.MyNamePublic); }
            }
            if (ConnTest.ToneOn) { OpLog.Result(opId, "not sent"); throw new Exception("A transmit test tone is running. Stop it first."); }
            if (lstTalking) { OpLog.Result(opId, "not sent"); if (!byHand) throw new PortBusyException(lstWho + " is connected to this station, so the call waits."); throw new NoTxException(lstWho + " is connected to this station right now. Try again in a minute."); }
            lock (sessGate) { if (busy) { OpLog.Result(opId, "not sent"); throw new Exception("A Winlink session is already running."); } busy = true; stopAsked = false; }
            Lend.Lease lease = null; VaraLink vara = null; int varaPort = 8300; bool shared = false, cut = false; DataLinks.PttOwner tunedOwn = null; double homeMhz = 0; CatPtt.RigMode wasMode = null; AntTune.Call ant = null; AntTune.Watcher swr = null;
            lastRun = Jobs.Now(); int inBefore = Count("in"), outBefore = Count("out"); string output = "";
            Events.Publish(new Dictionary<string, object> { { "type", "wl" }, { "state", new Dictionary<string, object> { { "what", "session" }, { "busy", true } } } });
            bool direct = directCall && box_ == null;
            try
            {
                // 3.93.0: where the radio says it can transmit, when its connection knows
                if (byRadio && path.ContainsKey("conn") && !path.ContainsKey("far") && tuneMhz > 0) { double lo = tuneMhz - (kind == "varafm" || (kind == "packet" && tuneMhz > 28) ? .008 : box_ != null && box_.Lsb ? .0029 : 0), hi = tuneMhz + (kind == "varafm" || (kind == "packet" && tuneMhz > 28) ? .008 : box_ != null && box_.Lsb ? 0 : .0029); if (!AntTune.CanSend(Str(path, "conn"), lo, hi)) throw new NoTxException("The radio says it can't transmit there, so nothing was sent. Where it can is on its card, under Configuration > Radios and feeds."); }
                StopListener();   // it shares the mailbox, and often the radio: paused for the session
                if (pathId == "varafm:aprs") { shared = true; vara = RadioShare.Begin(tuneMhz, true); varaPort = vara.BeginProxy(); }
                else if (path.ContainsKey("far")) { }
                else if (kind == "varafm" || kind == "varahf" || (kind == "ardop" && path.ContainsKey("conn")))
                {
                    string connId = pathId.Substring(pathId.IndexOf(':') + 1);
                    vara = DataLinks.Get(connId + ":" + (kind == "ardop" ? kind : kind.Substring(4))); if (vara == null) throw new Exception("That modem isn't set up. Check Configuration > Radios and feeds.");
                    if (vara.Connected) throw new Exception(vara.Label + " on " + vara.Name + " is in a session with " + vara.Peer + ".");
                }
                if (path.ContainsKey("far") && tuneMhz <= 0) throw new Exception("Choose a gateway from the list: the station with the radio needs its frequency.");
                WlSession.Start(gw, Call, kind, path.ContainsKey("aprs") ? "aprs" : Str(path, "conn"), vara);
                WlSession.Add("me", "Calling " + gw + " by " + Str(path, "name") + (tuneMhz > 0 ? " on " + tuneMhz.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz" : "") + ".");
                if (path.ContainsKey("conn") && !path.ContainsKey("far") && !shared && DataLinks.OwnerOf(Str(path, "conn")) != null)
                {
                    var own = DataLinks.OwnerOf(Str(path, "conn")); if (own.Lazy) { TakePort(own, Str(path, "conn")); held = own; }
                    if (tuneMhz <= 0 && box_ == null && !over) { var g = Operator.Gate(DialMhz(path), KindName(kind)); if (g != null && (!txAny || Str(g, "why") != "class")) throw new NoTxException(GateText(g)); }   // it couldn't be read before, while another program had the radio
                }
                if (vara != null && !shared)
                {
                    if (!vara.Ready) { WlSession.Add("me", "Opening " + vara.Label + "…"); vara.Open(() => stopAsked); CheckStop(); }
                    varaPort = vara.BeginProxy();
                }
                if (pathId == "packet:aprs") { shared = true; RadioShare.Begin(tuneMhz, false); WlSession.Add("me", "APRS paused; the radio is tuned to the gateway."); }
                CheckStop();
                if (path.ContainsKey("far")) { lease = Lend.Borrow(path, tuneMhz, () => stopAsked); varaPort = lease.Port; }
                WriteConfig(pw, kind == "packet" ? Convert.ToInt32(path["ch"]) : 0, varaPort, path.ContainsKey("agw") ? Convert.ToInt32(path["agw"]) : 0, vara is ArdopLink || (lease != null && kind == "ardop"));
                if (path.ContainsKey("conn") && !shared)
                {
                    var own = DataLinks.OwnerOf(Str(path, "conn"));
                    // 3.46.3: note how the radio was set, so it's put back that way
                    if (own != null && own.Cat != null && own.Cat.CanMode)
                    {
                        wasMode = own.Cat.ReadMode(); tunedOwn = own;
                        if (wasMode == null) Log.Write("Winlink: the radio didn't say which mode it's in, so its mode is left as set by hand");
                    }
                    if (own != null && own.CanTune && own.Cat != null && (own.Proto == "icom" || own.Proto == "kenwood" || own.Proto == "yaesu")) { homeMhz = own.Cat.ReadFreq(); if (homeMhz > 0) tunedOwn = own; }
                    ant = AntTune.Before(Str(path, "conn"), own, tuneMhz, box_ != null ? box_.Auto : !byHand, t => WlSession.Add("me", t), CheckStop);
                    if (own != null && own.CanTune && tuneMhz > 0)
                    {
                        if (!own.Tune(tuneMhz)) throw new Exception("The radio wasn't tuned, so nothing was sent. " + (own.TuneError ?? "Check its CAT settings."));
                        tunedOwn = own; double hm = Connections.HomeMhz(Str(path, "conn")); if (hm > 0) homeMhz = hm;
                        WlSession.Add("me", "Tuned the radio to " + tuneMhz.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz.");
                        Thread.Sleep(1500);
                    }
                    if (wasMode != null)
                    {
                        var cn = Connections.List().FirstOrDefault(c => Connections.S(c, "id") == Str(path, "conn")); double at = tuneMhz > 0 ? tuneMhz : homeMhz;
                        bool fm = kind == "varafm" || (kind == "packet" && Connections.S(cn, "baud") != "300" && !(at > 0 && at < 28));
                        var me = own.Cat.DataMode(fm, wasMode, box_ != null && box_.Lsb); if (me != null) throw new Exception("Nothing was sent: " + me + " Check the radio and try again.");
                        WlSession.Add("me", "The radio is in " + (fm ? "FM-D" : box_ != null && box_.Lsb ? "LSB-D" : "USB-D") + (wasMode.Data > 0 && wasMode.Mode == (fm ? 5 : box_ != null && box_.Lsb ? 0 : 1) || AntTune.Stays(Str(path, "conn")) ? "." : " for this session; it goes back to " + wasMode.Name + " after."));
                    }
                }
                CheckStop();
                if (kind != "telnet" && kind != "po") try { WlSession.ChannelCheck(gw, 4, () => stopAsked); } catch (Exception qx) { Noticed.Note(qx); }
                CheckStop();
                if ((box_ != null || direct || (ant != null && !ant.Same)) && vara != null) { WlSession.Add("me", "Listening first."); Thread.Sleep(Devices.Fake ? 200 : 4000); for (int i = 0; i < (Devices.Fake ? 5 : 60) && vara.Busy; i++) { Thread.Sleep(1000); CheckStop(); } if (vara.Busy) throw new NoTxException("The channel is busy, so nothing was sent."); }
                AntTune.Ready(ant, tuneMhz); CheckStop();
                if (over) Operator.Over((tuneMhz > 0 ? tuneMhz : DialMhz(path)).ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz");
                // 3.90.0: the control operator's call after the station's, only when the rules need it
                if (byRadio && box_ == null && !path.ContainsKey("far") && Operator.In) { var id = Operator.Ident(); if (Str(id, "second").Length > 0 && Str(id, "call") == License.Base(Call)) twoCalls = Str(id, "say"); }
                if (twoCalls.Length > 0)
                {
                    if (vara != null) vara.Ids = new TwoCalls(twoCalls, vara is ArdopLink); else if (kind == "packet") SayCalls(path, twoCalls);
                    WlSession.Add("me", "This session gives " + twoCalls + ", for the control operator.");
                }
                Log.Write("Winlink: connecting to " + gw + " by " + Str(path, "name") + (url.Contains("radio_only=true") ? " (radio-only)" : "") + (tuneMhz > 0 ? " on " + tuneMhz.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz" : ""));
                Events.Publish(new Dictionary<string, object> { { "type", "wl" }, { "state", new Dictionary<string, object> { { "what", "session" }, { "busy", true }, { "via", Str(path, "name") }, { "gw", gw } } } });
                var psi = new ProcessStartInfo(PatExe, "--config \"" + ConfigPath + "\" --mbox \"" + MboxRoot + "\" --mycall " + Call + " connect " + url) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true, WorkingDirectory = Dir };
                Process p0; lock (patGate) { CheckStop(); p0 = patNow = Process.Start(psi); }
                swr = AntTune.Watch(ant, () => { cut = true; try { p0.Kill(); } catch (Exception qx) { Noticed.Note(qx); } });
                using (var p = p0)
                {
                    var sb = new StringBuilder(); object ol = new object();
                    var sh = box_; Action<string> pat = d => { if (sh != null) { if (d.IndexOf("Connected to", StringComparison.OrdinalIgnoreCase) >= 0) WlSession.Add("pat", "Connected."); return; } var x = System.Text.RegularExpressions.Regex.Replace(d, @"^\d{4}/\d\d/\d\d \d\d:\d\d:\d\d ", "").Trim(); if (x.Length > 0) WlSession.Add("pat", x); };
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) { lock (ol) sb.AppendLine(e.Data); pat(e.Data); } };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) { lock (ol) sb.AppendLine(e.Data); pat(e.Data); } };
                    p.BeginOutputReadLine(); p.BeginErrorReadLine(); try { p.StandardInput.Close(); } catch (Exception qx) { Noticed.Note(qx); }
                    int limit = kind == "telnet" || kind == "po" ? 240000 : 1200000;   // radio sessions are slow: up to 20 minutes
                    // 3.46.3: a packet call that connected and then heard nothing from the gateway for two minutes is over:
                    // end it, instead of holding the radio (and APRS) for up to 20 minutes.
                    long until = Mono.Ms + limit, linkUp = 0; int quietMs = Devices.Fake && Settings.Get("wlQuietMs") != null ? int.Parse(Settings.Get("wlQuietMs")) : 120000;
                    while (!p.WaitForExit(1000))
                    {
                        if (Mono.Ms > until) { cut = true; try { p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } throw new Exception("The Winlink session took more than " + limit / 60000 + " minutes and was stopped."); }
                        if (kind != "packet") continue;
                        if (linkUp == 0) { lock (ol) if (sb.ToString().IndexOf("Connected to", StringComparison.OrdinalIgnoreCase) >= 0) linkUp = Mono.Ms; continue; }
                        if (Mono.Ms - Math.Max(linkUp, WlSession.GwHeard) > quietMs) { cut = true; try { p.Kill(); } catch (Exception qx) { Noticed.Note(qx); } throw new Exception("Connected to " + gw + ", but nothing was heard from it for " + (quietMs >= 60000 ? quietMs / 60000 + " minutes" : quietMs / 1000 + " seconds") + ", so the call was ended. Anything not sent is still in the Outbox."); }
                    }
                    p.WaitForExit(); lock (ol) output = sb.ToString(); lock (patGate) patNow = null;
                    AntTune.Tripped(ant, swr); if (p.ExitCode != 0) { CheckStop(); if (lease != null && lease.Ended != null) throw new Exception("The session ended. " + lease.Ended); }
                    int got = Count("in") - inBefore, sent = outBefore - Count("out");
                    if (p.ExitCode != 0)
                    {
                        var why2 = output.Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.Length > 0 && !x.StartsWith("Exiting")) ?? "exit code " + p.ExitCode;
                        if (output.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0 && output.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0) why2 = "Winlink didn't accept the password. Check it in the Winlink settings.";
                        throw new Exception("The Winlink session failed: " + why2);
                    }
                    lastOk = Jobs.Now();
                    lastResult = (sent > 0 ? sent + " sent" : "nothing to send") + ", " + (got > 0 ? got + " received" : "no new mail") + (kind == "telnet" ? "" : ", via " + gw);
                    OpLog.Result(opId, lastResult); opId = null;
                    lastPath = kind == "telnet" ? "Internet" : Str(path, "name") + (kind == "po" ? "" : ", " + gw);
                    try { WlSession.Add("ok", lastResult + "."); } catch (Exception qx) { Noticed.Note(qx); }
                    Log.Write("Winlink: session " + (kind == "telnet" ? "over the internet" : "with " + gw + " by " + Str(path, "name")) + " (" + why + "): " + lastResult);
                    if (direct) Remember(gw, pathId, tuneMhz, true); else if (kind != "telnet" && kind != "po" && box_ == null) { History(gw, true, kind); if (tuneMhz > 0) LastGood(pathId, gw, dialUrl, tuneMhz); }
                    return new Dictionary<string, object> { { "sent", sent }, { "received", got } };
                }
            }
            catch (Exception ex) { if (ex is AntTune.NoMatch && box_ == null) { bool dir = directCall; AntTune.Again = () => ThreadPool.QueueUserWorkItem(_ => { byHand = true; directCall = dir; try { SendReceive("Try again", pathId, dialUrl, gw); } catch (Exception e2) { Log.Write("Winlink: " + e2.Message); } finally { byHand = false; directCall = false; } }); }
                try { WlSession.Add("err", Blocked(ex.Message) ?? ex.Message); } catch (Exception qx) { Noticed.Note(qx); } lastResult = Blocked(ex.Message) ?? ex.Message; OpLog.Result(opId, ex is StoppedException ? "stopped" : lastResult); opId = null; if (direct) Remember(gw, pathId, tuneMhz, false); else if (kind != "telnet" && kind != "po" && box_ == null && !(ex is StoppedException) && !(ex is NoTxException)) History(gw, false, kind); if (!string.IsNullOrEmpty(output) && box_ == null) Log.Write("Winlink: Pat said: " + string.Join(" | ", output.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).Reverse().Take(6).Reverse())); throw; }
            finally
            {
                lock (patGate) patNow = null; if (swr != null) swr.Stop(); bool stays = ant != null && AntTune.Stays(Str(path, "conn"));
                if (twoCalls.Length > 0 && kind == "packet" && vara == null && !stopAsked) SayCalls(path, twoCalls);   // and at the end, while the radio is still there
                if (vara != null) try { WlSession.VaraSummary(); } catch (Exception qx) { Noticed.Note(qx); }
                if (lease != null) Lend.Return(lease); else if (stopAsked || cut) SignOff(kind, path, vara);
                try { WriteConfig(null); } catch (Exception qx) { Noticed.Note(qx); }   // the password stays in CommsUnit's encrypted store, not in Pat's file
                if (vara != null) try { vara.EndProxy(); if (!shared) vara.Release(); } catch (Exception qx) { Noticed.Note(qx); }
                if (shared) try { RadioShare.End(); } catch (Exception ex) { Log.Write("Winlink on the APRS radio: " + ex.Message); }
                // 3.32: a shared radio goes back to its home frequency after Winlink borrowed it
                try { WlSession.Stop(); } catch (Exception qx) { Noticed.Note(qx); }
                if (ant != null) { ant.Own.Blocked = false; try { AntTune.Left(ant); } catch (Exception qx) { Noticed.Note(qx); } }
                if (stays) { wasMode = null; homeMhz = 0; }   // 3.93.0: a radio CommsUnit tunes the antenna for stays where it is, in receive
                if (wasMode != null) try { var e = tunedOwn.Cat.Restore(wasMode); if (e != null) { Log.Write("Winlink: " + e); WlSession.Add("err", "After the session " + e); } } catch (Exception qx) { Noticed.Note(qx); }
                bool back = true;
                if (tunedOwn != null && homeMhz > 0) try { back = tunedOwn.Tune(homeMhz); if (!back) Log.Write("Winlink: couldn't put the radio back on " + homeMhz.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " MHz: " + (tunedOwn.TuneError ?? "it didn't answer.")); } catch (Exception qx) { Noticed.Note(qx); }
                if (held != null) held.Free();   // 3.84.0: other programs can have the radio again
                ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(2000); try { StartListener(); } catch (Exception qx) { Noticed.Note(qx); } });
                try { WlSession.Free(Str(path, "conn"), back); } catch (Exception qx) { Noticed.Note(qx); }
                if (over) Operator.Over("");
                busy = false; stopAsked = false; Changed("session");
            }
        }
        // By packet the two calls go in a packet of their own, before the call and after it.
        static void SayCalls(Dictionary<string, object> path, string calls)
        {
            string t = calls + " control operator"; bool ok = false; try { ok = path.ContainsKey("conn") ? AprsRadios.Raw(Str(path, "conn"), t) : ObjectBeacons.IdPacket(t); if (ok) Thread.Sleep(Devices.Fake ? 100 : 2500); } catch (Exception qx) { Noticed.Note(qx); }
            if (!ok) Log.Write("Winlink: couldn't send the control operator's call by packet");
        }
        public static byte[] File_(string box, string mid, int i, out string name)
        {
            var m = Load(box, mid, true); if (i < 0 || i >= m.Files.Count) throw new Exception("No such attachment.");
            name = m.Files[i].Item1; return m.Files[i].Item2;
        }
    }

    // 3.34: the Winlink Session pane. A running log of the last session (what CommsUnit did, what Pat said, what went out
    // and came back on the channel) and a short channel check before calling over the radio. Fed by every Dire Wolf's
    // output, so it also knows when a station was last decoded.
    static class WlSession
    {
        static readonly List<Dictionary<string, object>> lines = new List<Dictionary<string, object>>();
        static readonly Dictionary<string, long> heard = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        static volatile bool watching; static volatile int dcd; static string gwCall = "", myCall = "", srcId = "", mode = ""; static VaraLink vlink; static long lineNo; static bool sending;
        public static long GwHeard { get { return LastHeard(gwCall); } }
        static readonly System.Text.RegularExpressions.Regex Frame = new System.Text.RegularExpressions.Regex(@"^\[(\d)([.\d]*|L)\]\s+([A-Z0-9]+(?:-\d+)?)>([A-Z0-9]+(?:-\d+)?)");
        public static List<Dictionary<string, object>> Lines() { lock (lines) return lines.ToList(); }
        public static void Start(string gw, string me, string kind, string src, VaraLink vara) { mode = kind ?? ""; srcId = src ?? ""; held = srcId; vlink = vara; sending = false; lock (lines) lines.Clear(); gwCall = (gw ?? "").ToUpperInvariant(); myCall = (me ?? "").ToUpperInvariant(); watching = true; dcd = 0; VaraReset(); }
        public static void Stop() { watching = false; }
        // 3.66.0: the radio a session has borrowed, from before it's tuned away until it's tuned back. APRS on it waits. A radio that
        // couldn't be tuned back stays held, so APRS never goes out on a gateway's frequency; saving the connection frees it.
        static volatile string held = "";
        public static string HeldBy { get { return held; } }
        public static bool On(string conn) { return !string.IsNullOrEmpty(conn) && held == conn; }
        public static void Free(string conn, bool back) { if (held != conn) return; if (back) held = ""; else Log.Write("The radio couldn't be put back on its APRS frequency, so APRS on it is paused. Tune it by hand, then press Change and Save on its card."); }
        // 3.47.1: what VARA reports during a session, so a stalled one can be explained afterwards. Each transmission is
        // a detail line ("Show every packet"); the summary always shows.
        static readonly object vg = new object();
        static int vTx, vRefused; static long vOn, vLongest, vTotal, vBuf = -1; static double vSnLo, vSnHi; static bool vSnSeen; static string vRate = "", vSnLast = "";
        static string Modem { get { var v = vlink; return v is ArdopLink ? "ARDOP" : "VARA"; } }
        static void VaraReset() { lock (vg) { vTx = vRefused = 0; vOn = vLongest = vTotal = 0; vBuf = -1; vSnSeen = false; vRate = vSnLast = ""; } }
        static string Sec(long ms) { return (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s"; }
        public static void VaraPtt(bool on, bool keyed)
        {
            string line = null;
            lock (vg)
            {
                if (on) { if (keyed) { vTx++; vOn = Mono.Ms; } else { vRefused++; line = Modem + " asked to transmit, but the radio wasn't keyed: something else is using it."; } }
                else if (vOn > 0) { long d = Mono.Ms - vOn; vOn = 0; vTotal += d; if (d > vLongest) vLongest = d; line = "Transmitted for " + Sec(d) + (vRate.Length > 0 ? " at " + vRate : "") + (vBuf > 0 ? ", " + vBuf + " bytes waiting" : ""); }
            }
            if (line != null) Add(on ? "me" : "vr", line);
        }
        public static void VaraSn(double sn)
        {
            string t = sn.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            lock (vg) { if (!vSnSeen) { vSnLo = vSnHi = sn; vSnSeen = true; } else { vSnLo = Math.Min(vSnLo, sn); vSnHi = Math.Max(vSnHi, sn); } if (vSnLast == t) return; vSnLast = t; }
            Add("vr", "Signal from the gateway: S/N " + t + " dB");
        }
        public static void VaraRate(string r) { lock (vg) { if (vRate == (r ?? "")) return; vRate = r ?? ""; if (vRate.Length == 0) return; } Add("vr", "Speed: " + r); }
        public static void VaraBuffer(long b) { lock (vg) { if (b == vBuf) return; vBuf = b; } Add("vr", b + " bytes waiting to be sent"); }
        // left: what VARA still held when the session ended (read before the sign-off empties it)
        public static void VaraSummary()
        {
            string t;
            lock (vg)
            {
                if (vTx == 0 && vRefused == 0 && !vSnSeen) return;
                Func<double, string> f = d => d.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
                t = Modem + ": transmitted " + vTx + " time" + (vTx == 1 ? "" : "s") + (vTx > 0 ? ", longest " + Sec(vLongest) + ", " + Sec(vTotal) + " in all" : "")
                    + (vSnSeen ? "; signal from the gateway S/N " + f(vSnLo) + (vSnHi > vSnLo ? " to " + f(vSnHi) : "") + " dB" : "; no signal report from the gateway")
                    + (vRate.Length > 0 ? "; last speed " + vRate : "") + (vRefused > 0 ? "; the radio wasn't keyed " + vRefused + " time" + (vRefused == 1 ? "" : "s") : "") + ".";
            }
            Add("me", t);
        }
        public static void Add(string kind, string text)
        {
            text = Shares.Mask(text);
            // 3.46.3: progress ("subject: 35%") is one line, updated in place
            string prog = null;
            if (kind == "pat")
            {
                if (text.StartsWith("Transmitting", StringComparison.OrdinalIgnoreCase)) sending = true; else if (text.StartsWith("Receiving", StringComparison.OrdinalIgnoreCase)) sending = false;
                var pm = System.Text.RegularExpressions.Regex.Match(text, @"^(.*):\s+(\d{1,3})%$");
                if (pm.Success) { text = pm.Groups[1].Value + ": " + pm.Groups[2].Value + "%"; prog = pm.Groups[1].Value; if (pm.Groups[2].Value == "100" && sending) text += ", waiting for the gateway to confirm"; }
            }
            var l = new Dictionary<string, object> { { "t", Jobs.Now() }, { "k", kind }, { "x", text }, { "n", Interlocked.Increment(ref lineNo) } };
            if (prog != null)
            {
                l["p"] = prog;
                lock (lines)
                {
                    for (int i = lines.Count - 1; i >= 0 && i >= lines.Count - 30; i--)
                        if (lines[i].ContainsKey("p") && (string)lines[i]["p"] == prog) { l["n"] = lines[i]["n"]; lines[i] = l; Events.Publish(new Dictionary<string, object> { { "type", "wlsess" }, { "line", l } }); return; }
                }
            }
            lock (lines) { lines.Add(l); if (lines.Count > 400) lines.RemoveAt(0); }
            Events.Publish(new Dictionary<string, object> { { "type", "wlsess" }, { "line", l } });
        }
        public static long LastHeard(string call) { long t; lock (heard) return heard.TryGetValue(call ?? "", out t) ? t : 0; }
        public static void Note(string from) { lock (heard) heard[from] = Mono.Ms; }   // 3.46.3: a station heard on a KISS TNC
        // A packet's contents for the log: compressed mail is unreadable, so just say how much of it there was.
        static string Show(string s)
        {
            var m = System.Text.RegularExpressions.Regex.Match(s, @"^([^:]*:(?:\([A-Z]+ (?:[^()]|\([a-z]\))*\))?)(.*)$", System.Text.RegularExpressions.RegexOptions.Singleline); if (!m.Success) return s;
            string info = m.Groups[2].Value; if (info.Length == 0) return s;
            string plain = System.Text.RegularExpressions.Regex.Replace(info, @"<0x0[da]>", "");
            if (plain.IndexOf("<0x", StringComparison.Ordinal) < 0 && !plain.Any(c => c == '\uFFFD' || c < 32 && c != 9)) return s;
            int n = System.Text.RegularExpressions.Regex.Replace(info, @"<0x[0-9a-fA-F]{2}>", ".").Length;
            return m.Groups[1].Value + " message data, " + n + " bytes";
        }
        // Every line any Dire Wolf prints passes through here. src: the connection it belongs to, or "aprs".
        public static void OnDw(string text, string src)
        {
            if (text == null) return; var tx = text.Trim(); if (tx.Length == 0) return;
            var m = Frame.Match(tx);
            if (m.Success)
            {
                string from = m.Groups[3].Value, to = m.Groups[4].Value; bool sent = m.Groups[2].Value == "L";
                if (!sent) lock (heard) heard[from] = Mono.Ms;
                if (watching && gwCall.Length > 0 && (from == gwCall || to == gwCall)) Add(sent ? "tx" : "rx", Show(tx.Substring(tx.IndexOf(']') + 1).Trim()));
                else if (watching && gwCall.Length > 0 && !sent && from.StartsWith(gwCall.Split('-')[0])) Add("rx", Show(tx.Substring(tx.IndexOf(']') + 1).Trim()));
                return;
            }
            if (!watching) return;
            if (System.Text.RegularExpressions.Regex.IsMatch(tx, @"^DCD \d+ = 1")) { if (mode == "packet" && src == srcId) dcd++; }
            else if (tx.StartsWith("Attempting connect") || tx.StartsWith("Failed to connect") || tx.StartsWith("Connected to") || tx.StartsWith("Disconnected from") || tx.Contains("RETRYOUT")) Add("dw", tx);
        }
        // Listens on the gateway's frequency for a few seconds before calling.
        public static void ChannelCheck(string gw, int seconds, Func<bool> quit)
        {
            // 3.46.3: only this session's own radio counts (a Dire Wolf on the APRS radio used to count too). VARA says when its
            // channel is busy; a hardware TNC can't tell.
            var v = vlink; bool tnc = mode == "packet" && (srcId == "aprs" ? KissTnc.Enabled : DataLinks.TncOf(srcId) != null);
            if (tnc || (v == null && mode != "packet")) { if (mode == "packet") { long h0 = LastHeard(gw); Add("me", h0 > 0 ? gw + " was last heard " + Ago(Mono.Ms - h0) + " ago." : gw + " hasn't been heard by this station today."); } return; }
            int before = dcd, vb = 0, ticks = 0; bool was = false; Add("me", "Checking the channel for " + seconds + " seconds…");
            for (int i = 0; i < seconds * 10; i++) { if (quit()) return; if (v != null) { if (v.Busy && !was) vb++; was = v.Busy; if (was) ticks++; } Thread.Sleep(100); }
            int busy = v != null ? vb : dcd - before; long lh = LastHeard(gw);
            if (v != null) { Add("me", busy == 0 ? "The channel is quiet." : mode == "varahf" || mode == "ardop" ? "Signal or noise on the channel. Listen before you call." : ticks < seconds * 3 ? "Mostly quiet: VARA heard something for about " + Math.Max(1, ticks / 10) + " of " + seconds + " seconds." : "VARA hears a signal or noise on the channel. With the radio's squelch open, noise alone can do this."); return; }
            string heardTxt = lh > 0 ? gw + " was last decoded " + Ago(Mono.Ms - lh) + " ago." : gw + " hasn't been decoded by this station today.";
            Add("me", (busy == 0 ? "The channel is quiet. " : "Signal on the channel " + busy + " time" + (busy == 1 ? "" : "s") + " while listening; it may be busy. ") + heardTxt);
        }
        static string Ago(long ms) { long m = ms / 60000; return m < 1 ? "less than a minute" : m < 120 ? m + " minute" + (m == 1 ? "" : "s") : (m / 60) + " hours"; }
    }
}
