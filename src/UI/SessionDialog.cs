// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.UI
{
    /// <summary>Creazione e modifica di una sessione. La password va solo nell'archivio credenziali del sistema, mai nel JSON.</summary>
    internal sealed class SessionDialog
    {
        internal static Window? LastForTest;
        /// <summary>Solo prove: risposta al nome della nuova chiave quando quello predefinito esiste già.</summary>
        internal static Func<string, Task<(bool ok, string value, bool save)>>? NamePromptOverride;
        /// <summary>Prove e immagini di esempio: porte finte al posto di quelle del sistema.</summary>
        internal static Func<IReadOnlyList<(string port, string description)>>? PortsOverride;
        public static async Task<bool> Edit(Window owner, SessionInfo s, IEnumerable<string> folders)
        {
            var os = Platform.PlatformServices.Current;
            var w = Dialogs.NewWindow(s.Name.Length == 0 ? "Nuova sessione" : "Sessione: " + s.Name);
            var name = Ui.Input(s.Name, 320);
            var folder = new AutoCompleteBox { Text = s.Folder, Width = 320, ItemsSource = folders.ToList(), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, Margin = new Thickness(0, 0, 8, 6), PlaceholderText = "es. Cliente Rossi/Sede Pescara" };
            var kind = Ui.Combo(160, new object[] { "SSH", "Seriale", "Telnet" }, (int)s.Kind); kind.Name = "sessione-tipo";
            var host = Ui.Input(s.Host, 220, "IP o nome");
            var port = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = Math.Max(1, s.Port), Width = 130, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            var user = Ui.Input(s.User, 180);
            var key = Ui.Input(s.KeyFile, 280, "vuoto = password");
            var pwd = new TextBox { Width = 220, PasswordChar = '●', Margin = new Thickness(0, 0, 8, 6) };
            var saved = false; try { saved = os.Credentials.Read(s.CredentialName) != null; } catch { }
            pwd.PlaceholderText = saved ? "già salvata: lasciare vuoto" : "facoltativa";
            var savePwd = Ui.Check("Salva in " + os.Credentials.BackendName, os.Credentials.IsAvailable);
            savePwd.IsEnabled = os.Credentials.IsAvailable;
            var keep = new NumericUpDown { Minimum = 0, Maximum = 3600, Value = s.KeepAliveSeconds, Width = 130, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            // alpha14: elenco VISIBILE delle porte rilevate (prima era un campo a completamento senza tendina), aggiornabile, più campo manuale
            var comList = new ComboBox { Name = "sessione-porte-com", Width = 420, Margin = new Thickness(0, 0, 8, 6), PlaceholderText = "porte COM rilevate" };
            var com = Ui.Input(s.ComPort, 140, OperatingSystem.IsWindows() ? "es. COM3" : "es. /dev/ttyUSB0"); com.Name = "sessione-porta";
            var comMsg = new TextBlock { Name = "sessione-porte-messaggio", TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 560, FontSize = Ui.Fs(12), Foreground = Ui.TextDim };
            bool firstLoad = true;
            void RefreshPorts()
            {
                IReadOnlyList<(string port, string description)> ports; try { ports = PortsOverride?.Invoke() ?? os.SerialPorts.List(); } catch { ports = Array.Empty<(string, string)>(); }
                comList.ItemsSource = ports.Select(p => SerialNames.Item(p.port, p.description)).ToList();
                var cur = (com.Text ?? "").Trim(); var idx = ports.ToList().FindIndex(p => string.Equals(p.port, cur, StringComparison.OrdinalIgnoreCase));
                // sessione nuova: preselezionata la prima porta rilevata (il valore predefinito COM1 spesso non esiste)
                comList.SelectedIndex = idx >= 0 ? idx : ((cur.Length == 0 || (firstLoad && s.Name.Length == 0)) && ports.Count > 0 ? 0 : -1);
                if (comList.SelectedItem is string it0) { com.Text = SerialNames.PortOf(it0); cur = com.Text; idx = comList.SelectedIndex; }
                firstLoad = false;
                comMsg.Text = ports.Count == 0 ? "Nessuna porta seriale rilevata. Collegare il cavo console (USB-seriale o USB console), attendere l'installazione del driver (FTDI, CH340, CP210x, PL2303) e premere «Aggiorna»; in Gestione dispositivi la porta compare sotto «Porte (COM e LPT)». Si può anche scrivere la porta a mano."
                    : $"{ports.Count} porte rilevate" + (cur.Length > 0 && idx < 0 ? $" · la porta salvata {cur} non è collegata ora" : "");
                comMsg.Foreground = ports.Count == 0 || (cur.Length > 0 && idx < 0) ? Ui.Warn : Ui.TextDim;
            }
            comList.SelectionChanged += (_, _) => { if (comList.SelectedItem is string it) com.Text = SerialNames.PortOf(it); };
            var refresh = Ui.Btn("Aggiorna", () => RefreshPorts()); refresh.Name = "sessione-porte-aggiorna";
            RefreshPorts();
            var preset = Ui.Combo(330, SerialPreset.All); preset.Name = "sessione-predefinito"; preset.SelectedIndex = -1; preset.PlaceholderText = "scegliere l'apparato…";
            var baudItems = SerialNames.Bauds.Select(x => x.ToString()).ToList(); if (!baudItems.Contains(s.Baud.ToString()) && s.Baud > 0) baudItems.Add(s.Baud.ToString());
            var baud = Ui.Combo(110, baudItems.Cast<object>(), Math.Max(0, baudItems.IndexOf((s.Baud > 0 ? s.Baud : 9600).ToString()))); baud.Name = "sessione-velocita";
            var bits = Ui.Combo(70, new object[] { "8", "7", "6", "5" }, Math.Max(0, new[] { 8, 7, 6, 5 }.ToList().IndexOf(s.DataBits)));
            var parities = new[] { "None", "Even", "Odd", "Mark", "Space" };
            var parity = Ui.Combo(100, parities, Math.Max(0, Array.IndexOf(parities, s.Parity)));
            var stops = new[] { "One", "OnePointFive", "Two" };
            var stop = Ui.Combo(130, stops, Math.Max(0, Array.IndexOf(stops, s.StopBits)));
            var flows = new[] { "None", "RTS/CTS", "XON/XOFF" };
            var flow = Ui.Combo(120, flows, Math.Max(0, Array.IndexOf(flows, s.Flow)));
            var nls = new[] { "CR", "LF", "CRLF" };
            var nl = Ui.Combo(90, nls, Math.Max(0, Array.IndexOf(nls, s.NewLine)));
            var encs = new[] { "utf-8", "iso-8859-1" };
            var enc = Ui.Combo(120, encs, Math.Max(0, Array.IndexOf(encs, s.Encoding)));
            var echo = Ui.Check("Eco locale", s.LocalEcho);
            var log = Ui.Check("Registro su file all'apertura", s.Log);
            var notes = Ui.Input(s.Notes, 320);

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(18) };
            var sshRows = new List<Control>(); var serialRows = new List<Control>(); var netRows = new List<Control>();
            int row = 0;
            void Add(List<Control>? g, string label, params Control[] cs)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var l = Ui.Label(label, true); Grid.SetRow(l, row); grid.Children.Add(l);
                var p = Ui.Row(cs); Grid.SetRow(p, row); Grid.SetColumn(p, 1); grid.Children.Add(p);
                g?.Add(l); g?.Add(p);
                row++;
            }
            Add(null, "Nome", name);
            Add(null, "Cartella (Cliente/Sito)", folder);
            Add(null, "Tipo", kind);
            Add(netRows, "Host / porta", host, port);
            Add(sshRows, "Utente", user);
            var err = new TextBlock { Foreground = Ui.Err, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 520 };
            var browse = Ui.Btn("Sfoglia...", async () =>
            {
                var types = SshKeyFile.PickerGroups().Select(g => new FilePickerFileType(g.name) { Patterns = g.patterns }).ToList();
                var files = await w.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Chiave privata (OpenSSH, PEM, PuTTY PPK v2/v3)", AllowMultiple = false, FileTypeFilter = types });
                if (files.Count > 0) key.Text = files[0].TryGetLocalPath() ?? "";
            });
            Add(sshRows, "Chiave privata", key, browse);
            // generatore di chiavi Ed25519 (SshKeys, senza passphrase)
            var pubBox = new TextBox { Name = "sessione-chiave-pubblica", IsReadOnly = true, AcceptsReturn = false, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Width = 560, FontFamily = Ui.Mono, FontSize = Ui.Fs(12), IsVisible = false, Margin = new Thickness(0, 0, 8, 6) };
            var pubHint = Ui.Label("Incollare questa riga nel file authorized_keys dell'utente sull'apparato (es. ~/.ssh/authorized_keys).", true);
            pubHint.Name = "sessione-chiave-nota"; pubHint.IsVisible = false; pubHint.MaxWidth = 560;
            void ShowPub()
            {
                var kp = (key.Text ?? "").Trim(); string line = "";
                try { if (kp.Length > 0 && System.IO.File.Exists(kp + ".pub")) line = System.IO.File.ReadAllText(kp + ".pub").Trim(); } catch { }
                pubBox.Text = line; pubBox.IsVisible = pubHint.IsVisible = line.Length > 0;
            }
            key.TextChanged += (_, _) => ShowPub();
            var gen = Ui.Btn("Genera chiave Ed25519…", async () =>
            {
                try
                {
                    var dir = ISinapsiNetworking.Net.SshKeys.Dir; var nm = ISinapsiNetworking.Net.SshKeys.DefaultName;
                    while (ISinapsiNetworking.Net.SshKeys.Exists(dir, nm))
                    {
                        var ask = NamePromptOverride != null ? await NamePromptOverride(nm) : await Dialogs.Prompt(w, "Nuova chiave SSH", "Esiste già una chiave «" + nm + "» in " + dir + ". Nome per la nuova chiave (non viene mai sovrascritto nulla):", false);
                        if (!ask.ok) return;
                        var cand = (ask.value ?? "").Trim();
                        if (!ISinapsiNetworking.Net.SshKeys.NameValid(cand)) { err.Text = "Nome non valido: lettere, cifre, punto, trattino, underscore."; nm = cand; continue; }
                        nm = cand; err.Text = "";
                    }
                    var path = ISinapsiNetworking.Net.SshKeys.CreateNamed(dir, nm);
                    key.Text = path; ShowPub(); err.Text = "";
                }
                catch (Exception ex) { err.Text = "Chiave non generata. " + ex.Message; }
            });
            gen.Name = "sessione-chiave-genera";
            ToolTip.SetTip(gen, "Genera una coppia Ed25519 senza passphrase in Dati\\Chiavi accanto all'exe (networking_ed25519; se esiste già chiede un altro nome, non sovrascrive mai) e la imposta come chiave di questa sessione.");
            var copyPub = Ui.Btn("Copia chiave pubblica", async () =>
            {
                if ((pubBox.Text ?? "").Length == 0) { err.Text = "Nessuna chiave pubblica: indicare una chiave con il file .pub accanto oppure generarla."; return; }
                await CopyMenus.Copy(pubBox, pubBox.Text!); err.Text = "";
            });
            copyPub.Name = "sessione-chiave-copia";
            Add(sshRows, "", gen, copyPub);
            Add(sshRows, "", pubBox);
            Add(sshRows, "", pubHint);
            var delPwd = Ui.Btn("Elimina password salvata", () => { os.Credentials.Delete(s.CredentialName); pwd.PlaceholderText = "facoltativa"; });
            delPwd.IsEnabled = saved;
            Add(sshRows, "Password / passphrase", pwd, delPwd);
            Add(sshRows, "", savePwd);
            Add(sshRows, "Keep-alive (s, 0 = no)", keep);
            var legacy = Ui.Check("Apparati vecchi (algoritmi deboli: SHA-1, CBC, 3DES)", s.LegacySsh);
            legacy.Name = "sessione-apparati-vecchi";
            ToolTip.SetTip(legacy, "Da usare solo se l'apparato non supporta algoritmi moderni. Di default sono disabilitati. La sessione mostra un avviso se viene negoziato un algoritmo debole o se manca lo strict kex.");
            var legacyNote = Ui.Label("Attenzione: «apparati vecchi» riammette algoritmi deboli (SHA-1, CBC, 3DES, Diffie-Hellman group1). Lasciare disattivato se possibile.", true);
            legacyNote.Foreground = Ui.Warn;
            Add(sshRows, "", legacy);
            Add(sshRows, "", legacyNote);
            Add(serialRows, "Porta seriale", comList, refresh);
            Add(serialRows, "Porta (manuale)", com);
            Add(serialRows, "", comMsg);
            var apply = Ui.Btn("Applica", () =>
            {
                if (!(preset.SelectedItem is SerialPreset p)) return;
                baud.SelectedIndex = Math.Max(0, baudItems.IndexOf(p.Baud.ToString())); bits.SelectedIndex = 0; parity.SelectedIndex = 0; stop.SelectedIndex = 0; flow.SelectedIndex = 0;
                if ((name.Text ?? "").Trim().Length == 0) name.Text = p.Name.Split('(')[0].Trim() + " console";
            });
            preset.SelectionChanged += (_, _) => { if (preset.SelectedItem is SerialPreset) apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); };
            Add(serialRows, "Predefinito produttore", preset, apply);
            Add(serialRows, "Velocità / bit / parità / stop", baud, bits, parity, stop);
            Add(serialRows, "Controllo di flusso", flow);
            Add(null, "Invio a capo / codifica", nl, enc, echo);
            Add(null, "", log);
            Add(null, "Note", notes);
            bool result = false;
            var ok = Ui.Btn("Salva", () =>
            {
                var k = (SessionKind)kind.SelectedIndex;
                var errors = new List<string>();
                var comPort = SerialNames.PortOf(com.Text ?? "");
                if ((name.Text ?? "").Trim().Length == 0) errors.Add("Nome mancante.");
                if (k != SessionKind.Serial && (host.Text ?? "").Trim().Length == 0) errors.Add("Host mancante.");
                if (k == SessionKind.Ssh && (user.Text ?? "").Trim().Length == 0) errors.Add("Utente SSH mancante.");
                if (k == SessionKind.Ssh && (key.Text ?? "").Trim().Length > 0 && !System.IO.File.Exists(key.Text!.Trim())) errors.Add("File della chiave privata non trovato.");
                if (k == SessionKind.Serial && comPort.Length == 0) errors.Add("Porta seriale mancante.");
                if (OperatingSystem.IsWindows() && k == SessionKind.Serial && !Regex.IsMatch(comPort, @"^COM\d+$", RegexOptions.IgnoreCase)) errors.Add("Porta COM non valida (es. COM3).");
                if (OperatingSystem.IsMacOS() && k == SessionKind.Serial && comPort.Length > 0 && !comPort.StartsWith("/dev/cu.") && !comPort.StartsWith("/dev/tty.")) errors.Add("Su macOS usare una porta /dev/cu.* (es. /dev/cu.usbserial).");
                if (!int.TryParse(baud.SelectedItem as string, out var b) || b < 50 || b > 4000000) errors.Add("Velocità non valida.");
                if (errors.Count > 0) { err.Text = string.Join("  ", errors); return; }
                s.Name = name.Text!.Trim(); s.Folder = (folder.Text ?? "").Trim().Trim('/'); s.Kind = k;
                s.Host = (host.Text ?? "").Trim(); s.Port = (int)(port.Value ?? 22); s.User = (user.Text ?? "").Trim(); s.KeyFile = (key.Text ?? "").Trim(); s.KeepAliveSeconds = (int)(keep.Value ?? 30);
                s.LegacySsh = k == SessionKind.Ssh && legacy.IsChecked == true;
                s.ComPort = OperatingSystem.IsWindows() ? comPort.ToUpperInvariant() : comPort; s.Baud = b; s.DataBits = int.Parse((string)bits.SelectedItem!);
                s.Parity = (string)parity.SelectedItem!; s.StopBits = (string)stop.SelectedItem!; s.Flow = (string)flow.SelectedItem!;
                s.NewLine = (string)nl.SelectedItem!; s.Encoding = (string)enc.SelectedItem!; s.LocalEcho = echo.IsChecked == true; s.Log = log.IsChecked == true; s.Notes = (notes.Text ?? "").Trim();
                if (k == SessionKind.Ssh && (pwd.Text ?? "").Length > 0 && savePwd.IsChecked == true)
                {
                    try { os.Credentials.Save(s.CredentialName, s.User, pwd.Text!); }
                    catch (Exception ex) { err.Text = "Impossibile salvare la password: " + ex.Message; return; }
                }
                pwd.Text = "";
                result = true; w.Close();
            }, true);
            ok.IsDefault = true;
            var cancel = Ui.Btn("Annulla", () => w.Close()); cancel.IsCancel = true;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var bottom = new StackPanel { Children = { err, Ui.Row(ok, cancel) }, Margin = new Thickness(0, 10, 0, 0) };
            Grid.SetRow(bottom, row); Grid.SetColumnSpan(bottom, 2); grid.Children.Add(bottom);

            void Vis()
            {
                var k = (SessionKind)kind.SelectedIndex;
                foreach (var c in sshRows) c.IsVisible = k == SessionKind.Ssh;
                foreach (var c in serialRows) c.IsVisible = k == SessionKind.Serial;
                foreach (var c in netRows) c.IsVisible = k != SessionKind.Serial;
            }
            kind.SelectionChanged += (o, e) =>
            {
                Vis();
                if (kind.SelectedIndex == 0 && port.Value == 23) port.Value = 22;
                if (kind.SelectedIndex == 2 && port.Value == 22) port.Value = 23;
            };
            Vis();
            w.Content = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
            LastForTest = w;
            await Dialogs.ShowWindow(w, owner);
            return result;
        }
    }
}
