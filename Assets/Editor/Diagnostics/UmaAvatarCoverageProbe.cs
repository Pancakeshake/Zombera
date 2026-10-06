#region

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Editor.Diagnostics
{
    /// <summary>
    ///     Measures how much of the UMA skeleton Unity's Humanoid avatar actually drives.
    /// </summary>
    /// <remarks>
    ///     TWO CORRECTIONS OVER THE FIRST ATTEMPT, both of which produced a false "0 mapped" result:
    ///
    ///     1. A UMA avatar is a standalone .asset, and its mapping lives in the serialized m_HumanDescription
    ///        field, which the humanDescription property does not always surface for these assets. The serialized
    ///        property is read directly for those.
    ///     2. The character's OWN avatar is the one that matters. A MechanimTemplates template may not match the
    ///        avatar UMA actually creates at runtime, so the live character is preferred when one exists.
    /// </remarks>
    public static class UmaAvatarCoverageProbe
    {
        public static string Run()
        {
            var report = new StringBuilder();

            report.AppendLine("UMA HUMANOID AVATAR COVERAGE");
            report.AppendLine("  time      = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("  isPlaying = " + Application.isPlaying);
            report.AppendLine();

            // Prefer the live character's avatar: that is the one a bake would actually use.
            Avatar uma = null;
            string source = null;

            Unit player = null;
            foreach (var u in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                if (u != null && u.Role == UnitRole.Player) player = u;

            if (player != null)
            {
                var animator = player.GetComponentInChildren<Animator>();
                if (animator != null && animator.avatar != null && animator.avatar.isHuman)
                {
                    uma = animator.avatar;
                    source = "LIVE character '" + player.name + "' animator";
                }
            }

            if (uma == null)
            {
                // Fall back to the male template, which matches the male race being used.
                foreach (var guid in AssetDatabase.FindAssets("t:Avatar", new[] { "Assets/UMA" }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (path.IndexOf("Male", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(path);
                    if (avatar == null || !avatar.isHuman) continue;
                    uma = avatar;
                    source = "asset " + path;
                    break;
                }
            }

            if (uma == null)
            {
                report.AppendLine("no humanoid UMA avatar found");
                Write(report);
                return report.ToString();
            }

            report.AppendLine("avatar    = " + uma.name);
            report.AppendLine("source    = " + source);
            report.AppendLine("isValid   = " + uma.isValid + "   isHuman = " + uma.isHuman);

            // Read the mapping. GetHumanBoneName works off the avatar and is the reliable accessor; the
            // humanDescription route is only used if that comes back empty.
            var mapping = ReadMapping(uma, report);
            Write(report);
            return report.ToString();
        }

        private static Dictionary<string, string> ReadMapping(Avatar avatar, StringBuilder report)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);

            // Route 1: HumanBodyBones -> Transform, via the runtime accessor on an Animator is not available for
            // an arbitrary avatar, so the humanDescription is used first and the serialized field second.
            var description = avatar.humanDescription;
            report.AppendLine();
            report.AppendLine("=== MAPPING READ ===");
            report.AppendLine("  humanDescription.human length    = " + description.human.Length);
            report.AppendLine("  humanDescription.skeleton length = " + description.skeleton.Length);

            for (var i = 0; i < description.human.Length; i++)
                result[description.human[i].humanName] = description.human[i].boneName;

            if (result.Count == 0)
            {
                // Route 2: the serialized m_HumanDescription on the asset, which is where a standalone UMA avatar
                // keeps its mapping.
                var so = new SerializedObject(avatar);
                var humanArray = so.FindProperty("m_HumanDescription.m_Human");
                report.AppendLine("  serialized m_HumanDescription.m_Human = "
                    + (humanArray != null ? "found, arraySize=" + humanArray.arraySize : "NOT FOUND"));

                if (humanArray != null)
                {
                    for (var i = 0; i < humanArray.arraySize; i++)
                    {
                        var element = humanArray.GetArrayElementAtIndex(i);
                        var nameProp = element.FindPropertyRelative("m_HumanName");
                        var boneProp = element.FindPropertyRelative("m_BoneName");
                        if (nameProp == null || boneProp == null) continue;
                        result[nameProp.stringValue] = boneProp.stringValue;
                    }
                }
            }

            report.AppendLine("  mapping entries resolved = " + result.Count);

            // Which human bones are present, and the ones a bake would leave static.
            var present = new List<string>();
            var missing = new List<string>();
            for (var i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var bone = ((HumanBodyBones)i).ToString();
                if (result.TryGetValue(bone, out var target) && !string.IsNullOrEmpty(target))
                    present.Add(bone + " -> " + target);
                else
                    missing.Add(bone);
            }

            report.AppendLine();
            report.AppendLine("=== COVERAGE ===");
            report.AppendLine("  mapped   = " + present.Count);
            report.AppendLine("  unmapped = " + missing.Count);
            report.AppendLine();
            foreach (var p in present) report.AppendLine("     " + p);

            if (missing.Count > 0)
            {
                report.AppendLine();
                report.AppendLine("  UNMAPPED:");
                foreach (var m in missing) report.AppendLine("     " + m);
            }

            // The hand is the reason UAL was wanted at all, so it gets its own verdict.
            report.AppendLine();
            report.AppendLine("=== HAND / FINGER CHECK (decides whether a sword grip survives a bake) ===");
            var handBones = new[]
            {
                "LeftHand", "RightHand",
                "LeftThumbProximal", "LeftThumbIntermediate", "LeftThumbDistal",
                "LeftIndexProximal", "LeftIndexIntermediate", "LeftIndexDistal",
                "LeftMiddleProximal", "LeftMiddleIntermediate", "LeftMiddleDistal",
                "LeftRingProximal", "LeftRingIntermediate", "LeftRingDistal",
                "LeftLittleProximal", "LeftLittleIntermediate", "LeftLittleDistal",
                "RightThumbProximal", "RightThumbIntermediate", "RightThumbDistal",
                "RightIndexProximal", "RightIndexIntermediate", "RightIndexDistal",
                "RightMiddleProximal", "RightMiddleIntermediate", "RightMiddleDistal",
                "RightRingProximal", "RightRingIntermediate", "RightRingDistal",
                "RightLittleProximal", "RightLittleIntermediate", "RightLittleDistal"
            };

            var handMapped = 0;
            foreach (var handBone in handBones)
            {
                var ok = result.TryGetValue(handBone, out var target) && !string.IsNullOrEmpty(target);
                if (ok) handMapped++;
                report.AppendLine("  " + handBone.PadRight(28) + (ok ? "-> " + target : "*** NOT MAPPED ***"));
            }

            report.AppendLine();
            report.AppendLine("  FINGER BONES MAPPED: " + handMapped + " of " + handBones.Length);
            report.AppendLine(handMapped >= handBones.Length
                ? "  RESULT: the full hand is mapped, so a UAL sword grip would survive a bake."
                : handMapped == 0
                    ? "  RESULT: *** no hand bones mapped - a sword grip would NOT survive a bake ***"
                    : "  RESULT: partial hand mapping; the grip would bake only partly.");

            return result;
        }

        private static void Write(StringBuilder report)
        {
            var path = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "master-studio", "uma-avatar-coverage.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path) ?? "artifacts");
            System.IO.File.WriteAllText(path, report.ToString());
        }
    }
}
