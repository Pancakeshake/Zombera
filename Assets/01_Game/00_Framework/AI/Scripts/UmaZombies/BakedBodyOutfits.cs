// BakedBodyOutfits.cs
// Runtime doorway to the baked outfit table: loads Resources/BakedBodyOutfitTable once and warns once
// when it is absent, so a missing bake never turns every corpse/recruit lookup into a log storm.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.AI
{
    /// <summary>Static accessor over the one baked-body outfit table in Resources.</summary>
    public static class BakedBodyOutfits
    {
        private static BakedBodyOutfitTable _table;
        private static bool _loadAttempted;

        /// <summary>Fills <paramref name="into" /> with a baked body's slots, or returns false.</summary>
        public static bool TryGetOutfit(string bodyId, List<BakedBodyOutfitSlot> into, out string raceSuffix)
        {
            var table = LoadOnce();
            if (table != null) return table.TryGetOutfit(bodyId, into, out raceSuffix);

            raceSuffix = string.Empty;
            into?.Clear();
            return false;
        }

        /// <summary>Returns a baked body's appearance JSON, or false when the table or body is absent.</summary>
        public static bool TryGetAppearanceJson(string bodyId, out string json)
        {
            var table = LoadOnce();
            if (table != null) return table.TryGetAppearanceJson(bodyId, out json);

            json = null;
            return false;
        }

        private static BakedBodyOutfitTable LoadOnce()
        {
            if (_loadAttempted) return _table;

            _loadAttempted = true;
            _table = Resources.Load<BakedBodyOutfitTable>(BakedBodyOutfitTable.ResourcesName);
            if (_table == null)
                Debug.LogWarning("[BakedBodyOutfits] Resources/" + BakedBodyOutfitTable.ResourcesName +
                                 " is missing; baked outfit lookups will return false.");
            return _table;
        }
    }
}
