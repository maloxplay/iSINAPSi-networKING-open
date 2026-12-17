// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Profilo algoritmi SSH (alpha7): di default solo algoritmi moderni, con preferenza AEAD poi CTR e MAC EtM SHA-2.
    /// L'opzione di sessione «apparati vecchi» riaggiunge in coda SHA-1, CBC, 3DES e i gruppi Diffie-Hellman deboli.
    /// </summary>
    public static class SshPolicy
    {
        public static readonly string[] WeakKex =
        {
            "diffie-hellman-group1-sha1", "diffie-hellman-group14-sha1", "diffie-hellman-group-exchange-sha1",
        };
        public static readonly string[] WeakCiphers =
        {
            "aes128-cbc", "aes192-cbc", "aes256-cbc", "3des-cbc", "blowfish-cbc", "arcfour", "arcfour128", "arcfour256",
        };
        public static readonly string[] WeakMacs =
        {
            "hmac-sha1", "hmac-sha1-96", "hmac-md5", "hmac-md5-96",
            "hmac-sha1-etm@openssh.com", "hmac-sha1-96-etm@openssh.com",
            "hmac-md5-etm@openssh.com", "hmac-md5-96-etm@openssh.com",
            "umac-64@openssh.com", "umac-64-etm@openssh.com",
        };
        public static readonly string[] WeakHostKeys = { "ssh-rsa", "ssh-rsa-cert-v01@openssh.com", "ssh-dss", "ssh-dss-cert-v01@openssh.com" };

        /// <summary>Ordine sicuro (e, se legacy, seguito dai deboli). I nomi assenti nella libreria vengono ignorati in applicazione.</summary>
        public static readonly string[] KexPreferred =
        {
            "mlkem768x25519-sha256",
            "sntrup761x25519-sha512", "sntrup761x25519-sha512@openssh.com",
            "curve25519-sha256", "curve25519-sha256@libssh.org",
            "ecdh-sha2-nistp256", "ecdh-sha2-nistp384", "ecdh-sha2-nistp521",
            "diffie-hellman-group16-sha512", "diffie-hellman-group18-sha512",
            "diffie-hellman-group14-sha256", "diffie-hellman-group-exchange-sha256",
        };
        public static readonly string[] KexLegacyTail = WeakKex;

        public static readonly string[] CipherPreferred =
        {
            "aes256-gcm@openssh.com", "aes128-gcm@openssh.com", "chacha20-poly1305@openssh.com",
            "aes256-ctr", "aes192-ctr", "aes128-ctr",
        };
        public static readonly string[] CipherLegacyTail = { "aes256-cbc", "aes192-cbc", "aes128-cbc", "3des-cbc" };

        public static readonly string[] MacPreferred =
        {
            "hmac-sha2-512-etm@openssh.com", "hmac-sha2-256-etm@openssh.com",
            "hmac-sha2-512", "hmac-sha2-256",
        };
        public static readonly string[] MacLegacyTail = WeakMacs;

        public static readonly string[] HostKeyPreferred =
        {
            "ssh-ed25519-cert-v01@openssh.com", "ecdsa-sha2-nistp256-cert-v01@openssh.com",
            "ecdsa-sha2-nistp384-cert-v01@openssh.com", "ecdsa-sha2-nistp521-cert-v01@openssh.com",
            "rsa-sha2-512-cert-v01@openssh.com", "rsa-sha2-256-cert-v01@openssh.com",
            "ssh-ed25519", "ecdsa-sha2-nistp256", "ecdsa-sha2-nistp384", "ecdsa-sha2-nistp521",
            "rsa-sha2-512", "rsa-sha2-256",
        };
        public static readonly string[] HostKeyLegacyTail = WeakHostKeys;

        public static bool IsWeakKex(string? a) => a != null && WeakKex.Contains(a);
        public static bool IsWeakCipher(string? a) => a != null && WeakCiphers.Contains(a);
        public static bool IsWeakMac(string? a) => a != null && WeakMacs.Contains(a);
        public static bool IsWeakHostKey(string? a) => a != null && WeakHostKeys.Contains(a);
        public static bool IsWeak(string? kex, string? host, string? enc, string? mac) =>
            IsWeakKex(kex) || IsWeakHostKey(host) || IsWeakCipher(enc) || IsWeakMac(mac);

        /// <summary>Elenco ordinato da offrire: preferiti, poi eventuali altri non deboli, e in coda i deboli solo se legacy.</summary>
        public static List<string> Offer(IEnumerable<string> available, IReadOnlyList<string> preferred, IReadOnlyList<string> weakTail, bool legacy)
        {
            var have = new HashSet<string>(available, StringComparer.Ordinal);
            var r = new List<string>();
            void Add(IEnumerable<string> src) { foreach (var s in src) if (have.Contains(s) && !r.Contains(s)) r.Add(s); }
            Add(preferred);
            foreach (var s in available) if (!weakTail.Contains(s) && !r.Contains(s)) r.Add(s);
            if (legacy) Add(weakTail);
            return r;
        }

        /// <summary>Avvisi da mostrare in sessione dopo la negoziazione. Lista vuota = connessione conforme al profilo sicuro.</summary>
        public static List<string> Warnings(string? kex, string? hostKey, string? cipher, string? mac, bool? strictKex)
        {
            var w = new List<string>();
            if (strictKex == false)
                w.Add("il server non ha concordato lo «strict key exchange»: la sessione può restare esposta a Terrapin (CVE-2023-48795) se si usano certi cifrari. Aggiornare l'apparato se possibile.");
            if (IsWeakKex(kex)) w.Add("scambio di chiavi debole negoziato: " + kex + ".");
            if (IsWeakHostKey(hostKey)) w.Add("chiave dell'host debole (SHA-1) negoziata: " + hostKey + ".");
            if (IsWeakCipher(cipher)) w.Add("cifrario debole negoziato: " + cipher + ".");
            if (IsWeakMac(mac)) w.Add("MAC debole negoziato: " + mac + ".");
            return w;
        }

        /// <summary>True se il testo digitato corrisponde all'host (ignora maiuscole e spazi ai bordi), per sbloccare un cambio di chiave.</summary>
        public static bool HostUnlockMatches(string? typed, string host) =>
            typed != null && typed.Trim().Equals((host ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
