using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;

namespace FernSperre
{
    /// One remote-control session in the service: a secure relay between the phone (encrypted channel)
    /// and the agent in the user's session (local pipe), which takes the pictures and does the input.
    /// The service enforces the rules: only messages a phone may send pass, and the session ends at once
    /// when the PC locks, remote access is paused or switched off, the phone is removed or goes quiet.
    sealed class RemoteSession
    {
        public readonly Device Dev;
        readonly IHost host;
        public readonly IPAddress Ip;
        readonly Socket sock;
        readonly RemoteChannel ch;
        readonly byte[] hello;
        readonly Action<IPAddress, string> fail;
        Stream agent;
        readonly object agentWrite = new object();
        int ended;
        string endReason;
        long lastPhone = K.NowMs();
        long lastInput = K.NowMs();
        public readonly long Started = K.NowMs();

        const int QuietMs = 30000; // the app pings every 5 s
        const int IdleMs = 10 * 60000; // no tap, key or text for this long: the session ends by itself

        public RemoteSession(IHost host, Device dev, IPAddress ip, Socket sock, RemoteChannel ch, byte[] hello, Action<IPAddress, string> fail)
        {
            this.host = host; Dev = dev; Ip = ip; this.sock = sock; this.ch = ch; this.hello = hello; this.fail = fail;
        }

        public bool Ended { get { return ended != 0; } }

        /// Runs until the session is over.
        public void Run()
        {
            string err;
            agent = host.RemoteAgent(Dev.Name, out err);
            if (agent == null)
            {
                End(err ?? "Das Hintergrundprogramm am PC ist nicht bereit.");
                try { ch.Dispose(); } catch { }
                return;
            }
            Log.W(Dev.Name + " (" + Ip + "): Fernsteuerung begonnen");
            Verlauf.Handy(Dev.Name, Ip == null ? null : Ip.ToString(), "Fernsteuerung begonnen");
            Notify("„" + Dev.Name + "“ steuert jetzt diesen PC.");
            var watch = new Timer(_ => Watch(), null, 1000, 1000);
            var outT = new Thread(AgentToPhone) { IsBackground = true, Name = "remote-out" };
            try
            {
                RM.PipeWrite(agent, agentWrite, hello);
                outT.Start();
                PhoneToAgent();
            }
            catch (Exception ex) { End("Fehler: " + ex.Message); }
            finally
            {
                watch.Dispose();
                End(endReason ?? "Verbindung beendet.");
                if (outT.IsAlive) outT.Join(3000);
                try { ch.Dispose(); } catch { }
            }
        }

        void PhoneToAgent()
        {
            sock.ReceiveTimeout = QuietMs + 5000;
            while (!Ended)
            {
                byte[] m;
                try { m = ch.Read(); }
                catch (CryptographicException)
                {
                    fail(Ip, "Fernsteuerung: gefälschte oder beschädigte Nachricht");
                    End("Ungültige Nachricht – Sitzung aus Sicherheitsgründen beendet.");
                    return;
                }
                catch (Exception) { m = null; }
                if (m == null) { End("Verbindung zum Handy getrennt."); return; }
                lastPhone = K.NowMs();
                if (!RM.FromPhone(m[0], m.Length))
                {
                    fail(Ip, "Fernsteuerung: unerlaubte Nachricht");
                    End("Unerlaubte Nachricht – Sitzung aus Sicherheitsgründen beendet.");
                    return;
                }
                if (m[0] == RM.Ping) // answered, so the app notices a dead connection even while the screen stands still
                {
                    try { ch.Write(new[] { RM.Pong }); }
                    catch { End("Verbindung zum Handy getrennt."); return; }
                    continue;
                }
                if (m[0] == RM.Bye) { End("Am Handy beendet."); return; }
                if (m[0] == RM.Mouse || m[0] == RM.Key || m[0] == RM.Text) lastInput = K.NowMs();
                try { RM.PipeWrite(agent, agentWrite, m); }
                catch { End("Das Hintergrundprogramm am PC antwortet nicht mehr."); return; }
            }
        }

        void AgentToPhone()
        {
            try
            {
                while (!Ended)
                {
                    var m = RM.PipeRead(agent);
                    if (m == null) { End("Das Hintergrundprogramm am PC wurde beendet."); return; }
                    if (m[0] == RM.UserEnd) { End("Am PC beendet."); return; }
                    if (m[0] != RM.Frame && m[0] != RM.Info) continue;
                    ch.Write(m);
                }
            }
            catch (Exception)
            {
                End(Ended ? endReason : "Verbindung zum Handy getrennt.");
            }
        }

        void Watch()
        {
            if (Ended) return;
            var s = Store.S;
            if (!s.RemoteEnabled) End("Der Fernzugriff wurde am PC pausiert.");
            else if (!s.ControlOn) End("Die Fernsteuerung wurde am PC ausgeschaltet.");
            else if (!DeviceStillThere()) End("Dieses Handy wurde am PC entfernt.");
            else if (!MayControl()) End("Dieses Handy darf den PC nicht mehr fernsteuern.");
            else
            {
                bool? locked = host.Locked();
                if (locked == true) End("Der PC wurde gesperrt.");
                else if (locked == null) End("Am PC ist niemand mehr angemeldet.");
                else if (K.NowMs() - lastPhone > QuietMs) End("Keine Verbindung mehr zum Handy.");
                else if (K.NowMs() - lastInput > IdleMs) End("10 Minuten keine Eingabe – Sitzung beendet.");
            }
        }

        bool DeviceStillThere()
        {
            long now = K.NowMs();
            lock (Store.L)
            {
                var d = Store.S.Devices.FirstOrDefault(x => x.Id == Dev.Id);
                if (d == null || now >= Access.Deadline(d)) return false;
                // controlling counts as activity for the inactivity limit
                if (now - lastInput < 60000) d.LastAction = Math.Max(d.LastAction, lastInput);
                return true;
            }
        }

        bool MayControl()
        {
            lock (Store.L)
            {
                var d = Store.S.Devices.FirstOrDefault(x => x.Id == Dev.Id);
                return d != null && Perm.Has(d, Perm.Control) && Access.Allowed(d, "remote-open", K.NowMs());
            }
        }

        public void End(string reason)
        {
            if (Interlocked.Exchange(ref ended, 1) != 0) return;
            endReason = reason;
            try { ch.Write(RM.TextMsg(RM.End, reason)); } catch { }
            if (agent != null)
            {
                try { RM.PipeWrite(agent, agentWrite, new[] { RM.Stop }); } catch { }
                try { agent.Dispose(); } catch { }
            }
            try { sock.Shutdown(SocketShutdown.Both); } catch { }
            try { sock.Close(); } catch { }
            int min = (int)((K.NowMs() - Started) / 60000);
            Log.W("Fernsteuerung beendet (" + Dev.Name + ", " + min + " min): " + reason);
            Verlauf.Handy(Dev.Name, Ip == null ? null : Ip.ToString(), "Fernsteuerung beendet nach " + min + " min: " + reason);
            Notify("Fernsteuerung durch „" + Dev.Name + "“ beendet: " + reason);
        }

        void Notify(string text)
        {
            ThreadPool.QueueUserWorkItem(_ => { try { host.Notify(text); } catch { } });
        }
    }
}
