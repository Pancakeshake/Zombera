// Widens Sink04's corner rectangle by 10 mm, which is the whole of its 17 mm seat error.
//
// Sink04 was the one basin whose sockets measured 0.6211 wide where every other basin and every cabinet is
// 0.6311 - exactly -10 mm. Because it seats on its FRONT-LEFT corner, a width shortfall there becomes a DIAGONAL
// error at the far corner: 10 mm of width reported as 17.0 mm of coincidence.
//
// THE LEFT EDGE IS THE ANCHOR and does not move, matching how every other basin was sized (left rim edge, running
// right for the hole width). Only the two RIGHT sockets shift, by +10 mm.
//
// Depth is left at 0.3795. It is 3.7 mm shallower than the cabinet gaps, which is under the 4 mm Sink07 carries
// and the user asked for the width fix; changing both at once would leave no way to tell which one worked.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class FixSink04Width
{
    private const string Path = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Sink04 Variant.prefab";
    private const string OutFile = "artifacts/sink04-width-fix.txt";

    /// <summary>The width every other basin and all seven cabinets share.</summary>
    private const float TargetWidth = 0.6311f;

    private static readonly string[] LeftNames =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkBackLeft",
    };

    private static readonly string[] RightNames =
    {
        "SnapSocket_SinkFrontRight", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(2048);
        var contents = PrefabUtility.LoadPrefabContents(Path);
        if (contents == null) return "!! could not load " + Path;

        try
        {
            var left = float.MaxValue;
            foreach (var name in LeftNames)
            {
                var socket = contents.transform.Find(name);
                if (socket == null) return $"!! {name} missing";
                left = Mathf.Min(left, socket.localPosition.x);
            }

            var right = left + TargetWidth;

            report.AppendLine("=== Sink04 corner sockets, X only");
            report.AppendLine($"  left edge (anchor) stays at X {left:F4}");
            report.AppendLine($"  right edge target = {left:F4} + {TargetWidth:F4} = {right:F4}");
            report.AppendLine();

            foreach (var name in RightNames)
            {
                var socket = contents.transform.Find(name);
                if (socket == null)
                {
                    report.AppendLine($"  !! {name} missing");
                    continue;
                }

                var before = socket.localPosition;
                socket.localPosition = new Vector3(right, before.y, before.z);
                report.AppendLine($"  {name,-30} X {before.x,8:F4} -> {right:F4}   " +
                                  $"({(right - before.x) * 1000f:+0.0;-0.0;0.0} mm)   " +
                                  $"(Y {before.y:F4} Z {before.z:F4} unchanged)");
            }

            foreach (var name in LeftNames)
            {
                var socket = contents.transform.Find(name);
                if (socket != null)
                    report.AppendLine($"  {name,-30} X {socket.localPosition.x:F4} unchanged");
            }

            PrefabUtility.SaveAsPrefabAsset(contents, Path, out var ok);
            report.AppendLine();
            report.AppendLine($"saved={ok}   width now {TargetWidth:F4}");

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
