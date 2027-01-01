// CommsUnit. Internet services and working offline.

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
    static class Net
    {
        // TCP keepalive (3.15): a feed whose far end went away without closing (a network outage, a rebooted Pi) is noticed
        // in about a minute, and the feed reconnects by itself, even on a quiet feed that legitimately sends nothing for a while.
        public static void KeepAlive(TcpClient c)
        {
            try
            {
                var so = c.Client; so.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                var v = new byte[12]; BitConverter.GetBytes(1u).CopyTo(v, 0); BitConverter.GetBytes(30000u).CopyTo(v, 4); BitConverter.GetBytes(5000u).CopyTo(v, 8);
                if (Program.IsWindows) so.IOControl(IOControlCode.KeepAliveValues, v, null);   // first probe after 30 s idle, then every 5 s
            }
            catch (Exception qx) { Noticed.Note(qx); }
        }

        static readonly object gate = new object();
        class Svc { public DateTime Ok, Fail; public string Err = ""; }
        static readonly Dictionary<string, Svc> svcs = new Dictionary<string, Svc>();
        static Timer timer;
        static bool online = true; static DateTime since = DateTime.UtcNow;
        public static void Init() { timer = new Timer(_ => Probe(), null, 15000, 60000); }
        // Working offline (your choice): CommsUnit makes no internet connections at all until you turn it off.
        public static bool OfflineMode { get { return Settings.Get("offlineMode") == "true"; } }
        public static void Guard() { if (OfflineMode) throw new Exception("working offline"); }
        public static void SetOffline(bool off)
        {
            if (off == OfflineMode) return;
            Settings.Set("offlineMode", off ? "true" : "false");
            Log.Write(off ? "Working offline: no internet connections until you turn this off" : "Back online: internet connections allowed again");
            Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", online }, { "offline", off }, { "ts", Jobs.Now() } });
            AprsIs.Reconnect();
            if (Jobs.TncRunning && DwConf.HasIgate(Jobs.TncConfPath())) ThreadPool.QueueUserWorkItem(_ => Jobs.RestartTnc(off ? "working offline: Dire Wolf's igate is off" : "back online: Dire Wolf's igate is on again"));
        }
        // The buttons on the Network page.
        public static string Act(string what)
        {
            bool needsNet = what == "aprsis" || what == "radar" || what == "alerts" || what == "faa" || what == "fcc" || what == "lightlist" || what == "igate" || what == "tiles";
            if (needsNet && OfflineMode) throw new Exception("Not available while you're working offline.");
            switch (what)
            {
                case "aprsis": if (Settings.Get("aprsis") != "true") throw new Exception("APRS-IS is turned off in Configuration."); AprsIs.Reconnect(); return "Reconnecting to APRS-IS";
                case "radar": case "alerts": Weather.ForceRefresh(); return "Getting the latest weather";
                case "tiles": return "Refreshing the map in view";
                case "faa": AcRegistry.CheckNow(); return "Checking for a newer FAA registry";
                case "fcc": FccList.Download(); return "Getting the FCC license list";
                case "lightlist": ThreadPool.QueueUserWorkItem(_ => LightList.Refresh()); return "Checking for a newer Light List";
                case "igate":
                    if (!Jobs.TncRunning) throw new Exception("Start the TNC first: Dire Wolf runs the igate.");
                    ThreadPool.QueueUserWorkItem(_ => Jobs.RestartTnc("reconnecting Dire Wolf's igate")); return "Restarting Dire Wolf to reconnect its igate";
                case "adsb": Adsb.Reconnect(); return "Reconnecting to the aircraft source";
                case "ais": Ais.Apply(); return "Reconnecting to the ship source";
                case "drones": Drones.Restart(); return "Reconnecting to the drone sources";
                case "tnc": if (Jobs.TncRunning) { ThreadPool.QueueUserWorkItem(_ => Jobs.RestartTnc("restarted from the Network page")); return "Restarting the TNC"; } Jobs.StartTnc(); return "Starting the TNC";
            }
            if (what.StartsWith("feed:")) { Adsb.Feeds.StartAll(); return "Reconnecting the aircraft lists"; }
            throw new Exception("Unknown action");
        }
        static Svc Get(string n) { Svc s; if (!svcs.TryGetValue(n, out s)) svcs[n] = s = new Svc(); return s; }
        public static void Ok(string name) { if (Links.NetRelayed) { lock (gate) Get(name).Err = "through the services host"; return; } lock (gate) Get(name).Ok = DateTime.UtcNow; SetOnline(true); }   // relayed data doesn't mean this station's internet works
        public static void Fail(string name, string err) { lock (gate) { var s = Get(name); s.Fail = DateTime.UtcNow; s.Err = err ?? ""; } }
        public static bool Online { get { return online; } }
        static DateTime LastAnyOk() { lock (gate) return svcs.Values.Select(s => s.Ok).DefaultIfEmpty(DateTime.MinValue).Max(); }
        static void SetOnline(bool on)
        {
            bool changed; lock (gate) { changed = online != on; if (changed) { online = on; since = DateTime.UtcNow; } }
            if (!changed) return;
            Log.Write(on ? "Internet is back" : "Internet unreachable: using saved data");
            Events.Publish(new Dictionary<string, object> { { "type", "net" }, { "online", on }, { "ts", Jobs.Now() } });
        }
        static int probing;
        static void Probe()
        {
            if (OfflineMode || Demo.Playing) return;
            if (Math.Abs((DateTime.UtcNow - LastAnyOk()).TotalSeconds) < 120) return;
            if (Interlocked.Exchange(ref probing, 1) == 1) return;
            try
            {
                using (var c = new TcpClient())
                {
                    var ar = c.BeginConnect(Settings.Get("netProbeHost") ?? "tile.openstreetmap.org", 443, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(6000) && c.Connected) { c.EndConnect(ar); Ok("probe"); }
                    else throw new Exception("no answer");
                }
            }
            catch (Exception ex) { Fail("probe", ex.Message); SetOnline(false); }
            finally { Interlocked.Exchange(ref probing, 0); }
        }
        static object Row(string name, string label, string state, string detail, string saved)
        {
            if (OfflineMode && state != "unused") { state = "paused"; detail = "Paused: you're working offline"; }
            Svc s; lock (gate) svcs.TryGetValue(name, out s);
            return new Dictionary<string, object> { { "name", name }, { "label", label }, { "state", state }, { "detail", detail ?? "" }, { "saved", saved ?? "" },
                { "ok", s == null || s.Ok == DateTime.MinValue ? (object)null : Jobs.Epoch(s.Ok) }, { "fail", s == null || s.Fail == DateTime.MinValue ? (object)null : Jobs.Epoch(s.Fail) }, { "err", s == null ? "" : s.Err } };
        }
        static string Svc2(string name, bool used)
        {
            if (!used) return "unused";
            Svc s; lock (gate) svcs.TryGetValue(name, out s);
            if (s == null || (s.Ok == DateTime.MinValue && s.Fail == DateTime.MinValue)) return online ? "idle" : "down";
            if (s.Fail > s.Ok) return "down";
            return "ok";
        }
        static string Age(DateTime t) { if (t == DateTime.MinValue) return ""; var m = (DateTime.UtcNow - t).TotalMinutes; return m < 1 ? "just now" : m < 60 ? (int)m + " min ago" : m < 2880 ? (int)(m / 60) + " h ago" : (int)(m / 1440) + " days ago"; }
        static DateTime tileStatAt; static string tileStat = "";
        static string TileStat()
        {
            if ((Mono.Utc - tileStatAt).TotalSeconds < 60) return tileStat;
            tileStatAt = Mono.Utc;
            try { var d = new DirectoryInfo(Path.Combine(Program.AppDataDir, "tiles")); if (!d.Exists) return tileStat = "none yet"; var f = d.GetFiles("*.png", SearchOption.AllDirectories); tileStat = f.Length.ToString("N0") + " saved, " + (f.Sum(x => x.Length) / 1048576.0).ToString("0.#") + " MB"; }
            catch { tileStat = ""; }
            return tileStat;
        }
        public static Dictionary<string, object> Status()
        {
            var rows = new List<object>();
            bool isOn = Settings.Get("aprsis") == "true";
            rows.Add(Row("aprsis", "APRS-IS (stations, objects, messages by internet)", !isOn ? "unused" : AprsIs.State == "offline" ? "paused" : AprsIs.State == "connected" ? "ok" : AprsIs.State == "connecting" ? "idle" : "down",
                isOn ? (AprsIs.State == "connected" ? "Connected to " + AprsIs.Server + (AprsIs.Verified ? ", can send" : ", receive only") : AprsIs.Detail) : "Turned off",
                File.Exists(Path.Combine(Program.AppDataDir, "aprsis-cache.txt")) ? File.ReadAllLines(Path.Combine(Program.AppDataDir, "aprsis-cache.txt")).Length + " stations and objects, saved " + Age(File.GetLastWriteTimeUtc(Path.Combine(Program.AppDataDir, "aprsis-cache.txt"))) : ""));
            if (Links.NetViaHost || (!online && Links.CanRelayNet)) rows.Add(Row("relay", "Through the services host (" + (Links.NetRelayHost.Length > 0 ? Links.NetRelayHost : "linked") + ")", Links.NetViaHost ? "ok" : Links.NetRelayErr.Length > 0 ? "down" : "idle",
                Links.NetViaHost ? "Map tiles, radar, lightning and warnings come through it: " + Links.NetRelayCount + " items, " + (Links.NetRelayBytes / 1048576.0).ToString("0.0") + " MB" : Links.NetRelayErr.Length > 0 ? Links.NetRelayErr : "Used when this station has no internet", ""));
            rows.Add(Row("tiles", "Map tiles (OpenStreetMap)", Svc2("tiles", true), "", TileStat()));
            rows.Add(Row("radar", "Weather radar (NWS, through Iowa Environmental Mesonet)", Svc2("radar", Weather.RadarUsed), Weather.RadarUsed ? "" : "Weather is off on the map", Weather.RadarSaved()));
            bool ltgUsed = (Mono.Utc - Weather.LtgAt).TotalMinutes < 30;
            bool eqUsed = Settings.Get("eqOn") == "true"; rows.Add(Row("quakes", "Earthquakes (US Geological Survey)", Svc2("quakes", eqUsed), eqUsed ? "" : "Earthquakes are off: Tools, Earthquakes on the map", ""));
            rows.Add(Row("lightning", "Lightning (NOAA nowCOAST)", Svc2("lightning", ltgUsed), ltgUsed ? "" : "Lightning is off on the map", ""));
            bool snUsed = (Mono.Utc - Weather.SnowAt).TotalMinutes < 30;
            rows.Add(Row("snowtype", "Rain or snow, for the radar's colors (NOAA MRMS)", Svc2("snowtype", Weather.TypeUsed), Weather.TypeUsed ? "" : "Snow colors aren't in use", ""));
            rows.Add(Row("snow", "Snow on the ground (NOAA NOHRSC)", Svc2("snow", snUsed), snUsed ? "" : "Snow on the ground is off on the map", ""));
            rows.Add(Row("alerts", "Weather warnings (National Weather Service)", Svc2("alerts", Weather.AlertsUsed), Weather.AlertsUsed ? "" : "Warnings are off on the map", Weather.AlertsSaved()));
            var faa = Path.Combine(Program.AppDataDir, "faa-registry.tsv");
            rows.Add(Row("fcc", "FCC license list", Svc2("fcc", FccList.Have || FccList.State == "downloading"), FccList.State == "downloading" ? "Downloading " + FccList.Detail : "For checking callsigns offline", FccList.Have ? "Dated " + FccList.Date : "Not downloaded"));
            rows.Add(Row("faa", "FAA aircraft registry", Svc2("faa", AcRegistry.State == "downloading" || File.Exists(faa)), AcRegistry.State == "downloading" ? "Downloading" : "Checked monthly", File.Exists(faa) ? "Saved " + Age(File.GetLastWriteTimeUtc(faa)) + ", " + (new FileInfo(faa).Length / 1048576.0).ToString("0") + " MB" : ""));
            rows.Add(Row("lightlist", "Coast Guard Light List (buoys and lights)", Svc2("lightlist", LightList.Count > 0 || LightList.State == "downloading"), LightList.State == "downloading" ? "Downloading " + LightList.Detail : LightList.Districts.Length > 0 ? "District " + LightList.Districts + ", checked weekly" : "", LightList.Count > 0 ? LightList.Count.ToString("N0") + " aids, saved " + Age(LightList.Fetched) : ""));
            foreach (var nm in Links.XferNames())
            {
                var x = Links.XferOf(nm); if (x == null) continue; string what = nm == "faa" ? "FAA registry" : nm == "lightlist" ? "Light List" : "A" + Links.WhatOf(nm).Substring(1);
                string det = x.State == "copying" ? (x.Next * 100 / Math.Max(1, x.Chunks)) + "% of " + (x.Size / 1048576.0).ToString("0.0") + " MB over the links"
                    : x.State == "done" ? "Copy of " + new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(x.Ts).ToLocalTime().ToString("d MMM yyyy") + " received " + x.Done.ToLocalTime().ToString("HH:mm") : x.State.Replace("stopped: ", "Stopped: ");
                rows.Add(Row("share:" + nm, what + " from " + x.From, x.State == "copying" ? "copying" : x.State == "done" ? "ok" : "down", det, ""));
            }
            string conf = Jobs.TncConfPath(); bool ig = DwConf.HasIgate(conf);
            rows.Add(Row("igate", "Dire Wolf igate", !ig ? "unused" : !Jobs.TncRunning ? "idle" : Svc2("igate", true), !ig ? "No igate in direwolf.conf" : !Jobs.TncRunning ? "Runs when the TNC is started" : "", ""));
            rows.Add(Row("actypes", "Aircraft types (hexdb.io)", Svc2("actypes", AcTypes.Enabled && (AcTypes.Lookups > 0 || svcs.ContainsKey("actypes"))), AcTypes.Enabled ? "Each aircraft looked up once, for its shape on the map" : "Turned off in Configuration", AcTypes.Count > 0 ? AcTypes.Count.ToString("N0") + " aircraft types saved" : ""));
            rows.Add(Row("github", "GitHub (SDR decoder downloads)", Svc2("github", svcs.ContainsKey("github")), "Only when you install SDR tools", ""));
            var local = new List<object>();
            // Each local source: is it set up, connected, and has data arrived recently? ("quiet" thresholds suit each kind of source)
            Func<string, string, string, string, DateTime, int, string, Dictionary<string, object>> L = (key, label, st, detail, last, quietSec, act) =>
            {
                string state = st == "connected" ? "ok" : st == "off" ? "unused" : st == "connecting" ? "idle" : "down";
                if (state == "ok" && quietSec > 0 && (last == DateTime.MinValue ? (DateTime.UtcNow - Program.Started).TotalSeconds > quietSec : (DateTime.UtcNow - last).TotalSeconds > quietSec)) { state = "quiet"; detail = "No data for " + Age(last == DateTime.MinValue ? Program.Started : last).Replace(" ago", ""); }
                return new Dictionary<string, object> { { "key", key }, { "label", label }, { "state", state }, { "detail", detail ?? "" }, { "last", last == DateTime.MinValue ? (object)null : Jobs.Epoch(last) }, { "act", act } };
            };
            bool tnc = Jobs.TncRunning;
            local.Add(L("tnc", "Radio (Dire Wolf TNC)", tnc ? "connected" : "off", tnc ? (Jobs.LastRx == DateTime.MinValue ? "Running, nothing heard yet" : "Running") : "Stopped", Jobs.LastRx, 0, "tnc"));
            if (Adsb.Source != "off") local.Add(L("adsb", "Aircraft: " + (Adsb.Source == "sdr" ? "SDR on this computer" : Adsb.Detail.Length > 0 && Adsb.State == "connected" ? Adsb.Detail : "main source"), Adsb.State, Adsb.State == "connected" ? "" : Adsb.Detail, Adsb.LastData, 120, "adsb"));
            foreach (var f in Adsb.Feeds.Snapshot(true).Cast<Dictionary<string, object>>())
            {
                if (!Convert.ToBoolean(f["on"])) continue;
                object ago = f.ContainsKey("ago") ? f["ago"] : null; var last = ago == null ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(-Convert.ToDouble(ago));
                local.Add(L("feed:" + f["id"], "Aircraft" + (Convert.ToBoolean(f["uat"]) ? " (978)" : "") + ": " + (Convert.ToString(f["type"]) == "json" ? Convert.ToString(f["url"]) : Convert.ToString(f["host"]) + ":" + Convert.ToString(f["port"])), Convert.ToString(f["state"]), Convert.ToString(f["state"]) == "connected" ? "" : Convert.ToString(f["detail"]), last, 60, "feed:" + f["id"]));
            }
            if (Drones.Com != "") local.Add(L("droneUsb", "Drones: receiver on " + Drones.Com, Drones.UsbState, Drones.UsbState == "connected" ? "" : Drones.UsbDetail, Drones.UsbLast, 60, "drones"));
            if (Drones.Url != "") local.Add(L("droneNet", "Drones: " + Drones.Url, Drones.NetState, Drones.NetState == "connected" ? "" : Drones.NetDetail, Drones.NetLast, 60, "drones"));
            if (Ais.Source != "off") local.Add(L("ais", "Ships: " + (Ais.Source == "sdr" ? "SDR on this computer" : "AIS"), Ais.State, Ais.State == "connected" ? "" : Ais.Detail, Ais.LastData, 600, "ais"));
            return new Dictionary<string, object> { { "online", online }, { "offline", OfflineMode }, { "viaHost", Links.NetViaHost ? Links.NetRelayHost : "" }, { "igate", ig }, { "tnc", tnc }, { "since", Jobs.Epoch(since) }, { "services", rows }, { "local", local }, { "demo", Demo.Status() } };
        }
    }
}
