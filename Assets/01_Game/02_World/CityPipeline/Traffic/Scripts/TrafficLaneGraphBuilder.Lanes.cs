using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    // Lane geometry: road filtering, per-direction offsetting and arc-length tables.
    public static partial class TrafficLaneGraphBuilder
    {
        private sealed class RoadPlan
        {
            public RoadPolyline Road;
            public int SourceIndex;
            public float LaneWidthMeters;
            public int StartNodeId = -1;
            public int EndNodeId = -1;
        }

        private static List<RoadPlan> CollectVehicleRoads(
            IReadOnlyList<RoadPolyline> polylines,
            TrafficLaneGraphSettings settings)
        {
            var plans = new List<RoadPlan>(polylines.Count);
            for (var i = 0; i < polylines.Count; i++)
            {
                if (!TryCreateRoadPlan(polylines[i], i, settings, out var plan)) continue;
                plans.Add(plan);
            }

            return plans;
        }

        private static bool TryCreateRoadPlan(
            RoadPolyline road,
            int sourceIndex,
            TrafficLaneGraphSettings settings,
            out RoadPlan plan)
        {
            plan = null;
            if (road?.pointsXZ == null || road.pointsXZ.Count < 2) return false;
            if (!settings.IncludesRoadClass(road.roadClass)) return false;

            // RoadPolyline has roadClass + widthMeters (no GameplayRoadType/laneCount), so map the class
            // and derive lane count exactly as PolylineRoadGraphBuilder does. That is the roadType +
            // laneCount vehicle filter; supportsVehicles is never read (it is false on every polyline).
            var width = settings.ResolveRoadWidth(road);
            var laneCount = settings.ResolveLaneCount(width);
            if (laneCount < Mathf.Max(1, settings.MinimumLaneCount)) return false;
            if (!HasUsableGeometry(road.pointsXZ, settings.MinimumLaneLengthMeters)) return false;

            plan = new RoadPlan
            {
                Road = road,
                SourceIndex = sourceIndex,
                LaneWidthMeters = width / laneCount
            };
            return true;
        }

        private static bool HasUsableGeometry(IReadOnlyList<Vector2> points, float minimumLengthMeters)
        {
            var total = 0f;
            for (var i = 1; i < points.Count; i++) total += Vector2.Distance(points[i - 1], points[i]);
            return total >= Mathf.Max(0.01f, minimumLengthMeters);
        }

        private static List<TrafficLane> BuildLanes(
            List<RoadPlan> roads,
            EndpointWelder welder,
            TrafficLaneGraphSettings settings)
        {
            var lanes = new List<TrafficLane>(roads.Count * 2);
            for (var i = 0; i < roads.Count; i++)
            {
                BuildRoadLanes(roads[i], lanes, welder, settings);
            }

            return lanes;
        }

        private static void BuildRoadLanes(
            RoadPlan plan,
            List<TrafficLane> lanes,
            EndpointWelder welder,
            TrafficLaneGraphSettings settings)
        {
            var forward = CreateLane(
                plan,
                lanes.Count,
                TrafficLane.ForwardDirection,
                plan.Road.pointsXZ,
                plan.StartNodeId,
                plan.EndNodeId,
                settings);
            if (forward != null) AddLane(lanes, welder, forward);

            var reversed = ReversePoints(plan.Road.pointsXZ);
            var reverse = CreateLane(
                plan,
                lanes.Count,
                TrafficLane.ReverseDirection,
                reversed,
                plan.EndNodeId,
                plan.StartNodeId,
                settings);
            if (reverse != null) AddLane(lanes, welder, reverse);
        }

        private static void AddLane(List<TrafficLane> lanes, EndpointWelder welder, TrafficLane lane)
        {
            lanes.Add(lane);
            welder.AttachLane(lane);
        }

        private static TrafficLane CreateLane(
            RoadPlan plan,
            int laneId,
            int direction,
            IReadOnlyList<Vector2> travelPoints,
            int startNodeId,
            int endNodeId,
            TrafficLaneGraphSettings settings)
        {
            // Left-hand traffic: every direction keeps to the LEFT of the centreline. OffsetPolyline's
            // positive normal is (-dir.z, dir.x), i.e. the left of the travel direction in Unity's XZ
            // plane, so the same positive sign is correct for both lanes because the reverse lane is
            // built from the reversed point order. LeftHandTraffic=false flips the sign (drive on right).
            var halfLane = Mathf.Max(0.1f, plan.LaneWidthMeters * 0.5f);
            var offset = settings.LeftHandTraffic ? halfLane : -halfLane;
            var offsetPoints = RoadMeshBuilder.OffsetPolyline(travelPoints, offset);
            if (offsetPoints == null || offsetPoints.Count < 2) offsetPoints = new List<Vector2>(travelPoints);

            var points = new Vector3[offsetPoints.Count];
            var cumulative = new float[offsetPoints.Count];
            for (var i = 0; i < offsetPoints.Count; i++)
            {
                points[i] = new Vector3(offsetPoints[i].x, settings.SurfaceHeightMeters, offsetPoints[i].y);
                if (i == 0) continue;
                cumulative[i] = cumulative[i - 1] + Vector2.Distance(offsetPoints[i - 1], offsetPoints[i]);
            }

            if (cumulative[^1] < Mathf.Max(0.01f, settings.MinimumLaneLengthMeters)) return null;

            return new TrafficLane(laneId, plan.SourceIndex, direction, points, cumulative)
            {
                StartNodeId = startNodeId,
                EndNodeId = endNodeId
            };
        }

        private static List<Vector2> ReversePoints(IReadOnlyList<Vector2> points)
        {
            var reversed = new List<Vector2>(points.Count);
            for (var i = points.Count - 1; i >= 0; i--) reversed.Add(points[i]);
            return reversed;
        }
    }
}
