// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>Informazioni: versione, firma, licenza (EULA), componenti di terze parti, cartella dati, modalità portable/installata.</summary>
    internal sealed class InfoModule : INkModule
    {
        public string Id => "info";
        public string Title => "Informazioni";
        public int Order => 99;
        private NkContext _ctx = null!;
        private readonly Konami _konami = new Konami();
        private TextBox _nick = null!, _group = null!;
        private CheckBox _stampOn = null!;
        private TextBlock _stampPreview = null!;
        private Border _badge = null!;
        private ComboBox _chartBg = null!;
        public void Initialize(NkContext ctx) { _ctx = ctx; }

        /// <summary>Timbro del tecnico (porting di PCXX1): nome o nickname e gruppo su PDF, HTML e CSV, accanto alla firma fissa.</summary>
        private Control StampCard()
        {
            var st = _ctx.Data.Stamp ??= new TechStamp();
            _nick = Ui.Input(st.Nick, 220, "nome o nickname"); _nick.Name = "info-nick"; _nick.MaxLength = TechStamp.MaxLen;
            _group = Ui.Input(st.Group, 200, "gruppo (facoltativo)"); _group.Name = "info-gruppo"; _group.MaxLength = TechStamp.MaxLen;
            _stampOn = Ui.Check("Stampa il timbro su PDF e report", st.Enabled); _stampOn.Name = "info-timbro-attivo";
            _stampPreview = new TextBlock { FontFamily = Ui.Mono, Foreground = Ui.Lime, Margin = new Thickness(0, 4, 0, 2), Name = "info-timbro-anteprima", TextWrapping = TextWrapping.Wrap };
            _badge = new Border { Background = Ui.Purple, CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 3), Margin = new Thickness(0, 0, 10, 6), VerticalAlignment = VerticalAlignment.Center, IsVisible = st.OvernextUnlocked, Name = "info-badge",
                Child = new TextBlock { Text = "◆ overnext ◆", Foreground = Ui.Lime, FontFamily = Ui.Mono, FontWeight = FontWeight.Bold } };
            ToolTip.SetTip(_badge, "Badge del gruppo sbloccato: compare nel timbro quando il gruppo è «overnext».");
            void Prev()
            {
                var t = new TechStamp { Nick = _nick.Text ?? "", Group = _group.Text ?? "", Enabled = _stampOn.IsChecked == true, OvernextUnlocked = _ctx.Data.Stamp.OvernextUnlocked }.Text();
                _stampPreview.Text = t.Length > 0 ? "Anteprima: " + t + "   ·   " + Brand.ReportFooter : "Nessun timbro: nei report resta solo la firma «" + Brand.ReportFooter + "».";
            }
            _nick.TextChanged += (o, e) => Prev(); _group.TextChanged += (o, e) => Prev(); _stampOn.IsCheckedChanged += (o, e) => Prev(); Prev();
            var save = Ui.Btn("Salva timbro", SaveStamp, true); save.Name = "info-salva-timbro";
            return Ui.Card(new StackPanel { Children = {
                Ui.Label("TIMBRO DEL TECNICO (in vero stile hacker etico)", true),
                Ui.Row(Ui.Label("Nome o nickname"), _nick, Ui.Label("Gruppo"), _group, _badge),
                Ui.Row(_stampOn, save),
                _stampPreview,
                Ui.Label("Salvato solo in locale (dati.json). Nessuna password o dato personale oltre a quanto scritto qui.", true),
            } });
        }

        /// <summary>alpha15 (t708u): sfondo dei grafici negli export HTML e PDF (nero o bianco), persistente nelle preferenze.</summary>
        private Control ExportCard()
        {
            _chartBg = Ui.Combo(280, new object[] { "Bianco (consigliato per la stampa)", "Nero (come a schermo)" }, _ctx.Data.ExportChartLight ? 0 : 1);
            _chartBg.Name = "info-sfondo-grafici";
            ToolTip.SetTip(_chartBg, "Vale per tutti gli export HTML e PDF che contengono grafici (speed test, qualità rete, Wi-Fi, test cavo, diagnostica avanzata). La mappa di rete ha il proprio «Sfondo stampa» nella sezione Mappa. Il CSV non ha grafici. I grafici a schermo restano sul tema scuro.");
            var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = Ui.Fs(12), Foreground = Ui.TextDim, Margin = new Thickness(0, 4, 0, 0), Name = "info-sfondo-grafici-nota",
                Text = "Su bianco i colori sono scuri e saturi (niente verde chiaro) per restare leggibili anche in stampa. L'impostazione si applica agli export successivi." };
            var save = Ui.Btn("Salva preferenza", SaveExport, true); save.Name = "info-salva-sfondo-grafici";
            return Ui.Card(new StackPanel { Children = {
                Ui.Label("GRAFICI NEGLI EXPORT (HTML E PDF)", true),
                Ui.Row(Ui.Label("Sfondo dei grafici"), _chartBg, save),
                note,
            } });
        }
        private void SaveExport()
        {
            _ctx.Data.ExportChartLight = _chartBg.SelectedIndex != 1;
            ISinapsiNetworking.Report.ChartExport.Apply(_ctx.Data.ExportChartLight);
            _ctx.Save();
            FileLog.Write("Sfondo grafici negli export: " + (_ctx.Data.ExportChartLight ? "bianco" : "nero"));
            _ctx.Status("Sfondo dei grafici negli export: " + (_ctx.Data.ExportChartLight ? "bianco (stampa)" : "nero (come a schermo)") + ".");
        }

        private void SaveStamp()
        {
            var st = _ctx.Data.Stamp;
            st.Nick = TechStamp.Clean(_nick.Text); st.Group = TechStamp.Clean(_group.Text); st.Enabled = _stampOn.IsChecked == true;
            _nick.Text = st.Nick; _group.Text = st.Group;
            _ctx.Save();
            FileLog.Write("Timbro del tecnico aggiornato.");
            _ctx.Status(st.Text().Length > 0 ? "Timbro salvato: " + st.Text() : "Timbro disattivato.");
        }

        internal async System.Threading.Tasks.Task Unlock()
        {
            var st = _ctx.Data.Stamp;
            st.OvernextUnlocked = true;
            if ((_group.Text ?? "").Trim().Length == 0) _group.Text = TechStamp.OvernextGroup;
            SaveStamp();
            _badge.IsVisible = true;
            FileLog.Write("Easter egg: badge del gruppo overnext sbloccato.");
            _ctx.Notify("◆ Badge «overnext» sbloccato: compare nel timbro del tecnico (gruppo overnext).", false);
            await Dialogs.Show(_ctx.MainWindow, "↑ ↑ ↓ ↓ ← → ← → B A\n\nBenvenuto nel gruppo «overnext».\nIl badge compare nel timbro del tecnico su PDF e report (gruppo: overnext).\n\nHacking etico: solo su sistemi tuoi o con autorizzazione.", "overnext");
        }

        internal void FeedKey(string key) { if (_konami.Feed(key)) _ = Unlock(); }

        public static string Resource(string name)
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (s == null) return "";
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }

        public Control CreateView()
        {
            var os = _ctx.Os;
            Image? logo = null;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png"))
                if (s != null) logo = new Image { Source = new Bitmap(s), Width = 112, Height = 112, Margin = new Thickness(0, 0, 18, 0) };
            var head = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = Brand.NameTm, FontSize = Ui.Fs(26), FontWeight = FontWeight.Bold, Foreground = Ui.Lime },
                    new TextBlock { Text = $"Versione {Brand.VersionLabel} · {Brand.Tagline}", Foreground = Ui.Text, Margin = new Thickness(0, 2, 0, 2) },
                    new TextBlock { Text = Brand.UiFooter, Foreground = Ui.Text, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = Brand.Copyright, Foreground = Ui.TextDim, Margin = new Thickness(0, 2, 0, 0) },
                    // alpha16.10: scopo del prodotto (testo giustificato, senza sillabazione)
                    new TextBlock { Name = "info-scopo", Text = Brand.Purpose, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text, Margin = new Thickness(0, 6, 0, 0) },
                    new TextBlock { Name = "info-origine", Text = Brand.Origin, TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, Margin = new Thickness(0, 3, 0, 0) },
                    new TextBlock { Name = "info-collaborazione", Text = Brand.Credits, TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, Margin = new Thickness(0, 4, 0, 0) },
                }
            };
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            if (logo != null) { DockPanel.SetDock(logo, Dock.Left); top.Children.Add(logo); }
            top.Children.Add(head);
            var sys = Ui.Output(); sys.Height = 150;
            sys.Text =
                $"Modalità          {(AppPaths.Portable ? "PORTABLE (dati accanto all'eseguibile)" : "installata (dati nel profilo utente)")}\n" +
                $"Cartella dati     {AppPaths.Data}\n" +
                $"Sistema           {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture} · piattaforma {os.Name}\n" +
                $"Runtime           .NET {Environment.Version} (incluso nell'eseguibile)\n" +
                $"Amministratore    {(os.Privileges.IsElevated ? "sì" : "no - " + os.Privileges.HowToElevate)}\n" +
                $"Credenziali       {os.Credentials.BackendName}{(os.Credentials.IsAvailable ? "" : " (non disponibile)")}\n" +
                $"Moduli            {string.Join(", ", _ctx.Modules.Select(m => m.Title))}";
            var tabs = new TabControl { Height = 360 };
            TextBox Doc(string res) { var t = Ui.Output(); t.TextWrapping = TextWrapping.Wrap; t.Text = Resource(res); t.Name = "info-doc-" + res; return t; }
            tabs.Items.Add(new TabItem { Header = "Licenza (GPL-3.0)", Content = Doc("LICENZA.txt") });
            tabs.Items.Add(new TabItem { Header = "Componenti di terze parti", Content = Doc("TERZE-PARTI.txt") });
            // alpha16.10: glossario per chi non è esperto
            var gloss = new StackPanel { Margin = new Thickness(8), Name = "info-glossario" };
            gloss.Children.Add(new TextBlock { Text = Glossary.Subtitle, FontSize = Ui.Fs(16), FontWeight = FontWeight.Bold, Foreground = Ui.Lime, Margin = new Thickness(0, 0, 0, 4) });
            gloss.Children.Add(new TextBlock { Text = Glossary.Intro, TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, Margin = new Thickness(0, 0, 0, 8) });
            foreach (var (term, text) in Glossary.Entries)
            {
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                row.Children.Add(new TextBlock { Text = term, FontWeight = FontWeight.SemiBold, Foreground = Ui.Lime });
                row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text });
                gloss.Children.Add(row);
            }
            var glossTab = new TabItem { Header = Glossary.Title, Name = "info-tab-glossario", Content = new ScrollViewer { Content = gloss } };
            tabs.Items.Add(glossTab);
            var content = new StackPanel
            {
                Margin = new Thickness(12),
                Children = { top, sys, Ui.Row(Ui.Btn("Apri cartella dati", () => os.Launcher.OpenFolder(AppPaths.Data)), Ui.Btn("Apri registri", () => os.Launcher.OpenFolder(AppPaths.Logs))), StampCard(), ExportCard(), tabs }
            };
            var view = new ScrollViewer { Content = content };
            // Easter egg: codice Konami ↑ ↑ ↓ ↓ ← → ← → B A (frecce sempre; B e A solo fuori dalle caselle di testo modificabili)
            view.AddHandler(InputElement.KeyDownEvent, (o, e) =>
            {
                var k = e.Key.ToString();
                var arrow = k == "Up" || k == "Down" || k == "Left" || k == "Right";
                var editing = TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() is TextBox tb && !tb.IsReadOnly;
                if (!arrow && (k != "A" && k != "B" || editing)) { if (!arrow && !editing) _konami.Reset(); return; }
                if (_konami.Feed(k)) { e.Handled = true; _ = Unlock(); }
            }, RoutingStrategies.Tunnel, true);
            return view;
        }
    }
}
