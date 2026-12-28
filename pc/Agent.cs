using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FernSperre
{
    /// Things that have to happen inside the user's desktop session.
    static class AgentOps
    {
        [DllImport("user32.dll")] static extern bool LockWorkStation();
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll", SetLastError = true)] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);

        public static bool TestMode;

        public static Dictionary<string, object> Handle(Dictionary<string, object> r)
        {
            try
            {
                switch (r.Str("op"))
                {
                    case "lock":
                        if (TestMode) return Json.Ok("msg", "Test: würde sperren");
                        return LockWorkStation() ? Json.Ok() : Json.Err("Sperren fehlgeschlagen.");
                    case "apps": return Json.Ok("apps", Apps().Select(a => Json.Obj("id", a.Id, "name", a.Name)).ToList());
                    case "launch": return Launch(r.Str("id"));
                    case "windows": return Json.Ok("windows", Windows().Select(w => Json.Obj("h", w.H, "title", w.Title, "app", w.App)).ToList());
                    case "focus":
                    case "minimize":
                    case "close": return WindowOp(r.Str("op"), r.Long("h") ?? 0);
                    case "procs": return Procs.List();
                }
                return Json.Err("Unbekannt");
            }
            catch (Exception ex) { return Json.Err(ex.Message); }
        }

        // ---------------- apps (everything in the start menu, incl. store apps)
        public class App { public string Id, Name, Path; }

        static string IdOf(string path)
        {
            using (var h = SHA256.Create())
                return Crypto.Hex(h.ComputeHash(Encoding.UTF8.GetBytes(path.ToLowerInvariant()))).Substring(0, 16);
        }

        public static List<App> Apps()
        {
            List<App> result = null;
            Exception error = null;
            var t = new Thread(() =>
            {
                try
                {
                    var list = new List<App>();
                    var shellType = Type.GetTypeFromProgID("Shell.Application");
                    dynamic shell = Activator.CreateInstance(shellType);
                    dynamic folder = shell.NameSpace("shell:AppsFolder");
                    foreach (dynamic item in folder.Items())
                    {
                        string name = item.Name, path = item.Path;
                        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path)) continue;
                        string low = name.ToLowerInvariant();
                        if (low.Contains("uninstall") || low.Contains("deinstall")) continue;
                        list.Add(new App { Id = IdOf(path), Name = name, Path = path });
                    }
                    result = list.GroupBy(a => a.Id).Select(g => g.First())
                                 .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            if (!t.Join(15000)) throw new Exception("Programmliste dauert zu lange.");
            if (error != null) throw error;
            return result;
        }

        static Dictionary<string, object> Launch(string id)
        {
            var app = Apps().FirstOrDefault(a => a.Id == id);
            if (app == null) return Json.Err("Programm nicht gefunden.");
            if (TestMode) return Json.Ok("name", app.Name, "msg", "Test: würde öffnen");
            Process.Start(new ProcessStartInfo("explorer.exe", "\"shell:AppsFolder\\" + app.Path + "\"") { UseShellExecute = false });
            return Json.Ok("name", app.Name);
        }

        // ---------------- windows
        public class Win { public long H; public string Title, App; }

        public static List<Win> Windows()
        {
            var list = new List<Win>();
            uint self = (uint)Process.GetCurrentProcess().Id;
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h) || GetWindow(h, 4 /*GW_OWNER*/) != IntPtr.Zero) return true;
                if ((GetWindowLong(h, -20) & 0x80 /*WS_EX_TOOLWINDOW*/) != 0) return true;
                int cloaked;
                if (DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out cloaked, 4) == 0 && cloaked != 0) return true;
                int len = GetWindowTextLength(h);
                if (len == 0) return true;
                var sb = new StringBuilder(len + 1);
                GetWindowText(h, sb, sb.Capacity);
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == self) return true;
                string app = "";
                try { app = Process.GetProcessById((int)pid).ProcessName; } catch { }
                if (app.Equals("TextInputHost", StringComparison.OrdinalIgnoreCase)) return true;
                list.Add(new Win { H = h.ToInt64(), Title = sb.ToString(), App = app });
                return true;
            }, IntPtr.Zero);
            return list;
        }

        static Dictionary<string, object> WindowOp(string op, long hv)
        {
            var w = Windows().FirstOrDefault(x => x.H == hv);
            if (w == null) return Json.Err("Fenster gibt es nicht mehr.");
            var h = new IntPtr(hv);
            if (TestMode) return Json.Ok("title", w.Title, "msg", "Test: " + op);
            switch (op)
            {
                case "focus":
                    if (IsIconic(h)) ShowWindow(h, 9 /*SW_RESTORE*/);
                    keybd_event(0x12, 0, 0, UIntPtr.Zero);       // ALT down lets us take the foreground
                    SetForegroundWindow(h);
                    keybd_event(0x12, 0, 2, UIntPtr.Zero);       // ALT up
                    BringWindowToTop(h);
                    break;
                case "minimize":
                    ShowWindow(h, 6 /*SW_MINIMIZE*/);
                    break;
                case "close":
                    if (!PostMessage(h, 0x0010 /*WM_CLOSE*/, IntPtr.Zero, IntPtr.Zero))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == 5) return Json.Err("„" + w.Title + "“ läuft mit Adminrechten – Windows erlaubt nicht, es von hier zu schließen.");
                        return Json.Err("Schließen fehlgeschlagen (Fehler " + err + ").");
                    }
                    // tell the phone what really happened
                    for (int i = 0; i < 10; i++)
                    {
                        Thread.Sleep(200);
                        if (!IsWindow(h) || !IsWindowVisible(h)) return Json.Ok("title", w.Title, "msg", "Geschlossen");
                    }
                    return Json.Ok("title", w.Title, "msg", "Schließen angefordert – das Programm fragt am PC noch etwas (z. B. Speichern?).");
            }
            return Json.Ok("title", w.Title);
        }
    }

    /// Tray program in the user's session, started by the service. Only takes orders from the service.
    class AgentApp : ApplicationContext
    {
        readonly NotifyIcon icon;
        readonly SynchronizationContext ui;
        volatile bool quit;

        public AgentApp()
        {
            ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            var menu = new ContextMenuStrip { Renderer = new DarkMenu(), BackColor = Ui.Panel, ForeColor = Ui.Text, ShowImageMargin = false, Font = Ui.F };
            var head = new ToolStripMenuItem("FernSperre – bereit") { Enabled = false };
            menu.Items.Add(head);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Verwaltung öffnen (Admin)…", null, (s, e) => Program.OpenAdmin());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Notfall: Fernzugriff sofort stoppen", null, (s, e) => Panic()) { ForeColor = Ui.Red });
            icon = new NotifyIcon
            {
                Icon = Ui.AppIcon(),
                Text = "FernSperre",
                Visible = true,
                ContextMenuStrip = menu
            };
            icon.DoubleClick += (s, e) => Program.OpenAdmin();
            new Thread(PipeLoop) { IsBackground = true, Name = "service" }.Start();
        }

        void PipeLoop()
        {
            int failures = 0;
            while (!quit)
            {
                try
                {
                    using (var p = new NamedPipeClientStream(".", K.AgentPipe, PipeDirection.InOut, PipeOptions.Asynchronous))
                    {
                        p.Connect(3000);
                        if (!Native.PipeServerIsOurService(p.SafePipeHandle)) throw new Exception("Gegenstelle ist nicht der FernSperre-Dienst");
                        failures = 0;
                        SetText("FernSperre – verbunden");
                        while (p.IsConnected)
                        {
                            var m = Msg.Read(p, 0);
                            if (m == null) break;
                            var req = Json.Read(m);
                            Dictionary<string, object> res;
                            if (req.Str("op") == "notify")
                            {
                                string text = req.Str("text") ?? "";
                                ui.Post(_ => icon.ShowBalloonTip(6000, "FernSperre", text, ToolTipIcon.Info), null);
                                res = Json.Ok();
                            }
                            else res = AgentOps.Handle(req);
                            Msg.Write(p, Json.Write(res));
                        }
                    }
                }
                catch { }
                SetText("FernSperre – Dienst nicht erreichbar");
                if (!File.Exists(K.InstallExe) || ++failures > 200) { Exit(); return; } // uninstalled
                Thread.Sleep(3000);
            }
        }

        /// Works without admin rights and without the Verwaltung: stops all remote access at once.
        void Panic()
        {
            new Thread(() =>
            {
                string msg;
                try
                {
                    using (var p = new NamedPipeClientStream(".", K.PanicPipe, PipeDirection.InOut, PipeOptions.None))
                    {
                        p.Connect(3000);
                        if (!Native.PipeServerIsOurService(p.SafePipeHandle)) throw new Exception("Gegenstelle ist nicht der FernSperre-Dienst");
                        p.WriteByte(1);
                        p.Flush();
                        p.ReadByte();
                    }
                    msg = "Notfall-Stopp: Kein Handy kommt mehr an diesen PC. Wieder einschalten: Verwaltung öffnen, Schalter „Fernzugriff“.";
                }
                catch (Exception ex) { msg = "Notfall-Stopp fehlgeschlagen: " + ex.Message + ". Im Zweifel Netzwerkkabel ziehen bzw. WLAN ausschalten."; }
                ui.Post(_ => icon.ShowBalloonTip(10000, "FernSperre", msg, ToolTipIcon.Warning), null);
            }) { IsBackground = true }.Start();
        }

        void SetText(string t)
        {
            ui.Post(_ => { if (icon != null) icon.Text = t; }, null);
        }

        void Exit()
        {
            quit = true;
            ui.Post(_ => { icon.Visible = false; icon.Dispose(); ExitThread(); }, null);
        }
    }

    /// Console test mode: same network code, local agent, no service, no unlock.
    class TestHost : IHost
    {
        public bool Test { get { return true; } }
        public bool AgentAvailable { get { return true; } }
        public Dictionary<string, object> AgentCall(Dictionary<string, object> req, int timeoutMs)
        {
            return AgentOps.Handle(req);
        }
        public void Notify(string text) { Log.W("[Hinweis] " + text); }
        public bool? Locked() { return Native.SessionLocked(Native.ConsoleSession()); }
        public string Unlock(Cred c) { return null; }

        public string Sleep() { Log.W("[Test] würde in den Energiesparmodus gehen"); return null; }
        bool testPowerPending;
        public string Power(string action, int delaySec, string comment)
        {
            if (action == "cancel")
            {
                if (!testPowerPending) return "Es war kein Herunterfahren oder Neustart geplant.";
                testPowerPending = false;
                Log.W("[Test] würde Herunterfahren abbrechen");
                return null;
            }
            testPowerPending = true;
            Log.W("[Test] würde " + action + " in " + delaySec + " s: " + comment);
            return null;
        }
    }
}
