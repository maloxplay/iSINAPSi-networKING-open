// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// Primo avvio: doppia accettazione obbligatoria (come PCXX1). 1) licenza d'uso ed esclusione di garanzia/responsabilità;
    /// 2) approvazione specifica delle clausole ai sensi degli artt. 1341-1342 c.c. Senza entrambe il programma si chiude.
    /// L'accettazione è registrata in Accettazione.txt nella cartella dati, legata alla versione del testo della licenza.
    /// </summary>
    internal static class FirstRunAcceptance
    {
        public const string LicenseTextVersion = "1.3";
        public static string FilePath => Path.Combine(AppPaths.Data, "Accettazione.txt");

        public static bool IsAccepted()
        {
            try { return File.Exists(FilePath) && File.ReadAllText(FilePath).Contains("Licenza " + LicenseTextVersion + ";"); }
            catch { return false; }
        }

        public static void Record()
        {
            var txt = $"{Brand.Name} {Brand.Version}{Environment.NewLine}" +
                      $"Licenza {LicenseTextVersion}; accettata il {DateTime.Now:yyyy-MM-dd HH:mm:ss} (ora locale) dall'utente {Environment.UserName} su {Environment.MachineName}{Environment.NewLine}" +
                      $"1) Licenza d'uso, esclusione di garanzia e limitazione di responsabilità: ACCETTATE{Environment.NewLine}" +
                      $"2) Approvazione specifica artt. 1341-1342 c.c. (clausole 4, 5.2, 6, 7, 8.5, 14.2, 15.2): APPROVATE{Environment.NewLine}" +
                      $"{Brand.UiFooter}{Environment.NewLine}";
            SafeIo.WriteAllText(FilePath, txt);
            FileLog.Write($"Licenza {LicenseTextVersion} accettata al primo avvio");
        }

        private static string Licence()
        {
            try { using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENZA.txt")!; using var r = new StreamReader(s); return r.ReadToEnd(); }
            catch (Exception ex) { return "Testo della licenza non disponibile: " + ex.Message; }
        }

        /// <summary>Finestra di accettazione. Restituisce true solo se l'utente spunta entrambe le caselle e preme «Accetto».</summary>
        public static Task<bool> Ask()
        {
            var tcs = new TaskCompletionSource<bool>();
            var w = new Window
            {
                Title = $"{Brand.Name} {Brand.Version} - Licenza d'uso (primo avvio)", Width = 820, Height = 680, MinWidth = 560, MinHeight = 480,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Ui.BgApp, Name = "accettazione"
            };
            var text = Ui.Output(); text.TextWrapping = TextWrapping.Wrap; text.Text = Licence(); text.Name = "accettazione-testo";
            var warn = new TextBlock
            {
                Text = "VERSIONE ALPHA PER TECNICI. Il programma è fornito «così com'è», senza garanzie di alcun tipo, e lo usi a tuo rischio. " +
                       "Nei limiti consentiti dalla legge (art. 1229 c.c.) l'autore non risponde di danni diretti o indiretti, perdita di connettività, " +
                       "configurazioni errate, perdita di dati, uso improprio o non autorizzato. Usalo solo su reti e apparati tuoi o per i quali hai l'autorizzazione.",
                TextWrapping = TextWrapping.Wrap, Foreground = Ui.Warn, Margin = new Thickness(0, 0, 0, 8)
            };
            var c1 = Ui.Check("Ho letto e accetto la licenza d'uso, inclusa l'esclusione di garanzia (punto 6) e la limitazione di responsabilità (punto 7)."); c1.Name = "accettazione-1";
            var c2 = Ui.Check("Dichiaro di approvare specificamente, ai sensi degli artt. 1341 e 1342 del codice civile, le clausole 4, 5.2, 6, 7, 8.5, 14.2 e 15.2."); c2.Name = "accettazione-2";
            foreach (var c in new[] { c1, c2 }) if (c.Content is string s) c.Content = new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap };
            bool result = false;
            var ok = Ui.Btn("Accetto", () => { result = true; w.Close(); }, true); ok.IsEnabled = false; ok.Name = "accettazione-ok";
            var no = Ui.Btn("Non accetto (esci)", () => { result = false; w.Close(); }); no.IsCancel = true; no.Name = "accettazione-no";
            void Upd() => ok.IsEnabled = c1.IsChecked == true && c2.IsChecked == true;
            c1.IsCheckedChanged += (o, e) => Upd(); c2.IsCheckedChanged += (o, e) => Upd();
            var bottom = new StackPanel { Spacing = 4, Margin = new Thickness(0, 8, 0, 0) };
            bottom.Children.Add(warn); bottom.Children.Add(c1); bottom.Children.Add(c2);
            bottom.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { ok, no } });
            bottom.Children.Add(new TextBlock { Text = Brand.UiFooter, Foreground = Ui.TextDim, HorizontalAlignment = HorizontalAlignment.Right });
            var head = Ui.Title($"{Brand.NameTm} - prima di iniziare");
            var dock = new DockPanel { Margin = new Thickness(16) };
            DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
            dock.Children.Add(head); dock.Children.Add(bottom); dock.Children.Add(text);
            w.Content = dock;
            w.Closed += (o, e) => tcs.TrySetResult(result);
            w.Show();
            return tcs.Task;
        }
    }
}
