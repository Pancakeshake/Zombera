// GameSimWorld.cs — Canonical 9-phase deterministic fixed-tick simulation orchestrator inside Zombera.Sim
// (noEngineReferences: true, netstandard2.1, C# 9). Both Unity's GameSimDriver and Orch's Game tab execute
// StepOneTick() in the exact same phase order and emit identical FNV-1a StateHash & IntentHash digests (G4/G5).

using System;
using System.Collections.Generic;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Sim.Doors;
using Zombera.Sim.Indoor;
using Zombera.Sim.Nav;
using Zombera.Sim.Squad;
using Zombera.Sim.Zombie;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Sim.Runtime
{
    public struct GameSimPlayerState
    {
        public SimVec3 Position;
        public float YawDeg;
        public float Speed;
        public float Health;
        public float MaxHealth;
        public bool HasMoveTarget;
        public SimVec3 MoveTarget;
    }

    public readonly struct GameSimTickSummary
    {
        public readonly long Tick;
        public readonly int Day;
        public readonly float HourOfDay;
        public readonly float OutbreakProgress;
        public readonly int ActiveZombies;
        public readonly int PendingTurns;
        public readonly int AliveSquad;
        public readonly int IntactDoors;
        public readonly int BreachedDoors;
        public readonly uint StateHash;
        public readonly uint IntentHash;

        public GameSimTickSummary(
            long tick, int day, float hourOfDay, float outbreakProgress,
            int activeZombies, int pendingTurns, int aliveSquad,
            int intactDoors, int breachedDoors, uint stateHash, uint intentHash)
        {
            Tick = tick;
            Day = day;
            HourOfDay = hourOfDay;
            OutbreakProgress = outbreakProgress;
            ActiveZombies = activeZombies;
            PendingTurns = pendingTurns;
            AliveSquad = aliveSquad;
            IntactDoors = intactDoors;
            BreachedDoors = breachedDoors;
            StateHash = stateHash;
            IntentHash = intentHash;
        }
    }

    /// <summary>
    ///     Top-level pure simulation world owning the canonical 9-phase tick order:
    ///       1. SimClock advance
    ///       2. OutbreakGateRules + Turning (CollapseBudget / TurnRules / TurnScheduler)
    ///       3. IndoorActivityEngine (data-only states + conversation pairs)
    ///       4. SimLodPolicy (T0/T1/T2/T3 radii)
    ///       5. ZnmNavQuery + ZombieDecisionEngine (vision cones, pursuit, attacks, door breach)
    ///       6. External crowd/traffic corridor integration (host-supplied candidates)
    ///       7. CombatDecisionCore (resolved deterministically via splitmix64 RNG)
    ///       8. SimSquadEngine (orders &amp; formations) + HouseDoorRuntimeCore (barricades/breaches)
    ///       9. Ordered ISimIntentSink emission + rolling deterministic FNV-1a StateHash (G4/G5).
    /// </summary>
    public sealed class GameSimWorld
    {
        private readonly int _seed;
        private readonly GameSimTuning _tuning;
        private readonly SimClock _clock;
        private readonly DeterministicRng _rng;
        private readonly TurnScheduler _turns = new TurnScheduler(128);
        private readonly HouseDoorRuntimeCore _doors = new HouseDoorRuntimeCore();
        private readonly RecordingIntentSink _intents = new RecordingIntentSink();

        private readonly List<SimZombieAgent> _zombies = new List<SimZombieAgent>(64);
        private readonly List<SimSquadMember> _squad = new List<SimSquadMember>(8);
        private readonly List<PendingTurn> _dueScratch = new List<PendingTurn>(16);
        private readonly List<ZombieTargetCandidate> _targetScratch = new List<ZombieTargetCandidate>(64);
        private readonly List<SimVec3> _slotScratch = new List<SimVec3>(16);
        private readonly List<SimVec3> _pathScratch = new List<SimVec3>(32);
        private readonly List<IndoorResidentEvaluation> _indoorScratch = new List<IndoorResidentEvaluation>(16);

        private INavQuery _nav;
        private ILineOfSight _los;
        private RecordedPortTrace _portRecorder;
        private RecordedPortTrace _portReplayer;
        private GameSimPlayerState _player;
        private SimFormationType _formation = SimFormationType.Wedge;
        private int _nextZombieId = 1000;
        private int _nextSquadId = 100;
        private float _outbreakOverride = -1f;

        public GameSimWorld(int seed, GameSimTuning tuning = null, INavQuery nav = null, ILineOfSight los = null)
        {
            _seed = seed;
            _tuning = (tuning ?? new GameSimTuning()).Clone();
            _tuning.ClampInPlace();
            _clock = new SimClock(_tuning.FixedTickSeconds, 1, 8.5f);
            _rng = new DeterministicRng((ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ 0xA5A5A5A5UL);
            _nav = nav;
            _los = los;
            _player = new GameSimPlayerState { Health = 100f, MaxHealth = 100f };
        }

        public SimClock Clock => _clock;
        public GameSimTuning Tuning => _tuning;
        public HouseDoorRuntimeCore Doors => _doors;
        public TurnScheduler Turns => _turns;
        public RecordingIntentSink Intents => _intents;
        public IReadOnlyList<SimZombieAgent> Zombies => _zombies;
        public IReadOnlyList<SimSquadMember> Squad => _squad;
        public ref GameSimPlayerState Player => ref _player;
        public SimFormationType Formation { get => _formation; set => _formation = value; }
        public INavQuery Nav { get => _nav; set => _nav = value; }
        public ILineOfSight Los { get => _los; set => _los = value; }

        public void AttachPortRecorder(RecordedPortTrace trace) => _portRecorder = trace;
        public void AttachPortReplayer(RecordedPortTrace trace) => _portReplayer = trace;
        public void SetOutbreakOverride(float outbreak01) => _outbreakOverride = outbreak01 < 0f ? -1f : SimMath.Clamp01(outbreak01);

        public void SetPlayerPosition(SimVec3 pos, float yawDeg = 0f)
        {
            _player.Position = pos;
            _player.YawDeg = yawDeg;
            _player.HasMoveTarget = false;
        }

        public void SpawnDefaultSquad(int count = 3)
        {
            _squad.Clear();
            var names = new[] { "Elena", "Marcus", "Devon", "Sora", "Toby", "Kira" };
            var n = SimMath.Clamp(count, 0, 6);
            for (var i = 0; i < n; i++)
            {
                var offX = (i - (n - 1) * 0.5f) * _tuning.SquadSlotSpacingMeters;
                _squad.Add(new SimSquadMember
                {
                    Id = _nextSquadId++,
                    Name = names[i % names.Length],
                    Position = new SimVec3(_player.Position.x + offX, _player.Position.y, _player.Position.z - 2.5f),
                    Order = SimSquadOrderKind.Follow,
                    OrderTarget = _player.Position
                });
            }
        }

        public void IssueSquadOrder(SimSquadOrderKind order, SimVec3 target, SimFormationType? formation = null)
        {
            if (formation.HasValue) _formation = formation.Value;
            for (var i = 0; i < _squad.Count; i++)
            {
                _squad[i].Order = order;
                _squad[i].OrderTarget = target;
            }
            _intents.Emit(new SimIntent(_clock.Tick, SimIntentKind.SquadOrder, new SimId(1), SimId.None, target,
                (float)order, order.ToString()));
        }

        public SimZombieAgent SpawnZombie(SimVec3 pos, float yawDeg = 0f)
        {
            var z = new SimZombieAgent
            {
                Id = _nextZombieId++,
                Position = pos,
                YawDeg = yawDeg,
                WanderYawDeg = yawDeg,
                VisionRangeMeters = _tuning.ZombieDetectRadiusMeters
            };
            _zombies.Add(z);
            _intents.Emit(new SimIntent(_clock.Tick, SimIntentKind.Spawn, new SimId(z.Id), SimId.None, pos, yawDeg, "zombie"));
            return z;
        }

        public bool ScheduleTurn(string unitId, SimVec3 pos, float yawDeg, int personId = -1)
        {
            if (!TurnRules.RoleTurns(UnitRole.Survivor, false)) return false;
            var delay = TurnRules.DelaySeconds(unitId, _seed, _tuning.TurningDelayMinSeconds, _tuning.TurningDelayMaxSeconds);
            return _turns.Schedule(new PendingTurn(unitId, _clock.Now + delay, pos, yawDeg, "civilian", personId));
        }

        /// <summary>Executes one canonical fixed simulation tick across all 9 phases.</summary>
        public GameSimTickSummary StepOneTick(
            IReadOnlyList<ZombieTargetCandidate> externalCivilians = null,
            IReadOnlyList<IndoorResidentInput> sampleIndoorResidents = null)
        {
            // Phase 1: Clock advance
            _clock.AdvanceOneTick();
            var dt = _clock.FixedDelta;
            var outbreak = _outbreakOverride >= 0f
                ? _outbreakOverride
                : OutbreakGateRules.ResolveOutbreakProgress(_clock.Day, _clock.NormalizedDayTime,
                    _tuning.OutbreakStartDay, _tuning.OutbreakRampDays);

            // Phase 2: Turning scheduler (collapsed -> rising zombie)
            _dueScratch.Clear();
            if (outbreak > 0f || OutbreakGateRules.AllowsSpawningOnDay(_clock.Day))
            {
                var risen = _turns.CollectDue(_clock.Now, _dueScratch);
                for (var i = 0; i < risen; i++)
                    SpawnZombie(_dueScratch[i].Position, _dueScratch[i].Yaw);
            }

            // Phase 3: Indoor pure-data evaluation (lightweight states & talking pairs)
            if (sampleIndoorResidents != null && sampleIndoorResidents.Count > 0)
                IndoorActivityEngine.EvaluateBuilding(sampleIndoorResidents, _clock.HourOfDay, outbreak, _indoorScratch);

            // Phase 4 & 5: Player motion + Zombie Brain (vision cones, nav, bites, door breaching)
            StepPlayer(dt);
            BuildTargets(externalCivilians);
            StepZombiesAndDoors(dt);

            // Phase 8: Squad orders, formations, and combat defense
            SimSquadEngine.StepSquad(_squad, _player.Position, _player.YawDeg, _formation, dt,
                _zombies, _nav, _tuning, _rng, _clock.Tick, _intents, _slotScratch, _pathScratch);

            // Remove dead zombies deterministically
            for (var i = _zombies.Count - 1; i >= 0; i--)
            {
                if (_zombies[i].Health <= 0f)
                {
                    _intents.Emit(new SimIntent(_clock.Tick, SimIntentKind.Despawn, new SimId(_zombies[i].Id), SimId.None,
                        _zombies[i].Position, 0f, "zombie_dead"));
                    _zombies.RemoveAt(i);
                }
            }

            // Phase 9: Rolling deterministic state + event hashes (Gates G4/G5)
            return ComputeSummary(outbreak);
        }

        private void StepPlayer(float dt)
        {
            if (!_player.HasMoveTarget) { _player.Speed = 0f; return; }
            var dx = _player.MoveTarget.x - _player.Position.x;
            var dz = _player.MoveTarget.z - _player.Position.z;
            var dist = SimMath.Sqrt(dx * dx + dz * dz);
            if (dist <= 0.4f) { _player.HasMoveTarget = false; _player.Speed = 0f; return; }

            var step = SimMath.Min(dist, _tuning.PlayerMoveSpeedMps * dt);
            _player.YawDeg = SimMath.YawDegFromXZ(dx, dz);
            _player.Speed = _tuning.PlayerMoveSpeedMps;
            var next = new SimVec3(_player.Position.x + (dx / dist) * step, _player.Position.y, _player.Position.z + (dz / dist) * step);
            if (_nav != null && _nav.TrySample(next, 2f, -1, out var snapped)) next = snapped;
            _player.Position = next;
        }

        private void BuildTargets(IReadOnlyList<ZombieTargetCandidate> externalCivilians)
        {
            _targetScratch.Clear();
            if (_player.Health > 0f)
                _targetScratch.Add(new ZombieTargetCandidate(1, _player.Position, true, false));
            for (var i = 0; i < _squad.Count; i++)
            {
                var m = _squad[i];
                if (!m.IsDead) _targetScratch.Add(new ZombieTargetCandidate(m.Id, m.Position, false, true));
            }
            if (externalCivilians != null)
            {
                for (var i = 0; i < externalCivilians.Count; i++)
                    _targetScratch.Add(externalCivilians[i]);
            }
        }

        private void StepZombiesAndDoors(float dt)
        {
            var effectiveLos = _los;
            for (var i = 0; i < _zombies.Count; i++)
            {
                var z = _zombies[i];
                var nearDoor = _doors.FindNearestBarricaded(z.Position, 2.4f);
                if (nearDoor != null && z.AttackCooldown <= 0f)
                {
                    z.State = ZombieAiState.BreachDoor;
                    z.Speed = 0f;
                    z.AttackCooldown = 1.25f;
                    z.BreachingDoorKey = nearDoor.HouseId;
                    _doors.ApplyBreachDamage(nearDoor.HouseId, nearDoor.DoorIndex, _tuning.DoorBreachDamagePerSwing,
                        new SimId(z.Id), _clock.Tick, _intents);
                    continue;
                }

                // Gate G5: record or replay LOS probe sample when a port trace is attached
                var probeBlocked = false;
                if (_portReplayer != null && _portReplayer.TryConsume("los", out var replayed))
                {
                    probeBlocked = replayed.boolResult;
                }
                else
                {
                    probeBlocked = effectiveLos != null && effectiveLos.Blocked(z.Position, _player.Position);
                    _portRecorder?.Record(_clock.Tick, "los", probeBlocked, 0f, z.Position);
                }

                ZombieDecisionEngine.StepZombie(z, dt, _targetScratch, _nav, probeBlocked ? null : effectiveLos,
                    _tuning, _rng, _clock.Tick, _intents, _pathScratch);
            }
        }

        private GameSimTickSummary ComputeSummary(float outbreak)
        {
            var h = SimHashBuilder.Create();
            h.AddLong(_clock.Tick);
            h.AddInt(_clock.Day);
            h.AddQuantized(_clock.HourOfDay, 100f);
            h.AddQuantized(outbreak, 1000f);
            h.AddQuantized(_player.Position.x, 10f);
            h.AddQuantized(_player.Position.z, 10f);
            h.AddInt(_zombies.Count);
            h.AddInt(_turns.Count);
            for (var i = 0; i < _zombies.Count; i++)
            {
                var z = _zombies[i];
                h.AddInt(z.Id);
                h.AddInt((int)z.State);
                h.AddQuantized(z.Position.x, 10f);
                h.AddQuantized(z.Position.z, 10f);
                h.AddQuantized(z.Health, 10f);
            }
            var aliveSquad = 0;
            for (var i = 0; i < _squad.Count; i++)
            {
                var m = _squad[i];
                if (!m.IsDead) aliveSquad++;
                h.AddInt(m.Id);
                h.AddInt((int)m.Order);
                h.AddQuantized(m.Position.x, 10f);
                h.AddQuantized(m.Position.z, 10f);
            }
            var intactDoors = 0;
            var breachedDoors = 0;
            for (var i = 0; i < _doors.Doors.Count; i++)
            {
                var d = _doors.Doors[i];
                if (d.BreachState == DoorBreachState.Breached) breachedDoors++;
                else intactDoors++;
                h.AddInt(d.HouseId);
                h.AddInt((int)d.BreachState);
                h.AddQuantized(d.BarricadeHp, 10f);
            }
            for (var i = 0; i < _indoorScratch.Count; i++)
            {
                h.AddInt(_indoorScratch[i].PersonId);
                h.AddInt((int)_indoorScratch[i].Activity);
            }

            return new GameSimTickSummary(_clock.Tick, _clock.Day, _clock.HourOfDay, outbreak,
                _zombies.Count, _turns.Count, aliveSquad, intactDoors, breachedDoors, h.Value, _intents.Digest);
        }
    }
}
