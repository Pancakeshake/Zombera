using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    /// <summary>Why a car is (or is not) moving this step, for the runtime to report and test.</summary>
    public enum TrafficMotionState : byte
    {
        Running = 0,
        Following = 1,
        WaitingAtJunction = 2,
        StoppedForPlayer = 3,
        LaneEnd = 4,

        /// <summary>A slow timed U-turn away from a player who would not move.</summary>
        TurningAround = 5,

        /// <summary>Braking or waiting for a pedestrian on the car's route (player, squad or civilian).</summary>
        StoppedForPerson = 6
    }

    /// <summary>What the world in front of a car looks like this step; all distances are along its path.</summary>
    public readonly struct TrafficMotionObstacles
    {
        /// <summary>Distance to the nearest car ahead, or <see cref="float.PositiveInfinity" /> when clear.</summary>
        public float GapToLeaderMeters { get; }

        /// <summary>Distance to the player when they are inside the lane corridor ahead, else infinity.</summary>
        public float PlayerGapMeters { get; }

        /// <summary>
        ///     Route distance to the nearest person (squad member or civilian) in the people corridor, or
        ///     infinity when the new search is off or nobody is there.
        /// </summary>
        public float PersonGapMeters { get; }

        /// <summary>True during the resume delay after the last person cleared; brake smoothly, do not flicker.</summary>
        public bool PersonHold { get; }

        /// <summary>True when the junction at this lane's end is held by another car (or has no room).</summary>
        public bool JunctionBlocked { get; }

        /// <summary>
        ///     Lanes currently holding the player. A junction choice skips these while another legal
        ///     successor exists, so no new car joins a queue that is trying to drain. May be null.
        /// </summary>
        public IReadOnlyList<int> PlayerBlockedLaneIds { get; }

        public TrafficMotionObstacles(float gapToLeaderMeters, float playerGapMeters, bool junctionBlocked,
            IReadOnlyList<int> playerBlockedLaneIds = null, float personGapMeters = float.PositiveInfinity,
            bool personHold = false)
        {
            GapToLeaderMeters = gapToLeaderMeters;
            PlayerGapMeters = playerGapMeters;
            JunctionBlocked = junctionBlocked;
            PersonGapMeters = personGapMeters;
            PersonHold = personHold;
            PlayerBlockedLaneIds = playerBlockedLaneIds;
        }

        public static TrafficMotionObstacles Clear => new(float.PositiveInfinity, float.PositiveInfinity, false);
    }

    /// <summary>Where a car ended up and why.</summary>
    public readonly struct TrafficMotionResult
    {
        public Vector3 Position { get; }
        public Vector3 Tangent { get; }
        public float Speed { get; }
        public TrafficMotionState State { get; }

        /// <summary>True when this step chose a continuation from the wider junction-join search.</summary>
        public bool UsedJunctionJoin { get; }

        /// <summary>True when the chosen continuation is the opposite-direction lane of the same road.</summary>
        public bool IsUTurn { get; }

        public TrafficMotionResult(Vector3 position, Vector3 tangent, float speed, TrafficMotionState state,
            bool usedJunctionJoin = false, bool isUTurn = false)
        {
            Position = position;
            Tangent = tangent;
            Speed = speed;
            State = state;
            UsedJunctionJoin = usedJunctionJoin;
            IsUTurn = isUTurn;
        }
    }

    /// <summary>
    ///     Kinematic arc-length lane following for one car: target speed by road class, acceleration and
    ///     braking limits, an 8 m gap to the car ahead (looked at across the next lane join), junction
    ///     yielding and a hard stop for a player standing in the lane. Pure and allocation-free; the runtime
    ///     <c>TrafficSystem</c> owns the tick, the reservation table and the transforms.
    /// </summary>
    public static class TrafficCarMotion
    {
        /// <summary>Distance from a stop line at which a waiting car is snapped onto it.</summary>
        private const float StopLineSnapMeters = 0.2f;

        /// <summary>Half of the 4.5 m car body: the stop margin is measured from its front, not its centre.</summary>
        public const float PersonBodyHalfLengthMeters = 2.25f;

        /// <summary>
        ///     Below this stop-point distance the person stop is already over: report zero immediately
        ///     instead of keeping the braking curve's last ~0.1 m/s while the car is not moving.
        /// </summary>
        public const float PeopleStopDeadZoneMeters = 0.05f;

        /// <summary>
        ///     Advances one car by one tick. The car chooses a successor as it approaches a lane end, then
        ///     obeys the nearest of: the road-class speed limit, the gap to its leader, the junction
        ///     reservation, and the player corridor.
        /// </summary>
        /// <param name="forcedNextLaneId">
        ///     A directed car's next route lane, or -1 for the ordinary random successor policy. The id is
        ///     only adopted when the graph already lists it as a successor, so a broken route stops the car
        ///     instead of teleporting it across a gap.
        /// </param>
        /// <param name="holdAtLaneEnd">
        ///     True on the final lane of a directed route: no successor is chosen, so the car brakes to a
        ///     stop at <paramref name="stopDistanceAlong" /> (or the lane end when that is negative) instead
        ///     of driving on around the graph.
        /// </param>
        /// <param name="stopDistanceAlong">
        ///     Arc position on the current lane where a directed car must park, or a negative value to use
        ///     the lane end. Only read while <paramref name="holdAtLaneEnd" /> is true; the braking curve is
        ///     the same one used for a junction stop line.
        /// </param>
        public static TrafficMotionResult Step(
            TrafficLaneGraph graph,
            IReadOnlyList<RoadPolyline> roads,
            ref TrafficCarKinematics kinematics,
            float deltaTime,
            TrafficMotionSettings settings,
            in TrafficMotionObstacles obstacles,
            int randomValue,
            int forcedNextLaneId = -1,
            bool holdAtLaneEnd = false,
            float stopDistanceAlong = -1f)
        {
            if (graph == null || !graph.IsValidLane(kinematics.LaneId) || settings == null)
                return new TrafficMotionResult(Vector3.zero, Vector3.forward, 0f, TrafficMotionState.LaneEnd);

            var dt = Mathf.Max(0f, deltaTime);
            var lane = graph.Lanes[kinematics.LaneId];
            var usedJunctionJoin = false;
            var isUTurn = false;
            var successorLookAhead = ResolveSuccessorLookAhead(settings);
            if (!holdAtLaneEnd && kinematics.NextLaneId < 0 &&
                kinematics.DistanceAlong + successorLookAhead >= lane.Length)
            {
                if (forcedNextLaneId >= 0 && IsSuccessor(graph, kinematics.LaneId, forcedNextLaneId))
                {
                    kinematics.NextLaneId = forcedNextLaneId;
                    kinematics.NextJoinRadiusMeters = 0f;
                }
                else if (forcedNextLaneId < 0)
                {
                    var choice = TrafficSuccessorPolicy.ChooseNext(graph, kinematics.LaneId, randomValue,
                        settings.MaximumConnectorGapMeters, settings.JunctionJoinRadiusMeters,
                        obstacles.PlayerBlockedLaneIds);
                    if (choice.LaneId >= 0)
                    {
                        kinematics.NextLaneId = choice.LaneId;
                        kinematics.NextJoinRadiusMeters =
                            choice.UsesJunctionJoin ? settings.JunctionJoinRadiusMeters : 0f;
                        usedJunctionJoin = choice.UsesJunctionJoin;
                        isUTurn = choice.IsUTurn;
                    }
                }
            }

            var connectorLimit = Mathf.Max(settings.MaximumConnectorGapMeters,
                kinematics.NextJoinRadiusMeters);
            var laneLimit = holdAtLaneEnd && stopDistanceAlong >= 0f
                ? Mathf.Clamp(stopDistanceAlong, 0f, lane.Length)
                : lane.Length;
            var remainingLane = Mathf.Max(0f, laneLimit - Mathf.Max(0f, kinematics.DistanceAlong));
            var hasNext = graph.IsValidLane(kinematics.NextLaneId);
            var nextGap = hasNext
                ? TrafficSuccessorPolicy.ConnectorGapMeters(graph, kinematics.LaneId, kinematics.NextLaneId)
                : 0f;
            var canJoin = hasNext && nextGap <= connectorLimit;

            var targetSpeed = settings.SpeedForLane(graph, roads, kinematics.LaneId);
            targetSpeed = Mathf.Min(targetSpeed,
                TrafficTurnAhead.ResolveSpeedLimit(graph, kinematics, settings));
            var allowedTravel = float.MaxValue;
            var state = TrafficMotionState.Running;
            var snapToStopLine = false;
            var peopleLimited = false;

            if (!canJoin)
            {
                targetSpeed = Mathf.Min(targetSpeed,
                    SpeedToStop(remainingLane, settings.BrakingMetersPerSecondSquared));
                allowedTravel = remainingLane;
                if (remainingLane <= 0.01f)
                {
                    targetSpeed = 0f;
                    state = TrafficMotionState.LaneEnd;
                }
            }

            if (obstacles.JunctionBlocked && canJoin)
            {
                targetSpeed = Mathf.Min(targetSpeed,
                    SpeedToStop(remainingLane, settings.BrakingMetersPerSecondSquared));
                allowedTravel = remainingLane;
                if (remainingLane <= 1.5f) state = TrafficMotionState.WaitingAtJunction;

                // A car that has crept to within a hand's width of the stop line is placed ON it: letting
                // the braking curve asymptote leaves it visibly short of the junction forever.
                if (remainingLane <= StopLineSnapMeters) snapToStopLine = true;
            }

            var hasPlayerGap = IsFinite(obstacles.PlayerGapMeters);
            if (hasPlayerGap)
            {
                if (settings.PeopleCorridorHalfWidthMeters > 0f)
                {
                    ApplyPeopleStop(obstacles.PlayerGapMeters, kinematics.Speed, settings, isPlayer: true,
                        nameState: true, ref targetSpeed, ref allowedTravel, ref state, ref peopleLimited);
                }
                else
                {
                    targetSpeed = 0f;
                    allowedTravel = Mathf.Min(allowedTravel,
                        Mathf.Max(0f, obstacles.PlayerGapMeters - 2f));
                    state = TrafficMotionState.StoppedForPlayer;
                }
            }

            if (IsFinite(obstacles.PersonGapMeters))
            {
                // Both stops still cap the travel; only the nearer one names the reported state. On a tie
                // the player wins, so the player route keeps its own name.
                var personNearer = !hasPlayerGap || obstacles.PersonGapMeters < obstacles.PlayerGapMeters;
                ApplyPeopleStop(obstacles.PersonGapMeters, kinematics.Speed, settings, isPlayer: false,
                    nameState: personNearer, ref targetSpeed, ref allowedTravel, ref state, ref peopleLimited);
            }
            else if (obstacles.PersonHold)
            {
                // The person is clear but the resume delay has not elapsed: finish the brake smoothly,
                // with no travel cap, so the reported speed does not snap and resume cannot flicker. A
                // finite player gap still names the state.
                targetSpeed = 0f;
                if (!hasPlayerGap) state = TrafficMotionState.StoppedForPerson;
            }

            if (IsFinite(obstacles.GapToLeaderMeters))
            {
                var freeGap = obstacles.GapToLeaderMeters - settings.MinimumGapMeters;
                targetSpeed = Mathf.Min(targetSpeed,
                    SpeedToStop(Mathf.Max(0f, freeGap), settings.BrakingMetersPerSecondSquared));
                allowedTravel = Mathf.Min(allowedTravel, Mathf.Max(0f, freeGap));
                if (freeGap <= 0.01f)
                {
                    targetSpeed = 0f;
                    if (state == TrafficMotionState.Running) state = TrafficMotionState.Following;
                }
            }

            var rate = targetSpeed < kinematics.Speed
                ? settings.BrakingMetersPerSecondSquared
                : settings.AccelerationMetersPerSecondSquared;
            kinematics.Speed = Mathf.MoveTowards(Mathf.Max(0f, kinematics.Speed), Mathf.Max(0f, targetSpeed),
                Mathf.Max(0.01f, rate) * dt);

            var travel = Mathf.Max(0f, kinematics.Speed * dt);
            var capped = travel > allowedTravel;
            if (capped) travel = Mathf.Max(0f, allowedTravel);
            if (snapToStopLine) travel = Mathf.Max(0f, remainingLane);

            // A directed car braking to its park point keeps the speed the braking curve just produced
            // instead of dropping straight to travel/dt: the last fraction of a metre is covered while
            // the reported speed decays at the braking limit, so the park tick never snaps to zero. Only
            // the stop point itself may cap the step; an obstacle keeps the ordinary hard-stop behaviour.
            var directedPark = holdAtLaneEnd && stopDistanceAlong >= 0f &&
                               allowedTravel >= remainingLane - 0.0001f;
            // A person stop already ran the braking curve: when its stop point is what capped the step,
            // keep that curve's speed and let the next ticks decay it, instead of rewriting the speed as
            // travel/dt (the hard snap the old player path had).
            var peoplePark = peopleLimited && capped;
            if (!capped || (!directedPark && !peoplePark))
                kinematics.Speed = dt > 0.00001f ? travel / dt : 0f;

            TrafficArcLength.Advance(graph, ref kinematics, travel, connectorLimit,
                settings.MaximumLaneJoinsPerStep);

            if (!TrafficRoundedPose.TrySample(graph, kinematics,
                    settings.CornerRoundingHalfWindowMeters, out var position, out var tangent))
                return new TrafficMotionResult(Vector3.zero, Vector3.forward, kinematics.Speed,
                    TrafficMotionState.LaneEnd, usedJunctionJoin, isUTurn);

            tangent = TrafficPoseYawLimit.Limit(ref kinematics, tangent,
                settings.MaxPoseYawRateDegreesPerSecond, dt);
            return new TrafficMotionResult(position, tangent, kinematics.Speed, state, usedJunctionJoin,
                isUTurn);
        }

        /// <summary>
        ///     How far before a lane end the successor is chosen. With the turn-rate limit on, a highway car
        ///     needs its full braking distance (about 14 m plus the window) so <see cref="TrafficTurnAhead" />
        ///     can see and brake for the turn; without it the historical 10 m is used, so off is bit-identical.
        /// </summary>
        public static float ResolveSuccessorLookAhead(TrafficMotionSettings settings)
        {
            if (settings == null) return 10f;
            if (settings.MaxHeadingRateDegreesPerSecond <= 0f) return settings.SuccessorLookAheadMeters;
            return Mathf.Max(settings.SuccessorLookAheadMeters, TrafficTurnAhead.ResolveScanDistance(settings));
        }

        /// <summary>
        ///     True when <paramref name="playerPosition" /> is ahead of the car, inside the lane corridor and
        ///     within <paramref name="aheadMeters" />. Horizontal only: a car does not brake for a player on a
        ///     bridge above it.
        /// </summary>
        public static bool IsPlayerInCorridor(Vector3 carPosition, Vector3 tangent, Vector3 playerPosition,
            float aheadMeters, float halfWidthMeters)
        {
            return TryGetPlayerAhead(carPosition, tangent, playerPosition, aheadMeters, halfWidthMeters, out _);
        }

        /// <summary>
        ///     Distance along the car's heading to a player inside the lane corridor, or false when the player
        ///     is behind the car, outside the corridor, or further than <paramref name="aheadMeters" />.
        /// </summary>
        public static bool TryGetPlayerAhead(Vector3 carPosition, Vector3 tangent, Vector3 playerPosition,
            float aheadMeters, float halfWidthMeters, out float aheadDistance)
        {
            aheadDistance = 0f;
            var forward = new Vector3(tangent.x, 0f, tangent.z);
            if (forward.sqrMagnitude < 0.000001f) forward = Vector3.forward;
            else forward.Normalize();

            var offset = new Vector3(playerPosition.x - carPosition.x, 0f, playerPosition.z - carPosition.z);
            var ahead = offset.x * forward.x + offset.z * forward.z;
            if (ahead <= 0f || ahead > Mathf.Max(0.01f, aheadMeters)) return false;

            var lateral = Mathf.Abs(offset.x * forward.z - offset.z * forward.x);
            if (lateral > Mathf.Max(0f, halfWidthMeters)) return false;

            aheadDistance = ahead;
            return true;
        }

        /// <summary>
        ///     Brakes for a person on the route: the stop point is the gap less the body margin and the
        ///     existing stop-line curve supplies the target speed, and the step's travel is hard-capped at
        ///     the stop point so nobody is driven through. When that cap is the binding one the reported
        ///     speed keeps the braking-curve value instead of being rewritten as travel/dt, so a person seen
        ///     in time produces no single-step speed jump at the final stop. <paramref name="nameState" /> is
        ///     false when the other kind of obstacle is nearer and already named the reported state.
        /// </summary>
        private static void ApplyPeopleStop(float gapMeters, float speedMetersPerSecond,
            TrafficMotionSettings settings, bool isPlayer, bool nameState, ref float targetSpeed,
            ref float allowedTravel, ref TrafficMotionState state, ref bool peopleLimited)
        {
            var braking = Mathf.Max(0.1f, settings.BrakingMetersPerSecondSquared);
            var stopPoint = Mathf.Max(0f, gapMeters - Mathf.Max(0f, settings.PeopleStopMarginMeters) -
                                            PersonBodyHalfLengthMeters);
            if (nameState)
                state = isPlayer ? TrafficMotionState.StoppedForPlayer : TrafficMotionState.StoppedForPerson;
            if (stopPoint <= PeopleStopDeadZoneMeters)
            {
                // At (or past) the stop point there is nothing left to brake out: ask for zero and let the
                // ordinary braking rate carry the last fraction down, so a gap flickering by 1 mm cannot
                // re-arm a 0.1 m/s crawl and the reported speed still never jumps.
                targetSpeed = 0f;
                allowedTravel = 0f;
                peopleLimited = true;
                return;
            }

            targetSpeed = Mathf.Min(targetSpeed, SpeedToStop(stopPoint, braking));
            if (stopPoint <= allowedTravel) peopleLimited = true;
            allowedTravel = Mathf.Min(allowedTravel, stopPoint);
        }

        /// <summary>Fastest speed from which the car can still stop within <paramref name="distanceMeters" />.</summary>
        public static float SpeedToStop(float distanceMeters, float brakingMetersPerSecondSquared)
        {
            var braking = Mathf.Max(0.1f, brakingMetersPerSecondSquared);
            return Mathf.Sqrt(2f * braking * Mathf.Max(0f, distanceMeters));
        }

        private static bool IsSuccessor(TrafficLaneGraph graph, int laneId, int candidateLaneId)
        {
            var successors = graph.GetSuccessors(laneId);
            for (var i = 0; i < successors.Count; i++)
            {
                if (successors[i].LaneId == candidateLaneId) return true;
            }

            return false;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsPositiveInfinity(value) && value < float.MaxValue * 0.5f;
        }
    }
}
