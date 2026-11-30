using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Parks cars in the stall bays of commercial car parks.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The bays come from <see cref="CityCommercialParkingStripes.AppendStallSlots"/>, which
    ///         is the same method that produces the stall-row geometry the bay PAINT is drawn from.
    ///         A car therefore sits between the dividers that bracket its bay by construction rather
    ///         than by a second, independent layout calculation that could drift from the paint.
    ///     </para>
    ///     <para>
    ///         Separate from the driveway path in <c>CityParkedCarPlacer.cs</c> because the two have
    ///         opposite rules: a driveway is mostly empty and one car per house, while a car park
    ///         reads as wrong when it is sparse and holds one car per bay. Keeping them apart keeps
    ///         <see cref="CityStreetscapeConfig.parkedCarLotChance"/> and
    ///         <see cref="CityStreetscapeConfig.parkedCarStallChance"/> independently tunable.
    ///     </para>
    /// </remarks>
    public static partial class CityParkedCarPlacer
    {
        /// <summary>
        ///     Parks cars in commercial car-park bays. Must run AFTER
        ///     <see cref="PlaceOnLotDriveways"/>, which owns the "ParkedCars" container and clears
        ///     it — anything parked before that call is destroyed.
        /// </summary>
        /// <returns>Number of cars placed.</returns>
        public static int PlaceInCommercialCarParks(
            Transform containerRoot,
            Transform areasRoot,
            CityStreetscapeConfig streetscape,
            Func<Vector2, float> resolveHeight,
            int layoutSeed,
            IReadOnlyList<RoadPolyline> roads = null)
        {
            if (containerRoot == null || areasRoot == null ||
                streetscape == null || resolveHeight == null)
                return 0;

            var prefabs = CityPlacerPrefabResolver.ParkedCars;
            if (!streetscape.spawnParkedCars || prefabs == null || prefabs.Length == 0)
                return 0;

            // Reuses the container the driveway pass created; never clears it.
            var container = GetOrCreateContainer(containerRoot);
            var rng = new System.Random(layoutSeed + 51771);
            var stalls = new List<ParkingStall>(64);
            var excludedCorridors = new List<Rect>(8);
            var roadGuards = BuildRoadSegmentGuards(roads);
            var footprints = ResolveFootprints(prefabs);
            var motorbikes = ResolveMotorbikeFlags(prefabs);
            var placed = 0;

            for (var a = 0; a < areasRoot.childCount; a++)
            {
                placed += PlaceForCommercialArea(areasRoot.GetChild(a), streetscape, prefabs,
                    footprints, motorbikes, roadGuards, resolveHeight, container, rng, stalls, excludedCorridors, a);
            }

            return placed;
        }

        private static int PlaceForCommercialArea(
            Transform area,
            CityStreetscapeConfig streetscape,
            GameObject[] prefabs,
            ParkedCarFootprint[] footprints,
            bool[] motorbikes,
            IReadOnlyList<ParkedRoadSegmentGuard> roadGuards,
            Func<Vector2, float> resolveHeight,
            Transform container,
            System.Random rng,
            List<ParkingStall> stalls,
            List<Rect> excludedCorridors,
            int areaIndex)
        {
            var marker = area.GetComponent<CityNamedAreaMarker>();
            if (marker == null || marker.DistrictType != CityDistrictType.Commercial)
                return 0;

            var lotsRoot = area.Find(CityPrefabResidentialLotBuilder.DistrictLotsContainerName)
                ?? area.Find("ResidentialLots");
            if (lotsRoot == null)
                return 0;

            stalls.Clear();
            excludedCorridors.Clear();
            CollectCommercialStalls(lotsRoot, marker, stalls, excludedCorridors);
            if (stalls.Count == 0)
                return 0;

            var anchors = CollectBuildingAnchors(
                area.Find(CityDistrictLotPlacement.PlacedBuildingsContainerName));
            var buildingGuards = BuildGuardsFromAnchors(anchors, true, roadGuards);

            var placed = 0;
            for (var s = 0; s < stalls.Count; s++)
            {
                if (!TryPickStallPrefab(rng, streetscape.parkedCarStallChance, prefabs.Length,
                        out var prefabIndex))
                    continue;

                var prefab = prefabs[prefabIndex];
                if (prefab == null)
                    continue;

                var stall = stalls[s];
                var yaw = StallYaw(rng, stall.NoseXZ);
                var fp = footprints[prefabIndex];
                var isMoto = motorbikes[prefabIndex];
                var halfW = fp.IsValid ? fp.WidthMeters * 0.5f : (isMoto ? DefaultMotoHalfWidthMeters : DefaultCarHalfWidthMeters);
                var halfL = fp.IsValid ? fp.LengthMeters * 0.5f : (isMoto ? DefaultMotoHalfLengthMeters : DefaultCarHalfLengthMeters);
                if (!IsVehicleObbClear(stall.CenterXZ, yaw, halfW, halfL, buildingGuards, roadGuards, excludedCorridors))
                    continue;

                var position = new Vector3(
                    stall.CenterXZ.x, resolveHeight(stall.CenterXZ), stall.CenterXZ.y);
                var instance = UnityEngine.Object.Instantiate(
                    prefab, position, Quaternion.Euler(0f, yaw, 0f), container);
                instance.name = $"ParkedCar_S{areaIndex}_{s}";
                CityGeneratedUndo.RegisterChild(instance, "Place Parked Car");
                AddParkedCarCollider(instance);
                placed++;
            }

            return placed;
        }

        /// <summary>
        ///     Mirrors the Lot Terrain dispatch exactly: a block layout owns its own parking zones,
        ///     otherwise each commercial lot re-plans its bays. Both branches feed the same stall-row
        ///     maths, so the two paths cannot disagree about where a bay is.
        /// </summary>
        private static void CollectCommercialStalls(
            Transform lotsRoot, CityNamedAreaMarker marker, List<ParkingStall> stalls, List<Rect> excludedCorridors)
        {
            // Block layouts (U / L / strip) keep their bays serialized on the layout itself, which
            // sits on the LOTS ROOT — not on the area. Same lookup the painter makes.
            var blockLayout = lotsRoot.GetComponent<CityCommercialBlockLayout>();
            if (blockLayout != null &&
                blockLayout.ParkingZones != null && blockLayout.ParkingZones.Count > 0)
            {
                CityCommercialParkingStripes.CollectReservedCrossingCorridors(
                    blockLayout.ParkingZones, blockLayout.ParkingCarFacing, excludedCorridors);
                for (var i = 0; i < blockLayout.ParkingZones.Count; i++)
                {
                    CityCommercialParkingStripes.AppendStallSlots(
                        blockLayout.ParkingZones[i], blockLayout.ParkingCarFacing, stalls, excludedCorridors);
                }

                return;
            }

            // Hub-shifted bounds, like the lots — edge-touch detection against unshifted bounds
            // misclassifies corner lots in region mode.
            var blockBounds = marker.GetHubShiftedBoundsXZ();
            var parkingRects = new List<Rect>(2);
            for (var l = 0; l < lotsRoot.childCount; l++)
            {
                var lot = lotsRoot.GetChild(l);
                var facing = lot.GetComponent<CityLotFacingMarker>();
                if (facing == null)
                    continue;

                var lotRect = ResolveLotRectForGeneration(lot);
                CollectLotStalls(lotRect, blockBounds, facing.streetFace, facing.commercialKind,
                    parkingRects, stalls);
                CityCommercialParkingStripes.CollectReservedCrossingCorridors(
                    parkingRects, facing.streetFace, excludedCorridors);
            }
        }

        /// <summary>
        ///     One commercial lot's stall bays: the 4 m guard, the lot's parking rects and their
        ///     stall rows. Shared by the live area pass and the offline replay.
        /// </summary>
        public static void CollectLotStalls(
            Rect lotRect,
            Rect blockBounds,
            BlockFace streetFace,
            CommercialLotKind kind,
            List<Rect> parkingRects,
            List<ParkingStall> stalls)
        {
            if (lotRect.width < 4f || lotRect.height < 4f)
                return;

            parkingRects.Clear();
            CityCommercialLotLayoutPlanner.CollectParkingRects(
                lotRect, blockBounds, streetFace, kind, parkingRects);

            for (var r = 0; r < parkingRects.Count; r++)
                CityCommercialParkingStripes.AppendStallSlots(parkingRects[r], streetFace, stalls);
        }

        /// <summary>Chance roll, then the prefab pick: the stall's first two live draws.</summary>
        public static bool TryPickStallPrefab(
            System.Random rng, float stallChance, int prefabCount, out int prefabIndex)
        {
            prefabIndex = -1;
            if (rng.NextDouble() >= stallChance)
                return false;

            prefabIndex = rng.Next(prefabCount);
            return true;
        }

        /// <summary>
        ///     Yaw so the prefab's +Z forward points along the nose direction — the same convention
        ///     the driveway path uses — plus a couple of degrees so a full row does not read as a
        ///     rank of clones.
        /// </summary>
        public static float StallYaw(System.Random rng, Vector2 nose)
        {
            var yaw = Mathf.Atan2(nose.x, nose.y) * Mathf.Rad2Deg;
            return yaw + (float)(rng.NextDouble() * 4.0 - 2.0);
        }
    }
}
