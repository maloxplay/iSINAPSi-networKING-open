// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ISinapsiNetworking.Net.Cctv;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>16.15 · Scelta della rete da controllare: elenco delle reti IPv4 locali con scelta a pulsanti radio.
    /// La rete della scheda che il PC sta usando (rotta predefinita) è evidenziata in verde lime con il badge «connessa»;
    /// VPN e schede virtuali sono in stile attenuato e non vengono mai scelte in automatico.</summary>
    internal sealed class CctvNetworkPicker
    {
        static readonly IBrush Lime = new SolidColorBrush(Color.Parse("#B0FF00"));
        static readonly IBrush Purple = new SolidColorBrush(Color.Parse("#6D28D9"));
        static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#07080d"));
        static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#8A8F9E"));
        static readonly IBrush Normal = new SolidColorBrush(Color.Parse("#E6E8EF"));

        public readonly StackPanel View = new StackPanel { Name = "tvcc-reti" };
        readonly StackPanel _list = new StackPanel { Name = "tvcc-reti-elenco" };
        readonly TextBox _range;
        readonly TextBlock _hint = new TextBlock { Name = "tvcc-reti-avviso", Foreground = new SolidColorBrush(Color.Parse("#F59E0B")), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Justify };
        internal readonly List<RadioButton> Radios = new List<RadioButton>();
        internal readonly List<Border> Rows = new List<Border>();
        internal RadioButton Manual = null!;
        internal List<LocalNet> Nets = new List<LocalNet>();
        internal int Selected = -1;          // -1 = inserimento a mano
        internal Func<List<LocalNet>> Read = LocalNets.Read;
        bool _updating;
        /// <summary>16.17: intervalli che erano reti locali (anche in passato): se uno di questi sparisce dopo un cambio Wi-Fi/Ethernet è «vecchio» e va sostituito.</summary>
        readonly HashSet<string> _seenLocal = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool _userTyped;
        internal void MarkSeen(string cidr) => _seenLocal.Add(cidr.Trim());

        public CctvNetworkPicker(TextBox range)
        {
            _range = range;
            Manual = new RadioButton { Name = "tvcc-rete-mano", GroupName = "tvcc-reti", Content = new TextBlock { Text = "Inserisci a mano (rete, intervallo o elenco di IP)", Foreground = Normal } };
            Manual.IsCheckedChanged += (_, _) => { if (!_updating && Manual.IsChecked == true) { Selected = -1; _range.IsReadOnly = false; _range.Focus(); Paint(); } };
            var refresh = Ui.Btn("Aggiorna reti", () => RefreshLive()); refresh.Name = "tvcc-reti-aggiorna"; ToolTip.SetTip(refresh, "Rilegge subito le schede e le sottoreti IPv4 attive su questo PC.");
            _range.TextChanged += (_, _) => { if (!_updating) _userTyped = true; UpdateHint(); };
            View.Children.Add(_list);
            View.Children.Add(Ui.Row(Manual, refresh));
            View.Children.Add(_hint);
            Reload();
        }

        internal void Reload()
        {
            BuildList();
            var def = LocalNets.DefaultIndex(Nets);
            _updating = true;
            if (def >= 0) { Radios[def].IsChecked = true; Selected = def; _range.Text = Nets[def].Cidr; _range.IsReadOnly = false; }
            else { Manual.IsChecked = true; Selected = -1; if (Nets.Count > 0 && Nets.All(n => !n.Physical)) _range.Text = ""; }
            _updating = false; _userTyped = false;
            Paint(); UpdateHint();
        }

        /// <summary>16.17 · Aggiorna l'elenco delle reti senza perdere una scelta ancora valida.
        /// Se l'intervallo attuale era una rete locale che non esiste più (cambio Wi-Fi/Ethernet, altro IP/sottorete) si passa alla rete
        /// fisica connessa (mai VPN); un intervallo scritto a mano dall'utente e diverso dalle reti locali resta com'è.</summary>
        internal bool RefreshLive()
        {
            var prev = (_range.Text ?? "").Trim();
            bool prevManual = Selected < 0;
            BuildList();
            int idx = Nets.FindIndex(n => string.Equals(n.Cidr, prev, StringComparison.OrdinalIgnoreCase));
            bool changed = false;
            _updating = true;
            if (idx >= 0)
            {
                Selected = idx; Radios[idx].IsChecked = true;
            }
            else
            {
                bool stale = prev.Length == 0 || _seenLocal.Contains(prev) || (!prevManual && !_userTyped);
                var def = LocalNets.DefaultIndex(Nets);
                if (stale && def >= 0) { Selected = def; Radios[def].IsChecked = true; _range.Text = Nets[def].Cidr; changed = !string.Equals(prev, Nets[def].Cidr, StringComparison.OrdinalIgnoreCase); }
                else { Selected = -1; Manual.IsChecked = true; }
            }
            _updating = false;
            Paint(); UpdateHint();
            return changed;
        }

        /// <summary>Intervallo proposto all'avvio (es. ultimo usato nello scanner): tenuto se è ancora una rete locale o se è personalizzato.</summary>
        internal void ProposeInitial(string range)
        {
            range = (range ?? "").Trim(); if (range.Length == 0) return;
            int idx = Nets.FindIndex(n => string.Equals(n.Cidr, range, StringComparison.OrdinalIgnoreCase));
            _updating = true;
            if (idx >= 0) { Selected = idx; Radios[idx].IsChecked = true; _range.Text = range; }
            _updating = false;
            Paint();
        }

        void BuildList()
        {
            try { Nets = Read(); } catch { Nets = new List<LocalNet>(); }
            foreach (var n in Nets) _seenLocal.Add(n.Cidr);
            _list.Children.Clear(); Radios.Clear(); Rows.Clear();
            for (int i = 0; i < Nets.Count; i++)
            {
                var n = Nets[i]; int idx = i;
                var text = new TextBlock { Text = n.Label, Foreground = n.Physical ? Normal : Muted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                // 16.15: griglia con colonna * per l'etichetta, così il testo va a capo dentro la riga; la larghezza è limitata a quella della riga
                // (il contenuto di un RadioButton viene misurato con larghezza infinita, quindi da solo non andrebbe mai a capo).
                var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), HorizontalAlignment = HorizontalAlignment.Stretch };
                Grid.SetColumn(text, 0); content.Children.Add(text);
                if (n.Connected)
                {
                    var badge = new Border { Background = Lime, CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = "connessa", Foreground = Dark, FontWeight = FontWeight.Bold, FontSize = Ui.Fs(11) } };
                    Grid.SetColumn(badge, 1); content.Children.Add(badge);
                }
                var rb = new RadioButton { Name = "tvcc-rete-" + i, GroupName = "tvcc-reti", Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                rb.IsCheckedChanged += (_, _) => { if (!_updating && rb.IsChecked == true) Select(idx); };
                var row = new Border { Child = rb, CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 3), Margin = new Thickness(0, 1), BorderThickness = new Thickness(n.Connected ? 2 : 1),
                    BorderBrush = n.Connected ? Lime : Brushes.Transparent, Background = n.Connected ? new SolidColorBrush(Color.FromArgb(28, 0xB0, 0xFF, 0x00)) : Brushes.Transparent };
                if (n.Connected) text.Foreground = Lime;
                var contentRef = content; var pad = (n.Connected ? 2 : 1) * 2 + 12 + 36;
                row.SizeChanged += (_, e) => { var w = e.NewSize.Width - pad; if (w > 60) contentRef.MaxWidth = w; };
                ToolTip.SetTip(row, n.Description.Length > 0 ? n.Description : n.Adapter);
                Radios.Add(rb); Rows.Add(row); _list.Children.Add(row);
            }
            if (Nets.Count == 0) _list.Children.Add(new TextBlock { Text = "Nessuna rete locale attiva trovata: scrivi la rete a mano.", Foreground = Muted });
        }

        internal void Select(int idx)
        {
            if (idx < 0 || idx >= Nets.Count) return;
            Selected = idx;
            _updating = true; _range.Text = Nets[idx].Cidr; Radios[idx].IsChecked = true; _updating = false;
            Paint(); UpdateHint();
        }

        void Paint()
        {
            for (int i = 0; i < Rows.Count; i++)
            {
                var n = Nets[i];
                if (n.Connected) continue;                       // la rete connessa resta evidenziata in lime
                Rows[i].BorderBrush = i == Selected ? Purple : Brushes.Transparent;
            }
        }

        void UpdateHint()
        {
            var w = LocalNets.LargeWarning(_range.Text ?? "");
            _hint.Text = w ?? "";
            _hint.IsVisible = w != null;
        }
    }
}
