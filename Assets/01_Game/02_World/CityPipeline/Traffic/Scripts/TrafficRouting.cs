using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Tuning for <see cref="TrafficRouting" />. The search is bounded by
    ///     <see cref="MaxExpandedNodes" /> so a pathological graph can never wedge the frame that asked
    ///     for a route; the caller gets <c>false</c> instead of a partial path.
    /// </summary>
    public sealed class TrafficRoutingSettings
    {
        /// <summary>Maximum lane nodes A* may pop before the search gives up and returns false.</summary>
        public int MaxExpandedNodes = 4096;

        /// <summary>A successor further than this from the lane end is not a joinable continuation.</summary>
        public float MaximumConnectorGapMeters = 1.5f;

        /// <summary>Fixed cost added per junction crossed when converting a route to travel seconds.</summary>
        public float JunctionPenaltySeconds = 1.5f;

        /// <summary>Speed used by <see cref="TrafficRouting.EstimateTravelSeconds" /> when cruise is invalid.</summary>
        public float MinimumCruiseSpeedMetersPerSecond = 0.1f;
    }

    /// <summary>
    ///     A reusable, preallocated lane route: the lane ids in travel order plus the arc positions the
    ///     vehicle enters and leaves the first/last lane at. One instance per directed car or per query
    ///     scratch, so a warm route search never allocates.
    /// </summary>
    public sealed class TrafficRoute
    {
        private readonly List<int> _laneIds;

        public TrafficRoute(int capacity = 64)
        {
            _laneIds = new List<int>(Mathf.Max(1, capacity));
        }

        /// <summary>Lane ids in travel order. Never null; empty before a successful search.</summary>
        public IReadOnlyList<int> LaneIds => _laneIds;

        public int Count => _laneIds.Count;
        public bool IsEmpty => _laneIds.Count == 0;

        /// <summary>Arc position on the first lane where the route starts.</summary>
        public float StartDistanceAlong { get; internal set; }

        /// <summary>Arc position on the last lane where the route ends.</summary>
        public float EndDistanceAlong { get; internal set; }

        /// <summary>Total driveable length of the route, including connector gaps.</summary>
        public float LengthMeters { get; internal set; }

        public int StartLaneId => _laneIds.Count > 0 ? _laneIds[0] : -1;
        public int EndLaneId => _laneIds.Count > 0 ? _laneIds[_laneIds.Count - 1] : -1;

        public int LaneIdAt(int index)
        {
            if (index < 0 || index >= _laneIds.Count) return -1;
            return _laneIds[index];
        }

        /// <summary>Empties the route but keeps the lane-id capacity.</summary>
        public void Clear()
        {
            _laneIds.Clear();
            StartDistanceAlong = 0f;
            EndDistanceAlong = 0f;
            LengthMeters = 0f;
        }

        internal void Append(int laneId)
        {
            _laneIds.Add(laneId);
        }

        internal void ReverseLaneOrder()
        {
            _laneIds.Reverse();
        }

        /// <summary>Drops the last lane; used when the goal lane is a junction connector the car must not park in.</summary>
        internal void RemoveLastLane()
        {
            if (_laneIds.Count > 0) _laneIds.RemoveAt(_laneIds.Count - 1);
        }

        /// <summary>Copies another route's lane ids; the caller still owns both containers.</summary>
        public void CopyFrom(TrafficRoute other)
        {
            _laneIds.Clear();
            if (other == null) return;

            for (var i = 0; i < other.Count; i++) _laneIds.Add(other.LaneIdAt(i));
            StartDistanceAlong = other.StartDistanceAlong;
            EndDistanceAlong = other.EndDistanceAlong;
            LengthMeters = other.LengthMeters;
        }
    }

    /// <summary>
    ///     A* over the lane graph: lanes are nodes, a legal successor is an edge, and cost is arc length
    ///     (lane remainder + connector gap). The heuristic is the straight-line distance to the goal point,
    ///     which never overestimates a driveable path, so the first goal pop is optimal.
    /// </summary>
    /// <remarks>
    ///     Search scratch (scores, came-from, closed set, binary heap) is cached statically and sized to
    ///     the lane count, so no allocation happens after warm-up on the same graph. The cache is rebuilt
    ///     only when the graph instance or its lane count changes.
    /// </remarks>
    public static class TrafficRouting
    {
        /// <summary>Default per-junction travel-time penalty, in seconds.</summary>
        public const float DefaultJunctionPenaltySeconds = 1.5f;

        /// <summary>
        ///     Lane nodes popped by the most recent search. Exposed so a probe can show the real city's
        ///     typical search size against the <see cref="TrafficRoutingSettings.MaxExpandedNodes" /> budget.
        /// </summary>
        public static int LastExpandedNodes { get; private set; }

        /// <summary>True when the last search stopped because it hit the node budget.</summary>
        public static bool LastSearchHitBudget { get; private set; }

        private static TrafficRoutingSettings _defaultSettings;
        private static TrafficLaneGraph _cachedGraph;
        private static int _capacity;
        private static int _stamp = 1;

        private static float[] _gScore;
        private static int[] _gStamp;
        private static int[] _cameFrom;
        private static int[] _entryAlong;
        private static int[] _closedStamp;

        // Binary min-heap of (lane, f) key pairs; stale duplicate entries are skipped on pop.
        private static int[] _heapLane;
        private static float[] _heapKey;
        private static int _heapCount;

        private static TrafficRoutingSettings DefaultSettings =>
            _defaultSettings ??= new TrafficRoutingSettings();

        /// <summary>Finds a route from the nearest lane to <paramref name="from" /> to the nearest lane to <paramref name="to" />.</summary>
        public static bool TryFindRoute(TrafficLaneGraph graph, Vector3 from, Vector3 to, TrafficRoute route)
        {
            return TryFindRoute(graph, from, to, route, DefaultSettings);
        }

        /// <summary>As <see cref="TryFindRoute(TrafficLaneGraph,Vector3,Vector3,TrafficRoute)" /> with explicit bounds.</summary>
        public static bool TryFindRoute(TrafficLaneGraph graph, Vector3 from, Vector3 to, TrafficRoute route,
            TrafficRoutingSettings settings)
        {
            if (route == null) return false;
            route.Clear();
            LastExpandedNodes = 0;
            LastSearchHitBudget = false;
            if (graph == null || graph.IsEmpty) return false;

            if (!graph.TryGetNearestLane(from, out var startLane, out var startAlong)) return false;
            if (!graph.TryGetNearestLane(to, out var goalLane, out var goalAlong)) return false;

            // A goal behind the start on the same lane is not driveable: a car cannot reverse along it.
            if (startLane == goalLane)
            {
                if (goalAlong + 0.001f < startAlong) return false;
                route.Append(startLane);
                route.StartDistanceAlong = startAlong;
                route.EndDistanceAlong = goalAlong;
                route.LengthMeters = goalAlong - startAlong;
                return true;
            }

            EnsureScratch(graph);
            var limits = settings ?? DefaultSettings;
            var goalPoint = graph.Lanes[goalLane].SamplePosition(goalAlong);
            var maxGap = Mathf.Max(0f, limits.MaximumConnectorGapMeters);
            var maxExpanded = Mathf.Max(1, limits.MaxExpandedNodes);

            NextStamp();
            _gStamp[startLane] = _stamp;
            _gScore[startLane] = 0f;
            _entryAlong[startLane] = Mathf.Clamp(Mathf.RoundToInt(startAlong * 1000f), 0, int.MaxValue);
            _cameFrom[startLane] = -1;

            _heapCount = 0;
            Push(startLane, HeuristicAt(graph, startLane, startAlong, goalPoint));

            var expanded = 0;
            while (_heapCount > 0)
            {
                var laneId = PopLane(out _);
                if (_closedStamp[laneId] == _stamp) continue;
                _closedStamp[laneId] = _stamp;
                expanded++;
                LastExpandedNodes = expanded;
                if (expanded > maxExpanded)
                {
                    LastSearchHitBudget = true;
                    return false;
                }

                var lane = graph.Lanes[laneId];
                var g = _gScore[laneId];
                if (laneId == goalLane)
                {
                    BuildRoute(graph, route, goalLane, startLane, startAlong, goalAlong);
                    return true;
                }

                var entry = EntryAlong(laneId);
                var remaining = Mathf.Max(0f, lane.Length - entry);
                var successors = lane.Successors;
                for (var i = 0; i < successors.Count; i++)
                {
                    var next = successors[i].LaneId;
                    if (!graph.IsValidLane(next)) continue;
                    if (_closedStamp[next] == _stamp) continue;

                    var gap = TrafficSuccessorPolicy.ConnectorGapMeters(graph, laneId, next);
                    if (gap > maxGap) continue;

                    var tentative = g + remaining + gap;
                    if (_gStamp[next] == _stamp && tentative >= _gScore[next] - 0.0001f) continue;

                    _gStamp[next] = _stamp;
                    _gScore[next] = tentative;
                    _cameFrom[next] = laneId;
                    _entryAlong[next] = 0;
                    Push(next, tentative + Heuristic(graph, next, goalPoint));
                }
            }

            return false;
        }

        /// <summary>
        ///     Travel seconds for a route: length at cruise speed plus one fixed penalty per junction
        ///     crossed. Returns 0 for an empty route.
        /// </summary>
        public static float EstimateTravelSeconds(TrafficRoute route, float cruiseSpeedMetersPerSecond)
        {
            return EstimateTravelSeconds(route, cruiseSpeedMetersPerSecond, DefaultSettings);
        }

        /// <summary>As <see cref="EstimateTravelSeconds(TrafficRoute,float)" /> with a tunable junction penalty.</summary>
        public static float EstimateTravelSeconds(TrafficRoute route, float cruiseSpeedMetersPerSecond,
            TrafficRoutingSettings settings)
        {
            if (route == null || route.Count == 0) return 0f;

            var limits = settings ?? DefaultSettings;
            var cruise = Mathf.Max(limits.MinimumCruiseSpeedMetersPerSecond, cruiseSpeedMetersPerSecond);
            var junctions = Mathf.Max(0, route.Count - 1);
            return Mathf.Max(0f, route.LengthMeters) / cruise + junctions * limits.JunctionPenaltySeconds;
        }

        /// <summary>
        ///     Route length in metres, or -1 when no route exists inside the search budget. Uses
        ///     <paramref name="scratch" /> for the route so a repeated query allocates nothing.
        /// </summary>
        public static float RouteLengthMeters(TrafficLaneGraph graph, Vector3 from, Vector3 to,
            TrafficRoute scratch)
        {
            return RouteLengthMeters(graph, from, to, scratch, DefaultSettings);
        }

        /// <summary>As <see cref="RouteLengthMeters(TrafficLaneGraph,Vector3,Vector3,TrafficRoute)" /> with explicit bounds.</summary>
        public static float RouteLengthMeters(TrafficLaneGraph graph, Vector3 from, Vector3 to,
            TrafficRoute scratch, TrafficRoutingSettings settings)
        {
            if (scratch == null) return -1f;
            return TryFindRoute(graph, from, to, scratch, settings) ? scratch.LengthMeters : -1f;
        }

        private static void BuildRoute(TrafficLaneGraph graph, TrafficRoute route, int goalLane, int startLane,
            float startAlong, float goalAlong)
        {
            // Reconstruct goal -> start, then flip in place; the lane-id list is preallocated.
            var laneId = goalLane;
            var guard = 0;
            while (laneId >= 0 && guard++ <= graph.LaneCount)
            {
                route.Append(laneId);
                if (laneId == startLane) break;
                laneId = _cameFrom[laneId];
            }

            route.ReverseLaneOrder();
            route.StartDistanceAlong = startAlong;
            route.EndDistanceAlong = goalAlong;
            route.LengthMeters = _gScore[goalLane] + goalAlong;
        }

        private static float Heuristic(TrafficLaneGraph graph, int laneId, Vector3 goalPoint)
        {
            return HeuristicAt(graph, laneId, 0f, goalPoint);
        }

        /// <summary>
        ///     Straight-line distance from the point the search stands at on <paramref name="laneId" /> to
        ///     the goal. Using the entry position (not always the lane start) keeps the start node's
        ///     heuristic admissible when the query begins mid-lane.
        /// </summary>
        private static float HeuristicAt(TrafficLaneGraph graph, int laneId, float entryAlong,
            Vector3 goalPoint)
        {
            var lane = graph.Lanes[laneId];
            if (lane.Points.Length == 0) return 0f;
            var point = entryAlong > 0f ? lane.SamplePosition(entryAlong) : lane.Points[0];
            return TrafficSpawnPolicy.HorizontalDistance(point, goalPoint);
        }

        private static float EntryAlong(int laneId)
        {
            return _entryAlong[laneId] / 1000f;
        }

        private static void EnsureScratch(TrafficLaneGraph graph)
        {
            if (_cachedGraph == graph && _capacity >= graph.LaneCount + 1 && _gScore != null) return;

            _cachedGraph = graph;
            _capacity = Mathf.Max(8, graph.LaneCount + 1);
            _gScore = new float[_capacity];
            _gStamp = new int[_capacity];
            _cameFrom = new int[_capacity];
            _entryAlong = new int[_capacity];
            _closedStamp = new int[_capacity];

            // One entry per lane plus every successor edge; A* may push a lane once per improved edge.
            var edgeCount = 0;
            for (var i = 0; i < graph.LaneCount; i++) edgeCount += graph.Lanes[i].Successors.Count;
            var heapCapacity = Mathf.Max(8, graph.LaneCount + edgeCount + 1);
            _heapLane = new int[heapCapacity];
            _heapKey = new float[heapCapacity];
            _heapCount = 0;
            _stamp = 1;
        }

        private static void NextStamp()
        {
            if (_stamp == int.MaxValue)
            {
                for (var i = 0; i < _gStamp.Length; i++)
                {
                    _gStamp[i] = 0;
                    _closedStamp[i] = 0;
                }

                _stamp = 1;
                return;
            }

            _stamp++;
        }

        private static void Push(int laneId, float key)
        {
            if (_heapCount >= _heapLane.Length) GrowHeap();
            var index = _heapCount++;
            _heapLane[index] = laneId;
            _heapKey[index] = key;
            while (index > 0)
            {
                var parent = (index - 1) >> 1;
                if (_heapKey[parent] <= _heapKey[index]) break;
                Swap(parent, index);
                index = parent;
            }
        }

        private static int PopLane(out float key)
        {
            var laneId = _heapLane[0];
            key = _heapKey[0];
            _heapCount--;
            if (_heapCount > 0)
            {
                _heapLane[0] = _heapLane[_heapCount];
                _heapKey[0] = _heapKey[_heapCount];
                SiftDown(0);
            }

            return laneId;
        }

        private static void SiftDown(int index)
        {
            while (true)
            {
                var left = (index << 1) + 1;
                if (left >= _heapCount) return;

                var right = left + 1;
                var smallest = right < _heapCount && _heapKey[right] < _heapKey[left] ? right : left;
                if (_heapKey[index] <= _heapKey[smallest]) return;
                Swap(index, smallest);
                index = smallest;
            }
        }

        private static void Swap(int first, int second)
        {
            (_heapLane[first], _heapLane[second]) = (_heapLane[second], _heapLane[first]);
            (_heapKey[first], _heapKey[second]) = (_heapKey[second], _heapKey[first]);
        }

        private static void GrowHeap()
        {
            var size = Mathf.Max(8, _heapLane.Length * 2);
            var lanes = new int[size];
            var keys = new float[size];
            System.Array.Copy(_heapLane, lanes, _heapLane.Length);
            System.Array.Copy(_heapKey, keys, _heapKey.Length);
            _heapLane = lanes;
            _heapKey = keys;
        }
    }
}
