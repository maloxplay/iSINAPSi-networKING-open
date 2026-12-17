// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using ISinapsiNetworking.Core;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net.Cctv
{
    public enum LibVlcOutcome { Ready, Declined, DownloadFailed, HashMismatch, ExtractFailed, NotWindows }

    /// <summary>Runtime libvlc (VideoLAN, LGPL) per l'anteprima dal vivo: NON incluso nell'exe. Scaricato a richiesta dal pacchetto
    /// ufficiale VideoLAN.LibVLC.Windows su NuGet, verificato con sha256 e installato in &lt;cartella dati&gt;/libvlc/.
    /// Solo il codice gestito LibVLCSharp è nell'exe; le librerie native restano fuori e sostituibili.</summary>
    public static class LibVlcRuntime
    {
        public const string Version = "3.0.24";
        public const string PackageUrl = "https://api.nuget.org/v3-flatcontainer/videolan.libvlc.windows/3.0.24/videolan.libvlc.windows.3.0.24.nupkg";
        /// <summary>sha256 del pacchetto NuGet VideoLAN.LibVLC.Windows 3.0.24 (145.225.266 byte), calcolato il 17/12/2026.</summary>
        public const string PackageSha256 = "3da3f37ee2b2b10e5c788d830a3b513658c36521ea1b0f966ed86eb69f41ef3c";
        public const long PackageBytes = 145225266;
        public const string Marker = "isinapsi-libvlc.txt";

        public static string Dir(string dataDir) => Path.Combine(dataDir, "libvlc");

        /// <summary>Il runtime è installato e completo (libvlc.dll, libvlccore.dll, plugins, marcatore con la versione)?</summary>
        public static bool IsInstalled(string libDir)
        {
            try
            {
                return File.Exists(Path.Combine(libDir, "libvlc.dll")) && File.Exists(Path.Combine(libDir, "libvlccore.dll")) && Directory.Exists(Path.Combine(libDir, "plugins"))
                    && File.Exists(Path.Combine(libDir, Marker)) && File.ReadAllText(Path.Combine(libDir, Marker)).Contains(Version);
            }
            catch { return false; }
        }

        /// <summary>Scaricamento reale con avanzamento (il pacchetto pesa circa 145 MB).</summary>
        public static async Task<byte[]> HttpDownload(string url, IProgress<double>? progress, CancellationToken ct)
        {
            using var h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("iSINAPSi-networKING");
            using var r = await h.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            r.EnsureSuccessStatusCode();
            var total = r.Content.Headers.ContentLength ?? PackageBytes;
            using var s = await r.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream();
            var buf = new byte[1 << 16]; int n;
            while ((n = await s.ReadAsync(buf, 0, buf.Length, ct)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > 400_000_000) throw new InvalidOperationException("file troppo grande");
                progress?.Report(Math.Min(100, 100.0 * ms.Length / Math.Max(1, total)));
            }
            return ms.ToArray();
        }

        public static string Sha256Of(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

        public static bool Verify(byte[] package, string expectedSha256 = PackageSha256) =>
            Convert.ToHexString(SHA256.HashData(package)).Equals(expectedSha256, StringComparison.OrdinalIgnoreCase);

        /// <summary>Estrae solo build/x64/ (senza .lib e include) in una cartella temporanea e la sostituisce a libDir. false se manca libvlc.dll.</summary>
        public static bool Extract(byte[] package, string libDir, out string error)
        {
            error = "";
            var tmp = libDir + ".tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
                int n = 0;
                foreach (var e in zip.Entries)
                {
                    var name = e.FullName.Replace('\\', '/');
                    if (!name.StartsWith("build/x64/", StringComparison.Ordinal) || name.EndsWith("/")) continue;
                    var rel = name.Substring("build/x64/".Length);
                    if (rel.StartsWith("include/") || rel.StartsWith("sdk/") || rel.EndsWith(".lib")) continue;
                    if (rel.Split('/').Any(p => p == "..")) continue;
                    var dest = Path.Combine(tmp, rel.Replace('/', Path.DirectorySeparatorChar));
                    SafeIo.EnsureDir(Path.GetDirectoryName(dest)!);
                    e.ExtractToFile(dest, true); n++;
                }
                if (n == 0 || !File.Exists(Path.Combine(tmp, "libvlc.dll")) || !File.Exists(Path.Combine(tmp, "libvlccore.dll"))) { error = "nel pacchetto manca libvlc per win-x64"; TryDelete(tmp); return false; }
                SafeIo.WriteAllText(Path.Combine(tmp, Marker), "libvlc " + Version + " (VideoLAN.LibVLC.Windows, LGPL-2.1-or-later) installato il " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\nsha256 pacchetto " + PackageSha256 + "\n");
                if (Directory.Exists(libDir)) Directory.Delete(libDir, true);
                SafeIo.EnsureDir(Path.GetDirectoryName(libDir)!);
                Directory.Move(tmp, libDir);
                return true;
            }
            catch (Exception ex) { error = ex.Message; TryDelete(tmp); return false; }
        }

        static void TryDelete(string d) { try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { } }

        /// <summary>Scarica, verifica e installa. Il chiamante chiede prima il consenso (download di circa 145 MB).</summary>
        public static async Task<(LibVlcOutcome outcome, string message)> InstallAsync(string libDir, Func<string, IProgress<double>?, CancellationToken, Task<byte[]>> download, IProgress<double>? progress, CancellationToken ct, string expectedSha256 = PackageSha256)
        {
            byte[] pkg;
            try { pkg = await download(PackageUrl, progress, ct); }
            catch (OperationCanceledException) { return (LibVlcOutcome.DownloadFailed, "scaricamento annullato: l'anteprima userà le istantanee"); }
            catch (Exception ex) { return (LibVlcOutcome.DownloadFailed, "scaricamento non riuscito (" + ex.Message + "): l'anteprima userà le istantanee"); }
            if (!Verify(pkg, expectedSha256)) return (LibVlcOutcome.HashMismatch, "il file scaricato non corrisponde all'impronta sha256 attesa: scartato, l'anteprima userà le istantanee");
            var ok = await Task.Run(() => { var r = Extract(pkg, libDir, out var err); return (r, err); }, ct);
            return ok.r ? (LibVlcOutcome.Ready, "componente video installato nella cartella dati (libvlc)") : (LibVlcOutcome.ExtractFailed, "installazione non riuscita (" + ok.err + "): l'anteprima userà le istantanee");
        }

        /// <summary>Percorsi tipici di VLC installato su Windows.</summary>
        public static string FindVlc(Func<string, string?> env, Func<string, bool> exists)
        {
            foreach (var k in new[] { "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432" })
            {
                var pf = env(k); if (string.IsNullOrEmpty(pf)) continue;
                var p = Path.Combine(pf, "VideoLAN", "VLC", "vlc.exe");
                if (exists(p)) return p;
            }
            return "";
        }
    }

    public enum PreviewMode { LibVlc, Snapshots }

    /// <summary>Scelta del modo di anteprima e ritmo delle istantanee (logica provabile senza schermo).</summary>
    public static class PreviewLogic
    {
        public const int SnapshotIntervalMs = 1000;
        public const int NetworkCachingMs = 300;

        /// <summary>Video dal vivo solo se il runtime è pronto; altrimenti istantanee ogni secondo.</summary>
        public static PreviewMode Choose(bool libvlcReady) => libvlcReady ? PreviewMode.LibVlc : PreviewMode.Snapshots;

        /// <summary>Attesa prima della prossima istantanea: l'intervallo meno il tempo di lettura, mai sotto 200 ms.</summary>
        public static int NextDelayMs(long elapsedMs, int intervalMs = SnapshotIntervalMs) => (int)Math.Max(200, intervalMs - Math.Max(0, elapsedMs));

        /// <summary>Opzioni del flusso per LibVLC: RTSP su TCP di base, cache di rete bassa.</summary>
        public static string[] MediaOptions(bool udp, int cachingMs = NetworkCachingMs)
        {
            var l = new List<string> { ":network-caching=" + cachingMs, ":no-audio" };
            if (!udp) l.Add(":rtsp-tcp");
            return l.ToArray();
        }

        /// <summary>Flusso da mostrare: quello chiesto se esiste, altrimenti l'altro.</summary>
        public static CctvStream? Pick(CctvChannel? ch, bool sub)
        {
            if (ch == null) return null;
            if (sub) return ch.Sub ?? ch.Main;
            return ch.Main ?? ch.Sub;
        }
    }
}
