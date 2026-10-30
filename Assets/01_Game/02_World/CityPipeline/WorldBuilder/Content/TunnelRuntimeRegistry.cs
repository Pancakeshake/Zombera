using System.Collections.Generic;
using UnityEngine;
using Zombera.Systems;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Session-scoped enterable tunnel floors + bore volumes for NavMesh and grounding.
    ///     Cleared on reset / SetTunnels(null) / placer Clear.
    /// </summary>
    public static class TunnelRuntimeRegistry
    {
        private struct BoreVolume
        {
            public Vector2 EntryXZ;
            public Vector2 ExitXZ;
            public float MinY;
            public float MaxY;
            public float HalfWidth;
        }

        private static readonly List<MeshCollider> Floors = new(64);
        private static readonly List<BoreVolume> Bores = new(16);

        public static int FloorCount => Floors.Count;

        public static void Clear()
        {
            Floors.Clear();
            Bores.Clear();
            SyncUndergroundGate();
        }

        public static void RegisterBore(MountainTunnel tunnel, float clearHalfWidthMeters, float clearHeightMeters)
        {
            var bedMin = Mathf.Min(tunnel.EntryWorldY, tunnel.ExitWorldY) - 1f;
            var bedMax = Mathf.Max(tunnel.EntryWorldY, tunnel.ExitWorldY) + Mathf.Max(2f, clearHeightMeters);
            Bores.Add(new BoreVolume
            {
                EntryXZ = tunnel.EntryXZ,
                ExitXZ = tunnel.ExitXZ,
                MinY = bedMin,
                MaxY = bedMax,
                HalfWidth = Mathf.Max(1f, clearHalfWidthMeters)
            });
            SyncUndergroundGate();
        }

        public static void RegisterFloor(MeshCollider collider)
        {
            if (collider == null)
                return;
            Floors.Add(collider);
        }

        public static bool IsInsideEnterableBore(Vector3 worldPos)
        {
            if (Bores.Count == 0)
                return false;

            var xz = new Vector2(worldPos.x, worldPos.z);
            for (var i = 0; i < Bores.Count; i++)
            {
                var bore = Bores[i];
                if (worldPos.y < bore.MinY || worldPos.y > bore.MaxY)
                    continue;

                var closest = ClosestPointOnSegment(xz, bore.EntryXZ, bore.ExitXZ);
                if (Vector2.Distance(xz, closest) <= bore.HalfWidth)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Adds every registered floor whose REAL geometry overlaps <paramref name="worldBounds" />.
        /// </summary>
        /// <remarks>
        ///     INTERSECTION IS DECIDED FROM COMPUTED WORLD BOUNDS, NOT <c>col.bounds</c>. That property is empty
        ///     for a collider on an inactive GameObject or on a disabled collider - Unity returns a zero-size
        ///     bounds at the origin - so an inactive tunnel floor used to intersect no tile away from the origin
        ///     and a later bake silently cut the tunnel out of the NavMesh. Tile content streaming switches whole
        ///     roots off, and floors are registered once at placement, so the registry still holds the collider
        ///     while it is inactive; its mesh and transform are the facts the intersection needs.
        /// </remarks>
        public static void CollectFloorsIntersecting(Bounds worldBounds, List<MeshCollider> results)
        {
            if (results == null)
                return;

            // One buffer per call, reused across floors: the bake is single-threaded and this is called once
            // per tile, so a float[16] per collider would only make garbage.
            var matrix16 = new float[16];

            for (var i = 0; i < Floors.Count; i++)
            {
                var col = Floors[i];
                if (col == null)
                    continue;
                if (!TryGetFloorWorldBounds(col, matrix16, out var floorBounds))
                    continue;
                if (!floorBounds.Intersects(worldBounds))
                    continue;
                results.Add(col);
            }
        }

        /// <summary>
        ///     World AABB of one floor, from the MESH's local bounds through the collider's transform.
        /// </summary>
        /// <remarks>
        ///     Deliberately does not read <c>col.bounds</c> or <c>activeInHierarchy</c>: both are unavailable or
        ///     wrong for exactly the state this must see through. A null collider or mesh is skipped, as before.
        /// </remarks>
        private static bool TryGetFloorWorldBounds(MeshCollider collider, float[] matrix16, out Bounds worldBounds)
        {
            worldBounds = default;
            if (collider == null)
                return false;

            var mesh = collider.sharedMesh;
            if (mesh == null)
                return false;

            var local = mesh.bounds;
            var matrix = collider.transform.localToWorldMatrix;
            for (var i = 0; i < 16; i++)
                matrix16[i] = matrix[i];

            if (!TunnelFloorBoundsRules.TryComputeWorldAabb(
                    local.center.x, local.center.y, local.center.z,
                    local.size.x, local.size.y, local.size.z,
                    matrix16,
                    out var minX, out var minY, out var minZ,
                    out var maxX, out var maxY, out var maxZ))
            {
                return false;
            }

            worldBounds = new Bounds(
                new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f),
                new Vector3(maxX - minX, maxY - minY, maxZ - minZ));
            return true;
        }

        private static Vector2 ClosestPointOnSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lenSq = ab.sqrMagnitude;
            if (lenSq < 0.0001f)
                return a;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return a + ab * t;
        }

        private static void SyncUndergroundGate()
        {
            UndergroundTraversalGate.IsInsideUndergroundVolume =
                Bores.Count == 0 ? null : IsInsideEnterableBore;
        }
    }
}
