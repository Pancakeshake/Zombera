using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    // The pedestrian half of the traffic tick: the reusable people list the host fills, the route search
    // for the nearest person and the resume delay that stops a block from flickering. The player keeps the
    // old straight box unless the new corridor is switched on, so an untouched simulation is bit-identical.
    public sealed partial class TrafficSimulation
    {
        private IReadOnlyList<TrafficPerson> _people;

        /// <summary>
        ///     Replaces the people list the next step reads. The host owns and reuses the list; null (the
        ///     default) means nobody but the player is considered. The search is additionally off while
        ///     <see cref="TrafficMotionSettings.PeopleCorridorHalfWidthMeters" /> is zero.
        /// </summary>
        public void SetPeople(IReadOnlyList<TrafficPerson> people)
        {
            _people = people;
        }

        private bool PeopleSearchEnabled => _settings.Motion.PeopleCorridorHalfWidthMeters > 0f;

        /// <summary>
        ///     Whether one squad body may enter the people list. Pure so the player-exclusion rule is
        ///     testable without a scene: the player's unit also carries a <c>SquadMember</c> for the roster
        ///     and control-swap, so the binding must name it as the player and not as a pedestrian.
        /// </summary>
        public static bool CountsAsTrafficPerson(bool isAlive, bool isSeated, bool isPlayer)
        {
            return isAlive && !isSeated && !isPlayer;
        }

        /// <summary>
        ///     Gap to the player on the lane ROUTE when the people search is on, or the historical straight
        ///     box when it is off. The player block semantics do not change either way.
        /// </summary>
        private float ResolvePlayerGap(TrafficSimCar car, bool hasPlayer, Vector3 playerPosition)
        {
            if (!hasPlayer) return float.PositiveInfinity;
            if (!PeopleSearchEnabled)
                return ResolvePlayerBoxGap(car, hasPlayer, playerPosition);

            var motion = _settings.Motion;
            return TrafficPeopleAhead.TryFindNearest(_graph, car.Kinematics, playerPosition,
                ResolvePeopleScanDistance(car, motion), motion.PeopleCorridorHalfWidthMeters,
                out var gap)
                ? gap
                : float.PositiveInfinity;
        }

        /// <summary>
        ///     Gap to the nearest squad member or civilian on the route, or infinity. Once a person has been
        ///     seen the resume delay is armed; when they clear, the car brakes out the delay instead of
        ///     jumping back to speed.
        /// </summary>
        private float ResolvePersonGap(TrafficSimCar car, float deltaTime, out Vector3 personPosition,
            out bool hold)
        {
            personPosition = default;
            hold = false;
            var motion = _settings.Motion;
            if (!PeopleSearchEnabled)
            {
                car.PersonHoldSeconds = 0f;
                return float.PositiveInfinity;
            }

            if (_people != null && _people.Count > 0 && TrafficPeopleAhead.TryFindNearest(
                    _graph, car.Kinematics, _people, ResolvePeopleScanDistance(car, motion),
                    motion.PeopleCorridorHalfWidthMeters, motion.PeoplePredictionSeconds, out var gap,
                    out personPosition))
            {
                car.PersonHoldSeconds = Mathf.Max(0f, motion.PeopleResumeDelaySeconds);
                car.PersonSeenPosition = personPosition;
                return gap;
            }

            car.PersonHoldSeconds = Mathf.Max(0f, car.PersonHoldSeconds - Mathf.Max(0f, deltaTime));
            if (car.PersonHoldSeconds <= 0f) return float.PositiveInfinity;

            hold = true;
            personPosition = car.PersonSeenPosition;
            return float.PositiveInfinity;
        }

        /// <summary>
        ///     Braking distance from the car's current speed plus the full stop offset and a small
        ///     allowance, so a person is seen before the braking curve needs them. The old
        ///     <c>PeopleAheadMarginMeters</c> alone (4 m) was shorter than the 4.75 m stop offset, so the
        ///     scan found the person only after the last point the car could stop at the margin and the hard
        ///     travel cap did the rest.
        /// </summary>
        private static float ResolvePeopleScanDistance(TrafficSimCar car, TrafficMotionSettings motion)
        {
            var speed = Mathf.Max(0f, car.Kinematics.Speed);
            var braking = Mathf.Max(0.1f, motion.BrakingMetersPerSecondSquared);
            var stopOffset = Mathf.Max(0f, motion.PeopleStopMarginMeters) +
                             TrafficCarMotion.PersonBodyHalfLengthMeters;
            var allowance = Mathf.Max(Mathf.Max(0f, motion.PeopleAheadMarginMeters), stopOffset + 0.25f);
            return Mathf.Max(motion.PlayerStopDistanceMeters,
                speed * speed / (2f * braking) + allowance);
        }
    }
}
