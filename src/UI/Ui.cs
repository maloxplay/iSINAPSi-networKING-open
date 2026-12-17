// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// Identità visiva iSINAPSi networKING: fondo ardesia scura come PCXX1, viola #6D28D9 (intestazione, voce attiva, pulsante principale),
    /// verde acido #B0FF00 (titoli, stati OK). Contrasti su #0F172A: testo #E2E8F0 14,5:1 · verde 15,6:1 · bianco su viola 7,1:1.
    /// Interfaccia costruita in codice (nessuno XAML), stile Fluent scuro di Avalonia.
    /// </summary>
    internal static class Ui
    {
        public static readonly Color CBgApp = Color.Parse("#0F172A"), CBgPanel = Color.Parse("#111827"), CBgInput = Color.Parse("#0B1220"),
            CBorder = Color.Parse("#334155"), CPurple = Color.Parse("#6D28D9"), CLime = Color.Parse("#B0FF00"), CText = Color.Parse("#E2E8F0"),
            CTextDim = Color.Parse("#94A3B8"), CWarn = Color.Parse("#F59E0B"), CErr = Color.Parse("#F87171"), CTermBg = Color.Parse("#0B0F19"), CTermFg = Color.Parse("#D8DEE9");
        public static readonly IBrush BgApp = new SolidColorBrush(CBgApp), BgPanel = new SolidColorBrush(CBgPanel), BgInput = new SolidColorBrush(CBgInput),
            Border = new SolidColorBrush(CBorder), Purple = new SolidColorBrush(CPurple), Lime = new SolidColorBrush(CLime), Text = new SolidColorBrush(CText),
            TextDim = new SolidColorBrush(CTextDim), Warn = new SolidColorBrush(CWarn), Err = new SolidColorBrush(CErr);
        /// <summary>alpha14.2 (t631u): +1 pt a TUTTI i caratteri dell'interfaccia (i grafici hanno già +2,5 pt in ChartText).</summary>
        public const double FontBoost = 1;
        public static double Fs(double s) => s + FontBoost;
        /// <summary>Carattere base dei controlli Fluent (14 → 15).</summary>
        public const double BaseFont = 14 + FontBoost;
        public static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, monospace");

        public static Button Btn(string text, Action? click = null, bool primary = false)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(12, 5), VerticalAlignment = VerticalAlignment.Center };
            if (primary) { b.Background = Purple; b.Foreground = Brushes.White; }
            if (click != null) b.Click += (s, e) => click();
            return b;
        }

        public static TextBlock Label(string text, bool dim = false) => new TextBlock { Text = text, Foreground = dim ? TextDim : Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), TextWrapping = TextWrapping.Wrap };
        public static TextBlock Title(string text) => new TextBlock { Text = text, Foreground = Lime, FontSize = Ui.Fs(18), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
        public static TextBox Input(string text = "", double width = 200, string? watermark = null) => new TextBox { Text = text, Width = width, Margin = new Thickness(0, 0, 8, 6), PlaceholderText = watermark };
        public static CheckBox Check(string text, bool on = false) => new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 0, 12, 6) };

        public static ComboBox Combo(double width, IEnumerable<object> items, int selected = 0)
        {
            var c = new ComboBox { Width = width, Margin = new Thickness(0, 0, 8, 6), ItemsSource = items.ToList() };
            c.SelectedIndex = selected;
            return c;
        }

        public static TextBox Output() => new TextBox { IsReadOnly = true, AcceptsReturn = true, FontFamily = Mono, FontSize = Ui.Fs(13), TextWrapping = TextWrapping.NoWrap, Background = BgInput };

        public static WrapPanel Row(params Control[] items)
        {
            var p = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
            foreach (var i in items) p.Children.Add(i);
            return p;
        }

        /// <summary>16.11: sezioni in riquadri con bordo e sfondo come i pulsanti (sfondo ardesia chiaro, bordo viola).</summary>
        public static readonly IBrush BoxBg = new SolidColorBrush(Color.Parse("#1E293B"));
        public static Border Card(Control content) => new Border { Background = BoxBg, BorderBrush = Purple, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 10), Child = content };
        /// <summary>Titolo di sezione in un riquadro a forma di pulsante (testo verde acido su fondo ardesia, bordo viola).</summary>
        public static Border TitleBox(string text) => new Border
        {
            Background = BoxBg, BorderBrush = Purple, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8), Margin = new Thickness(0, 0, 0, 10),
            Child = new TextBlock { Text = text, Foreground = Lime, FontSize = Fs(20), FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap }
        };
        /// <summary>Testo di una sezione in un riquadro: sfondo e bordo come un pulsante, testo chiaro e giustificato (senza sillabazione).</summary>
        public static Border NoteBox(string text, bool dim = false) => Boxed(new TextBlock { Text = text, Foreground = dim ? TextDim : Text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Justify });
        /// <summary>Mette un testo (anche aggiornato dopo) dentro il riquadro: il TextBlock resta lo stesso, cambia solo la cornice.</summary>
        public static Border Boxed(TextBlock t)
        {
            t.Margin = new Thickness(0); t.FontSize = Fs(14);
            return new Border { Background = BoxBg, BorderBrush = Purple, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8), Margin = new Thickness(0, 0, 0, 8), Child = t };
        }

        /// <summary>alpha12: chiama <paramref name="apply"/>(stretto) quando la larghezza del controllo scende sotto / sale sopra la soglia (layout adattivo).</summary>
        public static void OnNarrow(Control c, double breakpoint, Action<bool> apply)
        {
            bool? last = null;
            c.SizeChanged += (s, e) => { var n = e.NewSize.Width < breakpoint; if (n != last) { last = n; apply(n); } };
        }

        public static Window? Owner(Control c) => TopLevel.GetTopLevel(c) as Window;
    }

    internal enum DlgResult { None, Ok, Yes, No, Cancel }

    /// <summary>Finestre di dialogo modali minime (Avalonia non ha una MessageBox di sistema).</summary>
    internal static class Dialogs
    {
        public static async Task<DlgResult> Show(Window? owner, string text, string title, bool yesNo = false, bool warning = false, bool defaultNo = true)
        {
            var w = NewWindow(title);
            DlgResult r = yesNo ? DlgResult.No : DlgResult.Ok;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            if (yesNo)
            {
                var yes = Ui.Btn("Sì", () => { r = DlgResult.Yes; w.Close(); }, !defaultNo);
                var no = Ui.Btn("No", () => { r = DlgResult.No; w.Close(); }, defaultNo);
                buttons.Children.Add(yes); buttons.Children.Add(no);
                (defaultNo ? no : yes).IsDefault = true; no.IsCancel = true;
            }
            else { var ok = Ui.Btn("OK", () => { r = DlgResult.Ok; w.Close(); }, true); ok.IsDefault = true; ok.IsCancel = true; buttons.Children.Add(ok); }
            w.Content = new StackPanel
            {
                Margin = new Thickness(18), MaxWidth = 620,
                Children = { new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = warning ? Ui.Warn : Ui.Text }, buttons }
            };
            await ShowWindow(w, owner);
            return r;
        }

        /// <summary>alpha13: scelta fra più pulsanti con testo esplicito; restituisce l'indice premuto (-1 = finestra chiusa).</summary>
        public static async Task<int> Choose(Window? owner, string text, string title, params string[] options)
        {
            var w = NewWindow(title); int r = -1;
            var buttons = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            for (int i = 0; i < options.Length; i++) { int k = i; var b = Ui.Btn(options[i], () => { r = k; w.Close(); }, i == 0); b.Name = "scelta-" + i; if (i == 0) b.IsDefault = true; buttons.Children.Add(b); }
            var cancel = Ui.Btn("Annulla", () => { r = -1; w.Close(); }); cancel.IsCancel = true; buttons.Children.Add(cancel);
            w.Content = new StackPanel { Margin = new Thickness(18), MaxWidth = 620, Children = { new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text }, buttons } };
            await ShowWindow(w, owner);
            return r;
        }

        public static async Task<(bool ok, string value, bool save)> Prompt(Window? owner, string title, string prompt, bool secret, string? saveText = null)
        {
            var w = NewWindow(title);
            var box = new TextBox { Width = 360, PasswordChar = secret ? '●' : '\0' };
            var save = saveText != null ? Ui.Check(saveText) : null;
            bool ok = false;
            var okB = Ui.Btn("OK", () => { ok = true; w.Close(); }, true); okB.IsDefault = true;
            var cancel = Ui.Btn("Annulla", () => w.Close()); cancel.IsCancel = true;
            var sp = new StackPanel { Margin = new Thickness(18), Spacing = 8 };
            sp.Children.Add(Ui.Label(prompt)); sp.Children.Add(box);
            if (save != null) sp.Children.Add(save);
            sp.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { okB, cancel } });
            w.Content = sp;
            w.Opened += (s, e) => box.Focus();
            await ShowWindow(w, owner);
            var v = box.Text ?? ""; box.Text = "";
            return (ok, v, save?.IsChecked == true);
        }

        /// <summary>alpha7: un campo per ogni prompt keyboard-interactive (password, OTP/MFA…). I prompt con echo mostrano il testo.</summary>
        public static async Task<(bool ok, List<string> values, bool save)> PromptMany(Window? owner, string title, string intro, IReadOnlyList<(string label, bool secret)> prompts, string? saveText = null, string? prefill = null)
        {
            var w = NewWindow(title);
            var boxes = new List<TextBox>();
            var save = saveText != null ? Ui.Check(saveText) : null;
            bool ok = false;
            var okB = Ui.Btn("OK", () => { ok = true; w.Close(); }, true); okB.IsDefault = true;
            var cancel = Ui.Btn("Annulla", () => w.Close()); cancel.IsCancel = true;
            var sp = new StackPanel { Margin = new Thickness(18), Spacing = 8, MaxWidth = 520 };
            if (!string.IsNullOrWhiteSpace(intro)) sp.Children.Add(Ui.Label(intro, true));
            foreach (var (label, secret) in prompts)
            {
                sp.Children.Add(Ui.Label(label));
                var box = new TextBox { Width = 360, PasswordChar = secret ? '●' : '\0' };
                if (!secret && !string.IsNullOrEmpty(prefill)) box.Text = prefill;
                if (secret && !string.IsNullOrEmpty(prefill) && prompts.Count == 1) box.Text = prefill;
                boxes.Add(box); sp.Children.Add(box);
            }
            if (save != null) sp.Children.Add(save);
            sp.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { okB, cancel } });
            w.Content = sp;
            w.Opened += (s, e) => { if (boxes.Count > 0) boxes[0].Focus(); };
            await ShowWindow(w, owner);
            var values = boxes.Select(b => b.Text ?? "").ToList();
            foreach (var b in boxes) b.Text = "";
            return (ok, values, save?.IsChecked == true);
        }

        /// <summary>Sblocco TOFU: la connessione resta bloccata finché l'utente non ribatte esattamente l'host.</summary>
        public static async Task<(bool ok, string typed)> ConfirmHostUnlock(Window? owner, string title, string text, string hostHint)
        {
            var w = NewWindow(title);
            var box = new TextBox { Width = 360, Watermark = "Digitare l'host per sbloccare: " + hostHint };
            bool ok = false;
            var okB = Ui.Btn("Sostituisci la chiave e connetti", () => { ok = true; w.Close(); }, true);
            var cancel = Ui.Btn("Annulla (resta bloccato)", () => w.Close()); cancel.IsCancel = true; cancel.IsDefault = true;
            var sp = new StackPanel { Margin = new Thickness(18), Spacing = 8, MaxWidth = 620 };
            sp.Children.Add(new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Warn });
            sp.Children.Add(Ui.Label("Per sbloccare, ribattere il nome o l'indirizzo dell'host («" + hostHint + "»)."));
            sp.Children.Add(box);
            sp.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { okB, cancel } });
            w.Content = sp;
            w.Opened += (s, e) => box.Focus();
            await ShowWindow(w, owner);
            var typed = box.Text ?? ""; box.Text = "";
            return (ok, typed);
        }

        /// <summary>alpha12: le finestre di dialogo si ridimensionano (CanResize) e non escono mai dallo schermo; il contenuto scorre se serve.</summary>
        public static Window NewWindow(string title) => new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = true, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.BgApp, ShowInTaskbar = false, MinWidth = 320, MinHeight = 140
        };

        /// <summary>Area utile dello schermo (in punti logici, già divisa per la scala DPI) dello schermo della finestra indicata.</summary>
        public static Size WorkArea(Window? w)
        {
            try
            {
                var scr = w?.Screens.ScreenFromWindow(w) ?? w?.Screens.Primary;
                if (scr != null) { var s = scr.Scaling > 0 ? scr.Scaling : 1; return new Size(scr.WorkingArea.Width / s, scr.WorkingArea.Height / s); }
            }
            catch { }
            return new Size(1280, 720);
        }

        /// <summary>Limita la finestra al 94% dello schermo; con SizeToContent avvolge il contenuto in uno ScrollViewer verticale.</summary>
        public static void FitToScreen(Window w, Window? owner)
        {
            var area = WorkArea(owner ?? w);
            double maxW = Math.Max(320, area.Width * 0.94), maxH = Math.Max(240, area.Height * 0.94);
            w.MaxWidth = maxW; w.MaxHeight = maxH;
            if (!double.IsNaN(w.Width) && w.Width > maxW) w.Width = maxW;
            if (!double.IsNaN(w.Height) && w.Height > maxH) w.Height = maxH;
            if (w.MinWidth > maxW) w.MinWidth = maxW;
            if (w.SizeToContent != SizeToContent.Manual && w.Content is Control c && c is not ScrollViewer && c is not DockPanel && c is not Grid)
            { w.Content = null; w.Content = new ScrollViewer { Content = c, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto }; }
        }

        public static async Task ShowWindow(Window w, Window? owner)
        {
            FitToScreen(w, owner);
            if (owner != null) await w.ShowDialog(owner);
            else { var tcs = new TaskCompletionSource(); w.Closed += (s, e) => tcs.TrySetResult(); w.Show(); await tcs.Task; }
        }
    }
}

