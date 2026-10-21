// ProbeVariantRoots.cs
// Report whether the generated preview avatars still have renderers AFTER the build call has returned.
//
// WHY. UMA's deferred build (`InternalGenerateSingleUMA` on EditorApplication.delayCall) runs after a tool
// call finishes, starts by destroying the generated mesh, and can throw before rebuilding - so an avatar
// that photographed perfectly inside its build call can be empty a second later. This probe is what tells
// "the build worked" apart from "the build survived".
//
// Run:
//   unity command run_script --file AgentScripts/ProbeVariantRoots.cs --entry ProbeVariantRoots.Run --project-path A:\Zombera

using System.Text;
using UnityEngine;

public static class ProbeVariantRoots
{
    private static readonly string[] Roots =
    {
        "~BackpackVariants", "~FullOutfit", "~GarmentLineup", "~AllClothing"
    };

    public static string Run()
    {
        var report = new StringBuilder();
        for (var n = 0; n < Roots.Length; n++)
        {
            var root = GameObject.Find(Roots[n]);
            if (root == null)
            {
                report.AppendLine(Roots[n] + ": NOT IN SCENE");
                continue;
            }

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var verts = 0;
            for (var i = 0; i < renderers.Length; i++)
            {
                var skinned = renderers[i] as SkinnedMeshRenderer;
                if (skinned != null && skinned.sharedMesh != null)
                    verts += skinned.sharedMesh.vertexCount;
            }

            report.AppendLine(Roots[n] + ": children=" + root.transform.childCount
                              + " renderers=" + renderers.Length + " verts=" + verts);
        }

        return report.ToString();
    }
}
