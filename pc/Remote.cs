using System;
using System.IO;
using System.Security.Cryptography;

namespace FernSperre
{
    /// Encrypted, authenticated message stream of one remote-control session (phone <-> service).
    ///
    /// Keys: 128 bytes from the session handshake (fresh ECDH per session, so a later theft of the
    /// paired keys does not open recorded sessions): [phone->pc enc][phone->pc mac][pc->phone enc][pc->phone mac].
    /// Wire format per message: u32 length (big endian) | AES-256-CTR ciphertext | HMAC-SHA256 tag (32 bytes).
    /// Counter block: direction (1 byte) | sequence (8 bytes, big endian) | 0 0 0 | block counter (4 bytes).
    /// The tag covers direction, sequence, length and ciphertext; sequences count up from 0 per direction,
    /// so messages can neither be replayed, dropped, reordered nor moved to the other direction.
    sealed class RemoteChannel : IDisposable
    {
        public const int MaxMsg = 8 * 1024 * 1024;
        public const byte DirPhoneToPc = 1, DirPcToPhone = 2;

        readonly Stream s;
        readonly byte inDir, outDir;
        readonly ICryptoTransform inCtr, outCtr;
        readonly HMACSHA256 inMac, outMac;
        readonly Aes inAes, outAes;
        ulong inSeq, outSeq;
        readonly object wl = new object();

        public RemoteChannel(Stream stream, byte[] okm, bool isPc)
        {
            if (okm == null || okm.Length != 128) throw new ArgumentException("Schlüssel");
            s = stream;
            byte[] p2cEnc = Slice(okm, 0), p2cMac = Slice(okm, 32), c2pEnc = Slice(okm, 64), c2pMac = Slice(okm, 96);
            inDir = isPc ? DirPhoneToPc : DirPcToPhone;
            outDir = isPc ? DirPcToPhone : DirPhoneToPc;
            inAes = Ecb(isPc ? p2cEnc : c2pEnc);
            outAes = Ecb(isPc ? c2pEnc : p2cEnc);
            inCtr = inAes.CreateEncryptor();
            outCtr = outAes.CreateEncryptor();
            inMac = new HMACSHA256(isPc ? p2cMac : c2pMac);
            outMac = new HMACSHA256(isPc ? c2pMac : p2cMac);
            foreach (var k in new[] { p2cEnc, p2cMac, c2pEnc, c2pMac }) Array.Clear(k, 0, k.Length);
        }

        static byte[] Slice(byte[] b, int o)
        {
            var r = new byte[32];
            Buffer.BlockCopy(b, o, r, 0, 32);
            return r;
        }

        static Aes Ecb(byte[] key)
        {
            var a = Aes.Create();
            a.Mode = CipherMode.ECB;
            a.Padding = PaddingMode.None;
            a.Key = key;
            return a;
        }

        /// XORs the AES-CTR key stream for (dir, seq) into data.
        static void Ctr(ICryptoTransform ecb, byte dir, ulong seq, byte[] data, int off, int len)
        {
            int blocks = (len + 15) / 16;
            if (blocks == 0) return;
            var ctr = new byte[blocks * 16];
            for (int b = 0; b < blocks; b++)
            {
                int o = b * 16;
                ctr[o] = dir;
                for (int i = 0; i < 8; i++) ctr[o + 1 + i] = (byte)(seq >> (56 - 8 * i));
                ctr[o + 12] = (byte)(b >> 24); ctr[o + 13] = (byte)(b >> 16); ctr[o + 14] = (byte)(b >> 8); ctr[o + 15] = (byte)b;
            }
            var ks = new byte[ctr.Length];
            ecb.TransformBlock(ctr, 0, ctr.Length, ks, 0);
            for (int i = 0; i < len; i++) data[off + i] ^= ks[i];
            Array.Clear(ks, 0, ks.Length);
        }

        static byte[] Tag(HMACSHA256 mac, byte dir, ulong seq, byte[] buf, int ctOff, int len)
        {
            var head = new byte[13];
            head[0] = dir;
            for (int i = 0; i < 8; i++) head[1 + i] = (byte)(seq >> (56 - 8 * i));
            head[9] = (byte)(len >> 24); head[10] = (byte)(len >> 16); head[11] = (byte)(len >> 8); head[12] = (byte)len;
            mac.Initialize();
            mac.TransformBlock(head, 0, head.Length, null, 0);
            mac.TransformFinalBlock(buf, ctOff, len);
            return mac.Hash;
        }

        public void Write(byte[] msg) { Write(msg, 0, msg.Length); }

        public void Write(byte[] msg, int off, int len)
        {
            if (len <= 0 || len > MaxMsg) throw new ArgumentException("Nachrichtengröße");
            lock (wl)
            {
                var buf = new byte[4 + len + 32];
                buf[0] = (byte)(len >> 24); buf[1] = (byte)(len >> 16); buf[2] = (byte)(len >> 8); buf[3] = (byte)len;
                Buffer.BlockCopy(msg, off, buf, 4, len);
                Ctr(outCtr, outDir, outSeq, buf, 4, len);
                var tag = Tag(outMac, outDir, outSeq, buf, 4, len);
                Buffer.BlockCopy(tag, 0, buf, 4 + len, 32);
                outSeq++;
                s.Write(buf, 0, buf.Length);
                s.Flush();
            }
        }

