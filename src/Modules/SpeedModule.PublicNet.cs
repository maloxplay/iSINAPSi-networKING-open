// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    internal sealed partial class SpeedModule
    {
        private TextBlock _pubNet = null!;

        /// <summary>alpha16.9: blocco compatto «IP pubblico / ISP / Località / Nodo Cloudflare».</summary>
        private Control PublicNetCard()
        {
            _pubNet = new TextBlock { Name = "st-rete-pubblica", Text = "IP pubblico e ISP: lettura in corso…", FontFamily = Ui.Mono, FontSize = Ui.Fs(12.5), Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap };
            var b = Ui.Btn("Aggiorna", () => _ = LoadPublicNet()); b.Name = "st-rete-pubblica-aggiorna";
            _ = LoadPublicNet();
            return new StackPanel { Children = { Ui.Row(Ui.Label("Connessione pubblica"), b), _pubNet } };
        }

        private async Task LoadPublicNet()
        {
            try
            {
                var info = await Task.Run(() => PublicNetInfo.FetchAsync()).ConfigureAwait(false);
                var text = string.Join("\n", info.Lines());
                Dispatcher.UIThread.Post(() => { if (_pubNet != null) _pubNet.Text = text; });
            }
            catch { Dispatcher.UIThread.Post(() => { if (_pubNet != null) _pubNet.Text = "IP pubblico e ISP: non disponibile"; }); }
        }
    }
}
