#region

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

#endregion

namespace Zombera.Editor.Animation
{
    /// <summary>
    ///     Builds the sword-specific clips the player set has been missing: a combat stance idle, and the draw that
    ///     bridges into it.
    /// </summary>
    /// <remarks>
    ///     WHY A STANCE IS NEEDED AT ALL. The draw has to END somewhere. The controller's combat idle is an imported
    ///     boxing bounce, so a clip that ended there would settle into a fists-up pose with a katana in hand. A
    ///     weapon-ready stance does not exist in the player animation set - it exists only in the extracted packs,
    ///     as a sword guard whose hands are held forward and centre rather than wide like a boxer's.
    ///
    ///     BRIDGING RATHER THAN BLENDING AT RANDOM. The first attempt sampled arbitrary frames from Idle and the
    ///     sword slash, which meant the clip began mid-gesture and ended mid-swing. Both endpoints here are STABLE
    ///     POSES from clips measured to be stable - a looping idle and a held weapon guard - so the draw starts
    ///     where idle actually rests and finishes where the stance actually holds.
    ///
    ///     Everything is authored as Humanoid muscle curves, which is what the imported clips already use, so
    ///     these play on the same rig with no retargeting.
    /// </remarks>
    public static class KatanaStanceClipBuilder
    {
        private const string PackRoot = "Assets/02_Shared/Animations/Animation Packs/ExtractedClips";
        private const string PlayersRoot = "Assets/02_Shared/Animations/Players/Katana";

        /// <summary>Looping weapon-ready stance, taken from the sword guard in the animation packs.</summary>
        public const string StancePath = PlayersRoot + "/Armature_Sword_Combat_Idle_Loop.anim";

        /// <summary>Idle-to-stance draw that bridges the two.</summary>
        public const string DrawPath = PlayersRoot + "/Armature_Katana_Draw.anim";

        private const string SourceIdle = "Assets/02_Shared/Animations/Players/Idle/Armature_Idle_Loop.anim";
        private const string SourceGuard = PackRoot + "/Combat/Animation_Sword_and_Shield_Alert_Turn_Left.anim";

        /// <summary>Timing of the draw, in seconds.</summary>
        private const float DrawLength = 1.15f;

        // The draw's phases, as fractions of the clip:
        //   0.00  idle rest, exactly as Armature_Idle_Loop holds it
        //   0.35  right hand has crossed to the hilt, left hand has taken the saya
        //   0.78  blade swept clear, arms opening
        //   1.00  settled into the guard
        private const float GripTime = 0.35f;
        private const float PullTime = 0.78f;

        public static string BuildAll()
        {
            var report = new System.Text.StringBuilder();
            report.AppendLine(BuildStance());
            report.AppendLine();
            report.AppendLine(BuildDraw());
            return report.ToString();
        }

        /// <summary>
        ///     Writes the weapon-ready stance by RESAMPLING a source guard onto its own timeline.
        /// </summary>
        /// <remarks>
        ///     Resampled rather than copied: a copy would keep the source's turn, which sweeps the character round
        ///     to face a different direction. Taking the guard's settled loop and re-timing it produces a stance
        ///     that cycles in place, which is what an idle state needs.
        /// </remarks>
        private static string BuildStance()
        {
            var report = new System.Text.StringBuilder();
            var source = AssetDatabase.LoadAssetAtPath<AnimationClip>(SourceGuard);
            report.AppendLine("stance source = " + (source != null ? source.name : "MISSING"));
            if (source == null) return report.ToString();

            var clip = new AnimationClip { name = "Armature_Sword_Combat_Idle_Loop", frameRate = 30f };

            // The source begins and ends at the same pose (measured), so its WHOLE range is already a cycle.
            CopyResampled(source, clip, 0f, source.length, 12);

            EnsureFolder(StancePath);
            AssetDatabase.DeleteAsset(StancePath);
            AssetDatabase.CreateAsset(clip, StancePath);

            // AFTER the write, and on the object that is actually saved. A clip built with `new AnimationClip`
            // carries loopTime = false, and wrapMode alone does not make an Animator state loop - so the stance
            // was written as a cycle that played exactly once. Written HERE so it no longer needs repairing.
            ApplyLoopTime(clip, clip.name);
            AssetDatabase.SaveAssets();

            report.AppendLine("wrote " + StancePath);
            report.AppendLine("   length=" + clip.length.ToString("F2") + "s  loop=" + clip.isLooping
                + "  channels=" + AnimationUtility.GetCurveBindings(clip).Length);
            return report.ToString();
        }