namespace ISinapsiNetworking.UI
{
    /// <summary>alpha15 v8: menu contestuale «Copia» (tasto destro) con gli appunti di Avalonia, per schede di rete, elenco dispositivi, tabelle e mappa.</summary>
    internal static class CopyMenus
    {
        /// <summary>Ultimo testo copiato (serve ai test: gli appunti di sistema non esistono nei test senza finestra).</summary>
        public static string Last = "";
        public static Task Copy(Control host, string text) { Last = text; return TerminalView.SetClipboard(host, text); }
        public static ContextMenu Build(Control host, IEnumerable<(string label, string value)> items)
        {
            var m = new ContextMenu();
            foreach (var (label, value) in items.Where(i => (i.value ?? "").Length > 0))
            {
                var v = value; var mi = new MenuItem { Header = label, Name = "copia-" + m.Items.Count };
                mi.Click += (_, _) => _ = Copy(host, v); m.Items.Add(mi);
            }
            return m;
        }
        public static void Attach(Control target, Func<IEnumerable<(string label, string value)>> items)
        {
            target.ContextRequested += (o, e) =>
            {
                var m = Build(target, items()); if (m.Items.Count == 0) return;
                target.ContextMenu = m; m.Open(target); e.Handled = true;
            };
        }
        /// <summary>Colonne (intestazione, proprietà) di una tabella a colonne di testo.</summary>
        public static List<(string header, string path)> Columns(DataGrid g) =>
            g.Columns.OfType<DataGridBoundColumn>().Select(c => (c.Header?.ToString() ?? "", (c.Binding as Avalonia.Data.ReflectionBinding)?.Path ?? "")).Where(c => c.Item2.Length > 0).ToList();
        public static string RowText(object item, IEnumerable<string> paths) =>
            string.Join("\t", paths.Select(p => item.GetType().GetProperty(p)?.GetValue(item)?.ToString() ?? ""));
        /// <summary>Voci standard di una tabella: cella non nota, riga con tabulazioni, intera tabella con intestazioni.</summary>
        public static IEnumerable<(string label, string value)> GridItems(DataGrid g)
        {
            var cols = Columns(g); var item = g.SelectedItem;
            if (item != null)
            {
                foreach (var (h, p) in cols) { var v = item.GetType().GetProperty(p)?.GetValue(item)?.ToString() ?? ""; if (v.Length > 0) yield return ("Copia " + h.ToLowerInvariant() + ": " + (v.Length > 40 ? v[..40] + "…" : v), v); }
                yield return ("Copia riga (tabulazioni)", RowText(item, cols.Select(c => c.path)));
            }
            var all = (g.ItemsSource as System.Collections.IEnumerable)?.Cast<object>().ToList() ?? new List<object>();
            if (all.Count > 0) yield return ("Copia tutta la tabella", string.Join("\n", new[] { string.Join("\t", cols.Select(c => c.header)) }.Concat(all.Select(i => RowText(i, cols.Select(c => c.path))))));
        }
    }
}
