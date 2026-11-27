using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Terrain-cost A* used to reroute world-map road polylines through valleys.
    /// </summary>
    public static partial class TerrainRoadPathfinder
    {
        private static float[] _reuseGScore;
        private static int[] _reuseCameFrom;
        private static bool[] _reuseClosed;
        private static int[] _reuseStamp;
        private static int _reuseGeneration;
        private static int _reuseCapacity;

        /// <summary>
        ///     Diagnostic counter, never read by product logic: A* attempts answered "unreachable" by
        ///     <see cref="ComponentPrecheck" /> instead of by expanding a search that cannot succeed.
        /// </summary>
        public static long ComponentSkipCount;

        private static readonly (int dx, int dz, float step)[] Neighbors =
        {
            (1, 0, 1f), (-1, 0, 1f), (0, 1, 1f), (0, -1, 1f),
            (1, 1, 1.4142135f), (-1, 1, 1.4142135f), (1, -1, 1.4142135f), (-1, -1, 1.4142135f)
        };

        public static List<Vector2> RouteThroughWaypoints(
            TerrainRoadCostField field,
            IReadOnlyList<Vector2> waypoints,
            RoadClass roadClass,
            RoadNetworkSettings settings)
        {
            if (field == null || !field.IsValid || waypoints == null || waypoints.Count < 2 || settings == null)
                return null;

            var result = new List<Vector2>(waypoints.Count * 8);
            var minHop = Mathf.Max(field.CellSize * 2f, settings.pathfindingMinSegmentMeters);

            for (var i = 0; i < waypoints.Count - 1; i++)
            {
                var start = waypoints[i];
                var end = waypoints[i + 1];
                List<Vector2> segment;

                if (Vector2.Distance(start, end) <= minHop)
                    segment = new List<Vector2> { start, end };
                else
                    segment = FindPath(field, start, end, roadClass, settings);

                if (segment == null || segment.Count < 2)
                {
                    if (settings.fallbackToStraightPathWhenPathfindingFails)
                        segment = new List<Vector2> { start, end };
                    else
                        continue;
                }

                AppendSegment(result, segment);
            }

            if (result.Count < 2)
                return null;

            if (settings.removePathfindingLoops)
                result = RemoveSelfIntersectionLoops(result);

            return PostProcessPath(result, settings);
        }

        public static List<Vector2> PostProcessPath(List<Vector2> path, RoadNetworkSettings settings)
        {
            if (path == null || path.Count < 2 || settings == null)
                return path;

            var processed = SimplifyCollinear(path, 1f);
            if (settings.simplifySharpTurnsAfterPathfinding)
                processed = RemoveSharpTurns(processed, settings.maxPathTurnAngleDegrees);

            return processed.Count >= 2 ? processed : path;
        }

        public static List<Vector2> FindPath(
            TerrainRoadCostField field,
            Vector2 startXZ,
            Vector2 endXZ,
            RoadClass roadClass,
            RoadNetworkSettings settings)
        {
            return FindPath(field, startXZ, endXZ, roadClass, settings, pinEndpoints: false);
        }

        /// <summary>
        ///     When <paramref name="pinEndpoints"/> is true, start/end are not relocated by
        ///     exterior snap; caller must ensure endpoint cells are traversable (e.g. pin cells).
        /// </summary>
        public static List<Vector2> FindPath(
            TerrainRoadCostField field,
            Vector2 startXZ,
            Vector2 endXZ,
            RoadClass roadClass,
            RoadNetworkSettings settings,
            bool pinEndpoints)
        {
            return FindPath(field, startXZ, endXZ, roadClass, settings, pinEndpoints,
                skipSplitWhenExhausted: false);
        }

        /// <summary>
        ///     <paramref name="skipSplitWhenExhausted"/> lets a caller whose direct A* exhausted
        ///     every reachable cell skip the midpoint re-search: a concatenated path through a
        ///     midpoint cannot exist when no path exists from start to end. Callers that do not
        ///     opt in keep the historical recursive-split behaviour.
        /// </summary>
        internal static List<Vector2> FindPath(
            TerrainRoadCostField field,
            Vector2 startXZ,
            Vector2 endXZ,
            RoadClass roadClass,
            RoadNetworkSettings settings,
            bool pinEndpoints,
            bool skipSplitWhenExhausted)
        {
            if (field == null || !field.IsValid || settings == null) return null;

            var maxSlopeDegrees = ResolveMaxSlopeDegrees(settings, roadClass);
            var maxSlopeRatio = maxSlopeDegrees > 0f ? Mathf.Tan(maxSlopeDegrees * Mathf.Deg2Rad) : float.MaxValue;

            var pinnedStart = startXZ;
            var pinnedEnd = endXZ;

            if (!TrySnapEndpoints(field, maxSlopeRatio, roadClass, pinEndpoints, ref startXZ, ref endXZ))
                return null;

            if (!TryResolveEndpoints(field, startXZ, endXZ, roadClass,
                    out var startX, out var startZ, out var endX, out var endZ))
                return null;

            if (startX == endX && startZ == endZ)
                return new List<Vector2> { pinEndpoints ? pinnedStart : startXZ, pinEndpoints ? pinnedEnd : endXZ };

            var path = FindPathWithRecursiveSplit(
                field, startXZ, endXZ, roadClass, settings, 0, pinEndpoints, skipSplitWhenExhausted);
            if (path == null || path.Count < 2)
                return null;

            if (pinEndpoints)
                EnforcePinnedEnds(path, pinnedStart, pinnedEnd);
            return path;
        }

        private static bool TrySnapEndpoints(TerrainRoadCostField field, float maxSlopeRatio,
            RoadClass roadClass, bool pinEndpoints, ref Vector2 startXZ, ref Vector2 endXZ)
        {
            if (pinEndpoints) return true;
            return TrySnapEndpointToTraversable(field, ref startXZ, maxSlopeRatio, roadClass) &&
                   TrySnapEndpointToTraversable(field, ref endXZ, maxSlopeRatio, roadClass);
        }

        private static bool TryResolveEndpoints(
            TerrainRoadCostField field,
            Vector2 startXZ,
            Vector2 endXZ,
            RoadClass roadClass,
            out int startX,
            out int startZ,
            out int endX,
            out int endZ)
        {
            endX = 0;
            endZ = 0;
            if (!field.TryWorldToCell(startXZ, out startX, out startZ))
                return false;
            if (!field.TryWorldToCell(endXZ, out endX, out endZ))
                return false;
            if (!field.IsTraversable(startX, startZ) || !field.IsTraversable(endX, endZ))
                return false;
            return roadClass == RoadClass.Highway ||
                   (!field.IsBridgeOnly(startX, startZ) && !field.IsBridgeOnly(endX, endZ));
        }

        private static List<Vector2> SkipUnreachable()
        {
            ComponentSkipCount++;
            return null;
        }

        public static void EnforcePinnedEnds(List<Vector2> path, Vector2 startXZ, Vector2 endXZ)
        {
            if (path == null || path.Count < 2)
                return;
            path[0] = startXZ;
            path[^1] = endXZ;
        }

        private static List<Vector2> FindPathWithRecursiveSplit(
            TerrainRoadCostField field,
            Vector2 startXZ,
            Vector2 endXZ,
            RoadClass roadClass,
            RoadNetworkSettings settings,
            int depth,
            bool pinEndpoints,
            bool skipSplitWhenExhausted)
        {
            var maxSlopeDegrees = ResolveMaxSlopeDegrees(settings, roadClass);
            var maxSlopeRatio = maxSlopeDegrees > 0f ? Mathf.Tan(maxSlopeDegrees * Mathf.Deg2Rad) : float.MaxValue;

            // The split can only fail when start and goal sit in regions the search's admissibility rules
            // cannot connect; the label answers that in O(1) and returns the same null the direct A*
            // would, without touching the search buffers. Pinned-endpoint relaxations are modelled by
            // the pre-check itself, so this only skips a provably unreachable pair.
            bool directExhausted;
            List<Vector2> direct;
            if (ComponentPrecheck.ProvablyUnreachable(field, maxSlopeRatio, startXZ, endXZ))
            {
                direct = SkipUnreachable();
                directExhausted = true;
            }
            else
            {
                direct = FindPathInternal(field, startXZ, endXZ, roadClass, settings, out directExhausted);
            }
            if (direct != null)
                return direct;
            if (depth >= 2)
                return direct;
            if (skipSplitWhenExhausted && directExhausted)
                return direct;

            var mid = Vector2.Lerp(startXZ, endXZ, 0.5f);
            if (!TrySnapEndpointToTraversable(field, ref mid, maxSlopeRatio, roadClass))
                return null;

            var first = FindPathWithRecursiveSplit(
                field, startXZ, mid, roadClass, settings, depth + 1, pinEndpoints, skipSplitWhenExhausted);
            var second = FindPathWithRecursiveSplit(
                field, mid, endXZ, roadClass, settings, depth + 1, pinEndpoints, skipSplitWhenExhausted);
            if (first == null || second == null)
                return null;

            var merged = new List<Vector2>(first.Count + second.Count);
            AppendSegment(merged, first);
            AppendSegment(merged, second);
            return merged.Count >= 2 ? merged : null;
        }

        private static bool TrySnapEndpointToTraversable(
            TerrainRoadCostField field,
            ref Vector2 worldXZ,
            float maxSlopeRatio,
            RoadClass roadClass)
        {
            if (field.TryWorldToCell(worldXZ, out var x, out var z) && field.IsTraversable(x, z) &&
                (roadClass == RoadClass.Highway || !field.IsBridgeOnly(x, z)))
            {
                if (field.GetSlopeRatio(x, z) <= maxSlopeRatio)
                    return true;
            }

            var bestScore = float.MaxValue;
            var bestWorld = worldXZ;
            var found = false;
            const int searchRadius = 10;

            if (!field.TryWorldToCell(worldXZ, out var centerX, out var centerZ))
                return false;

            for (var dz = -searchRadius; dz <= searchRadius; dz++)
            {
                for (var dx = -searchRadius; dx <= searchRadius; dx++)
                {
                    var cx = centerX + dx;
                    var cz = centerZ + dz;
                    if (!field.IsTraversable(cx, cz)) continue;
                    if (roadClass != RoadClass.Highway && field.IsBridgeOnly(cx, cz)) continue;

                    var slope = field.GetSlopeRatio(cx, cz);
                    if (slope > maxSlopeRatio) continue;

                    var cellWorld = field.CellCenterWorld(cx, cz);
                    var dist = Vector2.Distance(cellWorld, worldXZ);
                    var score = dist + slope * 25f;
                    if (score >= bestScore) continue;

                    bestScore = score;
                    bestWorld = cellWorld;
                    found = true;
                }
            }

            if (!found) return false;

            worldXZ = bestWorld;
            return true;
        }

        private static List<Vector2> FindPathInternal(
            TerrainRoadCostField field,
            Vector2 startXZ,
            Vector2 endXZ,
            RoadClass roadClass,
            RoadNetworkSettings settings,
            out bool exhausted)
        {
            exhausted = false;
            if (!TryResolveEndpoints(field, startXZ, endXZ, roadClass,
                    out var startX, out var startZ, out var endX, out var endZ))
                return null;

            if (startX == endX && startZ == endZ)
                return new List<Vector2> { startXZ, endXZ };

            var maxSlopeDegrees = ResolveMaxSlopeDegrees(settings, roadClass);
            var maxSlopeRatio = maxSlopeDegrees > 0f ? Mathf.Tan(maxSlopeDegrees * Mathf.Deg2Rad) : float.MaxValue;
            field.ComputeHeightRange(out var minHeight, out var maxHeight);
            var heightRange = Mathf.Max(0.01f, maxHeight - minHeight);

            var cellCount = field.Width * field.Height;
            EnsurePathBuffers(cellCount);
            var gScore = _reuseGScore;
            var cameFrom = _reuseCameFrom;
            var closed = _reuseClosed;
            var stamp = _reuseStamp;
            var generation = ++_reuseGeneration;

            var startIndex = field.ToIndex(startX, startZ);
            var goalIndex = field.ToIndex(endX, endZ);
            stamp[startIndex] = generation;
            gScore[startIndex] = 0f;
            cameFrom[startIndex] = -1;
            closed[startIndex] = false;

            var open = new MinHeap(cellCount / 8 + 8);
            open.Push(startIndex, Heuristic(field, startX, startZ, endX, endZ));

            var expanded = 0;
            var maxExpanded = Mathf.Max(256, settings.pathfindingMaxExpandedNodes);
            var hitLimit = false;

            void RelaxNeighbors(int current, int cx, int cz)
            {
                for (var n = 0; n < Neighbors.Length; n++)
                {
                    var nx = cx + Neighbors[n].dx;
                    var nz = cz + Neighbors[n].dz;
                    if (!field.IsTraversable(nx, nz)) continue;
                    if (roadClass != RoadClass.Highway && field.IsBridgeOnly(nx, nz)) continue;

                    var neighbor = field.ToIndex(nx, nz);
                    if (stamp[neighbor] == generation && closed[neighbor]) continue;

                    var moveCost = field.GetTraversalCost(
                        cx, cz, nx, nz,
                        maxSlopeRatio,
                        settings.slopeCostWeight,
                        settings.elevationCostWeight,
                        settings.mountainProximityCostWeight,
                        minHeight,
                        heightRange,
                        roadClass);

                    if (float.IsPositiveInfinity(moveCost)) continue;

                    moveCost += HighwayGradePenalty(field, cx, cz, nx, nz, roadClass);
                    var tentativeG = gScore[current] + moveCost;
                    if (stamp[neighbor] == generation && tentativeG >= gScore[neighbor]) continue;

                    if (stamp[neighbor] != generation)
                    {
                        stamp[neighbor] = generation;
                        closed[neighbor] = false;
                    }

                    cameFrom[neighbor] = current;
                    gScore[neighbor] = tentativeG;
                    open.Push(neighbor, tentativeG + Heuristic(field, nx, nz, endX, endZ));
                }
            }

            while (open.Count > 0)
            {
                var current = open.Pop();
                if (closed[current]) continue;

                if (current == goalIndex)
                    return ReconstructPath(field, cameFrom, current, startXZ, endXZ);

                closed[current] = true;
                expanded++;
                if (expanded > maxExpanded)
                {
                    hitLimit = true;
                    break;
                }

                var cx = current % field.Width;
                var cz = current / field.Width;
                RelaxNeighbors(current, cx, cz);
            }

            exhausted = !hitLimit;
            return null;
        }

        private static List<Vector2> RemoveSharpTurns(IReadOnlyList<Vector2> path, float maxTurnAngleDegrees)
        {
            if (path == null || path.Count < 3) return path == null ? null : new List<Vector2>(path);

            var minTurnDot = Mathf.Cos(Mathf.Clamp(maxTurnAngleDegrees, 90f, 175f) * Mathf.Deg2Rad);
            var simplified = new List<Vector2>(path.Count) { path[0] };

            for (var i = 1; i < path.Count - 1; i++)
            {
                var prev = simplified[simplified.Count - 1] - path[i];
                var next = path[i + 1] - path[i];
                if (prev.sqrMagnitude < 0.01f || next.sqrMagnitude < 0.01f)
                    continue;

                prev.Normalize();
                next.Normalize();
                if (Vector2.Dot(prev, next) < minTurnDot)
                    continue;

                simplified.Add(path[i]);
            }

            simplified.Add(path[path.Count - 1]);
            return simplified;
        }

        private static void EnsurePathBuffers(int cellCount)
        {
            if (_reuseCapacity >= cellCount &&
                _reuseGScore != null &&
                _reuseCameFrom != null &&
                _reuseClosed != null &&
                _reuseStamp != null)
                return;

            _reuseCapacity = cellCount;
            _reuseGScore = new float[cellCount];
            _reuseCameFrom = new int[cellCount];
            _reuseClosed = new bool[cellCount];
            _reuseStamp = new int[cellCount];
        }
        private static List<Vector2> ReconstructPath(
            TerrainRoadCostField field,
            int[] cameFrom,
            int goalIndex,
            Vector2 exactStart,
            Vector2 exactEnd)
        {
            var cells = new List<int>(64);
            var current = goalIndex;
            while (current >= 0)
            {
                cells.Add(current);
                current = cameFrom[current];
            }

            cells.Reverse();

            var path = new List<Vector2>(cells.Count + 2) { exactStart };
            for (var i = 1; i < cells.Count - 1; i++)
            {
                var idx = cells[i];
                var x = idx % field.Width;
                var z = idx / field.Width;
                path.Add(field.CellCenterWorld(x, z));
            }

            path.Add(exactEnd);
            return SimplifyCollinear(path, 0.5f);
        }

        private static void AppendSegment(List<Vector2> output, List<Vector2> segment)
        {
            if (segment == null || segment.Count == 0) return;

            if (output.Count == 0)
            {
                output.AddRange(segment);
                return;
            }

            var startIndex = 0;
            if ((segment[0] - output[output.Count - 1]).sqrMagnitude <= 0.25f)
                startIndex = 1;

            for (var i = startIndex; i < segment.Count; i++)
                output.Add(segment[i]);
        }

    }
}
