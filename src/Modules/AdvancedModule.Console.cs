// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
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
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    internal sealed partial class AdvancedModule
    {
        // ============================================================== 6. console interna
        internal NkConsole Con = new(); internal TextBox ConOut = null!, ConIn = null!; internal OperationBar ConOp = null!; internal MatrixRain Rain = null!; internal Grid ConArea = null!;
        private CancellationTokenSource? _conCts, _morseCts; internal bool ConBusy;
        /// <summary>Solo test: sostituisce l'attivazione/disattivazione della scheda per il Morse.</summary>
        internal Func<string, bool, Task<(bool ok, string output)>>? MorseSetAdminOverride; internal Func<int, CancellationToken, Task>? MorseDelayOverride; internal bool MorseSkipConfirm;

        private Control ConsoleTab()
        {
            ConOut = Ui.Output(); ConOut.Name = "console-uscita"; ConOut.Height = 380; ConOut.MinHeight = 160; ConOut.IsTabStop = false; ConOut.TextWrapping = TextWrapping.Wrap;
            ConOut.Foreground = new SolidColorBrush(Color.Parse("#B0FF00")); ConOut.Background = new SolidColorBrush(Color.Parse("#050A07"));
            ConOut.Text = "networKING console — scrivere «help» per l'elenco dei comandi.\n";
            ConIn = new TextBox { Name = "console-ingresso", FontFamily = Ui.Mono, FontSize = Ui.Fs(13), PlaceholderText = "comando (es. ping 192.168.1.1)", AcceptsReturn = false, Margin = new Thickness(0, 6, 0, 6) };
            ConIn.AddHandler(InputElement.KeyDownEvent, OnConKey, RoutingStrategies.Tunnel);
            Rain = new MatrixRain { Name = "console-matrix", IsVisible = false };
            Rain.Closed += () => { ConIn.Focus(); };
            ConArea = new Grid { Name = "console-area" }; ConArea.Children.Add(ConOut); ConArea.Children.Add(Rain);
            ConOp = new OperationBar(_ctx, "console", "console") { Result = () => Con.Transcript.Count == 0 ? null : Rep("Console networKING", $"{Con.History.Count} comandi", new[] { "Ora", "Tipo", "Testo" },
                Con.Transcript.Select(t => new[] { t.at.ToString("HH:mm:ss"), t.kind, t.text }), new[] { ("Comandi", Con.History.Count.ToString()), ("Righe", Con.Transcript.Count.ToString()) },
                notes: new[] { "Trascrizione della sessione della console (comandi e risposte). Le community SNMP digitate non sono mai riportate." }) }; ConOp.Cancel = () => { _conCts?.Cancel(); _morseCts?.Cancel(); }; ConOp.ShowStopButton = false;
            var run = Ui.Btn("Esegui", () => _ = Submit(), true); run.Name = "console-esegui";
            var stop = Ui.Btn("Interrompi (Esc)", () => { _conCts?.Cancel(); _morseCts?.Cancel(); }); stop.Name = "console-interrompi";
            return new StackPanel { Children = {
                Note("Console interna: scan, ping, dns, mtu, trace, snmp, poe, wol con aiuto («help»), storico (↑/↓), completamento (Tab). La trascrizione si esporta in CSV/HTML/PDF nella lavorazione attiva. Uso autorizzato: solo sulle reti del cliente."),
                ConArea, ConIn, Ui.Row(run, stop), ConOp } };
        }

        private void OnConKey(object? s, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Enter: e.Handled = true; _ = Submit(); break;
                case Key.Up: e.Handled = true; ConIn.Text = Con.Prev(); ConIn.CaretIndex = ConIn.Text?.Length ?? 0; break;
                case Key.Down: e.Handled = true; ConIn.Text = Con.Next(); ConIn.CaretIndex = ConIn.Text?.Length ?? 0; break;
                case Key.Tab: { var c = NkConsole.Complete(ConIn.Text ?? ""); if (c != null) { ConIn.Text = c; ConIn.CaretIndex = c.Length; } e.Handled = true; break; }
                case Key.Escape: e.Handled = true; if (Rain.IsVisible) Rain.Stop(); else { _conCts?.Cancel(); _morseCts?.Cancel(); } break;
            }
        }
        private async Task Submit() { var l = ConIn.Text ?? ""; ConIn.Text = ""; await Execute(l); }

        internal void Print(string text)
        {
            Post(() =>
            {
                Con.Output(text);
                var t = (ConOut.Text ?? "") + text.TrimEnd('\n') + "\n"; if (t.Length > 200_000) t = t[^150_000..];
                ConOut.Text = t; ConOut.CaretIndex = t.Length;
            });
        }

        /// <summary>Esegue una riga della console. Restituisce al termine (i comandi lunghi si interrompono con Esc).</summary>
        internal async Task Execute(string line, bool demo = false)
        {
            var a = NkConsole.Split(line); if (a.Count == 0) return;
            if (ConBusy && !demo) { Print("(un comando è in corso: Esc per interromperlo)"); return; }
            Con.Push(line); Post(() => { ConOut.Text += "> " + line.Trim() + "\n"; });
            var cmd = NkConsole.Find(a[0]); var args = a.Skip(1).ToList();
            if (cmd == null) { Print($"Comando sconosciuto: {a[0]}. Scrivere «help»."); return; }
            var joke = NkConsole.Joke(cmd.Name, args); if (joke != null) { Print(joke); return; }
            ConBusy = true; _conCts = new CancellationTokenSource(); var ct = _conCts.Token;
            try
            {
                switch (cmd.Name)
                {
                    case "help": Print(NkConsole.Help(args.FirstOrDefault())); break;
                    case "history": Print(string.Join("\n", Con.History.Select((h, i) => $"{i + 1,4}  {h}"))); break;
                    case "clear": Post(() => ConOut.Text = ""); break;
                    case "export": Print("Usare i pulsanti CSV / HTML / PDF sotto la console: la trascrizione viene salvata nella lavorazione attiva."); break;
                    case "ping": await CPing(args, ct, demo); break;
                    case "dns": await CDns(args, ct, demo); break;
                    case "scan": await CScan(args, ct); break;
                    case "mtu": await CMtu(args, ct); break;
                    case "trace": await CTrace(args, ct); break;
                    case "snmp": await CSnmp(args, ct); break;
                    case "poe": CPoe(args); break;
                    case "wol": CWol(args); break;
                    case "matrix": Post(() => Rain.Start()); Print("Wake up, Neo… (Esc o clic per uscire)"); break;
                    case "morse": await CMorse(args); break;
                }
            }
            catch (OperationCanceledException) { Print("(interrotto)"); }
            catch (Exception ex) { Print("errore: " + ex.Message); }
            finally { ConBusy = false; FileLog.Write("Console: " + line.Trim()); }
        }

        private async Task CPing(List<string> a, CancellationToken ct, bool demo)
        {
            if (a.Count == 0) { Print("uso: ping <host> [numero]"); return; }
            int n = a.Count > 1 && int.TryParse(a[1], out var k) ? Math.Clamp(k, 1, 1000) : 4;
            if (demo) { var d = new[] { 0.9, 1.1, 0.8, 1.0 }; foreach (var x in d.Take(n)) Print($"risposta da {a[0]}: {x.ToString("0.0", It)} ms"); Print($"inviati {n} · persi 0 (0%) · min 0,8 / media 1,0 / max 1,1 ms · jitter 0,1 ms"); return; }
            var ip = await Resolve(a[0], ct); var l = new List<double>();
            for (int i = 0; i < n; i++)
            {
                ct.ThrowIfCancellationRequested(); var t0 = DateTime.Now; double ms = await NetQualityRunner.PingOnce(ip, 1000, ct);
                l.Add(ms); Print(ms >= 0 ? $"risposta da {ip}: {ms.ToString("0.0", It)} ms" : $"{ip}: nessuna risposta");
                var w = 1000 - (int)(DateTime.Now - t0).TotalMilliseconds; if (i < n - 1 && w > 0) await Task.Delay(w, ct);
            }
            var ok = l.Where(x => x >= 0).ToList();
            Print($"inviati {n} · persi {n - ok.Count} ({100.0 * (n - ok.Count) / n:0.#}%)" + (ok.Count > 0 ? $" · min {ok.Min().ToString("0.0", It)} / media {ok.Average().ToString("0.0", It)} / max {ok.Max().ToString("0.0", It)} ms · jitter RFC 3550 {SpeedMath.Rfc3550(ok).ToString("0.0", It)} ms" : ""));
        }
        private async Task CDns(List<string> a, CancellationToken ct, bool demo)
        {
            if (a.Count == 0) { Print("uso: dns <nome> [tipo]"); return; }
            var type = a.Count > 1 ? a[1].ToUpperInvariant() : "A"; var code = ISinapsiNetworking.Net.DnsWire.TypeCode(type); if (code == 0) { Print("tipo non valido: " + type); return; }
            if (demo) { Print($"{a[0]} {type} via 192.168.1.1 · NOERROR · 12 ms\n  {a[0],-28} 300  A       93.184.216.34"); return; }
            var srv = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).SelectMany(n => n.GetIPProperties().DnsAddresses).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork) ?? IPAddress.Parse("1.1.1.1");
            var name = ISinapsiNetworking.Net.DnsWire.NormalizeName(a[0], code);
            var r = await ISinapsiNetworking.Net.DnsWire.QueryAsync(srv, name, code, false, false, ct, 3000);
            Print($"{name} {type} via {srv} · {r.RcodeText} · {r.Ms:0} ms" + (r.Answers.Count == 0 ? "\n  nessuna risposta" : "\n" + string.Join("\n", r.Answers.Select(x => "  " + x))));
        }
        private async Task CScan(List<string> a, CancellationToken ct)
        {
            if (a.Count == 0) { Print("uso: scan <rete/CIDR o intervallo>, es. scan 192.168.1.0/24"); return; }
            var t = IpRange.Expand(a[0]); if (t.Count == 0) { Print("intervallo non valido"); return; }
            if (t.Count > 1024) { Print("massimo 1024 indirizzi"); return; }
            var why = PortScan.OutsideReason(t, NetInfo.LocalSubnets().Select(x => x.subnet)); if (why != null) { Print(why); return; }
            ConOp.Start($"scan {a[0]}"); int done = 0; var alive = new System.Collections.Concurrent.ConcurrentBag<(uint ip, double ms)>();
            using var gate = new SemaphoreSlim(64);
            await Task.WhenAll(t.Select(async ip =>
            {
                await gate.WaitAsync(ct);
                try { var ms = await NetQualityRunner.PingOnce(Ipv4Subnet.ToIPAddress(ip), 700, ct); if (ms >= 0) alive.Add((ip, ms)); }
                finally { gate.Release(); var d = Interlocked.Increment(ref done); if (d % 16 == 0) Post(() => ConOp.Report(100.0 * d / t.Count, $"{d}/{t.Count}")); }
            }));
            var arp = _ctx.Os.Arp.ReadTable();
            var lines = alive.OrderBy(x => x.ip).Select(x => { var mac = arp != null && arp.TryGetValue(x.ip, out var m) ? m : ""; var v = mac.Length > 0 ? _ctx.Oui.Lookup(mac) : ""; return $"  {Ipv4Subnet.ToIp(x.ip),-16} {mac,-18} {x.ms.ToString("0", It),4} ms  {v}"; }).ToList();
            Print($"{alive.Count} dispositivi attivi su {t.Count} indirizzi\n" + string.Join("\n", lines) + "\n(i dispositivi che non rispondono al ping non compaiono: per la scansione completa usare «Dispositivi»)");
            ConOp.Finish($"scan: {alive.Count} attivi");
        }
        private async Task CMtu(List<string> a, CancellationToken ct)
        {
            if (a.Count == 0) { Print("uso: mtu <host> [massimo]"); return; }
            var ip = await Resolve(a[0], ct); int max = a.Count > 1 && int.TryParse(a[1], out var m) ? Math.Clamp(m, 576, 9000) : 1500;
            ConOp.Start("mtu " + a[0]);
            var r = await Task.Run(() => MtuProbe.SearchAsync(a[0], max, MtuProbe.PingProbe(ip), 2, (d, t, s) => Post(() => ConOp.Report(100.0 * d / Math.Max(1, t), s)), ct));
            Print(MtuProbe.Explain(r)); ConOp.Finish(r.Mtu > 0 ? "MTU " + r.Mtu : "mtu non determinata", r.Reachable);
        }
        private async Task CTrace(List<string> a, CancellationToken ct)
        {
            if (a.Count == 0) { Print("uso: trace <host> [giri]"); return; }
            var ip = await Resolve(a[0], ct); int n = a.Count > 1 && int.TryParse(a[1], out var k) ? Math.Clamp(k, 1, 100) : 3;
            var tr = new MtrTrace { Target = a[0], TargetIp = ip.ToString() }; var probe = MtrTrace.PingProbe(ip, 1200); ConOp.Start("trace " + a[0]);
            for (int i = 0; i < n; i++) { ct.ThrowIfCancellationRequested(); await Task.Run(() => tr.RoundAsync(probe, ct)); Post(() => ConOp.Report(100.0 * (i + 1) / n, $"giro {i + 1}/{n}")); }
            var w = new[] { 3, 16, 7, 9, 9 };
            Print(Pad(new[] { "#", "Indirizzo", "Persi %", "Media ms", "Jitter" }, w) + "\n" + string.Join("\n", tr.Hops.Select(h => Pad(new[] { h.N.ToString(), h.Addr, MtrTrace.F(h.LossPct, "0"), MtrTrace.F(h.Avg), MtrTrace.F(h.Jitter) }, w))) + "\n" + tr.Verdict());
            ConOp.Finish($"trace: {tr.Hops.Count} salti");
        }
        private async Task CSnmp(List<string> a, CancellationToken ct)
        {
            if (a.Count == 0 || !IPAddress.TryParse(a[0], out var ip)) { Print("uso: snmp <IP> [v1|v2c]"); return; }
            var (ok, community, _) = await Dialogs.Prompt(_ctx.MainWindow, "Community SNMP", $"Community di sola lettura di {ip} (non viene salvata):", true);
            if (!ok || community.Length == 0) { Print("(annullato)"); return; }
            var c = new Snmp.Client(new IPEndPoint(ip, 161), community, a.Count > 1 && a[1].Equals("v1", StringComparison.OrdinalIgnoreCase) ? 0 : 1); community = "";
            var s = await Snmp.ReadAsync(c, true, ct);
            Print($"{s.SysName} · {s.SysDescr}\n" + string.Join("\n", s.Ifaces.Select(f => $"  {f.Index,4} {f.Label,-22} {Snmp.Status(f.Oper),-10} {Snmp.Speed(f.Speed),-10} errori {f.InErrors + f.OutErrors}")) + (s.Poe.Count > 0 ? $"\n  PoE: {s.Poe.Count(p => p.Detection == 3)} porte erogano potenza su {s.Poe.Count}" : ""));
        }
        private void CPoe(List<string> a)
        {
            if (!NkConsole.TryPoe(a, out var budget, out var dev, out var err)) { Print(err); return; }
            var r = Poe.Compute(budget, 3, 0, dev);
            Print(string.Join("\n", r.Rows.Select(x => $"  {x.d.Qty} × classe {x.d.Class}: allocati {x.alloc.ToString("0.#", It)} W · {x.ok}")) + $"\n  totale allocato {r.Allocated.ToString("0.#", It)} W su {budget.ToString("0.#", It)} W\n  " + string.Join("\n  ", r.Notes));
        }
        private void CWol(List<string> a)
        {
            if (a.Count == 0) { Print("uso: wol <MAC> [broadcast]"); return; }
            var mac = WakeOnLan.ParseMac(a[0]); var tg = new List<IPAddress> { a.Count > 1 ? IPAddress.Parse(a[1]) : IPAddress.Broadcast };
            var sent = WakeOnLan.Send(WakeOnLan.BuildPacket(mac), tg, new[] { 9, 7 });
            Print($"magic packet per {WakeOnLan.FormatMac(mac)} inviato a {string.Join(", ", sent)}");
        }

        /// <summary>Easter egg: il LED della porta dello switch lampeggia il testo in Morse (scheda cablata attivata/disattivata). Scheda SEMPRE riattivata.</summary>
        private async Task CMorse(List<string> a)
        {
            var text = string.Join(" ", a); if (Morse.Normalize(text).Length == 0) { Print("uso: morse <testo>   (lettere, cifre e punteggiatura comune)"); return; }
            const int unit = 4000; var units = Morse.Units(text) + 2;
            Print($"{Morse.Normalize(text)}  →  {Morse.Code(text)}\nunità {unit / 1000} s (il collegamento impiega qualche secondo a risalire) · durata stimata {OperationBar.Mmss(TimeSpan.FromMilliseconds((double)units * unit))}");
            var wired = NicSelect.Read().Where(c => c.Up && !c.Wireless && !c.Virtual).ToList();
            var nic = MorseSetAdminOverride != null ? (wired.FirstOrDefault()?.Name ?? "Ethernet") : wired.FirstOrDefault(c => !c.BestRoute)?.Name ?? wired.FirstOrDefault()?.Name;
            if (nic == null) { Print("nessuna scheda cablata attiva: il Morse si «trasmette» solo con il LED della porta di uno switch."); return; }
            if (!MorseSkipConfirm && await Dialogs.Show(_ctx.MainWindow, $"La scheda «{nic}» verrà disattivata e riattivata per circa {OperationBar.Mmss(TimeSpan.FromMilliseconds((double)units * unit))}: la connessione su quella scheda si interrompe a intermittenza. Alla fine (o con Esc) la scheda viene SEMPRE riattivata.\n\nProcedere?", Title, yesNo: true, warning: true, defaultNo: true) != DlgResult.Yes) { Print("(annullato)"); return; }
            _morseCts = new CancellationTokenSource(); ConOp.Start($"Morse sulla scheda {nic}");
            var setAdmin = MorseSetAdminOverride ?? ((n, en) => _ctx.Os.Nic.SetAdminStateAsync(n, en));
            var bc = NicSelect.Read().FirstOrDefault(c => c.Name == nic);
            var (restored, error) = await Task.Run(() => Morse.BlinkAsync(nic, text, unit, setAdmin, (d, t, on, what) => Post(() => ConOp.Report(100.0 * d / Math.Max(1, t), (on ? "● " : "○ ") + what)), MorseDelayOverride, _morseCts.Token,
                MorseSetAdminOverride == null ? AppPaths.Data : "", bc?.Id ?? "", bc?.Description ?? ""));
            Print(restored ? (error.Length == 0 ? "trasmissione completata, scheda riattivata." : $"{error}: scheda riattivata.") : "ATTENZIONE: la scheda non è stata riattivata: riattivarla da «Schede di rete».");
            ConOp.Finish(restored ? "Morse completato" : "scheda da riattivare", restored, error == "interrotto");
        }
    }

    /// <summary>alpha14.2: pioggia di caratteri verdi sopra la console (easter egg). Esc o clic per uscire.</summary>
    internal sealed class MatrixRain : Control
    {
        private readonly Random _r = new();
        private DispatcherTimer? _t; private double[] _y = Array.Empty<double>(); private double[] _v = Array.Empty<double>();
        private const string Glyphs = "アイウエオカキクケコサシスセソタチツテトナニヌネノ0123456789ABCDEF#$%&*+=<>";
        private static readonly Typeface Face = new(Ui.Mono);
        public event Action? Closed;
        public int Frames { get; private set; }
        public MatrixRain() { Focusable = true; PointerPressed += (_, _) => Stop(); KeyDown += (_, e) => { if (e.Key == Key.Escape) Stop(); }; }
        public void Start()
        {
            IsVisible = true; Frames = 0; _y = Array.Empty<double>();
            _t?.Stop(); _t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) }; _t.Tick += (_, _) => { Frames++; InvalidateVisual(); if (Frames > 1100) Stop(); }; _t.Start(); Focus();
        }
        public void Stop() { _t?.Stop(); _t = null; if (IsVisible) { IsVisible = false; Closed?.Invoke(); } }
        public override void Render(DrawingContext ctx)
        {
            var b = Bounds; ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(235, 0, 8, 2)), new Rect(b.Size));
            double fs = 15, cw = fs * 0.75; int cols = Math.Max(1, (int)(b.Width / cw));
            if (_y.Length != cols) { _y = Enumerable.Range(0, cols).Select(_ => -_r.NextDouble() * b.Height).ToArray(); _v = Enumerable.Range(0, cols).Select(_ => 4 + _r.NextDouble() * 9).ToArray(); }
            for (int c = 0; c < cols; c++)
            {
                _y[c] += _v[c]; if (_y[c] - 18 * fs > b.Height) { _y[c] = -_r.NextDouble() * 200; _v[c] = 4 + _r.NextDouble() * 9; }
                for (int k = 0; k < 18; k++)
                {
                    var y = _y[c] - k * fs; if (y < -fs || y > b.Height) continue;
                    byte alpha = (byte)Math.Max(20, 255 - k * 14); var col = k == 0 ? Color.FromArgb(255, 220, 255, 220) : Color.FromArgb(alpha, 0x2E, 0xFF, 0x4A);
                    var ft = new FormattedText(Glyphs[_r.Next(Glyphs.Length)].ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, fs, new SolidColorBrush(col));
                    ctx.DrawText(ft, new Point(c * cw, y));
                }
            }
        }
    }
}
