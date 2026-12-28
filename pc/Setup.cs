using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FernSperre
{
    static class Setup
    {
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr OpenSCManager(string machine, string db, uint access);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateService(IntPtr scm, string name, string display, uint access, uint type, uint start,
            uint error, string path, string group, IntPtr tag, string deps, string user, string pw);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr OpenService(IntPtr scm, string name, uint access);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool DeleteService(IntPtr svc);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool CloseServiceHandle(IntPtr h);

        const string CpKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\" + K.CpClsid;
        const string ClsidKey = @"SOFTWARE\Classes\CLSID\" + K.CpClsid;
        // event source for the credential provider's diagnostics (no secrets, only steps and status codes)
        const string EvKey = @"SYSTEM\CurrentControlSet\Services\EventLog\Application\FernSperre";
        static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "FernSperre.lnk"); } }

        public static bool Installed
        {
            get { return File.Exists(K.InstallExe) && ServiceController.GetServices().Any(s => s.ServiceName == K.ServiceName); }
        }

        static void Run(string exe, string args)
        {
            var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true });
            p.WaitForExit(30000);
        }

        static void StopService()
        {
            try
            {
                using (var sc = new ServiceController(K.ServiceName))
                {
                    if (sc.Status != ServiceControllerStatus.Stopped)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                    }
                }
            }
            catch { }
        }

        static void KillOtherInstances()
        {
            int self = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcessesByName("FernSperre"))
            {
                try
                {
                    if (p.Id != self && K.SamePath(Native.ProcessImage((uint)p.Id), K.InstallExe)) { p.Kill(); p.WaitForExit(5000); }
                }
                catch { }
            }
        }

        static void WriteFileReplacing(string target, byte[] data)
        {
            try { File.WriteAllBytes(target, data); return; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            // in use (e.g. DLL loaded by the logon screen): swap on next restart
            var tmp = target + ".neu";
            File.WriteAllBytes(tmp, data);
            if (!Native.MoveFileEx(tmp, target, 0x1 | 0x4 /*REPLACE_EXISTING|DELAY_UNTIL_REBOOT*/)) throw new Win32Exception();
        }

        public static int Install()
        {
            try
            {
                InstallCore();
                return 0;
            }
            catch (Exception ex)
            {
                Ui.Info(null, "Installation fehlgeschlagen:\n" + ex.Message, true);
                return 1;
            }
        }

        /// Started by the service (SYSTEM, no window) from a verified download in the update folder.
        /// Same steps as Install, no dialogs; on error the previous exe is put back and started.
        public static int UpdateInstall()
        {
            Log.Init(K.DataDir);
            string result = Path.Combine(SelfUpdate.Dir, "ergebnis.txt");
            string backup = Path.Combine(SelfUpdate.Dir, "vorher.exe");
            string ver = SelfUpdate.CurrentName;
            try
            {
                if (K.SamePath(K.SelfExe, K.InstallExe)) throw new Exception("Falscher Aufruf.");
                if (!Native.IsElevatedAdmin()) throw new Exception("Adminrechte nötig.");
                Thread.Sleep(1500); // let the service finish its answer to the phone
                if (File.Exists(K.InstallExe)) File.Copy(K.InstallExe, backup, true);
                InstallCore();
                // a still locked exe is only swapped at the next restart: then say so instead of "done"
                var now = FileVersionInfo.GetVersionInfo(K.InstallExe).FileVersion;
                bool active = now == FileVersionInfo.GetVersionInfo(K.SelfExe).FileVersion;
                File.WriteAllText(result, (active ? "ok" : "neustart") + "\n" + ver);
                Log.W("PC-Update installiert: " + ver + (active ? "" : " (aktiv nach dem nächsten Neustart des PCs)"));
                return 0;
            }
            catch (Exception ex)
            {
                Log.W("PC-Update fehlgeschlagen, alte Version wird wiederhergestellt: " + ex.Message);
                try
                {
                    StopService();
                    if (File.Exists(backup)) WriteFileReplacing(K.InstallExe, File.ReadAllBytes(backup));
                    using (var sc = new ServiceController(K.ServiceName)) sc.Start();
                }
                catch (Exception ex2) { Log.W("Wiederherstellen fehlgeschlagen: " + ex2.Message); }
                try { File.WriteAllText(result, "fehler\n" + ex.Message); } catch { }
                return 1;
            }
        }

        static void InstallCore()
        {
            {
                if (!Native.IsElevatedAdmin()) throw new Exception("Adminrechte nötig.");
                StopService();
                KillOtherInstances();

                Directory.CreateDirectory(K.InstallDir);
                if (!K.SamePath(K.SelfExe, K.InstallExe)) WriteFileReplacing(K.InstallExe, File.ReadAllBytes(K.SelfExe));
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("FernSperreCP.dll"))
                {
                    var ms = new MemoryStream();
                    s.CopyTo(ms);
                    WriteFileReplacing(K.CpDll, ms.ToArray());
                }
                Store.SecureDir(K.DataDir);

                // service (LocalSystem, automatic)
                IntPtr scm = OpenSCManager(null, null, 0xF003F);
                if (scm == IntPtr.Zero) throw new Win32Exception();
                try
                {
                    IntPtr svc = OpenService(scm, K.ServiceName, 0xF01FF);
                    if (svc == IntPtr.Zero)
                    {
                        svc = CreateService(scm, K.ServiceName, "FernSperre", 0xF01FF, 0x10 /*OWN_PROCESS*/, 2 /*AUTO*/, 1,
                            "\"" + K.InstallExe + "\" /dienst", null, IntPtr.Zero, null, null, null);
                        if (svc == IntPtr.Zero) throw new Win32Exception();
                    }
                    CloseServiceHandle(svc);
                }
                finally { CloseServiceHandle(scm); }
                Run("sc.exe", "description FernSperre \"PC per gekoppeltem Handy sperren, entsperren und ausschalten\"");
                Run("sc.exe", "failure FernSperre reset= 86400 actions= restart/5000/restart/5000/restart/30000");

                // credential provider (only becomes active when the service sends credentials)
                using (var k = Registry.LocalMachine.CreateSubKey(CpKey)) k.SetValue("", "FernSperre");
                using (var k = Registry.LocalMachine.CreateSubKey(ClsidKey)) k.SetValue("", "FernSperre");
                using (var k = Registry.LocalMachine.CreateSubKey(ClsidKey + @"\InprocServer32"))
                {
                    k.SetValue("", K.CpDll);
                    k.SetValue("ThreadingModel", "Apartment");
                }
                try
                {
                    using (var k = Registry.LocalMachine.CreateSubKey(EvKey))
                    {
                        k.SetValue("EventMessageFile", Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "EventLogMessages.dll"));
                        k.SetValue("TypesSupported", 7, RegistryValueKind.DWord);
                    }
                }
                catch { }

                // firewall: only home network + Tailscale
                Run("netsh.exe", "advfirewall firewall delete rule name=\"" + K.FirewallRule + "\"");
                Run("netsh.exe", "advfirewall firewall add rule name=\"" + K.FirewallRule + "\" dir=in action=allow " +
                                 "program=\"" + K.InstallExe + "\" protocol=TCP localport=" + K.Port + " " +
                                 "remoteip=localsubnet,100.64.0.0/10,fd7a:115c:a1e0::/48 profile=any enable=yes");

                // start menu
                try
                {
                    var shellType = Type.GetTypeFromProgID("WScript.Shell");
                    dynamic sh = Activator.CreateInstance(shellType);
                    dynamic lnk = sh.CreateShortcut(Shortcut);
                    lnk.TargetPath = K.InstallExe;
                    lnk.Arguments = "/verwaltung";
                    lnk.Description = "FernSperre Verwaltung";
                    lnk.Save();
                }
                catch { }

                using (var sc = new ServiceController(K.ServiceName))
                {
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                }
            }
        }

        public static int Uninstall()
        {
            try
            {
                if (!Native.IsElevatedAdmin()) throw new Exception("Adminrechte nötig.");
                StopService();
                IntPtr scm = OpenSCManager(null, null, 0xF003F);
                if (scm != IntPtr.Zero)
                {
                    IntPtr svc = OpenService(scm, K.ServiceName, 0x10000 /*DELETE*/);
                    if (svc != IntPtr.Zero) { DeleteService(svc); CloseServiceHandle(svc); }
                    CloseServiceHandle(scm);
                }
                try { Registry.LocalMachine.DeleteSubKeyTree(CpKey, false); } catch { }
                try { Registry.LocalMachine.DeleteSubKeyTree(ClsidKey, false); } catch { }
                try { Registry.LocalMachine.DeleteSubKeyTree(EvKey, false); } catch { }
                Run("netsh.exe", "advfirewall firewall delete rule name=\"" + K.FirewallRule + "\"");
                try { File.Delete(Shortcut); } catch { }
                KillOtherInstances();
                Thread.Sleep(500);
                // secrets first: paired devices and the stored password
                try { Directory.Delete(K.DataDir, true); } catch { }
                foreach (var f in new[] { K.CpDll, K.InstallExe })
                {
                    try { File.Delete(f); }
                    catch { Native.MoveFileEx(f, null, 0x4); }
                }
                try { Directory.Delete(K.InstallDir, false); } catch { Native.MoveFileEx(K.InstallDir, null, 0x4); }
                Ui.Info(null, "FernSperre wurde entfernt: Dienst, Anmeldebaustein, Firewall-Regel, Kopplungen und Passwort.\nDie App auf dem Handy kannst du jetzt löschen.");
                return 0;
            }
            catch (Exception ex)
            {
                Ui.Info(null, "Deinstallation fehlgeschlagen:\n" + ex.Message, true);
                return 1;
            }
        }

        /// Runs this exe elevated with the given argument and waits.
        public static int RunElevated(string arg)
        {
            var psi = new ProcessStartInfo(K.SelfExe, arg) { UseShellExecute = true };
            if (!Native.IsElevatedAdmin()) psi.Verb = "runas";
            try
            {
                var p = Process.Start(psi);
                p.WaitForExit();
                return p.ExitCode;
            }
            catch (Win32Exception) { return -1; } // UAC cancelled
        }

        public static void UninstallFromUi(IWin32Window owner)
        {
            if (!Ui.Ask(owner, "FernSperre komplett entfernen?",
                    "Dienst, Anmeldebaustein, Firewall-Regel, gekoppelte Handys und das hinterlegte Passwort werden gelöscht.", "Entfernen", true)) return;
            if (K.SamePath(K.SelfExe, K.InstallExe))
            {
                // the installed exe cannot delete itself: hand over to a temporary copy and quit
                var tmp = Path.Combine(Path.GetTempPath(), "FernSperre-Entfernen.exe");
                File.Copy(K.SelfExe, tmp, true);
                Native.MoveFileEx(tmp, null, 0x4);
                var psi = new ProcessStartInfo(tmp, "/deinstallieren") { UseShellExecute = true };
                if (!Native.IsElevatedAdmin()) psi.Verb = "runas";
                try { Process.Start(psi); Application.Exit(); } catch (Win32Exception) { }
                return;
            }
            if (RunElevated("/deinstallieren") == 0) Application.Exit();
        }
    }

    class SetupForm : Form
    {
        public SetupForm()
        {
            bool inst = Setup.Installed;
            const int W = 680, M = 32, CW = W - 2 * M;
            Ui.Style(this, "FernSperre einrichten", W, 100);
            Controls.Add(new LockGlyph { Left = M, Top = 26, Width = 40, Height = 48 });
            Ui.Label(this, "FernSperre", M + 58, 20, 400, 36, Ui.FH);
            Ui.Label(this, inst ? "Ist installiert. Hier aktualisierst oder entfernst du es." : "PC per Handy sperren, entsperren und ausschalten.",
                M + 60, 56, CW - 60, 22, null, Ui.Dim);
            int y = 104;
            Ui.Rule(this, M, y, CW);
            y += 18;
            Ui.Label(this, inst ? "Installiert ist" : "Installiert wird", M, y, 300, 22, Ui.FB);
            y += 30;
            var parts = new[]
            {
                new[] { "Systemdienst", "Nimmt nur verschlüsselte Befehle von gekoppelten Handys an." },
                new[] { "Anmeldebaustein", "Nur für das Entsperren per Handy am Sperrbildschirm." },
                new[] { "Firewall-Regel", "Port " + K.Port + ", nur Heimnetz und Tailscale." },
                new[] { "Symbol im Infobereich", "Öffnet die Verwaltung." },
            };
            foreach (var p in parts)
            {
                Ui.Label(this, p[0], M, y + 8, 190, 22, Ui.FB);
                Ui.Label(this, p[1], M + 200, y + 9, CW - 200, 22, Ui.F, Ui.Dim);
                y += 40;
                Ui.Rule(this, M, y, CW);
            }
            y += 14;
            Ui.Label(this, "Windows fragt einmal nach Adminrechten.", M, y, CW, 20, Ui.FS, Ui.Dim);
            y += 40;
            int bx = W - M - 160;
            Ui.Button(this, inst ? "Aktualisieren" : "Installieren", bx, y, 160, true, (s, e) =>
            {
                Enabled = false;
                int r = Setup.RunElevated("/installieren");
                Enabled = true;
                if (r == 0)
                {
                    Ui.Info(this, "Installiert. Jetzt öffnet sich die Verwaltung – dort koppelst du dein Handy.");
                    Program.OpenAdmin();
                    Close();
                }
            });
            if (inst)
            {
                Ui.Button(this, "Verwaltung öffnen", bx - 10 - 170, y, 170, false, (s, e) => { Program.OpenAdmin(); Close(); });
                Ui.Button(this, "Deinstallieren…", M, y, 150, Kind.Danger, (s, e) => Setup.UninstallFromUi(this));
            }
            ClientSize = new System.Drawing.Size(W, y + 36 + 26);
        }
    }
}
