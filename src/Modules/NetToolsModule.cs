// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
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
    /// alpha14: «Strumenti di rete»: calcolatore IP (IPv4 + wildcard ACL, IPv6), scansione porte/servizi (solo LAN del cliente, uso
    /// autorizzato), DHCP abusivo, analisi DNS, Wake-on-LAN + ping multiplo, LLDP/CDP passivo, backup configurazioni via SSH,
    /// calcolatore PoE. Ogni strumento esporta CSV/HTML/PDF nella lavorazione attiva (OperationBar + Exporter).
    /// </summary>
    internal sealed class NetToolsModule : INkModule, IClosingModule
    {
        public string Id => "attrezzi";
        public string Title => "Strumenti di rete";
        public int Order => 11;
        private NkContext _ctx = null!;
        private CancellationTokenSource? _cts, _pingCts;
        internal TabControl Tabs = null!;
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public void Initialize(NkContext ctx) { _ctx = ctx; }
        public async Task OnClosingAsync() { _cts?.Cancel(); _pingCts?.Cancel(); _dhcpCts?.Cancel(); _dnsCts?.Cancel(); _bkCts?.Cancel(); await StopLldpOnClose(); }
        private static void Post(Action a) => Dispatcher.UIThread.Post(a);
        private static string F(double v, string f = "0.0") => double.IsNaN(v) || v < 0 ? "—" : v.ToString(f, It);

        public Control CreateView()
        {
            Tabs = new TabControl { Name = "strumenti-schede" };
            Tabs.ItemsSource = new[]
            {
                Tab("Calcolatore IP", "ip", IpTab()), Tab("Porte e servizi", "porte", PortTab()), Tab("DHCP abusivo", "dhcp", DhcpTab()), Tab("Analisi DNS", "dns", DnsTab()),
                Tab("WoL e ping multiplo", "ping", PingTab()), Tab("LLDP / CDP", "lldp", LldpTab()), Tab("Backup configurazioni", "backup", BackupTab()), Tab("Calcolatore PoE", "poe", PoeTab()),
            };
            Tabs.Margin = new Thickness(12); return Tabs;
        }
        private static TabItem Tab(string header, string id, Control c) => new TabItem { Header = header, Name = "strumenti-tab-" + id, Content = new ScrollViewer { Name = "strumenti-scorri-" + id, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = c } };
        private static TextBox Out(string name, double h = 220) { var t = Ui.Output(); t.Name = name; t.Height = h; t.MinHeight = 120; t.IsTabStop = false; t.TextWrapping = TextWrapping.NoWrap; return t; }
        private static TextBlock Note(string s, bool warn = false) => new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = warn ? Ui.Warn : Ui.TextDim, FontSize = Ui.Fs(12), Margin = new Thickness(0, 0, 0, 6) };
        private static SimpleReport Table(string title, string sub, IEnumerable<string> cols, IEnumerable<IEnumerable<string>> rows, IEnumerable<(string, string)>? kv = null, IEnumerable<string>? details = null)
        {
            var r = new SimpleReport { Title = title, Subtitle = sub };
            r.Columns.AddRange(cols); foreach (var row in rows) r.Table.Add(row.ToList());
            if (kv != null) r.Rows.AddRange(kv); if (details != null) r.Details.AddRange(details);
            return r;
        }

        // ============================================================== 1. calcolatore IP
        internal TextBox IpIn = null!, IpOut = null!; internal SimpleReport? IpRep;
        private Control IpTab()
        {
            IpIn = Ui.Input("192.168.10.0/24", 320, "IPv4 (10.0.0.5/30, 10.0.0.5 255.255.255.252) o IPv6 (2001:db8::1/64)"); IpIn.Name = "ip-ingresso";
            IpOut = Out("ip-risultato", 260);
            var op = new OperationBar(_ctx, "ip", "calcolatore IP", progress: false) { Result = () => IpRep };
            void Calc()
            {
                var t = (IpIn.Text ?? "").Trim(); var rows = new List<(string, string)>();
                if (t.Contains(':'))
                {
                    if (!IpCalc.TryV6(t, out var v, out var e)) { IpOut.Text = e; IpRep = null; return; }
                    rows.AddRange(new[] { ("Rete", v.Network), ("Primo", v.First), ("Ultimo", v.Last), ("Indirizzi", v.Count), ("Tipo", v.Type), ("Forma estesa", v.Expanded), ("Forma compatta", v.Compressed), ("Zona inversa", v.Arpa) });
                    if (v.Prefix < 64) rows.Add(("Nota", "le LAN IPv6 usano /64 (SLAAC): questo prefisso contiene " + (System.Numerics.BigInteger.One << (64 - v.Prefix)).ToString("N0", It) + " subnet /64"));
                }
                else
                {
                    if (!Ipv4Subnet.TryParse(t, out var s, out var e) || s == null) { IpOut.Text = e; IpRep = null; return; }
                    rows.AddRange(s.Describe().Split('\n').Select(l => l.Split(':', 2)).Where(p => p.Length == 2).Select(p => (p[0].Trim(), p[1].Trim())));
                    rows.AddRange(IpCalc.Acl(s));
                }
                IpOut.Text = string.Join("\n", rows.Select(r => $"{r.Item1,-30} {r.Item2}"));
                IpRep = new SimpleReport { Title = "Calcolatore IP", Subtitle = t }; IpRep.Rows.AddRange(rows);
            }
            IpIn.TextChanged += (_, _) => Calc(); Calc();
            return new StackPanel { Children = { Note("IPv4 con maschera, wildcard e righe ACL pronte; IPv6 con rete, tipo e zona inversa. VLSM e VLAN sono nella sezione «Subnet, VLAN e WoL»."), Ui.Row(Ui.Label("Indirizzo"), IpIn), op, IpOut } };
        }

        // ============================================================== 2. porte e servizi
        internal TextBox PortTargets = null!, PortList = null!, PortOut = null!; internal CheckBox PortAuth = null!; internal List<PortHit> PortHits = new();
        private Control PortTab()
        {
            PortTargets = Ui.Input("", 300, "es. 192.168.10.1-50 oppure 192.168.10.0/24"); PortTargets.Name = "porte-destinazioni";
            PortList = Ui.Input(PortScan.DefaultPorts, 420, "porte"); PortList.Name = "porte-elenco";
            PortAuth = Ui.Check("Confermo di essere autorizzato dal cliente a verificare questi apparati"); PortAuth.Name = "porte-autorizzazione";
            PortOut = Out("porte-risultato", 280);
            var op = PortOp = new OperationBar(_ctx, "porte", "scansione porte") { Result = () => PortHits.Count == 0 ? null : Table("Scansione porte e servizi", PortTargets.Text ?? "", new[] { "IP", "Porta", "Servizio", "Risposta", "Banner", "Valutazione" }, PortHits.Select(h => new[] { h.IpText, h.Port.ToString(), h.Service, F(h.Ms, "0") + " ms", h.Banner, h.Note })) };
            Button start = null!, stop = null!;
            start = Ui.Btn("Avvia scansione", async () =>
            {
                List<uint> t; List<int> ports;
                try { t = IpRange.Expand(PortTargets.Text ?? ""); ports = IpRange.ExpandPorts(PortList.Text ?? ""); } catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, ex.Message, Title, warning: true); return; }
                if (PortAuth.IsChecked != true) { await Dialogs.Show(_ctx.MainWindow, "Uso autorizzato: la scansione delle porte si fa solo sugli apparati del cliente, con il suo permesso. Spuntare la conferma per procedere.", Title, warning: true); return; }
                if (t.Count == 0 || ports.Count == 0) return;
                if (t.Count > 1024) { await Dialogs.Show(_ctx.MainWindow, "Massimo 1024 indirizzi per scansione.", Title, warning: true); return; }
                var why = PortScan.OutsideReason(t, NetInfo.LocalSubnets().Select(x => x.subnet)); if (why != null) { await Dialogs.Show(_ctx.MainWindow, why, Title, warning: true); return; }
                await RunPorts(t, ports, op, start, stop);
            }, true); start.Name = "porte-avvia";
            stop = Ui.Btn("Ferma", () => _cts?.Cancel()); stop.IsEnabled = false; stop.Name = "porte-ferma";
            op.Cancel = () => _cts?.Cancel(); op.ShowStopButton = false;
            var gw = NicSelect.Pick(NicSelect.Read()); if (gw != null && gw.Mask != 0) PortTargets.Text = Ipv4Subnet.ToIp(gw.Ip & gw.Mask) + "/" + (Ipv4Subnet.TryMaskToPrefix(gw.Mask, out var px) ? px : 24);
            return new StackPanel { Children = {
                Note("⚠ USO AUTORIZZATO: verificare solo apparati del cliente, con il suo permesso. Solo indirizzi privati nelle sottoreti collegate a questo host. Connessione TCP completa (nessuna tecnica invasiva) e lettura del banner dei servizi.", true),
                Ui.Row(Ui.Label("Destinazioni"), PortTargets), Ui.Row(Ui.Label("Porte"), PortList), PortAuth, Ui.Row(start, stop), op, PortOut } };
        }

        internal OperationBar PortOp = null!;
        /// <summary>Esecuzione della scansione porte (dopo i controlli di uso autorizzato); separata per i test che riproducono il crash alpha14.2.</summary>
        internal async Task RunPorts(List<uint> t, List<int> ports, OperationBar op, Button? start, Button? stop)
        {
            _cts = new CancellationTokenSource(); if (start != null) start.IsEnabled = false; if (stop != null) stop.IsEnabled = true; PortHits.Clear(); op.ClearExport();
            op.Start($"{t.Count} indirizzi × {ports.Count} porte"); FileLog.Write($"Scansione porte autorizzata: {PortTargets.Text} porte {PortList.Text}");
            try
            {
                // alpha14.2 (crash): l'avanzamento era creato DENTRO Task.Run, quindi senza contesto dell'interfaccia: op.Report girava su un
                // thread di lavoro, Avalonia lanciava «Call from invalid thread» fuori da ogni try e Windows chiudeva il programma.
                var prog = new Progress<(int done, int total)>(p => op.Report(100.0 * p.done / Math.Max(1, p.total), $"{p.done}/{p.total}"));
                var tok = _cts.Token;
                PortHits = await Task.Run(() => PortScan.RunAsync(t, ports, 700, 128, prog, tok));
                PortOut.Text = PortHits.Count == 0 ? "Nessuna porta aperta." : string.Join("\n", PortHits.Select(h => $"{h.IpText,-16} {h.Port,5}/tcp  {h.Service,-14} {h.Banner,-40} {h.Note}"));
                var risk = PortHits.Count(h => h.Port is 23 or 21 or 80 or 8080 or 8728);
                op.Finish($"{PortHits.Count} porte aperte su {PortHits.Select(h => h.Ip).Distinct().Count()} host" + (risk > 0 ? $" · {risk} servizi non cifrati" : ""), true, _cts.IsCancellationRequested);
            }
            catch (Exception ex) { op.Finish("errore: " + ex.Message, false); }
            finally { if (start != null) start.IsEnabled = true; if (stop != null) stop.IsEnabled = false; _cts = null; }
        }

        // ============================================================== 3. DHCP abusivo
        internal NicPicker DhcpNic = null!; internal TextBox DhcpOut = null!, DhcpExpected = null!; internal List<DhcpOffer> Offers = new(); internal List<string> DhcpDiag = new();
        private Control DhcpTab()
        {
            DhcpNic = new NicPicker(_ctx, "dhcp", "dhcp"); DhcpOut = Out("dhcp-risultato"); DhcpExpected = Ui.Input("", 160, "es. 192.168.10.1"); DhcpExpected.Name = "dhcp-atteso";
            var op = new OperationBar(_ctx, "dhcp", "ricerca DHCP") { Result = () => Offers.Count == 0 && DhcpDiag.Count == 0 ? null : Table("Rilevamento DHCP abusivo", "server DHCP sulla rete della scheda scelta", new[] { "Server", "Indirizzo offerto", "Maschera", "Gateway", "DNS", "Dominio", "Lease", "Risposta" },
                Offers.Select(o => new[] { o.Server, o.Offered, o.Mask, o.Router, o.Dns, o.Domain, o.LeaseS > 0 ? NetMap.Dur(o.LeaseS) : "", F(o.Ms, "0") + " ms" }), details: DhcpDiag) };
            var start = Ui.Btn("Cerca server DHCP (10 s)", async () =>
            {
                var nic = DhcpNic.Resolve(out var why); if (nic == null || nic.Ip == 0) { await Dialogs.Show(_ctx.MainWindow, "Nessuna scheda valida: " + why, Title, warning: true); return; }
                op.ClearExport(); op.Start($"DHCPDISCOVER da {nic.Name} ({nic.IpText}), raccolta delle OFFER", true);
                _dhcpCts?.Cancel(); var dcts = _dhcpCts = new CancellationTokenSource();
                try
                {
                    try { Offers = await Task.Run(() => Dhcp.ProbeAsync(IPAddress.Parse(nic.IpText), 10, dcts.Token)).WaitAsync(dcts.Token); }
                    catch (OperationCanceledException) { Offers ??= new List<DhcpOffer>(); DhcpOut.Text = "Ricerca interrotta."; op.Finish("interrotto", true, interrupted: true); return; }
                    DhcpDiag = Dhcp.Diagnose(Offers, (DhcpExpected.Text ?? "").Trim());
                    DhcpOut.Text = string.Join("\n", Offers.Select(o => $"Server {o.Server,-15} offre {o.Offered,-15} /{o.Mask} gw {o.Router} DNS {o.Dns} {o.Domain}")) + "\n\n" + string.Join("\n", DhcpDiag);
                    op.Finish(Offers.Select(o => o.Server).Distinct().Count() > 1 ? "⚠ più server DHCP" : Offers.Count == 1 ? "un solo server DHCP" : Offers.Count == 0 ? "nessuna risposta" : "ok", Offers.Select(o => o.Server).Distinct().Count() <= 1);
                }
                catch (Exception ex) { DhcpDiag = new List<string> { ex.Message }; DhcpOut.Text = ex.Message; op.Finish("non eseguito", false); }
                finally { if (_dhcpCts == dcts) _dhcpCts = null; }
            }, true); start.Name = "dhcp-avvia";
            op.Cancel = () => _dhcpCts?.Cancel();
            return new StackPanel { Children = { Note("Invia un DHCPDISCOVER (con un MAC temporaneo, nessun indirizzo viene preso) e raccoglie le OFFER di TUTTI i server che rispondono: più di un server = DHCP abusivo o non coordinato. Richiede l'amministratore (porta UDP 68)."),
                DhcpNic, Ui.Row(Ui.Label("Server atteso (facoltativo)"), DhcpExpected), start, op, DhcpOut } };
        }

        // ============================================================== 4. analisi DNS
        internal TextBox DnsServers = null!, DnsNames = null!, DnsOut = null!; internal List<DnsProbe> DnsProbes = new(); internal List<DnsAnalysis.ServerStats> DnsStats = new();
        private Control DnsTab()
        {
            var sys = new List<string>(); try { foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)) sys.AddRange(n.GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.ToString())); } catch { }
            DnsServers = Ui.Input(string.Join(", ", sys.Distinct().Concat(DnsAnalysis.PublicServers).Distinct()), 420, "server DNS separati da virgola"); DnsServers.Name = "dns-server";
            DnsNames = Ui.Input(string.Join(", ", DnsAnalysis.DefaultNames), 520, "nomi da risolvere"); DnsNames.Name = "dns-nomi";
            DnsOut = Out("dns-risultato", 260);
            var op = new OperationBar(_ctx, "dns", "analisi DNS") { Result = () => DnsStats.Count == 0 ? null : Table("Analisi DNS", $"{DnsStats.Count} server · {DnsProbes.Select(p => p.Name).Distinct().Count()} nomi", new[] { "Server", "Risposte", "Errori", "Min ms", "Media ms", "p95 ms", "Max ms", "Valutazione" },
                DnsStats.Select(s => new[] { s.Server, s.Ok.ToString(), s.Fail.ToString(), F(s.Min), F(s.Avg), F(s.P95), F(s.Max), s.Note }), details: DnsProbes.Select(p => $"{p.Server} {p.Name}: {(p.Ok ? F(p.Ms) + " ms " + p.Answer : p.Rcode)}").Concat(DnsAnalysis.Differences(DnsProbes))) };
            var start = Ui.Btn("Avvia analisi (3 ripetizioni)", async () =>
            {
                var servers = (DnsServers.Text ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => IPAddress.TryParse(s, out var a) ? a : null).Where(a => a != null).Select(a => a!).Distinct().ToList();
                var names = (DnsNames.Text ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
                if (servers.Count == 0 || names.Count == 0) return;
                op.ClearExport(); op.Start("Interrogazione dei server"); DnsProbes.Clear();
                _dnsCts?.Cancel(); var ncts = _dnsCts = new CancellationTokenSource(); var nct = ncts.Token;
                int total = servers.Count * (names.Count * 3 + 1), done = 0; var hijack = new List<(string, bool)>();
                foreach (var s in servers)
                {
                    if (nct.IsCancellationRequested) break;
                    foreach (var rep in Enumerable.Range(0, 3)) foreach (var n in names)
                        {
                            if (nct.IsCancellationRequested) break;
                            var p = new DnsProbe { Server = s.ToString(), Name = n };
                            try { var r = await ISinapsiNetworking.Net.DnsWire.QueryAsync(s, n, 1, false, false, nct, 2000); p.Ms = r.Ms; p.Rcode = r.RcodeText; p.Ok = r.Rcode == 0; p.Answer = string.Join(" ", r.Answers.Where(a => a.Type == "A").Select(a => a.Data).OrderBy(x => x).Take(3)); }
                            catch (Exception ex) { p.Rcode = "nessuna risposta (" + ex.GetType().Name.Replace("Exception", "") + ")"; }
                            DnsProbes.Add(p); op.Report(100.0 * ++done / total, $"{s} · {n}");
                        }
                    if (nct.IsCancellationRequested) break;
                    try { var r = await ISinapsiNetworking.Net.DnsWire.QueryAsync(s, DnsAnalysis.RandomName(), 1, false, false, nct, 2000); hijack.Add((s.ToString(), r.Rcode == 0 && r.Answers.Count > 0)); } catch { }
                    op.Report(100.0 * ++done / total);
                }
                DnsStats = DnsAnalysis.Stats(DnsProbes, hijack);
                DnsOut.Text = string.Join("\n", DnsStats.Select(s => $"{s.Server,-16} risposte {s.Ok,3}  errori {s.Fail,2}  min {F(s.Min),6}  media {F(s.Avg),6}  p95 {F(s.P95),6}  max {F(s.Max),6} ms  {s.Note}")) + "\n" + string.Join("\n", DnsAnalysis.Differences(DnsProbes));
                if (_dnsCts == ncts) _dnsCts = null;
                if (nct.IsCancellationRequested) { DnsProbes.RemoveAll(p => !p.Ok && p.Rcode.Contains("Canceled")); DnsStats = DnsAnalysis.Stats(DnsProbes, hijack); op.Finish($"interrotto · {DnsProbes.Count} risposte raccolte", true, interrupted: true); }
                else op.Finish("più veloce: " + (DnsStats.FirstOrDefault()?.Server ?? "—"));
            }, true); start.Name = "dns-avvia";
            op.Cancel = () => _dnsCts?.Cancel();
            return new StackPanel { Children = { Note("Tempi di risposta (min/media/p95/max) dei server DNS dell'host e pubblici, errori, controllo di dirottamento (nome inesistente) e differenze nelle risposte."), Ui.Row(Ui.Label("Server"), DnsServers), Ui.Row(Ui.Label("Nomi"), DnsNames), start, op, DnsOut } };
        }

        // ============================================================== 5. WoL + ping multiplo
        internal TextBox PingHosts = null!, PingOut = null!, WolMac = null!; internal List<PingTarget> PingTargets = new();
        private Control PingTab()
        {
            WolMac = Ui.Input("", 200, "AA:BB:CC:DD:EE:FF"); WolMac.Name = "wol-mac";
            var wolRes = Note("");
            var wol = Ui.Btn("Invia magic packet", () =>
            {
                try { var m = WakeOnLan.ParseMac(WolMac.Text ?? ""); var r = WakeOnLan.Send(WakeOnLan.BuildPacket(m), new[] { IPAddress.Broadcast }, new[] { 9, 7 }); wolRes.Text = string.Join(" · ", r); }
                catch (Exception ex) { wolRes.Text = ex.Message; }
            }); wol.Name = "wol-invia";
            PingHosts = Ui.Input("", 520, "IP o nomi separati da virgola (es. 192.168.10.1, 192.168.10.2, 1.1.1.1)"); PingHosts.Name = "ping-destinazioni";
            var gw = NicSelect.Pick(NicSelect.Read()); PingHosts.Text = string.Join(", ", new[] { gw?.GatewayText ?? "", "1.1.1.1", "8.8.8.8" }.Where(x => x.Length > 0));
            PingOut = Out("ping-risultato", 240);
            var op = new OperationBar(_ctx, "ping", "ping multiplo") { Result = () => PingTargets.Count == 0 ? null : Table("Ping multiplo", $"{PingTargets.Count} destinazioni", new[] { "Destinazione", "Inviati", "Persi %", "Ultimo ms", "Min", "Media", "Max", "Jitter", "Stato", "Ultima risposta" }, PingTargets.Select(PRow)) };
            Button start = null!, stop = null!;
            start = Ui.Btn("Avvia monitor", () =>
            {
                var hosts = (PingHosts.Text ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Distinct().Take(64).ToList(); if (hosts.Count == 0) return;
                PingTargets = hosts.Select(h => new PingTarget { Host = h }).ToList(); _pingCts = new CancellationTokenSource(); var ct = _pingCts.Token;
                start.IsEnabled = false; stop.IsEnabled = true; op.ClearExport(); op.Start("monitor continuo (Ferma per terminare)", true);
                _ = Task.Run(async () =>
                {
                    while (!ct.IsCancellationRequested)
                    {
                        var t0 = DateTime.Now;
                        await Task.WhenAll(PingTargets.Select(async t => { double ms; try { using var p = new Ping(); var r = await p.SendPingAsync(t.Host, 1000); ms = r.Status == IPStatus.Success ? r.RoundtripTime : -1; } catch { ms = -1; } lock (t) t.Add(ms, DateTime.Now); }));
                        Post(() => PingOut.Text = string.Join("\n", PingTargets.Select(t => string.Join("  ", PRow(t).Select((c, i) => i == 0 ? c.PadRight(18) : c.PadLeft(i == 8 ? 13 : 7))))));
                        var wait = 1000 - (int)(DateTime.Now - t0).TotalMilliseconds; if (wait > 0) try { await Task.Delay(wait, ct); } catch { }
                    }
                });
            }, true); start.Name = "ping-avvia";
            stop = Ui.Btn("Ferma", () => { _pingCts?.Cancel(); start.IsEnabled = true; stop.IsEnabled = false; op.Finish("monitor fermato", true); }); stop.IsEnabled = false; stop.Name = "ping-ferma";
            op.Cancel = () => { _pingCts?.Cancel(); start.IsEnabled = true; stop.IsEnabled = false; op.Finish("monitor fermato", true); }; op.ShowStopButton = false;
            return new StackPanel { Children = { Ui.Title("Wake-on-LAN"), Ui.Row(Ui.Label("MAC"), WolMac, wol), wolRes, Ui.Title("Ping multiplo"), Note("Un ping al secondo verso ogni destinazione: perdite, min/media/max, jitter RFC 3550, stato e ultima risposta."), Ui.Row(Ui.Label("Destinazioni"), PingHosts), Ui.Row(start, stop), op, PingOut } };
        }
        private static string[] PRow(PingTarget t) => new[] { t.Host, t.Sent.ToString(), F(t.LossPct, "0.#"), F(t.Last, "0"), F(t.Min, "0"), F(t.Avg, "0.#"), F(t.Max, "0"), F(t.Jitter, "0.#"), t.State, t.LastReply?.ToString("HH:mm:ss") ?? "mai" };

        // ============================================================== 6. LLDP / CDP
        internal TextBox LldpOut = null!; internal List<Neighbor> Neighbors = new();
        private Control LldpTab()
        {
            LldpOut = Out("lldp-risultato", 240);
            var op = new OperationBar(_ctx, "lldp", "LLDP/CDP") { Result = () => Neighbors.Count == 0 ? null : Table("Vicini LLDP / CDP", "apparato e porta a cui è collegato l'host", new[] { "Protocollo", "Apparato", "Porta", "Descrizione porta", "IP gestione", "VLAN", "Funzioni", "Modello / software" },
                Neighbors.Select(n => new[] { n.Proto, n.SystemName.Length > 0 ? n.SystemName : n.Chassis, n.Port, n.PortDesc, n.Mgmt, n.Vlan, n.Caps, (n.Platform + " " + n.SystemDesc).Trim() })) };
            void ShowN() => LldpOut.Text = Neighbors.Count == 0 ? "Nessun frame LLDP/CDP trovato (lo switch può averli disattivati; LLDP arriva ogni 30 s, CDP ogni 60 s)." :
                string.Join("\n\n", Neighbors.Select(n => $"{n.Proto}: {n.SystemName} ({n.Chassis})\n  porta {n.Port} {n.PortDesc}\n  IP gestione {n.Mgmt} · {n.Vlan} · {n.Caps} {n.Duplex} {n.Poe}\n  {n.Platform} {n.SystemDesc}".TrimEnd()));
            LldpOp = op; LldpShow = ShowN;
            op.Cancel = () => _lldpCts?.Cancel(); op.ShowStopButton = false;
            LldpSecs = new NumericUpDown { Minimum = 10, Maximum = 300, Increment = 5, Value = 65, Width = 130, FormatString = "0", Name = "lldp-durata" };
            ToolTip.SetTip(LldpSecs, "Durata della cattura in secondi. 65 s (predefinito) copre un annuncio LLDP (ogni 30 s) e uno CDP (ogni 60 s).");
            Button cap = null!, stopL = null!;
            cap = Ui.Btn("Avvia cattura con pktmon (Windows)", async () =>
            {
                if (!OperatingSystem.IsWindows() && PktmonOverride == null) { await Dialogs.Show(_ctx.MainWindow, Discovery.NoCaptureText, Title); return; }
                var secs = (int)(LldpSecs.Value ?? 65);
                var dir = SafeIo.EnsureDir(Path.Combine(_ctx.ExportDir, "Catture")); var etl = Path.Combine(dir, "lldp-" + SafeIo.Stamp(DateTime.Now, true) + ".etl"); var pcap = Path.ChangeExtension(etl, ".pcapng");
                var cmds = Discovery.PktmonCommands(etl, pcap);
                if (!LldpSkipConfirm && await Dialogs.Show(_ctx.MainWindow, $"Cattura passiva dei frame LLDP/CDP per {secs} s con lo strumento di sistema Microsoft «pktmon» (nessun driver di terze parti). I filtri di pktmon vengono azzerati prima e dopo. «Interrompi» o Esc fermano subito la cattura e mostrano i vicini già ricevuti.\n\n" + string.Join("\n", cmds) + "\n\nAvviare?", Title, yesNo: true, defaultNo: false) != DlgResult.Yes) return;
                await RunLldp(secs, etl, pcap, cap, stopL);
            }, true); cap.Name = "lldp-cattura";
            stopL = Ui.Btn("Interrompi (Esc)", () => op.RequestCancel()); stopL.IsEnabled = false; stopL.Name = "lldp-interrompi"; LldpStop = stopL;
            var open = Ui.Btn("Apri file di cattura (.pcap/.pcapng)…", async () =>
            {
                var f = await _ctx.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "File di cattura", FileTypeFilter = new[] { new FilePickerFileType("Cattura") { Patterns = new[] { "*.pcap", "*.pcapng", "*.cap" } } } });
                var p = f.FirstOrDefault()?.TryGetLocalPath(); if (p == null) return;
                try { Neighbors = Discovery.FromCapture(File.ReadAllBytes(p)); ShowN(); } catch (Exception ex) { LldpOut.Text = "File non leggibile. " + SafeIo.Describe(ex, p, reading: true); }
            }); open.Name = "lldp-apri";
            return new StackPanel { Children = { Note(Discovery.NoCaptureText), Note("pktmon ascolta tutte le schede fisiche insieme: con più schede cablate collegate, staccare quelle non interessate o riconoscere il vicino dal nome/porta."), Ui.Row(Ui.Label("Durata (s)"), LldpSecs, cap, stopL), Ui.Row(open), op, LldpOut } };
        }
        internal OperationBar LldpOp = null!; internal NumericUpDown LldpSecs = null!; internal Button LldpStop = null!; private Action LldpShow = () => { };
        private CancellationTokenSource? _lldpCts, _dhcpCts, _dnsCts, _bkCts; private (string etl, string pcap)? _lldpActive; private TaskCompletionSource? _lldpDone;
        /// <summary>Test: sostituisce pktmon (avvio/arresto), salta la conferma e accorcia l'attesa.</summary>
        internal Func<bool, string, string, Task<(bool ok, string output)>>? PktmonOverride; internal bool LldpSkipConfirm; internal int LldpTickMs = 1000;
        internal bool LldpCapturing => _lldpActive != null;
        private Task<(bool ok, string output)> Pktmon(bool start, string etl, string pcap) => PktmonOverride != null ? PktmonOverride(start, etl, pcap) : _ctx.Os.Maintenance.PktmonAsync(start, etl, pcap);
        /// <summary>
        /// alpha14.2 (t655u): cattura LLDP/CDP interrompibile. Durata configurabile (predefinito 65 s); «Interrompi»/Esc ferma SUBITO
        /// pktmon (stop + conversione + rimozione filtri), legge i frame già catturati, mostra i vicini trovati e lascia l'export
        /// parziale. Il file .etl temporaneo viene sempre cancellato; la sessione pktmon viene fermata anche alla chiusura del programma.
        /// </summary>
        internal async Task RunLldp(int secs, string etl, string pcap, Button? cap, Button? stop)
        {
            _lldpCts?.Cancel(); var cts = _lldpCts = new CancellationTokenSource(); var done = _lldpDone = new TaskCompletionSource();
            if (cap != null) cap.IsEnabled = false; if (stop != null) stop.IsEnabled = true;
            LldpOp.ClearExport(); LldpOp.Start($"cattura in corso ({secs} s)"); Neighbors = new List<Neighbor>();
            bool started = false, stopped = false; string stopOut = "";
            try
            {
                var (ok1, o1) = await Pktmon(true, etl, pcap);
                if (!ok1) throw new InvalidOperationException(o1.Contains("riconosciuto") || o1.Contains("not recognized") || o1.Length == 0 ? "pktmon non disponibile su questo Windows." : o1.Trim());
                started = true; _lldpActive = (etl, pcap);
                for (int i = 0; i < secs && !cts.IsCancellationRequested; i++)
                {
                    try { await Task.Delay(LldpTickMs, cts.Token); } catch (OperationCanceledException) { break; }
                    LldpOp.Report(95.0 * (i + 1) / secs, $"cattura: {secs - i - 1} s");
                }
                bool interrupted = cts.IsCancellationRequested;
                LldpOp.Report(LldpOp.Percent, interrupted ? "interruzione: arresto di pktmon e lettura dei frame già ricevuti" : "arresto di pktmon e conversione");
                var (ok2, o2) = await Pktmon(false, etl, pcap); stopped = true; stopOut = o2; _lldpActive = null; if (!ok2) FileLog.Write("pktmon stop (LLDP): " + o2);
                Neighbors = File.Exists(pcap) ? Discovery.FromCapture(File.ReadAllBytes(pcap)) : new List<Neighbor>();
                LldpShow();
                if (interrupted) LldpOp.Finish($"interrotto · {Neighbors.Count} vicini già trovati", true, interrupted: true);
                else LldpOp.Finish($"{Neighbors.Count} vicini");
            }
            catch (Exception ex) { LldpOut.Text = ex.Message + "\n\n" + Discovery.NoCaptureText; LldpOp.Finish("cattura non riuscita", false); }
            finally
            {
                if (started && !stopped) { try { await Pktmon(false, etl, pcap); } catch { } }
                _lldpActive = null;
                try { if (File.Exists(etl)) File.Delete(etl); } catch { } // file temporaneo di pktmon
                if (cap != null) cap.IsEnabled = true; if (stop != null) stop.IsEnabled = false;
                if (_lldpCts == cts) _lldpCts = null;
                done.TrySetResult();
            }
        }
        /// <summary>Chiusura del programma con la cattura LLDP in corso: ferma pktmon e pulisce (max 15 s).</summary>
        private async Task StopLldpOnClose()
        {
            _lldpCts?.Cancel();
            // la cattura in corso si chiude da sola (stop + conversione + pulizia): si attende al massimo 20 s
            if (_lldpDone is { } d && !d.Task.IsCompleted) { try { await d.Task.WaitAsync(TimeSpan.FromSeconds(20)); } catch { } }
            if (_lldpActive is { } a)
            {
                try { await Pktmon(false, a.etl, a.pcap).WaitAsync(TimeSpan.FromSeconds(15)); } catch (Exception ex) { Diag.Write("Chiusura: arresto pktmon", ex); }
                _lldpActive = null; try { if (File.Exists(a.etl)) File.Delete(a.etl); } catch { }
            }
        }
        internal void ShowNeighborsForTest(List<Neighbor> n) { Neighbors = n; LldpOut.Text = string.Join("\n", n.Select(x => x.Proto + " " + x.SystemName + " " + x.Port)); }

        // ============================================================== 7. backup configurazioni
        internal TextBox BkHost = null!, BkUser = null!, BkOut = null!; internal ComboBox BkProfile = null!; internal CheckBox BkRedact = null!; internal List<(string host, string profile, string file, string summary, DateTime at)> Backups = new();
        private Control BackupTab()
        {
            BkHost = Ui.Input("", 200, "IP dell'apparato"); BkHost.Name = "backup-host";
            BkUser = Ui.Input("admin", 140, "utente"); BkUser.Name = "backup-utente";
            BkProfile = Ui.Combo(340, ConfigBackup.Profiles.Select(p => (object)p.Name)); BkProfile.Name = "backup-profilo";
            BkRedact = Ui.Check("Salva anche una copia con i segreti oscurati (per allegati)", true); BkRedact.Name = "backup-oscura";
            BkOut = Out("backup-risultato", 240);
            var op = new OperationBar(_ctx, "backup", "backup configurazioni") { Result = () => Backups.Count == 0 ? null : Table("Backup configurazioni", $"{Backups.Count} apparati", new[] { "Data", "Apparato", "Profilo", "File", "Contenuto" }, Backups.Select(b => new[] { b.at.ToString("dd/MM/yyyy HH:mm"), b.host, b.profile, b.file, b.summary })) };
            var go = Ui.Btn("Esegui backup…", async () =>
            {
                var host = (BkHost.Text ?? "").Trim(); var prof = ConfigBackup.Profiles[Math.Max(0, BkProfile.SelectedIndex)];
                if (host.Length == 0 || !NicProfile.IsSafeInterfaceName(host.Replace(".", "a").Replace(":", "a"))) { await Dialogs.Show(_ctx.MainWindow, "Indicare l'IP o il nome dell'apparato.", Title, warning: true); return; }
                // credenziali chieste al momento, mai salvate
                var (ok, vals, _) = await Dialogs.PromptMany(_ctx.MainWindow, "Credenziali SSH", $"Accesso a {host} (utente {BkUser.Text}). La password NON viene salvata.", new[] { ("Password", true) });
                if (!ok) return;
                op.ClearExport(); op.Start($"connessione SSH a {host}", true);
                try
                {
                    var bkUser = BkUser.Text ?? ""; var bkPass = vals.FirstOrDefault() ?? ""; // letti sul thread dell'interfaccia (alpha14.2)
                    _bkCts?.Cancel(); var bcts = _bkCts = new CancellationTokenSource();
                    (string cfg, string banner) res;
                    try { res = await Task.Run(() => RunSsh(host, bkUser, bkPass, prof)).WaitAsync(bcts.Token); } // la sessione SSH abbandonata si chiude con i suoi timeout
                    catch (OperationCanceledException) { BkOut.Text = "Backup interrotto: nessun file salvato."; op.Finish("interrotto", true, interrupted: true); return; }
                    finally { if (_bkCts == bcts) _bkCts = null; }
                    var (cfg, banner) = res;
                    var dir = SafeIo.EnsureDir(Path.Combine(_ctx.ExportDir, "Backup configurazioni"));
                    var stem = SafeIo.Stem(host, SafeIo.Stamp(DateTime.Now, true));
                    var path = SafeIo.FreeFile(dir, stem, prof.Ext); SafeIo.WriteAllText(path, cfg, new UTF8Encoding(false));
                    if (BkRedact.IsChecked == true) SafeIo.WriteAllText(SafeIo.FreeFile(dir, stem + "_oscurato", ".txt"), ConfigBackup.Redact(cfg), new UTF8Encoding(false));
                    Backups.Add((host, prof.Name, Path.GetFileName(path), ConfigBackup.Summary(cfg), DateTime.Now));
                    BkOut.Text = $"Salvato: {path}\n{banner}\n\n" + string.Join("\n", ConfigBackup.Redact(cfg).Split('\n').Take(60));
                    op.Finish("backup salvato · " + ConfigBackup.Summary(cfg)); FileLog.Write($"Backup configurazione {host} ({prof.Name}) → {path}");
                }
                catch (Exception ex) { BkOut.Text = "Backup non riuscito: " + ex.Message; op.Finish("non riuscito", false); }
            }, true); go.Name = "backup-esegui";
            op.Cancel = () => _bkCts?.Cancel();
            return new StackPanel { Children = { Note("Backup via SSH (canale exec, nessun comando di modifica): RouterOS «/export», Cisco/HPE «show running-config». Credenziali chieste ogni volta e mai salvate; chiave dell'host verificata (known_hosts). I file vanno in «Backup configurazioni» della lavorazione."),
                Ui.Row(Ui.Label("Apparato"), BkHost, Ui.Label("Utente"), BkUser), Ui.Row(Ui.Label("Tipo"), BkProfile), BkRedact, go, op, BkOut } };
        }
        private (string cfg, string banner) RunSsh(string host, string user, string pwd, ConfigBackup.Profile prof)
        {
            var ci = new Renci.SshNet.ConnectionInfo(host, 22, user, new Renci.SshNet.PasswordAuthenticationMethod(user, pwd), new Renci.SshNet.KeyboardInteractiveAuthenticationMethod(user)) { Timeout = TimeSpan.FromSeconds(15) };
            foreach (var m in ci.AuthenticationMethods.OfType<Renci.SshNet.KeyboardInteractiveAuthenticationMethod>()) m.AuthenticationPrompt += (o, e) => { foreach (var p in e.Prompts) p.Response = pwd; };
            SshAlgorithms.Apply(ci, false);
            using var c = new Renci.SshNet.SshClient(ci);
            c.HostKeyReceived += (o, e) =>
            {
                KnownHosts.Migrate(AppPaths.KnownHosts); var offer = SshAlgorithms.ToOffer(host, 22, e); var res = KnownHosts.Check(AppPaths.KnownHosts, offer, out _);
                if (res == KnownHosts.Result.Known) { e.CanTrust = true; return; }
                if (res != KnownHosts.Result.New) { e.CanTrust = false; return; } // chiave cambiata: bloccato (sblocco solo dal terminale)
                var fp = KnownHosts.NormalizeFp(e.FingerPrintSHA256);
                var ok = Dispatcher.UIThread.InvokeAsync(async () => await Dialogs.Show(_ctx.MainWindow, $"Prima connessione a {host}:22.\nTipo di chiave: {e.HostKeyName}\nImpronta: {fp}\n\nConfermare per salvarla.", Brand.Name + " - chiave dell'host", yesNo: true) == DlgResult.Yes).GetAwaiter().GetResult();
                if (ok) KnownHosts.Add(AppPaths.KnownHosts, offer); e.CanTrust = ok;
            };
            c.Connect();
            var sb = new StringBuilder();
            foreach (var pre in prof.Pre) { try { c.RunCommand(pre); } catch { } }
            using (var cmd = c.CreateCommand(prof.Command)) { cmd.CommandTimeout = TimeSpan.FromSeconds(60); sb.Append(cmd.Execute()); if (sb.Length == 0 && cmd.Error.Length > 0) throw new InvalidOperationException(cmd.Error.Trim()); }
            var banner = $"Server {ci.ServerVersion}";
            c.Disconnect();
            return (ConfigBackup.Clean(sb.ToString()), banner);
        }

        // ============================================================== 8. PoE
        internal NumericUpDown PoeBudget = null!, PoePorts = null!; internal ComboBox PoeStd = null!; internal TextBox PoeDevices = null!, PoeOut = null!; internal Poe.Result? PoeRes;
        private Control PoeTab()
        {
            PoeBudget = new NumericUpDown { Name = "poe-budget", Minimum = 0, Maximum = 6000, Value = 370, Increment = 10, Width = 130, FormatString = "0" };
            PoePorts = new NumericUpDown { Name = "poe-porte", Minimum = 0, Maximum = 96, Value = 24, Width = 110, FormatString = "0" };
            PoeStd = Ui.Combo(220, Poe.PortStd.Select(x => (object)x), 1); PoeStd.Name = "poe-standard";
            PoeDevices = new TextBox { Name = "poe-dispositivi", AcceptsReturn = true, Height = 130, MinWidth = 260, TextWrapping = TextWrapping.NoWrap, FontFamily = Ui.Mono,
                Text = "Access point Wi-Fi 6; 4; 4; 18\nTelecamera; 8; 3; 7\nTelefono VoIP; 10; 2; 4.5\nTelecamera PTZ; 1; 6; 45" };
            PoeOut = Out("poe-risultato", 230);
            var op = new OperationBar(_ctx, "poe", "calcolo PoE", progress: false) { Result = () => PoeRes == null ? null : Table("Calcolatore PoE", $"budget {PoeRes.Budget:0} W · porte {Poe.PortStd[PoeStd.SelectedIndex]}", new[] { "Dispositivo", "Q.tà", "Classe", "Standard", "Allocati W", "Consumo stimato W", "Verifica" },
                PoeRes.Rows.Select(r => new[] { r.d.Name, r.d.Qty.ToString(), r.d.Class.ToString(), Poe.Classes[r.d.Class].Std, F(r.alloc, "0.#"), F(r.cons, "0.#"), r.ok }),
                new[] { ("Budget", F(PoeRes.Budget, "0") + " W"), ("Allocati", F(PoeRes.Allocated, "0.#") + " W (" + F(PoeRes.UsedPct, "0") + "%)"), ("Consumo stimato", F(PoeRes.Consumed, "0.#") + " W"), ("Margine", PoeRes.Margin.ToString("0.#", It) + " W"), ("Porte PoE usate", PoeRes.Ports + " di " + (int)(PoePorts.Value ?? 0)) }, PoeRes.Notes) };
            void Calc()
            {
                var devs = new List<Poe.Device>(); var bad = new List<string>();
                foreach (var line in (PoeDevices.Text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
                {
                    var p = line.Split(';').Select(x => x.Trim()).ToArray();
                    if (p.Length < 3 || !int.TryParse(p[1], out var q) || !int.TryParse(p[2], out var cl) || cl < 0 || cl > 8) { bad.Add(line); continue; }
                    double w = p.Length > 3 && double.TryParse(p[3].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var ww) ? ww : 0;
                    devs.Add(new Poe.Device { Name = p[0], Qty = q, Class = cl, Watts = w });
                }
                PoeRes = Poe.Compute((double)(PoeBudget.Value ?? 0), PoeStd.SelectedIndex, (int)(PoePorts.Value ?? 0), devs);
                PoeOut.Text = string.Join("\n", PoeRes.Rows.Select(r => $"{r.d.Name,-24} ×{r.d.Qty,-3} classe {r.d.Class} {Poe.Classes[r.d.Class].Std,-16} allocati {F(r.alloc, "0.#"),6} W  consumo {F(r.cons, "0.#"),6} W  {r.ok}"))
                    + $"\n\nTotale allocato {F(PoeRes.Allocated, "0.#")} W su {F(PoeRes.Budget, "0")} W ({F(PoeRes.UsedPct, "0")}%) · consumo stimato {F(PoeRes.Consumed, "0.#")} W · margine {PoeRes.Margin.ToString("0.#", It)} W\n" + string.Join("\n", PoeRes.Notes) + (bad.Count > 0 ? "\nRighe non valide: " + string.Join(" | ", bad) : "");
            }
            PoeDevices.TextChanged += (_, _) => Calc(); PoeBudget.ValueChanged += (_, _) => Calc(); PoePorts.ValueChanged += (_, _) => Calc(); PoeStd.SelectionChanged += (_, _) => Calc(); Calc();
            var classes = string.Join("  ·  ", Poe.Classes.Select(c => $"cl.{c.Num} {c.Pse:0.#} W ({c.Std})"));
            return new StackPanel { Children = { Note("Budget dello switch contro l'assorbimento dei dispositivi (allocazione per classe IEEE). Una riga per tipo: nome; quantità; classe 0-8; watt misurati o da scheda tecnica (facoltativo)."),
                Ui.Row(Ui.Label("Budget PoE switch (W)"), PoeBudget, Ui.Label("Porte PoE"), PoePorts, Ui.Label("Standard porte"), PoeStd), PoeDevices, Note(classes), op, PoeOut } };
        }

        /// <summary>Immagini di esempio (build MOCKUP): dati inventati per ogni scheda.</summary>
        internal void SampleForMockup(int tab)
        {
            Tabs.SelectedIndex = tab;
            switch (tab)
            {
                case 0: IpIn.Text = "2001:db8:4f2a:10::25/56"; break;
                case 1:
                    PortTargets.Text = "192.168.10.1-40"; PortAuth.IsChecked = true;
                    PortHits = new List<PortHit> {
                        new() { Ip = 0xC0A80A01, Port = 22, Ms = 1.2, Service = "ssh", Banner = "SSH-2.0-ROSSSH" }, new() { Ip = 0xC0A80A01, Port = 80, Ms = 1.1, Service = "http", Banner = "Server: router-web" },
                        new() { Ip = 0xC0A80A01, Port = 8291, Ms = 1.0, Service = "gestione" }, new() { Ip = 0xC0A80A02, Port = 23, Ms = 2.4, Service = "telnet", Banner = "negoziazione Telnet" },
                        new() { Ip = 0xC0A80A02, Port = 443, Ms = 2.2, Service = "https" }, new() { Ip = 0xC0A80A0A, Port = 9100, Ms = 3.1, Service = "Stampa di rete (RAW)" }, new() { Ip = 0xC0A80A14, Port = 445, Ms = 0.9, Service = "smb" }, new() { Ip = 0xC0A80A14, Port = 3389, Ms = 0.9, Service = "rdp" } };
                    foreach (var h in PortHits) h.Note = PortScan.Exposure(h.Port, h.Banner);
                    PortOut.Text = string.Join("\n", PortHits.Select(h => $"{h.IpText,-16} {h.Port,5}/tcp  {h.Service,-10} {h.Banner,-24} {h.Note}")) + "\n\n(dati inventati per l'immagine di esempio)"; break;
                case 2:
                    Offers = new List<DhcpOffer> { new() { Server = "192.168.10.1", Offered = "192.168.10.187", Mask = "255.255.255.0", Router = "192.168.10.1", Dns = "192.168.10.1", Domain = "ufficio.lan", LeaseS = 86400, Ms = 4 },
                        new() { Server = "192.168.0.1", Offered = "192.168.0.23", Mask = "255.255.255.0", Router = "192.168.0.1", Dns = "192.168.0.1", LeaseS = 7200, Ms = 11 } };
                    DhcpExpected.Text = "192.168.10.1"; DhcpDiag = Dhcp.Diagnose(Offers, "192.168.10.1");
                    DhcpOut.Text = string.Join("\n", Offers.Select(o => $"Server {o.Server,-15} offre {o.Offered,-15} /{o.Mask} gw {o.Router} DNS {o.Dns} {o.Domain}")) + "\n\n" + string.Join("\n", DhcpDiag) + "\n\n(dati inventati per l'immagine di esempio)"; break;
                case 3:
                    var rnd = new Random(4); DnsProbes.Clear();
                    foreach (var (sv, b) in new[] { ("192.168.10.1", 3.0), ("1.1.1.1", 11.0), ("8.8.8.8", 14.0), ("9.9.9.9", 19.0) }) foreach (var n in DnsAnalysis.DefaultNames) for (int k = 0; k < 3; k++)
                                DnsProbes.Add(new DnsProbe { Server = sv, Name = n, Ok = true, Ms = b + rnd.NextDouble() * b * (k == 0 ? 3 : 0.4), Answer = "203.0.113." + rnd.Next(1, 250), Rcode = "NOERROR" });
                    DnsStats = DnsAnalysis.Stats(DnsProbes, new[] { ("192.168.10.1", true) });
                    DnsOut.Text = string.Join("\n", DnsStats.Select(s => $"{s.Server,-16} risposte {s.Ok,3}  errori {s.Fail,2}  min {F(s.Min),6}  media {F(s.Avg),6}  p95 {F(s.P95),6}  max {F(s.Max),6} ms  {s.Note}")) + "\n\n(dati inventati per l'immagine di esempio)"; break;
                case 4:
                    WolMac.Text = "00:1E:C9:4A:7B:10"; var r2 = new Random(9); PingTargets.Clear();
                    foreach (var (h, b, loss) in new[] { ("192.168.10.1", 1.0, 0.0), ("192.168.10.2", 2.0, 0.0), ("192.168.10.30", 4.0, 0.08), ("192.168.10.55", 0.0, 1.0), ("1.1.1.1", 12.0, 0.0), ("8.8.8.8", 15.0, 0.01) })
                    { var t = new PingTarget { Host = h }; for (int k = 0; k < 120; k++) t.Add(r2.NextDouble() < loss ? -1 : b + r2.NextDouble() * b * 0.6, DateTime.Now); PingTargets.Add(t); }
                    PingHosts.Text = string.Join(", ", PingTargets.Select(t => t.Host));
                    PingOut.Text = string.Join("\n", PingTargets.Select(t => string.Join("  ", PRow(t).Select((c, i) => i == 0 ? c.PadRight(18) : c.PadLeft(i == 8 ? 13 : 7))))); break;
                case 5:
                    Neighbors = new List<Neighbor> { new() { Proto = "LLDP", SystemName = "SW-PIANO1", Chassis = "4C:5E:0C:11:22:33", Port = "ether7", PortDesc = "Ufficio 12", Mgmt = "192.168.10.2", Vlan = "PVID 30", Caps = "bridge/switch, router", SystemDesc = "switch 24 porte PoE", Duplex = "full duplex", Poe = "PoE (802.3) supportato" },
                        new() { Proto = "CDP", SystemName = "core-sw.cliente", Chassis = "core-sw.cliente", Port = "GigabitEthernet1/0/24", Mgmt = "10.0.0.2", Vlan = "VLAN nativa 10 · VLAN voce 20", Caps = "switch, IGMP", Platform = "switch 48 porte", Duplex = "full duplex" } };
                    LldpOut.Text = string.Join("\n\n", Neighbors.Select(n => $"{n.Proto}: {n.SystemName} ({n.Chassis})\n  porta {n.Port} {n.PortDesc}\n  IP gestione {n.Mgmt} · {n.Vlan} · {n.Caps} {n.Duplex} {n.Poe}\n  {n.Platform} {n.SystemDesc}".TrimEnd())) + "\n\n(dati inventati per l'immagine di esempio)"; break;
                case 6:
                    BkHost.Text = "192.168.10.1"; BkProfile.SelectedIndex = 0;
                    Backups.Add(("192.168.10.1", ConfigBackup.Profiles[0].Name, "192.168.10.1_2026-12-01_151022.rsc", "184 righe, 7.9 KB", DateTime.Now));
                    BkOut.Text = "Salvato: …\\iSINAPSi-networKING-Dati\\Lavorazioni\\2026-12-01_ACME\\Backup configurazioni\\192.168.10.1_2026-12-01_151022.rsc\nServer SSH-2.0-ROSSSH\n\n# 2026-12-01 15:10:22 by RouterOS 7.16\n/interface bridge add name=bridge-lan\n/interface vlan add interface=bridge-lan name=vlan30 vlan-id=30\n/ip address add address=192.168.10.1/24 interface=bridge-lan\n/ip dhcp-server network add address=192.168.10.0/24 dns-server=192.168.10.1 gateway=192.168.10.1\n/system identity set name=router-ufficio\n/user add name=tecnico group=full password=«oscurato»\n\n(dati inventati per l'immagine di esempio)"; break;
                case 7: PoeBudget.Value = 240; break;
            }
        }
    }
}
