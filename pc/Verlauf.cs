using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FernSperre
{
    /// History: when the PC was switched on, off, restarted, put to sleep, and what phones did.
    /// Power events come from the Windows event log (so they go back further than FernSperre itself),
    /// phone actions from verlauf.txt, which the service appends to.
    static class Verlauf
    {
        static string file;
        static readonly object L = new object();
        const long MaxBytes = 1024 * 1024;
        static readonly Encoding Utf8 = new UTF8Encoding(false);

        public static void Init(string dir) { file = dir == null ? null : Path.Combine(dir, "verlauf.txt"); }

        /// One phone action. who = device name, ip may be null.
        public static void Handy(string who, string ip, string text)
        {
            Add(DateTime.Now, "handy", Clean(who) + (string.IsNullOrEmpty(ip) ? "" : " (" + ip + ")"), text);
        }

        internal static void Add(DateTime t, string kind, string who, string text)
        {
            lock (L)
            {
                if (file == null) return;
                try
                {
                    var fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > MaxBytes)
                    {
                        var lines = File.ReadAllLines(file, Utf8);
                        File.WriteAllLines(file, lines.Skip(lines.Length / 2), Utf8);
                    }
                    string line = t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\t" + kind + "\t" + Clean(who) + "\t" + Clean(text);
                    File.AppendAllText(file, line + "\r\n", Utf8);
                }
                catch { }
            }
        }

        static string Clean(string s)
        {
            return (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        public class Entry
        {
            public DateTime T;
            public string Kind;   // an, aus, neustart, schlaf, wach, absturz, handy
            public string Who;    // phone name, "Windows", user or program
            public string Text;
        }

        /// Newest first, at most the last `days` days.
        public static List<Entry> Read(int days, bool withWindows = true)
        {
            var since = DateTime.Now.AddDays(-days);
            var list = new List<Entry>();
            list.AddRange(ReadFile(since));
            if (withWindows)
            {
                try { list.AddRange(ReadWindows(days)); }
                catch (Exception ex) { list.Add(new Entry { T = DateTime.Now, Kind = "info", Who = "FernSperre", Text = "Windows-Ereignisprotokoll nicht lesbar: " + ex.Message }); }
            }
            return list.OrderByDescending(e => e.T).ToList();
        }

        static IEnumerable<Entry> ReadFile(DateTime since)
        {
            string[] lines;
            lock (L)
            {
                try { if (file == null || !File.Exists(file)) return new Entry[0]; lines = File.ReadAllLines(file, Utf8); }
                catch { return new Entry[0]; }
            }
            var res = new List<Entry>();
            foreach (var l in lines)
            {
                var p = l.Split('\t');
                DateTime t;
                if (p.Length < 4 || !DateTime.TryParseExact(p[0].TrimStart('\uFEFF'), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                if (t < since) continue;
                res.Add(new Entry { T = t, Kind = p[1], Who = p[2], Text = p[3] });
            }
            return res;
        }

        // ---------- Windows event log

        const string KGeneral = "Microsoft-Windows-Kernel-General";
        const string KBoot = "Microsoft-Windows-Kernel-Boot";
        const string KPower = "Microsoft-Windows-Kernel-Power";
        const string PTrouble = "Microsoft-Windows-Power-Troubleshooter";

        /// Raw event as far as we need it, so the interpretation can be tested without Windows.
        internal class Raw
        {
            public DateTime T;
            public string Provider;
            public int Id;
            public List<object> P = new List<object>();
            public string Str(int i) { return i < P.Count && P[i] != null ? Convert.ToString(P[i], CultureInfo.InvariantCulture) : ""; }
            public long Num(int i) { long v; return long.TryParse(Str(i), out v) ? v : -1; }
        }

        static List<Entry> ReadWindows(int days)
        {
            long ms = days * 86400000L;
            string time = "TimeCreated[timediff(@SystemTime) &lt;= " + ms + "]";
            string q =
                "<QueryList><Query Id='0' Path='System'>" +
                "<Select Path='System'>*[System[Provider[@Name='" + KGeneral + "'] and (EventID=12 or EventID=13) and " + time + "]]</Select>" +
                "<Select Path='System'>*[System[Provider[@Name='" + KBoot + "'] and EventID=27 and " + time + "]]</Select>" +
                "<Select Path='System'>*[System[Provider[@Name='" + KPower + "'] and (EventID=41 or EventID=42 or EventID=107) and " + time + "]]</Select>" +
                "<Select Path='System'>*[System[Provider[@Name='" + PTrouble + "'] and EventID=1 and " + time + "]]</Select>" +
                "<Select Path='System'>*[System[Provider[@Name='User32'] and EventID=1074 and " + time + "]]</Select>" +
                "<Select Path='System'>*[System[Provider[@Name='EventLog'] and EventID=6008 and " + time + "]]</Select>" +
                "</Query></QueryList>";
            var raws = new List<Raw>();
            using (var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, q)))
            {
                EventRecord r;
                while (raws.Count < 5000 && (r = reader.ReadEvent()) != null)
                {
                    using (r)
                    {
                        var raw = new Raw { T = r.TimeCreated ?? DateTime.MinValue, Provider = r.ProviderName, Id = r.Id };
                        try { foreach (var p in r.Properties) raw.P.Add(p.Value); } catch { }
                        raws.Add(raw);
                    }
                }
            }
            return Interpret(raws);
        }

        static bool IsRestart(string type)
        {
            // the shutdown type in event 1074 is translated by Windows: "restart", "Neu starten", ...
            string t = (type ?? "").ToLowerInvariant();
            return t.Contains("restart") || t.Contains("neu") || t.Contains("redémarr") || t.Contains("riavvi") || t.Contains("reinic");
        }

        /// Turns raw Windows events into readable entries. Oldest to newest in, any order out.
        internal static List<Entry> Interpret(List<Raw> raws)
        {
            var ev = raws.Where(r => r.T != DateTime.MinValue).OrderBy(r => r.T).ToList();
            var res = new List<Entry>();
            bool restartPending = false;   // last request before the next start was a restart
            DateTime lastBoot = DateTime.MinValue, lastReq = DateTime.MinValue;
            foreach (var r in ev)
            {
                if (r.Provider == "User32" && r.Id == 1074)
                {
                    bool restart = IsRestart(r.Str(4));
                    string proc = Path.GetFileName(r.Str(0).Split(new[] { " (" }, StringSplitOptions.None)[0]);
                    string user = r.Str(6);
                    string comment = r.Str(5);
                    restartPending = restart;
                    lastReq = r.T;
                    if (comment.StartsWith("FernSperre:", StringComparison.Ordinal))
                        res.Add(new Entry { T = r.T, Kind = restart ? "neustart" : "aus", Who = "Handy", Text = comment.Substring(11).Trim() });
                    else
                        res.Add(new Entry
                        {
                            T = r.T, Kind = restart ? "neustart" : "aus", Who = user.Length > 0 ? user : "Windows",
                            Text = (restart ? "Neustart" : "Herunterfahren") + " angefordert" + (proc.Length > 0 ? " von " + proc : "") +
                                   (r.Str(2).Length > 0 ? " – " + r.Str(2) : "")
                        });
                }
                else if (r.Provider == KGeneral && r.Id == 13)
                {
                    res.Add(new Entry { T = r.T, Kind = restartPending ? "neustart" : "aus", Who = "Windows", Text = restartPending ? "Windows beendet (Neustart)" : "PC ausgeschaltet" });
                }
                else if ((r.Provider == KBoot && r.Id == 27) || (r.Provider == KGeneral && r.Id == 12))
                {
                    // both are written at boot: count one start per two minutes
                    if (lastBoot != DateTime.MinValue && (r.T - lastBoot).TotalMinutes < 2) continue;
                    lastBoot = r.T;
                    string how = "PC eingeschaltet";
                    if (r.Provider == KBoot)
                    {
                        long type = r.Num(0);
                        if (type == 1) how = "PC eingeschaltet (Schnellstart)";
                        else if (type == 2) how = "PC aus dem Ruhezustand gestartet";
                    }
                    string kind = restartPending ? "neustart" : "an";
                    if (restartPending) how = "PC neu gestartet";
                    restartPending = false;
                    res.Add(new Entry { T = r.T, Kind = kind, Who = "Windows", Text = how });
                }
                else if ((r.Provider == KPower && r.Id == 41) || (r.Provider == "EventLog" && r.Id == 6008))
                {
                    // 41 and 6008 describe the same thing from the next boot
                    if (res.Count > 0 && res[res.Count - 1].Kind == "absturz" && (r.T - res[res.Count - 1].T).TotalMinutes < 5) continue;
                    res.Add(new Entry { T = r.T, Kind = "absturz", Who = "Windows", Text = "Vorher nicht sauber heruntergefahren (Absturz, Stromausfall oder Ausschalter gedrückt)" });
                }
                else if (r.Provider == KPower && r.Id == 42)
                {
                    long target = r.Num(0); // 4 = S3 sleep, 5 = S4 hibernate (also used by fast-startup shutdown)
                    // shutdown with fast startup: Windows hibernates right after the shutdown request, already listed
                    if (target == 5 && (r.T - lastReq).TotalMinutes < 3) continue;
                    restartPending = false;
                    res.Add(new Entry { T = r.T, Kind = "schlaf", Who = "Windows", Text = target == 5 ? "Ruhezustand (oder Herunterfahren mit Schnellstart)" : "Energiesparmodus" });
                }
                else if ((r.Provider == PTrouble && r.Id == 1) || (r.Provider == KPower && r.Id == 107))
                {
                    if ((r.T - lastBoot).TotalMinutes < 3) continue; // boot from hibernate is already counted
                    if (res.Count > 0 && res[res.Count - 1].Kind == "wach" && (r.T - res[res.Count - 1].T).TotalMinutes < 3) continue;
                    res.Add(new Entry { T = r.T, Kind = "wach", Who = "Windows", Text = "Aus dem Energiesparmodus aufgewacht" });
                }
            }
            return res;
        }

        public static object ToJson(Entry e)
        {
            return Json.Obj("t", e.T.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), "kind", e.Kind, "who", e.Who, "text", e.Text);
        }
    }
}
