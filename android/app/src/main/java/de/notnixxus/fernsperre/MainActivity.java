package de.notnixxus.fernsperre;

import android.app.Activity;
import android.app.KeyguardManager;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.hardware.biometrics.BiometricManager;
import android.hardware.biometrics.BiometricPrompt;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.os.Build;
import android.os.Bundle;
import android.os.CancellationSignal;
import android.net.Uri;
import android.provider.Settings;
import android.security.keystore.KeyPermanentlyInvalidatedException;
import android.security.keystore.UserNotAuthenticatedException;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.webkit.JavascriptInterface;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;

import org.json.JSONArray;
import org.json.JSONObject;

import java.lang.ref.WeakReference;
import java.net.DatagramSocket;
import java.net.Inet4Address;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.Executors;

public class MainActivity extends Activity {
    private WebView web;
    private volatile SharedPreferences prefs;
    private Profiles profiles;
    private boolean ready, resumed;
    private String pairLink;
    private ProfileIndex lockTarget;
    private android.app.AlertDialog lockDialog;
    private static final int REQ_NOTICE = 48;
    private Runnable pendingNotice;
    private final ExecutorService exec = Executors.newSingleThreadExecutor();
    private volatile boolean authed = false;
    private boolean prompting = false;
    private volatile boolean askingPerm = false;
    private volatile CountDownLatch permLatch;
    private volatile boolean permGranted;
    private static final String LOCAL_NET = "android.permission.ACCESS_LOCAL_NETWORK";
    private static final int REQ_LOCAL_NET = 47;
    private static volatile WeakReference<MainActivity> current = new WeakReference<>(null);

