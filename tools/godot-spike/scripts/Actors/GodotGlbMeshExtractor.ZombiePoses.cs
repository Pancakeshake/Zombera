// GodotGlbMeshExtractor.ZombiePoses.cs — 10 strongly distinct procedural rest-pose
// silhouette deformations (armMode 2..11) for Tier-1 MultiMesh zombie crowds plus
// neutral civilian gait (armMode 1). Runs arm folding + forearm bend FIRST in symmetric
// rest pose strictly below the neck (Y <= 1.44) so shoulders/collars/hair never tear,
// then applies smooth lower-body stride/crouch and unified upper-body hunch/twist/head-cock.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public static partial class GodotGlbMeshExtractor
    {
        public const int ZombiePoseVariantCount = 10;

        private readonly record struct ZombiePoseSpec(
            float LeftFoldZ, float RightFoldZ,
            float LeftPitchX, float RightPitchX,
            float LeftYawY, float RightYawY,
            float LeftElbowX, float RightElbowX,
            float LeftElbowY, float RightElbowY,
            float StrideZ, float StrideDir, float KneeBendZ, float CrouchScaleY, float StanceSpreadX, float DragLeftZ,
            float TorsoHunchX, float TorsoTwistY, float TorsoRollZ, float TorsoDropY,
            float HeadPitchX, float HeadYawY, float HeadRollZ);

        // 10 distinct elevated-camera silhouettes (armMode 2..11):
        //  2: ShamblerArmsOut     3: HunchedLurker       4: SprinterForwardLean  5: LimpingDragLeft    6: ReachingRightHigh
        //  7: StaggeredLookUp     8: SwipingLeftWide     9: CrouchedStalker     10: ArmsCrossedShamble 11: DoubleHighGrab
        private static readonly ZombiePoseSpec[] ZombiePoses =
        {
            // 2: ShamblerArmsOut — classic dual outstretched arms reaching unevenly, head tilted left
            new(0.54f, 0.58f, -1.28f, -1.04f,  0.14f, -0.10f, -0.34f, -0.48f,  0.08f, -0.10f,
                0.22f,  1f, 0.04f, 0.98f, 0.02f,  0.00f,  0.22f,  0.08f,  0.07f,  0.00f,  0.08f,  0.12f,  0.24f),
            // 3: HunchedLurker — deep ~28 deg forward spine hunch, dropped shoulders, clawed hands low
            new(0.68f, 0.66f, -0.78f, -0.62f, -0.18f,  0.18f, -0.64f, -0.58f, -0.26f,  0.24f,
                0.18f, -1f, 0.15f, 0.88f, 0.03f,  0.00f,  0.48f, -0.14f, -0.05f, -0.11f,  0.16f, -0.14f, -0.12f),
            // 4: SprinterForwardLean — aggressive forward sprint, wide stride, opposite pumping arms
            new(0.64f, 0.62f, -1.16f,  0.68f, -0.10f,  0.08f, -0.76f, -0.62f, -0.14f,  0.10f,
                0.36f,  1f, 0.12f, 0.94f, 0.01f,  0.00f,  0.38f,  0.26f, -0.06f, -0.05f, -0.10f, -0.12f,  0.06f),
            // 5: LimpingDragLeft — heavy sideways torso slump left, slack left arm, trailing dragged leg
            new(0.66f, 0.48f,  0.16f, -0.84f,  0.06f, -0.22f, -0.16f, -0.68f,  0.00f, -0.18f,
                0.20f, -1f, 0.06f, 0.96f, 0.02f, -0.24f,  0.20f, -0.10f,  0.26f, -0.04f,  0.12f,  0.18f,  0.32f),
            // 6: ReachingRightHigh — high clawing right arm breaking vertical roofline, twisted torso
            new(0.66f, 0.44f,  0.42f, -1.66f,  0.10f, -0.16f, -0.44f, -0.28f,  0.12f, -0.08f,
                0.26f, -1f, 0.06f, 0.98f, 0.03f,  0.00f,  0.18f,  0.30f, -0.12f,  0.00f, -0.14f, -0.24f, -0.16f),
            // 7: StaggeredLookUp — backward-arching recoil (negative hunch!), splayed flailing arms, wide brace
            new(0.42f, 0.44f, -0.44f, -0.32f,  0.26f, -0.24f, -0.52f, -0.46f,  0.22f, -0.20f,
                0.16f,  1f, 0.03f, 1.00f, 0.06f,  0.00f, -0.18f, -0.10f, -0.14f,  0.02f, -0.26f,  0.16f, -0.22f),
            // 8: SwipingLeftWide — wide left-hand horizontal claw swipe, right arm pulled behind hip
            new(0.44f, 0.68f, -1.24f,  0.54f,  0.34f,  0.10f, -0.42f, -0.48f,  0.18f,  0.08f,
                0.32f, -1f, 0.08f, 0.95f, 0.04f,  0.00f,  0.26f, -0.32f,  0.14f, -0.03f,  0.06f,  0.28f,  0.14f),
            // 9: CrouchedStalker — deep bent-knee low stalker, splayed knees, low reaching hands
            new(0.56f, 0.56f, -0.94f, -0.82f, -0.12f,  0.14f, -0.52f, -0.46f, -0.18f,  0.16f,
                0.22f,  1f, 0.18f, 0.84f, 0.06f,  0.00f,  0.44f,  0.12f,  0.04f, -0.14f, -0.16f,  0.06f, -0.10f),
            // 10: ArmsCrossedShamble — upright narrow drifter, forearms folded tightly across chest, head turned right
            new(0.74f, 0.72f, -0.34f, -0.28f, -0.26f,  0.28f, -0.94f, -0.86f, -0.48f,  0.46f,
                0.13f,  1f, 0.02f, 1.00f, 0.00f,  0.00f,  0.06f, -0.08f, -0.16f,  0.00f,  0.04f, -0.36f, -0.14f),
            // 11: DoubleHighGrab — frantic double-hand forward/overhead grab, wide staggered lunge
            new(0.46f, 0.48f, -1.48f, -1.34f,  0.18f, -0.16f, -0.44f, -0.50f,  0.10f, -0.12f,
                0.29f, -1f, 0.09f, 0.95f, 0.03f,  0.00f,  0.28f,  0.16f,  0.10f, -0.03f,  0.12f, -0.10f,  0.18f)
        };

        private static void PoseHumanoidVertex(ref Vector3 p, ref Vector3 n, int armMode)
        {
            if (armMode == 1)
            {
                PoseCivilianVertex(ref p, ref n);
                return;
            }
            var spec = ZombiePoses[(armMode - 2) % ZombiePoses.Length];
            ApplyZombieArmPose(ref p, ref n, in spec);
            ApplyZombieBodyAndHeadPose(ref p, ref n, in spec);
        }

        private static void PoseCivilianVertex(ref Vector3 p, ref Vector3 n)
        {
            var absX = MathF.Abs(p.X);
            if (absX >= 0.19f && p.Y >= 0.54f && p.Y <= 1.44f)
            {
                var side = p.X >= 0f ? 1f : -1f;
                var w = Math.Clamp((absX - 0.19f) / 0.13f, 0f, 1f);
                var pivot = new Vector3(side * 0.17f, 1.38f, 0f);
                RotateAroundZ(ref p, ref n, pivot, -side * 0.66f * w);
                RotateAroundX(ref p, ref n, pivot, (side > 0f ? -0.22f : 0.18f) * w);
            }
            if (p.Y < 0.86f)
            {
                var legSide = Math.Clamp(p.X / 0.06f, -1f, 1f);
                p.Z += legSide * 0.09f * Math.Clamp((0.86f - p.Y) / 0.70f, 0f, 1f);
            }
        }

        private static void ApplyZombieArmPose(ref Vector3 p, ref Vector3 n, in ZombiePoseSpec s)
        {
            // Fold A-pose arms FIRST strictly below neck (Y <= 1.44) so head, hair & collar stay 100% seamless!
            var absX = MathF.Abs(p.X);
            if (absX < 0.19f || p.Y < 0.54f || p.Y > 1.44f) return;

            var isLeft = p.X >= 0f;
            var side = isLeft ? 1f : -1f;
            var w = Math.Clamp((absX - 0.19f) / 0.13f, 0f, 1f);
            var shoulder = new Vector3(side * 0.17f, 1.38f, 0f);

            var foldMag = isLeft ? s.LeftFoldZ : s.RightFoldZ;
            RotateAroundZ(ref p, ref n, shoulder, -side * foldMag * w);

            // Smooth anatomical forearm bend below elbow (Y < 1.12 after fold) before shoulder pitch.
            if (w > 0.92f && p.Y < 1.12f)
            {
                var fw = Math.Clamp((1.12f - p.Y) / 0.14f, 0f, 1f);
                var elbow = new Vector3(side * 0.21f, 1.12f, 0f);
                var elbowX = isLeft ? s.LeftElbowX : s.RightElbowX;
                var elbowY = isLeft ? s.LeftElbowY : s.RightElbowY;
                if (MathF.Abs(elbowX) > 1e-3f) RotateAroundX(ref p, ref n, elbow, elbowX * fw);
                if (MathF.Abs(elbowY) > 1e-3f) RotateAroundY(ref p, ref n, elbow, elbowY * fw);
            }

            var pitchX = isLeft ? s.LeftPitchX : s.RightPitchX;
            var yawY = isLeft ? s.LeftYawY : s.RightYawY;
            RotateAroundX(ref p, ref n, shoulder, pitchX * w);
            if (MathF.Abs(yawY) > 1e-3f) RotateAroundY(ref p, ref n, shoulder, yawY * w);
        }

        private static void ApplyZombieBodyAndHeadPose(ref Vector3 p, ref Vector3 n, in ZombiePoseSpec s)
        {
            if (p.Y < 0.88f)
            {
                var lw = Math.Clamp((0.88f - p.Y) / 0.72f, 0f, 1f);
                var legSide = Math.Clamp(p.X / 0.06f, -1f, 1f);
                p.Z += legSide * s.StrideZ * s.StrideDir * lw;
                if (s.DragLeftZ != 0f && p.X < -0.02f) p.Z += s.DragLeftZ * lw;
                if (s.StanceSpreadX != 0f) p.X += legSide * s.StanceSpreadX * lw;
                // Upright shamble: cap knee bend (~25 deg) and floor leg crouch so nobody deep-squats.
                var kneeBend = MathF.Min(s.KneeBendZ, 0.10f);
                if (kneeBend != 0f) p.Z += MathF.Sin(lw * MathF.PI) * kneeBend;
                var crouchY = MathF.Max(s.CrouchScaleY, 0.94f);
                if (crouchY < 0.999f) p.Y *= crouchY;
                return;
            }
            if (p.Y <= 0.90f) return;

            // Head + baked hair cap carriage above neck base (smooth blend so neck never tears).
            if (p.Y > 1.46f)
            {
                var hw = Math.Clamp((p.Y - 1.46f) / 0.11f, 0f, 1f);
                var neck = new Vector3(0f, 1.46f, 0f);
                if (MathF.Abs(s.HeadPitchX) > 1e-3f) RotateAroundX(ref p, ref n, neck, s.HeadPitchX * hw);
                if (MathF.Abs(s.HeadYawY) > 1e-3f) RotateAroundY(ref p, ref n, neck, s.HeadYawY * hw);
                if (MathF.Abs(s.HeadRollZ) > 1e-3f) RotateAroundZ(ref p, ref n, neck, s.HeadRollZ * hw);
            }

            // Unified upper-body hunch, yaw twist, sideways slump & crouch drop (shoulders, head & hair move as one).
            var tw = Math.Clamp((p.Y - 0.90f) / 0.76f, 0f, 1f);
            var hipPivot = new Vector3(0f, 0.90f, 0f);
            // Natural 12-18 deg forward lean, not a 25-50 deg crab hunch (backward arch kept for look-up pose).
            var hunch = Math.Clamp(s.TorsoHunchX, -0.22f, 0.31f);
            if (MathF.Abs(hunch) > 1e-3f) RotateAroundX(ref p, ref n, hipPivot, hunch * tw);
            if (MathF.Abs(s.TorsoTwistY) > 1e-3f) RotateAroundY(ref p, ref n, new Vector3(0f, p.Y, 0f), s.TorsoTwistY * tw);
            if (MathF.Abs(s.TorsoRollZ) > 1e-3f) RotateAroundZ(ref p, ref n, hipPivot, s.TorsoRollZ * tw);
            if (MathF.Abs(s.TorsoDropY) > 1e-3f) p.Y += s.TorsoDropY * tw;
        }

        private static void RotateAroundZ(ref Vector3 p, ref Vector3 n, Vector3 pivot, float angle)
        {
            var c = MathF.Cos(angle); var s = MathF.Sin(angle); var r = p - pivot;
            p = pivot + new Vector3(r.X * c - r.Y * s, r.X * s + r.Y * c, r.Z);
            n = new Vector3(n.X * c - n.Y * s, n.X * s + n.Y * c, n.Z).Normalized();
        }

        private static void RotateAroundX(ref Vector3 p, ref Vector3 n, Vector3 pivot, float angle)
        {
            var c = MathF.Cos(angle); var s = MathF.Sin(angle); var r = p - pivot;
            p = pivot + new Vector3(r.X, r.Y * c - r.Z * s, r.Y * s + r.Z * c);
            n = new Vector3(n.X, n.Y * c - n.Z * s, n.Y * s + n.Z * c).Normalized();
        }

        private static void RotateAroundY(ref Vector3 p, ref Vector3 n, Vector3 pivot, float angle)
        {
            var c = MathF.Cos(angle); var s = MathF.Sin(angle); var r = p - pivot;
            p = pivot + new Vector3(r.X * c + r.Z * s, r.Y, -r.X * s + r.Z * c);
            n = new Vector3(n.X * c + n.Z * s, n.Y, -n.X * s + n.Z * c).Normalized();
        }
    }
}
