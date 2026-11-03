// ConstructionWorkHost.Completion.cs
// Scope: what a finished job does to the world (PLAN §6.5-§6.6). Complete/upgrade register the piece
// with the NavMesh host, the perception occluder/light host, the Inventory container and the station
// port; deconstruct unregisters all of them and removes the piece. Work ticks publish the
// rate-limited Work noise through the same perception host.
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Inventory;

namespace Zombera.World.Building.Construction
{
    public sealed partial class ConstructionWorkHost
    {
        private const string BaseContainerPrefix = "bld:";

        public void OnWorkTicked(long workerId, long structureId, ConstructionJobType jobType)
        {
            if (!TryGetWorldPose(structureId, out var centre, out _))
            {
                return;
            }

            var position = new Vector3(centre.X, centre.Y, centre.Z);
            var builder = BuilderOf(workerId);

            if (jobType == ConstructionJobType.Deconstruct)
            {
                StructurePerceptionHost.PublishDemolitionNoise(builder, position);
                return;
            }

            if (TryGetRecord(structureId, out var record) && BuildCatalog.TryGet(record.DefId, out var def))
            {
                StructurePerceptionHost.PublishBuildWork(builder, position, def);
                BuildVfxHooks.PlayWork(def, builder != null ? builder.transform.position : position);
            }
        }

        public void ApplyCompletion(StructureRecord record, ConstructionJobType jobType, long workerId)
        {
            if (record == null)
            {
                return;
            }

            var id = record.StructureId.Value;
            _records[id] = record;
            PlayerStructureRegistry.TryGet(id, out var piece);
            var root = piece != null ? piece.gameObject : null;

            if (jobType == ConstructionJobType.Deconstruct)
            {
                RemoveCompletedStructure(record, piece, root);
                return;
            }

            BuildCatalog.TryGet(record.DefId, out var def);
            if (piece != null)
            {
                piece.Configure(id, record.DefId, record.Tier, piece.TileX, piece.TileZ, record.BaseId?.Value ?? 0L);
            }

            AttachWorld(record, def, piece, root, jobType, workerId);

            if (jobType != ConstructionJobType.Deconstruct && record.State == StructureState.Complete && root != null)
            {
                BuildVfxHooks.PlayCompletion(def, root.transform.position);
            }

            // A build is the record's FIRST transition to a live, complete piece; upgrade and repair are not.
            // A save/tile load raises the same event from StructureTileStreamHost.
            if (jobType == ConstructionJobType.Build)
            {
                StructureLifecycle.RaisePlaced(record.StructureId, record.DefId);
            }

            if (_logLifecycle)
            {
                Debug.Log("[ConstructionWork] piece#" + id + " " + jobType + " complete tier=" + record.Tier, this);
            }
        }

        private void AttachWorld(
            StructureRecord record,
            BuildPieceDef def,
            PlayerStructure piece,
            GameObject root,
            ConstructionJobType jobType,
            long workerId)
        {
            if (def == null || piece == null || root == null)
            {
                return;
            }

            var position = root.transform.position;

            // §5.4 player-piece branch: colliders/layer, carve lease or rebake, and the session registry.
            PlayerStructureFixup.ApplyComplete(record, root, position);

            StructurePerceptionHost.AttachToPiece(root, def);

            if (ConstructionJobSpec.RegistersWorldServicesOnComplete(jobType))
            {
                EnsureContainer(record, def, position);
                _stationPort.Register(record, def);
            }
            else if (jobType == ConstructionJobType.Upgrade)
            {
                _stationPort.SetTier(record);
            }

            ReportVandalism(workerId, position, root);
        }

        private void RemoveCompletedStructure(StructureRecord record, PlayerStructure piece, GameObject root)
        {
            var id = record.StructureId.Value;
            RemoveFromTile(piece, id);

            if (!string.IsNullOrEmpty(record.ContainerId))
            {
                InventoryRuntime.Registry.Destroy(record.ContainerId, true);
            }

            _stationPort.Unregister(record);

            // Release the NavMesh lease before the root goes away: Release still needs the lease, and a
            // Destroyed event would only add a TrackBroken rebake for a piece that no longer exists. The
            // fixup also drops the registry entry; the lifecycle event says the RECORD was deleted.
            PlayerStructureFixup.Release(record.StructureId);
            if (root != null)
            {
                StructurePerceptionHost.Instance?.DetachStructure(root);
                Destroy(root);
            }

            _records.Remove(id);
            StructureLifecycle.RaiseRemoved(record.StructureId, record.DefId);

            if (_logLifecycle)
            {
                Debug.Log("[ConstructionWork] piece#" + id + " deconstructed and removed.", this);
            }
        }

