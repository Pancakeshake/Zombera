// GodotStreetscapeDresser.Shopfronts.Upper.cs — R34-C3 strictly grounded upper-storey window bays placed cleanly
// ABOVE storefront signboards (Row 1: y=5.65..6.85m; Row 2: y=8.40..9.52m when actualWallH>=10.6m) on BOTH street
// faces AND exposed corner return sides (07 #12 + 08 #14), gated to KitRadiusM (<=680m of townAnchor/_focus) and
// flushed as 1 single MultiMesh each (reclaiming 100+ draw calls for 05 #8!).
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private sealed class UpperAndShowcaseBuffers
        {
            public readonly List<Transform3D> UpperWin = new(256);
            public readonly List<Color> UpperWinCol = new(256);
            public readonly List<Transform3D> UpperTrim = new(768);
            public readonly List<Color> UpperTrimCol = new(768);
            public readonly List<Transform3D> ShowcaseBack = new(256);
            public readonly List<Color> ShowcaseBackCol = new(256);
        }

        // Mirrors BuildingKitAssigner's commercial 3-tier height stepping (0=1-storey 4.0-5.4m, 1=2-storey 7.4-10.8m,
        // 2=3-storey 11.4-17.5m) so upper-storey windows NEVER float on 1-storey Tier-0 roofs.
        private static int[] ComputeCommercialHeightTiers(IReadOnlyList<WorldSimBuildingMeta> buildings)
        {
            int count = buildings.Count;
            var tiers = new int[count];
            var grid = new Dictionary<long, List<int>>(count / 2 + 1);
            var nearby = new int[3];

            for (int i = 0; i < count; i++)
            {
                var b = buildings[i];
                bool isComm = IsShopfront(b.Use) && b.Height < BuildingKitMatcher.TowerMinH;
                if (!isComm) { tiers[i] = 1; continue; }

                CountNearbyCommercialTiers(grid, buildings, tiers, b.X, b.Z, nearby);
                tiers[i] = PickHeightTier(b.X, b.Z, i, nearby);

                long key = TierCellKey(b.X, b.Z);
                if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(4);
                list.Add(i);
            }
            return tiers;
        }

        private static void CountNearbyCommercialTiers(
            Dictionary<long, List<int>> grid, IReadOnlyList<WorldSimBuildingMeta> all, int[] tiers,
            float cx, float cz, int[] outCounts)
        {
            Array.Clear(outCounts, 0, 3);
            int gx = (int)MathF.Floor(cx / BuildingKitMatcher.NeighborAvoidM);
            int gz = (int)MathF.Floor(cz / BuildingKitMatcher.NeighborAvoidM);
            float avoidSq = BuildingKitMatcher.CommercialAvoidM * BuildingKitMatcher.CommercialAvoidM;
            for (int dx = -2; dx <= 2; dx++)
            for (int dz = -2; dz <= 2; dz++)
            {
                if (!grid.TryGetValue(((long)(gx + dx) << 32) ^ (uint)(gz + dz), out var bucket)) continue;
                for (int j = 0; j < bucket.Count; j++)
                {
                    int ni = bucket[j];
                    float ddx = all[ni].X - cx, ddz = all[ni].Z - cz;
                    if (ddx * ddx + ddz * ddz <= avoidSq && (uint)tiers[ni] < 3u) outCounts[tiers[ni]]++;
                }
            }
        }

        private static int PickHeightTier(float cx, float cz, int index, int[] nearbyCounts)
        {
            int start = (int)((BuildingKitMatcher.SpatialHash(cx * 1.47 - 19.3, cz * 1.83 + 27.1) + (uint)index) % 3u);
            int best = start, bestCount = nearbyCounts[start];
            for (int step = 1; step < 3; step++)
            {
                int cand = (start + step) % 3;
                if (nearbyCounts[cand] >= bestCount) continue;
                bestCount = nearbyCounts[cand];
                best = cand;
            }
            return best;
        }

        private static long TierCellKey(float x, float z) =>
            ((long)(int)MathF.Floor(x / BuildingKitMatcher.NeighborAvoidM) << 32)
            ^ (uint)(int)MathF.Floor(z / BuildingKitMatcher.NeighborAvoidM);

        // Exact BuildingKitAssigner 3-tier height estimate (Tier 0 -> 4.0..5.4m, Tier 1 -> 7.4..10.8m, Tier 2 -> 11.4..17.5m).
        private static float EstimateAssignedWallHeight(float rawH, float cx, float cz, int heightTier)
        {
            if (rawH >= 18f) return rawH * BuildingKitAssigner.TowerHeightMod(cx, cz, rawH);
            uint slot = BuildingKitMatcher.SpatialHash(cx * 1.9 + 5.7, cz * 1.4 - 11.3) % 13u;
            float t = slot / 12f;
            float tierScale = heightTier == 2 ? 1.72f : heightTier == 1 ? 1.15f : 0.68f;
            float baseMod = tierScale * (0.94f + t * 0.14f);
            float tierMinH = heightTier == 2 ? 11.4f : heightTier == 1 ? 7.4f : 4.0f;
            float tierMaxH = heightTier == 2 ? 17.5f : heightTier == 1 ? 10.8f : 5.4f;
            return Math.Clamp(rawH * baseMod, tierMinH, tierMaxH);
        }

        private bool WithinKitActiveRange(float x, float z, float townX, float townZ)
        {
            const float maxR2 = 660f * 660f;
            float dtx = x - townX, dtz = z - townZ;
            if (dtx * dtx + dtz * dtz <= maxR2) return true;
            float dfx = x - _focus.X, dfz = z - _focus.Y;
            return dfx * dfx + dfz * dfz <= maxR2;
        }

        // R34-C3 (07 #12 + 08 #14): Grounded upper-storey window rows ABOVE storefront signboards on BOTH street faces
        // AND exposed corner return sides (w.wide >= 5.6m), skipping Tier-0 roofs and touching party walls (< 1.4m gap).
        private void TryEmitGroundedUpperWindowRow(
            WorldSimBuildingMeta b, int heightTier, float cx, float baseY, float cz,
            float wide, Vector3 wRight, Vector3 wOut, bool isFront, float townX, float townZ,
            ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            if (wide < 5.6f || ReferenceEquals(b, _carparkBuilding)) return;
            if (!WithinKitActiveRange(b.X, b.Z, townX, townZ)) return;
            if (heightTier < 1 && b.Height < BuildingKitMatcher.TowerMinH) return;
            float actualH = EstimateAssignedWallHeight(b.Height, b.X, b.Z, heightTier);
            if (actualH < 6.0f) return;

            int useId = BuildingKitMatcher.UseIdOf(b.Use);
            if (useId == 0 || IsExcludedUpperUse(useId)) return;
            if (BuildingKitAssigner.ComputeCommercialForecourtSetback(
                    b.X, b.Z, b.Width, b.Depth, b.YawRad, 1, useId, _scene, out _, out _, out _)) return;

            if (!isFront)
            {
                float dtx = b.X - townX, dtz = b.Z - townZ;
                if (dtx * dtx + dtz * dtz > 320f * 320f) return;
                // Only skip genuinely flush/touching party walls (< 1.4m gap); dress all alley & corner return walls!
                if (_fields != null && _fields.InsideBuilding(cx + wOut.X * 1.05f, cz + wOut.Z * 1.05f, 0.35f)) return;
            }
            EmitUpperWindowRows(cx, baseY, cz, wide, actualH, wRight, wOut, isSide: !isFront, buf, up);
        }

        // Dresses tall Tier-1/2 neighbours flanking the cutaway building (6..24m away) without adding ground slabs near cutaway.
        private void TryEmitCutawayNeighborUpperRow(
            WorldSimBuildingMeta b, int heightTier, float townX, float townZ,
            ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            if (!IsShopfront(b.Use) || b.Width < 5.6f || b.Depth < 5.6f) return;
            var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
            if (near == null) return;
            float rdx = near.Value.X - b.X, rdz = near.Value.Z - b.Z;
            if (rdx * rdx + rdz * rdz > 28f * 28f) return;
            var walls = BuildWalls(b);
            int door = FindRoadFacingWall(walls, rdx, rdz);
            float cg = _ground.Sample(b.X, b.Z);
            float baseY = Mathf.Min(b.Y != 0f ? b.Y : cg, cg);
            for (int i = 0; i < 4; i++)
            {
                var w = walls[i];
                if (w.wide < 5.6f) continue;
                TryEmitGroundedUpperWindowRow(b, heightTier, b.X + w.nx * w.half, baseY, b.Z + w.nz * w.half,
                    w.wide, new Vector3(w.nz, 0f, -w.nx), new Vector3(w.nx, 0f, w.nz), i == door, townX, townZ, buf, up);
            }
        }

        // Non-recessed UseId==0 tall buildings inside town core (e.g. green-roofed corner shops across from HARDWARE):
        // dresses BOTH street face AND exposed corner return sides when non-setback and >= 7.2m tall.
        private void TryEmitNonRecessedCommercialCornerUpperRow(
            WorldSimBuildingMeta b, int heightTier, float townX, float townZ,
            ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            if (b.Height < 7.2f || b.Width < 5.8f || b.Depth < 5.8f) return;
            if (heightTier < 1 && b.Height < BuildingKitMatcher.TowerMinH) return;
            float dtx = b.X - townX, dtz = b.Z - townZ;
            if (dtx * dtx + dtz * dtz > 180f * 180f) return;
            if (BuildingKitMatcher.UseIdOf(b.Use) != 0 || ReferenceEquals(b, _carparkBuilding)) return;
            float actualH = EstimateAssignedWallHeight(b.Height, b.X, b.Z, heightTier);
            if (actualH < 7.2f) return;
            if ((BuildingKitMatcher.SpatialHash(b.X * 2.71 + 11.3, b.Z * 1.93 - 37.7) % 3u) == 0u) return;
            if (BuildingKitAssigner.ComputeCommercialForecourtSetback(
                    b.X, b.Z, b.Width, b.Depth, b.YawRad, 1, 0, _scene, out _, out _, out _)) return;

            var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
            if (near == null) return;
            float rdx = near.Value.X - b.X, rdz = near.Value.Z - b.Z;
            if (rdx * rdx + rdz * rdz > 28f * 28f) return;
            var walls = BuildWalls(b);
            int door = FindRoadFacingWall(walls, rdx, rdz);
            float cg = _ground.Sample(b.X, b.Z);
            float baseY = Mathf.Min(b.Y != 0f ? b.Y : cg, cg);
            for (int i = 0; i < 4; i++)
            {
                var w = walls[i];
                if (w.wide < 5.6f) continue;
                bool isFront = i == door;
                float cx = b.X + w.nx * w.half, cz = b.Z + w.nz * w.half;
                if (!isFront && _fields != null && _fields.InsideBuilding(cx + w.nx * 1.05f, cz + w.nz * 1.05f, 0.35f)) continue;
                EmitUpperWindowRows(cx, baseY, cz, w.wide, actualH, new Vector3(w.nz, 0f, -w.nx), new Vector3(w.nx, 0f, w.nz), !isFront, buf, up);
            }
        }

        // Row 1 cleanly ABOVE storefront signboards (y = 5.65..6.85m); Row 2 (y = 8.40..9.52m) ONLY when actualWallH >= 10.6m!
        private static void EmitUpperWindowRows(
            float cx, float baseY, float cz, float wide, float actualWallH, Vector3 wRight, Vector3 wOut,
            bool isSide, ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            float safeSpan = wide * (isSide ? 0.56f : 0.60f);
            int bays = Math.Clamp((int)MathF.Floor(safeSpan / 2.25f), 2, isSide ? 5 : 4);
            float bayStep = safeSpan / bays;
            float winW = MathF.Min(1.36f, bayStep - 0.52f);
            if (winW < 0.68f) return;

            var stoneCol = new Color(0.70f, 0.68f, 0.63f);
            float beltSpan = MathF.Min(wide * 0.78f, safeSpan + 0.90f);
            AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, beltSpan, 0.14f, 0.20f, 5.42f, 0.15f), stoneCol);
            EmitSingleUpperWindowRow(cx, baseY, cz, safeSpan, bays, bayStep, winW, ySill: 5.65f, winH: 1.06f, floorIdx: 0, wRight, wOut, buf, up);

            if (actualWallH < 10.6f) return;
            AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, beltSpan, 0.12f, 0.18f, 8.18f, 0.14f), stoneCol);
            EmitSingleUpperWindowRow(cx, baseY, cz, safeSpan, bays, bayStep, winW, ySill: 8.40f, winH: 1.02f, floorIdx: 1, wRight, wOut, buf, up);
        }

        private static void EmitSingleUpperWindowRow(
            float cx, float baseY, float cz, float safeSpan, int bays, float bayStep, float winW,
            float ySill, float winH, int floorIdx, Vector3 wRight, Vector3 wOut, ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            var stoneCol = new Color(0.70f, 0.68f, 0.63f);
            var frameCol = new Color(0.76f, 0.74f, 0.70f);
            var pierCol = new Color(0.60f, 0.58f, 0.54f);
            var darkGlass = new Color(0.09f, 0.13f, 0.19f);
            float yMid = ySill + winH * 0.5f + 0.04f;

            for (int k = 0; k < bays; k++)
            {
                float lat = -safeSpan * 0.5f + (k + 0.5f) * bayStep;
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, winW + 0.26f, 0.10f, 0.24f, ySill, 0.17f, lat), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, winW + 0.28f, 0.11f, 0.20f, ySill + winH + 0.08f, 0.16f, lat), stoneCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, 0.10f, winH + 0.08f, 0.20f, yMid, 0.15f, lat - winW * 0.5f - 0.045f), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, 0.10f, winH + 0.08f, 0.20f, yMid, 0.15f, lat + winW * 0.5f + 0.045f), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, winW - 0.04f, 0.055f, 0.06f, yMid + 0.05f, 0.20f, lat), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, 0.055f, winH - 0.04f, 0.06f, yMid, 0.20f, lat), frameCol);

                if (k + 1 < bays)
                {
                    float pierW = MathF.Max(0.24f, bayStep - winW - 0.24f);
                    AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, pierW, winH + 0.18f, 0.11f, yMid, 0.11f, lat + bayStep * 0.5f), pierCol);
                }

                var paneXf = WallBox(cx, baseY, cz, wRight, wOut, winW - 0.04f, winH - 0.04f, 0.05f, yMid, 0.145f, lat);
                float hBay = Hash2(cx + lat * 1.7f + floorIdx * 7.1f, cz - k * 2.3f);
                if (hBay < 0.30f) { AddInterior(buf, paneXf, darkGlass); continue; } // ~70% selective warm night panes
                up.UpperWin.Add(paneXf);
                float tint = 0.86f + 0.14f * hBay;
                up.UpperWinCol.Add(new Color(tint, tint * 0.92f, tint * 0.76f));
            }
        }

        private static bool IsExcludedUpperUse(int useId) =>
            useId is 2 or 4 or 9 or 14 or 19 or 20; // warehouse, servo, fire station, substation, park, water tower

        private static void AddUpperTrim(UpperAndShowcaseBuffers up, Transform3D xf, Color col) { up.UpperTrim.Add(xf); up.UpperTrimCol.Add(col); }
        private static void AddShowcaseBack(UpperAndShowcaseBuffers up, Transform3D xf, Color col) { up.ShowcaseBack.Add(xf); up.ShowcaseBackCol.Add(col); }
    }
}
