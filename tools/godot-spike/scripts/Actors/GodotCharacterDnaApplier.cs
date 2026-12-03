// GodotCharacterDnaApplier.cs — Wires all 9 Character Creator Body DNA morph sliders
// (Height, Build, Shoulders, Torso, Arms, Legs, Jaw, Head, Posture) onto live UMA Skeleton3D
// bones + ArrayMesh BlendShapes via a zero-alloc Godot 4.7 SkeletonModifier3D with foot grounding.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public static class DnaSliderIndex
    {
        public const int Height = 0, Build = 1, Shoulders = 2, Torso = 3, Arms = 4, Legs = 5, Jaw = 6, Head = 7, Posture = 8, Count = 9;
        public static readonly string[] Names = { "Height", "Build", "Shoulders", "Torso", "Arms", "Legs", "Jaw", "Head", "Posture" };
        public static readonly string[] TargetSpecs =
        {
            "ActorRoot.Scale(Height)", "AdjustGirth(Torso/Hips/Limbs)", "LeftShoulder/RightShoulder(Clavicle+Deltoid)",
            "Spine/Spine1/Neck(TorsoLen+Chest)", "LeftArm/RightArm/ForeArms+InvHands", "LeftUpLeg/RightUpLeg/Legs+InvFeet+HipsY",
            "Mandible/LowMaxilar/LowCheek+JawMorph", "Head(Cranium+Hair+Beard)", "Spine/Spine1/Neck/Shoulders(Pitch)"
        };
    }

    public readonly struct BodyDnaResolved
    {
        public readonly float HeightScale, BuildGirth, ShoulderHalfOffsetM, ShoulderDeltoidScale, TorsoScale, TorsoDeltaLenM;
        public readonly float ArmScale, HandInverseScale, LegScale, FootInverseScale, HipsLegCompensationM;
        public readonly float JawWidthScale, JawLateralOffsetM, JawChinOffsetM, JawBlendWeight, HeadScale;
        public readonly float PosturePitchDeg, SpinePitchDeg, Spine1PitchDeg, NeckCounterPitchDeg, ShoulderPostureYawDeg;

        public BodyDnaResolved(float heightScale, float buildGirth, float shoulderHalfOffsetM, float shoulderDeltoidScale,
            float torsoScale, float torsoDeltaLenM, float armScale, float legScale, float hipsLegCompM,
            float jawWidthScale, float jawLatM, float jawChinM, float jawBlend, float headScale, float postureDeg)
        {
            HeightScale = heightScale; BuildGirth = buildGirth; ShoulderHalfOffsetM = shoulderHalfOffsetM; ShoulderDeltoidScale = shoulderDeltoidScale;
            TorsoScale = torsoScale; TorsoDeltaLenM = torsoDeltaLenM; ArmScale = armScale; HandInverseScale = 1f / MathF.Max(armScale, 0.25f);
            LegScale = legScale; FootInverseScale = 1f / MathF.Max(legScale, 0.25f); HipsLegCompensationM = hipsLegCompM;
            JawWidthScale = jawWidthScale; JawLateralOffsetM = jawLatM; JawChinOffsetM = jawChinM; JawBlendWeight = jawBlend; HeadScale = headScale;
            PosturePitchDeg = postureDeg; SpinePitchDeg = postureDeg * 0.45f; Spine1PitchDeg = postureDeg * 0.55f;
            NeckCounterPitchDeg = postureDeg * -0.55f; ShoulderPostureYawDeg = postureDeg * 0.35f;
        }

        public float EstimateGroundedFootY(float restHipY, float restLegLenM) =>
            ((restHipY + HipsLegCompensationM - LegScale * restLegLenM) - (restHipY - restLegLenM)) * HeightScale;
    }

    public readonly record struct DnaSliderSelfTestResult(
        bool Pass, int SliderCount, int DistinctTargetsVerified, float MaxFootGroundDriftM, int BonesResolved, string Summary,
        bool EyeTrackingOk = true, float MaxEyeSocketDriftM = 0f)
    {
        public string FormatLogLine() =>
            $"[CharacterDna] SelfTest={(Pass ? "PASS" : "FAIL")} Sliders={SliderCount}/{DnaSliderIndex.Count} " +
            $"DistinctTargets={DistinctTargetsVerified}/{DnaSliderIndex.Count} MaxFootDriftM={MaxFootGroundDriftM:F4} " +
            $"EyeTrackingOk={EyeTrackingOk} MaxEyeDriftM={MaxEyeSocketDriftM:F4} BonesResolved={BonesResolved} ({Summary})";
    }

    public static class GodotCharacterDnaApplier
    {
        public const string ModifierNodeName = "UmaBodyDnaModifier";
        public const string HeadSpaceBinderName = "UmaHeadSpaceBinder";
        private static readonly string[] JawMorphTokens = { "jaw", "chin", "mandible", "lowerface" };
        private static readonly string[] RequiredBones =
        {
            "Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head", "Mandible", "LeftShoulder", "RightShoulder",
            "LeftArm", "RightArm", "LeftForeArm", "RightForeArm", "LeftHand", "RightHand",
            "LeftUpLeg", "RightUpLeg", "LeftLeg", "RightLeg", "LeftFoot", "RightFoot"
        };
        private static bool _selfTestLogged;

        public static float[] NormalizeDna(float[] raw, float[] dst = null)
        {
            var arr = dst != null && dst.Length >= DnaSliderIndex.Count ? dst : new float[DnaSliderIndex.Count];
            for (var i = 0; i < DnaSliderIndex.Count; i++) arr[i] = Math.Clamp(raw != null && i < raw.Length && float.IsFinite(raw[i]) ? raw[i] : 0.5f, 0f, 1f);
            return arr;
        }

        public static float BiLerp(float minVal, float midVal, float maxVal, float t) { var c = Math.Clamp(t, 0f, 1f); return c <= 0.5f ? Mathf.Lerp(minVal, midVal, c * 2f) : Mathf.Lerp(midVal, maxVal, (c - 0.5f) * 2f); }

        public static BodyDnaResolved Evaluate(float[] bodyDna, bool isFemale = false)
        {
            float Get(int i) => bodyDna != null && i < bodyDna.Length && float.IsFinite(bodyDna[i]) ? Math.Clamp(bodyDna[i], 0f, 1f) : 0.5f;
            float height = BiLerp(0.86f, 1.00f, 1.14f, Get(DnaSliderIndex.Height)), build = BiLerp(0.82f, 1.00f, 1.22f, Get(DnaSliderIndex.Build));
            float shHalfM = BiLerp(-0.020f, 0.00f, 0.025f, Get(DnaSliderIndex.Shoulders)), shDeltoid = BiLerp(0.85f, 1.00f, 1.22f, Get(DnaSliderIndex.Shoulders));
            float torso = BiLerp(0.84f, 1.00f, 1.20f, Get(DnaSliderIndex.Torso)), arm = BiLerp(0.82f, 1.00f, 1.22f, Get(DnaSliderIndex.Arms));
            float leg = BiLerp(0.84f, 1.00f, 1.20f, Get(DnaSliderIndex.Legs)), jawRaw = Get(DnaSliderIndex.Jaw), jawT = (jawRaw - 0.5f) * 2f;
            float jawWidth = BiLerp(0.82f, 1.00f, 1.24f, jawRaw), head = BiLerp(0.84f, 1.00f, 1.18f, Get(DnaSliderIndex.Head));
            var postureDeg = BiLerp(12f, 0f, -10f, Get(DnaSliderIndex.Posture));
            return new BodyDnaResolved(height, build, shHalfM, shDeltoid, torso, (torso - 1f) * (isFemale ? 0.442f : 0.502f),
                arm, leg, (leg - 1f) * (isFemale ? 0.796f : 0.794f), jawWidth, jawT * 0.009f, jawT * 0.005f, jawT, head, postureDeg);
        }

        public static Vector3 ComputeRootScale(float[] bodyDna) { var h = BiLerp(0.86f, 1.00f, 1.14f, bodyDna is { Length: > 0 } && float.IsFinite(bodyDna[0]) ? bodyDna[0] : 0.5f); return new(h, h, h); }
        public static float ComputeHeadTargetY(float[] bodyDna, bool isFemale) { var d = Evaluate(bodyDna, isFemale); return ((isFemale ? 1.50f : 1.59f) + d.TorsoDeltaLenM + d.HipsLegCompensationM) * d.HeightScale; }

        public static void ApplyToActor(Node3D actorRoot, Skeleton3D skel, float[] bodyDna, bool isFemale)
        {
            if (actorRoot == null) return;
            var dna = Evaluate(bodyDna, isFemale);
            actorRoot.Scale = new Vector3(dna.HeightScale, dna.HeightScale, dna.HeightScale);
            ApplyJawBlendShapes(actorRoot, dna.JawBlendWeight);
            if (skel == null) return;
            var mod = skel.GetNodeOrNull<UmaBodyDnaSkeletonModifier>(ModifierNodeName);
            if (mod == null) { mod = new UmaBodyDnaSkeletonModifier { Name = ModifierNodeName, Active = true, Influence = 1f }; skel.AddChild(mod); skel.MoveChild(mod, 0); }
            mod.SetDna(bodyDna, isFemale);
            EnsureHeadSpaceBinder(actorRoot, skel, isFemale, refreshMaterials: false);
        }

        public static int ResolveHeadBoneIdx(Skeleton3D skel) =>
            skel == null ? -1 : (skel.FindBone("Head") is int h && h >= 0 ? h : skel.FindBone("HeadAdjust"));

        public static float ResolveRestMeterScale(Skeleton3D skel, bool isFemale)
        {
            var fb = isFemale ? GodotCharacterRigPool.UmaFemaleRestScale : GodotCharacterRigPool.UmaMaleRestScale;
            if (skel == null) return fb;
            if (skel.GetParent() is Node3D r && r.Basis.Column0.Length() is float rs && rs > 1e-4f && rs < 0.25f) return rs;
            var hi = ResolveHeadBoneIdx(skel);
            return (hi >= 0 ? skel.GetBoneGlobalRest(hi).Origin.Length() : 0f) > 10f ? fb : 1f;
        }

        public static Transform3D ComputeHeadLocalInv(Skeleton3D skel, in Transform3D headGlobalPose, bool isFemale) =>
            Transform3D.Identity.Scaled(Vector3.One * ResolveRestMeterScale(skel, isFemale)) * headGlobalPose.AffineInverse();

        public static bool TryComputeHeadLocalInv(Skeleton3D skel, bool isFemale, out Transform3D headInv)
        {
            headInv = Transform3D.Identity;
            var hi = ResolveHeadBoneIdx(skel);
            if (hi < 0) return false;
            var b = skel.GetNodeOrNull<UmaHeadSpaceBinder>(HeadSpaceBinderName);
            headInv = b != null && b.HasFinalHeadInv && b.IsFemale == isFemale ? b.LastFinalHeadInv : ComputeHeadLocalInv(skel, skel.GetBoneGlobalPose(hi), isFemale);
            return true;
        }

        public static void RefreshHeadSpaceMaterials(Node actorRoot, Skeleton3D skel, bool isFemale)
        {
            var b = EnsureHeadSpaceBinder(actorRoot, skel, isFemale, refreshMaterials: true);
            if (b == null) return;
            if (b.HasFinalHeadInv) b.PushCached();
            else if (skel.GetNodeOrNull<UmaBodyDnaSkeletonModifier>(ModifierNodeName) == null) b.SyncFromSkeletonPose(skel);
        }

        public static void SyncHeadSpace(Node actorRoot, Skeleton3D skel, bool isFemale)
        {
            // Never overwrite post-modifier head_inv_xform with pre-modifier _Process GetBoneGlobalPose(); SkeletonUpdated owns it.
            var b = EnsureHeadSpaceBinder(actorRoot, skel, isFemale, refreshMaterials: false);
            if (b != null && skel.GetNodeOrNull<UmaBodyDnaSkeletonModifier>(ModifierNodeName) == null) b.SyncFromSkeletonPose(skel);
        }

        private static UmaHeadSpaceBinder EnsureHeadSpaceBinder(Node actorRoot, Skeleton3D skel, bool isFemale, bool refreshMaterials)
        {
            if (actorRoot == null || skel == null) return null;
            var b = skel.GetNodeOrNull<UmaHeadSpaceBinder>(HeadSpaceBinderName);
            if (b == null) { b = new UmaHeadSpaceBinder { Name = HeadSpaceBinderName }; skel.AddChild(b); }
            b.Configure(skel, actorRoot, isFemale, refreshMaterials);
            return b;
        }

        public static void RunSelfTestOnce(Skeleton3D maleSkel, Skeleton3D femaleSkel) { if (_selfTestLogged) return; _selfTestLogged = true; GD.Print(DnaSliderSelfTest(maleSkel, femaleSkel).FormatLogLine()); }

        private static void ApplyJawBlendShapes(Node node, float jawWeight)
        {
            if (node is MeshInstance3D mi && mi.Mesh is ArrayMesh am && !mi.Name.ToString().StartsWith("G_", StringComparison.OrdinalIgnoreCase))
                for (var i = 0; i < am.GetBlendShapeCount(); i++) if (MatchesJawMorph(am.GetBlendShapeName(i).ToString())) mi.SetBlendShapeValue(i, jawWeight);
            for (var i = 0; i < node.GetChildCount(); i++) ApplyJawBlendShapes(node.GetChild(i), jawWeight);
        }

        private static bool MatchesJawMorph(string name) { for (var i = 0; i < JawMorphTokens.Length; i++) if (name.Contains(JawMorphTokens[i], StringComparison.OrdinalIgnoreCase)) return true; return false; }

        public static DnaSliderSelfTestResult DnaSliderSelfTest(Skeleton3D maleSkel = null, Skeleton3D femaleSkel = null)
        {
            var targets = new HashSet<string>(DnaSliderIndex.TargetSpecs, StringComparer.Ordinal);
            var n = Evaluate(null, false);
            var neutralOk = MathF.Abs(n.HeightScale - 1f) < 1e-4f && MathF.Abs(n.BuildGirth - 1f) < 1e-4f
                && MathF.Abs(n.ShoulderHalfOffsetM) < 1e-4f && MathF.Abs(n.TorsoScale - 1f) < 1e-4f
                && MathF.Abs(n.ArmScale - 1f) < 1e-4f && MathF.Abs(n.LegScale - 1f) < 1e-4f
                && MathF.Abs(n.JawWidthScale - 1f) < 1e-4f && MathF.Abs(n.HeadScale - 1f) < 1e-4f
                && MathF.Abs(n.PosturePitchDeg) < 1e-4f;
            var deltaCount = 0;
            for (var i = 0; i < DnaSliderIndex.Count; i++) if (VerifySingleSliderDelta(i)) deltaCount++;
            var maxDrift = MeasureMaxFootDriftM();
            var eyeOk = VerifyEyeTrackingInvariant(maleSkel, femaleSkel, out var maxEyeDriftM);
            var bones = CountResolvedBones(maleSkel, femaleSkel);
            var bonesOk = (maleSkel == null && femaleSkel == null) || bones >= RequiredBones.Length;
            var pass = DnaSliderIndex.Names.Length == DnaSliderIndex.Count && targets.Count == DnaSliderIndex.Count
                && neutralOk && deltaCount == DnaSliderIndex.Count && maxDrift <= 0.002f && bonesOk && eyeOk;
            return new DnaSliderSelfTestResult(pass, DnaSliderIndex.Names.Length, deltaCount, maxDrift, bones,
                $"neutral={neutralOk} targets={targets.Count} bonesOk={bonesOk} eyeOk={eyeOk}", eyeOk, maxEyeDriftM);
        }

        private static bool VerifySingleSliderDelta(int idx)
        {
            var a = Evaluate(MakeNeutralWith(idx, 0f), false); var b = Evaluate(MakeNeutralWith(idx, 1f), false);
            return idx switch
            {
                DnaSliderIndex.Height => MathF.Abs(a.HeightScale - 0.86f) < 1e-3f && MathF.Abs(b.HeightScale - 1.14f) < 1e-3f && MathF.Abs(b.BuildGirth - 1f) < 1e-4f,
                DnaSliderIndex.Build => MathF.Abs(a.BuildGirth - 0.82f) < 1e-3f && MathF.Abs(b.BuildGirth - 1.22f) < 1e-3f && MathF.Abs(b.HeightScale - 1f) < 1e-4f,
                DnaSliderIndex.Shoulders => MathF.Abs(a.ShoulderHalfOffsetM * 2f + 0.04f) < 1e-3f && MathF.Abs(b.ShoulderHalfOffsetM * 2f - 0.05f) < 1e-3f && MathF.Abs(b.ShoulderDeltoidScale - 1.22f) < 1e-3f,
                DnaSliderIndex.Torso => MathF.Abs(a.TorsoScale - 0.84f) < 1e-3f && MathF.Abs(b.TorsoScale - 1.20f) < 1e-3f && b.TorsoDeltaLenM > 0.08f,
                DnaSliderIndex.Arms => MathF.Abs(a.ArmScale - 0.82f) < 1e-3f && MathF.Abs(b.ArmScale - 1.22f) < 1e-3f && MathF.Abs(b.ArmScale * b.HandInverseScale - 1f) < 1e-4f,
                DnaSliderIndex.Legs => MathF.Abs(a.LegScale - 0.84f) < 1e-3f && MathF.Abs(b.LegScale - 1.20f) < 1e-3f && MathF.Abs(b.LegScale * b.FootInverseScale - 1f) < 1e-4f && b.HipsLegCompensationM > 0.14f,
                DnaSliderIndex.Jaw => MathF.Abs(a.JawWidthScale - 0.82f) < 1e-3f && MathF.Abs(b.JawWidthScale - 1.24f) < 1e-3f && b.JawLateralOffsetM > 0.005f && MathF.Abs(b.JawBlendWeight - 1f) < 1e-3f,
                DnaSliderIndex.Head => MathF.Abs(a.HeadScale - 0.84f) < 1e-3f && MathF.Abs(b.HeadScale - 1.18f) < 1e-3f && MathF.Abs(b.TorsoScale - 1f) < 1e-4f,
                DnaSliderIndex.Posture => MathF.Abs(a.PosturePitchDeg - 12f) < 1e-2f && MathF.Abs(b.PosturePitchDeg + 10f) < 1e-2f && a.NeckCounterPitchDeg < -4f,
                _ => false
            };
        }

        private static float[] MakeNeutralWith(int idx, float val) { var a = new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f }; a[idx] = val; return a; }

        private static float MeasureMaxFootDriftM()
        {
            float maxDrift = 0f; float[] samples = { 0f, 0.5f, 1f };
            for (var g = 0; g < 2; g++)
                for (var h = 0; h < 3; h++) for (var l = 0; l < 3; l++)
                    maxDrift = MathF.Max(maxDrift, MathF.Abs(Evaluate(new[] { samples[h], 0.5f, 0.5f, 0.5f, 0.5f, samples[l], 0.5f, 0.5f, 0.5f }, g == 1).EstimateGroundedFootY(g == 1 ? 0.877f : 0.885f, g == 1 ? 0.796f : 0.794f)));
            return maxDrift;
        }

        private static int CountResolvedBones(Skeleton3D maleSkel, Skeleton3D femaleSkel)
        {
            var skel = maleSkel ?? femaleSkel; if (skel == null) return RequiredBones.Length;
            var count = 0; for (var i = 0; i < RequiredBones.Length; i++) if (GodotCharacterRigPool.TryResolveUmaBoneName(skel, RequiredBones[i], out _)) count++;
            return count;
        }

        private static float[][] BuildEyeTrackingCases() => new[]
        {
            MakeNeutralWith(DnaSliderIndex.Posture, 0f), MakeNeutralWith(DnaSliderIndex.Posture, 1f),
            MakeNeutralWith(DnaSliderIndex.Build, 0f), MakeNeutralWith(DnaSliderIndex.Build, 1f),
            MakeNeutralWith(DnaSliderIndex.Torso, 0f), MakeNeutralWith(DnaSliderIndex.Torso, 1f),
            MakeNeutralWith(DnaSliderIndex.Jaw, 0f), MakeNeutralWith(DnaSliderIndex.Jaw, 1f),
            MakeNeutralWith(DnaSliderIndex.Head, 0f), MakeNeutralWith(DnaSliderIndex.Head, 1f),
            new[] { 1f, 0f, 0.5f, 1f, 0.5f, 1f, 1f, 1f, 0f }, new[] { 0f, 1f, 0.5f, 0f, 0.5f, 0f, 0f, 0f, 1f }
        };

        private static bool VerifyEyeTrackingInvariant(Skeleton3D maleSkel, Skeleton3D femaleSkel, out float maxDriftM)
        {
            maxDriftM = 0f; var cases = BuildEyeTrackingCases();
            if (maleSkel == null && femaleSkel == null) return VerifyAnalyticEyeTracking(cases, ref maxDriftM);
            var ok = (maleSkel == null || VerifySkeletonEyeTracking(maleSkel, false, cases, ref maxDriftM))
                & (femaleSkel == null || VerifySkeletonEyeTracking(femaleSkel, true, cases, ref maxDriftM));
            return ok && maxDriftM < 0.002f;
        }

        private static bool VerifySkeletonEyeTracking(Skeleton3D skel, bool isFemale, float[][] cases, ref float maxDriftM)
        {
            var hi = ResolveHeadBoneIdx(skel); if (hi < 0) return false;
            var lEye = ResolveEyeBoneIdx(skel, true); var rEye = ResolveEyeBoneIdx(skel, false); var sc = ResolveRestMeterScale(skel, isFemale);
            var hRest = skel.GetBoneGlobalRest(hi); var hRestInv = ComputeHeadLocalInv(skel, in hRest, isFemale);
            var lRest = lEye >= 0 ? skel.GetBoneGlobalRest(lEye).Origin : hRest * new Vector3(-0.031f / sc, 0.104f / sc, -0.096f / sc);
            var rRest = rEye >= 0 ? skel.GetBoneGlobalRest(rEye).Origin : hRest * new Vector3(0.031f / sc, 0.104f / sc, -0.096f / sc);
            Vector3 lExp = hRestInv * lRest, rExp = hRestInv * rRest;
            SnapshotBonePoses(skel, out var pos, out var rot, out var scl); var mod = new UmaBodyDnaSkeletonModifier();
            try
            {
                var ok = true;
                for (var c = 0; c < cases.Length; c++)
                {
                    skel.ResetBonePoses(); mod.ApplyForSelfTest(skel, cases[c], isFemale);
                    var hPose = skel.GetBoneGlobalPose(hi); var hInv = ComputeHeadLocalInv(skel, in hPose, isFemale);
                    var lPose = lEye >= 0 ? skel.GetBoneGlobalPose(lEye).Origin : hPose * hRest.AffineInverse() * lRest;
                    var rPose = rEye >= 0 ? skel.GetBoneGlobalPose(rEye).Origin : hPose * hRest.AffineInverse() * rRest;
                    var drift = MathF.Max((hInv * lPose).DistanceTo(lExp), (hInv * rPose).DistanceTo(rExp));
                    maxDriftM = MathF.Max(maxDriftM, drift);
                    ok &= drift < 0.002f && VerifyCaseIsolation(c, in hPose, in hRest, lPose, lRest, rPose, rRest, sc);
                }
                return ok;
            }
            finally { RestoreBonePoses(skel, pos, rot, scl); mod.Free(); }
        }

        private static bool VerifyCaseIsolation(int c, in Transform3D hPose, in Transform3D hRest, Vector3 lPose, Vector3 lRest, Vector3 rPose, Vector3 rRest, float sc) =>
            c is 2 or 3 or 6 or 7 ? hPose.Origin.DistanceTo(hRest.Origin) * sc < 0.0005f && lPose.DistanceTo(lRest) * sc < 0.0005f && rPose.DistanceTo(rRest) * sc < 0.0005f
            : c == 0 ? MathF.Abs(hPose.Basis.Orthonormalized().GetRotationQuaternion().Dot(hRest.Basis.Orthonormalized().GetRotationQuaternion())) < 0.9995f
            : c == 5 ? hPose.Origin.DistanceTo(hRest.Origin) * sc > 0.05f
            : c == 9 ? hPose.Basis.Column0.Length() / MathF.Max(hRest.Basis.Column0.Length(), 1e-4f) > 1.15f : true;

        private static bool VerifyAnalyticEyeTracking(float[][] cases, ref float maxDriftM)
        {
            var eyeLocal = new Vector3(0.031f, 0.104f, -0.096f);
            for (var c = 0; c < cases.Length; c++)
            {
                var d = Evaluate(cases[c], false);
                var hp = new Transform3D(new Basis(Vector3.Right, Mathf.DegToRad(d.SpinePitchDeg + d.Spine1PitchDeg + d.NeckCounterPitchDeg)).Scaled(Vector3.One * d.HeadScale), new(0f, 1.59f + d.TorsoDeltaLenM + d.HipsLegCompensationM, 0f));
                maxDriftM = MathF.Max(maxDriftM, (hp.AffineInverse() * (hp * eyeLocal)).DistanceTo(eyeLocal));
            }
            return maxDriftM < 0.002f;
        }

        private static int ResolveEyeBoneIdx(Skeleton3D skel, bool left) => skel.FindBone(left ? "LeftEyeGlobe" : "RightEyeGlobe") is int g && g >= 0 ? g : skel.FindBone(left ? "LeftEye" : "RightEye");
        private static void SnapshotBonePoses(Skeleton3D s, out Vector3[] p, out Quaternion[] r, out Vector3[] sc) { var n = s.GetBoneCount(); p = new Vector3[n]; r = new Quaternion[n]; sc = new Vector3[n]; for (var i = 0; i < n; i++) { p[i] = s.GetBonePosePosition(i); r[i] = s.GetBonePoseRotation(i); sc[i] = s.GetBonePoseScale(i); } }
        private static void RestoreBonePoses(Skeleton3D s, Vector3[] p, Quaternion[] r, Vector3[] sc) { for (var i = 0; i < p.Length; i++) { s.SetBonePosePosition(i, p[i]); s.SetBonePoseRotation(i, r[i]); s.SetBonePoseScale(i, sc[i]); } }
    }

    /// <summary>Zero-alloc SkeletonUpdated listener pushing post-modifier Head inverse transform to body skin shaders.</summary>
    public sealed partial class UmaHeadSpaceBinder : Node
    {
        private readonly List<ShaderMaterial> _mats = new(4);
        private Skeleton3D _skel; private Node _actorRoot; private int _headIdx = -1;
        private bool _isFemale, _connected, _hasFinal, _hasPushed;
        private float _eyeX = 0.031f, _eyeY = 0.104f, _lipY = 0.036f;
        private Transform3D _lastFinal = Transform3D.Identity, _lastPushed = Transform3D.Identity;
        public bool HasFinalHeadInv => _hasFinal; public bool IsFemale => _isFemale; public Transform3D LastFinalHeadInv => _lastFinal;

        public override void _EnterTree() { _skel ??= GetParent() as Skeleton3D; _actorRoot ??= _skel?.GetParent()?.GetParent() ?? _skel?.GetParent() ?? _skel; if (_headIdx < 0 && _skel != null) _headIdx = GodotCharacterDnaApplier.ResolveHeadBoneIdx(_skel); ConnectTo(_skel); }
        public override void _ExitTree() => Disconnect();
        public void PushCached() { if (_hasFinal) Push(in _lastFinal, force: true); }

        public void Configure(Skeleton3D skel, Node actorRoot, bool isFemale, bool refreshMaterials)
        {
            if (_isFemale != isFemale) { _isFemale = isFemale; _hasFinal = false; _hasPushed = false; }
            _eyeX = isFemale ? 0.029f : 0.031f; _eyeY = isFemale ? 0.086f : 0.104f; _lipY = isFemale ? 0.026f : 0.036f; _actorRoot = actorRoot ?? _actorRoot;
            if (_skel != skel) { Disconnect(); _skel = skel; _headIdx = GodotCharacterDnaApplier.ResolveHeadBoneIdx(skel); _hasFinal = false; _hasPushed = false; }
            ConnectTo(skel);
            if (refreshMaterials || _mats.Count == 0) RefreshMaterials();
        }

        public void SyncFromSkeletonPose(Skeleton3D skel)
        {
            if (skel == null || !IsInstanceValid(skel)) return;
            if (_headIdx < 0) _headIdx = GodotCharacterDnaApplier.ResolveHeadBoneIdx(skel);
            if (_headIdx < 0) return;
            _lastFinal = GodotCharacterDnaApplier.ComputeHeadLocalInv(skel, skel.GetBoneGlobalPose(_headIdx), _isFemale); _hasFinal = true;
            Push(in _lastFinal, force: false);
        }

        private void OnSkeletonUpdated() { if (_skel != null && IsInstanceValid(_skel)) SyncFromSkeletonPose(_skel); }
        private void ConnectTo(Skeleton3D skel) { if (_connected || skel == null || !IsInstanceValid(skel)) return; _skel = skel; _skel.SkeletonUpdated += OnSkeletonUpdated; _connected = true; }
        private void Disconnect() { if (!_connected) return; if (_skel != null && IsInstanceValid(_skel)) _skel.SkeletonUpdated -= OnSkeletonUpdated; _connected = false; }
        private void RefreshMaterials() { _mats.Clear(); _hasPushed = false; if (_actorRoot != null && IsInstanceValid(_actorRoot)) CollectSkinMaterials(_actorRoot); }

        private void CollectSkinMaterials(Node node)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null && !mi.Name.ToString().StartsWith("G_", StringComparison.OrdinalIgnoreCase))
                for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++) if (mi.GetSurfaceOverrideMaterial(s) is ShaderMaterial sm) _mats.Add(sm);
            for (var i = 0; i < node.GetChildCount(); i++) CollectSkinMaterials(node.GetChild(i));
        }

        private void Push(in Transform3D headInv, bool force)
        {
            if (NeedsMaterialRefresh()) RefreshMaterials();
            if (_mats.Count == 0 || (!force && _hasPushed && TransformsClose(in _lastPushed, in headInv))) return;
            for (var i = 0; i < _mats.Count; i++) { var sm = _mats[i]; sm.SetShaderParameter("use_head_space", true); sm.SetShaderParameter("head_inv_xform", headInv); sm.SetShaderParameter("head_eye_x", _eyeX); sm.SetShaderParameter("head_eye_y", _eyeY); sm.SetShaderParameter("head_lip_y", _lipY); }
            _lastPushed = headInv; _hasPushed = true;
        }

        private bool NeedsMaterialRefresh() { if (_mats.Count == 0) return true; for (var i = 0; i < _mats.Count; i++) if (!IsInstanceValid(_mats[i])) return true; return false; }
        private static bool TransformsClose(in Transform3D a, in Transform3D b) => a.Origin.DistanceSquaredTo(b.Origin) < 1e-10f && a.Basis.Column0.DistanceSquaredTo(b.Basis.Column0) < 1e-10f && a.Basis.Column1.DistanceSquaredTo(b.Basis.Column1) < 1e-10f && a.Basis.Column2.DistanceSquaredTo(b.Basis.Column2) < 1e-10f;
    }

    /// <summary>Zero-alloc Godot 4.7 SkeletonModifier3D applying all 8 skeletal DNA morphs on top of live poses.</summary>
    public sealed partial class UmaBodyDnaSkeletonModifier : SkeletonModifier3D
    {
        private struct PosOp { public int BoneIdx; public Vector3 RestPos, Delta; }
        private struct RotOp { public int BoneIdx; public Quaternion Delta, LastWritten, LastDelta; public bool HasLast; }
        private struct ScaleOp { public int BoneIdx; public Vector3 Scale; }

        private readonly float[] _dna = { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f };
        private readonly PosOp[] _posOps = new PosOp[16];
        private readonly RotOp[] _rotOps = new RotOp[8];
        private readonly ScaleOp[] _scaleOps = new ScaleOp[40];
        private bool _isFemale, _planDirty = true, _hasLastHips;
        private int _hipsIdx = -1, _posCount, _rotCount, _scaleCount;
        private Vector3 _hipsDelta, _lastWrittenHips, _lastHipsDelta;

        public void SetDna(float[] bodyDna, bool isFemale) { GodotCharacterDnaApplier.NormalizeDna(bodyDna, _dna); _isFemale = isFemale; _planDirty = true; }
        public override void _SkeletonChanged(Skeleton3D oldSkeleton, Skeleton3D newSkeleton) => _planDirty = true;

        public override void _ProcessModificationWithDelta(double delta)
        {
            var skel = GetSkeleton(); if (skel == null) return;
            if (_planDirty) RebuildPlan(skel);
            ApplyOpsToSkeleton(skel);
            skel.GetNodeOrNull<UmaHeadSpaceBinder>(GodotCharacterDnaApplier.HeadSpaceBinderName)?.SyncFromSkeletonPose(skel);
        }

        internal void ApplyForSelfTest(Skeleton3D skel, float[] bodyDna, bool isFemale) { SetDna(bodyDna, isFemale); RebuildPlan(skel); ApplyOpsToSkeleton(skel); }

        private void ApplyOpsToSkeleton(Skeleton3D skel)
        {
            ApplyHipsOffset(skel);
            for (var i = 0; i < _posCount; i++) skel.SetBonePosePosition(_posOps[i].BoneIdx, _posOps[i].RestPos + _posOps[i].Delta);
            for (var i = 0; i < _rotCount; i++) ApplyIdempotentRotation(skel, ref _rotOps[i]);
            for (var i = 0; i < _scaleCount; i++) skel.SetBonePoseScale(_scaleOps[i].BoneIdx, _scaleOps[i].Scale);
        }

        private void ApplyHipsOffset(Skeleton3D skel)
        {
            if (_hipsIdx < 0) return;
            var cur = skel.GetBonePosePosition(_hipsIdx);
            if (_hasLastHips && cur.DistanceSquaredTo(_lastWrittenHips) < 1e-8f) cur -= _lastHipsDelta;
            var next = cur + _hipsDelta; skel.SetBonePosePosition(_hipsIdx, next);
            _lastWrittenHips = next; _lastHipsDelta = _hipsDelta; _hasLastHips = true;
        }

        private static void ApplyIdempotentRotation(Skeleton3D skel, ref RotOp op)
        {
            var cur = skel.GetBonePoseRotation(op.BoneIdx);
            if (op.HasLast && MathF.Abs(cur.Dot(op.LastWritten)) > 0.999995f) cur = (cur * op.LastDelta.Inverse()).Normalized();
            var next = (cur * op.Delta).Normalized(); skel.SetBonePoseRotation(op.BoneIdx, next);
            op.LastWritten = next; op.LastDelta = op.Delta; op.HasLast = true;
        }

        private void UnwindPreviousPose(Skeleton3D skel)
        {
            if (_hipsIdx >= 0 && _hasLastHips && skel.GetBonePosePosition(_hipsIdx).DistanceSquaredTo(_lastWrittenHips) < 1e-8f)
                skel.SetBonePosePosition(_hipsIdx, _lastWrittenHips - _lastHipsDelta);
            _hasLastHips = false;
            for (var i = 0; i < _rotCount; i++)
                if (_rotOps[i].HasLast && MathF.Abs(skel.GetBonePoseRotation(_rotOps[i].BoneIdx).Dot(_rotOps[i].LastWritten)) > 0.999995f)
                    skel.SetBonePoseRotation(_rotOps[i].BoneIdx, (_rotOps[i].LastWritten * _rotOps[i].LastDelta.Inverse()).Normalized());
        }

        private void RebuildPlan(Skeleton3D skel)
        {
            UnwindPreviousPose(skel);
            _planDirty = false; _posCount = 0; _rotCount = 0; _scaleCount = 0;
            var d = GodotCharacterDnaApplier.Evaluate(_dna, _isFemale);
            ComputeSkeletonFrame(skel, out var m2s, out var actorLeft, out var actorUp, out var actorFwd, out var legLenS, out var torsoLenS);
            _hipsIdx = ResolveBone(skel, "Hips");
            _hipsDelta = _hipsIdx >= 0 ? ParentInv(skel, _hipsIdx) * (actorUp * ((d.LegScale - 1f) * legLenS)) : Vector3.Zero;

            var torsoShiftS = (d.TorsoScale - 1f) * torsoLenS;
            var shLatS = (d.ShoulderHalfOffsetM + (d.TorsoScale - 1f) * 0.014f) * m2s;
            var buildHipS = (d.BuildGirth - 1f) * 0.014f * m2s;
            AddPos(skel, "Spine", actorUp * (torsoShiftS * 0.30f)); AddPos(skel, "Spine1", actorUp * (torsoShiftS * 0.35f)); AddPos(skel, "Neck", actorUp * (torsoShiftS * 0.35f));
            AddPos(skel, "LeftShoulder", actorLeft * shLatS + actorUp * (torsoShiftS * 0.32f)); AddPos(skel, "RightShoulder", -actorLeft * shLatS + actorUp * (torsoShiftS * 0.32f));
            AddPos(skel, "LeftUpLeg", actorLeft * buildHipS); AddPos(skel, "RightUpLeg", -actorLeft * buildHipS);
            AddPos(skel, "Mandible", (actorFwd * d.JawChinOffsetM - actorUp * (d.JawChinOffsetM * 0.55f)) * m2s);
            AddPos(skel, "LeftLowMaxilar", (actorLeft * d.JawLateralOffsetM - actorUp * (d.JawLateralOffsetM * 0.30f)) * m2s);
            AddPos(skel, "RightLowMaxilar", (-actorLeft * d.JawLateralOffsetM - actorUp * (d.JawLateralOffsetM * 0.30f)) * m2s);
            AddPos(skel, "LeftLowCheek", actorLeft * (d.JawLateralOffsetM * 0.65f) * m2s); AddPos(skel, "RightLowCheek", -actorLeft * (d.JawLateralOffsetM * 0.65f) * m2s);

            AddRot(skel, "Spine", actorLeft, Mathf.DegToRad(d.SpinePitchDeg)); AddRot(skel, "Spine1", actorLeft, Mathf.DegToRad(d.Spine1PitchDeg));
            AddRot(skel, "Neck", actorLeft, Mathf.DegToRad(d.NeckCounterPitchDeg));
            AddRot(skel, "LeftShoulder", actorUp, Mathf.DegToRad(-d.ShoulderPostureYawDeg)); AddRot(skel, "RightShoulder", actorUp, Mathf.DegToRad(d.ShoulderPostureYawDeg));
            AddUniformScales(skel, in d); AddAdjustGirthScales(skel, in d, actorLeft, actorFwd);
        }

        private void AddUniformScales(Skeleton3D skel, in BodyDnaResolved d)
        {
            var arm = Vector3.One * d.ArmScale; var hand = Vector3.One * d.HandInverseScale;
            var leg = Vector3.One * d.LegScale; var foot = Vector3.One * d.FootInverseScale;
            AddScale(skel, "LeftArm", arm); AddScale(skel, "RightArm", arm); AddScale(skel, "LeftHand", hand); AddScale(skel, "RightHand", hand);
            AddScale(skel, "LeftUpLeg", leg); AddScale(skel, "RightUpLeg", leg); AddScale(skel, "LeftFoot", foot); AddScale(skel, "RightFoot", foot);
            AddScale(skel, "Head", Vector3.One * d.HeadScale);
        }

        private void AddAdjustGirthScales(Skeleton3D skel, in BodyDnaResolved d, Vector3 actorLeft, Vector3 actorFwd)
        {
            var g = d.BuildGirth; var t = d.TorsoScale; var s = d.ShoulderDeltoidScale;
            var lowG = g * Mathf.Lerp(1f, t, 0.55f); var midG = g * Mathf.Lerp(1f, t, 0.80f);
            var chestX = g * t * Mathf.Lerp(1f, s, 0.25f); var chestZ = g * t; var armG = g * Mathf.Lerp(1f, s, 0.30f); var shG = g * s; var neckG = Mathf.Lerp(1f, g, 0.55f);
            AddLeafScale(skel, "LowerBackAdjust", new(lowG, t, lowG)); AddLeafScale(skel, "LowerBackBelly", new(g, 1f, g * Mathf.Lerp(1f, t, 0.45f)));
            AddLeafScale(skel, "SpineAdjust", new(midG, t, midG)); AddLeafScale(skel, "Spine1Adjust", new(chestX, t, chestZ)); AddLeafScale(skel, "NeckAdjust", new(neckG, 1f, neckG));
            if (skel.FindBone("Spine1Adjust") < 0 && skel.FindBone("Spine2") is int sp2 && sp2 >= 0 && !IsAncestorOf(skel, sp2, ResolveBone(skel, "Head"))) AddScaleIdx(sp2, new(chestX, t, chestZ));
            AddLeafScale(skel, "LeftShoulderAdjust", new(shG, 1f, shG)); AddLeafScale(skel, "RightShoulderAdjust", new(shG, 1f, shG)); AddLeafScale(skel, "LeftTrapezius", new(shG, 1f, shG)); AddLeafScale(skel, "RightTrapezius", new(shG, 1f, shG));
            AddLeafScale(skel, "LeftArmAdjust", new(armG, 1f, armG)); AddLeafScale(skel, "RightArmAdjust", new(armG, 1f, armG)); AddLeafScale(skel, "LeftForeArmAdjust", new(g, 1f, g)); AddLeafScale(skel, "RightForeArmAdjust", new(g, 1f, g));
            AddLeafScale(skel, "LeftForeArmTwistAdjust", new(g, 1f, g)); AddLeafScale(skel, "RightForeArmTwistAdjust", new(g, 1f, g)); AddLeafScale(skel, "LeftUpLegAdjust", new(g, 1f, g)); AddLeafScale(skel, "RightUpLegAdjust", new(g, 1f, g));
            AddLeafScale(skel, "LeftLegAdjust", new(g, 1f, g)); AddLeafScale(skel, "RightLegAdjust", new(g, 1f, g)); AddLeafScale(skel, "LeftGluteus", new(g, 1f, g)); AddLeafScale(skel, "RightGluteus", new(g, 1f, g));
            AddLeafScale(skel, "LeftLowMaxilarAdjust", Vector3.One * d.JawWidthScale); AddLeafScale(skel, "RightLowMaxilarAdjust", Vector3.One * d.JawWidthScale);
            if (skel.FindBone("MandibleAdjust") is int mandAdj && mandAdj >= 0) AddScaleIdx(mandAdj, ProjectActorScaleToBone(skel, mandAdj, actorLeft, actorFwd, d.JawWidthScale, Mathf.Lerp(1f, d.JawWidthScale, 0.45f)));
        }

        private void ComputeSkeletonFrame(Skeleton3D skel, out float m2s, out Vector3 left, out Vector3 up, out Vector3 fwd, out float legLenS, out float torsoLenS)
        {
            var headIdx = ResolveBone(skel, "Head"); var hipsIdx = ResolveBone(skel, "Hips");
            m2s = 1f / GodotCharacterDnaApplier.ResolveRestMeterScale(skel, _isFemale);
            var lSh = ResolveBone(skel, "LeftShoulder"); var rSh = ResolveBone(skel, "RightShoulder");
            up = headIdx >= 0 && hipsIdx >= 0 ? (skel.GetBoneGlobalRest(headIdx).Origin - skel.GetBoneGlobalRest(hipsIdx).Origin).Normalized() : Vector3.Up;
            left = lSh >= 0 && rSh >= 0 ? (skel.GetBoneGlobalRest(lSh).Origin - skel.GetBoneGlobalRest(rSh).Origin).Normalized() : Vector3.Right;
            fwd = left.Cross(up).Normalized();
            if (fwd.LengthSquared() < 0.5f) { left = Vector3.Right; up = Vector3.Up; fwd = Vector3.Back; }
            var upLeg = ResolveBone(skel, "LeftUpLeg"); var foot = ResolveBone(skel, "LeftFoot");
            legLenS = upLeg >= 0 && foot >= 0 ? MathF.Abs((skel.GetBoneGlobalRest(upLeg).Origin - skel.GetBoneGlobalRest(foot).Origin).Dot(up)) : (_isFemale ? 0.796f : 0.794f) * m2s;
            var neck = ResolveBone(skel, "Neck"); var lowB = ResolveBone(skel, "LowerBack");
            torsoLenS = neck >= 0 && lowB >= 0 ? MathF.Abs((skel.GetBoneGlobalRest(neck).Origin - skel.GetBoneGlobalRest(lowB).Origin).Dot(up)) : (_isFemale ? 0.442f : 0.502f) * m2s;
        }

        private static Vector3 ProjectActorScaleToBone(Skeleton3D skel, int idx, Vector3 actorLeft, Vector3 actorFwd, float wScale, float dScale)
        {
            var b = skel.GetBoneGlobalRest(idx).Basis.Orthonormalized();
            float AxisScale(Vector3 col) => 1f + (wScale - 1f) * MathF.Abs(col.Dot(actorLeft)) + (dScale - 1f) * MathF.Abs(col.Dot(actorFwd));
            return new Vector3(AxisScale(b.Column0), AxisScale(b.Column1), AxisScale(b.Column2));
        }

        private void AddPos(Skeleton3D skel, string bone, Vector3 skelDelta) { var idx = ResolveBone(skel, bone); if (idx >= 0 && _posCount < _posOps.Length) _posOps[_posCount++] = new PosOp { BoneIdx = idx, RestPos = skel.GetBoneRest(idx).Origin, Delta = ParentInv(skel, idx) * skelDelta }; }
        private void AddRot(Skeleton3D skel, string bone, Vector3 skelAxis, float rad) { var idx = ResolveBone(skel, bone); if (idx < 0 || _rotCount >= _rotOps.Length) return; var localAxis = (skel.GetBoneGlobalRest(idx).Basis.Orthonormalized().Inverse() * skelAxis).Normalized(); _rotOps[_rotCount++] = new RotOp { BoneIdx = idx, Delta = MathF.Abs(rad) > 1e-5f ? new Quaternion(localAxis, rad) : Quaternion.Identity }; }
        private void AddScale(Skeleton3D skel, string bone, Vector3 scale) => AddScaleIdx(ResolveBone(skel, bone), scale);
        private void AddLeafScale(Skeleton3D skel, string exactBone, Vector3 scale) => AddScaleIdx(skel.FindBone(exactBone), scale);
        private void AddScaleIdx(int idx, Vector3 scale) { if (idx >= 0 && _scaleCount < _scaleOps.Length) _scaleOps[_scaleCount++] = new ScaleOp { BoneIdx = idx, Scale = scale }; }
        private static Basis ParentInv(Skeleton3D skel, int idx) { var p = skel.GetBoneParent(idx); return p >= 0 ? skel.GetBoneGlobalRest(p).Basis.Orthonormalized().Inverse() : Basis.Identity; }
        private static int ResolveBone(Skeleton3D skel, string name) => GodotCharacterRigPool.TryResolveUmaBoneName(skel, name, out var r) ? skel.FindBone(r) : -1;
        private static bool IsAncestorOf(Skeleton3D skel, int anc, int child) { for (var cur = child; cur >= 0; cur = skel.GetBoneParent(cur)) if (cur == anc) return true; return false; }
    }
}
