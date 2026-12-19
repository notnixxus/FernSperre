package de.notnixxus.fernsperre;

import android.security.keystore.KeyProperties;
import android.security.keystore.KeyProtection;

import java.security.KeyStore;
import java.util.Arrays;

import javax.crypto.Cipher;
import javax.crypto.Mac;
import javax.crypto.SecretKey;
import javax.crypto.spec.IvParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/**
 * The two session keys live only in the Android hardware keystore (StrongBox if the phone has one).
 * They cannot be exported, only work while the phone is unlocked, and only for 120 s after
 * fingerprint/face/PIN confirmation.
 */
final class KeyVault implements Proto.Keys {
    private static final String ENC = "fernsperre.enc";
    private static final String MAC = "fernsperre.mac";
    private static final int AUTH_SECONDS = 120;

    private static KeyStore ks() throws Exception {
        KeyStore k = KeyStore.getInstance("AndroidKeyStore");
        k.load(null);
        return k;
    }

    static boolean present() {
        try {
            KeyStore k = ks();
            return k.containsAlias(ENC) && k.containsAlias(MAC);
        } catch (Exception e) {
            return false;
        }
    }

    /** Imports the keys and wipes the given arrays. */
    static boolean store(byte[] enc, byte[] mac) throws Exception {
        try {
            KeyStore k = ks();
            try {
                put(k, true, enc, mac);
                return true; // StrongBox
            } catch (Exception strongBoxMissing) {
                delete();
                put(k, false, enc, mac);
                return false;
            }
        } finally {
            Arrays.fill(enc, (byte) 0);
            Arrays.fill(mac, (byte) 0);
        }
    }

    private static void put(KeyStore k, boolean strongBox, byte[] enc, byte[] mac) throws Exception {
        int auth = KeyProperties.AUTH_BIOMETRIC_STRONG | KeyProperties.AUTH_DEVICE_CREDENTIAL;
        KeyProtection.Builder pe = new KeyProtection.Builder(KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_CBC)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_PKCS7)
                .setRandomizedEncryptionRequired(true)
                .setUserAuthenticationRequired(true)
                .setUserAuthenticationParameters(AUTH_SECONDS, auth)
                .setUnlockedDeviceRequired(true);
        KeyProtection.Builder pm = new KeyProtection.Builder(KeyProperties.PURPOSE_SIGN)
                .setUserAuthenticationRequired(true)
                .setUserAuthenticationParameters(AUTH_SECONDS, auth)
                .setUnlockedDeviceRequired(true);
        if (strongBox) {
            // importing into StrongBox exists from Android 12; Android 11 takes the normal hardware keystore
            if (android.os.Build.VERSION.SDK_INT < 31) throw new IllegalStateException("StrongBox-Import erst ab Android 12");
            pe.setIsStrongBoxBacked(true);
            pm.setIsStrongBoxBacked(true);
        }
        k.setEntry(ENC, new KeyStore.SecretKeyEntry(new SecretKeySpec(enc, "AES")), pe.build());
        k.setEntry(MAC, new KeyStore.SecretKeyEntry(new SecretKeySpec(mac, "HmacSHA256")), pm.build());
    }

    static void delete() {
        try {
            KeyStore k = ks();
            if (k.containsAlias(ENC)) k.deleteEntry(ENC);
            if (k.containsAlias(MAC)) k.deleteEntry(MAC);
        } catch (Exception ignored) {
        }
    }

    private static SecretKey key(String alias) throws Exception {
        SecretKey s = (SecretKey) ks().getKey(alias, null);
        if (s == null) throw new IllegalStateException("Schlüssel fehlt – bitte neu koppeln.");
        return s;
    }

    @Override
    public byte[][] encrypt(byte[] plain) throws Exception {
        Cipher c = Cipher.getInstance("AES/CBC/PKCS7Padding");
        c.init(Cipher.ENCRYPT_MODE, key(ENC));
        byte[] ct = c.doFinal(plain);
        return new byte[][]{c.getIV(), ct};
    }

    @Override
    public byte[] decrypt(byte[] iv, byte[] ct) throws Exception {
        Cipher c = Cipher.getInstance("AES/CBC/PKCS7Padding");
        c.init(Cipher.DECRYPT_MODE, key(ENC), new IvParameterSpec(iv));
        return c.doFinal(ct);
    }

    @Override
    public byte[] mac(byte[] data) throws Exception {
        Mac m = Mac.getInstance("HmacSHA256");
        m.init(key(MAC));
        return m.doFinal(data);
    }
}
