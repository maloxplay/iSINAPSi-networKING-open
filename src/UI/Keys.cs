// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// Navigazione da tastiera (alpha3): gruppi con un solo punto di TAB e frecce, Invio = anteprima, Esc = annulla le modifiche
    /// del campo, focus visibile ben contrastato.
    /// </summary>
    internal static class Keys
    {
        /// <summary>
        /// Contenitore con un solo punto di TAB (KeyboardNavigation.TabNavigation = Once): TAB entra sull'opzione scelta
        /// (o sull'ultimo pulsante usato), le frecce si spostano tra le voci; per le RadioButton la freccia cambia anche la scelta.
        /// </summary>
        public static void Group(Panel p)
        {
            KeyboardNavigation.SetTabNavigation(p, KeyboardNavigationMode.Once);
            void Active()
            {
                var items = Items(p);
                var act = items.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true) ?? items.FirstOrDefault();
                if (act != null) KeyboardNavigation.SetTabOnceActiveElement(p, act);
            }
            foreach (var r in p.Children.OfType<RadioButton>()) r.IsCheckedChanged += (o, e) => Active();
            foreach (var b in p.Children.OfType<Button>()) b.GotFocus += (o, e) => KeyboardNavigation.SetTabOnceActiveElement(p, b);
            p.AttachedToVisualTree += (o, e) => Active();
            Active();
            p.AddHandler(InputElement.KeyDownEvent, (o, e) =>
            {
                int dir = e.Key switch { Key.Right or Key.Down => 1, Key.Left or Key.Up => -1, _ => 0 };
                if (dir == 0 || e.KeyModifiers != KeyModifiers.None) return;
                var items = Items(p); if (items.Count < 2) return;
                var cur = (e.Source as Visual)?.FindAncestorOfType<Control>(true);
                while (cur != null && !items.Contains(cur)) cur = cur.GetVisualParent() as Control;
                int i = cur != null ? items.IndexOf(cur) : -1;
                var next = items[((i < 0 ? 0 : i + dir) % items.Count + items.Count) % items.Count];
                next.Focus(NavigationMethod.Directional);
                if (next is RadioButton rb) rb.IsChecked = true;
                e.Handled = true;
            });
        }

        private static List<Control> Items(Panel p) =>
            p.Children.OfType<Control>().Where(c => (c is Button || c is RadioButton || c is ToggleButton) && c.IsEffectivelyEnabled && c.IsVisible).ToList();

        /// <summary>
        /// Campo modificabile: memorizza il valore all'ingresso del focus; Esc lo ripristina (annulla le modifiche del campo);
        /// Invio chiama l'anteprima (mai "Applica"). Nei campi multiriga Invio va a capo e l'anteprima è Ctrl+Invio.
        /// </summary>
        public static void Field(Control c, Func<object?> get, Action<object?> set, Action preview, bool enterIsNewLine = false)
        {
            object? orig = null; bool has = false;
            c.PropertyChanged += (o, e) =>
            {
                if (e.Property != InputElement.IsKeyboardFocusWithinProperty) return;
                if (c.IsKeyboardFocusWithin) { orig = get(); has = true; } else has = false;
            };
            c.AddHandler(InputElement.KeyDownEvent, (o, e) =>
            {
                if (e.Key != Key.Escape || !has) return;
                if (c is ComboBox cb && cb.IsDropDownOpen) return; // Esc chiude prima l'elenco
                set(orig);
                if (c is TextBox tb) tb.CaretIndex = tb.Text?.Length ?? 0;
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
            c.AddHandler(InputElement.KeyDownEvent, (o, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Return) return;
                if (c is ComboBox) return; // Invio su un elenco lo apre/chiude
                if (enterIsNewLine && (e.KeyModifiers & KeyModifiers.Control) == 0) return;
                e.Handled = true;
                Dispatcher.UIThread.Post(() => { has = true; orig = orig ?? get(); preview(); });
            }, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        /// <summary>Colore del riquadro di focus: lime #B0FF00 (contrasto oltre 14:1 sugli sfondi scuri, WCAG 2.4.7 / 1.4.11).</summary>
        public const string FocusColor = "#B0FF00";

        /// <summary>Riquadro di focus da tastiera (FocusAdorner: compare solo con TAB/frecce/Alt, non col mouse).</summary>
        public static Style FocusStyle() => new Style(x => x.Is<Control>())
        {
            Setters =
            {
                new Setter(Control.FocusAdornerProperty, new FuncTemplate<Control>(() => new Border
                {
                    BorderBrush = new SolidColorBrush(Color.Parse(FocusColor)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(4), Margin = new Thickness(-3), IsHitTestVisible = false,
                })),
            },
        };
    }
}
