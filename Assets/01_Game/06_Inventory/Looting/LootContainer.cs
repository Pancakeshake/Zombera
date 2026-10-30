#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

#endregion

namespace Zombera.Inventory
{
    /// <summary>
    ///     Container that generates loot on first open using location-based loot tables.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE CONTENTS LIVE IN ONE CORE STORE (<see cref="ItemContainer" />). <see cref="GeneratedLoot" />
    ///     is a projection of that store, so the legacy instant open
    ///     (<see cref="OpenContainer" /> / <see cref="TransferAllTo" />) and the new timed
    ///     <see cref="ContainerSearch" /> drain the same items through
    ///     <see cref="ContainerLootTransfer" /> / <see cref="ItemTransactions" />. A container can
    ///     therefore never be looted twice by the two paths.
    ///     </para>
    ///     <para>
    ///     EVERY enabled instance registers in <see cref="InventoryWorld" />'s registry, because Squad Jobs
    ///     retires the legacy "loot" work path and routes scavenging through that registry. The id is the
    ///     serialised <c>containerId</c> when set, otherwise a deterministic prefix id from
    ///     <see cref="ContainerIdAllocator" />.
    ///     </para>
    /// </remarks>
    public sealed partial class LootContainer : MonoBehaviour
    {
        private static readonly List<LootContainer> ActiveList = new();
        private static readonly Dictionary<int, LootContainer> ActiveById = new();
        private static readonly HashSet<string> _warnedIds = new();

        [SerializeField] private string containerId;
        [SerializeField] private LootLocationType locationType;
        [SerializeField] private int rollCount = 3;
        [SerializeField] private LootTable lootTableSystem;

        private readonly List<ItemStack> _generatedLoot = new();
        private ItemContainer _store;
        private string _resolvedId = string.Empty;
        private ContainerKind _kind = ContainerKind.Stash;
        private int _registryIndex = -1;
        private int _projectedVersion = -1;
        private bool _hasGeneratedLoot;
        private bool _registered;

        public string ContainerId =>
            string.IsNullOrEmpty(_resolvedId) ? containerId : _resolvedId;

        public LootLocationType LocationType => locationType;

        public ContainerKind Kind => _kind;

        /// <summary>True once either loot path has generated or touched this container's store.</summary>
        public bool HasGeneratedLoot =>
            _hasGeneratedLoot || (_store != null && _store.Generation != null);

        /// <summary>Legacy projection of the shared store; refreshed when the store version moves.</summary>
        public IReadOnlyList<ItemStack> GeneratedLoot
        {
            get
            {
                SyncProjection();
                return _generatedLoot;
            }
        }

        /// <summary>
        ///     Enabled containers only, matching FindObjectsByType's default; inactive world tiles are excluded.
        /// </summary>
        public static IReadOnlyList<LootContainer> Active => ActiveList;

        /// <summary>
        ///     Looks up an enabled container by its instance id.
        /// </summary>
        public static bool TryGetActive(int instanceId, out LootContainer container)
        {
            return ActiveById.TryGetValue(instanceId, out container);
        }

        /// <summary>
        ///     Clears the registry so disabled domain reload cannot keep stale entries between play sessions.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetActiveRegistry()
        {
            for (var i = 0; i < ActiveList.Count; i++)
            {
                var container = ActiveList[i];
                if (container != null) container._registryIndex = -1;
            }

            ActiveList.Clear();
            ActiveById.Clear();
            _warnedIds.Clear();
            ContainerIdAllocator.ResetForTests();
        }

        private void Awake()
        {
            EnsureIdAndStore();
        }

        private void OnEnable()
        {
            AddActive();
            Register();
        }

        private void OnDisable()
        {
            Unregister();
            RemoveActive();
        }

        public bool HasLootRemaining()
        {
            if (!HasGeneratedLoot) return true;
            return _store != null && _store.Contents.Count > 0;
        }

        public IReadOnlyList<ItemStack> OpenContainer(int deterministicSeed = 0, float rollMultiplier = 1f)
        {
            EnsureFirstAccess(deterministicSeed, rollMultiplier);
            return GeneratedLoot;
        }

        public bool TransferAllTo(IInventoryHolder targetInventory)
        {
            if (targetInventory == null || _store == null) return false;

            // The FIRST access decides where loot comes from, so a transfer without a prior open must
            // seed the store exactly like OpenContainer would (and never on a second, drained transfer).
            EnsureFirstAccess(0, 1f);

            if (targetInventory is UnitInventory unit)
            {
                var moved = ContainerLootTransfer.TakeAll(
                    _store,
                    unit.Store,
                    ItemOwner.None,
                    false,
                    null,
                    targetInventory,
                    PositionOf(),
                    out _);
                return moved > 0;
            }

            return TransferLegacyHolder(targetInventory);
        }

        private bool TransferLegacyHolder(IInventoryHolder targetInventory)
        {
            var movedAny = false;
            var contents = _store.Contents;
            var index = contents.Count - 1;
            while (index >= 0)
            {
                var item = contents[index];
                index--;
                if (item == null || item.Quantity <= 0) continue;
                if (!InventoryRuntime.TryGetDefinition(item.DefId, out var definition)) continue;
                if (!targetInventory.AddItem(definition, item.Quantity)) continue;
                if (!_store.TryRemove(item.DefId, item.Quantity, null)) continue;

                movedAny = true;
            }

            _projectedVersion = -1;
            SyncProjection();
            return movedAny;
        }

