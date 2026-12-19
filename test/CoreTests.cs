using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;

namespace FernSperre
{
    // Run in a separate process. No service, real desktop, credentials or power operations.
    static class CoreTests
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly Device Phone = new Device { Id = "test", Name = "Phone" };
        static int failures;

        sealed class Host : IHost
        {
            public bool? IsLocked = false;
            public Action DuringCapture;
            public int Captures;
            public string CancelError;
            public bool Test { get { return true; } }
            public bool AgentAvailable { get { return true; } }
            public bool? Locked() { return IsLocked; }
            public void Notify(string text) { }
            public string Unlock(Cred c) { throw new NotSupportedException(); }
            public string Power(string action, int delay, string comment)
            {
                return action == "cancel" ? CancelError : null;
            }

            public Dictionary<string, object> AgentCall(Dictionary<string, object> req, int timeout)
            {
                if (req.Str("op") == "close") return Json.Ok("title", "Private document");
                if (req.Str("op") != "shot") throw new NotSupportedException();
                Captures++;
                DuringCapture?.Invoke();
                return Json.Ok("title", "Private document", "state", "ok", "img", "frame");
            }
        }

        static Dictionary<string, object> Command(Core core, params object[] fields)
        {
            return (Dictionary<string, object>)typeof(Core).GetMethod("Exec", Private)
                .Invoke(core, new object[] { Phone, Json.Obj(fields), IPAddress.Loopback });
        }

        static void Check(bool success, string name)
        {
            Console.WriteLine((success ? "OK   " : "FAIL ") + name);
            if (!success) failures++;
        }

        static void LiveView()
        {
            var host = new Host();
            var core = new Core(host);
            var shot = new object[] { "cmd", "shot", "h", 1 };
            foreach (bool? state in new bool?[] { null, true })
            {
                host.IsLocked = state;
                var denied = Command(core, shot);
                Check(!denied.ContainsKey("img") && host.Captures == 0,
                    state == null ? "unknown session skips capture" : "locked session skips capture");
                host.Captures = 0;
            }
            host.IsLocked = false;
            host.DuringCapture = () => host.IsLocked = true;
            Check(!Command(core, shot).ContainsKey("img"), "discard a frame if the PC locks during capture");
            host.IsLocked = false;
            host.DuringCapture = () => Store.S.LiveOff = true;
            Check(!Command(core, shot).ContainsKey("img"), "discard a frame if live view is disabled");
            Store.S.LiveOff = false;
            host.DuringCapture = () => Store.S.RemoteEnabled = false;
            Check(!Command(core, shot).ContainsKey("img"), "discard a frame if access is paused");
            Store.S.RemoteEnabled = true;
            host.DuringCapture = () => Store.S.Devices.Remove(Phone);
            Check(!Command(core, shot).ContainsKey("img"), "discard a frame if pairing is revoked");
            Store.S.Devices.Add(Phone);
            host.DuringCapture = null;
            Check(Command(core, shot).Str("img") == "frame", "unlocked session returns a frame");
            Command(core, "cmd", "close", "h", 1);
            string log = Log.Tail(20);
            Check(log.Contains(Phone.Name) && !log.Contains("Private document"), "audit actions without window titles");
        }

        static void Countdown()
        {
            var host = new Host { CancelError = "timeout" };
            var core = new Core(host);
            Check(Command(core, "cmd", "power", "action", "restart").Str("power") == "restart", "schedule restart");
            Check(Command(core, "cmd", "power", "action", "cancel").Str("err") == "timeout", "report cancellation error");
            Check(Command(core, "cmd", "status").Str("power") == "restart", "keep countdown on failed cancellation");
            Check(Command(core, "cmd", "power", "action", "shutdown").Bool("ok") == false, "reject a second schedule");
            host.CancelError = null;
            Check(Command(core, "cmd", "power", "action", "cancel").Bool("ok") == true &&
                Command(core, "cmd", "status").Str("power") == null, "clear countdown on confirmed cancellation");
        }

        static void AdminStatus()
        {
            var service = new ServiceHost();
            var core = new Core(service);
            typeof(ServiceHost).GetField("core", Private).SetValue(service, core);
            object pairing = typeof(Core).GetField("pl", Private).GetValue(core);
            // Simulate confirmation holding the pairing lock while an admin refresh waits.
            var poll = new Thread(() => typeof(ServiceHost).GetMethod("AdminCmd", Private)
                .Invoke(service, new object[] { Json.Obj("cmd", "status"), "test" })) { IsBackground = true };
            lock (pairing)
            {
                poll.Start();
                bool waiting = SpinWait.SpinUntil(() => (poll.ThreadState & ThreadState.WaitSleepJoin) != 0, 5000);
                bool available = Monitor.TryEnter(Store.L, 1000);
                if (available) Monitor.Exit(Store.L);
                Check(waiting && available, "admin refresh leaves the store available during pairing");
            }
            Check(poll.Join(5000), "admin refresh completes");
        }

        public static int Main()
        {
            Store.S = new State { RemoteEnabled = true, Devices = new List<Device> { Phone } };
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            try
            {
                Log.Init(dir.FullName);
                LiveView();
                Countdown();
                AdminStatus();
            }
            finally
            {
                Log.Init(null);
                File.Delete(Path.Combine(dir.FullName, "protokoll.txt"));
                dir.Delete();
            }
            return failures;
        }
    }
}
