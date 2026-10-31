// C3 gameplay adapter for crafting's per-worker store/tool seams: bag first, then nearby containers
// (ContainerQuery, the same query hauling uses). The handler resolves on CanStart/Tick, so the cache
// is short-lived and keyed by WorkerId; the UI builds a fresh set on each refresh.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Work;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;
using Zombera.Jobs;

namespace Zombera.Inventory.Crafting
{
    /// <summary>Reads tool tags/tier from the defs behind a store set; -1 when the tag is not held.</summary>
    public sealed class CraftingToolProvider : IToolProvider
    {
        private ItemStoreSet _stores;

        public CraftingToolProvider(ItemStoreSet stores)
        {
            _stores = stores;
        }

        public void Rebind(ItemStoreSet stores)
        {
            _stores = stores;
        }

        public int HighestToolTier(string tag)
        {
            if (string.IsNullOrEmpty(tag) || _stores == null)
            {
                return -1;
            }

            var best = -1;
            var stores = _stores.Stores;
            for (var i = 0; i < stores.Count; i++)
            {
                var store = stores[i];
                if (store == null)
                {
                    continue;
                }

                var contents = store.Contents;
                for (var j = 0; j < contents.Count; j++)
                {
                    if (!InventoryRuntime.TryGetDefinition(contents[j].DefId, out var def) ||
                        !HasTag(def, tag))
                    {
                        continue;
                    }

                    if (def.toolTier > best)
                    {
                        best = def.toolTier;
                    }
                }
            }

            return best;
        }

        private static bool HasTag(ItemDefinition def, string tag)
        {
            var tags = def.tags;
            if (tags == null)
            {
                return false;
            }

            for (var i = 0; i < tags.Length; i++)
            {
                if (string.Equals(tags[i], tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Builds bag-first <see cref="ItemStoreSet"/>s for a worker or for the UI's selected unit.</summary>
    public sealed class CraftingWorkerStores
    {
        private const float NearRadiusM = 10f;
        private const float CacheSeconds = 0.25f;

        private sealed class Entry
        {
            public readonly InventoryCraftStores Stores;
            public readonly CraftingToolProvider Tools;
            public float BuiltAt;

            public Entry(ItemStoreSet set)
            {
                Stores = new InventoryCraftStores(set);
                Tools = new CraftingToolProvider(set);
            }
        }

        private readonly Dictionary<long, Entry> _entries = new Dictionary<long, Entry>();
        private readonly List<IItemStore> _buffer = new List<IItemStore>(16);
        private readonly List<ContainerCandidate> _candidates = new List<ContainerCandidate>(16);
        private readonly List<ContainerRecord> _scratch = new List<ContainerRecord>(16);

        public ICraftStores StoresFor(IJobWorker worker)
        {
            return EntryFor(worker).Stores;
        }

        public IToolProvider ToolsFor(IJobWorker worker)
        {
            return EntryFor(worker).Tools;
        }

        /// <summary>UI path: a fresh set so an inventory change is visible on the next refresh.</summary>
        public ICraftStores StoresForUnit(IUnit unit, IInventoryHolder inventory)
        {
            ItemStoreSet set;
            return TryBuildUnitSet(unit, inventory, out set) ? new InventoryCraftStores(set) : null;
        }

        /// <summary>UI path: tools read from the same unit set; null when the unit has no bag.</summary>
        public IToolProvider ToolsForUnit(IUnit unit, IInventoryHolder inventory)
        {
            ItemStoreSet set;
            return TryBuildUnitSet(unit, inventory, out set) ? new CraftingToolProvider(set) : null;
        }

        public void Clear()
        {
            _entries.Clear();
        }

        private Entry EntryFor(IJobWorker worker)
        {
            var id = worker != null ? worker.WorkerId : 0L;
            var now = Time.unscaledTime;
            Entry entry;
            if (_entries.TryGetValue(id, out entry) && now - entry.BuiltAt < CacheSeconds)
            {
                return entry;
            }

            var set = BuildWorkerSet(worker);
            if (entry == null)
            {
                entry = new Entry(set);
                _entries[id] = entry;
            }
            else
            {
                entry.Stores.Rebind(set);
                entry.Tools.Rebind(set);
            }

            entry.BuiltAt = now;
            return entry;
        }

        private ItemStoreSet BuildWorkerSet(IJobWorker worker)
        {
            var bag = ResolveBag(worker);
            var position = worker != null ? worker.Position : JobVec2.Zero;
            return BuildSet(bag, position.X, position.Z);
        }

        private static IItemStore ResolveBag(IJobWorker worker)
        {
            if (worker == null)
            {
                return null;
            }

            var unit = ResolveUnit(worker);
            IItemStore bag;
            return unit != null && UnitItemStores.TryGet(unit, out bag) ? bag : null;
        }

        private static Unit ResolveUnit(IJobWorker worker)
        {
            if (worker is SquadWorkerFacts facts && facts.Unit != null)
            {
                return facts.Unit;
            }

            var host = WorkManager.Instance;
            Unit unit;
            return host != null && host.TryGetWorkerUnit(worker.WorkerId, out unit) ? unit : null;
        }

        private bool TryBuildUnitSet(
            IUnit unit,
            IInventoryHolder inventory,
            out ItemStoreSet set)
        {
            var bag = ResolveUnitBag(unit, inventory);
            if (bag == null)
            {
                set = null;
                return false;
            }

            var position = PositionOf(unit, inventory);
            set = BuildSet(bag, position.x, position.z);
            return true;
        }

        private static IItemStore ResolveUnitBag(IUnit unit, IInventoryHolder inventory)
        {
            if (unit is Unit unitComponent)
            {
                IItemStore bag;
                if (UnitItemStores.TryGet(unitComponent, out bag))
                {
                    return bag;
                }
            }

            return inventory is UnitInventory unitInventory ? unitInventory.Store : null;
        }

        private static Vector3 PositionOf(IUnit unit, IInventoryHolder inventory)
        {
            if (unit is Component unitComponent)
            {
                return unitComponent.transform.position;
            }

            return inventory is Component inventoryComponent
                ? inventoryComponent.transform.position
                : Vector3.zero;
        }

        private ItemStoreSet BuildSet(IItemStore bag, float x, float z)
        {
            _buffer.Clear();
            if (bag != null)
            {
                _buffer.Add(bag);
            }

            var found = ContainerQuery.StoresNear(
                InventoryRuntime.Registry,
                new WorldPoint(x, 0f, z),
                NearRadiusM,
                null,
                _candidates,
                _scratch);
            for (var i = 0; i < found; i++)
            {
                var store = _candidates[i].Store;
                if (store != null && !ReferenceEquals(store, bag))
                {
                    _buffer.Add(store);
                }
            }

            return new ItemStoreSet(_buffer);
        }
    }
}
