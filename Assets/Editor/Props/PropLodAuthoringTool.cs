#if UNITY_EDITOR
// PropLodAuthoringTool.cs
// AUTHORS a measured LOD chain onto every per-room prop that gets placed into a modular building.
//
// WHY THIS EXISTS. Measured on the live library (artifacts/prop-lod-audit.txt):
//   * 606 props, and 0 of them carried an LODGroup - so no prop in any modular building is distance-culled;
//   * a typical assembled building carries ~30 prop instances = ~76 prop renderers, and the assembled set is
//     23,508 renderers over 3.53 M triangles, so props are a real but partial slice of a building's frame;
//   * 601 of 606 props have NON-READABLE meshes.
//
// WHY THERE IS NO DECIMATED LEVEL. A separate low-poly mesh needs `isReadable` on the source model, and the
// project has already priced that trade: a project-wide ModelImporter flip costs build size and reimport time
// on every affected model and, for a mesh that SURVIVES the optimisation, a runtime CPU-side copy. Here it
// would buy the least valuable level there is - props are read from inside a room at 1-20 m, so a
// half-resolution chair is not where the frame time goes. The old form of this file built a shadow-off level
// by CLONING every renderer, which would have written a second copy of all 22,550 renderer references in the
// assembled buildings; the project has measured object count as the load cost (docs/load-time-budget.md), so
// that trade was refused.
//
// WHAT IS AUTHORED INSTEAD. One chain per prop, shaped by what the prop is FOR:
//
//   LOD0  full geometry, shadows on         - the range a player actually reads the prop at.
//   LOD1  CULLED                            - past CullMeters.
//
// This is deliberately the same shape the project already runs and has measured: CitySmallPropCullTool puts a
// single-level cull LODGroup on every fence, lamp, sign, bench and tree, and docs/load-time-budget.md records
// that REMOVING those groups took the visible-renderer count from 1,900 to 3,173 - i.e. the single-level chain
// *is* the distance-culling mechanism, worth ~40% of visible renderers. Props had none.
//
// WHY THE THRESHOLD IS SOLVED, NOT COPIED. A LOD threshold is a fraction of the OBJECT'S OWN BOUNDS, so one
// number cannot express one distance. The project measured that lesson directly: a shared 0.02 culled a 1.5 m
// car at ~130 m and a 9.57 m lamp at ~828 m, a 6.4x spread from the same constant. Every threshold here is
// solved from the prop's measured size through CitySmallPropCullTool.ResolveCullThreshold, which also divides
// QualitySettings.lodBias back out so the achieved distance is the distance asked for.
//
// IDEMPOTENT. The level count and the threshold are a pure function of the prop's geometry and the constants
// below, and a prop already in the target shape is reported `already correct` and not re-saved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>Authors the cull LOD chain onto the modular building prop prefabs.</summary>
    public static class PropLodAuthoringTool
    {
        private const string ReportRelativePath = "artifacts/prop-lod-authoring.txt";

        /// <summary>
        ///     Distance at which a prop stops being drawn at all.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     60 m is not a round guess: it is the project's own interior cull distance, already shipped as
        ///     <c>BuildingProxyBaker.InteriorCullMeters</c>, where the whole building interior is thrown away
        ///     past that range because interiors stop being legible through doors and windows. A prop that
        ///     outlives its own building's interior would be drawn for nobody.
        ///     </para>
        ///     <para>
        ///     It is also inside the distance at which the streamed city has already swapped the real building
        ///     for its shell proxy, so past this range a prop is being asked to draw for a room the player can
        ///     no longer be inside.
        ///     </para>
        /// </remarks>
        private const float CullMeters = 60f;

        /// <summary>Cap on prefabs touched in one run, so a mis-rooted pass aborts instead of running long.</summary>
        private const int PrefabBudget = 1500;

        /// <summary>The threshold a prop must carry to be culled at <see cref="CullMeters" />. One level.</summary>
        private const int TargetLevelCount = 1;

        /// <summary>Queues the pass. Nothing runs inside the tool call that queues it.</summary>
        public static string Queue(string root = null, bool dryRun = false)
        {
            var target = string.IsNullOrEmpty(root) ? PropLodAuditJob.PropsRoot : root;
            var name = dryRun ? "audit prop LOD authoring (dry run)" : "author prop cull LODs";

            if (!EditorJobQueue.TryBegin(name, () => Run(target, dryRun), out var error))
                return "REFUSED: " + error;

            return "queued; read " + ReportRelativePath +
                   " when artifacts/jobs/last-job.txt says running=false";
        }

        internal static EditorJobResult Run(string root, bool dryRun)
        {
            var paths = CollectPrefabPaths(root);
            if (paths.Count == 0)
                return EditorJobResult.Failure("no prefabs under " + root);

            var truncated = paths.Count > PrefabBudget;
            if (truncated)
                paths.RemoveRange(PrefabBudget, paths.Count - PrefabBudget);

            var report = new StringBuilder();
            report.AppendLine("prop LOD authoring" + (dryRun ? " (DRY RUN - nothing written)" : string.Empty));
            report.AppendLine("root        : " + root);
            report.AppendLine("prefabs     : " + paths.Count + (truncated ? " (TRUNCATED at budget)" : string.Empty));
            report.AppendLine("cull        : " + CullMeters + " m");
            report.AppendLine("lodBias     : " + QualitySettings.lodBias);
            report.AppendLine();

            var stats = new Stats();

            try
            {
                AssetDatabase.StartAssetEditing();
                for (var i = 0; i < paths.Count; i++)
                    ApplyOne(paths[i], dryRun, stats, report);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            Summary(report, stats);

            if (!dryRun && stats.Written > 0)
                AssetDatabase.SaveAssets();

            WriteReport(report.ToString());

            return stats.Failed == 0
                ? EditorJobResult.Success(
                    "written=" + stats.Written + " alreadyOk=" + stats.AlreadyOk +
                    " skippedInheritedChain=" + stats.NestedGroup + " noRenderers=" + stats.NoRenderers +
                    " failed=" + stats.Failed + " report=" + ReportRelativePath)
                : EditorJobResult.Failure(stats.Failed + " prop(s) failed", report.ToString());
        }

        private sealed class Stats
        {
            public int Written;
            public int AlreadyOk;
            public int NestedGroup;
            public int NoRenderers;
            public int Failed;
        }

        // ---------------------------------------------------------------- per prefab

        private static void ApplyOne(string assetPath, bool dryRun, Stats stats, StringBuilder report)
        {
            GameObject root = null;

            try
            {
                root = PrefabUtility.LoadPrefabContents(assetPath);
                if (root == null)
                {
                    stats.Failed++;
                    report.AppendLine(assetPath + ": could not load prefab contents");
                    return;
                }

                if (!TryRestructureExistingChain(root, stats, report, assetPath))
                    return;

                var renderers = CollectRenderers(root);
                if (renderers.Count == 0)
                {
                    stats.NoRenderers++;
                    report.AppendLine(assetPath + ": no renderers - nothing to cull");
                    return;
                }

                var group = root.GetComponent<LODGroup>();
                var created = group == null;
                if (created)
                    group = root.AddComponent<LODGroup>();

                group.animateCrossFading = false;
                group.fadeMode = LODFadeMode.None;

                // Size the group against the full-detail level BEFORE solving the threshold: a threshold is a
                // fraction of the bounds, so solving against an unsized group yields the threshold for a 0 m
                // object and every prop would then cull at the same wrong distance.
                group.SetLODs(new[] { new LOD(1f, renderers.ToArray()) });
                group.RecalculateBounds();

                var size = group.size;
                var threshold = size > 0.0001f
                    ? CitySmallPropCullTool.ResolveCullThreshold(size, CullMeters)
                    : 0.9f;

                group.SetLODs(new[] { new LOD(threshold, renderers.ToArray()) });
                group.RecalculateBounds();

                if (!created && IsAlreadyTargetShape(group, renderers, threshold))
                {
                    stats.AlreadyOk++;
                    return;
                }

                if (dryRun)
                {
                    stats.Written++;
                    report.AppendLine(assetPath + Describe(group, renderers.Count));
                    return;
                }

                PrefabUtility.SaveAsPrefabAsset(root, assetPath);
                stats.Written++;
                report.AppendLine(assetPath + Describe(group, renderers.Count));
            }
            catch (Exception exception)
            {
                stats.Failed++;
                report.AppendLine(assetPath + ": EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
            }
            finally
            {
                if (root != null)
                    PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        ///     True when the group is already the shape this tool produces, so a re-run writes nothing.
        /// </summary>
        private static bool IsAlreadyTargetShape(LODGroup group, List<Renderer> renderers, float threshold)
        {
            var lods = group.GetLODs();
            if (lods.Length != TargetLevelCount)
                return false;

            if (lods[0].renderers.Length != renderers.Count)
                return false;

            if (Mathf.Abs(lods[0].screenRelativeTransitionHeight - threshold) > 0.0001f)
                return false;

            for (var i = 0; i < renderers.Count; i++)
                if (lods[0].renderers[i] != renderers[i])
                    return false;

            return true;
        }

        /// <summary>
        ///     A pre-existing chain ANYWHERE in the prop always wins over the root. Nested LODGroups are not
        ///     supported - Unity reports "registered with more than one LODGroup" and only one can win - so a
        ///     root group found alongside a nested one is a wrapper and is removed.
        /// </summary>
        /// <returns>False when the caller must skip this prefab.</returns>
        private static bool TryRestructureExistingChain(GameObject root, Stats stats, StringBuilder report,
            string assetPath)
        {
            var groups = root.GetComponentsInChildren<LODGroup>(true);
            LODGroup nested = null;
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i] != null && groups[i].gameObject != root)
                {
                    nested = groups[i];
                    break;
                }
            }

            if (nested == null)
                return true;

            var rootGroup = root.GetComponent<LODGroup>();
            if (rootGroup == null)
            {
                // The prop's own art already owns a real chain. Nesting ours inside it is not supported, and
                // overwriting the artist's authored levels is not this tool's call, so it is left alone.
                stats.NestedGroup++;
                report.AppendLine(assetPath + ": SKIPPED - inherited LODGroup on '" + nested.gameObject.name +
                                  "' with " + nested.GetLODs().Length + " level(s)");
                return false;
            }

            Object.DestroyImmediate(rootGroup, true);
            return true;
        }

        /// <summary>
        ///     Renderers to cull, excluding anything under a socket marker. Sockets are empty transforms today,
        ///     but a socket that ever grows a visual must not be culled out from under the placement system.
        /// </summary>
        private static List<Renderer> CollectRenderers(GameObject root)
        {
            var renderers = new List<Renderer>(16);
            var all = root.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < all.Length; i++)
            {
                if (all[i] == null || IsUnderSocket(all[i].transform, root.transform))
                    continue;

                renderers.Add(all[i]);
            }

            return renderers;
        }

        private static bool IsUnderSocket(Transform node, Transform root)
        {
            for (var t = node; t != null && t != root; t = t.parent)
                if (t.name.StartsWith("SnapSocket_", StringComparison.Ordinal))
                    return true;

            return false;
        }

        private static string Describe(LODGroup group, int rendererCount)
        {
            var lods = group.GetLODs();
            var sb = new StringBuilder();
            sb.Append(": size=").Append(group.size.ToString("F2", CultureInfo.InvariantCulture))
                .Append("m levels=").Append(lods.Length)
                .Append(" thr=").Append(lods[0].screenRelativeTransitionHeight
                    .ToString("F4", CultureInfo.InvariantCulture))
                .Append(" rend=").Append(rendererCount)
                .Append(" -> culls at ").Append(CullMeters.ToString(CultureInfo.InvariantCulture)).Append('m');
            return sb.ToString();
        }

        // ---------------------------------------------------------------- plumbing

        private static List<string> CollectPrefabPaths(string root)
        {
            var found = new List<string>(700);
            if (!AssetDatabase.IsValidFolder(root))
                return found;

            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { root });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    found.Add(path);
            }

            found.Sort(StringComparer.Ordinal);
            return found;
        }

        private static void Summary(StringBuilder report, Stats stats)
        {
            report.AppendLine();
            report.AppendLine("--- summary ---");
            report.AppendLine("written                  : " + stats.Written);
            report.AppendLine("already correct          : " + stats.AlreadyOk);
            report.AppendLine("skipped (inherited chain): " + stats.NestedGroup);
            report.AppendLine("no renderers             : " + stats.NoRenderers);
            report.AppendLine("failed                   : " + stats.Failed);
        }

        private static void WriteReport(string text)
        {
            var parent = Directory.GetParent(Application.dataPath);
            var root = parent != null ? parent.FullName : Application.dataPath;
            var path = Path.Combine(root, ReportRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
    }
}
#endif
