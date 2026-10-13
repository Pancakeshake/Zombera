using System.Text;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Lists every open scene with its root objects, so a render that shows the wrong room can be explained.</summary>
public static class ListOpenScenes
{
    public static string Run()
    {
        var sb = new StringBuilder(1024);
        var count = SceneManager.sceneCount;

        sb.AppendLine($"sceneCount={count} active={SceneManager.GetActiveScene().name}");

        for (var i = 0; i < count; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            sb.AppendLine($"  [{i}] '{scene.name}' path='{scene.path}' loaded={scene.isLoaded} " +
                          $"roots={scene.rootCount}");

            foreach (var root in scene.GetRootGameObjects())
                sb.AppendLine($"        - {root.name}  active={root.activeSelf}");
        }

        return sb.ToString();
    }
}
