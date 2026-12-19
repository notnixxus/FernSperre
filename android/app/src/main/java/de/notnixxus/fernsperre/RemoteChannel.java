package de.notnixxus.fernsperre;

import java.io.Closeable;
import java.io.EOFException;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.math.BigInteger;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.KeyFactory;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.MessageDigest;
import java.security.PublicKey;
import java.security.SecureRandom;
import java.security.interfaces.ECPublicKey;
import java.security.spec.ECGenParameterSpec;
import java.security.spec.ECPoint;
import java.security.spec.ECPublicKeySpec;
import java.util.Arrays;

import javax.crypto.Cipher;
import javax.crypto.KeyAgreement;
import javax.crypto.Mac;
import javax.crypto.spec.IvParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/**
 * Encrypted, authenticated message stream of one remote-control session (same format as RemoteChannel in the
 * PC program). Plain Java, so it also runs on a desktop JVM for tests.
 *
 * Keys: 128 bytes from a fresh ECDH per session: [phone->pc enc][phone->pc mac][pc->phone enc][pc->phone mac].
 * Per message: u32 length (big endian) | AES-256-CTR ciphertext | HMAC-SHA256 tag.
 * Counter block: direction | sequence (8 bytes) | 0 0 0 | block counter (4 bytes, from 0).
 * The tag covers direction, sequence, length and ciphertext; sequences count from 0 per direction.
 */
final class RemoteChannel implements Closeable {
    static final int MAX_MSG = 8 * 1024 * 1024;
    static final byte DIR_PHONE_TO_PC = 1, DIR_PC_TO_PHONE = 2;

    // message types (see RM in the PC program)
    static final byte FRAME = 0x01, INFO = 0x02, END = 0x03, PONG = 0x04;
    static final byte ACK = 0x10, MOUSE = 0x11, KEY = 0x12, TEXT = 0x13, CTRL = 0x14, PING = 0x15, BYE = 0x16;

    private static final SecureRandom RNG = new SecureRandom();

    private final InputStream in;
    private final OutputStream out;
    private final byte inDir, outDir;
    private final SecretKeySpec inEnc, outEnc;
    private final Mac inMac, outMac;
    private final Cipher inCtr, outCtr;
    private long inSeq, outSeq;
    private final Object wl = new Object();
    private final Closeable owner;

    RemoteChannel(InputStream in, OutputStream out, byte[] okm, boolean isPc, Closeable owner) throws GeneralSecurityException {
        if (okm == null || okm.length != 128) throw new IllegalArgumentException("Schlüssel");
        this.in = in;
        this.out = out;
        this.owner = owner;
        byte[] p2cEnc = Arrays.copyOfRange(okm, 0, 32), p2cMac = Arrays.copyOfRange(okm, 32, 64);
        byte[] c2pEnc = Arrays.copyOfRange(okm, 64, 96), c2pMac = Arrays.copyOfRange(okm, 96, 128);
        inDir = isPc ? DIR_PHONE_TO_PC : DIR_PC_TO_PHONE;
        outDir = isPc ? DIR_PC_TO_PHONE : DIR_PHONE_TO_PC;
        inEnc = new SecretKeySpec(isPc ? p2cEnc : c2pEnc, "AES");
        outEnc = new SecretKeySpec(isPc ? c2pEnc : p2cEnc, "AES");
        inMac = Mac.getInstance("HmacSHA256");
        inMac.init(new SecretKeySpec(isPc ? p2cMac : c2pMac, "HmacSHA256"));
        outMac = Mac.getInstance("HmacSHA256");
        outMac.init(new SecretKeySpec(isPc ? c2pMac : p2cMac, "HmacSHA256"));
        inCtr = Cipher.getInstance("AES/CTR/NoPadding");
        outCtr = Cipher.getInstance("AES/CTR/NoPadding");
        for (byte[] k : new byte[][]{p2cEnc, p2cMac, c2pEnc, c2pMac}) Arrays.fill(k, (byte) 0);
    }

    private static byte[] counter(byte dir, long seq) {
        byte[] c = new byte[16];
        c[0] = dir;
        for (int i = 0; i < 8; i++) c[1 + i] = (byte) (seq >>> (56 - 8 * i));
        return c; // block counter (last 4 bytes) starts at 0 and never reaches byte 11: at most 8 MB per message
    }

    private static byte[] tag(Mac mac, byte dir, long seq, byte[] buf, int off, int len) {
        byte[] head = new byte[13];
        head[0] = dir;
        for (int i = 0; i < 8; i++) head[1 + i] = (byte) (seq >>> (56 - 8 * i));
        head[9] = (byte) (len >>> 24); head[10] = (byte) (len >>> 16); head[11] = (byte) (len >>> 8); head[12] = (byte) len;
        mac.reset();
        mac.update(head);
        mac.update(buf, off, len);
        return mac.doFinal();
    }

