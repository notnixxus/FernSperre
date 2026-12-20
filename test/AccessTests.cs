using System;
using System.Collections.Generic;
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
            Check(!Access.Allowed(phone, "interact", K.NowMs()), "legacy client needs a separate interaction grant");
            Set(new[] { "interact", "windows" });
            Check(!Access.Allowed(phone, "interact", K.NowMs()), "interaction needs live permission");
            Set(new[] { "interact", "windows", "live" });
            Check(Access.Allowed(phone, "interact", K.NowMs()), "opt-in interaction");
            Store.S.LiveOff = true;
            Check(!Access.Allowed(phone, "interact", K.NowMs()), "global live stop covers interaction");
            Store.S.LiveOff = false;
            host.Session = true;
            Check(!Run("interact", "action", "request", "h", 1).ContainsKey("data"), "locked desktop rejects interaction");
            host.Session = false;
            Check(Run("interact", "action", "request", "h", 1).ContainsKey("data"), "authorized interaction reaches agent");
            Check(!Run("interact", "action", "keys", "h", 1).ContainsKey("data"), "reject arbitrary keys");
            Set();
            Check(s.Bool("tools") == false && s.Bool("share") == false && Run("apps").Bool("ok") == true,
                "legacy clients keep apps without new grants");
            Check(Run("tools", "action", "metrics").Bool("ok") == false && Run("share", "action", "list").Bool("ok") == false,
                "legacy clients cannot use tools or share");
            Set(new[] { "lock" });
            Check(Run("lock").Bool("ok") == true && Run("apps").Bool("ok") == false && Run("windows").Bool("ok") == false
                && Run("shot", "h", 1).Bool("ok") == false && Run("power", "action", "restart").Bool("ok") == false,
                "lock-only device cannot control other features");
            Set(new[] { "tools" });
            s = Run("status");
            Check(s.Bool("tools") == true && s.Bool("share") == false && Run("share", "action", "list").Bool("ok") == false,
                "tools and share have independent grants");
            Set(new[] { "tools", "share" });
            foreach (var cmd in new[] { "tools", "share" })
            {
                var res = Run(cmd, "op", "launch", "action", "list", "deviceId", "second", "deviceName", "Bob",
                    "deadline", long.MaxValue, "accessVersion", "forged", "payload", 9);
                var r = res.ContainsKey("request") ? (Dictionary<string, object>)res["request"] : null;
                Check(r != null && r.Str("op") == cmd && r.Str("deviceId") == "first" && r.Str("deviceName") == "Alice"
                    && r.Long("payload") == 9 && r.Str("action") == "list" && r.Long("deadline") <= K.NowMs() + 60000
                    && !string.IsNullOrEmpty(r.Str("accessVersion")) && r.Str("accessVersion") != "forged",
                    cmd + " preserves payload and overrides identity, action route, deadline and authorization context");
                int before = host.Calls;
                foreach (var locked in new bool?[] { null, true })
                {
                    host.Session = locked;
                    Check(Run(cmd, "action", "list").Bool("ok") == false && host.Calls == before && Run("status").Bool(cmd) == false,
                        cmd + " denied before dispatch when session is " + (locked == true ? "locked" : "unknown"));
                }
                host.Session = false;
                host.DuringCall = () => Store.S.RemoteEnabled = false;
                Check(!Run(cmd, "action", "list").ContainsKey("data"), cmd + " drops result after pause");
                Store.S.RemoteEnabled = true;
                host.DuringCall = () => host.Session = true;
                Check(!Run(cmd, "action", "list").ContainsKey("data"), cmd + " drops result after lock");
                host.Session = false;
                host.DuringCall = null;
            }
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
            Access.Guest(phone, K.NowMs());
            Check(phone.IdleMinutes == 10 && phone.GuestUntil > K.NowMs() && Run("lock").Bool("ok") == true
                && Run("apps").Bool("ok") == false && Run("tools", "action", "list").Bool("ok") == false,
                "guest pairing starts restricted without a window of full rights");
            Check(Access.Describe(phone).Bool("active") == true, "local status identifies an active device");
            Set(new[] { "share" });
            var request = (Dictionary<string, object>)Run("share", "action", "list")["request"];
            Check(Access.AuthorizeAgent(request, false) && !Access.AuthorizeAgent(request, null)
                && !Access.AuthorizeAgent(request, true), "agent authorization requires an unlocked desktop");
            Access.Invalidate();
            Check(!Access.AuthorizeAgent(request, false), "old consent cannot survive a pause and resume");
            request = (Dictionary<string, object>)Run("share", "action", "list")["request"];
            request["deadline"] = K.NowMs() - 1;
            Check(!Access.AuthorizeAgent(request, false), "stale agent command denied");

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
