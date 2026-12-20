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
                    case "proc-end": return Procs.End(r.Str("name") ?? "", r.Bool("force") == true);
                    case "media": return Audio.Key(r.Str("key"));
                    case "audio": return Audio.State();
                    case "audio-set":
                    {
                        long? v = r.Long("vol");
                        return Audio.Set(r.Str("target"), v == null ? (int?)null : (int)v.Value, r.Bool("mute"));
                    }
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
        readonly LocalSession session = new LocalSession();
        readonly SynchronizationContext ui;
        volatile bool quit;

        public AgentApp()
        {
            ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            var menu = new ContextMenuStrip { Renderer = new DarkMenu(), BackColor = Ui.Panel, ForeColor = Ui.Text, ShowImageMargin = false, Font = Ui.F };
            var head = new ToolStripMenuItem("FernSperre – Fernsteuerung bereit") { Enabled = false };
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
                            else if (req.Str("op") == "tools" || req.Str("op") == "share")
                                res = session.Dispatch(ui, p, req);
                            else if (req.Str("op") == "remote-start") res = RemoteAgent.Start(req.Str("pipe"), req.Str("device"), ui);
                            else if (req.Str("op") == "ask-remote")
                                res = ConsentForm.Ask(ui, req.Str("device") ?? "?", req.Bool("guest") == true, (int)(req.Long("seconds") ?? 20));
                            else res = AgentOps.Handle(req);
                            Msg.Write(p, Json.Write(res));
                        }
                    }
                }
                catch { }
                ui.Post(_ => session.Stop(), null);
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

    /// "May this phone control the PC?" at the PC. Without an answer it is a no; Enter and Esc mean no as well,
    /// so a key pressed by chance never lets anybody in.
    class ConsentForm : Form
    {
        int answer; // 0 none, 1 yes, 2 no
        int left;
        readonly Label countdown;
        readonly System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 1000 };

        ConsentForm(string device, bool guest, int seconds)
        {
            const int W = 470, M = 28;
            left = seconds;
            Ui.Style(this, "FernSperre – Fernsteuerung erlauben?", W, 100);
            MinimizeBox = false;
            TopMost = true;
            ShowInTaskbar = true;
            int y = 22;
            Ui.Label(this, "Fernsteuerung erlauben?", M, y, W - 2 * M, 30, Ui.FT);
            y += 38;
            var p = Ui.Para(this, "„" + device + "“" + (guest ? " (Gastzugang)" : "") + " möchte diesen PC fernsteuern: den Bildschirm sehen " +
                                  "und Maus und Tastatur bedienen.", M, y, W - 2 * M, Ui.F, Ui.Text);
            y += p.Height + 10;
            var q = Ui.Para(this, "Nur erlauben, wenn du das gerade selbst angestoßen hast oder die Person kennst. " +
                                  "Beenden kannst du jederzeit über die Leiste oben am Bildschirm.", M, y, W - 2 * M, Ui.FS, Ui.Dim);
            y += q.Height + 14;
            countdown = Ui.Label(this, "", M, y, W - 2 * M, 20, Ui.FS, Ui.Dim);
            y += 34;
            var no = Ui.Button(this, "Ablehnen", W - M - 130 - 10 - 130, y, 130, Kind.Normal, (s, e) => { answer = 2; Close(); });
            Ui.Button(this, "Erlauben", W - M - 130, y, 130, Kind.Primary, (s, e) => { answer = 1; Close(); });
            AcceptButton = no;
            CancelButton = no;
            ClientSize = new Size(W, y + 36 + 22);
            Shown += (s, e) => { no.Focus(); Activate(); };
            t.Tick += (s, e) => { if (--left <= 0) Close(); else Count(); };
            Count();
            t.Start();
            FormClosed += (s, e) => t.Dispose();
        }

        void Count() { countdown.Text = "Ohne Antwort wird in " + left + " Sekunden abgelehnt."; }

        public static Dictionary<string, object> Ask(SynchronizationContext ui, string device, bool guest, int seconds)
        {
            seconds = Math.Max(5, Math.Min(seconds, 25));
            var done = new ManualResetEventSlim();
            int result = 0;
            ConsentForm form = null;
            ui.Post(_ =>
            {
                try
                {
                    form = new ConsentForm(device, guest, seconds);
                    form.FormClosed += (s, e) => { result = form.answer; done.Set(); };
                    form.Show();
                    form.Activate();
                }
                catch { done.Set(); }
            }, null);
            if (!done.Wait((seconds + 2) * 1000))
                ui.Post(_ => { try { if (form != null) form.Close(); } catch { } }, null);
            return Json.Ok("allow", result == 1, "timeout", result == 0);
        }
    }

    /// Console test mode: same network code, local agent, no service, no unlock.
    class TestHost : IHost
    {
        public bool Test { get { return true; } }
        public bool AgentAvailable { get { return true; } }
        public Dictionary<string, object> AgentCall(Dictionary<string, object> req, int timeoutMs)
        {
            if (req.Str("op") == "ask-remote") { Log.W("[Test] Frage am PC: „" + req.Str("device") + "“ darf fernsteuern – automatisch ja"); return Json.Ok("allow", true); }
            return AgentOps.Handle(req);
        }
        public void Notify(string text) { Log.W("[Hinweis] " + text); }
        public bool? Locked() { return Native.SessionLocked(Native.ConsoleSession()); }
        public string Unlock(Cred c) { return null; }

        /// In-process agent over a private pipe: real pictures, but no mouse or keyboard input.
        public Stream RemoteAgent(string deviceName, out string err)
        {
            err = null;
            string name = K.RemotePipe + ".test." + Crypto.Hex(Crypto.Rand(8));
            var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var t = new Thread(() =>
            {
                try
                {
                    using (var c = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
                    {
                        c.Connect(5000);
                        new RemoteAgent(c, deviceName, null, true).Run();
                    }
                }
                catch (Exception ex) { Log.W("[Test] Fernsteuerung: " + ex.Message); }
            }) { IsBackground = true };
            t.Start();
            if (!server.WaitForConnectionAsync().Wait(8000)) { server.Dispose(); err = "Test-Agent meldet sich nicht."; return null; }
            return server;
        }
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
