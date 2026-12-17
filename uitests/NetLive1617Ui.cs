// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.UI;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net.Cctv;

/// <summary>16.17 · Cambio Wi-Fi/Ethernet con il programma aperto: TVCC e Scanner aggiornano l'elenco reti e la rete scelta (192.168.8.0/24 → 192.168.6.0/24).</summary>
static class NetLive1617Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL 1617reti " + what); } }
    static void Pump(int n = 4) { for (int i = 0; i < n; i++) Dispatcher.UIThread.RunJobs(); }
    static List<LocalNet> Net(string cidrNet, string ip) => new List<LocalNet>
    {
        new LocalNet { Adapter = "Tailscale", Kind = NetKind.Vpn, Ip = "100.101.1.2", Prefix = 32, Network = "100.101.1.2" },
        new LocalNet { Adapter = "Wi-Fi", Kind = NetKind.WiFi, Ip = ip, Prefix = 24, Network = cidrNet, HasGateway = true, Connected = true },
    };

    public static (int ok, int fail) Run(OuiDb oui)
    {
        var mw = new MainWindow(new AppData(), oui) { Width = 1366, Height = 768 }; mw.Show(); Pump();
        var tv = mw.Context.Modules.OfType<CctvModule>().First();
        var sc = mw.Context.Modules.OfType<DevicesModule>().First();
        mw.Show(tv.Id); Pump();
        var cur = Net("192.168.8.0", "192.168.8.133");
        tv.Networks.Read = () => cur; sc.Networks.Read = () => cur;
        tv.Networks.Reload(); sc.Networks.Reload(); Pump();
        mw.Show(sc.Id); Pump();
        True(tv.Range.Text == "192.168.8.0/24", "TVCC parte da 192.168.8.0/24 (" + tv.Range.Text + ")");
        True(sc.Networks.Nets.Any(n => n.Cidr == "192.168.8.0/24"), "scanner: selettore reti come in TVCC, con 192.168.8.0/24");

        // cambio rete: Wi-Fi passa a 192.168.6.0/24
        cur = Net("192.168.6.0", "192.168.6.50");
        tv.Live!.SimulateForTest(); sc.Live!.SimulateForTest();
        // il ritardo (debounce) evita aggiornamenti a raffica: subito dopo non è ancora cambiato oppure sì dopo l'attesa
        var end = DateTime.UtcNow.AddSeconds(4);
        while (DateTime.UtcNow < end && (tv.Range.Text != "192.168.6.0/24")) { Pump(); System.Threading.Thread.Sleep(50); }
        Pump();
        True(tv.Range.Text == "192.168.6.0/24", "TVCC: dopo il cambio rete passa a 192.168.6.0/24 (" + tv.Range.Text + ")");
        True(tv.Networks.Nets.Any(n => n.Cidr == "192.168.6.0/24" && n.Connected) && !tv.Networks.Nets.Any(n => n.Cidr == "192.168.8.0/24"), "TVCC: elenco aggiornato, nuova rete connessa");
        end = DateTime.UtcNow.AddSeconds(4);
        var sr = mw.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == null && false);
        while (DateTime.UtcNow < end && !sc.Networks.Nets.Any(n => n.Cidr == "192.168.6.0/24")) { Pump(); System.Threading.Thread.Sleep(50); }
        True(sc.Networks.Nets.Any(n => n.Cidr == "192.168.6.0/24" && n.Connected) && !sc.Networks.Nets.Any(n => n.Cidr == "192.168.8.0/24"), "scanner: elenco aggiornato, nuova rete connessa");
        var scanRange = sc.Networks.View.GetVisualDescendants().OfType<RadioButton>().Where(r => r.IsChecked == true).Select(r => r.Name).FirstOrDefault();
        True(sc.Networks.Selected >= 0 && sc.Networks.Nets[sc.Networks.Selected].Cidr == "192.168.6.0/24", "scanner: rete scelta = 192.168.6.0/24 (" + scanRange + ")");
        True(sc.Networks.Nets[Math.Max(0, sc.Networks.Selected)].Kind != NetKind.Vpn, "scanner: mai VPN al posto del Wi-Fi");

        // intervallo scritto a mano dall'utente: non viene sovrascritto
        tv.Networks.Manual.IsChecked = true; tv.Range.Text = "10.9.9.0/24"; Pump();
        cur = Net("192.168.7.0", "192.168.7.20");
        tv.Networks.RefreshLive(); Pump();
        True(tv.Range.Text == "10.9.9.0/24", "TVCC: intervallo manuale conservato (" + tv.Range.Text + ")");

        // riapertura della sezione: aggiornamento
        tv.Networks.Reload(); cur = Net("192.168.5.0", "192.168.5.9");
        mw.Show(sc.Id); Pump(); mw.Show(tv.Id); Pump();
        True(tv.Range.Text == "192.168.5.0/24", "TVCC: riaprendo la sezione la rete è aggiornata (" + tv.Range.Text + ")");
        sc.Networks.Reload(); cur = Net("192.168.4.0", "192.168.4.9");
        mw.Show(tv.Id); Pump(); mw.Show(sc.Id); Pump();
        True(sc.Networks.Selected >= 0 && sc.Networks.Nets[sc.Networks.Selected].Cidr == "192.168.4.0/24", "scanner: riaprendo la sezione la rete è aggiornata");

        // chiusura: eventi scollegati senza errori
        bool fine = true; try { tv.OnClosingAsync().Wait(); sc.OnClosingAsync().Wait(); tv.Live?.SimulateForTest(); } catch { fine = false; }
        True(fine && tv.Live == null && sc.Live == null, "chiusura: ascolto dei cambi di rete scollegato");
        mw.Close();
        return (ok, fail);
    }
}
