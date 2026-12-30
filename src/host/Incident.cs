using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CommsUnit
{
    // 3.78.0: Personal use (called Home in 3.78.0, and "home" in the setting) or Incident (settings "mode", "modeAlways", "incident"). Personal use is one person's own station. Incident adds the
    // incident's name and operational period, and asks who's at the keyboard. Linked stations see an incident and may join it;
    // the ones that joined follow its operational period.
    static class Incident
    {
        static readonly object gate = new object(); static Dictionary<string, object> cur; static bool read;
        static string S(Dictionary<string, object> b, string k) { object v; return b != null && b.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).Trim() : ""; }
        public static bool On { get { return Settings.Get("mode") == "incident"; } }
        static Dictionary<string, object> Cur { get { lock (gate) { if (!read) { read = true; try { cur = Program.Json.DeserializeObject(Settings.Get("incident") ?? "null") as Dictionary<string, object>; } catch (Exception qx) { Noticed.Note(qx); } if (Settings.Get("modeAlways") == "true" && !On) Settings.Set("mode", "incident"); } return cur; } } }
        public static Dictionary<string, object> Get() { var c = Cur; return new Dictionary<string, object> { { "mode", On ? "incident" : "home" }, { "always", Settings.Get("modeAlways") == "true" }, { "inc", On ? c : null } }; }
        public static Dictionary<string, object> ForLinks() { var c = Cur; return On ? c : null; }
        static long Rev(Dictionary<string, object> d) { long r; long.TryParse(S(d, "rev"), out r); return r; }
        static Dictionary<string, object> Clean(Dictionary<string, object> b, string id, int n, long rev)
        {
            string name = System.Text.RegularExpressions.Regex.Replace(S(b, "name"), @"\s+", " "); if (name.Length == 0) throw new Exception("Give the incident a name."); if (name.Length > 80) throw new Exception("Keep the name under 80 characters.");
            var p = b.ContainsKey("per") ? b["per"] as Dictionary<string, object> : null; var per = new Dictionary<string, object>();
            foreach (var k in new[] { "df", "tf", "dt", "tt" }) { string v = S(p, k); if (v.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(v, k[0] == 'd' ? @"^\d{4}-\d\d-\d\d$" : @"^([01]\d|2[0-3]):[0-5]\d$")) throw new Exception(k[0] == 'd' ? "That isn't a date." : "That isn't a time. Use 24-hour time, like 18:00."); per[k] = v; }
            if (S(per, "dt").Length > 0 && string.CompareOrdinal(S(per, "df") + S(per, "tf"), S(per, "dt") + S(per, "tt")) >= 0) throw new Exception("The period ends before it starts.");
            return new Dictionary<string, object> { { "id", id }, { "name", name }, { "per", per }, { "n", Math.Max(1, Math.Min(999, n)) }, { "rev", rev } };
        }
        static void Keep(Dictionary<string, object> d)
        {
            lock (gate) { read = true; cur = d; Settings.Set("incident", d == null ? null : Program.Json.Serialize(d)); }
            Events.Publish(new Dictionary<string, object> { { "type", "incident" }, { "state", Get() } }); ThreadPool.QueueUserWorkItem(_ => { try { Links.StatusNow(); } catch (Exception qx) { Noticed.Note(qx); } });
        }
        public static Dictionary<string, object> Do(Dictionary<string, object> b)
        {
            string a = S(b, "action"); var c = Cur; int n; int.TryParse(S(c, "n"), out n);
            switch (a)
            {
                case "on":   // 3.78.1: only who's here is known; the name and period come later
                    if (!On) { Settings.Set("mode", "incident"); Log.Write("Switched to Incident"); Keep(null); } break;
                case "start":
                    var s = Clean(b, Links.MyIdPublic + ":" + Jobs.Now().ToString("x"), 1, Jobs.Now()); if (b.ContainsKey("always")) Settings.Set("modeAlways", S(b, "always") == "True" ? "true" : "false");
                    Settings.Set("mode", "incident"); Log.Write("Incident started: " + S(s, "name")); Keep(s); break;
                case "period":   // the next one, for every station that joined
                    if (!On || c == null) throw new Exception("Start an incident first."); Keep(Clean(new Dictionary<string, object> { { "name", S(c, "name") }, { "per", b.ContainsKey("per") ? b["per"] : null } }, S(c, "id"), n + 1, Jobs.Now())); break;
                case "join":
                    var o = Links.LiveStations().Select(Inc).FirstOrDefault(x => x != null && S(x, "id") == S(b, "id")); if (o == null) throw new Exception("That incident isn't running at a station that can be reached now.");
                    int on; int.TryParse(S(o, "n"), out on); var j = Clean(o, S(o, "id"), on, Rev(o)); Settings.Set("mode", "incident"); Log.Write("Incident joined: " + S(j, "name")); Keep(j); break;
                case "home":
                    Operator.CtlOff(); if (S(b, "signOut") == "True") Operator.SignOut(); Settings.Set("mode", "home"); Log.Write("Back to Personal use"); Keep(null); break;   // signed out first: whoever signs in after the switch stays signed in
                case "always": Settings.Set("modeAlways", S(b, "on") == "True" ? "true" : "false"); break;
            }
            return Get();
        }
        static Dictionary<string, object> Inc(Dictionary<string, object> st) { object v; return st.TryGetValue("inc", out v) ? v as Dictionary<string, object> : null; }
        // a station that joined takes over a newer operational period
        public static void Follow()
        {
            var c = Cur; if (!On || c == null) return; var o = Links.LiveStations().Select(Inc).Where(x => x != null && S(x, "id") == S(c, "id") && Rev(x) > Rev(c)).OrderByDescending(Rev).FirstOrDefault(); if (o == null) return;
            int n; int.TryParse(S(o, "n"), out n); Keep(Clean(o, S(c, "id"), n, Rev(o)));
        }
    }
}
