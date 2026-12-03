// WorldSimEngine.cs — Runs Zombera's exact TrafficSimulation, CrowdSimulation,
// PopulationStore / MaterializationZones / TrafficTargetPolicy, and IndoorActivitySim
// in one synchronized multi-LOD world simulation tick per seed.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Population;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace ZomberaOrchHub.WorldSim
{
    public sealed class WorldSimEngine
    {
        private static readonly string[] VehicleKinds =
        {
            "svp_car1", "svp_car2", "svp_car3", "svp_car4", "svp_car5",
            "svp_sedan1", "svp_sedan2", "svp_sedan3", "svp_sedan4", "svp_sedan5",
            "svp_jeep1", "svp_jeep2", "svp_jeep3", "svp_jeep4", "svp_jeep5",
            "svp_microbus1", "svp_microbus2", "svp_microbus3", "svp_microbus4", "svp_microbus5",
            "svp_sportcar1", "svp_sportcar2", "svp_sportcar3", "svp_sportcar4", "svp_sportcar5",
            "svp_truck1", "svp_specialcar1", "svp_specialcar2", "svp_specialcar3",
            "mil_car1", "mil_militarytruck1", "mil_landarmored1"
        };

        private readonly string _seedId;
        private readonly LoadedWorldSimScene _scene;
        private readonly TrafficSimulationSettings _trafficSettings;
        private readonly CrowdSimulationSettings _crowdSettings;
        private List<RoadPolyline> _trafficSourceRoads;
        private TrafficLaneGraph _trafficGraph = TrafficLaneGraph.Empty;
        private SidewalkGraph _sidewalkGraph = SidewalkGraph.Empty;
        private TrafficSimulation _traffic;
        private CrowdSimulation _crowd;
        private readonly IndoorActivitySim _indoor;
        private readonly List<TrafficPerson> _peopleBuffer = new(64);
        private readonly object _gate = new();

        private float _simHours = 8.5f;
        private float _outbreak;
        private bool _hasGraph;
        private float _graphCenterX;
        private float _graphCenterZ;
        private bool _warmed;
        private float _lastFocusX;
        private float _lastFocusZ;
        private const float GraphStreamRadius = 680f;
        private const float GraphRebuildShift = 300f;

        public WorldSimEngine(string seedId, LoadedWorldSimScene scene)
        {
            _seedId = seedId;
            _scene = scene;
            _indoor = new IndoorActivitySim(scene);

            _trafficSettings = new TrafficSimulationSettings
            {
                MaxActiveCars = 48,
                SpawnIntervalSeconds = 0.25f,
                SpawnRingInnerMeters = 35f,
                SpawnRingOuterMeters = 260f,
                DespawnSoftRadiusMeters = 240f,
                DespawnHardRadiusMeters = 360f,
                SpawnAttemptsPerInterval = 28,
                PrefabCount = VehicleKinds.Length,
                Motion = new TrafficMotionSettings()
            };

            _crowdSettings = new CrowdSimulationSettings
            {
                MaxCivilians = 40,
                SpawnMinDistanceMeters = 15f,
                SpawnMaxDistanceMeters = 135f,
                DespawnDistanceMeters = 175f,
                AboveTargetLeaveDistanceMeters = 95f,
                SpawnIntervalSeconds = 0.25f,
                PrefabCount = 12,
                Walk = new CivilianWalkSettings
                {
                    SpeedMinMetersPerSecond = 1.2f,
                    SpeedMaxMetersPerSecond = 1.5f,
                    RunSpeedMinMetersPerSecond = 3.0f,
                    RunSpeedMaxMetersPerSecond = 3.8f,
                    AccelerationSeconds = 0.5f,
                    IdlePauseChancePerSecond = 0.06f,
                    IdlePauseMinSeconds = 2f,
                    IdlePauseMaxSeconds = 6f,
                    HeightSampleIntervalSeconds = 0.25f,
                    SurfaceLiftMeters = 0.12f,
                    TurnDegreesPerSecond = 140f
                }
            };

            _traffic = new TrafficSimulation(_trafficGraph, Array.Empty<Zombera.World.Roads.RoadPolyline>(), _trafficSettings, _scene.Seed, 48);
            _crowd = new CrowdSimulation(_sidewalkGraph, _crowdSettings, _scene.Seed + 17, _scene.Terrain.SampleVec2);
        }

        private void EnsureLocalGraphsForFocus(float focusX, float focusZ, bool forceRebuild)
        {
            var dx = focusX - _graphCenterX;
            var dz = focusZ - _graphCenterZ;
            if (!forceRebuild && _hasGraph && (dx * dx + dz * dz) <= GraphRebuildShift * GraphRebuildShift)
                return;

            var localRoads = _scene.QuerySurfaceStreetsNear(focusX, focusZ, GraphStreamRadius);
            _sidewalkGraph = SidewalkGraphBuilder.Build(localRoads, 4.5f, 10f);
            _scene.AddTunnelLanesNear(localRoads, focusX, focusZ, GraphStreamRadius);
            _trafficSourceRoads = localRoads;
            _trafficGraph = TrafficLaneGraphBuilder.Build(localRoads, new TrafficLaneGraphSettings
            {
                SplitAtJunctions = true,
                SurfaceHeightMeters = 0f
            });
            _traffic = new TrafficSimulation(_trafficGraph, localRoads, _trafficSettings, _scene.Seed, 48);
            _crowd = new CrowdSimulation(_sidewalkGraph, _crowdSettings, _scene.Seed + 17, _scene.Terrain.SampleVec2);
            _graphCenterX = focusX;
            _graphCenterZ = focusZ;
            _hasGraph = true;
            _warmed = false;
        }

        public WorldSimBuildingSummaryDto GetBuildingDetail(int buildingIdx, float camX, float camZ)
        {
            lock (_gate)
            {
                return _indoor.BuildBuildingSnapshot(buildingIdx, _simHours, _outbreak, camX, camZ, true, "interior");
            }
        }

        public WorldSimFrame Step(WorldSimStepRequest req)
        {
            lock (_gate)
            {
                if (req.Reset)
                {
                    _hasGraph = false;
                    _warmed = false;
                    _simHours = req.SetHour ?? 8.5f;
                }
                if (req.SetHour.HasValue && float.IsFinite(req.SetHour.Value))
                {
                    _simHours = ((req.SetHour.Value % 24f) + 24f) % 24f;
                }

                _outbreak = Math.Clamp(req.Outbreak, 0f, 1f);
                var dt = Math.Clamp(req.Dt, 0.005f, 0.25f);
                var speed = Math.Clamp(req.SimSpeed, 0f, 120f);
                var maxCars = Math.Clamp(req.MaxCars, 0, 80);
                var maxPeds = Math.Clamp(req.MaxPeds, 0, 64);

                _trafficSettings.MaxActiveCars = Math.Max(1, maxCars);
                _crowdSettings.MaxCivilians = Math.Max(1, maxPeds);

                var focusX = req.FocusX;
                var focusZ = req.FocusZ;
                EnsureLocalGraphsForFocus(focusX, focusZ, req.Reset);
                var focusMoved = MathF.Abs(focusX - _lastFocusX) + MathF.Abs(focusZ - _lastFocusZ) > 220f;
                _lastFocusX = focusX;
                _lastFocusZ = focusZ;

                // Advance clock: 1x = 1 sim minute per real second (~24 min day), scaled by SimSpeed.
                var clockDt = dt * speed;
                _simHours = (_simHours + clockDt / 60f) % 24f;

                var focusCity = UpdatePopulationZones(focusX, focusZ, req.FacingX, req.FacingZ, out var t0, out var t1, out var t2, out var livingNearby);
                ApplyPeopleDrivenBudgets(focusCity, livingNearby, maxCars, maxPeds);

                var focus3 = new Vector3(focusX, _scene.Terrain.Sample(focusX, focusZ), focusZ);
                var focus2 = new Vector2(focusX, focusZ);

                if (!_warmed || focusMoved)
                {
                    WarmStart(focus3, focus2);
                    _warmed = true;
                }

                if (speed > 0f)
                {
                    var subSteps = speed >= 8f ? 4 : (speed >= 3f ? 2 : 1);
                    var subDt = Math.Min(0.12f, (dt * Math.Min(speed, 6f)) / subSteps);
                    for (var s = 0; s < subSteps; s++)
                    {
                        StepOneSubTick(subDt, focus3, focus2);
                    }
                }

                return BuildFrame(req, focusCity, t0, t1, t2);
            }
        }

        private void WarmStart(Vector3 focus3, Vector2 focus2)
        {
            // Seed initial cars and pedestrians immediately so the city feels alive on frame 1.
            for (var i = 0; i < 18; i++)
            {
                StepOneSubTick(0.28f, focus3, focus2);
            }
        }

        private void StepOneSubTick(float dt, Vector3 focus3, Vector2 focus2)
        {
            _crowd.Step(dt, focus2, true, _outbreak);
            _indoor.Step(dt, _simHours, _outbreak);

            // Feed live sidewalk pedestrians into Zombera's exact TrafficSimulation people corridor!
            _peopleBuffer.Clear();
            var civs = _crowd.Civilians;
            for (var i = 0; i < civs.Count; i++)
            {
                var c = civs[i];
                var rad = c.HeadingDegrees * Mathf.Deg2Rad;
                var vel = new Vector3(MathF.Sin(rad) * c.SpeedMetersPerSecond, 0f, MathF.Cos(rad) * c.SpeedMetersPerSecond);
                _peopleBuffer.Add(new TrafficPerson(c.Position, vel));
            }
            _traffic.SetPeople(_peopleBuffer);
            _traffic.Step(dt, focus3, false, Vector3.zero, _outbreak);
        }

        private CityPopRuntime UpdatePopulationZones(
            float focusX, float focusZ, float facingX, float facingZ,
            out int t0, out int t1, out int t2, out int livingNearby)
        {
            t0 = 0; t1 = 0; t2 = 0; livingNearby = 0;
            CityPopRuntime nearest = null;
            var bestDist2 = float.MaxValue;

            for (var i = 0; i < _scene.Cities.Count; i++)
            {
                var c = _scene.Cities[i];
                var dx = c.Settlement.CenterX - focusX;
                var dz = c.Settlement.CenterZ - focusZ;
                var d2 = dx * dx + dz * dz;
                if (d2 < bestDist2) { bestDist2 = d2; nearest = c; }
            }

            if (nearest != null)
            {
                nearest.Zones.Update(_simHours * 3600.0, focusX, focusZ, facingX, facingZ);
                t2 = nearest.Zones.T2CivilianCount + nearest.Zones.T2ZombieCount;
                t1 = nearest.Zones.T1Count;
                livingNearby = Math.Max(t2 + t1, CountLivingNear(nearest.Store, focusX, focusZ, 180f));
            }
            t0 = Math.Max(0, _scene.TotalResidents - t1 - t2);
            return nearest;
        }

        private static int CountLivingNear(PopulationStore store, float fx, float fz, float radius)
        {
            var r2 = radius * radius;
            var count = 0;
            for (var i = 0; i < store.PersonCount; i++)
            {
                var dx = store.X[i] - fx;
                var dz = store.Z[i] - fz;
                if (dx * dx + dz * dz <= r2 && PopulationStates.IsExposed(store.State[i]))
                    count++;
            }
            return count;
        }

        private void ApplyPeopleDrivenBudgets(CityPopRuntime city, int livingNearby, int maxCars, int maxPeds)
        {
            if (maxCars <= 0)
            {
                _traffic.DesiredCount = 0;
            }
            else if (city != null)
            {
                var target = TrafficTargetPolicy.ResolveTrafficTarget(livingNearby, _simHours, _outbreak, maxCars, city.ResidentCount);
                _traffic.DesiredCount = Math.Clamp(target, _outbreak >= 0.99f ? 0 : Math.Min(4, maxCars), maxCars);
            }
            else
            {
                _traffic.DesiredCount = null;
            }

            if (maxPeds <= 0)
            {
                _crowd.DesiredCount = 0;
            }
            else
            {
                var tod = DensityField.TimeOfDayFactor(_simHours);
                var pedTarget = (int)MathF.Round(maxPeds * Math.Clamp(tod * 1.15f, 0.2f, 1f) * (1f - _outbreak));
                _crowd.DesiredCount = Math.Clamp(pedTarget, _outbreak >= 0.99f ? 0 : Math.Min(6, maxPeds), maxPeds);
            }
        }

        private WorldSimFrame BuildFrame(WorldSimStepRequest req, CityPopRuntime focusCity, int t0, int t1, int t2)
        {
            var carRealDist = Math.Clamp(req.CarRealDist, 25f, 400f);
            var pedRealDist = Math.Clamp(req.PedRealDist, 18f, 220f);
            var peekDist = Math.Clamp(req.PeekDist, 20f, 160f);

            var cars = BuildCarsList(req.CamX, req.CamY, req.CamZ, carRealDist, out var carsReal, out var carsProxy);
            var peds = BuildPedsList(req.CamX, req.CamY, req.CamZ, pedRealDist, out var pedsReal, out var pedsProxy);

            var nearbyBuildings = new List<WorldSimBuildingSummaryDto>(28);
            var peekBuildings = new List<WorldSimBuildingSummaryDto>(6);
            _indoor.QueryBuildingsAround(
                req.FocusX, req.FocusZ, req.CamX, req.CamZ,
                queryRadius: 260f, peekDist: peekDist, autoPeek: req.AutoPeek,
                pinnedBuildingIdx: req.PinnedBuildingIdx,
                simHours: _simHours, outbreak: _outbreak,
                nearbyOut: nearbyBuildings, peekOut: peekBuildings);

            var totalMin = ((int)MathF.Floor(_simHours * 60f) % 1440 + 1440) % 1440;
            var clockText = $"{totalMin / 60:D2}:{totalMin % 60:D2}";
            var dayPhase = _simHours < 5.5f || _simHours >= 21f ? "Night"
                : (_simHours < 8f ? "Dawn" : (_simHours < 18f ? "Day" : "Dusk"));

            return new WorldSimFrame
            {
                Ok = true,
                SeedId = _seedId,
                SimHours = MathF.Round(_simHours, 3),
                ClockText = clockText,
                DayPhase = dayPhase,
                Outbreak = MathF.Round(_outbreak, 3),
                FocusX = MathF.Round(req.FocusX, 1),
                FocusZ = MathF.Round(req.FocusZ, 1),
                SettlementName = focusCity != null ? focusCity.Settlement.Name : "Wilderness",
                Stats = new WorldSimStatsDto
                {
                    LaneCount = _trafficGraph.LaneCount,
                    SidewalkCount = _sidewalkGraph.PathCount,
                    TotalBuildings = _scene.Buildings.Count,
                    TotalHouseholds = _scene.TotalHouseholds,
                    TotalResidents = _scene.TotalResidents,
                    CarsActive = cars.Count,
                    CarsTarget = _traffic.TargetCount,
                    CarsReal = carsReal,
                    CarsProxy = carsProxy,
                    PedsActive = peds.Count,
                    PedsTarget = _crowd.TargetCount,
                    PedsReal = pedsReal,
                    PedsProxy = pedsProxy,
                    PopT0Data = t0,
                    PopT1Proxy = t1,
                    PopT2Real = t2,
                    BuildingsInteriorLive = peekBuildings.Count,
                    BuildingsDataSim = Math.Max(0, _scene.Buildings.Count - peekBuildings.Count),
                    ActivityCounts = _indoor.SampleGlobalActivityCounts(_simHours, _outbreak)
                },
                Cars = cars,
                Pedestrians = peds,
                NearbyBuildings = nearbyBuildings,
                PeekBuildings = peekBuildings
            };
        }

        private List<WorldSimCarDto> BuildCarsList(
            float camX, float camY, float camZ, float realDist, out int realCount, out int proxyCount)
        {
            realCount = 0;
            proxyCount = 0;
            var src = _traffic.Cars;
            var list = new List<WorldSimCarDto>(src.Count);
            for (var i = 0; i < src.Count; i++)
            {
                var car = src[i];
                _traffic.GetPresentationPose(car, out var pos, out var tan);
                var groundY = _scene.TrafficLaneHeight(_trafficSourceRoads, _trafficGraph, car.Kinematics.LaneId, pos);
                var yaw = MathF.Atan2(tan.x, tan.z);
                var dx = pos.x - camX;
                var dy = groundY - camY;
                var dz = pos.z - camZ;
                var dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                var isReal = dist <= realDist;
                if (isReal) realCount++; else proxyCount++;

                var kindIdx = Math.Abs(car.PrefabIndex) % VehicleKinds.Length;
                list.Add(new WorldSimCarDto
                {
                    Id = car.Id,
                    X = MathF.Round(pos.x, 2),
                    Y = MathF.Round(groundY, 2),
                    Z = MathF.Round(pos.z, 2),
                    Yaw = MathF.Round(yaw, 4),
                    Speed = MathF.Round(car.Kinematics.Speed, 2),
                    Kind = VehicleKinds[kindIdx],
                    State = car.State.ToString(),
                    Lod = isReal ? "real" : "proxy",
                    Dist = MathF.Round(dist, 1)
                });
            }
            return list;
        }

        private List<WorldSimPedDto> BuildPedsList(
            float camX, float camY, float camZ, float realDist, out int realCount, out int proxyCount)
        {
            realCount = 0;
            proxyCount = 0;
            var src = _crowd.Civilians;
            var list = new List<WorldSimPedDto>(src.Count);
            for (var i = 0; i < src.Count; i++)
            {
                var c = src[i];
                var groundY = _scene.Terrain.Sample(c.Position.x, c.Position.z);
                var dx = c.Position.x - camX;
                var dy = groundY - camY;
                var dz = c.Position.z - camZ;
                var dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                var isReal = dist <= realDist;
                if (isReal) realCount++; else proxyCount++;

                var pid = c.PersonId >= 0 ? c.PersonId : (c.Id * 997);
                list.Add(new WorldSimPedDto
                {
                    Id = c.Id,
                    X = MathF.Round(c.Position.x, 2),
                    Y = MathF.Round(groundY, 2),
                    Z = MathF.Round(c.Position.z, 2),
                    Yaw = MathF.Round(c.HeadingDegrees * Mathf.Deg2Rad, 4),
                    Speed = MathF.Round(c.SpeedMetersPerSecond, 2),
                    Gait = c.Gait.ToString(),
                    Paused = c.IsPaused,
                    Fleeing = c.IsFleeing,
                    BodyIdx = Math.Abs(c.PrefabIndex) % 12,
                    Name = IndoorActivitySim.NameForPerson(pid),
                    Sex = IndoorActivitySim.SexForPerson(pid),
                    Lod = isReal ? "real" : "proxy",
                    Dist = MathF.Round(dist, 1)
                });
            }
            return list;
        }
    }
}
