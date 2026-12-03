// GodotKitBuildingStreamer.ResidentialDetails.cs — GPU-instanced suburban residential craft
// (grounded brick chimneys + at most ONE understated, clearance-verified accessory on simple cottages:
// airy open-timber pergola, muted side garage, or modest front porch). Complex multi-wing Layout_Kit
// houses stand cleanly without stacked procedural boxes or colliding transverse roof prisms.
// Reuses RoofDetails MultiMesh pools for ZERO extra draw calls and inline sRGB -> Linear conversion.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private static readonly Color[] ResRoofAccents =
        {
            new(0.46f, 0.25f, 0.19f), // muted terracotta clay tile
            new(0.25f, 0.31f, 0.37f), // weathered slate-blue iron
            new(0.37f, 0.27f, 0.20f), // cedar-shingle brown
            new(0.22f, 0.30f, 0.24f), // heritage eucalyptus-green iron
            new(0.22f, 0.24f, 0.27f), // architectural charcoal slate
        };

        private void AddResidentialDetails(int i)
        {
            if (i == _cutIndex || _suppressed[i]) return;
            ref readonly var b = ref _recs[i];
            ref readonly var a = ref _assign[i];
            if (b.District != 0 || a.Kit < 0) return;
            if ((b.UseId != 0 && b.UseId != 21) || b.W < 4.8f || b.D < 4.8f || b.H >= BuildingKitMatcher.TowerMinH) return;

            var e = _lib.Entries[a.Kit];
            if (IsExcludedAccessoryKit(e.Name)) return;

            var h = BuildingKitMatcher.SpatialHash(b.Cx * 1.91 + 13.7, b.Cz * 2.23 - 17.3);
            var pathHash = BuildingKitMatcher.SpatialHash(b.Cx, b.Cz);
            var quarterTurn = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            var rawW = quarterTurn ? b.D : b.W;
            var rawD = quarterTurn ? b.W : b.D;
            var effW = rawW * MathF.Max(0.55f, a.WidthMod);
            var effD = rawD * MathF.Max(0.55f, a.DepthMod);
            var sx = effW / MathF.Max(0.1f, e.Width);
            var sz = effD / MathF.Max(0.1f, e.Depth);
            var sy = (sx + sz) * 0.5f * MathF.Max(0.45f, a.HeightMod);
            var totalH = Math.Clamp(e.Height * sy, 3.6f, 13.5f);

            var yaw = b.YawRad + MathF.PI + a.YawOffsetRad;
            var rot = new Basis(Vector3.Up, yaw);
            var floorOrigin = new Vector3(b.Cx + a.OffsetX, a.FloorY, b.Cz + a.OffsetZ);
            var roofColor = ResRoofAccents[(int)(h % (uint)ResRoofAccents.Length)];
            var driveSide = ((pathHash >> 8) & 1u) == 0u ? 1f : -1f;
            var flipYaw = MathF.Cos(a.YawOffsetRad) < -0.5f ? -1f : 1f;
            var sideSign = driveSide * flipYaw;

            // Grounded brick chimney on ~65% of houses (clean roofline silhouette, ZERO conflicting roof prisms).
            if (((h >> 6) % 3u) != 0u)
                EmitResidentialChimney(floorOrigin, rot, effW, effD, totalH, sideSign);

            // Varied architectural entry stair kits (timber porch / brick stoop / cast stone + wrought iron) at real exterior doors.
            var hasEntryStairs = EmitResidentialEntryStairs(i, floorOrigin, rot, sx, sy, sz, effW, effD, h);

            // Complex authored multi-wing/veranda/two-storey/terrace kits already carry full architecture: keep them crisp!
            if (IsComplexMultiWingKit(e.Name) || totalH > 7.4f) return;

            // Simple compact cottages get AT MOST ONE mutually-exclusive, clearance-verified accessory.
            var wallColor = ResolveHarmoniousWallColor(a.Tint);
            var slot = (int)((h >> 2) % 4u);
            if (slot == 1)
                TryEmitTimberPergola(i, floorOrigin, rot, yaw, rawW, effW, effD, sideSign);
            else if (slot == 2 && rawW >= 11.5f)
                TryEmitSideGarage(i, floorOrigin, rot, yaw, rawW, effW, effD, sideSign, wallColor, roofColor);
            else if (slot == 3 && !HasBuiltInPorchKit(e.Name) && !hasEntryStairs)
                TryEmitCompactFrontPorch(i, floorOrigin, rot, yaw, rawD, effW, effD, sideSign, roofColor);
        }

        private void EmitResidentialChimney(
            Vector3 floorOrigin, Basis rot, float effW, float effD, float totalH, float sideSign)
        {
            var cx = -sideSign * MathF.Min(effW * 0.24f, 3.2f);
            var cz = -MathF.Min(effD * 0.18f, 2.2f);
            var topY = totalH + 0.45f;
            const float stackH = 1.90f;
            var brick = new Color(0.50f, 0.28f, 0.21f);
            var cap = new Color(0.24f, 0.24f, 0.26f);
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(cx, topY - stackH * 0.5f, cz), new Vector3(0.56f, stackH, 0.56f), brick);
            AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(cx, topY + 0.06f, cz), new Vector3(0.68f, 0.12f, 0.68f), cap);
        }

        private void TryEmitTimberPergola(
            int selfIdx, Vector3 floorOrigin, Basis rot, float yaw, float rawW, float effW, float effD, float sideSign)
        {
            const float pw = 2.85f, ph = 2.55f, bury = 0.90f;
            var pd = MathF.Min(4.4f, effD * 0.56f);
            var localX = sideSign * (effW * 0.5f + pw * 0.5f - 0.08f);
            var localZ = -effD * 0.06f;
            if (MathF.Abs(localX) + pw * 0.5f > rawW * 0.5f + 2.2f) return;
            var worldC = floorOrigin + rot * new Vector3(localX, 0f, localZ);
            if (!IsSpotClearOfOtherBuildings(selfIdx, worldC.X, worldC.Z, pw * 0.5f, pd * 0.5f, yaw, 3.2f)) return;

            var cedar = new Color(0.42f, 0.28f, 0.18f);
            var outerX = localX + sideSign * (pw * 0.44f);
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(localX, ph, localZ), new Vector3(pw, 0.16f, pd), cedar);
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(outerX, (ph - bury) * 0.5f, localZ + pd * 0.42f), new Vector3(0.15f, ph + bury, 0.15f), cedar);
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(outerX, (ph - bury) * 0.5f, localZ - pd * 0.42f), new Vector3(0.15f, ph + bury, 0.15f), cedar);
        }

        private void TryEmitSideGarage(
            int selfIdx, Vector3 floorOrigin, Basis rot, float yaw, float rawW, float effW, float effD,
            float sideSign, Color wallColor, Color roofColor)
        {
            const float gw = 3.30f, gh = 2.45f, rh = 1.15f, bury = 0.90f;
            var gd = MathF.Min(4.9f, effD * 0.66f);
            var localX = sideSign * (effW * 0.5f + gw * 0.5f + 0.35f);
            var localZ = -effD * 0.10f;
            if (MathF.Abs(localX) + gw * 0.5f > rawW * 0.5f + 2.6f) return;
            var worldC = floorOrigin + rot * new Vector3(localX, 0f, localZ);
            if (!IsSpotClearOfOtherBuildings(selfIdx, worldC.X, worldC.Z, gw * 0.5f, gd * 0.5f, yaw, 3.2f)) return;

            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(localX, (gh - bury) * 0.5f, localZ), new Vector3(gw, gh + bury, gd), wallColor);
            AddLocalBox(_pitchedPrisms, floorOrigin, rot, new Vector3(localX, gh + rh * 0.5f, localZ), new Vector3(gw + 0.38f, rh, gd + 0.34f), roofColor);
            AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(localX, 1.08f, localZ + gd * 0.50f + 0.03f), new Vector3(gw * 0.72f, 2.02f, 0.07f), new Color(0.58f, 0.59f, 0.61f));
        }

        private void TryEmitCompactFrontPorch(
            int selfIdx, Vector3 floorOrigin, Basis rot, float yaw, float rawD, float effW, float effD,
            float sideSign, Color roofColor)
        {
            var porchW = MathF.Min(effW * 0.34f, 3.1f);
            const float porchD = 1.45f, bury = 0.70f;
            var porchX = sideSign * MathF.Min(effW * 0.16f, 1.8f);
            var porchZ = effD * 0.5f + porchD * 0.46f;
            if (porchZ + porchD * 0.5f > rawD * 0.5f + 1.55f) return;
            var worldC = floorOrigin + rot * new Vector3(porchX, 0f, porchZ);
            if (!IsSpotClearOfOtherBuildings(selfIdx, worldC.X, worldC.Z, porchW * 0.5f, porchD * 0.5f, yaw, 3.2f)) return;

            var postCol = new Color(0.52f, 0.44f, 0.36f);
            var stepCol = new Color(0.50f, 0.48f, 0.44f);
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(porchX, (0.24f - bury) * 0.5f, porchZ), new Vector3(porchW, 0.24f + bury, porchD), stepCol);
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(porchX - porchW * 0.42f, 1.28f, effD * 0.5f + porchD - 0.14f), new Vector3(0.14f, 2.30f, 0.14f), postCol);
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(porchX + porchW * 0.42f, 1.28f, effD * 0.5f + porchD - 0.14f), new Vector3(0.14f, 2.30f, 0.14f), postCol);
            var rotNeg90 = rot * new Basis(Vector3.Up, -MathF.PI * 0.5f);
            AddLocalBox(_monopitchPrisms, floorOrigin, rotNeg90, new Vector3(porchZ, 2.72f, -porchX), new Vector3(porchD + 0.30f, 0.62f, porchW + 0.34f), roofColor);
        }

        private static Color ResolveHarmoniousWallColor(int tintIdx)
        {
            var tint = BuildingKitMatcher.ResolveWallTint(tintIdx);
            return new Color(
                Math.Clamp(tint.R * 0.62f, 0.28f, 0.68f),
                Math.Clamp(tint.G * 0.58f, 0.26f, 0.64f),
                Math.Clamp(tint.B * 0.52f, 0.24f, 0.58f));
        }

        private static bool IsExcludedAccessoryKit(string name)
            => string.IsNullOrEmpty(name)
               || name.Contains("shed", StringComparison.OrdinalIgnoreCase)
               || name.Contains("carport", StringComparison.OrdinalIgnoreCase)
               || name.Contains("church", StringComparison.OrdinalIgnoreCase);

        private static bool IsComplexMultiWingKit(string name)
            => !name.Equals("house-bungalow", StringComparison.OrdinalIgnoreCase)
               && !name.Equals("house-cottage", StringComparison.OrdinalIgnoreCase)
               && !name.Equals("house-fibro", StringComparison.OrdinalIgnoreCase)
               && !name.Equals("house-tiny", StringComparison.OrdinalIgnoreCase)
               && !name.Equals("house-workers-cottage", StringComparison.OrdinalIgnoreCase)
               && !name.Equals("house-2", StringComparison.OrdinalIgnoreCase);

        private static bool HasBuiltInPorchKit(string name)
            => name.Equals("house-2", StringComparison.OrdinalIgnoreCase)
               || name.Equals("house-cottage", StringComparison.OrdinalIgnoreCase);
    }
}
