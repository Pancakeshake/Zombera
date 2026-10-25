#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

#endregion

namespace Zombera.Editor.Animation
{
    /// <summary>
    ///     Copies the UAL clips and flattens the yaw swing out of their RootQ channel.
    /// </summary>
    /// <remarks>
    ///     THE PROBLEM. RootQ is the character's root rotation in Humanoid muscle space. The UAL locomotion clips
    ///     swing it by 40-60 degrees over a cycle - measured: Jog_Fwd_Loop 59.6, Sprint_Loop 48.2, and the
    ///     diagonals pinned as far as 74 degrees. With applyRootMotion OFF that swing is not steering, it is
    ///     applied as a POSE, so the character visibly twists left and right while running. Turning is already
    ///     owned by UnitController.Rotate, so the swing has no job to do here.
    ///
    ///     WHAT IS REMOVED, AND WHAT IS NOT. Only YAW is removed. Pitch and roll are left untouched, because
    ///     they carry the body lean and the vertical bob that make a run read as a run - removing them would
    ///     flatten the animation into something stiff. Yaw is zeroed outright, NOT flattened to its mean: the
    ///     diagonal clips are authored permanently cranked off-centre (Jog_Fwd_L_Loop's mean yaw is -47.5
    ///     degrees), so keeping the mean would leave the character running diagonally while facing 45 degrees
    ///     to the side. Zeroing leaves the clip facing straight ahead, which is what a locomotion clip needs.
    ///
    ///     WHY THE CLIPS ARE COPIED RATHER THAN EDITED. These clips are sub-assets of an FBX. A sub-asset cannot
    ///     hold an edit - re-importing the FBX would discard it - so the corrected curves are written to new
    ///     standalone .anim assets, which the controllers can reference durably.
    /// </remarks>
    public static class UalRootYawStrip
    {
        private const string Source1 =
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL1_fixed.fbx";

        private const string Source2 =
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL2_fixed.fbx";

        public const string OutputFolder = "Assets/02_Shared/Animations/UAL_NoYaw";

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "master-studio", "yaw-strip.txt");

        /// <summary>
        ///     The clips the controllers actually reference. Only these are copied, so the output folder stays
        ///     small and every file in it has a purpose.
        /// </summary>
        private static readonly string[] ControllerClips =
        {
            // Player locomotion
            "Armature|Idle_Loop", "Armature|Idle_LookAround_Loop",
            "Armature|Walk_Loop", "Armature|Walk_Fwd_Loop", "Armature|Walk_Bwd_Loop",
            "Armature|Walk_L_Loop", "Armature|Walk_R_Loop",
            "Armature|Walk_Fwd_R_Loop", "Armature|Walk_Bwd_L_Loop", "Armature|Walk_Bwd_R_Loop",
            "Armature|Jog_Fwd_Loop", "Armature|Jog_Bwd_Loop",
            "Armature|Jog_Left_Loop", "Armature|Jog_Right_Loop",
            "Armature|Jog_Fwd_L_Loop", "Armature|Jog_Fwd_R_Loop",
            "Armature|Jog_Bwd_L_Loop", "Armature|Jog_Bwd_R_Loop",
            "Armature|Sprint_Enter", "Armature|Sprint_Loop", "Armature|Sprint_Exit",
            // Crouch and crawl
            "Armature|Crouch_Enter", "Armature|Crouch_Exit", "Armature|Crouch_Idle_Loop",
            "Armature|Crouch_Fwd_Loop", "Armature|Crouch_Bwd_Loop",
            "Armature|Crouch_Left_Loop", "Armature|Crouch_Right_Loop",
            "Armature|Crouch_Fwd_L_Loop", "Armature|Crouch_Fwd_R_Loop",
            "Armature|Crouch_Bwd_L_Loop", "Armature|Crouch_Bwd_R_Loop",
            "Armature|Crawl_Enter", "Armature|Crawl_Exit", "Armature|Crawl_Idle_Loop",
            "Armature|Crawl_Fwd_Loop", "Armature|Crawl_Bwd_Loop",
            "Armature|Crawl_Left_Loop", "Armature|Crawl_Right_Loop",
            // Turns, actions, reactions
            "Armature|Turn90_L", "Armature|Turn90_R",
            "Armature|GroundSit_Enter", "Armature|GroundSit_Idle_Loop", "Armature|GroundSit_Exit",
            "Armature|Dodge_Left", "Armature|Dodge_Right", "Armature|Hit_Chest",
            "Armature|Death01", "Armature|Death02",
            // Zombie locomotion
            "Armature|Zombie_Idle_Loop",
            "Armature|Zombie_Walk_Fwd_Loop", "Armature|Zombie_Walk_Bwd_Loop",
            "Armature|Zombie_Walk_L_Loop", "Armature|Zombie_Walk_R_Loop",
            "Armature|Zombie_Walk_Fwd_L_Loop", "Armature|Zombie_Walk_Fwd_R_Loop",
            "Armature|Zombie_Walk_Bwd_L_Loop", "Armature|Zombie_Walk_Bwd_R_Loop"
        };

