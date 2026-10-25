#region

using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

#endregion

namespace Zombera.Editor.Animation
{
    /// <summary>
    ///     Brings the `_RM` (root motion) UAL files up to the same configuration as the corrected non-RM ones.
    /// </summary>
    /// <remarks>
    ///     WHY THEY NEED PREPARING. The shipped `_RM` files import as **Generic with no avatar**, so they have no
    ///     muscle curves at all and nothing can be measured or retargeted from them. They also have the same
    ///     loopTime defect as the non-RM files - every cycle marked as a one-shot - and the shipped UAL files
    ///     carry the 180 degree flip in the Armature node's rest pose that the re-export removed.
    ///
    ///     WHY THIS MATTERS BEFORE ANY WIRING. Root motion only works if the clips actually contain it: the
    ///     Animator drives the character from the clip's RootT and RootQ. If the _RM clips carry no real
    ///     translation, switching applyRootMotion on would rotate and translate the character by nothing, and
    ///     the symptom would look like broken movement rather than a missing asset property. So this measures the
    ///     content as part of preparing the file, rather than after wiring it up.
    /// </remarks>
    public static class UalRootMotionPrep
    {
        private static readonly string[] Targets =
        {
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL1_RM.fbx",
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL2_RM.fbx"
        };

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "master-studio", "rootmotion-prep.txt");

        public static string Run(bool apply)
        {
            var report = new StringBuilder();
            report.AppendLine("UAL _RM PREPARATION" + (apply ? "  [APPLY]" : "  [DRY RUN]"));
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine();

            foreach (var path in Targets)
            {
                report.AppendLine("==================================================================");
                report.AppendLine("  " + Path.GetFileName(path));
                report.AppendLine("==================================================================");

                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) { report.AppendLine("  not imported"); report.AppendLine(); continue; }

                report.AppendLine("  BEFORE: animationType=" + importer.animationType
                    + "  avatarSetup=" + importer.avatarSetup);

                var needsHumanoid = importer.animationType != ModelImporterAnimationType.Human;

                if (!apply)
                {
                    report.AppendLine("  dry run - nothing written");
                    report.AppendLine();
                    continue;
                }

                if (needsHumanoid)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                }

                // Loop flags, same rule as the non-RM files: cycles are the clips named _Loop. These are
                // importer settings, not writes to the imported AnimationClip objects, so they are the input
                // SaveAndReimport applies and must be set before it - a rig change reimports and replaces
                // those objects. Read after the rig switch, because the defaults carry the rig's clip
                // metadata, and keep an importer's explicit clip settings so manual edits survive.
                var clips = importer.defaultClipAnimations;
                if (!needsHumanoid && importer.clipAnimations != null && importer.clipAnimations.Length > 0)
                    clips = importer.clipAnimations;

                var (looped, loopFlagsChanged) = ApplyLoopFlags(clips);

                if (needsHumanoid || loopFlagsChanged)
                {
                    importer.clipAnimations = clips;
                    importer.SaveAndReimport();
                    report.AppendLine("  APPLIED: "
                        + (needsHumanoid ? "switched to Humanoid; " : "already Humanoid; ")
                        + looped + " clips set to loop");
                }
                else
                {
                    report.AppendLine("  already Humanoid; loop flags already correct ("
                        + looped + " loop clips)");
                }

