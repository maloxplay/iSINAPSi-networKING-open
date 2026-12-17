// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>alpha16.5: riuso delle tarature valide fra lavorazioni (archivio globale salvato con i dati dell'app), importazione da un'altra lavorazione.</summary>
    internal sealed partial class CableModule
    {
        private TextBlock _calReuse = null!; private Button _btnCalImport = null!, _btnCalUse = null!; private CheckBox _calAuto = null!; private NumericUpDown _calDays = null!;
        private CalMatch? _lastMatch; private CalKey? _lastKey;

        private CablePrefs CP => _ctx.Data.Cable ??= new CablePrefs();
        internal int CalMaxDays => CP.CalMaxDays > 0 ? CP.CalMaxDays : CableCalibrations.DefaultMaxDays;

        /// <summary>Solo test: sostituisce la lettura di scheda/driver/server di test.</summary>
        internal Func<Task<CalKey?>>? CalKeyOverride;

        /// <summary>Scheda (nome, MAC, driver) e server di test (profilo, identità) della prova corrente; null con «Solo link» o senza indirizzo.</summary>
        internal async Task<CalKey?> BuildCalKeyAsync()
        {
            if (CalKeyOverride != null) { var ko = await CalKeyOverride(); if (ko != null && ko.PowerSource.Length == 0) ko.PowerSource = PowerConditions.Reader.Read().Source; return ko; }
            if (_term == null || _host == null) return null;
            var term = (CableTerminator)Math.Max(0, _term.SelectedIndex);
            var host = (_host.Text ?? "").Trim();
            if (term == CableTerminator.LinkOnly || host.Length == 0) return null;
            string nicSel = SelectedNic(), profile = "", model = (_model.Text ?? "").Trim();
            string id = "", hk = ""; var target = host;
            return await Task.Run(() =>
            {
                var lk = CableNic.LockForCable(target, nicSel);
                var nic = lk.Nic.Length > 0 ? lk.Nic : nicSel;
                LinkSnapshot? snap = null;
                try { if (nic.Length > 0) snap = LinkProbe.Read(nic, lk.Source?.ToString() ?? ""); } catch { }
                return new CalKey { Nic = nic, NicDesc = snap?.Description ?? "", NicMac = snap?.Mac ?? "", Driver = snap?.Driver ?? "", TermProfile = profile, TermId = id, TermHostKey = hk, TermModel = model, PowerSource = PowerConditions.Reader.Read().Source };
            }).ConfigureAwait(false);
        }

        private static bool IsValidCal(CableSessionEntry e) => e.IsCalibration && e.UsableBaseline && e.CalibrationStatus == "TARATURA VALIDA";

        /// <summary>Salva una taratura valida appena eseguita nell'archivio globale (e sul disco, subito).</summary>
        internal void StoreCalibration(CableSessionEntry e)
        {
            if (_session == null || !IsValidCal(e) || e.Reused) return;
            CableCalibrations.Add(CP.CalStore, CableCalibrations.From(e, _session));
            try { _ctx.Save(); } catch (Exception ex) { Diag.Write("Archivio tarature", ex); }
        }

        /// <summary>Applica alla lavorazione la taratura salvata (riuso): riga T marcata «riusata da … del …».</summary>
        internal CableSessionEntry AdoptCalibration(CableCalRecord rec, string how = "riusata")
        {
            var e = CableCalibrations.ToEntry(rec, DateTime.Now, how);
            if (_session != null)
            {
                _session.Calibrations.Add(e); _session.CalibrationId = e.Id;
                _session.Log.Add($"{DateTime.Now:dd/MM/yyyy HH:mm:ss} · {e.Name}: ↓ {SpeedMath.F(e.TcpDown, "0")} ↑ {SpeedMath.F(e.TcpUp, "0")} Mbit/s (scheda {e.Nic}, driver {(e.Driver.Length > 0 ? e.Driver : "n.d.")})");
                SaveSession(); ShowSession();
            }
            return e;
        }

        /// <summary>Prima di una prova (e all'apertura di una lavorazione): se la taratura riusata non è più valida (scheda, driver, server di test cambiati o scaduta) la toglie;
        /// se non c'è nessuna taratura attiva e ne esiste una riusabile, la applica (riuso automatico). Restituisce il motivo per cui non c'è una taratura riusabile (vuoto se applicata).</summary>
        private readonly System.Threading.SemaphoreSlim _reuseLock = new System.Threading.SemaphoreSlim(1, 1);
        internal async Task<string> ApplyReuseAsync(bool announce)
        {
            await _reuseLock.WaitAsync().ConfigureAwait(true);
            try { return await ApplyReuseCore(announce).ConfigureAwait(true); }
            catch (Exception ex) { Diag.Write("Riuso taratura", ex); return ""; }
            finally { _reuseLock.Release(); }
        }
        private async Task<string> ApplyReuseCore(bool announce)
        {
            if (_session == null) return "";
            var key = await BuildCalKeyAsync().ConfigureAwait(true);
            if (key == null) return "";
            _lastKey = key;
            var (act, mism) = _session.PickCalibration(key.PowerSource);
            if (act != null && act.Reused && !act.ReusedManual)
            {
                var chk = CableCalibrations.Find(new[] { CableCalibrations.From(act, _session) }, key, DateTime.Now, CalMaxDays);
                if (!chk.Ok)
                {
                    _session.Calibrations.Remove(act); if (_session.CalibrationId == act.Id) _session.CalibrationId = "";
                    _session.Log.Add($"{DateTime.Now:dd/MM/yyyy HH:mm:ss} · taratura riusata tolta: {chk.Why}");
                    SaveSession(); ShowSession();
                    if (announce) _ctx.Notify("Taratura riusata non più valida (" + chk.Why + "): serve una nuova taratura.", true);
                    (act, mism) = _session.PickCalibration(key.PowerSource);
                }
            }
            if (act != null && !mism) { _lastMatch = null; return ""; }
            var m = CableCalibrations.Find(CP.CalStore, key, DateTime.Now, CalMaxDays);
            _lastMatch = m;
            if (act != null)
            {   // alpha16.7: in lavorazione c'è solo la taratura dell'altra alimentazione: se l'archivio ne ha una della condizione giusta si usa quella
                if (m.Ok && !m.PowerMismatch && m.Record != null && CP.CalAutoReuse)
                {
                    var e2 = AdoptCalibration(m.Record);
                    if (announce) _ctx.Notify($"Taratura riusata ({PowerConditions.SourceText(key.PowerSource)}): {e2.Name}.", false);
                }
                return "";
            }
            if (m.Ok && m.Record != null && CP.CalAutoReuse)
            {
                var e = AdoptCalibration(m.Record);
                if (announce) _ctx.Notify($"Taratura riusata: {e.Name} (valida ancora {m.DaysLeft} giorni).", false);
                return "";
            }
            return m.Ok ? "" : m.Why;
        }

        /// <summary>Aggiorna il riquadro «Taratura» con lo stato del riuso (senza bloccare l'interfaccia).</summary>
        internal async Task RefreshReuseAsync()
        {
            if (_calReuse == null) return;
            try
            {
                if (_session == null) { _calReuse.Text = ""; _btnCalUse.IsVisible = false; return; }
                var key = await BuildCalKeyAsync().ConfigureAwait(true);
                if (key == null) { _calReuse.Text = "Taratura riusabile: indicare prima il server di test (IP) e la scheda."; _btnCalUse.IsVisible = false; return; }
                _lastKey = key;
                var (act, mism) = _session.PickCalibration(key.PowerSource);
                var days = CalMaxDays;
                if (act != null && act.Reused && !act.ReusedManual)
                {
                    var chk = CableCalibrations.Find(new[] { CableCalibrations.From(act, _session) }, key, DateTime.Now, days);
                    _calReuse.Text = chk.Ok
                        ? $"♻ Taratura RIUSATA da «{act.ReusedFromJob}» del {act.ReusedFromDate:dd/MM/yyyy HH:mm}: stessa scheda, stesso driver, stesso server di test ({key.TermBasis}) · ancora valida {chk.DaysLeft} giorni."
                        : $"⚠ La taratura riusata non vale più: {chk.Why}. Eseguire una nuova taratura.";
                    _calReuse.Foreground = chk.Ok ? Ui.Lime : Ui.Warn; _btnCalUse.IsVisible = false; return;
                }
                var m = CableCalibrations.Find(CP.CalStore, key, DateTime.Now, days); _lastMatch = m;
                if (act != null && mism)
                {
                    _calReuse.Text = "⚠ " + PowerConditions.MissingText(key.PowerSource, act.PowerSource) + " Le prove useranno la taratura " + PowerConditions.SourceText(act.PowerSource) + " con l'avvertenza «confronto non alla pari» (solo informativa). Per un confronto alla pari eseguire la taratura " + PowerConditions.SourceText(key.PowerSource) + ".";
                    _calReuse.Foreground = Ui.Warn; _btnCalUse.IsVisible = false; return;
                }
                if (act != null) { _calReuse.Text = ""; _btnCalUse.IsVisible = false; return; }
                if (m.Ok && m.Record != null)
                {
                    _calReuse.Text = $"Taratura salvata riusabile: {m.Record} da «{m.Record.JobName}» · stessa scheda, driver e server di test ({key.TermBasis}) · ancora valida {m.DaysLeft} giorni." + (CP.CalAutoReuse ? " Verrà applicata all'avvio della prova." : "");
                    _calReuse.Foreground = Ui.Lime; _btnCalUse.IsVisible = true;
                }
                else
                {
                    _calReuse.Text = "Nessuna taratura riusabile: " + m.Why + ". Eseguire la taratura (o importarne una da un'altra lavorazione).";
                    _calReuse.Foreground = Ui.Warn; _btnCalUse.IsVisible = false;
                }
            }
            catch (Exception ex) { Diag.Write("Riuso taratura", ex); }
        }

        /// <summary>Costruisce i controlli del riuso (impostazioni, importazione, uso della taratura salvata) per il riquadro «Taratura».</summary>
        private Control ReuseControls()
        {
            _calReuse = new TextBlock { Name = "cavo-taratura-riuso", TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, Margin = new Avalonia.Thickness(0, 2, 0, 2) };
            _btnCalUse = Ui.Btn("Usa la taratura salvata", () => { if (_lastMatch?.Record != null && _session != null && !_session.Calibrations.Any(c => c.Reused && c.ReusedFromSession == _lastMatch.Record.SessionId && c.ReusedFromDate == _lastMatch.Record.When)) { AdoptCalibration(_lastMatch.Record); } }); _btnCalUse.Name = "cavo-taratura-usa"; _btnCalUse.IsVisible = false;
            _btnCalImport = Ui.Btn("Importa taratura da un'altra lavorazione…", () => _ = ImportCalibrationAsync()); _btnCalImport.Name = "cavo-taratura-importa";
            ToolTip.SetTip(_btnCalImport, "Sceglie il file session.json di un'altra lavorazione e ne riusa l'ultima taratura valida (data e lavorazione di origine restano scritte nei rapporti).");
            _calAuto = Ui.Check("Riusa automaticamente la taratura valida (stessa scheda, driver e server di test) entro", CP.CalAutoReuse); _calAuto.Name = "cavo-taratura-auto";
            _calAuto.IsCheckedChanged += (o, e) => { CP.CalAutoReuse = _calAuto.IsChecked == true; try { _ctx.Save(); } catch { } _ = RefreshReuseAsync(); };
            _calDays = new NumericUpDown { Name = "cavo-taratura-giorni", Minimum = 1, Maximum = 365, Value = CalMaxDays, Increment = 1, Width = 130, FormatString = "0", Margin = new Avalonia.Thickness(4, 0, 4, 0) };
            _calDays.ValueChanged += (o, e) => { CP.CalMaxDays = (int)(_calDays.Value ?? 30); try { _ctx.Save(); } catch { } _ = RefreshReuseAsync(); };
            var sp = new StackPanel { Spacing = 2 };
            sp.Children.Add(_calReuse);
            sp.Children.Add(Ui.Row(_btnCalUse, _btnCalImport));
            sp.Children.Add(Ui.Row(_calAuto, _calDays, Ui.Label("giorni", true)));
            return sp;
        }

        /// <summary>Solo test: file della lavorazione da cui importare, senza finestra, e risposta alla conferma.</summary>
        internal Func<Task<string?>>? ImportPickOverride; internal Func<string, Task<bool>>? ImportConfirmOverride;

        /// <summary>«Importa taratura da un'altra lavorazione…»: legge session.json, prende l'ultima taratura valida e la applica a questa lavorazione.</summary>
        internal async Task ImportCalibrationAsync()
        {
            if (_cts != null) return;
            try
            {
                if (_session == null && !await NewSession(true)) return;
                var p = ImportPickOverride != null ? await ImportPickOverride() : await PickSessionFile("Importa la taratura da un'altra lavorazione");
                if (string.IsNullOrEmpty(p)) return;
                var src = CableSessionStore.Load(p);
                var cal = src.Calibrations.LastOrDefault(c => IsValidCal(c) && !c.Reused) ?? src.Calibrations.LastOrDefault(c => IsValidCal(c));
                if (cal == null) { await Dialogs.Show(_ctx.MainWindow, $"«{src.Title}» non contiene nessuna taratura valida (TARATURA VALIDA).", Brand.Name, warning: true); return; }
                var rec = CableCalibrations.From(cal, src);
                if (cal.Reused) { rec.JobName = cal.ReusedFromJob; rec.SessionId = cal.ReusedFromSession; rec.At = (cal.ReusedFromDate ?? cal.At).ToString("o", System.Globalization.CultureInfo.InvariantCulture); }
                var key = await BuildCalKeyAsync();
                var warn = "";
                if (key != null)
                {
                    var chk = CableCalibrations.Find(new[] { rec }, key, DateTime.Now, CalMaxDays);
                    if (!chk.Ok) warn = $"\n\n⚠ Questa taratura non corrisponde alla configurazione attuale: {chk.Why}. I cavi sarebbero giudicati rispetto a una catena di misura diversa.";
                }
                var txt = $"Importare la taratura {rec} dalla lavorazione «{rec.JobName}»?\n\nNei rapporti comparirà «riusata da {rec.JobName} del {rec.When:dd/MM/yyyy}».{warn}";
                bool yes = ImportConfirmOverride != null ? await ImportConfirmOverride(txt) : await Dialogs.Show(_ctx.MainWindow, txt, "Importa taratura", yesNo: true) == DlgResult.Yes;
                if (!yes) return;
                if (_session!.Calibrations.Any(c => c.Reused && c.ReusedFromSession == rec.SessionId && c.ReusedFromDate == rec.When)) { _ctx.Notify("Questa taratura è già nella lavorazione.", false); return; }
                var e = AdoptCalibration(rec, "importata"); e.ReusedManual = true; SaveSession();
                _ctx.Notify($"Taratura importata: {e.Name}.", false);
            }
            catch (Exception ex) { Diag.Write("Importa taratura", ex); await Dialogs.Show(_ctx.MainWindow, "Importazione non riuscita. " + SafeIo.Describe(ex, null, reading: true), Brand.Name, warning: true); }
        }
    }
}
