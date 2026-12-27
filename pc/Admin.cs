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
        readonly Label lblState, lblAddr, lblAddrWhere, lblAddrHint, lblCredState, lblPinState, lblUnlockNote, lblEmpty, lblSession;
        readonly Toggle chkRemote, chkUnlock, chkControl, chkAsk;
        readonly FButton btnRevoke, btnRights, btnCred, btnCredDel, btnPin, btnEndRemote;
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
            Ui.Label(this, "Gekoppelte Handys", M, y + 7, 300, 22, Ui.FB);
            Ui.Button(this, "Handy koppeln", W - M - 150, y, 150, Kind.Primary, (s, e) => Pair(false, null, 0));
            Ui.Button(this, "Gast koppeln…", W - M - 150 - 10 - 140, y, 140, Kind.Normal, (s, e) => PairGuest());
            y += 48;
            devs = new ListView
            {
                Left = M, Top = y, Width = CW, Height = 118, View = View.Details, FullRowSelect = true, MultiSelect = false,
                BackColor = Ui.Bg, ForeColor = Ui.Text, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable,
                OwnerDraw = true, HideSelection = false, Font = Ui.F
            };
            devs.Columns.Add("Name", 200); devs.Columns.Add("Rechte", 250); devs.Columns.Add("Zuletzt verbunden", CW - 200 - 250);
            devs.DrawColumnHeader += DrawHeader;
            devs.DrawItem += (s, e) => { };
            devs.DrawSubItem += DrawRow;
            devs.SelectedIndexChanged += (s, e) => btnRevoke.Enabled = btnRights.Enabled = devs.SelectedItems.Count > 0;
            devs.DoubleClick += (s, e) => Rights();
            Controls.Add(devs);
            lblEmpty = Ui.Label(this, "Noch kein Handy gekoppelt. Klicke auf „Handy koppeln“ und folge den Schritten.", M, y + 40, CW, 22, null, Ui.Dim);
            lblEmpty.BackColor = Ui.Bg;
            lblEmpty.BringToFront();
            y += 118 + 10;
            Ui.Label(this, "Doppelklick auf ein Handy: Rechte und Ablaufzeit ändern.", M, y + 8, 360, 20, Ui.FS, Ui.Dim);
            btnRevoke = Ui.Button(this, "Entfernen", W - M - 120, y, 120, Kind.Danger, (s, e) => Revoke());
            btnRights = Ui.Button(this, "Rechte…", W - M - 120 - 10 - 120, y, 120, Kind.Normal, (s, e) => Rights());
            btnRevoke.Enabled = btnRights.Enabled = false;
            y += 36 + 16;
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

            // ---------- remote control of the whole PC
            y += 18;
            Ui.Label(this, "Fernsteuerung (Bildschirm sehen und bedienen)", M, y + 4, 420, 22, Ui.FB);
            chkControl = Ui.Check(this, "Erlaubt", W - M - 150, y, 150);
            chkControl.CheckedChanged += (s, e) =>
            {
                if (loading) return;
                if (chkControl.Checked && !Ui.Ask(this, "Fernsteuerung erlauben?",
                        "Ein gekoppeltes Handy kann dann den ganzen Bildschirm sehen und Maus und Tastatur bedienen – so, als säße jemand an diesem PC.\n\n" +
                        "Vor jeder Sitzung fragt die App Fingerabdruck oder PIN und dein Entsperr-Passwort ab. Solange gesteuert wird, steht oben am Bildschirm eine Leiste mit „Beenden“.",
                        "Erlauben"))
                {
                    loading = true; chkControl.Checked = false; loading = false;
                    return;
                }
                Do(() => Call("cmd", "set", "control", chkControl.Checked));
            };
            Ui.Label(this, "Braucht das Entsperr-Passwort. Während einer Sitzung siehst du oben am Bildschirm, welches Handy steuert.", M, y + 32, CW, 20, Ui.FS, Ui.Dim);
            y += 62;
            chkAsk = Ui.Check(this, "Jede Sitzung hier am PC bestätigen (bei Gästen immer)", M, y, CW);
            chkAsk.CheckedChanged += (s, e) => { if (!loading) Do(() => Call("cmd", "set", "ask", chkAsk.Checked)); };
            y += 40;
            lblSession = Ui.Label(this, "", M, y + 8, CW - 140, 22, null, Ui.Dim);
            btnEndRemote = Ui.Button(this, "Beenden", W - M - 120, y, 120, Kind.Danger, (s, e) => Do(() => Call("cmd", "end-remote")));
            y += 36 + 18;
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
            Ui.Button(this, "Notfall-Stopp", M + 160, y, 150, Kind.Danger, (s, e) => Do(() => Call("cmd", "panic")));
            Ui.Button(this, "Verlauf…", M + 320, y, 130, Kind.Normal, (s, e) => { if (call != null) using (var f = new VerlaufForm(call)) f.ShowDialog(this); });
            Ui.Button(this, "Aktualisieren", W - M - 140, y, 140, Kind.Normal, (s, e) => Reload());
            // taller than many laptop screens: scroll instead of running off the bottom
            int full = y + 36 + 26;
            int room = Screen.PrimaryScreen.WorkingArea.Height - 60;
            ClientSize = new Size(W, Math.Min(full, Math.Max(400, room)));
            if (full > ClientSize.Height)
            {
                AutoScroll = true;
                AutoScrollMinSize = new Size(0, full);
                ClientSize = new Size(W + SystemInformation.VerticalScrollBarWidth, ClientSize.Height);
                Ui.DarkScroll(this);
            }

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
                chkControl.Checked = s.Bool("control") == true;
                chkAsk.Checked = s.Bool("ask") == true;
                chkAsk.Enabled = chkControl.Checked;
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

                var sess = s["sessions"] as Dictionary<string, object>;
                var seenMap = sess == null ? null : sess["seen"] as Dictionary<string, object>;
                var ctl = sess == null ? null : sess["control"] as Dictionary<string, object>;
                string sel = devs.SelectedItems.Count > 0 ? ((Dictionary<string, object>)devs.SelectedItems[0].Tag).Str("id") : null;
                int top = devs.TopItem == null ? 0 : devs.TopItem.Index;
                devs.BeginUpdate();
                devs.Items.Clear();
                foreach (Dictionary<string, object> d in (ArrayList)s["devices"])
                {
                    string id = d.Str("id");
                    string last = d.Str("seen") ?? "–";
                    object so;
                    if (ctl != null && ctl.Str("id") == id) last = "steuert gerade · " + ctl.Str("ip");
                    else if (seenMap != null && seenMap.TryGetValue(id, out so) && (((Dictionary<string, object>)so).Long("ago") ?? 999) < 120)
                        last = "jetzt · " + ((Dictionary<string, object>)so).Str("ip");
                    string state = !remote ? "pausiert · " : d.Bool("expired") == true ? "abgelaufen · " : "";
                    string rights = state + d.Str("rights") + (d.Str("expires") != null ? " · bis " + d.Str("expires") : "");
                    var it = new ListViewItem(new[] { d.Str("name") + (d.Bool("guest") == true ? " (Gast)" : ""), rights, last }) { Tag = d };
                    devs.Items.Add(it);
                    if (id == sel) it.Selected = true;
                }
                devs.EndUpdate();
                if (top > 0 && top < devs.Items.Count) devs.TopItem = devs.Items[top];
                lblEmpty.Visible = devs.Items.Count == 0;
                btnRevoke.Enabled = btnRights.Enabled = devs.SelectedItems.Count > 0;
                lblSession.Text = ctl != null ? "Gerade steuert „" + ctl.Str("name") + "“ seit " + ctl.Str("since") + " Uhr (" + ctl.Str("ip") + ")."
                                              : "Gerade steuert niemand diesen PC.";
                lblSession.ForeColor = ctl != null ? Ui.Text : Ui.Dim;
                btnEndRemote.Visible = ctl != null;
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
            var d = (Dictionary<string, object>)devs.SelectedItems[0].Tag;
            if (Ui.Ask(this, "„" + d.Str("name") + "“ entfernen?", "Das Handy hat danach keinen Zugriff mehr. Zum erneuten Verbinden musst du es neu koppeln.", "Entfernen", true))
                Do(() => Call("cmd", "revoke", "id", d.Str("id")));
        }

        // ---------- rights and guests
        static readonly string[] HourNames = { "1 Stunde", "1 Tag", "1 Woche", "Unbegrenzt" };
        static readonly int[] HourValues = { 1, 24, 24 * 7, 0 };

        /// Toggles per right plus how long the access lasts. keepLabel != null adds "leave as it is" as the first choice.
        /// Returns null when cancelled, else [List<string> perms, int hours (-1 = keep)].
        object[] RightsSheet(string title, string intro, bool guest, ICollection<string> have, string keepLabel, int defaultHours, string okText, long idleNow = -2)
        {
            int y;
            var f = Sheet(title, intro, out y);
            var toggles = new Dictionary<string, Toggle>();
            int i = 0;
            foreach (var p in Perm.All)
            {
                bool no = guest && p == Perm.Unlock;
                var t = Ui.Check(f, no ? "Entsperren (nie für Gäste)" : Perm.Names[p], 32 + (i % 2) * 232, y + (i / 2) * 36, 224);
                t.Checked = !no && have.Contains(p);
                t.Enabled = !no;
                toggles[p] = t;
                i++;
            }
            y += ((Perm.All.Length + 1) / 2) * 36 + 12;
            Ui.Label(f, "Zugang gilt", 32, y, 456, 20, Ui.FS, Ui.Dim);
            y += 24;
            var names = new List<string>(); var values = new List<int>();
            if (keepLabel != null) { names.Add(keepLabel); values.Add(-1); }
            names.AddRange(HourNames); values.AddRange(HourValues);
            int chosen = values.IndexOf(defaultHours);
            var seg = new List<FButton>();
            int bw = (456 - (names.Count - 1) * 8) / names.Count;
            for (int k = 0; k < names.Count; k++)
            {
                int idx = k;
                var b = Ui.Button(f, names[k], 32 + k * (bw + 8), y, bw, k == chosen ? Kind.Primary : Kind.Normal, null);
                b.Click += (s, e) => { chosen = idx; for (int j = 0; j < seg.Count; j++) { seg[j].Kind = j == idx ? Kind.Primary : Kind.Normal; seg[j].Invalidate(); } };
                seg.Add(b);
            }
            y += 36 + 14;
            // inactivity limit: access pauses after so many minutes without a command (status checks do not count)
            int[] idleValues = { -1, 0, 15, 60, 1440 };
            string[] idleNames = { "Unverändert", "Aus", "15 Min.", "1 Stunde", "1 Tag" };
            int idleChosen = 0;
            if (idleNow >= -1)
            {
                Ui.Label(f, "Pausieren nach Inaktivität" + (idleNow > 0 ? " (derzeit " + idleNow + " Min.)" : idleNow == 0 ? " (derzeit aus)" : ""), 32, y, 456, 20, Ui.FS, Ui.Dim);
                y += 24;
                var iseg = new List<FButton>();
                int iw = (456 - (idleNames.Length - 1) * 8) / idleNames.Length;
                for (int k = 0; k < idleNames.Length; k++)
                {
                    int idx = k;
                    var b = Ui.Button(f, idleNames[k], 32 + k * (iw + 8), y, iw, k == 0 ? Kind.Primary : Kind.Normal, null);
                    b.Click += (s, e) => { idleChosen = idx; for (int j = 0; j < iseg.Count; j++) { iseg[j].Kind = j == idx ? Kind.Primary : Kind.Normal; iseg[j].Invalidate(); } };
                    iseg.Add(b);
                }
                y += 36 + 14;
            }
            var note = Ui.Para(f, guest ? "Gäste entsperren nie und brauchen zum Fernsteuern deine Zustimmung hier am PC. Nach Ablauf wird das Handy automatisch entfernt."
                                        : "Nach Ablauf bleibt das Handy gekoppelt, darf aber nichts mehr, bis du den Zugang hier verlängerst.",
                               32, y, 456, Ui.FS, Ui.Dim);
            y += note.Height + 20;
            object[] result = null;
            var ok = Ui.Button(f, okText, 520 - 32 - 160, y, 160, Kind.Primary, (s, e) =>
            {
                result = new object[] { Perm.All.Where(p => toggles[p].Checked && toggles[p].Enabled).ToList(), values[Math.Max(0, chosen)], idleValues[idleChosen] };
                f.Close();
            });
            var cancel = Ui.Button(f, "Abbrechen", 520 - 32 - 160 - 10 - 120, y, 120, Kind.Normal, (s, e) => f.Close());
            f.ClientSize = new Size(520, y + 36 + 24);
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            f.ShowDialog(this);
            return result;
        }

        void Rights()
        {
            if (devs.SelectedItems.Count == 0) { Ui.Info(this, "Erst ein Handy in der Liste auswählen."); return; }
            var d = (Dictionary<string, object>)devs.SelectedItems[0].Tag;
            bool guest = d.Bool("guest") == true;
            var have = ((ArrayList)d["perms"]).Cast<string>().ToList();
            var r = RightsSheet("Rechte von „" + d.Str("name") + "“",
                                "Was dieses Handy darf. Geprüft wird hier am PC bei jedem Befehl." +
                                (d.Str("expires") != null ? " Gilt derzeit bis " + d.Str("expires") + " Uhr." : ""),
                                guest, have, "Unverändert", -1, "Speichern", guest ? -2 : (d.Long("idleMinutes") ?? 0));
            if (r == null) return;
            Do(() => Call("cmd", "set-perms", "id", d.Str("id"), "perms", r[0], "hours", (int)r[1], "idle", (int)r[2]));
        }

        void PairGuest()
        {
            var r = RightsSheet("Gast koppeln", "Ein Handy mit begrenzten Rechten und Ablaufzeit, z. B. für Familie oder Freunde.",
                                true, Perm.GuestDefault, null, 24, "Weiter zum Code");
            if (r == null) return;
            Pair(true, (List<string>)r[0], (int)r[1]);
        }

        void Pair(bool guest, List<string> perms, int hours)
        {
            Dictionary<string, object> r;
            try { r = guest ? Call("cmd", "pair-start", "guest", true, "perms", perms, "hours", hours) : Call("cmd", "pair-start"); }
            catch (Exception ex) { Ui.Info(this, ex.Message, true); return; }
            string code = r.Str("code");
            const int PW = 540, PM = 32;
            var f = new Form();
            Ui.Style(f, guest ? "Gast koppeln" : "Handy koppeln", PW, 100);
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
            var f = Sheet("Entsperr-Passwort festlegen", "Dein eigenes Passwort fürs Entsperren und Fernsteuern per Handy. Die App fragt es jedes Mal ab, geprüft wird es hier am PC.", out y);
            Ui.Label(f, "Neues Entsperr-Passwort, mindestens 6 Zeichen, nicht dein Windows-Passwort", 32, y, 456, 20, Ui.FS, Ui.Dim);
            var p1 = Ui.Input(f, 32, y + 22, 456, true);
            y += 22 + 40 + 14;
            Ui.Label(f, "Wiederholen", 32, y, 456, 20, Ui.FS, Ui.Dim);
            var p2 = Ui.Input(f, 32, y + 22, 456, true);
            y += 22 + 40 + 16;
            var note = Ui.Para(f, "Schutz: nach 3 falschen Eingaben 5 Minuten Pause, nach 6 werden Entsperren und Fernsteuern per Handy abgeschaltet. " +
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
