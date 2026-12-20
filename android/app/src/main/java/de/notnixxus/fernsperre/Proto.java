package de.notnixxus.fernsperre;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.math.BigInteger;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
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
import java.util.Base64;
import java.util.List;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import javax.crypto.KeyAgreement;
import javax.crypto.Mac;
import javax.crypto.spec.SecretKeySpec;

/**
 * FernSperre protocol, plain Java (runs on Android and on a desktop JVM for tests).
 * Pairing: ECDH P-256 + 80-bit one-time code (HKDF salt) with key confirmation.
 * Requests: AES-256-CBC + HMAC-SHA256 (encrypt-then-MAC), timestamp + nonce against replay,
 * response MAC bound to the request nonce.
 */
public final class Proto {
    private Proto() {}

    public static final int PORT = 47811;
    private static final SecureRandom RNG = new SecureRandom();
    private static final byte[] ZERO_SALT = new byte[32];

    /** Key operations; on Android backed by the hardware keystore. */
    public interface Keys {
        /** returns {iv, ciphertext} */
        byte[][] encrypt(byte[] plain) throws Exception;
        byte[] decrypt(byte[] iv, byte[] ct) throws Exception;
        byte[] mac(byte[] data) throws Exception;
    }

    public static final class ProtoException extends Exception {
        public final boolean unreachable;
        public ProtoException(String msg, boolean unreachable) { super(msg); this.unreachable = unreachable; }
    }

    // ------------------------------------------------------------ helpers
    static byte[] u8(String s) { return s.getBytes(StandardCharsets.UTF_8); }
    static String b64(byte[] b) { return Base64.getEncoder().encodeToString(b); }
    static byte[] unb64(String s) { return s == null ? null : Base64.getDecoder().decode(s); }

    static byte[] hmac(byte[] key, byte[] data) throws Exception {
        Mac m = Mac.getInstance("HmacSHA256");
        m.init(new SecretKeySpec(key, "HmacSHA256"));
        return m.doFinal(data);
    }

    static byte[] hkdf(byte[] ikm, byte[] salt, byte[] info, int len) throws Exception {
        byte[] prk = hmac(salt == null || salt.length == 0 ? ZERO_SALT : salt, ikm);
        byte[] okm = new byte[len];
        byte[] t = new byte[0];
        int pos = 0;
        for (int i = 1; pos < len; i++) {
            byte[] in = new byte[t.length + info.length + 1];
            System.arraycopy(t, 0, in, 0, t.length);
            System.arraycopy(info, 0, in, t.length, info.length);
            in[in.length - 1] = (byte) i;
            t = hmac(prk, in);
            int c = Math.min(t.length, len - pos);
            System.arraycopy(t, 0, okm, pos, c);
            pos += c;
        }
        Arrays.fill(prk, (byte) 0);
        return okm;
    }

    static byte[] concat(byte[]... parts) {
        int n = 0;
        for (byte[] p : parts) n += p.length;
        byte[] r = new byte[n];
        int o = 0;
        for (byte[] p : parts) { System.arraycopy(p, 0, r, o, p.length); o += p.length; }
        return r;
    }

    static byte[] fixed32(BigInteger v) {
        byte[] b = v.toByteArray();
        byte[] r = new byte[32];
        if (b.length > 32) System.arraycopy(b, b.length - 32, r, 0, 32);
        else System.arraycopy(b, 0, r, 32 - b.length, b.length);
        return r;
    }

    static String esc(String s) {
        StringBuilder sb = new StringBuilder();
        for (char c : s.toCharArray()) {
            if (c == '"' || c == '\\') sb.append('\\').append(c);
            else if (c < 0x20) sb.append(String.format("\\u%04x", (int) c));
            else sb.append(c);
        }
        return sb.toString();
    }

    /** Reads a string field whose value has no escapes (base64, hex, known words). */
    static String field(String json, String key) {
        Matcher m = Pattern.compile("\"" + Pattern.quote(key) + "\"\\s*:\\s*\"([^\"\\\\]*)\"").matcher(json);
        return m.find() ? m.group(1) : null;
    }

    public static String normalizeCode(String code) {
        return code == null ? "" : code.toUpperCase().replaceAll("[^A-Z0-9]", "");
    }

    // ------------------------------------------------------------ HTTP
    static final class Resp { int code; String body; }

