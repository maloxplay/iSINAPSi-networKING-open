// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using ISinapsiNetworking.UI;
using ISinapsiNetworking.Report;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// Modulo 4 (base in 0.1) - Diagnostica: ping continuo con grafico, traceroute in stile MTR (System.Net.NetworkInformation.Ping
    /// con TTL crescente, nessun pacchetto raw), risoluzione DNS, test porta TCP, test HTTP(S) con scadenza del certificato TLS.
    /// </summary>
    internal sealed class DiagnosticsModule : INkModule
    {
        public string Id => "diagnostica";
        public string Title => "Diagnostica";
        public int Order => 4;
        private NkContext _ctx = null!;
        private TabControl _tabs = null!;
        private TextBox _pingHost = null!, _mtrHost = null!, _toolHost = null!, _pingOut = null!, _mtrOut = null!, _toolOut = null!;
        private PingGraph _graph = null!;
        private TextBlock _pingStats = null!;
        private CancellationTokenSource? _pingCts, _mtrCts;
        private NumericUpDown _interval = null!, _size = null!;
        private CheckBox _df = null!, _dnsDo = null!;
        private OperationBar _opPing = null!, _opMtr = null!, _opTool = null!, _opDns = null!;
        private NumericUpDown _pingCount = null!, _mtrRounds = null!;
        private string _pingStatsText = "", _toolWhat = "", _dnsWhat = "";
        private List<List<string>> _mtrTable = new List<List<string>>();
        private DateTime _pingStarted, _mtrStarted, _toolStarted, _dnsStarted;

        private static SimpleReport? TextReport(string title, string sub, TextBox box, DateTime when, params (string, string)[] rows)
        {
            var lines = (box.Text ?? "").Replace("\r", "").Split('\n').Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) return null;
            return new SimpleReport { Title = title, Subtitle = sub, Created = when == default ? DateTime.Now : when, Rows = rows.ToList(), Details = lines };
        }

        /// <summary>Operazione breve con barra indeterminata dichiarata e tempo fissato alla fine.</summary>
        private static async Task Timed(OperationBar op, string phase, Func<Task> work)
        {
            op.Start(phase, indeterminate: true);
            try { await work(); op.Finish(phase + ": completato"); }
            catch (Exception ex) { op.Finish(phase + ": " + ex.Message, ok: false); }
        }
        private TextBox _dnsName = null!, _dnsCustom = null!, _dnsOut = null!;
        private ComboBox _dnsType = null!, _dnsServer = null!;

        private static List<IPAddress> SystemDns() => NetInfo.All().Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => (IEnumerable<IPAddress>?)NetInfo.Props(n)?.DnsAddresses ?? Array.Empty<IPAddress>())
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork || (a.AddressFamily == AddressFamily.InterNetworkV6 && !a.IsIPv6SiteLocal)).Distinct().ToList();

        private IPAddress? DnsTarget()
        {
            switch (_dnsServer.SelectedIndex)
            {
                case 0: return SystemDns().FirstOrDefault();
                case 1: return IPAddress.Parse("1.1.1.1");
                case 2: return IPAddress.Parse("8.8.8.8");
                case 3: return IPAddress.Parse("9.9.9.9");
                default: return IPAddress.TryParse((_dnsCustom.Text ?? "").Trim(), out var ip) ? ip : null;
            }
        }

        private async Task DnsQuery()
        {
            _dnsOut.Text = "";
            var srv = DnsTarget(); if (srv == null) { Append(_dnsOut, "Server DNS non valido o non disponibile."); return; }
            var type = _dnsType.SelectedItem?.ToString() ?? "A"; var name = (_dnsName.Text ?? "").Trim();
            try
            {
                var r = await Net.DnsWire.QueryAsync(srv, name, Net.DnsWire.TypeCode(type), _dnsDo.IsChecked == true, false, CancellationToken.None);
                Append(_dnsOut, Net.DnsWire.Format(r, name, type, _dnsDo.IsChecked == true));
                if (_dnsDo.IsChecked == true) Append(_dnsOut, "DNSSEC: " + Net.DnsWire.DnssecVerdict(r, r.Rcode == 2 ? await Net.DnsWire.QueryAsync(srv, name, Net.DnsWire.TypeCode(type), true, true, CancellationToken.None) : null));
            }
            catch (Exception ex) { Append(_dnsOut, "Interrogazione non riuscita: " + ex.Message); }
        }

        private async Task DnsCompare()
        {
            _dnsOut.Text = "";
            var type = _dnsType.SelectedItem?.ToString() ?? "A"; var name = (_dnsName.Text ?? "").Trim();
            var servers = SystemDns().Take(2).Select(a => (a, "sistema")).Concat(new[] { (IPAddress.Parse("1.1.1.1"), "Cloudflare"), (IPAddress.Parse("8.8.8.8"), "Google"), (IPAddress.Parse("9.9.9.9"), "Quad9") }).ToList();
            Append(_dnsOut, $"Confronto {name} {type} su {servers.Count} resolver");
            var results = await Task.WhenAll(servers.Select(async s =>
            {
                try { var r = await Net.DnsWire.QueryAsync(s.Item1, name, Net.DnsWire.TypeCode(type), true, false, CancellationToken.None); return (s: s, r: (Net.DnsResponse?)r, err: (string?)null); }
                catch (Exception ex) { return (s: s, r: (Net.DnsResponse?)null, err: (string?)ex.Message); }
            }));
            foreach (var (s, r, err) in results)
            {
                if (r == null) { Append(_dnsOut, $"{s.Item1,-16} {s.Item2,-11} errore: {err}"); continue; }
                var ans = string.Join(", ", r.Answers.Where(a => a.TypeCode != 46).Select(a => a.Data).OrderBy(x => x));
                Append(_dnsOut, $"{s.Item1,-16} {s.Item2,-11} {r.RcodeText,-9} {r.Ms,5:0} ms  AD={(r.AuthenticData ? 1 : 0)}  {(ans.Length > 0 ? ans : "(nessuna risposta)")}");
            }
            var distinct = results.Where(x => x.r != null).Select(x => string.Join(",", x.r!.Answers.Where(a => a.TypeCode != 46 && a.TypeCode != 5).Select(a => a.Data).OrderBy(d => d))).Distinct().Count();
            Append(_dnsOut, distinct <= 1 ? "✓ Risposte coerenti fra i resolver." : "⚠ Risposte diverse: normale per CDN e bilanciamento geografico, sospetto se il DNS di sistema devia da tutti gli altri (filtri, DNS hijacking).");
        }

        private async Task DnssecCheck()
        {
            _dnsOut.Text = "";
            var srv = DnsTarget(); if (srv == null) { Append(_dnsOut, "Server DNS non valido o non disponibile."); return; }
            var name = (_dnsName.Text ?? "").Trim().TrimEnd('.');
            try
            {
                var a = await Net.DnsWire.QueryAsync(srv, name, 1, true, false, CancellationToken.None);
                Net.DnsResponse? cd = a.Rcode == 2 ? await Net.DnsWire.QueryAsync(srv, name, 1, true, true, CancellationToken.None) : null;
                Append(_dnsOut, $"Verifica DNSSEC di {name} tramite {srv}");
                Append(_dnsOut, Net.DnsWire.DnssecVerdict(a, cd));
                var apex = name;
                var soa = await Net.DnsWire.QueryAsync(srv, name, 6, true, true, CancellationToken.None);
                var zone = soa.Answers.FirstOrDefault(x => x.TypeCode == 6)?.Name ?? soa.Authority.FirstOrDefault(x => x.TypeCode == 6)?.Name;
                if (zone != null) apex = zone.TrimEnd('.');
                Append(_dnsOut, "Zona: " + apex);
                var ds = await Net.DnsWire.QueryAsync(srv, apex, 43, true, true, CancellationToken.None);
                var dsr = ds.Answers.Where(x => x.TypeCode == 43).ToList();
                Append(_dnsOut, dsr.Count > 0 ? $"DS nella zona padre ({dsr.Count}):" : "Nessun DS nella zona padre: la catena di fiducia non arriva a questa zona.");
                foreach (var d in dsr) Append(_dnsOut, "  " + d.Data);
                var keys = await Net.DnsWire.QueryAsync(srv, apex, 48, true, true, CancellationToken.None);
                var kr = keys.Answers.Where(x => x.TypeCode == 48).ToList();
                Append(_dnsOut, kr.Count > 0 ? $"DNSKEY ({kr.Count}):" : "Nessun DNSKEY.");
                foreach (var k in kr) Append(_dnsOut, "  " + k.Data);
                foreach (var sig in a.Answers.Concat(keys.Answers).Where(x => x.TypeCode == 46)) Append(_dnsOut, "  RRSIG " + sig.Data);
            }
            catch (Exception ex) { Append(_dnsOut, "Verifica non riuscita: " + ex.Message); }
        }

        private async Task MailRecords()
        {
            _dnsOut.Text = "";
            var srv = DnsTarget(); if (srv == null) { Append(_dnsOut, "Server DNS non valido o non disponibile."); return; }
            var name = (_dnsName.Text ?? "").Trim().TrimEnd('.');
            foreach (var (n, t, what) in new[] { (name, (ushort)15, "MX"), (name, (ushort)16, "TXT (SPF: v=spf1)"), ("_dmarc." + name, (ushort)16, "DMARC"), ("_mta-sts." + name, (ushort)16, "MTA-STS"), (name, (ushort)257, "CAA") })
            {
                try
                {
                    var r = await Net.DnsWire.QueryAsync(srv, n, t, false, false, CancellationToken.None);
                    var rows = r.Answers.Where(a => a.TypeCode == t).Select(a => a.Data).ToList();
                    if (t == 16 && what.StartsWith("TXT")) rows = rows.Where(x => x.Contains("v=spf1")).ToList();
                    Append(_dnsOut, $"{what,-18} {(rows.Count > 0 ? string.Join("\n                   ", rows) : "— assente")}");
                }
                catch (Exception ex) { Append(_dnsOut, $"{what,-18} errore: {ex.Message}"); }
            }
            Append(_dnsOut, "DKIM: serve il selettore (es. selettore._domainkey." + name + ", tipo TXT).");
        }

        public void Initialize(NkContext ctx)
        {
            _ctx = ctx;
            ctx.DeviceActions.Add(new DeviceAction { Group = "Diagnostica", Text = "Ping continuo", Run = h => { ctx.Navigate(Id); _tabs.SelectedIndex = 0; _pingHost.Text = h.IpText; StartPing(); } });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Diagnostica", Text = "Traceroute (MTR)", Run = h => { ctx.Navigate(Id); _tabs.SelectedIndex = 1; _mtrHost.Text = h.IpText; StartMtr(); } });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Diagnostica", Text = "Test HTTP/TLS", When = h => h.Open.Any(o => o.port == 443 || o.port == 80 || o.port == 8443), Run = h => { ctx.Navigate(Id); _tabs.SelectedIndex = 2; var https = h.Open.Any(o => o.port == 443); _toolHost.Text = (https ? "https://" : "http://") + h.IpText + "/"; _ = HttpTest(); } });
        }

        public Control CreateView()
        {
            _tabs = new TabControl { Margin = new Thickness(12) };
            // --- Ping continuo
            _pingHost = Ui.Input("8.8.8.8", 220, "IP o nome");
            _interval = new NumericUpDown { Minimum = 200, Maximum = 10000, Value = 1000, Increment = 100, Width = 140, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            _size = new NumericUpDown { Minimum = 0, Maximum = 65500, Value = 32, Width = 140, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            _df = Ui.Check("Non frammentare (test MTU)");
            _graph = new PingGraph { Height = 180, Margin = new Thickness(0, 4, 0, 6) };
            _pingStats = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = Ui.Lime, FontFamily = Ui.Mono, Margin = new Thickness(0, 0, 0, 6) };
            _pingOut = Ui.Output();
            _pingCount = new NumericUpDown { Minimum = 0, Maximum = 100000, Value = 0, Width = 120, FormatString = "0", Margin = new Thickness(0, 0, 8, 6), Name = "diag-ping-numero" };
            ToolTip.SetTip(_pingCount, "Numero di ping: 0 = continuo finché non si preme Ferma (avanzamento indeterminato).");
            _opPing = new OperationBar(_ctx, "ping", "ping continuo") { Result = () => TextReport("Ping", (_pingHost.Text ?? "") + " · " + _pingStarted.ToString("dd/MM/yyyy HH:mm"), _pingOut, _pingStarted, ("Destinazione", _pingHost.Text ?? ""), ("Statistiche", _pingStatsText)) }; _opPing.Cancel = () => _pingCts?.Cancel(); _opPing.ShowStopButton = false;
            var pingTop = new StackPanel { Children = { Ui.Row(Ui.Label("Destinazione"), _pingHost, Ui.Label("Intervallo ms"), _interval, Ui.Label("Byte"), _size, Ui.Label("Numero (0 = continuo)"), _pingCount, _df,
                Ui.Btn("▶ Avvia", StartPing, true), Ui.Btn("■ Ferma", () => _pingCts?.Cancel())), _opPing, _graph, _pingStats } };
            _tabs.Items.Add(new TabItem { Header = "Ping continuo", Content = Dock(pingTop, _pingOut) });
            // --- MTR
            _mtrHost = Ui.Input("8.8.8.8", 220, "IP o nome");
            _mtrOut = Ui.Output();
            _mtrRounds = new NumericUpDown { Minimum = 0, Maximum = 10000, Value = 10, Width = 120, FormatString = "0", Margin = new Thickness(0, 0, 8, 6), Name = "diag-mtr-giri" };
            ToolTip.SetTip(_mtrRounds, "Giri: 0 = continuo finché non si preme Ferma (avanzamento indeterminato).");
            _opMtr = new OperationBar(_ctx, "mtr", "traceroute MTR") { Result = () => _mtrTable.Count == 0 ? null : new SimpleReport { Title = "Traceroute (MTR)", Subtitle = (_mtrHost.Text ?? "") + " · " + _mtrStarted.ToString("dd/MM/yyyy HH:mm"), Created = _mtrStarted,
                Rows = new List<(string, string)> { ("Destinazione", _mtrHost.Text ?? "") }, Columns = new List<string> { "#", "Indirizzo", "Nome", "Persi %", "Inviati", "Ultimo ms", "Media ms", "Min ms", "Max ms" }, Table = _mtrTable.Select(r => r.ToList()).ToList(),
                Notes = "Perdite solo su salti intermedi (e non sulla destinazione) di solito indicano router che limitano le risposte ICMP, non un guasto." } }; _opMtr.Cancel = () => _mtrCts?.Cancel(); _opMtr.ShowStopButton = false;
            var mtrTop = new StackPanel { Children = { Ui.Row(Ui.Label("Destinazione"), _mtrHost, Ui.Label("Giri (0 = continuo)"), _mtrRounds, Ui.Btn("▶ Avvia", StartMtr, true), Ui.Btn("■ Ferma", () => _mtrCts?.Cancel()),
                Ui.Label("Ripete il percorso ogni 2 s: perdite e latenze per salto. I router che non rispondono all'ICMP compaiono come \"*\".", true)), _opMtr } };
            _tabs.Items.Add(new TabItem { Header = "Traceroute (MTR)", Content = Dock(mtrTop, _mtrOut) });
            // --- Strumenti
            _toolHost = Ui.Input("https://www.example.com/", 320, "nome, IP o URL");
            var port = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = 443, Width = 130, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            _toolOut = Ui.Output();
            _opTool = new OperationBar(_ctx, "test-rete", "test DNS/porta/HTTP") { Result = () => TextReport("Test " + _toolWhat, (_toolHost.Text ?? "") + " · " + _toolStarted.ToString("dd/MM/yyyy HH:mm"), _toolOut, _toolStarted, ("Destinazione", _toolHost.Text ?? ""), ("Test", _toolWhat)) };
            Task Tool(string what, Func<Task> f) { _toolWhat = what; _toolStarted = DateTime.Now; return Timed(_opTool, what, f); }
            var toolTop = new StackPanel { Children = {
                Ui.Row(Ui.Label("Destinazione"), _toolHost, Ui.Btn("Risolvi DNS", () => _ = Tool("risoluzione DNS", DnsLookup)), Ui.Label("Porta"), port, Ui.Btn("Test porta TCP", () => _ = Tool("porta TCP " + (int)(port.Value ?? 443), () => TcpTest((int)(port.Value ?? 443)))), Ui.Btn("Test HTTP(S) e certificato", () => _ = Tool("HTTP(S) e certificato", HttpTest), true)), _opTool,
                Ui.Label("Record di ogni tipo e DNSSEC nella scheda «DNS e DNSSEC»; speed test Internet e LAN nel modulo «Speed test».", true) } };
            _tabs.Items.Add(new TabItem { Header = "DNS, porte, HTTP/TLS", Content = Dock(toolTop, _toolOut) });
            // --- DNS completo e DNSSEC (alpha4): client DNS proprio, nessuna libreria esterna
            _dnsName = Ui.Input("example.com", 260, "nome o IP (per PTR)"); _dnsName.Name = "dns-nome";
            _dnsType = Ui.Combo(110, Net.DnsWire.Types.Select(t => (object)t.name), 0); _dnsType.Name = "dns-tipo";
            _dnsServer = Ui.Combo(230, new object[] { "DNS di sistema", "1.1.1.1 (Cloudflare)", "8.8.8.8 (Google)", "9.9.9.9 (Quad9)", "altro…" }, 1); _dnsServer.Name = "dns-server";
            _dnsCustom = Ui.Input("", 150, "IP del server DNS"); _dnsCustom.Name = "dns-server-altro";
            _dnsDo = Ui.Check("DNSSEC (bit DO, mostra RRSIG)", true); _dnsDo.Name = "dns-do";
            _dnsOut = Ui.Output(); _dnsOut.Name = "dns-uscita";
            _opDns = new OperationBar(_ctx, "dns", "interrogazione DNS") { Result = () => TextReport("DNS e DNSSEC", (_dnsName.Text ?? "") + " · " + _dnsWhat + " · " + _dnsStarted.ToString("dd/MM/yyyy HH:mm"), _dnsOut, _dnsStarted, ("Nome", _dnsName.Text ?? ""), ("Operazione", _dnsWhat), ("Server", _dnsServer.SelectedItem?.ToString() ?? "")) };
            Task Dns(string what, Func<Task> f) { _dnsWhat = what; _dnsStarted = DateTime.Now; return Timed(_opDns, what, f); }
            var dnsTop = new StackPanel { Children = {
                Ui.Row(Ui.Label("Nome"), _dnsName, Ui.Label("Tipo"), _dnsType, Ui.Label("Server"), _dnsServer, _dnsCustom, _dnsDo),
                Ui.Row(Ui.Btn("Interroga", () => _ = Dns("interrogazione", DnsQuery), true), Ui.Btn("Confronta resolver", () => _ = Dns("confronto resolver", DnsCompare)), Ui.Btn("Verifica DNSSEC", () => _ = Dns("verifica DNSSEC", DnssecCheck)), Ui.Btn("Record di posta (MX, SPF, DMARC)", () => _ = Dns("record di posta", MailRecords))), _opDns,
                Ui.Label("UDP con passaggio a TCP se la risposta è troncata. DNSSEC: validazione eseguita dal resolver indicato (bit AD) e confronto con CD=1 per riconoscere le firme non valide; nessuna validazione crittografica locale.", true) } };
            _tabs.Items.Add(new TabItem { Header = "DNS e DNSSEC", Content = Dock(dnsTop, _dnsOut) });
            return _tabs;
        }

        private static DockPanel Dock(Control top, Control fill)
        {
            var d = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(top, Avalonia.Controls.Dock.Top); d.Children.Add(top); d.Children.Add(fill);
            return d;
        }

        private static void Append(TextBox box, string line)
        {
            var t = (box.Text ?? "") + line + "\n";
            if (t.Length > 200_000) t = t.Substring(t.Length - 150_000);
            box.Text = t; box.CaretIndex = t.Length;
        }

        internal void ShowSample(string host, IEnumerable<long> rtts, string log, string stats, string mtr)
        {
            _pingHost.Text = host; _mtrHost.Text = host; _graph.Clear(); foreach (var r in rtts) _graph.Add(r);
            _pingOut.Text = log; _pingStats.Text = stats; _pingStatsText = stats; _mtrOut.Text = mtr;
            _opPing.Start("ping continuo verso " + host + " (fino a Ferma)", true); _opMtr.Start("10 giri verso " + host); _opMtr.Finish("10 giri completati");
        }

        internal void Select(int tab) => _tabs.SelectedIndex = tab;
        internal void DnsSample(string name, string text) { _tabs.SelectedIndex = 3; _dnsName.Text = name; _dnsOut.Text = text; }

        private void StartPing()
        {
            _pingCts?.Cancel();
            var cts = _pingCts = new CancellationTokenSource();
            var host = (_pingHost.Text ?? "").Trim(); if (host.Length == 0) return;
            int interval = (int)(_interval.Value ?? 1000), size = (int)(_size.Value ?? 32); bool df = _df.IsChecked == true;
            int count = (int)(_pingCount.Value ?? 0);
            _graph.Clear(); _pingOut.Text = ""; _pingStatsText = ""; _pingStarted = DateTime.Now;
            _opPing.Start(count > 0 ? $"{count} ping verso {host}" : $"ping continuo verso {host} (fino a Ferma)", indeterminate: count == 0);
            int sent = 0, recv = 0; long min = long.MaxValue, max = 0, sum = 0; double jitter = 0; long last = -1;
            _ = Task.Run(async () =>
            {
                using var p = new Ping();
                var buf = new byte[size]; for (int i = 0; i < size; i++) buf[i] = (byte)('a' + i % 23);
                var opt = new PingOptions(128, df);
                while (!cts.IsCancellationRequested && (count == 0 || sent < count))
                {
                    var t0 = DateTime.Now; string line; long rtt = -1;
                    try
                    {
                        var r = await p.SendPingAsync(host, 2000, buf, opt);
                        sent++;
                        if (r.Status == IPStatus.Success)
                        {
                            recv++; rtt = r.RoundtripTime; min = Math.Min(min, rtt); max = Math.Max(max, rtt); sum += rtt;
                            if (last >= 0) jitter += (Math.Abs(rtt - last) - jitter) / 16.0; // RFC 3550 §6.4.1
                            last = rtt;
                            line = $"{t0:HH:mm:ss}  risposta da {r.Address}: byte={size} tempo={rtt} ms TTL={r.Options?.Ttl.ToString() ?? "?"}";
                        }
                        else line = $"{t0:HH:mm:ss}  {Status(r.Status)}" + (r.Status == IPStatus.PacketTooBig ? " (pacchetto troppo grande con DF: ridurre i byte)" : "");
                    }
                    catch (Exception ex) { sent++; line = $"{t0:HH:mm:ss}  errore: {(ex.InnerException ?? ex).Message}"; }
                    var stats = $"inviati {sent}  ricevuti {recv}  persi {(sent == 0 ? 0 : 100.0 * (sent - recv) / sent):0.#}%   min {(recv > 0 ? min : 0)}  media {(recv > 0 ? sum / recv : 0)}  max {max} ms   jitter {jitter:0.0} ms";
                    var rr = rtt;
                    var done = sent;
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => { _graph.Add(rr); Append(_pingOut, line); _pingStats.Text = stats; _pingStatsText = stats; if (count > 0 && _pingCts == cts) _opPing.Report(done * 100.0 / count, $"{done}/{count} ping"); });
                    if (count > 0 && sent >= count) break;
                    var wait = interval - (int)(DateTime.Now - t0).TotalMilliseconds;
                    try { if (wait > 0) await Task.Delay(wait, cts.Token); } catch (OperationCanceledException) { }
                }
                var stopped = cts.IsCancellationRequested;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_pingCts == cts) _opPing.Finish(stopped ? $"ping fermato dopo {sent} invii" : $"{sent} ping completati", true, stopped && count > 0); });
            });
        }

        private static string Status(IPStatus s) => s switch
        {
            IPStatus.TimedOut => "tempo scaduto",
            IPStatus.DestinationHostUnreachable => "host di destinazione non raggiungibile",
            IPStatus.DestinationNetworkUnreachable => "rete di destinazione non raggiungibile",
            IPStatus.TtlExpired => "TTL scaduto in transito",
            IPStatus.PacketTooBig => "pacchetto troppo grande",
            _ => s.ToString(),
        };

        private sealed class Hop { public int N; public string Addr = "*"; public string Name = ""; public int Sent, Recv; public long Last = -1, Best = long.MaxValue, Worst, Sum; }

        private void StartMtr()
        {
            _mtrCts?.Cancel();
            var cts = _mtrCts = new CancellationTokenSource();
            var host = (_mtrHost.Text ?? "").Trim(); if (host.Length == 0) return;
            _mtrOut.Text = "Risoluzione...";
            int rounds = (int)(_mtrRounds.Value ?? 0); _mtrStarted = DateTime.Now; _mtrTable = new List<List<string>>();
            _opMtr.Start(rounds > 0 ? $"{rounds} giri verso {host}" : $"MTR continuo verso {host} (fino a Ferma)", indeterminate: rounds == 0);
            _ = Task.Run(async () =>
            {
                IPAddress target;
                try { target = IPAddress.TryParse(host, out var ip) ? ip : (await Dns.GetHostAddressesAsync(host)).First(a => a.AddressFamily == AddressFamily.InterNetwork); }
                catch (Exception ex) { Avalonia.Threading.Dispatcher.UIThread.Post(() => { _mtrOut.Text = "Nome non risolto: " + ex.Message; if (_mtrCts == cts) _opMtr.Finish("nome non risolto", ok: false); }); return; }
                var hops = new List<Hop>();
                int maxTtl = 30, round = 0;
                using var p = new Ping();
                var buf = new byte[32];
                while (!cts.IsCancellationRequested && (rounds == 0 || round < rounds))
                {
                    round++;
                    for (int ttl = 1; ttl <= maxTtl && !cts.IsCancellationRequested; ttl++)
                    {
                        if (hops.Count < ttl) hops.Add(new Hop { N = ttl });
                        var h = hops[ttl - 1];
                        h.Sent++;
                        try
                        {
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            var r = await p.SendPingAsync(target, 1500, buf, new PingOptions(ttl, true));
                            sw.Stop();
                            if (r.Status == IPStatus.Success || r.Status == IPStatus.TtlExpired)
                            {
                                // Per le risposte TtlExpired RoundtripTime vale 0 su alcune piattaforme: si usa il cronometro.
                                var rtt = r.Status == IPStatus.Success && r.RoundtripTime > 0 ? r.RoundtripTime : sw.ElapsedMilliseconds;
                                h.Recv++; h.Last = rtt; h.Best = Math.Min(h.Best, rtt); h.Worst = Math.Max(h.Worst, rtt); h.Sum += rtt;
                                var a = r.Address.ToString();
                                if (h.Addr != a) { h.Addr = a; h.Name = ""; var hh = h; _ = Dns.GetHostEntryAsync(r.Address).ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) hh.Name = t.Result.HostName; }); }
                                if (r.Status == IPStatus.Success) { maxTtl = ttl; if (hops.Count > ttl) hops.RemoveRange(ttl, hops.Count - ttl); break; }
                            }
                        }
                        catch { }
                    }
                    var sb = new StringBuilder();
                    sb.AppendLine($"Destinazione {host} ({target})   giro {round}   {DateTime.Now:HH:mm:ss}");
                    sb.AppendLine($"{"#",3}  {"Indirizzo",-16} {"Nome",-34} {"Persi%",7} {"Inv",5} {"Ult",6} {"Media",6} {"Min",6} {"Max",6}");
                    foreach (var h in hops)
                        sb.AppendLine($"{h.N,3}  {h.Addr,-16} {Trunc(h.Name, 34),-34} {(h.Sent == 0 ? 0 : 100.0 * (h.Sent - h.Recv) / h.Sent),7:0.0} {h.Sent,5} {(h.Last >= 0 ? h.Last.ToString() : "-"),6} {(h.Recv > 0 ? (h.Sum / h.Recv).ToString() : "-"),6} {(h.Recv > 0 ? h.Best.ToString() : "-"),6} {(h.Recv > 0 ? h.Worst.ToString() : "-"),6}");
                    sb.AppendLine("Perdite solo su salti intermedi (e non sulla destinazione) di solito indicano router che limitano le risposte ICMP, non un guasto.");
                    var text = sb.ToString();
                    var table = hops.Select(h => new List<string> { h.N.ToString(), h.Addr, h.Name, (h.Sent == 0 ? 0 : 100.0 * (h.Sent - h.Recv) / h.Sent).ToString("0.0"), h.Sent.ToString(), h.Last >= 0 ? h.Last.ToString() : "-", h.Recv > 0 ? (h.Sum / h.Recv).ToString() : "-", h.Recv > 0 ? h.Best.ToString() : "-", h.Recv > 0 ? h.Worst.ToString() : "-" }).ToList();
                    var rr = round;
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_mtrCts != cts) return; _mtrOut.Text = text; _mtrTable = table; if (rounds > 0) _opMtr.Report(rr * 100.0 / rounds, $"giro {rr}/{rounds}"); else _opMtr.Phase($"giro {rr}"); });
                    if (rounds > 0 && round >= rounds) break;
                    try { await Task.Delay(2000, cts.Token); } catch (OperationCanceledException) { }
                }
                var stopped = cts.IsCancellationRequested; var total = round;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_mtrCts == cts) _opMtr.Finish(stopped ? $"MTR fermato dopo {total} giri" : $"{total} giri completati", true, stopped && rounds > 0); });
            });
        }

        private static string Trunc(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "…";

        private string HostPart()
        {
            var t = (_toolHost.Text ?? "").Trim();
            return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Host.Length > 0 ? u.Host : t.Split('/')[0];
        }

        private async Task DnsLookup()
        {
            var h = HostPart(); _toolOut.Text = "";
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (IPAddress.TryParse(h, out var ip)) { var e = await Dns.GetHostEntryAsync(ip); Append(_toolOut, $"PTR {ip} → {e.HostName}   ({sw.ElapsedMilliseconds} ms)"); }
                else foreach (var a in await Dns.GetHostAddressesAsync(h)) Append(_toolOut, $"{(a.AddressFamily == AddressFamily.InterNetworkV6 ? "AAAA" : "A   ")} {h} → {a}   ({sw.ElapsedMilliseconds} ms)");
                Append(_toolOut, "(risolutore di sistema; DNS server: " + string.Join(", ", NetInfo.All().Where(n => n.OperationalStatus == OperationalStatus.Up).SelectMany(n => (IEnumerable<System.Net.IPAddress>?)NetInfo.Props(n)?.DnsAddresses ?? System.Array.Empty<System.Net.IPAddress>()).Distinct().Take(4)) + ")");
            }
            catch (Exception ex) { Append(_toolOut, "Risoluzione non riuscita: " + ex.Message); }
        }

        private async Task TcpTest(int port)
        {
            var h = HostPart();
            using var c = new TcpClient();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var cts = new CancellationTokenSource(4000);
                await c.ConnectAsync(h, port, cts.Token);
                Append(_toolOut, $"TCP {h}:{port} APERTA ({sw.ElapsedMilliseconds} ms) da {c.Client.LocalEndPoint}");
            }
            catch (OperationCanceledException) { Append(_toolOut, $"TCP {h}:{port} nessuna risposta in 4 s (filtrata da un firewall?)"); }
            catch (SocketException ex) { Append(_toolOut, $"TCP {h}:{port} {(ex.SocketErrorCode == SocketError.ConnectionRefused ? "CHIUSA (connessione rifiutata)" : ex.Message)}"); }
        }

        private async Task HttpTest()
        {
            var t = (_toolHost.Text ?? "").Trim();
            if (!t.Contains("://")) t = "https://" + t;
            if (!Uri.TryCreate(t, UriKind.Absolute, out var uri)) { Append(_toolOut, "URL non valido."); return; }
            X509Certificate2? cert = null; SslPolicyErrors errs = SslPolicyErrors.None; string proto = "";
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(6),
                SslOptions = new SslClientAuthenticationOptions
                {
                    // Solo lettura del certificato per il report: si accetta anche se non valido (apparati con certificato autofirmato), segnalandolo.
                    RemoteCertificateValidationCallback = (s, c, ch, e) => { if (c != null) cert = new X509Certificate2(c); errs = e; if (s is SslStream ss) proto = ss.SslProtocol.ToString(); return true; },
                },
            };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"{Brand.Slug}/{Brand.Version}");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var r = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                Append(_toolOut, $"{uri}  →  HTTP {(int)r.StatusCode} {r.ReasonPhrase}  ({sw.ElapsedMilliseconds} ms, HTTP/{r.Version})");
                foreach (var hname in new[] { "Server", "Location", "Content-Type", "Strict-Transport-Security", "X-Powered-By" })
                    if (r.Headers.TryGetValues(hname, out var v) || r.Content.Headers.TryGetValues(hname, out v)) Append(_toolOut, $"  {hname}: {string.Join(", ", v)}");
            }
            catch (Exception ex) { Append(_toolOut, $"{uri}  →  errore: {(ex.InnerException ?? ex).Message}"); }
            if (cert != null)
            {
                var days = (cert.NotAfter - DateTime.Now).TotalDays;
                Append(_toolOut, $"  Certificato: {cert.Subject}");
                Append(_toolOut, $"  Emesso da:   {cert.Issuer}");
                Append(_toolOut, $"  Validità:    {cert.NotBefore:dd/MM/yyyy} - {cert.NotAfter:dd/MM/yyyy}  ({(days < 0 ? "SCADUTO" : $"scade tra {days:0} giorni")}){(days >= 0 && days < 30 ? "  ATTENZIONE: in scadenza" : "")}");
                var san = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
                if (san != null) Append(_toolOut, "  Nomi (SAN):  " + string.Join(", ", san.EnumerateDnsNames().Take(12)));
                Append(_toolOut, $"  Impronta SHA-256: {cert.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256)}");
                if (proto.Length > 0) Append(_toolOut, "  Protocollo:  " + proto);
                Append(_toolOut, errs == SslPolicyErrors.None ? "  Verifica: valido per il sistema" : $"  Verifica: NON valido per il sistema ({errs})");
            }
        }
    }
}
