// GodotInteriorDresser.Furnishing.cs — Functional Floor-0 room finishes (wood, tile, bordered rugs)
// and multi-part recognizable furniture silhouettes (walnut reception counters + monitors, steel retail
// shelving with colored stock, L-sofas with armrests & cushions, legged tables + chairs, dressed beds)
// replacing plain cuboids while strictly clamping inside walls and doorway clearances.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private enum RoomFunction { Corridor, Living, BedroomA, BedroomB, Kitchen, Study }

        private static readonly Color WoodWalnut = new(0.32f, 0.21f, 0.14f);
        private static readonly Color WoodOak = new(0.54f, 0.36f, 0.22f);
        private static readonly Color CounterSlate = new(0.24f, 0.26f, 0.29f);
        private static readonly Color MetalDark = new(0.20f, 0.22f, 0.25f);
        private static readonly Color SofaCharcoal = new(0.22f, 0.26f, 0.33f);
        private static readonly Color CushionLinen = new(0.84f, 0.81f, 0.75f);
        private static readonly Color LinenWhite = new(0.90f, 0.89f, 0.86f);
        private static readonly Color DuvetNavy = new(0.20f, 0.31f, 0.45f);
        private static readonly Color SteelAppliance = new(0.72f, 0.76f, 0.79f);
        private static readonly Color ScreenDark = new(0.10f, 0.14f, 0.20f);
        private static readonly Color StockOlive = new(0.34f, 0.44f, 0.29f);
        private static readonly Color StockCrimson = new(0.62f, 0.19f, 0.18f);
        private static readonly Color StockNavy = new(0.22f, 0.32f, 0.46f);

        private void EmitFunctionalRoomFloors(
            ref int cursor, Basis bRot, Vector3 origin, float w, float d,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            var idx = 0;
            foreach (var kv in rects)
            {
                if (IsUpperFloorRoom(kv.Key) || kv.Value.Length == 0) continue;
                var r = kv.Value[0];
                if (r.Width < 1.1f || r.Depth < 1.1f) continue;

                var fn = ClassifyRoomFunction(kv.Key, r.Width, r.Depth, archetype, idx++);
                var lcx = r.CenterX - centerXZ.X;
                var lcz = -(r.CenterZ - centerXZ.Y);
                var rw = MathF.Min(r.Width - 0.14f, w - 0.50f);
                var rd = MathF.Min(r.Depth - 0.14f, d - 0.50f);
                if (rw < 0.8f || rd < 0.8f) continue;

                var (floorCol, rugCol) = PickRoomFloorColors(fn);
                EmitSlab(ref cursor, bRot, origin, new Vector3(lcx, FloorTopY + 0.015f, lcz), new Vector3(rw, 0.03f, rd), floorCol);
                if (rugCol.A > 0.1f && rw >= 2.2f && rd >= 2.2f)
                {
                    var rugW = MathF.Min(rw * 0.60f, 3.6f);
                    var rugD = MathF.Min(rd * 0.58f, 2.8f);
                    EmitSlab(ref cursor, bRot, origin, new Vector3(lcx, FloorTopY + 0.031f, lcz), new Vector3(rugW, 0.016f, rugD), rugCol.Darkened(0.22f));
                    EmitSlab(ref cursor, bRot, origin, new Vector3(lcx, FloorTopY + 0.036f, lcz), new Vector3(rugW - 0.24f, 0.014f, rugD - 0.24f), rugCol);
                }
            }
        }

        private void EmitDetailedCanonicalProp(ref int pCount, GodotResolvedInteriorProp p, Vector3 local)
        {
            var k = $"{p.PropKey} {p.Role}".ToLowerInvariant();
            var sx = Math.Clamp(p.EffectiveSize.X, 0.42f, 2.2f);
            var sy = Math.Clamp(p.EffectiveSize.Y, 0.40f, 1.8f);
            var sz = Math.Clamp(p.EffectiveSize.Z, 0.42f, 2.2f);
            var pos = p.WorldPosition;
            var basis = p.WorldBasis;

            if (k.Contains("counter") || k.Contains("desk") || k.Contains("table") || k.Contains("recept") || k.Contains("cash") || k.Contains("bench"))
            {
                var h = MathF.Min(sy, 0.88f);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.46f, 0f), new Vector3(sx * 0.94f, h * 0.90f, sz * 0.90f), WoodWalnut, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.95f, 0f), new Vector3(sx + 0.06f, 0.07f, sz + 0.06f), CounterSlate, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.16f, h + 0.22f, -sz * 0.12f), new Vector3(0.46f, 0.34f, 0.06f), ScreenDark, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.16f, h + 0.03f, sz * 0.14f), new Vector3(0.38f, 0.04f, 0.16f), MetalDark, local);
                return;
            }

            if (k.Contains("shelf") || k.Contains("rack") || k.Contains("cabinet") || k.Contains("locker") || k.Contains("book") || k.Contains("store") || k.Contains("display"))
            {
                var h = Math.Clamp(sy, 1.05f, 1.65f);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.45f, h * 0.5f, 0f), new Vector3(0.07f, h, sz), MetalDark, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.45f, h * 0.5f, 0f), new Vector3(0.07f, h, sz), MetalDark, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.35f, 0f), new Vector3(sx * 0.90f, 0.06f, sz * 0.92f), WoodOak, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, h * 0.72f, 0f), new Vector3(sx * 0.90f, 0.06f, sz * 0.92f), WoodOak, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.22f, h * 0.54f, 0f), new Vector3(sx * 0.34f, 0.24f, sz * 0.72f), StockOlive, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.22f, h * 0.54f, 0f), new Vector3(sx * 0.32f, 0.22f, sz * 0.70f), StockCrimson, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.10f, h * 0.88f, 0f), new Vector3(sx * 0.40f, 0.22f, sz * 0.68f), StockNavy, local);
                return;
            }

            if (k.Contains("fridge") || k.Contains("freez") || k.Contains("stove") || k.Contains("wash"))
            {
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.5f, 0f), new Vector3(sx, sy, sz), SteelAppliance, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.66f, sz * 0.50f), new Vector3(sx * 0.96f, 0.04f, 0.03f), MetalDark, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.36f, sy * 0.52f, sz * 0.52f), new Vector3(0.05f, 0.34f, 0.04f), MetalDark, local);
                return;
            }

            // Detailed slatted supply crate instead of plain cream cuboid.
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.46f, 0f), new Vector3(sx * 0.92f, sy * 0.88f, sz * 0.92f), StockOlive, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.92f, 0f), new Vector3(sx, 0.09f, sz), WoodWalnut, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.46f, 0f), new Vector3(sx * 0.98f, 0.08f, sz * 0.98f), MetalDark, local);
        }

        private void EmitOrientedSubBox(
            ref int pCount, Basis basis, Vector3 baseWorld, Vector3 localOffset, Vector3 size, Color col, Vector3 roomLocal)
        {
            if (pCount >= MaxRenderedProps) return;
            _propMesh.SetInstanceTransform(pCount, new Transform3D(basis * Basis.FromScale(size), baseWorld + basis * localOffset));
            _propMesh.SetInstanceColor(pCount, col);
            _placedPropLocalXZ[pCount] = new Vector2(roomLocal.X, roomLocal.Z);
            pCount++;
        }

        private void EmitSupplementalRoomFurnishing(
            ref int pCount, Basis bRot, Vector3 origin, float w, float d, float maxX, float maxZ,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            var roomIdx = 0;
            foreach (var kv in rects)
            {
                if (pCount >= MaxRenderedProps - 14) break;
                if (IsUpperFloorRoom(kv.Key) || kv.Value.Length == 0) continue;
                var r = kv.Value[0];
                if (r.Width < 1.6f || r.Depth < 1.6f) continue;

                var fn = ClassifyRoomFunction(kv.Key, r.Width, r.Depth, archetype, roomIdx++);
                if (fn == RoomFunction.Corridor) continue;

                var lcx = r.CenterX - centerXZ.X;
                var lcz = -(r.CenterZ - centerXZ.Y);
                var rw = MathF.Min(r.Width, w - 0.50f);
                var rd = MathF.Min(r.Depth, d - 0.50f);

                // Large main rooms get two clear functional zones: Lounge/Dining + Reception/Retail shelving.
                if (rw >= 4.8f && rd >= 3.8f)
                {
                    var halfW = rw * 0.5f;
                    var leftX = lcx - halfW * 0.48f;
                    var rightX = lcx + halfW * 0.48f;
                    if (CountExistingProps(pCount, leftX, lcz, halfW, rd) < 6)
                        FurnishLivingLounge(ref pCount, bRot, origin, leftX, lcz, halfW, rd, maxX, maxZ);
                    if (CountExistingProps(pCount, rightX, lcz, halfW, rd) < 6)
                        FurnishRetailReception(ref pCount, bRot, origin, rightX, lcz, halfW, rd, maxX, maxZ);
                    continue;
                }

                if (CountExistingProps(pCount, lcx, lcz, rw, rd) >= 5) continue;
                FurnishZone(ref pCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ, fn);
            }
        }

        private void FurnishZone(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float maxX, float maxZ, RoomFunction fn)
        {
            switch (fn)
            {
                case RoomFunction.BedroomA:
                case RoomFunction.BedroomB: FurnishBedroom(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ, fn == RoomFunction.BedroomB); break;
                case RoomFunction.Kitchen: FurnishKitchenDining(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
                case RoomFunction.Study: FurnishStudyClinic(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
                default: FurnishLivingLounge(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
            }
        }

        private void FurnishBedroom(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float maxX, float maxZ, bool altPalette)
        {
            var bedW = MathF.Min(1.38f, rw * 0.50f); var bedD = MathF.Min(1.92f, rd * 0.62f);
            var bx = cx - rw * 0.12f; var bz = cz - rd * 0.10f;
            var blanket = altPalette ? new Color(0.28f, 0.42f, 0.34f) : DuvetNavy;

            EmitPropBox(ref pCount, bRot, origin, bx, 0f, bz, bedW, 0.34f, bedD, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx, 0.34f, bz - bedD * 0.46f, bedW, 0.58f, 0.09f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx, 0.34f, bz, bedW * 0.94f, 0.16f, bedD * 0.92f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx, 0.46f, bz + bedD * 0.14f, bedW * 0.96f, 0.08f, bedD * 0.60f, blanket, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx - bedW * 0.22f, 0.50f, bz - bedD * 0.30f, bedW * 0.34f, 0.10f, 0.30f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx + bedW * 0.22f, 0.50f, bz - bedD * 0.30f, bedW * 0.34f, 0.10f, 0.30f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx + bedW * 0.72f, 0f, bz - bedD * 0.30f, 0.48f, 0.54f, 0.44f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + rw * 0.28f, 0f, cz + rd * 0.24f, MathF.Min(1.10f, rw * 0.36f), 1.08f, 0.48f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishLivingLounge(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var sofaW = MathF.Min(2.10f, rw * 0.64f); var sz = cz - rd * 0.22f;
            // Charcoal-navy sofa with backrest, twin armrests, and pale linen throw cushions.
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, sz, sofaW, 0.40f, 0.80f, SofaCharcoal, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.40f, sz - 0.30f, sofaW, 0.44f, 0.20f, SofaCharcoal.Darkened(0.14f), cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - sofaW * 0.45f, 0.40f, sz, 0.20f, 0.24f, 0.76f, SofaCharcoal.Darkened(0.10f), cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + sofaW * 0.45f, 0.40f, sz, 0.20f, 0.24f, 0.76f, SofaCharcoal.Darkened(0.10f), cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - sofaW * 0.24f, 0.42f, sz - 0.14f, 0.36f, 0.24f, 0.14f, CushionLinen, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + sofaW * 0.24f, 0.42f, sz - 0.14f, 0.36f, 0.24f, 0.14f, StockCrimson, cx, cz, rw, rd, maxX, maxZ);
            // Legged walnut coffee table + TV console & dark widescreen monitor.
            EmitLeggedTable(ref pCount, bRot, origin, cx, cz + 0.18f, MathF.Min(1.16f, rw * 0.42f), 0.42f, 0.64f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            var tvZ = cz + rd * 0.32f;
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, tvZ, MathF.Min(1.50f, rw * 0.50f), 0.48f, 0.42f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.50f, tvZ, MathF.Min(1.08f, rw * 0.38f), 0.56f, 0.06f, ScreenDark, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishRetailReception(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var cntW = MathF.Min(1.95f, rw * 0.62f); var czFront = cz + rd * 0.18f;
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, czFront, cntW, 0.86f, 0.62f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.86f, czFront, cntW + 0.08f, 0.07f, 0.68f, CounterSlate, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - cntW * 0.18f, 0.93f, czFront - 0.06f, 0.48f, 0.34f, 0.06f, ScreenDark, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + cntW * 0.24f, 0.93f, czFront + 0.06f, 0.32f, 0.14f, 0.28f, MetalDark, cx, cz, rw, rd, maxX, maxZ);

            // Steel retail shelving with contrasting supply boxes behind the counter.
            var shZ = cz - rd * 0.24f; var shW = MathF.Min(1.75f, rw * 0.56f);
            EmitPropBox(ref pCount, bRot, origin, cx - shW * 0.46f, 0f, shZ, 0.08f, 1.38f, 0.48f, MetalDark, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + shW * 0.46f, 0f, shZ, 0.08f, 1.38f, 0.48f, MetalDark, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.48f, shZ, shW * 0.92f, 0.06f, 0.44f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.96f, shZ, shW * 0.92f, 0.06f, 0.44f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - shW * 0.22f, 0.54f, shZ, 0.44f, 0.30f, 0.34f, StockOlive, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + shW * 0.20f, 0.54f, shZ, 0.40f, 0.28f, 0.32f, StockCrimson, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 1.02f, shZ, 0.52f, 0.26f, 0.32f, StockNavy, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishKitchenDining(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var backZ = cz - rd * 0.32f; var cntW = MathF.Min(2.05f, rw * 0.60f);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.08f, 0f, backZ, cntW, 0.86f, 0.58f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.08f, 0.86f, backZ, cntW + 0.04f, 0.06f, 0.62f, CounterSlate, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + rw * 0.32f, 0f, backZ, 0.74f, 1.28f, 0.72f, SteelAppliance, cx, cz, rw, rd, maxX, maxZ);

            var tz = cz + rd * 0.16f; var tw = MathF.Min(1.42f, rw * 0.48f);
            EmitLeggedTable(ref pCount, bRot, origin, cx, tz, tw, 0.74f, 0.86f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitChair(ref pCount, bRot, origin, cx - tw * 0.32f, tz - 0.58f, -1f, cx, cz, rw, rd, maxX, maxZ);
            EmitChair(ref pCount, bRot, origin, cx + tw * 0.32f, tz - 0.58f, -1f, cx, cz, rw, rd, maxX, maxZ);
            EmitChair(ref pCount, bRot, origin, cx - tw * 0.32f, tz + 0.58f, 1f, cx, cz, rw, rd, maxX, maxZ);
            EmitChair(ref pCount, bRot, origin, cx + tw * 0.32f, tz + 0.58f, 1f, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishStudyClinic(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var deskW = MathF.Min(1.44f, rw * 0.54f);
            EmitLeggedTable(ref pCount, bRot, origin, cx, cz - rd * 0.16f, deskW, 0.74f, 0.68f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.74f, cz - rd * 0.22f, 0.52f, 0.36f, 0.06f, ScreenDark, cx, cz, rw, rd, maxX, maxZ);
            EmitChair(ref pCount, bRot, origin, cx, cz + rd * 0.18f, 1f, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.32f, 0f, cz + rd * 0.18f, 0.40f, 1.18f, MathF.Min(1.15f, rd * 0.42f), WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + rw * 0.30f, 0f, cz + rd * 0.22f, 0.62f, 0.52f, 0.48f, StockOlive, cx, cz, rw, rd, maxX, maxZ);
        }

        private void EmitLeggedTable(
            ref int pCount, Basis bRot, Vector3 origin, float tx, float tz, float tw, float th, float td, Color topCol,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            EmitPropBox(ref pCount, bRot, origin, tx, th - 0.07f, tz, tw, 0.07f, td, topCol, rCx, rCz, rw, rd, maxX, maxZ);
            var lx = tw * 0.44f; var lz = td * 0.42f; var lh = th - 0.07f;
            for (var sx = -1; sx <= 1; sx += 2)
                for (var sz = -1; sz <= 1; sz += 2)
                    EmitPropBox(ref pCount, bRot, origin, tx + sx * lx, 0f, tz + sz * lz, 0.07f, lh, 0.07f, MetalDark, rCx, rCz, rw, rd, maxX, maxZ);
        }

        private void EmitChair(
            ref int pCount, Basis bRot, Vector3 origin, float x, float z, float backSignZ,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            EmitPropBox(ref pCount, bRot, origin, x, 0f, z, 0.42f, 0.44f, 0.42f, SofaCharcoal, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x, 0.44f, z + backSignZ * 0.17f, 0.42f, 0.40f, 0.08f, WoodWalnut, rCx, rCz, rw, rd, maxX, maxZ);
        }

        private void EmitPropBox(
            ref int pCount, Basis bRot, Vector3 origin, float lx, float baseY, float lz,
            float sx, float sy, float sz, Color col,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            if (pCount >= MaxRenderedProps) return;
            var loX = MathF.Max(rCx - rw * 0.5f + 0.24f + sx * 0.5f, -maxX + sx * 0.5f);
            var hiX = MathF.Min(rCx + rw * 0.5f - 0.24f - sx * 0.5f, maxX - sx * 0.5f);
            var loZ = MathF.Max(rCz - rd * 0.5f + 0.24f + sz * 0.5f, -maxZ + sz * 0.5f);
            var hiZ = MathF.Min(rCz + rd * 0.5f - 0.24f - sz * 0.5f, maxZ - sz * 0.5f);
            if (loX > hiX || loZ > hiZ) return;

            var x = Math.Clamp(lx, loX, hiX);
            var z = Math.Clamp(lz, loZ, hiZ);
            var worldPos = origin + bRot * new Vector3(x, FloorTopY + baseY + sy * 0.5f, z);
            _propMesh.SetInstanceTransform(pCount, new Transform3D(bRot * Basis.FromScale(new Vector3(sx, sy, sz)), worldPos));
            _propMesh.SetInstanceColor(pCount, col);
            _placedPropLocalXZ[pCount] = new Vector2(x, z);
            pCount++;
        }

        private int CountExistingProps(int currentCount, float cx, float cz, float rw, float rd)
        {
            var hw = rw * 0.5f; var hd = rd * 0.5f; var hits = 0;
            for (var i = 0; i < currentCount; i++)
            {
                var p = _placedPropLocalXZ[i];
                if (MathF.Abs(p.X - cx) <= hw && MathF.Abs(p.Y - cz) <= hd) hits++;
            }
            return hits;
        }

        private static bool IsUpperFloorRoom(string roomId) =>
            roomId != null && (roomId.StartsWith("l1", StringComparison.OrdinalIgnoreCase) || roomId.StartsWith("l2", StringComparison.OrdinalIgnoreCase));

        private static RoomFunction ClassifyRoomFunction(string roomId, float rw, float rd, string archetype, int index)
        {
            var k = (roomId ?? "").ToLowerInvariant();
            var aspect = MathF.Max(rw, rd) / MathF.Max(0.5f, MathF.Min(rw, rd));
            if (k.Contains("corr") || k.Contains("hall") || k.Contains("stair") || (aspect >= 2.9f && MathF.Min(rw, rd) < 2.3f)) return RoomFunction.Corridor;
            if (k.Contains("bed") || k.Contains("ward") || k.Contains("sleep")) return (index & 1) == 0 ? RoomFunction.BedroomA : RoomFunction.BedroomB;
            if (k.Contains("kitch") || k.Contains("din") || k.Contains("bath") || k.Contains("util")) return RoomFunction.Kitchen;
            if (k.Contains("office") || k.Contains("study") || k.Contains("exam") || k.Contains("consult") || k.Contains("store")) return RoomFunction.Study;
            if (k.Contains("living") || k.Contains("lounge") || k.Contains("wait") || k.Contains("shop")) return RoomFunction.Living;
            return (index % 5) switch { 0 => RoomFunction.BedroomA, 1 => RoomFunction.Study, 2 => RoomFunction.Kitchen, 3 => RoomFunction.BedroomB, _ => archetype == "clinic" ? RoomFunction.Study : RoomFunction.Living };
        }

        private static (Color Floor, Color Rug) PickRoomFloorColors(RoomFunction fn) => fn switch
        {
            RoomFunction.Corridor => (new Color(0.68f, 0.64f, 0.57f), Colors.Transparent),
            RoomFunction.Living => (new Color(0.58f, 0.42f, 0.27f), new Color(0.54f, 0.22f, 0.20f)),
            RoomFunction.BedroomA => (new Color(0.45f, 0.34f, 0.24f), new Color(0.28f, 0.38f, 0.48f)),
            RoomFunction.BedroomB => (new Color(0.62f, 0.50f, 0.36f), new Color(0.34f, 0.44f, 0.36f)),
            RoomFunction.Kitchen => (new Color(0.72f, 0.74f, 0.72f), Colors.Transparent),
            _ => (new Color(0.60f, 0.66f, 0.70f), new Color(0.24f, 0.28f, 0.34f))
        };
    }
}