    /// Called by UpdateReceiver: null = installed, otherwise an error text.
    static void updateResult(String err) {
        MainActivity a = current.get();
        if (a != null) a.js("FS.onUpdResult(" + JSONObject.quote(err == null ? "" : err) + ")");
    }

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        // no screenshots, no preview in the app switcher
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        profiles = new Profiles(this);
        prefs = profiles.active();
        current = new WeakReference<>(this);

        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(0xFF000000);
        root.setOnApplyWindowInsetsListener((v, in) -> {
            android.graphics.Insets i = in.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.ime() | WindowInsets.Type.displayCutout());
            v.setPadding(i.left, i.top, i.right, i.bottom);
            return WindowInsets.CONSUMED;
        });

        WebView.setWebContentsDebuggingEnabled(false);
        web = new WebView(this);
        web.setBackgroundColor(0xFF000000);
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setAllowFileAccess(false);          // assets stay readable, nothing else
        s.setAllowContentAccess(false);
        s.setGeolocationEnabled(false);
        s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        s.setSupportMultipleWindows(false);
        s.setJavaScriptCanOpenWindowsAutomatically(false);
        web.setWebViewClient(new WebViewClient() {
            @Override
            public void onPageFinished(WebView v, String url) {
                ready = true;
                dispatchLaunch();
            }

            @Override
            public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) {
                return true; // the app never navigates anywhere
            }
        });
        web.addJavascriptInterface(new Bridge(), "FSN");
        root.addView(web, new FrameLayout.LayoutParams(-1, -1));
        setContentView(root);
        web.loadUrl("file:///android_asset/index.html");
        if (b == null) acceptLaunch(getIntent());
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        acceptLaunch(intent);
    }

    private void acceptLaunch(Intent intent) {
        String action = intent.getAction();
        if (PhoneActions.LOCK.equals(action) && paired()) {
            lockTarget = profiles.index;
            authed = false;
            js("FS.onLock()");
            if (resumed) prompt();
        } else if (Intent.ACTION_VIEW.equals(action)) {
            Uri u = intent.getData();
            if (u != null && "fernsperre".equals(u.getScheme()) && "pair".equals(u.getAuthority())
                    && "".equals(u.getPath()) && u.toString().length() <= 2048) {
                pairLink = u.toString();
                dispatchLaunch();
            }
        } else if (Intent.ACTION_SEND.equals(action) || Intent.ACTION_SEND_MULTIPLE.equals(action)) {
            Intent safe = PhoneActions.incoming(this, intent);
            if (safe != null) ShareBridge.receive(safe);
        }
    }

    private void dispatchLaunch() {
        if (!ready || !resumed || (paired() && !authed)) return;
        if (pairLink != null) {
            js("FS.onScan(" + JSONObject.quote(pairLink) + ")");
            pairLink = null;
        }
        ProfileIndex target = lockTarget;
        lockTarget = null;
        if (target == null || target != profiles.index || !authed || !paired()) return;
        if (lockDialog != null) lockDialog.dismiss();
        lockDialog = new android.app.AlertDialog.Builder(this)
                .setTitle("PC sperren?")
                .setMessage("Möchtest du „" + Profiles.label(prefs) + "“ jetzt sperren?")
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Sperren", (dialog, button) -> {
                    if (target == profiles.index && authed && resumed)
                        js("FS.onShortcut('lock')");
                }).show();
    }

    @Override
    protected void onPause() {
        super.onPause();
        resumed = false;
    }

    @Override
    protected void onResume() {
        super.onResume();
        resumed = true;
        if (paired() && !authed && !prompting && !askingPerm) prompt();
        dispatchLaunch();
    }

    private boolean backHooked;
    private Object backCb; // android.window.OnBackInvokedCallback (API 33+)

    private void setBackHook(boolean on) {
        if (on == backHooked) return;
        backHooked = on;
        if (Build.VERSION.SDK_INT >= 33) {
            if (backCb == null) backCb = (android.window.OnBackInvokedCallback) () -> js("FS.onBack()");
            android.window.OnBackInvokedCallback cb = (android.window.OnBackInvokedCallback) backCb;
            if (on) getOnBackInvokedDispatcher().registerOnBackInvokedCallback(android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT, cb);
            else getOnBackInvokedDispatcher().unregisterOnBackInvokedCallback(cb);
        }
    }

    @Override
    @SuppressWarnings("deprecation")
    @android.annotation.SuppressLint("GestureBackNavigation") // Android 11-15 call this; 16+ use OnBackInvokedCallback
    public void onBackPressed() { // Android 11 and 12 only; newer versions use the callback above
        if (backHooked) js("FS.onBack()");
        else super.onBackPressed();
    }

    @Override
    protected void onStop() {
        super.onStop();
        if (lockDialog != null) lockDialog.dismiss();
        if (!prompting && !askingPerm) {
            authed = false;
            js("FS.onLock()");
        }
    }

    @Override
    protected void onDestroy() {
        if (current.get() == this) current = new WeakReference<>(null);
        exec.shutdownNow();
        web.destroy();
        super.onDestroy();
    }

    private boolean paired() {
        // A missing or invalidated key must not hide other profiles or prevent removal.
        return prefs.contains("dev");
    }

    String deviceId() { return prefs.getString("dev", ""); }
    KeyVault vault() { return new KeyVault(profiles.index); }

    private void selectionChanged() {
        authed = false;
        prefs = profiles.active();
        ShareBridge.clear();
        runOnUiThread(() -> {
            lockTarget = null;
            if (lockDialog != null) lockDialog.dismiss();
            PhoneActions.cancelWear(this);
            if (paired() && resumed) prompt();
        });
    }

    void js(String code) {
        if (web != null) web.post(() -> web.evaluateJavascript(code, null));
    }

    private void prompt() {
        if (prompting || !resumed) return;
        ProfileIndex authenticating = profiles.index;
        prompting = true;
        BiometricPrompt bp = new BiometricPrompt.Builder(this)
                .setTitle("FernSperre")
                .setSubtitle("Bestätige, dass du es bist")
                .setAllowedAuthenticators(BiometricManager.Authenticators.BIOMETRIC_STRONG | BiometricManager.Authenticators.DEVICE_CREDENTIAL)
                .setConfirmationRequired(false)
                .build();
        bp.authenticate(new CancellationSignal(), getMainExecutor(), new BiometricPrompt.AuthenticationCallback() {
            @Override
            public void onAuthenticationSucceeded(BiometricPrompt.AuthenticationResult r) {
                prompting = false;
                if (authenticating != profiles.index || isDestroyed()) return;
                authed = true;
                js("FS.onAuth(true)");
                dispatchLaunch();
            }

            @Override
            public void onAuthenticationError(int code, CharSequence msg) {
                prompting = false;
                lockTarget = null;
                authed = false;
                js("FS.onAuth(false)");
            }
        });
    }

    /// Android 17+: ask for "local network" access before talking to the PC. Runs on the worker thread.
    void ensureLocalNetwork() throws InterruptedException {
        if (Build.VERSION.SDK_INT < 37 || checkSelfPermission(LOCAL_NET) == PackageManager.PERMISSION_GRANTED) return;
        CountDownLatch l = new CountDownLatch(1);
        permLatch = l;
        permGranted = false;
        askingPerm = true;
        try {
            runOnUiThread(() -> requestPermissions(new String[]{LOCAL_NET}, REQ_LOCAL_NET));
            l.await(3, TimeUnit.MINUTES);
        } finally {
            askingPerm = false;
        }
        if (!permGranted && checkSelfPermission(LOCAL_NET) != PackageManager.PERMISSION_GRANTED)
            throw new IllegalStateException("Ohne die Berechtigung für das lokale Netzwerk lässt Android die App den PC nicht erreichen. " +
                    "Bitte erlauben: Einstellungen > Apps > FernSperre > Berechtigungen > \"Geräte in der Nähe\" bzw. \"Lokales Netzwerk\".");
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] perms, int[] res) {
        super.onRequestPermissionsResult(code, perms, res);
        if (code == REQ_NOTICE) {
            Runnable notice = pendingNotice;
            pendingNotice = null;
            if (notice != null && res.length > 0 && res[0] == PackageManager.PERMISSION_GRANTED) notice.run();
            return;
        }
        if (code != REQ_LOCAL_NET) return;
        permGranted = res.length > 0 && res[0] == PackageManager.PERMISSION_GRANTED;
        CountDownLatch l = permLatch;
        if (l != null) l.countDown();
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        if (!ShareBridge.result(requestCode, resultCode, data)) super.onActivityResult(requestCode, resultCode, data);
    }

    List<String> hosts() {
        List<String> l = new ArrayList<>();
        for (String h : prefs.getString("hosts", "").split("\n")) if (!h.trim().isEmpty()) l.add(h.trim());
        return l;
    }

    private void saveHosts(List<String> l, int preferred) {
        List<String> o = new ArrayList<>();
        if (preferred > 0 && preferred < l.size()) o.add(l.get(preferred));
        for (int i = 0; i < l.size(); i++) if (i != preferred || preferred <= 0) o.add(l.get(i));
        prefs.edit().putString("hosts", String.join("\n", o)).apply();
    }

    private static List<String> cleanHosts(JSONArray a) {
        List<String> l = new ArrayList<>();
        for (int i = 0; i < a.length(); i++) {
            String h = a.optString(i, "").trim();
            if (h.isEmpty()) continue;
            if (!h.matches("[A-Za-z0-9.:\\-\\[\\]]{1,253}")) throw new IllegalArgumentException("Ungültige Adresse: " + h);
            if (!l.contains(h)) l.add(h);
        }
        return l;
    }

    /// The phone's Wi-Fi/Ethernet network (never the VPN), preferably the one in the PC's subnet. null = none.
    @SuppressWarnings("deprecation")
    private Network homeNetwork(List<byte[]> pcIps, List<Integer> prefixes, boolean[] same) {
        ConnectivityManager cm = getSystemService(ConnectivityManager.class);
        if (cm == null) return null;
        Network any = null;
        for (Network n : cm.getAllNetworks()) {
            NetworkCapabilities c = cm.getNetworkCapabilities(n);
            if (c == null || c.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) continue;
            if (!c.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) && !c.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) continue;
            if (any == null) any = n;
            LinkProperties lp = cm.getLinkProperties(n);
            if (lp == null) continue;
            for (LinkAddress la : lp.getLinkAddresses()) {
                if (!(la.getAddress() instanceof Inet4Address)) continue;
                byte[] mine = la.getAddress().getAddress();
                for (int i = 0; i < pcIps.size(); i++)
                    if (Wake.sameSubnet(mine, pcIps.get(i), prefixes.get(i))) {
                        same[0] = true;
                        return n;
                    }
            }
        }
        return any;
    }

    private static boolean causedBy(Throwable t, Class<?> c) {
        for (; t != null; t = t.getCause()) if (c.isInstance(t)) return true;
        return false;
    }

    /** Answer for a failed request to the PC: ask for the fingerprint again, show the error, or give up on the keys. */
    private String callFailed(Exception e) throws Exception {
        if (causedBy(e, KeyPermanentlyInvalidatedException.class)) {
            throw new IllegalStateException("Die Schlüssel wurden von Android ungültig gemacht (Bildschirmsperre geändert?). Bitte neu koppeln.");
        }
        JSONObject r = new JSONObject();
        if (causedBy(e, UserNotAuthenticatedException.class)) {
            authed = false;
            r.put("ok", false);
            r.put("needAuth", true);
            return r.toString();
        }
        if (e instanceof Proto.ProtoException) {
            r.put("ok", false);
            r.put("err", e.getMessage());
            r.put("offline", ((Proto.ProtoException) e).unreachable);
            return r.toString();
        }
        throw e;
    }

    private String handle(String method, String arg) throws Exception {
        JSONObject r = new JSONObject();
        if (method.startsWith("share.") || method.startsWith("profile.") || method.equals("hosts")
                || method.equals("unpair") || method.equals("wear") || method.equals("notice")
                || (method.equals("pair") && paired())) {
            if (!paired()) throw new IllegalStateException("Nicht gekoppelt.");
            if (!authed) return r.put("ok", false).put("needAuth", true).toString();
        }
        if (method.startsWith("share.")) return ShareBridge.handle(this, method, arg);
        switch (method) {
            case "notice":
            case "wear": {
                boolean wear = "wear".equals(method);
                JSONObject a = new JSONObject(arg);
                if (wear && !a.optBoolean("enabled")) {
                    PhoneActions.cancelWear(this);
                    return r.put("ok", true).toString();
                }
                ProfileIndex selected = profiles.index;
                Runnable show = () -> {
                    if (authed && selected == profiles.index) PhoneActions.notify(this, wear, a);
                };
                boolean permission = Build.VERSION.SDK_INT >= 33 &&
                        checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED;
                runOnUiThread(() -> {
                    if (!permission) show.run();
                    else if (pendingNotice == null && resumed) {
                        pendingNotice = show;
                        requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, REQ_NOTICE);
                    }
                });
                return r.put("ok", true).put("pending", permission).toString();
            }
            case "profile.switch": {
                profiles.select(new JSONObject(arg).getString("id"));
                selectionChanged();
                return r.put("ok", true).put("profile", profiles.index.active()).toString();
            }
            case "profile.edit": {
                profiles.edit(new JSONObject(arg));
                return r.put("ok", true).toString();
            }
            case "state": {
                KeyguardManager km = getSystemService(KeyguardManager.class);
                r.put("ok", true);
                r.put("paired", paired());
                r.put("profile", profiles.index.active());
                r.put("profiles", profiles.list());
                r.put("scanner", false);
                r.put("wear", PhoneActions.hasWear(this));
                r.put("accent", Build.VERSION.SDK_INT >= 31 ?
                        String.format(java.util.Locale.ROOT, "#%06X", getColor(android.R.color.system_accent1_200) & 0xFFFFFF) : "");
                r.put("authed", authed);
                r.put("secure", km != null && km.isDeviceSecure());
                r.put("hosts", new JSONArray(hosts()));
                r.put("pc", prefs.getString("pcName", ""));
                r.put("name", prefs.getString("name", Build.MODEL));
                r.put("strongbox", prefs.getBoolean("strongbox", false));
                String wr = prefs.getString("wake", null);
                r.put("wake", wr != null);
                JSONArray macs = new JSONArray(); // shown in the settings, so the user can see "PC starten" is ready
                if (wr != null) {
                    JSONArray wa = new JSONArray(wr);
                    for (int i = 0; i < wa.length(); i++) {
                        JSONObject t = wa.optJSONObject(i);
                        if (t != null && t.optString("mac", "").matches("[0-9A-Fa-f]{12}")) macs.put(t.optString("mac"));
                    }
                }
                r.put("wakeMacs", macs);
                return r.toString();
            }
            case "pair": {
                KeyguardManager km = getSystemService(KeyguardManager.class);
                if (km == null || !km.isDeviceSecure())
                    throw new IllegalStateException("Richte zuerst eine Bildschirmsperre (PIN/Fingerabdruck) auf dem Handy ein.");
                JSONObject a = new JSONObject(arg);
                List<String> hs = cleanHosts(a.getJSONArray("hosts"));
                if (hs.isEmpty()) throw new IllegalArgumentException("Bitte die PC-Adresse eintragen.");
                String name = a.optString("name", Build.MODEL).trim();
                if (name.isEmpty()) name = Build.MODEL;
                ensureLocalNetwork();
                boolean sb = profiles.pair(a, hs, name);
                selectionChanged();
                r.put("profile", profiles.index.active());
                r.put("ok", true);
                r.put("strongbox", sb);
                return r.toString();
            }
            case "req": {
                if (!paired()) throw new IllegalStateException("Nicht gekoppelt.");
                if (!authed) {
                    r.put("ok", false);
                    r.put("needAuth", true);
                    return r.toString();
                }
                ensureLocalNetwork();
                int[] used = {0};
                List<String> hs = hosts();
                try {
                    String data = Proto.call(hs, deviceId(), vault(), arg, used);
                    if (used[0] > 0) saveHosts(hs, used[0]);
                    JSONObject d = new JSONObject(data);
                    if (d.has("pc")) prefs.edit().putString("pcName", d.optString("pc")).apply();
                    JSONArray w = d.optJSONArray("wake"); // the PC's wired network card(s), for "PC starten"
                    if (w != null && w.length() > 0) prefs.edit().putString("wake", w.toString()).apply();
                    r.put("ok", true);
                    r.put("data", data);
                } catch (Exception e) {
                    return callFailed(e);
                }
                return r.toString();
            }
            case "remote": { // remote control: handshake here, the session itself runs in RemoteActivity
                if (!paired()) throw new IllegalStateException("Nicht gekoppelt.");
                if (!authed) {
                    r.put("ok", false);
                    r.put("needAuth", true);
                    return r.toString();
                }
                ensureLocalNetwork();
                String dev = deviceId();
                List<String> hs = hosts();
                int[] used = {0};
                KeyVault kv = vault();
                RemoteChannel.Handshake hk = new RemoteChannel.Handshake();
                JSONObject q = new JSONObject();
                q.put("cmd", "remote-open");
                q.put("pw", new JSONObject(arg).optString("pw", ""));
                q.put("epub", Proto.b64(hk.pub));
                String ticket;
                byte[] pcPub, salt;
                try {
                    JSONObject d = new JSONObject(Proto.call(hs, dev, kv, q.toString(), used));
                    if (!d.optBoolean("ok", false)) {
                        r.put("ok", false);
                        r.put("err", d.optString("err", "Der PC hat die Fernsteuerung abgelehnt."));
                        return r.toString();
                    }
                    ticket = d.optString("ticket", "");
                    pcPub = Proto.unb64(d.optString("epub", ""));
                    // binds the session keys to this pairing: only the paired PC can compute the same salt
                    salt = kv.mac(Proto.u8("remote\n" + dev + "\n" + ticket));
                } catch (Exception e) {
                    return callFailed(e);
                }
                if (used[0] > 0) saveHosts(hs, used[0]);
                byte[] okm = hk.derive(pcPub, salt);
                RemoteChannel ch;
                try {
                    ch = RemoteChannel.open(hs.get(used[0]), dev, ticket, okm, RemoteActivity.hello(RemoteActivity.qualityPref(this)));
                } catch (java.io.IOException e) {
                    throw new IllegalStateException("Fernsteuerung: Verbindung zum PC fehlgeschlagen (" + e.getMessage() + ")");
                } finally {
                    java.util.Arrays.fill(okm, (byte) 0);
                    java.util.Arrays.fill(salt, (byte) 0);
                }
                RemoteActivity.handOver(new RemoteActivity.Pending(ch, prefs.getString("pcName", "")));
                runOnUiThread(() -> {
                    if (resumed) startActivity(new Intent(this, RemoteActivity.class));
                    else RemoteActivity.discard(); // app left meanwhile: never keep a session open unseen
                });
                r.put("ok", true);
                return r.toString();
            }
            case "back": { // the page has an overlay open: back closes it instead of the app
                boolean on = "1".equals(arg);
                runOnUiThread(() -> setBackHook(on));
                r.put("ok", true);
                return r.toString();
            }
            case "version": {
                r.put("ok", true);
                r.put("code", Updater.versionCode(this));
                r.put("name", Updater.versionName(this));
                return r.toString();
            }
            case "update": {
                if (!paired()) throw new IllegalStateException("Nicht gekoppelt.");
                if (!authed) {
                    r.put("ok", false);
                    r.put("needAuth", true);
                    return r.toString();
                }
                ensureLocalNetwork();
                if (!getPackageManager().canRequestPackageInstalls()) {
                    runOnUiThread(() -> startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                            Uri.parse("package:" + getPackageName()))));
                    throw new IllegalStateException("Einmalig nötig: Für FernSperre \"Dieser Quelle vertrauen\" bzw. \"Apps aus dieser Quelle zulassen\" einschalten, zurück zur App und nochmal auf \"Jetzt aktualisieren\" tippen.");
                }
                try {
                    Updater.run(this, hosts(), deviceId(), vault(), p -> js("FS.onUpd(" + p + ")"));
                } catch (Exception e) {
                    if (causedBy(e, UserNotAuthenticatedException.class)) {
                        authed = false;
                        r.put("ok", false);
                        r.put("needAuth", true);
                        return r.toString();
                    }
                    throw e;
                }
                r.put("ok", true);
                return r.toString();
            }
            case "wake": {
                if (!paired()) throw new IllegalStateException("Nicht gekoppelt.");
                if (!authed) {
                    r.put("ok", false);
                    r.put("needAuth", true);
                    return r.toString();
                }
                String raw = prefs.getString("wake", null);
                if (raw == null)
                    throw new IllegalStateException("Der PC hat noch nicht gemeldet, wie er sich starten lässt. Öffne die App einmal, während der PC an ist und am LAN-Kabel hängt.");
                ensureLocalNetwork();
                JSONArray a = new JSONArray(raw);
                List<String> macs = new ArrayList<>(), addrs = new ArrayList<>();
                List<byte[]> pcIps = new ArrayList<>();
                List<Integer> prefixes = new ArrayList<>();
                for (int i = 0; i < a.length(); i++) {
                    JSONObject t = a.optJSONObject(i);
                    if (t == null) continue;
                    macs.add(t.optString("mac", ""));
                    String ip = t.optString("ip", ""), bc = t.optString("bc", "");
                    if (Wake.ipv4(bc)) addrs.add(bc);
                    if (Wake.ipv4(ip)) {
                        addrs.add(ip);
                        pcIps.add(Wake.ip(ip));
                        prefixes.add(t.optInt("prefix", 24));
                    }
                }
                addrs.add("255.255.255.255");
                boolean[] same = {false};
                Network net = homeNetwork(pcIps, prefixes, same);
                if (net == null)
                    throw new IllegalStateException("Dein Handy ist gerade nicht im WLAN. Starten geht nur im selben WLAN wie der PC – unterwegs über die App deines Routers, z. B. die MyFRITZ!App.");
                int n;
                try (DatagramSocket s = new DatagramSocket()) {
                    try { net.bindSocket(s); } catch (Exception ignored) { } // e.g. "always-on VPN": then the default route
                    s.setBroadcast(true);
                    n = Wake.send(s, macs, addrs, Wake.PORTS, 3);
                }
                r.put("ok", true);
                r.put("sent", n);
                r.put("sameNet", same[0]);
                return r.toString();
            }
            case "hosts": {
                List<String> hs = cleanHosts(new JSONObject(arg).getJSONArray("hosts"));
                if (hs.isEmpty()) throw new IllegalArgumentException("Mindestens eine Adresse eintragen.");
                saveHosts(hs, 0);
                r.put("ok", true);
                return r.toString();
            }
            case "unpair": {
                ProfileIndex old = profiles.index;
                try { profiles.remove(); }
                finally { if (old != profiles.index) selectionChanged(); }
                r.put("profile", profiles.index.active());
                r.put("ok", true);
                return r.toString();
            }
            case "auth": {
                runOnUiThread(this::prompt);
                r.put("ok", true);
                return r.toString();
            }
        }
        throw new IllegalArgumentException("Unbekannt: " + method);
    }

    final class Bridge {
        @JavascriptInterface
        public void call(String id, String method, String arg) {
            ProfileIndex selected = profiles.index;
            exec.execute(() -> {
                String res;
                try {
                    if (selected != profiles.index && !"state".equals(method))
                        throw new IllegalStateException("PC wurde gewechselt. Bitte wiederholen.");
                    res = handle(method, arg);
                } catch (Exception e) {
                    String m = e.getMessage() == null ? e.getClass().getSimpleName() : e.getMessage();
                    res = "{\"ok\":false,\"err\":" + JSONObject.quote(m) + "}";
                }
                js("FS.cb(" + JSONObject.quote(id) + "," + JSONObject.quote(res) + ")");
            });
        }
    }
}
