// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace ISinapsiNetworking
{
    /// <summary>Canale del terminale: il controllo non sa se parla con una COM, SSH o Telnet.</summary>
    internal interface ITransport : IDisposable
    {
        string Describe { get; }
        bool IsOpen { get; }
        event Action<byte[], int>? DataReceived;
        event Action<string>? Closed;
        Task OpenAsync(int cols, int rows, CancellationToken ct);
        void Write(byte[] data);
        void Resize(int cols, int rows);
    }

    /// <summary>Console seriale con System.IO.Ports.SerialPort (.NET Framework). BREAK con SerialPort.BreakState.</summary>
    internal sealed class SerialTransport : ITransport
    {
        private readonly SessionInfo _s;
        private SerialPort? _port;
        public event Action<byte[], int>? DataReceived;
        public event Action<string>? Closed;
        public SerialTransport(SessionInfo s) { _s = s; }
        public string Describe => _s.Describe();
        public bool IsOpen => _port?.IsOpen == true;

        public Task OpenAsync(int cols, int rows, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var p = new SerialPort(_s.ComPort, _s.Baud, (Parity)Enum.Parse(typeof(Parity), _s.Parity), _s.DataBits, (StopBits)Enum.Parse(typeof(StopBits), _s.StopBits))
                {
                    Handshake = _s.Flow switch { "RTS/CTS" => Handshake.RequestToSend, "XON/XOFF" => Handshake.XOnXOff, _ => Handshake.None },
                    ReadTimeout = SerialPort.InfiniteTimeout, WriteTimeout = 3000, DtrEnable = true,
                    RtsEnable = _s.Flow != "RTS/CTS", Encoding = Encoding.Latin1
                };
                p.DataReceived += (o, e) =>
                {
                    try
                    {
                        var n = p.BytesToRead;
                        if (n <= 0) return;
                        var buf = new byte[n];
                        var r = p.Read(buf, 0, n);
                        DataReceived?.Invoke(buf, r);
                    }
                    catch (Exception ex) { Closed?.Invoke("Errore di lettura: " + ex.Message); }
                };
                p.ErrorReceived += (o, e) => FileLog.Write($"Seriale {_s.ComPort}: {e.EventType}");
                p.Open();
                _port = p;
            }, ct);
        }

        public void Write(byte[] data) { if (_port?.IsOpen == true) _port.Write(data, 0, data.Length); }
        public void Resize(int cols, int rows) { }

        /// <summary>Segnale di BREAK (linea a 0 per circa 300 ms): recupero password Cisco/ROMMON, interruzione del boot.</summary>
        public void SendBreak(int ms = 300)
        {
            if (_port?.IsOpen != true) return;
            _port.BreakState = true;
            Thread.Sleep(ms);
            _port.BreakState = false;
        }

        public void Dispose()
        {
            try { if (_port?.IsOpen == true) _port.Close(); } catch { }
            _port?.Dispose(); _port = null;
        }
    }

    /// <summary>
    /// SSH con SSH.NET (MIT): password, keyboard-interactive (un campo per ogni prompt, anche OTP/MFA)
    /// o chiave privata OpenSSH/PEM/PPK v2/v3. Profilo algoritmi sicuro di default (opzione «apparati vecchi»).
    /// La chiave dell'host viene verificata con il known_hosts dell'app (callback HostKeyReceived) prima dell'autenticazione.
    /// </summary>
    internal sealed class SshTransport : ITransport
    {
        private readonly SessionInfo _s;
        private readonly string? _secret;
        private readonly Func<HostKeyEventArgs, bool> _verifyHost;
        private readonly Func<string?, IReadOnlyList<AuthenticationPrompt>, IReadOnlyList<string>?>? _answerPrompts;
        private SshClient? _client;
        private ShellStream? _shell;
        public string RouteNote => "";
        public event Action<byte[], int>? DataReceived;
        public event Action<string>? Closed;
        public string? ServerVersion { get; private set; }
        public string? NegotiatedAlgorithms { get; private set; }
        public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();
        public bool? StrictKex { get; private set; }

        public SshTransport(SessionInfo s, string? secret, Func<HostKeyEventArgs, bool> verifyHost, Func<string?, IReadOnlyList<AuthenticationPrompt>, IReadOnlyList<string>?>? answerPrompts = null)
        { _s = s; _secret = secret; _verifyHost = verifyHost; _answerPrompts = answerPrompts; }
        public string Describe => _s.Describe();
        public bool IsOpen => _client?.IsConnected == true;

        public async Task OpenAsync(int cols, int rows, CancellationToken ct)
        {
            AuthenticationMethod[] auth;
            if (_s.KeyFile.Length > 0)
            {
                var key = string.IsNullOrEmpty(_secret) ? new PrivateKeyFile(_s.KeyFile) : new PrivateKeyFile(_s.KeyFile, _secret);
                auth = new AuthenticationMethod[] { new PrivateKeyAuthenticationMethod(_s.User, key) };
            }
            else
            {
                var kbd = new KeyboardInteractiveAuthenticationMethod(_s.User);
                kbd.AuthenticationPrompt += (o, e) =>
                {
                    IReadOnlyList<string>? answers = null;
                    if (_answerPrompts != null) answers = _answerPrompts(e.Instruction, e.Prompts);
                    else if (!string.IsNullOrEmpty(_secret)) answers = Enumerable.Repeat(_secret, e.Prompts.Count).ToList();
                    if (answers == null) return;
                    int i = 0;
                    foreach (var p in e.Prompts) p.Response = i < answers.Count ? answers[i++] : "";
                };
                auth = new AuthenticationMethod[] { new PasswordAuthenticationMethod(_s.User, _secret ?? ""), kbd };
            }
            var chost = _s.Host; var cport = _s.Port;
            var ci = new ConnectionInfo(chost, cport, _s.User, auth) { Timeout = TimeSpan.FromSeconds(15) };
            SshAlgorithms.Apply(ci, _s.LegacySsh);
            var c = new SshClient(ci);
            c.HostKeyReceived += (o, e) => e.CanTrust = _verifyHost(e);
            if (_s.KeepAliveSeconds > 0) c.KeepAliveInterval = TimeSpan.FromSeconds(_s.KeepAliveSeconds);
            c.ErrorOccurred += (o, e) => Closed?.Invoke("Errore SSH: " + e.Exception.Message);
            await c.ConnectAsync(ct).ConfigureAwait(false);
            _client = c;
            ServerVersion = ci.ServerVersion;
            StrictKex = SshAlgorithms.TryGetStrictKex(c);
            NegotiatedAlgorithms = $"kex {ci.CurrentKeyExchangeAlgorithm}, host key {ci.CurrentHostKeyAlgorithm}, cifratura {ci.CurrentServerEncryption}, MAC {ci.CurrentServerHmacAlgorithm}";
            Warnings = SshPolicy.Warnings(ci.CurrentKeyExchangeAlgorithm, ci.CurrentHostKeyAlgorithm, ci.CurrentServerEncryption, ci.CurrentServerHmacAlgorithm, StrictKex);
            _shell = c.CreateShellStream("xterm", (uint)cols, (uint)rows, 0, 0, 65536);
            _shell.DataReceived += (o, e) => DataReceived?.Invoke(e.Data, e.Data.Length);
            _shell.Closed += (o, e) => Closed?.Invoke("Sessione SSH chiusa dal server.");
        }

        public void Write(byte[] data) { if (_shell != null) { _shell.Write(data, 0, data.Length); _shell.Flush(); } }
        public void Resize(int cols, int rows) { try { _shell?.ChangeWindowSize((uint)cols, (uint)rows, 0, 0); } catch { } }

        public void Dispose()
        {
            try { _shell?.Dispose(); } catch { }
            try { if (_client?.IsConnected == true) _client.Disconnect(); } catch { }
            _client?.Dispose(); _client = null; _shell = null;
        }
    }

    /// <summary>Telnet su TcpClient con la negoziazione minima di TelnetFilter (RFC 854/857/858/1073/1091). Non cifrato.</summary>
    internal sealed class TelnetTransport : ITransport
    {
        private readonly SessionInfo _s;
        private TcpClient? _tcp;
        private NetworkStream? _ns;
        private readonly TelnetFilter _filter = new TelnetFilter();
        private readonly object _wgate = new object();
        public event Action<byte[], int>? DataReceived;
        public event Action<string>? Closed;
        public TelnetTransport(SessionInfo s) { _s = s; }
        public string Describe => _s.Describe();
        public bool IsOpen => _tcp?.Connected == true;

        public async Task OpenAsync(int cols, int rows, CancellationToken ct)
        {
            _filter.Cols = cols; _filter.Rows = rows;
            var t = new TcpClient { NoDelay = true };
            var connect = t.ConnectAsync(_s.Host, _s.Port);
            if (await Task.WhenAny(connect, Task.Delay(15000, ct)).ConfigureAwait(false) != connect) { t.Close(); throw new TimeoutException("Timeout di connessione."); }
            await connect.ConfigureAwait(false);
            _tcp = t; _ns = t.GetStream();
            _ = Task.Run(ReadLoop);
        }

        private async Task ReadLoop()
        {
            var buf = new byte[8192];
            try
            {
                while (_ns != null)
                {
                    var n = await _ns.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false);
                    if (n <= 0) break;
                    var reply = new MemoryStream();
                    var data = _filter.Process(buf, n, reply);
                    if (reply.Length > 0) RawWrite(reply.ToArray());
                    if (data.Length > 0) DataReceived?.Invoke(data, data.Length);
                }
                Closed?.Invoke("Connessione Telnet chiusa dal server.");
            }
            catch (Exception ex) { if (_ns != null) Closed?.Invoke("Connessione Telnet interrotta: " + ex.Message); }
        }

        private void RawWrite(byte[] b) { lock (_wgate) _ns?.Write(b, 0, b.Length); }
        public void Write(byte[] data) => RawWrite(TelnetFilter.EscapeOutgoing(data));

        public void Resize(int cols, int rows)
        {
            _filter.Cols = cols; _filter.Rows = rows;
            if (!_filter.NawsEnabled) return;
            var ms = new MemoryStream(); _filter.WriteNaws(ms); RawWrite(ms.ToArray());
        }

        public void Dispose()
        {
            var ns = _ns; _ns = null;
            try { ns?.Close(); } catch { }
            try { _tcp?.Close(); } catch { }
            _tcp = null;
        }
    }
}
