using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Cuts a routed highway where it would otherwise draw a second road on top of a published corridor.
    public sealed partial class InterCityHighwayPlanner
    {
        internal const float SharedBandMeters = 12f, MinSharedRunMeters = 60f;
        private const float SharedSampleMeters = 6f, SharedDirectionCos = 0.9f, JoinOffsetMeters = 15f, MinJoinDegrees = 40f, CityApproachMeters = 600f;

        private struct SharedRoad { public List<Vector2> Points; public Rect Bounds; }
        private struct CorridorSample { public Vector2 Position; public Vector2 Direction; public float Arc; }

        internal static List<List<Vector2>> SplitSharedCorridor(
            RoadNetworkRuntime network, List<Vector2> points, LandformField field,
            RoadNetworkSettings settings, float seaLevelWorldY)
        {
            var pieces = new List<List<Vector2>>(4);
            if (points == null)
                return pieces;
            if (network == null || points.Count < 2)
            {
                pieces.Add(points);
                return pieces;
            }
            var arcs = BuildArcLengths(points);
            var roads = CollectSharedRoads(network);
            if (roads.Count == 0)
            {
                pieces.Add(points);
                return pieces;
            }

            var total = arcs[arcs.Count - 1];
            var runs = KeepCityApproaches(FindSharedRuns(BuildSamples(points, arcs), roads), total);
            runs = KeepBoreRuns(runs, points, arcs, roads, field, settings, seaLevelWorldY);
            if (runs.Count == 0)
            {
                pieces.Add(points);
                return pieces;
            }

            while (true)
            {
                pieces = BuildPieces(points, arcs, roads, runs, out var failedRun);
                if (failedRun < 0)
                    return pieces;
                runs.RemoveAt(failedRun);
            }
        }

        private static List<SharedRoad> CollectSharedRoads(RoadNetworkRuntime network)
        {
            var roads = new List<SharedRoad>();
            var source = network.Roads;
            for (var i = 0; i < source.Count; i++)
            {
                var road = source[i];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                if (road.roadClass != RoadClass.Highway && !road.isRegionalConnector)
                    continue;
                var bounds = road.BoundsXZ;
                roads.Add(new SharedRoad { Points = road.pointsXZ, Bounds = Rect.MinMaxRect(
                    bounds.xMin - SharedBandMeters, bounds.yMin - SharedBandMeters,
                    bounds.xMax + SharedBandMeters, bounds.yMax + SharedBandMeters) });
            }

            return roads;
        }

        private static List<float> BuildArcLengths(List<Vector2> points)
        {
            var arcs = new List<float>(points.Count) { 0f };
            for (var i = 1; i < points.Count; i++)
                arcs.Add(arcs[i - 1] + Vector2.Distance(points[i - 1], points[i]));
            return arcs;
        }

        private static List<CorridorSample> BuildSamples(List<Vector2> points, List<float> arcs)
        {
            var total = arcs[arcs.Count - 1];
            var count = total <= 0f ? 2 : Mathf.CeilToInt(total / SharedSampleMeters) + 1;
            var samples = new List<CorridorSample>(count);
            for (var i = 0; i < count; i++)
            {
                var arc = total * i / (count - 1);
                samples.Add(new CorridorSample
                {
                    Position = PointAtArc(points, arcs, arc),
                    Direction = DirectionAtArc(points, arcs, arc),
                    Arc = arc
                });
            }

            return samples;
        }

        private static Vector2 PointAtArc(List<Vector2> points, List<float> arcs, float target)
        {
            for (var i = 1; i < points.Count; i++)
            {
                var span = arcs[i] - arcs[i - 1];
                if (span <= 1e-5f || arcs[i] < target)
                    continue;
                return Vector2.Lerp(points[i - 1], points[i], Mathf.Clamp01((target - arcs[i - 1]) / span));
            }

            return points[points.Count - 1];
        }

        private static Vector2 DirectionAtArc(List<Vector2> points, List<float> arcs, float target)
        {
            for (var i = 1; i < points.Count; i++)
            {
                var span = arcs[i] - arcs[i - 1];
                if (span <= 1e-5f)
                    continue;
                if (target <= arcs[i])
                    return (points[i] - points[i - 1]) / span;
            }

            for (var i = points.Count - 1; i > 0; i--)
            {
                var span = arcs[i] - arcs[i - 1];
                if (span > 1e-5f)
                    return (points[i] - points[i - 1]) / span;
            }

            return Vector2.right;
        }

        private static List<(float Start, float End)> FindSharedRuns(
            List<CorridorSample> samples, List<SharedRoad> roads)
        {
            var runs = new List<(float Start, float End)>();
            var runStart = -1;
            for (var i = 0; i <= samples.Count; i++)
            {
                var shared = i < samples.Count && IsSampleShared(samples[i], roads);
                if (shared)
                {
                    if (runStart < 0)
                        runStart = i;
                    continue;
                }

                if (runStart < 0)
                    continue;
                if (samples[i - 1].Arc - samples[runStart].Arc >= MinSharedRunMeters)
                    runs.Add((samples[runStart].Arc, samples[i - 1].Arc));
                runStart = -1;
            }

            return runs;
        }

        private static bool IsSampleShared(CorridorSample sample, List<SharedRoad> roads)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (!road.Bounds.Contains(sample.Position))
                    continue;
                var points = road.Points;
                for (var i = 1; i < points.Count; i++)
                {
                    var a = points[i - 1];
                    var segment = points[i] - a;
                    var segmentSq = segment.sqrMagnitude;
                    if (segmentSq <= 1e-5f)
                        continue;
                    var dot = Vector2.Dot(sample.Direction, segment);
                    if (dot * dot < SharedDirectionCos * SharedDirectionCos * segmentSq)
                        continue;
                    var t = Mathf.Clamp01(Vector2.Dot(sample.Position - a, segment) / segmentSq);
                    var offset = a + segment * t - sample.Position;
                    if (offset.sqrMagnitude <= SharedBandMeters * SharedBandMeters)
                        return true;
                }
            }

            return false;
        }

        private static bool AddPiece(List<List<Vector2>> pieces, List<Vector2> points, List<float> arcs,
            List<SharedRoad> roads, float startArc, float endArc, bool startCut, bool endCut, out bool startFailed)
        {
            startFailed = false;
            var length = endArc - startArc;
            if (length <= 1e-3f || startCut && endCut && length < 24f)
                return true;

            var piece = BuildPiece(points, arcs, startArc, endArc);
            if (piece.Count < 2)
                return true;
            if ((startCut || endCut) && IsAllShared(piece, roads))
                return true;
            if (startCut && !JoinCutEnd(piece, roads))
            {
                startFailed = true;
                return false;
            }
            if (endCut)
            {
                piece.Reverse();
                if (!JoinCutEnd(piece, roads))
                    return false;
                piece.Reverse();
            }
            pieces.Add(piece);
            return true;
        }

        private static List<List<Vector2>> BuildPieces(List<Vector2> points, List<float> arcs,
            List<SharedRoad> roads, List<(float Start, float End)> runs, out int failedRun)
        {
            failedRun = -1;
            var pieces = new List<List<Vector2>>(runs.Count + 1);
            var startArc = 0f;
            var startCut = false;
            var total = arcs[arcs.Count - 1];
            for (var i = 0; i <= runs.Count; i++)
            {
                var endCut = i < runs.Count;
                var endArc = endCut ? runs[i].Start : total;
                if (!AddPiece(pieces, points, arcs, roads, startArc, endArc, startCut, endCut, out var startFailed))
                {
                    failedRun = startFailed ? i - 1 : i;
                    return pieces;
                }
                if (endCut)
                {
                    startArc = runs[i].End;
                    startCut = true;
                }
            }

            return pieces;
        }

        private static List<Vector2> BuildPiece(List<Vector2> points, List<float> arcs,
            float startArc, float endArc)
        {
            var piece = new List<Vector2> { PointAtArc(points, arcs, startArc) };
            for (var i = 0; i < points.Count; i++)
            {
                if (arcs[i] > startArc + 1e-3f && arcs[i] < endArc - 1e-3f)
                    piece.Add(points[i]);
            }

            piece.Add(PointAtArc(points, arcs, endArc));
            return piece;
        }

        // Each route keeps its own first/last CityApproachMeters (600: R257c s1 Town_2 lost a 1 km bundle entry): trimming a city approach rewired later backbone and
        // city-access passes and town entries (R257b gateBuried s1 Town_2 17->34, s2 Town_1 0->10).
        private static List<(float Start, float End)> KeepCityApproaches(List<(float Start, float End)> runs, float total)
        {
            var kept = new List<(float Start, float End)>(runs.Count);
            foreach (var run in runs)
            {
                var start = Mathf.Max(run.Start, CityApproachMeters);
                var end = Mathf.Min(run.End, total - CityApproachMeters);
                if (end - start >= MinSharedRunMeters)
                    kept.Add((start, end));
            }

            return kept;
        }

        // Snapping the cut point flat onto the road it ran beside joins at a few degrees (acuteJoinRegional < 25,
        // R257 1/3/12 -> 13/13/22). Join instead from the first vertex >= JoinOffsetMeters off the road, at 45 deg.
        // The old 45 deg back-projection landed on parallel cell legs (R257c s1: all 17 new acuteJoins at piece ends).
        // The flat fallback left pieces running along the other road (R257d s1: 7 of 8 new acuteJoins at 0 deg).
        private static bool JoinCutEnd(List<Vector2> piece, List<SharedRoad> roads)
        {
            var k = 1;
            while (k < piece.Count && (!TrySnapToRoad(piece[k], roads, out var foot) || (piece[k] - foot).magnitude < JoinOffsetMeters))
                k++;
            if (k < piece.Count && TrySnapToRoad(piece[k], roads, out var kFoot) &&
                (TryFindSteepJoin(piece[k], (piece[k] - kFoot).magnitude, roads, out var join) ||
                 TryFindSteepJoin(piece[k], (piece[k] - kFoot).magnitude * 3f, roads, out join)))
            {
                piece.RemoveRange(1, k - 1);
                piece[0] = join;
                return true;
            }

            return false;
        }

        private static bool TryFindSteepJoin(Vector2 target, float footDistance, List<SharedRoad> roads, out Vector2 join)
        {
            join = target;
            var maxDistance = footDistance * 2f + 20f;
            var maxDistanceSq = maxDistance * maxDistance;
            var area = Rect.MinMaxRect(target.x - maxDistance, target.y - maxDistance,
                target.x + maxDistance, target.y + maxDistance);
            var best = float.PositiveInfinity;
            var found = false;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (!road.Bounds.Overlaps(area))
                    continue;
                var points = road.Points;
                for (var i = 1; i < points.Count; i++)
                {
                    var a = points[i - 1];
                    var segment = points[i] - a;
                    for (var s = 1; s <= 3; s++)
                    {
                        var candidate = a + segment * (0.25f * s);
                        var distance = (candidate - target).sqrMagnitude;
                        if (distance > maxDistanceSq || distance >= best || !IsSteepJoin(candidate, target - candidate, roads))
                            continue;
                        best = distance;
                        join = candidate;
                        found = true;
                    }
                }
            }

            return found;
        }

        private static bool IsSteepJoin(Vector2 point, Vector2 direction, List<SharedRoad> roads)
        {
            var minCos = Mathf.Cos(MinJoinDegrees * Mathf.Deg2Rad) * direction.magnitude;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (!road.Bounds.Contains(point))
                    continue;
                var points = road.Points;
                for (var i = 1; i < points.Count; i++)
                {
                    var a = points[i - 1];
                    var segment = points[i] - a;
                    var segmentSq = segment.sqrMagnitude;
                    if (segmentSq <= 1e-5f)
                        continue;
                    var t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / segmentSq);
                    if ((a + segment * t - point).sqrMagnitude > 36f)
                        continue;
                    var dot = Mathf.Abs(Vector2.Dot(direction, segment));
                    if (dot > minCos * Mathf.Sqrt(segmentSq))
                        return false;
                }
            }

            return true;
        }

        private static bool TrySnapToRoad(Vector2 point, List<SharedRoad> roads, out Vector2 snapped)
        {
            snapped = point;
            var best = float.PositiveInfinity;
            var found = false;
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].Points;
                for (var i = 1; i < points.Count; i++)
                {
                    var a = points[i - 1];
                    var segment = points[i] - a;
                    var segmentSq = segment.sqrMagnitude;
                    if (segmentSq <= 1e-5f)
                        continue;
                    var t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / segmentSq);
                    var candidate = a + segment * t;
                    var distance = (candidate - point).sqrMagnitude;
                    if (distance >= best)
                        continue;
                    best = distance;
                    snapped = candidate;
                    found = true;
                }
            }

            return found;
        }
    }
}
