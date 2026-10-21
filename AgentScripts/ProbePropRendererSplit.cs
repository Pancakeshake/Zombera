using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Answers whether the Dresser family's ten renderers are ten OBJECTS over one mesh (mergeable into a
    /// single draw call with no visual change) or one mesh split into ten sub-meshes (already one draw call per
    /// material, so merging would buy nothing). Also reports the same for the props with the most renderers,
    /// so the answer covers the family actually worth acting on.
    /// </summary>
    public static class ProbePropRendererSplit
    {
        private static readonly string[] Sample =
        {
            "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom/Dresser_189x052x120_Black.prefab",
            "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom/Dresser_106x046x110_Grey.prefab",
            "Assets/02_Shared/Prefabs/Props_Per_Room/Hallway/Dresser_189x052x120_Red.prefab",
            "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom/Dresser_157x059x106_White.prefab",
            "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom/Bed_Large_185x220x123_Grey.prefab",
            "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom/Bed_Framed_229x257x233_White.prefab",
            "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom/2+Seater_198x093x073_White_b.prefab",
            "Assets/02_Shared/Prefabs/Props_Per_Room/Office/Chair34 Variant.prefab"
        };

        public static void Run()
        {
            var sb = new StringBuilder();

            for (var i = 0; i < Sample.Length; i++)
                Describe(sb, Sample[i]);

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "prop-renderer-split.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[ProbePropRendererSplit] wrote " + outPath + "\n" + sb);
        }

        private static void Describe(StringBuilder sb, string path)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            if (root == null)
            {
                sb.AppendLine("=== " + path + " :: COULD NOT LOAD ===");
                return;
            }

            try
            {
                var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
                var distinctMeshes = new HashSet<int>();
                var distinctMaterials = new HashSet<int>();
                var subMeshCounts = new List<int>();

                sb.AppendLine("=== " + System.IO.Path.GetFileNameWithoutExtension(path) + " ===");
                sb.AppendLine("  renderers=" + renderers.Length);

                for (var r = 0; r < renderers.Length; r++)
                {
                    var filter = renderers[r].GetComponent<MeshFilter>();
                    var mesh = filter != null ? filter.sharedMesh : null;
                    var subs = mesh != null ? mesh.subMeshCount : 0;

                    if (mesh != null)
                    {
                        distinctMeshes.Add(mesh.GetInstanceID());
                        subMeshCounts.Add(subs);
                    }

                    var mats = renderers[r].sharedMaterials;
                    for (var m = 0; m < mats.Length; m++)
                        if (mats[m] != null)
                            distinctMaterials.Add(mats[m].GetInstanceID());

                    var parent = renderers[r].transform.parent;
                    sb.AppendLine("    [" + r + "] go='" + renderers[r].gameObject.name +
                                  "' parent='" + (parent != null ? parent.name : "<root>") +
                                  "' path='" + Path(renderers[r].transform, root.transform) +
                                  "' mesh='" + (mesh != null ? mesh.name : "<none>") +
                                  "' subMeshes=" + subs +
                                  "' verts=" + (mesh != null ? mesh.vertexCount : 0) +
                                  "' mats=" + mats.Length);
                }

                sb.AppendLine("  distinctMeshes=" + distinctMeshes.Count +
                              " distinctMaterials=" + distinctMaterials.Count);
                sb.AppendLine("  VERDICT: " + Verdict(renderers.Length, distinctMeshes.Count, distinctMaterials.Count));
                sb.AppendLine();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static string Verdict(int renderers, int meshes, int materials)
        {
            if (renderers <= 1)
                return "already a single draw call";

            if (materials > 1)
                return "several materials - merging cannot reduce draw calls below " + materials;

            if (meshes == 1)
                return "ONE mesh over " + renderers + " renderers and one material - this is already " +
                       "instanced/batched by the renderer; merging buys nothing";

            return renderers + " DISTINCT meshes over one material - a sub-mesh combine would collapse " +
                   renderers + " draws into 1";
        }

        private static string Path(Transform node, Transform root)
        {
            var parts = new List<string>();
            for (var t = node; t != null && t != root; t = t.parent)
                parts.Add(t.name);

            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
