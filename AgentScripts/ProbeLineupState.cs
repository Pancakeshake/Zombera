// ProbeLineupState.cs
// Report what the garment lineup in Clothes Fitting actually contains right now.
//
// WHY. "Nothing equipped" can mean four different things and they need different fixes: the root group is
// gone, the avatars exist but have no renderer because UMA never generated them, the renderers exist but
// carry a bare-body mesh, or the meshes are there and it is a lighting/camera problem. Guessing between
// those has already cost this session time, so this reports the facts per child.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeLineupState.cs --entry ProbeLineupState.Run --project-path A:\Zombera

using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ProbeLineupState
{
    private static readonly string[] Roots = { "~GarmentLineup", "~FullOutfit" };

    public static string Run()
    {
        var report = new StringBuilder();
        report.AppendLine("scene=" + SceneManager.GetActiveScene().name
                          + " dirty=" + SceneManager.GetActiveScene().isDirty);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        report.AppendLine("generator=" + (generator != null));

        for (var r = 0; r < Roots.Length; r++)
        {
            var root = GameObject.Find(Roots[r]);
            if (root == null)
            {
                report.AppendLine(Roots[r] + ": NOT IN SCENE");
                continue;
            }

            var children = root.transform.childCount;
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var skinned = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var vertices = 0;
            for (var i = 0; i < skinned.Length; i++)
            {
                if (skinned[i].sharedMesh != null)
                    vertices += skinned[i].sharedMesh.vertexCount;
            }

            report.AppendLine(Roots[r] + ": children=" + children
                              + " renderers=" + renderers.Length
                              + " skinned=" + skinned.Length
                              + " verts=" + vertices);

            for (var c = 0; c < root.transform.childCount; c++)
            {
                var child = root.transform.GetChild(c);
                var childRenderers = child.GetComponentsInChildren<Renderer>(true).Length;
                var childVerts = 0;
                var childSkinned = child.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (var i = 0; i < childSkinned.Length; i++)
                {
                    if (childSkinned[i].sharedMesh != null)
                        childVerts += childSkinned[i].sharedMesh.vertexCount;
                }

                var avatar = child.GetComponentInChildren<DynamicCharacterAvatar>(true);
                var equipped = avatar != null ? " wardrobeSet=" + DescribeWardrobe(avatar) : "";

                report.AppendLine("   " + child.name
                                  + " active=" + child.gameObject.activeInHierarchy
                                  + " renderers=" + childRenderers
                                  + " verts=" + childVerts
                                  + equipped);
            }
        }

        return report.ToString();
    }

    private static string DescribeWardrobe(DynamicCharacterAvatar avatar)
    {
        var data = avatar.umaData;
        if (data == null)
            return "<umaData null>";

        var recipe = data.umaRecipe;
        if (recipe == null || recipe.slotDataList == null)
            return "<no recipe>";

        var slots = 0;
        for (var i = 0; i < recipe.slotDataList.Length; i++)
        {
            if (recipe.slotDataList[i] != null)
                slots++;
        }

        return slots.ToString();
    }
}
