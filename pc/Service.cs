using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace FernSperre
{
    class FernService : ServiceBase
    {
        ServiceHost h;

        public FernService()
        {
            ServiceName = K.ServiceName;
            CanHandleSessionChangeEvent = true;
            CanStop = true;
        }

        protected override void OnStart(string[] args)
        {
            h = new ServiceHost();
            h.Start();
        }

        protected override void OnStop()
        {
            if (h != null) h.Stop();
        }

        protected override void OnSessionChange(SessionChangeDescription d)
        {
            if (h == null) return;
            if (d.Reason == SessionChangeReason.SessionLogon || d.Reason == SessionChangeReason.ConsoleConnect ||
                d.Reason == SessionChangeReason.SessionUnlock)
                ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(3000); h.EnsureAgent(); });
        }
    }

    /// Runs as SYSTEM in session 0. Owns all secrets and the network port.
    class ServiceHost : IHost
    {
        Core core;
        Timer timer;
        volatile bool stopping;

        class AgentConn
        {
            public NamedPipeServerStream Pipe;
            public uint Session;
            public readonly object L = new object();
        }
        readonly Dictionary<uint, AgentConn> agents = new Dictionary<uint, AgentConn>();
        readonly Dictionary<uint, long> lastLaunch = new Dictionary<uint, long>();

        public bool Test { get { return false; } }

        public void Start()
        {
            Store.SecureDir(K.DataDir);
            Log.Init(K.DataDir);
            Store.Load(K.DataDir);
            Log.W("Dienst gestartet. Geräte: " + Store.S.Devices.Count + ", Entsperren: " +
                  (Store.S.UnlockEnabled && Store.S.Cred != null ? "an" : "aus"));
            core = new Core(this);
            core.Start(IPAddress.IPv6Any, K.Port);
            new Thread(AgentLoop) { IsBackground = true, Name = "agent-pipe" }.Start();
            new Thread(AdminLoop) { IsBackground = true, Name = "admin-pipe" }.Start();
            new Thread(PanicLoop) { IsBackground = true, Name = "panic-pipe" }.Start();
            timer = new Timer(_ => EnsureAgent(), null, 2000, 20000);
        }

        public void Stop()
        {
            stopping = true;
            Log.W("Dienst beendet.");
            if (timer != null) timer.Dispose();
            if (core != null) core.Stop();
            lock (agents) foreach (var a in agents.Values) try { a.Pipe.Dispose(); } catch { }
        }

        // ------------------------------------------------------------------ agent (tray program in the user session)
        public void EnsureAgent()
        {
            if (stopping) return;
            try
            {
                uint s = Native.ConsoleSession();
                if (s == 0xFFFFFFFF || s == 0) return;
                lock (agents)
                {
                    AgentConn a;
                    if (agents.TryGetValue(s, out a) && a.Pipe.IsConnected) return;
                    long last;
                    if (lastLaunch.TryGetValue(s, out last) && K.NowMs() - last < 30000) return;
                    lastLaunch[s] = K.NowMs();
                }
                if (Native.SessionUserSid(s) == null) return; // nobody logged on
                if (!File.Exists(K.InstallExe)) return;
                Native.StartInSession(s, K.InstallExe, "/agent");
            }
            catch (Exception ex) { Log.W("Hintergrundprogramm nicht startbar: " + ex.Message); }
        }

        static PipeSecurity AgentPipeSecurity()
        {
            var ps = new PipeSecurity();
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            return ps;
        }

        void AgentLoop()
        {
            while (!stopping)
            {
                NamedPipeServerStream p = null;
                try
                {
                    p = new NamedPipeServerStream(K.AgentPipe, PipeDirection.InOut, 8, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous, 65536, 65536, AgentPipeSecurity());
                    p.WaitForConnection();
                    uint pid, sess;
                    if (!Native.GetNamedPipeClientProcessId(p.SafePipeHandle, out pid) ||
                        !Native.GetNamedPipeClientSessionId(p.SafePipeHandle, out sess) ||
                        !K.SamePath(Native.ProcessImage(pid), K.InstallExe))
                    {
                        Log.W("Fremdes Programm wollte sich als Hintergrundprogramm anmelden – abgewiesen.");
                        p.Dispose();
                        continue;
                    }
                    var conn = new AgentConn { Pipe = p, Session = sess };
                    lock (agents)
                    {
                        AgentConn old;
                        if (agents.TryGetValue(sess, out old)) try { old.Pipe.Dispose(); } catch { }
                        agents[sess] = conn;
                    }
                }
                catch (Exception ex)
                {
                    if (p != null) try { p.Dispose(); } catch { }
                    if (!stopping) { Log.W("Agent-Leitung: " + ex.Message); Thread.Sleep(1000); }
                }
            }
        }

        AgentConn CurrentAgent()
        {
            uint s = Native.ConsoleSession();
            lock (agents)
            {
                AgentConn a;
                return agents.TryGetValue(s, out a) && a.Pipe.IsConnected ? a : null;
            }
        }

        public bool AgentAvailable { get { return CurrentAgent() != null; } }

        bool CanDispatch(AgentConn agent, Dictionary<string, object> req)
        {
            if (stopping || agent != CurrentAgent()) return false;
            string op = req.Str("op");
            if (op == "notify") return true;
            // built by the service itself, never from a phone's payload (tools/share force their own op)
            if (req.Bool("internal") == true && (op == "lock" || op == "remote-start")) return true;
            var locked = Locked();
            lock (Store.L) return Access.AuthorizeAgent(req, locked);
        }

        public Dictionary<string, object> AgentCall(Dictionary<string, object> req, int timeoutMs)
        {
            var a = CurrentAgent();
            if (a == null) return Json.Err("Hintergrundprogramm am PC nicht erreichbar.");
            lock (a.L)
            {
                try
                {
                    if (!CanDispatch(a, req)) return Json.Err("Freigabe beendet.");
                    Msg.Write(a.Pipe, Json.Write(req));
                    var r = Msg.Read(a.Pipe, timeoutMs);
                    if (r == null) throw new IOException("keine Antwort");
                    var result = Json.Read(r);
                    if (req.Str("op") != "tools" && req.Str("op") != "share") return result;
                    // Consent can take time. Revalidate the original service payload, never the agent's reply.
                    if (result.Bool("checkAccess") != true)
                        return result.Bool("ok") == false ? result : Json.Err("Freigabe fehlt.");
                    bool allowed = CanDispatch(a, req);
                    Msg.Write(a.Pipe, Json.Write(allowed ? Json.Ok() : Json.Err("Freigabe beendet.")));
                    r = Msg.Read(a.Pipe, timeoutMs);
                    if (r == null) throw new IOException("keine Antwort");
                    return allowed && CanDispatch(a, req) ? Json.Read(r) : Json.Err("Freigabe beendet.");
                }
                catch (Exception ex)
                {
                    try { a.Pipe.Dispose(); } catch { }
                    return Json.Err("Hintergrundprogramm antwortet nicht (" + ex.Message + ").");
                }
            }
        }

        public void Notify(string text)
        {
            if (CurrentAgent() != null) AgentCall(Json.Obj("op", "notify", "text", text), 5000);
        }

        public bool? Locked() { return Native.SessionLocked(Native.ConsoleSession()); }

        // ------------------------------------------------------------------ remote control: pipe to the agent
        // A new pipe with a random name per session (nobody can sit on it beforehand). Only the agent of the
        // console session may connect: same ACL as the agent pipe, plus a check of program and session.
        public Stream RemoteAgent(string deviceName, out string err)
        {
            err = null;
            uint s = Native.ConsoleSession();
            if (CurrentAgent() == null) { err = "Das Hintergrundprogramm am PC ist nicht erreichbar."; return null; }
            string name = K.RemotePipe + "." + Crypto.Hex(Crypto.Rand(8));
            NamedPipeServerStream p = null;
            try
            {
                p = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous, 1 << 20, 1 << 20, AgentPipeSecurity());
                var wait = p.WaitForConnectionAsync();
                var res = AgentCall(Json.Obj("op", "remote-start", "pipe", name, "device", deviceName, "internal", true), 5000);
                if (res.Bool("ok") != true) { err = res.Str("err") ?? "Das Hintergrundprogramm konnte die Fernsteuerung nicht starten."; p.Dispose(); return null; }
                if (!wait.Wait(8000)) { err = "Das Hintergrundprogramm meldet sich nicht."; p.Dispose(); return null; }
                uint pid, sess;
                if (!Native.GetNamedPipeClientProcessId(p.SafePipeHandle, out pid) ||
                    !Native.GetNamedPipeClientSessionId(p.SafePipeHandle, out sess) ||
                    sess != s || !K.SamePath(Native.ProcessImage(pid), K.InstallExe))
                {
                    Log.W("WARNUNG: Fremdes Programm an der Fernsteuerungs-Leitung – abgewiesen.");
                    err = "Sicherheitsprüfung am PC fehlgeschlagen.";
                    p.Dispose();
                    return null;
                }
                return p;
            }
            catch (Exception ex)
            {
                if (p != null) try { p.Dispose(); } catch { }
                err = "Fernsteuerung am PC nicht startbar: " + ex.Message;
                return null;
            }
        }

        // ------------------------------------------------------------------ shutdown / restart (as SYSTEM, works while locked)
        public string Power(string action, int delaySec, string comment)
        {
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe");
            string args = action == "cancel" ? "/a"
                        : (action == "restart" ? "/r" : "/s") + " /t " + delaySec + " /d p:0:0 /c \"" + (comment ?? "").Replace("\"", "") + "\"";
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    if (!p.WaitForExit(10000)) { try { p.Kill(); } catch { } return "Windows hat nicht reagiert."; }
                    switch (p.ExitCode)
                    {
                        case 0: return null;
                        case 1116: return "Es war kein Herunterfahren oder Neustart geplant.";
                        case 1190: return "Windows hat schon ein Herunterfahren geplant – erst abbrechen.";
                        default: return "Windows meldet Fehler " + p.ExitCode + ".";
                    }
                }
            }
            catch (Exception ex) { return "Herunterfahren nicht möglich: " + ex.Message; }
        }

        [System.Runtime.InteropServices.DllImport("powrprof.dll", SetLastError = true)]
        static extern bool SetSuspendState(bool hibernate, bool force, bool disableWakeEvent);

        public string Sleep()
        {
            if (!Native.EnablePrivilege("SeShutdownPrivilege")) return "Windows erlaubt dem Dienst den Energiesparmodus nicht.";
            // returns only after the PC wakes up again
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (!SetSuspendState(false, false, false))
                    Log.W("Energiesparmodus fehlgeschlagen (Fehler " + System.Runtime.InteropServices.Marshal.GetLastWin32Error() + ")");
            });
            return null;
        }

        // ------------------------------------------------------------------ unlock via credential provider
        // The phone waits 30 s for an answer: everything below has to fit into UnlockBudgetMs.
        const int UnlockBudgetMs = 25000;

        const uint StWrongPassword = 0xC000006D, StWrongPassword2 = 0xC000006A, StLockedOut = 0xC0000234;

        public string Unlock(Cred c)
        {
            long deadline = K.NowMs() + UnlockBudgetMs;
            uint s = Native.ConsoleSession();
            if (Native.SessionLocked(s) != true) return "PC ist nicht gesperrt.";
            if (Native.SessionUserSid(s) != c.Sid) return "Am PC ist ein anderes Konto angemeldet.";

            // Microsoft accounts can be written as MicrosoftAccount\mail or as plain mail (UPN). The second form
            // is only tried until one form has worked once: every wrong try counts towards Windows' lockout.
            var domains = new List<string> { c.Domain ?? "" };
            if (!c.DomainOk)
            {
                if (c.Domain == "MicrosoftAccount") domains.Add("");
                else if (c.Domain == "" && (c.User ?? "").Contains("@")) domains.Add("MicrosoftAccount");
            }

            for (int i = 0; i < domains.Count; i++)
            {
                string dom = domains[i];
                uint status;
                string err = SendToLogonUI(c, dom, s, deadline, out status);
                bool wrongPw = status == StWrongPassword || status == StWrongPassword2;
                bool refused = err != null; // null = success or no clear answer

                // Windows needs a moment (Microsoft accounts often several seconds), and LogonUI may close before it
                // answers: unless Windows clearly said no, the session itself decides whether it worked.
                long pollUntil = refused ? Math.Min(deadline, K.NowMs() + 1500) : deadline;
                while (true)
                {
                    if (Native.SessionLocked(s) == false)
                    {
                        if (!c.DomainOk || dom != (c.Domain ?? ""))
                            lock (Store.L)
                            {
                                if (dom != (c.Domain ?? "")) Log.W("Kontoschreibweise angepasst: " + (dom == "" ? "E-Mail" : dom + "\\E-Mail"));
                                c.Domain = dom;
                                c.DomainOk = true;
                                Store.Save();
                            }
                        return null;
                    }
                    if (K.NowMs() >= pollUntil) break;
                    Thread.Sleep(250);
                }

                if (wrongPw && i + 1 < domains.Count && K.NowMs() + 3000 < deadline) { Thread.Sleep(1000); continue; }
                if (wrongPw || status == StLockedOut) return SwitchOffAfterRejection(status == StLockedOut);
                return err ?? "Anmeldung abgeschickt, der PC meldet sich aber noch als gesperrt. Bitte kurz warten und den Status prüfen.";
            }
            return "Entsperren nicht möglich.";
        }

        /// Windows refused the stored password. Trying again would only bring the account closer to Windows'
        /// lockout (and would let a stolen phone keep guessing), so unlocking by phone is switched off.
        string SwitchOffAfterRejection(bool lockedOut)
        {
            lock (Store.L) { Store.S.UnlockEnabled = false; Store.Save(); }
            Log.W("Entsperren per Handy abgeschaltet: Windows hat das hinterlegte Passwort " + (lockedOut ? "nicht angenommen (Konto gesperrt)" : "abgelehnt"));
            ThreadPool.QueueUserWorkItem(_ => { try { Notify("Windows hat das hinterlegte Passwort abgelehnt. Entsperren per Handy wurde abgeschaltet – in der Verwaltung Passwort neu hinterlegen und wieder erlauben."); } catch { } });
            return lockedOut
                ? "Windows hat dein Konto wegen zu vieler falscher Passwörter vorübergehend gesperrt. Entsperren per Handy ist jetzt abgeschaltet – am PC in der Verwaltung wieder erlauben."
                : "Windows hat das hinterlegte Passwort abgelehnt (geändert?). Zum Schutz deines Kontos ist Entsperren per Handy jetzt abgeschaltet – am PC in der Verwaltung das Passwort neu hinterlegen und wieder erlauben.";
        }

        const string SecurityFail = "Sicherheitsprüfung fehlgeschlagen – nichts gesendet.";

        string SendToLogonUI(Cred c, string domain, uint session, long deadline, out uint status)
        {
            status = 0xFFFFFFFF;
            NamedPipeClientStream p = null;
            // one pipe per session: only the LogonUI of the console session gets the job
            string pipe = K.CpPipe + "." + session;
            long connectUntil = Math.Min(deadline - 5000, K.NowMs() + 10000);
            while (true)
            {
                try
                {
                    p = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
                    p.Connect(1000);
                    break;
                }
                catch
                {
                    if (p != null) p.Dispose();
                    p = null;
                    if (K.NowMs() > connectUntil) return "Sperrbildschirm nicht erreichbar (Anmeldebaustein nicht geladen?). PC einmal neu starten hilft meist.";
                    Thread.Sleep(400);
                }
            }
            byte[] pw = null, msg = null;
            try
            {
                if (!Native.PipeServerIsLogonUI(p.SafePipeHandle, session))
                {
                    Log.W("WARNUNG: Ein fremdes Programm hat sich als Anmeldebildschirm ausgegeben – Passwort NICHT gesendet.");
                    ThreadPool.QueueUserWorkItem(_ => { try { Notify("Warnung: Ein fremdes Programm hat sich als Sperrbildschirm ausgegeben. Das Passwort wurde nicht gesendet."); } catch { } });
                    return SecurityFail;
                }
                pw = Store.UnprotectPassword(c.PassBlob);
                var dom = Encoding.Unicode.GetBytes(domain);
                var usr = Encoding.Unicode.GetBytes(c.User ?? "");
                var sid = Encoding.Unicode.GetBytes(c.Sid ?? "");
                msg = new byte[4 + 4 + dom.Length + 4 + usr.Length + 4 + pw.Length + 4 + sid.Length];
                int o = 0;
                Encoding.ASCII.GetBytes("FSU2").CopyTo(msg, o); o += 4;
                foreach (var part in new[] { dom, usr, pw, sid })
                {
                    BitConverter.GetBytes(part.Length).CopyTo(msg, o); o += 4;
                    Buffer.BlockCopy(part, 0, msg, o, part.Length); o += part.Length;
                }
                p.Write(msg, 0, msg.Length);
                p.Flush();
                int wait = (int)Math.Max(1000, deadline - K.NowMs());
                var reply = Msg.ReadExact(p, 4, wait);
                if (reply == null) return null; // LogonUI often closes the moment the PC unlocks: the session state decides
                status = BitConverter.ToUInt32(reply, 0);
                switch (status)
                {
                    case 0: return null;
                    case StWrongPassword:
                    case StWrongPassword2: return "Windows hat das Passwort abgelehnt.";
                    case StLockedOut: return "Windows hat das Konto vorübergehend gesperrt.";
                    case 0xC0000071: return "Das Windows-Passwort ist abgelaufen. Erst am PC ein neues festlegen und dann in der Verwaltung hinterlegen.";
                    case 0xC0000224: return "Windows verlangt ein neues Passwort. Erst am PC ändern und dann in der Verwaltung hinterlegen.";
                    case 0xC0000072: return "Dieses Windows-Konto ist deaktiviert.";
                    case 0xC0000193: return "Dieses Windows-Konto ist abgelaufen.";
                    case 0xC000006E:
                    case 0xC000015B: return "Windows lässt für dieses Konto gerade keine Anmeldung mit Passwort zu. Den Schalter „nur Windows Hello“ ausschalten (siehe Anleitung).";
                    case 0xE0000001: return null; // not picked up in time: maybe still in progress, the session decides
                    case 0xE0000002: return "Anmeldebaustein konnte die Anmeldung nicht zusammenstellen (Fehler 0xE0000002).";
                    case 0xE0000003: return "Anmeldebaustein: Bildschirm ist nicht gesperrt – nichts gesendet.";
                    case 0xE0000004: return "Anmeldebaustein: Gesperrtes Konto passt nicht – nichts gesendet.";
                    case 0xE0000005: return "Sperrbildschirm noch nicht bereit – bitte in ein paar Sekunden nochmal tippen.";
                }
                return "Windows meldet Fehler 0x" + status.ToString("X8") + ".";
            }
            catch (Exception ex) { Log.W("Leitung zum Sperrbildschirm: " + ex.Message); return null; }
            finally
            {
                if (pw != null) Array.Clear(pw, 0, pw.Length);
                if (msg != null) Array.Clear(msg, 0, msg.Length);
                p.Dispose();
            }
        }
        // ------------------------------------------------------------------ emergency stop from the tray icon
        // No admin rights and no question asked: whoever sits at the PC must be able to stop remote access at once.
        // It only ever switches things off; switching on again needs the Verwaltung (admin).
        void PanicLoop()
        {
            while (!stopping)
            {
                NamedPipeServerStream p = null;
                try
                {
                    p = new NamedPipeServerStream(K.PanicPipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous, 256, 256, AgentPipeSecurity());
                    p.WaitForConnection();
                    uint pid;
                    string image = Native.GetNamedPipeClientProcessId(p.SafePipeHandle, out pid) ? Native.ProcessImage(pid) : null;
                    if (K.SamePath(image, K.InstallExe))
                    {
                        core.Panic("Taskleisten-Symbol am PC", false);
                        try { p.WriteByte(1); p.Flush(); } catch { }
                    }
                    else Log.W("Notfall-Leitung: fremdes Programm abgewiesen (" + (image ?? "?") + ")");
                }
                catch (Exception ex)
                {
                    if (!stopping) { Log.W("Notfall-Leitung: " + ex.Message); Thread.Sleep(1000); }
                }
                finally { if (p != null) try { p.Dispose(); } catch { } }
            }
        }

        // ------------------------------------------------------------------ admin window (elevated only)
        static PipeSecurity AdminPipeSecurity()
        {
            var ps = new PipeSecurity();
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            // Only an elevated token has the Administrators group enabled.
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            return ps;
        }

        void AdminLoop()
        {
            while (!stopping)
            {
                NamedPipeServerStream p = null;
                try
                {
                    p = new NamedPipeServerStream(K.AdminPipe, PipeDirection.InOut, 4, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous, 65536, 65536, AdminPipeSecurity());
                    p.WaitForConnection();
                    var conn = p;
                    p = null;
                    new Thread(() => AdminSession(conn)) { IsBackground = true }.Start();
                }
                catch (Exception ex)
                {
                    if (p != null) try { p.Dispose(); } catch { }
                    if (!stopping) { Log.W("Verwaltungs-Leitung: " + ex.Message); Thread.Sleep(1000); }
                }
            }
        }

        void AdminSession(NamedPipeServerStream p)
        {
            using (p)
            {
                try
                {
                    bool admin = false;
                    string who = "?";
                    p.RunAsClient(() =>
                    {
                        using (var id = WindowsIdentity.GetCurrent())
                        {
                            admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                            who = id.Name;
                        }
                    });
                    if (!admin) { Log.W("Verwaltung ohne Adminrechte abgewiesen: " + who); return; }
                    while (p.IsConnected)
                    {
                        var m = Msg.Read(p, 0);
                        if (m == null) return;
                        Dictionary<string, object> res;
                        try { res = AdminCmd(Json.Read(m), who); }
                        catch (Exception ex) { res = Json.Err(ex.Message); }
                        Msg.Write(p, Json.Write(res));
                    }
                }
                catch { }
            }
        }

        Dictionary<string, object> AdminCmd(Dictionary<string, object> r, string who)
        {
            var s = Store.S;
            switch (r.Str("cmd"))
            {
                case "status":
                {
                    // Pair confirmation holds the pairing lock before taking Store.L.
                    var pairing = core.PairingStatus();
                    var addresses = Core.Addresses();
                    bool agent = AgentAvailable;
                    var sessions = core.Sessions();
                    lock (Store.L)
                        return Json.Ok(
                            "remote", s.RemoteEnabled, "unlock", s.UnlockEnabled, "control", s.ControlOn, "ask", s.ControlAsk,
                            "cred", s.Cred == null ? null : (s.Cred.Domain + "\\" + s.Cred.User),
                            "pin", s.PinHash != null, "pinFails", s.PinFails,
                            "devices", s.Devices.Select(Access.Describe).ToList(),
                            "addresses", addresses, "port", K.Port, "agent", agent,
                            "pairing", pairing, "sessions", sessions);
                }
                case "pair-start":
                {
                    bool guest = r.Bool("guest") == true;
                    var perms = r.ContainsKey("perms") ? Perm.Clean(r["perms"] as System.Collections.IEnumerable) : null;
                    return Json.Ok("code", core.StartPairing(guest, perms, (int)(r.Long("hours") ?? 0)));
                }
                case "access":
                    lock (Store.L) return Access.Configure(r, who);
                case "set-perms":
                {
                    string id = r.Str("id");
                    lock (Store.L)
                    {
                        var d = s.Devices.FirstOrDefault(x => x.Id == id);
                        if (d == null) return Json.Err("Gerät nicht gefunden.");
                        if (!r.ContainsKey("perms")) return Json.Err("Rechte fehlen.");
                        var perms = Perm.Clean(r["perms"] as System.Collections.IEnumerable);
                        if (d.Guest) perms.Remove(Perm.Unlock);
                        d.Rights = perms.ToArray();
                        long hours = r.Long("hours") ?? -1;
                        if (hours == 0) d.GuestUntil = 0;
                        else if (hours > 0) d.GuestUntil = K.NowMs() + Math.Min(hours, 24 * 90) * 3600000L;
                        long idle = r.Long("idle") ?? -1;
                        if (idle >= 0 && idle <= 1440 && !d.Guest) d.IdleMinutes = (int)idle;
                        d.LastAction = K.NowMs();
                        Access.Invalidate();
                        Store.Save();
                        Log.W("Rechte von " + d.Name + " geändert: " + Perm.Describe(d) +
                              (d.GuestUntil != 0 ? ", gültig bis " + K.Local(d.GuestUntil).ToString("dd.MM. HH:mm") : ", unbegrenzt") + " (" + who + ")");
                    }
                    return Json.Ok();
                }
                case "end-remote":
                    return core.EndRemote("Am PC in der Verwaltung beendet.") ? Json.Ok() : Json.Err("Gerade steuert niemand diesen PC.");
                case "pause-all":
                case "panic":
                    core.Panic("Verwaltung (" + who + ")", false);
                    return Json.Ok();
                case "pair-status":
                    return Json.Ok("pairing", core.PairingStatus());
                case "pair-cancel":
                    core.CancelPairing();
                    return Json.Ok();
                case "revoke":
                {
                    string id = r.Str("id");
                    lock (Store.L)
                    {
                        var d = s.Devices.FirstOrDefault(x => x.Id == id);
                        if (d == null) return Json.Err("Gerät nicht gefunden.");
                        s.Devices.Remove(d);
                        Access.Invalidate();
                        Store.Save();
                        Log.W("Gerät entfernt: " + d.Name + " (von " + who + ")");
                    }
                    return Json.Ok();
                }
                case "set":
                    lock (Store.L)
                    {
                        var rem = r.Bool("remote");
                        var unl = r.Bool("unlock");
                        if (rem != null || unl != null || r.Bool("control") != null) Access.Invalidate();
                        if (rem != null) { s.RemoteEnabled = rem.Value; Log.W("Fernzugriff " + (rem.Value ? "aktiviert" : "pausiert") + " (" + who + ")"); }
                        if (unl != null) { s.UnlockEnabled = unl.Value; Log.W("Entsperren per Handy " + (unl.Value ? "erlaubt" : "verboten") + " (" + who + ")"); }
                        var ctl = r.Bool("control");
                        if (ctl != null) { s.ControlOn = ctl.Value; Log.W("Fernsteuerung " + (ctl.Value ? "erlaubt" : "verboten") + " (" + who + ")"); }
                        var ask = r.Bool("ask");
                        if (ask != null) { s.ControlAsk = ask.Value; Log.W("Fernsteuerung am PC bestätigen: " + (ask.Value ? "an" : "aus") + " (" + who + ")"); }
                        Store.Save();
                    }
                    return Json.Ok();
                case "set-cred":
                    return SetCred(r.Str("user"), r.Str("password"), who);
                case "set-pin":
                    return SetPin(r.Str("pin"), who);
                case "clear-cred":
                    lock (Store.L) { s.Cred = null; s.UnlockEnabled = false; Store.Save(); }
                    Log.W("Hinterlegtes Passwort gelöscht (" + who + ")");
                    return Json.Ok();
                case "log":
                    return Json.Ok("text", Log.Tail(300));
            }
            return Json.Err("Unbekannt");
        }

        Dictionary<string, object> SetPin(string pin, string who)
        {
            if (string.IsNullOrEmpty(pin) || pin.Length < 6) return Json.Err("Das Entsperr-Passwort braucht mindestens 6 Zeichen.");
            if (pin.Length > 128) return Json.Err("Höchstens 128 Zeichen.");
            var c = Store.S.Cred;
            if (c != null)
            {
                var pw = Store.UnprotectPassword(c.PassBlob);
                try
                {
                    if (Encoding.Unicode.GetString(pw) == pin)
                        return Json.Err("Bitte ein anderes Passwort als dein Windows-Passwort nehmen.");
                }
                finally { Array.Clear(pw, 0, pw.Length); }
            }
            Store.SetPin(pin);
            Log.W("Entsperr-Passwort festgelegt (" + who + ")");
            return Json.Ok();
        }

        // Windows locks the account after 10 wrong passwords in 10 minutes: never get anywhere near that.
        readonly List<long> credFails = new List<long>();
        const int CredMaxFails = 3;
        const long CredWindowMs = 10 * 60000;

        Dictionary<string, object> SetCred(string user, string password, string who)
        {
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(password)) return Json.Err("Konto und Passwort angeben.");
            user = user.Trim();
            long now = K.NowMs();
            lock (credFails)
            {
                credFails.RemoveAll(t => now - t > CredWindowMs);
                if (credFails.Count >= CredMaxFails)
                    return Json.Err("Schon " + CredMaxFails + " Fehlversuche in den letzten 10 Minuten. Zum Schutz deines Windows-Kontos " +
                                    "(Windows sperrt es nach 10 falschen Passwörtern) geht es erst ab " +
                                    DateTime.Now.AddMilliseconds(credFails[0] + CredWindowMs - now).ToString("HH:mm") + " Uhr weiter.");
            }

            uint sess = Native.ConsoleSession();
            string consoleSid = Native.SessionUserSid(sess);
            string consoleMsa = Native.SessionMsaName(sess);

            string name = user, domain;
            if (user.Contains("\\"))
            {
                var parts = user.Split(new[] { '\\' }, 2);
                domain = parts[0]; name = parts[1];
            }
            else domain = user.Contains("@") ? "MicrosoftAccount" : Environment.MachineName;
            bool msa = domain.Equals("MicrosoftAccount", StringComparison.OrdinalIgnoreCase);
            if (msa && consoleMsa != null && !name.Equals(consoleMsa, StringComparison.OrdinalIgnoreCase))
                return Json.Err("Am PC ist das Microsoft-Konto " + consoleMsa + " angemeldet. Bitte genau dieses Konto eintragen.");

            int err;
            string sid = Native.CheckLogon(name, domain, password, out err);
            if (sid == null)
            {
                lock (credFails) credFails.Add(now);
                Log.W("Windows-Passwort hinterlegen fehlgeschlagen: " + domain + "\\" + name + ", Fehler " + err + " (" + who + ")");
                return Json.Err(LogonError(err, msa || consoleMsa != null));
            }
            if (consoleSid != null && consoleSid != sid) return Json.Err("Das Passwort gehört zu einem anderen Konto als dem angemeldeten.");
            lock (credFails) credFails.Clear();
            lock (Store.L)
            {
                Store.S.Cred = new Cred { User = name, Domain = domain, Sid = sid, PassBlob = Store.ProtectPassword(password) };
                Store.Save();
            }
            Log.W("Windows-Passwort für Entsperren hinterlegt: " + domain + "\\" + name + " (" + who + ")");
            return Json.Ok();
        }

        const string HelloHint =
            "\n\nHäufigster Grund bei Microsoft-Konten: Du meldest dich sonst nur mit PIN an, dann kennt Windows " +
            "dein aktuelles Microsoft-Passwort oft nicht. So behebst du das:\n" +
            "1. Einstellungen > Konten > Anmeldeoptionen: \"Für mehr Sicherheit Windows Hello-Anmeldung für " +
            "Microsoft-Konten auf diesem Gerät zulassen\" ausschalten.\n" +
            "2. PC sperren (Windows-Taste + L), \"Anmeldeoptionen\" > Schlüssel-Symbol wählen und mit dem " +
            "Microsoft-Passwort entsperren.\n" +
            "3. Danach hier nochmal speichern.\n\n" +
            "Klappt Schritt 2 auch nicht, kennt Windows dieses Passwort nicht. Dann liegt es nicht an FernSperre.";

        static string LogonError(int err, bool msa)
        {
            switch (err)
            {
                case 1326:
                    return "Windows hat das Passwort abgelehnt (Fehler 1326)." + (msa ? HelloHint : "");
                case 1327:
                    return "Windows lässt für dieses Konto gerade keine Anmeldung mit Passwort zu (Fehler 1327)." + (msa ? HelloHint : "");
                case 1909:
                    return "Windows hat dein Konto wegen zu vieler falscher Passwörter vorübergehend gesperrt (Fehler 1909). " +
                           "Bitte etwa 10 Minuten warten und es dann nochmal versuchen.";
                case 1311:
                    return "Windows erreicht gerade keinen Anmeldeserver (Fehler 1311). Internetverbindung prüfen und nochmal versuchen.";
                case 1330:
                    return "Das Passwort ist abgelaufen (Fehler 1330). Erst in Windows ein neues festlegen.";
                case 1907:
                    return "Windows verlangt zuerst ein neues Passwort (Fehler 1907).";
                case 1331:
                    return "Dieses Konto ist deaktiviert (Fehler 1331).";
                case 1385:
                    return "Dieses Konto darf sich hier nicht anmelden (Fehler 1385).";
                default:
                    return "Windows lehnt die Anmeldung ab (Fehler " + err + ").";
            }
        }
    }
}
