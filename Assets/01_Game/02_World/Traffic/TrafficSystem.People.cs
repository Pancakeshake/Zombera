using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Vehicles;
using Zombera.Systems;
using Zombera.World.Crowd;

namespace Zombera.World.Traffic
{
    // The Unity binding half of "cars stop for people": fill the simulation's reusable people list from
    // the cached squad roster and the crowd's active civilians. Roster and scene lookups are cached and
    // retried at most once a second, never per frame.
    public sealed partial class TrafficSystem
    {
        private readonly List<TrafficPerson> _people = new(64);
        private Unit _playerUnit;
        private SquadManager _squadManager;
        private CivilianCrowdSystem _crowd;
        private float _nextPeopleSourceSearchTime;

        /// <summary>True while the player is seated in a vehicle, so their body is not a pedestrian.</summary>
        private bool IsPlayerSeated()
        {
            return _playerUnit != null && VehicleOccupancy.IsSeated(_playerUnit);
        }

        /// <summary>
        ///     One line of the tick: refills the reused list, then hands it to the simulation (null when the
        ///     feature is switched off, which restores the old player-box-only behaviour).
        /// </summary>
        private void FillTrafficPeople()
        {
            if (_simulation == null) return;
            if (_peopleCorridorHalfWidthMeters <= 0f)
            {
                _simulation.SetPeople(null);
                return;
            }

            _people.Clear();
            RefreshPeopleSources();
            AppendLivingSquad();
            if (_crowd != null) _crowd.TryFillTrafficPeople(_people);
            _simulation.SetPeople(_people);
        }

        /// <summary>
        ///     Resolves the squad manager and crowd system at most once a second, and only while a reference
        ///     is still missing, so no frame ever runs an unbounded scene search.
        /// </summary>
        private void RefreshPeopleSources()
        {
            if (Time.unscaledTime < _nextPeopleSourceSearchTime) return;
            _nextPeopleSourceSearchTime = Time.unscaledTime + 1f;

            if (_squadManager == null) _squadManager = FindFirstObjectByType<SquadManager>();
            if (_crowd == null) _crowd = FindFirstObjectByType<CivilianCrowdSystem>();
        }

        /// <summary>
        ///     Living squad members: skip the dead, anyone seated in a vehicle, detached transforms and the
        ///     player, whose body is already the player route rather than a pedestrian. The player carries a
        ///     <c>SquadMember</c> too, so without this the same body is fed to the people list and the person
        ///     branch overwrites <c>StoppedForPlayer</c>.
        /// </summary>
        private void AppendLivingSquad()
        {
            if (_squadManager == null) return;

            var members = _squadManager.SquadMembers;
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member == null) continue;

                var unit = member.Unit;
                if (unit == null) continue;

                // Same reference RefreshPlayerTransform caches; ReferenceEquals keeps a destroyed-but-still
                // referenced unit from being mistaken for a different one.
                var isPlayer = ReferenceEquals(unit, _playerUnit);
                if (!TrafficSimulation.CountsAsTrafficPerson(unit.IsAlive, VehicleOccupancy.IsSeated(unit),
                        isPlayer)) continue;

                var body = unit.transform;
                if (body == null) continue;

                // The squad has no stored horizontal velocity, so prediction is left to the crowd walkers.
                _people.Add(new TrafficPerson(body.position, Vector3.zero));
            }
        }
    }
}
