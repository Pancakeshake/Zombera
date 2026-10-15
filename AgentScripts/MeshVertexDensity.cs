using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Reports the imported vertex/triangle counts of the zombie meshes as Unity
    /// actually sees them, plus the UV-seam split factor. Answers "how many
    /// Blender vertices may I spend" with a measured multiplier rather than an
    /// assumed one. Read-only.
    /// </summary>
    public static class MeshVertexDensity
    {
        public static void Report()
        {
            var guids = AssetDatabase.FindAssets("t:Model", new[] { "Assets/01_Game/04_Zombies/Assets" });
            var sb = new StringBuilder();
            sb.AppendLine("MESH,UNITY_VERTS,TRIS,UV_CHANNELS,BONES_PER_VERT,TRIS_PER_VERT,SUBMESHES");

            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                foreach (var mesh in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (mesh is not Mesh m) continue;
                    if (m.vertexCount < 500) continue;

                    var bonesPerVert = 0;
                    var weights = new System.Collections.Generic.List<BoneWeight>(m.vertexCount);
                    m.GetBoneWeights(weights);
                    for (var i = 0; i < weights.Count; i++)
                    {
                        var n = 0;
                        if (weights[i].weight0 > 0f) n++;
                        if (weights[i].weight1 > 0f) n++;
                        if (weights[i].weight2 > 0f) n++;
                        if (weights[i].weight3 > 0f) n++;
                        if (n > bonesPerVert) bonesPerVert = n;
                    }

                    sb.AppendLine(string.Join(",",
                        m.name,
                        m.vertexCount,
                        m.triangles.Length / 3,
                        m.uv.Length / Mathf.Max(1, m.vertexCount),
                        bonesPerVert,
                        (m.triangles.Length / 3f / Mathf.Max(1, m.vertexCount)).ToString("F2"),
                        m.subMeshCount));
                }
            }

            var outDir = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "zombie-budget");
            System.IO.Directory.CreateDirectory(outDir);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(outDir, "vertex-density.csv"), sb.ToString());
        }
    }
}
