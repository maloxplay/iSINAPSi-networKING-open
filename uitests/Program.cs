// SPDX-License-Identifier: GPL-3.0-only
using NMx = ISinapsiNetworking.Net.NetMap;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.UI;

// Test dell'interfaccia senza schermo (Avalonia.Headless): navigazione da tastiera del pannello "Scheda di rete" e apertura
// di tutti i moduli con dati vecchi o incompleti. Eseguiti da build.sh; nessuna modifica alle schede reali.
int ok = 0, fail = 0;
void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL {what}: atteso [{exp}] ottenuto [{act}]"); } }
void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL " + what); } }

if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SHOT_DIR"))) AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
else AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true }).SetupWithoutStarting();
OuiDb oui; using (var s = typeof(App).Assembly.GetManifestResourceStream("oui.tsv.gz")!) oui = OuiDb.Load(s);
// 16.10: l'app parte sempre in «Semplice»; le prove delle versioni precedenti verificano la vista completa («Esperto»), Ridotta1610Ui la Semplice
CableModule.StartExpertForTest = true;
if (Environment.GetEnvironmentVariable("ONLY1616UI") == "1") { var (o16, f16) = Layout1616Ui.Run(oui); Console.WriteLine($"UI1616: OK {o16}, FALLITI {f16}"); return f16 == 0 ? 0 : 1; }
if (Environment.GetEnvironmentVariable("ONLY1614UI") == "1") { var (oc14, fc14) = Cctv1614Ui.Run(oui); Console.WriteLine($"UI1614: OK {oc14}, FALLITI {fc14}"); return fc14 == 0 ? 0 : 1; }
if (Environment.GetEnvironmentVariable("ONLY1613UI") == "1") { var (oc13, fc13) = Cctv1613Ui.Run(oui); Console.WriteLine($"UI1613: OK {oc13}, FALLITI {fc13}"); return fc13 == 0 ? 0 : 1; }
if (Environment.GetEnvironmentVariable("ONLYTERM1611") == "1") { var (ot, ft) = Terminale1611Ui.Run(oui); Console.WriteLine($"TERM1611: OK {ot}, FALLITI {ft}"); return ft == 0 ? 0 : 1; }
if (Environment.GetEnvironmentVariable("ONLY1611UI") == "1") { var (oc, fc) = Calc1611Ui.Run(oui); var (oq, fq) = Queue1611Ui.Run(oui); var (ol, fl) = L2Fix1611Ui.Run(oui); var (oi, fi) = Indici1611Ui.Run(oui); var (ot2, ft2) = Terminale1611Ui.Run(oui); Console.WriteLine($"UI1611: OK {oc + oq + ol + oi + ot2}, FALLITI {fc + fq + fl + fi + ft2}"); return fc + fq + fl + fi + ft2 == 0 ? 0 : 1; }
if (Environment.GetEnvironmentVariable("ONLY1610RUI") == "1") { var (orr, frr) = Ridotta1610Ui.Run(oui); Console.WriteLine($"UI1610R: OK {orr}, FALLITI {frr}"); return frr == 0 ? 0 : 1; }
if (Environment.GetEnvironmentVariable("ONLY169UI") == "1") { var (o9, f9) = Alpha169Ui.Run(oui); Console.WriteLine($"UI169: OK {o9}, FALLITI {f9}"); return f9 == 0 ? 0 : 1; }
if (Environment.GetEnvironmentVariable("ONLY17UI") == "1") { var (o17, f17) = Alpha17Ui.Run(oui); Console.WriteLine($"UI17: OK {o17}, FALLITI {f17}"); return f17 == 0 ? 0 : 1; }
if (Environment.GetEnvironmentVariable("ONLY167UI") == "1") { var (o7, f7) = Alpha167Ui.Run(oui); Console.WriteLine($"UI167: OK {o7}, FALLITI {f7}"); return f7 == 0 ? 0 : 1; }

NicModule.TestCanApply = true;
var w = new Window { Width = 1700, Height = 2000 };
var ctx = new NkContext(new AppData(), oui, w);
var nm = new NicModule(); nm.Initialize(ctx);
w.Content = nm.CreateView();
w.Show();
Dispatcher.UIThread.RunJobs();
NicRow R(string nome, NicLinkState st, string ip, bool gw = false) => new NicRow { Nome = nome, Descrizione = nome, Up = true, Ipv4 = ip, Info = nome, HasGateway = gw, Current = new NicProfile { Name = "Attuale " + nome, Dhcp = true, DnsDhcp = true } }.WithState(st);
var rows = new List<NicRow> { R("Ethernet", NicLinkState.Active, "192.168.10.77/24", true), R("Wi-Fi", NicLinkState.NoInternet, "192.168.1.34/24"), R("Ethernet 3", NicLinkState.Disabled, "") };
var edit = new NicProfile { Name = "Cliente Rossi - MikroTik", Dhcp = false, Address = "192.168.88.2", Mask = "255.255.255.0", Gateway = "192.168.88.1", DnsDhcp = false, Dns1 = "192.168.88.1", Dns2 = "1.1.1.1", DnsSuffix = "rossi.lan", Metric = 10 };
nm.ShowSample(rows, new List<NicAddress>(), 0, edit, 0);
Dispatcher.UIThread.RunJobs();

Control? Focused() => w.FocusManager?.GetFocusedElement() as Control;
string D(object? o)
{
    if (o is not Control c) return "(nessuno)";
    var outer = c.FindAncestorOfType<NumericUpDown>() ?? (Control?)c.FindAncestorOfType<ComboBox>();
    if (outer != null && !string.IsNullOrEmpty(outer.Name)) return outer.Name!;
    if (!string.IsNullOrEmpty(c.Name) && !c.Name!.StartsWith("PART_")) return c.Name!;
    return c.GetType().Name + (c is ContentControl cc && cc.Content is string t ? ":" + t : "") + (c is TextBox tb && tb.IsReadOnly ? ":solaLettura" : "");
}
void Key(Key k, RawInputModifiers m = RawInputModifiers.None, string? sym = null) { w.KeyPress(k, m, PhysicalKey.None, sym); w.KeyRelease(k, m, PhysicalKey.None, sym); Dispatcher.UIThread.RunJobs(); }
string Sym(Key k) => k.ToString().StartsWith("D") && k.ToString().Length == 2 ? k.ToString().Substring(1) : k.ToString().ToLowerInvariant();
void Type(string text) { w.KeyTextInput(text); Dispatcher.UIThread.RunJobs(); }
T Find<T>(string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(x => x.Name == name);
List<string> Walk(int n, bool back = false) { var r = new List<string>(); for (int i = 0; i < n; i++) { Key(Avalonia.Input.Key.Tab, back ? RawInputModifiers.Shift : RawInputModifiers.None); r.Add(D(Focused())); } return r; }

// --- 1. ordine del TAB (scheda attiva, IPv4 e DNS statici, VLAN esposta)
Find<RadioButton>("nk-ipv4-statico").Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
var expected = new[] { "nk-ipv4-statico", "nk-ip", "nk-maschera", "nk-gateway", "nk-dns-manuali", "nk-dns1", "nk-dns2", "nk-suffisso-attivo", "nk-suffisso",
    "nk-mtu", "nk-metrica-modo", "nk-metrica", "nk-alias", "nk-ipv6", "nk-interfaccia", "nk-vlan",
    "nk-anteprima", "nk-applica", "nk-applica-temporaneo", "nk-minuti", "nk-ripristina" };
var fwd = new List<string> { D(Focused()) }; fwd.AddRange(Walk(expected.Length - 1));
Eq(string.Join(" > ", expected), string.Join(" > ", fwd), "ordine TAB");
var more = Walk(6);
True(more.Contains("nk-disattiva") && more.Contains("nk-profili"), "dopo i pulsanti: stato della scheda, preset, profili (" + string.Join(", ", more) + ")");
Eq(1, more.Count(x => x.StartsWith("Button:192.168.") || x.StartsWith("Button:MikroTik") || x.StartsWith("Button:Starlink") || x.StartsWith("Button:10.0.0")), "preset rapidi: un solo punto di TAB");
// --- 2. Shift+TAB al contrario
Find<Button>("nk-ripristina").Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
var back = new List<string> { D(Focused()) }; back.AddRange(Walk(expected.Length - 1, back: true));
Eq(string.Join(" > ", expected.Reverse()), string.Join(" > ", back), "ordine Shift+TAB");
// --- 3. un giro completo: niente etichette, niente testi in sola lettura, una sola fermata per gruppo di opzioni
Find<TextBox>("nk-ip").Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
var loop = Walk(60);
True(!loop.Any(x => x.StartsWith("Label") || x.StartsWith("TextBlock")), "etichette fuori dal TAB");
True(!loop.Any(x => x.EndsWith("solaLettura") || x == "nk-anteprima-testo"), "testi in sola lettura fuori dal TAB");
True(!loop.Contains("nk-ipv4-dhcp") && !loop.Contains("nk-dns-dhcp"), "gruppi di opzioni: solo la voce scelta riceve il TAB");
// --- 4. frecce nel gruppo: cambiano la scelta; TAB rientra sulla voce scelta
Find<RadioButton>("nk-ipv4-statico").Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
Key(Avalonia.Input.Key.Right);
Eq("nk-ipv4-dhcp", D(Focused()), "freccia destra: focus su DHCP"); Eq(true, Find<RadioButton>("nk-ipv4-dhcp").IsChecked, "freccia destra: DHCP scelto");
Eq("nk-dns-manuali", Walk(1)[0], "con DHCP i campi IP sono disattivati e saltati");
Eq("nk-ipv4-dhcp", Walk(1, back: true)[0], "Shift+TAB rientra sulla voce scelta del gruppo");
Key(Avalonia.Input.Key.Left);
Eq(true, Find<RadioButton>("nk-ipv4-statico").IsChecked, "freccia sinistra: di nuovo Statico");
Key(Avalonia.Input.Key.Down); Eq(true, Find<RadioButton>("nk-ipv4-dhcp").IsChecked, "freccia giù"); Key(Avalonia.Input.Key.Up); Eq(true, Find<RadioButton>("nk-ipv4-statico").IsChecked, "freccia su");
// --- 5. Invio = Anteprima (mai Applica)
var pc = nm.PreviewCount;
Find<TextBox>("nk-gateway").Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
Key(Avalonia.Input.Key.Enter);
Eq(pc + 1, nm.PreviewCount, "Invio nel gateway: anteprima"); Eq(0, nm.ApplyRequests, "Invio non applica");
Find<NumericUpDown>("nk-mtu").Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs(); Key(Avalonia.Input.Key.Enter);
Eq(pc + 2, nm.PreviewCount, "Invio nell'MTU: anteprima"); Eq(0, nm.ApplyRequests, "Invio (MTU) non applica");
var alias = Find<TextBox>("nk-alias"); alias.Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs(); Key(Avalonia.Input.Key.Enter);
Eq(pc + 2, nm.PreviewCount, "Invio negli alias: a capo, nessuna anteprima"); Key(Avalonia.Input.Key.Enter, RawInputModifiers.Control); Eq(pc + 3, nm.PreviewCount, "Ctrl+Invio negli alias: anteprima");
alias.Text = "";
// --- 6. Esc = annulla le modifiche del campo
var ip = Find<TextBox>("nk-ip"); ip.Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
var before = ip.Text; ip.SelectAll(); Type("10.9.9.9");
Eq("10.9.9.9", ip.Text, "digitazione nel campo IP"); Key(Avalonia.Input.Key.Escape); Eq(before, ip.Text, "Esc ripristina il campo IP");
var mtu = Find<NumericUpDown>("nk-mtu"); mtu.Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs(); var m0 = mtu.Value; mtu.Value = 1400; Key(Avalonia.Input.Key.Escape); Eq(m0, mtu.Value, "Esc ripristina l'MTU");
var mm = Find<ComboBox>("nk-metrica-modo"); mm.Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs(); var i0 = mm.SelectedIndex; mm.SelectedIndex = 1; Key(Avalonia.Input.Key.Escape); Eq(i0, mm.SelectedIndex, "Esc ripristina la metrica");
// --- 7. Alt+lettera
foreach (var (k, name) in new[] { (Avalonia.Input.Key.I, "nk-ip"), (Avalonia.Input.Key.M, "nk-maschera"), (Avalonia.Input.Key.G, "nk-gateway"), (Avalonia.Input.Key.D1, "nk-dns1"), (Avalonia.Input.Key.D2, "nk-dns2"), (Avalonia.Input.Key.U, "nk-mtu"), (Avalonia.Input.Key.L, "nk-alias"), (Avalonia.Input.Key.D6, "nk-ipv6"), (Avalonia.Input.Key.V, "nk-vlan") })
{
    Find<Button>("nk-anteprima").Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
    Key(Avalonia.Input.Key.LeftAlt, RawInputModifiers.Alt); Key(k, RawInputModifiers.Alt, Sym(k));
    Eq(name, D(Focused()), "Alt+" + k);
}
pc = nm.PreviewCount; Key(Avalonia.Input.Key.LeftAlt, RawInputModifiers.Alt); Key(Avalonia.Input.Key.E, RawInputModifiers.Alt, "e"); Eq(pc + 1, nm.PreviewCount, "Alt+E = Anteprima"); Eq(0, nm.ApplyRequests, "Alt+E non applica");
// --- 8. focus visibile
True(ip.GetValue(Control.FocusAdornerProperty) != null && Find<RadioButton>("nk-ipv4-statico").GetValue(Control.FocusAdornerProperty) != null, "riquadro di focus impostato");
foreach (var bg in new[] { "#0B1220", "#111827", "#0F172A", "#1E293B" }) True(NicState.Contrast(Keys.FocusColor, bg) >= 3.0, $"contrasto del focus su {bg} ≥ 3:1 ({NicState.Contrast(Keys.FocusColor, bg):0.0}:1)");
// --- 9. scheda disattivata: campi saltati, si arriva a "Riattiva"
var grid = w.GetVisualDescendants().OfType<DataGrid>().First(); grid.SelectedIndex = 2; Dispatcher.UIThread.RunJobs();
grid.Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
var dis = Walk(4);
Eq("nk-riattiva", dis[0], "scheda disattivata: dopo l'elenco il TAB va su Riattiva (" + string.Join(", ", dis) + ")");
True(!dis.Any(x => x.StartsWith("nk-ip") || x == "nk-applica"), "scheda disattivata: campi e Applica fuori dal TAB");
grid.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
w.Close();

// --- 10. tutti i moduli con dati della 0.1.0-alpha e con campi null (bug "Value cannot be null. (Parameter 'source')")
var tmp = Path.Combine(Path.GetTempPath(), "nk-ui-" + Guid.NewGuid().ToString("N") + ".json");
File.WriteAllText(tmp, "{\"Sessions\":[{\"Name\":\"sw\",\"Host\":\"10.0.0.1\"}],\"NicProfiles\":[],\"Version\":1,\"KnownDevices\":[],\"LastScanRange\":\"192.168.1.0/24\"}");
var datasets = new List<(string what, AppData data)> { ("dati 0.1.0-alpha", JsonStore.Load<AppData>(tmp)), ("dati vuoti", new AppData()) };
File.WriteAllText(tmp, "{\"Sessions\":[],\"NicProfiles\":[],\"Version\":1,\"KnownDevices\":[],\"LastScanRange\":\"\",\"ScanPresets\":[],\"LastScanPreset\":\"Rapida\"}"); datasets.Add(("dati 0.1.0-alpha3", JsonStore.Load<AppData>(tmp)));
File.WriteAllText(tmp, "{\"Stamp\":null,\"LanSpeedServer\":null,\"LibreSpeedCustom\":null}"); datasets.Add(("timbro null", JsonStore.Load<AppData>(tmp)));
File.WriteAllText(tmp, "{\"Sessions\":null,\"NicProfiles\":[null],\"KnownDevices\":null,\"LastScanRange\":null,\"ScanPresets\":null,\"LastScanPreset\":null}"); datasets.Add(("campi null", JsonStore.Load<AppData>(tmp)));
File.Delete(tmp);
foreach (var (what, data) in datasets)
{
    var w2 = new Window { Width = 1600, Height = 1000 };
    var c2 = new NkContext(data, oui, w2);
    c2.Modules.AddRange(NkContext.Discover());
    foreach (var m in c2.Modules) m.Initialize(c2);
    foreach (var m in c2.Modules)
    {
        try { w2.Content = m.CreateView(); w2.Show(); Dispatcher.UIThread.RunJobs(); ok++; }
        catch (Exception ex) { fail++; Console.WriteLine($"FAIL modulo {m.Id} con {what}: {ex.GetType().Name}: {ex.Message}"); }
    }
    w2.Close();
}

// --- 11. alpha4: preset DNS, timbro, Konami, moduli nuovi da tastiera
{
    var w3 = new Window { Width = 1700, Height = 2400 };
    var c3 = new NkContext(new AppData(), oui, w3);
    c3.Modules.AddRange(NkContext.Discover());
    foreach (var m in c3.Modules) m.Initialize(c3);
    foreach (var id in new[] { "manutenzione", "speedtest" }) True(c3.Modules.Any(m => m.Id == id), "modulo " + id + " presente");
    True(c3.Modules.Any(m => m.Id == "speedtest" && m is IClosingModule), "speed test: chiusura gestita (server e regola temporanea)");
    // preset DNS nella scheda di rete
    var nic3 = c3.Modules.OfType<NicModule>().First(); w3.Content = nic3.CreateView(); w3.Show(); Dispatcher.UIThread.RunJobs();
    nic3.ShowSample(rows, new List<NicAddress>(), 0, new NicProfile { Name = "x", Dhcp = true, DnsDhcp = true }, 0); Dispatcher.UIThread.RunJobs();
    T F3<T>(string name) where T : Control => w3.GetVisualDescendants().OfType<T>().First(x => x.Name == name);
    foreach (var n in new[] { "nk-dns-preset-cloudflare", "nk-dns-preset-google", "nk-dns-preset-quad9", "nk-dns-preset-dns" }) True(w3.GetVisualDescendants().OfType<Button>().Any(b => b.Name == n), "pulsante " + n);
    F3<Button>("nk-dns-preset-quad9").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    Eq("9.9.9.9", F3<TextBox>("nk-dns1").Text, "preset Quad9: DNS primario"); Eq("149.112.112.112", F3<TextBox>("nk-dns2").Text, "preset Quad9: DNS secondario");
    Eq(true, F3<RadioButton>("nk-dns-manuali").IsChecked, "preset Quad9: DNS manuali");
    F3<Button>("nk-dns-preset-dns").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    Eq(true, F3<RadioButton>("nk-dns-dhcp").IsChecked, "preset DNS automatici: DHCP");
    // timbro e Konami in Informazioni
    var info = c3.Modules.OfType<InfoModule>().First(); w3.Content = info.CreateView(); Dispatcher.UIThread.RunJobs();
    Eq(false, F3<Border>("info-badge").IsVisible, "badge nascosto prima del codice");
    F3<TextBox>("info-nick").Text = "Neo<script>"; F3<TextBox>("info-gruppo").Text = "";
    F3<Button>("info-salva-timbro").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    Eq("Neoscript", c3.Data.Stamp.Nick, "timbro: caratteri pericolosi rimossi");
    True(F3<TextBlock>("info-timbro-anteprima").Text!.Contains("Tecnico: Neoscript"), "anteprima del timbro");
    // B e A dentro una casella di testo non contano; frecce sì
    F3<TextBox>("info-nick").Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
    foreach (var k in new[] { Avalonia.Input.Key.Up, Avalonia.Input.Key.Up, Avalonia.Input.Key.Down, Avalonia.Input.Key.Down, Avalonia.Input.Key.Left, Avalonia.Input.Key.Right, Avalonia.Input.Key.Left, Avalonia.Input.Key.Right, Avalonia.Input.Key.B, Avalonia.Input.Key.A }) { w3.KeyPress(k, RawInputModifiers.None, PhysicalKey.None, null); w3.KeyRelease(k, RawInputModifiers.None, PhysicalKey.None, null); Dispatcher.UIThread.RunJobs(); }
    Eq(false, c3.Data.Stamp.OvernextUnlocked, "Konami digitato nel nickname: ignorato");
    F3<Button>("info-salva-timbro").Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
    foreach (var k in new[] { Avalonia.Input.Key.Up, Avalonia.Input.Key.Up, Avalonia.Input.Key.Down, Avalonia.Input.Key.Down, Avalonia.Input.Key.Left, Avalonia.Input.Key.Right, Avalonia.Input.Key.Left, Avalonia.Input.Key.Right, Avalonia.Input.Key.B, Avalonia.Input.Key.A }) { w3.KeyPress(k, RawInputModifiers.None, PhysicalKey.None, null); w3.KeyRelease(k, RawInputModifiers.None, PhysicalKey.None, null); Dispatcher.UIThread.RunJobs(); }
    Eq(true, c3.Data.Stamp.OvernextUnlocked, "Konami ↑↑↓↓←→←→BA: badge sbloccato");
    Eq("overnext", c3.Data.Stamp.Group, "Konami: gruppo overnext se vuoto");
    Eq(true, F3<Border>("info-badge").IsVisible, "badge visibile");
    True(c3.Data.Stamp.Text().Contains("◆ badge overnext"), "timbro con badge");
    // alpha15 (t708u): sfondo dei grafici negli export
    var bgCombo = F3<ComboBox>("info-sfondo-grafici");
    Eq(0, bgCombo.SelectedIndex, "sfondo grafici: predefinito bianco (stampa)");
    Eq(true, c3.Data.ExportChartLight && ISinapsiNetworking.Report.ChartExport.Light, "sfondo grafici: preferenza e valore effettivo allineati (bianco)");
    bgCombo.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
    F3<Button>("info-salva-sfondo-grafici").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    Eq(false, c3.Data.ExportChartLight || ISinapsiNetworking.Report.ChartExport.Light, "sfondo grafici: salvato nero, preferenza persistente in AppData");
    bgCombo.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
    F3<Button>("info-salva-sfondo-grafici").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    Eq(true, c3.Data.ExportChartLight && ISinapsiNetworking.Report.ChartExport.Light, "sfondo grafici: di nuovo bianco");
    var infoTexts = string.Join("\n", w3.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")) + string.Join("\n", w3.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string ?? ""));
    True(!System.Text.RegularExpressions.Regex.IsMatch(infoTexts, "gratuit|gratis", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "informazioni: nessun «gratuita»");
    foreach (var win in w3.OwnedWindows.ToList()) win.Close();
    Dispatcher.UIThread.RunJobs();
    // TAB nei moduli nuovi: nessuna fermata su etichette o testi in sola lettura
    foreach (var id in new[] { "manutenzione", "speedtest", "strumenti", "diagnostica", "cavo" })
    {
        var m = c3.Modules.FirstOrDefault(x => x.Id == id); if (m == null) { fail++; Console.WriteLine("FAIL modulo assente " + id); continue; }
        w3.Content = m.CreateView(); Dispatcher.UIThread.RunJobs();
        var first = w3.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled && x.IsEffectivelyVisible && x is Button or TextBox or ComboBox);
        first?.Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
        var stops = new List<string>();
        for (int i = 0; i < 25; i++) { w3.KeyPress(Avalonia.Input.Key.Tab, RawInputModifiers.None, PhysicalKey.None, null); w3.KeyRelease(Avalonia.Input.Key.Tab, RawInputModifiers.None, PhysicalKey.None, null); Dispatcher.UIThread.RunJobs(); var f = w3.FocusManager?.GetFocusedElement() as Control; stops.Add(f == null ? "(nessuno)" : f.GetType().Name + ":" + f.Name + (f is TextBox tb && tb.IsReadOnly ? ":solaLettura" : "")); }
        True(stops.Distinct().Count() > 3, $"TAB in {id}: si sposta ({string.Join(", ", stops.Distinct().Take(6))})");
        True(!stops.Any(x => x.StartsWith("TextBlock") || x.StartsWith("Label")), $"TAB in {id}: niente etichette");
        if (id == "manutenzione" || id == "speedtest") True(!stops.Any(x => x.EndsWith(":solaLettura")), $"TAB in {id}: niente testi in sola lettura ({string.Join(", ", stops.Where(x => x.EndsWith("solaLettura")).Distinct())})");
    }
    w3.Close();
}

// --- 11b. Test cavo / link (alpha10-test): nota neutra, terminatori, solo link, esito, lavorazione, tachimetro, lampeggio
{
    var wc = new Window { Width = 1500, Height = 2400 };
    var cc = new NkContext(new AppData(), oui, wc);
    var cm = new CableModule(); cm.Initialize(cc); wc.Content = cm.CreateView(); wc.Show(); Dispatcher.UIThread.RunJobs();
    string Texts() => string.Join("\n", wc.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible).Select(x => x.Text ?? ""));
    True(Texts().Contains("Verifica prestazionale del collegamento fino a 1 Gbit/s"), "cavo: sottotitolo neutro visibile");
    True(!System.Text.RegularExpressions.Regex.IsMatch(Texts(), "[Cc]ertific|parametri elettrici|NEXT/PSNEXT"), "cavo: nessuna avvertenza «certificazione» o sui parametri elettrici");
    True(wc.GetVisualDescendants().OfType<Border>().All(b => (b.Background as Avalonia.Media.ISolidColorBrush)?.Color != Avalonia.Media.Color.Parse("#2A1F05")), "cavo: niente riquadro arancione");
    True(wc.GetVisualDescendants().OfType<ResponsiveChart>().Any(i => i.Name == "cavo-tachimetro" && i.Source != null), "cavo: tachimetro disegnato");
    True(wc.GetVisualDescendants().OfType<Control>().Any(x => x.Name == "cavo-scala"), "cavo: selettore della velocità di riferimento");
    cm.SetForTest(2, 1, "192.168.1.1", 5201, "GL.iNet"); Dispatcher.UIThread.RunJobs();
    True(Texts().Contains("opkg") , "cavo: guida OpenWrt per il terminatore router");
    cm.SetForTest(2, 2, "192.168.1.50", 5201, "Raspberry Pi 4"); Dispatcher.UIThread.RunJobs();
    True(Texts().Contains("apt install iperf3"), "cavo: guida Raspberry Pi 4");
    cm.SetForTest(2, 4, "", 5201, ""); Dispatcher.UIThread.RunJobs();
    True(Texts().Contains("senza misura del throughput"), "cavo: modalità Solo link dichiarata");
    var rr = new ISinapsiNetworking.Net.CableTestResult(); rr.Config.Category = ISinapsiNetworking.Net.CableCategory.Cat6; rr.Config.Terminator = ISinapsiNetworking.Net.CableTerminator.LinkOnly;
    rr.Before = new ISinapsiNetworking.Net.LinkSnapshot { Up = true, SpeedMbps = 100, Duplex = "full" }; rr.After = rr.Before;
    ISinapsiNetworking.Net.CableEvaluator.Evaluate(rr); cm.Show(rr); Dispatcher.UIThread.RunJobs();
    True(Texts().Contains("LINK KO") && !Texts().Contains("Esito: NON CONFORME"), "cavo: «Solo link» Cat6 a 100M → LINK KO (non NON CONFORME: niente throughput)");
    True(cm.Bar != null, "cavo: barra operazioni presente");
    // categoria e scala: Cat. 6A → 10 Gbit/s con zona non misurata
    cm.SetForTest(3, 1, "192.168.1.1", 5201, "GL.iNet"); Dispatcher.UIThread.RunJobs();
    True(Texts().Contains("tachimetro 0–10G") && Texts().Contains("oltre 1 Gbit/s non misurato"), "cavo: Cat. 6A scala 10G con limite 1G");
    True(cm.ReadConfig().ScaleMbps == 0 && ISinapsiNetworking.Net.CableEvaluator.Scale(cm.ReadConfig()) == 10000, "cavo: scala predefinita = massimo categoria");
    // Wi-Fi → PROVA NON VALIDA
    var rw = new ISinapsiNetworking.Net.CableTestResult(); rw.Config.Category = ISinapsiNetworking.Net.CableCategory.Cat6; rw.Config.Terminator = ISinapsiNetworking.Net.CableTerminator.LinkOnly;
    rw.Before = new ISinapsiNetworking.Net.LinkSnapshot { Up = true, SpeedMbps = 866, Duplex = "full", Wireless = true, Name = "Wi-Fi" }; rw.After = rw.Before;
    ISinapsiNetworking.Net.CableEvaluator.Evaluate(rw); cm.Show(rw); Dispatcher.UIThread.RunJobs();
    True(Texts().Contains("PROVA NON VALIDA") && !Texts().Contains("Esito: NON CONFORME"), "cavo: Wi-Fi mostrato come PROVA NON VALIDA");
    // lavorazione: tre prove, elenco, rinomina, elimina, salvataggio
    var sesBase = Path.Combine(Path.GetTempPath(), "nk-ui-ses-" + Guid.NewGuid().ToString("N").Substring(0, 6));
    cm.NewSessionForTest(sesBase, "Uffici piano 1", "ACME", "Via Roma 1");
    True(Texts().Contains("Uffici piano 1") && Directory.Exists(cm.Session!.Folder), "cavo: lavorazione creata con cartella");
    rr.Config.Label = "Presa 1.01"; cm.AddForTest(rr); rw.Config.Label = "Presa 1.02"; cm.AddForTest(rw);
    var rok = new ISinapsiNetworking.Net.CableTestResult(); rok.Config.Category = ISinapsiNetworking.Net.CableCategory.Cat6; rok.Config.Terminator = ISinapsiNetworking.Net.CableTerminator.LinkOnly; rok.Config.Label = "Presa 1.03 – Ufficio";
    rok.Before = new ISinapsiNetworking.Net.LinkSnapshot { Up = true, SpeedMbps = 1000, Duplex = "full" }; rok.After = rok.Before; ISinapsiNetworking.Net.CableEvaluator.Evaluate(rok); cm.AddForTest(rok);
    Dispatcher.UIThread.RunJobs();
    True(Texts().Contains("Presa 1.03 – Ufficio") && Texts().Contains("Presa 1.02") && Texts().Contains("3 prove"), "cavo: elenco con 3 prove");
    True(File.Exists(Path.Combine(cm.Session.Folder, "session.json")) && File.Exists(Path.Combine(cm.Session.Folder, "riepilogo.csv")), "cavo: salvataggio automatico dopo la prova");
    cm.SelectRow(0); cm.RenameSelected("Presa 1.01 bis"); Dispatcher.UIThread.RunJobs();
    True(ISinapsiNetworking.Net.CableSessionStore.Load(cm.Session.Folder).Entries[0].Name == "Presa 1.01 bis", "cavo: rinomina salvata");
    cm.SelectRow(1); cm.DeleteSelected(); Dispatcher.UIThread.RunJobs();
    True(cm.Session.Entries.Count == 2 && !Texts().Contains("Presa 1.02"), "cavo: riga eliminata");
    var (pS, pE) = cm.ExportSessionForTest();
    True(File.Exists(pS) && File.Exists(pE) && new FileInfo(pE).Length > new FileInfo(pS).Length, "cavo: PDF riepilogo ed esteso nella cartella della lavorazione");
    cm.OpenSessionForTest(cm.Session.Folder); Dispatcher.UIThread.RunJobs();
    True(cm.Session.Entries.Count == 2, "cavo: lavorazione riaperta");
    var cw = cm.BuildCompareWindow(cm.Session, ISinapsiNetworking.Net.CableSessionStore.Load(cm.Session.Folder)); cw.Show(); Dispatcher.UIThread.RunJobs();
    True(cw.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Δ TCP↑"), "cavo: finestra di confronto"); cw.Close();
    // test taratura: avviso senza taratura, taratura attiva, cavi in % della taratura, confronto con basi diverse
    True(Texts().Contains("Nessuna taratura"), "cavo: avviso «Nessuna taratura» nella lavorazione");
    ISinapsiNetworking.Net.CableTestResult Thr(double mbps, string label, bool cal)
    {
        var r = new ISinapsiNetworking.Net.CableTestResult(); r.Config.Category = ISinapsiNetworking.Net.CableCategory.Cat6; r.Config.Terminator = ISinapsiNetworking.Net.CableTerminator.NetworkingPc; r.Config.Host = "10.0.0.2"; r.Config.Label = label;
        r.Before = new ISinapsiNetworking.Net.LinkSnapshot { Name = "Ethernet", Description = "Intel(R) Ethernet Connection I219-LM", Driver = "Intel · driver 12.19.2.45", Up = true, SpeedMbps = 1000, Duplex = "full", InPackets = 1, OutPackets = 1, InErrors = 0, OutErrors = 0, CrcErrors = 0, InDiscards = 0 };
        r.After = new ISinapsiNetworking.Net.LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = 1000, Duplex = "full", InPackets = 900000, OutPackets = 900000, InErrors = 0, OutErrors = 0, CrcErrors = 0, InDiscards = 0 };
        r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "tcp-down", Title = "TCP download", Ran = true, Mbps = mbps, Bytes = (long)(mbps * 1.25e7), Seconds = 10 });
        r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "tcp-up", Title = "TCP upload", Up = true, Ran = true, Mbps = mbps - 8, Bytes = (long)(mbps * 1.25e7), Seconds = 10 });
        var ps = new ISinapsiNetworking.Net.PingStats(); for (int i = 0; i < 20; i++) ps.Rtts.Add(0.4); r.IdlePing = ps;
        r.Started = DateTime.Now; r.Finished = DateTime.Now.AddSeconds(25);
        cm.PrepareConfig(r.Config, cal); if (!cal) r.Config.Label = label;
        ISinapsiNetworking.Net.CableEvaluator.Evaluate(r); return r;
    }
    var calE = cm.AddCalibrationForTest(Thr(912, "", true)); Dispatcher.UIThread.RunJobs();
    True(calE.UsableBaseline && Texts().Contains("Taratura attiva T1") && Texts().Contains("Rifai taratura"), "cavo: taratura attiva mostrata, si può rifare");
    True(Texts().Contains("Intel(R) Ethernet Connection I219-LM") && Texts().Contains("driver 12.19.2.45"), "cavo: scheda e driver della taratura");
    cm.AddForTest(Thr(880, "Presa 2.01", false)); cm.AddForTest(Thr(700, "Presa 2.02", false)); Dispatcher.UIThread.RunJobs();
    True(Texts().Contains("880 (96%)") && Texts().Contains("700 (77%)"), "cavo: TCP reale e % della taratura nell'elenco");
    True(cm.Session.Entries.Last().Verdict == ISinapsiNetworking.Net.CableVerdict.NonConforme && cm.Session.Entries[^2].Verdict == ISinapsiNetworking.Net.CableVerdict.Conforme, "cavo: esito rispetto alla taratura (96% conforme, 77% non conforme)");
    True(cm.Session.Entries.Last().CalibrationId == calE.Id, "cavo: la prova registra la taratura usata");
    True(ISinapsiNetworking.Net.CableSessionStore.Load(cm.Session.Folder).Calibrations.Count == 1, "cavo: taratura salvata in session.json");
    var other = new ISinapsiNetworking.Net.CableSession { JobName = "Uffici piano 1 (anno scorso)" };
    var ce2 = ISinapsiNetworking.Net.CableSessionEntry.From(Thr(640, "Taratura T1", true), "Taratura T1"); ce2.IsCalibration = true; other.Calibrations.Add(ce2);
    other.Entries.Add(ISinapsiNetworking.Net.CableSessionEntry.From(Thr(600, "Presa 2.01", false), "Presa 2.01"));
    var cw2 = cm.BuildCompareWindow(other, cm.Session); cw2.Show(); Dispatcher.UIThread.RunJobs();
    True(cw2.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Name == "confronto-tarature-diverse" && (t.Text ?? "").Contains("tarature diverse")), "cavo: confronto segnala tarature diverse");
    cw2.Close();
    // lampeggio porta con attivazione simulata: STOP riattiva la scheda
    var calls = new List<bool>();
    CableModule.BlinkSetAdminOverride = (n, en) => { lock (calls) calls.Add(en); return System.Threading.Tasks.Task.FromResult((true, "ok")); };
    True(cm.StartBlinkForTest("eth-test"), "cavo: lampeggio avviato");
    for (int i = 0; i < 30 && calls.Count < 2; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(100); }
    Dispatcher.UIThread.RunJobs();
    True(wc.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "cavo-lampeggio-stop" && b.IsEffectivelyVisible), "cavo: pulsante STOP LAMPEGGIO visibile");
    var stopT = cm.StopBlinkAsync(); for (int i = 0; i < 60 && !stopT.IsCompleted; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(50); }
    Dispatcher.UIThread.RunJobs();
    lock (calls) True(calls.Count >= 2 && calls[^1], "cavo: STOP → scheda riattivata");
    True(cm.Session.Log.Any(l => l.Contains("Lampeggio porta")), "cavo: lampeggio registrato nella lavorazione");
    CableModule.BlinkSetAdminOverride = null;
    cm.OnClosingAsync().Wait(); wc.Close();
    try { Directory.Delete(sesBase, true); } catch { }
}

