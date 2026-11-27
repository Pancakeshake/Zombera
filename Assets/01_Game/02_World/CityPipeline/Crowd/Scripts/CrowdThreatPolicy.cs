using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     One active combat threat: the encounter id plus the fight point the crowd reacts to.
    ///     <see cref="StartedAtSeconds"/> is the host's simulation clock, never wall time.
    /// </summary>
    public readonly struct CrowdThreat
    {
        public CrowdThreat(int encounterId, Vector2 position, float radiusMeters, float startedAtSeconds)
        {
            EncounterId = encounterId;
            Position = position;
            RadiusMeters = radiusMeters;
            StartedAtSeconds = startedAtSeconds;
        }

        public int EncounterId { get; }
        public Vector2 Position { get; }
        public float RadiusMeters { get; }
        public float StartedAtSeconds { get; }
    }

    /// <summary>
    ///     One finite point threat from a resolved direct attack. It has no encounter id: every
    ///     attack is its own pulse, so overlapping attacks expire independently.
    /// </summary>
    public readonly struct CrowdThreatPulse
    {
        public CrowdThreatPulse(Vector2 position, float radiusMeters, float expiresAtSeconds)
        {
            Position = position;
            RadiusMeters = radiusMeters;
            ExpiresAtSeconds = expiresAtSeconds;
        }

        public Vector2 Position { get; }
        public float RadiusMeters { get; }
        public float ExpiresAtSeconds { get; }
    }

    /// <summary>
    ///     Tiny deterministic threat policy shared by the Unity crowd host and the offline replay.
    ///     Tracks active encounters and finite direct-attack pulses and owns the threat gait until
    ///     the calm window expires.
    /// </summary>
    /// <remarks>
    ///     The policy is deterministic for a given (tick clock, civilian positions, active threats):
    ///     no RNG, no wall clock, no scene queries. Trajectories still differ between Unity and replay
    ///     because each host supplies its own seed, delta time and spawn focus.
    /// </remarks>
    public sealed class CrowdThreatPolicy
    {
        /// <summary>Radius reused from the existing fight-witness rule (WeaponWitnessRules 30 m).</summary>
        public const float DefaultRadiusMeters = 30f;

        /// <summary>Seconds a civilian keeps running after the last threat tick it was close to.</summary>
        public const float DefaultCalmSeconds = 8f;

        /// <summary>Safety expiry for a fight whose end event never arrives.</summary>
        public const float DefaultMaxThreatAgeSeconds = 120f;

        /// <summary>
        ///     Direct attacks have no end event. One second is long enough for the next crowd step to
        ///     see it at normal frame rates, and short of the 8 s calm that keeps the run going.
        /// </summary>
        public const float DefaultPulseSeconds = 1f;

        private readonly List<CrowdThreat> _threats = new();
        private readonly List<CrowdThreatPulse> _pulses = new();

        private readonly Dictionary<int, float> _calmUntil = new();
        private readonly List<int> _stale = new();
        private CrowdSimulation _simulation;

        public float CalmSeconds = DefaultCalmSeconds;
        public float MaxThreatAgeSeconds = DefaultMaxThreatAgeSeconds;
        public float PulseSeconds = DefaultPulseSeconds;

        public int ActiveThreatCount => _threats.Count;
        public int ActivePulseCount => _pulses.Count;

        /// <summary>Calm deadlines currently tracked; drops to zero after a despawned civilian expires.</summary>
        public int CalmDeadlineCount => _calmUntil.Count;

        /// <summary>Adds or refreshes one fight. Repeated calls for the same encounter update it.</summary>
        public bool Report(int encounterId, Vector2 position, float nowSeconds, float radiusMeters)
        {
            if (TryRefresh(encounterId, position, nowSeconds, radiusMeters)) return true;

            _threats.Add(new CrowdThreat(encounterId, position, radiusMeters, nowSeconds));
            return true;
        }

        /// <summary>
        ///     Adds one finite direct-attack threat. Each call is independent and owns no encounter id,
        ///     so concurrent direct attacks can overlap without colliding with id 0 or with a fight.
        /// </summary>
        public void Pulse(Vector2 position, float nowSeconds, float radiusMeters)
        {
            _pulses.Add(new CrowdThreatPulse(position, radiusMeters, nowSeconds + Mathf.Max(0f, PulseSeconds)));
        }

        /// <summary>
        ///     Moves a fight this host already reported. Returns false for an unknown encounter, so
        ///     a start this host missed cannot be created by a tick. Direct id-0 hits use
        ///     <see cref="Pulse"/> instead.
        /// </summary>
        public bool TryRefresh(int encounterId, Vector2 position, float nowSeconds, float radiusMeters)
        {
            for (var i = 0; i < _threats.Count; i++)
            {
                if (_threats[i].EncounterId != encounterId) continue;
                _threats[i] = new CrowdThreat(encounterId, position, radiusMeters, nowSeconds);
                return true;
            }

            return false;
        }

        /// <summary>Ends one fight; nearby civilians clear after <see cref="CalmSeconds"/>.</summary>
        public bool End(int encounterId)
        {
            for (var i = 0; i < _threats.Count; i++)
            {
                if (_threats[i].EncounterId != encounterId) continue;
                _threats.RemoveAt(i);
                return true;
            }

            return false;
        }

        /// <summary>
        ///     Applies the policy to every active civilian. Call after <see cref="CrowdSimulation.Step"/>
        ///     so positions are current. Returns the number of civilians fleeing after this step.
        /// </summary>
        public int Step(CrowdSimulation simulation, float nowSeconds)
        {
            if (simulation == null) return 0;

            if (!ReferenceEquals(_simulation, simulation))
            {
                _calmUntil.Clear();
                _simulation = simulation;
            }

            ExpireThreats(nowSeconds);
            ExpirePulses(nowSeconds);
            if (_threats.Count == 0 && _pulses.Count == 0 && _calmUntil.Count == 0) return 0;

            var fleeing = 0;
            var civilians = simulation.Civilians;
            for (var i = 0; i < civilians.Count; i++)
            {
                var civilian = civilians[i];
                if (TryGetNearestThreat(civilian, out var nearestThreat))
                {
                    _calmUntil[civilian.Id] = nowSeconds + CalmSeconds;
                    simulation.SetThreatFleeing(civilian.Id, true, nearestThreat);
                    fleeing++;
                    continue;
                }

                if (civilian.Walker == null || !civilian.Walker.IsThreatFleeing)
                {
                    _calmUntil.Remove(civilian.Id);
                    continue;
                }

                // Only clear a run this policy armed. StealthActions and dialogue use the walker's
                // other flee source; it stays set through this path.
                if (!_calmUntil.TryGetValue(civilian.Id, out var until)) continue;
                if (nowSeconds < until)
                {
                    fleeing++;
                    continue;
                }

                simulation.SetThreatFleeing(civilian.Id, false, default);
                _calmUntil.Remove(civilian.Id);
            }

            PruneStale(simulation, nowSeconds);
            return fleeing;
        }

        /// <summary>
        ///     Drops a calm deadline whose civilian has already left the simulation. Despawned civilians
        ///     do not appear in the active loop, so without this an entry would live for the process.
        /// </summary>
        private void PruneStale(CrowdSimulation simulation, float nowSeconds)
        {
            if (_calmUntil.Count == 0) return;

            _stale.Clear();
            foreach (var pair in _calmUntil)
            {
                if (pair.Value > nowSeconds) continue;
                if (!HasActiveCivilian(simulation, pair.Key)) _stale.Add(pair.Key);
            }

            for (var i = 0; i < _stale.Count; i++) _calmUntil.Remove(_stale[i]);
        }

        private static bool HasActiveCivilian(CrowdSimulation simulation, int civilianId)
        {
            var civilians = simulation.Civilians;
            for (var i = 0; i < civilians.Count; i++)
                if (civilians[i].Id == civilianId) return true;
            return false;
        }

        /// <summary>Forgets every fight and pulse; calm deadlines stay so a re-enable still ends a run it armed.</summary>
        public void Clear()
        {
            _threats.Clear();
            _pulses.Clear();
        }

        private bool TryGetNearestThreat(CrowdSimCivilian civilian, out Vector2 nearest)
        {
            nearest = default;
            var bestSquared = float.MaxValue;
            var found = false;

            var position = civilian.Position;
            for (var i = 0; i < _threats.Count; i++)
            {
                var threat = _threats[i];
                var dx = position.x - threat.Position.x;
                var dz = position.z - threat.Position.y;
                var distanceSquared = dx * dx + dz * dz;
                if (distanceSquared > threat.RadiusMeters * threat.RadiusMeters) continue;
                if (distanceSquared >= bestSquared) continue;

                bestSquared = distanceSquared;
                nearest = threat.Position;
                found = true;
            }

            for (var i = 0; i < _pulses.Count; i++)
            {
                var pulse = _pulses[i];
                var dx = position.x - pulse.Position.x;
                var dz = position.z - pulse.Position.y;
                var distanceSquared = dx * dx + dz * dz;
                if (distanceSquared > pulse.RadiusMeters * pulse.RadiusMeters) continue;
                if (distanceSquared >= bestSquared) continue;

                bestSquared = distanceSquared;
                nearest = pulse.Position;
                found = true;
            }

            return found;
        }

        private void ExpirePulses(float nowSeconds)
        {
            for (var i = _pulses.Count - 1; i >= 0; i--)
            {
                if (nowSeconds < _pulses[i].ExpiresAtSeconds) continue;
                _pulses.RemoveAt(i);
            }
        }

        private void ExpireThreats(float nowSeconds)
        {
            if (MaxThreatAgeSeconds <= 0f) return;

            for (var i = _threats.Count - 1; i >= 0; i--)
            {
                if (nowSeconds - _threats[i].StartedAtSeconds <= MaxThreatAgeSeconds) continue;
                _threats.RemoveAt(i);
            }
        }
    }
}
