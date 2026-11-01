// Guard/police watch host: owns the two standing-job handlers, the observer policy and the perception
// seam. Runs on the scheduler tick, registers/unregisters only changed decisions, maps awareness pushes
// onto the board's reaction API, and republishes threats through WorkManager. Never touches a Unit
// transform except to read a fallback point; the board does the decisions.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed class GuardWatchHost
    {
        private const float EncounterWaryRadiusMeters = 30f;
        private const float LightThreshold01 = 0.15f;

        private readonly WorkManager _host;
        private readonly GuardJobHandler _guard = new();
        private readonly PatrolJobHandler _patrol = new();
        private readonly GuardObserverPolicy _policy = new();
        private readonly PerceptionObserverFeed _feed = new();
        private readonly PerceptionLightQuery _lightQuery;
        private readonly Dictionary<long, Unit> _unitByWorker = new();
        private readonly Dictionary<long, int> _observerByWorker = new();
        private readonly Dictionary<int, long> _workerByObserver = new();
        private readonly Dictionary<long, bool> _highByWorker = new();
        private readonly Dictionary<long, float> _rangeByWorker = new();
        private readonly List<long> _staleScratch = new();

        private bool _attached;
        private int _registeredGeneration = -1;

        public GuardWatchHost(WorkManager host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _lightQuery = new PerceptionLightQuery(_feed);
            _feed.StateChanged += OnPerceptionStateChanged;
        }

        public GuardJobHandler GuardHandler => _guard;

        public PatrolJobHandler PatrolHandler => _patrol;

        public bool IsAttached => _attached;

        /// <summary>Registers both owners and installs the light query on the one board.</summary>
        public void RegisterHandlers()
        {
            _host.RegisterOwnerHandler(JobColumns.Guard, _guard);
            _host.RegisterOwnerHandler(JobColumns.Patrol, _patrol);
            ApplyLightQuery();
        }

        public void Attach()
        {
            if (_attached || !WorkManager.IsWorldSessionActive())
            {
                return;
            }

            _attached = true;
            ApplyLightQuery();
            _feed.Attach();
            SubscribeEncounters();
        }

        public void Detach()
        {
            if (!_attached)
            {
                return;
            }

            _attached = false;
            UnsubscribeEncounters();
            _feed.Detach();
            UnregisterAll();
        }

        /// <summary>Session teardown: Detach plus the board's light query and the feed's own subscription.</summary>
        public void Teardown()
        {
            Detach();
            _feed.StateChanged -= OnPerceptionStateChanged;
            var board = _host.Board;
            if (board != null && ReferenceEquals(board.LightQuery, _lightQuery))
            {
                board.LightQuery = null;
            }
        }

        /// <summary>One scheduler tick, never per frame. Safe in every state, including a missing service.</summary>
        public void Tick()
        {
            if (!_attached || !WorkManager.IsWorldSessionActive())
            {
                return;
            }

            var board = _host.Board;
            if (board == null)
            {
                return;
            }

            _feed.EnsureBound();
            _guard.GameHourNow = GameEnvironment.Hour;
            if (!_feed.IsBound)
            {
                UnregisterAll();
                return;
            }

            // A replaced service has an empty awareness table; re-register every decision on the new one.
            if (_feed.Generation != _registeredGeneration)
            {
                UnregisterAll();
                _registeredGeneration = _feed.Generation;
            }

            _policy.Update(board, _host.RosterWorkers, GameEnvironment.Hour);
            Reconcile();
        }

        public bool TryGetGuardFacing(long workerId, JobId jobId, out float yawDegrees)
        {
            yawDegrees = 0f;
            return !jobId.IsNone &&
                   _guard.TryGetPost(jobId, out _) &&
                   _guard.TryGetFacing(workerId, out yawDegrees);
        }

        // ------------------------------------------------------------------ registration

        private void Reconcile()
        {
            _staleScratch.Clear();
            var decisions = _policy.Decisions;
            for (var i = 0; i < decisions.Count; i++)
            {
                var decision = decisions[i];
                if (!_host.TryGetWorkerUnit(decision.WorkerId, out var unit) || !IsUsable(unit))
                {
                    _staleScratch.Add(decision.WorkerId);
                    continue;
                }

                var high = decision.Priority == GuardObserverPriority.High;
                if (IsUnchanged(decision.WorkerId, unit, high, decision.RangeMeters))
                {
                    continue;
                }

                Register(decision.WorkerId, unit, high, decision.RangeMeters);
            }

            // A member removed from the roster is absent from the decisions list, so catch it from the map too.
            foreach (var pair in _unitByWorker)
            {
                if (!ContainsDecision(decisions, pair.Key))
                {
                    _staleScratch.Add(pair.Key);
                }
            }

            for (var i = 0; i < _staleScratch.Count; i++)
            {
                UnregisterWorker(_staleScratch[i]);
            }
        }

        private static bool ContainsDecision(
            IReadOnlyList<GuardObserverDecision> decisions,
            long workerId)
        {
            for (var i = 0; i < decisions.Count; i++)
            {
                if (decisions[i].WorkerId == workerId)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsUnchanged(long workerId, Unit unit, bool high, float rangeMeters)
        {
            return _unitByWorker.TryGetValue(workerId, out var registered) &&
                   ReferenceEquals(registered, unit) &&
                   _highByWorker.TryGetValue(workerId, out var registeredHigh) &&
                   registeredHigh == high &&
                   _rangeByWorker.TryGetValue(workerId, out var registeredRange) &&
                   Mathf.Abs(registeredRange - rangeMeters) < 0.01f;
        }

        private void Register(long workerId, Unit unit, bool high, float rangeMeters)
        {
            if (_unitByWorker.TryGetValue(workerId, out var previous) && !ReferenceEquals(previous, unit))
            {
                UnregisterWorker(workerId);
            }
            else if (!high && _highByWorker.TryGetValue(workerId, out var wasHigh) && wasHigh)
            {
                // Shift end (High -> Low): drop the watch observer before re-adding the plain one.
                _feed.UnregisterObserver(previous);
            }

            var observerId = _feed.RegisterObserver(unit, high, rangeMeters);
            if (observerId == 0)
            {
                return;
            }

            if (_observerByWorker.TryGetValue(workerId, out var oldObserver))
            {
                _workerByObserver.Remove(oldObserver);
            }

            _unitByWorker[workerId] = unit;
            _observerByWorker[workerId] = observerId;
            _workerByObserver[observerId] = workerId;
            _highByWorker[workerId] = high;
            _rangeByWorker[workerId] = rangeMeters;
        }

        private void UnregisterWorker(long workerId)
        {
            if (!_unitByWorker.TryGetValue(workerId, out var unit))
            {
                return;
            }

            _feed.UnregisterObserver(unit);
            if (_observerByWorker.TryGetValue(workerId, out var observerId))
            {
                _workerByObserver.Remove(observerId);
            }

            _unitByWorker.Remove(workerId);
            _observerByWorker.Remove(workerId);
            _highByWorker.Remove(workerId);
            _rangeByWorker.Remove(workerId);
        }

        private void UnregisterAll()
        {
            _staleScratch.Clear();
            foreach (var pair in _unitByWorker)
            {
                _staleScratch.Add(pair.Key);
            }

            for (var i = 0; i < _staleScratch.Count; i++)
            {
                UnregisterWorker(_staleScratch[i]);
            }

            _staleScratch.Clear();
            _unitByWorker.Clear();
            _observerByWorker.Clear();
            _workerByObserver.Clear();
            _highByWorker.Clear();
            _rangeByWorker.Clear();
            _registeredGeneration = -1;
        }

        private static bool IsUsable(Unit unit) =>
            unit != null && unit.IsAlive && unit.gameObject.activeInHierarchy;

        private void ApplyLightQuery()
        {
            var board = _host.Board;
            if (board != null)
            {
                board.LightQuery = _lightQuery;
            }
        }

        // ------------------------------------------------------------------ awareness pushes

        // StateChanged fires for every observer in the game (zombies and humans too). The dictionary holds
        // only workers this host registered, so everything else is one lookup and out. The observer table
        // already filters targets to zombies or faction-hostile units, so no target role check is needed.
        // Only an on-shift guard/patroller (High) may raise Alert; a Low observer's Alerted is a noise
        // report that stops at Wary, so it cannot pause every job in the squad.
        private void OnPerceptionStateChanged(int observerId, int targetUnitId, AwarenessState state)
        {
            if (!_workerByObserver.TryGetValue(observerId, out var workerId) ||
                !_highByWorker.TryGetValue(workerId, out var high))
            {
                return;
            }

            var reaction = GuardObserverPolicy.MapAwareness(high, state);
            if (reaction == GuardAwarenessReaction.None)
            {
                return;
            }

            var board = _host.Board;
            if (board == null)
            {
                return;
            }

            var point = default(JobVec2);
            if (reaction != GuardAwarenessReaction.Wary)
            {
                if (!_feed.TryGetLastKnown(observerId, targetUnitId, out var position))
                {
                    if (!_host.TryGetWorkerUnit(workerId, out var unit) || unit == null)
                    {
                        return;
                    }

                    position = unit.transform.position;
                }

                point = new JobVec2(position.x, position.z);
            }

            _guard.GameHourNow = GameEnvironment.Hour;
            GuardObserverPolicy.Apply(board, reaction, workerId, point, GameEnvironment.Hour, "perception");
        }

        /// <summary>Read-only probe seam: how many squad workers currently hold an observer slot.</summary>
        internal int RegisteredObserverCount => _observerByWorker.Count;

        /// <summary>Read-only probe seam: the observer id and priority of one registered worker.</summary>
        internal bool TryGetObserverRegistration(
            long workerId,
            out int observerId,
            out GuardObserverPriority priority)
        {
            priority = GuardObserverPriority.Low;
            if (!_observerByWorker.TryGetValue(workerId, out observerId) ||
                !_highByWorker.TryGetValue(workerId, out var high))
            {
                return false;
            }

            priority = high ? GuardObserverPriority.High : GuardObserverPriority.Low;
            return true;
        }

        private void OnBoardThreatSpotted(
            AwarenessKind kind,
            long workerId,
            JobVec2 point,
            ThreatPosture posture) => _host.PublishSquadThreatSpotted(kind, workerId, point, posture);

        private void SubscribeEncounters()
        {
            var bus = CoreEventBus.Instance;
            if (bus == null)
            {
                return;
            }

            bus.Subscribe<CombatEncounterStartedEvent>(OnEncounterStarted);
            var board = _host.Board;
            if (board == null)
            {
                return;
            }

            board.SquadThreatSpotted -= OnBoardThreatSpotted;
            board.SquadThreatSpotted += OnBoardThreatSpotted;
        }

        private void UnsubscribeEncounters()
        {
            CoreEventBus.Instance?.Unsubscribe<CombatEncounterStartedEvent>(OnEncounterStarted);
            var board = _host.Board;
            if (board != null)
            {
                board.SquadThreatSpotted -= OnBoardThreatSpotted;
            }
        }

        // Uses the existing encounter event and the cached roster positions; no physics or scene query.
        private void OnEncounterStarted(CombatEncounterStartedEvent encounter)
        {
            if (!_attached || _host.Board == null || !IsNearSquad(encounter.Position))
            {
                return;
            }

            _host.Board.ReportEncounter(GameEnvironment.Hour, "encounter nearby");
        }

        private bool IsNearSquad(Vector3 position)
        {
            var limitSq = EncounterWaryRadiusMeters * EncounterWaryRadiusMeters;
            var point = new JobVec2(position.x, position.z);
            var roster = _host.RosterWorkers;
            for (var i = 0; i < roster.Count; i++)
            {
                if (roster[i] != null && roster[i].Position.DistanceSq(point) <= limitSq)
                {
                    return true;
                }
            }

            return false;
        }

        private sealed class PerceptionLightQuery : IJobLightQuery
        {
            private readonly PerceptionObserverFeed _feed;

            public PerceptionLightQuery(PerceptionObserverFeed feed)
            {
                _feed = feed;
            }

            public bool IsLit(JobVec2 position) =>
                _feed.SampleLight01(new Vector3(position.X, 0f, position.Z)) >= LightThreshold01;
        }
    }
}
