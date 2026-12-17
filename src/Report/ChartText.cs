// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using SkiaSharp;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// alpha14.2: testo dei grafici più grande e controllato. <see cref="Size"/> aggiunge circa +2,5 pt ai caratteri piccoli
    /// (assi, etichette, valori, legende) in TUTTI i grafici (speed test, ping/jitter, qualità rete, Wi-Fi, test cavo,
    /// storico, tachimetro, mappa); i numeri grandi restano come sono. <see cref="Note"/> registra, solo durante i test,
    /// le scritte che escono dall'immagine (testo troncato) per verificarne l'assenza a ogni larghezza e DPI.
    /// </summary>
    public static class ChartText
    {
        public const float Boost = 2.5f;
        /// <summary>Corpo effettivo: +2,5 pt fino a 16, poi a scalare; da 26 in su invariato.</summary>
        public static float Size(float s) => s <= 0 ? s : s <= 16 ? s + Boost : s >= 26 ? s : s + Boost * (26 - s) / 10f;
        public static double Size(double s) => Size((float)s);

        [ThreadStatic] private static List<string>? _rec;
        /// <summary>Avvia la registrazione delle scritte fuori dall'immagine (test).</summary>
        public static List<string> Record() => _rec = new List<string>();
        public static void Stop() => _rec = null;
        /// <summary>Sospende la registrazione (misure su tele di servizio) e la riprende con <see cref="Resume"/>.</summary>
        public static List<string>? Pause() { var r = _rec; _rec = null; return r; }
        public static void Resume(List<string>? r) => _rec = r;

        /// <summary>Riquadro della scritta in coordinate del disegno (prima della scala) per testo allineato a sinistra/centro/destra.</summary>
        public static SKRect Box(string s, float x, float y, SKFont f, SKTextAlign a)
        {
            float w = f.MeasureText(s), l = a == SKTextAlign.Left ? x : a == SKTextAlign.Center ? x - w / 2 : x - w;
            return new SKRect(l, y - f.Size * 0.78f, l + w, y + f.Size * 0.22f);
        }
        public static void Note(SKCanvas c, string s, SKRect logical)
        {
            if (_rec == null || string.IsNullOrWhiteSpace(s)) return;
            var d = c.TotalMatrix.MapRect(logical); var clip = c.DeviceClipBounds;
            float tol = 1.5f * Math.Max(1f, c.TotalMatrix.ScaleX);
            if (d.Left < clip.Left - tol || d.Right > clip.Right + tol || d.Top < clip.Top - tol || d.Bottom > clip.Bottom + tol)
                _rec.Add($"«{s}» {d.Left:0},{d.Top:0}-{d.Right:0},{d.Bottom:0} fuori da {clip.Width}x{clip.Height}");
        }
        public static void Draw(SKCanvas c, string s, float x, float y, SKTextAlign a, SKFont f, SKPaint p)
        {
            c.DrawText(s, x, y, a, f, p);
            if (_rec != null) Note(c, s, Box(s, x, y, f, a));
        }
    }
}
