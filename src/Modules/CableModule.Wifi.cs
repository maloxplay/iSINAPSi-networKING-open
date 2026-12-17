// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>Schede Wi-Fi reali: elenco da NicSelect, attivazione/disattivazione con lo stesso meccanismo (amministratore già attivo) del lampeggio porta.</summary>
    internal sealed class RealWifiController : IWifiController
    {
        private readonly Platform.IPlatform _os;
        public RealWifiController(Platform.IPlatform os) { _os = os; }
        public IReadOnlyList<WifiAdapter> ActiveWifi()
        {
            try { return NicSelect.Read().Where(c => c.Wireless && !c.Virtual && c.Up && !WifiPseudo.IsPseudo(c.Name, c.Description)).Select(c => new WifiAdapter { Name = c.Name, Guid = c.Id, Description = c.Description }).ToList(); }
            catch { return new List<WifiAdapter>(); }
        }
        public Task<(bool ok, string output)> SetEnabled(string name, bool enable) => _os.Nic.SetAdminStateAsync(name, enable);
    }

    internal sealed partial class CableModule
    {
        private CheckBox _wifiCheck = null!;
        private WifiSuspender? _wifi;
        /// <summary>Solo test: sostituisce lo strumento reale (elenco e attivazione/disattivazione delle schede Wi-Fi).</summary>
        internal static Func<IWifiController>? WifiControllerOverride;
        /// <summary>Solo test: cartella del file di recupero (predefinita: dati del programma).</summary>
        internal static string? WifiFolderOverride;
        internal static int WifiSettleMs = 1500;

        private Control WifiControl()
        {
            _wifiCheck = Ui.Check("Sospendi Wi-Fi durante prova e taratura", CP.SuspendWifi); _wifiCheck.Name = "cavo-sospendi-wifi";
            ToolTip.SetTip(_wifiCheck, "Acceso di default (la taratura va fatta nelle condizioni reali di prova): disattiva le schede Wi-Fi attive subito prima della misura e le riattiva alla fine (anche su errore o annullamento). Non tocca la scheda cablata della prova. Se il programma si chiude a metà, le riattiva al prossimo avvio.");
            _wifiCheck.IsCheckedChanged += (o, e) => { CP.SuspendWifi = _wifiCheck.IsChecked == true; try { _ctx.Save(); } catch { } };
            return Ui.Row(_wifiCheck, Ui.Label("(riattivate da sole a fine prova)", true));
        }

        private CheckBox _perfCheck = null!;
        private PowerPerfBooster? _perf;
        /// <summary>Solo test: strumento energetico finto.</summary>
        internal static Func<IPowerPerfController>? PerfControllerOverride;
        internal static string? PerfFolderOverride;
        private string PerfFolder => PerfFolderOverride ?? WifiFolder;

        /// <summary>alpha16.8: casella «Massime prestazioni durante prova e taratura», accanto a «Sospendi Wi-Fi».</summary>
        private Control PerfControl()
        {
            _perfCheck = Ui.Check("Massime prestazioni durante prova e taratura", CP.MaxPerformance); _perfCheck.Name = "cavo-massime-prestazioni";
            ToolTip.SetTip(_perfCheck, "Acceso di default: subito prima della misura mette Windows in «Prestazioni migliori» (Windows 11, anche a batteria) o nel profilo «Prestazioni elevate» (Windows 10) e ripristina esattamente lo stato precedente alla fine (anche su errore o annullamento). Se il programma si chiude a metà, lo ripristina al prossimo avvio. Il risparmio batteria non viene mai modificato.");
            _perfCheck.IsCheckedChanged += (o, e) => { CP.MaxPerformance = _perfCheck.IsChecked == true; try { _ctx.Save(); } catch { } };
            return Ui.Row(_perfCheck, Ui.Label("(ripristinata da sola a fine prova)", true));
        }

        private IPowerPerfController PerfController() => PerfControllerOverride?.Invoke() ?? new WindowsPowerPerfController();

        /// <summary>Subito prima della misura: massime prestazioni (se richiesto) e lettura della modalità usata e del risparmio batteria.</summary>
        private void PerfBefore(CableTestConfig c)
        {
            c.PerfMode = ""; c.PerfFrom = ""; c.BatterySaver = false;
            if (RunnerOverride != null && PerfControllerOverride == null) return;   // prove dell'interfaccia senza sistema reale
            try
            {
                _perf = new PowerPerfBooster(PerfFolder, PerfController()) { Log = WifiLog };
                var used = _perf.Before(CP.MaxPerformance);
                var u = _perf.Used ?? used;
                c.PerfMode = u.Name; c.BatterySaver = _perf.BatterySaver;
                if (_perf.Previous != null) c.PerfFrom = _perf.Previous.Name.Length > 0 ? _perf.Previous.Name : "modalità non nota";
                if (c.BatterySaver) WifiLog("⚠ Informazione: risparmio batteria attivo: può ridurre le prestazioni (non influisce sull'esito; il programma non lo modifica).");
            }
            catch (Exception ex) { Diag.Write("Prestazioni", ex); WifiLog("Prestazioni: controllo non riuscito (" + ex.Message + ")"); }
        }

        /// <summary>A fine misura (anche su errore o annullamento): ripristina la modalità energetica precedente.</summary>
        private void PerfAfter()
        {
            var p = _perf; _perf = null; if (p == null) return;
            try { p.After(); } catch (Exception ex) { Diag.Write("Prestazioni ripristino", ex); }
        }

        /// <summary>Avvio del programma: ripristina la modalità energetica lasciata cambiata da una prova interrotta a forza.</summary>
        internal static void RecoverPerf(Action<string> notify)
        {
            try
            {
                if (!File.Exists(PowerPerfBooster.PathIn(AppPaths.Data))) return;
                if (PowerPerfBooster.Recover(AppPaths.Data, new WindowsPowerPerfController(), FileLog.Write)) notify("Modalità energetica ripristinata (prova interrotta alla chiusura precedente).");
                else notify("⚠ Modalità energetica forse ancora modificata dopo una prova interrotta: controllarla nelle impostazioni di Windows.");
            }
            catch (Exception ex) { Diag.Write("Recupero prestazioni", ex); }
        }

        private IWifiController WifiController() => WifiControllerOverride?.Invoke() ?? new RealWifiController(_ctx.Os);
        private string WifiFolder => WifiFolderOverride ?? AppPaths.Data;

        private void WifiLog(string l) => Dispatcher.UIThread.Post(() => { _log.Text += l + "\n"; SessionEvent(l); FileLog.Write(l); });

        /// <summary>Subito prima della misura: sospende il Wi-Fi (se richiesto) o, se acceso, lo segnala (solo informazione).</summary>
        private async Task WifiBeforeAsync(CableTestConfig c)
        {
            c.WifiState = "";
            if (RunnerOverride != null && WifiControllerOverride == null) return;   // prove dell'interfaccia senza schede reali
            try
            {
                var ctl = WifiController();
                if (CP.SuspendWifi)
                {
                    _wifi = new WifiSuspender(WifiFolder, ctl) { Log = WifiLog, SettleMs = WifiSettleMs };
                    var done = await _wifi.SuspendAsync(c.NicName ?? "");
                    c.WifiState = done.Count > 0 ? "sospeso durante la prova: " + string.Join(", ", done.Select(a => a.Name)) : "sospensione richiesta, nessun Wi-Fi attivo";
                }
                else
                {
                    var up = ctl.ActiveWifi().Where(a => !string.Equals(a.Name, c.NicName, StringComparison.OrdinalIgnoreCase) && !WifiPseudo.IsPseudo(a.Name, a.Description)).ToList();
                    if (up.Count > 0)
                    {
                        c.WifiState = "attivo durante la prova (non sospeso): " + string.Join(", ", up.Select(a => a.Name));
                        WifiLog("Informazione: Wi-Fi attivo (" + string.Join(", ", up.Select(a => a.Name)) + "): può disturbare la misura (non influisce sull'esito). Per sospenderlo durante la prova: «Sospendi Wi-Fi durante prova e taratura».");
                    }
                    else c.WifiState = "non attivo";
                }
            }
            catch (Exception ex) { Diag.Write("Wi-Fi sospeso", ex); WifiLog("Wi-Fi: controllo non riuscito (" + ex.Message + ")"); }
        }

        /// <summary>Registro: condizioni di misura e, se la taratura è dell'altra condizione di alimentazione, l'avvertenza (solo informativa).</summary>
        private void CondLog(CableTestConfig c)
        {
            var t = PowerConditions.Text(c.PowerSource, c.BatteryPct, c.PowerPlan, c.WifiState, c.PerfMode, c.BatterySaver, c.PerfFrom);
            if (t.Length > 0) WifiLog("Condizioni: " + t);
            var mm = c.IsCalibration ? "" : PowerConditions.Mismatch(c.BaselinePower, c.PowerSource);
            if (mm.Length > 0) WifiLog("⚠ " + mm + " (informativo, non cambia l'esito)");
        }

        /// <summary>A fine misura (anche su errore o annullamento): riattiva esattamente le schede sospese.</summary>
        private async Task WifiAfterAsync()
        {
            var w = _wifi; _wifi = null; if (w == null || w.Suspended.Count == 0) return;
            try { if (await w.RestoreAsync()) WifiLog("Wi-Fi ripristinato"); } catch (Exception ex) { Diag.Write("Wi-Fi ripristino", ex); }
        }

        /// <summary>Avvio del programma: riattiva il Wi-Fi lasciato spento da una prova interrotta a forza.</summary>
        internal static async Task RecoverWifiAsync(Platform.IPlatform os, Action<string> notify)
        {
            try
            {
                if (WifiSuspender.LoadFile(AppPaths.Data).Count == 0) return;
                var n = await WifiSuspender.RecoverAsync(AppPaths.Data, new RealWifiController(os), FileLog.Write);
                if (n > 0) notify("Wi-Fi riattivato (prova interrotta alla chiusura precedente).");
                else notify("⚠ Wi-Fi forse ancora disattivato dopo una prova interrotta: riattivarlo da Schede di rete.");
            }
            catch (Exception ex) { Diag.Write("Recupero Wi-Fi", ex); }
        }
    }
}
