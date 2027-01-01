// Radio programs that can hold a radio's COM port while CommsUnit wants it, such as WSJT-X. Opening the port is the only
// sure sign that it's taken; the name is a best guess from what's running.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace CommsUnit
{
    static class OtherPrograms
    {
        static readonly string[][] Known = {
            new[] { "wsjtx", "WSJT-X" }, new[] { "jtdx", "JTDX" }, new[] { "js8call", "JS8Call" }, new[] { "fldigi", "fldigi" }, new[] { "flrig", "flrig" }, new[] { "wfview", "wfview" },
            new[] { "N1MMLogger.net", "N1MM Logger+" }, new[] { "HamRadioDeluxe", "Ham Radio Deluxe" }, new[] { "RMS Express", "Winlink Express" }, new[] { "VarAC", "VarAC" }, new[] { "OmniRig", "OmniRig" }, new[] { "CommCat", "CommCat" } };
        static string FakeFile { get { return Path.Combine(Program.AppDataDir, "port-busy.txt"); } }   // for the checks: what has the port
        static List<string[]> Running()
        {
            if (Devices.Fake) { var t = File.Exists(FakeFile) ? File.ReadAllText(FakeFile).Trim() : ""; return Known.Where(k => k[1] == t).ToList(); }
            return Known.Where(k => { try { return Process.GetProcessesByName(k[0]).Length > 0; } catch { return false; } }).ToList();
        }
        // The program's name, when only one that could have the radio is running. Otherwise null.
        public static string Name { get { var l = Running(); return l.Count == 1 ? l[0][1] : null; } }
        // Closes it the way its own X does, never by force. null, or why it's still open.
        public static string Close(string name)
        {
            var k = Running().FirstOrDefault(x => x[1] == name); if (k == null) return null;
            if (Devices.Fake) { if (File.Exists(FakeFile + ".stays")) return name + " didn't close."; File.Delete(FakeFile); return null; }
            string stay = name + " didn't close. It may be asking something, or it was started by another Windows user. Close it yourself: the call starts by itself after that.";
            var ps = Process.GetProcessesByName(k[0]); bool asked = false;
            foreach (var p in ps) try { asked |= p.CloseMainWindow(); } catch (Exception qx) { Noticed.Note(qx); }
            if (!asked) return stay;   // as a Windows service, CommsUnit can't reach a program's window
            for (int i = 0; i < 40; i++) { if (Process.GetProcessesByName(k[0]).Length == 0) { Log.Write(name + " was closed for a radio call"); return null; } Thread.Sleep(250); }
            return stay;
        }
    }
}
