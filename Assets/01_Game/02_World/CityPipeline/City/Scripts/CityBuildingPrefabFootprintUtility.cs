using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Zombera.World.City
{
    public static class CityBuildingPrefabFootprintUtility
    {
        public const float ModularGridCellMeters = 3f;

        /// <summary>
        ///     Per-prefab measurement cache. Building placement re-measures the same
        ///     catalog prefabs thousands of times per region build; hierarchy walks
        ///     (and worst case, throwaway temporary instances) dominated the runtime.
        /// </summary>
        private static readonly Dictionary<GameObject, BuildingFootprintInfo> FootprintCache = new();

        public static void ClearFootprintCache() => FootprintCache.Clear();

        public static bool TryEstimateFootprint(GameObject prefab, out float width, out float depth)
        {
            if (TryMeasureFootprint(prefab, out var info))
            {
                width = info.WidthMeters;
                depth = info.DepthMeters;
                return true;
            }

            width = 0f;
            depth = 0f;
            return false;
        }

        public static bool TryMeasureFootprint(GameObject prefab, out BuildingFootprintInfo info)
        {
            info = BuildingFootprintInfo.Invalid;
            if (prefab == null)
                return false;

            // Pinned houses answer here, before the cache and before any hierarchy walk. A name
            // with no pin (non-modular kits, new prefabs) falls through and measures exactly as
            // it always did, so no caller needs to know the table exists.
            if (HousePlacementPins.TryApplyFootprint(prefab, out info))
                return true;

            if (FootprintCache.TryGetValue(prefab, out info))
                return info.IsValid;


            // Prefer hierarchy-based measurement — reads renderer localBounds from the
            // prefab asset directly without instantiating. Falls back to temporary instance
            // only for prefabs whose bounds can't be resolved from the hierarchy.
            var measured = TryMeasureFromHierarchy(prefab, out info);
#if UNITY_EDITOR
            if (!measured)
                measured = TryMeasureFromTemporaryInstance(prefab, out info);
#endif
            if (measured)
                FootprintCache[prefab] = info;

            return measured;
        }

        /// <summary>
        ///     The hierarchy measure the pins were captured with: renderer localBounds X/Z extents only.
        ///     Exposed for parity so its live side can use the same rect the pin table stores; the cache
        ///     and the placement path are untouched.
        /// </summary>
        internal static bool TryMeasureHierarchyFootprint(GameObject prefab, out BuildingFootprintInfo info) =>
            TryMeasureFromHierarchy(prefab, out info);

        public static Vector3 ResolveRootPosition(Vector3 footprintCenter, Quaternion rotation, Vector2 centerOffsetXZ)
        {
            var localOffset = new Vector3(centerOffsetXZ.x, 0f, centerOffsetXZ.y);
            return footprintCenter - rotation * localOffset;
        }

        /// <summary>Largest X/Z scale ratio a fill-exact building may be given.</summary>
        public const float MaxScaleAnisotropy = 1.15f;

        /// <summary>
        ///     Scales an instance on XZ so its world AABB fills <paramref name="lotRect"/>,
        ///     then snaps the bounds centre to the lot centre. X and Z are scaled
        ///     independently, so the resulting anisotropy is capped at
        ///     <see cref="MaxScaleAnisotropy"/> by reducing the larger factor — the
        ///     building is never stretched past that ratio and leaves a small centred
        ///     gap on the capped axis instead of being squashed. Used by commercial
        ///     store-lot placement so catalog pieces fill the lot (wall-to-wall with
        ///     neighbours) without visible distortion.
        /// </summary>
        public static bool TryScaleInstanceToLotRect(GameObject instance, Rect lotRect, out Rect placedBounds) =>
            TryScaleInstanceToLotRect(instance, null, lotRect, out placedBounds);

        /// <summary>
        ///     Pin-aware overload: <paramref name="sourcePrefabForPin" /> names the catalog source, while
        ///     the instance name still chooses source vs proxy. Unpinned pieces fall through to live
        ///     renderer measurement inside <see cref="TryMeasurePlacedBoundsXZ" />.
        /// </summary>
        public static bool TryScaleInstanceToLotRect(
            GameObject instance, GameObject sourcePrefabForPin, Rect lotRect, out Rect placedBounds)
        {
            placedBounds = default;
            if (instance == null || lotRect.width < 0.5f || lotRect.height < 0.5f)
                return false;

#if UNITY_EDITOR
            if (!TryMeasurePlacedBoundsXZ(instance, sourcePrefabForPin, out var bounds) ||
                bounds.width < 0.05f || bounds.height < 0.05f)
                return false;

            var sx = lotRect.width / bounds.width;
            var sz = lotRect.height / bounds.height;
            ClampAnisotropy(ref sx, ref sz);
            var yawQuarter = Mathf.RoundToInt(instance.transform.eulerAngles.y / 90f) % 4;
            if (yawQuarter < 0) yawQuarter += 4;

            var scale = instance.transform.localScale;
            // Cardinal yaw: even quarters keep local X→world X; odd quarters swap.
            if ((yawQuarter & 1) == 0)
            {
                scale.x *= sx;
                scale.z *= sz;
            }
            else
            {
                scale.x *= sz;
                scale.z *= sx;
            }

            instance.transform.localScale = scale;

            if (!TryMeasurePlacedBoundsXZ(instance, sourcePrefabForPin, out placedBounds))
                return false;

            var delta = new Vector3(
                lotRect.center.x - placedBounds.center.x,
                0f,
                lotRect.center.y - placedBounds.center.y);
            instance.transform.position += delta;
            return TryMeasurePlacedBoundsXZ(instance, sourcePrefabForPin, out placedBounds);
#else
            return false;
#endif
        }

        /// <summary>
        ///     Caps the fill-exact anisotropy at <see cref="MaxScaleAnisotropy"/> by
        ///     reducing the larger factor. Reducing (never raising) a factor keeps the
        ///     piece inside its slot and away from its neighbours; the caller's
        ///     re-centre then distributes the freed space evenly.
        /// </summary>
        private static void ClampAnisotropy(ref float scaleX, ref float scaleZ)
        {
            if (scaleX <= 0f || scaleZ <= 0f)
                return;

            if (scaleX > scaleZ)
                scaleX = Mathf.Min(scaleX, scaleZ * MaxScaleAnisotropy);
            else
                scaleZ = Mathf.Min(scaleZ, scaleX * MaxScaleAnisotropy);
        }

        public static void ClampToBlock(ref float width, ref float depth, Rect blockBounds, float maxFraction = 0.35f)
        {
            if (blockBounds.width <= 0.01f || blockBounds.height <= 0.01f)
                return;

            var maxWidth = Mathf.Max(ModularGridCellMeters, blockBounds.width * maxFraction);
            var maxDepth = Mathf.Max(ModularGridCellMeters, blockBounds.height * maxFraction);
            width = Mathf.Min(width, maxWidth);
            depth = Mathf.Min(depth, maxDepth);
        }

#if UNITY_EDITOR
        /// <summary>
        ///     The single placement-time bounds reader. A pinned house (source or proxy) answers from the
        ///     pin rectangle pushed through the instance's actual local-to-world XZ affine, so a roof
        ///     overhang added by regeneration cannot move the house. No pin measures live exactly as
        ///     before.
        /// </summary>
        public static bool TryMeasurePlacedBoundsXZ(
            GameObject instance, GameObject sourcePrefabForPin, out Rect boundsXZ)
        {
            boundsXZ = default;
            if (instance == null)
                return false;

            if (HousePlacementPins.TryGetPlacedFootprint(instance, sourcePrefabForPin, out var info))
            {
                var matrix = instance.transform.localToWorldMatrix;
                if (Zombera.Interiors.HousePlacementPinBoundsXZ.TryCompute(
                        info.WidthMeters,
                        info.DepthMeters,
                        info.CenterOffsetXZ.x,
                        info.CenterOffsetXZ.y,
                        matrix.m00,
                        matrix.m02,
                        matrix.m03,
                        matrix.m20,
                        matrix.m22,
                        matrix.m23,
                        out var minX,
                        out var minZ,
                        out var maxX,
                        out var maxZ))
                {
                    boundsXZ = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
                    return boundsXZ.width > 0.01f && boundsXZ.height > 0.01f;
                }
            }

            return TryMeasureWorldBoundsXZ(instance, out boundsXZ);
        }

        public static bool TryMeasureWorldBoundsXZ(GameObject instance, out Rect boundsXZ)
        {
            boundsXZ = default;
            if (instance == null)
                return false;

            var hasBounds = false;
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            var renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null)
                    continue;

                var worldBounds = renderer.bounds;
                min.x = Mathf.Min(min.x, worldBounds.min.x);
                min.y = Mathf.Min(min.y, worldBounds.min.z);
                max.x = Mathf.Max(max.x, worldBounds.max.x);
                max.y = Mathf.Max(max.y, worldBounds.max.z);
                hasBounds = true;
            }

            if (!hasBounds)
                return false;

            boundsXZ = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return boundsXZ.width > 0.01f && boundsXZ.height > 0.01f;
        }

        private static bool TryMeasureFromTemporaryInstance(GameObject prefab, out BuildingFootprintInfo info)
        {
            info = BuildingFootprintInfo.Invalid;
            GameObject instance = null;
            // A preview scene, not the active scene: capture and any other measurement must not dirty
            // World/Boot/World_Gen even for a prefab whose hierarchy cannot be measured in place.
            var preview = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                instance = PrefabUtility.InstantiatePrefab(prefab, preview) as GameObject;
                if (instance == null)
                    return false;

                instance.hideFlags = HideFlags.HideAndDontSave;
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                return TryMeasureWorldBoundsXZ(instance, out var boundsXZ) &&
                       TryCreateFromBounds(boundsXZ, out info);
            }
            finally
            {
                if (instance != null)
                    Object.DestroyImmediate(instance);
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview);
            }
        }
