// GodotInteriorDresser.ArchitecturalPolish.cs — Lane A16 diorama polish for 04-interior-cutaway:
// (1) Vibrant grounded retail gondola stock (cereal boxes, beverage packs, canned rows, fresh produce crates),
// (2) Detailed checkout POS terminal/conveyor/scanner/bagging ledge & ribbed entrance welcome mat,
// (3) Interior wall perimeter baseboards & distinct room floor trim (warm oak office, slate restroom,
//     terracotta-oak storage border, corridor runner) — strictly kit-clamped (>=0.08m inside walls),
//     zero extra draw calls, CastShadow=Off, inline .SrgbToLinear().

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private static readonly Color StockCrimsonBox = new(0.68f, 0.21f, 0.18f);
        private static readonly Color StockAmberBox = new(0.76f, 0.54f, 0.19f);
        private static readonly Color StockCobaltBox = new(0.20f, 0.38f, 0.58f);
        private static readonly Color StockEmeraldPack = new(0.20f, 0.48f, 0.29f);
        private static readonly Color StockCreamPack = new(0.76f, 0.71f, 0.60f);
        private static readonly Color ProduceAppleRed = new(0.66f, 0.18f, 0.15f);
        private static readonly Color ProduceLeafGreen = new(0.24f, 0.49f, 0.21f);
        private static readonly Color ProduceCitrusGold = new(0.80f, 0.53f, 0.14f);
        private static readonly Color PosScreenTeal = new(0.24f, 0.58f, 0.52f);
        private static readonly Color StorageTerracottaTrim = new(0.46f, 0.29f, 0.20f);
        private static readonly Color CorridorRunnerCharcoal = new(0.22f, 0.24f, 0.28f);
        private static readonly Color CorridorTrimBrass = new(0.50f, 0.40f, 0.25f);
        private static readonly Color RestroomMatSlate = new(0.22f, 0.30f, 0.35f);
        private static readonly Color OfficeLampAmber = new(0.88f, 0.68f, 0.32f);

        private void EmitRoomPerimeterBaseboards(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            const float bh = 0.11f;
            const float bt = 0.036f;
            var by = floorY + bh * 0.5f;
            var hw = rw * 0.5f - 0.04f;
            var hd = rd * 0.5f - 0.04f;
            if (hw < 0.35f || hd < 0.35f) return;

            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, by, cz - hd, rw - 0.06f, bh, bt, BaseboardDark, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, by, cz + hd, rw - 0.06f, bh, bt, BaseboardDark, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx - hw, by, cz, bt, bh, rd - 0.06f, BaseboardDark, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx + hw, by, cz, bt, bh, rd - 0.06f, BaseboardDark, limX, limZ);
        }

        private void EmitEntranceWelcomeMatDetail(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            var matW = MathF.Min(1.78f, rw * 0.32f);
            var matZ = cz - rd * 0.42f;
            // Slate rubber bevel border + deep charcoal core + 3 crisp tread ribs.
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.017f, matZ, matW + 0.10f, 0.008f, 0.90f, SteelTrim.Darkened(0.32f), limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.020f, matZ, matW, 0.009f, 0.80f, EntryMatCharcoal, limX, limZ);
            for (var r = -1; r <= 1; r++)
                EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.023f, matZ + r * 0.20f, matW - 0.18f, 0.005f, 0.07f, ConveyorRubber, limX, limZ);
            // Checkout anti-fatigue mat.
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx + rw * 0.25f, floorY + 0.018f, cz + rd * 0.36f, MathF.Min(1.64f, rw * 0.28f), 0.010f, 0.72f, ConveyorRubber, limX, limZ);
        }

        private void EmitCorridorRunnerDetail(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            var alongX = rw >= rd;
            var runW = alongX ? rw * 0.86f : MathF.Min(rd * 0.42f, rw * 0.58f);
            var runD = alongX ? MathF.Min(rw * 0.42f, rd * 0.58f) : rd * 0.86f;
            if (runW < 0.35f || runD < 0.35f) return;
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.010f, cz, runW + 0.10f, 0.007f, runD + 0.10f, CorridorTrimBrass, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.013f, cz, runW, 0.007f, runD, CorridorRunnerCharcoal, limX, limZ);
        }

        private void EmitStorageTrimDetail(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.007f, cz, rw * 0.94f, 0.008f, rd * 0.94f, StorageTerracottaTrim, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.010f, cz, rw * 0.82f, 0.009f, rd * 0.82f, StorageConcrete.Darkened(0.06f), limX, limZ);
        }

        private void EmitRestroomMatDetail(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            var mw = MathF.Min(0.86f, rw * 0.42f);
            var md = MathF.Min(0.56f, rd * 0.28f);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx - rw * 0.16f, floorY + 0.014f, cz - rd * 0.14f, mw, 0.008f, md, RestroomMatSlate, limX, limZ);
        }

        private void EmitRealShelfStockDressings(
            ref int pCount, Basis basis, Vector3 worldPos, Vector3 targetSize, Vector3 local, int stockSeq)
        {
            if (pCount >= MaxRenderedProps - 24) return;
            var usableW = MathF.Min(targetSize.X * 0.78f, 1.68f);
            var usableD = MathF.Min(targetSize.Z * 0.62f, 0.44f);
            if (usableW < 0.42f || targetSize.Y < 0.85f) return;

            var yMid = targetSize.Y * 0.56f;
            var yTop = targetSize.Y * 0.84f;
            var flip = (stockSeq & 1) == 0 ? 1f : -1f;
            var zOff = usableD * 0.18f * flip;

            // Vibrant packaged cereal & snack boxes on upper bay.
            Color[] boxCols = { StockCrimsonBox, StockAmberBox, StockCobaltBox, StockCreamPack, StockEmeraldPack };
            var cols = Math.Clamp((int)(usableW / 0.26f), 2, 5);
            var span = usableW / cols;
            for (var i = 0; i < cols; i++)
            {
                var bx = -usableW * 0.5f + (i + 0.5f) * span;
                var col = boxCols[(stockSeq + i) % boxCols.Length];
                var bh = 0.17f + ((i + stockSeq) % 3) * 0.03f;
                EmitOrientedSubBox(ref pCount, basis, worldPos,
                    new Vector3(bx, yTop + bh * 0.5f, zOff),
                    new Vector3(MathF.Min(0.16f, span * 0.76f), bh, MathF.Min(0.12f, usableD * 0.48f)), col, local);
            }

            // Mid bay: beverage 6-packs + canned ration tray (high visual readability at isometric angle).
            var leftX = -usableW * 0.24f * flip;
            var rightX = usableW * 0.24f * flip;
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(leftX, yMid + 0.035f, -zOff), new Vector3(0.30f, 0.07f, 0.16f), KraftWarm, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(leftX - 0.08f, yMid + 0.11f, -zOff), new Vector3(0.07f, 0.15f, 0.07f), StockEmeraldPack, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(leftX, yMid + 0.11f, -zOff), new Vector3(0.07f, 0.15f, 0.07f), StockCrimsonBox, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(leftX + 0.08f, yMid + 0.11f, -zOff), new Vector3(0.07f, 0.15f, 0.07f), StockAmberBox, local);

            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(rightX, yMid + 0.03f, zOff), new Vector3(0.28f, 0.06f, 0.16f), KraftDark, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(rightX - 0.07f, yMid + 0.10f, zOff), new Vector3(0.08f, 0.12f, 0.08f), TinSilver, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(rightX + 0.05f, yMid + 0.10f, zOff), new Vector3(0.08f, 0.12f, 0.08f), StockCobaltBox, local);
        }

        private void EmitCheckoutPosDetailOverlay(
            ref int pCount, Basis basis, Vector3 worldPos, Vector3 targetSize, Vector3 local)
        {
            if (pCount >= MaxRenderedProps - 12) return;
            var sx = MathF.Min(targetSize.X, 2.0f);
            var sy = MathF.Min(targetSize.Y, 1.04f);
            var sz = MathF.Min(targetSize.Z, 0.85f);
            if (sx < 0.70f || sz < 0.40f) return;

            // Conveyor belt rubber strip + chrome scanner window.
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(sx * 0.16f, sy + 0.012f, 0.02f), new Vector3(sx * 0.44f, 0.022f, sz * 0.50f), ConveyorRubber, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(-sx * 0.06f, sy + 0.015f, 0.02f), new Vector3(0.16f, 0.020f, 0.18f), TinSilver, local);
            // Angled POS terminal body + soft emerald screen readout.
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(-sx * 0.25f, sy + 0.11f, -sz * 0.14f), new Vector3(0.26f, 0.20f, 0.22f), GondolaSteel, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(-sx * 0.25f, sy + 0.24f, -sz * 0.18f), new Vector3(0.24f, 0.16f, 0.036f), ScreenDark, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(-sx * 0.25f, sy + 0.24f, -sz * 0.158f), new Vector3(0.19f, 0.11f, 0.012f), PosScreenTeal, local);
            // Bagging ledge + 2 standing kraft grocery bags.
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(sx * 0.40f, sy * 0.80f, 0f), new Vector3(0.28f, 0.045f, sz * 0.78f), SteelTrim, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(sx * 0.38f, sy + 0.11f, -0.08f), new Vector3(0.16f, 0.21f, 0.12f), KraftWarm, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(sx * 0.34f, sy + 0.10f, 0.10f), new Vector3(0.15f, 0.19f, 0.11f), KraftPale, local);
        }

        private void EmitRetailProduceAndEndcapCrates(
            ref int pCount, int existingCount, Basis bRot, Vector3 origin,
            float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            if (pCount >= MaxRenderedProps - 24) return;
            var crateSpots = new (float X, float Z, Color ProduceA, Color ProduceB)[]
            {
                (cx - rw * 0.04f, cz - rd * 0.28f, ProduceAppleRed, ProduceLeafGreen),
                (cx - rw * 0.34f, cz + rd * 0.18f, ProduceCitrusGold, ProduceLeafGreen)
            };

            for (var i = 0; i < crateSpots.Length; i++)
            {
                var sp = crateSpots[i];
                if (HasPropNear(existingCount, sp.X, sp.Z, 0.85f)) continue;
                // Slatted oak crate base + two produce bins brimming with vibrant fruit/veg.
                EmitPropBox(ref pCount, bRot, origin, sp.X, 0f, sp.Z, 0.86f, 0.36f, 0.56f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, sp.X - 0.19f, 0.34f, sp.Z, 0.36f, 0.12f, 0.42f, sp.ProduceA, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, sp.X + 0.19f, 0.34f, sp.Z, 0.36f, 0.12f, 0.42f, sp.ProduceB, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, sp.X, 0.24f, sp.Z + 0.28f, 0.88f, 0.05f, 0.03f, PriceRailSlate, cx, cz, rw, rd, maxX, maxZ);
            }
        }

        private void EmitBackOfficeAccentDetails(
            ref int pCount, int existingCount, Basis bRot, Vector3 origin,
            float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            if (pCount >= MaxRenderedProps - 12 || rw < 2.2f || rd < 2.0f) return;
            var cabX = cx + rw * 0.34f;
            var cabZ = cz - rd * 0.28f;
            if (!HasPropNear(existingCount, cabX, cabZ, 0.72f))
            {
                // Side oak credenza / filing cabinet + paper folders + warm brass desk lamp.
                EmitPropBox(ref pCount, bRot, origin, cabX, 0f, cabZ, 0.56f, 0.78f, 0.46f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, cabX, 0.78f, cabZ, 0.60f, 0.04f, 0.50f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, cabX - 0.12f, 0.82f, cabZ, 0.22f, 0.07f, 0.26f, StockCreamPack, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, cabX + 0.14f, 0.82f, cabZ - 0.04f, 0.12f, 0.24f, 0.12f, OfficeLampAmber, cx, cz, rw, rd, maxX, maxZ);
            }
        }
    }
}
