package de.notnixxus.fernsperre;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.ClipData;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.drawable.Icon;
import android.net.Uri;
import android.os.Process;
import android.service.notification.StatusBarNotification;
import org.json.JSONObject;

import java.util.ArrayList;

final class PhoneActions {
    static final String LOCK = "de.notnixxus.fernsperre.LOCK";
    private static final int WEAR = 151;
    private static final int NOTICE = 152;

    private PhoneActions() {}

    static PendingIntent launch(Context c, boolean lock) {
        Intent target = new Intent(c, MainActivity.class).setAction(lock ? LOCK : Intent.ACTION_MAIN);
        return PendingIntent.getActivity(c, lock ? 1 : 0, target, PendingIntent.FLAG_IMMUTABLE);
    }

    static void cancelWear(Context c) {
        c.getSystemService(NotificationManager.class).cancel(WEAR);
    }

    static boolean hasWear(Context c) {
        for (StatusBarNotification n : c.getSystemService(NotificationManager.class).getActiveNotifications())
            if (n.getId() == WEAR) return true;
        return false;
    }

    static void notify(Context c, boolean wear, JSONObject data) {
        NotificationManager manager = c.getSystemService(NotificationManager.class);
        if (!manager.areNotificationsEnabled()) return;
        String channel = wear ? "shortcuts" : "events";
        manager.createNotificationChannel(new NotificationChannel(channel,
                wear ? "Schnellzugriff" : "Dateien und Timer", NotificationManager.IMPORTANCE_DEFAULT));
        // Ongoing notifications are not mirrored by the Wear OS bridge.
        Notification.Builder builder = new Notification.Builder(c, channel)
                .setSmallIcon(R.drawable.ic_lock)
                .setContentTitle(wear ? "FernSperre" : data.optString("title", "FernSperre"))
                .setContentText(wear ? "Zum Sperren auf dem Handy bestätigen." : data.optString("text"))
                .setContentIntent(launch(c, false))
                .setLocalOnly(!wear)
                .setVisibility(Notification.VISIBILITY_PRIVATE)
                .setAutoCancel(!wear);
        if (wear) builder.addAction(new Notification.Action.Builder(Icon.createWithResource(c, R.drawable.ic_lock),
                "PC sperren", launch(c, true)).build());
        manager.notify(wear ? WEAR : NOTICE, builder.build());
    }

    /** Rebuild from the granted clip only. Never forward nested intents, file paths or permission flags. */
    static Intent incoming(Context c, Intent source) {
        try {
            int read = Intent.FLAG_GRANT_READ_URI_PERMISSION;
            if ((source.getFlags() & read) == 0) return null;
            ClipData clip = source.getClipData();
            boolean single = Intent.ACTION_SEND.equals(source.getAction());
            if (clip == null || clip.getItemCount() == 0 || clip.getItemCount() > (single ? 1 : 64)) return null;
            ArrayList<Uri> uris = new ArrayList<>();
            for (int i = 0; i < clip.getItemCount(); i++) {
                Uri raw = clip.getItemAt(i).getUri();
                if (raw == null) return null;
                Uri uri = Uri.parse(raw.toString());
                if (!"content".equals(uri.getScheme()) || uri.getAuthority() == null || uri.getAuthority().isEmpty()
                        || uri.getUserInfo() != null || uri.getAuthority().startsWith(c.getPackageName())
                        || c.checkUriPermission(uri, Process.myPid(), Process.myUid(), read)
                            != PackageManager.PERMISSION_GRANTED) return null;
                uris.add(uri);
            }
            Intent safe = new Intent(source.getAction());
            if (single) safe.putExtra(Intent.EXTRA_STREAM, uris.get(0));
            else safe.putParcelableArrayListExtra(Intent.EXTRA_STREAM, uris);
            return safe;
        } catch (RuntimeException malformed) {
            return null;
        }
    }
}
