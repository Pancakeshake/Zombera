// Pure layer-merge rule for Animation Rigging builders. Kept Unity-free so the offline tests can link it.
using System;
using System.Collections.Generic;

namespace Zombera.Combat.Firearms
{
    /// <summary>
    ///     Keeps every layer another rig already registered and appends the caller's layer only once.
    ///     Both build orders (katana first or support-hand first) therefore end with both layers.
    /// </summary>
    public static class LayerMergeRule
    {
        public static bool AppendIfMissing<T, TKey>(IList<T> layers, T candidate, Func<T, TKey> keyOf)
        {
            if (layers == null || candidate == null || keyOf == null) return false;

            var key = keyOf(candidate);
            for (var i = 0; i < layers.Count; i++)
            {
                var existing = layers[i];
                if (existing == null) continue;
                if (EqualityComparer<TKey>.Default.Equals(keyOf(existing), key)) return false;
            }

            layers.Add(candidate);
            return true;
        }
    }
}
