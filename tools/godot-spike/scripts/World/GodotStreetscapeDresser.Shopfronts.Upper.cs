// GodotStreetscapeDresser.Shopfronts.Upper.cs — R33-C3 grounded upper-storey window bays (front + exposed
// town-core corner/side walls on Tier-1/2 buildings, continuous stone floor-belt stringcourse, 180m chunked
// pools), glossy sky-streaked glazing + door interior shelving depth, and 6 distinct organic MARKET window bays.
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

        // Exact BuildingKitAssigner 3-tier height estimate (Tier 0 -> 4.0..5.1m, Tier 1 -> 7.4..10.8m, Tier 2 -> 11.4..17.5m).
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

        // R33-C3 (07 #12 + 08 #14): Grounded 1-row upper-storey window bay + continuous stone floor-belt stringcourse
        // on Tier-1/2 commercial front walls AND exposed town-core corner/side elevations (skipping Tier-0 1-storey roofs).
        private void TryEmitGroundedUpperWindowRow(
            WorldSimBuildingMeta b, int heightTier, float cx, float baseY, float cz,
            float wide, Vector3 wRight, Vector3 wOut, bool isFront, float townX, float townZ,
            ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            if (wide < 5.6f || ReferenceEquals(b, _carparkBuilding)) return;
            if (heightTier < 1 && b.Height < BuildingKitMatcher.TowerMinH) return;
            float actualH = EstimateAssignedWallHeight(b.Height, b.X, b.Z, heightTier);
            if (actualH < (isFront ? 6.2f : 6.8f)) return;

            int useId = BuildingKitMatcher.UseIdOf(b.Use);
            if (useId == 0 || IsExcludedUpperUse(useId)) return;
            if (BuildingKitAssigner.ComputeCommercialForecourtSetback(
                    b.X, b.Z, b.Width, b.Depth, b.YawRad, 1, useId, _scene, out _, out _, out _)) return;

            if (!isFront)
            {
                float dtx = b.X - townX, dtz = b.Z - townZ;
                if (dtx * dtx + dtz * dtz > 260f * 260f) return;
                // Skip hidden party walls between adjacent shops; only dress exposed corner/side walls
                if (_fields != null && _fields.InsideBuilding(cx + wOut.X * 2.2f, cz + wOut.Z * 2.2f, 1.2f)) return;
            }
            EmitUpperWindowBand(cx, baseY, cz, wide, wRight, wOut, isSide: !isFront, buf, up);
        }

        // Dresses tall Tier-1/2 neighbours flanking the cutaway building (12..24m away) without adding ground slabs near cutaway.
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
                bool isFront = i == door;
                bool isSide = !isFront && w.wide >= 10f;
                if (!isFront && !isSide) continue;
                TryEmitGroundedUpperWindowRow(b, heightTier, b.X + w.nx * w.half, baseY, b.Z + w.nz * w.half,
                    w.wide, new Vector3(w.nz, 0f, -w.nx), new Vector3(w.nx, 0f, w.nz), isFront, townX, townZ, buf, up);
            }
        }

        // Non-recessed UseId==0 commercial corner buildings in the town core (tier >= 1, b.Height >= 7.2m, zero setback).
        private void TryEmitNonRecessedCommercialCornerUpperRow(
            WorldSimBuildingMeta b, int heightTier, float townX, float townZ,
            ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            if (b.Height < 7.2f || b.Width < 6.0f || b.Depth < 6.0f) return;
            if (heightTier < 1 && b.Height < BuildingKitMatcher.TowerMinH) return;
            float dtx = b.X - townX, dtz = b.Z - townZ;
            if (dtx * dtx + dtz * dtz > 160f * 160f) return;
            if (BuildingKitMatcher.UseIdOf(b.Use) != 0 || ReferenceEquals(b, _carparkBuilding)) return;
            if (EstimateAssignedWallHeight(b.Height, b.X, b.Z, heightTier) < 7.2f) return;
            if ((BuildingKitMatcher.SpatialHash(b.X * 2.71 + 11.3, b.Z * 1.93 - 37.7) % 3u) == 0u) return;
            if (BuildingKitAssigner.ComputeCommercialForecourtSetback(
                    b.X, b.Z, b.Width, b.Depth, b.YawRad, 1, 0, _scene, out _, out _, out _)) return;

            var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
            if (near == null) return;
            float rdx = near.Value.X - b.X, rdz = near.Value.Z - b.Z;
            if (rdx * rdx + rdz * rdz > 28f * 28f) return;
            var walls = BuildWalls(b);
            var w = walls[FindRoadFacingWall(walls, rdx, rdz)];
            if (w.wide < 5.6f) return;
            float cg = _ground.Sample(b.X, b.Z);
            EmitUpperWindowBand(b.X + w.nx * w.half, Mathf.Min(b.Y != 0f ? b.Y : cg, cg), b.Z + w.nz * w.half,
                w.wide, new Vector3(w.nz, 0f, -w.nx), new Vector3(w.nx, 0f, w.nz), isSide: false, buf, up);
        }

        private static void EmitUpperWindowBand(
            float cx, float baseY, float cz, float wide, Vector3 wRight, Vector3 wOut,
            bool isSide, ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            // Inset >= 22% from both corners (0.56*wide on sides, 0.60*wide on fronts), strictly flush against opaque wall.
            float safeSpan = wide * (isSide ? 0.56f : 0.60f);
            int bays = Math.Clamp((int)MathF.Floor(safeSpan / 2.25f), 2, isSide ? 5 : 4);
            float bayStep = safeSpan / bays;
            float winW = MathF.Min(1.36f, bayStep - 0.52f);
            if (winW < 0.68f) return;

            var stoneCol = new Color(0.70f, 0.68f, 0.63f);
            var frameCol = new Color(0.76f, 0.74f, 0.70f);
            var pierCol = new Color(0.60f, 0.58f, 0.54f);
            var darkGlass = new Color(0.09f, 0.13f, 0.19f);

            // Continuous pale stone horizontal floor-belt stringcourse (y=4.25m) + upper lintel cornice (y=5.74m)
            float beltSpan = MathF.Min(wide * 0.78f, safeSpan + 0.90f);
            AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, beltSpan, 0.16f, 0.22f, 4.25f, 0.15f), stoneCol);
            AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, safeSpan + 0.44f, 0.10f, 0.18f, 5.74f, 0.14f), stoneCol);

            const float ySill = 4.52f, winH = 1.08f, yMid = 5.10f;
            for (int k = 0; k < bays; k++)
            {
                float lat = -safeSpan * 0.5f + (k + 0.5f) * bayStep;
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, winW + 0.26f, 0.11f, 0.24f, ySill, 0.17f, lat), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, winW + 0.28f, 0.12f, 0.20f, ySill + winH + 0.08f, 0.16f, lat), stoneCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, 0.10f, winH + 0.08f, 0.20f, yMid, 0.15f, lat - winW * 0.5f - 0.045f), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, 0.10f, winH + 0.08f, 0.20f, yMid, 0.15f, lat + winW * 0.5f + 0.045f), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, winW - 0.04f, 0.055f, 0.06f, yMid + 0.06f, 0.20f, lat), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, 0.055f, winH - 0.04f, 0.06f, yMid, 0.20f, lat), frameCol);

                if (k + 1 < bays)
                {
                    float pierW = MathF.Max(0.24f, bayStep - winW - 0.24f);
                    AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, pierW, winH + 0.18f, 0.11f, yMid, 0.11f, lat + bayStep * 0.5f), pierCol);
                }

                var paneXf = WallBox(cx, baseY, cz, wRight, wOut, winW - 0.04f, winH - 0.04f, 0.05f, yMid, 0.145f, lat);
                float hBay = Hash2(cx + lat * 1.7f, cz - k * 2.3f);
                if (hBay < 0.35f) { AddInterior(buf, paneXf, darkGlass); continue; } // ~65% selective warm night panes
                up.UpperWin.Add(paneXf);
                float tint = 0.86f + 0.14f * hBay;
                up.UpperWinCol.Add(new Color(tint, tint * 0.92f, tint * 0.76f));
            }
        }

        private static bool IsExcludedUpperUse(int useId) =>
            useId is 2 or 4 or 8 or 9 or 14 or 19 or 20;

        // R33-C3 (05 #9): Dark recessed interior shelving, checkout counter silhouette, interior goods & crisp diagonal
        // pale-sky reflection streaks behind glossy door glazing so doors never read as flat uniform tan rectangles.
        private static void EmitDoorInteriorDepthAndReflections(
            float cx, float gy, float cz, float dw, Vector3 wRight, Vector3 wOut, bool doubleDoor, ShopfrontBuffers buf)
        {
            var darkShelf = new Color(0.16f, 0.14f, 0.13f);
            var darkCounter = new Color(0.22f, 0.18f, 0.15f);
            float span = dw - 0.24f;
            AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, span, 0.34f, 0.04f, 0.72f, 0.145f), darkCounter);
            AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, span * 0.92f, 0.055f, 0.04f, 1.32f, 0.145f), darkShelf);
            AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, span * 0.92f, 0.055f, 0.04f, 1.66f, 0.145f), darkShelf);
            for (int s = -1; s <= 1; s += 2)
                AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, 0.06f, 1.24f, 0.04f, 1.32f, 0.145f, s * span * 0.34f), darkShelf);
            // Small interior product silhouettes on shelves catching subtle backlit rim depth
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.18f, 0.22f, 0.03f, 1.46f, 0.152f, -span * 0.20f), new Color(0.68f, 0.22f, 0.18f));
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.20f, 0.18f, 0.03f, 1.44f, 0.152f, span * 0.16f), new Color(0.22f, 0.44f, 0.62f));
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.22f, 0.18f, 0.03f, 1.78f, 0.152f, -span * 0.06f), new Color(0.76f, 0.62f, 0.26f));

            // Glossy diagonal pale-sky reflection streaks across door glass panes (strictly proud of 0.20m glass face)
            if (doubleDoor)
                for (int s = -1; s <= 1; s += 2)
                    EmitSkyReflectionStreak(cx, gy + 1.46f, cz, wRight, wOut, 0.208f, s * (dw * 0.26f), 0.16f, 0.92f, buf);
            else
                EmitSkyReflectionStreak(cx, gy + 1.50f, cz, wRight, wOut, 0.208f, 0f, 0.18f, 0.88f, buf);
        }

        private static void EmitSkyReflectionStreak(
            float cx, float y, float cz, Vector3 wRight, Vector3 wOut, float outM, float lat, float streakW, float streakLen, ShopfrontBuffers buf)
        {
            var diagUp = (Vector3.Up * 0.82f + wRight * 0.57f).Normalized();
            var diagRight = (wRight * 0.82f - Vector3.Up * 0.57f).Normalized();
            var pos = new Vector3(cx + wOut.X * outM + wRight.X * lat, y, cz + wOut.Z * outM + wRight.Z * lat);
            buf.Glass.Add(new Transform3D(new Basis(diagRight * streakW, diagUp * streakLen, wOut * 0.015f), pos));
            buf.GlassCol.Add(new Color(0.76f, 0.86f, 0.96f, 0.18f));
        }

        // R33-C3 (02 #3 + 05 #9): Calm midtone wood/plaster backing + glossy diagonal sky reflections + 6 completely
        // distinct organic MARKET produce/grocery display profiles (3 left, 3 right) & distinct bakery/deli displays.
        private static void EmitShowcaseWarmBackingAndProduce(
            float cx, float gy, float cz, float wide, Vector3 wRight, Vector3 wOut,
            int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            float doorHalf = arch.DoorWidth * 0.5f + 0.24f;
            float flankW = (wide * 0.5f - 0.28f) - doorHalf;
            if (flankW <= 1.05f) return;

            var midBacking = new Color(0.46f, 0.41f, 0.35f);
            var woodValance = new Color(0.56f, 0.46f, 0.34f);
            for (int s = -1; s <= 1; s += 2)
            {
                float flankCenter = s * (doorHalf + flankW * 0.5f);
                float bayW = flankW - 0.16f, spanW = bayW - 0.18f;
                EmitSkyReflectionStreak(cx, gy + 1.38f, cz, wRight, wOut, 0.446f, flankCenter - bayW * 0.16f, 0.20f, 1.12f, buf);
                EmitSkyReflectionStreak(cx, gy + 1.32f, cz, wRight, wOut, 0.446f, flankCenter + bayW * 0.18f, 0.12f, 0.96f, buf);

                if (wordIdx != 0 && wordIdx != 2 && wordIdx != 6) continue;
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, bayW - 0.12f, 1.36f, 0.03f, 1.35f, 0.115f, flankCenter), midBacking);
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, bayW - 0.14f, 0.05f, 0.20f, 1.99f, 0.22f, flankCenter), woodValance);

                if (wordIdx == 0) EmitMarketSixDistinctBays(cx, gy, cz, wRight, wOut, flankCenter, spanW, s < 0 ? 0 : 3, buf);
                else if (wordIdx == 2) EmitBakeryBrightLoaves(cx, gy, cz, wRight, wOut, flankCenter, spanW, buf);
                else EmitDeliBrightCounter(cx, gy, cz, wRight, wOut, flankCenter, spanW, buf);
            }
        }

        // 6 unmistakable varied MARKET display profiles (Bay 0..5) with protruding dark-wood crate rims & divider slats.
        private static void EmitMarketSixDistinctBays(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float lat, float spanW, int baseBay, ShopfrontBuffers buf)
        {
            float binW = MathF.Min(0.76f, spanW * 0.30f), q = spanW * 0.32f;
            var darkWood = new Color(0.32f, 0.20f, 0.11f);
            float[] standTop = { 1.14f, 1.02f, 1.20f };
            float[] xOffs = { lat - q, lat, lat + q };

            for (int b = 0; b < 3; b++)
            {
                float bx = xOffs[b], topY = standTop[b];
                // Protruding dark-wood crate rim & vertical divider slats framing each distinct bin
                AddTrim(buf, WallBox(cx, gy, cz, r, o, binW + 0.04f, 0.09f, 0.07f, topY - 0.02f, 0.375f, bx), darkWood);
                AddTrim(buf, WallBox(cx, gy, cz, r, o, 0.05f, 0.56f, 0.28f, topY + 0.06f, 0.28f, bx - binW * 0.50f), darkWood.Darkened(0.12f));
                EmitSingleMarketBayProfile(cx, gy, cz, r, o, bx, topY, binW, baseBay + b, darkWood, buf);
            }
        }

        private static void EmitSingleMarketBayProfile(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float bx, float topY, float binW, int bayIdx, Color darkWood, ShopfrontBuffers buf)
        {
            switch (bayIdx)
            {
                case 0: // Bay 1: irregular mound of crimson apples + dark leafy gaps
                    AddInterior(buf, WallBox(cx, gy, cz, r, o, binW * 0.88f, 0.24f, 0.18f, topY + 0.14f, 0.28f, bx), new Color(0.11f, 0.22f, 0.10f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.44f, 0.26f, 0.20f, topY + 0.16f, 0.31f, bx - binW * 0.20f), new Color(0.84f, 0.13f, 0.12f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.36f, 0.20f, 0.18f, topY + 0.12f, 0.32f, bx + binW * 0.24f), new Color(0.68f, 0.10f, 0.10f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.34f, 0.22f, 0.16f, topY + 0.34f, 0.29f, bx - binW * 0.06f), new Color(0.90f, 0.22f, 0.14f));
                    break;
                case 1: // Bay 2: stacked individually outlined colorful grocery/cereal cartons (red/blue/cream + dark border gaps)
                    AddInterior(buf, WallBox(cx, gy, cz, r, o, binW * 0.90f, 0.48f, 0.18f, topY + 0.26f, 0.28f, bx), new Color(0.12f, 0.11f, 0.11f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.25f, 0.42f, 0.16f, topY + 0.23f, 0.31f, bx - binW * 0.30f), new Color(0.84f, 0.18f, 0.16f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.26f, 0.50f, 0.16f, topY + 0.27f, 0.31f, bx), new Color(0.18f, 0.38f, 0.78f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.25f, 0.36f, 0.16f, topY + 0.20f, 0.31f, bx + binW * 0.30f), new Color(0.92f, 0.86f, 0.68f));
                    break;
                case 2: // Bay 3: partly depleted half-empty tilted wooden crate showing interior rim & 2 leftover melons
                    var tiltUp = (Vector3.Up * 0.92f + o * 0.39f).Normalized();
                    var tiltOut = (o * 0.92f - Vector3.Up * 0.39f).Normalized();
                    var crC = new Vector3(cx + o.X * 0.30f + r.X * bx, gy + topY + 0.18f, cz + o.Z * 0.30f + r.Z * bx);
                    AddTrim(buf, new Transform3D(new Basis(r * (binW * 0.92f), tiltUp * 0.32f, tiltOut * 0.24f), crC), darkWood);
                    AddInterior(buf, new Transform3D(new Basis(r * (binW * 0.78f), tiltUp * 0.26f, tiltOut * 0.22f), crC + tiltOut * 0.04f), new Color(0.16f, 0.11f, 0.07f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, 0.20f, 0.20f, 0.18f, topY + 0.14f, 0.32f, bx - binW * 0.18f), new Color(0.20f, 0.44f, 0.18f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, 0.18f, 0.17f, 0.17f, topY + 0.13f, 0.33f, bx + binW * 0.08f), new Color(0.28f, 0.54f, 0.20f));
                    break;
                case 3: // Bay 4: asymmetrical leafy green cabbages + golden squash
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.44f, 0.26f, 0.20f, topY + 0.15f, 0.31f, bx - binW * 0.22f), new Color(0.18f, 0.56f, 0.18f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.34f, 0.22f, 0.18f, topY + 0.32f, 0.29f, bx - binW * 0.16f), new Color(0.28f, 0.68f, 0.24f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.36f, 0.34f, 0.18f, topY + 0.21f, 0.31f, bx + binW * 0.22f), new Color(0.92f, 0.66f, 0.14f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.26f, 0.24f, 0.16f, topY + 0.40f, 0.29f, bx + binW * 0.18f), new Color(0.86f, 0.52f, 0.10f));
                    break;
                case 4: // Bay 5: uneven pile of bright citrus oranges & pale yellow lemons
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.50f, 0.30f, 0.20f, topY + 0.18f, 0.31f, bx - binW * 0.16f), new Color(0.96f, 0.48f, 0.08f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.34f, 0.22f, 0.16f, topY + 0.38f, 0.29f, bx - binW * 0.22f), new Color(0.94f, 0.58f, 0.10f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.42f, 0.22f, 0.18f, topY + 0.14f, 0.32f, bx + binW * 0.22f), new Color(0.95f, 0.86f, 0.18f));
                    AddTrim(buf, WallBox(cx, gy, cz, r, o, 0.04f, 0.28f, 0.22f, topY + 0.16f, 0.30f, bx + binW * 0.04f), darkWood);
                    break;
                default: // Bay 6: slumped burlap potato/onion sacks + golden woven bread basket
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.42f, 0.40f, 0.20f, topY + 0.22f, 0.30f, bx - binW * 0.22f), new Color(0.68f, 0.58f, 0.40f));
                    AddTrim(buf, WallBox(cx, gy, cz, r, o, binW * 0.26f, 0.07f, 0.18f, topY + 0.42f, 0.30f, bx - binW * 0.22f), darkWood);
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.32f, 0.28f, 0.18f, topY + 0.16f, 0.32f, bx + binW * 0.02f), new Color(0.58f, 0.48f, 0.32f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.40f, 0.20f, 0.20f, topY + 0.14f, 0.31f, bx + binW * 0.24f), new Color(0.84f, 0.64f, 0.28f));
                    AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.30f, 0.18f, 0.16f, topY + 0.29f, 0.30f, bx + binW * 0.24f), new Color(0.78f, 0.46f, 0.18f));
                    break;
            }
        }

        private static void EmitBakeryBrightLoaves(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, ShopfrontBuffers buf)
        {
            var golden = new Color(0.92f, 0.66f, 0.22f);
            var frosting = new Color(0.96f, 0.88f, 0.68f);
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.46f, 0.22f, 0.20f, 1.20f, 0.30f, lat), frosting);
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.30f, 0.22f, 0.18f, 1.44f, 0.29f, lat), golden);
            for (int s = -1; s <= 1; s += 2)
                AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.32f, 0.20f, 0.20f, 1.00f, 0.31f, lat + s * spanW * 0.34f), golden);
        }

        private static void EmitDeliBrightCounter(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, ShopfrontBuffers buf)
        {
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.46f, 0.26f, 0.20f, 1.22f, 0.30f, lat), new Color(0.95f, 0.78f, 0.18f));
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.34f, 0.24f, 0.18f, 1.48f, 0.29f, lat), new Color(0.96f, 0.86f, 0.30f));
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.20f, 0.64f, 0.16f, 1.58f, 0.30f, lat - spanW * 0.32f), new Color(0.84f, 0.18f, 0.14f));
        }

        private static void AddUpperTrim(UpperAndShowcaseBuffers up, Transform3D xf, Color col) { up.UpperTrim.Add(xf); up.UpperTrimCol.Add(col); }
        private static void AddShowcaseBack(UpperAndShowcaseBuffers up, Transform3D xf, Color col) { up.ShowcaseBack.Add(xf); up.ShowcaseBackCol.Add(col); }

        // Buckets upper-storey pools into 180m centroid-anchored chunks sharing one material (reclaiming ~250 draw calls
        // vs 64m chunks while keeping VisibilityRangeEnd=260m well inside KitRadiusM=700m).
        private StandardMaterial3D AddChunkedColoredPool(
            string name, List<Transform3D> xforms, List<Color> cols,
            float emissionE, Color emission, float rough, float metal, float visibleM)
        {
            var mat = new StandardMaterial3D
            {
                AlbedoColor = Colors.White, Roughness = rough, Metallic = metal, VertexColorUseAsAlbedo = true,
                EmissionEnabled = true, Emission = emission, EmissionEnergyMultiplier = emissionE,
            };
            var box = new BoxMesh { Size = Vector3.One, Material = mat };
            var buckets = new Dictionary<long, List<int>>(16);
            for (int i = 0; i < xforms.Count; i++)
            {
                var p = xforms[i].Origin;
                long key = ((long)(int)MathF.Floor(p.X / 180f) << 32) ^ (uint)(int)MathF.Floor(p.Z / 180f);
                if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<int>(32);
                list.Add(i);
            }
            int chunkIdx = 0;
            foreach (var list in buckets.Values)
            {
                var centroid = Vector3.Zero;
                for (int j = 0; j < list.Count; j++) centroid += xforms[list[j]].Origin;
                centroid /= list.Count;
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = box, InstanceCount = list.Count };
                for (int j = 0; j < list.Count; j++)
                {
                    int idx = list[j];
                    var xf = xforms[idx];
                    mm.SetInstanceTransform(j, new Transform3D(xf.Basis, xf.Origin - centroid));
                    mm.SetInstanceColor(j, cols[idx].SrgbToLinear());
                }
                _root.AddChild(new MultiMeshInstance3D
                {
                    Name = $"{name}_{chunkIdx++}",
                    Position = centroid,
                    Multimesh = mm,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    VisibilityRangeEnd = visibleM,
                    VisibilityRangeEndMargin = 20f,
                    VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                });
            }
            return mat;
        }
    }
}
