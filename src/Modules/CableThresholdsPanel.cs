// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// alpha16.7: soglie di conformità della «Prova cavo/link» (rispetto alla taratura e assolute), modificabili dalla pagina «Soglie».
    /// Percentuali a passi di 10 (50-100), perdite 0,1/0,5/1/2/5/10 %, millisecondi interi 1-50; un solo pulsante di ripristino; salvate nelle impostazioni portable.
    /// </summary>
    internal static class CableThresholdsPanel
    {
        private static readonly string[] LossText = CableThresholds.LossSteps.Select(v => v.ToString("0.#", CultureInfo.GetCultureInfo("it-IT")) + " %").ToArray();

        public static Control Build(NkContext ctx)
        {
            var nums = new Dictionary<string, NumericUpDown>(); var combos = new Dictionary<string, ComboBox>();
            var info = new TextBlock { Name = "soglie-cavo-info", TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = Ui.TextDim, Margin = new Thickness(0, 4, 0, 6) };
            var stack = new StackPanel();
            stack.Children.Add(Ui.Label("Si applicano solo alla pagina «Collaudo cavi/link» → «Prova cavo/link» e ai suoi report (non alla «Sessione prese»). Valori predefiniti = quelli storici. Percentuali a passi di 10 (50-100), perdite 0,1/0,5/1/2/5/10 %, tempi in ms interi. Le soglie usate sono riportate in ogni report; quelle diverse dal predefinito sono marcate «soglia personalizzata». La prova nei due sensi insieme è SECONDARIA: sotto soglia aggiunge una nota ma non cambia l'esito.", true));
            string? group = null;
            foreach (var f in CableThresholds.Fields)
            {
                if (f.Group != group) { group = f.Group; stack.Children.Add(new TextBlock { Text = group, Foreground = Ui.Lime, FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 4) }); }
                Control input;
                if (f.Kind == CableThresholds.FieldKind.Loss)
                {
                    var cb = new ComboBox { Name = "soglie-cavo-" + f.Key, Width = 130, Margin = new Thickness(0, 0, 8, 6), ItemsSource = LossText }; combos[f.Key] = cb; input = cb;
                }
                else
                {
                    bool pct = f.Kind == CableThresholds.FieldKind.Pct;
                    var n = new NumericUpDown { Name = "soglie-cavo-" + f.Key, Minimum = (decimal)(pct ? CableThresholds.MinPct : CableThresholds.MinMs), Maximum = (decimal)(pct ? CableThresholds.MaxPct : CableThresholds.MaxMs), Increment = (decimal)(pct ? CableThresholds.StepPct : 1), FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
                    nums[f.Key] = n; input = n;
                }
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 0, 0, 6) };
                var lbl = new TextBlock { Text = f.Label, Foreground = Ui.Text, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                Grid.SetColumn(input, 1);
                var hint = new TextBlock { Text = f.Hint, Foreground = Ui.TextDim, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
                Grid.SetRow(hint, 1); Grid.SetColumnSpan(hint, 2);
                row.Children.Add(lbl); row.Children.Add(input); row.Children.Add(hint);
                stack.Children.Add(row);
            }

            void Fill(CableThresholds t)
            {
                foreach (var f in CableThresholds.Fields)
                {
                    var v = f.Get(t);
                    if (f.Kind == CableThresholds.FieldKind.Loss) combos[f.Key].SelectedIndex = Math.Max(0, Array.FindIndex(CableThresholds.LossSteps, x => Math.Abs(x - v) < 1e-9));
                    else nums[f.Key].Value = (decimal)v;
                }
                var diff = t.Differences();
                info.Text = diff.Count == 0 ? "Soglie in uso: predefinite." : "Soglie in uso: " + diff.Count + " personalizzate (" + string.Join("; ", diff.Select(d => $"{d.label} {d.value}")) + ").";
            }
            CableThresholds Read()
            {
                var t = new CableThresholds();
                foreach (var f in CableThresholds.Fields)
                {
                    if (f.Kind == CableThresholds.FieldKind.Loss) { var i = combos[f.Key].SelectedIndex; f.Set(t, CableThresholds.LossSteps[i < 0 ? 0 : i]); }
                    else f.Set(t, (double)(nums[f.Key].Value ?? (decimal)f.Get(CableThresholds.Defaults)));
                }
                return t.Normalize();
            }
            void Apply(CableThresholds t)
            {
                if (ctx.Data.Cable == null) ctx.Data.Cable = new CablePrefs();
                ctx.Data.Cable.Thr = t; CableEvaluator.SetThresholds(t); ctx.Save(); Fill(t);
            }
            var bSave = Ui.Btn("Salva soglie prova cavo/link", () => { Apply(Read()); info.Text = "Salvate. " + info.Text; info.Foreground = Ui.Lime; }, true); bSave.Name = "soglie-cavo-salva";
            var bReset = Ui.Btn("Valori predefiniti", () => { Apply(new CableThresholds()); info.Foreground = Ui.TextDim; }); bReset.Name = "soglie-cavo-predefiniti";
            Fill((ctx.Data.Cable?.Thr ?? new CableThresholds()).Normalize());
            stack.Children.Add(Ui.Row(bSave, bReset)); stack.Children.Add(info);
            return new StackPanel { Name = "soglie-cavo-pannello", Children = { Ui.Title("Prova cavo/link (rispetto alla taratura e assolute)"), Ui.Card(stack) } };
        }
    }
}
