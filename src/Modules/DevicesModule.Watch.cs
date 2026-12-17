// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>16.11 · «Resta in ascolto» (idea 1), conflitti di IP (idea 3), esportazione XML compatibile nmap (idea 9).</summary>
    internal sealed partial class DevicesModule
    {
        internal CheckBox Listen = null!;
        internal TextBlock WatchLog = null!;
        internal ArpWatch? Watch;
        internal readonly List<ArpWatch.Event> WatchEvents = new List<ArpWatch.Event>();
        private DispatcherTimer? _watchTimer;
        private List<uint> _watchTargets = new List<uint>();
        private int _watchCursor; private bool _watchBusy;
        /// <summary>Sostituibili nei test.</summary>
        internal Func<IReadOnlyDictionary<uint, string>?> ReadArp = null!;
        internal Func<IList<uint>, Task<List<uint>>> PingBatch = null!;
        internal bool EnrichNew = true;

        private void BuildWatch()
        {
            ReadArp ??= () => { try { return _ctx.Os.Arp.ReadTable(); } catch { return null; } };
            PingBatch ??= async ips =>
            {
                var res = await Task.WhenAll(ips.Select(async ip => { try { return (ip, await Net.NetQualityRunner.PingOnce(Ipv4Subnet.ToIPAddress(ip), 300, CancellationToken.None) >= 0); } catch { return (ip, false); } }));
                return res.Where(r => r.Item2).Select(r => r.ip).ToList();
            };
            Listen = Ui.Check("Resta in ascolto"); Listen.Name = "scan-ascolto";
            ToolTip.SetTip(Listen, "Dopo la scansione continua a sorvegliare la rete: legge la tabella ARP di Windows ogni 3 secondi e fa un ping leggero sugli IP ancora liberi. Un dispositivo che compare (acceso o cavo collegato) viene aggiunto evidenziato con l'ora; un IP che cambia MAC viene segnalato come possibile conflitto. Non serve Npcap. Per vedere due MAC che rispondono nello stesso momento usare la cattura ARP della voce «CONFLITTI IP e VLAN».");
            Listen.IsCheckedChanged += (o, e) => { if (Listen.IsChecked == true) StartWatch(); else StopWatch(); };
            WatchLog = new TextBlock { Name = "scan-ascolto-eventi", Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, FontSize = Ui.Fs(12), Margin = new Avalonia.Thickness(0, 0, 0, 4) };
        }

        internal void StartWatch()
        {
            try { _watchTargets = IpRange.Expand(_range.Text ?? ""); } catch { _watchTargets = new List<uint>(); }
            if (_watchTargets.Count == 0 || _watchTargets.Count > 4096) { WatchLog.Text = "Resta in ascolto: indicare un intervallo valido (al massimo 4096 indirizzi)."; WatchLog.Foreground = Ui.Warn; Listen.IsChecked = false; return; }
            var scope = new HashSet<uint>(_watchTargets);
            Watch = new ArpWatch { InScope = scope.Contains };
            foreach (var h in _all) Watch.Seed(h.Ip, h.Mac);
            var first = ReadArp();   // la tabella attuale è la base: solo ciò che compare dopo è «nuovo»
            if (first != null) foreach (var kv in first) if (scope.Contains(kv.Key) && !_all.Any(h => h.Ip == kv.Key)) Watch.Seed(kv.Key, kv.Value);
            WatchEvents.Clear(); _watchCursor = 0;
            WatchLog.Text = $"In ascolto su {_range.Text} dalle {DateTime.Now:HH:mm:ss}: tabella ARP ogni 3 s e ping leggero sugli IP liberi."; WatchLog.Foreground = Ui.Lime;
            FileLog.Write("Resta in ascolto: avvio su " + _range.Text);
            _watchTimer?.Stop();
            _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _watchTimer.Tick += async (o, e) => await WatchTickAsync();
            _watchTimer.Start();
        }

        internal void StopWatch()
        {
            _watchTimer?.Stop(); _watchTimer = null;
            if (Watch != null) { WatchLog.Text = $"Ascolto fermato alle {DateTime.Now:HH:mm:ss} · {WatchEvents.Count(e => e.Kind == "nuovo")} nuovi · {WatchEvents.Count(e => e.Kind == "conflitto")} possibili conflitti."; WatchLog.Foreground = Ui.TextDim; FileLog.Write("Resta in ascolto: fermato"); }
        }

        internal async Task WatchTickAsync()
        {
            if (Watch == null || _watchBusy) return;
            _watchBusy = true;
            try
            {
                var batch = Watch.NextPingBatch(_watchTargets, ref _watchCursor, 32);
                var arpTask = Task.Run(() => ReadArp());
                var ping = batch.Count > 0 ? await PingBatch(batch) : new List<uint>();
                var arp = await arpTask;
                ApplyWatch(Watch.Update(arp, ping, DateTime.Now));
            }
            catch (Exception ex) { FileLog.Write("Resta in ascolto: " + ex.Message); }
            finally { _watchBusy = false; }
        }

        internal void ApplyWatch(List<ArpWatch.Event> ev)
        {
            if (ev.Count == 0) return;
            foreach (var e in ev)
            {
                WatchEvents.Add(e); FileLog.Write("Resta in ascolto: " + e.Text);
                if (e.Kind == "nuovo")
                {
                    var h = new HostResult { Ip = e.Ip, Mac = e.Mac, Vendor = e.Mac.Length > 0 ? _ctx.Oui.Lookup(e.Mac) : "", PingOk = e.Mac.Length == 0, IsNew = true, SeenAt = e.At };
                    _byIp[h.Ip] = h; _all.Add(h); _rows.Add(new DeviceRow(h));
                    if (EnrichNew) _ = EnrichAsync(h);
                }
                else
                {
                    var h = _all.FirstOrDefault(x => x.Ip == e.Ip); if (h != null) { h.Mac = e.Mac; h.Vendor = _ctx.Oui.Lookup(e.Mac); h.Conflict = "MAC " + e.OldMac + " → " + e.Mac; }
                    Refill();
                }
            }
            var last = ev[^1];
            var nNew = WatchEvents.Count(x => x.Kind == "nuovo"); var nConf = WatchEvents.Count(x => x.Kind == "conflitto");
            WatchLog.Text = string.Join("\n", WatchEvents.TakeLast(4).Select(x => x.Text)) + $"\n({nNew} nuovi · {nConf} possibili conflitti dall'avvio dell'ascolto)";
            WatchLog.Foreground = ev.Any(x => x.Kind == "conflitto") ? Ui.Warn : Ui.Lime;
            _ctx.Notify(last.Text, last.Kind == "conflitto");
            try { if (OperatingSystem.IsWindows()) Console.Beep(1200, 120); } catch { }
        }

        private async Task EnrichAsync(HostResult h)
        {
            try
            {
                var sc = new ISinapsiNetworking.Scanner(_ctx.Oui, ScanProfile.Quick());
                var sink = new List<HostResult>();
                await Task.Run(() => sc.RunAsync(new List<uint> { h.Ip }, new Progress1(sink), new Progress1<ISinapsiNetworking.ScanProgress>(), CancellationToken.None));
                var full = sink.LastOrDefault(x => !x.Partial) ?? sink.LastOrDefault();
                if (full == null) return;
                full.IsNew = true; full.SeenAt = h.SeenAt; if (full.Mac.Length == 0) { full.Mac = h.Mac; full.Vendor = h.Vendor; }
                Dispatcher.UIThread.Post(() =>
                {
                    var ai = _all.IndexOf(h); if (ai < 0) return; _all[ai] = full; _byIp[full.Ip] = full;
                    for (int i = 0; i < _rows.Count; i++) if (ReferenceEquals(_rows[i].H, h)) { _rows[i] = new DeviceRow(full); break; }
                });
            }
            catch (Exception ex) { FileLog.Write("Resta in ascolto, dettagli " + h.IpText + ": " + ex.Message); }
        }
        private sealed class Progress1 : IProgress<HostResult> { private readonly List<HostResult> _l; public Progress1(List<HostResult> l) => _l = l; public void Report(HostResult v) { lock (_l) _l.Add(v); } }
        private sealed class Progress1<T> : IProgress<T> { public void Report(T v) { } }

        // ---------------------------------------------------------------- XML compatibile nmap (idea 9)
        internal async Task<string?> ExportNmapXml()
        {
            if (_all.Count == 0) { await Dialogs.Show(_ctx.MainWindow, "Nessun dato: eseguire prima una scansione.", Brand.Name); return null; }
            var baseR = _lastReport ?? new ScanReport { Range = _ctx.Data.LastScanRange, ProfileName = _cur.Name, Started = _scanStart, Scanned = _all.Count };
            var r = new ScanReport { Range = baseR.Range, ProfileName = baseR.ProfileName, Started = baseR.Started, Duration = baseR.Duration, Interrupted = baseR.Interrupted, Scanned = baseR.Scanned, Hosts = _all.OrderBy(h => h.Ip).ToList() };
            try
            {
                List<int> ports; try { ports = CurrentPorts(); } catch { ports = new List<int>(); }
                var path = SafeIo.FreeFile(SafeIo.EnsureDir(_ctx.ExportDir), "scansione-nmap_" + SafeIo.Stamp(DateTime.Now, true), ".xml");
                SafeIo.WriteAllText(path, NmapXml.Build(r, ports), new UTF8Encoding(false));
                FileLog.Write("Esportato " + path);
                _ctx.Notify("Esportato XML (formato nmap): " + path + " (non viene aperto automaticamente)", false);
                return path;
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
        }
    }
}
