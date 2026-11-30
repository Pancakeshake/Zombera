using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>One car the lot planner decided to place, as data. The caller resolves Y and instantiates.</summary>
    public readonly struct ParkedCarPlan
    {
        public readonly int PrefabIndex;
        public readonly float X;
        public readonly float Z;
        public readonly float Yaw;

        public ParkedCarPlan(int prefabIndex, float x, float z, float yaw)
        {
            PrefabIndex = prefabIndex;
            X = x;
            Z = z;
            Yaw = yaw;
        }
    }

    /// <summary>
    ///     The scene-free half of <see cref="TryPlaceCarOnLot" />: driveway resolve, the four RNG draws,
    ///     the fit and the placement-grid reservation. Same draw order and rejection points as the live
    ///     Instantiate path, which only adds height, naming, undo and the collider.
    /// </summary>
    public static partial class CityParkedCarPlacer
    {
        public static bool TryPlanLotCar(
            System.Random rng,
            Rect lotRect,
            BlockFace streetFace,
            Rect blockBounds,
            LotTerrainZoneLayout layout,
            Rect buildingFootprint,
            Vector2 door,
            bool hasDoor,
            IReadOnlyList<ParkedCarFootprint> footprints,
            IReadOnlyList<bool> motorbikes,
            StreetPlacementGrid placementGrid,
            out ParkedCarPlan plan)
        {
            return TryPlanLotCar(rng, lotRect, streetFace, blockBounds, layout,
                buildingFootprint, door, hasDoor, footprints, motorbikes, placementGrid,
                null, null, null, out plan);
        }

        public static bool TryPlanLotCar(
            System.Random rng,
            Rect lotRect,
            BlockFace streetFace,
            Rect blockBounds,
            LotTerrainZoneLayout layout,
            Rect buildingFootprint,
            Vector2 door,
            bool hasDoor,
            IReadOnlyList<ParkedCarFootprint> footprints,
            IReadOnlyList<bool> motorbikes,
            StreetPlacementGrid placementGrid,
            IReadOnlyList<ParkedBuildingObbGuard> buildingGuards,
            IReadOnlyList<ParkedRoadSegmentGuard> roadGuards,
            IReadOnlyList<Rect> excludedCorridors,
            out ParkedCarPlan plan)
        {
            plan = default;
            if (lotRect.width < 4f || lotRect.height < 4f || footprints == null || footprints.Count == 0)
                return false;

            var anchor = new LotDoorAnchor(buildingFootprint, door, hasDoor);
            if (!TryResolveDriveway(lotRect, streetFace, blockBounds, layout, anchor,
                    out var driveRect, out var drivewayFace))
                return false;

            // P14 keeps P12's draws: the drawn prefab gets P12's pose first (see TryResolveFittedPose).
            var firstPrefab = rng.Next(footprints.Count);
            if (!footprints[firstPrefab].Present)
                return false;

            var isHorizontal = IsHorizontalFace(drivewayFace);
            var lateralCenter = isHorizontal ? driveRect.center.x : driveRect.center.y;
            var lateralSpan = isHorizontal ? driveRect.width : driveRect.height;
            var lateralJitter = Mathf.Max(0f, (lateralSpan - CarLateralClearanceMeters) * 0.5f);
            var lateralOffset = (float)(rng.NextDouble() * 2.0 - 1.0) * lateralJitter;

            var deepFrac = 0.45f + (float)rng.NextDouble() * 0.15f;
            var deepCoord = isHorizontal
                ? Mathf.Lerp(driveRect.yMin, driveRect.yMax, deepFrac)
                : Mathf.Lerp(driveRect.xMin, driveRect.xMax, deepFrac);

            var drawnPoint = isHorizontal
                ? new Vector2(lateralCenter + lateralOffset, deepCoord)
                : new Vector2(deepCoord, lateralCenter + lateralOffset);

            var outward = OutwardForFace(drivewayFace);
            var yaw = Mathf.Atan2(outward.x, outward.z) * Mathf.Rad2Deg;
            yaw += (float)(rng.NextDouble() * 6.0 - 3.0);

            if (!TryResolveFittedPose(driveRect, drivewayFace, yaw, drawnPoint, lateralOffset,
                    footprints, motorbikes, firstPrefab, out var chosenIndex, out var pointXZ))
                return false;

            var chosen = footprints[chosenIndex];
            var isMoto = motorbikes != null && chosenIndex < motorbikes.Count && motorbikes[chosenIndex];
            var halfW = chosen.IsValid ? chosen.WidthMeters * 0.5f : (isMoto ? DefaultMotoHalfWidthMeters : DefaultCarHalfWidthMeters);
            var halfL = chosen.IsValid ? chosen.LengthMeters * 0.5f : (isMoto ? DefaultMotoHalfLengthMeters : DefaultCarHalfLengthMeters);
            if ((buildingGuards != null || roadGuards != null || excludedCorridors != null) &&
                !IsVehicleObbClear(pointXZ, yaw, halfW, halfL, buildingGuards, roadGuards, excludedCorridors))
                return false;

            if (placementGrid != null &&
                !TryReserveCarFootprint(placementGrid, pointXZ, yaw, chosen))
                return false;

            plan = new ParkedCarPlan(chosenIndex, pointXZ.x, pointXZ.y, yaw);
            return true;
        }
    }
}
