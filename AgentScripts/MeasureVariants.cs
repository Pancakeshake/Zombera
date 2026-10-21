// Measure several imported nurse variants in Unity and report which one is correctly sized.
//
// The placed model measured 100x too large (node localScale 100 on both Armature and mesh). The cause is
// in how Blender's FBX exporter writes the armature node, not in the file's global settings - those read
// identically to the working original. Rather than keep reverse-engineering the exporter, this measures
// each candidate in the engine that actually consumes it.
//
// Run:
//   unity command run_script --file AgentScripts/MeasureVariants.cs --entry MeasureVariants.Run --project-path A:\Zombera
using System.Text;
using UnityEditor;
using UnityEngine;

internal static class MeasureVariants
{
    private static readonly string[] Paths =
    {
        "Assets/00_Inbox/Models/_TestNurse_gs1.fbx",
        "Assets/00_Inbox/Models/_TestNurse_gs001.fbx",
        "Assets/00_Inbox/Models/Nurse_Retopo.fbx",
        "Assets/01_Game/04_Zombies/Assets/Nurse/Nurse_Zombie.fbx",
    };

    public static string Run()
    {
        var sb = new StringBuilder();
        foreach (var path in Paths)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null)
            {
                sb.AppendLine(System.IO.Path.GetFileName(path) + " : NOT IMPORTED");
                continue;
            }

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var worldSize = renderers.Length > 0 ? renderers[0].bounds.size : Vector3.zero;

            var arm = root.GetComponentInChildren<Transform>(true);
            var armScale = Vector3.one;
            var skin = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var meshScale = Vector3.one;
            if (skin != null)
            {
                meshScale = skin.transform.localScale;
                var t = skin.rootBone != null ? skin.rootBone : skin.transform;
                while (t != null && t != root.transform)
                {
                    if (t.name == "Armature") { armScale = t.localScale; break; }
                    t = t.parent;
                }
            }

            var height = Mathf.Max(worldSize.x, Mathf.Max(worldSize.y, worldSize.z));
            var axis = worldSize.y >= worldSize.x && worldSize.y >= worldSize.z ? "Y"
                     : worldSize.x >= worldSize.z ? "X" : "Z";
            var verdict = height > 1.0f && height < 3.0f && axis == "Y" ? "OK"
                        : (height >= 30f ? "100x TOO BIG" : "WRONG");

            sb.AppendLine(string.Format(
                "{0,-24} worldSize={1,-26} height={2,8:F3} axis={3} armScale={4,-22} meshScale={5,-22} -> {6}",
                System.IO.Path.GetFileNameWithoutExtension(path),
                worldSize.ToString("F3"), height, axis,
                armScale.ToString("F3"), meshScale.ToString("F3"), verdict));
            _ = arm;
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
