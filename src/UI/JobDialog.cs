// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// alpha14: «Lavorazione» all'avvio (e dal pulsante «Cambia» della barra superiore): Nuovo lavoro (nome, cliente, luogo/indirizzo,
    /// tecnico, note, data automatica), Riapri lavoro esistente (elenco dalla cartella dati) oppure Salta. La lavorazione scelta
    /// diventa globale per tutte le sezioni.
    /// </summary>
    internal static class JobDialog
    {
        /// <summary>Mostrata all'avvio del programma (disattivata nei test automatici e nei mockup).</summary>
        internal static bool AtStartup = true;

        internal static Window Build(NkContext ctx, Action<JobInfo?, bool> done, bool startup)
        {
            var w = Dialogs.NewWindow(startup ? "Lavorazione · " + Brand.Name : "Cambia lavorazione"); w.Name = "lavoro-dialogo"; w.MinWidth = 420;
            var tabs = new TabControl { Name = "lavoro-schede" };
            // --- nuovo
            var name = Ui.Input("", 420, "es. Uffici Rossi – cablaggio piano terra"); name.Name = "lavoro-nome";
            var cust = Ui.Input(ctx.Data.Cable?.Customer ?? "", 420, "Cliente"); cust.Name = "lavoro-cliente";
            var site = Ui.Input("", 420, "Luogo / indirizzo"); site.Name = "lavoro-luogo";
            var tech = Ui.Input(ctx.Data.Stamp?.Text() ?? "", 420, "Tecnico"); tech.Name = "lavoro-tecnico";
            var notes = new TextBox { Name = "lavoro-note", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 70, Width = 420, Watermark = "Note (facoltative)", Margin = new Thickness(0, 0, 0, 6) };
            foreach (var t in new[] { name, cust, site, tech }) { t.MinWidth = 220; t.HorizontalAlignment = HorizontalAlignment.Stretch; }
            notes.MinWidth = 220; notes.HorizontalAlignment = HorizontalAlignment.Stretch;
            var err = new TextBlock { Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap };
            var create = Ui.Btn("Crea e usa questo lavoro", () =>
            {
                try
                {
                    if ((name.Text ?? "").Trim().Length == 0) { err.Text = "Indicare il nome del lavoro."; return; }
                    var j = JobStore.Create(ctx.JobsBase, name.Text ?? "", cust.Text ?? "", site.Text ?? "", tech.Text ?? "", notes.Text ?? "");
                    done(j, true); w.Close();
                }
                catch (Exception ex) { err.Text = "Cartella del lavoro non creata. " + SafeIo.Describe(ex); }
            }, true); create.Name = "lavoro-crea"; create.IsDefault = true;
            var newPanel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 8, 0, 0), Children = {
                Ui.Label("Nome del lavoro"), name, Ui.Label("Cliente"), cust, Ui.Label("Luogo / indirizzo"), site, Ui.Label("Tecnico"), tech, Ui.Label("Note"), notes,
                Ui.Label("Data: " + DateTime.Now.ToString("dd/MM/yyyy") + " (automatica) · cartella in " + ctx.JobsBase, true), err, Ui.Row(create) } };
            // --- riapri
            var jobs = JobStore.List(ctx.JobsBase);
            var list = new ListBox { Name = "lavoro-elenco", MaxHeight = 320, MinHeight = 120, ItemsSource = jobs.Select(j => $"{j.Created:dd/MM/yyyy}  ·  {j.Short}").ToList() };
            if (jobs.Count > 0) list.SelectedIndex = 0;
            var open = Ui.Btn("Riapri il lavoro selezionato", () => { if (list.SelectedIndex >= 0 && list.SelectedIndex < jobs.Count) { done(jobs[list.SelectedIndex], false); w.Close(); } }, true); open.Name = "lavoro-riapri";
            list.DoubleTapped += (_, _) => { if (list.SelectedIndex >= 0) { done(jobs[list.SelectedIndex], false); w.Close(); } };
            var openPanel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 8, 0, 0), Children = {
                jobs.Count == 0 ? Ui.Label("Nessuna lavorazione nella cartella dati: crearne una nuova.", true) : Ui.Label($"{jobs.Count} lavorazioni in {ctx.JobsBase}", true), list, Ui.Row(open) } };
            open.IsEnabled = jobs.Count > 0;
            tabs.ItemsSource = new[] { new TabItem { Header = "Nuovo lavoro", Content = newPanel, Name = "lavoro-tab-nuovo" }, new TabItem { Header = "Riapri lavoro esistente", Content = openPanel, Name = "lavoro-tab-riapri" } };
            tabs.SelectedIndex = jobs.Count > 0 && !startup ? 1 : 0;
            var skip = Ui.Btn(startup ? "Salta (nessuna lavorazione)" : "Annulla", () => { done(null, false); w.Close(); }); skip.Name = "lavoro-salta"; skip.IsCancel = true;
            var close = ctx.Job != null && !startup ? Ui.Btn("Chiudi la lavorazione attiva", () => { done(null, true); w.Close(); }) : null;
            var foot = Ui.Row(skip); if (close != null) { close.Name = "lavoro-chiudi"; foot.Children.Add(close); }
            w.Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(18), Spacing = 6, MaxWidth = 640, Children = {
                Ui.Title(startup ? "Con quale lavoro si comincia?" : "Lavorazione"),
                Ui.Label("La lavorazione attiva dà intestazione e cartella comuni a TUTTI i test: cavo, Wi-Fi, speed test, Qualità rete, mappa di rete.", true),
                tabs, foot } } };
            w.Opened += (_, _) => name.Focus();
            return w;
        }

        /// <summary>Mostra la scelta e applica il risultato alla lavorazione globale.</summary>
        internal static async Task Show(NkContext ctx, bool startup)
        {
            JobInfo? chosen = null; bool apply = false; bool closeJob = false;
            var w = Build(ctx, (j, created) => { chosen = j; apply = j != null; closeJob = j == null && created; }, startup);
            await Dialogs.ShowWindow(w, ctx.MainWindow);
            if (apply) ctx.SetJob(chosen); else if (closeJob) ctx.SetJob(null);
        }
    }
}
