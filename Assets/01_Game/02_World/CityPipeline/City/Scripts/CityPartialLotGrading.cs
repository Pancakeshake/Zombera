using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>Plans local, road-aware housing benches while preserving the original parcel layout.</summary>
    internal sealed partial class CityPartialLotGrading
    {
        private const float FloorClearance = 0.08f;
        private const float MaximumCutOrFill = 1.25f;
        private const float MaximumReliefForTerrace = 4.2f;
        private const float ApproachGrade = 0.12f;
        private const float MaximumRoadReach = 35f;
        private const float RoadBedClearance = 0.3f;
        private const float FoundationFeather = 2.5f;
        private const float SpatialCellSize = 24f;

        private readonly Func<Vector2, bool> _inPartialCity;
        private readonly Func<Vector2, float> _groundHeight;
        private readonly Func<Vector2, bool> _protectedWater;
        private readonly Dictionary<Vector2Int, List<RoadSegment>> _roadCells = new();
        private readonly List<Foundation> _foundations = new();
        private readonly bool _recordUndo;

        public CityPartialLotGrading(
            Func<Vector2, bool> inPartialCity, Func<Vector2, float> groundHeight, Func<Vector2, bool> protectedWater,
            IReadOnlyList<RoadPolyline> roads, IReadOnlyList<JunctionRecord> junctions,
            RoadNetworkSettings settings, bool recordUndo)
        {
            _inPartialCity = inPartialCity;
            _groundHeight = groundHeight;
            _protectedWater = protectedWater;
            _recordUndo = recordUndo;
            var sidewalk = settings.spawnProceduralSidewalkMeshes ? settings.proceduralSidewalkWidthMeters : 0f;
            for (var i = 0; i < roads.Count; i++)
                AddRoad(roads[i], settings, sidewalk);
            for (var i = 0; junctions != null && i < junctions.Count; i++)
            {
                var junction = junctions[i];
                var width = junction.RoadWidthMeters * 0.5f + settings.kerbWidthMeters;
                AddRoadSegment(new RoadSegment(junction.PositionXZ, junction.PositionXZ, width, width + sidewalk));
            }
        }

        public bool Applies(Vector2 point) => _inPartialCity(point);

        public bool TryPlan(Rect lot, Rect footprint, Vector2 door, float doorOffsetY, Vector2 street, out Foundation result)
        {
            result = default;
            if (!TryResolveFoundationLimits(footprint, out var minimum, out var maximum))
                return false;

            var ideal = (minimum + maximum) * 0.5f;
            var floor = ideal;
            var yard = door;
            var yardHeight = ideal + doorOffsetY;
            if (TryResolveFrontage(door, street, out var edge, out var distance))
            {
                var roadHeight = _groundHeight(edge) + RoadBedClearance;
                var allowedRise = distance * ApproachGrade;
                floor = Mathf.Clamp(ideal, roadHeight - doorOffsetY - allowedRise, roadHeight - doorOffsetY + allowedRise);
                floor = Mathf.Clamp(floor, minimum, maximum);
                var yardOffset = Mathf.Min(2f, distance);
                yard = door + (edge - door) * (yardOffset / distance);
                yardHeight = Mathf.Clamp(_groundHeight(yard),
                    floor + doorOffsetY - yardOffset * ApproachGrade,
                    floor + doorOffsetY + yardOffset * ApproachGrade);
            }
            result = new Foundation(lot, footprint, floor, door, floor + doorOffsetY, yard, yardHeight);
            return true;
        }

        private bool TryResolveFoundationLimits(Rect footprint, out float minimum, out float maximum)
        {
            var low = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            minimum = maximum = 0f;
            var xSteps = Mathf.Max(1, Mathf.CeilToInt(footprint.width / 2f));
            var zSteps = Mathf.Max(1, Mathf.CeilToInt(footprint.height / 2f));
            for (var z = 0; z <= zSteps; z++)
            for (var x = 0; x <= xSteps; x++)
            {
                var point = new Vector2(Mathf.Lerp(footprint.xMin, footprint.xMax, x / (float)xSteps),
                    Mathf.Lerp(footprint.yMin, footprint.yMax, z / (float)zSteps));
                if (RoadEdgeDistance(point) < 0f || _protectedWater(point))
                    return false;
                var height = _groundHeight(point);
                low = Mathf.Min(low, height);
                high = Mathf.Max(high, height);
            }
            minimum = high + FloorClearance - MaximumCutOrFill;
            maximum = low + FloorClearance + MaximumCutOrFill;
            if (float.IsNaN(minimum) || float.IsInfinity(minimum))
                return false;
            // On steep hillside lots (2.5m..4.2m relief across footprint), bench cleanly at mid-slope
            // rather than abandoning lot grading completely (per-texel cut/fill clamp still holds in ApplyPatch).
            if (minimum > maximum)
            {
                if (high - low > MaximumReliefForTerrace)
                    return false;
                minimum = maximum = (low + high) * 0.5f + FloorClearance;
            }
            return true;
        }

        private bool TryResolveFrontage(Vector2 door, Vector2 street, out Vector2 edge, out float distance)
        {
            edge = default;
            distance = MaximumRoadReach;
            if (!_roadCells.TryGetValue(Cell(door), out var segments))
                return false;
            foreach (var segment in segments)
            {
                var center = Closest(door, segment.A, segment.B);
                var toward = center - door;
                var length = toward.magnitude;
                var outside = length - segment.HalfWidth;
                if (outside <= 0.05f || outside >= distance || Vector2.Dot(toward, street) < length * 0.45f)
                    continue;
                distance = outside;
                edge = door + toward * (outside / length);
            }
            return distance < MaximumRoadReach;
        }

        private float RoadEdgeDistance(Vector2 point)
        {
            var distance = float.PositiveInfinity;
            if (!_roadCells.TryGetValue(Cell(point), out var segments))
                return distance;
            foreach (var segment in segments)
                distance = Mathf.Min(distance,
                    Vector2.Distance(point, Closest(point, segment.A, segment.B)) - segment.ProtectedWidth);
            return distance;
        }

        private void AddRoad(RoadPolyline road, RoadNetworkSettings settings, float sidewalk)
        {
            if (road?.pointsXZ == null)
                return;
            var halfWidth = Mathf.Max(road.widthMeters * 0.5f, settings.ResolveCarriagewayHalfWidthMeters(road.roadClass));
            var protectedWidth = halfWidth + settings.kerbWidthMeters + (road.roadClass == RoadClass.Highway ? 0f : sidewalk);
            for (var i = 1; i < road.pointsXZ.Count; i++)
                AddRoadSegment(new RoadSegment(road.pointsXZ[i - 1], road.pointsXZ[i], halfWidth, protectedWidth));
        }

        private void AddRoadSegment(RoadSegment segment)
        {
            var margin = Vector2.one * (segment.ProtectedWidth + MaximumRoadReach);
            var min = Cell(Vector2.Min(segment.A, segment.B) - margin);
            var max = Cell(Vector2.Max(segment.A, segment.B) + margin);
            for (var z = min.y; z <= max.y; z++)
            for (var x = min.x; x <= max.x; x++)
            {
                var cell = new Vector2Int(x, z);
                if (!_roadCells.TryGetValue(cell, out var segments))
                    _roadCells.Add(cell, segments = new List<RoadSegment>());
                segments.Add(segment);
            }
        }

        private static Vector2 Closest(Vector2 point, Vector2 a, Vector2 b)
        {
            var axis = b - a;
            return axis.sqrMagnitude < 0.0001f ? a : a + axis * Mathf.Clamp01(Vector2.Dot(point - a, axis) / axis.sqrMagnitude);
        }

        private static Vector2Int Cell(Vector2 point) => new(
            Mathf.FloorToInt(point.x / SpatialCellSize), Mathf.FloorToInt(point.y / SpatialCellSize));

        public void Add(Foundation foundation) => _foundations.Add(foundation);

        private readonly struct RoadSegment
        {
            public readonly Vector2 A, B;
            public readonly float HalfWidth, ProtectedWidth;

            public RoadSegment(Vector2 a, Vector2 b, float halfWidth, float protectedWidth)
            {
                A = a;
                B = b;
                HalfWidth = halfWidth;
                ProtectedWidth = protectedWidth;
            }
        }

        internal readonly struct Foundation
        {
            public readonly Rect Lot, Footprint;
            public readonly float Floor, DoorHeight, YardHeight;
            public readonly Vector2 Door, Yard;
            public bool IsValid => Footprint.width > 0f;

            public Foundation(Rect lot, Rect footprint, float floor, Vector2 door, float doorHeight, Vector2 yard, float yardHeight)
            {
                Lot = lot;
                Footprint = footprint;
                Floor = floor;
                Door = door;
                DoorHeight = doorHeight;
                Yard = yard;
                YardHeight = yardHeight;
            }
        }
    }
}
