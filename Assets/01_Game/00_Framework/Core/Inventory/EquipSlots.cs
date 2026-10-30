using System;

namespace Zombera.Inventory
{
    public static class EquipSlots
    {
        public static string ToWardrobeString(EquipSlot slot)
        {
            switch (slot)
            {
                case EquipSlot.Chest:
                    return "Chest";
                case EquipSlot.Legs:
                    return "Legs";
                case EquipSlot.Feet:
                    return "Feet";
                case EquipSlot.Helmet:
                    return "Helmet";
                case EquipSlot.Cape:
                    return "Cape";
                case EquipSlot.Shoulders:
                    return "Shoulders";
                default:
                    return string.Empty;
            }
        }

        public static bool TryParse(string wardrobeSlot, out EquipSlot slot)
        {
            slot = EquipSlot.None;
            if (string.IsNullOrEmpty(wardrobeSlot))
            {
                return false;
            }

            if (EqualsIgnoreCase(wardrobeSlot, "Chest"))
            {
                slot = EquipSlot.Chest;
                return true;
            }

            if (EqualsIgnoreCase(wardrobeSlot, "Legs"))
            {
                slot = EquipSlot.Legs;
                return true;
            }

            if (EqualsIgnoreCase(wardrobeSlot, "Feet"))
            {
                slot = EquipSlot.Feet;
                return true;
            }

            if (EqualsIgnoreCase(wardrobeSlot, "Helmet"))
            {
                slot = EquipSlot.Helmet;
                return true;
            }

            if (EqualsIgnoreCase(wardrobeSlot, "Cape"))
            {
                slot = EquipSlot.Cape;
                return true;
            }

            if (EqualsIgnoreCase(wardrobeSlot, "Shoulders"))
            {
                slot = EquipSlot.Shoulders;
                return true;
            }

            return false;
        }

        public static bool IsWeaponSlot(EquipSlot slot)
        {
            return slot == EquipSlot.Primary ||
                   slot == EquipSlot.Secondary ||
                   slot == EquipSlot.Holster ||
                   slot == EquipSlot.Melee ||
                   slot == EquipSlot.Tool;
        }

        public static bool IsGarmentSlot(EquipSlot slot)
        {
            return slot == EquipSlot.Chest ||
                   slot == EquipSlot.Legs ||
                   slot == EquipSlot.Feet ||
                   slot == EquipSlot.Helmet ||
                   slot == EquipSlot.Cape ||
                   slot == EquipSlot.Shoulders;
        }

        private static bool EqualsIgnoreCase(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}
