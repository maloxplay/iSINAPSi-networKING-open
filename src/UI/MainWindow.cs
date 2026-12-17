// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;

namespace ISinapsiNetworking.UI
{
    /// <summary>Finestra principale: intestazione viola con logo, navigazione a sinistra generata dal registro dei moduli, barra di stato.</summary>
    internal sealed class MainWindow : Window
    {
        private readonly NkContext _ctx;
        private readonly ContentControl _host = new ContentControl();
        private readonly Dictionary<string, Control> _views = new Dictionary<string, Control>();
        private readonly Dictionary<string, Button> _nav = new Dictionary<string, Button>();
        private TextBlock _jobText = null!;
        private void UpdateJob()
        {
            var j = _ctx.Job;
            _jobText.Text = j == null ? "nessuna lavorazione attiva" : j.Short;
            ToolTip.SetTip(_jobText, j == null ? "Nessuna lavorazione: gli export vanno in Esportazioni. «Cambia…» per creare o riaprire un lavoro." : j.Header + "\nCartella: " + j.Folder);
            Title = Brand.Name + " " + Brand.VersionLabel + (j != null ? " — " + j.Name : "");
        }
        private readonly TextBlock _status = new TextBlock { Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private bool _closingConfirmed;

        public MainWindow(AppData data, OuiDb oui)
        {
            // alpha16.7: personalizzazione dei file prodotti e soglie della prova cavo/link, dalle impostazioni salvate
            ISinapsiNetworking.Modules.ReportBrandingPanel.ApplyStored(data);
            CableEvaluator.SetThresholds(data.Cable?.Thr);
            Title = Brand.Name + " " + Brand.VersionLabel;
            Width = 1360; Height = 860; MinWidth = 800; MinHeight = 560;
            Background = Ui.BgApp;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
#if MOCKUP
            Width = 1700; Height = 980;
            // immagini dimostrative a dimensioni diverse (finestra non massimizzata): NK_SIZE=1100x700
            var nks = (Environment.GetEnvironmentVariable("NK_SIZE") ?? "").Split('x');
            if (nks.Length == 2 && int.TryParse(nks[0], out var nkw) && int.TryParse(nks[1], out var nkh)) { MinWidth = Math.Min(MinWidth, nkw); MinHeight = Math.Min(MinHeight, nkh); Width = nkw; Height = nkh; }
#else
            WindowState = WindowState.Maximized; // la tabella dei dispositivi rende al meglio a tutto schermo
#endif
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png"))
                if (s != null) Icon = new WindowIcon(new Bitmap(s));
            _ctx = new NkContext(data, oui, this);
            // alpha14: schede escluse dai test (configurazione dati) e log diagnostico della scelta scheda
            Net.NicSelect.Excluded = () => _ctx.Data.ExcludedNics ?? (ICollection<string>)Array.Empty<string>();
            Net.NicSelect.Log = FileLog.Write;
            _ctx.Status = t => Avalonia.Threading.Dispatcher.UIThread.Post(() => { _status.Text = t; _status.Foreground = Ui.TextDim; _status.FontWeight = FontWeight.Normal; });
            _ctx.Notify = (t, warn) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _status.Text = t; _status.Foreground = warn ? Ui.Warn : Ui.Lime; _status.FontWeight = FontWeight.SemiBold;
                var mine = t; Avalonia.Threading.DispatcherTimer.RunOnce(() => { if (_status.Text == mine) { _status.Foreground = Ui.TextDim; _status.FontWeight = FontWeight.Normal; } }, TimeSpan.FromSeconds(12));
            });
            _ctx.Navigate = Show;
            _ctx.Modules.AddRange(NkContext.Discover());
            foreach (var m in _ctx.Modules)
            {
                try { m.Initialize(_ctx); }
                catch (Exception ex) { Diag.Write("Inizializzazione modulo " + m.Id, ex); FileLog.Write($"Modulo {m.Id} (inizializzazione): {ex.Message}"); }
            }

