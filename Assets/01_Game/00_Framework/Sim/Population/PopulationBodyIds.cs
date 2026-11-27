// PopulationBodyIds.cs
// Scope: translate the crowd catalog's civilian prefab id into the id the zombie catalog stores.
// A civilian prefab is named "Civilian_<race>_<seed>" by the civilian baker, while a zombie twin's
// catalog bodyId is "<race>_<seed>"; comparing the two whole can never match, so the population layer
// removes this one prefix before asking ZombieSpawner for a body. Unity-free on purpose: popsim2d and
// the EditMode tests link this file unchanged.

using System;

namespace Zombera.World.Population
{
    /// <summary>The one id transform between the civilian crowd catalog and the UMA zombie body catalog.</summary>
    public static class PopulationBodyIds
    {
        /// <summary>Prefix the civilian baker puts on every crowd prefab, and only on those prefabs.</summary>
        public const string CivilianPrefix = "Civilian_";

        /// <summary>
        ///     Maps a civilian prefab id to the zombie catalog id for the same body. Null and empty are
        ///     returned unchanged, an id that starts with <see cref="CivilianPrefix" /> loses that prefix,
        ///     and every other id is returned unchanged. The comparison is ordinal, so a lowercase
        ///     "civilian_" is a different id and is not touched.
        /// </summary>
        public static string ToZombieBodyId(string civilianBodyId)
        {
            if (string.IsNullOrEmpty(civilianBodyId)) return civilianBodyId;
            if (!civilianBodyId.StartsWith(CivilianPrefix, StringComparison.Ordinal)) return civilianBodyId;
            return civilianBodyId.Substring(CivilianPrefix.Length);
        }
    }
}
