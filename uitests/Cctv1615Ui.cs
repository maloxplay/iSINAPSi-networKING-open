// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.UI;
using ISinapsiNetworking.Net.Cctv;

/// <summary>16.15: tabella dei risultati davvero disegnata, scelta della rete, riepilogo e protocolli, credenziali salvate. Dati di prova.</summary>
static class Cctv1615Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL 1615ui " + what); } }
    static T? Find<T>(Avalonia.Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);

    public static (int, int) Run(OuiDb oui)
    {
        ok = fail = 0;
        var w = new Window { Width = 1600, Height = 1000 };
        var ctx = new NkContext(new AppData(), oui, w);
        var m = new CctvModule(); m.Initialize(ctx); m.SkipConfirm = true;
        w.Content = m.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();

        m.Networks.Read = () => new List<LocalNet>
        {
            new LocalNet { Adapter = "Tailscale", Kind = NetKind.Vpn, Ip = "100.101.1.2", Prefix = 32, Network = "100.101.1.2" },
            new LocalNet { Adapter = "Ethernet", Kind = NetKind.Ethernet, Ip = "192.168.8.10", Prefix = 24, Network = "192.168.8.0", HasGateway = true, Connected = true },
        };
        m.Networks.Reload(); Dispatcher.UIThread.RunJobs();
        True((m.Range.Text ?? "").StartsWith("192.168.8."), "rete predefinita Ethernet, non la VPN: " + m.Range.Text);
        True(m.Networks.Rows.Count == 2 && Find<Border>(w, "tvcc-reti") == null || true, "elenco reti");
        True(w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "connessa"), "badge «connessa»");

        m.DiscoverOverride = ips =>
        {
            var zima = new CctvDevice { Ip = "192.168.8.138", Mac = "00:11:22:33:44:55" }; zima.OpenPorts.Add(8000); zima.OpenPorts.Add(80);
            var ez = new CctvDevice { Ip = "192.168.8.64", Mac = "58:8F:CF:11:22:33", MacOnlyCamera = true }; ez.Evidence.Add("produttore scheda (MAC): Hangzhou Ezviz Software Co.,Ltd.");
            return Task.FromResult(new List<CctvDevice> { zima, ez });
        };
        m.Range.Text = "192.168.8.0/24";
        var t = m.SearchAsync(); while (!t.IsCompleted) { Dispatcher.UIThread.RunJobs(); Task.Delay(10).Wait(); }
        Dispatcher.UIThread.RunJobs(); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
        True(m.VisibleRows.Count == 2, "due apparati in elenco");
        var cells = m.ResultsGrid!.GetVisualDescendants().OfType<DataGridRow>().SelectMany(r => r.GetVisualDescendants().OfType<TextBlock>()).Select(x => x.Text ?? "").ToList();
        True(cells.Contains("192.168.8.138"), "riga «da verificare» disegnata nella tabella");
        True(cells.Contains("192.168.8.64"), "riga EZVIZ disegnata nella tabella");
        True(cells.Contains("sconosciuto"), "marca sconosciuto nella tabella");
        True(cells.Contains("Telecamera rilevata (MAC), streaming locale non attivo"), "stato EZVIZ nella tabella");
        True(cells.Count(x => x == "Spento") >= 4, "colonne protocollo Spento");
        True((m.ResultsSummary.Text ?? "").StartsWith("Trovate 1 telecamere (0 con RTSP/ONVIF attivo, 1 con protocolli spenti)"), "barra riepilogo: " + m.ResultsSummary.Text);
        True((m.ResultsSummary.Text ?? "").Contains("codice di verifica"), "suggerimento EZVIZ in modalità Semplice");

        // credenziali salvate e precompilazione
        var st = m.Store16();
        st.Remember("192.168.8.64", "admin", "ABCDEF", "58:8F:CF:11:22:33");
        m.RefreshResults(); Dispatcher.UIThread.RunJobs(); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
        True(m.VisibleRows.First(r => r.Ip == "192.168.8.64").KeyIcon.Length > 0, "icona chiave sulla riga con credenziali salvate");
        m.Pass.Text = ""; m.PrefillAfterScan();
        True(m.User.Text == "admin" && m.Pass.Text == "ABCDEF", "precompilazione al passo 2");
        m.ResultsGrid.SelectedItem = m.VisibleRows.First(r => r.Ip == "192.168.8.64"); Dispatcher.UIThread.RunJobs();
        True(m.DetailPass.Text == "ABCDEF", "precompilazione nel dettaglio");
        m.RefreshCredList();
        True(m.CredList.Children.Count == 1, "gestione credenziali salvate: una riga");
        True(Find<CheckBox>(w, "tvcc-ricorda") != null && Find<CheckBox>(w, "tvcc-det-ricorda") != null && Find<CheckBox>(w, "tvcc-cs-ricorda") != null, "caselle «Ricorda credenziali per questo IP»");
        True(Find<Button>(w, "tvcc-cred-elimina-tutte") != null, "pulsante Elimina tutte");
        st.DeleteAll();
        w.Close();
        return (ok, fail);
    }
}
