// SceneState.cs — reports which scenes are open and what the active one holds, by NAME only (cheap).
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SceneState
{
    public static object Run()
    {
        var builder = new StringBuilder();

        builder.AppendLine("isPlaying=" + Application.isPlaying);
        builder.AppendLine("sceneCount=" + SceneManager.sceneCount);

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            builder.AppendLine("  scene[" + i + "] name='" + scene.name + "' loaded=" + scene.isLoaded +
                               " roots=" + scene.rootCount + " path='" + scene.path + "'");
        }

        var active = SceneManager.GetActiveScene();
        builder.AppendLine("active='" + active.name + "'");

        var roots = active.GetRootGameObjects();
        builder.AppendLine("active roots (" + roots.Length + "):");

        for (var i = 0; i < roots.Length; i++)
        {
            var root = roots[i];
            if (root == null) continue;

            var childCount = root.transform.childCount;
            builder.AppendLine("  '" + root.name + "' children=" + childCount);
        }

        return builder.ToString();
    }
}
