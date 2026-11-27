// GameSimWorldHost.Snapshot.cs — Population zone updates, budget resolution, frame DTO assembly,
// deterministic FNV-1a state hashing, and per-system parity status reporting.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Systems;
using Zombera.World.Population;

namespace ZomberaOrchHub.WorldSim
{
    public sealed partial class GameSimWorldHost
    {
        private CityPopRuntime UpdateZones(float fx, float fz, float faceX, float faceZ, out int t0, out int t1, out int t2, out int livingNearby)
        {
            t0 = 0; t1 = 0; t2 = 0; livingNearby = 0;
            CityPopRuntime nearest = null;
            var best2 = float.MaxValue;
            for (var i = 0; i < _scene.Cities.Count; i++)
            {
                var c = _scene.Cities[i];
                var d2 = (c.Settlement.CenterX - fx) * (c.Settlement.CenterX - fx) + (c.Settlement.CenterZ - fz) * (c.Settlement.CenterZ - fz);
                if (d2 < best2) { best2 = d2; nearest = c; }
            }
            if (nearest != null)
            {
                nearest.Zones.Update(_simHours * 3600.0, fx, fz, faceX, faceZ);
                t2 = nearest.Zones.T2CivilianCount + nearest.Zones.T2ZombieCount;
                t1 = nearest.Zones.T1Count;
                livingNearby = Math.Max(t2 + t1, 60);
            }
            t0 = Math.Max(0, _scene.TotalResidents - t1 - t2);
            return nearest;
        }

        private void ApplyBudgets(CityPopRuntime city, int livingNearby)
        {
            var maxCars = _tuning.MaxCars;
            var maxPeds = _tuning.MaxPedestrians;
            if (maxCars <= 0) _traffic.DesiredCount = 0;
            else if (city != null)
            {
                var target = TrafficTargetPolicy.ResolveTrafficTarget(livingNearby, _simHours, _outbreak, maxCars, city.ResidentCount);
                _traffic.DesiredCount = Math.Clamp(target, _outbreak >= 0.99f ? 0 : Math.Min(4, maxCars), maxCars);
            }
            else _traffic.DesiredCount = null;

            if (maxPeds <= 0) _crowd.DesiredCount = 0;
            else
            {
                var tod = DensityField.TimeOfDayFactor(_simHours);
                var pedTarget = (int)MathF.Round(maxPeds * Math.Clamp(tod * 1.15f, 0.2f, 1f) * (1f - _outbreak * 0.85f));
                _crowd.DesiredCount = Math.Clamp(pedTarget, _outbreak >= 0.99f ? 0 : Math.Min(6, maxPeds), maxPeds);
            }
        }