        /// <summary>
        ///     Clears all loot state so a pooled container instance can be reused as a fresh,
        ///     never-opened container. The store and the registry record are replaced together.
        /// </summary>
        public void ResetForReuse()
        {
            var wasRegistered = _registered;
            Unregister();
            _store = null;
            _hasGeneratedLoot = false;
            _projectedVersion = -1;
            _generatedLoot.Clear();
            EnsureIdAndStore();
            if (wasRegistered || isActiveAndEnabled) Register();
        }

        /// <summary>
        ///     Restores persisted loot state during a world load.
        ///     Call from the save system after populating GeneratedLoot from disk.
        /// </summary>
        public void RestoreLootState(IEnumerable<ItemStack> savedLoot)
        {
            EnsureIdAndStore();
            _store.RemoveAll(null);

            if (savedLoot != null)
            {
                foreach (var stack in savedLoot)
                {
                    if (stack.item == null || stack.quantity <= 0) continue;
                    if (!InventoryRuntime.TryGetDef(stack.item.itemId, out var def)) continue;
                    _store.TryAdd(def.Id, stack.quantity);
                }
            }

            _hasGeneratedLoot = true;
            _projectedVersion = -1;
            SyncProjection();
        }

        private void EnsureIdAndStore()
        {
            if (string.IsNullOrEmpty(_resolvedId))
            {
                _resolvedId = ResolveId();
            }

            if (_store == null)
            {
                _store = new ItemContainer(
                    _resolvedId,
                    ItemOwner.None,
                    new VolumeCapacity(float.PositiveInfinity, Array.Empty<string>()),
                    InventoryRuntime.Ids,
                    InventoryRuntime.Catalog);
                _projectedVersion = -1;
            }
        }

        private string ResolveId()
        {
            if (!string.IsNullOrEmpty(containerId))
            {
                return containerId;
            }

            var name = gameObject.name;
            if (name.IndexOf("corpse", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ContainerIdAllocator.Next("corpse");
            }

            if (name.IndexOf("drop", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ContainerIdAllocator.Next("drop");
            }

            return ContainerIdAllocator.NextForLocation(locationType);
        }

        private void Register()
        {
            if (_registered) return;

            EnsureIdAndStore();
            _kind = ContainerKindSupport.LegacyKind(locationType, gameObject.name);
            var registry = InventoryRuntime.Registry;
            var id = ContainerId;
            if (registry.TryGet(id, out var existing))
            {
                if (!ReferenceEquals(existing.Store, _store)) WarnDuplicate(id);
                return;
            }

            var position = transform.position;
            registry.Register(new ContainerRecord(
                id,
                _kind,
                ItemOwner.None,
                new WorldPoint(position.x, position.y, position.z),
                0,
                _store,
                string.Empty,
                string.Empty,
                string.Empty,
                0u));
            _registered = true;
        }

        private void AddActive()
        {
            if (_registryIndex >= 0) return;

            _registryIndex = ActiveList.Count;
            ActiveList.Add(this);
            ActiveById[GetInstanceID()] = this;
        }

        private void RemoveActive()
        {
            if (_registryIndex < 0) return;

            var lastIndex = ActiveList.Count - 1;

            if (_registryIndex != lastIndex)
            {
                var moved = ActiveList[lastIndex];
                ActiveList[_registryIndex] = moved;
                moved._registryIndex = _registryIndex;
            }

            ActiveList.RemoveAt(lastIndex);
            ActiveById.Remove(GetInstanceID());
            _registryIndex = -1;
        }

        private void Unregister()
        {
            if (!_registered) return;

            var registry = InventoryRuntime.Registry;
            if (registry.TryGet(ContainerId, out var record) && ReferenceEquals(record.Store, _store))
            {
                registry.Unregister(ContainerId);
            }

            _registered = false;
        }

        private void SyncProjection()
        {
            if (_store == null || _projectedVersion == _store.Version) return;

            _generatedLoot.Clear();
            var contents = _store.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                if (!InventoryRuntime.TryGetDefinition(item.DefId, out var definition)) continue;
                _generatedLoot.Add(new ItemStack(definition, item.Quantity));
            }

            _projectedVersion = _store.Version;
        }

        private void PublishLootGenerated()
        {
            var totalWeight = 0f;
            var itemCount = 0;
            for (var i = 0; i < _generatedLoot.Count; i++)
            {
                totalWeight += _generatedLoot[i].GetTotalWeight();
                itemCount += _generatedLoot[i].quantity;
            }

            CoreEventBus.PublishGlobal(new LootGeneratedEvent
            {
                ContainerId = ContainerId,
                LocationType = locationType,
                ItemCount = itemCount,
                TotalWeight = totalWeight,
                Position = transform.position
            });
        }

        private WorldPoint PositionOf()
        {
            var position = transform.position;
            return new WorldPoint(position.x, position.y, position.z);
        }

        private void WarnDuplicate(string id)
        {
            if (!_warnedIds.Add(id)) return;
            Debug.LogWarning("[LootContainer] '" + name + "' cannot register id '" + id +
                             "'; another container already holds it.", this);
        }
    }
}
