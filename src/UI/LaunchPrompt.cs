// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// alpha13: se accanto all'exe non si può salvare (avvio dallo ZIP, cartella temporanea o non scrivibile) il programma lo dice
    /// PRIMA di tutto, in breve, e offre solo due strade: scegliere a mano una cartella per i dati, oppure uscire per estrarre/spostare l'exe.
    /// Nessuna cartella di riserva automatica.
    /// </summary>
    internal static class LaunchPrompt
    {
        /// <summary>Sostituibile nei test: restituisce la cartella «scelta» (null = annullato).</summary>
        internal static Func<Window, Task<string?>>? PickOverride;

        internal static Window Create(string message, Action<bool> done)
        {
            var w = new Window
            {
                Title = Brand.Name + " - cartella dati", Name = "avvio-cartella", Width = 560, SizeToContent = SizeToContent.Height, MinWidth = 380, MinHeight = 200,
                CanResize = true, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Ui.BgApp
            };
            var err = new TextBlock { Name = "avvio-cartella-errore", Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
            bool result = false;
            var pick = Ui.Btn("Scegli cartella…", null, true); pick.Name = "avvio-cartella-scegli";
            var quit = Ui.Btn("Esci", () => { result = false; w.Close(); }); quit.Name = "avvio-cartella-esci"; quit.IsCancel = true;
            pick.Click += async (_, _) =>
            {
                string? dir = null;
                try { dir = await (PickOverride ?? Pick)(w); } catch (Exception ex) { err.Text = "Selezione della cartella non riuscita. " + SafeIo.Describe(ex); err.IsVisible = true; return; }
                if (dir == null) return;
                var why = AppPaths.UseFolder(dir);
                if (why != null) { err.Text = why; err.IsVisible = true; return; }
                FileLog.Write("Cartella dati scelta a mano: " + AppPaths.Data);
                result = true; w.Close();
            };
            w.Closed += (_, _) => done(result);
            w.Content = new StackPanel
            {
                Margin = new Thickness(18), Spacing = 6,
                Children =
                {
                    new TextBlock { Text = Brand.NameTm, Foreground = Ui.Lime, FontSize = Ui.Fs(18), FontWeight = FontWeight.SemiBold },
                    new TextBlock { Name = "avvio-cartella-testo", Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text },
                    err,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = { pick, quit } },
                    new TextBlock { Text = Brand.UiFooter, Foreground = Ui.TextDim, FontSize = Ui.Fs(11), HorizontalAlignment = HorizontalAlignment.Right },
                }
            };
            return w;
        }

        public static Task<bool> Ask(string message)
        {
            var tcs = new TaskCompletionSource<bool>();
            var w = Create(message, ok => tcs.TrySetResult(ok));
            w.Show();
            return tcs.Task;
        }

        private static async Task<string?> Pick(Window w)
        {
            var r = await w.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Cartella in cui salvare i dati di " + Brand.Name, AllowMultiple = false });
            return r.FirstOrDefault()?.TryGetLocalPath();
        }
    }
}