        private GameSimFrame BuildFrame(
            GameSimStepRequest req, CityPopRuntime city, float fx, float fz, int t0, int t1, int t2, double stepMs)
        {
            var cars = BuildCars(req.CamX, req.CamY, req.CamZ, out var carsReal, out var carsProxy);
            var peds = BuildPeds(req.CamX, req.CamY, req.CamZ, out var pedsReal, out var pedsProxy);
            var zombies = BuildZombies(req.CamX, req.CamY, req.CamZ, out var zReal, out var zProxy);
            var squad = BuildSquadDtos();
            var doors = BuildDoorDtos(out var doorsIntact, out var doorsBreached);

            var nearby = new List<WorldSimBuildingSummaryDto>(28);
            var peeks = new List<WorldSimBuildingSummaryDto>(6);
            _indoor.QueryBuildingsAround(fx, fz, req.CamX, req.CamZ, 260f, _tuning.InteriorPeekDistMeters, req.AutoPeek, req.PinnedBuildingIdx, _simHours, _outbreak, nearby, peeks);

            var totalMin = ((int)MathF.Floor(_simHours * 60f) % 1440 + 1440) % 1440;
            var clock = $"{totalMin / 60:D2}:{totalMin % 60:D2}";
            var dayPhase = _simHours < 5.5f || _simHours >= 21f ? "Night" : (_simHours < 8f ? "Dawn" : (_simHours < 18f ? "Day" : "Dusk"));

            return new GameSimFrame
            {
                Ok = true,
                SeedId = _seedId,
                FixedTick = _fixedTick,
                DayNumber = _dayNumber,
                SimHours = MathF.Round(_simHours, 3),
                ClockText = clock,
                DayPhase = dayPhase,
                OutbreakPhase = ResolveOutbreakPhase(_outbreak).ToString(),
                Outbreak = MathF.Round(_outbreak, 3),
                StateHash = ComputeStateHash(cars, peds, zombies),
                IntentHash = _lastCoreSummary.IntentHash.ToString("x8"),
                StepMs = Math.Round(stepMs, 2),
                FocusX = MathF.Round(fx, 1),
                FocusZ = MathF.Round(fz, 1),
                FocusMode = _focusMode,
                SettlementName = city != null ? city.Settlement.Name : "Wilderness",
                SquadFormation = _simWorld != null ? _simWorld.Formation.ToString() : "Wedge",
                Player = new GameSimPlayerDto
                {
                    Active = _focusMode == "player",
                    X = MathF.Round(_playerX, 2),
                    Y = MathF.Round(_scene.Terrain.Sample(_playerX, _playerZ), 2),
                    Z = MathF.Round(_playerZ, 2),
                    Yaw = MathF.Round(_playerYaw, 4),
                    Speed = MathF.Round(_playerSpeed, 2),
                    Moving = _playerMoving,
                    TargetX = _playerTargetX.HasValue ? MathF.Round(_playerTargetX.Value, 1) : null,
                    TargetZ = _playerTargetZ.HasValue ? MathF.Round(_playerTargetZ.Value, 1) : null
                },
                Tuning = CloneTuning(_tuning),
                Stats = new WorldSimStatsDto
                {
                    LaneCount = _trafficGraph.LaneCount, SidewalkCount = _sidewalkGraph.PathCount,
                    TotalBuildings = _scene.Buildings.Count, TotalHouseholds = _scene.TotalHouseholds, TotalResidents = _scene.TotalResidents,
                    CarsActive = cars.Count, CarsTarget = _traffic.TargetCount, CarsReal = carsReal, CarsProxy = carsProxy,
                    PedsActive = peds.Count, PedsTarget = _crowd.TargetCount, PedsReal = pedsReal, PedsProxy = pedsProxy,
                    PopT0Data = t0, PopT1Proxy = t1, PopT2Real = t2,
                    BuildingsInteriorLive = peeks.Count, BuildingsDataSim = Math.Max(0, _scene.Buildings.Count - peeks.Count),
                    ActivityCounts = _indoor.SampleGlobalActivityCounts(_simHours, _outbreak)
                },
                ZombiesActive = zombies.Count, ZombiesReal = zReal, ZombiesProxy = zProxy,
                PendingTurns = _turnScheduler.Count, TotalTurned = _totalTurned,
                HonkTotal = _traffic.HonkTotal, UTurnTotal = _traffic.UTurnTotal,
                NavTriCount = _navMesh != null ? _navMesh.TriangleCount : 0,
                DoorsIntact = doorsIntact, DoorsBreached = doorsBreached,
                Cars = cars, Pedestrians = peds, Zombies = zombies,
                Squad = squad, Doors = doors, NavCells = _navOverlayCells,
                NearbyBuildings = nearby, PeekBuildings = peeks,
                TacticalCells = BuildTacticalCells(city, fx, fz),
                Events = new List<GameSimEventDto>(_events),
                Systems = BuildSystemStatuses(),
                PlaytestOverlay = BuildPlaytestOverlay()
            };
        }

        private List<WorldSimCarDto> BuildCars(float cx, float cy, float cz, out int realC, out int proxyC)
        {
            realC = 0; proxyC = 0;
            var src = _traffic.Cars;
            var list = new List<WorldSimCarDto>(src.Count);
            for (var i = 0; i < src.Count; i++)
            {
                var car = src[i];
                _traffic.GetPresentationPose(car, out var pos, out var tan);
                var gy = _scene.Terrain.Sample(pos.x, pos.z);
                var dist = MathF.Sqrt((pos.x - cx) * (pos.x - cx) + (gy - cy) * (gy - cy) + (pos.z - cz) * (pos.z - cz));
                var isReal = dist <= _tuning.CarRealDistMeters;
                if (isReal) realC++; else proxyC++;
                var useMil = (_outbreak >= 0.20f && ((car.Id * 7 + car.PrefabIndex) % 10) < (int)(_outbreak * 7f))
                    || ((car.Id % 14) == 0);
                var kind = useMil
                    ? MilitaryVehicleKinds[Math.Abs(car.Id + car.PrefabIndex) % MilitaryVehicleKinds.Length]
                    : CivilianVehicleKinds[Math.Abs(car.PrefabIndex) % CivilianVehicleKinds.Length];
                list.Add(new WorldSimCarDto
                {
                    Id = car.Id, X = MathF.Round(pos.x, 2), Y = MathF.Round(gy, 2), Z = MathF.Round(pos.z, 2),
                    Yaw = MathF.Round(MathF.Atan2(tan.x, tan.z), 4), Speed = MathF.Round(car.Kinematics.Speed, 2),
                    Kind = kind,
                    State = car.State.ToString(), Lod = isReal ? "real" : "proxy", Dist = MathF.Round(dist, 1)
                });
            }
            return list;
        }

