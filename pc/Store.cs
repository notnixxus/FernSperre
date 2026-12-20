using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace FernSperre
{
    public class Device
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Enc { get; set; }
        public string Mac { get; set; }
        public string Created { get; set; }
        public string LastSeen { get; set; }
        public string[] Rights { get; set; } // null = a pairing from before rights existed (see Access.Legacy)
        public long GuestUntil { get; set; }  // epoch ms, 0 = no end; afterwards the phone can do nothing until changed at the PC
        public int IdleMinutes { get; set; }  // access ends after this many minutes without a command, 0 = never
        public long LastAction { get; set; }
        public bool Guest { get; set; }       // guest access: never unlock, remote control only with consent at the PC
        public long CreatedMs { get; set; }
        internal long ActiveAt; // short-lived indicator, never restored on restart
        // read once from the 1.12 test build (branch claude/erweiterungen), moved into Rights/GuestUntil on load
        public List<string> Perms { get; set; }
        public long Expires { get; set; }
    }

    /// Display names and helpers on top of Access (which stores and checks the rights).
    static class Perm
    {
        public const string Lock = "lock", Unlock = "unlock", Power = "power", Apps = "apps", Windows = "windows",
                            Control = "control", Media = "media", System = "system", Tools = "tools", Share = "share";
        public static string[] All { get { return Access.Names; } }
        public static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { Lock, "Sperren" }, { Unlock, "Entsperren" }, { Power, "Herunterfahren, Neustart, Timer" },
            { Apps, "Programme öffnen" }, { Windows, "Fenster und Programme beenden" }, { Control, "Fernsteuerung" },
            { Media, "Medien und Lautstärke" }, { System, "Systemmonitor und Taskmanager" },
            { Tools, "Präsentation, Updates (mit Freigabe)" }, { Share, "Dateiaustausch (mit Freigabe)" }
        };
        public static readonly Dictionary<string, string> Short = new Dictionary<string, string>
        {
            { Lock, "Sperren" }, { Unlock, "Entsperren" }, { Power, "Ausschalten" }, { Apps, "Programme" },
            { Windows, "Fenster" }, { Control, "Fernsteuerung" }, { Media, "Medien" }, { System, "System" },
            { Tools, "Werkzeuge" }, { Share, "Dateien" }
        };
        public static readonly string[] GuestDefault = { Lock, Media, System };

        public static bool Has(Device d, string p)
        {
            if (d == null) return false;
            if (d.Guest && p == Unlock) return false; // the Windows password is never a guest's business
            return Access.Granted(d, p);
        }

        public static List<string> Of(Device d)
        {
            return All.Where(p => Has(d, p)).ToList();
        }

        /// Known names only, in the usual order.
        public static List<string> Clean(System.Collections.IEnumerable list)
        {
            var set = new HashSet<string>();
            if (list != null) foreach (var o in list) if (o is string) set.Add((string)o);
            return All.Where(set.Contains).ToList();
        }

        public static string Describe(Device d)
        {
            var have = Of(d);
            if (have.Count == All.Length) return "Alles";
            if (have.Count == 0) return "Nichts";
            return string.Join(", ", have.Select(p => Short[p]));
        }
    }

    public class Cred
    {
        public string User { get; set; }
        public string Domain { get; set; }
        public string Sid { get; set; }
        public string PassBlob { get; set; } // DPAPI, separately protected
        public bool DomainOk { get; set; }   // this spelling of the account has unlocked the PC at least once
    }

    public class State
    {
        public string PcId { get; set; }
        public bool RemoteEnabled { get; set; }
        internal string AccessVersion = Guid.NewGuid().ToString("N");
        public bool UnlockEnabled { get; set; }
        public bool ControlOn { get; set; } // remote control of the whole PC allowed (Verwaltung, off by default)
        public bool ControlAsk { get; set; } // every remote-control session has to be allowed at the PC (guests: always)
        public Cred Cred { get; set; }
        public List<Device> Devices { get; set; }
        // own unlock password (PBKDF2-SHA256), asked by the app before every unlock
        public string PinSalt { get; set; }
        public string PinHash { get; set; }
        public int PinIterations { get; set; }
        public int PinFails { get; set; }
        public long PinBlockedUntil { get; set; }
    }

    /// All secrets live here. In the service this runs as SYSTEM, so DPAPI "CurrentUser"
    /// means only SYSTEM can decrypt; the folder is additionally limited to SYSTEM + Administrators.
    static class Store
    {
        static string path;
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("FernSperre/state/v1");
        static readonly byte[] PwEntropy = Encoding.UTF8.GetBytes("FernSperre/password/v1");
        public static readonly object L = new object();
        public static State S;

        public static void Load(string dir)
        {
            path = Path.Combine(dir, "zustand.dat");
            lock (L)
            {
                if (File.Exists(path))
                {
                    try
                    {
                        var raw = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
                        S = Json.Read<State>(Encoding.UTF8.GetString(raw));
                        Array.Clear(raw, 0, raw.Length);
                    }
                    catch (Exception ex)
                    {
                        Log.W("Gespeicherter Zustand unlesbar (" + ex.Message + "), starte neu.");
                        try { File.Move(path, path + ".kaputt-" + DateTime.Now.Ticks); } catch { }
                        S = null;
                    }
                }
                if (S == null) S = new State { RemoteEnabled = true, UnlockEnabled = false };
                if (S.Devices == null) S.Devices = new List<Device>();
                foreach (var d in S.Devices)
                {
                    // never widen: a restricted phone of the 1.12 test build stays restricted
                    if (d.Perms != null && d.Rights == null) d.Rights = d.Perms.Where(x => Access.Names.Contains(x)).Distinct().ToArray();
                    if (d.Expires > 0 && d.GuestUntil == 0) d.GuestUntil = d.Expires;
                    if (d.Guest && d.Rights != null) d.Rights = d.Rights.Where(x => x != Perm.Unlock).ToArray();
                    d.Perms = null; d.Expires = 0;
                }
                if (string.IsNullOrEmpty(S.PcId)) S.PcId = Crypto.Hex(Crypto.Rand(16));
                Save();
            }
        }

        public static void Save()
        {
            lock (L)
            {
                if (path == null) return; // not loaded (tests): never write somewhere unexpected
                var raw = Encoding.UTF8.GetBytes(Json.Write(S));
                var enc = ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser);
                Array.Clear(raw, 0, raw.Length);
                var tmp = path + ".neu";
                File.WriteAllBytes(tmp, enc);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
        }

        public const int PinIter = 200000;

        public static void SetPin(string pin)
        {
            lock (L)
            {
                var salt = Crypto.Rand(16);
                S.PinSalt = Crypto.B64(salt);
                S.PinHash = Crypto.B64(Crypto.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, PinIter));
                S.PinIterations = PinIter;
                S.PinFails = 0;
                S.PinBlockedUntil = 0;
                Save();
            }
        }

        public static bool PinMatches(string pin)
        {
            string salt, hash; int it;
            lock (L) { salt = S.PinSalt; hash = S.PinHash; it = S.PinIterations > 0 ? S.PinIterations : PinIter; }
            if (hash == null || salt == null) return false;
            return Crypto.Eq(Crypto.Pbkdf2(Encoding.UTF8.GetBytes(pin), Crypto.UnB64(salt), it), Crypto.UnB64(hash));
        }

        public static string ProtectPassword(string pw)
        {
            var raw = Encoding.Unicode.GetBytes(pw);
            try { return Convert.ToBase64String(ProtectedData.Protect(raw, PwEntropy, DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(raw, 0, raw.Length); }
        }

        /// UTF-16 bytes; caller must wipe.
        public static byte[] UnprotectPassword(string blob)
        {
            return ProtectedData.Unprotect(Convert.FromBase64String(blob), PwEntropy, DataProtectionScope.CurrentUser);
        }

        /// SYSTEM + Administrators only, no inheritance from ProgramData.
        public static void SecureDir(string dir)
        {
            Directory.CreateDirectory(dir);
            var sec = new DirectorySecurity();
            sec.SetAccessRuleProtection(true, false);
            var inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
            sec.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            Directory.SetAccessControl(dir, sec);
        }
    }
}
