#region

using System;
using System.Collections.Generic;
using UnityEngine;

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     Runtime list of shipped wardrobe recipes the player may spawn in, baked by
    ///     <c>PlayerOutfitPoolBuilder</c> and consumed by <see cref="PlayerOutfitPicker" />.
    /// </summary>
    /// <remarks>
    ///     THIN BY DESIGN. The asset stores rows and nothing else; every selection rule lives in the pure picker.
    ///     <see cref="Entries" /> is never null, so a missing or freshly-created asset reads as an empty pool and
    ///     the spawner simply wears whatever the avatar already had.
    /// </remarks>
    [CreateAssetMenu(menuName = "Zombera/Zombies/Player Outfit Pool")]
    public sealed class PlayerOutfitPool : ScriptableObject
    {
        /// <summary>The Resources name the spawner loads.</summary>
        public const string ResourcesName = "PlayerOutfitPool";

        private static readonly PlayerOutfitPoolEntry[] EmptyEntries = Array.Empty<PlayerOutfitPoolEntry>();

        [SerializeField] private List<PlayerOutfitPoolEntry> _entries = new();

        /// <summary>Baked rows. Never null; an unassigned list reads as empty.</summary>
        public IReadOnlyList<PlayerOutfitPoolEntry> Entries =>
            (IReadOnlyList<PlayerOutfitPoolEntry>)_entries ?? EmptyEntries;

        /// <summary>Replaces the baked rows. Called by the editor builder only.</summary>
        public void SetEntries(List<PlayerOutfitPoolEntry> entries)
        {
            _entries = entries ?? new List<PlayerOutfitPoolEntry>();
        }

        /// <summary>Loads the baked pool from Resources, or null when the asset has not been built yet.</summary>
        public static PlayerOutfitPool LoadDefault()
        {
            return Resources.Load<PlayerOutfitPool>(ResourcesName);
        }
    }
}
