using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Inventory;

namespace Zombera.AgentProbes
{
    /// <summary>
    ///     I3 slot probe: the two Unity-only bookings from <c>artifacts/inventory/I3-BOOKING.md</c>.
    ///     <see cref="Equip" /> checks that equipping a real weapon MOVES the instance out of the bag while
    ///     the equipment/visual sync hook runs; <see cref="SaveLoad" /> round-trips the v2 document through
    ///     JsonUtility and restores the bag + equipment. <c>run_script</c> passes no arguments, so use the
    ///     parameterless entries:
    ///     <code>
    /// unity command run_script --project-path A:\Zombera --file AgentScripts/Inventory/I3Probe.cs --entry Zombera.AgentProbes.I3Probe.EquipRun
    /// unity command run_script --project-path A:\Zombera --file AgentScripts/Inventory/I3Probe.cs --entry Zombera.AgentProbes.I3Probe.SaveLoadRun
    ///     </code>
    /// </summary>
    public static class I3Probe
    {
        private const string OutDir = "artifacts/inventory-probe";
        private const string SaveUnitId = "i3-probe-unit";

        [Serializable]
        public sealed class ProbeData
        {
            public string check;
            public string label;
            public string takenUtc;
            public bool pass;
            public string detail;
            public int bagBefore;
            public int bagAfter;
            public int equippedAfter;
            public bool equipEventFired;
            public bool legacyBindingWritten;
            public int restoredBag;
            public int restoredEquipped;
            public int jsonBytes;
        }

        /// <summary>Parameterless entry: <see cref="Equip" /> with label <c>equip</c>.</summary>
        public static string EquipRun() => Equip("equip");

        /// <summary>Parameterless entry: <see cref="SaveLoad" /> with label <c>save-load</c>.</summary>
        public static string SaveLoadRun() => SaveLoad("save-load");

        /// <summary>Equipping moves the weapon out of the bag while the equip/visual-refresh hook runs.</summary>
        public static string Equip(string label = "equip")
        {
            var result = NewResult("equip", label);
            var unit = CreateUnit();
            try
            {
                var weapon = FindWeaponDefinition();
                if (weapon == null)
                {
                    result.detail = "no ItemDefinition with itemType=Weapon is loaded";
                    return Write("i3-" + label, result);
                }

                var inventory = unit.GetComponent<UnitInventory>();
                var equipment = unit.GetComponent<EquipmentSystem>();
                if (!inventory.Bag.TryAdd(weapon.itemId, 1))
                {
                    result.detail = "could not put '" + weapon.itemId + "' in the bag";
                    return Write("i3-" + label, result);
                }

                result.bagBefore = inventory.Bag.Count(weapon.itemId);
                var fired = false;
                Action<EquipmentSystem, ItemInstance, EquipSlot> handler = (_, __, ___) => fired = true;
                equipment.OnEquipped += handler;
                bool equipped;
                try
                {
                    equipped = equipment.Equip(EquipmentSlot.RightHand, weapon);
                }
                finally
                {
                    equipment.OnEquipped -= handler;
                }

                result.bagAfter = inventory.Bag.Count(weapon.itemId);
                result.equippedAfter = equipment.CoreEquipment.Count;
                result.equipEventFired = fired;
                result.legacyBindingWritten = equipment.EquippedItems.Count > 0;
                result.pass = equipped && result.bagBefore == 1 && result.bagAfter == 0 &&
                              result.equippedAfter == 1 && fired && result.legacyBindingWritten;
                result.detail = "equipped=" + equipped + ", defId=" + weapon.itemId;
                return Write("i3-" + label, result);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(unit);
            }
        }

        /// <summary>Save -> JsonUtility -> load restores the same bag and the equipped weapon.</summary>
        public static string SaveLoad(string label = "save-load")
        {
            var result = NewResult("save-load", label);
            var unit = CreateUnit();
            try
            {
                var weapon = FindWeaponDefinition();
                if (weapon == null)
                {
                    result.detail = "no ItemDefinition with itemType=Weapon is loaded";
                    return Write("i3-" + label, result);
                }

                var inventory = unit.GetComponent<UnitInventory>();
                var equipment = unit.GetComponent<EquipmentSystem>();
                inventory.Bag.TryAdd(weapon.itemId, 1);
                inventory.Bag.TryAdd(weapon.itemId, 1);
                if (!equipment.Equip(EquipmentSlot.RightHand, weapon))
                {
                    result.detail = "could not equip '" + weapon.itemId + "' before saving";
                    return Write("i3-" + label, result);
                }

                var document = InventorySaveRestore.Capture(
                    InventoryRuntime.Ids,
                    Array.Empty<ContainerRecord>(),
                    new[] { new InventorySaveSource(SaveUnitId, inventory.Bag, equipment.CoreEquipment) });
                var json = JsonUtility.ToJson(document);
                result.jsonBytes = Encoding.UTF8.GetByteCount(json);

                equipment.Unequip(EquipmentSlot.RightHand);
                inventory.Bag.RemoveAll(null);
                result.bagBefore = inventory.Bag.Contents.Count;

                var loaded = JsonUtility.FromJson<InventorySaveDataV2>(json);
                if (loaded == null)
                {
                    result.detail = "JsonUtility returned no document";
                    return Write("i3-" + label, result);
                }

                var context = new InventoryRestoreContext(
                    InventoryRuntime.Catalog,
                    InventoryRuntime.Ids,
                    InventoryRuntime.Registry,
                    _ => inventory.Bag,
                    _ => equipment.CoreEquipment,
                    null);
                var restored = InventorySaveRestore.Apply(loaded, context);
                inventory.NotifyInventoryChanged();

                result.restoredBag = inventory.Bag.Count(weapon.itemId);
                result.restoredEquipped = equipment.CoreEquipment.Count;
                result.bagAfter = inventory.Bag.Contents.Count;
                result.pass = result.bagBefore == 0 && result.restoredBag == 1 &&
                              result.restoredEquipped == 1;
                result.detail = "restoredInstances=" + restored + ", skipped=" + context.SkippedItems;
                return Write("i3-" + label, result);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(unit);
            }
        }

        private static GameObject CreateUnit()
        {
            var unit = new GameObject("~I3ProbeUnit");
            unit.AddComponent<UnitInventory>();
            unit.AddComponent<EquipmentSystem>();
            return unit;
        }

        private static ItemDefinition FindWeaponDefinition()
        {
            var definitions = Resources.FindObjectsOfTypeAll<ItemDefinition>();
            for (var i = 0; i < definitions.Length; i++)
            {
                var definition = definitions[i];
                if (definition == null || definition.itemType != ItemType.Weapon) continue;
                if (!InventoryRuntime.TryGetDef(definition.itemId, out _)) continue;
                return definition;
            }

            return null;
        }

        private static ProbeData NewResult(string check, string label)
        {
            return new ProbeData
            {
                check = check,
                label = label,
                takenUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
            };
        }

        private static string Write(string stem, ProbeData result)
        {
            var root = Directory.GetParent(Application.dataPath);
            var directory = Path.Combine(root != null ? root.FullName : Application.dataPath, OutDir);
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, stem + ".json");
            File.WriteAllText(path, JsonUtility.ToJson(result, true), new UTF8Encoding(false));
            Debug.Log("[I3Probe] " + result.check + " pass=" + result.pass + " -> " + path);
            return path;
        }
    }
}
