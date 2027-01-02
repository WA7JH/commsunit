// CommsUnit. 3.96.0: finds the Rokus on this network, so nobody has to look up an address. A Roku answers the standard SSDP search for
// "roku:ecp"; then it's asked for its name, its model and whether developer mode is on. Nothing on the Roku is changed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CommsUnit
{
    static class RokuFind
    {
        class Seen { public string Ip, Id; public int Port; }
        static string Head(string reply, string name) { var m = Regex.Match(reply, "^" + name + @"\s*:\s*(.*?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline); return m.Success ? m.Groups[1].Value : ""; }
        static void Ask(string from, Dictionary<string, Seen> found)
        {
            try
            {
                // With the pretend devices of the checks, the search goes to a pretend Roku
                var to = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900); int fake; if (Devices.Fake && int.TryParse(Settings.Get("rokuSearchPort"), out fake)) { to = new IPEndPoint(IPAddress.Loopback, fake); from = "127.0.0.1"; }
                using (var u = new UdpClient(new IPEndPoint(IPAddress.Parse(from), 0)))
                {
                    var b = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHost: 239.255.255.250:1900\r\nMan: \"ssdp:discover\"\r\nST: roku:ecp\r\nMX: 2\r\n\r\n");
                    long t0 = Mono.Ms; int sent = 0; u.Client.ReceiveTimeout = 300;
                    while (Mono.Ms - t0 < 3500)
                    {
                        if (sent < 3 && Mono.Ms - t0 >= sent * 700) { u.Send(b, b.Length, to); sent++; }   // it can get lost on Wi-Fi
                        IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0); byte[] got; try { got = u.Receive(ref ep); } catch (SocketException) { continue; }
                        string s = Encoding.UTF8.GetString(got); if (Head(s, "ST").IndexOf("roku:ecp", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        // Only the port is taken from what it says; the address is the one that answered
                        var m = Regex.Match(Head(s, "LOCATION"), @"^http://[^/:]+:(\d{1,5})"); int port = m.Success ? int.Parse(m.Groups[1].Value) : 8060; if (port < 1 || port > 65535) port = 8060;
                        string ip = ep.Address.ToString(); lock (found) found[ip] = new Seen { Ip = ip, Id = Head(s, "USN"), Port = port };
                    }
                }
            }
            catch (Exception ex) { Log.Write("Roku: couldn't search from " + from + ": " + ex.Message); }
        }
        static string Tag(string xml, string name) { var m = Regex.Match(xml, "<" + name + ">([^<]{0,120})</" + name + ">"); return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : ""; }
        static Dictionary<string, object> About(Seen r)
        {
            var d = new Dictionary<string, object> { { "ip", r.Ip }, { "id", r.Id }, { "name", "" }, { "model", "" }, { "dev", null }, { "saved", r.Id.Length > 0 && r.Id == Settings.Get("rokuId") } };
            try
            {
                var q = (HttpWebRequest)WebRequest.Create("http://" + r.Ip + ":" + r.Port + "/query/device-info"); q.Timeout = q.ReadWriteTimeout = 4000; q.Proxy = null; q.AllowAutoRedirect = false; string x;
                using (var a = q.GetResponse()) using (var sr = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) { var buf = new char[200000]; int n = sr.ReadBlock(buf, 0, buf.Length); x = new string(buf, 0, n); }
                d["name"] = new[] { "user-device-name", "friendly-device-name", "default-device-name" }.Select(k => Tag(x, k)).FirstOrDefault(v => v.Length > 0) ?? ""; d["model"] = new[] { "friendly-model-name", "model-name" }.Select(k => Tag(x, k)).FirstOrDefault(v => v.Length > 0) ?? "";
                var dev = Tag(x, "developer-enabled"); if (dev.Length > 0) d["dev"] = dev == "true";
            }
            catch (Exception ex) { Log.Write("Roku: " + r.Ip + " answered the search, but not what it is: " + ex.Message); }
            return d;
        }
        // Every network this computer is on, at the same time: about 4 seconds
        public static List<Dictionary<string, object>> Find()
        {
            var found = new Dictionary<string, Seen>(); var from = MapShare.Addresses(); if (from.Count == 0 || Devices.Fake) from = new List<string> { "127.0.0.1" };
            var l = from.Select(a => { var t = new Thread(() => Ask(a, found)) { IsBackground = true }; t.Start(); return t; }).ToList(); foreach (var t in l) t.Join(6000);
            List<Seen> all; lock (found) all = found.Values.ToList(); var res = new List<Dictionary<string, object>>();
            var w = all.Select(r => { var t = new Thread(() => { var d = About(r); lock (res) res.Add(d); }) { IsBackground = true }; t.Start(); return t; }).ToList(); foreach (var t in w) t.Join(9000);
            lock (res) return res.OrderBy(d => Convert.ToString(d["name"]), StringComparer.OrdinalIgnoreCase).ThenBy(d => Convert.ToString(d["ip"])).ToList();
        }
    }
}
