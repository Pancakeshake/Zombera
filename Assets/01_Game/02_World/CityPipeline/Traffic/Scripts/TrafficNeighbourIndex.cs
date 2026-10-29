using System;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Per-lane bucket for the simulation's "nearest car ahead" query. The old query compared every
    ///     car with every other car (O(n^2)); this one only looks at the follower's lane and the lanes it
    ///     can join, which is exactly the set <see cref="TrafficSpacing.GapAhead" /> can return a finite
    ///     gap for. Results are identical because each candidate is still scored by that same function.
    /// </summary>
    /// <remarks>
    ///     The bucket is rebuilt once per tick and then kept in step as cars move: <see cref="Move" /> is
    ///     O(1) with the intrusive doubly linked lists. The kinematics array is read by reference, so an
    ///     in-place distance update needs no bucket work at all; only a lane change does. Allocation-free
    ///     after the first tick that sizes the four arrays.
    /// </remarks>
    public sealed class TrafficNeighbourIndex
    {
        private readonly TrafficLaneGraph _graph;
        private readonly int[] _laneFirst;
        private int[] _next;
        private int[] _prev;
        private int[] _laneOf;
        private TrafficCarKinematics[] _kinematics;
        private int _count;

        public TrafficNeighbourIndex(TrafficLaneGraph graph)
        {
            _graph = graph ?? TrafficLaneGraph.Empty;
            _laneFirst = new int[Mathf.Max(1, _graph.LaneCount)];
            _next = new int[16];
            _prev = new int[16];
            _laneOf = new int[16];
        }

        /// <summary>Rebuilds the bucket from a kinematics snapshot; call once at the start of a tick.</summary>
        public void Build(TrafficCarKinematics[] kinematics, int count)
        {
            _kinematics = kinematics;
            _count = Mathf.Clamp(count, 0, kinematics != null ? kinematics.Length : 0);
            if (_next.Length < _count) Resize(_count);

            Array.Fill(_laneFirst, -1);
            for (var index = 0; index < _count; index++)
            {
                _laneOf[index] = -1;
                Link(index, _kinematics[index].LaneId);
            }
        }

        /// <summary>Re-files one car after its kinematics changed; a same-lane move is a no-op.</summary>
        public void Move(int index)
        {
            if (_kinematics == null || index < 0 || index >= _count) return;
            var laneId = _kinematics[index].LaneId;
            if (laneId == _laneOf[index]) return;

            Unlink(index);
            Link(index, laneId);
        }

        /// <summary>
        ///     Nearest gap ahead of <paramref name="index" /> and the car that owns it, for the same
        ///     <paramref name="maximumConnectorGapMeters" /> rule as the all-pairs query.
        /// </summary>
        public float NearestGapAhead(int index, float maximumConnectorGapMeters, out int leaderIndex)
        {
            leaderIndex = -1;
            if (_kinematics == null || index < 0 || index >= _count)
                return float.PositiveInfinity;

            var follower = _kinematics[index];
            if (_graph == null || !_graph.IsValidLane(follower.LaneId))
                return float.PositiveInfinity;

            var nearest = float.PositiveInfinity;
            ScanLane(follower.LaneId, index, follower, maximumConnectorGapMeters,
                ref nearest, ref leaderIndex);

            if (follower.NextLaneId >= 0)
            {
                if (follower.NextLaneId != follower.LaneId)
                    ScanLane(follower.NextLaneId, index, follower, maximumConnectorGapMeters,
                        ref nearest, ref leaderIndex);
                return nearest;
            }

            var successors = _graph.GetSuccessors(follower.LaneId);
            for (var i = 0; i < successors.Count; i++)
            {
                var laneId = successors[i].LaneId;
                if (laneId == follower.LaneId) continue;
                ScanLane(laneId, index, follower, maximumConnectorGapMeters,
                    ref nearest, ref leaderIndex);
            }

            return nearest;
        }

        /// <summary>
        ///     True when no car on <paramref name="laneId" /> is still inside the junction exit clearance:
        ///     the same test <c>TrafficSimulation.HasRoomOnLane</c> used to run over every car.
        /// </summary>
        public bool HasRoomOnLane(int laneId, float exitClearanceMeters)
        {
            if (_kinematics == null || !_graph.IsValidLane(laneId)) return true;

            for (var index = _laneFirst[laneId]; index >= 0; index = _next[index])
            {
                if (_kinematics[index].DistanceAlong < exitClearanceMeters) return false;
            }

            return true;
        }

        private void ScanLane(int laneId, int followerIndex, in TrafficCarKinematics follower,
            float maximumConnectorGapMeters, ref float nearest, ref int leaderIndex)
        {
            if (!_graph.IsValidLane(laneId)) return;

            for (var index = _laneFirst[laneId]; index >= 0; index = _next[index])
            {
                if (index == followerIndex) continue;
                var gap = TrafficSpacing.GapAhead(_graph, follower, _kinematics[index],
                    maximumConnectorGapMeters);
                if (float.IsPositiveInfinity(gap)) continue;
                if (gap > nearest) continue;
                // The all-pairs query scanned car indices ascending and kept the first of equal gaps;
                // the bucket visits lanes in a different order, so break ties by index to match it.
                if (gap == nearest && leaderIndex >= 0 && index >= leaderIndex) continue;

                nearest = gap;
                leaderIndex = index;
            }
        }

        private void Link(int index, int laneId)
        {
            _next[index] = -1;
            _prev[index] = -1;
            if (!_graph.IsValidLane(laneId)) return;

            var first = _laneFirst[laneId];
            _next[index] = first;
            if (first >= 0) _prev[first] = index;
            _laneFirst[laneId] = index;
            _laneOf[index] = laneId;
        }

        private void Unlink(int index)
        {
            var laneId = _laneOf[index];
            if (laneId < 0) return;

            var previous = _prev[index];
            var next = _next[index];
            if (previous >= 0) _next[previous] = next;
            else _laneFirst[laneId] = next;
            if (next >= 0) _prev[next] = previous;

            _laneOf[index] = -1;
            _next[index] = -1;
            _prev[index] = -1;
        }

        private void Resize(int count)
        {
            var size = Mathf.Max(16, count);
            _next = new int[size];
            _prev = new int[size];
            _laneOf = new int[size];
        }
    }
}
