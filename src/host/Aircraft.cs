// CommsUnit. Aircraft: feeds, types and the FAA registry.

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
    // ---------------------------------------------------------------- Internet status
    // Watches the connections CommsUnit already makes (APRS-IS, map tiles, weather, downloads) and, only when
    // everything has been quiet for 2 minutes, tries one connection a minute to the map server to see if we're online.
    // ---------------------------------------------------------------- Aircraft types looked up online (hexdb.io), saved for offline use
    // Each aircraft is looked up once by its transponder code; answers (and "not known") are kept in aircraft-types.tsv.
    static class AcTypes
    {
        static readonly object gate = new object();
        static readonly Dictionary<string, string[]> known = new Dictionary<string, string[]>();   // hex -> { code, name, ticks of the online lookup, ICAO description such as L1P }
        static readonly Queue<string> queue = new Queue<string>(); static readonly HashSet<string> queued = new HashSet<string>();
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "aircraft-types.tsv"); } }
        static string Base { get { var v = Settings.Get("hexdbBase"); return string.IsNullOrEmpty(v) ? "https://hexdb.io/api/v2/aircraft/" : v; } }
        public static bool Enabled { get { return Settings.Get("acTypeLookup") != "false"; } }
        static bool dirty; static Timer saver; public static int Lookups;
        public static void Init()
        {
            try { if (File.Exists(FilePath)) foreach (var l in File.ReadAllLines(FilePath)) { var f = l.Split('\t'); if (f.Length >= 4) known[f[0]] = new[] { f[1], f[2], f[3], f.Length > 4 ? f[4] : "" }; } } catch (Exception qx) { Noticed.Note(qx); }
            saver = new Timer(_ => Save(), null, 60000, 60000);
            new Thread(Worker) { IsBackground = true, Name = "actypes" }.Start();
            new Thread(PiLoop) { IsBackground = true, Name = "actypes-pi" }.Start();
        }
        public static int Count { get { lock (gate) return known.Count(k => k.Value[0].Length > 0); } }
        // The saved type, or null if not known (yet).
        public static string[] Get(string hex)
        {
            string[] v; lock (gate) if (known.TryGetValue(hex, out v) && v[0].Length > 0) return new[] { v[0], v[1], v[3] };
            return null;
        }
        public static void Want(string hex)
        {
            if (!Enabled) return;
            lock (gate)
            {
                string[] v; long t;
                if (known.TryGetValue(hex, out v) && ((v[0].Length > 0 && v[1].Length > 0) || (long.TryParse(v[2], out t) && (DateTime.UtcNow - new DateTime(t)).TotalDays < 7))) return;   // unknown answers are retried after a week
                if (queued.Contains(hex) || queue.Count > 500) return;
                queued.Add(hex); queue.Enqueue(hex); Monitor.Pulse(gate);
            }
        }
        static void Worker()
        {
            while (true)
            {
                string hex;
                lock (gate) { while (queue.Count == 0) Monitor.Wait(gate); hex = queue.Peek(); }
                if (Net.OfflineMode || Demo.Playing || !Enabled) { Thread.Sleep(5000); continue; }
                if (PiHost != "" && piWait < 5) { bool said; lock (gate) said = piAsked.ContainsKey(hex); if (!said) { piWait++; Thread.Sleep(1500); continue; } }   // the Pi first
                piWait = 0;
                try
                {
                    string code = "", desc = "";
                    var url = Base + hex;
                    string text;
                    if (url.StartsWith("file:")) { var f = new Uri(url).LocalPath; text = File.Exists(f) ? File.ReadAllText(f) : null; }
                    else
                    {
                        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                        var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = Tiles.UserAgent; rq.Timeout = 15000; rq.Accept = "application/json"; if (rq.RequestUri.IsLoopback) rq.Proxy = null;
                        try { using (var rs = (HttpWebResponse)rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream())) text = rd.ReadToEnd(); }
                        catch (WebException wex) { var r = wex.Response as HttpWebResponse; if (r != null && (int)r.StatusCode == 404) text = null; else throw; }
                    }
                    if (text != null)
                    {
                        var d = Program.Json.DeserializeObject(text) as Dictionary<string, object>;
                        object v; if (d != null && d.TryGetValue("icao_type_code", out v) && v != null) code = v.ToString().Trim().ToUpperInvariant();
                        if (d != null) { object m, ty; d.TryGetValue("manufacturer", out m); d.TryGetValue("type", out ty); desc = ((m ?? "") + " " + (ty ?? "")).Trim(); }
                        if (!System.Text.RegularExpressions.Regex.IsMatch(code, @"^[A-Z0-9]{2,4}$")) code = "";
                    }
                    lock (gate) { string[] had; known.TryGetValue(hex, out had); string pc = had != null ? had[0] : "", pi = had != null ? had[3] : "";   // keep what the Pi said if this doesn't know
                        known[hex] = new[] { code.Length > 0 ? code : pc, desc.Replace('\t', ' '), DateTime.UtcNow.Ticks.ToString(), code.Length == 0 || code == pc ? pi : "" }; queue.Dequeue(); queued.Remove(hex); dirty = true; }
                    Lookups++; Net.Ok("actypes"); if (code.Length > 0) Adsb.Touch(hex);   // redraw it with its shape now
                }
                catch (Exception ex) { Net.Fail("actypes", ex.Message); Thread.Sleep(60000); continue; }   // try again in a minute
                Thread.Sleep(1500);   // gently: one lookup every 1.5 seconds at most
            }
        }
        // ---- types from a Pi SkyHarbor Feeder (3.53.0; Feeder 2.6.0 or newer), which has a list of its own, so they work with no
        // internet. It's looked for at the receivers already in use, and asked only while an aircraft without a type is in range.
        public static volatile string PiHost = ""; static int piWait;
        static readonly Dictionary<string, DateTime> piAsked = new Dictionary<string, DateTime>();   // aircraft it has answered for -> when to ask again
        static void PiLoop()
        {
            var next = new Dictionary<string, DateTime>();
            while (true)
            {
                Thread.Sleep(3000);
                try
                {
                    if (Demo.Playing) continue;
                    var now = DateTime.UtcNow; List<string> want = Adsb.Untyped();
                    lock (gate) { foreach (var k in piAsked.Where(x => x.Value < now).Select(x => x.Key).ToList()) piAsked.Remove(k); want.RemoveAll(piAsked.ContainsKey); }
                    if (want.Count == 0) continue;
                    var hosts = Drones.Receivers(""); if (PiHost != "" && !hosts.Contains(PiHost)) PiHost = "";
                    foreach (var h in hosts.OrderBy(x => x == PiHost ? 0 : 1))
                    {
                        DateTime at; if (next.TryGetValue(h, out at) && at > now) continue;
                        Dictionary<string, string[]> got = null; try { got = ReadPi(Drones.PiMap(h)); } catch (Exception qx) { Noticed.Note(qx); }
                        if (got == null) { next[h] = now.AddMinutes(PiHost == h ? 1 : 10); if (PiHost == h) PiHost = ""; continue; }   // no Sky Harbor there, or an older one
                        if (PiHost != h) { PiHost = h; Log.Write("Aircraft types: also from Sky Harbor at " + h); }
                        var fresh = new List<string>();
                        lock (gate)
                        {
                            foreach (var kv in got) if (kv.Value[0] != "") { string[] v; if (known.TryGetValue(kv.Key, out v) && v[0].Length > 0 && (v[0] != kv.Value[0] || v[3] == kv.Value[1])) continue; known[kv.Key] = new[] { kv.Value[0], v != null ? v[1] : "", v != null ? v[2] : "0", kv.Value[1] }; dirty = true; fresh.Add(kv.Key); }
                            foreach (var x in want) piAsked[x] = now.AddMinutes(got.ContainsKey(x) ? 30 : 1);
                        }
                        foreach (var x in fresh) Adsb.Touch(x);
                        break;
                    }
                }
                catch (Exception ex) { Log.Write("Aircraft types: " + ex.Message); Thread.Sleep(60000); }
            }
        }
        // address -> { type code, ICAO description }, or null when the reply has no types in it
        static Dictionary<string, string[]> ReadPi(Dictionary<string, object> d)
        {
            object o; var l = d != null && d.TryGetValue("aircraft", out o) ? o as object[] : null; if (l == null) return null;
            var r = new Dictionary<string, string[]>(); bool any = false; Func<Dictionary<string, object>, string, string> str = (a, k) => { object v; return a.TryGetValue(k, out v) && v is string ? ((string)v).Trim().ToUpperInvariant() : ""; };
            foreach (var a in l.OfType<Dictionary<string, object>>())
            {
                any |= a.ContainsKey("t"); string hex = str(a, "hex"), t = str(a, "t"), w = str(a, "desc"); if (!System.Text.RegularExpressions.Regex.IsMatch(hex, "^[0-9A-F]{6}$")) continue;
                r[hex] = new[] { System.Text.RegularExpressions.Regex.IsMatch(t, "^[A-Z0-9]{2,4}$") ? t : "", System.Text.RegularExpressions.Regex.IsMatch(w, "^[A-Z][A-Z0-9][A-Z-]$") ? w : "" };
            }
            return any ? r : null;
        }
        public static void Save()
        {
            List<string> lines; lock (gate) { if (!dirty) return; dirty = false; lines = known.Select(k => k.Key + "\t" + string.Join("\t", k.Value)).ToList(); }
            try { File.WriteAllLines(FilePath + ".tmp", lines); if (File.Exists(FilePath)) File.Delete(FilePath); File.Move(FilePath + ".tmp", FilePath); } catch (Exception qx) { Noticed.Note(qx); }
        }
    }

    // ---------------------------------------------------------------- Aircraft registry and roles
    // US tail numbers come straight from the ICAO address. Owner and model come from the FAA's public
    // aircraft registry (ReleasableAircraft.zip), downloaded on request and refreshed monthly.
    static class AcRegistry
    {
        // The Check now button: download only if the FAA has published a newer file than the one saved.
        public static void CheckNow()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string src = Settings.Get("faaRegistryUrl"); if (string.IsNullOrEmpty(src)) src = "https://registry.faa.gov/database/ReleasableAircraft.zip";
                string have = Settings.Get("faaRegistryModified"), now = null;
                if (!src.StartsWith("file:"))
                    try
                    {
                        Net.Guard(); ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                        var rq = (HttpWebRequest)WebRequest.Create(src); rq.Method = "HEAD"; rq.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + Tiles.UserAgent; rq.Timeout = 20000;
                        using (var rs = (HttpWebResponse)rq.GetResponse()) now = rs.Headers[HttpResponseHeader.LastModified];
                        Net.Ok("faa");
                    }
                    catch (Exception ex) { Net.Fail("faa", ex.Message); Log.Write("FAA registry check failed: " + ex.Message); return; }
                if (now != null && now == have && File.Exists(FilePath)) { Log.Write("FAA registry: already up to date"); return; }
                Download();
            });
        }
        static readonly object gate = new object();
        static bool NeedsKinds;
        static Dictionary<string, string[]> byHex;           // hex -> [N-number, owner, model, registrant type]
        public static string State = "none";                  // none, loading, ready, downloading, error
        public static string Detail = "";
        public static int Count;
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "faa-registry.tsv"); } }
        public static DateTime FileDate { get { try { return File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue; } catch { return DateTime.MinValue; } } }

        const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ", Digits = "0123456789";
        // ICAO address to US N-number (the US block runs A00001 to ADF7C7).
        public static string NNumber(string hex)
        {
            int v; if (!int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out v)) return null;
            int i = v - 0xA00001; if (i < 0 || v > 0xADF7C7) return null;
            int suffix = 1 + Letters.Length * (1 + Letters.Length);   // 601
            int b4 = 1 + Letters.Length + Digits.Length;             // 35
            int b3 = Digits.Length * b4 + suffix;                    // 951
            int b2 = Digits.Length * b3 + suffix;                    // 10111
            int b1 = Digits.Length * b2 + suffix;                    // 101711
            var sb = new StringBuilder("N");
            sb.Append(i / b1 + 1); int rem = i % b1;
            if (rem < suffix) return sb + Suffix(rem);
            rem -= suffix; sb.Append(rem / b2); rem %= b2;
            if (rem < suffix) return sb + Suffix(rem);
            rem -= suffix; sb.Append(rem / b3); rem %= b3;
            if (rem < suffix) return sb + Suffix(rem);
            rem -= suffix; sb.Append(rem / b4); rem %= b4;
            if (rem == 0) return sb.ToString();
            return sb.ToString() + (Letters + Digits)[rem - 1];
        }
        static string Suffix(int off)
        {
            if (off == 0) return "";
            char c0 = Letters[(off - 1) / (Letters.Length + 1)];
            int r = (off - 1) % (Letters.Length + 1);
            return r == 0 ? c0.ToString() : c0.ToString() + Letters[r - 1];
        }

        public static string[] Find(string hex)
        {
            lock (gate)
            {
                if (byHex == null && State == "none" && File.Exists(FilePath)) { State = "loading"; ThreadPool.QueueUserWorkItem(_ => Load()); }
                string[] r; return byHex != null && byHex.TryGetValue(hex, out r) ? r : null;
            }
        }

        public static void Init()
        {
            if (File.Exists(FilePath)) { lock (gate) State = "loading"; ThreadPool.QueueUserWorkItem(_ => { Load(); if ((DateTime.UtcNow - FileDate).TotalDays > 31 || NeedsKinds) Download(); }); }
        }

        public static void Reload() { lock (gate) { byHex = null; State = "none"; Count = 0; } ThreadPool.QueueUserWorkItem(_ => { lock (gate) State = "loading"; Load(); }); }
        static void Load()
        {
            try
            {
                var d = new Dictionary<string, string[]>(400000); bool oldFormat = false;
                foreach (var l in File.ReadLines(FilePath))
                {
                    var f = l.Split(new[] { '\t' });
                    if (f.Length >= 5) d[f[0]] = new[] { f[1], f[2], f[3], f[4], f.Length >= 6 ? f[5] : "" };
                    else continue;
                    if (f.Length < 6) oldFormat = true;
                }
                lock (gate) { byHex = d; Count = d.Count; State = "ready"; Detail = ""; }
                NeedsKinds = oldFormat;   // saved before 1.29: download again once to learn which aircraft are helicopters, gliders and balloons
                Log.Write("FAA registry loaded: " + d.Count + " aircraft");
            }
            catch (Exception ex) { lock (gate) { State = "error"; Detail = ex.Message; } }
        }

        public static void Download()
        {
            lock (gate) { if (State == "downloading") return; State = "downloading"; Detail = "starting"; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string zip = Path.Combine(Program.AppDataDir, "faa-registry.zip");
                try
                {
                    string src = Settings.Get("faaRegistryUrl");
                    if (string.IsNullOrEmpty(src)) src = "https://registry.faa.gov/database/ReleasableAircraft.zip";
                    if (src.StartsWith("file:")) File.Copy(src.Substring(5), zip, true);     // for testing
                    else
                    {
                        Net.Guard();
                        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                        var req = (HttpWebRequest)WebRequest.Create(src);
                        req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " + Tiles.UserAgent;
                        req.Timeout = 30000; req.ReadWriteTimeout = 60000;
                        using (var resp = (HttpWebResponse)req.GetResponse())
                        using (var rs = resp.GetResponseStream())
                        using (var fs = File.Create(zip))
                        {
                            try { var lm = resp.Headers[HttpResponseHeader.LastModified]; if (!string.IsNullOrEmpty(lm)) Settings.Set("faaRegistryModified", lm); } catch (Exception qx) { Noticed.Note(qx); }
                            var buf = new byte[65536]; long total = 0, len = resp.ContentLength; int n; DateTime last = DateTime.MinValue;
                            while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                            {
                                fs.Write(buf, 0, n); total += n;
                                if ((DateTime.UtcNow - last).TotalMilliseconds > 500) { last = DateTime.UtcNow; lock (gate) Detail = (total / 1048576) + (len > 0 ? " of " + (len / 1048576) : "") + " MB"; }
                            }
                        }
                    }
                    lock (gate) Detail = "reading";
                    Net.Ok("faa");
                    BuildTsv(zip);
                    try { File.Delete(zip); } catch (Exception qx) { Noticed.Note(qx); }
                    Load();
                }
                catch (Exception ex)
                {
                    lock (gate) { State = byHex != null ? "ready" : "error"; Detail = "Download failed: " + ex.Message; }
                    Log.Write("FAA registry download failed: " + ex.Message); Net.Fail("faa", ex.Message);
                }
            });
        }

        static List<string> Csv(string line)
        {
            var r = new List<string>(); var sb = new StringBuilder(); bool q = false;
            foreach (char c in line)
            {
                if (c == '"') q = !q;
                else if (c == ',' && !q) { r.Add(sb.ToString().Trim()); sb.Length = 0; }
                else sb.Append(c);
            }
            r.Add(sb.ToString().Trim());
            return r;
        }

        // FAA aircraft type (1 glider, 2 balloon, 3 blimp, 4/5 fixed wing, 6 rotorcraft, 7 weight-shift, 8 powered parachute, 9 gyroplane)
        // and weight class (CLASS 1 up to 12,499 lb).
        static string KindFromFaa(string type, string weight)
        {
            type = (type ?? "").Trim().ToUpperInvariant(); weight = (weight ?? "").Trim().ToUpperInvariant();
            if (type == "6" || type == "9") return "heli";
            if (type == "1") return "glider";
            if (type == "2" || type == "3") return "balloon";
            if (type == "7" || type == "8") return "small";
            if (type == "4" || type == "5" || type == "H") return weight.EndsWith("1") || weight.EndsWith("4") ? "small" : weight.Length > 0 ? "large" : "";
            return "";
        }
        static void BuildTsv(string zipPath)
        {
            var models = new Dictionary<string, string>(); var kinds = new Dictionary<string, string>();
            using (var z = System.IO.Compression.ZipFile.OpenRead(zipPath))
            {
                var acft = z.Entries.FirstOrDefault(e => e.Name.Equals("ACFTREF.txt", StringComparison.OrdinalIgnoreCase));
                if (acft != null)
                    using (var rd = new StreamReader(acft.Open(), Encoding.UTF8))
                    {
                        var head = Csv(rd.ReadLine().TrimStart('﻿'));
                        int iCode = head.IndexOf("CODE"), iMfr = head.IndexOf("MFR"), iModel = head.IndexOf("MODEL"), iTyp = head.IndexOf("TYPE-ACFT"), iWt = head.IndexOf("AC-WEIGHT");
                        string l;
                        while ((l = rd.ReadLine()) != null)
                        {
                            var f = Csv(l); if (f.Count <= Math.Max(iCode, Math.Max(iMfr, iModel)) || iCode < 0) continue;
                            models[f[iCode]] = (f[iMfr] + " " + f[iModel]).Trim();
                            kinds[f[iCode]] = KindFromFaa(iTyp >= 0 && iTyp < f.Count ? f[iTyp] : "", iWt >= 0 && iWt < f.Count ? f[iWt] : "");
                        }
                    }
                var master = z.Entries.FirstOrDefault(e => e.Name.Equals("MASTER.txt", StringComparison.OrdinalIgnoreCase));
                if (master == null) throw new Exception("MASTER.txt isn't in the download");
                string tmp = FilePath + ".tmp"; int count = 0;
                using (var rd = new StreamReader(master.Open(), Encoding.UTF8))
                using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                {
                    var head = Csv(rd.ReadLine().TrimStart('﻿'));
                    int iN = head.IndexOf("N-NUMBER"), iName = head.IndexOf("NAME"), iMdl = head.IndexOf("MFR MDL CODE"), iHex = head.IndexOf("MODE S CODE HEX"), iType = head.IndexOf("TYPE REGISTRANT"), iAcft = head.IndexOf("TYPE AIRCRAFT");
                    if (iN < 0 || iName < 0 || iHex < 0) throw new Exception("MASTER.txt has unexpected columns");
                    string l;
                    while ((l = rd.ReadLine()) != null)
                    {
                        var f = Csv(l); if (f.Count <= iHex) continue;
                        string hex = f[iHex].ToUpperInvariant(); if (hex.Length != 6) continue;
                        string mdl; models.TryGetValue(iMdl >= 0 ? f[iMdl] : "", out mdl);
                        w.Write(hex); w.Write('\t'); w.Write("N" + f[iN]); w.Write('\t'); w.Write(f[iName].Replace('\t', ' ')); w.Write('\t');
                        string kind; if (!kinds.TryGetValue(iMdl >= 0 ? f[iMdl] : "", out kind) || kind == "") kind = KindFromFaa(iAcft >= 0 && iAcft < f.Count ? f[iAcft] : "", "");
                        w.Write((mdl ?? "").Replace('\t', ' ')); w.Write('\t'); w.Write(iType >= 0 ? f[iType] : ""); w.Write('\t'); w.Write(kind ?? ""); w.Write('\n');
                        count++;
                    }
                }
                if (count < 1000 && !Settings.Get("faaRegistryUrl").StartsWith("file:")) throw new Exception("only " + count + " aircraft in the download");
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
        }

        // law, fire, med, mil, or "" from overrides, owner and callsign.
        static readonly System.Text.RegularExpressions.Regex Law = new System.Text.RegularExpressions.Regex(@"\b(SHERIFF|POLICE|STATE PATROL|HIGHWAY PATROL|CUSTOMS|BORDER PROTECTION|PUBLIC SAFETY|LAW ENFORCEMENT|MARSHALS?|FEDERAL BUREAU OF INVESTIGATION|DRUG ENFORCEMENT|CONSTABLE|STATE TROOPERS?)\b");
        static readonly System.Text.RegularExpressions.Regex Fire = new System.Text.RegularExpressions.Regex(@"\b(FIRE|FIREFIGHTING|FORESTRY|FOREST SERVICE|NATURAL RESOURCES|CAL FIRE|AIR TANKER|TANKER|FIRE PROTECTION|SMOKEJUMPERS?|AERIAL FIRE)\b");
        static readonly System.Text.RegularExpressions.Regex Med = new System.Text.RegularExpressions.Regex(@"\b(AIRLIFT NORTHWEST|LIFE ?FLIGHT|AIR METHODS|AMBULANCE|MEDEVAC|MED ?FLIGHT|MEDICAL|AIR EVAC|CARE ?FLIGHT|MERCY|PHI HEALTH|HEALTH|HOSPITAL|LIFE ?LINE|LIFESTAR|LIFE ?NET|REACH AIR)\b");
        static readonly string[] MilCalls = { "RCH", "REACH", "CNV", "NAVY", "PAT", "EVAC", "SPAR", "SAM", "VV", "BOXER", "KNIFE", "TOPCAT", "RRR", "CFC", "ASCOT", "HKY", "IAM", "GAF", "ROF", "CGX" };

        public static string Role(string hex, string n, string owner, string call, string regType)
        {
            string ov = Override(n, hex); if (ov != null) return ov;
            string c = (call ?? "").ToUpperInvariant(), o = (owner ?? "").ToUpperInvariant();
            // US Coast Guard: flight ID "C" + 4-digit side number (C6051, C2004), or CG / COASTGUARD prefixes.
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^(C\d{4}|CG\d{3,4}|COASTGUARD\d*|COAST GUARD.*)$") || o.Contains("COAST GUARD")) return "cg";
            // 3.46.1: an airline flight number (QXE2072, ASA1234) is a scheduled flight: the owner's name never makes it police,
            // fire or medical (a leasing trust or bank as owner can trip those words). Tags you set still apply (Override above).
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^[A-Z]{3}\d{1,4}[A-Z]{0,2}$") && !c.StartsWith("CGX")) o = "";
            if (o.Length > 0 && Law.IsMatch(o)) return "law";
            if (o.Length > 0 && Med.IsMatch(o)) return "med";
            if (o.Length > 0 && Fire.IsMatch(o) && !o.Contains("FIRESTONE")) return "fire";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^(TNKR|TANKER|TKR|AIRATTACK|ATTACK|CALFIRE|CDF)\d*")) return "fire";
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^(LIFEGUARD|LIFE|MEDEVAC|LN\d)")) return "med";
            int v; int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out v);
            if (v >= 0xADF7C8 && v <= 0xAFFFFF) return "mil";
            foreach (var p in MilCalls) if (c.StartsWith(p) && c.Length > p.Length && char.IsDigit(c[p.Length])) return "mil";
            return "";
        }

        // ---- 3.81.0: the owner as it goes in an APRS comment: "WASHINGTON STATE PATROL" is Washington State Patrol. "" when it
        // shouldn't or can't be said: a private person's name never goes on the air, and a bank or a trust isn't who flies it.
        static readonly string[] Lower = { "OF", "THE", "AND", "FOR" };
        static readonly string[] Upper = { "US", "USA", "FBI", "DEA", "DHS", "NASA", "NOAA", "USDA", "PHI", "NW", "SW", "NE", "SE", "WA", "OR", "ID", "BC", "II", "III" };
        static readonly string[][] Short = { new[] { "Department", "Dept" }, new[] { "University", "Univ" }, new[] { "International", "Intl" }, new[] { "Association", "Assn" }, new[] { "Services", "Svcs" }, new[] { "Service", "Svc" }, new[] { "Protection", "Prot" }, new[] { "Natural Resources", "Nat Res" }, new[] { "County", "Co" }, new[] { "Washington", "WA" }, new[] { "National", "Natl" } };
        public static string OwnerText(string owner, string regType, string role, int room)
        {
            if (role == "cg") return room >= 14 ? "US Coast Guard" : "";
            string o = System.Text.RegularExpressions.Regex.Replace((owner ?? "").ToUpperInvariant(), @"[^A-Z0-9 &'.\-]", " ").Trim(); if (o.Length == 0 || room < 4) return "";
            // the FAA's kinds of owner: 3 corporation, 5 government, 7 LLC, 8 non-citizen corporation. The others are people (1, 2, 4, 9).
            // A list saved without the kind: only a name that's plainly an agency or a medical or fire service.
            bool known = Law.IsMatch(o) || Med.IsMatch(o) || Fire.IsMatch(o); string t = (regType ?? "").Trim();
            if (!(t == "3" || t == "5" || t == "7" || t == "8" || t == "" && known)) return "";
            if (System.Text.RegularExpressions.Regex.IsMatch(o, @"\b(TRUSTEE|TRUST|BANK|BANKERS|LEASING|LEASE|FINANCE|FINANCIAL|FUNDING)\b")) return "";
            o = System.Text.RegularExpressions.Regex.Replace(o, @"\bUNITED STATES( OF AMERICA)?\b", "US"); o = System.Text.RegularExpressions.Regex.Replace(o, @"\bU\.? ?S\.?(?= )", "US");
            for (int i = 0; i < 2; i++) o = System.Text.RegularExpressions.Regex.Replace(o, @"[ ,.]+(INC|LLC|L\.L\.C|CORP|CORPORATION|LTD|LP|LLP|CO|COMPANY|INCORPORATED)\.?$", "");
            var w = o.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); for (int i = 0; i < w.Length; i++) w[i] = Upper.Contains(w[i]) ? w[i] : i > 0 && Lower.Contains(w[i]) ? w[i].ToLowerInvariant() : System.Text.RegularExpressions.Regex.Replace(w[i].ToLowerInvariant(), @"^[a-z]|(?<=[\-&.])[a-z]", m => m.Value.ToUpperInvariant());
            string s = string.Join(" ", w); foreach (var x in Short) { if (s.Length <= room) break; s = System.Text.RegularExpressions.Regex.Replace(s, @"\b" + x[0] + @"\b", x[1]); }
            if (s.Length > room) { int cut = s.LastIndexOf(' ', room); if (cut < 4) return ""; s = System.Text.RegularExpressions.Regex.Replace(s.Substring(0, cut), @"( (of|the|and|for|&))+$", "").TrimEnd(' ', '-'); }   // never in the middle of a word
            return s;
        }

        // 3.73.0: what marked it, for its card: your own tag, a linked station's, the owner's name, or the callsign and address
        public static string Why(string hex, string n, string owner, string call, string role)
        {
            if (OwnOverride(n, hex) != null) return "mine"; if (Override(n, hex) != null) return "shared";
            return !string.IsNullOrEmpty(owner) && Role(hex, n, "", call, null) != role ? "owner" : "call";
        }
        static string Override(string n, string hex)
        {
            var mine = OwnOverride(n, hex); if (mine != null) return mine;
            // a tag shared by a linked CommsUnit, when this station has none of its own
            string sv = Links.SharedTag("ac", hex) ?? (n != null ? Links.SharedTag("ac", n) ?? (n.StartsWith("N") ? Links.SharedTag("ac", n.Substring(1)) : null) : null);
            if (sv == null) return null; sv = sv.ToLowerInvariant();
            return sv == "law" || sv == "fire" || sv == "med" || sv == "mil" || sv == "cg" || sv == "hl" ? sv : null;
        }
        static string OwnOverride(string n, string hex)
        {
            string text = Settings.Get("acRoles"); if (string.IsNullOrEmpty(text)) return null;
            foreach (var raw in text.Split(new[] { '\n' }))
            {
                var parts = raw.Trim().Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                string key = parts[0].ToUpperInvariant(), role = parts[1].ToLowerInvariant();
                if (role == "medical") role = "med"; if (role == "military") role = "mil"; if (role == "police") role = "law";
                if (role == "coastguard" || role == "uscg" || role == "coast") role = "cg"; if (role == "highlight" || role == "hi") role = "hl";
                if ((n != null && key == n.ToUpperInvariant()) || key == hex.ToUpperInvariant() || (n != null && "N" + key == n.ToUpperInvariant()))
                    return role == "law" || role == "fire" || role == "med" || role == "mil" || role == "cg" || role == "hl" ? role : "";
            }
            return null;
        }
    }

    // ---------------------------------------------------------------- ADS-B aircraft from a local feeder (dump1090 and similar)
    // Port 30003 (BaseStation/SBS): decoded positions, one CSV line per message.
    // Port 30002 (raw): Mode S frames like "*8D4840D6202CC371C32CE0576098;" that we decode ourselves (DF17/18).
    class Aircraft
    {
        public Dictionary<string, object> Ev;   // what the page was last sent about it (the shared map draws from the same)
        public string Hex, Call = "";
        public double Lat = double.NaN, Lon = double.NaN;
        public int Alt = int.MinValue, Speed = -1, Track = -1;
        public DateTime Seen, PosTime, SentSeen;   // SentSeen: the last-heard time the map was given
        public bool Dirty, Out; public DateTime LineTime;   // 3.80.0. Out: heard here, and not told to the linked units yet. LineTime: last passed on to them line by line
        public string Role = "", RoleCall, RoleWhy = ""; public bool RoleReg;
        public DateTime[] BandTime = new DateTime[2];   // [0] 1090 MHz, [1] 978 MHz UAT
        public string FieldSrc = ""; public DateTime FieldTime;
        public string Cat = "";                         // ADS-B emitter category: A1 light ... A7 rotorcraft, B1 glider, B2 balloon...
        public string TypeCode = "", TypeDesc = "";      // ICAO type designator (E145, H60...) from the feed, if it sends one
        public int VRate = int.MinValue; public DateTime VRateTime;   // vertical rate, feet per minute (+ climbing), and when it was heard
        public int Ground = -1; public DateTime GroundTime;          // 1 on the ground, 0 airborne, -1 unknown
        public string Squawk = "", Emerg = "";              // Mode A code, and the ADS-B emergency state (general, unlawful, nordo, lifeguard, minfuel, downed) // which source last set callsign/altitude/speed, so two sources don't fight
        public DateTime DirectTime;                     // last heard from the aircraft itself (not a TIS-B / ADS-R rebroadcast)
        public bool Rebroadcast;                        // only known from ground rebroadcasts
        public DateTime EmAt; public string EmSrc = ""; public Dictionary<string, object> EmRec;   // 3.74.0: when an emergency was last reported, by which source, and its line under Recent emergencies
        // raw CPR halves: [0] even, [1] odd
        public int[] CprLat = new int[2], CprLon = new int[2];
        public DateTime[] CprTime = new DateTime[2];
    }

    static class Adsb
    {
        // The page's aircraft picture for one aircraft: its family shape, in its color (emergency, Coast Guard, police
        // and fire, medical, military, registered or airline, or the usual amber).
        public static string IconName(Aircraft a)
        {
            bool icao = a.Hex.Length == 6;
            var reg = icao ? AcRegistry.Find(a.Hex) : null;
            string n = reg != null ? reg[0] : icao ? AcRegistry.NNumber(a.Hex) : null;
            var ty = TypeOf(a);
            string k0 = KindOf(a.Cat, reg, a.Call), fam = FamilyOf(ty != null ? ty[0] : "", ty != null ? ty[1] : "", a.Call, k0, ty != null && ty.Length > 2 ? ty[2] : "");
            fam = HeliRefine(fam, ty != null ? ty[0] : "", reg != null ? reg[2] : null);
            if (string.IsNullOrEmpty(fam) || !MapIcons.Has("ac-" + fam + "-amber")) fam = k0 == "heli" ? "heli" : k0 == "small" ? "small" : "large";
            string role = a.Role ?? "", call = (a.Call ?? "").Trim();
            string col = (!string.IsNullOrEmpty(a.Emerg) && a.Emerg != "none") || a.Squawk == "7500" || a.Squawk == "7600" || a.Squawk == "7700" ? "emg"
                : role == "cg" ? "cg" : role == "law" || role == "fire" ? "red" : role == "med" ? "med" : role == "mil" ? "gray"
                : System.Text.RegularExpressions.Regex.IsMatch(call, @"^[A-Z]{3}\d") || n != null ? "white" : "amber";
            return "ac-" + fam + "-" + col;
        }

        public static List<Aircraft> Snapshot() { lock (gate) return planes.Values.ToList(); }

        static readonly object gate = new object();
        static readonly Dictionary<string, Aircraft> planes = new Dictionary<string, Aircraft>();
        static volatile bool want;
        static int gen;
        static TcpClient client;
        static Timer pub;
        public static string State = "off", Detail = "";
        public static long Messages;

        public static string Source { get { var v = Settings.Get("adsbSource"); return v == "sdr" ? "sdr" : v == "off" ? "off" : "remote"; } }
        public static string Host { get { return Source == "sdr" ? "127.0.0.1" : Settings.Get("adsbHost") ?? "127.0.0.1"; } }
        public static int Port { get { if (Source == "sdr") return 30003; int p; return int.TryParse(Settings.Get("adsbPort"), out p) && p > 0 ? p : 30003; } }
        public static string Mode { get { return Source == "sdr" ? "sbs" : Settings.Get("adsbMode") == "raw" ? "raw" : "sbs"; } }
        public static bool On { get { return Settings.Get("adsb") == "true"; } }

        public static void Configure(bool on, string host, int port, string mode)
        {
            if (!string.IsNullOrEmpty(host)) Settings.Set("adsbHost", host.Trim());
            if (port > 0) Settings.Set("adsbPort", port.ToString());
            if (mode == "raw" || mode == "sbs") Settings.Set("adsbMode", mode);
            if (Source == "off" && !Feeds.Any()) on = false;
            Settings.Set("adsb", on ? "true" : "false");
            if (on) Restart(); else Stop();
        }
        public static void Reclassify() { lock (gate) foreach (var a in planes.Values) { a.RoleCall = null; a.Dirty = true; } }
        public static void Touch(string hex) { lock (gate) { Aircraft a; if (planes.TryGetValue(hex, out a)) a.Dirty = true; } }
        // The Highlight button in an aircraft's window: add or remove its line in your own tags.
        public static void SetTag(string hex, string role)
        {
            hex = (hex ?? "").ToUpperInvariant();
            var lines = (Settings.Get("acRoles") ?? "").Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Trim().Length > 0)
                .Where(x => { var p = x.Trim().Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries); return p.Length == 0 || p[0].ToUpperInvariant() != hex; }).ToList();
            if (!string.IsNullOrEmpty(role)) lines.Add(hex + " " + role);
            Settings.Set("acRoles", string.Join("\n", lines));
        }
        public static void AutoStart() { if (pub == null) pub = new Timer(_ => Publish(), null, 2000, 2000); if (On) Restart(); }

        static void Stop()
        {
            lock (gate) { want = false; gen++; try { if (client != null) client.Close(); } catch (Exception qx) { Noticed.Note(qx); } planes.Clear(); }
            SetState("off", "");
            Feeds.StopAll();
        }
        public static DateTime LastData = DateTime.MinValue;
        public static void Reconnect() { Restart(); }
        static void Restart()
        {
            int g; lock (gate) { want = Source != "off"; g = ++gen; try { if (client != null) client.Close(); } catch (Exception qx) { Noticed.Note(qx); } planes.Clear(); }
            if (Source != "off") new Thread(() => Loop(g)) { IsBackground = true, Name = "adsb" }.Start(); else SetState("off", "");
            Feeds.StartAll();
        }
        static void SetState(string st, string d)
        {
            State = st; Detail = d;
            Events.Publish(new Dictionary<string, object> { { "type", "adsbStatus" }, { "state", st }, { "detail", d }, { "ts", Jobs.Now() } }, true);
        }

        static void Loop(int g)
        {
            int wait = 3;
            while (want && g == gen)
            {
                string host = Host, mode = Mode; int port = Port;
                try
                {
                    SetState("connecting", host + ":" + port);
                    var c = new TcpClient();
                    lock (gate) { if (g != gen) return; client = c; }
                    var ar = c.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new Exception("no answer from " + host + ":" + port);
                    c.EndConnect(ar); Net.KeepAlive(c);
                    c.ReceiveTimeout = 120000;
                    var rd = new StreamReader(c.GetStream(), Encoding.ASCII);
                    SetState("connected", host + ":" + port + (mode == "raw" ? " (raw)" : ""));
                    Log.Write("ADS-B: connected to " + host + ":" + port + " (" + mode + ")");
                    wait = 3;
                    string line;
                    while (want && g == gen && (line = rd.ReadLine()) != null)
                    {
                        Messages++; LastData = DateTime.UtcNow;
                        try { if (mode == "raw") Raw(line); else Sbs(line); } catch (Exception qx) { Noticed.Note(qx); }
                    }
                    if (want && g == gen) throw new Exception("the feeder closed the connection");
                }
                catch (Exception ex)
                {
                    if (want && g == gen)
                    {
                        string msg = ex is SocketException ? "nothing is listening on " + host + ":" + port : ex.Message;
                        SetState("error", msg); Log.Write("ADS-B: " + msg);
                    }
                }
                finally { lock (gate) { try { if (client != null) client.Close(); } catch (Exception qx) { Noticed.Note(qx); } client = null; } }
                if (!want || g != gen) break;
                for (int i = 0; i < wait * 10 && want && g == gen; i++) Thread.Sleep(100);
                wait = Math.Min(wait * 2, 60);
            }
        }

        static void Heard(Aircraft a, int band, bool direct) { Heard(a, band, direct, "tcp" + band); }
        static void Heard(Aircraft a, int band, bool direct, string src)
        {
            var now = DateTime.UtcNow;
            if (src.StartsWith("tcp")) { a.FieldSrc = src; a.FieldTime = now; }
            if ((now - a.BandTime[band]).TotalSeconds > 60) a.Dirty = true;   // a band newly heard changes the tag
            a.BandTime[band] = now;
            if (direct) { if (a.Rebroadcast) a.Dirty = true; a.DirectTime = now; a.Rebroadcast = false; }
        }
        static Aircraft Get(string hex)
        {
            Aircraft a;
            if (!planes.TryGetValue(hex, out a)) planes[hex] = a = new Aircraft { Hex = hex };
            a.Seen = DateTime.UtcNow;
            return a;
        }

        public static void Sbs(string line) { Sbs(line, 0); }
        public static void Sbs(string line, int band)
        {
            var f = line.Split(new[] { ',' });
            if (f.Length < 16 || f[0] != "MSG" || f[4].Length != 6) return;
            if (band == 0) Links.OnSbs(line); bool own = !Links.Relaying;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            lock (gate)
            {
                var a = Get(f[4].ToUpperInvariant()); if (own) { if (band == 0) a.LineTime = DateTime.UtcNow; else a.Out = true; }
                Heard(a, band, true);
                if (f[10].Trim().Length > 0) { a.Call = f[10].Trim(); a.Dirty = true; }
                int alt; if (int.TryParse(f[11], out alt)) { a.Alt = alt; a.Dirty = true; }
                double v;
                if (double.TryParse(f[12], System.Globalization.NumberStyles.Float, inv, out v)) { a.Speed = (int)Math.Round(v); a.Dirty = true; }
                if (double.TryParse(f[13], System.Globalization.NumberStyles.Float, inv, out v)) { a.Track = (int)Math.Round(v) % 360; a.Dirty = true; }
                double la, lo;
                if (double.TryParse(f[14], System.Globalization.NumberStyles.Float, inv, out la) && double.TryParse(f[15], System.Globalization.NumberStyles.Float, inv, out lo) && (la != 0 || lo != 0))
                { a.Lat = la; a.Lon = lo; a.PosTime = DateTime.UtcNow; a.Dirty = true; }
                int vr; if (f.Length > 16 && int.TryParse(f[16].Trim(), out vr)) { if (vr != a.VRate) a.Dirty = true; a.VRate = vr; a.VRateTime = DateTime.UtcNow; }
                if (f[1] == "2") SetGround(a, 1);
                else if (f.Length > 21) { var g = f[21].Trim(); if (g == "-1" || g == "1") SetGround(a, 1); else if (g == "0" && (f[1] == "3" || f[1] == "4")) SetGround(a, 0); }
                var sbEm = f.Length > 19 && f[1] == "6" ? f[19].Trim() : "";
                AcEmerg.Report(a, f.Length > 17 ? f[17].Trim() : null, sbEm == "-1" || sbEm == "1" ? "general" : sbEm == "0" ? "" : null, "sbs", true);
            }
        }

        // ---- raw Mode S
        static readonly string Chars = "#ABCDEFGHIJKLMNOPQRSTUVWXYZ##### ###############0123456789######";

        public static bool CrcOk(byte[] m)
        {
            // CRC-24 over all 112 bits with generator 0xFFF409 (plus the leading 1); a good frame leaves 0.
            uint gen = 0x1FFF409; ulong reg = 0;
            int bits = m.Length * 8;
            for (int i = 0; i < bits; i++)
            {
                reg = (reg << 1) | (ulong)((m[i / 8] >> (7 - i % 8)) & 1);
                if ((reg & 0x1000000) != 0) reg ^= gen;
            }
            return (reg & 0xFFFFFF) == 0;
        }

        public static void Raw(string line) { Raw(line, 0); }
        public static void Raw(string line, int band)
        {
            string t = line.Trim();
            if (t.StartsWith("@") && t.Length > 13) t = t.Substring(13);       // "@" + 12-digit timestamp (mlat format)
            else if (t.StartsWith("*")) t = t.Substring(1);
            else return;
            t = t.TrimEnd(';');
            if (t.Length != 28) return;                                          // only 112-bit extended squitters carry ADS-B
            var m = new byte[14];
            for (int i = 0; i < 14; i++) m[i] = Convert.ToByte(t.Substring(i * 2, 2), 16);
            int df = m[0] >> 3;
            if (df != 17 && !(df == 18 && (m[0] & 7) == 0)) return;
            if (!CrcOk(m)) return;
            string hex = t.Substring(2, 6).ToUpperInvariant();
            ulong me = 0; for (int i = 4; i < 11; i++) me = (me << 8) | m[i];
            Func<int, int, int> bitsOf = (a, b) => (int)((me >> (56 - b)) & ((1UL << (b - a + 1)) - 1));
            int tc = bitsOf(1, 5);
            lock (gate)
            {
                var ac = Get(hex); if (!Links.Relaying) ac.Out = true;
                Heard(ac, band, true);
                if (tc >= 1 && tc <= 4)
                {
                    var sb = new StringBuilder();
                    for (int i = 0; i < 8; i++) sb.Append(Chars[bitsOf(9 + i * 6, 14 + i * 6)]);
                    string call = sb.ToString().Replace("#", "").Trim();
                    if (call.Length > 0) { ac.Call = call; ac.Dirty = true; }
                    int ca = bitsOf(6, 8);   // emitter category: type code 4 = set A, 3 = B, 2 = C
                    if (ca > 0 && tc >= 2) { string cat = (tc == 4 ? "A" : tc == 3 ? "B" : "C") + ca; if (cat != ac.Cat) { ac.Cat = cat; ac.Dirty = true; } }
                }
                else if (tc >= 5 && tc <= 8) SetGround(ac, 1);   // surface position message
                else if ((tc >= 9 && tc <= 18) || (tc >= 20 && tc <= 22))
                {
                    SetGround(ac, 0);
                    int a12 = bitsOf(9, 20);
                    if (tc <= 18 && (a12 & 0x10) != 0) { int n = ((a12 & 0xFE0) >> 1) | (a12 & 0xF); ac.Alt = n * 25 - 1000; ac.Dirty = true; }
                    int odd = bitsOf(22, 22);
                    ac.CprLat[odd] = bitsOf(23, 39); ac.CprLon[odd] = bitsOf(40, 56); ac.CprTime[odd] = DateTime.UtcNow;
                    double la, lo;
                    bool haveRef = !double.IsNaN(ac.Lat) && (DateTime.UtcNow - ac.PosTime).TotalSeconds < 30;
                    if (haveRef && CprLocal(ac.Lat, ac.Lon, odd, ac.CprLat[odd] / 131072.0, ac.CprLon[odd] / 131072.0, out la, out lo) && Dist(la, lo, ac.Lat, ac.Lon) < 30)
                    { ac.Lat = la; ac.Lon = lo; ac.PosTime = DateTime.UtcNow; ac.Dirty = true; }
                    else if (Math.Abs((ac.CprTime[0] - ac.CprTime[1]).TotalSeconds) < 10 && ac.CprTime[0] != DateTime.MinValue && ac.CprTime[1] != DateTime.MinValue
                             && CprGlobal(ac.CprLat[0] / 131072.0, ac.CprLon[0] / 131072.0, ac.CprLat[1] / 131072.0, ac.CprLon[1] / 131072.0, odd, out la, out lo))
                    { ac.Lat = la; ac.Lon = lo; ac.PosTime = DateTime.UtcNow; ac.Dirty = true; }
                }
                else if (tc == 28 && bitsOf(6, 8) == 1)
                {
                    // Emergency / priority status with the Mode A code (13-bit identity, order C1 A1 C2 A2 C4 A4 X B1 D1 B2 D2 B4 D4).
                    int st = bitsOf(9, 11), id = bitsOf(12, 24);
                    Func<int, int> bit = i => (id >> (12 - i)) & 1;
                    int A = bit(1) | bit(3) << 1 | bit(5) << 2, B = bit(7) | bit(9) << 1 | bit(11) << 2, C = bit(0) | bit(2) << 1 | bit(4) << 2, D = bit(8) | bit(10) << 1 | bit(12) << 2;
                    string sq = "" + A + B + C + D;
                    string em = new[] { "", "general", "lifeguard", "minfuel", "nordo", "unlawful", "downed", "" }[st];
                    AcEmerg.Report(ac, sq, em, "raw", true);
                }
                else if (tc == 19)
                {
                    int st = bitsOf(6, 8);
                    if (st == 1 || st == 2)
                    {
                        int dew = bitsOf(14, 14), vew = bitsOf(15, 24) - 1, dns = bitsOf(25, 25), vns = bitsOf(26, 35) - 1;
                        if (vew >= 0 && vns >= 0)
                        {
                            int k = st == 2 ? 4 : 1;
                            double ve = (dew == 1 ? -vew : vew) * k, vn = (dns == 1 ? -vns : vns) * k;
                            ac.Speed = (int)Math.Round(Math.Sqrt(ve * ve + vn * vn));
                            ac.Track = (int)Math.Round((Math.Atan2(ve, vn) * 180 / Math.PI + 360) % 360) % 360;
                            ac.Dirty = true;
                        }
                    }
                    if (st >= 1 && st <= 4)
                    {
                        int svr = bitsOf(37, 37), vr = bitsOf(38, 46);
                        if (vr > 0) { int fpm = (vr - 1) * 64 * (svr == 1 ? -1 : 1); if (fpm != ac.VRate) ac.Dirty = true; ac.VRate = fpm; ac.VRateTime = DateTime.UtcNow; }
                        SetGround(ac, 0);
                    }
                }
            }
        }

        static void SetGround(Aircraft a, int g) { if (g != a.Ground) a.Dirty = true; a.Ground = g; a.GroundTime = DateTime.UtcNow; }
        static double Mod(double a, double b) { double r = a % b; return r < 0 ? r + b : r; }
        public static int NL(double lat)
        {
            if (Math.Abs(lat) < 1e-9) return 59;
            if (Math.Abs(Math.Abs(lat) - 87) < 1e-9) return 2;
            if (Math.Abs(lat) > 87) return 1;
            double a = 1 - Math.Cos(Math.PI / 30);
            double b = Math.Pow(Math.Cos(Math.PI / 180 * Math.Abs(lat)), 2);
            return (int)Math.Floor(2 * Math.PI / Math.Acos(1 - a / b));
        }
        public static bool CprGlobal(double latE, double lonE, double latO, double lonO, int newest, out double lat, out double lon)
        {
            lat = lon = 0;
            double dE = 360.0 / 60, dO = 360.0 / 59;
            double j = Math.Floor(59 * latE - 60 * latO + 0.5);
            double rE = dE * (Mod(j, 60) + latE), rO = dO * (Mod(j, 59) + latO);
            if (rE >= 270) rE -= 360; if (rO >= 270) rO -= 360;
            if (NL(rE) != NL(rO)) return false;
            lat = newest == 0 ? rE : rO;
            int nl = NL(lat);
            int ni = Math.Max(nl - newest, 1);
            double m = Math.Floor(lonE * (nl - 1) - lonO * nl + 0.5);
            lon = 360.0 / ni * (Mod(m, ni) + (newest == 0 ? lonE : lonO));
            if (lon >= 180) lon -= 360;
            return Math.Abs(lat) <= 90;
        }
        public static bool CprLocal(double refLat, double refLon, int odd, double cLat, double cLon, out double lat, out double lon)
        {
            double dLat = 360.0 / (60 - odd);
            double j = Math.Floor(refLat / dLat) + Math.Floor(0.5 + Mod(refLat, dLat) / dLat - cLat);
            lat = dLat * (j + cLat);
            int ni = Math.Max(NL(lat) - odd, 1);
            double dLon = 360.0 / ni;
            double m = Math.Floor(refLon / dLon) + Math.Floor(0.5 + Mod(refLon, dLon) / dLon - cLon);
            lon = dLon * (m + cLon);
            if (lon >= 180) lon -= 360;
            return Math.Abs(lat) <= 90;
        }
        static double Dist(double a, double b, double c, double d)
        {
            double r = Math.PI / 180, x = Math.Sin((c - a) * r / 2), y = Math.Sin((d - b) * r / 2);
            return 2 * 6371 * Math.Asin(Math.Sqrt(x * x + Math.Cos(a * r) * Math.Cos(c * r) * y * y));
        }

        // One aircraft.json (dump1090-fa, dump978-fa / skyaware978, readsb, tar1090). band 1 = 978 MHz UAT.
        // Returns how many aircraft with a recent position it held.
        public static int Json(string text, int band) { return Json(text, band, "json" + band); }
        // late: how many seconds ago the source last made a new list. Its aircraft are that much older than they say.
        public static int Json(string text, int band, string src, double late = 0)
        {
            return Json(Program.Json.DeserializeObject(text) as Dictionary<string, object>, band, src, late, false);
        }
        // linked: from a linked unit. The newest report wins; an older one only fills in what isn't known yet.
        static int Json(Dictionary<string, object> root, int band, string src, double late, bool linked)
        {
            if (root == null) throw new Exception("not an aircraft.json file");
            object lo; var list = root.TryGetValue("aircraft", out lo) ? lo as object[] : null;
            if (list == null) throw new Exception("no aircraft list in the reply");
            var now = DateTime.UtcNow; int count = 0;
            Func<Dictionary<string, object>, string, double> num = (d, k) => { object v; if (d.TryGetValue(k, out v) && v != null && !(v is string)) { try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch (Exception qx) { Noticed.Note(qx); } } return double.NaN; };
            lock (gate)
            {
                ClockBack(now);
                foreach (var o in list)
                {
                    var d = o as Dictionary<string, object>; if (d == null) continue;
                    object hv; if (!d.TryGetValue("hex", out hv) || hv == null) continue;
                    string hex = hv.ToString().Trim().ToUpperInvariant();
                    if (hex.Length < 6 || hex.Length > 7) continue;
                    double seen = num(d, "seen"); if (double.IsNaN(seen)) seen = 0; seen += late;
                    if (seen > 60) continue;
                    object tv; string type = d.TryGetValue("type", out tv) && tv != null ? tv.ToString() : "";
                    if (type == "uat") band = 1;
                    bool rebroadcast = type.StartsWith("tisb") || type.StartsWith("adsr");
                    Aircraft a; bool known = planes.TryGetValue(hex, out a);
                    // A rebroadcast copy of an aircraft we are hearing directly would only add a second, older track.
                    if (rebroadcast && known && (now - a.DirectTime).TotalSeconds < 30) continue;
                    if (!known) { a = planes[hex] = new Aircraft { Hex = hex }; }
                    var heardAt = now.AddSeconds(-seen);
                    bool older = linked && known && heardAt <= a.FieldTime; if (!linked && heardAt > a.Seen) a.Out = true;
                    if (heardAt > a.Seen) a.Seen = heardAt;
                    if (linked)
                    {
                        object bv; var cs = d.TryGetValue("flight", out bv) && bv != null ? bv.ToString().Trim() : ""; if (a.Call == "" && cs.Length > 0) { a.Call = cs; a.Dirty = true; }
                        double ba = num(d, "alt_baro"); if (double.IsNaN(ba)) ba = num(d, "altitude"); if (a.Alt == int.MinValue && !double.IsNaN(ba)) { a.Alt = (int)ba; a.Dirty = true; }
                        double bs = num(d, "gs"), bt = num(d, "track"); if (a.Speed < 0 && bs >= 0) { a.Speed = (int)bs; a.Dirty = true; } if (a.Track < 0 && bt >= 0) { a.Track = (int)bt % 360; a.Dirty = true; }
                    }
                    if (rebroadcast) { if (!a.Rebroadcast && (now - a.DirectTime).TotalSeconds >= 30) { a.Rebroadcast = true; a.Dirty = true; } }   // the ground station's band says nothing about the aircraft's own
                    else Heard(a, band, true, src);
                    // An emergency is taken from any source; ordinary squawk changes follow the field-source rule below, but the source that reported one can also end it.
                    object sqv; string jsq = d.TryGetValue("squawk", out sqv) && sqv != null ? sqv.ToString().Trim() : "";
                    object emv; string jem = d.TryGetValue("emergency", out emv) && emv != null ? emv.ToString().Trim().ToLowerInvariant() : null;
                    if (jem == "none" || jem == "reserved") jem = "";
                    if (older) { jsq = ""; jem = null; }
                    bool urgent = jsq == "7500" || jsq == "7600" || jsq == "7700" || !string.IsNullOrEmpty(jem);
                    if (urgent || a.EmSrc == src) AcEmerg.Report(a, jsq, jem, src, false);
                    object tcv; if (d.TryGetValue("t", out tcv) && tcv != null) { var t = tcv.ToString().Trim().ToUpperInvariant(); if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^[A-Z0-9]{2,4}$") && t != a.TypeCode) { a.TypeCode = t; a.Dirty = true; } }
                    object dv; if (d.TryGetValue("desc", out dv) && dv != null) { var t = dv.ToString().Trim(); if (t.Length > 0 && t != a.TypeDesc) a.TypeDesc = t; }
                    object catv; if (d.TryGetValue("category", out catv) && catv != null) { var cat = catv.ToString().Trim().ToUpperInvariant(); if (System.Text.RegularExpressions.Regex.IsMatch(cat, @"^[A-D][1-7]$") && cat != a.Cat) { a.Cat = cat; a.Dirty = true; } }
                    // Callsign, altitude, speed and track come from one source at a time: keep the one already in use unless it has gone quiet.
                    if (older || a.FieldSrc != src && (now - a.FieldTime).TotalSeconds < 5) { PosOnly(a, d, num, now, seen, late, ref count); continue; }
                    a.FieldSrc = src; a.FieldTime = heardAt;
                    if (!urgent) AcEmerg.Report(a, jsq, jem, src, true);
                    object fv; if (d.TryGetValue("flight", out fv) && fv != null) { var c = fv.ToString().Trim(); if (c.Length > 0 && c != a.Call) { a.Call = c; a.Dirty = true; } }
                    object ab; double alt = num(d, "alt_baro");
                    if (double.IsNaN(alt) && d.TryGetValue("alt_baro", out ab) && "ground".Equals(ab)) alt = 0;
                    if (double.IsNaN(alt)) alt = num(d, "alt_geom");
                    if (double.IsNaN(alt)) alt = num(d, "altitude");
                    if (!double.IsNaN(alt) && (int)alt != a.Alt) { a.Alt = (int)alt; a.Dirty = true; }
                    if (d.TryGetValue("alt_baro", out ab) && "ground".Equals(ab)) SetGround(a, 1); else if (!double.IsNaN(num(d, "alt_baro"))) SetGround(a, 0);
                    else { object agv; if (d.TryGetValue("airGround", out agv) && agv != null) { var ag = agv.ToString(); if (ag == "ground" || ag == "G") SetGround(a, 1); else if (ag == "airborne" || ag == "A") SetGround(a, 0); } }
                    double vrj = num(d, "baro_rate"); if (double.IsNaN(vrj)) vrj = num(d, "geom_rate"); if (double.IsNaN(vrj)) vrj = num(d, "vert_rate"); if (double.IsNaN(vrj)) vrj = num(d, "vrt");
                    if (!double.IsNaN(vrj)) { int vi = (int)Math.Round(vrj); if (vi != a.VRate) a.Dirty = true; a.VRate = vi; a.VRateTime = DateTime.UtcNow; }
                    double gs = num(d, "gs"); if (double.IsNaN(gs)) gs = num(d, "speed");
                    if (!double.IsNaN(gs) && (int)Math.Round(gs) != a.Speed) { a.Speed = (int)Math.Round(gs); a.Dirty = true; }
                    double trk = num(d, "track"); if (double.IsNaN(trk)) trk = num(d, "true_heading");
                    if (!double.IsNaN(trk) && (int)Math.Round(trk) % 360 != a.Track) { a.Track = (int)Math.Round(trk) % 360; a.Dirty = true; }
                    PosOnly(a, d, num, now, seen, late, ref count);
                }
            }
            return count;
        }
        // ---- 3.80.0: linked units. The items are entries of an aircraft.json, so Json above reads them.
        // all: everything on the map, for a link that just came up. Otherwise what this unit heard since the last call from sources
        // that aren't passed on line by line.
        public static List<Dictionary<string, object>> ForLinks(bool all)
        {
            var r = new List<Dictionary<string, object>>(); var now = DateTime.UtcNow; Func<DateTime, double> ago = t => Math.Round(Math.Max(0, (now - t).TotalSeconds), 1);
            lock (gate)
                foreach (var a in planes.Values)
                {
                    if (!all) { if (!a.Out) continue; a.Out = false; if ((now - a.LineTime).TotalSeconds < 5) continue; }
                    if (double.IsNaN(a.Lat) || ago(a.Seen) > 60) continue;
                    var d = new Dictionary<string, object> { { "hex", a.Hex }, { "seen", ago(a.Seen) }, { "seen_pos", ago(a.PosTime) }, { "lat", Math.Round(a.Lat, 6) }, { "lon", Math.Round(a.Lon, 6) } };
                    if (a.Call != "") d["flight"] = a.Call; if (a.Speed >= 0) d["gs"] = a.Speed; if (a.Track >= 0) d["track"] = a.Track;
                    bool gnd = a.Ground >= 0 && ago(a.GroundTime) < 30; if (gnd && a.Ground == 1) d["alt_baro"] = "ground"; else if (a.Alt != int.MinValue) d[gnd ? "alt_baro" : "altitude"] = a.Alt;
                    if (a.VRate != int.MinValue && ago(a.VRateTime) < 30) d["baro_rate"] = a.VRate;
                    if (a.Squawk != "") d["squawk"] = a.Squawk; d["emergency"] = a.Emerg == "" ? "none" : a.Emerg;
                    if (a.Cat != "") d["category"] = a.Cat; if (a.TypeCode != "") d["t"] = a.TypeCode; if (a.TypeDesc != "") d["desc"] = a.TypeDesc;
                    if (a.Rebroadcast) d["type"] = "tisb_icao"; if (ago(a.BandTime[1]) < 60 && ago(a.BandTime[0]) >= 60) d["uat"] = true;
                    r.Add(d);
                }
            return r;
        }
        public static void FromLink(List<Dictionary<string, object>> l, string station)
        {
            foreach (var g in l.GroupBy(x => x.ContainsKey("uat") ? 1 : 0)) Json(new Dictionary<string, object> { { "aircraft", g.Cast<object>().ToArray() } }, g.Key, "link:" + station, 0, true);
        }
        // 3.66.1: when this computer's clock is set back, what was heard before then is stamped in the future: newer positions
        // would lose to it, and the aircraft would stand still until the clock caught up. Call with the gate held.
        static void ClockBack(DateTime now)
        {
            var lim = now.AddSeconds(1);
            foreach (var a in planes.Values)
            {
                if (a.Seen > lim) { a.Seen = now; a.Dirty = true; } if (a.PosTime > lim) a.PosTime = now; if (a.SentSeen > lim) a.SentSeen = now;
                if (a.FieldTime > lim) a.FieldTime = now; if (a.DirectTime > lim) a.DirectTime = now; if (a.GroundTime > lim) a.GroundTime = now; if (a.VRateTime > lim) a.VRateTime = now;
                for (int i = 0; i < 2; i++) { if (a.BandTime[i] > lim) a.BandTime[i] = now; if (a.CprTime[i] > lim) a.CprTime[i] = DateTime.MinValue; }
            }
        }
        // The freshest position wins, whichever source it came from.
        static void PosOnly(Aircraft a, Dictionary<string, object> d, Func<Dictionary<string, object>, string, double> num, DateTime now, double seen, double late, ref int count)
        {
            double la = num(d, "lat"), ln = num(d, "lon");
            if (double.IsNaN(la) || double.IsNaN(ln) || (la == 0 && ln == 0)) return;
            double sp = num(d, "seen_pos"); if (double.IsNaN(sp)) sp = seen; else sp += late;
            if (sp > 60) return;
            var posAt = now.AddSeconds(-sp);
            if (posAt > a.PosTime) { if (la != a.Lat || ln != a.Lon) a.Dirty = true; a.Lat = la; a.Lon = ln; a.PosTime = posAt; }
            count++;
        }

        // Additional aircraft sources, all merged into the same list by ICAO address.
        public class Feed
        {
            public string Id = "", Type = "json", Url = "", Host = "", State = "off", Detail = "";
            public int Port, Count; public bool Uat, Enabled = true; public DateTime LastOk;
            public int Gen;
            public Dictionary<string, object> ToJson(bool withState)
            {
                var d = new Dictionary<string, object> { { "id", Id }, { "type", Type }, { "url", Url }, { "host", Host }, { "port", Port }, { "uat", Uat }, { "on", Enabled } };
                if (withState) { d["state"] = State; d["detail"] = Detail; d["count"] = Count; d["ago"] = LastOk == DateTime.MinValue ? (object)null : (int)(DateTime.UtcNow - LastOk).TotalSeconds; }
                return d;
            }
        }
        public static class Feeds
        {
            static readonly object fg = new object();
            static List<Feed> list;
            static int runGen;
            static List<Feed> Load()
            {
                if (list != null) return list;
                list = new List<Feed>();
                try
                {
                    var arr = Program.Json.DeserializeObject(Settings.Get("adsbFeeds") ?? "[]") as object[];
                    if (arr != null) foreach (var o in arr) { var f = Parse(o as Dictionary<string, object>); if (f != null) list.Add(f); }
                }
                catch (Exception qx) { Noticed.Note(qx); }
                return list;
            }
            static Feed Parse(Dictionary<string, object> d)
            {
                if (d == null) return null;
                Func<string, string> str = k => { object v; return d.TryGetValue(k, out v) && v != null ? v.ToString().Trim() : ""; };
                var f = new Feed { Id = str("id"), Type = str("type") == "sbs" || str("type") == "raw" || str("type") == "uat978" ? str("type") : "json", Url = str("url"), Host = str("host"), Uat = str("uat") == "True" || str("uat") == "true", Enabled = str("on") != "False" && str("on") != "false" };
                int p; int.TryParse(str("port"), out p); f.Port = p;
                if (f.Id == "") f.Id = Guid.NewGuid().ToString("N").Substring(0, 8);
                if (f.Type == "json")
                {
                    if (f.Url == "") return null;
                    if (!f.Url.Contains("://")) f.Url = "http://" + f.Url;
                    var u = f.Url.ToLowerInvariant();
                    if (!u.StartsWith("http://") && !u.StartsWith("https://") && !(u.StartsWith("file:") && Devices.Fake)) throw new Exception("An aircraft list address must start with http:// or https://.");
                }
                else
                {
                    var h = f.Host;
                    int c = h.LastIndexOf(':'); if (c > 0 && f.Port == 0 && int.TryParse(h.Substring(c + 1), out p)) { f.Host = h.Substring(0, c); f.Port = p; }
                    if (f.Host == "") return null;
                    if (f.Port <= 0 || f.Port > 65535) f.Port = f.Type == "raw" ? 30002 : f.Type == "uat978" ? 30979 : 30003;
                    if (f.Type == "uat978") f.Uat = true;
                }
                return f;
            }
            public static bool Any() { lock (fg) return Load().Any(f => f.Enabled); }
            public static List<object> Snapshot(bool withState) { lock (fg) return Load().Select(f => (object)f.ToJson(withState)).ToList(); }
            public static void Set(object[] arr)
            {
                var fresh = new List<Feed>();
                foreach (var o in arr ?? new object[0]) { var f = Parse(o as Dictionary<string, object>); if (f != null) fresh.Add(f); }
                if (fresh.Count > 8) throw new Exception("At most 8 extra aircraft sources.");
                StopAll();
                lock (fg) list = fresh;
                Settings.Set("adsbFeeds", Program.Json.Serialize(fresh.Select(f => f.ToJson(false)).ToList()));
                Log.Write("ADS-B: " + fresh.Count + " extra source(s): " + string.Join(", ", fresh.Select(f => f.Type == "json" ? f.Url + (f.Uat ? " (UAT)" : "") : f.Host + ":" + f.Port + " (" + f.Type + ")")));
            }
            public static void StopAll() { lock (fg) { runGen++; foreach (var f in Load()) { f.State = "off"; f.Detail = ""; f.Count = 0; } } Changed(); }
            public static void StartAll()
            {
                List<Feed> run; int g;
                lock (fg) { g = ++runGen; run = Load().Where(f => f.Enabled).ToList(); foreach (var f in run) f.Gen = g; }
                foreach (var f in run) { var ff = f; new Thread(() => { if (ff.Type == "json") PollLoop(ff, g); else if (ff.Type == "uat978") UatLoop(ff, g); else TcpLoop(ff, g); }) { IsBackground = true, Name = "adsb-feed" }.Start(); }
                Changed();
            }
            static bool Alive(int g) { return runGen == g; }
            static void St(Feed f, string st, string d) { bool ch = f.State != st || f.Detail != d; f.State = st; f.Detail = d; if (ch) Changed(); }
            public static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "adsbFeeds" }, { "feeds", Snapshot(true) }, { "ts", Jobs.Now() } }, true); }

            static void PollLoop(Feed f, int g)
            {
                int band = f.Uat ? 1 : 0, fails = 0;
                string mark = null; var since = System.Diagnostics.Stopwatch.StartNew();   // the last new list, and how long ago it came (not by the clock, which can be set)
                St(f, "connecting", f.Url);
                while (Alive(g))
                {
                    var t0 = Mono.Utc;
                    try
                    {
                        string text;
                        if (f.Url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) text = File.ReadAllText(new Uri(f.Url).LocalPath);
                        else
                        {
                            var rq = (HttpWebRequest)WebRequest.Create(f.Url);
                            rq.Timeout = 5000; rq.ReadWriteTimeout = 5000; rq.UserAgent = "CommsUnit";
                            rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                            if (IsLocal(rq.RequestUri.Host)) rq.Proxy = null;   // a feeder on your own network: no proxy
                            using (var rs = (HttpWebResponse)rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) text = rd.ReadToEnd();
                        }
                        if (!Alive(g)) break;
                        // 3.66.1: a decoder that has stopped leaves its last list behind, and it's read again and again. Its aircraft
                        // must not look newly heard. Each list says when it was made ("now"); without that, any change will do.
                        var mm = System.Text.RegularExpressions.Regex.Match(text, "\"now\"\\s*:\\s*([0-9.]+)"); string mk = mm.Success ? mm.Groups[1].Value : text;
                        if (mk != mark || (!mm.Success && System.Text.RegularExpressions.Regex.IsMatch(text, "\"aircraft\"\\s*:\\s*\\[\\s*\\]"))) { mark = mk; since.Restart(); }
                        double late = since.Elapsed.TotalSeconds; fails = 0;
                        if (late > 30)
                        {
                            f.Count = 0; if (f.State != "stale") Log.Write("ADS-B: " + f.Url + " answers, but its list hasn't changed for 30 seconds. Its decoder may have stopped.");
                            St(f, "stale", "It answers, but its aircraft list isn't being updated. The decoder there may have stopped.");
                        }
                        else
                        {
                        int n = Adsb.Json(text, band, "json:" + f.Id, late < 2.5 ? 0 : late);
                        f.Count = n; f.LastOk = DateTime.UtcNow;
                        if (f.State != "connected") Log.Write("ADS-B: reading " + f.Url);
                        St(f, "connected", f.Url);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!Alive(g)) break;
                        fails++;
                        var we = ex as WebException; var hr = we != null ? we.Response as HttpWebResponse : null;
                        string msg = hr != null ? "the receiver answered " + (int)hr.StatusCode + " " + hr.StatusDescription + " (check the address)" : we != null && we.Status == WebExceptionStatus.Timeout ? "no answer from " + f.Url : ex.Message;
                        if (fails == 1 || fails % 30 == 0) Log.Write("ADS-B: " + f.Url + ": " + msg);
                        St(f, "error", msg);
                    }
                    int wait = fails == 0 ? 1000 : Math.Min(1000 * fails, 15000);
                    int spent = (int)(Mono.Utc - t0).TotalMilliseconds;
                    for (int i = 0; i < Math.Max(wait - spent, 100) / 100 && Alive(g); i++) Thread.Sleep(100);
                }
            }
            public static bool IsLocal(string host)
            {
                IPAddress ip;
                if (host == "localhost" || host.EndsWith(".local") || host.EndsWith(".lan") || !host.Contains(".")) return true;
                if (!IPAddress.TryParse(host, out ip)) return false;
                var b = ip.GetAddressBytes();
                return IPAddress.IsLoopback(ip) || b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
            }
            // Find an extra aircraft source on a host: the usual aircraft.json places (978 first), then dump978-fa's JSON port.
            // skip: addresses already in use (the main source and other rows), so the same list isn't added twice.
            public static Dictionary<string, object> Probe(string host, string skip, string main)
            {
                host = (host ?? "").Trim();
                var m = System.Text.RegularExpressions.Regex.Match(host, @"^(?:[a-z]+://)?([^/:\s]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var res = new Dictionary<string, object> { { "host", m.Success ? m.Groups[1].Value : "" } };
                if (!m.Success) { res["found"] = null; return res; }
                string h = m.Groups[1].Value;
                var skipSet = new HashSet<string>((skip ?? "").Split('\n').Select(x => x.Trim().TrimEnd('/').ToLowerInvariant()).Where(x => x.Length > 0));
                var paths = new[] { "/skyaware978/data/aircraft.json", "/dump978-fa/data/aircraft.json", "/978/data/aircraft.json", "/tar1090/data/aircraft.json", "/skyaware/data/aircraft.json", "/dump1090-fa/data/aircraft.json", "/data/aircraft.json" };
                var urls = new List<string>();
                foreach (var pth in paths) urls.Add("http://" + h + pth);
                foreach (var pth in new[] { "/data/aircraft.json" }) { urls.Add("http://" + h + ":8978" + pth); urls.Add("http://" + h + ":8080" + pth); }
                var tried = new List<object>(); string other = null;
                bool sameAsMain = string.Equals(h, (main ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
                foreach (var u in urls)
                {
                    if (skipSet.Contains(u.ToLowerInvariant())) continue;
                    try
                    {
                        var rq = (HttpWebRequest)WebRequest.Create(u); rq.Timeout = 2500; rq.ReadWriteTimeout = 2500; rq.UserAgent = "CommsUnit";
                        if (IsLocal(h)) rq.Proxy = null;
                        string text; using (var rs = (HttpWebResponse)rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) text = rd.ReadToEnd();
                        var root = Program.Json.DeserializeObject(text) as Dictionary<string, object>;
                        if (root == null || !root.ContainsKey("aircraft")) { tried.Add(u + ": not an aircraft list"); continue; }
                        object al; bool uat = u.Contains("978") || (root.TryGetValue("aircraft", out al) && al is object[] && ((object[])al).OfType<Dictionary<string, object>>().Any(x => { object t; return x.TryGetValue("type", out t) && "uat".Equals(t); }));
                        if (uat) { res["found"] = new Dictionary<string, object> { { "type", "json" }, { "url", u }, { "uat", true } }; res["tried"] = tried; return res; }
                        if (other == null) other = u;   // a 1090 list: used only if there's no 978 one and it isn't the main receiver's
                    }
                    catch (WebException ex) { var hr = ex.Response as HttpWebResponse; tried.Add(u + ": " + (hr != null ? ((int)hr.StatusCode).ToString() : ex.Status.ToString())); if (ex.Status == WebExceptionStatus.ConnectFailure && u == urls[0]) break; }
                    catch (Exception ex) { tried.Add(u + ": " + ex.Message); }
                }
                // dump978-fa's own JSON port
                if (!skipSet.Contains((h + ":30979").ToLowerInvariant()))
                {
                    try
                    {
                        using (var c = new TcpClient())
                        {
                            var ar = c.BeginConnect(h, 30979, null, null);
                            if (ar.AsyncWaitHandle.WaitOne(2500)) { c.EndConnect(ar); res["found"] = new Dictionary<string, object> { { "type", "uat978" }, { "host", h }, { "port", 30979 }, { "uat", true } }; res["tried"] = tried; return res; }
                        }
                    }
                    catch (Exception qx) { Noticed.Note(qx); }
                    tried.Add(h + ":30979: nothing listening");
                }
                res["found"] = other != null && !sameAsMain ? new Dictionary<string, object> { { "type", "json" }, { "url", other }, { "uat", false } } : null;
                res["tried"] = tried; return res;
            }
            // dump978-fa's decoded JSON (one aircraft report per line, usually port 30979): no skyaware978 needed.
            // Reports are gathered into an aircraft.json-style list and read once a second, like the other sources.
            public static string Uat978ToJson(IEnumerable<string> lines, Dictionary<string, Dictionary<string, object>> keep, DateTime now)
            {
                foreach (var line in lines)
                {
                    var d = Program.Json.DeserializeObject(line) as Dictionary<string, object>; if (d == null) continue;
                    object av; if (!d.TryGetValue("address", out av) || av == null) continue;
                    string hex = av.ToString().Trim().ToLowerInvariant(); if (hex.Length != 6) continue;
                    object qv; string q = d.TryGetValue("address_qualifier", out qv) && qv != null ? qv.ToString() : "";
                    if (q != "" && q != "adsb_icao" && q != "tisb_icao" && q != "adsr_icao" && q != "adsb_icao_nt") continue;   // self-assigned addresses change every flight
                    Dictionary<string, object> a; if (!keep.TryGetValue(hex, out a)) keep[hex] = a = new Dictionary<string, object> { { "hex", hex } };
                    a["type"] = q.StartsWith("tisb") ? "tisb_icao" : q.StartsWith("adsr") ? "adsr_icao" : "uat";
                    a["_t"] = now;
                    object pv; var pos = d.TryGetValue("position", out pv) ? pv as Dictionary<string, object> : null;
                    if (pos != null && pos.ContainsKey("lat") && pos.ContainsKey("lon")) { a["lat"] = pos["lat"]; a["lon"] = pos["lon"]; a["_p"] = now; }
                    Action<string, string> cp = (from, to) => { object v; if (d.TryGetValue(from, out v) && v != null) a[to] = v; };
                    cp("pressure_altitude", "alt_baro"); cp("geometric_altitude", "alt_geom"); cp("ground_speed", "gs");
                    cp("true_track", "track"); cp("vertical_velocity_barometric", "baro_rate"); cp("vertical_velocity_geometric", "geom_rate");
                    cp("callsign", "flight"); cp("emergency", "emergency");
                    object ev; if (d.TryGetValue("emitter_category", out ev) && ev != null) a["category"] = ev;
                    object fp; if (d.TryGetValue("flightplan_id", out fp) && fp != null && System.Text.RegularExpressions.Regex.IsMatch(fp.ToString(), @"^[0-7]{4}$")) a["squawk"] = fp.ToString();
                    object ag; if (d.TryGetValue("airground_state", out ag) && ag != null && ag.ToString() == "ground") a["alt_baro"] = "ground";
                }
                var list = new List<object>();
                foreach (var k in keep.Keys.ToList())
                {
                    var a = keep[k]; double age = (now - (DateTime)a["_t"]).TotalSeconds;
                    if (age > 300) { keep.Remove(k); continue; }
                    var o = new Dictionary<string, object>();
                    foreach (var kv in a) if (!kv.Key.StartsWith("_") && (kv.Key != "lat" && kv.Key != "lon" || (now - (DateTime)a["_p"]).TotalSeconds < 60)) o[kv.Key] = kv.Value;
                    o["seen"] = Math.Round(age, 1);
                    if (a.ContainsKey("_p")) o["seen_pos"] = Math.Round((now - (DateTime)a["_p"]).TotalSeconds, 1);
                    list.Add(o);
                }
                return Program.Json.Serialize(new Dictionary<string, object> { { "now", (now - new DateTime(1970, 1, 1)).TotalSeconds }, { "aircraft", list } });
            }
            static void UatLoop(Feed f, int g)
            {
                int wait = 3;
                while (Alive(g))
                {
                    TcpClient c = null;
                    try
                    {
                        St(f, "connecting", f.Host + ":" + f.Port);
                        c = new TcpClient();
                        var ar = c.BeginConnect(f.Host, f.Port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new Exception("no answer from " + f.Host + ":" + f.Port);
                        c.EndConnect(ar); c.ReceiveTimeout = 0; Net.KeepAlive(c);
                        var rd = new StreamReader(c.GetStream(), Encoding.ASCII);
                        St(f, "connected", f.Host + ":" + f.Port); Log.Write("ADS-B: connected to dump978-fa JSON at " + f.Host + ":" + f.Port);
                        wait = 3; var keep = new Dictionary<string, Dictionary<string, object>>(); var batch = new List<string>(); bool any = false;
                        // Once a second, whatever arrived is added to the map (also when nothing did, so old aircraft age out).
                        using (var flush = new Timer(_ => {
                            string text; lock (batch) { text = Uat978ToJson(batch, keep, DateTime.UtcNow); batch.Clear(); }
                            try { if (Alive(g)) f.Count = Adsb.Json(text, 1, "uat978:" + f.Id); } catch (Exception qx) { Noticed.Note(qx); }
                        }, null, 1000, 1000))
                        {
                            string line;
                            while (Alive(g) && (line = rd.ReadLine()) != null)
                            {
                                line = line.Trim();
                                if (line.StartsWith("{")) { lock (batch) batch.Add(line); Messages++; f.LastOk = DateTime.UtcNow; any = true; }
                                else if (!any && line.Length > 0 && (line[0] == '-' || line[0] == '+'))
                                    throw new Exception("that port sends raw UAT messages, not JSON: dump978-fa's JSON port is usually 30979");
                            }
                        }
                        if (Alive(g)) throw new Exception("the feeder closed the connection");
                    }
                    catch (Exception ex)
                    {
                        if (Alive(g)) { string msg = ex is SocketException ? "nothing is listening on " + f.Host + ":" + f.Port : ex.Message; St(f, "error", msg); Log.Write("ADS-B: " + msg); }
                    }
                    finally { try { if (c != null) c.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
                    for (int i = 0; i < wait * 10 && Alive(g); i++) Thread.Sleep(100);
                    wait = Math.Min(wait * 2, 60);
                }
            }
            static void TcpLoop(Feed f, int g)
            {
                int wait = 3, band = f.Uat ? 1 : 0;
                while (Alive(g))
                {
                    TcpClient c = null;
                    try
                    {
                        St(f, "connecting", f.Host + ":" + f.Port);
                        c = new TcpClient();
                        var ar = c.BeginConnect(f.Host, f.Port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new Exception("no answer from " + f.Host + ":" + f.Port);
                        c.EndConnect(ar); c.ReceiveTimeout = 120000; Net.KeepAlive(c);
                        var rd = new StreamReader(c.GetStream(), Encoding.ASCII);
                        St(f, "connected", f.Host + ":" + f.Port); Log.Write("ADS-B: connected to " + f.Host + ":" + f.Port + " (" + f.Type + ")");
                        wait = 3; string line; var tick = Mono.Utc; var seen = new HashSet<string>();
                        while (Alive(g) && (line = rd.ReadLine()) != null)
                        {
                            Messages++;
                            try { if (f.Type == "raw") Raw(line, band); else Sbs(line, band); } catch (Exception qx) { Noticed.Note(qx); }
                            f.LastOk = DateTime.UtcNow;
                            if (f.Type == "sbs") { var p = line.Split(','); if (p.Length > 4) seen.Add(p[4]); }
                            if ((Mono.Utc - tick).TotalSeconds >= 5) { f.Count = seen.Count; seen.Clear(); tick = Mono.Utc; }
                        }
                        if (Alive(g)) throw new Exception("the feeder closed the connection");
                    }
                    catch (Exception ex)
                    {
                        if (Alive(g)) { string msg = ex is SocketException ? "nothing is listening on " + f.Host + ":" + f.Port : ex.Message; St(f, "error", msg); Log.Write("ADS-B: " + msg); }
                    }
                    finally { try { if (c != null) c.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
                    for (int i = 0; i < wait * 10 && Alive(g); i++) Thread.Sleep(100);
                    wait = Math.Min(wait * 2, 60);
                }
            }
        }

        // What kind of aircraft: heli, small, large, glider, balloon, or "" if unknown.
        // Its own ADS-B category first, then the FAA registry, then the model name.
        // Aircraft on the map now whose type isn't known.
        public static List<string> Untyped() { lock (gate) return planes.Values.Where(a => a.Hex.Length == 6 && !double.IsNaN(a.Lat) && TypeOf(a) == null).Select(a => a.Hex).ToList(); }
        // The aircraft's type: the feed's own type code first, then what's saved from Sky Harbor or the online lookup.
        public static string[] TypeOf(Aircraft a)
        {
            if (!string.IsNullOrEmpty(a.TypeCode)) return new[] { a.TypeCode, a.TypeDesc ?? "" };
            var t = AcTypes.Get(a.Hex); return t;
        }
        // Which silhouette: narrow, wide, quad, rj, bizjet, tprop, c130, twin, small, smalllo, fighter,
        // heli, h65, h60, h47, v22, drone, glider, balloon; or "" to fall back to the general kind.
        // icao: the type's ICAO description (land, sea, amphibian or helicopter; engines; piston, turboprop, electric or jet), for types not listed here.
        public static string FamilyOf(string code, string desc, string call, string kind, string icao = "")
        {
            code = (code ?? "").ToUpperInvariant(); string c = (call ?? "").ToUpperInvariant();
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^C65\d\d$")) return "h65";     // Coast Guard MH-65 Dolphins are 65xx
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^C60\d\d$")) return "h60";     // and MH-60 Jayhawks 60xx
            if (code.Length > 0) { string f; if (Families.TryGetValue(code, out f)) return f; }
            if (code == "GLID") return "glider"; if (code == "BALL" || code == "SHIP") return "balloon";
            var dd = (desc ?? "").ToUpperInvariant();
            if (code.Length > 0)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(A3[0-5]\d|A35K|B7[6-8]\d|B77[LW]|B78X|A33[0-9]|MD11|DC10|L101)$")) return "wide";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(A31[89]|A32\d|A[12][019]N|B73\d|B3[789]M|B3XM|B7[12]\d|B75\d|E1[79]\d|E2[79]\d|E75[LS]|BCS[13]|A220)$")) return "narrow";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(B74\d|B74[SR]|A38\d|A34\d)$")) return "quad";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(CRJ\d|CRJX|E1[34]5|E135|E145|E35L|DC9\d?|MD8\d|MD9\d|F70|F100)$")) return "rj";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(C5\d\d|C5\dM|C[2-7]\dX|C25[ABCM]|C6[58]\d|C68A|C7[05]\d|CL[36]\d|GL[FX]\d|GLEX|GL[57]T|LJ\d\d|FA\d\w|F2TH|F900|E5[05]P|HDJT|PC24|SF50|G[12][58]0|BE40|H25[AB]|PRM1|EA50|C510)$")) return "bizjet";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^H\d\d|^(R22|R44|R66|B0[56]|B[24][0-9]{2}|EC\d\d|AS\d\d|A1[0-9]{2}|S76|S92|MD[56]\d|H500|BK17|EXPL|AW\d+)$")) return "heli";
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^(F1[4-8]|F18[SH]?|F22|F35|EA18|F5|T38|A10|EUFI|RFAL|TOR|F16|F15)$")) return "fighter";
            }
            if (dd.Contains("HELICOPTER")) return "heli";
            if (kind == "heli") return "heli"; if (kind == "glider") return "glider"; if (kind == "balloon") return "balloon";
            if (icao.Length == 3)
            {
                char body = icao[0], engines = icao[1], engine = icao[2];
                if (body == 'H') return "heli";
                if ((body == 'L' || body == 'S' || body == 'A') && engine != 'J')
                {
                    if (engines == '1') return "small";
                    if (engines == '2') return engine == 'T' ? "tprop" : "twin";
                }
            }
            return "";
        }
        // Helicopters with a shrouded tail rotor (fenestron) get the slim Dolphin body: AS365/MH-65, EC120, EC130,
        // EC135, EC145 T2/H145, EC155, H160. Matched on the type code, or on the FAA model name when offline.
        static readonly HashSet<string> Fenestron = new HashSet<string> { "AS65", "EC20", "EC30", "EC35", "EC45", "EC55", "H160" };
        public static string HeliRefine(string fam, string code, string model)
        {
            if (fam != "heli") return fam;
            code = (code ?? "").ToUpperInvariant(); var m = (model ?? "").ToUpperInvariant();
            if (Fenestron.Contains(code)) return "h65";
            if (code.Length == 0 && System.Text.RegularExpressions.Regex.IsMatch(m, @"AS[ -]?365|EC[ -]?1[235]0|EC[ -]?155|EC[ -]?135|H160|BK[ -]?117 D-[23]|\bH1[23]5\b")) return "h65";
            return fam;
        }
        // Main rotor blades for each type. Built in, so it works offline. Where a type code covers versions with
        // different counts (MD 500, EC145), the lowest count is used. 0 = unknown, draw the default.
        static readonly Dictionary<string, int> Blades = new Dictionary<string, int>
        {
            { "R22", 2 }, { "R44", 2 }, { "R66", 2 }, { "B06", 2 }, { "B06T", 2 }, { "B505", 2 }, { "B204", 2 }, { "B205", 2 }, { "UH1", 2 }, { "B212", 2 }, { "B214", 2 }, { "B222", 2 }, { "B230", 2 }, { "AH1", 2 }, { "B47G", 2 }, { "H12", 2 },
            { "AS50", 3 }, { "AS55", 3 }, { "EC30", 3 }, { "EC20", 3 }, { "H269", 3 }, { "S300", 3 }, { "EN28", 3 }, { "EN48", 3 }, { "G2CA", 3 }, { "H47", 3 }, { "V22", 3 }, { "AS15", 3 }, { "ALO3", 3 }, { "ALO2", 3 },
            { "B407", 4 }, { "B412", 4 }, { "B427", 4 }, { "B429", 4 }, { "B430", 4 }, { "EC35", 4 }, { "EC45", 4 }, { "BK17", 4 }, { "AS65", 4 }, { "AS32", 4 }, { "S76", 4 }, { "S92", 4 }, { "H60", 4 }, { "S70", 4 }, { "A109", 4 }, { "A119", 4 }, { "B105", 4 }, { "NH90", 4 }, { "H64", 4 }, { "A129", 4 }, { "H500", 4 }, { "S61", 5 }, { "S58", 4 }, { "H1Z", 4 },
            { "A139", 5 }, { "A169", 5 }, { "A189", 5 }, { "EC55", 5 }, { "H160", 5 }, { "EC75", 5 }, { "EC25", 5 }, { "MD52", 5 }, { "MD53", 5 }, { "EXPL", 5 }, { "MD90", 5 }, { "B525", 5 }, { "MI8", 5 }, { "MI17", 5 }, { "EH10", 5 }, { "A149", 5 },
            { "MD60", 6 }, { "H53", 6 }, { "S64", 6 }, { "H53S", 7 }, { "MI26", 8 }
        };
        // Same idea from the FAA model name ("MFR MODEL"), for US aircraft whose type code isn't known.
        static readonly System.Text.RegularExpressions.Regex[] BladeNames = {
            new System.Text.RegularExpressions.Regex(@"MD ?600|\b600N\b|S-?64"),                                           // 6
            new System.Text.RegularExpressions.Regex(@"AW ?1[3-8]9|AB ?139|EC ?155|EC ?175|EC ?225|H160|H175|H225|MD ?90[02]|369[EF]|500E|520N|530F|BELL 525|MI-?(8|17)"), // 5
            new System.Text.RegularExpressions.Regex(@"BELL 4(07|12|27|29|30)|\b4(07|12|27|29|30)\b|EC ?135|H135|EC ?145|H145|BK ?117|AS ?365|AS ?332|S-?76|S-?92|S-?70|UH-?60|MH-?60|HH-?60|A ?109|AW ?109|A ?119|AW ?119|BO-?105|369|500[CD]?\b"), // 4
            new System.Text.RegularExpressions.Regex(@"AS ?350|AS ?355|EC ?1[23]0|H125|H130|\b269|SCHWEIZER|ENSTROM|CABRI|CH-?47|V-?22"), // 3
            new System.Text.RegularExpressions.Regex(@"ROBINSON|\bR(22|44|66)\b|BELL 20[56]|\b20[56]B|BELL 505|BELL 21[24]|UH-?1|BELL 2(22|30)|\b47G")   // 2
        };
        static readonly int[] BladeNameCounts = { 6, 5, 4, 3, 2 };
        public static int BladesOf(string fam, string code, string model, string call)
        {
            if (fam != "heli" && fam != "h65" && fam != "h60" && fam != "h47") return 0;
            if (fam == "h47") return 3;
            code = (code ?? "").ToUpperInvariant(); int n;
            if (code.Length > 0 && Blades.TryGetValue(code, out n)) return n;
            var c = (call ?? "").ToUpperInvariant();
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^C6[05]\d\d$")) return 4;   // Coast Guard MH-65 / MH-60
            var m = (model ?? "").ToUpperInvariant();
            if (m.Length > 0) for (int i = 0; i < BladeNames.Length; i++) if (BladeNames[i].IsMatch(m)) return BladeNameCounts[i];
            if (fam == "h65" || fam == "h60") return 4;
            return 0;
        }
        // Common types by family (codes not covered by the patterns above, and local regulars).
        static readonly Dictionary<string, string> Families = new Dictionary<string, string>
        {
            { "AS65", "h65" }, { "EC55", "h65" }, { "H60", "h60" }, { "S70", "h60" }, { "H47", "h47" }, { "V22", "v22" },
            { "C130", "c130" }, { "C30J", "c130" }, { "L100", "c130" }, { "P3", "c130" }, { "E2", "c130" },
            { "C27J", "tprop" }, { "DH8A", "tprop" }, { "DH8B", "tprop" }, { "DH8C", "tprop" }, { "DH8D", "tprop" }, { "AT43", "tprop" }, { "AT45", "tprop" }, { "AT72", "tprop" }, { "AT75", "tprop" }, { "AT76", "tprop" }, { "DHC6", "tprop" }, { "SW4", "tprop" }, { "JS41", "tprop" }, { "SF34", "tprop" }, { "D328", "tprop" }, { "B190", "tprop" }, { "C212", "tprop" }, { "CN35", "tprop" }, { "C295", "tprop" },
            { "BE20", "twin" }, { "BE9L", "twin" }, { "BE30", "twin" }, { "B350", "twin" }, { "BE10", "twin" }, { "BE55", "twin" }, { "BE58", "twin" }, { "BE95", "twin" }, { "PA34", "twin" }, { "PA31", "twin" }, { "PA44", "twin" }, { "PA23", "twin" }, { "PA27", "twin" }, { "C310", "twin" }, { "C340", "twin" }, { "C414", "twin" }, { "C421", "twin" }, { "DA42", "twin" }, { "DA62", "twin" }, { "AC50", "twin" }, { "AC90", "twin" }, { "MU2", "twin" }, { "P68", "twin" }, { "PAY2", "twin" }, { "PAY3", "twin" },
            { "C150", "small" }, { "C152", "small" }, { "C170", "small" }, { "C172", "small" }, { "C177", "small" }, { "C180", "small" }, { "C182", "small" }, { "C185", "small" }, { "C206", "small" }, { "C207", "small" }, { "C210", "small" }, { "C208", "small" }, { "PC6", "small" }, { "DHC2", "small" }, { "DHC3", "small" }, { "AN2", "small" }, { "CH7A", "small" }, { "CH7B", "small" }, { "BL8", "small" }, { "KODI", "small" }, { "GA8", "small" },
            { "P28A", "smalllo" }, { "P28B", "smalllo" }, { "P28R", "smalllo" }, { "P28T", "smalllo" }, { "P32R", "smalllo" }, { "PA32", "smalllo" }, { "P46T", "smalllo" }, { "PA46", "smalllo" }, { "SR20", "smalllo" }, { "SR22", "smalllo" }, { "S22T", "smalllo" }, { "BE33", "smalllo" }, { "BE35", "smalllo" }, { "BE36", "smalllo" }, { "M20P", "smalllo" }, { "M20T", "smalllo" }, { "DA40", "smalllo" }, { "TBM7", "smalllo" }, { "TBM8", "smalllo" }, { "TBM9", "smalllo" }, { "PC12", "pc12" }, { "COL4", "smalllo" }, { "RV7", "smalllo" }, { "RV8", "smalllo" }, { "RV10", "smalllo" }, { "AA5", "smalllo" }, { "T6", "smalllo" }, { "TEX2", "smalllo" },
            { "P8", "narrow" }, { "K35R", "quad" }, { "K35E", "quad" }, { "E3TF", "quad" }, { "E3CF", "quad" }, { "C17", "quad" }, { "C5M", "quad" }, { "E6", "quad" }, { "KC46", "wide" }, { "K46", "wide" }, { "C40", "narrow" }, { "C32", "narrow" }, { "C2", "c130" },
            { "Q4", "drone" }, { "Q9", "drone" }, { "MQ9", "drone" }, { "RQ4", "drone" }, { "UAV", "drone" }
        };
        public static string KindFromFamily(string fam, string kind)
        {
            switch (fam)
            {
                case "heli": case "h65": case "h60": case "h47": case "v22": return "heli";
                case "small": case "smalllo": case "pc12": case "twin": return "small";
                case "glider": return "glider"; case "balloon": return "balloon";
                case "": return kind;
                default: return "large";
            }
        }
        public static string KindOf(string cat, string[] reg, string call)
        {
            cat = cat ?? ""; string rk = reg != null && reg.Length > 4 ? reg[4] : "";
            if (cat == "A7") return "heli";
            if (cat == "B1") return "glider";
            if (cat == "B2") return "balloon";
            if (rk == "heli" || rk == "glider" || rk == "balloon") return rk;
            if (cat == "A1" || cat == "B4" || cat == "B6") return "small";
            if (cat.Length == 2 && cat[0] == 'A' && cat[1] >= '2' && cat[1] <= '6') return "large";
            if (rk == "small" || rk == "large") return rk;
            string m = reg != null ? (reg[2] ?? "").ToUpperInvariant() : "", c = (call ?? "").ToUpperInvariant();
            if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^C6[05]\d\d$")) return "heli";   // Coast Guard MH-60 / MH-65
            if (System.Text.RegularExpressions.Regex.IsMatch(m, @"HELI|ROBINSON|\bR[2-6][246]\b|EC1[2-4]|EC135|EC145|AS3[35]|AS-3[35]|BELL|\bS-?76|\bS-?70|AW1[0-9]|A109|A119|MD ?[59]00|MD369|BK ?117|\bH1[2-6]5|UH-?60|MH-?6|HH-?6|SCHWEIZER|ENSTROM")) return "heli";
            return "";
        }
        public class Snap { public string Kind; public string Hex, Call, N, Model, Role, Owner, OwnerType; public double Lat, Lon, Age; public int Alt, Spd, Trk; public bool Ship, Sail; }
        public static List<Snap> All()
        {
            var r = new List<Snap>();
            lock (gate)
                foreach (var a in planes.Values)
                {
                    if (double.IsNaN(a.Lat)) continue;
                    var reg = a.Hex.Length == 6 ? AcRegistry.Find(a.Hex) : null;
                    var ty = TypeOf(a); string k0 = KindOf(a.Cat, reg, a.Call);
                    r.Add(new Snap { Kind = KindFromFamily(FamilyOf(ty != null ? ty[0] : "", ty != null ? ty[1] : "", a.Call, k0, ty != null && ty.Length > 2 ? ty[2] : ""), k0), Hex = a.Hex, Call = a.Call, N = reg != null ? reg[0] : a.Hex.Length == 6 ? AcRegistry.NNumber(a.Hex) : null, Model = reg != null ? reg[2] : null, Role = a.Role, Owner = reg != null ? reg[1] : null, OwnerType = reg != null ? reg[3] : null,
                        Lat = a.Lat, Lon = a.Lon, Age = (DateTime.UtcNow - a.PosTime).TotalSeconds, Alt = a.Alt, Spd = a.Speed, Trk = a.Track });
                }
            return r;
        }

        // Every 2 seconds, send the aircraft that changed and forget ones not heard for a minute.
        static void Publish()
        {
            var list = new List<object>(); var gone = new List<object>();
            lock (gate)
            {
                ClockBack(DateTime.UtcNow);
                foreach (var a in planes.Values.ToList())
                {
                    if ((DateTime.UtcNow - a.Seen).TotalSeconds > 60) { AcEmerg.End(a, true); planes.Remove(a.Hex); gone.Add(a.Hex); continue; }
                    AcEmerg.Tick(a);
                    // 3.57.0: one that is still heard but hasn't changed (parked, for example) is sent every 5 seconds, so its last-heard time is right
                    if ((!a.Dirty && (a.Seen - a.SentSeen).TotalSeconds < 5) || double.IsNaN(a.Lat)) continue;
                    a.Dirty = false; a.SentSeen = a.Seen;
                    bool icao = a.Hex.Length == 6;   // "~ABC123" = a non-ICAO (TIS-B) address: no registry entry
                    var reg = icao ? AcRegistry.Find(a.Hex) : null;
                    string n = reg != null ? reg[0] : icao ? AcRegistry.NNumber(a.Hex) : null;
                    if (a.RoleCall != a.Call || a.RoleReg != (reg != null)) { a.Role = AcRegistry.Role(a.Hex, n, reg != null ? reg[1] : null, a.Call, reg != null ? reg[3] : null); a.RoleWhy = a.Role == "" ? "" : AcRegistry.Why(a.Hex, n, reg != null ? reg[1] : null, a.Call, a.Role); a.RoleCall = a.Call; a.RoleReg = reg != null; }
                    var ty = TypeOf(a); if ((ty == null || ty[1] == "") && icao && string.IsNullOrEmpty(a.TypeCode)) AcTypes.Want(a.Hex);
                    string k0 = KindOf(a.Cat, reg, a.Call), fam = FamilyOf(ty != null ? ty[0] : "", ty != null ? ty[1] : "", a.Call, k0, ty != null && ty.Length > 2 ? ty[2] : "");
                    string mdl = reg != null ? reg[2] : null; fam = HeliRefine(fam, ty != null ? ty[0] : "", mdl); int blades = BladesOf(fam, ty != null ? ty[0] : "", mdl, a.Call);
                    History.Sample("ac:" + a.Hex, Jobs.Now(), 15000, new Dictionary<string, object> { { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) }, { "alt", a.Alt == int.MinValue ? (object)null : a.Alt }, { "spd", a.Speed < 0 ? (object)null : a.Speed }, { "trk", a.Track < 0 ? (object)null : a.Track }, { "call", a.Call }, { "n", n } });
                    list.Add(a.Ev = new Dictionary<string, object> { { "hex", a.Hex }, { "last", Jobs.Epoch(a.Seen) }, { "call", a.Call }, { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) },
                        { "n", n }, { "owner", reg != null ? reg[1] : null }, { "model", reg != null ? reg[2] : null }, { "role", a.Role }, { "why", a.RoleWhy },
                        { "alt", a.Alt == int.MinValue ? (object)null : a.Alt }, { "spd", a.Speed < 0 ? (object)null : a.Speed }, { "trk", a.Track < 0 ? (object)null : a.Track },
                        { "bands", Bands(a) }, { "rb", a.Rebroadcast }, { "sq", a.Squawk }, { "em", a.Emerg }, { "kind", KindFromFamily(fam, k0) }, { "fam", fam }, { "bl", blades },
                        { "vr", a.VRate != int.MinValue && (DateTime.UtcNow - a.VRateTime).TotalSeconds < 30 ? (object)a.VRate : null },
                        { "gnd", a.Ground >= 0 && (DateTime.UtcNow - a.GroundTime).TotalSeconds < 30 ? (object)(a.Ground == 1) : null }, { "t", ty != null ? ty[0] : "" }, { "tdesc", ty != null ? ty[1] : "" }, { "cat", a.Cat } });
                }
            }
            if (list.Count > 0 || gone.Count > 0)
                Events.Publish(new Dictionary<string, object> { { "type", "adsb" }, { "planes", list }, { "gone", gone }, { "ts", Jobs.Now() } }, true);
            if (Feeds.Any() && On) Feeds.Changed();   // refresh the per-source counts on the Configuration page
        }
        static List<object> Bands(Aircraft a)
        {
            var r = new List<object>(); var now = DateTime.UtcNow;
            if ((now - a.BandTime[0]).TotalSeconds < 60) r.Add("1090");
            if ((now - a.BandTime[1]).TotalSeconds < 60) r.Add("uat");
            return r;
        }

        // For testing the decoder: one frame per line in a file.
        public static List<Dictionary<string, object>> DecodeFile(string path, string mode)
        {
            if (mode == "json") Json(File.ReadAllText(path), 1);
            else foreach (var l in File.ReadAllLines(path)) { if (mode == "raw") Raw(l); else Sbs(l); Thread.Sleep(5); }
            lock (gate) return planes.Values.Select(a => new Dictionary<string, object> { { "hex", a.Hex }, { "call", a.Call }, { "lat", Math.Round(a.Lat, 5) }, { "lon", Math.Round(a.Lon, 5) }, { "alt", a.Alt }, { "spd", a.Speed }, { "trk", a.Track }, { "sq", a.Squawk }, { "em", a.Emerg }, { "cat", a.Cat }, { "kind", KindOf(a.Cat, a.Hex.Length == 6 ? AcRegistry.Find(a.Hex) : null, a.Call) } }).ToList();
        }
    }
}