    /** Downloads exactly `size` bytes from GET path (first reachable host) into out, feeding md. */
    public static void download(List<String> hosts, String path, long size, OutputStream out, MessageDigest md,
                         java.util.function.IntConsumer progress) throws ProtoException {
        String last = "kein PC-Adresse eingetragen";
        for (String h0 : hosts) {
            String h = h0.trim();
            if (h.isEmpty()) continue;
            HttpURLConnection c = null;
            try {
                String hostPart = h.contains(":") && !h.startsWith("[") && h.chars().filter(ch -> ch == ':').count() > 1 ? "[" + h + "]" : h;
                URL url = new URL("http://" + hostPart + (hostPart.matches(".*:\\d+$") ? "" : ":" + PORT) + path);
                c = (HttpURLConnection) url.openConnection();
                c.setConnectTimeout(2500);
                c.setReadTimeout(30000);
                c.setUseCaches(false);
                try {
                    c.connect();
                } catch (Exception e) {
                    last = h + ": nicht erreichbar";
                    continue;
                }
                if (c.getResponseCode() != 200) throw new ProtoException("Der PC hat den Download abgelehnt (" + c.getResponseCode() + ").", false);
                if (c.getContentLengthLong() != size) throw new ProtoException("Update hat die falsche Größe.", false);
                long got = 0;
                int lastPct = -1;
                try (InputStream is = c.getInputStream()) {
                    byte[] buf = new byte[65536];
                    int n;
                    while ((n = is.read(buf)) > 0) {
                        got += n;
                        if (got > size) throw new ProtoException("Update ist zu groß.", false);
                        out.write(buf, 0, n);
                        md.update(buf, 0, n);
                        int pct = (int) (got * 100 / size);
                        if (pct != lastPct && progress != null) progress.accept(lastPct = pct);
                    }
                }
                if (got != size) throw new ProtoException("Download abgebrochen – bitte nochmal versuchen.", false);
                return;
            } catch (ProtoException e) {
                throw e;
            } catch (Exception e) {
                throw new ProtoException("Download abgebrochen: " + e.getMessage(), false);
            } finally {
                if (c != null) c.disconnect();
            }
        }
        throw new ProtoException("PC nicht erreichbar (" + last + ")", true);
    }

    /** Tries each host; moves on only when the connection itself fails (never re-sends a request that arrived). */
    static Resp post(List<String> hosts, String path, String body, int[] usedHost) throws ProtoException {
        String last = "kein PC-Adresse eingetragen";
        for (int i = 0; i < hosts.size(); i++) {
            String h = hosts.get(i).trim();
            if (h.isEmpty()) continue;
            HttpURLConnection c = null;
            try {
                String hostPart = h.contains(":") && !h.startsWith("[") && h.chars().filter(ch -> ch == ':').count() > 1 ? "[" + h + "]" : h;
                URL url = new URL("http://" + hostPart + (hostPart.matches(".*:\\d+$") ? "" : ":" + PORT) + path);
                c = (HttpURLConnection) url.openConnection();
                c.setConnectTimeout(2500);
                c.setReadTimeout(30000);
                c.setRequestMethod("POST");
                c.setDoOutput(true);
                c.setUseCaches(false);
                c.setInstanceFollowRedirects(false);
                c.setRequestProperty("Content-Type", "application/json");
                try {
                    c.connect();
                } catch (Exception e) {
                    java.util.regex.Matcher em = java.util.regex.Pattern.compile("E[A-Z]{2,}( \\([^)]*\\))?").matcher(String.valueOf(e.getMessage()));
                    last = h + ": nicht erreichbar, " + (em.find() ? em.group() : e.getClass().getSimpleName());
                    continue;
                }
                if (usedHost != null) usedHost[0] = i;
                byte[] b = u8(body);
                try (OutputStream os = c.getOutputStream()) { os.write(b); }
                Resp r = new Resp();
                r.code = c.getResponseCode();
                InputStream is = r.code < 400 ? c.getInputStream() : c.getErrorStream();
                ByteArrayOutputStream bo = new ByteArrayOutputStream();
                if (is != null) {
                    byte[] buf = new byte[8192];
                    int n;
                    while ((n = is.read(buf)) > 0) {
                        bo.write(buf, 0, n);
                        if (bo.size() > 8 * 1024 * 1024) throw new ProtoException("Antwort zu groß", false);
                    }
                    is.close();
                }
                r.body = new String(bo.toByteArray(), StandardCharsets.UTF_8);
                return r;
            } catch (ProtoException e) {
                throw e;
            } catch (Exception e) {
                throw new ProtoException("Verbindung abgebrochen: " + e.getMessage(), false);
            } finally {
                if (c != null) c.disconnect();
            }
        }
        throw new ProtoException("PC nicht erreichbar (" + last + ")", true);
    }

    // ------------------------------------------------------------ pairing
    public static final class Paired {
        public String deviceId, pcId;
        public byte[] encKey, macKey; // caller imports into the keystore and wipes these
        public int hostIndex;
    }