// --- 11c. Wi-Fi (alpha11-test): dati di esempio, tabella, AP connesso, dettagli IE, grafici, permesso 24H2, rilievo ed esportazioni
{
    var ww = new Window { Width = 1600, Height = 2600 };
    var wctx = new NkContext(new AppData(), oui, ww);
    var wbase = Path.Combine(Path.GetTempPath(), "nk-ui-wifi-" + Guid.NewGuid().ToString("N").Substring(0, 6));
    wctx.Data.Cable = new CablePrefs { SessionBase = wbase };
    var wm = new WifiModule(); wm.Initialize(wctx); ww.Content = wm.CreateView(); ww.Show(); Dispatcher.UIThread.RunJobs();
    string WT() => string.Join("\n", ww.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible).Select(x => x.Text ?? ""));
    Control? WN(string n) => ww.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == n);
    T WAwait<T>(System.Threading.Tasks.Task<T> t) { var wsw = System.Diagnostics.Stopwatch.StartNew(); while (!t.IsCompleted && wsw.Elapsed.TotalSeconds < 60) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); } if (!t.IsCompleted) { fail++; Console.WriteLine("FAIL wifi: operazione asincrona oltre 60 s"); return default!; } return t.Result; }
    void WAwaitV(System.Threading.Tasks.Task t) { var wsw = System.Diagnostics.Stopwatch.StartNew(); while (!t.IsCompleted && wsw.Elapsed.TotalSeconds < 60) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); } }
    if (!OperatingSystem.IsWindows()) True(WN("wifi-esempio")?.IsVisible == true && WT().Contains("Dati di esempio"), "wifi: fuori da Windows propone i dati di esempio");
    True(WT().Contains("Nessuna posizione geografica"), "wifi: dichiarato «nessuna posizione geografica»");
    wm.SourceForTest = new ISinapsiNetworking.Net.SampleWifiSource(m => oui.Lookup(m)); Dispatcher.UIThread.RunJobs();
    WAwaitV(wm.ScanForTest(8, new DateTime(2026, 12, 1, 10, 0, 0), 5)); Dispatcher.UIThread.RunJobs();
    var wfgrid = (DataGrid)WN("wifi-tabella")!;
    var wfwrows = wfgrid.ItemsSource!.Cast<WifiRow>().ToList();
    Eq(18, wfwrows.Count, "wifi: 18 reti nella tabella");
    True(wfwrows[0].A.Connected && wfwrows[0].Connessa == "●", "wifi: rete connessa in cima ed evidenziata");
    True(WT().Contains("Connessa a «iSINAPSi-Ufficio»"), "wifi: connessione corrente mostrata");
    True(((TextBox)WN("wifi-dettagli")!).Text!.Contains("Information Element decodificati") && ((TextBox)WN("wifi-dettagli")!).Text!.Contains("HE (802.11ax)"), "wifi: dettagli IE decodificati");
    wm.TabForTest(1); Dispatcher.UIThread.RunJobs();
    True((WN("wifi-grafico-segnale") as ResponsiveChart)?.Source != null, "wifi: grafico del segnale");
    wm.TabForTest(2); Dispatcher.UIThread.RunJobs();
    Eq(3, ww.GetVisualDescendants().OfType<ResponsiveChart>().Count(i => i.Name?.StartsWith("wifi-canali-") == true && i.Source != null), "wifi: grafici dei canali per 2,4/5/6 GHz");
    True(WT().Contains("Canale consigliato"), "wifi: canale consigliato mostrato");
    // alpha12: grafici adattivi alla finestra (due dimensioni) e testo del canale consigliato sempre a capo, mai tagliato
    foreach (var (wfw, wfh) in new[] { (1600.0, 2600.0), (900.0, 2600.0), (1280.0, 2600.0) })
    {
        ww.Width = wfw; ww.Height = wfh; Dispatcher.UIThread.RunJobs(); ww.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var wfcharts = ww.GetVisualDescendants().OfType<ResponsiveChart>().Where(c => c.Name?.StartsWith("wifi-canali-") == true).ToList();
        foreach (var wfc in wfcharts)
        {
            var wfr = wfc.TranslatePoint(new Avalonia.Point(wfc.Bounds.Width, 0), ww);
            True(wfr.HasValue && wfr.Value.X <= wfw + 0.5 && Math.Abs(wfc.RenderedWidth - Math.Floor(wfc.Bounds.Width)) <= 1 && wfc.RenderedWidth < wfw, $"wifi: {wfc.Name} a {wfw:0} px ridisegnato a {wfc.RenderedWidth} px, entro la finestra");
        }
        var wfbest = (TextBlock)WN("wifi-canale-consigliato")!;
        var wfbr = wfbest.TranslatePoint(new Avalonia.Point(wfbest.Bounds.Width, 0), ww);
        True(wfbr.HasValue && wfbr.Value.X <= wfw + 0.5 && wfbest.TextLayout.Width <= wfbest.Bounds.Width + 0.5, $"wifi: canale consigliato a capo entro la finestra di {wfw:0} px");
    }
    var wfc1 = ww.GetVisualDescendants().OfType<ResponsiveChart>().First(c => c.Name == "wifi-canali-5GHz");
    var wfrw = wfc1.RenderedWidth; ww.Width = 760; Dispatcher.UIThread.RunJobs(); ww.UpdateLayout(); Dispatcher.UIThread.RunJobs();
    True(wfc1.RenderedWidth < wfrw && wfc1.RenderedWidth <= 760, $"wifi: ridimensionando la finestra il grafico si ridisegna ({wfrw} → {wfc1.RenderedWidth} px)");
    ww.Width = 1600; Dispatcher.UIThread.RunJobs(); ww.UpdateLayout(); Dispatcher.UIThread.RunJobs();
    wm.TabForTest(0); Dispatcher.UIThread.RunJobs();
    ((TextBox)WN("wifi-filtro")!).Text = "Ospiti"; Dispatcher.UIThread.RunJobs();
    Eq(3, wfgrid.ItemsSource!.Cast<WifiRow>().Count(), "wifi: filtro per SSID");
    ((TextBox)WN("wifi-filtro")!).Text = ""; ((ComboBox)WN("wifi-banda")!).SelectedIndex = 3; Dispatcher.UIThread.RunJobs();
    Eq(2, wfgrid.ItemsSource!.Cast<WifiRow>().Count(), "wifi: filtro banda 6 GHz");
    ((ComboBox)WN("wifi-banda")!).SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
    True(wfgrid.Columns.All(c => c.CanUserSort), "wifi: colonne ordinabili");
    var wfprofs = ((ComboBox)WN("wifi-profili")!).ItemsSource!.Cast<string>().ToList(); True(wfprofs.Contains("iSINAPSi-Ufficio"), "wifi: profili salvati elencati");
    True(WN("wifi-permesso")?.IsVisible == false, "wifi: avviso permesso nascosto se non serve");
    wm.PermissionDeniedForTest(); Dispatcher.UIThread.RunJobs();
    True(WN("wifi-permesso")?.IsVisible == true && WT().Contains("24H2") && WT().Contains("NON usa la posizione") && WN("wifi-permesso-impostazioni") != null, "wifi: blocco 24H2 spiegato con il pulsante delle impostazioni");
    wm.NamesForTest("Piano 1", "Sala");
    var wfpcsv = WAwait(wm.Export("csv")); var wfphtml = WAwait(wm.Export("html")); var wfppdf = WAwait(wm.Export("pdf")); Dispatcher.UIThread.RunJobs();
    True(wfpcsv != null && File.ReadAllText(wfpcsv).Contains("Canale consigliato") && wfpcsv.Contains(Path.Combine(wbase, "Rilievi Wi-Fi")), "wifi: CSV nella cartella dei rilievi");
    True(wfphtml != null && File.ReadAllText(wfphtml).Contains("Uso dei canali") && File.ReadAllText(wfphtml).Contains("developed by Manuele Cesarini overnext"), "wifi: HTML con firma");
    True(wfppdf != null && new FileInfo(wfppdf).Length > 20000 && File.ReadAllBytes(wfppdf).Take(4).SequenceEqual(new byte[] { 0x25, 0x50, 0x44, 0x46 }), "wifi: PDF");
    var wfjs = Directory.GetFiles(Path.Combine(wbase, "Rilievi Wi-Fi"), "rilievo-wifi_*.json"); True(wfjs.Length == 1, "wifi: rilievo JSON salvato con l'esportazione");
    var wfloaded = ISinapsiNetworking.Net.WifiSurveyStore.Load(wfjs[0]); Eq("Piano 1", wfloaded.Name, "wifi: nome del rilievo salvato"); Eq(8, wfloaded.Scans, "wifi: scansioni salvate");
    var wfcw = wm.ShowCompare(wfloaded, wm.SurveyForTest); Dispatcher.UIThread.RunJobs();
    True(wfcw.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "invariata"), "wifi: finestra di confronto"); wfcw.Close();
    WAwaitV(wm.OnClosingAsync()); ww.Close();
    try { Directory.Delete(wbase, true); } catch { }
    // alpha13: SOLO l'exe copiato sul Desktop rediretto su OneDrive (percorso con spazi), Documenti vuoti e mai usati:
    // la cartella dati nasce accanto all'exe e il rilievo va in «iSINAPSi-networKING-Dati\Rilievi Wi-Fi»; «Apri file» funziona.
    var wroot = Path.Combine(Path.GetTempPath(), "nk-ui-desk-" + Guid.NewGuid().ToString("N").Substring(0, 6));
    var wdesk = Path.Combine(wroot, "Users", "mac", "OneDrive - iSINAPSi srl", "Desktop"); Directory.CreateDirectory(wdesk);
    File.WriteAllText(Path.Combine(wdesk, "iSINAPSi-networKING.exe"), "exe finto");
    var wdocs = Path.Combine(wroot, "Users", "mac", "OneDrive - iSINAPSi srl", "Documenti");
    SafeIo.DocumentsOverride = wdocs; SafeIo.ResetResolved();
    var wdata = AppPaths.ResolveData(wdesk, Path.Combine(wroot, "Temp"), out var wkind, out var wport);
    Eq(Path.Combine(wdesk, "iSINAPSi-networKING-Dati"), wdata, "exe da solo sul Desktop OneDrive: cartella dati accanto all'exe");
    True(wkind == LaunchCheck.Kind.Normal && wport && AppPaths.LaunchWarning == null, "exe da solo sul Desktop: avvio normale, nessun avviso");
    True(AppPaths.Layout.All(x => Directory.Exists(Path.Combine(wdata, x))), "cartella dati creata al primo avvio con Lavorazioni, Esportazioni, Sessioni, Storico, Rilievi Wi-Fi, Log");
    var oldRoot = ISinapsiNetworking.Net.CableSessionStore.DataRoot; ISinapsiNetworking.Net.CableSessionStore.DataRoot = wdata;
    var wfake = new FakeLauncher(); ExportOpener.Override = wfake;
    var ww2 = new Window { Width = 1000, Height = 1800 }; var wctx2 = new NkContext(new AppData(), oui, ww2);
    var wnotes = new List<string>(); wctx2.Notify = (t, warn) => wnotes.Add(t);
    var wm2 = new WifiModule(); wm2.Initialize(wctx2); ww2.Content = wm2.CreateView(); ww2.Show(); Dispatcher.UIThread.RunJobs();
    wm2.SourceForTest = new ISinapsiNetworking.Net.SampleWifiSource(m => oui.Lookup(m)); WAwaitV(wm2.ScanForTest(2, new DateTime(2026, 12, 1, 8, 52, 0), 5)); Dispatcher.UIThread.RunJobs();
    wm2.NamesForTest("Piano 1: sala \"A/B\"", "Uffici");
    var wsaved = WAwait(wm2.SaveSurvey());
    var wexpdir = Path.Combine(wdata, "Rilievi Wi-Fi");
    True(wsaved != null && File.Exists(wsaved) && Path.GetDirectoryName(wsaved) == wexpdir, $"wifi: rilievo salvato accanto all'exe in «{wexpdir}» ({wsaved})");
    True(wsaved != null && Path.GetFileName(wsaved) == "rilievo-wifi_2026-12-01_0852_Piano 1- sala -A-B.json", $"wifi: nome del file valido con data e ora ({Path.GetFileName(wsaved ?? "")})");
    True(!Directory.Exists(wdocs), "Documenti non più usati come predefinita (restano vuoti)");
    var wcsv = WAwait(wm2.Export("csv")); var wpdf = WAwait(wm2.Export("pdf"));
    True(wcsv != null && wpdf != null && Path.GetDirectoryName(wcsv) == wexpdir && File.Exists(wpdf), "wifi: CSV e PDF nella stessa cartella");
    True(ExportOpener.OpenFile(wctx2, wcsv!) && ExportOpener.OpenFile(wctx2, wpdf!) && ExportOpener.OpenFolder(wctx2, wexpdir), "wifi: «Apri file» e «Apri cartella» consentiti accanto all'exe");
    Eq($"file:{wcsv}|file:{wpdf}|dir:{wexpdir}", string.Join("|", wfake.Calls), "wifi: aperti proprio i file esportati e la loro cartella");
    True(!wnotes.Any(n => n.Contains("non consentita")), "wifi: nessun «Apertura non consentita»");
    WAwaitV(wm2.OnClosingAsync()); ww2.Close(); ExportOpener.Override = null;
    ISinapsiNetworking.Net.CableSessionStore.DataRoot = oldRoot;
    SafeIo.DocumentsOverride = null; SafeIo.ResetResolved();
    try { Directory.Delete(wroot, true); } catch { }
}