        public static string Run(bool apply)
        {
            var report = new StringBuilder();
            report.AppendLine("UAL ROOT YAW STRIP" + (apply ? "  [APPLY]" : "  [DRY RUN]"));
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine();
            report.AppendLine("  Removes the yaw swing in RootQ entirely. Pitch and roll are preserved.");
            report.AppendLine();

            if (apply)
            {
                Directory.CreateDirectory(OutputFolder);
                AssetDatabase.Refresh();
            }

            var written = 0;
            var missing = new List<string>();
            var noRootQ = new List<string>();

            report.AppendLine("  clip                                    before    after   pitch kept  roll kept");
            report.AppendLine("  " + new string('-', 92));

            foreach (var name in ControllerClips)
            {
                var source = FindClip(name);
                if (source == null) { missing.Add(name); continue; }

                var before = YawSwing(source, out _, out _);

                if (!HasRootQ(source))
                {
                    noRootQ.Add(name);

                    if (!apply)
                    {
                        report.AppendLine("  " + ShortName(name).PadRight(40)
                            + " no RootQ - would copy unchanged");
                        continue;
                    }

                    // THIS PATH MUST STILL WRITE. It used to report "copied unchanged" and continue before
                    // CreateAsset, so every clip without a RootQ channel was a missing asset in the output
                    // folder behind a line saying it was there. The copy is unchanged by construction - there
                    // is no RootQ to strip - and BuildStrippedCopy applies the same _Loop wrap rule as the rest.
                    var noYawCopy = BuildStrippedCopy(source, out _, out _, out _);
                    var noYawPath = OutputFolder + "/" + Sanitise(name) + ".anim";
                    AssetDatabase.DeleteAsset(noYawPath);
                    AssetDatabase.CreateAsset(noYawCopy, noYawPath);
                    written++;

                    report.AppendLine("  " + ShortName(name).PadRight(40)
                        + " no RootQ - copied unchanged");
                    continue;
                }

                var (beforeYaw, meanYaw) = YawDetail(source);
                var beforePitch = PitchSwing(source);
                var beforeRoll = RollSwing(source);

                if (!apply)
                {
                    report.AppendLine("  " + ShortName(name).PadRight(40)
                        + beforeYaw.ToString("F1").PadRight(10)
                        + "(would zero yaw; mean was " + meanYaw.ToString("F1") + ")"
                        + "   pitch=" + beforePitch.ToString("F0")
                        + "  roll=" + beforeRoll.ToString("F0"));
                    continue;
                }

                var copy = BuildStrippedCopy(source, out var afterYaw, out var afterPitch, out var afterRoll);

                var assetPath = OutputFolder + "/" + Sanitise(name) + ".anim";
                AssetDatabase.DeleteAsset(assetPath);
                AssetDatabase.CreateAsset(copy, assetPath);
                written++;

                report.AppendLine("  " + ShortName(name).PadRight(40)
                    + beforeYaw.ToString("F1").PadRight(10)
                    + afterYaw.ToString("F1").PadRight(8)
                    + "  pitch " + beforePitch.ToString("F0") + "->" + afterPitch.ToString("F0")
                    + "   roll " + beforeRoll.ToString("F0") + "->" + afterRoll.ToString("F0"));
            }

            if (apply) AssetDatabase.SaveAssets();

            report.AppendLine();
            report.AppendLine("  written       = " + written);
            report.AppendLine("  missing       = " + missing.Count
                + (missing.Count > 0 ? ": " + string.Join(", ", missing) : ""));
            report.AppendLine("  no RootQ      = " + noRootQ.Count
                + (noRootQ.Count > 0 && apply ? " (copied unchanged, counted in written)" : string.Empty));
            report.AppendLine("  mode          = " + (apply ? "APPLIED" : "dry run"));
            report.AppendLine("  output        = " + OutputFolder);

            Write(report);
            return report.ToString();
        }

