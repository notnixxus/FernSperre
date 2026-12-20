using System;
using System.Collections.Generic;
using System.Linq;

namespace FernSperre
{
    // Callers hold Store.L when inspecting or changing the policy.
    static class Access
    {
        static readonly string[] Legacy = { "lock", "unlock", "power", "apps", "windows", "live" };
        public static readonly string[] Names = Legacy.Concat(new[] { "tools", "share", "interact" }).ToArray();

        public static void Guest(Device d, long now)
        {
            d.Rights = new[] { "lock" };
            d.GuestUntil = now + 30 * 60000;
            d.IdleMinutes = 10;
            d.LastAction = now;
        }

        public static bool Granted(Device d, string right)
        {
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
                case "launch": case "apps": return Granted(d, "apps");
                case "windows": case "focus": case "minimize": case "close": return Granted(d, "windows");
                case "shot": return Granted(d, "live") && !Store.S.LiveOff;
                case "interact": return Granted(d, "interact") && Granted(d, "windows") && Granted(d, "live") && !Store.S.LiveOff;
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
            if ((op == "tools" || op == "share" || op == "shot" || op == "interact") && locked != false) return false;
            var d = Store.S.Devices.FirstOrDefault(x => x.Id == req.Str("deviceId"));
            return d != null && Allowed(d, op, now);
        }

        public static Dictionary<string, object> Describe(Device d)
        {
            long now = K.NowMs();
            return Json.Obj("id", d.Id, "name", d.Name, "created", d.Created, "seen", d.LastSeen,
                "permissions", Names.ToDictionary(k => k, k => Granted(d, k)),
                "guestUntil", d.GuestUntil, "idleMinutes", d.IdleMinutes, "expired", now >= Deadline(d),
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
