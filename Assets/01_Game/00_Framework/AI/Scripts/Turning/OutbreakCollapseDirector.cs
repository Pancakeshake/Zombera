// OutbreakCollapseDirector.cs
// Runtime owner of the outbreak collapse budget. It ticks every few seconds, flattens the opt-in
// candidate registry into a reused buffer, asks the pure core how many collapses are owed, then kills
// the drawn NPCs. A collapse is an ordinary death, so DeathTurnService turns the body afterwards.

#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

#endregion

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Makes a seeded, budgeted subset of the registered living NPCs fall during the outbreak. The
    ///     component never searches the scene: candidates register themselves, and the player position is
    ///     re-resolved from the unit registry at most once per second.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class OutbreakCollapseDirector : MonoBehaviour
    {
        private const int InitialCapacity = 32;
        private const float PlayerResolveIntervalSeconds = 1f;

        private static readonly List<OutbreakCollapseCandidate> Registered = new(InitialCapacity);

        [Header("Cadence")]
        [Tooltip("Seconds between budget ticks.")]
        [SerializeField, Min(0.01f)] private float _tickSeconds = 5f;

        [Header("Daily collapse fraction by outbreak phase")]
        [SerializeField, Range(0f, 1f)] private float _fractionIncipient = 0.05f;
        [SerializeField, Range(0f, 1f)] private float _fractionEscalating = 0.15f;
        [SerializeField, Range(0f, 1f)] private float _fractionSaturated = 0.30f;

        [Header("Limits")]
        [Tooltip("Hard cap per tick, so a bad budget cannot cause a burst.")]
        [SerializeField, Min(0)] private int _maxCollapsesPerTick = 2;
        [SerializeField] private bool _allowSquad;
        [Tooltip("Candidates closer than this to the player are skipped. 0 disables the check.")]
        [SerializeField, Min(0f)] private float _minPlayerDistance;

        [Tooltip("0 derives one seed when the director is first enabled.")]
        [SerializeField] private int _seed;

        // Reused every tick: the parallel lists keep a stable index between the data snapshot (read by
        // the pure picker) and the live component (needed to mark and kill it).
        private readonly List<CollapseCandidateData> _buffer = new(InitialCapacity);
        private readonly List<OutbreakCollapseCandidate> _candidates = new(InitialCapacity);

        private System.Random _random;
        private Transform _player;
        private float _nextPlayerResolveAt;
        private float _tickAccumulator;
        private int _doneToday;
        private int _lastDay = int.MinValue;
        private int _derivedSeed;

        /// <summary>Registers a candidate; called from the candidate's OnEnable.</summary>
        internal static void Register(OutbreakCollapseCandidate candidate)
        {
            if (candidate == null || Registered.Contains(candidate)) return;

            Registered.Add(candidate);
        }

        /// <summary>Swap-removes a candidate; called from the candidate's OnDisable.</summary>
        internal static void Unregister(OutbreakCollapseCandidate candidate)
        {
            var index = Registered.IndexOf(candidate);
            if (index < 0) return;

            var last = Registered.Count - 1;
            Registered[index] = Registered[last];
            Registered.RemoveAt(last);
        }

        private void OnEnable()
        {
            _tickAccumulator = 0f;
            _nextPlayerResolveAt = 0f;
            _player = null;

            var seed = _seed;
            if (seed == 0)
            {
                if (_derivedSeed == 0)
                {
                    _derivedSeed = System.Environment.TickCount;
                    if (_derivedSeed == 0) _derivedSeed = 1;
                }

                seed = _derivedSeed;
            }

            _random = new System.Random(seed);
        }

        private void Update()
        {
            _tickAccumulator += Time.deltaTime;

            var interval = Mathf.Max(0.01f, _tickSeconds);
            if (_tickAccumulator < interval) return;

            _tickAccumulator -= interval;
            if (_tickAccumulator < 0f) _tickAccumulator = 0f;

            Tick();
        }

        private void Tick()
        {
            if (!OutbreakGate.AllowsSpawning) return;

            var day = OutbreakGate.CurrentDay;
            if (day != _lastDay)
            {
                _lastDay = day;
                _doneToday = 0;
            }

            var playerPosition = ReadPlayerPosition(out var hasPlayer);
            var count = BuildCandidates(hasPlayer, playerPosition);
            if (count == 0) return;

            var phase = OutbreakGate.CurrentPhase;
            var fraction = CollapseBudget.FractionForPhase(
                phase, _fractionIncipient, _fractionEscalating, _fractionSaturated);
            if (fraction <= 0f) return;

            var owed = CollapseBudget.Owed(
                count, fraction, OutbreakGate.SpawnRateMultiplier, ReadElapsedDayFraction(), _doneToday);
            var collapses = Mathf.Min(owed, Mathf.Max(0, _maxCollapsesPerTick));
            if (collapses <= 0) return;

            for (var i = 0; i < collapses; i++)
            {
                var picked = CollapsePicker.Pick(
                    _buffer, (int)phase, _allowSquad, _minPlayerDistance, _random.NextDouble());
                if (picked < 0) return;

                Collapse(picked);
            }
        }

        private int BuildCandidates(bool hasPlayer, Vector3 playerPosition)
        {
            _buffer.Clear();
            _candidates.Clear();

            for (var i = 0; i < Registered.Count; i++)
            {
                var candidate = Registered[i];
                if (candidate == null) continue;

                var health = candidate.Health;
                if (health == null || health.IsDead) continue;

                var role = candidate.Role;
                var sqrDistance = hasPlayer
                    ? (candidate.transform.position - playerPosition).sqrMagnitude
                    : float.MaxValue;

                _buffer.Add(new CollapseCandidateData(
                    _buffer.Count,
                    candidate.Weight,
                    (int)candidate.EarliestPhase,
                    candidate.Exempt,
                    role == UnitRole.Player,
                    role == UnitRole.SquadMember,
                    candidate.HasCollapsed,
                    sqrDistance));
                _candidates.Add(candidate);
            }

            return _buffer.Count;
        }

        private void Collapse(int index)
        {
            var candidate = _candidates[index];
            if (candidate == null || candidate.HasCollapsed) return;

            var health = candidate.Health;
            var unitId = candidate.UnitId;
            var position = candidate.transform.position;

            candidate.HasCollapsed = true;
            _buffer[index] = _buffer[index].AsCollapsed();
            if (health == null || health.IsDead) return;

            _doneToday++;
            var personId = PopulationPersonId.Of(candidate);

            // Kill() is the public no-argument kill; it calls Die(), which publishes UnitDeathEvent.
            health.Kill();
            CoreEventBus.PublishGlobal(new UnitCollapsedEvent
            {
                UnitId = unitId,
                PersonId = personId,
                Position = position
            });
        }

        private Vector3 ReadPlayerPosition(out bool hasPlayer)
        {
            var now = Time.unscaledTime;

            if (_player == null || now >= _nextPlayerResolveAt)
            {
                _player = null;

                if (UnitManager.HasInstance)
                {
                    var player = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
                    if (player != null) _player = player.transform;
                }

                _nextPlayerResolveAt = now + PlayerResolveIntervalSeconds;
            }

            hasPlayer = _player != null;
            return hasPlayer ? _player.position : Vector3.zero;
        }

        private static float ReadElapsedDayFraction()
        {
            var clock = Zombera.Environment.DayNightController.Instance;
            if (clock != null) return Mathf.Clamp01(clock.NormalizedTime);
            // No reachable clock: treat the day as spent rather than stalling the budget forever.
            return 1f;
        }
    }
}