    public static Paired pair(List<String> hosts, String code, String deviceName) throws Exception {
        String c = normalizeCode(code);
        if (c.length() != 16) throw new ProtoException("Der Kopplungscode hat 16 Zeichen (z. B. ABCD-EFGH-JKLM-NPQR).", false);

        KeyPairGenerator g = KeyPairGenerator.getInstance("EC");
        g.initialize(new ECGenParameterSpec("secp256r1"), RNG);
        KeyPair kp = g.generateKeyPair();
        ECPublicKey my = (ECPublicKey) kp.getPublic();
        byte[] myRaw = concat(new byte[]{4}, fixed32(my.getW().getAffineX()), fixed32(my.getW().getAffineY()));

        int[] hi = {0};
        Resp r = post(hosts, "/pair", "{\"v\":1,\"pub\":\"" + b64(myRaw) + "\",\"name\":\"" + esc(deviceName) + "\"}", hi);
        if (r.code == 404) throw new ProtoException("Am PC ist gerade keine Kopplung offen. In der Verwaltung \"Handy koppeln\" klicken.", false);
        if (r.code != 200) throw new ProtoException("PC lehnt die Kopplung ab (" + r.code + ").", false);
        byte[] pcRaw = unb64(field(r.body, "pub"));
        String pcId = field(r.body, "pc");
        if (pcRaw == null || pcRaw.length != 65 || pcRaw[0] != 4 || pcId == null) throw new ProtoException("Ungültige Antwort vom PC.", false);

        ECPoint w = new ECPoint(new BigInteger(1, Arrays.copyOfRange(pcRaw, 1, 33)), new BigInteger(1, Arrays.copyOfRange(pcRaw, 33, 65)));
        PublicKey pcPub = KeyFactory.getInstance("EC").generatePublic(new ECPublicKeySpec(w, my.getParams()));
        KeyAgreement ka = KeyAgreement.getInstance("ECDH");
        ka.init(kp.getPrivate());
        ka.doPhase(pcPub, true);
        byte[] zRaw = ka.generateSecret();
        byte[] z = MessageDigest.getInstance("SHA-256").digest(zRaw);
        Arrays.fill(zRaw, (byte) 0);

        byte[] master = hkdf(z, u8(c), concat(u8("FernSperre/v1/pair"), myRaw, pcRaw), 32);
        Arrays.fill(z, (byte) 0);
        byte[] conf = hmac(master, u8("phone-confirm"));
        List<String> one = java.util.Collections.singletonList(hosts.get(hi[0]));
        r = post(one, "/pair/confirm", "{\"pub\":\"" + b64(myRaw) + "\",\"conf\":\"" + b64(conf) + "\"}", null);
        if (r.code == 403) throw new ProtoException("Falscher Kopplungscode. Die Kopplung am PC ist damit beendet – bitte neu starten.", false);
        if (r.code != 200) throw new ProtoException("Kopplung fehlgeschlagen (" + r.code + ").", false);
        String dev = field(r.body, "dev");
        byte[] pcConf = unb64(field(r.body, "conf"));
        if (dev == null || !dev.matches("[0-9a-f]{32}") || !MessageDigest.isEqual(pcConf, hmac(master, u8("pc-confirm\n" + dev))))
            throw new ProtoException("Der PC konnte sich nicht ausweisen – Kopplung abgebrochen.", false);

        Paired p = new Paired();
        p.deviceId = dev;
        p.pcId = pcId;
        p.encKey = hkdf(master, null, u8("FernSperre/v1/enc"), 32);
        p.macKey = hkdf(master, null, u8("FernSperre/v1/mac"), 32);
        p.hostIndex = hi[0];
        Arrays.fill(master, (byte) 0);
        return p;
    }

    // ------------------------------------------------------------ requests
    /** Sends a JSON command; returns the decrypted JSON answer. */
    public static String call(List<String> hosts, String deviceId, Keys keys, String payloadJson, int[] usedHost) throws Exception {
        String t = Long.toString(System.currentTimeMillis());
        byte[] nb = new byte[16];
        RNG.nextBytes(nb);
        String n = b64(nb);
        byte[][] enc = keys.encrypt(u8(payloadJson));
        String iv = b64(enc[0]), c = b64(enc[1]);
        String m = b64(keys.mac(u8("req\n" + deviceId + "\n" + t + "\n" + n + "\n" + iv + "\n" + c)));
        String body = "{\"d\":\"" + deviceId + "\",\"t\":\"" + t + "\",\"n\":\"" + n + "\",\"iv\":\"" + iv + "\",\"c\":\"" + c + "\",\"m\":\"" + m + "\"}";
        Resp r = post(hosts, "/api", body, usedHost);
        if (r.code == 403) {
            if ("zeit".equals(field(r.body, "err")))
                throw new ProtoException("Uhrzeit von Handy und PC weicht mehr als 1 Minute ab. Bitte automatische Uhrzeit einschalten.", false);
            if ("abgelaufen".equals(field(r.body, "err")))
                throw new ProtoException("Der Gastzugang ist abgelaufen. Für neuen Zugriff muss dieses Handy am PC neu gekoppelt werden.", false);
            throw new ProtoException("Zugriff verweigert. Wurde dieses Handy am PC entfernt? Dann neu koppeln.", false);
        }
        if (r.code != 200) throw new ProtoException("PC meldet Fehler " + r.code + ".", false);
        String riv = field(r.body, "iv"), rc = field(r.body, "c"), rm = field(r.body, "m");
        if (riv == null || rc == null || rm == null) throw new ProtoException("Ungültige Antwort.", false);
        byte[] expect = keys.mac(u8("res\n" + deviceId + "\n" + n + "\n" + riv + "\n" + rc));
        if (!MessageDigest.isEqual(expect, unb64(rm))) throw new ProtoException("Antwort war nicht vom gekoppelten PC – verworfen.", false);
        return new String(keys.decrypt(unb64(riv), unb64(rc)), StandardCharsets.UTF_8);
    }
}
