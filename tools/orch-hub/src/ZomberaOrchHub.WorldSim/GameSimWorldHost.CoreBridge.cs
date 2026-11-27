// GameSimWorldHost.CoreBridge.cs — Integrates canonical Zombera.Sim Phase D modules (ZnmNavMesh/ZnmNavQuery,
// ZombieDecisionEngine, SimSquadEngine, HouseDoorRuntimeCore, CombatDecisionCore, GameSimWorld) into
// GameSimWorldHost so the Orch Game tab runs the exact same SimCore logic as Unity.

using System;
using System.Collections.Generic;
using Zombera.Sim;
using Zombera.Sim.Doors;
using Zombera.Sim.Nav;
using Zombera.Sim.Runtime;
using Zombera.Sim.Squad;
using Zombera.Sim.Zombie;

namespace ZomberaOrchHub.WorldSim
{
    public sealed partial class GameSimWorldHost
    {
        private ZnmNavMesh _navMesh;
        private ZnmNavQuery _navQuery;
        private float _navCenterX;
        private float _navCenterZ;
        private bool _hasNav;
        private readonly List<GameSimNavCellDto> _navOverlayCells = new(256);

        private GameSimWorld _simWorld;
        private readonly List<ZombieTargetCandidate> _coreTargets = new(64);
        private GameSimTickSummary _lastCoreSummary;

        private void EnsureCoreWorld(float focusX, float focusZ, bool forceReset)
        {
            if (forceReset || _simWorld == null)
            {
                _simWorld = new GameSimWorld(_scene.Seed, new Zombera.Sim.GameSimTuning
                {
                    FixedTickSeconds = _tuning.FixedDeltaSeconds,
                    ZombieSpeedMps = _tuning.ZombieChaseSpeed,
                    ZombieDetectRadiusMeters = MathF.Max(22f, _tuning.ZombieThreatRadius * 1.4f),
                    ZombieBiteRadiusMeters = _tuning.ZombieBiteRadius,
                    PlayerMoveSpeedMps = _tuning.PlayerWalkSpeed
                });
                _simWorld.SetPlayerPosition(new SimVec3(focusX, _scene.Terrain.Sample(focusX, focusZ), focusZ));
                _simWorld.SpawnDefaultSquad(3);
                _hasNav = false;
            }

            var dx = focusX - _navCenterX;
            var dz = focusZ - _navCenterZ;
            if (!forceReset && _hasNav && dx * dx + dz * dz <= 140f * 140f) return;

            RebuildLocalNavAndDoors(focusX, focusZ);
        }

        private void RebuildLocalNavAndDoors(float fx, float fz)
        {
            const float cellSize = 12f;
            const int cols = 20;
            const int rows = 20;
            var originX = fx - (cols * cellSize * 0.5f);
            var originZ = fz - (rows * cellSize * 0.5f);

            var localBldgs = new List<(int Idx, WorldSimBuildingMeta B)>(64);
            for (var i = 0; i < _scene.Buildings.Count; i++)
            {
                var b = _scene.Buildings[i];
                if (MathF.Abs(b.X - fx) <= 135f && MathF.Abs(b.Z - fz) <= 135f) localBldgs.Add((i, b));
            }

            _navOverlayCells.Clear();
            _navMesh = ZnmNavMesh.BuildFromGrid(originX, originZ, cellSize, cols, rows,
                (x, z) => _scene.Terrain.Sample(x, z),
                (x, z) =>
                {
                    for (var i = 0; i < localBldgs.Count; i++)
                    {
                        var b = localBldgs[i].B;
                        if (MathF.Abs(x - b.X) <= b.Width * 0.45f && MathF.Abs(z - b.Z) <= b.Depth * 0.45f)
                            return true;
                    }
                    return false;
                });
            _navQuery = new ZnmNavQuery(_navMesh);
            _simWorld.Nav = _navQuery;

            // Sample lightweight overlay cells for 2D/3D NavMesh visualization (capped to keep frames fast)
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                var cx = originX + (c + 0.5f) * cellSize;
                var cz = originZ + (r + 0.5f) * cellSize;
                if (_navQuery.TrySample(new SimVec3(cx, 0f, cz), 1.0f, -1, out var pt))
                    _navOverlayCells.Add(new GameSimNavCellDto { X = MathF.Round(cx, 1), Y = MathF.Round(pt.y, 2), Z = MathF.Round(cz, 1), Size = cellSize });
            }

            // Register front doors for up to 16 nearest buildings into HouseDoorRuntimeCore
            for (var i = 0; i < localBldgs.Count && i < 16; i++)
            {
                var (bIdx, b) = localBldgs[i];
                var dPos = new SimVec3(b.X, _scene.Terrain.Sample(b.X, b.Z), b.Z + b.Depth * 0.5f);
                var barricaded = _outbreak >= 0.25f || (bIdx % 3 == 0);
                _simWorld.Doors.RegisterDoor(bIdx, "bldg:" + bIdx, 0, dPos, barricaded, 100f);
            }

            _navCenterX = fx;
            _navCenterZ = fz;
            _hasNav = true;
        }

