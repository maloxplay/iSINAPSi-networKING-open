// SPDX-License-Identifier: GPL-3.0-only
using System;
using SkiaSharp;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// alpha15 (t708u): sfondo dei grafici negli export HTML e PDF, a scelta tra nero e bianco. L'impostazione sta in
    /// Informazioni (preferenze, persistente in dati.json). Predefinito: bianco, già usato nei report pensati per la stampa
    /// (test cavo, Wi-Fi, storico speed test, mappa). I grafici a schermo restano sul tema scuro; il CSV non ha grafici.
    /// Su bianco la palette è scura e satura (niente verde lime #B0FF00): assi, griglie, etichette e legende restano leggibili anche in stampa.
    /// </summary>
    public static class ChartExport
    {
        /// <summary>true = sfondo bianco (stampa); false = sfondo nero (come a schermo).</summary>
        public static bool Light { get; set; } = true;

        /// <summary>Allinea il valore corrente alle preferenze salvate (chiamato all'avvio e quando si salva l'impostazione).</summary>
        public static void Apply(bool light) => Light = light;

        public static CableCharts.Theme Theme => Light ? CableCharts.Light : CableCharts.Dark;
        public static MapTheme Map => Light ? MapTheme.Print : MapTheme.Dark;

        public static SKColor Bg => Light ? SKColors.White : SKColor.Parse("#050A07");
        public static SKColor Plot => Light ? SKColor.Parse("#FBFDF7") : SKColor.Parse("#0B140E");
        public static SKColor Grid => Light ? SKColor.Parse("#CBD5E1") : SKColor.Parse("#16241A");
        public static SKColor Text => Light ? SKColor.Parse("#0F172A") : SKColor.Parse("#E2FBE0");
        public static SKColor Dim => Light ? SKColor.Parse("#334155") : SKColor.Parse("#7C9A84");
        /// <summary>Verde del tema: su nero il lime Matrix; su bianco un verde oliva scuro, mai #B0FF00.</summary>
        public static SKColor Lime => Light ? SKColor.Parse("#3F6B00") : SKColor.Parse("#B0FF00");
        public static SKColor Violet => Light ? SKColor.Parse("#5B21B6") : SKColor.Parse("#A78BFA");
        public static SKColor Cyan => Light ? SKColor.Parse("#0E7490") : SKColor.Parse("#00E5FF");
        public static SKColor Sky => Light ? SKColor.Parse("#0369A1") : SKColor.Parse("#38BDF8");
        public static SKColor Orange => Light ? SKColor.Parse("#C2410C") : SKColor.Parse("#F5A623");
        public static SKColor Amber => Light ? SKColor.Parse("#B45309") : SKColor.Parse("#FFA000");
        public static SKColor Red => Light ? SKColor.Parse("#B91C1C") : SKColor.Parse("#FF5C5C");
        public static SKColor Magenta => Light ? SKColor.Parse("#A21CAF") : SKColor.Parse("#FF4FD8");
        public static SKColor Blue => Light ? SKColor.Parse("#1D4ED8") : SKColor.Parse("#60A5FA");
        public static SKColor LabelBg => Light ? SKColor.Parse("#F1F5F9") : SKColor.Parse("#0B140E");

        public static SKColor Event(string kind) => kind switch
        {
            "Picco" => Light ? SKColor.Parse("#B91C1C") : SKColor.Parse("#FF5C5C"),
            "Jitter" => Light ? SKColor.Parse("#A16207") : SKColor.Parse("#FFD43B"),
            "Perdita" => Light ? SKColor.Parse("#C2410C") : SKColor.Parse("#FF7A45"),
            "Interruzione" => Light ? SKColor.Parse("#9F1239") : SKColor.Parse("#E11D48"),
            "Bufferbloat" => Light ? SKColor.Parse("#B45309") : SKColor.Parse("#F59E0B"),
            "Roaming Wi-Fi" => Light ? SKColor.Parse("#9F1239") : SKColor.Parse("#FF2D2D"),
            _ => Light ? SKColor.Parse("#0F172A") : SKColors.White
        };

        public static SKColor Latency(double ms)
        {
            if (ms < 0) return Red;
            if (ms < 20) return Light ? SKColor.Parse("#166534") : SKColor.Parse("#4ADE80");
            if (ms < 50) return Lime;
            if (ms < 100) return Light ? SKColor.Parse("#A16207") : SKColor.Parse("#FACC15");
            if (ms < 200) return Orange;
            return Red;
        }

        public static SKColor[] Series => Light
            ? new[] { SKColor.Parse("#0E7490"), SKColor.Parse("#B45309"), SKColor.Parse("#A21CAF"), SKColor.Parse("#3F6B00"), SKColor.Parse("#1D4ED8"), SKColor.Parse("#B91C1C") }
            : new[] { SKColor.Parse("#00E5FF"), SKColor.Parse("#FFA000"), SKColor.Parse("#FF4FD8"), SKColor.Parse("#B0FF00"), SKColor.Parse("#60A5FA"), SKColor.Parse("#F87171") };

        /// <summary>Luminanza relativa WCAG di un colore (per i test di contrasto).</summary>
        public static double Lum(SKColor c)
        {
            double L(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * L(c.Red) + 0.7152 * L(c.Green) + 0.0722 * L(c.Blue);
        }
        public static double Contrast(SKColor a, SKColor b) { var la = Lum(a); var lb = Lum(b); return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05); }

        /// <summary>Frazione di pixel chiari (luminanza &gt; 0,85) in un PNG: su bianco lo sfondo è chiaro, su nero no.</summary>
        public static double BrightShare(byte[] png)
        {
            using var bmp = SKBitmap.Decode(png);
            if (bmp == null || bmp.Width * bmp.Height == 0) return 0;
            int n = 0;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                    if (Lum(bmp.GetPixel(x, y)) > 0.85) n++;
            return n / (double)(bmp.Width * bmp.Height);
        }
    }
}
