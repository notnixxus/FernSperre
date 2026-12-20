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
    private final String encAlias;
    private final String macAlias;

    KeyVault(ProfileIndex index) {
        if (index.active().isEmpty()) throw new IllegalStateException("Kein PC ausgewählt.");
        encAlias = "fernsperre.enc" + index.suffix();
        macAlias = "fernsperre.mac" + index.suffix();
    }
    private static final int AUTH_SECONDS = 120;

    private static KeyStore ks() throws Exception {
        KeyStore k = KeyStore.getInstance("AndroidKeyStore");
        k.load(null);
        return k;
    }

    /** Imports the keys and wipes the given arrays. */
    boolean store(byte[] enc, byte[] mac) throws Exception {
        try {
            KeyStore k = ks();
            try {
                put(k, true, enc, mac);
                return true; // StrongBox
            } catch (Exception strongBoxMissing) {
                delete();
                try {
                    put(k, false, enc, mac);
                    return false;
                } catch (Exception failure) {
                    delete();
                    throw failure;
                }
            }
        } finally {
            Arrays.fill(enc, (byte) 0);
            Arrays.fill(mac, (byte) 0);
        }
    }

    private void put(KeyStore k, boolean strongBox, byte[] enc, byte[] mac) throws Exception {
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
        k.setEntry(encAlias, new KeyStore.SecretKeyEntry(new SecretKeySpec(enc, "AES")), pe.build());
        k.setEntry(macAlias, new KeyStore.SecretKeyEntry(new SecretKeySpec(mac, "HmacSHA256")), pm.build());
    }

    void delete() throws Exception {
        KeyStore k = ks();
        if (k.containsAlias(encAlias)) k.deleteEntry(encAlias);
        if (k.containsAlias(macAlias)) k.deleteEntry(macAlias);
    }

    private static SecretKey key(String alias) throws Exception {
        SecretKey s = (SecretKey) ks().getKey(alias, null);
        if (s == null) throw new IllegalStateException("Schlüssel fehlt – bitte neu koppeln.");
        return s;
    }

    @Override
    public byte[][] encrypt(byte[] plain) throws Exception {
        Cipher c = Cipher.getInstance("AES/CBC/PKCS7Padding");
        c.init(Cipher.ENCRYPT_MODE, key(encAlias));
        byte[] ct = c.doFinal(plain);
        return new byte[][]{c.getIV(), ct};
    }

    @Override
    public byte[] decrypt(byte[] iv, byte[] ct) throws Exception {
        Cipher c = Cipher.getInstance("AES/CBC/PKCS7Padding");
        c.init(Cipher.DECRYPT_MODE, key(encAlias), new IvParameterSpec(iv));
        return c.doFinal(ct);
    }

    @Override
    public byte[] mac(byte[] data) throws Exception {
        Mac m = Mac.getInstance("HmacSHA256");
        m.init(key(macAlias));
        return m.doFinal(data);
    }
}
