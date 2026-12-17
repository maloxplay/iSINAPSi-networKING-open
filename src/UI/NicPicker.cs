// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ISinapsiNetworking.Net;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// alpha14: selettore esplicito dell'interfaccia, comune a tutte le sezioni di test. Elenco con TUTTE le schede (nome, tipo
    /// Wi-Fi/Ethernet/virtuale-VPN, IP, gateway, stato, velocità), «Automatica (consigliata)» preselezionata = rotta predefinita
    /// non virtuale e non esclusa; scelta salvata per sezione nei dati; aggiornamento automatico su cambio rete (debounce);
    /// avviso se la scheda scelta cade; motivo chiaro se nessuna scheda valida. A ogni avvio test si usa <see cref="Resolve"/>.
    /// </summary>
    internal sealed class NicPicker : StackPanel
    {
        /// <summary>Sorgente delle schede (sostituibile nei test con schede simulate).</summary>
        internal static Func<List<NicCandidate>> Source = NicSelect.Read;
        /// <summary>Attesa dopo l'ultimo evento di cambio rete prima di rileggere le schede.</summary>
        internal static TimeSpan Debounce = TimeSpan.FromMilliseconds(1500);
        private readonly NkContext _ctx; private readonly string _section;
        public ComboBox Combo { get; }
        public TextBlock Info { get; }
        public List<NicCandidate> Nics { get; private set; } = new List<NicCandidate>();
        public event Action? Changed;
        public int Refreshes { get; private set; }
        public string LastWarning { get; private set; } = "";
        private readonly DispatcherTimer _deb;
        private bool _filling, _wasUp = true;
        private readonly Func<NicCandidate, bool>? _filter;

        public NicPicker(NkContext ctx, string section, string prefix, Func<NicCandidate, bool>? filter = null, double width = 460)
        {
            _ctx = ctx; _section = section; _filter = filter; Name = prefix + "-scheda-selettore";
            Combo = Ui.Combo(width, Array.Empty<object>()); Combo.Name = prefix + "-scheda"; Combo.MinWidth = 220; Combo.MaxWidth = 720;
            Info = new TextBlock { Name = prefix + "-scheda-info", TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, FontSize = Ui.Fs(12), Margin = new Thickness(0, 0, 0, 6) };
            var refresh = Ui.Btn("↻", () => Refresh()); refresh.Name = prefix + "-scheda-aggiorna"; ToolTip.SetTip(refresh, "Rileggi le schede di rete");
            Children.Add(Ui.Row(Ui.Label("Interfaccia"), Combo, refresh)); Children.Add(Info);
            Combo.SelectionChanged += (_, _) => { if (_filling) return; Save(); Describe(); Changed?.Invoke(); };
            _deb = new DispatcherTimer { Interval = Debounce }; _deb.Tick += (_, _) => { _deb.Stop(); Refresh(); };
            NetworkChange.NetworkAddressChanged += OnNet; NetworkChange.NetworkAvailabilityChanged += OnNetAvail;
            DetachedFromVisualTree += (_, _) => { NetworkChange.NetworkAddressChanged -= OnNet; NetworkChange.NetworkAvailabilityChanged -= OnNetAvail; };
            AttachedToVisualTree += (_, _) => { NetworkChange.NetworkAddressChanged -= OnNet; NetworkChange.NetworkAvailabilityChanged -= OnNetAvail; NetworkChange.NetworkAddressChanged += OnNet; NetworkChange.NetworkAvailabilityChanged += OnNetAvail; };
            Refresh();
        }
        private void OnNet(object? s, EventArgs e) => NetworkChanged();
        private void OnNetAvail(object? s, NetworkAvailabilityEventArgs e) => NetworkChanged();
        /// <summary>Evento di cambio rete (anche dai test): rilettura dopo il debounce.</summary>
        internal void NetworkChanged() => Dispatcher.UIThread.Post(() => { _deb.Interval = Debounce; _deb.Stop(); _deb.Start(); });

        private string Saved => (_ctx.Data.NicChoices ?? new List<string>()).Where(x => x.StartsWith(_section + "|")).Select(x => x[(_section.Length + 1)..]).FirstOrDefault() ?? "";
        private void Save()
        {
            var l = _ctx.Data.NicChoices ??= new List<string>(); l.RemoveAll(x => x.StartsWith(_section + "|"));
            if (Manual.Length > 0) l.Add(_section + "|" + Manual);
            try { _ctx.Save(); } catch { }
        }

        private sealed class Item { public NicCandidate? Nic; public string Text = ""; public override string ToString() => Text; }

        /// <summary>Rilegge le schede e ricostruisce l'elenco mantenendo la scelta (salvata o corrente).</summary>
        public void Refresh()
        {
            Refreshes++;
            var keep = Combo.SelectedItem is Item { Nic: { } k } ? k.Name : Saved;
            List<NicCandidate> all; try { all = Source(); } catch { all = new List<NicCandidate>(); }
            if (_filter != null) all = all.Where(_filter).ToList();
            Nics = all;
            var auto = NicSelect.Pick(all, "", out var why);
            var items = new List<Item> { new Item { Text = auto != null ? $"Automatica (consigliata) — {auto.Name} · {auto.Kind} · {auto.IpText} · gw {auto.GatewayText}" : "Automatica — nessuna scheda valida in questo momento" } };
            items.AddRange(all.OrderByDescending(c => c == auto).ThenBy(c => c.Virtual).ThenByDescending(c => c.Up).Select(c => new Item { Nic = c, Text = NicSelect.Describe(c, c == auto) }));
            _filling = true;
            Combo.ItemsSource = items;
            var idx = keep.Length > 0 ? items.FindIndex(i => i.Nic != null && i.Nic.Name == keep) : 0;
            if (keep.Length > 0 && idx < 0)
            {
                // la scheda scelta non c'è più: resta la scelta (voce segnaposto) con avviso; i test usano l'automatica
                items.Insert(1, new Item { Nic = new NicCandidate { Name = keep, Description = "non presente" }, Text = $"{keep} · NON PRESENTE (scollegata o disattivata)" });
                Combo.ItemsSource = null; Combo.ItemsSource = items; idx = 1;
            }
            Combo.SelectedIndex = Math.Max(0, idx);
            _filling = false;
            Describe(); Changed?.Invoke();
        }

        /// <summary>Scheda scelta a mano («» = automatica).</summary>
        public string Manual => Combo.SelectedItem is Item { Nic: { } c } ? c.Name : "";
        public void Choose(string name) { var items = Combo.ItemsSource as List<Item>; var i = items?.FindIndex(x => x.Nic?.Name == name) ?? -1; Combo.SelectedIndex = Math.Max(0, i); }

        /// <summary>Scelta effettiva rilette le schede in QUESTO momento (avvio test): scheda e motivo (null = nessuna valida).</summary>
        public NicCandidate? Resolve(out string reason)
        {
            List<NicCandidate> all; try { all = Source(); } catch { all = new List<NicCandidate>(); }
            if (_filter != null) all = all.Where(_filter).ToList();
            Nics = all;
            var c = NicSelect.Pick(all, Manual, out reason);
            ISinapsiNetworking.FileLog.Write($"[{_section}] scelta scheda all'avvio del test: {(c != null ? c.Name + " (" + c.Kind + ", " + c.IpText + " → " + c.GatewayText + ")" : "nessuna")} · {reason}");
            return c;
        }

        private void Describe()
        {
            var man = Manual; var cur = man.Length > 0 ? Nics.FirstOrDefault(n => n.Name == man) : null;
            var eff = NicSelect.Pick(Nics, man, out var why);
            string txt; bool warn = false;
            if (man.Length > 0 && (cur == null || !cur.Up))
            {
                txt = $"⚠ La scheda scelta «{man}» {(cur == null ? "non è presente" : "è scollegata")}" + (eff != null ? $": i test useranno l'automatica «{eff.Name}» finché non torna." : ": nessuna altra scheda valida.");
                warn = true;
                if (_wasUp) { LastWarning = txt; _ctx.Notify(txt, true); }
                _wasUp = false;
            }
            else
            {
                _wasUp = true;
                if (eff == null) { txt = "⚠ Nessuna scheda valida: " + NicSelect.NoNicReason(Nics); warn = true; }
                else
                {
                    var sus = NicSelect.Suspects(eff);
                    txt = (eff.Wireless && !eff.Virtual ? "Wi-Fi (802.11)" : eff.Virtual ? "scheda virtuale/VPN" : "Ethernet cablata") + $" · {eff.Name} · {eff.IpText} → gateway {eff.GatewayText} · {why}" +
                        (sus.Count > 0 && !(sus.Count == 1 && sus[0].StartsWith("non è la scheda della rotta") && man.Length > 0) ? "\n⚠ " + string.Join("; ", sus) + "." : "") +
                        (man.Length == 0 && Nics.Any(n => (n.Virtual || NicSelect.IsExcluded(n)) && n.Up) ? "\nNon usate in automatico: " + string.Join(", ", Nics.Where(n => (n.Virtual || NicSelect.IsExcluded(n)) && n.Up).Select(n => n.Name + (NicSelect.IsExcluded(n) ? " (esclusa)" : " (virtuale/VPN)"))) + "." : "");
                    warn = sus.Count > 0 && man.Length == 0;
                    var hint = NicRegistry.ServiceHint(eff); var hints = string.Join("\n\n", Nics.Select(NicRegistry.ServiceHint).Where(h => h.Length > 0).Distinct());
                    ToolTip.SetTip(Info, hint.Length > 0 ? hint : hints.Length > 0 ? hints : null);
                }
            }
            Info.Text = txt; Info.Foreground = warn ? Ui.Warn : Ui.TextDim;
        }
    }
}
