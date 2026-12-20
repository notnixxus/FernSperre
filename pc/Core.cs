using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace FernSperre
{
    interface IHost
    {
        bool Test { get; }
        bool AgentAvailable { get; }
        Dictionary<string, object> AgentCall(Dictionary<string, object> req, int timeoutMs);
        void Notify(string text);
        bool? Locked();
        /// null = success, otherwise an error message for the phone
        string Unlock(Cred c);
        /// action: shutdown | restart | cancel. null = success, otherwise an error message
        string Power(string action, int delaySec, string comment);
        /// Energy saving mode (sleep) right now. null = started, otherwise an error message.
        string Sleep();
        /// Stream to the remote-control part of the agent in the console session; null and err on failure.
        Stream RemoteAgent(string deviceName, out string err);
    }

    /// Network side: minimal HTTP server, pairing, authenticated + encrypted commands.
    class Core
    {
        readonly IHost host;
        Socket listener;
        volatile bool running;
        readonly SemaphoreSlim slots = new SemaphoreSlim(16);

        readonly Dictionary<string, long> nonces = new Dictionary<string, long>();
        class IpInfo { public int Fails; public long WindowStart; public long BlockedUntil; }
        readonly Dictionary<string, IpInfo> ips = new Dictionary<string, IpInfo>();
        int globalFails; long globalWindow; long globalBlockedUntil;

        class Pending { public byte[] PhonePub, PcPub, Z; public string Name; }
        class Pairing
        {
            public string Code; public long Expires; public bool Done; public string DeviceName;
            public bool Guest; public List<string> Perms; public int Hours; // what the new phone may do, and for how long
            public readonly Dictionary<string, Pending> P = new Dictionary<string, Pending>();
        }
        Pairing pairing;
        readonly object pl = new object();
        readonly object unlockLock = new object();
        long lastSave;

        // shutdown / restart scheduled by a phone; Windows waits PowerDelaySec, until then it can be cancelled
        public const int PowerDelaySec = 30;
        readonly object powerLock = new object();
        string powerKind;
        long powerAt;

        const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // 32 symbols, 5 bit each

        // Requests signed before this start are refused: the replay cache does not survive a restart.
        readonly long startMs = K.NowMs();

        readonly PowerTimer timer;
        Timer tick;

        public Core(IHost h) { host = h; timer = new PowerTimer(h, SchedulePower); }

        // ------------------------------------------------------------------ server
        public void Start(IPAddress bind, int port)
        {
            listener = new Socket(bind.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            if (bind.AddressFamily == AddressFamily.InterNetworkV6) listener.DualMode = true;
            listener.ExclusiveAddressUse = true;
            listener.Bind(new IPEndPoint(bind, port));
            listener.Listen(32);
            running = true;
            new Thread(AcceptLoop) { IsBackground = true, Name = "http" }.Start();
            SysMon.Start();
            tick = new Timer(_ => { try { Tick(); } catch (Exception ex) { Log.W("Hintergrundprüfung: " + ex.Message); } }, null, 5000, 5000);
            Log.W("Lausche auf Port " + port);
        }

        public void Stop()
        {
            running = false;
            if (tick != null) tick.Dispose();
            SysMon.Stop();
            try { listener.Close(); } catch { }
            RemoteSession r;
            lock (remoteLock) r = activeRemote;
            if (r != null) r.End("Der FernSperre-Dienst wird beendet.");
        }

        static bool AllowedAddress(IPAddress ip, bool test)
        {
            if (IPAddress.IsLoopback(ip)) return test;
            var b = ip.GetAddressBytes();
            if (b.Length == 4)
                return b[0] == 10 ||
                       (b[0] == 172 && (b[1] & 0xF0) == 16) ||
                       (b[0] == 192 && b[1] == 168) ||
                       (b[0] == 100 && (b[1] & 0xC0) == 64); // 100.64.0.0/10 = Tailscale
            // fd7a:115c:a1e0::/48 = Tailscale IPv6
            return b.Length == 16 && b[0] == 0xfd && b[1] == 0x7a && b[2] == 0x11 && b[3] == 0x5c && b[4] == 0xa1 && b[5] == 0xe0;
        }

        void AcceptLoop()
        {
            while (running)
            {
                Socket c;
                try { c = listener.Accept(); }
                catch { if (!running) return; Thread.Sleep(100); continue; }
                IPAddress ip;
                try
                {
                    ip = ((IPEndPoint)c.RemoteEndPoint).Address;
                    if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
                }
                catch { Close(c); continue; }
                if (!AllowedAddress(ip, host.Test) || IsBlocked(ip) || !slots.Wait(0)) { Close(c); continue; }
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { Serve(c, ip); GracefulClose(c); }
                    catch { }
                    finally { Close(c); slots.Release(); }
                });
            }
        }

        static void Close(Socket c) { try { c.Close(0); } catch { } }

        // Abortive close (RST) can make HTTP clients silently resend a POST. Finish politely instead.
        static void GracefulClose(Socket c)
        {
            try
            {
                c.Shutdown(SocketShutdown.Send);
                c.ReceiveTimeout = 1000;
                var buf = new byte[256];
                while (c.Receive(buf) > 0) { }
                c.Close();
            }
            catch { }
        }

        void Serve(Socket c, IPAddress ip)
        {
            c.ReceiveTimeout = 5000;
            c.SendTimeout = 5000;
            long deadline = K.NowMs() + 10000;
            using (var ns = new NetworkStream(c, false))
            {
                // headers
                var head = new MemoryStream();
                int matched = 0;
                while (matched < 4)
                {
                    if (head.Length > 8192 || K.NowMs() > deadline) return;
                    int b = ns.ReadByte();
                    if (b < 0) return;
                    head.WriteByte((byte)b);
                    matched = (b == (matched % 2 == 0 ? '\r' : '\n')) ? matched + 1 : (b == '\r' ? 1 : 0);
                }
                var lines = Encoding.ASCII.GetString(head.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None);
                var first = lines[0].Split(' ');
                if (first.Length < 3) return;
                string method = first[0], path = first[1];
                int len = 0;
                foreach (var l in lines.Skip(1))
                {
                    int i = l.IndexOf(':');
                    if (i > 0 && l.Substring(0, i).Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        if (!int.TryParse(l.Substring(i + 1).Trim(), out len)) return;
                }
                if (len < 0 || len > 65536) { Respond(ns, 413, "{}"); return; }
                var body = new byte[len];
                int o = 0;
                while (o < len)
                {
                    if (K.NowMs() > deadline) return;
                    int r = ns.Read(body, o, len - o);
                    if (r <= 0) return;
                    o += r;
                }
                if (method == "GET" && path.StartsWith("/update/")) { ServeUpdate(ns, c, ip, path.Substring(8)); return; }
                if (method == "GET" && path.StartsWith("/remote/")) { RemoteStream(ns, c, ip, path.Substring(8)); return; }
                int code; string resp;
                Handle(ip, method, path, body, out code, out resp);
                Respond(ns, code, resp);
            }
        }

        static void Respond(Stream s, int code, string body)
        {
            var b = Encoding.UTF8.GetBytes(body ?? "{}");
            string reason = code == 200 ? "OK" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : "Error";
            var h = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " " + reason + "\r\nContent-Type: application/json; charset=utf-8\r\n" +
                                            "Content-Length: " + b.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
            s.Write(h, 0, h.Length);
            s.Write(b, 0, b.Length);
            s.Flush();
        }

        // ------------------------------------------------------------------ app update for the phone
        // FernSperre.exe carries the current APK. The phone learns version, size, SHA-256 and a one-time link
        // (valid 10 min) over the encrypted channel, downloads the file here and checks hash + signature itself.
        static byte[] apk;
        static string apkSha, apkName;
        static long apkCode;
        static readonly object apkL = new object();
        readonly Dictionary<string, long> updTokens = new Dictionary<string, long>();

        static bool LoadApk()
        {
            lock (apkL)
            {
                if (apk != null) return true;
                var asm = typeof(Core).Assembly;
                using (var s = asm.GetManifestResourceStream("FernSperre.apk"))
                using (var j = asm.GetManifestResourceStream("apk.json"))
                {
                    if (s == null || j == null) return false;
                    var ms = new MemoryStream();
                    s.CopyTo(ms);
                    var info = Json.Read(new StreamReader(j, Encoding.UTF8).ReadToEnd());
                    apkCode = info.Long("code") ?? 0;
                    apkName = info.Str("name") ?? "?";
                    apk = ms.ToArray();
                    apkSha = Crypto.Hex(Crypto.Sha256(apk));
                }
                return true;
            }
        }

        Dictionary<string, object> UpdateInfo(Device dev, Dictionary<string, object> req, IPAddress ip)
        {
            if (!LoadApk()) return Json.Ok("code", 0);
            if (req.Bool("download") != true)
                return Json.Ok("code", apkCode, "name", apkName, "size", apk.Length, "sha256", apkSha);
            string tok = Crypto.Hex(Crypto.Rand(16));
            long now = K.NowMs();
            lock (updTokens)
            {
                foreach (var k in updTokens.Where(x => x.Value < now).Select(x => x.Key).ToList()) updTokens.Remove(k);
                if (updTokens.Count >= 20) updTokens.Clear();
                updTokens[tok] = now + 10 * 60000;
            }
            Log.W(dev.Name + " (" + ip + "): lädt App-Update " + apkName);
            return Json.Ok("code", apkCode, "name", apkName, "size", apk.Length, "sha256", apkSha, "token", tok);
        }

        void ServeUpdate(Stream ns, Socket c, IPAddress ip, string tok)
        {
            bool ok = false;
            if (Regex.IsMatch(tok, "^[0-9a-f]{32}$"))
                lock (updTokens)
                {
                    long exp;
                    ok = updTokens.TryGetValue(tok, out exp) && exp > K.NowMs();
                    // Claim the link before sending bytes. A retry requests a fresh link.
                    updTokens.Remove(tok);
                }
            if (!ok || !LoadApk()) { Fail(ip, "ungültiger Update-Link"); Respond(ns, 404, "{}"); return; }
            c.SendTimeout = 20000;
            var h = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/vnd.android.package-archive\r\nContent-Length: " +
                                            apk.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
            ns.Write(h, 0, h.Length);
            long end = K.NowMs() + 180000;
            for (int o = 0; o < apk.Length; o += 65536)
            {
                if (K.NowMs() > end) return;
                ns.Write(apk, o, Math.Min(65536, apk.Length - o));
            }
            ns.Flush();
        }

        // ------------------------------------------------------------------ brute force protection
        bool IsBlocked(IPAddress ip)
        {
            long now = K.NowMs();
            lock (ips)
            {
                if (now < globalBlockedUntil) return true;
                IpInfo i;
                return ips.TryGetValue(ip.ToString(), out i) && now < i.BlockedUntil;
            }
        }

        void Fail(IPAddress ip, string why)
        {
            long now = K.NowMs();
            lock (ips)
            {
                IpInfo i;
                if (!ips.TryGetValue(ip.ToString(), out i)) ips[ip.ToString()] = i = new IpInfo { WindowStart = now };
                if (now - i.WindowStart > 10 * 60000) { i.WindowStart = now; i.Fails = 0; }
                i.Fails++;
                if (i.Fails >= 5)
                {
                    i.BlockedUntil = now + 30 * 60000;
                    Log.W("Gesperrt für 30 min: " + ip + " (zu viele Fehlversuche)");
                    host.Notify("Warnung: wiederholte falsche Zugriffe von " + ip + " – Adresse für 30 Minuten gesperrt.");
                }
                // across all addresses: 30 failures in 10 min shut the door for everyone for 15 min
                if (now - globalWindow > 10 * 60000) { globalWindow = now; globalFails = 0; }
                if (++globalFails >= 30)
                {
                    globalBlockedUntil = now + 15 * 60000;
                    Log.W("Alle Zugriffe für 15 min gesperrt (viele Fehlversuche)");
                }
            }
            Log.W("Abgewiesen: " + ip + " – " + why);
        }

        void Success(IPAddress ip)
        {
            lock (ips) ips.Remove(ip.ToString());
        }

        // ------------------------------------------------------------------ routing
        void Handle(IPAddress ip, string method, string path, byte[] body, out int code, out string resp)
        {
            code = 404; resp = "{}";
            if (method != "POST") return;
            try
            {
                Dictionary<string, object> r;
                try { r = Json.Read(Encoding.UTF8.GetString(body)); }
                catch { Fail(ip, "kaputte Anfrage"); code = 400; return; }
                switch (path)
                {
                    case "/api": Api(ip, r, out code, out resp); break;
                    case "/pair": Pair(ip, r, out code, out resp); break;
                    case "/pair/confirm": PairConfirm(ip, r, out code, out resp); break;
                }
            }
            catch (Exception ex)
            {
                Log.W("Fehler bei Anfrage von " + ip + ": " + ex.Message);
                code = 500; resp = "{}";
            }
        }

        // ------------------------------------------------------------------ pairing
        /// perms null = everything. hours 0 = no end. Guests never unlock and need consent at the PC to control it.
        public string StartPairing(bool guest = false, List<string> perms = null, int hours = 0)
        {
            var rnd = Crypto.Rand(16);
            var code = new string(rnd.Select(b => Alphabet[b & 31]).ToArray()); // 80 bit
            if (guest && perms == null) perms = Perm.GuestDefault.ToList();
            if (perms != null) perms.Remove(Perm.Unlock);
            hours = Math.Max(0, Math.Min(hours, 24 * 90));
            lock (pl) pairing = new Pairing { Code = code, Expires = K.NowMs() + 180000, Guest = guest, Perms = perms, Hours = hours };
            Log.W((guest ? "Gast-Kopplung" : "Kopplung") + " gestartet (3 Minuten offen)");
            return code;
        }

        public void CancelPairing()
        {
            lock (pl) pairing = null;
        }

        public Dictionary<string, object> PairingStatus()
        {
            lock (pl)
            {
                if (pairing == null) return Json.Obj("active", false);
                long left = pairing.Expires - K.NowMs();
                if (left <= 0 && !pairing.Done) { pairing = null; return Json.Obj("active", false, "expired", true); }
                return Json.Obj("active", !pairing.Done, "done", pairing.Done, "device", pairing.DeviceName, "left", Math.Max(0, left / 1000));
            }
        }

        static string CleanName(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "Handy";
            s = Regex.Replace(s, @"[^\p{L}\p{N} ._\-()]", "").Trim();
            if (s.Length > 40) s = s.Substring(0, 40);
            return s.Length == 0 ? "Handy" : s;
        }

        void Pair(IPAddress ip, Dictionary<string, object> r, out int code, out string resp)
        {
            code = 404; resp = "{}";
            lock (pl)
            {
                if (pairing == null || pairing.Done || K.NowMs() > pairing.Expires) return; // looks like any unknown path
                var pub = Crypto.UnB64(r.Str("pub"));
                if (pub == null || pub.Length != 65 || pub[0] != 4) { Fail(ip, "Kopplung: ungültiger Schlüssel"); code = 400; return; }
                if (pairing.P.Count >= 4) { code = 429; return; }
                using (var e = new Crypto.Ecdh())
                {
                    byte[] z;
                    try { z = e.Derive(pub); }
                    catch { Fail(ip, "Kopplung: ungültiger Schlüssel"); code = 400; return; }
                    pairing.P[Crypto.B64(pub)] = new Pending { PhonePub = pub, PcPub = e.PublicRaw, Z = z, Name = CleanName(r.Str("name")) };
                    code = 200;
                    resp = Json.Write(Json.Obj("pub", Crypto.B64(e.PublicRaw), "pc", Store.S.PcId));
                }
            }
        }

        void PairConfirm(IPAddress ip, Dictionary<string, object> r, out int code, out string resp)
        {
            code = 404; resp = "{}";
            Device dev; byte[] master;
            lock (pl)
            {
                if (pairing == null || pairing.Done || K.NowMs() > pairing.Expires) return;
                Pending p;
                string pubKey = r.Str("pub");
                if (pubKey == null || !pairing.P.TryGetValue(pubKey, out p)) return;
                master = Crypto.Hkdf(p.Z, Crypto.U8(pairing.Code),
                    Crypto.Concat(Crypto.U8("FernSperre/v1/pair"), p.PhonePub, p.PcPub), 32);
                var expect = Crypto.Hmac(master, Crypto.U8("phone-confirm"));
                if (!Crypto.Eq(expect, Crypto.UnB64(r.Str("conf"))))
                {
                    pairing = null; // one wrong guess closes the window
                    Array.Clear(master, 0, master.Length);
                    Fail(ip, "Kopplung: falscher Code – Kopplung abgebrochen");
                    host.Notify("Kopplung abgebrochen: falscher Code von " + ip);
                    code = 403;
                    return;
                }
                long nowMs = K.NowMs();
                dev = new Device
                {
                    Id = Crypto.Hex(Crypto.Rand(16)),
                    Name = p.Name,
                    Enc = Crypto.B64(Crypto.Hkdf(master, null, Crypto.U8("FernSperre/v1/enc"), 32)),
                    Mac = Crypto.B64(Crypto.Hkdf(master, null, Crypto.U8("FernSperre/v1/mac"), 32)),
                    Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                    CreatedMs = nowMs,
                    LastSeen = "-",
                };
                if (pairing.Guest) Access.Guest(dev, nowMs, pairing.Perms, pairing.Hours);
                else
                {
                    if (pairing.Perms != null) dev.Rights = pairing.Perms.Where(x => Access.Names.Contains(x)).Distinct().ToArray();
                    if (pairing.Hours > 0) dev.GuestUntil = nowMs + pairing.Hours * 3600000L;
                }
                lock (Store.L) { Store.S.Devices.Add(dev); Store.Save(); }
                pairing.Done = true;
                pairing.DeviceName = dev.Name;
                foreach (var x in pairing.P.Values) Array.Clear(x.Z, 0, x.Z.Length);
                pairing.P.Clear();
            }
            Success(ip);
            Log.W((dev.Guest ? "Gast gekoppelt: " : "Gerät gekoppelt: ") + dev.Name + " (" + ip + ")" +
                  (dev.GuestUntil != 0 ? ", gültig bis " + K.Local(dev.GuestUntil).ToString("dd.MM. HH:mm") : "") + ", Rechte: " + Perm.Describe(dev));
            host.Notify((dev.Guest ? "Gast gekoppelt: " : "Neues Gerät gekoppelt: ") + dev.Name);
            var conf = Crypto.Hmac(master, Crypto.U8("pc-confirm\n" + dev.Id));
            Array.Clear(master, 0, master.Length);
            code = 200;
            resp = Json.Write(Json.Obj("dev", dev.Id, "conf", Crypto.B64(conf)));
        }

        // ------------------------------------------------------------------ authenticated API
        void Api(IPAddress ip, Dictionary<string, object> r, out int code, out string resp)
        {
            code = 403; resp = "{}";
            string d = r.Str("d"), t = r.Str("t"), n = r.Str("n"), iv = r.Str("iv"), c = r.Str("c"), m = r.Str("m");
            if (d == null || t == null || n == null || iv == null || c == null || m == null) { Fail(ip, "unvollständig"); return; }
            Device dev;
            lock (Store.L) dev = Store.S.Devices.FirstOrDefault(x => x.Id == d);
            if (dev == null) { Fail(ip, "unbekanntes Gerät"); return; }
            var macKey = Crypto.UnB64(dev.Mac);
            var encKey = Crypto.UnB64(dev.Enc);
            var expect = Crypto.Hmac(macKey, Crypto.U8("req\n" + d + "\n" + t + "\n" + n + "\n" + iv + "\n" + c));
            if (!Crypto.Eq(expect, Crypto.UnB64(m))) { Fail(ip, "falsche Signatur (" + dev.Name + ")"); return; }

            long ts, now = K.NowMs();
            if (long.TryParse(t, out ts) && ts < startMs)
            {
                Log.W("Abgewiesen: Anfrage von vor dem Dienststart (" + dev.Name + ")");
                return;
            }
            if (!long.TryParse(t, out ts) || Math.Abs(now - ts) > 60000)
            {
                Log.W("Abgewiesen: Uhrzeit weicht ab (" + dev.Name + ")");
                resp = Json.Write(Json.Obj("err", "zeit"));
                return;
            }
            var nb = Crypto.UnB64(n);
            var ivb = Crypto.UnB64(iv);
            var cb = Crypto.UnB64(c);
            if (nb == null || nb.Length != 16 || ivb == null || ivb.Length != 16 || cb == null) { Fail(ip, "ungültige Felder"); return; }
            if (GuestOver(dev, now))
            {
                RemoveExpired();
                resp = Json.Write(Json.Obj("err", "abgelaufen"));
                return;
            }
            lock (nonces)
            {
                foreach (var k in nonces.Where(x => x.Value < now).Select(x => x.Key).ToList()) nonces.Remove(k);
                string key = d + ":" + n;
                if (nonces.ContainsKey(key)) { Fail(ip, "Wiederholung einer alten Anfrage"); return; }
                nonces[key] = now + 130000;
            }
            Success(ip);

            Dictionary<string, object> req;
            try { req = Json.Read(Encoding.UTF8.GetString(Crypto.AesDec(encKey, ivb, cb))); }
            catch { Log.W("Entschlüsselung fehlgeschlagen (" + dev.Name + ")"); return; }

            Dictionary<string, object> result;
            try { result = Exec(dev, req, ip); }
            catch (Exception ex) { result = Json.Err(ex.Message); }

            lock (seen) seen[dev.Id] = new Seen { Ip = ip.ToString(), At = K.NowMs() };
            lock (Store.L)
                if (now - lastSave > 60000) { lastSave = now; Store.Save(); }

            var riv = Crypto.Rand(16);
            var rc = Crypto.AesEnc(encKey, riv, Crypto.U8(Json.Write(result)));
            string sriv = Crypto.B64(riv), src = Crypto.B64(rc);
            var rm = Crypto.Hmac(macKey, Crypto.U8("res\n" + d + "\n" + n + "\n" + sriv + "\n" + src));
            code = 200;
            resp = Json.Write(Json.Obj("iv", sriv, "c", src, "m", Crypto.B64(rm)));
        }

        Dictionary<string, object> Agent(Device dev, string version, Dictionary<string, object> req)
        {
            if (!host.AgentAvailable) return Json.Err("Kein Benutzer am PC angemeldet (Hintergrundprogramm nicht erreichbar).");
            req["deviceId"] = dev.Id;
            req["accessVersion"] = version;
            req["deadline"] = K.NowMs() + 15000;
            return host.AgentCall(req, 15000);
        }

        void NotifyAsync(string text)
        {
            ThreadPool.QueueUserWorkItem(_ => { try { host.Notify(text); } catch { } });
        }

        Dictionary<string, object> Exec(Device dev, Dictionary<string, object> req, IPAddress ip)
        {
            string cmd = req.Str("cmd") ?? "";
            string version;
            bool fresh, guest;
            lock (Store.L)
            {
                long now = K.NowMs();
                if (!Access.Available(dev, now))
                    return cmd == "status" ? Json.Ok("remote", false, "tools", false, "share", false, "control", false, "unlock", false,
                                                     "perms", new List<string>(), "guest", dev.Guest, "device", dev.Name)
                        : Json.Err("Fernzugriff pausiert oder abgelaufen. Bitte am PC freigeben.");
                guest = dev.Guest;
                if (!(cmd == "panic" && !guest) && !Access.Allowed(dev, cmd, now))
                {
                    Log.W(dev.Name + " (" + ip + "): ohne Recht abgewiesen (" + cmd + ")");
                    return Json.Err(cmd == "panic" ? "Ein Gastzugang kann den Notfall-Stopp nicht auslösen."
                        : "Dieses Handy darf das nicht. Die Rechte legst du am PC in der Verwaltung fest.");
                }
                version = Store.S.AccessVersion;
                fresh = now - dev.ActiveAt >= 60000;
                dev.ActiveAt = now;
                dev.LastSeen = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            }
            if (cmd == "panic")
            {
                Panic(dev.Name + " (" + ip + ")", true);
                return Json.Ok("msg", "Notfall-Stopp: Fernzugriff ist aus, der PC wird gesperrt. Wieder einschalten geht nur am PC in der Verwaltung.");
            }
            if (fresh) NotifyAsync("FernSperre verbunden mit " + dev.Name + ".");
            var result = Dispatch(dev, cmd, req, ip, version);
            lock (Store.L)
            {
                long now = K.NowMs();
                if (version != Store.S.AccessVersion || !Access.Allowed(dev, cmd, now))
                    return Json.Err("Freigabe beendet.");
                if (result.Bool("ok") == true && cmd != "status" && cmd != "update-info")
                    dev.LastAction = now;
            }
            return result;
        }

        Dictionary<string, object> Dispatch(Device dev, string cmd, Dictionary<string, object> req, IPAddress ip, string version)
        {
            Dictionary<string, object> res;
            switch (cmd)
            {
                case "status":
                    return Status(dev);

                case "power":
                {
                    object value;
                    int delay = PowerDelaySec;
                    if (req.TryGetValue("delaySec", out value))
                    {
                        if (!(value is int || value is long) || Convert.ToInt64(value) < PowerDelaySec || Convert.ToInt64(value) > 7200)
                            return Json.Err("Bitte eine ganze Zahl zwischen 30 und 7200 Sekunden wählen.");
                        delay = Convert.ToInt32(value);
                    }
                    return PowerCmd(dev, req.Str("action") ?? "", ip, delay, version);
                }

                case "tools":
                case "share":
                {
                    if (!host.AgentAvailable || host.Locked() != false) return Json.Err("Bitte zuerst den PC entsperren.");
                    if (string.IsNullOrWhiteSpace(req.Str("action"))) return Json.Err("Aktion fehlt.");
                    var payload = new Dictionary<string, object>(req);
                    foreach (var key in req.Keys)
                        switch (key.ToLowerInvariant())
                        {
                            case "op": case "deviceid": case "devicename": case "device": case "identity":
                            case "accessversion": case "deadline": case "checkaccess": case "internal":
                                payload.Remove(key);
                                break;
                        }
                    payload["op"] = cmd;
                    payload["deviceId"] = dev.Id;
                    payload["deviceName"] = dev.Name;
                    payload["accessVersion"] = version;
                    long deadline;
                    lock (Store.L) deadline = Math.Min(Access.Deadline(dev), K.NowMs() + 60000);
                    payload["deadline"] = deadline;
                    res = host.AgentCall(payload, 60000);
                    if (host.Locked() != false || K.NowMs() >= deadline) return Json.Err("Freigabe beendet.");
                    return res;
                }

                case "timer":
                    return timer.Set(dev.Name, req.Str("mode"), req.Str("action"), (int)(req.Long("minutes") ?? 0), req.Str("proc"));

                case "timer-cancel":
                    return timer.Cancel(dev.Name);

                case "lock":
                    Log.W(dev.Name + " (" + ip + "): PC sperren");
                    res = Agent(dev, version, Json.Obj("op", "lock"));
                    return res;

                case "unlock":
                {
                    Log.W(dev.Name + " (" + ip + "): PC entsperren angefordert");
                    var s = Store.S;
                    if (!s.UnlockEnabled) return Json.Err("Entsperren per Handy ist am PC ausgeschaltet (Verwaltung).");
                    if (s.Cred == null) return Json.Err("Am PC ist kein Windows-Passwort für das Entsperren hinterlegt.");
                    if (s.PinHash == null) return Json.Err("Am PC ist noch kein Entsperr-Passwort festgelegt (Verwaltung).");
                    string pinErr = CheckPin(dev, req.Str("pw"), ip);
                    if (pinErr != null) return Json.Err(pinErr);
                    if (host.Locked() == false) return Json.Ok("msg", "PC ist schon entsperrt.");
                    if (!Monitor.TryEnter(unlockLock)) return Json.Err("Entsperren läuft bereits.");
                    try
                    {
                        lock (Store.L)
                            if (s.AccessVersion != version || !s.UnlockEnabled || !Access.Allowed(dev, cmd, K.NowMs()))
                                return Json.Err("Freigabe beendet.");
                        string err = host.Unlock(s.Cred);
                        Log.W(dev.Name + ": Entsperren " + (err == null ? "erfolgreich" : "fehlgeschlagen: " + err));
                        if (err == null) NotifyAsync("PC wurde per Handy entsperrt (" + dev.Name + ").");
                        return err == null ? Json.Ok("msg", "Entsperrt.") : Json.Err(err);
                    }
                    finally { Monitor.Exit(unlockLock); }
                }

                case "apps":
                    return Agent(dev, version, Json.Obj("op", "apps"));

                case "update-info":
                    return UpdateInfo(dev, req, ip);

                case "remote-open":
                    return RemoteOpen(dev, req, ip, version);

                case "launch":
                {
                    string id = req.Str("id");
                    if (id == null || !Regex.IsMatch(id, "^[0-9a-f]{16}$")) return Json.Err("Ungültige Auswahl.");
                    res = Agent(dev, version, Json.Obj("op", "launch", "id", id));
                    Log.W(dev.Name + ": Programm öffnen " + (res.Str("name") ?? id));
                    if (res.Bool("ok") == true) NotifyAsync(dev.Name + " hat \"" + res.Str("name") + "\" geöffnet.");
                    return res;
                }

                case "windows":
                    return Agent(dev, version, Json.Obj("op", "windows"));

                case "focus":
                case "minimize":
                case "close":
                {
                    long? h = req.Long("h");
                    if (h == null) return Json.Err("Ungültiges Fenster.");
                    res = Agent(dev, version, Json.Obj("op", cmd, "h", h.Value));
                    if (cmd == "close") Log.W(dev.Name + ": Fenster schließen angefordert");
                    return res;
                }

                case "sysinfo":
                    return SysMon.Info();

                case "procs":
                    return Agent(dev, version, Json.Obj("op", "procs"));

                case "proc-end":
                {
                    string name = req.Str("name");
                    if (name == null || !Regex.IsMatch(name, @"^[\w .()\-+]{1,80}$")) return Json.Err("Ungültiges Programm.");
                    bool force = req.Bool("force") == true;
                    res = Agent(dev, version, Json.Obj("op", "proc-end", "name", name, "force", force));
                    Log.W(dev.Name + " (" + ip + "): Programm " + (force ? "zwangsweise " : "") + "beenden: " + name +
                          (res.Bool("ok") == true ? "" : " – " + res.Str("err")));
                    return res;
                }

                case "media":
                {
                    string key = req.Str("key");
                    if (key != "play" && key != "next" && key != "prev" && key != "stop") return Json.Err("Ungültige Taste.");
                    // Windows takes key presses from programs only on the normal desktop, not on the lock screen
                    if (host.Locked() == true) return Json.Err("Der PC ist gesperrt – Medientasten gehen erst nach dem Entsperren. Die Lautstärke geht trotzdem.");
                    return Agent(dev, version, Json.Obj("op", "media", "key", key));
                }

                case "audio":
                    return Agent(dev, version, Json.Obj("op", "audio"));

                case "audio-set":
                {
                    var a = Json.Obj("op", "audio-set");
                    string target = req.Str("target"); // "master" | "mic" | session id
                    if (target == null || !Regex.IsMatch(target, "^(master|mic|[0-9a-f]{12})$")) return Json.Err("Ungültiges Ziel.");
                    a["target"] = target;
                    long? vol = req.Long("vol");
                    if (vol != null) a["vol"] = (int)Math.Max(0, Math.Min(100, vol.Value));
                    bool? mute = req.Bool("mute");
                    if (mute != null) a["mute"] = mute.Value;
                    return Agent(dev, version, a);
                }
            }
            return Json.Err("Unbekannter Befehl.");
        }

        Dictionary<string, object> Status(Device dev)
        {
            string pk; int left;
            PowerState(out pk, out left);
            bool? locked = host.Locked();
            bool agent = host.AgentAvailable;
            var wake = WakeTargets();
            var timerState = timer.State();
            RemoteSession rs;
            lock (remoteLock) rs = activeRemote;
            long now = K.NowMs();
            Dictionary<string, Seen> online;
            lock (seen) online = new Dictionary<string, Seen>(seen);
            var s = Store.S;
            lock (Store.L)
            {
                var rights = Access.Names.ToDictionary(k => k, k => Access.Granted(dev, k));
                rights["unlock"] &= s.UnlockEnabled && s.Cred != null && s.PinHash != null;
                // a guest does not know the unlock password: a person at the PC decides instead
                rights["control"] &= s.ControlOn && (s.PinHash != null || dev.Guest);
                rights["tools"] &= locked == false && agent;
                rights["share"] &= locked == false && agent;
                var r = Json.Ok("pc", Environment.MachineName, "locked", locked, "agent", agent,
                    "unlock", rights["unlock"], "remote", true, "device", dev.Name, "power", pk, "powerIn", left, "wake", wake,
                    "control", rights["control"], "ask", s.ControlAsk || dev.Guest, "tools", rights["tools"], "share", rights["share"],
                    "permissions", rights, "perms", Perm.Of(dev), "guest", dev.Guest,
                    "guestUntil", dev.GuestUntil, "idleMinutes", dev.IdleMinutes, "expires", dev.GuestUntil,
                    "timer", timerState);
                if (!dev.Guest)
                {
                    // so the owner's phones notice a phone they do not know about
                    var list = new List<object>();
                    foreach (var d in s.Devices)
                    {
                        Seen x;
                        bool on = online.TryGetValue(d.Id, out x) && now - x.At < 120000;
                        list.Add(Json.Obj("name", d.Name, "created", d.Created, "self", d.Id == dev.Id, "guest", d.Guest,
                                          "online", on, "controls", rs != null && !rs.Ended && rs.Dev.Id == d.Id,
                                          "expired", now >= Access.Deadline(d)));
                    }
                    r["devices"] = list;
                }
                return r;
            }
        }

        // ------------------------------------------------------------------ remote control (see RemoteSession)
        // 1. "remote-open" over the normal encrypted API: unlock password, fresh ECDH keys, one-time ticket (30 s).
        // 2. The phone connects to GET /remote/<device>/<ticket> and must prove the session keys with its first
        //    message before anything starts. A ticket seen on the network is useless without those keys.
        class RemoteTicket { public Device Dev; public IPAddress Ip; public byte[] Keys; public long Expires; }
        readonly object remoteLock = new object();
        readonly Dictionary<string, RemoteTicket> remoteTickets = new Dictionary<string, RemoteTicket>();
        RemoteSession activeRemote;
        int asking;
        const int AskSeconds = 20; // the phone waits 30 s for any answer

        Dictionary<string, object> RemoteOpen(Device dev, Dictionary<string, object> req, IPAddress ip, string version)
        {
            Log.W(dev.Name + " (" + ip + "): Fernsteuerung angefordert");
            var s = Store.S;
            if (!s.ControlOn) return Json.Err("Die Fernsteuerung ist am PC ausgeschaltet (Verwaltung).");
            // A guest does not know the owner's unlock password: for guests, a person at the PC decides instead.
            if (s.PinHash == null && !dev.Guest) return Json.Err("Am PC ist noch kein Entsperr-Passwort festgelegt (Verwaltung). Die Fernsteuerung braucht es.");
            var epub = Crypto.UnB64(req.Str("epub"));
            if (epub == null || epub.Length != 65 || epub[0] != 4) return Json.Err("Ungültiger Sitzungsschlüssel.");
            if (!dev.Guest)
            {
                string pinErr = CheckPin(dev, req.Str("pw"), ip);
                if (pinErr != null) return Json.Err(pinErr);
            }
            bool? locked = host.Locked();
            if (locked == true) return Json.Err("Der PC ist gesperrt. Erst entsperren, dann fernsteuern.");
            if (locked == null) return Json.Err("Am PC ist niemand angemeldet.");
            if (!host.AgentAvailable) return Json.Err("Das Hintergrundprogramm am PC startet noch. Bitte gleich nochmal versuchen.");
            lock (remoteLock)
                if (activeRemote != null && !activeRemote.Ended && activeRemote.Dev.Id != dev.Id)
                    return Json.Err("Gerade steuert schon „" + activeRemote.Dev.Name + "“ diesen PC.");
            if (dev.Guest || s.ControlAsk)
            {
                // one question at a time; whoever sits at the PC has AskSeconds to say yes, otherwise it is a no
                if (Interlocked.Exchange(ref asking, 1) != 0) return Json.Err("Am PC wartet schon eine Anfrage auf Antwort.");
                try
                {
                    var a = host.AgentCall(Json.Obj("op", "ask-remote", "device", dev.Name, "guest", dev.Guest, "seconds", AskSeconds,
                                                    "deviceId", dev.Id, "accessVersion", version, "deadline", K.NowMs() + (AskSeconds + 4) * 1000L),
                                           (AskSeconds + 4) * 1000);
                    if (a.Bool("allow") != true)
                    {
                        Log.W(dev.Name + " (" + ip + "): Fernsteuerung am PC " + (a.Bool("ok") == true ? (a.Bool("timeout") == true ? "nicht beantwortet" : "abgelehnt") : "nicht gefragt (" + a.Str("err") + ")"));
                        return Json.Err(a.Bool("ok") != true ? "Am PC konnte niemand gefragt werden: " + a.Str("err")
                                      : a.Bool("timeout") == true ? "Am PC hat niemand geantwortet. Die Fernsteuerung muss dort erlaubt werden."
                                      : "Am PC wurde die Fernsteuerung abgelehnt.");
                    }
                    Log.W(dev.Name + " (" + ip + "): Fernsteuerung am PC erlaubt");
                }
                finally { Interlocked.Exchange(ref asking, 0); }
                lock (Store.L)
                    if (Store.S.AccessVersion != version || !Access.Allowed(dev, "remote-open", K.NowMs()))
                        return Json.Err("Die Fernsteuerung wurde am PC inzwischen ausgeschaltet.");
            }

            byte[] z, pcPub;
            using (var e = new Crypto.Ecdh())
            {
                try { z = e.Derive(epub); }
                catch { Fail(ip, "Fernsteuerung: ungültiger Schlüssel"); return Json.Err("Ungültiger Sitzungsschlüssel."); }
                pcPub = e.PublicRaw;
            }
            string ticket = Crypto.Hex(Crypto.Rand(16));
            var macKey = Crypto.UnB64(dev.Mac);
            var salt = Crypto.Hmac(macKey, Crypto.U8("remote\n" + dev.Id + "\n" + ticket));
            var keys = Crypto.Hkdf(z, salt, Crypto.Concat(Crypto.U8("FernSperre/v1/remote"), epub, pcPub), 128);
            Array.Clear(z, 0, z.Length);
            Array.Clear(salt, 0, salt.Length);
            long now = K.NowMs();
            lock (remoteLock)
            {
                foreach (var k in remoteTickets.Where(x => x.Value.Expires < now).Select(x => x.Key).ToList())
                {
                    Array.Clear(remoteTickets[k].Keys, 0, 128);
                    remoteTickets.Remove(k);
                }
                if (remoteTickets.Count >= 8) return Json.Err("Zu viele offene Anfragen. Bitte kurz warten.");
                remoteTickets[ticket] = new RemoteTicket { Dev = dev, Ip = ip, Keys = keys, Expires = now + 30000 };
            }
            return Json.Ok("epub", Crypto.B64(pcPub), "ticket", ticket);
        }

        void RemoteStream(NetworkStream ns, Socket c, IPAddress ip, string rest)
        {
            var m = Regex.Match(rest, "^([0-9a-f]{32})/([0-9a-f]{32})$");
            RemoteTicket t = null;
            if (m.Success)
                lock (remoteLock)
                {
                    RemoteTicket x;
                    if (remoteTickets.TryGetValue(m.Groups[2].Value, out x) && x.Expires > K.NowMs() &&
                        x.Dev.Id == m.Groups[1].Value && x.Ip.Equals(ip)) t = x;
                }
            if (t == null) { Fail(ip, "ungültige Fernsteuerungs-Anfrage"); Respond(ns, 404, "{}"); return; }
            bool still;
            lock (Store.L) still = Store.S.Devices.Contains(t.Dev) && Access.Allowed(t.Dev, "remote-open", K.NowMs());
            if (!Store.S.RemoteEnabled || !Store.S.ControlOn || !still) { Respond(ns, 403, "{}"); return; } // changed since remote-open

            var h = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nCache-Control: no-store\r\n\r\n");
            ns.Write(h, 0, h.Length);
            ns.Flush();
            c.NoDelay = true;
            c.ReceiveTimeout = 8000;
            c.SendTimeout = 15000;
            RemoteChannel ch;
            lock (remoteLock) ch = new RemoteChannel(ns, t.Keys, true);
            byte[] hello = null;
            try { hello = ch.Read(); } catch { }
            if (hello == null || hello[0] != RM.Ctrl || !RM.FromPhone(hello[0], hello.Length))
            {
                ch.Dispose();
                Fail(ip, "Fernsteuerung: Handy konnte die Sitzungsschlüssel nicht nachweisen");
                return;
            }
            RemoteSession session;
            lock (remoteLock)
            {
                if (!remoteTickets.Remove(m.Groups[2].Value)) { ch.Dispose(); return; } // used meanwhile
                Array.Clear(t.Keys, 0, t.Keys.Length);
                if (activeRemote != null && !activeRemote.Ended && activeRemote.Dev.Id != t.Dev.Id)
                {
                    try { ch.Write(RM.TextMsg(RM.End, "Gerade steuert schon „" + activeRemote.Dev.Name + "“ diesen PC.")); } catch { }
                    ch.Dispose();
                    return;
                }
                if (activeRemote != null) activeRemote.End("Neue Sitzung vom selben Handy.");
                session = activeRemote = new RemoteSession(host, t.Dev, ip, c, ch, hello, Fail);
            }
            Success(ip);
            try { session.Run(); }
            finally { lock (remoteLock) if (activeRemote == session) activeRemote = null; }
        }

        // ------------------------------------------------------------------ emergency stop, sessions, housekeeping
        /// Everything off at once: remote access paused (only the Verwaltung at the PC switches it on again),
        /// an active remote control ends, pairing and open tickets are gone, a sleep timer is cancelled.
        public void Panic(string who, bool lockPc)
        {
            lock (Store.L) { Store.S.RemoteEnabled = false; Access.Invalidate(); Store.Save(); }
            StopPending();
            RemoteSession r;
            lock (remoteLock)
            {
                foreach (var t in remoteTickets.Values) Array.Clear(t.Keys, 0, t.Keys.Length);
                remoteTickets.Clear();
                r = activeRemote;
            }
            if (r != null) r.End("Notfall-Stopp.");
            timer.Cancel(null);
            Log.W("NOTFALL-STOPP durch " + who + ": Fernzugriff pausiert" + (lockPc ? ", PC wird gesperrt" : ""));
            if (lockPc && host.AgentAvailable) ThreadPool.QueueUserWorkItem(_ => { try { host.AgentCall(Json.Obj("op", "lock", "internal", true), 5000); } catch { } });
            NotifyAsync("Notfall-Stopp (" + who + "): Fernzugriff ist aus. Wieder einschalten geht nur in der Verwaltung.");
        }

        /// From the Verwaltung: end the running remote control.
        public bool EndRemote(string reason)
        {
            RemoteSession r;
            lock (remoteLock) r = activeRemote;
            if (r == null || r.Ended) return false;
            r.End(reason);
            return true;
        }

        class Seen { public string Ip; public long At; }
        readonly Dictionary<string, Seen> seen = new Dictionary<string, Seen>();

        /// For the Verwaltung: who was here when and from where, and who is controlling right now.
        public Dictionary<string, object> Sessions()
        {
            var on = new Dictionary<string, object>();
            long now = K.NowMs();
            lock (seen)
                foreach (var kv in seen)
                    on[kv.Key] = Json.Obj("ip", kv.Value.Ip, "ago", (now - kv.Value.At) / 1000);
            RemoteSession r;
            lock (remoteLock) r = activeRemote;
            object ctl = r == null || r.Ended ? null
                : Json.Obj("id", r.Dev.Id, "name", r.Dev.Name, "ip", r.Ip.ToString(), "since", K.Local(r.Started).ToString("HH:mm"));
            return Json.Obj("seen", on, "control", ctl, "timer", timer.State());
        }

        /// A guest's time is over: the phone is removed for good (other phones with an end date only pause).
        public static bool GuestOver(Device d, long now) { return d.Guest && d.GuestUntil != 0 && now >= d.GuestUntil; }

        /// Guest phones whose time is over are removed for good.
        public void RemoveExpired()
        {
            long now = K.NowMs();
            List<Device> gone;
            lock (Store.L)
            {
                gone = Store.S.Devices.Where(d => GuestOver(d, now)).ToList();
                if (gone.Count == 0) return;
                foreach (var d in gone) Store.S.Devices.Remove(d);
                Access.Invalidate();
                Store.Save();
            }
            foreach (var d in gone)
            {
                lock (seen) seen.Remove(d.Id);
                Log.W("Gastzugang abgelaufen, Gerät entfernt: " + d.Name);
                NotifyAsync("Gastzugang abgelaufen: " + d.Name + " wurde entfernt.");
            }
        }

        /// Every 5 s.
        public void Tick()
        {
            RemoveExpired();
            timer.Tick();
        }

        public string StopPending()
        {
            CancelPairing();
            lock (updTokens) updTokens.Clear();
            lock (powerLock)
            {
                if (powerKind == null || powerAt <= K.NowMs()) return null;
                string error = host.Power("cancel", 0, null);
                if (error == null) powerKind = null;
                return error;
            }
        }

        void PowerState(out string kind, out int secondsLeft)
        {
            lock (powerLock)
            {
                long now = K.NowMs();
                if (powerKind != null && now > powerAt + 15000) powerKind = null; // long over (or Windows refused)
                kind = powerKind;
                secondsLeft = powerKind == null ? 0 : (int)Math.Max(0, (powerAt - now + 999) / 1000);
            }
        }

        Dictionary<string, object> PowerCmd(Device dev, string action, IPAddress ip, int delay, string version)
        {
            if (action != "shutdown" && action != "restart" && action != "cancel") return Json.Err("Ungültige Aktion.");
            lock (powerLock)
            {
                lock (Store.L)
                    if (Store.S.AccessVersion != version || !Access.Allowed(dev, "power", K.NowMs()))
                        return Json.Err("Freigabe beendet.");
                if (action != "cancel")
                {
                    string e = SchedulePower(action, dev.Name + " (" + ip + ")", delay);
                    if (e != null) return Json.Err(e);
                    bool restart = action == "restart";
                    return Json.Ok("msg", "PC " + (restart ? "startet" : "fährt") + " in " + delay + " Sekunden " + (restart ? "neu." : "herunter."),
                                   "power", action, "powerIn", delay);
                }
                string err = host.Power("cancel", 0, null);
                if (err != null) return Json.Err(err);
                powerKind = null;
            }
            Log.W(dev.Name + " (" + ip + "): Herunterfahren/Neustart abgebrochen");
            NotifyAsync("Herunterfahren/Neustart wurde per Handy abgebrochen (" + dev.Name + ").");
            return Json.Ok("msg", "Abgebrochen – der PC bleibt an.", "power", null, "powerIn", 0);
        }

        /// For the sleep timer: shutdown or restart with the normal warning time.
        string SchedulePower(string action, string who) { return SchedulePower(action, who, PowerDelaySec); }

        /// Shutdown or restart with Windows' own warning; null = scheduled, otherwise the reason it is not.
        string SchedulePower(string action, string who, int delay)
        {
            lock (powerLock)
            {
                string pk; int left;
                PowerState(out pk, out left);
                if (pk != null)
                    return "Es ist schon " + (pk == "restart" ? "ein Neustart" : "das Herunterfahren") + " geplant – erst abbrechen.";
                bool restart = action == "restart";
                // the name ends up in Windows' own warning: keep it to plain characters
                string w = who ?? "";
                int cut = w.IndexOf(" (");
                if (cut > 0) w = w.Substring(0, cut); // no address in Windows' warning
                w = Regex.Replace(w, @"[^\p{L}\p{N} ._-]", "").Trim();
                if (w.Length > 50) w = w.Substring(0, 50);
                string comment = "FernSperre: " + (w.Length > 0 ? w : "Handy") + " hat " +
                                 (restart ? "einen Neustart" : "das Herunterfahren") + " angefordert.";
                string e = host.Power(action, delay, comment);
                if (e != null) return e;
                powerKind = action;
                powerAt = K.NowMs() + delay * 1000L;
            }
            Log.W(who + ": PC " + (action == "restart" ? "neu starten" : "herunterfahren") + " in " + delay + " s");
            NotifyAsync("PC " + (action == "restart" ? "startet" : "fährt") + " in " + delay + " Sekunden " + (action == "restart" ? "neu" : "herunter") +
                        " (" + who + "). Abbrechen geht in der App.");
            return null;
        }

        /// Own unlock password: 3 wrong = 5 min pause, 6 wrong = unlock switched off until re-enabled at the PC.
        string CheckPin(Device dev, string pw, IPAddress ip)
        {
            var s = Store.S;
            long now = K.NowMs();
            lock (Store.L)
                if (now < s.PinBlockedUntil)
                    return "Zu viele falsche Entsperr-Passwörter. Wieder möglich ab " +
                           DateTime.Now.AddMilliseconds(s.PinBlockedUntil - now).ToString("HH:mm") + " Uhr.";
            if (string.IsNullOrEmpty(pw)) return "Bitte das Entsperr-Passwort eingeben.";
            bool ok = Store.PinMatches(pw);
            lock (Store.L)
            {
                if (ok)
                {
                    if (s.PinFails != 0) { s.PinFails = 0; Store.Save(); }
                    return null;
                }
                s.PinFails++;
                Log.W(dev.Name + " (" + ip + "): falsches Entsperr-Passwort (" + s.PinFails + ". Fehlversuch)");
                string msg;
                if (s.PinFails >= 6)
                {
                    // both things the password guards go off, or guessing could simply go on through the other one
                    s.UnlockEnabled = false;
                    s.ControlOn = false;
                    s.PinFails = 0;
                    s.PinBlockedUntil = 0;
                    msg = "Falsches Entsperr-Passwort. Entsperren und Fernsteuern per Handy sind jetzt abgeschaltet – am PC in der Verwaltung wieder einschalten.";
                    Log.W("Entsperren und Fernsteuerung per Handy abgeschaltet (6 falsche Entsperr-Passwörter)");
                    NotifyAsync("Entsperren und Fernsteuerung per Handy wurden abgeschaltet: 6 falsche Entsperr-Passwörter von " + dev.Name + ".");
                }
                else if (s.PinFails % 3 == 0)
                {
                    s.PinBlockedUntil = now + 5 * 60000;
                    msg = "Falsches Entsperr-Passwort. Entsperren und Fernsteuern sind jetzt 5 Minuten gesperrt.";
                    NotifyAsync("Warnung: 3 falsche Entsperr-Passwörter von " + dev.Name + ".");
                }
                else msg = "Falsches Entsperr-Passwort (noch " + (3 - s.PinFails % 3) + " Versuch(e) bis zur Pause).";
                Store.Save();
                return msg;
            }
        }

        // ------------------------------------------------------------------ info for the admin window
        public static List<string> Addresses()
        {
            var list = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    {
                        var ip = a.Address;
                        if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (!AllowedAddress(ip, false)) continue;
                        bool ts = ip.GetAddressBytes()[0] == 100;
                        list.Add(ip + (ts ? "  (Tailscale – von unterwegs)" : "  (Heimnetz – " + ni.Name + ")"));
                    }
                }
            }
            catch { }
            return list;
        }

        // ------------------------------------------------------------------ wake-on-LAN
        // What the phone needs to switch this PC on again: MAC, address and broadcast of every wired adapter
        // in the home network. Wi-Fi and virtual adapters (Hyper-V, VPN, Tailscale) never wake a PC that is off.
        static readonly object wakeLock = new object();
        static List<Dictionary<string, object>> wakeList;
        static DateTime wakeUntil;

        public static List<Dictionary<string, object>> WakeTargets()
        {
            lock (wakeLock)
            {
                if (wakeList != null && DateTime.UtcNow < wakeUntil) return wakeList;
                var list = new List<Dictionary<string, object>>();
                try
                {
                    foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (ni.OperationalStatus != OperationalStatus.Up) continue;
                        var t = ni.NetworkInterfaceType;
                        if (t != NetworkInterfaceType.Ethernet && t != NetworkInterfaceType.GigabitEthernet &&
                            t != NetworkInterfaceType.FastEthernetT && t != NetworkInterfaceType.FastEthernetFx) continue;
                        if (Regex.IsMatch(ni.Description + " " + ni.Name,
                                "virtual|hyper-v|vethernet|vmware|virtualbox|tap-|tailscale|wintun|wireguard|vpn|bluetooth|loopback",
                                RegexOptions.IgnoreCase)) continue;
                        byte[] mac = ni.GetPhysicalAddress().GetAddressBytes();
                        if (mac.Length != 6 || mac.All(x => x == 0) || (mac[0] & 1) != 0) continue;
                        foreach (var a in ni.GetIPProperties().UnicastAddresses)
                        {
                            var ip = a.Address;
                            if (ip.AddressFamily != AddressFamily.InterNetwork || !AllowedAddress(ip, false)) continue;
                            byte[] b = ip.GetAddressBytes();
                            if (b[0] == 100) continue; // Tailscale: the packet has to come from the home network
                            byte[] m = a.IPv4Mask == null ? null : a.IPv4Mask.GetAddressBytes();
                            if (m == null || m.Length != 4 || m.All(x => x == 0)) m = new byte[] { 255, 255, 255, 0 };
                            int prefix = 0;
                            foreach (byte x in m) for (int i = 7; i >= 0; i--) if ((x >> i & 1) == 1) prefix++;
                            var bc = new byte[4];
                            for (int i = 0; i < 4; i++) bc[i] = (byte)(b[i] | ~m[i]);
                            list.Add(Json.Obj("mac", BitConverter.ToString(mac).Replace("-", ""), "ip", ip.ToString(),
                                              "bc", new IPAddress(bc).ToString(), "prefix", prefix));
                            break;
                        }
                    }
                }
                catch { }
                wakeList = list;
                wakeUntil = DateTime.UtcNow.AddSeconds(60);
                return list;
            }
        }
    }
}
