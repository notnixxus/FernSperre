using System;
using System.Collections.Generic;
using System.Text;

namespace FernSperre
{
    // Self-update checks without network: GitHub answers come from a stub. Nothing is installed.
    static class UpdateTests
    {
        static int failed;

        static void Check(bool success, string name)
        {
            Console.WriteLine((success ? "OK   " : "FAIL ") + name);
            if (!success) failed++;
        }

        static bool Throws(Action a, string part)
        {
            try { a(); return false; }
            catch (Exception ex) { return part == null || ex.Message.Contains(part); }
        }

        const string Pre = "https://github.com/notnixxus/FernSperre/releases/download/";

        static SelfUpdate.GhRelease Rel(string tag, long size = 1000, string exeUrl = null, bool sums = true, bool pre = false)
        {
            var r = new SelfUpdate.GhRelease { tag_name = tag, prerelease = pre, body = "Neu: Selbst-Update", assets = new List<SelfUpdate.GhAsset>() };
            r.assets.Add(new SelfUpdate.GhAsset { name = "FernSperre.exe", size = size, browser_download_url = exeUrl ?? Pre + tag + "/FernSperre.exe" });
            if (sums) r.assets.Add(new SelfUpdate.GhAsset { name = "SHA256SUMS.txt", size = 200, browser_download_url = Pre + tag + "/SHA256SUMS.txt" });
            return r;
        }

        static Dictionary<string, object> Fresh() { SelfUpdate.ForgetCheck(); return SelfUpdate.Info(true); }

