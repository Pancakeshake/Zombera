#region

using System;
using System.Text;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Editor.Diagnostics
{
    /// <summary>
    ///     Answers whether a Humanoid retarget actually drives the hand and fingers on the UMA rig.
    /// </summary>
    /// <remarks>
    ///     THE CONTESTED FACT. The UMA avatar fills all 55 human slots EXCEPT the 30 finger slots, and the UAL
    ///     avatar fills 52 of 55 with the same finger gap. Yet both sets of clips carry 40 finger muscle curves.
    ///     Muscle curves are stored for all 95 muscles regardless, so their presence proves nothing about whether
    ///     the fingers MOVE. Only sampling the pose can settle it.
    ///
    ///     WHY THIS MUST RUN IN PLAY MODE. It needs a real UMA character with a UMA avatar. The avatar is built
    ///     at runtime by UMA, and the .asset templates under MechanimTemplates hold no mapping at all - measured,
    ///     m_HumanDescription.m_Human is empty in both DefaultMaleAvatar and DefaultFemaleAvatar.
    ///
    ///     The measurement is deliberately blunt: sample the clip across its timeline and record how far each
    ///     bone TRAVELS. A bone that the retarget drives moves; one it does not stays exactly put.
    /// </remarks>
    public static class UmaRetargetHandProbe
    {
        public static string Run()
        {
            var report = new StringBuilder();

            report.AppendLine("DOES A HUMANOID RETARGET DRIVE THE UMA HAND?");
            report.AppendLine("  time      = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("  isPlaying = " + Application.isPlaying);
            report.AppendLine();

            Unit player = null;
            foreach (var u in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                if (u != null && u.Role == UnitRole.Player) player = u;

            if (player == null)
            {
                report.AppendLine("NO LIVE PLAYER - this measurement needs play mode.");
                Write(report);
                return report.ToString();
            }

            var animator = player.GetComponentInChildren<Animator>();
            if (animator == null || animator.avatar == null)
            {
                report.AppendLine("player has no animator/avatar");
                Write(report);
                return report.ToString();
            }

            report.AppendLine("player = " + player.name);
            report.AppendLine("avatar = " + animator.avatar.name
                + "   isValid=" + animator.avatar.isValid + "   isHuman=" + animator.avatar.isHuman);

            var description = animator.avatar.humanDescription;
            var fingerSlots = 0;
            for (var i = 0; i < description.human.Length; i++)
            {
                var name = description.human[i].humanName ?? string.Empty;
                if (name.IndexOf("Thumb", StringComparison.Ordinal) >= 0
                    || name.IndexOf("Index", StringComparison.Ordinal) >= 0
                    || name.IndexOf("Middle", StringComparison.Ordinal) >= 0
                    || name.IndexOf("Ring", StringComparison.Ordinal) >= 0
                    || name.IndexOf("Little", StringComparison.Ordinal) >= 0)
                    fingerSlots++;
            }
            report.AppendLine("avatar human slots filled = " + description.human.Length + " / 55");
            report.AppendLine("avatar FINGER slots filled = " + fingerSlots + " / 30");
            report.AppendLine();

            // Every bone that matters, resolved through the animator. If a slot is unmapped GetBoneTransform
            // returns null, which is itself the answer.
            var probeBones = new (string Label, HumanBodyBones Bone)[]
            {
                ("Hips", HumanBodyBones.Hips),
                ("Spine", HumanBodyBones.Spine),
                ("Head", HumanBodyBones.Head),
                ("LeftUpperArm", HumanBodyBones.LeftUpperArm),
                ("LeftLowerArm", HumanBodyBones.LeftLowerArm),
                ("LeftHand", HumanBodyBones.LeftHand),
                ("RightUpperArm", HumanBodyBones.RightUpperArm),
                ("RightLowerArm", HumanBodyBones.RightLowerArm),
                ("RightHand", HumanBodyBones.RightHand),
                ("L ThumbProximal", HumanBodyBones.LeftThumbProximal),
                ("L IndexProximal", HumanBodyBones.LeftIndexProximal),
                ("L MiddleProximal", HumanBodyBones.LeftMiddleProximal),
                ("R ThumbProximal", HumanBodyBones.RightThumbProximal),
                ("R IndexProximal", HumanBodyBones.RightIndexProximal),
                ("R MiddleProximal", HumanBodyBones.RightMiddleProximal)
            };

            report.AppendLine("=== SLOT RESOLUTION (null means the avatar has no slot for it) ===");
            foreach (var probe in probeBones)
            {
                var bone = animator.GetBoneTransform(probe.Bone);
                report.AppendLine("  " + probe.Label.PadRight(18)
                    + (bone == null ? "*** NULL - not mapped ***" : bone.name));
            }

            // UMA's own finger bone names, reached by walking up from the hand rather than through the avatar.
            report.AppendLine();
            report.AppendLine("=== UMA'S OWN FINGER BONES (found by hierarchy, not by avatar slot) ===");
            var umaHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (umaHand != null)
            {
                foreach (var t in umaHand.GetComponentsInChildren<Transform>(true))
                {
                    if (t == umaHand) continue;
                    if (t.name.IndexOf("Finger", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    report.AppendLine("  " + t.name);
                }
            }

            // Now the real test: sample a UAL clip and measure travel per bone.
            var clip = FindClip("Sword_Regular_A");
            if (clip == null) clip = FindClip("Sword_Regular_A_Rec");
            if (clip == null)
            {
                report.AppendLine();
                report.AppendLine("no UAL sword clip found to sample");
                Write(report);
                return report.ToString();
            }

            report.AppendLine();
            report.AppendLine("=== BONE TRAVEL WHILE SAMPLING '" + clip.name + "' ("
                + clip.length.ToString("F2") + "s) ===");
            report.AppendLine("  a bone that moves is being driven; one that does not is not.");

            var samples = 12;
            foreach (var probe in probeBones)
            {
                var bone = animator.GetBoneTransform(probe.Bone);
                if (bone == null)
                {
                    report.AppendLine("  " + probe.Label.PadRight(18) + "n/a (no slot)");
                    continue;
                }

                var start = bone.position;
                var maxTravel = 0f;
                for (var i = 0; i <= samples; i++)
                {
                    clip.SampleAnimation(animator.gameObject, clip.length * i / samples);
                    maxTravel = Mathf.Max(maxTravel, Vector3.Distance(start, bone.position));
                }

                report.AppendLine("  " + probe.Label.PadRight(18)
                    + " travel = " + maxTravel.ToString("F5") + " m"
                    + (maxTravel > 0.01f ? "   DRIVEN" : "   *** static ***"));
            }

            // And UMA's own finger bones directly, which no avatar slot addresses.
            if (umaHand != null)
            {
                report.AppendLine();
                report.AppendLine("  UMA finger bones under RightHand (no avatar slot exists for these):");
                foreach (var t in umaHand.GetComponentsInChildren<Transform>(true))
                {
                    if (t == umaHand) continue;
                    if (t.name.IndexOf("Finger", StringComparison.OrdinalIgnoreCase) < 0) continue;

                    var start = t.position;
                    var maxTravel = 0f;
                    for (var i = 0; i <= samples; i++)
                    {
                        clip.SampleAnimation(animator.gameObject, clip.length * i / samples);
                        maxTravel = Mathf.Max(maxTravel, Vector3.Distance(start, t.position));
                    }

                    report.AppendLine("     " + t.name.PadRight(26) + " travel = "
                        + maxTravel.ToString("F5") + " m"
                        + (maxTravel > 0.005f ? "   DRIVEN" : "   static"));
                }
            }

            animator.Rebind();
            Write(report);
            return report.ToString();
        }

        private static AnimationClip FindClip(string namePart)
        {
            foreach (var path in new[]
                     {
                         "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL2_fixed.fbx",
                         "Assets/02_Shared/Animations/Animation Packs/UAL2.fbx"
                     })
            {
                foreach (var o in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (o is not AnimationClip c) continue;
                    if (c.name.StartsWith("__preview__", StringComparison.Ordinal)) continue;
                    if (c.name.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    return c;
                }
            }
            return null;
        }

        private static void Write(StringBuilder report)
        {
            var path = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(),
                "artifacts", "master-studio", "uma-retarget-hand.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path) ?? "artifacts");
            System.IO.File.WriteAllText(path, report.ToString());
        }
    }
}
