package de.notnixxus.fernsperre;

import android.content.Context;
import android.content.SharedPreferences;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.List;

/** Only the bridge's single worker mutates the selected profile. */
final class Profiles {
    private final Context context;
    private final SharedPreferences registry;
    volatile ProfileIndex index;

    Profiles(Context context) {
        this.context = context;
        registry = context.getSharedPreferences("pc-list", Context.MODE_PRIVATE);
        index = ProfileIndex.read(registry.getString("order", null),
                context.getSharedPreferences("fernsperre", Context.MODE_PRIVATE).contains("dev"));
    }

    private SharedPreferences prefs(ProfileIndex selection) {
        return context.getSharedPreferences("fernsperre" + selection.suffix(), Context.MODE_PRIVATE);
    }

    SharedPreferences active() { return prefs(index); }

    private void publish(ProfileIndex next) {
        if (!registry.edit().putString("order", next.encode()).commit()) {
            // A failed commit can still change the in-memory cache.
            registry.edit().putString("order", index.encode()).apply();
            throw new IllegalStateException("PC-Liste konnte nicht gespeichert werden.");
        }
        index = next;
    }

    void select(String id) { publish(index.select(id)); }

    void remove() throws Exception {
        ProfileIndex old = index;
        publish(old.removeActive());
        prefs(old).edit().clear().apply();
        new KeyVault(old).delete();
    }

    private static SharedPreferences.Editor appearance(SharedPreferences.Editor editor, JSONObject a) {
        String label = a.optString("label", "").trim();
        String icon = a.optString("icon", "desktop");
        String color = a.optString("color", "#EF4444");
        if (label.length() > 64 || label.matches("(?s).*\\p{Cntrl}.*"))
            throw new IllegalArgumentException("Bitte einen kurzen Namen ohne Zeilenumbruch verwenden.");
        if (!icon.matches("desktop|laptop|server|game") || !color.matches("#[0-9a-fA-F]{6}"))
            throw new IllegalArgumentException("Ungültiges Symbol oder ungültige Farbe.");
        return editor.putString("label", label).putString("icon", icon).putString("color", color);
    }

    void edit(JSONObject a) { appearance(active().edit(), a).apply(); }

    boolean pair(JSONObject a, List<String> hosts, String name) throws Exception {
        ProfileIndex next = index.add();
        SharedPreferences candidate = prefs(next);
        SharedPreferences.Editor editor = appearance(candidate.edit(), a);
        KeyVault vault = new KeyVault(next);
        Proto.Paired p = Proto.pair(hosts, a.optString("code", ""), name);
        boolean sb = vault.store(p.encKey, p.macKey);
        try {
            hosts.add(0, hosts.remove(p.hostIndex));
            if (!editor.putString("dev", p.deviceId).putString("pcId", p.pcId).putString("name", name)
                    .putString("hosts", String.join("\n", hosts)).putBoolean("strongbox", sb).commit())
                throw new IllegalStateException("Profil konnte nicht gespeichert werden.");
            publish(next);
        } catch (Exception failure) {
            candidate.edit().clear().apply();
            vault.delete();
            throw failure;
        }
        return sb;
    }

    static String label(SharedPreferences p) {
        String label = p.getString("label", "");
        String pc = p.getString("pcName", "");
        if (!label.isEmpty()) return label;
        return pc.isEmpty() ? p.getString("hosts", "PC").split("\n", 2)[0] : pc;
    }

    JSONArray list() throws Exception {
        JSONArray result = new JSONArray();
        for (String id : index.ids) {
            SharedPreferences p = prefs(index.select(id));
            result.put(new JSONObject().put("id", id).put("label", label(p)).put("pc", p.getString("pcName", ""))
                    .put("icon", p.getString("icon", "desktop")).put("color", p.getString("color", "#EF4444")));
        }
        return result;
    }
}
