// CommsUnit. 3.77.0: who's at the keyboard, the FCC's amateur license list kept on this computer, and what each class may use.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace CommsUnit
{
    // The FCC's amateur licenses, kept as one sorted file: callsign, class, name, last day, and C for a club. Looked up on
    // disk, so 800,000 licenses take no memory. Downloaded when asked for, and by Update everything.
    static class FccList
    {
        static readonly object gate = new object();
        public static string State = "none", Detail = "";     // none, ready, downloading, error
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "fcc-amateur.tsv"); } }
        public static bool Have { get { return File.Exists(FilePath); } }
        // the day the FCC made the list, not the day it was downloaded
        public static string Date { get { return Have ? Settings.Get("fccListDate") ?? "" : ""; } }
        public static Dictionary<string, object> Info() { return new Dictionary<string, object> { { "state", State == "none" && Have ? "ready" : State }, { "detail", Detail }, { "date", Date }, { "have", Have } }; }

        public static string[] Find(string call)
        {
            call = License.Base(call); if (call.Length < 3 || !Have) return null;
            lock (gate)
                try
                {
                    using (var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        long lo = 0, hi = fs.Length;
                        while (hi - lo > 400)
                        {
                            long mid = (lo + hi) / 2, at; var l = LineAt(fs, mid, out at); if (l == null || at >= hi) { hi = mid; continue; }
                            int c = string.CompareOrdinal(l.Split('\t')[0], call); if (c == 0) return l.Split('\t'); if (c < 0) lo = at; else hi = mid;
                        }
                        fs.Position = lo; var rd = new StreamReader(fs, Encoding.UTF8); string s;
                        for (int i = 0; i < 80 && (s = rd.ReadLine()) != null; i++) { var f = s.Split('\t'); if (f[0] == call) return f; if (string.CompareOrdinal(f[0], call) > 0 && lo > 0 && i > 0) break; }
                    }
                }
                catch (Exception ex) { Noticed.Note(ex); }
            return null;
        }
        // the first whole line that starts after a place in the file
        static string LineAt(FileStream fs, long pos, out long at)
        {
            var b = new byte[1024]; fs.Position = pos; int n = 0, k; while (n < b.Length && (k = fs.Read(b, n, b.Length - n)) > 0) n += k;
            int s = Array.IndexOf(b, (byte)10, 0, n); at = pos + s + 1; if (s < 0) return null; int e = Array.IndexOf(b, (byte)10, s + 1, n - s - 1); return e < 0 ? null : Encoding.UTF8.GetString(b, s + 1, e - s - 1);
        }

        public static void Download()
        {
            lock (gate) { if (State == "downloading") return; State = "downloading"; Detail = "starting"; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string zip = Path.Combine(Program.AppDataDir, "fcc-amateur.zip");
                try
                {
                    string src = Settings.Get("fccListUrl"); if (string.IsNullOrEmpty(src)) src = "https://data.fcc.gov/download/pub/uls/complete/l_amat.zip"; DateTime made = DateTime.UtcNow;
                    if (src.StartsWith("file:")) { File.Copy(src.Substring(5), zip, true); made = File.GetLastWriteTimeUtc(src.Substring(5)); }     // for testing
                    else
                    {
                        Net.Guard(); ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                        var rq = (HttpWebRequest)WebRequest.Create(src); rq.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + Tiles.UserAgent; rq.Timeout = 30000; rq.ReadWriteTimeout = 60000;
                        using (var rs = (HttpWebResponse)rq.GetResponse()) using (var st = rs.GetResponseStream()) using (var fs = File.Create(zip))
                        {
                            if (rs.LastModified.Year > 2020) made = rs.LastModified.ToUniversalTime();
                            var buf = new byte[65536]; long total = 0, len = rs.ContentLength, said = 0; int n;
                            while ((n = st.Read(buf, 0, buf.Length)) > 0) { fs.Write(buf, 0, n); total += n; if (Mono.Ms - said > 500) { said = Mono.Ms; Detail = total / 1048576 + (len > 0 ? " of " + len / 1048576 : "") + " MB"; Tell(); } }
                            if (len > 0 && total != len) throw new Exception("the download was cut off");
                        }
                    }
                    Detail = "reading"; Tell(); int count = Build(zip); Settings.Set("fccListDate", made.ToLocalTime().ToString("yyyy-MM-dd")); try { File.Delete(zip); } catch (Exception qx) { Noticed.Note(qx); }
                    State = "ready"; Detail = ""; Net.Ok("fcc"); Log.Write("FCC license list: " + count + " licenses, dated " + Date); Tell(); Operator.Recheck();
                }
                catch (Exception ex) { State = Have ? "ready" : "error"; Detail = "The FCC list couldn't be downloaded: " + ex.Message; Net.Fail("fcc", ex.Message); Log.Write(Detail); Tell(); }
            });
        }
        static void Tell() { Events.Publish(new Dictionary<string, object> { { "type", "fcc" }, { "fcc", Info() } }); }

        class Rec { public string Call, Cls = "", Name = "", Exp = ""; public bool Club; }
        // HD.dat has the callsign, whether it's active and when it ends; EN.dat the name; AM.dat the class.
        static int Build(string zipPath)
        {
            var by = new Dictionary<int, Rec>(900000);
            using (var z = System.IO.Compression.ZipFile.OpenRead(zipPath))
            {
                Action<string, Action<string[]>> each = (name, act) =>
                {
                    var e = z.Entries.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (e == null) throw new Exception(name + " isn't in the download");
                    using (var rd = new StreamReader(e.Open(), Encoding.GetEncoding(28591))) { string l; while ((l = rd.ReadLine()) != null) { var f = l.Split('|'); if (f.Length > 5) act(f); } }
                };
                each("HD.dat", f =>
                {
                    int id; DateTime ex; if (f[0] != "HD" || f[5] != "A" || f[4].Length < 3 || !int.TryParse(f[1], out id)) return;
                    string end = f.Length > 8 && DateTime.TryParseExact(f[8], "MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out ex) ? ex.ToString("yyyy-MM-dd") : "";
                    by[id] = new Rec { Call = f[4].Trim().ToUpperInvariant(), Exp = end };
                });
                each("EN.dat", f =>
                {
                    int id; Rec r; if (f[0] != "EN" || f.Length < 11 || !int.TryParse(f[1], out id) || !by.TryGetValue(id, out r)) return;
                    var person = (f[8].Trim() + " " + f[10].Trim()).Trim(); r.Name = (person.Length > 0 ? person : f[7].Trim()).Replace("\t", " "); r.Club = person.Length == 0;
                });
                each("AM.dat", f => { int id; Rec r; if (f[0] == "AM" && int.TryParse(f[1], out id) && by.TryGetValue(id, out r)) r.Cls = f[5].Trim(); });
            }
            if (by.Count == 0) throw new Exception("there are no licenses in the download");
            var l2 = by.Values.ToList(); l2.Sort((a, b) => string.CompareOrdinal(a.Call, b.Call)); string tmp = FilePath + ".tmp";
            using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false))) { w.NewLine = "\n"; foreach (var r in l2) w.WriteLine(r.Call + "\t" + r.Cls + "\t" + r.Name + "\t" + r.Exp + "\t" + (r.Club ? "C" : "")); }
            lock (gate) { if (File.Exists(FilePath)) File.Delete(FilePath); File.Move(tmp, FilePath); }
            return l2.Count;
        }
    }

    // Which license class each frequency needs in the US: 47 CFR 97.301, as of December 2026. It's by class only: which modes
    // a band allows, and its power limits, stay with the operator.
    static class HamBands
    {
        public static readonly string[] Classes = { "Novice", "Technician", "General", "Advanced", "Extra" };
        public static int Rank(string cls) { return Array.FindIndex(Classes, c => c.Equals(cls ?? "", StringComparison.OrdinalIgnoreCase)); }
        public static string FromFcc(string c) { switch ((c ?? "").Trim().ToUpperInvariant()) { case "E": case "EXTRA": return "Extra"; case "A": case "ADVANCED": return "Advanced"; case "G": case "GENERAL": return "General"; case "T": case "P": case "TECHNICIAN": case "TECHNICIAN PLUS": case "TECHNICIAN CLASS": return "Technician"; case "N": case "NOVICE": return "Novice"; } return ""; }
        // from, to (MHz), and the rank it needs; the narrowest class first
        static readonly double[][] T = {
            new double[] { .1357, .1378, 2 }, new double[] { .472, .479, 2 }, new double[] { 1.8, 2, 2 },
            new double[] { 3.525, 3.6, 2 }, new double[] { 3.8, 4, 2 }, new double[] { 3.7, 4, 3 }, new double[] { 3.5, 4, 4 },
            new double[] { 5.33, 5.4065, 2 },                                       // 60 meters: the channels and the segment
            new double[] { 7.025, 7.125, 2 }, new double[] { 7.175, 7.3, 2 }, new double[] { 7.025, 7.3, 3 }, new double[] { 7, 7.3, 4 },
            new double[] { 10.1, 10.15, 2 },
            new double[] { 14.025, 14.15, 2 }, new double[] { 14.225, 14.35, 2 }, new double[] { 14.175, 14.35, 3 }, new double[] { 14, 14.35, 4 },
            new double[] { 18.068, 18.168, 2 },
            new double[] { 21.025, 21.2, 2 }, new double[] { 21.275, 21.45, 2 }, new double[] { 21.225, 21.45, 3 }, new double[] { 21, 21.45, 4 },
            new double[] { 24.89, 24.99, 2 }, new double[] { 28, 28.3, 0 }, new double[] { 28, 29.7, 2 },
            new double[] { 50, 54, 1 }, new double[] { 144, 148, 1 }, new double[] { 219, 220, 1 }, new double[] { 222, 225, 0 }, new double[] { 420, 450, 1 }, new double[] { 902, 928, 1 }, new double[] { 1270, 1295, 0 }, new double[] { 1240, 1300, 1 } };
        // The rank a data signal there needs, or -1 where it isn't a US amateur band
        public static int Need(double mhz) { int best = -1; foreach (var r in T) if (mhz >= r[0] - 1e-7 && mhz <= r[1] + 1e-7 && (best < 0 || r[2] < best)) best = (int)r[2]; return best; }
    }

    // The person signed in at this CommsUnit. On their honor: there's no password. Nobody signed in works as it did before
    // 3.77.0, under the station's own callsign.
    static class Operator
    {
        static readonly object gate = new object(); static Dictionary<string, object> now; static bool read;
        static Dictionary<string, object> Cur { get { lock (gate) { if (!read) { read = true; try { now = Program.Json.DeserializeObject(Settings.Get("operator") ?? "null") as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); } } return now; } } }
        static string S(string k) { var c = Cur; object v; return c != null && c.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }
        static string S(Dictionary<string, object> b, string k) { object v; return b != null && b.TryGetValue(k, out v) && v != null ? Convert.ToString(v).Trim() : ""; }
        public static bool In { get { return Cur != null; } }
        public static bool Support { get { return S("kind") == "support"; } }
        public static string Class { get { return S("cls"); } }
        public static string CallSign { get { return S("call"); } }
        public static string Name { get { return S("name"); } }
        // a radio operator who left the callsign empty: ham connections are off, SHARES isn't
        public static bool NoHam { get { return In && !Support && CallSign.Length == 0; } }
        // "Robin Sample, Shelter Manager", for lists and the log
        public static string Who { get { return !In ? "" : Name + (S("pos").Length > 0 ? ", " + S("pos") : ""); } }
        public static string Tag { get { return !In ? "" : Name + (CallSign.Length > 0 ? " (" + CallSign + ")" : ""); } }
        // what linked stations see: no frequency, and nothing about SHARES
        public static Dictionary<string, object> ForLinks() { return !In ? null : new Dictionary<string, object> { { "name", Name }, { "pos", S("pos") }, { "kind", S("kind") }, { "call", CallSign }, { "cls", EffClass }, { "ctl", Ctl == null ? "" : CtlTag } }; }
        public static string Role { get { return !In ? "" : Support ? "Support" : "Radio Operator (RADO)" + (Class.Length > 0 ? ", " + Class : ""); } }

        // ---- 3.78.0: the control operator, when that's somebody other than the person at the keyboard. They said they're here,
        // watching, and can stop the transmitter, and their class decides what may be sent (47 CFR 97.105). It isn't kept
        // over a restart: they say so again.
        static Dictionary<string, object> ctl;
        public static Dictionary<string, object> Ctl { get { return ctl; } }
        public static string CtlTag { get { var c = ctl; return c == null ? "" : S(c, "name") + " (" + S(c, "call") + ")"; } }
        public static string EffClass { get { var c = ctl; return c != null ? S(c, "cls") : Class; } }
        // who answers for what goes out: the control operator, or the radio operator at the keyboard
        public static string Answers { get { return ctl != null ? CtlTag : In && !Support && CallSign.Length > 0 ? Tag : ""; } }
        static string EffCall { get { var c = ctl; return c != null ? S(c, "call") : In && !Support ? CallSign : ""; } }
        public static void CtlOn(Dictionary<string, object> b)
        {
            if (!In) throw new Exception("Sign in first, so the log shows who's at the keyboard."); if (S(b, "here") != "True") throw new Exception("The control operator has to be here, watching, and able to stop the transmitter.");
            string name = S(b, "name"), call = License.Base(S(b, "call")), cls, src; if (name.Length == 0 || call.Length == 0) throw new Exception("Type the control operator's callsign and name."); if (name.Length > 60) throw new Exception("Keep the name under 60 characters.");
            Resolve(call, S(b, "cls"), out cls, out src); if (!Support && call == CallSign) throw new Exception("You're at the keyboard, so you're the control operator already.");
            if (!Support && HamBands.Rank(cls) <= HamBands.Rank(Class)) throw new Exception(Name + " is " + (Class == "Extra" || Class == "Advanced" ? "an " : "a ") + Class + " and can be the control operator already.");
            ctl = new Dictionary<string, object> { { "name", name }, { "call", call }, { "cls", cls }, { "src", src }, { "since", Jobs.Now() } }; OpLog.Add("ctl", "Control operator on duty: " + CtlTag + ", " + cls + (src == "own" ? " (class given by the operator, not checked)" : ""), 0, ""); Changed();
        }
        public static void CtlOff() { if (ctl == null) return; OpLog.Add("ctl", "Control operator off duty: " + CtlTag, 0, ""); ctl = null; Changed(); }

        // ---- 3.78.0: the station's callsign on the air. With a control operator whose class is higher than the station licensee's,
        // their call goes after it: W7CLB/WA7JH (47 CFR 97.119(e)). A club's license has no class, so the trustee's is compared.
        static string idFor; static Dictionary<string, object> idLic; static int idBusy;
        static Dictionary<string, object> StationLicense()
        {
            string c = License.Base(Station.Call() ?? ""); if (c.Length == 0) return null; string k = c + "|" + FccList.Date; if (idFor == k) return idLic;
            if (Interlocked.Exchange(ref idBusy, 1) == 0) ThreadPool.QueueUserWorkItem(_ => { try { var l = Lookup(c); idLic = l; idFor = k; if ((bool)l["found"]) Changed(); } catch (Exception qx) { Noticed.Note(qx); } finally { idBusy = 0; } });
            return null;
        }
        public static Dictionary<string, object> Ident()
        {
            string st = Station.Call() ?? "", b = License.Base(st), who = EffCall; var l = b.Length == 0 ? null : StationLicense(); bool found = l != null && (bool)l["found"], club = found ? l.ContainsKey("club") && (bool)l["club"] : Settings.Get("clubCall") == b && b.Length > 0;
            string trustee = Settings.Get("trustee") ?? "", lic = club ? trustee : found ? S(l, "cls") : "", second = "", need = "";
            if (b.Length > 0 && who.Length > 0 && who != b) { if (lic.Length == 0) need = club ? "trustee" : "license"; else if (HamBands.Rank(EffClass) > HamBands.Rank(lic)) second = who; }
            return new Dictionary<string, object> { { "call", b }, { "known", found }, { "club", club }, { "clubName", club && found ? S(l, "name") : "" }, { "trustee", trustee }, { "lic", lic }, { "who", who }, { "cls", EffClass }, { "second", second }, { "say", second.Length > 0 ? b + "/" + second : b }, { "need", need } };
        }
        // The packet's sender has no room for two calls, so a status packet says it: with the first packet, then every 10 minutes while sending.
        static long lastId = -600000;
        public static void IdAfter()
        {
            if (!In || Mono.Ms - lastId < 600000) return; var i = Ident(); if (S(i, "second").Length == 0) return; lastId = Mono.Ms;
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(3000); try { ObjectBeacons.SendPacket(Station.Call(), MsgHost.Path, ">" + S(i, "say") + " control operator"); } catch (Exception qx) { Noticed.Note(qx); } });
        }
        public static void StationSet(Dictionary<string, object> b)
        {
            if (b.ContainsKey("trustee")) Settings.Set("trustee", HamBands.Classes.FirstOrDefault(c => c == S(b, "trustee"))); if (b.ContainsKey("club")) Settings.Set("clubCall", S(b, "club") == "True" ? License.Base(Station.Call() ?? "") : null); Changed();
        }

        // ---- 3.78.0: changing operators. The work stays on this computer; a note waits for whoever signs in next.
        static Dictionary<string, object> Hand { get { try { return Program.Json.DeserializeObject(Settings.Get("handNote") ?? "null") as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); return null; } } }
        static void PutNote(string text, bool left) { text = (text ?? "").Trim(); if (text.Length > 1000) text = text.Substring(0, 1000); Settings.Set("handNote", Program.Json.Serialize(new Dictionary<string, object> { { "name", Name }, { "tag", Tag }, { "text", text }, { "at", Jobs.Now() }, { "left", left } })); }
        public static void HandDone() { Settings.Set("handNote", null); Changed(); }
        public static void Leave(string note) { if (!In) return; CtlOff(); PutNote(note, true); OpLog.Add("out", "Signed out" + ((note ?? "").Trim().Length > 0 ? " and left a note" : ""), 0, ""); End(); }
        // 3.78.1: who is most likely here when Incident is switched on: the person signed in, the holder of the station's callsign, or the
        // last one signed in under it. Only asked, never assumed. Not for a club call, which is nobody's in particular.
        static Dictionary<string, object> Guess()
        {
            Dictionary<string, object> last = null; try { last = Program.Json.DeserializeObject(Settings.Get("lastOp") ?? "null") as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); }
            if (In) return now; string b = License.Base(Station.Call() ?? ""); if (b.Length == 0) return null; if (last != null && S(last, "call") == b) return last; var l = StationLicense();
            return l == null || !(bool)l["found"] || (l.ContainsKey("club") && (bool)l["club"]) || (l.ContainsKey("expired") && (bool)l["expired"]) || S(l, "cls").Length == 0 ? null : new Dictionary<string, object> { { "kind", "radio" }, { "call", b }, { "cls", S(l, "cls") }, { "name", S(l, "name") }, { "pos", "" } };
        }
        static void End() { lock (gate) { now = null; Settings.Set("operator", null); } over = ""; Shares.Lock(); Changed(); }

        public static Dictionary<string, object> Get() { return new Dictionary<string, object> { { "op", Cur }, { "fcc", FccList.Info() }, { "ask", Incident.On && Settings.Get("signAsk") != "false" && !Program.Unattended }, { "deny", Deny() ?? "" }, { "over", over }, { "ctl", ctl }, { "ident", Ident() }, { "hand", In ? Hand : null }, { "wait", !In && Hand != null }, { "me", Guess() }, { "log", OpLog.Last(60) } }; }

        // The FCC list on this computer, then the lookup online. Null when neither knows it.
        public static Dictionary<string, object> Lookup(string call)
        {
            call = License.Base(call); var res = new Dictionary<string, object> { { "call", call }, { "looks", License.LooksAmateur(call) }, { "found", false }, { "listDate", FccList.Date } }; if (!License.LooksAmateur(call)) return res;
            var f = FccList.Find(call);
            if (f != null && f.Length >= 4)
            {
                res["found"] = true; res["src"] = "list"; res["cls"] = HamBands.FromFcc(f[1]); res["name"] = Nice(f[2]); res["exp"] = f[3]; res["club"] = f.Length > 4 && f[4] == "C";
                res["expired"] = f[3].Length > 0 && string.CompareOrdinal(f[3], DateTime.Today.ToString("yyyy-MM-dd")) < 0; return res;
            }
            if (!License.IsUs(call) || Net.OfflineMode) return res;
            try
            {
                Net.Guard(); ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                var rq = (HttpWebRequest)WebRequest.Create((Settings.Get("licenseUrl") ?? "https://callook.info/{0}/json").Replace("{0}", Uri.EscapeDataString(call))); rq.Timeout = 6000; rq.ReadWriteTimeout = 6000; rq.UserAgent = Tiles.UserAgent;
                string json; using (var rs = rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) json = rd.ReadToEnd();
                var d = Program.Json.DeserializeObject(json) as Dictionary<string, object>; if (S(d, "status").ToUpperInvariant() != "VALID") return res;
                var cur = d.ContainsKey("current") ? d["current"] as Dictionary<string, object> : null; var oi = d.ContainsKey("otherInfo") ? d["otherInfo"] as Dictionary<string, object> : null; DateTime ex;
                bool has = DateTime.TryParseExact(S(oi, "expiryDate"), "MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out ex);
                res["found"] = true; res["src"] = "online"; res["cls"] = HamBands.FromFcc(S(cur, "operClass")); res["name"] = Nice(S(d, "name")); res["exp"] = has ? ex.ToString("yyyy-MM-dd") : ""; res["club"] = S(d, "type").ToUpperInvariant() == "CLUB"; res["expired"] = has && ex.Date < DateTime.Today;
            }
            catch (Exception qx) { Noticed.Note(qx); }
            return res;
        }
        // "JOHN Q SAMPLE" reads better as "John Q Sample"
        static string Nice(string n) { n = (n ?? "").Trim(); return n.Length > 0 && n == n.ToUpperInvariant() ? System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n.ToLowerInvariant()) : n; }

        public static void SignIn(Dictionary<string, object> b)
        {
            string kind = S(b, "kind") == "support" ? "support" : "radio", call = kind == "radio" ? License.Base(S(b, "call")) : "", name = S(b, "name"), pos = S(b, "pos"), cls = "", src = "";
            if (name.Length == 0 || pos.Length == 0) throw new Exception("Type a name and a position."); if (name.Length > 60 || pos.Length > 60) throw new Exception("Keep the name and position under 60 characters each.");
            if (call.Length > 0) Resolve(call, S(b, "cls"), out cls, out src);
            if (S(b, "hand") == "True" && In) PutNote(S(b, "note"), false); var h = Hand; string from = h == null ? "" : S(h, "tag"); if (ctl != null && S(ctl, "call") == call) CtlOff();
            lock (gate) { read = true; now = new Dictionary<string, object> { { "kind", kind }, { "call", call }, { "cls", cls }, { "src", src }, { "name", name }, { "pos", pos }, { "since", Jobs.Now() } }; Settings.Set("operator", Program.Json.Serialize(now)); if (kind == "radio") Settings.Set("lastOp", Program.Json.Serialize(now)); }
            Shares.Lock(); OpLog.Add("in", (from.Length > 0 ? "Took over from " + from + ". " : "") + "Signed in as " + (kind == "support" ? "Support" : "Radio Operator (RADO)" + (call.Length == 0 ? ", no amateur callsign" : ", " + cls + (src == "own" ? " (given by the operator, not checked)" : src == "list" ? " (FCC list of " + FccList.Date + ")" : " (checked online)"))), 0, "");
            if (ctl != null && kind == "radio" && HamBands.Rank(cls) >= HamBands.Rank(S(ctl, "cls"))) CtlOff();
            Changed();
        }
        static void Resolve(string call, string given, out string cls, out string src)
        {
            if (!License.LooksAmateur(call)) throw new Exception(call + " isn't an amateur callsign."); var l = Lookup(call);
            if ((bool)l["found"] && l.ContainsKey("club") && (bool)l["club"]) throw new Exception(call + " is a club call. Sign in with your own, so the log shows who was here.");
            if ((bool)l["found"] && S(l, "cls").Length > 0 && !(l.ContainsKey("expired") && (bool)l["expired"])) { cls = S(l, "cls"); src = S(l, "src"); return; }
            cls = HamBands.Classes.FirstOrDefault(c => c == given) ?? ""; src = "own"; if (cls.Length == 0) throw new Exception("Pick a license class.");
        }
        public static void SignOut() { if (!In) return; CtlOff(); OpLog.Add("out", "Signed out", 0, ""); End(); }
        // a newer FCC list: check a class the operator gave, and pick up an upgrade
        public static void Recheck()
        {
            if (!In || CallSign.Length == 0) return; var f = FccList.Find(CallSign); string c = f == null ? "" : HamBands.FromFcc(f[1]); if (c.Length == 0 || (c == Class && S("src") == "list")) return;
            string was = Class; lock (gate) { now = new Dictionary<string, object>(now); now["cls"] = c; now["src"] = "list"; Settings.Set("operator", Program.Json.Serialize(now)); }
            OpLog.Add("in", "Checked with the FCC list of " + FccList.Date + ": " + c + (c == was ? "" : ", not " + was), 0, ""); Changed();
        }
        static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "operator" }, { "state", Get() } }); ThreadPool.QueueUserWorkItem(_ => { try { Links.StatusNow(); } catch (Exception qx) { Noticed.Note(qx); } }); }

        // ---- what this person may send
        static string over = "";   // a session going out outside the operator's class, for the red line at the top
        public static void Over(string what) { if (over == (what ?? "")) return; over = what ?? ""; Changed(); }
        // Why nothing can be sent on amateur radio by hand right now, or null
        public static string Deny()
        {
            return Support ? "You're signed in as Support, so a radio operator sends for you." : NoHam ? "You signed in without an amateur callsign, so ham connections are off." : null;
        }
        // Null when it may go out. Otherwise what's wrong, for the window that asks: outside the amateur bands, or a higher class.
        public static Dictionary<string, object> Gate(double mhz, string mode)
        {
            string d = ctl != null ? null : Deny(); if (d != null) return new Dictionary<string, object> { { "why", Support ? "support" : "nocall" }, { "text", d } };
            if (mhz <= 0) return null; int need = HamBands.Need(mhz); string at = mhz.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz" + (string.IsNullOrEmpty(mode) ? "" : ", " + mode);
            string us = ctl != null ? S(ctl, "call") : In ? CallSign : Station.Call(); if (!string.IsNullOrEmpty(us) && !License.IsUs(us)) return null;   // other countries have their own bands
            if (need < 0) return new Dictionary<string, object> { { "why", "band" }, { "at", at }, { "mhz", mhz } };
            if (!In || HamBands.Rank(EffClass) >= need) return null;
            return new Dictionary<string, object> { { "why", "class" }, { "at", at }, { "mhz", mhz }, { "cls", EffClass }, { "ctl", CtlTag }, { "need", HamBands.Classes[need] } };
        }
        // Whether whoever is here may approve a message that needs this class
        public static string CantApprove(string need) { if (ctl != null) return string.IsNullOrEmpty(need) || HamBands.Rank(EffClass) >= HamBands.Rank(need) ? null : "This needs " + need + " class or higher."; if (Support) return "A radio operator approves messages. You're signed in as Support."; if (string.IsNullOrEmpty(need)) return NoHam ? Deny() : null; if (!In) return null; return HamBands.Rank(Class) >= HamBands.Rank(need) ? null : "This needs " + need + " class or higher."; }

        // Requests that put something on the air by hand. Beacons and digipeating that run by themselves go on under the station's license.
        public static string Blocks(string path, Dictionary<string, object> b)
        {
            string d = Deny(); if (d == null) return null; string a = S(b, "action"); bool on = S(b, "on") == "True";
            switch (path)
            {
                case "/api/agw": return a == "connect" || a == "send" ? d : null;
                // objects aren't held back: anyone can report damage or a closed road, and a licensed station sends it
                case "/api/acsend": return a == "start" || (on && a.StartsWith("auto")) ? d : null;
                case "/api/groups": return a == "post" ? d : null;
                case "/api/bulletins": return b.ContainsKey("text") ? d : null;
                case "/api/aprsnet": return b.ContainsKey("info") ? d : null;
                case "/api/aprsradios": case "/api/input": case "/api/tone": return S(b, "stop") == "True" || a == "stop" ? null : d;
                case "/api/anttune": return a == "again" || a == "tx" || a == "done" ? d : null;
                case "/api/istx": return b.ContainsKey("send") || b.ContainsKey("beaconNow") ? d : null;
                case "/api/links": return a == "msgVia" ? d : null;
                case "/api/conntest": return S(b, "test") == "ptt" ? d : null;
            }
            return null;
        }
    }

    // Sign-ins, warnings, approvals and SHARES: who, when and what happened. Never what a message says, and never a SHARES frequency.
    static class OpLog
    {
        static readonly object gate = new object(); static List<object> list;
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "operators.json"); } }
        static List<object> All() { if (list != null) return list; try { if (File.Exists(FilePath)) list = ((System.Collections.IEnumerable)Program.Json.DeserializeObject(File.ReadAllText(FilePath))).Cast<object>().ToList(); } catch (Exception qx) { Noticed.Note(qx); } return list ?? (list = new List<object>()); }
        static int no;
        // 3.78.0: the role, the station's call and the control operator go on every line. SHARES and shared radios aren't this station's amateur operating.
        public static string Add(string kind, string what, double mhz, string mode, string who = null)
        {
            bool ham = kind != "shares" && kind != "lend"; string id = Jobs.Now().ToString("x") + "." + Interlocked.Increment(ref no).ToString("x");
            var e = new Dictionary<string, object> { { "ts", Jobs.Now() }, { "k", kind }, { "who", who ?? (Operator.In ? Operator.Tag : Links.MyNamePublic) }, { "cls", who == null ? Operator.Class : "" }, { "id", id }, { "role", who == null ? Operator.Role : "" }, { "stn", ham ? Station.Call() ?? "" : "" }, { "ctl", ham && kind != "in" && kind != "out" && kind != "ctl" ? Operator.Answers : "" }, { "what", what }, { "at", mhz > 0 ? mhz.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz" + (string.IsNullOrEmpty(mode) ? "" : ", " + mode) : "" } };
            lock (gate) { var l = All(); l.Add(e); while (l.Count > 2000) l.RemoveAt(0); try { File.WriteAllText(FilePath, Program.Json.Serialize(l)); } catch (Exception qx) { Noticed.Note(qx); } }
            Log.Write("Operators: " + e["who"] + ": " + what + (mhz > 0 ? " (" + e["at"] + ")" : "")); Events.Publish(new Dictionary<string, object> { { "type", "oplog" }, { "e", e } }); return id;
        }
        // How it ended, and why it was needed: added once each, beside what was written first, which stays as it is
        static void Put(string id, string k, object v)
        {
            Dictionary<string, object> e; lock (gate) { e = All().OfType<Dictionary<string, object>>().LastOrDefault(x => x.ContainsKey("id") && Convert.ToString(x["id"]) == id); if (e == null) throw new Exception("That entry isn't in the log any more."); if (e.ContainsKey(k)) throw new Exception("That was added already."); e[k] = v; try { File.WriteAllText(FilePath, Program.Json.Serialize(All())); } catch (Exception qx) { Noticed.Note(qx); } }
            Events.Publish(new Dictionary<string, object> { { "type", "oplog" }, { "e", e } });
        }
        public static void Result(string id, string text) { if (id == null) return; try { Put(id, "res", new Dictionary<string, object> { { "ts", Jobs.Now() }, { "text", text } }); Log.Write("Operators: result: " + text); } catch (Exception qx) { Noticed.Note(qx); } }
        public static void Reason(string id, string text)
        {
            text = System.Text.RegularExpressions.Regex.Replace(text ?? "", @"\s+", " ").Trim(); if (text.Length == 0) throw new Exception("Type the reason first."); if (text.Length > 200) throw new Exception("Keep it under 200 characters.");
            Put(id, "why", new Dictionary<string, object> { { "ts", Jobs.Now() }, { "who", Operator.In ? Operator.Tag : Links.MyNamePublic }, { "text", text } }); Log.Write("Operators: a reason was added");
        }
        public static List<object> Last(int n) { lock (gate) { var l = All(); return l.Skip(Math.Max(0, l.Count - n)).Reverse().ToList(); } }
    }

    // Looks through a message for things that don't belong on amateur radio, or that name a patient. Word lists and patterns
    // only, on this computer. It says what it found, never that a message is allowed.
    static class MsgCheck
    {
        const System.Text.RegularExpressions.RegexOptions I = System.Text.RegularExpressions.RegexOptions.IgnoreCase;
        class Rule { public string T, Why, Fix; public bool Stop; public System.Text.RegularExpressions.Regex Rx; }
        static Rule R(string t, string why, string fix, string rx, bool stop = false, bool cased = false) { return new Rule { T = t, Why = why, Fix = fix, Stop = stop, Rx = new System.Text.RegularExpressions.Regex(rx, cased ? System.Text.RegularExpressions.RegexOptions.None : I) }; }
        const string Health = @"\b(patient|diagnos\w*|chest pain|stroke|seizure|diabet\w*|insulin|HIV|pregnan\w*|overdose|cardiac|heart attack|asthma|cancer|dementia|psychiatric|suicid\w*|medication|prescri\w*|dialysis|oxygen|allerg\w*|unconscious|bleeding|fracture\w*|injur\w*|infection|hepatitis|blood type)\b";
        static readonly Rule[] Rules = {
            R("Looks like a Social Security number", "Anyone can hear this, and it can be misused.", "Leave it out", @"\b\d{3}-\d{2}-\d{4}\b|\bSSN\b[:\s#]*\d{9}\b", true),
            R("Looks encoded", "Amateur radio can't be used to hide what a message means.", "Plain words", @"-----BEGIN |(?<![A-Za-z0-9+/=])(?=[A-Za-z0-9+/]*[0-9])(?=[A-Za-z0-9+/]*[a-z])(?=[A-Za-z0-9+/]*[A-Z])[A-Za-z0-9+/]{48,}={0,2}(?![A-Za-z0-9+/=])", true, true),
            R("A birth date", "It identifies the person. An age is enough.", "\"54 years old\"", @"\b(born|DOB|date of birth|birth ?date)\b[:\s]*(on\s+)?[\w,./ -]{0,12}\d{2,4}"),
            R("A medical record or insurance number", "It identifies the person.", "Leave it out", @"\b(MRN|medical record|patient (ID|number|no)|policy (number|no)|medicare|medicaid)\b[:\s#]*[A-Z0-9-]*\d[A-Z0-9-]{3,}"),
            R("It may be business", "Amateur radio can't be used for someone's business. Reporting damage or asking for help is fine.", "Only what's needed", @"\b(discount|for sale|invoice|price quote|sales? (call|lead|pitch)|our (customers?|clients?)|coupon|sponsor)\b"),
            R("Profanity", "Indecent words aren't allowed on amateur radio.", "Leave it out", @"\b(fuck\w*|shit\w*|cunt|motherf\w*|asshole)\b") };
        static readonly System.Text.RegularExpressions.Regex HealthRx = new System.Text.RegularExpressions.Regex(Health, I);
        static readonly System.Text.RegularExpressions.Regex Named = new System.Text.RegularExpressions.Regex(@"\b(?:(?:patient|victim|resident|evacuee|client)(?: named| is|:|,)?\s+|(?:Mr|Mrs|Ms|Miss)\.?\s+)([A-Z][a-z]+(?: [A-Z]\.?)?(?: [A-Z][a-z]+)?)|\b([A-Z][a-z]{2,} [A-Z][a-z]{2,})(?=,? (?:has|is having|was|needs|suffer\w*|complain\w*|born|age|aged|\d{1,3}\b))");
        static readonly HashSet<string> NotNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Shelter", "County", "Hospital", "Medical", "Center", "Fire", "Police", "School", "Station", "Command", "Post", "Red", "Cross", "Harbor", "Road", "Street", "Avenue", "City", "Team", "Unit", "Sheriff", "Department", "District", "Bridge", "Water", "Public", "Health", "Emergency", "Operations", "Logistics", "Section", "Chief" };
        public static List<object> Find(string text)
        {
            text = text ?? ""; if (text.Length > 100000) text = text.Substring(0, 100000); var res = new List<object>();
            Action<string, string, string, bool, IEnumerable<string>> add = (t, why, fix, stop, hits) => res.Add(new Dictionary<string, object> { { "t", t }, { "why", why }, { "fix", fix }, { "stop", stop }, { "hits", hits.Distinct().Take(6).ToList() } });
            foreach (var r in Rules) { var m = r.Rx.Matches(text).Cast<System.Text.RegularExpressions.Match>().Select(x => x.Value.Trim()).Where(x => x.Length > 0).ToList(); if (m.Count > 0) add(r.T, r.Why, r.Fix, r.Stop, m); }
            var h = HealthRx.Match(text);
            if (h.Success)   // a name anywhere near a condition: within the same few lines
            {
                var near = new List<string>();
                foreach (System.Text.RegularExpressions.Match n in Named.Matches(text)) { var nm = (n.Groups[1].Success ? n.Groups[1].Value : n.Groups[2].Value).Trim(); if (nm.Split(' ').Any(NotNames.Contains)) continue; int a = Math.Max(0, n.Index - 200), z = Math.Min(text.Length, n.Index + n.Length + 200); var c = HealthRx.Match(text.Substring(a, z - a)); if (c.Success) { near.Add(nm); near.Add(c.Value); } }
                if (near.Count > 0) add("A name with a medical condition", "Anyone can hear this on the radio, and health privacy rules may cover it.", "\"Male, 54, chest pain\"", false, near);
            }
            return res;
        }
        public static bool On { get { return Settings.Get("msgCheck") != "false"; } }
    }
}
