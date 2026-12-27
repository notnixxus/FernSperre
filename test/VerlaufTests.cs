using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FernSperre
{
    // History (Verlauf): reading Windows power events and the phone action file, without Windows.
    static class VerlaufTests
    {
        static int failed;

        static void Check(bool success, string name)
        {
            Console.WriteLine((success ? "OK   " : "FAIL ") + name);
            if (!success) failed++;
        }

        static readonly DateTime D = new DateTime(2026, 12, 20, 8, 0, 0);

        static Verlauf.Raw R(int min, string prov, int id, params object[] p)
        {
            var r = new Verlauf.Raw { T = D.AddMinutes(min), Provider = prov, Id = id };
            r.P.AddRange(p);
            return r;
        }

        const string KG = "Microsoft-Windows-Kernel-General", KB = "Microsoft-Windows-Kernel-Boot", KP = "Microsoft-Windows-Kernel-Power";

        static object[] Req(string type, string comment)
        {
            return new object[] { @"C:\Windows\system32\shutdown.exe (PC)", "PC", "Anderer Grund (geplant)", "0x80000000", type, comment, @"NT-AUTORITÄT\SYSTEM" };
        }

        public static int Main()
        {
            // a normal day: boot (both boot events), shutdown from the start menu, boot again
            var e = Verlauf.Interpret(new List<Verlauf.Raw>
            {
                R(0, KG, 12), R(0, KB, 27, 0u),
                R(600, "User32", 1074, @"C:\Windows\Explorer.EXE (PC)", "PC", "Kein Titel", "0x0", "Ausschalten", "", @"PC\Boss"),
                R(601, KG, 13),
                R(900, KB, 27, 1u), R(900, KG, 12),
            });
            Check(e.Count(x => x.Kind == "an") == 2, "two starts, double boot events counted once");
            Check(e[0].Text == "PC eingeschaltet", "first start is a cold start");
            Check(e.Last().Text.Contains("Schnellstart"), "boot type 1 is fast startup");
            Check(e.Any(x => x.Kind == "aus" && x.Who == @"PC\Boss" && x.Text.Contains("Explorer.EXE")), "shutdown request with user and program");
            Check(e.Any(x => x.Kind == "aus" && x.Text == "PC ausgeschaltet"), "shutdown itself");

            // restart requested from the phone (German Windows)
            e = Verlauf.Interpret(new List<Verlauf.Raw>
            {
                R(0, "User32", 1074, Req("Neu starten", "FernSperre: Pixel 8 hat einen Neustart angefordert.")),
                R(1, KG, 13), R(2, KG, 12),
            });
            Check(e[0].Kind == "neustart" && e[0].Who == "Handy" && e[0].Text.StartsWith("Pixel 8"), "phone restart recognised from comment");
            Check(e[1].Kind == "neustart" && e[2].Kind == "neustart" && e[2].Text == "PC neu gestartet", "restart: stop and start marked as restart");

            // English Windows: "restart"; afterwards a normal shutdown is not a restart any more
            e = Verlauf.Interpret(new List<Verlauf.Raw>
            {
                R(0, "User32", 1074, Req("restart", "")), R(1, KG, 13), R(2, KG, 12),
                R(100, KG, 13), R(200, KG, 12),
            });
            Check(e.Count(x => x.Kind == "neustart") == 3 && e.Last().Kind == "an" && e[e.Count - 2].Kind == "aus", "restart state is reset after the next boot");

            // crash: 41 and 6008 count once; sleep and wake; fast-startup hibernate after shutdown hidden
            e = Verlauf.Interpret(new List<Verlauf.Raw>
            {
                R(0, KG, 12), R(0, KP, 41), R(1, "EventLog", 6008),
                R(60, KP, 42, 4u), R(120, "Microsoft-Windows-Power-Troubleshooter", 1), R(120, KP, 107),
                R(300, "User32", 1074, Req("Ausschalten", "")), R(301, KP, 42, 5u), R(500, KB, 27, 1u),
                R(700, KP, 42, 5u),
            });
            Check(e.Count(x => x.Kind == "absturz") == 1, "crash reported once");
            Check(e.Count(x => x.Kind == "schlaf") == 2, "sleep listed, fast-startup hibernate after shutdown not");
            Check(e.Count(x => x.Kind == "wach") == 1, "wake reported once");
            Check(e.Any(x => x.Kind == "schlaf" && x.Text.StartsWith("Ruhezustand")), "plain hibernate listed as such");

            // phone action file
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "fsverlauf-" + Guid.NewGuid().ToString("N")));
            try
            {
                Verlauf.Init(dir.FullName);
                Verlauf.Handy("Pixel\t8", "192.168.1.5", "PC gesperrt\r\nzweite Zeile");
                Verlauf.Add(DateTime.Now.AddDays(-40), "handy", "Alt", "zu alt");
                var items = Verlauf.Read(30, false);
                Check(items.Count == 1, "old entries outside the range are left out");
                Check(items[0].Who == "Pixel 8 (192.168.1.5)" && items[0].Text == "PC gesperrt  zweite Zeile", "tabs and line breaks cannot break the file");
                Check(Verlauf.Read(60, false).Count == 2, "longer range shows the old entry");
                var file = Path.Combine(dir.FullName, "verlauf.txt");
                Check(File.ReadAllBytes(file)[0] == (byte)'2', "file is written without byte order mark");
                File.WriteAllText(file, "\uFEFF" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\thandy\tA\tmit BOM\r\n", new System.Text.UTF8Encoding(false));
                Check(Verlauf.Read(1, false).Count == 1, "a file with byte order mark (older Windows tools) is still read");
                var j = (Dictionary<string, object>)Verlauf.ToJson(items[0]);
                Check(j.Str("kind") == "handy" && j.Str("t").Length == 19, "json form");
            }
            finally { Verlauf.Init(null); try { dir.Delete(true); } catch { } }

            Console.WriteLine(failed == 0 ? "ALLE OK" : failed + " FEHLER");
            return failed == 0 ? 0 : 1;
        }
    }
}
