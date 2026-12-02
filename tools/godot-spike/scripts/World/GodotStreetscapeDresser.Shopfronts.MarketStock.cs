// GodotStreetscapeDresser.Shopfronts.MarketStock.cs — R34-C3 true 3D round & cylindrical MARKET window stock
// (1 batched SphereMesh pool ShopMarketRoundProduce + 1 batched CylinderMesh pool ShopMarketBottles = 2 draw
// calls city-wide), staggered foreground/midground depth inside dark-wood crate rims, glossy diagonal sky
// reflections, door interior shelving depth, and bakery/deli showcase stock.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private sealed class MarketStockBuffers
        {
            public readonly List<Transform3D> Spheres = new(2048);
            public readonly List<Color> SphereCols = new(2048);
            public readonly List<Transform3D> Cylinders = new(1024);
            public readonly List<Color> CylinderCols = new(1024);
        }

        private void FlushMarketStockPools(MarketStockBuffers stock)
        {
            if (stock.Spheres.Count > 0)
            {
                var mat = new StandardMaterial3D { AlbedoColor = Colors.White, Roughness = 0.46f, Metallic = 0.04f, VertexColorUseAsAlbedo = true };
                var mesh = new SphereMesh { Radius = 0.5f, Height = 1.0f, RadialSegments = 7, Rings = 4, Material = mat };
                AddCustomMeshColoredPool("ShopMarketRoundProduce", mesh, stock.Spheres, stock.SphereCols);
            }
            if (stock.Cylinders.Count > 0)
            {
                var mat = new StandardMaterial3D { AlbedoColor = Colors.White, Roughness = 0.22f, Metallic = 0.18f, VertexColorUseAsAlbedo = true };
                var mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1.0f, RadialSegments = 7, Rings = 1, Material = mat };
                AddCustomMeshColoredPool("ShopMarketBottles", mesh, stock.Cylinders, stock.CylinderCols);
            }
        }

        private void AddCustomMeshColoredPool(string name, Mesh mesh, List<Transform3D> xforms, List<Color> cols)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = xforms.Count };
            for (int i = 0; i < xforms.Count; i++) { mm.SetInstanceTransform(i, xforms[i]); mm.SetInstanceColor(i, cols[i].SrgbToLinear()); }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        // Dark recessed interior shelving, checkout counter silhouette, interior goods & subtle diagonal sky reflection
        // streaks behind glossy door glazing so doors never read as flat uniform tan rectangles.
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
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.18f, 0.22f, 0.03f, 1.46f, 0.152f, -span * 0.20f), new Color(0.68f, 0.22f, 0.18f));
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.20f, 0.18f, 0.03f, 1.44f, 0.152f, span * 0.16f), new Color(0.22f, 0.44f, 0.62f));
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.22f, 0.18f, 0.03f, 1.78f, 0.152f, -span * 0.06f), new Color(0.76f, 0.62f, 0.26f));

            if (doubleDoor)
                for (int s = -1; s <= 1; s += 2)
                    EmitSkyReflectionStreak(cx, gy + 1.46f, cz, wRight, wOut, 0.208f, s * (dw * 0.26f), 0.15f, 0.90f, buf);
            else
                EmitSkyReflectionStreak(cx, gy + 1.50f, cz, wRight, wOut, 0.208f, 0f, 0.17f, 0.86f, buf);
        }

        private static void EmitSkyReflectionStreak(
            float cx, float y, float cz, Vector3 wRight, Vector3 wOut, float outM, float lat, float streakW, float streakLen, ShopfrontBuffers buf)
        {
            var diagUp = (Vector3.Up * 0.82f + wRight * 0.57f).Normalized();
            var diagRight = (wRight * 0.82f - Vector3.Up * 0.57f).Normalized();
            var pos = new Vector3(cx + wOut.X * outM + wRight.X * lat, y, cz + wOut.Z * outM + wRight.Z * lat);
            buf.Glass.Add(new Transform3D(new Basis(diagRight * streakW, diagUp * streakLen, wOut * 0.015f), pos));
            buf.GlassCol.Add(new Color(0.78f, 0.87f, 0.96f, 0.14f));
        }

        // 3-layer showcase depth: restrained translucent specular glass (0.42..0.446m) -> staggered 3D spheres, bottles,
        // cans, sacks & outlined cartons (0.25..0.35m) -> warm midtone wood/plaster backing (0.115m).
        private static void EmitShowcaseWarmBackingAndProduce(
            float cx, float gy, float cz, float wide, Vector3 wRight, Vector3 wOut,
            int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf, UpperAndShowcaseBuffers up, MarketStockBuffers stock)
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
                EmitSkyReflectionStreak(cx, gy + 1.38f, cz, wRight, wOut, 0.446f, flankCenter - bayW * 0.16f, 0.18f, 1.10f, buf);
                EmitSkyReflectionStreak(cx, gy + 1.32f, cz, wRight, wOut, 0.446f, flankCenter + bayW * 0.18f, 0.11f, 0.94f, buf);

                if (wordIdx != 0 && wordIdx != 2 && wordIdx != 6) continue;
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, bayW - 0.12f, 1.36f, 0.03f, 1.35f, 0.115f, flankCenter), midBacking);
                AddShowcaseBack(up, WallBox(cx, gy, cz, wRight, wOut, bayW - 0.14f, 0.05f, 0.20f, 1.99f, 0.22f, flankCenter), woodValance);

                if (wordIdx == 0) EmitMarketSixDistinctBays(cx, gy, cz, wRight, wOut, flankCenter, spanW, s < 0 ? 0 : 3, buf, stock);
                else if (wordIdx == 2) EmitBakeryBrightLoaves(cx, gy, cz, wRight, wOut, flankCenter, spanW, buf, stock);
                else EmitDeliBrightCounter(cx, gy, cz, wRight, wOut, flankCenter, spanW, buf, stock);
            }
        }

        // 6 distinct organic MARKET display profiles (Bay 0..5) using loose 3D spheres, bottles, cans, sacks & outlined cartons.
        private static void EmitMarketSixDistinctBays(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float lat, float spanW, int baseBay, ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            float binW = MathF.Min(0.76f, spanW * 0.30f), q = spanW * 0.32f;
            var darkWood = new Color(0.32f, 0.20f, 0.11f);
            float[] standTop = { 1.14f, 1.02f, 1.20f };
            float[] xOffs = { lat - q, lat, lat + q };

            for (int b = 0; b < 3; b++)
            {
                float bx = xOffs[b], topY = standTop[b];
                AddTrim(buf, WallBox(cx, gy, cz, r, o, binW + 0.04f, 0.07f, 0.05f, topY - 0.02f, 0.378f, bx), darkWood);
                AddTrim(buf, WallBox(cx, gy, cz, r, o, 0.05f, 0.56f, 0.28f, topY + 0.06f, 0.28f, bx - binW * 0.50f), darkWood.Darkened(0.12f));
                EmitOpenLowerStandAndTiltedCrate(cx, gy, cz, r, o, bx, topY, binW, baseBay + b, buf, stock);
                EmitSingleMarketBayStock(cx, gy, cz, r, o, bx, topY, binW, baseBay + b, darkWood, buf, stock);
            }
        }

        // R36-A2 (02 #5): Opens a crisp dark-shadowed storage bay between upper & lower shelves, exposes slender upright
        // corner legs, and stages an angled (~25 deg) shallow slatted light-pine produce crate overflowing with vivid 3D
        // fruits & bottles/jars cleanly behind the 0.405m window glass (0 extra draw calls).
        private static void EmitOpenLowerStandAndTiltedCrate(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float bx, float topY, float binW, int bayIdx,
            ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            float baseY = 0.67f, shelfH = topY - baseY;
            if (shelfH < 0.30f) return;
            var legOak = new Color(0.62f, 0.44f, 0.25f);
            var pineRim = new Color(0.76f, 0.60f, 0.38f);
            var shadowVoid = new Color(0.06f, 0.05f, 0.04f);

            // Deep-shadowed horizontal gap masking old solid front box (0.35m) & plank (0.38m) + slender corner legs & shelf rails
            AddInterior(buf, WallBox(cx, gy, cz, r, o, binW - 0.06f, shelfH - 0.09f, 0.022f, baseY + shelfH * 0.50f, 0.373f, bx), shadowVoid);
            AddTrim(buf, WallBox(cx, gy, cz, r, o, binW + 0.02f, 0.044f, 0.024f, baseY + 0.024f, 0.390f, bx), legOak.Darkened(0.08f));
            for (int s = -1; s <= 1; s += 2)
                AddTrim(buf, WallBox(cx, gy, cz, r, o, 0.042f, shelfH, 0.024f, baseY + shelfH * 0.50f, 0.390f, bx + s * (binW * 0.46f)), legOak);

            // Angled shallow slatted wooden produce crate (~25 deg tilted toward street glass) resting across lower shelf
            bool isFarRight = bayIdx == 5;
            float crW = binW * (isFarRight ? 0.72f : 0.68f);
            float crH = MathF.Min(0.24f, shelfH - 0.16f);
            float crLat = bx + (isFarRight ? -binW * 0.08f : 0f);
            float crY = baseY + 0.08f + crH * 0.50f;
            var tiltUp = (Vector3.Up * 0.906f + o * 0.423f).Normalized();
            var tiltOut = (o * 0.906f - Vector3.Up * 0.423f).Normalized();
            var crPos = new Vector3(cx + o.X * 0.390f + r.X * crLat, gy + crY, cz + o.Z * 0.390f + r.Z * crLat);
            // Open lighter-wood slatted crate rim (bottom lip, mid slat, side cheeks with crisp dark shadow gaps)
            AddLit(buf, new Transform3D(new Basis(r * crW, tiltUp * 0.032f, tiltOut * 0.022f), crPos - tiltUp * (crH * 0.44f)), pineRim);
            AddLit(buf, new Transform3D(new Basis(r * crW, tiltUp * 0.028f, tiltOut * 0.022f), crPos - tiltUp * (crH * 0.06f)), pineRim.Darkened(0.08f));
            for (int s = -1; s <= 1; s += 2)
                AddLit(buf, new Transform3D(new Basis(r * 0.028f, tiltUp * crH, tiltOut * 0.022f), crPos + r * (s * (crW * 0.48f))), pineRim);

            // Vivid 3D round fruits peeking above the tilted lower crate rim (strictly <= 0.404m, behind 0.405m glass!)
            Color fruitA = (bayIdx % 3) == 0 ? new(0.88f, 0.14f, 0.12f) : (bayIdx % 3) == 1 ? new(0.96f, 0.50f, 0.08f) : new(0.22f, 0.66f, 0.20f);
            Color fruitB = isFarRight ? new(0.96f, 0.86f, 0.14f) : new(0.96f, 0.48f, 0.08f);
            float rowY = crY + crH * 0.34f;
            for (int f = 0; f < 4; f++)
            {
                float fx = crLat + (-0.33f + f * 0.22f) * crW;
                AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.11f, 0.105f, 0.032f, rowY + (f & 1) * 0.025f, 0.388f, fx), (f & 1) == 0 ? fruitA : fruitB);
            }
            if (!isFarRight && bayIdx != 3) return;
            // Shiny glass bottle / preserve jar tucked beside the tilted crate in the shadowed lower bay
            float jarLat = bx + binW * 0.35f;
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.085f, 0.19f, 0.032f, baseY + 0.14f, 0.388f, jarLat), isFarRight ? new Color(0.16f, 0.56f, 0.22f) : new Color(0.82f, 0.18f, 0.14f));
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.070f, 0.035f, 0.028f, baseY + 0.25f, 0.388f, jarLat), new Color(0.90f, 0.84f, 0.32f));
        }

        private static void EmitSingleMarketBayStock(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float bx, float topY, float binW, int bayIdx,
            Color darkWood, ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            switch (bayIdx)
            {
                case 0: EmitAppleMoundBay(cx, gy, cz, r, o, bx, topY, binW, buf, stock); break;
                case 1: EmitBottlesAndCartonsBay(cx, gy, cz, r, o, bx, topY, binW, buf, stock); break;
                case 2: EmitDepletedMelonCrateBay(cx, gy, cz, r, o, bx, topY, binW, darkWood, buf, stock); break;
                case 3: EmitCabbageAndSquashBay(cx, gy, cz, r, o, bx, topY, binW, stock); break;
                case 4: EmitCitrusAndLemonsBay(cx, gy, cz, r, o, bx, topY, binW, darkWood, buf, stock); break;
                default: EmitOpenCartonAndJarBay(cx, gy, cz, r, o, bx, topY, binW, buf, stock); break;
            }
        }

        // Bay 1: Loose round crimson apples heaped irregularly at staggered midground/foreground depths over dark leafy bed.
        private static void EmitAppleMoundBay(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float bx, float topY, float binW, ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            AddInterior(buf, WallBox(cx, gy, cz, r, o, binW * 0.86f, 0.14f, 0.20f, topY + 0.08f, 0.29f, bx), new Color(0.11f, 0.22f, 0.10f));
            Color[] reds = { new(0.86f, 0.13f, 0.12f), new(0.72f, 0.09f, 0.10f), new(0.92f, 0.22f, 0.14f) };
            float[] dx = { -0.28f, -0.10f, 0.12f, 0.28f, -0.20f, 0.02f, 0.20f, -0.08f };
            float[] dy = { 0.14f, 0.16f, 0.15f, 0.12f, 0.26f, 0.29f, 0.23f, 0.37f };
            float[] dm = { 0.34f, 0.28f, 0.34f, 0.29f, 0.31f, 0.27f, 0.32f, 0.29f };
            for (int i = 0; i < dx.Length; i++)
                AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.14f, 0.13f, 0.14f, topY + dy[i], dm[i], bx + dx[i] * binW), reds[i % 3]);
            // 02 #4: break the round-apple mound with elongated cucumbers & a boxy packaged carton so the crate
            // reads as mixed market produce at varied angles/depths, not a heap of billiard balls (0 extra draw calls).
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.30f, 0.09f, 0.10f, topY + 0.10f, 0.30f, bx - binW * 0.08f), new Color(0.22f, 0.52f, 0.16f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.26f, 0.09f, 0.10f, topY + 0.11f, 0.27f, bx + binW * 0.18f), new Color(0.30f, 0.58f, 0.22f));
            AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.34f, 0.18f, 0.12f, topY + 0.30f, 0.23f, bx + binW * 0.22f), new Color(0.80f, 0.74f, 0.54f));
        }

        // Bay 2: Glass bottles with narrow necks & foil caps in front of individually outlined colorful grocery cartons.
        private static void EmitBottlesAndCartonsBay(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float bx, float topY, float binW, ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            AddInterior(buf, WallBox(cx, gy, cz, r, o, binW * 0.88f, 0.44f, 0.12f, topY + 0.24f, 0.24f, bx), new Color(0.12f, 0.11f, 0.11f));
            AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.24f, 0.40f, 0.12f, topY + 0.22f, 0.26f, bx - binW * 0.28f), new Color(0.84f, 0.18f, 0.16f));
            AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.25f, 0.46f, 0.12f, topY + 0.25f, 0.26f, bx), new Color(0.18f, 0.38f, 0.78f));
            AddLit(buf, WallBox(cx, gy, cz, r, o, binW * 0.24f, 0.34f, 0.12f, topY + 0.19f, 0.26f, bx + binW * 0.28f), new Color(0.92f, 0.86f, 0.68f));
            Color[] glass = { new(0.16f, 0.42f, 0.20f), new(0.68f, 0.34f, 0.10f), new(0.62f, 0.14f, 0.14f), new(0.18f, 0.38f, 0.56f) };
            for (int i = 0; i < 4; i++)
            {
                float lat = bx + (-0.30f + i * 0.20f) * binW;
                EmitGlassBottle(cx, gy, cz, r, o, topY, 0.34f - (i & 1) * 0.025f, lat, glass[i], stock);
            }
        }

        // Bay 3: Partly depleted half-empty tilted wooden crate with 2 round green melons + 2 cylindrical soup cans.
        private static void EmitDepletedMelonCrateBay(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float bx, float topY, float binW, Color darkWood, ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            var tiltUp = (Vector3.Up * 0.92f + o * 0.39f).Normalized();
            var tiltOut = (o * 0.92f - Vector3.Up * 0.39f).Normalized();
            var crC = new Vector3(cx + o.X * 0.29f + r.X * bx, gy + topY + 0.16f, cz + o.Z * 0.29f + r.Z * bx);
            AddTrim(buf, new Transform3D(new Basis(r * (binW * 0.92f), tiltUp * 0.30f, tiltOut * 0.24f), crC), darkWood);
            AddInterior(buf, new Transform3D(new Basis(r * (binW * 0.78f), tiltUp * 0.24f, tiltOut * 0.22f), crC + tiltOut * 0.04f), new Color(0.16f, 0.11f, 0.07f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.24f, 0.19f, 0.20f, topY + 0.15f, 0.33f, bx - binW * 0.18f), new Color(0.18f, 0.44f, 0.16f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.20f, 0.18f, 0.18f, topY + 0.14f, 0.31f, bx + binW * 0.06f), new Color(0.28f, 0.56f, 0.20f));
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.10f, 0.15f, 0.10f, topY + 0.12f, 0.35f, bx + binW * 0.28f), new Color(0.84f, 0.18f, 0.16f));
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.10f, 0.15f, 0.10f, topY + 0.27f, 0.34f, bx + binW * 0.26f), new Color(0.92f, 0.88f, 0.74f));
        }

        // Bay 4: Asymmetrical round leafy-green cabbages + elongated golden squash.
        private static void EmitCabbageAndSquashBay(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float bx, float topY, float binW, MarketStockBuffers stock)
        {
            var cabA = new Color(0.16f, 0.56f, 0.18f); var cabB = new Color(0.28f, 0.68f, 0.24f);
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.22f, 0.20f, 0.20f, topY + 0.13f, 0.33f, bx - binW * 0.24f), cabA);
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.20f, 0.19f, 0.19f, topY + 0.14f, 0.28f, bx - binW * 0.04f), cabB);
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.19f, 0.18f, 0.18f, topY + 0.29f, 0.30f, bx - binW * 0.16f), cabB);
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.15f, 0.28f, 0.15f, topY + 0.18f, 0.32f, bx + binW * 0.16f), new Color(0.94f, 0.64f, 0.12f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.14f, 0.24f, 0.14f, topY + 0.16f, 0.27f, bx + binW * 0.30f), new Color(0.86f, 0.48f, 0.08f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.14f, 0.24f, 0.14f, topY + 0.34f, 0.29f, bx + binW * 0.22f), new Color(0.95f, 0.74f, 0.16f));
        }

        // Bay 5: Uneven heaped round bright-orange citrus & oval pale-yellow lemons separated by dark wood slat.
        private static void EmitCitrusAndLemonsBay(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float bx, float topY, float binW, Color darkWood, ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            AddTrim(buf, WallBox(cx, gy, cz, r, o, 0.04f, 0.26f, 0.22f, topY + 0.14f, 0.30f, bx + binW * 0.05f), darkWood);
            var orgA = new Color(0.96f, 0.48f, 0.08f); var orgB = new Color(0.94f, 0.58f, 0.10f);
            float[] ox = { -0.28f, -0.14f, -0.04f, -0.22f, -0.10f, -0.18f };
            float[] oy = { 0.13f, 0.14f, 0.12f, 0.24f, 0.25f, 0.35f };
            for (int i = 0; i < ox.Length; i++)
                AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.13f, 0.13f, 0.13f, topY + oy[i], 0.33f - (i & 1) * 0.04f, bx + ox[i] * binW), (i & 1) == 0 ? orgA : orgB);
            var lem = new Color(0.96f, 0.88f, 0.18f);
            float[] lx = { 0.16f, 0.28f, 0.20f, 0.30f };
            float[] ly = { 0.11f, 0.12f, 0.21f, 0.20f };
            for (int i = 0; i < lx.Length; i++)
                AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.12f, 0.09f, 0.10f, topY + ly[i], 0.32f - (i & 1) * 0.03f, bx + lx[i] * binW), lem);
        }

        // Bay 6 (02 #6): Open-topped corrugated shipping carton (hollow 4-wall rim + angled folded-out lid flaps)
        // packed with a tight row of bright 3D glass preserve jars, colorful tins & round fruits peeking above the rim!
        private static void EmitOpenCartonAndJarBay(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float bx, float topY, float binW, ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            float boxW = binW * 0.88f, boxH = 0.24f, boxD = 0.20f, outC = 0.31f;
            var kraft = new Color(0.68f, 0.54f, 0.36f);
            var flapCol = new Color(0.74f, 0.60f, 0.42f);
            var darkIn = new Color(0.16f, 0.12f, 0.08f);

            // Hollow 4-wall open shipping carton rim + dark recessed interior floor
            AddInterior(buf, WallBox(cx, gy, cz, r, o, boxW - 0.05f, boxH - 0.06f, boxD - 0.05f, topY + 0.09f, outC, bx), darkIn);
            AddLit(buf, WallBox(cx, gy, cz, r, o, boxW, boxH, 0.025f, topY + boxH * 0.5f, outC + boxD * 0.5f, bx), kraft);
            AddLit(buf, WallBox(cx, gy, cz, r, o, boxW, boxH, 0.025f, topY + boxH * 0.5f, outC - boxD * 0.5f, bx), kraft.Darkened(0.14f));
            for (int s = -1; s <= 1; s += 2)
            {
                AddLit(buf, WallBox(cx, gy, cz, r, o, 0.025f, boxH, boxD, topY + boxH * 0.5f, outC, bx + s * (boxW * 0.5f - 0.012f)), kraft.Darkened(0.08f));
                // Angled folded-out cardboard lid flaps splaying outward ~38 deg at top rim
                var flapUp = (Vector3.Up * 0.62f + r * (s * 0.78f)).Normalized();
                var flapRight = (r * 0.62f - Vector3.Up * (s * 0.78f)).Normalized();
                var flapPos = new Vector3(cx + o.X * outC + r.X * (bx + s * (boxW * 0.50f + 0.06f)), gy + topY + boxH + 0.055f, cz + o.Z * outC + r.Z * (bx + s * (boxW * 0.50f + 0.06f)));
                AddLit(buf, new Transform3D(new Basis(flapRight * 0.022f, flapUp * 0.16f, o * (boxD - 0.02f)), flapPos), flapCol);
            }
            // Folded-down front lip flap catching daylight cleanly
            var frontFlapUp = (o * 0.84f - Vector3.Up * 0.54f).Normalized();
            var frontFlapOut = (Vector3.Up * 0.84f + o * 0.54f).Normalized();
            var frontPos = new Vector3(cx + o.X * (outC + boxD * 0.5f + 0.05f) + r.X * bx, gy + topY + boxH - 0.03f, cz + o.Z * (outC + boxD * 0.5f + 0.05f) + r.Z * bx);
            AddLit(buf, new Transform3D(new Basis(r * (boxW - 0.04f), frontFlapUp * 0.12f, frontFlapOut * 0.020f), frontPos), flapCol.Lightened(0.05f));

            // Tight row of bright 3D preserve jars, colorful soup tins & round fruits peeking boldly ABOVE the open carton rim!
            EmitPreserveJar(cx, gy, cz, r, o, topY + 0.12f, outC - 0.02f, bx - boxW * 0.30f, new Color(0.86f, 0.14f, 0.16f), new Color(0.86f, 0.88f, 0.90f), stock);
            EmitPreserveJar(cx, gy, cz, r, o, topY + 0.13f, outC - 0.01f, bx - boxW * 0.08f, new Color(0.18f, 0.62f, 0.22f), new Color(0.92f, 0.80f, 0.26f), stock);
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.11f, 0.20f, 0.11f, topY + 0.28f, outC - 0.02f, bx + boxW * 0.14f), new Color(0.14f, 0.58f, 0.72f));
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.114f, 0.08f, 0.114f, topY + 0.30f, outC - 0.02f, bx + boxW * 0.14f), new Color(0.88f, 0.20f, 0.14f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.075f, 0.075f, 0.075f, topY + 0.26f, outC + 0.02f, bx - boxW * 0.20f), new Color(0.88f, 0.14f, 0.12f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.075f, 0.075f, 0.075f, topY + 0.26f, outC + 0.02f, bx - boxW * 0.04f), new Color(0.96f, 0.50f, 0.08f));
            // R46-C4 #5: tight 0.30x fruit mound + tan loaf replacing isolated peeking balls; reuses sphere/cylinder pools (0 extra draw calls).
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.075f, 0.075f, 0.075f, topY + 0.26f, outC + 0.02f, bx + boxW * 0.12f), new Color(0.96f, 0.88f, 0.16f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.075f, 0.075f, 0.075f, topY + 0.26f, outC + 0.02f, bx + boxW * 0.26f), new Color(0.18f, 0.58f, 0.22f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.07f, 0.07f, 0.07f, topY + 0.305f, outC + 0.005f, bx - boxW * 0.08f), new Color(0.90f, 0.30f, 0.10f));
            AddSphere(stock, WallBox(cx, gy, cz, r, o, 0.07f, 0.07f, 0.07f, topY + 0.305f, outC + 0.005f, bx + boxW * 0.06f), new Color(0.94f, 0.72f, 0.14f));
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.20f, 0.065f, 0.09f, topY + 0.25f, outC + 0.035f, bx + boxW * 0.40f), new Color(0.80f, 0.60f, 0.34f));
        }

        private static void EmitPreserveJar(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float baseY, float outM, float lat, Color jamCol, Color lidCol, MarketStockBuffers stock)
        {
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.11f, 0.20f, 0.11f, baseY + 0.14f, outM, lat), jamCol);
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.095f, 0.045f, 0.095f, baseY + 0.26f, outM, lat), lidCol);
        }

        private static void EmitGlassBottle(
            float cx, float gy, float cz, Vector3 r, Vector3 o, float topY, float outM, float lat, Color bodyCol, MarketStockBuffers stock)
        {
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.085f, 0.22f, 0.085f, topY + 0.12f, outM, lat), bodyCol);
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.036f, 0.09f, 0.036f, topY + 0.27f, outM, lat), bodyCol.Lightened(0.08f));
            AddCylinder(stock, WallBox(cx, gy, cz, r, o, 0.044f, 0.035f, 0.044f, topY + 0.33f, outM, lat), new Color(0.92f, 0.82f, 0.34f));
        }

        private static void EmitBakeryBrightLoaves(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            var golden = new Color(0.90f, 0.62f, 0.22f);
            AddCylinder(stock, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.42f, 0.20f, 0.26f, 1.18f, 0.30f, lat), new Color(0.96f, 0.88f, 0.68f));
            AddCylinder(stock, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.28f, 0.18f, 0.22f, 1.38f, 0.29f, lat), golden);
            for (int s = -1; s <= 1; s += 2)
                AddSphere(stock, WallBox(cx, gy, cz, wRight, wOut, 0.28f, 0.18f, 0.20f, 1.00f, 0.31f, lat + s * spanW * 0.34f), golden);
        }

        private static void EmitDeliBrightCounter(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, ShopfrontBuffers buf, MarketStockBuffers stock)
        {
            AddCylinder(stock, WallBox(cx, gy, cz, wRight, wOut, 0.42f, 0.22f, 0.30f, 1.20f, 0.30f, lat), new Color(0.95f, 0.78f, 0.18f));
            AddCylinder(stock, WallBox(cx, gy, cz, wRight, wOut, 0.30f, 0.20f, 0.24f, 1.42f, 0.29f, lat), new Color(0.96f, 0.86f, 0.30f));
            AddCylinder(stock, WallBox(cx, gy, cz, wRight, wOut, 0.16f, 0.60f, 0.16f, 1.56f, 0.30f, lat - spanW * 0.32f), new Color(0.84f, 0.18f, 0.14f));
        }

        // R45-C4 #4: shrink every produce item to 0.48x around its own centre so fruit reads as tight dense heaps
        // inside the crates, never isolated oversized colored balls (0 extra draw calls — same pool).
        private static void AddSphere(MarketStockBuffers s, Transform3D xf, Color col) { s.Spheres.Add(new Transform3D(xf.Basis.Scaled(new Vector3(0.48f, 0.48f, 0.48f)), xf.Origin)); s.SphereCols.Add(col); }
        private static void AddCylinder(MarketStockBuffers s, Transform3D xf, Color col) { s.Cylinders.Add(xf); s.CylinderCols.Add(col); }
    }
}
