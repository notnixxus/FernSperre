using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace FernSperre
{
    static class K
    {
        public const int Port = 47811;
        public const string ServiceName = "FernSperre";
        public const string AgentPipe = "FernSperre.Agent";
        public const string AdminPipe = "FernSperre.Admin";
        public const string CpPipe = "FernSperre.CP";
        public const string RemotePipe = "FernSperre.Remote"; // + "." + 16 random hex digits per session
        public const string PanicPipe = "FernSperre.Notfall";
        public const string CpClsid = "{37B19A62-3F27-4670-9AEB-499671D1E7E0}";
        public const string FirewallRule = "FernSperre";

        public static readonly string InstallDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FernSperre");
        public static string InstallExe { get { return Path.Combine(InstallDir, "FernSperre.exe"); } }
        public static string CpDll { get { return Path.Combine(InstallDir, "FernSperreCP.dll"); } }
        public static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FernSperre");

        public static string SelfExe
        {
            get { return System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; }
        }

        public static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static DateTime Local(long epochMs)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(epochMs).ToLocalTime();
        }

        public static bool SamePath(string a, string b)
        {
            if (a == null || b == null) return false;
            try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
    }

    static class Json
    {
        static readonly JavaScriptSerializer S = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

        public static string Write(object o) { return S.Serialize(o); }
        public static Dictionary<string, object> Read(string s)
        {
            return S.Deserialize<Dictionary<string, object>>(s) ?? new Dictionary<string, object>();
        }
        public static T Read<T>(string s) { return S.Deserialize<T>(s); }

        public static string Str(this Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v as string : null;
        }
        public static long? Long(this Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return null;
            if (v is int) return (int)v;
            if (v is long) return (long)v;
            if (v is decimal) return (long)(decimal)v;
            if (v is double) return (long)(double)v;
            long l;
            if (v is string && long.TryParse((string)v, out l)) return l;
            return null;
        }
        public static bool? Bool(this Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || !(v is bool)) return null;
            return (bool)v;
        }

        public static Dictionary<string, object> Obj(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }
        public static Dictionary<string, object> Ok(params object[] kv)
        {
            var d = Obj(kv);
            d["ok"] = true;
            return d;
        }
        public static Dictionary<string, object> Err(string msg)
        {
            return Obj("ok", false, "err", msg);
        }
    }

    static class Log
    {
        static string file;
        static readonly object L = new object();
        public static bool Console;

        public static void Init(string dir) { file = dir == null ? null : Path.Combine(dir, "protokoll.txt"); Verlauf.Init(dir); }

        public static void W(string msg)
        {
            lock (L)
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " +
                              (msg ?? "").Replace("\r", " ").Replace("\n", " ");
                if (Console) System.Console.WriteLine(line);
                if (file == null) return;
                try
                {
                    var fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > 512 * 1024)
                    {
                        var lines = File.ReadAllLines(file);
                        File.WriteAllLines(file, lines.Skip(lines.Length / 2));
                    }
                    File.AppendAllText(file, line + "\r\n", Encoding.UTF8);
                }
                catch { }
            }
        }

        public static string Tail(int n)
        {
            lock (L)
            {
                try
                {
                    if (file == null || !File.Exists(file)) return "";
                    var lines = File.ReadAllLines(file);
                    return string.Join("\r\n", lines.Skip(Math.Max(0, lines.Length - n)).Reverse());
                }
                catch (Exception ex) { return "Protokoll nicht lesbar: " + ex.Message; }
            }
        }
    }

    static class Crypto
    {
        static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();
        public static readonly byte[] ZeroSalt = new byte[32];

        public static byte[] Rand(int n)
        {
            var b = new byte[n];
            lock (Rng) Rng.GetBytes(b);
            return b;
        }

        public static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        public static byte[] U8(string s) { return Encoding.UTF8.GetBytes(s); }
        public static string B64(byte[] b) { return Convert.ToBase64String(b); }
        public static byte[] UnB64(string s)
        {
            if (s == null) return null;
            try { return Convert.FromBase64String(s); } catch { return null; }
        }

        public static byte[] Hmac(byte[] key, byte[] data)
        {
            using (var h = new HMACSHA256(key)) return h.ComputeHash(data);
        }

        public static byte[] Sha256(byte[] data)
        {
            using (var h = SHA256.Create()) return h.ComputeHash(data);
        }

        // RFC 5869
        public static byte[] Hkdf(byte[] ikm, byte[] salt, byte[] info, int len)
        {
            var prk = Hmac(salt == null || salt.Length == 0 ? ZeroSalt : salt, ikm);
            var okm = new byte[len];
            var t = new byte[0];
            int pos = 0;
            for (byte i = 1; pos < len; i++)
            {
                var input = new byte[t.Length + info.Length + 1];
                Buffer.BlockCopy(t, 0, input, 0, t.Length);
                Buffer.BlockCopy(info, 0, input, t.Length, info.Length);
                input[input.Length - 1] = i;
                t = Hmac(prk, input);
                int c = Math.Min(t.Length, len - pos);
                Buffer.BlockCopy(t, 0, okm, pos, c);
                pos += c;
            }
            Array.Clear(prk, 0, prk.Length);
            return okm;
        }

        // PBKDF2-HMAC-SHA256, one 32-byte block (Rfc2898DeriveBytes with SHA-256 needs .NET 4.7.2)
        public static byte[] Pbkdf2(byte[] pw, byte[] salt, int iter)
        {
            using (var h = new HMACSHA256(pw))
            {
                var u = h.ComputeHash(Concat(salt, new byte[] { 0, 0, 0, 1 }));
                var t = (byte[])u.Clone();
                for (int i = 1; i < iter; i++)
                {
                    u = h.ComputeHash(u);
                    for (int j = 0; j < t.Length; j++) t[j] ^= u[j];
                }
                return t;
            }
        }

        public static bool Eq(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        public static byte[] AesEnc(byte[] key, byte[] iv, byte[] plain)
        {
            using (var a = new AesCryptoServiceProvider { Key = key, IV = iv, Mode = CipherMode.CBC, Padding = PaddingMode.PKCS7 })
            using (var e = a.CreateEncryptor()) return e.TransformFinalBlock(plain, 0, plain.Length);
        }

        public static byte[] AesDec(byte[] key, byte[] iv, byte[] ct)
        {
            using (var a = new AesCryptoServiceProvider { Key = key, IV = iv, Mode = CipherMode.CBC, Padding = PaddingMode.PKCS7 })
            using (var d = a.CreateDecryptor()) return d.TransformFinalBlock(ct, 0, ct.Length);
        }

        public static byte[] Concat(params byte[][] parts)
        {
            var r = new byte[parts.Sum(p => p.Length)];
            int o = 0;
            foreach (var p in parts) { Buffer.BlockCopy(p, 0, r, o, p.Length); o += p.Length; }
            return r;
        }

        // ECDH P-256. Public keys travel as raw uncompressed points (0x04 || X || Y).
        // Returns SHA-256 of the shared X coordinate.
        public sealed class Ecdh : IDisposable
        {
            readonly ECDiffieHellmanCng k;
            public readonly byte[] PublicRaw;

            public Ecdh()
            {
                k = new ECDiffieHellmanCng(256);
                k.KeyDerivationFunction = ECDiffieHellmanKeyDerivationFunction.Hash;
                k.HashAlgorithm = CngAlgorithm.Sha256;
                var blob = k.PublicKey.ToByteArray(); // ECK1 magic(4) len(4) X Y
                PublicRaw = new byte[65];
                PublicRaw[0] = 4;
                Buffer.BlockCopy(blob, 8, PublicRaw, 1, 64);
            }

            public byte[] Derive(byte[] peerRaw)
            {
                if (peerRaw == null || peerRaw.Length != 65 || peerRaw[0] != 4)
                    throw new ArgumentException("Ungültiger Schlüssel");
                var blob = new byte[72];
                BitConverter.GetBytes(0x314B4345).CopyTo(blob, 0); // BCRYPT_ECDH_PUBLIC_P256_MAGIC
                BitConverter.GetBytes(32).CopyTo(blob, 4);
                Buffer.BlockCopy(peerRaw, 1, blob, 8, 64);
                using (var pub = ECDiffieHellmanCngPublicKey.FromByteArray(blob, CngKeyBlobFormat.EccPublicBlob))
                    return k.DeriveKeyMaterial(pub);
            }

            public void Dispose() { k.Dispose(); }
        }
    }
}
