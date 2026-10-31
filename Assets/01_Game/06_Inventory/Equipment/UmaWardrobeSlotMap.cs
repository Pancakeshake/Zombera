#region

using System;
using System.Collections.Generic;
using UMA.CharacterSystem;

#endregion

namespace Zombera.Inventory
{
    /// <summary>
    ///     The single canonical mapping from gameplay <see cref="EquipmentSlot" /> to UMA wardrobe slot
    ///     names, plus the wardrobe slot vocabulary itself.
    ///     <para>
    ///     THIS REPLACES TWO DIVERGENT COPIES. The mapping previously existed twice - once in
    ///     <c>EquipmentSystem.AppearanceUma</c> (runtime) and once in
    ///     <c>ClothingPrefabAndWrapperBatchTool.ItemRules</c> (editor) - and they had drifted apart. The
    ///     editor copy additionally mapped the hand slots to <c>"Hands"</c> and fell back to <c>"None"</c>;
    ///     the runtime copy left hands empty and fell back to <c>string.Empty</c>. Those differences are
    ///     deliberate (see below) but were indistinguishable from bugs, which is why they are now named.
    ///     </para>
    ///     <para>
    ///     BOTH copies mapped <see cref="EquipmentSlot.Belt" /> to <c>"Belt"</c>, which is <b>not a wardrobe
    ///     slot on either playable race</b>. The real name is <c>"Waist"</c>. Because
    ///     <c>DynamicCharacterAvatar.SetSlot</c> silently does nothing when the slot is unknown, every belt
    ///     item ever equipped simply never appeared. Fixed here rather than in the call sites so it cannot
    ///     come back.
    ///     </para>
    /// </summary>
    public static class UmaWardrobeSlotMap
    {
        /// <summary>
        ///     The wardrobe slot vocabulary, in the order the playable races serialize it.
        ///     <para>
        ///     This is a DECLARATION, not the authority - <c>RaceData.wardrobeSlots</c> is. The editor-side
        ///     <c>UmaContentPipelineRegistry</c> asserts that the two agree, so a race edit that adds or
        ///     renames a slot surfaces as a validation failure instead of an item that never equips.
        ///     </para>
        /// </summary>
        public static readonly IReadOnlyList<string> KnownWardrobeSlots = new[]
        {
            "None", "Physique", "FullOutfit", "Face", "Eyes", "Hair", "Body", "Complexion",
            "Tattoo", "Underwear", "Eyebrows", "Beard", "Ears", "Helmet", "Shoulders", "Chest",
            "Arms", "Hands", "Waist", "Cape", "Legs", "Feet", "AlternateHead", "AlternateHands"
        };

        /// <summary>
        ///     UMA's "no wardrobe slot" value. <c>DynamicCharacterAvatar.SetSlot(UMATextRecipe)</c> returns
        ///     false for a recipe in this slot, so it must never be used as an fallback for an unmapped
        ///     equipment slot - that is what <see cref="string.Empty" /> is for.
        /// </summary>
        public const string NoneSlot = "None";

        /// <summary>
        ///     The wardrobe slot an equipped item in <paramref name="slot" /> should drive, for
        ///     <c>EquipmentSystem</c>'s equipment-to-appearance sync.
        ///     <para>
        ///     HAND SLOTS DELIBERATELY RETURN EMPTY. Equipment sync records each slot it writes in
        ///     <see cref="EquipmentWardrobeLedger" /> and releases only its own writes, so mapping the hands
        ///     to <c>"Hands"</c> here would make equipment claim a glove-layer recipe it does not own. Hand items
        ///     are weapons and are owned by <c>WeaponSystem</c> through socket prefabs, not by wardrobe recipes.
        ///     Use <see cref="MapForClothingAuthoring" /> when the question is "which wardrobe slot does
        ///     clothing in this category belong to".
        ///     </para>
        /// </summary>
        public static string MapForEquipmentSync(EquipmentSlot slot)
        {
            return slot switch
            {
                EquipmentSlot.Head => "Helmet",
                EquipmentSlot.Face => "Face",
                EquipmentSlot.Chest => "Chest",   // Chest == Body (aliased enum value)
                EquipmentSlot.Back => "Shoulders",
                EquipmentSlot.Belt => "Waist",    // Was "Belt": not a slot on either race - see type remarks.
                EquipmentSlot.Legs => "Legs",
                EquipmentSlot.Feet => "Feet",
                _ => string.Empty
            };
        }

