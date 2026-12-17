// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>Modulo 2 - Accesso ai dispositivi: gestione sessioni con cartelle per cliente, schede SSH / seriale / Telnet.</summary>
    internal sealed class TerminalModule : INkModule
    {
        public string Id => "terminale";
        public string Title => "Terminale e sessioni";
        public int Order => 2;
        private NkContext _ctx = null!;
        private TreeView _tree = null!;
        private TabControl _tabs = null!;
        private TextBox _filter = null!;
        /// <summary>Solo prove: risposta alla conferma di eliminazione, al posto della finestra.</summary>
        internal Func<string, System.Threading.Tasks.Task<bool>>? ConfirmOverride;
        /// <summary>Solo prove: se false, Connetti apre la scheda senza collegarsi.</summary>
        internal bool ConnectOnOpen = true;
        internal int TabCount => _tabs.Items.OfType<TabItem>().Count(i => i.Content is TerminalTab);
        internal int TabCountFor(SessionInfo s) => _tabs.Items.OfType<TabItem>().Count(i => i.Content is TerminalTab tt && ReferenceEquals(tt.Session, s));
        internal int SessionCount => _ctx.Data.Sessions.Count;

        public void Initialize(NkContext ctx)
        {
            _ctx = ctx;
            ctx.DeviceActions.Add(new DeviceAction { Group = "Accesso", Text = "SSH...", Run = h => QuickConnect(h, SessionKind.Ssh, 22) });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Accesso", Text = "Telnet", When = h => h.Open.Any(o => o.port == 23), Run = h => QuickConnect(h, SessionKind.Telnet, 23) });
        }

        private void QuickConnect(HostResult h, SessionKind kind, int port)
        {
            var existing = _ctx.Data.Sessions.FirstOrDefault(s => s.Host == h.IpText && s.Kind == kind);
            if (existing != null) { _ctx.Navigate(Id); Open(existing); return; }
            var s = new SessionInfo { Name = (h.Name.Length > 0 ? h.Name.Split('.')[0] : h.IpText), Host = h.IpText, Kind = kind, Port = port, Folder = "Da scansione" };
            _ctx.Navigate(Id);
            _ = NewSession(s);
        }

        public Control CreateView()
        {
            _tree = new TreeView { Background = Ui.BgInput };
            _tree.DoubleTapped += (o, e) => { if (Selected is SessionInfo s) Open(s); };
            _filter = Ui.Input("", 230, "Cerca sessione...");
            _filter.TextChanged += (o, e) => RefreshTree();
            var left = new DockPanel { Width = 290, Margin = new Thickness(0, 0, 8, 0) };
            var top = new StackPanel
            {
                Children =
                {
                    Ui.Title("Sessioni"),
                    _filter,
                    Ui.Row(Ui.Btn("Nuova", () => _ = NewSession(new SessionInfo())), Ui.Btn("Seriale", () => _ = NewSession(new SessionInfo { Kind = SessionKind.Serial, Name = "Console", Baud = 9600 })), NamedBtn("term-connetti", "Connetti", OpenSelected, true)),
                    Ui.Row(NamedBtn("term-modifica", "Modifica", () => _ = EditSelected()), NamedBtn("term-duplica", "Duplica", Duplicate), NamedBtn("term-elimina", "Elimina", () => _ = DeleteSelected())),
                }
            };
            DockPanel.SetDock(top, Dock.Top);
            left.Children.Add(top);
            var hint = Ui.Label("Doppio clic per aprire. Le password stanno solo in " + _ctx.Os.Credentials.BackendName + ".", true);
            hint.FontSize = Ui.Fs(11);
            DockPanel.SetDock(hint, Dock.Bottom);
            left.Children.Add(hint);
            left.Children.Add(_tree);
            _tabs = new TabControl();
            var welcome = new TabItem { Header = "Benvenuto", Content = Ui.Card(new StackPanel { Children = {
                Ui.Title("Terminale"),
                Ui.Label("SSH (password, keyboard-interactive o chiave OpenSSH/PEM, verifica dell'impronta dell'host), console seriale con predefiniti per Cisco, MikroTik, HP/Aruba, Ubiquiti, Huawei, Fortinet, Juniper, e Telnet per apparati datati."),
                Ui.Label("Selezione = copia; tasto destro o Ctrl+Maiusc+V = incolla (conferma se più righe); Maiusc+PagSu/PagGiù o rotellina = storico; Ctrl+Maiusc+6 = sequenza di escape Cisco.", true),
            } }) };
            _tabs.Items.Add(welcome);
            var root = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(left);
            root.Children.Add(_tabs);
            RefreshTree();
            return root;
        }

        internal void RefreshTreePublic() => RefreshTree();

        private void RefreshTree()
        {
            var f = (_filter?.Text ?? "").Trim();
            // Il TreeView di Avalonia tiene SelectedItem sul nodo rimosso: si azzera prima e dopo la ricostruzione.
            _tree.SelectedItem = null;
            var items = _tree.Items; items.Clear();
            var list = _ctx.Data.Sessions.Where(s => f.Length == 0 || (s.Name + " " + s.Host + " " + s.Folder + " " + s.ComPort).IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            foreach (var g in list.GroupBy(s => s.Folder.Length == 0 ? "(senza cartella)" : s.Folder).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                var node = new TreeViewItem { Header = "📁 " + g.Key, IsExpanded = true };
                foreach (var s in g.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
                    node.Items.Add(new TreeViewItem { Header = $"{Icon(s.Kind)} {s.Name}   ({s.Describe()})", Tag = s });
                items.Add(node);
            }
            _tree.SelectedItem = null;
        }

        private static Button NamedBtn(string name, string text, Action click, bool primary = false) { var b = Ui.Btn(text, click, primary); b.Name = name; return b; }
        private static string Icon(SessionKind k) => k == SessionKind.Serial ? "🔌" : k == SessionKind.Telnet ? "⚠" : "🔐";
        /// <summary>Sessione selezionata, solo se esiste ancora nei dati e compare nell'albero: una sessione eliminata non viene mai riproposta.</summary>
        private SessionInfo? Selected
        {
            get
            {
                if ((_tree.SelectedItem as TreeViewItem)?.Tag is not SessionInfo s) return null;
                if (!_ctx.Data.Sessions.Any(x => ReferenceEquals(x, s))) return null;
                return _tree.Items.OfType<TreeViewItem>().Any(g => g.Items.OfType<TreeViewItem>().Any(i => ReferenceEquals(i.Tag, s))) ? s : null;
            }
        }

        private async System.Threading.Tasks.Task NewSession(SessionInfo s)
        {
            if (!await SessionDialog.Edit(_ctx.MainWindow, s, JsonStore.Folders(_ctx.Data.Sessions))) return;
            _ctx.Data.Sessions.Add(s); _ctx.Save(); RefreshTree();
            Open(s);
        }

        private async System.Threading.Tasks.Task EditSelected()
        {
            if (Selected is not SessionInfo s) return;
            var ok = await SessionDialog.Edit(_ctx.MainWindow, s, JsonStore.Folders(_ctx.Data.Sessions));
            // Se nel frattempo la sessione è stata eliminata non va risalvata né riaggiunta.
            if (ok && _ctx.Data.Sessions.Any(x => ReferenceEquals(x, s))) { _ctx.Save(); RefreshTree(); }
        }

        private void Duplicate()
        {
            if (Selected is not SessionInfo s) return;
            var c = s.Clone(); c.Name += " (copia)";
            _ctx.Data.Sessions.Add(c); _ctx.Save(); RefreshTree();
        }

        private async System.Threading.Tasks.Task DeleteSelected()
        {
            if (Selected is not SessionInfo s) return;
            var msg = $"Eliminare la sessione \"{s.Name}\"? Viene eliminata anche l'eventuale password salvata.";
            var yes = ConfirmOverride != null ? await ConfirmOverride(msg) : await Dialogs.Show(_ctx.MainWindow, msg, Brand.Name, yesNo: true) == DlgResult.Yes;
            if (!yes) return;
            try { _ctx.Os.Credentials.Delete(s.CredentialName); } catch { }
            _ctx.Data.Sessions.Remove(s);
            CloseTabsFor(s);
            _ctx.Save(); RefreshTree();
        }

        /// <summary>Chiude e rimuove le schede aperte per la sessione (così «Riconnetti» non la riprende).</summary>
        private void CloseTabsFor(SessionInfo s)
        {
            foreach (var item in _tabs.Items.OfType<TabItem>().Where(i => i.Content is TerminalTab tt && ReferenceEquals(tt.Session, s)).ToList())
            {
                try { (item.Content as TerminalTab)?.Close(); } catch (Exception ex) { Diag.Write("Chiusura scheda di sessione eliminata", ex); }
                _tabs.Items.Remove(item);
            }
        }

        private void OpenSelected() { if (Selected is SessionInfo s) Open(s); }

        public void Open(SessionInfo s) { if (_ctx.Data.Sessions.Any(x => ReferenceEquals(x, s))) Open(s, ConnectOnOpen); }

        internal TerminalTab Open(SessionInfo s, bool connect)
        {
            var tab = new TerminalTab(s, _ctx);
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var title = new TextBlock { Text = $"{Icon(s.Kind)} {s.Name}", VerticalAlignment = VerticalAlignment.Center };
            var item = new TabItem { Content = tab };
            var close = new Button { Content = "✕", Padding = new Thickness(5, 0), Background = Brushes.Transparent, FontSize = Ui.Fs(11) };
            close.Click += (o, e) => { tab.Close(); _tabs.Items.Remove(item); };
            header.Children.Add(title); header.Children.Add(close);
            item.Header = header;
            tab.StatusChanged += (t, st) => { title.Foreground = st.StartsWith("Connesso") ? Ui.Lime : Ui.Text; _ctx.Status($"{s.Name}: {st}"); };
            _tabs.Items.Add(item);
            _tabs.SelectedItem = item;
            if (connect) _ = tab.ConnectAsync();
            return tab;
        }

        /// <summary>Chiude le sessioni aperte. Sicura anche se la vista non è mai stata creata (alpha7: NullReferenceException alla chiusura con la X).</summary>
        public void CloseAll()
        {
            if (_tabs == null) return;
            foreach (var t in _tabs.Items.OfType<TabItem>().Select(i => i?.Content).OfType<TerminalTab>().ToList())
            {
                try { t.Close(); } catch (Exception ex) { Diag.Write("Chiusura sessione terminale", ex); }
            }
        }
    }
}
