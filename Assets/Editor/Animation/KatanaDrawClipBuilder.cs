#region

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

#endregion
namespace Zombera.Editor.Animation
{
    /// <summary>
    ///     Authors the katana draw as a Humanoid muscle clip, built from SAMPLED reference poses.
    /// </summary>
    /// <remarks>
    ///     WHY SAMPLED POSES RATHER THAN INVENTED MUSCLE VALUES. Every muscle here runs over a normalised range
    ///     whose sign conventions are not obvious - "Right Arm Down-Up" is not simply "arm down", and a sign error
    ///     produces a limb folded through the torso rather than a small aesthetic error. Deriving 110 values by
    ///     hand would be guesswork that looks broken.
    ///
    ///     Instead the ENDPOINTS are taken from clips already known to look correct on this rig: the standing
    ///     pose from Idle, and the combat pose from the sword slash. Only the reach and the draw between them are
    ///     authored, so the clip starts and ends in poses the rest of the animation set already uses.
    ///
    ///     The result is a normal editable AnimationClip: open it in the Animation window and drag keys to refine
    ///     it. That iteration loop is the point - a generated clip nobody can tune would be worse than none.
    /// </remarks>
    public static class KatanaDrawClipBuilder
    {
        public const string OutputPath = "Assets/02_Shared/Animations/Players/Katana/Armature_Katana_Draw.anim";

        private const string IdleClipPath =
            "Assets/02_Shared/Animations/Animation Packs/ExtractedClips/Idle/Animation_Idle.anim";

        private const string CombatClipPath =
            "Assets/02_Shared/Animations/Animation Packs/ExtractedClips/Combat/Animation_Right_Hand_Sword_Slash.anim";

        /// <summary>Total length of the draw, in seconds.</summary>
        private const float ClipLength = 1.15f;

        /// <summary>
        ///     Builds the clip. Returns a report describing what was written.
        /// </summary>
        public static string Build()
        {
            var report = new System.Text.StringBuilder();

            var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
            var combat = AssetDatabase.LoadAssetAtPath<AnimationClip>(CombatClipPath);
            report.AppendLine("idle   = " + (idle != null ? idle.name : "MISSING"));
            report.AppendLine("combat = " + (combat != null ? combat.name : "MISSING"));
            if (idle == null || combat == null) return report.ToString();

            // Sample every muscle channel from each source clip. Idle gives the resting pose, the slash gives a
            // known-good armed pose - both already valid on this rig.
            var restPose = SampleClip(idle, 0.15f);
            var armedPose = SampleClip(combat, 0.20f);

            report.AppendLine("sampled channels: rest=" + restPose.Count + " armed=" + armedPose.Count);

            var clip = new AnimationClip { name = "Armature_Katana_Draw", frameRate = 30f };

            // The timeline: anticipation, grip, the draw, then settling into the armed pose.
            //   t=0.00  rest, as Idle
            //   t=0.30  right hand has come across to the hilt; left hand is on the saya
            //   t=0.75  blade clear of the scabbard, arms extended
            //   t=1.15  settled in the armed pose, as the slash's opening frame
            var keyTimes = new[] { 0f, 0.30f, 0.75f, ClipLength };

            foreach (var channel in restPose.Keys)
            {
                if (!armedPose.TryGetValue(channel, out var armedValue)) continue;

                var restValue = restPose[channel];
                var values = new float[keyTimes.Length];

                for (var i = 0; i < keyTimes.Length; i++)
                {
                    var t = keyTimes[i];
                    values[i] = channel.IsArmOrHand
                        ? InterpolateDraw(channel, restValue, armedValue, t)
                        : Mathf.Lerp(restValue, armedValue, Mathf.SmoothStep(0f, 1f, t / ClipLength));
                }

                var curve = new AnimationCurve();
                for (var i = 0; i < keyTimes.Length; i++)
                    curve.AddKey(new Keyframe(keyTimes[i], values[i]));

                // Smoother than the default linear tangents, and it stops the draw snapping at the keys.
                for (var i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);

                AnimationUtility.SetEditorCurve(clip, channel.Binding, curve);
            }

            EnsureFolder(OutputPath);
            AssetDatabase.DeleteAsset(OutputPath);
            AssetDatabase.CreateAsset(clip, OutputPath);
            AssetDatabase.SaveAssets();

            report.AppendLine("wrote " + OutputPath);
            report.AppendLine("  length   = " + ClipLength.ToString("F2") + "s at " + clip.frameRate + " fps");
            report.AppendLine("  keys     = " + keyTimes.Length + " per channel (" +
                              string.Join(", ", Array.ConvertAll(keyTimes, t => t.ToString("F2"))) + ")");
            report.AppendLine("  channels = " + AnimationUtility.GetCurveBindings(clip).Length);
            return report.ToString();
        }

        /// <summary>
        ///     The authored motion, expressed as an offset from rest that peaks mid-clip.
        /// </summary>
        /// <remarks>
        ///     The arm travels OUT and then back IN relative to its resting hang: it reaches across to the hilt,
        ///     then sweeps away as the blade clears. That is a curve with a hump in it, not a straight blend from
        ///     rest to armed - blending directly would move the hand in one direction for the whole clip and look
        ///     like a slow reach rather than a draw.
        /// </remarks>
        private static float InterpolateDraw(MuscleChannel channel, float restValue, float armedValue, float t)
        {
            // Overshoot factor: 0 at the ends, 1 at the moment of the draw, so the arm passes BEYOND the armed
            // pose and settles back into it.
            var hump = t <= 0f ? 0f : t >= ClipLength ? 0f : Mathf.Sin(Mathf.PI * (t / ClipLength));

            // How far past the armed pose the hand travels at the peak, weighted by how much this channel moves.
            var travel = (armedValue - restValue) * 0.45f * hump;

            var eased = Mathf.SmoothStep(0f, 1f, t / ClipLength);
            return Mathf.Lerp(restValue, armedValue, eased) + travel;
        }

        /// <summary>
        ///     Reads every animatable channel out of a clip at a normalised time.
        /// </summary>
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

        /// <summary>Creates any missing folders along an asset path.</summary>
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

        /// <summary>An animatable channel, identified by its binding so it can be compared across clips.</summary>
        private readonly struct MuscleChannel : IEquatable<MuscleChannel>
        {
            public readonly EditorCurveBinding Binding;
            public readonly string Name;

            public MuscleChannel(EditorCurveBinding binding)
            {
                Binding = binding;
                Name = binding.propertyName;
            }

            /// <summary>True for the channels that carry the draw itself - the arms and hands.</summary>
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
                || Name.StartsWith("Right Shoulder", StringComparison.Ordinal)
                || Name.StartsWith("LeftHandQ", StringComparison.Ordinal)
                || Name.StartsWith("RightHandQ", StringComparison.Ordinal);

            public bool Equals(MuscleChannel other) =>
                Name == other.Name && Binding.type == other.Binding.type && Binding.path == other.Binding.path;

            public override bool Equals(object obj) => obj is MuscleChannel other && Equals(other);

            public override int GetHashCode() => (Name ?? string.Empty).GetHashCode();
        }
    }
}
