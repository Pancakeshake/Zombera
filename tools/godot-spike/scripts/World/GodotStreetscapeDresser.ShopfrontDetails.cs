// GodotStreetscapeDresser.ShopfrontDetails.cs — R25-A2 distinct per-business shopfront architecture:
// keyed 1:1 to SignWords (MARKET, CLINIC, BAKERY, CAFE, TOOLS, CHEMIST, DELI, HARDWARE) with varied doors,
// angled striped awnings + valances, varied masonry plinths, HIGH-CONTRAST dark-recessed interior showcase
// boxes + chunky business-specific 3D merchandise behind crisp dark low-alpha reflective glass, batched
// sidewalk life props, and grounded curbside abandoned delivery van + spilled cargo vignettes.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private readonly struct ShopArchetype
        {
            public readonly Color SignCol, AwningA, AwningB, DoorCol, FrameCol, HandleCol, PlinthCol, RecessCol, MerchA, MerchB;
            public readonly float DoorWidth, AwningPitchRad;
            public readonly bool DoubleDoor;

            public ShopArchetype(
                Color signCol, Color awningA, Color awningB, Color doorCol, Color frameCol, Color handleCol,
                Color plinthCol, Color recessCol, Color merchA, Color merchB,
                float doorWidth, float awningPitchRad, bool doubleDoor)
            {
                SignCol = signCol; AwningA = awningA; AwningB = awningB; DoorCol = doorCol;
                FrameCol = frameCol; HandleCol = handleCol; PlinthCol = plinthCol;
                RecessCol = recessCol; MerchA = merchA; MerchB = merchB;
                DoorWidth = doorWidth; AwningPitchRad = awningPitchRad; DoubleDoor = doubleDoor;
            }
        }

        // Indexed 1:1 with SignWords: 0=MARKET, 1=CLINIC, 2=BAKERY, 3=CAFE, 4=TOOLS, 5=CHEMIST, 6=DELI, 7=HARDWARE.
        // RecessCol is a deep, rich dark interior shadow tone so chunky bright merchandise & focal signs POP from 18m!
        private static readonly ShopArchetype[] BusinessArchetypes =
        {
            // 0: MARKET — dark grocery shadow-box, vibrant red apples + green produce baskets, brushed-silver double doors
            new(new(0.18f, 0.48f, 0.24f), new(0.16f, 0.46f, 0.24f), new(0.92f, 0.90f, 0.84f),
                new(0.68f, 0.72f, 0.76f), new(0.76f, 0.79f, 0.82f), new(0.20f, 0.58f, 0.28f),
                new(0.75f, 0.72f, 0.66f), new(0.14f, 0.17f, 0.15f), new(0.88f, 0.20f, 0.14f), new(0.24f, 0.70f, 0.24f),
                2.04f, 0.38f, true),
            // 1: CLINIC — cool deep slate-teal interior with bright white pharmacy shelves + bold red medical cross
            new(new(0.72f, 0.19f, 0.14f), new(0.74f, 0.18f, 0.16f), new(0.94f, 0.94f, 0.92f),
                new(0.88f, 0.90f, 0.91f), new(0.78f, 0.80f, 0.84f), new(0.76f, 0.18f, 0.16f),
                new(0.78f, 0.77f, 0.74f), new(0.14f, 0.22f, 0.28f), new(0.94f, 0.96f, 0.98f), new(0.86f, 0.16f, 0.16f),
                1.52f, 0.34f, false),
            // 2: BAKERY — warm dark walnut shadow-box, golden glowing bread/cake display + warm amber pendant lamps
            new(new(0.80f, 0.60f, 0.16f), new(0.78f, 0.52f, 0.14f), new(0.94f, 0.88f, 0.74f),
                new(0.46f, 0.27f, 0.14f), new(0.32f, 0.19f, 0.10f), new(0.86f, 0.70f, 0.28f),
                new(0.64f, 0.33f, 0.26f), new(0.20f, 0.13f, 0.08f), new(0.88f, 0.58f, 0.18f), new(0.96f, 0.88f, 0.66f),
                1.48f, 0.42f, false),
            // 3: CAFE — deep espresso shadow-box, mahogany espresso bar, gleaming steel machine + hanging golden pendants
            new(new(0.16f, 0.55f, 0.56f), new(0.15f, 0.48f, 0.50f), new(0.92f, 0.89f, 0.80f),
                new(0.20f, 0.15f, 0.12f), new(0.24f, 0.19f, 0.16f), new(0.88f, 0.72f, 0.30f),
                new(0.73f, 0.63f, 0.49f), new(0.15f, 0.11f, 0.09f), new(0.44f, 0.24f, 0.14f), new(0.96f, 0.78f, 0.34f),
                1.82f, 0.44f, true),
            // 4: TOOLS — charcoal workshop interior, bright yellow/red tool pegboard & heavy red toolboxes
            new(new(0.36f, 0.40f, 0.46f), new(0.30f, 0.34f, 0.39f), new(0.84f, 0.58f, 0.14f),
                new(0.30f, 0.35f, 0.40f), new(0.22f, 0.25f, 0.29f), new(0.88f, 0.62f, 0.16f),
                new(0.46f, 0.48f, 0.52f), new(0.15f, 0.16f, 0.19f), new(0.86f, 0.20f, 0.14f), new(0.94f, 0.72f, 0.14f),
                1.56f, 0.30f, false),
            // 5: CHEMIST — deep clinical navy-teal interior, bright cyan-white apothecary shelves + bold RED cross
            new(new(0.17f, 0.32f, 0.66f), new(0.18f, 0.36f, 0.68f), new(0.92f, 0.94f, 0.96f),
                new(0.24f, 0.44f, 0.68f), new(0.86f, 0.88f, 0.92f), new(0.90f, 0.92f, 0.96f),
                new(0.76f, 0.76f, 0.74f), new(0.12f, 0.22f, 0.30f), new(0.22f, 0.78f, 0.80f), new(0.95f, 0.97f, 0.99f),
                1.54f, 0.36f, false),
            // 6: DELI — deep burgundy-shadowed interior, checkered red-white deli counter + golden cheese/jar displays
            new(new(0.42f, 0.22f, 0.52f), new(0.56f, 0.16f, 0.22f), new(0.88f, 0.68f, 0.24f),
                new(0.48f, 0.15f, 0.20f), new(0.86f, 0.82f, 0.74f), new(0.86f, 0.72f, 0.30f),
                new(0.60f, 0.34f, 0.26f), new(0.20f, 0.11f, 0.12f), new(0.86f, 0.22f, 0.16f), new(0.94f, 0.78f, 0.22f),
                1.52f, 0.40f, false),
            // 7: HARDWARE — dark iron workshop recess, bright orange/blue stacked paint buckets & timber racks
            new(new(0.78f, 0.42f, 0.12f), new(0.76f, 0.36f, 0.12f), new(0.36f, 0.38f, 0.42f),
                new(0.58f, 0.30f, 0.14f), new(0.26f, 0.27f, 0.30f), new(0.84f, 0.84f, 0.82f),
                new(0.56f, 0.55f, 0.52f), new(0.16f, 0.15f, 0.14f), new(0.90f, 0.46f, 0.12f), new(0.20f, 0.52f, 0.84f),
                1.86f, 0.32f, true),
        };

        private sealed class ShopfrontBuffers
        {
            public readonly List<Transform3D> Plaque = new(); public readonly List<Color> PlaqueCol = new();
            public readonly List<Transform3D> Accent = new(); public readonly List<Color> AccentCol = new();
            public readonly List<Transform3D> Awning = new(); public readonly List<Color> AwningCol = new();
            public readonly List<Transform3D> Trim = new(); public readonly List<Color> TrimCol = new();
            public readonly List<Transform3D> Interior = new(); public readonly List<Color> InteriorCol = new();
            public readonly List<Transform3D> LitDisplay = new(); public readonly List<Color> LitDisplayCol = new();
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
                buf.Awning.Add(WallBox(cx, gy, cz, wRight, wOut, stripeW + 0.01f, 0.24f, 0.045f, frontY - 0.11f, frontOut, lat));
                buf.AwningCol.Add(col);
            }

            var armCol = new Color(0.20f, 0.21f, 0.24f);
            for (int side = -1; side <= 1; side += 2)
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.055f, 0.055f, frontOut, frontY - 0.02f, frontOut * 0.5f, side * (width * 0.48f)), armCol);
        }

        // Distinct per-business entrance door with crisp dark low-alpha glazing revealing warm recessed interior vestibule.
        private static void EmitBusinessEntrance(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut,
            int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            float dw = arch.DoorWidth, half = dw * 0.5f, frameH = 2.42f;
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, frameH, 0.20f, frameH * 0.5f, 0.10f, -half - 0.05f), arch.FrameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, frameH, 0.20f, frameH * 0.5f, 0.10f, half + 0.05f), arch.FrameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw + 0.24f, 0.14f, 0.22f, frameH + 0.04f, 0.11f), arch.FrameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw + 0.04f, 0.08f, 0.18f, 2.02f, 0.11f), arch.FrameCol);

            // Deep dark shadowed entry vestibule + warm transom header glow
            AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.06f, 2.34f, 0.05f, 1.18f, 0.05f), arch.RecessCol);
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.22f, 0.22f, 0.05f, 2.18f, 0.09f), new Color(0.96f, 0.84f, 0.56f));
            var darkGlass = new Color(0.08f, 0.13f, 0.18f, 0.16f);

            if (arch.DoubleDoor)
            {
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.08f, 2.00f, 0.16f, 1.00f, 0.13f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.04f, 0.42f, 0.15f, 0.22f, 0.13f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.05f, 0.44f, 0.08f, 1.08f, 0.22f, -0.14f), arch.HandleCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.05f, 0.44f, 0.08f, 1.08f, 0.22f, 0.14f), arch.HandleCol);
                buf.Glass.Add(WallBox(cx, gy, cz, wRight, wOut, dw - 0.12f, 1.90f, 0.04f, 1.40f, 0.18f));
                buf.GlassCol.Add(darkGlass);
            }
            else
            {
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.06f, 1.02f, 0.14f, 0.52f, 0.12f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, 1.04f, 0.14f, 1.50f, 0.12f, -half + 0.09f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, 1.04f, 0.14f, 1.50f, 0.12f, half - 0.09f), arch.DoorCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.18f, 0.14f, 0.16f, 0.10f, 0.14f), arch.HandleCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.06f, 0.34f, 0.08f, 1.04f, 0.22f, half - 0.20f), arch.HandleCol);
                if (wordIdx == 1 || wordIdx == 5)
                {
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.38f, 0.11f, 0.06f, 1.50f, 0.16f), new Color(0.92f, 0.18f, 0.18f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.11f, 0.38f, 0.06f, 1.50f, 0.16f), new Color(0.92f, 0.18f, 0.18f));
                }
                else
                {
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.24f, 0.045f, 0.06f, 1.50f, 0.19f), arch.FrameCol);
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.045f, 0.92f, 0.06f, 1.50f, 0.19f), arch.FrameCol);
                }
                buf.Glass.Add(WallBox(cx, gy, cz, wRight, wOut, dw - 0.18f, 1.32f, 0.04f, 1.66f, 0.18f));
                buf.GlassCol.Add(darkGlass);
            }
            buf.Step.Add(WallBox(cx, gy, cz, wRight, wOut, dw + 0.34f, 0.10f, 0.44f, 0.04f, 0.24f));
            buf.StepCol.Add(arch.PlinthCol.Lightened(0.08f));
        }

        // High-contrast 0.42m deep dark-recessed vitrine displays with bold chunky business merchandise & varied mullions.
        private static void EmitBusinessDisplayWindows(
            float cx, float gy, float cz, float wide, Vector3 wRight, Vector3 wOut,
            int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            float doorHalf = arch.DoorWidth * 0.5f + 0.24f;
            float flankW = (wide * 0.5f - 0.28f) - doorHalf;
            if (flankW <= 1.05f) return;

            var darkGlass = new Color(0.08f, 0.13f, 0.18f, 0.14f);
            for (int s = -1; s <= 1; s += 2)
            {
                float flankCenter = s * (doorHalf + flankW * 0.5f);
                float bayW = flankW - 0.16f;
                // Masonry kickplate stall-riser + sill ledge + deep 0.42m shadow-box surround
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW + 0.08f, 0.62f, 0.42f, 0.31f, 0.21f, flankCenter), arch.PlinthCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW + 0.14f, 0.08f, 0.48f, 0.64f, 0.24f, flankCenter), arch.PlinthCol.Lightened(0.14f));
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW + 0.12f, 0.10f, 0.44f, 2.08f, 0.22f, flankCenter), arch.FrameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.09f, 1.46f, 0.42f, 1.36f, 0.21f, flankCenter - bayW * 0.5f), arch.FrameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.09f, 1.46f, 0.42f, 1.36f, 0.21f, flankCenter + bayW * 0.5f), arch.FrameCol);

                // Deep dark interior recess back wall (0.06m) -> creates dramatic shadow-box contrast behind chunky goods!
                AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, bayW - 0.10f, 1.36f, 0.05f, 1.36f, 0.06f, flankCenter), arch.RecessCol);
                EmitDistinctInteriorShowcase(cx, gy, cz, wRight, wOut, flankCenter, bayW - 0.18f, wordIdx, s, in arch, buf);

                // Crisp dark-tinted low-alpha reflective front glass pane (Alpha=0.14 so interior merchandise pops!)
                buf.Glass.Add(WallBox(cx, gy, cz, wRight, wOut, bayW - 0.08f, 1.36f, 0.03f, 1.36f, 0.40f, flankCenter));
                buf.GlassCol.Add(darkGlass);

                // Varied per-business mullion grid styles (panoramic vs divided transom vs clinical vs industrial)
                int panes = (wordIdx == 0 || wordIdx == 3) ? (bayW > 3.2f ? 3 : 2) : (bayW > 2.6f ? 3 : 2);
                for (int m = 1; m < panes; m++)
                {
                    float mLat = flankCenter - bayW * 0.5f + bayW * (m / (float)panes);
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.055f, 1.38f, 0.08f, 1.36f, 0.42f, mLat), arch.FrameCol);
                }
                if (wordIdx == 2 || wordIdx == 4 || wordIdx == 6 || wordIdx == 7)
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW - 0.06f, 0.055f, 0.08f, 1.72f, 0.42f, flankCenter), arch.FrameCol);
            }
        }

        private static void EmitDistinctInteriorShowcase(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut,
            float lat, float spanW, int wordIdx, int sideSign, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            var woodRack = new Color(0.56f, 0.36f, 0.18f);
            switch (wordIdx)
            {
                case 0: // MARKET — chunky wooden slant-top produce stands piled with red apples, orange citrus, green baskets + banner
                    AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, spanW, 0.46f, 0.28f, 0.90f, 0.22f, lat), woodRack);
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.88f, 0.18f, 0.06f, 1.92f, 0.26f, lat), new Color(0.22f, 0.72f, 0.30f));
                    EmitMerchBlocks(cx, gy, cz, wRight, wOut, lat, spanW, 1.24f, 0.34f, 0.24f,
                        new Color(0.90f, 0.18f, 0.14f), new Color(0.94f, 0.58f, 0.12f), new Color(0.24f, 0.74f, 0.24f), buf, lit: true);
                    break;
                case 1: // CLINIC
                case 5: // CHEMIST — bright white-cyan backlit pharmacy shelves + UNMISTAKABLE BOLD RED MEDICAL CROSS!
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW, 0.10f, 0.26f, 0.86f, 0.20f, lat), new Color(0.88f, 0.96f, 0.98f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW, 0.08f, 0.22f, 1.38f, 0.18f, lat), new Color(0.84f, 0.94f, 0.98f));
                    if (sideSign > 0)
                    {
                        // Prominent glowing white pharmacy lightbox plaque + bold RED cross centered in window
                        AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.78f, 0.78f, 0.08f, 1.44f, 0.24f, lat), new Color(0.94f, 0.97f, 0.99f));
                        AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.56f, 0.18f, 0.10f, 1.44f, 0.28f, lat), new Color(0.92f, 0.14f, 0.14f));
                        AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.18f, 0.56f, 0.10f, 1.44f, 0.28f, lat), new Color(0.92f, 0.14f, 0.14f));
                    }
                    else
                    {
                        EmitMerchBlocks(cx, gy, cz, wRight, wOut, lat, spanW, 1.08f, 0.30f, 0.22f,
                            new Color(0.18f, 0.76f, 0.82f), new Color(0.94f, 0.96f, 0.98f), new Color(0.24f, 0.46f, 0.86f), buf, lit: true);
                        EmitMerchBlocks(cx, gy, cz, wRight, wOut, lat, spanW, 1.56f, 0.26f, 0.18f,
                            new Color(0.94f, 0.96f, 0.98f), new Color(0.88f, 0.20f, 0.20f), new Color(0.18f, 0.76f, 0.82f), buf, lit: true);
                    }
                    break;
                case 2: // BAKERY — warm golden backlit pastry vitrine, walnut counter, golden loaves & hanging amber globe pendants
                    AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, spanW, 0.44f, 0.28f, 0.88f, 0.22f, lat), new Color(0.42f, 0.24f, 0.12f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.92f, 0.10f, 0.24f, 1.14f, 0.24f, lat), new Color(0.98f, 0.84f, 0.44f));
                    EmitMerchBlocks(cx, gy, cz, wRight, wOut, lat, spanW, 1.32f, 0.28f, 0.22f,
                        new Color(0.86f, 0.54f, 0.16f), new Color(0.96f, 0.90f, 0.72f), new Color(0.76f, 0.42f, 0.14f), buf, lit: true);
                    EmitWindowPendants(cx, gy, cz, wRight, wOut, lat, spanW, new Color(1.00f, 0.82f, 0.36f), buf);
                    break;
                case 3: // CAFE — dark mahogany espresso bar, gleaming chrome coffee machine, golden hanging pendants & chalkboard
                    AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, spanW, 0.56f, 0.28f, 0.94f, 0.22f, lat), new Color(0.32f, 0.18f, 0.10f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.52f, 0.38f, 0.24f, 1.40f, 0.24f, lat - spanW * 0.18f), new Color(0.76f, 0.80f, 0.84f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.44f, 0.44f, 0.10f, 1.44f, 0.14f, lat + spanW * 0.22f), new Color(0.18f, 0.52f, 0.54f));
                    EmitWindowPendants(cx, gy, cz, wRight, wOut, lat, spanW, new Color(1.00f, 0.78f, 0.32f), buf);
                    break;
                case 6: // DELI — bold red/white checkered deli counter + golden cheese/salami display + warm upper lights
                    EmitMerchBlocks(cx, gy, cz, wRight, wOut, lat, spanW, 0.88f, 0.38f, 0.26f,
                        new Color(0.86f, 0.16f, 0.16f), new Color(0.95f, 0.93f, 0.88f), new Color(0.86f, 0.16f, 0.16f), buf, lit: false);
                    EmitMerchBlocks(cx, gy, cz, wRight, wOut, lat, spanW, 1.28f, 0.28f, 0.22f,
                        new Color(0.94f, 0.74f, 0.18f), new Color(0.74f, 0.24f, 0.16f), new Color(0.92f, 0.84f, 0.46f), buf, lit: true);
                    EmitWindowPendants(cx, gy, cz, wRight, wOut, lat, spanW, new Color(0.98f, 0.84f, 0.48f), buf);
                    break;
                default: // TOOLS / HARDWARE — bright yellow/red pegboard & chunky stacked toolboxes + paint buckets
                    AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.90f, 0.72f, 0.08f, 1.56f, 0.12f, lat), new Color(0.86f, 0.64f, 0.14f));
                    EmitMerchBlocks(cx, gy, cz, wRight, wOut, lat, spanW, 1.02f, 0.40f, 0.26f,
                        arch.MerchA, arch.MerchB, new Color(0.88f, 0.88f, 0.86f), buf, lit: true);
                    break;
            }
        }

        private static void EmitMerchBlocks(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW,
            float yCenter, float h, float outM, Color c0, Color c1, Color c2, ShopfrontBuffers buf, bool lit)
        {
            int count = spanW > 2.2f ? 4 : 3;
            float stepW = spanW / count;
            for (var i = 0; i < count; i++)
            {
                float ox = lat - spanW * 0.5f + (i + 0.5f) * stepW;
                var col = (i % 3) == 0 ? c0 : (i % 3) == 1 ? c1 : c2;
                var xf = WallBox(cx, gy, cz, wRight, wOut, stepW * 0.82f, h, 0.22f, yCenter, outM, ox);
                if (lit) AddLit(buf, xf, col); else AddInterior(buf, xf, col);
            }
        }

        private static void EmitWindowPendants(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, Color glowCol, ShopfrontBuffers buf)
        {
            for (int p = -1; p <= 1; p += 2)
            {
                float ox = lat + p * (spanW * 0.26f);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.03f, 0.26f, 0.03f, 1.92f, 0.26f, ox), new Color(0.14f, 0.14f, 0.16f));
                AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.24f, 0.20f, 0.24f, 1.74f, 0.26f, ox), glowCol);
            }
        }

        // Batched sidewalk life props (Cafe bistro set, Market produce crates, Deli/Chemist A-frames, Bakery planters).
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
                case 3: // CAFE
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.10f, 0.72f, 0.10f, 0.36f, propOut, sideLat), darkIron);
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.78f, 0.06f, 0.78f, 0.74f, propOut, sideLat), wood);
                    EmitCafeChair(cx, walkTopY, cz, wRight, wOut, propOut, sideLat - 0.62f, darkIron, wood, buf);
                    EmitCafeChair(cx, walkTopY, cz, wRight, wOut, propOut, sideLat + 0.62f, darkIron, wood, buf);
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut, -sideLat, arch.AwningA, new Color(0.16f, 0.17f, 0.20f), buf);
                    break;
                case 0: // MARKET
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.15f, sideLat, wood, arch.MerchA, buf);
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.15f, sideLat - 0.86f, wood, arch.MerchB, buf);
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.15f, -sideLat, wood, new Color(0.92f, 0.60f, 0.14f), buf);
                    break;
                case 2: // BAKERY
                    EmitPlanterBox(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, sideLat, wood, buf);
                    EmitPlanterBox(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, -sideLat, wood, buf);
                    break;
                case 6: // DELI
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut, sideLat, arch.AwningA, new Color(0.15f, 0.16f, 0.18f), buf);
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, -sideLat, wood, arch.MerchB, buf);
                    break;
                case 1:
                case 5: // CLINIC / CHEMIST
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut, sideLat, arch.AwningA, new Color(0.92f, 0.94f, 0.96f), buf);
                    EmitPlanterBox(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, -sideLat, new Color(0.74f, 0.74f, 0.72f), buf);
                    break;
                default: // TOOLS / HARDWARE
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.82f, 0.56f, 0.54f, 0.28f, propOut - 0.18f, sideLat), arch.MerchA);
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.74f, 0.42f, 0.58f, 0.21f, propOut - 0.18f, -sideLat), wood);
                    break;
            }
        }

        // Shot-07 Major #15: Grounded abandoned delivery van + spilled wooden cargo crates, blue tarp & hazard cones
        // strictly tucked inside the curbside parallel-parking bay at selected main-street shopfronts (travel lanes open!).
        private static void EmitAbandonedCurbsideDeliveryVignette(
            float cx, float roadDeckY, float cz, float wallToRoadEdge,
            Vector3 wRight, Vector3 wOut, bool withVan, ShopfrontBuffers buf)
        {
            float bayOut = wallToRoadEdge + 1.28f; // strictly inside the 2.35m curbside parking bay
            var wood = new Color(0.56f, 0.38f, 0.20f);
            var cardboard = new Color(0.66f, 0.52f, 0.34f);
            var tarpBlue = new Color(0.16f, 0.42f, 0.78f);
            var coneOrange = new Color(0.95f, 0.38f, 0.08f);
            var tireDark = new Color(0.11f, 0.12f, 0.13f);

            if (withVan)
            {
                // Boxy weathered white/rusted delivery van parked parallel to the curb
                var vanWhite = new Color(0.84f, 0.83f, 0.79f);
                var rust = new Color(0.46f, 0.26f, 0.16f);
                var cabGlass = new Color(0.12f, 0.17f, 0.22f);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 3.35f, 1.72f, 1.96f, 1.22f, bayOut, -0.6f), vanWhite);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 3.38f, 0.34f, 1.98f, 0.52f, bayOut, -0.6f), rust);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 1.35f, 1.36f, 1.88f, 1.04f, bayOut, 1.72f), vanWhite.Darkened(0.06f));
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.46f, 0.56f, 1.72f, 1.36f, bayOut, 2.20f), cabGlass);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.16f, 0.22f, 1.92f, 0.44f, bayOut, 2.40f), tireDark);
                // 4 grounded rubber wheels
                for (int wx = -1; wx <= 1; wx += 2)
                    for (int wz = -1; wz <= 1; wz += 2)
                        AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.68f, 0.68f, 0.28f, 0.34f, bayOut + wz * 0.88f, wx > 0 ? 1.68f : -1.55f), tireDark);
                // Slightly ajar rear cargo door swung open toward spilled crates
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.85f, 1.56f, 0.08f, 1.16f, bayOut - 0.92f, -2.55f), vanWhite.Darkened(0.10f));
            }

            // Displaced supply cluster: wooden pallet, spilled crates, draped blue weatherproof tarp, cardboard & hazard cones
            float clLat = withVan ? -3.15f : 1.45f;
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 1.25f, 0.14f, 1.05f, 0.07f, bayOut - 0.15f, clLat), wood.Darkened(0.12f));
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.72f, 0.58f, 0.62f, 0.42f, bayOut - 0.25f, clLat - 0.22f), wood);
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.58f, 0.44f, 0.52f, 0.35f, bayOut + 0.18f, clLat + 0.32f), cardboard);
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.96f, 0.18f, 0.84f, 0.74f, bayOut - 0.20f, clLat - 0.12f), tarpBlue);
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.48f, 0.36f, 0.46f, 0.18f, bayOut - 0.65f, clLat + 0.92f), cardboard.Darkened(0.08f));
            // Orange traffic safety cones marking the abandoned curb bay
            for (int c = 0; c < 3; c++)
            {
                float cLat = clLat - 1.15f + c * 2.4f;
                float cOut = bayOut + (c == 1 ? 0.92f : 0.65f);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.34f, 0.06f, 0.34f, 0.03f, cOut, cLat), tireDark);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.20f, 0.56f, 0.20f, 0.32f, cOut, cLat), coneOrange);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.16f, 0.10f, 0.16f, 0.42f, cOut, cLat), new Color(0.95f, 0.95f, 0.94f));
            }
        }

        private static void EmitCafeChair(float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color frame, Color seat, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.42f, 0.06f, 0.42f, 0.44f, outM, lat), seat);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.36f, 0.42f, 0.36f, 0.21f, outM, lat), frame);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.06f, 0.44f, 0.42f, 0.66f, outM, lat + (lat >= 0f ? 0.18f : -0.18f)), frame);
        }

        private static void EmitProduceCrate(float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color wood, Color produce, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.74f, 0.48f, 0.52f, 0.24f, outM, lat), wood);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.64f, 0.22f, 0.42f, 0.54f, outM, lat), produce);
        }

        private static void EmitPlanterBox(float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color boxCol, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.92f, 0.44f, 0.48f, 0.22f, outM, lat), boxCol);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.80f, 0.46f, 0.40f, 0.62f, outM, lat), new Color(0.24f, 0.46f, 0.22f));
        }

        private static void EmitAFrameSign(float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color frameCol, Color boardCol, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.62f, 0.96f, 0.12f, 0.48f, outM, lat), frameCol);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.50f, 0.76f, 0.15f, 0.50f, outM, lat), boardCol);
        }

        private static void AddTrim(ShopfrontBuffers buf, Transform3D xf, Color col) { buf.Trim.Add(xf); buf.TrimCol.Add(col); }
        private static void AddInterior(ShopfrontBuffers buf, Transform3D xf, Color col) { buf.Interior.Add(xf); buf.InteriorCol.Add(col); }
        private static void AddLit(ShopfrontBuffers buf, Transform3D xf, Color col) { buf.LitDisplay.Add(xf); buf.LitDisplayCol.Add(col); }
        private static void AddPropBox(ShopfrontBuffers buf, Transform3D xf, Color col) { buf.Props.Add(xf); buf.PropsCol.Add(col); }

        // Periodic urban curbside street furniture (red fire hydrant, blue mailbox, green street bin) behind the raised curb.
        private void EmitCurbStreetFixture(
            float x, float z, float centerG, int slot, Vector3 r, Vector3 u, Vector3 f, List<Transform3D> xf, List<Color> col)
        {
            if (InDriveway(x, z) || (_fields != null && _fields.InsideBuilding(x, z, 0.25f))) return;
            float baseY = Mathf.Max(_ground.Sample(x, z) + 0.34f, centerG + 0.32f);
            int kind = Math.Abs(slot) % 3;
            if (kind == 0)
            {
                xf.Add(RoadStrip(x, baseY + 0.36f, z, r, u, f, 0.26f, 0.72f, 0.26f)); col.Add(new Color(0.76f, 0.16f, 0.14f));
                xf.Add(RoadStrip(x, baseY + 0.52f, z, r, u, f, 0.40f, 0.14f, 0.16f)); col.Add(new Color(0.84f, 0.84f, 0.82f));
            }
            else if (kind == 1)
            {
                xf.Add(RoadStrip(x, baseY + 0.56f, z, r, u, f, 0.48f, 1.12f, 0.46f)); col.Add(new Color(0.16f, 0.32f, 0.62f));
                xf.Add(RoadStrip(x, baseY + 1.02f, z, r, u, f, 0.52f, 0.16f, 0.50f)); col.Add(new Color(0.12f, 0.24f, 0.48f));
            }
            else
            {
                xf.Add(RoadStrip(x, baseY + 0.44f, z, r, u, f, 0.52f, 0.88f, 0.52f)); col.Add(new Color(0.18f, 0.32f, 0.22f));
                xf.Add(RoadStrip(x, baseY + 0.90f, z, r, u, f, 0.56f, 0.10f, 0.56f)); col.Add(new Color(0.24f, 0.26f, 0.28f));
            }
        }
    }
}
