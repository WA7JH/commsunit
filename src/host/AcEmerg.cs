using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CommsUnit
{
    // 3.74.0: aircraft emergencies: what each source says, clearing one that isn't sent any more, and the list of past ones.
    static class AcEmerg
    {
        const int Quiet = 60;   // seconds without a source repeating it
        static readonly object gate = new object();
        static List<Dictionary<string, object>> list; static DateTime savedAt;
        static string FilePath { get { return Path.Combine(Program.AppDataDir, "aircraft-emergencies.json"); } }

        static bool Code(string sq) { return sq == "7500" || sq == "7600" || sq == "7700"; }
        public static bool On(Aircraft a) { return Code(a.Squawk) || !string.IsNullOrEmpty(a.Emerg); }

        // What one source just said. sq: the code, or empty when it said none. em: the ADS-B emergency state, "" for no emergency, null when it said nothing.
        // lead: this source is the one in charge of the aircraft's other fields.
        public static void Report(Aircraft a, string sq, string em, string src, bool lead)
        {
            if (sq == null || !System.Text.RegularExpressions.Regex.IsMatch(sq, "^[0-7]{4}$")) sq = "";
            if (sq == "" && em == null) return;
            if (Code(sq) || !string.IsNullOrEmpty(em))
            {
                if (sq != "") Set(a, sq, em ?? a.Emerg); else Set(a, a.Squawk, em);
                a.EmAt = Mono.Utc; a.EmSrc = src; return;
            }
            // No emergency. The source that reported one can end it at once; another only when that one has been quiet, so two sources don't fight.
            if (On(a) && a.EmSrc != src && (!lead || (Mono.Utc - a.EmAt).TotalSeconds < 10)) return;
            if (!lead && !On(a)) return;
            Set(a, sq != "" ? sq : Code(a.Squawk) ? "" : a.Squawk, "");
        }
        static void Set(Aircraft a, string sq, string em) { if (sq == a.Squawk && em == a.Emerg) return; a.Squawk = sq; a.Emerg = em; a.Dirty = true; }

        // Every 2 seconds, for each aircraft being heard
        public static void Tick(Aircraft a)
        {
            if (On(a) && (Mono.Utc - a.EmAt).TotalSeconds > Quiet) Set(a, Code(a.Squawk) ? "" : a.Squawk, "");
            if (On(a)) Note(a); else End(a, false);
        }
        static List<Dictionary<string, object>> List()
        {
            if (list != null) return list; list = new List<Dictionary<string, object>>();
            try { if (File.Exists(FilePath)) foreach (var x in (System.Collections.IEnumerable)Program.Json.DeserializeObject(File.ReadAllText(FilePath))) { var d = x as Dictionary<string, object>; if (d != null) { d["on"] = false; list.Add(d); } } }
            catch (Exception ex) { Log.Write("Aircraft emergencies: couldn't read the list: " + ex.Message); }
            return list;
        }
        static void Save()
        {
            try { list.RemoveAll(x => !true.Equals(x["on"]) && Jobs.Now() - Convert.ToInt64(x["last"]) > 30 * 86400000L); while (list.Count > 100) list.RemoveAt(0); File.WriteAllText(FilePath, Program.Json.Serialize(list)); savedAt = Mono.Utc; }
            catch (Exception ex) { Log.Write("Aircraft emergencies: couldn't save the list: " + ex.Message); }
        }
        static void Note(Aircraft a)
        {
            lock (gate)
            {
                string code = Code(a.Squawk) ? a.Squawk : "", what = Code(a.Squawk) ? a.Squawk : a.Emerg; var r = a.EmRec; bool fresh = false;
                if (r != null && (string)r["what"] != what) { End(a, false); r = null; }
                if (r == null)
                {
                    // the same one again soon after (CommsUnit restarted, or it was out of range): its line goes on
                    r = List().LastOrDefault(x => (string)x["hex"] == a.Hex && (string)x["what"] == what && Jobs.Now() - Convert.ToInt64(x["last"]) < 600000); fresh = true;
                    if (r == null) { r = new Dictionary<string, object> { { "hex", a.Hex }, { "what", what }, { "sq", code }, { "em", a.Emerg }, { "call", "" }, { "from", Jobs.Now() }, { "lat", null }, { "lon", null }, { "alt", null } }; List().Add(r); }
                    r["on"] = true; r["gone"] = false; a.EmRec = r;
                }
                if (a.Call.Length > 0) r["call"] = a.Call;
                r["last"] = Jobs.Now() - (long)Math.Max(0, (Mono.Utc - a.EmAt).TotalMilliseconds);
                if (!double.IsNaN(a.Lat)) { r["lat"] = Math.Round(a.Lat, 5); r["lon"] = Math.Round(a.Lon, 5); }
                if (a.Alt != int.MinValue) r["alt"] = a.Alt;
                if (fresh || (Mono.Utc - savedAt).TotalSeconds > 30) Save();
                if (fresh) Tell(r);
            }
        }
        public static void End(Aircraft a, bool gone)
        {
            lock (gate) { var r = a.EmRec; if (r == null) return; a.EmRec = null; r["on"] = false; r["gone"] = gone; Save(); Tell(r); }
        }
        static void Tell(Dictionary<string, object> r) { Events.Publish(new Dictionary<string, object> { { "type", "acEmg" }, { "rec", new Dictionary<string, object>(r) } }); }
        public static Dictionary<string, object> Status() { lock (gate) return new Dictionary<string, object> { { "list", List().OrderByDescending(x => Convert.ToInt64(x["from"])).Select(x => (object)new Dictionary<string, object>(x)).ToList() } }; }
        public static void Clear() { lock (gate) { List().RemoveAll(x => !true.Equals(x["on"])); Save(); } }
    }
}
