package de.notnixxus.fernsperre;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageInstaller;
import android.content.pm.ResolveInfo;
import android.os.Build;

/** Result of the update install session. Not exported: only reachable through our own PendingIntent. */
public class UpdateReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent i) {
        int st = i.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE);
        if (st == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            Intent confirm = Build.VERSION.SDK_INT >= 33
                    ? i.getParcelableExtra(Intent.EXTRA_INTENT, Intent.class)
                    : legacyExtra(i);
            if (confirm == null) return;
            // only ever open the system's own install confirmation, never hand out URI grants
            ResolveInfo ri = c.getPackageManager().resolveActivity(confirm, 0);
            if (ri == null || ri.activityInfo == null
                    || (ri.activityInfo.applicationInfo.flags & ApplicationInfo.FLAG_SYSTEM) == 0) {
                MainActivity.updateResult("Unerwartete Installationsanfrage – abgebrochen.");
                return;
            }
            confirm.removeFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION
                    | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION | Intent.FLAG_GRANT_PREFIX_URI_PERMISSION);
            confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            try { c.startActivity(confirm); }
            catch (Exception e) { MainActivity.updateResult("Installation konnte nicht starten: " + e.getMessage()); }
            return;
        }
        if (st == PackageInstaller.STATUS_SUCCESS) {
            MainActivity.updateResult(null);
            return;
        }
        String msg = i.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE);
        MainActivity.updateResult(st == PackageInstaller.STATUS_FAILURE_ABORTED
                ? "Update abgebrochen."
                : "Update fehlgeschlagen" + (msg == null ? "." : ": " + msg));
    }

    @SuppressWarnings("deprecation")
    private static Intent legacyExtra(Intent i) {
        Object o = i.getParcelableExtra(Intent.EXTRA_INTENT);
        return o instanceof Intent ? (Intent) o : null;
    }
}
