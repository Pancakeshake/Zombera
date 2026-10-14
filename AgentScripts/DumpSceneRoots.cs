// Dumps EVERY root object of the active scene with its position, so the piles the user stacked can be read off
// the arrangement instead of guessed at.
//
// WHY UNFILTERED. The first pass here filtered roots by words like "armchair" and "ottoman" and found none, which
// was the filter answering the wrong question: the piles are the PARENT objects, and their names are whatever the
// user typed — not necessarily the family word. Position is the giveaway, because a stack is objects sharing an
// XZ and climbing in Y.
//
// Read-only. Writes artifacts/livingroom-piles.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class DumpSceneRoots
{
    public static string Run()
    {
        var scene = SceneManager.GetActiveScene();
        var sb = new StringBuilder(16384);
        var roots = scene.GetRootGameObjects();

        sb.AppendLine($"scene '{scene.name}' roots={roots.Length}");
        sb.AppendLine();

        for (var i = 0; i < roots.Length; i++)
        {
            var root = roots[i];
            var at = root.transform.position;
            sb.AppendLine($"[{i,2}] '{root.name}'  x={at.x:F3} y={at.y:F3} z={at.z:F3}  " +
                          $"children={root.transform.childCount}");

            for (var c = 0; c < root.transform.childCount; c++)
            {
                var child = root.transform.GetChild(c);
                var childAt = child.position;
                sb.AppendLine($"        - '{child.name}'  x={childAt.x:F3} y={childAt.y:F3} z={childAt.z:F3}");
            }
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/livingroom-piles.txt", sb.ToString());
        return $"wrote artifacts/livingroom-piles.txt ({sb.Length} chars, {roots.Length} roots)";
    }
}
