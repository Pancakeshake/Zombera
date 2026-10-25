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
    ///     Sets the real looping flag on generated clips, via <see cref="AnimationClipSettings" />.
    /// </summary>
    /// <remarks>
    ///     WHY wrapMode IS NOT ENOUGH, and why this was missed twice.
    ///
    ///     An AnimationClip has TWO independent looping notions:
    ///       - WrapMode, which says how the clip is SAMPLED past its ends. It affects AnimationClip.SampleAnimation,
    ///         not an Animator state.
    ///       - AnimationClipSettings.loopTime, the "Loop Time" checkbox in the inspector, which is what an Animator
    ///         state actually honours.
    ///
    ///     Setting wrapMode = WrapMode.Loop therefore produces a clip that reports wrapMode=Loop and isLooping=false,
    ///     and stops dead after one pass. The first attempt at this fix set wrapMode and its verification checked
    ///     m_WrapMode in the .anim YAML - both green, both meaningless, while every walk, run and idle in the game
    ///     played exactly once. Checking the same wrong property twice is not verification.
    ///
    ///     isLooping is read-only and derived from the settings, so the settings are the thing to write.
    /// </remarks>
    public static class ClipLoopSettings
    {
        /// <summary>Folders whose _Loop clips should loop.</summary>
        private static readonly string[] Folders =
        {
            "Assets/02_Shared/Animations/UAL_Converted",

            // The baker's own outputs. UalToUmaClipBaker now writes loopTime at bake time; these two cover
            // clips baked before that fix, which a bare `new AnimationClip` leaves at m_LoopTime: 0.
            "Assets/02_Shared/Animations/UMA_Baked",
            "Assets/02_Shared/Animations/Zombie_Baked",

            // KatanaStanceClipBuilder's "armed" cycle. It sets wrapMode only, so this is the repair path for
            // the clips it has already written (Armature_Sword_Combat_Idle_Loop.anim is m_WrapMode: 2 with
            // m_LoopTime: 0); the builder still has to write the setting itself.
            "Assets/02_Shared/Animations/Players/Katana"
        };

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "master-studio", "loop-fix.txt");

        public static string Run(bool apply)
        {
            var report = new StringBuilder();
            report.AppendLine("CLIP LOOP SETTINGS" + (apply ? "  [APPLY]" : "  [DRY RUN]"));
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine();
            report.AppendLine("  Sets AnimationClipSettings.loopTime - the flag an Animator state honours - and");
            report.AppendLine("  loopPose for cycles. wrapMode alone does NOT make a clip loop.");
            report.AppendLine();

            var paths = new List<string>();
            foreach (var folder in Folders)
            {
                if (!AssetDatabase.IsValidFolder(folder)) continue;
                foreach (var guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }))
                    paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);

            report.AppendLine("  clips found = " + paths.Count);
            report.AppendLine();
            report.AppendLine("  clip                                    was      now      expected");
            report.AppendLine("  " + new string('-', 84));

            var fixedCount = 0;
            var alreadyCorrect = 0;
            var failures = new List<string>();

            foreach (var path in paths)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                if (clip == null) continue;

                var name = clip.name;
                var shouldLoop = name.EndsWith("_Loop", StringComparison.OrdinalIgnoreCase);
                var was = clip.isLooping;

                if (was == shouldLoop) { alreadyCorrect++; continue; }

                if (!apply)
                {
                    report.AppendLine("  " + name.PadRight(40)
                        + (was ? "loop" : "one-shot").PadRight(9)
                        + (shouldLoop ? "loop" : "one-shot").PadRight(9)
                        + (shouldLoop ? "loop" : "one-shot"));
                    continue;
                }

                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = shouldLoop;

                // loopPose makes the last pose match the first, which removes a visible snap on cycles that do not
                // close perfectly. It is not wanted on one-shots.
                settings.loopBlend = shouldLoop;
                settings.loopBlendOrientation = false;
                settings.loopBlendPositionY = false;
                settings.loopBlendPositionXZ = false;

                AnimationUtility.SetAnimationClipSettings(clip, settings);

                // wrapMode is still set, because it is what SampleAnimation and the preview honour. It is just not
                // sufficient on its own.
                clip.wrapMode = shouldLoop ? WrapMode.Loop : WrapMode.Default;

                EditorUtility.SetDirty(clip);

                var now = clip.isLooping;
                if (now == shouldLoop) fixedCount++;
                else failures.Add(name + " (still " + (now ? "loop" : "one-shot") + ")");

                report.AppendLine("  " + name.PadRight(40)
                    + (was ? "loop" : "one-shot").PadRight(9)
                    + (now ? "loop" : "one-shot").PadRight(9)
                    + (shouldLoop ? "loop" : "one-shot")
                    + (now == shouldLoop ? "" : "   *** FAILED ***"));
            }

            if (apply) AssetDatabase.SaveAssets();

            report.AppendLine();
            report.AppendLine("  fixed          = " + fixedCount);
            report.AppendLine("  already right  = " + alreadyCorrect);
            report.AppendLine("  failures       = " + failures.Count
                + (failures.Count > 0 ? ": " + string.Join(", ", failures) : ""));
            report.AppendLine("  mode           = " + (apply ? "APPLIED" : "dry run"));

            Write(report);
            return report.ToString();
        }

        private static void Write(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
            File.WriteAllText(ReportPath, report.ToString());
        }
    }
}
