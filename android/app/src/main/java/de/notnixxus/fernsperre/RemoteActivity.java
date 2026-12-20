package de.notnixxus.fernsperre;

import android.app.Activity;
import android.content.Context;
import android.content.res.ColorStateList;
import android.content.res.Configuration;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Insets;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.text.Editable;
import android.text.InputType;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.HapticFeedbackConstants;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.WindowManager;
import android.view.inputmethod.BaseInputConnection;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import org.json.JSONArray;
import org.json.JSONObject;

import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Remote control of the PC: shows one monitor of the PC and sends mouse and keyboard input.
 * The connection (RemoteChannel) is opened and checked by MainActivity and handed over in-process,
 * never in an Intent. The session ends as soon as this screen leaves the foreground.
 */
public class RemoteActivity extends Activity {
    // ------------------------------------------------------------ hand-over from MainActivity
    static final class Pending {
        final RemoteChannel ch;
        final String pc;

        Pending(RemoteChannel ch, String pc) {
            this.ch = ch;
            this.pc = pc;
        }
    }

    private static Pending pending;

    static synchronized void handOver(Pending p) {
        if (pending != null) pending.ch.close();
        pending = p;
    }

    /** Drops a connection nobody is going to show (the app went to the background meanwhile). */
    static synchronized void discard() {
        if (pending != null) pending.ch.close();
        pending = null;
    }

    private static synchronized Pending take() {
        Pending p = pending;
        pending = null;
        return p;
    }

    // ------------------------------------------------------------ picture quality: width the PC scales to, JPEG quality
    static final String[] Q_NAMES = {"Schnell", "Normal", "Scharf"};
    static final int[] Q_W = {1280, 1920, 3840};
    static final int[] Q_Q = {50, 65, 80};

    static int qualityPref(Context c) {
        int q = c.getSharedPreferences("fernsperre", MODE_PRIVATE).getInt("remoteQ", 1);
        return Math.max(0, Math.min(2, q));
    }

    static String hello(int q) {
        return "{\"op\":\"hello\",\"maxW\":" + Q_W[q] + ",\"q\":" + Q_Q[q] + "}";
    }

    // ------------------------------------------------------------ Windows virtual-key codes
    static final int VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_SPACE = 0x20,
            VK_PRIOR = 0x21, VK_NEXT = 0x22, VK_END = 0x23, VK_HOME = 0x24, VK_LEFT = 0x25, VK_UP = 0x26,
            VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_SNAPSHOT = 0x2C, VK_INSERT = 0x2D, VK_DELETE = 0x2E, VK_LWIN = 0x5B,
            VK_F1 = 0x70, VK_LSHIFT = 0xA0, VK_LCONTROL = 0xA2, VK_LMENU = 0xA4;

    // mouse actions (see RemoteAgent on the PC)
    static final int M_MOVE = 0, M_LDOWN = 1, M_LUP = 2, M_RDOWN = 3, M_RUP = 4, M_WHEEL = 7, M_HWHEEL = 8;

    private RemoteChannel ch;
    private final ExecutorService out = Executors.newSingleThreadExecutor();
    private final Handler ui = new Handler(Looper.getMainLooper());
    private volatile boolean over;
    private boolean finishing;
    private int q;
    private String pcName;

    private ScreenView screen;
    private TextView status, note, help;
    private Button bKbd, bKeys, bMon, bQual;
    private View keyBar;
    private int monCount = 1, monCur = 0;
    private boolean imeShown, gotFrame;
    private long backAt;
    private Object backCb;

    // one-shot modifiers from the key bar: they apply to the next key, click or drag
    private static final int[] MOD_VK = {VK_LCONTROL, VK_LMENU, VK_LSHIFT, VK_LWIN};
    private static final String[] MOD_NAME = {"Strg", "Alt", "Shift", "Win"};
    private final boolean[] modOn = new boolean[4];
    private final Button[] modBtn = new Button[4];

    // connection quality shown at the top: answer time of the last ping, pictures and data per second
    private volatile long pingSentAt, rttMs = -1;
    private final java.util.concurrent.atomic.AtomicInteger frames = new java.util.concurrent.atomic.AtomicInteger();
    private final java.util.concurrent.atomic.AtomicLong bytesIn = new java.util.concurrent.atomic.AtomicLong();
    private TextView stats;

    private final Runnable pinger = new Runnable() {
        @Override
        public void run() {
            if (over) return;
            pingSentAt = SystemClock.uptimeMillis();
            send(new byte[]{RemoteChannel.PING});
            ui.postDelayed(this, 5000);
        }
    };

