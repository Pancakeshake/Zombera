using System.Reflection;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Data;

/// <summary>
///     Dev spawn slot probes (play mode). <see cref="Fill" /> measures the player's loadout weight against its
///     limit. <see cref="Equip" /> equips a fresh Glock and reads the bag and ledger, then re-equips.
///     <see cref="StartReload" /> takes 9 rounds out of the magazine and reloads; <see cref="AfterReload" />
///     reads the result in a later call, once the reload has finished in play mode.
/// </summary>
public static class DevFillProbe
{
    private const string Ammo = "ammo_9mm";
    private const string GlockPath = "Assets/01_Game/05_Combat/Weapons/Pistol/Glock/Data/Glock_WeaponData.asset";
    private const string BagBeforeKey = "DevFillProbe.BagBeforeReload";

    public static string Fill()
    {
        var unit = Player();
        if (unit == null) return "FAIL no player";

        var inventory = unit.Inventory;
        var ratio = inventory.CarryRatio;
        return (ratio < 0.7f ? "PASS" : "FAIL") + " used=" + inventory.CurrentWeight.ToString("F2") +
               " limit=" + inventory.WeightLimit.ToString("F2") + " ratio=" + ratio.ToString("F3") +
               " stacks=" + inventory.Bag.Contents.Count + " " + Ammo + "=" + inventory.Bag.Count(Ammo);
    }

    public static string Equip()
    {
        var unit = Player();
        if (unit == null) return "FAIL no player";

        var weapons = unit.GetComponentInChildren<WeaponSystem>(true);
        var glock = AssetDatabase.LoadAssetAtPath<WeaponData>(GlockPath);
        if (weapons == null || glock == null) return "FAIL weapons=" + (weapons != null) + " glock=" + (glock != null);

        var bag = unit.Inventory.Bag;
        var before = bag.Count(Ammo);
        var entryBefore = weapons.GetReserveRounds(glock.weaponId);
        weapons.EquipWeapon(glock);
        var afterFirst = bag.Count(Ammo);
        var hasEntry = weapons.TryGetActiveReserve(out var ammoId, out var owed);

        weapons.EquipWeapon(null);
        weapons.EquipWeapon(glock);
        var afterSecond = bag.Count(Ammo);

        var pass = before == 999 && afterFirst == 1050 && hasEntry && owed == 0 && ammoId == Ammo && afterSecond == 1050;
        return (pass ? "PASS" : "FAIL") + " bound=" + (weapons.AmmoSource != null) + " starting=" + glock.StartingReserveRounds +
               " entryBeforeEquip=" + entryBefore + " bag " + before + "->" + afterFirst + " owed=" + owed +
               " reequip=" + (afterSecond - afterFirst);
    }

    public static string StartReload()
    {
        var unit = Player();
        if (unit == null) return "FAIL no player";

        var weapons = unit.GetComponentInChildren<WeaponSystem>(true);
        if (weapons == null || !weapons.HasFirearmEquipped) return "FAIL no firearm equipped";

        var bag = unit.Inventory.Bag;
        SessionState.SetInt(BagBeforeKey, bag.Count(Ammo));
        SetRounds(weapons, weapons.LoadedRounds - 9);
        var started = weapons.TryReload();
        return (started ? "STARTED" : "FAIL not started") + " loaded=" + weapons.LoadedRounds + " bag=" + bag.Count(Ammo);
    }

    public static string AfterReload()
    {
        var unit = Player();
        if (unit == null) return "FAIL no player";

        var weapons = unit.GetComponentInChildren<WeaponSystem>(true);
        var before = SessionState.GetInt(BagBeforeKey, -1);
        var after = unit.Inventory.Bag.Count(Ammo);
        var pass = before - after == 9 && weapons.LoadedRounds == weapons.MagazineSize;
        return (pass ? "PASS" : "FAIL") + " bag " + before + "->" + after + " loaded=" + weapons.LoadedRounds + "/" + weapons.MagazineSize;
    }

    private static void SetRounds(WeaponSystem weapons, int rounds)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var firearm = typeof(WeaponSystem).GetField("_firearm", flags).GetValue(weapons);
        var magazine = firearm.GetType().GetField("Magazine", flags).GetValue(firearm);
        magazine.GetType().GetProperty("Rounds", flags).SetValue(magazine, rounds);
    }

    private static Unit Player()
    {
        foreach (var unit in Object.FindObjectsByType<Unit>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (unit.Role == UnitRole.Player && unit.Inventory != null) return unit;
        }

        return null;
    }
}
