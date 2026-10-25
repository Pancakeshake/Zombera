#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

#endregion

namespace Zombera.Editor.Animation
{
    /// <summary>
    ///     Converts UAL clips into the shape the project's original animation pipeline produced.
    /// </summary>
    /// <remarks>
    ///     WHAT THE OLD SHAPE WAS, MEASURED. The ExtractedClips that drove movement successfully carried:
    ///       - 130 Humanoid muscle curves, identical to the UAL source (arm channels matched to 0.0000)
    ///       - RootT with the LINEAR TRAVEL REMOVED, leaving only the vertical bob. Verified: subtracting a ramp
    ///         of 4.867 m from the UAL Jog_Fwd_Loop's RootT.z reproduces the old curve within 0.0074, which is
    ///         the bob's own sampling phase, and within 0.00005 on X.
    ///       - SEVEN EXTRA CHANNELS, MotionT.xyz and MotionQ.xyzw, all zeroed. That is the signature of Unity's
    ///         root motion extraction: the travel is moved aside and the motion channels are left empty because
    ///         root motion is disabled.
    ///
    ///     The net effect is a clip that contributes POSE AND BOB ONLY - nothing that can translate or steer the
    ///     character, because UnitController owns movement. That is what this reproduces.
    ///
    ///     WHAT IS DELIBERATELY NOT CHANGED. RootQ is copied verbatim. An earlier attempt stripped the yaw out of
    ///     it, on the theory that a 21.58 degree swing was causing a visible twist. Measurement then showed the
    ///     old working clips carried the SAME RootQ values byte for byte, so the yaw was never the fault and
    ///     removing it was fixing something that was not broken.
    /// </remarks>
    public static class UalToProjectShape
    {
        private const string Source1 =
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL1_fixed.fbx";

        private const string Source2 =
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL2_fixed.fbx";

        /// <summary>Where the converted clips land.</summary>
        public const string OutputFolder = "Assets/02_Shared/Animations/UAL_Converted";

        /// <summary>The superseded yaw-stripped set, removed so nothing can reference it by accident.</summary>
        private const string ObsoleteFolder = "Assets/02_Shared/Animations/UAL_NoYaw";

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "master-studio", "shape-convert.txt");

        /// <summary>Clips the controllers reference, plus the sword set UAL2 adds.</summary>
        private static readonly string[] Clips =
        {
            // Locomotion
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
            // Turns, reactions, actions
            "Armature|Turn90_L", "Armature|Turn90_R",
            "Armature|GroundSit_Enter", "Armature|GroundSit_Idle_Loop", "Armature|GroundSit_Exit",
            "Armature|Dodge_Left", "Armature|Dodge_Right", "Armature|Hit_Chest",
            "Armature|Death01", "Armature|Death02",
            // Zombie locomotion
            "Armature|Zombie_Idle_Loop",
            "Armature|Zombie_Walk_Fwd_Loop", "Armature|Zombie_Walk_Bwd_Loop",
            "Armature|Zombie_Walk_L_Loop", "Armature|Zombie_Walk_R_Loop",
            "Armature|Zombie_Walk_Fwd_L_Loop", "Armature|Zombie_Walk_Fwd_R_Loop",
            "Armature|Zombie_Walk_Bwd_L_Loop", "Armature|Zombie_Walk_Bwd_R_Loop",
            "Armature|Zombie_Bite", "Armature|Zombie_Scratch", "Armature|Zombie_Spawn",
            // The sword set - the reason UAL2 is wanted at all
            "Armature|Sword_Light_A", "Armature|Sword_Light_B", "Armature|Sword_Light_C",
            "Armature|Sword_Light_D", "Armature|Sword_Light_A_Rec", "Armature|Sword_Light_B_Rec",
            "Armature|Sword_Light_Combo",
            "Armature|Sword_Regular_A", "Armature|Sword_Regular_B", "Armature|Sword_Regular_C",
            "Armature|Sword_Regular_A_Rec", "Armature|Sword_Regular_B_Rec", "Armature|Sword_Regular_Combo",
            "Armature|Sword_Heavy_A", "Armature|Sword_Heavy_B", "Armature|Sword_Heavy_C",
            "Armature|Sword_Heavy_D", "Armature|Sword_Heavy_A_Rec", "Armature|Sword_Heavy_B_Rec",
            "Armature|Sword_Heavy_C_Rec", "Armature|Sword_Heavy_Combo",
            "Armature|Sword_Block", "Armature|Sword_UpperCut_Up", "Armature|Sword_Dash",
            "Armature|Sword_GroundPound",
            "Armature|Sword_Aerial_A", "Armature|Sword_Aerial_B", "Armature|Sword_Aerial_A_Rec",
            "Armature|Sword_Aerial_Combo_Loop", "Armature|Sword_Aerial_Idle_Loop"
        };

