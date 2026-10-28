// BakedBodyOutfitIndex.cs
// Pure lookup index over BakedBodyOutfitEntry rows: no UnityEditor and no native Unity calls, so the
// offline harness proves hit, miss, race suffix and list-reuse behaviour without the editor.

using System;
using System.Collections.Generic;

namespace Zombera.AI
{
    /// <summary>Body-id keyed index; the dictionary is built once, on construction.</summary>
    public sealed class BakedBodyOutfitIndex
    {
        private readonly Dictionary<string, BakedBodyOutfitEntry> _byBodyId;

        public BakedBodyOutfitIndex(IReadOnlyList<BakedBodyOutfitEntry> entries)
        {
            _byBodyId = new Dictionary<string, BakedBodyOutfitEntry>(StringComparer.OrdinalIgnoreCase);
            if (entries == null) return;

            // First row wins, so a duplicate body id can never flip the answer between rebuilds.
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.bodyId)) continue;
                if (_byBodyId.ContainsKey(entry.bodyId)) continue;

                _byBodyId.Add(entry.bodyId, entry);
            }
        }

        /// <summary>Number of distinct body ids the index can answer for.</summary>
        public int Count => _byBodyId.Count;

        /// <summary>
        ///     Fills <paramref name="into" /> with the body's slots. The list is always cleared first and no
        ///     per-slot object is allocated beyond what the list itself needs.
        /// </summary>
        public bool TryGetOutfit(string bodyId, List<BakedBodyOutfitSlot> into, out string raceSuffix)
        {
            raceSuffix = string.Empty;
            if (into == null) return false;

            into.Clear();
            if (!TryFind(bodyId, out var entry)) return false;

            Fill(entry, into);
            raceSuffix = entry.raceSuffix ?? string.Empty;
            return true;
        }

        /// <summary>Returns the body's captured appearance JSON; false when it has none.</summary>
        public bool TryGetAppearanceJson(string bodyId, out string json)
        {
            json = null;
            if (!TryFind(bodyId, out var entry)) return false;

            json = entry.appearanceJson;
            return !string.IsNullOrEmpty(json);
        }

        private bool TryFind(string bodyId, out BakedBodyOutfitEntry entry)
        {
            entry = null;
            return !string.IsNullOrEmpty(bodyId) && _byBodyId.TryGetValue(bodyId, out entry);
        }

        private static void Fill(BakedBodyOutfitEntry entry, List<BakedBodyOutfitSlot> into)
        {
            var slots = entry.slots;
            var recipes = entry.recipeNames;
            if (slots == null || recipes == null) return;

            var count = Math.Min(slots.Length, recipes.Length);
            for (var i = 0; i < count; i++)
            {
                var recipe = recipes[i] ?? string.Empty;
                into.Add(new BakedBodyOutfitSlot(slots[i] ?? string.Empty, recipe,
                    WardrobeRecipeRules.ToBaseName(recipe)));
            }
        }
    }
}
