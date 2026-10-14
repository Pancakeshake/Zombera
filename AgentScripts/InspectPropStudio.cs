// Reports every bookcase in the open scene, where it sits, and whether its bounds intersect anything that is
// not part of itself — which is what "set into a wall" looks like from the data side.
//
// Read-only. Writes artifacts/prop-studio-bookcase.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class InspectPropStudio
{
    private const string Token = "Bookcase";

    public static string Run()
    {
        var scene = SceneManager.GetActiveScene();
        var report = new StringBuilder(8192);

        report.AppendLine($"scene: {scene.path}");
        report.AppendLine();

        var roots = scene.GetRootGameObjects();
        var found = new List<Transform>();
        foreach (var root in roots)
            Collect(root.transform, found);

        report.AppendLine($"bookcase-like objects: {found.Count}");
        report.AppendLine();

        foreach (var t in found)
            Describe(t, report);

        File.WriteAllText("artifacts/prop-studio-bookcase.txt", report.ToString());
        return report.ToString();
    }

    private static void Collect(Transform node, List<Transform> into)
    {
        if (node.name.IndexOf(Token, System.StringComparison.OrdinalIgnoreCase) >= 0)
            into.Add(node);

        for (var i = 0; i < node.childCount; i++)
            Collect(node.GetChild(i), into);
    }

    private static void Describe(Transform t, StringBuilder report)
    {
        report.AppendLine($"=== {t.name}   path: {Path(t)}");
        report.AppendLine($"    local {t.localPosition:F4}  world {t.position:F4}  " +
                          $"euler {t.localEulerAngles:F2}  lossyScale {t.lossyScale:F4}");

        if (!TryBounds(t.gameObject, out var bounds))
        {
            report.AppendLine("    no renderers");
            report.AppendLine();
            return;
        }

        report.AppendLine($"    bounds centre {bounds.center:F4}  size {bounds.size:F4}  " +
                          $"x[{bounds.min.x:F3},{bounds.max.x:F3}] y[{bounds.min.y:F3},{bounds.max.y:F3}] " +
                          $"z[{bounds.min.z:F3},{bounds.max.z:F3}]");

        // WHAT IT IS TOUCHING THAT IS NOT ITSELF. A prop seated correctly stands clear of the wall by
        // WallBackGap; one buried in it overlaps the wall's own bounds solidly.
        var hits = new List<string>(8);
        foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (renderer.transform.IsChildOf(t) || t.IsChildOf(renderer.transform))
                continue;

            if (!bounds.Intersects(renderer.bounds))
                continue;

            var overlap = Overlap(bounds, renderer.bounds);
            if (overlap < 0.02f)
                continue;

            hits.Add($"{renderer.name} ({overlap * 100f:F1} cm past the face)  path {Path(renderer.transform)}");

            if (hits.Count >= 8)
                break;
        }

        if (hits.Count == 0)
        {
            report.AppendLine("    touching nothing outside itself");
        }
        else
        {
            report.AppendLine($"    INTERSECTS {hits.Count} object(s):");
            foreach (var hit in hits)
                report.AppendLine($"      {hit}");
        }

        report.AppendLine();
    }

    /// <summary>How far the smaller box reaches past the nearer face of the larger, in metres.</summary>
    private static float Overlap(Bounds a, Bounds b)
    {
        var dx = Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x);
        var dy = Mathf.Min(a.max.y, b.max.y) - Mathf.Max(a.min.y, b.min.y);
        var dz = Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z);
        return Mathf.Min(dx, Mathf.Min(dy, dz));
    }

    private static string Path(Transform t)
    {
        var sb = new StringBuilder(96);
        var chain = new List<string>(8);

        for (var node = t; node != null; node = node.parent)
            chain.Add(node.name);

        for (var i = chain.Count - 1; i >= 0; i--)
        {
            sb.Append(chain[i]);
            if (i > 0)
                sb.Append(" / ");
        }

        return sb.ToString();
    }

    private static bool TryBounds(GameObject go, out Bounds bounds)
    {
        bounds = default;
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return false;

        bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return true;
    }
}
