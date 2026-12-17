// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System.Linq;
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using Renci.SshNet.Common;

namespace ISinapsiNetworking.UI
{
    /// <summary>Una scheda del terminale: barra comandi + TerminalView + trasporto (SSH/seriale/Telnet) + registro su file.</summary>
    internal sealed class TerminalTab : DockPanel
    {
        public SessionInfo Session { get; }
        public TerminalView Term { get; } = new TerminalView();
        public event Action<TerminalTab, string>? StatusChanged;
        private ITransport? _transport;
        private StreamWriter? _log;
        private readonly TextBlock _state = Ui.Label("Non connesso", true);
        private readonly CheckBox _logBox;
        private CancellationTokenSource? _cts;
        private static readonly Regex Ansi = new Regex(@"\x1b\[[0-9;?<>=]*[ -/]*[@-~]|\x1b\][^\a\x1b]*(\a|\x1b\\)|\x1b[()][0-9A-Za-z]|\x1b[78=>DEMc]", RegexOptions.Compiled);
        private Platform.ICredentialStore Creds => Platform.PlatformServices.Current.Credentials;

        private readonly OperationBar? _op;
        private DateTime _connectedAt = DateTime.Now;
        internal OperationBar? Operation => _op;

        public TerminalTab(SessionInfo s, NkContext? ctx = null)
        {
            Session = s;
            if (ctx != null)
                _op = new OperationBar(ctx, "sessione-" + string.Concat(s.Name.Where(char.IsLetterOrDigit)).ToLowerInvariant(), "sessione " + s.Name)
                {
                    Margin = new Thickness(6, 4, 6, 0),
                    Result = () =>
                    {
                        var lines = Term.AllText().Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).ToList();
                        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
                        if (lines.Count == 0) return null;
                        if (lines.Count > 20000) lines = lines.Skip(lines.Count - 20000).ToList();
                        return new Report.SimpleReport { Title = "Sessione " + s.Name, Subtitle = s.Describe() + " · " + _connectedAt.ToString("dd/MM/yyyy HH:mm"), Created = _connectedAt,
                            Rows = new List<(string, string)> { ("Sessione", s.Name), ("Collegamento", s.Describe()), ("Stato", Status) }, Details = lines,
                            Notes = "Trascrizione dello schermo e dello storico del terminale. Le password digitate non vengono mostrate dagli apparati e non sono registrate dall'app." };
                    },
                };
            var brk = Ui.Btn("Invia BREAK", () => { if (_transport is SerialTransport st) { st.SendBreak(); Term.WriteLocal("\r\n[BREAK inviato]\r\n"); } });
            brk.IsVisible = s.Kind == SessionKind.Serial;
            _logBox = Ui.Check("Registro su file", s.Log);
            _logBox.IsCheckedChanged += (o, e) => SetLogging(_logBox.IsChecked == true);
            var bar = Ui.Row(
                Ui.Btn("Riconnetti", () => _ = ConnectAsync()),
                Ui.Btn("Disconnetti", () => Disconnect("Disconnesso dall'utente.")),
                brk,
                Ui.Btn("Copia tutto", () => _ = TerminalView.SetClipboard(this, Term.AllText())),
                Ui.Btn("Pulisci", () => { Term.Screen.Scrollback.Clear(); Term.WriteLocal("\x1b[2J\x1b[H"); }),
                _logBox,
                Ui.Btn("Cartella registri", () => Platform.PlatformServices.Current.Launcher.OpenFolder(AppPaths.SessionLogs)),
                ExportBtn(ctx, "txt"), ExportBtn(ctx, "html"), ExportBtn(ctx, "pdf"),
                _state);
            bar.Margin = new Thickness(6, 6, 6, 0);
            SetDock(bar, Dock.Top);
            Children.Add(bar);
            if (_op != null) { SetDock(_op, Dock.Top); Children.Add(_op); }
            Children.Add(new Border { Child = Term, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), Margin = new Thickness(6) });

