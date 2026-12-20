package de.notnixxus.fernsperre;

import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInfo;
import android.content.pm.PackageInstaller;
import android.content.pm.PackageManager;
import android.content.pm.Signature;
import android.os.Build;

import org.json.JSONObject;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.HashSet;
import java.util.List;
import java.util.function.IntConsumer;

/**
 * App update from the paired PC.
 * 1. Version, size, SHA-256 and a one-time link come over the encrypted, signed channel.
 * 2. The file is downloaded from the PC and must match size and SHA-256 exactly.
 * 3. It must be this app (package + version) signed with this app's own key.
 * 4. Android's installer checks the signature once more (same key or no update).
 */
final class Updater {
    private Updater() {}

    static long versionCode(Context c) {
        try { return c.getPackageManager().getPackageInfo(c.getPackageName(), 0).getLongVersionCode(); }
        catch (PackageManager.NameNotFoundException e) { return 0; }
    }

    static String versionName(Context c) {
        try { return c.getPackageManager().getPackageInfo(c.getPackageName(), 0).versionName; }
        catch (PackageManager.NameNotFoundException e) { return "?"; }
    }

    static void run(Context ctx, List<String> hosts, String dev, Proto.Keys keys, IntConsumer progress) throws Exception {
        String data = Proto.call(hosts, dev, keys, "{\"cmd\":\"update-info\",\"download\":true}", null);
        JSONObject info = new JSONObject(data);
        if (!info.optBoolean("ok", false)) throw new IllegalStateException(info.optString("err", "Der PC bietet kein Update an."));
        long code = info.optLong("code", 0), size = info.optLong("size", 0);
        String sha = info.optString("sha256", ""), tok = info.optString("token", "");
        if (!ctx.getPackageName().equals(info.optString("pkg", ctx.getPackageName())))
            throw new IllegalStateException("Der PC bringt die andere App-Variante mit (" + info.optString("pkg") + ").");
        if (code <= versionCode(ctx)) throw new IllegalStateException("Die App ist schon aktuell.");
        if (size <= 0 || size > 64L * 1024 * 1024 || !sha.matches("[0-9a-f]{64}") || !tok.matches("[0-9a-f]{32}"))
            throw new IllegalStateException("Ungültige Update-Angaben vom PC.");

        File f = new File(ctx.getCacheDir(), "update.apk");
        try {
            MessageDigest md = MessageDigest.getInstance("SHA-256");
            try (OutputStream o = new FileOutputStream(f)) {
                Proto.download(hosts, "/update/" + tok, size, o, md, progress);
            }
            if (!hex(md.digest()).equals(sha)) throw new SecurityException("Prüfsumme stimmt nicht – Update verworfen.");

            PackageManager pm = ctx.getPackageManager();
            PackageInfo nu = pm.getPackageArchiveInfo(f.getPath(), PackageManager.GET_SIGNING_CERTIFICATES);
            PackageInfo me = pm.getPackageInfo(ctx.getPackageName(), PackageManager.GET_SIGNING_CERTIFICATES);
            if (nu == null || !ctx.getPackageName().equals(nu.packageName) || nu.getLongVersionCode() != code)
                throw new SecurityException("Die Datei ist nicht das erwartete FernSperre-Update – verworfen.");
            // Android refuses a differently signed update anyway; this check gives a clear message first.
            if (nu.signingInfo != null && !sameSigners(nu, me))
                throw new SecurityException("Das Update ist nicht mit dem FernSperre-Schlüssel signiert – verworfen.");

            install(ctx, f);
        } finally {
            //noinspection ResultOfMethodCallIgnored
            f.delete();
        }
    }

    private static boolean sameSigners(PackageInfo a, PackageInfo b) {
        if (a.signingInfo == null || b.signingInfo == null) return false;
        Signature[] x = a.signingInfo.getApkContentsSigners(), y = b.signingInfo.getApkContentsSigners();
        return x != null && y != null && x.length > 0 && new HashSet<>(Arrays.asList(x)).equals(new HashSet<>(Arrays.asList(y)));
    }

    private static void install(Context ctx, File f) throws Exception {
        PackageInstaller pi = ctx.getPackageManager().getPackageInstaller();
        PackageInstaller.SessionParams p = new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        p.setAppPackageName(ctx.getPackageName());
        p.setSize(f.length());
        if (Build.VERSION.SDK_INT >= 31) p.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED);
        int id = pi.createSession(p);
        boolean committed = false;
        try (PackageInstaller.Session s = pi.openSession(id)) {
            try (OutputStream o = s.openWrite("base.apk", 0, f.length()); InputStream in = new FileInputStream(f)) {
                byte[] buf = new byte[65536];
                int n;
                while ((n = in.read(buf)) > 0) o.write(buf, 0, n);
                s.fsync(o);
            }
            Intent cb = new Intent(ctx, UpdateReceiver.class); // explicit, receiver is not exported
            PendingIntent pend = PendingIntent.getBroadcast(ctx, id, cb, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_MUTABLE);
            s.commit(pend.getIntentSender());
            committed = true;
        } finally {
            if (!committed) try { pi.abandonSession(id); } catch (Exception ignored) { }
        }
    }

    private static String hex(byte[] b) {
        StringBuilder sb = new StringBuilder(b.length * 2);
        for (byte x : b) sb.append(String.format("%02x", x & 0xff));
        return sb.toString();
    }
}
