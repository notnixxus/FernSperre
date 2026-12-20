using System;
using System.Collections.Generic;
using System.Linq;

namespace FernSperre
{
    // Callers hold Store.L when inspecting or changing the policy.
    static class Access
    {
        // what phones paired before rights existed may do; tools and share always need consent at the PC on top
        static readonly string[] Legacy = { "lock", "unlock", "power", "apps", "windows", "control", "media", "system" };
        public static readonly string[] Names = Legacy.Concat(new[] { "tools", "share" }).ToArray();

        /// Guest: chosen rights (never unlock), ends after `hours` (0 = 1 day at most, guests always end) and after 10 idle minutes.
        public static void Guest(Device d, long now, IEnumerable<string> rights, int hours)
        {
            d.Guest = true;
            d.Rights = (rights ?? Perm.GuestDefault).Where(r => r != "unlock" && Names.Contains(r)).Distinct().ToArray();
            d.GuestUntil = now + (hours > 0 ? Math.Min(hours, 24 * 90) : 24) * 3600000L;
            d.IdleMinutes = 0;
            d.LastAction = now;
        }

        public static bool Granted(Device d, string right)
        {
            if (d.Guest && right == "unlock") return false;
            return (d.Rights ?? Legacy).Contains(right);
        }

        public static long Deadline(Device d)
        {
            long end = d.GuestUntil == 0 ? long.MaxValue : d.GuestUntil;
            if (d.IdleMinutes == 0) return end;
            if (d.IdleMinutes < 0 || d.IdleMinutes > 1440 || d.LastAction <= 0) return 0;
            return Math.Min(end, d.LastAction + d.IdleMinutes * 60000L);
        }

        public static bool Available(Device d, long now)
        {
            return Store.S.RemoteEnabled && Store.S.Devices.Contains(d) && now < Deadline(d);
        }

        public static bool Allowed(Device d, string cmd, long now)
        {
            if (!Available(d, now)) return false;
            switch (cmd)
            {
                case "status": case "update-info": return true;
                case "lock": case "unlock": case "power": case "tools": case "share": return Granted(d, cmd);
                case "timer": case "timer-cancel": return Granted(d, "power");
                case "launch": case "apps": return Granted(d, "apps");
                case "windows": case "focus": case "minimize": case "close": case "proc-end": return Granted(d, "windows");
                case "remote-open": case "ask-remote": return Granted(d, "control") && Store.S.ControlOn;
                case "media": case "audio": case "audio-set": return Granted(d, "media");
                case "sysinfo": case "procs": return Granted(d, "system");
                default: return false;
            }
        }

        public static void Invalidate()
        {
            Store.S.AccessVersion = Guid.NewGuid().ToString("N");
            foreach (var d in Store.S.Devices) d.ActiveAt = 0;
        }

        public static bool AuthorizeAgent(Dictionary<string, object> req, bool? locked)
        {
            long now = K.NowMs();
            if (Store.S.AccessVersion != req.Str("accessVersion") || (req.Long("deadline") ?? 0) <= now) return false;
            string op = req.Str("op");
            if ((op == "tools" || op == "share" || op == "ask-remote") && locked != false) return false;
            var d = Store.S.Devices.FirstOrDefault(x => x.Id == req.Str("deviceId"));
            return d != null && Allowed(d, op, now);
        }

        public static Dictionary<string, object> Describe(Device d)
        {
            long now = K.NowMs();
            return Json.Obj("id", d.Id, "name", d.Name, "created", d.Created, "seen", d.LastSeen,
                "permissions", Names.ToDictionary(k => k, k => Granted(d, k)),
                "guestUntil", d.GuestUntil, "idleMinutes", d.IdleMinutes, "expired", now >= Deadline(d), "guest", d.Guest,
                "perms", Perm.Of(d), "rights", Perm.Describe(d),
                "expires", d.GuestUntil == 0 ? null : K.Local(d.GuestUntil).ToString("dd.MM. HH:mm"),
                "active", Available(d, now) && d.ActiveAt > 0 && now - d.ActiveAt < 60000);
        }

        public static Dictionary<string, object> Configure(Dictionary<string, object> r, string who)
        {
            var d = Store.S.Devices.FirstOrDefault(x => x.Id == r.Str("id"));
            if (d == null) return Json.Err("Gerät nicht gefunden.");
            object value;
            var rights = r.TryGetValue("permissions", out value) ? value as Dictionary<string, object> : null;
            long idle = r.Long("idleMinutes") ?? -1, guest = r.Long("guestMinutes") ?? -2;
            if (rights == null || Names.Any(k => !rights.Bool(k).HasValue) || idle < 0 || idle > 1440 || guest < -1 || guest > 1440)
                return Json.Err("Ungültige Berechtigungen oder Zeitangabe.");
            long now = K.NowMs();
            var previous = d.Rights;
            long previousEnd = d.GuestUntil, previousAction = d.LastAction;
            int previousIdle = d.IdleMinutes;
            d.Rights = Names.Where(k => rights.Bool(k) == true).ToArray();
            if (guest >= 0) d.GuestUntil = guest == 0 ? 0 : now + guest * 60000L;
            d.IdleMinutes = (int)idle;
            d.LastAction = now;
            Invalidate();
            try { Store.Save(); }
            catch
            {
                d.Rights = previous;
                d.GuestUntil = previousEnd;
                d.LastAction = previousAction;
                d.IdleMinutes = previousIdle;
                throw;
            }
            Log.W("Zugriffsrechte geändert für " + d.Name + " (von " + who + ")");
            return Json.Ok();
        }
    }
}
