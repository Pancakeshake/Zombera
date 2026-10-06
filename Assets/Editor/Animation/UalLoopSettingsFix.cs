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
    ///     Enables looping on the re-exported UAL clips, and only on the ones that should loop.
    /// </summary>
    /// <remarks>
    ///     THE DEFECT THIS REPAIRS. The Blender re-export wrote every clip with loopTime disabled - measured, all
    ///     120 clips in UAL1_fixed.fbx and all 134 in UAL2_fixed.fbx. The clips they replaced had looping enabled
    ///     for the cycle animations and disabled for the one-shots, so the swap silently turned every walk, jog,
    ///     sprint and idle into a play-once-and-halt clip. A 0.67 s sprint that never repeats is what "getting
    ///     stuck" looks like: the state stays entered, the pose freezes on the last frame.
    ///
    ///     WHICH CLIPS LOOP. Only those whose motion is a cycle. The UAL naming is explicit about this - a cycle
    ///     ends in _Loop - so the rule is read from the name rather than guessed per clip. Everything else
    ///     (attacks, recoveries, enters and exits, deaths, hits, jumps, dodges, turns) is a one-shot and MUST stay
    ///     non-looping, or an attack would repeat forever instead of returning to idle.
    /// </remarks>
    public static class UalLoopSettingsFix
    {
        private static readonly string[] Targets =
        {
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL1_fixed.fbx",
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL2_fixed.fbx"
        };

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "master-studio", "loop-settings.txt");

        /// <summary>Applies the loop flags. Idempotent.</summary>
        public static string Run(bool apply)
        {
            var report = new StringBuilder();
            report.AppendLine("UAL LOOP SETTINGS" + (apply ? "  [APPLY]" : "  [DRY RUN]"));
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine();

            foreach (var path in Targets)
            {
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null)
                {
                    report.AppendLine("  no importer: " + path);
                    continue;
                }

                var clips = importer.defaultClipAnimations;
                if (clips == null || clips.Length == 0)
                {
                    report.AppendLine("  no clips on " + Path.GetFileName(path));
                    continue;
                }

                report.AppendLine("==================================================================");
                report.AppendLine("  " + Path.GetFileName(path) + "   clips=" + clips.Length);
                report.AppendLine("==================================================================");

                var toLoop = new List<string>();
                var stayOneShot = new List<string>();

                for (var i = 0; i < clips.Length; i++)
                {
                    var name = clips[i].name;
                    var bare = name;
                    var bar = bare.IndexOf('|');
                    if (bar >= 0) bare = bare.Substring(bar + 1);

                    var shouldLoop = ShouldLoop(bare);

                    if (shouldLoop) toLoop.Add(bare); else stayOneShot.Add(bare);

                    clips[i].loopTime = shouldLoop;
                    // loopPose makes Unity wrap the last pose back to the first, which is what stops a cycle
                    // visibly snapping at the loop point.
                    clips[i].loopPose = shouldLoop;
                }

                report.AppendLine("  LOOPING     (" + toLoop.Count + "):");
                foreach (var n in toLoop) report.AppendLine("     " + n);
                report.AppendLine();
                report.AppendLine("  ONE-SHOT    (" + stayOneShot.Count + ")  - left non-looping:");
                foreach (var n in stayOneShot) report.AppendLine("     " + n);

                if (apply)
                {
                    importer.clipAnimations = clips;
                    importer.SaveAndReimport();
                    report.AppendLine();
                    report.AppendLine("  APPLIED and reimported.");
                }
                else
                {
                    report.AppendLine();
                    report.AppendLine("  dry run - nothing written.");
                }

                report.AppendLine();
            }

            if (!apply) report.AppendLine("(dry run)");
            Write(report);
            return report.ToString();
        }

        /// <summary>
        ///     True when a clip is a motion CYCLE rather than a one-shot.
        /// </summary>
        /// <remarks>
        ///     Read from the name because the library is explicit about it: cycles are named _Loop. Anything else
        ///     is a transition, an action or a reaction. Guessing per clip would be worse than a rule, because an
        ///     attack mistakenly set to loop never returns to idle, and a walk mistakenly set to one-shot freezes
        ///     the character mid-stride - the bug this class exists to fix.
        /// </remarks>
        private static bool ShouldLoop(string bareName)
        {
            if (string.IsNullOrEmpty(bareName)) return false;

            // Explicit cycles.
            if (bareName.EndsWith("_Loop", StringComparison.OrdinalIgnoreCase)) return true;

            // A small set of cycles that are not suffixed, verified by their use: these are the idle and
            // locomotion states the controller holds indefinitely.
            foreach (var name in new[] { "Idle", "CrouchIdle", "CombatIdle" })
                if (string.Equals(bareName, name, StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        private static void Write(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
            File.WriteAllText(ReportPath, report.ToString());
        }
    }
}