        private List<WorldSimPedDto> BuildPeds(float cx, float cy, float cz, out int realC, out int proxyC)
        {
            realC = 0; proxyC = 0;
            var src = _crowd.Civilians;
            var list = new List<WorldSimPedDto>(src.Count);
            for (var i = 0; i < src.Count; i++)
            {
                var c = src[i];
                var gy = _scene.Terrain.Sample(c.Position.x, c.Position.z);
                var dist = MathF.Sqrt((c.Position.x - cx) * (c.Position.x - cx) + (gy - cy) * (gy - cy) + (c.Position.z - cz) * (c.Position.z - cz));
                var isReal = dist <= _tuning.PedRealDistMeters;
                if (isReal) realC++; else proxyC++;
                var pid = c.PersonId >= 0 ? c.PersonId : (c.Id * 997);
                list.Add(new WorldSimPedDto
                {
                    Id = c.Id, X = MathF.Round(c.Position.x, 2), Y = MathF.Round(gy, 2), Z = MathF.Round(c.Position.z, 2),
                    Yaw = MathF.Round(c.HeadingDegrees * Mathf.Deg2Rad, 4), Speed = MathF.Round(c.SpeedMetersPerSecond, 2),
                    Gait = c.Gait.ToString(), Paused = c.IsPaused, Fleeing = c.IsFleeing,
                    BodyIdx = Math.Abs(c.PrefabIndex) % 12, Name = IndoorActivitySim.NameForPerson(pid),
                    Sex = IndoorActivitySim.SexForPerson(pid),
                    Lod = isReal ? "real" : "proxy", Dist = MathF.Round(dist, 1)
                });
            }
            return list;
        }

        private List<GameSimZombieDto> BuildZombies(float cx, float cy, float cz, out int realC, out int proxyC)
        {
            realC = 0; proxyC = 0;
            var list = new List<GameSimZombieDto>(_zombies.Count);
            for (var i = 0; i < _zombies.Count; i++)
            {
                var z = _zombies[i];
                var gy = _scene.Terrain.Sample(z.X, z.Z);
                var dist = MathF.Sqrt((z.X - cx) * (z.X - cx) + (gy - cy) * (gy - cy) + (z.Z - cz) * (z.Z - cz));
                var isReal = dist <= _tuning.PedRealDistMeters;
                if (isReal) realC++; else proxyC++;
                list.Add(new GameSimZombieDto
                {
                    Id = z.Id, X = MathF.Round(z.X, 2), Y = MathF.Round(gy, 2), Z = MathF.Round(z.Z, 2),
                    Yaw = MathF.Round(z.Yaw, 4), Speed = MathF.Round(z.Speed, 2), State = z.State,
                    Sex = (z.Id % 2 == 0) ? "female" : "male",
                    Lod = isReal ? "real" : "proxy", Dist = MathF.Round(dist, 1),
                    Health = MathF.Round(z.Health, 1)
                });
            }
            return list;
        }

        private static List<GameSimTacticalCellDto> BuildTacticalCells(CityPopRuntime city, float fx, float fz)
        {
            var list = new List<GameSimTacticalCellDto>(64);
            if (city == null) return list;
            var f = city.Field;
            for (var c = 0; c < f.CellCount && list.Count < 140; c++)
            {
                var x = f.CellCenterX(c); var z = f.CellCenterZ(c);
                if ((x - fx) * (x - fx) + (z - fz) * (z - fz) > 360f * 360f) continue;
                list.Add(new GameSimTacticalCellDto { X = MathF.Round(x, 1), Z = MathF.Round(z, 1), Size = f.CellSizeMeters, Density = MathF.Round(f.CellDensity(c), 2), Tier = city.Zones.TierAt(c) });
            }
            return list;
        }

        private string ComputeStateHash(List<WorldSimCarDto> cars, List<WorldSimPedDto> peds, List<GameSimZombieDto> zombies)
        {
            unchecked
            {
                uint h = 2166136261u;
                void Mix(int v) { h ^= (uint)v; h *= 16777619u; }
                Mix((int)_fixedTick); Mix(_dayNumber); Mix((int)(_simHours * 100f));
                Mix((int)(_playerX * 10f)); Mix((int)(_playerZ * 10f));
                Mix(_totalTurned); Mix(_turnScheduler.Count);
                for (var i = 0; i < cars.Count; i++) { Mix(cars[i].Id); Mix((int)(cars[i].X * 10f)); Mix((int)(cars[i].Z * 10f)); }
                for (var i = 0; i < peds.Count; i++) { Mix(peds[i].Id); Mix((int)(peds[i].X * 10f)); Mix((int)(peds[i].Z * 10f)); }
                for (var i = 0; i < zombies.Count; i++) { Mix(zombies[i].Id); Mix((int)(zombies[i].X * 10f)); Mix((int)(zombies[i].Z * 10f)); }
                return h.ToString("x8");
            }
        }