                report.AppendLine();
            }

            Measure(report, Targets[0], 0);
            Measure(report, Targets[1], 0);

            if (!apply) report.AppendLine("(dry run - nothing written)");
            Write(report);
            return report.ToString();
        }

        /// <summary>Applies the loop rule to the importer's clip settings.</summary>
        /// <remarks>
        ///     These are <see cref="ModelImporterClipAnimation" /> importer settings, not writes to the imported
        ///     <see cref="AnimationClip" /> objects, so they are applied BY the reimport rather than lost to it.
        ///     Writing the imported clips instead would need <c>AnimationUtility.SetAnimationClipSettings</c>,
        ///     which is what <see cref="ClipLoopSettings" /> has to do for assets that have no importer.
        ///     Returns how many clips loop and whether any flag actually changed.
        /// </remarks>
        private static (int Looped, bool Changed) ApplyLoopFlags(ModelImporterClipAnimation[] clips)
        {
            var looped = 0;
            var changed = false;
            for (var i = 0; i < clips.Length; i++)
            {
                var bare = clips[i].name;
                var bar = bare.IndexOf('|');
                if (bar >= 0) bare = bare.Substring(bar + 1);

                var shouldLoop = bare.EndsWith("_Loop", StringComparison.OrdinalIgnoreCase);
                if (clips[i].loopTime != shouldLoop || clips[i].loopPose != shouldLoop) changed = true;
                clips[i].loopTime = shouldLoop;
                clips[i].loopPose = shouldLoop;
                if (shouldLoop) looped++;
            }

            return (looped, changed);
        }

        /// <summary>Reports the avatar rest pose and the root motion content of the key clips.</summary>
        private static void Measure(StringBuilder report, string path, int _)
        {
            report.AppendLine("==================================================================");
            report.AppendLine("  CONTENT: " + Path.GetFileName(path));
            report.AppendLine("==================================================================");

            Avatar avatar = null;
            AnimationClip[] clips = null;

            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (o is Avatar a && avatar == null) avatar = a;
            }

            var all = AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
                .ToArray();
            clips = all;

            report.AppendLine("  clips = " + clips.Length + "   avatar = "
                + (avatar != null ? avatar.name + " valid=" + avatar.isValid : "NONE"));

            if (avatar != null)
            {
                var skel = avatar.humanDescription.skeleton;
                report.AppendLine("  rest pose (first bones):");
                for (var i = 0; i < skel.Length && i < 4; i++)
                    report.AppendLine("     '" + skel[i].name + "' rot="
                        + skel[i].rotation.eulerAngles.ToString("F2"));
            }

            report.AppendLine();
            report.AppendLine("  clip                          len    yaw swing   xz travel    y travel");
            report.AppendLine("  " + new string('-', 78));

            foreach (var name in new[]
                     {
                         "Armature|Idle_Loop", "Armature|Walk_Loop", "Armature|Jog_Fwd_Loop",
                         "Armature|Jog_Fwd_L_Loop", "Armature|Sprint_Loop", "Armature|Sprint_Enter"
                     })
            {
                var clip = clips.FirstOrDefault(c =>
                    string.Equals(c.name, name, StringComparison.OrdinalIgnoreCase));
                if (clip == null) { report.AppendLine("  " + name.PadRight(30) + "not present"); continue; }

                var yaw = YawSwing(clip);
                var travel = Travel(clip);
                report.AppendLine("  " + clip.name.PadRight(30)
                    + clip.length.ToString("F2").PadRight(7)
                    + (float.IsNaN(yaw) ? "n/a" : yaw.ToString("F1")).PadRight(12)
                    + (float.IsNaN(travel.XZ) ? "n/a" : travel.XZ.ToString("F3")).PadRight(13)
                    + (float.IsNaN(travel.Y) ? "n/a" : travel.Y.ToString("F3")));
            }

            report.AppendLine();
        }

        private static float YawSwing(AnimationClip clip)
        {
            var names = new[] { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
            var curves = new AnimationCurve[4];
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
                for (var i = 0; i < 4; i++)
                    if (b.propertyName == names[i]) curves[i] = AnimationUtility.GetEditorCurve(clip, b);
            if (curves[0] == null) return float.NaN;

            var min = float.MaxValue; var max = float.MinValue;
            const int S = 24;
            for (var s = 0; s <= S; s++)
            {
                var t = clip.length * s / S;
                var q = new Quaternion(curves[0].Evaluate(t), curves[1].Evaluate(t),
                    curves[2].Evaluate(t), curves[3].Evaluate(t));
                var y = q.eulerAngles.y;
                if (y < min) min = y; if (y > max) max = y;
            }
            return max - min;
        }

        private static (float XZ, float Y) Travel(AnimationClip clip)
        {
            var names = new[] { "RootT.x", "RootT.y", "RootT.z" };
            var curves = new AnimationCurve[3];
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
                for (var i = 0; i < 3; i++)
                    if (b.propertyName == names[i]) curves[i] = AnimationUtility.GetEditorCurve(clip, b);
            if (curves[0] == null) return (float.NaN, float.NaN);

            var minX = float.MaxValue; var maxX = float.MinValue;
            var minY = float.MaxValue; var maxY = float.MinValue;
            var minZ = float.MaxValue; var maxZ = float.MinValue;
            const int S = 24;
            for (var s = 0; s <= S; s++)
            {
                var t = clip.length * s / S;
                var x = curves[0].Evaluate(t); var y = curves[1].Evaluate(t); var z = curves[2].Evaluate(t);
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            }
            return (Mathf.Sqrt((maxX - minX) * (maxX - minX) + (maxZ - minZ) * (maxZ - minZ)), maxY - minY);
        }

        private static void Write(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
            File.WriteAllText(ReportPath, report.ToString());
        }
    }
}
