#if UNITY_EDITOR
// CivilianRenderCheck.Prefab.cs
// WHAT THE PREFAB ACTUALLY CONTAINS, printed before anything is rendered: renderers, mesh counts, bone counts,
// and each unique material's shader and whether it carries a texture.
//
// WHY IT IS A SEPARATE FILE. Nothing here draws a pixel, but it is the half of the report that says what was
// measured - "MESH=NULL", "boneCount=111", "hasTexture=True" are what turn a black render into a diagnosis.
// It left CivilianRenderCheck.cs over AGENTS.md section 2's 500 lines once both render paths shared
// CivilianPreviewBounds, so the description moved out rather than the reasons. Same partial class.

using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class CivilianRenderCheck
    {
        private static void DescribePrefab(GameObject prefab, StringBuilder log)
        {
            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            var materials = new HashSet<Material>();
            var vertices = 0;
            var subMeshes = 0;

            log.AppendLine("renderers=" + renderers.Length);

            for (var i = 0; i < renderers.Length; i++)
            {
                var mesh = MeshOf(renderers[i]);
                if (mesh == null)
                {
                    log.AppendLine("  [" + i + "] " + renderers[i].GetType().Name + " '" + renderers[i].name +
                                   "' MESH=NULL");
                    continue;
                }

                vertices += mesh.vertexCount;
                subMeshes += mesh.subMeshCount;
                log.AppendLine("  [" + i + "] " + renderers[i].GetType().Name + " '" + renderers[i].name +
                               "' verts=" + mesh.vertexCount + " subMeshes=" + mesh.subMeshCount +
                               " boneCount=" + BoneCount(renderers[i]));

                var shared = renderers[i].sharedMaterials;
                for (var m = 0; m < shared.Length; m++)
                    if (shared[m] != null)
                        materials.Add(shared[m]);
            }

            log.AppendLine("totalVerts=" + vertices + " totalSubMeshes=" + subMeshes +
                           " uniqueMaterials=" + materials.Count);

            foreach (var material in materials)
                log.AppendLine("  material '" + material.name + "' shader=" + ShaderName(material) +
                               " hasTexture=" + HasTexture(material));
        }

        private static int BoneCount(Renderer renderer) =>
            renderer is SkinnedMeshRenderer skinned && skinned.bones != null ? skinned.bones.Length : 0;

        private static string ShaderName(Material material) =>
            material.shader != null ? material.shader.name : "NULL";

        private static bool HasTexture(Material material) =>
            (material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") != null) ||
            (material.HasProperty("_MainTex") && material.GetTexture("_MainTex") != null);

        private static Mesh MeshOf(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned)
                return skinned.sharedMesh;

            var filter = renderer.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }
    }
}
#endif
