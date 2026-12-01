// GodotStreetscapeDresser.ShopfrontDetails.cs — R24-C2 distinct per-business shopfront architecture:
// keyed deterministically to each business wordmark (MARKET, CLINIC, BAKERY, CAFE, TOOLS, CHEMIST,
// DELI, HARDWARE) with varied doors, angled striped awnings + valances, varied masonry plinth tones,
// visible backlit interior display bays/merchandise behind semi-transparent mullioned glazing, and
// zero-bloat batched sidewalk life props (bistro tables, produce crates, A-frame signs, planters).
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private readonly struct ShopArchetype
        {
            public readonly Color SignCol, AwningA, AwningB, DoorCol, FrameCol, HandleCol, PlinthCol, InteriorBg, MerchA, MerchB;
            public readonly float DoorWidth, AwningPitchRad;
            public readonly bool DoubleDoor;

            public ShopArchetype(
                Color signCol, Color awningA, Color awningB, Color doorCol, Color frameCol, Color handleCol,
                Color plinthCol, Color interiorBg, Color merchA, Color merchB,
                float doorWidth, float awningPitchRad, bool doubleDoor)
            {
                SignCol = signCol; AwningA = awningA; AwningB = awningB; DoorCol = doorCol;
                FrameCol = frameCol; HandleCol = handleCol; PlinthCol = plinthCol;
                InteriorBg = interiorBg; MerchA = merchA; MerchB = merchB;
                DoorWidth = doorWidth; AwningPitchRad = awningPitchRad; DoubleDoor = doubleDoor;
            }
        }

        // Indexed 1:1 with SignAtlas SignWords: 0=MARKET, 1=CLINIC, 2=BAKERY, 3=CAFE, 4=TOOLS, 5=CHEMIST, 6=DELI, 7=HARDWARE.
        private static readonly ShopArchetype[] BusinessArchetypes =
        {
            // 0: MARKET — wide brushed-metal sliding double glass doors, forest-green/cream awning, limestone plinth, colorful produce displays
            new(new(0.18f, 0.48f, 0.24f), new(0.16f, 0.46f, 0.24f), new(0.92f, 0.90f, 0.84f),
                new(0.68f, 0.72f, 0.76f), new(0.76f, 0.79f, 0.82f), new(0.20f, 0.58f, 0.28f),
                new(0.75f, 0.72f, 0.66f), new(0.86f, 0.82f, 0.70f), new(0.84f, 0.24f, 0.16f), new(0.28f, 0.64f, 0.24f),
                2.04f, 0.38f, true),
            // 1: CLINIC — crisp white/red-trim medical door, crimson/white awning, pale stone plinth, clean bright pharmacy shelves
            new(new(0.72f, 0.19f, 0.14f), new(0.74f, 0.18f, 0.16f), new(0.94f, 0.94f, 0.92f),
                new(0.88f, 0.90f, 0.91f), new(0.78f, 0.80f, 0.84f), new(0.76f, 0.18f, 0.16f),
                new(0.78f, 0.77f, 0.74f), new(0.88f, 0.92f, 0.94f), new(0.92f, 0.94f, 0.96f), new(0.78f, 0.22f, 0.20f),
                1.52f, 0.34f, false),
            // 2: BAKERY — warm walnut wood door with transom + brass handle, golden-ochre/cream awning, warm brick-red plinth, golden bread display
            new(new(0.80f, 0.60f, 0.16f), new(0.78f, 0.52f, 0.14f), new(0.94f, 0.88f, 0.74f),
                new(0.46f, 0.27f, 0.14f), new(0.32f, 0.19f, 0.10f), new(0.86f, 0.70f, 0.28f),
                new(0.64f, 0.33f, 0.26f), new(0.92f, 0.80f, 0.56f), new(0.82f, 0.56f, 0.22f), new(0.94f, 0.86f, 0.68f),
                1.48f, 0.42f, false),
            // 3: CAFE — espresso-framed double glazed doors with brass push bars, teal/cream striped awning, warm sandstone plinth, espresso bar
            new(new(0.16f, 0.55f, 0.56f), new(0.15f, 0.48f, 0.50f), new(0.92f, 0.89f, 0.80f),
                new(0.20f, 0.15f, 0.12f), new(0.24f, 0.19f, 0.16f), new(0.88f, 0.72f, 0.30f),
                new(0.73f, 0.63f, 0.49f), new(0.88f, 0.74f, 0.52f), new(0.36f, 0.22f, 0.14f), new(0.94f, 0.80f, 0.42f),
                1.82f, 0.44f, true),
            // 4: TOOLS — slate industrial steel door with safety amber trim, charcoal/amber awning, weathered basalt plinth, tool pegboard
            new(new(0.36f, 0.40f, 0.46f), new(0.30f, 0.34f, 0.39f), new(0.84f, 0.58f, 0.14f),
                new(0.30f, 0.35f, 0.40f), new(0.22f, 0.25f, 0.29f), new(0.88f, 0.62f, 0.16f),
                new(0.46f, 0.48f, 0.52f), new(0.76f, 0.74f, 0.66f), new(0.78f, 0.22f, 0.16f), new(0.86f, 0.64f, 0.16f),
                1.56f, 0.30f, false),
            // 5: CHEMIST — crisp slate-blue & white clinic door, cobalt-blue/white awning, pale limestone plinth, illuminated apothecary shelves
            new(new(0.17f, 0.32f, 0.66f), new(0.18f, 0.36f, 0.68f), new(0.92f, 0.94f, 0.96f),
                new(0.24f, 0.44f, 0.68f), new(0.86f, 0.88f, 0.92f), new(0.90f, 0.92f, 0.96f),
                new(0.76f, 0.76f, 0.74f), new(0.84f, 0.91f, 0.94f), new(0.22f, 0.62f, 0.66f), new(0.94f, 0.96f, 0.98f),
                1.54f, 0.36f, false),
            // 6: DELI — deep burgundy painted timber door with upper lite, burgundy/ochre striped awning, terracotta brick plinth, deli shelves
            new(new(0.42f, 0.22f, 0.52f), new(0.56f, 0.16f, 0.22f), new(0.88f, 0.68f, 0.24f),
                new(0.48f, 0.15f, 0.20f), new(0.86f, 0.82f, 0.74f), new(0.86f, 0.72f, 0.30f),
                new(0.60f, 0.34f, 0.26f), new(0.90f, 0.78f, 0.54f), new(0.78f, 0.28f, 0.18f), new(0.88f, 0.74f, 0.26f),
                1.52f, 0.40f, false),
            // 7: HARDWARE — heavy rust-orange/iron double utility door, burnt-orange/slate awning, weathered concrete plinth, paint/lumber display
            new(new(0.78f, 0.42f, 0.12f), new(0.76f, 0.36f, 0.12f), new(0.36f, 0.38f, 0.42f),
                new(0.58f, 0.30f, 0.14f), new(0.26f, 0.27f, 0.30f), new(0.84f, 0.84f, 0.82f),
                new(0.56f, 0.55f, 0.52f), new(0.82f, 0.76f, 0.64f), new(0.82f, 0.42f, 0.14f), new(0.24f, 0.46f, 0.72f),
                1.86f, 0.32f, true),
        };

        private sealed class ShopfrontBuffers
        {
            public readonly List<Transform3D> Plaque = new(); public readonly List<Color> PlaqueCol = new();
            public readonly List<Transform3D> Accent = new(); public readonly List<Color> AccentCol = new();
            public readonly List<Transform3D> Awning = new(); public readonly List<Color> AwningCol = new();
            public readonly List<Transform3D> Trim = new(); public readonly List<Color> TrimCol = new();
            public readonly List<Transform3D> Interior = new(); public readonly List<Color> InteriorCol = new();
            public readonly List<Transform3D> Glass = new(); public readonly List<Color> GlassCol = new();
            public readonly List<Transform3D> Step = new(); public readonly List<Color> StepCol = new();
            public readonly List<Transform3D> Sidewalk = new();
            public readonly List<Transform3D> Kerb = new();
            public readonly List<Transform3D> Plinth = new(); public readonly List<Color> PlinthCol = new();
            public readonly List<Transform3D> Props = new(); public readonly List<Color> PropsCol = new();
            public readonly List<Transform3D> Roof = new();
        }

        // Angled sloped storefront awning with alternating fabric stripe bands, hanging front valance, and iron struts.
        private static void EmitSlopedAwning(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut,
            float width, float depth, float attachY, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            float pitch = arch.AwningPitchRad;
            float cosP = MathF.Cos(pitch), sinP = MathF.Sin(pitch);
            var slopedOut = (wOut * cosP - Vector3.Up * sinP).Normalized();
            var slopedUp = (Vector3.Up * cosP + wOut * sinP).Normalized();
            int stripes = width >= 6.5f ? 7 : 5;
            float stripeW = width / stripes;
            float midOut = depth * 0.5f * cosP + 0.04f;
            float midY = attachY - depth * 0.5f * sinP;
            float frontOut = depth * cosP + 0.04f;
            float frontY = attachY - depth * sinP;

            for (var s = 0; s < stripes; s++)
            {
                float lat = -width * 0.5f + (s + 0.5f) * stripeW;
                var col = (s & 1) == 0 ? arch.AwningA : arch.AwningB;
                var basis = new Basis(wRight * (stripeW + 0.01f), slopedUp * 0.08f, slopedOut * depth);
                var origin = new Vector3(cx + wOut.X * midOut + wRight.X * lat, gy + midY, cz + wOut.Z * midOut + wRight.Z * lat);
                buf.Awning.Add(new Transform3D(basis, origin));
                buf.AwningCol.Add(col);
                // Crisp vertical front valance flap hanging down from awning leading edge
                buf.Awning.Add(WallBox(cx, gy, cz, wRight, wOut, stripeW + 0.01f, 0.24f, 0.045f, frontY - 0.11f, frontOut, lat));
                buf.AwningCol.Add(col);
            }

            // Left & right structural iron side arms tying awning cleanly back to facade
            var armCol = new Color(0.20f, 0.21f, 0.24f);
            for (int side = -1; side <= 1; side += 2)
            {
                float lat = side * (width * 0.48f);
                buf.Trim.Add(WallBox(cx, gy, cz, wRight, wOut, 0.055f, 0.055f, frontOut, frontY - 0.02f, frontOut * 0.5f, lat));
                buf.TrimCol.Add(armCol);
            }
        }

        // Distinct per-business entrance door (double glass, walnut transom, clinic, burgundy deli, steel industrial, etc.).
        private static void EmitBusinessEntrance(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut,
            int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            float dw = arch.DoorWidth;
            float half = dw * 0.5f;
            float frameH = 2.42f;
            // Outer jambs, header, transom rail
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, frameH, 0.20f, frameH * 0.5f, 0.10f, -half - 0.05f), arch.FrameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, frameH, 0.20f, frameH * 0.5f, 0.10f, half + 0.05f), arch.FrameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw + 0.24f, 0.14f, 0.22f, frameH + 0.04f, 0.11f), arch.FrameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw + 0.04f, 0.08f, 0.18f, 2.02f, 0.11f), arch.FrameCol);

            // Warm recessed interior entry vestibule behind doorway glass
            buf.Interior.Add(WallBox(cx, gy, cz, wRight, wOut, dw - 0.06f, 2.34f, 0.05f, 1.18f, 0.05f));
            buf.InteriorCol.Add(arch.InteriorBg.Darkened(0.08f));

            if (arch.DoubleDoor)
            {
                // Double glazed doors (CAFE espresso+brass, MARKET sliding silver, HARDWARE iron)
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.08f, 2.00f, 0.16f, 1.00f, 0.13f, 0f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.04f, 0.42f, 0.15f, 0.22f, 0.13f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.05f, 0.44f, 0.08f, 1.08f, 0.22f, -0.14f), arch.HandleCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.05f, 0.44f, 0.08f, 1.08f, 0.22f, 0.14f), arch.HandleCol);
                buf.Glass.Add(WallBox(cx, gy, cz, wRight, wOut, dw - 0.12f, 1.90f, 0.04f, 1.40f, 0.18f));
                buf.GlassCol.Add(new Color(0.56f, 0.68f, 0.78f, 0.34f));
            }
            else
            {
                // Solid lower timber/metal door panel + upper glass window lite + transom + distinct handle/accent
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.06f, 1.02f, 0.14f, 0.52f, 0.12f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, 1.04f, 0.14f, 1.50f, 0.12f, -half + 0.09f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, 1.04f, 0.14f, 1.50f, 0.12f, half - 0.09f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.18f, 0.14f, 0.16f, 0.10f, 0.14f), arch.HandleCol); // kickplate
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.06f, 0.34f, 0.08f, 1.04f, 0.22f, half - 0.20f), arch.HandleCol);
                // Clinic/Chemist cross or Deli mullion accent on upper door lite
                if (wordIdx == 1 || wordIdx == 5)
                {
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.36f, 0.10f, 0.06f, 1.50f, 0.20f), arch.HandleCol);
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.10f, 0.36f, 0.06f, 1.50f, 0.20f), arch.HandleCol);
                }
                else
                {
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.24f, 0.045f, 0.06f, 1.50f, 0.19f), arch.FrameCol);
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.045f, 0.92f, 0.06f, 1.50f, 0.19f), arch.FrameCol);
                }
                buf.Glass.Add(WallBox(cx, gy, cz, wRight, wOut, dw - 0.18f, 1.32f, 0.04f, 1.66f, 0.18f));
                buf.GlassCol.Add(new Color(0.54f, 0.66f, 0.76f, 0.30f));
            }
            // Threshold sill plate matching business plinth
            buf.Step.Add(WallBox(cx, gy, cz, wRight, wOut, dw + 0.34f, 0.10f, 0.44f, 0.04f, 0.24f));
            buf.StepCol.Add(arch.PlinthCol.Lightened(0.08f));
        }

        // Recessed backlit interior display bays with business-specific shelves/counters behind semi-transparent mullioned glazing.
        private static void EmitBusinessDisplayWindows(
            float cx, float gy, float cz, float wide, Vector3 wRight, Vector3 wOut,
            int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            float doorHalf = arch.DoorWidth * 0.5f + 0.24f;
            float edge = wide * 0.5f - 0.28f;
            float flankW = edge - doorHalf;
            if (flankW <= 1.05f) return;

            for (int s = -1; s <= 1; s += 2)
            {
                float flankCenter = s * (doorHalf + flankW * 0.5f);
                float bayW = flankW - 0.16f;
                // Lower masonry stall-riser kickplate + stone sill ledge matching this shop's plinth palette
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW + 0.08f, 0.62f, 0.36f, 0.31f, 0.18f, flankCenter), arch.PlinthCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW + 0.14f, 0.08f, 0.44f, 0.64f, 0.22f, flankCenter), arch.PlinthCol.Lightened(0.14f));
                // Top window header & left/right vertical jambs framing the 0.34m deep display vitrine
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW + 0.12f, 0.10f, 0.40f, 2.08f, 0.20f, flankCenter), arch.FrameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.09f, 1.46f, 0.38f, 1.36f, 0.19f, flankCenter - bayW * 0.5f), arch.FrameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.09f, 1.46f, 0.38f, 1.36f, 0.19f, flankCenter + bayW * 0.5f), arch.FrameCol);

                // Backlit interior showcase wall (0.06m out) + colorful business merchandise bands (0.16..0.28m out)
                buf.Interior.Add(WallBox(cx, gy, cz, wRight, wOut, bayW - 0.10f, 1.36f, 0.05f, 1.36f, 0.06f, flankCenter));
                buf.InteriorCol.Add(arch.InteriorBg);
                EmitInteriorMerchandise(cx, gy, cz, wRight, wOut, flankCenter, bayW - 0.18f, wordIdx, in arch, buf);

                // Semi-transparent sky-reflective glass pane proud at 0.36m + crisp vertical mullions at 0.38m
                buf.Glass.Add(WallBox(cx, gy, cz, wRight, wOut, bayW - 0.08f, 1.36f, 0.035f, 1.36f, 0.36f, flankCenter));
                buf.GlassCol.Add(new Color(0.54f, 0.68f, 0.80f, 0.28f));

                int panes = bayW > 3.0f ? 3 : 2;
                for (int m = 1; m < panes; m++)
                {
                    float mLat = flankCenter - bayW * 0.5f + bayW * (m / (float)panes);
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.055f, 1.38f, 0.08f, 1.36f, 0.38f, mLat), arch.FrameCol);
                }
            }
        }

        private static void EmitInteriorMerchandise(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut,
            float lat, float spanW, int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            var woodShelf = new Color(0.56f, 0.38f, 0.22f);
            // Counter / display shelf base inside the vitrine
            buf.Interior.Add(WallBox(cx, gy, cz, wRight, wOut, spanW, 0.24f, 0.22f, 0.82f, 0.19f, lat));
            buf.InteriorCol.Add(wordIdx == 1 || wordIdx == 5 ? new Color(0.92f, 0.94f, 0.96f) : woodShelf);

            // Distinct merchandise rows/pendants per business type
            int cols = spanW > 2.2f ? 4 : 3;
            float stepW = spanW / cols;
            for (var c = 0; c < cols; c++)
            {
                float ox = lat - spanW * 0.5f + (c + 0.5f) * stepW;
                var mCol = (c & 1) == 0 ? arch.MerchA : arch.MerchB;
                float itemH = wordIdx == 3 ? 0.32f : 0.24f;
                buf.Interior.Add(WallBox(cx, gy, cz, wRight, wOut, stepW * 0.72f, itemH, 0.16f, 1.06f, 0.20f, ox));
                buf.InteriorCol.Add(mCol);
                if (wordIdx != 3) // Upper shelf tier for Market, Bakery, Deli, Chemist, Clinic, Tools, Hardware
                {
                    buf.Interior.Add(WallBox(cx, gy, cz, wRight, wOut, stepW * 0.68f, 0.20f, 0.14f, 1.48f, 0.16f, ox));
                    buf.InteriorCol.Add((c & 1) == 0 ? arch.MerchB : arch.MerchA);
                }
                else if (c < 2) // Cafe hanging warm pendant lamps visible near upper glass
                {
                    buf.Interior.Add(WallBox(cx, gy, cz, wRight, wOut, 0.22f, 0.18f, 0.22f, 1.80f, 0.22f, lat + (c == 0 ? -spanW * 0.22f : spanW * 0.22f)));
                    buf.InteriorCol.Add(new Color(0.98f, 0.84f, 0.44f));
                }
            }
            // Mid shelf plank
            if (wordIdx != 3)
            {
                buf.Interior.Add(WallBox(cx, gy, cz, wRight, wOut, spanW, 0.05f, 0.18f, 1.34f, 0.16f, lat));
                buf.InteriorCol.Add(woodShelf.Lightened(0.10f));
            }
        }

        // Batched sidewalk life props (Cafe bistro set, Market produce crates, Deli/Chemist A-frames, Bakery planters, Tools chests).
        private static void EmitBusinessSidewalkProps(
            float cx, float walkTopY, float cz, float wide, float walkMidOut,
            Vector3 wRight, Vector3 wOut, int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            if (wide < 5.0f) return;
            float sideLat = MathF.Min(wide * 0.36f, 3.1f);
            float propOut = MathF.Max(1.05f, walkMidOut - 0.15f);
            var wood = new Color(0.54f, 0.36f, 0.20f);
            var darkIron = new Color(0.18f, 0.19f, 0.22f);

            switch (wordIdx)
            {
                case 3: // CAFE — sidewalk bistro table + 2 chairs + menu A-frame
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.10f, 0.72f, 0.10f, 0.36f, propOut, sideLat), darkIron);
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.78f, 0.06f, 0.78f, 0.74f, propOut, sideLat), wood);
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.14f, 0.12f, 0.14f, 0.83f, propOut, sideLat + 0.08f), new Color(0.94f, 0.92f, 0.86f));
                    EmitCafeChair(cx, walkTopY, cz, wRight, wOut, propOut, sideLat - 0.62f, darkIron, wood, buf);
                    EmitCafeChair(cx, walkTopY, cz, wRight, wOut, propOut, sideLat + 0.62f, darkIron, wood, buf);
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut, -sideLat, arch.AwningA, new Color(0.16f, 0.17f, 0.20f), buf);
                    break;
                case 0: // MARKET — tilted wooden produce crate bins overflowing with fruit/veg
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.15f, sideLat, wood, arch.MerchA, buf);
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.15f, sideLat - 0.86f, wood, arch.MerchB, buf);
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.15f, -sideLat, wood, new Color(0.90f, 0.62f, 0.14f), buf);
                    break;
                case 2: // BAKERY — warm timber planter boxes with boxwood greenery + sidewalk pastry menu board
                    EmitPlanterBox(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, sideLat, wood, buf);
                    EmitPlanterBox(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, -sideLat, wood, buf);
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut + 0.18f, -sideLat + 0.95f, arch.DoorCol, new Color(0.24f, 0.20f, 0.18f), buf);
                    break;
                case 6: // DELI — chalkboard A-frame signboard + rustic display barrel/crate
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut, sideLat, arch.AwningA, new Color(0.15f, 0.16f, 0.18f), buf);
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, -sideLat, wood, arch.MerchB, buf);
                    break;
                case 1: // CLINIC
                case 5: // CHEMIST — clean white/blue pharmacy A-frame + architectural planter
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut, sideLat, arch.AwningA, new Color(0.92f, 0.94f, 0.96f), buf);
                    EmitPlanterBox(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, -sideLat, new Color(0.74f, 0.74f, 0.72f), buf);
                    break;
                default: // TOOLS / HARDWARE — stacked tool chest & supply crate
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.82f, 0.56f, 0.54f, 0.28f, propOut - 0.18f, sideLat), arch.MerchA);
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.78f, 0.10f, 0.56f, 0.58f, propOut - 0.18f, sideLat), darkIron);
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.74f, 0.42f, 0.58f, 0.21f, propOut - 0.18f, -sideLat), wood);
                    break;
            }
        }

        private static void EmitCafeChair(
            float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color frame, Color seat, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.42f, 0.06f, 0.42f, 0.44f, outM, lat), seat);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.36f, 0.42f, 0.36f, 0.21f, outM, lat), frame);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.06f, 0.44f, 0.42f, 0.66f, outM, lat + (lat >= 0f ? 0.18f : -0.18f)), frame);
        }

        private static void EmitProduceCrate(
            float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color wood, Color produce, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.74f, 0.48f, 0.52f, 0.24f, outM, lat), wood);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.64f, 0.20f, 0.42f, 0.52f, outM, lat), produce);
        }

        private static void EmitPlanterBox(
            float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color boxCol, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.92f, 0.44f, 0.48f, 0.22f, outM, lat), boxCol);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.80f, 0.46f, 0.40f, 0.62f, outM, lat), new Color(0.24f, 0.46f, 0.22f));
        }

        private static void EmitAFrameSign(
            float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color frameCol, Color boardCol, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.62f, 0.96f, 0.12f, 0.48f, outM, lat), frameCol);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.50f, 0.76f, 0.15f, 0.50f, outM, lat), boardCol);
        }

        private static void AddTrim(ShopfrontBuffers buf, Transform3D xf, Color col) { buf.Trim.Add(xf); buf.TrimCol.Add(col); }
        private static void AddPropBox(ShopfrontBuffers buf, Transform3D xf, Color col) { buf.Props.Add(xf); buf.PropsCol.Add(col); }
    }
}
