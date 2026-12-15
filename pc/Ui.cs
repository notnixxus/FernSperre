using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FernSperre
{
    enum Kind { Normal, Primary, Danger }

    /// Same look as the phone app: real black, chalk-white main actions, red only as a signal (locked, danger, error).
    static class Ui
    {
        public static readonly Color Bg = Color.FromArgb(0, 0, 0);
        public static readonly Color Panel = Color.FromArgb(18, 18, 18);
        public static readonly Color Panel2 = Color.FromArgb(30, 30, 30);
        public static readonly Color Line = Color.FromArgb(42, 42, 42);
        public static readonly Color Text = Color.FromArgb(236, 236, 236);
        public static readonly Color Dim = Color.FromArgb(142, 142, 142);
        public static readonly Color Mute = Color.FromArgb(77, 77, 77);
        public static readonly Color Red = Color.FromArgb(229, 56, 59);
        public static readonly Color RedDeep = Color.FromArgb(179, 25, 28);
        public static readonly Color RedLine = Color.FromArgb(74, 20, 22);
        // old names, still used in a few places
        public static Color RedLight { get { return Red; } }

        public static readonly Font F = new Font("Segoe UI", 10f);
        public static readonly Font FS = new Font("Segoe UI", 9f);
        public static readonly Font FB = new Font("Segoe UI Semibold", 10f);
        public static readonly Font FT = new Font("Segoe UI Semibold", 12.5f);
        public static readonly Font FH = new Font("Segoe UI Semibold", 18f);
        public static readonly Font FIn = new Font("Segoe UI", 11f);

        static Icon icon;
        public static Icon AppIcon()
        {
            if (icon != null) return icon;
            try { icon = Icon.ExtractAssociatedIcon(K.SelfExe); } catch { }
            return icon ?? SystemIcons.Shield;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);

        /// Black window incl. title bar (dark mode on Windows 10, black caption and border on Windows 11).
        public static void Style(Form f, string title, int w, int h)
        {
            f.Text = title;
            f.BackColor = Bg;
            f.ForeColor = Text;
            f.Font = F;
            f.ClientSize = new Size(w, h);
            f.StartPosition = FormStartPosition.CenterScreen;
            f.FormBorderStyle = FormBorderStyle.FixedSingle;
            f.MaximizeBox = false;
            f.Icon = AppIcon();
            f.AutoScaleMode = AutoScaleMode.Dpi;
            f.HandleCreated += (s, e) =>
            {
                try
                {
                    int on = 1; DwmSetWindowAttribute(f.Handle, 20, ref on, 4);   // dark title bar
                    int cap = 0x000000; DwmSetWindowAttribute(f.Handle, 35, ref cap, 4); // caption colour
                    int brd = 0x2A2A2A; DwmSetWindowAttribute(f.Handle, 34, ref brd, 4); // border colour
                    int txt = 0xECECEC; DwmSetWindowAttribute(f.Handle, 36, ref txt, 4); // caption text
                }
                catch { }
            };
        }

        /// Dark scroll bars for list and text boxes.
        public static void DarkScroll(Control c)
        {
            EventHandler apply = (s, e) => { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
            if (c.IsHandleCreated) apply(null, null); else c.HandleCreated += apply;
        }

        public static Label Label(Control parent, string text, int x, int y, int w, int h, Font font = null, Color? color = null)
        {
            var l = new Label { Text = text, Left = x, Top = y, Width = w, Height = h, Font = font ?? F, ForeColor = color ?? Text, BackColor = Color.Transparent, UseMnemonic = false };
            parent.Controls.Add(l);
            return l;
        }

        /// Height a wrapped text needs at a given width.
        public static int TextHeight(string text, Font font, int w)
        {
            return TextRenderer.MeasureText(text, font, new Size(w, 10000), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + 2;
        }

        public static Label Para(Control parent, string text, int x, int y, int w, Font font = null, Color? color = null)
        {
            font = font ?? F;
            return Label(parent, text, x, y, w, TextHeight(text, font, w), font, color);
        }

        public static FButton Button(Control parent, string text, int x, int y, int w, Kind kind, EventHandler click)
        {
            var b = new FButton { Text = text, Left = x, Top = y, Width = w, Height = 36, Kind = kind };
            if (click != null) b.Click += click;
            parent.Controls.Add(b);
            return b;
        }

        public static FButton Button(Control parent, string text, int x, int y, int w, bool primary, EventHandler click)
        {
            return Button(parent, text, x, y, w, primary ? Kind.Primary : Kind.Normal, click);
        }

        public static Toggle Check(Control parent, string text, int x, int y, int w)
        {
            var c = new Toggle { Text = text, Left = x, Top = y, Width = w, Height = 30 };
            parent.Controls.Add(c);
            return c;
        }

        public static TextBox Input(Control parent, int x, int y, int w, bool password = false)
        {
            var host = new InputHost { Left = x, Top = y, Width = w, Height = 40 };
            var t = new TextBox
            {
                BorderStyle = BorderStyle.None, BackColor = Panel, ForeColor = Text, Font = FIn,
                UseSystemPasswordChar = password, Left = 12, Width = w - 24
            };
            t.Top = (host.Height - t.PreferredHeight) / 2 + 1;
            t.Enter += (s, e) => host.Invalidate();
            t.Leave += (s, e) => host.Invalidate();
            host.Box = t;
            host.Controls.Add(t);
            host.Click += (s, e) => t.Focus();
            parent.Controls.Add(host);
            return t;
        }

        /// A hairline between groups.
        public static Control Rule(Control parent, int x, int y, int w)
        {
            var p = new Panel { Left = x, Top = y, Width = w, Height = 1, BackColor = Line };
            parent.Controls.Add(p);
            return p;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// The lock from the phone app (closed or open), drawn into a box of 120 x 140 units.
        public static void DrawLock(Graphics g, RectangleF box, Color c, bool open, bool filled)
        {
            float s = Math.Min(box.Width / 120f, box.Height / 140f);
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(box.X + (box.Width - 120 * s) / 2, box.Y + (box.Height - 140 * s) / 2);
            g.ScaleTransform(s, s);
            using (var pen = new Pen(c, 11f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var sh = new GraphicsPath())
            {
                sh.AddLine(34, 70, 34, 46);
                sh.AddArc(34, 20, 52, 52, 180, 180);
                sh.AddLine(86, 46, 86, 70);
                if (open)
                {
                    var m = new Matrix();
                    m.Translate(0, -14);
                    m.RotateAt(-24, new PointF(86, 70));
                    sh.Transform(m);
                }
                g.DrawPath(pen, sh);
            }
            using (var body = Round(new RectangleF(16, 66, 88, 68), 16))
            {
                if (filled) using (var b = new SolidBrush(c)) g.FillPath(b, body);
                else
                {
                    using (var b = new SolidBrush(Bg)) g.FillPath(b, body);
                    using (var pen = new Pen(c, 3f)) g.DrawPath(pen, body);
                }
            }
            using (var hole = new SolidBrush(filled ? Bg : c))
            {
                g.FillEllipse(hole, 53, 89, 14, 14);
                using (var stem = Round(new RectangleF(57, 99, 6, 16), 3)) g.FillPath(hole, stem);
            }
            g.Restore(st);
        }

        // ---------- dark message boxes (Windows' own are always light)
        public static void Info(IWin32Window owner, string text, bool error = false)
        {
            Dialog(owner, error ? "Das hat nicht geklappt" : "FernSperre", text, "OK", null, error ? Kind.Normal : Kind.Primary, error);
        }

        public static bool Ask(IWin32Window owner, string title, string text, string yes, bool danger = false)
        {
            return Dialog(owner, title, text, yes, "Abbrechen", danger ? Kind.Danger : Kind.Primary, false);
        }

        static bool Dialog(IWin32Window owner, string title, string text, string yes, string no, Kind yesKind, bool error)
        {
            using (var f = new Form())
            {
                const int W = 460, M = 28;
                Style(f, "FernSperre", W, 100);
                f.MinimizeBox = false;
                f.ShowInTaskbar = owner == null;
                f.TopMost = owner == null;
                if (owner != null) f.StartPosition = FormStartPosition.CenterParent;
                int y = 24;
                if (error) { Rule(f, M, y, 28).BackColor = Red; y += 14; }
                Para(f, title, M, y, W - 2 * M, FT); y += TextHeight(title, FT, W - 2 * M) + 8;
                Para(f, text, M, y, W - 2 * M, F, Dim); y += TextHeight(text, F, W - 2 * M) + 26;
                int x = W - M;
                FButton ok = null;
                if (yes != null)
                {
                    int bw = Math.Max(110, TextRenderer.MeasureText(yes, FB).Width + 36);
                    x -= bw;
                    ok = Button(f, yes, x, y, bw, yesKind, (s, e) => { f.DialogResult = DialogResult.OK; f.Close(); });
                    f.AcceptButton = ok;
                }
                if (no != null)
                {
                    int bw = Math.Max(110, TextRenderer.MeasureText(no, FB).Width + 36);
                    x -= bw + 10;
                    var cancel = Button(f, no, x, y, bw, Kind.Normal, (s, e) => { f.DialogResult = DialogResult.Cancel; f.Close(); });
                    f.CancelButton = cancel;
                    f.Shown += (s, e) => cancel.Focus(); // the safe choice has the focus
                }
                else if (ok != null) f.CancelButton = ok;
                f.ClientSize = new Size(W, y + 36 + 24);
                return (owner == null ? f.ShowDialog() : f.ShowDialog(owner)) == DialogResult.OK;
            }
        }
    }

    /// Rounded flat button: chalk-white (main action), outline (normal) or red outline (danger).
    class FButton : Button
    {
        public Kind Kind;
        bool hover, down;

        public FButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Ui.FB;
            Cursor = Cursors.Hand;
            UseMnemonic = false;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Ui.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill, border, fore;
            switch (Kind)
            {
                case Kind.Primary:
                    fill = down ? Color.FromArgb(200, 200, 200) : hover ? Color.White : Ui.Text;
                    border = fill; fore = Color.Black; break;
                case Kind.Danger:
                    fill = down ? Color.FromArgb(40, 12, 13) : hover ? Color.FromArgb(26, 8, 9) : (Parent != null ? Parent.BackColor : Ui.Bg);
                    border = hover ? Ui.RedDeep : Ui.RedLine; fore = Ui.Red; break;
                default:
                    fill = down ? Color.FromArgb(38, 38, 38) : hover ? Ui.Panel2 : (Parent != null ? Parent.BackColor : Ui.Bg);
                    border = hover ? Color.FromArgb(70, 70, 70) : Ui.Line; fore = Ui.Text; break;
            }
            if (!Enabled) { fill = Kind == Kind.Primary ? Color.FromArgb(60, 60, 60) : fill; border = Ui.Line; fore = Ui.Mute; }
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Ui.Round(r, 9))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(border)) g.DrawPath(pen, p);
            }
            if (Focused && ShowFocusCues)
                using (var p = Ui.Round(new RectangleF(3, 3, Width - 7, Height - 7), 7))
                using (var pen = new Pen(Kind == Kind.Primary ? Color.Black : Ui.Text, 1.5f) { DashStyle = DashStyle.Dot })
                    g.DrawPath(pen, p);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fore, fill,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// On/off switch instead of a checkbox. Checked = chalk-white track.
    class Toggle : CheckBox
    {
        bool hover;

        public Toggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = Ui.F;
            UseMnemonic = false;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var bg = Parent != null ? Parent.BackColor : Ui.Bg;
            g.Clear(bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            const float tw = 42, th = 24;
            float ty = (Height - th) / 2f;
            var track = new RectangleF(1, ty, tw, th);
            using (var p = Ui.Round(track, th / 2))
            {
                Color fill = Checked ? (Enabled ? Ui.Text : Ui.Mute) : (hover ? Color.FromArgb(38, 38, 38) : Ui.Panel2);
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (!Checked) using (var pen = new Pen(hover ? Color.FromArgb(80, 80, 80) : Color.FromArgb(58, 58, 58))) g.DrawPath(pen, p);
            }
            float k = th - 8;
            float kx = Checked ? track.Right - k - 4 : track.X + 4;
            using (var b = new SolidBrush(Checked ? Color.Black : Ui.Dim)) g.FillEllipse(b, kx, ty + 4, k, k);
            if (Focused && ShowFocusCues)
                using (var p = Ui.Round(new RectangleF(track.X - 0.5f, ty - 3, tw + 1, th + 6), (th + 6) / 2))
                using (var pen = new Pen(Ui.Text, 1.5f) { DashStyle = DashStyle.Dot })
                    g.DrawPath(pen, p);
            var tr = new Rectangle((int)(tw + 14), 0, Width - (int)(tw + 14), Height);
            TextRenderer.DrawText(g, Text, Font, tr, Enabled ? Ui.Text : Ui.Mute, bg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// Rounded frame around a borderless text box.
    class InputHost : Panel
    {
        public TextBox Box;

        public InputHost()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Panel;
            Cursor = Cursors.IBeam;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Ui.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 9))
            {
                using (var b = new SolidBrush(Ui.Panel)) g.FillPath(b, p);
                bool f = Box != null && Box.Focused;
                using (var pen = new Pen(f ? Ui.Dim : Ui.Line, f ? 1.5f : 1f)) g.DrawPath(pen, p);
            }
        }
    }

    /// Small lock glyph for headers.
    class LockGlyph : Control
    {
        public bool Open = true, Filled;
        public Color Color = Ui.Text;

        public LockGlyph()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.Bg);
            Ui.DrawLock(e.Graphics, new RectangleF(0, 0, Width, Height), Color, Open, Filled);
        }
    }

    /// Thin bar that runs down (pairing time left).
    class TimeBar : Control
    {
        float value = 1f;
        public float Value { get { return value; } set { this.value = Math.Max(0, Math.Min(1, value)); Invalidate(); } }
        public Color Fill = Ui.Text;

        public TimeBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ui.Line);
            using (var b = new SolidBrush(Fill)) g.FillRectangle(b, 0, 0, Width * value, Height);
        }
    }

    /// Dark tray menu.
    class DarkMenu : ToolStripProfessionalRenderer
    {
        public DarkMenu() : base(new DarkColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Ui.Text : Ui.Dim;
            base.OnRenderItemText(e);
        }

        class DarkColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Ui.Panel; } }
            public override Color ImageMarginGradientBegin { get { return Ui.Panel; } }
            public override Color ImageMarginGradientMiddle { get { return Ui.Panel; } }
            public override Color ImageMarginGradientEnd { get { return Ui.Panel; } }
            public override Color MenuBorder { get { return Ui.Line; } }
            public override Color MenuItemBorder { get { return Ui.Panel2; } }
            public override Color MenuItemSelected { get { return Ui.Panel2; } }
            public override Color MenuItemSelectedGradientBegin { get { return Ui.Panel2; } }
            public override Color MenuItemSelectedGradientEnd { get { return Ui.Panel2; } }
            public override Color MenuItemPressedGradientBegin { get { return Ui.Panel2; } }
            public override Color MenuItemPressedGradientEnd { get { return Ui.Panel2; } }
            public override Color SeparatorDark { get { return Ui.Line; } }
            public override Color SeparatorLight { get { return Ui.Panel; } }
        }
    }
}
