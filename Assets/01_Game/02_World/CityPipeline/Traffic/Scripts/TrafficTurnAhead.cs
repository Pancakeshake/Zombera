using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Braking target for the sharpest bend or join within braking distance ahead. Pure, bounded and
    ///     allocation-free: at most <see cref="MaxVerticesPerTick" /> vertices are inspected, and only the
    ///     current lane, its chosen next lane and the join between them are walked.
    /// </summary>
    /// <remarks>
    ///     The rounded pose turns <c>angle</c> over roughly <c>2w</c> of path, so the speed that keeps the
    ///     heading rate at the setting is <c>v = rate * 2w / angle</c> (degrees cancel). The car is asked for
    ///     that speed plus the existing <see cref="TrafficCarMotion.SpeedToStop" /> curve, so it is already
    ///     slowed on arrival instead of braking after the corner. The floor keeps a hairpin from stopping
    ///     the car dead.
    /// </remarks>
    public static class TrafficTurnAhead
    {
        private const int MaxVerticesPerTick = 48;
        private const float MinimumTurnSpeedMetersPerSecond = 2f;
        private const float MinimumAngleDegrees = 1f;
        private const float ScanPaddingMeters = 10f;
        private const float MinimumScanMeters = 25f;

        /// <summary>
        ///     Fastest speed allowed by the turns ahead, or +infinity when the feature is off or nothing ahead
        ///     needs braking. Never returns NaN.
        /// </summary>
        public static float ResolveSpeedLimit(TrafficLaneGraph graph, in TrafficCarKinematics kinematics,
            TrafficMotionSettings settings)
        {
            if (!IsEnabled(graph, settings) || !graph.IsValidLane(kinematics.LaneId))
                return float.PositiveInfinity;

            var lane = graph.Lanes[kinematics.LaneId];
            var distanceAlong = Mathf.Max(0f, kinematics.DistanceAlong);
            var scan = ResolveScanDistance(settings);
            var budget = MaxVerticesPerTick;
            var limit = float.PositiveInfinity;

            ScanInteriorVertices(lane, distanceAlong, scan, settings, ref limit, ref budget);
            ScanJoinAndNextLane(graph, kinematics, lane, distanceAlong, scan, settings, ref limit, ref budget);
            ApplyJoinBehind(graph, kinematics, lane, settings, ref limit);
            return limit;
        }

        /// <summary>
        ///     Holds the turn speed for the first half window after a join. The rounded chord still covers the
        ///     join behind the car for that distance, so accelerating out of it immediately would rotate the
        ///     reported tangent faster than the rate the car was slowed to approaching it.
        /// </summary>
        private static void ApplyJoinBehind(TrafficLaneGraph graph, in TrafficCarKinematics kinematics,
            TrafficLane lane, TrafficMotionSettings settings, ref float limit)
        {
            var halfWindow = settings.CornerRoundingHalfWindowMeters;
            if (kinematics.DistanceAlong >= halfWindow) return;
            var previousId = kinematics.PreviousLaneId;
            if (!graph.IsValidLane(previousId) || previousId == kinematics.LaneId) return;

            var previous = graph.Lanes[previousId];
            var angle = Mathf.Max(
                AngleDegrees(previous.SampleTangent(previous.Length), lane.SampleTangent(0f)),
                AngleDegrees(previous.EndDirection, lane.StartDirection));
            if (angle < MinimumAngleDegrees) return;

            var turnSpeed = Mathf.Max(MinimumTurnSpeedMetersPerSecond,
                settings.MaxHeadingRateDegreesPerSecond * (2f * halfWindow) / angle);
            var braking = Mathf.Max(0.1f, settings.BrakingMetersPerSecondSquared);
            var allowed = Mathf.Sqrt(turnSpeed * turnSpeed +
                                     2f * braking * Mathf.Max(0f, kinematics.DistanceAlong));
            if (allowed < limit) limit = allowed;
        }

        private static bool IsEnabled(TrafficLaneGraph graph, TrafficMotionSettings settings)
        {
            if (graph == null || settings == null) return false;
            if (settings.MaxHeadingRateDegreesPerSecond <= 0f) return false;
            if (settings.CornerRoundingHalfWindowMeters <= 0f) return false;
            return graph.LaneCount > 0;
        }

        /// <summary>Distance over which a turn must be seen to be braked for at the fastest road-class speed.</summary>
        public static float ResolveScanDistance(TrafficMotionSettings settings)
        {
            if (settings == null) return MinimumScanMeters;
            var fastest = Mathf.Max(settings.HighwaySpeedMetersPerSecond,
                Mathf.Max(settings.ArterialSpeedMetersPerSecond, settings.LocalSpeedMetersPerSecond));
            var braking = Mathf.Max(0.1f, settings.BrakingMetersPerSecondSquared);
            return Mathf.Max(MinimumScanMeters, fastest * fastest / (2f * braking) + ScanPaddingMeters);
        }

        private static void ScanInteriorVertices(TrafficLane lane, float distanceAlong, float scan,
            TrafficMotionSettings settings, ref float limit, ref int budget)
        {
            var points = lane.Points;
            var cumulative = lane.CumulativeDistances;
            for (var i = 1; i + 1 < points.Length && budget > 0; i++)
            {
                var distance = cumulative[i] - distanceAlong;
                if (distance <= 0.001f) continue;
                if (distance > scan) break;

                budget--;
                var incoming = points[i] - points[i - 1];
                var outgoing = points[i + 1] - points[i];
                ApplyTurnAngle(ref limit, distance, AngleDegrees(incoming, outgoing), settings);
            }
        }

        private static void ScanJoinAndNextLane(TrafficLaneGraph graph, in TrafficCarKinematics kinematics,
            TrafficLane lane, float distanceAlong, float scan, TrafficMotionSettings settings, ref float limit,
            ref int budget)
        {
            if (!graph.IsValidLane(kinematics.NextLaneId) || kinematics.NextLaneId == kinematics.LaneId)
                return;

            var next = graph.Lanes[kinematics.NextLaneId];
            var gap = TrafficSuccessorPolicy.ConnectorGapMeters(graph, kinematics.LaneId, next.Id);
            var toNextStart = Mathf.Max(0f, lane.Length - distanceAlong + gap);
            if (toNextStart <= scan)
            {
                // The lane's own end/start segments merge back to the weld node, so the sampled angle is the
                // dogleg; the road directions carry the true turn. Brake for the sharper of the two, or a
                // shallow-looking merge dogleg hides a hard 90-123 degree road turn and arrives hot.
                var sampled = AngleDegrees(lane.SampleTangent(lane.Length), next.SampleTangent(0f));
                var road = AngleDegrees(lane.EndDirection, next.StartDirection);
                ApplyTurnAngle(ref limit, toNextStart, Mathf.Max(sampled, road), settings);
            }

            var cumulative = next.CumulativeDistances;
            var points = next.Points;
            for (var i = 1; i + 1 < points.Length && budget > 0; i++)
            {
                var distance = toNextStart + cumulative[i];
                if (distance > scan) break;

                budget--;
                var incoming = points[i] - points[i - 1];
                var outgoing = points[i + 1] - points[i];
                ApplyTurnAngle(ref limit, distance, AngleDegrees(incoming, outgoing), settings);
            }
        }

        private static void ApplyTurnAngle(ref float limit, float distanceMeters, float angleDegrees,
            TrafficMotionSettings settings)
        {
            if (angleDegrees < MinimumAngleDegrees) return;

            var halfWindow = settings.CornerRoundingHalfWindowMeters;
            var rate = settings.MaxHeadingRateDegreesPerSecond;
            var turnSpeed = rate * (2f * halfWindow) / angleDegrees;
            turnSpeed = Mathf.Max(MinimumTurnSpeedMetersPerSecond, turnSpeed);

            // The filtered tangent starts rotating one half window BEFORE the vertex, so the car has to be
            // at the turn speed by then, not by the vertex itself. This is the speed from which braking at
            // the configured rate reaches turnSpeed in `approach` metres (the inverse braking curve), not
            // turnSpeed plus a stopping distance: that sum lets the car wait too long and arrive hot.
            var approach = Mathf.Max(0f, distanceMeters - halfWindow);
            var braking = Mathf.Max(0.1f, settings.BrakingMetersPerSecondSquared);
            var allowed = Mathf.Sqrt(turnSpeed * turnSpeed + 2f * braking * approach);
            if (allowed < limit) limit = allowed;
        }

        private static float AngleDegrees(Vector3 incoming, Vector3 outgoing)
        {
            if (incoming.sqrMagnitude < 0.000001f || outgoing.sqrMagnitude < 0.000001f) return 0f;
            return Vector3.Angle(incoming, outgoing);
        }
    }
}
