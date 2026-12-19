// SPDX-License-Identifier: GPL-3.0-only
namespace ISinapsiNetworking
{
    /// <summary>Nome del prodotto: unico punto da modificare nel codice per un cambio di nome (vedi nome/ricerca-nome.md).</summary>
    internal static class Brand
    {
        /// <summary>Nome completo: va sempre usato per intero, mai "networKING" da solo.</summary>
        /// <summary>alpha16.10: nome visualizzato secondo la convenzione «iSINAPSi | &lt;Prodotto&gt;» (exe, cartelle e ZIP restano iSINAPSi-networKING).</summary>
        public const string Name = "iSINAPSi | networKING";
        public const string NameTm = "iSINAPSi | networKING";
        public const string Slug = "iSINAPSi-networKING";
        public const string Version = "0.1.0-alpha16.21-gpl";
        /// <summary>
        /// 16.10: ETICHETTA DEL CANALE, unico punto da cambiare. Vuota = nessuna etichetta (come ora); per esempio "beta" mostra
        /// «0.1.0-alpha16.18-gpl beta» nel titolo della finestra, nell'intestazione e in Informazioni. Non cambia nomi di exe, cartelle e ZIP.
        /// </summary>
        public const string Stage = "";
        /// <summary>Versione mostrata nell'interfaccia: <see cref="Version"/> più l'eventuale <see cref="Stage"/>.</summary>
        public static string VersionLabel => string.IsNullOrEmpty(Stage) ? Version : Version + " " + Stage;
        public const string Tagline = "Il coltellino svizzero per le reti";
        /// <summary>alpha16.10: scopo del prodotto (Informazioni, note di rilascio).</summary>
        public const string Purpose = "networKING è un software per valutare le prestazioni, gestire la manutenzione, ottimizzare e aggiornare sistemi di rete a cablaggio strutturato, cablati e wireless.";
        /// <summary>16.18: origine territoriale della suite iSINAPSi.</summary>
        public const string Origin = "iSINAPSi | networKING fa parte dei primi software creati nel piccolo Comune di Sigillo (PG).";
        /// <summary>16.21: collaborazione.</summary>
        public const string Credits = "Con l'aiuto e la collaborazione di Simone Gubinelli.";
        /// <summary>Firma obbligatoria (regola di Manuele): sempre "iSINAPSi" + "developed by Manuele Cesarini overnext" (overnext minuscolo).</summary>
        public const string Signature = "iSINAPSi";
        /// <summary>Dicitura predefinita (interfaccia e file senza personalizzazione).</summary>
        public const string Powered = "developed by Manuele Cesarini overnext";
        /// <summary>alpha16.7: dicitura del piè di pagina quando la «Personalizzazione report» è compilata.</summary>
        public const string PoweredCustom = "developed by iSINAPSi";
        /// <summary>Firma dell'interfaccia (mai personalizzata: nella 16.7 solo i file generati cambiano).</summary>
        public const string UiFooter = Signature + " · " + Powered;
        /// <summary>Firma dei file generati: predefinita «iSINAPSi · developed by Manuele Cesarini overnext»; con la personalizzazione compilata «developed by iSINAPSi».</summary>
        public static string Credit => Core.ReportBranding.Active ? PoweredCustom : UiFooter;
        /// <summary>Piè di pagina dei file generati (testo semplice).</summary>
        public static string ReportFooter => Credit;
        /// <summary>Come <see cref="Credit"/> in HTML: «iSINAPSi» in grassetto nella versione predefinita.</summary>
        public static string CreditHtml => Core.ReportBranding.Active ? System.Net.WebUtility.HtmlEncode(PoweredCustom) : "<b>" + System.Net.WebUtility.HtmlEncode(Signature) + "</b> · " + System.Net.WebUtility.HtmlEncode(Powered);
        public const string Copyright = "© 2026 iSINAPSi - developed by Manuele Cesarini overnext";
    }
}
