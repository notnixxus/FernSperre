package de.notnixxus.fernsperre;

import android.app.Activity;
import android.content.*;
import android.database.Cursor;
import android.net.Uri;
import android.provider.DocumentsContract;
import android.provider.DocumentsContract.Document;
import android.provider.OpenableColumns;
import android.util.Base64;
import android.webkit.MimeTypeMap;
import java.io.*;
import java.util.*;
import org.json.*;

/** Session-only document grants. JS receives opaque indices, never URIs. */
final class ShareBridge {
    private static final int FILES = 301, TREE = 302, DEST = 303;
    private static final long LIMIT = 512L << 20;
    private static final List<Uri> sources = new ArrayList<>(), files = new ArrayList<>();
    private static final Map<String,Uri> folders = new HashMap<>();
    private static Uri tree, destination, partial;
    private static InputStream input;
    private static OutputStream output;
    private static ContentResolver resolver;
    private static long offset;
    private static int reading = -1, pending, revision, visited;
    private static String writing;
    private static JSONArray selection;

    private static void close() {
        try { if (input != null) input.close(); } catch (Exception ignored) {}
        try { if (output != null) output.close(); } catch (Exception ignored) {}
        if (partial != null) try { DocumentsContract.deleteDocument(resolver, partial); } catch (Exception ignored) {}
        partial = null; input = null; output = null; writing = null; reading = -1; offset = 0;
    }
    private static void reset() {
        close(); sources.clear(); files.clear(); tree = null; selection = null; revision++;
    }
    static synchronized void clear() {
        reset(); destination = null; folders.clear(); pending = 0; resolver = null;
    }
    static synchronized void receive(Intent safe) {
        reset();
        if (Intent.ACTION_SEND.equals(safe.getAction())) sources.add((Uri)safe.getParcelableExtra(Intent.EXTRA_STREAM));
        else sources.addAll(safe.<Uri>getParcelableArrayListExtra(Intent.EXTRA_STREAM));
    }
    static synchronized boolean result(int code, int resultCode, Intent data) {
        if (code < FILES || code > DEST) return false;
        if (pending != code) return true;
        pending = 0;
        if (resultCode != Activity.RESULT_OK || data == null) return true;
        Uri uri = data.getData();
        if (code == DEST) {
            close(); destination = uri; folders.clear(); revision++;
        } else {
            reset();
            if (code == TREE) tree = uri;
            else if (data.getClipData() != null) {
                ClipData clip = data.getClipData();
                if (clip.getItemCount() <= 500)
                    for (int i = 0; i < clip.getItemCount(); i++) sources.add(clip.getItemAt(i).getUri());
            } else if (uri != null) sources.add(uri);
        }
        return true;
    }
    private static String name(String n) throws IOException {
        if (n == null || n.trim().isEmpty() || n.startsWith(".") || n.length() > 120 ||
                n.matches("(?s).*[\\\\/:*?\"<>|\\p{Cntrl}].*")) throw new IOException("Ungültiger Dateiname.");
        return n;
    }
    private static void add(JSONArray rows, Uri uri, String path, long size) throws Exception {
        if (files.size() >= 500 || size > LIMIT) throw new IOException("Maximal 500 Dateien und 512 MiB.");
        rows.put(new JSONObject().put("path", path).put("size",size).put("id",files.size()));
        files.add(uri);
    }
    private static void scan(JSONArray rows, String id, String prefix, int depth) throws Exception {
        if (depth > 15) throw new IOException("Zu viele Unterordner.");
        Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(tree,id);
        String[] cols = {Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_MIME_TYPE, Document.COLUMN_SIZE};
        try (Cursor c = resolver.query(children,cols,null,null,null)) {
            if (c == null) throw new IOException("Ordner nicht verfügbar.");
            while (c.moveToNext()) {
                if (++visited > 1000) throw new IOException("Zu viele Einträge.");
                String child = c.getString(0), part = c.getString(1);
                if (part == null || part.startsWith(".")) continue;
                String path = prefix + name(part);
                if (Document.MIME_TYPE_DIR.equals(c.getString(2))) scan(rows,child,path + "/",depth+1);
                else add(rows,DocumentsContract.buildDocumentUriUsingTree(tree,child),path,c.isNull(3)?-1:c.getLong(3));
            }
        }
    }
    private static JSONArray list() throws Exception {
        if (selection != null) return selection;
        JSONArray rows = new JSONArray();
        files.clear(); visited = 0;
        List<Uri> items = new ArrayList<>(sources);
        if (tree != null) items.add(DocumentsContract.buildDocumentUriUsingTree(tree,DocumentsContract.getTreeDocumentId(tree)));
        for (Uri u : items) {
            if (u == null || !"content".equals(u.getScheme())) throw new IOException("Ungültige Quelle.");
            try (Cursor c = resolver.query(u,new String[]{OpenableColumns.DISPLAY_NAME,OpenableColumns.SIZE},null,null,null)) {
                if (c == null || !c.moveToFirst()) throw new IOException("Keine Leseberechtigung.");
                String n = name(c.getString(0));
                if (tree == null) add(rows,u,n,c.isNull(1)?-1:c.getLong(1));
                else scan(rows,DocumentsContract.getTreeDocumentId(tree),n+"/",1);
            }
        }
        return selection = rows;
    }
    private static void startWrite(String path) throws Exception {
        if (destination == null) throw new IOException("Zielordner auswählen.");
        String[] parts = path.split("/",-1);
        if (parts.length > 16) throw new IOException("Zu viele Unterordner.");
        Uri parent = DocumentsContract.buildDocumentUriUsingTree(destination,DocumentsContract.getTreeDocumentId(destination));
        String key = "";
        for (int i=0; i<parts.length-1; i++) {
            key += name(parts[i]) + "/";
            if (!folders.containsKey(key)) {
                Uri sub = DocumentsContract.createDocument(resolver,parent,Document.MIME_TYPE_DIR,parts[i]);
                if (sub == null) throw new IOException("Ordner konnte nicht angelegt werden.");
                folders.put(key,sub);
            }
            parent = folders.get(key);
        }
        String file = name(parts[parts.length-1]);
        String mime = MimeTypeMap.getSingleton().getMimeTypeFromExtension(file.substring(file.lastIndexOf('.')+1).toLowerCase(Locale.ROOT));
        partial = DocumentsContract.createDocument(resolver,parent,mime == null ? "application/octet-stream" : mime,file);
        if (partial == null) throw new IOException("Datei konnte nicht angelegt werden.");
        output = resolver.openOutputStream(partial,"w");
        if (output == null) throw new IOException("Schreiben fehlgeschlagen.");
        writing = path;
    }
    static synchronized String handle(MainActivity activity, String method, String arg) throws Exception {
        resolver = activity.getApplicationContext().getContentResolver();
        JSONObject a = new JSONObject(arg), r = new JSONObject().put("ok",true);
        try {
            switch (method) {
                case "share.pick":
                    int code = a.getBoolean("dest") ? DEST : a.optBoolean("folder") ? TREE : FILES;
                    Intent intent = new Intent(code == FILES ? Intent.ACTION_OPEN_DOCUMENT : Intent.ACTION_OPEN_DOCUMENT_TREE);
                    if (code == FILES) intent.setType("*/*").addCategory(Intent.CATEGORY_OPENABLE).putExtra(Intent.EXTRA_ALLOW_MULTIPLE,true);
                    pending = code;
                    activity.runOnUiThread(() -> activity.startActivityForResult(intent,code));
                    break;
                case "share.selection":
                    r.put("files",list()).put("revision",revision).put("dest",destination != null);
                    break;
                case "share.cancel": close(); break;
                case "share.clear": clear(); break;
                case "share.read":
                case "share.write":
                    if (a.getInt("revision") != revision) throw new IOException("Auswahl geändert.");
                    if (a.getLong("offset") == 0) close();
                    if (offset != a.getLong("offset")) throw new IOException("Übertragung neu starten.");
                    if (method.equals("share.read")) {
                        int id = a.getInt("id");
                        if (offset == 0) { input = resolver.openInputStream(files.get(id)); reading = id; }
                        if (input == null || reading != id) throw new IOException("Quelle geändert.");
                        byte[] block = new byte[24576];
                        int n = input.read(block);
                        if (n == 0 || offset + n > LIMIT) throw new IOException("Leselimit erreicht.");
                        offset += Math.max(n,0);
                        r.put("data",Base64.encodeToString(block,0,Math.max(n,0),Base64.NO_WRAP)).put("done",n < 0);
                        if (n < 0) close();
                    } else {
                        String path = a.getString("path");
                        byte[] block = Base64.decode(a.getString("data"),Base64.NO_WRAP);
                        if (block.length > 65536 || offset + block.length > LIMIT) throw new IOException("Schreiblimit erreicht.");
                        if (offset == 0) startWrite(path);
                        if (!path.equals(writing)) throw new IOException("Ziel geändert.");
                        output.write(block); offset += block.length;
                        r.put("offset",offset);
                        if (a.getBoolean("done")) { output.close(); partial = null; close(); }
                    }
                    break;
                default: throw new IOException("Unbekannte Aktion.");
            }
            return r.toString();
        } catch (Exception e) { close(); throw e; }
    }
}
