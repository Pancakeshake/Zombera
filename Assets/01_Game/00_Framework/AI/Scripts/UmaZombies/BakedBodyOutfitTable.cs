// BakedBodyOutfitTable.cs
// The authored table runtime code reads from Resources/BakedBodyOutfitTable: one row per baked body,
// holding its wardrobe and captured appearance. The lookup itself lives in the pure BakedBodyOutfitIndex.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.AI
{
    /// <summary>Rows of baked-body outfits plus the lazily built lookup index over them.</summary>
    [CreateAssetMenu(menuName = "Zombera/Zombies/Baked Body Outfit Table")]
    public sealed class BakedBodyOutfitTable : ScriptableObject
    {
        /// <summary>The Resources name runtime code loads.</summary>
        public const string ResourcesName = "BakedBodyOutfitTable";

        [SerializeField] private List<BakedBodyOutfitEntry> _entries = new();

        // Not serialized: Unity drops it on reload, so the dictionary is rebuilt once per domain.
        private BakedBodyOutfitIndex _index;

        /// <summary>Authored rows. Never null; an unassigned list reads as empty.</summary>
        public IReadOnlyList<BakedBodyOutfitEntry> Entries =>
            (IReadOnlyList<BakedBodyOutfitEntry>)_entries ?? Array.Empty<BakedBodyOutfitEntry>();

        /// <summary>Fills <paramref name="into" /> with the body's slots and returns its race suffix.</summary>
        public bool TryGetOutfit(string bodyId, List<BakedBodyOutfitSlot> into, out string raceSuffix)
        {
            return Index.TryGetOutfit(bodyId, into, out raceSuffix);
        }

        /// <summary>Returns the body's captured appearance JSON, or false when the body is unknown.</summary>
        public bool TryGetAppearanceJson(string bodyId, out string json)
        {
            return Index.TryGetAppearanceJson(bodyId, out json);
        }

        /// <summary>Editor builder use only: replaces the rows and drops the cached lookup.</summary>
        public void SetEntries(List<BakedBodyOutfitEntry> entries)
        {
            _entries = entries ?? new List<BakedBodyOutfitEntry>();
            _index = null;
        }

        private BakedBodyOutfitIndex Index => _index ??= new BakedBodyOutfitIndex(Entries);
    }
}
