// BakedBodyOutfitEntry.cs
// One baked body's outfit and captured appearance, authored into BakedBodyOutfitTable so runtime
// systems (corpse loot, recruiting) can read what the body wears without the editor.

using System;

namespace Zombera.AI
{
    /// <summary>One UMA wardrobe slot and the full recipe asset name recorded for it.</summary>
    [Serializable]
    public struct BakedBodyOutfitSlot
    {
        public string slot;
        public string recipeName;
        public string recipeBase;

        public BakedBodyOutfitSlot(string slot, string recipeName, string recipeBase)
        {
            this.slot = slot;
            this.recipeName = recipeName;
            this.recipeBase = recipeBase;
        }
    }

    /// <summary>
    ///     One baked body: its stable body id, race identity, the wardrobe slots it wears, and the civilian
    ///     sidecar's <c>profile</c> block serialized verbatim for a live rebuild.
    /// </summary>
    [Serializable]
    public sealed class BakedBodyOutfitEntry
    {
        public string bodyId;
        public string raceName;
        public string raceSuffix;
        public string[] slots = Array.Empty<string>();
        public string[] recipeNames = Array.Empty<string>();
        public string appearanceJson;
    }
}
