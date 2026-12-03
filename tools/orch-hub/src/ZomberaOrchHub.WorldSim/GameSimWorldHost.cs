// GameSimWorldHost.cs — Canonical fixed-tick Game Simulation host combining Zombera's exact
// linked TrafficSimulation, CrowdSimulation, PopulationStore/MaterializationZones, Outbreak/Turning
// (CollapseBudget + TurnRules + TurnScheduler), IndoorActivitySim, and virtual Player Focus actor.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World.Crowd;
using Zombera.World.Population;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace ZomberaOrchHub.WorldSim
{
    public sealed partial class GameSimWorldHost
    {
        private static readonly string[] CivilianVehicleKinds =
        {
            "svp_car1", "svp_car2", "svp_car3", "svp_car4", "svp_car5",
            "svp_sedan1", "svp_sedan2", "svp_sedan3", "svp_sedan4", "svp_sedan5",
            "svp_jeep1", "svp_jeep2", "svp_jeep3", "svp_jeep4", "svp_jeep5",
            "svp_microbus1", "svp_microbus2", "svp_microbus3", "svp_microbus4", "svp_microbus5",
            "svp_sportcar1", "svp_sportcar2", "svp_sportcar3", "svp_sportcar4", "svp_sportcar5",
            "svp_truck1",
            "svp_specialcar1", "svp_specialcar2", "svp_specialcar3", "svp_specialcar4", "svp_specialcar5"
        };

        private static readonly string[] MilitaryVehicleKinds =
        {
            "mil_car1", "mil_car2", "mil_car3", "mil_car4", "mil_car5",
            "mil_militarytruck1", "mil_militarytruck2", "mil_militarytruck3", "mil_militarytruck4", "mil_militarytruck5",
            "mil_landarmored1", "mil_landarmored2", "mil_landarmored3", "mil_landarmored4", "mil_landarmored5",
            "mil_firesupport1", "mil_firesupport2", "mil_firesupport3", "mil_firesupport4", "mil_firesupport5",
            "mil_tank1", "mil_tank2", "mil_tank3", "mil_tank4", "mil_tank5"
        };

        private sealed class ActiveZombie
        {
            public int Id;
            public float X, Z, Vx, Vz, Yaw, Speed;
            public string State = "wandering";
            public float WanderAngle;
            public float Health = 80f;
        }

        private readonly string _seedId;
        private readonly LoadedWorldSimScene _scene;
        private readonly IndoorActivitySim _indoor;
        private readonly object _gate = new();
        private readonly List<TrafficPerson> _peopleBuf = new(96);
        private readonly List<PendingTurn> _dueTurns = new(32);
        private readonly List<ActiveZombie> _zombies = new(64);
        private readonly LinkedList<GameSimEventDto> _events = new();
        private readonly TrafficSimulationSettings _trafficSettings;
        private readonly CrowdSimulationSettings _crowdSettings;

        private GameSimTuning _tuning = new();
        private List<RoadPolyline> _trafficSourceRoads;
        private TrafficLaneGraph _trafficGraph = TrafficLaneGraph.Empty;
        private SidewalkGraph _sidewalkGraph = SidewalkGraph.Empty;
        private TrafficSimulation _traffic;
        private CrowdSimulation _crowd;
        private TurnScheduler _turnScheduler = new();
        private DeterministicRng _rng;

        private long _fixedTick;
        private int _dayNumber = 1;
        private float _simHours = 8.5f;
        private float _outbreak;
        private int _collapsesToday;
        private int _totalTurned;
        private int _nextZombieId = 1;
        private int _lastHonkTotal;
        private int _lastUTurnTotal;

        private bool _hasGraph;
        private float _graphCenterX, _graphCenterZ;
        private float _epicenterX, _epicenterZ;
        private bool _warmed;
        private bool _playerInitialized;
        private float _playerX, _playerZ, _playerYaw, _playerSpeed;
        private float? _playerTargetX, _playerTargetZ;
        private bool _playerMoving;
        private string _focusMode = "camera";

        private const float GraphStreamRadius = 680f;
        private const float GraphRebuildShift = 300f;

        public GameSimWorldHost(string seedId, LoadedWorldSimScene scene)
        {
            _seedId = seedId;
            _scene = scene;
            _indoor = new IndoorActivitySim(scene);
            _rng = new DeterministicRng((ulong)(uint)(scene.Seed * 7919 + 1337));

            _trafficSettings = new TrafficSimulationSettings
            {
                MaxActiveCars = _tuning.MaxCars,
                SpawnIntervalSeconds = 0.25f,
                SpawnRingInnerMeters = 35f,
                SpawnRingOuterMeters = 260f,
                DespawnSoftRadiusMeters = 240f,
                DespawnHardRadiusMeters = 360f,
                SpawnAttemptsPerInterval = 28,
                PrefabCount = CivilianVehicleKinds.Length,
                Motion = new TrafficMotionSettings()
            };

            _crowdSettings = new CrowdSimulationSettings
            {
                MaxCivilians = _tuning.MaxPedestrians,
                SpawnMinDistanceMeters = 15f,
                SpawnMaxDistanceMeters = 135f,
                DespawnDistanceMeters = 175f,
                AboveTargetLeaveDistanceMeters = 95f,
                SpawnIntervalSeconds = 0.25f,
                PrefabCount = 12,
                Walk = new CivilianWalkSettings
                {
                    SpeedMinMetersPerSecond = 1.2f, SpeedMaxMetersPerSecond = 1.5f,
                    RunSpeedMinMetersPerSecond = 3.0f, RunSpeedMaxMetersPerSecond = 3.8f,
                    AccelerationSeconds = 0.5f, IdlePauseChancePerSecond = 0.06f,
                    IdlePauseMinSeconds = 2f, IdlePauseMaxSeconds = 6f,
                    HeightSampleIntervalSeconds = 0.25f, SurfaceLiftMeters = 0.12f,
                    TurnDegreesPerSecond = 140f
                }
            };

            _traffic = new TrafficSimulation(_trafficGraph, Array.Empty<RoadPolyline>(), _trafficSettings, _scene.Seed, 48);
            _crowd = new CrowdSimulation(_sidewalkGraph, _crowdSettings, _scene.Seed + 17, _scene.Terrain.SampleVec2);
            ResolveOutbreakEpicenter(out _epicenterX, out _epicenterZ);
        }

        public GameSimTuning GetTuning() { lock (_gate) return CloneTuning(_tuning); }
        public LoadedWorldSimScene Scene => _scene;

        public GameSimTuning UpdateTuning(GameSimTuning next)
        {
            lock (_gate)
            {
                if (next != null)
                {
                    _tuning.FixedDeltaSeconds = Math.Clamp(next.FixedDeltaSeconds, 0.02f, 0.2f);
                    _tuning.CarRealDistMeters = Math.Clamp(next.CarRealDistMeters, 25f, 320f);
                    _tuning.PedRealDistMeters = Math.Clamp(next.PedRealDistMeters, 15f, 200f);
                    _tuning.InteriorPeekDistMeters = Math.Clamp(next.InteriorPeekDistMeters, 20f, 150f);
                    _tuning.MaxCars = Math.Clamp(next.MaxCars, 0, 80);
                    _tuning.MaxPedestrians = Math.Clamp(next.MaxPedestrians, 0, 64);
                    _tuning.MaxZombies = Math.Clamp(next.MaxZombies, 0, 80);
                    _tuning.TurnDelayMinSeconds = Math.Clamp(next.TurnDelayMinSeconds, 1f, 60f);
                    _tuning.TurnDelayMaxSeconds = Math.Clamp(Math.Max(next.TurnDelayMaxSeconds, _tuning.TurnDelayMinSeconds), 1f, 120f);
                    _tuning.ZombieChaseSpeed = Math.Clamp(next.ZombieChaseSpeed, 1f, 8f);
                    _tuning.PlayerWalkSpeed = Math.Clamp(next.PlayerWalkSpeed, 1.5f, 12f);
                    _tuning.PlayerRunSpeed = Math.Clamp(next.PlayerRunSpeed, _tuning.PlayerWalkSpeed, 18f);
                }
                return CloneTuning(_tuning);
            }
        }

        public WorldSimBuildingSummaryDto GetBuildingDetail(int buildingIdx, float camX, float camZ)
        {
            lock (_gate) return _indoor.BuildBuildingSnapshot(buildingIdx, _simHours, _outbreak, camX, camZ, true, "interior");
        }

        public void RestoreClock(int savedDay, float? savedHour)
        {
            lock (_gate)
            {
                // A running world can advance beyond the manual SetDay control's upper bound.
                _dayNumber = Math.Max(1, savedDay);
                if (savedHour is >= 0f and <= 24f)
                    _simHours = Math.Min(savedHour.Value, MathF.BitDecrement(24f));
            }
        }

        public GameSimFrame Step(GameSimStepRequest req)
        {
            var sw = Stopwatch.StartNew();
            lock (_gate)
            {
                if (req.Reset || !string.IsNullOrWhiteSpace(req.Scenario))
                    ApplyResetOrScenario(req);

                if (req.SetDay.HasValue) _dayNumber = Math.Clamp(req.SetDay.Value, 1, 999);
                if (req.SetHour.HasValue && float.IsFinite(req.SetHour.Value))
                    _simHours = ((req.SetHour.Value % 24f) + 24f) % 24f;
                if (string.IsNullOrWhiteSpace(req.Scenario))
                    _outbreak = Math.Clamp(req.Outbreak, 0f, 1f);

                _focusMode = string.IsNullOrWhiteSpace(req.FocusMode) ? "camera" : req.FocusMode.ToLowerInvariant();
                if (!_playerInitialized) { _playerX = req.FocusX; _playerZ = req.FocusZ; _playerInitialized = true; }
                if (req.TeleportPlayerX.HasValue && req.TeleportPlayerZ.HasValue)
                {
                    _playerX = req.TeleportPlayerX.Value; _playerZ = req.TeleportPlayerZ.Value;
                    _playerTargetX = null; _playerTargetZ = null;
                }
                if (req.PlayerTargetX.HasValue && req.PlayerTargetZ.HasValue)
                {
                    _playerTargetX = req.PlayerTargetX.Value; _playerTargetZ = req.PlayerTargetZ.Value;
                }

                var focusX = _focusMode == "player" ? _playerX : req.FocusX;
                var focusZ = _focusMode == "player" ? _playerZ : req.FocusZ;

                _trafficSettings.MaxActiveCars = Math.Max(1, _tuning.MaxCars);
                _crowdSettings.MaxCivilians = Math.Max(1, _tuning.MaxPedestrians);
                EnsureLocalGraphs(focusX, focusZ, req.Reset);
                EnsureCoreWorld(focusX, focusZ, req.Reset || !string.IsNullOrWhiteSpace(req.Scenario));
                ApplySquadAndDoorCommands(req);

                var focusCity = UpdateZones(focusX, focusZ, req.FacingX, req.FacingZ, out var t0, out var t1, out var t2, out var livingNearby);
                ApplyBudgets(focusCity, livingNearby);

                if (!_warmed) { WarmStart(focusX, focusZ); _warmed = true; }

                var ticks = Math.Clamp(req.Ticks, 0, 40);
                for (var t = 0; t < ticks; t++)
                {
                    StepOneFixedTick(_tuning.FixedDeltaSeconds, req);
                    StepCoreWorldTick(_tuning.FixedDeltaSeconds, focusX, focusZ);
                    StepPlaytestFixedTick(_tuning.FixedDeltaSeconds);
                }

                focusX = _focusMode == "player" ? _playerX : req.FocusX;
                focusZ = _focusMode == "player" ? _playerZ : req.FocusZ;
                sw.Stop();
                return BuildFrame(req, focusCity, focusX, focusZ, t0, t1, t2, sw.Elapsed.TotalMilliseconds);
            }
        }

        private void ApplyResetOrScenario(GameSimStepRequest req)
        {
            _hasGraph = false; _warmed = false; _fixedTick = 0; _collapsesToday = 0; _totalTurned = 0;
            _nextZombieId = 1; _lastHonkTotal = 0; _lastUTurnTotal = 0;
            _zombies.Clear(); _events.Clear(); _turnScheduler = new TurnScheduler();
            _rng = new DeterministicRng((ulong)(uint)(_scene.Seed * 7919 + 1337));

            switch ((req.Scenario ?? "").Trim().ToLowerInvariant())
            {
                case "rush": _dayNumber = 1; _simHours = 8.0f; _outbreak = 0f; LogEvent("scenario", "Scenario: Morning Rush (Day 1 · 08:00)"); break;
                case "night": _dayNumber = 1; _simHours = 2.0f; _outbreak = 0f; LogEvent("scenario", "Scenario: Night Quiet (Day 1 · 02:00)"); break;
                case "outbreak3": _dayNumber = 3; _simHours = 14.0f; _outbreak = 0.42f; LogEvent("scenario", "Scenario: Outbreak Escalating (Day 3 · 42%)"); break;
                case "overrun": _dayNumber = 7; _simHours = 19.5f; _outbreak = 0.85f; LogEvent("scenario", "Scenario: City Overrun (Day 7 · 85%)"); break;
                default: _dayNumber = 1; _simHours = 8.5f; _outbreak = 0f; LogEvent("scenario", "Simulation reset (Day 1 · 08:30)"); break;
            }
        }

        private void EnsureLocalGraphs(float focusX, float focusZ, bool force)
        {
            var dx = focusX - _graphCenterX; var dz = focusZ - _graphCenterZ;
            if (!force && _hasGraph && dx * dx + dz * dz <= GraphRebuildShift * GraphRebuildShift) return;

            var localRoads = _scene.QuerySurfaceStreetsNear(focusX, focusZ, GraphStreamRadius);
            _sidewalkGraph = SidewalkGraphBuilder.Build(localRoads, 4.5f, 10f);
            _scene.AddTunnelLanesNear(localRoads, focusX, focusZ, GraphStreamRadius);
            _trafficSourceRoads = localRoads;
            _trafficGraph = TrafficLaneGraphBuilder.Build(localRoads, new TrafficLaneGraphSettings { SplitAtJunctions = true, SurfaceHeightMeters = 0f });
            _traffic = new TrafficSimulation(_trafficGraph, localRoads, _trafficSettings, _scene.Seed, 48);
            _crowd = new CrowdSimulation(_sidewalkGraph, _crowdSettings, _scene.Seed + 17, _scene.Terrain.SampleVec2);
            _graphCenterX = focusX; _graphCenterZ = focusZ; _hasGraph = true; _warmed = false;
            LogEvent("stream", $"Streamed local road graph ({_trafficGraph.LaneCount} lanes, {_sidewalkGraph.PathCount} sidewalks)");
        }

        private void WarmStart(float focusX, float focusZ)
        {
            var f3 = new Vector3(focusX, _scene.Terrain.Sample(focusX, focusZ), focusZ);
            var f2 = new Vector2(focusX, focusZ);
            for (var i = 0; i < 16; i++)
            {
                _crowd.Step(0.28f, f2, true, _outbreak);
                _traffic.Step(0.28f, f3, false, Vector3.zero, _outbreak);
            }
            if (ComputeLocalOutbreakIntensity(focusX, focusZ) >= 0.25f) SeedInitialOutbreakZombies(focusX, focusZ);
        }

        private void SeedInitialOutbreakZombies(float fx, float fz)
        {
            var localOutbreak = ComputeLocalOutbreakIntensity(fx, fz);
            if (localOutbreak < 0.25f) return;
            var want = Math.Min(_tuning.MaxZombies, (int)MathF.Round(localOutbreak * 26f));
            for (var i = _zombies.Count; i < want; i++)
            {
                var ang = (float)(_rng.NextDouble() * Math.PI * 2.0);
                var rad = 28f + (float)(_rng.NextDouble() * 95.0);
                var zx = fx + MathF.Cos(ang) * rad;
                var zz = fz + MathF.Sin(ang) * rad;
                if (!HasSpawnClearance(zx, zz, 2.2f)) { zx += MathF.Cos(i * 2.39996f) * 3.2f; zz += MathF.Sin(i * 2.39996f) * 3.2f; }
                _zombies.Add(new ActiveZombie { Id = _nextZombieId++, X = zx, Z = zz, Yaw = ang, WanderAngle = ang });
            }
        }

        private void StepOneFixedTick(float dt, GameSimStepRequest req)
        {
            _fixedTick++;
            var prevHour = _simHours;
            _simHours += dt / 60f;
            if (_simHours >= 24f) { _simHours -= 24f; _dayNumber++; _collapsesToday = 0; }
            if (prevHour > _simHours) _collapsesToday = 0;

            StepPlayer(dt, req);
            var focusX = _focusMode == "player" ? _playerX : req.FocusX;
            var focusZ = _focusMode == "player" ? _playerZ : req.FocusZ;
            var focus3 = new Vector3(focusX, _scene.Terrain.Sample(focusX, focusZ), focusZ);

            _crowd.Step(dt, new Vector2(focusX, focusZ), true, _outbreak);
            _indoor.Step(dt, _simHours, _outbreak);
            StepTurningAndZombies(dt, focusX, focusZ);

            _peopleBuf.Clear();
            var civs = _crowd.Civilians;
            for (var i = 0; i < civs.Count; i++)
            {
                var c = civs[i]; var rad = c.HeadingDegrees * Mathf.Deg2Rad;
                _peopleBuf.Add(new TrafficPerson(c.Position, new Vector3(MathF.Sin(rad) * c.SpeedMetersPerSecond, 0f, MathF.Cos(rad) * c.SpeedMetersPerSecond)));
            }
            for (var i = 0; i < _zombies.Count; i++)
            {
                var z = _zombies[i];
                _peopleBuf.Add(new TrafficPerson(new Vector3(z.X, _scene.Terrain.Sample(z.X, z.Z), z.Z), new Vector3(MathF.Sin(z.Yaw) * z.Speed, 0f, MathF.Cos(z.Yaw) * z.Speed)));
            }
            _traffic.SetPeople(_peopleBuf);

            var hasPlayer = _focusMode == "player";
            var playerPos = new Vector3(_playerX, _scene.Terrain.Sample(_playerX, _playerZ), _playerZ);
            _traffic.Step(dt, focus3, hasPlayer, playerPos, _outbreak);

            if (_traffic.HonkTotal > _lastHonkTotal) { _lastHonkTotal = _traffic.HonkTotal; LogEvent("traffic", "Car honked at player focus"); }
            if (_traffic.UTurnTotal > _lastUTurnTotal) { _lastUTurnTotal = _traffic.UTurnTotal; LogEvent("traffic", "Blocked car initiated give-up U-turn"); }
        }

        private void StepPlayer(float dt, GameSimStepRequest req)
        {
            if (_focusMode != "player") { _playerMoving = false; _playerSpeed = 0f; return; }
            var speed = req.PlayerSprint ? _tuning.PlayerRunSpeed : _tuning.PlayerWalkSpeed;
            float dx = req.PlayerMoveX, dz = req.PlayerMoveZ;

            if (MathF.Abs(dx) > 0.01f || MathF.Abs(dz) > 0.01f)
            {
                _playerTargetX = null; _playerTargetZ = null;
                var mag = MathF.Sqrt(dx * dx + dz * dz);
                _playerX += (dx / mag) * speed * dt; _playerZ += (dz / mag) * speed * dt;
                _playerYaw = MathF.Atan2(dx, dz); _playerSpeed = speed; _playerMoving = true;
                return;
            }
            if (_playerTargetX.HasValue && _playerTargetZ.HasValue)
            {
                var tx = _playerTargetX.Value - _playerX; var tz = _playerTargetZ.Value - _playerZ;
                var dist = MathF.Sqrt(tx * tx + tz * tz);
                if (dist > 0.45f)
                {
                    var step = MathF.Min(dist, speed * dt);
                    _playerX += (tx / dist) * step; _playerZ += (tz / dist) * step;
                    _playerYaw = MathF.Atan2(tx, tz); _playerSpeed = speed; _playerMoving = true;
                    return;
                }
                _playerTargetX = null; _playerTargetZ = null;
            }
            _playerSpeed = 0f; _playerMoving = false;
        }

        private void StepTurningAndZombies(float dt, float focusX, float focusZ)
        {
            var simSec = _fixedTick * (double)_tuning.FixedDeltaSeconds;
            var localOutbreak = ComputeLocalOutbreakIntensity(focusX, focusZ);
            var localCap = ResolveLocalAmbientZombieCap(localOutbreak);
            var phase = ResolveOutbreakPhase(localOutbreak);
            var frac = localOutbreak <= 0.01f ? 0f : CollapseBudget.FractionForPhase(phase, _tuning.OutbreakIncipientFraction, _tuning.OutbreakEscalatingFraction, _tuning.OutbreakSaturatedFraction);
            var civs = _crowd.Civilians;

            if (localOutbreak <= 0.01f && _turnScheduler.Count > 0 && _zombies.Count == 0)
                _turnScheduler = new TurnScheduler();

            if (frac > 0f && _zombies.Count + _turnScheduler.Count < localCap && civs.Count > 0)
            {
                var owed = CollapseBudget.Owed(Math.Max(12, civs.Count * 2), frac, 1f, _simHours / 24f, _collapsesToday);
                if (owed > 0 && (_fixedTick % 12 == 0))
                {
                    var idx = Math.Clamp((int)(_rng.NextDouble() * civs.Count), 0, civs.Count - 1);
                    var pick = civs[idx];
                    var uid = "civ-" + pick.Id;
                    if (TurnRules.RoleTurns(UnitRole.Survivor, false))
                    {
                        var delay = TurnRules.DelaySeconds(uid, _scene.Seed, _tuning.TurnDelayMinSeconds, _tuning.TurnDelayMaxSeconds);
                        if (_turnScheduler.Schedule(new PendingTurn(uid, simSec + delay, new Zombera.Sim.SimVec3(pick.Position.x, pick.Position.y, pick.Position.z), pick.HeadingDegrees, "civilian", pick.PersonId)))
                        {
                            _collapsesToday++;
                            LogEvent("collapse", $"Civilian #{pick.Id} collapsed (rising in {delay:F1}s)");
                        }
                    }
                }
            }

            _dueTurns.Clear();
            var risen = _turnScheduler.CollectDue(simSec, _dueTurns);
            for (var i = 0; i < risen && _zombies.Count < localCap; i++)
            {
                var turn = _dueTurns[i];
                _zombies.Add(new ActiveZombie { Id = _nextZombieId++, X = turn.Position.x, Z = turn.Position.z, Yaw = turn.Yaw * Mathf.Deg2Rad, State = "rising" });
                _totalTurned++;
                LogEvent("turn", $"Collapsed victim rose as Zombie #{_nextZombieId - 1}");
            }

            StepZombiePursuit(dt, focusX, focusZ, simSec, civs, localOutbreak, localCap);
        }

        private void StepZombiePursuit(
            float dt, float focusX, float focusZ, double simSec,
            IReadOnlyList<CrowdSimCivilian> civs, float localOutbreak, int localCap)
        {
            var threat2 = _tuning.ZombieThreatRadius * _tuning.ZombieThreatRadius;
            var bite2 = _tuning.ZombieBiteRadius * _tuning.ZombieBiteRadius;
            for (var i = _zombies.Count - 1; i >= 0; i--)
            {
                var z = _zombies[i];
                if ((z.X - focusX) * (z.X - focusX) + (z.Z - focusZ) * (z.Z - focusZ) > 260f * 260f) { _zombies.RemoveAt(i); continue; }

                var hasTarget = TryAcquireZombieTarget(z, civs, threat2, out var tx, out var tz, out var targetCivId, out var bestD2);
                ComputeZombieSeparation(i, out var sepVx, out var sepVz);
                StepSmoothZombieMotion(z, hasTarget, tx, tz, sepVx, sepVz, dt);

                if (hasTarget && localOutbreak > 0.01f && targetCivId >= 0 && bestD2 <= bite2 && _zombies.Count + _turnScheduler.Count < localCap)
                {
                    var uid = "bite-" + targetCivId;
                    var delay = TurnRules.DelaySeconds(uid, _scene.Seed, _tuning.TurnDelayMinSeconds, _tuning.TurnDelayMaxSeconds);
                    if (_turnScheduler.Schedule(new PendingTurn(uid, simSec + delay, new Zombera.Sim.SimVec3(tx, 0f, tz), 0f, "civilian", -1)))
                        LogEvent("bite", $"Zombie #{z.Id} bit Civilian #{targetCivId} (turns in {delay:F1}s)");
                }
            }
            ResolveZombieOverlapPass();
        }
    }
}
