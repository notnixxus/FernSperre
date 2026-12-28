import de.notnixxus.fernsperre.Proto;
import de.notnixxus.fernsperre.Wake;

import java.util.Arrays;
import java.util.List;

import javax.crypto.Cipher;
import javax.crypto.Mac;
import javax.crypto.spec.IvParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/** Desktop test: pairs with "FernSperre.exe /testserver" and runs commands, plus attack checks. */
public class TestClient {
    static int fails = 0;
    static void check(boolean ok, String what) {
        System.out.println((ok ? "OK   " : "FAIL ") + what);
        if (!ok) fails++;
    }

    static Proto.Keys keys(byte[] enc, byte[] mac) {
        return new Proto.Keys() {
            public byte[][] encrypt(byte[] p) throws Exception {
                Cipher c = Cipher.getInstance("AES/CBC/PKCS5Padding");
                c.init(Cipher.ENCRYPT_MODE, new SecretKeySpec(enc, "AES"));
                return new byte[][]{c.getIV(), c.doFinal(p)};
            }
            public byte[] decrypt(byte[] iv, byte[] ct) throws Exception {
                Cipher c = Cipher.getInstance("AES/CBC/PKCS5Padding");
                c.init(Cipher.DECRYPT_MODE, new SecretKeySpec(enc, "AES"), new IvParameterSpec(iv));
                return c.doFinal(ct);
            }
            public byte[] mac(byte[] d) throws Exception {
                Mac m = Mac.getInstance("HmacSHA256");
                m.init(new SecretKeySpec(mac, "HmacSHA256"));
                return m.doFinal(d);
            }
        };
    }

    public static void main(String[] a) throws Exception {
        String code = a[0];
        List<String> hosts = Arrays.asList("127.0.0.1:0", "127.0.0.1:47812"); // closed local port -> failover

        // wrong code first? No: a wrong code closes the window. Test that last.
        Proto.Paired p = Proto.pair(hosts, code, "Test-Handy \"Pixel\"");
        check(p.deviceId.length() == 32, "Kopplung (mit Ausweich-Adresse) dev=" + p.deviceId);
        Proto.Keys k = keys(p.encKey, p.macKey);

        String st = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"status\"}", null);
        System.out.println("     status: " + st);
        check(st.contains("\"ok\":true") && st.contains("\"pc\""), "Status verschlüsselt abgefragt");

        // --- wake-on-LAN: the PC reports its wired network card(s), the app builds and sends the magic packet
        java.util.regex.Matcher wm = java.util.regex.Pattern.compile("\"mac\":\"([0-9A-F]{12})\",\"ip\":\"([0-9.]+)\",\"bc\":\"([0-9.]+)\",\"prefix\":(\\d+)").matcher(st);
        boolean hasCard = wm.find();
        check(st.contains("\"wake\":[") && (!hasCard || (Wake.ipv4(wm.group(2)) && Wake.ipv4(wm.group(3))
                && Wake.sameSubnet(Wake.ip(wm.group(2)), Wake.ip(wm.group(3)), Integer.parseInt(wm.group(4))) && Wake.mac(wm.group(1)).length == 6)),
              "Status meldet Netzwerkkarte zum Starten: " + (hasCard ? "ja (Netz /" + wm.group(4) + ")" : "keine LAN-Karte"));
        byte[] mp = Wake.packet(Wake.mac("0a-1b-2c-3d-4e-5f"));
        boolean shape = mp.length == 102;
        for (int i = 0; i < 6 && shape; i++) shape = mp[i] == (byte) 0xFF;
        for (int r = 0; r < 16 && shape; r++) shape = mp[6 + r * 6] == 0x0A && mp[11 + r * 6] == 0x5F;
        check(shape, "Startsignal: 6 x FF + 16 x MAC = 102 Bytes");
        boolean rejected = false;
        try { Wake.mac("01:00:5E:00:00:01"); } catch (IllegalArgumentException e) { rejected = true; }
        try { Wake.mac("0A1B2C3D4E5"); rejected = false; } catch (IllegalArgumentException e) { }
        check(rejected && !Wake.ipv4("pc.example.com") && !Wake.ipv4("256.1.1.1") && Wake.ipv4("192.168.178.255"),
              "ungültige MAC und Namen statt Adressen werden abgelehnt");
        check(Wake.sameSubnet(Wake.ip("192.168.178.20"), Wake.ip("192.168.178.42"), 24)
                && !Wake.sameSubnet(Wake.ip("192.168.178.20"), Wake.ip("192.168.1.5"), 24)
                && Wake.sameSubnet(Wake.ip("192.168.178.20"), Wake.ip("192.168.1.5"), 16), "gleiches Netz erkannt");
        try (java.net.DatagramSocket rx = new java.net.DatagramSocket(0, java.net.InetAddress.getLoopbackAddress());
             java.net.DatagramSocket tx = new java.net.DatagramSocket()) {
            rx.setSoTimeout(3000);
            tx.setBroadcast(true);
            int n = Wake.send(tx, Arrays.asList("0A1B2C3D4E5F", "kaputt"), Arrays.asList("127.0.0.1", "pc.example.com"),
                              new int[]{rx.getLocalPort()}, 2);
            java.net.DatagramPacket got = new java.net.DatagramPacket(new byte[200], 200);
            rx.receive(got);
            check(n == 2 && Arrays.equals(Arrays.copyOf(got.getData(), got.getLength()), mp),
                  "Startsignal gesendet und empfangen (" + n + " Pakete, nur gültige Ziele)");
        }