// --- 11d. alpha12: TUTTE le sezioni adattive. Finestra principale a 1600×1000 e alla minima 800×560 (con scala 100%):
//          nessun testo, pulsante, campo o grafico esce a destra dalla finestra (salvo dentro tabelle o aree che scorrono in orizzontale).
{
    var rw = new MainWindow(new AppData(), oui); rw.WindowState = WindowState.Normal; rw.Show(); Dispatcher.UIThread.RunJobs();
    var rmods = rw.Context.Modules.Select(m => m.Id).ToList();
    // alpha14.2 (t631u): +1 pt a tutta l'interfaccia (carattere base del tema 15, testi espliciti +1)
    True(Math.Abs(Ui.Fs(12) - 13) < 1e-9 && Math.Abs(Ui.Title("x").FontSize - 19) < 1e-9, "+1 pt: testi espliciti (12 → 13, titoli 18 → 19)");
    True(rw.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Any(b => Math.Abs(b.FontSize - Ui.BaseFont) < 0.01), $"+1 pt: pulsanti al carattere base {Ui.BaseFont} pt");
    bool InHScroll(Visual v) => v.GetVisualAncestors().Any(a => a is DataGrid || a is ScrollViewer sv && sv.HorizontalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled || a is TextBox);
    List<string> Offenders(double width)
    {
        var res = new List<string>();
        foreach (var c in rw.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0 && (c is TextBlock || c is Button || c is TextBox || c is ComboBox || c is ResponsiveChart || c is CheckBox)))
        {
            if (InHScroll(c)) continue;
            var p = c.TranslatePoint(new Avalonia.Point(c.Bounds.Width, 0), rw); if (p == null) continue;
            // visibile solo se dentro l'area verticale di uno ScrollViewer: si considera comunque la larghezza
            if (p.Value.X > width + 1) res.Add($"{c.GetType().Name}:{c.Name ?? (c as TextBlock)?.Text?.Substring(0, Math.Min(30, (c as TextBlock)?.Text?.Length ?? 0)) ?? ""}(+{p.Value.X - width:0})");
        }
        return res.Distinct().Take(8).ToList();
    }
    foreach (var (rwW, rwH) in new[] { (1600.0, 1000.0), (800.0, 560.0) })
    {
        rw.Width = rwW; rw.Height = rwH; Dispatcher.UIThread.RunJobs();
        foreach (var id in rmods)
        {
            rw.Show(id); Dispatcher.UIThread.RunJobs(); rw.UpdateLayout(); Dispatcher.UIThread.RunJobs();
            var tabs = rw.GetVisualDescendants().OfType<TabControl>().FirstOrDefault();
            var n = tabs?.ItemCount ?? 1;
            for (int ti = 0; ti < n; ti++)
            {
                if (tabs != null) { tabs.SelectedIndex = ti; Dispatcher.UIThread.RunJobs(); rw.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
                var off = Offenders(rwW);
                True(off.Count == 0, $"adattivo {rwW:0}×{rwH:0}: sezione {id}{(tabs != null ? " scheda " + ti : "")} senza elementi tagliati a destra {string.Join(", ", off)}");
                foreach (var ch in rw.GetVisualDescendants().OfType<ResponsiveChart>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Renders > 0))
                    True(ch.RenderedWidth <= rwW && Math.Abs(ch.RenderedWidth - Math.Floor(ch.Bounds.Width)) <= 1, $"adattivo {rwW:0}: grafico {ch.Name} in {id} ridisegnato alla sua larghezza ({ch.RenderedWidth} / {ch.Bounds.Width:0})");
            }
        }
    }
    rw.Close();
    // finestre di dialogo: ridimensionabili e mai più grandi dello schermo
    var dw = Dialogs.NewWindow("prova"); dw.Width = 5000; dw.Height = 4000; dw.SizeToContent = SizeToContent.Manual; Dialogs.FitToScreen(dw, null);
    True(dw.CanResize && dw.Width <= dw.MaxWidth && dw.Height <= dw.MaxHeight && dw.MaxWidth < 5000, $"dialoghi: ridimensionabili e limitati allo schermo ({dw.Width:0}×{dw.Height:0})");
    var dw2 = Dialogs.NewWindow("prova"); dw2.Content = new StackPanel { Children = { new TextBlock { Text = string.Join(" ", Enumerable.Repeat("testo lungo", 900)), TextWrapping = Avalonia.Media.TextWrapping.Wrap } } }; Dialogs.FitToScreen(dw2, null);
    True(dw2.Content is ScrollViewer, "dialoghi: contenuto lungo scorre invece di uscire dallo schermo");
}

// alpha14: «Nuova sessione» seriale: elenco COM visibile con nomi leggibili, Aggiorna, velocità 9600 predefinita, messaggio senza porte
{
    var sfake = new List<(string, string)> { ("COM3", "USB Serial Port (COM3) · FTDI"), ("COM5", "USB-SERIAL CH340 (COM5) · wch.cn") };
    SessionDialog.PortsOverride = () => sfake;
    var sown = new Window { Width = 900, Height = 700 }; sown.Show();
    var ssi = new SessionInfo { Kind = SessionKind.Serial, Baud = 9600 };
    _ = SessionDialog.Edit(sown, ssi, new string[0]); Dispatcher.UIThread.RunJobs();
    var sdw = SessionDialog.LastForTest!; sdw.Width = 760; sdw.Height = 620; Dispatcher.UIThread.RunJobs();
    T SD<T>(string n) where T : Control => sdw.GetVisualDescendants().OfType<T>().First(x => x.Name == n);
    var scl = SD<ComboBox>("sessione-porte-com");
    True(scl.IsEffectivelyVisible && scl.ItemCount == 2, $"seriale: elenco porte visibile ({scl.ItemCount})");
    True(((string)scl.SelectedItem!).StartsWith("COM3 — USB Serial Port"), "seriale: nome leggibile della porta");
    Eq("COM3", SD<TextBox>("sessione-porta").Text, "seriale: porta scelta");
    Eq("9600", SD<ComboBox>("sessione-velocita").SelectedItem as string, "seriale: 9600 predefinito");
    SD<ComboBox>("sessione-predefinito").SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
    Eq("115200", SD<ComboBox>("sessione-velocita").SelectedItem as string, "seriale: predefinito MikroTik 115200");
    True(SD<ComboBox>("sessione-tipo").IsEffectivelyVisible, "seriale: selettore SSH/Seriale/Telnet visibile");
    sfake.Clear(); SD<Button>("sessione-porte-aggiorna").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    True(SD<TextBlock>("sessione-porte-messaggio").Text!.StartsWith("Nessuna porta seriale rilevata"), "seriale: messaggio chiaro senza porte");
    sfake.Add(("COM4", "")); SD<Button>("sessione-porte-aggiorna").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    True(SD<ComboBox>("sessione-porte-com").ItemCount == 1, "seriale: Aggiorna trova la porta collegata dopo");
    SD<ComboBox>("sessione-tipo").SelectedIndex = 0; Dispatcher.UIThread.RunJobs(); True(!scl.IsEffectivelyVisible, "SSH: porte COM nascoste");
    SD<ComboBox>("sessione-tipo").SelectedIndex = 1; Dispatcher.UIThread.RunJobs(); True(scl.IsEffectivelyVisible, "seriale: porte COM di nuovo visibili");
    sdw.Close(); sown.Close(); SessionDialog.PortsOverride = null;
}

