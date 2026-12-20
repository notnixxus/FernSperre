using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;

// Keep in step with the GitHub release tag (v1.15.0): the self-update compares these numbers.
[assembly: System.Reflection.AssemblyProduct("FernSperre")]
[assembly: System.Reflection.AssemblyTitle("FernSperre")]
[assembly: System.Reflection.AssemblyFileVersion("1.15.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.15.0")]

namespace FernSperre
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            switch (mode)
            {
                case "/dienst":
                    ServiceBase.Run(new FernService());
                    return 0;

                case "/agent":
                {
                    bool created;
                    using (var m = new Mutex(true, @"Local\FernSperre.Agent", out created))
                    {
                        if (!created) return 0;
                        Application.EnableVisualStyles();
                        Application.Run(new AgentApp());
                    }
                    return 0;
                }

                case "/verwaltung":
                    if (!Native.IsElevatedAdmin()) { OpenAdmin(); return 0; }
                    Application.EnableVisualStyles();
                    Application.Run(new AdminForm());
                    return 0;

                case "/installieren":
                    return Setup.Install();

                case SelfUpdate.Switch:
                    return Setup.UpdateInstall();

                case "/deinstallieren":
                    return Setup.Uninstall();

                case "/testserver":
                    return TestServer(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "FernSperreTest"),
                                      args.Length > 2 ? args[2] : null);
            }

            Application.EnableVisualStyles();
            if (K.SamePath(K.SelfExe, K.InstallExe) && Setup.Installed)
            {
                if (Native.IsElevatedAdmin()) Application.Run(new AdminForm());
                else OpenAdmin();
            }
            else Application.Run(new SetupForm());
            return 0;
        }

        public static void OpenAdmin()
        {
            try
            {
                var psi = new ProcessStartInfo(File.Exists(K.InstallExe) ? K.InstallExe : K.SelfExe, "/verwaltung") { UseShellExecute = true };
                if (!Native.IsElevatedAdmin()) psi.Verb = "runas";
                Process.Start(psi);
            }
            catch (Win32Exception) { } // UAC cancelled
        }

        /// Developer test: network + protocol with a local agent, loopback only, no service, never locks.
        static int TestServer(string dir, string pin)
        {
            Directory.CreateDirectory(dir);
            Log.Console = true;
            Log.Init(dir);
            Store.Load(dir);
            AgentOps.TestMode = true;
            if (pin != null)
            {
                Store.S.UnlockEnabled = true;
                Store.S.Cred = new Cred { User = "test", Domain = ".", Sid = "S-1-0-0", PassBlob = Store.ProtectPassword("windows-test") };
                Store.SetPin(pin);
            }
            var core = new Core(new TestHost());
            core.Start(IPAddress.Loopback, K.Port + 1); // next to an installed service
            string code = core.StartPairing();
            File.WriteAllText(Path.Combine(dir, "code.txt"), code);
            Console.WriteLine("CODE " + code);
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }
    }
}
