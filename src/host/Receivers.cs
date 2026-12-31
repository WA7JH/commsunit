// CommsUnit. SDR receivers and drones.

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
    // ---------------------------------------------------------------- SDR receivers on this computer
    // Finds SDR dongles, checks their driver, downloads the decoders from their official releases on first use,
    // and runs them: dump1090 for aircraft (serves 30002/30003 here) and AIS-catcher for ships (serves 10110).
    static class Sdr
    {
        static readonly object gate = new object();
        public static string Dir { get { return Path.Combine(Program.AppDataDir, "sdr"); } }
        static string Api { get { var v = Settings.Get("githubApi"); return string.IsNullOrEmpty(v) ? "https://api.github.com" : v.TrimEnd('/'); } }
        static readonly Dictionary<string, Process> procs = new Dictionary<string, Process>();
        static readonly Dictionary<string, Queue<string>> tails = new Dictionary<string, Queue<string>>();
        public static readonly Dictionary<string, string> ToolState = new Dictionary<string, string>();

        // Known SDR USB IDs. RTL-SDR covers the RTL2832U dongles (RTL-SDR Blog, NooElec, FlightAware Pro Stick ...).
        static readonly string[][] Known = {
            new[] { "0BDA", "2838", "rtlsdr", "RTL-SDR" }, new[] { "0BDA", "2832", "rtlsdr", "RTL-SDR" },
            new[] { "0CCD", "00A9", "rtlsdr", "RTL-SDR (Terratec)" }, new[] { "0CCD", "00B3", "rtlsdr", "RTL-SDR (Terratec)" },
            new[] { "185B", "0620", "rtlsdr", "RTL-SDR (Compro)" }, new[] { "1F4D", "B803", "rtlsdr", "RTL-SDR (GTek)" },
            new[] { "1D50", "60A1", "airspy", "Airspy R2 or Mini" }, new[] { "03EB", "800C", "airspyhf", "Airspy HF+" },
            new[] { "1D50", "6089", "hackrf", "HackRF One" }, new[] { "1D50", "CC15", "hackrf", "HackRF (rad1o)" },
            new[] { "1DF7", "2500", "sdrplay", "SDRplay RSP1" }, new[] { "1DF7", "3000", "sdrplay", "SDRplay RSP1A" }, new[] { "1DF7", "3010", "sdrplay", "SDRplay RSP2" },
            new[] { "1DF7", "3020", "sdrplay", "SDRplay RSPduo" }, new[] { "1DF7", "3050", "sdrplay", "SDRplay RSPdx" }, new[] { "1DF7", "3060", "sdrplay", "SDRplay RSP1B" }
        };

        public static List<Dictionary<string, object>> Devices()
        {
            var list = new List<Dictionary<string, object>>();
            if (CommsUnit.Devices.Fake)
            {
                list.Add(Dev("rtlsdr", "RTL-SDR", "RTL2838UHIDIR", "0BDA", "2838", "00000001", "WinUSB", @"USB\VID_0BDA&PID_2838\00000001"));
                if (!File.Exists("/tmp/fake_sdr2_gone")) list.Add(Dev("rtlsdr", "RTL-SDR", "Bulk-In, Interface", "0BDA", "2838", "00001090", Settings.Get("fakeSdrDriver") ?? "RTL2832UUSB", @"USB\VID_0BDA&PID_2838\00001090"));
                return list;
            }
            if (!Program.IsWindows) return list;
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT DeviceID, Name, Service, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB\\\\VID_%'"))
                foreach (System.Management.ManagementObject o in q.Get())
                {
                    string id = Convert.ToString(o["DeviceID"]) ?? "";
                    var m = System.Text.RegularExpressions.Regex.Match(id, @"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(&MI_(\d\d))?\\(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    var k = Known.FirstOrDefault(x => x[0] == m.Groups[1].Value.ToUpperInvariant() && x[1] == m.Groups[2].Value.ToUpperInvariant());
                    if (k == null) continue;
                    string mi = m.Groups[4].Value;
                    if (mi.Length > 0 && mi != "00") continue;          // only interface 0 matters for the driver
                    // a composite device lists its parent too; skip the parent when the interface entry exists
                    string serial = m.Groups[5].Value;
                    string svc = Convert.ToString(o["Service"]) ?? "";
                    list.Add(Dev(k[2], k[3], Convert.ToString(o["Name"]) ?? "", k[0], k[1], serial.Contains("&") ? "" : serial, svc, id));
                }
            }
            catch (Exception ex) { Log.Write("SDR scan failed: " + ex.Message); }
            // when both the composite parent and interface 0 are listed, keep the interface (its driver is the one that counts)
            var withMi = list.Where(d => ((string)d["id"]).ToUpperInvariant().Contains("&MI_00")).Select(d => ((string)d["vidpid"])).ToList();
            list = list.Where(d => !(withMi.Contains((string)d["vidpid"]) && !((string)d["id"]).ToUpperInvariant().Contains("&MI_00") && (string)d["kind"] == "rtlsdr" && ((string)d["driver"]).Equals("usbccgp", StringComparison.OrdinalIgnoreCase))).ToList();
            return list;
        }
        static Dictionary<string, object> Dev(string kind, string model, string name, string vid, string pid, string serial, string svc, string id)
        {
            bool needsWinUsb = kind == "rtlsdr" || kind == "hackrf" || kind == "airspy" || kind == "airspyhf";
            bool ok = kind == "sdrplay" ? svc.Length > 0 : svc.Equals("WinUSB", StringComparison.OrdinalIgnoreCase);
            string note = ok ? "Driver ready" : kind == "sdrplay" ? "Needs SDRplay's API installer" : needsWinUsb ? (svc.Length == 0 ? "No driver installed" : "Has the " + svc + " driver; needs WinUSB") : "";
            return new Dictionary<string, object> { { "kind", kind }, { "model", model }, { "name", name }, { "vidpid", vid + ":" + pid }, { "serial", serial }, { "driver", svc }, { "ok", ok }, { "note", note }, { "id", id } };
        }

        // ---- downloading the decoders and Zadig from their GitHub releases
        static readonly Dictionary<string, string[]> Tools = new Dictionary<string, string[]> {
            // tool: repo, asset pattern, exe name
            { "ais", new[] { "jvde-github/AIS-catcher", @"^AIS-catcher\.x64\.zip$", "AIS-catcher.exe" } },
            { "ais-sdrplay", new[] { "jvde-github/AIS-catcher", @"^AIS-catcher\.SDRPLAY\.x64\.zip$", "AIS-catcher.exe" } },
            { "adsb", new[] { "gvanem/Dump1090", @"(?i)(x64|win64|64).*\.zip$|\.zip$", "dump1090.exe" } },
            { "zadig", new[] { "pbatard/libwdi", @"(?i)^zadig-[\d.]+\.exe$", "zadig.exe" } },
            // 3.48.0: rtl_fm, for APRS from an RTL-SDR (the RTL-SDR Blog build, which also runs the V4)
            { "rtlfm", new[] { "rtlsdrblog/rtl-sdr-blog", @"^Release\.zip$", "rtl_fm.exe" } },
        };

        public static string ExePath(string tool)
        {
            string d = Path.Combine(Dir, tool), exe = Tools[tool][2];
            if (!Directory.Exists(d)) return null;
            var all = Directory.GetFiles(d, exe, SearchOption.AllDirectories);
            return all.FirstOrDefault(f => f.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0) ?? all.FirstOrDefault()   // rtl_fm comes in x64 and x86 folders
                ?? (tool == "zadig" ? Directory.GetFiles(d, "*.exe").FirstOrDefault() : null);
        }
        public static string Status(string tool) { lock (gate) { string s; return ToolState.TryGetValue(tool, out s) ? s : ExePath(tool) != null ? "ready" : "missing"; } }

        public static void Install(string tool)
        {
            lock (gate) { string s; if (ToolState.TryGetValue(tool, out s) && s.StartsWith("downloading")) return; ToolState[tool] = "downloading"; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var t = Tools[tool];
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                    var rel = Get(Api + "/repos/" + t[0] + "/releases/latest");
                    var json = Program.Json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(rel));
                    var assets = ((System.Collections.ArrayList)json["assets"]).Cast<Dictionary<string, object>>().ToList();
                    var rx = new System.Text.RegularExpressions.Regex(t[1]);
                    var a = assets.FirstOrDefault(x => rx.IsMatch(Convert.ToString(x["name"])));
                    if (a == null)
                    {
                        // Some builds skip a release (AIS-catcher's SDRplay version isn't in every one), so look back through recent releases.
                        var all = Program.Json.Deserialize<System.Collections.ArrayList>(Encoding.UTF8.GetString(Get(Api + "/repos/" + t[0] + "/releases?per_page=15")));
                        foreach (Dictionary<string, object> r2 in all)
                        {
                            if (r2.ContainsKey("prerelease") && r2["prerelease"] is bool && (bool)r2["prerelease"]) continue;
                            var a2 = ((System.Collections.ArrayList)r2["assets"]).Cast<Dictionary<string, object>>().FirstOrDefault(x => rx.IsMatch(Convert.ToString(x["name"])));
                            if (a2 != null) { a = a2; json = r2; break; }
                        }
                    }
                    if (a == null) throw new Exception("no Windows download found in " + t[0] + "'s recent releases");
                    string name = Convert.ToString(a["name"]), url = Convert.ToString(a["browser_download_url"]);
                    lock (gate) ToolState[tool] = "downloading " + name;
                    var data = Get(url);
                    string d = Path.Combine(Dir, tool);
                    if (Directory.Exists(d)) Directory.Delete(d, true);
                    Directory.CreateDirectory(d);
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        string zp = Path.Combine(Dir, tool + ".zip"); File.WriteAllBytes(zp, data);
                        System.IO.Compression.ZipFile.ExtractToDirectory(zp, d); File.Delete(zp);
                    }
                    else File.WriteAllBytes(Path.Combine(d, tool == "zadig" ? "zadig.exe" : name), data);
                    File.WriteAllText(Path.Combine(d, "SOURCE.txt"), "Downloaded from https://github.com/" + t[0] + " (" + name + ", " + Convert.ToString(json["tag_name"]) + ") on " + DateTime.Now.ToString("yyyy-MM-dd") + ".\r\n");
                    if (ExePath(tool) == null) throw new Exception(t[2] + " wasn't in " + name);
                    if (!Program.IsWindows) try { Process.Start("chmod", "-R +x \"" + d + "\"").WaitForExit(); } catch (Exception qx) { Noticed.Note(qx); }   // test machine only
                    lock (gate) ToolState.Remove(tool);
                    Log.Write("SDR: installed " + tool + " from " + t[0] + " " + Convert.ToString(json["tag_name"])); Net.Ok("github");
                }
                catch (Exception ex) { lock (gate) ToolState[tool] = "error: " + ex.Message; Log.Write("SDR: couldn't download " + tool + ": " + ex.Message); Net.Fail("github", ex.Message); }
                Events.Publish(new Dictionary<string, object> { { "type", "sdrChanged" }, { "ts", Jobs.Now() } }, true);
            });
        }
        static byte[] Get(string url)
        {
            if (url.StartsWith("file:")) return File.ReadAllBytes(url.Substring(5));
            Net.Guard();
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = Tiles.UserAgent; req.Accept = "application/vnd.github+json, */*"; req.Timeout = 30000; req.ReadWriteTimeout = 120000;
            using (var resp = (HttpWebResponse)req.GetResponse()) using (var ms = new MemoryStream()) { resp.GetResponseStream().CopyTo(ms); return ms.ToArray(); }
        }

        // Opens Zadig (it asks Windows for administrator permission itself).
        public static void OpenZadig()
        {
            var exe = ExePath("zadig"); if (exe == null) throw new Exception("Zadig isn't downloaded yet.");
            if (!Program.IsWindows) { Log.Write("Would open " + exe); return; }
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
        }

        // ---- running the decoders
        public static bool Running(string which) { lock (gate) { Process p; if (!procs.TryGetValue(which, out p)) return false; try { return !p.HasExited; } catch { return false; } } }   // not started yet: false
        public static string[] Tail(string which) { lock (gate) { Queue<string> q; return tails.TryGetValue(which, out q) ? q.ToArray() : new string[0]; } }

        // ---- which SDR (3.52.0). An RTL-SDR with its own serial number is remembered by it, so it keeps its job whichever USB
        // port it's in and whatever order Windows lists them. Without one of its own (none, or shared with another), it goes by
        // its place in the list, as before. which: adsb, ais or aprs.
        static List<Dictionary<string, object>> OfKind(string which) { string k = KindOf(which); return Devices().Where(d => (string)d["kind"] == k).ToList(); }
        public static string KindOf(string which) { return which == "ais" && !string.IsNullOrEmpty(Settings.Get("aisSdrKind")) ? Settings.Get("aisSdrKind") : which == "adsb" && !string.IsNullOrEmpty(Settings.Get("adsbSdrKind")) ? Settings.Get("adsbSdrKind") : "rtlsdr"; }
        static string OwnSerial(List<Dictionary<string, object>> devs, int i)
        {
            if (i < 0 || i >= devs.Count || (string)devs[i]["kind"] != "rtlsdr") return "";
            string sn = (string)devs[i]["serial"];
            return System.Text.RegularExpressions.Regex.IsMatch(sn, @"^[A-Za-z0-9._-]+$") && devs.Count(d => ((string)d["serial"]).Equals(sn, StringComparison.OrdinalIgnoreCase)) == 1 ? sn : "";
        }
        public static void Choose(string which, int index)
        {
            Settings.Set(which + "SdrIndex", index.ToString());
            Settings.Set(which + "SdrSerial", OwnSerial(OfKind(which), index));
        }
        public class Pick { public int Index; public string Serial = ""; public bool Missing; }   // Serial: set only when it tells the SDR apart
        public static Pick Find(string which, bool learn = false)
        {
            int idx; if (!int.TryParse(Settings.Get(which + "SdrIndex"), out idx) || idx < 0) idx = 0;
            var devs = OfKind(which); string sn = Settings.Get(which + "SdrSerial");
            if (string.IsNullOrEmpty(sn))
            {
                sn = OwnSerial(devs, idx);
                if (learn && sn != "") { Settings.Set(which + "SdrSerial", sn); Log.Write("SDR: " + which + " now goes by serial number " + sn); }   // chosen before 3.52.0
                return new Pick { Index = idx, Serial = sn, Missing = false };
            }
            var at = Enumerable.Range(0, devs.Count).Where(i => ((string)devs[i]["serial"]).Equals(sn, StringComparison.OrdinalIgnoreCase)).ToList();
            if (at.Count == 0) return new Pick { Index = idx, Serial = sn, Missing = true };
            if (at.Count > 1) return new Pick { Index = at.Contains(idx) ? idx : at[0] };
            return new Pick { Index = at[0], Serial = (string)devs[at[0]]["serial"] };
        }
        static string Gone(Pick k) { return k.Serial != "" ? "the SDR with serial number " + k.Serial + " isn't plugged in" : "its SDR isn't plugged in"; }

        public static string DefaultArgs(string which, Pick k)
        {
            // dump1090 is given the SDR's place in the list as it is now; AIS-catcher takes the serial number itself.
            return which == "adsb" ? "--device " + k.Index + " --net" : (k.Serial != "" ? "-d " + k.Serial : "-d:" + k.Index) + " -S 10110 -N " + Ais.SdrWebPort + " -q";
        }

        // ---- keeping a decoder going (3.52.0): one that stops by itself, or whose SDR is unplugged, is started again,
        // after 5 seconds at first and then less often, up to once a minute, until it's stopped here.
        class Keep { public bool Want; public int Fails, Absent; public DateTime Started, Next = DateTime.MaxValue; public string Why = ""; }
        static readonly Dictionary<string, Keep> keeps = new Dictionary<string, Keep> { { "adsb", new Keep() }, { "ais", new Keep() } };
        static readonly int[] Waits = { 5, 15, 30, 60 };
        static Timer keeper; static int keeping; static DateTime lookAt;
        public static string Waiting(string which) { lock (gate) { var k = keeps[which]; return k.Want && k.Next != DateTime.MaxValue ? k.Why : ""; } }
        static void Later(string which, string why)
        {
            bool tell; int wait;
            lock (gate)
            {
                var k = keeps[which]; if (!k.Want) return;
                if ((Mono.Utc - k.Started).TotalMinutes >= 5) k.Fails = 0;   // it ran well before this
                wait = Waits[Math.Min(k.Fails, Waits.Length - 1)]; k.Fails++; tell = k.Why != why || k.Fails <= 1;
                k.Why = why; k.Next = Mono.Utc.AddSeconds(wait); k.Started = Mono.Utc;
            }
            if (tell) Log.Write("SDR: " + which + " decoder: " + why + "; trying again in " + wait + " seconds, then less often");
            Changed();
        }
        static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "sdrChanged" }, { "ts", Jobs.Now() } }, true); }
        static void KeepGoing()
        {
            if (Interlocked.Exchange(ref keeping, 1) == 1) return;
            try
            {
                bool look = (Mono.Utc - lookAt).TotalSeconds >= 30; if (look) lookAt = Mono.Utc;
                foreach (var w in new[] { "adsb", "ais" })
                {
                    bool due; lock (gate) { var k = keeps[w]; due = k.Want && Mono.Utc >= k.Next; if (due) k.Next = DateTime.MaxValue; }
                    if (due) { try { Launch(w); } catch (Exception ex) { Later(w, ex.Message); } continue; }
                    // A decoder can hang on after its SDR is pulled out. Twice in a row, so one bad look doesn't count.
                    if (!look || !Running(w)) continue;
                    var pick = Find(w); bool gone = pick.Missing && pick.Serial != "", stop;
                    lock (gate) { var k = keeps[w]; k.Absent = gone ? k.Absent + 1 : 0; stop = k.Want && k.Absent >= 2; if (stop) k.Absent = 0; }
                    if (stop) { End(w); Later(w, Gone(pick)); }
                }
            }
            catch (Exception ex) { Log.Write("SDR: " + ex.Message); }
            finally { Interlocked.Exchange(ref keeping, 0); }
        }

        public static void Start(string which)
        {
            if (!keeps.ContainsKey(which ?? "")) throw new Exception("unknown decoder");
            lock (gate) { keeps[which] = new Keep { Want = true, Started = Mono.Utc }; if (keeper == null) keeper = new Timer(_ => KeepGoing(), null, 1000, 1000); }
            try { Launch(which); }
            catch (Exception ex) { if (ex is SdrGone) Later(which, ex.Message); else lock (gate) keeps[which].Want = false; throw; }
        }
        class SdrGone : Exception { public SdrGone(string m) : base(m) { } }
        static void Launch(string which)
        {
            End(which);
            string tool = which == "ais" && Settings.Get("aisSdrKind") == "sdrplay" ? "ais-sdrplay" : which;
            string exe = ExePath(tool);
            if (exe == null) throw new Exception("The " + (which == "ais" ? "ship" : "aircraft") + " decoder isn't downloaded yet.");
            string args = Settings.Get(which + "SdrArgs");
            if (string.IsNullOrEmpty(args))
            {
                var pick = Find(which, true);
                if (pick.Missing) throw new SdrGone(Gone(pick));   // never the other SDR in its place
                args = DefaultArgs(which, pick);
            }
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe) };
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var q = new Queue<string>();
            DataReceivedEventHandler h = (s, e) => { if (e.Data == null) return; lock (gate) { q.Enqueue(e.Data); while (q.Count > 40) q.Dequeue(); } };
            p.OutputDataReceived += h; p.ErrorDataReceived += h;
            p.Exited += (s, e) =>
            {
                int code = -1; try { code = p.ExitCode; } catch (Exception qx) { Noticed.Note(qx); }
                Log.Write("SDR: " + which + " decoder stopped (exit code " + code + ")");
                bool mine; lock (gate) { Process cur; mine = procs.TryGetValue(which, out cur) && cur == p; if (mine) procs.Remove(which); }
                if (mine) Later(which, "it stopped by itself (exit code " + code + ")"); else Changed();   // not mine: it was stopped here
            };
            lock (gate) { procs[which] = p; tails[which] = q; keeps[which].Started = Mono.Utc; keeps[which].Why = ""; keeps[which].Absent = 0; }
            try { p.Start(); } catch { lock (gate) procs.Remove(which); throw; }
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            if (!Wanted(which)) End(which);   // stopped while it was starting
            Log.Write("SDR: started " + which + " decoder: " + exe + " " + args);
            Events.Publish(new Dictionary<string, object> { { "type", "sdrChanged" }, { "ts", Jobs.Now() } }, true);
        }
        static bool Wanted(string which) { lock (gate) return keeps[which].Want; }
        public static void Stop(string which)
        {
            if (!keeps.ContainsKey(which ?? "")) return;
            lock (gate) keeps[which] = new Keep();
            End(which); Changed();
        }
        static void End(string which)
        {
            Process p; lock (gate) { procs.TryGetValue(which, out p); procs.Remove(which); }
            if (p == null) return;
            try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch (Exception qx) { Noticed.Note(qx); }
        }
        public static void StopAll() { Stop("ais"); Stop("adsb"); }

        // At launch, start whichever decoders are set to use an SDR here.
        public static void AutoStart()
        {
            foreach (var w in new[] { "adsb", "ais" })
            {
                bool sdr = w == "adsb" ? Settings.Get("adsbSource") == "sdr" : Settings.Get("aisSource") == "sdr";
                if (sdr) { try { Start(w); } catch (Exception ex) { Log.Write("SDR: " + ex.Message); } }
            }
        }
    }

    // ---------------------------------------------------------------- 3.48.0: APRS, receive only, from an SDR
    // For a station with an RTL-SDR and no radio that can transmit (no license needed). The APRS TNC (Dire Wolf) runs
    // from a copy of direwolf.conf that reads its audio from rtl_fm (ADEVICE stdin null, 24000 samples a second) and has
    // nothing that transmits: no sound card output, push to talk, beacons, digipeating or igate to radio. Everything else
    // (the map, messages and bulletins heard, the igate to the internet) works as with a radio. One SDR per band, as before.
    static class SdrAprs
    {
        static readonly object gate = new object();
        static Process rtl; static readonly Queue<string> tail = new Queue<string>();
        public static bool On { get { return Settings.Get("aprsSdr") == "on"; } }
        // rtl_fm reads a number as the SDR's place in the list first, so a serial such as 00000001 can't be given to it (3.52.0).
        static string Device { get { var k = Sdr.Find("aprs", On); return k.Serial != "" && !SmallNumber(k.Serial) ? k.Serial : k.Missing ? "99" : k.Index.ToString(); } }
        static bool SmallNumber(string s)
        {
            try { bool hex = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase); long v = Convert.ToInt64(hex ? s.Substring(2) : s, hex ? 16 : s.StartsWith("0") ? 8 : 10); return v < 64; }
            catch { return false; }   // not a number, as rtl_fm reads it
        }
        public static string Freq { get { var f = Settings.Get("aprsSdrFreq"); double d; return f != null && double.TryParse(f, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d >= 24 && d <= 1700 ? d.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) : "144.390"; } }
        public static string Gain { get { var g = (Settings.Get("aprsSdrGain") ?? "").Trim(); double d; return g.Length > 0 && double.TryParse(g, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d >= 0 && d <= 60 ? g : ""; } }
        public static int Ppm { get { int p; return int.TryParse(Settings.Get("aprsSdrPpm"), out p) && p > -200 && p < 200 ? p : 0; } }
        public static string RtlArgs() { return "-d " + Device + " -M fm -f " + Freq + "M -s 24000 -E dc" + (Gain.Length > 0 ? " -g " + Gain : "") + (Ppm != 0 ? " -p " + Ppm : "") + " -"; }
        public static string[] Tail() { lock (gate) return tail.ToArray(); }
        public static Dictionary<string, object> State()
        {
            var pick = Sdr.Find("aprs");
            return new Dictionary<string, object> { { "on", On }, { "index", pick.Index }, { "missing", pick.Missing ? pick.Serial : "" }, { "freq", Freq }, { "gain", Settings.Get("aprsSdrGain") ?? "" }, { "ppm", Ppm }, { "tool", Sdr.Status("rtlfm") }, { "running", Running }, { "args", RtlArgs() } };
        }
        public static bool Running { get { lock (gate) return rtl != null && !rtl.HasExited; } }
        public static void Set(Dictionary<string, object> b)
        {
            Func<string, string> str = k => b.ContainsKey(k) && b[k] != null ? Convert.ToString(b[k], System.Globalization.CultureInfo.InvariantCulture) : null;
            int at; if (b.ContainsKey("index") && int.TryParse(str("index"), out at)) Sdr.Choose("aprs", at);
            if (b.ContainsKey("freq")) Settings.Set("aprsSdrFreq", str("freq"));
            if (b.ContainsKey("gain")) Settings.Set("aprsSdrGain", str("gain") ?? "");
            if (b.ContainsKey("ppm")) Settings.Set("aprsSdrPpm", str("ppm") ?? "0");
            if (b.ContainsKey("on"))
            {
                bool on = b["on"] is bool ? (bool)b["on"] : str("on") == "true";
                if (on)
                {
                    var mine = Sdr.Find("aprs");
                    foreach (var w in new[] { "adsb", "ais" })
                    {
                        if ((w == "adsb" ? Settings.Get("adsbSource") : Settings.Get("aisSource")) != "sdr" || Sdr.KindOf(w) != "rtlsdr") continue;
                        var theirs = Sdr.Find(w); bool used = !theirs.Missing && theirs.Index == mine.Index;
                        if (used) throw new Exception("That SDR is already receiving " + (w == "adsb" ? "aircraft" : "ships") + ". Each SDR does one band: pick another one, or plug in a second SDR.");
                    }
                }
                Settings.Set("aprsSdr", on ? "on" : "");
                Log.Write("APRS from an SDR " + (on ? "on: SDR " + (Sdr.Find("aprs").Index + 1) + " on " + Freq + " MHz" : "off"));
            }
        }
        // The run copy of direwolf.conf: audio from rtl_fm, nothing that transmits.
        static readonly System.Text.RegularExpressions.Regex Drop = new System.Text.RegularExpressions.Regex(@"^\s*(ADEVICE\d*|ARATE|ACHANNELS|PTT|DCD|TXDELAY|TXTAIL|PBEACON|OBEACON|TBEACON|CBEACON|IBEACON|DIGIPEAT|CDIGIPEAT|IGTXVIA|IGTXLIMIT|FX25TX)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        public static string MakeConf(string from)
        {
            var src = File.Exists(from) ? File.ReadAllText(from).Replace("\r\n", "\n").Split('\n') : new string[0];
            var outl = new List<string> { "# Made by CommsUnit from " + from + " for APRS, receive only, from an SDR (rtl_fm). Edit the original, not this copy.",
                "ADEVICE stdin null", "ARATE 24000", "ACHANNELS 1" };
            bool other = false;   // channels past 0 belong to other sound cards; this Dire Wolf only has the SDR
            foreach (var l in src)
            {
                var m = System.Text.RegularExpressions.Regex.Match(l, @"^\s*CHANNEL\s+(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success) other = m.Groups[1].Value != "0";
                if (l.StartsWith(DwConf.DataBegin)) other = true;
                outl.Add(other || Drop.IsMatch(l) ? "# (receive only, from an SDR) " + l : l);
            }
            string outp = Path.Combine(Program.AppDataDir, "direwolf-sdr.conf");
            File.WriteAllLines(outp, outl);
            return outp;
        }
        // rtl_fm's audio into Dire Wolf's standard input, for as long as Dire Wolf runs.
        public static void Feed(Process dw, int jobId)
        {
            string exe = Sdr.ExePath("rtlfm");
            if (exe == null) throw new Exception("rtl_fm isn't downloaded yet (Configuration > Connections > APRS from an SDR).");
            var psi = new ProcessStartInfo(exe, RtlArgs()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe) };
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.ErrorDataReceived += (s, e) => { if (e.Data == null) return; lock (gate) { tail.Enqueue(e.Data); while (tail.Count > 40) tail.Dequeue(); } };
            p.Start(); p.BeginErrorReadLine();
            lock (gate) rtl = p;
            Log.Write("APRS from an SDR: started rtl_fm " + psi.Arguments + " for Dire Wolf (job " + jobId + ")");
            var th = new Thread(() =>
            {
                var buf = new byte[4800];
                try
                {
                    var from = p.StandardOutput.BaseStream; var to = dw.StandardInput.BaseStream; int n;
                    while ((n = from.Read(buf, 0, buf.Length)) > 0) { to.Write(buf, 0, n); to.Flush(); }
                }
                catch (Exception ex) { if (!dw.HasExited) Log.Write("APRS from an SDR: audio stopped: " + ex.Message); }
                try { if (!dw.HasExited) Log.Write("APRS from an SDR: rtl_fm stopped" + (p.HasExited ? " (exit code " + p.ExitCode + "): " + string.Join(" | ", Tail().Skip(Math.Max(0, Tail().Length - 3))) : "")); } catch (Exception qx) { Noticed.Note(qx); }
                try { dw.StandardInput.Close(); } catch (Exception qx) { Noticed.Note(qx); }   // Dire Wolf then stops too, and is restarted like after a sound card dropout
            }) { IsBackground = true, Name = "sdr-aprs" };
            th.Start();
            dw.Exited += (s, e) => Stop();
        }
        public static void Stop()
        {
            Process p; lock (gate) { p = rtl; rtl = null; }
            if (p == null) return;
            try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch (Exception qx) { Noticed.Note(qx); }
        }
    }

    // Loads the Remote ID receiver's program onto an ESP32-S3 board (3.55.0). It talks to the loader built into the chip
    // itself, so it works on a new board and needs neither Python nor the internet. The program is in CommsUnit.exe
    // (the release build adds it). Protocol: Espressif's "Serial Protocol" for the ESP32-S3.
    static class DroneBoard
    {
        const string BoardUsb = "303A:1001";   // Espressif's own USB port. No other port is touched: these signals could key a radio.
        const int Block = 1024;
        static readonly object gate = new object();
        static bool busy; static string state = "idle", text = "", port = ""; static int pct;

        static byte[] image;
        static byte[] Image { get { return image ?? (image = HttpServer.Resource("remoteid-esp32s3.bin")); } }
        static bool Good(byte[] b) { return b != null && b.Length > 100000 && b.Length < 0x400000 && b[0] == 0xE9 && b[12] == 9; }   // an ESP32-S3 program

        static List<Dictionary<string, object>> Boards()
        {
            return ((List<object>)Devices.Get()["ports"]).Cast<Dictionary<string, object>>()
                .Where(p => p.ContainsKey("usb") && Convert.ToString(p["usb"]) == BoardUsb && !(p.ContainsKey("present") && !(bool)p["present"])).ToList();
        }
        public static Dictionary<string, object> List()
        {
            return new Dictionary<string, object> { { "boards", Boards().Select(p => (object)Convert.ToString(p["port"])).ToList() }, { "have", Good(Image) } };
        }
        public static Dictionary<string, object> Status()
        {
            lock (gate) return new Dictionary<string, object> { { "state", state }, { "text", text }, { "port", port }, { "pct", pct } };
        }
        static void Say(string st, string t, int p)
        {
            lock (gate) { if (state == st && text == t && pct == p) return; state = st; text = t; pct = p; }
            var s = Status(); s["type"] = "droneLoad"; s["ts"] = Jobs.Now(); Events.Publish(s, false);
        }

        public static void Load(string com)
        {
            com = (com ?? "").Trim();
            if (!Good(Image)) throw new Exception("This copy of CommsUnit doesn't have the receiver's program in it. Use one from the GitHub releases page.");
            if (!Boards().Any(p => Convert.ToString(p["port"]) == com)) throw new Exception("There's no ESP32-S3 board on " + com + " now. Plug it in by the port marked USB.");
            lock (gate) { if (busy) throw new Exception("A board is already being loaded."); busy = true; port = com; }
            Say("busy", "Connecting to the board…", 0);
            new Thread(() => { try { Run(com); } finally { lock (gate) busy = false; } }) { IsBackground = true, Name = "drone-board" }.Start();
        }
        static void Run(string com)
        {
            try
            {
                Drones.Hold(true); Thread.Sleep(1500);   // time for the receiver's own connection to close
                try { using (var l = new Link(com)) Write(l, Image); }
                catch { Drones.Hold(false); throw; }
                Log.Write("Drones: receiver program loaded on " + com);
                Say("busy", "Loaded and checked. Starting the board…", 100);
                Thread.Sleep(1500);
                var was = DateTime.UtcNow; string src = Drones.Source;
                Drones.Hold(false); Drones.Configure(com, Drones.SavedUrl, src == "list" || src == "both" ? "both" : "usb");
                for (int i = 0; i < 100 && !(Drones.UsbState == "connected" && Drones.UsbLast > was); i++) Thread.Sleep(200);
                if (Drones.UsbState == "connected" && Drones.UsbLast > was) Say("done", "The receiver works and is listening on " + com + ".", 100);
                else Say("done", "The program is loaded and checked. Now press RESET on the board, or unplug it and plug it back in. If its COM port changes, choose the new one here.", 100);
            }
            catch (Exception ex)
            {
                Log.Write("Drones: loading the receiver on " + com + " failed: " + ex.Message);
                Say("error", ex is UnauthorizedAccessException ? com + " is in use by another program. Close it and try again." : ex is Told ? ex.Message
                    : "The connection to the board was lost (" + ex.Message.TrimEnd('.') + "). Plug it in again and try once more. A board that's only partly loaded can always be loaded again.", 0);
            }
        }

        class Told : Exception { public Told(string m) : base(m) { } }

        static void Write(Link l, byte[] img)
        {
            l.Connect();
            byte[] d; l.Command(0x14, new byte[0], 0, 3000, out d);   // GET_SECURITY_INFO: flags, encryption count, 7 key uses, chip, version
            if (d.Length < 20 || U32(d, 12) != 9) throw new Told("That board isn't an ESP32-S3, so the receiver's program won't run on it. Nothing on it was changed.");
            bool crypt = false; for (int b = d[4]; b != 0; b >>= 1) if ((b & 1) != 0) crypt = !crypt;
            if ((U32(d, 0) & 1) != 0 || crypt) throw new Told("That board is locked by its maker and only runs their programs. Nothing on it was changed.");
            l.QuietWatchdogs();
            l.Do("reach the board's memory", 0x0D, Pack(0, 0), 0, 3000);                                                    // SPI_ATTACH
            l.Do("reach the board's memory", 0x0B, Pack(0, 0x400000, 0x10000, 0x1000, 0x100, 0xFFFF), 0, 3000);             // SPI_SET_PARAMS

            int blocks = (img.Length + Block - 1) / Block;
            Say("busy", "Clearing the board…", 2);
            l.Do("clear the board", 0x02, Pack((uint)img.Length, (uint)blocks, Block, 0, 0), 0, 90000);                     // FLASH_BEGIN
            for (int i = 0; i < blocks; i++)
            {
                var part = new byte[16 + Block]; Pack(Block, (uint)i, 0, 0).CopyTo(part, 0);
                uint sum = 0xEF;
                for (int k = 0; k < Block; k++) { int at = i * Block + k; byte v = at < img.Length ? img[at] : (byte)0xFF; part[16 + k] = v; sum ^= v; }
                l.Do("write to the board", 0x03, part, sum, 10000);                                                         // FLASH_DATA
                int p = 5 + 90 * (i + 1) / blocks; if (p % 2 == 1 || i == blocks - 1) Say("busy", "Loading the program…", p);
            }
            Say("busy", "Checking it…", 97);
            var r = l.Do("check the board", 0x13, Pack(0, (uint)img.Length, 0, 0), 0, 30000);                               // SPI_FLASH_MD5
            string want; using (var md5 = System.Security.Cryptography.MD5.Create()) want = string.Concat(md5.ComputeHash(img).Select(x => x.ToString("x2")));
            if (r.Length < 32 || Encoding.ASCII.GetString(r, 0, 32).ToLowerInvariant() != want) throw new Told("What's on the board doesn't match the program. Try again; if it happens twice, try another USB cable or port.");
            l.Start();
        }
        static uint U32(byte[] b, int i) { return BitConverter.ToUInt32(b, i); }
        static byte[] Pack(params uint[] v) { return v.SelectMany(BitConverter.GetBytes).ToArray(); }

        // One request at a time, each answered. Packets are framed as in SLIP: C0 at each end, DB DC for C0, DB DD for DB.
        class Link : IDisposable
        {
            readonly string com; System.IO.Ports.SerialPort sp; TcpClient tc;
            readonly byte[] buf = new byte[4096]; int have, next;
            public Link(string com) { this.com = com; Open(); }
            void Open()
            {
                have = next = 0;
                if (Devices.Fake && com.StartsWith("tcp:")) { var hp = com.Substring(4).Split(':'); tc = new TcpClient { NoDelay = true }; tc.Connect(hp[0], int.Parse(hp[1])); return; }   // tests
                sp = new System.IO.Ports.SerialPort(com, 115200) { DtrEnable = false, RtsEnable = false, ReadTimeout = 50, WriteTimeout = 5000, ReadBufferSize = 65536 };
                try { sp.Open(); } catch { sp.Dispose(); sp = null; throw; }
            }
            public void Dispose() { try { if (sp != null) sp.Dispose(); } catch (Exception qx) { Noticed.Note(qx); } try { if (tc != null) tc.Close(); } catch (Exception qx) { Noticed.Note(qx); } sp = null; tc = null; }

            void Lines(bool dtr, bool rts, int ms) { sp.DtrEnable = dtr; sp.RtsEnable = rts; Thread.Sleep(ms); }   // Windows passes DTR on when RTS is set, so RTS is always set last
            // Restart into the loader: on this USB port, DTR stands for the BOOT button and RTS for RESET.
            void ToLoader()
            {
                if (sp == null) return;
                Lines(false, false, 100); Lines(true, false, 100); Lines(true, true, 0); Lines(false, true, 100); Lines(false, false, 100);
                sp.DiscardInBuffer(); have = next = 0;
            }
            public void Connect()
            {
                var hello = new byte[36]; hello[0] = 7; hello[1] = 7; hello[2] = 0x12; hello[3] = 0x20; for (int i = 4; i < 36; i++) hello[i] = 0x55;
                for (int tryN = 0; tryN < 6; tryN++)
                {
                    try
                    {
                        if (sp == null && tc == null) Open();
                        // Every other time without the restart, for a board already put in its loader by hand.
                        if (tryN % 2 == 0) ToLoader();
                        for (int i = 0; i < 5; i++) { byte[] d; if (Ask(0x08, hello, 0, 150, out d) != null) { Thread.Sleep(50); while (Packet(Mono.Utc.AddMilliseconds(50)) != null) { } return; } }
                    }
                    catch (UnauthorizedAccessException) { if (tryN == 0) throw; Dispose(); Thread.Sleep(700); }
                    catch (Exception) { if (tryN == 5) throw; Dispose(); Thread.Sleep(700); }   // the port can go away for a moment when the board restarts
                }
                throw new Told("The board doesn't answer. Hold its BOOT button, press and release RESET, let go of BOOT, then press Load again.");
            }
            // The chip's own watchdogs aren't reset by a USB restart and could stop the loading halfway.
            public void QuietWatchdogs()
            {
                Set(0x600080B0, 0x50D83AA1); Set(0x60008098, 0); Set(0x600080B0, 0);
                Set(0x600080B8, 0x8F1D312A); Set(0x600080B4, Get(0x600080B4) | 0x80000000); Set(0x600080B8, 0);
            }
            public void Start()
            {
                try { Do("start the board", 0x09, Pack(0x6000812C, 0, 1, 0), 0, 1000); } catch (Told) { }   // don't go back to the loader
                if (sp != null) { Lines(false, true, 200); Lines(false, false, 200); }
            }
            void Set(uint reg, uint v) { Do("prepare the board", 0x09, Pack(reg, v, 0xFFFFFFFF, 0), 0, 1000); }
            uint Get(uint reg) { byte[] d; return Command(0x0A, Pack(reg), 0, 1000, out d); }

            public byte[] Do(string what, byte op, byte[] data, uint sum, int ms)
            {
                byte[] d; var v = Ask(op, data, sum, ms, out d);
                if (v == null) throw new Told("Couldn't " + what + ": it stopped answering. Plug it in again and try once more.");
                int st = d.Length >= 34 ? 32 : 0;   // the check's answer comes before its result
                if (d.Length > st && d[st] != 0) throw new Told("Couldn't " + what + " (error " + (d.Length > st + 1 ? d[st + 1] : 0) + "). Plug it in again and try once more.");
                return d;
            }
            public uint Command(byte op, byte[] data, uint sum, int ms, out byte[] d)
            {
                var v = Ask(op, data, sum, ms, out d); if (v == null) throw new Told("The board stopped answering. Plug it in again and try once more."); return v.Value;
            }
            uint? Ask(byte op, byte[] data, uint sum, int ms, out byte[] d)
            {
                var o = new List<byte>(data.Length + 64) { 0xC0 };
                var head = new byte[] { 0, op, (byte)data.Length, (byte)(data.Length >> 8) };
                foreach (var x in head.Concat(BitConverter.GetBytes(sum)).Concat(data)) { if (x == 0xC0) { o.Add(0xDB); o.Add(0xDC); } else if (x == 0xDB) { o.Add(0xDB); o.Add(0xDD); } else o.Add(x); }
                o.Add(0xC0); var raw = o.ToArray();
                if (sp != null) sp.Write(raw, 0, raw.Length); else tc.GetStream().Write(raw, 0, raw.Length);
                var end = Mono.Utc.AddMilliseconds(ms);
                for (; ; )
                {
                    var p = Packet(end); d = new byte[0]; if (p == null) return null;
                    if (p.Length < 8 || p[0] != 1 || p[1] != op) continue;   // the start-up text, or a late answer to something else
                    d = p.Skip(8).ToArray(); return U32(p, 4);
                }
            }
            byte[] Packet(DateTime end)
            {
                List<byte> p = null; bool esc = false;
                for (; ; )
                {
                    int c = Byte(end); if (c < 0) return null;
                    if (c == 0xC0) { if (p != null && p.Count > 0) return p.ToArray(); p = new List<byte>(); esc = false; continue; }
                    if (p == null) continue;
                    if (esc) { p.Add(c == 0xDC ? (byte)0xC0 : c == 0xDD ? (byte)0xDB : (byte)c); esc = false; } else if (c == 0xDB) esc = true; else p.Add((byte)c);
                }
            }
            int Byte(DateTime end)
            {
                while (next >= have)
                {
                    next = have = 0;
                    if (sp != null) { try { have = sp.Read(buf, 0, buf.Length); } catch (TimeoutException) { } }
                    else if (tc.Client.Poll(20000, SelectMode.SelectRead)) { have = tc.GetStream().Read(buf, 0, buf.Length); if (have == 0) throw new Exception("unplugged"); }
                    if (have == 0 && Mono.Utc > end) return -1;
                }
                return buf[next++];
            }
        }
    }

    // ---------------------------------------------------------------- Drones: the Remote ID that drones broadcast (ASTM F3411)
    // Receive only. Two sources feed one list, so a drone heard by both shows once and its newest position wins:
    //   - a Remote ID receiver board on a COM port, which passes on each broadcast as a line of text for us to decode
    //   - a list of drones on your network, read once a second as JSON
    // Nobody checks Remote ID: everything here is what the sender says about itself, so treat it all as untrusted text.
    // Where the pilot is stays in this window: it isn't in the shared map, the Roku, history, recordings, links or APRS.
    static class Drones
    {
        public class Drone
        {
            public string Id = "", IdKind = "", Type = "", Status = "", Operator = "", Note = "", HeightFrom = "", PilotKind = "";
            public double Lat = double.NaN, Lon = double.NaN, PilotLat = double.NaN, PilotLon = double.NaN;
            public double? Alt, Height, Speed, Track, Climb;   // feet, feet, knots, degrees, feet a minute
            public int? Signal;
            public DateTime PosTime = DateTime.MinValue, Seen = DateTime.MinValue;
            public Dictionary<string, DateTime> Heard = new Dictionary<string, DateTime>();   // source -> when
            public bool Lost, Dirty, Out;   // Out: heard here, and not told to the linked units yet
        }
        // One radio address and what it has said so far: over Bluetooth a drone sends its facts one message at a time.
        class Sender { public DateTime First, Seen; public string[] Ids = new string[5]; public Drone Said = new Drone(); public string Key; }

        const int LostSec = 15, GoneSec = 120, NoIdSec = 10, MaxDrones = 300, MaxSenders = 500;
        const double Feet = 3.28084, Knots = 1.943844;
        public const string Usb = "USB receiver", Net1 = "Network list";
        static readonly string[] IdKinds = { "", "serial", "registration", "utm", "session" };
        static readonly string[] Types = { "", "Airplane", "Helicopter or multirotor", "Gyroplane", "Hybrid lift (VTOL)", "Ornithopter", "Glider", "Kite", "Free balloon", "Captive balloon", "Airship", "Parachute", "Rocket", "Tethered", "Ground obstacle", "Other" };
        static readonly string[] States = { "", "ground", "airborne", "emergency", "failure" };
        static readonly string[] PilotKinds = { "takeoff", "live", "fixed" };

        static readonly object gate = new object();
        static readonly Dictionary<string, Drone> list = new Dictionary<string, Drone>();
        static readonly Dictionary<string, Sender> senders = new Dictionary<string, Sender>();
        static readonly List<string> dropped = new List<string>();
        static Timer pub; static int gen;
        public static string UsbState = "off", UsbDetail = "", NetState = "off", NetDetail = "";
        public static DateTime UsbLast = DateTime.MinValue, NetLast = DateTime.MinValue;

        // Where drones come from (3.54.0): list, usb, both or off. Not saved before 3.54.0: then it's whatever was filled in.
        static string SavedCom { get { return (Settings.Get("droneCom") ?? "").Trim(); } }
        public static string SavedUrl { get { return (Settings.Get("droneUrl") ?? "").Trim(); } }
        static string From(string com, string url) { return com != "" && url != "" ? "both" : com != "" ? "usb" : url != "" ? "list" : "off"; }
        public static string Source { get { string s = Settings.Get("droneSource"); return s == "list" || s == "usb" || s == "both" || s == "off" ? s : From(SavedCom, SavedUrl); } }
        // What's in use now; Off or the other choice keeps what was filled in, for next time.
        public static string Com { get { string s = Source; return s == "usb" || s == "both" ? SavedCom : ""; } }
        public static string Url { get { string s = Source; return s == "list" || s == "both" ? SavedUrl : ""; } }
        public static bool On { get { return Com != "" || Url != ""; } }

        public static void AutoStart() { if (pub == null) pub = new Timer(_ => { try { Publish(); } catch (Exception ex) { Log.Write("Drones: " + ex.Message); } }, null, 1000, 1000); Restart(); }
        public static void Configure(string com, string url, string source)
        {
            url = (url ?? "").Trim(); com = (com ?? "").Trim();
            if (source != "list" && source != "usb" && source != "both" && source != "off") source = From(com, url);
            if ((source == "usb" || source == "both") && com == "") throw new Exception("Choose the port your Remote ID receiver is on.");
            if ((source == "list" || source == "both") && url == "") throw new Exception("Type the drone list's address, or press Find Sky Harbor.");
            if (url != "")
            {
                if (!url.Contains("://")) url = "http://" + url;
                Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) throw new Exception("The drone list address must start with http:// or https://.");
            }
            Settings.Set("droneCom", com); Settings.Set("droneUrl", url); Settings.Set("droneSource", source);
            Restart();
        }
        static volatile bool held;
        // Let go of the receiver's port while DroneBoard loads its program, and take it back afterwards.
        public static void Hold(bool on) { held = on; Restart(); }
        public static void Restart()
        {
            int g; string com = held ? "" : Com, url = Url;
            lock (gate) { g = ++gen; dropped.AddRange(list.Keys); list.Clear(); senders.Clear(); }
            Stamp();
            SetUsb(com == "" ? "off" : "connecting", com); SetNet(url == "" ? "off" : "connecting", url);
            if (com != "") new Thread(() => UsbLoop(g, com)) { IsBackground = true, Name = "drones-usb" }.Start();
            if (url != "") new Thread(() => NetLoop(g, url)) { IsBackground = true, Name = "drones-net" }.Start();
        }
        static long at;   // when the status last changed, so a page can tell an old answer from a newer one
        static void Stamp() { at = Math.Max(at + 1, Jobs.Now()); }
        static void SetUsb(string st, string d) { bool ch = UsbState != st || UsbDetail != d; if (ch) Stamp(); UsbState = st; UsbDetail = d; if (ch) Changed(); }
        static void SetNet(string st, string d) { bool ch = NetState != st || NetDetail != d; if (ch) Stamp(); NetState = st; NetDetail = d; if (ch) Changed(); }
        static void Changed() { var s = Status(); s["type"] = "droneStatus"; s["ts"] = Jobs.Now(); Events.Publish(s, true); }
        public static Dictionary<string, object> Status()
        {
            return new Dictionary<string, object> { { "at", at }, { "on", On }, { "source", Source }, { "com", Com }, { "url", Url }, { "savedCom", SavedCom }, { "savedUrl", SavedUrl }, { "usbState", UsbState }, { "usbDetail", UsbDetail }, { "netState", NetState }, { "netDetail", NetDetail } };
        }

        // ---- the USB receiver. Text lines: "RID1,<W, B or L>,<address>,<signal in dBm>,<hex>" for each broadcast heard
        // (W: a Wi-Fi frame; B and L: Bluetooth advertising data), and "RIDHB,..." every few seconds to say it's working.
        static void UsbLoop(int g, string com)
        {
            string told = "";
            while (g == gen)
            {
                try
                {
                    using (var port = new UsbPort(com))
                    {
                        DateTime good = Mono.Utc; var line = new StringBuilder(); var buf = new byte[4096];
                        while (g == gen)
                        {
                            int n = port.Read(buf);
                            for (int i = 0; i < n; i++)
                            {
                                if (buf[i] != 10) { if (line.Length < 8192) line.Append((char)buf[i]); continue; }
                                if (Line(line.ToString().Trim())) { good = Mono.Utc; UsbLast = DateTime.UtcNow; told = ""; SetUsb("connected", com); }
                                line.Length = 0;
                            }
                            if ((Mono.Utc - good).TotalSeconds > 20) SetUsb("error", com + " is open, but no Remote ID data comes from it. Is it the right port, and does the board have its Remote ID program?");
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (g != gen) break;
                    string msg = ex is UnauthorizedAccessException ? com + " is in use by another program" : com + ": " + ex.Message;
                    if (msg != told) { Log.Write("Drones: " + msg); told = msg; }
                    SetUsb("error", msg);
                }
                for (int i = 0; i < 50 && g == gen; i++) Thread.Sleep(100);
            }
        }
        // DTR on and RTS off: on an ESP32's own USB port, RTS on with DTR off restarts the board.
        class UsbPort : IDisposable
        {
            readonly System.IO.Ports.SerialPort sp; readonly TcpClient tc;
            public UsbPort(string com)
            {
                if (Devices.Fake && com.StartsWith("tcp:")) { var hp = com.Substring(4).Split(':'); tc = new TcpClient(); tc.Connect(hp[0], int.Parse(hp[1])); tc.ReceiveTimeout = 500; return; }   // tests
                sp = new System.IO.Ports.SerialPort(com, 115200) { DtrEnable = true, RtsEnable = false, ReadTimeout = 500, ReadBufferSize = 65536 };
                try { sp.Open(); } catch { sp.Dispose(); throw; }
            }
            public int Read(byte[] b)
            {
                if (sp != null) { try { return sp.Read(b, 0, b.Length); } catch (TimeoutException) { return 0; } }
                if (!tc.Client.Poll(500000, SelectMode.SelectRead)) return 0;
                int n = tc.GetStream().Read(b, 0, b.Length); if (n == 0) throw new Exception("unplugged"); return n;
            }
            public void Dispose() { try { if (sp != null) sp.Dispose(); if (tc != null) tc.Close(); } catch (Exception qx) { Noticed.Note(qx); } }
        }
        public static bool Line(string s)
        {
            if (s.StartsWith("RIDHB,")) return true;
            var f = s.Split(','); int dbm;
            if (f.Length != 5 || f[0] != "RID1" || !int.TryParse(f[3], out dbm)) return false;
            var b = Unhex(f[4]); if (b == null) return false;
            string from = f[2].ToUpperInvariant();
            var msg = f[1] == "W" ? FromWifi(b, ref from) : f[1] == "B" || f[1] == "L" ? FromBluetooth(b) : null;
            return msg != null && Broadcast(from, msg, dbm, DateTime.UtcNow);
        }
        static byte[] Unhex(string h)
        {
            if (h.Length == 0 || h.Length % 2 != 0) return null;
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++) if (!byte.TryParse(h.Substring(i * 2, 2), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out b[i])) return null;
            return b;
        }
        static bool At(byte[] b, int i, params byte[] want) { if (i + want.Length > b.Length) return false; for (int k = 0; k < want.Length; k++) if (b[i + k] != want[k]) return false; return true; }
        static byte[] Cut(byte[] b, int from, int to) { if (from >= to || to > b.Length) return null; var r = new byte[to - from]; Buffer.BlockCopy(b, from, r, 0, r.Length); return r; }

        // Bluetooth: service data (0x16) for UUID FFFA, application 0x0D, a counter, then the message.
        static byte[] FromBluetooth(byte[] ad)
        {
            for (int i = 0; i + 1 < ad.Length && ad[i] > 0; i += ad[i] + 1)
                if (At(ad, i + 1, 0x16, 0xFA, 0xFF, 0x0D)) return Cut(ad, i + 6, Math.Min(ad.Length, i + 1 + ad[i]));
            return null;
        }
        // Wi-Fi: a beacon with the ASTM vendor element (FA-0B-BC, type 0x0D), or a NAN service discovery frame.
        static byte[] FromWifi(byte[] fr, ref string from)
        {
            if (fr.Length < 36) return null;
            from = string.Join(":", fr.Skip(10).Take(6).Select(x => x.ToString("X2")));   // the frame's own sender address
            if (fr[0] == 0x80)
            {
                for (int i = 36; i + 1 < fr.Length; i += 2 + fr[i + 1])
                    if (fr[i] == 0xDD && At(fr, i + 2, 0xFA, 0x0B, 0xBC, 0x0D)) return Cut(fr, i + 7, Math.Min(fr.Length, i + 2 + fr[i + 1]));
            }
            else if (fr[0] == 0xD0 && At(fr, 24, 0x04, 0x09, 0x50, 0x6F, 0x9A, 0x13))
            {
                for (int i = 30; i + 3 <= fr.Length; i += 3 + BitConverter.ToUInt16(fr, i + 1))
                {
                    // Service descriptor (3): 6 bytes of service ID (org.opendroneid.remoteid), instance, requestor, control, info length, info
                    if (fr[i] != 3 || !At(fr, i + 3, 0x88, 0x69, 0x19, 0x9D, 0x92, 0x09) || i + 13 > fr.Length || fr[i + 11] != 0x10) continue;
                    return Cut(fr, i + 14, Math.Min(fr.Length, i + 13 + fr[i + 12]));
                }
            }
            return null;
        }

        // ---- the messages: 25 bytes each, alone or up to nine in a pack
        static bool Broadcast(string from, byte[] p, int dbm, DateTime now)
        {
            int count = 1, start = 0;
            if (p.Length > 3 && p[0] >> 4 == 0xF) { if (p[1] != 25 || p[2] < 1 || p[2] > 9) return false; count = p[2]; start = 3; }
            if (p.Length < start + 25 * count) return false;
            lock (gate)
            {
                Sender s;
                if (!senders.TryGetValue(from, out s))
                {
                    if (senders.Count >= MaxSenders) return false;   // a flood of made-up drones can't fill the memory
                    senders[from] = s = new Sender { First = now };
                }
                bool any = false;
                for (int i = 0; i < count; i++) any |= Message(s, p, start + 25 * i, now);
                if (!any) return false;
                s.Seen = s.Said.Seen = now; s.Said.Signal = dbm; s.Said.Heard[Usb] = now;
                Name(from, s, now);
                return true;
            }
        }
        // A drone goes by its serial number if it sends one. Until any ID arrives it waits a little, then goes by its radio address.
        static void Name(string from, Sender s, DateTime now)
        {
            int k = Array.FindIndex(s.Ids, x => !string.IsNullOrEmpty(x));
            if (k < 0 && (now - s.First).TotalSeconds < NoIdSec) return;
            s.Said.Id = k > 0 ? s.Ids[k] : "mac:" + from; s.Said.IdKind = k > 0 ? IdKinds[k] : "";
            if (s.Key != null && s.Key != s.Said.Id && !senders.Values.Any(o => o != s && o.Key == s.Key)) { Geofences.Renamed("dr:" + s.Key, "dr:" + s.Said.Id); lock (renamed) renamed.Add(s.Key); Drop(s.Key); }
            s.Key = s.Said.Id; Merge(s.Said);
        }
        static bool Message(Sender s, byte[] b, int o, DateTime now)
        {
            var d = s.Said;
            switch (b[o] >> 4)
            {
                case 0:   // who it is
                    {
                        int kind = b[o + 1] >> 4, type = b[o + 1] & 15; if (kind < 1 || kind > 4) return false;
                        string id = kind <= 2 ? Text(b, o + 2, 20) : BitConverter.ToString(b, o + 2, 20).Replace("-", "");
                        if (kind > 2) while (id.EndsWith("00")) id = id.Substring(0, id.Length - 2);
                        id = CleanId(id); if (id == "") return false;
                        s.Ids[kind] = id; if (type > 0) d.Type = Types[type]; return true;
                    }
                case 1:   // where it is
                    {
                        int fl = b[o + 1], st = fl >> 4; double la = BitConverter.ToInt32(b, o + 5) / 1e7, lo = BitConverter.ToInt32(b, o + 9) / 1e7;
                        d.Status = st < States.Length ? States[st] : "";
                        if (!Real(la, lo)) return true;
                        d.Lat = la; d.Lon = lo; d.PosTime = now;
                        int dir = b[o + 2] + ((fl & 2) != 0 ? 180 : 0); d.Track = dir <= 360 ? (double?)(dir % 360) : null;
                        bool fast = (fl & 1) != 0; d.Speed = fast && b[o + 3] == 255 ? (double?)null : (fast ? 63.75 + b[o + 3] * 0.75 : b[o + 3] * 0.25) * Knots;
                        int v = (sbyte)b[o + 4]; d.Climb = v == 126 ? (double?)null : v * 0.5 * Feet * 60;
                        d.Alt = Altitude(b, o + 15); d.Height = Altitude(b, o + 17); d.HeightFrom = (fl & 4) != 0 ? "ground" : "takeoff";
                        return true;
                    }
                case 3: d.Note = Text(b, o + 2, 23); return true;       // a few words from the operator
                case 4:   // where the pilot is, or where it took off
                    {
                        double la = BitConverter.ToInt32(b, o + 2) / 1e7, lo = BitConverter.ToInt32(b, o + 6) / 1e7; int k = b[o + 1] & 3;
                        if (!Real(la, lo) || k > 2) return false;
                        d.PilotLat = la; d.PilotLon = lo; d.PilotKind = PilotKinds[k]; return true;
                    }
                case 5: d.Operator = Text(b, o + 2, 20); return true;
                default: return false;   // 2 is a signature, which isn't checked
            }
        }
        static bool Real(double la, double lo) { return !double.IsNaN(la) && !double.IsNaN(lo) && Math.Abs(la) <= 90 && Math.Abs(lo) <= 180 && (la != 0 || lo != 0); }
        static double? Altitude(byte[] b, int o) { int v = BitConverter.ToUInt16(b, o); return v == 0 ? (double?)null : (v * 0.5 - 1000) * Feet; }
        static string Text(byte[] b, int o, int n) { var sb = new StringBuilder(); for (int i = o; i < o + n && b[i] != 0; i++) if (b[i] >= 32 && b[i] < 127) sb.Append((char)b[i]); return sb.ToString().Trim(); }
        static string Clean(string s, int max) { s = new string((s ?? "").Where(c => c >= 32 && c != 127).ToArray()).Trim(); return s.Length > max ? s.Substring(0, max) : s; }
        static string CleanId(string s) { s = new string((s ?? "").Where(c => c < 127 && (char.IsLetterOrDigit(c) || "-_.:/".IndexOf(c) >= 0)).ToArray()); return s.Length > 48 ? s.Substring(0, 48) : s; }

        // ---- a list on the network: {"ts":<ms>, "drones":[{"id","idt","ua","lat","lon","alt","hgt","hgtRef","spd","trk","vr","status","pilot":{"lat","lon","kind"},"op","desc","ts"}]}
        // Altitudes in feet, speed in knots, climb in feet a minute.
        static void NetLoop(int g, string url)
        {
            int fails = 0;
            while (g == gen)
            {
                try
                {
                    int n = ReadList(Fetch(url)); if (g != gen) break;
                    fails = 0; NetLast = DateTime.UtcNow; SetNet("connected", n + " drone" + (n == 1 ? "" : "s") + " on it");
                }
                catch (Exception ex)
                {
                    if (g != gen) break;
                    var we = ex as WebException; var hr = we != null ? we.Response as HttpWebResponse : null;
                    string msg = hr != null ? "it answered " + (int)hr.StatusCode + " " + hr.StatusDescription + " (check the address)" : we != null && we.Status == WebExceptionStatus.Timeout ? "no answer" : ex is ArgumentException ? "that address isn't a drone list" : ex.Message;
                    if (fails++ % 60 == 0) Log.Write("Drones: " + url + ": " + msg);
                    SetNet("error", msg);
                }
                int wait = fails == 0 ? 1000 : Math.Min(2000 * fails, 15000);
                for (int i = 0; i < wait / 100 && g == gen; i++) Thread.Sleep(100);
            }
        }
        // 3.52.0: looks for a Pi SkyHarbor Feeder's drone list at the address typed and at the receivers CommsUnit already uses.
        public static List<string> Receivers(string typed)
        {
            var hosts = new List<string>(); Action<string> add = h => { h = (h ?? "").Trim(); if (h != "" && !hosts.Contains(h, StringComparer.OrdinalIgnoreCase)) hosts.Add(h); };
            typed = (typed ?? "").Trim(); if (typed != "") { Uri u; if (Uri.TryCreate(typed.Contains("://") ? typed : "http://" + typed, UriKind.Absolute, out u)) add(u.Host); }
            if (Adsb.Source != "sdr" && Adsb.Source != "off") add(Settings.Get("adsbHost"));
            foreach (var f in Adsb.Feeds.Snapshot(true).Cast<Dictionary<string, object>>()) { Uri u; add(Convert.ToString(f["host"])); if (Uri.TryCreate(Convert.ToString(f["url"]), UriKind.Absolute, out u)) add(u.Host); }
            if (Ais.Source != "sdr" && Ais.Source != "off") add(Settings.Get("aisHost"));
            hosts.RemoveAll(h => !Adsb.Feeds.IsLocal(h) && !typed.Contains(h));   // only this network, and what was typed
            return hosts;
        }
        static string PiUrl(string host) { return "http://" + (host.Contains(":") && !host.StartsWith("[") ? "[" + host + "]" : host) + ":" + (Settings.Get("skyharborPort") ?? "8095") + "/map.json"; }
        // The whole reply of a Pi SkyHarbor Feeder at this address, or null.
        public static Dictionary<string, object> PiMap(string host) { return Program.Json.DeserializeObject(Fetch(PiUrl(host))) as Dictionary<string, object>; }
        public static Dictionary<string, object> FindList(string typed)
        {
            var hosts = Receivers(typed); typed = (typed ?? "").Trim();
            if (hosts.Count == 0) throw new Exception("Type the Pi's address in the box first, for example 192.168.1.50.");
            var found = new Dictionary<string, object>[hosts.Count]; var th = new List<Thread>();
            for (int i = 0; i < hosts.Count; i++)
            {
                int n = i; string url = "http://" + (hosts[n].Contains(":") && !hosts[n].StartsWith("[") ? "[" + hosts[n] + "]" : hosts[n]) + ":" + (Settings.Get("skyharborPort") ?? "8095") + "/map.json";
                var t = new Thread(() =>
                {
                    try
                    {
                        var d = Program.Json.DeserializeObject(Fetch(url)) as Dictionary<string, object>; if (d == null || !d.ContainsKey("aircraft")) return;
                        object on; bool has = d.TryGetValue("drones_on", out on) && on is bool && (bool)on;
                        found[n] = new Dictionary<string, object> { { "url", url }, { "host", hosts[n] }, { "on", has }, { "old", !d.ContainsKey("ts") } };
                    }
                    catch (Exception qx) { Noticed.Note(qx); }
                }) { IsBackground = true };
                t.Start(); th.Add(t);
            }
            foreach (var t in th) t.Join(12000);
            return found.Where(x => x != null).OrderByDescending(x => (bool)x["on"]).FirstOrDefault() ?? new Dictionary<string, object> { { "url", "" }, { "tried", string.Join(", ", hosts) } };
        }
        static string Fetch(string url)
        {
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.Timeout = 5000; q.ReadWriteTimeout = 5000; q.UserAgent = "CommsUnit"; q.Accept = "application/json"; q.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (Adsb.Feeds.IsLocal(q.RequestUri.Host)) q.Proxy = null;
            using (var r = (HttpWebResponse)q.GetResponse()) using (var rd = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
            {
                var sb = new StringBuilder(); var c = new char[32768]; int n;
                while ((n = rd.Read(c, 0, c.Length)) > 0) { sb.Append(c, 0, n); if (sb.Length > 16000000) throw new Exception("the list is too long"); }
                return sb.ToString();
            }
        }
        static double? Num(Dictionary<string, object> d, string k)
        {
            object v; double x; if (d == null || !d.TryGetValue(k, out v) || v == null || v is bool) return null;
            return double.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x) && !double.IsNaN(x) && Math.Abs(x) < 1e15 ? (double?)x : null;
        }
        static string Str(Dictionary<string, object> d, string k, int max) { object v; return d.TryGetValue(k, out v) && v is string ? Clean((string)v, max) : ""; }
        public static int ReadList(string json)
        {
            return ReadList(Program.Json.DeserializeObject(json) as Dictionary<string, object>, null);
        }
        // station: from that linked unit. Each drone then says which units heard it ("hb").
        static int ReadList(Dictionary<string, object> root, string station)
        {
            object o;
            if (root == null || !root.TryGetValue("drones", out o) || !(o is System.Collections.IEnumerable) || o is string) throw new ArgumentException("no drones in it");
            double? sent = Num(root, "ts"); var now = DateTime.UtcNow; int n = 0;
            var listed = new HashSet<string>(((System.Collections.IEnumerable)o).Cast<object>().OfType<Dictionary<string, object>>().Select(x => CleanId(Str(x, "id", 80))));
            foreach (var x in ((System.Collections.IEnumerable)o).Cast<object>().OfType<Dictionary<string, object>>())
            {
                double? la = Num(x, "lat"), lo = Num(x, "lon"), at = Num(x, "ts"); string id = CleanId(Str(x, "id", 80));
                if (id == "" || la == null || lo == null || !Real(la.Value, lo.Value)) continue;
                double age = sent != null && at != null ? Math.Max(0, (sent.Value - at.Value) / 1000) : 0;   // by the sender's own clock, so the two clocks needn't agree
                if (age > GoneSec) continue;
                string kind = Str(x, "idt", 20), st = Str(x, "status", 20);
                var d = new Drone { Id = id, IdKind = IdKinds.Contains(kind) ? kind : "", Type = Str(x, "ua", 40), Lat = la.Value, Lon = lo.Value, Alt = Num(x, "alt"), Height = Num(x, "hgt"), HeightFrom = Str(x, "hgtRef", 10) == "ground" ? "ground" : "takeoff",
                    Speed = Num(x, "spd"), Track = Num(x, "trk"), Climb = Num(x, "vr"), Status = st.EndsWith("failure") ? "failure" : States.Contains(st) ? st : "", Operator = Str(x, "op", 40), Note = Str(x, "desc", 40), PosTime = now.AddSeconds(-age), Seen = now.AddSeconds(-age) };
                object po; var p = x.TryGetValue("pilot", out po) ? po as Dictionary<string, object> : null;
                double? pa = Num(p, "lat"), pn = Num(p, "lon");
                if (pa != null && pn != null && Real(pa.Value, pn.Value)) { string pk = Str(p, "kind", 10); d.PilotLat = pa.Value; d.PilotLon = pn.Value; d.PilotKind = PilotKinds.Contains(pk) ? pk : "takeoff"; }
                object hb; if (age < LostSec) { if (station == null) d.Heard[Net1] = d.Seen; else if (x.TryGetValue("hb", out hb) && hb is System.Collections.IEnumerable) foreach (var h in ((System.Collections.IEnumerable)hb).Cast<object>().Take(8)) { string hn = Clean(Convert.ToString(h), 40); if (hn != "" && hn != Links.MyName) d.Heard[hn] = d.Seen; } }
                lock (gate) { if (station == null) Known(d, listed, now); Merge(d); }
                n++;
            }
            return n;
        }

        // 3.53.0: a list shows a drone by its radio address until its ID arrives, and doesn't say the two are one. When an address
        // leaves the list as an ID appears right where it was, it's the same drone.
        // ---- 3.80.0: linked units. The pilot goes along (Jamie, 2026-12-31). Never to APRS.
        static readonly List<string> renamed = new List<string>();
        public static List<string> GoneForLinks() { lock (renamed) { var r = renamed.Distinct().ToList(); renamed.Clear(); return r; } }
        public static List<Dictionary<string, object>> ForLinks(bool all)
        {
            var r = new List<Dictionary<string, object>>(); var now = DateTime.UtcNow;
            lock (gate)
                foreach (var d in list.Values)
                {
                    if (!all) { if (!d.Out) continue; d.Out = false; }
                    if (double.IsNaN(d.Lat) || (now - d.PosTime).TotalSeconds > GoneSec) continue;
                    var x = Ev(d); x.Remove("rssi"); x.Remove("from"); x.Remove("lost"); x.Remove("last"); x["age"] = Math.Round(Math.Max(0, (now - d.PosTime).TotalSeconds), 1);
                    x["hb"] = d.Heard.Where(h => (now - h.Value).TotalSeconds < LostSec).Select(h => h.Key == Usb || h.Key == Net1 ? Links.MyName : h.Key).Distinct().ToList(); r.Add(x);
                }
            return r;
        }
        public static void FromLink(List<Dictionary<string, object>> l, System.Collections.IEnumerable gone, string station)
        {
            foreach (var x in l) { x["ts"] = -(Num(x, "age") ?? 0) * 1000; }   // ReadList takes the difference between the list's time and the drone's
            ReadList(new Dictionary<string, object> { { "ts", 0 }, { "drones", l } }, station);
            if (gone != null && !(gone is string)) lock (gate) foreach (var g in gone) { Drone d; string id = Convert.ToString(g); if (list.TryGetValue(id, out d) && !d.Heard.ContainsKey(Usb)) Drop(id); }
        }
        static void Known(Drone d, HashSet<string> listed, DateTime now)
        {
            if (d.Id.StartsWith("mac:") || list.ContainsKey(d.Id)) return;
            double kLat = 111320, kLon = 111320 * Math.Cos(d.Lat * Math.PI / 180); Func<Drone, double> away = o => Math.Sqrt(Math.Pow((o.Lat - d.Lat) * kLat, 2) + Math.Pow((o.Lon - d.Lon) * kLon, 2));
            var was = list.Values.Where(o => o.Id.StartsWith("mac:") && !listed.Contains(o.Id) && !o.Heard.ContainsKey(Usb) && (now - o.PosTime).TotalSeconds < 10 && away(o) < 300).OrderBy(away).FirstOrDefault();
            if (was != null) { Geofences.Renamed("dr:" + was.Id, "dr:" + d.Id); Drop(was.Id); }
        }
        // ---- the one list
        static void Merge(Drone n)
        {
            Drone d;
            if (!list.TryGetValue(n.Id, out d))
            {
                if (n.PosTime == DateTime.MinValue || list.Count >= MaxDrones) return;
                list[n.Id] = d = new Drone { Id = n.Id }; dropped.Remove(n.Id);
            }
            if (n.IdKind != "") d.IdKind = n.IdKind; if (n.Type != "") d.Type = n.Type; if (n.Operator != "") d.Operator = n.Operator; if (n.Note != "") d.Note = n.Note;
            if (n.PilotKind != "" && (d.PilotKind == "" || n.Seen >= d.Seen)) { d.PilotLat = n.PilotLat; d.PilotLon = n.PilotLon; d.PilotKind = n.PilotKind; }
            foreach (var h in n.Heard) d.Heard[h.Key] = h.Value;
            if (n.Seen > d.Seen) d.Seen = n.Seen;
            if (n.Signal != null) d.Signal = n.Signal;
            if (n.PosTime > d.PosTime)   // these belong together, so they all come from the newest position
            {
                d.PosTime = n.PosTime; d.Lat = n.Lat; d.Lon = n.Lon; d.Alt = n.Alt; d.Height = n.Height; d.HeightFrom = n.HeightFrom;
                d.Speed = n.Speed; d.Track = n.Track; d.Climb = n.Climb; d.Status = n.Status;
            }
            d.Dirty = true; if (!Links.Relaying) d.Out = true;
        }
        static void Drop(string id) { if (list.Remove(id)) dropped.Add(id); }
        static double? R(double? v, int n) { return v == null ? null : (double?)Math.Round(v.Value, n); }
        static Dictionary<string, object> Ev(Drone d)
        {
            var now = DateTime.UtcNow;
            return new Dictionary<string, object> { { "id", d.Id }, { "idt", d.IdKind }, { "ua", d.Type }, { "lat", Math.Round(d.Lat, 6) }, { "lon", Math.Round(d.Lon, 6) }, { "alt", R(d.Alt, 0) }, { "hgt", R(d.Height, 0) }, { "hgtRef", d.HeightFrom },
                { "spd", R(d.Speed, 1) }, { "trk", R(d.Track, 0) }, { "vr", R(d.Climb, 0) }, { "status", d.Status }, { "op", d.Operator }, { "desc", d.Note }, { "rssi", d.Heard.ContainsKey(Usb) && (now - d.Heard[Usb]).TotalSeconds < LostSec ? (object)d.Signal : null },
                { "from", d.Heard.Where(h => (now - h.Value).TotalSeconds < LostSec).Select(h => h.Key).OrderBy(x => x).ToList() }, { "lost", d.Lost }, { "last", Jobs.Epoch(d.PosTime) },
                { "pilot", d.PilotKind == "" ? null : new Dictionary<string, object> { { "lat", Math.Round(d.PilotLat, 6) }, { "lon", Math.Round(d.PilotLon, 6) }, { "kind", d.PilotKind } } } };
        }
        public static List<object> Snapshot() { lock (gate) return list.Values.Select(d => (object)Ev(d)).ToList(); }
        // For geofences, the shared map and the Roku.
        public static List<Dictionary<string, object>> Items(bool fences)
        {
            var r = new List<Dictionary<string, object>>(); long now = Jobs.Now();
            lock (gate)
                foreach (var d in list.Values)
                {
                    if (d.Lost) continue;
                    int trk = d.Track == null ? -1 : (int)Math.Round(d.Track.Value); string name = d.Id.Replace("mac:", "");
                    var it = new Dictionary<string, object> { { "id", (fences ? "dr:" : "ac:dr-") + d.Id }, { "k", fences ? "d" : "a" }, { "name", fences ? name : Label(d.Id) }, { "lat", Math.Round(d.Lat, 6) }, { "lon", Math.Round(d.Lon, 6) },
                        { "crs", trk }, { "spd", d.Speed == null ? -1 : (int)Math.Round(d.Speed.Value * 1.852) }, { "alt", R(d.Alt, 0) }, { "st", "/" }, { "sc", "^" }, { "emerg", false }, { "ts", now }, { "last", Jobs.Epoch(d.PosTime) } };
                    if (!fences)
                    {
                        it["icon"] = "ac-drone-amber"; it["rot"] = Math.Max(0, trk);
                        it["e"] = new Dictionary<string, object> { { "hex", "dr-" + d.Id }, { "call", Label(d.Id) }, { "lat", it["lat"] }, { "lon", it["lon"] }, { "alt", R(d.Alt, 0) }, { "spd", R(d.Speed, 0) }, { "trk", trk < 0 ? (object)null : trk }, { "role", "" }, { "fam", "drone" }, { "kind", "drone" } };
                    }
                    r.Add(it);
                    // 3.80.0: the pilot too (Jamie, 2026-12-31), or where it took off. Never for geofences or APRS.
                    if (!fences && d.PilotKind != "") { var pl = new Dictionary<string, object> { { "id", "pilot:" + d.Id }, { "k", "s" }, { "pl", true }, { "name", (d.PilotKind == "takeoff" ? "Takeoff, " : "Pilot, ") + Label(d.Id) }, { "lat", Math.Round(d.PilotLat, 6) }, { "lon", Math.Round(d.PilotLon, 6) },
                        { "crs", -1 }, { "spd", -1 }, { "st", "/" }, { "sc", d.PilotKind == "takeoff" ? "/" : "[" }, { "src", "rf" }, { "ts", now }, { "last", Jobs.Epoch(d.PosTime) } }; MapIcons.ForSymbol(pl, "/", (string)pl["sc"], -1); r.Add(pl); }
                }
            return r;
        }
        public static string Label(string id) { id = id.Replace("mac:", ""); return "Drone " + (id.Length > 6 ? id.Substring(id.Length - 6) : id); }

        static void Publish()
        {
            var ch = new List<object>(); List<string> gone; var now = DateTime.UtcNow;
            lock (gate)
            {
                foreach (var s in senders.ToList())
                    if ((now - s.Value.Seen).TotalSeconds > 60) senders.Remove(s.Key);
                    else if (s.Value.Key == null) Name(s.Key, s.Value, now);   // it has waited long enough for an ID
                foreach (var d in list.Values.ToList())
                {
                    if (d.PosTime > now.AddSeconds(1)) d.PosTime = now; if (d.Seen > now.AddSeconds(1)) d.Seen = now;   // the clock was set back
                    double age = (now - d.PosTime).TotalSeconds;
                    if (age > GoneSec) { Drop(d.Id); continue; }
                    if (age > LostSec != d.Lost) { d.Lost = !d.Lost; d.Dirty = true; }
                    if (!d.Dirty) continue;
                    d.Dirty = false; ch.Add(Ev(d));
                    if (!d.Lost) History.Sample("dr:" + d.Id, Jobs.Now(), 5000, new Dictionary<string, object> { { "lat", Math.Round(d.Lat, 6) }, { "lon", Math.Round(d.Lon, 6) }, { "alt", R(d.Alt, 0) }, { "sog", R(d.Speed, 1) }, { "trk", R(d.Track, 0) } });
                }
                gone = dropped.Distinct().ToList(); dropped.Clear();
            }
            if (ch.Count > 0 || gone.Count > 0) Events.Publish(new Dictionary<string, object> { { "type", "drones" }, { "drones", ch }, { "gone", gone }, { "ts", Jobs.Now() } }, true);
        }
    }
}
