// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;
using ISinapsiNetworking.Report;

namespace ISinapsiNetworking.Modules
{
    /// <summary>Modulo 10 (parte 0.1) - Calcolatore subnet e VLSM, Wake-on-LAN.</summary>
    internal sealed class ToolsModule : INkModule
    {
        public string Id => "strumenti";
        public string Title => "Subnet, VLAN e WoL";
        private Control? _vlanCard;
        internal void ShowVlan() => Avalonia.Threading.DispatcherTimer.RunOnce(() => _vlanCard?.BringIntoView(), TimeSpan.FromSeconds(0.5));
        public int Order => 10;
        private NkContext _ctx = null!;
        private TextBox _mac = null!, _wolOut = null!, _wolTarget = null!;

        public void Initialize(NkContext ctx)
        {
            _ctx = ctx;
            ctx.DeviceActions.Add(new DeviceAction { Group = "Strumenti", Text = "Wake-on-LAN", When = h => h.Mac.Length > 0, Run = h => { ctx.Navigate(Id); _mac.Text = h.Mac; SendWol(); } });
        }

        public Control CreateView()
        {
            // Subnet
            var input = Ui.Input("192.168.10.77/26", 240, "IP/prefisso o IP maschera");
            var outp = Ui.Output(); outp.Height = 260;
            void Calc()
            {
                var t = (input.Text ?? "").Trim();
                var parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && Ipv4Subnet.TryParseIp(parts[1], out var m) && Ipv4Subnet.TryMaskToPrefix(m, out var pf)) t = parts[0] + "/" + pf;
                outp.Text = Ipv4Subnet.TryParse(t, out var s, out var err) ? s!.Describe() : err;
            }
            input.TextChanged += (o, e) => Calc(); Calc();
            static List<string> Lines(TextBox b) => (b.Text ?? "").Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
            var opSub = new OperationBar(_ctx, "subnet", "calcolo subnet", progress: false) { Result = () => new SimpleReport { Title = "Calcolatore subnet", Subtitle = input.Text ?? "", Rows = new List<(string, string)> { ("Indirizzo", input.Text ?? "") }, Details = Lines(outp) } };
            // VLSM
            var parent = Ui.Input("10.10.0.0/22", 200);
            var req = new TextBox { AcceptsReturn = true, Width = 300, Height = 150, FontFamily = Ui.Mono, Text = "Uffici 200\nVoIP 60\nTelecamere 30\nGestione 10\nPunto-punto 2" };
            var vout = Ui.Output(); vout.Height = 150;
            var vlsmTable = new List<List<string>>(); var vlsmNote = "";
            void Vlsmc()
            {
                try
                {
                    if (!Ipv4Subnet.TryParse(parent.Text ?? "", out var p, out var err)) { vout.Text = err; return; }
                    var reqs = (req.Text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l =>
                    {
                        var i = l.LastIndexOf(' ');
                        if (i < 0 || !int.TryParse(l.Substring(i + 1), out var n) || n < 1) throw new FormatException($"Riga non valida: \"{l}\" (atteso: nome numero_host)");
                        return new VlsmRequest { Name = l.Substring(0, i).Trim(), Hosts = n };
                    }).ToList();
                    var res = Vlsm.Allocate(p!, reqs);
                    vlsmTable = res.Select(r => new List<string> { r.Name, r.Hosts.ToString(), r.Subnet.ToString(), Ipv4Subnet.ToIp(r.Subnet.Mask), Ipv4Subnet.ToIp(r.Subnet.FirstHost), Ipv4Subnet.ToIp(r.Subnet.LastHost), Ipv4Subnet.ToIp(r.Subnet.Broadcast), ((long)r.Subnet.UsableHosts - r.Hosts).ToString() }).ToList();
                    var sb = new StringBuilder($"{"Nome",-16} {"Host",5}  {"Subnet",-18} {"Maschera",-16} {"Primo",-15} {"Ultimo",-15} {"Broadcast",-15} {"Liberi",6}\n");
                    foreach (var r in res)
                        sb.AppendLine($"{r.Name,-16} {r.Hosts,5}  {r.Subnet,-18} {Ipv4Subnet.ToIp(r.Subnet.Mask),-16} {Ipv4Subnet.ToIp(r.Subnet.FirstHost),-15} {Ipv4Subnet.ToIp(r.Subnet.LastHost),-15} {Ipv4Subnet.ToIp(r.Subnet.Broadcast),-15} {(long)r.Subnet.UsableHosts - r.Hosts,6}");
                    var used = res.Aggregate(0UL, (a, r) => a + r.Subnet.TotalAddresses);
                    sb.AppendLine($"\nUsati {used} indirizzi su {p!.TotalAddresses} ({100.0 * used / p.TotalAddresses:0.#}%).");
                    vout.Text = sb.ToString(); vlsmNote = $"Usati {used} indirizzi su {p!.TotalAddresses} ({100.0 * used / p.TotalAddresses:0.#}%).";
                }
                catch (Exception ex) { vout.Text = ex.Message; vlsmTable = new List<List<string>>(); }
            }
            parent.TextChanged += (o, e) => Vlsmc(); req.TextChanged += (o, e) => Vlsmc(); Vlsmc();
            var opVlsm = new OperationBar(_ctx, "vlsm", "calcolo VLSM", progress: false) { Result = () => vlsmTable.Count == 0 ? null : new SimpleReport { Title = "Piano di indirizzamento VLSM", Subtitle = parent.Text ?? "", Rows = new List<(string, string)> { ("Rete da suddividere", parent.Text ?? ""), ("Utilizzo", vlsmNote) },
                Columns = new List<string> { "Nome", "Host", "Subnet", "Maschera", "Primo", "Ultimo", "Broadcast", "Liberi" }, Table = vlsmTable.Select(r => r.ToList()).ToList() } };
            // VLAN (alpha4)
            var vin = new TextBox { Name = "vlan-piano", AcceptsReturn = true, Width = 420, Height = 150, FontFamily = Ui.Mono, Text = "10 Uffici 192.168.10.0/24\n20 VoIP 192.168.20.0/24\n30 Telecamere 192.168.30.0/24\n40 Ospiti 192.168.40.0/24\n99 Gestione 10.99.0.0/28" };
            var vtab = Ui.Output(); vtab.Height = 150; vtab.Name = "vlan-tabella";
            var vcfg = Ui.Output(); vcfg.Height = 230; vcfg.Name = "vlan-config";
            var vkind = Ui.Combo(220, new object[] { "Cisco IOS / IOS-XE", "MikroTik RouterOS 7" }, 0); vkind.Name = "vlan-sintassi";
            var vchk = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4) };
            void Vlan()
            {
                var (vl, ve, vw) = VlanCalc.Parse(vin.Text);
                vtab.Text = VlanCalc.Table(vl) + (vl.Count > 0 ? $"\nTrunk (allowed vlan): {VlanCalc.Compact(vl.Select(x => x.Id))}" : "");
                vchk.Text = ve.Count == 0 && vw.Count == 0 ? "✓ Nessun problema: ID 1-4094 unici, subnet senza sovrapposizioni." : string.Join("\n", ve.Select(x => "✗ " + x).Concat(vw.Select(x => "⚠ " + x)));
                vchk.Foreground = ve.Count > 0 ? Ui.Err : vw.Count > 0 ? Ui.Warn : Ui.Lime;
                vcfg.Text = ve.Count > 0 ? "Correggere gli errori per generare la configurazione." : vkind.SelectedIndex == 1 ? VlanCalc.MikroTik(vl) : VlanCalc.Cisco(vl);
            }
            vin.TextChanged += (o, e) => Vlan(); vkind.SelectionChanged += (o, e) => Vlan(); Vlan();
            var opVlan = new OperationBar(_ctx, "vlan", "piano VLAN", progress: false) { Result = () =>
            {
                var (vl, ve, vw) = VlanCalc.Parse(vin.Text);
                if (vl.Count == 0) return null;
                return new SimpleReport { Title = "Piano VLAN (IEEE 802.1Q)", Subtitle = $"{vl.Count} VLAN · trunk {VlanCalc.Compact(vl.Select(x => x.Id))}", Rows = new List<(string, string)> { ("VLAN", vl.Count.ToString()), ("Trunk (allowed vlan)", VlanCalc.Compact(vl.Select(x => x.Id))), ("Controlli", vchk.Text ?? "") },
                    Details = Lines(vtab).Concat(new[] { "", "Configurazione di esempio (" + (vkind.SelectedItem?.ToString() ?? "") + "):" }).Concat(Lines(vcfg)).ToList(), Notes = "Configurazione di esempio da verificare prima di applicarla: l'app non si collega agli apparati." };
            } };
            // WoL
            _mac = Ui.Input("", 200, "00:11:22:AA:BB:CC");
            _wolTarget = Ui.Input("", 200, "vuoto = broadcast di ogni rete");
            _wolOut = Ui.Output(); _wolOut.Height = 90;
            var opWol = new OperationBar(_ctx, "wol", "Wake-on-LAN", progress: false) { Result = () => Lines(_wolOut).Count == 0 ? null : new SimpleReport { Title = "Wake-on-LAN", Subtitle = _mac.Text ?? "", Rows = new List<(string, string)> { ("MAC", _mac.Text ?? ""), ("Destinazione", (_wolTarget.Text ?? "").Length > 0 ? _wolTarget.Text! : "broadcast") }, Details = Lines(_wolOut) } };
            var content = new StackPanel
            {
                Margin = new Thickness(12),
                Children =
                {
                    Ui.Title("Calcolatore subnet"),
                    Ui.Card(new StackPanel { Children = { Ui.Row(Ui.Label("Indirizzo"), input, Ui.Label("es. 10.0.0.5/30 oppure 10.0.0.5 255.255.255.252", true)), outp, opSub } }),
                    Ui.Title("VLSM"),
                    Ui.Card(new StackPanel { Children = { Ui.Row(Ui.Label("Rete da suddividere"), parent), Ui.Label("Una riga per subnet: nome e numero di host. Assegnazione dalla più grande alla più piccola.", true), Ui.Row(req), vout, opVlsm } }),
                    Ui.Title("VLAN (IEEE 802.1Q)"),
                    (_vlanCard = Ui.Card(new StackPanel { Children = { Ui.Label("Una riga per VLAN: ID, nome e, se serve, subnet (es. 10 Uffici 192.168.10.0/24). Gateway = primo host. Solo testo da copiare: l'app non si collega agli apparati.", true),
                        Ui.Row(vin, vtab), vchk, Ui.Row(Ui.Label("Configurazione di esempio"), vkind), vcfg, opVlan } })),
                    Ui.Title("Wake-on-LAN"),
                    Ui.Card(new StackPanel { Children = { Ui.Row(Ui.Label("MAC"), _mac, Ui.Label("Destinazione"), _wolTarget, Ui.Btn("Invia magic packet", SendWol, true)),
                        Ui.Label("Pacchetto UDP alle porte 9 e 7. Per una subnet remota indicarne il broadcast diretto (es. 192.168.20.255): il router deve inoltrarlo.", true), _wolOut, opWol } }),
                }
            };
            return new ScrollViewer { Content = content };
        }

        private void SendWol()
        {
            try
            {
                var mac = WakeOnLan.ParseMac(_mac.Text ?? "");
                var targets = new List<IPAddress>();
                var t = (_wolTarget.Text ?? "").Trim();
                if (t.Length > 0) targets.Add(IPAddress.Parse(t));
                else
                {
                    targets.Add(IPAddress.Broadcast);
                    targets.AddRange(NetInfo.LocalSubnets().Where(s => s.subnet.Prefix < 31).Select(s => Ipv4Subnet.ToIPAddress(s.subnet.Broadcast)));
                }
                var sent = WakeOnLan.Send(WakeOnLan.BuildPacket(mac), targets, new[] { 9, 7 });
                _wolOut.Text = $"[{DateTime.Now:HH:mm:ss}] Magic packet per {WakeOnLan.FormatMac(mac)} inviato a {string.Join(", ", sent)}\n" + _wolOut.Text;
                _ctx.Status("Wake-on-LAN inviato a " + WakeOnLan.FormatMac(mac));
            }
            catch (Exception ex) { _wolOut.Text = "Errore: " + ex.Message + "\n" + _wolOut.Text; }
        }
    }
}
