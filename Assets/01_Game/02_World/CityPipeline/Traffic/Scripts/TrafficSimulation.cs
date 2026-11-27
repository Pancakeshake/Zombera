using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     The game's car-traffic decisions without a scene: spawn selection (exact ring search), lane
    ///     following, spacing, junction yielding, despawn and the player stop. The Unity
    ///     <c>TrafficSystem</c> is a thin binding that feeds it the focus/player and applies the returned
    ///     agent state to pooled transforms; the offline simulator feeds it the same city and flat ground.
    /// </summary>
    /// <remarks>
    ///     <see cref="Step" /> allocates nothing: the car objects are recycled from a free list, the
    ///     neighbour/clearance buffers are sized on demand outside the steady state, and the spawn index is
    ///     built once with the graph. Small lists owned by the caller are reused.
    /// </remarks>
    public sealed partial class TrafficSimulation
    {
        private readonly TrafficLaneGraph _graph;
        private readonly IReadOnlyList<RoadPolyline> _polylines;
        private readonly TrafficSimulationSettings _settings;
        private readonly TrafficSpawnIndex _spawnIndex;
        private readonly TrafficJunctionReservations _reservations = new();
        private readonly TrafficNeighbourIndex _neighbours;
        private readonly System.Random _rng;

        private readonly List<TrafficSimCar> _cars;
        private readonly Stack<TrafficSimCar> _free = new();
        private readonly List<TrafficSpawnEvent> _spawned = new();
        private readonly List<TrafficSpawnEvent> _pendingSpawnEvents = new();
        private readonly List<TrafficDespawnEvent> _despawned = new();
        private readonly List<TrafficHonkEvent> _honked = new();
        private readonly List<int> _playerBlockedLanes = new();
        private bool[] _lanePlayerBlocked;
        private TrafficCarKinematics[] _neighbourKinematics;
        private Vector3[] _spawnClearBuffer;

        private int _nextCarId = 1;
        private float _spawnCooldown;
        private int _spawnTarget = int.MinValue;
        private float _spawnRecheckCooldown;
        private TrafficRejectionCounts _rejections;

#if ZOMBERA_OFFLINE_SIM
        /// <summary>
        ///     Offline-bench only: microseconds this step spent in the neighbour/spacing queries
        ///     (nearest leader, U-turn merge gap and the player-block chain walk). Compiled out of the
        ///     game assembly, so the runtime tick pays nothing for the measurement.
        /// </summary>
        public double NeighbourSpacingMicroseconds { get; private set; }

        private long _neighbourSpacingTimestampTicks;
#endif

        public TrafficSimulation(TrafficLaneGraph graph, IReadOnlyList<RoadPolyline> polylines,
            TrafficSimulationSettings settings, int randomSeed, int initialCapacity = 16)
            : this(graph, polylines, settings, randomSeed, null, initialCapacity)
        {
        }

        /// <summary>
        ///     Same simulation over a spawn index the worker already built (<see cref="TrafficGraphBuildResult" />).
        ///     A null index keeps the old behaviour and builds it here, which is only correct off the adoption
        ///     frame: over the live city it is thousands of segments and grid cells.
        /// </summary>
        public TrafficSimulation(TrafficLaneGraph graph, IReadOnlyList<RoadPolyline> polylines,
            TrafficSimulationSettings settings, int randomSeed, TrafficSpawnIndex prebuiltSpawnIndex,
            int initialCapacity = 16)
        {
            _graph = graph ?? TrafficLaneGraph.Empty;
            _polylines = polylines;
            _settings = settings ?? new TrafficSimulationSettings();
            _rng = new System.Random(randomSeed);
            _cars = new List<TrafficSimCar>(Mathf.Max(1, initialCapacity));
            _neighbourKinematics = new TrafficCarKinematics[Mathf.Max(1, initialCapacity)];
            _spawnClearBuffer = new Vector3[Mathf.Max(1, initialCapacity)];
            _lanePlayerBlocked = new bool[Mathf.Max(1, _graph.LaneCount)];
            _spawnIndex = prebuiltSpawnIndex ?? new TrafficSpawnIndex(_graph);
            _neighbours = new TrafficNeighbourIndex(_graph);
        }

        public TrafficLaneGraph Graph => _graph;
        public IReadOnlyList<TrafficSimCar> Cars => _cars;
        public IReadOnlyList<TrafficSpawnEvent> SpawnedThisStep => _spawned;
        public IReadOnlyList<TrafficDespawnEvent> DespawnedThisStep => _despawned;

        /// <summary>Honks raised during the last step, so a host can play one clip per event.</summary>
        public IReadOnlyList<TrafficHonkEvent> HonkedThisStep => _honked;

        /// <summary>Player-block honks raised since the simulation was created.</summary>
        public int HonkTotal { get; private set; }

        /// <summary>Slow U-turns started because a player block outlasted the give-up threshold.</summary>
        public int UTurnTotal { get; private set; }

        /// <summary>Cars that reached give-up on a lane with no opposite-direction twin and kept waiting.</summary>
        public int BlockedNoTwinTotal { get; private set; }

        /// <summary>
        ///     Cars that reached give-up on a lane whose twin exists but whose merge gap could not be
        ///     used. Counted once per block; the merge is retried every second while it is held.
        /// </summary>
        public int BlockedTwinHeldTotal { get; private set; }

        public TrafficRejectionCounts Rejections => _rejections;
        public int ActiveCount => _cars.Count;
        public int SpawnIndexCellCount => _spawnIndex.CellCount;
        public bool IsReady => !_graph.IsEmpty && _settings.IsUsable;

        /// <summary>Budget implied by the last step's outbreak progress; 0 before the first step.</summary>
        public int TargetCount { get; private set; }

        /// <summary>
        ///     Optional exact car budget. Null (the default) keeps the outbreak budget
        ///     <c>floor(max × (1 − progress))</c>; a value is clamped to
        ///     <see cref="TrafficSimulationSettings.MaxActiveCars" />. Takes effect on the next step.
        /// </summary>
        public int? DesiredCount { get; set; }

        public int SpawnedTotal { get; private set; }
        public int ReturnedTotal { get; private set; }

        /// <summary>Junction reservations stolen after the timeout elapsed. Diagnostic only.</summary>
        public int ReservationTimeouts => _reservations.ExpiredGrantCount;

        /// <summary>Cars that reached a lane end with no reachable continuation and were re-spawned.</summary>
        public int DeadEndRecycles { get; private set; }

        /// <summary>Cars rescued from a lane end by the wider junction-join search.</summary>
        public int JunctionJoinChoices { get; private set; }

        /// <summary>Of those rescues, how many were a U-turn onto the opposite-direction lane.</summary>
        public int JunctionJoinUTurns { get; private set; }

        /// <summary>One simulation tick: move every car, then return/spawn to reach the budget.</summary>
        public void Step(float deltaTime, Vector3 focus, bool hasPlayer, Vector3 playerPosition,
            float outbreakProgress)
        {
            _spawned.Clear();
            _despawned.Clear();
            _honked.Clear();
#if ZOMBERA_OFFLINE_SIM
            _neighbourSpacingTimestampTicks = 0;
#endif
            // A request issued between ticks spawned already (so the caller has its id); publish its
            // bind event in this step's list, or ApplySimulation would never see it.
            for (var i = 0; i < _pendingSpawnEvents.Count; i++) _spawned.Add(_pendingSpawnEvents[i]);
            _pendingSpawnEvents.Clear();
            BeginDirectedStep(focus);
            if (!IsReady) return;

            var dt = Mathf.Max(0f, deltaTime);
            ElapsedSeconds += dt;
            TickCars(dt, hasPlayer, playerPosition);
            TickSpawning(dt, focus, outbreakProgress);
        }

        /// <summary>Returns every active car to its host and empties the reservation table.</summary>
        public void Reset()
        {
            for (var i = _cars.Count - 1; i >= 0; i--)
            {
                var car = _cars[i];
                _despawned.Add(new TrafficDespawnEvent(car.Id, TrafficDespawnReason.Rebuilt));
                _cars.RemoveAt(i);
                ReturnToFree(car);
            }

            _reservations.Clear();
            _spawnCooldown = 0f;
            _pendingSpawnEvents.Clear();
        }

        private void TickCars(float deltaTime, bool hasPlayer, Vector3 playerPosition)
        {
            var count = _cars.Count;
            ClearPlayerBlockedLanes();
            if (count == 0) return;

            CopyKinematics(count);
            _neighbours.Build(_neighbourKinematics, count);
            for (var i = 0; i < count; i++)
            {
                var car = _cars[i];
                if (car.IsTurningAround)
                {
                    AdvanceUTurn(car, deltaTime);
                    _neighbourKinematics[i] = car.Kinematics;
                    _neighbours.Move(i);
                    continue;
                }

                if (car.IsParked)
                {
                    _neighbourKinematics[i] = car.Kinematics;
                    _neighbours.Move(i);
                    continue;
                }

                var forcedNext = -1;
                var holdAtLaneEnd = false;
                if (car.IsDirected &&
                    !TryPrepareDirectedMotion(car, out forcedNext, out holdAtLaneEnd))
                {
                    _neighbourKinematics[i] = car.Kinematics;
                    _neighbours.Move(i);
                    continue;
                }

#if ZOMBERA_OFFLINE_SIM
                var neighbourStart = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
                var connectorLimit = Mathf.Max(_settings.Motion.MaximumConnectorGapMeters,
                    car.Kinematics.NextJoinRadiusMeters);
                var gap = _neighbours.NearestGapAhead(i, connectorLimit, out var leaderIndex);
                gap = Mathf.Min(gap, NearestUTurnMergeGapAhead(car.Kinematics));
                var playerGap = ResolvePlayerGap(car, hasPlayer, playerPosition);
                var personGap = ResolvePersonGap(car, deltaTime, out var personPosition, out var personHold);
                if (IsFinitePlayerGap(playerGap) || IsFinitePlayerGap(personGap) || personHold)
                    MarkPlayerBlockedLane(car.Kinematics.LaneId);
                var chainBlocked = leaderIndex >= 0 && _cars[leaderIndex].PlayerBlockedLastTick;
                var personChainBlocked = leaderIndex >= 0 && _cars[leaderIndex].PersonBlockedLastTick;
#if ZOMBERA_OFFLINE_SIM
                _neighbourSpacingTimestampTicks +=
                    System.Diagnostics.Stopwatch.GetTimestamp() - neighbourStart;
                NeighbourSpacingMicroseconds = _neighbourSpacingTimestampTicks * 1_000_000.0 /
                                               System.Diagnostics.Stopwatch.Frequency;
#endif
                var junctionBlocked = IsJunctionBlocked(car);
                var stopDistance = holdAtLaneEnd && car.Route != null ? car.Route.EndDistanceAlong : -1f;

                var result = TrafficCarMotion.Step(_graph, _polylines, ref car.Kinematics, deltaTime,
                    _settings.Motion,
                    new TrafficMotionObstacles(gap, playerGap, junctionBlocked, _playerBlockedLanes,
                        personGap, personHold),
                    car.RandomSeed++, forcedNext, holdAtLaneEnd, stopDistance);

                if (result.UsedJunctionJoin)
                {
                    JunctionJoinChoices++;
                    if (result.IsUTurn) JunctionJoinUTurns++;
                }

                car.Position = result.Position;
                car.Tangent = result.Tangent;
                car.State = result.State;
                car.StoppedSeconds = result.Speed <= 0.001f ? car.StoppedSeconds + deltaTime : 0f;
                if (car.IsDirected) AdvanceDirectedRoute(car);
                UpdatePlayerBlock(car, deltaTime, playerPosition, playerGap, personGap, personPosition,
                    personHold, chainBlocked, personChainBlocked, leaderIndex);
                _neighbourKinematics[i] = car.Kinematics;
                _neighbours.Move(i);
                ReleaseReservationAfterJoin(car);
            }

            RecycleCarsAtDeadEnds();
            ProcessDirectedFailures();
        }

        /// <summary>
        ///     A car whose lane end has no reachable continuation (already logged as <c>LaneEnd</c> after the
        ///     junction-join search) is returned to the pool and counted as a dead-end recycle; ordinary
        ///     spawning replaces it. This is the last resort, so a wedged car can never block a lane forever.
        /// </summary>
        private void RecycleCarsAtDeadEnds()
        {
            for (var i = _cars.Count - 1; i >= 0; i--)
            {
                if (_cars[i].State != TrafficMotionState.LaneEnd) continue;
                if (_cars[i].IsDirected) continue;
                RemoveCarAt(i, TrafficDespawnReason.DeadEndRecycle);
                DeadEndRecycles++;
            }
        }

        private void TickSpawning(float deltaTime, Vector3 focus, float outbreakProgress)
        {
            TargetCount = TrafficSpawnPolicy.ResolveTargetCount(_settings.MaxActiveCars, DesiredCount,
                outbreakProgress);
            DespawnOverTarget(focus, TargetCount);

            var target = TargetCount;
            var targetChanged = target != _spawnTarget;
            _spawnTarget = target;
            _spawnCooldown -= deltaTime;
            _spawnRecheckCooldown -= deltaTime;

            if (target <= 0 || AmbientCount() >= target)
            {
                if (!targetChanged && _spawnRecheckCooldown > 0f) return;
                _spawnRecheckCooldown = Mathf.Max(0.05f, _settings.SpawnRecheckSeconds);
                if (target <= 0) _rejections.NoTarget++;
                return;
            }

            if (_spawnCooldown > 0f) return;

            _spawnCooldown = _settings.SpawnIntervalSeconds;
            TrySpawnOne(focus);
        }

        private void DespawnOverTarget(Vector3 focus, int target)
        {
            for (var i = _cars.Count - 1; i >= 0; i--)
            {
                var car = _cars[i];
                if (car.IsDirected) continue;
                var distance = TrafficSpawnPolicy.HorizontalDistance(car.Position, focus);
                if (distance >= _settings.DespawnHardRadiusMeters)
                {
                    RemoveCarAt(i, TrafficDespawnReason.OutsideHardRadius);
                    continue;
                }

                var aboveTarget = AmbientCount() > target;
                if (!TrafficSpawnPolicy.ShouldDespawn(distance, aboveTarget,
                        _settings.DespawnSoftRadiusMeters, _settings.DespawnHardRadiusMeters)) continue;
                RemoveCarAt(i, TrafficDespawnReason.OverTarget);
            }
        }

        private int AmbientCount()
        {
            var count = 0;
            for (var i = 0; i < _cars.Count; i++)
            {
                if (!_cars[i].IsDirected) count++;
            }

            return count;
        }

        private void TrySpawnOne(Vector3 focus)
        {
            if (_graph == null || _graph.IsEmpty)
            {
                _rejections.NoGraph++;
                return;
            }

            var focusXZ = new Vector2(focus.x, focus.z);
            var neighbourCount = FillSpawnClearBuffer();
            for (var attempt = 0; attempt < _settings.SpawnAttemptsPerInterval; attempt++)
            {
                if (!_spawnIndex.TryFindCandidate(focusXZ, _settings.SpawnRingInnerMeters,
                        _settings.SpawnRingOuterMeters, _rng, out var laneId, out var distanceAlong,
                        out var position, out var tangent))
                {
                    _rejections.NoCandidate++;
                    return;
                }

                _rejections.Attempts++;
                if (IsPlayerBlockedLane(laneId))
                {
                    _rejections.PlayerBlocked++;
                    continue;
                }

                if (!TrafficSpawnPolicy.IsClearOfOtherCars(position, _spawnClearBuffer, neighbourCount,
                        _settings.Motion.MinimumGapMeters))
                {
                    _rejections.TooClose++;
                    continue;
                }

                SpawnCar(laneId, distanceAlong, position, tangent);
                return;
            }
        }

        private void SpawnCar(int laneId, float distanceAlong, Vector3 position, Vector3 tangent)
        {
            var car = _free.Count > 0 ? _free.Pop() : new TrafficSimCar();
            car.Id = _nextCarId++;
            car.PrefabIndex = _settings.PrefabCount > 1 ? _rng.Next(_settings.PrefabCount) : 0;
            car.Kinematics = TrafficCarKinematics.OnLane(laneId, distanceAlong, 0f);
            car.Position = position;
            car.Tangent = tangent;
            car.State = TrafficMotionState.Running;
            car.RandomSeed = _rng.Next(int.MinValue, int.MaxValue);
            car.ReservedNodeId = -1;
            car.ReservationLaneId = -1;
            car.StoppedSeconds = 0f;
            ResetPlayerBlockEpisode(car);
            car.PlayerBlockedLastTick = false;
            car.HonkCount = 0;
            car.IsTurningAround = false;
            car.UTurnElapsed = 0f;
            car.Kind = VehicleKind.Civilian;
            car.IsDirected = false;
            car.IsParked = false;
            car.Route = null;
            car.RouteIndex = 0;
            car.Destination = Vector3.zero;
            car.Priority = 0f;
            car.EstimatedSeconds = 0f;
            car.RequestedAtSeconds = 0f;
            car.CurbPoint = Vector3.zero;
            car.DoorSide = Vector3.zero;
            car.NextRerouteSeconds = 0f;
            _cars.Add(car);
            SpawnedTotal++;
            _spawned.Add(new TrafficSpawnEvent(car.Id, car.PrefabIndex, laneId, distanceAlong, position, tangent));
        }

        private void RemoveCarAt(int index, TrafficDespawnReason reason)
        {
            RemoveCarAt(index, reason, reportDespawn: true);
        }

        /// <summary>
        ///     Frees a car exactly like a despawn (reservation, spacing/neighbour state, free list) and
        ///     optionally publishes the despawn event. <paramref name="reportDespawn" /> is false for a
        ///     carjack: the host keeps the instance, so it must never appear in the recycle list.
        /// </summary>
        private void RemoveCarAt(int index, TrafficDespawnReason reason, bool reportDespawn)
        {
            var car = _cars[index];
            _cars.RemoveAt(index);
            ReturnedTotal++;
            if (car.ReservedNodeId >= 0)
            {
                _reservations.Release(car.ReservedNodeId, car.Id);
                car.ReservedNodeId = -1;
                car.ReservationLaneId = -1;
            }

            if (reportDespawn) _despawned.Add(new TrafficDespawnEvent(car.Id, reason));
            ReturnToFree(car);
        }

        private float ResolvePlayerBoxGap(TrafficSimCar car, bool hasPlayer, Vector3 playerPosition)
        {
            if (!hasPlayer) return float.PositiveInfinity;
            return TrafficCarMotion.TryGetPlayerAhead(car.Position, car.Tangent, playerPosition,
                _settings.Motion.PlayerStopDistanceMeters, _settings.Motion.PlayerCorridorHalfWidthMeters,
                out var ahead)
                ? ahead
                : float.PositiveInfinity;
        }

        private void CopyKinematics(int count)
        {
            if (_neighbourKinematics.Length < count) _neighbourKinematics = new TrafficCarKinematics[count];
            for (var i = 0; i < count; i++) _neighbourKinematics[i] = _cars[i].Kinematics;
        }

        /// <summary>
        ///     Reserves the lane's end junction once the car is committed to a successor and close enough to
        ///     it, but only when the successor lane is clear. A denied or held junction blocks the car at the
        ///     lane end; the reservation table's timeout stops one stuck car from blocking it forever.
        /// </summary>
        private bool IsJunctionBlocked(TrafficSimCar car)
        {
            if (car.Kinematics.NextLaneId < 0) return false;
            if (!TrafficSuccessorPolicy.RequiresJunctionReservation(_graph, car.Kinematics.LaneId,
                    out var nodeId))
                return false;

            var lane = _graph.Lanes[car.Kinematics.LaneId];
            var remaining = lane.Length - Mathf.Max(0f, car.Kinematics.DistanceAlong);
            if (remaining > _settings.Motion.SuccessorLookAheadMeters) return false;
            if (car.ReservedNodeId == nodeId) return false;

            if (!_neighbours.HasRoomOnLane(car.Kinematics.NextLaneId,
                    _settings.Motion.JunctionExitClearanceMeters)) return true;
            if (!_reservations.TryReserve(nodeId, car.Id, ElapsedSeconds,
                    _settings.Motion.JunctionReservationTimeoutSeconds))
                return true;

            car.ReservedNodeId = nodeId;
            car.ReservationLaneId = car.Kinematics.LaneId;
            return false;
        }

        /// <summary>Simulation clock advanced by <see cref="Step" />; the reservation timeout reads it.</summary>
        public float ElapsedSeconds { get; private set; }

        private void ReleaseReservationAfterJoin(TrafficSimCar car)
        {
            if (car.ReservedNodeId < 0) return;
            if (car.Kinematics.LaneId == car.ReservationLaneId) return;

            _reservations.Release(car.ReservedNodeId, car.Id);
            car.ReservedNodeId = -1;
            car.ReservationLaneId = -1;
        }

        private int FillSpawnClearBuffer()
        {
            var count = _cars.Count;
            if (_spawnClearBuffer.Length < count) _spawnClearBuffer = new Vector3[count];
            for (var i = 0; i < count; i++) _spawnClearBuffer[i] = _cars[i].Position;
            return count;
        }
    }
}
