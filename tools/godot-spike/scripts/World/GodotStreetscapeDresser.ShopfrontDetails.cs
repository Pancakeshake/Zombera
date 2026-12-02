// GodotStreetscapeDresser.ShopfrontDetails.cs — R26-A2 distinct per-business shopfront architecture:
// keyed 1:1 to SignWords (MARKET, CLINIC, BAKERY, CAFE, TOOLS, CHEMIST, DELI, HARDWARE) with varied doors,
// angled striped awnings + valances, varied masonry plinths, RADICALLY DISTINCT non-horizontal 3D window
// showcases (stepped produce bin pyramids for MARKET, huge vertical white+RED CROSS signboard & cabinets
// for CHEMIST, tiered cake pedestal & pendants for BAKERY, espresso tower for CAFE, hanging deli meats,
// vertical rolling tool cabinets) behind crisp dark low-alpha reflective glass, plus sidewalk life props.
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
        private static readonly ShopArchetype[] BusinessArchetypes =
        {
            new(new(0.18f, 0.48f, 0.24f), new(0.16f, 0.46f, 0.24f), new(0.92f, 0.90f, 0.84f),
                new(0.68f, 0.72f, 0.76f), new(0.76f, 0.79f, 0.82f), new(0.20f, 0.58f, 0.28f),
                new(0.75f, 0.72f, 0.66f), new(0.09f, 0.11f, 0.10f), new(0.60f, 0.17f, 0.15f), new(0.24f, 0.44f, 0.21f),
                2.04f, 0.38f, true),
            new(new(0.72f, 0.19f, 0.14f), new(0.74f, 0.18f, 0.16f), new(0.94f, 0.94f, 0.92f),
                new(0.88f, 0.90f, 0.91f), new(0.78f, 0.80f, 0.84f), new(0.76f, 0.18f, 0.16f),
                new(0.78f, 0.77f, 0.74f), new(0.09f, 0.15f, 0.20f), new(0.95f, 0.97f, 0.98f), new(0.88f, 0.10f, 0.12f),
                1.52f, 0.34f, false),
            new(new(0.80f, 0.60f, 0.16f), new(0.78f, 0.52f, 0.14f), new(0.94f, 0.88f, 0.74f),
                new(0.46f, 0.27f, 0.14f), new(0.32f, 0.19f, 0.10f), new(0.86f, 0.70f, 0.28f),
                new(0.64f, 0.33f, 0.26f), new(0.14f, 0.09f, 0.06f), new(0.88f, 0.56f, 0.14f), new(0.96f, 0.88f, 0.64f),
                1.48f, 0.42f, false),
            new(new(0.16f, 0.55f, 0.56f), new(0.15f, 0.48f, 0.50f), new(0.92f, 0.89f, 0.80f),
                new(0.20f, 0.15f, 0.12f), new(0.24f, 0.19f, 0.16f), new(0.88f, 0.72f, 0.30f),
                new(0.73f, 0.63f, 0.49f), new(0.11f, 0.08f, 0.07f), new(0.42f, 0.22f, 0.12f), new(0.96f, 0.76f, 0.28f),
                1.82f, 0.44f, true),
            new(new(0.36f, 0.40f, 0.46f), new(0.30f, 0.34f, 0.39f), new(0.84f, 0.58f, 0.14f),
                new(0.30f, 0.35f, 0.40f), new(0.22f, 0.25f, 0.29f), new(0.88f, 0.62f, 0.16f),
                new(0.46f, 0.48f, 0.52f), new(0.10f, 0.11f, 0.14f), new(0.86f, 0.16f, 0.12f), new(0.94f, 0.72f, 0.10f),
                1.56f, 0.30f, false),
            new(new(0.17f, 0.32f, 0.66f), new(0.18f, 0.36f, 0.68f), new(0.92f, 0.94f, 0.96f),
                new(0.24f, 0.44f, 0.68f), new(0.86f, 0.88f, 0.92f), new(0.90f, 0.92f, 0.96f),
                new(0.76f, 0.76f, 0.74f), new(0.08f, 0.14f, 0.22f), new(0.14f, 0.72f, 0.78f), new(0.96f, 0.97f, 0.99f),
                1.54f, 0.36f, false),
            new(new(0.42f, 0.22f, 0.52f), new(0.56f, 0.16f, 0.22f), new(0.88f, 0.68f, 0.24f),
                new(0.48f, 0.15f, 0.20f), new(0.86f, 0.82f, 0.74f), new(0.86f, 0.72f, 0.30f),
                new(0.60f, 0.34f, 0.26f), new(0.15f, 0.08f, 0.09f), new(0.86f, 0.18f, 0.14f), new(0.94f, 0.76f, 0.16f),
                1.52f, 0.40f, false),
            new(new(0.78f, 0.42f, 0.12f), new(0.76f, 0.36f, 0.12f), new(0.36f, 0.38f, 0.42f),
                new(0.58f, 0.30f, 0.14f), new(0.26f, 0.27f, 0.30f), new(0.84f, 0.84f, 0.82f),
                new(0.56f, 0.55f, 0.52f), new(0.11f, 0.10f, 0.10f), new(0.92f, 0.42f, 0.08f), new(0.18f, 0.48f, 0.86f),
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
            float midOut = depth * 0.5f * cosP + 0.04f, midY = attachY - depth * 0.5f * sinP;
            float frontOut = depth * cosP + 0.04f, frontY = attachY - depth * sinP;

            for (var s = 0; s < stripes; s++)
            {
                float lat = -width * 0.5f + (s + 0.5f) * stripeW;
                var col = (s & 1) == 0 ? arch.AwningA : arch.AwningB;
                var basis = new Basis(wRight * (stripeW + 0.01f), slopedUp * 0.08f, slopedOut * depth);
                var origin = new Vector3(cx + wOut.X * midOut + wRight.X * lat, gy + midY, cz + wOut.Z * midOut + wRight.Z * lat);
                buf.Awning.Add(new Transform3D(basis, origin)); buf.AwningCol.Add(col);
                buf.Awning.Add(WallBox(cx, gy, cz, wRight, wOut, stripeW + 0.01f, 0.24f, 0.045f, frontY - 0.11f, frontOut, lat));
                buf.AwningCol.Add(col);
            }
            var armCol = new Color(0.20f, 0.21f, 0.24f);
            for (int side = -1; side <= 1; side += 2)
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.055f, 0.055f, frontOut, frontY - 0.02f, frontOut * 0.5f, side * (width * 0.48f)), armCol);
        }

        private static void EmitBusinessEntrance(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut,
            int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            float dw = arch.DoorWidth, half = dw * 0.5f, frameH = 2.42f;
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, frameH, 0.20f, frameH * 0.5f, 0.10f, -half - 0.05f), arch.FrameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, frameH, 0.20f, frameH * 0.5f, 0.10f, half + 0.05f), arch.FrameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw + 0.24f, 0.14f, 0.22f, frameH + 0.04f, 0.11f), arch.FrameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw + 0.04f, 0.08f, 0.18f, 2.02f, 0.11f), arch.FrameCol);

            AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.06f, 2.34f, 0.05f, 1.18f, 0.05f), arch.RecessCol);
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.22f, 0.22f, 0.05f, 2.18f, 0.09f), new Color(0.96f, 0.84f, 0.56f));
            var darkGlass = new Color(0.06f, 0.10f, 0.15f, 0.14f);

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
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.40f, 0.12f, 0.06f, 1.50f, 0.16f), new Color(0.90f, 0.10f, 0.12f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.12f, 0.40f, 0.06f, 1.50f, 0.16f), new Color(0.90f, 0.10f, 0.12f));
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

        // High-contrast 0.44m deep shadow-box display vitrines with radically distinct non-horizontal compositions per business.
        private static void EmitBusinessDisplayWindows(
            float cx, float gy, float cz, float wide, Vector3 wRight, Vector3 wOut,
            int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            float doorHalf = arch.DoorWidth * 0.5f + 0.24f;
            float flankW = (wide * 0.5f - 0.28f) - doorHalf;
            if (flankW <= 1.05f) return;

            var darkGlass = new Color(0.06f, 0.10f, 0.15f, 0.12f);
            for (int s = -1; s <= 1; s += 2)
            {
                float flankCenter = s * (doorHalf + flankW * 0.5f);
                float bayW = flankW - 0.16f;
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW + 0.08f, 0.60f, 0.44f, 0.30f, 0.22f, flankCenter), arch.PlinthCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW + 0.14f, 0.08f, 0.50f, 0.62f, 0.25f, flankCenter), arch.PlinthCol.Lightened(0.14f));
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, bayW + 0.12f, 0.10f, 0.46f, 2.08f, 0.23f, flankCenter), arch.FrameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.09f, 1.48f, 0.44f, 1.35f, 0.22f, flankCenter - bayW * 0.5f), arch.FrameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.09f, 1.48f, 0.44f, 1.35f, 0.22f, flankCenter + bayW * 0.5f), arch.FrameCol);

                AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, bayW - 0.10f, 1.38f, 0.05f, 1.35f, 0.06f, flankCenter), arch.RecessCol);
                EmitDistinctInteriorShowcase(cx, gy, cz, wRight, wOut, flankCenter, bayW - 0.18f, wordIdx, s, in arch, buf);

                buf.Glass.Add(WallBox(cx, gy, cz, wRight, wOut, bayW - 0.08f, 1.38f, 0.03f, 1.35f, 0.42f, flankCenter));
                buf.GlassCol.Add(darkGlass);

                int panes = (wordIdx == 0 || wordIdx == 3) ? (bayW > 3.2f ? 3 : 2) : (bayW > 2.6f ? 3 : 2);
                for (int m = 1; m < panes; m++)
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.055f, 1.40f, 0.08f, 1.35f, 0.44f, flankCenter - bayW * 0.5f + bayW * (m / (float)panes)), arch.FrameCol);
                if (wordIdx == 2) // Bakery warm arched wooden corner brackets framing cake pedestal
                {
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.36f, 0.24f, 0.12f, 1.92f, 0.38f, flankCenter - bayW * 0.42f), arch.FrameCol);
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.36f, 0.24f, 0.12f, 1.92f, 0.38f, flankCenter + bayW * 0.42f), arch.FrameCol);
                }
            }
        }

        private static void EmitDistinctInteriorShowcase(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut,
            float lat, float spanW, int wordIdx, int sideSign, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            var wood = new Color(0.56f, 0.36f, 0.18f);
            float q = spanW * 0.32f;
            switch (wordIdx)
            {
                case 0: // MARKET — authentic dark-oak slatted produce bins with organic small fruit/veg clusters + chalkboard sign
                    EmitMarketProduceShowcase(cx, gy, cz, wRight, wOut, lat, spanW, sideSign, buf);
                    break;

                case 1: // CLINIC
                case 5: // CHEMIST — HUGE vertical bright WHITE signboard with bold CRIMSON RED CROSS flanked by tall cyan cabinets!
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, MathF.Min(0.96f, spanW * 0.46f), 1.14f, 0.10f, 1.36f, 0.26f, lat), new Color(0.96f, 0.98f, 0.99f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.62f, 0.20f, 0.14f, 1.38f, 0.30f, lat), new Color(0.88f, 0.09f, 0.11f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.20f, 0.62f, 0.14f, 1.38f, 0.30f, lat), new Color(0.88f, 0.09f, 0.11f));
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float cabX = lat + side * (spanW * 0.38f);
                        AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.20f, 1.18f, 0.24f, 1.32f, 0.18f, cabX), new Color(0.14f, 0.36f, 0.46f));
                        AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.14f, 0.22f, 0.20f, 1.04f, 0.24f, cabX), new Color(0.18f, 0.76f, 0.84f));
                        AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.14f, 0.22f, 0.20f, 1.56f, 0.24f, cabX), new Color(0.92f, 0.96f, 0.98f));
                    }
                    break;

                case 2: // BAKERY — centered stepped golden cake pedestal (3 narrowing tiers) + staggered warm brass pendants
                    AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.56f, 0.36f, 0.28f, 0.86f, 0.22f, lat), new Color(0.38f, 0.22f, 0.11f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.46f, 0.22f, 0.24f, 1.15f, 0.25f, lat), new Color(0.96f, 0.88f, 0.66f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.30f, 0.22f, 0.22f, 1.36f, 0.25f, lat), new Color(0.90f, 0.58f, 0.16f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.16f, 0.18f, 0.18f, 1.55f, 0.25f, lat), new Color(0.86f, 0.22f, 0.24f));
                    EmitWindowPendants(cx, gy, cz, wRight, wOut, lat, spanW, new Color(1.00f, 0.82f, 0.32f), buf);
                    break;

                case 3: // CAFE — asymmetric chrome espresso tower left, 2 barstool silhouettes & teal menu plaque right + pendants
                    AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.44f, 0.56f, 0.28f, 0.94f, 0.22f, lat - q * 0.7f), new Color(0.32f, 0.18f, 0.10f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.44f, 0.48f, 0.24f, 1.44f, 0.26f, lat - q * 0.7f), new Color(0.80f, 0.84f, 0.88f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.52f, 0.66f, 0.10f, 1.42f, 0.16f, lat + q * 0.8f), new Color(0.14f, 0.54f, 0.56f));
                    AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, 0.24f, 0.42f, 0.24f, 0.86f, 0.28f, lat + q * 0.8f), wood);
                    EmitWindowPendants(cx, gy, cz, wRight, wOut, lat, spanW, new Color(1.00f, 0.76f, 0.28f), buf);
                    break;

                case 6: // DELI — tall stacked golden cheese wheels center, vertical hanging cured links left, red poster right
                    AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.34f, 0.40f, 0.26f, 0.86f, 0.22f, lat), new Color(0.74f, 0.16f, 0.16f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.44f, 0.26f, 0.24f, 1.18f, 0.25f, lat), new Color(0.95f, 0.78f, 0.16f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.32f, 0.22f, 0.22f, 1.42f, 0.25f, lat), new Color(0.96f, 0.86f, 0.32f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.14f, 0.68f, 0.14f, 1.56f, 0.24f, lat - q), new Color(0.78f, 0.24f, 0.16f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.14f, 0.54f, 0.14f, 1.62f, 0.24f, lat - q * 0.6f), new Color(0.66f, 0.18f, 0.14f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.46f, 0.72f, 0.10f, 1.44f, 0.18f, lat + q), new Color(0.92f, 0.90f, 0.84f));
                    break;

                default: // TOOLS / HARDWARE — tall vertical red rolling tool cabinet left + leaning lumber + stacked paint buckets right
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, spanW * 0.32f, 0.96f, 0.26f, 1.14f, 0.24f, lat - q), arch.MerchA);
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.22f, 1.12f, 0.14f, 1.24f, 0.18f, lat), new Color(0.86f, 0.66f, 0.34f));
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.34f, 0.38f, 0.24f, 0.88f, 0.26f, lat + q), arch.MerchB);
                    AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.28f, 0.34f, 0.22f, 1.24f, 0.26f, lat + q), new Color(0.94f, 0.72f, 0.12f));
                    break;
            }
        }

        private static void EmitWindowPendants(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, Color glowCol, ShopfrontBuffers buf)
        {
            for (int p = -1; p <= 1; p += 2)
            {
                float ox = lat + p * (spanW * 0.28f);
                float drop = p > 0 ? 0.12f : 0f;
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.03f, 0.26f + drop, 0.03f, 1.94f - drop * 0.5f, 0.28f, ox), new Color(0.14f, 0.14f, 0.16f));
                AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.24f, 0.22f, 0.24f, 1.74f - drop, 0.28f, ox), glowCol);
            }
        }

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
                case 3:
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.10f, 0.72f, 0.10f, 0.36f, propOut, sideLat), darkIron);
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.78f, 0.06f, 0.78f, 0.74f, propOut, sideLat), wood);
                    EmitCafeChair(cx, walkTopY, cz, wRight, wOut, propOut, sideLat - 0.62f, darkIron, wood, buf);
                    EmitCafeChair(cx, walkTopY, cz, wRight, wOut, propOut, sideLat + 0.62f, darkIron, wood, buf);
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut, -sideLat, arch.AwningA, new Color(0.16f, 0.17f, 0.20f), buf);
                    break;
                case 0:
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.15f, sideLat, wood, arch.MerchA, buf);
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.15f, sideLat - 0.86f, wood, arch.MerchB, buf);
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.15f, -sideLat, wood, new Color(0.74f, 0.46f, 0.16f), buf);
                    break;
                case 2:
                    EmitPlanterBox(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, sideLat, wood, buf);
                    EmitPlanterBox(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, -sideLat, wood, buf);
                    break;
                case 6:
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut, sideLat, arch.AwningA, new Color(0.15f, 0.16f, 0.18f), buf);
                    EmitProduceCrate(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, -sideLat, wood, arch.MerchB, buf);
                    break;
                case 1:
                case 5:
                    EmitAFrameSign(cx, walkTopY, cz, wRight, wOut, propOut, sideLat, arch.AwningA, new Color(0.92f, 0.94f, 0.96f), buf);
                    EmitPlanterBox(cx, walkTopY, cz, wRight, wOut, propOut - 0.18f, -sideLat, new Color(0.74f, 0.74f, 0.72f), buf);
                    break;
                default:
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.82f, 0.56f, 0.54f, 0.28f, propOut - 0.18f, sideLat), arch.MerchA);
                    AddPropBox(buf, WallBox(cx, walkTopY, cz, wRight, wOut, 0.74f, 0.42f, 0.58f, 0.21f, propOut - 0.18f, -sideLat), wood);
                    break;
            }
        }

        private static void EmitCafeChair(float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color frame, Color seat, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.42f, 0.06f, 0.42f, 0.44f, outM, lat), seat);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.36f, 0.42f, 0.36f, 0.21f, outM, lat), frame);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.06f, 0.44f, 0.42f, 0.66f, outM, lat + (lat >= 0f ? 0.18f : -0.18f)), frame);
        }

        private static void EmitMarketProduceShowcase(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, float lat, float spanW, int sideSign, ShopfrontBuffers buf)
        {
            var oakDark = new Color(0.28f, 0.18f, 0.10f);
            var oakRail = new Color(0.46f, 0.31f, 0.17f);
            var burlap = new Color(0.64f, 0.56f, 0.40f);
            float binW = MathF.Min(0.76f, spanW * 0.30f);
            float q = spanW * 0.32f;

            // 3 distinct framed timber produce stands (left orchard apples, center burlap/citrus, right leafy greens)
            Color[] toneA = { new(0.56f, 0.14f, 0.13f), new(0.74f, 0.44f, 0.14f), new(0.22f, 0.42f, 0.20f) };
            Color[] toneB = { new(0.68f, 0.24f, 0.15f), new(0.80f, 0.62f, 0.20f), new(0.32f, 0.50f, 0.24f) };
            float[] standH = { 0.48f, 0.36f, 0.54f };
            float[] xOffs = { lat - q, lat, lat + q };

            for (int b = 0; b < 3; b++)
            {
                float bx = xOffs[b], h = standH[b], topY = 0.66f + h;
                // Recessed dark stand core + timber corner legs + slatted front lip rim
                AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, binW - 0.06f, h, 0.26f, 0.66f + h * 0.5f, 0.22f, bx), oakDark);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, binW + 0.02f, 0.065f, 0.30f, topY, 0.24f, bx), oakRail);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.045f, h + 0.12f, 0.29f, 0.66f + h * 0.5f + 0.04f, 0.23f, bx - binW * 0.48f), oakRail);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.045f, h + 0.12f, 0.29f, 0.66f + h * 0.5f + 0.04f, 0.23f, bx + binW * 0.48f), oakRail);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, binW - 0.02f, 0.05f, 0.04f, 0.66f + h * 0.45f, 0.36f, bx), oakRail.Lightened(0.08f));

                // Multi-piece varied-height organic fruit/veg mounds resting inside timber rim (ZERO solid neon blocks!)
                float subW = MathF.Max(0.12f, binW * 0.28f);
                AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, subW, 0.15f, 0.16f, topY + 0.08f, 0.24f, bx - subW * 0.95f), toneA[b]);
                AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, subW * 1.1f, 0.21f, 0.18f, topY + 0.11f, 0.22f, bx - subW * 0.10f), toneB[b]);
                AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, subW * 0.95f, 0.14f, 0.16f, topY + 0.07f, 0.26f, bx + subW * 0.88f), toneA[b].Darkened(0.08f));
                AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, subW * 0.78f, 0.13f, 0.14f, topY + 0.23f, 0.21f, bx + subW * 0.22f), b == 1 ? burlap : toneA[b].Lightened(0.06f));
            }

            // Wooden-framed dark slate chalkboard price sign mounted above the center produce stand
            float boardY = sideSign < 0 ? 1.66f : 1.58f;
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.52f, 0.36f, 0.05f, boardY, 0.24f, lat), oakRail);
            AddInterior(buf, WallBox(cx, gy, cz, wRight, wOut, 0.44f, 0.28f, 0.06f, boardY, 0.25f, lat), new Color(0.12f, 0.14f, 0.13f));
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.30f, 0.035f, 0.065f, boardY + 0.06f, 0.26f, lat), new Color(0.86f, 0.84f, 0.76f));
            AddLit(buf, WallBox(cx, gy, cz, wRight, wOut, 0.22f, 0.03f, 0.065f, boardY - 0.04f, 0.26f, lat - 0.03f), new Color(0.76f, 0.74f, 0.66f));
        }

        private static void EmitProduceCrate(float cx, float y, float cz, Vector3 r, Vector3 o, float outM, float lat, Color wood, Color produce, ShopfrontBuffers buf)
        {
            var darkWood = wood.Darkened(0.32f);
            var rimWood = wood.Lightened(0.08f);
            // Slatted timber box: dark recessed cavity + horizontal side slats + corner posts
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.68f, 0.40f, 0.46f, 0.20f, outM, lat), darkWood);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.74f, 0.08f, 0.52f, 0.06f, outM, lat), wood);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.74f, 0.08f, 0.52f, 0.22f, outM, lat), rimWood);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.74f, 0.08f, 0.52f, 0.38f, outM, lat), wood);
            for (int sx = -1; sx <= 1; sx += 2)
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.06f, 0.44f, 0.53f, 0.22f, outM, lat + sx * 0.34f), rimWood);
            // Small multi-piece organic produce mounds (replaces single flat neon cuboid!)
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.20f, 0.14f, 0.18f, 0.46f, outM - 0.05f, lat - 0.16f), produce);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.22f, 0.18f, 0.20f, 0.48f, outM + 0.04f, lat + 0.02f), produce.Lightened(0.08f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.18f, 0.13f, 0.18f, 0.45f, outM - 0.03f, lat + 0.18f), produce.Darkened(0.10f));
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
    }
}