        String apps = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"apps\"}", null);
        int count = apps.split("\"id\"").length - 1;
        check(count > 5, "Programmliste: " + count + " Einträge");
        String firstId = apps.replaceAll("(?s).*?\"id\":\"([0-9a-f]{16})\".*", "$1");
        String la = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"launch\",\"id\":\"" + firstId + "\"}", null);
        check(la.contains("Test: würde öffnen"), "Programm öffnen (Testmodus): " + la);
        String bad = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"launch\",\"id\":\"C:\\\\Windows\\\\System32\\\\cmd.exe\"}", null);
        check(bad.contains("\"ok\":false"), "beliebiger Pfad wird abgelehnt: " + bad);

        String wins = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"windows\"}", null);
        check(wins.contains("\"windows\""), "Fensterliste: " + (wins.split("\"title\"").length - 1) + " Fenster");
        String lock = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"lock\"}", null);
        check(lock.contains("Test: würde sperren"), "Sperren (Testmodus)");

        // PC self-update: offer comes from GitHub (may fail without network), installing never happens in test mode
        String vl = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"verlauf\",\"days\":7}", null);
        check(vl.contains("\"ok\":true") && vl.contains("Programm geöffnet") && vl.contains("PC gesperrt") && vl.contains("\"days\":7"),
              "Verlauf zeigt die Handy-Aktionen: " + (vl.split("\"kind\"").length - 1) + " Einträge");
        String ro = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"remote-open\"}", null);
        check(ro.contains("\"ok\":false"), "Fernsteuerung gibt es nicht mehr: " + ro);
        String pui = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"pc-update-info\"}", null);
        check(pui.contains("\"current\":\"") && pui.contains("\"ok\":true"), "PC-Update: Version und Angebot abgefragt: " + pui.replaceAll("\"notes\":\"[^\"]*\"", "\"notes\":…"));
        String pu = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"pc-update\",\"tag\":\"v99.0.0\"}", null);
        check(pu.contains("Bitte das Entsperr-Passwort"), "PC-Update ohne Passwort abgelehnt: " + pu);
        pu = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"pc-update\",\"tag\":\"v99.0.0\",\"pw\":\"Geheim-42\"}", null);
        check(pu.contains("\"ok\":false") && pu.contains("Testmodus"), "PC-Update im Testmodus nie installiert: " + pu);
        // The test host simulates unlock when Windows does not report an unlocked desktop.
        String unl = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"unlock\"}", null);
        check(unl.contains("Bitte das Entsperr-Passwort"), "Entsperren ohne Passwort abgelehnt: " + unl);
        unl = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"unlock\",\"pw\":\"falsch1\"}", null);
        check(unl.contains("Falsches Entsperr-Passwort (noch 2"), "falsches Passwort abgelehnt: " + unl);
        unl = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"unlock\",\"pw\":\"Geheim-42\"}", null);
        String expected = st.contains("\"locked\":false") ? "schon entsperrt" : "Entsperrt.";
        check(unl.contains("\"ok\":true") && unl.contains(expected), "valid test password accepted");
        for (int i = 1; i <= 3; i++) unl = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"unlock\",\"pw\":\"falsch" + i + "\"}", null);
        check(unl.contains("5 Minuten gesperrt"), "3 Fehlversuche -> Pause (Zähler nach Erfolg zurückgesetzt): " + unl);
        unl = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"unlock\",\"pw\":\"Geheim-42\"}", null);
        check(unl.contains("Wieder möglich ab"), "auch richtiges Passwort während der Pause gesperrt: " + unl);
        st = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"status\"}", null);
        check(st.contains("\"unlock\":true"), "Status meldet Entsperren verfügbar");

        // --- shutdown / restart (test server: nothing really happens)
        String pw = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"power\",\"action\":\"cancel\"}", null);
        check(pw.contains("\"ok\":false") && pw.contains("kein Herunterfahren"), "Abbrechen ohne Auftrag gemeldet: " + pw);
        pw = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"power\",\"action\":\"format-c\"}", null);
        check(pw.contains("Ungültige Aktion"), "unbekannte Aktion abgelehnt: " + pw);
        pw = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"power\",\"action\":\"shutdown\"}", null);
        check(pw.contains("\"ok\":true") && pw.contains("\"power\":\"shutdown\"") && pw.contains("\"powerIn\":30"), "Herunterfahren geplant: " + pw);
        st = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"status\"}", null);
        // Allow for time spent connecting to the fallback address.
        check(st.contains("\"power\":\"shutdown\"") && st.matches("(?s).*\"powerIn\":(1[0-9]|2[0-9]|30)[,}].*"), "Status zeigt Countdown: " + st.replaceAll("(?s).*(\"power\":\"[a-z]+\",\"powerIn\":\\d+).*", "$1"));
        pw = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"power\",\"action\":\"restart\"}", null);
        check(pw.contains("schon das Herunterfahren geplant"), "zweiter Auftrag während Countdown abgelehnt: " + pw);
        pw = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"power\",\"action\":\"cancel\"}", null);
        check(pw.contains("\"ok\":true") && pw.contains("Abgebrochen"), "Abbrechen: " + pw);
        st = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"status\"}", null);
        check(st.contains("\"power\":null"), "Status nach Abbruch ohne Countdown");
        pw = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"power\",\"action\":\"restart\"}", null);
        check(pw.contains("\"power\":\"restart\"") && pw.contains("neu."), "Neustart geplant: " + pw);
        pw = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"power\",\"action\":\"cancel\"}", null);
        check(pw.contains("\"ok\":true"), "Neustart abgebrochen");

        boolean noApk = a.length > 1 && "--no-apk".equals(a[1]);
        checkUpdate(hosts, p, k, noApk);
        // --- attacks
        byte[] wrong = new byte[32];
        try { Proto.call(hosts, p.deviceId, keys(p.encKey, wrong), "{\"cmd\":\"status\"}", null); check(false, "falscher MAC-Schlüssel"); }
        catch (Proto.ProtoException e) { check(e.getMessage().contains("verweigert"), "falscher Schlüssel abgewiesen"); }
        try { Proto.call(hosts, "00000000000000000000000000000000", k, "{\"cmd\":\"status\"}", null); check(false, "fremde Geräte-ID"); }
        catch (Proto.ProtoException e) { check(e.getMessage().contains("verweigert"), "unbekannte Geräte-ID abgewiesen"); }
        // response from an impostor is rejected (wrong mac key on our side = server answer does not verify)
        // -> covered by MAC check in Proto.call; simulate: server ok but our verify key differs
        Proto.Keys half = new Proto.Keys() {
            public byte[][] encrypt(byte[] x) throws Exception { return k.encrypt(x); }
            public byte[] decrypt(byte[] iv, byte[] ct) throws Exception { return k.decrypt(iv, ct); }
            int calls = 0;
            public byte[] mac(byte[] d) throws Exception { return calls++ == 0 ? k.mac(d) : new byte[32]; }
        };
        try { Proto.call(hosts, p.deviceId, half, "{\"cmd\":\"status\"}", null); check(false, "Antwortprüfung"); }
        catch (Proto.ProtoException e) { check(e.getMessage().contains("nicht vom gekoppelten PC"), "gefälschte Antwort wird verworfen"); }

        // pairing is closed after success
        try { Proto.pair(hosts, code, "Angreifer"); check(false, "zweite Kopplung"); }
        catch (Proto.ProtoException e) { check(e.getMessage().contains("keine Kopplung offen"), "Kopplung nach Erfolg geschlossen"); }

        System.out.println(fails == 0 ? "\nALLES OK" : "\n" + fails + " FEHLER");
        System.exit(fails);
    }

    static void checkUpdate(List<String> hosts, Proto.Paired p, Proto.Keys k, boolean noApk) throws Exception {
        String ui = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"update-info\"}", null);
        if (noApk) {
            check(ui.contains("\"ok\":true") && ui.contains("\"code\":0") && !ui.contains("\"token\""),
                  "PC-only build reports no update");
            return;
        }
        check(ui.contains("\"code\":") && ui.contains("\"sha256\":") && !ui.contains("\"token\""), "Update-Angaben ohne Download-Link: " + ui);
        String ud = Proto.call(hosts, p.deviceId, k, "{\"cmd\":\"update-info\",\"download\":true}", null);
        java.util.regex.Matcher mt = java.util.regex.Pattern.compile("\"token\":\"([0-9a-f]{32})\"").matcher(ud);
        java.util.regex.Matcher ms = java.util.regex.Pattern.compile("\"sha256\":\"([0-9a-f]{64})\"").matcher(ud);
        java.util.regex.Matcher mz = java.util.regex.Pattern.compile("\"size\":(\\d+)").matcher(ud);
        boolean complete = mt.find() && ms.find() && mz.find();
        check(complete, "received download metadata");
        if (!complete) return;
        long usize = Long.parseLong(mz.group(1));
        java.io.ByteArrayOutputStream apkOut = new java.io.ByteArrayOutputStream();
        java.security.MessageDigest md = java.security.MessageDigest.getInstance("SHA-256");
        Proto.download(hosts, "/update/" + mt.group(1), usize, apkOut, md, null);
        StringBuilder hx = new StringBuilder(); for (byte b : md.digest()) hx.append(String.format("%02x", b & 0xff));
        byte[] apkBytes = apkOut.toByteArray();
        check(hx.toString().equals(ms.group(1)) && apkBytes.length == usize && usize >= 2 && apkBytes[0] == 'P' && apkBytes[1] == 'K',
              "App-Update geladen, Prüfsumme stimmt (" + usize + " Bytes)");
        try {
            Proto.download(hosts, "/update/" + mt.group(1), usize, new java.io.ByteArrayOutputStream(),
                    java.security.MessageDigest.getInstance("SHA-256"), null);
            check(false, "update link was accepted twice");
        } catch (Proto.ProtoException e) {
            check(e.getMessage().contains("(404)"), "consumed update link rejected");
        }
        try { Proto.download(hosts, "/update/0123456789abcdef0123456789abcdef", usize, new java.io.ByteArrayOutputStream(),
                             java.security.MessageDigest.getInstance("SHA-256"), null); check(false, "falscher Update-Link angenommen"); }
        catch (Proto.ProtoException e) { check(e.getMessage().contains("abgelehnt"), "falscher Update-Link abgewiesen: " + e.getMessage()); }
    }
}
