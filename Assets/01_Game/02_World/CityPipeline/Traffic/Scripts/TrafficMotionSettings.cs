using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Tuning for <see cref="TrafficCarMotion" />: a target speed per road class plus the gaps that keep
    ///     cars apart. Plain C# (like <see cref="TrafficLaneGraphSettings" />) so the motion core and its
    ///     EditMode tests need no ScriptableObject; the runtime <c>TrafficSystem</c> copies its own fields in.
    /// </summary>
    public sealed class TrafficMotionSettings
    {
        /// <summary>Target speed on a highway, metres per second.</summary>
        public float HighwaySpeedMetersPerSecond = 13f;

        /// <summary>Target speed on an arterial road, metres per second.</summary>
        public float ArterialSpeedMetersPerSecond = 11f;

        /// <summary>Target speed on a local street, metres per second.</summary>
        public float LocalSpeedMetersPerSecond = 8f;

        /// <summary>How quickly a car reaches its target speed, metres per second squared.</summary>
        public float AccelerationMetersPerSecondSquared = 3f;

        /// <summary>How quickly a car sheds speed, metres per second squared.</summary>
        public float BrakingMetersPerSecondSquared = 6f;

        /// <summary>Centre-to-centre distance a following car keeps from the car ahead.</summary>
        public float MinimumGapMeters = 8f;

        /// <summary>A lane join wider than this is not bridged: the car stops at the lane end instead.</summary>
        public float MaximumConnectorGapMeters = 1.5f;

        /// <summary>
        ///     Retained for serialized-settings compatibility. The lane graph now ends every lane ON its
        ///     welded junction node, so same-node successors are always inside the 1.5 m limit and there is
        ///     no wider "nearby lane start" search to radius. A lane with no joinable successor is a real
        ///     graph defect and is recycled/counted rather than rescued across the gap.
        /// </summary>
        public float JunctionJoinRadiusMeters = 6f;

        /// <summary>A player this far ahead inside the lane corridor stops the car.</summary>
        public float PlayerStopDistanceMeters = 7f;

        /// <summary>Half-width of the corridor around the lane centreline that counts as "in front".</summary>
        public float PlayerCorridorHalfWidthMeters = 2f;

        /// <summary>A junction reservation held longer than this no longer blocks anyone.</summary>
        public float JunctionReservationTimeoutSeconds = 6f;

        /// <summary>Free length a successor lane needs before a car may reserve its junction.</summary>
        public float JunctionExitClearanceMeters = 6f;

        /// <summary>Distance before a lane end at which the car chooses its successor.</summary>
        public float SuccessorLookAheadMeters = 10f;

        /// <summary>Guards the arc-length walk against a chain of zero-length lanes in one step.</summary>
        public int MaximumLaneJoinsPerStep = 2;

        /// <summary>Continuous player block before a car honks; the honk is raised once per block.</summary>
        public float HonkAfterSeconds = 2.5f;

        /// <summary>Continuous player block before a car gives up and starts a U-turn.</summary>
        public float PlayerBlockGiveUpSeconds = 8f;

        /// <summary>Duration of the slow U-turn manoeuvre from the blocked lane onto the twin lane.</summary>
        public float UTurnSeconds = 3f;

        /// <summary>
        ///     How far the car backs up along its lane first. A 180-degree turn between the two lane
        ///     centrelines bulges half the lane width toward the player, so backing up first keeps the
        ///     whole manoeuvre clear of the player standing two metres ahead.
        /// </summary>
        public float UTurnBackUpMeters = 2f;

        /// <summary>Minimum distance the whole U-turn path must keep from the player.</summary>
        public float UTurnPlayerClearanceMeters = 2f;

        /// <summary>Speed the car rejoins the twin lane at when the manoeuvre completes.</summary>
        public float UTurnSpeedMetersPerSecond = 2f;

        /// <summary>
        ///     Minimum seconds between give-up merge retries. A car whose twin merge gap is held keeps
        ///     waiting and retries on this cadence instead of testing every tick.
        /// </summary>
        public float UTurnMergeRetrySeconds = 1f;

        /// <summary>
        ///     How far either side of its projected twin position a blocked car may look for a free gap
        ///     to land its U-turn in.
        /// </summary>
        public float UTurnMergeSearchMeters = 15f;

        /// <summary>Target speed for a road class.</summary>
        public float SpeedFor(RoadClass roadClass)
        {
            return roadClass switch
            {
                RoadClass.Highway => HighwaySpeedMetersPerSecond,
                RoadClass.Arterial => ArterialSpeedMetersPerSecond,
                _ => LocalSpeedMetersPerSecond
            };
        }

        /// <summary>Speed table entry for a lane, resolved through its source polyline's road class.</summary>
        public float SpeedForLane(TrafficLaneGraph graph, System.Collections.Generic.IReadOnlyList<RoadPolyline> roads,
            int laneId)
        {
            if (graph == null || !graph.IsValidLane(laneId)) return LocalSpeedMetersPerSecond;

            var roadIndex = graph.Lanes[laneId].RoadIndex;
            if (roads == null || roadIndex < 0 || roadIndex >= roads.Count) return LocalSpeedMetersPerSecond;

            var road = roads[roadIndex];
            return road == null ? LocalSpeedMetersPerSecond : SpeedFor(road.roadClass);
        }

        /// <summary>True when the settings describe a car that can actually move.</summary>
        public bool IsUsable => MaximumConnectorGapMeters >= 0f
                                && JunctionJoinRadiusMeters >= MaximumConnectorGapMeters
                                && MinimumGapMeters >= 0f
                                && AccelerationMetersPerSecondSquared > 0f
                                && BrakingMetersPerSecondSquared > 0f
                                && HonkAfterSeconds >= 0f
                                && PlayerBlockGiveUpSeconds >= 0f
                                && UTurnSeconds > 0f
                                && UTurnBackUpMeters >= 0f
                                && UTurnPlayerClearanceMeters >= 0f
                                && UTurnSpeedMetersPerSecond >= 0f
                                && UTurnMergeRetrySeconds > 0f
                                && UTurnMergeSearchMeters >= 0f
                                && Mathf.Max(HighwaySpeedMetersPerSecond,
                                    Mathf.Max(ArterialSpeedMetersPerSecond, LocalSpeedMetersPerSecond)) > 0f;
    }
}
