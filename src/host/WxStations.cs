// CommsUnit. Other weather stations than the Tempest: Davis WeatherLink Live, which is asked once a minute, and Ecowitt and Ambient, which
// send their readings here. All over your own network. Each reading is turned into the Tempest's own form, so everything else (the page, the
// map, APRS, linked CommsUnits, the Roku) works the same whichever station it is.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace CommsUnit
{
    static class WxStations
    {
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        public static string Kind { get { var v = Settings.Get("wxKind"); return v == "davis" || v == "ecowitt" || v == "ambient" ? v : "tempest"; } }
        public static string Brand { get { switch (Kind) { case "davis": return "Davis station"; case "ecowitt": return "Ecowitt station"; case "ambient": return "Ambient station"; default: return "Tempest"; } } }
        public static int Port { get { int p; return int.TryParse(Settings.Get("wxUpPort"), out p) && p > 1024 && p < 65536 ? p : 8098; } }
        public static string Addr { get { return (Settings.Get("wxAddr") ?? "").Trim(); } }
        static TcpListener listener; static volatile int gen;
        static double N(Dictionary<string, object> d, string k) { object v; double x; return d != null && d.TryGetValue(k, out v) && v != null && double.TryParse(Convert.ToString(v, Inv), System.Globalization.NumberStyles.Float, Inv, out x) ? x : double.NaN; }

        public static void Start()
        {
            Stop(); int g = gen; lock (gate) { seen.Clear(); rainWas = double.NaN; lastObs = 0; lastStrikes = double.NaN; gustMax = double.NaN; }
            if (Kind == "davis") { if (Addr.Length == 0) { Tempest.Say("error", "Type the WeatherLink Live's address below"); return; } new Thread(() => Davis(g)) { IsBackground = true, Name = "weatherlink" }.Start(); }
            else
            {
                try { var l = new TcpListener(IPAddress.Any, Port); l.Start(); listener = l; Tempest.Say("listening", "Waiting for the " + Brand + " on port " + Port); new Thread(() => { while (g == gen) { TcpClient c; try { c = l.AcceptTcpClient(); } catch { if (g != gen) return; Thread.Sleep(200); continue; } ThreadPool.QueueUserWorkItem(_ => { try { Upload(c); } catch (Exception qx) { Noticed.Note(qx); } finally { c.Close(); } }); } }) { IsBackground = true, Name = "weather-in" }.Start(); }
                catch (Exception ex) { Tempest.Say("error", "Can't listen on port " + Port + ": " + ex.Message); }
            }
        }
        public static void Stop() { gen++; try { if (listener != null) listener.Stop(); } catch (Exception qx) { Noticed.Note(qx); } listener = null; }

        // ---- Davis WeatherLink Live: http://<its address>/v1/current_conditions, on the local network, no account needed
        static void Davis(int g)
        {
            bool failed = false; Tempest.Say("listening", "Asking the WeatherLink Live at " + Addr);
            while (g == gen)
            {
                try
                {
                    string a = Addr; if (a.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) a = a.Substring(7); var rq = (HttpWebRequest)WebRequest.Create("http://" + a.TrimEnd('/') + "/v1/current_conditions"); rq.Timeout = 10000; rq.Proxy = null; string t;
                    using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream())) t = sr.ReadToEnd(); if (g != gen) return; DavisRead(t); failed = false;
                }
                catch (Exception ex) { if (g != gen) return; if (!failed) Log.Write("Weather: the WeatherLink Live at " + Addr + ": " + ex.Message); failed = true; Tempest.Say("error", ex is WebException ? "The WeatherLink Live at " + Addr + " doesn't answer. Check its address" : "The WeatherLink Live: " + ex.Message); }
                for (int i = 0; i < (Devices.Fake ? 5 : 60) && g == gen; i++) Thread.Sleep(Devices.Fake ? 200 : 1000);
            }
        }
        static void DavisRead(string json)
        {
            var d = Program.Json.DeserializeObject(json) as Dictionary<string, object>; object o; var data = d != null && d.TryGetValue("data", out o) ? o as Dictionary<string, object> : null; if (data == null) throw new Exception("its answer couldn't be read.");
            var rows = ((data.TryGetValue("conditions", out o) ? o as System.Collections.IEnumerable : null) ?? new object[0]).Cast<object>().OfType<Dictionary<string, object>>().ToList();
            var s = rows.Where(r => N(r, "data_structure_type") == 1).OrderBy(r => double.IsNaN(N(r, "temp"))).FirstOrDefault(); if (s == null) throw new Exception("it doesn't hear a weather station."); var wind = double.IsNaN(N(s, "wind_speed_last")) ? rows.FirstOrDefault(r => N(r, "data_structure_type") == 1 && !double.IsNaN(N(r, "wind_speed_last"))) ?? s : s; var bar = rows.FirstOrDefault(r => N(r, "data_structure_type") == 3);
            double size = N(s, "rain_size") == 2 ? .2 : N(s, "rain_size") == 3 ? .1 : N(s, "rain_size") == 4 ? .0254 : .254, gust = N(wind, "wind_speed_hi_last_2_min"), avg = N(wind, "wind_speed_avg_last_1_min"); if (double.IsNaN(avg)) avg = N(wind, "wind_speed_last"); double dir = N(wind, "wind_dir_scalar_avg_last_1_min"); if (double.IsNaN(dir)) dir = N(wind, "wind_dir_last");
            Take(Convert.ToString(data.ContainsKey("did") ? data["did"] : ""), C(N(s, "temp")), N(s, "hum"), Mph(avg), Mph(gust), dir, In(N(bar, "bar_absolute")), N(s, "rainfall_daily") * size, N(s, "solar_rad"), N(s, "uv_index"), double.NaN, double.NaN, Mph(N(wind, "wind_speed_last")), N(wind, "wind_dir_last"));
        }
        static double C(double f) { return (f - 32) * 5 / 9; }
        static double Mph(double v) { return v / 2.23694; }
        static double In(double hg) { return hg * 33.8639; }

        // ---- Ecowitt's and Ambient's "customized upload": one small web request a minute or so, by GET or POST
        static void Upload(TcpClient c)
        {
            var ip = ((IPEndPoint)c.Client.RemoteEndPoint).Address; var b = ip.GetAddressBytes(); if (b.Length == 4 && !(b[0] == 10 || b[0] == 127 || b[0] == 169 || b[0] == 44 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] < 128))) return;   // from your own network only
            c.ReceiveTimeout = 8000; c.SendTimeout = 8000; var st = c.GetStream(); var all = new MemoryStream(); var buf = new byte[4096]; int n, head = -1, want = 0; string h = "";
            while ((n = st.Read(buf, 0, buf.Length)) > 0)
            {
                all.Write(buf, 0, n); if (all.Length > 32768) return; var t = Encoding.ASCII.GetString(all.ToArray());
                if (head < 0) { head = t.IndexOf("\r\n\r\n", StringComparison.Ordinal); if (head < 0) continue; h = t.Substring(0, head); var m = System.Text.RegularExpressions.Regex.Match(h, @"(?im)^content-length:\s*(\d+)"); want = m.Success ? Math.Min(32768, int.Parse(m.Groups[1].Value)) : 0; }
                if (t.Length >= head + 4 + want) { string first = h.Split('\n')[0].Trim(), body = t.Substring(head + 4); var w = first.Split(' '); int q = w.Length > 1 ? w[1].IndexOfAny(new[] { '?', '&' }) : -1; string u = (q >= 0 ? w[1].Substring(q + 1) : "") + "&" + body; bool ok = Form(u, ip.ToString()); var r = Encoding.ASCII.GetBytes("HTTP/1.1 " + (ok ? "200 OK" : "400 Bad Request") + "\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nConnection: close\r\n\r\n" + (ok ? "OK" : "NO")); st.Write(r, 0, r.Length); return; }
            }
        }
        static bool Form(string q, string from)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); foreach (var kv in q.Split('&', '?')) { int e = kv.IndexOf('='); if (e > 0) d[kv.Substring(0, e).Trim()] = Uri.UnescapeDataString(kv.Substring(e + 1).Trim().Replace('+', ' ')); }
            if (double.IsNaN(N(d, "tempf")) && double.IsNaN(N(d, "windspeedmph")) && double.IsNaN(N(d, "baromabsin"))) return false;
            double rain = N(d, "dailyrainin"); if (double.IsNaN(rain)) rain = N(d, "drain_piezo"); double km = N(d, "lightning"); if (double.IsNaN(km)) km = N(d, "lightning_distance"); double num = N(d, "lightning_num"); if (double.IsNaN(num)) num = N(d, "lightning_day"); double bar = N(d, "baromabsin"); if (double.IsNaN(bar)) bar = N(d, "absbaro");
            object ty; Take((d.TryGetValue("stationtype", out ty) ? Convert.ToString(ty) + ", " : "") + from, C(N(d, "tempf")), N(d, "humidity"), Mph(N(d, "windspeedmph")), Mph(N(d, "windgustmph")), N(d, "winddir"), In(bar), rain * 25.4, N(d, "solarradiation"), N(d, "uv"), num, km, Mph(N(d, "windspeedmph")), N(d, "winddir")); return true;
        }

        // ---- a reading from any of them. A minute apart at most, as the Tempest's are; the gust is the strongest since the last one.
        static readonly object gate = new object(); static readonly Dictionary<string, KeyValuePair<long, double>> seen = new Dictionary<string, KeyValuePair<long, double>>(); static double rainWas = double.NaN, lastStrikes = double.NaN, gustMax = double.NaN; static long lastObs;
        // The value, or the last one from the ten minutes before when a sensor skipped one
        static double Hold(string k, double v, double lo, double hi) { KeyValuePair<long, double> o; if (!double.IsNaN(v) && v >= lo && v <= hi) { seen[k] = new KeyValuePair<long, double>(Mono.Ms, v); return v; } return seen.TryGetValue(k, out o) && Mono.Ms - o.Key < 600000 ? o.Value : double.NaN; }
        static void Take(string serial, double t, double rh, double wind, double gust, double dir, double mb, double rainDay, double solar, double uv, double strikes, double km, double windNow, double dirNow)
        {
            var send = new List<Dictionary<string, object>>(); string missing = null; long now = DateTimeOffsetNow();
            lock (gate)
            {
                t = Hold("t", t, -60, 65); rh = Hold("rh", rh, 0, 100); wind = Hold("w", wind, 0, 120); dir = Hold("d", dir, 0, 360); mb = Hold("p", mb, 500, 1100); solar = Hold("s", solar, 0, 2000); uv = Hold("u", uv, 0, 25); gust = gust >= 0 && gust < 150 ? gust : double.NaN; if (double.IsNaN(dir)) dir = 0;
                if (!double.IsNaN(windNow) && windNow >= 0 && windNow < 120) send.Add(new Dictionary<string, object> { { "type", "rapid_wind" }, { "ob", new object[] { now, windNow, double.IsNaN(dirNow) ? dir : dirNow } } });
                if (!double.IsNaN(gust)) gustMax = double.IsNaN(gustMax) ? gust : Math.Max(gustMax, gust);
                if (!double.IsNaN(strikes)) { if (strikes > lastStrikes && km >= 0) send.Add(new Dictionary<string, object> { { "type", "evt_strike" }, { "evt", new object[] { now, km, 0 } } }); lastStrikes = strikes; }   // not the count it starts with
                missing = double.IsNaN(t) ? "temperature" : double.IsNaN(rh) ? "humidity" : double.IsNaN(wind) ? "wind" : double.IsNaN(mb) ? "pressure" : null;
                if (missing == null && (lastObs == 0 || Mono.Ms - lastObs > (Devices.Fake ? 400 : 55000)))
                {
                    double rain = 0;
                    if (rainDay >= 0 && rainDay < 2000)
                    {
                        // The station counts the day's rain; here it's kept by the minute. After a start, what fell meanwhile is added, but not around midnight, when the two days may not match.
                        if (double.IsNaN(rainWas)) { var tod = DateTime.Now.TimeOfDay.TotalMinutes; rain = tod > 20 && tod < 1420 ? Math.Max(0, rainDay - Tempest.RainToday()) : 0; if (rain < .05) rain = 0; } else rain = rainDay >= rainWas - .001 ? Math.Max(0, rainDay - rainWas) : rainDay; rainWas = rainDay;
                    }
                    lastObs = Mono.Ms; double g = double.IsNaN(gustMax) ? wind : Math.Max(wind, gustMax); gustMax = double.NaN; double s0 = double.IsNaN(solar) ? 0 : solar;
                    send.Add(new Dictionary<string, object> { { "type", "obs_st" }, { "serial_number", serial }, { "obs", new object[] { new object[] { now, wind, wind, g, dir, 60, mb, t, rh, Math.Round(s0 * 126.7), double.IsNaN(uv) ? 0 : uv, s0, Math.Round(rain, 3), rain > 0 ? 1 : 0, 0, 0, null, 1 } } } });
                }
            }
            foreach (var m in send) Tempest.Handle(Program.Json.Serialize(m), ""); if (missing != null) Tempest.Say("listening", "The " + Brand + " answers, but gives no " + missing + " from outdoors yet");
        }
        static long DateTimeOffsetNow() { return Jobs.Now() / 1000; }

        // Windows Firewall, like the shared map's: this port, from private networks
        public static void AllowFirewall()
        {
            if (!Program.IsWindows) throw new Exception("Only on Windows."); var psi = new ProcessStartInfo("netsh.exe", "advfirewall firewall delete rule name=\"CommsUnit weather station\"") { CreateNoWindow = true, UseShellExecute = false }; try { if (Program.ServiceMode) Process.Start(psi).WaitForExit(10000); } catch (Exception qx) { Noticed.Note(qx); }
            psi = new ProcessStartInfo("netsh.exe", "advfirewall firewall add rule name=\"CommsUnit weather station\" dir=in action=allow protocol=TCP localport=" + Port + " profile=private,domain") { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden }; if (Program.ServiceMode) psi.UseShellExecute = false; else { psi.UseShellExecute = true; psi.Verb = "runas"; } Process.Start(psi).WaitForExit(30000);
        }
    }
}
