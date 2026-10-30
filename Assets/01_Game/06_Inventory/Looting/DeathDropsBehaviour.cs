#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Inventory
{
    /// <summary>
    ///     On death, moves the unit's bag and equipped instances into a <c>corpse:&lt;n&gt;</c> container
    ///     through <see cref="ItemTransactions" />. Baked civilians/zombies can additionally drop the
    ///     garment ids recorded by UMA Zombies; that seam is an interface with a null default so this
    ///     adapter compiles while <c>Zombera.AI.BakedBodyOutfits</c> is still off main.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DeathDropsBehaviour : MonoBehaviour
    {
        [Tooltip("Baked body id used for the UMA Zombies outfit lookup. Empty = the unit's UnitId.")]
        [SerializeField] private string _bodyId = string.Empty;

        [Tooltip("Add the baked outfit's garment ids to the corpse when the outfit source is installed.")]
        [SerializeField] private bool _dropBakedGarments = true;

        private static int _nextCorpseNumber = 1;

        private UnitHealth _health;
        private UnitInventory _inventory;
        private EquipmentSystem _equipment;
        private bool _hasDropped;
        private bool _missingOutfitSourceLogged;

        private void OnEnable()
        {
            _health = GetComponent<UnitHealth>();
            if (_health != null) _health.Died += OnUnitDied;
        }

        private void OnDisable()
        {
            if (_health != null) _health.Died -= OnUnitDied;
        }

        /// <summary>Also called directly by <see cref="UnitHealth" />-style death dispatchers.</summary>
        public void OnUnitDied()
        {
            if (_hasDropped) return;
            _hasDropped = true;

            _inventory = GetComponent<UnitInventory>();
            _equipment = GetComponent<EquipmentSystem>();

            var corpse = CreateCorpseContainer();
            MoveBagAndEquipment(corpse);
            AddBakedGarments(corpse);
            if (_inventory != null) _inventory.NotifyInventoryChanged();
        }

        private ItemContainer CreateCorpseContainer()
        {
            var containerId = NextCorpseId();
            var container = new ItemContainer(
                containerId,
                ItemOwner.None,
                new VolumeCapacity(float.PositiveInfinity, Array.Empty<string>()),
                InventoryRuntime.Ids,
                InventoryRuntime.Catalog);

            var position = transform.position;
            InventoryRuntime.Registry.Register(new ContainerRecord(
                containerId,
                ContainerKind.Corpse,
                ItemOwner.None,
                new WorldPoint(position.x, position.y, position.z),
                0,
                container,
                string.Empty,
                string.Empty,
                string.Empty,
                0u));
            return container;
        }

        private static string NextCorpseId()
        {
            var registry = InventoryRuntime.Registry;
            while (true)
            {
                var id = ContainerIds.Corpse(_nextCorpseNumber++);
                if (!registry.TryGet(id, out _)) return id;
            }
        }

        private int MoveBagAndEquipment(ItemContainer corpse)
        {
            var transaction = new ItemTransaction();
            var lines = 0;

            if (_inventory != null)
            {
                var bag = _inventory.Bag;
                var contents = bag.Contents;
                for (var i = 0; i < contents.Count; i++)
                {
                    var item = contents[i];
                    transaction.AddInstance(bag, corpse, item.InstanceId, item.Quantity);
                    lines++;
                }
            }

            lines += AddEquipmentLines(transaction, corpse);
            if (lines == 0) return 0;

            var result = ItemTransactions.TryApply(transaction);
            if (result != ItemTransactionResult.Ok)
            {
                Debug.LogWarning("[DeathDropsBehaviour] Corpse transfer failed: " + result + ".", this);
                return 0;
            }

            return lines;
        }

        private int AddEquipmentLines(ItemTransaction transaction, ItemContainer corpse)
        {
            if (_equipment == null) return 0;
            var core = _equipment.CoreEquipment;
            if (core == null || core.Count == 0) return 0;

            var source = new ItemContainer(
                "corpse-src:" + corpse.StoreId,
                ItemOwner.None,
                new VolumeCapacity(float.PositiveInfinity, Array.Empty<string>()),
                InventoryRuntime.Ids,
                InventoryRuntime.Catalog);

            var slots = new List<KeyValuePair<EquipSlot, ItemInstance>>(core.Count);
            core.CopyEquipped(slots);

            var lines = 0;
            for (var i = 0; i < slots.Count; i++)
            {
                if (core.Unequip(slots[i].Key, source) != EquipResult.Ok) continue;
            }

            var contents = source.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                transaction.AddInstance(source, corpse, item.InstanceId, item.Quantity);
                lines++;
            }

            return lines;
        }

        private void AddBakedGarments(ItemContainer corpse)
        {
            if (!_dropBakedGarments) return;

            var source = CorpseOutfitSources.Current;
            if (source == null)
            {
                if (_missingOutfitSourceLogged) return;
                _missingOutfitSourceLogged = true;
                Debug.Log("[DeathDropsBehaviour] No ICorpseOutfitSource installed; corpse garments are skipped.", this);
                return;
            }

            var outfit = new List<CorpseOutfitSlot>(8);
            if (!source.TryGetOutfit(ResolveBodyId(), outfit, out _) || outfit.Count == 0) return;

            var already = new List<ItemInstance>(8);
            corpse.CopyInstances(already);
            var defIds = new List<string>(outfit.Count);
            CorpseLootPlanner.CopyGarmentDefIds(InventoryRuntime.Catalog, outfit, already, defIds);

            for (var i = 0; i < defIds.Count; i++)
            {
                if (!corpse.TryAdd(defIds[i], 1))
                {
                    Debug.LogWarning("[DeathDropsBehaviour] Could not add garment '" + defIds[i] + "' to corpse.", this);
                }
            }
        }

        private string ResolveBodyId()
        {
            if (!string.IsNullOrEmpty(_bodyId)) return _bodyId;
            var unit = GetComponent<Unit>();
            return unit != null && !string.IsNullOrEmpty(unit.UnitId) ? unit.UnitId : name;
        }
    }
}
