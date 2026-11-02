// HubTestActions.Melee.cs
// "Give melee weapon" — first ItemDefinition in ordinal itemId order whose WeaponData carries
// meleeWeaponData, handed to the same bag-add/equip/WeaponSystem path as the gun action.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class HubTestActions
    {
        public static string GivePlayerMeleeWeapon()
        {
            try
            {
                var melee = FindMeleeItems();
                return GiveWeaponSet(
                    ActionGiveMelee,
                    melee,
                    null,
                    false,
                    "no melee ItemDefinition found");
            }
            catch (Exception exception)
            {
                return Failure(ActionGiveMelee,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static List<ItemDefinition> FindMeleeItems()
        {
            return FindWeaponItems(
                item => item.equippedWeaponData != null &&
                        item.equippedWeaponData.meleeWeaponData != null,
                1);
        }
    }
}
#endif
