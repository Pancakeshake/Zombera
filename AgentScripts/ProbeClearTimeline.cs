// ProbeClearTimeline.cs
// Reports what timeline objects are in the open scene, clears every one of them, and reports again. Used to prove the
// duplicate rows are gone rather than assuming the prefix match caught them.
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeClearTimeline
{
    public static string Run()
    {
        var text = new StringBuilder();
        text.AppendLine("before: " + Describe());

        var removed = UmaFitTimelineScene.Clear();
        text.AppendLine("Clear() removed " + removed + " transform(s)");
        text.AppendLine("after : " + Describe());

        return text.ToString();
    }

    private static string Describe()
    {
        var scene = SceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects();
        var counts = new StringBuilder();
        var timelines = 0;

        for (var i = 0; i < roots.Length; i++)
        {
            if (roots[i] == null || !roots[i].name.StartsWith("~UmaFitTimeline", System.StringComparison.Ordinal))
                continue;

            timelines++;
            counts.Append("  '").Append(roots[i].name).Append("' children=")
                .Append(roots[i].transform.childCount).AppendLine();
        }

        return timelines + " timeline root(s); scene roots=" + roots.Length + "\n" + counts;
    }
}