            Term.NewLine = s.NewLine switch { "LF" => "\n", "CRLF" => "\r\n", _ => "\r" };
            Term.LocalEcho = s.LocalEcho;
            Term.Encoding = s.Encoding == "iso-8859-1" ? Encoding.Latin1 : new UTF8Encoding(false);
            Term.Input += data => { try { _transport?.Write(data); } catch (Exception ex) { Dispatcher.UIThread.Post(() => Disconnect("Errore di scrittura: " + ex.Message)); } };
            Term.Resized += (c, r) => { try { _transport?.Resize(c, r); } catch { } };
            Term.TextReceived += t => { if (_log != null) try { _log.Write(Ansi.Replace(t, "").Replace("\r", "")); } catch { } };
            if (s.Log) SetLogging(true);
        }

        /// <summary>16.11 · idea 10: esportazione identica allo schermo (spaziatura fissa, nessuna riformattazione).</summary>
        private Control ExportBtn(NkContext? ctx, string kind)
        {
            var b = Ui.Btn("Esporta " + kind.ToUpperInvariant(), () => _ = ExportIdentical(ctx, kind)); b.Name = "term-esporta-" + kind; b.IsVisible = ctx != null;
            ToolTip.SetTip(b, "Salva la sessione così come appare nel terminale: carattere a spaziatura fissa, a capo e allineamenti originali.");
            return b;
        }
        internal async Task<string?> ExportIdentical(NkContext? ctx, string kind)
        {
            if (ctx == null) return null;
            var lines = Report.TermTranscript.Clean(Term.AllText());
            if (lines.Count > 20000) lines = lines.Skip(lines.Count - 20000).ToList();
            var header = Report.TermTranscript.Header(Session.Name, Session.Describe(), _connectedAt == default ? DateTime.Now : _connectedAt);
            try
            {
                var path = SafeIo.FreeFile(SafeIo.EnsureDir(ctx.ExportDir), "terminale-" + string.Concat(Session.Name.Where(char.IsLetterOrDigit)) + "_" + SafeIo.Stamp(DateTime.Now, true), "." + kind);
                if (kind == "txt") SafeIo.WriteAllText(path, Report.TermTranscript.Txt(lines, header), new UTF8Encoding(true));
                else if (kind == "html") SafeIo.WriteAllText(path, Report.TermTranscript.Html(lines, header), new UTF8Encoding(false));
                else { var bytes = await Task.Run(() => Report.TermTranscript.Pdf(lines, header)); SafeIo.WriteAllBytes(path, bytes); }
                FileLog.Write("Esportato " + path);
                ctx.Notify("Esportato " + kind.ToUpperInvariant() + ": " + path + " (non viene aperto automaticamente)", false);
                return path;
            }
            catch (Exception ex) { await Dialogs.Show(ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
        }

        public string Status { get; private set; } = "";

        private void SetState(string text, bool ok)
        {
            Status = text; _state.Text = text; _state.Foreground = ok ? Ui.Lime : Ui.TextDim;
            StatusChanged?.Invoke(this, text);
        }

        private void SetLogging(bool on)
        {
            if (on && _log == null)
            {
                string path;
                try
                {
                    path = SafeIo.FreeFile(SafeIo.EnsureDir(AppPaths.SessionLogs), $"{SafeIo.Stamp(DateTime.Now, true)}_{SafeIo.SafeName(Session.Name, 60, "sessione")}", ".log");
                    _log = new StreamWriter(path, true, new UTF8Encoding(false)) { AutoFlush = true };
                }
                catch (Exception ex) { _log = null; Term.WriteLocal("\r\n[registro della sessione non attivato: " + SafeIo.Describe(ex) + "]\r\n"); return; }
                if (ReportBranding.Active) _log.Write(ReportBranding.TextHeader("", "\n"));   // alpha16.7: intestazione personalizzata in testa al registro
                _log.WriteLine($"=== {Brand.Name} {Brand.Version} - {Session.Name} - {Session.Describe()} - {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
                Term.WriteLocal($"\r\n[registro: {path}]\r\n");
            }
            else if (!on && _log != null) { _log.Dispose(); _log = null; }
        }

        public async Task ConnectAsync()
        {
            Disconnect(null);
            _cts = new CancellationTokenSource();
            string? secret = null;
            var owner = Ui.Owner(this);
            try
            {
                if (Session.Kind == SessionKind.Ssh)
                {
                    try { secret = Creds.Read(Session.CredentialName); } catch { }
                    if (Session.KeyFile.Length > 0)
                    {
                        if (secret == null && SshKeyFile.LooksEncrypted(Session.KeyFile))
                        {
                            var (ok, v, save) = await Dialogs.Prompt(owner, "Passphrase della chiave SSH",
                                $"La chiave «{System.IO.Path.GetFileName(Session.KeyFile)}» è cifrata. Inserire la passphrase per {Session.User}@{Session.Host}.", true,
                                Creds.IsAvailable ? "Salva la passphrase in " + Creds.BackendName : null);
                            if (!ok) { SetState("Annullato", false); return; }
                            secret = v;
                            if (save) Creds.Save(Session.CredentialName, Session.User, secret);
                        }
                    }
                    else if (secret == null)
                    {
                        var (ok, v, save) = await Dialogs.Prompt(owner, "Password SSH", $"Password per {Session.User}@{Session.Host}", true,
                            Creds.IsAvailable ? "Salva in " + Creds.BackendName : null);
                        if (!ok) { SetState("Annullato", false); return; }
                        secret = v;
                        if (save) Creds.Save(Session.CredentialName, Session.User, secret);
                    }
                    _transport = new SshTransport(Session, secret, VerifyHostKey, AnswerKbdPrompts);
                }
                else if (Session.Kind == SessionKind.Serial) _transport = new SerialTransport(Session);
                else _transport = new TelnetTransport(Session);

                SetState("Connessione a " + Session.Describe() + "...", false);
                _connectedAt = DateTime.Now; _op?.Start("sessione " + Session.Describe() + " (durata fino alla disconnessione)", indeterminate: true);
                Term.WriteLocal($"\x1b[0m\r\n[{DateTime.Now:HH:mm:ss}] Connessione: {Session.Describe()}\r\n");
                if (Session.Kind == SessionKind.Telnet) Term.WriteLocal("\x1b[33m[Attenzione: Telnet non è cifrato, credenziali e comandi viaggiano in chiaro]\x1b[0m\r\n");
                var t = _transport;
                t.DataReceived += Term.Enqueue;
                t.Closed += msg => Dispatcher.UIThread.Post(() => { if (_transport == t) Disconnect(msg); });
                int cols = Term.Screen.Cols, rows = Term.Screen.Rows; var ct = _cts.Token;
                await Task.Run(() => t.OpenAsync(cols, rows, ct)); // mai sul thread dell'interfaccia: la verifica della chiave host attende un dialogo
                if (t is SshTransport ssh)
                {
                    Term.WriteLocal($"[{ssh.ServerVersion}; {ssh.NegotiatedAlgorithms}]\r\n");
                    if (Session.LegacySsh) Term.WriteLocal("\x1b[33m[Sessione con profili per apparati vecchi: sono ammessi anche algoritmi deboli]\x1b[0m\r\n");
                    foreach (var wmsg in ssh.Warnings) Term.WriteLocal($"\x1b[33m[Avviso: {wmsg}]\x1b[0m\r\n");
                    if (ssh.RouteNote.Length > 0) Term.WriteLocal($"\x1b[33m[{ssh.RouteNote}]\x1b[0m\r\n");
                }
                FileLog.Write($"Connessa sessione {Session.Name} ({Session.Describe()})");
                SetState("Connesso: " + Session.Describe(), true);
                Term.Focus();
            }
            catch (Exception ex)
            {
                var msg = ex is SshAuthenticationException ? "autenticazione rifiutata (utente, password o chiave)" :
                          ex is SshConnectionException && ex.Message.Contains("Key exchange") ? "chiave dell'host non accettata o algoritmi non compatibili" :
                          ex is UnauthorizedAccessException ? "porta già in uso da un altro programma o accesso negato" : ex.Message;
                Term.WriteLocal($"\x1b[31m[Connessione non riuscita: {msg}]\x1b[0m\r\n");
                if (_transport is SshTransport sshF && sshF.RouteNote.Length > 0) Term.WriteLocal($"\x1b[33m[{sshF.RouteNote}]\x1b[0m\r\n");
                FileLog.Write($"Connessione non riuscita {Session.Name}: {ex.GetType().Name} {ex.Message}");
                SetState("Errore: " + msg, false);
                if (_op?.Running == true) _op.Finish("connessione non riuscita", ok: false);
                var t = _transport; _transport = null; t?.Dispose();
                if (ex is SshAuthenticationException && Session.KeyFile.Length == 0 && Creds.Read(Session.CredentialName) != null &&
                    await Dialogs.Show(owner, "La password salvata è stata rifiutata. Eliminarla dall'archivio credenziali per reinserirla?", Brand.Name, yesNo: true) == DlgResult.Yes)
                    Creds.Delete(Session.CredentialName);
            }
            finally { secret = null; }
        }

        /// <summary>Chiamata da SSH.NET su un thread di rete: la conferma all'utente avviene sul thread dell'interfaccia (TOFU rigido, alpha7).</summary>
        private bool VerifyHostKey(HostKeyEventArgs e)
        {
            KnownHosts.Migrate(AppPaths.KnownHosts);
            var offer = SshAlgorithms.ToOffer(Session.Host, Session.Port, e);
            var res = KnownHosts.Check(AppPaths.KnownHosts, offer, out var old);
            if (res == KnownHosts.Result.Known) return true;
            var fp = KnownHosts.NormalizeFp(e.FingerPrintSHA256);
            var accepted = Dispatcher.UIThread.InvokeAsync(async () =>
            {
                var owner = Ui.Owner(this);
                if (res == KnownHosts.Result.New)
                {
                    var ok = await Dialogs.Show(owner,
                        $"Prima connessione a {Session.Host}:{Session.Port}.\n\nTipo di chiave: {e.HostKeyName} ({e.KeyLength} bit)\nImpronta: {fp}\n\nVerificare l'impronta sull'apparato (Cisco: show ip ssh / show crypto key mypubkey; MikroTik: /ip ssh print; Linux: ssh-keygen -lf) e confermare per salvarla.",
                        Brand.Name + " - chiave dell'host", yesNo: true) == DlgResult.Yes;
                    return ok;
                }
                var title = res == KnownHosts.Result.NewType
                    ? Brand.Name + " - tipo di chiave dell'host diverso"
                    : Brand.Name + " - chiave dell'host cambiata";
                var kind = res == KnownHosts.Result.NewType
                    ? $"ATTENZIONE: l'host {Session.Host}:{Session.Port} è già conosciuto, ma si presenta con un TIPO di chiave diverso (possibile attacco man-in-the-middle).\n\nConosciuta: {old}\nOra: {e.HostKeyName} {fp}\n\nLa connessione è bloccata."
                    : $"ATTENZIONE: la chiave dell'host {Session.Host}:{Session.Port} è CAMBIATA.\n\nPrima: {old}\nOra: {e.HostKeyName} {fp}\n\nPuò essere un apparato resettato o sostituito, ma anche un attacco man-in-the-middle. La connessione è bloccata.";
                var (okUnlock, typed) = await Dialogs.ConfirmHostUnlock(owner, title, kind, Session.Host);
                return okUnlock && SshPolicy.HostUnlockMatches(typed, Session.Host);
            }).GetAwaiter().GetResult();
            if (accepted) KnownHosts.Add(AppPaths.KnownHosts, offer);
            return accepted;
        }

        /// <summary>Un campo per ogni prompt keyboard-interactive (password, OTP, MFA). Chiamato dal thread di rete.</summary>
        private IReadOnlyList<string>? AnswerKbdPrompts(string? instruction, IReadOnlyList<Renci.SshNet.Common.AuthenticationPrompt> prompts)
        {
            return Dispatcher.UIThread.InvokeAsync(async () =>
            {
                var owner = Ui.Owner(this);
                var list = prompts.Select(p => (p.Request?.Trim() ?? "Richiesta", !p.IsEchoed)).ToList();
                var intro = string.IsNullOrWhiteSpace(instruction) ? $"Autenticazione su {Session.User}@{Session.Host}" : instruction;
                string? secret = null; try { secret = Creds.Read(Session.CredentialName); } catch { }
                var (ok, values, save) = await Dialogs.PromptMany(owner, "Autenticazione SSH", intro, list,
                    Creds.IsAvailable ? "Salva il primo segreto in " + Creds.BackendName : null, secret);
                if (!ok) return (IReadOnlyList<string>?)null;
                if (save && values.Count > 0 && values[0].Length > 0)
                { try { Creds.Save(Session.CredentialName, Session.User, values[0]); } catch { } }
                return (IReadOnlyList<string>?)values;
            }).GetAwaiter().GetResult();
        }

        public void Disconnect(string? reason)
        {
            _cts?.Cancel();
            var t = _transport; _transport = null;
            if (t == null) return;
            t.DataReceived -= Term.Enqueue;
            try { t.Dispose(); } catch { }
            if (reason != null) { Term.WriteLocal($"\x1b[0m\r\n[{DateTime.Now:HH:mm:ss}] {reason}\r\n"); FileLog.Write($"Sessione {Session.Name}: {reason}"); }
            if (_op?.Running == true) _op.Finish("sessione chiusa" + (reason != null ? ": " + reason : ""));
            SetState(reason ?? "Non connesso", false);
        }

        public void Close() { Disconnect(null); _log?.Dispose(); _log = null; Term.Stop(); }
    }
}
