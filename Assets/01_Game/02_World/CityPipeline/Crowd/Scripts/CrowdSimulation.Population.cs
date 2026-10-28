using System;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     The population seam of the crowd: an optional exact count, identified spawn requests, a per-person
    ///     despawn callback and a per-request cancellation callback. Every member is idle while the null
    ///     inputs are used, so the old outbreak-driven behaviour is bit-for-bit unchanged.
    /// </summary>
    /// <remarks>
    ///     Requests live in a preallocated ring buffer, so neither enqueueing, cancelling nor the normal
    ///     spawn step allocates. A request is accepted only if it can end: it is consumed by exactly one spawn
    ///     (and later one <see cref="PersonDespawned" />) or removed by exactly one
    ///     <see cref="SpawnRequestCancelled" />.
    /// </remarks>
    public sealed partial class CrowdSimulation
    {
        /// <summary>Upper bound of <see cref="MaxCivilians" />; the runtime cap never exceeds it.</summary>
        public const int MaxCivilianCapacity = 64;

        /// <summary>Entries the spawn-request ring holds; larger than the population layer needs.</summary>
        public const int SpawnRequestCapacity = 64;

        /// <summary>
        ///     Radius around a requested position searched for a sidewalk spawn sample. A road-centre hint
        ///     still lands on the sidewalk that runs alongside it, while a hint in open ground keeps the
        ///     ordinary ring search.
        /// </summary>
        private const float RequestedPositionRadiusMeters = 12f;

        private readonly CrowdSpawnRequest[] _spawnRequests = new CrowdSpawnRequest[SpawnRequestCapacity];
        private int _spawnRequestHead;
        private int _spawnRequestCount;

        /// <summary>
        ///     Optional exact population target. Null (the default) keeps the outbreak budget
        ///     <c>max × (1 − progress)</c>; a value is clamped to <see cref="MaxCivilians" />. Takes effect on
        ///     the next step.
        /// </summary>
        public int? DesiredCount { get; set; }

        /// <summary>
        ///     Runtime population cap, clamped to [0, <see cref="MaxCivilianCapacity" />]. It writes straight
        ///     through to the pure settings, so the next step resolves the target against it.
        /// </summary>
        public int MaxCivilians
        {
            get => Mathf.Clamp(_settings.MaxCivilians, 0, MaxCivilianCapacity);
            set => _settings.MaxCivilians = Mathf.Clamp(value, 0, MaxCivilianCapacity);
        }

        /// <summary>Spawn requests queued and not yet consumed by the spawn step.</summary>
        public int PendingSpawnCount => _spawnRequestCount;

        /// <summary>
        ///     Raised exactly once for every agent with <c>personId ≥ 0</c> that leaves the simulation:
        ///     despawn radius, outbreak thinning, <see cref="Reset" /> (pool return) or
        ///     <see cref="MarkDead" />. <c>alive</c> is false only for <see cref="MarkDead" />; anonymous
        ///     agents (personId −1) never raise it.
        /// </summary>
        public event Action<int, Vector2, bool> PersonDespawned;

        /// <summary>
        ///     Raised exactly once for every accepted identified spawn request that never spawns:
        ///     <see cref="CancelSpawn" />, <see cref="Reset" /> / graph rebuild, an outbreak target of 0, or
        ///     <see cref="CrowdSimulationSettings.SpawnRequestTimeoutSeconds" />. Anonymous requests
        ///     (personId &lt; 0) never raise it.
        /// </summary>
        public event Action<int> SpawnRequestCancelled;

        /// <summary>
        ///     Queues an identified civilian for the normal spawn step. <paramref name="personId" /> −1 is
        ///     anonymous; <paramref name="bodyId" /> null picks a random catalog body; a non-null position
        ///     inside the spawn ring spawns on the nearest sidewalk sample (otherwise the ordinary ring
        ///     search runs). Returns false when the request ring is full, or when a non-null body id cannot
        ///     be resolved by the catalog (counted in <see cref="CrowdRejectionCounts.UnknownBody" />).
        /// </summary>
        public bool EnqueueSpawn(int personId, string bodyId, Vector2? positionXZ)
        {
            if (_spawnRequestCount >= _spawnRequests.Length)
            {
                _rejections.QueueFull++;
                return false;
            }

            if (bodyId != null && !CanResolveBodyId(bodyId))
            {
                _rejections.UnknownBody++;
                return false;
            }

            var index = IndexAt(_spawnRequestCount);
            _spawnRequests[index] = new CrowdSpawnRequest(personId, bodyId, positionXZ, ElapsedSeconds);
            _spawnRequestCount++;
            return true;
        }

        /// <summary>
        ///     Cancels the oldest queued request for this person id and raises
        ///     <see cref="SpawnRequestCancelled" /> once. False when nothing is queued for it (or for
        ///     personId &lt; 0). It never scans the active set.
        /// </summary>
        public bool CancelSpawn(int personId)
        {
            if (personId < 0) return false;

            for (var offset = 0; offset < _spawnRequestCount; offset++)
            {
                var index = IndexAt(offset);
                if (_spawnRequests[index].PersonId != personId) continue;

                var cancelled = _spawnRequests[index];
                RemoveSpawnRequestAt(offset);
                RaiseSpawnRequestCancelled(cancelled.PersonId);
                return true;
            }

            return false;
        }

        /// <summary>
        ///     Removes the active agent carrying this person id and raises <see cref="PersonDespawned" />
        ///     with <c>alive = false</c>. False when no such agent is active (or for personId &lt; 0).
        /// </summary>
        public bool MarkDead(int personId)
        {
            if (personId < 0) return false;

            for (var i = _civilians.Count - 1; i >= 0; i--)
            {
                if (_civilians[i].PersonId != personId) continue;
                RemoveCivilianAt(i, false);
                return true;
            }

            return false;
        }

        private bool CanResolveBodyId(string bodyId)
        {
            if (_settings.ResolveBodyId == null || _settings.PrefabCount <= 0) return false;

            var resolved = _settings.ResolveBodyId(bodyId);
            return resolved >= 0 && resolved < _settings.PrefabCount;
        }

        private int IndexAt(int offset)
        {
            return (_spawnRequestHead + offset) % _spawnRequests.Length;
        }

        private void RemoveSpawnRequestAt(int offset)
        {
            for (var i = offset; i < _spawnRequestCount - 1; i++)
                _spawnRequests[IndexAt(i)] = _spawnRequests[IndexAt(i + 1)];

            _spawnRequests[IndexAt(_spawnRequestCount - 1)] = default;
            _spawnRequestCount--;
        }

        /// <summary>Cancels every pending request; anonymous entries are removed silently.</summary>
        private void CancelAllPendingRequests()
        {
            if (_spawnRequestCount == 0) return;

            var count = _spawnRequestCount;
            for (var offset = 0; offset < count; offset++)
            {
                var index = IndexAt(offset);
                var cancelled = _spawnRequests[index];
                _spawnRequests[index] = default;
                RaiseSpawnRequestCancelled(cancelled.PersonId);
            }

            _spawnRequestHead = 0;
            _spawnRequestCount = 0;
        }

        /// <summary>
        ///     Removes requests older than <see cref="CrowdSimulationSettings.SpawnRequestTimeoutSeconds" />,
        ///     compacting the ring in place. Called once per step, including steps that cannot spawn, so a
        ///     request never waits forever behind a met target.
        /// </summary>
        private void ExpireSpawnRequests()
        {
            if (_spawnRequestCount == 0) return;

            var timeout = Mathf.Max(0f, _settings.SpawnRequestTimeoutSeconds);
            var kept = 0;
            for (var offset = 0; offset < _spawnRequestCount; offset++)
            {
                var index = IndexAt(offset);
                var request = _spawnRequests[index];
                if (ElapsedSeconds - request.EnqueuedAtSeconds > timeout)
                {
                    RaiseSpawnRequestCancelled(request.PersonId);
                    continue;
                }

                if (kept != offset) _spawnRequests[IndexAt(kept)] = request;
                kept++;
            }

            if (kept == _spawnRequestCount) return;

            for (var offset = kept; offset < _spawnRequestCount; offset++)
                _spawnRequests[IndexAt(offset)] = default;

            _spawnRequestCount = kept;
        }

        private int ResolveTargetCount(float outbreakProgress)
        {
            return CivilianPopulation.ResolveTargetCount(_settings.MaxCivilians, DesiredCount, outbreakProgress);
        }

        private bool TryPeekSpawnRequest(out CrowdSpawnRequest request)
        {
            if (_spawnRequestCount == 0)
            {
                request = default;
                return false;
            }

            request = _spawnRequests[_spawnRequestHead];
            return true;
        }

        private void ConsumeSpawnRequest()
        {
            if (_spawnRequestCount == 0) return;

            _spawnRequests[_spawnRequestHead] = default;
            _spawnRequestHead = (_spawnRequestHead + 1) % _spawnRequests.Length;
            _spawnRequestCount--;
        }

        private bool TryResolveRequestedSpawnPoint(Vector2 requested, Vector2 focusXZ,
            out SidewalkSpawnPoint spawnPoint)
        {
            spawnPoint = default;
            var distance = Vector2.Distance(focusXZ, requested);
            if (!CivilianPopulation.IsWithinSpawnRing(distance, _settings.SpawnMinDistanceMeters,
                    _settings.SpawnMaxDistanceMeters)) return false;

            return CivilianPopulation.TryFindSpawnPoint(_graph, requested, 0f,
                RequestedPositionRadiusMeters, _rng, out spawnPoint);
        }

        private void RaisePersonDespawned(CrowdSimCivilian civilian, bool alive)
        {
            var handler = PersonDespawned;
            if (handler == null || civilian.PersonId < 0) return;

            handler(civilian.PersonId, new Vector2(civilian.Position.x, civilian.Position.z), alive);
        }

        private void RaiseSpawnRequestCancelled(int personId)
        {
            if (personId < 0) return;

            var handler = SpawnRequestCancelled;
            handler?.Invoke(personId);
        }
    }

    /// <summary>One queued identified spawn; immutable, so the ring can copy it by value.</summary>
    internal readonly struct CrowdSpawnRequest
    {
        public CrowdSpawnRequest(int personId, string bodyId, Vector2? positionXZ, float enqueuedAtSeconds)
        {
            PersonId = personId;
            BodyId = bodyId;
            HasPosition = positionXZ.HasValue;
            Position = positionXZ.GetValueOrDefault();
            EnqueuedAtSeconds = enqueuedAtSeconds;
        }

        public int PersonId { get; }
        public string BodyId { get; }
        public bool HasPosition { get; }
        public Vector2 Position { get; }

        /// <summary>Simulation time at enqueue; the timeout is measured against this.</summary>
        public float EnqueuedAtSeconds { get; }
    }
}
