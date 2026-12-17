// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Net.Cctv;

/// <summary>16.14: elenco dei risultati TVCC (modello, filtri, ordinamento), ripiego dell'anteprima, verifica dello scaricamento libvlc.</summary>
static class Cctv1614
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL tvcc1614 " + what); } }
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL tvcc1614 {what}: atteso [{exp}] ottenuto [{act}]"); } }

    static CctvDevice Dev(string ip, string brand, string model, bool verified, string note = "", bool onvif = false, string codec = "H264", int w = 1920, int h = 1080, double fps = 25)
    {
        var d = new CctvDevice { Ip = ip, Vendor = brand, Model = model, Mac = "AA:BB:CC:00:00:" + ip.Split('.')[3].PadLeft(2, '0'), Notes = note };
        d.OpenPorts.Add(554);
        if (onvif) d.OnvifXAddr = "http://" + ip + "/onvif/device_service";
        if (verified || note.Length > 0)
        {
            var ch = new CctvChannel { Number = 1 };
            ch.Main = new CctvStream { Kind = "main", Url = "rtsp://" + ip + ":554/Streaming/Channels/101", Verified = verified, VerifyNote = verified ? "flusso disponibile" : note, Codec = codec, Width = w, Height = h, Fps = fps, Source = onvif ? "onvif" : "modello" };
            ch.Sub = new CctvStream { Kind = "sub", Url = "rtsp://" + ip + ":554/Streaming/Channels/102", Verified = verified, Codec = "H264", Width = 640, Height = 360 };
            d.Channels.Add(ch);
        }
        return d;
    }

    public static (int, int) Run()
    {
        ok = fail = 0;
        // ---- modello dell'elenco
        var a = Dev("192.0.2.10", "Hikvision", "DS-2CD2143", true, onvif: true);
        var b = Dev("192.0.2.9", "Dahua", "IPC-HDW", false, "servono utente e password");
        var c = Dev("192.0.2.100", "Hikvision", "DS-7608NI", false, "password errata: la telecamera ha rifiutato utente e password (ONVIF).");
        var e = Dev("192.0.2.50", "", "", false);
        var nvr = Dev("192.0.2.30", "Dahua", "NVR4216", true, codec: "H265", w: 3840, h: 2160, fps: 15); nvr.IsRecorder = true; nvr.Firmware = "V4.001";
        nvr.Channels.Add(new CctvChannel { Number = 2, Main = new CctvStream { Url = "rtsp://192.0.2.30:554/cam/realmonitor?channel=2&subtype=0", Verified = false, VerifyNote = "percorso non trovato" } });
        var rows = CctvResults.Rows(new[] { a, b, c, e, nvr });
        var ra = rows[0];
        True(ra.Usable && ra.StatusText == "utilizzabile" && ra.Icon == "\u25CF" && ra.Auth == "ok" && ra.Onvif == "sì" && ra.RtspPort == 554 && ra.Channels == 1 && ra.Codec == "H264" && ra.Resolution == "1920x1080" && ra.FpsText == "25" && ra.Protocol == "ONVIF + RTSP", "riga utilizzabile completa");
        True(rows[1].Auth == "servono credenziali" && rows[1].StatusText == "servono credenziali" && !rows[1].Usable, "servono credenziali: " + rows[1].Auth + "/" + rows[1].StatusText + "/" + b.Channels.Count + "/" + b.Channels[0].Main!.VerifyNote + "/" + b.Notes);
        True(rows[2].Auth == "password errata" && rows[2].Icon == "\u2716", "password errata");
        True(rows[3].Auth == "da verificare" && rows[3].StatusText == "porte video aperte, non confermato" && rows[3].Brand == "sconosciuto" && rows[3].Onvif == "no" && rows[3].Protocol == "RTSP", "trovato ma da verificare");
        True(rows[4].StatusText == "registratore utilizzabile" && rows[4].Channels == 2 && rows[4].Codec == "H265" && rows[4].Resolution == "3840x2160" && rows[4].Firmware == "V4.001", "registratore con canale parziale");
        Eq(13, ra.ReportCells().Count, "colonne del rapporto");

        // ---- filtri
        Eq(2, CctvResults.Filter(rows, "", "Hikvision").Count, "filtro per marca");
        Eq(5, CctvResults.Filter(rows, "", "Tutte le marche").Count, "tutte le marche");
        Eq(1, CctvResults.Filter(rows, "", "sconosciuto").Count, "marca non riconosciuta");
        Eq(1, CctvResults.Filter(rows, "hdw", "").Count, "ricerca per modello");
        Eq(1, CctvResults.Filter(rows, "192.0.2.100", "Hikvision").Count, "ricerca per IP con filtro marca");
        Eq(0, CctvResults.Filter(rows, "hdw", "Hikvision").Count, "ricerca e marca insieme");
        Eq(1, CctvResults.Filter(rows, "h265", "").Count, "ricerca per codec");
        var brands = CctvResults.Brands(rows);
        True(brands[0] == "Tutte le marche" && brands.Contains("Dahua") && brands.Contains("Hikvision") && brands.Last() == "sconosciuto", "elenco marche del filtro");

        // ---- ordinamento
        Eq("192.0.2.9,192.0.2.10,192.0.2.30,192.0.2.50,192.0.2.100", string.Join(",", CctvResults.Sort(rows, "Ip", false).Select(r => r.Ip)), "IP in ordine numerico");
        Eq("192.0.2.100", CctvResults.Sort(rows, "Ip", true)[0].Ip, "IP decrescente");
        var byBrand = CctvResults.Sort(rows, "Brand", false);
        True(byBrand[0].Brand == "Dahua" && byBrand.Last().Brand == "sconosciuto", "marca crescente, vuote in fondo");
        True(CctvResults.Sort(rows, "Brand", true).Last().Brand == "sconosciuto", "marca decrescente, vuote comunque in fondo");
        Eq("3840x2160", CctvResults.Sort(rows, "Resolution", true)[0].Resolution, "risoluzione per pixel");
        Eq("192.0.2.30", CctvResults.Sort(rows, "FpsText", false).First(r => r.Fps > 0).Ip, "fps crescente");
        Eq(2, CctvResults.Sort(rows, "Channels", true)[0].Channels, "canali decrescente");

        // ---- password mascherate
        var cred = new CctvCredentials("admin", "segreta");
        var masked = CctvResults.MaskedUrl(a.Channels[0].Main!.Url, cred);
        True(masked == "rtsp://admin:\u2022\u2022\u2022\u2022@192.0.2.10:554/Streaming/Channels/101" && !masked.Contains("segreta"), "URL con password mascherata");
        var lines = CctvResults.StreamLines(a, cred);
        True(lines.Count == 2 && lines[0].Contains("principale") && lines[1].Contains("secondario") && !string.Join("", lines).Contains("segreta"), "dettaglio dei flussi senza password");
        Eq("rtsp://192.0.2.10:554/x", CctvResults.MaskedUrl("rtsp://u:p@192.0.2.10:554/x", null), "credenziali nell'URL tolte");

        // ---- ripiego dell'anteprima
        Eq(PreviewMode.LibVlc, PreviewLogic.Choose(true), "libvlc pronto: video");
        Eq(PreviewMode.Snapshots, PreviewLogic.Choose(false), "libvlc assente: istantanee");
        Eq(1000, PreviewLogic.SnapshotIntervalMs, "istantanee ogni secondo");
        Eq(700, PreviewLogic.NextDelayMs(300), "attesa = 1 s meno il tempo di lettura");
        Eq(200, PreviewLogic.NextDelayMs(5000), "lettura lenta: pausa minima");
        var opts = PreviewLogic.MediaOptions(false);
        True(opts.Contains(":rtsp-tcp") && opts.Contains(":network-caching=300"), "TCP e cache 300 ms di base");
        True(!PreviewLogic.MediaOptions(true).Contains(":rtsp-tcp"), "opzione UDP");
        True(PreviewLogic.Pick(a.Channels[0], true) == a.Channels[0].Sub && PreviewLogic.Pick(a.Channels[0], false) == a.Channels[0].Main, "scelta principale/secondario");
        var onlyMain = new CctvChannel { Main = a.Channels[0].Main };
        True(PreviewLogic.Pick(onlyMain, true) == onlyMain.Main && PreviewLogic.Pick(null, false) == null, "secondario assente: usa il principale");

        // ---- scaricamento libvlc (simulato)
        byte[] Pack(bool withDll = true)
        {
            using var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                void Add(string n, string t) { var en = z.CreateEntry(n); using var w = new StreamWriter(en.Open()); w.Write(t); }
                if (withDll) { Add("build/x64/libvlc.dll", "x"); Add("build/x64/libvlccore.dll", "x"); }
                Add("build/x64/plugins/codec/libavcodec_plugin.dll", "x"); Add("build/x64/include/vlc/libvlc.h", "h"); Add("build/x64/libvlc.lib", "l");
                Add("build/x86/libvlc.dll", "x86"); Add("build/arm64/libvlc.dll", "arm");
            }
            return ms.ToArray();
        }
        var dir = Path.Combine(Path.GetTempPath(), "tvcc1614-" + Guid.NewGuid().ToString("N"));
        var lib = LibVlcRuntime.Dir(dir);
        try
        {
            var pkg = Pack(); var sha = LibVlcRuntime.Sha256Of(pkg);
            True(!LibVlcRuntime.IsInstalled(lib), "non installato all'inizio");
            var r1 = LibVlcRuntime.InstallAsync(lib, (u, p, ct) => throw new System.Net.Http.HttpRequestException("rete assente"), null, default, sha).GetAwaiter().GetResult();
            True(r1.outcome == LibVlcOutcome.DownloadFailed && !Directory.Exists(lib) && r1.message.Contains("istantanee"), "rete assente: niente installazione, ripiego istantanee");
            var r2 = LibVlcRuntime.InstallAsync(lib, (u, p, ct) => Task.FromResult(pkg), null, default, new string('0', 64)).GetAwaiter().GetResult();
            True(r2.outcome == LibVlcOutcome.HashMismatch && !LibVlcRuntime.IsInstalled(lib), "sha256 diverso: scartato");
            var bad = Pack(false);
            var r3 = LibVlcRuntime.InstallAsync(lib, (u, p, ct) => Task.FromResult(bad), null, default, LibVlcRuntime.Sha256Of(bad)).GetAwaiter().GetResult();
            True(r3.outcome == LibVlcOutcome.ExtractFailed && !LibVlcRuntime.IsInstalled(lib), "pacchetto senza libvlc.dll: non installato");
            string url = "";
            var r4 = LibVlcRuntime.InstallAsync(lib, (u, p, ct) => { url = u; return Task.FromResult(pkg); }, null, default, sha).GetAwaiter().GetResult();
            True(r4.outcome == LibVlcOutcome.Ready && LibVlcRuntime.IsInstalled(lib), "pacchetto verificato: installato in libvlc/");
            True(url == LibVlcRuntime.PackageUrl && url.StartsWith("https://api.nuget.org/") && url.Contains(LibVlcRuntime.Version), "scaricato dal pacchetto ufficiale NuGet");
            True(File.Exists(Path.Combine(lib, "plugins", "codec", "libavcodec_plugin.dll")) && !Directory.Exists(Path.Combine(lib, "include")) && !File.Exists(Path.Combine(lib, "libvlc.lib")) && !File.Exists(Path.Combine(lib, "..", "x86")), "solo win-x64, senza include e .lib");
            File.Delete(Path.Combine(lib, "libvlccore.dll"));
            True(!LibVlcRuntime.IsInstalled(lib), "installazione incompleta riconosciuta");
            Eq(LibVlcRuntime.PackageSha256, "3da3f37ee2b2b10e5c788d830a3b513658c36521ea1b0f966ed86eb69f41ef3c", "impronta fissata del pacchetto 3.0.24");
            Eq("libvlc", Path.GetFileName(lib), "cartella libvlc nella cartella dati");
            // VLC installato
            var vlcWanted = Path.Combine("PF", "VideoLAN", "VLC", "vlc.exe");
            Eq(vlcWanted, LibVlcRuntime.FindVlc(k => k == "ProgramFiles" ? "PF" : null, p => p == vlcWanted), "VLC trovato in Programmi");
            Eq("", LibVlcRuntime.FindVlc(k => @"C:\Program Files", p => false), "VLC non installato");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
        return (ok, fail);
    }
}

static class LibVlcTestExt { }