    void write(byte[] msg) throws IOException {
        int len = msg.length;
        if (len <= 0 || len > MAX_MSG) throw new IllegalArgumentException("Nachrichtengröße");
        synchronized (wl) {
            try {
                byte[] buf = new byte[4 + len + 32];
                buf[0] = (byte) (len >>> 24); buf[1] = (byte) (len >>> 16); buf[2] = (byte) (len >>> 8); buf[3] = (byte) len;
                outCtr.init(Cipher.ENCRYPT_MODE, outEnc, new IvParameterSpec(counter(outDir, outSeq)));
                outCtr.doFinal(msg, 0, len, buf, 4);
                byte[] t = tag(outMac, outDir, outSeq, buf, 4, len);
                System.arraycopy(t, 0, buf, 4 + len, 32);
                outSeq++;
                out.write(buf);
                out.flush();
            } catch (GeneralSecurityException e) {
                throw new IOException(e);
            }
        }
    }

    /** The next message; null when the other side closed. Throws SecurityException for anything forged or damaged. */
    byte[] read() throws IOException {
        byte[] head = readExact(4);
        if (head == null) return null;
        int len = ((head[0] & 255) << 24) | ((head[1] & 255) << 16) | ((head[2] & 255) << 8) | (head[3] & 255);
        if (len <= 0 || len > MAX_MSG) throw new SecurityException("Ungültige Länge");
        byte[] body = readExact(len + 32);
        if (body == null) throw new EOFException();
        byte[] t = tag(inMac, inDir, inSeq, body, 0, len);
        int d = 0;
        for (int i = 0; i < 32; i++) d |= t[i] ^ body[len + i];
        if (d != 0) throw new SecurityException("Falsche Signatur");
        byte[] msg = new byte[len];
        try {
            inCtr.init(Cipher.DECRYPT_MODE, inEnc, new IvParameterSpec(counter(inDir, inSeq)));
            inCtr.doFinal(body, 0, len, msg, 0);
        } catch (GeneralSecurityException e) {
            throw new IOException(e);
        }
        inSeq++;
        return msg;
    }

    private byte[] readExact(int n) throws IOException {
        byte[] b = new byte[n];
        int o = 0;
        while (o < n) {
            int r = in.read(b, o, n - o);
            if (r < 0) {
                if (o == 0) return null;
                throw new EOFException();
            }
            o += r;
        }
        return b;
    }

    @Override
    public void close() {
        try {
            if (owner != null) owner.close();
        } catch (IOException ignored) {
        }
    }

    // ------------------------------------------------------------ message helpers (big endian)
    static int i32(byte[] b, int o) { return ((b[o] & 255) << 24) | ((b[o + 1] & 255) << 16) | ((b[o + 2] & 255) << 8) | (b[o + 3] & 255); }
    static int u16(byte[] b, int o) { return ((b[o] & 255) << 8) | (b[o + 1] & 255); }
    static short i16(byte[] b, int o) { return (short) u16(b, o); }
    static void put32(byte[] b, int o, int v) { b[o] = (byte) (v >>> 24); b[o + 1] = (byte) (v >>> 16); b[o + 2] = (byte) (v >>> 8); b[o + 3] = (byte) v; }
    static void put16(byte[] b, int o, int v) { b[o] = (byte) (v >>> 8); b[o + 1] = (byte) v; }

    static byte[] text(byte type, String s) {
        byte[] t = s.getBytes(StandardCharsets.UTF_8);
        byte[] m = new byte[1 + t.length];
        m[0] = type;
        System.arraycopy(t, 0, m, 1, t.length);
        return m;
    }

    static byte[] mouse(int action, int x, int y, int wheel) {
        byte[] m = new byte[12];
        m[0] = MOUSE;
        m[1] = (byte) action;
        put32(m, 2, x);
        put32(m, 6, y);
        put16(m, 10, Math.max(-32768, Math.min(32767, wheel)));
        return m;
    }

    static byte[] key(int vk, boolean down) {
        byte[] m = new byte[4];
        m[0] = KEY;
        put16(m, 1, vk);
        m[3] = (byte) (down ? 1 : 0);
        return m;
    }

    static byte[] ack(int no, int maxW, int quality) {
        byte[] m = new byte[8];
        m[0] = ACK;
        put32(m, 1, no);
        put16(m, 5, maxW);
        m[7] = (byte) quality;
        return m;
    }

    // ------------------------------------------------------------ handshake
    /** One side of the session key exchange: a fresh P-256 key pair that only lives for this handshake. */
    static final class Handshake {
        private final KeyPair kp;
        final byte[] pub; // uncompressed point, 65 bytes

