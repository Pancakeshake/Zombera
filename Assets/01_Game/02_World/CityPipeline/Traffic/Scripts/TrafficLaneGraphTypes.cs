using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>How a lane successor leaves its junction, from the incoming driver's point of view.</summary>
    public enum TrafficTurnKind : byte
    {
        Straight = 0,
        Left = 1,
        Right = 2,
        UTurn = 3
    }

    /// <summary>One legal continuation from the end of a lane.</summary>
    public readonly struct TrafficLaneSuccessor
    {
        public int LaneId { get; }
        public TrafficTurnKind Turn { get; }
        public float TurnAngleDegrees { get; }

        public TrafficLaneSuccessor(int laneId, TrafficTurnKind turn, float turnAngleDegrees)
        {
            LaneId = laneId;
            Turn = turn;
            TurnAngleDegrees = turnAngleDegrees;
        }
    }

    /// <summary>
    ///     One direction of travel along one road polyline, already offset into its lane. Points are in
    ///     world space (XZ from the polyline, Y from the builder setting) and ordered in travel direction.
    /// </summary>
    public sealed class TrafficLane
    {
        public const int ForwardDirection = 0;
        public const int ReverseDirection = 1;

        private TrafficLaneSuccessor[] _successors = Array.Empty<TrafficLaneSuccessor>();

        internal TrafficLane(int id, int roadIndex, int direction, Vector3[] points, float[] cumulativeDistances,
            Vector3 startDirection, Vector3 endDirection)
        {
            Id = id;
            RoadIndex = roadIndex;
            Direction = direction;
            Points = points;
            CumulativeDistances = cumulativeDistances;
            Length = cumulativeDistances.Length > 0 ? cumulativeDistances[^1] : 0f;
            StartDirection = startDirection;
            EndDirection = endDirection;
        }

        /// <summary>Index into <see cref="TrafficLaneGraph.Lanes" />; successor ids are lane ids.</summary>
        public int Id { get; }

        /// <summary>Index of the source polyline in the list passed to the builder.</summary>
        public int RoadIndex { get; }

        /// <summary><see cref="ForwardDirection" /> (polyline order) or <see cref="ReverseDirection" />.</summary>
        public int Direction { get; }

        public Vector3[] Points { get; }

        /// <summary>
        ///     Travel direction of the source road at the lane's first point. The first segment of
        ///     <see cref="Points" /> merges from the junction node into the lane, so the raw segment tangent
        ///     is skewed; turn classification must use the road direction instead.
        /// </summary>
        public Vector3 StartDirection { get; }

        /// <summary>
        ///     Travel direction of the source road at the lane's last point. <see cref="Points" /> ends by
        ///     merging back to the junction node, so the last raw segment is skewed for the same reason.
        /// </summary>
        public Vector3 EndDirection { get; }

        /// <summary><c>CumulativeDistances[i]</c> is the arc length from <c>Points[0]</c> to <c>Points[i]</c>.</summary>
        public float[] CumulativeDistances { get; }

        public float Length { get; }
        public int StartNodeId { get; internal set; } = -1;
        public int EndNodeId { get; internal set; } = -1;

        /// <summary>
        ///     The opposite-direction lane of the same road piece (same <see cref="RoadIndex" />, reversed
        ///     points), or -1 when the road has no twin (a one-way road or a piece whose reverse lane was
        ///     discarded). Set once by the builder; never searched per frame.
        /// </summary>
        public int TwinLaneId { get; internal set; } = -1;

        public IReadOnlyList<TrafficLaneSuccessor> Successors => _successors;

        internal void SetSuccessors(TrafficLaneSuccessor[] successors)
        {
            _successors = successors ?? Array.Empty<TrafficLaneSuccessor>();
        }

        public Vector3 SamplePosition(float distanceAlong)
        {
            if (Points.Length == 0) return Vector3.zero;
            if (Points.Length == 1) return Points[0];

            var distance = Mathf.Clamp(distanceAlong, 0f, Length);
            var segment = FindSegment(distance);
            var segmentStart = CumulativeDistances[segment];
            var segmentLength = CumulativeDistances[segment + 1] - segmentStart;
            var t = segmentLength > 0.0001f ? (distance - segmentStart) / segmentLength : 0f;
            return Vector3.Lerp(Points[segment], Points[segment + 1], Mathf.Clamp01(t));
        }

        public Vector3 SampleTangent(float distanceAlong)
        {
            if (Points.Length < 2) return Vector3.forward;

            var segment = FindSegment(Mathf.Clamp(distanceAlong, 0f, Length));
            for (var i = segment; i < Points.Length - 1; i++)
            {
                var direction = Points[i + 1] - Points[i];
                if (direction.sqrMagnitude > 0.000001f) return direction.normalized;
            }

            for (var i = segment - 1; i >= 0; i--)
            {
                var direction = Points[i + 1] - Points[i];
                if (direction.sqrMagnitude > 0.000001f) return direction.normalized;
            }

            return Vector3.forward;
        }

        private int FindSegment(float distanceAlong)
        {
            var lastSegment = CumulativeDistances.Length - 2;
            if (lastSegment <= 0) return 0;

            var low = 0;
            var high = lastSegment;
            while (low < high)
            {
                var mid = (low + high + 1) >> 1;
                if (CumulativeDistances[mid] <= distanceAlong) low = mid;
                else high = mid - 1;
            }

            return low;
        }
    }

    /// <summary>
    ///     A welded junction or dead end. <see cref="Degree" /> counts incident road endpoints, so a plain
    ///     four-way crossing is one degree-4 node and a dead end is degree 1.
    /// </summary>
    public sealed class TrafficNode
    {
        internal TrafficNode(int id, Vector3 position)
        {
            Id = id;
            Position = position;
            Degree = 1;
        }

        public int Id { get; }
        public Vector3 Position { get; }
        public int Degree { get; internal set; }

        /// <summary>Lane ids that begin here (traffic leaving the node).</summary>
        public List<int> LaneStarts { get; } = new(4);

        /// <summary>Lane ids that end here (traffic arriving at the node).</summary>
        public List<int> LaneEnds { get; } = new(4);

        public bool IsDeadEnd => Degree <= 1;
    }
}