        public static int Main()
        {
            // tags and version
            Check(SelfUpdate.Current == new Version(1, 16, 0), "own version is 1.16.0");
            Check(SelfUpdate.ParseTag("v1.16.0") == new Version(1, 16, 0) && SelfUpdate.ParseTag("1.16") == new Version(1, 16, 0)
                  && SelfUpdate.ParseTag("v1.13.0-alpha") == new Version(1, 13, 0), "tags are read");
            Check(SelfUpdate.ParseTag("latest") == null && SelfUpdate.ParseTag("v1.2.3.4") == null && SelfUpdate.ParseTag(null) == null
                  && SelfUpdate.ParseTag("v1.2.3-../x") == null, "odd tags are refused");

            // checksum list
            string a = new string('a', 64), b = new string('b', 64);
            Check(SelfUpdate.ParseSums(b + "  FernSperre-Alpha-1.15.apk\n" + a.ToUpperInvariant() + "  FernSperre.exe\r\n") == a, "checksum for the exe is found");
            Check(SelfUpdate.ParseSums(a + " *FernSperre.exe") == a, "binary-mode line works");
            Check(SelfUpdate.ParseSums(a + "  FernSperre.exe\n" + b + "  FernSperre.exe") == null, "two different checksums are refused");
            Check(SelfUpdate.ParseSums(a + "  NichtFernSperre.exe") == null && SelfUpdate.ParseSums("") == null, "missing checksum is refused");

            // release selection
            string err;
            var p = SelfUpdate.Pick(Rel("v1.17.0"), out err);
            Check(p != null && p.Version == new Version(1, 17, 0) && p.ExeSize == 1000 && p.Notes.Contains("Selbst"), "good release is accepted");
            Check(SelfUpdate.Pick(Rel("v1.17.0", pre: true), out err) == null, "prerelease is refused");
            Check(SelfUpdate.Pick(Rel("v1.17.0", sums: false), out err) == null && err.Contains("SHA256SUMS"), "release without checksums is refused");
            Check(SelfUpdate.Pick(Rel("v1.17.0", exeUrl: "https://evil.example/FernSperre.exe"), out err) == null, "foreign download address is refused");
            Check(SelfUpdate.Pick(Rel("v1.17.0", exeUrl: Pre + "v1.16.0/FernSperre.exe"), out err) == null, "download from another release is refused");
            Check(SelfUpdate.Pick(Rel("v1.17.0", exeUrl: "https://github.com/notnixxus/FernSperre-Fork/releases/download/v1.17.0/FernSperre.exe"), out err) == null,
                  "download from another repository is refused");
            Check(SelfUpdate.Pick(Rel("v1.17.0", size: SelfUpdate.MaxExe + 1), out err) == null, "oversized file is refused");
            Check(SelfUpdate.Pick(Rel("nightly"), out err) == null, "release without version is refused");

            // redirects
            Check(SelfUpdate.RedirectHostOk(new Uri("https://objects.githubusercontent.com/x")) && SelfUpdate.RedirectHostOk(new Uri("https://release-assets.githubusercontent.com/x")),
                  "GitHub download hosts are allowed");
            Check(!SelfUpdate.RedirectHostOk(new Uri("http://objects.githubusercontent.com/x")) && !SelfUpdate.RedirectHostOk(new Uri("https://evil.example/x"))
                  && !SelfUpdate.RedirectHostOk(new Uri("https://github.com:8443/x")) && !SelfUpdate.RedirectHostOk(new Uri("https://github.com.evil.example/x")),
                  "other hosts, http and ports are refused");

            // offer to the phone, with a stubbed GitHub
            string apiAnswer = null;
            var urls = new List<string>();
            SelfUpdate.Fetch = (url, max) =>
            {
                urls.Add(url);
                if (url.Contains("api.github.com")) return Encoding.UTF8.GetBytes(apiAnswer);
                throw new InvalidOperationException("kein Netz im Test");
            };
            apiAnswer = Json.Write(Rel("v1.17.0"));
            var i = Fresh();
            Check(i.Bool("available") == true && i.Str("latest") == "v1.17.0" && i.Str("current") == "1.16.0", "newer release is offered");
            Check(urls.Count == 1 && urls[0] == "https://api.github.com/repos/notnixxus/FernSperre/releases/latest", "only the fixed repository is asked");
            SelfUpdate.Info(false);
            SelfUpdate.Info(true);
            Check(urls.Count == 1, "answer is cached, even a forced check at most once a minute");
            apiAnswer = Json.Write(Rel("v1.16.0"));
            Check(Fresh().Bool("available") == false, "same version is not offered");
            apiAnswer = Json.Write(Rel("v1.15.0"));
            Check(Fresh().Bool("available") == false, "older version is not offered (no downgrade)");
            Check(SelfUpdate.Start("test", "v1.15.0") == "Das PC-Programm ist schon aktuell.", "starting a downgrade is refused");
            apiAnswer = "{kaputt";
            i = Fresh();
            Check(i.Bool("available") == false && i.Str("err") != null, "broken answer gives an error, no offer");
            apiAnswer = Json.Write(Rel("v1.17.0"));
            Fresh();
            Check(SelfUpdate.Start("test", "v1.18.0") == "Bitte zuerst nach Updates suchen.", "starting a release that was not offered is refused");
            Check(SelfUpdate.Start("test", "v1.17.0") == "Nur der installierte Dienst kann sich aktualisieren.", "only the installed service updates itself");

            // download checks (fail before anything is written)
            var rel = SelfUpdate.Pick(Rel("v1.17.0", size: 3), out err);
            byte[] exe = { 1, 2, 3 };
            string good = Crypto.Hex(Crypto.Sha256(exe));
            SelfUpdate.Fetch = (url, max) => url.EndsWith("SHA256SUMS.txt") ? Encoding.UTF8.GetBytes(new string('0', 64) + "  FernSperre.exe\n") : exe;
            Check(Throws(() => SelfUpdate.Download(rel), "Prüfsumme"), "wrong checksum discards the update");
            SelfUpdate.Fetch = (url, max) => url.EndsWith("SHA256SUMS.txt") ? Encoding.UTF8.GetBytes(good + "  FernSperre.exe\n") : new byte[] { 1, 2 };
            Check(Throws(() => SelfUpdate.Download(rel), "Dateigröße"), "wrong size discards the update");
            SelfUpdate.Fetch = (url, max) => url.EndsWith("SHA256SUMS.txt") ? Encoding.UTF8.GetBytes("nichts") : exe;
            Check(Throws(() => SelfUpdate.Download(rel), "SHA256SUMS"), "missing checksum discards the update");

            // who may update
            var full = Json.Read<Device>(Json.Write(Json.Obj("Name", "A", "Id", "a")));
            var noUnlock = Json.Read<Device>(Json.Write(Json.Obj("Name", "B", "Id", "b", "Rights", new[] { "lock", "power", "control" })));
            var guest = Json.Read<Device>(Json.Write(Json.Obj("Name", "G", "Id", "g")));
            Store.S = new State { RemoteEnabled = true, Devices = new List<Device> { full, noUnlock, guest } };
            long now = K.NowMs();
            Access.Guest(guest, now, new[] { "lock", "power", "control" }, 1);
            Check(Access.Allowed(full, "pc-update-info", now) && Access.Allowed(full, "pc-update", now), "phone with unlock right may update");
            Check(Access.Allowed(noUnlock, "pc-update-info", now) && !Access.Allowed(noUnlock, "pc-update", now), "phone without unlock right may only look");
            Check(!Access.Allowed(guest, "pc-update-info", now) && !Access.Allowed(guest, "pc-update", now), "guest may do neither");
            Store.S.RemoteEnabled = false;
            Check(!Access.Allowed(full, "pc-update", now), "no update while remote access is off");

            Console.WriteLine(failed == 0 ? "ALLE OK" : failed + " FEHLER");
            return failed == 0 ? 0 : 1;
        }
    }
}
