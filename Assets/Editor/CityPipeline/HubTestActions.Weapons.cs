// HubTestActions.Weapons.cs
// One handout path shared by guns and melee: bag add -> EquipmentSystem.Equip(RightHand, item) ->
// WeaponSystem.EquipWeapon fallback. Guns additionally reserve ammo and top up matching
// ItemType.Ammo stacks; melee passes an empty ammo list through the same helpers.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Data;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class HubTestActions
    {
        private static readonly List<ItemDefinition> NoAmmo = new(0);

        private static string GiveWeaponSet(
            string action,
            List<ItemDefinition> weapons,
            List<ItemDefinition> ammoItems,
            bool applyAmmo,
            string emptyReason)
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(action, gateReason);

            var player = ResolvePlayer();
            if (player == null)
                return Failure(action, "no player unit");

            var inventory = player.Inventory;
            if (inventory == null)
                return Failure(action, "UnitInventory missing");

            var equipment = player.GetComponent<EquipmentSystem>() ??
                            player.GetComponentInChildren<EquipmentSystem>(true);
            if (equipment == null)
                return Failure(action, "EquipmentSystem missing");

            var weaponSystem = player.GetComponent<WeaponSystem>() ??
                               player.GetComponentInChildren<WeaponSystem>(true);
            if (weaponSystem == null)
                return Failure(action, "WeaponSystem missing");

            if (weapons == null || weapons.Count == 0)
                return Failure(action, emptyReason);

            var safeAmmo = ammoItems ?? NoAmmo;
            ReserveLoadoutWeight(inventory, weapons, applyAmmo ? safeAmmo : NoAmmo);

            var added = 0;
            var equipped = 0;
            var equippedId = "none";

            for (var i = 0; i < weapons.Count; i++)
            {
                var weapon = weapons[i];
                if (!inventory.AddItem(weapon, 1))
                    continue;

                added++;
                var data = weapon.equippedWeaponData;
                if (data == null)
                    continue;

                if (TryEquipWeapon(equipment, weaponSystem, weapon, data))
                {
                    equipped++;
                    equippedId = weapon.itemId;
                }

                if (applyAmmo)
                    ApplyReserveFloor(weaponSystem, data);
            }

            var ammoRounds = applyAmmo ? AddAmmoToBag(inventory, safeAmmo) : 0;
            var fields = new List<(string Key, string Value)>(8)
            {
                ("weapons", HubTestActionRules.Number(weapons.Count)),
                ("added", HubTestActionRules.Number(added)),
                ("equipped", HubTestActionRules.Number(equipped)),
                ("weapon", equippedId)
            };

            if (applyAmmo)
            {
                fields.Add(("ammoItems", HubTestActionRules.Number(safeAmmo.Count)));
                fields.Add(("ammoRounds", HubTestActionRules.Number(ammoRounds)));
                fields.Add(("reserveFloor", HubTestActionRules.Number(HubTestActionRules.DefaultReserveFloor)));
            }

            return HubTestActionRules.FormatResult(action, fields.ToArray());
        }

        private static bool TryEquipWeapon(
            EquipmentSystem equipment,
            WeaponSystem weaponSystem,
            ItemDefinition weapon,
            WeaponData data)
        {
            if (!equipment.Equip(EquipmentSlot.RightHand, weapon))
                return false;

            if (weaponSystem.EquippedWeapon != data)
                weaponSystem.EquipWeapon(data);

            return true;
        }

        private static void ApplyReserveFloor(WeaponSystem weaponSystem, WeaponData data)
        {
            if (string.IsNullOrEmpty(data.weaponId))
                return;

            var current = weaponSystem.GetReserveRounds(data.weaponId);
            weaponSystem.SetReserveRounds(
                data.weaponId,
                HubTestActionRules.TargetReserve(current, HubTestActionRules.DefaultReserveFloor));
        }

        /// <summary>
        ///     Same weight-room approach as DevModeInventoryHelper: price the missing loadout, then
        ///     raise the session-only dev limit with DevSpawnCapacity.RequiredKg before adding.
        /// </summary>
        private static void ReserveLoadoutWeight(
            UnitInventory inventory,
            List<ItemDefinition> weapons,
            List<ItemDefinition> ammoItems)
        {
            var neededKg = 0f;
            for (var i = 0; i < weapons.Count; i++)
                neededKg += Mathf.Max(0f, weapons[i].weight);

            for (var i = 0; i < ammoItems.Count; i++)
            {
                var ammo = ammoItems[i];
                var needed = Mathf.Max(
                    0,
                    HubTestActionRules.DefaultReserveFloor - inventory.GetQuantity(ammo));
                neededKg += Mathf.Max(0f, ammo.weight) * needed;
            }

            inventory.SetDevMinimumLimit(DevSpawnCapacity.RequiredKg(
                inventory.CurrentWeight,
                neededKg,
                inventory.WeightLimit));
        }

        private static int AddAmmoToBag(UnitInventory inventory, List<ItemDefinition> ammoItems)
        {
            var addedRounds = 0;
            for (var i = 0; i < ammoItems.Count; i++)
            {
                var ammo = ammoItems[i];
                var needed = Mathf.Max(
                    0,
                    HubTestActionRules.DefaultReserveFloor - inventory.GetQuantity(ammo));
                if (needed <= 0)
                    continue;

                if (inventory.AddItem(ammo, needed))
                    addedRounds += needed;
            }

            return addedRounds;
        }

        /// <summary>
        ///     Shared ItemDefinition discovery for guns and melee: load every asset, keep the
        ///     predicate's matches, dedupe by itemId, then take the ordinal-sorted cap.
        /// </summary>
        private static List<ItemDefinition> FindWeaponItems(
            Func<ItemDefinition, bool> predicate,
            int cap)
        {
            var byId = new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);
            if (predicate == null)
                return new List<ItemDefinition>();

            foreach (var guid in AssetDatabase.FindAssets("t:ItemDefinition"))
            {
                var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (item == null || !predicate(item))
                    continue;

                if (string.IsNullOrWhiteSpace(item.itemId) || byId.ContainsKey(item.itemId))
                    continue;

                byId[item.itemId] = item;
            }

            var pickedIds = HubTestActionRules.PickGunIds(byId.Keys, cap);
            var picked = new List<ItemDefinition>(pickedIds.Count);
            for (var i = 0; i < pickedIds.Count; i++)
                picked.Add(byId[pickedIds[i]]);

            return picked;
        }
    }
}
#endif