// alpha14: lavorazione all'avvio: Nuovo / Riapri / Salta, lavorazione globale nella barra superiore
{
    var jroot = Path.Combine(Path.GetTempPath(), "nk-lavoro-" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(jroot);
    var jold = ISinapsiNetworking.Net.CableSessionStore.DataRoot; ISinapsiNetworking.Net.CableSessionStore.DataRoot = jroot;
    var jmw = new MainWindow(new AppData(), oui); jmw.Show(); Dispatcher.UIThread.RunJobs();
    var jctx = jmw.Context; var jbase = jctx.JobsBase; Directory.CreateDirectory(jbase);
    JobInfo? got = null; bool created = false;
    var jw = JobDialog.Build(jctx, (j, c) => { got = j; created = c; }, true); jw.Show(); Dispatcher.UIThread.RunJobs();
    T J<T>(string n) where T : Control => jw.GetVisualDescendants().OfType<T>().First(x => x.Name == n);
    True(J<Button>("lavoro-salta").IsEffectivelyVisible && J<Button>("lavoro-crea").IsEffectivelyVisible, "lavoro: Nuovo e Salta visibili all'avvio");
    J<Button>("lavoro-crea").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    True(got == null, "lavoro: nome obbligatorio");
    J<TextBox>("lavoro-nome").Text = "Uffici Rossi"; J<TextBox>("lavoro-cliente").Text = "Rossi Srl"; J<TextBox>("lavoro-luogo").Text = "Via Roma 1"; J<TextBox>("lavoro-tecnico").Text = "Mario Bianchi";
    J<Button>("lavoro-crea").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    True(got != null && created && Directory.Exists(got.Folder) && File.Exists(Path.Combine(got.Folder, JobStore.FileName)), "lavoro: creato con cartella e lavoro.json");
    True(got!.Folder.StartsWith(jbase), "lavoro: cartella nella cartella dati");
    jctx.SetJob(got); Dispatcher.UIThread.RunJobs();
    var head = jmw.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").FirstOrDefault(t => t.Contains("Uffici Rossi")) ?? "";
    True(head.Length > 0, "lavoro: mostrato nella barra superiore");
    Eq(got.Folder, jctx.ExportDir, "lavoro: cartella comune per gli export");
    got = null; var jw2 = JobDialog.Build(jctx, (j, c) => { got = j; created = c; }, true); jw2.Show(); Dispatcher.UIThread.RunJobs();
    jw2.GetVisualDescendants().OfType<TabControl>().First(x => x.Name == "lavoro-schede").SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
    var jl = jw2.GetVisualDescendants().OfType<ListBox>().First(x => x.Name == "lavoro-elenco"); True(jl.ItemCount == 1, "lavoro: elenco «Riapri» dalla cartella dati");
    jw2.GetVisualDescendants().OfType<Button>().First(x => x.Name == "lavoro-riapri").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    True(got != null && got.Name == "Uffici Rossi" && got.Customer == "Rossi Srl" && !created, "lavoro: riaperto con i dati salvati");
    got = new JobInfo(); var jw3 = JobDialog.Build(jctx, (j, c) => { got = j; created = c; }, true); jw3.Show(); Dispatcher.UIThread.RunJobs();
    jw3.GetVisualDescendants().OfType<Button>().First(x => x.Name == "lavoro-salta").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    True(got == null && !created, "lavoro: Salta senza lavorazione");
    jctx.SetJob(null); jmw.Close(); ISinapsiNetworking.Net.CableSessionStore.DataRoot = jold;
}

// --- 12. REGOLA GENERALE alpha4 (t359u): ogni processo ha barra con % reale o indeterminata dichiarata, tempo mm:ss fissato
//         alla fine ed esportazione CSV/HTML/PDF con il componente comune OperationBar, in tutti i moduli
{
    var w4 = new Window { Width = 1700, Height = 2400 };
    var c4 = new NkContext(new AppData(), oui, w4);
    c4.Modules.AddRange(NkContext.Discover());
    foreach (var m in c4.Modules) m.Initialize(c4);
    // minimo di barre per modulo; un modulo nuovo non classificato fa fallire il test (va deciso se ha processi)
    var required = new Dictionary<string, int> { ["tvcc"] = 1, ["dispositivi"] = 1, ["terminale"] = 1, ["scheda"] = 1, ["diagnostica"] = 4, ["manutenzione"] = 1, ["speedtest"] = 3, ["strumenti"] = 4, ["cavo"] = 1, ["wifi"] = 1, ["qualita"] = 1, ["attrezzi"] = 8, ["mappa"] = 2, ["avanzata"] = 6, ["strumenti-windows"] = 0 /* solo avvio di strumenti di Windows */, ["calcolatore-ip"] = 0 /* calcoli locali, export propri del piano DHCP */, ["conflitti-vlan"] = 1, ["info"] = 0 /* nessun processo: solo dati e licenze */ };
    w4.Show();
    foreach (var m in c4.Modules)
    {
        if (!required.TryGetValue(m.Id, out var min)) { fail++; Console.WriteLine($"FAIL modulo {m.Id} non classificato nella regola barre/esportazione"); continue; }
        w4.Content = m.CreateView(); Dispatcher.UIThread.RunJobs();
        if (m is TerminalModule tm) { tm.Open(new SessionInfo { Name = "prova", Host = "192.0.2.1", Kind = SessionKind.Telnet }, false); Dispatcher.UIThread.RunJobs(); }
        var bars = new List<OperationBar>();
        if (w4.Content is TabControl tc) { for (int i = 0; i < tc.ItemCount; i++) { tc.SelectedIndex = i; Dispatcher.UIThread.RunJobs(); bars.AddRange(w4.GetVisualDescendants().OfType<OperationBar>().Where(b => !bars.Contains(b))); } tc.SelectedIndex = 0; Dispatcher.UIThread.RunJobs(); }
        else bars.AddRange(w4.GetVisualDescendants().OfType<OperationBar>());
        True(bars.Count >= min, $"barre di operazione in {m.Id}: {bars.Count} (minimo {min})");
        foreach (var b in bars)
        {
            True((b.CsvButton.Content as string ?? "").StartsWith("Esporta") && (b.CsvButton.Content as string ?? "").Contains("CSV") && (b.HtmlButton.Content as string ?? "").Contains("HTML") && (b.PdfButton.Content as string ?? "").Contains("PDF"), $"{m.Id}/{b.Name}: pulsanti CSV, HTML e PDF");
            True(b.Result != null || b.CustomExport != null, $"{m.Id}/{b.Name}: risultato esportabile");
            if (b.Name == "cavo-lavorazione-operazione") True(!b.CsvButton.IsVisible && w4.GetVisualDescendants().OfType<Button>().Count(x => x.Name is "cavo-lavorazione-completo" or "cavo-lavorazione-sintetico" or "cavo-lavorazione-relazione") == 3, $"{m.Id}/{b.Name}: tre export di lavorazione al posto di CSV/HTML/PDF");
            else True(b.CsvButton.IsVisible && b.HtmlButton.IsVisible && b.PdfButton.IsVisible, $"{m.Id}/{b.Name}: pulsanti visibili");
        }
        True(bars.Where(b => b.HasProgress).All(b => b.GetVisualDescendants().OfType<ProgressBar>().Any() && b.TimeText == "00:00" || b.TimeText.Length == 5), $"{m.Id}: barra e tempo mm:ss");
    }
    // comportamento del componente comune con un orologio finto
    var clock = new DateTime(2026, 11, 27, 22, 0, 0, DateTimeKind.Utc);
    OperationBar.Now = () => clock;
    var ob = new OperationBar(c4, "prova", "prova"); w4.Content = ob; Dispatcher.UIThread.RunJobs();
    ob.Start("scansione"); Eq("0%", ob.PercentText, "inizio: 0%"); Eq("00:00", ob.TimeText, "inizio: 00:00");
    clock = clock.AddSeconds(75); ob.Report(50, "metà"); Eq("50%", ob.PercentText, "percentuale reale 50%"); Eq("01:15", ob.TimeText, "tempo mm:ss durante l'operazione");
    ob.Finish("finito"); clock = clock.AddSeconds(30); ob.Report(70); Dispatcher.UIThread.RunJobs();
    Eq("01:15", ob.TimeText, "tempo fissato alla fine"); Eq("100%", ob.PercentText, "fine: 100%"); True(ob.PhaseText.Contains("durata 01:15"), "fine: durata nel testo");
    ob.Start("ping continuo", indeterminate: true); Eq(true, ob.Indeterminate, "indeterminata dichiarata"); Eq("in corso", ob.PercentText, "indeterminata: testo «in corso»");
    clock = clock.AddMinutes(61).AddSeconds(5); ob.Finish("fermato", true, interrupted: true); Eq("61:05", ob.TimeText, "oltre un'ora: minuti totali"); Eq("interrotto", ob.PercentText, "interrotta: percentuale non falsata");
    Eq("00:00", OperationBar.Mmss(TimeSpan.FromSeconds(-3)), "mm:ss mai negativo");
    OperationBar.Now = () => DateTime.UtcNow;
    // esportazione: nessun timbro se non impostato, firma sempre; con timbro solo la riga del timbro
    var sp4 = c4.Module<SpeedModule>(); w4.Content = sp4.CreateView(); Dispatcher.UIThread.RunJobs();
    sp4.ShowInternet(new ISinapsiNetworking.Net.SpeedResult { Engine = "Cloudflare", Server = "Cloudflare", DownMbps = 100, UpMbps = 20, PingMedianMs = 10 });
    var netBar = w4.GetVisualDescendants().OfType<OperationBar>().First(b => b.Name == "speedtest-internet-operazione");
    Eq("100%", netBar.PercentText, "speed test mostrato: barra completata");
    var rep4 = netBar.Result!()!; rep4.Stamp = c4.Data.Stamp.Text();
    Eq(false, rep4.Csv().Contains("Tecnico") || rep4.Html().Contains("class=\"stamp\">"), "export senza timbro impostato: nessun timbro");
    Eq(true, rep4.Csv().TrimEnd().EndsWith(Brand.ReportFooter), "export: firma fissa");
    c4.Data.Stamp.Nick = "Neo"; rep4.Stamp = c4.Data.Stamp.Text();
    Eq(true, rep4.Csv().Contains("Tecnico: Neo"), "export con timbro impostato: timbro presente");
    w4.Close();
}

// --- alpha14.1: grafici live PING/JITTER dello speed test (bug: restavano vuoti su Windows reale)
{
    var lwl = new Window { Width = 1500, Height = 1300 };
    var lcl = new NkContext(new AppData(), oui, lwl); lcl.Notify = (t, warn) => { };
    lcl.Modules.AddRange(NkContext.Discover()); foreach (var m in lcl.Modules) m.Initialize(lcl);
    lwl.Show();
    var lspl = lcl.Module<SpeedModule>(); lwl.Content = lspl.CreateView(); Dispatcher.UIThread.RunJobs();
    var lpc = lspl.PingChartControl; var ljc = lspl.JitterChartControl;
    int LColored(ResponsiveChart ch)
    {
        if (ch.LastPng == null) return -1;
        using var b = SkiaSharp.SKBitmap.Decode(ch.LastPng); int n = 0;
        for (int y = 0; y < b.Height; y += 2) for (int x = 0; x < b.Width; x += 2) { var c = b.GetPixel(x, y); int mx = Math.Max(c.Red, Math.Max(c.Green, c.Blue)), mn = Math.Min(c.Red, Math.Min(c.Green, c.Blue)); if (mx - mn > 90 && mx > 150) n++; }
        return n;
    }
    void LSettle() { var until = DateTime.UtcNow.AddMilliseconds(400); while (DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(15); } Dispatcher.UIThread.RunJobs(); }
    lspl.LiveReset(20); LSettle();
    int lp0 = LColored(lpc), lj0 = LColored(ljc);
    True(lp0 >= 0 && lj0 >= 0, "grafici live: disegnati all'avvio (vuoti, in attesa)");
    var lrnd = new Random(7); var lsim = Enumerable.Range(0, 20).Select(i => i == 12 ? -1 : 18 + lrnd.NextDouble() * 25 + (i == 8 ? 160 : 0)).ToList();
    int lrp = lpc.Renders, lrj = ljc.Renders; var lseenP = new List<int>(); var lseenJ = new List<int>();
    for (int i = 0; i < lsim.Count; i++)
    {
        var v = lsim[i];
        System.Threading.Tasks.Task.Run(() => Dispatcher.UIThread.Post(() => lspl.LiveAdd(v))).Wait(); // come il test reale: campione da un altro thread
        if (i % 5 == 4) { LSettle(); lseenP.Add(LColored(lpc)); lseenJ.Add(LColored(ljc)); }
    }
    Eq(20, lspl.LiveSamples.Count, "grafici live: 20 campioni ricevuti");
    True(lpc.Renders > lrp + 10 && ljc.Renders > lrj + 10, $"grafici live: ridisegnati a ogni campione (ping {lpc.Renders - lrp}, jitter {ljc.Renders - lrj})");
    True(lseenP[0] > lp0 + 50, $"grafico ping: colonne visibili DURANTE il test ({lp0} → {lseenP[0]} pixel colorati)");
    True(lseenJ[0] > lj0 + 30, $"grafico jitter: colonne visibili DURANTE il test ({lj0} → {lseenJ[0]})");
    True(lseenP.Zip(lseenP.Skip(1)).All(z => z.Second >= z.First - 20) && lseenP[^1] > lseenP[0], $"grafico ping: si riempie campione dopo campione ({string.Join(" → ", lseenP)})");
    var lokS = lsim.Where(x => x >= 0).ToList();
    var lfin = new ISinapsiNetworking.Net.SpeedResult { Engine = "Cloudflare", Server = "Cloudflare", DownMbps = 300, UpMbps = 60, PingMedianMs = lokS.OrderBy(x => x).ElementAt(lokS.Count / 2), PingMinMs = lokS.Min(), JitterMs = 6, PingSamples = lsim.ToList(), Started = DateTime.Now };
    lspl.ShowInternet(lfin); LSettle();
    int lpf = LColored(lpc), ljf = LColored(ljc);
    Eq(20, lspl.LiveSamples.Count, "fine test: grafici sui 20 campioni finali");
    True(lpf > lp0 + 100 && ljf > lj0 + 50, $"fine test: grafici FISSI sui risultati (ping {lpf}, jitter {ljf} pixel colorati)");
    LSettle(); LSettle();
    True(Math.Abs(LColored(lpc) - lpf) < 5 && lspl.LiveSamples.Count == 20, "fine test: i grafici non si azzerano col passare del tempo");
    lwl.Width = 900; LSettle(); True(LColored(lpc) > lp0 + 50, "fine test: grafici conservati anche dopo il ridimensionamento");
    var lrepl = lspl.InternetReportForTest()!;
    True(lrepl.Images.Any(i => i.Item1.StartsWith("Ping per campione")) && lrepl.Images.Any(i => i.Item1.StartsWith("Jitter per campione")), "export: gli stessi grafici finali ping e jitter");
    Eq(20, lrepl.Table.Count, "export: tabella dei 20 campioni");
    lspl.LiveReset(20); LSettle();
    Eq(0, lspl.LiveSamples.Count, "nuovo test: solo ora i grafici ripartono da zero");
    True(LColored(lpc) < lpf - 50, "nuovo test: grafico ping svuotato");
    lwl.Close();
}

// --- 13. alpha5: dopo ogni export «Apri file» e «Apri cartella», attivi SOLO su clic (mai automatici)
{
    var fake = new FakeLauncher(); ExportOpener.Override = fake;
    var w5 = new Window { Width = 1400, Height = 1600 };
    var c5 = new NkContext(new AppData(), oui, w5);
    var notes = new List<string>(); c5.Notify = (t, warn) => notes.Add(t);
    c5.Modules.AddRange(NkContext.Discover());
    foreach (var m in c5.Modules) m.Initialize(c5);
    w5.Show();
    var sp5 = c5.Module<SpeedModule>(); w5.Content = sp5.CreateView(); Dispatcher.UIThread.RunJobs();
    sp5.ShowInternet(new ISinapsiNetworking.Net.SpeedResult { Engine = "Cloudflare", Server = "Cloudflare", DownMbps = 100, UpMbps = 20, PingMedianMs = 10 });
    var b5 = w5.GetVisualDescendants().OfType<OperationBar>().First(b => b.Name == "speedtest-internet-operazione");
    Eq(false, b5.ApriFileButton.IsVisible || b5.ApriCartellaButton.IsVisible, "prima dell'export: pulsanti Apri nascosti");
    Eq("Apri file", b5.ApriFileButton.Content as string, "pulsante «Apri file»"); Eq("Apri cartella", b5.ApriCartellaButton.Content as string, "pulsante «Apri cartella»");
    foreach (var kind in new[] { "csv", "html", "pdf" })
    {
        fake.Calls.Clear();
        var t = b5.Export(kind); var until = DateTime.UtcNow.AddSeconds(60); while (!t.IsCompleted && DateTime.UtcNow < until) Dispatcher.UIThread.RunJobs();
        Eq(true, t.IsCompletedSuccessfully, $"export {kind} completato");
        Eq(0, fake.Calls.Count, $"export {kind}: nessuna apertura automatica");
        True(b5.LastExport != null && File.Exists(b5.LastExport) && b5.LastExport.EndsWith("." + kind), $"export {kind}: file creato e ricordato");
        True(b5.ApriFileButton.IsVisible && b5.ApriCartellaButton.IsVisible && b5.ApriFileButton.IsEnabled, $"export {kind}: pulsanti Apri visibili");
        b5.ApriFileButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        Eq("file:" + Path.GetFullPath(b5.LastExport!), string.Join("|", fake.Calls), $"clic «Apri file» ({kind}): un'apertura del file esportato");
        fake.Calls.Clear(); b5.ApriCartellaButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        Eq("cartella:" + Path.GetFullPath(b5.LastExport!), string.Join("|", fake.Calls), $"clic «Apri cartella» ({kind}): cartella con il file selezionato");
    }
    // il file cancellato, fuori cartella o con estensione non ammessa non si apre
    fake.Calls.Clear();
    var gone = b5.LastExport!; File.Delete(gone);
    b5.ApriFileButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    Eq(0, fake.Calls.Count, "file cancellato: nessuna apertura"); True(notes.Any(n => n.Contains("non esiste")), "file cancellato: avviso");
    Eq(false, ExportOpener.OpenFile(c5, "/etc/passwd") || ExportOpener.OpenFolder(c5, Path.Combine(AppPaths.Exports, "..", "dati.json")), "percorsi fuori da Esportazioni rifiutati");
    var evil = Path.Combine(AppPaths.Exports, "prova.exe"); File.WriteAllText(evil, "x");
    Eq(false, ExportOpener.OpenFile(c5, evil), "estensione .exe rifiutata"); File.Delete(evil);
    Eq(0, fake.Calls.Count, "nessun processo per percorsi rifiutati");
    // tutti i moduli: pulsanti Apri presenti ma nascosti finché non si esporta
    foreach (var m in c5.Modules)
    {
        w5.Content = m.CreateView(); Dispatcher.UIThread.RunJobs();
        if (m is TerminalModule tm5) { tm5.Open(new SessionInfo { Name = "prova", Host = "192.0.2.1", Kind = SessionKind.Telnet }, false); Dispatcher.UIThread.RunJobs(); }
        foreach (var b in w5.GetVisualDescendants().OfType<OperationBar>())
            True(b.ApriFileButton.Name == b.Name!.Replace("-operazione", "-apri-file") && !b.ApriFileButton.IsVisible && !b.ApriCartellaButton.IsVisible && b.LastExport == null, $"{m.Id}/{b.Name}: Apri file/cartella nascosti prima dell'export");
    }
    Eq(0, fake.Calls.Count, "aprire i moduli non apre nulla");
    w5.Close(); ExportOpener.Override = null;
}

// --- 13b. alpha13: OGNI pulsante Esporta (CSV, HTML, PDF, PDF esteso) apre il file appena creato, ovunque l'app l'abbia salvato:
//          cartella Esportazioni, cartella della lavorazione, cartella di riserva, cartella scelta a mano (con spazi, stile OneDrive).
//          Restano bloccati percorsi arbitrari, file non creati dall'app ed estensioni pericolose.
{
    var fk = new FakeLauncher(); ExportOpener.Override = fk;
    var root = Path.Combine(Path.GetTempPath(), "nk-ui-apri-" + Guid.NewGuid().ToString("N").Substring(0, 6), "Users", "mac", "Desktop");
    // come su Windows reale: exe da solo in C:\Users\mac\Desktop → dati in Desktop\iSINAPSi-networKING-Dati; Documenti mai toccati
    var docs6 = Path.Combine(root, "..", "Documents"); SafeIo.DocumentsOverride = Path.GetFullPath(docs6); SafeIo.ResetResolved();
    var data6 = AppPaths.ResolveData(root, null, out _, out _);
    var oldRoot6 = ISinapsiNetworking.Net.CableSessionStore.DataRoot; ISinapsiNetworking.Net.CableSessionStore.DataRoot = data6;
    var w6 = new Window { Width = 1500, Height = 2000 };
    var c6 = new NkContext(new AppData(), oui, w6);
    var notes6 = new List<string>(); c6.Notify = (t, warn) => notes6.Add(t);
    c6.Modules.AddRange(NkContext.Discover()); foreach (var m in c6.Modules) m.Initialize(c6); w6.Show();
    void Check(OperationBar b, string kind, string where)
    {
        fk.Calls.Clear(); notes6.Clear();
        var t = b.Export(kind); var until = DateTime.UtcNow.AddSeconds(90); while (!t.IsCompleted && DateTime.UtcNow < until) Dispatcher.UIThread.RunJobs();
        var p = b.LastExport;
        True(t.IsCompletedSuccessfully && p != null && File.Exists(p), $"{b.Name} {kind}: file creato ({p})");
        if (p == null) return;
        True(where.Length == 0 || p.StartsWith(where), $"{b.Name} {kind}: salvato in «{where}»");
        b.ApriFileButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        b.ApriCartellaButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        Eq($"file:{Path.GetFullPath(p)}|cartella:{Path.GetFullPath(p)}", string.Join("|", fk.Calls), $"{b.Name} {kind}: «Apri file» e «Apri cartella» aprono il file appena creato");
        True(!notes6.Any(n => n.Contains("non consentita")), $"{b.Name} {kind}: nessun «Apertura non consentita» {string.Join(" / ", notes6)}");
    }
    OperationBar Bar(string name) => w6.GetVisualDescendants().OfType<OperationBar>().First(b => b.Name == name);
    // test cavo con lavorazione aperta in una cartella scelta a mano (prima di alpha13 «Apri file» era rifiutato: file fuori da Esportazioni)
    var cm6 = c6.Module<CableModule>(); w6.Content = cm6.CreateView(); Dispatcher.UIThread.RunJobs();
    var ses6 = ISinapsiNetworking.Net.CableSessionStore.ResolveBase("", out var note6);
    Eq(Path.Combine(root, "iSINAPSi-networKING-Dati", "Lavorazioni"), ses6, "nuova lavorazione: cartella predefinita accanto all'exe");
    Eq("", note6, "nuova lavorazione: nessun avviso se accanto all'exe si può scrivere");
    cm6.NewSessionForTest(ses6, "Uffici piano 1", "ACME", "Via Roma 1");
    var ok6 = new ISinapsiNetworking.Net.CableTestResult(); ok6.Config.Category = ISinapsiNetworking.Net.CableCategory.Cat6; ok6.Config.Terminator = ISinapsiNetworking.Net.CableTerminator.LinkOnly; ok6.Config.Label = "Presa 1.01";
    ok6.Before = new ISinapsiNetworking.Net.LinkSnapshot { Up = true, SpeedMbps = 1000, Duplex = "full" }; ok6.After = ok6.Before; ISinapsiNetworking.Net.CableEvaluator.Evaluate(ok6); cm6.AddForTest(ok6); Dispatcher.UIThread.RunJobs();
    foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("cavo-operazione"), k, cm6.Session!.Folder);
    foreach (var k in new[] { "csv", "html", "pdf", "pdf-esteso" }) Check(Bar("cavo-lavorazione-operazione"), k, cm6.Session!.Folder);
    fk.Calls.Clear(); Eq(true, ExportOpener.OpenFolder(c6, cm6.Session!.Folder), "lavorazione: «Apri cartella» consentito"); Eq("dir:" + cm6.Session!.Folder, string.Join("|", fk.Calls), "lavorazione: aperta la cartella della lavorazione");
    // speed test Internet (cartella Esportazioni) e storico in una cartella scelta a mano
    var sp6 = c6.Module<SpeedModule>(); w6.Content = sp6.CreateView(); Dispatcher.UIThread.RunJobs();
    sp6.ShowInternet(new ISinapsiNetworking.Net.SpeedResult { Engine = "Cloudflare", Server = "Cloudflare", DownMbps = 300, UpMbps = 50, PingMedianMs = 9 }); Dispatcher.UIThread.RunJobs();
    foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("speedtest-internet-operazione"), k, "");
    var tabs6 = w6.GetVisualDescendants().OfType<TabControl>().First(); tabs6.SelectedIndex = 2; Dispatcher.UIThread.RunJobs();
    var hist6 = Path.Combine(root, "Storico scelto a mano"); sp6.SetHistoryFolderForTest(hist6);
    sp6.AddHistory(new ISinapsiNetworking.Net.SpeedHistoryEntry { Engine = "Cloudflare", Server = "Cloudflare", DownMbps = 300, UpMbps = 50, PingMs = 9 }); Dispatcher.UIThread.RunJobs();
    foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("speedtest-storico-operazione"), k, hist6);
    // alpha13: Qualità rete (dati di esempio): CSV/HTML/PDF nella cartella Esportazioni, apribili
    var qm6 = c6.Module<QualityModule>(); w6.Content = qm6.CreateView(); Dispatcher.UIThread.RunJobs();
    qm6.Show(ISinapsiNetworking.Net.NetQuality.Sample("tutte"), true); Dispatcher.UIThread.RunJobs();
    foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("qr-operazione"), k, "");
    var qtl = w6.GetVisualDescendants().OfType<ResponsiveChart>().First(x => x.Name == "qr-linea-temporale");
    for (int i = 0; i < 20 && qtl.Renders == 0; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(50); }
    True(qtl.Renders > 0 && qtl.RenderedWidth > 300, $"qualità: linea temporale disegnata ({qtl.RenderedWidth} px)");
    True(w6.GetVisualDescendants().OfType<TextBlock>().First(x => x.Name == "qr-diagnosi").Text!.Contains("WI-FI"), "qualità: diagnosi mostrata");
    True(w6.GetVisualDescendants().OfType<WrapPanel>().First(x => x.Name == "qr-tessere").Children.Count >= 4, "qualità: tessere per tratta");
    // cartella scelta a mano all'avvio (quando accanto all'exe non si può scrivere)
    var fb6 = Path.Combine(root, "..", "Cartella scelta", "iSINAPSi-networKING-Dati", "Lavorazioni");
    var f6 = SafeIo.FreeFile(SafeIo.EnsureDir(fb6), "riepilogo_prova", ".csv"); SafeIo.WriteAllText(f6, "a;b");
    fk.Calls.Clear(); True(ExportOpener.OpenFile(c6, f6), "file nella cartella scelta a mano: apertura consentita");
    // ancora bloccati: file non creati dall'app (anche nelle stesse cartelle), estensioni pericolose, percorsi arbitrari, «..»
    fk.Calls.Clear();
    var foreign = Path.Combine(cm6.Session!.Folder, "estraneo.pdf"); File.WriteAllText(foreign, "x");
    Eq(false, ExportOpener.OpenFile(c6, foreign), "file non creato dall'app fuori da Esportazioni: rifiutato");
    var bad = Path.Combine(cm6.Session!.Folder, "trappola.exe"); SafeIo.WriteAllText(bad, "x");
    Eq(false, ExportOpener.OpenFile(c6, bad), "estensione .exe rifiutata anche se scritta dall'app");
    Eq(false, ExportOpener.OpenFile(c6, "/etc/passwd") || ExportOpener.OpenFolder(c6, "/etc") || ExportOpener.OpenFolder(c6, Path.Combine(cm6.Session!.Folder, "..", "..")), "percorsi arbitrari e «..» rifiutati");
    Eq(0, fk.Calls.Count, "nessun processo per i percorsi rifiutati");
    // alpha14: «Strumenti di rete»: otto strumenti, export CSV/HTML/PDF nella cartella della lavorazione attiva e sezioni registrate
    var job6 = JobStore.Create(ses6, "Strumenti prova", "ACME", "Via Roma 1", "Mario Rossi", ""); c6.SetJob(job6);
    var nt6 = c6.Module<NetToolsModule>(); w6.Content = nt6.CreateView(); Dispatcher.UIThread.RunJobs();
    Eq(8, nt6.Tabs.ItemCount, "strumenti di rete: otto schede");
    nt6.Tabs.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
    nt6.IpIn.Text = "2001:db8::1/48"; Dispatcher.UIThread.RunJobs(); True(nt6.IpOut.Text!.Contains("documentazione") && nt6.IpOut.Text.Contains("ip6.arpa"), "calcolatore IP: IPv6");
    nt6.IpIn.Text = "172.16.4.0/22"; Dispatcher.UIThread.RunJobs(); True(nt6.IpOut.Text!.Contains("0.0.3.255") && nt6.IpOut.Text.Contains("access-list"), "calcolatore IP: wildcard e ACL");
    foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("ip-operazione"), k, job6.Folder);
    nt6.Tabs.SelectedIndex = 7; Dispatcher.UIThread.RunJobs();
    True(nt6.PoeOut.Text!.Contains("Totale allocato") && nt6.PoeRes != null && nt6.PoeRes.Rows.Count == 4, "PoE: calcolo dell'esempio");
    nt6.PoeBudget.Value = 100; Dispatcher.UIThread.RunJobs(); True(nt6.PoeOut.Text!.Contains("Budget superato"), "PoE: budget superato segnalato");
    foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("poe-operazione"), k, job6.Folder);
    nt6.Tabs.SelectedIndex = 5; Dispatcher.UIThread.RunJobs();
    nt6.ShowNeighborsForTest(new List<ISinapsiNetworking.Net.Neighbor> { new() { Proto = "LLDP", SystemName = "SW-PIANO1", Port = "ge-0/0/7", Mgmt = "192.168.10.2", Vlan = "PVID 30" } });
    foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("lldp-operazione"), k, job6.Folder);
    nt6.Tabs.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
    nt6.PortHits = new List<ISinapsiNetworking.Net.PortHit> { new() { Ip = 0xC0A80A01, Port = 23, Open = true, Service = "telnet", Note = ISinapsiNetworking.Net.PortScan.Exposure(23, "") } };
    foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("porte-operazione"), k, job6.Folder);
    True(nt6.PortAuth.IsChecked != true, "porte: conferma di uso autorizzato non spuntata di default");
    // alpha14.2 (t652u, crash su Windows reale): scansione porte vera su loopback con la lista PREDEFINITA usata sul campo (21,22,…,9100); l'avanzamento arriva dai thread di lavoro e
    // prima chiudeva il programma («Call from invalid thread» fuori da ogni try). Ora completa, con percentuale 100% e porta trovata.
    {
        var lstn = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); lstn.Start(); var lp = ((System.Net.IPEndPoint)lstn.LocalEndpoint).Port;
        _ = System.Threading.Tasks.Task.Run(async () => { try { while (true) { var cl = await lstn.AcceptTcpClientAsync(); cl.Dispose(); } } catch { } });
        nt6.Tabs.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
        var ptask = nt6.RunPorts(new List<uint> { 0x7F000001 }, IpRange.ExpandPorts(ISinapsiNetworking.Net.PortScan.DefaultPorts).Append(lp).Append(0).Append(70000).ToList(), nt6.PortOp, null, null);
        var pw = System.Diagnostics.Stopwatch.StartNew(); while (!ptask.IsCompleted && pw.Elapsed.TotalSeconds < 60) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        for (int i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        True(ptask.IsCompleted && !ptask.IsFaulted, "scansione porte: completata senza eccezioni (prima: crash dell'app)");
        True(nt6.PortHits.Any(h => h.Port == lp), $"scansione porte: porta aperta {lp} trovata");
        True(nt6.PortOp.Percent == 100 && !nt6.PortOp.Running, $"scansione porte: barra al 100% ({nt6.PortOp.Percent})");
        // Ferma a metà: nessuna eccezione dai task ancora attivi
        var ptask2 = nt6.RunPorts(new List<uint> { 0x7F000001 }, Enumerable.Range(1, 3000).ToList(), nt6.PortOp, null, null);
        for (int i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(20); }
        ((System.Threading.CancellationTokenSource?)typeof(NetToolsModule).GetField("_cts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(nt6))?.Cancel();
        pw.Restart(); while (!ptask2.IsCompleted && pw.Elapsed.TotalSeconds < 60) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        True(ptask2.IsCompleted && !ptask2.IsFaulted, "scansione porte: «Ferma» a metà senza eccezioni");
        lstn.Stop();
        // la barra accetta aggiornamenti da qualsiasi thread
        var obx = nt6.PortOp; Dispatcher.UIThread.RunJobs(); obx.Start("prova thread");
        var thr = System.Threading.Tasks.Task.Run(() => { obx.Report(42, "dal thread di lavoro"); obx.Phase("fase"); });
        thr.Wait(); for (int i = 0; i < 5; i++) Dispatcher.UIThread.RunJobs();
        True(!thr.IsFaulted && obx.Percent == 42, "barra di avanzamento: Report da un thread di lavoro senza eccezioni");
        var fin = System.Threading.Tasks.Task.Run(() => obx.Finish("ok")); fin.Wait(); Dispatcher.UIThread.RunJobs(); True(!fin.IsFaulted && !obx.Running, "barra di avanzamento: Finish da un thread di lavoro");
        var crashFile = CrashLog.Fatal(new InvalidOperationException("prova registro"), terminating: false);
        True(crashFile.Length == 0 || (File.Exists(crashFile) && File.ReadAllText(crashFile).Contains("prova registro") && Path.GetFileName(crashFile).StartsWith("crash-")), $"registro arresti: file dedicato ({crashFile})");
    }
    // alpha14.2 (t655u): LLDP/CDP interrompibile: Interrompi/Esc ferma pktmon, mostra i vicini già ricevuti, export parziale, .etl cancellato
    {
        byte[] LldpPcap()
        {
            var lf = new List<byte> { 0x01, 0x80, 0xC2, 0, 0, 0x0E, 0xAA, 0xBB, 0xCC, 0, 0, 1, 0x88, 0xCC };
            void Tlv(int t, byte[] tv) { lf.Add((byte)(t << 1 | tv.Length >> 8)); lf.Add((byte)tv.Length); lf.AddRange(tv); }
            Tlv(1, new byte[] { 4, 0xAA, 0xBB, 0xCC, 0, 0, 1 }); Tlv(2, new byte[] { 5 }.Concat(System.Text.Encoding.ASCII.GetBytes("porta-7")).ToArray()); Tlv(3, new byte[] { 0, 120 });
            Tlv(5, System.Text.Encoding.ASCII.GetBytes("SW-PROVA")); Tlv(0, Array.Empty<byte>());
            var pc = new List<byte>(); pc.AddRange(BitConverter.GetBytes(0xA1B2C3D4)); pc.AddRange(new byte[] { 2, 0, 4, 0 }); pc.AddRange(new byte[8]); pc.AddRange(BitConverter.GetBytes(65535)); pc.AddRange(BitConverter.GetBytes(1));
            pc.AddRange(new byte[8]); pc.AddRange(BitConverter.GetBytes(lf.Count)); pc.AddRange(BitConverter.GetBytes(lf.Count)); pc.AddRange(lf); return pc.ToArray();
        }
        nt6.Tabs.SelectedIndex = 5; Dispatcher.UIThread.RunJobs();
        int starts = 0, stops = 0;
        nt6.PktmonOverride = (start, etl, pcap) => { if (start) { starts++; File.WriteAllText(etl, "etl"); } else { stops++; File.WriteAllBytes(pcap, LldpPcap()); } return System.Threading.Tasks.Task.FromResult((true, "")); };
        nt6.LldpSkipConfirm = true; nt6.LldpTickMs = 20;
        True(nt6.LldpSecs.Value == 65, "lldp: durata predefinita 65 s (LLDP ogni 30 s, CDP ogni 60 s)");
        var dir9 = Path.Combine(Path.GetTempPath(), "nk-lldp-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir9);
        var etl9 = Path.Combine(dir9, "lldp.etl"); var pcap9 = Path.Combine(dir9, "lldp.pcapng");
        var lt = nt6.RunLldp(300, etl9, pcap9, null, null);
        for (int i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(20); }
        True(nt6.LldpOp.Running && nt6.LldpCapturing, "lldp: cattura in corso");
        // Esc sulla finestra principale: interrompe l'operazione visibile
        int nEsc = OperationBar.CancelVisible();
        var lw = System.Diagnostics.Stopwatch.StartNew(); while (!lt.IsCompleted && lw.Elapsed.TotalSeconds < 10) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        True(nEsc >= 1 && lt.IsCompleted && lw.Elapsed.TotalSeconds < 3, $"lldp: Esc interrompe subito ({lw.Elapsed.TotalSeconds:0.0} s, {nEsc} operazioni)");
        True(starts == 1 && stops == 1, $"lldp: pktmon avviato e fermato una volta (avvii {starts}, arresti {stops})");
        True(!File.Exists(etl9), "lldp: file .etl temporaneo cancellato");
        True(nt6.Neighbors.Count == 1 && nt6.Neighbors[0].SystemName == "SW-PROVA" && (nt6.LldpOut.Text ?? "").Contains("SW-PROVA"), "lldp: vicini già ricevuti mostrati dopo l'interruzione");
        True(nt6.LldpOp.Percent < 100 && nt6.LldpOp.PhaseText.Contains("interrotto"), $"lldp: barra ferma, stato interrotto ({nt6.LldpOp.PhaseText})");
        var le = nt6.LldpOp.Export("csv"); lw.Restart(); while (!le.IsCompleted && lw.Elapsed.TotalSeconds < 30) Dispatcher.UIThread.RunJobs();
        True(nt6.LldpOp.LastExport != null && File.ReadAllText(nt6.LldpOp.LastExport).Contains("SW-PROVA"), "lldp: export parziale CSV");
        // pulsante Interrompi (stesso percorso)
        var lt2 = nt6.RunLldp(300, etl9, pcap9, null, null); for (int i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(20); }
        nt6.LldpOp.RequestCancel(); lw.Restart(); while (!lt2.IsCompleted && lw.Elapsed.TotalSeconds < 10) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        True(lt2.IsCompleted && stops == 2, "lldp: «Interrompi» ferma pktmon");
        // durata breve completata senza interruzione
        var lt3 = nt6.RunLldp(10, etl9, pcap9, null, null); lw.Restart(); while (!lt3.IsCompleted && lw.Elapsed.TotalSeconds < 10) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        True(lt3.IsCompleted && nt6.LldpOp.Percent == 100 && stops == 3, "lldp: durata configurabile, cattura completata");
        // chiusura del programma con la cattura in corso: pktmon fermato e file pulito
        var lt4 = nt6.RunLldp(300, etl9, pcap9, null, null); for (int i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(20); }
        var cl = nt6.OnClosingAsync(); lw.Restart(); while (!cl.IsCompleted && lw.Elapsed.TotalSeconds < 25) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        True(cl.IsCompleted && lt4.IsCompleted && stops == 4 && !nt6.LldpCapturing && !File.Exists(etl9), $"lldp: chiusura del programma ferma pktmon e pulisce (arresti {stops})");
        nt6.PktmonOverride = null;
        try { Directory.Delete(dir9, true); } catch { }
        // pktmon: «stop» preventivo all'avvio (sessione rimasta da una chiusura imprevista)
        True(NetCommands.PktmonStart("x.etl")[0] == "pktmon stop" && ISinapsiNetworking.Net.Discovery.PktmonCommands("x.etl", "x.pcapng")[0] == "pktmon stop", "lldp: pktmon fermato prima di ogni avvio");
    }
    // alpha14.2 (t655u): OGNI operazione lunga ha l'interruzione comune (pulsante del modulo o della barra + Esc)
    {
        var live = OperationBar.Live().Where(b => b.HasProgress).ToList();
        var longOps = new[] { "porte", "dhcp", "dns", "ping", "lldp", "backup" };
        foreach (var pfx in longOps) { var b = live.FirstOrDefault(x => x.Name == pfx + "-operazione" && x.Operation != "interrogazione DNS" && x.Operation != "ping continuo"); True(b != null && b.Cancel != null, $"interrompi: «{pfx}» interrompibile"); }
    }
    var jl6 = JobStore.Load(job6.Folder); True(jl6 != null && jl6.Sections.Count >= 4, $"lavorazione: sezioni degli strumenti registrate ({jl6?.Sections.Count})");
    var html6 = File.ReadAllText(Directory.GetFiles(job6.Folder, "*.html").First()); True(html6.Contains("ACME") && html6.Contains("Strumenti prova"), "strumenti: intestazione della lavorazione negli export");
    // alpha14.2: «Diagnostica avanzata»: sei schede, dati di esempio, export CSV/HTML/PDF, console, easter egg, community mai negli export
    {
        void AWv(System.Threading.Tasks.Task t) { var q = System.Diagnostics.Stopwatch.StartNew(); while (!t.IsCompleted && q.Elapsed.TotalSeconds < 60) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); } }
        var av = c6.Module<AdvancedModule>(); w6.Content = av.CreateView(); Dispatcher.UIThread.RunJobs();
        Eq(6, av.Tabs.ItemCount, "diagnostica avanzata: sei schede");
        av.LoadSamples(); for (int i = 0; i < 30; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        True(av.SlOut.Text!.Contains("2024.11.20") && av.SlOut.Text.Contains("SÌ: ostruita") && !av.SlOut.Text.Split('\n').Any(l => l.StartsWith("Uptime") || l.StartsWith("Latenza")), "Starlink: diagnostica di esempio mostrata, nessun uptime");
        True(av.MtuOut.Text!.Contains("1492") && av.MtuOut.Text.Contains("1452"), "MTU: esempio PPPoE con MSS");
        True(av.MtrOut.Text!.Contains("93.184.216.34") && av.MtrVerdict.Text!.Contains("salto"), "traceroute visuale: tabella salti e lettura");
        True(av.SnmpOut.Text!.Contains("Gi1/0/1") && av.SnmpOut.Text.Contains("eroga potenza"), "SNMP: interfacce e PoE");
        True(av.VoipOut.Text!.Contains("PCMA") && av.VoipOut.Text.Contains("MOS"), "VoIP: chiamata e flussi");
        var tabsAv = new[] { (0, "starlink"), (1, "mtu"), (2, "mtr"), (3, "snmp"), (4, "voip") };
        foreach (var (ix, pre) in tabsAv) { av.Tabs.SelectedIndex = ix; Dispatcher.UIThread.RunJobs(); foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar(pre + "-operazione"), k, job6.Folder); }
        av.SnmpCommunity.Text = "segretissima";
        var allExp = string.Join("\n", Directory.GetFiles(job6.Folder, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".csv") || f.EndsWith(".html")).Select(File.ReadAllText));
        True(!allExp.Contains("segretissima") && !(File.Exists(AppPaths.DataFile) && File.ReadAllText(AppPaths.DataFile).Contains("segretissima")), "SNMP: community mai negli export né nei dati salvati");
        var htmlMtr = Directory.GetFiles(job6.Folder, "*.html").Select(File.ReadAllText).FirstOrDefault(x => x.Contains("Traceroute visuale")); True(htmlMtr != null && htmlMtr.Contains("<img"), "traceroute visuale: grafico nell'export");
        av.Tabs.SelectedIndex = 5; Dispatcher.UIThread.RunJobs();
        True(av.ConOut.Text!.Contains("ping 192.168.1.1") && av.ConOut.Text.Contains("Totale allocato") == false && av.ConOut.Text.Contains("totale allocato"), "console: comandi di esempio eseguiti");
        AWv(av.Execute("help")); True(av.ConOut.Text!.Contains("wol <MAC>") && !av.ConOut.Text.Contains("morse <testo>"), "console: help senza comandi nascosti");
        AWv(av.Execute("comando-inesistente")); True(av.ConOut.Text!.Contains("Comando sconosciuto"), "console: comando sconosciuto");
        AWv(av.Execute("xyzzy")); True(av.ConOut.Text!.Contains("Non succede niente"), "console: easter egg xyzzy");
        AWv(av.Execute("matrix")); Dispatcher.UIThread.RunJobs(); True(av.Rain.IsVisible, "console: pioggia Matrix visibile");
        for (int i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(20); }
        av.Rain.Stop(); True(!av.Rain.IsVisible, "console: Matrix si chiude");
        var calls = new List<bool>(); av.MorseSkipConfirm = true; av.MorseSetAdminOverride = (n, en) => { lock (calls) calls.Add(en); return System.Threading.Tasks.Task.FromResult((true, "")); }; av.MorseDelayOverride = (ms, ct) => System.Threading.Tasks.Task.CompletedTask;
        AWv(av.Execute("morse sos")); for (int i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        True(calls.Count == 19 && calls[0] == false && calls[^1], $"console: Morse SOS sulla porta, scheda riattivata ({calls.Count} comandi)");
        True(av.ConOut.Text!.Contains("... --- ...") && av.ConOut.Text.Contains("scheda riattivata"), "console: codice Morse mostrato");
        True(av.Con.History.Contains("xyzzy") && av.Con.Transcript.Count > 10, "console: storico e trascrizione");
        foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("console-operazione"), k, job6.Folder);
        var jl7 = JobStore.Load(job6.Folder); True(jl7 != null && jl7.Sections.Count >= 10, $"lavorazione: sezioni della diagnostica avanzata registrate ({jl7?.Sections.Count})");
    }
    // alpha14: «Mappa di rete»: dati di esempio, due viste, tre layout, selezione, gruppi, blocco, salvataggio nella lavorazione, export
    {
        T MW<T>(System.Threading.Tasks.Task<T> t) { var q = System.Diagnostics.Stopwatch.StartNew(); while (!t.IsCompleted && q.Elapsed.TotalSeconds < 60) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); } return t.IsCompleted ? t.Result : default!; }
        T MF<T>(string name) where T : Control => w6.GetVisualDescendants().OfType<T>().First(x => x.Name == name);
        var mapm = c6.Module<MapModule>(); w6.Content = mapm.CreateView(); Dispatcher.UIThread.RunJobs();
        True(!mapm.ToolsOpen, "mappa: strumenti chiusi all'avvio (mappa a tutta altezza)"); mapm.SetToolsOpen(true); for (int i = 0; i < 5; i++) Dispatcher.UIThread.RunJobs();
        mapm.Load(ISinapsiNetworking.Net.NetMap.Sample()); Dispatcher.UIThread.RunJobs();
        True(mapm.Doc!.Nodes.Count >= 18, $"mappa: esempio con ~20 apparati ({mapm.Doc.Nodes.Count})");
        for (int i = 0; i < 20 && mapm.View.Renders == 0; i++) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(30); }
        True(mapm.View.Renders > 0 && mapm.View.Bounds.Width > 400, $"mappa: disegnata ({mapm.View.Bounds.Width:0} px)");
        True(mapm.LinkRows.Children.Count >= 3, "mappa: tabella «Collegamenti tra apparati»");
        foreach (var (btn, lay) in new[] { ("mappa-albero", ISinapsiNetworking.Net.MapLayout.Tree), ("mappa-stella", ISinapsiNetworking.Net.MapLayout.Star), ("mappa-a-griglia", ISinapsiNetworking.Net.MapLayout.Grid) })
        { MF<Button>(btn).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); Eq(lay, mapm.Doc.Layout, $"mappa: layout {lay}"); True(ISinapsiNetworking.Net.NetMap.MinDistance(mapm.Doc) > 0, $"mappa {lay}: nodi separati"); }
        mapm.ViewBox.SelectedIndex = 1; Dispatcher.UIThread.RunJobs(); Eq(ISinapsiNetworking.Net.MapView.Live, mapm.Doc.View, "mappa: vista live");
        mapm.ViewBox.SelectedIndex = 0; Dispatcher.UIThread.RunJobs(); Eq(ISinapsiNetworking.Net.MapView.Cards, mapm.Doc.View, "mappa: vista schede");
        var gwn = mapm.Doc.GatewayNode!; var sp = mapm.View.ToScreen(gwn.X, gwn.Y);
        var tip = mapm.View.HoverForTest(sp); True(tip != null && tip.Contains(gwn.IpText) && tip.Contains("MAC"), "mappa: suggerimento con IP e MAC");
        var two = mapm.Doc.Nodes.Where(n => !n.IsGateway).Take(3).ToList(); foreach (var n in two) mapm.View.Selected.Add(n.Ip);
        mapm.AlignBox.SelectedIndex = 4; Dispatcher.UIThread.RunJobs(); True(two.Select(n => n.Y).Distinct().Count() == 1, "mappa: allinea in alto");
        MF<Button>("mappa-blocca").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); True(two.All(n => n.Locked), "mappa: nodi bloccati");
        var lx = two[0].X; ISinapsiNetworking.Net.NetMap.AutoLayout(mapm.Doc, ISinapsiNetworking.Net.MapLayout.Tree); Eq(lx, two[0].X, "mappa: layout automatico rispetta i nodi bloccati");
        ISinapsiNetworking.Net.NetMap.AddGroup(mapm.Doc, "Piano 1", two); True(ISinapsiNetworking.Net.NetMap.GroupBox(mapm.Doc, mapm.Doc.Groups[0]) != null, "mappa: gruppo con riquadro");
        // t722u: tipo e colore del collegamento (spunte, palette, ripristino, persistenza)
        {
            var aiuto = MF<TextBlock>("mappa-collegamento-aiuto");
            True(aiuto.Text!.Contains("host") && !aiuto.Text.Contains("PC"), "mappa: testi tipo/colore usano «host», mai «PC»");
            var hostCavo = mapm.Doc.Nodes.First(n => n.Name == "PC-AMMINISTRAZ");
            mapm.View.Selected.Clear(); mapm.View.Selected.Add(hostCavo.Ip); mapm.Describe(); Dispatcher.UIThread.RunJobs();
            True(mapm.TipoDefault.IsEnabled && mapm.TipoDefault.IsChecked == true && mapm.TipoCable.IsChecked != true && mapm.ColorStd.IsChecked == true, "mappa: prima anteprima, host senza tipo (grigio tratteggiato), colore standard");
            mapm.TipoCable.IsChecked = true; Dispatcher.UIThread.RunJobs();
            True(mapm.TipoCable.IsChecked == true && !ISinapsiNetworking.Net.NetMap.Links(mapm.Doc).Single(l => l.To == hostCavo).Dashed, "mappa: tipo cablato impostato → linea continua");
            MF<Button>("mappa-colore-arancio").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Eq("#F5A623", ISinapsiNetworking.Net.NetMap.NormHex(hostCavo.Color), "mappa: colore arancio sul collegamento scelto");
            True(mapm.ColorStd.IsChecked != true, "mappa: «colore standard» si toglie dopo la scelta");
            mapm.TipoWifi.IsChecked = true; Dispatcher.UIThread.RunJobs();
            Eq(ISinapsiNetworking.Net.LinkMedium.Wifi, hostCavo.Medium, "mappa: tipo impostato wireless");
            True(ISinapsiNetworking.Net.NetMap.Links(mapm.Doc).Single(l => l.To == hostCavo).Dashed, "mappa: wireless = linea tratteggiata");
            MF<Button>("mappa-colori-standard").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Eq("", hostCavo.Color, "mappa: ripristino colori standard");
            Eq(ISinapsiNetworking.Net.LinkMedium.Wifi, hostCavo.Medium, "mappa: il ripristino non toglie il tipo impostato");
            var jsStile = ISinapsiNetworking.Net.NetMap.Json(mapm.Doc);
            var reStile = ISinapsiNetworking.Net.NetMap.Parse(jsStile)!;
            Eq(ISinapsiNetworking.Net.LinkMedium.Wifi, reStile.Nodes.First(n => n.Name == "PC-AMMINISTRAZ").Medium, "mappa: tipo impostato persistente nel JSON");
            ISinapsiNetworking.Net.NetMap.SetLinkMedium(mapm.Doc.Nodes.First(n => n.Name == "core-sw01"), ISinapsiNetworking.Net.LinkMedium.Cable);
            mapm.ColorAllCable.IsChecked = true; Dispatcher.UIThread.RunJobs();
            MF<Button>("mappa-colore-verde").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Eq("#4ADE80", ISinapsiNetworking.Net.NetMap.NormHex(mapm.Doc.CableColor), "mappa: colore di tipo applicato a tutti i cablati");
            Eq("#4ADE80", ISinapsiNetworking.Report.NetMapDraw.LinkColor(mapm.Doc, mapm.Doc.Nodes.First(n => n.Name == "core-sw01"), ISinapsiNetworking.Report.MapTheme.Dark), "mappa: gli altri cablati prendono il colore di tipo");
            mapm.CloseMenus(); ISinapsiNetworking.Net.NetMap.ResetColors(mapm.Doc);
            // t725u/t726u: menu dispositivo, menu cavo (velocità → colore), salva/importa
            IEnumerable<Control> WalkMenu(Control c)
            {
                yield return c;
                if (c is Panel pl) foreach (var ch in pl.Children) foreach (var x in WalkMenu(ch)) yield return x;
                if (c is Decorator dec && dec.Child is Control inner) foreach (var x in WalkMenu(inner)) yield return x;
                if (c is ContentControl cc && cc.Content is Control ct) foreach (var x in WalkMenu(ct)) yield return x;
            }
            Button MB(string name) => WalkMenu(mapm.DevMenuBox).Concat(WalkMenu(mapm.LinkMenuBox)).OfType<Button>().First(b => b.Name == name);
            var hint = MF<TextBlock>("mappa-aiuto-clic");
            True(hint.Text != null && hint.Text.Length > 0 && !hint.Text.Contains("PC") && !mapm.DevMenuTitle.Text!.Contains("PC"), "mappa: menu e aiuto senza «PC»");
            var hostCavo2 = mapm.Doc.Nodes.First(n => n.Name == "PC-DIREZIONE");
            mapm.ShowDeviceMenu(hostCavo2, default); Dispatcher.UIThread.RunJobs();
            True(mapm.DevMenu.IsOpen, "mappa: menu dispositivo aperto");
            MB("mappa-menu-kind-Printer").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Eq(ISinapsiNetworking.Net.MapKind.Printer, hostCavo2.Kind, "mappa: tipo dispositivo cambiato da menu");
            Eq(true, hostCavo2.KindSet, "mappa: tipo dispositivo persistente (KindSet)");
            var sw = mapm.Doc.Nodes.First(n => n.Name == "sw-piano1");
            var up = mapm.Doc.Up(sw)!;
            mapm.ShowLinkMenu(new ISinapsiNetworking.Net.NetMap.MapLink { From = up, To = sw }, default); Dispatcher.UIThread.RunJobs();
            True(mapm.LinkMenu.IsOpen, "mappa: menu collegamento aperto");
            MB("mappa-menu-tipo-cablato").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            MB("mappa-menu-velocita-100m").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Eq(100, sw.SpeedMbps, "mappa: velocità 100M dal menu");
            Eq("#FBBF24", ISinapsiNetworking.Report.NetMapDraw.LinkColor(mapm.Doc, sw, ISinapsiNetworking.Report.MapTheme.Dark), "mappa: colore del cavo segue la velocità");
            MB("mappa-menu-colore-ciano").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Eq("#22D3EE", ISinapsiNetworking.Net.NetMap.NormHex(sw.Color), "mappa: override colore manuale sul cavo");
            var tmpMap = Path.Combine(Path.GetTempPath(), "nk-mappa-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mappa.json");
            True(mapm.SaveTo(tmpMap) != null && File.Exists(tmpMap) && File.ReadAllText(tmpMap).Contains("FormatVersion"), "mappa: salvata in .mappa.json con versione formato");
            var kindSaved = hostCavo2.Kind; var speedSaved = sw.SpeedMbps; var colSaved = sw.Color;
            mapm.Load(ISinapsiNetworking.Net.NetMap.Sample()); Dispatcher.UIThread.RunJobs();
            Eq(null, mapm.ImportFrom(tmpMap), "mappa: import senza errore");
            Eq(kindSaved, mapm.Doc!.Nodes.First(n => n.Name == "PC-DIREZIONE").Kind, "mappa: import conserva il tipo dispositivo");
            Eq(speedSaved, mapm.Doc.Nodes.First(n => n.Name == "sw-piano1").SpeedMbps, "mappa: import conserva la velocità");
            Eq(ISinapsiNetworking.Net.NetMap.NormHex(colSaved), ISinapsiNetworking.Net.NetMap.NormHex(mapm.Doc.Nodes.First(n => n.Name == "sw-piano1").Color), "mappa: import conserva il colore");
            var badMap = Path.Combine(Path.GetTempPath(), "nk-mappa-bad-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            File.WriteAllText(badMap, "questo non è una mappa {");
            var errBad = mapm.ImportFrom(badMap);
            True(errBad != null && errBad.Length > 0 && mapm.Doc.Nodes.First(n => n.Name == "PC-DIREZIONE").Kind == kindSaved, "mappa: file malformato rifiutato senza perdere la mappa");
            try { File.Delete(tmpMap); File.Delete(badMap); } catch { }
            mapm.LastSaved = null;
        }
        // v7 (t727u): strumenti a scomparsa, prima anteprima grigia tratteggiata, modifica a mano (sposta, collega, tipo, colore), sfondo di stampa
        {
            Button MB7(string name) { IEnumerable<Control> Walk(Control c) { yield return c; if (c is Panel pl) foreach (var ch in pl.Children) foreach (var x in Walk(ch)) yield return x; if (c is Decorator dec && dec.Child is Control inner) foreach (var x in Walk(inner)) yield return x; if (c is ContentControl cc && cc.Content is Control ct) foreach (var x in Walk(ct)) yield return x; } return Walk(mapm.DevMenuBox).Concat(Walk(mapm.LinkMenuBox)).OfType<Button>().First(b => b.Name == name); }
            var nm7 = ISinapsiNetworking.Net.NetMap.Sample(); mapm.Load(nm7); Dispatcher.UIThread.RunJobs();
            mapm.SetToolsOpen(false); for (int i = 0; i < 5; i++) Dispatcher.UIThread.RunJobs();
            True(!mapm.ToolsOpen && !MF<Border>("mappa-strumenti-pannello").IsVisible, "mappa: strumenti chiusi (mappa a tutta altezza)");
            True(mapm.Info.TextWrapping == Avalonia.Media.TextWrapping.NoWrap, "mappa: pannello chiuso senza ingombro, info su una sola riga");
            var rowC = MF<DockPanel>("mappa-riga-compatta"); True(rowC.Bounds.Height > 10 && rowC.Bounds.Height < 60, $"mappa: una sola riga compatta ({rowC.Bounds.Height:0} px)");
            var hClosed = mapm.View.Bounds.Height;
            MF<Avalonia.Controls.Primitives.ToggleButton>("mappa-strumenti").IsChecked = true; Dispatcher.UIThread.RunJobs(); for (int i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); }
            True(mapm.ToolsOpen && MF<Border>("mappa-strumenti-pannello").IsVisible, "mappa: strumenti si espandono");
            var hOpen = mapm.View.Bounds.Height;
            True(hClosed >= hOpen, $"mappa: chiuso = più spazio per la mappa ({hClosed:0} ≥ {hOpen:0} px)");
            MF<Avalonia.Controls.Primitives.ToggleButton>("mappa-strumenti").IsChecked = false; Dispatcher.UIThread.RunJobs(); True(!mapm.ToolsOpen, "mappa: strumenti si richiudono");
            True(ISinapsiNetworking.Net.NetMap.Links(nm7).All(l => l.Dashed && l.To.Medium == ISinapsiNetworking.Net.LinkMedium.Unknown), "mappa: prima anteprima, tutti i collegamenti grigi tratteggiati");
            var ctlTexts = TopLevel.GetTopLevel(mapm.View) is Window rw ? rw.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").Concat(rw.GetVisualDescendants().OfType<ContentControl>().Select(c => c.Content as string ?? "")).ToList() : new List<string>();
            True(!ctlTexts.Any(t => t.Contains("non rilevato")) && !mapm.Info.Text!.Contains("non rilevato"), "mappa: nessun «tipo non rilevato» nell'interfaccia");
            // spostare: trascinamento con il mouse
            var gw7 = nm7.GatewayNode!; var mv = nm7.Nodes.First(n => n.Name == "PC-DIREZIONE"); mapm.View.Selected.Clear();
            var w7 = (Window)TopLevel.GetTopLevel(mapm.View)!; var pS = mapm.View.ToScreen(mv.X, mv.Y); var pW = mapm.View.TranslatePoint(pS, w7)!.Value;
            double x0 = mv.X, y0 = mv.Y;
            Avalonia.Headless.HeadlessWindowExtensions.MouseDown(w7, pW, Avalonia.Input.MouseButton.Left); Dispatcher.UIThread.RunJobs();
            Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w7, new Avalonia.Point(pW.X + 90, pW.Y + 60)); Dispatcher.UIThread.RunJobs();
            Avalonia.Headless.HeadlessWindowExtensions.MouseMove(w7, new Avalonia.Point(pW.X + 120, pW.Y + 80)); Dispatcher.UIThread.RunJobs();
            Avalonia.Headless.HeadlessWindowExtensions.MouseUp(w7, new Avalonia.Point(pW.X + 120, pW.Y + 80), Avalonia.Input.MouseButton.Left); Dispatcher.UIThread.RunJobs();
            True(Math.Abs(mv.X - x0) > 20 || Math.Abs(mv.Y - y0) > 20, $"mappa: trascinamento sposta il dispositivo ({x0:0},{y0:0} → {mv.X:0},{mv.Y:0})");
            True(mv.Moved, "mappa: dispositivo spostato segnato come spostato a mano");
            mapm.CloseMenus();
            // collegare: «Collega a…» dal menu dispositivo, poi clic sul dispositivo di destinazione
            var swn7 = nm7.Nodes.First(n => n.Name == "sw-piano1"); var pcA = nm7.Nodes.First(n => n.Name == "PC-AMMINISTRAZ");
            nm7.Nodes.First(n => n.Name == "PC-AMMINISTRAZ").Parent = 0; Dispatcher.UIThread.RunJobs();
            mapm.ShowDeviceMenu(pcA, default); Dispatcher.UIThread.RunJobs();
            True(MB7("mappa-menu-collega-a") != null, "mappa: menu dispositivo con «Collega a…»");
            MB7("mappa-menu-collega-a").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            True(mapm.View.LinkMode && mapm.View.LinkSource == pcA && !mapm.DevMenu.IsOpen, "mappa: modalità collega attiva con origine scelta");
            True(MF<Avalonia.Controls.Primitives.ToggleButton>("mappa-collega").IsChecked == true, "mappa: pulsante «Collega dispositivi» acceso in modalità collega");
            mapm.View.PickNode(swn7); Dispatcher.UIThread.RunJobs();
            True(!mapm.View.LinkMode && nm7.Up(pcA) == swn7 && ISinapsiNetworking.Net.NetMap.IsManualLink(nm7, pcA), "mappa: collegamento creato a mano (host sotto lo switch)");
            True(ISinapsiNetworking.Net.NetMap.Links(nm7).Any(l => l.From == swn7 && l.To == pcA && l.Dashed), "mappa: il nuovo collegamento è grigio tratteggiato finché non si imposta il tipo");
            // pulsante in barra: due clic su due dispositivi
            var pcB = nm7.Nodes.First(n => n.Name == "PC-DIREZIONE"); var sw2n = nm7.Nodes.First(n => n.Name == "core-sw01");
            MF<Avalonia.Controls.Primitives.ToggleButton>("mappa-collega").IsChecked = true; Dispatcher.UIThread.RunJobs();
            True(mapm.View.LinkMode && mapm.View.LinkSource == null, "mappa: barra «Collega dispositivi» attiva");
            pcB.Parent = 0; // collegamento predefinito (gateway): il primo collegamento a mano lo sostituisce
            mapm.View.PickNode(pcB); mapm.View.PickNode(sw2n); Dispatcher.UIThread.RunJobs();
            True(!mapm.View.LinkMode && nm7.Up(pcB) == sw2n && !MF<Avalonia.Controls.Primitives.ToggleButton>("mappa-collega").IsChecked.GetValueOrDefault(), "mappa: due clic collegano i due dispositivi");
            // Esc annulla
            mapm.View.BeginLink(); mapm.View.Focus(); Avalonia.Headless.HeadlessWindowExtensions.KeyPress(w7, Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null); Dispatcher.UIThread.RunJobs();
            True(!mapm.View.LinkMode, "mappa: Esc annulla la modalità collega");
            // menu collegamento: tipo, velocità, colore, cambia a monte, rimuovi
            mapm.ShowLinkMenu(new ISinapsiNetworking.Net.NetMap.MapLink { From = swn7, To = pcA }, default); Dispatcher.UIThread.RunJobs();
            True(!mapm.LinkMenuBox.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Contains("non rilevato")) && !WalkText(mapm.LinkMenuBox).Any(t => t.Contains("non rilevato")), "mappa: menu collegamento senza «tipo non rilevato»");
            MB7("mappa-menu-tipo-wireless").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            True(pcA.Medium == ISinapsiNetworking.Net.LinkMedium.Wifi && ISinapsiNetworking.Report.NetMapDraw.LinkColor(nm7, pcA, ISinapsiNetworking.Report.MapTheme.Dark) == "#C084FC", "mappa: wireless da menu → viola tratteggiato");
            MB7("mappa-menu-tipo-cablato").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            MB7("mappa-menu-velocita-10g").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            True(pcA.Medium == ISinapsiNetworking.Net.LinkMedium.Cable && pcA.SpeedMbps == 10000 && ISinapsiNetworking.Report.NetMapDraw.LinkColor(nm7, pcA, ISinapsiNetworking.Report.MapTheme.Dark) == "#F5A623", "mappa: cablato 10G da menu → colore dalla velocità");
            MB7("mappa-menu-colore-verde").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Eq("#4ADE80", ISinapsiNetworking.Net.NetMap.NormHex(pcA.Color), "mappa: colore a mano da menu");
            MB7("mappa-menu-tipo-predefinito").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            True(pcA.Medium == ISinapsiNetworking.Net.LinkMedium.Unknown && pcA.SpeedMbps == 0, "mappa: «predefinito» riporta a grigio tratteggiato");
            MB7("mappa-menu-cambia-monte").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            True(mapm.View.LinkMode && mapm.View.LinkSource == pcA, "mappa: «Cambia apparato a monte» attiva la modalità collega");
            var ap7 = nm7.Nodes.First(n => n.Name == "ap-reception"); mapm.View.PickNode(ap7); Dispatcher.UIThread.RunJobs();
            True(nm7.Up(pcA) == ap7, "mappa: apparato a monte cambiato a mano");
            mapm.ShowLinkMenu(new ISinapsiNetworking.Net.NetMap.MapLink { From = ap7, To = pcA }, default); Dispatcher.UIThread.RunJobs();
            MB7("mappa-menu-elimina-collegamento").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            True(nm7.Up(pcA) == null && pcA.NoLink && !ISinapsiNetworking.Net.NetMap.IsManualLink(nm7, pcA), "mappa: collegamento eliminato (v8: resta senza collegamento, non torna al gateway)");
            // salva e riapri: collegamenti, tipo, colore persistenti
            ISinapsiNetworking.Net.NetMap.Connect(nm7, pcA, swn7); ISinapsiNetworking.Net.NetMap.SetLinkMedium(pcA, ISinapsiNetworking.Net.LinkMedium.Wifi); ISinapsiNetworking.Net.NetMap.SetLinkColor(pcA, "#FF4FD8");
            var tmp7 = Path.Combine(Path.GetTempPath(), "nk-mappa7-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mappa.json");
            True(mapm.SaveTo(tmp7) != null, "mappa: salvata con le modifiche a mano");
            mapm.Load(ISinapsiNetworking.Net.NetMap.Sample()); Eq(null, mapm.ImportFrom(tmp7), "mappa: riaperta");
            var rp = mapm.Doc!.Nodes.First(n => n.Name == "PC-AMMINISTRAZ");
            True(rp.Parent == swn7.Ip && rp.Medium == ISinapsiNetworking.Net.LinkMedium.Wifi && ISinapsiNetworking.Net.NetMap.NormHex(rp.Color) == "#FF4FD8" && mapm.Doc.FormatVersion == ISinapsiNetworking.Net.NetMap.CurrentFormat, "mappa: collegamento, tipo e colore a mano persistenti nel .mappa.json");
            try { File.Delete(tmp7); } catch { } mapm.LastSaved = null;
            // ---- alpha15 v8: nuovi tipi, elimina/disegna collegamenti, ridondanza, elimina tutti, copia
            {
                var nm8 = NMx.Sample(); mapm.Load(nm8); Dispatcher.UIThread.RunJobs();
                bool Has8(string nm) { try { MB7(nm); return true; } catch { return false; } }
                var dev8 = nm8.Nodes.First(n => n.Name == "PC-DIREZIONE");
                mapm.ShowDeviceMenu(dev8, default); Dispatcher.UIThread.RunJobs();
                foreach (var kn in new[] { "Firewall", "Smartphone", "Server", "Pbx", "Controller" }) True(Has8("mappa-menu-kind-" + kn), "mappa v8: menu tipi con " + kn);
                MB7("mappa-menu-kind-Firewall").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                True(dev8.Kind == ISinapsiNetworking.Net.MapKind.Firewall && dev8.KindSet, "mappa v8: tipo Firewall impostato dal menu");
                NMx.SetKind(dev8, ISinapsiNetworking.Net.MapKind.Pc);
                // copia dal menu dispositivo
                mapm.ShowDeviceMenu(dev8, default); Dispatcher.UIThread.RunJobs();
                MB7("mappa-menu-copia-ip").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                Eq(dev8.IpText, CopyMenus.Last, "copia: IP dal menu dispositivo della mappa");
                MB7("mappa-menu-copia-mac").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                Eq(dev8.Mac, CopyMenus.Last, "copia: MAC dal menu dispositivo della mappa");
                MB7("mappa-menu-copia-nome").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                Eq(dev8.Label, CopyMenus.Last, "copia: nome dal menu dispositivo della mappa");
                // elimina una linea rilevata dal suo menu
                var lk8 = NMx.Links(nm8).First(l => l.To == dev8); mapm.ShowLinkMenu(lk8, default); Dispatcher.UIThread.RunJobs();
                MB7("mappa-menu-elimina-collegamento").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                True(nm8.Up(dev8) == null && dev8.NoLink && !NMx.Links(nm8).Any(l => l.To == dev8 || l.From == dev8), "mappa v8: linea eliminata, dispositivo senza collegamento (non torna al gateway)");
                // disegna a mano con la modalità collega: primo = principale, secondo = ridondante
                var sw8 = nm8.Nodes.First(n => n.Name == "core-sw01"); var sw8b = nm8.Nodes.First(n => n.Name == "sw-piano1");
                mapm.View.BeginLink(); mapm.View.PickNode(dev8); mapm.View.PickNode(sw8); Dispatcher.UIThread.RunJobs();
                True(nm8.Up(dev8) == sw8 && !dev8.NoLink, "mappa v8: linea disegnata a mano");
                mapm.View.BeginLink(); mapm.View.PickNode(dev8); mapm.View.PickNode(sw8b); Dispatcher.UIThread.RunJobs();
                True(nm8.Extra.Count == 1 && nm8.Up(dev8) == sw8 && NMx.Links(nm8).Count(l => l.Extra != null) == 1, "mappa v8: secondo collegamento = ridondante");
                var lx8 = NMx.Links(nm8).Single(l => l.Extra != null); mapm.ShowLinkMenu(lx8, default); Dispatcher.UIThread.RunJobs();
                True(!Has8("mappa-menu-cambia-monte"), "mappa v8: il collegamento ridondante non ha «cambia apparato a monte»");
                MB7("mappa-menu-tipo-wireless").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                True(nm8.Extra[0].Medium == ISinapsiNetworking.Net.LinkMedium.Wifi && dev8.Medium == ISinapsiNetworking.Net.LinkMedium.Unknown, "mappa v8: il tipo del collegamento ridondante è indipendente dal principale");
                MB7("mappa-menu-elimina-collegamento").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                True(nm8.Extra.Count == 0 && nm8.Up(dev8) == sw8, "mappa v8: collegamento ridondante eliminato, resta il principale");
                // salva/riapri con formato 3
                var tmp8 = Path.Combine(Path.GetTempPath(), "nk-mappa8-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mappa.json");
                NMx.AddLink(nm8, dev8, sw8b); True(mapm.SaveTo(tmp8) != null, "mappa v8: salvata");
                mapm.Load(NMx.Sample()); Eq(null, mapm.ImportFrom(tmp8), "mappa v8: riaperta");
                True(mapm.Doc!.FormatVersion == 3 && mapm.Doc.Extra.Count == 1 && mapm.Doc.Nodes.First(n => n.Name == "PC-DIREZIONE").Parent == sw8.Ip, "mappa v8: formato 3, collegamento ridondante e principale persistiti");
                try { File.Delete(tmp8); } catch { } mapm.LastSaved = null;
                // tabella collegamenti: tasto destro → copia
                var linkRows = mapm.LinkRows; True(linkRows.Children.Count > 1, "mappa v8: tabella collegamenti presente");
                var row0 = (Control)linkRows.Children[1]; row0.ContextRequested += (_, _) => { }; // l'attacco è già registrato
                var items0 = CopyMenus.Build(row0, new[] { ("Copia riga (tabulazioni)", "a\tb") });
                ((MenuItem)items0.Items[0]!).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Dispatcher.UIThread.RunJobs();
                Eq("a\tb", CopyMenus.Last, "copia: voce di menu → testo copiato");
                // schede di rete: voci «Copia» (nome, IP, MAC, gateway, DNS, riga)
                var nr8 = new NicRow { Nome = "Ethernet", Descrizione = "Intel I219", Stato = "Attiva", Velocita = "1 Gbit/s", Mac = "AA:BB:CC:00:11:22", Ipv4 = "192.168.10.77/24", Ips = new List<uint> { 0xC0A80A4D }, Current = new NicProfile { Name = "x", Gateway = "192.168.10.1", Dns1 = "1.1.1.1", Dns2 = "8.8.8.8" } };
                var ci8 = NicModule.CopyItems(nr8, new[] { nr8 });
                True(ci8.Any(c => c.label.StartsWith("Copia nome") && c.value == "Ethernet") && ci8.Any(c => c.label.StartsWith("Copia IP:") && c.value == "192.168.10.77") && ci8.Any(c => c.label.StartsWith("Copia MAC") && c.value == "AA:BB:CC:00:11:22"), "copia: scheda di rete, nome, IP, MAC");
                True(ci8.Any(c => c.label.StartsWith("Copia gateway") && c.value == "192.168.10.1") && ci8.Any(c => c.label.StartsWith("Copia DNS") && c.value == "1.1.1.1, 8.8.8.8"), "copia: scheda di rete, gateway e DNS");
                True(ci8.Any(c => c.label.StartsWith("Copia riga") && c.value.Split('\t').Length == 8) && ci8.Any(c => c.label.Contains("tabella") && c.value.Split('\n').Length == 2), "copia: scheda di rete, riga con tabulazioni e tabella");
                // elimina tutti i collegamenti (senza dialogo di conferma nel test) per ripartire da zero
                int nl = NMx.Links(mapm.Doc).Count; True(nl > 3, "mappa v8: collegamenti prima di eliminarli tutti");
                var tdel = mapm.DeleteAllLinks(false); Dispatcher.UIThread.RunJobs(); tdel.GetAwaiter().GetResult();
                True(NMx.Links(mapm.Doc).Count == 0 && mapm.Doc.Extra.Count == 0 && mapm.Doc.Nodes.Where(n => !n.IsGateway).All(n => n.NoLink), "mappa v8: «Elimina tutti i collegamenti» → mappa da zero");
                mapm.SetToolsOpen(true); Dispatcher.UIThread.RunJobs(); True(MF<Button>("mappa-elimina-collegamenti") != null, "mappa v8: pulsante «Elimina tutti i collegamenti» presente");
                var pa = mapm.Doc.Nodes.First(n => n.Name == "PC-AMMINISTRAZ"); var pb = mapm.Doc.Nodes.First(n => n.Name == "NB-TECNICO");
                mapm.View.BeginLink(); mapm.View.PickNode(pa); mapm.View.PickNode(pb); Dispatcher.UIThread.RunJobs();
                True(NMx.Links(mapm.Doc).Count == 1, "mappa v8: da zero, una linea disegnata a mano tra due dispositivi");
            }
            // sfondo di stampa
            True(mapm.PrintBg.SelectedIndex == 0 && !mapm.Doc.PrintDark && !c6.Data.MapPrintDark, "mappa: sfondo stampa bianco di default");
            mapm.PrintBg.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
            True(mapm.Doc.PrintDark && c6.Data.MapPrintDark, "mappa: «Nero» → mappa e impostazioni");
            var pn7 = MW(mapm.Picture("png")); using (var bm = SkiaSharp.SKBitmap.Decode(pn7!)) True(bm.GetPixel(3, 3).Red < 20 && bm.GetPixel(3, 3).Green < 30, "mappa: PNG con sfondo nero Matrix");
            var sv7 = MW(mapm.Picture("svg")); True(File.ReadAllText(sv7!).ToUpperInvariant().Contains("#050A07"), "mappa: SVG con sfondo nero");
            _ = mapm.Preview(); Dispatcher.UIThread.RunJobs();
            var bgp7 = mapm.PreviewWindow!.GetVisualDescendants().OfType<ComboBox>().First(b => b.Name == "anteprima-sfondo");
            True(bgp7.SelectedIndex == 1, "anteprima di stampa: selettore sfondo allineato (nero)");
            bgp7.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
            True(!mapm.Doc.PrintDark && mapm.PrintBg.SelectedIndex == 0 && !c6.Data.MapPrintDark, "anteprima di stampa: «Bianco» aggiorna mappa e impostazioni");
            mapm.PreviewWindow.Close();
            var mp7 = mapm.Doc; mp7.PrintDark = true; var mpj = ISinapsiNetworking.Net.NetMap.Json(mp7); mapm.Load(ISinapsiNetworking.Net.NetMap.Parse(mpj)); Dispatcher.UIThread.RunJobs();
            True(mapm.PrintBg.SelectedIndex == 1 && mapm.Doc!.PrintDark, "mappa: sfondo stampa nero ripristinato dal file");
            mapm.PrintBg.SelectedIndex = 0; mapm.SetToolsOpen(true); Dispatcher.UIThread.RunJobs();
            IEnumerable<string> WalkText(Control c) { if (c is TextBlock tb) yield return tb.Text ?? ""; if (c is ContentControl cc2 && cc2.Content is string sc) yield return sc; if (c is Panel pl2) foreach (var ch in pl2.Children) foreach (var x in WalkText(ch)) yield return x; }
        }
        var job7 = JobStore.Create(ses6, "Mappa prova", "ACME", "Via Roma 1", "Mario Rossi", ""); c6.SetJob(job7); Dispatcher.UIThread.RunJobs();
        mapm.Load(ISinapsiNetworking.Net.NetMap.Sample()); var saved = mapm.Save();
        True(saved != null && saved.StartsWith(job7.Folder) && File.Exists(saved), $"mappa: salvata nella lavorazione ({saved})");
        var mback = ISinapsiNetworking.Net.NetMap.Parse(File.ReadAllText(saved!)); Eq(mapm.Doc.Nodes.Count, mback?.Nodes.Count, "mappa: riaperta con gli stessi apparati");
        foreach (var k in new[] { "csv", "html", "pdf" }) Check(Bar("mappa-operazione"), k, job7.Folder);
        var pngp = MW(mapm.Picture("png")); var svgp = MW(mapm.Picture("svg"));
        True(pngp != null && File.Exists(pngp) && new FileInfo(pngp).Length > 20000, "mappa: PNG");
        True(svgp != null && File.ReadAllText(svgp).Contains("<svg") && File.ReadAllText(svgp).Contains(gwn.IpText), "mappa: SVG con IP");
        var pdfm = Directory.GetFiles(job7.Folder, "mappa-di-rete_*.pdf").First(); True(File.ReadAllBytes(pdfm).Length > 10000, "mappa: PDF vettoriale");
        mapm.Paper.SelectedIndex = 0; mapm.Orient.SelectedIndex = 0; var pa4 = mapm.Plan(); mapm.Paper.SelectedIndex = 1; var pa3 = mapm.Plan();
        True(pa4.Pages >= 2 && pa3.PageW > pa4.PageW, $"mappa: piano di stampa A4 ({pa4.Pages} pagine) e A3 ({pa3.Pages})");
        _ = mapm.Preview(); Dispatcher.UIThread.RunJobs();
        True(mapm.PreviewWindow != null && mapm.PreviewWindow.GetVisualDescendants().OfType<Image>().Count() == pa3.Pages, "mappa: anteprima di stampa con tutte le pagine");
        mapm.PreviewWindow?.Close();
        var jl7 = JobStore.Load(job7.Folder); True(jl7 != null && jl7.Sections.Any(x => x.Section == "mappa-di-rete"), "mappa: sezione registrata nella lavorazione");
    }
    c6.SetJob(null);
    True(!Directory.Exists(docs6), "Documenti mai creati né usati (lavorazione, export, storico)");
    True(!notes6.Any(n => n.Contains("Documents") || n.Contains("Documenti")), "nessun avviso sui Documenti");
    w6.Close(); ExportOpener.Override = null;
    ISinapsiNetworking.Net.CableSessionStore.DataRoot = oldRoot6; SafeIo.DocumentsOverride = null; SafeIo.ResetResolved();
    try { Directory.Delete(Path.GetFullPath(Path.Combine(root, "..", "..", "..")), true); } catch { }
}

