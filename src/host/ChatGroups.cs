// CommsUnit. 3.86.0: chat groups. A group is a name and the linked CommsUnits in it. Every station passes groups along and keeps
// them for the ones that are off, but only the members show a group and what's written in it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CommsUnit
{
    static partial class Links
    {
        static readonly object cgGate = new object(); static Dictionary<string, Dictionary<string, object>> cgs;
        static string CgPath { get { return Path.Combine(Program.AppDataDir, "chat-groups.json"); } }
        public static bool IsGroup(string to) { return to != null && to.StartsWith("g:"); }
        static Dictionary<string, Dictionary<string, object>> Cgs()
        {
            lock (cgGate)
            {
                if (cgs != null) return cgs; cgs = new Dictionary<string, Dictionary<string, object>>();
                try { if (File.Exists(CgPath)) foreach (var kv in (Dictionary<string, object>)Program.Json.DeserializeObject(File.ReadAllText(CgPath))) if (kv.Value is Dictionary<string, object>) cgs[kv.Key] = (Dictionary<string, object>)kv.Value; } catch (Exception ex) { Log.Write("Chat groups: couldn't read them: " + ex.Message); }
                return cgs;
            }
        }
        static void SaveCgs() { lock (cgGate) try { File.WriteAllText(CgPath, Program.Json.Serialize(Cgs())); } catch (Exception ex) { Log.Write("Chat groups: couldn't save them: " + ex.Message); } }
        static List<string> MembersOf(Dictionary<string, object> g) { return (g != null && g.ContainsKey("m") ? g["m"] as System.Collections.IEnumerable : null ?? new object[0]).Cast<object>().Select(Convert.ToString).Distinct().ToList(); }
        static bool InGroup(string id) { lock (cgGate) { Dictionary<string, object> g; return Cgs().TryGetValue(id, out g) && MembersOf(g).Contains(MyId); } }
        static string GroupName(string id) { lock (cgGate) { Dictionary<string, object> g; return Cgs().TryGetValue(id, out g) ? J(g, "name") ?? "" : ""; } }

        // While catching up, a message can come before the group it's in
        static bool NewGroup(string id) { lock (cgGate) return !Cgs().ContainsKey(id); }
        static List<object> GroupMembers(string id) { lock (cgGate) { Dictionary<string, object> g; return Cgs().TryGetValue(id, out g) ? MembersOf(g).Cast<object>().ToList() : null; } }
        // This station's groups, with a name for each member
        public static List<Dictionary<string, object>> ChatGroups()
        {
            lock (cgGate) return Cgs().Values.Where(g => MembersOf(g).Contains(MyId)).OrderBy(g => J(g, "name"), StringComparer.OrdinalIgnoreCase).Select(g => new Dictionary<string, object> { { "id", J(g, "id") }, { "name", J(g, "name") }, { "members", MembersOf(g).Where(m => m != MyId).Select(m => (object)new Dictionary<string, object> { { "id", m }, { "name", MemberName(g, m) } }).ToList() } }).ToList();
        }
        // The name it has now, or the one from when it was added, for a station that isn't linked any more
        static string MemberName(Dictionary<string, object> g, string id) { var n = NameOf(id); var old = g.ContainsKey("n") ? g["n"] as Dictionary<string, object> : null; return !string.IsNullOrEmpty(n) && n != id ? n : J(old, id) ?? "a CommsUnit"; }

        // Makes a group (no id), or changes one. Anyone in a group can change it.
        public static Dictionary<string, object> SaveChatGroup(string id, string name, IEnumerable<string> members)
        {
            if (!on) throw new Exception("Turn on linking first (Configuration, Radios and feeds)."); name = (name ?? "").Trim(); if (name.Length == 0) throw new Exception("Give the group a name."); if (name.Length > 24) name = name.Substring(0, 24);
            var m = members.Where(x => !string.IsNullOrEmpty(x) && x != MyId).Distinct().ToList(); if (m.Count == 0) throw new Exception("Tick at least one station."); Dictionary<string, object> old = null;
            lock (cgGate)
            {
                if (!string.IsNullOrEmpty(id) && (!Cgs().TryGetValue(id, out old) || !MembersOf(old).Contains(MyId))) throw new Exception("You're not in that group any more.");
                if (Cgs().Values.Any(g => J(g, "id") != id && MembersOf(g).Contains(MyId) && name.Equals(J(g, "name"), StringComparison.OrdinalIgnoreCase))) throw new Exception("You already have a group named " + name + ".");
            }
            if (string.IsNullOrEmpty(id)) id = "g:" + Guid.NewGuid().ToString("N").Substring(0, 12); m.Add(MyId); return Put(id, name, m, old);
        }
        public static void LeaveChatGroup(string id)
        {
            Dictionary<string, object> g; lock (cgGate) if (!Cgs().TryGetValue(id ?? "", out g)) return; var m = MembersOf(g); if (!m.Remove(MyId)) return; Put(id, J(g, "name"), m, g);
        }
        static Dictionary<string, object> Put(string id, string name, List<string> m, Dictionary<string, object> old)
        {
            var names = new Dictionary<string, object>(); foreach (var x in m) names[x] = x == MyId ? MyName : old != null ? MemberName(old, x) : NameOf(x) ?? "";
            var g = new Dictionary<string, object> { { "id", id }, { "name", name }, { "m", m.Cast<object>().ToList() }, { "n", names }, { "v", (old == null ? 0 : L(old, "v")) + 1 }, { "ts", Jobs.Now() }, { "by", MyId } };
            lock (cgGate) Cgs()[id] = g; SaveCgs(); Originate("chatGrp", "chat", null, new Dictionary<string, object> { { "g", g } }, "cg:" + id);
            Log.Write("CommsUnit chat: group " + name + (old == null ? " made" : m.Contains(MyId) ? " changed" : " left")); Events.Publish(new Dictionary<string, object> { { "type", "chatGroups" } }); return g;
        }
        // The later change wins: by its number, then by time, then by who made it, so every station ends up with the same one.
        static bool Later(Dictionary<string, object> a, Dictionary<string, object> b)
        {
            if (b == null) return true; if (L(a, "v") != L(b, "v")) return L(a, "v") > L(b, "v"); if (L(a, "ts") != L(b, "ts")) return L(a, "ts") > L(b, "ts"); return string.CompareOrdinal(J(a, "by"), J(b, "by")) > 0;
        }
        static Dictionary<string, object> GroupIn(Dictionary<string, object> msg) { var d = msg != null && msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null; var g = d != null && d.ContainsKey("g") ? d["g"] as Dictionary<string, object> : null; return g != null && IsGroup(J(g, "id")) ? g : null; }
        static void OnChatGroup(Dictionary<string, object> msg)
        {
            var g = GroupIn(msg); if (g == null) return; string id = J(g, "id"); bool was, now; Dictionary<string, object> old;
            lock (cgGate) { Cgs().TryGetValue(id, out old); if (!Later(g, old)) return; was = MembersOf(old).Contains(MyId); now = MembersOf(g).Contains(MyId); if (now || was) Cgs()[id] = g; else return; }
            SaveCgs(); Events.Publish(new Dictionary<string, object> { { "type", "chatGroups" }, { "added", now && !was ? J(g, "name") : null }, { "by", NameOf(J(g, "by")) ?? "" } });
        }
        // In the store that catches others up: an older version of a group never takes the place of a newer one
        static bool OldGroup(Dictionary<string, object> msg, string kind) { if (kind != "chatGrp") return false; var g = GroupIn(msg); if (g == null) return true; Dictionary<string, object> s; lock (store) if (!store.TryGetValue("cg:" + J(g, "id"), out s)) return false; return !Later(g, GroupIn(s)); }
    }
}
