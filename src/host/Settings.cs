// CommsUnit. Settings, backups and the event stream to the page.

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
    // 3.46.0: Go Mobile and secure backups. One password-protected file with everything needed to bring a station back
    // quickly on this or another PC: CommsUnit's settings, direwolf.conf, Winlink mail and folders, objects, drawings and
    // logs, the Winlink password, and the VARA FM and VARA HF registration lines. The password is the only way in: it is
    // never stored in the file, and a forgotten password means the file can't be opened (by anyone, including us).
    // Format: "CUSEC1" + 4-byte iterations + 16-byte salt + 16-byte IV + AES-256-CBC(gzip(JSON)) + HMAC-SHA256 over all
    // before it. Keys come from PBKDF2 (HMAC-SHA1, as .NET 4 offers it) with 200,000 rounds: 32 bytes for AES, 32 for the HMAC.
    static class SecurePack
    {
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("CUSEC1");
        const int Rounds = 200000;
        public const string PassKey = "bkPassEnc";   // the remembered backup password (Windows data protection, this PC only)
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CommsUnit-backup-password");
        // Files and folders that aren't worth carrying: rebuilt, downloaded again, or this PC's own.
        static readonly string[] Skip = { "backups", "tiles", "WebView", "SaverView", "vara", "vara-aprs", "ardop", "updates", "sdr", "recordings", "reference", "wlforms", "history", "weather", "incoming", "shares" /* locked to this PC, so useless in a copy; Go Mobile takes it on its own */, "addresses", "logs", "winlink\\pat", "winlink/pat", "winlink\\ardopcf", "winlink/ardopcf",
            "settings.json", "settings.json.bak", "settings.json.damaged", "aprsis-cache.txt", "radio-cache.txt", "faa-registry.tsv", "faa-registry.zip", "aircraft-types.tsv", "airports.json", "lightlist.json", "ships-known.tsv",
            "instance.txt", "restart.json", "service-removed.flag" };
        const long MaxFile = 25L * 1024 * 1024;
        public static readonly string[] VaraKeys = { "Registration Code", "Callsign Licence 0", "Callsign Licence 1", "Callsign Licence 2", "Callsign Licence 3" };

        public static void CheckPassword(string pw) { if ((pw ?? "").Length < 8) throw new Exception("Use a password of at least 8 characters."); }

        // ---- the remembered password for the daily copies
        public static bool HasRemembered { get { return !string.IsNullOrEmpty(Settings.Get(PassKey)); } }
        public static void Remember(string pw)
        {
            if (string.IsNullOrEmpty(pw)) { Settings.Set(PassKey, null); Log.Write("Backups: password forgotten on this computer; daily copies are settings only again"); return; }
            CheckPassword(pw);
            Settings.Set(PassKey, Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(pw), Entropy, System.Security.Cryptography.DataProtectionScope.LocalMachine)));
            Log.Write("Backups: password saved on this computer; daily copies now include passwords and keys");
        }
        public static string Remembered()
        {
            var e = Settings.Get(PassKey); if (string.IsNullOrEmpty(e)) return null;
            try { return Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(e), Entropy, System.Security.Cryptography.DataProtectionScope.LocalMachine)); }
            catch { return null; }
        }

        // ---- what goes in
        public static Dictionary<string, object> Collect(string kind, Dictionary<string, object> ui)
        {
            var d = Backup.Make(); d["kind"] = kind; d["computer"] = Environment.MachineName;
            try { ((Dictionary<string, object>)d["settings"]).Remove(PassKey); } catch (Exception qx) { Noticed.Note(qx); }
            if (ui != null) d["ui"] = ui;
            var sec = new Dictionary<string, object>();
            try { var wl = Winlink.StoredPassword(); if (!string.IsNullOrEmpty(wl)) sec["winlinkPassword"] = wl; } catch (Exception qx) { Noticed.Note(qx); }
            var vara = new Dictionary<string, object>();
            foreach (var k in new[] { "fm", "hf" })
            {
                try
                {
                    var exe = Connections.FindVara(k); if (exe == null) continue;
                    var ini = Path.Combine(Path.GetDirectoryName(exe), k == "hf" ? "VARA.ini" : "VARAFM.ini"); if (!File.Exists(ini)) continue;
                    var got = new Dictionary<string, object>();
                    foreach (var line in File.ReadAllLines(ini)) { int eq = line.IndexOf('='); if (eq <= 0) continue; var key = line.Substring(0, eq).Trim(); if (VaraKeys.Contains(key, StringComparer.OrdinalIgnoreCase)) got[key] = line.Substring(eq + 1); }
                    if (got.Count > 0) vara[k] = got;
                }
                catch (Exception qx) { Noticed.Note(qx); }
            }
            if (vara.Count > 0) sec["vara"] = vara;
            d["secrets"] = sec;
            var files = new Dictionary<string, object>();
            string root = Program.AppDataDir;
            try
            {
                foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    var rel = f.Substring(root.Length).TrimStart('\\', '/');
                    if (Skipped(rel)) continue;
                    try { var fi = new FileInfo(f); if (fi.Length > MaxFile) continue; files[rel.Replace('\\', '/')] = Convert.ToBase64String(File.ReadAllBytes(f)); } catch (Exception qx) { Noticed.Note(qx); }
                }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            d["files"] = files;
            return d;
        }
        static bool Skipped(string rel)
        {
            var r = rel.Replace('/', '\\');
            if (r.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || r.EndsWith(".old", StringComparison.OrdinalIgnoreCase) || r.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || System.Text.RegularExpressions.Regex.IsMatch(r, @"\.log\.\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) || r.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || r.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return true;
            if (Path.GetFileName(r).StartsWith("direwolf-", StringComparison.OrdinalIgnoreCase) && r.EndsWith(".conf", StringComparison.OrdinalIgnoreCase) && r.IndexOf('\\') < 0) return true;   // run copies, made again
            foreach (var x in Skip) { var y = x.Replace('/', '\\'); if (r.Equals(y, StringComparison.OrdinalIgnoreCase) || r.StartsWith(y + "\\", StringComparison.OrdinalIgnoreCase)) return true; }
            return false;
        }

        // ---- sealing and opening
        static void Keys(string pw, byte[] salt, int rounds, out byte[] enc, out byte[] mac)
        {
            using (var kdf = new System.Security.Cryptography.Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(pw), salt, rounds)) { var k = kdf.GetBytes(64); enc = k.Take(32).ToArray(); mac = k.Skip(32).ToArray(); }
        }
        public static byte[] Seal(Dictionary<string, object> d, string pw)
        {
            CheckPassword(pw);
            byte[] plain; using (var ms = new MemoryStream()) { using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Compress, true)) { var b = Encoding.UTF8.GetBytes(Program.Json.Serialize(d)); gz.Write(b, 0, b.Length); } plain = ms.ToArray(); }
            var salt = new byte[16]; var iv = new byte[16];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) { rng.GetBytes(salt); rng.GetBytes(iv); }
            byte[] ek, mk; Keys(pw, salt, Rounds, out ek, out mk);
            byte[] ct; using (var aes = System.Security.Cryptography.Aes.Create()) { aes.KeySize = 256; aes.Mode = System.Security.Cryptography.CipherMode.CBC; aes.Padding = System.Security.Cryptography.PaddingMode.PKCS7; aes.Key = ek; aes.IV = iv; using (var tr = aes.CreateEncryptor()) ct = tr.TransformFinalBlock(plain, 0, plain.Length); }
            using (var ms = new MemoryStream())
            {
                ms.Write(Magic, 0, Magic.Length); ms.Write(BitConverter.GetBytes(Rounds), 0, 4); ms.Write(salt, 0, 16); ms.Write(iv, 0, 16); ms.Write(ct, 0, ct.Length);
                var body = ms.ToArray(); byte[] tag; using (var h = new System.Security.Cryptography.HMACSHA256(mk)) tag = h.ComputeHash(body);
                ms.Write(tag, 0, tag.Length); return ms.ToArray();
            }
        }
        public static bool IsSealed(byte[] b) { return b != null && b.Length > 6 + 4 + 32 + 32 && b.Take(6).SequenceEqual(Magic); }
        public static Dictionary<string, object> Open(byte[] b, string pw)
        {
            if (!IsSealed(b)) throw new Exception("That isn't a CommsUnit Go Mobile or secure backup file.");
            int rounds = BitConverter.ToInt32(b, 6); if (rounds < 1000 || rounds > 10000000) throw new Exception("That file is damaged.");
            var salt = new byte[16]; var iv = new byte[16]; Array.Copy(b, 10, salt, 0, 16); Array.Copy(b, 26, iv, 0, 16);
            byte[] ek, mk; Keys(pw ?? "", salt, rounds, out ek, out mk);
            byte[] tag; using (var h = new System.Security.Cryptography.HMACSHA256(mk)) tag = h.ComputeHash(b, 0, b.Length - 32);
            int diff = 0; for (int i = 0; i < 32; i++) diff |= tag[i] ^ b[b.Length - 32 + i];
            if (diff != 0) throw new Exception("Wrong password, or the file is damaged.");
            byte[] plain; using (var aes = System.Security.Cryptography.Aes.Create()) { aes.KeySize = 256; aes.Mode = System.Security.Cryptography.CipherMode.CBC; aes.Padding = System.Security.Cryptography.PaddingMode.PKCS7; aes.Key = ek; aes.IV = iv; using (var tr = aes.CreateDecryptor()) plain = tr.TransformFinalBlock(b, 42, b.Length - 42 - 32); }
            using (var gz = new System.IO.Compression.GZipStream(new MemoryStream(plain), System.IO.Compression.CompressionMode.Decompress)) using (var sr = new StreamReader(gz, Encoding.UTF8))
                return Program.Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
        }

        // ---- putting it back
        public static List<string> Restore(Dictionary<string, object> d)
        {
            var notes = new List<string>();
            Backup.Restore(d);   // settings and direwolf.conf; saves the current state first
            object fo; if (d.TryGetValue("files", out fo) && fo is Dictionary<string, object>)
            {
                int n = 0; string root = Path.GetFullPath(Program.AppDataDir);
                foreach (var kv in (Dictionary<string, object>)fo)
                {
                    try
                    {
                        var rel = kv.Key.Replace('/', Path.DirectorySeparatorChar);
                        if (Skipped(rel) || rel.Contains("..")) continue;
                        var to = Path.GetFullPath(Path.Combine(root, rel)); if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(to)); File.WriteAllBytes(to, Convert.FromBase64String(Convert.ToString(kv.Value))); n++;
                    }
                    catch (Exception ex) { Log.Write("Restore: " + kv.Key + ": " + ex.Message); }
                }
                notes.Add(n + " files (mail, objects, drawings and logs)");
            }
            var sec = d.ContainsKey("secrets") ? d["secrets"] as Dictionary<string, object> : null;
            if (sec != null)
            {
                object wl; if (sec.TryGetValue("winlinkPassword", out wl) && wl is string && ((string)wl).Length > 0) { try { Winlink.SetPassword((string)wl); notes.Add("the Winlink password"); } catch (Exception ex) { notes.Add("Winlink password not set: " + ex.Message); } }
                object vo; if (sec.TryGetValue("vara", out vo) && vo is Dictionary<string, object>)
                    foreach (var kv in (Dictionary<string, object>)vo)
                    {
                        string k = kv.Key, label = k == "hf" ? "VARA HF" : "VARA FM"; var keys = kv.Value as Dictionary<string, object>; if (keys == null) continue;
                        var exe = Connections.FindVara(k);
                        if (exe == null) { notes.Add(label + " registration not applied: " + label + " isn't installed here. Install it, then import this file again."); continue; }
                        var inis = new List<string> { Path.Combine(Path.GetDirectoryName(exe), k == "hf" ? "VARA.ini" : "VARAFM.ini") };
                        try { var vd = Path.Combine(Program.AppDataDir, "vara"); if (Directory.Exists(vd)) foreach (var dir in Directory.GetDirectories(vd, "*-" + k)) inis.Add(Path.Combine(dir, k == "hf" ? "VARA.ini" : "VARAFM.ini")); } catch (Exception qx) { Noticed.Note(qx); }
                        if (k == "fm") inis.Add(Path.Combine(Program.AppDataDir, "vara-aprs", "VARAFM.ini"));
                        bool ok = false;
                        foreach (var ini in inis)
                        {
                            try
                            {
                                if (!File.Exists(ini) && ini != inis[0]) continue;
                                var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
                                foreach (var kk in keys) IniSet(lines, "Setup", kk.Key, Convert.ToString(kk.Value));
                                File.WriteAllLines(ini, lines); if (ini == inis[0]) ok = true;
                            }
                            catch (Exception ex) { if (ini == inis[0]) notes.Add(label + " registration not applied: " + ex.Message); }
                        }
                        if (ok) notes.Add("the " + label + " registration");
                    }
            }
            object sh; if (sec != null && sec.TryGetValue("shares", out sh) && sh is Dictionary<string, object>) { try { notes.Add(Shares.Import((Dictionary<string, object>)sh)); } catch (Exception ex) { notes.Add("SHARES not set up: " + ex.Message); } }
            Log.Write("Restore: " + string.Join("; ", notes));
            return notes;
        }
        static void IniSet(List<string> L, string section, string key, string value)
        {
            int s = L.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (s < 0) { L.Add("[" + section + "]"); L.Add(key + "=" + value); return; }
            int e = L.FindIndex(s + 1, l => l.TrimStart().StartsWith("[")); if (e < 0) e = L.Count;
            for (int i = s + 1; i < e; i++) { int eq = L[i].IndexOf('='); if (eq > 0 && L[i].Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { L[i] = key + "=" + value; return; } }
            L.Insert(e, key + "=" + value);
        }

        // ---- Go Mobile: into the kit when there is one, otherwise Downloads
        public static Dictionary<string, object> GoMobile(string pw, Dictionary<string, object> ui, bool shares)
        {
            var all = Collect("CommsUnit Go Mobile", ui);
            // 3.78.1: the SHARES setup too, for leaving in a hurry. Only while it's open here, and under a longer password: it's For Official Use Only.
            if (shares) { if ((pw ?? "").Length < 12) throw new Exception("Use at least 12 characters when SHARES is in the file."); ((Dictionary<string, object>)all["secrets"])["shares"] = Shares.Export(); }
            var data = Seal(all, pw);
            string dir = null; var kit = GoKit.KitDir;
            if (!string.IsNullOrEmpty(kit)) { try { dir = Path.Combine(kit, "Go Mobile"); Directory.CreateDirectory(dir); } catch { dir = null; } }
            if (dir == null) { dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); try { Directory.CreateDirectory(dir); } catch { dir = Backup.Dir; Directory.CreateDirectory(dir); } }
            var path = Path.Combine(dir, "CommsUnit-" + System.Text.RegularExpressions.Regex.Replace(Station.Call() ?? Environment.MachineName, @"[^\w-]", "-") + "-" + DateTime.Now.ToString("yyyy-MM-dd-HHmm") + ".cumobile");
            File.WriteAllBytes(path, data);
            Log.Write("Go Mobile: saved " + path); if (shares) OpLog.Add("shares", "Put the SHARES setup in a Go Mobile file", 0, "");
            return new Dictionary<string, object> { { "ok", true }, { "path", path }, { "dir", dir }, { "inKit", !string.IsNullOrEmpty(kit) && path.StartsWith(kit, StringComparison.OrdinalIgnoreCase) }, { "size", data.Length } };
        }
    }

    static class Backup
    {
        public static string Dir { get { return Path.Combine(Program.AppDataDir, "backups"); } }
        static Timer timer;
        public static void Init() { timer = new Timer(_ => { try { Daily(); } catch (Exception ex) { Log.Write("Backup: " + ex.Message); } }, null, 60000, 3600000); }
        public static Dictionary<string, object> Make()
        {
            var d = new Dictionary<string, object> { { "kind", "CommsUnit backup" }, { "version", Assembly.GetExecutingAssembly().GetName().Version.ToString(3) }, { "made", DateTime.Now.ToString("yyyy-MM-dd HH:mm") } };
            try { d["settings"] = Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Settings.FilePath)); } catch { d["settings"] = new Dictionary<string, object>(); }
            try { ((Dictionary<string, object>)d["settings"]).Remove(Winlink.Key); } catch (Exception qx) { Noticed.Note(qx); }   // the Winlink password stays on this computer
            try { var cp = Jobs.TncConfPath(); if (File.Exists(cp)) { d["direwolfConf"] = ConfMeta.Inject(cp, File.ReadAllText(cp)); /* with CommsUnit's lines, so older versions can restore it too */ d["confName"] = Path.GetFileName(cp); } } catch (Exception qx) { Noticed.Note(qx); }
            return d;
        }
        static void Save(string name, Dictionary<string, object> d)
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(Path.Combine(Dir, name), Program.Json.Serialize(d));
            var old = Directory.GetFiles(Dir, "auto-*.json").OrderByDescending(f => f).Skip(14).ToList();
            foreach (var f in old) try { File.Delete(f); } catch (Exception qx) { Noticed.Note(qx); }
        }
        static void Daily()
        {
            string day = DateTime.Now.ToString("yyyy-MM-dd");
            var pw = SecurePack.Remembered();
            if (pw != null)
            {
                // 3.46.0: with a backup password saved on this PC, the daily copy is the full, password-protected one
                string sn = "auto-" + day + ".cubackup";
                if (!File.Exists(Path.Combine(Dir, sn)))
                {
                    Directory.CreateDirectory(Dir); File.WriteAllBytes(Path.Combine(Dir, sn), SecurePack.Seal(SecurePack.Collect("CommsUnit backup (full)", null), pw));
                    foreach (var f in Directory.GetFiles(Dir, "auto-*.cubackup").OrderByDescending(f => f).Skip(14).ToList()) try { File.Delete(f); } catch (Exception qx) { Noticed.Note(qx); }
                }
                return;
            }
            string name = "auto-" + day + ".json";
            if (!File.Exists(Path.Combine(Dir, name))) Save(name, Make());
        }
        public static void DailyNow() { Daily(); }
        public static List<object> List()
        {
            var r = new List<object>();
            try { Directory.CreateDirectory(Dir); } catch (Exception qx) { Noticed.Note(qx); }
            try { if (Directory.Exists(Dir)) foreach (var f in Directory.GetFiles(Dir, "*.*").Where(x => x.EndsWith(".json") || x.EndsWith(".cubackup")).OrderByDescending(x => File.GetLastWriteTime(x)))
                r.Add(new Dictionary<string, object> { { "name", Path.GetFileName(f) }, { "when", File.GetLastWriteTime(f).ToString("yyyy-MM-dd HH:mm") }, { "full", f.EndsWith(".cubackup") }, { "kind", Path.GetFileName(f).StartsWith("before-restore") ? "Before a restore" : f.EndsWith(".cubackup") ? "Daily, full (password)" : "Daily, settings only" } }); } catch (Exception qx) { Noticed.Note(qx); }
            return r;
        }
        public static Dictionary<string, object> Read(string name)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name ?? "", @"^[\w.-]+\.json$")) throw new Exception("No such backup.");
            return Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(Dir, name)));
        }
        // Put a backup back: the settings, and direwolf.conf. The current state is saved first.
        public static void Restore(Dictionary<string, object> d)
        {
            object st; if (d == null || !d.TryGetValue("settings", out st) || !(st is Dictionary<string, object>)) throw new Exception("That isn't a CommsUnit backup file.");
            Save("before-restore-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".json", Make());
            var set = (Dictionary<string, object>)st;
            set.Remove(Winlink.Key); var wl = Settings.Get(Winlink.Key); if (wl != null) set[Winlink.Key] = wl;   // keep the stored Winlink password
            Settings.ReplaceAll(set);
            object conf; if (d.TryGetValue("direwolfConf", out conf) && conf is string && ((string)conf).Length > 0)
            {
                var cp = Jobs.TncConfPath();
                try { File.WriteAllText(cp, (string)conf); } catch (Exception ex) { throw new Exception("Settings restored, but direwolf.conf couldn't be written: " + ex.Message); }
                ConfMeta.Migrate(cp);   // a backup from any version: CommsUnit's lines move into its settings again
            }
            Log.Write("Restored settings from a backup made " + (d.ContainsKey("made") ? d["made"] : "?"));
        }
    }

    static class Settings
    {
        // Kept in memory and written whole to a temporary file that then replaces settings.json, with the previous file
        // kept as settings.json.bak. A crash or power cut mid-write can't leave a cut-off file, and if settings.json ever
        // can't be read, the backup is used, so settings are never silently lost.
        public static string FilePath { get { return Path.Combine(Program.AppDataDir, "settings.json"); } }
        static readonly object gate = new object();
        static Dictionary<string, object> cache;
        static Dictionary<string, object> Read(string path)
        {
            try { if (!File.Exists(path)) return null; var t = File.ReadAllText(path); if (string.IsNullOrWhiteSpace(t)) return null; return Program.Json.Deserialize<Dictionary<string, object>>(t); }
            catch { return null; }
        }
        static Dictionary<string, object> Load()
        {
            if (cache != null) return cache;
            var d = Read(FilePath);
            if (d == null && File.Exists(FilePath) && new FileInfo(FilePath).Length > 0)
            {
                d = Read(FilePath + ".bak");
                try { File.Copy(FilePath, FilePath + ".damaged", true); } catch (Exception qx) { Noticed.Note(qx); }
                Log.Write(d != null ? "Settings: settings.json couldn't be read; using the backup copy (the damaged file is kept as settings.json.damaged)" : "Settings: settings.json couldn't be read, and there's no usable backup");
            }
            cache = d ?? new Dictionary<string, object>();
            return cache;
        }
        static void Write()
        {
            var tmp = FilePath + ".tmp"; File.WriteAllText(tmp, Program.Json.Serialize(cache));
            if (File.Exists(FilePath)) { try { File.Replace(tmp, FilePath, FilePath + ".bak"); return; } catch { try { File.Copy(FilePath, FilePath + ".bak", true); } catch (Exception qx) { Noticed.Note(qx); } File.Delete(FilePath); } }
            File.Move(tmp, FilePath);
        }
        public static Dictionary<string, object> All() { lock (gate) return new Dictionary<string, object>(Load()); }
        public static void ReplaceAll(Dictionary<string, object> d) { lock (gate) { cache = new Dictionary<string, object>(d); try { Write(); } catch (Exception ex) { Log.Write("Settings: couldn't save: " + ex.Message); } } }
        public static string Get(string key)
        {
            lock (gate) { object v; return Load().TryGetValue(key, out v) && v != null ? v.ToString() : null; }
        }
        public static void Set(string key, string value)
        {
            lock (gate)
            {
                var d = Load(); object old; if (d.TryGetValue(key, out old) && (old == null ? value == null : old.ToString() == value)) return;   // unchanged: no write
                d[key] = value;
                try { Write(); told = false; }
                catch (Exception ex)
                {
                    Log.Write("Settings: couldn't save: " + ex.Message);
                    if (!told) { told = true; ThreadPool.QueueUserWorkItem(_ => Events.Publish(new Dictionary<string, object> { { "type", "toast" }, { "text", "CommsUnit couldn't save that change to disk (" + ex.Message + "). It will be lost when CommsUnit closes." } })); }
                }
            }
        }
        static bool told;
    }

    // ---------------------------------------------------------------- events (SSE fan-out with replay buffer)
    static class Events
    {
        static readonly object gate = new object();
        static readonly List<KeyValuePair<long, string>> buffer = new List<KeyValuePair<long, string>>();
        static long seq = Jobs.Now();   // 3.95.1: not from 0, or a window left open over a restart takes everything new for old and shows nothing
        const int MaxBuffer = 6000;

        // APRS-IS traffic goes in its own, smaller buffer so it can't push Dire Wolf's output out of the replay.
        static readonly List<KeyValuePair<long, string>> feed = new List<KeyValuePair<long, string>>();
        const int MaxFeed = 3000;

        public static void Publish(Dictionary<string, object> ev) { Publish(ev, false); }
        // After presentation mode: drop the replayed traffic and the presentation's own on/off events from the history a page
        // catches up from, or a reloaded page sees "playing, then stopped" again and reloads itself over and over.
        public static void PurgeReplay() { lock (gate) { Func<string, bool> gone = v => v.Contains("\"replay\":true") || v.Contains("\"type\":\"demo\"") || v.Contains("\"type\":\"demoLoop\""); buffer.RemoveAll(x => gone(x.Value)); feed.RemoveAll(x => gone(x.Value)); } }
        public static void Publish(Dictionary<string, object> ev, bool isFeed)
        {
            if (!ev.ContainsKey("replay"))
            {
                if (Demo.Recording) Demo.Capture(ev);
                // While replaying, live traffic stays off the screen so the recording isn't mixed with it.
                object t; if (Demo.Playing && ev.TryGetValue("type", out t) && (t as string == "adsb" || t as string == "ais" || t as string == "aton" || t as string == "is" || t as string == "drones")) return;
            }
            lock (gate)
            {
                seq++;
                ev["seq"] = seq;
                var list = isFeed ? feed : buffer;
                list.Add(new KeyValuePair<long, string>(seq, Program.Json.Serialize(ev)));
                int max = isFeed ? MaxFeed : MaxBuffer;
                if (list.Count > max) list.RemoveRange(0, list.Count - max);
                Monitor.PulseAll(gate);
            }
        }

        // Blocks until events newer than 'since' exist (or timeout). Returns them.
        public static List<KeyValuePair<long, string>> Wait(long since, int timeoutMs)
        {
            lock (gate)
            {
                if (!buffer.Any(e => e.Key > since) && !feed.Any(e => e.Key > since)) Monitor.Wait(gate, timeoutMs);
                return buffer.Where(e => e.Key > since).Concat(feed.Where(e => e.Key > since)).OrderBy(e => e.Key).ToList();
            }
        }
        public static long Current { get { lock (gate) return seq; } }
    }
}
