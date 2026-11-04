// Inventory Storage adapter for ILandscapeMaterialPort. Deposit walks ContainerQuery.StoresNear
// and TryAdds per store; a raise takes the whole unit's dirt before its commit through
// ItemStoreSet.TryTakeAll, so a short store never leaves a half-paid raise.
//
// Live defs (verified in the LIVE tree, 2026-10-28): mat_dirt / mat_stone / mat_clay exist as
// ItemDefinition assets with the "material" tag. The plan's capped ItemPickup spoil pile is NOT
// spawned here: overflow is returned to the handler, which counts it in LandscapeJob.SpoilUnits.
// There is no authored pickup prefab to instantiate, and spawning one is outside this port.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Inventory;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed class InventoryMaterialPort : ILandscapeMaterialPort
    {
        public const string DirtDefId = "mat_dirt";
        public const string StoneDefId = "mat_stone";
        public const string ClayDefId = "mat_clay";

        /// <summary>The plan's store search radius around the work unit.</summary>
        public const float SearchRadiusMeters = 24f;

        private readonly IContainerRegistry _registry;
        private readonly ItemCatalog _catalog;
        private readonly List<ContainerCandidate> _candidates = new(16);
        private readonly List<ContainerRecord> _scratch = new(16);
        private readonly List<IItemStore> _stores = new(8);
        private readonly List<ItemInstance> _taken = new(8);
        private readonly ItemRequest[] _request = new ItemRequest[1];
        private bool _missingDefLogged;

        public InventoryMaterialPort(IContainerRegistry registry, ItemCatalog catalog)
        {
            _registry = registry;
            _catalog = catalog;
        }

        public int Deposit(float siteX, float siteZ, MaterialKind kind, int units)
        {
            if (units <= 0 || !TryResolveDef(kind, out string defId))
            {
                return 0;
            }

            FindStores(siteX, siteZ);
            int remaining = units;
            int accepted = 0;
            for (int i = 0; i < _candidates.Count && remaining > 0; i++)
            {
                IItemStore store = _candidates[i].Store;
                if (store == null)
                {
                    continue;
                }

                int take = MaxAddable(store, defId, remaining);
                if (take <= 0 || !store.TryAdd(defId, take))
                {
                    continue;
                }

                accepted += take;
                remaining -= take;
            }

            return accepted;
        }

        public bool TryTakeDirt(float siteX, float siteZ, int units)
        {
            if (units <= 0)
            {
                return true;
            }

            if (!TryResolveDef(MaterialKind.Dirt, out string defId))
            {
                return false;
            }

            FindStores(siteX, siteZ);
            _stores.Clear();
            for (int i = 0; i < _candidates.Count; i++)
            {
                IItemStore store = _candidates[i].Store;
                if (store != null)
                {
                    _stores.Add(store);
                }
            }

            if (_stores.Count == 0)
            {
                return false;
            }

            // Sum first: CanTake is the all-or-nothing check, so a short store never removes a
            // partial payment. TryTakeAll then journals and rewinds on a race.
            var set = new ItemStoreSet(_stores);
            if (!set.CanTake(defId, units))
            {
                return false;
            }

            _taken.Clear();
            _request[0] = new ItemRequest(defId, units);
            return set.TryTakeAll(_request, _taken);
        }

        private void FindStores(float siteX, float siteZ)
        {
            if (_registry == null)
            {
                _candidates.Clear();
                return;
            }

            var point = new WorldPoint(siteX, 0f, siteZ);
            ContainerQuery.StoresNear(_registry, in point, SearchRadiusMeters, null, _candidates, _scratch);
        }

        private static int MaxAddable(IItemStore store, string defId, int remaining)
        {
            if (remaining <= 0 || !store.CanAdd(defId, 1))
            {
                return 0;
            }

            int low = 1;
            int high = remaining;
            while (low < high)
            {
                int mid = low + ((high - low + 1) / 2);
                if (store.CanAdd(defId, mid))
                {
                    low = mid;
                }
                else
                {
                    high = mid - 1;
                }
            }

            return low;
        }

        private bool TryResolveDef(MaterialKind kind, out string defId)
        {
            defId = kind switch
            {
                MaterialKind.Stone => StoneDefId,
                MaterialKind.Clay => ClayDefId,
                _ => DirtDefId,
            };

            if (_catalog != null && _catalog.TryGet(defId, out _))
            {
                return true;
            }

            LogMissingDefOnce(defId);
            return false;
        }

        private void LogMissingDefOnce(string defId)
        {
            if (_missingDefLogged)
            {
                return;
            }

            _missingDefLogged = true;
            Debug.LogWarning("[Landscaping] Item def '" + defId +
                             "' is absent from the item catalog; landscaping materials will not move. " +
                             "Further missing defs are not logged.");
        }
    }
}
