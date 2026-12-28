using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;

namespace FernSperre
{
    // Isolated policy tests. No real service, desktop, account or power operations.
    static class AccessTests
    {
        sealed class Host : IHost
        {
            public bool? Session = false;
            public int Delay, Calls;
            public Action DuringCall;
            public bool Test { get { return true; } }
            public bool AgentAvailable { get { return true; } }
            public bool? Locked() { return Session; }
            public void Notify(string text) { }
            public string Unlock(Cred c) { throw new NotSupportedException(); }
            public string Sleep() { throw new NotSupportedException(); }
            public string Power(string action, int delay, string comment) { Delay = delay; return null; }
            public Dictionary<string, object> AgentCall(Dictionary<string, object> req, int timeout)
            {
                Calls++;
                DuringCall?.Invoke();
                return Json.Ok("request", req, "data", "fixture");
            }
        }

        static readonly Host host = new Host();
        static readonly Core core = new Core(host);
        static Device phone;
        static int failed;

        static void Set(string[] rights = null, long end = 0, int idle = 0, long last = 0)
        {
            var data = Json.Obj("Name", "Alice", "Id", "first");
            if (rights != null) data["Rights"] = rights;
            data["GuestUntil"] = end;
            data["IdleMinutes"] = idle;
            data["LastAction"] = last;
            phone = Json.Read<Device>(Json.Write(data));
            Store.S = new State { RemoteEnabled = true, Devices = new List<Device> { phone } };
        }