        public static string Run(bool apply, bool removeObsolete)
        {
            var report = new StringBuilder();
            report.AppendLine("UAL -> PROJECT SHAPE CONVERSION" + (apply ? "  [APPLY]" : "  [DRY RUN]"));
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine();
            report.AppendLine("  RootT: linear travel removed, bob preserved.");
            report.AppendLine("  RootQ: copied VERBATIM (the yaw strip is reverted).");
            report.AppendLine("  MotionT/MotionQ: seven zeroed channels added, matching the old convention.");
            report.AppendLine("  wrapMode: Loop for _Loop clips, otherwise the source's own.");
            report.AppendLine();

            if (removeObsolete && apply && AssetDatabase.IsValidFolder(ObsoleteFolder))
            {
                AssetDatabase.DeleteAsset(ObsoleteFolder);
                report.AppendLine("  removed the superseded folder " + ObsoleteFolder);
                report.AppendLine();
            }

            if (apply)
            {
                Directory.CreateDirectory(OutputFolder);
                AssetDatabase.Refresh();
            }

            var written = 0;
            var missing = new List<string>();
            var noRootT = new List<string>();

            report.AppendLine("  clip                              len    RootT ramp    bob kept   RootQ kept   loop");
            report.AppendLine("  " + new string('-', 98));

            foreach (var name in Clips)
            {
                var source = FindClip(name);
                if (source == null) { missing.Add(Short(name)); continue; }

                var ramp = TravelRamp(source);
                var rootQ = RootQSwing(source);
                var isCycle = Short(name).EndsWith("_Loop", StringComparison.OrdinalIgnoreCase);

                if (HasNoRootT(source)) noRootT.Add(Short(name));

                if (!apply)
                {
                    report.AppendLine("  " + Short(name).PadRight(34)
                        + source.length.ToString("F2").PadRight(7)
                        + (float.IsNaN(ramp) ? "n/a" : ramp.ToString("F3")).PadRight(14)
                        + "-".PadRight(11)
                        + (float.IsNaN(rootQ) ? "n/a" : rootQ.ToString("F2") + " deg").PadRight(13)
                        + (isCycle ? "Loop" : "Default"));
                    continue;
                }

                var clip = Convert(source, out var bobRange);

                var assetPath = OutputFolder + "/" + Short(name) + ".anim";

                // OVERWRITE IN PLACE - NEVER DeleteAsset THEN CreateAsset.
                //
                // Deleting an asset the AnimatorController references NULLS those references, and the damage is
                // silent: the controller still holds 44 states, but their motions are gone. This happened twice -
                // once when a folder was deleted, and again when this tool was written with the same pattern. A
                // regenerating tool must not destroy what points at it.
                //
                // AssetDatabase.CreateAsset overwrites an existing asset at the same path and keeps its GUID, so
                // the controllers' references survive. CopySerialized is used when the asset already exists
                // because CreateAsset on an existing path can leave the old object in place.
                var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
                if (existing == null)
                {
                    AssetDatabase.CreateAsset(clip, assetPath);
                }
                else
                {
                    EditorUtility.CopySerialized(clip, existing);
                    EditorUtility.SetDirty(existing);
                }

                // Everything above leaves the destination with a DEFAULT m_AnimationClipSettings, loopTime
                // included, so the real loop flag is written here - on the object that is actually saved.
                var destination = existing != null ? existing : clip;
                ApplyLoopTime(destination, isCycle);
                written++;

                report.AppendLine("  " + Short(name).PadRight(34)
                    + source.length.ToString("F2").PadRight(7)
                    + (float.IsNaN(ramp) ? "n/a" : ramp.ToString("F3")).PadRight(14)
                    + (float.IsNaN(bobRange) ? "n/a" : bobRange.ToString("F3")).PadRight(11)
                    + (float.IsNaN(rootQ) ? "n/a" : rootQ.ToString("F2") + " deg").PadRight(13)
                    + (isCycle ? "Loop" : "Default"));
            }

            if (apply) AssetDatabase.SaveAssets();

            report.AppendLine();
            report.AppendLine("  written      = " + written);
            report.AppendLine("  missing      = " + missing.Count
                + (missing.Count > 0 ? ": " + string.Join(", ", missing) : ""));
            report.AppendLine("  no RootT     = " + noRootT.Count);
            report.AppendLine("  mode         = " + (apply ? "APPLIED" : "dry run"));
            report.AppendLine("  output       = " + OutputFolder);

            Write(report);
            return report.ToString();
        }

