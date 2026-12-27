using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace FernSperre
{
    /// The history window: power on/off/restart from the Windows event log plus everything phones did.
    class VerlaufForm : Form
    {
        const int W = 880, M = 28, CW = W - 2 * M;
        readonly Func<object[], Dictionary<string, object>> call;
        readonly ListView list;
        readonly Label lblCount;
        readonly FButton[] filters;
        readonly FButton[] ranges;
        List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();
        string filter = "alle";
        int days = 30;

        static readonly string[] PowerKinds = { "an", "aus", "neustart", "schlaf", "wach", "absturz" };

        public VerlaufForm(Func<object[], Dictionary<string, object>> call)
        {
            this.call = call;
            Ui.Style(this, "FernSperre – Verlauf", W, 600);
            int y = 22;
            Ui.Label(this, "Verlauf", M, y, 300, 32, Ui.FT);
            Ui.Label(this, "Wann der PC an, aus oder neu gestartet wurde und was vom Handy aus gemacht wurde.", M, y + 34, CW, 22, Ui.FS, Ui.Dim);
            y += 70;

            filters = new[]
            {
                Ui.Button(this, "Alles", M, y, 100, Kind.Primary, (s, e) => SetFilter("alle")),
                Ui.Button(this, "An / Aus", M + 110, y, 110, Kind.Normal, (s, e) => SetFilter("power")),
                Ui.Button(this, "Handy", M + 230, y, 100, Kind.Normal, (s, e) => SetFilter("handy")),
            };
            ranges = new[]
            {
                Ui.Button(this, "7 Tage", W - M - 3 * 100 - 20, y, 100, Kind.Normal, (s, e) => SetDays(7)),
                Ui.Button(this, "30 Tage", W - M - 2 * 100 - 10, y, 100, Kind.Primary, (s, e) => SetDays(30)),
                Ui.Button(this, "90 Tage", W - M - 100, y, 100, Kind.Normal, (s, e) => SetDays(90)),
            };
            y += 36 + 14;

            list = new ListView
            {
                Left = M, Top = y, Width = CW, Height = 600 - y - 70, View = View.Details, FullRowSelect = true, MultiSelect = false,
                BackColor = Ui.Bg, ForeColor = Ui.Text, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable,
                OwnerDraw = true, HideSelection = false, Font = Ui.F
            };
            list.Columns.Add("Zeit", 140); list.Columns.Add("Ereignis", 130); list.Columns.Add("Wer", 170); list.Columns.Add("Was", CW - 140 - 130 - 170 - 4);
            list.DrawColumnHeader += DrawHeader;
            list.DrawItem += (s, e) => { };
            list.DrawSubItem += DrawRow;
            list.ShowItemToolTips = true;
            Ui.DarkScroll(list);
            Controls.Add(list);

            int fy = 600 - 50;
            lblCount = Ui.Label(this, "", M, fy + 8, 500, 22, Ui.FS, Ui.Dim);
            Ui.Button(this, "Aktualisieren", W - M - 140 - 10 - 120, fy, 140, Kind.Normal, (s, e) => LoadItems());
            Ui.Button(this, "Schließen", W - M - 120, fy, 120, Kind.Normal, (s, e) => Close());

            Shown += (s, e) => LoadItems();
        }

        void SetFilter(string f)
        {
            filter = f;
            string[] keys = { "alle", "power", "handy" };
            for (int i = 0; i < filters.Length; i++) { filters[i].Kind = keys[i] == f ? Kind.Primary : Kind.Normal; filters[i].Invalidate(); }
            Fill();
        }

        void SetDays(int d)
        {
            days = d;
            int[] keys = { 7, 30, 90 };
            for (int i = 0; i < ranges.Length; i++) { ranges[i].Kind = keys[i] == d ? Kind.Primary : Kind.Normal; ranges[i].Invalidate(); }
            LoadItems();
        }

        void LoadItems()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                var r = call(new object[] { "cmd", "verlauf", "days", days });
                if (r.Bool("ok") != true) { Ui.Info(this, r.Str("err") ?? "Fehler", true); return; }
                object o;
                items = r.TryGetValue("items", out o) && o is System.Collections.IEnumerable
                    ? ((System.Collections.IEnumerable)o).OfType<Dictionary<string, object>>().ToList()
                    : new List<Dictionary<string, object>>();
                Fill();
            }
            catch (Exception ex) { Ui.Info(this, ex.Message, true); }
            finally { Cursor = Cursors.Default; }
        }

        void Fill()
        {
            var shown = items.Where(i =>
            {
                string k = i.Str("kind");
                return filter == "alle" || (filter == "handy" ? k == "handy" : PowerKinds.Contains(k));
            }).ToList();
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var i in shown)
            {
                DateTime t;
                string when = DateTime.TryParseExact(i.Str("t"), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)
                    ? t.ToString("ddd dd.MM. HH:mm", CultureInfo.GetCultureInfo("de-DE")) : i.Str("t");
                var it = new ListViewItem(new[] { when, Label(i.Str("kind")), i.Str("who"), i.Str("text") }) { Tag = i.Str("kind"), ToolTipText = i.Str("text") };
                list.Items.Add(it);
            }
            list.EndUpdate();
            lblCount.Text = shown.Count == 0 ? "Keine Einträge in den letzten " + days + " Tagen."
                                             : shown.Count + " Einträge, letzte " + days + " Tage, neueste oben.";
        }

        static string Label(string kind)
        {
            switch (kind)
            {
                case "an": return "Eingeschaltet";
                case "aus": return "Ausgeschaltet";
                case "neustart": return "Neustart";
                case "schlaf": return "Energiesparen";
                case "wach": return "Aufgewacht";
                case "absturz": return "Nicht sauber aus";
                case "handy": return "Handy";
                default: return kind ?? "";
            }
        }

        static Color Dot(string kind)
        {
            switch (kind)
            {
                case "an": case "wach": return Color.FromArgb(80, 200, 120);
                case "aus": case "schlaf": return Ui.Dim;
                case "neustart": return Color.FromArgb(230, 180, 60);
                case "absturz": return Ui.Red;
                case "handy": return Color.FromArgb(90, 160, 240);
                default: return Ui.Mute;
            }
        }

        void DrawHeader(object s, DrawListViewColumnHeaderEventArgs e)
        {
            using (var b = new SolidBrush(Ui.Bg)) e.Graphics.FillRectangle(b, e.Bounds);
            var r = e.Bounds; r.X += 2;
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Ui.FS, r, Ui.Dim, Ui.Bg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            using (var p = new Pen(Ui.Line)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        void DrawRow(object s, DrawListViewSubItemEventArgs e)
        {
            bool sel = e.Item.Selected;
            var bg = sel ? Ui.Panel2 : Ui.Bg;
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            var r = e.Bounds; r.X += 2; r.Width -= 4;
            if (e.ColumnIndex == 1)
            {
                var c = Dot(e.Item.Tag as string);
                int d = 8;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(c)) e.Graphics.FillEllipse(b, r.X + 2, r.Y + (r.Height - d) / 2, d, d);
                r.X += 16; r.Width -= 16;
            }
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Ui.F, r, e.ColumnIndex == 3 || sel ? Ui.Text : Ui.Dim, bg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using (var p = new Pen(Ui.Line)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }
    }
}
