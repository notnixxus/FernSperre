package de.notnixxus.fernsperre;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.drawable.Icon;
import android.service.notification.StatusBarNotification;
import org.json.JSONObject;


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
}
