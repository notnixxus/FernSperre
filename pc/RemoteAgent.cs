using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FernSperre
{
    /// Remote control inside the user's session (runs in the agent): takes pictures of one monitor, sends only
    /// the parts that changed, and performs mouse and keyboard input. It only talks to the FernSperre service
    /// over a private pipe; the service does all encryption and checks.
    ///
    /// Limits (by design): it runs with the user's normal rights, so Windows does not let it control windows
    /// of programs running as administrator, nor UAC prompts and the lock screen (secure desktop).
    sealed class RemoteAgent
    {
        // ---------------------------------------------------------------- Win32
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO ci);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int index, StringBuilder info, int len, out int needed);
        delegate bool MonitorEnumProc(IntPtr mon, IntPtr hdc, ref RECT r, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFOEX mi);

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT pt; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor, rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }

        const uint SRCCOPY = 0x00CC0020;
        const uint M_MOVE = 0x0001, M_LDOWN = 0x0002, M_LUP = 0x0004, M_RDOWN = 0x0008, M_RUP = 0x0010,
                   M_MDOWN = 0x0020, M_MUP = 0x0040, M_WHEEL = 0x0800, M_HWHEEL = 0x1000, M_VIRTUALDESK = 0x4000, M_ABSOLUTE = 0x8000;
        const uint K_EXTENDED = 0x0001, K_UP = 0x0002, K_UNICODE = 0x0004;
        static readonly IntPtr PerMonitorV2 = new IntPtr(-4);

        static void DpiAware()
        {
            try { SetThreadDpiAwarenessContext(PerMonitorV2); } catch (EntryPointNotFoundException) { }
        }

        // ---------------------------------------------------------------- start / stop (one session at a time)
        static RemoteAgent current;
        static readonly object startLock = new object();

        /// Called on the agent's service pipe. Connects to the session's private pipe and returns at once.
        public static Dictionary<string, object> Start(string pipe, string device, SynchronizationContext ui)
        {
            if (pipe == null || !Regex.IsMatch(pipe, "^FernSperre\\.Remote\\.[0-9a-f]{16}$")) return Json.Err("Ungültige Leitung.");
            device = Regex.Replace(device ?? "", @"[^\p{L}\p{N} ._\-()]", "").Trim();
            if (device.Length == 0) device = "Handy";
            new Thread(() =>
            {
                NamedPipeClientStream p = null;
                try
                {
                    p = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
                    p.Connect(5000);
                    if (!Native.PipeServerIsOurService(p.SafePipeHandle)) throw new Exception("Gegenstelle ist nicht der FernSperre-Dienst");
                    var r = new RemoteAgent(p, device, ui, false);
                    RemoteAgent old;
                    lock (startLock) { old = current; current = r; }
                    if (old != null) old.Stop();
                    r.Run();
                }
                catch { }
                finally { if (p != null) try { p.Dispose(); } catch { } }
            }) { IsBackground = true, Name = "remote" }.Start();
            return Json.Ok();
        }

        // ---------------------------------------------------------------- session
        readonly Stream s;
        readonly string device;
        readonly SynchronizationContext ui;
        readonly bool test;
        readonly object wl = new object();
        volatile bool stopped;

        // flow control: at most two pictures on their way to the phone
        readonly object creditLock = new object();
        int credit = 2;
        volatile int maxW = 1280, quality = 60, monitorWanted = -1;
        volatile bool wantFull = true;
        RemoteBanner banner;

        // what is pressed right now: released again when the session ends, nothing stays stuck
        readonly HashSet<int> keysDown = new HashSet<int>();
        readonly HashSet<int> buttonsDown = new HashSet<int>();

        class Mon { public Rectangle R; public bool Primary; }
        volatile Mon shown;

        public RemoteAgent(Stream s, string device, SynchronizationContext ui, bool test)
        {
            this.s = s; this.device = device; this.ui = ui; this.test = test;
        }

        public void Stop()
        {
            stopped = true;
            lock (creditLock) Monitor.PulseAll(creditLock);
            try { s.Dispose(); } catch { }
        }

        public void Run()
        {
            DpiAware();
            ShowBanner();
            var cap = new Thread(CaptureLoop) { IsBackground = true, Name = "remote-capture" };
            cap.Start();
            try
            {
                while (!stopped)
                {
                    var m = RM.PipeRead(s);
                    if (m == null) break;
                    Handle(m);
                }
            }
            catch { }
            finally
            {
                stopped = true;
                lock (creditLock) Monitor.PulseAll(creditLock);
                ReleaseAll();
                cap.Join(3000);
                CloseBanner();
                try { s.Dispose(); } catch { }
                lock (startLock) if (current == this) current = null;
            }
        }

        void Send(byte[] m)
        {
            try { RM.PipeWrite(s, wl, m); }
            catch { stopped = true; }
        }

        void Handle(byte[] m)
        {
            switch (m[0])
            {
                case RM.Stop:
                    stopped = true;
                    return;
                case RM.Ack:
                    if (m.Length < 8) return;
                    maxW = Math.Max(320, Math.Min(3840, RM.U16(m, 5)));
                    quality = Math.Max(20, Math.Min(90, (int)m[7]));
                    lock (creditLock) { if (credit < 2) credit++; Monitor.PulseAll(creditLock); }
                    return;
                case RM.Ctrl:
                {
                    Dictionary<string, object> c;
                    try { c = Json.Read(Encoding.UTF8.GetString(m, 1, m.Length - 1)); } catch { return; }
                    string op = c.Str("op");
                    if (op == "hello")
                    {
                        maxW = (int)Math.Max(320, Math.Min(3840, c.Long("maxW") ?? 1280));
                        quality = (int)Math.Max(20, Math.Min(90, c.Long("q") ?? 60));
                    }
                    else if (op == "monitor") monitorWanted = (int)Math.Max(-1, Math.Min(15, c.Long("i") ?? -1));
                    wantFull = true;
                    lock (creditLock) Monitor.PulseAll(creditLock);
                    return;
                }
                case RM.Mouse:
                    if (m.Length >= 12) Mouse(m[1], RM.I32(m, 2), RM.I32(m, 6), RM.I16(m, 10));
                    return;
                case RM.Key:
                    if (m.Length >= 4) Key(RM.U16(m, 1), m[3] != 0);
                    return;
                case RM.Text:
                    Type(Encoding.UTF8.GetString(m, 1, m.Length - 1));
                    return;
            }
        }

        // ---------------------------------------------------------------- monitors
        static List<Mon> Monitors()
        {
            var list = new List<Mon>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) =>
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                if (GetMonitorInfo(h, ref mi))
                    list.Add(new Mon
                    {
                        R = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom),
                        Primary = (mi.dwFlags & 1) != 0
                    });
                return true;
            }, IntPtr.Zero);
            // left to right, as they stand on the desk
            return list.OrderBy(x => x.R.Left).ThenBy(x => x.R.Top).ToList();
        }

        /// UAC prompt, Ctrl+Alt+Del screen or lock screen: Windows shows its secure desktop, which no normal program may see.
        static bool SecureDesktop()
        {
            IntPtr d = OpenInputDesktop(0, false, 0x0001 /*DESKTOP_READOBJECTS*/);
            if (d == IntPtr.Zero) return true;
            try
            {
                var sb = new StringBuilder(64);
                int need;
                return GetUserObjectInformation(d, 2 /*UOI_NAME*/, sb, sb.Capacity * 2, out need) &&
                       !sb.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseDesktop(d); }
        }

        // ---------------------------------------------------------------- pictures
        const int Tile = 64;
        static readonly ImageCodecInfo JpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

        void CaptureLoop()
        {
            DpiAware();
            Bitmap src = null, frame = null;
            int[] prev = null;
            uint no = 0;
            long lastSend = 0, lastMonCheck = 0;
            List<Mon> mons = null;
            int monIndex = -1, lastWanted = -2;
            Point lastCursor = new Point(-1, -1);
            bool secureNoted = false;
            int idle = 0;
            try
            {
                while (!stopped)
                {
                    lock (creditLock)
                        while (credit <= 0 && !stopped) Monitor.Wait(creditLock, 500);
                    if (stopped) break;
                    long wait = 60 - (K.NowMs() - lastSend); // at most ~16 pictures per second
                    if (wait > 0) Thread.Sleep((int)wait);

                    long now = K.NowMs();
                    if (mons == null || now - lastMonCheck > 2000 || monitorWanted != lastWanted)
                    {
                        var fresh = Monitors();
                        lastMonCheck = now;
                        if (fresh.Count == 0) { Thread.Sleep(500); continue; }
                        bool changed = mons == null || fresh.Count != mons.Count || monitorWanted != lastWanted ||
                                       fresh.Where((x, i) => x.R != mons[i].R).Any();
                        mons = fresh;
                        if (changed)
                        {
                            lastWanted = monitorWanted;
                            monIndex = monitorWanted >= 0 && monitorWanted < mons.Count ? monitorWanted : Math.Max(0, mons.FindIndex(x => x.Primary));
                            shown = mons[monIndex];
                            wantFull = true;
                            Send(RM.TextMsg(RM.Info, Json.Write(Json.Obj("monitors",
                                mons.Select((x, i) => Json.Obj("i", i, "w", x.R.Width, "h", x.R.Height, "primary", x.Primary)).ToList(),
                                "mon", monIndex))));
                        }
                    }

                    if (SecureDesktop())
                    {
                        if (!secureNoted)
                        {
                            secureNoted = true;
                            Send(RM.TextMsg(RM.Info, Json.Write(Json.Obj("note",
                                "Am PC ist gerade eine Windows-Sicherheitsabfrage offen (z. B. „Möchten Sie zulassen …“). Die lässt Windows nur direkt am PC bestätigen."))));
                        }
                        Thread.Sleep(400);
                        continue;
                    }
                    if (secureNoted)
                    {
                        secureNoted = false;
                        wantFull = true;
                        Send(RM.TextMsg(RM.Info, Json.Write(Json.Obj("note", ""))));
                    }

                    var m = mons[monIndex].R;
                    int sw = m.Width, sh = m.Height;
                    double scale = Math.Min(1.0, (double)maxW / sw); // the phone asks for a picture width
                    int fw = Math.Max(16, (int)Math.Round(sw * scale)), fh = Math.Max(16, (int)Math.Round(sh * scale));
                    if (src == null || src.Width != sw || src.Height != sh)
                    {
                        if (frame == src) frame = null; // was the old picture itself: gone with it
                        if (src != null) src.Dispose();
                        src = new Bitmap(sw, sh, PixelFormat.Format32bppRgb);
                        prev = null;
                    }
                    if (fw == sw && fh == sh) { if (frame != null && frame != src) frame.Dispose(); frame = src; }
                    else if (frame == null || frame == src || frame.Width != fw || frame.Height != fh)
                    {
                        if (frame != null && frame != src) frame.Dispose();
                        frame = new Bitmap(fw, fh, PixelFormat.Format32bppRgb);
                        prev = null;
                    }
                    if (prev != null && prev.Length != fw * fh) prev = null;

                    // the screen as composed by Windows
                    bool ok;
                    using (var g = Graphics.FromImage(src))
                    {
                        IntPtr dst = g.GetHdc();
                        IntPtr scr = GetDC(IntPtr.Zero);
                        try { ok = scr != IntPtr.Zero && BitBlt(dst, 0, 0, sw, sh, scr, m.Left, m.Top, SRCCOPY); }
                        finally { if (scr != IntPtr.Zero) ReleaseDC(IntPtr.Zero, scr); g.ReleaseHdc(dst); }
                    }
                    if (!ok) { Thread.Sleep(300); continue; }
                    if (frame != src)
                        using (var g = Graphics.FromImage(frame))
                        {
                            g.InterpolationMode = InterpolationMode.Bilinear;
                            g.PixelOffsetMode = PixelOffsetMode.Half;
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.DrawImage(src, new Rectangle(0, 0, fw, fh), 0, 0, sw, sh, GraphicsUnit.Pixel);
                        }

                    var cur = Pixels(frame);
                    bool full = wantFull || prev == null;
                    wantFull = false;
                    var rects = full ? new List<Rectangle> { new Rectangle(0, 0, fw, fh) } : Dirty(prev, cur, fw, fh);
                    prev = cur;

                    var ci = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
                    Point cursor = new Point(-32768, -32768);
                    if (GetCursorInfo(ref ci) && (ci.flags & 1) != 0 && m.Contains(ci.pt.X, ci.pt.Y))
                        cursor = new Point((int)((long)(ci.pt.X - m.Left) * fw / sw), (int)((long)(ci.pt.Y - m.Top) * fh / sh));
                    if (rects.Count == 0 && cursor == lastCursor)
                    {
                        Thread.Sleep(++idle > 30 ? 150 : 30); // nothing happens on screen: look less often
                        continue;
                    }
                    idle = 0;
                    lastCursor = cursor;

                    Send(FrameMsg(++no, frame, fw, fh, sw, sh, cursor, full, rects, quality));
                    lastSend = K.NowMs();
                    lock (creditLock) credit--;
                }
            }
            catch (Exception ex)
            {
                if (!stopped) Send(RM.TextMsg(RM.Info, Json.Write(Json.Obj("note", "Bildaufnahme gestoppt: " + ex.Message))));
            }
            finally
            {
                if (frame != null && frame != src) frame.Dispose();
                if (src != null) src.Dispose();
            }
        }

        static int[] Pixels(Bitmap b)
        {
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                var px = new int[b.Width * b.Height];
                if (d.Stride == b.Width * 4) Marshal.Copy(d.Scan0, px, 0, px.Length);
                else for (int y = 0; y < b.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * b.Width, b.Width);
                return px;
            }
            finally { b.UnlockBits(d); }
        }

        /// Changed 64×64 tiles, joined to runs per tile row. Mostly-changed pictures go out whole.
        static List<Rectangle> Dirty(int[] a, int[] b, int w, int h)
        {
            var list = new List<Rectangle>();
            long area = 0;
            for (int ty = 0; ty < h; ty += Tile)
            {
                int th = Math.Min(Tile, h - ty), run = -1;
                for (int tx = 0; tx <= w; tx += Tile)
                {
                    bool d = false;
                    if (tx < w)
                    {
                        int tw = Math.Min(Tile, w - tx);
                        for (int y = ty; y < ty + th && !d; y++)
                        {
                            int o = y * w + tx;
                            for (int i = 0; i < tw; i++) if (a[o + i] != b[o + i]) { d = true; break; }
                        }
                    }
                    if (d && run < 0) run = tx;
                    if (!d && run >= 0)
                    {
                        var r = new Rectangle(run, ty, Math.Min(tx, w) - run, th);
                        list.Add(r);
                        area += (long)r.Width * r.Height;
                        run = -1;
                    }
                }
            }
            if (area * 10 > (long)w * h * 6 || list.Count > 120) return new List<Rectangle> { new Rectangle(0, 0, w, h) };
            return list;
        }

        static byte[] FrameMsg(uint no, Bitmap frame, int fw, int fh, int sw, int sh, Point cursor, bool full, List<Rectangle> rects, int quality)
        {
            var ms = new MemoryStream();
            var head = new byte[1 + 4 + 2 * 6 + 1 + 2];
            head[0] = RM.Frame;
            RM.Put32(head, 1, (int)no);
            RM.Put16(head, 5, fw); RM.Put16(head, 7, fh);
            RM.Put16(head, 9, Math.Min(65535, sw)); RM.Put16(head, 11, Math.Min(65535, sh));
            RM.Put16(head, 13, cursor.X); RM.Put16(head, 15, cursor.Y);
            head[17] = (byte)(full ? 1 : 0);
            RM.Put16(head, 18, rects.Count);
            ms.Write(head, 0, head.Length);
            using (var ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                foreach (var r in rects)
                {
                    byte[] jpg;
                    using (var part = frame.Clone(r, PixelFormat.Format24bppRgb))
                    using (var js = new MemoryStream())
                    {
                        part.Save(js, JpegCodec, ep);
                        jpg = js.ToArray();
                    }
                    var rh = new byte[12];
                    RM.Put16(rh, 0, r.X); RM.Put16(rh, 2, r.Y); RM.Put16(rh, 4, r.Width); RM.Put16(rh, 6, r.Height);
                    RM.Put32(rh, 8, jpg.Length);
                    ms.Write(rh, 0, rh.Length);
                    ms.Write(jpg, 0, jpg.Length);
                }
            }
            return ms.ToArray();
        }

        // ---------------------------------------------------------------- input
        static int Size { get { return Marshal.SizeOf(typeof(INPUT)); } }

        void Mouse(int action, int x, int y, short wheel)
        {
            var mon = shown;
            if (mon == null || test || action > 8) return;
            x = Math.Max(0, Math.Min(mon.R.Width - 1, x));
            y = Math.Max(0, Math.Min(mon.R.Height - 1, y));
            int vl = GetSystemMetrics(76), vt = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
            if (vw < 2 || vh < 2) return;
            int nx = (int)Math.Round((mon.R.Left + x - vl) * 65535.0 / (vw - 1));
            int ny = (int)Math.Round((mon.R.Top + y - vt) * 65535.0 / (vh - 1));
            var list = new List<INPUT> { MouseIn(M_MOVE | M_ABSOLUTE | M_VIRTUALDESK, nx, ny, 0) };
            switch (action)
            {
                case 1: list.Add(MouseIn(M_LDOWN, 0, 0, 0)); buttonsDown.Add(1); break;
                case 2: list.Add(MouseIn(M_LUP, 0, 0, 0)); buttonsDown.Remove(1); break;
                case 3: list.Add(MouseIn(M_RDOWN, 0, 0, 0)); buttonsDown.Add(3); break;
                case 4: list.Add(MouseIn(M_RUP, 0, 0, 0)); buttonsDown.Remove(3); break;
                case 5: list.Add(MouseIn(M_MDOWN, 0, 0, 0)); buttonsDown.Add(5); break;
                case 6: list.Add(MouseIn(M_MUP, 0, 0, 0)); buttonsDown.Remove(5); break;
                case 7: list.Add(MouseIn(M_WHEEL, 0, 0, (uint)(int)wheel)); break;
                case 8: list.Add(MouseIn(M_HWHEEL, 0, 0, (uint)(int)wheel)); break;
            }
            var arr = list.ToArray();
            SendInput((uint)arr.Length, arr, Size);
        }

        static INPUT MouseIn(uint flags, int x, int y, uint data)
        {
            return new INPUT { type = 0, u = new InputUnion { mi = new MOUSEINPUT { dx = x, dy = y, mouseData = data, dwFlags = flags } } };
        }

        static bool Extended(int vk)
        {
            return (vk >= 0x21 && vk <= 0x28) || vk == 0x2C || vk == 0x2D || vk == 0x2E || vk == 0x5B || vk == 0x5C || vk == 0x5D ||
                   vk == 0x6F || vk == 0x90 || vk == 0xA3 || vk == 0xA5;
        }

        void Key(int vk, bool down)
        {
            if (test || vk <= 0 || vk > 0xFE) return;
            if (down) keysDown.Add(vk); else keysDown.Remove(vk);
            var arr = new[] { KeyIn(vk, down) };
            SendInput(1, arr, Size);
        }

        static INPUT KeyIn(int vk, bool down)
        {
            uint flags = (down ? 0 : K_UP) | (Extended(vk) ? K_EXTENDED : 0);
            return new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)MapVirtualKey((uint)vk, 0), dwFlags = flags } } };
        }

        void Type(string text)
        {
            if (test || string.IsNullOrEmpty(text)) return;
            if (text.Length > 1000) text = text.Substring(0, 1000);
            var list = new List<INPUT>();
            foreach (char c in text)
            {
                int vk = c == '\n' || c == '\r' ? 0x0D : c == '\t' ? 0x09 : c == '\b' ? 0x08 : 0;
                if (vk != 0) { list.Add(KeyIn(vk, true)); list.Add(KeyIn(vk, false)); continue; }
                if (c < 0x20) continue;
                list.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = K_UNICODE } } });
                list.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = K_UNICODE | K_UP } } });
            }
            if (list.Count > 0) SendInput((uint)list.Count, list.ToArray(), Size);
        }

        void ReleaseAll()
        {
            if (test) return;
            try
            {
                foreach (int vk in keysDown.ToList()) SendInput(1, new[] { KeyIn(vk, false) }, Size);
                keysDown.Clear();
                foreach (int b in buttonsDown.ToList())
                {
                    uint f = b == 1 ? M_LUP : b == 3 ? M_RUP : M_MUP;
                    SendInput(1, new[] { MouseIn(f, 0, 0, 0) }, Size);
                }
                buttonsDown.Clear();
            }
            catch { }
        }

        // ---------------------------------------------------------------- notice bar at the PC
        void ShowBanner()
        {
            if (ui == null) return;
            ui.Send(_ =>
            {
                try
                {
                    banner = new RemoteBanner(device);
                    banner.EndClicked += () => Send(new[] { RM.UserEnd });
                    banner.Show();
                }
                catch { banner = null; }
            }, null);
        }

        void CloseBanner()
        {
            if (ui == null) return;
            ui.Post(_ =>
            {
                try { if (banner != null) { banner.Close(); banner.Dispose(); } } catch { }
                banner = null;
            }, null);
        }
    }

    /// Always on top, never takes the focus, not in the pictures sent to the phone (Windows 10 2004+).
    sealed class RemoteBanner : Form
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);

        public event Action EndClicked;
        readonly Label text;
        readonly FButton end;

        public RemoteBanner(string device)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Ui.Panel;
            ForeColor = Ui.Text;
            Font = Ui.F;
            Text = "FernSperre – Fernsteuerung";
            int sc(int v) { return (int)Math.Round(v * DeviceDpi / 96.0); }
            var bar = new Panel { BackColor = Ui.Red, Left = 0, Top = 0, Width = sc(6), Height = sc(48) };
            Controls.Add(bar);
            text = new Label
            {
                Text = "„" + device + "“ steuert diesen PC",
                AutoSize = false, Left = sc(18), Top = 0, Height = sc(48), Width = sc(330),
                TextAlign = ContentAlignment.MiddleLeft, Font = Ui.FB, ForeColor = Ui.Text, BackColor = Ui.Panel
            };
            Controls.Add(text);
            end = Ui.Button(this, "Beenden", sc(356), sc(8), sc(110), Kind.Danger, (s, e) =>
            {
                end.Enabled = false;
                var h = EndClicked;
                if (h != null) h();
            });
            end.Height = sc(32);
            ClientSize = new Size(sc(478), sc(48));
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + sc(8));
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /*WS_EX_NOACTIVATE*/ | 0x00000080 /*WS_EX_TOOLWINDOW*/ | 0x00000008 /*WS_EX_TOPMOST*/;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { SetWindowDisplayAffinity(Handle, 0x11 /*WDA_EXCLUDEFROMCAPTURE*/); } catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Ui.Line)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }
}