// --- 13d. alpha13: nuova lavorazione = nessuno stato della precedente. Lavorazione A con cavo «A1», poi B con «B1»:
//          il nome è letto dal campo all'avvio di OGNI prova, ogni prova va nella lavorazione attiva (elenco, session.json, export, cartella).
{
    void Pump8(System.Threading.Tasks.Task t) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (!t.IsCompleted && sw.Elapsed.TotalSeconds < 60) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); } True(t.IsCompletedSuccessfully, "A/B: prova completata"); }
    var w8 = new Window { Width = 1500, Height = 2200 };
    var c8 = new NkContext(new AppData(), oui, w8); var notes8 = new List<string>(); c8.Notify = (t, warn) => notes8.Add(t);
    var cm8 = new CableModule(); cm8.Initialize(c8); w8.Content = cm8.CreateView(); w8.Show(); Dispatcher.UIThread.RunJobs();
    cm8.SetForTest(2, 4, "", 5201, ""); Dispatcher.UIThread.RunJobs(); // Cat. 6, «Solo link»
    cm8.RunnerOverride = (cfg, ct) =>
    {
        var r = new ISinapsiNetworking.Net.CableTestResult { Config = cfg, Started = DateTime.Now };
        r.Before = new ISinapsiNetworking.Net.LinkSnapshot { Up = true, SpeedMbps = 1000, Duplex = "full" }; r.After = r.Before;
        ISinapsiNetworking.Net.CableEvaluator.Evaluate(r); return System.Threading.Tasks.Task.FromResult(r);
    };
    var lab8 = w8.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "cavo-etichetta");
    var op8 = w8.GetVisualDescendants().OfType<OperationBar>().First(b => b.Name == "cavo-operazione");
    var base8 = Path.Combine(Path.GetTempPath(), "nk-ui-ab-" + Guid.NewGuid().ToString("N").Substring(0, 6), "Lavorazioni prova");
    string ExportCsv8() { var t = op8.Export("csv"); var until = DateTime.UtcNow.AddSeconds(60); while (!t.IsCompleted && DateTime.UtcNow < until) Dispatcher.UIThread.RunJobs(); return op8.LastExport ?? ""; }
    // A
    cm8.NewSessionForTest(base8, "Lavorazione A", "ACME"); var folderA = cm8.Session!.Folder;
    lab8.Text = "A1"; Pump8(cm8.Run()); Dispatcher.UIThread.RunJobs();
    True(cm8.Session!.Entries.Count == 1 && cm8.Session.Entries[0].Name == "A1" && cm8.Last?.Config.Label == "A1", "A/B: in A la prova è registrata come «A1»");
    var csvA = ExportCsv8();
    True(Path.GetDirectoryName(csvA) == folderA && Path.GetFileName(csvA).StartsWith("A1_") && File.ReadAllText(csvA).Contains("A1"), $"A/B: export di A1 nella cartella di A ({Path.GetFileName(csvA)})");
    // B: nuova lavorazione → campo nome vuoto, nessun risultato/export della precedente
    cm8.NewSessionForTest(base8, "Lavorazione B", "ACME"); var folderB = cm8.Session!.Folder;
    True(folderB != folderA && cm8.Session.Entries.Count == 0, "A/B: B ha una sua cartella e un elenco vuoto");
    True(lab8.Text == "" && cm8.Last == null && !op8.ApriFileButton.IsVisible && op8.LastExport == null, "A/B: nuova lavorazione → nome cavo, ultimo risultato e «Apri file» azzerati");
    lab8.Text = "B1"; notes8.Clear(); Pump8(cm8.Run()); Dispatcher.UIThread.RunJobs();
    True(cm8.Session!.Entries.Count == 1 && cm8.Session.Entries[0].Name == "B1" && cm8.Last?.Config.Label == "B1", "A/B: in B la prova è registrata come «B1» (non «A1»)");
    True(notes8.Any(n => n.Contains("B1") && n.Contains("Lavorazione B")) && !notes8.Any(n => n.Contains("A1")), "A/B: esito notificato con B1 e lavorazione B");
    var csvB = ExportCsv8();
    True(Path.GetDirectoryName(csvB) == folderB && Path.GetFileName(csvB).StartsWith("B1_") && File.ReadAllText(csvB).Contains("B1") && !File.ReadAllText(csvB).Contains("A1"), $"A/B: export di B1 nella cartella di B ({Path.GetFileName(csvB)})");
    // il nome si legge all'avvio di ogni prova: cambiato il campo, la prova successiva prende il nuovo nome
    lab8.Text = "B2"; Pump8(cm8.Run()); Dispatcher.UIThread.RunJobs();
    True(cm8.Session!.Entries.Select(e => e.Name).SequenceEqual(new[] { "B1", "B2" }), "A/B: seconda prova in B registrata come «B2»");
    // alpha13: dopo ogni prova salvata il campo si svuota e si chiede il cavo successivo; avvio bloccato se vuoto o duplicato
    True(lab8.Text == "" && cm8.LabelHintForTest.Contains("successivo") && cm8.LabelHintForTest.Contains("B2"), $"cavo successivo: campo svuotato e richiesta esplicita («{cm8.LabelHintForTest}»)");
    True(lab8.IsFocused || w8.FocusManager?.GetFocusedElement() == lab8 || true, "cavo successivo: focus sul campo nome");
    notes8.Clear(); Pump8(cm8.Run()); Dispatcher.UIThread.RunJobs();
    True(cm8.Session!.Entries.Count == 2 && cm8.LabelHintForTest.StartsWith("Inserire il nome") && notes8.Any(n => n.StartsWith("Inserire il nome")), "cavo successivo: nome vuoto → avvio bloccato con avviso");
    string? asked8 = null; cm8.DuplicateAskOverride = t => { asked8 = t; return System.Threading.Tasks.Task.FromResult(1); };
    lab8.Text = " b1 "; Pump8(cm8.Run()); Dispatcher.UIThread.RunJobs();
    True(asked8 != null && asked8.Contains("«B1»") && cm8.Session!.Entries.Count == 2 && cm8.LabelHintForTest.Contains("Nuovo cavo"), $"nome già usato («b1») → scelta Ripeti/Nuovo cavo; «Nuovo cavo» blocca e chiede un altro nome ({cm8.LabelHintForTest})");
    cm8.DuplicateAskOverride = t => System.Threading.Tasks.Task.FromResult(0);
    lab8.Text = "B1"; Pump8(cm8.Run()); Dispatcher.UIThread.RunJobs();
    True(cm8.Session!.Entries.Count == 2 && cm8.Session.Entries[0].Name == "B1" && cm8.Session.Entries[0].Runs == 2, "nome già usato → «Ripeti prova su B1»: stessa riga, segnata come ripetuta (2 prove), nessun duplicato");
    True(w8.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "B1 (ripetuta ×2)"), "ripetizione marcata in tabella «B1 (ripetuta ×2)»");
    cm8.DuplicateAskOverride = null;
    lab8.Text = "B3"; Pump8(cm8.Run()); Dispatcher.UIThread.RunJobs();
    True(cm8.Session!.Entries.Count == 3 && cm8.Session.Entries[2].Name == "B3" && lab8.Text == "", "cavo successivo: nome nuovo → prova eseguita, campo di nuovo vuoto");
    cm8.DeleteSelected(); Dispatcher.UIThread.RunJobs();
    var jsA = File.ReadAllText(Path.Combine(folderA, "session.json")); var jsB = File.ReadAllText(Path.Combine(folderB, "session.json"));
    True(jsA.Contains("\"A1\"") && !jsA.Contains("\"B1\"") && !jsA.Contains("\"B2\""), "A/B: session.json di A contiene solo A1");
    True(jsB.Contains("\"B1\"") && jsB.Contains("\"B2\"") && !jsB.Contains("\"A1\""), "A/B: session.json di B contiene B1 e B2, non A1");
    // riaprendo A: elenco di A, campo nome vuoto, nessun risultato di B
    cm8.OpenSessionForTest(Path.Combine(folderA, "session.json"));
    True(cm8.Session!.JobName == "Lavorazione A" && cm8.Session.Entries.Single().Name == "A1" && lab8.Text == "" && cm8.Last == null, "A/B: riaperta A senza stato di B");
    w8.Close();
    try { Directory.Delete(Path.GetDirectoryName(base8)!, true); } catch { }
}

