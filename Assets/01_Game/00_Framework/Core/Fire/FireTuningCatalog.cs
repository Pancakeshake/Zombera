// Scope: F1a fire core - string-keyed registry of FireTuning presets and asset overrides.
using System;
using System.Collections.Generic;

namespace Zombera.Fire
{
    /// <summary>
    ///     Maps a stable preset key to the <see cref="FireTuning" /> it resolves to. The five built-in
    ///     keys cover the shipped presets; <see cref="Register" /> lets a <c>FireDef</c> asset override one
    ///     without changing the call sites that already name the key.
    /// </summary>
    public static class FireTuningCatalog
    {
        public const string CampfireKey = "campfire";
        public const string FireplaceKey = "fireplace";
        public const string MolotovKey = "molotov";
        public const string WreckBigKey = "wreck_big";
        public const string BarrelMediumKey = "barrel_medium";

        private static readonly Dictionary<string, FireTuning> ByKey = new(StringComparer.Ordinal)
        {
            { CampfireKey, FireTuning.Campfire },
            { FireplaceKey, FireTuning.Fireplace },
            { MolotovKey, FireTuning.Molotov },
            { WreckBigKey, FireTuning.WreckBig },
            { BarrelMediumKey, FireTuning.BarrelMedium },
        };

        /// <summary>Replaces the tuning a key resolves to. Null keys and tunings are ignored.</summary>
        public static void Register(string key, FireTuning tuning)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (tuning == null) return;

            ByKey[key] = tuning;
        }

        /// <summary>False for an unknown or null key; the out value is null in that case.</summary>
        public static bool TryGet(string key, out FireTuning tuning)
        {
            tuning = null;
            if (string.IsNullOrEmpty(key)) return false;

            return ByKey.TryGetValue(key, out tuning) && tuning != null;
        }
    }
}
