// MeasureMeshCost.cs
// Report the geometry cost of the preview avatars: vertices AND triangles, which is what actually matters.
//
// Vertices alone overstate cost: Unity splits a vertex per UV/normal seam, so a 1,239-vertex export arrives
// as 2,204. Triangles are the number the GPU is billed for, and the ratio between the two is a good check on
// how fragmented the mesh is.
//
// Run:
//   unity command run_script --file AgentScripts/MeasureMeshCost.cs --entry MeasureMeshCost.Run --project-path A:\Zombera

using System.Text;
using UnityEngine;

public static class MeasureMeshCost
{
    public static string Run()
    {
        var report = new StringBuilder();
        var roots = new[] { "~FullOutfit", "~BackpackVariants", "~GarmentLineup" };

        for (var r = 0; r < roots.Length; r++)
        {
            var root = GameObject.Find(roots[r]);
            if (root == null)
                continue;

            report.AppendLine("-- " + roots[r] + " --");
            var skinned = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (var i = 0; i < skinned.Length && i < 6; i++)
            {
                report.AppendLine("   " + Describe(skinned[i], skinned[i].name));
            }

            var totalVerts = 0;
            var totalTris = 0;
            for (var i = 0; i < skinned.Length; i++)
            {
                if (skinned[i].sharedMesh == null)
                    continue;
                totalVerts += skinned[i].sharedMesh.vertexCount;
                totalTris += skinned[i].sharedMesh.triangles.Length / 3;
            }

            report.AppendLine("   TOTAL verts=" + totalVerts + " tris=" + totalTris
                              + " submeshes=" + skinned.Length);
        }

        return report.ToString();
    }

    private static string Describe(SkinnedMeshRenderer renderer, string label)
    {
        var mesh = renderer.sharedMesh;
        if (mesh == null)
            return label + ": no mesh";

        return label + ": verts=" + mesh.vertexCount
               + " tris=" + (mesh.triangles.Length / 3)
               + " subMeshes=" + mesh.subMeshCount
               + " bones=" + (renderer.bones != null ? renderer.bones.Length : 0);
    }
}
