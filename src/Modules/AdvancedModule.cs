// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// alpha14.2: «Diagnostica avanzata»: tester Starlink locale (solo diagnostica ufficiale), MTU/MSS del percorso, traceroute
    /// visuale stile MTR, lettore SNMP (v1/v2c, community chiesta e mai salvata), analisi VoIP SIP/RTP (file .pcap/.pcapng o
    /// cattura pktmon), console interna. Ogni scheda ha la barra con percentuale e tempo ed esporta CSV/HTML/PDF con timbro.
    /// </summary>
    internal sealed partial class AdvancedModule : INkModule, IClosingModule
    {
        public string Id => "avanzata";
        public string Title => "Diagnostica avanzata";
        public int Order => 13;
        private NkContext _ctx = null!;
        internal TabControl Tabs = null!;
        private CancellationTokenSource? _cts;
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public void Initialize(NkContext ctx) { _ctx = ctx; }
        public Task OnClosingAsync() { _cts?.Cancel(); _conCts?.Cancel(); _morseCts?.Cancel(); return Task.CompletedTask; }
        private static void Post(Action a) { if (Dispatcher.UIThread.CheckAccess()) a(); else Dispatcher.UIThread.Post(a); }

        public Control CreateView()
        {
            Tabs = new TabControl { Name = "avanzata-schede", Margin = new Thickness(12) };
            Tabs.ItemsSource = new[]
            {
                Tab("Starlink (locale)", "starlink", StarlinkTab()), Tab("MTU / MSS", "mtu", MtuTab()), Tab("Traceroute visuale", "mtr", MtrTab()),
                Tab("SNMP", "snmp", SnmpTab()), Tab("VoIP SIP/RTP", "voip", VoipTab()), Tab("Console", "console", ConsoleTab()),
            };
            return Tabs;
        }
        private static TabItem Tab(string header, string id, Control c) => new TabItem { Header = header, Name = "avanzata-tab-" + id, Content = new ScrollViewer { Name = "avanzata-scorri-" + id, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = c } };
        private static TextBox Out(string name, double h = 220, bool wrap = true) { var t = Ui.Output(); t.Name = name; t.Height = h; t.MinHeight = 120; t.IsTabStop = false; t.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap; return t; }
        private static TextBlock Note(string s, bool warn = false) => new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = warn ? Ui.Warn : Ui.TextDim, FontSize = Ui.Fs(12), Margin = new Thickness(0, 0, 0, 6) };
        private static SimpleReport Rep(string title, string sub, IEnumerable<string>? cols = null, IEnumerable<IEnumerable<string>>? rows = null, IEnumerable<(string, string)>? kv = null, IEnumerable<string>? details = null, IEnumerable<string>? notes = null)
        {
            var r = new SimpleReport { Title = title, Subtitle = sub };
            if (cols != null) r.Columns.AddRange(cols); if (rows != null) foreach (var row in rows) r.Table.Add(row.ToList());
            if (kv != null) r.Rows.AddRange(kv); if (details != null) r.Details.AddRange(details); if (notes != null) r.Notes = string.Join(" ", notes);
            return r;
        }
        private static string Pad(IEnumerable<string> cells, int[] w) => string.Join("  ", cells.Select((c, i) => i < w.Length ? (c.Length > w[i] ? c[..Math.Max(1, w[i] - 1)] + "…" : c.PadRight(w[i])) : c));

        // ============================================================== 1. Starlink (locale)
        internal TextBox SlOut = null!; internal Starlink.Result? SlRes; internal OperationBar SlOp = null!;
        private Control StarlinkTab()
        {
            SlOut = Out("starlink-risultato", 300);
            SlOp = new OperationBar(_ctx, "starlink", "diagnostica Starlink") { Result = () => SlRes == null ? null : Rep("Starlink · diagnostica locale", $"{SlRes.Host}:{SlRes.Port} · {SlRes.At:dd/MM/yyyy HH:mm:ss}", kv: Starlink.Rows(SlRes),
                notes: new[] { "Fonte: API locale gRPC del dispositivo, solo la richiesta di diagnostica (get_diagnostics). Nessun dato è stimato o inventato: ciò che il dispositivo non riporta è indicato «non riportato».", "La gestione remota degli impianti non fa parte di networKING." }) }; SlOp.Cancel = () => _cts?.Cancel(); // alpha14.2: Interrompi/Esc
            async Task Run(string host, int port)
            {
                _cts?.Cancel(); var cts = _cts = new CancellationTokenSource(); SlOp.ClearExport(); SlOp.Start($"Interrogazione di {host}:{port}");
                try
                {
                    SlOp.Report(20, "connessione TCP");
                    var r = await Task.Run(() => Starlink.QueryAsync(host, port, 5000, cts.Token));
                    SlRes = r; ShowSl(); SlOp.Finish(r.Outcome switch { Starlink.Outcome.Ok => "diagnostica letta", Starlink.Outcome.Unimplemented => "firmware senza diagnostica (UNIMPLEMENTED)", Starlink.Outcome.Unreachable => "non raggiungibile", _ => "nessun dato" }, r.Outcome == Starlink.Outcome.Ok);
                    FileLog.Write($"Starlink {host}:{port}: {r.Outcome}");
                }
                catch (OperationCanceledException) { SlOp.Finish("interrotto", true, interrupted: true); }
                catch (Exception ex) { SlOut.Text = "Errore: " + ex.Message; SlOp.Finish("non riuscito", false); }
            }
            var dish = Ui.Btn("Parabola (192.168.100.1:9200)", () => _ = Run(Starlink.DishHost, Starlink.DishPort), true); dish.Name = "starlink-parabola";
            var router = Ui.Btn("Router (192.168.1.1:9000)", () => _ = Run(Starlink.RouterHost, Starlink.RouterPort)); router.Name = "starlink-router";
            return new StackPanel { Children = {
                Note("Tester LOCALE: legge solo la diagnostica ufficiale del dispositivo collegato a questa rete (versioni hardware/software, autotest, allarmi compresa l'ostruzione, disattivazione, allineamento, posizione di riposo, limitazione dati, GPS solo se abilitato). " +
                     "Firmware minimi: parabola successiva a 2023.51.0, router successivo a 2023.55; con firmware precedenti il dispositivo risponde UNIMPLEMENTED."),
                Note("Non vengono mostrati latenza, uptime, velocità né percentuale di ostruzione: l'API di diagnostica non li fornisce e networKING non li stima. Nessun comando viene inviato (nessun riavvio, nessuna modifica)."),
                Ui.Row(dish, router), SlOp, SlOut } };
        }
        internal void ShowSl() { if (SlRes != null) SlOut.Text = string.Join("\n", Starlink.Rows(SlRes).Select(r => $"{r.Item1,-34} {r.Item2}")); }

        // ============================================================== 2. MTU / MSS
        internal TextBox MtuTarget = null!, MtuOut = null!; internal NumericUpDown MtuMax = null!; internal MtuProbe.Result? MtuRes; internal OperationBar MtuOp = null!;
        private Control MtuTab()
        {
            MtuTarget = Ui.Input("1.1.1.1", 240, "IP o nome (gateway, 1.1.1.1, server VPN)"); MtuTarget.Name = "mtu-destinazione";
            MtuMax = new NumericUpDown { Name = "mtu-massimo", Minimum = 576, Maximum = 9000, Value = 1500, Increment = 10, Width = 130, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            MtuOut = Out("mtu-risultato", 260);
            MtuOp = new OperationBar(_ctx, "mtu", "MTU/MSS") { Result = () => MtuRes == null ? null : Rep("MTU e MSS del percorso", MtuRes.Target,
                new[] { "Prova", "MTU byte", "Dati ICMP byte", "Esito", "Tentativi", "ms" }, MtuRes.Steps.Select((s, i) => new[] { (i + 1).ToString(), s.Mtu.ToString(), s.Payload.ToString(), MtuProbe.Text(s.Reply), s.Tries.ToString(), s.Ms >= 0 ? s.Ms.ToString("0", It) : "—" }),
                new[] { ("Destinazione", MtuRes.Target), ("MTU del percorso", MtuRes.Mtu > 0 ? MtuRes.Mtu + " byte" : "—"), ("MSS TCP IPv4", MtuRes.Mss4 > 0 ? MtuRes.Mss4 + " byte" : "—"), ("MSS TCP IPv6", MtuRes.Mss6 > 0 ? MtuRes.Mss6 + " byte" : "—"), ("Black hole PMTUD", MtuRes.BlackHole ? "sì" : "no"), ("Interpretazione", MtuProbe.Explain(MtuRes)) },
                notes: new[] { "Metodo: ping ICMP con «non frammentare» (DF) e ricerca binaria della dimensione massima che passa; MTU = dati + 28 byte (intestazioni IPv4 + ICMP); MSS = MTU − 40 (IPv4) / − 60 (IPv6)." }) }; MtuOp.Cancel = () => _cts?.Cancel(); MtuOp.ShowStopButton = false;
            Button start = null!, stop = null!;
            start = Ui.Btn("Trova MTU", async () =>
            {
                var host = (MtuTarget.Text ?? "").Trim(); if (host.Length == 0) return;
                _cts?.Cancel(); var cts = _cts = new CancellationTokenSource(); start.IsEnabled = false; stop.IsEnabled = true; MtuOp.ClearExport(); MtuOp.Start("Risoluzione di " + host);
                try
                {
                    var ip = await Resolve(host, cts.Token);
                    var mtuMax = (int)(MtuMax.Value ?? 1500); // letto sul thread dell'interfaccia
                    MtuRes = await Task.Run(() => MtuProbe.SearchAsync(host, mtuMax, MtuProbe.PingProbe(ip), 2, (d, t, s) => Post(() => { MtuOp.Report(100.0 * d / Math.Max(1, t), s); MtuOut.Text += s + "\n"; }), cts.Token));
                    ShowMtu(); MtuOp.Finish(MtuRes.Mtu > 0 ? $"MTU {MtuRes.Mtu} · MSS {MtuRes.Mss4}" : "prova non possibile", MtuRes.Reachable, cts.IsCancellationRequested);
                }
                catch (Exception ex) { MtuOut.Text = "Errore: " + ex.Message; MtuOp.Finish("non riuscito", false); }
                finally { start.IsEnabled = true; stop.IsEnabled = false; }
            }, true); start.Name = "mtu-avvia";
            stop = Ui.Btn("Ferma", () => _cts?.Cancel()); stop.IsEnabled = false; stop.Name = "mtu-ferma";
            return new StackPanel { Children = {
                Note("MTU massima sul percorso verso la destinazione e MSS TCP consigliato per il «clamping» su router/firewall/VPN. Riconosce i casi tipici (PPPoE 1492, WireGuard 1420/1440, IPsec/OpenVPN) e il «black hole» PMTUD (ICMP bloccato)."),
                Ui.Row(Ui.Label("Destinazione"), MtuTarget, Ui.Label("MTU massima da provare"), MtuMax), Ui.Row(start, stop), MtuOp, MtuOut } };
        }
        internal void ShowMtu() { if (MtuRes != null) MtuOut.Text = string.Join("\n", MtuRes.Steps.Select(s => $"{s.Mtu,5} byte  {MtuProbe.Text(s.Reply)}")) + "\n\n" + MtuProbe.Explain(MtuRes); }
        private static async Task<IPAddress> Resolve(string host, CancellationToken ct)
        {
            if (IPAddress.TryParse(host, out var ip)) return ip;
            var a = (await Dns.GetHostAddressesAsync(host, ct)).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork);
            return a ?? throw new InvalidOperationException("nome non risolto: " + host);
        }

        // ============================================================== 3. traceroute visuale
        internal TextBlock MtrVerdict = null!; internal TextBox MtrTarget = null!, MtrOut = null!; internal NumericUpDown MtrRounds = null!; internal MtrTrace? MtrRes; internal ResponsiveChart MtrChart = null!; internal OperationBar MtrOp = null!;
        private Control MtrTab()
        {
            MtrTarget = Ui.Input("1.1.1.1", 240, "IP o nome"); MtrTarget.Name = "mtr-destinazione";
            MtrRounds = new NumericUpDown { Name = "mtr-giri", Minimum = 1, Maximum = 600, Value = 30, Increment = 10, Width = 120, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            MtrOut = Out("mtr-risultato", 220, false); MtrVerdict = new TextBlock { Name = "mtr-lettura", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text, FontSize = Ui.Fs(13), Margin = new Thickness(0, 4, 0, 6) };
            MtrChart = new ResponsiveChart { Name = "mtr-grafico", HeightRatio = 0.34, MinChartHeight = 220, MaxChartHeight = 460, Margin = new Thickness(0, 4, 0, 6) };
            MtrChart.SetRenderer((w, h, sc) => AdvCharts.Mtr(MtrRes ?? new MtrTrace(), w, h, sc));
            MtrOp = new OperationBar(_ctx, "mtr", "traceroute visuale") { Result = () =>
            {
                if (MtrRes == null || MtrRes.Hops.Count == 0) return null;
                var r = Rep("Traceroute visuale (stile MTR)", $"{MtrRes.Target} · {MtrRes.Rounds} giri", MtrTrace.Columns, MtrRes.Table(), new[] { ("Destinazione", MtrRes.Target + " " + MtrRes.TargetIp), ("Giri", MtrRes.Rounds.ToString()), ("Lettura", MtrRes.Verdict()) },
                    notes: new[] { "Metodo: ping ICMP con TTL crescente (1 per salto per giro); jitter RFC 3550 per salto. Le perdite solo su un salto intermedio di solito sono router che limitano le risposte ICMP: conta la perdita che prosegue fino alla destinazione." });
                try { r.Images.Add(("Latenza per salto e per giro", AdvCharts.Mtr(MtrRes, 900, 380, 3, ChartExport.Light), 17)); } catch (Exception ex) { Diag.Write("Export MTR", ex); }
                return r;
            } }; MtrOp.Cancel = () => _cts?.Cancel(); MtrOp.ShowStopButton = false;
            Button start = null!, stop = null!;
            start = Ui.Btn("Avvia", async () =>
            {
                var host = (MtrTarget.Text ?? "").Trim(); if (host.Length == 0) return;
                _cts?.Cancel(); var cts = _cts = new CancellationTokenSource(); start.IsEnabled = false; stop.IsEnabled = true; MtrOp.ClearExport(); MtrOp.Start("Risoluzione di " + host);
                try
                {
                    var ip = await Resolve(host, cts.Token); var tr = MtrRes = new MtrTrace { Target = host, TargetIp = ip.ToString() }; int n = (int)(MtrRounds.Value ?? 30);
                    var probe = MtrTrace.PingProbe(ip, 1200);
                    for (int i = 0; i < n && !cts.IsCancellationRequested; i++)
                    {
                        var t0 = DateTime.Now;
                        await Task.Run(() => tr.RoundAsync(probe, cts.Token));
                        MtrOp.Report(100.0 * (i + 1) / n, $"giro {i + 1} di {n} · {tr.Hops.Count} salti"); ShowMtr();
                        var wait = 1000 - (int)(DateTime.Now - t0).TotalMilliseconds; if (wait > 0) try { await Task.Delay(wait, cts.Token); } catch { }
                    }
                    await ResolveNames(tr);
                    ShowMtr(); MtrOp.Finish(tr.Reached ? $"{tr.Hops.Count} salti · perdita destinazione {MtrTrace.F(tr.Hops[^1].LossPct, "0.#")}%" : "destinazione non raggiunta", true, cts.IsCancellationRequested);
                }
                catch (Exception ex) { MtrOut.Text = "Errore: " + ex.Message; MtrOp.Finish("non riuscito", false); }
                finally { start.IsEnabled = true; stop.IsEnabled = false; }
            }, true); start.Name = "mtr-avvia";
            stop = Ui.Btn("Ferma", () => _cts?.Cancel()); stop.IsEnabled = false; stop.Name = "mtr-ferma";
            return new StackPanel { Children = {
                Note("Un giro al secondo: per ogni salto perdita, ultimo/medio/min/max, deviazione standard e jitter; la griglia colorata mostra nel tempo dove nascono ritardi e perdite (il traceroute testuale resta in «Diagnostica»)."),
                Ui.Row(Ui.Label("Destinazione"), MtrTarget, Ui.Label("Giri"), MtrRounds), Ui.Row(start, stop), MtrOp, MtrChart, MtrVerdict, MtrOut } };
        }
        private static async Task ResolveNames(MtrTrace t)
        {
            await Task.WhenAll(t.Hops.Where(h => h.Addr != "*" && h.Name.Length == 0).Select(async h =>
            {
                try { using var cts = new CancellationTokenSource(1500); var e = await Dns.GetHostEntryAsync(h.Addr, cts.Token); if (e.HostName != h.Addr) h.Name = e.HostName; } catch { }
            }));
        }
        internal void ShowMtr()
        {
            if (MtrRes == null) return; var w = new[] { 3, 16, 24, 7, 7, 9, 9, 8, 8, 11, 9 };
            MtrOut.Text = Pad(MtrTrace.Columns, w) + "\n" + string.Join("\n", MtrRes.Table().Select(r => Pad(r, w))); MtrVerdict.Text = MtrRes.Verdict();
            MtrChart.Refresh();
        }

        // ============================================================== 4. SNMP
        internal TextBox SnmpHost = null!, SnmpOut = null!; internal TextBox SnmpCommunity = null!; internal ComboBox SnmpVer = null!; internal CheckBox SnmpPoe = null!;
        internal Snmp.Snapshot? SnmpPrev, SnmpCur; internal ResponsiveChart SnmpChart = null!; internal OperationBar SnmpOp = null!;
        private Control SnmpTab()
        {
            SnmpHost = Ui.Input("", 220, "IP dello switch / router"); SnmpHost.Name = "snmp-host";
            var gw = NicSelect.Pick(NicSelect.Read()); if (gw != null && gw.Gateway != 0) SnmpHost.Text = gw.GatewayText;
            SnmpCommunity = new TextBox { Name = "snmp-community", Width = 200, PasswordChar = '•', PlaceholderText = "community (non salvata)", Margin = new Thickness(0, 0, 8, 6) };
            SnmpVer = Ui.Combo(110, new object[] { "v2c", "v1" }, 0); SnmpVer.Name = "snmp-versione";
            SnmpPoe = Ui.Check("Leggi anche il PoE (POWER-ETHERNET-MIB)", true); SnmpPoe.Name = "snmp-poe";
            SnmpOut = Out("snmp-risultato", 260, false);
            SnmpChart = new ResponsiveChart { Name = "snmp-grafico", HeightRatio = 0.3, MinChartHeight = 200, MaxChartHeight = 420, Margin = new Thickness(0, 4, 0, 6) };
            SnmpChart.SetRenderer((w, h, sc) => AdvCharts.SnmpTraffic(SnmpCur ?? new Snmp.Snapshot(), w, h, sc));
            SnmpOp = new OperationBar(_ctx, "snmp", "lettura SNMP") { Result = SnmpReport }; SnmpOp.Cancel = () => _cts?.Cancel(); SnmpOp.ShowStopButton = false;
            Button start = null!;
            start = Ui.Btn("Leggi (2 letture a 10 s)", async () =>
            {
                var host = (SnmpHost.Text ?? "").Trim(); var community = SnmpCommunity.Text ?? "";
                if (!IPAddress.TryParse(host, out var ip)) { await Dialogs.Show(_ctx.MainWindow, "Indicare l'indirizzo IP dell'apparato.", Title, warning: true); return; }
                if (community.Length == 0)
                {
                    var (ok, v, _) = await Dialogs.Prompt(_ctx.MainWindow, "Community SNMP", $"Community di sola lettura di {host} (resta in memoria solo per questa lettura, non viene salvata né scritta nei report):", true);
                    if (!ok || v.Length == 0) return; community = v;
                }
                _cts?.Cancel(); var cts = _cts = new CancellationTokenSource(); start.IsEnabled = false; SnmpOp.ClearExport(); SnmpOp.Start($"Lettura di {host}");
                try
                {
                    var c = new Snmp.Client(new IPEndPoint(ip, 161), community, SnmpVer.SelectedIndex == 1 ? 0 : 1);
                    SnmpOp.Report(5, "prima lettura");
                    var withPoe = SnmpPoe.IsChecked == true; // letto sul thread dell'interfaccia
                    SnmpPrev = await Task.Run(() => Snmp.ReadAsync(c, withPoe, cts.Token)); SnmpCur = null; ShowSnmp(SnmpPrev);
                    for (int i = 0; i < 10 && !cts.IsCancellationRequested; i++) { SnmpOp.Report(10 + i * 8, $"attesa per i contatori: {10 - i} s"); await Task.Delay(1000, cts.Token); }
                    SnmpOp.Report(90, "seconda lettura");
                    var cur = await Task.Run(() => Snmp.ReadAsync(c, withPoe, cts.Token)); Snmp.Rates(SnmpPrev, cur); SnmpCur = cur; ShowSnmp(cur);
                    var down = cur.Ifaces.Count(f => f.Admin == 1 && f.Oper != 1); var err = cur.Ifaces.Count(f => f.ErrDelta > 0);
                    SnmpOp.Finish($"{cur.Ifaces.Count} interfacce · {down} giù · {err} con nuovi errori" + (cur.Poe.Count > 0 ? $" · PoE su {cur.Poe.Count(p => p.Detection == 3)} porte" : ""));
                }
                catch (OperationCanceledException) { SnmpOp.Finish("interrotto", true, interrupted: true); }
                catch (Exception ex) { SnmpOut.Text = "Errore: " + ex.Message; SnmpOp.Finish("non riuscito", false); }
                finally { community = ""; start.IsEnabled = true; }
            }, true); start.Name = "snmp-avvia";
            var stop = Ui.Btn("Ferma", () => _cts?.Cancel()); stop.Name = "snmp-ferma";
            return new StackPanel { Children = {
                Note("Interfacce dell'apparato via SNMP v1/v2c in sola lettura: stato amministrativo/operativo, velocità, traffico (due letture a 10 s), errori e scarti; PoE per porta (stato, classe) e budget. SNMPv3 non è incluso in questa versione."),
                Note("La community viene chiesta e tenuta solo in memoria: non è salvata su disco né riportata negli export.", true),
                Ui.Row(Ui.Label("Apparato"), SnmpHost, Ui.Label("Community"), SnmpCommunity, Ui.Label("Versione"), SnmpVer), SnmpPoe, Ui.Row(start, stop), SnmpOp, SnmpChart, SnmpOut } };
        }
        internal void ShowSnmp(Snmp.Snapshot s)
        {
            var w = new[] { 6, 14, 18, 8, 10, 10, 12, 12, 8, 8, 7, 8 };
            var sb = new StringBuilder($"{s.SysName} · {s.SysDescr}\n\n{Pad(Snmp.IfColumns, w)}\n");
            foreach (var r in Snmp.IfTable(s)) sb.AppendLine(Pad(r, w));
            if (s.Poe.Count > 0) { sb.AppendLine("\nPoE"); foreach (var p in s.Poe) sb.AppendLine($"  porta {p.Index,-6} {Snmp.PoeDetection(p.Detection),-14} {Snmp.PoeClass(p.Class)}"); }
            foreach (var m in s.PoeMain) sb.AppendLine($"  alimentatore {m.Index}: budget {(m.PowerW >= 0 ? m.PowerW + " W" : "—")} · in uso {(m.ConsumedW >= 0 ? m.ConsumedW + " W" : "—")}");
            SnmpOut.Text = sb.ToString(); SnmpChart.Refresh();
        }
        private SimpleReport? SnmpReport()
        {
            var s = SnmpCur ?? SnmpPrev; if (s == null) return null;
            var r = Rep("Interfacce SNMP", $"{s.SysName} · {s.At:dd/MM/yyyy HH:mm:ss}", Snmp.IfColumns, Snmp.IfTable(s), new[] { ("Apparato", s.SysName), ("Descrizione", s.SysDescr), ("Interfacce", s.Ifaces.Count.ToString()) },
                details: s.Poe.Select(p => $"PoE porta {p.Index}: {Snmp.PoeDetection(p.Detection)}, {Snmp.PoeClass(p.Class)}").Concat(s.PoeMain.Select(m => $"Alimentatore PoE {m.Index}: budget {m.PowerW} W, in uso {m.ConsumedW} W")),
                notes: new[] { "Lettura SNMP in sola lettura (v1/v2c). Traffico = differenza dei contatori fra due letture a 10 s (contatori a 64 bit se disponibili, giro dei 32 bit gestito). La community non è riportata." });
            if (SnmpCur != null) try { r.Images.Add(("Traffico per interfaccia", AdvCharts.SnmpTraffic(SnmpCur, 900, 400, 3, ChartExport.Light), 17)); } catch (Exception ex) { Diag.Write("Export SNMP", ex); }
            return r;
        }

        // ============================================================== 5. VoIP SIP/RTP
        internal TextBox VoipOut = null!; internal Voip.Analysis? VoipRes; internal string VoipSource = ""; internal ResponsiveChart VoipChart = null!; internal OperationBar VoipOp = null!; internal NumericUpDown VoipSecs = null!;
        private Control VoipTab()
        {
            VoipOut = Out("voip-risultato", 260);
            VoipChart = new ResponsiveChart { Name = "voip-grafico", HeightRatio = 0.3, MinChartHeight = 200, MaxChartHeight = 420, Margin = new Thickness(0, 4, 0, 6) };
            VoipChart.SetRenderer((w, h, sc) => AdvCharts.RtpJitter(VoipRes ?? new Voip.Analysis(), w, h, sc));
            VoipSecs = new NumericUpDown { Name = "voip-durata", Minimum = 10, Maximum = 3600, Value = 120, Increment = 30, Width = 130, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            VoipOp = new OperationBar(_ctx, "voip", "analisi VoIP") { Result = () =>
            {
                if (VoipRes == null) return null;
                var r = Rep("Analisi VoIP SIP/RTP", VoipSource, Voip.StreamColumns, Voip.StreamTable(VoipRes), new[] { ("Sorgente", VoipSource), ("Pacchetti", VoipRes.Packets.ToString()), ("Chiamate SIP", VoipRes.Calls.Count.ToString()), ("Flussi RTP", VoipRes.Streams.Count.ToString()) },
                    details: Voip.CallTable(VoipRes).Select(c => string.Join(" · ", c.Select((v, i) => Voip.CallColumns[i] + ": " + v))).Concat(VoipRes.Notes),
                    notes: new[] { "Jitter interarrivo RFC 3550 (§6.4.1 e A.8) per flusso; perdita dai numeri di sequenza RTP; MOS stimato con E-model ITU-T G.107 semplificato (Ie e Bpl del codec da G.113, ritardo assunto 0 se non misurato). Il MOS è una stima, non una misura d'ascolto." });
                try { r.Images.Add(("Jitter RTP nel tempo", AdvCharts.RtpJitter(VoipRes, 900, 340, 3, ChartExport.Light), 17)); } catch (Exception ex) { Diag.Write("Export VoIP", ex); }
                return r;
            } }; VoipOp.Cancel = () => _cts?.Cancel(); VoipOp.ShowStopButton = false;
            var open = Ui.Btn("Apri .pcap / .pcapng…", async () =>
            {
                var f = await _ctx.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "File di cattura", FileTypeFilter = new[] { new FilePickerFileType("Cattura") { Patterns = new[] { "*.pcap", "*.pcapng", "*.cap" } } } });
                var p = f.FirstOrDefault()?.TryGetLocalPath(); if (p == null) return;
                await AnalyzeFile(p);
            }, true); open.Name = "voip-apri";
            Button cap = null!;
            cap = Ui.Btn("Cattura con pktmon (Windows, amministratore)", async () =>
            {
                if (!OperatingSystem.IsWindows()) { await Dialogs.Show(_ctx.MainWindow, "La cattura con pktmon è disponibile solo su Windows 10 2004 o successivo. Su questo sistema aprire un file .pcap/.pcapng.", Title); return; }
                var secs = (int)(VoipSecs.Value ?? 120);
                var dir = SafeIo.EnsureDir(Path.Combine(AppPaths.Data, "Catture")); var etl = Path.Combine(dir, "voip-" + SafeIo.Stamp(DateTime.Now, true) + ".etl"); var pcap = Path.ChangeExtension(etl, ".pcapng");
                if (await Dialogs.Show(_ctx.MainWindow, $"Cattura del traffico UDP (SIP e RTP) per {secs} s con lo strumento di sistema Microsoft «pktmon» (nessun driver di terze parti), poi conversione in .pcapng e analisi.\n\n" + string.Join("\n", NetCommands.PktmonVoipStart(etl).Concat(NetCommands.PktmonStop(etl, pcap))) +
                    "\n\nDurante la cattura fare o ricevere una chiamata di prova. La cattura contiene il traffico UDP di tutte le schede: conservarla con riservatezza.\n\nAvviare?", Title, yesNo: true, defaultNo: true) != DlgResult.Yes) return;
                _cts?.Cancel(); var cts = _cts = new CancellationTokenSource(); cap.IsEnabled = false; VoipOp.ClearExport(); VoipOp.Start($"cattura in corso ({secs} s)");
                var mt = _ctx.Os.Maintenance; bool started = false;
                try
                {
                    var (ok1, o1) = await mt.PktmonVoipAsync(etl);
                    if (!ok1) throw new InvalidOperationException(o1.Contains("riconosciuto") || o1.Contains("not recognized") || o1.Length == 0 ? "pktmon non disponibile su questo Windows (serve Windows 10 2004 o successivo)." : o1.Trim());
                    started = true;
                    for (int i = 0; i < secs && !cts.IsCancellationRequested; i++) { try { await Task.Delay(1000, cts.Token); } catch { break; } VoipOp.Report(95.0 * (i + 1) / secs, $"cattura: {secs - i - 1} s"); }
                    VoipOp.Report(96, "arresto e conversione in .pcapng");
                    var (ok2, o2) = await mt.PktmonAsync(false, etl, pcap); started = false; if (!ok2) FileLog.Write("pktmon stop (VoIP): " + o2);
                    if (!File.Exists(pcap)) throw new InvalidOperationException("conversione non riuscita: " + o2.Trim());
                    var keep = Path.Combine(SafeIo.EnsureDir(Path.Combine(_ctx.ExportDir, "Catture")), Path.GetFileName(pcap)); try { if (!string.Equals(Path.GetFullPath(keep), Path.GetFullPath(pcap), StringComparison.OrdinalIgnoreCase)) File.Copy(pcap, keep, true); } catch { keep = pcap; }
                    await AnalyzeFile(keep, cts.IsCancellationRequested);
                }
                catch (Exception ex) { VoipOut.Text = "Cattura non riuscita: " + ex.Message; VoipOp.Finish("cattura non riuscita", false); }
                finally { if (started) try { await mt.PktmonAsync(false, etl, pcap); } catch { } try { File.Delete(etl); } catch { } cap.IsEnabled = true; }
            }); cap.Name = "voip-cattura";
            var stop = Ui.Btn("Ferma", () => _cts?.Cancel()); stop.Name = "voip-ferma";
            return new StackPanel { Children = {
                Note("Chiamate SIP (INVITE, risposte, BYE, codec da SDP) e flussi RTP: pacchetti, perdite, fuori ordine, duplicati, jitter RFC 3550 e MOS stimato con E-model G.107. Fonte: file .pcap/.pcapng (es. esportato da centralino o switch) oppure cattura con pktmon."),
                Ui.Row(open), Ui.Row(Ui.Label("Durata cattura s"), VoipSecs, cap, stop), VoipOp, VoipChart, VoipOut } };
        }
        internal async Task AnalyzeFile(string path, bool interrupted = false)
        {
            VoipOp.ClearExport(); if (!VoipOp.Running) VoipOp.Start("Lettura di " + Path.GetFileName(path)); VoipOp.Report(97, "analisi");
            try
            {
                var bytes = await File.ReadAllBytesAsync(path);
                VoipRes = await Task.Run(() => Voip.AnalyzeFile(bytes)); VoipSource = Path.GetFileName(path); ShowVoip();
                VoipOp.Finish($"{VoipRes.Calls.Count} chiamate · {VoipRes.Streams.Count} flussi RTP" + (VoipRes.Streams.Count > 0 ? $" · MOS minimo {Voip.F(VoipRes.Streams.Min(s => s.Mos), "0.0")}" : ""), true, interrupted);
            }
            catch (Exception ex) { VoipOut.Text = "File non leggibile. " + SafeIo.Describe(ex, path, reading: true); VoipOp.Finish("file non leggibile", false); }
        }
        internal void ShowVoip()
        {
            if (VoipRes == null) return; var a = VoipRes; var sb = new StringBuilder($"{VoipSource}: {a.Packets} pacchetti, {a.Udp} UDP, {a.SipMessages} messaggi SIP\n\nCHIAMATE\n");
            foreach (var c in a.Calls) sb.AppendLine($"  {c.From} → {c.To} · {c.State} · {(c.DurationS >= 0 ? Voip.Clock(c.DurationS) : "—")} · {string.Join(", ", c.Codecs)}");
            if (a.Calls.Count == 0) sb.AppendLine("  nessuna segnalazione SIP nella cattura");
            sb.AppendLine("\nFLUSSI RTP");
            foreach (var s in a.Streams) sb.AppendLine($"  {s.Src}:{s.SrcPort} → {s.Dst}:{s.DstPort} {s.Codec,-6} pacchetti {s.Packets,6} · persi {s.Lost} ({Voip.F(s.LossPct, "0.0")}%) · jitter {Voip.F(s.JitterMs)} ms (max {Voip.F(s.MaxJitterMs)}) · MOS {Voip.F(s.Mos, "0.0")} {Voip.MosGrade(s.Mos)}");
            if (a.Streams.Count == 0) sb.AppendLine("  nessun flusso RTP riconosciuto");
            foreach (var n in a.Notes) sb.AppendLine("\n" + n);
            VoipOut.Text = sb.ToString(); VoipChart.Refresh();
        }

        // ============================================================== dati di esempio (anteprime e test)
        internal void LoadSamples()
        {
            SlRes = AdvSamples.Starlink_(); ShowSl();
            MtuRes = AdvSamples.Mtu(); ShowMtu();
            MtrRes = AdvSamples.Mtr(); MtrTarget.Text = MtrRes.Target; ShowMtr();
            (SnmpPrev, SnmpCur) = AdvSamples.Snmp_(); SnmpHost.Text = "192.168.1.2"; ShowSnmp(SnmpCur);
            VoipRes = AdvSamples.Voip_(); VoipSource = "esempio-chiamata.pcapng"; ShowVoip();
            foreach (var c in AdvSamples.ConsoleDemo) _ = Execute(c, demo: true);
        }
    }
}
