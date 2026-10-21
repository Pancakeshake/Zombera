using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Reports which scenes are open and what their roots are - used when a world looks "missing".</summary>
public static class ReportScenes
{
    public static string Run()
    {
        var sb = new StringBuilder();
        sb.Append("sceneCount=").Append(SceneManager.sceneCount).Append('\n');

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            var roots = scene.GetRootGameObjects();
            sb.Append("scene[").Append(i).Append("] name=").Append(scene.name)
              .Append(" loaded=").Append(scene.isLoaded)
              .Append(" roots=").Append(roots.Length)
              .Append(" path=").Append(scene.path).Append('\n');

            var shown = 0;
            foreach (var r in roots)
            {
                if (shown >= 8) { sb.Append("    ...\n"); break; }
                sb.Append("    - ").Append(r.name)
                  .Append(" (children=").Append(r.transform.childCount).Append(")\n");
                shown++;
            }
        }

        var active = SceneManager.GetActiveScene();
        sb.Append("active=").Append(active.name).Append(" dirty=").Append(active.isDirty);
        return sb.ToString();
    }
}
