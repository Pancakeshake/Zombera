using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     A car's position along the lane graph: which lane, how far into it, its current speed and the
    ///     successor it has already chosen. While a car bridges a lane join, <see cref="DistanceAlong" />
    ///     runs past the lane length into the connector, so no extra state is needed.
    /// </summary>
    public struct TrafficCarKinematics
    {
        /// <summary>Lane the car is on; -1 while it has no position.</summary>
        public int LaneId;

        /// <summary>Arc length from the lane's first point, in metres. May exceed the lane length mid-join.</summary>
        public float DistanceAlong;

        /// <summary>Speed in metres per second, never negative.</summary>
        public float Speed;

        /// <summary>Successor chosen for this lane end, or -1 before the choice is made.</summary>
        public int NextLaneId;

        /// <summary>
        ///     Lane the car joined from at its most recent lane join, or -1 before the first join (spawn).
        ///     Used only by the corner-rounding pose to sample behind the car; it never changes the physics.
        /// </summary>
        public int PreviousLaneId;

        /// <summary>Two joins back, or -1. Lets corner rounding see past a very short junction connector.</summary>
        public int PreviousLaneId2;

        /// <summary>Three joins back, or -1.</summary>
        public int PreviousLaneId3;

        /// <summary>
        ///     Last tangent this car reported, for <see cref="TrafficMotionSettings.MaxPoseYawRateDegreesPerSecond" />.
        ///     Cleared by <see cref="OnLane" /> (spawn, adoption, U-turn finish and every other non-Advance
        ///     lane change), so a clamp can never run against a pose from a different road.
        /// </summary>
        public Vector3 LastReportedTangent;

        /// <summary>False until a tangent has been reported since the last lane reset.</summary>
        public bool HasLastReportedTangent;

        /// <summary>
        ///     Connector allowance for <see cref="NextLaneId" />: 0 when it is an ordinary graph successor
        ///     (the straight-continuation limit applies) and the wider junction-join radius when the
        ///     successor was re-chosen from a nearby lane start.
        /// </summary>
        public float NextJoinRadiusMeters;

        public static TrafficCarKinematics None => new()
        {
            LaneId = -1,
            DistanceAlong = 0f,
            Speed = 0f,
            NextLaneId = -1,
            PreviousLaneId = -1,
            PreviousLaneId2 = -1,
            PreviousLaneId3 = -1,
            LastReportedTangent = default,
            HasLastReportedTangent = false,
            NextJoinRadiusMeters = 0f
        };

        public static TrafficCarKinematics OnLane(int laneId, float distanceAlong, float speed)
        {
            return new TrafficCarKinematics
            {
                LaneId = laneId,
                DistanceAlong = distanceAlong,
                Speed = speed,
                NextLaneId = -1,
                PreviousLaneId = -1,
                PreviousLaneId2 = -1,
                PreviousLaneId3 = -1,
                LastReportedTangent = default,
                HasLastReportedTangent = false,
                NextJoinRadiusMeters = 0f
            };
        }

        /// <summary>
        ///     Forgets the previous-lane chain and the last reported tangent. Called wherever a car is
        ///     placed or replaced outside <see cref="TrafficArcLength.Advance" />, so corner rounding never
        ///     samples a road the car did not drive and the yaw ceiling never clamps against a stale pose.
        /// </summary>
        public void ResetTrail()
        {
            PreviousLaneId = -1;
            PreviousLaneId2 = -1;
            PreviousLaneId3 = -1;
            LastReportedTangent = default;
            HasLastReportedTangent = false;
        }
    }

    /// <summary>
    ///     Arc-length movement along the lane graph, including the straight connector that bridges the
    ///     small unsnapped gap between a lane end and its successor's start. Pure: no scene, no allocation.
    /// </summary>
    public static class TrafficArcLength
    {
        /// <summary>
        ///     Position and tangent for a car's current state. Inside a connector the position follows the
        ///     straight line from the lane end to the successor's first point, so a car is never snapped
        ///     across the gap in a single frame.
        /// </summary>
        public static bool TrySample(TrafficLaneGraph graph, in TrafficCarKinematics kinematics,
            out Vector3 position, out Vector3 tangent)
        {
            position = Vector3.zero;
            tangent = Vector3.forward;
            if (graph == null || !graph.IsValidLane(kinematics.LaneId)) return false;

            var lane = graph.Lanes[kinematics.LaneId];
            if (kinematics.DistanceAlong <= lane.Length || !graph.IsValidLane(kinematics.NextLaneId))
            {
                position = lane.SamplePosition(kinematics.DistanceAlong);
                tangent = lane.SampleTangent(kinematics.DistanceAlong);
                return true;
            }

            var gap = TrafficSuccessorPolicy.ConnectorGapMeters(graph, kinematics.LaneId, kinematics.NextLaneId);
            if (gap <= 0.0001f)
            {
                var next = graph.Lanes[kinematics.NextLaneId];
                position = next.SamplePosition(0f);
                tangent = next.SampleTangent(0f);
                return true;
            }

            var t = Mathf.Clamp01((kinematics.DistanceAlong - lane.Length) / gap);
            var end = lane.SamplePosition(lane.Length);
            var start = graph.Lanes[kinematics.NextLaneId].SamplePosition(0f);
            position = Vector3.Lerp(end, start, t);
            var direction = start - end;
            tangent = direction.sqrMagnitude > 0.000001f ? direction.normalized : lane.SampleTangent(lane.Length);
            return true;
        }

        /// <summary>
        ///     Moves a car forward by <paramref name="metres" />, joining at most
        ///     <paramref name="maximumJoins" /> lanes. A lane end with no chosen successor, or a connector
        ///     wider than <paramref name="maximumConnectorGapMeters" />, stops the car at the lane end.
        /// </summary>
        public static void Advance(TrafficLaneGraph graph, ref TrafficCarKinematics kinematics, float metres,
            float maximumConnectorGapMeters, int maximumJoins)
        {
            if (graph == null || !graph.IsValidLane(kinematics.LaneId)) return;

            var remaining = Mathf.Max(0f, metres);
            if (remaining <= 0f) return;
            if (kinematics.DistanceAlong < 0f) kinematics.DistanceAlong = 0f;
            var joins = Mathf.Max(1, maximumJoins);

            for (var guard = 0; guard < joins; guard++)
            {
                var lane = graph.Lanes[kinematics.LaneId];
                if (kinematics.DistanceAlong < lane.Length)
                {
                    var laneRoom = lane.Length - kinematics.DistanceAlong;
                    if (remaining < laneRoom)
                    {
                        kinematics.DistanceAlong += remaining;
                        return;
                    }

                    remaining -= laneRoom;
                    kinematics.DistanceAlong = lane.Length;
                    // Reaching the lane end exactly is not a join: the car can be held there at a stop line.
                    if (remaining <= 0f) return;
                }

                var hasNext = graph.IsValidLane(kinematics.NextLaneId);
                var gap = hasNext
                    ? TrafficSuccessorPolicy.ConnectorGapMeters(graph, kinematics.LaneId, kinematics.NextLaneId)
                    : 0f;
                if (!hasNext || gap > maximumConnectorGapMeters)
                {
                    kinematics.NextLaneId = -1;
                    kinematics.NextJoinRadiusMeters = 0f;
                    return;
                }

                var connectorRoom = gap - (kinematics.DistanceAlong - lane.Length);
                if (remaining < connectorRoom)
                {
                    kinematics.DistanceAlong += remaining;
                    return;
                }

                remaining -= Mathf.Max(0f, connectorRoom);
                kinematics.PreviousLaneId3 = kinematics.PreviousLaneId2;
                kinematics.PreviousLaneId2 = kinematics.PreviousLaneId;
                kinematics.PreviousLaneId = kinematics.LaneId;
                kinematics.LaneId = kinematics.NextLaneId;
                kinematics.NextLaneId = -1;
                kinematics.NextJoinRadiusMeters = 0f;
                kinematics.DistanceAlong = 0f;
                if (remaining <= 0f) return;
            }
        }

        /// <summary>Distance a car can still travel on its current lane plus connector before it must join.</summary>
        public static float RemainingRoomMeters(TrafficLaneGraph graph, in TrafficCarKinematics kinematics,
            float maximumConnectorGapMeters)
        {
            if (graph == null || !graph.IsValidLane(kinematics.LaneId)) return 0f;

            var lane = graph.Lanes[kinematics.LaneId];
            var room = lane.Length - Mathf.Max(0f, kinematics.DistanceAlong);
            if (room < 0f) room = 0f;
            if (!graph.IsValidLane(kinematics.NextLaneId)) return room;

            var gap = TrafficSuccessorPolicy.ConnectorGapMeters(graph, kinematics.LaneId, kinematics.NextLaneId);
            return gap > maximumConnectorGapMeters ? room : room + gap;
        }
    }
}
