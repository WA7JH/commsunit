// CommsUnit. The Go-kit, updates and saved documents.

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
    // Reference documents kept on this computer for use without internet: the NIFOG and AUXFOG (downloaded from
    // CISA when there's internet) and any PDF the operator adds, such as a state FOG or a county TICP.
    static class RefDocs
    {
        static readonly object gate = new object();
        static string Dir { get { return Path.Combine(Program.AppDataDir, "reference"); } }
        static string IndexPath { get { return Path.Combine(Dir, "index.json"); } }
        public class Preset { public string Id, Title, Desc, Url, Version, Page, From = "CISA"; }
        public static readonly Preset[] Presets = {
            new Preset { Id = "nifog", Title = "NIFOG: National Interoperability Field Operations Guide", Desc = "Nationwide interoperability channels and frequencies, programming, and radio references (CISA).",
                Url = "https://www.cisa.gov/sites/default/files/2023-02/NIFOG%202.01%20508%20FINAL.pdf", Version = "2.01", Page = "https://www.cisa.gov/safecom/field-operations-guides" },
            new Preset { Id = "auxfog", Title = "AUXFOG: Auxiliary Communications Field Operations Guide", Desc = "Amateur and auxiliary communications references for supporting public safety (CISA).",
                Url = "https://www.cisa.gov/sites/default/files/publications/AUXFOG%20June%202016%20-%20508%20Reviewed%20-%20Final%20(2-16-17).pdf", Version = "1.1", Page = "https://www.cisa.gov/safecom/field-operations-guides" },
            new Preset { Id = "icsforms", Title = "ICS Forms Booklet: FEMA 502-2", Desc = "Every NIMS ICS form as a blank, with its purpose, who prepares it and block-by-block instructions (FEMA).",
                Url = "https://training.fema.gov/EMIWeb/IS/ICSResource/assets/ICS%20Forms/NIMS%20ICS%20Forms%20Booklet%20(v3).pdf", Version = "3 (September 2010)", Page = "https://training.fema.gov/icsresource/icsforms.aspx", From = "FEMA" },
            new Preset { Id = "emd078", Title = "EMD-078: Washington Emergency Worker Daily Activity Report", Desc = "The state's own blank form, to print and sign. To fill it in here, use the ICS forms page.",
                Url = "https://m.mil.wa.gov/asset/5ba420d733603", Version = "Rev. 12/2017", Page = "https://mil.wa.gov/", From = "Washington's Emergency Management Division" } };
        static List<Dictionary<string, object>> idx;
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : null; }
        static List<Dictionary<string, object>> Index()
        {
            if (idx != null) return idx; idx = new List<Dictionary<string, object>>();
            try { if (File.Exists(IndexPath)) { var a = Program.Json.DeserializeObject(File.ReadAllText(IndexPath)) as object[]; if (a != null) idx = a.OfType<Dictionary<string, object>>().ToList(); } } catch (Exception qx) { Noticed.Note(qx); }
            return idx;
        }
        static void Save() { try { Directory.CreateDirectory(Dir); File.WriteAllText(IndexPath, Program.Json.Serialize(idx)); } catch (Exception e) { Log.Write("Reference: couldn't save the list: " + e.Message); } }
        static readonly Dictionary<string, string> busy = new Dictionary<string, string>();
        static string FileOf(string id) { return Path.Combine(Dir, id + ".pdf"); }
        public static Dictionary<string, object> List()
        {
            var docs = new List<object>();
            lock (gate)
            {
                foreach (var p in Presets)
                {
                    var e = Index().FirstOrDefault(x => S(x, "id") == p.Id); string b; busy.TryGetValue(p.Id, out b);
                    docs.Add(new Dictionary<string, object> { { "id", p.Id }, { "title", p.Title }, { "desc", p.Desc }, { "preset", true }, { "page", p.Page }, { "from", p.From }, { "saved", e != null && File.Exists(FileOf(p.Id)) },
                        { "version", S(e, "version") ?? p.Version }, { "size", e != null ? e["size"] : 0 }, { "added", e != null ? e["added"] : 0 }, { "source", S(e, "source") ?? "" }, { "busy", b ?? "" } });
                }
                foreach (var e in Index().Where(x => !Presets.Any(p => p.Id == S(x, "id"))))
                    if (File.Exists(FileOf(S(e, "id")))) docs.Add(new Dictionary<string, object> { { "id", S(e, "id") }, { "title", S(e, "title") }, { "desc", S(e, "desc") ?? "" }, { "preset", false }, { "saved", true }, { "version", S(e, "version") ?? "" }, { "size", e["size"] }, { "added", e["added"] }, { "source", S(e, "source") ?? "" }, { "busy", "" } });
            }
            return new Dictionary<string, object> { { "docs", docs } };
        }
        static void Record(string id, string title, string version, string source, long size, string desc)
        {
            lock (gate)
            {
                Index().RemoveAll(x => S(x, "id") == id);
                Index().Add(new Dictionary<string, object> { { "id", id }, { "title", title }, { "version", version ?? "" }, { "source", source ?? "" }, { "size", size }, { "added", Jobs.Now() }, { "desc", desc ?? "" } });
                Save();
            }
            Events.Publish(new Dictionary<string, object> { { "type", "ref" } });
        }
        static void Busy(string id, string what) { lock (gate) { if (what == null) busy.Remove(id); else busy[id] = what; } Events.Publish(new Dictionary<string, object> { { "type", "ref" } }); }
        public static void Download(string id)
        {
            var p = Presets.FirstOrDefault(x => x.Id == id); if (p == null) throw new Exception("Unknown document.");
            if (Net.OfflineMode) throw new Exception("Not available while you're working offline.");
            lock (gate) if (busy.ContainsKey(id)) return;
            Busy(id, "Downloading");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string url = Settings.Get("refUrl." + id); if (string.IsNullOrEmpty(url)) url = p.Url;
                try
                {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                    var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + Tiles.UserAgent; rq.Timeout = 30000; rq.ReadWriteTimeout = 60000;
                    if (rq.RequestUri.IsLoopback) rq.Proxy = null;
                    byte[] data; using (var rs = (HttpWebResponse)rq.GetResponse()) using (var ms = new MemoryStream()) { var src = rs.GetResponseStream(); var buf = new byte[65536]; int n; while ((n = src.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > 60L * 1024 * 1024) throw new Exception("too large"); } data = ms.ToArray(); }
                    if (data.Length < 5 || Encoding.ASCII.GetString(data, 0, 5) != "%PDF-") throw new Exception(p.From + "'s site didn't send a PDF (the address may have changed)");
                    Directory.CreateDirectory(Dir); File.WriteAllBytes(FileOf(id) + ".tmp", data); if (File.Exists(FileOf(id))) File.Delete(FileOf(id)); File.Move(FileOf(id) + ".tmp", FileOf(id));
                    Record(id, p.Title, p.Version, url, data.Length, p.Desc); Log.Write("Reference: saved " + p.Title.Split(':')[0] + " (" + (data.Length / 1048576.0).ToString("0.0") + " MB)");
                    Busy(id, null);
                }
                catch (Exception ex) { Log.Write("Reference: couldn't download " + p.Title.Split(':')[0] + ": " + ex.Message); Busy(id, null); Events.Publish(new Dictionary<string, object> { { "type", "ref" }, { "error", "Couldn't download " + p.Title.Split(':')[0] + ": " + ex.Message } }); }
            });
        }
        // A PDF the operator chose. For a preset (a newer NIFOG, say) it replaces the saved copy.
        public static void Import(string id, string title, string version, string name, string b64)
        {
            byte[] data; try { data = Convert.FromBase64String(b64 ?? ""); } catch { throw new Exception("Couldn't read that file."); }
            if (data.Length < 5 || Encoding.ASCII.GetString(data, 0, 5) != "%PDF-") throw new Exception("That isn't a PDF.");
            var p = Presets.FirstOrDefault(x => x.Id == id);
            if (p == null) { id = "doc-" + Guid.NewGuid().ToString("N").Substring(0, 8); title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(name ?? "Document") : title.Trim(); }
            Directory.CreateDirectory(Dir); File.WriteAllBytes(FileOf(id), data);
            Record(id, p != null ? p.Title : title, string.IsNullOrWhiteSpace(version) ? (p != null ? "" : "") : version.Trim(), "Added from " + (name ?? "a file"), data.Length, p != null ? p.Desc : "");
            Log.Write("Reference: added " + (p != null ? p.Title.Split(':')[0] : title));
        }
        public static void Delete(string id)
        {
            lock (gate) { Index().RemoveAll(x => S(x, "id") == id); Save(); }
            try { if (File.Exists(FileOf(id))) File.Delete(FileOf(id)); } catch (Exception qx) { Noticed.Note(qx); }
            Events.Publish(new Dictionary<string, object> { { "type", "ref" } });
        }
        public static void Serve(string path, Stream s)
        {
            var m = System.Text.RegularExpressions.Regex.Match(path, @"^/ref/([a-z0-9-]{2,20})\.pdf$");
            if (!m.Success || !File.Exists(FileOf(m.Groups[1].Value))) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("not saved on this computer")); return; }
            HttpServer.Send(s, 200, "application/pdf", File.ReadAllBytes(FileOf(m.Groups[1].Value)));
        }
    }

    // ---------------------------------------------------------------- Updates (3.14): checks GitHub about once a day, or gets the
    // update from the services host over the links. Installing swaps the program file (Windows lets a running .exe be renamed),
    // keeps the old one for Roll back, and restarts on the same address so open windows reconnect by themselves.
    // 3.44: the go-kit. One folder (a USB drive, or anywhere) with CommsUnit and everything it needs, so the station can
    // be run from it on any Windows PC, or installed from it, without internet:
    //   CommsUnit\         CommsUnit, Dire Wolf and portable.txt (CommsUnit run from here keeps its settings in data\)
    //   CommsUnit\data\    the kit's own station: settings, Winlink mail and Pat, map tiles seen so far (copied once)
    //   Installers\        VARA FM and VARA HF, from Winlink's download site (registration stays on each PC)
    //   Drivers\           the Silicon Labs CP210x driver, and where to get the others
    //   Updates\           the newest CommsUnit release, for updating or installing without internet
    static class GoKit
    {
        public static string KitDir { get { var d = Settings.Get("kitDir"); if (!string.IsNullOrEmpty(d)) return d; return Program.Portable ? Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/')) : null; } }
        static volatile bool busy; static string step = "", lastErr = "";
        static string Manifest { get { return Path.Combine(KitDir, "kit.json"); } }
        static Dictionary<string, object> Load()
        {
            try { if (KitDir != null && File.Exists(Manifest)) return Program.Json.DeserializeObject(File.ReadAllText(Manifest)) as Dictionary<string, object> ?? new Dictionary<string, object>(); } catch (Exception qx) { Noticed.Note(qx); }
            return new Dictionary<string, object>();
        }
        static void Save(Dictionary<string, object> m) { try { File.WriteAllText(Manifest, Program.Json.Serialize(m)); } catch (Exception qx) { Noticed.Note(qx); } }
        static void Item(Dictionary<string, object> m, string key, string name, string ver, string state, string path, string note)
        {
            m[key] = new Dictionary<string, object> { { "name", name }, { "ver", ver ?? "" }, { "state", state }, { "path", path ?? "" }, { "note", note ?? "" }, { "at", Jobs.Now() } };
            Save(m); Pub();
        }
        static void Pub() { try { var st = Status(); st["type"] = "gokit"; Events.Publish(st); } catch (Exception qx) { Noticed.Note(qx); } }
        public static Dictionary<string, object> Status()
        {
            var m = Load(); var items = new List<object>();
            foreach (var k in new[] { "commsunit", "station", "direwolf", "pat", "varafm", "varahf", "cp210x", "otherdrivers", "release", "maps", "mappack" })
            { object v; if (m.TryGetValue(k, out v)) { var d = v as Dictionary<string, object>; if (d != null) { d["key"] = k; items.Add(d); } } }
            string free = null;
            try { if (KitDir != null && Directory.Exists(KitDir)) { var di = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(KitDir))); free = (di.AvailableFreeSpace / 1048576) + " MB free on " + di.Name; } } catch (Exception qx) { Noticed.Note(qx); }
            return new Dictionary<string, object> { { "dir", KitDir ?? "" }, { "busy", busy }, { "step", step }, { "error", lastErr }, { "items", items },
                { "portable", Program.Portable }, { "free", free ?? "" }, { "exists", KitDir != null && Directory.Exists(KitDir) } };
        }
        public static void SetDir(string d)
        {
            d = (d ?? "").Trim();
            if (d.Length > 0 && !Path.IsPathRooted(d)) throw new Exception("Choose a full folder path, like E:\\CommsUnit Kit.");
            Settings.Set("kitDir", d.Length == 0 ? null : d); Pub();
        }
        public static void Build()
        {
            if (KitDir == null) throw new Exception("Choose where the kit goes first.");
            if (busy) throw new Exception("The kit is already being built.");
            busy = true; lastErr = ""; step = "Starting"; Pub();
            ThreadPool.QueueUserWorkItem(_ => { try { BuildOnce(); } catch (Exception ex) { lastErr = ex.Message; Log.Write("Go-kit: " + ex.Message); } finally { busy = false; step = ""; Pub(); } });
        }
        static void Copy(string from, string to) { Directory.CreateDirectory(Path.GetDirectoryName(to)); if (Path.GetFullPath(from) == Path.GetFullPath(to)) return; File.Copy(from, to, true); }
        static int CopyTree(string from, string to, Func<string, bool> skip)
        {
            int n = 0; if (!Directory.Exists(from)) return 0;
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = f.Substring(from.TrimEnd('\\', '/').Length).TrimStart('\\', '/');
                if (skip != null && skip(rel)) continue;
                try { Copy(f, Path.Combine(to, rel)); n++; } catch (Exception qx) { Noticed.Note(qx); }   // a file in use (a log) is left out
            }
            return n;
        }
        static HttpWebResponse Get(string url, int ms) { var q = (HttpWebRequest)WebRequest.Create(url); q.UserAgent = "CommsUnit"; q.Timeout = ms; q.ReadWriteTimeout = Math.Max(ms, 120000); return (HttpWebResponse)q.GetResponse(); }
        static void Download(string url, string to) { Directory.CreateDirectory(Path.GetDirectoryName(to)); var tmp = to + ".part"; using (var r = Get(url, 30000)) using (var o = File.Create(tmp)) r.GetResponseStream().CopyTo(o); if (File.Exists(to)) File.Delete(to); File.Move(tmp, to); }
        static void BuildOnce()
        {
            string kit = KitDir; Directory.CreateDirectory(kit);
            var m = Load(); string app = Path.Combine(kit, "CommsUnit"), base0 = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            Log.Write("Go-kit: building in " + kit);
            // 1. CommsUnit and Dire Wolf (the folder CommsUnit runs from, and Dire Wolf's if it's elsewhere)
            step = "Copying CommsUnit and Dire Wolf"; Pub();
            Func<string, bool> skipTop = rel => rel.Contains("\\") || rel.Contains("/") || rel.EndsWith(".old") || rel.EndsWith(".log") || rel.EndsWith(".part");
            int n = CopyTree(base0, app, skipTop);
            if (!string.Equals(Path.GetFullPath(Program.ToolDir), Path.GetFullPath(base0), StringComparison.OrdinalIgnoreCase)) n += CopyTree(Program.ToolDir, app, skipTop);
            File.WriteAllText(Path.Combine(app, "portable.txt"), "CommsUnit started from this folder keeps its settings, mail and maps in the data folder next to it.\r\n");
            Item(m, "commsunit", "CommsUnit (portable)", Updater.CurrentText, "ok", app, n + " files. Run CommsUnit.exe from this folder on any Windows PC.");
            bool dw = File.Exists(Path.Combine(app, "direwolf.exe")) || File.Exists(Path.Combine(app, "direwolf"));
            Item(m, "direwolf", "Dire Wolf", dw ? "included" : "", dw ? "ok" : "missing", app, dw ? "In the CommsUnit folder, where CommsUnit expects it." : "Dire Wolf wasn't found next to CommsUnit on this PC, so it isn't in the kit.");
            // 2. The station: copied once, then the kit keeps its own
            string data = Path.Combine(app, "data");
            if (Program.Portable && string.Equals(Path.GetFullPath(Program.AppDataDir), Path.GetFullPath(data), StringComparison.OrdinalIgnoreCase))
                Item(m, "station", "Your station", "", "ok", data, "This CommsUnit is running from the kit, so the kit's station is the one in use.");
            else if (!Directory.Exists(data))
            {
                step = "Copying your station (settings, mail, maps)"; Pub();
                int k = CopyTree(Program.AppDataDir, data, rel => rel.StartsWith("updates") || rel.StartsWith("shares") || rel.EndsWith(".log") || rel.EndsWith("instance.txt") || rel.EndsWith(".part"));
                Item(m, "station", "Your station", "", "ok", data, "Copied " + k + " files from this PC: settings, connections, Winlink mail and Pat, and the map tiles seen so far. From now on the kit keeps its own; this PC's station isn't changed.");
            }
            else Item(m, "station", "Your station", "", "ok", data, "Kept: the kit already has its own station (settings, mail, maps). Rebuilding the kit doesn't overwrite it.");
            // 3. Pat
            step = "Pat"; Pub();
            try
            {
                if (!File.Exists(WlMail.PatExe)) WlMail.InstallPat(); else try { WlMail.UpdatePat(); } catch (Exception qx) { Noticed.Note(qx); }   // no internet: the one we have
                string pk = Path.Combine(kit, "Pat", "pat.exe"); Copy(WlMail.PatExe, pk);
                string inData = Path.Combine(data, "winlink", "pat", "pat.exe"); if (Directory.Exists(data)) Copy(WlMail.PatExe, inData);
                if (File.Exists(ArdopCopy.CfPath) && Directory.Exists(data)) Copy(ArdopCopy.CfPath, Path.Combine(data, "winlink", "ardopcf", Path.GetFileName(ArdopCopy.CfPath)));
                Thread.Sleep(2500);
                if (!File.Exists(pk)) Item(m, "pat", "Pat (Winlink)", Settings.Get("wlPatVer"), "blocked", pk, "Windows Security removed pat.exe from the kit (a false positive). Allow it in Protection history, then rebuild.");
                else Item(m, "pat", "Pat (Winlink)", Settings.Get("wlPatVer"), "ok", pk, "Also in the kit's station, so Winlink works from the kit.");
            }
            catch (Exception ex) { Item(m, "pat", "Pat (Winlink)", "", "failed", "", WlMail.Blocked(ex.Message) ?? ex.Message); }
            // 4. VARA installers, from Winlink's download site
            step = "VARA installers"; Pub();
            try
            {
                string list; using (var r = Get("https://downloads.winlink.org/VARA%20Products/", 20000)) using (var sr = new StreamReader(r.GetResponseStream())) list = sr.ReadToEnd();
                foreach (var kv in new[] { new[] { "varafm", "VARA FM" }, new[] { "varahf", "VARA HF" } })
                {
                    var mm = System.Text.RegularExpressions.Regex.Match(list, "href=\"([^\"]*" + kv[1].Replace(" ", "(?:%20| )") + "(?:%20| )v([0-9.]+)[^\"]*setup\\.zip)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (!mm.Success) { Item(m, kv[0], kv[1] + " installer", "", "failed", "", "Winlink's download page didn't list it. Get it from rosmodem.wordpress.com."); continue; }
                    string href = System.Net.WebUtility.HtmlDecode(mm.Groups[1].Value), ver = mm.Groups[2].Value;
                    string url = href.StartsWith("http") ? href : new Uri(new Uri("https://downloads.winlink.org/VARA%20Products/"), href).ToString();
                    string to = Path.Combine(kit, "Installers", kv[1] + " v" + ver + " setup.zip");
                    if (!File.Exists(to)) { step = "Downloading " + kv[1] + " " + ver; Pub(); Download(url, to); foreach (var old in Directory.GetFiles(Path.Combine(kit, "Installers"), kv[1] + " v*setup.zip")) if (old != to) try { File.Delete(old); } catch (Exception qx) { Noticed.Note(qx); } }
                    Item(m, kv[0], kv[1] + " installer", ver, "ok", to, "Run it on each PC. Then import your Go Mobile file there to add your registration, or enter it by hand.");
                }
            }
            catch (Exception ex) { foreach (var k in new[] { "varafm", "varahf" }) if (!m.ContainsKey(k)) Item(m, k, k == "varafm" ? "VARA FM installer" : "VARA HF installer", "", "failed", "", "Couldn't reach Winlink's download site: " + ex.Message); }
            // 5. Drivers
            step = "Drivers"; Pub();
            try
            {
                string to = Path.Combine(kit, "Drivers", "CP210x_Universal_Windows_Driver.zip");
                Download("https://www.silabs.com/documents/public/software/CP210x_Universal_Windows_Driver.zip", to);
                Item(m, "cp210x", "Silicon Labs CP210x driver", "", "ok", to, "For the Digirig, IC-7300, TS-590, FT-991A and most radio cables. Unzip it, right-click silabser.inf, Install.");
            }
            catch (Exception ex) { Item(m, "cp210x", "Silicon Labs CP210x driver", "", "failed", "", ex.Message); }
            string links = Path.Combine(kit, "Drivers", "Other drivers.txt");
            File.WriteAllText(links, "Drivers that have to be downloaded from the maker's own site (save them in this folder):\r\n\r\n"
                + "FTDI (many programming cables, SignaLink-style interfaces): https://ftdichip.com/drivers/vcp-drivers/\r\n"
                + "Kenwood TH-D74/TH-D75 USB (virtual COM port): https://www.kenwood.com/i/products/info/amateur/software_download.html\r\n"
                + "Icom USB driver (IC-7300, IC-705, IC-9700, IC-7100, IC-7610): https://www.icomjapan.com/support/\r\n"
                + "Yaesu virtual COM port driver (FT-991A, FTDX10, FTDX101, FT-710): https://www.yaesu.com/ (Support, then the radio's page)\r\n");
            Item(m, "otherdrivers", "Other drivers (FTDI, Kenwood, Icom, Yaesu)", "", "links", links, "Their makers don't allow direct downloads; the file has each one's page. Save them in the Drivers folder.");
            // 6. The newest CommsUnit release, for updates without internet
            step = "The newest CommsUnit release"; Pub();
            try
            {
                string json; using (var r = Get("https://api.github.com/repos/WA7JH/commsunit/releases/latest", 20000)) using (var sr = new StreamReader(r.GetResponseStream())) json = sr.ReadToEnd();
                var rel = Program.Json.DeserializeObject(json) as Dictionary<string, object>; string tag = Convert.ToString(rel["tag_name"]).TrimStart('v');
                var asset = ((System.Collections.IEnumerable)rel["assets"]).OfType<Dictionary<string, object>>().FirstOrDefault(a => Convert.ToString(a["name"]).EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
                if (asset == null) throw new Exception("the release has no zip");
                string to = Path.Combine(kit, "Updates", "CommsUnit-" + tag + ".zip");
                if (!File.Exists(to)) { Download(Convert.ToString(asset["browser_download_url"]), to); foreach (var old in Directory.GetFiles(Path.Combine(kit, "Updates"), "CommsUnit-*.zip")) if (old != to) try { File.Delete(old); } catch (Exception qx) { Noticed.Note(qx); } }
                Item(m, "release", "CommsUnit release " + tag, tag, "ok", to, "Unzip it into a Dire Wolf folder to install CommsUnit on a PC. A CommsUnit without internet updates from it.");
            }
            catch (Exception ex) { Item(m, "release", "CommsUnit release", "", "failed", "", ex.Message); }
            // 7. Maps: what's been seen, in the station copy
            try
            {
                string td = Path.Combine(data, "tiles"); int t = Directory.Exists(td) ? Directory.GetFiles(td, "*.png", SearchOption.AllDirectories).Length : 0;
                Item(m, "maps", "Map tiles", t + " tiles", t > 0 ? "ok" : "none", td, "Every part of the map viewed before the kit's station was copied (and everything viewed from the kit since) works without internet.");
            }
            catch (Exception qx) { Noticed.Note(qx); }
            // 8. The map pack (3.52.0), into the kit's station
            try
            {
                var packs = MapPack.Paths().Where(File.Exists).ToList(); string kdir = Path.Combine(data, MapPack.Folder); long sum = 0;
                if (packs.Count == 0) { m.Remove("mappack"); }
                else
                {
                    var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (var from in packs) {   // 3.94.0: every map, not only one
                    step = "Map pack"; Pub(); string dir = kdir, to = Path.Combine(dir, Path.GetFileName(from)); var fi = new FileInfo(from); keep.Add(to); sum += fi.Length;
                    bool same = File.Exists(to) && (Path.GetFullPath(to) == Path.GetFullPath(from) || (new FileInfo(to).Length == fi.Length && File.GetLastWriteTimeUtc(to) == fi.LastWriteTimeUtc));
                    if (!same) { Directory.CreateDirectory(dir); File.Copy(from, to + ".part", true); if (File.Exists(to)) File.Delete(to); File.Move(to + ".part", to); File.SetLastWriteTimeUtc(to, fi.LastWriteTimeUtc); }
                    }
                    foreach (var old in Directory.GetFiles(kdir)) if (!keep.Contains(old)) try { File.Delete(old); } catch (Exception qx) { Noticed.Note(qx); }
                    Item(m, "mappack", packs.Count == 1 ? "Map pack" : packs.Count + " maps", (sum / 1048576) + " MB", "ok", kdir, "The kit's CommsUnit finds it by itself.");
                }
            }
            catch (Exception ex) { Item(m, "mappack", "Map pack", "", "failed", "", ex.Message + " (a file over 4 GB needs a drive formatted as exFAT or NTFS)"); }
            File.WriteAllText(Path.Combine(kit, "README.txt"), "CommsUnit go-kit, built " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " by CommsUnit " + Updater.CurrentText + ".\r\n\r\n"
                + "Run the station from here: CommsUnit\\CommsUnit.exe. It keeps its settings, mail and maps in CommsUnit\\data.\r\n"
                + "Install on a PC: Updates\\CommsUnit-<version>.zip (unzip it into a Dire Wolf folder).\r\n"
                + "Winlink: Pat is included. VARA FM and VARA HF: Installers folder (install on each PC; a Go Mobile file adds your registration).\r\n"
                + "Drivers: Drivers folder; Other drivers.txt says where to get the rest.\r\n");
            m["built"] = Jobs.Now(); Save(m);
            Log.Write("Go-kit: built in " + kit);
        }
        // An update without internet: the kit's release, when it's newer than this CommsUnit.
        public static bool OfferUpdate()
        {
            try
            {
                var d = KitDir; if (d == null) return false; var u = Path.Combine(d, "Updates"); if (!Directory.Exists(u)) return false;
                foreach (var z in Directory.GetFiles(u, "CommsUnit-*.zip"))
                {
                    Version v; if (!Version.TryParse(Path.GetFileNameWithoutExtension(z).Substring(10), out v) || !(v > Updater.Current3)) continue;
                    var tmp = Path.Combine(Updater.Dir, "from-kit.zip"); Directory.CreateDirectory(Updater.Dir); File.Copy(z, tmp, true);
                    Updater.Adopt(tmp, "the go-kit"); return true;
                }
            }
            catch (Exception ex) { Log.Write("Go-kit: couldn't use the kit's update: " + ex.Message); }
            return false;
        }
        public static void Open(string path)
        {
            if (string.IsNullOrEmpty(path)) path = KitDir;
            var kit = KitDir; if (kit == null || !Path.GetFullPath(path).StartsWith(Path.GetFullPath(kit), StringComparison.OrdinalIgnoreCase)) throw new Exception("That isn't in the kit.");
            if (!Program.IsWindows) throw new Exception("Open it from the kit folder: " + path);
            Process.Start(new ProcessStartInfo(File.Exists(path) ? "explorer.exe" : path) { Arguments = File.Exists(path) ? "/select,\"" + path + "\"" : "", UseShellExecute = true });
        }
    }

    static class Updater
    {
        const string Latest = "https://api.github.com/repos/WA7JH/commsunit/releases/latest";
        public static string Dir { get { return Path.Combine(Program.AppDataDir, "updates"); } }
        public static string ZipPath { get { return Path.Combine(Dir, "CommsUnit-update.zip"); } }
        static string InfoPath { get { return Path.Combine(Dir, "update.json"); } }
        static string Staged { get { return Path.Combine(Dir, "staged"); } }
        static readonly object gate = new object();
        static Timer timer; static volatile bool busy; static string lastErr = "", detail = "";
        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }
        public static string CurrentText { get { return Current.ToString(3); } }
        public static bool AutoCheck { get { return Settings.Get("updCheck") != "false"; } }
        public static bool AutoInstall { get { return Settings.Get("updAuto") == "true"; } }
        static Version V(string s) { try { s = (s ?? "").Trim().TrimStart('v', 'V'); var v = new Version(s); return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); } catch { return null; } }
        static Version Cur3 { get { var c = Current; return new Version(c.Major, c.Minor, Math.Max(0, c.Build)); } }
        public static Version Current3 { get { return Cur3; } }

        public static Dictionary<string, object> Info()
        {
            try { return File.Exists(InfoPath) ? Program.Json.DeserializeObject(File.ReadAllText(InfoPath)) as Dictionary<string, object> : null; } catch { return null; }
        }
        // The version waiting in the update file, whether or not it's newer than this one (the services host shares it either way).
        public static string ZipVersion { get { var i = Info(); return i != null && File.Exists(ZipPath) ? Convert.ToString(i["ver"]) : null; } }
        public static string Available
        {
            get { var z = ZipVersion; var v = V(z); return v != null && v > Cur3 ? z : null; }
        }

        public static void Init()
        {
            try { var exe = Assembly.GetExecutingAssembly().Location; if (File.Exists(exe + ".bad")) Clear(exe + ".bad"); } catch (Exception qx) { Noticed.Note(qx); }
            CleanUp();
            timer = new Timer(_ => Tick(), null, 120000, 3600000);
        }
        static void Tick()
        {
            try
            {
                long last; long.TryParse(Settings.Get("updLast") ?? "0", out last);
                if (AutoCheck && Mono.Since(last) > 55L * 60000) Check(false);   // 3.29: hourly
                if (AutoInstall && Available != null && !busy) { Log.Write("Updates: installing " + Available + " automatically"); Install(); }
            }
            catch (Exception ex) { Log.Write("Updates: " + ex.Message); }
        }

        static void Pub() { Events.Publish(new Dictionary<string, object> { { "type", "update" }, { "ts", Jobs.Now() } }); }
        static WebResponse Get(string url, int timeoutMs)
        {
            var rq = (HttpWebRequest)WebRequest.Create(url);
            rq.UserAgent = "CommsUnit/" + CurrentText + " (+https://github.com/WA7JH/commsunit)"; rq.Accept = url.Contains("api.github.com") ? "application/vnd.github+json" : "*/*";
            rq.Timeout = timeoutMs; rq.ReadWriteTimeout = timeoutMs; rq.AllowAutoRedirect = true;
            return rq.GetResponse();
        }

        // Ask GitHub for the latest release; download it when it's newer than this version.
        public static string Check(bool manual)
        {
            if (busy) return "Already checking.";
            busy = true; detail = "Checking for updates"; Pub();
            try
            {
                if (Net.OfflineMode) throw new Exception("working offline");
                string json; using (var r = Get(Settings.Get("updBase") ?? Latest, 20000)) using (var sr = new StreamReader(r.GetResponseStream())) json = sr.ReadToEnd();
                var rel = Program.Json.DeserializeObject(json) as Dictionary<string, object>;
                string tag = Convert.ToString(rel["tag_name"]); var ver = V(tag);
                Settings.Set("updLast", Jobs.Now().ToString()); lastErr = "";
                if (ver == null) throw new Exception("GitHub's latest release has no version number");
                Settings.Set("updLatest", ver.ToString(3));
                if (!(ver > Cur3)) { Log.Write("Updates: " + CurrentText + " is the latest"); return "CommsUnit " + CurrentText + " is the latest version."; }
                var i = Info(); if (i != null && Convert.ToString(i["ver"]) == ver.ToString(3) && File.Exists(ZipPath)) return "CommsUnit " + ver.ToString(3) + " is ready to install.";
                Dictionary<string, object> asset = null;
                foreach (var a in ((System.Collections.IEnumerable)rel["assets"]).OfType<Dictionary<string, object>>())
                    if (Convert.ToString(a["name"]).EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { asset = a; break; }
                if (asset == null) throw new Exception("the " + ver.ToString(3) + " release has no zip");
                detail = "Downloading CommsUnit " + ver.ToString(3); Pub();
                Directory.CreateDirectory(Dir); string tmp = ZipPath + ".part";
                using (var r = Get(Convert.ToString(asset["browser_download_url"]), 120000)) using (var o = File.Create(tmp)) r.GetResponseStream().CopyTo(o);
                object dg; string digest = asset.TryGetValue("digest", out dg) ? Convert.ToString(dg) : "";
                if (digest.StartsWith("sha256:"))
                {
                    string have; using (var h = System.Security.Cryptography.SHA256.Create()) using (var f = File.OpenRead(tmp)) have = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                    if (have != digest.Substring(7).ToLowerInvariant()) { File.Delete(tmp); throw new Exception("the download didn't match GitHub's checksum; it will try again later"); }
                }
                Adopt(tmp, "GitHub");
                return Available != null ? "CommsUnit " + Available + " is ready to install." : "Checked.";
            }
            catch (Exception ex) { if (GoKit.OfferUpdate()) return "No internet, so CommsUnit " + Available + " comes from the go-kit. It's ready to install."; lastErr = ex.Message; Log.Write("Updates: couldn't check: " + ex.Message); if (manual) throw new Exception("Couldn't check for updates: " + ex.Message); return null; }
            finally { busy = false; detail = ""; Pub(); }
        }

        // A downloaded (or copied) zip: unpack it, make sure it's CommsUnit and newer, and keep it ready.
        public static void Adopt(string zip, string from)
        {
            lock (gate)
            {
                string ver = Stage(zip);
                string notes = Notes(ver);
                if (Path.GetFullPath(zip) != Path.GetFullPath(ZipPath)) { if (File.Exists(ZipPath)) File.Delete(ZipPath); File.Move(zip, ZipPath); }
                File.WriteAllText(InfoPath, Program.Json.Serialize(new Dictionary<string, object> { { "ver", ver }, { "from", from }, { "notes", notes }, { "got", Jobs.Now() } }));
                var v = V(ver);
                Log.Write("Updates: CommsUnit " + ver + " from " + from + (v > Cur3 ? " is ready to install" : " saved (this station already has " + CurrentText + ")"));
            }
            Pub();
            if (AutoInstall && Available != null) ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(5000); try { Install(); } catch (Exception ex) { Log.Write("Updates: " + ex.Message); } });
        }
        static string Stage(string zip)
        {
            if (Directory.Exists(Staged)) Directory.Delete(Staged, true);
            Directory.CreateDirectory(Staged);
            using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
                foreach (var e in z.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name) || e.FullName.Contains("..")) continue;
                    using (var src = e.Open()) using (var o = File.Create(Path.Combine(Staged, e.Name))) src.CopyTo(o);   // flat: the release zip has no folders
                }
            string exe = Path.Combine(Staged, "CommsUnit.exe");
            if (!File.Exists(exe)) throw new Exception("the update has no CommsUnit.exe");
            var an = AssemblyName.GetAssemblyName(exe);
            if (an.Name != "CommsUnit") throw new Exception("the update isn't CommsUnit");
            return new Version(an.Version.Major, an.Version.Minor, Math.Max(0, an.Version.Build)).ToString(3);
        }
        static string Notes(string ver)
        {
            try
            {
                var lines = File.ReadAllLines(Path.Combine(Staged, "README - CommsUnit.txt")).ToList();
                int a = lines.IndexOf("What's new in " + ver); if (a < 0) return "";
                var o = new List<string>(); for (int i = a + 1; i < lines.Count && !lines[i].StartsWith("What's new in "); i++) o.Add(lines[i]);
                return string.Join("\n", o).Trim();
            }
            catch { return ""; }
        }

        public static Dictionary<string, object> Status()
        {
            var i = Info(); long last; long.TryParse(Settings.Get("updLast") ?? "0", out last);
            string exe = Assembly.GetExecutingAssembly().Location; string prev = null;
            try { if (File.Exists(exe + ".old")) { var an = AssemblyName.GetAssemblyName(exe + ".old"); prev = new Version(an.Version.Major, an.Version.Minor, Math.Max(0, an.Version.Build)).ToString(3); } } catch (Exception qx) { Noticed.Note(qx); }
            var x = Links.XferOf("update");
            return new Dictionary<string, object> {
                { "current", CurrentText }, { "available", Available }, { "notes", Available != null && i != null ? i["notes"] : "" }, { "from", Available != null && i != null ? i["from"] : "" },
                { "checking", busy }, { "detail", x != null && x.State == "copying" ? "Copying the update from " + x.From : detail }, { "last", last }, { "latest", Settings.Get("updLatest") ?? "" }, { "error", lastErr },
                { "autoCheck", AutoCheck }, { "autoInstall", AutoInstall }, { "previous", prev }, { "service", Program.ServiceMode } };
        }

        // ---- installing, rolling back and restarting
        // A file that may still be in use (the tray icon keeps running from the copy an earlier update set aside): delete it,
        // or if Windows won't, move it out of the way; it's cleaned up at the next start.
        static void Clear(string path)
        {
            if (!File.Exists(path)) return;
            try { File.Delete(path); }
            catch { File.Move(path, path + "-" + DateTime.UtcNow.Ticks + ".del"); }
        }
        static void CleanUp()
        {
            try { foreach (var f in Directory.GetFiles(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "CommsUnit.exe.*.del")) try { File.Delete(f); } catch (Exception qx) { Noticed.Note(qx); } } catch (Exception qx) { Noticed.Note(qx); }
            try { foreach (var f in Directory.GetFiles(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "CommsUnit.exe.old-*.del")) try { File.Delete(f); } catch (Exception qx) { Noticed.Note(qx); } } catch (Exception qx) { Noticed.Note(qx); }
        }
        static int installing;   // 3.23.1: a second Install (two clicks, two windows) must not run: it would swap the new exe into .old and restart twice
        public static void Install()
        {
            if (Interlocked.CompareExchange(ref installing, 1, 0) != 0) { Log.Write("Updates: already installing; ignored a second request"); return; }
            bool done = false;
            try { InstallOnce(); done = true; } finally { if (!done) installing = 0; }
        }
        static void InstallOnce()
        {
            lock (gate)
            {
                var avail = Available; if (avail == null) throw new Exception("No update is waiting.");
                Stage(ZipPath);   // unpack again: the staged copy may be from an earlier check
                string exe = Assembly.GetExecutingAssembly().Location, dir = Path.GetDirectoryName(exe);
                try
                {
                    Clear(exe + ".old");
                    File.Move(exe, exe + ".old");
                }
                catch (Exception ex)
                {
                    // Windows refused the quick swap: finish it with a helper once CommsUnit has closed.
                    Log.Write("Updates: couldn't set " + Path.GetFileName(exe) + " aside (" + ex.Message + "); finishing the update after CommsUnit closes");
                    if (!Program.IsWindows) throw new Exception("Couldn't replace " + exe + ": " + ex.Message);
                    var copies = Directory.GetFiles(Staged).ToDictionary(f => f, f => Path.Combine(dir, Path.GetFileName(f)));
                    SwapLater(copies, exe, "Updating to CommsUnit " + avail); return;
                }
                try
                {
                    foreach (var f in Directory.GetFiles(Staged))
                    {
                        string name = Path.GetFileName(f), dest = Path.Combine(dir, name);
                        if (name == "CommsUnit.exe") File.Copy(f, exe, true); else try { File.Copy(f, dest, true); } catch (Exception qx) { Noticed.Note(qx); }
                    }
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(exe)) File.Delete(exe); File.Move(exe + ".old", exe); } catch (Exception qx) { Noticed.Note(qx); }
                    throw new Exception("Couldn't put the new version in " + dir + ": " + ex.Message);
                }
                Log.Write("Updates: installed CommsUnit " + avail + " (the previous version is kept as " + Path.GetFileName(exe) + ".old); restarting");
                Restart("Updating to CommsUnit " + avail);
            }
        }
        public static void Rollback()
        {
            lock (gate)
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                if (!File.Exists(exe + ".old")) throw new Exception("There's no previous version to go back to.");
                try
                {
                    Clear(exe + ".bad");
                    File.Move(exe, exe + ".bad"); File.Move(exe + ".old", exe);
                }
                catch (Exception ex)
                {
                    Log.Write("Updates: couldn't swap the versions (" + ex.Message + "); finishing after CommsUnit closes");
                    if (!Program.IsWindows) throw new Exception("Couldn't go back: " + ex.Message);
                    SwapLater(new Dictionary<string, string> { { exe + ".old", exe } }, null, "Going back to the previous version"); return;
                }
                Log.Write("Updates: went back to the previous version; restarting");
                Restart("Going back to the previous version");
            }
        }
        // The helper (Windows): a script that waits for this CommsUnit to close, keeps the current program as .old (when
        // backup is given), copies the files in, and starts CommsUnit again. If the copy fails, it starts the old one again
        // and says why in the log. It asks for administrator permission only when this account can't write the folder.
        static void SwapLater(Dictionary<string, string> copies, string backup, string why)
        {
            string exe = Assembly.GetExecutingAssembly().Location, dir = Path.GetDirectoryName(exe), log = Log.FilePath;
            int pid = Process.GetCurrentProcess().Id;
            bool canWrite = false;
            try { var t = Path.Combine(dir, "commsunit-write-test.tmp"); File.WriteAllText(t, "x"); File.Delete(t); canWrite = true; } catch (Exception qx) { Noticed.Note(qx); }
            try { File.WriteAllText(RestartFile, Program.Json.Serialize(new Dictionary<string, object> { { "port", Program.Port }, { "token", Program.Token }, { "ts", Jobs.Now() + 60000 } })); } catch (Exception qx) { Noticed.Note(qx); }
            string start = Program.ServiceMode ? "sc.exe start " + WinService.Name : "explorer.exe \"" + exe + "\"";   // explorer: started as the signed-in person, not as administrator
            var sb = new StringBuilder();
            sb.Append("@echo off\r\nset n=0\r\n:wait\r\ntasklist /FI \"PID eq " + pid + "\" 2>nul | find \" " + pid + " \" >nul\r\nif errorlevel 1 goto copy\r\nset /a n+=1\r\nif %n% GEQ 90 goto copy\r\nping -n 2 127.0.0.1 >nul\r\ngoto wait\r\n");
            sb.Append(":copy\r\nping -n 2 127.0.0.1 >nul\r\n");
            if (backup != null) sb.Append("copy /Y \"" + backup + "\" \"" + backup + ".old\" >nul\r\n");
            foreach (var kv in copies)
                sb.Append("copy /Y \"" + kv.Key + "\" \"" + kv.Value + "\" >nul || (echo %date% %time%  Updates: couldn't copy " + (Path.GetFileName(kv.Value) + " into " + dir).Replace("(", "^(").Replace(")", "^)").Replace("%", "%%") + "; starting the version you had >> \"" + log + "\" & goto start)\r\n");
            sb.Append("echo %date% %time%  Updates: " + why.Replace("%", "%%") + ": files copied >> \"" + log + "\"\r\n");
            sb.Append(":start\r\n" + start + "\r\n");
            string cmd = Path.Combine(Dir, "finish-update.cmd");
            Directory.CreateDirectory(Dir);
            File.WriteAllText(cmd, sb.ToString());
            var psi = new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            if (!canWrite && !Program.ServiceMode) { psi.UseShellExecute = true; psi.Verb = "runas"; Log.Write("Updates: " + dir + " needs administrator permission; Windows will ask"); }
            else psi.UseShellExecute = false;
            try { Process.Start(psi); }
            catch (Exception ex) { throw new Exception("Couldn't start the update helper" + (psi.Verb == "runas" ? " (administrator permission wasn't given)" : "") + ": " + ex.Message); }
            Events.Publish(new Dictionary<string, object> { { "type", "restarting" }, { "why", why }, { "ts", Jobs.Now() } });
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(1200);
                try { Jobs.KillAll(); } catch (Exception qx) { Noticed.Note(qx); }
                try { Tray.Hide(); } catch (Exception qx) { Noticed.Note(qx); }
                Log.Write("Closing so the update can finish: " + why);
                if (Program.ServiceMode && CuService.Current != null) { try { CuService.Current.Stop(); } catch (Exception qx) { Noticed.Note(qx); } Thread.Sleep(3000); }   // a clean stop: Windows doesn't restart the old version
                Environment.Exit(0);
            });
        }
        // Restart on the same address and token, so windows (and the tray icon) reconnect on their own. As a service,
        // Windows starts it again (the service's recovery setting, and a scheduled "sc start" as a backup).
        static int restarting;
        public static void Restart(string why)
        {
            if (Interlocked.CompareExchange(ref restarting, 1, 0) != 0) { Log.Write("Restart already under way; ignored: " + why); return; }
            try { File.WriteAllText(RestartFile, Program.Json.Serialize(new Dictionary<string, object> { { "port", Program.Port }, { "token", Program.Token }, { "ts", Jobs.Now() } })); } catch (Exception qx) { Noticed.Note(qx); }
            Events.Publish(new Dictionary<string, object> { { "type", "restarting" }, { "why", why }, { "ts", Jobs.Now() } });
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(1200);
                try { Jobs.KillAll(); } catch (Exception qx) { Noticed.Note(qx); }
                string exe = Assembly.GetExecutingAssembly().Location;
                try
                {
                    if (Program.ServiceMode)
                    {
                        if (Program.IsWindows) Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 9 127.0.0.1 >nul & sc.exe start " + WinService.Name) { UseShellExecute = false, CreateNoWindow = true });
                    }
                    else
                    {
                        var args = string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Where((a, k) => true).Select(a => a.Contains(" ") ? "\"" + a + "\"" : a));
                        args = System.Text.RegularExpressions.Regex.Replace(args, @"--(port|token) \S+", "").Trim();
                        if (Program.IsWindows) Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });   // ShellExecute: the new copy mustn't inherit this one's listening socket
                        else Process.Start(new ProcessStartInfo("mono", "\"" + exe + "\" " + args) { UseShellExecute = false });
                    }
                }
                catch (Exception ex) { Log.Write("Restart: " + ex.Message); }
                try { Tray.Hide(); } catch (Exception qx) { Noticed.Note(qx); }
                Log.Write("Restarting: " + why);
                Environment.Exit(Program.ServiceMode ? 1 : 0);   // a service ending this way is restarted by Windows
            });
        }
        public static string RestartFile { get { return Path.Combine(Program.AppDataDir, "restart.json"); } }
        // At start: just restarted? Take the same address and token back.
        public static bool TakeRestart(ref int port)
        {
            try
            {
                if (!File.Exists(RestartFile)) return false;
                var d = Program.Json.DeserializeObject(File.ReadAllText(RestartFile)) as Dictionary<string, object>; File.Delete(RestartFile);
                if (d == null || Jobs.Now() - Convert.ToInt64(d["ts"]) > 180000) return false;
                port = Convert.ToInt32(d["port"]); Program.Token = Convert.ToString(d["token"]);
                return true;
            }
            catch { return false; }
        }
    }
}
