using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace FernSperre
{
    /// Sleep timer set from the phone: shut down or put the PC to sleep
    ///  - at a time ("time": in N minutes),
    ///  - when the network has been quiet for N minutes ("net": the download is done),
    ///  - when a program has ended ("proc": the render or the installer is done).
    /// Lives in the service's memory only: a restart of the service or the PC forgets it.
    /// Shutting down goes through Windows' own 30 s warning; sleep gets the same 30 s grace period here.
    sealed class PowerTimer
    {
        public const long QuietBytesPerSec = 100 * 1024; // below this the network counts as quiet
        const int GraceSec = 30;

        readonly IHost host;
        readonly Func<string, string, string> shutdown; // (action, who) -> error or null, Core's normal path
        readonly object l = new object();
        string mode, action, proc, who;
        int minutes;
        long due, quietSince, fireAt;

        public PowerTimer(IHost host, Func<string, string, string> shutdown)
        {
            this.host = host;
            this.shutdown = shutdown;
        }

        static string What(string action) { return action == "sleep" ? "Energie sparen" : "Herunterfahren"; }

        public Dictionary<string, object> Set(string by, string m, string a, int min, string p)
        {
            if (a != "shutdown" && a != "sleep") return Json.Err("Ungültige Aktion.");
            string desc;
            long now = K.NowMs();
            switch (m)
            {
                case "time":
                    if (min < 1 || min > 24 * 60) return Json.Err("Zeit: 1 Minute bis 24 Stunden.");
                    desc = What(a) + " in " + min + " min (um " + DateTime.Now.AddMinutes(min).ToString("HH:mm") + " Uhr)";
                    break;
                case "net":
                    if (min < 1 || min > 120) return Json.Err("Ruhezeit: 1 bis 120 Minuten.");
                    desc = What(a) + ", sobald das Netzwerk " + min + " min ruhig ist";
                    break;
                case "proc":
                    if (p == null || !Regex.IsMatch(p, @"^[\w .()\-+]{1,80}$")) return Json.Err("Ungültiges Programm.");
                    if (Running(p) == false) return Json.Err("„" + p + "“ läuft gerade nicht.");
                    desc = What(a) + ", sobald „" + p + "“ beendet ist";
                    break;
                default:
                    return Json.Err("Ungültige Art.");
            }
            lock (l)
            {
                mode = m; action = a; minutes = min; proc = m == "proc" ? p : null; who = by;
                due = m == "time" ? now + min * 60000L : now;
                quietSince = 0;
                fireAt = 0;
            }
            Log.W(by + ": Timer gestellt – " + desc);
            Notify("Timer gestellt (" + by + "): " + desc + ".");
            return Json.Ok("msg", "Timer gestellt: " + desc + ".", "timer", State());
        }

        public Dictionary<string, object> Cancel(string by)
        {
            bool had;
            lock (l) { had = mode != null; mode = null; fireAt = 0; }
            if (!had) return by == null ? null : Json.Err("Es läuft kein Timer.");
            Log.W("Timer abgebrochen" + (by != null ? " (" + by + ")" : ""));
            if (by != null) Notify("Timer abgebrochen (" + by + ").");
            return Json.Ok("msg", "Timer abgebrochen.", "timer", null);
        }

        public Dictionary<string, object> State()
        {
            lock (l)
            {
                if (mode == null) return null;
                long now = K.NowMs();
                var r = Json.Obj("mode", mode, "action", action, "minutes", minutes, "proc", proc, "by", who);
                if (mode == "time") r["left"] = Math.Max(0, (due - now + 999) / 1000);
                if (mode == "net") r["quiet"] = quietSince == 0 ? 0 : (now - quietSince) / 1000;
                if (fireAt != 0) r["final"] = Math.Max(0, (fireAt - now + 999) / 1000);
                return r;
            }
        }

        /// Every few seconds from the service.
        public void Tick()
        {
            string fire = null, by = null;
            lock (l)
            {
                if (mode == null) return;
                long now = K.NowMs();
                if (fireAt != 0)
                {
                    if (now >= fireAt) { fire = action; by = who; mode = null; fireAt = 0; }
                }
                else
                {
                    bool hit = false;
                    switch (mode)
                    {
                        case "time":
                            hit = now >= due;
                            break;
                        case "net":
                            long rate = NetRate(now);
                            if (rate < 0 || rate >= QuietBytesPerSec) quietSince = 0;
                            else if (quietSince == 0) quietSince = now;
                            hit = quietSince != 0 && now - quietSince >= minutes * 60000L;
                            break;
                        case "proc":
                            hit = Running(proc) == false;
                            break;
                    }
                    if (hit)
                    {
                        if (action == "sleep")
                        {
                            fireAt = now + GraceSec * 1000L;
                            Notify("Der PC geht in " + GraceSec + " Sekunden in den Energiesparmodus (Timer von " + who + "). Abbrechen geht in der App.");
                            Log.W("Timer: Energiesparmodus in " + GraceSec + " s");
                        }
                        else { fire = action; by = who; mode = null; }
                    }
                }
            }
            if (fire == null) return;
            if (fire == "sleep")
            {
                Log.W("Timer: Energiesparmodus jetzt");
                string err = host.Sleep();
                if (err != null) { Log.W("Timer: Energiesparmodus fehlgeschlagen – " + err); Notify("Energiesparmodus fehlgeschlagen: " + err); }
            }
            else
            {
                string err = shutdown("shutdown", "Timer von " + by);
                if (err != null) { Log.W("Timer: Herunterfahren fehlgeschlagen – " + err); Notify("Herunterfahren per Timer fehlgeschlagen: " + err); }
            }
        }

        /// null = could not tell
        static bool? Running(string name)
        {
            try
            {
                var ps = Process.GetProcessesByName(name);
                bool any = ps.Length > 0;
                foreach (var p in ps) p.Dispose();
                return any;
            }
            catch { return null; }
        }

        void Notify(string text)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { host.Notify(text); } catch { } });
        }

        // ---------------- network rate for "download done": real adapters only, tunnels would count every byte twice
        static readonly Regex Virtual = new Regex("virtual|hyper-v|vethernet|vmware|virtualbox|tap-|tailscale|wintun|wireguard|loopback|bluetooth|isatap|teredo",
                                                  RegexOptions.IgnoreCase);
        long pBytes = -1, pAt;

        /// Bytes per second in and out together since the last call; -1 = not known yet.
        long NetRate(long now)
        {
            long total = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    var t = ni.NetworkInterfaceType;
                    if (t == NetworkInterfaceType.Loopback || t == NetworkInterfaceType.Tunnel) continue;
                    if (Virtual.IsMatch(ni.Description + " " + ni.Name)) continue;
                    var st = ni.GetIPStatistics();
                    total += st.BytesReceived + st.BytesSent;
                }
            }
            catch { pBytes = -1; return -1; }
            long rate = pBytes < 0 || now <= pAt ? -1 : (long)(Math.Max(0, total - pBytes) * 1000.0 / (now - pAt));
            pBytes = total; pAt = now;
            return rate;
        }
    }
}
