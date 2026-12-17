// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net.Cctv
{
    public sealed class CctvSavedCredential
    {
        public string Ip { get; set; } = "";
        public string Mac { get; set; } = "";
        public string User { get; set; } = "";
        public string Password { get; set; } = "";
        public string Note { get; set; } = "";
        public DateTime Saved { get; set; } = DateTime.Now;
    }

    public sealed class CctvMasterPasswordRequired : Exception { public CctvMasterPasswordRequired() : base("Le credenziali salvate sono protette da una password principale.") { } }

    /// <summary>
    /// 16.15 · Credenziali TVCC salvate per IP, nel file TVCC/cctv-credentials.dat della cartella dati portatile accanto all'eseguibile.
    /// Cifratura AES-256-GCM. Modalità portatile (predefinita): la chiave è ricavata da un segreto casuale salvato in TVCC/cctv-credentials.key,
    /// così copiando tutta la cartella su un altro PC o su una chiavetta le credenziali restano leggibili.
    /// Modalità con password principale (facoltativa): chiave da PBKDF2-SHA256 (600000 iterazioni) con sale casuale.
    /// Niente DPAPI, AppData, registro o Gestione credenziali di Windows. Separato dal database delle telecamere; gli aggiornamenti non lo toccano.
    /// </summary>
    public sealed class CctvCredentialStore
    {
        public const string FileName = "cctv-credentials.dat";
        public const string KeyFileName = "cctv-credentials.key";
        const int Iterations = 600000;
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("ISNCRED1");
        readonly string _dir;
        byte[]? _masterKey;
        public List<CctvSavedCredential> Items { get; private set; } = new List<CctvSavedCredential>();

        public CctvCredentialStore(string tvccDir) { _dir = tvccDir; }
        public string FilePath => Path.Combine(_dir, FileName);
        public string KeyPath => Path.Combine(_dir, KeyFileName);
        public bool Exists => File.Exists(FilePath);

        public bool HasMasterPassword
        {
            get
            {
                try { var b = File.ReadAllBytes(FilePath); return b.Length > 9 && b.AsSpan(0, 8).SequenceEqual(Magic) && b[8] == 2; }
                catch { return false; }
            }
        }
        public bool Locked => HasMasterPassword && _masterKey == null;

        byte[] PortableKey()
        {
            byte[] secret;
            if (File.Exists(KeyPath)) secret = File.ReadAllBytes(KeyPath);
            else { secret = RandomNumberGenerator.GetBytes(32); SafeIo.EnsureDir(_dir); SafeIo.WriteAllBytes(KeyPath, secret); }
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, Encoding.UTF8.GetBytes("iSINAPSi-networKING-TVCC"), Encoding.UTF8.GetBytes("credenziali"));
        }

        static byte[] DeriveMaster(string password, byte[] salt, int iter) => Rfc2898DeriveBytes.Pbkdf2(password, salt, iter, HashAlgorithmName.SHA256, 32);

        public void Load(string? masterPassword = null)
        {
            Items = new List<CctvSavedCredential>();
            if (!File.Exists(FilePath)) return;
            var b = File.ReadAllBytes(FilePath);
            if (b.Length < 9 + 12 + 16 || !b.AsSpan(0, 8).SequenceEqual(Magic)) throw new InvalidDataException("file delle credenziali non riconosciuto");
            byte mode = b[8]; int p = 9; byte[] key;
            if (mode == 2)
            {
                int iter = BitConverter.ToInt32(b, p); p += 4;
                int sl = b[p++]; var salt = b.AsSpan(p, sl).ToArray(); p += sl;
                if (masterPassword != null) _masterKey = DeriveMaster(masterPassword, salt, iter);
                if (_masterKey == null) throw new CctvMasterPasswordRequired();
                key = _masterKey;
                _salt = salt; _iter = iter;
            }
            else key = PortableKey();
            var nonce = b.AsSpan(p, 12).ToArray(); p += 12;
            var tag = b.AsSpan(p, 16).ToArray(); p += 16;
            var cipher = b.AsSpan(p).ToArray();
            var plain = new byte[cipher.Length];
            try { using var g = new AesGcm(key, 16); g.Decrypt(nonce, cipher, tag, plain, Magic); }
            catch (CryptographicException) { _masterKey = null; throw new InvalidDataException(mode == 2 ? "password principale errata" : "credenziali salvate non leggibili (file o chiave modificati)"); }
            Items = JsonSerializer.Deserialize<List<CctvSavedCredential>>(plain) ?? new List<CctvSavedCredential>();
            CryptographicOperations.ZeroMemory(plain);
        }
        byte[]? _salt; int _iter = Iterations;

        public void Save()
        {
            SafeIo.EnsureDir(_dir);
            bool master = _masterKey != null;
            var plain = JsonSerializer.SerializeToUtf8Bytes(Items);
            byte[] key; var head = new List<byte>(Magic) { (byte)(master ? 2 : 1) };
            if (master)
            {
                _salt ??= RandomNumberGenerator.GetBytes(16); _iter = _iter <= 0 ? Iterations : _iter;
                head.AddRange(BitConverter.GetBytes(_iter)); head.Add((byte)_salt.Length); head.AddRange(_salt);
                key = _masterKey!;
            }
            else key = PortableKey();
            var nonce = RandomNumberGenerator.GetBytes(12);
            var cipher = new byte[plain.Length]; var tag = new byte[16];
            using (var g = new AesGcm(key, 16)) g.Encrypt(nonce, plain, cipher, tag, Magic);
            CryptographicOperations.ZeroMemory(plain);
            var all = head.Concat(nonce).Concat(tag).Concat(cipher).ToArray();
            SafeIo.WriteAtomic(FilePath, all);
        }

        /// <summary>Imposta, cambia o toglie (password vuota) la password principale. Il contenuto deve essere già caricato.</summary>
        public void SetMasterPassword(string? password)
        {
            if (string.IsNullOrEmpty(password)) { _masterKey = null; _salt = null; }
            else { _salt = RandomNumberGenerator.GetBytes(16); _iter = Iterations; _masterKey = DeriveMaster(password, _salt, _iter); }
            Save();
        }

        public void Lock() { _masterKey = null; Items = new List<CctvSavedCredential>(); }

        static string NormMac(string mac) => new string((mac ?? "").Where(Uri.IsHexDigit).Select(char.ToUpperInvariant).ToArray());

        /// <summary>Credenziali salvate per l'IP, oppure per lo stesso MAC se l'IP è cambiato.</summary>
        public CctvSavedCredential? Find(string ip, string mac = "")
        {
            var byIp = Items.FirstOrDefault(x => x.Ip == (ip ?? "").Trim());
            if (byIp != null) return byIp;
            var m = NormMac(mac);
            return m.Length == 12 ? Items.FirstOrDefault(x => NormMac(x.Mac) == m) : null;
        }

        public void Remember(string ip, string user, string password, string mac = "", string note = "")
        {
            var e = Items.FirstOrDefault(x => x.Ip == ip.Trim());
            if (e == null) { e = new CctvSavedCredential { Ip = ip.Trim() }; Items.Add(e); }
            e.User = user ?? ""; e.Password = password ?? ""; e.Saved = DateTime.Now;
            if (!string.IsNullOrEmpty(mac)) e.Mac = mac;
            if (!string.IsNullOrEmpty(note)) e.Note = note;
            Save();
        }

        public bool Delete(string ip) { int n = Items.RemoveAll(x => x.Ip == ip); if (n > 0) Save(); return n > 0; }
        public void DeleteAll() { Items.Clear(); Save(); }
    }
}