        /// <summary>
        ///     Builds the converted clip: every muscle curve verbatim, RootT de-ramped, Motion channels added.
        /// </summary>
        private static AnimationClip Convert(AnimationClip source, out float bobRange)
        {
            var bare = Short(source.name);
            var isCycle = bare.EndsWith("_Loop", StringComparison.OrdinalIgnoreCase);

            var clip = new AnimationClip
            {
                name = bare,
                frameRate = source.frameRate,
                wrapMode = isCycle ? WrapMode.Loop : source.wrapMode
            };

            var rootTBindings = new Dictionary<string, EditorCurveBinding>(3);
            var times = new float[0];

            foreach (var binding in AnimationUtility.GetCurveBindings(source))
            {
                var curve = AnimationUtility.GetEditorCurve(source, binding);
                if (curve == null) continue;

                // RootT is handled after the loop, because the ramp must be removed across all three axes
                // consistently and the sample times come from one of them.
                if (binding.propertyName.StartsWith("RootT", StringComparison.Ordinal))
                {
                    if (binding.propertyName == "RootT.x") times = Times(curve);
                    rootTBindings[binding.propertyName] = binding;
                    continue;
                }

                // Everything else - all 127 muscle channels including RootQ - copied unchanged.
                AnimationUtility.SetEditorCurve(clip, binding, curve);
            }

            // ---- RootT: remove travel from CYCLES ONLY ------------------------------------------------------
            //
            // THE RULE IS NOT "REMOVE ROOT TRAVEL". It is "remove the travel a CYCLE would otherwise accumulate".
            //
            // A looping walk carries one stride of forward motion that must be stripped, or the character slides
            // away from wherever the code puts it. A ONE-SHOT that moves the body is the opposite case: the
            // travel IS the animation and removing it deletes the motion entirely.
            //
            // Measured, after applying the blanket rule to everything: 11 one-shots lost their movement -
            // Death01 dropped 0.83 m and no longer falls (so corpses stood upright), Zombie_Spawn rose 1.48 m and
            // no longer rises, dodge lost a 0.42 m backstep, and crouch/crawl/sit lost their descent and rise.
            // Every looping clip was correct, which is what hid the mistake: the rule looked right on the clips
            // it was first checked against.
            bobRange = float.NaN;

            // Dodge clips are ONE-SHOTS that nonetheless must not translate the character, because the code drives
            // the dodge displacement (UnitController.BeginDodgeStep). The clips carry 1.93 / 1.98 m of lateral
            // travel; with root motion off that is applied as a pose offset, which slides the body ~2 m sideways
            // and snaps back when the clip ends - measured as "it goes too far then returns to the same position".
            // Stripping it leaves the lean and the weight shift, and the code supplies the movement.
            var isDodge = !isCycle && bare.StartsWith("Dodge_", StringComparison.OrdinalIgnoreCase);

            if (!isCycle && !isDodge)
            {
                // One-shot: keep RootT exactly as authored.
                foreach (var kv in rootTBindings)
                {
                    var original = AnimationUtility.GetEditorCurve(source, kv.Value);
                    if (original == null) continue;
                    if (kv.Key == "RootT.y") bobRange = AxisRange(original);
                    AnimationUtility.SetEditorCurve(clip, kv.Value, original);
                }
            }
            else
            {
                foreach (var kv in rootTBindings)
                {
                    var curve = AnimationUtility.GetEditorCurve(source, kv.Value);
                    if (curve == null) continue;

                    var first = curve.Evaluate(0f);
                    var last = curve.Evaluate(source.length);
                    var ramp = last - first;
                    var duration = Mathf.Max(0.0001f, source.length);

                    var rebuilt = new AnimationCurve();
                    var min = float.MaxValue;
                    var max = float.MinValue;

                    for (var i = 0; i < curve.length; i++)
                    {
                        var t = curve.keys[i].time;
                        var deRamped = curve.keys[i].value - ramp * (t / duration);
                        rebuilt.AddKey(t, deRamped);
                        if (deRamped < min) min = deRamped;
                        if (deRamped > max) max = deRamped;
                    }

                    if (kv.Key == "RootT.y" && curve.length > 0) bobRange = max - min;
                    AnimationUtility.SetEditorCurve(clip, kv.Value, rebuilt);
                }
            }

            // The loop applies to cycles; a dodge is de-ramped like a cycle but is not one, so its wrap mode is
            // left as the source had it.
            //
            // NOTE: both branches above de-ramp. The distinction that matters is WHICH clips are de-ramped - cycles
            // because they accumulate travel, dodges because code owns their displacement - and every other
            // one-shot keeps its authored motion. See the block comment above.

            // ---- Motion channels: seven constants, matching the old convention ------------------------------
            // The old clips carried these at identity throughout. They are the signature of root motion having
            // been extracted, and are written so the converted clips have the same channel set as the clips they
            // replace - anything that inspects the shape sees a match.
            if (times.Length > 0)
            {
                AddConstant(clip, "MotionT.x", times, 0f);
                AddConstant(clip, "MotionT.y", times, 0f);
                AddConstant(clip, "MotionT.z", times, 0f);
                AddConstant(clip, "MotionQ.x", times, 0f);
                AddConstant(clip, "MotionQ.y", times, 0f);
                AddConstant(clip, "MotionQ.z", times, 0f);
                AddConstant(clip, "MotionQ.w", times, 1f);
            }

            return clip;
        }

