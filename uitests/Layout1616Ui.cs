// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

/// <summary>16.16 · avanzamento con contatore, «Interrompi» in TVCC, interfaccia mai bloccata, viste senza tagli (Scanner, SpeedTest, Qualità), schede attive in cima.</summary>
static class Layout1616Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL 1616ui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Pump(int n = 4) { for (int i = 0; i < n; i++) Dispatcher.UIThread.RunJobs(); }

    /// <summary>Fondo del controllo rispetto all'area visibile della pagina (ScrollViewer) e della finestra: deve stare dentro senza scorrere.</summary>
    static bool Inside(Window w, Control c, out string info)
    {
        var sv = c.FindAncestorOfType<ScrollViewer>();
        double bottomW = c.TranslatePoint(new Point(0, c.Bounds.Height), w)?.Y ?? double.MaxValue;
        double bottomSv = sv != null ? c.TranslatePoint(new Point(0, c.Bounds.Height), sv)?.Y ?? double.MaxValue : bottomW;
        double vh = sv?.Viewport.Height ?? w.Bounds.Height;
        info = $"{c.Name}: h {c.Bounds.Height:0} fondo {bottomSv:0}/{vh:0} (finestra {bottomW:0}/{w.Bounds.Height:0})";
        return c.IsEffectivelyVisible && c.Bounds.Height > 20 && bottomSv <= vh + 1 && bottomW <= w.Bounds.Height + 1;
    }

    static void Chk(Window w, Control? c, string n, string label)
    {
        if (c == null) { True(false, label + n + " assente"); return; }
        bool r = Inside(w, c, out var info); True(r, label + info);
    }

    public static (int ok, int fail) Run(OuiDb oui)
    {
        // ---- barra di avanzamento: percentuale, tempo che scorre, fase, contatore
        var oldNow = OperationBar.Now; var t0 = new DateTime(2026, 12, 17, 20, 0, 0, DateTimeKind.Utc); var now = t0; OperationBar.Now = () => now;
        try
        {
            var mw0 = new MainWindow(new AppData(), oui) { Width = 1280, Height = 720 }; mw0.Show(); Pump();
            var bar = new OperationBar(mw0.Context, "prova1616", "prova") { Cancel = () => { } };
            bar.Start("Scansione ARP (1/2)…"); bar.Count(0, "dispositivi trovati");
            now = t0.AddSeconds(14); bar.Report(42, "Verifica porte e servizi…"); bar.Count(7, "dispositivi trovati");
            True(bar.PercentText == "42%" && !bar.Indeterminate, "percentuale 42% (" + bar.PercentText + ")");
            True(bar.TimeText == "00:14", "tempo trascorso 00:14 (" + bar.TimeText + ")");
            True(bar.PhaseText.StartsWith("Verifica porte"), "fase corrente");
            True(bar.CountText == "7 dispositivi trovati", "contatore in tempo reale (" + bar.CountText + ")");
            True(bar.StopButton.IsVisible, "pulsante Interrompi visibile durante l'operazione");
            bar.Finish("12 dispositivi"); True(!bar.StopButton.IsVisible && bar.PercentText == "100%", "fine: 100% e pulsante nascosto");
            mw0.Close();
        }
        finally { OperationBar.Now = oldNow; }

        // ---- TVCC: ricerca con avanzamento, contatore, Interrompi immediato, interfaccia libera
        {
            var mw = new MainWindow(new AppData(), oui) { Width = 1366, Height = 768 }; mw.Show(); Pump();
            var m = mw.Context.Modules.OfType<CctvModule>().First(); mw.Show(m.Id); Pump();
            var release = new TaskCompletionSource<List<ISinapsiNetworking.Net.Cctv.CctvDevice>>();
            m.DiscoverOverride = ips => release.Task;
            m.Range.Text = "192.0.2.0/24";
            var search = m.SearchAsync(); Pump();
            True(m.Op.Running, "TVCC: ricerca in corso");
            True(m.Op.StopButton.IsVisible, "TVCC: «Interrompi (Esc)» visibile durante la ricerca");
            True(m.Op.CountText.Contains("dispositivi trovati"), "TVCC: contatore visibile (" + m.Op.CountText + ")");
            // l'interfaccia risponde mentre la ricerca è in corso
            bool ran = false; Dispatcher.UIThread.Post(() => ran = true); Pump(); True(ran, "TVCC: thread dell'interfaccia libero durante la ricerca");
            m.Op.RequestCancel(); Pump();
            release.TrySetResult(new List<ISinapsiNetworking.Net.Cctv.CctvDevice>()); 
            for (int i = 0; i < 50 && !search.IsCompleted; i++) { Pump(); Thread.Sleep(10); }
            True(search.IsCompleted && !m.Op.Running, "TVCC: ricerca interrotta");
            True(m.Op.PhaseText.Contains("interrotto"), "TVCC: esito «interrotto» (" + m.Op.PhaseText + ")");
            mw.Close();
        }

        // ---- viste senza tagli alle dimensioni comuni
        foreach (var (W, H) in new[] { (1280, 720), (1366, 768), (1600, 1000), (1920, 1080) })
        {
            var mw = new MainWindow(new AppData(), oui) { Width = W, Height = H }; mw.Show(); Pump();
            string s = $"{W}×{H}";
            // Scanner: elenco degli indirizzi con spazio vero
            var dm = mw.Context.Modules.OfType<DevicesModule>().First(); mw.Show(dm.Id); Pump(); mw.UpdateLayout(); Pump();
            var grid = Find<DataGrid>(mw, "scansione-elenco");
            True(grid != null && Inside(mw, grid, out var gi) && grid.Bounds.Height >= 180, s + " scanner: elenco indirizzi intero e alto almeno 180 (" + (grid == null ? "assente" : grid.Bounds.Height.ToString("0")) + ")");
            True(grid != null && grid.Bounds.Width >= W * 0.5, s + " scanner: elenco largo");
            // SpeedTest durante il test: impostazioni richiuse, tachimetro e grafici interi
            var sm = mw.Context.Modules.OfType<SpeedModule>().First(); mw.Show(sm.Id); Pump(); sm.ShowSettings(false); mw.UpdateLayout(); Pump(6);
            foreach (var n in new[] { "st-tachimetro", "st-grafico-ping", "st-grafico-jitter" })
            {
                var c = Find<ResponsiveChart>(mw, n);
                Chk(mw, c, n, s + " speedtest: ");
            }
            var gauge = Find<ResponsiveChart>(mw, "st-tachimetro");
            True(gauge != null && gauge.Bounds.Height >= 150, s + " speedtest: tachimetro leggibile (" + gauge?.Bounds.Height.ToString("0") + ")");
            sm.ShowSettings(true); Pump(); True(sm.SettingsVisible, s + " speedtest: impostazioni riapribili");
            // Qualità durante il test: punteggi e linea temporale interi subito sotto i comandi
            var qm = mw.Context.Modules.OfType<QualityModule>().First(); mw.Show(qm.Id); Pump(); qm.ShowSettings(false); mw.UpdateLayout(); Pump(6);
            foreach (var n in new[] { "qr-tessere", "qr-linea-temporale" })
            {
                var c = Find<Control>(mw, n);
                if (c is WrapPanel wp && wp.Children.Count == 0) { ok++; continue; } // tessere vuote prima del test: nulla da tagliare
                Chk(mw, c, n, s + " qualità: ");
            }
            var tl = Find<ResponsiveChart>(mw, "qr-linea-temporale");
            True(tl != null && tl.Bounds.Height >= 110, s + " qualità: grafico leggibile (" + tl?.Bounds.Height.ToString("0") + ")");
            mw.Close();
        }

        // ---- qualità con un test di esempio: punteggi + grafico interi
        {
            var mw = new MainWindow(new AppData(), oui) { Width = 1366, Height = 768 }; mw.Show(); Pump();
            var qm = mw.Context.Modules.OfType<QualityModule>().First(); mw.Show(qm.Id); Pump();
            qm.Show(NetQuality.Sample("tutte"), true); qm.ShowSettings(false); mw.UpdateLayout(); Pump(6);
            foreach (var n in new[] { "qr-tessere", "qr-linea-temporale" })
            {
                var c = Find<Control>(mw, n);
                Chk(mw, c, n, "1366×768 qualità con dati: ");
            }
            mw.Close();
        }

        // ---- selettore schede: attive e connesse in cima, VPN dopo, scollegate in fondo
        {
            uint Ip(string x) => Ipv4Subnet.FromIPAddress(System.Net.IPAddress.Parse(x));
            var sim = new List<NicCandidate>
            {
                new NicCandidate { Name = "Ethernet", Description = "Realtek PCIe GbE", Up = false },
                new NicCandidate { Name = "ZeroTier One [24a80055fa852b23]", Description = "ZeroTier Virtual Port", Up = true, Virtual = true, Ip = Ip("10.147.17.5"), Mask = 0xFFFFFF00, Gateway = Ip("10.147.17.1") },
                new NicCandidate { Name = "Tailscale", Description = "Tailscale Tunnel", Up = true, Virtual = true, Ip = Ip("100.101.1.2"), Mask = 0xFFC00000 },
                new NicCandidate { Name = "Wi-Fi", Description = "Intel Wi-Fi 6 AX201", Up = true, Wireless = true, Ip = Ip("192.168.8.120"), Mask = 0xFFFFFF00, Gateway = Ip("192.168.8.1"), BestRoute = true },
            };
            var old = NicPicker.Source; NicPicker.Source = () => sim;
            try
            {
                var mw = new MainWindow(new AppData(), oui) { Width = 1366, Height = 768 }; mw.Show(); Pump();
                var sm = mw.Context.Modules.OfType<SpeedModule>().First(); mw.Show(sm.Id); Pump();
                sm.Picker.Refresh(); Pump();
                var items = sm.Picker.Combo.ItemsSource!.Cast<object>().Select(x => x.ToString() ?? "").ToList();
                var names = sm.Picker.Combo.ItemsSource!.Cast<object>().Select(x => x.GetType().GetField("Nic")?.GetValue(x) as NicCandidate).Where(x => x != null).Select(x => x!.Name).ToList();
                True(names.Count == 4 && names[0] == "Wi-Fi" && names[^1] == "Ethernet", "selettore: Wi-Fi in cima, Ethernet scollegata in fondo (" + string.Join(" > ", names) + ")");
                True(sm.Picker.Combo.SelectedIndex == 0 && items[0].Contains("Wi-Fi"), "selettore: automatica = Wi-Fi");
                mw.Close();
            }
            finally { NicPicker.Source = old; }
        }
        return (ok, fail);
    }
}
