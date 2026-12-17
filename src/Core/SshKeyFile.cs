// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ISinapsiNetworking.Core
{
    /// <summary>Riconoscimento delle chiavi private OpenSSH/PEM e PuTTY PPK v2/v3 (senza caricare il materiale in chiaro).</summary>
    public static class SshKeyFile
    {
        public static readonly string[] Extensions = { ".ppk", ".pem", ".key", ".txt" };

        public static bool LooksEncrypted(string path)
        {
            string t;
            try { t = File.ReadAllText(path); } catch { return false; }
            return LooksEncryptedText(t);
        }

        public static bool LooksEncryptedText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf("Proc-Type: 4,ENCRYPTED", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (text.IndexOf("BEGIN ENCRYPTED PRIVATE KEY", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            // PuTTY: "Encryption: none" oppure "Encryption: aes256-cbc"
            var i = text.IndexOf("Encryption:", StringComparison.OrdinalIgnoreCase);
            if (i >= 0 && text.IndexOf("PuTTY-User-Key-File", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var line = text.Substring(i).Split('\n')[0];
                return line.IndexOf("none", StringComparison.OrdinalIgnoreCase) < 0;
            }
            if (text.IndexOf("BEGIN OPENSSH PRIVATE KEY", StringComparison.OrdinalIgnoreCase) >= 0)
                return OpensshEncrypted(text);
            return false;
        }

        public static bool IsPutty(string text) => text.IndexOf("PuTTY-User-Key-File-", StringComparison.OrdinalIgnoreCase) >= 0;
        public static int? PuttyVersion(string text)
        {
            const string p = "PuTTY-User-Key-File-";
            var i = text.IndexOf(p, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            var n = text[i + p.Length];
            return n is >= '0' and <= '9' ? n - '0' : null;
        }

        private static bool OpensshEncrypted(string text)
        {
            try
            {
                var start = text.IndexOf("-----BEGIN OPENSSH PRIVATE KEY-----", StringComparison.Ordinal);
                var end = text.IndexOf("-----END OPENSSH PRIVATE KEY-----", StringComparison.Ordinal);
                if (start < 0 || end < 0) return false;
                var b64 = text[(start + 35)..end].Replace("\r", "").Replace("\n", "").Trim();
                var raw = Convert.FromBase64String(b64);
                // openssh-key-v1\0 + ciphername string + kdfname string
                var magic = Encoding.ASCII.GetBytes("openssh-key-v1\0");
                if (raw.Length < magic.Length + 8) return false;
                for (int k = 0; k < magic.Length; k++) if (raw[k] != magic[k]) return false;
                int o = magic.Length;
                var cipher = ReadSshString(raw, ref o);
                return !string.Equals(cipher, "none", StringComparison.Ordinal);
            }
            catch { return false; }
        }

        private static string ReadSshString(byte[] r, ref int o)
        {
            if (o + 4 > r.Length) return "";
            int n = (r[o] << 24) | (r[o + 1] << 16) | (r[o + 2] << 8) | r[o + 3];
            o += 4;
            if (n < 0 || o + n > r.Length) return "";
            var s = Encoding.ASCII.GetString(r, o, n);
            o += n;
            return s;
        }

        public static IReadOnlyList<(string name, string[] patterns)> PickerGroups() => new (string, string[])[]
        {
            ("Chiavi SSH (OpenSSH, PEM, PuTTY PPK)", new[] { "*.ppk", "*.pem", "*.key" }),
            ("PuTTY (PPK v2/v3)", new[] { "*.ppk" }),
            ("Tutti i file", new[] { "*" }),
        };
    }
}
