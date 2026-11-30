// GodotInteriorDresser.Furnishing.cs — Functional Floor-0 room floor finishes (wood, tile, rugs)
// and multi-piece furniture groupings so EVERY cutaway room has unmistakable purpose and zero
// bare beige rooms while preserving hallway clearance and strict interior/exterior wall clamping.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private enum RoomFunction { Corridor, Living, BedroomA, BedroomB, Kitchen, Study }

        private static readonly Color WoodWarm = new(0.56f, 0.38f, 0.24f);
        private static readonly Color WoodDark = new(0.38f, 0.26f, 0.17f);
        private static readonly Color SofaSlate = new(0.28f, 0.34f, 0.42f);
        private static readonly Color LinenWhite = new(0.90f, 0.90f, 0.87f);
        private static readonly Color DuvetNavy = new(0.22f, 0.34f, 0.48f);
        private static readonly Color ApplianceWhite = new(0.88f, 0.90f, 0.92f);
        private static readonly Color ScreenDark = new(0.14f, 0.18f, 0.24f);
        private static readonly Color CrateOlive = new(0.36f, 0.46f, 0.32f);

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
                    EmitSlab(ref cursor, bRot, origin, new Vector3(lcx, FloorTopY + 0.033f, lcz),
                        new Vector3(MathF.Min(rw * 0.62f, 3.6f), 0.018f, MathF.Min(rd * 0.60f, 2.8f)), rugCol);
                }
            }
        }

        private void EmitSupplementalRoomFurnishing(
            ref int pCount, Basis bRot, Vector3 origin, float w, float d, float maxX, float maxZ,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            var roomIdx = 0;
            foreach (var kv in rects)
            {
                if (pCount >= MaxRenderedProps - 6) break;
                if (IsUpperFloorRoom(kv.Key) || kv.Value.Length == 0) continue;
                var r = kv.Value[0];
                if (r.Width < 1.6f || r.Depth < 1.6f) continue;

                var fn = ClassifyRoomFunction(kv.Key, r.Width, r.Depth, archetype, roomIdx++);
                if (fn == RoomFunction.Corridor) continue;

                var lcx = r.CenterX - centerXZ.X;
                var lcz = -(r.CenterZ - centerXZ.Y);
                var rw = MathF.Min(r.Width, w - 0.50f);
                var rd = MathF.Min(r.Depth, d - 0.50f);

                // Large open floor rooms get two distinct functional furniture groupings.
                if (rw >= 5.2f && rd >= 4.2f)
                {
                    var halfW = rw * 0.5f;
                    var leftX = lcx - halfW * 0.48f;
                    var rightX = lcx + halfW * 0.48f;
                    if (CountExistingProps(pCount, leftX, lcz, halfW, rd) < 4)
                        FurnishZone(ref pCount, bRot, origin, leftX, lcz, halfW, rd, maxX, maxZ, RoomFunction.Living);
                    if (CountExistingProps(pCount, rightX, lcz, halfW, rd) < 4)
                        FurnishZone(ref pCount, bRot, origin, rightX, lcz, halfW, rd, maxX, maxZ, RoomFunction.Kitchen);
                    continue;
                }

                if (CountExistingProps(pCount, lcx, lcz, rw, rd) >= 4) continue;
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
                case RoomFunction.BedroomB:
                    FurnishBedroom(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ, fn == RoomFunction.BedroomB);
                    break;
                case RoomFunction.Kitchen:
                    FurnishKitchenDining(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ);
                    break;
                case RoomFunction.Study:
                    FurnishStudyClinic(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ);
                    break;
                default:
                    FurnishLivingLounge(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ);
                    break;
            }
        }

        private void FurnishBedroom(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float maxX, float maxZ, bool altPalette)
        {
            var bedW = MathF.Min(1.38f, rw * 0.50f);
            var bedD = MathF.Min(1.92f, rd * 0.62f);
            var bx = cx - rw * 0.12f;
            var bz = cz - rd * 0.10f;
            var blanket = altPalette ? new Color(0.32f, 0.44f, 0.36f) : DuvetNavy;

            EmitPropBox(ref pCount, bRot, origin, bx, 0f, bz, bedW, 0.34f, bedD, WoodDark, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx, 0.34f, bz, bedW * 0.94f, 0.16f, bedD * 0.94f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx, 0.46f, bz + bedD * 0.14f, bedW * 0.96f, 0.08f, bedD * 0.62f, blanket, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx - bedW * 0.22f, 0.50f, bz - bedD * 0.32f, bedW * 0.34f, 0.10f, 0.32f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx + bedW * 0.22f, 0.50f, bz - bedD * 0.32f, bedW * 0.34f, 0.10f, 0.32f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx + bedW * 0.72f, 0f, bz - bedD * 0.30f, 0.48f, 0.54f, 0.44f, WoodWarm, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + rw * 0.28f, 0f, cz + rd * 0.24f, MathF.Min(1.10f, rw * 0.36f), 1.08f, 0.48f, WoodDark, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishLivingLounge(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var sofaW = MathF.Min(2.05f, rw * 0.62f);
            var sz = cz - rd * 0.22f;
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, sz, sofaW, 0.42f, 0.82f, SofaSlate, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.42f, sz - 0.30f, sofaW, 0.44f, 0.20f, SofaSlate.Darkened(0.10f), cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, cz + 0.12f, MathF.Min(1.12f, rw * 0.42f), 0.38f, 0.62f, WoodWarm, cx, cz, rw, rd, maxX, maxZ);
            var tvZ = cz + rd * 0.30f;
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, tvZ, MathF.Min(1.45f, rw * 0.50f), 0.50f, 0.40f, WoodDark, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.52f, tvZ, MathF.Min(1.05f, rw * 0.36f), 0.56f, 0.07f, ScreenDark, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.30f, 0f, cz + 0.10f, 0.65f, 0.64f, 0.65f, SofaSlate.Lightened(0.06f), cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishKitchenDining(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var backZ = cz - rd * 0.32f;
            var cntW = MathF.Min(2.05f, rw * 0.60f);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.08f, 0f, backZ, cntW, 0.86f, 0.58f, WoodWarm, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.08f, 0.86f, backZ, cntW + 0.04f, 0.06f, 0.62f, ApplianceWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + rw * 0.32f, 0f, backZ, 0.74f, 1.24f, 0.72f, ApplianceWhite, cx, cz, rw, rd, maxX, maxZ);

            var tz = cz + rd * 0.16f;
            var tw = MathF.Min(1.38f, rw * 0.48f);
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, tz, tw, 0.74f, 0.84f, WoodDark, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - tw * 0.32f, 0f, tz - 0.56f, 0.42f, 0.50f, 0.42f, WoodWarm, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + tw * 0.32f, 0f, tz - 0.56f, 0.42f, 0.50f, 0.42f, WoodWarm, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - tw * 0.32f, 0f, tz + 0.56f, 0.42f, 0.50f, 0.42f, WoodWarm, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + tw * 0.32f, 0f, tz + 0.56f, 0.42f, 0.50f, 0.42f, WoodWarm, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishStudyClinic(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var deskW = MathF.Min(1.42f, rw * 0.54f);
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, cz - rd * 0.16f, deskW, 0.74f, 0.68f, WoodWarm, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.74f, cz - rd * 0.22f, 0.52f, 0.36f, 0.06f, ScreenDark, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, cz + rd * 0.16f, 0.50f, 0.54f, 0.50f, SofaSlate, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.32f, 0f, cz + rd * 0.18f, 0.40f, 1.16f, MathF.Min(1.15f, rd * 0.42f), WoodDark, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + rw * 0.30f, 0f, cz + rd * 0.22f, 0.62f, 0.52f, 0.48f, CrateOlive, cx, cz, rw, rd, maxX, maxZ);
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
            if (k.Contains("corr") || k.Contains("hall") || k.Contains("stair") || (aspect >= 2.9f && MathF.Min(rw, rd) < 2.3f))
                return RoomFunction.Corridor;
            if (k.Contains("bed") || k.Contains("ward") || k.Contains("sleep"))
                return (index & 1) == 0 ? RoomFunction.BedroomA : RoomFunction.BedroomB;
            if (k.Contains("kitch") || k.Contains("din") || k.Contains("bath") || k.Contains("util"))
                return RoomFunction.Kitchen;
            if (k.Contains("office") || k.Contains("study") || k.Contains("exam") || k.Contains("consult") || k.Contains("store"))
                return RoomFunction.Study;
            if (k.Contains("living") || k.Contains("lounge") || k.Contains("wait") || k.Contains("shop"))
                return RoomFunction.Living;

            return (index % 5) switch
            {
                0 => RoomFunction.BedroomA,
                1 => RoomFunction.Study,
                2 => RoomFunction.Kitchen,
                3 => RoomFunction.BedroomB,
                _ => archetype == "clinic" ? RoomFunction.Study : RoomFunction.Living
            };
        }

        private static (Color Floor, Color Rug) PickRoomFloorColors(RoomFunction fn) => fn switch
        {
            RoomFunction.Corridor => (new Color(0.74f, 0.70f, 0.63f), Colors.Transparent),
            RoomFunction.Living => (new Color(0.62f, 0.46f, 0.30f), new Color(0.56f, 0.24f, 0.22f)),
            RoomFunction.BedroomA => (new Color(0.48f, 0.36f, 0.25f), new Color(0.32f, 0.42f, 0.52f)),
            RoomFunction.BedroomB => (new Color(0.66f, 0.54f, 0.39f), new Color(0.38f, 0.48f, 0.40f)),
            RoomFunction.Kitchen => (new Color(0.76f, 0.78f, 0.76f), Colors.Transparent),
            _ => (new Color(0.66f, 0.72f, 0.76f), new Color(0.28f, 0.32f, 0.36f))
        };
    }
}
