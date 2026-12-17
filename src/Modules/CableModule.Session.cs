// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>Lavorazione: cartella per ogni lavoro, elenco dei cavi provati, salvataggio automatico, PDF riepilogo/esteso, storico e confronto.</summary>
    internal sealed partial class CableModule
    {
        private CableSession? _session;
        private TextBlock _sesTitle = null!, _sesInfo = null!, _sesTotals = null!, _sesReasons = null!;
        private readonly List<(int n, string reason)> _reasonRows = new();
        private StackPanel _sesRows = null!;
        private OperationBar _opSes = null!;
        private string? _selId;
        private Button _btnRepeat = null!, _btnRename = null!, _btnDelete = null!, _btnShow = null!;   // + _btnEdit (CableModule.Edit.cs)

        internal CableSession? Session => _session;

        /// <summary>alpha14: la lavorazione globale guida quella del test cavo (stessa cartella, stessi dati del cliente).</summary>
        internal void UseJob(JobInfo? j)
        {
            if (_syncing) return;
            bool ui = _sesTitle is not null;
            if (j == null) { if (_session != null) { _session = null; if (ui) { ResetTestState(); ShowSession(); } } return; }
            if (_session != null && string.Equals(Path.GetFullPath(_session.Folder), Path.GetFullPath(j.Folder), StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var sj = Path.Combine(j.Folder, "session.json");
                _session = File.Exists(sj) ? CableSessionStore.Load(sj) : new CableSession { JobName = j.Name, Customer = j.Customer, Site = j.Site, Technician = j.Technician.Length > 0 ? j.Technician : Stamp, AppVersion = Brand.Version, Folder = j.Folder };
                _selId = null; if (ui) { ResetTestState(); ShowSession(); _ = ApplyReuseAsync(true); }
            }
            catch (Exception ex) { Diag.Write("Lavorazione globale nel test cavo", ex); }
        }
        private bool _syncing;
        /// <summary>Lavorazione creata o aperta dal test cavo: diventa quella globale.</summary>
        private void PublishJob()
        {
            if (_session == null) return;
            var j = JobStore.Load(_session.Folder) ?? new JobInfo { Name = _session.JobName, Customer = _session.Customer, Site = _session.Site, Technician = _session.Technician, Created = DateTime.Now, AppVersion = Brand.Version };
            j.Folder = _session.Folder; if (!File.Exists(Path.Combine(j.Folder, JobStore.FileName))) { try { JobStore.Save(j); } catch { } }
            _syncing = true; try { _ctx.SetJob(j); } finally { _syncing = false; }
        }
        private static bool _noteShown; // avviso «cartella predefinita non scrivibile» una sola volta per avvio
        private string Stamp => _ctx.Data.Stamp?.Text() ?? "";
        /// <summary>Verifiche delle altre sezioni nella stessa lavorazione (Relazione tecnica complessiva).</summary>
        private List<JobSection> OtherSections() => _ctx.Job != null && _session != null && _ctx.Job.Folder == _session.Folder ? _ctx.Job.Sections.Where(x => x.Section != "Collaudo cavi/link").ToList() : new List<JobSection>();
        /// <summary>Cartella base delle lavorazioni: quella scelta volontariamente in «Cartella lavorazioni…», altrimenti
        /// iSINAPSi-networKING-Dati\Lavorazioni accanto all'exe. Una scelta rimasta da versioni precedenti dentro Documenti è ignorata.</summary>
        private string SessionBase()
        {
            var c = (_ctx.Data.Cable?.SessionBase ?? "").Trim();
            if (c.Length > 0 && IsOldDocumentsDefault(c)) { _ctx.Data.Cable!.SessionBase = ""; c = ""; }
            return CableSessionStore.PeekBase(c);
        }
        internal static bool IsOldDocumentsDefault(string path)
        {
            try
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (docs.Length == 0) return false;
                var full = Path.GetFullPath(path).TrimEnd('\\', '/');
                return string.Equals(full, Path.Combine(docs, "iSINAPSi networKING", "Lavorazioni"), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(full, Path.Combine(docs, "iSINAPSi networKING"), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static readonly (string h, double w)[] Cols =
            { ("N.", 34), ("Cavo / presa", 210), ("Cat.", 70), ("Scala", 62), ("Modalità", 82), ("Link", 62), ("TCP ↑ Mbit/s · MB/s", 188), ("TCP ↓ Mbit/s · MB/s", 188), ("UDP persi %", 86), ("Jitter ms", 72), ("Errori", 56), ("Esito", 150), ("Ora", 92) };

        private void SessionCard()
        {
            _sesTitle = new TextBlock { TextWrapping = TextWrapping.Wrap, Name = "cavo-lavorazione-nome", FontSize = Ui.Fs(16), FontWeight = FontWeight.SemiBold, Foreground = Ui.Lime, Text = "Nessuna lavorazione aperta" };
            _sesInfo = new TextBlock { Name = "cavo-lavorazione-info", Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
            _sesReasons = new TextBlock { TextWrapping = TextWrapping.Wrap, Name = "cavo-lavorazione-motivi", Foreground = Ui.TextDim, FontSize = Ui.Fs(12), Margin = new Thickness(0, 2, 0, 2), IsVisible = false };
            _sesTotals = new TextBlock { TextWrapping = TextWrapping.Wrap, Name = "cavo-lavorazione-totali", Foreground = Ui.Text, FontFamily = Ui.Mono, Margin = new Thickness(0, 4, 0, 4) };
            _sesRows = new StackPanel { Name = "cavo-elenco" };
            var bNew = Ui.Btn("Nuova lavorazione…", () => _ = NewSession(false), true); bNew.Name = "cavo-lavorazione-nuova";
            var bOpen = Ui.Btn("Apri / importa…", () => _ = OpenSession()); bOpen.Name = "cavo-lavorazione-apri";
            ToolTip.SetTip(bOpen, "Riapre una lavorazione salvata (session.json, oppure riepilogo.csv con i soli valori di riepilogo) per continuarla.");
            var bCmp = Ui.Btn("Confronta con lo storico…", () => _ = CompareSessions()); bCmp.Name = "cavo-lavorazione-confronta";
            var bBase = Ui.Btn("Cartella lavorazioni…", () => _ = ChooseBase()); bBase.Name = "cavo-lavorazione-cartella-base";
            ToolTip.SetTip(bBase, "Opzione: cambia la cartella in cui vengono create le lavorazioni (predefinita: iSINAPSi-networKING-Dati\\Lavorazioni accanto all'exe).");
            var bDir = Ui.Btn("Apri cartella", () => { if (_session != null && Directory.Exists(_session.Folder)) ExportOpener.OpenFolder(_ctx, _session.Folder); }); bDir.Name = "cavo-lavorazione-cartella";
            _btnShow = Ui.Btn("Mostra", () => { var e = Selected(); if (e?.Result != null) Show(e.Result); }); _btnShow.Name = "cavo-riga-mostra";
            _btnRepeat = Ui.Btn("Ripeti prova", () => _ = Repeat()); _btnRepeat.Name = "cavo-riga-ripeti";
            _btnRename = Ui.Btn("Rinomina…", () => _ = Rename()); _btnRename.Name = "cavo-riga-rinomina";
            _btnEdit = Ui.Btn("Modifica dati…", () => _ = EditSelected()); _btnEdit.Name = "cavo-riga-modifica";
            ToolTip.SetTip(_btnEdit, "Modifica cavo, presa / punto rete, lunghezza, categoria, note, cliente e tecnico della misura selezionata. I valori misurati restano bloccati; ogni modifica è registrata e i rapporti la segnalano come «modificata».");
            _btnDelete = Ui.Btn("Elimina…", () => _ = Delete()); _btnDelete.Name = "cavo-riga-elimina";
            _opSes = new OperationBar(_ctx, "cavo-lavorazione", "esportazione lavorazione") { CustomExport = SessionExport };
            ToolTip.SetTip(_opSes.CsvButton, "Riepilogo CSV: una riga per cavo e per taratura (UTF-8, separatore ;).");
            ToolTip.SetTip(_opSes.HtmlButton, "Riepilogo HTML: totali, taratura, tabella dei cavi e tachimetri compatti.");
            ToolTip.SetTip(_opSes.PdfButton, "PDF riepilogo: una tabella con tutti i cavi, totali per esito, taratura e tachimetri compatti.");
            // alpha13: i tre export di lavorazione (nomi definitivi). Ciascuno scrive PDF + HTML (+ CSV) nella cartella della lavorazione.
            _opSes.CsvButton.IsVisible = _opSes.HtmlButton.IsVisible = _opSes.PdfButton.IsVisible = false;
            var bFull = Ui.Btn("Risultato test completo", () => _ = _opSes.Export("completo"), true); bFull.Name = "cavo-lavorazione-completo";
            ToolTip.SetTip(bFull, "RISULTATO TEST COMPLETO: tutti i cavi con dati e grafici (PDF + HTML + CSV dei dati).");
            var bSyn = Ui.Btn("Risultato test sintetico", () => _ = _opSes.Export("sintetico"), true); bSyn.Name = "cavo-lavorazione-sintetico";
            ToolTip.SetTip(bSyn, "RISULTATO TEST SINTETICO: riepilogo su una sola pagina (PDF + HTML + CSV di riepilogo).");
            var bRel = Ui.Btn("Relazione tecnica test", () => _ = _opSes.Export("relazione"), true); bRel.Name = "cavo-lavorazione-relazione";
            ToolTip.SetTip(bRel, "RELAZIONE TECNICA TEST: documento per il cliente con strumentazione, metodo, esito, anomalie e interventi consigliati (PDF + HTML).");
            // 16.10 (interfaccia ridotta): i controlli restano gli stessi (stessi nomi); la disposizione nei tre passi è in CableModule.Steps.cs
            _sesHead = new Grid();
            _sesTable = new ScrollViewer { Name = "cavo-tabella-scorrevole", HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = new StackPanel { Children = { new Border { BorderBrush = Ui.Border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 2), Child = _sesHead }, _sesRows } } };
            _bSesNew = bNew; _bSesOpen = bOpen; _bSesCmp = bCmp; _bSesDir = bDir; _bSesBase = bBase; _bSesFull = bFull; _bSesSyn = bSyn; _bSesRel = bRel;
            CalibrationPanel();
        }
        private Grid _sesHead = null!; private ScrollViewer _sesTable = null!;
        private Button _bSesNew = null!, _bSesOpen = null!, _bSesCmp = null!, _bSesDir = null!, _bSesBase = null!, _bSesFull = null!, _bSesSyn = null!, _bSesRel = null!;

        private CableSessionEntry? Selected() => _session?.Entries.FirstOrDefault(e => e.Id == _selId);

        internal void ShowSession()
        {
            if (_sesRows == null) return;
            _sesRows.Children.Clear(); _reasonRows.Clear();
            BuildTableHead();
            var s = _session;
            if (s == null)
            {
                _sesTitle.Text = "Nessuna lavorazione aperta";
                _sesInfo.Text = "Crea una lavorazione (nome del lavoro, cliente, sito): ogni prova finisce nell'elenco e viene salvata nella sua cartella (session.json, riepilogo.csv, dettaglio.csv, riepilogo.txt).";
                _sesTotals.Text = "";
            }
            else
            {
                _sesTitle.Text = s.Title + (s.FromCsv ? "  (importata dal CSV: solo valori di riepilogo)" : "");
                _sesInfo.Text = string.Join(" · ", new[] { s.Customer.Trim().Length > 0 ? "Cliente: " + s.Customer : "", s.Site.Trim().Length > 0 ? "Sito: " + s.Site : "", s.Technician.Trim().Length > 0 ? (s.Technician.TrimStart().StartsWith("Tecnico") ? s.Technician.Trim() : "Tecnico: " + s.Technician.Trim()) : "", "Cartella: " + s.Folder }.Where(x => x.Length > 0));
                _sesTotals.Text = s.TotalsText();
                int n = 0;
                foreach (var e in s.Entries)
                {
                    n++;
                    var g = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", Cols.Select(c => c.w.ToString(System.Globalization.CultureInfo.InvariantCulture)))) };
                    string F(double v, string f = "0") => v < 0 || double.IsNaN(v) ? "—" : SpeedMath.F(v, f);
                    string Pc(double v, double p) => F(v) + (p >= 0 ? $" ({SpeedMath.F(p, "0")}%)" : "") + (v >= 0 ? " · " + SpeedMath.F(v / 8.0, "0.0") + " MB/s" : "");
                    var cells = new[] { n.ToString(), e.Name + (e.Runs > 1 ? $" (ripetuta ×{e.Runs})" : "") + (e.Edited ? " ✎" : ""), e.CategoryText.Replace("categoria non indicata", "n.i."), e.ScaleMbps > 0 ? SpeedGauge.Short(e.ScaleMbps) : "—", e.Mode, e.LinkMbps > 0 ? SpeedGauge.Short(e.LinkMbps) : "n.d.",
                        Pc(e.TcpUp, e.PctUpShown), Pc(e.TcpDown, e.PctDownShown), F(e.UdpLossPct, "0.000"), F(e.JitterMs, "0.00"), e.Errors >= 0 ? e.Errors.ToString() : "n.d.", e.VerdictText, e.At.ToString("dd/MM HH:mm") };
                    if (!Expert) g = SimpleRow(e, n);   // 16.10: Semplice → colonne essenziali (Esperto: tutte, come prima)
                    else
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var t = new TextBlock { Text = cells[i], FontSize = Ui.Fs(12.5), Foreground = i == 11 ? VerdictBrush(e.Verdict) : Ui.Text, FontWeight = i == 1 || i == 11 ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                        // alpha13: il motivo dell'esito (es. scheda senza fili, velocità non leggibile) sempre in tooltip su link ed esito
                        if ((i == 5 || i == 11) && e.Reason.Length > 0) ToolTip.SetTip(t, e.Reason);
                        if (i == 1 && e.Edited) ToolTip.SetTip(t, "Misura modificata dopo la registrazione:\n" + string.Join("\n", CableEntryEditor.Lines(e)));
                        if (i == 5 && e.LinkMbps <= 0) ToolTip.SetTip(t, "Velocità negoziata non letta" + (e.Reason.Length > 0 ? ": " + e.Reason : ".") + (e.Nic.Length > 0 ? $" (scheda: {e.Nic})" : ""));
                        Grid.SetColumn(t, i); g.Children.Add(t);
                    }
                    var id = e.Id;
                    if (e.Verdict is not (CableVerdict.Conforme or CableVerdict.LinkOk) && e.Reason.Length > 0)
                        _reasonRows.Add((n, e.Reason));
                    var b = new Button { Name = "cavo-riga-" + n, Content = g, Padding = new Thickness(4, 3), Margin = new Thickness(0, 1, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                        Background = id == _selId ? new SolidColorBrush(Color.Parse("#26305A")) : Brushes.Transparent, BorderThickness = new Thickness(0) };
                    b.Click += (o, ev) => { _selId = id; ShowSession(); var se = Selected(); if (se?.Result != null && _cts == null) Show(se.Result); };
                    _sesRows.Children.Add(b);
                }
                if (s.Entries.Count == 0) _sesRows.Children.Add(Ui.Label("Nessuna prova ancora: inserisci il nome del cavo o della presa e premi «Avvia test».", true));
            }
            // alpha13: motivo dell'esito sempre visibile per le prove non conformi / non valide / da verificare / LINK KO
            _sesReasons.Text = string.Join("\n", _reasonRows.Select(x => $"N. {x.n}: {x.reason}"));
            _sesReasons.IsVisible = _reasonRows.Count > 0;
            ShowCalibration();
            bool sel = Selected() != null;
            _btnShow.IsEnabled = sel && Selected()!.Result != null; _btnRepeat.IsEnabled = sel; _btnRename.IsEnabled = sel; _btnEdit.IsEnabled = sel; _btnDelete.IsEnabled = sel;
            UpdateStepsSession();
        }

        internal void SaveSession()
        {
            if (_session == null || _session.Folder.Length == 0) return;
            try { CableSessionStore.Save(_session, Stamp); }
            catch (Exception ex) { Diag.Write("Salvataggio lavorazione", ex); _ctx.Notify("⚠ Lavorazione non salvata. " + SafeIo.Describe(ex), true); }
        }

        // ---------------- Test taratura ----------------
        private string _noCalAsked = "";
        private TextBlock _calInfo = null!; private StackPanel _calList = null!; private Button _btnCal = null!; private Border _calBox = null!;

        internal static string CalibrationIntro =>
            "TEST TARATURA\n\nCollegare l'host al server di test con un cordone corto noto buono (oppure direttamente al rack, senza il cavo da provare).\n\n" +
            "La prova misura il tetto reale della catena host + scheda di rete + server di test: TCP nei due sensi e insieme, UDP e ping. Registra modello e driver della scheda e la velocità del link, e segnala anomalie (throughput ben sotto il link, errori, ritrasmissioni, sospetto adattatore USB 2.0).\n\n" +
            "I cavi provati dopo saranno giudicati rispetto a questo tetto (conformi se almeno alla soglia: " + CableEvaluator.ThresholdsText(CableEvaluator.Current) + "), con il valore reale sempre riportato.\n\nAvviare la taratura?";

        private Control CalibrationPanel()
        {
            _calInfo = new TextBlock { Name = "cavo-taratura-info", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text };
            _calList = new StackPanel { Name = "cavo-taratura-elenco", Spacing = 2 };
            _btnCal = Ui.Btn("Esegui taratura…", () => _ = Run(null, true), true); _btnCal.Name = "cavo-taratura-avvia";
            ToolTip.SetTip(_btnCal, "Prova con un cordone corto noto buono fra questo host e il server di test: misura il tetto reale della catena di misura. Si può ripetere: vale l'ultima taratura valida.");
            var sp = new StackPanel { Spacing = 4 };
            sp.Children.Add(new TextBlock { Text = "Taratura della catena di misura", Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold });
            sp.Children.Add(_calInfo); sp.Children.Add(_calList); sp.Children.Add(ReuseControls()); sp.Children.Add(WifiControl()); sp.Children.Add(PerfControl()); sp.Children.Add(Ui.Row(_btnCal));
            _calBox = new Border { Name = "cavo-taratura", BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Margin = new Thickness(0, 8, 0, 8), Child = sp };
            return _calBox;
        }

        internal void ShowCalibration() { ShowCalibrationCore(); UpdateCalRow(); }
        private void ShowCalibrationCore()
        {
            if (_calInfo == null) return;
            _calList.Children.Clear();
            var s = _session;
            _btnCal.IsEnabled = _cts == null;
            _ = RefreshReuseAsync();
            if (s == null) { _calInfo.Text = "Creare una lavorazione, poi eseguire la taratura con un cordone corto noto buono prima dei cavi."; _calInfo.Foreground = Ui.TextDim; _btnCal.Content = "Esegui taratura…"; return; }
            var t = s.Calibration;
            _btnCal.Content = s.Calibrations.Count == 0 ? "Esegui taratura…" : "Rifai taratura…";
            if (t == null)
            {
                _calInfo.Text = "⚠ Nessuna taratura: i cavi sono valutati con le soglie assolute (massimo pratico TCP). Consigliata la taratura prima dei cavi, per escludere i limiti di host, scheda e server di test.";
                _calInfo.Foreground = Ui.Warn;
            }
            else
            {
                _calInfo.Text = $"Taratura attiva {s.CalibrationTag(t.Id)} · {t.CalibrationStatus}{(t.Conditions.Length > 0 ? " · " + t.Conditions : "")} · TCP ↓ {SpeedMath.F(t.TcpDown, "0")} ↑ {SpeedMath.F(t.TcpUp, "0")}" + (t.BidirMbps >= 0 ? $" · insieme {SpeedMath.F(t.BidirMbps, "0")}" : "") + " Mbit/s"
                    + (t.LinkMbps > 0 ? $" · link {SpeedGauge.Short(t.LinkMbps)}" : "") + "\nCavi conformi se almeno alla soglia: " + CableEvaluator.ThresholdsText(CableEvaluator.Current) + " (valore reale sempre riportato).";
                _calInfo.Foreground = t.Anomalies.Count > 0 ? Ui.Warn : Ui.Lime;
            }
            foreach (var c in s.Calibrations)
            {
                var id = c.Id;
                var line = $"{s.CalibrationTag(c.Id)}{(c == t ? " (attiva)" : "")} · {c.At:dd/MM HH:mm} · {c.CalibrationStatus}{(c.Conditions.Length > 0 ? " · " + c.Conditions : "")}{(c.Reused ? $" · RIUSATA da «{c.ReusedFromJob}» del {c.ReusedFromDate:dd/MM/yyyy}" : "")} · ↓ {(c.TcpDown >= 0 ? SpeedMath.F(c.TcpDown, "0") : "—")} ↑ {(c.TcpUp >= 0 ? SpeedMath.F(c.TcpUp, "0") : "—")} Mbit/s"
                    + (c.Nic.Length > 0 ? " · " + c.Nic : "") + (c.Driver.Length > 0 ? " · " + c.Driver : "") + (c.Anomalies.Count > 0 ? "\n   ⚠ " + string.Join("\n   ⚠ ", c.Anomalies) : "");
                var b = new Button { Name = "cavo-taratura-" + s.CalibrationTag(c.Id), Content = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, FontSize = Ui.Fs(12), FontFamily = Ui.Mono, Foreground = c.UsableBaseline ? (c.Anomalies.Count > 0 ? Ui.Warn : Ui.Text) : Ui.TextDim },
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
                ToolTip.SetTip(b, "Mostra la taratura; con un clic la si rende attiva per le prossime prove (se valida).");
                b.Click += (o, e) => { if (_cts != null) return; var ce = s.Calibrations.FirstOrDefault(x => x.Id == id); if (ce == null) return; if (ce.UsableBaseline) { s.CalibrationId = id; SaveSession(); } if (ce.Result != null) Show(ce.Result); ShowCalibration(); };
                _calList.Children.Add(b);
            }
        }

        /// <summary>Taratura della configurazione: base della lavorazione per i cavi; per la taratura TCP nei due sensi, insieme, UDP e ping.</summary>
        internal void PrepareConfig(CableTestConfig c, bool calibration)
        {
            c.IsCalibration = calibration;
            if (calibration) { c.Label = $"Taratura T{(_session?.Calibrations.Count ?? 0) + 1}"; c.Bidir = true; c.Udp = true; if (c.PingCount < 20) c.PingCount = 20; if (c.Seconds < 8) c.Seconds = 8; c.Notes = c.Notes.Length > 0 ? c.Notes : "Cordone corto noto buono"; }
            _session?.ApplyBaseline(c);
        }

        private CableSessionEntry AddCalibration(CableTestResult r)
        {
            var e = CableSessionEntry.From(r, r.Config.Label);
            e.IsCalibration = true;
            if (_session != null)
            {
                _session.Calibrations.Add(e);
                if (e.UsableBaseline) _session.CalibrationId = e.Id;
                _session.Log.Add($"{DateTime.Now:dd/MM/yyyy HH:mm:ss} · {e.Name}: {e.CalibrationStatus}" + (e.UsableBaseline ? $" (↓ {SpeedMath.F(e.TcpDown, "0")} ↑ {SpeedMath.F(e.TcpUp, "0")} Mbit/s)" : ""));
                SaveSession(); ShowSession();
                StoreCalibration(e);
            }
            return e;
        }
        internal CableSessionEntry AddCalibrationForTest(CableTestResult r) { Show(r); return AddCalibration(r); }

        private void AddToSession(CableTestResult r, string? repeatId)
        {
            if (_session == null) return;
            var e = CableSessionEntry.From(r, r.Config.Label);
            var old = repeatId != null ? _session.Entries.FindIndex(x => x.Id == repeatId) : -1;
            if (old >= 0)
            {
                var o = _session.Entries[old]; e.Id = o.Id; e.Runs = o.Runs + 1;
                // alpha17: la ripetizione sostituisce i valori misurati ma conserva il registro delle modifiche e cliente/tecnico propri della misura
                e.Customer = o.Customer; e.Technician = o.Technician; e.Edits = o.Edits;
                if (o.Edited) e.Edits.Add(new CableEdit { Field = "Prova ripetuta", Old = "valori misurati precedenti", New = "valori misurati della nuova prova (×" + e.Runs + ")" });
                _session.Entries[old] = e;
            }
            else _session.Entries.Add(e);
            _selId = e.Id;
            SaveSession();
            ShowSession();
        }

        /// <summary>Finestra «Nuova lavorazione»: nome, cliente, sito, cartella base (scelta), tecnico dal timbro, anteprima cartella.</summary>
        internal async Task<bool> NewSession(bool beforeTest)
        {
            var w = Dialogs.NewWindow("Nuova lavorazione");
            w.Name = "cavo-dialogo-lavorazione";
            var name = Ui.Input("", 380, "es. Uffici piano 1 – cablaggio nuovo"); name.Name = "lav-nome";
            var cust = Ui.Input(_ctx.Data.Cable?.Customer ?? "", 380, "facoltativo"); cust.Name = "lav-cliente";
            var site = Ui.Input(_ctx.Data.Cable?.Location ?? "", 380, "facoltativo, es. Via Roma 1, Milano"); site.Name = "lav-sito";
            // alpha13: nessuna scelta di cartella alla creazione: la lavorazione va in <base>\aaaa-mm-gg_nome (base = accanto all'exe,
            // salvo cambio volontario da «Cartella lavorazioni…»)
            var baseDir = SessionBase();
            var preview = new TextBlock { Name = "lav-anteprima", Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
            void Prev() => preview.Text = "Salvata in: " + Path.Combine(baseDir, DateTime.Now.ToString("yyyy-MM-dd") + "_" + CableSessionStore.SafeName(name.Text)) + "  (se esiste già: _2, _3…)";
            name.TextChanged += (o, e) => Prev(); Prev();
            var stamp = Stamp;
            bool ok = false;
            var err = new TextBlock { Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
            var okB = Ui.Btn("Crea lavorazione", () => { if ((name.Text ?? "").Trim().Length == 0) { err.Text = "Indicare il nome della lavorazione."; return; } ok = true; w.Close(); }, true); okB.IsDefault = true; okB.Name = "lav-crea";
            var cancel = Ui.Btn("Annulla", () => w.Close()); cancel.IsCancel = true;
            var sp = new StackPanel { Margin = new Thickness(18), Spacing = 4, MaxWidth = 640 };
            if (beforeTest) sp.Children.Add(Ui.Label("Prima della prova serve una lavorazione: ogni cavo provato viene aggiunto al suo elenco e salvato nella sua cartella.", true));
            sp.Children.Add(Ui.Label("Nome della lavorazione")); sp.Children.Add(name);
            sp.Children.Add(Ui.Label("Cliente")); sp.Children.Add(cust);
            sp.Children.Add(Ui.Label("Sito / indirizzo")); sp.Children.Add(site);
            sp.Children.Add(Ui.Label(stamp.Length > 0 ? (stamp.StartsWith("Tecnico") ? stamp : "Tecnico: " + stamp) : "Tecnico: timbro non impostato (Personalizzazione)", true));
            sp.Children.Add(preview); sp.Children.Add(err);
            sp.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { okB, cancel } });
            w.Content = sp;
            w.Opened += (o, e) => name.Focus();
            await Dialogs.ShowWindow(w, _ctx.MainWindow);
            if (!ok) return false;
            try
            {
                var bse = baseDir; string note = "";
                if (bse.Length == 0 || string.Equals(bse, CableSessionStore.DefaultBase(), StringComparison.OrdinalIgnoreCase) || string.Equals(bse, CableSessionStore.PeekBase(""), StringComparison.OrdinalIgnoreCase))
                    bse = CableSessionStore.ResolveBase("", out note);
                var folder = CableSessionStore.CreateFolder(bse, name.Text ?? "", DateTime.Now);
                _session = new CableSession { JobName = TechStamp.Clean(name.Text, 80), Customer = TechStamp.Clean(cust.Text, 120), Site = TechStamp.Clean(site.Text, 160), Technician = stamp, AppVersion = Brand.Version, Folder = folder };
                var p = _ctx.Data.Cable ??= new CablePrefs(); p.SessionBase = note.Length > 0 || bse == CableSessionStore.DefaultBase() ? "" : bse; p.LastSession = folder; p.Customer = _session.Customer; _ctx.Save();
                _selId = null;
                SaveSession(); ShowSession();
                ResetTestState(); PublishJob(); _ = ApplyReuseAsync(true);
                _ctx.Status("Lavorazione creata: " + folder);
                // alpha13: niente finestra modale; un solo avviso breve nella barra di stato
                if (note.Length > 0 && !_noteShown) { _noteShown = true; _ctx.Notify("Cartella predefinita non scrivibile: lavorazioni salvate in " + Path.GetDirectoryName(folder), true); }
                return true;
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Cartella della lavorazione non creata. " + SafeIo.Describe(ex), Brand.Name, warning: true); return false; }
        }

        /// <summary>Opzione volontaria: cartella base delle lavorazioni. Il selettore parte dalla cartella dati accanto all'exe.</summary>
        private async Task ChooseBase()
        {
            var w = Dialogs.NewWindow("Cartella lavorazioni"); w.Name = "cavo-dialogo-cartella-base";
            var cur = new TextBlock { Name = "cartella-base-attuale", Text = SessionBase(), TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text, MaxWidth = 560 };
            var err = new TextBlock { Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
            var pick = Ui.Btn("Cambia…", async () =>
            {
                try
                {
                    var start = await w.StorageProvider.TryGetFolderFromPathAsync(Directory.Exists(AppPaths.Data) ? AppPaths.Data : AppPaths.ExeDir);
                    var r = await w.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Cartella base delle lavorazioni", AllowMultiple = false, SuggestedStartLocation = start });
                    var p = r.FirstOrDefault()?.TryGetLocalPath(); if (string.IsNullOrEmpty(p)) return;
                    SetBase(p, out var e); err.Text = e; cur.Text = SessionBase();
                }
                catch (Exception ex) { Diag.Write("Scelta cartella", ex); err.Text = "Cartella non utilizzabile. " + SafeIo.Describe(ex); }
            }, true);
            var def = Ui.Btn("Predefinita (accanto all'exe)", () => { SetBase("", out var e); err.Text = e; cur.Text = SessionBase(); });
            var close = Ui.Btn("Chiudi", () => w.Close()); close.IsCancel = true;
            w.Content = new StackPanel { Margin = new Thickness(18), Spacing = 6, MaxWidth = 640, Children = { Ui.Label("Le nuove lavorazioni vengono create in:"), cur, err, Ui.Row(pick, def, close) } };
            await Dialogs.ShowWindow(w, _ctx.MainWindow);
        }
        /// <summary>Imposta la cartella base (vuoto = predefinita accanto all'exe); rifiuta cartelle temporanee o non scrivibili.</summary>
        internal bool SetBase(string path, out string error)
        {
            error = "";
            var p = _ctx.Data.Cable ??= new CablePrefs();
            if (string.IsNullOrWhiteSpace(path)) { p.SessionBase = ""; _ctx.Save(); return true; }
            if (LaunchCheck.CheckChosen(path, Path.GetTempPath()) is { } why) { error = why; return false; }
            p.SessionBase = Path.GetFullPath(path); _ctx.Save(); return true;
        }

        /// <summary>Solo test e banco: crea la lavorazione senza finestra.</summary>
        internal void NewSessionForTest(string baseDir, string name, string customer = "", string site = "")
        {
            var folder = CableSessionStore.CreateFolder(baseDir, name, DateTime.Now);
            _session = new CableSession { JobName = name, Customer = customer, Site = site, Technician = Stamp, AppVersion = Brand.Version, Folder = folder };
            ResetTestState(); SaveSession(); ShowSession();
        }
        internal void AddForTest(CableTestResult r) { Show(r); AddToSession(r, null); }
        internal void OpenSessionForTest(string path) { _session = CableSessionStore.Load(path); ResetTestState(); ShowSession(); }

        private async Task<string?> PickSessionFile(string title)
        {
            var types = new List<FilePickerFileType> { new FilePickerFileType("Lavorazione (session.json, riepilogo.csv)") { Patterns = new[] { "session.json", "*.json", "*.csv" } } };
            var start = await _ctx.MainWindow.StorageProvider.TryGetFolderFromPathAsync(SessionBase());
            var files = await _ctx.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = types, SuggestedStartLocation = start });
            return files.FirstOrDefault()?.TryGetLocalPath();
        }

        private async Task OpenSession()
        {
            if (_cts != null) return;
            try
            {
                var p = await PickSessionFile("Apri o importa una lavorazione");
                if (string.IsNullOrEmpty(p)) return;
                _session = CableSessionStore.Load(p); ResetTestState();
                if (_session.FromCsv) await Dialogs.Show(_ctx.MainWindow, "Importata da riepilogo.csv: sono disponibili solo i valori di riepilogo (niente grafici né dati estesi). Le nuove prove verranno salvate in session.json nella stessa cartella.", Brand.Name);
                ShowSession();
                var last = _session.Entries.LastOrDefault(e => e.Result != null); if (last != null) { _selId = last.Id; Show(last.Result!); ShowSession(); }
                var pr = _ctx.Data.Cable ??= new CablePrefs(); pr.LastSession = _session.Folder; _ctx.Save(); PublishJob(); _ = ApplyReuseAsync(true);
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Lavorazione non letta. " + SafeIo.Describe(ex, null, reading: true), Brand.Name, warning: true); }
        }

        private async Task Repeat()
        {
            var e = Selected(); if (e == null || _cts != null) return;
            _label.Text = e.Name; _notes.Text = e.Notes; _loc.Text = e.Location; if (_outlet != null) _outlet.Text = e.Outlet;
            if (e.Category <= CableCategory.NonIndicata) { _catProgrammatic = true; try { _cat.SelectedIndex = (int)e.Category; } finally { _catProgrammatic = false; } }
            await Run(e.Id);
        }

        private async Task Rename()
        {
            var e = Selected(); if (e == null) return;
            var (ok, v, _) = await Dialogs.Prompt(_ctx.MainWindow, "Rinomina", $"Nuovo nome per «{e.Name}»:", false);
            if (!ok || v.Trim().Length == 0) return;
            RenameSelected(v);
        }
        internal void RenameSelected(string v)
        {
            var e = Selected(); if (e == null) return;
            e.Name = TechStamp.Clean(v, 80); if (e.Result != null) e.Result.Config.Label = e.Name;
            SaveSession(); ShowSession();
        }
        private async Task Delete()
        {
            var e = Selected(); if (e == null) return;
            if (await Dialogs.Show(_ctx.MainWindow, $"Eliminare dalla lavorazione la prova «{e.Name}» ({e.VerdictText}, {e.At:dd/MM HH:mm})?", Brand.Name, yesNo: true, warning: true, defaultNo: true) != DlgResult.Yes) return;
            DeleteSelected();
        }
        internal void DeleteSelected() { if (_session == null || Selected() == null) return; _session.Entries.RemoveAll(x => x.Id == _selId); _selId = null; SaveSession(); ShowSession(); }
        internal void SelectRow(int index) { if (_session != null && index >= 0 && index < _session.Entries.Count) { _selId = _session.Entries[index].Id; ShowSession(); } }

        /// <summary>csv = riepilogo CSV · html = PDF esteso · pdf = PDF riepilogo (pulsanti rinominati sulla barra della lavorazione).</summary>
        internal Task<string?> SessionExportFromTest(string kind) => SessionExport(kind);
        private async Task<string?> SessionExport(string kind)
        {
            if (_session == null || _session.Entries.Count == 0) { await Dialogs.Show(_ctx.MainWindow, "Nessuna prova nella lavorazione da esportare.", Brand.Name); return null; }
            var s = _session; var stamp = Stamp;
            SaveSession();
            string path;
            // 16.10 (interfaccia ridotta): «tipo:formato» (es. «sintetico:pdf») scrive un solo formato dal menu «Esporta…»; senza formato tutti, come prima
            string fmt = ""; { var ci = kind.IndexOf(':'); if (ci > 0) { fmt = kind[(ci + 1)..]; kind = kind[..ci]; } }
            bool W(string f) => fmt.Length == 0 || fmt == f;
            string Fmts(bool csvToo) => fmt.Length > 0 ? fmt.ToUpperInvariant() : csvToo ? "PDF + HTML + CSV" : "PDF + HTML";
            try
            {
                var date = SafeIo.Stamp(DateTime.Now);
                if (kind == "cliente")
                {   // alpha16.8: scheda per il cliente (HTML + PDF)
                    var name = ClientSheet.Stem + "_" + date;
                    path = CableSessionStore.FreeFile(s.Folder, name, ".pdf");
                    name = Path.GetFileNameWithoutExtension(path);
                    _opSes.Start(ClientSheet.Title);
                    var lg = PdfReport.LoadLogo();
                    var (cpdf, chtml) = await Task.Run(() => (W("pdf") ? ClientSheet.Pdf(s, stamp, lg) : null, W("html") ? ClientSheet.Html(s, stamp) : null));
                    if (chtml != null) SafeIo.WriteAllText(Path.Combine(s.Folder, name + ".html"), chtml, new UTF8Encoding(false));
                    if (cpdf != null) SafeIo.WriteAllBytes(path, cpdf); else path = Path.Combine(s.Folder, name + ".html");
                    _opSes.Finish("salvato: " + name + " (" + Fmts(false) + ")");
                }
                else if (kind is "completo" or "sintetico" or "relazione")
                {
                    var (stem, label) = kind == "completo" ? (CableSessionExports.CompleteStem, CableSessionExports.CompleteTitle)
                        : kind == "sintetico" ? (CableSessionExports.SyntheticStem, CableSessionExports.SyntheticTitle) : (CableSessionExports.ReportStem, CableSessionExports.ReportTitle);
                    var name = stem + "_" + date;
                    path = CableSessionStore.FreeFile(s.Folder, name, ".pdf");
                    name = Path.GetFileNameWithoutExtension(path); // stesso nome per PDF, HTML e CSV
                    _opSes.Start(label);
                    var logo = PdfReport.LoadLogo();
                    var (pdf, html, csv) = await Task.Run(() => kind == "completo"
                        ? (CableSessionExports.CompletePdf(s, stamp, logo, (i, n) => Avalonia.Threading.Dispatcher.UIThread.Post(() => _opSes.Report(100.0 * i / n * 0.95, $"cavo {Math.Min(i, n - 1)} di {n - 1}"))), CableSessionExports.CompleteHtml(s, stamp), CableSessionExports.CompleteCsv(s))
                        : kind == "sintetico" ? (CableSessionExports.SyntheticPdf(s, stamp, logo), CableSessionExports.SyntheticHtml(s, stamp), CableSessionStore.SummaryCsvText(s))
                        : (CableSessionExports.ReportPdf(s, stamp, logo, OtherSections()), CableSessionExports.ReportHtml(s, stamp, OtherSections()), (string?)null));
                    if (W("html")) SafeIo.WriteAllText(Path.Combine(s.Folder, name + ".html"), html, new UTF8Encoding(false));
                    if (csv != null && W("csv")) SafeIo.WriteAllText(Path.Combine(s.Folder, name + ".csv"), csv, new UTF8Encoding(true));
                    if (W("pdf")) SafeIo.WriteAllBytes(path, pdf); else path = Path.Combine(s.Folder, name + "." + fmt);
                    _opSes.Finish("salvato: " + name + " (" + Fmts(csv != null) + ")");
                }
                else if (kind == "csv") { path = CableSessionStore.FreeFile(s.Folder, "riepilogo_" + date, ".csv"); SafeIo.WriteAllText(path, CableSessionStore.SummaryCsvText(s), new UTF8Encoding(true)); }
                else if (kind == "html") { path = CableSessionStore.FreeFile(s.Folder, "riepilogo_" + date, ".html"); var html = await Task.Run(() => CableSessionReport.Html(s, stamp)); SafeIo.WriteAllText(path, html, new UTF8Encoding(false)); }
                else
                {
                    bool ext = kind == "pdf-esteso";
                    path = CableSessionStore.FreeFile(s.Folder, (ext ? "rapporto-esteso_" : "riepilogo_") + date, ".pdf");
                    _opSes.Start(ext ? "PDF esteso: un capitolo per cavo" : "PDF riepilogo");
                    var logo = PdfReport.LoadLogo();
                    var bytes = await Task.Run(() => ext
                        ? CableSessionReport.ExtendedPdf(s, stamp, logo, (i, n) => Avalonia.Threading.Dispatcher.UIThread.Post(() => _opSes.Report(100.0 * i / n * 0.98, $"cavo {Math.Min(i, n - 1)} di {n - 1}")))
                        : CableSessionReport.SummaryPdf(s, stamp, logo));
                    SafeIo.WriteAllBytes(path, bytes);
                    _opSes.Finish("salvato: " + Path.GetFileName(path));
                }
            }
            catch (Exception ex) { Diag.Write("Esportazione lavorazione", ex); _opSes.Finish("non riuscita", ok: false); await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
            FileLog.Write("Esportato " + path);
            _ctx.Notify("Esportato nella cartella della lavorazione: " + path, false);
            return path;
        }

        /// <summary>Solo test e banco: esporta i due PDF della lavorazione nella sua cartella.</summary>
        internal (string summary, string extended) ExportSessionForTest()
        {
            var s = _session!; var logo = PdfReport.LoadLogo();
            var a = CableSessionStore.FreeFile(s.Folder, "riepilogo", ".pdf"); SafeIo.WriteAllBytes(a, CableSessionReport.SummaryPdf(s, Stamp, logo));
            var b = CableSessionStore.FreeFile(s.Folder, "rapporto-esteso", ".pdf"); SafeIo.WriteAllBytes(b, CableSessionReport.ExtendedPdf(s, Stamp, logo));
            return (a, b);
        }

        // ------------------------------------------------------------------ confronto
        private async Task CompareSessions()
        {
            try
            {
                CableSession? a = _session;
                if (a == null) { var pa = await PickSessionFile("Prima lavorazione (più vecchia)"); if (string.IsNullOrEmpty(pa)) return; a = CableSessionStore.Load(pa); }
                var pb = await PickSessionFile(_session != null ? "Lavorazione da confrontare con quella aperta" : "Seconda lavorazione");
                if (string.IsNullOrEmpty(pb)) return;
                var b = CableSessionStore.Load(pb);
                if (_session != null && b.Created < a.Created) (a, b) = (b, a);   // 1 = più vecchia
                await ShowCompare(a, b);
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Confronto non riuscito. " + SafeIo.Describe(ex, null, reading: true), Brand.Name, warning: true); }
        }

        internal Window BuildCompareWindow(CableSession a, CableSession b)
        {
            var rows = CableCompare.Compare(a, b);
            var w = Dialogs.NewWindow("Confronto lavorazioni"); w.Name = "cavo-confronto"; w.SizeToContent = SizeToContent.Manual; w.Width = 1640; w.Height = 640; w.CanResize = true;
            var widths = new[] { 180, 115, 115, 60, 60, 62, 60, 60, 62, 62, 62, 66, 76, 60, 62, 62, 300 };
            Grid Line(IReadOnlyList<string> cells, bool head, CableCompareRow? r)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", widths)) , Margin = new Thickness(0, 1, 0, 1) };
                for (int i = 0; i < cells.Count; i++)
                {
                    IBrush fg = head ? Ui.Lime : Ui.Text;
                    if (!head && r != null)
                    {
                        if (i == 1 && r.A != null) fg = VerdictBrush(r.A.Verdict);
                        if (i == 2 && r.B != null) fg = VerdictBrush(r.B.Verdict);
                        if ((i == 5 || i == 8) && cells[i].StartsWith("-")) fg = Ui.Err;
                        if ((i == 5 || i == 8) && cells[i].StartsWith("+")) fg = Ui.Lime;
                        if (i == cells.Count - 1 && (r.VerdictChanged || r.BaselineDiffers)) fg = Ui.Warn;
                    }
                    var t = new TextBlock { Text = cells[i], Foreground = fg, FontSize = Ui.Fs(12.5), FontWeight = head || i == 0 ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
                    Grid.SetColumn(t, i); g.Children.Add(t);
                }
                return g;
            }
            var list = new StackPanel { Name = "confronto-righe" };
            list.Children.Add(Line(CableCompare.Columns, true, null));
            foreach (var r in rows) list.Children.Add(Line(CableCompare.Cells(r), false, r));
            var status = new TextBlock { Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap };
            string Folder() => _session != null && Directory.Exists(_session.Folder) ? _session.Folder : Directory.Exists(b.Folder) ? b.Folder : AppPaths.Exports;
            var pdf = Ui.Btn("Esporta PDF", () =>
            {
                try { var p = CableSessionStore.FreeFile(Folder(), "confronto_" + SafeIo.Stamp(DateTime.Now), ".pdf"); SafeIo.WriteAllBytes(p, CableSessionReport.ComparePdf(a, b, rows, Stamp, PdfReport.LoadLogo())); status.Text = "Salvato: " + p; FileLog.Write("Esportato " + p); }
                catch (Exception ex) { status.Text = "Non riuscito. " + SafeIo.Describe(ex); }
            }, true);
            pdf.Name = "confronto-pdf";
            var csv = Ui.Btn("Esporta CSV", () =>
            {
                try { var p = CableSessionStore.FreeFile(Folder(), "confronto_" + SafeIo.Stamp(DateTime.Now), ".csv"); SafeIo.WriteAllText(p, CableCompare.Csv(a, b, rows), new UTF8Encoding(true)); status.Text = "Salvato: " + p; FileLog.Write("Esportato " + p); }
                catch (Exception ex) { status.Text = "Non riuscito. " + SafeIo.Describe(ex); }
            });
            csv.Name = "confronto-csv";
            var close = Ui.Btn("Chiudi", () => w.Close()); close.IsCancel = true;
            var (ta, wa, ba, ia) = a.Totals(); var (tb, wb, bb, ib) = b.Totals();
            var sp = new DockPanel { Margin = new Thickness(16) };
            var top = new StackPanel();
            top.Children.Add(new TextBlock { Text = "Confronto per nome del cavo / presa", Foreground = Ui.Lime, FontSize = Ui.Fs(17), FontWeight = FontWeight.SemiBold });
            top.Children.Add(Ui.Label($"1: {a.Title} ({a.Created:dd/MM/yyyy}) — {ta} conformi, {wa} da verificare, {ba} non conformi" + (ia > 0 ? $", {ia} non valide" : ""), true));
            top.Children.Add(Ui.Label($"2: {b.Title} ({b.Created:dd/MM/yyyy}) — {tb} conformi, {wb} da verificare, {bb} non conformi" + (ib > 0 ? $", {ib} non valide" : ""), true));
            top.Children.Add(Ui.Label($"Abbinati: {rows.Count(r => r.A != null && r.B != null)} · solo nella prima: {rows.Count(r => r.B == null)} · solo nella seconda: {rows.Count(r => r.A == null)} · esiti cambiati: {rows.Count(r => r.VerdictChanged)} · Δ = seconda − prima", true));
            string Tar(CableSession x) { var t = x.Calibration; return t == null ? "nessuna taratura (soglie assolute)" : $"↓ {SpeedMath.F(t.TcpDown, "0")} · ↑ {SpeedMath.F(t.TcpUp, "0")} Mbit/s" + (t.Nic.Length > 0 ? " · " + t.Nic : ""); }
            top.Children.Add(Ui.Label($"Taratura — 1: {Tar(a)} · 2: {Tar(b)}", true));
            var bn = CableCompare.BaselineNote(a, b);
            if (bn.Length > 0) top.Children.Add(new TextBlock { Name = "confronto-tarature-diverse", Text = bn, Foreground = Ui.Warn, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) });
            DockPanel.SetDock(top, Dock.Top); sp.Children.Add(top);
            var bottom = new StackPanel { Children = { Ui.Row(pdf, csv, close), status } }; DockPanel.SetDock(bottom, Dock.Bottom); sp.Children.Add(bottom);
            sp.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
            w.Content = sp;
            return w;
        }

        private async Task ShowCompare(CableSession a, CableSession b) => await Dialogs.ShowWindow(BuildCompareWindow(a, b), _ctx.MainWindow);
        internal Task ShowCompareForTest(CableSession a, CableSession b) { var w = BuildCompareWindow(a, b); w.Show(_ctx.MainWindow); return Task.CompletedTask; }
    }
}
