using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    // Junction pre-pass: a road endpoint on another road's interior (T) and two road interiors crossing (X)
    // become explicit polyline nodes before welding and lane generation. Without this pass the welder only
    // joins endpoints, so two long roads that visibly cross build two disconnected networks.
    //
    // Determinism: every cut is derived from geometry alone (no discovery order), then sorted by arc length
    // along its own road and merged by a fixed distance. The spatial hash makes candidate discovery
    // near-linear; the number of comparisons per segment is bounded by its cell footprint.
    public static partial class TrafficLaneGraphBuilder
    {
        private readonly struct JunctionSplit
        {
            public int SegmentIndex { get; }
            public float DistanceAlong { get; }
            public Vector2 Position { get; }
            public bool AfterFarVertex { get; }

            public JunctionSplit(int segmentIndex, float distanceAlong, Vector2 position, bool afterFarVertex = false)
            {
                SegmentIndex = segmentIndex;
                DistanceAlong = distanceAlong;
                Position = position;
                AfterFarVertex = afterFarVertex;
            }
        }

        private readonly struct SplitSegment
        {
            public int RoadIndex { get; }
            public int SegmentIndex { get; }
            public Vector2 A { get; }
            public Vector2 B { get; }

            public SplitSegment(int roadIndex, int segmentIndex, Vector2 a, Vector2 b)
            {
                RoadIndex = roadIndex;
                SegmentIndex = segmentIndex;
                A = a;
                B = b;
            }
        }

        /// <summary>
        ///     Replaces every vehicle road that has a T or X cut with two or more <see cref="RoadPlan" /> pieces.
        ///     Each piece keeps the source polyline's <c>SourceIndex</c>, class, width and id, so lane turn
        ///     attribution still refers to the original road.
        /// </summary>
        private static List<RoadPlan> SplitRoadsAtJunctions(
            List<RoadPlan> roads,
            TrafficLaneGraphSettings settings)
        {
            var tolerance = Mathf.Max(0.01f, settings.JunctionSplitToleranceMeters);
            var weld = Mathf.Max(0.01f, settings.WeldRadiusMeters);
            // Coarse cells keep a kilometre-long segment's AABB footprint small; the exact distance and
            // crossing tests below still decide every candidate, so cell size only trades hash size for
            // false candidates. This is what keeps the pass near-linear on 1.4 km city blocks.
            var cellSize = 32f;
            var segments = new List<SplitSegment>(roads.Count * 4);
            var cumulative = new List<float[]>(roads.Count);
            var totals = new float[roads.Count];
            for (var i = 0; i < roads.Count; i++)
            {
                cumulative.Add(BuildCumulative(roads[i].Road.pointsXZ, out totals[i]));
                AddSegments(roads, i, segments);
            }

            var splits = new List<JunctionSplit>[roads.Count];
            var grid = BuildSegmentGrid(segments, cellSize);
            CollectEndpointSplits(roads, segments, splits, cumulative, totals, grid, cellSize, tolerance, weld);
            CollectCrossingSplits(segments, splits, cumulative, totals, grid, cellSize, weld);
            return RebuildSplitRoads(roads, splits, settings, weld);
        }

        private static float[] BuildCumulative(IReadOnlyList<Vector2> points, out float total)
        {
            var cumulative = new float[points.Count];
            for (var i = 1; i < points.Count; i++)
                cumulative[i] = cumulative[i - 1] + Vector2.Distance(points[i - 1], points[i]);
            total = cumulative.Length > 0 ? cumulative[^1] : 0f;
            return cumulative;
        }

        private static void AddSegments(List<RoadPlan> roads, int roadIndex, List<SplitSegment> segments)
        {
            var points = roads[roadIndex].Road.pointsXZ;
            for (var i = 1; i < points.Count; i++)
                segments.Add(new SplitSegment(roadIndex, i - 1, points[i - 1], points[i]));
        }

        private static Dictionary<long, List<int>> BuildSegmentGrid(
            List<SplitSegment> segments,
            float cellSize)
        {
            var grid = new Dictionary<long, List<int>>(segments.Count * 4);
            for (var i = 0; i < segments.Count; i++) AddSegmentToGrid(segments[i], i, grid, cellSize);
            return grid;
        }

        private static void AddSegmentToGrid(
            SplitSegment segment,
            int index,
            Dictionary<long, List<int>> grid,
            float cellSize)
        {
            var minX = Cell(Mathf.Min(segment.A.x, segment.B.x) / cellSize);
            var maxX = Cell(Mathf.Max(segment.A.x, segment.B.x) / cellSize);
            var minZ = Cell(Mathf.Min(segment.A.y, segment.B.y) / cellSize);
            var maxZ = Cell(Mathf.Max(segment.A.y, segment.B.y) / cellSize);
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var key = CellKey(x, z);
                    if (!grid.TryGetValue(key, out var bucket))
                    {
                        bucket = new List<int>(2);
                        grid[key] = bucket;
                    }

                    bucket.Add(index);
                }
            }
        }

        /// <summary>Road endpoint within <paramref name="tolerance" /> of another road's segment interior.</summary>
        private static void CollectEndpointSplits(
            List<RoadPlan> roads,
            List<SplitSegment> segments,
            List<JunctionSplit>[] splits,
            List<float[]> cumulative,
            float[] totals,
            Dictionary<long, List<int>> grid,
            float cellSize,
            float tolerance,
            float weld)
        {
            var radiusSq = tolerance * tolerance;
            for (var roadIndex = 0; roadIndex < roads.Count; roadIndex++)
            {
                var points = roads[roadIndex].Road.pointsXZ;
                AddEndpointSplit(segments, splits, cumulative, totals, grid, cellSize,
                    points[0], roadIndex, radiusSq, weld);
                AddEndpointSplit(segments, splits, cumulative, totals, grid, cellSize,
                    points[^1], roadIndex, radiusSq, weld);
            }
        }

        private static void AddEndpointSplit(
            List<SplitSegment> segments,
            List<JunctionSplit>[] splits,
            List<float[]> cumulative,
            float[] totals,
            Dictionary<long, List<int>> grid,
            float cellSize,
            Vector2 endpoint,
            int endpointRoad,
            float radiusSq,
            float weld)
        {
            var cellX = Cell(endpoint.x / cellSize);
            var cellZ = Cell(endpoint.y / cellSize);
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (!grid.TryGetValue(CellKey(cellX + dx, cellZ + dz), out var bucket)) continue;
                    for (var b = 0; b < bucket.Count; b++)
                    {
                        var segment = segments[bucket[b]];
                        if (segment.RoadIndex == endpointRoad) continue;
                        if (DistanceSqToSegment(endpoint, segment, out var t) > radiusSq) continue;
                        var segmentLength = Vector2.Distance(segment.A, segment.B);
                        var along = cumulative[segment.RoadIndex][segment.SegmentIndex] + t * segmentLength;
                        if (!IsInteriorCut(along, totals[segment.RoadIndex], weld)) continue;
                        // When the snapped endpoint sits just past a vertex, insert the cut after that
                        // vertex so the piece does not double back along the segment.
                        AddSplit(splits, segment.RoadIndex, new JunctionSplit(
                            segment.SegmentIndex, along, endpoint,
                            (1f - t) * segmentLength <= weld));
                    }
                }
            }
        }

        /// <summary>Proper interior-interior crossing of two segments from different roads.</summary>
        private static void CollectCrossingSplits(
            List<SplitSegment> segments,
            List<JunctionSplit>[] splits,
            List<float[]> cumulative,
            float[] totals,
            Dictionary<long, List<int>> grid,
            float cellSize,
            float weld)
        {
            var tested = new HashSet<long>();
            for (var i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                var minX = Cell(Mathf.Min(segment.A.x, segment.B.x) / cellSize);
                var maxX = Cell(Mathf.Max(segment.A.x, segment.B.x) / cellSize);
                var minZ = Cell(Mathf.Min(segment.A.y, segment.B.y) / cellSize);
                var maxZ = Cell(Mathf.Max(segment.A.y, segment.B.y) / cellSize);
                for (var z = minZ; z <= maxZ; z++)
                {
                    for (var x = minX; x <= maxX; x++)
                    {
                        if (!grid.TryGetValue(CellKey(x, z), out var bucket)) continue;
                        for (var b = 0; b < bucket.Count; b++)
                            TryAddCrossing(i, bucket[b], segments, splits, cumulative, totals, tested, weld);
                    }
                }
            }
        }

        private static void TryAddCrossing(
            int first,
            int second,
            List<SplitSegment> segments,
            List<JunctionSplit>[] splits,
            List<float[]> cumulative,
            float[] totals,
            HashSet<long> tested,
            float weld)
        {
            if (second <= first) return;
            var a = segments[first];
            var b = segments[second];
            if (a.RoadIndex == b.RoadIndex) return;
            if (!tested.Add(((long)first << 32) | (uint)second)) return;

            var ab = a.B - a.A;
            var cd = b.B - b.A;
            var denominator = ab.x * cd.y - ab.y * cd.x;
            if (Mathf.Abs(denominator) < 1e-9f) return;
            var delta = b.A - a.A;
            var t = (delta.x * cd.y - delta.y * cd.x) / denominator;
            var u = (delta.x * ab.y - delta.y * ab.x) / denominator;
            if (!IsInteriorFraction(t, ab.magnitude, weld) || !IsInteriorFraction(u, cd.magnitude, weld)) return;

            var position = a.A + ab * t;
            var alongA = cumulative[a.RoadIndex][a.SegmentIndex] + t * ab.magnitude;
            var alongB = cumulative[b.RoadIndex][b.SegmentIndex] + u * cd.magnitude;
            if (!IsInteriorCut(alongA, totals[a.RoadIndex], weld)) return;
            if (!IsInteriorCut(alongB, totals[b.RoadIndex], weld)) return;
            AddSplit(splits, a.RoadIndex, new JunctionSplit(a.SegmentIndex, alongA, position));
            AddSplit(splits, b.RoadIndex, new JunctionSplit(b.SegmentIndex, alongB, position));
        }

        private static bool IsInteriorFraction(float fraction, float length, float weld)
        {
            return fraction > 0f && fraction < 1f && fraction * length > weld && (1f - fraction) * length > weld;
        }

        private static bool IsInteriorCut(float along, float total, float weld)
        {
            return along > weld && along < total - weld;
        }

        private static void AddSplit(List<JunctionSplit>[] splits, int roadIndex, JunctionSplit split)
        {
            if (splits[roadIndex] == null) splits[roadIndex] = new List<JunctionSplit>(2);
            splits[roadIndex].Add(split);
        }

        private static List<RoadPlan> RebuildSplitRoads(
            List<RoadPlan> roads,
            List<JunctionSplit>[] splits,
            TrafficLaneGraphSettings settings,
            float weld)
        {
            var minimumGap = Mathf.Max(weld, Mathf.Max(0.01f, settings.MinimumLaneLengthMeters));
            var output = new List<RoadPlan>(roads.Count);
            for (var i = 0; i < roads.Count; i++)
            {
                var cuts = KeepSeparated(splits[i], minimumGap);
                if (cuts.Count == 0)
                {
                    output.Add(roads[i]);
                    continue;
                }

                EmitPieces(roads[i], cuts, output, settings);
            }

            return output;
        }

        /// <summary>Sorts cuts along the road and drops any cut too close to the ends or to a kept cut.</summary>
        private static List<JunctionSplit> KeepSeparated(List<JunctionSplit> cuts, float minimumGap)
        {
            if (cuts == null || cuts.Count == 0) return new List<JunctionSplit>(0);
            cuts.Sort(CompareSplits);
            var kept = new List<JunctionSplit>(cuts.Count);
            for (var i = 0; i < cuts.Count; i++)
            {
                if (cuts[i].DistanceAlong <= minimumGap) continue;
                if (kept.Count > 0 && cuts[i].DistanceAlong - kept[^1].DistanceAlong < minimumGap) continue;
                kept.Add(cuts[i]);
            }

            return kept;
        }

        private static int CompareSplits(JunctionSplit first, JunctionSplit second)
        {
            var compare = first.DistanceAlong.CompareTo(second.DistanceAlong);
            if (compare != 0) return compare;
            compare = first.Position.x.CompareTo(second.Position.x);
            return compare != 0 ? compare : first.Position.y.CompareTo(second.Position.y);
        }

        private static void EmitPieces(
            RoadPlan source,
            List<JunctionSplit> cuts,
            List<RoadPlan> output,
            TrafficLaneGraphSettings settings)
        {
            var points = source.Road.pointsXZ;
            var piece = new List<Vector2>(points.Count) { points[0] };
            var segment = 0;
            for (var c = 0; c < cuts.Count; c++)
            {
                for (; segment < cuts[c].SegmentIndex; segment++) piece.Add(points[segment + 1]);
                if (cuts[c].AfterFarVertex && segment < points.Count - 1)
                {
                    piece.Add(points[segment + 1]);
                    segment++;
                }

                AppendIfDistinct(piece, cuts[c].Position);
                AddPiece(source, piece, output, settings);
                piece = new List<Vector2>(4) { cuts[c].Position };
            }

            for (; segment < points.Count - 1; segment++) piece.Add(points[segment + 1]);
            AddPiece(source, piece, output, settings);
        }

        private static void AddPiece(
            RoadPlan source,
            List<Vector2> rawPoints,
            List<RoadPlan> output,
            TrafficLaneGraphSettings settings)
        {
            var points = new List<Vector2>(rawPoints.Count);
            for (var i = 0; i < rawPoints.Count; i++) AppendIfDistinct(points, rawPoints[i]);
            if (points.Count < 2) return;
            if (PolylineLength(points) < Mathf.Max(0.01f, settings.MinimumLaneLengthMeters)) return;

            output.Add(new RoadPlan
            {
                Road = new RoadPolyline
                {
                    id = source.Road.id,
                    roadClass = source.Road.roadClass,
                    widthMeters = source.Road.widthMeters,
                    preserveWorldPath = source.Road.preserveWorldPath,
                    curvedMarkers = source.Road.curvedMarkers,
                    isRegionalConnector = source.Road.isRegionalConnector,
                    isDirtTrack = source.Road.isDirtTrack,
                    pointsXZ = points
                },
                SourceIndex = source.SourceIndex,
                LaneWidthMeters = source.LaneWidthMeters
            });
        }

        private static void AppendIfDistinct(List<Vector2> points, Vector2 point)
        {
            if (points.Count > 0 && (points[^1] - point).sqrMagnitude < 1e-10f) return;
            points.Add(point);
        }

        private static float PolylineLength(IReadOnlyList<Vector2> points)
        {
            var total = 0f;
            for (var i = 1; i < points.Count; i++) total += Vector2.Distance(points[i - 1], points[i]);
            return total;
        }

        private static float DistanceSqToSegment(Vector2 point, SplitSegment segment, out float t)
        {
            var direction = segment.B - segment.A;
            var lengthSq = direction.sqrMagnitude;
            if (lengthSq < 1e-8f)
            {
                t = 0f;
                return (point - segment.A).sqrMagnitude;
            }

            t = Mathf.Clamp01(Vector2.Dot(point - segment.A, direction) / lengthSq);
            return (point - (segment.A + direction * t)).sqrMagnitude;
        }

        private static int Cell(float value) => Mathf.FloorToInt(value);

        private static long CellKey(int x, int z) => ((long)x << 32) | (uint)z;
    }
}
