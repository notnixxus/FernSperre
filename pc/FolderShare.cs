using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace FernSperre
{
    // One explicitly selected exchange directory, scoped to one attended session.
    sealed class FolderShare : IDisposable
    {
        readonly string root;
        readonly Dictionary<string,string> pending = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> received = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,string> trash = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        const long Limit = 512L * 1024 * 1024;
        long written;
        bool closed;
        static readonly HashSet<string> Types = new HashSet<string>(
            ".txt .md .csv .pdf .png .jpg .jpeg .webp .gif .heic .mp4 .mov .m4a .mp3 .ogg .wav .webm .docx .xlsx .pptx .odt .ods .zip".Split(' '),
            StringComparer.OrdinalIgnoreCase);

        public FolderShare(string path)
        {
            var dir = new DirectoryInfo(path);
            if (!dir.Exists || dir.Parent == null || !Plain(dir)) throw new IOException("Bitte einen normalen Unterordner wählen.");
            root = dir.FullName.TrimEnd('\\');
        }

        static bool Plain(FileSystemInfo item)
        {
            return (item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) == 0;
        }

        static bool Allowed(string part)
        {
            return part.Length > 0 && part.Length <= 120 && part[0] != '.' && part.Trim() == part &&
                !part.EndsWith(".") && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                !Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        string Resolve(string relative, bool file, bool create)
        {
            if (relative == null || relative.Length > 210 || !Plain(new DirectoryInfo(root))) throw new IOException();
            if (!file && relative == "") return root;
            var parts = relative.Split('/');
            if (parts.Length > 16 || parts.Any(x => !Allowed(x)) ||
                (file && !Types.Contains(Path.GetExtension(parts.Last())))) throw new IOException();
            string current = root;
            for (int i = 0; i < parts.Length; ++i)
            {
                current = Path.Combine(current, parts[i]);
                if (!Path.GetFullPath(current).StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) throw new IOException();
                bool leaf = file && i == parts.Length - 1;
                if (!leaf && create && !Directory.Exists(current)) Directory.CreateDirectory(current);
                if (leaf && create && !File.Exists(current) && !Directory.Exists(current)) continue;
                FileSystemInfo x = leaf ? (FileSystemInfo)new FileInfo(current) : new DirectoryInfo(current);
                if (!x.Exists || !Plain(x)) throw new IOException();
            }
            return current;
        }

        public Dictionary<string,object> Call(Dictionary<string,object> r)
        {
            lock (pending)
            {
                if (closed) return Json.Err("Freigabe beendet.");
                try
                {
                    string op = r.Str("action"), path = r.Str("path");
                    if (op == "list")
                    {
                        var dir = new DirectoryInfo(Resolve(path, false, false));
                        var rows = dir.EnumerateFileSystemInfos().Where(f => Plain(f) && Allowed(f.Name) &&
                            (f is DirectoryInfo || Types.Contains(f.Extension))).Take(501).ToArray();
                        var items = rows.Take(500).OrderByDescending(f => f is DirectoryInfo).ThenBy(f => f.Name)
                            .Select(f => Json.Obj("name",f.Name,"dir",f is DirectoryInfo,"size",f is FileInfo ? ((FileInfo)f).Length : 0,
                            "own",received.Contains(f.FullName),"time",f.LastWriteTimeUtc.Ticks.ToString())).ToArray();
                        return Json.Ok("name",dir.Name,"items",items,"more",rows.Length > 500);
                    }
                    if (op == "mkdir") { Resolve(path,false,true); return Json.Ok(); }
                    long offset = r.Long("offset") ?? -1;
                    if (op == "get")
                    {
                        string src = Resolve(path,true,false);
                        using (var stream = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            if (offset < 0 || offset > stream.Length || stream.Length > Limit) throw new IOException();
                            var bytes = new byte[65536];
                            stream.Position = offset;
                            int n = stream.Read(bytes,0,bytes.Length);
                            return Json.Ok("data",Convert.ToBase64String(bytes,0,n),"done",stream.Position == stream.Length,"size",stream.Length);
                        }
                    }
                    if (op == "cancel")
                    {
                        string dst = Resolve(path,true,true), tmp;
                        if (!pending.TryGetValue(dst,out tmp) || !Plain(new FileInfo(tmp))) throw new IOException();
                        File.Delete(tmp);
                        pending.Remove(dst);
                        return Json.Ok();
                    }
                    if (op == "put")
                    {
                        var bytes = Convert.FromBase64String(r.Str("data") ?? "");
                        if (offset < 0 || bytes.Length > 24576 || written + bytes.Length > Limit || received.Count >= 1000)
                            return Json.Err("Übertragungslimit erreicht.");
                        string dst = Resolve(path,true,true);
                        if (offset == 0 && File.Exists(dst))
                        {
                            if (r.Str("conflict") == "skip") return Json.Ok("skipped",true);
                            if (r.Str("conflict") == "version")
                            {
                                string ext = Path.GetExtension(path);
                                string stem = path.Substring(0,path.Length-ext.Length);
                                for (int n = 2; n <= 1000; n++)
                                {
                                    path = stem + " (" + n + ")" + ext;
                                    dst = Resolve(path,true,true);
                                    if (!File.Exists(dst) && !pending.ContainsKey(dst)) break;
                                }
                                if (pending.ContainsKey(dst)) throw new IOException();
                            }
                        }
                        if (File.Exists(dst) || Directory.Exists(dst)) return Json.Err("Ziel existiert bereits.");
                        string tmp;
                        if (!pending.TryGetValue(dst,out tmp))
                        {
                            if (offset != 0 || pending.Count >= 8) throw new IOException();
                            tmp = Path.Combine(Path.GetDirectoryName(dst), "." + Guid.NewGuid().ToString("N") + ".part");
                            using (File.Open(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                            pending.Add(dst,tmp);
                        }
                        if (!Plain(new FileInfo(tmp))) throw new IOException();
                        using (var f = File.Open(tmp, FileMode.Open, FileAccess.Write, FileShare.None))
                        {
                            if (offset == 0) f.SetLength(0);
                            if (f.Length != offset) return Json.Err("Position stimmt nicht. Bitte neu starten.");
                            f.Position = offset;
                            f.Write(bytes,0,bytes.Length);
                            written += bytes.Length;
                        }
                        if (r.Bool("done") == true)
                        {
                            File.Move(tmp,dst);
                            received.Add(dst);
                            pending.Remove(dst);
                        }
                        return Json.Ok("offset",offset + bytes.Length,"path",path);
                    }
                    if (op == "restore")
                    {
                        string dst = Resolve(path,true,true), src;
                        if (!trash.TryGetValue(dst,out src) || !Plain(new FileInfo(src))) throw new IOException();
                        File.Move(src,dst);
                        received.Add(dst);
                        trash.Remove(dst);
                        return Json.Ok();
                    }
                    if (op == "trash" || op == "rename")
                    {
                        string src = Resolve(path,true,false);
                        if (!received.Contains(src)) return Json.Err("Nur neu empfangene Dateien können geändert werden.");
                        string name = op == "trash" ? Path.GetFileName(src) + "." + Guid.NewGuid().ToString("N") + ".papierkorb" : r.Str("name");
                        if (op == "rename" && (!Allowed(name) || !Types.Contains(Path.GetExtension(name)))) throw new IOException();
                        string dst = Path.Combine(Path.GetDirectoryName(src),name);
                        File.Move(src,dst);
                        received.Remove(src);
                        if (op == "trash") trash[src] = dst;
                        else received.Add(dst);
                        return Json.Ok();
                    }
                    return Json.Err("Unbekannte Dateiaktion.");
                }
                catch (Exception) { return Json.Err("Datei nicht verfügbar. Pfad, Dateityp und Freigabe prüfen."); }
            }
        }

        public void Dispose()
        {
            lock (pending)
            {
                closed = true;
                foreach (var file in pending.Values)
                    try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                pending.Clear();
            }
        }
    }
}
