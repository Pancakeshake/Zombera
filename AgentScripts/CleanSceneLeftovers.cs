// CleanSceneLeftovers.cs
// One-off cleanup of the leftovers found by ProbeSceneObjects in Clothes Fitting.
//
// Targets are named explicitly rather than matched by prefix, because the offending objects are named after the avatar or
// auto-named by Unity - `Dressed_FittedSlot`, `~IconSubject`, `New Game Object` - not after the temporary root that was
// supposed to own them. `FittingRig`, `UMA_GLIB` and the icon rigs are left alone: they are scene content.
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class CleanSceneLeftovers
{
    public static string Run()
    {
        var scene = SceneManager.GetActiveScene();
        var text = new StringBuilder();
        var removed = 0;

        var roots = scene.GetRootGameObjects();
        for (var i = 0; i < roots.Length; i++)
        {
            var root = roots[i];
            var name = root.name;

            var isLeftover =
                name == "Dressed_FittedSlot" ||
                name == "FittedSlotBones" ||
                name == "New Game Object";

            if (isLeftover)
            {
                text.AppendLine("remove root '" + name + "'");
                Object.DestroyImmediate(root);
                removed++;
                continue;
            }

            // The icon rigs are scene content; the subject avatar they hold is not.
            var subjects = FindDescendants(root.transform, "~IconSubject");
            for (var s = 0; s < subjects.Count; s++)
            {
                text.AppendLine("remove '" + root.name + "/.../~IconSubject'");
                Object.DestroyImmediate(subjects[s].gameObject);
                removed++;
            }
        }

        text.AppendLine("removed " + removed + " object(s)");

        var after = scene.GetRootGameObjects();
        text.AppendLine("root objects now: " + after.Length);
        for (var i = 0; i < after.Length; i++)
            text.AppendLine("  '" + after[i].name + "' children=" + after[i].transform.childCount);

        return text.ToString();
    }

    private static System.Collections.Generic.List<Transform> FindDescendants(Transform parent, string name)
    {
        var found = new System.Collections.Generic.List<Transform>();
        for (var i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i);
            if (child.name == name) found.Add(child);
            found.AddRange(FindDescendants(child, name));
        }

        return found;
    }
}