    private final Runnable statTick = new Runnable() {
        @Override
        public void run() {
            if (over) return;
            int f = frames.getAndSet(0);
            long kbit = bytesIn.getAndSet(0) * 8 / 1000;
            long r = rttMs;
            stats.setText((r < 0 ? "– ms" : r + " ms") + " · " + f + " fps · " +
                    (kbit >= 1000 ? String.format(java.util.Locale.GERMANY, "%.1f Mbit/s", kbit / 1000.0) : kbit + " kbit/s"));
            stats.setTextColor(r > 250 ? 0xFFE5383B : 0xFF8E8E8E);
            ui.postDelayed(this, 1000);
        }
    };

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        Pending p = take();
        if (p == null) { // e.g. Android restarted the app: no connection without a new handshake
            finish();
            return;
        }
        ch = p.ch;
        pcName = p.pc == null || p.pc.isEmpty() ? "PC" : p.pc;
        q = qualityPref(this);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE | WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE | WindowManager.LayoutParams.SOFT_INPUT_STATE_HIDDEN);
        buildUi();
        Thread t = new Thread(this::readLoop, "remote-read");
        t.setDaemon(true);
        t.start();
        ui.postDelayed(pinger, 1000);
        ui.postDelayed(statTick, 1000);
        ui.postDelayed(() -> help.setVisibility(View.GONE), 9000);
        if (Build.VERSION.SDK_INT >= 33) {
            android.window.OnBackInvokedCallback cb = this::onBack;
            backCb = cb;
            getOnBackInvokedDispatcher().registerOnBackInvokedCallback(android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT, cb);
        }
    }

    @Override
    @SuppressWarnings("deprecation")
    @android.annotation.SuppressLint("GestureBackNavigation") // Android 11-15 call this; 16+ use OnBackInvokedCallback
    public void onBackPressed() { // Android 11 and 12; newer versions use the callback
        onBack();
    }

    private void onBack() {
        if (keyBar.getVisibility() == View.VISIBLE) {
            toggleKeyBar();
            return;
        }
        long now = SystemClock.uptimeMillis();
        if (now - backAt < 2500) {
            endByUser();
            return;
        }
        backAt = now;
        Toast.makeText(this, "Zum Beenden nochmal „Zurück“", Toast.LENGTH_SHORT).show();
    }

    @Override
    protected void onStop() {
        super.onStop();
        // leaving the screen (home button, screen off, other app) ends the session: nobody steers unseen
        if (!isChangingConfigurations() && !finishing) {
            send(new byte[]{RemoteChannel.BYE});
            finishWith("Fernsteuerung beendet – die App war nicht mehr im Vordergrund.");
        }
    }

    @Override
    protected void onDestroy() {
        over = true;
        ui.removeCallbacksAndMessages(null);
        if (ch != null) {
            RemoteChannel c = ch;
            out.execute(c::close);
        }
        out.shutdown();
        if (Build.VERSION.SDK_INT >= 33 && backCb != null)
            getOnBackInvokedDispatcher().unregisterOnBackInvokedCallback((android.window.OnBackInvokedCallback) backCb);
        super.onDestroy();
    }

    @Override
    public void onConfigurationChanged(Configuration c) {
        super.onConfigurationChanged(c);
        if (screen != null) screen.requestLayout();
    }

    // ------------------------------------------------------------ connection
    private void send(byte[] m) {
        if (over) return;
        try {
            out.execute(() -> {
                if (over && m[0] != RemoteChannel.BYE) return;
                try {
                    ch.write(m);
                } catch (Exception e) {
                    ui.post(() -> finishWith("Verbindung zum PC getrennt."));
                }
            });
        } catch (Exception ignored) { // executor already shut down
        }
    }

    private void readLoop() {
        String reason = null;
        try {
            while (!over) {
                byte[] m = ch.read();
                if (m == null) {
                    reason = "Verbindung zum PC getrennt.";
                    break;
                }
                byte t = m[0];
                bytesIn.addAndGet(m.length);
                if (t == RemoteChannel.FRAME) { frames.incrementAndGet(); onFrame(m); }
                else if (t == RemoteChannel.INFO) onInfo(new String(m, 1, m.length - 1, StandardCharsets.UTF_8));
                else if (t == RemoteChannel.END) {
                    reason = new String(m, 1, m.length - 1, StandardCharsets.UTF_8);
                    if (reason.length() > 300) reason = reason.substring(0, 300);
                    break;
                } else if (t == RemoteChannel.PONG) {
                    if (pingSentAt != 0) rttMs = SystemClock.uptimeMillis() - pingSentAt;
                } else throw new SecurityException("unbekannte Nachricht");
            }
        } catch (SocketTimeoutException e) {
            reason = "Der PC antwortet nicht mehr.";
        } catch (SecurityException e) {
            reason = "Ungültige Daten empfangen – Sitzung aus Sicherheitsgründen beendet.";
        } catch (Exception e) {
            if (!over) reason = "Verbindung zum PC getrennt.";
        } catch (OutOfMemoryError e) {
            reason = "Zu wenig Speicher für das Bild. Stell „Bild“ auf „Schnell“.";
        }
        String r = reason;
        ui.post(() -> finishWith(r));
    }

    private static final class Part {
        int x, y;
        Bitmap bm;
    }

    /** Decodes on the network thread, draws on the UI thread, then asks for the next picture. */
    private void onFrame(byte[] m) {
        if (m.length < 20) throw new SecurityException("Bild");
        int no = RemoteChannel.i32(m, 1);
        int fw = RemoteChannel.u16(m, 5), fh = RemoteChannel.u16(m, 7), sw = RemoteChannel.u16(m, 9), sh = RemoteChannel.u16(m, 11);
        int cx = RemoteChannel.i16(m, 13), cy = RemoteChannel.i16(m, 15), n = RemoteChannel.u16(m, 18);
        if (fw < 1 || fh < 1 || sw < 1 || sh < 1) throw new SecurityException("Bild");
        List<Part> parts = new ArrayList<>();
        int o = 20;
        for (int i = 0; i < n; i++) {
            if (o + 12 > m.length) throw new SecurityException("Bild");
            int x = RemoteChannel.u16(m, o), y = RemoteChannel.u16(m, o + 2), w = RemoteChannel.u16(m, o + 4), h = RemoteChannel.u16(m, o + 6);
            int len = RemoteChannel.i32(m, o + 8);
            o += 12;
            if (len <= 0 || len > m.length - o || x + w > fw || y + h > fh) throw new SecurityException("Bild");
            Bitmap bm = BitmapFactory.decodeByteArray(m, o, len);
            o += len;
            if (bm == null) continue;
            Part pt = new Part();
            pt.x = x;
            pt.y = y;
            pt.bm = bm;
            parts.add(pt);
        }
        ui.post(() -> {
            if (over) return;
            screen.apply(fw, fh, sw, sh, cx, cy, parts);
            if (!gotFrame) {
                gotFrame = true;
                status.setVisibility(View.GONE);
            }
            send(RemoteChannel.ack(no, Q_W[q], Q_Q[q]));
        });
    }

    private void onInfo(String json) {
        try {
            JSONObject o = new JSONObject(json);
            JSONArray mons = o.optJSONArray("monitors");
            int cur = o.optInt("mon", -1);
            String n = o.has("note") ? o.optString("note", "") : null;
            ui.post(() -> {
                if (mons != null) {
                    monCount = Math.max(1, mons.length());
                    monCur = Math.max(0, Math.min(monCount - 1, cur));
                    bMon.setVisibility(monCount > 1 ? View.VISIBLE : View.GONE);
                    bMon.setText("Bildschirm " + (monCur + 1) + "/" + monCount);
                }
                if (n != null) {
                    note.setText(n);
                    note.setVisibility(n.isEmpty() ? View.GONE : View.VISIBLE);
                }
            });
        } catch (Exception ignored) {
        }
    }

    private void finishWith(String reason) {
        if (finishing) return;
        finishing = true;
        over = true;
        Toast.makeText(getApplicationContext(), reason == null ? "Fernsteuerung beendet." : reason, Toast.LENGTH_LONG).show();
        finish();
    }

    private void endByUser() {
        send(new byte[]{RemoteChannel.BYE});
        finishWith("Fernsteuerung beendet.");
    }

    // ------------------------------------------------------------ input towards the PC (all on the UI thread)
    private List<Integer> takeMods() {
        List<Integer> l = new ArrayList<>();
        for (int i = 0; i < 4; i++)
            if (modOn[i]) {
                l.add(MOD_VK[i]);
                setMod(i, false);
            }
        return l;
    }

    private void modsDown(List<Integer> mods) {
        for (int vk : mods) send(RemoteChannel.key(vk, true));
    }

    private void modsUp(List<Integer> mods) {
        for (int i = mods.size() - 1; i >= 0; i--) send(RemoteChannel.key(mods.get(i), false));
    }

    private boolean anyMod() {
        for (boolean b : modOn) if (b) return true;
        return false;
    }

    void pressKey(int vk) {
        List<Integer> mods = takeMods();
        modsDown(mods);
        send(RemoteChannel.key(vk, true));
        send(RemoteChannel.key(vk, false));
        modsUp(mods);
    }

    static int vkForChar(int c) {
        if (c >= 'a' && c <= 'z') return c - 32;
        if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return c;
        if (c == ' ') return VK_SPACE;
        return 0;
    }

    /** Typed text. With a modifier from the key bar, letters go out as keys, so Strg+C and the like work. */
    void typeText(String t) {
        if (t == null || t.isEmpty()) return;
        if (anyMod()) {
            List<Integer> mods = takeMods();
            modsDown(mods);
            for (int i = 0; i < t.length(); ) {
                int c = t.codePointAt(i);
                i += Character.charCount(c);
                int vk = vkForChar(c);
                if (vk != 0) {
                    send(RemoteChannel.key(vk, true));
                    send(RemoteChannel.key(vk, false));
                } else sendText(new String(Character.toChars(c)));
            }
            modsUp(mods);
            return;
        }
        sendText(t);
    }

    private void sendText(String t) {
        int i = 0;
        while (i < t.length()) {
            int end = Math.min(t.length(), i + 1000);
            if (end < t.length() && Character.isHighSurrogate(t.charAt(end - 1))) end--;
            send(RemoteChannel.text(RemoteChannel.TEXT, t.substring(i, end)));
            i = end;
        }
    }

    void mouse(int action, int x, int y, int wheel) {
        send(RemoteChannel.mouse(action, x, y, wheel));
    }

    void click(int x, int y, boolean right) {
        List<Integer> mods = takeMods();
        modsDown(mods);
        mouse(right ? M_RDOWN : M_LDOWN, x, y, 0);
        mouse(right ? M_RUP : M_LUP, x, y, 0);
        modsUp(mods);
    }

    private List<Integer> dragMods;

    void dragStart(int x, int y) {
        dragMods = takeMods();
        modsDown(dragMods);
        mouse(M_LDOWN, x, y, 0);
    }

    void dragEnd(int x, int y) {
        mouse(M_LUP, x, y, 0);
        if (dragMods != null) modsUp(dragMods);
        dragMods = null;
    }

    static int vkForKeyCode(int kc) {
        switch (kc) {
            case KeyEvent.KEYCODE_DEL: return VK_BACK;
            case KeyEvent.KEYCODE_FORWARD_DEL: return VK_DELETE;
            case KeyEvent.KEYCODE_ENTER:
            case KeyEvent.KEYCODE_NUMPAD_ENTER: return VK_RETURN;
            case KeyEvent.KEYCODE_TAB: return VK_TAB;
            case KeyEvent.KEYCODE_ESCAPE: return VK_ESCAPE;
            case KeyEvent.KEYCODE_DPAD_LEFT: return VK_LEFT;
            case KeyEvent.KEYCODE_DPAD_UP: return VK_UP;
            case KeyEvent.KEYCODE_DPAD_RIGHT: return VK_RIGHT;
            case KeyEvent.KEYCODE_DPAD_DOWN: return VK_DOWN;
            case KeyEvent.KEYCODE_MOVE_HOME: return VK_HOME;
            case KeyEvent.KEYCODE_MOVE_END: return VK_END;
            case KeyEvent.KEYCODE_PAGE_UP: return VK_PRIOR;
            case KeyEvent.KEYCODE_PAGE_DOWN: return VK_NEXT;
            case KeyEvent.KEYCODE_INSERT: return VK_INSERT;
            case KeyEvent.KEYCODE_SYSRQ: return VK_SNAPSHOT;
            case KeyEvent.KEYCODE_CAPS_LOCK: return 0x14;
        }
        if (kc >= KeyEvent.KEYCODE_F1 && kc <= KeyEvent.KEYCODE_F12) return VK_F1 + (kc - KeyEvent.KEYCODE_F1);
        return 0;
    }

    static int modifierVk(int kc) {
        switch (kc) {
            case KeyEvent.KEYCODE_CTRL_LEFT: return 0xA2;
            case KeyEvent.KEYCODE_CTRL_RIGHT: return 0xA3;
            case KeyEvent.KEYCODE_SHIFT_LEFT: return 0xA0;
            case KeyEvent.KEYCODE_SHIFT_RIGHT: return 0xA1;
            case KeyEvent.KEYCODE_ALT_LEFT: return 0xA4;
            case KeyEvent.KEYCODE_ALT_RIGHT: return 0xA5;
            case KeyEvent.KEYCODE_META_LEFT: return 0x5B;
            case KeyEvent.KEYCODE_META_RIGHT: return 0x5C;
        }
        return 0;
    }

    /** Keys from the on-screen keyboard (sent as key events) and from a hardware keyboard. */
    boolean onKey(int kc, KeyEvent e, boolean down) {
        if (kc == KeyEvent.KEYCODE_BACK || kc == KeyEvent.KEYCODE_VOLUME_UP || kc == KeyEvent.KEYCODE_VOLUME_DOWN ||
                kc == KeyEvent.KEYCODE_VOLUME_MUTE || kc == KeyEvent.KEYCODE_POWER || kc == KeyEvent.KEYCODE_HOME ||
                kc == KeyEvent.KEYCODE_APP_SWITCH) return false;
        int mv = modifierVk(kc);
        if (mv != 0) { // a real keyboard's modifier: held on the PC exactly as long as here
            if (e.getRepeatCount() == 0) send(RemoteChannel.key(mv, down));
            return true;
        }
        if (!down) return true;
        int vk = vkForKeyCode(kc);
        if (vk != 0) {
            pressKey(vk);
            return true;
        }
        int meta = e.getMetaState();
        boolean shortcut = (meta & (KeyEvent.META_CTRL_ON | KeyEvent.META_META_ON | KeyEvent.META_ALT_LEFT_ON)) != 0;
        int uc = e.getUnicodeChar(meta & ~(KeyEvent.META_CTRL_MASK | KeyEvent.META_META_MASK | KeyEvent.META_ALT_LEFT_ON));
        if (uc <= 0) return false;
        if (shortcut) {
            int v = vkForChar(uc);
            if (v != 0) {
                pressKey(v);
                return true;
            }
        }
        typeText(new String(Character.toChars(uc)));
        return true;
    }

    // ------------------------------------------------------------ layout
    private int dp(float v) {
        return Math.round(v * getResources().getDisplayMetrics().density);
    }

    private Drawable bg(int fill, int line) {
        GradientDrawable g = new GradientDrawable();
        g.setColor(fill);
        g.setCornerRadius(dp(10));
        g.setStroke(Math.max(1, dp(1)), line);
        return new RippleDrawable(ColorStateList.valueOf(0x40FFFFFF), g, null);
    }

    private Button btn(String text, boolean danger) {
        Button b = new Button(this);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextSize(14);
        b.setTextColor(0xFFFFFFFF);
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setMinHeight(0);
        b.setMinimumHeight(0);
        b.setPadding(dp(12), 0, dp(12), 0);
        b.setStateListAnimator(null);
        b.setBackground(danger ? bg(0xFFB91C1C, 0xFFEF4444) : bg(0xFF1C1C1F, 0xFF3A3A40));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, dp(40));
        lp.setMargins(dp(3), dp(5), dp(3), dp(5));
        b.setLayoutParams(lp);
        return b;
    }

    private void setMod(int i, boolean on) {
        modOn[i] = on;
        Button b = modBtn[i];
        if (b == null) return;
        b.setBackground(on ? bg(0xFFEDEDED, 0xFFFFFFFF) : bg(0xFF1C1C1F, 0xFF3A3A40));
        b.setTextColor(on ? 0xFF000000 : 0xFFFFFFFF);
    }

    /** Key-bar key: held on the PC while the finger is on it; arrows and deleting repeat. */
    @SuppressWarnings("unchecked")
    private Button holdKey(String label, int vk, boolean repeat) {
        Button b = btn(label, false);
        final List<Integer>[] mods = new List[1];
        final Runnable[] rep = new Runnable[1];
        b.setOnTouchListener((v, e) -> {
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    v.setPressed(true);
                    v.performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP);
                    mods[0] = takeMods();
                    modsDown(mods[0]);
                    send(RemoteChannel.key(vk, true));
                    if (repeat) {
                        rep[0] = new Runnable() {
                            @Override
                            public void run() {
                                send(RemoteChannel.key(vk, true));
                                ui.postDelayed(this, 70);
                            }
                        };
                        ui.postDelayed(rep[0], 450);
                    }
                    return true;
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_CANCEL:
                    v.setPressed(false);
                    if (rep[0] != null) ui.removeCallbacks(rep[0]);
                    rep[0] = null;
                    if (mods[0] != null) {
                        send(RemoteChannel.key(vk, false));
                        modsUp(mods[0]);
                        mods[0] = null;
                    }
                    return true;
            }
            return true;
        });
        return b;
    }

    private HorizontalScrollView scroller(View content) {
        HorizontalScrollView h = new HorizontalScrollView(this);
        h.setHorizontalScrollBarEnabled(false);
        h.setFillViewport(true);
        h.addView(content);
        return h;
    }

    private void buildUi() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(0xFF000000);
        root.setOnApplyWindowInsetsListener((v, in) -> {
            Insets i = in.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.ime() | WindowInsets.Type.displayCutout());
            v.setPadding(i.left, i.top, i.right, i.bottom);
            boolean ime = in.isVisible(WindowInsets.Type.ime());
            if (ime != imeShown) {
                imeShown = ime;
                bKbd.setText(ime ? "Tastatur zu" : "Tastatur");
            }
            return WindowInsets.CONSUMED;
        });

        // top: end, keyboard, keys, monitor, quality
        LinearLayout top = new LinearLayout(this);
        top.setOrientation(LinearLayout.HORIZONTAL);
        top.setPadding(dp(4), 0, dp(4), 0);
        Button end = btn("Beenden", true);
        end.setOnClickListener(v -> endByUser());
        bKbd = btn("Tastatur", false);
        bKbd.setOnClickListener(v -> toggleIme());
        bKeys = btn("Tasten", false);
        bKeys.setOnClickListener(v -> toggleKeyBar());
        bMon = btn("Bildschirm 1/1", false);
        bMon.setVisibility(View.GONE);
        bMon.setOnClickListener(v -> {
            int next = (monCur + 1) % Math.max(1, monCount);
            send(RemoteChannel.text(RemoteChannel.CTRL, "{\"op\":\"monitor\",\"i\":" + next + "}"));
        });
        bQual = btn("Bild: " + Q_NAMES[q], false);
        bQual.setOnClickListener(v -> {
            q = (q + 1) % 3;
            getSharedPreferences("fernsperre", MODE_PRIVATE).edit().putInt("remoteQ", q).apply();
            bQual.setText("Bild: " + Q_NAMES[q]);
            send(RemoteChannel.text(RemoteChannel.CTRL, hello(q)));
        });
        top.addView(end);
        top.addView(bKbd);
        top.addView(bKeys);
        top.addView(bMon);
        top.addView(bQual);
        stats = new TextView(this);
        stats.setTextColor(0xFF8E8E8E);
        stats.setTextSize(12);
        stats.setGravity(Gravity.CENTER_VERTICAL);
        stats.setPadding(dp(10), 0, dp(10), 0);
        stats.setText("– ms");
        top.addView(stats, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.MATCH_PARENT));
        root.addView(scroller(top), new LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT));

        // middle: the PC's screen, with notes on top
        FrameLayout mid = new FrameLayout(this);
        screen = new ScreenView(this);
        mid.addView(screen, new FrameLayout.LayoutParams(-1, -1));
        status = new TextView(this);
        status.setText("Verbinde mit „" + pcName + "“ …\nAm PC erscheint gleich oben ein Hinweis, dass dieses Handy steuert.");
        status.setTextColor(0xFFB0B0B8);
        status.setTextSize(15);
        status.setGravity(Gravity.CENTER);
        status.setPadding(dp(24), dp(24), dp(24), dp(24));
        mid.addView(status, new FrameLayout.LayoutParams(-1, -1));
        note = new TextView(this);
        note.setTextColor(0xFFFFFFFF);
        note.setTextSize(14);
        note.setPadding(dp(14), dp(10), dp(14), dp(10));
        note.setBackground(bg(0xE0202024, 0xFFEF4444));
        note.setVisibility(View.GONE);
        FrameLayout.LayoutParams nl = new FrameLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.TOP);
        nl.setMargins(dp(10), dp(8), dp(10), 0);
        mid.addView(note, nl);
        help = new TextView(this);
        help.setText("Tippen = Klick · Lange drücken = Rechtsklick · Lange drücken und ziehen = Ziehen · " +
                "Wischen = Scrollen · Zwei Finger = Zoomen und Verschieben");
        help.setTextColor(0xFFE0E0E6);
        help.setTextSize(13);
        help.setPadding(dp(14), dp(10), dp(14), dp(10));
        help.setBackground(bg(0xE0202024, 0xFF3A3A40));
        FrameLayout.LayoutParams hl = new FrameLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.BOTTOM);
        hl.setMargins(dp(10), 0, dp(10), dp(10));
        mid.addView(help, hl);
        root.addView(mid, new LinearLayout.LayoutParams(-1, 0, 1f));

        // bottom: special keys (hidden until "Tasten")
        LinearLayout keys = new LinearLayout(this);
        keys.setOrientation(LinearLayout.HORIZONTAL);
        keys.setPadding(dp(4), 0, dp(4), 0);
        for (int i = 0; i < 4; i++) {
            final int k = i;
            Button m = btn(MOD_NAME[i], false);
            m.setOnClickListener(v -> setMod(k, !modOn[k]));
            modBtn[i] = m;
            keys.addView(m);
        }
        keys.addView(holdKey("Esc", VK_ESCAPE, false));
        keys.addView(holdKey("Tab", VK_TAB, false));
        keys.addView(holdKey("Start", VK_LWIN, false));
        keys.addView(holdKey("←", VK_LEFT, true));
        keys.addView(holdKey("↑", VK_UP, true));
        keys.addView(holdKey("↓", VK_DOWN, true));
        keys.addView(holdKey("→", VK_RIGHT, true));
        keys.addView(holdKey("⌫", VK_BACK, true));
        keys.addView(holdKey("Entf", VK_DELETE, true));
        keys.addView(holdKey("Enter", VK_RETURN, false));
        keys.addView(holdKey("Pos1", VK_HOME, false));
        keys.addView(holdKey("Ende", VK_END, false));
        keys.addView(holdKey("Bild ↑", VK_PRIOR, true));
        keys.addView(holdKey("Bild ↓", VK_NEXT, true));
        keys.addView(holdKey("Einfg", VK_INSERT, false));
        keys.addView(holdKey("Druck", VK_SNAPSHOT, false));
        for (int f = 1; f <= 12; f++) keys.addView(holdKey("F" + f, VK_F1 + f - 1, false));
        keyBar = scroller(keys);
        keyBar.setVisibility(View.GONE);
        root.addView(keyBar, new LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WRAP_CONTENT));

        setContentView(root);
        screen.requestFocus();
    }

    private void toggleKeyBar() {
        boolean show = keyBar.getVisibility() != View.VISIBLE;
        keyBar.setVisibility(show ? View.VISIBLE : View.GONE);
        if (!show) for (int i = 0; i < 4; i++) setMod(i, false);
    }

    private void toggleIme() {
        WindowInsetsController c = getWindow().getInsetsController();
        if (c == null) return;
        if (imeShown) c.hide(WindowInsets.Type.ime());
        else {
            screen.requestFocus();
            c.show(WindowInsets.Type.ime());
        }
    }

    // ------------------------------------------------------------ the PC's screen
    static final class ScreenView extends View {
        private final RemoteActivity a;
        private Bitmap fb;
        private int fw, fh, sw, sh, cx = -32768, cy = -32768;
        private float zoom = 1, panX, panY, fit = 1;
        private final Paint pic = new Paint(Paint.FILTER_BITMAP_FLAG);
        private final Paint arrowFill = new Paint(Paint.ANTI_ALIAS_FLAG), arrowLine = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Path arrow = new Path();
        private final Matrix mx = new Matrix();
        private final float density, slop;

        // gestures
        private static final int IDLE = 0, DOWN = 1, SCROLL = 2, LONG = 3, DRAG = 4, MULTI = 5, WAIT_UP = 6;
        private int state = IDLE;
        private float downX, downY, lastX, lastY;
        private int scrollAxis; // 0 not yet, 1 vertical, 2 horizontal
        private float wheelAcc;
        private long lastMoveSent, lastWheelSent;
        private float pinchDist0, zoom0, focusX0, focusY0, panX0, panY0;
        private long lastTapAt;
        private float lastTapVX, lastTapVY;
        private int lastTapX, lastTapY;
        private final Runnable longPress = () -> {
            if (state == DOWN) {
                state = LONG;
                performHapticFeedback(HapticFeedbackConstants.LONG_PRESS);
            }
        };

        ScreenView(RemoteActivity a) {
            super(a);
            this.a = a;
            density = a.getResources().getDisplayMetrics().density;
            slop = 10 * density;
            setFocusable(true);
            setFocusableInTouchMode(true);
            arrowFill.setColor(0xFFFFFFFF);
            arrowFill.setStyle(Paint.Style.FILL);
            arrowLine.setColor(0xFF000000);
            arrowLine.setStyle(Paint.Style.STROKE);
            arrowLine.setStrokeWidth(1.2f);
            arrowLine.setStrokeJoin(Paint.Join.ROUND);
            // a mouse pointer, tip at 0,0 (units: dp)
            arrow.moveTo(0, 0);
            arrow.lineTo(0, 17);
            arrow.lineTo(4.2f, 13.2f);
            arrow.lineTo(7, 19.5f);
            arrow.lineTo(9.8f, 18.3f);
            arrow.lineTo(7.1f, 12.2f);
            arrow.lineTo(12.5f, 12.2f);
            arrow.close();
        }

        void apply(int fw, int fh, int sw, int sh, int cx, int cy, List<Part> parts) {
            boolean newSource = sw != this.sw || sh != this.sh;
            if (fb == null || fb.getWidth() != fw || fb.getHeight() != fh) {
                fb = Bitmap.createBitmap(fw, fh, Bitmap.Config.ARGB_8888);
                fb.eraseColor(0xFF000000);
            }
            Canvas c = new Canvas(fb);
            for (Part p : parts) {
                c.drawBitmap(p.bm, p.x, p.y, null);
                p.bm.recycle();
            }
            this.fw = fw;
            this.fh = fh;
            this.sw = sw;
            this.sh = sh;
            this.cx = cx;
            this.cy = cy;
            if (newSource) { // other monitor or resolution: show it whole again
                zoom = 1;
                layoutPicture();
            }
            postInvalidateOnAnimation();
        }

        @Override
        protected void onSizeChanged(int w, int h, int ow, int oh) {
            super.onSizeChanged(w, h, ow, oh);
            layoutPicture();
        }

        private void layoutPicture() {
            if (sw <= 0 || sh <= 0 || getWidth() <= 0 || getHeight() <= 0) return;
            fit = Math.min((float) getWidth() / sw, (float) getHeight() / sh);
            clampPan();
            invalidate();
        }

        private float maxZoom() {
            return Math.max(4f, 3f / fit); // up to 3 screen pixels per PC pixel
        }

        private void clampPan() {
            float s = fit * zoom, cw = sw * s, ch = sh * s, w = getWidth(), h = getHeight();
            panX = cw <= w ? (w - cw) / 2 : Math.max(w - cw, Math.min(0, panX));
            panY = ch <= h ? (h - ch) / 2 : Math.max(h - ch, Math.min(0, panY));
        }

        @Override
        protected void onDraw(Canvas canvas) {
            canvas.drawColor(0xFF000000);
            if (fb == null || sw <= 0) return;
            float s = fit * zoom;
            mx.setScale(s * sw / fw, s * sh / fh);
            mx.postTranslate(panX, panY);
            canvas.drawBitmap(fb, mx, pic);
            if (cx != -32768 && cy != -32768) {
                float x = panX + cx * (float) sw / fw * s, y = panY + cy * (float) sh / fh * s;
                canvas.save();
                canvas.translate(x, y);
                canvas.scale(density, density);
                canvas.drawPath(arrow, arrowFill);
                canvas.drawPath(arrow, arrowLine);
                canvas.restore();
            }
        }

        private int srcX(float vx) {
            return Math.max(0, Math.min(sw - 1, Math.round((vx - panX) / (fit * zoom))));
        }

        private int srcY(float vy) {
            return Math.max(0, Math.min(sh - 1, Math.round((vy - panY) / (fit * zoom))));
        }

        private boolean onPicture(float vx, float vy) {
            float s = fit * zoom;
            return vx >= panX && vy >= panY && vx < panX + sw * s && vy < panY + sh * s;
        }

        @Override
        @SuppressWarnings("ClickableViewAccessibility")
        public boolean onTouchEvent(MotionEvent e) {
            if (fb == null || sw <= 0) return true;
            if (a.help.getVisibility() == View.VISIBLE) a.help.setVisibility(View.GONE);
            float x = e.getX(), y = e.getY();
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    downX = lastX = x;
                    downY = lastY = y;
                    scrollAxis = 0;
                    wheelAcc = 0;
                    state = onPicture(x, y) ? DOWN : WAIT_UP;
                    if (state == DOWN) postDelayed(longPress, 450);
                    return true;

                case MotionEvent.ACTION_POINTER_DOWN:
                    removeCallbacks(longPress);
                    if (state == DRAG) a.dragEnd(srcX(lastX), srcY(lastY));
                    if (e.getPointerCount() >= 2) {
                        state = MULTI;
                        pinchDist0 = Math.max(1, spacing(e));
                        zoom0 = zoom;
                        focusX0 = (e.getX(0) + e.getX(1)) / 2;
                        focusY0 = (e.getY(0) + e.getY(1)) / 2;
                        panX0 = panX;
                        panY0 = panY;
                    }
                    return true;

                case MotionEvent.ACTION_MOVE:
                    if (state == MULTI && e.getPointerCount() >= 2) {
                        float fx = (e.getX(0) + e.getX(1)) / 2, fy = (e.getY(0) + e.getY(1)) / 2;
                        float nz = Math.max(1f, Math.min(maxZoom(), zoom0 * spacing(e) / pinchDist0));
                        // the PC point under the fingers stays under the fingers
                        float px = (focusX0 - panX0) / (fit * zoom0), py = (focusY0 - panY0) / (fit * zoom0);
                        zoom = nz;
                        panX = fx - px * fit * nz;
                        panY = fy - py * fit * nz;
                        clampPan();
                        invalidate();
                        return true;
                    }
                    float moved = Math.abs(x - downX) + Math.abs(y - downY);
                    if (state == DOWN && moved > slop) {
                        removeCallbacks(longPress);
                        state = SCROLL;
                        a.mouse(M_MOVE, srcX(downX), srcY(downY), 0); // the wheel goes to the window under the finger
                        lastX = x;
                        lastY = y;
                        scrollAxis = Math.abs(y - downY) >= Math.abs(x - downX) ? 1 : 2;
                    } else if (state == LONG && moved > slop) {
                        state = DRAG;
                        a.dragStart(srcX(downX), srcY(downY));
                    }
                    if (state == SCROLL) {
                        // the content follows the finger: about 2 wheel units per PC pixel
                        float d = scrollAxis == 1 ? (y - lastY) : -(x - lastX);
                        wheelAcc += d / (fit * zoom) * 2f;
                        lastX = x;
                        lastY = y;
                        long now = SystemClock.uptimeMillis();
                        if (Math.abs(wheelAcc) >= 1 && now - lastWheelSent >= 25) {
                            int w = (int) wheelAcc;
                            wheelAcc -= w;
                            lastWheelSent = now;
                            a.mouse(scrollAxis == 1 ? M_WHEEL : M_HWHEEL, srcX(downX), srcY(downY), w);
                        }
                    } else if (state == DRAG) {
                        lastX = x;
                        lastY = y;
                        long now = SystemClock.uptimeMillis();
                        if (now - lastMoveSent >= 15) {
                            lastMoveSent = now;
                            a.mouse(M_MOVE, srcX(x), srcY(y), 0);
                        }
                    }
                    return true;

                case MotionEvent.ACTION_POINTER_UP:
                    if (state == MULTI && e.getPointerCount() <= 2) state = WAIT_UP; // no click when the last finger lifts
                    return true;

                case MotionEvent.ACTION_UP: {
                    removeCallbacks(longPress);
                    int st = state;
                    state = IDLE;
                    if (st == DOWN) {
                        int sx = srcX(x), sy = srcY(y);
                        long now = SystemClock.uptimeMillis();
                        // double click: Windows wants both clicks on (almost) the same pixel
                        if (now - lastTapAt < 500 && Math.abs(x - lastTapVX) + Math.abs(y - lastTapVY) < 28 * density) {
                            sx = lastTapX;
                            sy = lastTapY;
                        }
                        lastTapAt = now;
                        lastTapVX = x;
                        lastTapVY = y;
                        lastTapX = sx;
                        lastTapY = sy;
                        a.click(sx, sy, false);
                    } else if (st == LONG) {
                        a.click(srcX(downX), srcY(downY), true);
                    } else if (st == DRAG) {
                        a.dragEnd(srcX(x), srcY(y));
                    } else if (st == SCROLL && Math.abs(wheelAcc) >= 1) {
                        a.mouse(scrollAxis == 1 ? M_WHEEL : M_HWHEEL, srcX(downX), srcY(downY), (int) wheelAcc);
                    }
                    return true;
                }

                case MotionEvent.ACTION_CANCEL:
                    removeCallbacks(longPress);
                    if (state == DRAG) a.dragEnd(srcX(lastX), srcY(lastY));
                    state = IDLE;
                    return true;
            }
            return true;
        }

        private static float spacing(MotionEvent e) {
            float dx = e.getX(0) - e.getX(1), dy = e.getY(0) - e.getY(1);
            return (float) Math.sqrt(dx * dx + dy * dy);
        }

        // ---------------- keyboard
        @Override
        public boolean onCheckIsTextEditor() {
            return true;
        }

        @Override
        public InputConnection onCreateInputConnection(EditorInfo o) {
            // "visible password": no suggestions, no autocorrect and no learning of what is typed (it may be a password)
            o.inputType = InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS;
            o.imeOptions = EditorInfo.IME_FLAG_NO_FULLSCREEN | EditorInfo.IME_FLAG_NO_EXTRACT_UI |
                    EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING | EditorInfo.IME_ACTION_NONE;
            o.initialSelStart = o.initialSelEnd = 0;
            return new BaseInputConnection(this, true) {
                private void flush() {
                    Editable ed = getEditable();
                    if (ed != null && ed.length() > 0) {
                        String t = ed.toString();
                        ed.clear();
                        a.typeText(t);
                    }
                }

                @Override
                public boolean commitText(CharSequence text, int pos) {
                    super.commitText(text, pos);
                    flush();
                    return true;
                }

                @Override
                public boolean finishComposingText() {
                    super.finishComposingText();
                    flush();
                    return true;
                }

                @Override
                public boolean deleteSurroundingText(int before, int after) {
                    Editable ed = getEditable();
                    if (ed != null && ed.length() > 0) return super.deleteSurroundingText(before, after);
                    for (int i = 0; i < Math.min(before, 64); i++) a.pressKey(VK_BACK);
                    for (int i = 0; i < Math.min(after, 64); i++) a.pressKey(VK_DELETE);
                    return true;
                }

                @Override
                public boolean performEditorAction(int action) {
                    a.pressKey(VK_RETURN);
                    return true;
                }
            };
        }

        @Override
        public boolean onKeyDown(int kc, KeyEvent e) {
            return a.onKey(kc, e, true) || super.onKeyDown(kc, e);
        }

        @Override
        public boolean onKeyUp(int kc, KeyEvent e) {
            return a.onKey(kc, e, false) || super.onKeyUp(kc, e);
        }

        @Override
        public boolean onKeyMultiple(int kc, int count, KeyEvent e) {
            String chars = e.getCharacters();
            if (kc == KeyEvent.KEYCODE_UNKNOWN && !TextUtils.isEmpty(chars)) {
                a.typeText(chars);
                return true;
            }
            return super.onKeyMultiple(kc, count, e);
        }
    }
}
