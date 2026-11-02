using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Corner rounding for the reported pose only. The car's arc position, speed, gaps, reservations and
    ///     joins stay exactly what <see cref="TrafficArcLength" /> produced; this samples the same route half a
    ///     window either side of the car and returns the midpoint position and the chord tangent.
    /// </summary>
    /// <remarks>
    ///     The route is previous lane + current lane + chosen next lane, with the small connector gaps the
    ///     arc-length model already bridges. At a missing end the sample continues along that end's tangent
    ///     (a straight extension, not a hard stop), so a spawn, a stop line or a cleared successor cannot
    ///     move the reported pose: the two samples stay symmetric about the car. Allocation-free.
    /// </remarks>
    public static class TrafficRoundedPose
    {
        private const float MinimumDirectionSqr = 0.000001f;
        private const int MaxPreviousLanes = 3;

        /// <summary>
        ///     Rounded pose for <paramref name="kinematics" />. With a non-positive half window this is
        ///     exactly <see cref="TrafficArcLength.TrySample" /> (the pre-setting behaviour). False when the
        ///     car is off the graph, matching the raw sample.
        /// </summary>
        public static bool TrySample(TrafficLaneGraph graph, in TrafficCarKinematics kinematics,
            float halfWindowMeters, out Vector3 position, out Vector3 tangent)
        {
            if (halfWindowMeters <= 0.0001f)
                return TrafficArcLength.TrySample(graph, kinematics, out position, out tangent);

            position = Vector3.zero;
            tangent = Vector3.forward;
            if (graph == null || !graph.IsValidLane(kinematics.LaneId)) return false;

            var distance = kinematics.DistanceAlong;
            var window = Mathf.Max(0.01f, halfWindowMeters);

            var behindOk = TrySampleAt(graph, kinematics, distance - window, out var behind);
            var aheadOk = TrySampleAt(graph, kinematics, distance + window, out var ahead);
            if (!behindOk || !aheadOk)
                return TrafficArcLength.TrySample(graph, kinematics, out position, out tangent);

            position = (behind + ahead) * 0.5f;
            var direction = ahead - behind;
            tangent = direction.sqrMagnitude > MinimumDirectionSqr
                ? direction.normalized
                : graph.Lanes[kinematics.LaneId].SampleTangent(distance);
            return true;
        }

        /// <summary>
        ///     Position at a signed lane-local arc distance: negative is behind the lane start (previous
        ///     lane / its tangent extension), past the lane length is the connector and the next lane.
        /// </summary>
        public static bool TrySampleAt(TrafficLaneGraph graph, in TrafficCarKinematics kinematics,
            float pathDistance, out Vector3 position)
        {
            position = Vector3.zero;
            if (graph == null || !graph.IsValidLane(kinematics.LaneId)) return false;

            var lane = graph.Lanes[kinematics.LaneId];
            if (pathDistance >= 0f) return TrySampleAhead(graph, kinematics, lane, pathDistance, out position);
            return TrySampleBehind(graph, kinematics, lane, -pathDistance, out position);
        }

        private static bool TrySampleAhead(TrafficLaneGraph graph, in TrafficCarKinematics kinematics,
            TrafficLane lane, float pathDistance, out Vector3 position)
        {
            position = Vector3.zero;
            if (pathDistance <= lane.Length)
            {
                position = lane.SamplePosition(pathDistance);
                return true;
            }

            var beyond = pathDistance - lane.Length;
            var nextId = kinematics.NextLaneId;
            if (!graph.IsValidLane(nextId) || nextId == kinematics.LaneId)
            {
                position = ExtendForward(lane, beyond);
                return true;
            }

            var next = graph.Lanes[nextId];
            var gap = TrafficSuccessorPolicy.ConnectorGapMeters(graph, kinematics.LaneId, nextId);
            if (gap > 0.0001f && beyond <= gap)
            {
                position = Vector3.Lerp(lane.SamplePosition(lane.Length), next.SamplePosition(0f),
                    Mathf.Clamp01(beyond / gap));
                return true;
            }

            var nextAlong = beyond - gap;
            position = nextAlong <= next.Length
                ? next.SamplePosition(nextAlong)
                : ExtendForward(next, nextAlong - next.Length);
            return true;
        }

        private static bool TrySampleBehind(TrafficLaneGraph graph, in TrafficCarKinematics kinematics,
            TrafficLane lane, float distanceBehind, out Vector3 position)
        {
            position = Vector3.zero;
            var remaining = distanceBehind;
            var currentLane = lane;
            var currentId = kinematics.LaneId;
            for (var depth = 0; depth < MaxPreviousLanes; depth++)
            {
                var previousId = PreviousLaneAt(kinematics, depth);
                if (!graph.IsValidLane(previousId) || previousId == currentId) break;

                var previous = graph.Lanes[previousId];
                var gap = TrafficSuccessorPolicy.ConnectorGapMeters(graph, previousId, currentId);
                if (gap > 0.0001f && remaining <= gap)
                {
                    position = Vector3.Lerp(previous.SamplePosition(previous.Length),
                        currentLane.SamplePosition(0f), Mathf.Clamp01(remaining / gap));
                    return true;
                }

                remaining -= gap;
                if (remaining <= previous.Length)
                {
                    position = previous.SamplePosition(previous.Length - remaining);
                    return true;
                }

                remaining -= previous.Length;
                currentId = previousId;
                currentLane = previous;
            }

            position = ExtendBackward(currentLane, remaining);
            return true;
        }

        private static int PreviousLaneAt(in TrafficCarKinematics kinematics, int depth)
        {
            return depth switch
            {
                0 => kinematics.PreviousLaneId,
                1 => kinematics.PreviousLaneId2,
                _ => kinematics.PreviousLaneId3
            };
        }

        private static Vector3 ExtendForward(TrafficLane lane, float metres)
        {
            return lane.Length > 0f
                ? lane.SamplePosition(lane.Length) + lane.EndDirection * Mathf.Max(0f, metres)
                : lane.SamplePosition(0f);
        }

        private static Vector3 ExtendBackward(TrafficLane lane, float metres)
        {
            return lane.Length > 0f
                ? lane.SamplePosition(0f) - lane.StartDirection * Mathf.Max(0f, metres)
                : lane.SamplePosition(0f);
        }
    }
}
