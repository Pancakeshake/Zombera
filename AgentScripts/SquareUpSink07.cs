// Sets Sink07's corner rectangle to the common width and depth, the last item on the list.
//
// Sink07 was 0.6311 x 0.3795 - the width already matched every other basin and all seven cabinets, and only the
// depth was 3.7 mm shy of G_Sink's 0.3835. It was left alone through the depth pass because it sat in the pair
// that already agreed; with the other six squared up it became the sole remaining mismatch at 4.0059 mm.
//
// Squared the same way as Sink04: X from the existing left anchor, Z centred on the current mid, both set to the
// common 0.6311 x 0.3845. Squaring rather than nudging one edge guards against the trapezoid that hid inside
// Sink04's bounds - a width/depth summary cannot see a skewed corner.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class SquareUpSink07
{
    private const string Path = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Sink07 Variant.prefab";
    private const string OutFile = "artifacts/sink07-square.txt";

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

            report.AppendLine("=== Sink07 — squaring the four corner sockets");
            report.AppendLine($"  was: X width {Width:F4}  Z span {minZ:F4} .. {maxZ:F4} " +
                              $"({maxZ - minZ:F4} deep)");
            report.AppendLine($"  now: X {left:F4} .. {right:F4} ({Width:F4})   " +
                              $"Z {front:F4} .. {back:F4} ({Depth:F4})");
            report.AppendLine();

            foreach (var name in Names)
            {
                var socket = contents.transform.Find(name);
                var before = socket.localPosition;
                var x = name.Contains("Left") ? left : right;
                var z = name.Contains("Front") ? front : back;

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
}
