using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Sizes the intra-prop sub-mesh merge across the WHOLE prop library, rather than arguing from the
    /// dresser family alone. For each prop with more than one renderer it reports whether the renderers are
    /// distinct meshes over one material (mergeable), and it rolls the saving up to renderers-per-typical-
    /// building using the measured exposure of 30 prop instances per building.
    ///
    /// The point of running it is to decide with a number: a merge that removes 1.8% of a building's renderers
    /// is not worth rewriting 606 prefabs and re-authoring every LOD, however tidy it looks in isolation.
    /// </summary>
    public static class ProbeMergeSaving
    {
        private const string Root = "Assets/02_Shared/Prefabs/Props_Per_Room";

        /// <summary>Measured: props a typical assembled modular building carries (artifacts/prop-lod-audit.txt).</summary>
        private const int PropInstancesPerBuilding = 30;

        public static void Run()
        {
            var sb = new StringBuilder();

            long totalRenderers = 0;
            var multiRendererProps = 0;
            var mergeableProps = 0;
            long mergeableBefore = 0;
            long mergeableAfter = 0;
            long nonMergeableRenderers = 0;
            var distinctMaterials = 0;

            var paths = Collect();
            sb.AppendLine("prop library: " + paths.Count + " prefabs");
            sb.AppendLine();

            for (var i = 0; i < paths.Count; i++)
            {
                var root = PrefabUtility.LoadPrefabContents(paths[i]);
                if (root == null) continue;

                try
                {
                    var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
                    totalRenderers += renderers.Length;
                    if (renderers.Length <= 1) continue;

                    multiRendererProps++;

                    var meshes = new HashSet<int>();
                    var materials = new HashSet<int>();
                    for (var r = 0; r < renderers.Length; r++)
                    {
                        var filter = renderers[r].GetComponent<MeshFilter>();
                        if (filter != null && filter.sharedMesh != null)
                            meshes.Add(filter.sharedMesh.GetInstanceID());

                        var mats = renderers[r].sharedMaterials;
                        for (var m = 0; m < mats.Length; m++)
                            if (mats[m] != null)
                                materials.Add(mats[m].GetInstanceID());
                    }

                    // One material and more than one DISTINCT mesh is the case a sub-mesh combine collapses.
                    // One mesh over many renderers is already handled by the renderer/instancing path, and
                    // several materials cannot be reduced below the material count.
                    if (materials.Count == 1 && meshes.Count > 1)
                    {
                        mergeableProps++;
                        mergeableBefore += renderers.Length;
                        mergeableAfter += 1;
                    }
                    else
                    {
                        nonMergeableRenderers += renderers.Length;
                    }

                    if (materials.Count > distinctMaterials)
                        distinctMaterials = materials.Count;
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            var savedRenderers = mergeableBefore - mergeableAfter;
            var savedPerBuilding = (double)savedRenderers / paths.Count * PropInstancesPerBuilding;

            sb.AppendLine("total renderers across the library : " + totalRenderers);
            sb.AppendLine("props with >1 renderer             : " + multiRendererProps);
            sb.AppendLine("  ...MERGEABLE (1 mat, N meshes)   : " + mergeableProps);
            sb.AppendLine("  ...not mergeable                 : " + (multiRendererProps - mergeableProps));
            sb.AppendLine("renderers in mergeable props       : " + mergeableBefore);
            sb.AppendLine("renderers after a merge            : " + mergeableAfter);
            sb.AppendLine("RENDERERS SAVED ACROSS LIBRARY     : " + savedRenderers);
            sb.AppendLine();
            sb.AppendLine("Scaling by the measured exposure (" + PropInstancesPerBuilding +
                          " prop instances per building):");
            sb.AppendLine("  renderers saved per building     : " + savedPerBuilding.ToString("F1"));
            sb.AppendLine("  against ~470 renderers/building  : " +
                          (savedPerBuilding / 470.0 * 100.0).ToString("F2") + " %");
            sb.AppendLine("  against ~76 PROP renderers       : " +
                          (savedPerBuilding / 76.0 * 100.0).ToString("F2") + " %");
            sb.AppendLine();
            sb.AppendLine("Also note: " + nonMergeableRenderers +
                          " renderers sit in props that cannot be merged at all");
            sb.AppendLine("(several materials, or a single renderer already).");

            var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "prop-merge-saving.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[ProbeMergeSaving] wrote " + outPath + "\n" + sb);
        }

        private static List<string> Collect()
        {
            var found = new List<string>(700);
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Root });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab"))
                    found.Add(path);
            }

            found.Sort();
            return found;
        }
    }
}
