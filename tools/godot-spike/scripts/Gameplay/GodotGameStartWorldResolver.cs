// GodotGameStartWorldResolver.cs — Deterministic spatial district, owned-home, safe grounded
// spawn, and road/curb vehicle placement resolver for LoadedWorldSimScene (zero UnityEngine).

using System;
using System.Collections.Generic;
using Zombera.World.Population;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public static class GodotGameStartWorldResolver
    {
        private static readonly string[] FallbackTownNames = { "Westbridge", "Riverview", "Oakridge", "Ironworks" };

        public static ResolvedGameStart Resolve(
            GameStartContractSpec spec, LoadedWorldSimScene scene, GameStartDistrictIndex cached = null)
        {
            var index = cached != null && ReferenceEquals(cached.Scene, scene) ? cached : new GameStartDistrictIndex(scene);
            var locIdx = Math.Clamp(spec.LivingLocationIndex, 0, 3);
            var comboKey = $"{spec.ScenarioId}_w{spec.WealthTierIndex}_loc{locIdx}";
            var result = new ResolvedGameStart
            {
                ComboKey = comboKey,
                ScenarioId = spec.ScenarioId,
                ScenarioTitle = spec.ScenarioTitle,
                WealthTierIndex = spec.WealthTierIndex,
                WealthTierLabel = spec.WealthTierLabel,
                LivingLocationIndex = locIdx,
                LivingLocationLabel = spec.LivingLocationLabel,
                DistrictZone = spec.DistrictZone,
                OwnsHome = spec.OwnsHome,
                SeaLevelY = index.SeaLevelY,
                SquadCount = spec.SquadCount,
                HasDogCompanion = spec.HasDogCompanion,
                StartingCash = spec.StartingCash,
                VehicleCount = spec.VehicleCount,
                VehicleClass = spec.VehicleClass,
                VehicleFuelPct = spec.VehicleFuelPct,
                StartingSupplies = GodotGameStartContract.BuildStartingSupplies(spec)
            };

            var bldgs = scene?.Buildings;
            if (bldgs == null || bldgs.Count == 0)
            {
                PopulateSyntheticFallback(result, index, locIdx);
                return result;
            }

            if (!spec.OwnsHome) ResolveDestituteStart(result, index, locIdx);
            else ResolveOwnedHomeStart(result, spec, index, locIdx);
            return result;
        }

        private static void ResolveDestituteStart(ResolvedGameStart res, GameStartDistrictIndex index, int locIdx)
        {
            var anchorIdx = index.AnchorBuildingIdx[locIdx];
            var anchor = index.Scene.Buildings[Math.Max(0, anchorIdx)];
            ResolveTownLabels(anchor, locIdx, out var town, out var cityId);
            res.TownName = town;
            res.CityId = cityId;
            res.OwnedBuildingIndex = -1;
            res.NearbyBuildingDensity80m = anchorIdx >= 0 ? index.Density80m[anchorIdx] : 0;

            if (TryFindSafePointNear(index, anchor.X, anchor.Z, 4f, 26f, 2.2f, out var sx, out var sy, out var sz, out var slope, out var clear))
            {
                res.SpawnX = sx; res.SpawnY = sy; res.SpawnZ = sz;
                res.SpawnSlopeDeg = slope; res.SpawnMinBuildingClearanceM = clear;
            }
        }

        private static void ResolveOwnedHomeStart(
            ResolvedGameStart res, GameStartContractSpec spec, GameStartDistrictIndex index, int locIdx)
        {
            var bldgs = index.Scene.Buildings;
            var ax = index.AnchorX[locIdx];
            var az = index.AnchorZ[locIdx];

            var nearIds = new List<int>(64);
            index.CollectBuildingsWithinRadius(ax, az, 95f, nearIds);
            var candidates = new List<(int Idx, float Score)>(nearIds.Count);
            for (var k = 0; k < nearIds.Count; k++)
            {
                var i = nearIds[k];
                var b = bldgs[i];
                var d = MathF.Sqrt((b.X - ax) * (b.X - ax) + (b.Z - az) * (b.Z - az));
                if (b.Width < 2f || b.Depth < 2f) continue;
                var floors = EstimateFloors(b.Height);
                var floorBonus = spec.ExpectedMinFloors >= 2
                    ? (floors >= 2 ? 60f : b.Height * 4f)
                    : (floors == 1 ? 35f : 12f);
                var sizeScore = spec.WealthTierIndex >= 3 ? b.Width * b.Depth * 0.22f : -MathF.Abs(b.Width * b.Depth - 90f) * 0.08f;
                var prefRes = locIdx == 0 || locIdx == 2 ? (b.Kind == HouseKind.Residential ? 30f : -20f) : 0f;
                candidates.Add((i, floorBonus + sizeScore + prefRes - d * 0.45f));
            }
            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));

            for (var c = 0; c < candidates.Count; c++)
            {
                var b = bldgs[candidates[c].Idx];
                if (!TryResolveHomeSpawnAndVehicles(index, b, spec, out var sx, out var sy, out var sz, out var slope, out var sClear, out var sDist, out var vehicles))
                    continue;

                PopulateOwnedHomeFields(res, spec, index, locIdx, candidates[c].Idx, b, sx, sy, sz, slope, sClear, sDist, vehicles);
                return;
            }

            // Fallback to anchor building with relaxed road radius (still strictly verifying clearances).
            var fbIdx = Math.Max(0, index.AnchorBuildingIdx[locIdx]);
            var fb = bldgs[fbIdx];
            TryResolveHomeSpawnAndVehicles(index, fb, spec, out var fsx, out var fsy, out var fsz, out var fslope, out var fclear, out var fdist, out var fvehs);
            PopulateOwnedHomeFields(res, spec, index, locIdx, fbIdx, fb, fsx, fsy, fsz, fslope, fclear, fdist, fvehs);
        }

        private static void PopulateOwnedHomeFields(
            ResolvedGameStart res, GameStartContractSpec spec, GameStartDistrictIndex index, int locIdx,
            int listIdx, WorldSimBuildingMeta b, float sx, float sy, float sz, float slope, float clear, float dist,
            List<ResolvedOwnedVehicle> vehicles)
        {
            ResolveTownLabels(b, locIdx, out var town, out var cityId);
            var floors = EstimateFloors(b.Height);
            res.TownName = town;
            res.CityId = cityId;
            res.OwnedBuildingIndex = b.BuildingIdx;
            res.OwnedBuildingX = b.X;
            res.OwnedBuildingY = index.SampleY(b.X, b.Z, b.Y);
            res.OwnedBuildingZ = b.Z;
            res.OwnedBuildingWidth = b.Width;
            res.OwnedBuildingDepth = b.Depth;
            res.OwnedBuildingHeight = b.Height;
            res.OwnedBuildingUse = string.IsNullOrWhiteSpace(b.Use) ? "house" : b.Use;
            res.OwnedBuildingFloors = floors;
            res.FloorFallbackUsed = spec.ExpectedMinFloors >= 2 && floors < 2;
            res.NearbyBuildingDensity80m = index.Density80m[listIdx];
            res.SpawnX = sx; res.SpawnY = sy; res.SpawnZ = sz;
            res.SpawnSlopeDeg = slope; res.SpawnMinBuildingClearanceM = clear; res.SpawnDistFromHomeM = dist;
            res.OwnedVehicles = vehicles ?? new List<ResolvedOwnedVehicle>();
        }

        private static bool TryResolveHomeSpawnAndVehicles(
            GameStartDistrictIndex index, WorldSimBuildingMeta b, GameStartContractSpec spec,
            out float sx, out float sy, out float sz, out float slope, out float clear, out float dist,
            out List<ResolvedOwnedVehicle> vehicles)
        {
            vehicles = new List<ResolvedOwnedVehicle>(spec.VehicleCount);
            var minR = MathF.Max(b.Width, b.Depth) * 0.5f + 2.4f;
            var maxR = minR + 11.5f;
            if (!TryFindSafePointNear(index, b.X, b.Z, minR, maxR, 2.0f, out sx, out sy, out sz, out slope, out clear))
            {
                dist = 999f;
                return false;
            }
            dist = ComputeSingleBuildingClearance(b, sx, sz);
            if (dist > 16.5f) return false;
            if (spec.VehicleCount <= 0) return true;

            var classes = spec.VehicleCount == 2 ? new[] { "Estate4x4", "Sedan" } : new[] { spec.VehicleClass };
            var roadPts = CollectRoadCandidates(index.Scene, b.X, b.Z, MathF.Max(28f, minR + 18f));
            for (var v = 0; v < spec.VehicleCount; v++)
            {
                if (!TryPlaceOwnedVehicle(index, b, roadPts, sx, sz, vehicles, v, classes[v], spec.VehicleFuelPct, out var placed))
                    return false;
                vehicles.Add(placed);
            }
            return true;
        }

        private static List<(float X, float Z, float Yaw)> CollectRoadCandidates(LoadedWorldSimScene scene, float hx, float hz, float radius)
        {
            var list = new List<(float, float, float)>(48);
            var polys = scene?.QueryPolylinesNear(hx, hz, radius);
            if (polys == null) return list;
            var r2 = radius * radius;
            for (var i = 0; i < polys.Count; i++)
            {
                var pts = polys[i].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                for (var p = 0; p < pts.Count - 1; p++)
                {
                    var a = pts[p]; var c = pts[p + 1];
                    var mx = (a.x + c.x) * 0.5f; var mz = (a.y + c.y) * 0.5f;
                    var dx = mx - hx; var dz = mz - hz;
                    if (dx * dx + dz * dz > r2) continue;
                    var yaw = MathF.Atan2(c.x - a.x, c.y - a.y);
                    list.Add((mx, mz, yaw));
                    list.Add((a.x, a.y, yaw));
                }
            }
            return list;
        }

        private static bool TryPlaceOwnedVehicle(
            GameStartDistrictIndex index, WorldSimBuildingMeta home, List<(float X, float Z, float Yaw)> roadPts,
            float spawnX, float spawnZ, List<ResolvedOwnedVehicle> existing, int idx, string vClass, int fuelPct,
            out ResolvedOwnedVehicle vehicle)
        {
            vehicle = null;
            var bestScore = float.MaxValue;
            // Test road/curb points first, then radial driveway ring candidates around home.
            for (var i = 0; i < roadPts.Count; i++)
            {
                var rp = roadPts[i];
                TryAcceptVehicleSpot(index, home, rp.X, rp.Z, rp.Yaw, spawnX, spawnZ, existing, idx, vClass, fuelPct, ref bestScore, ref vehicle, 0f);
            }
            var startR = MathF.Max(home.Width, home.Depth) * 0.5f + 3.2f;
            for (var r = startR; r <= 24.5f; r += 3.0f)
                for (var a = 0; a < 20; a++)
                {
                    var ang = a * (MathF.Tau / 20f);
                    var vx = home.X + MathF.Cos(ang) * r;
                    var vz = home.Z + MathF.Sin(ang) * r;
                    TryAcceptVehicleSpot(index, home, vx, vz, ang + MathF.PI * 0.5f, spawnX, spawnZ, existing, idx, vClass, fuelPct, ref bestScore, ref vehicle, 4.0f);
                }
            return vehicle != null;
        }

        private static void TryAcceptVehicleSpot(
            GameStartDistrictIndex index, WorldSimBuildingMeta home, float vx, float vz, float yaw,
            float spawnX, float spawnZ, List<ResolvedOwnedVehicle> existing, int idx, string vClass, int fuelPct,
            ref float bestScore, ref ResolvedOwnedVehicle best, float penalty)
        {
            var distEdge = ComputeSingleBuildingClearance(home, vx, vz);
            if (distEdge > 25.5f) return;
            var distSpawnSq = (vx - spawnX) * (vx - spawnX) + (vz - spawnZ) * (vz - spawnZ);
            if (distSpawnSq < 2.2f * 2.2f) return;
            for (var i = 0; i < existing.Count; i++)
            {
                var dx = vx - existing[i].X; var dz = vz - existing[i].Z;
                if (dx * dx + dz * dz < 5.6f * 5.6f) return;
            }
            var y = index.SampleY(vx, vz, home.Y);
            if (y <= index.SeaLevelY + 0.4f || index.SampleSlopeDeg(vx, vz) > 26f) return;
            var clear = index.ComputeMinBuildingClearanceFast(vx, vz);
            if (clear < 2.1f) return;

            var score = distEdge + penalty;
            if (score >= bestScore) return;
            bestScore = score;
            best = new ResolvedOwnedVehicle
            {
                VehicleIndex = idx, VehicleClass = vClass, FuelPct = fuelPct,
                X = vx, Y = y, Z = vz, YawRad = yaw,
                DistFromHomeM = distEdge, MinBuildingClearanceM = clear
            };
        }

        private static bool TryFindSafePointNear(
            GameStartDistrictIndex index, float cx, float cz, float minR, float maxR, float minClear,
            out float sx, out float sy, out float sz, out float slope, out float clear)
        {
            sx = cx; sy = index.SampleY(cx, cz); sz = cz; slope = 90f; clear = 0f;
            var bldgs = index.Scene?.Buildings;
            for (var r = minR; r <= maxR; r += 1.6f)
            {
                for (var a = 0; a < 24; a++)
                {
                    var ang = a * (MathF.Tau / 24f);
                    var x = cx + MathF.Cos(ang) * r;
                    var z = cz + MathF.Sin(ang) * r;
                    var y = index.SampleY(x, z);
                    if (y <= index.SeaLevelY + 0.4f) continue;
                    var sl = index.SampleSlopeDeg(x, z);
                    if (sl > 26f) continue;
                    var cl = index.ComputeMinBuildingClearanceFast(x, z);
                    if (cl < minClear) continue;
                    sx = x; sy = y; sz = z; slope = sl; clear = cl;
                    return true;
                }
            }
            return false;
        }

        public static float ComputeSingleBuildingClearance(WorldSimBuildingMeta b, float x, float z)
        {
            var dx = x - b.X;
            var dz = z - b.Z;
            var cs = MathF.Cos(-b.YawRad);
            var sn = MathF.Sin(-b.YawRad);
            var lx = MathF.Abs(dx * cs - dz * sn) - b.Width * 0.5f;
            var lz = MathF.Abs(dx * sn + dz * cs) - b.Depth * 0.5f;
            return lx > 0f && lz > 0f ? MathF.Sqrt(lx * lx + lz * lz) : MathF.Max(lx, lz);
        }

        public static float ComputeMinBuildingClearance(List<WorldSimBuildingMeta> bldgs, float x, float z)
        {
            if (bldgs == null || bldgs.Count == 0) return 99f;
            var minClear = float.MaxValue;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var b = bldgs[i];
                var dx = x - b.X;
                var dz = z - b.Z;
                var bound = MathF.Max(b.Width, b.Depth) + 35f;
                if (dx * dx + dz * dz > bound * bound) continue;
                var clear = ComputeSingleBuildingClearance(b, x, z);
                if (clear < minClear) minClear = clear;
            }
            return minClear;
        }

        private static void PopulateSyntheticFallback(ResolvedGameStart res, GameStartDistrictIndex index, int locIdx)
        {
            var baseX = (locIdx - 1.5f) * 140f;
            var baseZ = (locIdx % 2 == 0 ? -90f : 90f);
            res.TownName = FallbackTownNames[locIdx];
            res.CityId = $"fallback_{locIdx}";
            res.SpawnX = baseX + 8f; res.SpawnY = index.SampleY(baseX + 8f, baseZ); res.SpawnZ = baseZ;
            res.SpawnMinBuildingClearanceM = 4f;
            if (!res.OwnsHome) { res.OwnedBuildingIndex = -1; return; }
            res.OwnedBuildingIndex = 1000 + locIdx;
            res.OwnedBuildingX = baseX; res.OwnedBuildingZ = baseZ; res.OwnedBuildingWidth = 10f; res.OwnedBuildingDepth = 8f; res.OwnedBuildingHeight = 6.5f; res.OwnedBuildingFloors = 2; res.OwnedBuildingUse = "house";
            res.SpawnDistFromHomeM = 8f;
            for (var v = 0; v < res.VehicleCount; v++)
                res.OwnedVehicles.Add(new ResolvedOwnedVehicle
                {
                    VehicleIndex = v, VehicleClass = res.VehicleCount == 2 ? (v == 0 ? "Estate4x4" : "Sedan") : res.VehicleClass,
                    FuelPct = res.VehicleFuelPct, X = baseX - 9f - v * 6.5f, Y = res.SpawnY, Z = baseZ + 6f, DistFromHomeM = 11f + v * 5f, MinBuildingClearanceM = 5f
                });
        }

        private static void ResolveTownLabels(WorldSimBuildingMeta b, int locIdx, out string town, out string cityId)
        {
            town = !string.IsNullOrWhiteSpace(b.SettlementName) ? b.SettlementName : FallbackTownNames[locIdx];
            cityId = !string.IsNullOrWhiteSpace(b.SettlementId) ? b.SettlementId : $"district_{locIdx}";
        }

        private static int EstimateFloors(float heightM) => Math.Clamp((int)MathF.Round(MathF.Max(2.8f, heightM) / 3.2f), 1, 6);
    }
}
