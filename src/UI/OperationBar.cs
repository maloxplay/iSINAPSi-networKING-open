// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking.Report;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// Componente comune (alpha4, regola generale): barra di avanzamento con percentuale reale oppure «indeterminata»
    /// dichiarata, tempo mm:ss che scorre durante l'operazione e si FISSA alla fine, ed esportazione del risultato in
    /// CSV, HTML e PDF (timbro del tecnico solo se impostato, firma fissa sempre; il file non si apre da solo).
    /// Ogni modulo con operazioni lunghe o risultati la usa; uitests verifica che ci sia in tutti i moduli previsti.
    /// </summary>
    internal sealed class OperationBar : StackPanel
    {
        /// <summary>Orologio sostituibile nei test.</summary>
        internal static Func<DateTime> Now = () => DateTime.UtcNow;

        private readonly NkContext _ctx;
        private readonly string _prefix;
        private readonly ProgressBar _bar;
        private readonly TextBlock _pct, _time, _phase, _count;
        private readonly DispatcherTimer _tick;
        private DateTime _t0;
        private TimeSpan _frozen;
        public Button CsvButton { get; }
        public Button ApriFileButton { get; }
        public Button ApriCartellaButton { get; }
        private readonly TextBlock _lastFile;
        /// <summary>Percorso dell'ultimo file esportato da questa barra (null finché non si esporta).</summary>
        public string? LastExport { get; private set; }
        public Button HtmlButton { get; }
        public Button PdfButton { get; }
        /// <summary>Risultato da esportare (null = nessun risultato ancora).</summary>
        public Func<SimpleReport?>? Result { get; set; }
        /// <summary>Esportazione propria del modulo (es. report di scansione con cliente e sede) al posto di <see cref="Result"/>.</summary>
        public Func<string, Task<string?>>? CustomExport { get; set; }
        public bool Running { get; private set; }
        /// <summary>
        /// alpha14.2 (t655u): interruzione comune. Se impostata, durante l'operazione la barra mostra «Interrompi (Esc)» (se
        /// <see cref="ShowStopButton"/>) e il tasto Esc nella finestra principale interrompe le operazioni in corso visibili.
        /// </summary>
        public Action? Cancel { get; set; }
        /// <summary>false quando il modulo ha già un proprio pulsante «Ferma» accanto ad «Avvia» (Esc funziona comunque).</summary>
        public bool ShowStopButton { get; set; } = true;
        public Button StopButton { get; }
        /// <summary>16.17: riga delle esportazioni (CSV/HTML/PDF, «Apri file/cartella»), spostabile altrove (TVCC: resta al passo 4 mentre l'avanzamento va al passo 1).</summary>
        public Control ExportsRow { get; private set; } = null!;
        /// <summary>16.17: stacca la riga delle esportazioni dalla barra e la restituisce.</summary>
        public Control DetachExports() { Children.Remove(ExportsRow); return ExportsRow; }
        public bool CancelRequested { get; private set; }
        private static readonly System.Collections.Generic.List<WeakReference<OperationBar>> _all = new();
        /// <summary>Barre esistenti ancora vive (per Esc e per i test).</summary>
        internal static System.Collections.Generic.List<OperationBar> Live()
        {
            var l = new System.Collections.Generic.List<OperationBar>();
            lock (_all) { _all.RemoveAll(w => !w.TryGetTarget(out _)); foreach (var w in _all) if (w.TryGetTarget(out var b)) l.Add(b); }
            return l;
        }
        /// <summary>Esc: interrompe le operazioni in corso nella pagina visibile. Restituisce quante.</summary>
        internal static int CancelVisible()
        {
            int n = 0;
            foreach (var b in Live()) if (b.Running && b.Cancel != null && b.IsEffectivelyVisible && TopLevel.GetTopLevel(b) != null) { b.RequestCancel(); n++; }
            return n;
        }
        /// <summary>Chiede l'interruzione (pulsante o Esc): il modulo chiude l'operazione con Finish(..., interrupted: true).</summary>
        public void RequestCancel()
        {
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(RequestCancel); return; }
            if (!Running || Cancel == null) return;
            CancelRequested = true; StopButton.IsEnabled = false; _phase.Text = "interruzione in corso…";
            try { Cancel(); } catch (Exception ex) { Diag.Write("Interruzione " + Operation, ex); }
        }
        public bool Indeterminate => _bar.IsIndeterminate;
        public double Percent => _bar.Value;
        public bool HasProgress { get; }
        public string Operation { get; }
        public string TimeText => _time.Text ?? "";
        public string PercentText => _pct.Text ?? "";
        public string PhaseText => _phase.Text ?? "";

        public OperationBar(NkContext ctx, string prefix, string operation, bool progress = true)
        {
            _ctx = ctx; _prefix = prefix; Operation = operation; HasProgress = progress;
            Name = prefix + "-operazione"; Orientation = Orientation.Vertical; Margin = new Thickness(0, 2, 0, 4);
            _bar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 8, MinWidth = 260, Width = 320, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = Ui.Lime, Name = prefix + "-barra" };
            _pct = new TextBlock { Text = "", MinWidth = 70, FontFamily = Ui.Mono, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, Name = prefix + "-percentuale" };
            _time = new TextBlock { Text = "00:00", MinWidth = 52, FontFamily = Ui.Mono, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, Name = prefix + "-tempo" };
            ToolTip.SetTip(_time, "Tempo trascorso (mm:ss); si ferma alla fine dell'operazione.");
            _phase = new TextBlock { Text = "", Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 0), Name = prefix + "-fase" };
            _count = new TextBlock { Text = "", Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Name = prefix + "-trovati", IsVisible = false };
            CsvButton = Ui.Btn("Esporta CSV", () => _ = Export("csv")); CsvButton.Name = prefix + "-csv"; ToolTip.SetTip(CsvButton, "Salva i risultati in formato CSV (tabella apribile con Excel o LibreOffice).");
            HtmlButton = Ui.Btn("Esporta HTML", () => _ = Export("html")); HtmlButton.Name = prefix + "-html"; ToolTip.SetTip(HtmlButton, "Salva il rapporto completo in formato HTML apribile nel browser.");
            PdfButton = Ui.Btn("Esporta PDF", () => _ = Export("pdf")); PdfButton.Name = prefix + "-pdf"; ToolTip.SetTip(PdfButton, "Genera e salva il rapporto pronto da stampare o consegnare in PDF.");
            // alpha5: dopo un'esportazione riuscita compaiono «Apri file» e «Apri cartella»; aprono SOLO su clic
            ApriFileButton = Ui.Btn("Apri file", OnOpenFileClick); ApriFileButton.Name = prefix + "-apri-file"; ApriFileButton.IsVisible = false;
            ApriCartellaButton = Ui.Btn("Apri cartella", OnOpenFolderClick); ApriCartellaButton.Name = prefix + "-apri-cartella"; ApriCartellaButton.IsVisible = false;
            ToolTip.SetTip(ApriFileButton, "Apre l'ultimo file esportato con il programma predefinito (solo su clic)."); ToolTip.SetTip(ApriCartellaButton, "Apre la cartella Esportazioni con il file selezionato (solo su clic).");
            _lastFile = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "", Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 6), Name = prefix + "-ultimo-export", IsVisible = false };
            StopButton = Ui.Btn("Interrompi (Esc)", RequestCancel); StopButton.Name = prefix + "-interrompi"; StopButton.IsVisible = false;
            ToolTip.SetTip(StopButton, "Interrompe l'operazione in corso; i risultati già raccolti restano visibili ed esportabili.");
            lock (_all) _all.Add(new WeakReference<OperationBar>(this));
            var exports = Ui.Row(CsvButton, HtmlButton, PdfButton, ApriFileButton, ApriCartellaButton, _lastFile);
            if (progress)
            {
                var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                row.Children.Add(_bar); row.Children.Add(_pct); row.Children.Add(new TextBlock { Text = "⏱", Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) }); row.Children.Add(_time); row.Children.Add(StopButton); row.Children.Add(_count); row.Children.Add(_phase);
                Children.Add(row);
            }
            ExportsRow = exports; Children.Add(exports);
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _tick.Tick += (o, e) => UpdateTime();
        }

        public static string Mmss(TimeSpan t) { if (t < TimeSpan.Zero) t = TimeSpan.Zero; return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}"; }

        /// <summary>Avvia: percentuale 0 oppure barra indeterminata (dichiarata nel testo).</summary>
        public void Start(string phase, bool indeterminate = false)
        {
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Start(phase, indeterminate)); return; } // alpha14.2: chiamabile da qualsiasi thread (prima: crash da thread di lavoro)
            Running = true; _t0 = Now(); _frozen = TimeSpan.Zero;
            _bar.IsIndeterminate = indeterminate; _bar.Value = 0;
            _pct.Text = indeterminate ? "in corso" : "0%";
            ToolTip.SetTip(_bar, indeterminate ? "Durata non prevedibile: avanzamento indeterminato (si ferma con il pulsante Ferma)." : "Avanzamento reale");
            _phase.Text = phase; _phase.Foreground = Ui.TextDim;
            _time.Text = "00:00"; _tick.Start(); _count.Text = ""; _count.IsVisible = false;
            CancelRequested = false; StopButton.IsEnabled = true; StopButton.IsVisible = Cancel != null && ShowStopButton && HasProgress;
        }

        /// <summary>Percentuale reale 0-100 (passa da indeterminata a determinata se serve).</summary>
        public void Report(double percent, string? phase = null)
        {
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Report(percent, phase)); return; } // alpha14.2: chiamabile da qualsiasi thread (prima: crash da thread di lavoro)
            if (!Running) return;
            if (double.IsNaN(percent)) percent = 0;
            percent = Math.Clamp(percent, 0, 100);
            _bar.IsIndeterminate = false; _bar.Value = percent;
            _pct.Text = percent.ToString(percent < 10 && percent > 0 && percent % 1 != 0 ? "0.0" : "0") + "%";
            if (phase != null) _phase.Text = phase;
            UpdateTime();
        }

        /// <summary>16.16 · Contatore in tempo reale (es. «12 dispositivi trovati»), accanto alla fase. Chiamabile da qualsiasi thread.</summary>
        public void Count(int n, string label)
        {
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Count(n, label)); return; }
            _count.Text = n + " " + label; _count.IsVisible = true;
        }
        public string CountText => _count.IsVisible ? _count.Text ?? "" : "";

        public void Phase(string phase) { if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Phase(phase)); return; } _phase.Text = phase; UpdateTime(); }

        /// <summary>Fine: il tempo resta fisso; percentuale 100% se completata, invariata se interrotta.</summary>
        public void Finish(string phase, bool ok = true, bool interrupted = false)
        {
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Finish(phase, ok, interrupted)); return; } // alpha14.2: chiamabile da qualsiasi thread (prima: crash da thread di lavoro)
            if (Running) _frozen = Now() - _t0;
            Running = false; _tick.Stop(); StopButton.IsVisible = false;
            _bar.IsIndeterminate = false;
            if (ok && !interrupted) { _bar.Value = 100; _pct.Text = "100%"; }
            else if (_pct.Text == "in corso") _pct.Text = interrupted ? "interrotto" : "errore";
            _time.Text = Mmss(_frozen);
            _phase.Text = phase + " · durata " + Mmss(_frozen);
            _phase.Foreground = ok && !interrupted ? Ui.Lime : Ui.Warn;
        }

        public TimeSpan Elapsed => Running ? Now() - _t0 : _frozen;

        private void UpdateTime() { if (Running) _time.Text = Mmss(Now() - _t0); }

        // gli UNICI punti che aprono qualcosa: gestori dei clic (guardia nei test)
        private void OnOpenFileClick() { if (LastExport != null) ExportOpener.OpenFile(_ctx, LastExport); }
        private void OnOpenFolderClick() { if (LastExport != null) ExportOpener.OpenFolder(_ctx, LastExport); }

        /// <summary>alpha13: dimentica l'ultima esportazione (nuova lavorazione): pulsanti «Apri» nascosti.</summary>
        public void ClearExport() { if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(ClearExport); return; } LastExport = null; _lastFile.Text = ""; _lastFile.IsVisible = false; ApriFileButton.IsVisible = ApriCartellaButton.IsVisible = false; }

        /// <summary>alpha14: file creato fuori dai tre pulsanti (es. PNG/SVG della mappa): «Apri file/cartella» come per gli altri.</summary>
        public void ShowExport(string? path) => Exported(path);
        private void Exported(string? path)
        {
            if (path == null) return;
            LastExport = path;
            _lastFile.Text = System.IO.Path.GetFileName(path); _lastFile.IsVisible = true;
            ApriFileButton.IsVisible = ApriCartellaButton.IsVisible = true;
        }

        internal async Task Export(string kind)
        {
            if (CustomExport != null) { Exported(await CustomExport(kind)); return; }
            SimpleReport? r = null;
            try { r = Result?.Invoke(); } catch (Exception ex) { Diag.Write("Esportazione " + Operation, ex); }
            if (r == null) { await Dialogs.Show(_ctx.MainWindow, "Nessun risultato da esportare: eseguire prima l'operazione «" + Operation + "».", Brand.Name); return; }
            if (r.Rows.TrueForAll(x => x.key != "Durata") && _frozen > TimeSpan.Zero) r.Rows.Add(("Durata", Mmss(_frozen)));
            Exported(await Exporter.Save(_ctx, r, _prefix, kind));
        }
    }
}