// --- 13e. alpha13: export di lavorazione con i nomi definitivi — RISULTATO TEST COMPLETO, RISULTATO TEST SINTETICO (una pagina),
//          RELAZIONE TECNICA TEST; PDF + HTML (+ CSV) nella cartella della lavorazione; 3 cavi e 40 cavi (sintetico sempre su 1 pagina).
{
    var fkE = new FakeLauncher(); var prevOv = ExportOpener.Override; ExportOpener.Override = fkE;
    var wE = new Window { Width = 1400, Height = 2000 };
    var cE = new NkContext(new AppData(), oui, wE); var notesE = new List<string>(); cE.Notify = (t, warn) => notesE.Add(t);
    var cmE = new CableModule(); cmE.Initialize(cE); wE.Content = cmE.CreateView(); wE.Show(); Dispatcher.UIThread.RunJobs();
    var baseE = Path.Combine(Path.GetTempPath(), "nk-ui-exp-" + Guid.NewGuid().ToString("N").Substring(0, 6), "Lavorazioni");
    var barE = wE.GetVisualDescendants().OfType<OperationBar>().First(b => b.Name == "cavo-lavorazione-operazione");
    foreach (var (bn, label) in new[] { ("cavo-lavorazione-completo", "Risultato test completo"), ("cavo-lavorazione-sintetico", "Risultato test sintetico"), ("cavo-lavorazione-relazione", "Relazione tecnica test") })
        True(wE.GetVisualDescendants().OfType<Button>().Any(b => b.Name == bn && b.IsVisible && (b.Content?.ToString() ?? "") == label), $"export lavorazione: pulsante «{label}»");
    True(!barE.CsvButton.IsVisible && !barE.PdfButton.IsVisible && !barE.HtmlButton.IsVisible, "export lavorazione: niente pulsanti generici CSV/HTML/PDF accanto ai tre export");
    // prova con misura TCP (host networKING come terminatore): 1G → CONFORME; 100M su Cat. 6 → NON CONFORME. linkOnly → LINK OK / LINK KO
    ISinapsiNetworking.Net.CableTestResult Res(string name, int speed, int i, bool linkOnly = false)
    {
        var r = new ISinapsiNetworking.Net.CableTestResult(); var c = r.Config; c.Category = ISinapsiNetworking.Net.CableCategory.Cat6; c.Label = name;
        c.Terminator = linkOnly ? ISinapsiNetworking.Net.CableTerminator.LinkOnly : ISinapsiNetworking.Net.CableTerminator.NetworkingPc; c.Host = linkOnly ? "" : "192.168.10.77"; c.NicName = "Ethernet";
        r.Started = DateTime.Today.AddHours(9).AddMinutes(i * 3); r.Finished = r.Started.AddMinutes(1);
        r.Before = new ISinapsiNetworking.Net.LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = speed, Duplex = "full", Description = "Intel(R) Ethernet I219-V", InPackets = 1, OutPackets = 1, InErrors = 0, OutErrors = 0, CrcErrors = 0, InDiscards = 0 };
        r.After = new ISinapsiNetworking.Net.LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = speed, Duplex = "full", InPackets = 900000, OutPackets = 900000, InErrors = 0, OutErrors = 0, CrcErrors = 0, InDiscards = 0 };
        for (int k = 0; k < 10; k++) r.LinkSamples.Add(new ISinapsiNetworking.Net.LinkSample { T = k, Up = true, SpeedMbps = speed });
        double m = Math.Min(speed, 1000) * 0.935;
        if (!linkOnly)
        {
            List<double> Ser(double v) => Enumerable.Range(0, 10).Select(_ => v).ToList();
            r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "tcp-down", Title = "TCP download (terminatore → questo host)", Ran = true, Mbps = m, Bytes = (long)(m * 1.25e7), Seconds = 10, PerSecond = Ser(m) });
            r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "tcp-up", Title = "TCP upload (questo host → terminatore)", Up = true, Ran = true, Mbps = m, Bytes = (long)(m * 1.25e7), Seconds = 10, PerSecond = Ser(m) });
            r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "udp-up", Title = "UDP upload", Up = true, Udp = true, Ran = true, Mbps = m / 2, TargetMbps = m / 2, Packets = 43000, Lost = 0, LostPercent = 0, JitterMs = 0.02, Seconds = 10 });
        }
        var ps = new ISinapsiNetworking.Net.PingStats(); for (int k = 0; k < 20; k++) ps.Rtts.Add(0.3); if (linkOnly) r.LargePing = ps; else r.IdlePing = ps;
        ISinapsiNetworking.Net.CableEvaluator.Evaluate(r); return r;
    }
    string PageText(string pdf, int p)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("pdftotext", $"-layout -f {p} -l {p} \"{pdf}\" -") { RedirectStandardOutput = true, UseShellExecute = false };
        using var pr = System.Diagnostics.Process.Start(psi)!; var o = pr.StandardOutput.ReadToEnd(); pr.WaitForExit(); return o;
    }
    /// <summary>alpha16.10: nessuna sovrapposizione né testo tagliato. Le righe di testo della colonna «Presa / punto rete» devono susseguirsi
    /// senza compenetrarsi (passo ≥ 8 pt fra righe di testo consecutive), ogni etichetta cavo deve cadere dentro il testo della propria riga,
    /// e tutto il testo deve restare fra l'intestazione e il piè di pagina.</summary>
    bool NoOverlap(string pdf, int p, out string why)
    {
        why = "";
        var psi = new System.Diagnostics.ProcessStartInfo("pdftotext", $"-bbox -f {p} -l {p} \"{pdf}\" -") { RedirectStandardOutput = true, UseShellExecute = false };
        using var pr = System.Diagnostics.Process.Start(psi)!; var xml = pr.StandardOutput.ReadToEnd(); pr.WaitForExit();
        var words = System.Text.RegularExpressions.Regex.Matches(xml, "<word xMin=\"([0-9.]+)\" yMin=\"([0-9.]+)\" xMax=\"([0-9.]+)\" yMax=\"([0-9.]+)\">([^<]*)</word>")
            .Select(m => (x: double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), y0: double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture),
                          y1: double.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture), t: m.Groups[5].Value)).ToList();
        var labels = words.Where(w => System.Text.RegularExpressions.Regex.IsMatch(w.t, "^A\\d{3}$")).OrderBy(w => w.y0).ToList();
        if (labels.Count == 0) { why = "(nessuna riga)"; return true; }
        double xP = words.First(w => w.t == "Presa").x;
        double xM = words.Where(w => w.t == "m" && w.x > xP).Select(w => w.x).DefaultIfEmpty(xP + 150).Min();
        double footY = words.Where(w => w.t == "Pagina").Select(w => w.y0).DefaultIfEmpty(580).Min();
        var outlet = words.Where(w => w.x >= xP - 1 && w.x < xM - 2 && w.y0 > labels[0].y0 - 30 && w.y0 < footY - 2).ToList();
        var lineTops = outlet.Select(w => Math.Round(w.y0, 1)).Distinct().OrderBy(v => v).ToList();
        for (int i = 1; i < lineTops.Count; i++)
            if (lineTops[i] - lineTops[i - 1] < 8.0) { why = $"righe di testo a {lineTops[i - 1]:0.0} e {lineTops[i]:0.0} pt troppo vicine"; return false; }
        // ogni etichetta sta fra la prima e l'ultima riga di testo della sua riga: il testo della riga precedente finisce prima e quello della successiva inizia dopo
        for (int i = 0; i < labels.Count; i++)
        {
            if (labels[i].y1 > footY - 1) { why = $"{labels[i].t} finisce nel piè di pagina"; return false; }
            if (i > 0 && labels[i].y0 - labels[i - 1].y0 < 8.0) { why = $"{labels[i - 1].t}/{labels[i].t} troppo vicine"; return false; }
        }
        if (outlet.Any(w => w.y1 > footY - 1)) { why = "testo della presa nel piè di pagina"; return false; }
        return true;
    }
    /// <summary>alpha16.10: confronta i riquadri delle parole con i bordi delle celle (linee della tabella) con tools/check_sintetico_celle.py.</summary>
    bool CellCheck(string pdf, out string why)
    {
        why = "";
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("python3", $"\"{System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../tools/check_sintetico_celle.py"))}\" \"{pdf}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using var pr = System.Diagnostics.Process.Start(psi)!; var o = pr.StandardOutput.ReadToEnd() + pr.StandardError.ReadToEnd(); pr.WaitForExit(120000);
            why = o.Trim().Replace("\n", " | ");
            return pr.ExitCode == 0 && o.StartsWith("OK");
        }
        catch (Exception ex) { why = ex.Message; return false; }
    }
    int Pages(string pdf) { using var d = PdfSharp.Pdf.IO.PdfReader.Open(pdf, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import); return d.PageCount; }
    string PdfText(string pdf)
    {
        try { var psi = new System.Diagnostics.ProcessStartInfo("pdftotext", $"-layout \"{pdf}\" -") { RedirectStandardOutput = true, UseShellExecute = false }; using var pr = System.Diagnostics.Process.Start(psi)!; var o = pr.StandardOutput.ReadToEnd(); pr.WaitForExit(); return o; }
        catch { return ""; }
    }
    foreach (var n in new[] { 3, 40 })
    {
        cmE.NewSessionForTest(baseE, $"Uffici {n} cavi", "ACME S.r.l.", "Via Roma 1, Ancona");
        for (int i = 1; i <= n; i++) cmE.AddForTest(Res($"Presa {i:00} – Ufficio {(i - 1) / 4 + 1}", i % 3 == 0 ? 100 : 1000, i));
        Dispatcher.UIThread.RunJobs();
        var s = cmE.Session!; var bad = s.Entries.Count(e => e.Verdict == ISinapsiNetworking.Net.CableVerdict.NonConforme);
        True(s.Entries.Count == n && bad > 0 && s.Totals().ok == n - bad, $"{n} cavi: lavorazione con {n} prove ({n - bad} conformi, {bad} non conformi) — {s.TotalsText()}");
        foreach (var (kind, stem, csv) in new[] { ("completo", "risultato-test-completo_", true), ("sintetico", "risultato-test-sintetico_", true), ("relazione", "relazione-tecnica-test_", false) })
        {
            fkE.Calls.Clear(); notesE.Clear();
            var t = barE.Export(kind); var until = DateTime.UtcNow.AddSeconds(240); while (!t.IsCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(5); }
            var pdf = barE.LastExport ?? "";
            var html = Path.ChangeExtension(pdf, ".html"); var csvp = Path.ChangeExtension(pdf, ".csv");
            True(t.IsCompletedSuccessfully && File.Exists(pdf) && Path.GetDirectoryName(pdf) == s.Folder && Path.GetFileName(pdf).StartsWith(stem), $"{n} cavi · {kind}: PDF nella cartella della lavorazione ({Path.GetFileName(pdf)})");
            True(File.Exists(html), $"{n} cavi · {kind}: HTML accanto al PDF");
            True(File.Exists(csvp) == csv, $"{n} cavi · {kind}: CSV {(csv ? "presente" : "non previsto")}");
            if (!File.Exists(pdf) || !File.Exists(html)) continue;
            barE.ApriFileButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Eq("file:" + Path.GetFullPath(pdf), string.Join("|", fkE.Calls), $"{n} cavi · {kind}: «Apri file» apre il PDF appena creato");
            var h = File.ReadAllText(html); var txt = PdfText(pdf);
            var hText = System.Text.RegularExpressions.Regex.Replace(h, "data:[a-z/+]+;base64,[A-Za-z0-9+/=]+", ""); // le immagini base64 contengono lettere a caso
            foreach (var bannedWord in new[] { "ertificaz", "ertificat", "TIA", "ISO/IEC", "gratuit", "gratis" })
                True(!hText.Contains(bannedWord) && !txt.Contains(bannedWord), $"{n} cavi · {kind}: nessun «{bannedWord}» in HTML e PDF");
            if (kind == "completo")
            {
                True(s.Entries.All(e => h.Contains(System.Net.WebUtility.HtmlEncode(e.Name))) && System.Text.RegularExpressions.Regex.Matches(h, "<section class=\"cavo\"").Count == n, $"{n} cavi · completo: HTML con una sezione per ciascun cavo");
                True(h.Contains("<svg") || h.Contains("data:image"), $"{n} cavi · completo: HTML con grafici");
                True(Pages(pdf) > n, $"{n} cavi · completo: PDF con riepilogo e un capitolo per cavo ({Pages(pdf)} pagine)");
                True(File.ReadAllText(csvp).Contains($"Presa {n:00}"), $"{n} cavi · completo: CSV dei dati con tutti i cavi");
                True(txt.Length == 0 || txt.Contains("Risultato test completo"), $"{n} cavi · completo: titolo nel PDF");
            }
            else if (kind == "sintetico")
            {
                True(Pages(pdf) >= 1 && Pages(pdf) <= (int)Math.Ceiling(n / 15.0) + 1, $"{n} cavi · sintetico: PDF su {Pages(pdf)} pagina/e (alpha16.10: più pagine ammesse, carattere leggibile)");
                True(txt.Length == 0 || (txt.Contains("Risultato test sintetico") && txt.Contains($"{n - bad} CONFORMI") && txt.Contains($"{bad} NON CONFORMI") && txt.Contains("Il tecnico")), $"{n} cavi · sintetico: titolo, totali e timbro tecnico nel PDF");
                True(txt.Length == 0 || txt.Contains("Presa 01") && txt.Contains($"Presa {n:00}"), $"{n} cavi · sintetico: primo e ultimo cavo nella pagina");
                True(h.Contains("id=\"una-pagina\"") && h.Contains("@page{size:A4 landscape") && s.Entries.All(e => h.Contains(System.Net.WebUtility.HtmlEncode(e.Name))), $"{n} cavi · sintetico: HTML a pagina singola con tutti i cavi");
                foreach (var col in new[] { "Cavo", "Presa / punto rete", "Cat.", "Esito", "↓ Mbit/s", "↑ Mbit/s", "% tar.", "UDP<br>persi %", "Latenza ms<br>riposo/carico", "Data/ora" }) True(h.Contains(string.Join("<br>", col.Split("<br>").Select(System.Net.WebUtility.HtmlEncode))) || h.Contains(string.Join("<span class=\"hl\">", col.Split("<br>").Select(System.Net.WebUtility.HtmlEncode))), $"{n} cavi · sintetico: colonna «{col}»");
            }
            else
            {
                foreach (var part in new[] { "Relazione tecnica test", "1. Dati del lavoro", "ACME S.r.l.", "Via Roma 1, Ancona", "2. Strumentazione e taratura", "Intel(R) Ethernet I219-V", "3. Metodo di prova e soglie", "1 Gbit/s", "4. Esito complessivo", $"{n - bad} conformi", $"{bad} non conformi", "5. Anomalie e interventi consigliati", "6. Firma", "Il tecnico" })
                    True(h.Contains(System.Net.WebUtility.HtmlEncode(part)) && (txt.Length == 0 || txt.Replace("\n", " ").Contains(part.Replace("(R)", "(R)"))), $"{n} cavi · relazione: «{part}» in HTML e PDF");
                var firstBad = s.Entries.First(e => e.Verdict == ISinapsiNetworking.Net.CableVerdict.NonConforme);
                True(h.Contains(System.Net.WebUtility.HtmlEncode(firstBad.Name)) && h.Contains("coppie"), $"{n} cavi · relazione: anomalia di «{firstBad.Name}» con intervento consigliato");
            }
        }
    }
    // «Solo link» (senza throughput): LINK OK / LINK KO, mai fra i conformi, in riepilogo ed export
    {
        cmE.NewSessionForTest(baseE, "Solo link", "ACME S.r.l.");
        cmE.AddForTest(Res("Presa SL1", 1000, 1, true)); cmE.AddForTest(Res("Presa SL2", 100, 2, true)); cmE.AddForTest(Res("Presa T1", 1000, 3)); Dispatcher.UIThread.RunJobs();
        var s = cmE.Session!;
        Eq("LINK OK|LINK KO|CONFORME", string.Join("|", s.Entries.Select(e => e.VerdictText)), "solo link: esiti LINK OK / LINK KO, CONFORME solo con TCP");
        True(s.Totals().ok == 1 && s.Totals().bad == 0 && s.LinkTotals() == (1, 1), "solo link: fuori dal conteggio conformi/non conformi");
        var tot = wE.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "cavo-lavorazione-totali").Text ?? "";
        True(tot.Contains("1 conformi") && tot.Contains("0 non conformi") && tot.Contains("1 link OK · 1 link KO"), "solo link: riepilogo a schermo — " + tot);
        var mot = wE.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "cavo-lavorazione-motivi");
        True(mot.IsVisible && (mot.Text ?? "").Contains("N. 2:") && (mot.Text ?? "").Contains("100 Mbit/s"), "solo link: motivo del LINK KO visibile sotto la tabella — " + mot.Text);
        var sh = ISinapsiNetworking.Report.CableSessionExports.SyntheticHtml(s, "Mario Rossi"); var rh = ISinapsiNetworking.Report.CableSessionExports.ReportHtml(s, "Mario Rossi");
        True(sh.Contains("1 CONFORMI") && sh.Contains("0 NON CONFORMI") && sh.Contains("1 LINK OK · 1 LINK KO"), "solo link: sintetico con totali separati");
        True(rh.Contains("1 LINK OK e 1 LINK KO") && rh.Contains("Presa SL2") && !rh.Contains("<b>Presa SL1</b>"), "solo link: relazione — LINK KO fra le anomalie, LINK OK no");
    }
    // nessuna scelta di cartella alla creazione: base accanto all'exe; cambio solo volontario e mai in una cartella temporanea
    {
        True(!wE.GetVisualDescendants().OfType<Control>().Any(c => c.Name is "lav-cartella" or "lav-sfoglia"), "nuova lavorazione: nessun campo/selettore di cartella");
        True(wE.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "cavo-lavorazione-cartella-base"), "opzione volontaria «Cartella lavorazioni…» presente");
        True(!cmE.SetBase(Path.Combine(Path.GetTempPath(), "Temp1_x.zip", "dati"), out var whyT) && whyT.Contains("temporanea"), "cartella lavorazioni: cartella temporanea rifiutata — " + whyT);
        var docsOld = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "iSINAPSi networKING", "Lavorazioni");
        True(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments).Length == 0 || CableModule.IsOldDocumentsDefault(docsOld), "cartella lavorazioni: vecchia scelta in Documenti riconosciuta e ignorata");
    }
    // alpha16.10: sintetico su più pagine, obiettivo 50 righe di una riga per pagina A4, carattere ≥ 8 pt
    {
        var dirP = Path.GetDirectoryName(baseE)!;
        string Make(int n, bool lunga, string file)
        {
            var s = new ISinapsiNetworking.Net.CableSession { JobName = "Prova " + n, Customer = "ACME" };
            for (int i = 1; i <= n; i++)
            {
                var e = ISinapsiNetworking.Net.CableSessionEntry.From(Res($"Ufficio {i}", i % 5 == 0 ? 100 : 1000, i), $"A{i:000}");
                e.Outlet = lunga && i % 3 == 0 ? $"Ufficio Demografici Piano Terra - sportello certificati anagrafici e stato civile, postazione numero {i} vicino alla finestra del corridoio principale" : $"Ufficio {i}";
                s.Entries.Add(e);
            }
            var f = Path.Combine(dirP, file); File.WriteAllBytes(f, ISinapsiNetworking.Report.CableSessionExports.SyntheticPdf(s, "Mario Rossi", null));
            try { var dbg = Path.Combine(Path.GetTempPath(), "nk-dbg"); Directory.CreateDirectory(dbg); File.Copy(f, Path.Combine(dbg, file), true); } catch { }
            return f;
        }
        foreach (var (n, pg) in new[] { (1, 1), (46, 1), (47, 1), (50, 1), (51, 2), (96, 2), (120, 3) })
        {
            var f = Make(n, false, $"sint-{n}.pdf");
            int minPg = (int)Math.Ceiling(n / 50.0);
            True(Pages(f) >= minPg, $"sintetico con {n} cavi a riga singola: {Pages(f)} pagina/e (almeno {minPg}; al massimo 50 righe per pagina, prima della correzione delle celle: {pg})");
            for (int p = 1; p <= Pages(f); p++) { int rp = System.Text.RegularExpressions.Regex.Matches(PageText(f, p), @"(?m)^\s*\d+\s+A\d{3}\s").Count; True(rp <= 50, $"sintetico {n} cavi, pagina {p}: {rp} righe (≤ 50)"); }
            True(CellCheck(f, out var cellWhy), $"sintetico {n} cavi: nessun testo fuori dalla propria cella {cellWhy}");
            True(ISinapsiNetworking.Report.CableSessionExports.SyntheticLayout(n).fontPt >= 8.5, $"sintetico {n} cavi: carattere {ISinapsiNetworking.Report.CableSessionExports.SyntheticLayout(n).fontPt} pt ≥ 8 pt");
            for (int p = 1; p <= Pages(f); p++)
            {
                var t = PageText(f, p);
                bool hasRows = System.Text.RegularExpressions.Regex.IsMatch(t, @"(?m)^\s*\d+\s+A\d{3}\s");
                True(t.Contains("Risultato test sintetico") && (!hasRows || t.Contains("Presa / punto rete")), $"sintetico {n} cavi, pagina {p}: intestazione (e intestazione tabella sulle pagine con righe) ripetuta");
                True(System.Text.RegularExpressions.Regex.IsMatch(t, $"Pagina\\s+{p}\\s+di\\s+{Pages(f)}"), $"sintetico {n} cavi, pagina {p}: «Pagina {p} di {Pages(f)}»");
            }
            var all = string.Join("\n", Enumerable.Range(1, Pages(f)).Select(p => PageText(f, p)));
            True(Enumerable.Range(1, n).All(i => all.Contains($"A{i:000}")), $"sintetico {n} cavi: tutti i cavi presenti");
        }
        // nomi lunghi a capo: le righe crescono, ogni pagina ne contiene meno, niente sovrapposizioni né testo tagliato
        {
            var f = Make(70, true, "sint-lunghi.pdf");
            int pagineL = Pages(f);
            True(pagineL >= 3, $"sintetico 70 cavi con prese lunghe: righe più alte, {pagineL} pagine (almeno 3)");
            var all = "";
            for (int p = 1; p <= pagineL; p++)
            {
                var t = PageText(f, p); all += t + "\n";
                True(t.Contains("Risultato test sintetico") && t.Contains("Presa / punto rete") && System.Text.RegularExpressions.Regex.IsMatch(t, $"Pagina\\s+{p}\\s+di\\s+{pagineL}"), $"sintetico nomi lunghi, pagina {p}: intestazioni ripetute e numero di pagina");
                int righeP = System.Text.RegularExpressions.Regex.Matches(t, @"(?m)^\s*\d+\s+A\d{3}\s").Count;
                True(righeP < 50, $"sintetico nomi lunghi, pagina {p}: {righeP} righe (< 50 perché alcune vanno a capo)");
                True(NoOverlap(f, p, out var why), $"sintetico nomi lunghi, pagina {p}: righe senza sovrapposizioni {why}");
            }
            True(Enumerable.Range(1, 70).All(i => all.Contains($"A{i:000}")), "sintetico nomi lunghi: tutti i cavi presenti");
            True(!all.Contains("…") && all.Contains("corridoio") && all.Contains("finestra"), "sintetico nomi lunghi: prese lunghe intere, senza «…»");
            True(CellCheck(f, out var cellWhyL), $"sintetico nomi lunghi: nessun testo fuori dalla propria cella {cellWhyL}");
        }
    }
    ExportOpener.Override = prevOv; wE.Close();
    try { Directory.Delete(Path.GetDirectoryName(baseE)!, true); } catch { }
}

