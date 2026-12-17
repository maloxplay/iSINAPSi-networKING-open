// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Chiavi degli host SSH (TOFU). Formato v2 (una riga):
    ///   host:porta tipo base64 SHA256:impronta
    /// Le righe v1 («host:porta tipo SHA256:impronta», senza chiave) restano leggibili e, alla prima
    /// connessione riuscita con la stessa impronta, vengono migrate alla v2 con la chiave pubblica intera.
    /// Dopo il primo incontro, un tipo di chiave diverso è trattato come cambio (possibile MITM), non come «nuovo».
    /// </summary>
    public static class KnownHosts
    {
        public enum Result { Known, New, Changed, NewType }

        public sealed class Offer
        {
            public string Host = "";
            public int Port;
            public string Type = "";
            public string Sha256 = ""; // con o senza prefisso "SHA256:"
            public string? PublicKeyBase64;
        }

        public sealed class Record
        {
            public string Host = "";
            public int Port;
            public string Type = "";
            public string Sha256 = "";
            public string? PublicKeyBase64;
            public bool IsV1 => string.IsNullOrEmpty(PublicKeyBase64);
        }

        public static string NormalizeFp(string? sha256)
        {
            var s = (sha256 ?? "").Trim();
            if (s.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase)) s = s[7..];
            return "SHA256:" + s;
        }

        public static string KeyId(string host, int port) => $"{(host ?? "").Trim().ToLowerInvariant()}:{port}";

        public static Result Check(string path, Offer offer, out string? previous)
        {
            previous = null;
            var id = KeyId(offer.Host, offer.Port);
            var fp = NormalizeFp(offer.Sha256);
            var all = ReadAll(path).ToList();
            var same = all.Where(r => KeyId(r.Host, r.Port) == id && r.Type == offer.Type).ToList();
            var any = all.Where(r => KeyId(r.Host, r.Port) == id).ToList();
            foreach (var r in same)
            {
                if (KeysEqual(r, offer, fp)) return Result.Known;
                previous = Describe(r);
                return Result.Changed;
            }
            if (any.Count > 0)
            {
                previous = string.Join("; ", any.Select(Describe));
                return Result.NewType;
            }
            return Result.New;
        }

        /// <summary>Inserisce o aggiorna la chiave di questo tipo e, se c'è il materiale, promuove eventuali righe v1.</summary>
        public static void Add(string path, Offer offer)
        {
            var id = KeyId(offer.Host, offer.Port);
            var fp = NormalizeFp(offer.Sha256);
            var lines = ReadAll(path).ToList();
            lines.RemoveAll(r => KeyId(r.Host, r.Port) == id && r.Type == offer.Type);
            lines.Add(new Record { Host = offer.Host.Trim().ToLowerInvariant(), Port = offer.Port, Type = offer.Type, Sha256 = fp, PublicKeyBase64 = string.IsNullOrEmpty(offer.PublicKeyBase64) ? null : offer.PublicKeyBase64 });
            Write(path, lines);
        }

        /// <summary>Riscrive il file in formato v2 dove possibile (le v1 restano v1 finché non si ha la chiave). Restituisce il numero di righe lette.</summary>
        public static int Migrate(string path)
        {
            if (!File.Exists(path)) return 0;
            var rec = ReadAll(path).ToList();
            Write(path, rec);
            return rec.Count;
        }

        public static IEnumerable<Record> ReadAll(string path)
        {
            if (!File.Exists(path)) yield break;
            foreach (var raw in File.ReadAllLines(path))
            {
                var l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                if (!TryParse(l, out var r) || r == null) continue;
                yield return r;
            }
        }

        public static bool TryParse(string line, out Record? rec)
        {
            rec = null;
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3) return false;
            var hp = p[0].Split(':');
            if (hp.Length < 2 || !int.TryParse(hp[^1], out var port)) return false;
            var host = string.Join(":", hp.Take(hp.Length - 1));
            var type = p[1];
            if (p.Length == 3 && (p[2].StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase) || !LooksBase64Key(p[2])))
            {
                rec = new Record { Host = host, Port = port, Type = type, Sha256 = NormalizeFp(p[2]) };
                return true;
            }
            // v2: host:port typo base64 SHA256:fp   (fp facoltativo ma atteso)
            var b64 = p[2];
            var fp = p.Length >= 4 ? NormalizeFp(p[3]) : "";
            rec = new Record { Host = host, Port = port, Type = type, Sha256 = fp, PublicKeyBase64 = b64 };
            return true;
        }

        public static string Format(Record r)
        {
            var id = KeyId(r.Host, r.Port);
            var fp = string.IsNullOrEmpty(r.Sha256) ? "" : " " + NormalizeFp(r.Sha256);
            if (!string.IsNullOrEmpty(r.PublicKeyBase64)) return $"{id} {r.Type} {r.PublicKeyBase64}{fp}";
            return $"{id} {r.Type} {NormalizeFp(r.Sha256)}";
        }

        private static void Write(string path, List<Record> rec)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) SafeIo.EnsureDir(dir);
            var body = new List<string>
            {
                "# iSINAPSi networKING - chiavi degli host SSH (TOFU). Non modificare a mano se non necessario.",
                "# Formato: host:porta tipo chiave-base64 SHA256:impronta",
            };
            body.AddRange(rec.Select(Format));
            SafeIo.WriteAllLines(path, body, new UTF8Encoding(false));
        }

        private static bool KeysEqual(Record r, Offer offer, string fp)
        {
            if (!string.IsNullOrEmpty(r.PublicKeyBase64) && !string.IsNullOrEmpty(offer.PublicKeyBase64))
                return string.Equals(r.PublicKeyBase64, offer.PublicKeyBase64, StringComparison.Ordinal);
            if (!string.IsNullOrEmpty(r.Sha256) && !string.IsNullOrEmpty(fp))
                return string.Equals(NormalizeFp(r.Sha256), fp, StringComparison.Ordinal);
            return false;
        }

        private static string Describe(Record r) => r.Type + " " + (string.IsNullOrEmpty(r.Sha256) ? "(senza impronta)" : r.Sha256);
        private static bool LooksBase64Key(string s) => s.Length >= 32 && s.All(c => char.IsLetterOrDigit(c) || c is '+' or '/' or '=');
    }
}
