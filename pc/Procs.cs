using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace FernSperre
{
    /// Task manager for the phone. Runs in the agent with the user's own rights: it sees and ends only the
    /// programs of the logged-on user in this session. Programs running as administrator or as a service
    /// cannot be ended from here, on purpose; neither can parts of Windows and FernSperre itself.
    static class Procs
    {
        static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FernSperre", "explorer", "dwm", "csrss", "winlogon", "wininit", "lsass", "services", "smss", "sihost", "ctfmon",
            "fontdrvhost", "svchost", "taskhostw", "RuntimeBroker", "StartMenuExperienceHost", "ShellExperienceHost",
            "SearchHost", "SearchApp", "TextInputHost", "LockApp", "LogonUI", "smartscreen", "SecurityHealthSystray",
            "ApplicationFrameHost", "dllhost", "conhost", "audiodg", "WidgetService", "Widgets", "SystemSettings", "userinit"
        };

        static int Session { get { using (var p = Process.GetCurrentProcess()) return p.SessionId; } }

        static List<Process> Mine()
        {
            int s = Session;
            var list = new List<Process>();
            foreach (var p in Process.GetProcesses())
            {
                bool ok = false;
                try { ok = p.SessionId == s && p.Id != 0; } catch { }
                if (ok) list.Add(p); else p.Dispose();
            }
            return list;
        }

        static TimeSpan? Cpu(Process p)
        {
            try { return p.TotalProcessorTime; } catch { return null; } // elevated: not readable, and not endable either
        }

        public static Dictionary<string, object> List()
        {
            var ps = Mine();
            try
            {
                var t0 = new Dictionary<int, TimeSpan>();
                foreach (var p in ps) { var c = Cpu(p); if (c != null) t0[p.Id] = c.Value; }
                var sw = Stopwatch.StartNew();
                Thread.Sleep(600);
                double span = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
                var rows = new List<Dictionary<string, object>>();
                foreach (var g in ps.GroupBy(p => SafeName(p)).Where(g => g.Key != null))
                {
                    double cpu = 0; long mem = 0; string title = null; bool readable = false;
                    foreach (var p in g)
                    {
                        TimeSpan before;
                        var now = Cpu(p);
                        if (now != null) readable = true;
                        if (now != null && t0.TryGetValue(p.Id, out before)) cpu += (now.Value - before).TotalMilliseconds;
                        try { p.Refresh(); mem += p.WorkingSet64; } catch { }
                        if (title == null) try { var t = p.MainWindowTitle; if (!string.IsNullOrEmpty(t)) title = t; } catch { }
                    }
                    string desc = null;
                    try { desc = g.First().MainModule.FileVersionInfo.FileDescription; } catch { }
                    rows.Add(Json.Obj("name", g.Key, "desc", string.IsNullOrWhiteSpace(desc) ? null : desc.Trim(), "count", g.Count(),
                        "cpu", Math.Round(Math.Min(100, 100 * cpu / span), 1), "mem", mem, "title", title,
                        "lock", Protected.Contains(g.Key) || !readable));
                }
                var sorted = rows.OrderByDescending(r => (double)r["cpu"]).ThenByDescending(r => (long)r["mem"]).ToList();
                return Json.Ok("procs", sorted, "cores", Environment.ProcessorCount);
            }
            finally { foreach (var p in ps) p.Dispose(); }
        }

        static string SafeName(Process p)
        {
            try { return p.ProcessName; } catch { return null; }
        }

        /// Without force: ask politely (like clicking the X). With force: end at once, unsaved work is lost.
        public static Dictionary<string, object> End(string name, bool force)
        {
            if (Protected.Contains(name)) return Json.Err("„" + name + "“ gehört zu Windows oder zu FernSperre und wird hier nicht beendet.");
            var all = Mine();
            var ps = all.Where(p => string.Equals(SafeName(p), name, StringComparison.OrdinalIgnoreCase)).ToList();
            try
            {
                if (ps.Count == 0) return Json.Err("„" + name + "“ läuft nicht mehr.");
                if (AgentOps.TestMode) return Json.Ok("msg", "Test: würde „" + name + "“ " + (force ? "erzwungen " : "") + "beenden");
                int denied = 0;
                if (!force)
                {
                    bool anyWindow = false;
                    foreach (var p in ps) try { anyWindow |= p.CloseMainWindow(); } catch { }
                    if (!anyWindow)
                        return Json.Ok("left", ps.Count, "msg", "„" + name + "“ hat kein Fenster zum Schließen. „Erzwingen“ beendet es sofort – Ungespeichertes geht dabei verloren.");
                }
                else
                {
                    foreach (var p in ps)
                        try { p.Kill(); }
                        catch (Win32Exception) { denied++; }
                        catch (InvalidOperationException) { } // already gone
                }
                if (denied == ps.Count) return Json.Err("Windows erlaubt das nicht – „" + name + "“ läuft vermutlich mit Adminrechten.");
                var until = DateTime.UtcNow.AddSeconds(force ? 3 : 5);
                int left;
                do
                {
                    Thread.Sleep(250);
                    left = ps.Count(p => { try { return !p.HasExited; } catch { return false; } });
                } while (left > 0 && DateTime.UtcNow < until);
                if (left == 0) return Json.Ok("left", 0, "msg", "„" + name + "“ wurde beendet.");
                return Json.Ok("left", left, "msg", force
                    ? "„" + name + "“: " + left + " Teil(e) laufen noch (Adminrechte?)."
                    : "„" + name + "“ reagiert nicht oder fragt am PC noch etwas (Speichern?). „Erzwingen“ beendet es sofort – Ungespeichertes geht verloren.");
            }
            finally { foreach (var p in all) p.Dispose(); }
        }
    }
}
