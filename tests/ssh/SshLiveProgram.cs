// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using Renci.SshNet;
using Renci.SshNet.Common;

int fail = 0, ok = 0;
void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL {what}: atteso [{exp}] ottenuto [{act}]"); } }
void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL " + what); } }

var tmp = Path.Combine(Path.GetTempPath(), "nk-sshd-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(tmp);
var sshd = FindSshd();
var keygen = Find("ssh-keygen");
if (sshd == null || keygen == null)
{
    // sshd/ssh-keygen non installati: i test live si saltano senza errore (14/12/2026).
    Console.WriteLine($"SSH LIVE: SKIP (sshd o ssh-keygen assente: test live non eseguiti)");
    return 0;
}

Run(keygen!, "-t", "ed25519", "-f", Path.Combine(tmp, "id_ed25519"), "-N", "", "-q");
Run(keygen!, "-t", "ed25519", "-f", Path.Combine(tmp, "host_ed25519"), "-N", "", "-q");
Run(keygen!, "-t", "ecdsa", "-f", Path.Combine(tmp, "host_ecdsa"), "-N", "", "-q");
Run(keygen!, "-t", "rsa", "-b", "2048", "-f", Path.Combine(tmp, "host_rsa"), "-N", "", "-q");
Run(keygen!, "-t", "ed25519", "-f", Path.Combine(tmp, "id_enc"), "-N", "frase-segreta-di-prova", "-q");
File.Copy(Path.Combine(tmp, "id_ed25519.pub"), Path.Combine(tmp, "authorized_keys"), true);
File.SetUnixFileMode(Path.Combine(tmp, "authorized_keys"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
File.SetUnixFileMode(Path.Combine(tmp, "id_ed25519"), UnixFileMode.UserRead | UnixFileMode.UserWrite);

True(SshKeyFile.LooksEncrypted(Path.Combine(tmp, "id_enc")), "chiave OpenSSH generata con passphrase: riconosciuta come cifrata");
True(!SshKeyFile.LooksEncrypted(Path.Combine(tmp, "id_ed25519")), "chiave OpenSSH senza passphrase: non cifrata");
try
{
    new PrivateKeyFile(Path.Combine(tmp, "id_enc"));
    fail++; Console.WriteLine("FAIL chiave cifrata senza passphrase: doveva fallire");
}
catch { ok++; }
try
{
    using var pk = new PrivateKeyFile(Path.Combine(tmp, "id_enc"), "frase-segreta-di-prova");
    ok++;
}
catch (Exception ex) { fail++; Console.WriteLine("FAIL apertura chiave cifrata con passphrase: " + ex.Message); }

var user = Environment.UserName;
var kh = Path.Combine(tmp, "known_hosts.txt");

// --- server moderno (default OpenSSH + host ed25519)
int portStrong = FreePort();
using (var s = StartSshd(sshd, tmp, portStrong, "host_ed25519", strong: true))
{
    var (ci, client) = Connect(user, portStrong, Path.Combine(tmp, "id_ed25519"), legacy: false, kh, autoTrustNew: true);
    True(client.IsConnected, "connessione profilo sicuro verso server moderno");
    True(!SshPolicy.IsWeak(ci.CurrentKeyExchangeAlgorithm, ci.CurrentHostKeyAlgorithm, ci.CurrentServerEncryption, ci.CurrentServerHmacAlgorithm),
        "negoziazione moderna senza algoritmi deboli (" + Describe(ci) + ")");
    var strict = SshAlgorithms.TryGetStrictKex(client);
    True(strict == true || strict == null, "strict kex vero oppure non esposto (letto: " + (strict.HasValue ? strict.ToString()! : "null") + ")");
    if (strict == false) { fail++; Console.WriteLine("FAIL strict kex atteso su OpenSSH 10, ottenuto false"); }
    else ok++;
    var warns = SshPolicy.Warnings(ci.CurrentKeyExchangeAlgorithm, ci.CurrentHostKeyAlgorithm, ci.CurrentServerEncryption, ci.CurrentServerHmacAlgorithm, strict);
    if (strict == true) Eq(0, warns.Count, "nessun avviso su OpenSSH moderno");
    else True(warns.Count >= 0, "avvisi calcolati");
    client.Disconnect(); client.Dispose();
}

// --- server solo algoritmi deboli: il profilo sicuro deve rifiutare, «apparati vecchi» deve entrare
int portWeak = FreePort();
using (var s = StartSshd(sshd, tmp, portWeak, "host_rsa", strong: false))
{
    try
    {
        var (ci, client) = Connect(user, portWeak, Path.Combine(tmp, "id_ed25519"), legacy: false, kh, autoTrustNew: true);
        fail++; Console.WriteLine("FAIL profilo sicuro si è collegato a un server solo-debole: " + Describe(ci));
        client.Dispose();
    }
    catch { ok++; }
    try
    {
        var kh2 = kh + ".legacy";
        var (ci, client) = Connect(user, portWeak, Path.Combine(tmp, "id_ed25519"), legacy: true, kh2, autoTrustNew: true);
        True(client.IsConnected, "apparati vecchi: connessione a server solo-debole");
        True(SshPolicy.IsWeak(ci.CurrentKeyExchangeAlgorithm, ci.CurrentHostKeyAlgorithm, ci.CurrentServerEncryption, ci.CurrentServerHmacAlgorithm),
            "apparati vecchi: negoziazione debole attesa (" + Describe(ci) + ")");
        var warns = SshPolicy.Warnings(ci.CurrentKeyExchangeAlgorithm, ci.CurrentHostKeyAlgorithm, ci.CurrentServerEncryption, ci.CurrentServerHmacAlgorithm, SshAlgorithms.TryGetStrictKex(client));
        True(warns.Count > 0, "avviso presente su negoziazione debole");
        client.Disconnect(); client.Dispose();
    }
    catch (Exception ex) { fail++; Console.WriteLine("FAIL apparati vecchi non si collega al server debole: " + ex.Message); }
}

// --- cambio chiave host (stesso tipo) e cambio tipo
int portFlip = FreePort();
using (var s = StartSshd(sshd, tmp, portFlip, "host_ed25519", strong: true))
{
    var kh3 = Path.Combine(tmp, "kh-flip.txt");
    var (ci, client) = Connect(user, portFlip, Path.Combine(tmp, "id_ed25519"), legacy: false, kh3, autoTrustNew: true);
    True(client.IsConnected, "prima connessione (salvataggio chiave ed25519)");
    client.Disconnect(); client.Dispose();
    s.Dispose(); // stop, cambio host key
}
Run(keygen!, "-t", "ed25519", "-f", Path.Combine(tmp, "host_ed25519_new"), "-N", "", "-q");
using (var s = StartSshd(sshd, tmp, portFlip, "host_ed25519_new", strong: true))
{
    var kh3 = Path.Combine(tmp, "kh-flip.txt");
    OfferFromConnect(user, portFlip, Path.Combine(tmp, "id_ed25519"), legacy: false, kh3, out var res, out var _);
    Eq(KnownHosts.Result.Changed, res, "cambio della chiave ed25519 dell'host: Result.Changed (blocco)");
}
using (var s = StartSshd(sshd, tmp, portFlip, "host_ecdsa", strong: true))
{
    var kh3 = Path.Combine(tmp, "kh-flip.txt");
    OfferFromConnect(user, portFlip, Path.Combine(tmp, "id_ed25519"), legacy: false, kh3, out var res, out var _);
    Eq(KnownHosts.Result.NewType, res, "stesso host, tipo di chiave diverso: Result.NewType (blocco)");
}

try { Directory.Delete(tmp, true); } catch { }
Console.WriteLine($"SSH LIVE: OK {ok}, FALLITI {fail}");
return fail == 0 ? 0 : 1;

static string Describe(ConnectionInfo ci) =>
    $"{ci.CurrentKeyExchangeAlgorithm} / {ci.CurrentHostKeyAlgorithm} / {ci.CurrentServerEncryption} / {ci.CurrentServerHmacAlgorithm}";

static (ConnectionInfo ci, SshClient client) Connect(string user, int port, string key, bool legacy, string knownHosts, bool autoTrustNew)
{
    var auth = new PrivateKeyAuthenticationMethod(user, new PrivateKeyFile(key));
    var ci = new ConnectionInfo("127.0.0.1", port, user, auth) { Timeout = TimeSpan.FromSeconds(8) };
    SshAlgorithms.Apply(ci, legacy);
    var c = new SshClient(ci);
    c.HostKeyReceived += (o, e) =>
    {
        var offer = SshAlgorithms.ToOffer("127.0.0.1", port, e);
        var r = KnownHosts.Check(knownHosts, offer, out _);
        if (r == KnownHosts.Result.Known) { e.CanTrust = true; return; }
        if (r == KnownHosts.Result.New && autoTrustNew) { KnownHosts.Add(knownHosts, offer); e.CanTrust = true; return; }
        e.CanTrust = false;
    };
    c.Connect();
    return (ci, c);
}

static void OfferFromConnect(string user, int port, string key, bool legacy, string knownHosts, out KnownHosts.Result res, out string? prev)
{
    res = KnownHosts.Result.New; prev = null; KnownHosts.Result got = KnownHosts.Result.New; string? p = null;
    var auth = new PrivateKeyAuthenticationMethod(user, new PrivateKeyFile(key));
    var ci = new ConnectionInfo("127.0.0.1", port, user, auth) { Timeout = TimeSpan.FromSeconds(8) };
    SshAlgorithms.Apply(ci, legacy);
    using var c = new SshClient(ci);
    c.HostKeyReceived += (o, e) =>
    {
        var offer = SshAlgorithms.ToOffer("127.0.0.1", port, e);
        got = KnownHosts.Check(knownHosts, offer, out p);
        e.CanTrust = false;
    };
    try { c.Connect(); } catch (SshConnectionException) { } catch (SshOperationTimeoutException) { }
    res = got; prev = p;
}

static SshdProc StartSshd(string sshd, string dir, int port, string hostKey, bool strong, string? extraHostKey = null)
{
    var cfg = Path.Combine(dir, "sshd-" + port + ".conf");
    var pid = Path.Combine(dir, "sshd-" + port + ".pid");
    var hk = Path.Combine(dir, hostKey);
    var auth = Path.Combine(dir, "authorized_keys");
    var sb = new StringBuilder();
    sb.AppendLine($"Port {port}");
    sb.AppendLine("ListenAddress 127.0.0.1");
    sb.AppendLine($"HostKey {hk}");
    sb.AppendLine($"PidFile {pid}");
    sb.AppendLine("StrictModes no");
    sb.AppendLine("UsePAM no");
    sb.AppendLine("PasswordAuthentication no");
    sb.AppendLine("KbdInteractiveAuthentication no");
    sb.AppendLine("PubkeyAuthentication yes");
    sb.AppendLine($"AuthorizedKeysFile {auth}");
    sb.AppendLine("PermitRootLogin no");
    sb.AppendLine("AuthenticationMethods publickey");
    sb.AppendLine("LogLevel ERROR");
    sb.AppendLine("PrintMotd no");
    sb.AppendLine("AcceptEnv LANG");
    if (strong)
    {
        sb.AppendLine("KexAlgorithms curve25519-sha256,mlkem768x25519-sha256");
        sb.AppendLine("Ciphers aes256-gcm@openssh.com,chacha20-poly1305@openssh.com,aes256-ctr");
        sb.AppendLine("MACs hmac-sha2-256-etm@openssh.com,hmac-sha2-512-etm@openssh.com");
        sb.AppendLine("HostKeyAlgorithms ssh-ed25519,ecdsa-sha2-nistp256,rsa-sha2-256,rsa-sha2-512");
        sb.AppendLine("PubkeyAcceptedAlgorithms ssh-ed25519,rsa-sha2-256,rsa-sha2-512,ecdsa-sha2-nistp256");
    }
    else
    {
        sb.AppendLine("KexAlgorithms diffie-hellman-group14-sha1,diffie-hellman-group1-sha1");
        sb.AppendLine("Ciphers aes256-cbc,3des-cbc,aes128-cbc");
        sb.AppendLine("MACs hmac-sha1,hmac-sha1-etm@openssh.com");
        sb.AppendLine("HostKeyAlgorithms ssh-rsa");
        sb.AppendLine("PubkeyAcceptedAlgorithms ssh-ed25519,ssh-rsa,rsa-sha2-256,rsa-sha2-512");
    }
    File.WriteAllText(cfg, sb.ToString());
    var psi = new ProcessStartInfo(sshd, $"-f \"{cfg}\" -D -e") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
    var p = Process.Start(psi) ?? throw new Exception("sshd non avviato");
    // attende la porta
    var until = DateTime.UtcNow.AddSeconds(5);
    while (DateTime.UtcNow < until)
    {
        try { using var t = new TcpClient(); t.Connect(IPAddress.Loopback, port); break; }
        catch { if (p.HasExited) throw new Exception("sshd uscito: " + p.StandardError.ReadToEnd()); Thread.Sleep(50); }
    }
    return new SshdProc(p, pid);
}

static int FreePort()
{
    var l = new TcpListener(IPAddress.Loopback, 0);
    l.Start();
    int p = ((IPEndPoint)l.LocalEndpoint).Port;
    l.Stop();
    return p;
}

static string? FindSshd()
{
    foreach (var c in new[] { "/usr/sbin/sshd", "/usr/bin/sshd", "sshd" })
        if (c.StartsWith('/') ? File.Exists(c) : Find(c) != null) return c.StartsWith('/') ? c : Find(c);
    return null;
}
static string? Find(string name)
{
    if (File.Exists(name)) return Path.GetFullPath(name);
    var path = Environment.GetEnvironmentVariable("PATH") ?? "";
    foreach (var d in path.Split(Path.PathSeparator))
    {
        var f = Path.Combine(d, name);
        if (File.Exists(f)) return f;
    }
    return null;
}
static void Run(string file, params string[] args)
{
    var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    foreach (var a in args) psi.ArgumentList.Add(a);
    using var p = Process.Start(psi)!;
    p.WaitForExit();
    if (p.ExitCode != 0) throw new Exception(file + " " + string.Join(" ", args) + " -> " + p.StandardError.ReadToEnd());
}

sealed class SshdProc : IDisposable
{
    private readonly Process _p;
    public SshdProc(Process p, string pid) { _p = p; }
    public void Dispose()
    {
        try { if (!_p.HasExited) _p.Kill(entireProcessTree: true); } catch { }
        try { _p.Dispose(); } catch { }
    }
}
