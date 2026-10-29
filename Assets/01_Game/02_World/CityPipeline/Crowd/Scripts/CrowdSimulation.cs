using System;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     Tuning for the pure <see cref="CrowdSimulation" />: the population budget, the spawn ring, the
    ///     despawn radii and the per-walker movement settings.
    /// </summary>
    public sealed class CrowdSimulationSettings
    {
        public int MaxCivilians = 24;
        public float SpawnMinDistanceMeters = 25f;
        public float SpawnMaxDistanceMeters = 90f;
        public float DespawnDistanceMeters = 120f;
        public float AboveTargetLeaveDistanceMeters = 70f;
        public float SpawnIntervalSeconds = 0.4f;

        /// <summary>
        ///     Minimum seconds between spawn re-checks while the budget is zero or already met. Without
        ///     this the rejection counters rise once per frame for a target that cannot change that fast.
        /// </summary>
        public float SpawnRecheckSeconds = 1f;

        /// <summary>
        ///     Seconds an accepted spawn request may wait before it is cancelled. A request can otherwise wait
        ///     forever when the budget is already met or its position never lands inside the spawn ring.
        /// </summary>
        public float SpawnRequestTimeoutSeconds = 20f;

        /// <summary>How many civilian prefabs the host can hand out; the simulation picks the index.</summary>
        public int PrefabCount = 1;

        /// <summary>
        ///     Optional body-id lookup for <see cref="CrowdSimulation.EnqueueSpawn" />. The host maps a
        ///     stable catalog id (the prefab name) to its prefab index. An unknown non-null id makes
        ///     <c>EnqueueSpawn</c> return false; a null id keeps the ordinary random pick.
        /// </summary>
        public Func<string, int> ResolveBodyId;

        public CivilianWalkSettings Walk;

        /// <summary>Most civilians an NPC interaction may hold at once; 0 disables holds.</summary>
        public int MaxHeld = 4;

        /// <summary>Seconds a hold survives before it auto-releases back into ordinary sidewalk life.</summary>
        public float HoldSafetyTimeoutSeconds = 120f;

        public bool IsUsable => MaxCivilians > 0 && PrefabCount > 0 && SpawnIntervalSeconds > 0f;
    }

    /// <summary>State of one simulated civilian. The host binds it to a pooled body by <see cref="Id" />.</summary>
    public sealed class CrowdSimCivilian
    {
        public int Id;

        /// <summary>Identity supplied by the population layer; -1 means anonymous (the old behaviour).</summary>
        public int PersonId = -1;

        /// <summary>Stable catalog body id (prefab name) requested for this civilian, or null.</summary>
        public string BodyId;

        public int PrefabIndex;
        public int PathIndex;
        public CivilianWalker Walker;
        public Vector3 Position;
        public float HeadingDegrees;
        public float Speed01;

        /// <summary>Actual ground speed, 0 while paused or standing.</summary>
        public float SpeedMetersPerSecond;

        /// <summary>Seeded target speed of the current gait (0 idle).</summary>
        public float CruiseSpeedMetersPerSecond;

        public CivilianGait Gait;
        public bool IsFleeing;
        public float StoppedSeconds;

        /// <summary>True while an NPC interaction holds this civilian in place.</summary>
        public bool IsHeld;

        /// <summary>World point the held civilian is turning to face; updated by <c>UpdateHoldFacing</c>.</summary>
        public Vector3 HoldFaceTowards;

        /// <summary>Seconds since the hold started, measured against the safety timeout.</summary>
        public float HeldSeconds;

        public bool IsPaused => Walker != null && Walker.IsPaused;
        public bool IsCrossingLink => Walker != null && Walker.IsCrossingLink;
    }

    public readonly struct CrowdSpawnEvent
    {
        public CrowdSpawnEvent(int civilianId, int prefabIndex, int pathIndex, int segmentIndex,
            int personId = -1, string bodyId = null)
        {
            CivilianId = civilianId;
            PrefabIndex = prefabIndex;
            PathIndex = pathIndex;
            SegmentIndex = segmentIndex;
            PersonId = personId;
            BodyId = bodyId;
        }

        public int CivilianId { get; }
        public int PrefabIndex { get; }
        public int PathIndex { get; }

        /// <summary>Population identity for this civilian; -1 when the spawn was anonymous.</summary>
        public int PersonId { get; }

        /// <summary>Requested catalog body id, or null when the body was picked at random.</summary>
        public string BodyId { get; }

        /// <summary>Sidewalk segment the civilian was sampled on (its position lies within that segment).</summary>
        public int SegmentIndex { get; }
    }

    public readonly struct CrowdDespawnEvent
    {
        public CrowdDespawnEvent(int civilianId, bool diagramRebuild)
        {
            CivilianId = civilianId;
            DiagramRebuild = diagramRebuild;
        }

        public int CivilianId { get; }

        /// <summary>True when every civilian was dropped because the sidewalk graph was rebuilt.</summary>
        public bool DiagramRebuild { get; }
    }

    /// <summary>Why a spawn interval produced no civilian. Cumulative since the simulation was created.</summary>
    public struct CrowdRejectionCounts
    {
        public int Attempts;
        public int Ring;
        public int Height;
        public int NoPrefab;
        public int NoTarget;
        public int NoFocus;
        public int NoGraph;
        public int NoCatalog;
        public int Spawned;

        /// <summary>Spawn-request ring was full, so an <c>EnqueueSpawn</c> was refused.</summary>
        public int QueueFull;

        /// <summary>A requested body id did not resolve; the civilian still spawned with a random body.</summary>
        public int UnknownBody;

        public readonly string ToSummary()
        {
            return $"attempts={Attempts} ring={Ring} height={Height} noPrefab={NoPrefab} " +
                   $"noTarget={NoTarget} noFocus={NoFocus} noGraph={NoGraph} noCatalog={NoCatalog} " +
                   $"queueFull={QueueFull} unknownBody={UnknownBody} spawned={Spawned}";
        }
    }

    /// <summary>
    ///     The game's civilian-crowd decisions without a scene: the outbreak budget, the exact spawn-ring
    ///     search, per-walker stepping, corner links, pauses and despawn. The Unity
    ///     <c>CivilianCrowdSystem</c> only pools prefabs and writes transforms/animator parameters; the
    ///     offline simulator runs this same class over the real sidewalk graph on flat ground.
    /// </summary>
    public sealed partial class CrowdSimulation
    {
        private readonly SidewalkGraph _graph;
        private readonly CrowdSimulationSettings _settings;
        private readonly Func<Vector2, float> _sampleGroundHeight;
        private readonly System.Random _rng;
        private readonly System.Collections.Generic.List<CrowdSimCivilian> _civilians = new();
        private readonly System.Collections.Generic.Stack<CrowdSimCivilian> _free = new();
        private readonly System.Collections.Generic.List<CrowdSpawnEvent> _spawned = new();
        private readonly System.Collections.Generic.List<CrowdDespawnEvent> _despawned = new();

        private int _nextCivilianId = 1;
        private float _spawnCooldown;
        private int _spawnTarget = int.MinValue;
        private float _spawnRecheckCooldown;
        private CrowdRejectionCounts _rejections;

        public CrowdSimulation(SidewalkGraph graph, CrowdSimulationSettings settings, int randomSeed,
            Func<Vector2, float> sampleGroundHeight)
        {
            _graph = graph ?? SidewalkGraph.Empty;
            _settings = settings ?? new CrowdSimulationSettings();
            _rng = new System.Random(randomSeed);
            _sampleGroundHeight = sampleGroundHeight;
        }

        public SidewalkGraph Graph => _graph;
        public System.Collections.Generic.IReadOnlyList<CrowdSimCivilian> Civilians => _civilians;
        public System.Collections.Generic.IReadOnlyList<CrowdSpawnEvent> SpawnedThisStep => _spawned;
        public System.Collections.Generic.IReadOnlyList<CrowdDespawnEvent> DespawnedThisStep => _despawned;
        public CrowdRejectionCounts Rejections => _rejections;
        public int TargetCount { get; private set; }
        public int ActiveCount => _civilians.Count;
        public int SpawnedTotal { get; private set; }
        public int ReturnedTotal { get; private set; }
        public float ElapsedSeconds { get; private set; }
        public bool IsReady => _graph != null && _graph.PathCount > 0 && _settings.IsUsable;

        /// <summary>One simulation tick: walk and retire the active set, then spawn towards the budget.</summary>
        public void Step(float deltaTime, Vector2 focusXZ, bool hasFocus, float outbreakProgress)
        {
            _spawned.Clear();
            _despawned.Clear();
            if (!IsReady) return;

            var dt = Mathf.Max(0f, deltaTime);
            ElapsedSeconds += dt;
            TargetCount = ResolveTargetCount(outbreakProgress);
            ExpireSpawnRequests();
            if (TargetCount <= 0) CancelAllPendingRequests();
            UpdateActive(dt, focusXZ, hasFocus);
            UpdateSpawning(dt, focusXZ, hasFocus);
        }

        /// <summary>
        ///     Returns every active civilian to its host and cancels every pending spawn request; used when the
        ///     sidewalk graph is rebuilt. A HELD civilian is exempt: an NPC interaction keeps its body, so it
        ///     stays active across the rebuild instead of being pooled and reported as despawned.
        /// </summary>
        public void Reset()
        {
            for (var i = _civilians.Count - 1; i >= 0; i--)
            {
                var civilian = _civilians[i];
                if (civilian.IsHeld) continue;

                _civilians.RemoveAt(i);
                _free.Push(civilian);
                _despawned.Add(new CrowdDespawnEvent(civilian.Id, true));
                RaisePersonDespawned(civilian, true);
            }

            CancelAllPendingRequests();
            _spawnCooldown = 0f;
        }

        /// <summary>
        ///     Arms or clears the run gait for one civilian. Nothing calls this from the crowd itself yet:
        ///     the phase-2 flee system owns that decision. Returns false when the id is not active.
        /// </summary>
        public bool SetFleeing(int civilianId, bool fleeing)
        {
            for (var i = 0; i < _civilians.Count; i++)
            {
                var civilian = _civilians[i];
                if (civilian.Id != civilianId) continue;

                civilian.Walker?.SetFleeing(fleeing);
                civilian.IsFleeing = fleeing;
                SyncKinematics(civilian);
                return true;
            }

            return false;
        }

        private void UpdateActive(float deltaTime, Vector2 focusXZ, bool hasFocus)
        {
            var aboveTarget = _civilians.Count > TargetCount;
            for (var i = _civilians.Count - 1; i >= 0; i--)
            {
                var civilian = _civilians[i];
                if (civilian.IsHeld) UpdateHold(civilian, deltaTime);
                else civilian.Walker.Tick(deltaTime);
                civilian.PathIndex = civilian.Walker.CurrentPathIndex;
                civilian.Position = civilian.Walker.Position;
                civilian.HeadingDegrees = civilian.Walker.HeadingDegrees;
                SyncKinematics(civilian);
                civilian.StoppedSeconds = civilian.Walker.Speed01 <= 0f && !civilian.Walker.IsPaused
                    ? civilian.StoppedSeconds + deltaTime
                    : 0f;

                // A held civilian is exempt from EVERY retirement path: despawn radius, above-target
                // thinning and the outbreak target dropping to 0. Only Release ends a hold.
                if (civilian.IsHeld) continue;
                if (!hasFocus) continue;
                var distance = Vector2.Distance(focusXZ,
                    new Vector2(civilian.Position.x, civilian.Position.z));
                if (!CivilianPopulation.ShouldLeave(distance, aboveTarget,
                        _settings.DespawnDistanceMeters, _settings.AboveTargetLeaveDistanceMeters)) continue;
                RemoveCivilianAt(i, true);
            }
        }

        private void UpdateSpawning(float deltaTime, Vector2 focusXZ, bool hasFocus)
        {
            var target = TargetCount;
            var targetChanged = target != _spawnTarget;
            _spawnTarget = target;
            _spawnCooldown -= deltaTime;
            _spawnRecheckCooldown -= deltaTime;

            if (target <= 0 || _civilians.Count >= target)
            {
                if (!targetChanged && _spawnRecheckCooldown > 0f) return;
                _spawnRecheckCooldown = Mathf.Max(0.05f, _settings.SpawnRecheckSeconds);
                if (target <= 0) _rejections.NoTarget++;
                return;
            }

            if (!hasFocus)
            {
                _rejections.NoFocus++;
                return;
            }

            if (_spawnCooldown > 0f) return;

            _spawnCooldown = Mathf.Max(0.05f, _settings.SpawnIntervalSeconds);
            TrySpawnCivilian(focusXZ);
        }

        private void TrySpawnCivilian(Vector2 focusXZ)
        {
            if (_graph == null || _graph.PathCount == 0)
            {
                _rejections.NoGraph++;
                return;
            }

            _rejections.Attempts++;
            var hasRequest = TryPeekSpawnRequest(out var request);
            if (!TryResolveSpawnPoint(hasRequest, request, focusXZ, out var spawnPoint))
            {
                _rejections.Ring++;
                return;
            }

            if (_settings.PrefabCount <= 0)
            {
                _rejections.NoPrefab++;
                return;
            }

            if (_sampleGroundHeight == null) _rejections.Height++;

            var prefabIndex = ResolvePrefabIndex(hasRequest, request);
            var direction = spawnPoint.SegmentIndex <= 0 || _rng.Next(2) == 0 ? 1 : -1;
            var walker = new CivilianWalker(_graph, spawnPoint, direction, _settings.Walk, _rng,
                _sampleGroundHeight);

            var civilian = _free.Count > 0 ? _free.Pop() : new CrowdSimCivilian();
            ClearHoldState(civilian);
            civilian.Id = _nextCivilianId++;
            civilian.PersonId = hasRequest ? request.PersonId : -1;
            civilian.BodyId = hasRequest ? request.BodyId : null;
            civilian.PrefabIndex = prefabIndex;
            civilian.PathIndex = spawnPoint.PathIndex;
            civilian.Walker = walker;
            civilian.Position = walker.Position;
            civilian.HeadingDegrees = walker.HeadingDegrees;
            SyncKinematics(civilian);
            civilian.StoppedSeconds = 0f;
            _civilians.Add(civilian);
            SpawnedTotal++;
            _rejections.Spawned++;
            if (hasRequest) ConsumeSpawnRequest();
            _spawned.Add(new CrowdSpawnEvent(civilian.Id, civilian.PrefabIndex, spawnPoint.PathIndex,
                spawnPoint.SegmentIndex, civilian.PersonId, civilian.BodyId));
        }

        /// <summary>
        ///     A requested position inside the spawn ring spawns on the nearest sidewalk sample; otherwise
        ///     (and for anonymous spawns) the ordinary uniform ring search runs. Both respect the ring.
        /// </summary>
        private bool TryResolveSpawnPoint(bool hasRequest, in CrowdSpawnRequest request, Vector2 focusXZ,
            out SidewalkSpawnPoint spawnPoint)
        {
            if (hasRequest && request.HasPosition
                && TryResolveRequestedSpawnPoint(request.Position, focusXZ, out spawnPoint)) return true;
            return CivilianPopulation.TryFindSpawnPoint(_graph, focusXZ,
                _settings.SpawnMinDistanceMeters, _settings.SpawnMaxDistanceMeters, _rng, out spawnPoint);
        }

        /// <summary>Maps a requested catalog body id to its prefab index; null/unresolved picks at random.</summary>
        private int ResolvePrefabIndex(bool hasRequest, in CrowdSpawnRequest request)
        {
            if (hasRequest && !string.IsNullOrEmpty(request.BodyId))
            {
                var resolved = _settings.ResolveBodyId != null ? _settings.ResolveBodyId(request.BodyId) : -1;
                if (resolved >= 0 && resolved < _settings.PrefabCount) return resolved;

                // EnqueueSpawn already refuses an unresolvable id; this stays as a fallback for a catalog
                // that shrank between enqueue and spawn.
                _rejections.UnknownBody++;
            }

            return _settings.PrefabCount > 1 ? _rng.Next(_settings.PrefabCount) : 0;
        }

        /// <summary>Copies the walker's per-tick locomotion state onto the civilian record (no allocation).</summary>
        private static void SyncKinematics(CrowdSimCivilian civilian)
        {
            var walker = civilian.Walker;
            if (walker == null)
            {
                civilian.Speed01 = 0f;
                civilian.SpeedMetersPerSecond = 0f;
                civilian.CruiseSpeedMetersPerSecond = 0f;
                civilian.Gait = CivilianGait.Idle;
                civilian.IsFleeing = false;
                return;
            }

            civilian.Speed01 = walker.Speed01;
            civilian.SpeedMetersPerSecond = walker.SpeedMetersPerSecond;
            civilian.CruiseSpeedMetersPerSecond = walker.CruiseSpeedMetersPerSecond;
            civilian.Gait = walker.Gait;
            civilian.IsFleeing = walker.IsFleeing;
        }

        private void RemoveCivilianAt(int index, bool alive)
        {
            var civilian = _civilians[index];
            _civilians.RemoveAt(index);
            ReturnedTotal++;
            _despawned.Add(new CrowdDespawnEvent(civilian.Id, false));
            RaisePersonDespawned(civilian, alive);
            _free.Push(civilian);
        }
    }
}
