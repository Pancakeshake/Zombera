using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
///     Reports the generated world's top-level structure: every root, its child count and its world bounds.
///     This is the census a spawn-region activation pass has to work against.
/// </summary>
public static class ReportWorldStructure
{
    private const int MaxRows = 40;

    public static string Run()
    {
        var scene = SceneManager.GetActiveScene();
        if (!scene.isLoaded) { return "active scene not loaded"; }

        var sb = new StringBuilder();
        sb.Append("activeScene=").Append(scene.name).Append('\n');

        var rows = 0;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (rows >= MaxRows) { sb.Append("...\n"); break; }
            rows++;

            var renderers = root.GetComponentsInChildren<Renderer>(true).Length;
            var terrains = root.GetComponentsInChildren<Terrain>(true).Length;
            sb.Append(root.name)
              .Append("  children=").Append(root.transform.childCount)
              .Append(" renderers=").Append(renderers);

            if (terrains > 0) { sb.Append(" terrains=").Append(terrains); }

            var bounds = ComputeBounds(root);
            if (bounds.HasValue)
            {
                var b = bounds.Value;
                sb.Append(" bounds=").Append(Fmt(b.min)).Append("..").Append(Fmt(b.max))
                  .Append(" size=").Append(Fmt(b.size));
            }
            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static Bounds? ComputeBounds(GameObject root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) { return null; }

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++) { bounds.Encapsulate(renderers[i].bounds); }
        return bounds;
    }

    private static string Fmt(Vector3 v) =>
        "(" + v.x.ToString("F0") + "," + v.y.ToString("F0") + "," + v.z.ToString("F0") + ")";
}
