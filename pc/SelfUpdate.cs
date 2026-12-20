using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace FernSperre
{
    /// Update of the PC program itself, started from a paired phone.
    /// Source: only the latest (non-pre) release of the public github.com/notnixxus/FernSperre, only over HTTPS.
    /// The release must contain FernSperre.exe and SHA256SUMS.txt. The downloaded file must match size and
    /// SHA-256, carry exactly the release's version and be newer than the running program. Then the new exe
    /// installs itself (service stopped, files replaced, service started; on error the old exe comes back).
    static class SelfUpdate
    {
        public const string Repo = "notnixxus/FernSperre";
        const string LatestUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";
        const string DownloadPrefix = "https://github.com/" + Repo + "/releases/download/";
        // where github.com redirects release downloads to
        static readonly string[] DownloadHosts = { "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com" };
        public const long MaxExe = 64L * 1024 * 1024;
        public const string Switch = "/update-installieren";

        public sealed class GhAsset
        {
            public string name { get; set; }
            public long size { get; set; }
            public string browser_download_url { get; set; }
        }
        public sealed class GhRelease
        {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public string body { get; set; }
            public List<GhAsset> assets { get; set; }
        }

        public sealed class Release
        {
            public string Tag;
            public Version Version;
            public string ExeUrl, SumsUrl, Notes;
            public long ExeSize;
        }

        // ------------------------------------------------------------------ pure helpers (tested)

        public static Version Current
        {
            get
            {
                var a = typeof(SelfUpdate).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>();
                Version v;
                return a != null && Version.TryParse(a.Version, out v) ? Norm(v) : new Version(0, 0, 0);
            }
        }

        public static string CurrentName
        {
            get
            {
                var a = typeof(SelfUpdate).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                return a != null ? a.InformationalVersion : Current.ToString();
            }
        }

        static Version Norm(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        /// "v1.15.0", "1.15", "v1.15.0-alpha" → 1.15.0; anything else → null
        public static Version ParseTag(string tag)
        {
            if (tag == null) return null;
            var m = Regex.Match(tag, @"^v?(\d{1,4})\.(\d{1,4})(?:\.(\d{1,4}))?(?:-[0-9A-Za-z.]{1,20})?$");
            if (!m.Success) return null;
            return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value),
                m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
        }

        /// The SHA-256 for FernSperre.exe from a sha256sum-style list, or null if missing/ambiguous.
        public static string ParseSums(string text)
        {
            if (text == null) return null;
            var hits = text.Split('\n')
                .Select(l => Regex.Match(l.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(?:\./)?FernSperre\.exe$"))
                .Where(m => m.Success).Select(m => m.Groups[1].Value.ToLowerInvariant()).Distinct().ToList();
            return hits.Count == 1 ? hits[0] : null;
        }

        public static bool DownloadUrlOk(string url, string tag)
        {
            return url != null && tag != null && url.StartsWith(DownloadPrefix + Uri.EscapeDataString(tag) + "/", StringComparison.Ordinal)
                   && !url.Contains("..") && !url.Contains("?") && !url.Contains("#");
        }

        public static bool RedirectHostOk(Uri u)
        {
            return u != null && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort &&
                   DownloadHosts.Contains(u.Host.ToLowerInvariant());
        }

        /// Checks the GitHub answer; returns null and an error text if the release is unusable.
        public static Release Pick(GhRelease r, out string err)
        {
            err = null;
            if (r == null || r.draft || r.prerelease) { err = "Kein gültiges Release gefunden."; return null; }
            var v = ParseTag(r.tag_name);
            if (v == null) { err = "Das neueste Release hat keine lesbare Versionsnummer (" + (r.tag_name ?? "?") + ")."; return null; }
            var assets = r.assets ?? new List<GhAsset>();
            var exe = assets.Where(a => a != null && a.name == "FernSperre.exe").ToList();
            var sums = assets.Where(a => a != null && a.name == "SHA256SUMS.txt").ToList();
            if (exe.Count != 1 || sums.Count != 1) { err = "Im Release " + r.tag_name + " fehlen FernSperre.exe oder SHA256SUMS.txt."; return null; }
            if (exe[0].size <= 0 || exe[0].size > MaxExe || sums[0].size <= 0 || sums[0].size > 64 * 1024) { err = "Ungültige Dateigröße im Release."; return null; }
            if (!DownloadUrlOk(exe[0].browser_download_url, r.tag_name) || !DownloadUrlOk(sums[0].browser_download_url, r.tag_name))
            { err = "Unerwartete Download-Adresse im Release."; return null; }
            string notes = (r.body ?? "").Replace("\r", "");
            if (notes.Length > 600) notes = notes.Substring(0, 600) + " …";
            return new Release { Tag = r.tag_name, Version = v, ExeUrl = exe[0].browser_download_url, ExeSize = exe[0].size,
                                 SumsUrl = sums[0].browser_download_url, Notes = notes };
        }

        // ------------------------------------------------------------------ network

        /// Replaceable in tests: (url, maxBytes) → bytes. Real implementation: HTTPS only, fixed hosts.
        public static Func<string, long, byte[]> Fetch = HttpFetch;

        static byte[] HttpFetch(string url, long max)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var u = new Uri(url);
            if (u.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException("Nur HTTPS.");
            for (int hop = 0; hop < 5; hop++)
            {
                if (!(u.Host == "api.github.com" || RedirectHostOk(u))) throw new InvalidOperationException("Unerwarteter Server: " + u.Host);
                var rq = (HttpWebRequest)WebRequest.Create(u);
                rq.AllowAutoRedirect = false; // every hop is checked above
                rq.UserAgent = "FernSperre-Updater";
                rq.Accept = u.Host == "api.github.com" ? "application/vnd.github+json" : "application/octet-stream";
                rq.Timeout = u.Host == "api.github.com" ? 12000 : 30000; // the phone waits 30 s for the answer
                rq.ReadWriteTimeout = 30000;
                HttpWebResponse rs;
                try { rs = (HttpWebResponse)rq.GetResponse(); }
                catch (WebException ex) when (ex.Response is HttpWebResponse)
                {
                    rs = (HttpWebResponse)ex.Response;
                }
                using (rs)
                {
                    int code = (int)rs.StatusCode;
                    if (code >= 300 && code < 400)
                    {
                        string loc = rs.Headers["Location"];
                        if (string.IsNullOrEmpty(loc)) throw new InvalidOperationException("Weiterleitung ohne Ziel.");
                        u = new Uri(u, loc);
                        if (u.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException("Nur HTTPS.");
                        continue;
                    }
                    if (code == 404) throw new InvalidOperationException("Auf GitHub gibt es noch kein passendes Release.");
                    if (code != 200) throw new InvalidOperationException("GitHub antwortet mit " + code + ".");
                    if (rs.ContentLength > max) throw new InvalidOperationException("Datei zu groß.");
                    using (var s = rs.GetResponseStream())
                    {
                        var ms = new MemoryStream();
                        var buf = new byte[65536];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (ms.Length + n > max) throw new InvalidOperationException("Datei zu groß.");
                            ms.Write(buf, 0, n);
                        }
                        return ms.ToArray();
                    }
                }
            }
            throw new InvalidOperationException("Zu viele Weiterleitungen.");
        }

        // ------------------------------------------------------------------ state for the phone

        static readonly object L = new object();
        static Release latest;
        static string latestErr;
        static long checkedAt;
        static string state = "idle", stateMsg; // idle | busy | done | failed
        static Thread worker;

        /// Tests only: the next check asks GitHub again.
        public static void ForgetCheck() { lock (L) checkedAt = 0; }

        public static Release Latest(bool force, out string err)
        {
            lock (L)
            {
                long now = K.NowMs();
                // at most once a minute even on request: GitHub allows 60 anonymous queries per hour
                if (checkedAt > 0 && now - checkedAt < (force ? 60000 : 30 * 60000)) { err = latestErr; return latest; }
            }
            Release r = null;
            string e;
            try
            {
                var raw = Fetch(LatestUrl, 1024 * 1024);
                r = Pick(Json.Read<GhRelease>(Encoding.UTF8.GetString(raw)), out e);
            }
            catch (Exception ex) { e = "Update-Prüfung fehlgeschlagen: " + ex.Message; }
            lock (L)
            {
                latest = r;
                latestErr = e;
                checkedAt = K.NowMs();
            }
            err = e;
            return r;
        }

        public static Dictionary<string, object> Info(bool force)
        {
            string err;
            var r = Latest(force, out err);
            string st, msg;
            lock (L) { st = state; msg = stateMsg; }
            var d = Json.Ok("current", CurrentName, "state", st, "stateMsg", msg);
            if (r == null) { d["err"] = err; d["available"] = false; return d; }
            d["latest"] = r.Tag;
            d["available"] = r.Version > Current;
            d["size"] = r.ExeSize;
            d["notes"] = r.Notes;
            return d;
        }

        public static string StateText()
        {
            lock (L) return state == "idle" ? null : state + ":" + stateMsg;
        }

        /// Starts the update in the background. Returns an error text or null.
        public static string Start(string who, string tag)
        {
            lock (L)
            {
                if (state == "busy") return "Ein Update läuft bereits.";
                if (latest == null || latest.Tag != tag) return "Bitte zuerst nach Updates suchen.";
                if (!(latest.Version > Current)) return "Das PC-Programm ist schon aktuell.";
                if (!File.Exists(K.InstallExe) || !K.SamePath(K.SelfExe, K.InstallExe)) return "Nur der installierte Dienst kann sich aktualisieren.";
                state = "busy";
                stateMsg = "Lade " + latest.Tag + " …";
                var rel = latest;
                worker = new Thread(() => Run(who, rel)) { IsBackground = true, Name = "SelfUpdate" };
                worker.Start();
            }
            return null;
        }

        static void SetState(string s, string m)
        {
            lock (L) { state = s; stateMsg = m; }
        }

        static void Run(string who, Release rel)
        {
            try
            {
                Log.W(who + ": PC-Update auf " + rel.Tag + " gestartet");
                string exe = Download(rel);
                SetState("busy", "Installiere " + rel.Tag + " … Der PC-Dienst startet gleich neu.");
                Log.W("PC-Update " + rel.Tag + ": geprüft, Installation startet");
                Launch(exe);
            }
            catch (Exception ex)
            {
                Log.W("PC-Update fehlgeschlagen: " + ex.Message);
                SetState("failed", ex.Message);
            }
        }

        /// At service start: report the outcome of the last update run, then forget it.
        public static void LoadResult()
        {
            try
            {
                string f = Path.Combine(Dir, "ergebnis.txt");
                if (!File.Exists(f)) return;
                var lines = File.ReadAllText(f).Split('\n');
                File.Delete(f);
                foreach (var old in Directory.GetFiles(Dir, "FernSperre-*.exe")) { try { File.Delete(old); } catch { } }
                if (lines[0] == "ok") SetState("done", "Aktualisiert auf " + CurrentName + ".");
                else if (lines[0] == "neustart") SetState("done", "Version " + (lines.Length > 1 ? lines[1] : "?") + " ist installiert und wird nach dem nächsten Neustart des PCs aktiv.");
                else SetState("failed", "Update fehlgeschlagen, die bisherige Version läuft weiter: " + (lines.Length > 1 ? lines[1] : "?"));
            }
            catch { }
        }

        public static string Dir { get { return Path.Combine(K.DataDir, "update"); } }

        /// Downloads and checks the release; returns the path of the verified exe.
        public static string Download(Release rel)
        {
            string sha = ParseSums(Encoding.UTF8.GetString(Fetch(rel.SumsUrl, 64 * 1024)));
            if (sha == null) throw new InvalidOperationException("SHA256SUMS.txt enthält keine eindeutige Prüfsumme für FernSperre.exe.");
            var data = Fetch(rel.ExeUrl, MaxExe);
            if (data.LongLength != rel.ExeSize) throw new InvalidOperationException("Dateigröße stimmt nicht – Update verworfen.");
            if (Crypto.Hex(Crypto.Sha256(data)) != sha) throw new InvalidOperationException("Prüfsumme stimmt nicht – Update verworfen.");

            Directory.CreateDirectory(Dir); // inside DataDir: only SYSTEM and administrators
            foreach (var old in Directory.GetFiles(Dir, "FernSperre-*.exe")) { try { File.Delete(old); } catch { } }
            string path = Path.Combine(Dir, "FernSperre-" + rel.Version + ".exe");
            File.WriteAllBytes(path, data);
            var fv = FileVersionInfo.GetVersionInfo(path);
            Version got;
            if (fv.ProductName != "FernSperre" || !Version.TryParse(fv.FileVersion ?? "", out got) || Norm(got) != rel.Version)
            {
                try { File.Delete(path); } catch { }
                throw new InvalidOperationException("Die Datei ist nicht FernSperre " + rel.Version + " – Update verworfen.");
            }
            return path;
        }

        static void Launch(string exe)
        {
            // runs on after this service stops (it stops the service itself)
            var psi = new ProcessStartInfo(exe, Switch) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Dir };
            Process.Start(psi);
        }
    }
}
