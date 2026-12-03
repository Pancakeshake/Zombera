// GodotKitBuildingStreamer.EntryStairs.cs — Varied residential entry stair kits placed at actual
// exterior KitSlot_door openings whenever a house threshold sits >= 0.16 m above local lawn height.
// Deterministically hashed per house across 3 architectural styles (Timber Porch Steps, Brick Stoop
// & Limestone Caps, Cast Stone Tapered Steps with Wrought-Iron Handrail), batched into existing
// _penthouseBoxes and _hvacBoxes MultiMeshes for ZERO extra draw calls.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private const float MinStairRiseM = 0.16f;
        private const float MaxStairRiseM = 3.20f;
        private const float StairEmbedM = 0.65f;

        private bool EmitResidentialEntryStairs(
            int selfIdx, Vector3 floorOrigin, Basis rot,
            float sx, float sy, float sz, float effW, float effD, uint houseHash)
        {
            if (_ground == null) return false;
            var meta = _lib.GetArchMeta(_assign[selfIdx].Kit);
            var doors = meta.ExteriorDoors;
            int style = (int)((houseHash >> 10) % 3u);
            var emittedAny = false;
            var emittedCount = 0;

            if (doors != null && doors.Length > 0)
            {
                for (var di = 0; di < doors.Length && emittedCount < 2; di++)
                {
                    var d = doors[di];
                    var doorWorld = floorOrigin + rot * new Vector3(d.LocalX * sx, d.MinY * sy, d.LocalZ * sz);
                    var outDir = (rot * new Vector3(d.OutX, 0f, d.OutZ)).Normalized();
                    float stairW = Math.Clamp(d.Width * ((sx + sz) * 0.5f) + 0.44f, 1.38f, 2.25f);
                    if (TryEmitSingleEntryStair(selfIdx, doorWorld, outDir, stairW, style))
                    {
                        emittedAny = true;
                        emittedCount++;
                    }
                }
                return emittedAny;
            }

            // Fallback when a residential kit has no detected door slot: place one road-facing front stair.
            float wallZ = meta.HasWallBounds ? meta.WallMaxZ * sz : effD * 0.46f;
            var fallbackDoor = floorOrigin + rot * new Vector3(0f, 0.56f * sy, wallZ);
            var fallbackOut = (rot * Vector3.Back).Normalized();
            return TryEmitSingleEntryStair(selfIdx, fallbackDoor, fallbackOut, Math.Clamp(effW * 0.22f, 1.45f, 2.10f), style);
        }

        private bool TryEmitSingleEntryStair(int selfIdx, Vector3 doorBase, Vector3 outDir, float stairW, int style)
        {
            outDir = new Vector3(outDir.X, 0f, outDir.Z);
            if (outDir.LengthSquared() < 1e-4f) return false;
            outDir = outDir.Normalized();
            var rightDir = Vector3.Up.Cross(outDir).Normalized();
            var stairRot = new Basis(rightDir, Vector3.Up, outDir);

            float groundNear = SampleYardGroundY(doorBase.X + outDir.X * 1.10f, doorBase.Z + outDir.Z * 1.10f);
            float groundFoot = SampleYardGroundY(doorBase.X + outDir.X * 2.05f, doorBase.Z + outDir.Z * 2.05f);
            float groundY = MathF.Min(groundNear, groundFoot);
            float rise = doorBase.Y - groundY;
            if (rise < MinStairRiseM || rise > MaxStairRiseM) return false;

            int steps = Math.Clamp((int)MathF.Ceiling(rise / 0.20f), 2, 10);
            const float landingD = 0.84f;
            const float stepRun = 0.29f;
            float totalRun = landingD + steps * stepRun;

            var midPos = doorBase + outDir * (totalRun * 0.5f);
            float stairYaw = MathF.Atan2(outDir.X, outDir.Z);
            if (!IsSpotClearOfOtherBuildings(selfIdx, midPos.X, midPos.Z, stairW * 0.5f, totalRun * 0.5f, stairYaw, 0.55f))
                return false;
            if (_scene != null && ResidentialPodiumGrader.FindNearestRoad(_scene, midPos.X, midPos.Z) is { } nearRoad
                && nearRoad.Dist < nearRoad.HalfWidth + 1.55f + totalRun * 0.5f)
                return false;

            if (style == 0) EmitTimberPorchStairs(doorBase, stairRot, stairW, landingD, stepRun, rise, steps);
            else if (style == 1) EmitBrickStoopStairs(doorBase, stairRot, stairW, landingD, stepRun, rise, steps);
            else EmitCastStoneIronStairs(doorBase, stairRot, stairW, landingD, stepRun, rise, steps);
            return true;
        }

        private float SampleYardGroundY(float x, float z)
        {
            float raw = _ground.Sample(x, z);
            var grader = GodotTerrainAndWaterBuilder.ActiveGrader;
            return grader == null ? raw : MathF.Min(raw, grader.Grade(x, z, raw));
        }

        // Style 0: Warm cedar treads + dark-stained stringers + grounded corner posts + timber handrails.
        private void EmitTimberPorchStairs(
            Vector3 origin, Basis rot, float width, float landingD, float stepRun, float rise, int steps)
        {
            var cedarDeck = new Color(0.49f, 0.31f, 0.19f);
            var cedarDark = new Color(0.35f, 0.22f, 0.14f);
            var cedarRail = new Color(0.54f, 0.36f, 0.23f);

            // Top cedar landing deck + fascia skirt + grounded corner support posts.
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, -0.05f, landingD * 0.5f), new Vector3(width, 0.08f, landingD), cedarDeck);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, -0.14f, landingD - 0.05f), new Vector3(width - 0.06f, 0.16f, 0.08f), cedarDark);
            float postH = rise + StairEmbedM;
            float postY = -postH * 0.5f - 0.06f;
            float sideX = width * 0.5f - 0.09f;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(-sideX, postY, landingD - 0.10f), new Vector3(0.11f, postH, 0.11f), cedarDark);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideX, postY, landingD - 0.10f), new Vector3(0.11f, postH, 0.11f), cedarDark);

            // Stepped timber treads + twin side stringer risers.
            float stepH = rise / steps;
            for (var s = 0; s < steps; s++)
            {
                float topY = -(s + 1) * stepH;
                float zMid = landingD + (s + 0.5f) * stepRun;
                float strH = (steps - s) * stepH + StairEmbedM;
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, topY - 0.03f, zMid), new Vector3(width, 0.06f, stepRun + 0.04f), cedarDeck);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(-sideX, topY - strH * 0.5f - 0.04f, zMid), new Vector3(0.09f, strH, stepRun), cedarDark);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideX, topY - strH * 0.5f - 0.04f, zMid), new Vector3(0.09f, strH, stepRun), cedarDark);
            }

            // Side wood handrail newel posts + raked top rail bars following the stair pitch.
            float railZ0 = landingD - 0.10f, railZ1 = landingD + (steps - 0.5f) * stepRun;
            const float railH = 0.84f;
            for (var side = -1; side <= 1; side += 2)
            {
                float rx = side * sideX;
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(rx, railH * 0.5f, railZ0), new Vector3(0.09f, railH, 0.09f), cedarRail);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(rx, -rise + railH * 0.5f, railZ1), new Vector3(0.09f, railH, 0.09f), cedarRail);
                AddRakedRail(_penthouseBoxes, origin, rot, rx, railH, railZ0, railH - rise, railZ1, 0.08f, cedarRail);
            }
        }

        // Style 1: Terracotta brick stoop & risers + overhanging pale limestone cap treads + brick cheek walls.
        private void EmitBrickStoopStairs(
            Vector3 origin, Basis rot, float width, float landingD, float stepRun, float rise, int steps)
        {
            var brick = new Color(0.50f, 0.27f, 0.20f);
            var brickDark = new Color(0.42f, 0.22f, 0.17f);
            var limestone = new Color(0.66f, 0.63f, 0.57f);

            // Solid grounded brick stoop + overhanging dressed limestone cap slab.
            float stoopH = rise + StairEmbedM;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, -stoopH * 0.5f - 0.06f, landingD * 0.5f), new Vector3(width, stoopH, landingD), brick);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, -0.035f, landingD * 0.5f + 0.02f), new Vector3(width + 0.12f, 0.07f, landingD + 0.08f), limestone);

            float stepH = rise / steps;
            for (var s = 0; s < steps; s++)
            {
                float topY = -(s + 1) * stepH;
                float zMid = landingD + (s + 0.5f) * stepRun;
                float riserH = MathF.Max(stepH + 0.12f, rise - s * stepH + StairEmbedM);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, topY - riserH * 0.5f - 0.05f, zMid), new Vector3(width - 0.04f, riserH, stepRun), (s & 1) == 0 ? brick : brickDark);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, topY - 0.03f, zMid + 0.02f), new Vector3(width + 0.06f, 0.06f, stepRun + 0.06f), limestone);
            }

            // Flanking stepped brick cheek walls with stone coping along landing sides.
            float cheekX = width * 0.5f + 0.10f;
            float cheekH = rise + 0.34f + StairEmbedM;
            for (var side = -1; side <= 1; side += 2)
            {
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(side * cheekX, 0.30f - cheekH * 0.5f, landingD * 0.5f), new Vector3(0.20f, cheekH, landingD), brickDark);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(side * cheekX, 0.33f, landingD * 0.5f), new Vector3(0.24f, 0.06f, landingD + 0.06f), limestone);
            }
        }

        // Style 2: Tiered flared cast-stone/concrete entry steps + slender dark wrought-iron handrail.
        private void EmitCastStoneIronStairs(
            Vector3 origin, Basis rot, float width, float landingD, float stepRun, float rise, int steps)
        {
            var castStone = new Color(0.58f, 0.56f, 0.52f);
            var castDark = new Color(0.49f, 0.48f, 0.45f);
            var wroughtIron = new Color(0.16f, 0.17f, 0.19f);

            float stoopH = rise + StairEmbedM;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, -stoopH * 0.5f - 0.04f, landingD * 0.5f), new Vector3(width, stoopH, landingD), castDark);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, -0.03f, landingD * 0.5f), new Vector3(width + 0.06f, 0.06f, landingD + 0.04f), castStone);

            float stepH = rise / steps;
            for (var s = 0; s < steps; s++)
            {
                float topY = -(s + 1) * stepH;
                float zMid = landingD + (s + 0.5f) * stepRun;
                float flaredW = width + (s + 1) * 0.09f;
                float riserH = MathF.Max(stepH + 0.12f, rise - s * stepH + StairEmbedM);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, topY - riserH * 0.5f - 0.04f, zMid), new Vector3(flaredW - 0.04f, riserH, stepRun), castDark);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, topY - 0.025f, zMid + 0.015f), new Vector3(flaredW, 0.055f, stepRun + 0.04f), castStone);
            }

            // Crisp dark wrought-iron handrails batched into _hvacBoxes for realistic semi-metallic sheen.
            float railX = width * 0.5f - 0.07f;
            float railZ0 = landingD * 0.55f, railZ1 = landingD + (steps - 0.45f) * stepRun;
            const float railH = 0.86f;
            for (var side = -1; side <= 1; side += 2)
            {
                float rx = side * railX;
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(rx, railH * 0.5f, railZ0), new Vector3(0.045f, railH, 0.045f), wroughtIron);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(rx, -rise * 0.5f + railH * 0.5f, (railZ0 + railZ1) * 0.5f), new Vector3(0.045f, railH, 0.045f), wroughtIron);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(rx, -rise + railH * 0.5f, railZ1), new Vector3(0.045f, railH, 0.045f), wroughtIron);
                AddRakedRail(_hvacBoxes, origin, rot, rx, railH, railZ0, railH - rise, railZ1, 0.05f, wroughtIron);
            }
        }

        private static void AddRakedRail(
            System.Collections.Generic.List<RoofBox> dst, Vector3 origin, Basis rot,
            float localX, float y0, float z0, float y1, float z1, float thick, Color srgb)
        {
            float dz = MathF.Max(0.15f, z1 - z0);
            float dy = y0 - y1;
            float diagLen = MathF.Sqrt(dz * dz + dy * dy) + 0.08f;
            float pitch = MathF.Atan2(dy, dz);
            var localMid = new Vector3(localX, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f);
            var basis = rot * new Basis(Vector3.Right, pitch) * Basis.FromScale(new Vector3(thick, thick, diagLen));
            dst.Add(new RoofBox(new Transform3D(basis, origin + rot * localMid), srgb));
        }
    }
}