        private void ApplySquadAndDoorCommands(GameSimStepRequest req)
        {
            if (_simWorld == null) return;
            _simWorld.SetPlayerPosition(new SimVec3(_playerX, _scene.Terrain.Sample(_playerX, _playerZ), _playerZ), _playerYaw * (180f / MathF.PI));
            _simWorld.SetOutbreakOverride(_outbreak);

            if (!string.IsNullOrWhiteSpace(req.SquadFormation) &&
                Enum.TryParse<SimFormationType>(req.SquadFormation, true, out var form))
            {
                _simWorld.Formation = form;
            }

            if (!string.IsNullOrWhiteSpace(req.SquadOrder) &&
                Enum.TryParse<SimSquadOrderKind>(req.SquadOrder, true, out var order))
            {
                var tx = req.SquadTargetX ?? _playerX;
                var tz = req.SquadTargetZ ?? _playerZ;
                var tgt = new SimVec3(tx, _scene.Terrain.Sample(tx, tz), tz);
                _simWorld.IssueSquadOrder(order, tgt, _simWorld.Formation);
                LogEvent("squad", $"Squad order: {order} ({_simWorld.Formation}) -> ({tx:F0}, {tz:F0})");
            }

            if (req.ToggleBarricadeHouseId.HasValue)
            {
                var hid = req.ToggleBarricadeHouseId.Value;
                var canPass = _simWorld.Doors.CanTraverse(hid, 0, true);
                _simWorld.Doors.SetBarricaded(hid, 0, canPass, 100f, _fixedTick, _simWorld.Intents);
                LogEvent("door", $"Building #{hid} door {(canPass ? "barricaded" : "opened")}");
            }
        }

        private void StepCoreWorldTick(float dt, float focusX, float focusZ)
        {
            if (_simWorld == null) return;
            _coreTargets.Clear();
            var civs = _crowd.Civilians;
            for (var i = 0; i < civs.Count; i++)
            {
                var c = civs[i];
                _coreTargets.Add(new ZombieTargetCandidate(10000 + c.Id,
                    new SimVec3(c.Position.x, c.Position.y, c.Position.z), false, false));
            }

            // Mirror newly risen zombies from TurnScheduler into GameSimWorld (keeping capped count)
            while (_simWorld.Zombies.Count < _zombies.Count && _simWorld.Zombies.Count < _tuning.MaxZombies)
            {
                var src = _zombies[_simWorld.Zombies.Count];
                _simWorld.SpawnZombie(new SimVec3(src.X, _scene.Terrain.Sample(src.X, src.Z), src.Z), src.Yaw * (180f / MathF.PI));
            }

            var prevIntents = _simWorld.Intents.Intents.Count;
            _lastCoreSummary = _simWorld.StepOneTick(_coreTargets, null);

            // Surface key SimCore intents (kills, bites, door breaches) into the event trace
            var intents = _simWorld.Intents.Intents;
            for (var i = prevIntents; i < intents.Count; i++)
            {
                var it = intents[i];
                if (it.Tag == "squad_kill") LogEvent("combat", $"Squad #{it.ActorId.Value} killed Zombie #{it.TargetId.Value}");
                else if (it.Tag == "door_breached") LogEvent("door", $"Zombie #{it.ActorId.Value} breached Building #{it.TargetId.Value} door!");
            }
        }

        private List<GameSimSquadDto> BuildSquadDtos()
        {
            var list = new List<GameSimSquadDto>(8);
            if (_simWorld == null) return list;
            for (var i = 0; i < _simWorld.Squad.Count; i++)
            {
                var m = _simWorld.Squad[i];
                var gy = _scene.Terrain.Sample(m.Position.x, m.Position.z);
                list.Add(new GameSimSquadDto
                {
                    Id = m.Id, Name = m.Name,
                    Sex = (m.Id % 2 == 0) ? "female" : "male",
                    X = MathF.Round(m.Position.x, 2), Y = MathF.Round(gy, 2), Z = MathF.Round(m.Position.z, 2),
                    Yaw = MathF.Round(m.YawDeg * (MathF.PI / 180f), 4),
                    Speed = MathF.Round(m.Speed, 2), Health = MathF.Round(m.Health, 1),
                    Order = m.Order.ToString(), Intent = m.ActiveIntent.ToString(),
                    SlotX = MathF.Round(m.AssignedSlot.x, 1), SlotZ = MathF.Round(m.AssignedSlot.z, 1)
                });
            }
            return list;
        }

        private List<GameSimDoorDto> BuildDoorDtos(out int intact, out int breached)
        {
            intact = 0; breached = 0;
            var list = new List<GameSimDoorDto>(16);
            if (_simWorld == null) return list;
            var doors = _simWorld.Doors.Doors;
            for (var i = 0; i < doors.Count; i++)
            {
                var d = doors[i];
                if (d.BreachState == DoorBreachState.Breached) breached++; else intact++;
                list.Add(new GameSimDoorDto
                {
                    HouseId = d.HouseId, DoorIndex = d.DoorIndex,
                    X = MathF.Round(d.Position.x, 2), Y = MathF.Round(d.Position.y, 2), Z = MathF.Round(d.Position.z, 2),
                    State = d.BreachState.ToString(),
                    BarricadeHp = MathF.Round(d.BarricadeHp, 1), MaxBarricadeHp = MathF.Round(d.MaxBarricadeHp, 1)
                });
            }
            return list;
        }
    }
}
