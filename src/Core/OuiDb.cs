// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Produttore dal MAC: registro pubblico IEEE MA-L (https://standards-oui.ieee.org/oui/oui.csv), salvato in build come
    /// "OUI esadecimale TAB organizzazione" compresso gzip. I MAC con il bit "localmente amministrato" (es. MAC casuali
    /// di telefoni e Windows) non hanno un produttore registrato.
    /// </summary>
    public sealed class OuiDb
    {
        private readonly Dictionary<string, string> _map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public int Count => _map.Count;

        public static OuiDb Load(Stream gz)
        {
            var db = new OuiDb();
            using (var z = new GZipStream(gz, CompressionMode.Decompress))
            using (var r = new StreamReader(z, Encoding.UTF8))
            {
                string? line;
                while ((line = r.ReadLine()) != null)
                {
                    var t = line.IndexOf('\t');
                    if (t == 6) db._map[line.Substring(0, 6)] = line.Substring(7);
                }
            }
            return db;
        }

        public string Lookup(string mac)
        {
            var hex = new StringBuilder();
            foreach (var c in mac ?? "") if (Uri.IsHexDigit(c)) hex.Append(char.ToUpperInvariant(c));
            if (hex.Length < 6) return "";
            var first = Convert.ToInt32(hex.ToString(0, 2), 16);
            if ((first & 0x02) != 0) return "(MAC locale/casuale)";
            return _map.TryGetValue(hex.ToString(0, 6), out var v) ? v : "";
        }
    }
}