#endif

        private static bool TryMeasureFromHierarchy(GameObject prefab, out BuildingFootprintInfo info)
        {
            info = BuildingFootprintInfo.Invalid;
            var root = prefab.transform;
            var hasBounds = false;
            var min = new Vector3(float.PositiveInfinity, 0f, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, 0f, float.NegativeInfinity);

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null)
                    continue;

                var localBounds = renderer.localBounds;
                var matrix = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                var center = matrix.MultiplyPoint3x4(localBounds.center);
                var extents = localBounds.extents;
                var axisX = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
                var axisZ = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
                var corner = new Vector3(
                    center.x + Mathf.Abs(axisX.x) + Mathf.Abs(axisZ.x),
                    0f,
                    center.z + Mathf.Abs(axisX.z) + Mathf.Abs(axisZ.z));
                var opposite = new Vector3(
                    center.x - Mathf.Abs(axisX.x) - Mathf.Abs(axisZ.x),
                    0f,
                    center.z - Mathf.Abs(axisX.z) - Mathf.Abs(axisZ.z));
                min = Vector3.Min(min, opposite);
                max = Vector3.Max(max, corner);
                hasBounds = true;
            }

            if (!hasBounds)
                return false;

            var boundsXZ = Rect.MinMaxRect(min.x, min.z, max.x, max.z);
            return TryCreateFromBounds(boundsXZ, out info);
        }

        private static bool TryCreateFromBounds(Rect boundsXZ, out BuildingFootprintInfo info)
        {
            info = BuildingFootprintInfo.Invalid;
            if (boundsXZ.width <= 0.01f || boundsXZ.height <= 0.01f)
                return false;

            info = new BuildingFootprintInfo
            {
                WidthMeters = boundsXZ.width,
                DepthMeters = boundsXZ.height,
                CenterOffsetXZ = boundsXZ.center,
                IsValid = true
            };
            return true;
        }
    }
}
