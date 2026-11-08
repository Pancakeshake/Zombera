using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public enum GasSitePartKind
    {
        Building,
        Apron,
        Canopy,
        FuelIsland,
        Pump,
        Lane,
        CurbCut,
        ZebraCrossing,
        PedRoute,
        ParkingBay,
        AccessibleBay,
        AccessibleHatch,
        FuelDeliveryZone,
        TankFillPoint,
        UndergroundTank,
        Refuse,
        AirWater,
        PriceSign,
        Landscape
    }

    public enum GasLaneDir
    {
        North,
        East,
        South,
        West
    }

    /// <summary>One laid-out site element in metres. x is east, y is north (the lot's z).</summary>
    public readonly struct GasSitePart
    {
        public GasSitePart(GasSitePartKind kind, string name, Rect rect, GasLaneDir dir = GasLaneDir.North)
        {
            Kind = kind;
            Name = name;
            Rect = rect;
            Dir = dir;
        }

        public GasSitePartKind Kind { get; }
        public string Name { get; }
        public Rect Rect { get; }
        public GasLaneDir Dir { get; }
    }

    /// <summary>
    ///     The gas-station lot as plain data. Origin is the SW corner; the public road is south of the lot
    ///     (z&lt;0). Slack above the minimum width widens the east landscape strip; slack above the minimum
    ///     depth deepens the rear strip.
    /// </summary>
    public static class GasStationSiteLayout
    {
        public const float MinWidth = 69f;
        public const float MinDepth = 57f;
        public const float MaxWidth = 72f;
        public const float MaxDepth = 60f;

        /// <summary>Site x of the shop's double store door, from plan x=6..7 at 3 m per cell from x=12.</summary>
        public const float StoreDoorX = 33f;

        public static List<GasSitePart> Build(float lotWidth, float lotDepth)
        {
            if (!(lotWidth >= MinWidth && lotWidth <= MaxWidth))
                throw new ArgumentOutOfRangeException(nameof(lotWidth),
                    "lot width must be " + MinWidth + ".." + MaxWidth + " m");
            if (!(lotDepth >= MinDepth && lotDepth <= MaxDepth))
                throw new ArgumentOutOfRangeException(nameof(lotDepth),
                    "lot depth must be " + MinDepth + ".." + MaxDepth + " m");

            var parts = new List<GasSitePart>();
            Add(parts, GasSitePartKind.Building, "Shop building", 12f, 32f, 54f, 50f);
            Add(parts, GasSitePartKind.Apron, "Front apron", 12f, 29.5f, 54f, 32f);
            Add(parts, GasSitePartKind.ZebraCrossing, "Forecourt crossing", 31.5f, 25f, 34.5f, 29.5f);
            Add(parts, GasSitePartKind.Canopy, "Canopy above", 15f, 9f, 51f, 25f);

            AddIslandsAndPumps(parts);
            AddLanes(parts);
            AddParking(parts);
            AddOtherParts(parts);
            AddLandscape(parts, lotWidth, lotDepth);
            return parts;
        }

        private static void AddIslandsAndPumps(List<GasSitePart> parts)
        {
            var islands = new[] { (Centre: 22.5f, Number: 1), (Centre: 33f, Number: 2), (Centre: 43.5f, Number: 3) };
            foreach (var (centre, number) in islands)
            {
                Add(parts, GasSitePartKind.FuelIsland, "Island " + number,
                    centre - 0.75f, 11f, centre + 0.75f, 23f);
                Add(parts, GasSitePartKind.Pump, "Pump " + number + "a",
                    centre - 0.5f, 13.5f, centre + 0.5f, 14.5f);
                Add(parts, GasSitePartKind.Pump, "Pump " + number + "b",
                    centre - 0.5f, 19.5f, centre + 0.5f, 20.5f);
            }
        }

        private static void AddLanes(List<GasSitePart> parts)
        {
            Add(parts, GasSitePartKind.Lane, "Pump lane 1", 15f, 9f, 21.75f, 25f, GasLaneDir.North);
            Add(parts, GasSitePartKind.Lane, "Pump lane 2", 23.25f, 9f, 32.25f, 25f, GasLaneDir.North);
            Add(parts, GasSitePartKind.Lane, "Pump lane 3", 33.75f, 9f, 42.75f, 25f, GasLaneDir.North);
            Add(parts, GasSitePartKind.Lane, "Pump lane 4", 44.25f, 9f, 51f, 25f, GasLaneDir.North);
            Add(parts, GasSitePartKind.Lane, "Feeder", 5.5f, 4f, 54f, 9f, GasLaneDir.East);
            Add(parts, GasSitePartKind.Lane, "Collector", 11.5f, 25f, 54f, 29.5f, GasLaneDir.East);
            Add(parts, GasSitePartKind.Lane, "Service driveway", 5.5f, 4f, 11.5f, 50f, GasLaneDir.North);
            Add(parts, GasSitePartKind.Lane, "Rear service lane", 5.5f, 50f, 60f, 55.5f, GasLaneDir.East);
            Add(parts, GasSitePartKind.Lane, "East aisle", 54f, 4f, 60f, 55.5f, GasLaneDir.South);
            Add(parts, GasSitePartKind.CurbCut, "Entrance", 4f, 0f, 12f, 4f, GasLaneDir.North);
            Add(parts, GasSitePartKind.CurbCut, "Exit", 54f, 0f, 60f, 4f, GasLaneDir.South);
        }

        private static void AddParking(List<GasSitePart> parts)
        {
            Add(parts, GasSitePartKind.PedRoute, "Pump walk", 15f, 23f, 51f, 25f);
            Add(parts, GasSitePartKind.PedRoute, "Bay walk", 58.5f, 19f, 60f, 45.7f);
            Add(parts, GasSitePartKind.ZebraCrossing, "Aisle crossing", 54f, 29.5f, 60f, 32f);

            var z = 19f;
            for (var bay = 1; bay <= 3; bay++, z += 2.7f)
                Add(parts, GasSitePartKind.ParkingBay, "Bay " + bay, 60f, z, 65.5f, z + 2.7f);
            Add(parts, GasSitePartKind.AccessibleHatch, "Accessible hatch", 60f, 27.1f, 65.5f, 28.6f);
            Add(parts, GasSitePartKind.AccessibleBay, "Accessible bay", 60f, 28.6f, 65.5f, 32.2f);
            z = 32.2f;
            for (var bay = 4; bay <= 8; bay++, z += 2.7f)
                Add(parts, GasSitePartKind.ParkingBay, "Bay " + bay, 60f, z, 65.5f, z + 2.7f);
        }

        private static void AddOtherParts(List<GasSitePart> parts)
        {
            Add(parts, GasSitePartKind.Refuse, "Refuse / Recycling", 60f, 47f, 66f, 54f);
            Add(parts, GasSitePartKind.AirWater, "Air / Water", 60f, 9f, 65.5f, 16f);
            Add(parts, GasSitePartKind.FuelDeliveryZone, "Fuel delivery zone", 1.5f, 27f, 5.5f, 39f);
            for (var fill = 1; fill <= 3; fill++)
            {
                var centre = 22.5f + (fill - 1) * 1.5f;
                Add(parts, GasSitePartKind.TankFillPoint, "Fill " + fill,
                    4f, centre - 0.5f, 5f, centre + 0.5f);
            }

            var tankZ = 11f;
            for (var tank = 1; tank <= 3; tank++, tankZ += 3f)
                Add(parts, GasSitePartKind.UndergroundTank, "Tank " + tank,
                    1.5f, tankZ, 5.5f, tankZ + 2.6f);
            Add(parts, GasSitePartKind.PriceSign, "Price sign", 31f, 1.5f, 35f, 2.5f);
        }

        private static void AddLandscape(List<GasSitePart> parts, float lotWidth, float lotDepth)
        {
            // Every edge cell that no other part owns is landscape. The front strip is split around the
            // price sign, and the east/SE strips close the NE and SE corners.
            Add(parts, GasSitePartKind.Landscape, "Front strip", 12f, 0f, 31f, 4f);
            Add(parts, GasSitePartKind.Landscape, "Front strip", 31f, 0f, 35f, 1.5f);
            Add(parts, GasSitePartKind.Landscape, "Front strip", 31f, 2.5f, 35f, 4f);
            Add(parts, GasSitePartKind.Landscape, "Front strip", 35f, 0f, 54f, 4f);
            Add(parts, GasSitePartKind.Landscape, "SW edge", 1.5f, 0f, 4f, 4f);
            Add(parts, GasSitePartKind.Landscape, "West edge", 0f, 0f, 1.5f, lotDepth);
            Add(parts, GasSitePartKind.Landscape, "North edge", 1.5f, 55.5f, 66f, lotDepth);
            Add(parts, GasSitePartKind.Landscape, "East edge", 66f, 0f, lotWidth, lotDepth);
            Add(parts, GasSitePartKind.Landscape, "SE edge", 60f, 0f, 66f, 9f);
        }

        private static void Add(List<GasSitePart> parts, GasSitePartKind kind, string name,
            float x0, float z0, float x1, float z1, GasLaneDir dir = GasLaneDir.North) =>
            parts.Add(new GasSitePart(kind, name, Rect.MinMaxRect(x0, z0, x1, z1), dir));
    }
}
