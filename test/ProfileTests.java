package de.notnixxus.fernsperre;

/** Run on the JVM without access to any device or real keys. */
public class ProfileTests {
    private static void check(boolean ok, String what) {
        if (!ok) throw new AssertionError(what);
        System.out.println("OK " + what);
    }

    private static void reject(Runnable op, String what) {
        try { op.run(); } catch (IllegalArgumentException expected) { check(true, what); return; }
        throw new AssertionError(what);
    }

    public static void main(String[] args) {
        ProfileIndex first = ProfileIndex.read(null, false);
        check(first.active().isEmpty(), "first install has no selection");
        ProfileIndex old = ProfileIndex.read(null, true);
        check(old.active().equals("legacy") && old.suffix().isEmpty(), "existing preferences and key names stay unchanged");
        ProfileIndex next = old.add();
        check(!next.suffix().isEmpty() && next.ids.size() == 2, "staging isolates the new PC");
        check(old.ids.size() == 1 && old.active().equals("legacy"), "discarding a failed pairing preserves selection");
        ProfileIndex loaded = ProfileIndex.read(next.encode(), true);
        check(loaded.active().equals(next.active()), "selection survives restart");
        ProfileIndex third = loaded.add();
        check(!third.suffix().equals(loaded.suffix()), "additional PCs have separate namespaces");
        ProfileIndex switched = third.select("legacy");
        check(switched.suffix().isEmpty() && switched.ids.size() == 3, "switch back to old PC");
        ProfileIndex left = switched.removeActive();
        check(left.active().equals(third.active()) && left.ids.size() == 2, "remove only the selected PC");
        reject(() -> left.select("legacy"), "unknown profile cannot be selected");
        reject(() -> ProfileIndex.read("../legacy", false), "invalid storage namespace rejected");
        check(ProfileIndex.read("", true).ids.isEmpty(), "explicit removal cannot revive legacy keys");
    }
}
