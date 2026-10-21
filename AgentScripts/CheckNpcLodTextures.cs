// Report whether the imported NPC LOD FBXs actually carry UVs and textures.
//
// WHY THIS IS WORTH MEASURING RATHER THAN ASSUMING. `qr_bake_textures.py` is what creates the UV layout -
// Quad Remesher's output has NO uv layer at all (its own report prints `uv_layers=[]`), and the bake is the
// step that unwraps and repaints. So a LOD exported straight from a retopo .blend should import with zero UV
// channels and an untextured material, and the way to know is to read the imported mesh, not the .blend.
//
// This reports, per LOD: the mesh's UV channel lengths, its submesh count, and every texture slot on the
// material that the import produced - plus the ModelImporter settings that decide where that material came
// from, since `materialImportMode` is what turns an FBX with no textures into a grey default.
//
// Entry point: CheckNpcLodTextures.Run
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class CheckNpcLodTextures
    {
        private static readonly string[] Fbxs =
        {
            "Assets/00_Inbox/Models/NPC_LODs/NPC_LOD0_3790.fbx",
            "Assets/00_Inbox/Models/NPC_LODs/NPC_LOD1_2062.fbx",
        };

        internal static string Run()
        {
            var sb = new StringBuilder(2048);

            foreach (var path in Fbxs)
            {
                sb.AppendLine($"=== {path}");

                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null)
                {
                    sb.AppendLine("  NOT IMPORTED (no ModelImporter)");
                    continue;
                }
                // `importMaterials` was removed in favour of `materialImportMode`, and `importTextures`
                // does not exist on this Unity version - both were compile errors before this line.
                sb.AppendLine($"  importer: materialImportMode={importer.materialImportMode} " +
                              $"materialLocation={importer.materialLocation} " +
                              $"swapUVChannels={importer.swapUVChannels}");

                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root == null)
                {
                    sb.AppendLine("  LOAD FAILED");
                    continue;
                }

                var mf = root.GetComponentInChildren<MeshFilter>(true);
                var mr = root.GetComponentInChildren<MeshRenderer>(true);
                var mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null)
                {
                    sb.AppendLine("  no MeshFilter/sharedMesh on the root");
                    continue;
                }

                sb.AppendLine($"  mesh '{mesh.name}' verts={mesh.vertexCount} subMeshes={mesh.subMeshCount} " +
                              $"uv0={mesh.uv.Length} uv1={mesh.uv2.Length} " +
                              $"normals={mesh.normals.Length} tangents={mesh.tangents.Length}");

                if (mr == null || mr.sharedMaterial == null)
                {
                    sb.AppendLine("  material: <NONE>");
                    continue;
                }

                var mat = mr.sharedMaterial;
                sb.AppendLine($"  material '{mat.name}' shader='{mat.shader.name}' " +
                              $"textureCount={mat.GetTexturePropertyNames().Length}");
                foreach (var prop in mat.GetTexturePropertyNames())
                {
                    var tex = mat.GetTexture(prop);
                    sb.AppendLine($"    {prop,-16} -> {(tex == null ? "<null>" : tex.name)}");
                }

                // The direct answer: can this material sample ANYTHING? Without a UV channel it cannot,
                // whatever the texture slots say.
                sb.AppendLine(mesh.uv.Length == 0
                    ? "  VERDICT: NO UVs - this mesh cannot be textured without a bake"
                    : "  VERDICT: has UVs - a texture could be assigned");
            }

            Debug.Log(sb.ToString());
            return sb.ToString();
        }
    }
}
