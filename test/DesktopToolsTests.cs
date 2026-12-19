using System;
using System.Collections;
using System.Collections.Generic;

namespace FernSperre
{
    static class DesktopToolsTests
    {
        static void Check(bool success, string name)
        {
            if (!success) throw new Exception("FAIL: " + name);
            Console.WriteLine("PASS: " + name);
        }

        static Dictionary<string, object> Request(object action)
        {
            var response = DesktopTools.Handle(Json.Obj("op", "tools", "action", action));
            return Json.Read(Json.Write(response));
        }

        static void Controls()
        {
            AgentOps.TestMode = true;
            foreach (var action in new object[] { null, false, 1, "", "start", "keys", "micUnmute", "Mute", "next\n", "slideNext;run" })
                Check(Request(action).Bool("ok") == false, "refuse " + (action ?? "null"));
            foreach (var action in new[] { "volumeUp", "volumeDown", "mute", "micMute", "playPause", "next", "prev", "slideNext", "slidePrev" })
            {
                var response = Request(action);
                Check(response.Bool("ok") == true && response.Str("msg").StartsWith("Test:"), "dry run " + action);
            }
        }

        static void Samples()
        {
            Check(DesktopTools.Cpu(30, 60, 40) == 70, "idle time is included in kernel time");
            Check(DesktopTools.Cpu(300, 300, 0) == 0, "idle");
            Check(DesktopTools.Cpu(300, 137, 163) == null, "idle exceeds kernel ticks");
            Check(DesktopTools.Cpu(0, 0, 0) == null && DesktopTools.Cpu(80, 10, 5) == null, "invalid CPU samples");
            Check(DesktopTools.Rate(1024, 4096, 1.5) == 2, "KiB per second");
            Check(DesktopTools.Rate(10, 9, 2) == null && DesktopTools.Rate(10, 20, 0) == null, "reset counters");
            var engines = new Dictionary<string, double>();
            DesktopTools.AddEngine(engines, "pid_123_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 21);
            DesktopTools.AddEngine(engines, "pid_124_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 30);
            DesktopTools.AddEngine(engines, "pid_125_luid_0x0_0x1_phys_0_eng_1_engtype_Copy", 10);
            Check(engines.Count == 2 && engines.ContainsValue(51), "GPU grouped by adapter and engine, not process");
            Check(DesktopTools.Health(0) == "Fehlerfrei" && DesktopTools.Health(1) == "Warnung" &&
                  DesktopTools.Health(2) == "Fehler" && DesktopTools.Health(5) == "Unbekannt", "disk health codes");
        }

        static void ReadOnly()
        {
            var metrics = Request("metrics");
            Check(metrics.Bool("ok") == true && metrics["cpu"] != null && metrics["ram"] != null, "live CPU and RAM");
            foreach (string key in new[] { "cpu", "gpu", "ram" })
                Check(metrics[key] == null || (Convert.ToDouble(metrics[key]) >= 0 && Convert.ToDouble(metrics[key]) <= 100), key + " range");
            Check(Convert.ToDouble(metrics["ramTotal"]) > 0 && Convert.ToDouble(metrics["ramUsed"]) <= Convert.ToDouble(metrics["ramTotal"]), "physical memory");
            Check(metrics.ContainsKey("up") && metrics.ContainsKey("down"), "network rates");
            Check(((IList)metrics["disks"]).Count > 0, "local drive list");
            Console.WriteLine("GPU available: " + (metrics["gpu"] != null));
            var sensors = Request("sensors");
            foreach (string key in new[] { "temperatures", "fans", "health" })
                Check(sensors[key] is IList, key + " count " + ((IList)sensors[key]).Count);
            var updates = Request("updates");
            Check(updates.Bool("ok") == true && updates.ContainsKey("lastSearch") && updates.ContainsKey("reboot") &&
                  updates.ContainsKey("pending") && updates["titles"] is IList, "local update status");
            Check(updates["pending"] == null ? ((IList)updates["titles"]).Count == 0 :
                updates.Long("pending") >= ((IList)updates["titles"]).Count, "pending count matches titles");
            Console.WriteLine("Available update fields: lastSearch=" + (updates["lastSearch"] != null)
                + ", pending=" + (updates["pending"] != null) + ", reboot=" + (updates["reboot"] != null));
        }

        public static int Main()
        {
            try { Controls(); Samples(); ReadOnly(); return 0; }
            catch (Exception ex) { Console.WriteLine(ex.Message); return 1; }
        }
    }
}
