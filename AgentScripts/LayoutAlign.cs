// Reports every piece's WORLD BOX inside each built layout, so an alignment fault can be seen as numbers rather
// than argued about from a render.
//
// WHAT TO LOOK FOR: at a corner, the return's outer face should be FLUSH with the run's outer face, and its back
// plane flush with the corner's end face. A return that is a few centimetres proud, or sunk, shows up here as two
// boxes that nearly line up and do not.
//
// Read-only. Writes artifacts/layout-align.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class LayoutAlign
{
    private const string RootName = "SocketTest_Layouts";

    public static string Run()
    {
        var root = GameObject.Find(RootName);
        if (root == null)
            return $"'{RootName}' is not in the open scene";

        var report = new StringBuilder(8192);
        report.AppendLine("LAYOUT ALIGNMENT — every piece's world box, per layout.");
        report.AppendLine("  flush means two adjacent faces share a coordinate; a near miss is the fault.");
        report.AppendLine();

        for (var i = 0; i < root.transform.childCount; i++)
        {
            var group = root.transform.GetChild(i);
            report.AppendLine($"=== {group.name}");

            var boxes = new List<Box>(8);
            for (var c = 0; c < group.childCount; c++)
            {
                var piece = group.GetChild(c);
                var box = World(piece);
                if (box.HasValue)
                    boxes.Add(new Box(piece.name, box.Value));
            }

            for (var b = 0; b < boxes.Count; b++)
            {
                var box = boxes[b];
                report.AppendLine($"    {box.Name,-40} X[{box.Bounds.min.x,7:F3},{box.Bounds.max.x,7:F3}]  " +
                                  $"Z[{box.Bounds.min.z,7:F3},{box.Bounds.max.z,7:F3}]");
            }

            Touching(boxes, report);
            report.AppendLine();
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/layout-align.txt", report.ToString());
        return "wrote artifacts/layout-align.txt";
    }

    /// <summary>For each pair that touches, whether their shared faces agree or merely nearly do.</summary>
    private static void Touching(List<Box> boxes, StringBuilder report)
    {
        for (var i = 0; i < boxes.Count; i++)
        for (var j = i + 1; j < boxes.Count; j++)
        {
            var a = boxes[i].Bounds;
            var b = boxes[j].Bounds;

            var overlapX = Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x);
            var overlapZ = Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z);

            // Adjacent along Z (side by side) or along X (end to end).
            var sideBySide = overlapX > 0.01f && Mathf.Abs(overlapZ) < 0.05f;
            var endToEnd = overlapZ > 0.01f && Mathf.Abs(overlapX) < 0.05f;

            if (!sideBySide && !endToEnd)
                continue;

            if (sideBySide)
            {
                var gap = a.min.z > b.max.z ? a.min.z - b.max.z : b.min.z - a.max.z;
                var flushLo = Mathf.Abs(a.min.x - b.min.x);
                var flushHi = Mathf.Abs(a.max.x - b.max.x);
                report.AppendLine($"    JOIN {Short(boxes[i].Name)} / {Short(boxes[j].Name)}:" +
                                  $" seated along Z, gap {gap * 1000f:F1} mm," +
                                  $" outer faces differ by {flushLo * 1000f:F1} / {flushHi * 1000f:F1} mm");
            }
            else
            {
                var gap = a.min.x > b.max.x ? a.min.x - b.max.x : b.min.x - a.max.x;
                var flushLo = Mathf.Abs(a.min.z - b.min.z);
                var flushHi = Mathf.Abs(a.max.z - b.max.z);
                report.AppendLine($"    JOIN {Short(boxes[i].Name)} / {Short(boxes[j].Name)}:" +
                                  $" seated along X, gap {gap * 1000f:F1} mm," +
                                  $" outer faces differ by {flushLo * 1000f:F1} / {flushHi * 1000f:F1} mm");
            }
        }
    }

    private static Bounds? World(Transform piece)
    {
        var renderers = piece.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return null;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return bounds;
    }

    private static string Short(string name)
    {
        var cut = name.IndexOf('_');
        return cut > 0 ? name.Substring(0, Mathf.Min(cut + 8, name.Length)) : name;
    }

    private readonly struct Box
    {
        public readonly string Name;
        public readonly Bounds Bounds;

        public Box(string name, Bounds bounds)
        {
            Name = name;
            Bounds = bounds;
        }
    }
}
