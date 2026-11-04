using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;

/// <summary>
///     I6 slot probes. <see cref="Items" /> (edit or play): all 7 ammo ids resolve to an ItemDefinition with
///     the right id. <see cref="Source" /> (play): InventoryAmmoSource counts and partially takes from a real
///     unit's bag, and nothing has been bound to any WeaponSystem yet (I6 is inert until Weapons implements
///     IAmmoReserveLedger). The bag is left as it was found.
/// </summary>
public static class I6Probe
{
    private static readonly string[] AmmoIds =
    {
        "ammo_9mm", "ammo_357", "ammo_762", "ammo_556", "ammo_12_gauge", "ammo_50bmg", "ammo_rocket"
    };

    public static string Items()
    {
        var report = new StringBuilder();
        var missing = 0;
        foreach (var id in AmmoIds)
        {
            var found = InventoryRuntime.TryGetDefinition(id, out var definition) && definition.itemId == id;
            if (!found) missing++;
            report.Append(id).Append(found ? "=ok " : "=MISSING ");
        }

        return "missing=" + missing + " " + report;
    }

    public static string Source()
    {
        if (!Application.isPlaying) return "FAIL not in play mode";

        var inventories = Object.FindObjectsByType<UnitInventory>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        if (inventories.Length == 0) return "FAIL no UnitInventory in the world";

        var bag = inventories[0].Bag;
        var source = new InventoryAmmoSource(() => bag);
        const string id = "ammo_556";

        // Dev spawn fills the bag to its weight limit, so make room first and put the same instances back after.
        var parked = new List<ItemInstance>();
        while (!bag.CanAdd(id, 3) && bag.Contents.Count > 0)
        {
            var first = bag.Contents[0];
            if (!bag.TryRemoveInstance(first.InstanceId, first.Quantity, parked)) break;
        }

        var before = source.CountAvailable(id);
        if (!bag.TryAdd(id, 3)) return "FAIL could not add 3 " + id + " to " + inventories[0].name + " parked=" + parked.Count;

        var counted = source.CountAvailable(id);
        var taken = source.Take(id, before + 10);
        var after = source.CountAvailable(id);
        if (before > 0) bag.TryAdd(id, before);
        var unrestored = 0;
        foreach (var instance in parked)
        {
            if (!bag.TryAdd(instance, out _)) unrestored++;
        }

        var bound = 0;
        foreach (var weapons in Object.FindObjectsByType<WeaponSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (weapons.AmmoSource is InventoryAmmoSource) bound++;
        }

        var pass = counted == before + 3 && taken == before + 3 && after == 0 && bound == 0 && unrestored == 0;
        return (pass ? "PASS" : "FAIL") + " unit=" + inventories[0].name + " before=" + before + " counted=" + counted +
               " taken=" + taken + " after=" + after + " restored=" + source.CountAvailable(id) + " parked=" + parked.Count + " unrestored=" + unrestored +
               " boundWeaponSystems=" + bound;
    }
}
