using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Plan footprint of one parked-car prefab: the horizontal extents of its LOD0 bounds,
    ///     measured once per prefab and cached. <see cref="LengthMeters" /> is the longer horizontal
    ///     side (the car's body length), <see cref="WidthMeters" /> the shorter; the fit turns the
    ///     length along the driveway pitch so the rear bumper can sit at the house end.
    /// </summary>
    /// <remarks>
    ///     The longer horizontal side is the length whichever local axis it lies on. The audited car
    ///     prefabs currently put their long axis on X (<c>prefabs.md</c> FAIL) while every consumer
    ///     yaws local +Z outward; <c>VehicleLodPrefabTool.NormalizeVehicleFrame</c> now yaws the
    ///     generated prefabs onto +Z (commit <c>98354cba1</c>). That is an exact multiple of 90°, so
    ///     the plan extents are unchanged and the fit only needs the physical length along the pitch.
    /// </remarks>
    public readonly struct ParkedCarFootprint
    {
        public readonly float LengthMeters;
        public readonly float WidthMeters;
        /// <summary>False only for a null catalog entry; keeps the live drawn-prefab null check in the seam.</summary>
        public readonly bool Present;

        public ParkedCarFootprint(float lengthMeters, float widthMeters)
            : this(lengthMeters, widthMeters, true)
        {
        }

        internal ParkedCarFootprint(float lengthMeters, float widthMeters, bool present)
        {
            LengthMeters = lengthMeters;
            WidthMeters = widthMeters;
            Present = present;
        }

        internal bool IsValid => LengthMeters > 0.01f && WidthMeters > 0.01f;
    }

    /// <summary>
    ///     P14 car fit: place the car the prefab actually is inside the driveway the car already
    ///     resolves through <c>TryResolveDriveway</c>. P12's pose is kept unchanged when the measured
    ///     footprint already lies inside the rect; otherwise the car is pushed to the house end and
    ///     its lateral jitter clamped to the free width.
    /// </summary>
    /// <remarks>
    ///     Prefab fall-through (brief 22, shipped rule B chosen by the user): the drawn prefab keeps
    ///     its pose whenever it fits. When it does not, a DRAWN CAR is replaced by the longest
    ///     non-motorbike car that fits — never by catalog order, which used to reach the Harley
    ///     before wrapping to a shorter car. When no car fits, the lot is left EMPTY; the shipped
    ///     placer has no fall-through to a motorbike. A drawn motorbike that fits stays a motorbike
    ///     and one that does not fit still skips. Neither the car nor the driveway is resized, and
    ///     no RNG draw is added. Split out of the main partial so that file stays under the repo's
    ///     500-line limit.
    /// </remarks>
    public static partial class CityParkedCarPlacer
    {
        /// <summary>Float slack when a side lands exactly on a rect edge; the proof allows 0.05 m.</summary>
        private const float FitEpsilonMeters = 0.001f;

        /// <summary>P12's assumed car (4.5 x 2.4 m), used only when a prefab exposes no renderer bounds.</summary>
        private static readonly ParkedCarFootprint DefaultCarFootprint =
            new(HalfCarLength * 2f, CarLateralClearanceMeters);

        /// <summary>
        ///     The single place that classifies a catalog prefab as a motorbike: its prefab name.
        ///     The catalog carries no vehicle-class field, and catalog POSITION is exactly what caused
        ///     the fall-through bug, so re-ordering or growing the catalog cannot change the meaning.
        /// </summary>
        private static readonly string[] MotorbikeNameTokens = { "harley", "motorbike", "motorcycle" };

        private static readonly Dictionary<GameObject, ParkedCarFootprint> FootprintCache = new();

        /// <summary>
        ///     The prefab's measured footprint, cached. LOD0 renderer bounds are unioned in the prefab
        ///     root's local space: the placer replaces the root's rotation with the placement yaw, so
        ///     the contents under the root are the footprint that matters.
        /// </summary>
        internal static ParkedCarFootprint ResolveFootprint(GameObject prefab)
        {
            if (prefab == null)
                return DefaultCarFootprint;
            if (FootprintCache.TryGetValue(prefab, out var cached))
                return cached;

            var measured = MeasureFootprint(prefab);
            FootprintCache[prefab] = measured;
            return measured;
        }

        /// <summary>One footprint per catalog entry, in catalog order (measurement itself is cached).</summary>
        internal static ParkedCarFootprint[] ResolveFootprints(GameObject[] prefabs)
        {
            var footprints = new ParkedCarFootprint[prefabs.Length];
            for (var i = 0; i < prefabs.Length; i++)
                footprints[i] = prefabs[i] == null
                    ? new ParkedCarFootprint(DefaultCarFootprint.LengthMeters, DefaultCarFootprint.WidthMeters, false)
                    : ResolveFootprint(prefabs[i]);
            return footprints;
        }

        /// <summary>One motorbike flag per catalog entry, in catalog order.</summary>
        internal static bool[] ResolveMotorbikeFlags(GameObject[] prefabs)
        {
            var flags = new bool[prefabs.Length];
            for (var i = 0; i < prefabs.Length; i++)
                flags[i] = IsMotorbike(prefabs[i]);
            return flags;
        }

        internal static bool IsMotorbike(GameObject prefab) =>
            prefab != null && IsMotorbikeName(prefab.name);

        /// <summary>The name rule behind <see cref="IsMotorbike" />; the only bike test in the placer.</summary>
        internal static bool IsMotorbikeName(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
                return false;
            foreach (var token in MotorbikeNameTokens)
                if (prefabName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        private static ParkedCarFootprint MeasureFootprint(GameObject prefab)
        {
            var renderers = Lod0Renderers(prefab);
            if (renderers.Length == 0)
                renderers = prefab.GetComponentsInChildren<Renderer>(true);
            if (!TryMeasureLocalBounds(prefab.transform, renderers, out var bounds))
                return DefaultCarFootprint;

            // The root's authored scale is applied by Instantiate, so the world footprint keeps it;
            // only the authored rotation/position are replaced by the placement pose.
            var scale = prefab.transform.lossyScale;
            var length = Mathf.Max(Mathf.Abs(bounds.size.x * scale.x), Mathf.Abs(bounds.size.z * scale.z));
            var width = Mathf.Min(Mathf.Abs(bounds.size.x * scale.x), Mathf.Abs(bounds.size.z * scale.z));
            return new ParkedCarFootprint(length, width);
        }

        private static Renderer[] Lod0Renderers(GameObject prefab)
        {
            var group = prefab.GetComponent<LODGroup>();
            if (group == null)
                return System.Array.Empty<Renderer>();
            var lods = group.GetLODs();
            if (lods == null || lods.Length == 0 || lods[0].renderers == null)
                return System.Array.Empty<Renderer>();
            return lods[0].renderers;
        }

        private static bool TryMeasureLocalBounds(Transform root, Renderer[] renderers, out Bounds bounds)
        {
            bounds = default;
            var hasAny = false;
            var min = Vector3.zero;
            var max = Vector3.zero;
            foreach (var renderer in renderers)
            {
                if (renderer == null)
                    continue;
                var world = renderer.bounds;
                for (var corner = 0; corner < 8; corner++)
                {
                    var point = new Vector3(
                        (corner & 1) == 0 ? world.min.x : world.max.x,
                        (corner & 2) == 0 ? world.min.y : world.max.y,
                        (corner & 4) == 0 ? world.min.z : world.max.z);
                    var local = root.InverseTransformPoint(point);
                    if (!hasAny)
                    {
                        min = local;
                        max = local;
                        hasAny = true;
                        continue;
                    }

                    min = Vector3.Min(min, local);
                    max = Vector3.Max(max, local);
                }
            }

            if (!hasAny)
                return false;
            bounds.SetMinMax(min, max);
            return true;
        }

        /// <summary>
        ///     Fits one footprint into the driveway rect. P12's pose is returned untouched when the
        ///     footprint already lies inside; otherwise the rear bumper goes to the house end (the car
        ///     keeps its outward yaw) and the lateral offset is clamped to the free width. Returns false
        ///     when the rect is too narrow or too shallow for this footprint.
        /// </summary>
        internal static bool TryFitInDriveway(
            Rect driveRect, BlockFace drivewayFace, ParkedCarFootprint footprint,
            float yaw, Vector2 drawnPoint, float lateralOffset,
            out Vector2 pointXZ, out bool moved)
        {
            pointXZ = drawnPoint;
            moved = false;
            if (!footprint.IsValid)
                return false;

            var isHorizontal = IsHorizontalFace(drivewayFace);
            var half = CarFootprintExtents(footprint, yaw);
            var depthHalf = isHorizontal ? half.y : half.x;
            var lateralHalf = isHorizontal ? half.x : half.y;
            var lateralMin = isHorizontal ? driveRect.xMin : driveRect.yMin;
            var lateralMax = isHorizontal ? driveRect.xMax : driveRect.yMax;
            if (lateralMax - lateralMin + FitEpsilonMeters < lateralHalf * 2f)
                return false;

            var streetEdge = StreetEdgeCoord(driveRect, drivewayFace);
            var houseEdge = HouseEdgeCoord(driveRect, drivewayFace);
            if (Mathf.Abs(houseEdge - streetEdge) + FitEpsilonMeters < depthHalf * 2f)
                return false;

            if (Inside(driveRect, drawnPoint, half))
                return true;

            var depthSign = houseEdge >= streetEdge ? 1f : -1f;
            var deepCoord = houseEdge - depthSign * depthHalf;
            var lateralCenter = Mathf.Clamp((lateralMin + lateralMax) * 0.5f + lateralOffset,
                lateralMin + lateralHalf, lateralMax - lateralHalf);
            pointXZ = isHorizontal
                ? new Vector2(lateralCenter, deepCoord)
                : new Vector2(deepCoord, lateralCenter);
            moved = true;
            return true;
        }

        /// <summary>
        ///     Deterministic prefab choice, no extra RNG draws. The drawn prefab keeps its pose when
        ///     it fits; a drawn motorbike is never replaced by a car. Otherwise the longest car that
        ///     fits wins. When no car fits, the lot keeps an empty driveway (rule B). Returns false
        ///     when the lot is skipped.
        /// </summary>
        internal static bool TryResolveFittedPose(
            Rect driveRect, BlockFace drivewayFace, float yaw, Vector2 drawnPoint,
            float lateralOffset, IReadOnlyList<ParkedCarFootprint> footprints,
            IReadOnlyList<bool> motorbikes, int drawnIndex,
            out int chosenIndex, out Vector2 pointXZ)
        {
            chosenIndex = -1;
            pointXZ = drawnPoint;
            var count = footprints?.Count ?? 0;
            if (count == 0)
                return false;

            var drawn = WrapIndex(drawnIndex, count);
            if (IsMotorbikeAt(motorbikes, drawn))
                return TryChoose(driveRect, drivewayFace, yaw, drawnPoint, lateralOffset,
                    footprints, drawn, out chosenIndex, out pointXZ);

            if (TryChoose(driveRect, drivewayFace, yaw, drawnPoint, lateralOffset,
                    footprints, drawn, out chosenIndex, out pointXZ))
                return true;

            return TryLongestCarFit(driveRect, drivewayFace, yaw, drawnPoint, lateralOffset,
                footprints, motorbikes, out chosenIndex, out pointXZ);
        }

        /// <summary>Fits catalog entry <paramref name="index" />; reports it as chosen only when it fits.</summary>
        private static bool TryChoose(
            Rect driveRect, BlockFace drivewayFace, float yaw, Vector2 drawnPoint,
            float lateralOffset, IReadOnlyList<ParkedCarFootprint> footprints, int index,
            out int chosenIndex, out Vector2 pointXZ)
        {
            chosenIndex = -1;
            if (!TryFitInDriveway(driveRect, drivewayFace, footprints[index], yaw, drawnPoint,
                    lateralOffset, out pointXZ, out _))
                return false;
            chosenIndex = index;
            return true;
        }

        /// <summary>
        ///     The longest non-motorbike car that fits; ties keep the lower catalog index, so the
        ///     result does not depend on iteration order or RNG.
        /// </summary>
        private static bool TryLongestCarFit(
            Rect driveRect, BlockFace drivewayFace, float yaw, Vector2 drawnPoint,
            float lateralOffset, IReadOnlyList<ParkedCarFootprint> footprints,
            IReadOnlyList<bool> motorbikes, out int chosenIndex, out Vector2 pointXZ)
        {
            chosenIndex = -1;
            pointXZ = drawnPoint;
            var bestLength = 0f;
            for (var i = 0; i < footprints.Count; i++)
            {
                if (IsMotorbikeAt(motorbikes, i) || footprints[i].LengthMeters <= bestLength)
                    continue;
                if (!TryChoose(driveRect, drivewayFace, yaw, drawnPoint, lateralOffset,
                        footprints, i, out var index, out var point))
                    continue;
                chosenIndex = index;
                pointXZ = point;
                bestLength = footprints[i].LengthMeters;
            }

            return chosenIndex >= 0;
        }

        private static int WrapIndex(int index, int count) => ((index % count) + count) % count;

        private static bool IsMotorbikeAt(IReadOnlyList<bool> motorbikes, int index) =>
            motorbikes != null && index >= 0 && index < motorbikes.Count && motorbikes[index];

        private static bool Inside(Rect rect, Vector2 point, Vector2 half) =>
            point.x - half.x >= rect.xMin - FitEpsilonMeters &&
            point.x + half.x <= rect.xMax + FitEpsilonMeters &&
            point.y - half.y >= rect.yMin - FitEpsilonMeters &&
            point.y + half.y <= rect.yMax + FitEpsilonMeters;

        private static float StreetEdgeCoord(Rect rect, BlockFace face) => face switch
        {
            BlockFace.South => rect.yMin,
            BlockFace.North => rect.yMax,
            BlockFace.West => rect.xMin,
            _ => rect.xMax
        };

        private static float HouseEdgeCoord(Rect rect, BlockFace face) => face switch
        {
            BlockFace.South => rect.yMax,
            BlockFace.North => rect.yMin,
            BlockFace.West => rect.xMax,
            _ => rect.xMin
        };
    }
}