        /// The next message, or null when the other side closed the connection.
        /// Throws CryptographicException for anything that was not written by the other side of this session.
        public byte[] Read()
        {
            var head = ReadExact(4);
            if (head == null) return null;
            int len = (head[0] << 24) | (head[1] << 16) | (head[2] << 8) | head[3];
            if (len <= 0 || len > MaxMsg) throw new CryptographicException("Ungültige Länge");
            var body = ReadExact(len + 32);
            if (body == null) return null;
            var tag = Tag(inMac, inDir, inSeq, body, 0, len);
            int d = 0;
            for (int i = 0; i < 32; i++) d |= tag[i] ^ body[len + i];
            if (d != 0) throw new CryptographicException("Falsche Signatur");
            Ctr(inCtr, inDir, inSeq, body, 0, len);
            inSeq++;
            var msg = new byte[len];
            Buffer.BlockCopy(body, 0, msg, 0, len);
            Array.Clear(body, 0, body.Length);
            return msg;
        }

        byte[] ReadExact(int n)
        {
            var b = new byte[n];
            int o = 0;
            while (o < n)
            {
                int r = s.Read(b, o, n - o);
                if (r <= 0) return null;
                o += r;
            }
            return b;
        }

        public void Dispose()
        {
            inCtr.Dispose(); outCtr.Dispose();
            inAes.Dispose(); outAes.Dispose();
            inMac.Dispose(); outMac.Dispose();
        }
    }

    /// Message types of a remote-control session. Big-endian numbers throughout.
    static class RM
    {
        // PC -> phone
        public const byte Frame = 0x01; // u32 no, u16 fw, u16 fh, u16 sw, u16 sh, i16 cx, i16 cy, u8 flags, u16 n, n * (u16 x, u16 y, u16 w, u16 h, u32 len, JPEG)
        public const byte Info = 0x02;  // UTF-8 JSON (monitors, notes)
        public const byte End = 0x03;   // UTF-8 reason; the connection closes afterwards
        public const byte Pong = 0x04;  // answer to Ping
        // phone -> PC
        public const byte Ack = 0x10;   // u32 no, u16 maxW, u8 quality
        public const byte Mouse = 0x11; // u8 action, i32 x, i32 y, i16 wheel (x/y in pixels of the shown monitor)
        public const byte Key = 0x12;   // u16 vk, u8 down
        public const byte Text = 0x13;  // UTF-8 text to type
        public const byte Ctrl = 0x14;  // UTF-8 JSON: {"op":"hello"|"monitor"|"full", ...}
        public const byte Ping = 0x15;
        public const byte Bye = 0x16;
        // agent <-> service only (never accepted from the phone)
        public const byte UserEnd = 0x7E; // the person at the PC clicked "Beenden"
        public const byte Stop = 0x7D;    // service ends the session

        public static bool FromPhone(byte t, int len)
        {
            switch (t)
            {
                case Ack: return len == 8;
                case Mouse: return len == 12;
                case Key: return len == 4;
                case Text: return len >= 2 && len <= 4097;
                case Ctrl: return len >= 3 && len <= 1025;
                case Ping: return len == 1;
                case Bye: return len == 1;
            }
            return false;
        }

        public static int I32(byte[] b, int o) { return (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]; }
        public static int U16(byte[] b, int o) { return (b[o] << 8) | b[o + 1]; }
        public static short I16(byte[] b, int o) { return (short)((b[o] << 8) | b[o + 1]); }
        public static void Put32(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
        public static void Put16(byte[] b, int o, int v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }

        /// [u32 length LE][message] on the local pipe between service and agent.
        public static void PipeWrite(Stream s, object l, byte[] msg)
        {
            var buf = new byte[4 + msg.Length];
            BitConverter.GetBytes(msg.Length).CopyTo(buf, 0);
            Buffer.BlockCopy(msg, 0, buf, 4, msg.Length);
            lock (l) { s.Write(buf, 0, buf.Length); s.Flush(); }
        }

        public static byte[] PipeRead(Stream s)
        {
            var head = Msg.ReadExact(s, 4, 0);
            if (head == null) return null;
            int len = BitConverter.ToInt32(head, 0);
            if (len <= 0 || len > RemoteChannel.MaxMsg) throw new IOException("Nachricht zu groß");
            return Msg.ReadExact(s, len, 0);
        }

        public static byte[] TextMsg(byte type, string text)
        {
            var t = System.Text.Encoding.UTF8.GetBytes(text ?? "");
            var m = new byte[1 + t.Length];
            m[0] = type;
            Buffer.BlockCopy(t, 0, m, 1, t.Length);
            return m;
        }
    }
}
