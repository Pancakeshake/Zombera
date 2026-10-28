#region

using System;

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     One row of <see cref="PlayerOutfitPool" />: a shipped <c>UMAWardrobeRecipe</c> reduced to the facts
    ///     the player-outfit pick needs.
    /// </summary>
    /// <remarks>
    ///     DATA ONLY, NO UNITY OBJECT. The pool is baked by <c>PlayerOutfitPoolBuilder</c> at edit time from the
    ///     recipe assets, and this row carries no asset reference so <see cref="PlayerOutfitPicker" /> stays pure
    ///     and testable without an asset database. The builder records the recipe's own facts; nothing here is
    ///     hand-maintained.
    /// </remarks>
    [Serializable]
    public sealed class PlayerOutfitPoolEntry
    {
        /// <summary>Recipe asset name, as UMA resolves a wardrobe item.</summary>
        public string recipeName;

        /// <summary>The recipe's own <c>wardrobeSlot</c> (Chest, Legs, Feet, Helmet, Cape, Shoulders, ...).</summary>
        public string wardrobeSlot;

        /// <summary>Races the recipe declares. Empty means "no restriction", as UMA treats it.</summary>
        public string[] races;

        /// <summary>True when the recipe's <c>HideTags</c> contains "Torso".</summary>
        public bool hidesTorso;
    }
}
