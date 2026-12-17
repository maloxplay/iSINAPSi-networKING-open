// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Linq;

namespace ISinapsiNetworking.Net.Cctv
{
    /// <summary>16.15 · Produttori di telecamere riconosciuti dal nome registrato del MAC (tabella OUI IEEE inclusa nell'app, senza Internet).
    /// «Dedicato» = il produttore fa soprattutto telecamere: l'apparato viene elencato anche senza porte aperte.
    /// «Condiviso» = il produttore fa anche telefoni, router o altri apparati (TP-Link, Xiaomi): serve almeno una porta video aperta o un servizio video.</summary>
    public static class CameraOui
    {
        static readonly (string word, string brand, bool dedicated)[] Table =
        {
            ("ezviz", "EZVIZ", true), ("hikvision", "Hikvision", true), ("dahua", "Dahua", true), ("imou", "Imou", true),
            ("reolink", "Reolink", true), ("foscam", "Foscam", true), ("uniview", "Uniview", true), ("zhejiang uniview", "Uniview", true),
            ("hanwha", "Hanwha", true), ("axis communications", "Axis", true), ("vivotek", "Vivotek", true), ("milesight", "Milesight", true),
            ("amcrest", "Amcrest", true), ("lorex", "Lorex", true), ("annke", "Annke", true), ("eufy", "Eufy", true),
            ("xiaoyi", "Yi", true), ("yi technology", "Yi", true),
            ("tp-link", "TP-Link", false), ("xiaomi", "Xiaomi", false),
        };

        /// <summary>Marca di telecamere dal nome OUI, oppure "" se non è un produttore di telecamere.</summary>
        public static (string brand, bool dedicated) Match(string ouiName)
        {
            var t = (ouiName ?? "").ToLowerInvariant();
            if (t.Length == 0) return ("", false);
            foreach (var e in Table) if (t.Contains(e.word, StringComparison.Ordinal)) return (e.brand, e.dedicated);
            return ("", false);
        }

        /// <summary>Indicazione semplice per attivare lo streaming locale, per marca.</summary>
        public static string Hint(string brand) => brand switch
        {
            "EZVIZ" => "EZVIZ: nell'app EZVIZ apri la telecamera, poi Impostazioni e attiva «Visualizzazione live LAN» / RTSP (su alcuni modelli è in Impostazioni avanzate). Utente: admin. Password: il codice di verifica di 6 lettere sull'etichetta della telecamera.",
            "TP-Link" => "Tapo: nell'app Tapo apri la telecamera, poi Impostazioni avanzate > Account telecamera e crea un utente e una password per lo streaming locale. Poi usa rtsp://IP:554/stream1 (alta qualità) o /stream2.",
            _ => "",
        };
    }
}
