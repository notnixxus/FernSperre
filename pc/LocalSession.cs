using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace FernSperre
{
    // One foreground grant per computer. Only the UI thread manages the consent window.
    sealed class LocalSession
    {
        Form window;
        FolderShare folder;
        WindowControl target;
        string key;
        string version;
        long expires;
        volatile bool accepted;

        public void Stop() { if (window != null) window.Close(); }

        public Dictionary<string,object> Dispatch(SynchronizationContext ui, Stream pipe, Dictionary<string,object> req)
        {
            if (AgentOps.TestMode) return Json.Err("Im Testmodus gesperrt.");
            string op = req.Str("op"), id = req.Str("deviceId") + "/" + req.Str("accessVersion") + "/" + op;
            bool interactive = op == "interact";
            string action = req.Str("action");
            if (interactive) id += "/" + req.Long("h");
            bool granted = false;
            FolderShare current = null;
            WindowControl control = null;
            Dictionary<string,object> reply = null;
            ui.Send(_ => {
                if (window != null && (version != req.Str("accessVersion") || K.NowMs() >= expires)) Stop();
                version = req.Str("accessVersion");
                if (window == null && (!interactive || action == "request"))
                {
                    if (interactive)
                    {
                        try { target = new WindowControl(req.Long("h").Value); }
                        catch { reply = Json.Err("Fenster zuerst am PC öffnen und sichtbar machen."); return; }
                    }
                    Request(req.Str("deviceName"), id, op == "share");
                }
                granted = accepted && key == id;
                current = folder;
                control = target;
                if (!interactive || window == null || key != id || control == null) return;
                if (action == "request")
                    reply = Json.Ok("token",control.Token,"active",granted);
                else if (req.Str("token") != control.Token) granted = false;
                else if (action == "stop") { Stop(); reply = Json.Ok(); }
                else if (action == "status") reply = Json.Ok("active",granted);
            }, null);
            if (reply != null && reply.Bool("ok") != true) return reply;
            if (reply != null) granted = true;
            if (!granted) return Json.Err("Am PC freigeben, dann erneut versuchen. Andere Freigaben vorher beenden.");
            Msg.Write(pipe,Json.Write(Json.Obj("checkAccess",true)));
            string answer = Msg.Read(pipe,5000);
            if (answer == null || Json.Read(answer).Bool("ok") != true || (reply == null && !accepted) ||
                (action != "stop" && K.NowMs() >= expires) ||
                K.NowMs() >= (req.Long("deadline") ?? 0))
            {
                ui.Post(_ => Stop(), null);
                return Json.Err("Freigabe beendet.");
            }
            if (reply != null) return reply;
            if (!interactive) return op == "share" ? current.Call(req) : DesktopTools.Handle(req);
            Func<bool> enabled = () => accepted && target == control && K.NowMs() < expires &&
                K.NowMs() < (req.Long("deadline") ?? 0);
            if (action == "copy")
            {
                ui.Send(_ => {
                    try {
                        if (!enabled() || Native.SessionLocked(Native.ConsoleSession()) != false) return;
                        Clipboard.SetText(req.Str("text"));
                        reply = Json.Ok("msg","Am PC kopiert. Dort mit Strg+V einfügen.");
                    } catch (Exception) { reply = Json.Err("Windows-Zwischenablage ist belegt."); }
                },null);
                return reply ?? Json.Err("Freigabe beendet.");
            }
            return control.Perform(req, enabled);
        }

        void Request(string device, string id, bool files)
        {
            key = id;
            expires = K.NowMs() + 60000;
            var form = window = new Form { Text = "FernSperre · Anfrage", TopMost = true,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterScreen, ClientSize = new System.Drawing.Size(440,171) };
            var title = new Label { Left=16, Top=12, Width=406, Height=34, UseMnemonic=false,
                Text="Gerät · " + device, AutoEllipsis=true };
            var info = new Label { Left=16, Top=48, Width=406, Height=64, UseMnemonic=false, Text = files
                ? "10 Minuten lesen und schreiben, einschließlich Unterordnern. Nur einen eigenen Austauschordner wählen. Dateien vor dem Öffnen prüfen."
                : "10 Minuten Zugriff auf Systemwerte, Medien, Mikrofon-Stummschaltung und laufende Präsentationen erlauben?" };
            var stop = new Button { Left=242, Top=117, Width=182, Height=38, Text="Ablehnen" };
            if (target != null)
            {
                title.Text = "Gerät · " + device + Environment.NewLine + target.Caption;
                info.Text = "10 Minuten Bedienung dieses Fensters, Text in Eingabefelder schreiben und Windows-Zwischenablage ersetzen erlauben?";
            }
            var allow = new Button { Left=16, Top=117, Width=210, Height=38, Text=files ? "Ordner auswählen…" : "Erlauben" };
            form.Controls.AddRange(new Control[]{title,info,stop,allow});
            form.CancelButton = stop;
            stop.Click += (s,e) => form.Close();
            var timer = new System.Windows.Forms.Timer { Interval=1000 };
            timer.Tick += (s,e) => {
                if (K.NowMs() >= expires || Native.SessionLocked(Native.ConsoleSession()) != false ||
                    (target != null && !target.Available())) form.Close();
            };
            form.FormClosed += (s,e) => {
                accepted = false;
                timer.Dispose();
                if (folder != null) folder.Dispose();
                folder = null;
                target = null;
                window = null;
            };
            allow.Click += (s,e) => {
                string scope = "Medien, Präsentationen und Systemwerte";
                if (files)
                {
                    using (var picker = new FolderBrowserDialog { Description="Austauschordner freigeben" })
                    {
                        if (picker.ShowDialog(form) != DialogResult.OK || form != window) return;
                        try { folder = new FolderShare(picker.SelectedPath); }
                        catch { info.Text = "Bitte einen normalen Unterordner wählen."; return; }
                        scope = picker.SelectedPath;
                    }
                }
                expires = K.NowMs() + 600000;
                if (target != null)
                {
                    scope = target.Caption;
                    var area = Screen.FromControl(form).WorkingArea;
                    form.Location = new System.Drawing.Point(area.Right - form.Width, area.Bottom - form.Height);
                    target.Activate();
                }
                allow.Visible = false;
                stop.Text = "Sofort beenden";
                form.Text = "FernSperre · Freigabe aktiv";
                info.Text = "Freigabe bis " + DateTime.Now.AddMinutes(10).ToString("T") + Environment.NewLine + scope;
                accepted = true;
            };
            form.Show();
            stop.Focus();
            timer.Start();
        }
    }
}
