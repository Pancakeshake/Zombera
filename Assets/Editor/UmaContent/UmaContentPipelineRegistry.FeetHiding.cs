// Feet-hiding half of UmaContentPipelineRegistry: the named Feet items that must KEEP the body's foot.
// Extracted from UmaContentPipelineRegistry.cs (over the repo's 500-line limit) so that file grows only by
// the optional itemName parameter and the one switch guard; the exception list and its reasoning live here.

#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class UmaContentPipelineRegistry
    {
        /// <summary>
        ///     Items that must NOT hide the body's Feet region, opted out BY NAME.
        ///     <para>
        ///     WHY PER ITEM AND NOT PER WARDROBE SLOT. Occupying Feet says nothing about whether the garment
        ///     REPLACES the foot. A shoe or a boot encloses it, so hiding <c>MaleFeet</c>/<c>FemaleFeet</c> is
        ///     correct and stops the body poking through. An open sandal covers only the sole and the straps,
        ///     so that same hide removes the very thing it is worn on and the item draws as a floating sole
        ///     with no foot in it.
        ///     </para>
        ///     <para>
        ///     Kept as a named exception rather than a second wardrobe slot: the slot is authored data shared
        ///     with every other Feet item, so only the names listed here change and every other item's recipe
        ///     keeps its foot hide.
        ///     </para>
        /// </summary>
        private static readonly HashSet<string> ItemsKeepingFeet = new()
        {
            // The Unity items are PER RACE (UmaOutfitSetRunner.cs:16-19): a male and a female garment are
            // two items, so the exact-name exception must list both suffixed names.
            "Black_Thongs_M",
            "Black_Thongs_F"
        };

        /// <summary>
        ///     Whether <paramref name="itemName" /> is one of the <see cref="ItemsKeepingFeet" />, i.e. must be
        ///     given no <c>Hides</c> fragment for the Feet slot. An unnamed item always hides as before.
        /// </summary>
        private static bool KeepsFeet(string itemName)
        {
            return !string.IsNullOrEmpty(itemName) && ItemsKeepingFeet.Contains(itemName);
        }
    }
}
#endif
