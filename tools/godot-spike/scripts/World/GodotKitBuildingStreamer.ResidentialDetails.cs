// GodotKitBuildingStreamer.ResidentialDetails.cs — GPU-instanced suburban residential architectural variety
// (covered projecting front entry porches, attached pitched-roof side garages / L-wings, cross-gable roof
// dormers in terracotta/slate/cedar/forest-green, and brick chimneys). Reuses RoofDetails MultiMesh pools
// for ZERO extra draw calls and inline sRGB -> Linear conversion.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private static readonly Color[] ResRoofAccents =
        {
            new(0.56f, 0.28f, 0.20f), // warm terracotta clay tile
            new(0.28f, 0.36f, 0.44f), // oxidized slate-blue roof
            new(0.43f, 0.30f, 0.22f), // warm cedar-shingle brown
            new(0.24f, 0.35f, 0.27f), // heritage forest-green iron
            new(0.24f, 0.26f, 0.29f), // dark charcoal architectural slate
        };

        private static readonly Color[] ResWallAccents =
        {
            new(0.76f, 0.72f, 0.64f), // warm cream weatherboard
            new(0.70f, 0.56f, 0.46f), // warm sand brick
            new(0.62f, 0.66f, 0.64f), // pale sage-grey clapboard
            new(0.68f, 0.66f, 0.62f), // light stone render
        };

        private void AddResidentialDetails(int i)
        {
            ref readonly var b = ref _recs[i];
            ref readonly var a = ref _assign[i];
            if (b.District != 0 || a.Kit < 0) return;
            if (b.UseId != 0 || b.W < 5.0f || b.D < 5.0f || b.H > 8.5f) return;

            var e = _lib.Entries[a.Kit];
            if (e.Name.Contains("shed", StringComparison.OrdinalIgnoreCase) ||
                e.Name.Contains("carport", StringComparison.OrdinalIgnoreCase) ||
                e.Name.Contains("church", StringComparison.OrdinalIgnoreCase)) return;

            var h = BuildingKitMatcher.SpatialHash(b.Cx * 1.91 + 13.7, b.Cz * 2.23 - 17.3);
            var quarterTurn = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            var effW = (quarterTurn ? b.D : b.W) * MathF.Max(0.55f, a.WidthMod);
            var effD = (quarterTurn ? b.W : b.D) * MathF.Max(0.55f, a.DepthMod);
            var sx = effW / MathF.Max(0.1f, e.Width);
            var sz = effD / MathF.Max(0.1f, e.Depth);
            var sy = (sx + sz) * 0.5f * MathF.Max(0.45f, a.HeightMod);
            var totalH = Math.Clamp(e.Height * sy, 3.6f, 9.5f);

            var rot = new Basis(Vector3.Up, b.YawRad + MathF.PI + a.YawOffsetRad);
            var floorOrigin = new Vector3(b.Cx + a.OffsetX, a.FloorY, b.Cz + a.OffsetZ);
            var roofColor = ResRoofAccents[(int)(h % (uint)ResRoofAccents.Length)];
            var wallColor = ResWallAccents[(int)((h >> 4) % (uint)ResWallAccents.Length)];
            var sideSign = ((h & 8u) == 0u) ? 1f : -1f;

            // 1. Covered projecting front entry porch (~85% of houses): stone step, twin posts, sloped porch roof.
            if ((h % 7u) != 0u)
                EmitResidentialFrontPorch(floorOrigin, rot, effW, effD, sideSign, roofColor);

            // 2. Attached lower pitched side garage / L-wing extension (~58% of houses) breaking rectangular footprint.
            if (((h >> 2) % 12u) < 7u && effW <= 20f && effD <= 20f)
                EmitResidentialSideGarage(floorOrigin, rot, effW, effD, sideSign, wallColor, roofColor);

            // 3. Contrasting pitched cross-gable dormer wing & warm brick chimney (~60% of houses).
            if (((h >> 6) % 5u) < 3u && totalH <= 7.2f)
                EmitResidentialCrossGableAndChimney(floorOrigin, rot, effW, effD, totalH, sideSign, roofColor, (h & 16u) != 0u);
        }

        private void EmitResidentialFrontPorch(
            Vector3 floorOrigin, Basis rot, float effW, float effD, float sideSign, Color roofColor)
        {
            var porchW = MathF.Min(effW * 0.36f, 3.4f);
            var porchD = 1.65f;
            var porchX = sideSign * MathF.Min(effW * 0.14f, 1.4f);
            var porchZ = effD * 0.5f + porchD * 0.46f;
            var postColor = new Color(0.78f, 0.76f, 0.72f);

            // Warm stone entry step + twin front timber posts + outward-sloping porch awning roof.
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(porchX, 0.14f, porchZ), new Vector3(porchW, 0.28f, porchD), new Color(0.58f, 0.55f, 0.50f));
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(porchX - porchW * 0.42f, 1.38f, effD * 0.5f + porchD - 0.16f), new Vector3(0.15f, 2.48f, 0.15f), postColor);
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(porchX + porchW * 0.42f, 1.38f, effD * 0.5f + porchD - 0.16f), new Vector3(0.15f, 2.48f, 0.15f), postColor);
            var rotNeg90 = rot * new Basis(Vector3.Up, -MathF.PI * 0.5f);
            AddLocalBox(_monopitchPrisms, floorOrigin, rotNeg90, new Vector3(porchZ, 2.86f, -porchX), new Vector3(porchD + 0.28f, 0.68f, porchW + 0.34f), roofColor);
        }

        private void EmitResidentialSideGarage(
            Vector3 floorOrigin, Basis rot, float effW, float effD, float sideSign, Color wallColor, Color roofColor)
        {
            var garW = 3.55f;
            var garD = MathF.Min(effD * 0.68f, 5.6f);
            var garH = 2.70f;
            var garX = sideSign * (effW * 0.5f + garW * 0.44f);
            var garZ = -effD * 0.10f;
            var roofH = 1.35f;

            // Grounded L-wing garage mass + pale sectional garage door + pitched roof cap.
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(garX, garH * 0.5f, garZ), new Vector3(garW, garH, garD), wallColor);
            AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(garX, 1.15f, garZ + garD * 0.50f + 0.04f), new Vector3(garW * 0.74f, 2.10f, 0.08f), new Color(0.80f, 0.79f, 0.75f));
            AddLocalBox(_pitchedPrisms, floorOrigin, rot, new Vector3(garX, garH + roofH * 0.5f, garZ), new Vector3(garW + 0.42f, roofH, garD + 0.36f), roofColor);
        }

        private void EmitResidentialCrossGableAndChimney(
            Vector3 floorOrigin, Basis rot, float effW, float effD, float totalH, float sideSign, Color roofColor, bool addChimney)
        {
            // Embed solidly from upper wall line (0.58 * totalH) inside <= 82% effW x <= 52% effD so zero overhang occurs.
            var baseY = totalH * 0.58f;
            var dormerH = Math.Clamp(totalH * 0.42f + 0.75f, 1.95f, 3.10f);
            var gableSpanZ = MathF.Min(effD * 0.52f, 5.8f);
            var ridgeSpanX = MathF.Min(effW * 0.82f, 10.5f);
            var rot90 = rot * new Basis(Vector3.Up, MathF.PI * 0.5f);
            AddLocalBox(_pitchedPrisms, floorOrigin, rot90, new Vector3(0f, baseY + dormerH * 0.5f, 0f), new Vector3(gableSpanZ, dormerH, ridgeSpanX), roofColor);

            if (addChimney)
            {
                AddLocalBox(_penthouseBoxes, floorOrigin, rot,
                    new Vector3(-sideSign * effW * 0.26f, totalH * 0.65f + 0.85f, -effD * 0.22f),
                    new Vector3(0.62f, 2.10f, 0.62f), new Color(0.54f, 0.31f, 0.24f));
            }
        }
    }
}
