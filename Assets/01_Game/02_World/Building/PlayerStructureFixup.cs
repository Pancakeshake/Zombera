// PlayerStructureFixup.cs
// Scope: the player-piece branch of PLAN §5.4 / §5.7. City spawners keep RuntimePlacedStructureFixer; a
// player piece goes through here instead, because it must (a) exist as a site with a carve lease and no
// bake, and (b) only become a layer-7 bake blocker once it is Complete.
//
// It also feeds StructureRegistryHost on every state, so the registry is exactly the set of live pieces.
// A passable piece (Farm) never carves and never asks for a rebake; it only keeps its collider on layer 0.
using UnityEngine;
using Zombera.Building;
using Zombera.World.Building.Navigation;

namespace Zombera.World.Building
{
    /// <summary>Applies the §5.4/§5.7 semantics of a player piece to the NavMesh host and the registry.</summary>
    public static class PlayerStructureFixup
    {
        /// <summary>Footprint to use for this piece: the catalogue row at the pose, else its colliders.</summary>
        public static bool TryResolveFootprint(
            StructureRecord record,
            GameObject root,
            Vector3 groundPosition,
            out StructureFootprint footprint)
        {
            footprint = default;
            if (record == null) return false;

            if (!string.IsNullOrEmpty(record.DefId) &&
                StructureFootprint.TryFromDef(record.DefId, groundPosition, record.YawDeg, out footprint))
            {
                return true;
            }

            return root != null && StructureFootprint.TryFromColliders(root, out footprint);
        }

        /// <summary>Just placed: a site. Carve lease, no bake, colliders on layer 0.</summary>
        public static void ApplySite(StructureRecord record, GameObject root, Vector3 groundPosition)
        {
            if (!TryResolveFootprint(record, root, groundPosition, out var footprint)) return;

            if (IsPassable(record))
            {
                StructureNavMeshHost.Instance?.TrackPassable(record.StructureId.Value, root, footprint);
            }
            else
            {
                StructureNavMeshHost.Instance?.TrackSite(record.StructureId.Value, root, footprint);
            }

            Register(record, groundPosition, footprint);
        }

        /// <summary>Finished: layer-7 blocker + rebake for permanent pieces, carve only for destructibles.</summary>
        public static void ApplyComplete(StructureRecord record, GameObject root, Vector3 groundPosition)
        {
            if (!TryResolveFootprint(record, root, groundPosition, out var footprint)) return;

            if (IsPassable(record))
            {
                StructureNavMeshHost.Instance?.TrackPassable(record.StructureId.Value, root, footprint);
            }
            else
            {
                var category = BuildCatalog.TryGet(record.DefId, out var def) ? def.Category : BuildCategory.Structure;
                StructureNavMeshHost.Instance?.TrackComplete(
                    record.StructureId.Value, root, record.DefId, category, footprint, record.Opened);
            }

            Register(record, groundPosition, footprint);
        }

        /// <summary>A record spawned from the cache: its saved state decides the mechanism.</summary>
        public static void ApplyRestored(
            StructureRecord record,
            GameObject root,
            Vector3 groundPosition,
            in StructureFootprint footprint)
        {
            if (record == null || root == null) return;

            if (IsPassable(record))
            {
                StructureNavMeshHost.Instance?.TrackPassable(record.StructureId.Value, root, footprint);
                Register(record, groundPosition, footprint);
                return;
            }

            switch (record.State)
            {
                case StructureState.Broken:
                    StructureNavMeshHost.Instance?.TrackBroken(record.StructureId.Value, root, footprint);
                    break;

                case StructureState.Complete:
                    ApplyComplete(record, root, groundPosition);
                    return;

                default:
                    StructureNavMeshHost.Instance?.TrackSite(record.StructureId.Value, root, footprint);
                    break;
            }

            Register(record, groundPosition, footprint);
        }

        /// <summary>Despawn/removal: release the lease and drop the registry entry. No lifecycle event.</summary>
        public static void Release(StructureId structureId)
        {
            if (structureId.IsNone) return;

            StructureNavMeshHost.Instance?.Release(structureId.Value);
            StructureRegistryHost.Unregister(structureId);
        }

        private static bool IsPassable(StructureRecord record) =>
            record != null && StructureFootprint.IsPassableDef(record.DefId);

        private static void Register(StructureRecord record, Vector3 groundPosition, in StructureFootprint footprint)
        {
            if (record == null || record.StructureId.IsNone) return;

            var halfX = Mathf.Max(StructureFootprint.MinimumAxisMeters, footprint.Size.x) * 0.5f;
            var halfZ = Mathf.Max(StructureFootprint.MinimumAxisMeters, footprint.Size.z) * 0.5f;

            if (BuildCatalog.TryGet(record.DefId, out var def) && def != null)
            {
                halfX = def.FootprintMeters.X * 0.5f;
                halfZ = def.FootprintMeters.Z * 0.5f;
            }

            var position = new Vec3(groundPosition.x, groundPosition.y, groundPosition.z);
            var footprint2D = new Footprint2D(
                new Vec2(groundPosition.x, groundPosition.z), halfX, halfZ, record.YawDeg);
            StructureRegistryHost.Register(record.StructureId, position, footprint2D);
        }
    }
}
