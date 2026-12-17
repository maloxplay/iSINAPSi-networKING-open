// SPDX-License-Identifier: GPL-3.0-only
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace ISinapsiNetworking.UI
{
    /// <summary>alpha16.9: giustifica i testi a capo dell'interfaccia (Avalonia non sillaba: le parole non vengono spezzate).</summary>
    public static class JustifyUi
    {
        /// <summary>Classi per escludere (nojust) o forzare (justify) un testo.</summary>
        public const string NoClass = "nojust", YesClass = "justify";

        public static void Apply(TextBlock t)
        {
            if (t.Classes.Contains(NoClass)) return;
            if (t.TextAlignment == TextAlignment.Center || t.TextAlignment == TextAlignment.Right || t.TextAlignment == TextAlignment.Justify) return;
            if (t.TextWrapping == TextWrapping.NoWrap) return;
            if (IsMono(t.FontFamily)) return;
            if (!t.Classes.Contains(YesClass))
                foreach (var a in t.GetVisualAncestors())
                {
                    if (a is Button || a is TabItem || a is DataGridCell || a is DataGridColumnHeader || a is MenuItem || a is ComboBoxItem || a is ListBoxItem || a is TreeViewItem) return;
                }
            t.TextAlignment = TextAlignment.Justify;
        }

        private static bool IsMono(FontFamily? f)
        {
            var n = f?.Name ?? "";
            return n.IndexOf("Mono", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Consol", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Courier", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
