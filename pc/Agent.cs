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
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT val, int size);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint affinity);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);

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
                    case "windows":
                        return Json.Ok("windows", Windows().Select(w => Json.Obj("h", w.H, "title", w.Title,
                            "app", w.App, "memory", w.Memory, "minimized", w.Minimized)).ToList());
                    case "focus":
                    case "minimize":
                    case "close": return WindowOp(r.Str("op"), r.Long("h") ?? 0);
                    case "shot": return Shot(r.Long("h") ?? 0, (int)(r.Long("w") ?? 720), (int)(r.Long("q") ?? 60), r.Str("prev"));
                }
                return Json.Err("Unbekannt");
            }
            catch (Exception ex) { return Json.Err(ex.Message); }
        }

        // ---------------- apps (everything in the start menu, incl. store apps)
        public class App { public string Id, Name, Path, Digest; }
        static readonly List<App> extra = new List<App>();

        static string Digest(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var hash = SHA256.Create()) return Crypto.Hex(hash.ComputeHash(stream));
        }

        public static void ChooseApp()
        {
            using (var picker = new OpenFileDialog { Filter = "Windows-Programm (*.exe)|*.exe", CheckFileExists = true })
            {
                if (picker.ShowDialog() != DialogResult.OK) return;
                string path = picker.FileName, name = Path.GetFileNameWithoutExtension(path);
                try
                {
                    if (!Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                        new DriveInfo(Path.GetPathRoot(path)).DriveType != DriveType.Fixed ||
                        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException();
                    if (MessageBox.Show(path + Environment.NewLine + "Für alle Handys mit Programmrecht bis zum Ende der PC-Sitzung freigeben?",
                        "Programm freigeben", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    var app = new App { Id = IdOf("local:" + path), Name = name, Path = path, Digest = Digest(path) };
                    lock (extra)
                    {
                        extra.RemoveAll(x => x.Id == app.Id);
                        extra.Add(app);
                    }
                }
                catch { MessageBox.Show("Bitte eine lokale EXE auf einer Festplatte auswählen.", "FernSperre"); }
            }
        }

        public static void ClearApps() { lock (extra) extra.Clear(); }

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
                    lock (extra) list.AddRange(extra);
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
            if (app.Digest != null)
            {
                using (var file = File.OpenRead(app.Path))
                {
                    if (app.Digest != Digest(app.Path)) return Json.Err("Programm geändert. Bitte am PC neu freigeben.");
                    lock (extra)
                    {
                        if (!extra.Contains(app)) return Json.Err("Freigabe beendet.");
                        Process.Start(new ProcessStartInfo(app.Path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(app.Path) });
                    }
                }
                return Json.Ok("name",app.Name);
            }
            Process.Start(new ProcessStartInfo("explorer.exe", "\"shell:AppsFolder\\" + app.Path + "\"") { UseShellExecute = false });
            return Json.Ok("name", app.Name);
        }

        // ---------------- windows
        public class Win { public long H, Memory; public string Title, App; public bool Minimized; }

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
                long memory = 0;
                try
                {
                    using (var process = Process.GetProcessById((int)pid))
                    {
                        app = process.ProcessName;
                        memory = process.WorkingSet64 / 1048576;
                    }
                }
                catch { }
                if (app.Equals("TextInputHost", StringComparison.OrdinalIgnoreCase)) return true;
                list.Add(new Win { H = h.ToInt64(), Title = sb.ToString(), App = app, Memory = memory, Minimized = IsIconic(h) });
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

        // ---------------- live view: picture of one window, small JPEG, only when it changed
        static Dictionary<string, object> Shot(long hv, int maxW, int quality, string prev)
        {
            var w = Windows().FirstOrDefault(x => x.H == hv);
            if (w == null) return Json.Err("Fenster gibt es nicht mehr.");
            var h = new IntPtr(hv);
            if (IsIconic(h)) return Json.Ok("title", w.Title, "state", "min");
            uint aff;
            if (GetWindowDisplayAffinity(h, out aff) && aff != 0) return Json.Ok("title", w.Title, "state", "protected");
            maxW = Math.Max(240, Math.Min(1600, maxW));
            quality = Math.Max(30, Math.Min(85, quality));

            // per-monitor DPI aware for this call, so window size and picture match on scaled screens (Windows 10 1607+)
            IntPtr oldCtx = IntPtr.Zero;
            try { oldCtx = SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
            try
            {
                RECT r;
                if (!GetWindowRect(h, out r)) return Json.Err("Fenster nicht lesbar.");
                int ww = r.Right - r.Left, wh = r.Bottom - r.Top;
                if (ww <= 0 || wh <= 0 || ww > 16384 || wh > 16384) return Json.Ok("title", w.Title, "state", "min");
                using (var full = new Bitmap(ww, wh, PixelFormat.Format32bppRgb))
                {
                    using (var g = Graphics.FromImage(full))
                    {
                        IntPtr hdc = g.GetHdc();
                        bool ok;
                        try { ok = PrintWindow(h, hdc, 2 /*PW_RENDERFULLCONTENT*/); }
                        finally { g.ReleaseHdc(hdc); }
                        if (!ok) return Json.Err("Windows liefert für dieses Fenster kein Bild.");
                    }
                    // cut off the invisible resize border of Windows 10/11 windows
                    var crop = new Rectangle(0, 0, ww, wh);
                    RECT f;
                    if (DwmGetWindowAttribute(h, 9 /*DWMWA_EXTENDED_FRAME_BOUNDS*/, out f, Marshal.SizeOf(typeof(RECT))) == 0)
                    {
                        var fr = new Rectangle(f.Left - r.Left, f.Top - r.Top, f.Right - f.Left, f.Bottom - f.Top);
                        fr.Intersect(crop);
                        if (fr.Width > 16 && fr.Height > 16) crop = fr;
                    }
                    double scale = Math.Min(1.0, Math.Min((double)maxW / crop.Width, (maxW * 2.2) / crop.Height));
                    int tw = Math.Max(1, (int)Math.Round(crop.Width * scale)), th = Math.Max(1, (int)Math.Round(crop.Height * scale));
                    using (var small = new Bitmap(tw, th, PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(small))
                        {
                            g.InterpolationMode = scale < 1 ? InterpolationMode.HighQualityBilinear : InterpolationMode.NearestNeighbor;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(full, new Rectangle(0, 0, tw, th), crop, GraphicsUnit.Pixel);
                        }
                        bool dark = IsDark(small);
                        byte[] jpg = Jpeg(small, quality);
                        string id;
                        using (var sha = SHA256.Create()) id = Crypto.Hex(sha.ComputeHash(jpg)).Substring(0, 16);
                        if (id == prev) return Json.Ok("title", w.Title, "state", "same", "id", id);
                        return Json.Ok("title", w.Title, "state", dark ? "dark" : "ok", "id", id,
                                       "img", Convert.ToBase64String(jpg), "w", tw, "h", th, "ow", crop.Width, "oh", crop.Height);
                    }
                }
            }
            finally
            {
                if (oldCtx != IntPtr.Zero) try { SetThreadDpiAwarenessContext(oldCtx); } catch { }
            }
        }

        static byte[] Jpeg(Bitmap b, int quality)
        {
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using (var ep = new EncoderParameters(1))
            using (var ms = new MemoryStream())
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                b.Save(ms, codec, ep);
                return ms.ToArray();
            }
        }

        /// Locked PC or a program that hides its content: Windows hands out a black picture.
        static bool IsDark(Bitmap b)
        {
            int bright = 0, n = 0;
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < 12; x++)
                {
                    var c = b.GetPixel(Math.Min(b.Width - 1, (x * 2 + 1) * b.Width / 24), Math.Min(b.Height - 1, (y * 2 + 1) * b.Height / 24));
                    n++;
                    if (c.R + c.G + c.B > 24) bright++;
                }
            return bright == 0 && n > 0;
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
            menu.Items.Add("Programm freigeben…", null, (s,e) => AgentOps.ChooseApp());
            menu.Items.Add("Zusätzliche Programme entfernen", null, (s,e) => AgentOps.ClearApps());
            menu.Items.Add("Freigabe beenden", null, (s,e) => session.Stop());
            menu.Items.Add("Verwaltung öffnen (Admin)…", null, (s, e) => Program.OpenAdmin());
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
                            else if (req.Str("op") == "tools" || req.Str("op") == "share" || req.Str("op") == "interact")
                                res = session.Dispatch(ui, p, req);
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
        public Dictionary<string, object> AgentCall(Dictionary<string, object> req, int timeoutMs) { return AgentOps.Handle(req); }
        public void Notify(string text) { Log.W("[Hinweis] " + text); }
        public bool? Locked() { return Native.SessionLocked(Native.ConsoleSession()); }
        public string Unlock(Cred c) { return null; }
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