        private List<GameSimSystemStatusDto> BuildSystemStatuses()
        {
            var list = new List<GameSimSystemStatusDto>
            {
                new() { Name = "Population & T0/T1/T2", Status = "shared", Source = "Zombera.Sim/Population", Detail = $"{_scene.TotalResidents:N0} residents · NpcDayAgenda · SimLodPolicy" },
                new() { Name = "Outbreak & Turning", Status = "shared", Source = "Zombera.Sim/{Outbreak,Turning}", Detail = $"OutbreakGateRules + CollapseBudget + TurnScheduler ({_turnScheduler.Count} pend, {_totalTurned} risen)" },
                new() { Name = "Indoor Data + Cutaway", Status = "shared", Source = "Zombera.Sim/Indoor", Detail = "IndoorActivityEngine states at range · UMA rooms <=58m" },
                new() { Name = "Zombie Brain & Cones", Status = "shared", Source = "Zombera.Sim/Zombie", Detail = $"ZombieDecisionEngine ({_zombies.Count} active, vision cones + door breach)" },
                new() { Name = "NavMesh ZNM2 Query", Status = "shared", Source = "Zombera.Sim/Nav (A* + Funnel)", Detail = $"{(_navMesh != null ? _navMesh.TriangleCount : 0)} tris · ZnmNavQuery + Gate G6" },
                new() { Name = "Combat Melee & Squad", Status = "shared", Source = "Zombera.Sim/{Combat,Squad}", Detail = $"{(_simWorld != null ? _simWorld.Squad.Count : 0)} squad ({(_simWorld != null ? _simWorld.Formation.ToString() : "Wedge")}) · CombatDecisionCore" },
                new() { Name = "Doors & Barricades", Status = "shared", Source = "Zombera.Sim/Doors", Detail = $"HouseDoorRuntimeCore ({(_simWorld != null ? _simWorld.Doors.Doors.Count : 0)} local doors)" },
                new() { Name = "Traffic & Sidewalk Crowd", Status = "linked", Source = "CityPipeline/{Traffic,Crowd}", Detail = $"{_trafficGraph.LaneCount} lanes · {_sidewalkGraph.PathCount} sidewalks (O(P) spatial hash)" }
            };
            AppendPlaytestSystemStatuses(list);
            return list;
        }

        private static OutbreakPhase ResolveOutbreakPhase(float p) =>
            p <= 0.01f ? OutbreakPhase.Dormant : (p < 0.30f ? OutbreakPhase.Incipient : (p < 0.72f ? OutbreakPhase.Escalating : OutbreakPhase.Saturated));

        private void LogEvent(string kind, string text)
        {
            var totalMin = ((int)MathF.Floor(_simHours * 60f) % 1440 + 1440) % 1440;
            _events.AddFirst(new GameSimEventDto { Tick = _fixedTick, Clock = $"{totalMin / 60:D2}:{totalMin % 60:D2}", Kind = kind, Text = text });
            while (_events.Count > 32) _events.RemoveLast();
        }

        private static GameSimTuning CloneTuning(GameSimTuning s) => new()
        {
            Schema = s.Schema, FixedDeltaSeconds = s.FixedDeltaSeconds,
            CarRealDistMeters = s.CarRealDistMeters, PedRealDistMeters = s.PedRealDistMeters, InteriorPeekDistMeters = s.InteriorPeekDistMeters,
            MaxCars = s.MaxCars, MaxPedestrians = s.MaxPedestrians, MaxZombies = s.MaxZombies,
            OutbreakIncipientFraction = s.OutbreakIncipientFraction, OutbreakEscalatingFraction = s.OutbreakEscalatingFraction,
            OutbreakSaturatedFraction = s.OutbreakSaturatedFraction, TurnDelayMinSeconds = s.TurnDelayMinSeconds,
            TurnDelayMaxSeconds = s.TurnDelayMaxSeconds, ZombieChaseSpeed = s.ZombieChaseSpeed,
            ZombieThreatRadius = s.ZombieThreatRadius, ZombieBiteRadius = s.ZombieBiteRadius,
            PlayerWalkSpeed = s.PlayerWalkSpeed, PlayerRunSpeed = s.PlayerRunSpeed
        };
    }
}
