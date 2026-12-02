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
            new(0.76f, 0.60f, 0.40f), // warm Australian sandstone / ochre
            new(0.52f, 0.37f, 0.26f), // weathered cedar timber weatherboard
            new(0.48f, 0.58f, 0.50f), // muted eucalyptus sage-green
            new(0.44f, 0.53f, 0.64f), // coastal slate-blue weatherboard
            new(0.68f, 0.40f, 0.31f), // warm terracotta brick
            new(0.68f, 0.64f, 0.56f), // soft warm putty render
        };

        private void AddResidentialDetails(int i)
        {
            if (i == _cutIndex) return;
            ref readonly var b = ref _recs[i];
            ref readonly var a = ref _assign[i];
            if (b.District != 0 || a.Kit < 0) return;
            if ((b.UseId != 0 && b.UseId != 21) || b.W < 4.8f || b.D < 4.8f || b.H >= BuildingKitMatcher.TowerMinH) return;

            var e = _lib.Entries[a.Kit];
            if (e.Name.Contains("shed", StringComparison.OrdinalIgnoreCase) ||
                e.Name.Contains("carport", StringComparison.OrdinalIgnoreCase) ||
                e.Name.Contains("church", StringComparison.OrdinalIgnoreCase)) return;

            var h = BuildingKitMatcher.SpatialHash(b.Cx * 1.91 + 13.7, b.Cz * 2.23 - 17.3);
            var pathHash = BuildingKitMatcher.SpatialHash(b.Cx, b.Cz);
            var quarterTurn = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            var effW = (quarterTurn ? b.D : b.W) * MathF.Max(0.55f, a.WidthMod);
            var effD = (quarterTurn ? b.W : b.D) * MathF.Max(0.55f, a.DepthMod);
            var sx = effW / MathF.Max(0.1f, e.Width);
            var sz = effD / MathF.Max(0.1f, e.Depth);
            var sy = (sx + sz) * 0.5f * MathF.Max(0.45f, a.HeightMod);
            var totalH = Math.Clamp(e.Height * sy, 3.6f, 13.5f);

            var rot = new Basis(Vector3.Up, b.YawRad + MathF.PI + a.YawOffsetRad);
            var floorOrigin = new Vector3(b.Cx + a.OffsetX, a.FloorY, b.Cz + a.OffsetZ);
            var roofColor = ResRoofAccents[(int)(h % (uint)ResRoofAccents.Length)];
            var wallColor = ResWallAccents[(int)((h >> 4) % (uint)ResWallAccents.Length)];
            // Align garage/outbuilding side cleanly with ResidentialPaths.cs driveway side!
            var driveSide = ((pathHash >> 8) & 1u) == 0u ? 1f : -1f;
            var flipYaw = MathF.Cos(a.YawOffsetRad) < -0.5f ? -1f : 1f;
            var sideSign = driveSide * flipYaw;
            var shapeSlot = (int)((h >> 2) % 4u);
            var lotKind = (int)(pathHash % 3u);

            float dx = b.Cx - _lastFocus.X, dz = b.Cz - _lastFocus.Y;
            if (dx * dx + dz * dz >= 180f * 180f)
            {
                // Outer & hillside residential (06 #12): 4 unmistakable grounded silhouettes alternating height, ridge axis, width & roof color!
                EmitHillsideResidentialVariant((int)((h >> 10) & 3u), floorOrigin, rot, effW, effD, totalH, sideSign, wallColor, roofColor, (h & 32u) != 0u);
                return;
            }

            EmitResidentialFootprintShape(shapeSlot, floorOrigin, rot, effW, effD, totalH, sideSign, wallColor, roofColor);
            EmitResidentialOutbuilding(lotKind, floorOrigin, rot, effW, effD, sideSign, wallColor, roofColor);
            if (((h >> 6) % 5u) < 4u)
                EmitResidentialCrossGableAndChimney(floorOrigin, rot, effW, effD, totalH, sideSign, roofColor, (h & 16u) != 0u);
        }

        // Four bold hillside residential silhouettes (06 #12): all grounded -1.20m into slope for zero floating on steep terrain!
        private void EmitHillsideResidentialVariant(
            int variant, Vector3 floorOrigin, Basis rot, float effW, float effD, float totalH,
            float sideSign, Color wallColor, Color roofColor, bool altTone)
        {
            const float bury = 1.20f;
            var rot90 = rot * new Basis(Vector3.Up, MathF.PI * 0.5f);
            switch (variant)
            {
                case 0: // Transverse (rot90) cross-gable L-wing (terracotta or charcoal slate) breaking parallel ridge rhythm!
                {
                    var wingRoof = altTone ? new Color(0.60f, 0.27f, 0.18f) : new Color(0.22f, 0.25f, 0.29f);
                    float lw = MathF.Min(effW * 0.52f, 4.6f), ld = MathF.Min(effD * 0.72f, 5.8f);
                    float lh = Math.Clamp(totalH * 0.56f, 2.9f, 4.2f), rh = Math.Clamp(ld * 0.30f, 1.55f, 2.20f);
                    float lx = sideSign * (effW * 0.5f + lw * 0.36f);
                    AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(lx, (lh - bury) * 0.5f, 0f), new Vector3(lw, lh + bury, ld), wallColor);
                    AddLocalBox(_pitchedPrisms, floorOrigin, rot90, new Vector3(0f, lh + rh * 0.5f, lx), new Vector3(ld + 0.44f, rh, lw + 0.50f), wingRoof);
                    EmitResidentialCrossGableAndChimney(floorOrigin, rot, effW, effD, totalH, sideSign, wingRoof, true);
                    break;
                }
                case 1: // Wide low-slung verandah / carport side wing (cedar or forest-green monopitch lean-to + grounded posts)
                {
                    var leanRoof = altTone ? new Color(0.46f, 0.30f, 0.19f) : new Color(0.22f, 0.36f, 0.25f);
                    float vw = MathF.Min(effW * 0.50f, 4.2f), vd = MathF.Min(effD * 0.86f, 7.6f), vh = 2.75f;
                    float vx = sideSign * (effW * 0.5f + vw * 0.45f), postX = sideSign * (effW * 0.5f + vw * 0.86f);
                    var leanRot = sideSign > 0f ? rot : rot * new Basis(Vector3.Up, MathF.PI);
                    AddLocalBox(_monopitchPrisms, floorOrigin, leanRot, new Vector3(sideSign > 0f ? vx : -vx, vh + 0.48f, 0f), new Vector3(vw + 0.38f, 0.96f, vd + 0.36f), leanRoof);
                    var timber = new Color(0.42f, 0.29f, 0.18f);
                    AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(postX, (vh - bury) * 0.5f, vd * 0.42f), new Vector3(0.20f, vh + bury, 0.20f), timber);
                    AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(postX, (vh - bury) * 0.5f, -vd * 0.42f), new Vector3(0.20f, vh + bury, 0.20f), timber);
                    AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(vx, -0.32f, 0f), new Vector3(vw, 0.90f, vd), new Color(0.50f, 0.46f, 0.40f));
                    break;
                }
                case 2: // Tall stepped second-storey attic dormer / raised gable crown (slate-blue or dark charcoal) + brick chimney!
                {
                    var atticRoof = altTone ? new Color(0.26f, 0.37f, 0.47f) : new Color(0.22f, 0.25f, 0.29f);
                    float baseY = totalH * 0.54f, aw = effW * 0.76f, ad = effD * 0.72f, ah = 2.60f, rh = Math.Clamp(MathF.Min(aw, ad) * 0.34f, 1.95f, 2.75f);
                    AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(0f, baseY + ah * 0.5f, 0f), new Vector3(aw, ah, ad), wallColor);
                    AddLocalBox(_pitchedPrisms, floorOrigin, rot, new Vector3(0f, baseY + ah + rh * 0.5f, 0f), new Vector3(aw + 0.46f, rh, ad + 0.42f), atticRoof);
                    AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(0f, baseY + ah + rh + 0.04f, 0f), new Vector3(0.20f, 0.10f, ad + 0.44f), new Color(0.74f, 0.76f, 0.79f));
                    AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(-sideSign * aw * 0.32f, baseY + ah + 0.95f, -ad * 0.24f), new Vector3(0.72f, 2.65f, 0.72f), new Color(0.56f, 0.30f, 0.22f));
                    break;
                }
                default: // Compact single-storey cottage silhouette with contrasting roof cap & modest front porch!
                {
                    EmitResidentialFrontPorch(floorOrigin, rot, effW, effD, sideSign, roofColor);
                    AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(0f, totalH + 0.08f, 0f), new Vector3(0.22f, 0.14f, effD * 0.96f), roofColor.Lightened(0.14f));
                    break;
                }
            }
        }

        // 3-way 320m-legible residential outbuilding variety synced with ResidentialPaths.cs & R38-C3 shade trees:
        // lotKind 0 = shaded tree lawn (pergola), 1 = planted garden & patio (4.2x3.2m terracotta-roofed timber shed),
        // 2 = prominent detached pitched-roof garage (4.6x6.4m, slate/terracotta roof) directly meeting the 4.5m driveway!
        private void EmitResidentialOutbuilding(
            int lotKind, Vector3 floorOrigin, Basis rot, float effW, float effD,
            float sideSign, Color wallColor, Color roofColor)
        {
            var maxSideOut = 9.55f - effW * 0.5f;
            if (lotKind == 2)
            {
                bool sideFit = maxSideOut >= 3.0f;
                float gw = sideFit ? MathF.Min(4.60f, maxSideOut + 0.45f) : 3.90f;
                float gd = sideFit ? 6.40f : 5.40f, gh = 2.85f, rh = 1.75f;
                float gx = sideFit
                    ? sideSign * MathF.Min(effW * 0.5f + gw * 0.5f + 0.35f, 9.55f - gw * 0.5f)
                    : sideSign * MathF.Min(effW * 0.34f, 5.80f);
                float gz = sideFit ? -effD * 0.18f : -(effD * 0.5f + gd * 0.5f + 0.85f);
                var garRoof = (((int)MathF.Abs(floorOrigin.X * 1.7f + floorOrigin.Z)) & 1) == 0
                    ? new Color(0.24f, 0.28f, 0.34f) : new Color(0.62f, 0.27f, 0.18f);
                AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(gx, gh * 0.5f, gz), new Vector3(gw, gh, gd), wallColor);
                AddLocalBox(_pitchedPrisms, floorOrigin, rot, new Vector3(gx, gh + rh * 0.5f, gz), new Vector3(gw + 0.48f, rh, gd + 0.44f), garRoof);
                AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(gx, gh + rh + 0.04f, gz), new Vector3(0.20f, 0.10f, gd + 0.46f), new Color(0.76f, 0.78f, 0.81f));
                AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(gx, 1.22f, gz + gd * 0.50f + 0.04f), new Vector3(gw * 0.78f, 2.25f, 0.08f), new Color(0.86f, 0.84f, 0.80f));
                return;
            }
            if (lotKind == 1)
            {
                bool sideFit = maxSideOut >= 2.2f;
                bool fullFit = maxSideOut >= 3.2f;
                float sw = fullFit ? 4.20f : 3.40f, sd = fullFit ? 3.20f : 2.60f, sh = 2.35f, rh = 1.25f;
                float sx = sideFit
                    ? -sideSign * MathF.Min(effW * 0.5f + sw * 0.5f + 0.25f, 9.55f - sw * 0.5f)
                    : -sideSign * MathF.Min(effW * 0.34f, 5.40f);
                float sz = sideFit ? -effD * 0.34f : -(effD * 0.5f + sd * 0.5f + 0.85f);
                AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(sx, sh * 0.5f, sz), new Vector3(sw, sh, sd), new Color(0.50f, 0.35f, 0.22f));
                AddLocalBox(_pitchedPrisms, floorOrigin, rot, new Vector3(sx, sh + rh * 0.5f, sz), new Vector3(sw + 0.42f, rh, sd + 0.38f), new Color(0.64f, 0.27f, 0.18f));
                AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(sx, 1.02f, sz + sd * 0.50f + 0.03f), new Vector3(1.16f, 1.94f, 0.06f), new Color(0.82f, 0.79f, 0.74f));
                return;
            }
            if (maxSideOut >= 2.2f)
            {
                // Warm timber patio pergola leaving open backyard grass for R38-C3's huge mature shade trees (lotKind == 0).
                float pw = MathF.Min(3.1f, maxSideOut - 0.10f), pd = MathF.Min(4.6f, effD * 0.60f), ph = 2.60f;
                float px = -sideSign * (effW * 0.5f + pw * 0.5f - 0.10f);
                var cedar = new Color(0.46f, 0.31f, 0.19f);
                AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(px, ph, -effD * 0.08f), new Vector3(pw, 0.18f, pd), cedar);
                AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(px - sideSign * (pw * 0.44f), ph * 0.5f, -effD * 0.08f + pd * 0.44f), new Vector3(0.16f, ph, 0.16f), cedar);
                AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(px - sideSign * (pw * 0.44f), ph * 0.5f, -effD * 0.08f - pd * 0.44f), new Vector3(0.16f, ph, 0.16f), cedar);
            }
            _ = roofColor;
        }

        // Four distinct suburban L-, T-, and courtyard-shaped footprints clearly legible from 320 m overview
        // while remaining strictly inside parcel bounds (zero neighbor or rear-lot clipping).
        private void EmitResidentialFootprintShape(
            int shapeSlot, Vector3 floorOrigin, Basis rot, float effW, float effD, float totalH,
            float sideSign, Color wallColor, Color roofColor)
        {
            var wingH = Math.Clamp(totalH * 0.52f, 2.85f, 4.30f);
            var safeProj = Math.Clamp(6.25f - effD * 0.42f, 1.80f, 2.75f);
            switch (shapeSlot)
            {
                case 0: // L-shaped projecting front garage wing + offset covered front entry porch
                    EmitResidentialFrontOrRearWing(floorOrigin, rot, effW, effD, wingH, sideSign, +1f, 5.2f, safeProj, wallColor, roofColor, true);
                    EmitResidentialFrontPorch(floorOrigin, rot, effW, effD, -sideSign, roofColor);
                    break;
                case 1: // L-shaped rear family-room wing + covered front entry porch on opposite side
                    EmitResidentialFrontOrRearWing(floorOrigin, rot, effW, effD, wingH, sideSign, -1f, 6.0f, safeProj, wallColor, roofColor, false);
                    EmitResidentialFrontPorch(floorOrigin, rot, effW, effD, -sideSign, roofColor);
                    break;
                case 2: // T-shaped projecting front gabled living bay + attached side garage (or rear wing on wide lots)
                    EmitResidentialFrontOrRearWing(floorOrigin, rot, effW, effD, wingH, 0f, +1f, 5.4f, MathF.Min(safeProj, 2.45f), wallColor, roofColor, false);
                    if (effW <= 16.5f) EmitResidentialSideGarage(floorOrigin, rot, effW, effD, sideSign, wallColor, roofColor);
                    else EmitResidentialFrontOrRearWing(floorOrigin, rot, effW, effD, wingH, sideSign, -1f, 5.4f, safeProj, wallColor, roofColor, false);
                    break;
                default: // Stepped Z-courtyard: front entry wing on one side + rear sunroom wing on opposite side
                    EmitResidentialFrontOrRearWing(floorOrigin, rot, effW, effD, wingH, sideSign, +1f, 4.8f, MathF.Min(safeProj, 2.35f), wallColor, roofColor, true);
                    EmitResidentialFrontOrRearWing(floorOrigin, rot, effW, effD, wingH, -sideSign, -1f, 5.4f, safeProj, wallColor, roofColor, false);
                    break;
            }
        }

        // Bold front (+1) or rear (-1) gabled L-/T-wing projecting cleanly into the yard to break rectangular silhouettes.
        private void EmitResidentialFrontOrRearWing(
            Vector3 floorOrigin, Basis rot, float effW, float effD, float wingH, float sideSign, float zSign,
            float maxW, float projD, Color wallColor, Color roofColor, bool garageDoor)
        {
            var wingW = MathF.Min(effW * 0.46f, maxW);
            var wingD = projD + 1.4f; // 1.4 m overlap solidly into main house wall
            var wingX = sideSign * MathF.Max(0f, effW * 0.5f - wingW * 0.5f - 0.35f);
            var wingZ = zSign * (effD * 0.5f + projD * 0.5f - 0.70f);
            var roofH = Math.Clamp(wingW * 0.32f, 1.50f, 2.15f);

            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(wingX, wingH * 0.5f, wingZ), new Vector3(wingW, wingH, wingD), wallColor);
            AddLocalBox(_pitchedPrisms, floorOrigin, rot, new Vector3(wingX, wingH + roofH * 0.5f, wingZ), new Vector3(wingW + 0.46f, roofH, wingD + 0.40f), roofColor);
            if (garageDoor)
            {
                var faceZ = wingZ + zSign * (wingD * 0.50f + 0.04f);
                AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(wingX, 1.18f, faceZ), new Vector3(wingW * 0.74f, 2.16f, 0.08f), new Color(0.82f, 0.80f, 0.76f));
            }
        }

        private void EmitResidentialFrontPorch(
            Vector3 floorOrigin, Basis rot, float effW, float effD, float sideSign, Color roofColor)
        {
            var porchW = MathF.Min(effW * 0.38f, 3.8f);
            var porchD = 1.95f;
            var porchX = sideSign * MathF.Min(effW * 0.18f, 2.2f);
            var porchZ = effD * 0.5f + porchD * 0.46f;
            var postColor = new Color(0.78f, 0.76f, 0.72f);

            // Warm stone entry step + twin front timber posts + outward-sloping porch awning roof.
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(porchX, 0.14f, porchZ), new Vector3(porchW, 0.28f, porchD), new Color(0.58f, 0.55f, 0.50f));
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(porchX - porchW * 0.42f, 1.38f, effD * 0.5f + porchD - 0.16f), new Vector3(0.15f, 2.48f, 0.15f), postColor);
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(porchX + porchW * 0.42f, 1.38f, effD * 0.5f + porchD - 0.16f), new Vector3(0.15f, 2.48f, 0.15f), postColor);
            var rotNeg90 = rot * new Basis(Vector3.Up, -MathF.PI * 0.5f);
            AddLocalBox(_monopitchPrisms, floorOrigin, rotNeg90, new Vector3(porchZ, 2.92f, -porchX), new Vector3(porchD + 0.34f, 0.74f, porchW + 0.40f), roofColor);
        }

        private void EmitResidentialSideGarage(
            Vector3 floorOrigin, Basis rot, float effW, float effD, float sideSign, Color wallColor, Color roofColor)
        {
            var garW = 3.85f;
            var garD = MathF.Min(effD * 0.74f, 6.2f);
            var garH = 2.85f;
            var garX = sideSign * (effW * 0.5f + garW * 0.42f);
            var garZ = -effD * 0.12f;
            var roofH = 1.55f;

            // Grounded L-wing garage mass + pale sectional garage door + pitched roof cap.
            AddLocalBox(_penthouseBoxes, floorOrigin, rot, new Vector3(garX, garH * 0.5f, garZ), new Vector3(garW, garH, garD), wallColor);
            AddLocalBox(_hvacBoxes, floorOrigin, rot, new Vector3(garX, 1.18f, garZ + garD * 0.50f + 0.04f), new Vector3(garW * 0.74f, 2.15f, 0.08f), new Color(0.80f, 0.79f, 0.75f));
            AddLocalBox(_pitchedPrisms, floorOrigin, rot, new Vector3(garX, garH + roofH * 0.5f, garZ), new Vector3(garW + 0.46f, roofH, garD + 0.40f), roofColor);
        }

        private void EmitResidentialCrossGableAndChimney(
            Vector3 floorOrigin, Basis rot, float effW, float effD, float totalH, float sideSign, Color roofColor, bool addChimney)
        {
            // Embed solidly from upper wall line (0.56 * totalH) inside <= 80% effW x <= 56% effD so zero overhang occurs.
            var baseY = totalH * 0.56f;
            var dormerH = Math.Clamp(totalH * 0.42f + 0.75f, 2.15f, 4.10f);
            var gableSpanZ = MathF.Min(effD * 0.56f, 6.2f);
            var ridgeSpanX = MathF.Min(effW * 0.80f, 11.2f);
            var rot90 = rot * new Basis(Vector3.Up, MathF.PI * 0.5f);
            AddLocalBox(_pitchedPrisms, floorOrigin, rot90, new Vector3(0f, baseY + dormerH * 0.5f, 0f), new Vector3(gableSpanZ, dormerH, ridgeSpanX), roofColor);

            if (addChimney)
            {
                AddLocalBox(_penthouseBoxes, floorOrigin, rot,
                    new Vector3(-sideSign * effW * 0.26f, totalH * 0.72f + 0.75f, -effD * 0.22f),
                    new Vector3(0.66f, 2.20f, 0.66f), new Color(0.54f, 0.31f, 0.24f));
            }
        }
    }
}
