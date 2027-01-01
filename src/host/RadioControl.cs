// CommsUnit. Radio control: push to talk and tuning by CAT, serial ports, recording level.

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
    static class Serial
    {
        // 3.64.0: closes a port that may be gone. After an unplug .NET can throw here, or later when it tidies up its stream by itself.
        public static void Drop(System.IO.Ports.SerialPort sp)
        {
            if (sp == null) return;
            try { if (sp.IsOpen) GC.SuppressFinalize(sp.BaseStream); } catch (Exception qx) { Noticed.Note(qx); }
            try { sp.Close(); } catch (Exception qx) { Noticed.Note(qx); }
        }
        // Opens a port with DTR and RTS on, as USB radios and TNCs expect. A port that can't set them is opened without.
        public static System.IO.Ports.SerialPort OpenReady(string port, int baud, int writeMs)
        {
            for (bool lines = true; ; lines = false)
            {
                var sp = new System.IO.Ports.SerialPort(port, baud, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One)
                { Handshake = System.IO.Ports.Handshake.None, ReadTimeout = 500, WriteTimeout = writeMs, DtrEnable = lines, RtsEnable = lines };
                try { sp.Open(); return sp; }
                catch (Exception ex) { try { sp.Dispose(); } catch (Exception qx) { Noticed.Note(qx); } if (!lines || ex is UnauthorizedAccessException) throw; }
            }
        }
        // No answer in time. Windows reports a sleeping Bluetooth link or a stalled write as an IOException, not a timeout.
        public static bool Slow(Exception ex) { return ex is TimeoutException || ex is IOException; }
    }

    // ---------------------------------------------------------------- CAT push to talk (Dire Wolf for Windows has no hamlib)
    // The configuration carries a comment line such as
    //   # CommsUnit CAT PTT: protocol=anytone port=COM5 baud=115200 civ=94 channel=0
    // Dire Wolf runs with "-d o", prints "PTT 0 = 1" / "PTT 0 = 0", and we send the radio's own commands.
    class CatPtt
    {
        public string Protocol, Port; public int Baud = 115200, Channel = 0; byte Civ = 0x94;
        public string CivHex { get { return Civ.ToString("X2"); } }
        public void SetCiv(string hex) { int a; if (!string.IsNullOrEmpty(hex) && int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out a)) Civ = (byte)a; }
        System.IO.Ports.SerialPort sp; System.Net.Sockets.TcpClient far; Stream fakeOut; bool again; System.Threading.Timer keepAlive;
        readonly object gate = new object(); bool keyed;
        static readonly System.Text.RegularExpressions.Regex PttLine = new System.Text.RegularExpressions.Regex(@"^\s*PTT\s+(\d+)\s*=\s*([01])\s*$");

        public string Describe
        {
            get { return Protocol == "thd75" ? "Kenwood TH-D74/D75 (FO)" : Protocol == "anytone" ? "AnyTone mic protocol" : Protocol == "icom" ? "Icom CI-V, address " + Civ.ToString("X2") : Protocol == "yaesu" ? "Yaesu TX1;/TX0;" : "Kenwood/Elecraft TX;/RX;"; }
        }

        public static CatPtt ForConfig(string path)
        {
            try
            {
                ConfMeta.Migrate(path);
                var kept = ConfMeta.Value(path, "cat");
                var src = !string.IsNullOrEmpty(kept) ? new[] { "# CommsUnit CAT PTT: " + kept } : File.Exists(path) ? File.ReadAllLines(path) : new string[0];
                foreach (var raw in src)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(raw, @"^#\s*(?:CommsUnit|Dire Wolf Studio) CAT PTT:\s*(.*)$");
                    if (!m.Success) continue;
                    var c = new CatPtt();
                    foreach (System.Text.RegularExpressions.Match kv in System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, @"(\w+)=(\S+)"))
                    {
                        string k = kv.Groups[1].Value.ToLowerInvariant(), v = kv.Groups[2].Value;
                        if (k == "protocol") c.Protocol = v.ToLowerInvariant();
                        else if (k == "port") c.Port = v;
                        else if (k == "baud") int.TryParse(v, out c.Baud);
                        else if (k == "channel") int.TryParse(v, out c.Channel);
                        else if (k == "civ") { int a; if (int.TryParse(v, System.Globalization.NumberStyles.HexNumber, null, out a)) c.Civ = (byte)a; }
                    }
                    if (string.IsNullOrEmpty(c.Port) || string.IsNullOrEmpty(c.Protocol)) return null;
                    if (c.Protocol == "anytone") c.Baud = 115200;
                    return c;
                }
            }
            catch (Exception ex) { Log.Write("CAT PTT config: " + ex.Message); }
            return null;
        }

        public string Open()
        {
            try
            {
                if (Devices.Fake && Port.StartsWith("file:")) { fakeOut = new FileStream(Port.Substring(5), again ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read); again = true; }
                else if (Devices.Fake && Port.StartsWith("tcp:")) { far = new System.Net.Sockets.TcpClient("127.0.0.1", int.Parse(Port.Substring(4))) { NoDelay = true }; }   // a pretend radio, for the checks
                else
                {
                    // 3.46.2: over USB the TH-D74/D75 ignores the PC until DTR and RTS are on (writes fail with "The semaphore
                    // timeout period has expired"). They don't key it. Every other radio keeps them off, since they can key some.
                    if (Protocol == "thd75") { sp = Serial.OpenReady(Port, Baud, 2000); }
                    else
                    {
                        sp = new System.IO.Ports.SerialPort(Port, Baud, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One)
                        { Handshake = System.IO.Ports.Handshake.None, WriteTimeout = 500 };
                        sp.Open();
                        try { sp.RtsEnable = false; sp.DtrEnable = false; } catch (Exception qx) { Noticed.Note(qx); }   // don't key anything by accident
                    }
                }
                if (Protocol == "anytone")   // the radio expects the mic's heartbeat about once a second, while transmitting too (3.47.1: it used to stop then)
                    keepAlive = new System.Threading.Timer(_ => { if (tuning) return; lock (gate) Write(new byte[] { 0x06 }); }, null, 0, 1000);
                Log.Write("CAT PTT open: " + Describe + " on " + Port + " at " + Baud);
                return null;
            }
            catch (Exception ex)
            {
                Log.Write("CAT PTT open failed on " + Port + ": " + ex.Message);
                Close();
                return ex is UnauthorizedAccessException ? DataLinks.PttOwner.InUse : ex.Message;
            }
        }

        public void OnLine(string line)
        {
            var m = PttLine.Match(line);
            if (!m.Success || int.Parse(m.Groups[1].Value) != Channel) return;
            Key(m.Groups[2].Value == "1");
        }

        public void Key(bool on)
        {
            if (Protocol == "thd75") return;   // 3.33: the TH-D74/D75's own TNC keys it; CAT only tunes
            if (on && tuning) { Log.Write("CAT PTT: not keyed, the radio is being tuned"); return; }
            lock (gate)
            {
                keyed = on;
                switch (Protocol)
                {
                    case "anytone": Write(new byte[] { 0x41, (byte)(on ? 1 : 0), 0, 0, 0, 0, 0, 0x06 }); break;
                    case "icom": Write(new byte[] { 0xFE, 0xFE, Civ, 0xE0, 0x1C, 0x00, (byte)(on ? 1 : 0), 0xFD }); break;
                    case "yaesu": Write(Encoding.ASCII.GetBytes(on ? "TX1;" : "TX0;")); break;
                    default: Write(Encoding.ASCII.GetBytes(on ? "TX;" : "RX;")); break;
                }
            }
        }

        // 3.27: tune the radio (Winlink sessions on a gateway's frequency). Icom CI-V (command 05), Kenwood (FA, 11 digits),
        // Yaesu (FA, 9 digits). AnyTone AT-D578: see TuneAnytone.
        public bool CanTune { get { return Protocol == "icom" || Protocol == "kenwood" || Protocol == "yaesu" || Protocol == "anytone" || Protocol == "thd75"; } }
        public string TuneError;   // why the last Tune returned false, in words for the operator
        public bool Tune(double mhz)
        {
            TuneError = null;
            if (!CanTune || mhz <= 0) return false;
            long hz = (long)Math.Round(mhz * 1e6);
            if (Protocol == "anytone") return TuneAnytone(hz);
            if (Protocol == "thd75") return TuneThd75(hz);
            lock (gate)
            {
                if (Protocol == "icom")
                {
                    var d = hz.ToString("D10"); var b = new byte[5];
                    for (int i = 0; i < 5; i++) { int hi = d[8 - 2 * i] - '0', lo = d[9 - 2 * i] - '0'; b[i] = (byte)(hi << 4 | lo); }
                    Write(new byte[] { 0xFE, 0xFE, Civ, 0xE0, 0x05, b[0], b[1], b[2], b[3], b[4], 0xFD });
                    // 3.34: a repeater shift left on would put the transmitter off the gateway's frequency. Icom radios
                    // report it (command 0F: 10 simplex, 11 DUP-, 12 DUP+), so check and stop before anything is sent.
                    var dup = IcomDuplex();
                    if (dup == 0x11 || dup == 0x12)
                    {
                        TuneError = "the radio has a repeater shift on (" + (dup == 0x11 ? "DUP-" : "DUP+") + "), so it would transmit off the gateway's frequency. Set it to simplex and try again.";
                        Log.Write("CAT: tuned, but the radio's shift is " + (dup == 0x11 ? "DUP-" : "DUP+") + "; stopped before transmitting");
                        return false;
                    }
                }
                else if (Protocol == "kenwood") Write(Encoding.ASCII.GetBytes("FA" + hz.ToString("D11") + ";"));
                else Write(Encoding.ASCII.GetBytes("FA" + hz.ToString("D9") + ";"));
            }
            Log.Write("CAT: tuned to " + mhz.ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz (" + Describe + ")");
            return true;
        }

        // 3.46.3: an Icom's operating mode, the way WSJT-X handles it: noted before a session or a test, set to USB-D or
        // FM-D, and put back afterwards. Command 26 (IC-7300, 705, 7610, 9700 and later) sends mode, data and filter together;
        // older radios use 06 and 1A 06.
        public class RigMode { public double Mhz; public byte Mode, Data, Filt; public bool Cmd26; public string Name { get { return ModeName(Mode, Data); } } }
        static string ModeName(byte m, byte d) { string n = m == 0 ? "LSB" : m == 1 ? "USB" : m == 2 ? "AM" : m == 3 ? "CW" : m == 4 ? "RTTY" : m == 5 ? "FM" : m == 7 ? "CW-R" : m == 8 ? "RTTY-R" : "mode " + m.ToString("X2"); return n + (d > 0 ? "-D" : ""); }
        public bool CanMode { get { return Protocol == "icom" && Up; } }
        public bool Keyed { get { return keyed; } }
        // The radio's port, read and emptied the same way whether it's a COM port or the checks' pretend radio
        bool Up { get { return far != null || (sp != null && sp.IsOpen); } }
        int Waiting() { return far != null ? far.Available : sp.BytesToRead; }
        int Take(byte[] b) { return far != null ? far.GetStream().Read(b, 0, b.Length) : sp.Read(b, 0, b.Length); }
        void Empty() { try { if (far != null) { while (far.Available > 0) far.GetStream().Read(new byte[256], 0, 256); } else sp.DiscardInBuffer(); } catch (Exception qx) { Noticed.Note(qx); } }
        // 3.93.0: antenna tuning. The tuner (0 off, 1 on, 2 tuning, -1 doesn't say), the transmit power (0 to 255, -1 only reads it),
        // and the SWR while transmitting, by itself so it takes as little of the radio's time as possible.
        public int Tuner() { var a = Civ1(600, 0x1C, 0x01); return a != null && a.Length >= 3 && a[0] == 0x1C && a[1] == 0x01 && a[2] <= 2 ? a[2] : -1; }
        public bool TunerSet(int v) { var a = Civ1(800, 0x1C, 0x01, (byte)v); return a != null && a[0] == 0xFB; }
        public int Power(int set)
        {
            if (set >= 0) { set = Math.Min(255, set); var s = Civ1(800, 0x14, 0x0A, (byte)(set / 100), (byte)(set / 10 % 10 << 4 | set % 10)); return s != null && s[0] == 0xFB ? set : -1; }
            var a = Civ1(600, 0x14, 0x0A); return a != null && a.Length >= 4 && a[0] == 0x14 && a[1] == 0x0A ? Level(a) : -1;
        }
        static int Level(byte[] a) { return (a[2] >> 4) * 1000 + (a[2] & 15) * 100 + (a[3] >> 4) * 10 + (a[3] & 15); }
        public double Swr()
        {
            var p = Civ1(120, 0x15, 0x11); if (p == null || p.Length < 4 || p[0] != 0x15 || p[1] != 0x11 || Level(p) == 0) return -1;   // no power out, so no SWR to read
            var a = Civ1(120, 0x15, 0x12); return a == null || a.Length < 4 || a[0] != 0x15 || a[1] != 0x12 ? -1 : SwrOf(Level(a));
        }
        static double SwrOf(int v) { if (v > 120) return 3 + (v - 120) / 40.0; double[] x = { 0, 48, 80, 120 }, y = { 1, 1.5, 2, 3 }; for (int i = 1; i < 4; i++) if (v <= x[i]) return y[i - 1] + (v - x[i - 1]) * (y[i] - y[i - 1]) / (x[i] - x[i - 1]); return 3; }
        // Sends a CI-V command and returns the radio's answer (from the command byte on), { FB } or { FA }, or null.
        byte[] Civ1(int ms, params byte[] cmd)
        {
            lock (gate)
            {
                if (!Up) return null;
                Empty();
                Write(new byte[] { 0xFE, 0xFE, Civ, 0xE0 }.Concat(cmd).Concat(new byte[] { 0xFD }).ToArray());
                var buf = new List<byte>(); var until = Stopwatch.StartNew();
                while (until.ElapsedMilliseconds < ms)
                {
                    try { int n = Waiting(); if (n > 0) { var t = new byte[n]; n = Take(t); buf.AddRange(t.Take(n)); } } catch { return null; }
                    for (int i = 0; i + 5 < buf.Count; i++)
                    {
                        if (buf[i] != 0xFE || buf[i + 1] != 0xFE || buf[i + 2] != 0xE0 || buf[i + 3] != Civ) continue;   // our own echo, or meant for others
                        int e = buf.IndexOf(0xFD, i + 4); if (e < 0) break;
                        if (e > i + 4 && (buf[i + 4] == cmd[0] || buf[i + 4] == 0xFB || buf[i + 4] == 0xFA)) return buf.Skip(i + 4).Take(e - i - 4).ToArray();
                    }
                    Thread.Sleep(10);
                }
                return null;
            }
        }
        public RigMode ReadMode()
        {
            if (!CanMode) return null;
            for (int t = 0; t < 2; t++)
            {
                var a = Civ1(600, 0x26, 0x00);
                if (a != null && a.Length >= 5 && a[0] == 0x26) return new RigMode { Mode = a[2], Data = a[3], Filt = a[4], Cmd26 = true };
                if (a == null) continue;
                var m = Civ1(600, 0x04); var d = Civ1(600, 0x1A, 0x06);
                if (m != null && m.Length >= 2 && m[0] == 0x04) return new RigMode { Mode = m[1], Filt = m.Length > 2 ? m[2] : (byte)1, Data = d != null && d.Length >= 3 && d[0] == 0x1A ? d[2] : (byte)0 };
            }
            return null;
        }
        bool SetMode(RigMode w)
        {
            byte[] a;
            if (w.Cmd26) a = Civ1(800, 0x26, 0x00, w.Mode, w.Data, w.Filt);
            else { a = Civ1(800, 0x06, w.Mode, w.Filt); if (a != null && a[0] == 0xFB) a = Civ1(800, 0x1A, 0x06, w.Data, w.Data > 0 ? w.Filt : (byte)0); }
            return a != null && a[0] == 0xFB;
        }
        // Puts the radio in its data mode and reads it back. Returns null when it's there (or the radio can't be asked: then
        // the mode is left as it was set by hand), or why not.
        public string DataMode(bool fm, RigMode was, bool lsb = false)
        {
            if (!CanMode || was == null) return null;
            var w = new RigMode { Mode = (byte)(fm ? 5 : lsb ? 0 : 1), Data = 1, Filt = 1, Cmd26 = was.Cmd26 };
            if (was.Mode == w.Mode && was.Data > 0) return null;   // already there: keep the operator's filter
            SetMode(w); Thread.Sleep(60); var now = ReadMode();
            if (now == null || now.Mode != w.Mode || now.Data == 0) return "the radio didn't go to " + w.Name + (now == null ? "." : "; it's in " + now.Name + ".");
            Log.Write("CAT: radio set to " + w.Name + " (was " + was.Name + ")"); return null;
        }
        public string Restore(RigMode was)
        {
            if (!CanMode || was == null) return null;
            for (int t = 0; t < 2; t++)
            {
                var now = ReadMode(); if (now != null && now.Mode == was.Mode && now.Data == was.Data && now.Filt == was.Filt) return null;
                SetMode(was); Thread.Sleep(60);
            }
            var end = ReadMode(); if (end != null && end.Mode == was.Mode && end.Data == was.Data) { Log.Write("CAT: radio back in " + was.Name); return null; }
            return "the radio didn't go back to " + was.Name + ".";
        }
        // Power (0 to 100 %), SWR and ALC (0 to 100 % of its range) while an Icom transmits, or null.
        public Dictionary<string, object> Meters()
        {
            if (!CanMode) return null;
            Func<byte, int> M = s => { var a = Civ1(250, 0x15, s); return a != null && a.Length >= 4 && a[0] == 0x15 ? (a[2] >> 4) * 1000 + (a[2] & 15) * 100 + (a[3] >> 4) * 10 + (a[3] & 15) : -1; };
            int po = M(0x11), sw = M(0x12), alc = M(0x13); if (po < 0 && sw < 0 && alc < 0) return null;
            Func<double, double[], double[], double> I = (v, x, y) => { for (int i = 1; i < x.Length; i++) if (v <= x[i]) return y[i - 1] + (v - x[i - 1]) * (y[i] - y[i - 1]) / (x[i] - x[i - 1]); return y[y.Length - 1]; };
            return new Dictionary<string, object> { { "power", po < 0 ? null : (object)(int)Math.Round(I(po, new double[] { 0, 143, 213 }, new double[] { 0, 50, 100 })) },
                { "swr", sw < 0 ? null : (object)Math.Round(SwrOf(sw), 1) },
                { "alc", alc < 0 ? null : (object)(int)Math.Round(Math.Min(120, alc) / 1.2) } };
        }

        // Reads an Icom radio's duplex setting over CI-V. -1 when it can't tell (no answer, or a test port).
        int IcomDuplex()
        {
            if (!Up) return -1;
            try
            {
                Empty();
                Write(new byte[] { 0xFE, 0xFE, Civ, 0xE0, 0x0F, 0xFD });
                var buf = new List<byte>(); var until = Mono.Utc.AddMilliseconds(600);
                while (Mono.Utc < until)
                {
                    int n = 0; try { n = Waiting(); } catch (Exception qx) { Noticed.Note(qx); }
                    if (n > 0) { var tmp = new byte[n]; int got = Take(tmp); for (int i = 0; i < got; i++) buf.Add(tmp[i]); }
                    for (int i = 0; i + 6 < buf.Count + 1 && i + 6 <= buf.Count; i++)
                        if (buf[i] == 0xFE && buf[i + 1] == 0xFE && buf[i + 2] == 0xE0 && buf[i + 3] == Civ && buf[i + 4] == 0x0F && i + 6 < buf.Count && buf[i + 6] == 0xFD) return buf[i + 5];
                    Thread.Sleep(30);
                }
            }
            catch (Exception qx) { Noticed.Note(qx); }
            return -1;
        }

        // 3.33: Kenwood TH-D74/D75. KISS runs on one interface (menu 983: USB or Bluetooth) and CAT on the other. FO reads
        // band A's whole VFO setting; CommsUnit writes it back with only the frequency changed, then reads it again to check.
        // Band A must be in VFO mode. Commands end with a carriage return. Not yet tested on a real radio.
        bool TuneThd75(long hz)
        {
            lock (gate)
            {
                try
                {
                    if (fakeOut != null) { Write(Encoding.ASCII.GetBytes("FO 0\r")); Write(Encoding.ASCII.GetBytes("FO 0," + hz.ToString("D10") + ",...\r")); Log.Write("CAT: TH-D75 tuned to " + hz + " Hz (test)"); return true; }
                    if (sp == null) { TuneError = "the CAT port isn't open."; return false; }
                    sp.ReadTimeout = 2000; sp.NewLine = "\r";
                    // 3.33.1: over Bluetooth the D75 misses the first command after a quiet spell (Windows brings the
                    // link up on the first bytes), so wake it with ID first and try each command up to three times.
                    Func<string, string> ask1 = cmd => { try { sp.DiscardInBuffer(); } catch (Exception qx) { Noticed.Note(qx); } sp.Write(cmd + "\r"); return sp.ReadLine().Trim(); };
                    try { ask1("ID"); } catch (Exception ex) { if (!Serial.Slow(ex)) throw; Thread.Sleep(300); }
                    Func<string, string> ask = cmd => { for (int t = 1; ; t++) { try { return ask1(cmd); } catch (Exception ex) { if (t >= 3 || !Serial.Slow(ex)) throw; Log.Write("CAT: TH-D74/D75 didn't answer " + cmd.Split(' ')[0] + ", trying again"); Thread.Sleep(400); } } };
                    var cur = ask("FO 0");
                    if (!cur.StartsWith("FO 0,")) { TuneError = cur == "N" ? "the radio refused: put band A in VFO mode." : "the radio didn't answer FO (got \"" + cur + "\")."; return false; }
                    var f = cur.Substring(3).Split(',');
                    if (f.Length < 3) { TuneError = "the radio's FO answer was too short."; return false; }
                    f[1] = hz.ToString("D10");
                    var back = ask("FO " + string.Join(",", f));
                    if (back == "N" || back == "?") { TuneError = "the radio refused the frequency: put band A in VFO mode."; return false; }
                    var chk = ask("FO 0"); var g = chk.StartsWith("FO 0,") ? chk.Substring(3).Split(',') : null;
                    if (g == null || g.Length < 2 || g[1] != f[1]) { TuneError = "the radio didn't take the new frequency."; return false; }
                    Log.Write("CAT: TH-D74/D75 tuned to " + (hz / 1e6).ToString("0.000###", System.Globalization.CultureInfo.InvariantCulture) + " MHz");
                    return true;
                }
                catch (Exception ex) { TuneError = ex is TimeoutException ? "the radio didn't answer on " + Port + "." : ex.Message; return false; }
            }
        }

        // AnyTone AT-D578: the hand-mic protocol has no frequency command, so for a tune CommsUnit acts as AnyTone's BT-01
        // Bluetooth mic for about three seconds (the front panel locks), then goes back to the hand-mic protocol used for push to
        // talk. Frames are "+ADATA:00,nnn\r\n" + nnn bytes + "\r\n". Side A only. The radio acknowledges a frequency it doesn't
        // use (side A in channel mode), so only the frequency it reports afterwards counts. See docs/ANYTONE-D578-CAT.md.
        volatile bool tuning; readonly List<byte> rx = new List<byte>();
        bool TuneAnytone(long hz)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture; string want = (hz / 1e6).ToString("0.000###", ci);
            if (hz % 10 != 0) { TuneError = "The AnyTone tunes in 10 Hz steps."; return false; }
            lock (gate)
            {
                if (keyed) { TuneError = "The radio is transmitting."; return false; }
                if (sp == null || !sp.IsOpen) { TuneError = "The radio's COM port isn't open."; return false; }
                tuning = true;
                try
                {
                    rx.Clear(); try { sp.DiscardInBuffer(); } catch (Exception qx) { Noticed.Note(qx); }
                    for (int i = 0; i < 3; i++) { Adata(0x61); Thread.Sleep(500); }
                    var hello = new byte[] { 0x01 }.Concat(Encoding.ASCII.GetBytes("D578UV COM MODE")).ToArray();
                    bool up = false; for (int i = 0; i < 3 && !up; i++) { Adata(hello); up = AdataReply(1000, 0x03, 0x01) != null; }
                    if (!up) { TuneError = "The AnyTone didn't answer. Check that Hand Type is Uart-Det and the Digirig is set for logic levels."; return false; }
                    var ch = AnytoneSideA();
                    if (ch != null && AnytoneHz(ch) != hz)
                    {
                        Adata(0x5A, 0x02, 0, 0, 0); AdataReply(500);
                        var d = (hz / 10).ToString("D8"); var f = new byte[23]; f[0] = 0x2F; f[1] = 0x03;
                        for (int i = 0; i < 4; i++) f[3 + i] = (byte)((d[2 * i] - '0') << 4 | (d[2 * i + 1] - '0'));
                        f[7] = 0x15; f[8] = 0x50; f[20] = 0xCF; f[21] = 0x09;
                        Adata(f); AdataReply(500); Thread.Sleep(200);
                        ch = AnytoneSideA();
                    }
                    if (ch == null) { TuneError = "The AnyTone didn't report its frequency."; return false; }
                    if (AnytoneHz(ch) != hz) { TuneError = "The AnyTone stayed on " + (AnytoneHz(ch) / 1e6).ToString("0.000###", ci) + " MHz instead of " + want + ". Put side A in VFO mode."; return false; }
                    if ((ch[8] & 0x03) != 0) { TuneError = "The AnyTone's side A is set to digital. Set it to analog FM."; return false; }
                    if ((ch[8] & 0xC0) != 0) { TuneError = "The AnyTone's side A has a repeater shift, so it would transmit off frequency. Set it to simplex."; return false; }
                }
                finally
                {
                    Adata(); Thread.Sleep(300);   // leave COM mode: unlocks the front panel
                    Write(new byte[] { 0x06 }); tuning = false;
                }
            }
            Log.Write("CAT: tuned to " + want + " MHz, confirmed by the radio (" + Describe + ")");
            return true;
        }
        void Adata(params byte[] payload)
        {
            Write(Encoding.ASCII.GetBytes("+ADATA:00," + payload.Length.ToString("D3") + "\r\n").Concat(payload).Concat(new byte[] { 13, 10 }).ToArray());
        }
        // the next reply that starts with these bytes, or null when none comes in time
        byte[] AdataReply(int ms, params byte[] start)
        {
            var until = Stopwatch.StartNew(); var head = Encoding.ASCII.GetBytes("+ADATA:00,");
            while (true)
            {
                int at = 0;
                while (at + 15 <= rx.Count)
                {
                    int n;
                    if (!head.SequenceEqual(rx.Skip(at).Take(10)) || !int.TryParse(Encoding.ASCII.GetString(rx.Skip(at + 10).Take(3).ToArray()), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n)) { at++; continue; }
                    if (at + 17 + n > rx.Count) break;   // the rest is still on its way
                    var p = rx.Skip(at + 15).Take(n).ToArray(); at += 17 + n;
                    if (p.Length >= start.Length && p.Take(start.Length).SequenceEqual(start)) { rx.RemoveRange(0, at); return p; }
                }
                rx.RemoveRange(0, at);
                if (until.ElapsedMilliseconds > ms) return null;
                try { int c = sp.BytesToRead; if (c > 0) { var b = new byte[c]; c = sp.Read(b, 0, c); rx.AddRange(b.Take(c)); continue; } } catch { return null; }
                Thread.Sleep(10);
            }
        }
        // side A's channel record: frequency (4 bytes BCD, 10 Hz units), offset (4), then mode, power, width and shift bits
        byte[] AnytoneSideA()
        {
            for (int i = 0; i < 3; i++)
            {
                Adata(0x04, 0x2C, 0x07, 0, 0, 0); var r = AdataReply(1000, 0x04, 0x2C);
                if (r != null && r.Length >= 12) { var c = r.Skip(2).ToArray(); if (AnytoneHz(c) > 0) return c; }
            }
            return null;
        }
        static long AnytoneHz(byte[] c)
        {
            long v = 0; for (int i = 0; i < 4; i++) { int hi = c[i] >> 4, lo = c[i] & 15; if (hi > 9 || lo > 9) return 0; v = v * 100 + hi * 10 + lo; }
            return v * 10;
        }

        // 3.39: the radio's frequency in MHz, for the quick test when a connection is set up. 0 when it can't tell (TuneError says why).
        public double ReadFreq()
        {
            TuneError = null;
            if (fakeOut != null) return 145.05;
            if (!Up) { TuneError = "the port isn't open."; return 0; }
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            try
            {
                if (Protocol == "thd75")
                {
                    lock (gate)
                    {
                        sp.ReadTimeout = 2000; sp.NewLine = "\r";
                        Func<string, string> ask1 = cmd => { try { sp.DiscardInBuffer(); } catch (Exception qx) { Noticed.Note(qx); } sp.Write(cmd + "\r"); return sp.ReadLine().Trim(); };
                        try { ask1("ID"); } catch (Exception ex) { if (!Serial.Slow(ex)) throw; Thread.Sleep(300); }
                        string cur = null; for (int t = 1; t <= 3 && cur == null; t++) { try { cur = ask1("FO 0"); } catch (Exception ex) { if (!Serial.Slow(ex) || (t >= 3 && !(ex is TimeoutException))) throw; Thread.Sleep(400); } }
                        if (cur == null) { TuneError = "the radio didn't answer."; return 0; }
                        if (!cur.StartsWith("FO 0,")) { TuneError = cur == "N" ? "the radio refused: put band A in VFO mode." : "the radio answered \"" + cur + "\"."; return 0; }
                        long hz; var f = cur.Substring(3).Split(','); return f.Length > 1 && long.TryParse(f[1], out hz) ? hz / 1e6 : 0;
                    }
                }
                if (Protocol == "anytone")
                {
                    lock (gate)
                    {
                        tuning = true;
                        try
                        {
                            rx.Clear(); try { sp.DiscardInBuffer(); } catch (Exception qx) { Noticed.Note(qx); }
                            for (int i = 0; i < 3; i++) { Adata(0x61); Thread.Sleep(500); }
                            var hello = new byte[] { 0x01 }.Concat(Encoding.ASCII.GetBytes("D578UV COM MODE")).ToArray();
                            bool up = false; for (int i = 0; i < 3 && !up; i++) { Adata(hello); up = AdataReply(1000, 0x03, 0x01) != null; }
                            if (!up) { TuneError = "the AnyTone didn't answer. Check that Hand Type is Uart-Det and the Digirig is set for logic levels."; return 0; }
                            var ch = AnytoneSideA(); if (ch == null) { TuneError = "the AnyTone didn't report its frequency."; return 0; }
                            return AnytoneHz(ch) / 1e6;
                        }
                        finally { Adata(); Thread.Sleep(300); Write(new byte[] { 0x06 }); tuning = false; }
                    }
                }
                lock (gate)
                {
                    Empty();
                    if (Protocol == "icom")
                    {
                        Write(new byte[] { 0xFE, 0xFE, Civ, 0xE0, 0x03, 0xFD });
                        var buf = new List<byte>(); var until = Mono.Utc.AddMilliseconds(1000);
                        while (Mono.Utc < until)
                        {
                            int n = Waiting(); if (n > 0) { var tmp = new byte[n]; int got = Take(tmp); buf.AddRange(tmp.Take(got)); }
                            for (int i = 0; i + 10 < buf.Count; i++)
                                if (buf[i] == 0xFE && buf[i + 1] == 0xFE && buf[i + 2] == 0xE0 && buf[i + 4] == 0x03 && buf[i + 10] == 0xFD)
                                {
                                    long v = 0; for (int j = 4; j >= 0; j--) { int b = buf[i + 5 + j]; v = v * 100 + (b >> 4) * 10 + (b & 15); }
                                    if (buf[i + 3] != Civ) TuneError = "answered from CI-V address " + buf[i + 3].ToString("X2") + ", not " + Civ.ToString("X2") + ".";
                                    return v / 1e6;
                                }
                            Thread.Sleep(30);
                        }
                        TuneError = "no answer from CI-V address " + Civ.ToString("X2") + " at " + Baud + " baud."; return 0;
                    }
                    Write(Encoding.ASCII.GetBytes("FA;"));
                    var sb = new StringBuilder(); var end = Mono.Utc.AddMilliseconds(1000);
                    while (Mono.Utc < end)
                    {
                        int n = sp.BytesToRead; if (n > 0) { var tmp = new byte[n]; int got = sp.Read(tmp, 0, n); sb.Append(Encoding.ASCII.GetString(tmp, 0, got)); }
                        var m = System.Text.RegularExpressions.Regex.Match(sb.ToString(), @"FA(\d{8,11});");
                        if (m.Success) return long.Parse(m.Groups[1].Value, ci) / 1e6;
                        Thread.Sleep(30);
                    }
                    TuneError = "no answer to FA; at " + Baud + " baud."; return 0;
                }
            }
            catch (Exception ex) { TuneError = ex.Message; return 0; }
        }

        // 3.84.0: where an Icom says it can transmit, in MHz, read without transmitting (1E 00: how many ranges, 1E 01: each one's
        // edges). null when it doesn't say.
        public List<double[]> TxRanges()
        {
            if (Devices.Fake && far == null) { var t = Settings.Get("testTxRanges"); return string.IsNullOrEmpty(t) ? null : t.Split(',').Select(x => x.Split('-').Select(y => double.Parse(y, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList(); }
            if (Protocol != "icom" || !Up) return null;
            lock (gate)
                try
                {
                    var n = IcomAsk(3, 0x1E, 0x00); if (n == null || n.Length < 3) return null; int count = (n[2] >> 4) * 10 + (n[2] & 15); var l = new List<double[]>();
                    for (int i = 1; i <= count && i <= 40; i++) { var e = IcomAsk(14, 0x1E, 0x01, (byte)(i / 10 << 4 | i % 10)); if (e == null || e.Length < 14) return null; l.Add(new[] { Bcd(e, 3), Bcd(e, 9) }); }
                    return l.Count > 0 && l.All(x => x[1] > x[0]) ? l : null;
                }
                catch (Exception ex) { Log.Write("CAT: the radio's transmit ranges couldn't be read: " + ex.Message); return null; }
        }
        static double Bcd(byte[] b, int at) { double v = 0, m = 1; for (int i = 0; i < 5; i++, m *= 100) v += ((b[at + i] >> 4) * 10 + (b[at + i] & 15)) * m; return v / 1e6; }
        // One question and its answer: the command byte and what follows it, without the addresses
        byte[] IcomAsk(int least, params byte[] q)
        {
            Empty();
            Write(new byte[] { 0xFE, 0xFE, Civ, 0xE0 }.Concat(q).Concat(new byte[] { 0xFD }).ToArray()); var buf = new List<byte>(); var until = Mono.Utc.AddMilliseconds(1000);
            while (Mono.Utc < until)
            {
                int n = Waiting(); if (n > 0) { var tmp = new byte[n]; int got = Take(tmp); buf.AddRange(tmp.Take(got)); }
                for (int i = 0; i + 5 < buf.Count; i++)
                    if (buf[i] == 0xFE && buf[i + 1] == 0xFE && buf[i + 2] == 0xE0 && buf[i + 3] == Civ) { int end = buf.IndexOf(0xFD, i + 4); if (end < 0) break; if (buf[i + 4] == 0xFA) return null; if (buf[i + 4] == q[0]) { var r = buf.GetRange(i + 4, end - i - 4).ToArray(); return r.Length >= least ? r : null; } }
                Thread.Sleep(30);
            }
            return null;
        }

        void Write(byte[] b)
        {
            try
            {
                if (fakeOut != null) { fakeOut.Write(b, 0, b.Length); fakeOut.Flush(); }
                else if (far != null) far.GetStream().Write(b, 0, b.Length);
                else if (sp != null && sp.IsOpen) sp.Write(b, 0, b.Length);
            }
            catch (Exception ex) { Log.Write("CAT PTT write failed: " + ex.Message); }
        }

        public void Close()
        {
            try { if (keepAlive != null) keepAlive.Dispose(); } catch (Exception qx) { Noticed.Note(qx); }
            keepAlive = null;
            lock (gate)
            {
                if (sp != null || fakeOut != null || far != null) { Key(false); Thread.Sleep(50); }   // always leave the radio unkeyed
                try { if (sp != null) sp.Close(); } catch (Exception qx) { Noticed.Note(qx); }
                try { if (fakeOut != null) fakeOut.Close(); } catch (Exception qx) { Noticed.Note(qx); }
                try { if (far != null) far.Close(); } catch (Exception qx) { Noticed.Note(qx); }
                sp = null; fakeOut = null; far = null;
            }
        }
    }

    // ---------------------------------------------------------------- Windows recording level of a sound device
    static class RecLevel
    {
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr p);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr p);
            [PreserveSig] int GetChannelCount(out uint n);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float v, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float v);
            [PreserveSig] int SetMute(bool mute, ref Guid ctx);
            [PreserveSig] int GetMute(out bool mute);
            [PreserveSig] int GetVolumeStepInfo(out uint step, out uint count);
            [PreserveSig] int VolumeStepUp(ref Guid ctx);
            [PreserveSig] int VolumeStepDown(ref Guid ctx);
            [PreserveSig] int QueryHardwareSupport(out uint mask);
            [PreserveSig] int GetVolumeRange(out float min, out float max, out float inc);
        }
        static readonly Dictionary<string, double> fakeDb = new Dictionary<string, double>(); static int fakeOut = 40;
        // 3.46.3: the Windows playback level of a sound card, 0 to 100: what every program transmitting on it goes through.
        // percent below 0 just reads it.
        public static int Out(string name, int percent)
        {
            if (Devices.Fake) { if (percent >= 0) fakeOut = Math.Min(100, percent); return fakeOut; }
            IAudioEndpointVolume vol = null; string full;
            Devices.WithCaptureDevice(name, (dev, fn) =>
            {
                var iid = typeof(IAudioEndpointVolume).GUID; IntPtr p;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out p) == 0) { vol = (IAudioEndpointVolume)Marshal.GetObjectForIUnknown(p); Marshal.Release(p); }
            }, out full, 0);
            if (vol == null) return -1;
            try
            {
                Guid ctx = Guid.Empty; float v;
                if (percent >= 0) { vol.SetMasterVolumeLevelScalar(Math.Min(100, percent) / 100f, ref ctx); bool m; if (percent > 0 && vol.GetMute(out m) == 0 && m) vol.SetMute(false, ref ctx); }
                return vol.GetMasterVolumeLevelScalar(out v) == 0 ? (int)Math.Round(v * 100) : -1;
            }
            finally { Marshal.ReleaseComObject(vol); }
        }

        // name: the (possibly shortened) device name Dire Wolf shows; matched against the full Windows names.
        // delta: change in dB (0 to just read). Returns the level before and after.
        public static Dictionary<string, object> Change(string name, double delta)
        {
            if (Devices.Fake)
            {
                double before; if (!fakeDb.TryGetValue(name, out before)) before = 6; double after = fakeDb[name] = Math.Max(-10, Math.Min(30, before + delta));
                return Result("Microphone (" + name + ")", before, after, -10, 30, (float)((after + 10) / 40));
            }
            IAudioEndpointVolume vol = null; string full;
            Devices.WithCaptureDevice(name, (dev, fn) =>
            {
                var iid = typeof(IAudioEndpointVolume).GUID; IntPtr p;
                if (dev.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out p) == 0) { vol = (IAudioEndpointVolume)Marshal.GetObjectForIUnknown(p); Marshal.Release(p); }
            }, out full);
            if (vol == null) throw new Exception("Couldn't find the recording device \"" + name + "\" in Windows.");
            try
            {
                float db, min, max, inc, sc; Guid ctx = Guid.Empty;
                vol.GetMasterVolumeLevel(out db); vol.GetVolumeRange(out min, out max, out inc);
                double before = db;
                if (delta != 0)
                {
                    float target = (float)Math.Max(min, Math.Min(max, db + delta));
                    int hr = vol.SetMasterVolumeLevel(target, ref ctx);
                    if (hr != 0) throw new Exception("Windows didn't accept the new recording level (0x" + hr.ToString("X") + ").");
                    vol.GetMasterVolumeLevel(out db);
                    Log.Write(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Recording level of {0}: {1:0.0} dB -> {2:0.0} dB", full, before, db));
                }
                vol.GetMasterVolumeLevelScalar(out sc);
                return Result(full, before, db, min, max, sc);
            }
            finally { Marshal.ReleaseComObject(vol); }
        }
        static Dictionary<string, object> Result(string name, double before, double db, double min, double max, float scalar)
        {
            return new Dictionary<string, object> { { "name", name }, { "before", Math.Round(before, 1) }, { "db", Math.Round(db, 1) }, { "min", Math.Round(min, 1) }, { "max", Math.Round(max, 1) }, { "percent", (int)Math.Round(scalar * 100) } };
        }
    }
}
