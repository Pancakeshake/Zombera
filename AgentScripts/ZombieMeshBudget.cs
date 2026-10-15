using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Measures the render cost of every zombie prefab: triangle count per renderer,
    /// submesh/material count, blendshape count, and the health of each LODGroup.
    /// Read-only. One-shot editor script, run via `unity command run_script`.
    /// </summary>
    public static class ZombieMeshBudget
    {
        private static readonly string[] Roots =
        {
            "Assets/01_Game/04_Zombies/Assets",
            "Assets/02_Shared/Prefabs/Systems/Zombies",
        };

        public static void Report()
        {
            var guids = AssetDatabase.FindAssets("t:Prefab", Roots);
            var sb = new StringBuilder();
            var seen = new HashSet<string>();

            sb.AppendLine("PREFAB,TOTAL_TRIS,SKINNED,STATIC,RENDERERS,MATERIALS,BLENDSHAPES,MAX_BONES,LODGROUPS,LOD_BOUND,LOD_NULL");
            var grandTotal = 0;

            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!seen.Add(path)) continue;
                if (!path.ToLowerInvariant().Contains("zombie")) continue;

                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root == null) continue;

                var meshes = new List<Mesh>();
                var tris = 0;
                var skinned = 0;
                var statics = 0;
                var rendererCount = 0;
                var materialCount = 0;
                var blendShapes = 0;
                var maxBones = 0;

                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    rendererCount++;
                    materialCount += r.sharedMaterials.Length;

                    switch (r)
                    {
                        case SkinnedMeshRenderer smr:
                            skinned++;
                            if (smr.sharedMesh != null)
                            {
                                meshes.Add(smr.sharedMesh);
                                tris += smr.sharedMesh.triangles.Length / 3;
                                blendShapes += smr.sharedMesh.blendShapeCount;
                            }
                            if (smr.bones != null && smr.bones.Length > maxBones) maxBones = smr.bones.Length;
                            break;
                        case MeshRenderer mr:
                            statics++;
                            var mf = mr.GetComponent<MeshFilter>();
                            if (mf != null && mf.sharedMesh != null)
                            {
                                meshes.Add(mf.sharedMesh);
                                tris += mf.sharedMesh.triangles.Length / 3;
                            }
                            break;
                    }
                }

                var lodGroups = root.GetComponentsInChildren<LODGroup>(true);
                var lodNull = 0;
                var lodBound = 0;
                var lodBoundRatio = "n/a";

                foreach (var lod in lodGroups)
                {
                    var lods = lod.GetLODs();
                    for (var i = 0; i < lods.Length; i++)
                    {
                        foreach (var r in lods[i].renderers)
                        {
                            if (r == null) lodNull++;
                            else lodBound++;
                        }
                    }
                }

                // A LODGroup whose LOD0 holds only ONE renderer silently culls every
                // other SkinnedMeshRenderer in the hierarchy - invisible limbs, no error.
                foreach (var lod in lodGroups)
                {
                    var lods = lod.GetLODs();
                    if (lods.Length == 0) continue;
                    var inLod0 = 0;
                    foreach (var r in lods[0].renderers) if (r != null) inLod0++;
                    if (inLod0 > 0) lodBoundRatio = inLod0 + "/" + rendererCount;
                }

                grandTotal += tris;
                sb.AppendLine(string.Join(",",
                    root.name, tris, skinned, statics, rendererCount,
                    materialCount, blendShapes, maxBones, lodGroups.Length,
                    lodBoundRatio, lodNull));
            }

            sb.AppendLine("GRAND_TOTAL_TRIS_ACROSS_ALL_ZOMBIE_PREFABS," + grandTotal);

            var outDir = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "zombie-budget");
            System.IO.Directory.CreateDirectory(outDir);
            var outPath = System.IO.Path.Combine(outDir, "mesh-budget.csv");
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[ZombieMeshBudget] wrote " + outPath);
        }
    }
}
