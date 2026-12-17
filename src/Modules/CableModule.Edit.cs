// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>alpha17: modifica dei parametri di una misura registrata (cavo, presa, lunghezza, categoria, note, cliente, tecnico). I valori misurati restano bloccati;
    /// ogni modifica va nel registro della misura e, se cambiano lunghezza o categoria, l'esito viene ricalcolato.</summary>
    internal sealed partial class CableModule
    {
        private Button _btnEdit = null!;
        /// <summary>Verde acido del download e viola dell'upload (come tachimetro e grafici).</summary>
        private static readonly IBrush DownBrush = new SolidColorBrush(Color.Parse("#B0FF00")), UpBrush = new SolidColorBrush(Color.Parse("#8B5CF6"));

        private async Task EditSelected()
        {
            var e = Selected(); if (e == null || _session == null || _cts != null) return;
            var w = BuildEditWindow(e);
            await Dialogs.ShowWindow(w, _ctx.MainWindow);
        }

        /// <summary>Applica le modifiche alla misura selezionata, salva la lavorazione e aggiorna l'elenco (usato dalla finestra e dai test).</summary>
        internal List<CableEdit> ApplyEdit(CableSessionEntry e, CableEntryEditor.Request q)
        {
            if (_session == null) return new List<CableEdit>();
            var ch = CableEntryEditor.Apply(_session, e, q);
            if (ch.Count > 0) { SaveSession(); ShowSession(); _ctx.Notify($"Misura «{e.Name}» modificata ({ch.Count} {(ch.Count == 1 ? "campo" : "campi")}); esito: {e.VerdictText}.", false); }
            return ch;
        }

        internal Window BuildEditWindow(CableSessionEntry e)
        {
            var s = _session!;
            var w = Dialogs.NewWindow("Modifica misura — " + e.Name); w.Name = "cavo-dialogo-modifica"; w.MinWidth = 640;
            var q0 = CableEntryEditor.FromEntry(s, e);
            TextBox T(string name, string text, string mark) => new TextBox { Name = name, Text = text, Width = 420, PlaceholderText = mark, Margin = new Thickness(0, 0, 0, 6) };
            var name = T("modifica-cavo", q0.Name, "nome del cavo");
            var outlet = T("modifica-presa", q0.Outlet, "es. Ufficio Tributi · presa A16");
            var len = T("modifica-lunghezza", q0.Length, "metri, es. 42,5"); len.Width = 160;
            var lenWarn = new TextBlock { Name = "modifica-lunghezza-avviso", Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, FontSize = Ui.Fs(12), IsVisible = false, Margin = new Thickness(0, 0, 0, 6) };
            ToolTip.SetTip(lenWarn, LengthNormText);   // 16.10: avviso breve, norma nel suggerimento
            var cat = new ComboBox { Name = "modifica-categoria", Width = 200, Margin = new Thickness(0, 0, 0, 6), ItemsSource = CableEntryEditor.Categories.Select(c => (object)CableEvaluator.CategoryName(c)).ToList(), SelectedIndex = Array.IndexOf(CableEntryEditor.Categories, e.Category) };
            var notes = new TextBox { Name = "modifica-note", Text = q0.Notes, Width = 420, Height = 70, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            var cust = T("modifica-cliente", q0.Customer, "cliente");
            var tech = T("modifica-tecnico", q0.Technician, "tecnico");

            var form = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*"), Margin = new Thickness(0, 4, 0, 4) };
            int row = 0;
            void Add(string label, Control c, string? tip = null)
            {
                form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var l = new TextBlock { Text = label, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 8, 0) };
                Grid.SetRow(l, row); Grid.SetColumn(l, 0); Grid.SetRow(c, row); Grid.SetColumn(c, 1); form.Children.Add(l); form.Children.Add(c);
                if (tip != null) ToolTip.SetTip(c, tip);
                row++;
            }
            Add("Cavo", name); Add("Presa / punto rete", outlet);
            Add("Lunghezza (m)", new StackPanel { Children = { len, lenWarn } }, "Facoltativa, numero in metri maggiore di 0 (anche con una cifra decimale).");
            Add("Categoria", cat); Add("Note", notes); Add("Cliente", cust); Add("Tecnico", tech);

            // valori misurati: bloccati (solo lettura)
            string F(double v, string f = "0") => v < 0 || double.IsNaN(v) ? "—" : SpeedMath.F(v, f);
            TextBlock Val(string text, IBrush b, bool bold = true) => new TextBlock { Text = text, Foreground = b, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, FontFamily = Ui.Mono, Margin = new Thickness(0, 0, 18, 2) };
            var measured = new StackPanel { Name = "modifica-misurati", Spacing = 1 };
            measured.Children.Add(new TextBlock { Text = "Valori misurati (bloccati, non modificabili)", Foreground = Ui.TextDim, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var mrow = new WrapPanel();
            mrow.Children.Add(Val($"↓ Download {F(e.TcpDown)} Mbit/s ({F(e.TcpDown / 8.0, "0.0")} MB/s)", DownBrush));
            mrow.Children.Add(Val($"↑ Upload {F(e.TcpUp)} Mbit/s ({F(e.TcpUp / 8.0, "0.0")} MB/s)", UpBrush));
            measured.Children.Add(mrow);
            measured.Children.Add(new TextBlock { Text = $"Link {(e.LinkMbps > 0 ? SpeedGauge.Short(e.LinkMbps) : "n.d.")} · UDP persi {F(e.UdpLossPct, "0.000")}% · jitter {F(e.JitterMs, "0.00")} ms · latenza riposo/carico {F(e.IdlePingMs, "0.00")} / {F(e.LoadPingMs, "0.00")} ms · errori scheda {(e.Errors >= 0 ? e.Errors.ToString() : "n.d.")} · {e.At:dd/MM/yyyy HH:mm}",
                Foreground = Ui.TextDim, FontFamily = Ui.Mono, FontSize = Ui.Fs(12), TextWrapping = TextWrapping.Wrap, MaxWidth = 600 });
            var verdict = new TextBlock { Name = "modifica-esito", Text = "Esito: " + e.VerdictText + (e.Reason.Length > 0 ? " — " + e.Reason : ""), Foreground = VerdictBrush(e.Verdict), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 600, Margin = new Thickness(0, 4, 0, 0) };
            measured.Children.Add(verdict);
            var mbox = new Border { Background = Ui.BgInput, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Margin = new Thickness(0, 6, 0, 6), Child = measured };

            var info = new TextBlock { Name = "modifica-info", Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, MaxWidth = 600, FontSize = Ui.Fs(12),
                Text = e.Result != null ? "Se cambiano lunghezza o categoria, l'esito e le avvertenze vengono ricalcolati con gli stessi valori misurati e le stesse soglie. Ogni modifica è registrata (data e ora, campo, valore prima e dopo)."
                    : "Misura importata dal solo riepilogo CSV: i dati si possono correggere, ma l'esito non si può ricalcolare (mancano i dati misurati completi). Ogni modifica è registrata." };
            var err = new TextBlock { Name = "modifica-errori", Foreground = Ui.Err, TextWrapping = TextWrapping.Wrap, MaxWidth = 600, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
            var hist = new TextBlock { Name = "modifica-cronologia", Foreground = Ui.TextDim, FontFamily = Ui.Mono, FontSize = Ui.Fs(11.5), TextWrapping = TextWrapping.Wrap, MaxWidth = 600, Margin = new Thickness(0, 4, 0, 0) };
            hist.Text = e.Edited ? string.Join("\n", CableEntryEditor.Lines(e)) : "";
            var histBox = new StackPanel { IsVisible = e.Edited, Children = { new TextBlock { Text = "Cronologia delle modifiche", Foreground = Ui.TextDim, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) }, hist } };

            bool saved = false;
            var save = Ui.Btn("Salva modifiche", null, true); save.Name = "modifica-salva"; save.IsDefault = true;
            var cancel = Ui.Btn("Annulla", () => w.Close()); cancel.Name = "modifica-annulla"; cancel.IsCancel = true;
            CableEntryEditor.Request Read() => new CableEntryEditor.Request
            {
                Name = name.Text ?? "", Outlet = outlet.Text ?? "", Length = len.Text ?? "", Notes = notes.Text ?? "", Customer = cust.Text ?? "", Technician = tech.Text ?? "",
                Category = cat.SelectedIndex >= 0 && cat.SelectedIndex < CableEntryEditor.Categories.Length ? CableEntryEditor.Categories[cat.SelectedIndex] : (CableCategory)(-1)
            };
            void Refresh()
            {
                var q = Read(); var errs = CableEntryEditor.Validate(q);
                var lv = CableEntryEditor.ParseLength(q.Length);
                lenWarn.IsVisible = lv is > 90; lenWarn.Text = lv is > 90 ? LengthWarnText : "";
                err.IsVisible = errs.Count > 0; err.Text = string.Join("\n", errs);
                var n = errs.Count == 0 ? CableEntryEditor.Changes(s, e, q).Count : 0;
                save.IsEnabled = errs.Count == 0 && n > 0;
                ToolTip.SetTip(save, errs.Count > 0 ? "Correggere i campi segnalati." : n == 0 ? "Nessuna modifica da salvare." : $"{n} {(n == 1 ? "modifica" : "modifiche")} da salvare.");
            }
            name.TextChanged += (o, a) => Refresh(); outlet.TextChanged += (o, a) => Refresh(); len.TextChanged += (o, a) => Refresh(); notes.TextChanged += (o, a) => Refresh(); cust.TextChanged += (o, a) => Refresh(); tech.TextChanged += (o, a) => Refresh();
            cat.SelectionChanged += (o, a) => Refresh();
            save.Click += (o, a) =>
            {
                var q = Read(); if (CableEntryEditor.Validate(q).Count > 0) return;
                ApplyEdit(e, q); saved = true; w.Close();
            };
            Refresh();
            var sp = new StackPanel { Margin = new Thickness(18), Spacing = 2, MaxWidth = 700 };
            sp.Children.Add(Ui.Title("Modifica misura"));
            sp.Children.Add(new TextBlock { Text = $"{e.Name} · {e.At:dd/MM/yyyy HH:mm} · {e.VerdictText}", Foreground = Ui.TextDim, Margin = new Thickness(0, -4, 0, 6), TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(form); sp.Children.Add(mbox); sp.Children.Add(info); sp.Children.Add(err); sp.Children.Add(histBox);
            sp.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { save, cancel } });
            w.Content = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
            return w;
        }
    }
}
