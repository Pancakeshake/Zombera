// RoadDrivabilityProbe.cs — Sub-second headless traffic stress-test probe running Zombera's exact
// TrafficLaneGraphBuilder + TrafficSimulation for 100-150 sim-seconds to measure lane coverage,
// stuck/jam hotspots, honks, and U-turns across a city's roads.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.World.Traffic;

namespace ZomberaOrchHub.WorldSim
{
    public sealed class TrafficJamHotspotDto
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public int StuckEvents { get; set; }
        public string Detail { get; set; } = "";
    }

    public sealed class RoadDrivabilityReport
    {
        public bool Ok { get; set; } = true;
        public string SeedId { get; set; } = "";
        public float FocusX { get; set; }
        public float FocusZ { get; set; }
        public float RadiusM { get; set; }
        public int TicksRun { get; set; }
        public float SimSeconds { get; set; }
        public double ElapsedMs { get; set; }
        public int LaneCount { get; set; }
        public int TargetCars { get; set; }
        public int PeakActiveCars { get; set; }
        public int UniqueLanesVisited { get; set; }
        public float LaneCoveragePct { get; set; }
        public float MeanSpeedMps { get; set; }
        public int StuckCarsOver5s { get; set; }
        public int HonkTotal { get; set; }
        public int UTurnTotal { get; set; }
        public int DrivabilityScore { get; set; }
        public List<TrafficJamHotspotDto> Hotspots { get; set; } = new();
    }

    public static class RoadDrivabilityProbe
    {
        public static RoadDrivabilityReport Run(
            string seedId, LoadedWorldSimScene scene, float focusX, float focusZ,
            float radiusMeters = 680f, int ticks = 2400, int maxCars = 56)
        {
            var sw = Stopwatch.StartNew();
            var radius = Math.Clamp(radiusMeters <= 10f ? 680f : radiusMeters, 200f, 1500f);
            var totalTicks = Math.Clamp(ticks <= 0 ? 2400 : ticks, 200, 4000);
            var carCap = Math.Clamp(maxCars <= 0 ? 56 : maxCars, 8, 80);
            const float dt = 0.05f;

            var localRoads = scene.QueryPolylinesNear(focusX, focusZ, radius);
            var graph = TrafficLaneGraphBuilder.Build(localRoads, new TrafficLaneGraphSettings
            {
                SplitAtJunctions = true,
                SurfaceHeightMeters = 0f
            });

            var settings = new TrafficSimulationSettings
            {
                MaxActiveCars = carCap,
                SpawnIntervalSeconds = 0.12f,
                SpawnRingInnerMeters = 25f,
                SpawnRingOuterMeters = MathF.Min(radius * 0.72f, 340f),
                DespawnSoftRadiusMeters = MathF.Min(radius * 0.85f, 420f),
                DespawnHardRadiusMeters = radius,
                SpawnAttemptsPerInterval = 36,
                PrefabCount = 26,
                Motion = new TrafficMotionSettings()
            };

            var sim = new TrafficSimulation(graph, localRoads, settings, scene.Seed + 901, carCap)
            {
                DesiredCount = carCap
            };

            var focus3 = new Vector3(focusX, scene.Terrain.Sample(focusX, focusZ), focusZ);
            var visitedLanes = new HashSet<int>(Math.Max(16, graph.LaneCount / 2));
            var dwellByCar = new Dictionary<int, float>(carCap * 2);
            var countedStuck = new HashSet<int>();
            var hotspotCells = new Dictionary<long, (float SumX, float SumZ, int Count)>();

            var peakActive = 0;
            double speedSum = 0;
            long speedSamples = 0;

            for (var t = 0; t < totalTicks; t++)
            {
                sim.Step(dt, focus3, false, Vector3.zero, 0f);
                var cars = sim.Cars;
                if (cars.Count > peakActive) peakActive = cars.Count;

                // Sample metrics every 4 ticks (0.2s sim-time) to keep burst ultra-fast (<400ms)
                if ((t & 3) != 0) continue;
                for (var i = 0; i < cars.Count; i++)
                {
                    var c = cars[i];
                    visitedLanes.Add(c.Kinematics.LaneId);
                    var spd = c.Kinematics.Speed;
                    speedSum += spd;
                    speedSamples++;

                    if (spd < 0.25f)
                    {
                        var nextDwell = (dwellByCar.TryGetValue(c.Id, out var prev) ? prev : 0f) + (dt * 4f);
                        dwellByCar[c.Id] = nextDwell;
                        if (nextDwell >= 5.0f && countedStuck.Add(c.Id))
                        {
                            sim.GetPresentationPose(c, out var pos, out _);
                            var ck = CellKey((int)MathF.Floor(pos.x / 24f), (int)MathF.Floor(pos.z / 24f));
                            if (hotspotCells.TryGetValue(ck, out var cur))
                                hotspotCells[ck] = (cur.SumX + pos.x, cur.SumZ + pos.z, cur.Count + 1);
                            else
                                hotspotCells[ck] = (pos.x, pos.z, 1);
                        }
                    }
                    else
                    {
                        dwellByCar[c.Id] = 0f;
                    }
                }
            }

            var hotspots = new List<TrafficJamHotspotDto>(hotspotCells.Count);
            foreach (var kv in hotspotCells.Values)
            {
                var hx = kv.SumX / kv.Count;
                var hz = kv.SumZ / kv.Count;
                var hy = scene.Terrain.Sample(hx, hz);
                hotspots.Add(new TrafficJamHotspotDto
                {
                    X = MathF.Round(hx, 1), Y = MathF.Round(hy, 1), Z = MathF.Round(hz, 1),
                    StuckEvents = kv.Count,
                    Detail = $"{kv.Count} car(s) stalled >5s near ({hx:F0}, {hz:F0})"
                });
            }
            hotspots.Sort((a, b) => b.StuckEvents.CompareTo(a.StuckEvents));
            if (hotspots.Count > 24) hotspots.RemoveRange(24, hotspots.Count - 24);

            var laneCov = graph.LaneCount > 0 ? (visitedLanes.Count * 100f / graph.LaneCount) : 0f;
            var meanSpd = speedSamples > 0 ? (float)(speedSum / speedSamples) : 0f;
            var score = ComputeDrivabilityScore(graph.LaneCount, peakActive, carCap, laneCov, meanSpd, countedStuck.Count, sim.UTurnTotal);
            sw.Stop();

            return new RoadDrivabilityReport
            {
                SeedId = seedId,
                FocusX = MathF.Round(focusX, 1),
                FocusZ = MathF.Round(focusZ, 1),
                RadiusM = MathF.Round(radius, 0),
                TicksRun = totalTicks,
                SimSeconds = MathF.Round(totalTicks * dt, 1),
                ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                LaneCount = graph.LaneCount,
                TargetCars = carCap,
                PeakActiveCars = peakActive,
                UniqueLanesVisited = visitedLanes.Count,
                LaneCoveragePct = MathF.Round(laneCov, 1),
                MeanSpeedMps = MathF.Round(meanSpd, 2),
                StuckCarsOver5s = countedStuck.Count,
                HonkTotal = sim.HonkTotal,
                UTurnTotal = sim.UTurnTotal,
                DrivabilityScore = score,
                Hotspots = hotspots
            };
        }

        private static int ComputeDrivabilityScore(
            int lanes, int peak, int target, float covPct, float meanSpd, int stuck, int uturns)
        {
            if (lanes == 0 || peak == 0) return 0;
            var s = 100f;
            var fillRatio = Math.Clamp(peak / (float)Math.Max(1, target), 0f, 1f);
            s -= (1f - fillRatio) * 25f;
            if (meanSpd < 4.0f) s -= (4.0f - meanSpd) * 7f;
            s -= MathF.Min(30f, stuck * 3.5f);
            s -= MathF.Min(20f, uturns * 2.5f);
            if (covPct < 15f) s -= (15f - covPct) * 0.8f;
            return Math.Clamp((int)MathF.Round(s), 0, 100);
        }

        private static long CellKey(int gx, int gz) => ((long)gx << 32) | (uint)gz;
    }
}
