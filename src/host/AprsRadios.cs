// CommsUnit. More than one APRS radio (3.66.0): a second radio on another frequency, such as a search and rescue channel,
// with its own map. What it hears is never passed to APRS-IS unless it's on the region's standard frequency.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace CommsUnit
{
    static class AprsRadios
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string S(Dictionary<string, object> c, string k) { return Connections.S(c, k); }

        // ---- which connections, and their frequency
        public static bool Is(Dictionary<string, object> c) { return Connections.HasFn(c, "aprs"); }
        static Dictionary<string, object> Conn(string id) { return Connections.List().FirstOrDefault(c => S(c, "id") == id && Is(c)); }
        // "c:<connection>": how a message, an object or a kill says which radio it goes out on ("rf" is the main APRS radio)
        public static bool IsVia(string via) { return via != null && via.StartsWith("c:"); }
        public static string IdOf(string via) { return via.Substring(2); }
        public static bool Known(string via) { return IsVia(via) && Conn(IdOf(via)) != null; }
        public static double Mhz(string s) { double v; return double.TryParse((s ?? "").Trim(), NumberStyles.Float, Inv, out v) && v > 1 && v < 3000 ? v : 0; }
        public static string Fmt(double mhz) { return mhz.ToString("0.000##", Inv); }

        // The 2 m APRS frequency where a station is. 0: not known.
        static readonly double[] All = { 144.390, 144.575, 144.640, 144.660, 144.800, 144.930, 145.175, 145.570 };
        public static double Standard(double la, double lo)
        {
            Func<double, double, double, double, bool> In = (s, n, w, e) => la >= s && la <= n && lo >= w && lo <= e;
            if (In(-48, -34, 166, 180)) return 144.575;                                   // New Zealand
            if (In(-45, -10.5, 112, 155)) return 145.175;                                 // Australia
            if (In(24, 46, 129.3, 146.5)) return 144.660;                                 // Japan
            if (In(-11, 20.5, 95, 141)) return 144.390;                                   // Thailand, Malaysia, Indonesia
            if (In(18, 53, 97, 129.3)) return 144.640;                                    // China, Taiwan
            if (In(-56, -17.5, -76, -69.5)) return 144.390;                               // Chile
            if (In(-56, -30, -69.5, -53.3) || In(-30, -22, -69.5, -57.6)) return 144.930;   // Argentina, Uruguay
            if (In(-4.3, 13, -79.5, -67)) return 144.390;                                 // Colombia
            if (In(-34, 5.3, -74, -34)) return 145.570;                                   // Brazil
            if (In(7, 84, -180, -50)) return 144.390;                                     // North America
            if (In(-35, 82, -25, 60) || In(50, 82, 60, 180)) return 144.800;              // Europe, Africa, Russia
            return 0;
        }
        public static double StandardHere() { try { var p = Station.Pos(); return p == null ? 0 : Standard(Convert.ToDouble(p["lat"], Inv), Convert.ToDouble(p["lon"], Inv)); } catch { return 0; } }
        // The map a radio's stations go on: "" is the main map, otherwise the frequency, so two radios on one frequency share a map.
        public static string Layer(Dictionary<string, object> c)
        {
            double f = Mhz(S(c, "aprsFreq")), std = StandardHere(); if (f == 0) return "0";
            return (std > 0 ? Math.Abs(f - std) < 0.0006 : All.Any(x => Math.Abs(f - x) < 0.0006)) ? "" : Fmt(f);
        }
        // The callsign on this radio: the station's, or the station's with an SSID of its own.
        static string CallOf(Dictionary<string, object> c)
        {
            string me = (Station.Call() ?? "").ToUpperInvariant(), ss = S(c, "aprsSsid"); int n;
            if (me.Length == 0 || ss.Length == 0 || !int.TryParse(ss, out n)) return me;
            return License.Base(me) + (n > 0 ? "-" + n : "");
        }
        public static string CallFor(string via) { var c = IsVia(via) ? Conn(IdOf(via)) : null; return c == null ? Station.Call() : CallOf(c); }
        static bool Yes(Dictionary<string, object> c, string k) { var v = S(c, k); return v == "True" || v == "true" || v == "1"; }

        // Checks and tidies a connection's APRS settings when it's saved.
        public static void Tidy(Dictionary<string, object> c, List<string> fns, string name)
        {
            if (!fns.Contains("aprs")) { foreach (var k in new[] { "aprsFreq", "aprsOwn", "aprsSsid", "aprsBeacon", "aprsDigi" }) c.Remove(k); return; }
            if (fns.Contains("packet")) throw new Exception(name + " can't do both APRS and Packet: each needs the radio to stay on its own frequency.");
            double f = Mhz(S(c, "aprsFreq")); if (f == 0) throw new Exception("Type the APRS frequency of " + name + " in MHz, for example 144.990.");
            c["aprsFreq"] = Fmt(f);
            int n; string ss = S(c, "aprsSsid"); if (ss.Length > 0 && (!int.TryParse(ss, out n) || n < 0 || n > 15)) throw new Exception("The SSID is a number from 0 to 15.");
            string d = S(c, "aprsDigi"); if (d != "fill" && d != "wide") c["aprsDigi"] = "";
            if (fns.Count > 1) { c["homeFn"] = "aprs"; c["homeFreq"] = Fmt(f); }   // Winlink borrows it, then it goes back to APRS
        }

        // ---- sending
        static bool Busy(string id) { return WlSession.On(id); }
        public static bool Ready(string via) { int p; string d; return IsVia(via) && Known(via) && !Demo.Playing && !Busy(IdOf(via)) && DataLinks.PacketReady(IdOf(via), out p, out d); }
        public static bool Send(string via, string from, string path, string info)
        {
            var c = IsVia(via) ? Conn(IdOf(via)) : null; if (c == null) return false;
            string me = (Station.Call() ?? "").ToUpperInvariant(); if ((from ?? "").ToUpperInvariant() == me) from = CallOf(c);
            var no = ObjectBeacons.NotByRadio(from); if (no != null) { Log.Write("Not sent on " + S(c, "name") + ": " + no); return false; }
            if (!Frame(IdOf(via), ObjectBeacons.Ax25(from, "APDW18", path ?? "", info), "a packet")) return false;
            Log.Write("Sent on " + S(c, "name") + ": " + from + ">APDW18" + (string.IsNullOrEmpty(path) ? "" : "," + path) + ":" + info);
            return true;
        }
        // 3.90.0: one packet on a radio set up for Winlink, whether or not it does APRS
        public static bool Raw(string id, string info) { return Frame(id, ObjectBeacons.Ax25(Station.Call(), "ID", "", info), "the station's ID", true); }
        static bool Frame(string id, byte[] ax25, string what, bool any = false)
        {
            if (!any && !Ready("c:" + id)) return false;
            try
            {
                var t = DataLinks.TncOf(id); if (t != null) return t.Send(ObjectBeacons.Kiss(ax25));
                var d = DataLinks.CopyOf(id); if (d == null) return false;
                using (var tc = new TcpClient())   // Dire Wolf's AGW port: "K" sends a frame as it is
                {
                    tc.Connect(IPAddress.Loopback, d.AgwPort); var h = new byte[36 + 1 + ax25.Length]; h[4] = (byte)'K'; BitConverter.GetBytes(ax25.Length + 1).CopyTo(h, 28); ax25.CopyTo(h, 37);
                    var st = tc.GetStream(); st.Write(h, 0, h.Length); st.Flush(); Thread.Sleep(250);
                }
                return true;
            }
            catch (Exception ex) { Log.Write("Couldn't send " + what + " on " + id + ": " + ex.Message); return false; }
        }
        public static bool Any { get { return Connections.List().Any(Is); } }
        public static bool Beaconing { get { return Connections.List().Any(c => Is(c) && Yes(c, "aprsBeacon")); } }
        // The station's position beacon, on every APRS radio that's ticked for it.
        public static void Beacon(string path, string info)
        {
            foreach (var c in Connections.List().Where(c => Is(c) && Yes(c, "aprsBeacon"))) Send("c:" + S(c, "id"), Station.Call(), path, info);
        }

        // ---- receiving
        class Item { public string Layer, Name, Line, Via, Conn, Call; public long Ts; }
        static readonly Dictionary<string, Item> recent = new Dictionary<string, Item>();
        static readonly Dictionary<string, string> linked = new Dictionary<string, string>();   // a linked station's radio by its frequency: layer -> name
        static Dictionary<string, object> Ev(Item i) { return new Dictionary<string, object> { { "type", "aprs2" }, { "layer", i.Layer }, { "name", i.Name }, { "line", i.Line }, { "ts", i.Ts }, { "via", i.Via }, { "conn", i.Conn }, { "call", i.Call } }; }
        static string Subject(string line)
        {
            int c = line.IndexOf(':'), g = line.IndexOf('>'); string src = g > 0 ? line.Substring(0, g) : line, info = c > 0 ? line.Substring(c + 1) : "";
            if (info.Length >= 11 && info[0] == ';') return "obj:" + info.Substring(1, 9).TrimEnd();
            if (info.Length >= 4 && info[0] == ')') { int e = info.IndexOfAny(new[] { '!', '_' }, 1); if (e > 1) return "obj:" + info.Substring(1, e - 1); }
            return src.TrimEnd('*');
        }
        static void Keep(Item i)
        {
            int c = i.Line.IndexOf(':'); if (c > 0 && c + 1 < i.Line.Length && i.Line[c + 1] == ':') return;   // messages aren't for the map
            lock (recent)
            {
                recent[i.Layer + "|" + i.Via + "|" + Subject(i.Line) + "|" + (c > 0 && c + 1 < i.Line.Length ? i.Line[c + 1] == '>' || i.Line[c + 1] == 'T' ? "s" : "p" : "")] = i;
                if (recent.Count > 800) foreach (var k in recent.OrderBy(x => x.Value.Ts).Take(100).Select(x => x.Key).ToList()) recent.Remove(k);
            }
        }
        // Every packet a connection hears, from its own Dire Wolf or its TNC.
        public static void OnPacket(string id, string line)
        {
            var c = Conn(id); if (c == null || Busy(id)) return;   // on a Winlink gateway's frequency for now
            line = line.TrimEnd('\r', '\n'); string layer = Layer(c), t = "[0] " + line;
            var it = new Item { Layer = layer, Name = S(c, "name"), Line = line, Ts = Jobs.Now(), Via = "", Conn = id, Call = CallOf(c) };
            Keep(it); Events.Publish(Ev(it));
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { MsgHost.OnRadio("c:" + id, t); } catch (Exception ex) { Log.Write("Messages on " + it.Name + ": " + ex.Message); }
                try { Digi.Run(t, S(c, "aprsDigi"), CallOf(c), id, f => Frame(id, f, "a digipeated packet")); } catch (Exception ex) { Log.Write("Digipeater on " + it.Name + ": " + ex.Message); }
                if (layer == "") { try { Igate.OnRf(t); } catch (Exception ex) { Log.Write("IGate: " + ex.Message); } }   // only ever on the standard frequency
            });
            if (layer == "") { History.Aprs(line, it.Ts); Links.OnRf(t); }
            else Links.ShareLayer(line, layer, it.Name, Subject(line));
        }
        // A station heard by a linked CommsUnit's radio on another frequency: the same map here.
        public static void FromLink(string layer, string name, string line, long ts, string station)
        {
            if (string.IsNullOrEmpty(line) || Mhz(layer) == 0) return; layer = Fmt(Mhz(layer));
            lock (recent) linked[layer] = name ?? "";
            var it = new Item { Layer = layer, Name = name ?? "", Line = line, Ts = ts, Via = string.IsNullOrEmpty(station) ? "?" : station, Conn = "", Call = "" };
            Keep(it); Events.Publish(Ev(it), true);
        }
        public static void Drop() { lock (recent) { foreach (var k in recent.Where(x => x.Value.Via != "").Select(x => x.Key).ToList()) recent.Remove(k); linked.Clear(); } }

        public static Dictionary<string, object> Get()
        {
            double std = StandardHere(); var radios = new List<object>(); var layers = new List<object>(); var have = new HashSet<string>();
            foreach (var c in Connections.List().Where(c => Is(c) && S(c, "id").Length > 0))
            {
                string id = S(c, "id"), l = Layer(c);
                radios.Add(new Dictionary<string, object> { { "id", id }, { "name", S(c, "name") }, { "mhz", S(c, "aprsFreq") }, { "layer", l }, { "call", CallOf(c) }, { "ready", Ready("c:" + id) } });
                if (l != "" && have.Add(l)) layers.Add(new Dictionary<string, object> { { "id", l }, { "name", S(c, "name") }, { "conn", id } });
            }
            List<Item> items;
            lock (recent)
            {
                foreach (var kv in linked) if (have.Add(kv.Key)) layers.Add(new Dictionary<string, object> { { "id", kv.Key }, { "name", kv.Value }, { "conn", "" } });
                items = recent.Values.Where(i => i.Layer == "" || have.Contains(i.Layer)).OrderBy(i => i.Ts).ToList();
            }
            return new Dictionary<string, object> { { "std", std > 0 ? Fmt(std) : "" }, { "radios", radios }, { "layers", layers }, { "recent", items.Select(Ev).ToList() } };
        }
    }
}
