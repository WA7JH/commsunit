// CommsUnit. 3.77.0: SHARES. A connection with its own call sign, channel plan and mailbox, apart from amateur radio.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CommsUnit
{
    // The channel plan is encrypted on this computer. It's never in a backup, a Go Mobile file, a problem report, the log or
    // anything sent to linked stations: they see channel names only. The station's SHARES call sign opens it, once each sign-in.
    static class Shares
    {
        static readonly object gate = new object(), sendGate = new object(); static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CommsUnit-SHARES");
        static Dictionary<string, object> cfg; static List<Dictionary<string, object>> queue; static bool open; static string lastBad = ""; static long badAt; static int bad;
        static string Dir { get { return Path.Combine(Program.AppDataDir, "shares"); } }
        static string CfgPath { get { return Path.Combine(Dir, "plan.dat"); } }
        static string QueuePath { get { return Path.Combine(Dir, "queue.dat"); } }
        static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).Trim() : ""; }
        static double N(Dictionary<string, object> d, string k) { double v; return double.TryParse(S(d, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0; }
        static List<Dictionary<string, object>> L(object o) { return (o as System.Collections.IEnumerable ?? new object[0]).Cast<object>().OfType<Dictionary<string, object>>().ToList(); }

        static object ReadEnc(string path) { try { if (File.Exists(path)) return Program.Json.DeserializeObject(Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, System.Security.Cryptography.DataProtectionScope.LocalMachine))); } catch (Exception ex) { Log.Write("SHARES: the saved setup can't be read on this computer (" + ex.GetType().Name + ")"); } return null; }
        static void WriteEnc(string path, object o) { Directory.CreateDirectory(Dir); var tmp = path + ".tmp"; File.WriteAllBytes(tmp, System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(Program.Json.Serialize(o)), Entropy, System.Security.Cryptography.DataProtectionScope.LocalMachine)); if (File.Exists(path)) File.Delete(path); File.Move(tmp, path); }
        static Dictionary<string, object> Cfg { get { lock (gate) { if (cfg == null) { cfg = ReadEnc(CfgPath) as Dictionary<string, object> ?? new Dictionary<string, object>(); Masks(); } return cfg; } } }
        static List<Dictionary<string, object>> Queue { get { lock (gate) { if (queue == null) { queue = L(ReadEnc(QueuePath)); foreach (var q in queue.Where(x => S(x, "state") == "sending")) q["state"] = "ready"; } return queue; } } }
        static void Save() { lock (gate) { WriteEnc(CfgPath, Cfg); Masks(); } }
        static void SaveQueue() { lock (gate) { while (Queue.Count > 300) Queue.RemoveAt(0); WriteEnc(QueuePath, Queue); } }

        // ---- nothing from the plan in the log, the session details or a report
        static volatile string[] masks = new string[0];
        static void Masks()
        {
            var l = new List<string>(); Action<string> add = x => { x = (x ?? "").Trim(); if (x.Length >= 4) l.Add(x); }; add(S(cfg, "call")); add(S(cfg, "pw")); var ic = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var c in L(cfg.ContainsKey("plan") ? cfg["plan"] : null))
            {
                add(S(c, "gw")); add(S(c, "to")); double f = N(c, "mhz"); if (f <= 0) continue;
                foreach (var x in new[] { f.ToString("0.000000", ic), f.ToString("0.000###", ic), f.ToString("0.0000", ic), f.ToString("0.000", ic), f.ToString("0.######", ic), (f * 1000).ToString("0.###", ic), (f * 1000).ToString("0.0", ic), Math.Round(f * 1e6).ToString("0", ic) }) add(x);
            }
            masks = l.Distinct().OrderByDescending(x => x.Length).ToArray();
        }
        public static string Mask(string t) { var m = masks; if (m.Length == 0 || t == null) return t; foreach (var x in m) if (t.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0) t = System.Text.RegularExpressions.Regex.Replace(t, @"(?<![A-Za-z0-9])" + System.Text.RegularExpressions.Regex.Escape(x) + @"(?![A-Za-z0-9])", "[SHARES]", System.Text.RegularExpressions.RegexOptions.IgnoreCase); return t; }

        public static void Init() { try { var c = Cfg; } catch (Exception qx) { Noticed.Note(qx); } }
        // 3.78.1: for a Go Mobile file, which has its own password. Forms still waiting go along, and are reviewed again on the other
        // computer: this one may be left running, and neither should send them by itself twice.
        public static Dictionary<string, object> Export()
        {
            if (!Set) throw new Exception("SHARES isn't set up here."); if (!Open) throw new Exception("SHARES is closed. Enter this station's SHARES call sign on the SHARES page first.");
            lock (gate) return new Dictionary<string, object> { { "cfg", new Dictionary<string, object>(Cfg) }, { "queue", Queue.Where(q => S(q, "state") == "review" || S(q, "state") == "ready").Select(q => (object)new Dictionary<string, object>(q)).ToList() } };
        }
        public static string Import(Dictionary<string, object> d)
        {
            var c = d.ContainsKey("cfg") ? d["cfg"] as Dictionary<string, object> : null; if (c == null || S(c, "call").Length == 0) throw new Exception("its setup is damaged"); Lock(); int n = 0;
            lock (gate) { cfg = new Dictionary<string, object>(c); foreach (var q in L(d.ContainsKey("queue") ? d["queue"] : null)) { if (Queue.Any(x => S(x, "id") == S(q, "id"))) continue; q["state"] = "review"; q["auto"] = false; q.Remove("held"); Queue.Add(q); n++; } Save(); SaveQueue(); }
            Changed(); return "SHARES, closed until its call sign is entered" + (n > 0 ? ", with " + n + (n == 1 ? " form" : " forms") + " to review again" : "");
        }
        public static bool Set { get { return S(Cfg, "call").Length > 0 && S(Cfg, "conn").Length > 0 && Plan.Count > 0; } }
        public static bool Open { get { return open && Set; } }
        static List<Dictionary<string, object>> Plan { get { return L(Cfg.ContainsKey("plan") ? Cfg["plan"] : null); } }
        static List<string> Names { get { return Plan.Select(c => S(c, "name")).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); } }
        static bool OnlyHere { get { return S(Cfg, "only") != "False"; } }
        // For linked stations: which channels, by name, and whether somebody has SHARES open here
        public static Dictionary<string, object> ForLinks() { return !Set ? null : new Dictionary<string, object> { { "open", Open }, { "chans", Names }, { "only", OnlyHere } }; }
        static void NeedOpen() { if (!Open && Set) throw new Exception("Enter this station's SHARES call sign first."); }
        public static void Lock() { Unlisten(); if (!open) return; open = false; Changed(); }
        static void Changed() { Events.Publish(new Dictionary<string, object> { { "type", "shares" } }); ThreadPool.QueueUserWorkItem(_ => { try { Links.StatusNow(); } catch (Exception qx) { Noticed.Note(qx); } }); }

        static string AutoOf(string station) { return S(Cfg.ContainsKey("rvs") ? Cfg["rvs"] as Dictionary<string, object> : null, station) == "always" ? "always" : "each"; }

        public static Dictionary<string, object> Get()
        {
            bool o = Open; string conn = S(Cfg, "conn");
            var res = new Dictionary<string, object> { { "set", Set }, { "started", S(Cfg, "call").Length > 0 }, { "open", o }, { "conn", conn }, { "radio", Connections.List().Where(c => Connections.S(c, "id") == conn).Select(c => Connections.S(c, "name")).FirstOrDefault() ?? "" }, { "only", OnlyHere },
                { "note", S(Cfg, "note") }, { "help", S(Cfg, "help") }, { "org", S(Cfg, "org") }, { "tested", S(Cfg, "tested") }, { "chans", Names }, { "far", Links.SharesStations() }, { "sending", sending }, { "listening", listenAt.Length > 0 }, { "said", said }, { "me", Links.MyIdPublic },
                { "ways", WlMail.Paths().Where(p => p.ContainsKey("conn")).Select(p => (object)new Dictionary<string, object> { { "conn", p["conn"] }, { "kind", p["kind"] }, { "name", p["name"] }, { "cat", p["cat"] }, { "ready", p["ready"] }, { "note", p["note"] } }).ToList() },
                { "stations", Links.StationNames().Select(kv => (object)new Dictionary<string, object> { { "id", kv.Key }, { "name", kv.Value }, { "rv", AutoOf(kv.Key) } }).ToList() } };
            res["range"] = o ? rangeNote : ""; res["portWait"] = WlMail.PortWait; res["plan"] = (o || !Set ? Plan : Plan.Select(c => new Dictionary<string, object> { { "id", S(c, "id") }, { "name", S(c, "name") }, { "when", S(c, "when") }, { "test", S(c, "test") }, { "testOk", S(c, "testOk") } })).Cast<object>().ToList();
            lock (gate) res["queue"] = Queue.Where(q => S(q, "state") != "gone").Reverse().Take(100).Select(q => { var x = new Dictionary<string, object>(q); x.Remove("files"); if (!o) { x.Remove("body"); x.Remove("subject"); } else if (S(x, "state") == "review") x["finds"] = MsgCheck.Find(S(q, "body")); return (object)x; }).ToList();
            res["inbox"] = o ? WlMail.SharesInbox(Ctx("")) : new List<object>(); return res;
        }

        // Asks the radio where it can transmit, and marks the channels outside that. Nothing is transmitted. The frequencies stay here.
        static string rangeNote = "";
        static void Ranges()
        {
            List<double[]> l = null; string note = "", why = null; if (sending.Length > 0 || WlMail.Busy) { rangeNote = "The radio is in use, so it wasn't asked where it can transmit."; Changed(); return; }
            var own = DataLinks.OwnerOf(S(Cfg, "conn"));
            if (own == null || own.Cat == null || own.Proto != "icom") why = "CommsUnit can't ask this radio where it can transmit. Test each channel.";
            else { string e = own.Hold(); if (e != null) why = DataLinks.PttOwner.Busy(e) ? (OtherPrograms.Name ?? "Another program") + " is using the radio, so it wasn't asked where it can transmit." : "The radio's port didn't open, so it wasn't asked where it can transmit."; else try { l = own.Cat.TxRanges(); if (l != null) Connections.SetRanges(S(Cfg, "conn"), AntTune.Pack(l)); if (l == null) why = "The radio didn't say where it can transmit. Test each channel."; } finally { own.Free(); } }
            lock (gate)
            {
                foreach (var c in Plan) { double lo, hi; Edges(c, out lo, out hi); c["tx"] = l == null ? "" : l.Any(r => lo >= r[0] - 1e-9 && hi <= r[1] + 1e-9) ? "yes" : "no"; }
                int bad = Plan.Count(c => S(c, "tx") == "no"); note = why ?? (bad == 0 ? "The radio says it can transmit on every channel." : "The radio says it can't transmit on " + (bad == 1 ? "one channel" : bad + " channels") + ", marked below.");
            }
            rangeNote = Plan.Count == 0 ? "" : note; Save(); Changed();
        }
        // Both edges of what's sent, not only the dial: a data signal on SSB is up to 2.9 kHz to one side of it
        static void Edges(Dictionary<string, object> c, out double lo, out double hi)
        {
            double f = N(c, "mhz"); bool fm = S(c, "mode") == "varafm" || (S(c, "mode") == "packet" && f > 28); if (fm) { lo = f - .008; hi = f + .008; } else if (S(c, "sb") == "LSB") { lo = f - .0029; hi = f; } else { lo = f; hi = f + .0029; }
        }

        static bool Same(string a) { var c = S(Cfg, "call"); a = (a ?? "").Trim(); return c.Length > 0 && a.Equals(c, StringComparison.OrdinalIgnoreCase); }
        static string Hash(string id, string call) { using (var h = System.Security.Cryptography.SHA256.Create()) return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(id + "|" + (call ?? "").Trim().ToUpperInvariant()))); }
        static void Unlock(string call)
        {
            if (bad >= 5 && Mono.Ms - badAt < 60000) throw new Exception("Too many tries. Wait a minute.");
            if (Operator.Support) throw new Exception("SHARES is for a radio operator. You're signed in as Support.");
            if (!Same(call)) { if (Mono.Ms - badAt > 60000) bad = 0; bad++; badAt = Mono.Ms; throw new Exception("That isn't this station's SHARES call sign."); }
            bad = 0; if (!open) { open = true; OpLog.Add("shares", "Opened SHARES", 0, ""); } Changed(); Next();
        }

        // ---- requests from this station's window
        public static object Do(Dictionary<string, object> b)
        {
            string a = S(b, "action");
            switch (a)
            {
                case "unlock": Unlock(S(b, "call")); break;
                case "lock": Lock(); break;
                case "setup":
                    {
                        NeedOpen(); if (Operator.Support) throw new Exception("A radio operator sets up SHARES."); string call = S(b, "call").ToUpperInvariant(), conn = S(b, "conn");
                        if (call.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(call, @"^[A-Z0-9]{3,7}$")) throw new Exception("A SHARES call sign is 3 to 7 letters and numbers.");
                        if (call.Length == 0 && S(Cfg, "call").Length == 0) throw new Exception("Type this station's SHARES call sign."); if (S(b, "ok") != "True") throw new Exception("Confirm that your organization is authorized for SHARES.");
                        if (Connections.List().All(c => Connections.S(c, "id") != conn)) throw new Exception("Pick the radio for SHARES.");
                        if (call.Length > 0) Cfg["call"] = call; Cfg["conn"] = conn; Cfg["org"] = S(b, "org"); if (b.ContainsKey("pw") && S(b, "pw").Length > 0) Cfg["pw"] = S(b, "pw"); Save(); open = true; Ranges(); break;
                    }
                case "plan":
                    {
                        NeedOpen(); var old = Plan; var l = new List<object>();
                        foreach (var c in L(b["plan"]))
                        {
                            string nm = S(c, "name"), mode = S(c, "mode"), sb = S(c, "sb") == "LSB" ? "LSB" : "USB", gw = S(c, "gw").ToUpperInvariant(), to = S(c, "to"); double f = N(c, "mhz"); if (f > 1000) f /= 1000; string row = nm.Length > 0 ? nm : "Every channel";
                            if (nm.Length == 0) throw new Exception("Every channel needs a name, like State EOC."); if (f < .1 || f > 1000) throw new Exception(row + ": type the frequency in MHz.");
                            if (mode != "varahf" && mode != "ardop" && mode != "varafm" && mode != "packet") throw new Exception(row + ": pick the data mode."); if (!System.Text.RegularExpressions.Regex.IsMatch(gw, @"^[A-Z0-9-]{3,10}$")) throw new Exception(row + ": type the station to call.");
                            string id = S(c, "id"); if (id.Length == 0) id = Guid.NewGuid().ToString("N").Substring(0, 8); var o = old.FirstOrDefault(x => S(x, "id") == id); var n = new Dictionary<string, object> { { "id", id }, { "name", nm }, { "when", S(c, "when") }, { "mhz", Math.Round(f, 6) }, { "sb", sb }, { "mode", mode }, { "gw", gw }, { "to", to.Length > 0 ? to : gw } };
                            if (o != null && N(o, "mhz") == N(n, "mhz") && S(o, "mode") == mode && S(o, "gw") == gw && S(o, "sb") == sb) foreach (var k in new[] { "test", "testOk" }) if (o.ContainsKey(k)) n[k] = o[k];
                            l.Add(n);
                        }
                        Cfg["plan"] = l; Save(); Ranges(); break;
                    }
                case "range": NeedOpen(); Can(); Ranges(); break;
                case "options":
                    NeedOpen(); if (b.ContainsKey("only")) Cfg["only"] = S(b, "only") == "True"; if (b.ContainsKey("note")) Cfg["note"] = S(b, "note"); if (b.ContainsKey("help")) Cfg["help"] = S(b, "help");
                    if (b.ContainsKey("station")) { var rv = Cfg.ContainsKey("rvs") ? Cfg["rvs"] as Dictionary<string, object> : null; if (rv == null) Cfg["rvs"] = rv = new Dictionary<string, object>(); rv[S(b, "station")] = S(b, "rv") == "always" ? "always" : "each"; OpLog.Add("shares", "Forms from " + Links.NameOfPublic(S(b, "station")) + ": " + (S(b, "rv") == "always" ? "always allow" : "review each one first"), 0, ""); }
                    Save(); Changed(); break;
                case "remove": NeedOpen(); Lock(); lock (gate) { cfg = new Dictionary<string, object>(); masks = new string[0]; try { File.Delete(CfgPath); } catch (Exception qx) { Noticed.Note(qx); } } OpLog.Add("shares", "Removed SHARES", 0, ""); Changed(); break;
                case "submit": return Submit(b);
                case "approve": { NeedOpen(); var q = Item(b); Can(); lock (gate) q["state"] = "ready"; OpLog.Add("shares", "Approved a form from " + S(q, "fromName") + ", for " + S(q, "ch"), 0, ""); Tell(q, null); break; }
                case "back": { NeedOpen(); Can(); var q = Item(b); lock (gate) { q["state"] = "back"; q["note"] = S(b, "note"); } OpLog.Add("shares", "Sent a form back to " + S(q, "fromName"), 0, ""); Tell(q, null); break; }
                case "move": Move(Item(b), S(b, "ch"), S(b, "station")); break;
                case "send": { NeedOpen(); Can(); var q = Item(b); var c = Plan.FirstOrDefault(x => S(x, "id") == S(b, "chan")); if (c == null) throw new Exception("Pick a channel."); if (S(q, "state") == "review") throw new Exception("Approve it first."); Run(q, new[] { c }, false); break; }
                case "stop": stop = true; WlMail.StopSession(); break;
                case "listen": { NeedOpen(); Can(); Listen(S(b, "chan")); break; }
                case "unlisten": Unlisten(); break;
                case "test": { NeedOpen(); Can(); var c = Plan.FirstOrDefault(x => S(x, "id") == S(b, "chan")); if (c == null) throw new Exception("Pick a channel."); Run(null, new[] { c }, false); break; }
                case "forget": { var q = Item(b); if (S(q, "state") == "sending") throw new Exception("It's being sent."); lock (gate) q["state"] = "gone"; SaveQueue(); Changed(); break; }
                case "read": NeedOpen(); return WlMail.SharesRead(Ctx(""), S(b, "mid"));
                case "takeBack": { string st = S(b, "station"); var arg = new Dictionary<string, object> { { "id", S(b, "id") } }; if (st.Length == 0 || st == Links.MyIdPublic) From("takeBack", arg, Links.MyIdPublic, Links.MyNamePublic); else Links.SvcCall(st, "takeBack", arg); return Links.FormShares(new Dictionary<string, object> { { "id", S(b, "id") }, { "state", "back" }, { "note", "" } }); }
                case "rechan": { string st = S(b, "station"); var arg = new Dictionary<string, object> { { "id", S(b, "id") }, { "ch", S(b, "ch") }, { "key", Hash(S(b, "id"), S(b, "call")) } }; if (st == Links.MyIdPublic) From("rechan", arg, st, Links.MyNamePublic); else Links.SvcCall(st, "rechan", arg); break; }
                default: throw new Exception("Unknown SHARES request.");
            }
            return Get();
        }
        static void Can() { if (Operator.Support) throw new Exception("A radio operator does this. You're signed in as Support."); }
        static Dictionary<string, object> Item(Dictionary<string, object> b) { lock (gate) { var q = Queue.FirstOrDefault(x => S(x, "id") == S(b, "id") && S(x, "state") != "gone"); if (q == null) throw new Exception("That form is gone."); return q; } }

        // Hands a form to the station that has the channel: the one asked for, one with SHARES open, or any that has it.
        static object Submit(Dictionary<string, object> b)
        {
            string ch = S(b, "ch"), st = S(b, "station"); if (S(b, "subject").Length == 0 || S(b, "body").Length == 0) throw new Exception("The form is empty.");
            if (L(b.ContainsKey("files") ? b["files"] : null).Sum(f => S(f, "b64").Length) > 170000) throw new Exception("Attachments are limited to 120 KB: radio is slow.");
            var far = Links.SharesStations().Cast<Dictionary<string, object>>().Where(x => ((IEnumerable<object>)x["chans"]).Any(c => ch.Equals(Convert.ToString(c), StringComparison.OrdinalIgnoreCase))).ToList(); bool here = Set && Names.Contains(ch, StringComparer.OrdinalIgnoreCase);
            if (st.Length == 0) { var f = far.FirstOrDefault(x => S(x, "open") == "True"); st = here && (Open || f == null) ? Links.MyIdPublic : f != null ? S(f, "id") : far.Count > 0 ? S(far[0], "id") : ""; }
            if (st.Length == 0) throw new Exception("No CommsUnit you can reach has the SHARES channel " + ch + " right now.");
            var args = new Dictionary<string, object> { { "id", S(b, "id") }, { "ch", ch }, { "subject", S(b, "subject") }, { "body", S(b, "body") }, { "files", L(b.ContainsKey("files") ? b["files"] : null).Cast<object>().ToList() }, { "by", Operator.Who }, { "origin", Links.MyIdPublic }, { "originName", Links.MyNamePublic } };
            if (st == Links.MyIdPublic) From("submit", args, st, Links.MyNamePublic); else Links.SvcCall(st, "submit", args);
            return new Dictionary<string, object> { { "station", st }, { "name", Links.NameOfPublic(st) ?? Links.MyNamePublic } };
        }

        // ---- requests from a linked station (or this one, for its own forms)
        public static object From(string op, Dictionary<string, object> a, string from, string fromName)
        {
            if (op == "state") { Links.FormShares(a); return "OK"; }
            if (!Set) throw new Exception("SHARES isn't set up at this station.");
            if (op == "submit")
            {
                string ch = S(a, "ch"), id = S(a, "id"), org = S(a, "origin"); if (org.Length == 0) org = from; if (!Names.Contains(ch, StringComparer.OrdinalIgnoreCase)) throw new Exception("This station doesn't have the channel " + ch + ".");
                if (id.Length < 4 || S(a, "subject").Length == 0 || S(a, "subject").Length > 200 || S(a, "body").Length > 100000) throw new Exception("That form couldn't be read.");
                bool own = from == Links.MyIdPublic && org == from; string rv = own ? (Operator.Support ? "each" : "always") : AutoOf(org);
                var q = new Dictionary<string, object> { { "id", id }, { "origin", org }, { "fromName", S(a, "originName").Length > 0 ? S(a, "originName") : fromName }, { "by", S(a, "by") }, { "ch", Names.First(n => n.Equals(ch, StringComparison.OrdinalIgnoreCase)) }, { "subject", S(a, "subject") }, { "body", S(a, "body") }, { "files", a.ContainsKey("files") ? a["files"] : null }, { "ts", Jobs.Now() }, { "state", rv == "always" ? "ready" : "review" }, { "auto", rv == "always" && !own }, { "note", "" }, { "tries", new List<object>() } };
                if (!own && from != org) q["movedFrom"] = fromName;
                lock (gate) { Queue.RemoveAll(x => S(x, "id") == id); Queue.Add(q); }
                OpLog.Add("shares", S(q, "fromName") + " to the SHARES Control Station (" + Links.MyNamePublic + "), for " + S(q, "ch"), 0, "", S(q, "fromName"));
                Tell(q, null); if (!own) Events.Publish(new Dictionary<string, object> { { "type", "sharesNew" }, { "from", S(q, "fromName") }, { "ch", S(q, "ch") }, { "review", rv != "always" } }); Next(); return "OK";
            }
            Dictionary<string, object> it; lock (gate) it = Queue.FirstOrDefault(x => S(x, "id") == S(a, "id")); if (it == null) throw new Exception("That form isn't waiting here any more."); if (S(it, "origin") != from && S(it, "origin").Length > 0) throw new Exception("Only the station that wrote it can do that.");
            if (S(it, "state") == "sending" || S(it, "state") == "sent") throw new Exception("It's already going out.");
            if (op == "takeBack") { lock (gate) it["state"] = "gone"; SaveQueue(); Changed(); return "OK"; }
            if (op == "rechan")
            {
                if (OnlyHere) throw new Exception("The SHARES Control Station doesn't let other stations change the channel."); if (S(a, "key") != Hash(S(it, "id"), S(Cfg, "call"))) throw new Exception("That isn't the SHARES call sign for that station.");
                Move(it, S(a, "ch"), "", fromName); return "OK";
            }
            throw new Exception("Unknown SHARES request.");
        }

        static void Move(Dictionary<string, object> q, string ch, string station, string by = null)
        {
            if (by == null) { NeedOpen(); Can(); } if (S(q, "state") != "review" && S(q, "state") != "ready") throw new Exception("It can't be moved now.");
            if (station.Length > 0 && station != Links.MyIdPublic)
            {
                var f = Links.SharesStations().Cast<Dictionary<string, object>>().FirstOrDefault(x => S(x, "id") == station); if (f == null || S(f, "open") != "True") throw new Exception("Nobody has SHARES open there right now."); var have = ((IEnumerable<object>)f["chans"]).Select(Convert.ToString).ToList(); string to = have.FirstOrDefault(x => x.Equals(ch.Length > 0 ? ch : S(q, "ch"), StringComparison.OrdinalIgnoreCase)); if (to == null) throw new Exception("That station doesn't have the channel " + (ch.Length > 0 ? ch : S(q, "ch")) + ".");
                Links.SvcCall(station, "submit", new Dictionary<string, object> { { "id", S(q, "id") }, { "ch", to }, { "subject", S(q, "subject") }, { "body", S(q, "body") }, { "files", q["files"] }, { "by", S(q, "by") }, { "origin", S(q, "origin") }, { "originName", S(q, "fromName") } });
                lock (gate) { q["state"] = "moved"; q["movedTo"] = S(f, "name"); } SaveQueue(); Changed(); OpLog.Add("shares", "Moved a form from " + S(q, "fromName") + " to the SHARES Control Station at " + S(f, "name"), 0, ""); return;   // that station tells the writer
            }
            string nm = Names.FirstOrDefault(n => n.Equals(ch, StringComparison.OrdinalIgnoreCase)); if (nm == null) throw new Exception("Pick a channel."); lock (gate) { q["ch"] = nm; q["moved"] = true; } OpLog.Add("shares", "Moved a form from " + S(q, "fromName") + " to " + nm, 0, "", by); Tell(q, null);
        }
        // The station that wrote it hears what happened. Channel names only.
        static void Tell(Dictionary<string, object> q, string tried)
        {
            SaveQueue(); Changed(); var d = new Dictionary<string, object> { { "id", S(q, "id") }, { "state", S(q, "state") }, { "ch", S(q, "ch") }, { "note", S(q, "note") }, { "moved", q.ContainsKey("moved") || q.ContainsKey("movedFrom") }, { "auto", S(q, "auto") == "True" }, { "at", Jobs.Now() }, { "station", Links.MyIdPublic }, { "stationName", Links.MyNamePublic }, { "only", OnlyHere }, { "tried", tried ?? "" } }; string to = S(q, "origin");
            if (to == Links.MyIdPublic) try { Links.FormShares(d); } catch (Exception qx) { Noticed.Note(qx); } else Links.SvcTell(to, "state", d);
        }

        // ---- on the air
        static volatile bool stop; static volatile string sending = "", said = "", listenAt = ""; static Timer listenEnd; static DataLinks.PttOwner lisOwn; static CatPtt.RigMode lisMode; static double lisHome;
        static WlMail.Box Ctx(string ch) { return new WlMail.Box { Call = S(Cfg, "call"), Pw = S(Cfg, "pw"), Dir = Dir, Ch = ch }; }
        static string Label(Dictionary<string, object> c) { return S(c, "name") + (S(c, "when").Length > 0 ? ", " + S(c, "when") : ""); }
        static void Say(string t) { said = t; Events.Publish(new Dictionary<string, object> { { "type", "sharesSaid" }, { "text", t }, { "sending", sending } }); }
        // A form from a station that's always allowed goes out by itself, in the order they came.
        static void Next()
        {
            if (!Open || sending.Length > 0) return; Dictionary<string, object> q; lock (gate) q = Queue.FirstOrDefault(x => S(x, "state") == "ready" && S(x, "auto") == "True" && !x.ContainsKey("held")); if (q == null) return;
            var l = Plan.Where(c => S(c, "name").Equals(S(q, "ch"), StringComparison.OrdinalIgnoreCase)).ToList(); if (l.Count > 0) try { Run(q, l, true); } catch (Exception ex) { Log.Write("SHARES: " + ex.Message); }
        }
        // One frequency when an operator presses Send, or each one with that name, once, for a form that goes by itself.
        // Null for q is a test: it connects, and sends nothing.
        static void Run(Dictionary<string, object> q, IList<Dictionary<string, object>> chans, bool auto)
        {
            if (WlMail.Busy) { if (auto) { WaitThenNext(); return; } throw new Exception("A Winlink session is running. Try again when it's over."); }
            lock (sendGate) { if (sending.Length > 0) throw new Exception("Something is already going out on SHARES."); sending = q == null ? "test" : S(q, "id"); stop = false; }
            Unlisten(); if (q != null) { lock (gate) q["state"] = "sending"; Tell(q, null); }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool sent = false, noMatch = false; string why = "";
                foreach (var c in chans)
                {
                    if (stop) break; why = ""; bool conn = false;
                    try
                    {
                        Say("Listening on " + Label(c) + ", then calling."); var bx = Ctx(Label(c)); bx.Auto = auto; var res = WlMail.SharesSession(bx, q == null ? null : Tuple.Create(S(q, "id"), S(c, "to"), S(q, "subject"), S(q, "body"), Files(q)), S(c, "mode"), S(Cfg, "conn"), S(c, "gw"), N(c, "mhz"), S(c, "sb") == "LSB");
                        conn = true; sent = q == null || Convert.ToInt32(res["sent"]) > 0; if (!sent) why = "Connected, but the other station didn't take it.";
                    }
                    catch (Exception ex) { if (ex is AntTune.NoMatch) { noMatch = true; var ch = c; AntTune.Again = () => { NeedOpen(); Run(q, new[] { ch }, false); }; } why = ex is WlMail.NoTxException || ex.Message.StartsWith("The channel") || ex.Message.StartsWith("The radio") || ex.Message.StartsWith("Nothing was sent") ? Mask(ex.Message) : stop ? "Stopped." : "No answer."; Log.Write("SHARES: " + Label(c) + ": " + ex.Message); }
                    string at = DateTime.Now.ToString("HH:mm");
                    lock (gate) { var live = Plan.FirstOrDefault(x => S(x, "id") == S(c, "id")); if (live != null && !stop) { live["test"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"); live["testOk"] = conn; Cfg["tested"] = conn ? DateTime.Now.ToString("yyyy-MM-dd") : S(Cfg, "tested"); } if (q != null) ((System.Collections.IList)q["tries"]).Add(new Dictionary<string, object> { { "chan", S(c, "id") }, { "at", at }, { "ok", sent }, { "why", why } }); } Save();
                    if (sent) { OpLog.Add("shares", q == null ? "Tested the SHARES channel " + Label(c) + ": it answered" : "SHARES: " + S(q, "fromName") + " to " + S(q, "ch") + ", sent" + (auto ? " (always allowed)" : ""), 0, ""); Say(q == null ? Label(c) + " answered. Nothing was sent." : "Sent on " + Label(c) + "."); break; }
                    if (!stop) OpLog.Add("shares", "SHARES: tried " + S(c, "name") + ", " + (why.Length > 0 ? why.TrimEnd('.').ToLowerInvariant() : "no answer"), 0, "");
                    if (q != null && !stop) Tell(q, at + ": " + why); if (noMatch) break;   // the antenna: stop and ask, never the next frequency by itself
                }
                sending = ""; if (stop) Say("Stopped. " + (q == null ? "" : "The form is still here.")); else if (!sent) Say((why.Length > 0 ? why : "No answer.") + (q == null ? "" : noMatch ? " Check the antenna, then try again or pick another frequency." : auto ? " The form is still here. Pick a channel and send it." : " Try the next one."));
                if (q != null) { lock (gate) { q["state"] = sent ? "sent" : "ready"; q["sentAt"] = sent ? Jobs.Now() : 0; if (!sent) q["held"] = true; } Tell(q, null); if (!sent && auto) Events.Publish(new Dictionary<string, object> { { "type", "sharesNew" }, { "from", S(q, "fromName") }, { "ch", S(q, "ch") }, { "failed", true } }); } else Changed();
                Next();
            });
        }
        public static void StopCall() { if (sending.Length > 0) stop = true; }
        static void WaitThenNext() { ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(15000); try { Next(); } catch (Exception qx) { Noticed.Note(qx); } }); }
        static List<Tuple<string, byte[]>> Files(Dictionary<string, object> q) { return L(q.ContainsKey("files") ? q["files"] : null).Select(f => Tuple.Create(System.Text.RegularExpressions.Regex.Replace(S(f, "name"), @"[^A-Za-z0-9._ -]", "_"), Convert.FromBase64String(S(f, "b64")))).ToList(); }

        // Tunes the radio so the operator can hear the channel. Nothing is transmitted, and it goes back after two minutes.
        static void Listen(string chan)
        {
            var c = Plan.FirstOrDefault(x => S(x, "id") == chan); if (c == null) throw new Exception("Pick a channel."); if (sending.Length > 0 || WlMail.Busy) throw new Exception("The radio is in use.");
            var own = DataLinks.OwnerOf(S(Cfg, "conn")); if (own == null || !own.CanTune) throw new Exception("CommsUnit can't tune this radio. Set it by hand and listen."); if (listenAt.Length == 0) { var pe = own.Hold(); if (pe != null) throw new Exception(DataLinks.PttOwner.Busy(pe) ? (OtherPrograms.Name ?? "Another program") + " is using the radio. Close it, then listen." : "The radio's port didn't open: " + pe); lisOwn = own; lisHome = own.Cat != null ? own.Cat.ReadFreq() : 0; lisMode = own.Cat != null && own.Cat.CanMode ? own.Cat.ReadMode() : null; }
            if (!own.Tune(N(c, "mhz"))) { string te = own.TuneError; if (listenAt.Length == 0) own.Free(); throw new Exception("The radio wasn't tuned. " + Mask(te ?? "Check its CAT settings.")); } if (lisMode != null) own.Cat.DataMode(S(c, "mode") == "varafm" || (S(c, "mode") == "packet" && N(c, "mhz") > 28), lisMode, S(c, "sb") == "LSB");
            listenAt = Label(c); Say("Listening on " + listenAt + ". Nothing is being transmitted."); if (listenEnd != null) listenEnd.Dispose(); listenEnd = new Timer(_ => { try { Unlisten(); } catch (Exception qx) { Noticed.Note(qx); } }, null, 120000, Timeout.Infinite); Changed();
        }
        static void Unlisten()
        {
            if (listenAt.Length == 0) return; listenAt = ""; if (listenEnd != null) { listenEnd.Dispose(); listenEnd = null; }
            try { if (lisOwn != null) { if (lisMode != null) lisOwn.Cat.Restore(lisMode); if (lisHome > 0) lisOwn.Tune(lisHome); } } catch (Exception qx) { Noticed.Note(qx); } finally { if (lisOwn != null) lisOwn.Free(); } Say("The radio is back where it was."); Changed();
        }
    }
}
