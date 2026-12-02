// GodotInteriorDresser.RetailStock.cs — Realistic post-outbreak retail shelf merchandise,
// price-rail strips, checkout POS/conveyor details, muted cooler stock, and aisle-end supply pallets.
// All pieces batch into the existing _propMesh MultiMesh (zero extra draw calls, SrgbToLinear colors).

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private static readonly Color KraftWarm = new(0.45f, 0.36f, 0.25f);
        private static readonly Color KraftPale = new(0.52f, 0.45f, 0.34f);
        private static readonly Color KraftDark = new(0.35f, 0.28f, 0.20f);
        private static readonly Color KraftTape = new(0.27f, 0.21f, 0.15f);
        private static readonly Color TinSilver = new(0.54f, 0.56f, 0.57f);
        private static readonly Color TinOlive = new(0.31f, 0.34f, 0.27f);
        private static readonly Color TinSlate = new(0.34f, 0.37f, 0.40f);
        private static readonly Color TinCream = new(0.56f, 0.53f, 0.46f);
        private static readonly Color BottleGreen = new(0.14f, 0.22f, 0.16f);
        private static readonly Color BottleAmber = new(0.29f, 0.19f, 0.11f);
        private static readonly Color BottleCap = new(0.17f, 0.17f, 0.18f);
        private static readonly Color BoxCream = new(0.55f, 0.52f, 0.45f);
        private static readonly Color BoxSage = new(0.34f, 0.39f, 0.34f);
        private static readonly Color BoxClay = new(0.45f, 0.31f, 0.26f);
        private static readonly Color BoxDenim = new(0.30f, 0.35f, 0.40f);
        private static readonly Color BoxCharcoal = new(0.25f, 0.25f, 0.26f);
        private static readonly Color PriceRailSlate = new(0.22f, 0.25f, 0.28f);
        private static readonly Color ShelfTimberDeck = new(0.45f, 0.32f, 0.20f);
        private static readonly Color ConveyorRubber = new(0.11f, 0.11f, 0.12f);
        private static readonly Color PalletWood = new(0.39f, 0.30f, 0.20f);

        private void EmitCanonicalShelfUnit(ref int pCount, Basis basis, Vector3 pos, float sx, float sy, float sz, Vector3 local)
        {
            var h = Math.Clamp(sy, 1.15f, 1.48f);
            var cat = _shelfCategorySeq++;
            var yLow = 0.22f; var yMid = h * 0.52f; var yTop = h * 0.84f;
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.47f, h * 0.5f, 0f), new Vector3(0.05f, h, sz * 0.94f), GondolaSteel, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.47f, h * 0.5f, 0f), new Vector3(0.05f, h, sz * 0.94f), GondolaSteel, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.5f, 0f), new Vector3(sx * 0.90f, h * 0.92f, 0.04f), GondolaSteel, local);
            EmitShelfDeckWithRails(ref pCount, basis, pos, sx * 0.92f, sz * 0.92f, yLow, local);
            EmitShelfDeckWithRails(ref pCount, basis, pos, sx * 0.92f, sz * 0.90f, yMid, local);
            EmitShelfDeckWithRails(ref pCount, basis, pos, sx * 0.92f, sz * 0.86f, yTop, local);

            PopulateOrientedShelfStock(ref pCount, basis, pos, sx * 0.86f, sz * 0.82f, yLow + 0.02f, yMid + 0.02f, yTop + 0.02f, cat, local);
        }

        private void EmitShelfDeckWithRails(ref int pCount, Basis basis, Vector3 pos, float deckW, float deckD, float deckY, Vector3 local)
        {
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, deckY, 0f), new Vector3(deckW, 0.036f, deckD), ShelfTimberDeck, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, deckY, deckD * 0.5f + 0.008f), new Vector3(deckW, 0.024f, 0.014f), PriceRailSlate, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, deckY, -(deckD * 0.5f + 0.008f)), new Vector3(deckW, 0.024f, 0.014f), PriceRailSlate, local);
        }

        private void EmitOpenRetailGondola(
            ref int pCount, Basis bRot, Vector3 origin, float x, float z, float shW, int variant,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            GetInteriorPropBounds(maxX, maxZ, KitPropWallInsetM, out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            var rMinX = MathF.Max(rCx - rw * 0.5f + 0.30f, bMinX); var rMaxX = MathF.Min(rCx + rw * 0.5f - 0.30f, bMaxX);
            var rMinZ = MathF.Max(rCz - rd * 0.5f + 0.30f, bMinZ); var rMaxZ = MathF.Min(rCz + rd * 0.5f - 0.30f, bMaxZ);
            var cx = x; var cz = z;
            if (!TryFitPropInsideFloor(ref cx, ref cz, shW * 0.5f, 0.30f, rCx, rCz, rMinX, rMaxX, rMinZ, rMaxZ, 0.90f)) return;
            var worldBase = origin + bRot * new Vector3(cx, GetPropFloorBaseY(), cz);
            var local = new Vector3(cx, 0f, cz);
            var d = 0.56f;
            EmitOrientedSubBox(ref pCount, bRot, worldBase, new Vector3(-shW * 0.48f, 0.69f, 0f), new Vector3(0.05f, 1.38f, d), GondolaSteel, local);
            EmitOrientedSubBox(ref pCount, bRot, worldBase, new Vector3(shW * 0.48f, 0.69f, 0f), new Vector3(0.05f, 1.38f, d), GondolaSteel, local);
            EmitOrientedSubBox(ref pCount, bRot, worldBase, new Vector3(0f, 0.70f, 0f), new Vector3(shW * 0.94f, 1.28f, 0.04f), GondolaSteel, local);
            EmitShelfDeckWithRails(ref pCount, bRot, worldBase, shW * 0.94f, 0.54f, 0.18f, local);
            EmitShelfDeckWithRails(ref pCount, bRot, worldBase, shW * 0.94f, 0.52f, 0.62f, local);
            EmitShelfDeckWithRails(ref pCount, bRot, worldBase, shW * 0.94f, 0.48f, 1.04f, local);

            PopulateOrientedShelfStock(ref pCount, bRot, worldBase, shW * 0.88f, 0.46f, 0.20f, 0.64f, 1.06f, variant, local);
        }

        private void PopulateOrientedShelfStock(
            ref int pCount, Basis b, Vector3 pos, float usableW, float usableD,
            float yLow, float yMid, float yTop, int seed, Vector3 local)
        {
            var flip = (seed & 1) == 0 ? 1f : -1f;
            var zFront = usableD * 0.24f; var zBack = -usableD * 0.24f;

            // Lower bay: corrugated cardboard bulk cartons (realistic heavy-goods bottom shelf).
            EmitCardboardCarton(ref pCount, b, pos, -usableW * 0.28f * flip, yLow, zFront, 0.30f, 0.20f, 0.20f, KraftWarm, local);
            EmitCardboardCarton(ref pCount, b, pos, usableW * 0.22f * flip, yLow, zBack, 0.26f, 0.18f, 0.19f, KraftPale, local);

            // Middle bay: staggered partially-looted canned goods & dark glass bottle clusters.
            var midStyle = seed % 3;
            if (midStyle == 0)
            {
                EmitCannedCluster(ref pCount, b, pos, -usableW * 0.26f * flip, yMid, zFront, seed, local);
                EmitDryGoodsRow(ref pCount, b, pos, usableW * 0.22f * flip, yMid, zBack, seed + 1, local);
            }
            else if (midStyle == 1)
            {
                EmitBottleCluster(ref pCount, b, pos, -usableW * 0.24f * flip, yMid, zFront, seed, local);
                EmitCannedCluster(ref pCount, b, pos, usableW * 0.24f * flip, yMid, zBack, seed + 2, local);
            }
            else
            {
                EmitDryGoodsRow(ref pCount, b, pos, -usableW * 0.25f * flip, yMid, zFront, seed + 2, local);
                EmitCardboardCarton(ref pCount, b, pos, usableW * 0.26f * flip, yMid, zBack, 0.24f, 0.17f, 0.18f, KraftDark, local);
            }

            // Top bay: thin upright muted dry-goods boxes, bottles, or lone ration carton with looted empty bay.
            if ((seed & 2) == 0)
            {
                EmitDryGoodsRow(ref pCount, b, pos, -usableW * 0.26f * flip, yTop, zBack, seed, local);
                EmitBottleCluster(ref pCount, b, pos, usableW * 0.26f * flip, yTop, zFront, seed + 1, local);
            }
            else
            {
                EmitCannedCluster(ref pCount, b, pos, -usableW * 0.22f * flip, yTop, zBack, seed + 1, local);
                EmitCardboardCarton(ref pCount, b, pos, usableW * 0.28f * flip, yTop, zFront, 0.25f, 0.16f, 0.18f, KraftWarm, local);
            }
        }

        private void EmitCardboardCarton(
            ref int pCount, Basis b, Vector3 pos, float x, float baseY, float z,
            float w, float h, float d, Color col, Vector3 local)
        {
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(x, baseY + h * 0.5f, z), new Vector3(w, h, d), col, local);
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(x, baseY + h + 0.005f, z), new Vector3(w * 0.96f, 0.010f, 0.045f), KraftTape, local);
        }

        private void EmitCannedCluster(ref int pCount, Basis b, Vector3 pos, float cx, float baseY, float cz, int seed, Vector3 local)
        {
            var cA = (seed & 1) == 0 ? TinSilver : TinOlive;
            var cB = (seed & 2) == 0 ? TinSlate : TinCream;
            // Shallow corrugated display tray holding matte aluminum/olive/slate canned rations.
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx, baseY + 0.028f, cz), new Vector3(0.32f, 0.056f, 0.20f), KraftDark, local);
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx - 0.095f, baseY + 0.095f, cz - 0.032f), new Vector3(0.084f, 0.13f, 0.084f), cA, local);
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx, baseY + 0.095f, cz + 0.028f), new Vector3(0.084f, 0.13f, 0.084f), cB, local);
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx + 0.095f, baseY + 0.090f, cz - 0.024f), new Vector3(0.082f, 0.12f, 0.082f), TinSilver, local);
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx - 0.045f, baseY + 0.215f, cz - 0.010f), new Vector3(0.080f, 0.11f, 0.080f), cA, local);
        }

        private void EmitBottleCluster(ref int pCount, Basis b, Vector3 pos, float cx, float baseY, float cz, int seed, Vector3 local)
        {
            var glassA = (seed & 1) == 0 ? BottleGreen : BottleAmber;
            var glassB = (seed & 1) == 0 ? BottleAmber : BottleGreen;
            // Low kraft/charcoal 6-pack carrier tray with slender dark glass bottles rising above rim.
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx, baseY + 0.052f, cz), new Vector3(0.28f, 0.104f, 0.17f), KraftWarm, local);
            for (var i = 0; i < 3; i++)
            {
                var ox = (i - 1) * 0.082f;
                var oz = (i == 1 ? 0.032f : -0.024f);
                var bh = i == 1 ? 0.24f : 0.21f;
                var col = i == 2 ? glassB : glassA;
                EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx + ox, baseY + bh * 0.5f, cz + oz), new Vector3(0.066f, bh, 0.066f), col, local);
                EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx + ox, baseY + bh + 0.020f, cz + oz), new Vector3(0.032f, 0.040f, 0.032f), BottleCap, local);
            }
        }

        private void EmitDryGoodsRow(ref int pCount, Basis b, Vector3 pos, float cx, float baseY, float cz, int seed, Vector3 local)
        {
            var c1 = (seed % 3) switch { 0 => BoxCream, 1 => BoxSage, _ => BoxDenim };
            var c2 = (seed % 3) switch { 0 => BoxClay, 1 => BoxCream, _ => BoxCharcoal };
            // Slender upright muted grocery/dry-goods boxes (varied heights, thin depth, subtle stagger).
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx - 0.135f, baseY + 0.125f, cz - 0.018f), new Vector3(0.135f, 0.25f, 0.072f), c1, local);
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx + 0.005f, baseY + 0.100f, cz + 0.018f), new Vector3(0.125f, 0.20f, 0.068f), c2, local);
            EmitOrientedSubBox(ref pCount, b, pos, new Vector3(cx + 0.145f, baseY + 0.115f, cz - 0.012f), new Vector3(0.120f, 0.23f, 0.066f), BoxCharcoal, local);
        }

        private void EmitCanonicalCheckoutCounter(ref int pCount, Basis basis, Vector3 pos, float sx, float sy, float sz, Vector3 local)
        {
            var h = MathF.Min(sy, 0.88f);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.46f, 0f), new Vector3(sx * 0.94f, h * 0.88f, sz * 0.86f), WoodEspresso, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.94f, 0f), new Vector3(sx + 0.06f, 0.06f, sz + 0.06f), CounterSlate, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.72f, sz * 0.50f), new Vector3(sx * 0.92f, 0.045f, 0.045f), SteelTrim, local);
            // Conveyor belt strip + glass scanner pad + muted dark POS monitor + kraft bags.
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.16f, h + 0.012f, 0.02f), new Vector3(sx * 0.46f, 0.024f, sz * 0.52f), ConveyorRubber, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.06f, h + 0.016f, 0.02f), new Vector3(0.16f, 0.020f, 0.18f), TinSilver, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.26f, h + 0.12f, -sz * 0.12f), new Vector3(0.30f, 0.22f, 0.24f), GondolaSteel, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.26f, h + 0.27f, -sz * 0.16f), new Vector3(0.26f, 0.17f, 0.04f), ScreenDark, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.36f, h + 0.055f, -sz * 0.14f), new Vector3(0.18f, 0.10f, 0.14f), KraftWarm, local);
        }

        private void EmitLShapedCheckoutCounter(
            ref int pCount, Basis bRot, Vector3 origin, float x, float z, float cntW,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            EmitPropBox(ref pCount, bRot, origin, x, 0f, z, cntW, 0.84f, 0.62f, WoodEspresso, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x, 0.84f, z, cntW + 0.08f, 0.06f, 0.68f, CounterSlate, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x + cntW * 0.38f, 0f, z - 0.60f, 0.56f, 0.84f, 0.68f, WoodEspresso, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x + cntW * 0.38f, 0.84f, z - 0.60f, 0.62f, 0.06f, 0.72f, CounterSlate, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x - 0.06f, 0.68f, z + 0.38f, cntW * 0.90f, 0.045f, 0.045f, SteelTrim, rCx, rCz, rw, rd, maxX, maxZ);
            // Conveyor belt strip + scanner plate + matte dark POS terminal + folded kraft grocery bags.
            EmitPropBox(ref pCount, bRot, origin, x + cntW * 0.14f, 0.90f, z + 0.02f, cntW * 0.44f, 0.024f, 0.34f, ConveyorRubber, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x - cntW * 0.04f, 0.90f, z + 0.02f, 0.18f, 0.022f, 0.22f, TinSilver, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x - cntW * 0.24f, 0.90f, z - 0.06f, 0.34f, 0.22f, 0.26f, MetalDark, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x - cntW * 0.24f, 1.12f, z - 0.14f, 0.26f, 0.18f, 0.04f, ScreenDark, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x + cntW * 0.38f, 0.90f, z - 0.56f, 0.24f, 0.12f, 0.18f, KraftPale, rCx, rCz, rw, rd, maxX, maxZ);
        }

        private void EmitWallCooler(
            ref int pCount, Basis bRot, Vector3 origin, float x, float z, float cw,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            EmitPropBox(ref pCount, bRot, origin, x, 0f, z, cw, 1.44f, 0.56f, MetalDark, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x, 1.32f, z + 0.27f, cw * 0.92f, 0.08f, 0.04f, CounterSlate, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x, 0.22f, z + 0.26f, cw * 0.88f, 1.04f, 0.04f, CoolerGlass, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x, 0.22f, z + 0.29f, 0.045f, 1.04f, 0.04f, SteelTrim, rCx, rCz, rw, rd, maxX, maxZ);
            // Subtle muted cooler shelf silhouettes behind glass (no saturated neon blocks).
            EmitPropBox(ref pCount, bRot, origin, x - cw * 0.25f, 0.72f, z + 0.25f, 0.16f, 0.16f, 0.04f, BottleGreen, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x + cw * 0.23f, 0.72f, z + 0.25f, 0.16f, 0.14f, 0.04f, TinCream, rCx, rCz, rw, rd, maxX, maxZ);
        }

        private void EmitSalesFloorEndcapPallet(
            ref int pCount, Basis bRot, Vector3 origin, float px, float pz,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            // Low weathered wood pallet + stacked corrugated kraft supply cartons & canned ration tray at aisle end.
            EmitPropBox(ref pCount, bRot, origin, px, 0f, pz, 0.92f, 0.10f, 0.74f, PalletWood, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, px - 0.20f, 0.10f, pz - 0.08f, 0.38f, 0.28f, 0.34f, KraftWarm, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, px + 0.22f, 0.10f, pz + 0.06f, 0.34f, 0.22f, 0.32f, KraftPale, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, px - 0.18f, 0.38f, pz - 0.06f, 0.30f, 0.20f, 0.26f, KraftDark, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, px + 0.20f, 0.32f, pz + 0.06f, 0.26f, 0.08f, 0.22f, TinSlate, rCx, rCz, rw, rd, maxX, maxZ);
        }

        // ---- R3-8 (#17): Per-building occupied 2D AABB footprint collision guard + clean residential furniture fallbacks ----
        private readonly System.Collections.Generic.List<(float MinX, float MaxX, float MinZ, float MaxZ)> _occupiedBoxes = new(128);

        private bool OverlapsAnyOccupied(float cx, float cz, float halfW, float halfD, float pad = 0.25f)
        {
            float aMinX = cx - halfW - pad, aMaxX = cx + halfW + pad, aMinZ = cz - halfD - pad, aMaxZ = cz + halfD + pad;
            for (var i = 0; i < _occupiedBoxes.Count; i++)
            {
                var b = _occupiedBoxes[i];
                if (aMinX < b.MaxX && aMaxX > b.MinX && aMinZ < b.MaxZ && aMaxZ > b.MinZ) return true;
            }
            return false;
        }

        private void RecordOccupiedBox(float cx, float cz, float halfW, float halfD)
        {
            if (_occupiedBoxes.Count < 256)
                _occupiedBoxes.Add((cx - halfW, cx + halfW, cz - halfD, cz + halfD));
        }

        private static bool IsRetailShelfOrFixtureId(string propKeyOrId)
        {
            if (string.IsNullOrWhiteSpace(propKeyOrId)) return false;
            var n = propKeyOrId.ToLowerInvariant();
            if (n.Contains("barprepcounter")) return false;
            return n.Contains("shop_") || n.Contains("shopfittings") || n.Contains("supermarket")
                || n.Contains("gondola") || n.Contains("goodsshelf") || n.Contains("jarshelf")
                || n.Contains("candisplay") || n.Contains("marketstand") || n.Contains("displaycooler")
                || n.Contains("multideckcanfridge") || n.Contains("checkoutregister") || n.Contains("postouch")
                || n.Contains("cash_register") || n.Contains("pos_terminal") || n.Contains("grocery")
                || n.Contains("cooler") || n.Contains("drinks_stand") || n.Contains("can_display");
        }

        private void EmitResidentialBookcase(ref int pCount, Basis basis, Vector3 pos, float sx, float sy, float sz, Vector3 local)
        {
            var h = Math.Clamp(sy, 0.76f, 0.84f);
            var d = MathF.Min(sz, 0.42f);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.5f, -d * 0.44f), new Vector3(sx, h, 0.04f), WoodEspresso, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.47f, h * 0.5f, 0f), new Vector3(0.05f, h, d), WoodWalnut, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.47f, h * 0.5f, 0f), new Vector3(0.05f, h, d), WoodWalnut, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, 0.24f, 0f), new Vector3(sx * 0.92f, 0.04f, d * 0.90f), WoodOak, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.54f, 0f), new Vector3(sx * 0.92f, 0.04f, d * 0.90f), WoodOak, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h - 0.02f, 0f), new Vector3(sx, 0.05f, d), WoodWalnut, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.18f, h * 0.56f + 0.11f, 0.02f), new Vector3(MathF.Min(0.28f, sx * 0.28f), 0.20f, d * 0.56f), StockCrimsonBox, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.16f, h * 0.56f + 0.10f, 0.02f), new Vector3(MathF.Min(0.26f, sx * 0.26f), 0.18f, d * 0.54f), StockCobaltBox, local);
        }

        private void EmitResidentialTableOrCounter(ref int pCount, Basis basis, Vector3 pos, float sx, float sy, float sz, Vector3 local)
        {
            var h = Math.Clamp(sy, 0.72f, 0.90f);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.46f, 0f), new Vector3(sx * 0.92f, h * 0.88f, sz * 0.88f), WoodWalnut, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.94f, 0f), new Vector3(sx, 0.06f, sz), WoodOak, local);
        }

        private static bool IsUpperFloorRoom(string roomId) =>
            roomId != null && (roomId.StartsWith("l1", StringComparison.OrdinalIgnoreCase) || roomId.StartsWith("l2", StringComparison.OrdinalIgnoreCase));

        private static RoomFunction ClassifyRoomFunction(string roomId, float rw, float rd, string archetype, int index, bool isShop)
        {
            var k = (roomId ?? "").ToLowerInvariant();
            var aspect = MathF.Max(rw, rd) / MathF.Max(0.5f, MathF.Min(rw, rd));
            if (k.Contains("corr") || k.Contains("hall") || k.Contains("stair") || (aspect >= 2.7f && MathF.Min(rw, rd) < 2.4f)) return RoomFunction.Corridor;
            if (k.Contains("bath") || k.Contains("rest") || k.Contains("wc") || k.Contains("util") || (rw < 2.6f && rd < 2.6f)) return RoomFunction.Restroom;
            if (k.Contains("store") || k.Contains("stock") || k.Contains("back") || k.Contains("ware")) return RoomFunction.Storage;
            if (k.Contains("office") || k.Contains("study") || k.Contains("exam") || k.Contains("consult")) return RoomFunction.Study;
            if (k.Contains("kitch") || k.Contains("din") || k.Contains("break")) return RoomFunction.Kitchen;
            if (k.Contains("bed") || k.Contains("ward") || k.Contains("sleep")) return (index & 1) == 0 ? RoomFunction.BedroomA : RoomFunction.BedroomB;
            if (k.Contains("living") || k.Contains("lounge") || k.Contains("wait") || k.Contains("shop")) return RoomFunction.Living;
            if (isShop) return (index % 4) switch { 0 => RoomFunction.Storage, 1 => RoomFunction.Study, 2 => RoomFunction.Restroom, _ => RoomFunction.Study };
            return (index % 5) switch { 0 => RoomFunction.BedroomA, 1 => RoomFunction.Study, 2 => RoomFunction.Kitchen, 3 => RoomFunction.BedroomB, _ => RoomFunction.Living };
        }

        private static (Color Floor, Color Carpet) PickRoomFloorColors(RoomFunction fn) => fn switch
        {
            RoomFunction.Study => (new Color(0.45f, 0.34f, 0.22f), OfficeCarpetBlue),
            RoomFunction.Living => (new Color(0.36f, 0.26f, 0.18f), new Color(0.34f, 0.15f, 0.14f)),
            RoomFunction.BedroomA => (new Color(0.31f, 0.24f, 0.17f), new Color(0.18f, 0.23f, 0.30f)),
            RoomFunction.BedroomB => (new Color(0.34f, 0.27f, 0.20f), new Color(0.20f, 0.27f, 0.22f)),
            RoomFunction.Kitchen => (new Color(0.38f, 0.39f, 0.37f), Colors.Transparent),
            _ => (StorageConcrete, Colors.Transparent)
        };

        private bool TryClaimFurnitureSpot(float cx, float cz, float halfW, float halfD, float pad = 0.14f)
        {
            if (OverlapsAnyOccupied(cx, cz, halfW, halfD, pad)) return false;
            RecordOccupiedBox(cx, cz, halfW, halfD);
            return true;
        }

        private void EmitWaitingLoungeGrouping(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var benchW = MathF.Min(1.48f, rw * 0.52f); var bz = cz - rd * 0.16f;
            if (TryClaimFurnitureSpot(cx - rw * 0.06f, bz, benchW * 0.5f, 0.28f))
            {
                EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.06f, 0f, bz, benchW, 0.38f, 0.54f, SofaCharcoal, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.06f, 0.38f, bz - 0.21f, benchW, 0.36f, 0.12f, SofaCharcoal.Darkened(0.14f), cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.06f, 0.38f, bz + 0.04f, benchW * 0.88f, 0.07f, 0.42f, CushionLinen, cx, cz, rw, rd, maxX, maxZ);
            }
            var tw = MathF.Min(0.86f, rw * 0.34f);
            if (TryClaimFurnitureSpot(cx - rw * 0.04f, cz + rd * 0.18f, tw * 0.5f, 0.24f, 0.10f))
                EmitLeggedTable(ref pCount, bRot, origin, cx - rw * 0.04f, cz + rd * 0.18f, tw, 0.44f, 0.48f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            var px = cx + rw * 0.32f; var pz = cz - rd * 0.20f;
            if (TryClaimFurnitureSpot(px, pz, 0.23f, 0.23f, 0.10f))
            {
                EmitPropBox(ref pCount, bRot, origin, px, 0f, pz, 0.38f, 0.40f, 0.38f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, px, 0.40f, pz, 0.46f, 0.34f, 0.46f, new Color(0.19f, 0.34f, 0.18f), cx, cz, rw, rd, maxX, maxZ);
            }
        }

        private void EmitRearAlcoveBenchAndCabinet(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var alongX = rw >= rd; var span = alongX ? rw : rd;
            var slim = MathF.Min(0.44f, (alongX ? rd : rw) * 0.42f);
            var cabLen = MathF.Min(1.25f, span * 0.32f); var off = span * 0.24f;
            var ox = alongX ? off : 0f; var oz = alongX ? 0f : off;
            var cw = alongX ? cabLen : slim; var cd = alongX ? slim : cabLen;
            var pw = alongX ? 0.42f : slim; var pd = alongX ? slim : 0.42f;
            var fw = alongX ? 0.46f : slim; var fd = alongX ? slim : 0.46f;
            EmitPropBox(ref pCount, bRot, origin, cx - ox, 0f, cz - oz, cw, 0.78f, cd, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - ox, 0.78f, cz - oz, cw + 0.04f, 0.05f, cd + 0.04f, CounterSlate, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + ox, 0f, cz + oz, pw, 0.42f, pd, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + ox, 0.42f, cz + oz, fw, 0.32f, fd, new Color(0.19f, 0.34f, 0.18f), cx, cz, rw, rd, maxX, maxZ);
        }

        private bool TryFindExternalCutawayBuilding(out int buildingIdx, out MeshInstance3D cutNode)
        {
            buildingIdx = -1;
            cutNode = _world != null && _world.LoadedKitCount > 0 ? FindCutawayMeshNode(_interiorsRoot?.GetParent()) : null;
            if (cutNode == null || _scene?.Buildings == null) return false;
            var cp = cutNode.GlobalPosition;
            var bestD2 = 144f;
            for (var i = 0; i < _scene.Buildings.Count; i++)
            {
                var b = _scene.Buildings[i];
                float dx = b.X - cp.X, dz = b.Z - cp.Z, d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; buildingIdx = i; }
            }
            return buildingIdx >= 0;
        }

        private static float ExtractKitCutawayYaw(MeshInstance3D cut)
        {
            var bz = cut.GlobalTransform.Basis.Z;
            return MathF.Atan2(bz.X, bz.Z) - MathF.PI;
        }

        private void ResolveCutawayBuildingFrame(
            int buildingIdx, WorldSimBuildingMeta b, MeshInstance3D knownCut,
            out Vector3 groundOrigin, out float yaw, out float w, out float d, out MeshInstance3D cut)
        {
            ResolvedKitBounds kb = default;
            var useKit = (_host?.EnterableBuildings != null && _host.EnterableBuildings.TryGetResolvedBuildingBounds(buildingIdx, out kb))
                || BuildingWallSegmentBuilder.TryResolveKitBounds(_host, _world, buildingIdx, b, out kb);
            float bx = useKit ? kb.Origin.X : b.X, bz = useKit ? kb.Origin.Z : b.Z;
            yaw = useKit ? kb.YawRad : b.YawRad;
            w = Math.Clamp(useKit ? kb.WidthM : b.Width, 4.5f, 24f);
            d = Math.Clamp(useKit ? kb.DepthM : b.Depth, 4.5f, 24f);
            var groundY = SampleFootprintMaxTerrain(bx, bz, w * 0.5f, d * 0.5f);

            cut = knownCut ?? (_world != null && _world.LoadedKitCount > 0 ? FindCutawayMeshNode(_interiorsRoot?.GetParent()) : null);
            if (cut != null && !cut.IsQueuedForDeletion())
            {
                var cp = cut.GlobalPosition;
                float dx = cp.X - b.X, dz = cp.Z - b.Z;
                if (dx * dx + dz * dz <= 144f) { bx = cp.X; bz = cp.Z; groundY = cp.Y; yaw = ExtractKitCutawayYaw(cut); }
                else cut = null;
            }
            groundOrigin = new Vector3(bx, groundY, bz);
        }

        private int FindBuildingStrictlyContainingXZ(Vector2 pXZ)
        {
            var buildings = _scene.Buildings;
            for (var i = 0; i < buildings.Count; i++)
                if (BuildingWallSegmentBuilder.ContainsBuildingXZ(buildings[i], pXZ, -0.05f)) return i;
            return -1;
        }

        private int FindBuildingContainingFocus(Vector2 focusXZ)
        {
            var bestIdx = -1; var bestDistSq = float.MaxValue;
            var buildings = _scene.Buildings;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var dSq = (b.X - focusXZ.X) * (b.X - focusXZ.X) + (b.Z - focusXZ.Y) * (b.Z - focusXZ.Y);
                var triggerR = Math.Clamp(MathF.Max(b.Width, b.Depth) * 0.65f, 5.5f, 12.0f);
                var inside = BuildingWallSegmentBuilder.ContainsBuildingXZ(b, focusXZ, 1.5f);
                if ((inside || dSq <= triggerR * triggerR) && dSq < bestDistSq) { bestDistSq = dSq; bestIdx = i; }
            }
            return bestIdx;
        }

        private int PickBestBuildingForArchetype(string archetype, Vector2 focus, HashSet<int> used)
        {
            if (_scene?.Buildings == null || _scene.Buildings.Count == 0) return -1;
            var wantCommercial = archetype == "corner-shop" || archetype == "clinic";
            var bestIdx = -1; var bestScore = float.MaxValue;
            for (var i = 0; i < _scene.Buildings.Count; i++)
            {
                if (used.Contains(i)) continue;
                var b = _scene.Buildings[i];
                var dist = MathF.Sqrt((b.X - focus.X) * (b.X - focus.X) + (b.Z - focus.Y) * (b.Z - focus.Y));
                var isComm = (b.Use ?? "").Contains("Commercial", StringComparison.OrdinalIgnoreCase);
                var score = dist + ((isComm == wantCommercial) ? 0f : 40f);
                if (score < bestScore) { bestScore = score; bestIdx = i; }
            }
            return bestIdx;
        }

        private void RunCutawayFurnishingSelfTest()
        {
            if (_loader == null || _propMesh == null || _slabMesh == null) return;
            var houseOk = ProbeArchetypeFurnishing("house-two-storey", 11.0f, 9.5f, 0.72f, true, out var houseCount, out var houseOverlaps, out var houseRetail, out var houseTallGrid, out var houseWallClips);
            var shopOk = ProbeArchetypeFurnishing("corner-shop", 13.0f, 11.0f, 0.35f, false, out var shopCount, out var shopOverlaps, out _, out _, out var shopWallClips);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            ProbeArchetypeFurnishing("house-two-storey", 11.0f, 9.5f, 0.72f, true, out _, out _, out _, out _, out _);
            sw.Stop();
            var warmMs = sw.Elapsed.TotalMilliseconds;
            _activeProps.Clear(); _activeSockets.Clear(); _occupiedBoxes.Clear();
            _placedFootprintCount = 0; _hasKitBounds = false; _kitFloorTris.Clear(); _activeBuildingIsResidential = false;
            _propMesh.VisibleInstanceCount = 0; _slabMesh.VisibleInstanceCount = 0; ClearRealPropsVisible();

            var wallClampOk = VerifyCutawayWallClampSelfTest();
            var pass = houseOk && shopOk && wallClampOk && houseRetail == 0 && houseTallGrid == 0 && houseWallClips == 0 && shopWallClips == 0 && ResidentialCutawayWallMaxM <= 1.45f && warmMs < 15.0;
            GD.Print($"[Interiors] CutawaySelfTest={(pass ? "PASS" : "FAIL")} HouseProps={houseCount} ShopProps={shopCount} HouseRetailProps={houseRetail} HouseTallGridProps={houseTallGrid} WallClipViolations={houseWallClips + shopWallClips} Overlaps={houseOverlaps + shopOverlaps} WallClampOk={wallClampOk} ResWallMaxM={ResidentialCutawayWallMaxM:F2} CutawayWarmMs={warmMs:F2}");
            if (!pass)
                GD.PushError($"[Interiors] CutawaySelfTest FAILED: house={houseCount} (ov={houseOverlaps},retail={houseRetail},grid={houseTallGrid},clips={houseWallClips}) shop={shopCount} (ov={shopOverlaps},clips={shopWallClips}) wallClamp={wallClampOk} warmMs={warmMs:F2}");
        }

        private bool ProbeArchetypeFurnishing(
            string archetype, float w, float d, float yawRad, bool expectNoRetail,
            out int propCount, out int overlaps, out int retailProps, out int tallGridProps, out int wallClips)
        {
            propCount = 0; overlaps = 0; retailProps = 0; tallGridProps = 0; wallClips = 0;
            if (!_loader.Blueprints.TryGetValue(archetype, out var bp)) return false;
            if (expectNoRetail && IsRetailArchetype(bp.BuildingId)) return false;
            _activeProps.Clear(); _activeSockets.Clear();
            _hasKitBounds = false; _kitFloorTris.Clear(); _activeFloorDeckRelY = FloorTopY;
            var rects = BuildRoomRectsForBuilding(null, bp.BuildingId, w, d, out var centerXZ, out var storeyH);
            _loader.ResolveBuilding(bp, -1, new Vector3(0f, FloorTopY, 0f), yawRad, storeyH, rects, centerXZ, _activeProps, _activeSockets);
            var invRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));
            var bRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            UploadActiveRealAndFallbackProps(Vector3.Zero, invRot, bRot, w, d, w * 0.5f - 0.36f, d * 0.5f - 0.36f, rects, centerXZ, bp.BuildingId);
            propCount = _occupiedBoxes.Count;
            overlaps = CountOccupiedOverlaps();
            retailProps = _lastHouseRetailPropsEmitted;
            tallGridProps = _lastHouseTallGridPropsEmitted;
            wallClips = _lastWallClipViolations;
            return propCount >= 8 && overlaps == 0 && (!expectNoRetail || (retailProps == 0 && tallGridProps == 0)) && wallClips == 0;
        }

        private int CountOccupiedOverlaps()
        {
            var hits = 0;
            for (var i = 0; i < _occupiedBoxes.Count; i++)
            {
                var a = _occupiedBoxes[i];
                for (var j = i + 1; j < _occupiedBoxes.Count; j++)
                {
                    var b = _occupiedBoxes[j];
                    if (a.MinX + 0.02f < b.MaxX && a.MaxX - 0.02f > b.MinX && a.MinZ + 0.02f < b.MaxZ && a.MaxZ - 0.02f > b.MinZ) hits++;
                }
            }
            return hits;
        }
    }
}
