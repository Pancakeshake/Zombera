// GodotStreetscapeDresser.Shopfronts.Upper.cs — R31-C3 strictly grounded upper-storey commercial window bays
// (1 compact row at y=4.60..5.82m on tall Tier-1/2 named storefronts only, zero floating over Tier-0/roads),
// night-spill architectural trim (ShopUpperTrim) for 08 #16, and warm-lit MARKET/BAKERY/DELI showcase backing
// + brightened produce bins (ShopShowcaseBacking) for 02 #4.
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
            public readonly List<Transform3D> UpperWin = new(192);
            public readonly List<Color> UpperWinCol = new(192);
            public readonly List<Transform3D> UpperTrim = new(512);
            public readonly List<Color> UpperTrimCol = new(512);
            public readonly List<Transform3D> ShowcaseBack = new(256);
            public readonly List<Color> ShowcaseBackCol = new(256);
        }

        // Mirrors BuildingKitAssigner's commercial 3-tier height stepping (0=1-storey 4.0-5.4m, 1=2-storey 7.4-10.8m,
        // 2=3-storey 11.4-17.5m) so EmitUpperStoreyWindowBays NEVER places windows on 1-storey Tier-0 buildings.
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

        // R31-C3 (07 #14 + 08 #16): Strictly gated 1-row upper-storey window bay ONLY on tall Tier-1/2 named
        // commercial storefronts (useId != 0, b.Height >= 8.2m, non-recessed, non-carpark, safeHalfW = 0.30*wide).
        private void TryEmitGroundedUpperWindowRow(
            WorldSimBuildingMeta b, int heightTier, float cx, float baseY, float cz,
            float wide, Vector3 wRight, Vector3 wOut, ShopfrontBuffers buf, UpperAndShowcaseBuffers up)
        {
            if (b.Height < 8.2f || wide < 6.4f) return;
            if (heightTier < 1 && b.Height < BuildingKitMatcher.TowerMinH) return;
            if (ReferenceEquals(b, _carparkBuilding)) return;

            int useId = BuildingKitMatcher.UseIdOf(b.Use);
            if (useId == 0 || IsExcludedUpperUse(useId)) return;
            if (BuildingKitAssigner.ComputeCommercialForecourtSetback(
                    b.X, b.Z, b.Width, b.Depth, b.YawRad, 1, useId, _scene, out _, out _, out _)) return;

            // Strictly centered inside middle 60% (safeHalfW = 0.30 * wide) so windows stay well inside narrowest WidthMod & corner cutouts.
            float safeSpan = wide * 0.60f;
            int bays = Math.Clamp((int)MathF.Floor(safeSpan / 2.25f), 2, 4);
            float bayStep = safeSpan / bays;
            float winW = MathF.Min(1.24f, bayStep - 0.56f);
            if (winW < 0.68f) return;

            var stoneCol = new Color(0.68f, 0.66f, 0.62f);
            var frameCol = new Color(0.76f, 0.74f, 0.70f);
            var pierCol = new Color(0.62f, 0.60f, 0.56f);
            var darkGlass = new Color(0.10f, 0.13f, 0.18f);

            // Horizontal stone stringcourse & upper wall reveal band catching subtle night window spill (y=4.46..5.86m, well below roof!)
            AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, safeSpan + 0.44f, 0.14f, 0.18f, 4.46f, 0.14f), stoneCol);
            AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, safeSpan + 0.38f, 0.10f, 0.16f, 5.86f, 0.13f), stoneCol);

            const float ySill = 4.60f, winH = 1.12f, yMid = 5.18f;
            for (int k = 0; k < bays; k++)
            {
                float lat = -safeSpan * 0.5f + (k + 0.5f) * bayStep;
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, winW + 0.22f, 0.10f, 0.20f, ySill, 0.16f, lat), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, winW + 0.24f, 0.11f, 0.18f, ySill + winH + 0.08f, 0.15f, lat), stoneCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, 0.09f, winH + 0.06f, 0.16f, yMid, 0.14f, lat - winW * 0.5f - 0.04f), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, 0.09f, winH + 0.06f, 0.16f, yMid, 0.14f, lat + winW * 0.5f + 0.04f), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, winW - 0.04f, 0.05f, 0.06f, yMid + 0.04f, 0.19f, lat), frameCol);
                AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, 0.05f, winH - 0.04f, 0.06f, yMid, 0.19f, lat), frameCol);

                // Subtle vertical wall pier reveal between bays so right-hand night facade stays coherent between lit windows
                if (k + 1 < bays)
                {
                    float pierW = MathF.Max(0.24f, bayStep - winW - 0.22f);
                    AddUpperTrim(up, WallBox(cx, baseY, cz, wRight, wOut, pierW, winH + 0.16f, 0.10f, yMid, 0.11f, lat + bayStep * 0.5f), pierCol);
                }

                var paneXf = WallBox(cx, baseY, cz, wRight, wOut, winW - 0.04f, winH - 0.04f, 0.05f, yMid, 0.14f, lat);
                float hBay = Hash2(cx + lat * 1.7f, cz - k * 2.3f);
                if (hBay < 0.22f) { AddInterior(buf, paneXf, darkGlass); continue; }
                up.UpperWin.Add(paneXf);
                float tint = 0.86f + 0.14f * hBay;
                up.UpperWinCol.Add(new Color(tint, tint * 0.92f, tint * 0.76f));
            }
        }

        private static bool IsExcludedUpperUse(int useId) =>
            useId is 2 or 4 or 8 or 9 or 14 or 19 or 20; // warehouse, servo, church, fire station, substation, park, water tower

        // R31-C3 (02 #4): Warm-lit cream interior backing + brightened produce/bakery/deli display accents inside
        // recessed MARKET, BAKERY & DELI windows so awning shadow never crushes display bays to near-black.
        private static void EmitShowcaseWarmBackingAndProduce(
            float cx, float gy, float cz, float wide, Vector3 wRight, Vector3 wOut,
            int wordIdx, in ShopArchetype arch, UpperAndShowcaseBuffers up)
        {
            if (wordIdx != 0 && wordIdx != 2 && wordIdx != 6) return;
            float doorHalf = arch.DoorWidth * 0.5f + 0.24f;
            float flankW = (wide * 0.5f - 0.28f) - doorHalf;
            if (flankW <= 1.05f) return;

            var warmCream = new Color(0.82f, 0.78f, 0.70f);
            var soffitCol = new Color(0.94f, 0.89f, 0.76f);
            for (int s = -1; s <= 1; s += 2)
            {
                float flankCenter = s * (doorHalf + flankW * 0.5f);
                float bayW = flankW - 0.16f;
                float spanW = bayW - 0.18f;
                // Warm cream interior backing cleanly ahead of dark RecessCol (0.085m) and behind wooden stands (0.22m)
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, bayW - 0.12f, 1.36f, 0.03f, 1.35f, 0.115f, flankCenter), warmCream);
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, bayW - 0.14f, 0.05f, 0.22f, 1.99f, 0.23f, flankCenter), soffitCol);

                if (wordIdx == 0) EmitMarketBrightProduceBins(cx, gy, cz, wRight, wOut, flankCenter, spanW, up);
                else if (wordIdx == 2) EmitBakeryBrightLoaves(cx, gy, cz, wRight, wOut, flankCenter, spanW, up);
                else EmitDeliBrightCounter(cx, gy, cz, wRight, wOut, flankCenter, spanW, up);
            }
        }

        private static void EmitMarketBrightProduceBins(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, UpperAndShowcaseBuffers up)
        {
            float binW = MathF.Min(0.76f, spanW * 0.30f), q = spanW * 0.32f;
            var oakBright = new Color(0.68f, 0.48f, 0.26f);
            Color[] primary = { new(0.86f, 0.18f, 0.15f), new(0.96f, 0.54f, 0.12f), new(0.28f, 0.64f, 0.22f) };
            Color[] accent = { new(0.94f, 0.30f, 0.18f), new(0.98f, 0.74f, 0.18f), new(0.42f, 0.74f, 0.28f) };
            float[] standTop = { 1.14f, 1.02f, 1.20f };
            float[] xOffs = { lat - q, lat, lat + q };

            for (int b = 0; b < 3; b++)
            {
                float bx = xOffs[b], topY = standTop[b];
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, binW, 0.07f, 0.05f, topY - 0.03f, 0.37f, bx), oakBright);
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, binW * 0.44f, 0.22f, 0.16f, topY + 0.12f, 0.30f, bx - binW * 0.22f), primary[b]);
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, binW * 0.42f, 0.25f, 0.16f, topY + 0.14f, 0.31f, bx + binW * 0.20f), accent[b]);
            }
        }

        private static void EmitBakeryBrightLoaves(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, UpperAndShowcaseBuffers up)
        {
            var golden = new Color(0.92f, 0.68f, 0.26f);
            var frosting = new Color(0.96f, 0.90f, 0.74f);
            AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.44f, 0.18f, 0.18f, 1.16f, 0.30f, lat), frosting);
            AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.28f, 0.18f, 0.16f, 1.37f, 0.30f, lat), golden);
            for (int s = -1; s <= 1; s += 2)
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, 0.28f, 0.16f, 0.18f, 0.94f, 0.31f, lat + s * spanW * 0.34f), golden);
        }

        private static void EmitDeliBrightCounter(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, UpperAndShowcaseBuffers up)
        {
            AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, 0.42f, 0.24f, 0.18f, 1.20f, 0.30f, lat), new Color(0.96f, 0.80f, 0.22f));
            AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, 0.30f, 0.20f, 0.16f, 1.44f, 0.30f, lat), new Color(0.98f, 0.88f, 0.36f));
            AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, 0.18f, 0.60f, 0.14f, 1.56f, 0.30f, lat - spanW * 0.32f), new Color(0.84f, 0.22f, 0.18f));
        }

        private static void AddUpperTrim(UpperAndShowcaseBuffers up, Transform3D xf, Color col) { up.UpperTrim.Add(xf); up.UpperTrimCol.Add(col); }
        private static void AddShowcaseBack(UpperAndShowcaseBuffers up, Transform3D xf, Color col) { up.ShowcaseBack.Add(xf); up.ShowcaseBackCol.Add(col); }

        // Buckets upper-storey pools into 64m centroid-anchored chunks sharing one material so Godot's
        // VisibilityRangeEnd (260m, well inside KitRadiusM=700m) culls cleanly per neighbourhood without
        // ever hiding town-core storefronts at (3637, 6143) or drawing windows without supporting walls.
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
            var buckets = new Dictionary<long, List<int>>(32);
            for (int i = 0; i < xforms.Count; i++)
            {
                var p = xforms[i].Origin;
                long key = ((long)(int)MathF.Floor(p.X / 64f) << 32) ^ (uint)(int)MathF.Floor(p.Z / 64f);
                if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<int>(16);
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
