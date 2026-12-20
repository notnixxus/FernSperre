using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FernSperre
{
    /// Talks to the service over the admin pipe (only reachable with an elevated token).
    class AdminClient : IDisposable
    {
        readonly NamedPipeClientStream p;

        public AdminClient()
        {
            p = new NamedPipeClientStream(".", K.AdminPipe, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            p.Connect(3000);
            if (!Native.PipeServerIsOurService(p.SafePipeHandle))
            {
                p.Dispose();
                throw new Exception("Die Gegenstelle ist nicht der echte FernSperre-Dienst. Abgebrochen.");
            }
        }

        public Dictionary<string, object> Call(params object[] kv)
        {
            Msg.Write(p, Json.Write(Json.Obj(kv)));
            var r = Msg.Read(p, 30000);
            if (r == null) throw new Exception("Dienst antwortet nicht.");
            return Json.Read(r);
        }

        public void Dispose() { p.Dispose(); }
    }

    class AdminForm : Form
    {
        const int W = 720, M = 32, CW = W - 2 * M;

        AdminClient client;
        Func<object[], Dictionary<string, object>> call; // the service (or a preview)
        readonly LockGlyph glyph;
        readonly Label lblState, lblAddr, lblAddrWhere, lblAddrHint, lblCredState, lblPinState, lblUnlockNote, lblEmpty;
        readonly Toggle chkRemote, chkUnlock, chkLive;
        readonly FButton btnRevoke, btnCred, btnCredDel, btnPin, btnAccess;
        readonly ListView devs;
        readonly TextBox log;
        List<string> addrs = new List<string>();
        bool loading;

        public AdminForm()
        {
            Ui.Style(this, "FernSperre – Verwaltung", W, 820);

            // ---------- header: lock + name + one sentence about the state, remote access switch on the right
            glyph = new LockGlyph { Left = M, Top = 26, Width = 40, Height = 48 };
            Controls.Add(glyph);
            Ui.Label(this, "FernSperre", M + 58, 20, 240, 36, Ui.FH);
            Ui.Button(this, "Alle pausieren", W - M - 330, 16, 160, Kind.Danger,
                (s, e) => Do(() => Call("cmd", "pause-all")));
            lblState = Ui.Label(this, "", M + 60, 56, 440, 22, null, Ui.Dim);
            chkRemote = Ui.Check(this, "Fernzugriff", W - M - 150, 34, 150);
            chkRemote.CheckedChanged += (s, e) => { if (!loading) Do(() => Call("cmd", "set", "remote", chkRemote.Checked)); };

            int y = 104;
            Ui.Rule(this, M, y, CW);

            // ---------- addresses
            y += 18;
            Ui.Label(this, "Erreichbar unter", M, y, 300, 22, Ui.FB);
            y += 28;
            lblAddr = Ui.Label(this, "", M, y, 150, 46);
            lblAddrWhere = Ui.Label(this, "", M + 150, y, CW - 150, 46, null, Ui.Dim);
            y += 48;
            lblAddrHint = Ui.Label(this, "", M, y, CW, 20, Ui.FS, Ui.Dim);
            y += 34;
            Ui.Rule(this, M, y, CW);

            // ---------- paired phones
            y += 18;
            Ui.Label(this, "Handys", M, y + 7, 120, 22, Ui.FB);
            btnAccess = Ui.Button(this, "Rechte…", M + 128, y, 100, Kind.Normal, (s, e) => EditAccess());
            btnRevoke = Ui.Button(this, "Entfernen", M + 236, y, 110, Kind.Danger, (s, e) => Revoke());
            Ui.Button(this, "Gast (30 min)", M + 354, y, 144, Kind.Normal, (s, e) => Pair(true));
            Ui.Button(this, "Handy koppeln", W - M - 150, y, 150, Kind.Primary, (s, e) => Pair(false));
            btnAccess.Enabled = btnRevoke.Enabled = false;
            y += 48;
            devs = new ListView
            {
                Left = M, Top = y, Width = CW, Height = 118, View = View.Details, FullRowSelect = true, MultiSelect = false,
                BackColor = Ui.Bg, ForeColor = Ui.Text, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable,
                OwnerDraw = true, HideSelection = false, Font = Ui.F
            };
            devs.Columns.Add("Name", 174); devs.Columns.Add("Zugriff", 128);
            devs.Columns.Add("Gekoppelt", 166); devs.Columns.Add("Zuletzt verbunden", 164);
            devs.DrawColumnHeader += DrawHeader;
            devs.DrawItem += (s, e) => { };
            devs.DrawSubItem += DrawRow;
            devs.SelectedIndexChanged += (s, e) => btnAccess.Enabled = btnRevoke.Enabled = devs.SelectedItems.Count > 0;
            devs.DoubleClick += (s, e) => EditAccess();
            Controls.Add(devs);
            lblEmpty = Ui.Label(this, "Noch kein Handy gekoppelt. Klicke auf „Handy koppeln“ und folge den Schritten.", M, y + 40, CW, 22, null, Ui.Dim);
            lblEmpty.BackColor = Ui.Bg;
            lblEmpty.BringToFront();
            y += 118 + 16;
            Ui.Rule(this, M, y, CW);

            // ---------- unlock by phone: two requirements as rows, the switch on the right
            y += 18;
            Ui.Label(this, "Entsperren per Handy", M, y + 4, 300, 22, Ui.FB);
            chkUnlock = Ui.Check(this, "Erlaubt", W - M - 150, y, 150);
            chkUnlock.CheckedChanged += (s, e) => { if (!loading) Do(() => Call("cmd", "set", "unlock", chkUnlock.Checked)); };
            y += 40;
            Ui.Label(this, "Windows-Passwort", M, y + 6, 300, 22, Ui.FB);
            lblCredState = Ui.Label(this, "", M, y + 28, 380, 20, Ui.FS, Ui.Dim);
            btnCred = Ui.Button(this, "Hinterlegen…", W - M - 140, y + 8, 140, Kind.Normal, (s, e) => SetCred());
            btnCredDel = Ui.Button(this, "Löschen", W - M - 140 - 10 - 100, y + 8, 100, Kind.Danger, (s, e) =>
            {
                if (Ui.Ask(this, "Windows-Passwort löschen?", "Entsperren per Handy geht danach nicht mehr, bis du es neu hinterlegst.", "Löschen", true))
                    Do(() => Call("cmd", "clear-cred"));
            });
            y += 56;
            Ui.Rule(this, M, y, CW);
            Ui.Label(this, "Entsperr-Passwort", M, y + 6, 300, 22, Ui.FB);
            lblPinState = Ui.Label(this, "", M, y + 28, 380, 20, Ui.FS, Ui.Dim);
            btnPin = Ui.Button(this, "Festlegen…", W - M - 140, y + 8, 140, Kind.Normal, (s, e) => SetPin());
            y += 56;
            Ui.Rule(this, M, y, CW);
            y += 10;
            lblUnlockNote = Ui.Label(this, "", M, y, CW, 20, Ui.FS, Ui.Dim);
            y += 34;
            Ui.Rule(this, M, y, CW);

            // ---------- live picture of windows
            y += 18;
            Ui.Label(this, "Live-Ansicht von Fenstern", M, y + 4, 400, 22, Ui.FB);
            chkLive = Ui.Check(this, "Erlaubt", W - M - 150, y, 150);
            chkLive.CheckedChanged += (s, e) => { if (!loading) Do(() => Call("cmd", "set", "live", chkLive.Checked)); };
            Ui.Label(this, "Das Handy kann sich ein offenes Fenster als Bild ansehen. Du bekommst dabei hier am PC einen Hinweis.", M, y + 32, CW, 20, Ui.FS, Ui.Dim);
            y += 64;
            Ui.Rule(this, M, y, CW);

            // ---------- log
            y += 18;
            Ui.Label(this, "Protokoll", M, y, 300, 22, Ui.FB);
            Ui.Label(this, "neueste oben", M + 90, y + 2, 200, 20, Ui.FS, Ui.Dim);
            y += 30;
            var logHost = new Panel { Left = M, Top = y, Width = CW, Height = 104, BackColor = Ui.Panel, Padding = new Padding(12, 8, 4, 8) };
            log = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                BackColor = Ui.Panel, ForeColor = Ui.Dim, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f), TabStop = false
            };
            Ui.DarkScroll(log);
            logHost.Controls.Add(log);
            Controls.Add(logHost);
            y += 104 + 22;

            // ---------- footer
            Ui.Button(this, "Deinstallieren…", M, y, 150, Kind.Danger, (s, e) => Setup.UninstallFromUi(this));
            Ui.Button(this, "Aktualisieren", W - M - 140, y, 140, Kind.Normal, (s, e) => Reload());
            ClientSize = new Size(W, y + 36 + 26);

            Shown += (s, e) =>
            {
                try
                {
                    if (call == null) { client = new AdminClient(); call = client.Call; }
                    Reload();
                }
                catch (Exception ex) { Ui.Info(this, "Verbindung zum FernSperre-Dienst fehlgeschlagen:\n" + ex.Message, true); Close(); }
            };
            var refresh = new Timer { Interval = 5000 };
            refresh.Tick += (s, e) => { if (client != null && Enabled && Visible && !loading) Reload(true); };
            refresh.Start();
            FormClosed += (s, e) => { refresh.Dispose(); if (client != null) client.Dispose(); };
        }

        Dictionary<string, object> Call(params object[] kv) { return call(kv); }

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
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, e.ColumnIndex == 0 ? Ui.FB : Ui.F, r, e.ColumnIndex == 0 || sel ? Ui.Text : Ui.Dim, bg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using (var p = new Pen(Ui.Line)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        void Do(Func<Dictionary<string, object>> f)
        {
            try
            {
                var r = f();
                if (r.Bool("ok") != true) Ui.Info(this, r.Str("err") ?? "Fehler", true);
            }
            catch (Exception ex) { Ui.Info(this, ex.Message, true); }
            Reload();
        }

        static string Ip(string a) { int i = a.IndexOf("  ("); return i < 0 ? a : a.Substring(0, i); }
        static string Where(string a) { int i = a.IndexOf("  ("); return i < 0 ? "" : a.Substring(i + 3).TrimEnd(')'); }

        void Reload(bool periodic = false)
        {
            try
            {
                var s = Call("cmd", "status");
                loading = true;
                bool remote = s.Bool("remote") == true, agent = s.Bool("agent") == true;
                chkRemote.Checked = remote;
                chkUnlock.Checked = s.Bool("unlock") == true;
                chkLive.Checked = s.Bool("live") != false;
                loading = false;

                glyph.Color = remote ? Ui.Text : Ui.Mute;
                glyph.Invalidate();
                lblState.Text = !remote ? "Pausiert. Gerade kann kein Handy auf diesen PC zugreifen."
                              : agent ? "Bereit. Gekoppelte Handys können sich verbinden."
                              : "Dienst läuft, das Hintergrundprogramm startet noch.";

                addrs = ((ArrayList)s["addresses"]).Cast<string>().ToList();
                lblAddr.Width = addrs.Count == 0 ? CW : 150;
                lblAddr.Text = addrs.Count == 0 ? "Keine Netzwerkadresse gefunden. Ist der PC mit dem Netzwerk verbunden?"
                             : string.Join("\n", addrs.Take(2).Select(Ip));
                lblAddrWhere.Text = string.Join("\n", addrs.Take(2).Select(Where));
                lblAddrHint.Text = "Port " + s.Long("port") +
                                   (addrs.Any(a => a.Contains("Tailscale")) ? ", nur Heimnetz und Tailscale."
                                                                            : ". Für unterwegs: Tailscale auf PC und Handy installieren (siehe Anleitung).");

                string cred = s.Str("cred");
                bool pin = s.Bool("pin") == true;
                lblCredState.Text = cred == null ? "Noch nicht hinterlegt" : "Hinterlegt für " + cred.TrimStart('\\');
                btnCred.Text = cred == null ? "Hinterlegen…" : "Ändern…";
                btnCredDel.Visible = cred != null;
                lblPinState.Text = pin ? "Festgelegt. Die App fragt es vor jedem Entsperren ab." : "Noch nicht festgelegt";
                btnPin.Text = pin ? "Ändern…" : "Festlegen…";
                lblUnlockNote.Text = cred != null && pin ? "Beides ist eingerichtet. Mit dem Schalter oben rechts erlaubst oder sperrst du das Entsperren per Handy."
                                                         : "Zum Entsperren per Handy braucht es beides: Windows-Passwort und Entsperr-Passwort.";

                string selected = devs.SelectedItems.Count > 0 ? (string)devs.SelectedItems[0].Tag : null;
                int top = devs.TopItem == null ? 0 : devs.TopItem.Index;
                devs.BeginUpdate();
                devs.Items.Clear();
                foreach (Dictionary<string, object> d in (ArrayList)s["devices"])
                {
                    bool guest = d.Long("guestUntil") > 0;
                    string state = !remote ? "Pausiert" : d.Bool("expired") == true ? "Abgelaufen"
                        : d.Bool("active") == true ? (guest ? "Gast aktiv" : "Aktiv")
                        : guest ? "Gast" : "Bereit";
                    var item = devs.Items.Add(new ListViewItem(new[] { d.Str("name"), state, d.Str("created"), d.Str("seen") ?? "–" })
                        { Tag = d.Str("id") });
                    if (selected == d.Str("id")) item.Selected = true;
                }
                devs.EndUpdate();
                if (top > 0 && top < devs.Items.Count) devs.TopItem = devs.Items[top];
                lblEmpty.Visible = devs.Items.Count == 0;
                btnAccess.Enabled = btnRevoke.Enabled = devs.SelectedItems.Count > 0;
                if (!periodic) log.Text = Call("cmd", "log").Str("text");
            }
            catch (Exception ex)
            {
                loading = false;
                if (periodic) lblState.Text = "Dienst nicht erreichbar. Anzeige veraltet.";
                else Ui.Info(this, ex.Message, true);
            }
        }

        void Revoke()
        {
            if (devs.SelectedItems.Count == 0) { Ui.Info(this, "Erst ein Handy in der Liste auswählen."); return; }
            var it = devs.SelectedItems[0];
            if (Ui.Ask(this, "„" + it.Text + "“ entfernen?", "Das Handy hat danach keinen Zugriff mehr. Zum erneuten Verbinden musst du es neu koppeln.", "Entfernen", true))
                Do(() => Call("cmd", "revoke", "id", (string)it.Tag));
        }

        void EditAccess()
        {
            if (devs.SelectedItems.Count == 0) return;
            string id = (string)devs.SelectedItems[0].Tag;
            try
            {
                var d = ((ArrayList)Call("cmd", "status")["devices"]).Cast<Dictionary<string, object>>()
                    .FirstOrDefault(x => x.Str("id") == id);
                if (d == null) { Reload(); return; }
                var permissions = (Dictionary<string, object>)d["permissions"];
                int y;
                using (var f = Sheet("Geräterechte", d.Str("name") + "  ·  ID " + id +
                    "\nLive-Bedienung braucht Fenstersteuerung und Live-Ansicht. Bedienung, Werkzeuge und Dateien am PC bestätigen.", out y))
                {
                    var labels = new[] { "PC sperren", "PC entsperren", "Neustart / Aus", "Programme", "Fenster steuern",
                        "Live-Ansicht", "Werkzeuge", "Dateifreigabe", "Live-Bedienung" };
                    var checks = new Dictionary<string, Toggle>();
                    for (int i = 0; i < Access.Names.Length; i++)
                    {
                        string name = Access.Names[i];
                        var toggle = Ui.Check(f, labels[i], 32 + i % 2 * 234, y + i / 2 * 36, 222);
                        toggle.Checked = permissions.Bool(name) == true;
                        checks.Add(name, toggle);
                    }
                    y += 192;
                    long until = d.Long("guestUntil") ?? 0;
                    string current = until == 0 ? "Unbefristet" : "Gast bis " +
                        new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(until).ToLocalTime().ToString("dd.MM. HH:mm");
                    Ui.Label(f, "Zugang", 32, y, 210, 22, Ui.FB);
                    Ui.Label(f, "Inaktivität (Minuten)", 266, y, 222, 22, Ui.FB);
                    y += 28;
                    var guest = new ComboBox { Left = 32, Top = y, Width = 222, DropDownStyle = ComboBoxStyle.DropDownList,
                        BackColor = Ui.Panel, ForeColor = Ui.Text, FlatStyle = FlatStyle.Flat };
                    guest.Items.AddRange(new[] { current, "Dauerhaft erlauben", "Gast für 15 Minuten", "Gast für 30 Minuten", "Gast für 1 Stunde", "Gast für 24 Stunden" });
                    guest.SelectedIndex = 0;
                    f.Controls.Add(guest);
                    var idle = new NumericUpDown { Left = 266, Top = y, Width = 222, Minimum = 0, Maximum = 1440,
                        Value = d.Long("idleMinutes") ?? 0, BackColor = Ui.Panel, ForeColor = Ui.Text };
                    f.Controls.Add(idle);
                    y += 40;
                    var hint = Ui.Para(f, "0 schaltet die Inaktivitätsgrenze aus. Statusabfragen verlängern sie nicht. Speichern startet diese Frist neu. Eine abgelaufene Gastfrist musst du separat erneuern.",
                        32, y, 456, Ui.FS, Ui.Dim);
                    y += hint.Height + 20;
                    f.CancelButton = Ui.Button(f, "Abbrechen", 218, y, 126, Kind.Normal, (s, e) => f.Close());
                    Ui.Button(f, "Speichern", 354, y, 134, Kind.Primary, (s, e) =>
                    {
                        if (!idle.ValidateChildren()) return;
                        var rights = checks.ToDictionary(x => x.Key, x => x.Value.Checked);
                        int minutes = new[] { -1, 0, 15, 30, 60, 1440 }[guest.SelectedIndex];
                        try
                        {
                            var r = Call("cmd", "access", "id", id, "permissions", rights, "guestMinutes", minutes, "idleMinutes", (int)idle.Value);
                            if (r.Bool("ok") == true) f.Close();
                            else Ui.Info(f, r.Str("err"), true);
                        }
                        catch (Exception ex) { Ui.Info(f, ex.Message, true); }
                    });
                    f.ClientSize = new Size(520, y + 60);
                    f.ShowDialog(this);
                }
                Reload();
            }
            catch (Exception ex) { Ui.Info(this, ex.Message, true); }
        }

        void Pair(bool guest)
        {
            Dictionary<string, object> r;
            try { r = Call("cmd", "pair-start", "guest", guest); }
            catch (Exception ex) { Ui.Info(this, ex.Message, true); return; }
            string code = r.Str("code");
            const int PW = 540, PM = 32;
            var f = new Form();
            Ui.Style(f, "Handy koppeln", PW, 100);
            f.MinimizeBox = false;
            f.StartPosition = FormStartPosition.CenterParent;
            int y = 24;
            Ui.Label(f, guest ? "Gast koppeln" : "Handy koppeln", PM, y, 400, 32, Ui.FT);
            y += 34;
            if (guest)
            {
                var limit = Ui.Para(f, "Nur PC sperren. Der Gastzugang endet nach 30 Minuten oder 10 Minuten ohne Aktion. Rechte kannst du später ändern.",
                    PM, y, PW - 2 * PM, Ui.FB);
                y += limit.Height + 14;
            }
            Ui.Para(f, "Öffne die FernSperre-App auf dem Handy und gib dort ein:", PM, y, PW - 2 * PM, Ui.F, Ui.Dim);
            y += 36;
            Ui.Label(f, "PC-Adresse", PM, y, 200, 20, Ui.FS, Ui.Dim);
            y += 22;
            var atLbl = Ui.Para(f, addrs.Count == 0 ? "Keine Netzwerkadresse gefunden" : string.Join("\n", addrs.Take(2).Select(Ip)), PM, y, addrs.Count == 0 ? PW - 2 * PM : 160, Ui.FB);
            Ui.Para(f, string.Join("\n", addrs.Take(2).Select(Where)), PM + 160, y, PW - 2 * PM - 160, Ui.F, Ui.Dim);
            y += atLbl.Height + 14;
            Ui.Label(f, "Kopplungscode", PM, y, 200, 20, Ui.FS, Ui.Dim);
            y += 24;
            var codeBox = new Panel { Left = PM, Top = y, Width = PW - 2 * PM, Height = 76, BackColor = Ui.Panel };
            var codeLbl = new Label
            {
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White, BackColor = Ui.Panel, UseMnemonic = false,
                Font = new Font("Consolas", 26f, FontStyle.Bold),
                Text = string.Join("-", Enumerable.Range(0, 4).Select(i => code.Substring(i * 4, 4)))
            };
            codeBox.Controls.Add(codeLbl);
            f.Controls.Add(codeBox);
            y += 76;
            var bar = new TimeBar { Left = PM, Top = y, Width = PW - 2 * PM, Height = 3 };
            f.Controls.Add(bar);
            y += 14;
            var stat = Ui.Label(f, "Warte auf das Handy …", PM, y, PW - 2 * PM, 22, null, Ui.Text);
            y += 30;
            Ui.Para(f, "Der Code gilt einmal und 3 Minuten. Ein falscher Versuch bricht die Kopplung ab.", PM, y, PW - 2 * PM, Ui.FS, Ui.Dim);
            y += 40;
            var close = Ui.Button(f, "Schließen", PW - PM - 130, y, 130, Kind.Normal, (s, e) => f.Close());
            f.CancelButton = close;
            f.ClientSize = new Size(PW, y + 36 + 24);
            long total = 0;
            var t = new Timer { Interval = 1000 };
            t.Tick += (s, e) =>
            {
                try
                {
                    var p = (Dictionary<string, object>)Call("cmd", "pair-status")["pairing"];
                    if (p.Bool("done") == true)
                    {
                        t.Stop();
                        stat.Text = "Gekoppelt: " + p.Str("device");
                        codeLbl.Text = "Fertig";
                        bar.Value = 1;
                        close.Kind = Kind.Primary; close.Text = "Fertig"; close.Invalidate();
                    }
                    else if (p.Bool("active") != true)
                    {
                        t.Stop();
                        stat.ForeColor = Ui.Red;
                        stat.Text = "Kopplung beendet: Zeit abgelaufen oder falscher Code. Bitte neu starten.";
                        codeLbl.Text = "–";
                        codeLbl.ForeColor = Ui.Mute;
                        bar.Value = 0;
                    }
                    else
                    {
                        long left = p.Long("left") ?? 0;
                        if (total == 0) total = Math.Max(left, 1);
                        bar.Value = (float)left / total;
                        stat.Text = "Warte auf das Handy … noch " + left + " Sekunden";
                    }
                }
                catch { t.Stop(); }
            };
            t.Start();
            f.FormClosed += (s, e) =>
            {
                t.Stop();
                try { Call("cmd", "pair-cancel"); } catch { }
                Reload();
            };
            f.ShowDialog(this);
        }

        static string GuessUser()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    var m = Native.MsaName(id);
                    if (m != null) return m;
                }
            }
            catch { }
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\IdentityCRL\UserExtendedProperties"))
                    if (k != null)
                    {
                        var n = k.GetSubKeyNames().FirstOrDefault(x => x.Contains("@"));
                        if (n != null) return n;
                    }
            }
            catch { }
            return Environment.UserName;
        }

        /// Small dialog frame: title, text, fields, buttons at the bottom right.
        static Form Sheet(string title, string intro, out int y)
        {
            const int SW = 520, SM = 32;
            var f = new Form();
            Ui.Style(f, title, SW, 100);
            f.MinimizeBox = false;
            f.StartPosition = FormStartPosition.CenterParent;
            y = 24;
            Ui.Label(f, title, SM, y, SW - 2 * SM, 32, Ui.FT);
            y += 38;
            var l = Ui.Para(f, intro, SM, y, SW - 2 * SM, Ui.F, Ui.Dim);
            y += l.Height + 18;
            return f;
        }

        void SetPin()
        {
            int y;
            var f = Sheet("Entsperr-Passwort festlegen", "Dein eigenes Passwort fürs Entsperren per Handy. Die App fragt es vor jedem Entsperren ab, geprüft wird es hier am PC.", out y);
            Ui.Label(f, "Neues Entsperr-Passwort, mindestens 6 Zeichen, nicht dein Windows-Passwort", 32, y, 456, 20, Ui.FS, Ui.Dim);
            var p1 = Ui.Input(f, 32, y + 22, 456, true);
            y += 22 + 40 + 14;
            Ui.Label(f, "Wiederholen", 32, y, 456, 20, Ui.FS, Ui.Dim);
            var p2 = Ui.Input(f, 32, y + 22, 456, true);
            y += 22 + 40 + 16;
            var note = Ui.Para(f, "Schutz: nach 3 falschen Eingaben 5 Minuten Pause, nach 6 wird Entsperren per Handy abgeschaltet. " +
                                  "Gespeichert wird nur ein Prüfwert (PBKDF2), nicht das Passwort selbst.", 32, y, 456, Ui.FS, Ui.Dim);
            y += note.Height + 22;
            var ok = Ui.Button(f, "Festlegen", 520 - 32 - 130, y, 130, Kind.Primary, null);
            var cancel = Ui.Button(f, "Abbrechen", 520 - 32 - 130 - 10 - 120, y, 120, Kind.Normal, (s, e) => f.Close());
            f.ClientSize = new Size(520, y + 36 + 24);
            ok.Click += (s, e) =>
            {
                if (p1.Text != p2.Text) { Ui.Info(f, "Die beiden Eingaben stimmen nicht überein.", true); return; }
                ok.Enabled = false;
                f.Cursor = Cursors.WaitCursor;
                try
                {
                    var r = Call("cmd", "set-pin", "pin", p1.Text);
                    if (r.Bool("ok") == true)
                    {
                        p1.Text = p2.Text = "";
                        Ui.Info(f, "Entsperr-Passwort festgelegt.");
                        f.Close();
                    }
                    else Ui.Info(f, r.Str("err"), true);
                }
                catch (Exception ex) { Ui.Info(f, ex.Message, true); }
                ok.Enabled = true;
                f.Cursor = Cursors.Default;
            };
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            f.ShowDialog(this);
            Reload();
        }

        void SetCred()
        {
            int y;
            var f = Sheet("Windows-Passwort hinterlegen", "Damit das Handy den PC entsperren kann, braucht FernSperre dein Windows-Passwort. " +
                                                          "Bei einem Microsoft-Konto ist das das Passwort des Kontos, nicht die PIN.", out y);
            Ui.Label(f, "Konto (E-Mail oder Benutzername)", 32, y, 456, 20, Ui.FS, Ui.Dim);
            var user = Ui.Input(f, 32, y + 22, 456);
            user.Text = GuessUser();
            y += 22 + 40 + 14;
            Ui.Label(f, "Passwort", 32, y, 456, 20, Ui.FS, Ui.Dim);
            var pw = Ui.Input(f, 32, y + 22, 456, true);
            y += 22 + 40 + 16;
            var note = Ui.Para(f, "Es wird geprüft und nur verschlüsselt für den Systemdienst gespeichert. Kein anderes Programm und kein Handy bekommt es zu sehen.",
                               32, y, 456, Ui.FS, Ui.Dim);
            y += note.Height + 22;
            var ok = Ui.Button(f, "Prüfen und speichern", 520 - 32 - 180, y, 180, Kind.Primary, null);
            var cancel = Ui.Button(f, "Abbrechen", 520 - 32 - 180 - 10 - 120, y, 120, Kind.Normal, (s, e) => f.Close());
            f.ClientSize = new Size(520, y + 36 + 24);
            f.Shown += (s, e) => pw.Focus();
            ok.Click += (s, e) =>
            {
                ok.Enabled = false;
                f.Cursor = Cursors.WaitCursor;
                try
                {
                    var r = Call("cmd", "set-cred", "user", user.Text, "password", pw.Text);
                    if (r.Bool("ok") == true)
                    {
                        pw.Text = "";
                        Ui.Info(f, "Windows-Passwort geprüft und hinterlegt. Jetzt noch ein eigenes Entsperr-Passwort festlegen und „Entsperren per Handy“ einschalten.");
                        f.Close();
                    }
                    else Ui.Info(f, r.Str("err"), true);
                }
                catch (Exception ex) { Ui.Info(f, ex.Message, true); }
                ok.Enabled = true;
                f.Cursor = Cursors.Default;
            };
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            f.ShowDialog(this);
            Reload();
        }
    }
}