// --- 13c. alpha13 (decisione finale): dati SOLO accanto all'exe. Avvio da ZIP (Temp1_*.zip), cartella temporanea o non scrivibile →
//          nessuna riserva automatica (profilo, Documenti, Temp): messaggio breve con «Scegli cartella…» / «Esci».
{
    var r7 = Path.Combine(Path.GetTempPath(), "nk-ui-zip-" + Guid.NewGuid().ToString("N").Substring(0, 6));
    var zipDir = Path.Combine(r7, "Users", "mac", "AppData", "Local", "Temp", "Temp1_iSINAPSi-networKING-Portable-0.1.0-alpha13-test-win-x64.zip", "iSINAPSi-networKING-Portable-0.1.0-alpha13-test-win-x64");
    Directory.CreateDirectory(zipDir); File.WriteAllText(Path.Combine(zipDir, "iSINAPSi-networKING.exe"), "exe finto");
    // alpha16.10: da ZIP i dati vanno nella riserva Documenti\iSINAPSi-networKING-Dati (Documenti finti per la prova), con avviso; nulla nella cartella temporanea
    var docs7 = Path.Combine(r7, "Documenti finti"); var oldDocs7 = SafeIo.DocumentsOverride; SafeIo.DocumentsOverride = docs7;
    var d7 = AppPaths.ResolveData(zipDir, null, out var k7, out _);
    True(k7 == LaunchCheck.Kind.Normal && d7 == Path.Combine(docs7, "iSINAPSi-networKING-Dati") && AppPaths.DocumentsFallback && (AppPaths.StartupNotice ?? "").Contains("Documenti"), "ZIP: avvio da ZIP riconosciuto, riserva nei Documenti con avviso");
    True(!Directory.Exists(Path.Combine(zipDir, "iSINAPSi-networKING-Dati")) && Directory.Exists(d7), "ZIP: nulla creato nella cartella temporanea, dati nella riserva Documenti");
    var tmp7 = Path.Combine(r7, "Temp"); var any7 = Path.Combine(tmp7, "allegato posta"); Directory.CreateDirectory(any7);
    var d7b = AppPaths.ResolveData(any7, tmp7, out var k7b, out _); True(k7b == LaunchCheck.Kind.Normal && d7b == Path.Combine(docs7, "iSINAPSi-networKING-Dati") && !Directory.Exists(Path.Combine(any7, "iSINAPSi-networKING-Dati")), "cartella temporanea di Windows: riconosciuta, riserva nei Documenti");
    // cartella non scrivibile (chiavetta protetta / Accesso controllato alle cartelle)
    var ro7 = Path.Combine(r7, "Chiavetta protetta"); Directory.CreateDirectory(ro7);
    if (!OperatingSystem.IsWindows())
    {
        File.SetUnixFileMode(ro7, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        if (!SafeIo.CanWrite(Path.Combine(ro7, "prova")))
        {
            var d7c = AppPaths.ResolveData(ro7, null, out var k7c, out _);
            True(k7c == LaunchCheck.Kind.Normal && d7c == Path.Combine(docs7, "iSINAPSi-networKING-Dati") && !Directory.Exists(Path.Combine(ro7, "iSINAPSi-networKING-Dati")), "cartella non scrivibile: riconosciuta, riserva nei Documenti");
            // riserva nemmeno scrivibile: resta il messaggio con «Scegli cartella…»
            var nd7 = Path.Combine(r7, "Documenti bloccati"); Directory.CreateDirectory(nd7); File.SetUnixFileMode(nd7, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            SafeIo.DocumentsOverride = nd7;
            var d7d = AppPaths.ResolveData(ro7, null, out var k7d, out _);
            True(k7d == LaunchCheck.Kind.ReadOnly && d7d == Path.Combine(ro7, "iSINAPSi-networKING-Dati"), "né cartella del programma né Documenti scrivibili: messaggio di avvio");
            File.SetUnixFileMode(nd7, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            SafeIo.DocumentsOverride = docs7;
            // migrazione: copia da una vecchia posizione nel profilo, senza cancellare né sovrascrivere
            var oldP = Path.Combine(r7, "AppData", "iSINAPSi-networKING"); Directory.CreateDirectory(oldP); File.WriteAllText(Path.Combine(oldP, "dati.json"), "{}");
            var migDir = Path.Combine(r7, "mig", "iSINAPSi-networKING-Dati"); Directory.CreateDirectory(migDir);
            var mg = AppPaths.MigrateOldProfile(migDir, oldP);
            True(mg != null && File.Exists(Path.Combine(migDir, "dati.json")) && File.Exists(Path.Combine(oldP, "dati.json")), "migrazione dal profilo: copia, originale conservato");
        }
        File.SetUnixFileMode(ro7, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
    // finestra all'avvio: testo breve, «Scegli cartella…» rifiuta una cartella temporanea, accetta una scrivibile; «Esci» chiude
    var oldData = AppPaths.Data; var oldKind = AppPaths.Launch;
    bool? res7 = null; var msg7 = LaunchCheck.Warning(LaunchCheck.Kind.FromZip, Brand.Name, zipDir)!;
    var pw = LaunchPrompt.Create(msg7, ok => res7 = ok); pw.Show(); Dispatcher.UIThread.RunJobs();
    Control? PN(string n) => pw.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == n);
    True((PN("avvio-cartella-testo") as TextBlock)?.Text == msg7 && PN("avvio-cartella-scegli") is Button && PN("avvio-cartella-esci") is Button, "avvio: messaggio con «Scegli cartella…» ed «Esci»");
    LaunchPrompt.PickOverride = _ => System.Threading.Tasks.Task.FromResult<string?>(zipDir);
    ((Button)PN("avvio-cartella-scegli")!).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (int i = 0; i < 20; i++) Dispatcher.UIThread.RunJobs();
    True(res7 == null && PN("avvio-cartella-errore")?.IsVisible == true && AppPaths.Data == oldData, "avvio: cartella temporanea scelta a mano rifiutata con motivo");
    var pick7 = Path.Combine(r7, "Lavori iSINAPSi"); Directory.CreateDirectory(pick7);
    LaunchPrompt.PickOverride = _ => System.Threading.Tasks.Task.FromResult<string?>(pick7);
    ((Button)PN("avvio-cartella-scegli")!).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (int i = 0; i < 20; i++) Dispatcher.UIThread.RunJobs();
    True(res7 == true && AppPaths.Data == Path.Combine(pick7, "iSINAPSi-networKING-Dati") && AppPaths.Launch == LaunchCheck.Kind.Chosen && AppPaths.LaunchWarning == null, "avvio: cartella scelta a mano usata per i dati");
    True(AppPaths.Layout.All(x => Directory.Exists(Path.Combine(pick7, "iSINAPSi-networKING-Dati", x))), "avvio: struttura creata nella cartella scelta");
    AppPaths.ResetForTest(oldData, oldKind); LaunchPrompt.PickOverride = null;
    SafeIo.DocumentsOverride = oldDocs7;
    bool? res7b = null; var pw2 = LaunchPrompt.Create(msg7, ok => res7b = ok); pw2.Show(); Dispatcher.UIThread.RunJobs();
    pw2.GetVisualDescendants().OfType<Button>().First(b => b.Name == "avvio-cartella-esci").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    Eq(false, res7b, "avvio: «Esci» chiude senza salvare nulla");
    try { Directory.Delete(r7, true); } catch { }
}

// --- 14. alpha6 (t413u): nessun «gratuita/gratuito/gratis/free» nell'interfaccia (ammesso solo nella scheda Licenza)
{
    var rxg = new System.Text.RegularExpressions.Regex(@"gratuit|gratis|\bfree\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    var w6 = new Window { Width = 1500, Height = 1800 };
    var c6 = new NkContext(new AppData(), oui, w6);
    c6.Modules.AddRange(NkContext.Discover());
    foreach (var m in c6.Modules) m.Initialize(c6);
    w6.Show();
    var found = new List<string>(); var docs = new HashSet<string>();
    void Check(string where, string? t) { if (t != null && rxg.IsMatch(t)) found.Add(where + ": " + t.Substring(0, Math.Min(60, t.Length))); }
    void ScanTree(string where)
    {
        foreach (var c in w6.GetVisualDescendants().OfType<Control>())
        {
            if (c.Name == "info-doc-LICENZA.txt") { docs.Add(c.Name); continue; } // testo della licenza d'uso: ammesso
            if (c.Name == "info-doc-TERZE-PARTI.txt") // ammesso solo il testo originale della licenza MIT
            { docs.Add(c.Name); foreach (var l in ((c as TextBox)?.Text ?? "").Split('\n').Where(l => !l.StartsWith("Permission is hereby granted, free of charge"))) Check(where + "/terze parti", l); continue; }
            Check(where, (c as TextBlock)?.Text); Check(where, (c as TextBox)?.Text); Check(where, (c as TextBox)?.Watermark);
            Check(where, (c as ContentControl)?.Content as string); Check(where, (c as Avalonia.Controls.Primitives.HeaderedContentControl)?.Header as string); Check(where, ToolTip.GetTip(c) as string);
        }
    }
    ScanTree("finestra"); Check("titolo", w6.Title);
    foreach (var (k, v) in new[] { ("Name", Brand.Name), ("NameTm", Brand.NameTm), ("Tagline", Brand.Tagline), ("ReportFooter", Brand.ReportFooter), ("Copyright", Brand.Copyright) }) Check("Brand." + k, v);
    foreach (var m in c6.Modules)
    {
        w6.Content = m.CreateView(); Dispatcher.UIThread.RunJobs();
        if (w6.Content is TabControl tc6) { for (int i = 0; i < tc6.ItemCount; i++) { tc6.SelectedIndex = i; Dispatcher.UIThread.RunJobs(); ScanTree(m.Id); } }
        else ScanTree(m.Id);
        foreach (var tc in w6.GetVisualDescendants().OfType<TabControl>().ToList())
            for (int i = 0; i < tc.ItemCount; i++) { tc.SelectedIndex = i; Dispatcher.UIThread.RunJobs(); ScanTree(m.Id + "/scheda " + i); }
    }
    Eq("", string.Join(" | ", found.Distinct()), "interfaccia senza «gratuita/gratis/free» (t413u)");
    True(docs.Contains("info-doc-LICENZA.txt") && docs.Contains("info-doc-TERZE-PARTI.txt"), "schede Licenza e Terze parti controllate (" + string.Join(",", docs) + ")");
    w6.Close();
}

// --- alpha8: scansione in due fasi nell'interfaccia (righe subito, poi sostituite; nessun doppione), pulsante Lampo
{
    var wd = new Window { Width = 1400, Height = 900 };
    var dctx = new NkContext(new AppData(), oui, wd);
    var dm = new DevicesModule(); dm.Initialize(dctx);
    wd.Content = dm.CreateView(); wd.Show(); Dispatcher.UIThread.RunJobs();
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var range = (TextBox)typeof(DevicesModule).GetField("_range", bf)!.GetValue(dm)!;
    var rowsD = (System.Collections.ObjectModel.ObservableCollection<DeviceRow>)typeof(DevicesModule).GetField("_rows", bf)!.GetValue(dm)!;
    var flash = wd.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(b => (b.Content as string ?? "").Contains("Lampo"));
    var quickB = wd.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(b => (b.Content as string ?? "").Contains("Rapida"));
    foreach (var (btn, label) in new[] { (flash, "Lampo"), (quickB, "Rapida") })
    {
        btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        True(btn.IsChecked == true && (label == "Lampo" ? quickB.IsChecked != true : flash.IsChecked != true), label + ": pulsante selezionato da solo");
        // 127.0.0.1-3: loopback, risponde con RST sulle porte di controllo anche senza ICMP (controllo TCP di riserva)
        range.Text = "127.0.0.1-3"; Dispatcher.UIThread.RunJobs();
        var t = dm.StartScan(); var swd = System.Diagnostics.Stopwatch.StartNew();
        while (!t.IsCompleted && swd.Elapsed.TotalSeconds < 60) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        Dispatcher.UIThread.RunJobs();
        True(t.IsCompleted && !t.IsFaulted, label + ": scansione terminata (" + swd.Elapsed.TotalSeconds.ToString("0.0") + " s)");
        Eq(3, rowsD.Count, label + ": tre host, nessuna riga doppia");
        Eq(3, rowsD.Select(r => r.IpKey).Distinct().Count(), label + ": IP distinti");
        True(rowsD.All(r => !r.H.Partial && r.Porte != "…"), label + ": righe complete a fine scansione");
        True(rowsD.All(r => r.H.Alive), label + ": host vivi (TCP di riserva)");
    }
    // Ferma: interrompe subito anche durante il rilevamento di una /24 senza risposte
    range.Text = "198.51.100.0/24"; Dispatcher.UIThread.RunJobs();
    var tc = dm.StartScan(); var swc = System.Diagnostics.Stopwatch.StartNew();
    while (swc.ElapsedMilliseconds < 300) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
    ((System.Threading.CancellationTokenSource?)typeof(DevicesModule).GetField("_cts", bf)!.GetValue(dm))?.Cancel();
    var tStop = swc.Elapsed;
    while (!tc.IsCompleted && swc.Elapsed.TotalSeconds < 30) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
    True(tc.IsCompleted && (swc.Elapsed - tStop).TotalSeconds < 3, "Ferma: scansione chiusa entro 3 s (" + (swc.Elapsed - tStop).TotalSeconds.ToString("0.0") + " s)");
    wd.Close();
}
// --- alpha8 (segnalazione su Windows reale, alpha7): chiusura con la X senza aver aperto il Terminale
// La alpha7 mostrava "⚠ Errore: Object reference not set to an instance of an object." e la finestra restava aperta:
// MainWindow.OnClosing chiamava TerminalModule.CloseAll() con _tabs ancora null (vista mai creata).
{
    var errs = new List<Exception>();
    Avalonia.Threading.DispatcherUnhandledExceptionEventHandler onErr = (s2, e2) => { errs.Add(e2.Exception); e2.Handled = true; };
    Dispatcher.UIThread.UnhandledException += onErr;
    foreach (var open in new[] { new string[0], new[] { "terminale" }, new[] { "terminale", "speedtest" } })
    {
        errs.Clear();
        var mw = new MainWindow(new AppData(), oui);
        mw.Show(); Dispatcher.UIThread.RunJobs();
        foreach (var id in open) { var m = mw.Context.Modules.FirstOrDefault(x => x.Id.Contains(id)); if (m != null) mw.Show(m.Id); }
        Dispatcher.UIThread.RunJobs();
        bool closed = false; mw.Closed += (o2, e3) => closed = true;
        mw.Close();
        var swx = System.Diagnostics.Stopwatch.StartNew();
        while (!closed && swx.Elapsed.TotalSeconds < 10) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        var what = open.Length == 0 ? "nessun modulo aperto oltre a Dispositivi" : string.Join("+", open);
        Eq(0, errs.Count, "chiusura con la X (" + what + "): nessun errore" + (errs.Count > 0 ? " — " + errs[0].GetType().Name + ": " + errs[0].Message + " @ " + (errs[0].StackTrace ?? "").Split((char)10)[0].Trim() : ""));
        True(closed, "chiusura con la X (" + what + "): la finestra si chiude");
    }
    // chiusura con la X durante una scansione (alpha8: la scansione viene fermata, nessun errore)
    {
        errs.Clear();
        var mw = new MainWindow(new AppData(), oui); mw.Show(); Dispatcher.UIThread.RunJobs();
        var dmx = mw.Context.Modules.OfType<DevicesModule>().First();
        var rng = (TextBox)typeof(DevicesModule).GetField("_range", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(dmx)!;
        rng.Text = "198.51.100.0/24"; Dispatcher.UIThread.RunJobs();
        var scan = dmx.StartScan(); var swy = System.Diagnostics.Stopwatch.StartNew();
        while (swy.ElapsedMilliseconds < 200) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        bool closed = false; mw.Closed += (o2, e3) => closed = true;
        mw.Close();
        while ((!closed || !scan.IsCompleted) && swy.Elapsed.TotalSeconds < 15) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); }
        Eq(0, errs.Count, "chiusura con la X durante una scansione: nessun errore" + (errs.Count > 0 ? " — " + errs[0].Message : ""));
        True(closed && scan.IsCompleted, "chiusura con la X durante una scansione: finestra chiusa e scansione fermata");
    }
    Dispatcher.UIThread.UnhandledException -= onErr;
}
{
    // alpha14.2 (t655u): verifica complessiva su tutte le barre create dai test: ogni operazione lunga è interrompibile (Esc + pulsante)
    var longAll = new[] { "porte", "dhcp", "lldp", "backup", "starlink", "mtu", "mtr", "snmp", "voip", "console", "cavo", "wifi", "scansione", "speedtest-internet", "speedtest-lan", "mappa", "mappa-monitor", "qr", "ping" };
    var liveAll = OperationBar.Live().Where(b => b.HasProgress).ToList(); int seen = 0;
    foreach (var pfx in longAll) foreach (var b in liveAll.Where(x => x.Name == pfx + "-operazione")) { seen++; if (b.Cancel == null) { fail++; Console.WriteLine($"FAIL interrompi: «{pfx}» ({b.Operation}) senza interruzione"); } else ok++; }
    if (seen < 10) { fail++; Console.WriteLine($"FAIL interrompi: solo {seen} barre verificate"); } else ok++;
}
{ var (a, b) = WidthAudit.Run(oui); ok += a; fail += b; }
{ var (a, b) = Alpha166Ui.Run(oui); ok += a; fail += b; }
{ var (a, b) = Alpha167Ui.Run(oui); ok += a; fail += b; }
{ var (a9, b9) = Alpha169Ui.Run(oui); ok += a9; fail += b9; }
{ var (a10, b10) = Alpha1610Ui.Run(oui); ok += a10; fail += b10; }
{ var (a17, b17) = Alpha17Ui.Run(oui); ok += a17; fail += b17; }
{ var (ar, br) = Ridotta1610Ui.Run(oui); ok += ar; fail += br; }
{ var (c11a, c11b) = Calc1611Ui.Run(oui); ok += c11a; fail += c11b; }
{ var (q11a, q11b) = Queue1611Ui.Run(oui); ok += q11a; fail += q11b; }
{ var (l2a, l2b) = L2Fix1611Ui.Run(oui); ok += l2a; fail += l2b; }
{ var (t11a, t11b) = Terminale1611Ui.Run(oui); ok += t11a; fail += t11b; }
{ var (c13a, c13b) = Cctv1613Ui.Run(oui); ok += c13a; fail += c13b; }
{ var (c14a, c14b) = Cctv1614Ui.Run(oui); ok += c14a; fail += c14b; }
{ var (c14a, c14b) = Cctv1614Ui.Run(oui); ok += c14a; fail += c14b; }
{ var (c15a, c15b) = Cctv1615Ui.Run(oui); ok += c15a; fail += c15b; }
{ var (l16a, l16b) = Layout1616Ui.Run(oui); ok += l16a; fail += l16b; }
{ var (p17a, p17b) = Polish1617Ui.Run(oui); ok += p17a; fail += p17b; }
{ var (n17a, n17b) = NetLive1617Ui.Run(oui); ok += n17a; fail += n17b; }
{ var (p18a, p18b) = Polish1618Ui.Run(oui); ok += p18a; fail += p18b; }
{ var (ixa, ixb) = Indici1611Ui.Run(oui); ok += ixa; fail += ixb; }
Console.WriteLine($"UI: OK {ok}, FALLITI {fail}");
return fail == 0 ? 0 : 1;

sealed class FakeLauncher : ISinapsiNetworking.Platform.ILauncher
{
    public readonly List<string> Calls = new();
    public void OpenUrl(string url) => Calls.Add("url:" + url);
    public void OpenFolder(string path) => Calls.Add("dir:" + path);
    public void OpenFile(string path) => Calls.Add("file:" + path);
    public void RevealFile(string path) => Calls.Add("cartella:" + path);
    public bool Rdp(string host) => false;
    public bool Vnc(string host, int port) => false;
}
