// CommsUnit. The local web server the window talks to.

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
    // ---------------------------------------------------------------- minimal HTTP server (loopback only)
    class HttpServer
    {
        TcpListener listener;

        public int Start(int port)
        {
            if (port == 0)
            {
                // Prefer a fixed port so the address is predictable; fall back to any free one.
                for (int p = 8740; p < 8750 && listener == null; p++)
                {
                    try { var l = new TcpListener(IPAddress.Loopback, p); l.Start(); listener = l; }
                    catch (Exception ex) { Log.Write("Port " + p + " unavailable: " + ex.Message); }
                }
            }
            if (listener == null) { var l = new TcpListener(IPAddress.Loopback, port); l.Start(); listener = l; }
            int actual = ((IPEndPoint)listener.LocalEndpoint).Port;
            new Thread(AcceptLoop) { IsBackground = true }.Start();
            return actual;
        }

        void AcceptLoop()
        {
            while (true)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception ex) { Log.Write("Accept failed: " + ex.Message); Thread.Sleep(200); continue; }
                new Thread(() => Handle(c)) { IsBackground = true }.Start();
            }
        }

        class Request
        {
            public string Method, Path, Query;
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Q = new Dictionary<string, string>();
            public string Body;
        }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            int b;
            while ((b = s.ReadByte()) >= 0)
            {
                if (b == '\n') break;
                if (b != '\r') sb.Append((char)b);
                if (sb.Length > 16384) throw new Exception("header too long");
            }
            if (b < 0 && sb.Length == 0) return null;
            return sb.ToString();
        }

        static void Args(Request req)
        {
            foreach (var kv in req.Query.Split(new[] { '&' }))
            {
                if (kv.Length == 0) continue;
                int e = kv.IndexOf('=');
                string k = Uri.UnescapeDataString(e >= 0 ? kv.Substring(0, e) : kv);
                string v = e >= 0 ? Uri.UnescapeDataString(kv.Substring(e + 1).Replace('+', ' ')) : "";
                req.Q[k] = v;
            }
        }

        void Handle(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.NoDelay = true;
                    var stream = client.GetStream();
                    string first = ReadLine(stream);
                    if (string.IsNullOrEmpty(first)) return;
                    var parts = first.Split(new[] { ' ' });
                    if (parts.Length < 2) return;
                    var req = new Request { Method = parts[0] };
                    string target = parts[1];
                    int qi = target.IndexOf('?');
                    req.Path = qi >= 0 ? target.Substring(0, qi) : target;
                    req.Query = qi >= 0 ? target.Substring(qi + 1) : "";
                    Args(req);
                    string line;
                    while (!string.IsNullOrEmpty(line = ReadLine(stream)))
                    {
                        int c = line.IndexOf(':');
                        if (c > 0) req.Headers[line.Substring(0, c).Trim()] = line.Substring(c + 1).Trim();
                    }
                    string cl;
                    if (req.Headers.TryGetValue("Content-Length", out cl))
                    {
                        int len = int.Parse(cl);
                        if (len > 64 * 1024 * 1024) throw new Exception("body too large");
                        var buf = new byte[len];
                        int read = 0;
                        while (read < len) { int n = stream.Read(buf, read, len - read); if (n <= 0) break; read += n; }
                        req.Body = Encoding.UTF8.GetString(buf, 0, read);
                    }
                    Route(req, stream);
                }
                catch (Exception ex) { if (!(ex is IOException)) Log.Write("Request error: " + ex.Message); }
            }
        }

        internal static void Send(Stream s, int code, string type, byte[] body, string extra = "")
        {
            string status = code == 200 ? "OK" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : code == 400 ? "Bad Request" : "Error";
            string head = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                          "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n" + extra + "\r\n";
            var h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length);
            s.Write(body, 0, body.Length);
            s.Flush();
        }

        static void SendJson(Stream s, object o, int code = 200)
        {
            Send(s, code, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Program.Json.Serialize(o)));
        }

        bool Authorized(Request r)
        {
            // The UI is only reachable on 127.0.0.1, and every call must carry the per-launch token,
            // so other web pages open in a browser can't drive the tools.
            string host;
            if (r.Headers.TryGetValue("Host", out host))
            {
                string h = host.Split(new[] { ':' })[0];
                if (h != "127.0.0.1" && h != "localhost") return false;
            }
            string t;
            if (r.Headers.TryGetValue("X-Token", out t) && t == Program.Token) return true;
            if (r.Q.TryGetValue("t", out t) && t == Program.Token) return true;
            return false;
        }

        void Route(Request r, Stream s)
        {
            if (r.Path.StartsWith("/wlf/"))   // 3.72.0: a Winlink form's page has its own one-time key, and never sees this launch's
            {
                string wh; r.Headers.TryGetValue("Host", out wh); wh = (wh ?? "").Split(':')[0]; string wt; r.Headers.TryGetValue("Content-Type", out wt);
                if (wh == "127.0.0.1" || wh == "localhost") WlForms.Serve(r.Method, r.Path, wt, r.Body, s); else Send(s, 403, "text/plain", new byte[0]);
                return;
            }
            if (!Authorized(r))
            {
                Log.Write("Refused request " + r.Method + " " + r.Path + " (missing key or wrong host)");
                Send(s, 403, "text/plain", Encoding.UTF8.GetBytes("CommsUnit: open this app from its shortcut."));
                return;
            }
            try
            {
                if (r.Path.StartsWith("/names/")) { Weather.NamesTile(r.Path, s, r.Q.ContainsKey("dark")); return; }
                if (r.Path.StartsWith("/tile/")) { Tiles.Serve(r.Path, s, r.Q.ContainsKey("fresh")); return; }
                if (r.Path.StartsWith("/ref/")) { RefDocs.Serve(r.Path, s); return; }
                if (r.Path.StartsWith("/wx/") || r.Path.StartsWith("/wxs/")) { Weather.Tile(r.Path, s); return; }
                if (r.Path.StartsWith("/wxg/")) { Weather.SnowTile(r.Path, s); return; }
                if (r.Path.StartsWith("/wxl/")) { Weather.LightningTile(r.Path, s); return; }
                if (r.Method == "POST" && Operator.In) { var no = Operator.Deny() == null || r.Path == "/api/write" ? null : Operator.Blocks(r.Path, Body(r)); if (no != null) { SendJson(s, new Dictionary<string, object> { { "error", no } }, 400); return; } }
                switch (r.Path)
                {
                    case "/": Interlocked.Increment(ref Ui.PageLoads); Log.Write("Window loaded the page"); ServeIndex(s); return;
                    case "/api/airports":
                        {
                            double la, lo;
                            if (!double.TryParse((r.Q.ContainsKey("lat") ? r.Q["lat"] : ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out la) || !double.TryParse((r.Q.ContainsKey("lon") ? r.Q["lon"] : ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lo)) throw new Exception("Set your station's location first.");
                            SendJson(s, new Dictionary<string, object> { { "airports", Airports.Near(la, lo) } }); return;
                        }
                    case "/api/winlink":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                if (a == "setPassword") { Winlink.SetPassword(Str(b, "password")); SendJson(s, Winlink.Status()); return; }
                                if (a == "clear") { Winlink.Clear(); SendJson(s, Winlink.Status()); return; }
                                if (a == "answer") { try { SendJson(s, Winlink.Answer(Str(b, "challenge"))); } catch (Exception ex) { Log.Write("Winlink: couldn't answer WLNK-1's login: " + ex.Message); throw; } return; }
                                if (a == "note") { var t = (Str(b, "text") ?? "").Replace("\r", " ").Replace("\n", " "); if (t.Length > 240) t = t.Substring(0, 240); Log.Write("Winlink (WLNK-1): " + t); SendJson(s, "OK"); return; }
                                // the mailbox: this station's, or Control Station's shared one
                                if (a == "mail")
                                {
                                    string op = Str(b, "op") ?? ""; var args = b.ContainsKey("args") ? b["args"] as Dictionary<string, object> : null;
                                    if (WlMail.Remote && op != "localStatus") { var res = Links.WlCall(op, args); SendJson(s, new Dictionary<string, object> { { "result", res }, { "remote", true }, { "holder", Links.NcNamePublic } }); return; }
                                    SendJson(s, new Dictionary<string, object> { { "result", WlMail.Handle(op == "localStatus" ? "status" : op, args ?? new Dictionary<string, object>(), Links.MyIdPublic, Links.MyNamePublic) }, { "remote", false }, { "holder", Links.MyNamePublic } }); return;
                                }
                                if (a == "settings") { SendJson(s, WlMail.Configure(b)); return; }
                                if (a == "updatePat") { WlMail.UpdatePat(); SendJson(s, WlMail.Status()); return; }
                                if (a == "installPat") { WlMail.InstallPat(); SendJson(s, WlMail.Status()); return; }
                            }
                            { var st = WlMail.Status(); st["remote"] = WlMail.Remote; st["ncName"] = Links.NcNamePublic; SendJson(s, st); return; }
                        }
                    case "/api/winlink/file":
                        {
                            string nm; int i; int.TryParse(r.Q.ContainsKey("i") ? r.Q["i"] : "", out i);
                            var data = WlMail.File_(r.Q.ContainsKey("box") ? r.Q["box"] : "", r.Q.ContainsKey("mid") ? r.Q["mid"] : "", i, out nm);
                            HttpServer.Send(s, 200, "application/octet-stream", data, "Content-Disposition: attachment; filename=\"" + nm.Replace("\"", "") + "\"\r\n"); return;
                        }
                    case "/api/report": SendJson(s, new Dictionary<string, object> { { "text", ProblemReport.Text() } }); return;
                    case "/api/batch":   // 3.60.0: many reads in one request, for when the window opens
                        {
                            var list = (Body(r)["get"] as System.Collections.IEnumerable ?? new object[0]).Cast<object>().Select(x => Convert.ToString(x)).Where(x => x.StartsWith("/api/") && !x.StartsWith("/api/batch") && !x.StartsWith("/api/events")).Take(80).ToList();
                            var outp = new string[list.Count]; int left = list.Count; var done = new ManualResetEvent(left == 0);
                            for (int bi = 0; bi < list.Count; bi++)
                            {
                                int at = bi;
                                var th = new Thread(() =>
                                {
                                    try
                                    {
                                        var q = new Request { Method = "GET" }; int qi = list[at].IndexOf('?'); q.Path = qi >= 0 ? list[at].Substring(0, qi) : list[at]; q.Query = qi >= 0 ? list[at].Substring(qi + 1) : ""; Args(q); q.Headers["X-Token"] = Program.Token;
                                        using (var ms = new MemoryStream())
                                        {
                                            Route(q, ms); var all = ms.ToArray(); int e = 0; while (e + 3 < all.Length && !(all[e] == 13 && all[e + 1] == 10 && all[e + 2] == 13 && all[e + 3] == 10)) e++;
                                            string head = Encoding.ASCII.GetString(all, 0, e), body = Encoding.UTF8.GetString(all, e + 4, all.Length - e - 4);
                                            if (head.Contains("application/json")) lock (outp) outp[at] = "{\"code\":" + head.Substring(9, 3) + ",\"body\":" + body + "}";
                                        }
                                    }
                                    catch (Exception qx) { Noticed.Note(qx); }
                                    if (Interlocked.Decrement(ref left) == 0) done.Set();
                                });
                                th.IsBackground = true; th.Start();   // not the thread pool: it adds threads too slowly for forty reads at once
                            }
                            done.WaitOne(900);   // a slow one isn't waited for: the page asks for it by itself
                            string[] got; lock (outp) got = (string[])outp.Clone();
                            Send(s, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"answers\":[" + string.Join(",", got.Select(x => x ?? "null")) + "]}")); return;
                        }
                    case "/api/applog":   // 3.33.1: the end of CommsUnit's own log, for the log viewer
                        {
                            string txt = ""; try { using (var fs = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { long n = Math.Min(fs.Length, 200000); fs.Seek(-n, SeekOrigin.End); var buf = new byte[n]; int got = 0; while (got < n) { int r2 = fs.Read(buf, got, (int)n - got); if (r2 <= 0) break; got += r2; } txt = Encoding.UTF8.GetString(buf, 0, got); int nl = txt.IndexOf('\n'); if (n < fs.Length && nl >= 0) txt = txt.Substring(nl + 1); } } catch (Exception ex) { txt = "Couldn't read the log: " + ex.Message; }
                            SendJson(s, new Dictionary<string, object> { { "text", txt }, { "path", Log.FilePath ?? "" } }); return;
                        }
                    case "/api/trayjobs":
                        if (r.Method == "POST") { var ab = Body(r); TrayJobs.Answer(Str(ab, "id"), Str(ab, "path"), Str(ab, "error")); SendJson(s, Ok()); return; }
                        SendJson(s, new Dictionary<string, object> { { "jobs", TrayJobs.Take() }, { "saver", Saver.Wanted() } }); return;
                    case "/api/incident": SendJson(s, r.Method == "POST" ? Incident.Do(Body(r)) : Incident.Get()); return;   // 3.78.0: Home or Incident
                    case "/api/operator":   // 3.77.0: who's at the keyboard
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action");
                                if (a == "lookup") { SendJson(s, Operator.Lookup(Str(b, "call"))); return; }
                                if (a == "in") Operator.SignIn(b); else if (a == "out") Operator.SignOut(); else if (a == "leave") Operator.Leave(Str(b, "note")); else if (a == "handDone") Operator.HandDone(); else if (a == "ctl") Operator.CtlOn(b); else if (a == "ctlOff") Operator.CtlOff(); else if (a == "station") Operator.StationSet(b); else if (a == "reason") OpLog.Reason(Str(b, "id"), Str(b, "text")); else if (a == "list") FccList.Download(); else if (a == "ask") Settings.Set("signAsk", Bool(b, "on") ? "true" : "false");
                                else if (a == "gate") { double f; double.TryParse(Str(b, "mhz"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f); SendJson(s, new Dictionary<string, object> { { "gate", Operator.Gate(f, Str(b, "mode")) } }); return; }
                                else if (a == "check") { SendJson(s, new Dictionary<string, object> { { "finds", MsgCheck.On ? MsgCheck.Find(Str(b, "text")) : new List<object>() } }); return; }
                                else if (a == "msgCheck") Settings.Set("msgCheck", Bool(b, "on") ? "true" : "false");
                            }
                            var os = Operator.Get(); os["msgCheck"] = MsgCheck.On; SendJson(s, os); return;
                        }
                    case "/api/aprsnet":   // 3.77.0: an APRS message, on this station's radio and on linked ones that can't hear it
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); if (b.ContainsKey("share")) { Settings.Set("aprsLinked", Bool(b, "share") ? "true" : "false"); Links.StatusNow(); }
                                else
                                {
                                    string info = Str(b, "info") ?? ""; if (info.Length < 2 || info[0] != ':' || info.IndexOfAny(new[] { '\r', '\n' }) >= 0) throw new Exception("That message can't be sent.");
                                    string me = Station.Call(); if (string.IsNullOrEmpty(me)) throw new Exception("Set your callsign in Configuration first."); var who = AprsNet.Send(me, MsgHost.Path, info); if (who.Count == 0) throw new Exception("No APRS radio is running here or at a linked CommsUnit.");
                                    SendJson(s, new Dictionary<string, object> { { "sent", who } }); return;
                                }
                            }
                            SendJson(s, new Dictionary<string, object> { { "share", AprsNet.Shared }, { "here", AprsNet.Here }, { "any", AprsNet.Any } }); return;
                        }
                    case "/api/lend": SendJson(s, r.Method == "POST" ? Lend.Do(Body(r)) : Lend.Get()); return;
                    case "/api/shares":
                        {
                            if (r.Method == "POST") { SendJson(s, Shares.Do(Body(r))); return; }
                            SendJson(s, Shares.Get()); return;
                        }
                    case "/api/ping": { var pong = Ok(); pong["boot"] = Program.BootId; SendJson(s, pong); return; }
                    case "/api/geofences":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                if (a == "save") { var f = b["fence"] as Dictionary<string, object>; if (f == null) throw new Exception("No geofence."); Geofences.Save(f); }
                                else if (a == "delete") Geofences.Delete(Str(b, "id"));
                                else if (a == "alertHere") Geofences.AlertHere(Str(b, "id"), Bool(b, "on"));
                                else if (a == "clearLog") Geofences.ClearLog();
                                else throw new Exception("Unknown action.");
                            }
                            SendJson(s, Geofences.Status()); return;
                        }
                    case "/api/share":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                if (a == "set") { MapShare.Configure(b); SendJson(s, MapShare.Status()); return; }
                                if (a == "firewall") { MapShare.AllowFirewall(); SendJson(s, MapShare.Status()); return; }
                                if (a == "saver") { int mins; if (!int.TryParse(Str(b, "minutes") ?? "", out mins)) mins = 10; Saver.Set(Bool(b, "on"), mins); SendJson(s, MapShare.Status()); return; }
                                if (a == "rokuFind") { SendJson(s, new Dictionary<string, object> { { "rokus", RokuFind.Find() } }); return; }
                                if (a == "rokuPick") { Settings.Set("rokuIp", Str(b, "ip") ?? ""); Settings.Set("rokuId", Str(b, "id") ?? ""); SendJson(s, MapShare.Status()); return; }
                                if (a == "rokuHost") { Settings.Set("rokuHost", Str(b, "host") ?? ""); SendJson(s, MapShare.Status()); return; }
                                if (a == "roku") { var msg = MapShare.InstallRoku(Str(b, "ip"), Str(b, "password")); var st = MapShare.Status(); st["message"] = msg; SendJson(s, st); return; }
                                throw new Exception("Unknown action.");
                            }
                            SendJson(s, MapShare.Status()); return;
                        }
                    case "/roku-channel.zip":
                        Send(s, 200, "application/zip", MapShare.RokuZip(r.Q.ContainsKey("ip") ? r.Q["ip"] : Settings.Get("rokuIp")), "Content-Disposition: attachment; filename=\"commsunit-map-roku.zip\"\r\n"); return;
                    case "/api/update":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                if (a == "check") { string msg = Updater.Check(true); var st = Updater.Status(); st["message"] = msg; SendJson(s, st); return; }
                                if (a == "install") { SendJson(s, Ok()); ThreadPool.QueueUserWorkItem(_ => { try { Updater.Install(); } catch (Exception ex) { Log.Write("Updates: " + ex.Message); Events.Publish(new Dictionary<string, object> { { "type", "update" }, { "error", ex.Message } }); } }); return; }
                                if (a == "rollback") { Updater.Rollback(); SendJson(s, Ok()); return; }
                                if (a == "settings") { if (b.ContainsKey("autoCheck")) Settings.Set("updCheck", Bool(b, "autoCheck") ? "true" : "false"); if (b.ContainsKey("autoInstall")) Settings.Set("updAuto", Bool(b, "autoInstall") ? "true" : "false"); SendJson(s, Updater.Status()); return; }
                                throw new Exception("Unknown action.");
                            }
                            SendJson(s, Updater.Status()); return;
                        }
                    case "/api/service":
                        {
                            try
                            {
                                if (r.Method == "POST")
                                {
                                    var b = Body(r); string a = Str(b, "action") ?? "";
                                    if (a == "install") { WinService.Install(); var st = WinService.Status(); st["handover"] = true; SendJson(s, st); return; }
                                    if (a == "uninstall")
                                    {
                                        // From a window connected to the service, the service is removing itself: answer first, then go.
                                        if (Program.ServiceMode) { var st = WinService.Status(); st["removing"] = true; SendJson(s, st); WinService.RemoveSelf(); return; }
                                        WinService.Uninstall(); SendJson(s, WinService.Status()); return;
                                    }
                                    if (a == "restart") { if (!Program.ServiceMode) throw new Exception("This copy isn't the service."); SendJson(s, Ok()); Updater.Restart("Restarting the service"); return; }
                                    if (a == "tray") { Settings.Set("svcTray", Bool(b, "on") ? "true" : "false"); WinService.SetTray(Bool(b, "on")); SendJson(s, WinService.Status()); return; }
                                    if (a == "desktopLink") { var l = WinService.MakeDesktopLink(); var st = WinService.Status(); st["link"] = l; SendJson(s, st); return; }
                                    if (a == "signin") { WinService.SetSignIn(Bool(b, "on")); SendJson(s, WinService.Status()); return; }
                                    if (a == "unattended") { Settings.Set("unattended", Bool(b, "on") ? "true" : "false"); Log.Write("Unattended station: " + (Bool(b, "on") ? "on" : "off")); if (Bool(b, "on") && Links.IAmBkPublic) Links.NcAction("bkDecline", "true"); Links.Changed(); SendJson(s, WinService.Status()); return; }
                                    if (a == "handover") { if (Program.ServiceMode) throw new Exception("This is the service."); SendJson(s, Ok()); WinService.HandOver(); return; }
                                    throw new Exception("Unknown action");
                                }
                                SendJson(s, WinService.Status()); return;
                            }
                            catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                        }
                    case "/mc.js": ServeResource(s, "markercluster.js", "application/javascript"); return;
                    case "/mc.css": ServeResource(s, "markercluster.css", "text/css"); return;
                    case "/api/rfcache":
                        {
                            int mins; if (!r.Q.ContainsKey("minutes") || !int.TryParse(r.Q["minutes"], out mins)) mins = 2880;
                            SendJson(s, new Dictionary<string, object> { { "items", RfCache.Since(Jobs.Now() - mins * 60000L) } }); return;
                        }
                    case "/api/iscache":
                        {
                            long mins = 120; if (r.Q.ContainsKey("minutes")) long.TryParse(r.Q["minutes"], out mins);
                            SendJson(s, new Dictionary<string, object> { { "items", IsCache.Since(mins <= 0 ? 0 : Jobs.Now() - mins * 60000) } }); return;
                        }
                    case "/sym0.png": ServeResource(s, "sym0.png", "image/png"); return;
                    case "/sym1.png": ServeResource(s, "sym1.png", "image/png"); return;
                    case "/sym2.png": ServeResource(s, "sym2.png", "image/png"); return;
                    case "/api/radios":   // 3.64.0: each radio's receive level
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string id = Str(b, "id") ?? "";
                                if (b.ContainsKey("auto")) RadioLevels.SetAuto(id, Bool(b, "auto"));
                                if (b.ContainsKey("delta")) RadioLevels.ByHand(id, Convert.ToDouble(b["delta"], System.Globalization.CultureInfo.InvariantCulture));
                            }
                            SendJson(s, RadioLevels.Get()); return;
                        }
                    case "/api/reclevel":
                        {
                            var b = r.Method == "POST" ? Body(r) : new Dictionary<string, object>();
                            string nm = r.Method == "POST" ? Str(b, "name") : (r.Q.ContainsKey("name") ? r.Q["name"] : "");
                            double delta = 0; if (b.ContainsKey("delta")) delta = Convert.ToDouble(b["delta"], System.Globalization.CultureInfo.InvariantCulture);
                            SendJson(s, RecLevel.Change(nm, Math.Max(-12, Math.Min(12, delta)))); return;
                        }
                    case "/api/demo":
                        if (r.Method == "POST")
                        {
                            var b = Body(r); string a = Str(b, "action");
                            if (a == "record") Demo.StartRecording((int)Convert.ToDouble(b.ContainsKey("minutes") ? b["minutes"] : 30), Bool(b, "radar"));
                            else if (a == "stop") Demo.StopRecording();
                            else if (a == "sim") Demo.PlaySim(b.ContainsKey("speed") ? Convert.ToDouble(b["speed"]) : 1, Str(b, "tod"), Bool(b, "emergency"));
                            else if (a == "play") Demo.Play(Str(b, "name"), b.ContainsKey("speed") ? Convert.ToDouble(b["speed"]) : 1);
                            else if (a == "speed") Demo.SetSpeed(Convert.ToDouble(b["speed"]));
                            else if (a == "exit") Demo.StopPlaying();
                            else if (a == "delete") Demo.Delete(Str(b, "name"));
                        }
                        SendJson(s, new Dictionary<string, object> { { "state", Demo.Status() }, { "list", Demo.List() } }); return;
                    case "/api/net":
                        if (r.Method == "POST")
                        {
                            var b = Body(r);
                            if (b.ContainsKey("offline")) Net.SetOffline(Bool(b, "offline"));
                            if (b.ContainsKey("act")) { var msg = Net.Act(Str(b, "act")); var st = Net.Status(); st["message"] = msg; SendJson(s, st); return; }
                        }
                        SendJson(s, Net.Status()); return;
                    case "/api/lights":
                        {
                            if (r.Method == "POST") { ThreadPool.QueueUserWorkItem(_ => LightList.Refresh()); }
                            Func<string, double> q = k => { double v; string t; return r.Q.TryGetValue(k, out t) && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : double.NaN; };
                            double s0 = q("s"), w0 = q("w"), n0 = q("n"), e0 = q("e"); if (double.IsNaN(s0)) { s0 = 0; w0 = 0; n0 = 0; e0 = 0; }
                            SendJson(s, LightList.InBox(s0, w0, n0, e0, !r.Q.ContainsKey("all"))); return;
                        }
                    case "/api/wx/radar": SendJson(s, Weather.RadarInfo()); return;
                    case "/api/bulletins":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("remove")) Bulletins.Remove(Str(b, "remove"));
                                else Bulletins.Add(Str(b, "line"), Str(b, "group"), Str(b, "text"), Str(b, "via"), Int(b, "every"), Int(b, "hours"));
                            }
                            SendJson(s, new Dictionary<string, object> { { "heard", Bulletins.HeardList() }, { "mine", Bulletins.Mine() } }); return;
                        }
                    case "/api/weather":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("sendNow")) { var e = Tempest.SendNow(); if (e != null) throw new Exception("Not sent: " + e + "."); }
                                else if (b.ContainsKey("firewall")) WxStations.AllowFirewall();
                                else if (b.ContainsKey("test") && Devices.Fake) Tempest.Handle(Str(b, "test"), "test");
                                else
                                {
                                    foreach (var k in new[] { "wxOn", "wxPort", "wxVia", "wxEvery", "wxCall", "wxPath", "wxComment", "wxElevFt", "wxLat", "wxLon", "wxAtStation", "wxKind", "wxAddr", "wxUpPort" }) if (b.ContainsKey(k)) Settings.Set(k, Str(b, k) ?? "");
                                    if (b.ContainsKey("wxOn") || b.ContainsKey("wxPort") || b.ContainsKey("wxKind")) Tempest.Apply();
                                }
                            }
                            SendJson(s, Tempest.Now()); return;
                        }
                    case "/api/addr":
                        {
                            try
                            {
                                if (r.Method == "POST")
                                {
                                    var b = Body(r); string a = Str(b, "action") ?? "";
                                    if (a == "key") { Settings.Set("oaToken", (Str(b, "key") ?? "").Trim()); SendJson(s, Addr.Status()); return; }
                                    if (a == "available") { SendJson(s, Addr.Available(Str(b, "state"))); return; }
                                    if (a == "download") { var l = (b.ContainsKey("sources") ? b["sources"] as System.Collections.IEnumerable : null)?.Cast<object>().ToList() ?? new List<object>(); Addr.Download(l.Select(Convert.ToString)); SendJson(s, Addr.Status()); return; }
                                    if (a == "import") { Addr.Import(Str(b, "name"), Str(b, "rows"), Str(b, "license")); SendJson(s, Addr.Status()); return; }
                                    if (a == "remove") { Addr.Remove(Str(b, "id")); SendJson(s, Addr.Status()); return; }
                                    if (a == "online") { SendJson(s, Addr.Online(Str(b, "q"))); return; }
                                    throw new Exception("Unknown action");
                                }
                                string q; if (r.Q.TryGetValue("q", out q)) { SendJson(s, Addr.Search(q, 30)); return; }
                                SendJson(s, Addr.Status()); return;
                            }
                            catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                        }
                    case "/api/tags":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (Str(b, "action") == "copy")
                                {
                                    var its = (b.ContainsKey("items") ? b["items"] as System.Collections.IEnumerable : null ?? new object[0]) ?? new object[0];
                                    var cr = Links.CopyToMine(its.Cast<object>().OfType<Dictionary<string, object>>().Select(x => new KeyValuePair<string, string>(Str(x, "kind"), Str(x, "key"))).ToList(), Bool(b, "replace"));
                                    foreach (var k in new[] { "acRoles", "shRoles", "shInfo", "tactical" }) cr[k] = Settings.Get(k) ?? ""; cr["shared"] = Links.TagList(); SendJson(s, cr); return;
                                }
                                try { Links.EditShared(Str(b, "kind"), Str(b, "key"), Str(b, "value"), Str(b, "action") == "remove"); }
                                catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                            }
                            SendJson(s, new Dictionary<string, object> { { "shared", Links.TagList() }, { "me", Links.MyIdPublic ?? "" }, { "on", Links.On } }); return;
                        }
                    case "/api/tactical":
                        {
                            if (r.Method == "POST") { var b = Body(r); Settings.Set("tactical", Str(b, "list") ?? ""); }
                            SendJson(s, new Dictionary<string, object> { { "list", Settings.Get("tactical") ?? "" } }); return;
                        }
                    case "/api/backup":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string act = Str(b, "action") ?? "";
                                if (act == "restore") { Backup.Restore(b.ContainsKey("file") ? b["file"] as Dictionary<string, object> : Backup.Read(Str(b, "name"))); SendJson(s, new Dictionary<string, object> { { "ok", true } }); return; }
                                if (act == "get") { SendJson(s, Backup.Read(Str(b, "name"))); return; }
                                // 3.46.0: Go Mobile and full (password-protected) backups
                                if (act == "mobile") { var ui = b.ContainsKey("ui") ? b["ui"] as Dictionary<string, object> : null; SendJson(s, SecurePack.GoMobile(Str(b, "password"), ui, Str(b, "shares") == "True")); return; }
                                if (act == "sealed") { var ui = b.ContainsKey("ui") ? b["ui"] as Dictionary<string, object> : null; var data = SecurePack.Seal(SecurePack.Collect("CommsUnit backup (full)", ui), Str(b, "password")); SendJson(s, new Dictionary<string, object> { { "data", Convert.ToBase64String(data) } }); return; }
                                if (act == "openFile" || act == "openName")
                                {
                                    byte[] data;
                                    if (act == "openFile") data = Convert.FromBase64String(Str(b, "data") ?? "");
                                    else { var nm = Str(b, "name") ?? ""; if (!System.Text.RegularExpressions.Regex.IsMatch(nm, @"^[\w.-]+\.cubackup$")) throw new Exception("No such backup."); data = File.ReadAllBytes(Path.Combine(Backup.Dir, nm)); }
                                    var pw = Str(b, "password"); if (string.IsNullOrEmpty(pw) && act == "openName") pw = SecurePack.Remembered();
                                    if (string.IsNullOrEmpty(pw)) { SendJson(s, new Dictionary<string, object> { { "needPassword", true } }); return; }
                                    var d = SecurePack.Open(data, pw);
                                    if (!Bool(b, "apply")) { SendJson(s, new Dictionary<string, object> { { "made", d.ContainsKey("made") ? d["made"] : "" }, { "kind", d.ContainsKey("kind") ? d["kind"] : "" }, { "computer", d.ContainsKey("computer") ? d["computer"] : "" }, { "version", d.ContainsKey("version") ? d["version"] : "" } }); return; }
                                    var notes = SecurePack.Restore(d);
                                    SendJson(s, new Dictionary<string, object> { { "ok", true }, { "notes", notes }, { "ui", d.ContainsKey("ui") ? d["ui"] : null } }); return;
                                }
                                if (act == "remember") { SecurePack.Remember(Str(b, "password")); if (SecurePack.HasRemembered) ThreadPool.QueueUserWorkItem(_ => { try { Backup.DailyNow(); } catch (Exception ex) { Log.Write("Backup: " + ex.Message); } }); SendJson(s, new Dictionary<string, object> { { "remembered", SecurePack.HasRemembered } }); return; }
                            }
                            if (r.Q.ContainsKey("make")) { SendJson(s, Backup.Make()); return; }
                            SendJson(s, new Dictionary<string, object> { { "list", Backup.List() }, { "dir", Backup.Dir }, { "remembered", SecurePack.HasRemembered }, { "kit", GoKit.KitDir ?? "" } }); return;
                        }
                    case "/api/agw":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? ""; int rp; int.TryParse(Str(b, "port") ?? "0", out rp);
                                Dictionary<string, object> res;
                                if (a == "connect") res = Agw.Connect(Str(b, "call"), Str(b, "via"), rp);
                                else if (a == "send") res = Agw.Send(Str(b, "id"), Str(b, "text"));
                                else if (a == "disconnect") res = Agw.Disconnect(Str(b, "id"));
                                else if (a == "forget") res = Agw.Forget(Str(b, "id"));
                                else if (a == "ssid") res = Agw.SetSsid(Str(b, "ssid"));
                                else if (a == "open") { ThreadPool.QueueUserWorkItem(_ => { try { Agw.Link(); } catch (Exception qx) { Noticed.Note(qx); } }); res = new Dictionary<string, object> { { "ok", true } }; }
                                else if (a == "accept") res = Agw.SetAccept(Str(b, "on") == "True" || Str(b, "on") == "true");
                                else if (a == "testPort") { Agw.Port = rp; Agw.Reset(); res = new Dictionary<string, object> { { "ok", true } }; }
                                else res = new Dictionary<string, object> { { "error", "Unknown action" } };
                                SendJson(s, res, res.ContainsKey("error") ? 400 : 200); return;
                            }
                            SendJson(s, Agw.State(true)); return;
                        }
                    case "/api/incdocs":
                        {
                            byte[] body; string ct, fn; if (r.Q.ContainsKey("open")) { if (IncDocs.Serve(r.Q["open"], out body, out ct, out fn)) Send(s, 200, ct, body, "Content-Disposition: inline; filename=\"" + fn + "\"\r\nX-Content-Type-Options: nosniff\r\n"); else Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("That document isn't here yet.")); return; }
                            try { SendJson(s, r.Method == "POST" ? IncDocs.Do(Body(r)) : IncDocs.Get()); } catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); } return;
                        }
                    case "/api/quakes": SendJson(s, r.Method == "POST" ? Quakes.Do(Body(r)) : Quakes.Get()); return;
                    case "/api/mapevents": SendJson(s, r.Method == "POST" ? MapEvents.Do(Body(r)) : MapEvents.Get()); return;
                    case "/api/highlights":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string k = Str(b, "key") ?? "";
                                if (k.Length == 0 || k.Length > 80) { SendJson(s, new Dictionary<string, object> { { "error", "Which item?" } }, 400); return; }
                                object ov; bool hon = b.TryGetValue("on", out ov) && ov is bool && (bool)ov;
                                SendJson(s, Highlights.Set(k, hon, Str(b, "note"), Str(b, "label"))); return;
                            }
                            SendJson(s, new Dictionary<string, object> { { "list", Highlights.All() } }); return;
                        }
                    case "/api/history":
                        {
                            string kq; HashSet<string> hk = null;
                            if (r.Q.TryGetValue("keys", out kq) && kq.Length > 0) hk = new HashSet<string>(kq.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0));
                            long hf = 0, ht = long.MaxValue; string q;
                            if (r.Q.TryGetValue("from", out q)) long.TryParse(q, out hf); if (r.Q.TryGetValue("to", out q)) long.TryParse(q, out ht);
                            if (hk == null) { SendJson(s, History.Query(new HashSet<string>(), 0, 0, 0)); return; }
                            SendJson(s, History.Query(hk, hf, ht, 60000)); return;
                        }
                    case "/api/serterm":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                if (a == "connect") { var e = SerialTerm.Connect(Str(b, "com") ?? "", Int(b, "baud")); if (e != null) { SendJson(s, new Dictionary<string, object> { { "error", e } }, 400); return; } }
                                else if (a == "send") SerialTerm.Send(Str(b, "line"));
                                else if (a == "esc") SerialTerm.EscBurst();
                                else if (a == "disconnect") SerialTerm.Disconnect();
                            }
                            long since = 0; string sq; if (r.Q.TryGetValue("since", out sq)) long.TryParse(sq, out since);
                            SendJson(s, SerialTerm.Read(since)); return;
                        }
                    case "/api/kisstnc":
                        {
                            if (r.Method == "POST")
                            {
                                var tb = Body(r); string ta = Str(tb, "action") ?? "";
                                string tcom = Str(tb, "com"); if (string.IsNullOrEmpty(tcom)) tcom = KissTnc.Com;
                                int tbaud = tb.ContainsKey("baud") ? Int(tb, "baud") : KissTnc.Baud; if (tbaud <= 0) tbaud = 19200;
                                string terr = null; bool isTest = true;
                                if (ta == "test") terr = KissTest.Start(tcom, tbaud, tb.ContainsKey("listen") ? Math.Max(5, Math.Min(120, Int(tb, "listen"))) : 30);
                                else if (ta == "kisson") terr = KissTest.SwitchToKiss(tcom, tbaud, Str(tb, "kind") ?? "tnc2");
                                else if (ta == "tx") terr = KissTest.Transmit(tcom, tbaud);
                                else isTest = false;
                                if (isTest) { if (terr != null) { SendJson(s, new Dictionary<string, object> { { "error", terr } }, 400); return; } SendJson(s, KissTest.State()); return; }
                            }
                            else if (r.Q.ContainsKey("test")) { SendJson(s, KissTest.State()); return; }
                            var keys = new[] { "tncType", "kissCom", "kissBaud", "kissTcp", "kissRemote", "kissTxDelay", "kissTxTail", "kissPersist", "kissSlot", "kissParams", "kissInit", "kissCatPort" };
                            if (r.Method == "POST") { var b = Body(r); foreach (var k in keys) if (b.ContainsKey(k)) Settings.Set(k, Str(b, k) ?? ""); }
                            var o = new Dictionary<string, object>();
                            foreach (var k in keys) o[k] = Settings.Get(k) ?? "";
                            o["type"] = KissTnc.Enabled ? "kiss" : "direwolf"; o["com"] = KissTnc.Com; o["baud"] = KissTnc.Baud; o["tcp"] = KissTnc.TcpPort; o["remote"] = KissTnc.Remote; o["running"] = KissTnc.Current != null;
                            SendJson(s, o); return;
                        }
                    case "/api/wx/lightning":
                        {
                            Func<string, double> q = k => { double v; string t; return r.Q.TryGetValue(k, out t) && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : double.NaN; };
                            SendJson(s, Weather.LightningSpots(q("s"), q("w"), q("n"), q("e"), q("lat"), q("lon"))); return;
                        }
                    case "/api/wx/alerts":
                        {
                            Func<string, double> q = k => { double v; string t; return r.Q.TryGetValue(k, out t) && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : double.NaN; };
                            double s0 = q("s"), w0 = q("w"), n0 = q("n"), e0 = q("e"), la = q("lat"), lo = q("lon");
                            if (double.IsNaN(s0) || double.IsNaN(w0) || double.IsNaN(n0) || double.IsNaN(e0)) { s0 = -90; w0 = -180; n0 = 90; e0 = 180; }
                            SendJson(s, Weather.Alerts(s0, w0, n0, e0, double.IsNaN(la) || double.IsNaN(lo) ? (double?)null : la, double.IsNaN(lo) ? (double?)null : lo)); return;
                        }
                    case "/api/groups":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string act = Str(b, "action") ?? "";
                                if (act == "save") { var l = b["groups"] as System.Collections.IEnumerable; Groups.Save(l == null ? new List<Dictionary<string, object>>() : l.Cast<object>().Select(x => x as Dictionary<string, object>).Where(x => x != null).ToList()); }
                                else if (act == "post") Groups.Post(Str(b, "name"), Str(b, "text"));
                                else if (act == "remove") Groups.Remove(Str(b, "name"), Str(b, "call"));
                                else if (act == "autoAnswer") Settings.Set("autoAnswer", Bool(b, "on") ? "true" : "false");
                            }
                            SendJson(s, Groups.State()); return;
                        }
                    case "/api/acsend":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                string act = Str(b, "action") ?? "";
                                Func<string, long> num = k => b.ContainsKey(k) && b[k] != null ? Convert.ToInt64(b[k]) : 0;
                                if (act == "start") AcBeacons.Start(Str(b, "hex"), Str(b, "via"), num("every"), Str(b, "from"), Str(b, "path"));
                                else if (act == "stop") AcBeacons.Stop(Str(b, "hex"));
                                else if (act == "autoShips") AcBeacons.SetShipAuto(Bool(b, "on"), Str(b, "via"), num("every"), Str(b, "from"), Str(b, "path"));
                                else if (act == "auto") AcBeacons.SetAuto(Bool(b, "on"), Str(b, "via"), num("every"), Str(b, "from"), Str(b, "path"), !b.ContainsKey("planes") || Bool(b, "planes"), Bool(b, "ships"), Bool(b, "wsf"));
                            }
                            SendJson(s, new Dictionary<string, object> { { "list", AcBeacons.List() }, { "says", AcBeacons.Says() }, { "auto", AcBeacons.Auto() }, { "shipAuto", AcBeacons.ShipAuto() }, { "max", AcBeacons.MaxAtOnce }, { "killsPending", KillQueue.Pending() } }); return;
                        }
                    case "/api/objects":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                // 3.77.0: from somebody who can't transmit, with no Control Station: onto every map, and a station with an APRS radio sends it
                                // The same for changing one of those, whoever does it, so there's only ever one version
                                if ((Links.OpenObjects || (Links.On && !Links.ObjectsGoToNc && !Links.IsNc && Links.Official((Str(b, "delete") ?? Str(b, "target") ?? Str(b, "oldName") ?? Str(b, "name") ?? "").Trim()) != null)) && !b.ContainsKey("objRequest") && !b.ContainsKey("sendNow") && !b.ContainsKey("restore") && !b.ContainsKey("killName") && !b.ContainsKey("import"))
                                {
                                    string tn = (Str(b, "delete") ?? Str(b, "target") ?? (string.IsNullOrEmpty(Str(b, "oldName")) ? Str(b, "name") : Str(b, "oldName")) ?? "").Trim(); bool gone = b.ContainsKey("delete") || Str(b, "foreign") == "remove"; var was = Links.Official(tn);
                                    if (was != null || !(b.ContainsKey("delete") || b.ContainsKey("foreign")))
                                    {
                                        var o = new Dictionary<string, object>(was ?? new Dictionary<string, object>()); if (!gone) foreach (var k in new[] { "name", "oldName", "lat", "lon", "sym", "comment", "every", "path" }) if (b.ContainsKey(k)) o[k] = b[k];
                                        if (!o.ContainsKey("every")) o["every"] = 10; var clean = Links.PubOf(o); if (Links.S2(clean, "oldName").Length > 0 && Links.S2(clean, "oldName") != Links.S2(clean, "name") && Links.Official(Links.S2(clean, "oldName")) != null) { var ko = Links.PubOf(Links.Official(Links.S2(clean, "oldName"))); Links.Publish(ko, null, true); }
                                        Links.Publish(clean, null, gone); ObjLog.Add(gone ? "removed" : was == null ? "created" : "changed", tn, was, gone ? null : clean, Links.MyNamePublic, Operator.Tag, Links.MyIdPublic, "", "", "");
                                        SendJson(s, new Dictionary<string, object> { { "published", true }, { "onAir", AprsNet.Any }, { "objects", ObjectBeacons.List() } }); return;
                                    }
                                }
                                if (b.ContainsKey("foreign"))
                                {
                                    // Edit or remove another station's object. A linked owner applies it and sends it under its own call;
                                    // otherwise this station takes the object over and sends it under its own call.
                                    string op = Str(b, "foreign"), fname = (Str(b, "target") ?? "").Trim(), owner = (Str(b, "owner") ?? "").Trim().ToUpperInvariant(), note = Str(b, "note") ?? "";
                                    if (fname.Length == 0) throw new Exception("Which object?");
                                    var before = new Dictionary<string, object> { { "name", fname }, { "lat", b.ContainsKey("oldLat") ? b["oldLat"] : b["lat"] }, { "lon", b.ContainsKey("oldLon") ? b["oldLon"] : b["lon"] }, { "sym", Str(b, "oldSym") ?? Str(b, "sym") }, { "comment", Str(b, "oldComment") ?? "" }, { "from", owner }, { "every", 10 }, { "via", "rf" }, { "path", "WIDE2-1" } };
                                    string oid = (ObjectBeacons.Get(fname) == null ? Links.SenderOf(fname) : null) ?? Links.OwnerIdFor(owner);
                                    if (oid != null)
                                    {
                                        var obj = new Dictionary<string, object>(); foreach (var k in new[] { "lat", "lon", "sym", "comment", "every", "via", "path" }) if (b.ContainsKey(k)) obj[k] = b[k];
                                        Links.ObjEdit(oid, op == "remove" ? "remove" : "edit", fname, obj, note, null);
                                        SendJson(s, new Dictionary<string, object> { { "routed", oid == "*" ? "the linked station that sends it" : Links.NameOfPublic(oid) }, { "objects", ObjectBeacons.List() } }); return;
                                    }
                                    if (Bool(b, "linkedOnly")) throw new Exception(owner + " isn't linked any more, so its object wasn't moved.");
                                    string me = Links.ObjectCall() ?? Station.Call() ?? "";
                                    if (op == "remove")
                                    {
                                        KillQueue.Add(new Dictionary<string, object> { { "name", fname }, { "lat", Convert.ToDouble(before["lat"], System.Globalization.CultureInfo.InvariantCulture) }, { "lon", Convert.ToDouble(before["lon"], System.Globalization.CultureInfo.InvariantCulture) }, { "sym", Str(before, "sym").Length == 2 ? Str(before, "sym") : "//" }, { "from", me }, { "via", Str(b, "via") ?? "rf" } });
                                        ObjLog.Add("removed", fname, before, null, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, owner, "", (note.Length > 0 ? note + " · " : "") + "taken over from " + owner + " and killed under " + me);
                                    }
                                    else
                                    {
                                        var n = new Dictionary<string, object>(b); n["name"] = fname; n["oldName"] = ""; n["from"] = me; n["taken"] = owner; if (!n.ContainsKey("every")) n["every"] = 10; if (!n.ContainsKey("path")) n["path"] = "WIDE2-1";
                                        var rec = ObjectBeacons.Save(n);
                                        ObjLog.Add("takenOver", fname, before, rec, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, owner, "", (note.Length > 0 ? note + " · " : "") + "taken over from " + owner);
                                    }
                                    SendJson(s, new Dictionary<string, object> { { "taken", true }, { "objects", ObjectBeacons.List() } }); return;
                                }
                                if (b.ContainsKey("restore"))
                                {
                                    var e = ObjLog.Find(Str(b, "restore")); if (e == null) throw new Exception("That change isn't in the log any more.");
                                    var snap = e.ContainsKey("before") ? e["before"] as Dictionary<string, object> : null; if (snap == null) throw new Exception("There's nothing to restore for that change.");
                                    string rname = Links.S2(snap, "name"), oid = Links.S2(e, "ownerId");
                                    var mine = ObjectBeacons.Get(rname);
                                    bool here = mine != null || oid == Links.MyIdPublic || string.IsNullOrEmpty(oid) || !Links.On;
                                    if (!here && oid != Links.MyIdPublic) { Links.ObjEdit(oid, "restore", rname, snap, "restored", null); SendJson(s, new Dictionary<string, object> { { "routed", Links.NameOfPublic(oid) }, { "objects", ObjectBeacons.List() } }); return; }
                                    var n = new Dictionary<string, object>(snap); n["oldName"] = rname; n.Remove("taken");
                                    if (Links.S2(e, "action") == "takenOver" && Links.S2(e, "byId") == Links.MyIdPublic) { ObjectBeacons.Delete(rname); ObjLog.Add("restored", rname, mine, null, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, Links.S2(e, "ownerCall"), "", "gave " + rname + " back to " + Links.S2(e, "ownerCall")); }
                                    else
                                    {
                                        if (string.IsNullOrEmpty(Links.S2(n, "from"))) n["from"] = Links.ObjectCall() ?? Station.Call() ?? "";
                                        var rec = ObjectBeacons.Save(n);
                                        ObjLog.Add("restored", rname, mine, rec, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, Links.S2(rec, "from"), Links.MyIdPublic, "");
                                    }
                                    SendJson(s, new Dictionary<string, object> { { "restored", true }, { "objects", ObjectBeacons.List() } }); return;
                                }
                                if (b.ContainsKey("killName"))
                                {
                                    // A one-off kill for an object your callsign sent from elsewhere.
                                    string kn = (Str(b, "killName") ?? "").Trim(), sym = Str(b, "sym") ?? "//", via = Str(b, "via") ?? "rf";
                                    // A linked station sends it: that station stops and sends the removal, or it would be back at the next beacon
                                    string sid = AprsRadios.IsVia(via) || ObjectBeacons.Get(kn) != null ? null : Links.SenderOf(kn); if (sid != null) { Links.ObjEdit(sid, "remove", kn, new Dictionary<string, object>(), "", null); SendJson(s, new Dictionary<string, object> { { "routed", Links.NameOfPublic(sid) }, { "objects", ObjectBeacons.List() } }); return; }
                                    if (kn.Length == 0 || kn.Length > 9 || sym.Length != 2) throw new Exception("That object can't be killed from here.");
                                    if (!System.Text.RegularExpressions.Regex.IsMatch((Str(b, "from") ?? "").ToUpperInvariant(), @"^[A-Z0-9]{1,6}(-\d{1,2})?$")) throw new Exception("That object wasn't sent by a callsign CommsUnit can send as.");
                                    KillQueue.Add(new Dictionary<string, object> { { "name", kn }, { "lat", Convert.ToDouble(b["lat"]) }, { "lon", Convert.ToDouble(b["lon"]) }, { "sym", sym }, { "from", Str(b, "from") ?? "" }, { "path", "WIDE2-1" }, { "via", via == "is" || via == "both" || AprsRadios.IsVia(via) ? via : "rf" }, { "comment", "" } });
                                }
                                else if (b.ContainsKey("delete") && Links.ObjectsGoToNc)
                                {
                                    var o = ObjectBeacons.List().FirstOrDefault(x => Links.S2(x, "name") == Str(b, "delete"));
                                    if (o != null && Links.S2(o, "nc") != "1") ObjectBeacons.Delete(Str(b, "delete"));   // this station's own, sent before the Control Station
                                    else { var rq = Links.RequestObject(o ?? new Dictionary<string, object> { { "name", Str(b, "delete") }, { "lat", b.ContainsKey("lat") ? b["lat"] : 0 }, { "lon", b.ContainsKey("lon") ? b["lon"] : 0 } }, true); SendJson(s, new Dictionary<string, object> { { "requested", rq }, { "objects", ObjectBeacons.List() } }); return; }
                                }
                                else if (b.ContainsKey("delete") && Links.NcPublishes && ObjectBeacons.List().Any(x => Links.S2(x, "name") == Str(b, "delete") && Links.S2(x, "nc") == "1"))
                                {
                                    var o = ObjectBeacons.List().First(x => Links.S2(x, "name") == Str(b, "delete")); Links.Publish(o, null, true);
                                }
                                else if (b.ContainsKey("sendNow")) { string sn = Str(b, "sendNow") ?? ""; SendJson(s, new Dictionary<string, object> { { "message", sn == "*" ? ObjectBeacons.SendAllNow() : ObjectBeacons.SendNow(sn) } }); return; }
                                else if (b.ContainsKey("delete")) { var dn = Str(b, "delete"); var bef = ObjectBeacons.Get(dn); ObjectBeacons.Delete(dn); if (bef != null) ObjLog.Add("removed", dn, bef, null, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, Links.S2(bef, "from"), Links.MyIdPublic, ""); }
                                else if (b.ContainsKey("objRequest"))
                                {
                                    string act = Str(b, "objRequest");
                                    if (act == "approve") Links.Decide(Str(b, "id"), true, null, false);
                                    else if (act == "deny") Links.Decide(Str(b, "id"), false, Str(b, "note"), false);
                                    else if (act == "cancel") Links.CancelRequest(Str(b, "id"));
                                    else if (act == "policy") Links.SetPolicy(Str(b, "station"), Str(b, "policy"));
                                    else if (act == "pubVia") Settings.Set("ncPubVia", Str(b, "value") ?? "rf");
                                    else if (act == "pubTx") Settings.Set("ncPubTx", Str(b, "value") ?? "nearest");
                                    var st = Links.ObjState(); st["objects"] = ObjectBeacons.List(); SendJson(s, st); return;
                                }
                                else if (b.ContainsKey("import"))
                                {
                                    var rows = ((System.Collections.IEnumerable)b["import"]).Cast<object>().OfType<Dictionary<string, object>>().ToList();
                                    if (Links.ObjectsGoToNc || Links.OpenObjects)   // the same way as adding them one at a time
                                    {
                                        bool ask = Links.ObjectsGoToNc; int added = 0; var bad = new List<string>(); foreach (var o in rows) try { if (ask) Links.RequestObject(Links.PubOf(o), false); else { var c = Links.PubOf(o); Links.Publish(c, null, false); ObjLog.Add("created", Links.S2(c, "name"), null, c, Links.MyNamePublic, Operator.Tag, Links.MyIdPublic, "", "", ""); } added++; } catch (Exception ex) { bad.Add(Links.S2(o, "name") + ": " + ex.Message); }
                                        SendJson(s, new Dictionary<string, object> { { "added", added }, { "errors", bad }, { "requested", ask }, { "objects", ObjectBeacons.List() } }); return;
                                    }
                                    var res = ObjectBeacons.Import(rows, Bool(b, "replace"));
                                    res["objects"] = ObjectBeacons.List(); res["tnc"] = Jobs.TncRunning && ObjectBeacons.KissPort > 0;
                                    SendJson(s, res); return;
                                }
                                else if (Links.ObjectsGoToNc && !AprsRadios.IsVia(Str(b, "via"))) { var rq = Links.RequestObject(b, false); SendJson(s, new Dictionary<string, object> { { "requested", rq }, { "objects", ObjectBeacons.List() } }); return; }
                                else if (Links.NcPublishes && !AprsRadios.IsVia(Str(b, "via"))) { Links.Publish(b, null, false); SendJson(s, new Dictionary<string, object> { { "published", true }, { "objects", ObjectBeacons.List() }, { "tnc", Jobs.TncRunning && ObjectBeacons.KissPort > 0 } }); return; }
                                else
                                {
                                    string on0 = (Str(b, "oldName") ?? "").Trim(); var bef = ObjectBeacons.Get(on0.Length > 0 ? on0 : (Str(b, "name") ?? "").Trim());
                                    var rec = ObjectBeacons.Save(b);
                                    if (bef == null || ObjLog.Differs(bef, rec)) ObjLog.Add(bef == null ? "created" : "changed", Links.S2(rec, "name"), bef, rec, Links.On ? Links.NameOfPublic(Links.MyIdPublic) : "This station", Station.Call(), Links.MyIdPublic, Links.S2(rec, "from"), Links.MyIdPublic, "");
                                }
                            }
                            if (r.Q.ContainsKey("log")) { SendJson(s, new Dictionary<string, object> { { "log", ObjLog.Recent() }, { "me", Links.MyIdPublic }, { "nc", Links.IsNc } }); return; }
                            if (r.Q.ContainsKey("linked")) { SendJson(s, new Dictionary<string, object> { { "linked", Links.OwnerCalls() } }); return; }
                            if (r.Q.ContainsKey("nc")) { var st = Links.ObjState(); st["objects"] = ObjectBeacons.List(); SendJson(s, st); return; }
                            SendJson(s, new Dictionary<string, object> { { "objects", ObjectBeacons.List() }, { "tnc", Jobs.TncRunning && ObjectBeacons.KissPort > 0 } }); return;
                        }
                    case "/api/acemg": { if (r.Method == "POST" && Bool(Body(r), "clear")) AcEmerg.Clear(); SendJson(s, AcEmerg.Status()); return; }
                    case "/api/acreg":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (Bool(b, "download")) AcRegistry.Download();
                                if (b.ContainsKey("roles")) { Settings.Set("acRoles", Str(b, "roles") ?? ""); Adsb.Reclassify(); }
                                if (b.ContainsKey("tagHex")) { Adsb.SetTag(Str(b, "tagHex"), Str(b, "tagRole")); Adsb.Reclassify(); }
                                if (b.ContainsKey("typeLookup")) Settings.Set("acTypeLookup", Bool(b, "typeLookup") ? "true" : "false");
                            }
                            var fd = AcRegistry.FileDate;
                            SendJson(s, new Dictionary<string, object> { { "state", AcRegistry.State }, { "detail", AcRegistry.Detail }, { "count", AcRegistry.Count },
                                { "date", fd == DateTime.MinValue ? "" : fd.ToString("yyyy-MM-dd") }, { "roles", Settings.Get("acRoles") ?? "" }, { "typePi", AcTypes.PiHost }, { "typeLookup", AcTypes.Enabled }, { "types", AcTypes.Count } }); return;
                        }
                    case "/api/popout":
                        {
                            Ui.Launch("http://127.0.0.1:" + Program.Port + "/?t=" + Program.Token + "&view=map", "map");
                            SendJson(s, Ok()); return;
                        }
                    case "/api/ais":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("testFile") && Devices.Fake) { SendJson(s, Ais.DecodeFile(Str(b, "testFile"))); return; }
                                if (b.ContainsKey("putBack")) { Ais.PutBack(Str(b, "shRoles"), Str(b, "shInfo"), Str(b, "shNames")); SendJson(s, Ais.TagsSaved()); return; }
                                if (b.ContainsKey("tagMmsi")) { Ais.SetShipTag(Str(b, "tagMmsi"), Ais.NormRole(Str(b, "tagRole"))); SendJson(s, new Dictionary<string, object> { { "roles", Settings.Get("shRoles") ?? "" } }); return; }
                                if (b.ContainsKey("mineMmsi"))
                                {
                                    bool wasCopy = Links.IsCopy("shi", Str(b, "mineMmsi"));
                                    Ais.SetMine(Str(b, "mineMmsi"), new Ais.Mine { Name = Str(b, "name") ?? "", NameAlways = Bool(b, "nameAlways"), Kind = Str(b, "kind") ?? "", KindAlways = Bool(b, "kindAlways"), Private = Bool(b, "private") });
                                    // "Use what the ship sends", for a name or type a linked station shared: removed there too
                                    if (!wasCopy && Ais.OwnMine(Str(b, "mineMmsi")) == null && Links.On && Links.SharedBy("shi", Str(b, "mineMmsi")) != null) try { Links.EditShared("shi", Str(b, "mineMmsi"), "", true); } catch (Exception qx) { Noticed.Note(qx); }
                                    Ais.Renamed(); Links.TagsSoon(); var mi = Ais.MineInfo(Str(b, "mineMmsi")); Events.Publish(new Dictionary<string, object> { { "type", "shMine" }, { "mine", new Dictionary<string, object>(mi) } }); mi["names"] = Settings.Get("shNames") ?? ""; mi["info"] = Settings.Get("shInfo") ?? ""; SendJson(s, mi); return;
                                }
                                if (b.ContainsKey("nameMmsi")) { Ais.SetUserName(Str(b, "nameMmsi"), Str(b, "name")); SendJson(s, new Dictionary<string, object> { { "names", Settings.Get("shNames") ?? "" } }); return; }
                                if (b.ContainsKey("shNames")) { Settings.Set("shNames", Str(b, "shNames") ?? ""); Ais.Renamed(); SendJson(s, new Dictionary<string, object> { { "names", Settings.Get("shNames") ?? "" } }); return; }
                                if (b.ContainsKey("tagShip") || b.ContainsKey("untagShip"))
                                {
                                    if (b.ContainsKey("untagShip")) Ais.ForgetShip(Str(b, "untagShip")); else Ais.TagShip(Str(b, "mmsi"), Str(b, "name"), Str(b, "tagShip"), Bool(b, "private"), Str(b, "was"), Str(b, "kind"), Str(b, "when"));
                                    SendJson(s, Ais.TagsSaved()); return;
                                }
                                if (b.ContainsKey("shRoles")) { Settings.Set("shRoles", Str(b, "shRoles") ?? ""); Ais.TidyTags(); SendJson(s, Ais.TagsSaved()); return; }
                                foreach (var k in new[] { "aisSource", "aisHost", "aisProto", "aisShow", "aisWeb", "aisWebOn" }) if (b.ContainsKey(k)) Settings.Set(k, Str(b, k));
                                if (b.ContainsKey("aisPort")) Settings.Set("aisPort", Int(b, "aisPort").ToString());
                                Ais.Apply();
                            }
                            Ais.TidyOnce();   // a page can ask before the start is through
                            if (r.Q.ContainsKey("mine")) { SendJson(s, Ais.MineInfo(r.Q["mine"])); return; }
                            if (r.Q.ContainsKey("all")) { SendJson(s, Ais.AllNow()); return; }
                            SendJson(s, new Dictionary<string, object> { { "known", Ais.KnownNames() }, { "web", Settings.Get("aisWeb") ?? "" }, { "webDefault", Ais.WebDefault }, { "webOn", Ais.WebOn }, { "webState", Ais.WebState }, { "webDetail", Ais.WebDetail }, { "source", Ais.Source }, { "on", (Ais.Source ?? "off") != "off" }, { "host", Settings.Get("aisHost") ?? "127.0.0.1" }, { "port", Ais.Port }, { "proto", Ais.Proto }, { "show", Ais.Show }, { "state", Ais.State }, { "detail", Ais.Detail }, { "roles", Settings.Get("shRoles") ?? "" }, { "names", Settings.Get("shNames") ?? "" }, { "info", Settings.Get("shInfo") ?? "" } }); return;
                        }
                    case "/api/drones":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (Str(b, "action") == "find") { SendJson(s, Drones.FindList(Str(b, "url"))); return; }
                                if (Str(b, "action") == "boards") { SendJson(s, DroneBoard.List()); return; }
                                if (Str(b, "action") == "load") { DroneBoard.Load(Str(b, "port")); SendJson(s, DroneBoard.Status()); return; }
                                if (b.ContainsKey("testLines") && Devices.Fake) { foreach (var l in (Str(b, "testLines") ?? "").Split('\n')) Drones.Line(l.Trim()); }
                                else Drones.Configure(Str(b, "com"), Str(b, "url"), Str(b, "source"));
                            }
                            var ds = Drones.Status(); ds["drones"] = Drones.Snapshot(); ds["load"] = DroneBoard.Status(); SendJson(s, ds); return;
                        }
                    case "/api/sdr":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                string act = Str(b, "action") ?? "";
                                if (act == "install") Sdr.Install(Str(b, "tool"));
                                else if (act == "installAll") { foreach (var t in new[] { "zadig", "ais", "ais-sdrplay", "adsb", "rtlfm" }) if (Sdr.Status(t) != "ready") Sdr.Install(t); }
                                else if (act == "setAprs") SdrAprs.Set(b);
                                else if (act == "zadig") Sdr.OpenZadig();
                                else if (act == "start") Sdr.Start(Str(b, "which"));
                                else if (act == "stop") Sdr.Stop(Str(b, "which"));
                                else if (act == "set")
                                {
                                    string w = Str(b, "which");
                                    if (w != "ais" && w != "adsb") throw new Exception("unknown decoder");
                                    if (b.ContainsKey("args")) Settings.Set(w + "SdrArgs", Str(b, "args") ?? "");
                                    if (b.ContainsKey("kind")) Settings.Set(w + "SdrKind", Str(b, "kind") ?? "");
                                    if (b.ContainsKey("index")) Sdr.Choose(w, Int(b, "index"));
                                }
                            }
                            var ai = Sdr.Find("ais"); var di = Sdr.Find("adsb");
                            SendJson(s, new Dictionary<string, object> {
                                { "devices", Sdr.Devices() },
                                { "tools", new Dictionary<string, object> { { "ais", Sdr.Status(Settings.Get("aisSdrKind") == "sdrplay" ? "ais-sdrplay" : "ais") }, { "adsb", Sdr.Status("adsb") }, { "zadig", Sdr.Status("zadig") } } },
                                { "all", new Dictionary<string, object> { { "zadig", Sdr.Status("zadig") }, { "ais", Sdr.Status("ais") }, { "ais-sdrplay", Sdr.Status("ais-sdrplay") }, { "adsb", Sdr.Status("adsb") }, { "rtlfm", Sdr.Status("rtlfm") } } },
                                { "aprs", SdrAprs.State() },
                                { "running", new Dictionary<string, object> { { "ais", Sdr.Running("ais") }, { "adsb", Sdr.Running("adsb") } } },
                                { "index", new Dictionary<string, object> { { "ais", ai.Missing ? -1 : ai.Index }, { "adsb", di.Missing ? -1 : di.Index } } },
                                { "kinds", new Dictionary<string, object> { { "ais", Sdr.KindOf("ais") }, { "adsb", Sdr.KindOf("adsb") } } },
                                { "missing", new Dictionary<string, object> { { "ais", ai.Missing ? ai.Serial : "" }, { "adsb", di.Missing ? di.Serial : "" } } },
                                { "retry", new Dictionary<string, object> { { "ais", Sdr.Waiting("ais") }, { "adsb", Sdr.Waiting("adsb") } } },
                                { "args", new Dictionary<string, object> { { "ais", Settings.Get("aisSdrArgs") ?? "" }, { "adsb", Settings.Get("adsbSdrArgs") ?? "" } } },
                                { "defaults", new Dictionary<string, object> { { "ais", Sdr.DefaultArgs("ais", ai) }, { "adsb", Sdr.DefaultArgs("adsb", di) } } },
                                { "tail", new Dictionary<string, object> { { "ais", Sdr.Tail("ais") }, { "adsb", Sdr.Tail("adsb") }, { "aprs", SdrAprs.Tail() } } } }); return;
                        }
                    case "/api/adsb":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("testFile") && Devices.Fake) { SendJson(s, Adsb.DecodeFile(Str(b, "testFile"), Str(b, "mode") ?? "raw")); return; }
                                if (Str(b, "action") == "probe") { SendJson(s, Adsb.Feeds.Probe(Str(b, "host") ?? "", Str(b, "skip") ?? "", Str(b, "main") ?? "")); return; }
                                if (b.ContainsKey("source")) Settings.Set("adsbSource", Str(b, "source"));
                                if (b.ContainsKey("feeds")) { var fl = b["feeds"] as System.Collections.IEnumerable; Adsb.Feeds.Set(fl == null ? new object[0] : fl.Cast<object>().ToArray()); }
                                Adsb.Configure(Bool(b, "on"), Str(b, "host"), b.ContainsKey("port") ? Int(b, "port") : 0, Str(b, "mode"));
                            }
                            SendJson(s, new Dictionary<string, object> { { "on", Adsb.On }, { "source", Adsb.Source }, { "host", Settings.Get("adsbHost") ?? "127.0.0.1" }, { "port", Settings.Get("adsbPort") ?? "30003" }, { "mode", Settings.Get("adsbMode") == "raw" ? "raw" : "sbs" }, { "state", Adsb.State }, { "detail", Adsb.Detail }, { "feeds", Adsb.Feeds.Snapshot(true) } }); return;
                        }
                    case "/api/istx":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("gen")) { if (!License.LooksAmateur(Str(b, "gen"))) throw new Exception("A passcode can only be made for an amateur callsign."); SendJson(s, new Dictionary<string, object> { { "pass", AprsIs.Passcode(Str(b, "gen")) } }); return; }
                                if (b.ContainsKey("send"))
                                {
                                    var err = AprsIs.Send(Str(b, "src"), Str(b, "send"), Str(b, "what") ?? "packet");
                                    if (err != null) throw new Exception("Not sent to APRS-IS: " + err + ".");
                                    SendJson(s, Ok()); return;
                                }
                                if (b.ContainsKey("alsoCall")) { var err = AlsoIs.Configure(Str(b, "alsoCall"), Str(b, "alsoPass")); if (err != null) throw new Exception(err[0].ToString().ToUpperInvariant() + err.Substring(1) + "."); }
                                if (b.ContainsKey("alsoCheck")) AlsoIs.CheckNow();
                                if (b.ContainsKey("beaconNow")) { var err = IsBeacon.SendNow(); if (err != null) throw new Exception("Not sent: " + err + "."); SendJson(s, Ok()); return; }
                                bool changed = false;
                                if (b.ContainsKey("tx")) { string v = Bool(b, "tx") ? "true" : "false"; if (v != Settings.Get("isTx")) { Settings.Set("isTx", v); changed = true; } }
                                if (b.ContainsKey("pass")) { string v = (Str(b, "pass") ?? "").Trim(); if (v.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(v, @"^-?\d{1,5}$")) throw new Exception("The passcode is a number, up to 5 digits."); if (v != (Settings.Get("isPass") ?? "")) { Settings.Set("isPass", v); changed = true; } }
                                if (b.ContainsKey("beacon")) Settings.Set("isBeacon", Program.Json.Serialize(b["beacon"]));
                                if (changed) AprsIs.Reconnect();
                            }
                            var bc = IsBeacon.Cfg(); object every; bc.TryGetValue("every", out every);
                            SendJson(s, new Dictionary<string, object> { { "also", AlsoIs.Status() }, { "tx", AprsIs.TxEnabled }, { "hasPass", AprsIs.Pass.Length > 0 }, { "verified", AprsIs.Verified }, { "state", AprsIs.State }, { "server", AprsIs.Server }, { "lic", AprsIs.LicenseNote }, { "licBlock", AprsIs.LicenseBlock }, { "rx", Settings.Get("aprsis") == "true" }, { "rxConn", AprsIs.RxConn }, { "rxKm", AprsIs.FilterKm() }, { "igOn", Igate.On }, { "beaconEvery", every ?? 0 }, { "beaconByAprs", Beacons.PositionToInternet } }); return;
                        }
                    case "/api/aprsis":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r);
                                if (b.ContainsKey("conn")) Settings.Set("isRxConn", Bool(b, "conn") ? "true" : "false");
                                AprsIs.Configure(Bool(b, "on"), Str(b, "call") ?? "", Convert.ToDouble(b.ContainsKey("lat") ? b["lat"] : 0, System.Globalization.CultureInfo.InvariantCulture),
                                    Convert.ToDouble(b.ContainsKey("lon") ? b["lon"] : 0, System.Globalization.CultureInfo.InvariantCulture), Math.Max(5, Math.Min(20000, Int(b, "km"))));
                            }
                            SendJson(s, new Dictionary<string, object> { { "state", AprsIs.State }, { "server", AprsIs.Server }, { "conn", AprsIs.RxConn } }); return;
                        }
                    case "/api/digi":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); bool wasOn = Igate.On; string wasPass = AprsIs.Pass;
                                foreach (var k in new[] { "digiMode", "digiAliases", "digiMaxHops", "igOn", "igTx", "igTxPath" }) if (b.ContainsKey(k)) Settings.Set(k, Str(b, k) ?? "");
                                if (Igate.On && b.ContainsKey("pass")) { Settings.Set("isPass", Str(b, "pass") ?? ""); }
                                if (Igate.On != wasOn && !Igate.On) AprsIs.Reconnect();   // log back in without the passcode if nothing else needs it
                                if (Igate.On && (!wasOn || AprsIs.Pass != wasPass))
                                {
                                    // the IGate needs CommsUnit's APRS-IS connection, logged in with the passcode
                                    var pos = Station.Pos(); string call = Station.Call() ?? "";
                                    if (pos != null && call.Length > 0 && Settings.Get("aprsis") != "true") AprsIs.Configure(true, call, Convert.ToDouble(pos["lat"]), Convert.ToDouble(pos["lon"]), 50);
                                    else AprsIs.Reconnect();
                                }
                            }
                            SendJson(s, new Dictionary<string, object> { { "digiMode", Digi.Mode }, { "digiAliases", Settings.Get("digiAliases") ?? "" }, { "digiMaxHops", Settings.Get("digiMaxHops") ?? "2" },
                                { "digiCount", Digi.Count }, { "digiLast", Digi.LastAt }, { "digiDetail", Digi.Detail }, { "dwDigi", Digi.DireWolfDigiOn() },
                                { "igOn", Igate.On }, { "igTx", Igate.TxOn }, { "igTxPath", Settings.Get("igTxPath") ?? "WIDE1-1" }, { "igUp", Igate.Up }, { "igDown", Igate.Down }, { "igDetail", Igate.Detail }, { "dwIgate", Igate.DireWolfIgateOn() },
                                { "isState", AprsIs.State }, { "isVerified", AprsIs.Verified }, { "isServer", AprsIs.Server }, { "hasPass", AprsIs.Pass.Length > 0 } });
                            return;
                        }
                    case "/api/wlforms":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                try
                                {
                                    if (a == "start") { SendJson(s, WlForms.Start(Str(b, "id"), Str(b, "incident"), Str(b, "mission"))); return; }
                                    if (a == "result") { SendJson(s, WlForms.Result(Str(b, "key"))); return; }
                                    if (a == "view") { SendJson(s, WlForms.View(Str(b, "b64"))); return; }
                                    if (a == "parse") { SendJson(s, WlForms.ParseOut(Str(b, "b64"))); return; }
                                    if (a == "pack") { SendJson(s, WlForms.Pack(Str(b, "display"), Str(b, "reply"), b["vars"] as Dictionary<string, object>)); return; }
                                    if (a == "reply") { SendJson(s, WlForms.Reply(Str(b, "b64"), Str(b, "body"), Str(b, "subject"), Str(b, "from"))); return; }
                                    if (a == "import") WlForms.Import(Str(b, "folder"));
                                    else if (a == "download") WlForms.Download();
                                    else throw new Exception("Unknown action");
                                }
                                catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                            }
                            SendJson(s, WlForms.List()); return;
                        }
                    case "/api/ref":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                try
                                {
                                    if (a == "download") RefDocs.Download(Str(b, "id"));
                                    else if (a == "import") RefDocs.Import(Str(b, "id"), Str(b, "title"), Str(b, "version"), Str(b, "name"), Str(b, "data"));
                                    else if (a == "delete") RefDocs.Delete(Str(b, "id"));
                                    else throw new Exception("Unknown action");
                                }
                                catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                            }
                            SendJson(s, RefDocs.List()); return;
                        }
                    case "/api/forms":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string a = Str(b, "action") ?? "";
                                try
                                {
                                    if (a == "send" || a == "save") { SendJson(s, Links.FormSave(b, a == "send")); return; }
                                    if (a == "read") { SendJson(s, Links.FormRead(Str(b, "id"))); return; }
                                    if (a == "reply") { SendJson(s, Links.FormReply(Str(b, "id"), b.ContainsKey("reply") ? b["reply"] as Dictionary<string, object> : null)); return; }
                                    if (a == "delete") { Links.FormDelete(Str(b, "id")); SendJson(s, new Dictionary<string, object> { { "ok", true } }); return; }
                                    if (a == "winlink") { SendJson(s, Links.FormWinlink(b)); return; }
                                    if (a == "wlstate") { long at; long.TryParse(Str(b, "at"), out at); SendJson(s, Links.FormWlState(Str(b, "id"), Str(b, "box"), at)); return; }
                                    if (a == "shares") { SendJson(s, Links.FormShares(b)); return; }
                                    if (a == "keep") { SendJson(s, Links.FormKeep(b)); return; }
                                    if (a == "replied") { SendJson(s, Links.FormReplied(Str(b, "id"), b.ContainsKey("reply") ? b["reply"] as Dictionary<string, object> : null)); return; }
                                    if (a == "deleteAll") { SendJson(s, new Dictionary<string, object> { { "count", Links.FormDeleteAll((b["ids"] as System.Collections.IEnumerable ?? new object[0]).Cast<object>().Select(x => Convert.ToString(x)).ToList()) } }); return; }
                                    if (a == "zip") { SendJson(s, new Dictionary<string, object> { { "b64", WlForms.Zip(b["files"] as System.Collections.IEnumerable) } }); return; }
                                    if (a == "unzip") { SendJson(s, new Dictionary<string, object> { { "text", WlForms.PackageIn(Str(b, "b64")) } }); return; }
                                    SendJson(s, new Dictionary<string, object> { { "error", "Unknown action" } }, 400); return;
                                }
                                catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; }
                            }
                            SendJson(s, new Dictionary<string, object> { { "list", Links.FormList() }, { "me", Links.MyId }, { "myName", Links.MyNamePublic ?? "" } }); return;
                        }
                    case "/api/chat":
                        {
                            if (r.Method == "POST") { var b = Body(r); if (Str(b, "action") == "delete") { Links.DeleteChat(Str(b, "id"), Str(b, "thread")); SendJson(s, new Dictionary<string, object> { { "ok", true } }); return; } if (Str(b, "action") == "group") { var gm = (b.ContainsKey("members") ? b["members"] as System.Collections.IEnumerable : null ?? new object[0]).Cast<object>().Select(Convert.ToString); SendJson(s, Links.SaveChatGroup(Str(b, "id"), Str(b, "name"), gm)); return; } if (Str(b, "action") == "leave") { Links.LeaveChatGroup(Str(b, "id")); SendJson(s, new Dictionary<string, object> { { "ok", true } }); return; } SendJson(s, Links.SendChat(Str(b, "to"), Str(b, "text"))); return; }
                            SendJson(s, new Dictionary<string, object> { { "list", Links.ChatLog() }, { "me", Links.MyId }, { "groups", Links.ChatGroups() } }); return;
                        }
                    case "/api/links":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string act = Str(b, "action") ?? "";
                                if (act == "on") { Settings.Set("linkOn", Str(b, "on") == "true" ? "true" : "false"); if (!string.IsNullOrEmpty(Str(b, "name"))) Settings.Set("linkName", Str(b, "name")); int lp; if (int.TryParse(Str(b, "port"), out lp) && lp > 0) Settings.Set("linkPort", lp.ToString()); if (Str(b, "on") == "true" && Links.SignedOffAt > 0) Links.Rejoin(); else Links.Apply(); }
                                else if (act == "pair") { var tok = Links.Pair(Str(b, "addr"), Int(b, "port") > 0 ? Int(b, "port") : 7373, Str(b, "network")); var res = Links.Get(); res["token"] = tok; SendJson(s, res); return; }
                                else if (act == "code") { var res = Links.Get(); res["paired"] = Links.FinishPair(Str(b, "token"), Str(b, "code")); SendJson(s, res); return; }
                                else if (act == "update") Links.Update(Str(b, "id"), b);
                                else if (act == "unpair") Links.Unpair(Str(b, "id"));
                                else if (act == "signoff") { string did; try { did = Links.SignOff(); } catch (Exception ex) { SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400); return; } var res = Links.Get(); res["handed"] = did; SendJson(s, res); return; }
                                else if (act == "rejoin") Links.Rejoin();
                                else if (act == "testRf") { Links.TestRf(Str(b, "line") ?? ""); SendJson(s, Ok()); return; }
                                else if (act == "testIs" && Devices.Fake) { IsCache.Add(Str(b, "line") ?? "", Jobs.Now()); SendJson(s, Ok()); return; }
                                else if (act == "gwDecline") Links.SetDecline(Str(b, "on") == "true");
                                else if (act == "nc") Links.NcAction(Str(b, "op"), Str(b, "on"));
                                else if (act == "objCall") Links.SetObjectCall(Str(b, "which"), Str(b, "call"));
                                else if (act == "hostSelf") Links.SetHostSelf(Str(b, "on") == "true");
                                else if (act == "hostPick") Links.SetHostPick(Str(b, "id"));
                                else if (act == "msgVia")
                                {
                                    var e = Links.MsgVia(Str(b, "vid"), Str(b, "route") ?? "rf", Str(b, "to") ?? "", Str(b, "info") ?? "", AprsIs.Pass);
                                    SendJson(s, new Dictionary<string, object> { { "ok", e == null }, { "error", e ?? "" } }); return;
                                }
                            }
                            if (r.Q.ContainsKey("recent")) { SendJson(s, new Dictionary<string, object> { { "items", Links.Recent() }, { "objs", Links.LinkedObjects() } }); return; }
                            if (r.Q.ContainsKey("aprs")) { SendJson(s, Links.ToAprs()); return; }
                            SendJson(s, Links.Get()); return;
                        }
                    case "/api/connections":
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string act = Str(b, "action");
                                if (act == "freshOk") { DeviceWatch.Seen(Str(b, "key")); SendJson(s, Connections.Get()); return; }
                                if (act == "dismiss") { Settings.Set("connNotice", null); SendJson(s, Connections.Get()); return; }
                                if (b.ContainsKey("stdPorts") || b.ContainsKey("privPortBase"))   // 3.33: who shares 8000/8001, and where CommsUnit's own ports start
                                {
                                    string was = Ports.Std; int wasBase = Ports.Base;
                                    if (b.ContainsKey("privPortBase")) { int pb; if (!int.TryParse(Str(b, "privPortBase"), out pb) || pb < 1025 || pb > 64000) throw new Exception("Pick a starting port from 1025 to 64000."); Settings.Set("privPortBase", pb.ToString()); }
                                    if (b.ContainsKey("stdPorts")) Settings.Set("stdPorts", Str(b, "stdPorts") ?? "none");
                                    DataLinks.Reload();
                                    if ((was == "aprs") != (Ports.Std == "aprs") || wasBase != Ports.Base) if (Jobs.TncRunning && !KissTnc.Enabled) ThreadPool.QueueUserWorkItem(_ => { try { Jobs.RestartTnc("ports changed"); } catch (Exception qx) { Noticed.Note(qx); } });
                                    SendJson(s, Connections.Get()); return;
                                }
                                if (b.ContainsKey("aprsName")) Connections.SetAprsName(Str(b, "aprsName"));
                                if (act == "aprsRemoved") { Jobs.StopTnc(); RadioShare.Forget(); }   // also a start waiting to be tried again
                                if (b.ContainsKey("aprsRadio")) { Settings.Set("aprsRadio", Str(b, "aprsRadio") ?? ""); Settings.Set("aprsIfc", Str(b, "aprsIfc") ?? ""); SendJson(s, Connections.Get()); return; }   // 3.40: the APRS connection's radio and interface
                                if (act == "reload") { DataLinks.Reload(); SendJson(s, Connections.Get()); return; }   // Check again: a modem installed since
                                if (act == "getArdopcf") { ArdopCopy.GetCf(); SendJson(s, Connections.Get()); return; }
                                if (b.ContainsKey("list")) Connections.Save(b["list"]);
                                else if (act != null && !b.ContainsKey("aprsName"))
                                {
                                    var v = DataLinks.Get(Str(b, "key") ?? ""); if (v == null) throw new Exception("That modem isn't running.");
                                    if (act == "connect")
                                    {
                                        var to = Str(b, "to");
                                        if (v.Ready) v.Connect(to);
                                        else if (!v.OnDemand) throw new Exception("That modem isn't running.");
                                        else if (!v.CanOpen) throw new Exception(v.Label + " isn't installed (or CommsUnit can't find it).");
                                        else { var po = DataLinks.OwnerOf(v.ConnId); var pe = po != null && po.Lazy ? po.Open() : null; if (pe != null) throw new Exception(DataLinks.PttOwner.Busy(pe) ? (OtherPrograms.Name ?? "Another program") + " is using the radio. Close it first." : "The radio's port didn't open: " + pe); ThreadPool.QueueUserWorkItem(_ => { try { v.Open(null); v.Connect(to); } catch (Exception ex) { Events.Publish(new Dictionary<string, object> { { "type", "toast" }, { "text", ex.Message }, { "error", true } }); } }); }
                                    }
                                    else if (act == "disconnect") v.Disconnect();
                                    else if (act == "listen") { v.ListenWanted = Str(b, "on") != "false"; v.Listen(v.ListenWanted); }
                                    else if (act == "send") { var e = v.SendData(Str(b, "text") ?? ""); if (e != null) throw new Exception(e); }
                                    else if (act == "restart") { DataLinks.Reload(); }
                                }
                                else if (b.ContainsKey("varaExe")) { Settings.Set(Str(b, "kind") == "hf" ? "varaHfExe" : "varaFmExe", Str(b, "varaExe")); }
                            }
                            SendJson(s, Connections.Get()); return;
                        }
                    case "/api/devices": SendJson(s, Devices.Get()); return;
                    case "/api/conntest": SendJson(s, ConnTest.Run(Body(r))); return;
                    case "/api/tone": SendJson(s, ConnTest.Tone(Body(r))); return;
                    case "/api/levels": SendJson(s, Levels.All()); return;
                    case "/api/adapters": SendJson(s, Adapters.List()); return;
                    case "/api/settings": AppSettings(r, s); return;
                    case "/api/geocode": Geocode(r, s); return;
                    case "/api/aprsradios":   // 3.66.0: more APRS radios, their maps, and sending on one
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string via = "c:" + (Str(b, "conn") ?? ""), info = Str(b, "info") ?? "";
                                if (info.Length == 0) throw new Exception("There's nothing to send.");
                                if (!AprsRadios.Known(via)) throw new Exception("That radio isn't set up any more.");
                                if (!AprsRadios.Ready(via)) throw new Exception("That radio isn't ready. See its card on Configuration > Radios and feeds.");
                                if (!AprsRadios.Send(via, Station.Call(), MsgHost.Path, info)) throw new Exception("It couldn't be sent.");
                                SendJson(s, new Dictionary<string, object> { { "ok", true } }); return;
                            }
                            SendJson(s, AprsRadios.Get()); return;
                        }
                    case "/api/mymaps": SendJson(s, MyMaps.Do(r.Method == "POST" ? Body(r) : new Dictionary<string, object>())); return;   // 3.94.0
                    case "/api/anttune": SendJson(s, AntTune.Do(r.Method == "POST" ? Body(r) : new Dictionary<string, object>())); return;   // 3.93.0
                    case "/api/gpssky": SendJson(s, r.Q.ContainsKey("from") ? r.Q["from"] == PiGps.Id ? PiGps.Sky() : GpsSky.GetFar(r.Q["from"], !r.Q.ContainsKey("ask")) : GpsSky.Get()); return;   // 3.74.0: the last 3 hours of satellites, and blocked sky
                    case "/api/gpsfeed":   // 3.65.0
                        {
                            if (r.Method == "POST")
                            {
                                var b = Body(r); string act = Str(b, "action");
                                if (act == "setClock") GpsFeed.SetNow();
                                else if (act == "gpx") { SendJson(s, new Dictionary<string, object> { { "text", GpsFeed.Gpx() } }); return; }
                                else if (act == "newTrack") GpsFeed.NewTrack();
                                else if (act == "findPi") { SendJson(s, PiGps.Find(Str(b, "url"))); return; }   // 3.83.0
                                else if (act == "fakeSky") GpsSky.FakeEvery(Convert.ToInt32(b["s"]));
                                else if (act == "fakeSlow") GpsFeed.FakeSlow(Convert.ToDouble(b["ms"]));
                                else if (act == "fakeNtp" && Devices.Fake) Settings.Set("ntpTest", Str(b, "at"));
                                else if (act == "fakeSkew" && Devices.Fake) Mono.FakeSkew = Convert.ToInt64(b["ms"]);
                                else
                                {
                                    foreach (var k in new[] { "follow", "smart", "track", "share", "shareTime" }) if (b.ContainsKey(k)) Settings.Set("gps" + char.ToUpperInvariant(k[0]) + k.Substring(1), Bool(b, k) ? "true" : "false");
                                    if (b.ContainsKey("clock")) Settings.Set("gpsClock", Str(b, "clock") == "set" ? "set" : "warn");
                                    if (b.ContainsKey("posFrom")) Settings.Set("gpsPosFrom", Str(b, "posFrom") ?? "");
                                    if (b.ContainsKey("pi")) PiGps.Configure(Str(b, "pi"));
                                    if (b.ContainsKey("com")) { string c = (Str(b, "com") ?? "").Trim(), who = c.Length > 0 ? Connections.PortUser(c) : null; if (who != null) throw new Exception(c + " belongs to " + who + ". Pick the GPS's own port."); GpsFeed.Picked(c); Settings.Set("gpsCom", c); Settings.Set("gpsBaud", Str(b, "baud") ?? "0"); GpsFeed.Apply(); }
                                    if (b.ContainsKey("share") || b.ContainsKey("shareTime") || b.ContainsKey("clock") || b.ContainsKey("com")) ThreadPool.QueueUserWorkItem(_ => { try { Links.StatusNow(); } catch (Exception qx) { Noticed.Note(qx); } });
                                }
                            }
                            if (r.Q.ContainsKey("watch")) PiGps.Watch(); SendJson(s, GpsFeed.Get()); return;
                        }
                    case "/api/gps": if (r.Q.ContainsKey("source") && GpsFeed.Owns(r.Q["source"]))
                        {
                            var g = GpsFeed.Get(); if (!(g["fix"] is bool && (bool)g["fix"])) throw new Exception("The GPS feed on " + r.Q["source"] + " has no fix right now."); SendJson(s, new Dictionary<string, object> { { "lat", g["lat"] }, { "lon", g["lon"] }, { "alt", g["alt"] }, { "sats", g["inUse"] }, { "source", "GPS on " + r.Q["source"] } }); return;
                        }
                        { int bd = 0; if (r.Q.ContainsKey("baud")) int.TryParse(r.Q["baud"], out bd); SendJson(s, Gps.Read(r.Q.ContainsKey("source") ? r.Q["source"] : "windows", bd)); return; }
                    case "/leaflet.js": ServeResource(s, "leaflet.js", "text/javascript; charset=utf-8"); return;
                    case "/leaflet.css": ServeResource(s, "leaflet.css", "text/css; charset=utf-8"); return;
                    case "/icon.png": ServeResource(s, "icon.png", "image/png"); return;
                    case "/api/events": Sse(r, s); return;
                    case "/api/info": SendJson(s, Info()); return;
                    case "/api/mappack":
                        {
                            if (r.Method == "POST") { var b = Body(r); MapPack.Set(Str(b, "path"), Str(b, "mode")); }
                            SendJson(s, MapPack.Status()); return;
                        }
                    case "/api/gokit":
                        {
                            var b = r.Method == "POST" ? Body(r) : new Dictionary<string, object>(); string act = Str(b, "action") ?? "status";
                            if (act == "set") GoKit.SetDir(Str(b, "dir"));
                            else if (act == "build") GoKit.Build();
                            else if (act == "open") GoKit.Open(Str(b, "path"));
                            SendJson(s, GoKit.Status()); return;
                        }
                    case "/api/stationpos": SendJson(s, Station.Pos() ?? new Dictionary<string, object>()); return;   // 3.43: night mode at sunset
                    case "/api/run": Run(r, s); return;
                    case "/api/input": { var b = Body(r); Jobs.Input(Int(b, "job"), Str(b, "text") ?? ""); SendJson(s, Ok()); return; }
                    case "/api/stop": { var b = Body(r); Jobs.Stop(Int(b, "job")); SendJson(s, Ok()); return; }
                    case "/api/jobs": SendJson(s, Jobs.List()); return;
                    case "/api/read": ReadFile(r, s); return;
                    case "/api/write": WriteFile(r, s); return;
                    case "/api/list": ListDir(r, s); return;
                    case "/api/pick": Pick(r, s); return;
                    case "/api/guide": { var g = Resource((r.Query ?? "").Contains("n=quick") ? "guide-quick.pdf" : "guide-user.pdf"); if (g == null) throw new Exception("The guide isn't in this copy of CommsUnit."); Send(s, 200, "application/pdf", g); return; }
                    case "/api/open": OpenThing(r, s); return;
                    case "/api/tooldir": SetToolDir(r, s); return;
                    case "/api/mkdir": { var b = Body(r); string p = Program.ResolvePath(Str(b, "path")); Directory.CreateDirectory(p); SendJson(s, new Dictionary<string, object> { { "ok", true }, { "path", p } }); return; }
                }
                Send(s, 404, "text/plain", Encoding.UTF8.GetBytes("not found"));
            }
            catch (Exception ex)
            {
                Log.Write("API " + r.Path + ": " + ex.Message);
                SendJson(s, new Dictionary<string, object> { { "error", ex.Message } }, 400);
            }
        }

        static Dictionary<string, object> Ok() { return new Dictionary<string, object> { { "ok", true } }; }
        static Dictionary<string, object> Body(Request r)
        {
            return string.IsNullOrEmpty(r.Body) ? new Dictionary<string, object>() : Program.Json.Deserialize<Dictionary<string, object>>(r.Body);
        }
        static string Str(Dictionary<string, object> b, string k) { object v; return b.TryGetValue(k, out v) && v != null ? v.ToString() : null; }
        static int Int(Dictionary<string, object> b, string k) { return Convert.ToInt32(b[k]); }
        static bool Bool(Dictionary<string, object> b, string k) { object v; return b.TryGetValue(k, out v) && v is bool && (bool)v; }

        internal static byte[] Resource(string name)
        {
            var asm = Assembly.GetExecutingAssembly();
            string res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(name));
            if (res == null) return null;
            using (var st = asm.GetManifestResourceStream(res))
            using (var ms = new MemoryStream()) { st.CopyTo(ms); return ms.ToArray(); }
        }

        void ServeIndex(Stream s)
        {
            // Allow a side-loaded ui.html (next to the exe) to override the built-in one, for easy tweaking.
            string side = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui.html");
            string html = File.Exists(side) ? File.ReadAllText(side) : Encoding.UTF8.GetString(Resource("ui.html"));
            html = html.Replace("__TOKEN__", Program.Token);
            Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html),
                 "Content-Security-Policy: default-src 'self' 'unsafe-inline' data:; connect-src 'self'; img-src 'self' data: https://tile.openstreetmap.org\r\n");
        }

        void ServeResource(Stream s, string name, string type)
        {
            var b = Resource(name);
            if (b == null) { Send(s, 404, "text/plain", new byte[0]); return; }
            Send(s, 200, type, b);
        }

        void Sse(Request r, Stream s)
        {
            long since = 0;
            string v;
            if (r.Q.TryGetValue("since", out v)) long.TryParse(v, out since);
            if (r.Headers.TryGetValue("Last-Event-ID", out v)) { long le; if (long.TryParse(v, out le)) since = Math.Max(since, le); }
            var head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\nConnection: keep-alive\r\n\r\n");
            s.Write(head, 0, head.Length);
            s.Flush();
            Program.ClientConnected();
            try
            {
                var hello = Encoding.UTF8.GetBytes("retry: 1000\n\n");
                s.Write(hello, 0, hello.Length); s.Flush();
                while (true)
                {
                    var evs = Events.Wait(since, 15000);
                    var sb = new StringBuilder();
                    if (evs.Count == 0) sb.Append(": ping\n\n");
                    foreach (var e in evs) { sb.Append("id: ").Append(e.Key).Append("\ndata: ").Append(e.Value).Append("\n\n"); since = e.Key; }
                    var b = Encoding.UTF8.GetBytes(sb.ToString());
                    s.Write(b, 0, b.Length);
                    s.Flush();
                }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            finally { Program.ClientDisconnected(); }
        }

        object Info()
        {
            var tools = new Dictionary<string, object>();
            foreach (var t in Program.Tools) tools[t] = Program.HasTool(Program.ToolDir, t);
            var confs = new List<string>();
            var docs = new List<string>();
            try { confs = Directory.GetFiles(Program.ToolDir, "*.conf").Select(Path.GetFileName).OrderBy(x => x).ToList(); } catch (Exception qx) { Noticed.Note(qx); }
            try { docs = Directory.GetFiles(Path.Combine(Program.ToolDir, "doc")).Select(Path.GetFileName).OrderBy(x => x).ToList(); } catch (Exception qx) { Noticed.Note(qx); }
            return new Dictionary<string, object> {
                { "toolDir", Program.ToolDir }, { "tools", tools }, { "confs", confs }, { "docs", docs },
                { "boot", Program.BootId }, { "studioVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3) }, { "direwolfVersion", DwVersion.Get() }, { "online", Net.Online },
                { "windows", Program.IsWindows }, { "seq", Events.Current }, { "jobs", Jobs.List() },
                { "home", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) },
                { "sep", Path.DirectorySeparatorChar.ToString() }
            };
        }

        void Run(Request r, Stream s)
        {
            var b = Body(r);
            var args = new List<string>();
            object a;
            if (b.TryGetValue("args", out a) && a is System.Collections.ArrayList)
                foreach (var x in (System.Collections.ArrayList)a) args.Add(Convert.ToString(x));
            var job = Jobs.Start(Str(b, "tool"), args, Str(b, "stdin"), Bool(b, "keepStdin"), Str(b, "cwd"));
            SendJson(s, new Dictionary<string, object> { { "job", job.Id } });
        }

        void ReadFile(Request r, Stream s)
        {
            string p = Program.ResolvePath(r.Q["path"]);
            if (!File.Exists(p)) { SendJson(s, new Dictionary<string, object> { { "exists", false }, { "path", p } }); return; }
            var fi = new FileInfo(p);
            if (fi.Length > 32 * 1024 * 1024) throw new Exception("File is too large to open here.");
            if (ConfMeta.IsConf(p)) { ConfMeta.Migrate(p); SendJson(s, new Dictionary<string, object> { { "exists", true }, { "path", p }, { "text", ConfMeta.Inject(p, File.ReadAllText(p)) } }); return; }
            SendJson(s, new Dictionary<string, object> { { "exists", true }, { "path", p }, { "text", File.ReadAllText(p) } });
        }

        void WriteFile(Request r, Stream s)
        {
            var b = Body(r);
            string p = Program.ResolvePath(Str(b, "path"));
            string text = Str(b, "text") ?? "";
            if (ConfMeta.IsConf(p)) text = ConfMeta.FromPage(p, text);   // CommsUnit's own lines go to its settings, not Dire Wolf's file
            if (Bool(b, "backup") && File.Exists(p))
            {
                try { File.Copy(p, p + ".bak", true); } catch (Exception qx) { Noticed.Note(qx); }
            }
            try
            {
                string dir = Path.GetDirectoryName(p);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (Program.IsWindows && !Bool(b, "lf")) text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
                File.WriteAllText(p, text, new UTF8Encoding(false));
            }
            catch (UnauthorizedAccessException)
            {
                throw new Exception("Windows would not let me save " + p + ". If Dire Wolf is under Program Files, move the folder somewhere like Documents.");
            }
            var res = new Dictionary<string, object> { { "ok", true }, { "path", p } };
            try { if (string.Equals(Path.GetFullPath(p), Path.GetFullPath(Jobs.TncConfPath()), StringComparison.OrdinalIgnoreCase)) res["tncRestart"] = Jobs.NeedsRestartFor(File.ReadAllText(p)); } catch (Exception qx) { Noticed.Note(qx); }
            SendJson(s, res);
        }

        void ListDir(Request r, Stream s)
        {
            string p = Program.ResolvePath(r.Q.ContainsKey("path") ? r.Q["path"] : "");
            string pattern = r.Q.ContainsKey("pattern") ? r.Q["pattern"] : "*";
            var files = new List<object>();
            if (Directory.Exists(p))
                foreach (var f in Directory.GetFiles(p, pattern).OrderByDescending(File.GetLastWriteTime))
                {
                    var fi = new FileInfo(f);
                    files.Add(new Dictionary<string, object> { { "name", fi.Name }, { "path", fi.FullName }, { "size", fi.Length }, { "modified", fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm") } });
                }
            SendJson(s, new Dictionary<string, object> { { "path", p }, { "exists", Directory.Exists(p) }, { "files", files } });
        }

        void Pick(Request r, Stream s)
        {
            var b = Body(r);
            if (!Program.IsWindows && !Devices.Fake) { SendJson(s, new Dictionary<string, object> { { "unsupported", true } }); return; }
            string path = Program.ServiceMode ? TrayJobs.Pick(Str(b, "kind") ?? "open", Str(b, "filter"), Str(b, "initial"), Str(b, "title")) : Ui.Pick(Str(b, "kind") ?? "open", Str(b, "filter"), Str(b, "initial"), Str(b, "title"));
            SendJson(s, new Dictionary<string, object> { { "path", path } });
        }

        void OpenThing(Request r, Stream s)
        {
            var b = Body(r);
            string target = Str(b, "target") ?? "";
            if (target.StartsWith("http://") || target.StartsWith("https://"))
            {
                // 3.24: a Windows service has no desktop to open a browser on, so the window opens the page itself
                if (Program.ServiceMode) { SendJson(s, new Dictionary<string, object> { { "inPage", true } }); return; }
                if (Program.IsWindows)
                {
                    try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); Log.Write("Opened " + target); }
                    catch (Exception ex)
                    {
                        Log.Write("Couldn't open " + target + " with the default browser: " + ex.Message);
                        bool done = false;
                        foreach (var exe in Ui.Browsers()) { if (!File.Exists(exe)) continue; try { Process.Start(new ProcessStartInfo(exe, "\"" + target + "\"") { UseShellExecute = false }); Log.Write("Opened " + target + " in " + Path.GetFileName(exe)); done = true; break; } catch (Exception qx) { Noticed.Note(qx); } }
                        if (!done) { SendJson(s, new Dictionary<string, object> { { "inPage", true } }); return; }
                    }
                }
            }
            else
            {
                string p = Program.ResolvePath(target);
                if (!File.Exists(p) && !Directory.Exists(p)) throw new Exception("Not found: " + p);
                if (Program.IsWindows && Program.ServiceMode)
                {
                    // the tray icon runs on the signed-in person's desktop: it opens it there
                    if (!TrayJobs.Add(Bool(b, "reveal") && File.Exists(p) ? "reveal" : "open", p)) throw new Exception("CommsUnit runs as a Windows service, which can't open windows on your desktop. Turn on its tray icon (Configuration > This computer > Windows service) and it opens folders for you.");
                    SendJson(s, new Dictionary<string, object> { { "viaTray", true } }); return;
                }
                if (Program.IsWindows)
                {
                    if (Bool(b, "reveal") && File.Exists(p)) Process.Start("explorer.exe", "/select,\"" + p + "\"");
                    else Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
                }
            }
            SendJson(s, Ok());
        }

        // 3.48.0: the clock's format, "24", "12" or "off", for the app, the shared map, the screen saver and the Roku
        public static string Clock { get { var c = Settings.Get("clock"); return c == "12" || c == "off" ? c : "24"; } }
        public static bool ClockUtc { get { return Settings.Get("clockUtc") != "false"; } }   // 3.49.0: UTC next to the local time
        void AppSettings(Request r, Stream s)
        {
            if (r.Method == "POST")
            {
                var b = Body(r);
                foreach (var kv in b)
                {
                    bool on = kv.Value is bool && (bool)kv.Value;
                    if (kv.Key == "runAtLogin") Startup.Enabled = on;
                    else if (kv.Key == "keepRunning" || kv.Key == "autoStart" || kv.Key == "autoRestart" || kv.Key == "clockUtc" || kv.Key == "clockSecs" || kv.Key == "showDemo") Settings.Set(kv.Key, on ? "true" : "false");
                    else if (kv.Key == "units" || kv.Key == "msgState" || kv.Key == "purpose" || ((kv.Key == "formFavs" || kv.Key == "formInc") && Convert.ToString(kv.Value).Length < 100000)) Settings.Set(kv.Key, Convert.ToString(kv.Value));
                    else if (kv.Key == "clocks") { var c = Convert.ToString(kv.Value); if (c.Length <= 1000) Settings.Set("clocks", c); }   // 3.62.0: more time zones at the top, [{z,n}] as JSON; the page checks them
                    else if (kv.Key == "clock") { var c = Convert.ToString(kv.Value); Settings.Set("clock", c == "12" || c == "off" ? c : "24"); }
                }
            }
            SendJson(s, new Dictionary<string, object> {
                { "keepRunning", Settings.Get("keepRunning") == "true" }, { "autoStart", Settings.Get("autoStart") == "true" },
                { "autoRestart", Jobs.AutoRestart }, { "dwLog", Jobs.DwLogPath ?? "" },
                { "runAtLogin", Startup.Enabled }, { "background", Program.Background }, { "units", Settings.Get("units") ?? "mi" },
                { "msgState", Settings.Get("msgState") ?? "" }, { "clock", Clock }, { "clockUtc", ClockUtc }, { "clockSecs", Settings.Get("clockSecs") != "false" }, { "clocks", Settings.Get("clocks") ?? "" }, { "purpose", Settings.Get("purpose") ?? "" }, { "formFavs", Settings.Get("formFavs") ?? "" }, { "formInc", Settings.Get("formInc") ?? "" }, { "showDemo", Settings.Get("showDemo") == "true" }
            });
        }

        // Address or place lookup through OpenStreetMap's Nominatim service (needs internet).
        void Geocode(Request r, Stream s)
        {
            string q = r.Q.ContainsKey("q") ? r.Q["q"] : "";
            if (q.Trim().Length < 3) throw new Exception("Type at least a few characters of the address or place.");
            if (Net.OfflineMode) throw new Exception("Looking up an address needs the internet, and you're working offline.");
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                using (var wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    wc.Headers[HttpRequestHeader.UserAgent] = Tiles.UserAgent;
                    string json = wc.DownloadString("https://nominatim.openstreetmap.org/search?format=json&limit=5&q=" + Uri.EscapeDataString(q));
                    Send(s, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
                }
            }
            catch (WebException ex) { throw new Exception("Address lookup needs an internet connection (" + ex.Message + ")."); }
        }

        void SetToolDir(Request r, Stream s)
        {
            var b = Body(r);
            string p = Str(b, "path");
            if (string.IsNullOrEmpty(p) || !Program.HasTool(p, "direwolf"))
                throw new Exception("direwolf" + (Program.IsWindows ? ".exe" : "") + " is not in that folder.");
            Program.ToolDir = p.TrimEnd('\\', '/');
            Settings.Set("toolDir", Program.ToolDir);
            SendJson(s, Info());
        }
    }
}
