// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;
using ISinapsiNetworking.Report;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// Manutenzione rete (alpha4, porting della sezione RETE di iSINAPSi PCXX1): test Internet rapido, cache DNS/ARP, reset dello stack
    /// con doppia conferma e fotografia della configurazione, profili Wi-Fi (senza chiavi), pagina Wi-Fi di Windows, editor del file hosts
    /// con copia di sicurezza, collegamenti a ncpa.cpl e firewall.cpl. Nessuna azione parte da sola: tutto da un clic.
    /// </summary>
    internal sealed class MaintenanceModule : INkModule
    {
        public string Id => "manutenzione";
        public string Title => "Manutenzione rete";
        public int Order => 5;
        private NkContext _ctx = null!;
        private TextBox _out = null!;
        private bool _busy;
        private OperationBar _op = null!;
        private string _lastOp = ""; private DateTime _lastStart; private int _logMark;
        public void Initialize(NkContext ctx) { _ctx = ctx; }

        public Control CreateView()
        {
            _out = Ui.Output(); _out.Height = 260; _out.IsTabStop = false; _out.Name = "mt-registro";
            var m = _ctx.Os.Maintenance;
            _op = new OperationBar(_ctx, "manutenzione", "manutenzione rete") { Result = () =>
            {
                var t = (_out.Text ?? ""); var part = _logMark <= t.Length ? t.Substring(_logMark) : t;
                var lines = part.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
                return lines.Count == 0 ? null : new SimpleReport { Title = "Manutenzione rete - " + _lastOp, Subtitle = _lastStart.ToString("dd/MM/yyyy HH:mm"), Created = _lastStart, Rows = new List<(string, string)> { ("Operazione", _lastOp), ("Computer", Environment.MachineName) }, Details = lines };
            } };
            Button B(string text, string name, Func<Task> run, string tip, bool primary = false, bool tracked = true)
            {
                var b = Ui.Btn(text, () => _ = Guard(run, tracked ? text.TrimEnd('…') : null), primary); b.Name = name; ToolTip.SetTip(b, tip); return b;
            }
            var na = m.IsAvailable ? null : Ui.Label("Su questo sistema le funzioni di manutenzione che modificano la configurazione non sono disponibili in questa versione (su macOS richiedono privilegi di amministratore; le interfacce restano consultabili in sola lettura nella scheda di rete).", true);
            var content = new StackPanel
            {
                Margin = new Thickness(12),
                Children =
                {
                    Ui.Title("Manutenzione rete"),
                    Ui.Label("Ogni azione parte solo con un clic. Quelle che modificano il sistema chiedono conferma e l'autorizzazione di amministratore (UAC) al momento dell'uso.", true),
                    Ui.Card(new StackPanel { Children = {
                        Ui.Label("DIAGNOSTICA RAPIDA", true),
                        Ui.Row(B("Test Internet rapido", "mt-test-internet", QuickTest, "Ping a 8.8.8.8 e 1.1.1.1 (4 richieste ciascuno) e risoluzione DNS di www.google.com", true)),
                    } }),
                    Ui.Card(new StackPanel { Children = {
                        Ui.Label("CACHE E STACK DI RETE", true),
                        Ui.Row(B("Svuota cache DNS", "mt-flushdns", FlushDns, "ipconfig /flushdns"),
                               B("Svuota cache ARP…", "mt-arp", FlushArp, "netsh interface ip delete arpcache (UAC)"),
                               B("Reset completo stack di rete…", "mt-reset", NetReset, "netsh winsock reset, netsh int ip reset, ipconfig /flushdns, /release, /renew (UAC, richiede riavvio)")),
                    } }),
                    Ui.Card(new StackPanel { Children = {
                        Ui.Label("WI-FI", true),
                        Ui.Row(B("Elenca profili Wi-Fi", "mt-wifi-profili", WifiProfiles, "netsh wlan show profiles: solo i nomi delle reti salvate, mai le chiavi"),
                               B("Password Wi-Fi…", "mt-wifi-password", WifiPassword, "Apre la pagina Wi-Fi delle Impostazioni di Windows: la chiave la vede il proprietario, l'app non la legge")),
                    } }),
                    Ui.Card(new StackPanel { Children = {
                        Ui.Label("FILE HOSTS E COLLEGAMENTI", true),
                        Ui.Row(new Control[] { B("Modifica file hosts…", "mt-hosts", EditHosts, "Editor con controllo delle righe, copia di sicurezza datata accanto al file e svuotamento della cache DNS (UAC)") }
                            .Concat(NetCommands.ShortcutsForPlatform().Select(sc => (Control)B(sc.text, "mt-link-" + (sc.arg.Length > 0 ? sc.arg : sc.exe).Replace(".", "").Replace("/", "").Replace(" ", "").Replace(":", "").Replace("?", ""), () => { Open(sc.exe, sc.arg); return Task.CompletedTask; }, sc.text, tracked: false))).ToArray()),
                    } }),
                    Ui.Label("Ultima operazione (avanzamento, durata ed esportazione del suo registro)", true),
                    _op,
                    Ui.Label("Registro", true),
                    _out,
                }
            };
            if (na != null) content.Children.Insert(2, na);
            return new ScrollViewer { Content = content };
        }

        private async Task Guard(Func<Task> run, string? op)
        {
            if (_busy) { _ctx.Status("Attendere la fine dell'operazione in corso."); return; }
            _busy = true;
            if (op != null) { _lastOp = op; _lastStart = DateTime.Now; _logMark = (_out.Text ?? "").Length; _op.Start(op, indeterminate: true); }
            bool ok = true;
            try { await run(); }
            catch (Exception ex) { ok = false; Log("Errore: " + ex.Message); Diag.Write("Manutenzione rete", ex); }
            finally { _busy = false; if (op != null && _op.Running) _op.Finish(op + (ok ? ": completato" : ": errore"), ok); }
        }

        internal void Log(string s)
        {
            void Do() { var t = (_out.Text ?? "") + s.TrimEnd() + "\n"; if (t.Length > 200_000) t = t.Substring(t.Length - 150_000); _out.Text = t; _out.CaretIndex = t.Length; }
            if (Dispatcher.UIThread.CheckAccess()) Do(); else Dispatcher.UIThread.Post(Do);
        }

        private void Header(string s) => Log($"\n[{DateTime.Now:HH:mm:ss}] ── {s}");

        private async Task QuickTest()
        {
            Header("Test Internet rapido");
            int step = 0; const int steps = 9;
            foreach (var host in new[] { "8.8.8.8", "1.1.1.1" })
            {
                using var p = new Ping(); int ok = 0; long sum = 0;
                for (int i = 0; i < 4; i++)
                {
                    _op.Report(step++ * 100.0 / steps, $"ping {host} ({i + 1}/4)");
                    try { var r = await p.SendPingAsync(IPAddress.Parse(host), 2000); if (r.Status == IPStatus.Success) { ok++; sum += r.RoundtripTime; Log($"  {host}: {r.RoundtripTime} ms"); } else Log($"  {host}: {r.Status}"); }
                    catch (Exception ex) { Log($"  {host}: {(ex.InnerException ?? ex).Message}"); }
                }
                Log(ok > 0 ? $"  {host}: {ok}/4 risposte, media {sum / ok} ms" : $"  {host}: nessuna risposta");
            }
            _op.Report(8 * 100.0 / steps, "risoluzione DNS");
            try { var a = await Dns.GetHostAddressesAsync("www.google.com"); Log("  DNS www.google.com → " + string.Join(", ", a.Select(x => x.ToString()).Take(4))); }
            catch (Exception ex) { Log("  DNS non riuscito: " + ex.Message); }
        }

        private async Task FlushDns() { Header("Svuota cache DNS (ipconfig /flushdns)"); Log(await _ctx.Os.Nic.FlushDnsAsync()); }

        private async Task FlushArp()
        {
            if (await Dialogs.Show(_ctx.MainWindow, "Svuotare la cache ARP (netsh interface ip delete arpcache)?\n\nWindows chiederà l'autorizzazione di amministratore.", Brand.Name, yesNo: true) != DlgResult.Yes) return;
            Header("Svuota cache ARP");
            var (ok, o) = await _ctx.Os.Maintenance.FlushArpAsync();
            Log(o); Log(ok ? "Fatto." : "Non riuscito.");
        }

        private async Task NetReset()
        {
            var t1 = "Eseguire il reset completo dello stack di rete?\n\nVerranno eseguiti: netsh winsock reset, netsh int ip reset, ipconfig /flushdns, ipconfig /release e /renew.\n" +
                     "Le impostazioni IP statiche e alcuni software di rete (VPN, firewall di terze parti) potrebbero dover essere riconfigurati. La sessione remota (RDP, AnyDesk, RustDesk) può cadere.\n\n" +
                     "Prima del reset l'app salva una fotografia della configurazione (ipconfig /all, netsh, route) nella cartella Esportazioni.\nAl termine è NECESSARIO riavviare l'host.";
            if (await Dialogs.Show(_ctx.MainWindow, t1, Brand.Name, yesNo: true, warning: true) != DlgResult.Yes) return;
            var (okP, word, _) = await Dialogs.Prompt(_ctx.MainWindow, Brand.Name, "Seconda conferma: scrivere RESET per procedere.", false);
            if (!okP || !string.Equals(word.Trim(), "RESET", StringComparison.Ordinal)) { Log("Reset annullato (seconda conferma non data)."); return; }
            Header("Reset completo stack di rete");
            var snap = await _ctx.Os.Maintenance.SnapshotAsync();
            if (snap.Length > 0)
            {
                try
                {
                    var path = Path.Combine(AppPaths.Exports, $"configurazione-prima-del-reset-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
                    SafeIo.WriteAllText(path, ReportBranding.ApplyText($"{Brand.Name} {Brand.Version} · {Brand.ReportFooter}\r\n{_ctx.Data.Stamp?.Text()}\r\n\r\n" + snap.Replace("\n", "\r\n"), "", true), new UTF8Encoding(true));
                    Log("Fotografia della configurazione salvata: " + path);
                }
                catch (Exception ex) { Log("Fotografia della configurazione NON salvata. " + SafeIo.Describe(ex)); if (await Dialogs.Show(_ctx.MainWindow, "La fotografia della configurazione non è stata salvata:\n" + SafeIo.Describe(ex) + "\n\nProcedere comunque con il reset?", Brand.Name, yesNo: true, warning: true) != DlgResult.Yes) { Log("Reset annullato."); return; } }
            }
            var (ok, o) = await _ctx.Os.Maintenance.NetworkResetAsync();
            Log(o);
            Log(ok ? "Reset completato: RIAVVIARE l'host per renderlo effettivo." : "Reset non completato.");
            if (ok) await Dialogs.Show(_ctx.MainWindow, "Reset di rete completato.\n\nRiavviare l'host per renderlo effettivo.", Brand.Name);
        }

        private async Task WifiProfiles()
        {
            Header("Profili Wi-Fi (netsh wlan show profiles)");
            var (_, o) = await _ctx.Os.Maintenance.WifiProfilesAsync();
            Log(o.Length > 0 ? o : "Nessun dato (servizio WLAN assente o nessuna scheda Wi-Fi).");
        }

        private Task WifiPassword()
        {
            Header("Password Wi-Fi");
            Log("L'app non legge le chiavi Wi-Fi: apre le impostazioni di sistema dove solo il proprietario può visualizzarle.");
            if (OperatingSystem.IsMacOS())
                Log("macOS: Impostazioni di Sistema › Wi-Fi › «…» accanto alla rete › Copia password (richiede Touch ID o password del Mac).");
            else if (OperatingSystem.IsLinux())
                Log("Linux: Impostazioni di rete / nm-connection-editor › scheda Sicurezza Wi-Fi › Mostra password.");
            else
            {
                Log("Windows 11: Impostazioni › Rete e Internet › Wi-Fi › Gestisci reti note › (rete) › «Visualizza la chiave di sicurezza Wi-Fi».");
                Log("Windows 10: Centro connessioni di rete › (rete Wi-Fi) › Proprietà wireless › Sicurezza › «Mostra caratteri».");
            }
            if (OperatingSystem.IsLinux()) _ctx.Os.Maintenance.OpenSystemTool("linux-net", "");
            else _ctx.Os.Launcher.OpenUrl(NetCommands.WifiSettingsUriForPlatform());
            return Task.CompletedTask;
        }

        private void Open(string exe, string arg)
        {
            Header("Apri " + exe + " " + arg);
            Log(_ctx.Os.Maintenance.OpenSystemTool(exe, arg) ? "Aperto." : "Non disponibile su questo sistema.");
        }

        private async Task EditHosts()
        {
            var m = _ctx.Os.Maintenance;
            var w = Dialogs.NewWindow("File hosts - " + Brand.Name);
            w.SizeToContent = SizeToContent.Manual; w.Width = 860; w.Height = 600; w.CanResize = true;
            var original = m.ReadHosts();
            var box = new TextBox { Name = "mt-hosts-testo", Text = original, AcceptsReturn = true, FontFamily = Ui.Mono, FontSize = Ui.Fs(13), TextWrapping = TextWrapping.NoWrap, Background = Ui.BgInput };
            var check = new TextBlock { Foreground = Ui.Lime, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6) };
            void Validate()
            {
                var e = NetCommands.ValidateHosts(box.Text);
                check.Text = e.Count == 0 ? "✓ Righe valide (IP seguito da uno o più nomi; # = commento)." : "⚠ " + string.Join("\n⚠ ", e.Take(8));
                check.Foreground = e.Count == 0 ? Ui.Lime : Ui.Warn;
            }
            box.TextChanged += (o, e) => Validate(); Validate();
            bool save = false;
            var bSave = Ui.Btn("Salva (UAC)", () => { if (NetCommands.ValidateHosts(box.Text).Count == 0) { save = true; w.Close(); } }, true);
            var bCancel = Ui.Btn("Annulla", () => w.Close()); bCancel.IsCancel = true;
            var bDir = Ui.Btn("Apri cartella", () => _ctx.Os.Launcher.OpenFolder(Path.GetDirectoryName(m.HostsPath) ?? ""));
            var top = new StackPanel { Children = { Ui.Label(m.HostsPath + " · al salvataggio: copia di sicurezza hosts." + Brand.Slug + "-AAAAMMGG-HHMMSS.bak nella stessa cartella, poi ipconfig /flushdns.", true) } };
            var bottom = new StackPanel { Children = { check, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { bDir, bCancel, bSave } } } };
            var dock = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
            dock.Children.Add(top); dock.Children.Add(bottom); dock.Children.Add(box);
            w.Content = dock;
            await Dialogs.ShowWindow(w, _ctx.MainWindow);
            if (!save) return;
            var text = box.Text ?? "";
            if (NetCommands.NormalizeHosts(text) == NetCommands.NormalizeHosts(original)) { Log("File hosts invariato: niente da salvare."); return; }
            Header("Salvataggio del file hosts");
            var (ok, o) = await m.WriteHostsAsync(text);
            Log(o); Log(ok ? "File hosts salvato." : "Salvataggio non riuscito.");
        }
    }
}
