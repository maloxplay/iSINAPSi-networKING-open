// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;
using Renci.SshNet;

namespace ISinapsiNetworking.Net
{
    /// <summary>Chiavi SSH Ed25519 per il terminale: generazione, importazione, impronta (cartella «Chiavi» nella cartella dati).</summary>
    public static class SshKeys
    {
        public static string Dir => Path.Combine(ISinapsiNetworking.Net.CableSessionStore.DataRoot ?? AppContext.BaseDirectory, "Chiavi");
        public static string PrivatePath => Path.Combine(Dir, "networking_ed25519");
        public static string PublicPath => PrivatePath + ".pub";

        private static void Str(List<byte> o, byte[] b) { o.Add((byte)(b.Length >> 24)); o.Add((byte)(b.Length >> 16)); o.Add((byte)(b.Length >> 8)); o.Add((byte)b.Length); o.AddRange(b); }
        private static void Str(List<byte> o, string s) => Str(o, Encoding.ASCII.GetBytes(s));
        private static void U32(List<byte> o, uint v) { o.Add((byte)(v >> 24)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 8)); o.Add((byte)v); }

        public static byte[] PublicBlob(byte[] pub) { var b = new List<byte>(); Str(b, "ssh-ed25519"); Str(b, pub); return b.ToArray(); }
        public static string PublicLine(byte[] pub, string comment) => "ssh-ed25519 " + Convert.ToBase64String(PublicBlob(pub)) + (comment.Length > 0 ? " " + comment : "");
        public static string Fingerprint(byte[] pub) => "SHA256:" + Convert.ToBase64String(SHA256.HashData(PublicBlob(pub))).TrimEnd('=');

        /// <summary>Chiave privata nel formato «openssh-key-v1» non cifrato (come ssh-keygen -N "").</summary>
        public static string OpenSshPrivate(byte[] seed, byte[] pub, string comment)
        {
            var priv = new List<byte>();
            uint check = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)); U32(priv, check); U32(priv, check);
            Str(priv, "ssh-ed25519"); Str(priv, pub); Str(priv, seed.Concat(pub).ToArray()); Str(priv, comment);
            for (byte p = 1; priv.Count % 8 != 0; p++) priv.Add(p);
            var o = new List<byte>(); o.AddRange(Encoding.ASCII.GetBytes("openssh-key-v1\0"));
            Str(o, "none"); Str(o, "none"); Str(o, Array.Empty<byte>()); U32(o, 1); Str(o, PublicBlob(pub)); Str(o, priv.ToArray());
            var b64 = Convert.ToBase64String(o.ToArray());
            var sb = new StringBuilder("-----BEGIN OPENSSH PRIVATE KEY-----\n");
            for (int i = 0; i < b64.Length; i += 70) sb.Append(b64, i, Math.Min(70, b64.Length - i)).Append('\n');
            return sb.Append("-----END OPENSSH PRIVATE KEY-----\n").ToString();
        }

        public static (string privateText, string publicLine, string fingerprint) Generate(string comment)
        {
            var gen = new Org.BouncyCastle.Crypto.Generators.Ed25519KeyPairGenerator();
            gen.Init(new Org.BouncyCastle.Crypto.Parameters.Ed25519KeyGenerationParameters(new Org.BouncyCastle.Security.SecureRandom()));
            var kp = gen.GenerateKeyPair();
            var seed = ((Org.BouncyCastle.Crypto.Parameters.Ed25519PrivateKeyParameters)kp.Private).GetEncoded();
            var pub = ((Org.BouncyCastle.Crypto.Parameters.Ed25519PublicKeyParameters)kp.Public).GetEncoded();
            return (OpenSshPrivate(seed, pub, comment), PublicLine(pub, comment), Fingerprint(pub));
        }

        /// <summary>Genera e salva la coppia (non sovrascrive se esiste già, salvo force).</summary>
        public static string Create(string dir, bool force = false)
        {
            SafeIo.EnsureDir(dir);
            var pk = Path.Combine(dir, "networking_ed25519");
            if (File.Exists(pk) && !force) throw new IOException("esiste già una chiave: " + pk);
            var (priv, pubLine, _) = Generate("iSINAPSi-networKING@" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
            WritePrivate(pk, priv);
            SafeIo.WriteAllText(pk + ".pub", pubLine + "\n", new UTF8Encoding(false));
            return pk;
        }

        public const string DefaultName = "networking_ed25519";
        public static bool NameValid(string name) => System.Text.RegularExpressions.Regex.IsMatch(name ?? "", "^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$") && !name!.EndsWith(".pub", StringComparison.OrdinalIgnoreCase);
        /// <summary>La coppia esiste già (privata o pubblica) con questo nome nella cartella?</summary>
        public static bool Exists(string dir, string name) => File.Exists(Path.Combine(dir, name)) || File.Exists(Path.Combine(dir, name + ".pub"));
        /// <summary>alpha16.1: genera una coppia Ed25519 con il NOME scelto (stesso generatore del pannello «Chiave SSH di networKING»); non sovrascrive mai: se esiste già lancia IOException.</summary>
        public static string CreateNamed(string dir, string name)
        {
            if (!NameValid(name)) throw new ArgumentException("nome non valido (lettere, cifre, punto, trattino, underscore; non «.pub»)");
            SafeIo.EnsureDir(dir);
            if (Exists(dir, name)) throw new IOException("esiste già una chiave con questo nome: " + Path.Combine(dir, name));
            var pk = Path.Combine(dir, name);
            var (priv, pubLine, _) = Generate("iSINAPSi-networKING@" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
            WritePrivate(pk, priv);
            SafeIo.WriteAllText(pk + ".pub", pubLine + "\n", new UTF8Encoding(false));
            return pk;
        }

        private static void WritePrivate(string path, string text)
        {
            SafeIo.WriteAllText(path, text, new UTF8Encoding(false));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        /// <summary>Importa una chiave privata esistente (OpenSSH/PEM non cifrata): la verifica con SSH.NET e ne ricava la pubblica.</summary>
        public static string Import(string source, string dir)
        {
            var text = File.ReadAllText(source);
            if (SshKeyFile.LooksEncryptedText(text)) throw new IOException("la chiave è protetta da passphrase: per l'uso automatico serve una chiave senza passphrase dedicata a networKING");
            if (SshKeyFile.IsPutty(text)) throw new IOException("chiave PuTTY (.ppk): esportarla in formato OpenSSH con PuTTYgen (Conversions → Export OpenSSH key)");
            using (var k = new PrivateKeyFile(new MemoryStream(Encoding.UTF8.GetBytes(text)))) { var pub = PublicLineOf(k); SafeIo.EnsureDir(dir); var pk = Path.Combine(dir, "networking_ed25519"); WritePrivate(pk, text); SafeIo.WriteAllText(pk + ".pub", pub + "\n", new UTF8Encoding(false)); return pk; }
        }

        /// <summary>Riga «tipo base64 commento» della chiave pubblica letta da SSH.NET.</summary>
        public static string PublicLineOf(PrivateKeyFile k)
        {
            var hk = k.HostKeyAlgorithms.First();
            var data = hk.Data;
            return hk.Name + " " + Convert.ToBase64String(data) + " iSINAPSi-networKING";
        }

        public static string FingerprintOfLine(string line)
        {
            var p = (line ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 2) return "";
            try { return "SHA256:" + Convert.ToBase64String(SHA256.HashData(Convert.FromBase64String(p[1]))).TrimEnd('='); } catch (FormatException) { return ""; }
        }
    }
}
