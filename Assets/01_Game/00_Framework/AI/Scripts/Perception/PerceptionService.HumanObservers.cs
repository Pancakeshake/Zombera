// PerceptionService — human NPC observers (survivors, bandits, non-player enemies). They see hostiles and the
// player through the same sight path zombies use, with Perception from UnitStats, and report Trespass when they
// watch the player inside a house that is not player-owned.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Interiors;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        [Header("Human observers")]
        [SerializeField] [Min(1f)] private float _humanObserverSightRange = 18f;
        [SerializeField] [Min(1)] private int _maxHumanLinecastsPerFrame = 16;
        [SerializeField] [Min(0.1f)] private float _playerResolveIntervalSeconds = 2f;

        private readonly List<Unit> _humanObservers = new(32);
        private readonly List<Unit> _humanUnitBuffer = new(64);
        private readonly List<Unit> _humanCandidateBuffer = new(16);
        private readonly Dictionary<int, ObserverTrack> _humanObserverTracks = new();
        private readonly Dictionary<TrespassKey, float> _trespassReports = new();
        private readonly List<TrespassKey> _staleTrespassKeys = new(16);
        private readonly HashSet<int> _humanObserverIds = new();
        private readonly List<int> _staleHumanObserverIds = new(8);
        private Unit _playerUnit;
        private Unit _controlledUnit;
        private float _nextPlayerResolveAt;
        private float _nextHumanRefreshAt;
        private bool _playerInsideHouse;
        private bool _playerHouseOwnedByPlayer;
        private int _playerHouseId;
        private float _nextPlayerHouseResolveAt;

        /// <summary>The unit the player is driving, or the player unit: DirectControl first, then the unit pool.</summary>
        public Unit PlayerOrControlledUnit => ResolvePlayerOrControlled();

        private void SubscribeDirectControl()
        {
            DirectControlRegistry.Changed -= OnDirectControlChanged;
            DirectControlRegistry.Changed += OnDirectControlChanged;
            _controlledUnit = DirectControlRegistry.Current;
        }

        private void UnsubscribeDirectControl()
        {
            DirectControlRegistry.Changed -= OnDirectControlChanged;
            _controlledUnit = null;
        }

        private void OnDirectControlChanged(Unit unit)
        {
            _controlledUnit = unit;
        }

        private void AllocateExtendedState()
        {
            AllocateStealthLights();
            AllocateSquadObservers();
        }

        private void TickHumanObservers(float now)
        {
            if (now >= _nextHumanRefreshAt)
            {
                _nextHumanRefreshAt = now + Mathf.Max(0.1f, _observerRefreshSeconds);
                RefreshHumanObservers();
                ResolvePlayerHouse(now);
                PruneTrespassReports(now);
                TickCivilianTrespass(now);
            }

            if (_humanObservers.Count == 0) return;

            var budget = new PerceptionLinecastBudget(_maxHumanLinecastsPerFrame);
            for (var i = 0; i < _humanObservers.Count; i++)
            {
                var observer = _humanObservers[i];
                if (observer == null || !observer.IsAlive) continue;

                var observerId = ObserverIdOf(observer);
                if (!_humanObserverTracks.TryGetValue(observerId, out var track))
                {
                    track = RentObserverTrack();
                    _humanObserverTracks[observerId] = track;
                }

                if (now < track.NextTurnAt) continue;

                var delta = now - track.LastTurnAt;
                if (delta < 0f) delta = 0f;
                var maxDelta = Mathf.Max(0.05f, _observerIntervalSeconds) * 2f;
                if (delta > maxDelta) delta = maxDelta;

                track.LastTurnAt = now;
                track.NextTurnAt = now + Mathf.Max(0.05f, _observerIntervalSeconds);

                ObserveHuman(observer, observerId, delta, ref budget);
            }
        }

        private void RefreshHumanObservers()
        {
            _humanObservers.Clear();
            _humanObserverIds.Clear();
            var manager = UnitManager.Instance;
            if (manager == null) return;

            manager.GetAllActiveUnits(_humanUnitBuffer);
            for (var i = 0; i < _humanUnitBuffer.Count; i++)
            {
                var unit = _humanUnitBuffer[i];
                if (!IsHumanObserver(unit)) continue;
                _humanObservers.Add(unit);
                _humanObserverIds.Add(ObserverIdOf(unit));
            }

            PruneHumanObserverTracks();
        }

        /// <summary>A dead/despawned human observer must not keep an Alerted row: WorstStateFor is global.</summary>
        private void PruneHumanObserverTracks()
        {
            _staleHumanObserverIds.Clear();
            foreach (var entry in _humanObserverTracks)
            {
                if (!_humanObserverIds.Contains(entry.Key)) _staleHumanObserverIds.Add(entry.Key);
            }

            for (var i = 0; i < _staleHumanObserverIds.Count; i++)
            {
                var id = _staleHumanObserverIds[i];
                Awareness.RemoveObserver(id);
                ReturnHumanObserverTrack(id);
                _anonymousNoise.Remove(id);
            }
        }

        private void ReturnHumanObserverTrack(int observerId)
        {
            if (!_humanObserverTracks.TryGetValue(observerId, out var track)) return;

            _humanObserverTracks.Remove(observerId);
            RecycleObserverTrack(track);
        }

        private static bool IsHumanObserver(Unit unit)
        {
            if (unit == null || !unit.IsAlive) return false;

            switch (unit.Role)
            {
                case UnitRole.Survivor:
                case UnitRole.Bandit:
                case UnitRole.Enemy:
                    return true;
                default:
                    return false;
            }
        }

        private void ObserveHuman(Unit observer, int observerId, float delta, ref PerceptionLinecastBudget budget)
        {
            var manager = UnitManager.Instance;
            if (manager == null) return;

            var sense = BuildHumanSense(observer, observerId);
            _humanCandidateBuffer.Clear();
            manager.FindNearbyEnemies(observer, sense.SightRange, _humanCandidateBuffer);
            AppendPlayerCandidate(observer, sense.SightRange);

            _seenTargetIds.Clear();
            for (var i = 0; i < _humanCandidateBuffer.Count; i++)
            {
                var target = _humanCandidateBuffer[i];
                if (target == null || target == observer || !target.IsAlive) continue;

                var targetId = TargetIdOf(target);
                if (_seenTargetIds.Contains(targetId)) continue;

                var targetPosition = target.transform.position;
                var exposure = BuildExposure(target);
                var visibility = ResolveVisibility(
                    in sense, in exposure, observer.transform.position, targetPosition, ref budget);
                ApplySightTracked(observerId, targetId, visibility, exposure.Position, delta);
                _seenTargetIds.Add(targetId);
            }

            DecayUnseenPairs(observerId, delta);
            TryReportTrespass(observer, observerId, in sense, ref budget);
        }

        private ObserverSense BuildHumanSense(Unit observer, int observerId)
        {
            var position = observer.transform.position;
            return new ObserverSense
            {
                Id = observerId,
                Position = ToPVec2(position),
                FacingYawDegrees = YawDegrees(observer.transform.forward),
                SightRange = Mathf.Max(0.1f, WeatherSightRange(_humanObserverSightRange)),
                PerceptionMultiplier = HumanPerceptionMultiplier(observer.Stats),
                HearingMultiplier = 1f
            };
        }

        private void AppendPlayerCandidate(Unit observer, float sightRange)
        {
            var player = ResolvePlayerOrControlled();
            if (player == null || player == observer || !player.IsAlive) return;
            if ((player.transform.position - observer.transform.position).sqrMagnitude > sightRange * sightRange) return;
            if (!_humanCandidateBuffer.Contains(player)) _humanCandidateBuffer.Add(player);
        }

        private void TryReportTrespass(
            Unit observer,
            int observerId,
            in ObserverSense sense,
            ref PerceptionLinecastBudget budget)
        {
            if (!_playerInsideHouse || _playerHouseOwnedByPlayer) return;

            var player = ResolvePlayerOrControlled();
            if (player == null || player == observer || !player.IsAlive) return;

            var playerPosition = player.transform.position;
            var playerId = TargetIdOf(player);
            var visibility = VisibilityOf(observerId, player);
            if (visibility < Tuning.WitnessMinVisibility)
            {
                var exposure = BuildExposure(player);
                visibility = ResolveVisibility(
                    in sense, in exposure, observer.transform.position, playerPosition, ref budget);
            }

            if (visibility < Tuning.WitnessMinVisibility) return;

            var key = new TrespassKey(observerId, playerId, _playerHouseId);
            // Trespass throttle on the scaled clock: a paused session must not burn the report window.
            var now = GameTime;
            _trespassReports.TryGetValue(key, out var lastReportedAt);
            if (!TrespassThrottleRules.ShouldReport(lastReportedAt, now)) return;

            _trespassReports[key] = now;
            ReportWitnessableAct(player, WitnessKind.Trespass, playerPosition, PerceptionKeys.House(_playerHouseId));
        }

        /// <summary>
        ///     The player's house is resolved once per observer-refresh window (TryGetHouseAt is a registry scan),
        ///     not once per human observer per tick.
        /// </summary>
        private void ResolvePlayerHouse(float now)
        {
            if (now < _nextPlayerHouseResolveAt) return;
            _nextPlayerHouseResolveAt = now + Mathf.Max(0.1f, _observerRefreshSeconds);

            var player = ResolvePlayerOrControlled();
            HouseHandle house = default;
            _playerInsideHouse = player != null && HouseRegistry.TryGetHouseAt(player.transform.position, out house);
            _playerHouseId = _playerInsideHouse ? house.Id : 0;
            _playerHouseOwnedByPlayer = _playerInsideHouse && HouseRegistry.GetOwner(_playerHouseId) == HouseOwner.Player;
        }

        private void PruneTrespassReports(float now)
        {
            if (_trespassReports.Count < 256) return;

            _staleTrespassKeys.Clear();
            foreach (var entry in _trespassReports)
            {
                if (now - entry.Value >= TrespassThrottleRules.WindowSeconds) _staleTrespassKeys.Add(entry.Key);
            }

            for (var i = 0; i < _staleTrespassKeys.Count; i++) _trespassReports.Remove(_staleTrespassKeys[i]);
        }

        /// <summary>Perception attribute -> detection multiplier (the shared core curve, not the shipped legacy bonus).</summary>
        private float HumanPerceptionMultiplier(UnitStats stats)
        {
            if (stats == null || Tuning == null) return 1f;
            return PerceptionSkillModel.DetectionMultiplier(stats.GetStatValue(UnitStatKey.Perception), Tuning);
        }

        /// <summary>DirectControl's unit when it has one, else the first alive Player-role unit (cached briefly).</summary>
        private Unit ResolvePlayerOrControlled()
        {
            var controlled = _controlledUnit;
            if (controlled != null && controlled.IsAlive) return controlled;

            controlled = DirectControlRegistry.Current;
            if (controlled != null && controlled.IsAlive) return controlled;

            if (_playerUnit != null && _playerUnit.IsAlive) return _playerUnit;

            var now = GameTime;
            if (now < _nextPlayerResolveAt) return null;

            _nextPlayerResolveAt = now + Mathf.Max(0.5f, _playerResolveIntervalSeconds);
            var manager = UnitManager.Instance;
            _playerUnit = manager != null ? manager.FindFirstUnitByRole(UnitRole.Player) : null;
            return _playerUnit;
        }

        private void ResetHumanObserverState()
        {
            _humanObservers.Clear();
            _humanUnitBuffer.Clear();
            _humanCandidateBuffer.Clear();
            foreach (var track in _humanObserverTracks.Values) RecycleObserverTrack(track);
            _humanObserverTracks.Clear();
            _humanObserverIds.Clear();
            _staleHumanObserverIds.Clear();
            _trespassReports.Clear();
            _playerUnit = null;
            _controlledUnit = null;
            _nextPlayerResolveAt = 0f;
            _nextHumanRefreshAt = 0f;
            _playerInsideHouse = false;
            _playerHouseOwnedByPlayer = false;
            _playerHouseId = 0;
            _nextPlayerHouseResolveAt = 0f;
        }

        /// <summary>Exact key of one (observer, target, house) trespass report, so the throttle cannot collide.</summary>
        private readonly struct TrespassKey : IEquatable<TrespassKey>
        {
            private readonly int _observerId;
            private readonly int _targetId;
            private readonly int _houseId;

            public TrespassKey(int observerId, int targetId, int houseId)
            {
                _observerId = observerId;
                _targetId = targetId;
                _houseId = houseId;
            }

            public bool Equals(TrespassKey other)
            {
                return _observerId == other._observerId && _targetId == other._targetId && _houseId == other._houseId;
            }

            public override bool Equals(object obj) => obj is TrespassKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = _observerId;
                    hash = hash * 397 ^ _targetId;
                    hash = hash * 397 ^ _houseId;
                    return hash;
                }
            }
        }
    }
}
