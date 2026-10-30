using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Inventory
{
    /// <summary>
    /// The single runtime entry point for the core item model: one catalog, one instance-id
    /// allocator and one container registry, built lazily on first use.
    /// </summary>
    /// <remarks>
    /// Lazily built because Unity gives no ordering guarantee between <c>Awake</c>, scene load and
    /// the first save provider call. Everything here is main-thread state; no locking is needed and
    /// no Unity API is called per frame.
    /// </remarks>
    public static class InventoryRuntime
    {
        private static ItemCatalog _catalog;
        private static Dictionary<string, ItemDefinition> _definitions;
        private static ItemInstanceIdAllocator _ids;
        private static ContainerRegistry _registry;
        private static ItemFactory _factory;

        public static ItemCatalog Catalog
        {
            get
            {
                EnsureBuilt();
                return _catalog;
            }
        }

        public static ItemInstanceIdAllocator Ids
        {
            get
            {
                EnsureBuilt();
                return _ids;
            }
        }

        public static ContainerRegistry Registry
        {
            get
            {
                EnsureBuilt();
                return _registry;
            }
        }

        public static ItemFactory Factory
        {
            get
            {
                EnsureBuilt();
                return _factory;
            }
        }

        public static bool TryGetDefinition(string defId, out ItemDefinition definition)
        {
            EnsureBuilt();
            if (string.IsNullOrEmpty(defId))
            {
                definition = null;
                return false;
            }

            return _definitions.TryGetValue(defId, out definition);
        }

        public static ItemDefinition GetDefinition(string defId)
        {
            if (TryGetDefinition(defId, out var definition))
            {
                return definition;
            }

            throw new KeyNotFoundException("Unknown item id: " + (defId ?? "<null>"));
        }

        public static bool TryGetDef(string defId, out ItemDef def)
        {
            return Catalog.TryGet(defId, out def);
        }

        /// <summary>Test hook: drops the cached catalog, ids and registry.</summary>
        public static void ResetForTests()
        {
            _catalog = null;
            _definitions = null;
            _ids = null;
            _registry = null;
            _factory = null;
            ItemSaveRegistry.ResetBootValidationForTests();
        }

        private static void EnsureBuilt()
        {
            if (_catalog != null)
            {
                return;
            }

            var registry = FindRegistry();
            IEnumerable<ItemDefinition> assets;
            if (registry != null)
            {
                registry.Initialize();
                var resolved = new List<ItemDefinition>(registry.ResolvedCount);
                registry.CopyResolved(resolved);
                assets = resolved;
            }
            else
            {
                assets = Resources.FindObjectsOfTypeAll<ItemDefinition>();
            }

            _catalog = ItemCatalogProvider.Build(assets, out _definitions);
            _ids = new ItemInstanceIdAllocator();
            _registry = new ContainerRegistry();
            _factory = new ItemFactory(_catalog, _ids);
        }

        private static ItemSaveRegistry FindRegistry()
        {
            var registries = Resources.FindObjectsOfTypeAll<ItemSaveRegistry>();
            if (registries == null || registries.Length == 0)
            {
                return null;
            }

            if (registries.Length > 1)
            {
                Debug.LogWarning("[InventoryRuntime] More than one ItemSaveRegistry asset is present; using '" +
                                 registries[0].name + "'.");
            }

            return registries[0];
        }
    }
}
