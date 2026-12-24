// CommsUnit. Text consoles: the program console, terminals.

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
    // ---------------------------------------------------------------- Ctrl+C for console programs
    static class Console2
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(uint pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool FreeConsole();
        [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
        [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);
        static readonly object gate = new object();

        public static bool SendCtrlC(int pid)
        {
            lock (gate)
            {
                try
                {
                    FreeConsole();
                    if (!AttachConsole((uint)pid)) return false;
                    SetConsoleCtrlHandler(IntPtr.Zero, true);      // don't stop ourselves
                    bool ok = GenerateConsoleCtrlEvent(0, 0);
                    Thread.Sleep(300);
                    FreeConsole();
                    Thread.Sleep(200);
                    SetConsoleCtrlHandler(IntPtr.Zero, false);
                    return ok;
                }
                catch (Exception ex) { Log.Write("Ctrl+C failed: " + ex.Message); return false; }
            }
        }
    }

    // ---------------------------------------------------------------- Pseudo console for Dire Wolf
    // Dire Wolf never flushes its output. Through a pipe, Windows holds it back in 4 KB chunks, so the
    // level meter, packets and "PTT 0 = 1" (CAT keying) arrive late or only when it exits. Run in a
    // pseudo console (Windows 10 1809 and later), its output is treated as going to a screen and arrives at once.
    class VtLines
    {
        readonly Action<string> emit;
        readonly StringBuilder line = new StringBuilder();
        readonly StringBuilder param = new StringBuilder();
        int state;   // 0 text, 1 after ESC, 2 CSI, 3 OSC, 4 OSC after ESC, 5 skip one char
        public VtLines(Action<string> emit) { this.emit = emit; }

        public void Feed(string chunk)
        {
            foreach (char c in chunk)
            {
                switch (state)
                {
                    case 0:
                        if (c == '\x1b') state = 1;
                        else if (c == '\n') Flush(true);
                        else if (c == '\b') { if (line.Length > 0) line.Length--; }
                        else if (c >= ' ' || c == '\t') line.Append(c);
                        break;
                    case 1:
                        if (c == '[') { state = 2; param.Length = 0; }
                        else if (c == ']') state = 3;
                        else if (c == '(' || c == ')' || c == '#' || c == '%') state = 5;
                        else state = 0;
                        break;
                    case 2:
                        if (c >= '@' && c <= '~') { Csi(c, param.ToString()); state = 0; }
                        else param.Append(c);
                        break;
                    case 3:
                        if (c == '\x07') state = 0; else if (c == '\x1b') state = 4;
                        break;
                    case 4:
                        state = c == '\\' ? 0 : 3;
                        break;
                    case 5:
                        state = 0;
                        break;
                }
            }
        }

        void Csi(char final, string p)
        {
            int n = 1; int.TryParse(p.Split(new[] { ';' })[0].TrimStart('?'), out n); if (n < 1) n = 1;
            if (final == 'C') line.Append(' ', Math.Min(n, 400));          // the console sends runs of spaces as "move right"
            else if ((final == 'H' || final == 'f') && line.Length > 0) Flush(false);   // moved to another row
        }

        public void Flush(bool always)
        {
            string t = line.ToString().TrimEnd(' ');
            line.Length = 0;
            if (always || t.Length > 0) emit(t);
        }
    }

    class Pty
    {
        [StructLayout(LayoutKind.Sequential)] struct COORD { public short X, Y; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO
        {
            public int cb; public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)] struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }
        [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [DllImport("kernel32.dll", SetLastError = true)] static extern int CreatePseudoConsole(COORD size, SafeFileHandle hInput, SafeFileHandle hOutput, uint flags, out IntPtr hPC);
        [DllImport("kernel32.dll")] static extern void ClosePseudoConsole(IntPtr hPC);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr sa, int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr retSize);
        [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code);

        IntPtr hPC, hProcess;
        FileStream input;
        Thread reader;
        public int Pid;
        volatile bool exited;
        public int ExitCode = -1;
        readonly object inGate = new object();

        public static Pty Start(string exe, string args, string dir, Action<string> onLine, Action<int> onExit)
        {
            SafeFileHandle inRead, inWrite, outRead, outWrite;
            if (!CreatePipe(out inRead, out inWrite, IntPtr.Zero, 0)) throw new Win32Exception();
            if (!CreatePipe(out outRead, out outWrite, IntPtr.Zero, 0)) throw new Win32Exception();
            var t = new Pty();
            int hr = CreatePseudoConsole(new COORD { X = 1024, Y = 40 }, inRead, outWrite, 0, out t.hPC);
            if (hr != 0) throw new Exception("CreatePseudoConsole failed (0x" + hr.ToString("X") + ")");

            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            IntPtr list = Marshal.AllocHGlobal(size);
            try
            {
                if (!InitializeProcThreadAttributeList(list, 1, 0, ref size)) throw new Win32Exception();
                if (!UpdateProcThreadAttribute(list, 0, (IntPtr)0x00020016, t.hPC, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception();
                var si = new STARTUPINFOEX();
                si.StartupInfo.cb = Marshal.SizeOf(typeof(STARTUPINFOEX));
                si.lpAttributeList = list;
                PROCESS_INFORMATION pi;
                var cmd = new StringBuilder("\"" + exe + "\" " + args);
                if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x00080000 /* EXTENDED_STARTUPINFO_PRESENT */, IntPtr.Zero, dir, ref si, out pi))
                    throw new Win32Exception();
                CloseHandle(pi.hThread);
                t.hProcess = pi.hProcess; t.Pid = pi.dwProcessId;
            }
            catch { ClosePseudoConsole(t.hPC); inWrite.Dispose(); outRead.Dispose(); throw; }
            finally { DeleteProcThreadAttributeList(list); Marshal.FreeHGlobal(list); inRead.Dispose(); outWrite.Dispose(); }

            t.input = new FileStream(inWrite, FileAccess.Write, 1);
            var vt = new VtLines(onLine);
            t.reader = new Thread(() =>
            {
                var dec = new UTF8Encoding(false).GetDecoder();
                var buf = new byte[4096]; var chars = new char[4096 + 4];
                try
                {
                    using (var fs = new FileStream(outRead, FileAccess.Read, 1))
                        for (int n; (n = fs.Read(buf, 0, buf.Length)) > 0; )
                            vt.Feed(new string(chars, 0, dec.GetChars(buf, 0, n, chars, 0)));
                }
                catch (Exception qx) { Noticed.Note(qx); }
                vt.Flush(false);
            }) { IsBackground = true, Name = "pty reader" };
            t.reader.Start();

            new Thread(() =>
            {
                WaitForSingleObject(t.hProcess, 0xFFFFFFFF);
                uint code; t.ExitCode = GetExitCodeProcess(t.hProcess, out code) ? (int)code : -1;
                t.exited = true;
                Thread.Sleep(200);                 // let the last output arrive
                ClosePseudoConsole(t.hPC);         // ends the output pipe, so the reader finishes
                t.reader.Join(3000);
                try { t.input.Dispose(); } catch (Exception qx) { Noticed.Note(qx); }
                CloseHandle(t.hProcess);
                onExit(t.ExitCode);
            }) { IsBackground = true, Name = "pty wait" }.Start();
            return t;
        }

        public bool HasExited { get { return exited; } }
        public bool WaitForExit(int ms) { var end = DateTime.Now.AddMilliseconds(ms); while (!exited && DateTime.Now < end) Thread.Sleep(50); return exited; }
        public void Write(string text) { lock (inGate) { var b = Encoding.UTF8.GetBytes(text); input.Write(b, 0, b.Length); input.Flush(); } }
        public void CtrlC() { try { Write("\x03"); } catch (Exception qx) { Noticed.Note(qx); } }
        public void Kill() { if (!exited) TerminateProcess(hProcess, 1); }
    }

    // ---------------------------------------------------------------- KISS TNC on a COM port
    // Talks KISS to the TNC, shows what it hears the way Dire Wolf does ("[0] CALL>DEST,PATH:info"), and serves a
    // KISS TCP port so CommsUnit and other programs (APRSIS32, YAAC, Winlink Express...) can send and receive
    // through it, on this computer or, with remote access on, from other computers too. CommsUnit sends the
    // station's position beacon itself, from the beacon settings in Configuration.
    // A plain text terminal on a COM port, for a TNC's own command mode (a TinyTrak4's settings, KISS ON, and so on).
    // If the KISS TNC is running on that port it's stopped first (only one program can hold a port) and started again on Disconnect.
    static class SerialTerm
    {
        static readonly object gate = new object();
        static System.IO.Ports.SerialPort sp; static Stream fakeIo;
        static readonly StringBuilder buf = new StringBuilder(); static long baseOff;   // text received, and how much was dropped from the front
        static bool resumeTnc; static string com = ""; static int baud;
        static volatile bool escRun;
        public static bool Open { get { return sp != null || fakeIo != null; } }
        public static string Connect(string port, int rate)
        {
            lock (gate)
            {
                if (Open) Disconnect();
                com = port; baud = rate > 0 ? rate : 19200; resumeTnc = false;
                if (KissTnc.Current != null && string.Equals(KissTnc.Com, com, StringComparison.OrdinalIgnoreCase)) { resumeTnc = true; Jobs.StopTnc(); Thread.Sleep(700); }
                try
                {
                    if (Devices.Fake && com.StartsWith("tcp:")) { var tc = new TcpClient(); var hp = com.Substring(4).Split(':'); tc.Connect(hp[0], int.Parse(hp[1])); fakeIo = tc.GetStream(); }
                    else
                    {
                        string err = null;
                        foreach (bool lines in new[] { true, false })
                        {
                            var p = new System.IO.Ports.SerialPort(com, baud, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One) { Handshake = System.IO.Ports.Handshake.None, ReadTimeout = 300, WriteTimeout = 2000, DtrEnable = lines, RtsEnable = lines };
                            try { p.Open(); sp = p; break; } catch (Exception ex) { err = ex.Message; try { p.Dispose(); } catch (Exception qx) { Noticed.Note(qx); } }
                        }
                        if (sp == null) { if (resumeTnc) { resumeTnc = false; ThreadPool.QueueUserWorkItem(_ => Jobs.StartTnc()); } return KissTest.PortProblem(com, err); }
                    }
                }
                catch (Exception ex) { if (resumeTnc) { resumeTnc = false; ThreadPool.QueueUserWorkItem(_ => Jobs.StartTnc()); } return ex.Message; }
                Add("\r\n[Connected to " + com + " at " + baud + " baud" + (resumeTnc ? "; the KISS TNC was stopped and starts again when you disconnect" : "") + "]\r\n");
                Log.Write("Serial terminal: opened " + com + " at " + baud);
                var myPort = sp; var myIo = fakeIo;
                new Thread(() => ReadLoop(myPort, myIo)) { IsBackground = true, Name = "serial-term" }.Start();
                return null;
            }
        }
        static void ReadLoop(System.IO.Ports.SerialPort p, Stream io)
        {
            var b = new byte[512];
            while (true)
            {
                int n;
                try { n = p != null ? p.Read(b, 0, b.Length) : io.Read(b, 0, b.Length); if (n <= 0 && io != null) break; }
                catch (TimeoutException) { continue; }
                catch { break; }
                var sb = new StringBuilder();
                for (int i = 0; i < n; i++) { char c = (char)b[i]; if (c == '\r' || c == '\n' || c == '\t' || (c >= 32 && c < 127)) sb.Append(c); else if (c == 0xC0) sb.Append("·"); }
                Add(sb.ToString());
            }
            lock (gate) { if ((p != null && p == sp) || (io != null && io == fakeIo)) { Add("\r\n[" + com + " closed]\r\n"); sp = null; fakeIo = null; Resume(); } }
        }
        static void Add(string t) { lock (buf) { buf.Append(t); if (buf.Length > 200000) { int cut = buf.Length - 150000; buf.Remove(0, cut); baseOff += cut; } } }
        static void Write(byte[] b) { lock (gate) { if (sp != null) sp.Write(b, 0, b.Length); else if (fakeIo != null) fakeIo.Write(b, 0, b.Length); else throw new Exception("Not connected."); } }
        public static void Send(string line) { Write(Encoding.ASCII.GetBytes((line ?? "") + "\r")); Add(""); }
        // TinyTrak4: Esc three times during its start-up prompt opens command mode. Esc is sent every 300 ms for 10 seconds
        // so the prompt is caught while the TT4 is power-cycled.
        public static void EscBurst()
        {
            if (!Open) throw new Exception("Not connected.");
            if (escRun) return; escRun = true;
            Add("\r\n[Sending Esc for 10 seconds: power-cycle the TinyTrak4 now]\r\n");
            new Thread(() => { try { var t0 = DateTime.UtcNow; while ((DateTime.UtcNow - t0).TotalSeconds < 10 && Open) { try { Write(new byte[] { 27 }); } catch { break; } Thread.Sleep(300); } } finally { escRun = false; } }) { IsBackground = true }.Start();
        }
        static void Resume() { if (resumeTnc) { resumeTnc = false; ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(500); try { Jobs.StartTnc(); Log.Write("Serial terminal: started the KISS TNC again"); } catch (Exception qx) { Noticed.Note(qx); } }); } }
        public static void Disconnect()
        {
            lock (gate)
            {
                try { if (sp != null) sp.Close(); } catch (Exception qx) { Noticed.Note(qx); } try { if (fakeIo != null) fakeIo.Close(); } catch (Exception qx) { Noticed.Note(qx); }
                bool was = Open; sp = null; fakeIo = null;
                if (was) { Add("\r\n[Disconnected]\r\n"); Log.Write("Serial terminal: closed " + com); }
                Resume();
            }
        }
        public static Dictionary<string, object> Read(long since)
        {
            string text; long end;
            lock (buf) { end = baseOff + buf.Length; long from = Math.Max(since, baseOff); text = from >= end ? "" : buf.ToString((int)(from - baseOff), (int)(end - from)); }
            return new Dictionary<string, object> { { "open", Open }, { "com", com }, { "baud", baud }, { "resume", resumeTnc }, { "text", text }, { "next", end } };
        }
    }
}