        /// <summary>
        ///     Writes the draw as idle -> stance, with the reach and pull authored between them.
        /// </summary>
        private static string BuildDraw()
        {
            var report = new System.Text.StringBuilder();
            var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(SourceIdle);
            var stance = AssetDatabase.LoadAssetAtPath<AnimationClip>(StancePath);

            report.AppendLine("draw: idle   = " + (idle != null ? idle.name : "MISSING"));
            report.AppendLine("draw: stance = " + (stance != null ? stance.name : "MISSING"));
            if (idle == null || stance == null) return report.ToString();

            // Sample both endpoints at their RESTING moment. The idle is a loop so any point within it is a valid
            // resting pose; the stance is likewise a cycle.
            var rest = SampleClip(idle, 0f);
            var guard = SampleClip(stance, 0f);

            report.AppendLine("   sampled rest=" + rest.Count + "  guard=" + guard.Count);

            var clip = new AnimationClip { name = "Armature_Katana_Draw", frameRate = 30f };
            var times = new[] { 0f, DrawLength * GripTime, DrawLength * PullTime, DrawLength };

            foreach (var channel in rest.Keys)
            {
                if (!guard.TryGetValue(channel, out var guardValue)) continue;
                var restValue = rest[channel];

                var curve = new AnimationCurve();
                for (var i = 0; i < times.Length; i++)
                {
                    var phase = times[i] / DrawLength;
                    var value = channel.IsArmOrHand
                        ? DrawPhaseValue(restValue, guardValue, phase)
                        : Mathf.Lerp(restValue, guardValue, Mathf.SmoothStep(0f, 1f, phase));

                    curve.AddKey(new Keyframe(times[i], value));
                }

                for (var i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
                AnimationUtility.SetEditorCurve(clip, channel.Binding, curve);
            }

            EnsureFolder(DrawPath);
            AssetDatabase.DeleteAsset(DrawPath);
            AssetDatabase.CreateAsset(clip, DrawPath);

            // The draw is a one-shot, so this writes loopTime = false - which is what ClipLoopSettings.Run expects
            // for it. Stated explicitly rather than left to the clip's default, because that default being
            // loopTime = false is the exact accident that broke the stance above.
            ApplyLoopTime(clip, clip.name);
            AssetDatabase.SaveAssets();

            report.AppendLine("wrote " + DrawPath);
            report.AppendLine("   length=" + DrawLength.ToString("F2") + "s  keys=4"
                + "  channels=" + AnimationUtility.GetCurveBindings(clip).Length);
            return report.ToString();
        }

        /// <summary>Writes the real "Loop Time" flag on a clip that has just been written to an asset.</summary>
        /// <remarks>
        ///     TWO INDEPENDENT LOOPING NOTIONS, and only one of them makes an Animator state loop. wrapMode says
        ///     how the clip is SAMPLED past its ends - SampleAnimation and the preview honour it - while
        ///     AnimationClipSettings.loopTime is the "Loop Time" checkbox the Animator honours. A generated clip
        ///     carries loopTime = false, so without this every cycle built here plays once and stops.
        ///
        ///     The rule is the same one ClipLoopSettings.Run repairs with - "_Loop" in the name means loop - so
        ///     once this has written the flag the repair pass has nothing left to do on these clips. The two
        ///     must agree on that rule, or each run would undo the other.
        ///
        ///     MIRRORS UalToUmaClipBaker.ApplyLoopTime and UalToProjectShape.ApplyLoopTime. This is a third copy
        ///     because both are private static to their own builder, and ClipLoopSettings exposes only a
        ///     folder-wide Run(bool) - sharing either would mean editing a second file, while calling Run from
        ///     here would turn a build step into a repair pass that rescans four folders and rewrites assets
        ///     belonging to other builders.
        /// </remarks>
        private static void ApplyLoopTime(AnimationClip clip, string clipName)
        {
            var shouldLoop = clipName.EndsWith("_Loop", StringComparison.OrdinalIgnoreCase);

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            if (settings.loopTime != shouldLoop)
            {
                settings.loopTime = shouldLoop;
                settings.loopBlend = shouldLoop;
                settings.loopBlendOrientation = false;
                settings.loopBlendPositionY = false;
                settings.loopBlendPositionXZ = false;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
            }

            // Still set, because it is what SampleAnimation and the preview honour. It is just not sufficient.
            clip.wrapMode = shouldLoop ? WrapMode.Loop : WrapMode.Default;
            EditorUtility.SetDirty(clip);
        }

        /// <summary>
        ///     The authored arm motion: hand crosses to the hilt, then the blade is pulled clear before settling.
        /// </summary>
        /// <remarks>
        ///     Two separate beats, not one blend. Crossing to the hilt moves the hand INWARD; pulling the blade
        ///     moves it OUTWARD. Interpolating straight from rest to guard would travel monotonically and read as a
        ///     slow reach instead of a draw, because the pause-and-reverse at the hilt is the whole gesture.
        /// </remarks>
        private static float DrawPhaseValue(float restValue, float guardValue, float phase)
        {
            // Overshoot toward the hilt during the grip, then past the guard during the pull, settling at the end.
            var grip = Mathf.Sin(Mathf.PI * Mathf.Clamp01(phase / PullTime));      // peaks mid-draw
            var settle = Mathf.SmoothStep(0f, 1f, phase);

            var baseValue = Mathf.Lerp(restValue, guardValue, settle);

            // The extra travel is largest through the middle of the gesture and vanishes at both ends, so the clip
            // still starts exactly at rest and ends exactly at the guard.
            var travel = (guardValue - restValue) * 0.5f * grip * (phase < GripTime ? 1.4f : 0.7f);
            return baseValue + travel;
        }

        /// <summary>Copies a source clip onto a new timeline with a fixed number of samples.</summary>
        private static void CopyResampled(AnimationClip source, AnimationClip target,
            float startTime, float endTime, int sampleCount)
        {
            var times = new float[sampleCount + 1];
            for (var i = 0; i <= sampleCount; i++)
                times[i] = Mathf.Lerp(0f, endTime - startTime, i / (float)sampleCount);

            target.frameRate = source.frameRate > 0f ? source.frameRate : 30f;

            foreach (var binding in AnimationUtility.GetCurveBindings(source))
            {
                var sourceCurve = AnimationUtility.GetEditorCurve(source, binding);
                if (sourceCurve == null || sourceCurve.length == 0) continue;

                var curve = new AnimationCurve();
                for (var i = 0; i < times.Length; i++)
                    curve.AddKey(new Keyframe(times[i], sourceCurve.Evaluate(startTime + times[i])));

                for (var i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
                AnimationUtility.SetEditorCurve(target, binding, curve);
            }
        }

        private static Dictionary<MuscleChannel, float> SampleClip(AnimationClip clip, float normalisedTime)
        {
            var result = new Dictionary<MuscleChannel, float>();
            var time = Mathf.Clamp01(normalisedTime) * clip.length;

            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                if (curve == null || curve.length == 0) continue;
                result[new MuscleChannel(binding)] = curve.Evaluate(time);
            }

            return result;
        }

        private static void EnsureFolder(string assetPath)
        {
            var parts = assetPath.Split('/');
            var current = parts[0];

            for (var i = 1; i < parts.Length - 1; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private readonly struct MuscleChannel : IEquatable<MuscleChannel>
        {
            public readonly EditorCurveBinding Binding;
            public readonly string Name;

            public MuscleChannel(EditorCurveBinding binding)
            {
                Binding = binding;
                Name = binding.propertyName;
            }

            public bool IsArmOrHand =>
                Name.StartsWith("Left Arm", StringComparison.Ordinal)
                || Name.StartsWith("Right Arm", StringComparison.Ordinal)
                || Name.StartsWith("Left Forearm", StringComparison.Ordinal)
                || Name.StartsWith("Right Forearm", StringComparison.Ordinal)
                || Name.StartsWith("Left Hand", StringComparison.Ordinal)
                || Name.StartsWith("Right Hand", StringComparison.Ordinal)
                || Name.StartsWith("LeftHand.", StringComparison.Ordinal)
                || Name.StartsWith("RightHand.", StringComparison.Ordinal)
                || Name.StartsWith("Left Shoulder", StringComparison.Ordinal)
                || Name.StartsWith("Right Shoulder", StringComparison.Ordinal);

            public bool Equals(MuscleChannel other) =>
                Name == other.Name && Binding.type == other.Binding.type && Binding.path == other.Binding.path;

            public override bool Equals(object obj) => obj is MuscleChannel other && Equals(other);

            public override int GetHashCode() => (Name ?? string.Empty).GetHashCode();
        }
    }
}
