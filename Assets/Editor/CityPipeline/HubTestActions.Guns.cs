// HubTestActions.Guns.cs
// "Give player guns + ammo" — discovers every firearm ItemDefinition through the asset database,
// picks at most four deterministically by itemId, and hands the set to the shared weapon path
// (HubTestActions.Weapons.cs), which adds, equips and reserves ammo.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class HubTestActions
    {
        public static string GivePlayerGunsAndAmmo()
        {
            try
            {
                var guns = FindFirearmItems();
                var ammo = FindMatchingAmmoItems(guns);
                return GiveWeaponSet(
                    ActionGiveGuns,
                    guns,
                    ammo,
                    true,
                    "no firearm ItemDefinition found");
            }
            catch (Exception exception)
            {
                return Failure(ActionGiveGuns,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        /// <summary>
        ///     Firearm definitions via <c>AssetDatabase.FindAssets("t:ItemDefinition")</c>, deduped
        ///     by itemId and capped by the pure <see cref="HubTestActionRules.PickGunIds" /> rule.
        /// </summary>
        private static List<ItemDefinition> FindFirearmItems()
        {
            return FindWeaponItems(
                item => item.equippedWeaponData != null && item.equippedWeaponData.IsFirearm,
                HubTestActionRules.DefaultGunCap);
        }

        /// <summary>
        ///     Ammo ItemDefinitions whose itemId matches a selected gun's WeaponData.ammoId. The
        ///     inventory ammo source counts rounds by exactly that id (InventoryAmmoSource).
        /// </summary>
        private static List<ItemDefinition> FindMatchingAmmoItems(List<ItemDefinition> guns)
        {
            var ammoIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < guns.Count; i++)
            {
                var ammoId = guns[i].equippedWeaponData != null
                    ? guns[i].equippedWeaponData.ammoId
                    : null;
                if (!string.IsNullOrWhiteSpace(ammoId))
                    ammoIds.Add(ammoId);
            }

            if (ammoIds.Count == 0)
                return new List<ItemDefinition>();

            return FindWeaponItems(
                item => item.itemType == ItemType.Ammo && ammoIds.Contains(item.itemId),
                16);
        }
    }
}
#endif
