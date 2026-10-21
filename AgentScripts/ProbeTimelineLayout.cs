// ProbeTimelineLayout.cs
// Lists every timeline root, its position, and each holder's name and position, so "doubled around 7" can be checked
// against the hierarchy instead of against a screenshot.
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ProbeTimelineLayout
{
    public static string Run()
    {
        var scene = SceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects();
        var text = new StringBuilder();
        text.AppendLine("scene '" + scene.name + "' roots=" + roots.Length);

        for (var i = 0; i < roots.Length; i++)
        {
            var root = roots[i];
            if (root == null) continue;

            var isTimeline = root.name.StartsWith("~UmaFitTimeline", System.StringComparison.Ordinal);
            text.AppendLine("[" + i + "] '" + root.name + "' pos=" + P(root.transform.position) +
                            (isTimeline ? "  <-- timeline" : ""));

            if (!isTimeline) continue;

            for (var c = 0; c < root.transform.childCount; c++)
            {
                var child = root.transform.GetChild(c);
                text.AppendLine("     " + c.ToString("00") + " '" + child.name + "' world=" + P(child.position));
            }
        }

        return text.ToString();
    }

    private static string P(Vector3 p) =>
        "(" + p.x.ToString("F2") + ", " + p.y.ToString("F2") + ", " + p.z.ToString("F2") + ")";
}
