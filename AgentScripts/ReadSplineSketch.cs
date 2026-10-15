// Reads the hand-placed spline(s) in the open scene — the sketch of where a kitchen run would make sense —
// alongside what the placer actually produced, so the two can be compared as numbers.
//
// Read-only. Writes artifacts/spline-vs-kitchen.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

public static class ReadSplineSketch
{
    public static string Run()
    {
        var report = new StringBuilder(8192);
        var scene = SceneManager.GetActiveScene();
        report.AppendLine($"scene: {scene.path}");
        report.AppendLine();

        var containers = Object.FindObjectsByType<SplineContainer>(FindObjectsSortMode.None);
        report.AppendLine($"SplineContainers in scene: {containers.Length}");

        foreach (var container in containers)
        {
            report.AppendLine();
            report.AppendLine($"=== {container.name}   path {Path(container.transform)}");
            report.AppendLine($"    world origin {container.transform.position:F3}  " +
                              $"lossyScale {container.transform.lossyScale:F3}");

            for (var s = 0; s < container.Splines.Count; s++)
            {
                var spline = container.Splines[s];
                report.AppendLine($"    --- spline {s}: {spline.Count} knot(s), closed {spline.Closed}");

                for (var k = 0; k < spline.Count; k++)
                {
                    var knot = spline[k];

                    // LOCAL, so the shape reads the same whichever transform it hangs under, and WORLD so it can
                    // be compared against the placements without the reader doing the transform in their head.
                    var world = container.transform.TransformPoint((Vector3)knot.Position);
                    report.AppendLine($"        knot {k,-3} local {knot.Position:F3}   world {world:F3}");
                }
            }
        }

        report.AppendLine();
        report.AppendLine("=== KITCHEN, as placed");
        AppendKitchen(scene, report);

        File.WriteAllText("artifacts/spline-vs-kitchen.txt", report.ToString());
        return report.ToString();
    }

    private static void AppendKitchen(Scene scene, StringBuilder report)
    {
        Transform kitchen = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            kitchen = FindFolder(root.transform, "Kitchen");
            if (kitchen != null)
                break;
        }

        if (kitchen == null)
        {
            report.AppendLine("    no Kitchen room folder in the scene");
            return;
        }

        report.AppendLine($"    folder {Path(kitchen)}   world {kitchen.position:F3}   " +
                          $"children {kitchen.childCount}");

        for (var i = 0; i < kitchen.childCount; i++)
        {
            var child = kitchen.GetChild(i);
            var world = child.position;
            var local = kitchen.InverseTransformPoint(world);
            var yaw = child.localEulerAngles.y;

            report.AppendLine($"      {child.name,-44} local {local:F3}  yaw {yaw:F1}");
        }
    }

    private static Transform FindFolder(Transform node, string name)
    {
        if (node.name == name)
            return node;

        for (var i = 0; i < node.childCount; i++)
        {
            var hit = FindFolder(node.GetChild(i), name);
            if (hit != null)
                return hit;
        }

        return null;
    }

    private static string Path(Transform t)
    {
        var chain = new List<string>(8);
        for (var node = t; node != null; node = node.parent)
            chain.Add(node.name);

        var sb = new StringBuilder(96);
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            sb.Append(chain[i]);
            if (i > 0)
                sb.Append(" / ");
        }

        return sb.ToString();
    }
}
