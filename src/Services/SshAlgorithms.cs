// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ISinapsiNetworking.Core;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace ISinapsiNetworking
{
    /// <summary>Applica <see cref="SshPolicy"/> a un ConnectionInfo di SSH.NET e legge lo stato dello strict kex.</summary>
    internal static class SshAlgorithms
    {
        public static void Apply(ConnectionInfo ci, bool legacy)
        {
            Reorder(ci.KeyExchangeAlgorithms, SshPolicy.KexPreferred, SshPolicy.KexLegacyTail, legacy);
            Reorder(ci.Encryptions, SshPolicy.CipherPreferred, SshPolicy.CipherLegacyTail, legacy);
            Reorder(ci.HmacAlgorithms, SshPolicy.MacPreferred, SshPolicy.MacLegacyTail, legacy);
            Reorder(ci.HostKeyAlgorithms, SshPolicy.HostKeyPreferred, SshPolicy.HostKeyLegacyTail, legacy);
        }

        private static void Reorder<T>(IDictionary<string, T> dict, IReadOnlyList<string> preferred, IReadOnlyList<string> weakTail, bool legacy)
        {
            var map = dict.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            var order = SshPolicy.Offer(map.Keys, preferred, weakTail, legacy);
            dict.Clear();
            foreach (var k in order) dict[k] = map[k];
        }

        public static bool? TryGetStrictKex(SshClient client)
        {
            try
            {
                const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object? session = null;
                for (var t = client.GetType(); t != null && session == null; t = t.BaseType)
                {
                    session = t.GetProperty("Session", f)?.GetValue(client)
                           ?? t.GetField("_session", f)?.GetValue(client)
                           ?? t.GetField("Session", f)?.GetValue(client);
                }
                if (session == null) return null;
                for (var t = session.GetType(); t != null; t = t.BaseType)
                {
                    var fld = t.GetField("_isStrictKex", f) ?? t.GetField("IsStrictKex", f);
                    if (fld != null && fld.FieldType == typeof(bool)) return (bool)fld.GetValue(session)!;
                    var prop = t.GetProperty("IsStrictKex", f) ?? t.GetProperty("StrictKex", f);
                    if (prop != null && prop.PropertyType == typeof(bool)) return (bool?)prop.GetValue(session);
                }
                return null;
            }
            catch { return null; }
        }

        public static KnownHosts.Offer ToOffer(string host, int port, HostKeyEventArgs e) => new KnownHosts.Offer
        {
            Host = host,
            Port = port,
            Type = e.HostKeyName,
            Sha256 = e.FingerPrintSHA256,
            PublicKeyBase64 = e.HostKey != null && e.HostKey.Length > 0 ? Convert.ToBase64String(e.HostKey) : null,
        };
    }
}
