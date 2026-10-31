using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>City-pass corridor path: A* over the planning grid, then smoothing and resampling.</summary>
    public static partial class CityPassCarver
    {
        private static CorridorInfo BuildCorridor(
            LandformField field,
            LandformProfile landforms,
            IWorldTerrainQuery terrainQuery,
            IReadOnlyList<WorldCitySite> sites,
            int indexA,
            int indexB,
            int linkIndex,
            int seed)
        {
            var siteA = sites[indexA];
            var siteB = sites[indexB];
            var info = new CorridorInfo { IndexA = indexA, IndexB = indexB };
            if (siteA == null || siteB == null)
            {
                info.Note = "missing-site";
                return info;
            }

            var anchorA = InterCityHighwayPlanner.ResolveSiteAnchor(
                siteA, siteB.CenterXZ, landforms, terrainQuery, 0);
            var anchorB = InterCityHighwayPlanner.ResolveSiteAnchor(
                siteB, siteA.CenterXZ, landforms, terrainQuery, 0);
            info.StraightMeters = Vector2.Distance(anchorA, anchorB);
            if (info.StraightMeters < 1f)
            {
                info.Note = "degenerate-link";
                return info;
            }

            var path = FindCorridorPath(field, anchorA, anchorB);
            if (path == null || path.Count < 2)
            {
                info.Note = "no-corridor-path";
                info.LengthMeters = info.StraightMeters;
                info.DetourRatio = 1f;
                return info;
            }

            // The A* grid is 45 m with 8-neighbour moves, so its raw path is a staircase: a 15 m resample of
            // it zig-zags across the corridor and the cross-section then steps the floor by several metres
            // (measured 18.8 deg in CityPassTests (a)). Simplify the staircase away, then Chaikin-smooth the
            // macro shape at the coarse scale (so a bend is gentler than the 60 m floor half-width) and
            // resample, so the design bed and the carve share one turn-limited centreline.
            path = PrepareCenterline(field, path, linkIndex, seed, out var stations);
            info.LengthMeters = stations[stations.Length - 1];

            var ground = new float[path.Count];
            for (var i = 0; i < path.Count; i++)
                ground[i] = LandformFieldSampling.SampleBilinear(field, path[i].x, path[i].y);

            var pinned = new bool[ground.Length];
            var pinHeights = new float[ground.Length];
            pinned[0] = true;
            pinHeights[0] = ground[0];
            pinned[ground.Length - 1] = true;
            pinHeights[ground.Length - 1] = ground[ground.Length - 1];

            // Cut cap effectively off: a pass IS a cut. Fill cap 0: passes never raise ground.
            var maxCut = Mathf.Max(2000f, field.CellSize * 150f);
            var envelope = HighwayProfileEnvelope.Solve(
                stations, ground, pinned, pinHeights, maxCut, 0f, landforms.PassDesignGradeDegrees);
            info.FloorGradeDegrees = MeasureProfile(envelope, stations);
            info.InfeasibleStations = CountNoCarve(envelope);
            info.MaxCutMeters = MeasureMaxDepth(ground, envelope.Profile);
            info.WallSlopeDegrees = landforms.PassWallSlopeDegrees;
            info.DetourRatio = info.StraightMeters > 0.01f ? info.LengthMeters / info.StraightMeters : 1f;
            if (info.DetourRatio > MaxDetourRatio)
            {
                info.Note = "detour-limit";
                return info;
            }

            if (info.MaxCutMeters < MinRemovalMeters)
            {
                info.Note = "already-within-grade";
                return info;
            }

            info.Stations = path.ToArray();
            info.Profile = envelope.Profile;
            info.NoCarve = envelope.NoCarve;
            info.Carved = true;
            return info;
        }

        private static List<Vector2> PrepareCenterline(
            LandformField field, List<Vector2> path, int linkIndex, int seed, out float[] stations)
        {
            path = SimplifyPath(path, Mathf.Max(60f, field.CellSize * 4f));
            SmoothPath(path, PathSmoothIterations);
            Resample(path, StationSpacingMeters, out stations, out var coarse);
            if (coarse.Count >= 2)
                path = coarse;
            if (!EnableNaturalShaping)
                return path;
            ApplyMeander(path, stations, linkIndex, seed);
            Resample(path, StationSpacingMeters, out stations, out coarse);
            return coarse;
        }

        private static float MeasureProfile(HighwayProfileEnvelope.Result envelope, float[] stations)
        {
            var floorGrade = 0f;
            for (var i = 1; i < envelope.Profile.Length; i++)
            {
                // A gorge (fill cap 0) is a no-carve span: the ground is kept there, so its jump at the span
                // boundary is not the design bed's grade. The span is reported via InfeasibleStations as a
                // viaduct candidate; the carved bed is measured only between no-carve runs.
                if (envelope.NoCarve[i] || envelope.NoCarve[i - 1])
                    continue;
                var ds = stations[i] - stations[i - 1];
                if (ds <= 0.01f)
                    continue;
                var grade = Mathf.Atan2(Mathf.Abs(envelope.Profile[i] - envelope.Profile[i - 1]), ds) *
                            Mathf.Rad2Deg;
                floorGrade = Mathf.Max(floorGrade, grade);
            }

            return floorGrade;
        }

        private static int CountNoCarve(HighwayProfileEnvelope.Result envelope)
        {
            var count = 0;
            for (var i = 0; i < envelope.NoCarve.Length; i++)
                if (envelope.NoCarve[i])
                    count++;
            return count;
        }

        private static float MeasureMaxDepth(float[] ground, float[] profile)
        {
            var maxDepth = 0f;
            for (var i = 0; i < ground.Length; i++)
                maxDepth = Mathf.Max(maxDepth, ground[i] - profile[i]);
            return maxDepth;
        }

        /// <summary>A* over the planning grid: length + slope^2, with no hard slope wall.</summary>
        private static List<Vector2> FindCorridorPath(LandformField field, Vector2 start, Vector2 end)
        {
            var step = Mathf.Max(2, Mathf.RoundToInt(45f / field.CellSize));
            var straight = Vector2.Distance(start, end);
            var margin = Mathf.Min(field.CellSize * 40f, straight * 0.35f + 400f);
            var minX = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(start.x, end.x) - margin - field.OriginXZ.x) /
                                                     field.CellSize), 0, field.Width - 1);
            var maxX = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(start.x, end.x) + margin - field.OriginXZ.x) /
                                                   field.CellSize), 0, field.Width - 1);
            var minZ = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(start.y, end.y) - margin - field.OriginXZ.y) /
                                                   field.CellSize), 0, field.Height - 1);
            var maxZ = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(start.y, end.y) + margin - field.OriginXZ.y) /
                                                   field.CellSize), 0, field.Height - 1);
            var nx = Mathf.Max(2, (maxX - minX) / step + 2);
            var nz = Mathf.Max(2, (maxZ - minZ) / step + 2);
            if (nx * nz > 250000)
                return null;

            var startNode = ToNode(start, field, minX, minZ, step, nx, nz);
            var endNode = ToNode(end, field, minX, minZ, step, nx, nz);
            var nodes = nx * nz;
            var cost = new float[nodes];
            var prev = new int[nodes];
            var closed = new bool[nodes];
            var open = new BinaryHeap(nodes);
            for (var i = 0; i < nodes; i++)
            {
                cost[i] = float.PositiveInfinity;
                prev[i] = -1;
            }

            cost[startNode] = 0f;
            open.Push(startNode, Heuristic(startNode, endNode, field, minX, minZ, step, nx));
            while (open.Count > 0)
            {
                var current = open.Pop();
                if (closed[current])
                    continue;
                closed[current] = true;
                if (current == endNode)
                    break;

                AccumulateNeighbours(current, nx, nz, cost, prev, closed, open, endNode,
                    field, minX, minZ, step, SlopeWeight);
            }

            if (float.IsPositiveInfinity(cost[endNode]))
                return null;

            var path = new List<Vector2>(64);
            for (var node = endNode; node >= 0; node = prev[node])
            {
                path.Add(NodeToWorld(node, field, minX, minZ, step, nx));
                if (node == startNode)
                    break;
            }

            path.Reverse();
            if (path.Count < 2)
                return null;
            path[0] = start;
            path[path.Count - 1] = end;
            return path;
        }

        private static void AccumulateNeighbours(
            int current, int nx, int nz, float[] cost, int[] prev, bool[] closed,
            BinaryHeap open, int endNode, LandformField field, int minX, int minZ, int step, float weight)
        {
            var cx = current % nx;
            var cz = current / nx;
            var here = NodeToWorld(current, field, minX, minZ, step, nx);
            var hereH = LandformFieldSampling.SampleBilinear(field, here.x, here.y);
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0)
                    continue;
                var x = cx + dx;
                var z = cz + dz;
                if (x < 0 || z < 0 || x >= nx || z >= nz)
                    continue;
                Relax(field, z * nx + x, current, here, hereH, cost, prev, closed, open, endNode,
                    minX, minZ, step, nx, weight);
            }
        }

        /// <summary>Relax one A* neighbour: length + slope^2, no hard slope wall.</summary>
        private static void Relax(
            LandformField field, int next, int current, Vector2 here, float hereH,
            float[] cost, int[] prev, bool[] closed, BinaryHeap open, int endNode,
            int minX, int minZ, int step, int nx, float weight)
        {
            if (closed[next])
                return;
            var there = NodeToWorld(next, field, minX, minZ, step, nx);
            var run = Vector2.Distance(here, there);
            if (run < 0.01f)
                return;
            var thereH = LandformFieldSampling.SampleBilinear(field, there.x, there.y);
            var slope = (thereH - hereH) / run;
            var candidate = cost[current] + run * (1f + weight * slope * slope);
            if (candidate >= cost[next])
                return;
            cost[next] = candidate;
            prev[next] = current;
            open.Push(next, candidate + Heuristic(next, endNode, field, minX, minZ, step, nx));
        }

        private static float Heuristic(int node, int endNode, LandformField field, int minX, int minZ,
            int step, int nx)
        {
            var a = NodeToWorld(node, field, minX, minZ, step, nx);
            var b = NodeToWorld(endNode, field, minX, minZ, step, nx);
            return Vector2.Distance(a, b);
        }

        private static int ToNode(Vector2 world, LandformField field, int minX, int minZ, int step,
            int nx, int nz)
        {
            var x = Mathf.RoundToInt((world.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.RoundToInt((world.y - field.OriginXZ.y) / field.CellSize);
            var gx = Mathf.Clamp((x - minX) / step, 0, nx - 1);
            var gz = Mathf.Clamp((z - minZ) / step, 0, nz - 1);
            return gz * nx + gx;
        }

        private static Vector2 NodeToWorld(int node, LandformField field, int minX, int minZ, int step,
            int nx)
        {
            var gx = node % nx;
            var gz = node / nx;
            return field.OriginXZ + new Vector2((minX + gx * step + 0.5f) * field.CellSize,
                (minZ + gz * step + 0.5f) * field.CellSize);
        }

        /// <summary>
        ///     Douglas–Peucker: drop grid-staircase vertices that lie within <paramref name="tolerance" /> of the
        ///     chord. A genuine terrain detour is much wider than the 45 m A* step, so this removes the
        ///     staircase without cutting the detour.
        /// </summary>
        private static List<Vector2> SimplifyPath(List<Vector2> points, float tolerance)
        {
            if (points == null || points.Count < 3)
                return points;
            var keep = new bool[points.Count];
            keep[0] = true;
            keep[points.Count - 1] = true;
            var stack = new Stack<int>();
            stack.Push(0);
            stack.Push(points.Count - 1);
            var toleranceSquared = tolerance * tolerance;
            while (stack.Count > 0)
            {
                var last = stack.Pop();
                var first = stack.Pop();
                var best = -1;
                var bestDistance = toleranceSquared;
                for (var i = first + 1; i < last; i++)
                {
                    var distance = DistanceToSegmentSquared(points[i], points[first], points[last]);
                    if (distance <= bestDistance)
                        continue;
                    bestDistance = distance;
                    best = i;
                }

                if (best < 0)
                    continue;
                keep[best] = true;
                stack.Push(first);
                stack.Push(best);
                stack.Push(best);
                stack.Push(last);
            }

            var simplified = new List<Vector2>(points.Count);
            for (var i = 0; i < points.Count; i++)
                if (keep[i])
                    simplified.Add(points[i]);
            return simplified.Count >= 2 ? simplified : points;
        }

        private static float DistanceToSegmentSquared(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSquared = ab.sqrMagnitude;
            if (lengthSquared < 1e-6f)
                return (point - a).sqrMagnitude;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSquared);
            return (point - (a + ab * t)).sqrMagnitude;
        }

        /// <summary>Chaikin corner-cutting: endpoints fixed, each segment replaced by its 1/4 and 3/4 points.</summary>
        private static void SmoothPath(List<Vector2> path, int iterations)
        {
            if (path == null || path.Count < 3 || iterations <= 0)
                return;
            var current = path;
            for (var iteration = 0; iteration < iterations; iteration++)
            {
                var next = new List<Vector2>(current.Count * 2)
                {
                    current[0]
                };
                for (var i = 0; i < current.Count - 1; i++)
                {
                    var a = current[i];
                    var b = current[i + 1];
                    next.Add(Vector2.Lerp(a, b, 0.25f));
                    next.Add(Vector2.Lerp(a, b, 0.75f));
                }

                next.Add(current[current.Count - 1]);
                current = next;
            }

            path.Clear();
            path.AddRange(current);
        }

        /// <summary>
        ///     Resample a polyline at a fixed GLOBAL station spacing (endpoints preserved). The remainder is
        ///     carried across vertices: smoothing produces many sub-metre segments, and a per-segment restart
        ///     would add no station at all once every segment is shorter than the spacing.
        /// </summary>
        private static void Resample(List<Vector2> points, float spacing,
            out float[] stations, out List<Vector2> resampled)
        {
            resampled = new List<Vector2>(points.Count * 2);
            var stationList = new List<float>(points.Count * 2);
            resampled.Add(points[0]);
            stationList.Add(0f);
            var walked = 0f;
            var nextStation = spacing;
            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var segment = Vector2.Distance(a, b);
                if (segment < 1e-4f)
                {
                    walked += segment;
                    continue;
                }
                var intoSegment = nextStation - walked;
                while (intoSegment <= segment + 1e-4f)
                {
                    var t = Mathf.Clamp01(intoSegment / segment);
                    resampled.Add(Vector2.Lerp(a, b, t));
                    stationList.Add(nextStation);
                    nextStation += spacing;
                    intoSegment += spacing;
                }

                walked += segment;
            }

            if (stationList[stationList.Count - 1] < walked - 1e-3f)
            {
                resampled.Add(points[points.Count - 1]);
                stationList.Add(walked);
            }
            else
            {
                resampled[resampled.Count - 1] = points[points.Count - 1];
            }

            stations = stationList.ToArray();
        }

        /// <summary>W2 only: low-frequency, seed-stable lateral meander (bounded by ±40 m).</summary>
        private static void ApplyMeander(List<Vector2> path, float[] stations, int linkIndex, int seed)
        {
            if (path.Count < 3 || stations.Length != path.Count)
                return;
            var randomness = ((seed * 73856093) ^ (linkIndex * 19349663)) & 0xffff;
            var phase = randomness / 65535f * Mathf.PI * 2f;
            for (var i = 1; i < path.Count - 1; i++)
            {
                var dir = path[i + 1] - path[i - 1];
                if (dir.sqrMagnitude < 0.0001f)
                    continue;
                dir.Normalize();
                var normal = new Vector2(-dir.y, dir.x);
                var offset = MeanderAmplitudeMeters *
                             Mathf.Sin(stations[i] / MeanderWavelengthMeters * Mathf.PI * 2f + phase);
                path[i] += normal * offset;
            }
        }
    }
}
