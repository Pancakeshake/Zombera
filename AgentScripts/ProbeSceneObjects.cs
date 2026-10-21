// ProbeSceneObjects.cs
// Lists what is actually in the open scene, so scene hygiene is argued from the hierarchy rather than from object names
// that were assumed.
using System.Text;
using UMA.CharacterSystem;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ProbeSceneObjects
{
    public static string Run()
    {
        var scene = SceneManager.GetActiveScene();
        var text = new StringBuilder();
        text.AppendLine("scene: " + scene.name + " (" + scene.path + ")  dirty=" + scene.isDirty);

        var roots = scene.GetRootGameObjects();
        text.AppendLine("root objects: " + roots.Length);
        for (var i = 0; i < roots.Length; i++)
            text.AppendLine("  [" + i + "] '" + roots[i].name + "' active=" + roots[i].activeSelf +
                            " children=" + roots[i].transform.childCount);

        var avatars = Object.FindObjectsByType<DynamicCharacterAvatar>(FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        text.AppendLine("DynamicCharacterAvatar count: " + avatars.Length);
        for (var i = 0; i < avatars.Length; i++)
        {
            var avatar = avatars[i];
            var built = avatar.umaData != null;
            var verts = 0;
            if (built)
            {
                var renderers = avatar.umaData.GetRenderers();
                for (var r = 0; r < renderers.Length; r++)
                    if (renderers[r] != null && renderers[r].sharedMesh != null)
                        verts += renderers[r].sharedMesh.vertexCount;
            }

            text.AppendLine("  '" + Path(avatar.transform) + "' active=" + avatar.gameObject.activeSelf +
                            " umaData=" + (built ? "built" : "none") + " verts=" + verts);
        }

        return text.ToString();
    }

    private static string Path(Transform transform)
    {
        var chain = new StringBuilder(transform.name);
        var parent = transform.parent;
        while (parent != null)
        {
            chain.Insert(0, parent.name + "/");
            parent = parent.parent;
        }

        return chain.ToString();
    }
}
