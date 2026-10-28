using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>Why a give-up U-turn could not be planned, for telemetry and tests.</summary>
    public enum TrafficUTurnRefusal : byte
    {
        None = 0,

        /// <summary>The car is not fully on a valid lane (for example it is bridging a connector).</summary>
        OffLane = 1,

        /// <summary>The lane has no opposite-direction twin.</summary>
        NoTwin = 2,

        /// <summary>The twin geometry is not a side-by-side reversal of this lane.</summary>
        Geometry = 3,

        /// <summary>The planned path would pass within the player clearance.</summary>
        PlayerClearance = 4,

        /// <summary>A car is currently inside the minimum spacing of the twin merge point.</summary>
        MergeOccupied = 5
    }

    /// <summary>
    ///     A planned player-block U-turn: back up along the blocked lane, then follow a half-circle onto the
    ///     opposite-direction lane. Pure data plus a sampler, so the manoeuvre is timed by the simulation and
    ///     nothing here allocates.
    /// </summary>
    public readonly struct TrafficUTurnPlan
    {
        internal TrafficUTurnPlan(int twinLaneId, float twinDistanceAlong, Vector3 startPosition,
            Vector3 backPosition, Vector3 endPosition, Vector3 forward, float turnRadiusMeters,
            float durationSeconds, float backDurationSeconds, float exitSpeedMetersPerSecond)
        {
            TwinLaneId = twinLaneId;
            TwinDistanceAlong = twinDistanceAlong;
            StartPosition = startPosition;
            BackPosition = backPosition;
            EndPosition = endPosition;
            Forward = forward;
            TurnRadiusMeters = turnRadiusMeters;
            DurationSeconds = durationSeconds;
            BackDurationSeconds = backDurationSeconds;
            ExitSpeedMetersPerSecond = exitSpeedMetersPerSecond;
        }

        public int TwinLaneId { get; }

        /// <summary>Arc position on the twin lane the car ends at (the reversed lane distance).</summary>
        public float TwinDistanceAlong { get; }

        public Vector3 StartPosition { get; }
        public Vector3 BackPosition { get; }
        public Vector3 EndPosition { get; }

        /// <summary>Lane heading at the start; the car faces this while it backs up.</summary>
        public Vector3 Forward { get; }

        public float TurnRadiusMeters { get; }
        public float DurationSeconds { get; }
        public float BackDurationSeconds { get; }
        public float ExitSpeedMetersPerSecond { get; }
    }

    /// <summary>
    ///     Plans and samples the player-block U-turn. The car backs up <see cref="TrafficMotionSettings.UTurnBackUpMeters" />
    ///     so a half-circle between the two lane centrelines does not bulge toward the player standing two
    ///     metres ahead, then the half-circle ends exactly on the twin lane heading the other way.
    /// </summary>
    public static class TrafficUTurn
    {
        private const int ClearanceSamples = 64;
        private const float MinimumTwinOffsetMeters = 0.5f;
        private const float MaximumTwinOffsetMeters = 12f;

        /// <summary>Opposite lane's heading must point at least this far against the car's heading.</summary>
        private const float MinimumOpposingDot = -0.25f;

        /// <summary>
        ///     Builds a plan when the lane has a twin whose geometry and player clearance allow the turn. The
        ///     caller still owns the merge-gap check, because that depends on the other cars.
        /// </summary>
        public static bool TryPlan(TrafficLaneGraph graph, int laneId, float distanceAlong,
            Vector3 startPosition, Vector3 tangent, Vector3 playerPosition, TrafficMotionSettings settings,
            out TrafficUTurnPlan plan)
        {
            return TryPlan(graph, laneId, distanceAlong, startPosition, tangent, playerPosition, settings,
                out plan, out _);
        }

        /// <summary>
        ///     As <see cref="TryPlan(TrafficLaneGraph,int,float,Vector3,Vector3,Vector3,TrafficMotionSettings,out TrafficUTurnPlan)" />,
        ///     also reporting why the plan was refused.
        /// </summary>
        public static bool TryPlan(TrafficLaneGraph graph, int laneId, float distanceAlong,
            Vector3 startPosition, Vector3 tangent, Vector3 playerPosition, TrafficMotionSettings settings,
            out TrafficUTurnPlan plan, out TrafficUTurnRefusal refusal)
        {
            plan = default;
            refusal = TrafficUTurnRefusal.None;
            if (!TryResolveTwin(graph, laneId, distanceAlong, tangent, settings, out var lane, out var twin,
                    out var twinId, out var forward, out var backUp, out refusal))
                return false;

            var twinDistance = twin.Length - (distanceAlong - backUp);
            return TryBuildAtTwinDistance(lane, twin, twinId, distanceAlong, backUp, twinDistance,
                startPosition, forward, playerPosition, settings, MaximumTwinOffsetMeters, out plan, out refusal);
        }

        /// <summary>
        ///     As <see cref="TryPlan(TrafficLaneGraph,int,float,Vector3,Vector3,Vector3,TrafficMotionSettings,out TrafficUTurnPlan,out TrafficUTurnRefusal)" />,
        ///     but landing on an explicit arc position on the twin lane. The traffic simulation uses this to
        ///     accept a free merge gap within a few metres of the projected one instead of demanding that
        ///     exact spot. The car's own back-up point is unchanged, so only where the turn ends moves.
        /// </summary>
        public static bool TryPlanAtTwinDistance(TrafficLaneGraph graph, int laneId, float distanceAlong,
            Vector3 startPosition, Vector3 tangent, Vector3 playerPosition, TrafficMotionSettings settings,
            float twinDistanceAlong, out TrafficUTurnPlan plan, out TrafficUTurnRefusal refusal)
        {
            plan = default;
            refusal = TrafficUTurnRefusal.None;
            if (!TryResolveTwin(graph, laneId, distanceAlong, tangent, settings, out var lane, out var twin,
                    out var twinId, out var forward, out var backUp, out refusal))
                return false;

            var maximumOffset = MaximumTwinOffsetMeters + Mathf.Max(0f, settings.UTurnMergeSearchMeters);
            return TryBuildAtTwinDistance(lane, twin, twinId, distanceAlong, backUp, twinDistanceAlong,
                startPosition, forward, playerPosition, settings, maximumOffset, out plan, out refusal);
        }

        private static bool TryResolveTwin(TrafficLaneGraph graph, int laneId, float distanceAlong,
            Vector3 tangent, TrafficMotionSettings settings, out TrafficLane lane, out TrafficLane twin,
            out int twinId, out Vector3 forward, out float backUp, out TrafficUTurnRefusal refusal)
        {
            lane = null;
            twin = null;
            twinId = -1;
            forward = default;
            backUp = 0f;
            refusal = TrafficUTurnRefusal.None;
            if (graph == null || settings == null || !graph.IsValidLane(laneId))
            {
                refusal = TrafficUTurnRefusal.OffLane;
                return false;
            }

            lane = graph.Lanes[laneId];
            if (distanceAlong < 0f || distanceAlong > lane.Length)
            {
                refusal = TrafficUTurnRefusal.OffLane;
                return false;
            }

            twinId = lane.TwinLaneId;
            if (twinId < 0 || !graph.IsValidLane(twinId))
            {
                refusal = TrafficUTurnRefusal.NoTwin;
                return false;
            }

            twin = graph.Lanes[twinId];
            forward = Horizontal(tangent);
            if (forward.sqrMagnitude < 0.0001f)
            {
                refusal = TrafficUTurnRefusal.Geometry;
                return false;
            }

            forward.Normalize();
            backUp = Mathf.Min(settings.UTurnBackUpMeters, Mathf.Max(0f, distanceAlong - 0.05f));
            return true;
        }

        private static bool TryBuildAtTwinDistance(TrafficLane lane, TrafficLane twin, int twinId,
            float distanceAlong, float backUp, float twinDistance, Vector3 startPosition, Vector3 forward,
            Vector3 playerPosition, TrafficMotionSettings settings, float maximumOffsetMeters,
            out TrafficUTurnPlan plan, out TrafficUTurnRefusal refusal)
        {
            plan = default;
            refusal = TrafficUTurnRefusal.None;
            if (twinDistance < 0.01f || twinDistance > twin.Length)
            {
                refusal = TrafficUTurnRefusal.Geometry;
                return false;
            }

            // The "twin" must actually face the other way, or this is some unrelated lane id.
            if (Vector3.Dot(twin.SampleTangent(twinDistance), forward) > MinimumOpposingDot)
            {
                refusal = TrafficUTurnRefusal.Geometry;
                return false;
            }

            var back = lane.SamplePosition(distanceAlong - backUp);
            var end = twin.SamplePosition(twinDistance);
            var offsetMeters = Horizontal(end - back).magnitude;
            if (offsetMeters < MinimumTwinOffsetMeters || offsetMeters > maximumOffsetMeters)
            {
                refusal = TrafficUTurnRefusal.Geometry;
                return false;
            }

            plan = BuildPlan(twinId, twinDistance, startPosition, back, end, forward, offsetMeters, backUp,
                settings);
            if (KeepsPlayerClearance(plan, playerPosition, settings.UTurnPlayerClearanceMeters)) return true;

            refusal = TrafficUTurnRefusal.PlayerClearance;
            return false;
        }

        /// <summary>Position and heading partway through the manoeuvre; also used for the clearance test.</summary>
        public static bool TrySample(in TrafficUTurnPlan plan, float elapsedSeconds, out Vector3 position,
            out Vector3 tangent)
        {
            position = plan.EndPosition;
            tangent = -plan.Forward;
            if (plan.DurationSeconds <= 0.0001f) return false;

            var elapsed = Mathf.Clamp(elapsedSeconds, 0f, plan.DurationSeconds);
            if (elapsed < plan.BackDurationSeconds)
            {
                var backProgress = plan.BackDurationSeconds > 0.0001f
                    ? elapsed / plan.BackDurationSeconds
                    : 1f;
                position = Vector3.Lerp(plan.StartPosition, plan.BackPosition, backProgress);
                tangent = plan.Forward;
                return true;
            }

            var turnSeconds = Mathf.Max(0.0001f, plan.DurationSeconds - plan.BackDurationSeconds);
            var angle = Mathf.PI * Mathf.Clamp01((elapsed - plan.BackDurationSeconds) / turnSeconds);
            var delta = plan.EndPosition - plan.BackPosition;
            var bulge = Mathf.Sin(angle) * plan.TurnRadiusMeters;

            position = plan.BackPosition
                       + delta * (0.5f - 0.5f * Mathf.Cos(angle))
                       + plan.Forward * bulge;

            var derivative = delta * (0.5f * Mathf.PI * Mathf.Sin(angle))
                             + plan.Forward * (plan.TurnRadiusMeters * Mathf.PI * Mathf.Cos(angle));
            tangent = derivative.sqrMagnitude > 0.000001f ? derivative.normalized : -plan.Forward;
            return true;
        }

        /// <summary>Smallest horizontal distance from the player to any point of the manoeuvre path.</summary>
        public static float MinPlayerDistance(in TrafficUTurnPlan plan, Vector3 playerPosition)
        {
            var nearest = float.MaxValue;
            for (var i = 0; i <= ClearanceSamples; i++)
            {
                var elapsed = plan.DurationSeconds * i / ClearanceSamples;
                if (!TrySample(plan, elapsed, out var position, out _)) continue;
                var distance = Horizontal(position - playerPosition).magnitude;
                if (distance < nearest) nearest = distance;
            }

            return nearest;
        }

        private static TrafficUTurnPlan BuildPlan(int twinLaneId, float twinDistanceAlong,
            Vector3 startPosition, Vector3 backPosition, Vector3 endPosition, Vector3 forward,
            float offsetMeters, float backUpMeters, TrafficMotionSettings settings)
        {
            var radius = Mathf.Max(0.1f, offsetMeters * 0.5f);
            var totalLength = backUpMeters + Mathf.PI * radius;
            var duration = Mathf.Max(0.1f, settings.UTurnSeconds);
            var backDuration = totalLength > 0.0001f
                ? duration * Mathf.Clamp01(backUpMeters / totalLength)
                : 0f;
            backDuration = Mathf.Min(backDuration, duration - 0.01f);

            return new TrafficUTurnPlan(twinLaneId, twinDistanceAlong, startPosition, backPosition,
                endPosition, forward, radius, duration, backDuration, settings.UTurnSpeedMetersPerSecond);
        }

        private static bool KeepsPlayerClearance(in TrafficUTurnPlan plan, Vector3 playerPosition,
            float clearanceMeters)
        {
            var required = Mathf.Max(0f, clearanceMeters);
            if (required <= 0f) return true;
            return MinPlayerDistance(plan, playerPosition) >= required;
        }

        private static Vector3 Horizontal(Vector3 value)
        {
            return new Vector3(value.x, 0f, value.z);
        }
    }
}
