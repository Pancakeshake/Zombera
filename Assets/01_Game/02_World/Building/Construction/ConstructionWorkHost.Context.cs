// ConstructionWorkHost.Context.cs
// Scope: the IConstructionJobContext implementation. Records are resolved from the host's own table
// (B3 placement) or from the streamed tile cache via the live PlayerStructure marker; materials are
// taken atomically across the builder bag first and base storage second, and refunds go the other way
// round (storage first) so a finished piece never depends on the worker still being nearby.
using System.Collections.Generic;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;

namespace Zombera.World.Building.Construction
{
    public sealed partial class ConstructionWorkHost
    {
        public bool TryGetDef(string defId, out BuildPieceDef def) => BuildCatalog.TryGet(defId, out def);

        public bool TryGetRecord(long structureId, out StructureRecord record)
        {
            if (_records.TryGetValue(structureId, out record) && record != null)
            {
                return true;
            }

            if (!PlayerStructureRegistry.TryGet(structureId, out var piece) || piece == null ||
                !PlayerStructureSaveCache.TryGetTile(piece.TileX, piece.TileZ, out var tile) || tile == null)
            {
                record = null;
                return false;
            }

            var structures = tile.Structures;
            for (var i = 0; i < structures.Count; i++)
            {
                var candidate = structures[i];
                if (candidate != null && candidate.StructureId.Value == structureId)
                {
                    record = candidate;
                    _records[structureId] = candidate;
                    return true;
                }
            }

            record = null;
            return false;
        }

        public bool TryGetWorldPose(long structureId, out Vec3 groundPosition, out float yawDegrees)
        {
            if (PlayerStructureRegistry.TryGet(structureId, out var piece) && piece != null)
            {
                var pieceTransform = piece.transform;
                var position = pieceTransform.position;
                groundPosition = new Vec3(position.x, position.y, position.z);
                yawDegrees = pieceTransform.eulerAngles.y;
                return true;
            }

            groundPosition = Vec3.Zero;
            yawDegrees = 0f;
            return false;
        }

        /// <summary>Writes the live job fields into the tile cache so the save provider serializes them.</summary>
        public void StoreRecord(StructureRecord record)
        {
            if (record == null)
            {
                return;
            }

            var id = record.StructureId.Value;
            _records[id] = record;
            if (record.State == StructureState.Ghost || !_persistedIds.Add(id))
            {
                return;
            }

            if (!PlayerStructureRegistry.TryGet(id, out var piece) || piece == null ||
                !PlayerStructureSaveCache.TryGetTile(piece.TileX, piece.TileZ, out var tile) || tile == null)
            {
                _persistedIds.Remove(id);
                return;
            }

            if (!ContainsRecord(tile, id))
            {
                tile.Structures.Add(record);
            }
        }

        public bool CanConsume(long workerId, long structureId, ItemCost[] cost)
        {
            if (cost == null || cost.Length == 0)
            {
                return true;
            }

            BuildStores(workerId, structureId, true);
            for (var i = 0; i < cost.Length; i++)
            {
                if (CountAcrossStores(cost[i].ItemId) < cost[i].Count)
                {
                    return false;
                }
            }

            return true;
        }

        public bool TryConsume(long workerId, long structureId, ItemCost[] cost)
        {
            BuildStores(workerId, structureId, true);
            FillRequests(cost);
            _taken.Clear();
            return new ItemStoreSet(_stores).TryTakeAll(_requests, _taken);
        }

        public bool Refund(long workerId, long structureId, ItemCost[] refund)
        {
            if (refund == null || refund.Length == 0)
            {
                return true;
            }

            BuildStores(workerId, structureId, false);
            var set = new ItemStoreSet(_stores);
            var all = true;
            for (var i = 0; i < refund.Length; i++)
            {
                all &= set.TryAdd(refund[i].ItemId, refund[i].Count);
            }

            return all;
        }

        // ------------------------------------------------------------------ stores

        private void BuildStores(long workerId, long structureId, bool bagFirst)
        {
            _stores.Clear();
            if (!bagFirst)
            {
                AddBaseStores(structureId);
            }

            AddBag(workerId);

            if (bagFirst)
            {
                AddBaseStores(structureId);
            }
        }

        private void AddBag(long workerId)
        {
            if (workerId == 0L || _workManager == null ||
                !_workManager.TryGetWorkerUnit(workerId, out var unit) || unit == null)
            {
                return;
            }

            if (UnitItemStores.TryGet(unit, out var bag) && bag != null)
            {
                _stores.Add(bag);
            }
        }

        private void AddBaseStores(long structureId)
        {
            if (!TryGetRecord(structureId, out var record))
            {
                return;
            }

            var baseId = record.BaseId;
            if (baseId.HasValue && baseId.Value.Value > 0L && baseId.Value.Value <= int.MaxValue)
            {
                _baseStorage.StoresNear((int)baseId.Value.Value, _materialSearchRadiusMeters, _candidates);
                for (var i = 0; i < _candidates.Count; i++)
                {
                    if (_candidates[i].Store != null)
                    {
                        _stores.Add(_candidates[i].Store);
                    }
                }

                if (_candidates.Count > 0)
                {
                    return;
                }
            }

            if (!TryGetWorldPose(structureId, out var centre, out _))
            {
                return;
            }

            _nearbyContainers.Clear();
            InventoryRuntime.Registry.CopyNear(
                new WorldPoint(centre.X, centre.Y, centre.Z), _materialSearchRadiusMeters, _nearbyContainers);
            for (var i = 0; i < _nearbyContainers.Count; i++)
            {
                if (_nearbyContainers[i].Store != null)
                {
                    _stores.Add(_nearbyContainers[i].Store);
                }
            }
        }

        private int CountAcrossStores(string itemId)
        {
            var total = 0;
            for (var i = 0; i < _stores.Count; i++)
            {
                total += _stores[i].Count(itemId);
            }

            return total;
        }

        private void FillRequests(ItemCost[] cost)
        {
            _requests.Clear();
            if (cost == null)
            {
                return;
            }

            for (var i = 0; i < cost.Length; i++)
            {
                if (cost[i].Count > 0 && !string.IsNullOrEmpty(cost[i].ItemId))
                {
                    _requests.Add(new ItemRequest(cost[i].ItemId, cost[i].Count));
                }
            }
        }

        private static bool ContainsRecord(StructureTileRecord tile, long structureId)
        {
            var structures = tile.Structures;
            for (var i = 0; i < structures.Count; i++)
            {
                if (structures[i] != null && structures[i].StructureId.Value == structureId)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
