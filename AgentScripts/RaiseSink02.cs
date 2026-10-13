// Raises Sink02's four corner sockets by 0.01 in Y.
//
// The user checked the rendered scene and found Sink02 the only basin sitting wrong vertically, and that a 10 mm
// lift corrects it. Its rim plane was measured at y = 0.0079 where Sink03/Sink06 measured 0.0070-0.0075 and
// Sink01 at 0.0050, so its datum was on the high side of the set and the seat followed.
//
// Only Y changes. X and Z are left exactly as the depth pass left them, so this cannot undo the depth fix.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class RaiseSink02
{
    private const string Path = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Sink02 Variant.prefab";
    private const string OutFile = "artifacts/sink02-lift.txt";

    /// <summary>
    ///     Target Y for the corner sockets. The basin's original was 0.0079 and the user wanted the BASIN 10 mm
    ///     higher, so the SOCKET goes 10 mm LOWER: placement sets root = target - socketOffset, so a socket
    ///     raised by d lowers the piece by d. Raising the socket to 0.0179 dropped the basin from -8.8 mm to
    ///     -18.8 mm against the recess floor, which is that inversion observed.
    /// </summary>
    private const float SocketY = -0.0021f;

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
            report.AppendLine("=== Sink02 corner sockets, Y only");

            foreach (var name in Names)
            {
                var socket = contents.transform.Find(name);
                if (socket == null)
                {
                    report.AppendLine($"  !! {name} missing");
                    continue;
                }

                var before = socket.localPosition;
                socket.localPosition = new Vector3(before.x, SocketY, before.z);
                report.AppendLine($"  {name,-30} Y {before.y,8:F4} -> {SocketY:F4}   " +
                                  $"({(SocketY - before.y) * 1000f:+0.0;-0.0;0.0} mm socket, basin moves the " +
                                  $"other way)   (X {before.x:F4} Z {before.z:F4} unchanged)");
            }

            var centre = contents.transform.Find("SnapSocket_Sink");
            if (centre != null)
                report.AppendLine($"  centre SnapSocket_Sink Y {centre.localPosition.y:F4} — LEFT ALONE " +
                                  "(only the corner registration set was lifted)");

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
