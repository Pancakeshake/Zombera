#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Inventory;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Save hook for the core inventory: captures every unit bag/equipment and every touched
    ///     container as an <see cref="InventorySaveDataV2" /> payload, and restores it with
    ///     <see cref="InventorySaveRestore" />. Saves that predate v2 fall back to
    ///     <see cref="InventorySaveMigration" />.
    /// </summary>
    /// <remarks>
    ///     Priority 60 sits between Player (100) and Crafting (50). The v2 payload travels inside the
    ///     existing v1 <c>inventory.itemInstances</c> envelope (a sentinel entry whose
    ///     <c>customDataJson</c> is the v2 document) because <c>GameSaveData</c> is owned by the save
    ///     system and this phase may not add fields to it. The sentinel is ignored by every v1 reader.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class InventorySaveProvider : MonoBehaviour, ISaveProvider
    {
        private const string SentinelItemId = "__inventory_v2__";
        private const string LogPrefix = "[InventorySaveProvider] ";

        private readonly Dictionary<string, UnitInventory> _unitsById = new(StringComparer.Ordinal);

        public int Priority => 60;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;
            if (saveData.inventory == null) saveData.inventory = new InventorySaveData();

            try
            {
                var document = CaptureDocument();
                var json = JsonUtility.ToJson(document, false);
                if (string.IsNullOrEmpty(json)) return;

                RemoveSentinel(saveData.inventory);
                saveData.inventory.itemInstances.Add(new ItemInstanceSaveData
                {
                    instanceId = string.Empty,
                    itemId = SentinelItemId,
                    quantity = 0,
                    durability = 1f,
                    customDataJson = json
                });
            }
            catch (Exception exception)
            {
                Debug.LogError(LogPrefix + "Could not capture the v2 inventory document: " + exception.Message, this);
            }
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData == null) return;

            try
            {
                var document = ReadDocument(saveData.inventory);
                if (document != null)
                {
                    ApplyDocument(document);
                    return;
                }

                ApplyLegacyInventory(saveData);
            }
            catch (Exception exception)
            {
                Debug.LogError(LogPrefix + "Could not restore the inventory: " + exception.Message, this);
            }
        }

        private InventorySaveDataV2 CaptureDocument()
        {
            var units = FindObjectsByType<UnitInventory>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var sources = new List<InventorySaveSource>(units.Length);
            for (var i = 0; i < units.Length; i++)
            {
                var inventory = units[i];
                if (inventory == null) continue;

                var unit = inventory.GetComponent<Unit>();
                var saveId = unit != null && !string.IsNullOrEmpty(unit.UnitId)
                    ? unit.UnitId
                    : "instance:" + inventory.GetInstanceID();
                sources.Add(new InventorySaveSource(saveId, inventory.Bag, inventory.Equipment));
            }

            var containers = new List<ContainerRecord>(InventoryRuntime.Registry.Count);
            foreach (var record in InventoryRuntime.Registry.All)
            {
                containers.Add(record);
            }

            return InventorySaveRestore.Capture(InventoryRuntime.Ids, containers, sources);
        }

        private void ApplyDocument(InventorySaveDataV2 document)
        {
            BuildUnitMap();
            var context = new InventoryRestoreContext(
                InventoryRuntime.Catalog,
                InventoryRuntime.Ids,
                InventoryRuntime.Registry,
                BagFor,
                EquipmentFor,
                null);
            var restored = InventorySaveRestore.Apply(document, context);
            if (context.SkippedItems > 0)
            {
                Debug.LogWarning(LogPrefix + "Skipped " + context.SkippedItems +
                                 " saved item/slot entry(ies) with unknown ids or full stores.", this);
            }

            // The core slots were filled directly by the restore; rebuild the legacy bindings the
            // UMA/weapon sync reads before notifying listeners.
            foreach (var pair in _unitsById)
            {
                if (pair.Value != null) pair.Value.SyncEquipmentFromCore();
            }

            SettleAmmoReserves();
            NotifyAll();
            Debug.Log(LogPrefix + "Restored " + restored + " inventory instance(s).", this);
        }

        /// <summary>
        ///     No v2 payload means a pre-I3 save: migrate the player's v1 lists through the same
        ///     core restore path (the registry boot validation resolves <c>clothes_chest_t_shirt</c>).
        ///     Equipment is left to PlayerSaveProvider, which already ran at priority 100.
        /// </summary>
        private void ApplyLegacyInventory(GameSaveData saveData)
        {
            var legacy = saveData.inventory;
            if (legacy == null || (legacy.itemIds.Count == 0 && legacy.itemInstances.Count == 0)) return;

            var player = FindPlayerInventory(out var playerId);
            if (player == null) return;

            var migrated = InventorySaveMigration.FromV1(
                playerId,
                ToV1(legacy),
                null,
                InventoryRuntime.Catalog,
                InventoryRuntime.Ids,
                out var skipped);
            if (skipped > 0)
            {
                Debug.LogWarning(LogPrefix + "v1 migration skipped " + skipped + " unknown item(s).", this);
            }

            BuildUnitMap();
            _unitsById[playerId] = player;
            var context = new InventoryRestoreContext(
                InventoryRuntime.Catalog,
                InventoryRuntime.Ids,
                InventoryRuntime.Registry,
                BagFor,
                null,
                null);
            InventorySaveRestore.Apply(
                new InventorySaveDataV2 { units = new[] { migrated } },
                context);
            SettleAmmoReserves();
            player.NotifyInventoryChanged();
        }

        private void BuildUnitMap()
        {
            _unitsById.Clear();
            var units = FindObjectsByType<UnitInventory>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < units.Length; i++)
            {
                var inventory = units[i];
                if (inventory == null) continue;

                var unit = inventory.GetComponent<Unit>();
                var saveId = unit != null && !string.IsNullOrEmpty(unit.UnitId)
                    ? unit.UnitId
                    : "instance:" + inventory.GetInstanceID();
                if (_unitsById.ContainsKey(saveId)) continue;
                _unitsById.Add(saveId, inventory);
            }
        }

        private UnitInventory FindPlayerInventory(out string playerId)
        {
            playerId = string.Empty;
            var units = FindObjectsByType<Unit>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < units.Length; i++)
            {
                var unit = units[i];
                if (unit == null || unit.Role != UnitRole.Player || unit.Inventory == null) continue;
                playerId = unit.UnitId;
                return unit.Inventory;
            }

            return null;
        }

        private ItemContainer BagFor(string unitSaveId)
        {
            return _unitsById.TryGetValue(unitSaveId, out var inventory) ? inventory.Bag : null;
        }

        private UnitEquipment EquipmentFor(string unitSaveId)
        {
            return _unitsById.TryGetValue(unitSaveId, out var inventory) ? inventory.Equipment : null;
        }

        /// <summary>
        ///     Player load applies equipment before this restore, so an ammo reserve granted then is
        ///     wiped when the bag is replaced. Settling after the restore puts those rounds into the
        ///     final bag; the ledger clears only on success, so a full bag retries later.
        /// </summary>
        private void SettleAmmoReserves()
        {
            foreach (var pair in _unitsById)
            {
                if (pair.Value == null) continue;

                var equipment = pair.Value.GetComponent<EquipmentSystem>();
                if (equipment != null) equipment.SettleAmmoReserve();
            }
        }

        private void NotifyAll()
        {
            foreach (var pair in _unitsById)
            {
                if (pair.Value != null) pair.Value.NotifyInventoryChanged();
            }
        }

        private static InventorySaveDataV2 ReadDocument(InventorySaveData legacy)
        {
            if (legacy?.itemInstances == null) return null;

            for (var i = 0; i < legacy.itemInstances.Count; i++)
            {
                var entry = legacy.itemInstances[i];
                if (entry == null || entry.itemId != SentinelItemId || string.IsNullOrEmpty(entry.customDataJson))
                    continue;

                try
                {
                    return JsonUtility.FromJson<InventorySaveDataV2>(entry.customDataJson);
                }
                catch (Exception exception)
                {
                    Debug.LogError(LogPrefix + "Corrupt v2 inventory payload: " + exception.Message);
                    return null;
                }
            }

            return null;
        }

        private static void RemoveSentinel(InventorySaveData legacy)
        {
            for (var i = legacy.itemInstances.Count - 1; i >= 0; i--)
            {
                if (legacy.itemInstances[i] != null && legacy.itemInstances[i].itemId == SentinelItemId)
                {
                    legacy.itemInstances.RemoveAt(i);
                }
            }
        }

        private static InventorySaveDataV1 ToV1(InventorySaveData legacy)
        {
            var v1 = new InventorySaveDataV1
            {
                currentWeight = legacy.currentWeight,
                itemIds = new List<string>(legacy.itemIds),
                quantities = new List<int>(legacy.quantities)
            };

            for (var i = 0; i < legacy.itemInstances.Count; i++)
            {
                var entry = legacy.itemInstances[i];
                if (entry == null || entry.itemId == SentinelItemId) continue;
                v1.itemInstances.Add(new ItemInstanceSaveDataV1
                {
                    instanceId = entry.instanceId ?? string.Empty,
                    itemId = entry.itemId ?? string.Empty,
                    quantity = entry.quantity,
                    durability = entry.durability,
                    customDataJson = entry.customDataJson ?? string.Empty
                });
            }

            return v1;
        }
    }
}
