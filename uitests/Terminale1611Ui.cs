// SPDX-License-Identifier: GPL-3.0-only
using Avalonia;
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.UI;

/// <summary>16.11: terminale, dopo Elimina la sessione non viene più riproposta da Connetti, Modifica, Duplica né da Riconnetti.</summary>
static class Terminale1611Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL term1611ui " + what); } }
    static Button? Btn(Visual w, string name) => w.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.Name == name);
    static void Click(Button? b) { b?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }
    static TreeViewItem? Node(TreeView tv, SessionInfo s) => tv.GetVisualDescendants().OfType<TreeViewItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, s));
    public static (int, int) Run(OuiDb oui)
    {
        ok = fail = 0;
        var a = new SessionInfo { Name = "Switch eliminato", Host = "192.0.2.10", Kind = SessionKind.Telnet, Port = 23, Folder = "Cliente" };
        var b = new SessionInfo { Name = "Router rimasto", Host = "192.0.2.20", Kind = SessionKind.Telnet, Port = 23, Folder = "Cliente" };
        var w = new Window { Width = 1300, Height = 800 };
        var data = new AppData(); data.Sessions.Add(a); data.Sessions.Add(b);
        var ctx = new NkContext(data, oui, w);
        var m = new TerminalModule(); m.Initialize(ctx); m.ConnectOnOpen = false; m.ConfirmOverride = _ => Task.FromResult(true);
        w.Content = m.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        var tv = w.GetVisualDescendants().OfType<TreeView>().First();
        True(Node(tv, a) != null && Node(tv, b) != null, "albero con due sessioni");
        m.Open(a, false); Dispatcher.UIThread.RunJobs();
        True(m.TabCountFor(a) == 1, "scheda aperta per la sessione A");
        tv.SelectedItem = Node(tv, a); Dispatcher.UIThread.RunJobs();
        Click(Btn(w, "term-elimina"));
        True(!data.Sessions.Contains(a) && data.Sessions.Contains(b), "Elimina toglie A dai dati");
        True(Node(tv, a) == null, "A non è più nell'albero");
        True(m.TabCountFor(a) == 0, "Elimina chiude la scheda aperta di A (niente Riconnetti)");
        True(tv.SelectedItem == null, "dopo Elimina nessuna selezione");
        UiShot(w, "terminale-dopo-elimina.png");
        // Connetti, Modifica, Duplica non devono riproporre A
        SessionDialog.LastForTest = null; var tabs0 = m.TabCount; var n0 = m.SessionCount;
        Click(Btn(w, "term-connetti"));
        True(m.TabCount == tabs0 && m.TabCountFor(a) == 0, "Connetti non riapre la sessione eliminata");
        Click(Btn(w, "term-modifica"));
        True(SessionDialog.LastForTest == null, "Modifica non apre la sessione eliminata");
        SessionDialog.LastForTest?.Close();
        Click(Btn(w, "term-duplica"));
        True(m.SessionCount == n0 && !data.Sessions.Contains(a), "Duplica non ripropone la sessione eliminata, né la riaggiunge");
        // la selezione di una sessione valida funziona ancora; Pulisci pulisce solo lo schermo
        tv.SelectedItem = Node(tv, b); Dispatcher.UIThread.RunJobs();
        Click(Btn(w, "term-connetti"));
        True(m.TabCountFor(b) == 1, "Connetti apre la sessione rimasta");
        var tab = w.GetVisualDescendants().OfType<TerminalTab>().First(x => ReferenceEquals(x.Session, b));
        tab.Term.WriteLocal("prova\r\n");
        var pul = tab.GetVisualDescendants().OfType<Button>().First(x => Equals(x.Content, "Pulisci"));
        Click(pul);
        True(m.TabCountFor(b) == 1 && data.Sessions.Contains(b), "Pulisci pulisce solo lo schermo: scheda e sessione restano");
        // una sessione tolta dai dati senza passare da Elimina non è comunque più selezionabile (filtro dell'elenco)
        data.Sessions.Remove(b); m.RefreshTreePublic(); Dispatcher.UIThread.RunJobs();
        True(tv.SelectedItem == null && Node(tv, b) == null, "dopo l'aggiornamento dell'elenco la selezione è azzerata");
        n0 = m.SessionCount; tabs0 = m.TabCount;
        Click(Btn(w, "term-connetti")); Click(Btn(w, "term-duplica"));
        True(m.TabCount == tabs0 && m.SessionCount == n0, "Connetti e Duplica senza selezione non fanno nulla");
        w.Close();
        return (ok, fail);
    }
    static void UiShot(Window w, string name) => Calc1611Ui.Shot(w, name);
}
