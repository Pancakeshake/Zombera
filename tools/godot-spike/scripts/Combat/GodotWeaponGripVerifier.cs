// GodotWeaponGripVerifier.cs — deterministic, zero-GPU self-check for weapon grip math.
// Validates that GodotWeaponGripModifier.BuildRightHandGripBasis produces a right-handed
// orthonormal basis (det > 0.99) with a non-inverted shaft/up axis and forward alignment,
// and that every GripStyle exposes muzzle/blade sockets offset FORWARD along the grip axis.
// Pure static — safe to call from a headless smoke test; allocates nothing persistent.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public static class GodotWeaponGripVerifier
    {
        private const float Ortho = 0.99f;

        /// <summary>Runs every grip invariant. Returns (ok, one-line detail).</summary>
        public static (bool Ok, string Detail) RunSelfTest()
        {
            var basisFails = CheckBasisCases();
            var socketFails = CheckSockets();
            var ok = basisFails == 0 && socketFails == 0;
            return (ok, $"grip-verify basis_fail={basisFails} socket_fail={socketFails} -> {(ok ? "OK" : "FAIL")}");
        }

        public static string FormatSmokeLine() => RunSelfTest().Detail;

        // Firearm-forward, melee-up, the shipped calibrated dir, and a degenerate colinear case.
        private static int CheckBasisCases()
        {
            Span<Vector3> shafts = stackalloc Vector3[]
            {
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 1f, 0f),
                new Vector3(-0.78f, 0.60f, -0.18f),
                new Vector3(0f, 1f, 0f),
            };
            Span<Vector3> edges = stackalloc Vector3[]
            {
                Vector3.Up,
                Vector3.Forward,
                Vector3.Up,
                Vector3.Up, // colinear with shaft -> forces the edge-fallback branch
            };
            var fails = 0;
            for (var i = 0; i < shafts.Length; i++)
            {
                if (!ValidBasis(shafts[i].Normalized(), edges[i])) fails++;
            }
            return fails;
        }

        private static bool ValidBasis(Vector3 shaft, Vector3 edge)
        {
            var b = GodotWeaponGripModifier.BuildRightHandGripBasis(shaft, edge);
            if (b.Determinant() < Ortho) return false;                 // right-handed, no mirror
            if (!IsUnit(b.X) || !IsUnit(b.Y) || !IsUnit(b.Z)) return false;
            if (!Perp(b.X, b.Y) || !Perp(b.Y, b.Z) || !Perp(b.X, b.Z)) return false;
            return b.Y.Dot(shaft) > Ortho;                             // shaft not inverted / points forward
        }

        private static int CheckSockets()
        {
            var fails = 0;
            foreach (GripStyle style in Enum.GetValues(typeof(GripStyle)))
            {
                foreach (var (_, offset) in GodotWeaponGripModifier.GripSocketOffsets(style))
                {
                    if (!ValidSocket(offset)) fails++;
                }
            }
            return fails;
        }

        // Sockets sit FORWARD along the +Y grip axis: Y dominant, positive, within a weapon's reach.
        private static bool ValidSocket(Vector3 offset) =>
            offset.Y > 0.03f && offset.Y < 1.5f &&
            offset.Y > MathF.Abs(offset.X) && offset.Y > MathF.Abs(offset.Z);

        private static bool IsUnit(Vector3 v) => MathF.Abs(v.Length() - 1f) < 0.01f;

        private static bool Perp(Vector3 a, Vector3 b) => MathF.Abs(a.Dot(b)) < 0.01f;
    }
}
