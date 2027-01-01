// CommsUnit. 3.89.0: the incident calendar. Forms sent for an incident show on it at every linked CommsUnit; so do documents handed
// in (a PDF or a picture), kept exactly as they came. The list of documents travels like chat; the files are asked for in pieces.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CommsUnit
{
    static class IncDocs
    {
        static readonly object gate = new object(); static Dictionary<string, Dictionary<string, object>> docs, use; static Timer timer; static int busy;
        public const int MaxBytes = 20 * 1024 * 1024;
        static string Dir { get { return Path.Combine(Program.AppDataDir, "incident-docs"); } }
        static string ListPath { get { return Path.Combine(Dir, "list.json"); } }
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static long N(Dictionary<string, object> d, string k) { double v; double.TryParse(S(d, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v); return (long)v; }
        public static void Init() { timer = new Timer(_ => Fetch(), null, 15000, 20000); }
        static void Load()
        {
            if (docs != null) return; docs = new Dictionary<string, Dictionary<string, object>>(); use = new Dictionary<string, Dictionary<string, object>>();
            try
            {
                if (!File.Exists(ListPath)) return; var d = (Dictionary<string, object>)Program.Json.DeserializeObject(File.ReadAllText(ListPath));
                foreach (var x in ((object[])d["docs"]).OfType<Dictionary<string, object>>()) docs[S(x, "id")] = x; foreach (var x in ((object[])d["use"]).OfType<Dictionary<string, object>>()) use[S(x, "root")] = x;
            }
            catch (Exception ex) { Log.Write("Incident documents: couldn't read the list: " + ex.Message); }
        }
        static void Save() { try { Directory.CreateDirectory(Dir); string t = ListPath + ".tmp"; File.WriteAllText(t, Program.Json.Serialize(new Dictionary<string, object> { { "docs", docs.Values.ToList() }, { "use", use.Values.ToList() } })); if (File.Exists(ListPath)) File.Replace(t, ListPath, null); else File.Move(t, ListPath); } catch (Exception ex) { Log.Write("Incident documents: couldn't save the list: " + ex.Message); } }
        static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "incDocs" } }); }
        // what it really is, whatever its name says. Only these are kept or shown.
        static string Kind(byte[] b)
        {
            if (b.Length > 8 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F') return "pdf"; if (b.Length > 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') return "png"; if (b.Length > 8 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "jpg"; if (b.Length > 8 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return "gif"; return null;
        }
        static string Sha(byte[] b) { using (var h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }
        static string FileOf(string sha, string kind) { return Path.Combine(Dir, sha + "." + kind); }
        static bool Good(Dictionary<string, object> d) { return System.Text.RegularExpressions.Regex.IsMatch(S(d, "sha"), "^[0-9a-f]{64}$") && System.Text.RegularExpressions.Regex.IsMatch(S(d, "kind"), "^(pdf|png|jpg|gif)$") && S(d, "id").Length > 0 && N(d, "size") > 0 && N(d, "size") <= MaxBytes; }
        static string Cut(string s, int n) { s = (s ?? "").Trim(); return s.Length > n ? s.Substring(0, n) : s; }
        static bool Have(Dictionary<string, object> d) { return File.Exists(FileOf(S(d, "sha"), S(d, "kind"))); }

        public static Dictionary<string, object> Get()
        {
            lock (gate) { Load(); return new Dictionary<string, object> { { "docs", docs.Values.Where(d => S(d, "gone") != "True").Select(d => { var x = new Dictionary<string, object>(d); x["have"] = Have(d); return x; }).ToList() }, { "use", use.Values.ToDictionary(u => S(u, "root"), u => (object)S(u, "id")) } }; }
        }
        public static Dictionary<string, object> Do(Dictionary<string, object> b)
        {
            string a = S(b, "action"); Dictionary<string, object> d = null, u = null;
            if (a == "add")
            {
                byte[] f; try { f = Convert.FromBase64String(S(b, "b64")); } catch (FormatException) { throw new Exception("The file didn't arrive whole. Try again."); }
                if (f.Length > MaxBytes) throw new Exception("That file is over 20 MB."); string kind = Kind(f); if (kind == null) throw new Exception("Only a PDF or a picture (JPEG, PNG or GIF) can be added."); if (S(b, "inc").Length == 0) throw new Exception("Choose an incident first.");
                var p = b.ContainsKey("per") ? b["per"] as Dictionary<string, object> : null; if (p == null || S(p, "df").Length == 0 || S(p, "dt").Length == 0) throw new Exception("Pick the operational period.");
                var per = new Dictionary<string, object>(); foreach (var k in new[] { "df", "tf", "dt", "tt" }) per[k] = Cut(S(p, k), 10);
                d = new Dictionary<string, object> { { "id", Guid.NewGuid().ToString("N").Substring(0, 16) }, { "sha", Sha(f) }, { "kind", kind }, { "size", f.Length }, { "fname", Cut(S(b, "fname"), 120) }, { "photo", S(b, "photo") == "True" }, { "row", Cut(S(b, "row"), 10) }, { "name", Cut(S(b, "name"), 60) }, { "who", Cut(S(b, "who"), 60) }, { "inc", Cut(S(b, "inc"), 120) }, { "per", per },
                    { "by", Operator.Tag ?? "" }, { "byName", Links.MyNamePublic ?? "" }, { "byId", Links.MyIdPublic ?? "" }, { "ts", Jobs.Now() }, { "rev", Jobs.Now() }, { "share", S(b, "share") == "True" } };
                Directory.CreateDirectory(Dir); File.WriteAllBytes(FileOf(S(d, "sha"), kind), f); Log.Write("Incident document added: " + S(d, "fname"));
            }
            else if (a == "remove" || a == "share")
            {
                Dictionary<string, object> was; lock (gate) { Load(); docs.TryGetValue(S(b, "id"), out was); } if (was == null) throw new Exception("That document is gone."); d = new Dictionary<string, object>(was); d["rev"] = Math.Max(Jobs.Now(), N(was, "rev") + 1); if (a == "share") d["share"] = true; else { d["gone"] = true; Log.Write("Incident document removed: " + S(d, "fname")); }
            }
            else if (a == "use") { u = new Dictionary<string, object> { { "root", Cut(S(b, "root"), 60) }, { "id", Cut(S(b, "id"), 60) }, { "rev", Jobs.Now() }, { "byId", Links.MyIdPublic ?? "" } }; }
            else throw new Exception("Unknown request.");
            lock (gate) { Load(); if (d != null) docs[S(d, "id")] = d; if (u != null) use[S(u, "root")] = u; Save(); }
            if (d != null && S(d, "gone") == "True") Drop(d);
            if (d != null && S(d, "share") == "True") Links.ShareInc(d, null); if (u != null) Links.ShareInc(null, u); Changed(); var r = Get(); if (d != null) r["id"] = S(d, "id"); return r;
        }
        static void Drop(Dictionary<string, object> d) { lock (gate) if (docs.Values.Any(x => S(x, "sha") == S(d, "sha") && S(x, "gone") != "True")) return; try { File.Delete(FileOf(S(d, "sha"), S(d, "kind"))); } catch (Exception qx) { Noticed.Note(qx); } }
        static bool Later(Dictionary<string, object> a, Dictionary<string, object> b) { return b == null || N(a, "rev") > N(b, "rev") || (N(a, "rev") == N(b, "rev") && string.CompareOrdinal(S(a, "byId"), S(b, "byId")) > 0); }
        public static void FromLink(Dictionary<string, object> d, Dictionary<string, object> u)
        {
            bool fresh = false; lock (gate)
            {
                Load(); Dictionary<string, object> old;
                if (d != null && Good(d)) { docs.TryGetValue(S(d, "id"), out old); if (Later(d, old)) { docs[S(d, "id")] = d; fresh = true; } } if (u != null && S(u, "root").Length > 0) { use.TryGetValue(S(u, "root"), out old); if (Later(u, old)) { use[S(u, "root")] = u; fresh = true; } }
                if (fresh) Save();
            }
            if (!fresh) return; if (d != null && S(d, "gone") == "True") Drop(d); Changed(); ThreadPool.QueueUserWorkItem(_ => Fetch());
        }
        public static bool Serve(string id, out byte[] body, out string type, out string name)
        {
            body = null; type = name = ""; Dictionary<string, object> d; lock (gate) { Load(); docs.TryGetValue(id ?? "", out d); } if (d == null || S(d, "gone") == "True" || !Have(d)) return false;
            body = File.ReadAllBytes(FileOf(S(d, "sha"), S(d, "kind"))); string k = S(d, "kind"); type = k == "pdf" ? "application/pdf" : k == "jpg" ? "image/jpeg" : "image/" + k; name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(S(d, "fname")), @"[^A-Za-z0-9 ._\-]", "_") + "." + k; return true;
        }
        public static byte[] Part(string sha, int i, int n)
        {
            Dictionary<string, object> d; lock (gate) { Load(); d = docs.Values.FirstOrDefault(x => S(x, "sha") == sha && S(x, "gone") != "True" && S(x, "share") == "True"); } if (d == null || !Have(d)) return null;
            using (var f = File.OpenRead(FileOf(sha, S(d, "kind")))) { if ((long)i * n >= f.Length || i < 0) return null; f.Position = (long)i * n; var b = new byte[Math.Min(n, f.Length - f.Position)]; int at = 0; while (at < b.Length) { int k = f.Read(b, at, b.Length - at); if (k <= 0) return null; at += k; } return b; }
        }
        // files that haven't come yet: asked of the station that added it, then of the others
        static void Fetch()
        {
            if (!Links.On || Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                List<Dictionary<string, object>> want; lock (gate) { Load(); want = docs.Values.Where(d => S(d, "gone") != "True" && S(d, "share") == "True" && !Have(d)).ToList(); } if (want.Count == 0) return;
                var live = Links.LiveStations().Select(s => S(s, "id")).ToList();
                foreach (var d in want) foreach (var id in live.OrderByDescending(x => x == S(d, "byId")))
                {
                    var ms = new MemoryStream(); long size = N(d, "size"); while (ms.Length < size) { var p = Links.AskDocPart(id, S(d, "sha"), (int)(ms.Length / Links.DocPart)); if (p == null || p.Length == 0) break; ms.Write(p, 0, p.Length); }
                    if (ms.Length != size) continue; var b = ms.ToArray(); if (Sha(b) != S(d, "sha") || Kind(b) != S(d, "kind")) { Log.Write("Incident document " + S(d, "fname") + " didn't arrive whole from " + Links.NameOfPublic(id)); continue; }
                    Directory.CreateDirectory(Dir); string t = FileOf(S(d, "sha"), S(d, "kind")); File.WriteAllBytes(t + ".part", b); if (!File.Exists(t)) File.Move(t + ".part", t); Log.Write("Incident document " + S(d, "fname") + " received from " + Links.NameOfPublic(id)); Changed(); break;
                }
            }
            catch (Exception ex) { Log.Write("Incident documents: " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }
    }

    static partial class Links
    {
        public const int DocPart = 196608;
        static string IncKey(Dictionary<string, object> d) { var x = d != null && d.ContainsKey("doc") ? d["doc"] as Dictionary<string, object> : null; if (x != null) return "id:" + J(x, "id"); var u = d != null && d.ContainsKey("use") ? d["use"] as Dictionary<string, object> : null; return u != null ? "iu:" + J(u, "root") : null; }
        public static void ShareInc(Dictionary<string, object> doc, Dictionary<string, object> use) { if (!on) return; var d = new Dictionary<string, object>(); if (doc != null) d["doc"] = doc; if (use != null) d["use"] = use; Originate("incDoc", "chat", null, d, IncKey(d)); }
        static void OnIncDoc(Dictionary<string, object> msg) { var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d != null) IncDocs.FromLink(d.ContainsKey("doc") ? d["doc"] as Dictionary<string, object> : null, d.ContainsKey("use") ? d["use"] as Dictionary<string, object> : null); }
        class DocWait { public readonly ManualResetEventSlim Ev = new ManualResetEventSlim(false); public byte[] B; }
        static readonly Dictionary<string, DocWait> docWaits = new Dictionary<string, DocWait>();
        public static byte[] AskDocPart(string station, string sha, int i)
        {
            string rid = Guid.NewGuid().ToString("N").Substring(0, 12); var w = new DocWait(); lock (docWaits) docWaits[rid] = w;
            try { Originate("docGet", "chat", null, new Dictionary<string, object> { { "to", station }, { "rid", rid }, { "sha", sha }, { "i", i } }, null); return w.Ev.Wait(30000) ? w.B : null; } finally { lock (docWaits) docWaits.Remove(rid); }
        }
        static void OnDocGet(Dictionary<string, object> msg, string origin)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return;
            ThreadPool.QueueUserWorkItem(_ => { byte[] b = null; try { b = IncDocs.Part(J(d, "sha"), (int)L(d, "i"), DocPart); } catch (Exception qx) { Noticed.Note(qx); } Originate("docPart", "chat", null, new Dictionary<string, object> { { "to", origin }, { "rid", J(d, "rid") }, { "b", b == null ? "" : Convert.ToBase64String(b) } }, null); });
        }
        static void OnDocPart(Dictionary<string, object> msg)
        {
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; if (d == null || J(d, "to") != MyId) return; DocWait w; lock (docWaits) docWaits.TryGetValue(J(d, "rid") ?? "", out w); if (w == null) return;
            try { w.B = Convert.FromBase64String(J(d, "b") ?? ""); } catch (Exception qx) { Noticed.Note(qx); } w.Ev.Set();
        }
        // the forms somebody here is changing, so others don't start on the same one
        static List<object> Changing() { lock (formGate) return Forms().Where(f => J(f, "dir") == "draft" && !string.IsNullOrEmpty(J(f, "root"))).Select(f => (object)new Dictionary<string, object> { { "root", J(f, "root") }, { "by", J(f, "who") ?? "" } }).ToList(); }
        // a form that went or came by Winlink, for the calendar at the other stations
        static void PublishForm(Dictionary<string, object> f)
        {
            if (!on || string.IsNullOrEmpty(J(f, "inc"))) return; bool got = J(f, "dir") == "in";
            Originate("form", "chat", null, new Dictionary<string, object> { { "fid", J(f, "id") }, { "to", "cal:" }, { "tn", got ? MyName : J(f, "toName") }, { "type", J(f, "type") }, { "subject", J(f, "subject") }, { "data", f["data"] }, { "fn", got ? J(f, "fromName") : MyName }, { "fc", J(f, "fromCall") }, { "fts", L(f, "ts") }, { "inc", J(f, "inc") }, { "root", J(f, "root") }, { "ver", L(f, "ver") }, { "who", J(f, "who") }, { "wl", true } }, "f:" + J(f, "id"));
        }
    }
}
