// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// alpha16 — STRUMENTI: solo Connessioni di rete (ncpa.cpl), Prompt dei comandi e PowerShell, ciascuno normale (senza privilegi)
    /// o come amministratore (privilegi già ottenuti all'avvio: nessun UAC in più). Nessuna azione parte da sola: tutto da un clic.
    /// </summary>
    internal sealed class StrumentiModule : INkModule
    {
        public string Id => "strumenti-windows";
        public string Title => "STRUMENTI";
        public int Order => 15;
        private NkContext _ctx = null!;
        private TextBlock _out = null!;
        /// <summary>Apertura sostituibile nei test: (id, amministratore) → null se aperto, altrimenti motivo.</summary>
        internal Func<string, bool, string?>? OpenOverride;

        public void Initialize(NkContext ctx) { _ctx = ctx; }

        public Control CreateView()
        {
            _out = new TextBlock { Name = "strumenti-esito", TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, Margin = new Thickness(0, 6, 0, 0) };
            var panel = new StackPanel();
            var isWin = OperatingSystem.IsWindows();
            foreach (var t in NetCommands.ConsoleToolsForPlatform())
            {
                var n = Ui.Btn(t.text, () => Open(t.id, t.text, false), !isWin); n.Name = "strumenti-" + t.id; n.MinWidth = 260;
                if (isWin)
                {
                    var a = Ui.Btn(t.text + " (amministratore)", () => Open(t.id, t.text, true), true); a.Name = "strumenti-" + t.id + "-admin"; a.MinWidth = 320;
                    ToolTip.SetTip(n, "Apre senza privilegi di amministratore (come dal menu Start).");
                    ToolTip.SetTip(a, "Apre come amministratore con i privilegi già concessi all'avvio di networKING: nessuna nuova richiesta UAC.");
                    panel.Children.Add(Ui.Row(n, a));
                }
                else
                {
                    ToolTip.SetTip(n, "Apre lo strumento nativo di sistema.");
                    panel.Children.Add(Ui.Row(n));
                }
            }
            var intro = OperatingSystem.IsMacOS()
                ? "Strumenti di sistema macOS usati più spesso in cantiere (Impostazioni di rete, Firewall e Terminale)."
                : OperatingSystem.IsLinux()
                ? "Strumenti di sistema Linux usati più spesso in cantiere (Impostazioni di rete, Terminale e Firewall)."
                : "Strumenti di Windows usati più spesso in cantiere. «Amministratore» usa i privilegi già concessi all'avvio di networKING: nessuna nuova finestra UAC.";
            return new ScrollViewer
            {
                Content = new StackPanel
                {
                    Margin = new Thickness(16),
                    Children =
                    {
                        Ui.Title("STRUMENTI"),
                        Ui.Card(new StackPanel { Children = { Ui.Label(intro, true), panel, _out } }),
                    }
                }
            };
        }

        internal void Open(string id, string text, bool admin)
        {
            var err = OpenOverride != null ? OpenOverride(id, admin) : _ctx.Os.Maintenance.OpenConsoleTool(id, admin);
            _out.Text = $"[{DateTime.Now:HH:mm:ss}] {text}{(admin ? " (amministratore)" : "")}: " + (err == null ? "aperto." : err);
            _out.Foreground = err == null ? Ui.Lime : Ui.Warn;
            ISinapsiNetworking.FileLog.Write("STRUMENTI: " + id + (admin ? " admin" : "") + " → " + (err ?? "aperto"));
        }
    }
}
