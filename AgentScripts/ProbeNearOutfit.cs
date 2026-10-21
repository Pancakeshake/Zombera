using System.Text;
using UnityEngine;
public static class ProbeNearOutfit
{
    public static string Run()
    {
        var report = new StringBuilder();
        var all = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var near = 0;
        for (var i = 0; i < all.Length; i++)
        {
            var p = all[i].transform.position;
            if (Mathf.Abs(p.x - 40f) > 6f) continue;
            near++;
            var root = all[i].transform.root;
            var skinned = all[i] as SkinnedMeshRenderer;
            report.AppendLine("  renderer on '" + all[i].name + "' root='" + root.name
                              + "' pos=" + p.ToString("F2")
                              + " verts=" + (skinned != null && skinned.sharedMesh != null ? skinned.sharedMesh.vertexCount : -1));
        }
        report.AppendLine("renderers near x=40: " + near + " of " + all.Length + " in scene");
        return report.ToString();
    }
}