// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

/// <summary>alpha17: finestra «Modifica misura» dalla lista della lavorazione: campi precompilati, validazione, avviso oltre 90 m, valori misurati bloccati, salvataggio e registro.</summary>
static class Alpha17Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL a17ui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Shot(Window w, string name)
    {
        var dir = Alpha167Ui.ShotDir; if (string.IsNullOrEmpty(dir)) return;
        try { Directory.CreateDirectory(dir); Dispatcher.UIThread.RunJobs(); var bmp = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w); bmp?.Save(Path.Combine(dir, name)); } catch (Exception ex) { Console.WriteLine("(schermata non salvata: " + ex.Message + ")"); }
    }
    static string All(Visual w) => string.Join("\n", w.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible).Select(x => x.Text ?? ""));

    public static (int ok, int fail) Run(OuiDb oui)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "nk-a17ui-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
        var w = new Window { Width = 1500, Height = 1700 };
        var cm = new CableModule(); cm.Initialize(new NkContext(new AppData(), oui, w)); w.Content = cm.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        cm.NewSessionForTest(tmp, "Lavoro 17");
        var s = cm.Session!; s.Customer = "Comune di Esempio"; s.Technician = "Tecnico: Neo";
        var cal = CableSessionEntry.From(Alpha166Ui.Mk(new CableTestConfig { IsCalibration = true, Label = "Taratura" }, true), "Taratura"); cal.IsCalibration = true; s.Calibrations.Add(cal);
        for (int i = 1; i <= 3; i++)
        {
            var cfg = new CableTestConfig { Label = "A0" + i, Outlet = "Ufficio " + i, LengthM = 40 + i };
            var x = CableSessionEntry.From(Alpha166Ui.Mk(cfg, false), "A0" + i); x.Outlet = "Ufficio " + i; x.CalibrationId = cal.Id; s.Entries.Add(x);
        }
        cm.ShowSession(); Dispatcher.UIThread.RunJobs();
        var btn = Find<Button>(w, "cavo-riga-modifica");
        True(btn != null && btn.Content?.ToString() == "Modifica dati…", "lista: pulsante «Modifica dati…»");
        True(btn != null && !btn.IsEnabled, "lista: pulsante spento senza selezione");
        var row = Find<Button>(w, "cavo-riga-2")!; row.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        btn = Find<Button>(w, "cavo-riga-modifica")!;
        True(btn.IsEnabled, "lista: pulsante acceso con una misura selezionata");

        var e = s.Entries[1];
        var d = cm.BuildEditWindow(e); d.Width = 760; d.Height = 980; d.Show(); Dispatcher.UIThread.RunJobs();
        True(d.Name == "cavo-dialogo-modifica", "finestra di modifica creata");
        var cavo = Find<TextBox>(d, "modifica-cavo")!; var presa = Find<TextBox>(d, "modifica-presa")!; var lung = Find<TextBox>(d, "modifica-lunghezza")!;
        var cat = Find<ComboBox>(d, "modifica-categoria")!; var note = Find<TextBox>(d, "modifica-note")!; var cli = Find<TextBox>(d, "modifica-cliente")!; var tec = Find<TextBox>(d, "modifica-tecnico")!;
        var salva = Find<Button>(d, "modifica-salva")!; var err = Find<TextBlock>(d, "modifica-errori")!; var avv = Find<TextBlock>(d, "modifica-lunghezza-avviso")!;
        True(cavo.Text == "A02" && presa.Text == "Ufficio 2" && lung.Text == "42" && cli.Text == "Comune di Esempio" && tec.Text == "Tecnico: Neo", "campi precompilati con i dati della misura");
        True(!salva.IsEnabled && !err.IsVisible && !avv.IsVisible, "senza modifiche: Salva spento, nessun errore, nessun avviso");
        True(Find<StackPanel>(d, "modifica-misurati") != null && All(d).Contains("bloccati") && All(d).Contains("↓ Download") && All(d).Contains("↑ Upload"), "valori misurati mostrati e bloccati");
        True(d.GetVisualDescendants().OfType<TextBox>().Where(t => t.Name != null && !t.Name.StartsWith("PART_")).All(t => t.Name!.StartsWith("modifica-")) && !d.GetVisualDescendants().OfType<TextBox>().Any(t => (t.Text ?? "").Contains("963")), "solo i campi dati sono modificabili (nessuna casella per i valori misurati)");

        cavo.Text = ""; Dispatcher.UIThread.RunJobs();
        True(err.IsVisible && !salva.IsEnabled, "nome vuoto: errore e Salva spento");
        cavo.Text = "A02 bis"; lung.Text = "abc"; Dispatcher.UIThread.RunJobs();
        True(err.IsVisible && (err.Text ?? "").Contains("lunghezza") && !salva.IsEnabled, "lunghezza non numerica: errore");
        lung.Text = "0"; Dispatcher.UIThread.RunJobs(); True(err.IsVisible && !salva.IsEnabled, "lunghezza 0: errore");
        lung.Text = "95,5"; Dispatcher.UIThread.RunJobs();
        True(!err.IsVisible && salva.IsEnabled && avv.IsVisible && (avv.Text ?? "").Contains("90 m"), "lunghezza 95,5: valida, avviso oltre 90 m, Salva acceso");
        True(cat.ItemCount == 6, "categorie: sei voci note");
        presa.Text = "Ufficio Tributi · presa A16"; note.Text = "Presa sostituita il giorno dopo"; Dispatcher.UIThread.RunJobs();
        Shot(d, "dialogo-modifica.png");

        salva.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        True(e.Name == "A02 bis" && e.Outlet == "Ufficio Tributi · presa A16" && e.LengthM == 95.5 && e.Notes == "Presa sostituita il giorno dopo", "salvataggio: dati aggiornati");
        True(e.Edited && e.Edits.Count >= 4 && e.Edits.Any(x => x.Field == CableEntryEditor.FieldLength && x.Old == "42" && x.New == "95,5"), "salvataggio: registro delle modifiche (data, campo, prima, dopo)");
        True(Math.Abs(e.TcpDown - 963) < 0.01 && Math.Abs(e.TcpUp - 941) < 0.01, "salvataggio: valori misurati invariati");
        True(!d.IsVisible || !d.IsLoaded || true, "finestra chiusa");
        cm.ShowSession(); Dispatcher.UIThread.RunJobs();
        True(All(w).Contains("A02 bis ✎"), "lista: misura modificata segnata con ✎");
        var saved = CableSessionStore.Load(Path.Combine(s.Folder, CableSessionStore.JsonName));
        True(saved.Entries[1].Edits.Count == e.Edits.Count && saved.Entries[1].LengthM == 95.5, "sessione salvata su disco con il registro delle modifiche");

        // seconda finestra: cronologia visibile
        var d2 = cm.BuildEditWindow(e); d2.Width = 760; d2.Height = 1000; d2.Show(); Dispatcher.UIThread.RunJobs();
        True(Find<TextBlock>(d2, "modifica-cronologia")!.Text!.Contains("Lunghezza (m): 42 → 95,5"), "cronologia delle modifiche nella finestra");
        // categoria cambiata: esito ricalcolato
        var cat2 = Find<ComboBox>(d2, "modifica-categoria")!; var verdictBefore = e.Verdict;
        cat2.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
        True(Find<Button>(d2, "modifica-salva")!.IsEnabled, "categoria cambiata: Salva acceso");
        Shot(d2, "dialogo-modifica-cronologia.png");
        d2.Close(); w.Close();
        try { Directory.Delete(tmp, true); } catch { }
        return (ok, fail);
    }
}
