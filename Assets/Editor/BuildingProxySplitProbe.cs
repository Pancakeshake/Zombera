#if UNITY_EDITOR
// BuildingProxySplitProbe.cs
// Bakes ONE building proxy and writes down exactly what came out, so the shell/interior split can be
// verified on a real prefab instead of inferred from the bake code.
//
// WHY A PROBE. BuildingProxyBaker is internal to Zombera.Editor, so it cannot be driven from outside the
// assembly, and the interesting questions - which parts were classed interior, did the split happen, what
// cull distance did the interior LOD actually get - are facts about produced assets, not about the source.
// It bakes to a THROWAWAY folder (default Assets/02_Shared/Proxies/__SplitProbe) so a verification run
// never touches the real proxy set.
//
// The cull distance is recomputed FROM THE WRITTEN THRESHOLD, so the number reported is what the runtime
// will do rather than what the code intended.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Bakes one proxy and reports its shell/interior composition to artifacts/probes/.</summary>
    public static class BuildingProxySplitProbe
    {
        private const string DefaultOutputFolder = "Assets/02_Shared/Proxies/__SplitProbe";
        private const string ReportRelativePath = "artifacts/probes/proxy-split-probe.txt";

        /// <summary>Probes the first prefab under <paramref name="searchRoot"/> that uses generator groups.</summary>
        public static string QueueProbeFirstBuilding(string searchRoot)
        {
            return Queue(searchRoot, DefaultOutputFolder);
        }

        /// <summary>Probes one specific prefab.</summary>
        public static string QueueProbePrefab(string sourcePrefabPath)
        {
            return Queue(sourcePrefabPath, DefaultOutputFolder);
        }

        private static string Queue(string source, string outputFolder)
        {
            if (EditorJobQueue.TryBegin("probe building proxy split", () => Run(source, outputFolder), out var error))
                return "QUEUED 'probe building proxy split' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        private static EditorJobResult Run(string source, string outputFolder)
        {
            var sourcePath = ResolveSourcePrefab(source);
            if (sourcePath == null)
                return EditorJobResult.Failure("no building prefab using generator groups found under '" + source + "'");

            var report = new StringBuilder();
            report.AppendLine("source prefab: " + sourcePath);

            var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            AppendSourceClassification(report, sourcePrefab);

            if (!BuildingProxyBaker.TryBuildProxy(sourcePath, outputFolder, string.Empty, true,
                    out var proxyPath, out var failure))
                return EditorJobResult.Failure("bake failed: " + failure, report.ToString());

            report.AppendLine();
            report.AppendLine("proxy prefab: " + proxyPath);

            var proxy = AssetDatabase.LoadAssetAtPath<GameObject>(proxyPath);
            if (proxy == null)
                return EditorJobResult.Failure("baked proxy could not be loaded: " + proxyPath);

            AppendProxyComposition(report, proxy);
            AppendInteriorLod(report, proxy);

            var collider = proxy.GetComponent<BoxCollider>();
            report.AppendLine();
            report.AppendLine("root BoxCollider=" + (collider == null
                ? "MISSING"
                : "size=" + collider.size.ToString("F2") + " center=" + collider.center.ToString("F2")));

            var reportPath = Path.Combine(ProjectRoot, ReportRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath) ?? ProjectRoot);
            File.WriteAllText(reportPath, report.ToString());

            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>Per top-level group, how the hierarchy classifier will split it.</summary>
        private static void AppendSourceClassification(StringBuilder report, GameObject prefab)
        {
            var usesGroups = BuildingInteriorClassifier.UsesGeneratorGroups(prefab.transform);
            report.AppendLine("classifier: " + (usesGroups
                ? "HIERARCHY (Floors/Floor_*, Ceilings, Walls/Internal)"
                : "MATERIAL FALLBACK (no generator groups found): " +
                  string.Join(", ", BuildingInteriorClassifier.FallbackKeywords)));

            var stats = new Dictionary<string, int[]>();
            foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                var top = renderer.transform;
                while (top.parent != null && top.parent != prefab.transform)
                    top = top.parent;

                if (!stats.TryGetValue(top.name, out var rec))
                {
                    rec = new int[2];
                    stats[top.name] = rec;
                }

                rec[0]++;
                if (usesGroups ? BuildingInteriorClassifier.IsInterior(renderer.transform)
                        : HasFallbackInteriorMaterial(renderer))
                    rec[1]++;
            }

            report.AppendLine("source renderers per group (total / classified INTERIOR):");
            foreach (var kv in stats)
                report.AppendLine("   " + kv.Key + ": " + kv.Value[0] + " / " + kv.Value[1]);
        }

        private static bool HasFallbackInteriorMaterial(Renderer renderer)
        {
            var materials = renderer.sharedMaterials;
            for (var i = 0; i < materials.Length; i++)
                if (BuildingInteriorClassifier.IsInteriorMaterial(materials[i]))
                    return true;

            return false;
        }

        private static void AppendProxyComposition(StringBuilder report, GameObject proxy)
        {
            var renderers = proxy.GetComponentsInChildren<Renderer>(true);
            report.AppendLine("PROXY renderers=" + renderers.Length);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                var filter = renderer.GetComponent<MeshFilter>();
                var mesh = filter != null ? filter.sharedMesh : null;
                var materials = renderer.sharedMaterials;
                report.AppendLine("  " + renderer.name +
                                  " subMeshes=" + (mesh != null ? mesh.subMeshCount : 0) +
                                  " verts=" + (mesh != null ? mesh.vertexCount : 0) +
                                  " materials=" + materials.Length);
                for (var m = 0; m < materials.Length; m++)
                    report.AppendLine("      [" + m + "] " +
                                      (materials[m] == null ? "<null>" : materials[m].name));
            }
        }

        private static void AppendInteriorLod(StringBuilder report, GameObject proxy)
        {
            var groups = proxy.GetComponentsInChildren<LODGroup>(true);
            report.AppendLine();
            if (groups.Length == 0)
            {
                report.AppendLine("InteriorCull LOD: NONE - no interior mesh was produced for this building");
                return;
            }

            var tanHalfFov = Mathf.Tan(60f * 0.5f * Mathf.Deg2Rad);
            var bias = Mathf.Max(0.1f, QualitySettings.lodBias);
            for (var g = 0; g < groups.Length; g++)
            {
                var group = groups[g];
                var lods = group.GetLODs();
                report.AppendLine("LODGroup on '" + group.name + "' size=" + group.size.ToString("F2") +
                                  "m levels=" + lods.Length);
                for (var i = 0; i < lods.Length; i++)
                {
                    var threshold = lods[i].screenRelativeTransitionHeight;
                    var metres = threshold > 0f ? group.size * bias / (2f * tanHalfFov * threshold) : 0f;
                    report.AppendLine("   LOD" + i + " threshold=" +
                                      threshold.ToString("F5", CultureInfo.InvariantCulture) +
                                      " -> culls beyond " + metres.ToString("F0", CultureInfo.InvariantCulture) +
                                      "m renderers=" + lods[i].renderers.Length);
                }
            }
        }

        /// <summary>
        ///     A folder path probes the first prefab under it that uses generator groups; a prefab path is
        ///     used as-is.
        /// </summary>
        private static string ResolveSourcePrefab(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
                return null;

            if (source.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                return AssetDatabase.LoadAssetAtPath<GameObject>(source) != null ? source : null;

            if (!AssetDatabase.IsValidFolder(source))
                return null;

            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { source });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab != null && BuildingInteriorClassifier.UsesGeneratorGroups(prefab.transform))
                    return path;
            }

            return null;
        }

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }
    }
}
#endif
