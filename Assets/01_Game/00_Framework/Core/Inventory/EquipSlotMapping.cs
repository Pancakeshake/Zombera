namespace Zombera.Inventory
{
    /// <summary>
    /// Maps the legacy <c>EquipmentSystem.EquipmentSlot</c> integers (persisted in v1 saves and
    /// authored on the 54 item assets) to the core <see cref="EquipSlot" /> vocabulary.
    /// </summary>
    /// <remarks>
    /// Pure ints on purpose: the legacy enum lives in the Unity assembly, and this file is linked
    /// into the offline lab. The old table is append-only because its values are save data:
    /// 0 Primary, 1 Secondary, 2 Head, 3 Body/Chest, 4 Utility/Belt, 5 Face, 6 Back, 7 Legs,
    /// 8 Feet, 9 LeftHip. The core model has no Head, Face or Back member: Head maps to Helmet,
    /// Back is split by the authored wardrobe slot (Shoulders for straps, Cape for backpacks), and
    /// Face has no core equivalent (returns None).
    /// </remarks>
    public static class EquipSlotMapping
    {
        public const int LegacyFace = 5;

        public static EquipSlot FromLegacy(int legacySlot, ItemDef def)
        {
            switch (legacySlot)
            {
                case 0:
                    return EquipSlot.Primary;
                case 1:
                    return EquipSlot.Secondary;
                case 2:
                    return EquipSlot.Helmet;
                case 3:
                    return EquipSlot.Chest;
                case 4:
                    return EquipSlot.Tool;
                case 6:
                    return IsShoulders(def) ? EquipSlot.Shoulders : EquipSlot.Cape;
                case 7:
                    return EquipSlot.Legs;
                case 8:
                    return EquipSlot.Feet;
                case 9:
                    return EquipSlot.Holster;
                default:
                    return EquipSlot.None;
            }
        }

        /// <summary>The legacy slot used for visuals and the UMA wardrobe map; -1 when unmapped.</summary>
        public static int ToLegacy(EquipSlot slot)
        {
            switch (slot)
            {
                case EquipSlot.Primary:
                    return 0;
                case EquipSlot.Secondary:
                    return 1;
                case EquipSlot.Helmet:
                    return 2;
                case EquipSlot.Chest:
                    return 3;
                case EquipSlot.Tool:
                    return 4;
                case EquipSlot.Cape:
                    return 6;
                case EquipSlot.Shoulders:
                    return 6;
                case EquipSlot.Legs:
                    return 7;
                case EquipSlot.Feet:
                    return 8;
                case EquipSlot.Holster:
                    return 9;
                case EquipSlot.Melee:
                    return 0;
                default:
                    return -1;
            }
        }

        /// <summary>
        /// Resolves the authored hint, falling back to what the legacy asset already encoded so
        /// content authored before the new field existed keeps equipping into the same slots.
        /// </summary>
        public static EquipSlotHint HintFor(int legacySlot, bool isGarment, EquipSlotHint authored)
        {
            if (authored != EquipSlotHint.None)
            {
                return authored;
            }

            if (isGarment)
            {
                return EquipSlotHint.Garment;
            }

            switch (legacySlot)
            {
                case 0:
                    return EquipSlotHint.Primary;
                case 1:
                    return EquipSlotHint.Secondary;
                case 4:
                    return EquipSlotHint.Tool;
                case 9:
                    return EquipSlotHint.Holster;
                default:
                    return EquipSlotHint.Melee;
            }
        }

        public static bool IsShoulders(ItemDef def)
        {
            return def != null &&
                   EquipSlots.TryParse(def.WardrobeSlot, out var wardrobe) &&
                   wardrobe == EquipSlot.Shoulders;
        }
    }
}
