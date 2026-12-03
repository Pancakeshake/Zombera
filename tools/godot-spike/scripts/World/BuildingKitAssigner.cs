// BuildingKitAssigner.cs — walks buildings in scene order with 28/36/64 m spatial anti-cloning for
// kit names, silhouette families, commercial wall tints, 3-tier height stepping, and 6-archetype
// roof variants; opens deep commercial forecourt setbacks and organic inward commercial staggers.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public struct KitAssignment
    {
        public int Kit;           // index into the kit list, -1 = none
        public int Tint;          // 0..12 residential/tower tints, 13..22 commercial masonry tints
        public float FloorY;      // building base Y after podium grading
        public float HeightMod;
        public float WidthMod;
        public float DepthMod;
        public float YawOffsetRad;
        public float OffsetX;
        public float OffsetZ;
        public int RoofVariant;   // 0..5 commercial rooftop finish & 3D silhouette archetype
    }

    public static class BuildingKitAssigner
    {
        public const string KitAssignCacheSalt = "residential-hillside-footprints-v4";
        private const float RoadCorridorOutsideAsphaltM = 2.61f;
        private const float ForecourtPullbackM = 3.80f;
        // Bold 1-storey infill (0.58x), 2-storey retail (1.14x), and 3-storey corner anchor (1.85x) skyline stepping.
        private static readonly float[] CommercialTierScales = { 0.58f, 1.14f, 1.85f };
        private static LoadedWorldSimScene _cutCacheScene;
        private static Vector2 _cutCachePos;
        private static bool _cutCacheHas;

        private static bool IsCutawayBuilding(LoadedWorldSimScene scene, float cx, float cz)
        {
            if (scene?.Buildings == null) return false;
            if (!ReferenceEquals(_cutCacheScene, scene))
            {
                _cutCacheScene = scene;
                int ci = GodotQaShotPlan.FindCutaway(scene.Buildings, Vector2.Zero);
                _cutCacheHas = ci >= 0;
                _cutCachePos = _cutCacheHas ? new Vector2(scene.Buildings[ci].X, scene.Buildings[ci].Z) : Vector2.Zero;
            }
            if (!_cutCacheHas) return false;
            float dx = cx - _cutCachePos.X, dz = cz - _cutCachePos.Y;
            return dx * dx + dz * dz < 16f;
        }

        public static KitAssignment[] Assign(SceneBuildingRec[] buildings, IReadOnlyList<KitEntry> kits,
            LoadedWorldSimScene scene)
        {
            var kitSigs = new string[kits.Count + 1];
            for (var ki = 0; ki < kits.Count; ki++) kitSigs[ki] = $"{kits[ki].Name}|{kits[ki].Width:F2}|{kits[ki].Depth:F2}";
            kitSigs[kits.Count] = KitAssignCacheSalt + ":" + ComputeKitSourceContentHash();
            var kCacheDir = GodotKitAssignDiskCache.ResolveCacheDirectory();
            var kFp = GodotKitAssignDiskCache.ComputeFingerprint(buildings.Length, kitSigs, scene, out var kFpSum);
            if (GodotKitAssignDiskCache.TryLoad(kCacheDir, kFp, buildings.Length, out var kCached, out var kHitMs))
            {
                var restored = new KitAssignment[kCached.Length];
                for (var ri = 0; ri < kCached.Length; ri++) restored[ri] = new KitAssignment { Kit = kCached[ri].Kit, Tint = kCached[ri].Tint, FloorY = kCached[ri].FloorY, HeightMod = kCached[ri].HeightMod > 0.01f ? kCached[ri].HeightMod : 1f, WidthMod = kCached[ri].WidthMod > 0.01f ? kCached[ri].WidthMod : 1f, DepthMod = kCached[ri].DepthMod > 0.01f ? kCached[ri].DepthMod : 1f, YawOffsetRad = kCached[ri].YawOffsetRad, OffsetX = kCached[ri].OffsetX, OffsetZ = kCached[ri].OffsetZ, RoofVariant = kCached[ri].RoofVariant };
                Godot.GD.Print($"[KitAssignCache] HIT kit-{kFp.Substring(0, 16)}.zkit1 ({kCached.Length} bldgs) in {kHitMs} ms");
                return restored;
            }
            var byName = new Dictionary<string, KitEntry>(kits.Count);
            var indexOf = new Dictionary<string, int>(kits.Count);
            for (var i = 0; i < kits.Count; i++) { byName[kits[i].Name] = kits[i]; indexOf[kits[i].Name] = i; }
            var poolCache = new Dictionary<string, List<string>>();
            var grid = new Dictionary<long, List<int>>();
            var names = new string[buildings.Length];
            var families = new string[buildings.Length];
            var tints = new int[buildings.Length];
            var roofVars = new int[buildings.Length];
            var heightTiers = new int[buildings.Length];
            var avoid = new Dictionary<string, float>();
            var avoidTints = new HashSet<int>();
            var avoidFamilies = new HashSet<string>();
            var avoidRoofVars = new HashSet<int>();
            var tierCounts = new int[3];
            var resScaleCaps = ResidentialKitScalePolicy.BuildSafeResidentialScaleCaps(buildings, scene);
            var filteredPool = new List<string>(24);
            var result = new KitAssignment[buildings.Length];

            for (var i = 0; i < buildings.Length; i++)
            {
                ref readonly var b = ref buildings[i];
                var useName = b.UseId >= 0 && b.UseId < BuildingKitMatcher.UseNames.Length ? BuildingKitMatcher.UseNames[b.UseId] : "house";
                var isComm = b.District != 0 && b.H < BuildingKitMatcher.TowerMinH;
                var rawPool = BuildingKitMatcher.CandidatePoolForBuilding(useName, b.District, b.Cx, b.Cz, b.W, b.D, b.H, kits, poolCache);
                var pool = ResidentialKitScalePolicy.FilterResidentialPool(rawPool, byName, i, in b, filteredPool);
                CollectNearby(grid, buildings, names, families, tints, roofVars, heightTiers, b.Cx, b.Cz, b.H, b.District,
                    avoid, avoidTints, avoidFamilies, avoidRoofVars, tierCounts, out var nearestTier);

                names[i] = BuildingKitMatcher.PickLayoutForBuilding(
                    pool, byName, b.Cx, b.Cz, b.W, b.D, b.H, avoid, isComm ? avoidFamilies : null, isComm);
                families[i] = BuildingKitMatcher.KitSilhouetteFamily(names[i]);
                tints[i] = isComm
                    ? BuildingKitMatcher.PickCommercialTintIndex(b.Cx, b.Cz, avoidTints)
                    : BuildingKitMatcher.PickResidentialTintIndex(b.Cx, b.Cz, b.UseId, b.H, avoidTints);
                roofVars[i] = BuildingKitMatcher.PickCommercialRoofVariant(b.Cx, b.Cz, i, isComm ? avoidRoofVars : null);
                heightTiers[i] = isComm ? PickCommercialHeightTier(b.Cx, b.Cz, i, tierCounts, nearestTier) : 1;

                result[i] = BuildAssignment(i, in b, names[i], tints[i], roofVars[i], heightTiers[i], resScaleCaps, byName, indexOf, scene);
                if (string.IsNullOrEmpty(names[i])) continue;
                Bucket(grid, b.Cx, b.Cz).Add(i);
            }
            var kOut = new KitCacheEntry[result.Length];
            for (var si = 0; si < result.Length; si++) kOut[si] = new KitCacheEntry { Kit = result[si].Kit, Tint = result[si].Tint, FloorY = result[si].FloorY, HeightMod = result[si].HeightMod > 0.01f ? result[si].HeightMod : 1f, WidthMod = result[si].WidthMod > 0.01f ? result[si].WidthMod : 1f, DepthMod = result[si].DepthMod > 0.01f ? result[si].DepthMod : 1f, YawOffsetRad = result[si].YawOffsetRad, OffsetX = result[si].OffsetX, OffsetZ = result[si].OffsetZ, RoofVariant = result[si].RoofVariant };
            if (GodotKitAssignDiskCache.Save(kCacheDir, kFp, kOut, out var kSaveMs, out var kBytes))
                Godot.GD.Print($"[KitAssignCache] MISS ({kFpSum}) SAVED kit-{kFp.Substring(0, 16)}.zkit1 ({kBytes / 1024.0:F1} KB) in {kSaveMs} ms");
            return result;
        }

        // EXP-060a: Hash active-worktree BuildingKit*.cs + RoofDetails.cs contents via ProjectSettings.GlobalizePath
        // so any 1-byte edit on wt-godot-agy immediately invalidates stale kit-*.zkit1 disk caches.
        private static string ComputeKitSourceContentHash()
        {
            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            string[] names = { "BuildingKitAssigner.cs", "BuildingKitMatcher.cs", "BuildingKitMatcher.Tables.cs", "ResidentialKitScalePolicy.cs", "ResidentialPodiumGrader.cs", "GodotKitBuildingStreamer.RoofDetails.cs" };
            var hashed = 0;
            foreach (var name in names)
            {
                var p = Godot.ProjectSettings.GlobalizePath("res://scripts/World/" + name);
                if (string.IsNullOrEmpty(p) || !System.IO.File.Exists(p)) continue;
                var txt = System.IO.File.ReadAllText(p).Replace("\r\n", "\n");
                sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"kit-src:{name}:{txt.Length}\n"));
                sha.AppendData(System.Text.Encoding.UTF8.GetBytes(txt));
                hashed++;
            }
            return $"{hashed}:{Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant()}";
        }

        // Deterministic street-facing forecourt pullback shared identically by KitAssigner and Carpark.cs:
        // pulls long shallow commercial parcels back 3.8 m while keeping the rear wall strictly inside original bounds.
        public static bool ComputeCommercialForecourtSetback(
            float cx, float cz, float w, float d, float yawRad, int district, int useId,
            LoadedWorldSimScene scene, out Vector2 axisV, out float pullbackM, out bool facesWidthAxis)
        {
            axisV = Vector2.Zero;
            pullbackM = 0f;
            facesWidthAxis = false;
            if (district == 0 || useId != 0 || scene == null) return false;
            if (MathF.Max(w, d) < 28f || MathF.Min(w, d) > 18.5f) return false;
            var near = ResidentialPodiumGrader.FindNearestRoad(scene, cx, cz);
            if (near == null) return false;

            var road = near.Value;
            var toRoad = new Vector2(road.X - cx, road.Z - cz);
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad);
            var localX = new Vector2(c, -s);
            var localZ = new Vector2(s, c);
            float dotX = toRoad.Dot(localX), dotZ = toRoad.Dot(localZ);
            float halfV;
            if (MathF.Abs(dotX) >= MathF.Abs(dotZ))
            {
                axisV = dotX >= 0f ? localX : -localX;
                halfV = w * 0.5f;
                facesWidthAxis = true;
            }
            else
            {
                axisV = dotZ >= 0f ? localZ : -localZ;
                halfV = d * 0.5f;
            }
            if (halfV < 14f) return false;

            float frontToWalkIn = toRoad.Dot(axisV) - road.HalfWidth - RoadCorridorOutsideAsphaltM - halfV;
            if (frontToWalkIn >= 9.6f || frontToWalkIn < 2.0f) return false;
            pullbackM = MathF.Min(ForecourtPullbackM, halfV * 0.28f);
            return pullbackM >= 0.5f;
        }

        // Deterministic front-locked rear loading-court recession on ~35% of elongated commercial avenue stores
        // (breaks NW/SE Main Avenue domino repetition by stepping rear walls 4.2..5.8 m inward while keeping
        // the road-facing front wall at 0.00 m offset so Shopfronts.cs signs/awnings stay 100% flush!).
        public static bool ComputeCommercialRearLoadingCourt(
            float cx, float cz, float w, float d, float yawRad, int district, int useId, float h,
            LoadedWorldSimScene scene, out Vector2 axisToRoad, out float courtDepthM, out bool facesWidthAxis)
        {
            axisToRoad = Vector2.Zero;
            courtDepthM = 0f;
            facesWidthAxis = false;
            if (district == 0 || h >= BuildingKitMatcher.TowerMinH || scene == null) return false;
            if (useId != 1 && useId != 3 && useId != 7 && useId != 11 && useId != 12) return false;
            if (IsCutawayBuilding(scene, cx, cz)) return false;
            float maxDim = MathF.Max(w, d), minDim = MathF.Min(w, d);
            if (maxDim < 13.5f || maxDim >= 28.0f || minDim > 14.5f) return false;
            var hash = BuildingKitMatcher.SpatialHash(cx * 1.93 + 31.7, cz * 2.17 - 19.3);
            if ((hash % 2u) != 0u) return false;
            var near = ResidentialPodiumGrader.FindNearestRoad(scene, cx, cz);
            if (near == null) return false;

            var toRoad = new Vector2(near.Value.X - cx, near.Value.Z - cz);
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad);
            var localX = new Vector2(c, -s);
            var localZ = new Vector2(s, c);
            float dotX = toRoad.Dot(localX), dotZ = toRoad.Dot(localZ);
            float depthSpan;
            if (MathF.Abs(dotX) >= MathF.Abs(dotZ))
            {
                axisToRoad = dotX >= 0f ? localX : -localX;
                depthSpan = w;
                facesWidthAxis = true;
            }
            else
            {
                axisToRoad = dotZ >= 0f ? localZ : -localZ;
                depthSpan = d;
            }
            if (depthSpan < 12.0f) return false;
            float rawDepth = 4.8f + (((hash >> 8) & 0xFFu) / 255f) * 2.0f;
            courtDepthM = MathF.Min(rawDepth, depthSpan * 0.34f);
            return courtDepthM >= 3.0f;
        }

        private static KitAssignment BuildAssignment(
            int index, in SceneBuildingRec b, string name, int tint, int roofVar, int heightTier, float[] resScaleCaps,
            Dictionary<string, KitEntry> byName, Dictionary<string, int> indexOf, LoadedWorldSimScene scene)
        {
            var isDetachedRes = b.District == 0 && b.H < BuildingKitMatcher.TowerMinH;
            KitEntry kit = default;
            var hasKit = !string.IsNullOrEmpty(name) && byName.TryGetValue(name, out kit);
            var wMod = 1f;
            var dMod = 1f;
            var yawOff = 0f;
            var offX = 0f;
            var offZ = 0f;

            if (isDetachedRes)
                ComputeResidentialVariation(index, in b, resScaleCaps, scene, out wMod, out dMod, out yawOff, out offX, out offZ);
            else if (hasKit)
                ComputeCommercialOrientation(index, in b, in kit, out yawOff);

            var hasForecourt = ComputeCommercialForecourtSetback(b.Cx, b.Cz, b.W, b.D, b.YawRad, b.District, b.UseId, scene,
                out var foreAxisV, out var pullbackM, out var facesWidth);
            if (hasForecourt)
            {
                var qt = MathF.Abs(MathF.Sin(yawOff)) > 0.5f;
                var axisSpan = facesWidth ? b.W : b.D;
                var shrink = MathF.Max(0.76f, (axisSpan - pullbackM) / MathF.Max(1f, axisSpan));
                if (facesWidth ? !qt : qt) wMod *= shrink;
                else dMod *= shrink;
                offX -= foreAxisV.X * (pullbackM * 0.5f);
                offZ -= foreAxisV.Y * (pullbackM * 0.5f);
            }
            else if (ComputeCommercialRearLoadingCourt(b.Cx, b.Cz, b.W, b.D, b.YawRad, b.District, b.UseId, b.H, scene,
                out var rearAxisToRoad, out var courtDepthM, out var rearFacesWidth))
            {
                // Front-locked rear recession: front wall stays 0.00m shifted for Shopfronts.cs while rear steps in 4.2..5.8m.
                var qt = MathF.Abs(MathF.Sin(yawOff)) > 0.5f;
                var axisSpan = rearFacesWidth ? b.W : b.D;
                var shrink = Math.Clamp((axisSpan - courtDepthM) / MathF.Max(1f, axisSpan), 0.64f, 0.74f);
                var actualCourt = axisSpan * (1f - shrink);
                if (rearFacesWidth ? !qt : qt) wMod *= shrink;
                else dMod *= shrink;
                offX += rearAxisToRoad.X * (actualCourt * 0.5f);
                offZ += rearAxisToRoad.Y * (actualCourt * 0.5f);
            }
            else if (!isDetachedRes && b.District != 0 && b.UseId == 0 && b.H < BuildingKitMatcher.TowerMinH && heightTier != 2)
            {
                // Distinct 2.0..2.75 m inward setback on every 3rd non-anchor commercial block breaks up ruler-straight frontages.
                ComputeCommercialInwardSetback(in b, scene, out offX, out offZ);
            }

            // Keep carpark-featured forecourt buildings at calm 2-storey Tier 1 so they never loom over the lot.
            var effectiveTier = hasForecourt ? 1 : heightTier;
            if (!isDetachedRes && !hasForecourt && b.District != 0 && b.H < BuildingKitMatcher.TowerMinH)
                ApplyCommercialMassingRhythm(in b, effectiveTier, yawOff, ref wMod, ref dMod);
            var hMod = ComputeHeightMod(in b, effectiveTier);
            if (hasKit)
            {
                ClampGabledStretch(in b, in kit, name, yawOff, ref wMod, ref dMod);
                hMod = isDetachedRes
                    ? ResidentialKitScalePolicy.NormalizeResidentialHeightMod(in b, in kit, name, yawOff, wMod, dMod, hMod)
                    : NormalizeCommercialHeightMod(in b, in kit, yawOff, wMod, dMod, hMod, effectiveTier);
            }

            var shifted = b;
            shifted.RectX += offX; shifted.RectZ += offZ;
            return new KitAssignment
            {
                Kit = name != null && indexOf.TryGetValue(name, out var k) ? k : -1,
                Tint = tint, FloorY = GradedY(in shifted, scene), HeightMod = hMod,
                WidthMod = MathF.Max(0.65f, wMod), DepthMod = MathF.Max(0.65f, dMod),
                YawOffsetRad = yawOff, OffsetX = offX, OffsetZ = offZ, RoofVariant = roofVar,
            };
        }

        // Pick 1-, 2-, or 3-storey commercial height tier: guarantees alternating LOW 1-storey vs tall 2/3-storey rhythm along NW/SE strips.
        private static int PickCommercialHeightTier(float cx, float cz, int index, int[] nearbyTierCounts, int nearestTier)
        {
            var stride = (int)MathF.Floor((cz + cx) / 13.5f);
            var start = ((stride % 3) + 3) % 3;
            var bestTier = start;
            var bestPenalty = nearbyTierCounts[start] * 2 + (start == nearestTier ? 14 : 0);
            for (var step = 1; step < 3; step++)
            {
                var cand = (start + step) % 3;
                var penalty = nearbyTierCounts[cand] * 2 + (cand == nearestTier ? 14 : 0);
                if (penalty >= bestPenalty) continue;
                bestPenalty = penalty; bestTier = cand;
            }
            return bestTier;
        }

        // Pull every 3rd non-anchor non-sign commercial block 2.00..2.75 m inward away from the road for visible block rhythm.
        private static void ComputeCommercialInwardSetback(
            in SceneBuildingRec b, LoadedWorldSimScene scene, out float offX, out float offZ)
        {
            offX = 0f; offZ = 0f;
            if (scene == null) return;
            var h = BuildingKitMatcher.SpatialHash(b.Cx * 2.71 + 11.3, b.Cz * 1.93 - 37.7);
            if ((h % 3u) != 0u) return;
            if (ResidentialPodiumGrader.FindNearestRoad(scene, b.Cx, b.Cz) is not { } road) return;
            float dx = road.X - b.Cx, dz = road.Z - b.Cz, len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 1f) return;
            var pullback = 2.00f + (((h >> 8) & 0xFFu) / 255f) * 0.75f;
            offX = -(dx / len) * pullback; offZ = -(dz / len) * pullback;
        }

        // Align elongated commercial kits along the lot's long axis and vary orientations so corner cutouts never clone.
        private static void ComputeCommercialOrientation(int index, in SceneBuildingRec b, in KitEntry kit, out float yawOff)
        {
            var h = BuildingKitMatcher.SpatialHash(b.Cx * 1.73 + index * 3.1, b.Cz * 1.41 - index * 5.3);
            float lotLong = MathF.Max(b.W, b.D), lotShort = MathF.Max(1f, MathF.Min(b.W, b.D));
            if (lotLong / lotShort <= 1.25f)
            {
                yawOff = b.UseId == 0 ? ((int)(h & 3u)) * (MathF.PI * 0.5f) : ((h & 1u) == 1u ? MathF.PI : 0f);
                return;
            }
            var flip = (h & 1u) == 1u ? MathF.PI : 0f;
            if ((b.W < b.D) == (kit.Width < kit.Depth)) { yawOff = flip; return; }
            var directStretch = StretchRatio(b.W / MathF.Max(0.5f, kit.Width), b.D / MathF.Max(0.5f, kit.Depth));
            var rotStretch = StretchRatio(b.D / MathF.Max(0.5f, kit.Width), b.W / MathF.Max(0.5f, kit.Depth));
            yawOff = rotStretch < directStretch * 0.92f ? (((index & 1) == 0 ? 1f : -1f) * (MathF.PI * 0.5f)) : flip;
        }

        // Prevent any gabled house/shed kit from stretching > 1.35x along one axis (keeps mods >= 0.72f for zkit1 cache safety).
        private static void ClampGabledStretch(
            in SceneBuildingRec b, in KitEntry kit, string name, float yawOff, ref float wMod, ref float dMod)
        {
            if (!BuildingKitMatcher.IsGabledKitName(name)) return;
            var qt = MathF.Abs(MathF.Sin(yawOff)) > 0.5f;
            float sx = ((qt ? b.D : b.W) * wMod) / MathF.Max(0.5f, kit.Width), sz = ((qt ? b.W : b.D) * dMod) / MathF.Max(0.5f, kit.Depth);
            const float maxRatio = 1.35f;
            var minMod = b.District == 0 ? ResidentialKitScalePolicy.MinSafeResidentialFloor : 0.72f;
            if (sx > sz * maxRatio) wMod = MathF.Max(minMod, wMod * (sz * maxRatio / sx));
            else if (sz > sx * maxRatio) dMod = MathF.Max(minMod, dMod * (sx * maxRatio / sz));
        }

        // Break up uniform commercial avenue envelopes: bold wider 3-storey corner/midblock anchors (1.38x) vs slim towers & 1-storey pavilions.
        private static void ApplyCommercialMassingRhythm(
            in SceneBuildingRec b, int heightTier, float yawOff, ref float wMod, ref float dMod)
        {
            var qt = MathF.Abs(MathF.Sin(yawOff)) > 0.5f;
            var h = BuildingKitMatcher.SpatialHash(b.Cx * 2.13 + 7.3, b.Cz * 1.77 - 15.1);
            bool wideAnchor = heightTier == 2 && ((h >> 8) & 1u) == 0u;
            var baseW = wideAnchor ? 1.38f : heightTier == 2 ? 0.88f : heightTier == 0 ? 1.24f : 1.02f;
            var wJitter = baseW * (0.97f + ((h & 0xFFu) / 255f) * 0.06f);
            var minW = b.UseId == 0 ? 0.72f : 0.82f; // >= 0.82 keeps Shopfronts.cs signs (<= 0.82*wide) cleanly on wall
            if (MathF.Min(b.W, b.D) < 22f) { if (qt) dMod = Math.Clamp(dMod * wJitter, minW, 1.40f); else wMod = Math.Clamp(wMod * wJitter, minW, 1.40f); }
            if (heightTier == 0 && b.UseId == 0) { if (qt) wMod = MathF.Max(0.70f, wMod * 0.76f); else dMod = MathF.Max(0.70f, dMod * 0.76f); }
        }

        // Normalize commercial kit height around bold 1-, 2-, and 3-storey tier bands so strips show unmistakable skyline contrast.
        private static float NormalizeCommercialHeightMod(
            in SceneBuildingRec b, in KitEntry kit, float yawOff, float wMod, float dMod, float baseMod, int heightTier)
        {
            if (b.District == 0 || b.H <= 0f || b.H >= 18f || kit.Height <= 0.5f) return baseMod;
            var qt = MathF.Abs(MathF.Sin(yawOff)) > 0.5f;
            float sx = ((qt ? b.D : b.W) * wMod) / MathF.Max(0.5f, kit.Width), sz = ((qt ? b.W : b.D) * dMod) / MathF.Max(0.5f, kit.Depth);
            float naturalH = kit.Height * (sx + sz) * 0.5f;
            float tierMinH = heightTier == 2 ? 12.6f : heightTier == 1 ? 7.6f : 3.7f;
            float tierMaxH = heightTier == 2 ? 18.8f : heightTier == 1 ? 10.6f : 4.9f;
            return Math.Clamp(Math.Clamp(b.H * baseMod, tierMinH, tierMaxH) / MathF.Max(2.5f, naturalH), 0.46f, 2.45f);
        }

        private static float StretchRatio(float a, float b) => MathF.Max(a, b) / MathF.Max(0.05f, MathF.Min(a, b));

        private static void ComputeResidentialVariation(
            int index, in SceneBuildingRec b, float[] resScaleCaps, LoadedWorldSimScene scene,
            out float wMod, out float dMod, out float yawOff, out float offX, out float offZ)
        {
            var h0 = BuildingKitMatcher.SpatialHash(b.Cx * 1.37 + 19.1, b.Cz * 1.53 - 23.7);
            var h1 = BuildingKitMatcher.SpatialHash(b.Cx * 2.11 - 41.3, b.Cz * 0.97 + 13.9);
            // Human-scale 1.12..1.24x house footprints clamped cleanly against neighbor & road clearances.
            ResidentialKitScalePolicy.ApplyResidentialFootprintScale(index, in b, resScaleCaps, h0, out wMod, out dMod);
            var aspect = b.W / MathF.Max(0.5f, b.D);
            var rotSlot = (int)((h1 >> 4) & 3u);
            yawOff = aspect >= 0.78f && aspect <= 1.28f ? rotSlot * (MathF.PI * 0.5f) : ((rotSlot & 1) == 1 ? MathF.PI : 0f);
            var gh = BuildingKitMatcher.SpatialHash(MathF.Floor(b.Cx / 26f) * 31.7, MathF.Floor(b.Cz / 26f) * 47.3);
            var setback = Math.Clamp((((gh & 0xFFu) / 255f) - 0.5f) * 1.2f + ((((h1 >> 12) & 0xFFu) / 255f) - 0.5f) * 0.8f, -0.85f, 0.85f);
            float dirX = MathF.Sin(b.YawRad), dirZ = MathF.Cos(b.YawRad);
            if (scene != null && ResidentialPodiumGrader.FindNearestRoad(scene, b.Cx, b.Cz) is { } r)
            {
                bool movingTowardRoad = ((r.X - b.Cx) * dirX + (r.Z - b.Cz) * dirZ) * setback > 0f;
                if (movingTowardRoad && r.Dist - r.HalfWidth - MathF.Max(b.W, b.D) * 0.5f < 2.6f) setback = -setback;
            }
            offX = dirX * setback; offZ = dirZ * setback;
        }

        private static float ComputeHeightMod(in SceneBuildingRec b, int heightTier)
        {
            if (b.H >= 18f) return TowerHeightMod(b.Cx, b.Cz, b.H);
            var t = (BuildingKitMatcher.SpatialHash(b.Cx * 1.9 + 5.7, b.Cz * 1.4 - 11.3) % 13u) / 12f;
            if (b.District == 0) return 1.00f + t * 0.16f;
            return CommercialTierScales[Math.Clamp(heightTier, 0, CommercialTierScales.Length - 1)] * (0.94f + t * 0.14f);
        }

        internal static float GradedY(in SceneBuildingRec b, LoadedWorldSimScene scene)
        {
            if (scene?.Terrain == null) return b.Y;
            if (b.District != 0) return scene.Terrain.Sample(b.Cx, b.Cz);
            var floor = ResidentialPodiumGrader.GradedFloorY(b, ResidentialPodiumGrader.FindNearestRoad(scene, b.Cx, b.Cz), scene.Terrain) ?? b.Y;
            return MathF.Min(floor, scene.Terrain.Sample(b.Cx, b.Cz) + 0.62f);
        }

        public static float TowerHeightMod(float cx, float cz, float h)
            => h < 18f ? 1f : 0.86f + (BuildingKitMatcher.SpatialHash(cx * 1.7 + 11.3, cz * 1.3 - 7.9) % 15) / 14f * 0.28f;

        private static long Key(int gx, int gz) => ((long)gx << 32) ^ (uint)gz;

        private static List<int> Bucket(Dictionary<long, List<int>> grid, float x, float z)
        {
            var key = Key((int)MathF.Floor(x / BuildingKitMatcher.NeighborAvoidM), (int)MathF.Floor(z / BuildingKitMatcher.NeighborAvoidM));
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(4);
            return list;
        }

        private static void CollectNearby(
            Dictionary<long, List<int>> grid, SceneBuildingRec[] all, string[] names, string[] families,
            int[] tints, int[] roofVars, int[] heightTiers, float cx, float cz, float h, int district,
            Dictionary<string, float> outMap, HashSet<int> outTints,
            HashSet<string> outFamilies, HashSet<int> outRoofVars, int[] outTierCounts, out int nearestTier)
        {
            outMap.Clear(); outTints.Clear(); outFamilies.Clear(); outRoofVars.Clear();
            Array.Clear(outTierCounts, 0, outTierCounts.Length);
            nearestTier = -1;
            var nearestDistSq = 22f * 22f;
            var isTower = h >= BuildingKitMatcher.TowerMinH;
            var r = isTower ? BuildingKitMatcher.TowerAvoidM : district != 0 ? BuildingKitMatcher.CommercialAvoidM : BuildingKitMatcher.NeighborAvoidM;
            int span = (isTower || district != 0) ? 2 : 1;
            int gx = (int)MathF.Floor(cx / BuildingKitMatcher.NeighborAvoidM), gz = (int)MathF.Floor(cz / BuildingKitMatcher.NeighborAvoidM);
            for (var dx = -span; dx <= span; dx++)
            for (var dz = -span; dz <= span; dz++)
            {
                if (!grid.TryGetValue(Key(gx + dx, gz + dz), out var bucket)) continue;
                foreach (var ni in bucket)
                    AddNeighbour(all[ni], names[ni], families[ni], tints[ni], roofVars[ni], heightTiers[ni],
                        cx, cz, r * r, outMap, outTints, outFamilies, outRoofVars, outTierCounts, ref nearestDistSq, ref nearestTier);
            }
        }

        private static void AddNeighbour(
            in SceneBuildingRec n, string name, string family, int tint, int roofVar, int heightTier,
            float cx, float cz, float avoidSq, Dictionary<string, float> outMap,
            HashSet<int> outTints, HashSet<string> outFamilies, HashSet<int> outRoofVars, int[] outTierCounts,
            ref float nearestDistSq, ref int nearestTier)
        {
            double ddx = n.Cx - cx, ddz = n.Cz - cz;
            var d2 = (float)(ddx * ddx + ddz * ddz);
            if (ddx * ddx + ddz * ddz > avoidSq) return;
            if (!outMap.TryGetValue(name, out var prev) || d2 < prev) outMap[name] = d2;
            if (!string.IsNullOrEmpty(family)) outFamilies.Add(family);
            if (tint > 0) outTints.Add(tint);
            if (n.District == 0) return;
            outRoofVars.Add(roofVar);
            if ((uint)heightTier < (uint)outTierCounts.Length) outTierCounts[heightTier]++;
            if (d2 < nearestDistSq) { nearestDistSq = d2; nearestTier = heightTier; }
        }
    }
}