        /// <summary>Writes the real "Loop Time" flag on a clip that has just been written to an asset.</summary>
        /// <remarks>
        ///     An AnimationClip has TWO independent looping notions. wrapMode says how the clip is SAMPLED past
        ///     its ends and affects SampleAnimation; AnimationClipSettings.loopTime is the "Loop Time" checkbox
        ///     an Animator state actually honours. Convert sets only wrapMode, the fresh clip's default settings
        ///     carry loopTime = false, and CopySerialized copies them over the existing asset - so without this,
        ///     the 45 _Loop clips play once and freeze after every converter run. ClipLoopSettings writes the
        ///     same flag on the same folder; it exists because this was missed twice.
        /// </remarks>
        private static void ApplyLoopTime(AnimationClip clip, bool isCycle)
        {
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            if (settings.loopTime == isCycle) return;

            settings.loopTime = isCycle;
            settings.loopBlend = isCycle;
            settings.loopBlendOrientation = false;
            settings.loopBlendPositionY = false;
            settings.loopBlendPositionXZ = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            EditorUtility.SetDirty(clip);
        }

        private static void AddConstant(AnimationClip clip, string property, float[] times, float value)
        {
            if (times.Length == 0) return;

            var curve = new AnimationCurve();
            // Two keys are enough for a constant; more would only add file size.
            curve.AddKey(times[0], value);
            if (times.Length > 1) curve.AddKey(times[times.Length - 1], value);

            AnimationUtility.SetEditorCurve(clip, new EditorCurveBinding
            {
                type = typeof(Animator),
                path = string.Empty,
                propertyName = property
            }, curve);
        }

        private static float[] Times(AnimationCurve curve)
        {
            var times = new float[curve.length];
            for (var i = 0; i < curve.length; i++) times[i] = curve.keys[i].time;
            return times;
        }

        private static float AxisRange(AnimationCurve curve)
        {
            if (curve == null || curve.length == 0) return float.NaN;
            var min = float.MaxValue;
            var max = float.MinValue;
            for (var i = 0; i < curve.length; i++)
            {
                var v = curve.keys[i].value;
                if (v < min) min = v;
                if (v > max) max = v;
            }
            return max - min;
        }

        private static bool HasNoRootT(AnimationClip clip)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
                if (b.propertyName == "RootT.x") return false;
            return true;
        }

        /// <summary>Total linear travel in RootT - the distance the clip would carry the character.</summary>
        private static float TravelRamp(AnimationClip clip)
        {
            var x = Curve(clip, "RootT.x");
            var z = Curve(clip, "RootT.z");
            if (x == null || z == null) return float.NaN;

            var dx = x.Evaluate(clip.length) - x.Evaluate(0f);
            var dz = z.Evaluate(clip.length) - z.Evaluate(0f);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>RootQ yaw swing, for reporting only - it is not modified.</summary>
        private static float RootQSwing(AnimationClip clip)
        {
            var names = new[] { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
            var curves = new AnimationCurve[4];
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
                for (var i = 0; i < 4; i++)
                    if (b.propertyName == names[i]) curves[i] = AnimationUtility.GetEditorCurve(clip, b);
            if (curves[0] == null) return float.NaN;

            var n = curves[0].length;
            if (n == 0) return float.NaN;

            var ys = new float[n];
            var ss = 0f; var cs = 0f;
            for (var i = 0; i < n; i++)
            {
                var t = curves[0].keys[i].time;
                var q = new Quaternion(curves[0].Evaluate(t), curves[1].Evaluate(t),
                    curves[2].Evaluate(t), curves[3].Evaluate(t));
                var y = q.eulerAngles.y;
                ys[i] = y;
                ss += Mathf.Sin(y * Mathf.Deg2Rad);
                cs += Mathf.Cos(y * Mathf.Deg2Rad);
            }
            var mean = Mathf.Atan2(ss / n, cs / n) * Mathf.Rad2Deg;
            var total = 0f;
            for (var i = 0; i < n; i++) total += Mathf.Abs(Mathf.DeltaAngle(mean, ys[i]));
            return total / n;
        }

        private static AnimationCurve Curve(AnimationClip clip, string property)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
                if (b.propertyName == property) return AnimationUtility.GetEditorCurve(clip, b);
            return null;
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

        private static string Short(string name)
        {
            var bar = name.IndexOf('|');
            return bar >= 0 ? name.Substring(bar + 1) : name;
        }

        private static void Write(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
            File.WriteAllText(ReportPath, report.ToString());
        }
    }
}
