// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// DataContractJsonSerializer NON esegue costruttori né inizializzatori (crea gli oggetti con GetUninitializedObject):
    /// i campi assenti nel JSON di una versione precedente restano null/0. <see cref="Apply{T}"/> (chiamato da [OnDeserializing])
    /// rimette i valori predefiniti prima della lettura; <see cref="Sanitize"/> (dopo la lettura) sostituisce i null espliciti
    /// ("Campo": null) delle proprietà non annullabili e toglie gli elementi null dalle liste.
    /// </summary>
    public static class DataDefaults
    {
        private static IEnumerable<PropertyInfo> Members(Type t) =>
            t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
             .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && p.IsDefined(typeof(DataMemberAttribute), true));

        public static void Apply<T>(T target) where T : class, new()
        {
            var fresh = new T();
            foreach (var p in Members(typeof(T))) p.SetValue(target, p.GetValue(fresh));
        }

        public static T Sanitize<T>(T obj) where T : class
        {
            Sanitize((object)obj, 0);
            return obj;
        }

        private static readonly NullabilityInfoContext Nullability = new NullabilityInfoContext();

        private static void Sanitize(object? o, int depth)
        {
            if (o == null || depth > 8) return;
            var t = o.GetType();
            if (!t.IsDefined(typeof(DataContractAttribute), false)) return;
            object? fresh = null;
            foreach (var p in Members(t))
            {
                var v = p.GetValue(o);
                bool nullable;
                try { nullable = Nullability.Create(p).ReadState == NullabilityState.Nullable; } catch { nullable = false; }
                if (v == null)
                {
                    if (nullable) continue;
                    if (p.PropertyType == typeof(string)) { p.SetValue(o, ""); continue; }
                    fresh ??= Activator.CreateInstance(t);
                    var def = fresh != null ? p.GetValue(fresh) : null;
                    if (def == null && p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>)) def = Activator.CreateInstance(p.PropertyType);
                    if (def != null) p.SetValue(o, def);
                    continue;
                }
                if (v is IList list && p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
                {
                    for (int i = list.Count - 1; i >= 0; i--) if (list[i] == null) list.RemoveAt(i);
                    foreach (var item in list) Sanitize(item, depth + 1);
                }
                else if (!p.PropertyType.IsValueType && p.PropertyType != typeof(string)) Sanitize(v, depth + 1);
            }
        }
    }
}