        private static AnimationClip BuildStrippedCopy(
            AnimationClip source, out float afterYaw, out float afterPitch, out float afterRoll)
        {
            // LOOPING MUST BE SET THROUGH wrapMode, NOT COPIED.
            //
            // isLooping is derived from wrapMode == Loop. The source clips report isLooping = true while their
            // wrapMode reads Default, so copying wrapMode across produced non-looping copies of every cycle and
            // walks, runs and idles stopped after one pass. The cycle rule is read from the library's own naming
            // instead - a cycle ends in _Loop.
            var bare = ShortName(source.name);
            var isCycle = bare.EndsWith("_Loop", StringComparison.OrdinalIgnoreCase);

            var copy = new AnimationClip
            {
                name = bare,
                frameRate = source.frameRate,
                wrapMode = isCycle ? WrapMode.Loop : source.wrapMode
            };

            foreach (var binding in AnimationUtility.GetCurveBindings(source))
            {
                var curve = AnimationUtility.GetEditorCurve(source, binding);
                if (curve == null) continue;

                // Non-RootQ channels are copied verbatim.
                if (binding.propertyName.IndexOf("RootQ", StringComparison.Ordinal) < 0)
                {
                    AnimationUtility.SetEditorCurve(copy, binding, curve);
                    continue;
                }
            }

            // RootQ is rebuilt as a unit: the four components describe one rotation, so they cannot be edited
            // independently - changing y alone would produce a non-normalised quaternion and a skewed pose.
            var stripped = StripYaw(source, out afterYaw, out afterPitch, out afterRoll);

            var names = new[] { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
            for (var i = 0; i < 4; i++)
            {
                if (stripped[i] == null) continue;
                var binding = new EditorCurveBinding
                {
                    type = typeof(Animator),
                    path = string.Empty,
                    propertyName = names[i]
                };
                AnimationUtility.SetEditorCurve(copy, binding, stripped[i]);
            }

            return copy;
        }

        /// <summary>Rebuilds RootQ with the yaw zeroed out, keeping pitch and roll.</summary>
        private static AnimationCurve[] StripYaw(
            AnimationClip clip, out float afterYaw, out float afterPitch, out float afterRoll)
        {
            var names = new[] { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
            var source = new AnimationCurve[4];
            var bindings = new EditorCurveBinding[4];

            foreach (var b in AnimationUtility.GetCurveBindings(clip))
                for (var i = 0; i < 4; i++)
                    if (b.propertyName == names[i])
                    {
                        source[i] = AnimationUtility.GetEditorCurve(clip, b);
                        bindings[i] = b;
                    }

            var result = new AnimationCurve[4];
            if (source[0] == null) { afterYaw = afterPitch = afterRoll = 0f; return result; }

            // Sample times are taken from the x curve, which every RootQ channel shares.
            var times = new float[source[0].length];
            for (var i = 0; i < source[0].length; i++) times[i] = source[0].keys[i].time;

            var count = times.Length;
            var quats = new Quaternion[count];

            for (var i = 0; i < count; i++)
            {
                var q = new Quaternion(
                    source[0].Evaluate(times[i]), source[1].Evaluate(times[i]),
                    source[2].Evaluate(times[i]), source[3].Evaluate(times[i]));
                quats[i] = q;
            }

            var rebuilt = new Quaternion[count];
            for (var i = 0; i < count; i++)
            {
                var e = quats[i].eulerAngles;
                // Yaw REMOVED ENTIRELY, not replaced by the mean.
                //
                // Flattening to the mean looked reasonable until the means were measured: the diagonal clips are
                // authored permanently cranked off-centre - Jog_Fwd_L_Loop has a mean yaw of -47.5 degrees and
                // Crouch_Bwd_L_Loop +46.6 - so keeping the mean would leave the character running diagonally
                // while facing 45 degrees to the side. That is a worse artefact than the wobble being fixed.
                //
                // Zeroing removes the wobble AND the crookedness, leaving the clip facing straight ahead, which
                // is what a locomotion clip needs when turning is owned by code.
                rebuilt[i] = Quaternion.Euler(e.x, 0f, e.z).normalized;
            }

            // Quaternion continuity: q and -q are the same rotation, but a curve that flips sign between keys
            // interpolates through the origin and produces a visible snap. Keep each key on the same hemisphere
            // as the one before it.
            for (var i = 1; i < count; i++)
                if (Quaternion.Dot(rebuilt[i - 1], rebuilt[i]) < 0f)
                    rebuilt[i] = new Quaternion(-rebuilt[i].x, -rebuilt[i].y, -rebuilt[i].z, -rebuilt[i].w);

            for (var c = 0; c < 4; c++)
            {
                var curve = new AnimationCurve();
                for (var i = 0; i < count; i++)
                {
                    var v = c == 0 ? rebuilt[i].x : c == 1 ? rebuilt[i].y : c == 2 ? rebuilt[i].z : rebuilt[i].w;
                    curve.AddKey(times[i], v);
                }
                result[c] = curve;
            }

            afterYaw = Swing(rebuilt, q => q.eulerAngles.y);
            afterPitch = Swing(rebuilt, q => q.eulerAngles.x);
            afterRoll = Swing(rebuilt, q => q.eulerAngles.z);
            return result;
        }

        private static float Swing(Quaternion[] values, Func<Quaternion, float> selector)
        {
            var min = float.MaxValue;
            var max = float.MinValue;
            foreach (var q in values)
            {
                var v = selector(q);
                if (v < min) min = v;
                if (v > max) max = v;
            }
            return max - min;
        }

        private static bool HasRootQ(AnimationClip clip)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
                if (b.propertyName == "RootQ.x") return true;
            return false;
        }

        private static float YawSwing(AnimationClip clip, out float min, out float max)
        {
            var range = YawRange(clip);
            min = range.Min;
            max = range.Max;
            return range.Swing;
        }

        private static (float YawSwing, float MeanYaw) YawDetail(AnimationClip clip)
        {
            var range = YawRange(clip);
            return (range.Swing, range.Mean);
        }

        private static float PitchSwing(AnimationClip clip) => AxisSwing(clip, q => q.eulerAngles.x);
        private static float RollSwing(AnimationClip clip) => AxisSwing(clip, q => q.eulerAngles.z);

        private static float AxisSwing(AnimationClip clip, Func<Quaternion, float> selector)
        {
            var (curves, times) = ReadRootQ(clip);
            if (curves == null) return 0f;

            var min = float.MaxValue;
            var max = float.MinValue;
            for (var i = 0; i < times.Length; i++)
            {
                var q = Sample(curves, times[i]);
                var v = selector(q);
                if (v < min) min = v;
                if (v > max) max = v;
            }
            return max - min;
        }

        /// <summary>
        ///     Yaw statistics measured with CIRCULAR maths, not min/max on euler angles.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS NOT A DETAIL. eulerAngles.y wraps at 360, so a clip oscillating about zero reports a
        ///     range spanning nearly the whole circle: the first version of this measured Walk_Loop at 352
        ///     degrees and Jog_Fwd_Loop at 344, when the real swings are about 15 and 60. A measurement that
        ///     cannot tell a walk from a spin is worse than no measurement, so the spread is taken as the mean
        ///     angular DEVIATION from the mean direction - a quantity that does not care where the wrap sits.
        /// </remarks>
        private static (float Swing, float Mean, float Min, float Max) YawRange(AnimationClip clip)
        {
            var (curves, times) = ReadRootQ(clip);
            if (curves == null) return (0, 0, 0, 0);

            var count = times.Length;
            var sumSin = 0f;
            var sumCos = 0f;
            var yaws = new float[count];

            for (var i = 0; i < count; i++)
            {
                var y = Sample(curves, times[i]).eulerAngles.y;
                yaws[i] = y;
                var rad = y * Mathf.Deg2Rad;
                sumSin += Mathf.Sin(rad);
                sumCos += Mathf.Cos(rad);
            }

            var mean = Mathf.Atan2(sumSin / count, sumCos / count) * Mathf.Rad2Deg;

            // Mean angular deviation, wrap-safe: every sample is compared to the mean through the shortest way
            // round the circle rather than by subtracting raw angles.
            var totalDeviation = 0f;
            var minDev = float.MaxValue;
            var maxDev = float.MinValue;
            for (var i = 0; i < count; i++)
            {
                var delta = Mathf.DeltaAngle(mean, yaws[i]);
                totalDeviation += Mathf.Abs(delta);
                if (delta < minDev) minDev = delta;
                if (delta > maxDev) maxDev = delta;
            }

            var swing = count > 0 ? totalDeviation / count : 0f;
            return (swing, mean, minDev, maxDev);
        }

        private static (AnimationCurve[] Curves, float[] Times) ReadRootQ(AnimationClip clip)
        {
            var names = new[] { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
            var curves = new AnimationCurve[4];
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
                for (var i = 0; i < 4; i++)
                    if (b.propertyName == names[i]) curves[i] = AnimationUtility.GetEditorCurve(clip, b);

            if (curves[0] == null) return (null, null);

            var times = new float[curves[0].length];
            for (var i = 0; i < curves[0].length; i++) times[i] = curves[0].keys[i].time;
            return (curves, times);
        }

        private static Quaternion Sample(AnimationCurve[] curves, float t)
        {
            return new Quaternion(
                curves[0].Evaluate(t), curves[1].Evaluate(t),
                curves[2].Evaluate(t), curves[3].Evaluate(t));
        }

        private static AnimationClip FindClip(string bare)
        {
            foreach (var path in new[] { Source1, Source2 })
            {
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (o is not AnimationClip c) continue;
                    if (c.name.StartsWith("__preview__", StringComparison.Ordinal)) continue;
                    if (string.Equals(c.name, bare, StringComparison.OrdinalIgnoreCase)) return c;
                }
            }
            return null;
        }

        private static string ShortName(string name)
        {
            var bar = name.IndexOf('|');
            return bar >= 0 ? name.Substring(bar + 1) : name;
        }

        private static string Sanitise(string name) => ShortName(name).Replace('/', '_');

        private static void Write(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
            File.WriteAllText(ReportPath, report.ToString());
        }
    }
}
