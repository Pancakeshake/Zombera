// GodotK9QuadrupedGait.cs — Biomechanical quadruped gait solver (4-beat walk, 2-beat diagonal trot,
// rotary gallop, idle breathing/scan, fence-leap pose) + runtime 19-bone Skeleton3D/Skin auto-rigger
// for the bought wolf.glb static mesh (zero per-frame GC, 1:1 velocity-matched non-skating cadence).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public enum K9GaitMode
    {
        Idle = 0,
        Walk = 1,
        Trot = 2,
        Gallop = 3,
        Leap = 4
    }

    public readonly struct K9QuadrupedPose
    {
        public readonly K9GaitMode Mode;
        public readonly float PelvisBobY, PelvisSwayX, PelvisPitch, PelvisRoll;
        public readonly float SpinePitch, SpineYaw, ChestPitch, ChestYaw;
        public readonly float NeckPitch, NeckYaw, HeadPitch, HeadYaw;
        public readonly float TailBasePitch, TailBaseYaw, TailTipPitch, TailTipYaw;
        public readonly float FLUpper, FLLower, FLPaw;
        public readonly float FRUpper, FRLower, FRPaw;
        public readonly float RLUpper, RLLower, RLPaw;
        public readonly float RRUpper, RRLower, RRPaw;

        public K9QuadrupedPose(
            K9GaitMode mode,
            float pelvisBobY, float pelvisSwayX, float pelvisPitch, float pelvisRoll,
            float spinePitch, float spineYaw, float chestPitch, float chestYaw,
            float neckPitch, float neckYaw, float headPitch, float headYaw,
            float tailBasePitch, float tailBaseYaw, float tailTipPitch, float tailTipYaw,
            float flU, float flL, float flP, float frU, float frL, float frP,
            float rlU, float rlL, float rlP, float rrU, float rrL, float rrP)
        {
            Mode = mode;
            PelvisBobY = pelvisBobY; PelvisSwayX = pelvisSwayX; PelvisPitch = pelvisPitch; PelvisRoll = pelvisRoll;
            SpinePitch = spinePitch; SpineYaw = spineYaw; ChestPitch = chestPitch; ChestYaw = chestYaw;
            NeckPitch = neckPitch; NeckYaw = neckYaw; HeadPitch = headPitch; HeadYaw = headYaw;
            TailBasePitch = tailBasePitch; TailBaseYaw = tailBaseYaw; TailTipPitch = tailTipPitch; TailTipYaw = tailTipYaw;
            FLUpper = flU; FLLower = flL; FLPaw = flP; FRUpper = frU; FRLower = frL; FRPaw = frP;
            RLUpper = rlU; RLLower = rlL; RLPaw = rlP; RRUpper = rrU; RRLower = rrL; RRPaw = rrP;
        }
    }

    public static class GodotK9QuadrupedGait
    {
        public const int BoneCount = 19;
        public const int BonePelvis = 0, BoneSpine = 1, BoneChest = 2, BoneNeck = 3, BoneHead = 4;
        public const int BoneTailBase = 5, BoneTailTip = 6;
        public const int BoneFLUpper = 7, BoneFLLower = 8, BoneFLPaw = 9;
        public const int BoneFRUpper = 10, BoneFRLower = 11, BoneFRPaw = 12;
        public const int BoneRLUpper = 13, BoneRLLower = 14, BoneRLPaw = 15;
        public const int BoneRRUpper = 16, BoneRRLower = 17, BoneRRPaw = 18;

        private static readonly string[] BoneNames =
        {
            "Pelvis", "Spine", "Chest", "Neck", "Head", "TailBase", "TailTip",
            "FL_Upper", "FL_Lower", "FL_Paw", "FR_Upper", "FR_Lower", "FR_Paw",
            "RL_Upper", "RL_Lower", "RL_Paw", "RR_Upper", "RR_Lower", "RR_Paw"
        };

        private static readonly int[] BoneParents =
        {
            -1, BonePelvis, BoneSpine, BoneChest, BoneNeck, BonePelvis, BoneTailBase,
            BoneChest, BoneFLUpper, BoneFLLower, BoneChest, BoneFRUpper, BoneFRLower,
            BonePelvis, BoneRLUpper, BoneRLLower, BonePelvis, BoneRRUpper, BoneRRLower
        };

        // Exact anatomical joint pivots for normalized 0.72m wolf.glb (+Z nose, +Y up, +X left).
        private static readonly Vector3[] WorldRestJoints =
        {
            new(0.000f, 0.440f, -0.220f), // Pelvis
            new(0.000f, 0.450f, -0.020f), // Spine
            new(0.000f, 0.470f,  0.160f), // Chest
            new(0.000f, 0.520f,  0.265f), // Neck
            new(0.000f, 0.580f,  0.385f), // Head
            new(0.000f, 0.455f, -0.400f), // TailBase
            new(0.000f, 0.270f, -0.470f), // TailTip
            new( 0.068f, 0.400f,  0.140f), new( 0.068f, 0.240f,  0.115f), new( 0.068f, 0.090f,  0.155f),
            new(-0.068f, 0.400f,  0.140f), new(-0.068f, 0.240f,  0.115f), new(-0.068f, 0.090f,  0.155f),
            new( 0.074f, 0.415f, -0.280f), new( 0.074f, 0.245f, -0.340f), new( 0.074f, 0.115f, -0.390f),
            new(-0.074f, 0.415f, -0.280f), new(-0.074f, 0.245f, -0.340f), new(-0.074f, 0.115f, -0.390f)
        };

        private static ArrayMesh _cachedSkinnedWolf;
        private static Skin _cachedWolfSkin;
        private static ArrayMesh _cachedSourceRef;

        // 1:1 velocity-matched non-skating stride phase integrator (walk 1.05m -> trot 1.65m -> gallop 2.45m cycle length).
        public static float AdvanceStridePhase(float phaseRad, float speedMps, float dt)
        {
            if (dt <= 0f || speedMps < 0.08f) return phaseRad;
            var strideLengthM = speedMps <= 2.2f
                ? 1.05f
                : (speedMps <= 4.8f
                    ? Mathf.Lerp(1.05f, 1.65f, (speedMps - 2.2f) / 2.6f)
                    : Mathf.Lerp(1.65f, 2.45f, Math.Clamp((speedMps - 4.8f) / 3.8f, 0f, 1f)));
            var next = phaseRad + (speedMps / strideLengthM) * MathF.Tau * dt;
            return next >= MathF.Tau * 64f ? next % MathF.Tau : next;
        }

        public static K9QuadrupedPose EvaluatePose(
            float speedMps, float stridePhaseRad, float tailPhaseRad, float clockSec,
            float headLookYawRad, bool isLeaping, float leapU, float lungeAlpha, bool guardAlert)
        {
            if (isLeaping) return EvaluateLeapPose(leapU, headLookYawRad);

            var moveW = SmoothStep(0.12f, 0.42f, speedMps);
            var trotBlend = SmoothStep(1.95f, 2.65f, speedMps);
            var gallopBlend = SmoothStep(4.45f, 5.35f, speedMps);
            var walkW = moveW * (1f - trotBlend);
            var trotW = moveW * trotBlend * (1f - gallopBlend);
            var gallopW = moveW * gallopBlend;

            var mode = moveW < 0.10f ? K9GaitMode.Idle
                : (gallopW >= 0.5f ? K9GaitMode.Gallop : (trotW >= 0.5f ? K9GaitMode.Trot : K9GaitMode.Walk));

            var cyc = Wrap01(stridePhaseRad / MathF.Tau);
            // Smoothly blended canine phase offsets: Walk (0, .50, .75, .25) -> Trot (0, .50, .50, 0) -> Gallop (0, .14, .68, .54).
            float pFL = cyc;
            float pFR = Wrap01(cyc + Lerp3(0.50f, 0.50f, 0.14f, walkW, trotW, gallopW));
            float pRL = Wrap01(cyc + Lerp3(0.75f, 0.50f, 0.68f, walkW, trotW, gallopW));
            float pRR = Wrap01(cyc + Lerp3(0.25f, 0.00f, 0.54f, walkW, trotW, gallopW));

            var swingAmp = (0.34f * walkW + 0.52f * trotW + 0.72f * gallopW) * (0.72f + 0.28f * Math.Clamp(speedMps / 1.4f, 0f, 1f));
            ComputeFrontLeg(pFL, swingAmp, trotW, gallopW, moveW, out var flU, out var flL, out var flP);
            ComputeFrontLeg(pFR, swingAmp, trotW, gallopW, moveW, out var frU, out var frL, out var frP);
            ComputeRearLeg(pRL, swingAmp, trotW, gallopW, moveW, out var rlU, out var rlL, out var rlP);
            ComputeRearLeg(pRR, swingAmp, trotW, gallopW, moveW, out var rrU, out var rrL, out var rrP);

            var breath = MathF.Sin(clockSec * 2.15f) * (1f - moveW * 0.75f);
            var twoBeat = MathF.Sin(stridePhaseRad * 2f);
            var oneBeat = MathF.Sin(stridePhaseRad);
            var oneCos = MathF.Cos(stridePhaseRad);

            var bobY = moveW * (MathF.Abs(twoBeat) * (0.014f * walkW + 0.032f * trotW) + (0.5f + 0.5f * oneBeat) * 0.052f * gallopW) + breath * 0.004f;
            var swayX = oneCos * (0.016f * walkW + 0.008f * trotW);
            var pelvisPitch = (twoBeat * 0.035f * trotW + oneCos * 0.17f * gallopW) + (guardAlert ? 0.06f : 0f) - lungeAlpha * 0.16f;
            var pelvisRoll = oneCos * (0.048f * walkW + 0.032f * trotW);

            var spinePitch = (-oneCos * 0.16f * gallopW + twoBeat * 0.025f * walkW) + breath * 0.018f;
            var spineYaw = -oneCos * (0.065f * walkW + 0.045f * trotW);
            var chestPitch = (-oneCos * 0.14f * gallopW - twoBeat * 0.020f * trotW) + breath * 0.022f - lungeAlpha * 0.10f;
            var chestYaw = oneCos * (0.055f * walkW + 0.035f * trotW);

            var idleScan = (1f - moveW) * MathF.Sin(clockSec * 0.85f) * 0.14f;
            var targetHeadYaw = Math.Clamp(headLookYawRad + idleScan, -0.58f, 0.58f);
            var neckPitch = -twoBeat * (0.04f * walkW + 0.03f * trotW) + oneCos * 0.09f * gallopW + (guardAlert ? 0.12f : -0.04f) - lungeAlpha * 0.12f;
            var headPitch = -neckPitch * 0.55f + (guardAlert ? -0.10f : 0.04f);

            var wagAmp = guardAlert ? 0.10f : (0.34f * (1f - moveW) + 0.24f * walkW + 0.16f * trotW + 0.08f * gallopW);
            var tailBasePitch = guardAlert ? 0.42f : (0.12f * (1f - moveW) + 0.24f * walkW + 0.34f * trotW + 0.48f * gallopW);
            var tailBaseYaw = MathF.Sin(tailPhaseRad) * wagAmp;
            var tailTipPitch = 0.14f * (1f - gallopW) + 0.08f * MathF.Cos(tailPhaseRad);
            var tailTipYaw = MathF.Sin(tailPhaseRad - 0.85f) * wagAmp * 1.35f;

            return new K9QuadrupedPose(
                mode, bobY, swayX, pelvisPitch, pelvisRoll,
                spinePitch, spineYaw, chestPitch, chestYaw,
                neckPitch, targetHeadYaw * 0.45f, headPitch, targetHeadYaw * 0.55f,
                tailBasePitch, tailBaseYaw, tailTipPitch, tailTipYaw,
                flU, flL, flP, frU, frL, frP, rlU, rlL, rlP, rrU, rrL, rrP);
        }

        private static K9QuadrupedPose EvaluateLeapPose(float u, float headLookYawRad)
        {
            var cu = Math.Clamp(u, 0f, 1f);
            var air = MathF.Sin(cu * MathF.PI);
            var takeOff = 1f - SmoothStep(0.35f, 0.78f, cu);
            var land = SmoothStep(0.48f, 0.96f, cu);

            // Front legs tuck tightly on takeoff/apex, then reach forward to catch the far lawn landing.
            float fU = -0.82f * takeOff - 0.62f * land;
            float fL = 1.15f * takeOff + 0.18f * land;
            float fP = 0.55f * takeOff - 0.20f * land;

            // Rear legs extend sharply back at push-off, then tuck under the belly to clear the 1.05m wooden rail!
            float rU = 0.76f * takeOff - 0.42f * land;
            float rL = -0.35f * takeOff + 0.58f * land;
            float rP = 0.28f * takeOff - 0.38f * land;

            var arch = (cu - 0.5f) * 0.42f;
            var look = Math.Clamp(headLookYawRad, -0.35f, 0.35f);
            return new K9QuadrupedPose(
                K9GaitMode.Leap, 0f, 0f, -0.26f * MathF.Cos(cu * MathF.PI), 0f,
                arch * 0.6f, 0f, arch * 0.4f, 0f,
                -0.18f * air, look * 0.4f, 0.14f * air, look * 0.6f,
                0.55f * air, 0f, 0.15f, 0f,
                fU, fL, fP, fU * 0.94f, fL * 0.96f, fP, rU, rL, rP, rU * 0.94f, rL * 0.96f, rP);
        }

        // Godot +X right-hand rule on downward leg: negative X rotates leg FORWARD (+Z), positive X rotates BACKWARD (-Z).
        private static void ComputeFrontLeg(float c, float amp, float trotW, float gallopW, float moveW, out float upper, out float lower, out float paw)
        {
            const float stanceFrac = 0.56f;
            if (c < stanceFrac)
            {
                var t = c / stanceFrac; // 0 = forward strike, 1 = rear push-off
                upper = Mathf.Lerp(-amp, amp * 0.92f, t);
                var midLoad = MathF.Sin(t * MathF.PI);
                lower = (0.10f + 0.14f * midLoad) * moveW;
                paw = (-0.12f * (1f - t) + 0.22f * t) * moveW;
            }
            else
            {
                var s = (c - stanceFrac) / (1f - stanceFrac); // 0 = lift-off, 0.5 = mid-swing peak lift, 1 = reach strike
                var lift = MathF.Sin(s * MathF.PI);
                var ease = s * s * (3f - 2f * s);
                upper = Mathf.Lerp(amp * 0.92f, -amp, ease);
                lower = (0.58f + 0.28f * trotW + 0.42f * gallopW) * lift * moveW;
                paw = (0.45f * lift - 0.16f * SmoothStep(0.68f, 1.0f, s)) * moveW;
            }
        }

        private static void ComputeRearLeg(float c, float amp, float trotW, float gallopW, float moveW, out float upper, out float lower, out float paw)
        {
            const float stanceFrac = 0.55f;
            if (c < stanceFrac)
            {
                var t = c / stanceFrac;
                upper = Mathf.Lerp(-amp * 0.88f, amp * 1.08f, t);
                lower = (-0.12f - 0.24f * t * (1f + 0.4f * gallopW)) * moveW;
                paw = (0.24f * t - 0.10f * (1f - t)) * moveW;
            }
            else
            {
                var s = (c - stanceFrac) / (1f - stanceFrac);
                var lift = MathF.Sin(s * MathF.PI);
                var ease = s * s * (3f - 2f * s);
                upper = Mathf.Lerp(amp * 1.08f, -amp * 0.88f, ease);
                lower = (0.46f + 0.22f * trotW + 0.34f * gallopW) * lift * moveW;
                paw = (-0.42f * lift + 0.10f * SmoothStep(0.75f, 1.0f, s)) * moveW;
            }
        }

        public static Node3D BuildSkinnedWolfRig(ArrayMesh normalizedWolfMesh, out Skeleton3D skeleton)
        {
            skeleton = null;
            if (normalizedWolfMesh == null || normalizedWolfMesh.GetSurfaceCount() == 0) return null;
            if (_cachedSkinnedWolf == null || _cachedSourceRef != normalizedWolfMesh)
            {
                _cachedSkinnedWolf = BuildSkinnedArrayMesh(normalizedWolfMesh);
                _cachedWolfSkin = BuildWolfSkin();
                _cachedSourceRef = normalizedWolfMesh;
            }
            if (_cachedSkinnedWolf == null) return null;

            var skel = new Skeleton3D { Name = "K9WolfSkeleton" };
            for (var i = 0; i < BoneCount; i++) skel.AddBone(BoneNames[i]);
            for (var i = 0; i < BoneCount; i++)
            {
                if (BoneParents[i] >= 0) skel.SetBoneParent(i, BoneParents[i]);
                var localOrigin = BoneParents[i] >= 0 ? WorldRestJoints[i] - WorldRestJoints[BoneParents[i]] : WorldRestJoints[i];
                skel.SetBoneRest(i, new Transform3D(Basis.Identity, localOrigin));
            }
            skel.ResetBonePoses();

            var mi = new MeshInstance3D
            {
                Name = "K9SkinnedWolfMesh",
                Mesh = _cachedSkinnedWolf,
                Skin = _cachedWolfSkin,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            skel.AddChild(mi);
            mi.Skeleton = new NodePath("..");
            skeleton = skel;
            return skel;
        }

        public static void ApplyPoseToSkeleton(Skeleton3D skel, in K9QuadrupedPose p)
        {
            if (skel == null || !GodotObject.IsInstanceValid(skel)) return;
            skel.SetBonePosePosition(BonePelvis, WorldRestJoints[BonePelvis] + new Vector3(p.PelvisSwayX, p.PelvisBobY, 0f));
            SetBoneEuler(skel, BonePelvis, p.PelvisPitch, 0f, p.PelvisRoll);
            SetBoneEuler(skel, BoneSpine, p.SpinePitch, p.SpineYaw, 0f);
            SetBoneEuler(skel, BoneChest, p.ChestPitch, p.ChestYaw, 0f);
            SetBoneEuler(skel, BoneNeck, p.NeckPitch, p.NeckYaw, 0f);
            SetBoneEuler(skel, BoneHead, p.HeadPitch, p.HeadYaw, 0f);
            SetBoneEuler(skel, BoneTailBase, p.TailBasePitch, p.TailBaseYaw, 0f);
            SetBoneEuler(skel, BoneTailTip, p.TailTipPitch, p.TailTipYaw, 0f);

            SetBoneEuler(skel, BoneFLUpper, p.FLUpper, 0f, 0f);
            SetBoneEuler(skel, BoneFLLower, p.FLLower, 0f, 0f);
            SetBoneEuler(skel, BoneFLPaw, p.FLPaw, 0f, 0f);
            SetBoneEuler(skel, BoneFRUpper, p.FRUpper, 0f, 0f);
            SetBoneEuler(skel, BoneFRLower, p.FRLower, 0f, 0f);
            SetBoneEuler(skel, BoneFRPaw, p.FRPaw, 0f, 0f);
            SetBoneEuler(skel, BoneRLUpper, p.RLUpper, 0f, 0f);
            SetBoneEuler(skel, BoneRLLower, p.RLLower, 0f, 0f);
            SetBoneEuler(skel, BoneRLPaw, p.RLPaw, 0f, 0f);
            SetBoneEuler(skel, BoneRRUpper, p.RRUpper, 0f, 0f);
            SetBoneEuler(skel, BoneRRLower, p.RRLower, 0f, 0f);
            SetBoneEuler(skel, BoneRRPaw, p.RRPaw, 0f, 0f);
        }

        private static void SetBoneEuler(Skeleton3D skel, int bone, float rx, float ry, float rz) =>
            skel.SetBonePoseRotation(bone, Quaternion.FromEuler(new Vector3(rx, ry, rz)));

        private static Skin BuildWolfSkin()
        {
            var skin = new Skin();
            for (var i = 0; i < BoneCount; i++)
                skin.AddNamedBind(BoneNames[i], new Transform3D(Basis.Identity, -WorldRestJoints[i]));
            return skin;
        }

        private static ArrayMesh BuildSkinnedArrayMesh(ArrayMesh src)
        {
            var dst = new ArrayMesh();
            for (var s = 0; s < src.GetSurfaceCount(); s++)
            {
                var arrays = src.SurfaceGetArrays(s);
                if (arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array() is not { Length: > 0 } verts) continue;
                var bones = new int[verts.Length * 4];
                var weights = new float[verts.Length * 4];
                for (var i = 0; i < verts.Length; i++)
                {
                    ComputeWolfVertexWeights(verts[i], out var b0, out var b1, out var w0, out var w1);
                    var o = i * 4;
                    bones[o] = b0; bones[o + 1] = b1; bones[o + 2] = 0; bones[o + 3] = 0;
                    weights[o] = w0; weights[o + 1] = w1; weights[o + 2] = 0f; weights[o + 3] = 0f;
                }
                arrays[(int)Mesh.ArrayType.Bones] = bones;
                arrays[(int)Mesh.ArrayType.Weights] = weights;
                dst.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                var mat = src.SurfaceGetMaterial(s);
                if (mat != null) dst.SurfaceSetMaterial(s, mat);
            }
            return dst.GetSurfaceCount() > 0 ? dst : null;
        }

        // Smooth C1 anatomical skinning for normalized 0.72m wolf.glb; weights always sum to 1.000f.
        public static void ComputeWolfVertexWeights(Vector3 p, out int b0, out int b1, out float w0, out float w1)
        {
            float x = p.X, y = p.Y, z = p.Z;
            // 1. Tail (strictly behind rear legs: z < -0.432 or centerline rump tail z < -0.39 & |x| < 0.042).
            if (z < -0.432f || (z < -0.388f && MathF.Abs(x) < 0.042f && y < 0.50f))
            {
                var tipW = SmoothStep(0.38f, 0.22f, y);
                if (y > 0.43f && z > -0.44f) { b0 = BonePelvis; b1 = BoneTailBase; w1 = SmoothStep(-0.385f, -0.435f, z); w0 = 1f - w1; return; }
                b0 = BoneTailBase; b1 = BoneTailTip; w1 = tipW; w0 = 1f - tipW; return;
            }
            // 2. Neck & Head (forward of withers).
            if (z > 0.215f && y > 0.375f)
            {
                if (z < 0.315f) { b0 = BoneChest; b1 = BoneNeck; w1 = SmoothStep(0.215f, 0.315f, z); w0 = 1f - w1; return; }
                b0 = BoneNeck; b1 = BoneHead; w1 = SmoothStep(0.315f, 0.405f, z); w0 = 1f - w1; return;
            }
            // 3. Front Legs (FL: x >= 0, FR: x < 0, cleanly separated below belly y < 0.445).
            if (z > 0.015f && y < 0.445f)
            {
                var isLeft = x >= 0f;
                int uBone = isLeft ? BoneFLUpper : BoneFRUpper, lBone = isLeft ? BoneFLLower : BoneFRLower, pBone = isLeft ? BoneFLPaw : BoneFRPaw;
                if (y > 0.355f) { b0 = BoneChest; b1 = uBone; w1 = SmoothStep(0.445f, 0.355f, y); w0 = 1f - w1; return; }
                if (y > 0.195f) { b0 = uBone; b1 = lBone; w1 = SmoothStep(0.295f, 0.195f, y); w0 = 1f - w1; return; }
                b0 = lBone; b1 = pBone; w1 = SmoothStep(0.145f, 0.065f, y); w0 = 1f - w1; return;
            }
            // 4. Rear Legs (RL: x >= 0, RR: x < 0, z in [-0.432, -0.140], y < 0.455).
            if (z < -0.140f && y < 0.455f)
            {
                var isLeft = x >= 0f;
                int uBone = isLeft ? BoneRLUpper : BoneRRUpper, lBone = isLeft ? BoneRLLower : BoneRRLower, pBone = isLeft ? BoneRLPaw : BoneRRPaw;
                if (y > 0.365f) { b0 = BonePelvis; b1 = uBone; w1 = SmoothStep(0.455f, 0.365f, y); w0 = 1f - w1; return; }
                if (y > 0.195f) { b0 = uBone; b1 = lBone; w1 = SmoothStep(0.305f, 0.195f, y); w0 = 1f - w1; return; }
                b0 = lBone; b1 = pBone; w1 = SmoothStep(0.155f, 0.075f, y); w0 = 1f - w1; return;
            }
            // 5. Torso / Spine (Pelvis -> Spine -> Chest).
            if (z < -0.02f) { b0 = BonePelvis; b1 = BoneSpine; w1 = SmoothStep(-0.22f, -0.02f, z); w0 = 1f - w1; return; }
            b0 = BoneSpine; b1 = BoneChest; w1 = SmoothStep(-0.02f, 0.16f, z); w0 = 1f - w1;
        }

        public static bool RunPureGaitSelfTest(out string summary)
        {
            var idle = EvaluatePose(0f, 0f, 1.0f, 1.2f, 0.25f, false, 0f, 0f, false);
            var walk0 = EvaluatePose(1.35f, 0.1f, 2.0f, 2.0f, 0f, false, 0f, 0f, false);
            var walkQ = EvaluatePose(1.35f, MathF.PI * 0.5f, 2.5f, 2.5f, 0f, false, 0f, 0f, false);
            var trot = EvaluatePose(3.6f, 1.2f, 3.0f, 3.0f, 0f, false, 0f, 0f, false);
            var gallop = EvaluatePose(6.8f, 0.8f, 4.0f, 4.0f, 0f, false, 0f, 0f, false);
            var leap = EvaluatePose(4.0f, 0f, 0f, 0f, 0f, true, 0.35f, 0f, false);

            var p1 = AdvanceStridePhase(0f, 1.35f, 1.0f);
            var cadenceOk = p1 > 7.5f && p1 < 8.6f; // ~1.29 cycles/s at 1.35 m/s (1.05m stride!)
            var modesOk = idle.Mode == K9GaitMode.Idle && walk0.Mode == K9GaitMode.Walk
                && trot.Mode == K9GaitMode.Trot && gallop.Mode == K9GaitMode.Gallop && leap.Mode == K9GaitMode.Leap;
            // Verify 4-beat walk produces distinct FL/FR/RL/RR limb swing angles & mid-swing knee/hock flexion!
            var legsOk = MathF.Abs(walk0.FLUpper - walk0.FRUpper) > 0.25f
                && MathF.Abs(walkQ.RLUpper - walkQ.RRUpper) > 0.20f
                && MathF.Max(walkQ.FLLower, walkQ.FRLower) > 0.40f
                && trot.FLUpper * trot.RRUpper > 0f && trot.FLUpper * trot.FRUpper < 0f
                && MathF.Abs(trot.FLUpper - trot.RRUpper) < 0.14f // diagonal pair in trot!
                && MathF.Abs(gallop.SpinePitch) > 0.06f && leap.FLLower > 0.70f;

            // Verify anatomical vertex skinning weights cover paws, head, tail, and sum strictly to 1.0!
            ComputeWolfVertexWeights(new Vector3(0.07f, 0.05f, 0.16f), out var f0, out var f1, out var fw0, out var fw1);
            ComputeWolfVertexWeights(new Vector3(-0.07f, 0.05f, -0.36f), out var r0, out var r1, out var rw0, out var rw1);
            ComputeWolfVertexWeights(new Vector3(0f, 0.62f, 0.44f), out var h0, out var h1, out var hw0, out var hw1);
            ComputeWolfVertexWeights(new Vector3(0f, 0.16f, -0.49f), out var t0, out var t1, out var tw0, out var tw1);
            var skinOk = f1 == BoneFLPaw && r1 == BoneRRPaw && h1 == BoneHead && t1 == BoneTailTip
                && MathF.Abs((fw0 + fw1) - 1f) < 1e-4f && MathF.Abs((rw0 + rw1) - 1f) < 1e-4f
                && MathF.Abs((hw0 + hw1) - 1f) < 1e-4f && MathF.Abs((tw0 + tw1) - 1f) < 1e-4f
                && f0 >= 0 && r0 >= 0 && h0 >= 0 && t0 >= 0;

            var ok = cadenceOk && modesOk && legsOk && skinOk;
            summary = $"[K9Gait] Ok={ok} Modes={modesOk} Legs={legsOk} Cadence={cadenceOk} Skin={skinOk}";
            return ok;
        }

        private static float SmoothStep(float e0, float e1, float x)
        {
            var t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        private static float Wrap01(float v) { var r = v % 1f; return r < 0f ? r + 1f : r; }
        private static float Lerp3(float a, float b, float c, float wa, float wb, float wc)
        {
            var sum = wa + wb + wc;
            return sum > 1e-4f ? (a * wa + b * wb + c * wc) / sum : a;
        }
    }
}
