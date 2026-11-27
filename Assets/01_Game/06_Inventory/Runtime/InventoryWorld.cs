using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Inventory
{
    /// <summary>
    /// The I4 composition root: one container registry (the runtime's, so corpse drops, saves and
    /// world containers share one store) and one <see cref="ContainerSearch" /> built from the
    /// current <see cref="InventorySeams" />. Lazily built; rebuilt when a seam changes.
    /// </summary>
    /// <remarks>
    /// <see cref="Tick" /> is driven once per frame by <see cref="InventoryWorldDriver" /> in world
    /// states only and allocates nothing. <see cref="Reset" /> runs on world-session end and drops
    /// every container so a new session cannot see the previous one's loot.
    /// </remarks>
    public static class InventoryWorld
    {
        private static readonly LootTableSet _emptyTables =
            new LootTableSet(Array.Empty<LootTableDef>());

        private static readonly List<string> _resetIds = new List<string>(64);

        private static ContainerKindCatalog _kinds;
        private static LootTableSet _tables;
        private static ContainerSearch _search;
        private static ContainerRegistry _builtRegistry;
        private static int _builtSeamVersion = -1;
        private static object _searchSource;

        /// <summary>Raised once when a search finishes; carries the searching actor and the result.</summary>
        public static event Action<object, ContainerSearchOutcome> SearchCompleted;

        /// <summary>The one process-wide container registry (shared with saves and corpse drops).</summary>
        public static ContainerRegistry Registry { get { return InventoryRuntime.Registry; } }

        /// <summary>The search verb, rebuilt if a seam was installed after it was first used.</summary>
        public static ContainerSearch Search
        {
            get
            {
                EnsureBuilt();
                return _search;
            }
        }

        public static int BuiltSeamVersion { get { return _builtSeamVersion; } }

        /// <summary>The installed core loot tables; empty until <see cref="InventoryLootData" /> installs them.</summary>
        public static LootTableSet Tables { get { return _tables ?? _emptyTables; } }

        /// <summary>
        /// I4 will install the authored kind/loot tables here. Until then the default kind catalog
        /// and an empty table set are used, which generates valid empty containers.
        /// </summary>
        public static void InstallLootAssets(ContainerKindCatalog kinds, LootTableSet tables)
        {
            CancelSearch();
            _kinds = kinds ?? ContainerKindCatalog.CreateDefault();
            _tables = tables ?? _emptyTables;
            _search = null;
            _builtRegistry = null;
            _builtSeamVersion = -1;
            Debug.Log("[InventoryWorld] Loot assets installed: " + _kinds.All.Count + " kind(s), " +
                      _tables.Count + " table(s).");
        }

        /// <summary>Starts a search for a concrete actor; the Unit itself travels to the theft sink.</summary>
        public static bool TryBeginSearch(Unit actor, string containerId)
        {
            if (actor == null)
            {
                return false;
            }

            if (!BeginSearch(actor.GetHashCode(), containerId, actor))
            {
                return false;
            }

            _searchSource = actor;
            return true;
        }

        /// <summary>Starts a search for an id; the id is resolved back to a Unit by the adapters.</summary>
        public static bool TryBeginSearch(int unitId, string containerId)
        {
            if (!BeginSearch(unitId, containerId, unitId))
            {
                return false;
            }

            _searchSource = unitId;
            return true;
        }

        /// <summary>Ticks the one active search. No-op when idle; never allocates.</summary>
        public static void Tick(float deltaSeconds)
        {
            if (_search == null || !_search.IsRunning)
            {
                return;
            }

            _search.Tick(deltaSeconds, out _);
            if (!_search.IsRunning)
            {
                RaiseSearchCompleted();
            }
        }

        public static void CancelSearch()
        {
            if (_search != null && _search.IsRunning)
            {
                _search.Cancel();
            }

            _searchSource = null;
        }

        /// <summary>Copies the live per-kind record counts for the slot probe.</summary>
        public static void CopyKindCounts(Dictionary<ContainerKind, int> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            foreach (var record in Registry.All)
            {
                destination.TryGetValue(record.Kind, out var count);
                destination[record.Kind] = count + 1;
            }
        }

        /// <summary>World-session end: drop every container and forget the built search.</summary>
        public static void Reset()
        {
            CancelSearch();
            _search = null;
            _searchSource = null;
            _builtRegistry = null;
            _builtSeamVersion = -1;
            ContainerSessionCache.Clear();
            GeneratedClutterLoot.Reset();

            var registry = InventoryRuntime.Registry;
            _resetIds.Clear();
            foreach (var record in registry.All)
            {
                _resetIds.Add(record.ContainerId);
            }

            for (var i = 0; i < _resetIds.Count; i++)
            {
                registry.Unregister(_resetIds[i]);
            }

            _resetIds.Clear();
        }

        private static bool BeginSearch(int unitId, string containerId, object source)
        {
            EnsureBuilt();
            if (!TryResolveSearchStore(containerId, out var store))
            {
                return false;
            }

            // The timed search is a first access too: seed a legacy container from its own table before
            // ContainerSearch freezes a core (empty-table) generation record on the shared store.
            LootContainer.SeedFirstAccessForSearch(store);
            return _search.Begin(unitId, containerId, 1, source);
        }

        /// <summary>
        ///     Mirrors <see cref="ContainerSearch.Begin" />'s own preconditions so a search that cannot
        ///     start never seeds a container as a side effect.
        /// </summary>
        private static bool TryResolveSearchStore(string containerId, out ItemContainer store)
        {
            store = null;
            if (_search.IsRunning)
            {
                return false;
            }

            if (!InventoryRuntime.Registry.TryGet(containerId, out var record) ||
                !(record.Store is ItemContainer container))
            {
                return false;
            }

            if (!_kinds.TryGet(record.Kind, out var kind) || kind.BaseSearchSeconds <= 0f)
            {
                return false;
            }

            store = container;
            return true;
        }

        private static void RaiseSearchCompleted()
        {
            var result = _search.Complete();
            var source = _searchSource;
            _searchSource = null;
            if (!result.Completed)
            {
                return;
            }

            var handler = SearchCompleted;
            if (handler == null)
            {
                return;
            }

            handler(source, new ContainerSearchOutcome(_search.ContainerId, result));
        }

        private static void EnsureBuilt()
        {
            var registry = InventoryRuntime.Registry;
            if (_search != null &&
                ReferenceEquals(_builtRegistry, registry) &&
                _builtSeamVersion == InventorySeams.Version)
            {
                return;
            }

            _kinds ??= ContainerKindCatalog.CreateDefault();
            _tables ??= _emptyTables;
            if (_search != null && _search.IsRunning)
            {
                _search.Cancel();
                _searchSource = null;
            }

            _search = new ContainerSearch(
                registry,
                _kinds,
                _tables,
                InventoryRuntime.Factory,
                InventorySeams.OutbreakStageSource,
                InventorySeams.HouseResidency,
                InventorySeams.NoiseSink);
            _builtRegistry = registry;
            _builtSeamVersion = InventorySeams.Version;
        }
    }
}