        Handshake() throws GeneralSecurityException {
            KeyPairGenerator g = KeyPairGenerator.getInstance("EC");
            g.initialize(new ECGenParameterSpec("secp256r1"), RNG);
            kp = g.generateKeyPair();
            ECPublicKey my = (ECPublicKey) kp.getPublic();
            pub = Proto.concat(new byte[]{4}, Proto.fixed32(my.getW().getAffineX()), Proto.fixed32(my.getW().getAffineY()));
        }

        /**
         * 128 session-key bytes. salt = HMAC(paired mac key, "remote\n" + device + "\n" + ticket), so only the
         * paired phone and its PC arrive at the same keys, even if someone swapped the public keys on the way.
         */
        byte[] derive(byte[] pcPub, byte[] salt) throws Exception {
            if (pcPub == null || pcPub.length != 65 || pcPub[0] != 4) throw new SecurityException("Ungültiger Schlüssel vom PC.");
            ECPublicKey my = (ECPublicKey) kp.getPublic();
            ECPoint w = new ECPoint(new BigInteger(1, Arrays.copyOfRange(pcPub, 1, 33)), new BigInteger(1, Arrays.copyOfRange(pcPub, 33, 65)));
            PublicKey other = KeyFactory.getInstance("EC").generatePublic(new ECPublicKeySpec(w, my.getParams()));
            KeyAgreement ka = KeyAgreement.getInstance("ECDH");
            ka.init(kp.getPrivate());
            ka.doPhase(other, true);
            byte[] x = ka.generateSecret();
            byte[] z = MessageDigest.getInstance("SHA-256").digest(x);
            Arrays.fill(x, (byte) 0);
            byte[] okm = Proto.hkdf(z, salt, Proto.concat(Proto.u8("FernSperre/v1/remote"), pub, pcPub), 128);
            Arrays.fill(z, (byte) 0);
            return okm;
        }
    }

    /** Splits "host", "host:port", "[v6]:port" or a bare IPv6 address. */
    static InetSocketAddress address(String h) {
        h = h.trim();
        String host = h;
        int port = Proto.PORT;
        if (h.startsWith("[")) {
            int e = h.indexOf(']');
            host = h.substring(1, e);
            if (h.length() > e + 2 && h.charAt(e + 1) == ':') port = Integer.parseInt(h.substring(e + 2));
        } else if (h.indexOf(':') >= 0 && h.indexOf(':') == h.lastIndexOf(':')) {
            host = h.substring(0, h.indexOf(':'));
            port = Integer.parseInt(h.substring(h.indexOf(':') + 1));
        }
        return new InetSocketAddress(host, port);
    }

    /**
     * Opens the picture/input stream for a ticket from "remote-open" and sends the first message (hello),
     * which proves to the PC that this side holds the session keys.
     */
    static RemoteChannel open(String hostEntry, String deviceId, String ticket, byte[] okm, String helloJson) throws Exception {
        if (!deviceId.matches("[0-9a-f]{32}") || !ticket.matches("[0-9a-f]{32}")) throw new SecurityException("Ungültige Antwort vom PC.");
        Socket s = new Socket();
        try {
            s.connect(address(hostEntry), 4000);
            s.setTcpNoDelay(true);
            s.setSoTimeout(15000);
            OutputStream os = s.getOutputStream();
            InputStream is = s.getInputStream();
            os.write(("GET /remote/" + deviceId + "/" + ticket + " HTTP/1.1\r\nHost: fernsperre\r\nConnection: close\r\n\r\n")
                    .getBytes(StandardCharsets.US_ASCII));
            os.flush();
            // response head
            StringBuilder sb = new StringBuilder();
            int matched = 0;
            while (matched < 4) {
                int b = is.read();
                if (b < 0) throw new IOException("Der PC hat die Verbindung geschlossen.");
                if (sb.length() > 4096) throw new IOException("Ungültige Antwort vom PC.");
                sb.append((char) b);
                matched = (b == (matched % 2 == 0 ? '\r' : '\n')) ? matched + 1 : (b == '\r' ? 1 : 0);
            }
            String status = sb.toString();
            if (!status.startsWith("HTTP/1.1 200 ")) {
                if (status.startsWith("HTTP/1.1 404 ")) throw new IOException("Der PC hat die Sitzung nicht angenommen (abgelaufen?). Bitte nochmal versuchen.");
                throw new IOException("Der PC hat die Sitzung abgelehnt.");
            }
            RemoteChannel ch = new RemoteChannel(is, os, okm, false, s);
            ch.write(text(CTRL, helloJson));
            s.setSoTimeout(20000); // the PC answers every ping (5 s): silence for this long means the connection is dead
            return ch;
        } catch (Exception e) {
            try { s.close(); } catch (IOException ignored) { }
            throw e;
        }
    }
}
