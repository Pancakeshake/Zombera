#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Editor.Diagnostics
{
    /// <summary>
    ///     Measures whether a re-exported UAL FBX faces the same way as the clips already in use.
    /// </summary>
    /// <remarks>
    ///     THE QUESTION. The shipped UAL import renders 180 degrees backwards on the UMA rig while the
    ///     ExtractedClips render correctly, and both are the same animations. The 180 is baked into the shipped
    ///     FBX's skeleton rest pose, so the only way to know whether a re-export removes it is to import the
    ///     re-export alongside the live character and measure the rendered facing.
    ///
    ///     WHY THIS IS AN EDITOR JOB, NOT AN MCP CALL. Importing a 65 MB FBX with 120 actions is exactly the
    ///     long operation that must not run inside a tool call: an earlier attempt at a comparable reimport blew
    ///     the client timeout and the request was re-executed about ten times. EditorJobQueue runs on
    ///     EditorApplication.update with no request in flight.
    /// </remarks>
    public static class UalReexportFacingProbe
    {
        public const string TestFbxPath =
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL1_fixed.fbx";

        /// <summary>The UAL2 re-export, which carries the sword moveset.</summary>
        public const string TestFbx2Path =
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL2_fixed.fbx";

        private const string Shipped1Path = "Assets/02_Shared/Animations/Animation Packs/UAL1.fbx";
        private const string Shipped2Path = "Assets/02_Shared/Animations/Animation Packs/UAL2.fbx";

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "ual-reexport", "facing-result.txt");

        /// <summary>Runs the whole probe and writes a report. Safe to re-run.</summary>
        /// <remarks>
        ///     The import state of every file this probe changes is captured first and put back in a <c>finally</c>.
        ///     The shipped UAL1/UAL2 are Generic by design (AGENTS.md §1): left on Humanoid they re-derive all 524
        ///     clips as muscle curves from a generated avatar, which is a deliberate change rather than a measurement
        ///     side effect. If a restore does not take, the run throws instead of returning a report that implies the
        ///     probe cleaned up after itself.
        /// </remarks>
        public static string Run()
        {
            var report = new StringBuilder();
            var changed = new List<(string Path, ModelImporterAnimationType Type, ModelImporterAvatarSetup Setup)>();

            try
            {
                RunProbe(report, changed);
            }
            finally
            {
                RestoreImportState(changed);
            }

            Write(report);
            return report.ToString();
        }

        private static void RunProbe(StringBuilder report,
            List<(string Path, ModelImporterAnimationType Type, ModelImporterAvatarSetup Setup)> changed)
        {
            report.AppendLine("UAL RE-EXPORT FACING PROBE");
            report.AppendLine("  isPlaying = " + Application.isPlaying);
            report.AppendLine("  time      = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine();

            // Every file is put into the same Humanoid import state before measuring, because a Generic rig does
            // not retarget and would make the comparison meaningless.
            var files = new[]
            {
                (Label: "SHIPPED UAL1 ", Path: Shipped1Path),
                (Label: "SHIPPED UAL2 ", Path: Shipped2Path),
                (Label: "REEXPORT UAL1", Path: TestFbxPath),
                (Label: "REEXPORT UAL2", Path: TestFbx2Path)
            };

            report.AppendLine("=== FILE INVENTORY ===");
            foreach (var file in files)
            {
                if (!File.Exists(file.Path))
                {
                    report.AppendLine("  " + file.Label + " : MISSING (" + file.Path + ")");
                    continue;
                }

                var importer = AssetImporter.GetAtPath(file.Path) as ModelImporter;
                if (importer == null)
                {
                    report.AppendLine("  " + file.Label + " : no ModelImporter");
                    continue;
                }

                if (importer.animationType != ModelImporterAnimationType.Human)
                {
                    changed.Add((file.Path, importer.animationType, importer.avatarSetup));
                    report.AppendLine("  " + file.Label +
                                      " : switching to Humanoid for the measurement (restored afterwards)...");
                    importer.animationType = ModelImporterAnimationType.Human;
                    importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    importer.SaveAndReimport();
                    importer = AssetImporter.GetAtPath(file.Path) as ModelImporter;
                }

                Avatar avatar = null;
                var clipCount = 0;
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(file.Path))
                {
                    if (o is Avatar a && avatar == null) avatar = a;
                    if (o is AnimationClip) clipCount++;
                }

                report.AppendLine("  " + file.Label
                    + " : type=" + importer.animationType
                    + "  avatar=" + (avatar != null ? avatar.name : "NONE")
                    + "  valid=" + (avatar != null && avatar.isValid)
                    + "  human=" + (avatar != null && avatar.isHuman)
                    + "  clips=" + clipCount);
            }

            // The direct read of the thing that was wrong: the Armature node's rest rotation.
            report.AppendLine();
            report.AppendLine("=== SKELETON REST POSE (Armature node) ===");
            foreach (var file in files)
            {
                if (!File.Exists(file.Path)) continue;
                DumpSkeleton(report, file.Label, file.Path);
            }

            // Now the measurement that matters, against the live character if one exists.
            report.AppendLine();
            report.AppendLine("=== RENDERED FACING ===");

            Unit player = null;
            foreach (var u in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                if (u != null && u.Role == UnitRole.Player) player = u;

            if (player == null)
            {
                report.AppendLine("  no live player; measuring on each FBX's own rig instead (works in edit mode)");
                foreach (var file in files)
                {
                    if (!File.Exists(file.Path)) continue;
                    MeasureOnOwnRig(report, file.Path, file.Label);
                }
                report.AppendLine();
                report.AppendLine("  VERDICT rule: hips.forward under 45 deg from +Z = faces the Unity forward axis.");
                return;
            }

            var animator = player.GetComponentInChildren<Animator>();
            if (animator == null || animator.avatar == null)
            {
                report.AppendLine("  player has no humanoid animator");
                return;
            }

            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var rootForward = player.transform.forward;

            report.AppendLine("  player = " + player.name + "   root forward = " + rootForward.ToString("F4"));
            report.AppendLine();
            report.AppendLine("  clip                             hips.forward              vs root");

            // The shipped clips, for the baseline.
            Measure(report, animator, hips, head, rootForward, "SHIPPED  Idle_Loop",
                FindBareIn("Assets/02_Shared/Animations/Animation Packs/UAL1.fbx", "Idle_Loop"));
            Measure(report, animator, hips, head, rootForward, "SHIPPED  Jog_Fwd_Loop",
                FindBareIn("Assets/02_Shared/Animations/Animation Packs/UAL1.fbx", "Jog_Fwd_Loop"));

            // A re-exported clip of the same name.
            Measure(report, animator, hips, head, rootForward, "REEXPORT Idle_Loop",
                FindBareIn(TestFbxPath, "Idle_Loop"));
            Measure(report, animator, hips, head, rootForward, "REEXPORT Jog_Fwd_Loop",
                FindBareIn(TestFbxPath, "Jog_Fwd_Loop"));

            animator.Rebind();

            report.AppendLine();
            report.AppendLine("  VERDICT rule: under 45 deg vs root = facing correctly, over 135 = backwards.");
        }

        /// <summary>Puts back every import setting the probe changed; throws if one does not take.</summary>
        private static void RestoreImportState(
            List<(string Path, ModelImporterAnimationType Type, ModelImporterAvatarSetup Setup)> changed)
        {
            for (var i = 0; i < changed.Count; i++)
            {
                var entry = changed[i];
                var importer = AssetImporter.GetAtPath(entry.Path) as ModelImporter;
                if (importer == null)
                    throw new InvalidOperationException(
                        "cannot restore import state: no ModelImporter for " + entry.Path);

                importer.animationType = entry.Type;
                importer.avatarSetup = entry.Setup;
                importer.SaveAndReimport();

                importer = AssetImporter.GetAtPath(entry.Path) as ModelImporter;
                if (importer == null || importer.animationType != entry.Type)
                    throw new InvalidOperationException(
                        "import state was not restored on " + entry.Path + " (expected " + entry.Type + ", got " +
                        (importer != null ? importer.animationType.ToString() : "no importer") + ")");
            }
        }

        /// <summary>
        ///     Samples a clip on the model's OWN rig and reports which way the skeleton ends up pointing.
        /// </summary>
        /// <remarks>
        ///     WHY THIS WORKS WITHOUT PLAY MODE. Humanoid retargeting is a property of the clip plus the avatar, not
        ///     of the character. Instantiating the FBX and sampling a clip onto its own Animator therefore exercises
        ///     exactly the same retargeting path the game uses, and the resulting hips orientation can be read in
        ///     edit mode. That makes the fix testable without launching a session, which matters because the live
        ///     character is only available in play mode.
        /// </remarks>
        private static void MeasureOnOwnRig(StringBuilder report, string fbxPath, string label)
        {
            report.AppendLine();
            report.AppendLine("  --- " + label + " : " + fbxPath);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (prefab == null)
            {
                report.AppendLine("      model not loadable");
                return;
            }

            GameObject instance = null;
            try
            {
                instance = UnityEngine.Object.Instantiate(prefab);
                var animator = instance.GetComponentInChildren<Animator>();
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                {
                    report.AppendLine("      no humanoid animator on the model");
                    return;
                }

                var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                var leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                var rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                if (hips == null)
                {
                    report.AppendLine("      no Hips bone");
                    return;
                }

                foreach (var clipName in new[] { "Idle_Loop", "Jog_Fwd_Loop", "Sword_Regular_A", "Sword_Idle" })
                {
                    var clip = FindBareIn(fbxPath, clipName);
                    if (clip == null)
                    {
                        report.AppendLine("      " + clipName + " : not present in this file");
                        continue;
                    }

                    var sum = Vector3.zero;
                    var upSum = 0f;
                    var spreadSum = 0f;
                    const int Samples = 12;

                    for (var i = 0; i < Samples; i++)
                    {
                        clip.SampleAnimation(instance, clip.length * i / Samples);
                        sum += hips.forward;
                        upSum += Vector3.Dot(head.up, Vector3.up);
                        if (leftFoot != null && rightFoot != null)
                            spreadSum += Vector3.Distance(leftFoot.position, rightFoot.position);
                    }

                    var facing = (sum / Samples).normalized;
                    var vsForward = Vector3.Angle(facing, Vector3.forward);
                    var vsBack = Vector3.Angle(facing, Vector3.back);

                    report.AppendLine("      " + clipName.PadRight(16)
                        + " hips.forward=" + facing.ToString("F4")
                        + "  to +Z=" + vsForward.ToString("F1").PadLeft(6) + " deg"
                        + "  to -Z=" + vsBack.ToString("F1").PadLeft(6) + " deg"
                        + (vsForward < 45f ? "   FACES +Z (Unity forward)"
                           : vsBack < 45f ? "   FACES -Z (backwards)"
                           : "   sideways"));
                    report.AppendLine("      " + "".PadRight(16)
                        + " head.up . up=" + (upSum / Samples).ToString("F4")
                        + "  footSpread=" + (spreadSum / Samples).ToString("F4") + " m");
                }
            }
            finally
            {
                if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void DumpSkeleton(StringBuilder report, string label, string fbxPath)
        {
            Avatar avatar = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
                if (o is Avatar a) { avatar = a; break; }

            if (avatar == null)
            {
                report.AppendLine("  " + label + ": no avatar");
                return;
            }

            var skeleton = avatar.humanDescription.skeleton;
            for (var i = 0; i < skeleton.Length && i < 4; i++)
                report.AppendLine("  " + label.PadRight(9) + " " + skeleton[i].name.PadRight(12)
                    + " restRot(deg)=" + skeleton[i].rotation.eulerAngles.ToString("F2"));
        }

        private static void Measure(StringBuilder report, Animator animator, Transform hips, Transform head,
            Vector3 rootForward, string label, AnimationClip clip)
        {
            if (clip == null)
            {
                report.AppendLine("  " + label.PadRight(32) + " NOT FOUND");
                return;
            }

            var sum = Vector3.zero;
            const int Samples = 12;
            for (var i = 0; i < Samples; i++)
            {
                clip.SampleAnimation(animator.gameObject, clip.length * i / Samples);
                sum += hips.forward;
            }

            var facing = (sum / Samples).normalized;
            var angle = Vector3.Angle(facing, rootForward);

            report.AppendLine("  " + label.PadRight(32) + facing.ToString("F4").PadRight(26)
                + angle.ToString("F2").PadLeft(7) + " deg"
                + (angle < 45f ? "  CORRECT" : angle > 135f ? "  BACKWARDS" : "  skewed"));
        }

        private static AnimationClip FindBareIn(string fbxPath, string bare)
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (o is not AnimationClip c) continue;
                if (c.name.StartsWith("__preview__", StringComparison.Ordinal)) continue;
                var n = c.name;
                var bar = n.IndexOf('|');
                if (bar >= 0) n = n.Substring(bar + 1);
                if (n == bare) return c;
            }
            return null;
        }

        private static void Write(StringBuilder report)
        {
            var path = ReportPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? "artifacts");
            File.WriteAllText(path, report.ToString());
        }
    }
}
