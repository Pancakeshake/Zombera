// Squares up Sink04's corner rectangle and brings its depth to the common value.
//
// TWO FAULTS, both found by reading the raw socket positions rather than the summary:
//
//   1. A TRAPEZOID. BackLeft Z was 0.18998197 and BackRight Z was 0.17998198 - the back-right corner sat 10 mm
//      forward of its partner, so the four sockets did not form a rectangle at all. A width/depth summary cannot
//      show this: both are computed from min/max, and a skewed corner hides inside the same bounding box. It is
//      also why fixing the WIDTH only moved the seat from 17.00 to 13.75 mm instead of to ~4 mm - the diagonal
//      was still carrying this.
//
//   2. DEPTH 0.3795 against cabinet gaps of 0.3832-0.3864.
//
// Fixed by setting all four to one clean rectangle: X from the existing left anchor, width 0.6311 (which already
// matches every other basin and cabinet), Z centred on the current mid, depth 0.3845 (the mean gap, the same
// value the other five basins now carry).
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class SquareUpSink04
{
    private const string Path = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Sink04 Variant.prefab";
    private const string OutFile = "artifacts/sink04-square.txt";

    private const float Width = 0.6311f;
    private const float Depth = 0.3845f;

    private static readonly string[] Names =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(2048);
        var contents = PrefabUtility.LoadPrefabContents(Path);
        if (contents == null) return "!! could not load " + Path;

        try
        {
            var left = float.MaxValue;
            var y = 0f;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;

            foreach (var name in Names)
            {
                var socket = contents.transform.Find(name);
                if (socket == null) return $"!! {name} missing";

                var p = socket.localPosition;
                left = Mathf.Min(left, p.x);
                y = p.y;
                minZ = Mathf.Min(minZ, p.z);
                maxZ = Mathf.Max(maxZ, p.z);
            }

            var right = left + Width;
            var centre = (minZ + maxZ) * 0.5f;
            var front = centre - Depth * 0.5f;
            var back = centre + Depth * 0.5f;

            report.AppendLine("=== Sink04 — squaring the four corner sockets");
            report.AppendLine($"  was: Z span {minZ:F4} .. {maxZ:F4}   (back pair disagreed by " +
                              $"{(Find(contents, "SnapSocket_SinkBackLeft") - Find(contents, "SnapSocket_SinkBackRight")) * 1000f:F1} mm)");
            report.AppendLine($"  now: X {left:F4} .. {right:F4} ({Width:F4})   " +
                              $"Z {front:F4} .. {back:F4} ({Depth:F4})");
            report.AppendLine();

            foreach (var name in Names)
            {
                var socket = contents.transform.Find(name);
                var before = socket.localPosition;
                var isFront = name.Contains("Front");
                var isLeft = name.Contains("Left");
                var x = isLeft ? left : right;
                var z = isFront ? front : back;

                socket.localPosition = new Vector3(x, y, z);
                report.AppendLine($"  {name,-30} ({before.x,8:F4}, {before.z,8:F4}) -> ({x:F4}, {z:F4})");
            }

            PrefabUtility.SaveAsPrefabAsset(contents, Path, out var ok);
            report.AppendLine();
            report.AppendLine($"saved={ok}");

            Directory.CreateDirectory("artifacts");
            File.WriteAllText(OutFile, report.ToString());
            return report.ToString();
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static float Find(GameObject contents, string name)
    {
        var socket = contents.transform.Find(name);
        return socket != null ? socket.localPosition.z : 0f;
    }
}