            // Intestazione
            Image? logo = null;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png"))
                if (s != null) logo = new Image { Source = new Bitmap(s), Width = 40, Height = 40, Margin = new Thickness(0, 0, 12, 0) };
            var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
                new TextBlock { Inlines = new Avalonia.Controls.Documents.InlineCollection { new Avalonia.Controls.Documents.Run("iSINAPSi ") { Foreground = Brushes.White }, new Avalonia.Controls.Documents.Run("networKING") { Foreground = Ui.Lime } }, FontSize = Ui.Fs(20), FontWeight = FontWeight.Bold },
                new TextBlock { Text = Brand.Tagline + " · " + Brand.VersionLabel, Foreground = new SolidColorBrush(Color.Parse("#DDD6FE")), FontSize = Ui.Fs(12), TextWrapping = TextWrapping.Wrap } } };
            // alpha14.2: con i caratteri +1 pt, in finestra stretta il motto va a capo invece di uscire dalla finestra
            SizeChanged += (_, e) => title.MaxWidth = e.NewSize.Width < 1000 ? Math.Max(240, e.NewSize.Width - 460) : double.PositiveInfinity;
            var mode = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#4C1D95")), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = (AppPaths.Launch == LaunchCheck.Kind.Chosen ? "PORTABLE · CARTELLA SCELTA" : AppPaths.Launch != LaunchCheck.Kind.Normal ? "NESSUNA CARTELLA DATI" : AppPaths.DocumentsFallback ? "PORTABLE · DATI NEI DOCUMENTI" : "PORTABLE") + (_ctx.Os.Privileges.IsElevated ? " · AMMINISTRATORE" : ""), Foreground = Ui.Lime, FontSize = Ui.Fs(11), FontWeight = FontWeight.SemiBold },
            };
            var header = new DockPanel { Background = Ui.Purple, MinHeight = 60 };
            var hl = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0) };
            // 16.11: pulsante sempre presente in alto a sinistra per nascondere o far riapparire il menu a sinistra
            _menuBtn = new Button { Name = "menu-pulsante", Content = "\u2630  Menu", FontSize = Ui.Fs(14), FontWeight = FontWeight.SemiBold, Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.Parse("#4C1D95")), Foreground = Ui.Lime, BorderBrush = Ui.Lime, BorderThickness = new Thickness(1) };
            ToolTip.SetTip(_menuBtn, "Mostra o nasconde il menu a sinistra");
            _menuBtn.Click += (_, _) => SetMenu(!MenuVisible);
            hl.Children.Add(_menuBtn);
            if (logo != null) hl.Children.Add(logo);
            hl.Children.Add(title);
            DockPanel.SetDock(mode, Dock.Right); mode.Margin = new Thickness(0, 0, 16, 0);
            // alpha14: lavorazione attiva globale, sempre visibile, con «Cambia»
            _jobText = new TextBlock { Name = "lavoro-attivo", Foreground = Brushes.White, FontSize = Ui.Fs(12), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 460, Margin = new Thickness(0, 0, 8, 0) };
            var jobBtn = new Button { Name = "lavoro-cambia", Content = "Cambia…", FontSize = Ui.Fs(11), Padding = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.Parse("#4C1D95")), Foreground = Ui.Lime };
            jobBtn.Click += (_, _) => _ = JobDialog.Show(_ctx, false);
            var jobBox = new Border { Name = "lavoro-barra", Background = new SolidColorBrush(Color.Parse("#3B0764")), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "LAVORO ", Foreground = Ui.Lime, FontSize = Ui.Fs(11), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, _jobText, jobBtn } } };
            DockPanel.SetDock(jobBox, Dock.Right);
            _ctx.JobChanged += UpdateJob; UpdateJob();
            header.Children.Add(mode); header.Children.Add(jobBox); header.Children.Add(hl);

            // Navigazione
            var nav = new StackPanel { Margin = new Thickness(8, 10, 8, 8), Spacing = 2 };
            foreach (var m in _ctx.Modules)
            {
                if (m.Order == 99) nav.Children.Add(new Border { Height = 1, Background = Ui.Border, Margin = new Thickness(4, 8) });
                var b = new Button { Content = m.Title, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, Foreground = Ui.Text, Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(6) };
                var id = m.Id; b.Click += (o, e) => { Show(id); if (HideMenuOnChoice) SetMenu(false); };
                _nav[m.Id] = b; nav.Children.Add(b);
            }
            var roadmap = new TextBlock { Text = "Prossimi blocchi: WAN e failover, centralini VoIP, switch (backup e tabelle MAC), sicurezza in sola lettura, heatmap Wi\u2011Fi su planimetria.", Foreground = Ui.TextDim, FontSize = Ui.Fs(11), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 16, 8, 0) };
            nav.Children.Add(roadmap);
            var navBorder = new Border { Name = "menu-colonna", Width = 220, Background = Ui.BgPanel, BorderBrush = Ui.Border, BorderThickness = new Thickness(0, 0, 1, 0), Child = nav };

            // Barra di stato
            var sign = new TextBlock { Text = Brand.UiFooter, Foreground = Ui.Lime, FontSize = Ui.Fs(11), VerticalAlignment = VerticalAlignment.Center };
            var statusBar = new DockPanel { Height = 26, Background = Ui.BgPanel, Margin = new Thickness(0) };
            DockPanel.SetDock(sign, Dock.Right); sign.Margin = new Thickness(0, 0, 12, 0);
            _status.Margin = new Thickness(12, 0);
            statusBar.Children.Add(sign); statusBar.Children.Add(_status);
            _status.Text = $"Pronto · dati in {AppPaths.Data}";

            var root = new DockPanel();
            DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
            DockPanel.SetDock(statusBar, Dock.Bottom); root.Children.Add(statusBar);
            _navBorder = navBorder;
            DockPanel.SetDock(navBorder, Dock.Left); root.Children.Add(navBorder);
            root.Children.Add(_host);
            Content = root;
            Show(_ctx.Modules[0].Id);
            Closing += OnClosing;
            // alpha14.2 (t655u): Esc interrompe le operazioni lunghe in corso nella pagina visibile (stesso effetto di «Interrompi»)
            AddHandler(KeyDownEvent, (o, e) => { if (e.Key == Avalonia.Input.Key.Escape && !e.Handled && OperationBar.CancelVisible() > 0) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Bubble);
        }

        internal NkContext Context => _ctx;

        // 16.11: menu a scomparsa. Dopo aver scelto una voce la colonna si nasconde e l'area di lavoro si allarga; il pulsante «Menu» in alto a sinistra la fa riapparire.
        private Button _menuBtn = null!; private Border _navBorder = null!;
        /// <summary>Se vero (predefinito) la scelta di una voce nasconde il menu.</summary>
        internal bool HideMenuOnChoice = true;
        internal bool MenuVisible => _navBorder.IsVisible;
        internal void SetMenu(bool visible) { _navBorder.IsVisible = visible; _menuBtn.Content = visible ? "\u2630  Menu" : "\u2630  Menu \u25B8"; }

        public void Show(string id)
        {
            var m = _ctx.Modules.FirstOrDefault(x => x.Id == id); if (m == null) return;
            if (!_views.TryGetValue(id, out var v))
            {
                try { v = m.CreateView(); }
                catch (Exception ex)
                {
                    Diag.Write("Apertura modulo " + m.Id, ex); FileLog.Write($"Modulo {m.Id}: {ex}");
                    v = new SelectableTextBlock
                    {
                        Text = $"Errore nel modulo {m.Title}: {ex.Message}\n\nDettagli tecnici salvati in:\n{Diag.FilePath}\n\nInviare questo file per l'analisi (non contiene password).",
                        Foreground = Ui.Err, Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap,
                    };
                }
                _views[id] = v;
            }
            _host.Content = v;
            foreach (var kv in _nav) { var on = kv.Key == id; kv.Value.Background = on ? Ui.Purple : Brushes.Transparent; kv.Value.Foreground = on ? Brushes.White : Ui.Text; }
        }

        private bool _closersDone;
        /// <summary>
        /// Chiusura con la X. Ogni passo è protetto: un errore viene registrato in Diagnostica ma non blocca la chiusura
        /// (alpha7: l'eccezione di TerminalModule.CloseAll con il Terminale mai aperto mostrava "⚠ Errore: Object reference..."
        /// e lasciava la finestra aperta, perché la chiusura era già stata annullata in attesa dei moduli).
        /// </summary>
        private async void OnClosing(object? sender, WindowClosingEventArgs e)
        {
            if (_closingConfirmed) return;
            try
            {
                var nic = _ctx.Modules.OfType<NicModule>().FirstOrDefault();
                if (nic != null && nic.TemporaryActive)
                {
                    e.Cancel = true;
                    var r = await Dialogs.Show(this, "Un IP temporaneo è ancora attivo. Ripristinare ora la configurazione precedente della scheda prima di chiudere?\n\nSì = ripristina e chiudi · No = chiudi lasciando l'IP temporaneo", Brand.Name, yesNo: true, defaultNo: false);
                    if (r == DlgResult.Yes) { try { await nic.RevertNow(); } catch (Exception ex) { Diag.Write("Chiusura: ripristino IP temporaneo", ex); } }
                }
                var closers = _ctx.Modules.OfType<IClosingModule>().ToList();
                if (closers.Count > 0 && !_closersDone)
                {
                    e.Cancel = true; _closersDone = true;
                    foreach (var c in closers) { try { await c.OnClosingAsync(); } catch (Exception ex) { Diag.Write("Chiusura modulo", ex); } }
                }
                try { _ctx.Modules.OfType<TerminalModule>().FirstOrDefault()?.CloseAll(); } catch (Exception ex) { Diag.Write("Chiusura terminali", ex); }
                try { _ctx.Save(); } catch (Exception ex) { Diag.Write("Chiusura: salvataggio", ex); }
            }
            catch (Exception ex) { Diag.Write("Chiusura", ex); FileLog.Write("Errore in chiusura: " + ex.Message); }
            if (e.Cancel) { _closingConfirmed = true; Close(); }
        }
    }
}
