using System;
using System.Collections.Generic;
using System.IO;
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
        public string[] Rights { get; set; } // null = a pre-policy pairing
        public long GuestUntil { get; set; }
        public int IdleMinutes { get; set; }
        public long LastAction { get; set; }
        internal long ActiveAt; // short-lived indicator, never restored on restart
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
        public bool LiveOff { get; set; } // live picture of windows forbidden (Verwaltung)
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
                if (string.IsNullOrEmpty(S.PcId)) S.PcId = Crypto.Hex(Crypto.Rand(16));
                Save();
            }
        }

        public static void Save()
        {
            lock (L)
            {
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
