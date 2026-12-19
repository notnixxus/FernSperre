package de.notnixxus.fernsperre;

import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.Context;
import android.widget.RemoteViews;

/** No profile data or commands are exposed on the home screen. */
public final class LockWidget extends AppWidgetProvider {
    @Override public void onUpdate(Context context, AppWidgetManager manager, int[] ids) {
        RemoteViews views = new RemoteViews(context.getPackageName(), R.layout.lock_widget);
        views.setOnClickPendingIntent(R.id.open_app, PhoneActions.launch(context, false));
        views.setOnClickPendingIntent(R.id.lock_pc, PhoneActions.launch(context, true));
        manager.updateAppWidget(ids, views);
    }
}
