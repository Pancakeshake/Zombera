using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Systems;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Session-scoped enterable tunnel floors + bore volumes for NavMesh and grounding.
    ///     Cleared on reset / SetTunnels(null) / placer Clear; re-filled from the scene's markers on the next
    ///     bake that needs them (see <see cref="EnsureSceneFloorsRegistered" />).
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

        // The scene fill's once-only stamp. Clear() bumps the version and resets the stamp so the next bake after
        // a world reset / rebuild re-reads the scene. Both start at NeverFilled so the very first bake fills.
        private static int _registryVersion;
        private static int _filledRegistryVersion = TunnelFloorFillRules.NeverFilled;
        private static int _filledSceneHandle = TunnelFloorFillRules.NeverFilled;
        private static bool _fillLogged;

        public static int FloorCount => Floors.Count;

        public static void Clear()
        {
            Floors.Clear();
            Bores.Clear();

            // A rebuild replaces every TunnelNavFloor object, so the scene must be read again. Wrapping rather
            // than failing at the theoretical int.MaxValue: an equality mismatch is all the rule needs.
            unchecked
            {
                _registryVersion++;
            }

            _filledRegistryVersion = TunnelFloorFillRules.NeverFilled;
            _filledSceneHandle = TunnelFloorFillRules.NeverFilled;
            _fillLogged = false;
            SyncUndergroundGate();
        }

        /// <summary>
        ///     Fills <see cref="Floors" /> from the scene's <see cref="TunnelNavFloor" /> markers, once per
        ///     registry generation and scene.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         WHY THIS EXISTS. Placement is the only other writer, and it runs only inside a world build.
        ///         A player join, a fresh editor session and a runtime region rebake all start from an empty
        ///         registry, so the bake dropped every walkable tunnel floor. Measured: the 14 tiles that lost
        ///         17 sources between the 13:14 bake and a fresh gather are exactly the tiles the 7 saved floors
        ///         overlap (their padded world AABBs), with the per-tile counts matching one for one.
        ///     </para>
        ///     <para>
        ///         INACTIVE ROOTS ARE INCLUDED. The saved scene keeps each Tunnel_R* group switched off until
        ///         its content streams in, and the floors themselves are only alive for a bake that ignores
        ///         activation (as <see cref="CollectFloorsIntersecting" /> already does), so
        ///         <c>FindObjectsInactive.Include</c> is the only filter that matches what a world build
        ///         registered.
        ///     </para>
        ///     <para>
        ///         NOT A PER-BAKE SCAN. The first call stamps the registry version and scene; later bakes return
        ///         on the pure rule. Clear() resets the stamp, and a different active scene re-reads too.
        ///     </para>
        /// </remarks>
        /// <returns>How many colliders this call added; 0 when the fill was not needed or had nothing to add.</returns>
        public static int EnsureSceneFloorsRegistered()
        {
            var scene = SceneManager.GetActiveScene();
            if (!TunnelFloorFillRules.ShouldFill(
                    _filledRegistryVersion, _registryVersion, _filledSceneHandle, scene.handle.GetHashCode()))
            {
                return 0;
            }

            var liveFloors = RemoveDestroyedFloors();
            var added = 0;
            var markerCount = 0;

            // A world build in this session already registered these floors from the same objects; adding the
            // scan's copies would put every floor in the bake twice.
            if (TunnelFloorFillRules.NeedsSceneScan(liveFloors))
                added = RegisterSceneFloorColliders(out markerCount);

            _filledRegistryVersion = _registryVersion;
            if (_filledSceneHandle != scene.handle.GetHashCode())
                _fillLogged = false;
            _filledSceneHandle = scene.handle.GetHashCode(); // only compared for "scene changed"; 6.6 has no int handle

            if (_fillLogged)
                return added;

            _fillLogged = true;
            Debug.Log("[TunnelRuntimeRegistry] scene fill markers=" + markerCount +
                      " added=" + added +
                      " floors=" + Floors.Count +
                      " alreadyRegistered=" + liveFloors +
                      " scene='" + scene.name + "'");
            return added;
        }

        /// <summary>Drops floors destroyed since they were registered and returns how many are still alive.</summary>
        private static int RemoveDestroyedFloors()
        {
            var live = 0;
            for (var i = Floors.Count - 1; i >= 0; i--)
            {
                // Unity's overloaded == reports a destroyed collider as null; its list slot is then dead weight
                // the intersection pass would skip on every tile.
                if (Floors[i] == null)
                    Floors.RemoveAt(i);
                else
                    live++;
            }

            return live;
        }

        /// <summary>
        ///     Registers every MeshCollider under every scene marker. Returns the collider count added.
        /// </summary>
        /// <remarks>
        ///     This is the same enumeration the placer runs (<c>GetComponentsInChildren&lt;MeshCollider&gt;(true)</c>
        ///     on the Bore object that carries the marker), which is what makes a fresh path produce the same
        ///     bake sources as the build path: same collider objects, meshes, transforms and enabled flags.
        /// </remarks>
        private static int RegisterSceneFloorColliders(out int markerCount)
        {
            var markers = UnityEngine.Object.FindObjectsByType<TunnelNavFloor>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            markerCount = markers.Length;

            var added = 0;
            for (var m = 0; m < markers.Length; m++)
            {
                var marker = markers[m];
                if (marker == null)
                    continue;

                var colliders = marker.GetComponentsInChildren<MeshCollider>(true);
                for (var c = 0; c < colliders.Length; c++)
                {
                    if (colliders[c] == null)
                        continue;
                    Floors.Add(colliders[c]);
                    added++;
                }
            }

            return added;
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
        ///     roots off, and a floor is registered while it exists (at placement, or by the scene fill for a
        ///     session that did not build the world), so the registry still holds the collider while it is
        ///     inactive; its mesh and transform are the facts the intersection needs.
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
