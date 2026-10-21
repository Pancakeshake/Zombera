// ProbeSceneRoots.cs
// What is actually standing in the Clothes Fitting scene, and where?
//
// WHY THIS MATTERS. Four identical dressed females - same mesh, same slots, same jaw - render with a CLOSED
// mouth when built at the world origin and an OPEN one at x=42, and the two closed images show a different
// FACE (narrower, redder lips) from the open ones. Geometry cannot depend on where an object is, so the
// likely explanation is that the origin captures are not photographing my avatar at all: this scene already
// contains a UMA character, and an avatar built at (0,0,0) lands inside it, so the camera on "the Head bone"
// frames whichever head is nearest along the view ray.
//
// This lists every root object with its position and how many skinned renderers it owns, which identifies a
// pre-existing character immediately.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeSceneRoots.cs --entry ProbeSceneRoots.Run --project-path A:\Zombera

using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor;

public static class ProbeSceneRoots
{
    public static string Run()
    {
        var log = new StringBuilder("=== scene roots ===\n");
        var scene = SceneManager.GetActiveScene();
        log.AppendLine("scene: " + scene.name + "  path=" + scene.path + "  dirty=" + scene.isDirty);

        var roots = scene.GetRootGameObjects();
        for (var i = 0; i < roots.Length; i++)
        {
            var root = roots[i];
            var skinned = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var avatars = root.GetComponentsInChildren<UMA.CharacterSystem.DynamicCharacterAvatar>(true);

            log.AppendLine("  " + root.name.PadRight(34)
                           + " pos=" + root.transform.position.ToString("F1")
                           + " renderers=" + renderers.Length
                           + " skinned=" + skinned.Length
                           + " dca=" + avatars.Length);
        }

        return log.ToString();
    }
}
