package de.notnixxus.fernsperre;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.UUID;

/** Immutable most-recent-first order. Publish a staged addition only after both keys and metadata are durable. */
final class ProfileIndex {
    final List<String> ids;

    private ProfileIndex(List<String> ids) {
        this.ids = Collections.unmodifiableList(ids);
    }

    static ProfileIndex read(String saved, boolean legacy) {
        if (saved == null) saved = legacy ? "legacy" : "";
        List<String> ids = new ArrayList<>();
        if (!saved.isEmpty()) {
            for (String id : saved.split(",", -1)) {
                if ((!id.equals("legacy") && !id.matches("[0-9a-f]{32}")) || ids.contains(id))
                    throw new IllegalArgumentException("Ungültige PC-Liste.");
                ids.add(id);
            }
        }
        return new ProfileIndex(ids);
    }

    String active() { return ids.isEmpty() ? "" : ids.get(0); }
    String suffix() { return active().equals("legacy") ? "" : "." + active(); }
    String encode() { return String.join(",", ids); }

    ProfileIndex add() {
        List<String> next = new ArrayList<>(ids);
        next.add(0, UUID.randomUUID().toString().replace("-", ""));
        return new ProfileIndex(next);
    }

    ProfileIndex select(String id) {
        List<String> next = new ArrayList<>(ids);
        if (!next.remove(id)) throw new IllegalArgumentException("Unbekannter PC.");
        next.add(0, id);
        return new ProfileIndex(next);
    }

    ProfileIndex removeActive() {
        List<String> next = new ArrayList<>(ids);
        next.remove(0);
        return new ProfileIndex(next);
    }
}
