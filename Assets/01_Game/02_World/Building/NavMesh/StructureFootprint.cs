// StructureFootprint.cs
// Scope: the explicit box a placed piece occupies, used by the NavMesh carve and region-rebake paths.
//
// WHY THIS EXISTS. RequestRegionRebake must receive an EXPLICIT Bounds: collider.bounds is stale until the
// next physics sync (PLAN 5.7), and a prefab's collider set can lag the catalogue. The catalogue footprint
// is known the moment the save record is read, so the host can hand the NavMesh a box that is correct at
// the piece pose instead of waiting a frame for physics. The same box, unrotated, sizes the carve
// NavMeshObstacle - an obstacle child inherits the piece rotation, so it needs the unrotated size.
//
// The catalogue's FootprintMeters is (width X, height Y, depth Z) with the pivot on the GROUND at the
// piece origin, so the box centre sits half a height above the piece position.

using System;
using UnityEngine;
using Zombera.Building;

namespace Zombera.World.Building.Navigation
{
    /// <summary>One piece's box at its world pose: oriented size plus the world AABB the NavMesh planner wants.</summary>
    public readonly struct StructureFootprint
    {
        /// <summary>Used when a catalogue row leaves the height at zero.</summary>
        public const float FallbackHeightMeters = 2.5f;

        /// <summary>Reject degenerate axes so Recast never receives a zero-thickness box.</summary>
        public const float MinimumAxisMeters = 0.05f;

        public readonly Vector3 Center;
        public readonly Vector3 Size;
        public readonly Quaternion Rotation;

        public StructureFootprint(Vector3 center, Vector3 size, Quaternion rotation)
        {
            Center = center;
            Size = size;
            Rotation = rotation;
        }

        /// <summary>
        ///     World AABB enclosing the oriented box. Slightly larger than the piece when it is yawed; that
        ///     is the right trade for a rebake region, whose cost depends on the tile, not on a few cm.
        /// </summary>
        public Bounds WorldBounds
        {
            get
            {
                var half = Size * 0.5f;
                var bounds = new Bounds(Center, Vector3.zero);
                for (var corner = 0; corner < 8; corner++)
                {
                    var offset = new Vector3(
                        (corner & 1) == 0 ? -half.x : half.x,
                        (corner & 2) == 0 ? -half.y : half.y,
                        (corner & 4) == 0 ? -half.z : half.z);
                    bounds.Encapsulate(Center + Rotation * offset);
                }

                return bounds;
            }
        }

        /// <summary>True for the two gate rows of PLAN 5.8, whose NavMesh ownership is GateLinkHost's.</summary>
        public static bool IsGateDef(string defId) =>
            !string.IsNullOrEmpty(defId) && defId.StartsWith("gate_", StringComparison.Ordinal);

        /// <summary>
        ///     Small destructible categories (PLAN 5.7): carve only, never a region rebake, and their collider
        ///     stays off the blocker layer so a rebake cannot bake them in.
        /// </summary>
        public static bool IsCarveOnlyCategory(BuildCategory category) =>
            category is BuildCategory.Barricade or BuildCategory.Trap or BuildCategory.Fortify;

        /// <summary>
        ///     Walkable rows (B3 `farm_plot`): no carve and no rebake at all, because the piece never blocks the
        ///     NavMesh. Distinct from <see cref="IsCarveOnlyCategory"/>, which still creates an obstacle.
        /// </summary>
        public static bool IsPassableCategory(BuildCategory category) => category == BuildCategory.Farm;

        /// <summary>Catalogue id -> passable row, without a caller-side catalogue lookup.</summary>
        public static bool IsPassableDef(string defId) =>
            !string.IsNullOrEmpty(defId) &&
            BuildCatalog.TryGet(defId, out var def) &&
            def != null &&
            IsPassableCategory(def.Category);

        /// <summary>Catalogue id -> footprint at the pose; false when the def is unknown.</summary>
        public static bool TryFromDef(
            string defId,
            Vector3 groundPosition,
            float yawDegrees,
            out StructureFootprint footprint)
        {
            footprint = default;
            return BuildCatalog.TryGet(defId, out var def)
                   && def != null
                   && TryFromDef(def, groundPosition, yawDegrees, out footprint);
        }

        /// <summary>Catalogue row -> footprint at the pose.</summary>
        public static bool TryFromDef(
            BuildPieceDef def,
            Vector3 groundPosition,
            float yawDegrees,
            out StructureFootprint footprint)
        {
            footprint = default;
            if (def == null) return false;

            var meters = def.FootprintMeters;
            var height = meters.Y > MinimumAxisMeters ? meters.Y : FallbackHeightMeters;
            var size = new Vector3(
                Mathf.Max(MinimumAxisMeters, meters.X),
                Mathf.Max(MinimumAxisMeters, height),
                Mathf.Max(MinimumAxisMeters, meters.Z));

            var rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            var center = groundPosition + Vector3.up * (size.y * 0.5f);
            footprint = new StructureFootprint(center, size, rotation);
            return true;
        }

        /// <summary>
        ///     Fallback for a piece whose def is missing from the catalogue: the enabled non-trigger colliders'
        ///     bounds, which by then have been synced because the piece has been spawned for a frame.
        /// </summary>
        public static bool TryFromColliders(GameObject root, out StructureFootprint footprint)
        {
            footprint = default;
            if (root == null) return false;

            var colliders = root.GetComponentsInChildren<Collider>(true);
            var found = false;
            var bounds = new Bounds(root.transform.position, Vector3.zero);
            for (var i = 0; i < colliders.Length; i++)
            {
                var collider = colliders[i];
                if (collider == null || !collider.enabled || collider.isTrigger) continue;
                if (!found)
                {
                    bounds = collider.bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(collider.bounds);
                }
            }

            if (!found) return false;

            var size = new Vector3(
                Mathf.Max(MinimumAxisMeters, bounds.size.x),
                Mathf.Max(MinimumAxisMeters, bounds.size.y),
                Mathf.Max(MinimumAxisMeters, bounds.size.z));
            footprint = new StructureFootprint(bounds.center, size, Quaternion.identity);
            return true;
        }
    }
}
