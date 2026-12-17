// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.UI;
using ISinapsiNetworking.Net.Cctv;

/// <summary>16.14: elenco dei risultati e anteprima TVCC (dati di prova, mai presentati come misure).</summary>
static class Cctv1614Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL tvcc1614ui " + what); } }
    static void Run(Func<Task> f) { var t = f(); while (!t.IsCompleted) Dispatcher.UIThread.RunJobs(); t.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs(); }
    static T? Find<T>(Avalonia.Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    const string Sdp = "m=video 0 RTP/AVP 96\r\na=rtpmap:96 H264/90000\r\na=fmtp:96 sprop-parameter-sets=Z01AKOygPAET8uAiAAADAAIAAAMAZB4wYyw=,aO48gA==\r\na=framerate:25\r\n";

    public static (int, int) Run(OuiDb oui)
    {
        ok = fail = 0;
        var w = new Window { Width = 1600, Height = 1600 };
        var ctx = new NkContext(new AppData(), oui, w);
        var m = new CctvModule(); m.Initialize(ctx); m.SkipConfirm = true;
        w.Content = m.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        True(m.ResultsGrid != null && m.ResultsGrid.IsVisible && !m.Expert, "elenco dei risultati visibile in Semplice");
        True(m.ResultsGrid!.Columns.Count == 16, "16 colonne");
        m.Engine.Describe = (u, c, ct) => Task.FromResult(u.Contains("Channels/") || u.Contains("realmonitor") ? new RtspCheck { Ok = true, Kind = "ok", Sdp = Sdp, Video = SdpParser.Video(Sdp), Message = "flusso disponibile" } : new RtspCheck { Kind = "percorso", Status = 404, Message = "percorso non trovato su questo apparato" });
        m.Engine.OnvifFactory = (x, c) => new Onvif.Client(x, c) { PostOverride = (url, body, ct) => throw new IOException("ONVIF spento") };
        m.Engine.HttpGetBytes = (u, c, ct) => Task.FromResult<byte[]?>(null);
        m.DiscoverOverride = ips =>
        {
            var a = new CctvDevice { Ip = "192.0.2.10", VendorId = "hikvision", Vendor = "Hikvision", Model = "DS-2CD2", Mac = "AA:BB:CC:DD:EE:01", Firmware = "V5.7" };
            var b = new CctvDevice { Ip = "192.0.2.11", VendorId = "dahua", Vendor = "Dahua", Model = "IPC", Mac = "AA:BB:CC:DD:EE:02" };
            a.OpenPorts.Add(554); b.OpenPorts.Add(554);
            return Task.FromResult(new List<CctvDevice> { a, b });
        };
        m.Range.Text = "192.0.2.0/28";
        Run(m.SearchAsync);
        True(m.VisibleRows.Count == 2 && m.VisibleRows.All(r => r.StatusText == "porte video aperte, non confermato"), "dopo la ricerca: elenco con gli apparati da verificare");
        m.User.Text = "admin"; m.Pass.Text = "prova";
        Run(m.VerifyAsync);
        True(m.VisibleRows.Count == 2 && m.VisibleRows.All(r => r.Usable && r.Auth == "ok"), "dopo la verifica: utilizzabili");
        True(m.VisibleRows[0].Model == "DS-2CD2" && m.VisibleRows[0].Firmware == "V5.7" && m.VisibleRows[0].Mac == "AA:BB:CC:DD:EE:01" && m.VisibleRows[0].Resolution == "1920x1080", "caratteristiche nella riga");
        m.ResultsBrand.SelectedItem = "Dahua"; Dispatcher.UIThread.RunJobs();
        True(m.VisibleRows.Count == 1 && m.VisibleRows[0].Brand == "Dahua", "filtro per marca");
        m.ResultsBrand.SelectedItem = "Tutte le marche"; m.ResultsSearch.Text = "DS-2CD2"; Dispatcher.UIThread.RunJobs();
        True(m.VisibleRows.Count == 1 && m.VisibleRows[0].Ip == "192.0.2.10", "ricerca");
        m.ResultsSearch.Text = ""; Dispatcher.UIThread.RunJobs();
        m.SortColumn = "Ip"; m.SortDesc = true; m.RefreshResults();
        True(m.VisibleRows[0].Ip == "192.0.2.11", "ordinamento decrescente per IP");
        m.SortDesc = false; m.RefreshResults();
        m.ResultsGrid.SelectedItem = m.VisibleRows.First(r => r.Ip == "192.0.2.10"); Dispatcher.UIThread.RunJobs();
        True(m.SelectedRow?.Ip == "192.0.2.10" && m.DetailTitle.Text!.Contains("Hikvision") && m.DetailStreams.Text!.Contains("admin:\u2022\u2022\u2022\u2022@") && !m.DetailStreams.Text.Contains("prova") && m.DetailInfo.Text!.Contains("Protocollo: RTSP"), "dettaglio con URL e password mascherata");
        True(Find<Button>(w, "tvcc-dettaglio-anteprima") != null && Find<Button>(w, "tvcc-dettaglio-testa") != null && Find<Button>(w, "tvcc-dettaglio-aggiungi") != null && Find<Button>(w, "tvcc-dettaglio-generatore") != null, "pulsanti Anteprima, Testa, Aggiungi alla lista, Usa nel generatore");
        Run(m.TestSelectedAsync);
        True(m.SelectedRow?.Usable == true, "Testa riverifica l'apparato");
        Run(m.UseInGeneratorAsync);
        True(m.Generated.Count == 9 && m.Generated["tvcc-canali.csv"].Contains("192.0.2.10") && !m.Generated["tvcc-canali.csv"].Contains("192.0.2.11"), "Usa nel generatore: solo l'apparato scelto");
        m.UseAllInGenerator(); Run(m.GenerateAsync);
        True(m.Generated["tvcc-canali.csv"].Contains("192.0.2.11"), "generatore di nuovo con tutti");
        var rep = m.BuildReport();
        True(rep.Columns.Contains("Firmware") && rep.Columns.Contains("Accesso") && rep.Table.Count >= 2 && m.Devices.All(d => rep.Table.Any(t => t[1] == d.Ip)), "elenco nel rapporto: " + string.Join("|", rep.Table.Select(t => t[1])) + " dispositivi " + string.Join("|", m.Devices.Select(d => d.Ip)));

        // anteprima: libvlc assente e scaricamento rifiutato -> istantanee
        m.LibVlcReadyOverride = () => false;
        bool asked = false; m.ConfirmDownloadOverride = () => { asked = true; return Task.FromResult(false); };
        m.ResultsGrid.SelectedItem = m.VisibleRows.First(r => r.Ip == "192.0.2.10"); Dispatcher.UIThread.RunJobs();
        Run(m.OpenPreviewAsync);
        var pw = m.PreviewWindow;
        True(pw != null, "finestra di anteprima aperta");
        if (pw != null)
        {
            pw.SnapshotsOnly = false;
            True(pw.CanResize, "finestra ridimensionabile");
            var t = pw.PlayAsync(); while (!t.IsCompleted) Dispatcher.UIThread.RunJobs(); Dispatcher.UIThread.RunJobs();
            True(asked && pw.Mode == PreviewMode.Snapshots, "scaricamento rifiutato: anteprima con istantanee");
            True(pw.Overlay.Text!.Contains("H264") && pw.Overlay.Text.Contains("1920x1080") && pw.Overlay.Text.Contains("25 fps"), "overlay con codec, risoluzione e fps");
            True(!pw.VlcBtn.IsVisible, "«Apri in VLC» nascosto se VLC non c'è");
            pw.StreamSel.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
            True(pw.Current?.Kind == "sub", "scelta del flusso secondario");
            pw.Stop(); True(!pw.Playing && pw.Status.Text == "Fermo.", "Ferma");
            int n = 0; pw.SnapshotOverride = () => { n++; return Task.FromResult<(byte[]?, string)>((null, "istantanea non disponibile: prova")); };
            pw.Stop(); pw.Playing = true; Run(pw.PlayAsync);
            var until = DateTime.UtcNow.AddMilliseconds(1500); while (DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(20); }
            True(n >= 1 && pw.Status.Text!.Contains("istantanea non disponibile"), "istantanee richieste e messaggio se mancano");
            pw.Close(); Dispatcher.UIThread.RunJobs();
        }
        w.Close();
        return (ok, fail);
    }
}
