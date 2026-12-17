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
using ISinapsiNetworking.Net.Cctv;
using ISinapsiNetworking.UI;

/// <summary>16.13: sezione TVCC (Semplice guidata, Esperto con costruttore, registratori, database). Dati di prova, mai presentati come misure.</summary>
static class Cctv1613Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL tvccui " + what); } }
    static T? Find<T>(Avalonia.Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Run(Func<Task> f) { var t = f(); while (!t.IsCompleted) Dispatcher.UIThread.RunJobs(); t.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs(); }
    const string Sdp = "m=video 0 RTP/AVP 96\r\na=rtpmap:96 H264/90000\r\na=fmtp:96 sprop-parameter-sets=Z01AKOygPAET8uAiAAADAAIAAAMAZB4wYyw=,aO48gA==\r\na=framerate:25\r\n";

    public static (int, int) Run(OuiDb oui)
    {
        ok = fail = 0;
        var w = new Window { Width = 1500, Height = 1400 };
        var ctx = new NkContext(new AppData(), oui, w);
        var m = new CctvModule(); m.Initialize(ctx); m.SkipConfirm = true;
        w.Content = m.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        True(!m.Expert && !m.ExpertPanel.IsVisible, "parte in Semplice, controlli avanzati nascosti");
        True(Find<Button>(w, "tvcc-cerca") != null && Find<Button>(w, "tvcc-verifica") != null && Find<Button>(w, "tvcc-genera") != null && Find<TextBox>(w, "tvcc-password") != null, "quattro passi guidati");
        True(m.SearchBtn.MinWidth >= 300, "pulsanti grandi");
        m.Engine.Describe = (u, c, ct) => Task.FromResult(u.Contains("Channels/") || u.Contains("realmonitor") ? new RtspCheck { Ok = true, Kind = "ok", Sdp = Sdp, Video = SdpParser.Video(Sdp), Message = "flusso disponibile" } : new RtspCheck { Kind = "percorso", Status = 404, Message = "percorso non trovato su questo apparato" });
        m.Engine.OnvifFactory = (x, c) => new Onvif.Client(x, c) { PostOverride = (url, body, ct) => throw new IOException("ONVIF spento") };
        m.DiscoverOverride = ips => Task.FromResult(new List<CctvDevice> { Dev("192.0.2.10", "hikvision", "Hikvision"), Dev("192.0.2.11", "dahua", "Dahua") });
        m.Range.Text = "192.0.2.0/28";
        Run(m.SearchAsync);
        True(m.Devices.Count == 2 && m.DeviceList.Children.Count == 2, "ricerca: due apparati in elenco");
        m.User.Text = "admin"; m.Pass.Text = "prova";
        Run(m.VerifyAsync);
        True(m.Devices.All(d => d.Channels.Count == 1 && d.Channels[0].Main!.Verified == true), "verifica con ripiego sui modelli");
        True(m.SimpleLog.Text!.Contains("ONVIF non disponibile") && m.SimpleLog.Text.Contains("provo le alternative") == m.SimpleLog.Text.Contains("percorso non trovato"), "messaggi semplici");
        Run(m.GenerateAsync);
        True(m.Generated.Count == 9 && m.Preview.Text!.Contains("#EXTM3U") && !m.Generated.Values.Any(t => t.Contains("prova")), "file generati senza password");
        m.IncludeCreds.IsChecked = true; Run(m.GenerateAsync);
        True(m.Generated["go2rtc.yaml"].Contains("admin:prova@192.0.2.10"), "password nei file solo con la spunta");
        string? dir = null; Run(async () => dir = await m.ExportFilesAsync());
        True(dir != null && Directory.GetFiles(dir).Length == 9, "esportati 9 file");
        var rep = m.BuildReport(); True(rep.Table.Count == m.Devices.Count && rep.Details.Count(x => x.Contains(" · verifica ")) >= 4 && rep.Title.Contains("TVCC"), "rapporto TVCC");
        True(m.Op.Result?.Invoke() != null, "pulsanti CSV/HTML/PDF collegati al rapporto");

        // Esperto
        m.SetMode(true); Dispatcher.UIThread.RunJobs();
        True(m.ExpertPanel.IsVisible, "Esperto mostra i controlli avanzati");
        var b = m.Builder;
        b.Search.Text = "dahua"; Dispatcher.UIThread.RunJobs();
        True(b.Items.Count > 0 && b.Items.All(x => x.v.Name.ToLowerInvariant().Contains("dahua") || x.t.Models.ToLowerInvariant().Contains("dahua") || x.v.Aliases.Any(a => a.Contains("dahua"))), "ricerca nel costruttore");
        b.Ip.Text = "192.0.2.20"; b.Channel.Value = 3; b.StreamKind.SelectedIndex = 1; b.User.Text = "admin"; b.Pass.Text = "segreta"; Dispatcher.UIThread.RunJobs();
        True(b.Url.Text!.Contains("rtsp://admin:\u2022\u2022\u2022\u2022@192.0.2.20:554/cam/realmonitor?channel=3&subtype=1") && !b.Url.Text.Contains("segreta"), "URL composto dal vivo, password nascosta a schermo: " + b.Url.Text);
        True(b.FullUrl().Contains("admin:segreta@"), "Copia usa l'URL completo");
        Run(b.TestAsync); True(b.Result.Text!.StartsWith("\u2714"), "Testa con DESCRIBE");
        b.Add(); True(m.Devices.Any(d => d.Ip == "192.0.2.20" && d.Channels.Any(c => c.Number == 3)), "Aggiungi alla lista");
        // registratore
        m.RecIp.Text = "192.0.2.30"; m.RecRule.SelectedIndex = m.Store.Effective.Recorders.FindIndex(r => r.Id == "hikvision-nvr"); m.RecFrom.Value = 1; m.RecTo.Value = 4;
        Run(m.RecorderAsync);
        var nvr = m.Devices.First(d => d.Ip == "192.0.2.30");
        True(nvr.IsRecorder && nvr.Channels.Count == 4 && nvr.Channels[3].Main!.Url.EndsWith("/Streaming/Channels/401") && nvr.Channels.All(c => c.Main!.Verified == true), "NVR: 4 canali generati e verificati");
        // database: filtro per marca e aggiornamento fallito
        m.DbVendor.SelectedIndex = 1 + m.Store.Effective.Vendors.FindIndex(v => v.Id == "reolink"); Dispatcher.UIThread.RunJobs();
        var items = (m.DbResults.ItemsSource as IEnumerable<string>)?.ToList() ?? new List<string>();
        True(items.Count > 0 && items.All(i => i.StartsWith("Reolink")), "filtro per marca");
        m.DbSearch.Text = "Preview_"; Dispatcher.UIThread.RunJobs();
        True(((m.DbResults.ItemsSource as IEnumerable<string>)?.Count() ?? 0) >= 1, "ricerca nel database");
        True(m.DbInfo.Text!.Contains(m.Store.Official.DbVersion) && m.DbInfo.Text.Contains(m.Store.Official.Date), "versione e data del database");
        var before = m.Store.Official.DbVersion;
        m.HttpGetOverride = (u, ct) => throw new System.Net.Http.HttpRequestException("rete assente");
        Run(m.UpdateDbAsync);
        True(m.Store.Official.DbVersion == before && m.DbInfo.Text!.Contains("invariato"), "aggiornamento senza rete: database invariato");
        // sessione XML
        string? xml = null; Run(async () => xml = await m.SaveXmlAsync());
        var n = m.Devices.Count; m.LoadXml(File.ReadAllText(xml!));
        True(m.Devices.Count == n && !File.ReadAllText(xml!).Contains("segreta") && !File.ReadAllText(xml!).Contains("prova@"), "sessione XML salvata e riaperta senza password");
        w.Close();
        return (ok, fail);
    }

    static CctvDevice Dev(string ip, string vid, string v) { var d = new CctvDevice { Ip = ip, VendorId = vid, Vendor = v }; d.OpenPorts.Add(554); d.OpenPorts.Add(80); return d; }
}
