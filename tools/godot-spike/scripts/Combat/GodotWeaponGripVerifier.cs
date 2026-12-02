// GodotWeaponGripVerifier.cs — deterministic, zero-GPU forensic self-check for weapon grip math.
// Validates right-handed orthonormal bases (det > 0.99) across all 11 Orch Combat & 14 Bought weapon
// calibrations, exact physical MuzzleSocket/BladeTipSocket placement, palm grip bounds, and
// world-space upright/forward alignment against measured UMA Male RightHand/LeftHand poses.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public static class GodotWeaponGripVerifier
    {
        private const float Ortho = 0.99f;

        // Measured UMA_Male_Rig global hand bases in character space (+Y up, +Z forward, -X character-right).
        private static readonly Basis UmaIdleRh = Orthonormal(new(-0.040f, 0.658f, 0.752f), new(0.532f, -0.623f, 0.573f), new(0.846f, 0.423f, -0.325f));
        private static readonly Basis UmaWalkRh = Orthonormal(new(0.053f, 0.928f, 0.369f), new(0.690f, -0.300f, 0.658f), new(0.722f, 0.220f, -0.657f));
        private static readonly Basis UmaGunAimRh = Orthonormal(new(-0.153f, 0.977f, -0.150f), new(0.644f, 0.214f, 0.735f), new(0.750f, 0.016f, -0.661f));
        private static readonly Basis UmaRifleAimRh = Orthonormal(new(-0.175f, 0.979f, 0.108f), new(0.652f, 0.033f, 0.757f), new(0.738f, 0.203f, -0.644f));
        private static readonly Basis UmaBowHoldLh = Orthonormal(new(-0.364f, -0.930f, -0.050f), new(-0.614f, 0.199f, 0.763f), new(-0.700f, 0.308f, -0.644f));
        private static readonly Basis UmaIdleLh = Orthonormal(new(0.116f, -0.430f, -0.895f), new(-0.641f, -0.721f, 0.264f), new(-0.759f, 0.543f, -0.359f));

        public static (bool Ok, string Detail) RunSelfTest()
        {
            var basisFails = CheckBasisCases();
            var socketFails = CheckStyleSockets();
            var orchFails = CheckCalibrations(GodotOrchWeaponCatalog.AllOrchCalibrations);
            var boughtFails = CheckCalibrations(GodotBoughtWeaponVisuals.AllBoughtCalibrations);
            var worldFails = CheckWorldOrientations(out var worldTotal);
            var totalFails = basisFails + socketFails + orchFails + boughtFails + worldFails;
            var ok = totalFails == 0;
            var detail =
                $"[WeaponGrip] SelfTest={(ok ? "PASS" : "FAIL")} " +
                $"Orch={GodotOrchWeaponCatalog.AllOrchCalibrations.Count} " +
                $"Bought={GodotBoughtWeaponVisuals.AllBoughtCalibrations.Count} " +
                $"WorldOk={worldTotal - worldFails}/{worldTotal} " +
                $"BasisFail={basisFails} SocketFail={socketFails} CalFail={orchFails + boughtFails}";
            return (ok, detail);
        }

        public static string FormatSmokeLine() => RunSelfTest().Detail;

        private static int CheckBasisCases()
        {
            Span<Vector3> shafts = stackalloc Vector3[]
            {
                new(0f, 0.75f, -0.66f),
                new(0.92f, -0.22f, 0.32f),
                new(-0.92f, 0.25f, 0.30f),
                new(0f, 1f, 0f),
            };
            Span<Vector3> edges = stackalloc Vector3[]
            {
                new(0.98f, 0.12f, 0.10f),
                new(0.10f, 0.90f, -0.42f),
                new(-0.05f, 0.76f, -0.64f),
                Vector3.Up, // colinear fallback check
            };
            var fails = 0;
            for (var i = 0; i < shafts.Length; i++)
                if (!ValidGripBasis(shafts[i].Normalized(), edges[i])) fails++;
            return fails;
        }

        private static bool ValidGripBasis(Vector3 shaft, Vector3 edge)
        {
            var b = GodotWeaponGripModifier.BuildRightHandGripBasis(shaft, edge);
            return IsRightHandedOrthonormal(b) && b.Y.Dot(shaft) > Ortho;
        }

        private static int CheckStyleSockets()
        {
            var fails = 0;
            foreach (GripStyle style in Enum.GetValues(typeof(GripStyle)))
            {
                var xf = GodotOrchWeaponCatalog.ComputeHandGripTransformForStyle(style);
                if (!IsRightHandedOrthonormal(xf.Basis) || xf.Origin.Length() > 0.12f) fails++;
                foreach (var (_, offset) in GodotWeaponGripModifier.GripSocketOffsets(style))
                    if (!ValidSocket(offset, style == GripStyle.Bow)) fails++;
            }
            return fails;
        }

        private static int CheckCalibrations(IReadOnlyDictionary<string, WeaponAxisCalibration> map)
        {
            var fails = 0;
            foreach (var kv in map)
            {
                var c = kv.Value;
                var rawLong = c.RawLongAxis.Normalized();
                var rawEdge = c.RawEdgeOrUpAxis.Normalized();
                if (MathF.Abs(rawLong.Dot(rawEdge)) > 0.85f) { fails++; continue; }
                var rot = GodotWeaponGripModifier.BuildRawToCanonicalBasis(rawLong, rawEdge);
                if (!IsRightHandedOrthonormal(rot)) { fails++; continue; }
                if ((rot * rawLong).Dot(Vector3.Up) < Ortho || (rot * rawEdge).Dot(Vector3.Right) < 0.75f) { fails++; continue; }
                if (c.RawGripOrigin.Length() > 1.2f) { fails++; continue; }
                if (c.HasMuzzle && !ValidSocket(c.MuzzleOrTipSocket, kv.Key == "bow")) { fails++; continue; }
                if (c.HasBlade && (!ValidSocket(c.MuzzleOrTipSocket, false) || c.MuzzleOrTipSocket.Y <= c.BladeBaseSocket.Y + 0.10f))
                    fails++;
            }
            return fails;
        }

        private static int CheckWorldOrientations(out int totalChecks)
        {
            var fails = 0;
            totalChecks = 0;

            // 1. Pistol in Aim (barrel +Z > 0.95, slide +Y > 0.95) & Idle/Walk (slide never upside down > 0.55)
            fails += VerifyWorld("pistol", UmaGunAimRh, minBarrelOrShaftZ: 0.95f, minUpOrEdgeY: 0.95f, ref totalChecks);
            fails += VerifyWorld("pistol", UmaWalkRh, minBarrelOrShaftZ: 0.85f, minUpOrEdgeY: 0.85f, ref totalChecks);
            fails += VerifyWorld("pistol", UmaIdleRh, minBarrelOrShaftZ: 0.50f, minUpOrEdgeY: 0.55f, ref totalChecks);

            // 2. Rifle & Assault Rifle in Aim (barrel +Z > 0.95, top rail +Y > 0.95) & Idle (rail +Y > 0.55)
            fails += VerifyWorld("rifle", UmaRifleAimRh, minBarrelOrShaftZ: 0.95f, minUpOrEdgeY: 0.95f, ref totalChecks);
            fails += VerifyWorld("assault_rifle", UmaGunAimRh, minBarrelOrShaftZ: 0.95f, minUpOrEdgeY: 0.95f, ref totalChecks);
            fails += VerifyWorld("rifle", UmaIdleRh, minBarrelOrShaftZ: 0.50f, minUpOrEdgeY: 0.55f, ref totalChecks);

            // 3. Melee (fire_axe, katana, sword_1h, sledgehammer, polearm): upright head (+Y > 0.80) & forward edge (+Z > 0.75) in Idle/Walk
            string[] meleeIds = { "fire_axe", "katana", "sword_1h", "sledgehammer", "polearm" };
            for (var i = 0; i < meleeIds.Length; i++)
            {
                fails += VerifyMeleeIdle(meleeIds[i], UmaIdleRh, minShaftY: 0.80f, minEdgeZ: 0.75f, ref totalChecks);
                fails += VerifyMeleeIdle(meleeIds[i], UmaWalkRh, minShaftY: 0.90f, minEdgeZ: 0.85f, ref totalChecks);
            }

            // 4. Bow (LeftHand in KI_Bow_Hold: vertical stave +Y > 0.95, belly forward +Z > 0.95)
            fails += VerifyMeleeIdle("bow", UmaBowHoldLh, minShaftY: 0.95f, minEdgeZ: 0.95f, ref totalChecks);

            // 5. Shield (LeftHand in Idle: vertical +Y > 0.90, boss facing forward +Z > 0.90)
            fails += VerifyMeleeIdle("shield", UmaIdleLh, minShaftY: 0.90f, minEdgeZ: 0.90f, ref totalChecks);
            return fails;
        }

        private static int VerifyWorld(string weaponId, Basis handWorld, float minBarrelOrShaftZ, float minUpOrEdgeY, ref int total)
        {
            total++;
            var w = handWorld * GodotOrchWeaponCatalog.ComputeHandGripTransform(weaponId).Basis;
            return (w.Y.Z >= minBarrelOrShaftZ && w.X.Y >= minUpOrEdgeY) ? 0 : 1;
        }

        private static int VerifyMeleeIdle(string weaponId, Basis handWorld, float minShaftY, float minEdgeZ, ref int total)
        {
            total++;
            var w = handWorld * GodotOrchWeaponCatalog.ComputeHandGripTransform(weaponId).Basis;
            return (w.Y.Y >= minShaftY && w.X.Z >= minEdgeZ) ? 0 : 1;
        }

        private static bool ValidSocket(Vector3 offset, bool isBow) => isBow
            ? (offset.Length() >= 0.04f && offset.Length() < 0.30f && offset.Y >= 0.02f)
            : (offset.Y > 0.04f && offset.Y < 1.50f && offset.Y > MathF.Abs(offset.X) && offset.Y > MathF.Abs(offset.Z));

        private static bool IsRightHandedOrthonormal(Basis b) =>
            b.Determinant() > Ortho && IsUnit(b.X) && IsUnit(b.Y) && IsUnit(b.Z)
            && Perp(b.X, b.Y) && Perp(b.Y, b.Z) && Perp(b.X, b.Z);

        private static bool IsUnit(Vector3 v) => MathF.Abs(v.Length() - 1f) < 0.01f;
        private static bool Perp(Vector3 a, Vector3 b) => MathF.Abs(a.Dot(b)) < 0.01f;

        private static Basis Orthonormal(Vector3 x, Vector3 y, Vector3 z) => new Basis(x, y, z).Orthonormalized();
    }
}
