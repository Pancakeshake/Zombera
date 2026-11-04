using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEngine;
using Zombera.Characters;
using Zombera.Inventory;

namespace Zombera.AgentProbes
{
    /// <summary>
    ///     Dressed-character slot probe (play mode). <see cref="Weapon" /> equips and unequips one bagged weapon and
    ///     checks the wardrobe never changed. <see cref="Garment" /> equips and unequips one bagged garment over a slot
    ///     the character already wears. Changes last only for this play session; no save or save-list calls.
    /// </summary>
    public static class DressProbe
    {
        private const string OutFile = "artifacts/inventory-probe/dress.txt";

        public static string Weapon()
        {
            if (!TryResolve(out var equipment, out var inventory, out var avatar, out var failure)) return Write("WEAPON FAIL " + failure);

            var def = FindWeapon(inventory);
            if (def == null) return Write("WEAPON SKIP no weapon in bag");

            var slot = EquipmentSlot.PrimaryWeapon;
            var before = Wardrobe(avatar);
            var equipped = equipment.Equip(slot, def);
            var worn = Wardrobe(avatar);
            var unequipped = equipment.Unequip(slot);
            var after = Wardrobe(avatar);
            var pass = equipped && unequipped && before == worn && before == after && before.Length > 0;
            return Write("WEAPON " + (pass ? "PASS" : "FAIL") + " item=" + def.itemId + " equipped=" + equipped +
                         " unequipped=" + unequipped + " before=[" + before + "] worn=[" + worn + "] after=[" + after + "]");
        }

        public static string Garment()
        {
            if (!TryResolve(out var equipment, out var inventory, out var avatar, out var failure)) return Write("GARMENT FAIL " + failure);

            var before = Wardrobe(avatar);
            if (!TryFindGarment(inventory, avatar, out var def, out var slot, out var wardrobeSlot, out var recipe))
            {
                return Write("GARMENT SKIP no bagged garment over a worn slot; wardrobe=[" + before + "]");
            }

            var equipped = equipment.Equip(slot, def);
            var wornRecipe = Recipe(avatar, wardrobeSlot);
            var unequipped = equipment.Unequip(slot);
            var after = Wardrobe(avatar);
            var pass = equipped && unequipped && wornRecipe == recipe && before == after;
            return Write("GARMENT " + (pass ? "PASS" : "FAIL") + " item=" + def.itemId + " slot=" + wardrobeSlot +
                         " wornRecipe=" + wornRecipe + " wanted=" + recipe + " before=[" + before + "] after=[" + after + "]");
        }

        private static bool TryResolve(out EquipmentSystem equipment, out UnitInventory inventory, out DynamicCharacterAvatar avatar, out string failure)
        {
            equipment = null;
            inventory = null;
            avatar = null;
            failure = string.Empty;
            foreach (var unit in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (unit.Role != UnitRole.Player) continue;
                equipment = unit.GetComponent<EquipmentSystem>();
                inventory = unit.Inventory;
                avatar = unit.GetComponentInChildren<DynamicCharacterAvatar>();
                failure = "equipment=" + (equipment != null) + " inventory=" + (inventory != null) + " avatar=" + (avatar != null);
                return equipment != null && inventory != null && avatar != null;
            }

            failure = "no player";
            return false;
        }

        private static ItemDefinition FindWeapon(UnitInventory inventory)
        {
            foreach (var item in inventory.Bag.Contents)
            {
                if (InventoryRuntime.TryGetDefinition(item.DefId, out var def) && def.equippedWeaponData != null) return def;
            }

            return null;
        }

        private static bool TryFindGarment(UnitInventory inventory, DynamicCharacterAvatar avatar, out ItemDefinition def, out EquipmentSlot slot, out string wardrobeSlot, out string recipe)
        {
            def = null;
            slot = default;
            wardrobeSlot = string.Empty;
            recipe = string.Empty;
            foreach (var item in inventory.Bag.Contents)
            {
                if (!InventoryRuntime.TryGetDefinition(item.DefId, out var candidate)) continue;
                if (!(candidate.appearanceWardrobeRecipe is UMAWardrobeRecipe asset)) continue;
                if (Recipe(avatar, asset.wardrobeSlot).Length == 0 || Recipe(avatar, asset.wardrobeSlot) == asset.name) continue;
                if (!TryEquipmentSlotFor(asset.wardrobeSlot, out slot)) continue;

                def = candidate;
                wardrobeSlot = asset.wardrobeSlot;
                recipe = asset.name;
                return true;
            }

            return false;
        }

        private static bool TryEquipmentSlotFor(string wardrobeSlot, out EquipmentSlot slot)
        {
            foreach (EquipmentSlot value in Enum.GetValues(typeof(EquipmentSlot)))
            {
                if (UmaWardrobeSlotMap.MapForEquipmentSync(value) != wardrobeSlot) continue;
                slot = value;
                return true;
            }

            slot = default;
            return false;
        }

        private static string Recipe(DynamicCharacterAvatar avatar, string slot)
        {
            return avatar.WardrobeRecipes.TryGetValue(slot, out var recipe) && recipe != null ? recipe.name : string.Empty;
        }

        private static string Wardrobe(DynamicCharacterAvatar avatar)
        {
            var rows = new List<string>();
            foreach (var entry in avatar.WardrobeRecipes)
            {
                rows.Add(entry.Key + ":" + (entry.Value != null ? entry.Value.name : "null"));
            }

            rows.Sort(StringComparer.Ordinal);
            return string.Join(",", rows);
        }

        private static string Write(string line)
        {
            var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, OutFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, line + "\n", new UTF8Encoding(false));
            return line;
        }
    }
}