        static Dictionary<string, object> Run(string cmd, params object[] fields)
        {
            var req = Json.Obj(fields);
            req["cmd"] = cmd;
            return (Dictionary<string, object>)typeof(Core).GetMethod("Exec", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(core, new object[] { phone, req, IPAddress.Loopback });
        }

        static void Check(bool success, string name)
        {
            Console.WriteLine((success ? "OK   " : "FAIL ") + name);
            if (!success) failed++;
        }

        public static int Main()
        {
            Set();
            var s = Run("status");
            Check(Run("apps").Bool("ok") == true && Run("windows").Bool("ok") == true, "legacy clients keep apps and windows");
            foreach (var gone in new[] { "tools", "share", "media", "audio", "audio-set", "sysinfo", "proc-end", "shot", "remote-open", "ask-remote" })
                Check(Run(gone, "action", "list").Bool("ok") == false, "removed command " + gone + " is refused");
            Set(new[] { "lock" });
            Check(Run("lock").Bool("ok") == true && Run("apps").Bool("ok") == false && Run("windows").Bool("ok") == false
                && Run("power", "action", "restart").Bool("ok") == false && Run("procs").Bool("ok") == false,
                "lock-only device cannot control other features");
            Set(new[] { "windows" });
            var wr = (Dictionary<string, object>)Run("windows", "deviceId", "second", "accessVersion", "forged", "deadline", long.MaxValue)["request"];
            Check(wr != null && wr.Str("deviceId") == "first" && wr.Str("accessVersion") != "forged" && wr.Long("deadline") <= K.NowMs() + 15000,
                "agent commands carry the real device, rights version and a short deadline");
            host.DuringCall = () => Store.S.RemoteEnabled = false;
            Check(!Run("windows").ContainsKey("data"), "result dropped after pause");
            Store.S.RemoteEnabled = true;
            host.DuringCall = () => Access.Invalidate();
            Check(!Run("windows").ContainsKey("data"), "result dropped after a rights change");
            host.DuringCall = null;
            Set(new[] { "lock" }, K.NowMs() - 1);
            s = Run("status");
            Check(s.Bool("remote") == false && !s.ContainsKey("wake") && Run("lock").Bool("ok") == false, "expired guest loses access");
            Set(new[] { "lock" }, 0, 5, K.NowMs() - 300000);
            Check(Run("status").Bool("remote") == false && Run("lock").Bool("ok") == false, "idle cutoff prevents revival");
            long last = K.NowMs() - 10000;
            Set(new[] { "lock" }, 0, 5, last);
            Check(Run("status").Bool("remote") == true && Json.Read(Json.Write(phone)).Long("LastAction") == last,
                "status polling cannot renew idle timeout");
            Check(Run("lock").Bool("ok") == true && Json.Read(Json.Write(phone)).Long("LastAction") > last, "action renews idle timeout");
            Store.S.Devices.Clear();
            Check(Run("lock").Bool("ok") == false, "removed device loses access");

            Set();
            Access.Guest(phone, K.NowMs(), null, 0);
            Check(phone.GuestUntil > K.NowMs() && Run("lock").Bool("ok") == true
                && Run("apps").Bool("ok") == false && Run("windows").Bool("ok") == false,
                "guest pairing starts restricted without a window of full rights");
            Check(Access.Describe(phone).Bool("active") == true, "local status identifies an active device");
            Set();
            Access.Guest(phone, K.NowMs(), new[] { "unlock", "lock", "windows" }, 2);
            Check(!Access.Granted(phone, "unlock") && Run("unlock", "pw", "x").Bool("ok") == false && Run("panic").Bool("ok") == false
                && Store.S.RemoteEnabled && phone.GuestUntil <= K.NowMs() + 2 * 3600000L + 1000,
                "guest never unlocks, cannot trigger the emergency stop and ends on time");
            Check(Run("windows").Bool("ok") == true && Run("timer", "mode", "time", "action", "sleep", "minutes", 5).Bool("ok") == false
                && Run("procs").Bool("ok") == false && Run("verlauf").Bool("ok") == false, "guest rights limit timer and history");
            Check(Run("status").Bool("guest") == true && !Run("status").ContainsKey("devices"), "guest does not see the device list");
            Set(new[] { "lock" });
            Check(Run("status").ContainsKey("devices") && Run("panic").Bool("ok") == true && !Store.S.RemoteEnabled
                && Run("lock").Bool("ok") == false, "owner phone triggers the emergency stop and access ends");
            Set(new[] { "power", "windows" });
            var wins = (Dictionary<string, object>)Run("windows")["request"];
            Check(wins != null && Access.AuthorizeAgent(wins, true) && Access.AuthorizeAgent((Dictionary<string, object>)Run("procs")["request"], true),
                "agent accepts the device's own commands");
            var other = new Dictionary<string, object>(wins); other["op"] = "launch";
            Check(!Access.AuthorizeAgent(other, false), "agent refuses an op the device may not use");
            Set(new[] { "windows" });
            Store.S.AccessVersion = "v1";
            var request = Json.Obj("op", "windows", "deviceId", "first", "accessVersion", "v1", "deadline", K.NowMs() + 20000);
            Check(Access.AuthorizeAgent(request, false), "agent accepts a fresh request");
            Access.Invalidate();
            Check(!Access.AuthorizeAgent(request, false), "old request cannot survive a pause and resume");
            request["accessVersion"] = Store.S.AccessVersion;
            request["deadline"] = K.NowMs() - 1;
            Check(!Access.AuthorizeAgent(request, false), "stale agent command denied");

            Set(new[] { "lock" });
            var v = Run("verlauf", "days", 9999);
            Check(v.Bool("ok") == true && v.Long("days") == 90, "owner phone reads the history, at most 90 days");
            Set(new string[0]);
            Check(Run("verlauf").Bool("ok") == true, "history needs no extra right, only an owner phone");
            Check(Array.IndexOf(Access.Names, "control") < 0, "remote control right is gone");

            Set();
            foreach (object bad in new object[] { 29, 7201, "60", null, 31.5 })
            {
                Check(Run("power", "action", "shutdown", "delaySec", bad).Bool("ok") == false, "reject invalid delay " + (bad ?? "null"));
                Run("power", "action", "cancel");
            }
            foreach (int delay in new[] { 30, 1800, 7200 })
            {
                Check(Run("power", "action", "shutdown", "delaySec", delay).Long("powerIn") == delay && host.Delay == delay
                    && Run("status").Long("powerIn") >= delay - 1, "schedule and report delay " + delay);
                Check(Run("power", "action", "cancel").Bool("ok") == true, "cancel timer");
            }
            return failed;
        }
    }
}
