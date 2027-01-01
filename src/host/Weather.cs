// CommsUnit. Weather: Tempest station, radar, snow, lightning, warnings.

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
    // ---------------------------------------------------------------- Tempest weather station
    // The Tempest hub broadcasts its readings on the local network (UDP port 50222): a full observation every
    // minute, wind every 3 seconds, and lightning strikes as they happen. CommsUnit listens (no internet needed),
    // keeps 48 hours of history, and can send standard APRS weather reports by radio and/or APRS-IS.
    static class Tempest
    {
        static readonly object gate = new object();
        static UdpClient udp; static Thread th; static volatile int gen; static Timer timer;
        public static string State = "off", Detail = "";
        static double[] obs; static long obsAt;            // latest obs_st values and when (ms)
        static double rwSpeed = double.NaN, rwDir = double.NaN; static long rwAt;
        static readonly List<double[]> hist = new List<double[]>();   // [ms, temp C, rh, wind avg, gust, dir, station mb, rain mm (that minute), lux, uv, solar, strikes]
        static readonly List<double[]> strikes = new List<double[]>(); // [ms, km, energy, checked]: 1 NOAA has lightning nearby too, 0 it doesn't, -1 not known (yet)
        static string serial = "", hub = "", kindWas; static double battery = double.NaN;
        static long lastSent; public static long LastSent { get { return lastSent; } }
        public static string LastPacket = "";
        static string HistPath { get { return Path.Combine(Program.AppDataDir, "weather-history.json"); } }

        public static bool On { get { return Settings.Get("wxOn") == "true"; } }
        public static int Port { get { int p; return int.TryParse(Settings.Get("wxPort"), out p) && p > 0 ? p : 50222; } }
        static string Cfg(string k, string d) { var v = Settings.Get(k); return string.IsNullOrEmpty(v) ? d : v; }
        // The weather station goes out as its own station: its own callsign (your call with SSID 13 unless you set one)
        // and, if you set one, its own location (where the Tempest is mounted).
        public static string WxCall()
        {
            var c = Settings.Get("wxCall"); if (!string.IsNullOrEmpty(c)) return c.Trim().ToUpperInvariant();
            var me = Station.Call(); if (string.IsNullOrEmpty(me)) return "";
            int d = me.IndexOf('-'); return (d > 0 ? me.Substring(0, d) : me).ToUpperInvariant() + "-13";
        }
        public static Dictionary<string, object> WxPos()
        {
            double la, lo;
            if (Settings.Get("wxAtStation") != "false") return Station.Pos();   // 3.38: at the station unless you said it's somewhere else
            if (double.TryParse(Settings.Get("wxLat") ?? "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out la)
             && double.TryParse(Settings.Get("wxLon") ?? "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lo)
             && Math.Abs(la) <= 90 && Math.Abs(lo) <= 180 && !(la == 0 && lo == 0))
                return new Dictionary<string, object> { { "lat", la }, { "lon", lo } };
            return Station.Pos();
        }
        static double Num(string k, double d) { double v; return double.TryParse(Settings.Get(k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : d; }

        public static void Init()
        {
            try { if (File.Exists(HistPath)) foreach (System.Collections.ArrayList a in Program.Json.Deserialize<System.Collections.ArrayList>(File.ReadAllText(HistPath))) hist.Add(a.Cast<object>().Select(x => Convert.ToDouble(x)).ToArray()); } catch (Exception qx) { Noticed.Note(qx); }
            timer = new Timer(_ => Tick(), null, 30000, 30000);
            Apply();
        }
        public static void Apply()
        {
            int g = ++gen;
            try { if (udp != null) udp.Close(); } catch (Exception qx) { Noticed.Note(qx); } udp = null;
            WxStations.Stop(); if (kindWas != null && kindWas != WxStations.Kind) lock (gate) { obs = null; serial = hub = ""; battery = double.NaN; rwAt = 0; } kindWas = WxStations.Kind; if (!On) { Set("off", ""); return; }
            if (WxStations.Kind != "tempest") { lock (gate) { rwAt = 0; } WxStations.Start(); return; }   // 3.95.0
            th = new Thread(() => Listen(g)) { IsBackground = true, Name = "tempest" }; th.Start();
        }
        public static void Say(string st, string d) { if (st != State || d != Detail) Set(st, d); }
        public static double RainToday() { lock (gate) return RainSinceLocked(Jobs.Epoch(DateTime.Today.ToUniversalTime())); }
        static void Set(string st, string d) { State = st; Detail = d; Events.Publish(new Dictionary<string, object> { { "type", "wxStatus" }, { "state", st }, { "detail", d } }); }
        static void Listen(int g)
        {
            while (g == gen)
            {
                try
                {
                    var u = new UdpClient(); u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); u.EnableBroadcast = true;
                    u.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
                    lock (gate) { if (g != gen) { u.Close(); return; } udp = u; }
                    Set("listening", "Listening on UDP port " + Port + " for the Tempest hub");
                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    while (g == gen)
                    {
                        var data = u.Receive(ref ep);
                        try { Handle(Encoding.UTF8.GetString(data), ep.Address.ToString()); } catch (Exception ex) { Log.Write("Tempest: " + ex.Message); }
                    }
                }
                catch (Exception ex) { if (g != gen) return; Set("error", "Can't listen on UDP port " + Port + ": " + ex.Message); Thread.Sleep(10000); }
            }
        }
        static List<object> Seq(object o) { var a = o as System.Collections.IEnumerable; return a == null || o is string ? null : a.Cast<object>().ToList(); }
        static double[] Nums(object o) { var a = Seq(o); if (a == null) return null; return a.Select(x => x == null ? double.NaN : Convert.ToDouble(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); }
        public static void Handle(string json, string from)
        {
            var d = Program.Json.DeserializeObject(json) as Dictionary<string, object>; if (d == null) return;
            string type = d.ContainsKey("type") ? Convert.ToString(d["type"]) : "";
            long now = Jobs.Now();
            lock (gate)
            {
                if (d.ContainsKey("hub_sn")) hub = Convert.ToString(d["hub_sn"]);
                if (type == "obs_st" && d.ContainsKey("obs"))
                {
                    var rows = Seq(d["obs"]); if (rows == null || rows.Count == 0) return;
                    var o = Nums(rows[rows.Count - 1]); if (o == null || o.Length < 18) return;
                    serial = d.ContainsKey("serial_number") ? Convert.ToString(d["serial_number"]) : serial;
                    obs = o; obsAt = now; battery = o[16];
                    hist.Add(new[] { (double)now, o[7], o[8], o[2], o[3], o[4], o[6], double.IsNaN(o[12]) ? 0 : o[12], o[9], o[10], o[11], o[15] });
                    while (hist.Count > 0 && now - hist[0][0] > 48 * 3600000.0) hist.RemoveAt(0);
                    if (hist.Count % 10 == 0) try { File.WriteAllText(HistPath, Program.Json.Serialize(hist)); } catch (Exception qx) { Noticed.Note(qx); }
                    if (State != "receiving") Set("receiving", "Receiving from " + (from.Length > 0 ? "Tempest " + serial + " (" + from + ")" : "the " + WxStations.Brand + (serial.Length > 0 ? " (" + serial + ")" : "")));
                    Events.Publish(new Dictionary<string, object> { { "type", "wx" }, { "ts", now } });
                }
                else if (type == "rapid_wind" && d.ContainsKey("ob")) { var o = Nums(d["ob"]); if (o != null && o.Length >= 3) { rwSpeed = o[1]; rwDir = o[2]; rwAt = now; } }
                else if (type == "evt_strike" && d.ContainsKey("evt"))
                {
                    var o = Nums(d["evt"]); if (o == null || o.Length < 2) return;
                    strikes.Add(new[] { (double)now, o[1], o.Length > 2 ? o[2] : 0, -1 });
                    while (strikes.Count > 0 && now - strikes[0][0] > 3 * 3600000.0) strikes.RemoveAt(0);
                    Events.Publish(new Dictionary<string, object> { { "type", "wxStrike" }, { "km", o[1] }, { "ts", now } }); CheckStrikes();
                }
            }
        }
        // Lightning the Tempest heard in the last 30 minutes: the closest strike (it gives distance only, not direction). One that
        // NOAA backs up comes first; one it doesn't is left out; one not checked is given as that ([3] is -1).
        public static double[] NearStrike() { lock (gate) { long now = Jobs.Now(); return strikes.Where(x => x[3] >= 0 ? x[3] == 1 && now - x[0] < 30 * 60000.0 : now - x[0] < 30 * 60000.0).OrderByDescending(x => x[3]).ThenBy(x => x[1]).FirstOrDefault(); } }

        // 3.74.0: the hub sends every strike its sensor thinks it heard, unfiltered: motors, dimmers and switches set it off too. Tempest's own
        // app shows only strikes checked against a lightning network. So each one is checked against NOAA's 15-minute lightning map: lightning
        // within 40 miles of the station (the sensor reaches about 25, and the map is coarse) backs it up; none in two looks, the last at least
        // 10 minutes after it, doesn't. Without NOAA it stays "not checked".
        static int checking; static long lookedAt; static readonly List<KeyValuePair<long, bool>> looks = new List<KeyValuePair<long, bool>>();
        static void CheckStrikes()
        {
            long now = Jobs.Now(); lock (gate) { if (!On || !strikes.Any(x => x[3] < 0 && now - x[0] < 40 * 60000.0)) return; }
            if (Interlocked.Exchange(ref checking, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var p = WxPos(); if (p == null) return; double mi = Weather.LightningNear(Convert.ToDouble(p["lat"]), Convert.ToDouble(p["lon"])); long at = Weather.LtgNearLooked;
                    if (!double.IsNaN(mi) && at != lookedAt) { lookedAt = at; Judge(at, mi <= 40); Events.Publish(new Dictionary<string, object> { { "type", "wxStatus" }, { "state", State }, { "detail", Detail } }); }
                }
                catch (Exception qx) { Noticed.Note(qx); }
                finally { Interlocked.Exchange(ref checking, 0); }
            });
        }
        // at: when NOAA's picture was fetched. It shows the 15 minutes before, a few minutes late.
        public static void Judge(long at, bool near)
        {
            lock (gate)
            {
                looks.Add(new KeyValuePair<long, bool>(at, near)); looks.RemoveAll(l => at - l.Key > 3600000);
                foreach (var x in strikes.Where(s => s[3] < 1))
                {
                    var seen = looks.Where(l => l.Key > x[0] - 5 * 60000 && l.Key < x[0] + 25 * 60000).ToList();
                    if (seen.Any(l => l.Value)) x[3] = 1; else if (seen.Count >= 2 && seen.Max(l => l.Key) - x[0] >= 10 * 60000) x[3] = 0;
                }
            }
        }

        static double RainSince(long t0) { lock (gate) return hist.Where(x => x[0] >= t0).Sum(x => x[7]); }
        static double SeaLevel(double stationMb, double tempC)
        {
            double h = Num("wxElevFt", 0) * 0.3048; if (h <= 0 || double.IsNaN(stationMb)) return stationMb;
            return stationMb * Math.Pow(1 - 0.0065 * h / (tempC + 0.0065 * h + 273.15), -5.257);
        }
        // 3.48.0: the latest readings as one line for the Roku (and a short one for when its bars fade), in the units set
        // under App behavior (miles: °F, mph, inches, inHg; kilometers: °C, km/h, mm, hPa). Null when the Tempest is off.
        public static Dictionary<string, object> Summary()
        {
            if (!On) return null;
            bool us = (Settings.Get("units") ?? "mi") != "km";
            lock (gate)
            {
                long now = Jobs.Now();
                if (obs == null) return new Dictionary<string, object> { { "text", "Weather: waiting for the " + WxStations.Brand }, { "lines", new List<string> { "Weather: waiting for the " + WxStations.Brand } }, { "short", "" } };
                double ageMin = (now - obsAt) / 60000.0;
                Func<double, string> t = c => double.IsNaN(c) ? "?" : (us ? Math.Round(c * 9 / 5 + 32) : Math.Round(c)) + (us ? "°F" : "°C");
                Func<double, string> w = ms => double.IsNaN(ms) ? "?" : (us ? Math.Round(ms * 2.23694) : Math.Round(ms * 3.6)).ToString();
                string[] pts = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
                string dir = double.IsNaN(obs[4]) || obs[2] < 0.3 ? "" : pts[(int)Math.Round(((obs[4] % 360) + 360) % 360 / 45.0) % 8] + " ";
                string wind = obs[2] < 0.3 ? "Calm" : "Wind " + dir + w(obs[2]) + (us ? " mph" : " km/h") + (obs[3] - obs[2] >= 2 ? ", gusts " + w(obs[3]) : "");
                double slp = SeaLevel(obs[6], obs[7]); var old = hist.LastOrDefault(x => now - x[0] >= 3 * 3600000.0);
                string trend = old == null ? "" : (slp - SeaLevel(old[6], old[1]) >= 1 ? ", rising" : slp - SeaLevel(old[6], old[1]) <= -1 ? ", falling" : ", steady");
                string pres = double.IsNaN(slp) ? "" : (us ? (slp * 0.0295300).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " inHg" : Math.Round(slp).ToString() + " hPa") + trend;
                double rain = RainSinceLocked(Jobs.Epoch(DateTime.Today.ToUniversalTime()));
                // 3.58.0: always there, so a dry day can be told from missing readings; the rate only while it's raining
                Func<double, string> amt = mm => us ? (mm / 25.4).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " in" : mm.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " mm";
                double rate = double.IsNaN(obs[12]) ? 0 : obs[12] * 60;
                string rainTxt = "Rain today " + amt(rain) + (rate <= 0 ? "" : ", now " + (amt(rate).StartsWith("0.0") && rate < (us ? 0.127 : 0.05) ? (us ? "under 0.01 in" : "under 0.1 mm") : amt(rate)) + "/hr");
                var near = NearStrike();
                string ltg = near == null ? "" : "Lightning " + (us ? Math.Round(near[1] * 0.621371) + " mi" : Math.Round(near[1]) + " km") + (near[3] == 1 ? " away" : ", unconfirmed");
                var parts = new List<string> { t(obs[7]), double.IsNaN(obs[8]) ? "" : Math.Round(obs[8]) + "% humidity", wind, rainTxt, ltg, pres }.Where(x => x.Length > 0).ToList();
                string stale = ageMin >= 10 ? " (no reading for " + Math.Round(ageMin) + " min)" : "";
                string text = "Weather: " + string.Join(" · ", parts) + stale;
                // The TV's line holds about 95 characters: shorten the words, a step at a time, before anything is cut off.
                foreach (var cut in new[] { new[] { "Weather: ", "" }, new[] { "% humidity", "% RH" }, new[] { "Wind ", "" }, new[] { "Rain today ", "Rain " }, new[] { " away", "" }, new[] { " inHg,", "" }, new[] { " hPa,", "" } })
                    if (text.Length > 95) text = text.Replace(cut[0], cut[1]);
                // 3.70.0: the same in lines of up to 48 characters, for under the Roku's clock: a third line when there's more to say, and nothing cut off
                var lines = new List<string>();
                foreach (var p in parts.Concat(stale.Length > 0 ? new[] { stale.Trim(' ', '(', ')') } : new string[0]))
                    if (lines.Count > 0 && lines[lines.Count - 1].Length + 3 + p.Length <= 48) lines[lines.Count - 1] += " · " + p; else lines.Add(p.Substring(0, 1).ToUpperInvariant() + p.Substring(1));
                return new Dictionary<string, object> { { "text", text }, { "lines", lines }, { "rain", stale.Length > 0 ? "" : "Rain " + amt(rain) }, { "short", stale.Length > 0 ? "" : t(obs[7]) + " · " + (obs[2] < 0.3 ? "Calm" : dir + w(obs[2]) + (us ? " mph" : " km/h")) } };
            }
        }
        static double RainSinceLocked(long t0) { return hist.Where(x => x[0] >= t0).Sum(x => x[7]); }
        public static Dictionary<string, object> Now()
        {
            var r = new Dictionary<string, object> { { "on", On }, { "state", State }, { "detail", Detail }, { "port", Port }, { "kind", WxStations.Kind }, { "brand", WxStations.Brand }, { "addr", WxStations.Addr }, { "upPort", WxStations.Port }, { "ips", MapShare.Addresses().Take(3).ToList() } };
            foreach (var k in new[] { "wxVia", "wxEvery", "wxCall", "wxPath", "wxComment", "wxElevFt", "wxPort", "wxLat", "wxLon", "wxAtStation" }) r[k] = Settings.Get(k) ?? "";
            { var sp = Station.Pos(); if (sp != null) r["stationPos"] = sp; }
            r["call"] = WxCall(); r["pos"] = WxPos();
            lock (gate)
            {
                long now = Jobs.Now();
                if (obs != null)
                {
                    double slp = SeaLevel(obs[6], obs[7]);
                    double? p3 = null; var old = hist.LastOrDefault(x => now - x[0] >= 3 * 3600000.0); if (old != null) p3 = SeaLevel(old[6], old[1]);
                    var midnight = DateTime.Today; long mid = Jobs.Epoch(midnight.ToUniversalTime());
                    r["obs"] = new Dictionary<string, object> {
                        { "at", obsAt }, { "tempC", obs[7] }, { "rh", obs[8] }, { "lull", obs[1] }, { "wind", obs[2] }, { "gust", obs[3] }, { "dir", obs[4] },
                        { "stationMb", obs[6] }, { "slpMb", Math.Round(slp, 1) }, { "trend3h", p3.HasValue ? (object)Math.Round(slp - p3.Value, 1) : null },
                        { "lux", obs[9] }, { "uv", obs[10] }, { "solar", obs[11] }, { "rainMin", obs[12] }, { "precip", obs[13] },
                        { "rain1h", Math.Round(RainSince(now - 3600000L), 2) }, { "rain24h", Math.Round(RainSince(now - 86400000L), 2) }, { "rainToday", Math.Round(RainSince(mid), 2) },
                        { "battery", double.IsNaN(battery) ? null : (object)battery }, { "serial", serial }, { "hub", hub } };
                }
                if (!double.IsNaN(rwSpeed) && now - rwAt < 60000) r["rapid"] = new Dictionary<string, object> { { "speed", rwSpeed }, { "dir", rwDir }, { "at", rwAt } };
                r["strikes"] = strikes.Select(x => new object[] { (long)x[0], x[1], (int)x[3] }).ToList();
                // history every 5 minutes for the graphs
                var h5 = new List<object>(); long bucket = -1;
                foreach (var x in hist) { long b = (long)(x[0] / 300000); if (b == bucket) continue; bucket = b; h5.Add(new object[] { (long)x[0], x[1], x[2], x[3], x[4], x[5], Math.Round(SeaLevel(x[6], x[1]), 1), x[7], x[10] }); }
                r["hist"] = h5;
            }
            r["lastSent"] = lastSent; r["lastPacket"] = LastPacket;
            try { var pk = Packet(); if (pk != null) r["preview"] = (WxCall().Length > 0 ? WxCall() : "N0CALL") + ">APDW18:" + pk; } catch (Exception qx) { Noticed.Note(qx); }
            return r;
        }

        // APRS weather report: position, then wind dir/speed (mph), gust, temp (F), rain (hundredths of an inch: last hour,
        // last 24 hours, since midnight), humidity, pressure (tenths of mb), luminosity (W/m2).
        public static string Packet()
        {
            double[] o; long at; lock (gate) { o = obs; at = obsAt; }
            if (o == null || Jobs.Now() - at > 10 * 60000) return null;
            var pos = WxPos(); if (pos == null) return null;
            double mph = 2.23694; long now = Jobs.Now(), mid = Jobs.Epoch(DateTime.Today.ToUniversalTime());
            double inch = 1 / 25.4 * 100;
            string wd = (double.IsNaN(o[4]) ? "..." : ((int)Math.Round(o[4]) % 360).ToString("000")) + "/" + (double.IsNaN(o[2]) ? "..." : ((int)Math.Round(o[2] * mph)).ToString("000"));
            string t = double.IsNaN(o[7]) ? "t..." : "t" + Tf(o[7] * 9 / 5 + 32);
            int rh = double.IsNaN(o[8]) ? -1 : (int)Math.Round(o[8]); string hs = rh < 0 ? "" : "h" + (rh >= 100 ? "00" : rh.ToString("00"));
            double slp = SeaLevel(o[6], o[7]); string bs = double.IsNaN(slp) ? "" : "b" + ((int)Math.Round(slp * 10)).ToString("00000");
            double sol = o[11]; string ls = double.IsNaN(sol) ? "" : sol < 1000 ? "L" + ((int)Math.Round(sol)).ToString("000") : "l" + ((int)Math.Round(sol - 1000)).ToString("000");
            string rain = "r" + Math.Min(999, (int)Math.Round(RainSince(now - 3600000L) * inch)).ToString("000") + "p" + Math.Min(999, (int)Math.Round(RainSince(now - 86400000L) * inch)).ToString("000") + "P" + Math.Min(999, (int)Math.Round(RainSince(mid) * inch)).ToString("000");
            var p2 = new Dictionary<string, object>(pos); p2["sym"] = "/_";
            return "@" + DateTime.UtcNow.ToString("ddHHmm") + "z" + ObjectBeacons.Position(p2).Substring(0, 18) + "_" + wd + "g" + (double.IsNaN(o[3]) ? "..." : ((int)Math.Round(o[3] * mph)).ToString("000")) + t + rain + hs + bs + ls + Cfg("wxComment", WxStations.Kind == "tempest" ? "Tempest" : WxStations.Kind == "davis" ? "Davis" : WxStations.Kind == "ecowitt" ? "Ecowitt" : "Ambient");
        }
        static string Tf(double f) { int v = (int)Math.Round(f); return v < 0 ? "-" + Math.Abs(v).ToString("00") : v.ToString("000"); }
        public static string SendNow()
        {
            string info = Packet(); if (info == null) return WxPos() == null ? "set your station's location first (Configuration > Basics)" : "no reading from the " + WxStations.Brand + " in the last 10 minutes";
            string call = WxCall(); if (call.Length == 0) return "set your callsign first";
            string via = Cfg("wxVia", "off"); bool ok = false; string err = null;
            if (via == "rf" || via == "both") { if (ObjectBeacons.SendPacket(call, Cfg("wxPath", "WIDE2-1"), info)) ok = true; else err = "the TNC isn't running"; }
            if (via == "is" || via == "both") { var e = AprsIs.Send(call, info, "weather report"); if (e == null) ok = true; else err = e; }
            if (ok) { lastSent = Jobs.Now(); LastPacket = call + ">APDW18:" + info; Events.Publish(new Dictionary<string, object> { { "type", "wx" }, { "ts", lastSent } }); return null; }
            return err ?? "sending is off";
        }
        static void Tick()
        {
            try
            {
                if (!On || Demo.Playing) return;
                CheckStrikes();
                string via = Cfg("wxVia", "off"); if (via == "off") return;
                double every = Math.Max(5, Num("wxEvery", 10));
                if (Mono.Since(lastSent) < every * 60000 - 15000) return;
                var e = SendNow(); if (e != null && Jobs.Now() - lastSent > every * 60000 * 3) Log.Write("Weather report not sent: " + e);
            }
            catch (Exception ex) { Log.Write("Tempest: " + ex.Message); }
        }
    }

    // ---------------------------------------------------------------- Weather: radar tiles and NWS warnings, kept for offline use
    static class Weather
    {
        static string Dir { get { return Path.Combine(Program.AppDataDir, "weather"); } }
        static readonly System.Text.RegularExpressions.Regex Rx = new System.Text.RegularExpressions.Regex(@"^/wxs?/(nexrad-n0q-900913(?:-m(?:05|10|15|20|25|30|35|40|45|50)m)?)/(\d{1,2})/(\d{1,7})/(\d{1,7})\.png$");
        public static DateTime RadarAt, AlertsAt; public static bool RadarUsedFlag, AlertsUsedFlag;
        public static bool RadarUsed { get { return RadarUsedFlag || (Mono.Utc - RadarAt).TotalMinutes < 30; } }
        public static bool AlertsUsed { get { return AlertsUsedFlag || (Mono.Utc - AlertsAt).TotalMinutes < 30; } }
        static string Base { get { var v = Settings.Get("wxRadarBase"); return string.IsNullOrEmpty(v) ? "https://mesonet.agron.iastate.edu/cache/tile.py/1.0.0/" : v; } }
        static string NwsBase { get { var v = Settings.Get("wxNwsBase"); return string.IsNullOrEmpty(v) ? "https://api.weather.gov" : v.TrimEnd('/'); } }
        static string Ua { get { return "CommsUnit/" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + " (github.com/WA7JH/commsunit)"; } }
        internal static byte[] Http(string url, string accept)
        {
            Links.NetRelayed = false;
            if (url.StartsWith("file:")) return File.ReadAllBytes(new Uri(url).LocalPath);
            Net.Guard();
            if (!Net.Online && Links.CanRelayNet) { var rd = Links.NetGet(url, accept); Links.NetRelayed = true; return rd; }   // no internet here: through the services host
            try { return HttpHere(url, accept); }
            catch { if (!Links.CanRelayNet) throw; var rd = Links.NetGet(url, accept); Links.NetRelayed = true; return rd; }
        }
        static byte[] HttpHere(string url, string accept)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var rq = (HttpWebRequest)WebRequest.Create(url); rq.UserAgent = Ua; rq.Timeout = 15000; rq.ReadWriteTimeout = 15000;
            if (rq.RequestUri.IsLoopback) rq.Proxy = null;
            rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; if (accept != null) rq.Accept = accept;
            using (var rs = (HttpWebResponse)rq.GetResponse()) using (var ms = new MemoryStream()) { rs.GetResponseStream().CopyTo(ms); return ms.ToArray(); }
        }
        // A radar tile: fresh if fetched in the last 4 minutes, otherwise fetched again; when that fails, the saved copy (any age).
        public static void Tile(string path, Stream s)
        {
            var m = Rx.Match(path);
            if (!m.Success || int.Parse(m.Groups[2].Value) > 12) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no such tile")); return; }
            RadarAt = Mono.Utc;
            string layer = m.Groups[1].Value;
            var rec = Demo.RadarTile(layer, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value);
            if (rec != null) { if (rec.Length == 0) HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("not in the recording")); else HttpServer.Send(s, 200, "image/png", rec); return; }
            try
            {
                int z = int.Parse(m.Groups[2].Value), x = int.Parse(m.Groups[3].Value), y = int.Parse(m.Groups[4].Value);
                HttpServer.Send(s, 200, "image/png", path.StartsWith("/wxs/") ? SnowRadar(layer, z, x, y) : RadarGet(layer, z, x, y));
            }
            catch { HttpServer.Send(s, 502, "text/plain", Encoding.ASCII.GetBytes("radar unavailable")); }
        }
        // One radar tile: the saved copy while it's fresh, else a new one, else the saved copy whatever its age.
        static byte[] RadarGet(string layer, int z, int x, int y)
        {
            string file = Path.Combine(Dir, "radar", layer, z.ToString(), x.ToString(), y + ".png");
            try { if (File.Exists(file) && Mono.FileMinutes(file) < 4 && Mono.Utc > forceUntil) return File.ReadAllBytes(file); } catch (Exception qx) { Noticed.Note(qx); }
            try
            {
                var data = Http(Base + layer + "/" + z + "/" + x + "/" + y + ".png", null);
                Net.Ok("radar");
                try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file, data); } catch (Exception qx) { Noticed.Note(qx); }
                return data;
            }
            catch (Exception ex) { Net.Fail("radar", ex.Message); if (File.Exists(file)) return File.ReadAllBytes(file); throw; }
        }

        // ---- 3.59.0: snow in its own colors. The radar picture, recolored where NOAA's MRMS says what's falling is snow.
        // The radar's colors stand for strength (dBZ); these are the ones IEM draws, from its published table, every 2 dBZ from -10.
        static readonly int[] RampRgb = { 0xCFD2B4, 0xC0C4B4, 0xB3B9B4, 0xA4ABB4, 0x97A0B4, 0x9098B4, 0x7C89AF, 0x6C7DAA, 0x5B70A6, 0x4761A0, 0x4568A6, 0x4F84B6, 0x5BA6CB, 0x65C2DC, 0x68D6D7, 0x43D67E, 0x11D117, 0x0FBC15, 0x0EAB13, 0x0C9911, 0x0B840E, 0x09730C, 0x08620A,
            0x5B8807, 0xADB205, 0xFFE200, 0xFFC900, 0xFFB600, 0xFFA200, 0xFF8A00, 0xF80000, 0xD50000, 0xB80000, 0x9B0000, 0x780000, 0xFFEAFF, 0xFFBEFF, 0xFF75FF, 0xF34BF4, 0xE720E9, 0xA400F7, 0x8300E8, 0x05ECF0 };
        static readonly Dictionary<int, int> snowOf = new Dictionary<int, int>();   // radar color -> snow color
        static readonly int[][] SnowRamp = { new[] { 5, 0xE4F1FF }, new[] { 14, 0xCFE6FF }, new[] { 21, 0x9FC8FF }, new[] { 28, 0x6E9CFF }, new[] { 34, 0x8A6CF0 }, new[] { 42, 0xC058E8 }, new[] { 55, 0xE040C0 } };
        static int SnowColor(int rgb)
        {
            int got; lock (snowOf) if (snowOf.TryGetValue(rgb, out got)) return got;
            int r = rgb >> 16 & 255, g = rgb >> 8 & 255, b = rgb & 255, best = int.MaxValue, at = 0;
            for (int i = 0; i < RampRgb.Length; i++) { int q = RampRgb[i], dr = (q >> 16 & 255) - r, dg = (q >> 8 & 255) - g, db = (q & 255) - b, d = dr * dr + dg * dg + db * db; if (d < best) { best = d; at = i; } }
            int dbz = -10 + 2 * at, c = rgb;
            if (dbz >= SnowRamp[0][0])   // weaker than that is barely an echo: left as it is
            {
                int k = 0; while (k < SnowRamp.Length - 2 && dbz > SnowRamp[k + 1][0]) k++;
                double f = Math.Max(0, Math.Min(1, (dbz - SnowRamp[k][0]) / (double)(SnowRamp[k + 1][0] - SnowRamp[k][0]))); int p = SnowRamp[k][1], n = SnowRamp[k + 1][1];
                Func<int, int> mix = sh => (int)Math.Round((p >> sh & 255) + f * ((n >> sh & 255) - (p >> sh & 255)));
                c = mix(16) << 16 | mix(8) << 8 | mix(0);
            }
            lock (snowOf) { if (snowOf.Count > 5000) snowOf.Clear(); snowOf[rgb] = c; }
            return c;
        }
        static byte[] SnowRadar(string layer, int z, int x, int y)
        {
            var png = RadarGet(layer, z, x, y);
            var mk = System.Text.RegularExpressions.Regex.Match(layer, @"-m(\d+)m$");
            var ty = PrecipType.For(mk.Success ? int.Parse(mk.Groups[1].Value) : 0); if (ty == null) return png;   // no answer from NOAA: the plain radar
            using (var ms = new MemoryStream(png)) using (var src = new System.Drawing.Bitmap(ms))
            using (var bm = new System.Drawing.Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                int W = src.Width, H = src.Height; var all = new System.Drawing.Rectangle(0, 0, W, H);
                using (var g = System.Drawing.Graphics.FromImage(bm)) { g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy; g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half; g.DrawImage(src, all, 0, 0, W, H, System.Drawing.GraphicsUnit.Pixel); }
                var d = bm.LockBits(all, System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                var px = new int[W * H]; bool any = false;
                System.Runtime.InteropServices.Marshal.Copy(d.Scan0, px, 0, px.Length);
                double n = Math.Pow(2, z); var col = new int[W];
                for (int i = 0; i < W; i++) col[i] = PrecipType.Col((x + (i + .5) / W) / n * 360 - 180);
                for (int j = 0; j < H; j++)
                {
                    int row = PrecipType.Row(Math.Atan(Math.Sinh(Math.PI * (1 - 2 * (y + (j + .5) / H) / n))) * 180 / Math.PI);
                    for (int i = 0; i < W; i++) { int v = px[j * W + i]; if ((v >> 24 & 255) < 20 || !ty.Snow(row, col[i])) continue; px[j * W + i] = v & unchecked((int)0xFF000000) | SnowColor(v & 0xFFFFFF); any = true; }
                }
                System.Runtime.InteropServices.Marshal.Copy(px, 0, d.Scan0, px.Length); bm.UnlockBits(d);
                if (!any) return png;
                using (var o = new MemoryStream()) { bm.Save(o, System.Drawing.Imaging.ImageFormat.Png); return o.ToArray(); }
            }
        }
        // What's falling, from NOAA's MRMS "PrecipFlag": one GRIB2 file every 2 minutes, 0.01 degree cells over the lower 48,
        // held here as two bits a cell: snow, and any other precipitation. It says the kind, not how hard.
        class PrecipType
        {
            const int NX = 7000, NY = 3500; const double Lat1 = 54.995, Lon1 = -129.995;
            byte[] snow, wet; public DateTime Valid, Got; string key;
            static readonly object gate = new object(); static readonly List<PrecipType> have = new List<PrecipType>(); static readonly Dictionary<string, DateTime> failed = new Dictionary<string, DateTime>();
            public static DateTime Asked = DateTime.MinValue;
            static string Src { get { var v = Settings.Get("wxTypeBase"); return string.IsNullOrEmpty(v) ? "https://mrms.ncep.noaa.gov/2D/PrecipFlag/" : v; } }
            public static int Row(double lat) { int r = (int)Math.Round((Lat1 - lat) * 100); return r < 0 || r >= NY ? -1 : r; }
            public static int Col(double lon) { int c = (int)Math.Round((lon - Lon1) * 100); return c < 0 || c >= NX ? -1 : c; }
            static bool Bit(byte[] a, int r, int c) { int i = r * NX + c; return (a[i >> 3] >> (i & 7) & 1) != 0; }
            // The radar and NOAA's picture don't line up to the cell, so an echo where NOAA has nothing takes the nearest kind within 6 cells.
            public bool Snow(int r, int c)
            {
                if (r < 0 || c < 0) return false;
                if (Bit(snow, r, c)) return true; if (Bit(wet, r, c)) return false;
                for (int d = 1; d <= 6; d++)
                    for (int k = -d; k <= d; k++)
                        for (int side = 0; side < 4; side++)
                        {
                            int rr = side == 0 ? r - d : side == 1 ? r + d : r + k, cc = side == 2 ? c - d : side == 3 ? c + d : c + k;
                            if (rr < 0 || cc < 0 || rr >= NY || cc >= NX) continue;
                            if (Bit(snow, rr, cc)) return true; if (Bit(wet, rr, cc)) return false;
                        }
                return false;
            }
            public static PrecipType Newest() { lock (have) return have.Where(x => x.key == "latest").OrderByDescending(x => x.Got).FirstOrDefault(); }
            // The one for now (ago 0), or for the radar picture that many minutes back (the Play loop).
            public static PrecipType For(int ago)
            {
                Asked = Mono.Utc; string k = "latest", file = "MRMS_PrecipFlag.latest.grib2.gz";
                if (ago > 0)
                {
                    DateTime t; if (!DateTime.TryParse(radarValid ?? "", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out t)) return null;
                    t = t.AddMinutes(-ago); t = t.AddMinutes(-(t.Minute % 2)); k = t.ToString("yyyyMMdd-HHmm"); file = "MRMS_PrecipFlag_00.00_" + k + "00.grib2.gz";
                }
                lock (gate)
                {
                    PrecipType p; lock (have) p = have.FirstOrDefault(x => x.key == k);
                    if (p != null && (ago > 0 || (Mono.Utc - p.Got).TotalSeconds < 115)) { p.Used = Mono.Utc; return ago > 0 || p.Fresh ? p : null; }
                    DateTime f; if (!failed.TryGetValue(k, out f) || (Mono.Utc - f).TotalSeconds > 60)
                        try
                        {
                            var np = Read(Http(Src + file, null)); np.key = k; np.Got = np.Used = Mono.Utc; Net.Ok("snowtype"); failed.Remove(k);
                            lock (have) { have.RemoveAll(x => x.key == k || (x.key != "latest" && (Mono.Utc - x.Used).TotalMinutes > 5)); have.Add(np); }
                            if (ago == 0 && !np.Fresh) { Net.Fail("snowtype", "NOAA's newest file is from " + np.Valid.ToString("HH:mm") + " UTC"); return null; }
                            return np;
                        }
                        catch (Exception ex) { if (failed.Count > 50) failed.Clear(); failed[k] = Mono.Utc; Net.Fail("snowtype", ex.Message); }
                    return p != null && p.Fresh ? p : null;   // old news about what's falling is worse than none
                }
            }
            DateTime Used; public bool Fresh { get { return Math.Abs((DateTime.UtcNow - Valid).TotalMinutes) < 30; } }
            static int U(byte[] b, int i, int n) { int v = 0; for (int k = 0; k < n; k++) v = v << 8 | b[i + k]; return v; }
            static PrecipType Read(byte[] b)
            {
                if (b.Length > 2 && b[0] == 0x1F && b[1] == 0x8B) using (var z = new System.IO.Compression.GZipStream(new MemoryStream(b), System.IO.Compression.CompressionMode.Decompress)) using (var m = new MemoryStream()) { z.CopyTo(m); b = m.ToArray(); }
                if (b.Length < 200 || b[0] != 'G' || b[1] != 'R' || b[2] != 'I' || b[3] != 'B' || b[7] != 2) throw new Exception("NOAA's precipitation type file isn't one");
                var r = new PrecipType { snow = new byte[(NX * NY + 7) / 8], wet = new byte[(NX * NY + 7) / 8] }; int p = 16; bool grid = false, kind = false, pack = false, done = false;
                while (p + 5 <= b.Length && !(b[p] == '7' && b[p + 1] == '7' && b[p + 2] == '7' && b[p + 3] == '7'))
                {
                    int len = U(b, p, 4), s = b[p + 4]; if (len < 5 || p + len > b.Length) throw new Exception("NOAA's precipitation type file was cut short");
                    if (s == 1) r.Valid = new DateTime(U(b, p + 12, 2), b[p + 14], b[p + 15], b[p + 16], b[p + 17], Math.Min((byte)59, b[p + 18]), DateTimeKind.Utc);
                    // the layout is checked, not assumed: a change at NOAA gives the plain radar, never wrong colors
                    if (s == 3) grid = U(b, p + 12, 2) == 0 && U(b, p + 30, 4) == NX && U(b, p + 34, 4) == NY && Math.Abs(U(b, p + 46, 4) - 54995000) < 2000 && Math.Abs(U(b, p + 50, 4) - 230005000) < 2000 && U(b, p + 63, 4) == 10000 && b[p + 71] == 0;
                    if (s == 4) kind = b[p + 9] == 6 && b[p + 10] == 0;
                    if (s == 5) pack = U(b, p + 9, 2) == 41 && U(b, p + 11, 4) == unchecked((int)0xC0400000) && U(b, p + 15, 2) == 0 && U(b, p + 17, 2) == 0 && b[p + 19] == 8;   // value = code - 3
                    if (s == 7) { if (!grid || !kind || !pack) throw new Exception("NOAA's precipitation type file has a new layout"); r.Png(b, p + 5, len - 5); done = true; }
                    p += len;
                }
                if (!done) throw new Exception("NOAA's precipitation type file has no picture");
                return r;
            }
            // An 8-bit gray PNG, 7000 x 3500, read a line at a time.
            void Png(byte[] b, int o, int n)
            {
                var id = new MemoryStream(); int p = o + 8, end = o + n;
                if (U(b, p + 8, 4) != NX || U(b, p + 12, 4) != NY || b[p + 16] != 8 || b[p + 17] != 0 || b[p + 20] != 0) throw new Exception("NOAA's precipitation type picture has a new layout");
                while (p + 12 <= end) { int l = U(b, p, 4); if (l < 0 || p + 12 + l > end) break; if (b[p + 4] == 'I' && b[p + 5] == 'D' && b[p + 6] == 'A' && b[p + 7] == 'T') id.Write(b, p + 8, l); p += 12 + l; }
                id.Position = 2; byte[] prev = new byte[NX], cur = new byte[NX];
                using (var z = new System.IO.Compression.DeflateStream(id, System.IO.Compression.CompressionMode.Decompress))
                    for (int y = 0; y < NY; y++)
                    {
                        int f = z.ReadByte(), k = 0; while (k < NX) { int q = z.Read(cur, k, NX - k); if (q <= 0) throw new Exception("NOAA's precipitation type picture was cut short"); k += q; }
                        if (f == 1) for (int x = 1; x < NX; x++) cur[x] += cur[x - 1];
                        else if (f == 2) for (int x = 0; x < NX; x++) cur[x] += prev[x];
                        else if (f == 3) for (int x = 0; x < NX; x++) cur[x] += (byte)(((x > 0 ? cur[x - 1] : 0) + prev[x]) / 2);
                        else if (f == 4) for (int x = 0; x < NX; x++) { int A = x > 0 ? cur[x - 1] : 0, B = prev[x], C = x > 0 ? prev[x - 1] : 0, q = A + B - C, pa = Math.Abs(q - A), pb = Math.Abs(q - B), pc = Math.Abs(q - C); cur[x] += (byte)(pa <= pb && pa <= pc ? A : pb <= pc ? B : C); }
                        else if (f != 0) throw new Exception("NOAA's precipitation type picture can't be read");
                        for (int x = 0, i = y * NX; x < NX; x++, i++) { int v = cur[x]; if (v == 6) snow[i >> 3] |= (byte)(1 << (i & 7)); else if (v > 3) wet[i >> 3] |= (byte)(1 << (i & 7)); }
                        var t = prev; prev = cur; cur = t;
                    }
            }
        }
        // Snow on the ground: NOAA NOHRSC's snow depth (1 km cells, the lower 48, new four times a day), as map tiles, kept for offline.
        public static DateTime SnowAt = DateTime.MinValue;
        static string SnowBase { get { var v = Settings.Get("wxSnowBase"); return string.IsNullOrEmpty(v) ? "https://mapservices.weather.noaa.gov/raster/rest/services/snow/NOHRSC_Snow_Analysis/MapServer/export" : v; } }
        static byte[] SnowGet(int z, int x, int y)
        {
            string file = Path.Combine(Dir, "snow", z.ToString(), x.ToString(), y + ".png");
            try { if (File.Exists(file) && Mono.FileMinutes(file) < 60 && Mono.Utc > forceUntil) return File.ReadAllBytes(file); } catch (Exception qx) { Noticed.Note(qx); }
            try
            {
                double n = Math.Pow(2, z), w = 40075016.68557849 / n, o = 20037508.342789244, minx = -o + x * w, maxy = o - y * w;
                var data = Http(SnowBase + "?bbox=" + string.Join(",", new[] { minx, maxy - w, minx + w, maxy }.Select(v => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))) + "&bboxSR=3857&imageSR=3857&size=256,256&layers=show:3&format=png32&transparent=true&f=image", "image/png");
                if (data.Length < 8 || data[0] != 0x89 || data[1] != 0x50) throw new Exception("NOAA's snow map answered with something else");
                Net.Ok("snow");
                try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file, data); } catch (Exception qx) { Noticed.Note(qx); }
                return data;
            }
            catch (Exception ex) { Net.Fail("snow", ex.Message); return File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalHours < 48 ? File.ReadAllBytes(file) : EmptyPng; }
        }
        static readonly System.Text.RegularExpressions.Regex SnowRx = new System.Text.RegularExpressions.Regex(@"^/wxg/(\d{1,2})/(\d{1,7})/(\d{1,7})\.png$");
        public static void SnowTile(string path, Stream s)
        {
            var m = SnowRx.Match(path); if (!m.Success || int.Parse(m.Groups[1].Value) > 10) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no such tile")); return; }
            SnowAt = Mono.Utc; HttpServer.Send(s, 200, "image/png", SnowGet(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)));
        }
        // For the Roku, which can't stretch a tile itself: /wxr/0 (radar), /wxr/1 (radar with snow colors) and /wxg (snow on the
        // ground) at any zoom; past the sources' own detail, a piece of the bigger tile is enlarged.
        static readonly System.Text.RegularExpressions.Regex TvRx = new System.Text.RegularExpressions.Regex(@"^/(wxr/0|wxr/1|wxg)/(\d{1,2})/(\d{1,7})/(\d{1,7})\.png$");
        public static void TvTile(string path, Stream s)
        {
            var m = TvRx.Match(path); int z = m.Success ? int.Parse(m.Groups[2].Value) : 99; if (z > 19) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
            int x = int.Parse(m.Groups[3].Value), y = int.Parse(m.Groups[4].Value), max = m.Groups[1].Value == "wxg" ? 9 : 11, dz = Math.Max(0, z - max); byte[] png;
            try
            {
                if (m.Groups[1].Value == "wxg") { SnowAt = Mono.Utc; png = SnowGet(z - dz, x >> dz, y >> dz); }
                else { RadarAt = Mono.Utc; png = m.Groups[1].Value == "wxr/1" ? SnowRadar("nexrad-n0q-900913", z - dz, x >> dz, y >> dz) : RadarGet("nexrad-n0q-900913", z - dz, x >> dz, y >> dz); }
                if (dz > 0 && png != EmptyPng)
                    using (var ms = new MemoryStream(png)) using (var src = new System.Drawing.Bitmap(ms)) using (var bm = new System.Drawing.Bitmap(256, 256, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        float w = src.Width / (float)(1 << dz);
                        using (var g = System.Drawing.Graphics.FromImage(bm)) { g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy; g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half; g.DrawImage(src, new System.Drawing.RectangleF(0, 0, 256, 256), new System.Drawing.RectangleF((x & (1 << dz) - 1) * w, (y & (1 << dz) - 1) * w, w, w), System.Drawing.GraphicsUnit.Pixel); }
                        using (var o = new MemoryStream()) { bm.Save(o, System.Drawing.Imaging.ImageFormat.Png); png = o.ToArray(); }
                    }
            }
            catch { png = EmptyPng; }
            HttpServer.Send(s, 200, "image/png", png, "Cache-Control: max-age=240\r\n");
        }
        // The writing on a map tile (names, and some thin dark lines), alone on a clear picture with a halo round it, to
        // go over the radar and snow. White writing for the dark map, black for the light one.
        static readonly System.Text.RegularExpressions.Regex NamesRx = new System.Text.RegularExpressions.Regex(@"^/names/(\d{1,2})/(\d{1,7})/(\d{1,7})\.png$");
        // Each cell's brightest (or darkest) neighbor within 3, across then down.
        static int[] Spread(int[] a, int W, int H, bool max)
        {
            foreach (int step in new[] { 1, W })
            {
                var o = new int[a.Length];
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
                {
                    int at = step == 1 ? x : y, end = step == 1 ? W : H, i = y * W + x, b = a[i];
                    for (int k = -3; k <= 3; k++) { if (at + k < 0 || at + k >= end) continue; int v = a[i + k * step]; if (max ? v > b : v < b) b = v; }
                    o[i] = b;
                }
                a = o;
            }
            return a;
        }
        public static void NamesTile(string path, Stream s, bool dark)
        {
            var m = NamesRx.Match(path); int z = m.Success ? int.Parse(m.Groups[1].Value) : 99; if (z > 19) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }
            byte[] png = EmptyPng;
            try
            {
                var src = Tiles.Get(z, long.Parse(m.Groups[2].Value), long.Parse(m.Groups[3].Value));
                if (src == null) { HttpServer.Send(s, 404, "text/plain", new byte[0]); return; }   // the page asks again
                if (MapPack.TypeOf(src) != "image/webp")   // Windows can't read WebP: no names on top from such a map pack
                    using (var ms = new MemoryStream(src)) using (var im = new System.Drawing.Bitmap(ms)) using (var bm = new System.Drawing.Bitmap(im.Width, im.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        int W = im.Width, H = im.Height; var all = new System.Drawing.Rectangle(0, 0, W, H);
                        using (var g = System.Drawing.Graphics.FromImage(bm)) g.DrawImage(im, all, 0, 0, W, H, System.Drawing.GraphicsUnit.Pixel);
                        var d = bm.LockBits(all, System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        var px = new int[W * H]; System.Runtime.InteropServices.Marshal.Copy(d.Scan0, px, 0, px.Length);
                        var a = new int[W * H];
                        for (int i = 0; i < a.Length; i++) { int v = px[i]; a[i] = (30 * (v >> 16 & 255) + 59 * (v >> 8 & 255) + 11 * (v & 255)) / 100; }
                        // writing is thin and darker than what's round it: fill it in from its surroundings, and see what that changed
                        var fill = Spread(Spread(a, W, H, true), W, H, false);
                        for (int i = 0; i < a.Length; i++) a[i] = Math.Max(0, Math.Min(255, (fill[i] - a[i] - 45) * 255 / 60));
                        int ink = dark ? 255 : 0, halo = 255 - ink;
                        for (int y = 0; y < H; y++)
                            for (int x = 0; x < W; x++)
                            {
                                int t = a[y * W + x], h = t;
                                for (int j = -2; j <= 2; j++) for (int k = -2; k <= 2; k++) { int q = j * j + k * k; if (q == 0 || q > 5) continue; int yy = y + j, xx = x + k; if (yy < 0 || xx < 0 || yy >= H || xx >= W) continue; int n = a[yy * W + xx] * (q <= 2 ? 8 : 4) / 10; if (n > h) h = n; }
                                if (h == 0) { px[y * W + x] = 0; continue; }
                                int c = (ink * t + halo * (255 - t)) / 255, al = Math.Max(t, h); px[y * W + x] = al << 24 | c << 16 | c << 8 | c;
                            }
                        System.Runtime.InteropServices.Marshal.Copy(px, 0, d.Scan0, px.Length); bm.UnlockBits(d);
                        using (var o = new MemoryStream()) { bm.Save(o, System.Drawing.Imaging.ImageFormat.Png); png = o.ToArray(); }
                    }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            HttpServer.Send(s, 200, "image/png", png, "Cache-Control: max-age=3600\r\n");
        }
        public static bool TypeUsed { get { return (Mono.Utc - PrecipType.Asked).TotalMinutes < 30; } }
        public static object TypeValid() { var p = PrecipType.Newest(); return p == null || !p.Fresh ? null : (object)Jobs.Epoch(p.Valid); }

        // ---- Lightning: NOAA nowCOAST's 15-minute lightning strike density (about an 8 km grid, the Americas and Pacific),
        // fetched as map tiles from its WMS and kept for offline use like the radar.
        static readonly System.Text.RegularExpressions.Regex LtgRx = new System.Text.RegularExpressions.Regex(@"^/wxl/(\d{1,2})/(\d{1,7})/(\d{1,7})\.png$");
        static string LtgBase { get { var v = Settings.Get("wxLtgBase"); return string.IsNullOrEmpty(v) ? "https://nowcoast.noaa.gov/geoserver/observations/lightning_detection/ows" : v; } }
        static string ltgLayer; static DateTime ltgLayerAt;
        static readonly byte[] EmptyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
        // The layer's name is read from the service's own list once a day, so a rename at NOAA doesn't break it.
        static string LtgLayer()
        {
            var fixedName = Settings.Get("wxLtgLayer"); if (!string.IsNullOrEmpty(fixedName)) return fixedName;
            if (ltgLayer != null && (Mono.Utc - ltgLayerAt).TotalHours < 24) return ltgLayer;
            try
            {
                var xml = Encoding.UTF8.GetString(Http(LtgBase + "?service=WMS&version=1.1.1&request=GetCapabilities", "application/xml"));
                var names = System.Text.RegularExpressions.Regex.Matches(xml, @"<Name>([^<]+)</Name>").Cast<System.Text.RegularExpressions.Match>().Select(x => x.Groups[1].Value.Trim()).ToList();
                var pick = names.FirstOrDefault(n => n.IndexOf("lightning", StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("density", StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? names.FirstOrDefault(n => n.IndexOf("lightning", StringComparison.OrdinalIgnoreCase) >= 0 && n.Contains("_"));
                if (pick != null) { ltgLayer = pick; ltgLayerAt = Mono.Utc; return pick; }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            return ltgLayer ?? "ldn_lightning_strike_density";
        }
        public static DateTime LtgAt;
        public static void LightningTile(string path, Stream s)
        {
            var m = LtgRx.Match(path);
            int z = m.Success ? int.Parse(m.Groups[1].Value) : 99;
            if (z > 10) { HttpServer.Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("no such tile")); return; }
            LtgAt = Mono.Utc;
            int x = int.Parse(m.Groups[2].Value), y = int.Parse(m.Groups[3].Value);
            string file = Path.Combine(Dir, "lightning", z.ToString(), x.ToString(), y + ".png");
            try { if (File.Exists(file) && Mono.FileMinutes(file) < 4 && Mono.Utc > forceUntil) { HttpServer.Send(s, 200, "image/png", File.ReadAllBytes(file)); return; } } catch (Exception qx) { Noticed.Note(qx); }
            try
            {
                // the tile's corners in Web Mercator metres
                double n = Math.Pow(2, z), w = 40075016.68557849 / n, o = 20037508.342789244;
                double minx = -o + x * w, maxx = minx + w, maxy = o - y * w, miny = maxy - w;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string url = LtgBase + "?service=WMS&version=1.1.1&request=GetMap&layers=" + Uri.EscapeDataString(LtgLayer()) + "&styles=&srs=EPSG:3857&bbox="
                    + string.Join(",", new[] { minx, miny, maxx, maxy }.Select(v => v.ToString("0.###", inv))) + "&width=256&height=256&format=image/png&transparent=true";
                var data = Http(url, "image/png");
                if (data.Length < 8 || data[0] != 0x89 || data[1] != 0x50) { ltgLayerAt = DateTime.MinValue; throw new Exception("NOAA lightning service answered: " + Encoding.UTF8.GetString(data, 0, Math.Min(200, data.Length))); }
                Net.Ok("lightning");
                try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file, data); } catch (Exception qx) { Noticed.Note(qx); }
                HttpServer.Send(s, 200, "image/png", data);
            }
            catch (Exception ex)
            {
                Net.Fail("lightning", ex.Message);
                // Saved lightning shows while offline only while it's under 30 minutes old, so old strikes don't look current.
                if (File.Exists(file) && Mono.FileMinutes(file) < 30) { HttpServer.Send(s, 200, "image/png", File.ReadAllBytes(file)); return; }
                HttpServer.Send(s, 200, "image/png", EmptyPng);
            }
        }
        // Where the busiest lightning is in a map view (for the flashing bolts), and the nearest lightning to a point
        // (for the distance line). Reads one NOAA picture of the area and looks at its colored pixels.
        class LtgView { public DateTime At; public List<double[]> Px = new List<double[]>(); public int W, H; }
        static readonly Dictionary<string, LtgView> ltgViews = new Dictionary<string, LtgView>();
        static DateTime ltgNearAt = DateTime.MinValue;   // last time lightning was inside 10 miles of your station
        static double Y3857(double lat) { lat = Math.Max(-85, Math.Min(85, lat)); return Math.Log(Math.Tan(Math.PI / 4 + lat * Math.PI / 360)) * 6378137; }
        static double Lat3857(double y) { return (2 * Math.Atan(Math.Exp(y / 6378137)) - Math.PI / 2) * 180 / Math.PI; }
        static LtgView LtgRead(double s, double w, double n, double e)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string key = string.Join(",", new[] { s, w, n, e }.Select(v => v.ToString("0.00", inv)));
            LtgView v0;
            lock (ltgViews) { if (ltgViews.TryGetValue(key, out v0) && (Mono.Utc - v0.At).TotalMinutes < 4 && Mono.Utc > forceUntil) return v0; }
            double minx = w * 20037508.342789244 / 180, maxx = e * 20037508.342789244 / 180, miny = Y3857(s), maxy = Y3857(n);
            int W = 512, H = Math.Max(64, Math.Min(768, (int)Math.Round(512 * (maxy - miny) / Math.Max(1, maxx - minx))));
            string url = LtgBase + "?service=WMS&version=1.1.1&request=GetMap&layers=" + Uri.EscapeDataString(LtgLayer()) + "&styles=&srs=EPSG:3857&bbox="
                + string.Join(",", new[] { minx, miny, maxx, maxy }.Select(x => x.ToString("0.###", inv))) + "&width=" + W + "&height=" + H + "&format=image/png&transparent=true";
            try
            {
                var data = Http(url, "image/png");
                if (data.Length < 8 || data[0] != 0x89) throw new Exception("not a picture");
                Net.Ok("lightning");
                var v = new LtgView { At = Mono.Utc, W = W, H = H };
                using (var ms = new MemoryStream(data)) using (var bmp = new System.Drawing.Bitmap(ms))
                    for (int y = 0; y < bmp.Height; y += 2) for (int x = 0; x < bmp.Width; x += 2)
                    {
                        var c = bmp.GetPixel(x, y); if (c.A < 60) continue;
                        double lon = (minx + (x + .5) / bmp.Width * (maxx - minx)) * 180 / 20037508.342789244, lat = Lat3857(maxy - (y + .5) / bmp.Height * (maxy - miny));
                        v.Px.Add(new[] { lat, lon, x, y });
                    }
                lock (ltgViews) { if (ltgViews.Count > 40) ltgViews.Clear(); ltgViews[key] = v; }
                return v;
            }
            catch (Exception ex)
            {
                Net.Fail("lightning", ex.Message);
                lock (ltgViews) { if (ltgViews.TryGetValue(key, out v0) && (Mono.Utc - v0.At).TotalMinutes < 30) return v0; }
                return null;
            }
        }
        // Miles to the nearest lightning on NOAA's map (999: none within about 55 miles), or NaN when it can't be read now
        public static long LtgNearLooked;
        public static double LightningNear(double lat, double lon)
        {
            double dLat = .8, dLon = .8 / Math.Max(.2, Math.Cos(lat * Math.PI / 180)); var v = LtgRead(lat - dLat, lon - dLon, lat + dLat, lon + dLon); if (v == null) return double.NaN;
            LtgNearLooked = Jobs.Epoch(v.At); return v.Px.Count == 0 ? 999 : v.Px.Min(p => Miles(lat, lon, p[0], p[1]));
        }
        public static Dictionary<string, object> LightningSpots(double s, double w, double n, double e, double lat, double lon)
        {
            LtgAt = Mono.Utc;
            var res = new Dictionary<string, object>();
            var spots = new List<object>();
            if (!double.IsNaN(s) && n > s && e > w && n - s < 40 && e - w < 60)
            {
                var v = LtgRead(s, w, n, e);
                if (v != null)
                {
                    // count colored pixels in 32 px cells; keep the busiest cells, spread apart
                    var cells = v.Px.GroupBy(p => ((int)p[2] / 32) * 1000 + (int)p[3] / 32).Select(g => new { n = g.Count(), lat = g.Average(p => p[0]), lon = g.Average(p => p[1]), cx = g.Average(p => p[2]), cy = g.Average(p => p[3]) })
                        .Where(c => c.n >= 12).OrderByDescending(c => c.n).ToList();
                    var keep = cells.Take(0).ToList();
                    foreach (var c in cells) { if (keep.Count >= 8) break; if (keep.All(k => Math.Abs(k.cx - c.cx) + Math.Abs(k.cy - c.cy) > 90)) keep.Add(c); }
                    foreach (var c in keep) spots.Add(new Dictionary<string, object> { { "lat", Math.Round(c.lat, 4) }, { "lon", Math.Round(c.lon, 4) }, { "n", c.n } });
                    res["at"] = Jobs.Epoch(v.At);
                }
            }
            res["spots"] = spots;
            if (!double.IsNaN(lat) && !double.IsNaN(lon))
            {
                // about 55 miles each way around your station, enough for the 30 mile ring
                double dLat = .8, dLon = .8 / Math.Max(.2, Math.Cos(lat * Math.PI / 180));
                var v = LtgRead(lat - dLat, lon - dLon, lat + dLat, lon + dLon);
                if (v != null)
                {
                    double best = double.MaxValue; double[] bp = null;
                    foreach (var p in v.Px) { double d = Miles(lat, lon, p[0], p[1]); if (d < best) { best = d; bp = p; } }
                    if (bp != null)
                    {
                        double y = Math.Sin((bp[1] - lon) * Math.PI / 180) * Math.Cos(bp[0] * Math.PI / 180), x = Math.Cos(lat * Math.PI / 180) * Math.Sin(bp[0] * Math.PI / 180) - Math.Sin(lat * Math.PI / 180) * Math.Cos(bp[0] * Math.PI / 180) * Math.Cos((bp[1] - lon) * Math.PI / 180);
                        double brg = (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
                        if (best < 10 && v.At > ltgNearAt) ltgNearAt = v.At;
                        res["near"] = new Dictionary<string, object> { { "mi", Math.Round(best, 1) }, { "brg", Math.Round(brg) }, { "lat", Math.Round(bp[0], 4) }, { "lon", Math.Round(bp[1], 4) } };
                    }
                    res["checked"] = Jobs.Epoch(v.At);
                }
                var ts = Tempest.NearStrike();
                if (ts != null)
                {
                    double mi = ts[1] * 0.621371;
                    res["tempest"] = new Dictionary<string, object> { { "mi", Math.Round(mi, 1) }, { "at", (long)ts[0] }, { "sure", ts[3] == 1 } };
                    var at = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ts[0]);
                    if (mi < 10 && ts[3] == 1 && at > ltgNearAt) ltgNearAt = at;
                }
                if (ltgNearAt > DateTime.MinValue) res["within10At"] = Jobs.Epoch(ltgNearAt);
            }
            return res;
        }
        static double Miles(double a1, double o1, double a2, double o2)
        {
            double r = 3958.8, p1 = a1 * Math.PI / 180, p2 = a2 * Math.PI / 180, dp = p2 - p1, dl = (o2 - o1) * Math.PI / 180;
            double h = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
            return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(h)));
        }
        public static byte[] FetchTile(string layer, int z, int x, int y)
        {
            var data = Http(Base + layer + "/" + z + "/" + x + "/" + y + ".png", null); Net.Ok("radar"); return data;
        }
        // The Refresh button: fetch radar and warnings again now instead of waiting.
        static DateTime forceUntil = DateTime.MinValue;
        public static void ForceRefresh() { radarValidAt = DateTime.MinValue; forceUntil = Mono.Utc.AddSeconds(90); lock (ag) alertsFetched = DateTime.MinValue; ThreadPool.QueueUserWorkItem(_ => { try { RadarInfo(); Refresh(); } catch (Exception qx) { Noticed.Note(qx); } }); }
        // When the current radar picture was made (from IEM's metadata), saved for offline.
        static DateTime radarValidAt; static string radarValid;
        public static Dictionary<string, object> RadarInfo()
        {
            RadarUsedFlag = true;
            var demo = Demo.RadarValid(); if (demo != null) return new Dictionary<string, object> { { "valid", demo }, { "online", true }, { "recorded", true } };
            if ((Mono.Utc - radarValidAt).TotalMinutes >= 2 || radarValid == null)
            {
                try
                {
                    var j = Encoding.UTF8.GetString(Http(Settings.Get("wxRadarMeta") ?? "https://mesonet.agron.iastate.edu/data/gis/images/4326/USCOMP/n0q_0.json", "application/json"));
                    var d = Program.Json.DeserializeObject(j) as Dictionary<string, object>; var meta = d != null && d.ContainsKey("meta") ? d["meta"] as Dictionary<string, object> : null;
                    if (meta != null && meta.ContainsKey("valid")) { radarValid = Convert.ToString(meta["valid"]); radarValidAt = Mono.Utc; Net.Ok("radar"); try { Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "radar-valid.txt"), radarValid); } catch (Exception qx) { Noticed.Note(qx); } }
                }
                catch (Exception ex) { Net.Fail("radar", ex.Message); radarValidAt = Mono.Utc.AddMinutes(-1); try { if (radarValid == null && File.Exists(Path.Combine(Dir, "radar-valid.txt"))) radarValid = File.ReadAllText(Path.Combine(Dir, "radar-valid.txt")).Trim(); } catch (Exception qx) { Noticed.Note(qx); } }
            }
            return new Dictionary<string, object> { { "valid", radarValid }, { "online", Net.Online }, { "types", TypeValid() } };
        }
        public static string RadarSaved()
        {
            try { var f = Path.Combine(Dir, "radar-valid.txt"); if (!File.Exists(f)) return ""; DateTime v; return DateTime.TryParse(File.ReadAllText(f).Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out v) ? "Last picture " + v.ToLocalTime().ToString("HH:mm") : ""; }
            catch { return ""; }
        }
        // ---- NWS warnings: all active alerts (fetched at most every 5 minutes), filtered to the map view; plus the ones at your station.
        static readonly object ag = new object();
        static List<Dictionary<string, object>> alerts; static DateTime alertsFetched;
        static string AlertFile { get { return Path.Combine(Dir, "alerts.json"); } }
        public static string AlertsSaved() { lock (ag) return alerts == null ? "" : alerts.Count(Live) + " active, saved " + (alertsFetched == DateTime.MinValue ? "" : alertsFetched.ToLocalTime().ToString("HH:mm")); }
        static string S(Dictionary<string, object> o, string k) { object v; return o != null && o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static bool Live(Dictionary<string, object> f)
        {
            var p = f["properties"] as Dictionary<string, object>; DateTime t;
            string end = S(p, "ends").Length > 0 ? S(p, "ends") : S(p, "expires");
            return !DateTime.TryParse(end, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out t) || t > DateTime.UtcNow;
        }
        static void Refresh()
        {
            lock (ag)
            {
                if (alerts != null && (Mono.Utc - alertsFetched).TotalMinutes < 5) return;
                if (alerts == null) try { if (File.Exists(AlertFile)) { alerts = Parse(File.ReadAllText(AlertFile)); alertsFetched = Mono.Utc.AddMinutes(-Math.Min(1e6, Mono.FileMinutes(AlertFile))); if ((Mono.Utc - alertsFetched).TotalMinutes < 5) return; } } catch (Exception qx) { Noticed.Note(qx); }
            }
            try
            {
                var text = Encoding.UTF8.GetString(Http(NwsBase + "/alerts/active?status=actual", "application/geo+json"));
                var list = Parse(text); Net.Ok("alerts");
                lock (ag) { alerts = list; alertsFetched = Mono.Utc; }
                try { Directory.CreateDirectory(Dir); File.WriteAllText(AlertFile, text); } catch (Exception qx) { Noticed.Note(qx); }
            }
            catch (Exception ex) { Net.Fail("alerts", ex.Message); lock (ag) { alertsFetched = Mono.Utc.AddMinutes(-4); if (alerts == null) alerts = new List<Dictionary<string, object>>(); } }
        }
        static List<Dictionary<string, object>> Parse(string text)
        {
            var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 400 };
            var d = ser.DeserializeObject(text) as Dictionary<string, object>;
            var f = d != null && d.ContainsKey("features") ? d["features"] as object[] : null;
            return f == null ? new List<Dictionary<string, object>>() : f.OfType<Dictionary<string, object>>().ToList();
        }
        static void Box(object coords, ref double s, ref double w, ref double n, ref double e)
        {
            var a = coords as object[]; if (a == null) return;
            if (a.Length >= 2 && !(a[0] is object[])) { double lon = Convert.ToDouble(a[0]), lat = Convert.ToDouble(a[1]); s = Math.Min(s, lat); n = Math.Max(n, lat); w = Math.Min(w, lon); e = Math.Max(e, lon); return; }
            foreach (var x in a) Box(x, ref s, ref w, ref n, ref e);
        }
        static Dictionary<string, object> Slim(Dictionary<string, object> f)
        {
            var p = f["properties"] as Dictionary<string, object>;
            return new Dictionary<string, object> { { "id", S(f, "id") }, { "event", S(p, "event") }, { "headline", S(p, "headline") }, { "severity", S(p, "severity") }, { "area", S(p, "areaDesc") },
                { "expires", S(p, "ends").Length > 0 ? S(p, "ends") : S(p, "expires") }, { "desc", S(p, "description") }, { "instr", S(p, "instruction") }, { "geometry", f.ContainsKey("geometry") ? f["geometry"] : null } };
        }
        public static Dictionary<string, object> Alerts(double s0, double w0, double n0, double e0, double? lat, double? lon)
        {
            AlertsUsedFlag = true; AlertsAt = Mono.Utc;
            Refresh();
            List<Dictionary<string, object>> all; DateTime at; lock (ag) { all = alerts ?? new List<Dictionary<string, object>>(); at = alertsFetched; }
            var inView = new List<object>();
            foreach (var f in all.Where(Live))
            {
                var g = f.ContainsKey("geometry") ? f["geometry"] as Dictionary<string, object> : null; if (g == null || !g.ContainsKey("coordinates")) continue;
                double s = 90, w = 180, n = -90, e = -180; Box(g["coordinates"], ref s, ref w, ref n, ref e);
                if (n < s0 || s > n0 || e < w0 || w > e0) continue;
                inView.Add(Slim(f)); if (inView.Count >= 150) break;
            }
            return new Dictionary<string, object> { { "alerts", inView }, { "atStation", lat.HasValue ? AtPoint(lat.Value, lon.Value) : new List<object>() }, { "fetched", at == DateTime.MinValue ? (object)null : Jobs.Epoch(at) }, { "online", Net.Online } };
        }
        // Alerts covering your station, including county/zone-wide ones without an outline (asked separately, every 5 minutes).
        static List<object> atPt = new List<object>(); static DateTime atPtAt; static string atPtKey = "";
        static List<object> AtPoint(double lat, double lon)
        {
            string key = lat.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "," + lon.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            if (key == atPtKey && (Mono.Utc - atPtAt).TotalMinutes < 5) return atPt.Cast<Dictionary<string, object>>().Where(x => { DateTime t; return !DateTime.TryParse(S(x, "expires"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out t) || t > DateTime.UtcNow; }).Cast<object>().ToList();
            try
            {
                var list = Parse(Encoding.UTF8.GetString(Http(NwsBase + "/alerts/active?status=actual&point=" + key, "application/geo+json")));
                atPt = list.Where(Live).Select(f => { var x = Slim(f); x.Remove("geometry"); return (object)x; }).ToList(); atPtAt = Mono.Utc; atPtKey = key; Net.Ok("alerts");
            }
            catch (Exception ex) { Net.Fail("alerts", ex.Message); atPtAt = Mono.Utc.AddMinutes(-4); }
            return atPt;
        }
    }

    // The latest weather report from each station: from a position with the weather symbol, or from a
    // positionless "_" report (which the position caches don't keep). Lets the shared map show readings.
    static class WxCache
    {
        static readonly object gate = new object();
        static readonly Dictionary<string, KeyValuePair<long, string>> last = new Dictionary<string, KeyValuePair<long, string>>();
        public static void Add(string line, long ts)
        {
            try
            {
                int c = line.IndexOf(':'), gt = line.IndexOf('>'); if (c < 0 || gt < 1 || c + 10 > line.Length) return;
                string info = line.Substring(c + 1);
                if (info[0] != '_') return;
                lock (gate) { last[line.Substring(0, gt).TrimEnd('*')] = new KeyValuePair<long, string>(ts, info.Substring(9)); if (last.Count > 5000) last.Remove(last.OrderBy(x => x.Value.Key).First().Key); }
            }
            catch (Exception qx) { Noticed.Note(qx); }
        }
        public static void Attach(Dictionary<string, object> item, Aprs p, long ts)
        {
            string text = p.SymC == "_" ? p.Comment : null; long at = ts;
            KeyValuePair<long, string> w; bool have;
            lock (gate) have = last.TryGetValue(p.Src ?? "", out w);
            if (have && !p.IsObj && (text == null || Parse(text) == null || w.Key > ts)) { text = w.Value; at = w.Key; }
            var d = Parse(text); if (d == null) return;
            item["wx"] = d; item["wxts"] = at;
        }
        static System.Text.RegularExpressions.Match M(string s, string rx) { return System.Text.RegularExpressions.Regex.Match(s, rx); }
        // Same reading rules as the page's aprsWx: wind dir/speed mph, gust, temperature F, humidity, pressure, rain (inches)
        public static Dictionary<string, object> Parse(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var w = new Dictionary<string, object>(); System.Text.RegularExpressions.Match m;
            Func<string, bool> num = x => x.Any(char.IsDigit);
            if ((m = M(s, @"^(\d{3}|\.{3}|\s{3})/(\d{3}|\.{3}|\s{3})")).Success) { if (num(m.Groups[1].Value)) w["dir"] = int.Parse(m.Groups[1].Value); if (num(m.Groups[2].Value)) w["spd"] = int.Parse(m.Groups[2].Value); s = s.Substring(7); }
            else if ((m = M(s, @"^c(\d{3}|\.{3})s(\d{3}|\.{3})")).Success) { if (num(m.Groups[1].Value)) w["dir"] = int.Parse(m.Groups[1].Value); if (num(m.Groups[2].Value)) w["spd"] = int.Parse(m.Groups[2].Value); s = s.Substring(8); }
            if ((m = M(s, @"g(\d{3})")).Success) w["gust"] = int.Parse(m.Groups[1].Value);
            if ((m = M(s, @"t(-?\d{2,3})")).Success) w["tf"] = int.Parse(m.Groups[1].Value);
            if ((m = M(s, @"h(\d{2})")).Success) { int h = int.Parse(m.Groups[1].Value); w["hum"] = h == 0 ? 100 : h; }
            if ((m = M(s, @"b(\d{5})")).Success) w["mb"] = int.Parse(m.Groups[1].Value) / 10.0;
            if ((m = M(s, @"r(\d{3})")).Success) w["r1"] = int.Parse(m.Groups[1].Value) / 100.0;
            if ((m = M(s, @"p(\d{3})")).Success) w["r24"] = int.Parse(m.Groups[1].Value) / 100.0;
            if ((m = M(s, @"P(\d{3})")).Success) w["rMid"] = int.Parse(m.Groups[1].Value) / 100.0;
            return w.ContainsKey("tf") || w.ContainsKey("spd") ? w : null;
        }
    }
}
