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
            var nodes = welder.NodesArray;
            var forward = CreateLane(
                plan,
                lanes.Count,
                TrafficLane.ForwardDirection,
                plan.Road.pointsXZ,
                plan.StartNodeId,
                plan.EndNodeId,
                nodes,
                settings);
            if (forward != null) AddLane(lanes, welder, forward);

            if (!settings.BuildOppositeDirectionLanes)
            {
                if (forward != null) forward.TwinLaneId = -1;
                return;
            }

            var reversed = ReversePoints(plan.Road.pointsXZ);
            var reverse = CreateLane(
                plan,
                lanes.Count,
                TrafficLane.ReverseDirection,
                reversed,
                plan.EndNodeId,
                plan.StartNodeId,
                nodes,
                settings);
            if (reverse != null) AddLane(lanes, welder, reverse);

            // Twin pairing is O(1) per road at build time, so no per-frame lane search is ever needed.
            if (forward == null || reverse == null) return;
            forward.TwinLaneId = reverse.Id;
            reverse.TwinLaneId = forward.Id;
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
            TrafficNode[] nodes,
            TrafficLaneGraphSettings settings)
        {
            // Left-hand traffic: every direction keeps to the LEFT of the centreline. OffsetPolyline's
            // positive normal is (-dir.z, dir.x), i.e. the left of the travel direction in Unity's XZ
            // plane, so the same positive sign is correct for both lanes because the reverse lane is
            // built from the reversed point order. LeftHandTraffic=false flips the sign (drive on right).
            var halfLane = Mathf.Max(0.1f, plan.LaneWidthMeters * 0.5f);
            var offset = settings.LeftHandTraffic ? halfLane : -halfLane;
            var mergeMeters = settings.LaneEndsAtJunctionNodes ? settings.JunctionMergeLengthMeters : 0f;
            var mergePoints = InsertMergePoints(travelPoints, mergeMeters);
            var offsetPoints = RoadMeshBuilder.OffsetPolyline(mergePoints, offset);
            if (offsetPoints == null || offsetPoints.Count < 2) offsetPoints = new List<Vector2>(mergePoints);

            // Lane ends ARE the road endpoints (welded node positions), not the offset lane centrelines.
            // Two lanes that share a node therefore have a zero connector gap for every legal turn;
            // the merge points above carry the lane back out to its proper offset a few metres in.
            if (settings.LaneEndsAtJunctionNodes)
            {
                if (startNodeId >= 0 && startNodeId < nodes.Length)
                    offsetPoints[0] = new Vector2(nodes[startNodeId].Position.x, nodes[startNodeId].Position.z);
                if (endNodeId >= 0 && endNodeId < nodes.Length)
                    offsetPoints[^1] = new Vector2(nodes[endNodeId].Position.x, nodes[endNodeId].Position.z);
            }

            var points = new Vector3[offsetPoints.Count];
            var cumulative = new float[offsetPoints.Count];
            for (var i = 0; i < offsetPoints.Count; i++)
            {
                points[i] = new Vector3(offsetPoints[i].x, settings.SurfaceHeightMeters, offsetPoints[i].y);
                if (i == 0) continue;
                cumulative[i] = cumulative[i - 1] + Vector2.Distance(offsetPoints[i - 1], offsetPoints[i]);
            }

            if (cumulative[^1] < Mathf.Max(0.01f, settings.MinimumLaneLengthMeters)) return null;

            return new TrafficLane(laneId, plan.SourceIndex, direction, points, cumulative,
                NominalDirection(travelPoints, 0, 1), NominalDirection(travelPoints, travelPoints.Count - 1, -1))
            {
                StartNodeId = startNodeId,
                EndNodeId = endNodeId
            };
        }

        /// <summary>
        ///     Inserts one vertex a merge-length in from each end so the lane has a full-offset body even
        ///     when the source road is a single segment. The merge is capped at a quarter of the piece so a
        ///     short piece never collapses onto the centreline.
        /// </summary>
        private static List<Vector2> InsertMergePoints(IReadOnlyList<Vector2> points, float mergeLengthMeters)
        {
            var output = new List<Vector2>(points.Count + 2);
            if (points.Count < 2) return output;

            if (mergeLengthMeters <= 0f)
            {
                output.AddRange(points);
                return output;
            }

            var cumulative = new float[points.Count];
            for (var i = 1; i < points.Count; i++)
                cumulative[i] = cumulative[i - 1] + Vector2.Distance(points[i - 1], points[i]);
            var total = cumulative[^1];
            var merge = Mathf.Clamp(mergeLengthMeters, 0.01f, total * 0.25f);

            output.Add(points[0]);
            var inserts = new List<float>(2) { merge };
            if (total - merge > merge + 0.001f) inserts.Add(total - merge);
            var insertIndex = 0;
            for (var i = 1; i < points.Count; i++)
            {
                while (insertIndex < inserts.Count && inserts[insertIndex] < cumulative[i] - 0.001f)
                {
                    AppendMergePoint(output, InterpolateAt(points[i - 1], points[i],
                        cumulative[i - 1], cumulative[i], inserts[insertIndex]));
                    insertIndex++;
                }

                AppendMergePoint(output, points[i]);
            }

            return output;
        }

        private static Vector2 InterpolateAt(Vector2 a, Vector2 b, float start, float end, float distance)
        {
            var segment = end - start;
            if (segment < 0.0001f) return b;
            return Vector2.Lerp(a, b, (distance - start) / segment);
        }

        private static void AppendMergePoint(List<Vector2> points, Vector2 point)
        {
            if (points.Count > 0 && (points[^1] - point).sqrMagnitude < 1e-10f) return;
            points.Add(point);
        }

        /// <summary>Travel direction of the source polyline at an end, skipping zero-length segments.</summary>
        private static Vector3 NominalDirection(IReadOnlyList<Vector2> points, int index, int step)
        {
            for (var i = index; i + step >= 0 && i + step < points.Count; i += step)
            {
                var direction = step > 0 ? points[i + step] - points[i] : points[i] - points[i + step];
                if (direction.sqrMagnitude > 1e-8f)
                    return new Vector3(direction.x, 0f, direction.y).normalized;
            }

            return Vector3.forward;
        }

        private static List<Vector2> ReversePoints(IReadOnlyList<Vector2> points)
        {
            var reversed = new List<Vector2>(points.Count);
            for (var i = points.Count - 1; i >= 0; i--) reversed.Add(points[i]);
            return reversed;
        }
    }
}
