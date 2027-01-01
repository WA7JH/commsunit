// CommsUnit. The Winlink standard forms: the templates Winlink Express uses, filled in and read here.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace CommsUnit
{
    // 3.72.0. A template is a .txt file (or .0 for a reply) that names two web pages, one to fill in and one to read, and
    // says how the answers become a message. The templates aren't part of CommsUnit: they're copied from Winlink Express on
    // this computer, or downloaded. The message carries the same XML attachment Winlink Express makes, so either program
    // can open the other's forms.
    // The pages are other people's code, so each one is served under a one-time key, in a sandbox, without CommsUnit's own key.
    static class WlForms
    {
        static readonly object gate = new object();
        static string Dir { get { return Path.Combine(Program.AppDataDir, "wlforms"); } }
        const string Own = "My templates";
        static readonly HashSet<string> Kinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".txt", ".0", ".html", ".htm", ".dat", ".css", ".js", ".png", ".jpg", ".jpeg", ".gif", ".svg" };
        class Tpl { public string Id, Name, Cat, File, Input, Viewer, Reply; }
        class Open_ { public Tpl T; public Dictionary<string, string> Vars; public string Html, Base, OrigBody; public Dictionary<string, object> Result; public DateTime At; }
        static readonly Dictionary<string, Open_> open = new Dictionary<string, Open_>();
        static List<Tpl> cat; static Dictionary<string, string> files;
        static volatile string busy = "";
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null; }

        // ---- where they come from
        static string ReadVersion(string dir) { try { var f = Path.Combine(dir, "Standard_Forms_Version.dat"); return File.Exists(f) ? File.ReadAllText(f).Trim() : ""; } catch { return ""; } }
        // Winlink Express's folder: the one chosen here, or "RMS Express" at the top of a drive, where its setup puts it
        public static string ExpressDir() { return Express(); }
        static string Express()
        {
            var l = new List<string>(); var own = Settings.Get("wlFormsFrom"); if (!string.IsNullOrEmpty(own)) l.Add(own);
            if (Program.IsWindows) try { foreach (var d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady)) l.Add(Path.Combine(d.RootDirectory.FullName, "RMS Express")); } catch (Exception qx) { Noticed.Note(qx); }
            foreach (var p in l)
            {
                if (Directory.Exists(Path.Combine(p, "Standard Templates"))) return p;
                if (Path.GetFileName(p.TrimEnd('\\', '/')).Equals("Standard Templates", StringComparison.OrdinalIgnoreCase) && Directory.Exists(p)) return Path.GetDirectoryName(p.TrimEnd('\\', '/'));
            }
            return null;
        }
        public static Dictionary<string, object> List()
        {
            Load(); string ex = Express();
            lock (gate) return new Dictionary<string, object> {
                { "list", cat.Where(t => t.File.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).Select(t => (object)new Dictionary<string, object> { { "id", t.Id }, { "name", t.Name }, { "cat", t.Cat } }).ToList() },
                { "version", ReadVersion(Dir) }, { "source", Settings.Get("wlFormsSource") ?? "" }, { "express", ex != null }, { "expressDir", ex ?? "" }, { "expressVersion", ex == null ? "" : ReadVersion(Path.Combine(ex, "Standard Templates")) }, { "busy", busy } };
        }
        static void Say(string what, string error) { busy = what ?? ""; var d = new Dictionary<string, object> { { "type", "wlforms" } }; if (error != null) d["error"] = error; Events.Publish(d); }
        static long CopyTree(string from, string to, int depth)
        {
            long n = 0; if (depth > 8 || !Directory.Exists(from)) return 0;
            foreach (var f in Directory.GetFiles(from)) if (Kinds.Contains(Path.GetExtension(f)) && new FileInfo(f).Length < 8 * 1024 * 1024) { Directory.CreateDirectory(to); File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true); n++; }
            foreach (var d in Directory.GetDirectories(from)) n += CopyTree(d, Path.Combine(to, Path.GetFileName(d)), depth + 1);
            return n;
        }
        // Puts a new set in place of the old one only when it's complete
        static int Swap(string tmp, string source)
        {
            var got = Scan(tmp).Item1.Count(t => t.File.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)); if (got == 0) { Directory.Delete(tmp, true); throw new Exception("There are no Winlink templates in there."); }
            var old = Dir + ".old";
            lock (gate)
            {
                if (Directory.Exists(old)) Directory.Delete(old, true);
                if (Directory.Exists(Dir)) Directory.Move(Dir, old);
                try { Directory.Move(tmp, Dir); } catch { if (Directory.Exists(old)) Directory.Move(old, Dir); throw; }
                cat = null;
            }
            try { if (Directory.Exists(old)) Directory.Delete(old, true); } catch (Exception qx) { Noticed.Note(qx); }
            Settings.Set("wlFormsSource", source); Log.Write("Winlink forms: " + got + " templates from " + source + ", version " + ReadVersion(Dir)); return got;
        }
        static string Fresh() { var t = Dir + ".new"; if (Directory.Exists(t)) Directory.Delete(t, true); return t; }
        public static int Import(string folder)
        {
            if (busy.Length > 0) throw new Exception("Already working on it.");
            if (!string.IsNullOrWhiteSpace(folder)) Settings.Set("wlFormsFrom", folder.Trim().Trim('"'));
            var ex = Express(); if (ex == null) throw new Exception("Winlink Express's templates weren't found. Choose its folder, usually C:\\RMS Express, or use Download.");
            Say("Copying", null);
            try
            {
                var tmp = Fresh(); CopyTree(Path.Combine(ex, "Standard Templates"), tmp, 0);
                CopyTree(Path.Combine(ex, "Global Folders", "Templates"), Path.Combine(tmp, Own), 0);     // templates the operator added
                foreach (var d in Directory.GetDirectories(ex)) if (Regex.IsMatch(Path.GetFileName(d), @"^[A-Z0-9]{3,8}(-\d+)?$") && Regex.IsMatch(Path.GetFileName(d), @"\d")) CopyTree(Path.Combine(d, "Templates"), Path.Combine(tmp, Own), 0);
                return Swap(tmp, "Winlink Express");
            }
            finally { Say(null, null); }
        }
        // Pat (the Winlink program CommsUnit runs) keeps the address of the newest set
        public static void Download()
        {
            if (Net.OfflineMode) throw new Exception("Not available while you're working offline.");
            if (busy.Length > 0) return; Say("Downloading", null);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null;
                try
                {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                    var info = Settings.Get("wlFormsUrl"); if (string.IsNullOrEmpty(info)) info = "https://api.getpat.io/v1/forms/standard-templates/latest";
                    var j = Program.Json.DeserializeObject(Encoding.UTF8.GetString(Get(info, 1024 * 1024))) as Dictionary<string, object>; string url = S(j, "archive_url");
                    Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && !u.IsLoopback)) throw new Exception("the download address wasn't understood");
                    var zip = Get(url, 80L * 1024 * 1024); var tmp = Fresh(); Unzip(zip, tmp);
                    // the set may sit in a folder of its own inside the zip
                    var v = Directory.GetFiles(tmp, "Standard_Forms_Version.dat", SearchOption.AllDirectories).FirstOrDefault(); string root = v == null ? tmp : Path.GetDirectoryName(v);
                    if (root != tmp) { var t2 = tmp + "2"; if (Directory.Exists(t2)) Directory.Delete(t2, true); Directory.Move(root, t2); Directory.Delete(tmp, true); tmp = t2; }
                    var mine = Path.Combine(Dir, Own); if (Directory.Exists(mine)) CopyTree(mine, Path.Combine(tmp, Own), 0);
                    Swap(tmp, "a download");
                }
                catch (Exception e) { err = "Couldn't download the Winlink forms: " + e.Message; Log.Write(err); }
                Say(null, err);
            });
        }
        static byte[] Get(string url, long max)
        {
            var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = "CommsUnit"; rq.Timeout = 30000; rq.ReadWriteTimeout = 60000; if (rq.RequestUri.IsLoopback) rq.Proxy = null;
            using (var rs = rq.GetResponse()) using (var ms = new MemoryStream()) { var src = rs.GetResponseStream(); var b = new byte[65536]; int n; while ((n = src.Read(b, 0, b.Length)) > 0) { ms.Write(b, 0, n); if (ms.Length > max) throw new Exception("too large"); } return ms.ToArray(); }
        }
        static void Unzip(byte[] zip, string to)
        {
            string root = Path.GetFullPath(to) + Path.DirectorySeparatorChar; long all = 0; Directory.CreateDirectory(to);
            using (var z = new ZipArchive(new MemoryStream(zip)))
                foreach (var e in z.Entries)
                {
                    if (e.Name.Length == 0 || !Kinds.Contains(Path.GetExtension(e.Name))) continue;
                    var p = Path.GetFullPath(Path.Combine(to, e.FullName.Replace('\\', '/'))); if (!p.StartsWith(root, StringComparison.Ordinal)) continue;
                    all += e.Length; if (e.Length > 8 * 1024 * 1024 || all > 200L * 1024 * 1024) throw new Exception("too large");
                    Directory.CreateDirectory(Path.GetDirectoryName(p)); using (var i = e.Open()) using (var o = File.Create(p)) i.CopyTo(o);
                }
        }

        // ---- the catalog
        static string Text(string f)
        {
            var b = File.ReadAllBytes(f);
            if (b.Length > 2 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            if (b.Length > 1 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(b); } catch { return Encoding.GetEncoding(1252).GetString(b); }
        }
        // "Key: value" when the line has one of the template's own keys
        static readonly Regex KeyRe = new Regex(@"^\s*(Form|ReplyTemplate|To|Cc|Subj|Subject|Msg|Def|SeqInc|SeqSet|Readonly|Type|Attach)\s*:(.*)$", RegexOptions.IgnoreCase);
        static Tuple<List<Tpl>, Dictionary<string, string>> Scan(string root)
        {
            var l = new List<Tpl>(); var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); if (!Directory.Exists(root)) return Tuple.Create(l, map);
            var all = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var f in all) { var n = Path.GetFileName(f); if (!n.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) && !map.ContainsKey(n)) map[n] = f; }
            foreach (var f in all.Where(x => x.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".0")))
                try
                {
                    var t = new Tpl { File = f, Name = Regex.Replace(Path.GetFileNameWithoutExtension(f), @"\s+", " ") }; bool is_ = false;
                    foreach (var line in Text(f).Split('\n'))
                    {
                        var m = KeyRe.Match(line.TrimEnd('\r')); if (!m.Success) continue; string k = m.Groups[1].Value.ToLowerInvariant(), v = m.Groups[2].Value.Trim();
                        if (k == "msg") { is_ = true; break; }
                        if (k == "form") { is_ = true; var p = v.Split(new[] { ',' }, 2); t.Input = Find(map, f, p[0]); t.Viewer = p.Length > 1 ? Find(map, f, p[1]) : null; }
                        else if (k == "replytemplate") t.Reply = Find(map, f, v);
                    }
                    if (!is_ || t.Input == null) continue;                  // a changelog, or a template whose page is missing
                    t.Id = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/'); int s = t.Id.LastIndexOf('/'); t.Cat = s < 0 ? "Other" : t.Id.Substring(0, s).Replace("/", " › "); l.Add(t);
                }
                catch (Exception qx) { Noticed.Note(qx); }
            return Tuple.Create(l, map);
        }
        static string Find(Dictionary<string, string> map, string near, string name)
        {
            name = (name ?? "").Trim(); if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null; name = Path.GetFileName(name.Replace('\\', '/'));
            foreach (var ext in new[] { "", ".html", ".htm", ".0" })
            {
                var p = near == null ? null : Path.Combine(Path.GetDirectoryName(near), name + ext); if (p != null && File.Exists(p) && Path.GetExtension(p).Length > 0) return p;
                string f; if (map.TryGetValue(name + ext, out f)) return f;
            }
            return null;
        }
        static void Load() { lock (gate) { if (cat != null) return; var r = Scan(Dir); cat = r.Item1; files = r.Item2; } }

        // ---- filling in
        static string Fmt(double v, string f) { return v.ToString(f, CultureInfo.InvariantCulture); }
        static Dictionary<string, string> Tags()
        {
            var inv = CultureInfo.InvariantCulture; DateTime n = DateTime.Now, u = DateTime.UtcNow; string call = WlMail.Call ?? "", na = "(Not available)"; var pos = Station.Pos();
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                { "MsgSender", call }, { "Callsign", call }, { "ProgramVersion", "CommsUnit " + Updater.CurrentText }, { "FormFolder", "." },
                { "DateTime", n.ToString("yyyy-MM-dd HH:mm:ss", inv) }, { "UDateTime", u.ToString("yyyy-MM-dd HH:mm:ss'Z'", inv) }, { "Date", n.ToString("yyyy-MM-dd", inv) }, { "UDate", u.ToString("yyyy-MM-dd'Z'", inv) },
                { "UDTG", u.ToString("ddHHmm'Z' MMM yyyy", inv).ToUpperInvariant() }, { "Time", n.ToString("HH:mm:ss", inv) }, { "UTime", u.ToString("HH:mm:ss'Z'", inv) }, { "Day", n.ToString("dddd", inv) }, { "UDay", u.ToString("dddd", inv) },
                { "InternetAvailable", Net.Online && !Net.OfflineMode ? "YES" : "NO" }, { "MsgIsReply", "False" }, { "MsgIsForward", "False" }, { "MsgIsAcknowledgement", "False" },
                { "MsgTo", "" }, { "MsgCc", "" }, { "MsgSubject", "" }, { "MsgBody", "" }, { "MsgP2P", "False" }, { "txtStr", "" }, { "SeqNum", Seq().ToString("000", inv) }, { "MsgSeqNum", Seq().ToString("000", inv) },
                { "GPSValid", pos == null ? "NO" : "YES" }, { "GridSquare", pos == null ? na : WlMail.Grid() }, { "GPS", na }, { "GPS_DECIMAL", na }, { "GPS_SIGNED_DECIMAL", na }, { "Latitude", "0.0000" }, { "Longitude", "0.0000" }, { "GPSLatitude", "0.0000" }, { "GPSLongitude", "0.0000" }, { "Speed", "" }, { "Course", "" } };
            if (pos != null)
            {
                double la = Convert.ToDouble(pos["lat"], inv), lo = Convert.ToDouble(pos["lon"], inv), a = Math.Abs(la), o = Math.Abs(lo); string ns = la < 0 ? "S" : "N", ew = lo < 0 ? "W" : "E";
                d["Latitude"] = d["GPSLatitude"] = Fmt(la, "0.0000"); d["Longitude"] = d["GPSLongitude"] = Fmt(lo, "0.0000");
                d["GPS_SIGNED_DECIMAL"] = Fmt(la, "0.0000") + " " + Fmt(lo, "0.0000"); d["GPS_DECIMAL"] = Fmt(a, "0.0000") + ns + " " + Fmt(o, "0.0000") + ew;
                d["GPS"] = Math.Floor(a).ToString("00", inv) + "-" + Fmt((a - Math.Floor(a)) * 60, "00.00") + ns + " " + Math.Floor(o).ToString("000", inv) + "-" + Fmt((o - Math.Floor(o)) * 60, "00.00") + ew;
            }
            return d;
        }
        static int Seq() { int n; return int.TryParse(Settings.Get("wlFormsSeq"), out n) ? n : 0; }
        static string Esc(string s) { return (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }
        // The page: <..> tags become {..} in a web page. What people typed is escaped, so it can't add code to it.
        static string Fill(string page, Dictionary<string, string> tags, Dictionary<string, string> vars)
        {
            var h = Regex.Replace(Text(page), @"http://\{FormServer\}:\{FormPort\}/?", "submit", RegexOptions.IgnoreCase);
            h = Regex.Replace(h, @"\{\s*var\s+([A-Za-z0-9_ .\-]{1,80}?)\s*\}", m => { string v; return vars.TryGetValue(m.Groups[1].Value, out v) || tags.TryGetValue(m.Groups[1].Value, out v) ? Esc(v) : ""; }, RegexOptions.IgnoreCase);
            h = Regex.Replace(h, @"\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}", m => { string v; return m.Groups[1].Value.StartsWith("MsgOriginal", StringComparison.OrdinalIgnoreCase) && vars.TryGetValue(m.Groups[1].Value, out v) || tags.TryGetValue(m.Groups[1].Value, out v) ? Esc(v) : m.Value; });
            var head = Regex.Match(h, @"<head(\s[^>]*)?>", RegexOptions.IgnoreCase); int at = head.Success ? head.Index + head.Length : 0;
            return h.Insert(at, Shim);
        }
        // In the sandbox a page has no storage and may not ask questions. The pages expect both: give them storage that lasts as
        // long as the page, and answer their one question, "submit the form?", with yes.
        const string Shim = "<script>(function(){function S(){var d=Object.create(null);return{getItem:function(k){return k in d?d[k]:null},setItem:function(k,v){d[k]=String(v)},removeItem:function(k){delete d[k]},clear:function(){d=Object.create(null)},key:function(i){var l=Object.keys(d);return i<l.length?l[i]:null},get length(){return Object.keys(d).length}}}" +
            "['localStorage','sessionStorage'].forEach(function(n){try{Object.defineProperty(window,n,{value:S(),configurable:true})}catch(e){}});" +
            "var c=window.confirm;window.confirm=function(m){return /form submission|submit/i.test(String(m))?true:c.call(window,m)};window.alert=function(m){if(/complete your form submission/i.test(String(m)))return;parent.postMessage({wlform:'say',text:String(m).slice(0,600)},'*')};" +
            // 3.73.0: a page made for a wide window is made small enough to fit; dark is the page's own colors turned around
            "var full=false,dark=false;function look(){var d=document.documentElement;d.style.zoom='';if(!full&&!P){var w=Math.max(d.scrollWidth,document.body?document.body.scrollWidth:0),v=d.clientWidth;if(w>v+4)d.style.zoom=Math.max(.4,(v-2)/w)}d.style.filter=dark&&!P?'invert(.92) hue-rotate(180deg)':'';d.style.background=dark&&!P?'#fff':''}var P=false;" +
            "window.addEventListener('message',function(e){if(e.source!==parent||!e.data||!e.data.wllook)return;full=!!e.data.full;dark=!!e.data.dark;look()});window.addEventListener('beforeprint',function(){P=true;look()});window.addEventListener('afterprint',function(){P=false;look()});window.addEventListener('resize',look);window.addEventListener('load',function(){look();parent.postMessage({wlform:'here'},'*')})})();</script>";
        static string Key(Open_ o)
        {
            var b = new byte[16]; using (var r = System.Security.Cryptography.RandomNumberGenerator.Create()) r.GetBytes(b); var k = BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
            o.At = Mono.Utc; lock (gate) { foreach (var x in open.Where(e => (Mono.Utc - e.Value.At).TotalHours > 24).Select(e => e.Key).ToList()) open.Remove(x); open[k] = o; } return k;
        }
        static Dictionary<string, object> Page(Open_ o, string title) { return new Dictionary<string, object> { { "key", Key(o) }, { "title", title } }; }
        // The incident chosen on the ICS forms page goes in the boxes the forms have for it
        static string Incident(string name, string mission)
        {
            if (string.IsNullOrWhiteSpace(name)) return ""; string full = string.IsNullOrWhiteSpace(mission) ? name : name + ", Mission " + mission;
            Func<string, string> js = x => Program.Json.Serialize(x ?? "").Replace("<", "\\u003c");
            return "<script>window.addEventListener('load',function(){setTimeout(function(){[[/^inc(ident)?_?name$/i," + js(full) + "],[/^mis(sion)?_?name$/i," + js(name) + "],[/^mis(sion)?_?num(ber)?$/i," + js(mission) + "]].forEach(function(p){document.querySelectorAll('input,textarea').forEach(function(e){if(p[0].test(e.name)&&!e.value&&p[1]&&e.type!=='hidden')e.value=p[1]})})},50)})</script>";
        }
        public static Dictionary<string, object> Start(string id, string incident, string mission)
        {
            Load(); Tpl t; lock (gate) t = cat.FirstOrDefault(x => x.Id == id); if (t == null) throw new Exception("That form isn't here any more. Update the forms.");
            var o = new Open_ { T = t, Vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), Base = Path.GetDirectoryName(t.Input) }; o.Html = Fill(t.Input, Tags(), o.Vars).Replace(Shim, Shim + Incident(incident, mission)); return Page(o, t.Name);
        }

        // ---- reading one that came in
        static Dictionary<string, string> Parse(string b64, Dictionary<string, string> par)
        {
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); byte[] raw = Convert.FromBase64String(b64 ?? ""); if (raw.Length > 2000000) throw new Exception("That form is too large.");
            var x = new XmlDocument { XmlResolver = null };
            using (var rd = XmlReader.Create(new MemoryStream(raw), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false })) x.Load(rd);
            if (x.DocumentElement == null || x.DocumentElement.Name != "RMS_Express_Form") throw new Exception("That attachment isn't a Winlink form.");
            foreach (var n in x.DocumentElement.ChildNodes.OfType<XmlElement>()) foreach (var v in n.ChildNodes.OfType<XmlElement>()) { if (n.Name == "form_parameters") par[v.Name] = v.InnerText; else if (n.Name == "variables") vars[v.Name] = v.InnerText; }
            return vars;
        }
        public static Dictionary<string, object> ParseOut(string b64)
        {
            var par = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var vars = Parse(b64, par); string show, rep; par.TryGetValue("display_form", out show); par.TryGetValue("reply_template", out rep); Load(); string f; lock (gate) f = Find(files, null, show);
            return new Dictionary<string, object> { { "display", show ?? "" }, { "reply", rep ?? "" }, { "here", f != null }, { "vars", vars.ToDictionary(k => k.Key, k => (object)k.Value) } };
        }
        // Winlink's attachment for a form filled in on CommsUnit's own page: it needs only the names, so the templates needn't be here
        public static Dictionary<string, object> Pack(string display, string reply, Dictionary<string, object> v)
        {
            if (!Regex.IsMatch(display ?? "", @"^[\w .\-]{3,80}\.html$") || v == null) throw new Exception("That form couldn't be made for Winlink.");
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var kv in v) vars[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture) ?? ""; var tags = Tags();
            foreach (var k in new[] { "MsgSender", "MsgTo", "MsgCc", "MsgSubject", "MsgBody", "MsgP2P", "txtStr", "MsgIsReply", "MsgIsForward", "MsgIsAcknowledgement", "MsgSeqNum" }) if (!vars.ContainsKey(k)) vars[k] = tags[k];
            return new Dictionary<string, object> { { "name", "RMS_Express_Form_" + Path.GetFileNameWithoutExtension(display) + ".xml" }, { "b64", Convert.ToBase64String(Xml(display, reply, vars)) } };
        }
        // A package of an incident's forms, and one from another CommsUnit
        public static string Zip(System.Collections.IEnumerable l)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                    foreach (var f in (l ?? new object[0]).OfType<Dictionary<string, object>>()) using (var o = z.CreateEntry(Regex.Replace(S(f, "name") ?? "file.txt", @"[^A-Za-z0-9._ \-]", "_"), CompressionLevel.Optimal).Open()) { var b = f.ContainsKey("b64") ? Convert.FromBase64String(S(f, "b64") ?? "") : new UTF8Encoding(false).GetBytes(S(f, "text") ?? ""); o.Write(b, 0, b.Length); }
                return Convert.ToBase64String(ms.ToArray());
            }
        }
        public static string PackageIn(string b64)
        {
            byte[] raw; try { raw = Convert.FromBase64String(b64 ?? ""); } catch { throw new Exception("Couldn't read that file."); }
            try
            {
                using (var z = new ZipArchive(new MemoryStream(raw)))
                {
                    var e = z.Entries.FirstOrDefault(x => x.Name == "CommsUnit-forms.json"); if (e == null || e.Length > 40L * 1024 * 1024) throw new Exception("That isn't a package of forms from CommsUnit.");
                    using (var rd = new StreamReader(e.Open(), Encoding.UTF8)) { var buf = new char[40 * 1024 * 1024]; int n = rd.ReadBlock(buf, 0, buf.Length); return new string(buf, 0, n); }
                }
            }
            catch (InvalidDataException) { throw new Exception("That isn't a package of forms from CommsUnit."); }
        }
        public static Dictionary<string, object> View(string b64)
        {
            Load(); var par = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var vars = Parse(b64, par); string show, rep; par.TryGetValue("display_form", out show); par.TryGetValue("reply_template", out rep);
            string f, r; lock (gate) { f = Find(files, null, show); r = Find(files, null, rep); }
            if (f == null || !Regex.IsMatch(f, @"\.html?$", RegexOptions.IgnoreCase)) throw new Exception("This form needs the template \"" + (show ?? "?") + "\", which isn't here. Get or update the forms on the Winlink forms page. The message text has the same answers.");
            var d = Page(new Open_ { Html = Fill(f, Tags(), vars), Base = Path.GetDirectoryName(f), Vars = vars }, Regex.Replace(Regex.Replace(Path.GetFileNameWithoutExtension(f), @"[_ ]+", " "), @"(?i)( initial)? viewer$", "")); d["reply"] = r != null && ReplyOf(r) != null; return d;
        }
        static Tpl ReplyOf(string file) { lock (gate) return cat.FirstOrDefault(x => x.File == file); }
        public static Dictionary<string, object> Reply(string b64, string body, string subject, string from)
        {
            Load(); var par = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var vars = Parse(b64, par); string rep; par.TryGetValue("reply_template", out rep);
            string f; lock (gate) f = Find(files, null, rep); var t = f == null ? null : ReplyOf(f); if (t == null) throw new Exception("This form has no reply form here.");
            vars["MsgOriginalBody"] = body ?? ""; vars["MsgOriginalSubject"] = subject ?? ""; vars["MsgOriginalSender"] = from ?? ""; vars["MsgIsReply"] = "True"; var tags = Tags(); tags["MsgIsReply"] = "True";
            return Page(new Open_ { T = t, Vars = vars, Base = Path.GetDirectoryName(t.Input), Html = Fill(t.Input, tags, vars), OrigBody = body ?? "" }, t.Name);
        }

        // ---- the pages themselves: /wlf/<key>/form, /submit, and pictures beside the template
        const string Box = "Content-Security-Policy: sandbox allow-scripts allow-forms allow-modals allow-popups allow-downloads\r\nReferrer-Policy: no-referrer\r\n";
        public static void Serve(string method, string path, string type, string body, Stream s)
        {
            var m = Regex.Match(path, @"^/wlf/([0-9a-f]{32})/(.+)$"); Open_ o = null; if (m.Success) lock (gate) open.TryGetValue(m.Groups[1].Value, out o);
            if (o == null) { HttpServer.Send(s, 404, "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<p>This form was closed. Open it again from the list.</p>"), Box); return; }
            string what = Uri.UnescapeDataString(m.Groups[2].Value);
            if (what == "form") { HttpServer.Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(o.Html), Box); return; }
            if (what == "submit" && method == "POST" && o.T != null)
            {
                string say;
                try { var r = Build(o, Posted(type, body)); lock (gate) o.Result = r; say = "<script>parent.postMessage({wlform:'done'},'*')</script><p>Done. The message is ready in Winlink.</p>"; }
                catch (Exception e) { Log.Write("Winlink forms: " + e.Message); say = "<p>That didn't work: " + Esc(e.Message) + "</p>"; }
                HttpServer.Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<!DOCTYPE html><body style=\"font:15px sans-serif;padding:30px\">" + say), Box); return;
            }
            string f = Path.GetFullPath(Path.Combine(o.Base, what.Replace('\\', '/'))), ext = Path.GetExtension(f).ToLowerInvariant(), root = Path.GetFullPath(Dir) + Path.DirectorySeparatorChar;
            var kinds = new Dictionary<string, string> { { ".png", "image/png" }, { ".jpg", "image/jpeg" }, { ".jpeg", "image/jpeg" }, { ".gif", "image/gif" }, { ".svg", "image/svg+xml" }, { ".css", "text/css" }, { ".js", "text/javascript" } };
            if (f.StartsWith(root, StringComparison.Ordinal) && kinds.ContainsKey(ext) && File.Exists(f)) HttpServer.Send(s, 200, kinds[ext], File.ReadAllBytes(f), Box); else HttpServer.Send(s, 404, "text/plain", new byte[0]);
        }
        public static Dictionary<string, object> Result(string key) { lock (gate) { Open_ o; if (!open.TryGetValue(key ?? "", out o) || o.Result == null) throw new Exception("The form isn't submitted yet."); return o.Result; } }
        static Dictionary<string, string> Posted(string type, string body)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); body = body ?? ""; Action<string, string> add = (k, v) => { k = k.Trim(); if (k.Length > 0 && !d.ContainsKey(k)) d[k] = v; };
            var bm = Regex.Match(type ?? "", "boundary=\"?([^\";]+)", RegexOptions.IgnoreCase);
            if (!bm.Success) { foreach (var kv in body.Split('&')) { int e = kv.IndexOf('='); if (e > 0) add(Uri.UnescapeDataString(kv.Substring(0, e).Replace('+', ' ')), Uri.UnescapeDataString(kv.Substring(e + 1).Replace('+', ' '))); } return d; }
            foreach (var part in body.Split(new[] { "--" + bm.Groups[1].Value }, StringSplitOptions.None).Skip(1))
            {
                int h = part.IndexOf("\r\n\r\n", StringComparison.Ordinal); if (h < 0) continue; var head = part.Substring(0, h); var n = Regex.Match(head, "[;\\s]name=\"([^\"]*)\"", RegexOptions.IgnoreCase); if (!n.Success || Regex.IsMatch(head, "filename=", RegexOptions.IgnoreCase)) continue;
                var v = part.Substring(h + 4); if (v.EndsWith("\r\n")) v = v.Substring(0, v.Length - 2); add(n.Groups[1].Value, v);
            }
            return d;
        }
        static Dictionary<string, object> Build(Open_ o, Dictionary<string, string> got)
        {
            var tags = Tags(); var vars = new Dictionary<string, string>(o.Vars, StringComparer.OrdinalIgnoreCase); foreach (var kv in got) vars[kv.Key] = kv.Value;
            foreach (var k in new[] { "MsgSender", "MsgTo", "MsgCc", "MsgSubject", "MsgBody", "MsgP2P", "txtStr", "MsgIsReply", "MsgIsForward", "MsgIsAcknowledgement", "MsgSeqNum" }) if (!vars.ContainsKey(k)) vars[k] = tags[k];
            Func<string, string> sub = l =>
            {
                l = Regex.Replace(l, @"<\s*var\s+([^<>]{1,80}?)\s*>", m => { string v; return vars.TryGetValue(m.Groups[1].Value, out v) ? v.Trim() : ""; }, RegexOptions.IgnoreCase);
                return Regex.Replace(l, @"<\s*([A-Za-z_][A-Za-z0-9_]*)\s*>", m => { string v; return tags.TryGetValue(m.Groups[1].Value, out v) || vars.TryGetValue(m.Groups[1].Value, out v) && m.Groups[1].Value.StartsWith("MsgOriginal", StringComparison.OrdinalIgnoreCase) ? v : m.Value; });
            };
            string to = "", cc = "", subj = ""; bool ro = false; var text = new List<string>(); bool inBody = false;
            foreach (var raw in Text(o.T.File).Replace("\r\n", "\n").Split('\n'))
            {
                if (inBody) { text.Add(sub(raw).TrimEnd()); continue; }
                var m = KeyRe.Match(raw); if (!m.Success) continue; string k = m.Groups[1].Value.ToLowerInvariant(), v = m.Groups[2].Value.Trim();
                if (k == "to") to = sub(v); else if (k == "cc") cc = sub(v); else if (k == "subj" || k == "subject") subj = sub(v); else if (k == "readonly") ro = v.StartsWith("t", StringComparison.OrdinalIgnoreCase);
                else if (k == "def") { int e = v.IndexOf('='); if (e > 0) vars[v.Substring(0, e).Trim()] = sub(v.Substring(e + 1).Trim()); }
                else if (k == "seqinc" || k == "seqset") { int n; bool num = int.TryParse(v, out n); Settings.Set("wlFormsSeq", (k == "seqset" ? n : Seq() + (num ? n : 1)).ToString(CultureInfo.InvariantCulture)); tags["SeqNum"] = tags["MsgSeqNum"] = Seq().ToString("000", CultureInfo.InvariantCulture); }
                else if (k == "msg") { inBody = true; if (v.Length > 0) text.Add(sub(v).TrimEnd()); }
            }
            var att = new List<object>(); Action<string, byte[]> file = (n, b) => att.Add(new Dictionary<string, object> { { "name", n }, { "b64", Convert.ToBase64String(b) } });
            // Some pages make a text file of their own (a CSV, a map file)
            foreach (var k in vars.Keys.Where(x => x.StartsWith("attached_text", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                string nk = "attached_file" + k.Substring(13), n; if (!vars.TryGetValue(nk, out n) || n.Trim().Length == 0) n = "FormData.txt"; var v = vars[k]; vars.Remove(k); vars.Remove(nk); if (v.Trim().Length > 0) file(n.Trim(), Encoding.UTF8.GetBytes(v));
            }
            if (o.T.Viewer != null) file("RMS_Express_Form_" + Path.GetFileNameWithoutExtension(o.T.Viewer) + ".xml", Xml(Path.GetFileName(o.T.Viewer), o.T.Reply == null ? "" : Path.GetFileName(o.T.Reply), vars));
            var body = string.Join("\n", text).Trim('\n');
            if (o.OrigBody != null && body.IndexOf("ORIGINAL", StringComparison.Ordinal) >= 0) body += "\n\n" + o.OrigBody;
            subj = Regex.Replace(subj, @"\s+", " ").Trim();
            return new Dictionary<string, object> { { "to", to.Trim() }, { "cc", cc.Trim() }, { "subject", subj.Length > 128 ? subj.Substring(0, 128) : subj }, { "body", body }, { "readonly", ro }, { "files", att }, { "incident", vars.Where(k => Regex.IsMatch(k.Key, "^(inc(ident)?_?name|mis(sion)?_?name|incident)$", RegexOptions.IgnoreCase)).Select(k => k.Value.Trim()).FirstOrDefault(x => x.Length > 0) ?? "" } };
        }
        static byte[] Xml(string display, string reply, Dictionary<string, string> vars)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, IndentChars = "  ", NewLineChars = "\r\n", NewLineHandling = NewLineHandling.None, CheckCharacters = false }))
                {
                    w.WriteStartElement("RMS_Express_Form"); w.WriteStartElement("form_parameters");
                    w.WriteElementString("xml_file_version", "1.0"); w.WriteElementString("rms_express_version", "CommsUnit " + Updater.CurrentText); w.WriteElementString("submission_datetime", DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
                    w.WriteElementString("senders_callsign", WlMail.Call ?? ""); w.WriteElementString("grid_square", WlMail.Grid()); w.WriteElementString("display_form", display); w.WriteElementString("reply_template", reply ?? "");
                    w.WriteEndElement(); w.WriteStartElement("variables");
                    foreach (var kv in vars.OrderBy(x => x.Key, StringComparer.Ordinal))
                    {
                        var n = kv.Key.ToLowerInvariant(); if (!Regex.IsMatch(n, @"^[a-z_][a-z0-9_.-]*$")) continue;
                        w.WriteElementString(n, Regex.Replace(kv.Value.Trim(), "[\x00-\x08\x0b\x0c\x0e-\x1f]", ""));
                    }
                    w.WriteEndElement(); w.WriteEndElement();
                }
                return ms.ToArray();
            }
        }
    }
}
