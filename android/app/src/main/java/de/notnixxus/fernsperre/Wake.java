package de.notnixxus.fernsperre;

import java.io.IOException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;

/**
 * Wake-on-LAN: switches the PC on with the "magic packet" (6 x FF, then the MAC 16 times) sent as UDP
 * into the home network. The network card of a PC that is off listens for exactly this. Plain Java, so
 * the desktop test can check it too.
 */
public final class Wake {
    private Wake() {}

    /** The usual Wake-on-LAN ports. */
    public static final int[] PORTS = {9, 7};

    private static final String OCTET = "(25[0-5]|2[0-4]\\d|1\\d\\d|[1-9]?\\d)";

    /** A dotted IPv4 literal only, so nothing ever turns into a name lookup. */
    public static boolean ipv4(String s) {
        return s != null && s.matches(OCTET + "(\\." + OCTET + "){3}");
    }

    public static byte[] mac(String s) {
        String h = s == null ? "" : s.replaceAll("[-: ]", "");
        if (!h.matches("[0-9A-Fa-f]{12}")) throw new IllegalArgumentException("Ungültige MAC-Adresse: " + s);
        byte[] m = new byte[6];
        for (int i = 0; i < 6; i++) m[i] = (byte) Integer.parseInt(h.substring(i * 2, i * 2 + 2), 16);
        if ((m[0] & 1) != 0) throw new IllegalArgumentException("Ungültige MAC-Adresse: " + s);
        return m;
    }

    public static byte[] packet(byte[] mac) {
        byte[] p = new byte[6 + 16 * 6];
        for (int i = 0; i < 6; i++) p[i] = (byte) 0xFF;
        for (int r = 0; r < 16; r++) System.arraycopy(mac, 0, p, 6 + r * 6, 6);
        return p;
    }

    public static byte[] ip(String s) {
        if (!ipv4(s)) throw new IllegalArgumentException("Ungültige Adresse: " + s);
        String[] p = s.split("\\.");
        byte[] b = new byte[4];
        for (int i = 0; i < 4; i++) b[i] = (byte) Integer.parseInt(p[i]);
        return b;
    }

    /** True if both IPv4 addresses lie in the same network of the given prefix length (e.g. 24). */
    public static boolean sameSubnet(byte[] a, byte[] b, int prefix) {
        if (a == null || b == null || a.length != 4 || b.length != 4 || prefix < 1 || prefix > 32) return false;
        for (int i = 0; i < 4; i++) {
            int bits = Math.max(0, Math.min(8, prefix - i * 8));
            int mask = bits == 0 ? 0 : (0xFF << (8 - bits)) & 0xFF;
            if ((a[i] & mask) != (b[i] & mask)) return false;
        }
        return true;
    }

    /**
     * Sends the packet for every MAC to every address and port, several rounds (UDP may drop one).
     * The socket must allow broadcast. Returns how many datagrams went out; throws if none did.
     */
    public static int send(DatagramSocket s, List<String> macs, List<String> addrs, int[] ports, int rounds)
            throws IOException, InterruptedException {
        List<byte[]> packets = new ArrayList<>();
        for (String m : new LinkedHashSet<>(macs)) {
            try { packets.add(packet(mac(m))); } catch (IllegalArgumentException ignored) { }
        }
        if (packets.isEmpty()) throw new IllegalStateException("Der PC hat keine gültige Netzwerkkarte gemeldet.");
        Set<String> to = new LinkedHashSet<>();
        for (String a : addrs) if (ipv4(a)) to.add(a);
        if (to.isEmpty()) throw new IllegalStateException("Keine Zieladresse für das Startsignal.");

        int sent = 0;
        IOException last = null;
        for (int r = 0; r < rounds; r++) {
            if (r > 0) Thread.sleep(150);
            for (byte[] p : packets)
                for (String a : to)
                    for (int port : ports) {
                        try {
                            s.send(new DatagramPacket(p, p.length, InetAddress.getByAddress(ip(a)), port));
                            sent++;
                        } catch (IOException e) {
                            last = e;
                        }
                    }
        }
        if (sent == 0) throw new IOException("Startsignal konnte nicht gesendet werden" + (last != null && last.getMessage() != null ? ": " + last.getMessage() : "."));
        return sent;
    }
}
