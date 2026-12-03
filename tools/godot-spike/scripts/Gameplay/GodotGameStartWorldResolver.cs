// GodotGameStartWorldResolver.cs — Deterministic spatial district, selected-home, clean town name,
// safe grounded spawn, and front-driveway zero-fence-clipping vehicle placement resolver.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Zombera.World.Population;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public readonly record struct ResolvedDrivewayPad(
        bool Valid, float OriginX, float OriginZ, float DirX, float DirZ, float WidthM, float LengthM, bool IsCurbParallel);

    internal readonly record struct FrontWallInfo(
        bool HasRoad, float WallMidX, float WallMidZ, float Nx, float Nz, float Tx, float Tz,
        float HalfN, float HalfSpan, float WallToRoadEdge, float RoadTx, float RoadTz, float RoadHalfW);

    public static class GodotGameStartWorldResolver
    {
        private readonly record struct FenceSeg2D(float Ax, float Az, float Bx, float Bz);

        private struct VehicleSearchCtx
        {
            public GameStartDistrictIndex Index; public WorldSimBuildingMeta Home;
            public List<ResolvedOwnedVehicle> Existing; public List<int> BldgScratch;
            public string VehicleClass; public ResolvedOwnedVehicle Best;
            public float SpawnX, SpawnZ, MaxHomeDist, BestScore; public int VehicleIdx, FuelPct;
        }

        private const float VehObbHalfW = 1.15f, VehObbHalfL = 2.45f; // 2.3 m x 4.9 m vehicle OBB
        private const float FenceClearanceM = 0.85f, BldgObbClearanceM = 1.35f, FrontYardDrivewayMinM = 5.5f, FenceCellM = 28f;
        private static readonly string[] FallbackTownNames =
            { "Quietvale", "Westbridge", "Oakridge", "Riverview", "Pinehollow", "Millbrook", "Ashford", "Crestview" };

        private static readonly object FenceLock = new();
        private static string _fenceScenePath = "";
        private static readonly List<FenceSeg2D> FenceSegs = new(2048);
        private static readonly Dictionary<long, List<int>> FenceGrid = new(512);

        private static StreetFenceLayout _spawnFences;
        public static void ConfigureSceneJsonPath(string sceneJsonPath, List<WorldSimBuildingMeta> buildings = null)
        {
            if (string.IsNullOrWhiteSpace(sceneJsonPath)) return;
            lock (FenceLock)
            {
                var layout=StreetFenceLayout.For(buildings);
                if (string.Equals(_fenceScenePath,sceneJsonPath,StringComparison.OrdinalIgnoreCase) && (layout==null || ReferenceEquals(layout,_spawnFences))) return;
                _spawnFences=layout;
                _fenceScenePath = sceneJsonPath; FenceSegs.Clear(); FenceGrid.Clear();
                if (layout != null)
                {
                    foreach (var s in layout.Spans) AddFenceSegmentLocked(s.A.X,s.A.Y,s.B.X,s.B.Y);
                    return;
                }
                var fp = Path.Combine(Path.GetDirectoryName(sceneJsonPath) ?? "", "placements", "placements-fences.json");
                if (!File.Exists(fp)) return;
                try { LoadFenceJsonLocked(fp); } catch { /* optional fence placements */ }
            }
        }

        private static void LoadFenceJsonLocked(string fencePath)
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(fencePath));
            if (!doc.RootElement.TryGetProperty("polylines", out var lines) || lines.ValueKind != JsonValueKind.Array) return;
            foreach (var line in lines.EnumerateArray())
                if (line.TryGetProperty("points", out var pts) && pts.ValueKind == JsonValueKind.Array) AddFencePolylineLocked(pts);
        }

        private static void AddFencePolylineLocked(JsonElement pts)
        {
            bool hasPrev = false; float px = 0f, pz = 0f;
            foreach (var pt in pts.EnumerateArray())
            {
                if (pt.GetArrayLength() < 3) continue;
                float x = pt[0].GetSingle(), z = pt[2].GetSingle();
                if (hasPrev && (x - px) * (x - px) + (z - pz) * (z - pz) > 0.01f) AddFenceSegmentLocked(px, pz, x, z);
                px = x; pz = z; hasPrev = true;
            }
        }

        private static void AddFenceSegmentLocked(float ax, float az, float bx, float bz)
        {
            var idx = FenceSegs.Count; FenceSegs.Add(new FenceSeg2D(ax, az, bx, bz));
            int x0 = (int)MathF.Floor(MathF.Min(ax, bx) / FenceCellM), x1 = (int)MathF.Floor(MathF.Max(ax, bx) / FenceCellM);
            int z0 = (int)MathF.Floor(MathF.Min(az, bz) / FenceCellM), z1 = (int)MathF.Floor(MathF.Max(az, bz) / FenceCellM);
            for (var gx = x0; gx <= x1; gx++)
                for (var gz = z0; gz <= z1; gz++)
                {
                    if (!FenceGrid.TryGetValue(((long)gx << 32) | (uint)gz, out var list)) FenceGrid[((long)gx << 32) | (uint)gz] = list = new List<int>(8);
                    list.Add(idx);
                }
        }

        public static ResolvedGameStart Resolve(
            GameStartContractSpec spec, LoadedWorldSimScene scene, GameStartDistrictIndex cached = null, string sceneJsonPath = null)
        {
            if (!string.IsNullOrWhiteSpace(sceneJsonPath)) ConfigureSceneJsonPath(sceneJsonPath,scene?.Buildings);
            var index = cached != null && ReferenceEquals(cached.Scene, scene) ? cached : new GameStartDistrictIndex(scene);
            var locIdx = Math.Clamp(spec.LivingLocationIndex, 0, 3);
            var result = new ResolvedGameStart
            {
                ComboKey = $"{spec.ScenarioId}_w{spec.WealthTierIndex}_loc{locIdx}", ScenarioId = spec.ScenarioId, ScenarioTitle = spec.ScenarioTitle,
                WealthTierIndex = spec.WealthTierIndex, WealthTierLabel = spec.WealthTierLabel, LivingLocationIndex = locIdx, LivingLocationLabel = spec.LivingLocationLabel,
                DistrictZone = spec.DistrictZone, OwnsHome = spec.OwnsHome, SeaLevelY = index.SeaLevelY, SquadCount = spec.SquadCount, HasDogCompanion = spec.HasDogCompanion,
                StartingCash = spec.StartingCash, VehicleCount = spec.VehicleCount, VehicleClass = spec.VehicleClass, VehicleFuelPct = spec.VehicleFuelPct,
                StartingSupplies = GodotGameStartContract.BuildStartingSupplies(spec)
            };
            var bldgs = scene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) { PopulateSyntheticFallback(result, spec, index, locIdx); return result; }
            if (!spec.OwnsHome) ResolveDestituteStart(result, spec, index, locIdx);
            else ResolveOwnedHomeStart(result, spec, index, locIdx);
            return result;
        }

        private static void ResolveDestituteStart(ResolvedGameStart res, GameStartContractSpec spec, GameStartDistrictIndex index, int locIdx)
        {
            var anchorIdx = TryFindSelectedBuilding(index.Scene.Buildings, spec.SelectedBuildingIndex, out var selIdx)
                ? selIdx : Math.Max(0, index.AnchorBuildingIdx[locIdx]);
            var anchor = index.Scene.Buildings[anchorIdx];
            ResolveTownLabels(anchor, spec, locIdx, index.Scene?.Seed ?? 1, out var town, out var cityId);
            res.TownName = town; res.CityId = cityId; res.OwnedBuildingIndex = -1;
            res.NearbyBuildingDensity80m = index.Density80m[anchorIdx];
            if (!TryFindSafePointNear(index, anchor.X, anchor.Z, 4f, 26f, 2.2f, out var sx, out var sy, out var sz, out var slope, out var clear)) return;
            res.SpawnX = sx; res.SpawnY = sy; res.SpawnZ = sz; res.SpawnSlopeDeg = slope; res.SpawnMinBuildingClearanceM = clear;
        }

        private static void ResolveOwnedHomeStart(ResolvedGameStart res, GameStartContractSpec spec, GameStartDistrictIndex index, int locIdx)
        {
            var bldgs = index.Scene.Buildings;
            if (TryFindSelectedBuilding(bldgs, spec.SelectedBuildingIndex, out var selIdx))
            { ResolveAndPopulateHome(res, spec, index, locIdx, selIdx, bldgs[selIdx], true); return; }
            var candidates = CollectScoredHomeCandidates(index, spec, locIdx);
            for (var c = 0; c < candidates.Count; c++)
                if (ResolveAndPopulateHome(res, spec, index, locIdx, candidates[c].Idx, bldgs[candidates[c].Idx], false)) return;
            var fbIdx = Math.Max(0, index.AnchorBuildingIdx[locIdx]);
            ResolveAndPopulateHome(res, spec, index, locIdx, fbIdx, bldgs[fbIdx], true);
        }

        private static bool ResolveAndPopulateHome(
            ResolvedGameStart res, GameStartContractSpec spec, GameStartDistrictIndex index, int locIdx, int listIdx, WorldSimBuildingMeta b, bool forceAccept)
        {
            if (!TryResolveHomeSpawnAndVehicles(index, b, spec, forceAccept, out var sx, out var sy, out var sz, out var slope, out var clear, out var dist, out var vehicles) && !forceAccept)
                return false;
            ResolveTownLabels(b, spec, locIdx, index.Scene?.Seed ?? 1, out var town, out var cityId);
            var floors = EstimateFloors(b.Height);
            res.TownName = town; res.CityId = cityId; res.OwnedBuildingIndex = b.BuildingIdx;
            res.OwnedBuildingX = b.X; res.OwnedBuildingY = index.SampleY(b.X, b.Z, b.Y); res.OwnedBuildingZ = b.Z;
            res.OwnedBuildingWidth = b.Width; res.OwnedBuildingDepth = b.Depth; res.OwnedBuildingHeight = b.Height;
            res.OwnedBuildingUse = string.IsNullOrWhiteSpace(b.Use) ? "house" : b.Use;
            res.OwnedBuildingFloors = floors; res.FloorFallbackUsed = spec.ExpectedMinFloors >= 2 && floors < 2;
            res.NearbyBuildingDensity80m = index.Density80m[listIdx];
            res.SpawnX = sx; res.SpawnY = sy; res.SpawnZ = sz; res.SpawnSlopeDeg = slope;
            res.SpawnMinBuildingClearanceM = clear; res.SpawnDistFromHomeM = dist;
            res.OwnedVehicles = vehicles ?? new List<ResolvedOwnedVehicle>();
            return true;
        }

        private static List<(int Idx, float Score)> CollectScoredHomeCandidates(GameStartDistrictIndex index, GameStartContractSpec spec, int locIdx)
        {
            var bldgs = index.Scene.Buildings;
            float ax = index.AnchorX[locIdx], az = index.AnchorZ[locIdx];
            var nearIds = new List<int>(64); index.CollectBuildingsWithinRadius(ax, az, 95f, nearIds);
            var candidates = new List<(int Idx, float Score)>(nearIds.Count);
            for (var k = 0; k < nearIds.Count; k++)
            {
                var i = nearIds[k]; var b = bldgs[i];
                if (b.Width < 2f || b.Depth < 2f) continue;
                var d = MathF.Sqrt((b.X - ax) * (b.X - ax) + (b.Z - az) * (b.Z - az));
                var floors = EstimateFloors(b.Height);
                var floorBonus = spec.ExpectedMinFloors >= 2 ? (floors >= 2 ? 60f : b.Height * 4f) : (floors == 1 ? 35f : 12f);
                var sizeScore = spec.WealthTierIndex >= 3 ? b.Width * b.Depth * 0.22f : -MathF.Abs(b.Width * b.Depth - 90f) * 0.08f;
                var prefRes = locIdx == 0 || locIdx == 2 ? (b.Kind == HouseKind.Residential ? 30f : -20f) : 0f;
                candidates.Add((i, floorBonus + sizeScore + prefRes - d * 0.45f));
            }
            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
            return candidates;
        }

        internal static bool TryFindSelectedBuilding(List<WorldSimBuildingMeta> bldgs, int selectedIdx, out int listIdx)
        {
            listIdx = -1;
            if (selectedIdx < 0 || bldgs == null || bldgs.Count == 0) return false;
            for (var i = 0; i < bldgs.Count; i++) if (bldgs[i].BuildingIdx == selectedIdx) { listIdx = i; return true; }
            if (selectedIdx < bldgs.Count) { listIdx = selectedIdx; return true; }
            return false;
        }

        private static bool TryResolveHomeSpawnAndVehicles(
            GameStartDistrictIndex index, WorldSimBuildingMeta b, GameStartContractSpec spec, bool relaxed,
            out float sx, out float sy, out float sz, out float slope, out float clear, out float dist, out List<ResolvedOwnedVehicle> vehicles)
        {
            vehicles = new List<ResolvedOwnedVehicle>(spec.VehicleCount);
            var minR = MathF.Max(b.Width, b.Depth) * 0.5f + 2.4f;
            if (!TryFindSafePointNear(index, b.X, b.Z, minR, minR + (relaxed ? 16.5f : 11.5f), 2.0f, out sx, out sy, out sz, out slope, out clear))
            { dist = 999f; return false; }
            dist = ComputeSingleBuildingClearance(b, sx, sz);
            if (!relaxed && dist > 16.5f) return false;
            if (spec.VehicleCount <= 0) return true;

            var fw = ResolveFrontWallAndRoad(index.Scene, b);
            var classes = spec.VehicleCount == 2 ? new[] { "Estate4x4", "Sedan" } : new[] { spec.VehicleClass };
            var roadPolys = index.Scene?.QueryPolylinesNear(b.X, b.Z, MathF.Max(30f, minR + 20f));
            var bldgScratch = new List<int>(32);
            for (var v = 0; v < spec.VehicleCount; v++)
            {
                var ctx = new VehicleSearchCtx
                {
                    Index = index, Home = b, Existing = vehicles, BldgScratch = bldgScratch, VehicleClass = classes[v],
                    SpawnX = sx, SpawnZ = sz, MaxHomeDist = relaxed ? 27.2f : 25.5f, BestScore = float.MaxValue, VehicleIdx = v, FuelPct = spec.VehicleFuelPct
                };
                if (!TryPlaceOwnedVehicle(ref ctx, in fw, roadPolys)) return false;
                vehicles.Add(ctx.Best);
            }
            return true;
        }

        internal static FrontWallInfo ResolveFrontWallAndRoad(LoadedWorldSimScene scene, WorldSimBuildingMeta home)
        {
            float bestD2 = float.MaxValue, rx = home.X, rz = home.Z, rtx = 1f, rtz = 0f, roadHalfW = 3.5f;
            var polys = scene?.QueryPolylinesNear(home.X, home.Z, 48f);
            if (polys != null) FindNearestRoadPoint(polys, home.X, home.Z, ref bestD2, ref rx, ref rz, ref rtx, ref rtz, ref roadHalfW);

            float cs = MathF.Cos(home.YawRad), sn = MathF.Sin(home.YawRad);
            float hw = MathF.Max(2f, home.Width * 0.5f), hd = MathF.Max(2f, home.Depth * 0.5f);
            var hasRoad = bestD2 < float.MaxValue;
            float toX = hasRoad ? rx - home.X : sn, toZ = hasRoad ? rz - home.Z : cs, toLen = MathF.Sqrt(toX * toX + toZ * toZ);
            if (toLen > 1e-4f) { toX /= toLen; toZ /= toLen; }

            float nx = sn, nz = cs, tx = cs, tz = -sn, halfN = hd, halfSpan = hw, bestDot = sn * toX + cs * toZ;
            PickWall(-sn, -cs, -cs, sn, hd, hw, toX, toZ, ref bestDot, ref nx, ref nz, ref tx, ref tz, ref halfN, ref halfSpan);
            PickWall(cs, -sn, -sn, -cs, hw, hd, toX, toZ, ref bestDot, ref nx, ref nz, ref tx, ref tz, ref halfN, ref halfSpan);
            PickWall(-cs, sn, sn, cs, hw, hd, toX, toZ, ref bestDot, ref nx, ref nz, ref tx, ref tz, ref halfN, ref halfSpan);

            float wmx = home.X + nx * halfN, wmz = home.Z + nz * halfN;
            var proj = hasRoad ? MathF.Max(0f, (rx - wmx) * nx + (rz - wmz) * nz) : 0f;
            return new FrontWallInfo(hasRoad, wmx, wmz, nx, nz, tx, tz, halfN, halfSpan, hasRoad ? MathF.Max(0f, proj - roadHalfW) : 0f, rtx, rtz, roadHalfW);
        }

        private static void PickWall(
            float cNx, float cNz, float cTx, float cTz, float cHN, float cHS, float toX, float toZ,
            ref float bestDot, ref float nx, ref float nz, ref float tx, ref float tz, ref float halfN, ref float halfSpan)
        {
            var dot = cNx * toX + cNz * toZ;
            if (dot <= bestDot) return;
            bestDot = dot; nx = cNx; nz = cNz; tx = cTx; tz = cTz; halfN = cHN; halfSpan = cHS;
        }

        private static void FindNearestRoadPoint(
            List<RoadPolyline> polys, float hx, float hz,
            ref float bestD2, ref float rx, ref float rz, ref float rtx, ref float rtz, ref float roadHalfW)
        {
            for (var i = 0; i < polys.Count; i++)
            {
                var pts = polys[i]?.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var hw = MathF.Max(2.8f, (polys[i].widthMeters > 0.5f ? polys[i].widthMeters : 7.0f) * 0.5f);
                for (var p = 0; p < pts.Count - 1; p++)
                {
                    float ax = pts[p].x, az = pts[p].y, abx = pts[p + 1].x - ax, abz = pts[p + 1].y - az, l2 = abx * abx + abz * abz;
                    if (l2 < 1e-4f) continue;
                    var t = Math.Clamp(((hx - ax) * abx + (hz - az) * abz) / l2, 0f, 1f);
                    float cx = ax + abx * t, cz = az + abz * t, d2 = (cx - hx) * (cx - hx) + (cz - hz) * (cz - hz);
                    if (d2 >= bestD2) continue;
                    var invL = 1f / MathF.Sqrt(l2);
                    bestD2 = d2; rx = cx; rz = cz; rtx = abx * invL; rtz = abz * invL; roadHalfW = hw;
                }
            }
        }

        private static bool TryPlaceOwnedVehicle(ref VehicleSearchCtx ctx, in FrontWallInfo fw, List<RoadPolyline> roadPolys)
        {
            if (fw.HasRoad && fw.WallToRoadEdge >= FrontYardDrivewayMinM) SearchFrontDrivewayApron(ref ctx, in fw);
            if (fw.HasRoad) SearchFrontStreetCurb(ref ctx, in fw);
            if (ctx.Best == null && roadPolys != null) SearchNearbyRoadCurbs(ref ctx, roadPolys);
            if (ctx.Best == null) SearchOpenYardFallback(ref ctx, in fw);
            return ctx.Best != null;
        }

        private static void SearchFrontDrivewayApron(ref VehicleSearchCtx ctx, in FrontWallInfo fw)
        {
            var driveYaw = MathF.Atan2(fw.Nx, fw.Nz);
            var side = (ctx.VehicleIdx & 1) == 0 ? 1f : -1f;
            ReadOnlySpan<float> latRatios = stackalloc float[] { 0.48f * side, -0.48f * side, 0f, 0.78f * side, -0.78f * side, 1.02f * side, -1.02f * side };
            var maxS = fw.WallToRoadEdge >= 6.4f ? fw.WallToRoadEdge - 0.50f : fw.WallToRoadEdge + 0.30f;
            var idealS = Math.Clamp(fw.WallToRoadEdge * 0.54f, 3.92f, MathF.Max(3.92f, fw.WallToRoadEdge - 2.15f));
            ReadOnlySpan<float> depths = stackalloc float[] { idealS, 3.92f, 4.55f, 5.25f, 6.10f, 7.10f, 8.30f };
            for (var li = 0; li < latRatios.Length; li++)
            {
                float lat = latRatios[li] * fw.HalfSpan, latPen = li <= 1 ? 0f : (li == 2 ? 0.35f : 0.75f + li * 0.15f);
                for (var di = 0; di < depths.Length; di++)
                    if (depths[di] >= 3.85f && depths[di] <= maxS)
                        TryAcceptVehicleSpot(ref ctx, fw.WallMidX + fw.Tx * lat + fw.Nx * depths[di], fw.WallMidZ + fw.Tz * lat + fw.Nz * depths[di], driveYaw, latPen + MathF.Abs(depths[di] - idealS) * 0.18f);
            }
        }

        private static void SearchFrontStreetCurb(ref VehicleSearchCtx ctx, in FrontWallInfo fw)
        {
            var curbYaw = MathF.Atan2(fw.RoadTx, fw.RoadTz);
            var basePen = fw.WallToRoadEdge < FrontYardDrivewayMinM ? 0.6f : 5.5f;
            ReadOnlySpan<float> offN = stackalloc float[] { fw.WallToRoadEdge + 1.15f, fw.WallToRoadEdge + 0.35f, fw.WallToRoadEdge + 1.95f, MathF.Max(2.65f, fw.WallToRoadEdge - 1.10f) };
            ReadOnlySpan<float> offT = stackalloc float[] { 0f, 3.2f, -3.2f, 6.4f, -6.4f, 9.6f, -9.6f };
            for (var ni = 0; ni < offN.Length; ni++)
                for (var ti = 0; ti < offT.Length; ti++)
                    TryAcceptVehicleSpot(ref ctx, fw.WallMidX + fw.Nx * offN[ni] + fw.RoadTx * offT[ti], fw.WallMidZ + fw.Nz * offN[ni] + fw.RoadTz * offT[ti], curbYaw, basePen + MathF.Abs(offT[ti]) * 0.12f);
        }

        private static void SearchNearbyRoadCurbs(ref VehicleSearchCtx ctx, List<RoadPolyline> polys)
        {
            float hx = ctx.Home.X, hz = ctx.Home.Z, r2 = (ctx.MaxHomeDist + 10f) * (ctx.MaxHomeDist + 10f);
            for (var i = 0; i < polys.Count; i++)
            {
                var pts = polys[i]?.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var curbOff = MathF.Max(1.6f, (polys[i].widthMeters > 0.5f ? polys[i].widthMeters : 7.0f) * 0.5f - 1.15f);
                for (var p = 0; p < pts.Count - 1; p++)
                {
                    float ax = pts[p].x, az = pts[p].y, bx = pts[p + 1].x, bz = pts[p + 1].y, mx = (ax + bx) * 0.5f, mz = (az + bz) * 0.5f;
                    if ((mx - hx) * (mx - hx) + (mz - hz) * (mz - hz) > r2) continue;
                    float dx = bx - ax, dz = bz - az, len = MathF.Sqrt(dx * dx + dz * dz);
                    if (len < 0.25f) continue;
                    float nx = -dz / len, nz = dx / len;
                    if ((hx - mx) * nx + (hz - mz) * nz < 0f) { nx = -nx; nz = -nz; }
                    var yaw = MathF.Atan2(dx, dz);
                    TryAcceptVehicleSpot(ref ctx, mx + nx * curbOff, mz + nz * curbOff, yaw, 10.5f);
                    TryAcceptVehicleSpot(ref ctx, ax + nx * curbOff, az + nz * curbOff, yaw, 10.8f);
                }
            }
        }

        private static void SearchOpenYardFallback(ref VehicleSearchCtx ctx, in FrontWallInfo fw)
        {
            for (var r = MathF.Max(ctx.Home.Width, ctx.Home.Depth) * 0.5f + 4.0f; r <= 24.5f; r += 2.8f)
                for (var a = 0; a < 20; a++)
                {
                    float ang = a * (MathF.Tau / 20f), dx = MathF.Cos(ang), dz = MathF.Sin(ang);
                    TryAcceptVehicleSpot(ref ctx, ctx.Home.X + dx * r, ctx.Home.Z + dz * r, MathF.Atan2(dx, dz), fw.HasRoad && (dx * fw.Nx + dz * fw.Nz) < 0f ? 20.0f : 14.0f);
                }
        }

        private static void TryAcceptVehicleSpot(ref VehicleSearchCtx ctx, float vx, float vz, float yaw, float penalty)
        {
            var distEdge = ComputeSingleBuildingClearance(ctx.Home, vx, vz);
            if (distEdge > ctx.MaxHomeDist || (vx - ctx.SpawnX) * (vx - ctx.SpawnX) + (vz - ctx.SpawnZ) * (vz - ctx.SpawnZ) < 4.84f) return;
            for (var i = 0; i < ctx.Existing.Count; i++)
                if ((vx - ctx.Existing[i].X) * (vx - ctx.Existing[i].X) + (vz - ctx.Existing[i].Z) * (vz - ctx.Existing[i].Z) < 31.36f) return;

            var y = ctx.Index.SampleY(vx, vz, ctx.Home.Y);
            if (y <= ctx.Index.SeaLevelY + 0.4f || ctx.Index.SampleSlopeDeg(vx, vz) > 26f) return;
            if (DoesObbHitAnyFence(vx, vz, yaw, VehObbHalfW, VehObbHalfL, FenceClearanceM)) return;
            if (DoesVehicleObbHitAnyBuilding(ctx.Index, vx, vz, yaw, ctx.BldgScratch)) return;
            var clear = ctx.Index.ComputeMinBuildingClearanceFast(vx, vz);
            if (clear < 2.1f) return;

            var score = distEdge * 0.45f + penalty;
            if (score >= ctx.BestScore) return;
            ctx.BestScore = score;
            ctx.Best = new ResolvedOwnedVehicle { VehicleIndex = ctx.VehicleIdx, VehicleClass = ctx.VehicleClass, FuelPct = ctx.FuelPct, X = vx, Y = y, Z = vz, YawRad = yaw, DistFromHomeM = distEdge, MinBuildingClearanceM = clear };
        }

        public static bool DoesObbHitAnyFence(float cx, float cz, float yaw, float halfW, float halfL, float marginM)
        {
            lock (FenceLock)
            {
                if (FenceSegs.Count == 0) return false;
                float ex = halfW + marginM, ez = halfL + marginM, rx = MathF.Cos(yaw), rz = -MathF.Sin(yaw), fx = MathF.Sin(yaw), fz = MathF.Cos(yaw);
                var qRad = MathF.Sqrt(ex * ex + ez * ez) + 1.0f;
                int x0 = (int)MathF.Floor((cx - qRad) / FenceCellM), x1 = (int)MathF.Floor((cx + qRad) / FenceCellM);
                int z0 = (int)MathF.Floor((cz - qRad) / FenceCellM), z1 = (int)MathF.Floor((cz + qRad) / FenceCellM);
                for (var gx = x0; gx <= x1; gx++)
                    for (var gz = z0; gz <= z1; gz++)
                        if (FenceGrid.TryGetValue(((long)gx << 32) | (uint)gz, out var bucket) && BucketHitsObb(bucket, cx, cz, rx, rz, fx, fz, ex, ez)) return true;
                return false;
            }
        }

        private static bool BucketHitsObb(List<int> bucket, float cx, float cz, float rx, float rz, float fx, float fz, float ex, float ez)
        {
            for (var i = 0; i < bucket.Count; i++)
            {
                var s = FenceSegs[bucket[i]];
                float ax = (s.Ax - cx) * rx + (s.Az - cz) * rz, az = (s.Ax - cx) * fx + (s.Az - cz) * fz;
                float bx = (s.Bx - cx) * rx + (s.Bz - cz) * rz, bz = (s.Bx - cx) * fx + (s.Bz - cz) * fz, t0 = 0f, t1 = 1f;
                if (ClipSlab(ax, bx - ax, -ex, ex, ref t0, ref t1) && ClipSlab(az, bz - az, -ez, ez, ref t0, ref t1)) return true;
            }
            return false;
        }

        private static bool ClipSlab(float p, float d, float minV, float maxV, ref float t0, ref float t1)
        {
            if (MathF.Abs(d) < 1e-6f) return p >= minV && p <= maxV;
            float inv = 1f / d, a = (minV - p) * inv, b = (maxV - p) * inv;
            if (a > b) (a, b) = (b, a);
            if (a > t0) t0 = a; if (b < t1) t1 = b;
            return t0 <= t1;
        }

        private static bool DoesVehicleObbHitAnyBuilding(GameStartDistrictIndex index, float vx, float vz, float yaw, List<int> scratch)
        {
            var bldgs = index.Scene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return false;
            index.CollectBuildingsWithinRadius(vx, vz, 34f, scratch);
            float vCos = MathF.Cos(yaw), vSin = MathF.Sin(yaw);
            for (var i = 0; i < scratch.Count; i++)
            {
                var b = bldgs[scratch[i]];
                float bHw = MathF.Max(1.5f, b.Width * 0.5f) + BldgObbClearanceM, bHl = MathF.Max(1.5f, b.Depth * 0.5f) + BldgObbClearanceM;
                var bound = bHw + bHl + VehObbHalfL + 2f;
                if ((vx - b.X) * (vx - b.X) + (vz - b.Z) * (vz - b.Z) > bound * bound) continue;
                if (ObbsOverlap2D(vx, vz, VehObbHalfW, VehObbHalfL, vCos, vSin, b.X, b.Z, bHw, bHl, MathF.Cos(b.YawRad), MathF.Sin(b.YawRad))) return true;
            }
            return false;
        }

        private static bool ObbsOverlap2D(
            float ax, float az, float aHw, float aHl, float aCos, float aSin,
            float bx, float bz, float bHw, float bHl, float bCos, float bSin)
        {
            float dx = bx - ax, dz = bz - az, c00 = MathF.Abs(aCos * bCos + aSin * bSin), c01 = MathF.Abs(aCos * bSin - aSin * bCos);
            if (MathF.Abs(dx * aCos - dz * aSin) > aHw + bHw * c00 + bHl * c01) return false;
            if (MathF.Abs(dx * aSin + dz * aCos) > aHl + bHw * c01 + bHl * c00) return false;
            if (MathF.Abs(dx * bCos - dz * bSin) > bHw + aHw * c00 + aHl * c01) return false;
            return MathF.Abs(dx * bSin + dz * bCos) <= bHl + aHw * c01 + aHl * c00;
        }

        private static bool TryFindSafePointNear(
            GameStartDistrictIndex index, float cx, float cz, float minR, float maxR, float minClear,
            out float sx, out float sy, out float sz, out float slope, out float clear)
        {
            sx = cx; sy = index.SampleY(cx, cz); sz = cz; slope = 90f; clear = 0f;
            for (var r = minR; r <= maxR; r += 1.6f)
                for (var a = 0; a < 24; a++)
                {
                    var ang = a * (MathF.Tau / 24f);
                    float x = cx + MathF.Cos(ang) * r, z = cz + MathF.Sin(ang) * r, y = index.SampleY(x, z);
                    if (y <= index.SeaLevelY + 0.4f) continue;
                    float sl = index.SampleSlopeDeg(x, z), cl = sl <= 26f ? index.ComputeMinBuildingClearanceFast(x, z) : -1f;
                    if (cl < minClear) continue;
                    sx = x; sy = y; sz = z; slope = sl; clear = cl; return true;
                }
            return false;
        }

        public static float ComputeSingleBuildingClearance(WorldSimBuildingMeta b, float x, float z)
        {
            float dx = x - b.X, dz = z - b.Z, cs = MathF.Cos(b.YawRad), sn = MathF.Sin(b.YawRad);
            float lx = MathF.Abs(dx * cs - dz * sn) - b.Width * 0.5f, lz = MathF.Abs(dx * sn + dz * cs) - b.Depth * 0.5f;
            return lx > 0f && lz > 0f ? MathF.Sqrt(lx * lx + lz * lz) : MathF.Max(lx, lz);
        }

        public static float ComputeMinBuildingClearance(List<WorldSimBuildingMeta> bldgs, float x, float z)
        {
            if (bldgs == null || bldgs.Count == 0) return 99f;
            var minClear = float.MaxValue;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var b = bldgs[i]; var bound = MathF.Max(b.Width, b.Depth) + 35f;
                if ((x - b.X) * (x - b.X) + (z - b.Z) * (z - b.Z) <= bound * bound)
                    minClear = MathF.Min(minClear, ComputeSingleBuildingClearance(b, x, z));
            }
            return minClear;
        }

        private static void PopulateSyntheticFallback(ResolvedGameStart res, GameStartContractSpec spec, GameStartDistrictIndex index, int locIdx)
        {
            float baseX = (locIdx - 1.5f) * 140f, baseZ = locIdx % 2 == 0 ? -90f : 90f;
            res.TownName = CleanTownName("seed-1", spec?.SelectedTownName, locIdx); res.CityId = $"fallback_{locIdx}";
            res.SpawnX = baseX + 8f; res.SpawnY = index.SampleY(baseX + 8f, baseZ); res.SpawnZ = baseZ; res.SpawnMinBuildingClearanceM = 4f;
            if (!res.OwnsHome) { res.OwnedBuildingIndex = -1; return; }
            res.OwnedBuildingIndex = 1000 + locIdx; res.OwnedBuildingX = baseX; res.OwnedBuildingZ = baseZ;
            res.OwnedBuildingWidth = 10f; res.OwnedBuildingDepth = 8f; res.OwnedBuildingHeight = 6.5f; res.OwnedBuildingFloors = 2; res.OwnedBuildingUse = "house"; res.SpawnDistFromHomeM = 8f;
            for (var v = 0; v < res.VehicleCount; v++)
                res.OwnedVehicles.Add(new ResolvedOwnedVehicle { VehicleIndex = v, VehicleClass = res.VehicleCount == 2 ? (v == 0 ? "Estate4x4" : "Sedan") : res.VehicleClass, FuelPct = res.VehicleFuelPct, X = baseX - 9f - v * 6.5f, Y = res.SpawnY, Z = baseZ + 6f, DistFromHomeM = 11f + v * 5f, MinBuildingClearanceM = 5f });
        }

        private static void ResolveTownLabels(WorldSimBuildingMeta b, GameStartContractSpec spec, int locIdx, int seed, out string town, out string cityId)
        {
            cityId = !string.IsNullOrWhiteSpace(b.SettlementId) ? b.SettlementId : $"district_{locIdx}";
            town = CleanTownName($"seed-{Math.Max(1, seed)}", !string.IsNullOrWhiteSpace(spec?.SelectedTownName) ? spec.SelectedTownName : (!string.IsNullOrWhiteSpace(b.SettlementName) ? b.SettlementName : cityId), locIdx);
        }

        private static string CleanTownName(string seedKey, string raw, int locIdx)
        {
            var trimmed = (raw ?? "").Trim();
            if (trimmed.Length == 0) return FallbackTownNames[Math.Abs(locIdx) % FallbackTownNames.Length];
            var resolved = GodotTownNameResolver.ResolveDisplayName(seedKey, trimmed, locIdx);
            if (!string.IsNullOrWhiteSpace(resolved) && !resolved.StartsWith("spatial", StringComparison.OrdinalIgnoreCase)) return resolved;
            uint h = 2166136261u;
            for (var i = 0; i < trimmed.Length; i++) { h ^= trimmed[i]; h *= 16777619u; }
            return FallbackTownNames[(int)(h % (uint)FallbackTownNames.Length)];
        }

        private static int EstimateFloors(float heightM) => Math.Clamp((int)MathF.Round(MathF.Max(2.8f, heightM) / 3.2f), 1, 6);
    }
}
