// Scope: one-time reads of a vehicle prefab (LOD0 bounds and model name) shared by the index and DrivableVehicle.
using System;
using UnityEngine;
using Zombera.Driving;

namespace Zombera.World.Vehicles
{
    /// <summary>
    ///     Reads a car's LOD0 renderers in the car's local space and classifies its model by name. Called once per
    ///     car at seat time or index rebuild, never per frame, so the renderer array it allocates is deliberate.
    /// </summary>
    internal static class VehicleBounds
    {
        private const string Lod0Name = "LOD0";
        private const float FallbackWidth = 1.9f;
        private const float FallbackHeight = 1.4f;
        private const float FallbackLength = 4.4f;

        /// <summary>The LOD0 child when it exists, otherwise the car root itself.</summary>
        public static Transform FindLod0(Transform car)
        {
            if (car == null) return null;
            var lod0 = car.Find(Lod0Name);
            return lod0 != null ? lod0 : car;
        }

        /// <summary>
        ///     The prefab/model name used for tuning, bike and police classification. The LOD0 child's mesh name
        ///     carries the model for the generated prefabs; a baked prefab keeps it on the root.
        /// </summary>
        public static string ResolveModelName(Transform car)
        {
            if (car == null) return string.Empty;

            var lod0 = FindLod0(car);
            if (lod0 != null)
            {
                var filter = lod0.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null && !IsPlaceholder(filter.sharedMesh.name))
                    return filter.sharedMesh.name;

                if (lod0 != car && !IsPlaceholder(lod0.name)) return lod0.name;
            }

            return car.name;
        }

        /// <summary>Car-local AABB size from every LOD0 mesh renderer, as a footprint with the seat offset.</summary>
        public static VehicleFootprint ComputeFootprint(Transform car)
        {
            if (car == null) return VehicleFootprint.FromBounds(FallbackWidth, FallbackHeight, FallbackLength);

            var lod0 = FindLod0(car);
            if (lod0 == null) return VehicleFootprint.FromBounds(FallbackWidth, FallbackHeight, FallbackLength);

            var renderers = lod0.GetComponentsInChildren<MeshRenderer>(true);
            var initialized = false;
            var min = Vector3.zero;
            var max = Vector3.zero;
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null) continue;

                var toCar = car.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                EncapsulateLocalBounds(in toCar, renderer.localBounds, ref min, ref max, ref initialized);
            }

            if (!initialized) return VehicleFootprint.FromBounds(FallbackWidth, FallbackHeight, FallbackLength);

            var size = max - min;
            return VehicleFootprint.FromBounds(size.x, size.y, size.z);
        }

        private static void EncapsulateLocalBounds(
            in Matrix4x4 toCar,
            in Bounds localBounds,
            ref Vector3 min,
            ref Vector3 max,
            ref bool initialized)
        {
            var center = localBounds.center;
            var extents = localBounds.extents;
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

        private static bool IsPlaceholder(string name)
        {
            return string.IsNullOrEmpty(name) || name.StartsWith(Lod0Name, StringComparison.Ordinal);
        }
    }
}
