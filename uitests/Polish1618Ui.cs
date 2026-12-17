// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net.Cctv;
using ISinapsiNetworking.UI;

/// <summary>16.18 · SpeedTest senza tagli in alto/basso durante l'esecuzione (anche con log in crescita) e avviso Client/AP Isolation nello Scanner Wi-Fi.</summary>
static class Polish1618Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL 1618ui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Pump(int n = 6) { for (int i = 0; i < n; i++) Dispatcher.UIThread.RunJobs(); }

    public static (int ok, int fail) Run(OuiDb oui)
    {
        foreach (var (W, H) in new[] { (1280, 720), (1366, 768), (1920, 1080) })
        {
            string s = $"{W}×{H}";
            var mw = new MainWindow(new AppData(), oui) { Width = W, Height = H }; mw.Show(); Pump();
            var sm = mw.Context.Modules.OfType<SpeedModule>().First(); mw.Show(sm.Id); Pump();
            // simula l'utente che aveva scorso in basso prima di avviare il test
            sm.InternetScroll.Offset = new Vector(0, 260); Pump();
            sm.ShowSettings(false);
            for (int i = 0; i < 15; i++) sm.NetLogForTest($"Riga log prova {i}: download flussi attivi");
            mw.UpdateLayout(); Pump(8);
            True(sm.InternetScroll.Offset.Y <= 1, s + $" speedtest: scroll resta in cima ({sm.InternetScroll.Offset.Y:0})");
            double vh = sm.InternetScroll.Viewport.Height;
            foreach (var n in new[] { "st-tachimetro", "st-grafico-ping", "st-grafico-jitter" })
            {
                var c = Find<ResponsiveChart>(mw, n);
                if (c == null) { True(false, s + " speedtest: " + n + " assente"); continue; }
                double top = c.TranslatePoint(new Point(0, 0), sm.InternetScroll)?.Y ?? -999;
                double bot = c.TranslatePoint(new Point(0, c.Bounds.Height), sm.InternetScroll)?.Y ?? 9999;
                True(top >= -1 && bot <= vh + 1 && c.Bounds.Height >= 110, s + $" speedtest {n}: top {top:0}, bot {bot:0}/{vh:0}, h {c.Bounds.Height:0}");
            }
            mw.Close();
        }

        // ---- Scanner: avviso Client / AP Isolation su Wi-Fi con <= 2 host (solo PC e/o gateway)
        {
            var wifi = new List<LocalNet> { new LocalNet { Adapter = "Wi-Fi", Kind = NetKind.WiFi, Ip = "192.168.6.50", Gateway = "192.168.6.1", Network = "192.168.6.0", Prefix = 24, HasGateway = true, Connected = true } };
            var eth = new List<LocalNet> { new LocalNet { Adapter = "Ethernet", Kind = NetKind.Ethernet, Ip = "192.168.6.50", Gateway = "192.168.6.1", Network = "192.168.6.0", Prefix = 24, HasGateway = true, Connected = true } };
            HostResult H(string ip) => new HostResult { Ip = Ipv4Subnet.FromIPAddress(System.Net.IPAddress.Parse(ip)) };
            True(DevicesModule.ShouldShowWifiIsolationHint(new[] { H("192.168.6.1"), H("192.168.6.50") }, wifi, 0, "192.168.6.0/24"), "isolation: Wi-Fi con router + PC -> avviso");
            True(DevicesModule.ShouldShowWifiIsolationHint(new[] { H("192.168.6.50") }, wifi, 0, "192.168.6.0/24"), "isolation: Wi-Fi con solo PC -> avviso");
            True(!DevicesModule.ShouldShowWifiIsolationHint(new[] { H("192.168.6.1"), H("192.168.6.50"), H("192.168.6.99") }, wifi, 0, "192.168.6.0/24"), "isolation: 3 host -> nessun avviso");
            True(!DevicesModule.ShouldShowWifiIsolationHint(new[] { H("192.168.6.1"), H("192.168.6.77") }, wifi, 0, "192.168.6.0/24"), "isolation: altro dispositivo -> nessun avviso");
            True(!DevicesModule.ShouldShowWifiIsolationHint(new[] { H("192.168.6.1"), H("192.168.6.50") }, eth, 0, "192.168.6.0/24"), "isolation: Ethernet -> nessun avviso");

            var mw = new MainWindow(new AppData(), oui) { Width = 1366, Height = 768 }; mw.Show(); Pump();
            var dm = mw.Context.Modules.OfType<DevicesModule>().First(); mw.Show(dm.Id); Pump();
            dm.Networks.Read = () => wifi; dm.Networks.Reload(); Pump();
            dm.ShowSample(new[] { H("192.168.6.1"), H("192.168.6.50") }, "192.168.6.0/24", "2 dispositivi");
            dm.UpdateIsolationHint(false); Pump();
            True(dm.IsolationHint.IsVisible, "isolation UI: banner visibile su Wi-Fi con solo router e PC");
            dm.UpdateIsolationHint(true); Pump();
            True(!dm.IsolationHint.IsVisible, "isolation UI: banner nascosto se scansione interrotta");
            mw.Close();
        }
        // ---- Tooltip chiari sui pulsanti principali (TVCC, Scanner, SpeedTest, Qualità, Esportazioni)
        {
            var mw = new MainWindow(new AppData(), oui) { Width = 1366, Height = 768 }; mw.Show(); Pump();
            void HasTip(Control? c, string label) { var tip = c != null ? ToolTip.GetTip(c) as string : null; True(!string.IsNullOrWhiteSpace(tip), "tooltip " + label); }
            var tv = mw.Context.Modules.OfType<CctvModule>().First(); mw.Show(tv.Id); Pump();
            foreach (var n in new[] { "tvcc-cerca", "tvcc-verifica", "tvcc-genera", "tvcc-reti-aggiorna", "tvcc-dettaglio-anteprima", "tvcc-csv", "tvcc-html", "tvcc-pdf" })
                HasTip(Find<Button>(mw, n), n);
            var dm = mw.Context.Modules.OfType<DevicesModule>().First(); mw.Show(dm.Id); Pump();
            foreach (var txt in new[] { "▶ Scansiona", "■ Ferma", "✦ Lampo", "⚡ Rapida", "🔍 Approfondita" })
                HasTip(mw.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string) == txt), "scanner " + txt);
            HasTip(dm.Listen, "scanner Resta in ascolto");
            var sm = mw.Context.Modules.OfType<SpeedModule>().First(); mw.Show(sm.Id); Pump();
            foreach (var n in new[] { "st-avvia", "st-ferma", "st-impostazioni-mostra", "st-carica-server", "speedtest-internet-csv" })
                HasTip(Find<Button>(mw, n), n);
            var qm = mw.Context.Modules.OfType<QualityModule>().First(); mw.Show(qm.Id); Pump();
            foreach (var n in new[] { "qr-avvia", "qr-ferma", "qr-esempio", "qr-impostazioni-mostra" })
                HasTip(Find<Button>(mw, n), n);
            mw.Close();
        }
        return (ok, fail);
    }
}
