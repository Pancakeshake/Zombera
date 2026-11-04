// CityParkedCarPlacer.Colliders.cs
// Scope: the one NavMesh-blocker box a parked car carries, added by the placer at instantiation.
//
// WHY HERE AND NOT ON THE PREFAB. The five generated vehicle prefabs are shared with the ambient traffic
// pool (TrafficSystem.Spawning -> CityStreetscapeConfig.parkedCarPrefabs) and with carjacking
// (VehicleDrivingService.Traffic). A collider on the prefab would put a collider on every MOVING traffic
// car and on every car the player takes, which is a different feature with a different cost. The placer
// knows which instance is a parked prop, so the box is added there and the traffic pool stays collider-free.
//
// WHY A BOX AND NOT THE LOD0 MESH. One box per car, no MeshCollider: 7,000 convex meshes would cost far more
// to bake and to query than a body box, and a MeshCollider cannot be non-convex on a moving object anyway.
//
// WHY THE BOUNDS COME FROM LOD0. VehicleBounds.ComputeFootprint measures a car for the parked index and the
// exit planner from the LOD0 MeshRenderers' localBounds; this reads the same renderers the same way (it
// cannot call VehicleBounds - that type is internal to Zombera.World, and this placer is in
// Zombera.World.City), so the physics box, the index rectangle and the exit points describe one body.
//
// LAYER 7, ON A CHILD. Units move by NavMeshAgent, so a Default-layer physics box cannot stop them; the
// per-tile bake collects layer-7 colliders as Not Walkable sources instead. Fences and every other static
// blocker use that same membership (StreamingNavMeshBlockerSources.NavMeshBlockerLayer = 7). The box must
// live on a CHILD object, never the car root: renderer culling and LOD lights read the layer of the object
// that owns them, and several runtime systems read a car root's layer as a cheap classification, so moving
// the root to 7 would make a whole car a NavMesh blocker for reasons that have nothing to do with its box.
// The child carries the collider and the layer; the root, its renderers and the prefab instance are untouched.
//
// THE CONSTANT IS LOCAL ON PURPOSE. This file compiles into Zombera.World.City, whose assembly definition
// does not reference Zombera.World (the dependency runs the other way), so
// StreamingNavMeshTileService.NavMeshBlockerLayer is not visible here. The fences are on 7 because their kit
// prefabs are authored on it (FenceKitImporter), not because the placer reads the service constant.

using UnityEngine;

namespace Zombera.World.Roads
{
    public static partial class CityParkedCarPlacer
    {
        private const string ColliderLod0Name = "LOD0";

        /// <summary>Name of the child that owns the parked car's NavMesh box.</summary>
        private const string BlockerObjectName = "ParkedCarBlocker";

        /// <summary>
        ///     Mirrors <c>StreamingNavMeshTileService.NavMeshBlockerLayer</c>; the City assembly cannot see that
        ///     constant (Zombera.World references Zombera.World.City, not the reverse). Keep the two in step.
        /// </summary>
        internal const int ParkedCarBlockerLayer = 7;

        /// <summary>Smallest extent a body box may have; below this the measurement is treated as failed.</summary>
        private const float MinimumBoxExtentMeters = 0.05f;

        /// <summary>
        ///     Adds the single <see cref="BoxCollider" /> a parked car carries, sized from its LOD0 renderers.
        ///     Idempotent: a second call on the same instance does nothing. Bikes get one too - a parked
        ///     Harley is a solid prop even though the driving index refuses to make it takeable.
        /// </summary>
        internal static void AddParkedCarCollider(GameObject instance)
        {
            if (instance == null) return;
            if (instance.transform.Find(BlockerObjectName) != null) return;

            if (!TryMeasureLocalBounds(instance.transform, out var localMin, out var localMax)) return;
            if (!TryCarBoxFromLocalBounds(localMin, localMax, out var center, out var size)) return;

            // Child at the root's origin: the measured centre/size are already car-local, so the collider
            // maps 1:1 onto the body without touching the root's transform or layer.
            var blocker = new GameObject(BlockerObjectName);
            blocker.transform.SetParent(instance.transform, false);
            blocker.layer = ParkedCarBlockerLayer;

            var box = blocker.AddComponent<BoxCollider>();
            box.center = center;
            box.size = size;
            box.isTrigger = false;
        }

        /// <summary>
        ///     The pure half of the rule: a car-local AABB becomes the box's centre and size unchanged, so the
        ///     box never floats above or sinks below the body. Returns false for a degenerate measurement
        ///     rather than adding a zero-size collider that Physics would still index.
        /// </summary>
        internal static bool TryCarBoxFromLocalBounds(
            Vector3 localMin, Vector3 localMax, out Vector3 center, out Vector3 size)
        {
            size = localMax - localMin;
            center = default;

            if (size.x < MinimumBoxExtentMeters || size.y < MinimumBoxExtentMeters ||
                size.z < MinimumBoxExtentMeters)
                return false;

            center = new Vector3(
                (localMin.x + localMax.x) * 0.5f,
                (localMin.y + localMax.y) * 0.5f,
                (localMin.z + localMax.z) * 0.5f);
            return true;
        }

        /// <summary>
        ///     Car-local AABB of the LOD0 renderers. Mirrors <c>VehicleBounds.ComputeFootprint</c>: the LOD0 child
        ///     when present (otherwise the root), every <see cref="MeshRenderer" /> including inactive ones, and
        ///     each renderer's <c>localBounds</c> corners transformed into car space.
        /// </summary>
        private static bool TryMeasureLocalBounds(Transform car, out Vector3 localMin, out Vector3 localMax)
        {
            localMin = Vector3.zero;
            localMax = Vector3.zero;
            if (car == null) return false;

            var lod0 = car.Find(ColliderLod0Name);
            if (lod0 == null) lod0 = car;

            var renderers = lod0.GetComponentsInChildren<MeshRenderer>(true);
            var initialized = false;
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null) continue;

                var toCar = car.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                EncapsulateLocalBounds(in toCar, renderer.localBounds,
                    ref localMin, ref localMax, ref initialized);
            }

            return initialized;
        }

        /// <summary>Encapsulates one renderer's local bounds, transformed into car space, into min/max.</summary>
        private static void EncapsulateLocalBounds(
            in Matrix4x4 toCar,
            Bounds bounds,
            ref Vector3 min,
            ref Vector3 max,
            ref bool initialized)
        {
            var center = bounds.center;
            var extents = bounds.extents;
            for (var corner = 0; corner < 8; corner++)
            {
                var x = center.x + ((corner & 1) == 0 ? -extents.x : extents.x);
                var y = center.y + ((corner & 2) == 0 ? -extents.y : extents.y);
                var z = center.z + ((corner & 4) == 0 ? -extents.z : extents.z);
                var point = toCar.MultiplyPoint3x4(new Vector3(x, y, z));

                if (!initialized)
                {
                    min = point;
                    max = point;
                    initialized = true;
                    continue;
                }

                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
        }
    }
}
