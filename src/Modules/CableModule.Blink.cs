// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// Lampeggio porta: la scheda cablata scelta viene disattivata e riattivata ogni 2 s finché si preme STOP, così il LED della porta
    /// dello switch lampeggia. Il programma gira già come amministratore (manifest requireAdministrator): nessun UAC aggiuntivo.
    /// Riattivazione garantita su STOP, errore e chiusura (try/finally) e, se il programma fosse terminato a forza, al riavvio.
    /// </summary>
    internal sealed partial class CableModule
    {
        private CancellationTokenSource? _blinkCts;
        private Task? _blinkTask;
        private Button _blinkStart = null!, _blinkStop = null!;
        private TextBlock _blinkTime = null!, _blinkState = null!;
        private Border _blinkLive = null!;
        private DispatcherTimer? _blinkTimer;
        private DateTime _blinkT0;

        /// <summary>Solo banco di prova (build MOCKUP): sostituisce l'attivazione/disattivazione reale della scheda.</summary>
        internal static Func<string, bool, Task<(bool ok, string output)>>? BlinkSetAdminOverride;

        private Control BlinkCard()
        {
            _blinkStart = Ui.Btn("✦ Lampeggio porta (trova la presa)…", () => _ = StartBlink()); _blinkStart.Name = "cavo-lampeggio";
            ToolTip.SetTip(_blinkStart, "Disattiva e riattiva la scheda cablata scelta ogni 2 secondi: il LED della porta dello switch lampeggia. Si ferma con STOP.");
            _blinkStop = new Button { Name = "cavo-lampeggio-stop", Content = "■  STOP LAMPEGGIO", FontSize = Ui.Fs(22), FontWeight = FontWeight.Bold, Padding = new Thickness(28, 12), Background = new SolidColorBrush(Color.Parse("#B91C1C")), Foreground = Brushes.White, Margin = new Thickness(0, 0, 18, 0) };
            _blinkStop.Click += (o, e) => _ = StopBlinkAsync();
            _blinkTime = new TextBlock { Name = "cavo-lampeggio-tempo", Text = "00:00", FontSize = Ui.Fs(30), FontWeight = FontWeight.Bold, FontFamily = Ui.Mono, Foreground = Ui.Lime, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            _blinkState = new TextBlock { Name = "cavo-lampeggio-stato", Text = "", Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
            _blinkLive = new Border { IsVisible = false, Background = new SolidColorBrush(Color.Parse("#2A0B0B")), BorderBrush = new SolidColorBrush(Color.Parse("#F87171")), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Margin = new Thickness(0, 6, 0, 0),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _blinkStop, _blinkTime, _blinkState } } };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = "Lampeggio porta", Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            sp.Children.Add(Ui.Row(_blinkStart, Ui.Label("ogni 2 s fino a STOP · la connessione di rete di questa scheda cade durante il lampeggio", true)));
            sp.Children.Add(_blinkLive);
            return Ui.Card(sp);
        }

        /// <summary>La scheda porta l'unica uscita verso Internet (unico gateway predefinito) o la sessione è remota (Desktop remoto)?</summary>
        internal static (bool onlyGateway, bool remote) BlinkRisk(string nic)
        {
            bool only = false, remote = false;
            try
            {
                bool HasGw(NetworkInterface n) { try { return n.GetIPProperties().GatewayAddresses.Any(g => g.Address != null && !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any)); } catch { return false; } }
                var up = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback).ToList();
                var me = up.FirstOrDefault(n => n.Name == nic);
                only = me != null && HasGw(me) && !up.Any(n => n.Name != nic && HasGw(n));
            }
            catch { }
            try { remote = (Environment.GetEnvironmentVariable("SESSIONNAME") ?? "").StartsWith("RDP-", StringComparison.OrdinalIgnoreCase); } catch { }
            return (only, remote);
        }

        internal async Task StartBlink()
        {
            if (_blinkCts != null || _cts != null) return;
            var nic = SelectedNic();
            if (nic.Length == 0) { await Dialogs.Show(_ctx.MainWindow, "Scegliere la scheda Ethernet cablata (campo «Scheda di questo host»): il lampeggio non si fa in automatico.", Brand.Name, warning: true); return; }
            var i = _nic.SelectedIndex - 1;
            if (i < 0 || i >= _nics.Count || !_nics[i].suitable) { await Dialogs.Show(_ctx.MainWindow, "Il lampeggio porta si fa solo su una scheda Ethernet cablata con link attivo (non su schede senza fili, virtuali o VPN).", Brand.Name, warning: true); return; }
            var (only, remote) = BlinkRisk(nic);
            var msg = $"Lampeggio porta su «{nic}»: la scheda verrà disattivata e riattivata ogni 2 secondi finché si preme STOP.\n\nDurante il lampeggio la connessione di rete di questa scheda CADE (condivisioni, download, sessioni remote, VPN).";
            if (only) msg += "\n\nATTENZIONE: questa scheda è l'unica uscita verso Internet di questo host: la connessione a Internet si interromperà a intermittenza.";
            if (remote) msg += "\n\nATTENZIONE: sei collegato in Desktop remoto: se passa da questa scheda la sessione si interromperà.";
            msg += "\n\nAvviare il lampeggio?";
            if (await Dialogs.Show(_ctx.MainWindow, msg, Brand.Name, yesNo: true, warning: true, defaultNo: true) != DlgResult.Yes) return;
            if ((only || remote) && await Dialogs.Show(_ctx.MainWindow, "Confermi di voler interrompere a intermittenza " + (remote ? "la sessione remota" : "la connessione a Internet") + " passando da «" + nic + "»?", Brand.Name, yesNo: true, warning: true, defaultNo: true) != DlgResult.Yes) return;
            await RunBlink(nic);
        }

        /// <summary>Solo test: avvia il lampeggio senza finestre di conferma (con BlinkSetAdminOverride).</summary>
        internal bool StartBlinkForTest(string nic) { if (_blinkCts != null) return false; _ = RunBlink(nic); return true; }

        private async Task RunBlink(string nic)
        {
            var bc = NicSelect.Read().FirstOrDefault(c => c.Name == nic);
            var blink = new PortBlink { MarkerFolder = AppPaths.Data, Guid = bc?.Id ?? "", Description = bc?.Description ?? "", SetAdmin = BlinkSetAdminOverride ?? ((n, en) => _ctx.Os.Nic.SetAdminStateAsync(n, en)) };
            blink.Log = l => Dispatcher.UIThread.Post(() => { _log.Text += $"[{DateTime.Now:HH:mm:ss}] {l}\n"; SessionEvent(l); });
            blink.Tick = (cyc, secs, on) => Dispatcher.UIThread.Post(() => _blinkState.Text = $"Scheda «{nic}» {(on ? "ATTIVA" : "disattivata")} · ciclo {cyc} · il LED della porta dello switch lampeggia ogni 2 s");
            _blinkCts = new CancellationTokenSource(); _blinkT0 = DateTime.Now;
            _blinkLive.IsVisible = true; _blinkStart.IsEnabled = false; _start.IsEnabled = false; _blinkState.Text = $"Avvio su «{nic}»…"; _blinkTime.Text = "00:00";
            _blinkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _blinkTimer.Tick += (o, e) => _blinkTime.Text = OperationBar.Mmss(DateTime.Now - _blinkT0);
            _blinkTimer.Start();
            FileLog.Write("Lampeggio porta avviato su " + nic);
            var ct = _blinkCts.Token;
            _blinkTask = Task.Run(() => blink.RunAsync(nic, ct));
            try { await _blinkTask; }
            catch (Exception ex) { Diag.Write("Lampeggio porta", ex); }
            finally
            {
                _blinkTimer?.Stop(); _blinkTimer = null;
                _blinkCts?.Dispose(); _blinkCts = null; _blinkTask = null;
                _blinkStart.IsEnabled = true; _start.IsEnabled = true;
                _blinkState.Text = blink.Error.Length > 0 ? "Fermato: " + blink.Error + (blink.Restored ? " · scheda riattivata" : "") : blink.Restored ? $"Fermato dopo {blink.Cycles} cicli · scheda riattivata." : "Fermato · verificare che la scheda sia attiva (Schede di rete).";
                _blinkState.Foreground = blink.Error.Length > 0 || !blink.Restored ? Ui.Warn : Ui.Lime;
                _blinkStop.IsEnabled = false;
                FileLog.Write("Lampeggio porta terminato su " + nic + (blink.Restored ? " (riattivata)" : " (riattivazione non confermata)"));
                await Task.Delay(50);
                _blinkStop.IsEnabled = true; _blinkLive.IsVisible = blink.Error.Length > 0 || !blink.Restored;
                if (!_blinkLive.IsVisible) _ctx.Notify("Lampeggio porta terminato: " + nic + " riattivata", false);
            }
        }

        internal async Task StopBlinkAsync()
        {
            try { _blinkCts?.Cancel(); } catch { }
            var t = _blinkTask;
            if (t != null) { try { await t; } catch { } }
        }
        internal bool Blinking => _blinkCts != null;

        private void SessionEvent(string l)
        {
            if (_session == null) return;
            _session.Log.Add(DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss") + " · " + l);
            SaveSession();
        }

        /// <summary>All'avvio: se un lampeggio è stato interrotto a forza, riattiva la scheda rimasta disattivata (unica azione di sistema all'avvio).</summary>
        /// <summary>Avvio: riattiva SOLO le schede spente dal lampeggio di networKING (registro con GUID nella cartella dati) e
        /// cancella la voce; mai schede virtuali/VPN o spente dall'utente. Ogni decisione nel log.</summary>
        internal static async Task RecoverBlinkAsync(Platform.IPlatform os, Action<string> notify)
        {
            var entries = NicRegistry.Load(AppPaths.Data); if (entries.Count == 0) return;
            List<NicCandidate> cur; try { cur = NicSelect.Read(); } catch { cur = new List<NicCandidate>(); }
            foreach (var (e, name, skip) in NicRegistry.Plan(entries, cur))
            {
                if (skip.Length > 0) { FileLog.Write($"Registro schede spente: «{name}» NON riattivata ({skip}); voce rimossa."); NicRegistry.Remove(AppPaths.Data, e.Guid, e.Name); continue; }
                FileLog.Write($"Lampeggio porta interrotto ({e.At:dd/MM/yyyy HH:mm:ss}): riattivazione di «{name}» (GUID {(e.Guid.Length > 0 ? e.Guid : "non registrato")}).");
                var (ok, o) = await os.Nic.SetAdminStateAsync(name, true);
                if (ok) { NicRegistry.Remove(AppPaths.Data, e.Guid, e.Name); notify("Scheda «" + name + "» riattivata (lampeggio porta interrotto alla chiusura precedente)."); }
                else notify("⚠ Scheda «" + name + "» forse ancora disattivata dopo un lampeggio interrotto: riattivarla da Schede di rete. " + o.Trim());
            }
        }
    }
}