        /// <summary>
        ///     Removes every equipment-owned wardrobe recipe from an avatar, so a character cannot inherit the
        ///     previous occupant's gear.
        /// </summary>
        /// <remarks>
        ///     A UNIT NEVER NEEDS THIS - equipment now undoes only what it wrote, through
        ///     <see cref="EquipmentWardrobeLedger" />, so the sync no longer strips clothing it did not put on.
        ///     A SHARED PREVIEW RIG DOES, and it is the difference between a preview that tells the truth and one
        ///     that lies.
        ///     <para>
        ///         <c>AppearanceProfileService.TryApplyProfile</c> only SETS the slots a profile names; it
        ///         deliberately never clears on its own. That is correct for a source unit, whose equipment is
        ///         re-applied immediately afterwards. It is wrong for the portrait studio's mannequin, because the
        ///         mannequin has no <c>EquipmentSystem</c> and therefore nothing to clear the slots that the
        ///         PREVIOUS character's equipment had written. Measured: after equipping a shirt on the player and
        ///         switching the equipment panel to each squad member, the mannequin still reported
        ///         <c>Chest:T-shirt_Red_Recipe</c> for all three - so the panel showed the player's shirt on every
        ///         squad member's body while their own CHEST card stayed correctly empty. The data was never
        ///         shared; the preview was simply wearing it.
        ///     </para>
        ///     <para>
        ///         Call this AFTER applying a profile in any context that reuses one rig for more than one
        ///         character. Appearance-owned slots (Hair, Beard, Eyes, ...) are untouched, so a hair or skin
        ///         change is unaffected.
        ///     </para>
        /// </remarks>
        public static void ClearEquipmentWardrobeSlots(DynamicCharacterAvatar avatar)
        {
            if (avatar == null) return;

            foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
            {
                var wardrobeSlot = MapForEquipmentSync(slot);
                if (string.IsNullOrEmpty(wardrobeSlot)) continue;

                avatar.ClearSlot(wardrobeSlot);
            }
        }

        /// <summary>
        ///     The wardrobe slot clothing authored under this equipment category belongs to. Unlike
        ///     <see cref="MapForEquipmentSync" /> this DOES map the hands, because gloves and gauntlets are
        ///     legitimate clothing and the authoring tools need a category for them.
        /// </summary>
        public static string MapForClothingAuthoring(EquipmentSlot slot)
        {
            switch (slot)
            {
                case EquipmentSlot.LeftHand:
                case EquipmentSlot.RightHand:
                    return "Hands";
                default:
                    return MapForEquipmentSync(slot);
            }
        }

        /// <summary>True when <paramref name="slotName" /> is part of the wardrobe vocabulary.</summary>
        public static bool IsKnownWardrobeSlot(string slotName)
        {
            if (string.IsNullOrWhiteSpace(slotName)) return false;

            for (var i = 0; i < KnownWardrobeSlots.Count; i++)
            {
                if (string.Equals(KnownWardrobeSlots[i], slotName, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     True when <paramref name="slotName" /> is a slot a recipe can actually occupy - known, and not
        ///     <see cref="NoneSlot" />.
        /// </summary>
        public static bool IsUsableWardrobeSlot(string slotName)
        {
            return !string.IsNullOrWhiteSpace(slotName)
                   && !string.Equals(slotName, NoneSlot, StringComparison.Ordinal)
                   && IsKnownWardrobeSlot(slotName);
        }
    }
}
