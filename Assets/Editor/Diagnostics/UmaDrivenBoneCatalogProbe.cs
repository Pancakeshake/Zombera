#region

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Editor.Diagnostics
{
    /// <summary>
    ///     Enumerates the bones a Humanoid avatar actually drives on the LIVE UMA character, with their hierarchy
    ///     paths. The bake tool binds curves to these exact paths, so they are measured rather than assumed.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS NEEDED. Unity exposes 55 human slots. Not all of them exist on the UMA rig - the live
    ///     avatar fills 53 - and the remaining slots resolve to nothing. A bake must key only the bones that
    ///     resolve, and it must bind them by the path Transform.Find would use, not by bone name, because a bone
    ///     name alone is ambiguous once the hierarchy is flattened into curve bindings.
    /// </remarks>
    public static class UmaDrivenBoneCatalogProbe
    {
        public static string Run()
        {
            var report = new StringBuilder();

            Unit player = null;
            foreach (var u in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                if (u != null && u.Role == UnitRole.Player) player = u;

            if (player == null)
            {
                report.AppendLine("NO LIVE PLAYER - needs play mode.");
                Write(report);
                return report.ToString();
            }

            var animator = player.GetComponentInChildren<Animator>();
            if (animator == null) { report.AppendLine("no animator"); Write(report); return report.ToString(); }

            var root = animator.gameObject;
            report.AppendLine("UMA DRIVEN BONE CATALOG");
            report.AppendLine("  player = " + player.name + "   animator object = " + root.name);
            report.AppendLine("  avatar = " + (animator.avatar != null ? animator.avatar.name : "null"));
            report.AppendLine();

            var resolved = new List<string>();
            var unresolved = new List<string>();
            var lines = new List<string>();

            for (var i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var slot = (HumanBodyBones)i;
                var bone = animator.GetBoneTransform(slot);
                if (bone == null) { unresolved.Add(slot.ToString()); continue; }

                // The curve binding path is the chain of names from the Animator's own GameObject down to the
                // bone, joined with '/'. That is what Transform.Find expects and what AnimationUtility uses.
                var path = BuildPath(root.transform, bone);
                resolved.Add(path);
                lines.Add("  " + slot.ToString().PadRight(26) + " -> " + path);
            }

            report.AppendLine("=== RESOLVED (" + resolved.Count + ") ===");
            foreach (var l in lines) report.AppendLine(l);

            report.AppendLine();
            report.AppendLine("=== UNRESOLVED SLOTS (" + unresolved.Count + ") ===");
            foreach (var u in unresolved) report.AppendLine("  " + u);

            // Distinct paths matter: two slots can point at the same bone, and a duplicate binding would be
            // written twice.
            var distinct = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in resolved) distinct.Add(p);

            report.AppendLine();
            report.AppendLine("  resolved slots  = " + resolved.Count);
            report.AppendLine("  DISTINCT bones  = " + distinct.Count);
            if (distinct.Count != resolved.Count)
                report.AppendLine("  (some slots share a bone; the bake must key each bone once)");

            report.AppendLine();
            report.AppendLine("=== MACHINE-READABLE PATH LIST ===");
            foreach (var p in distinct) report.AppendLine("PATH|" + p);

            Write(report);
            return report.ToString();
        }

        private static string BuildPath(Transform root, Transform target)
        {
            if (target == root) return string.Empty;

            var parts = new List<string>(8);
            var current = target;
            while (current != null && current != root)
            {
                parts.Add(current.name);
                current = current.parent;
            }

            parts.Reverse();
            return string.Join("/", parts);
        }

        private static void Write(StringBuilder report)
        {
            var path = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(),
                "artifacts", "master-studio", "uma-driven-bones.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path) ?? "artifacts");
            System.IO.File.WriteAllText(path, report.ToString());
        }
    }
}