        private static void RemoveFromTile(PlayerStructure piece, long structureId)
        {
            if (piece == null ||
                !PlayerStructureSaveCache.TryGetTile(piece.TileX, piece.TileZ, out var tile) || tile == null)
            {
                return;
            }

            var structures = tile.Structures;
            for (var i = structures.Count - 1; i >= 0; i--)
            {
                if (structures[i] != null && structures[i].StructureId.Value == structureId)
                {
                    structures.RemoveAt(i);
                }
            }
        }

        private void EnsureContainer(StructureRecord record, BuildPieceDef def, Vector3 position)
        {
            if (string.IsNullOrEmpty(def.ContainerTypeId))
            {
                return;
            }

            var containerId = string.IsNullOrEmpty(record.ContainerId)
                ? BaseContainerId(record.StructureId.Value)
                : record.ContainerId;
            record.ContainerId = containerId;
            if (InventoryRuntime.Registry.TryGet(containerId, out _))
            {
                return;
            }

            var kind = KindForContainerType(def.ContainerTypeId);
            var volume = _containerKinds.TryGet(kind, out var kindDef) ? kindDef.VolumeL : FallbackContainerVolumeLiters;
            var store = new ItemContainer(
                containerId,
                ItemOwner.Player,
                new VolumeCapacity(volume, System.Array.Empty<string>()),
                InventoryRuntime.Ids,
                InventoryRuntime.Catalog);

            InventoryRuntime.Registry.Register(new ContainerRecord(
                containerId,
                kind,
                ItemOwner.Player,
                new WorldPoint(position.x, position.y, position.z),
                BaseIdOf(record),
                store,
                null,
                null,
                null,
                0u));
        }

        /// <summary>
        /// The catalogue's four container ids have no Inventory kind yet (the names are still pending),
        /// so map them onto the closest existing kind. B3 can replace this with Inventory's own table.
        /// </summary>
        private static ContainerKind KindForContainerType(string containerTypeId)
        {
            switch (containerTypeId)
            {
                case BuildItemIds.ContainerLockerTall:
                    return ContainerKind.Locker;
                case BuildItemIds.ContainerStashHidden:
                    return ContainerKind.Stash;
                default:
                    return ContainerKind.Crate;
            }
        }

        /// <summary>
        /// PLAN §6.6 places a storage piece's container at <c>bld:&lt;n&gt;</c> with n the StructureId
        /// value. It is built here rather than in Inventory's <c>ContainerIds</c> (outside this task's
        /// write scope) so a large long id can never be clamped onto another container's id.
        /// </summary>
        private static string BaseContainerId(long structureId) =>
            BaseContainerPrefix + structureId.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static int BaseIdOf(StructureRecord record)
        {
            var baseId = record.BaseId;
            if (!baseId.HasValue || baseId.Value.Value <= 0L)
            {
                return 0;
            }

            return baseId.Value.Value > int.MaxValue ? int.MaxValue : (int)baseId.Value.Value;
        }

        private GameObject BuilderOf(long workerId)
        {
            if (workerId == 0L || _workManager == null ||
                !_workManager.TryGetWorkerUnit(workerId, out var unit) || unit == null)
            {
                return null;
            }

            return unit.gameObject;
        }

        private void ReportVandalism(long workerId, Vector3 position, GameObject root)
        {
            if (workerId == 0L || root == null || _workManager == null)
            {
                return;
            }

            if (!_workManager.TryGetWorkerUnit(workerId, out var unit) || unit == null)
            {
                return;
            }

            // Exactly one witness per piece; the marker component makes a second call a no-op.
            StructurePerceptionHost.ReportVandalism(unit, position, root);
        }
    }
}
