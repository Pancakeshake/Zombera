// Dumps the four corner sockets of every sink cabinet, position by position, so the ONE the user hand-corrected
// can be read directly and the difference against the rest derived from it rather than guessed at.
//
// Read-only. Writes artifacts/sink-cabinet-sockets.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class DumpSinkSockets
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/sink-cabinet-sockets.txt";

    private static readonly string[] Families = { "A", "B", "C", "D", "E", "F", "G" };

    private static readonly string[] Names =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(8192);

        foreach (var family in Families)
        {
            var path = $"{K}CabinetBase_{family}_Sink Variant.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            report.AppendLine($"=== CabinetBase_{family}_Sink");

            if (prefab == null)
            {
                report.AppendLine("  !! not found");
                report.AppendLine();
                continue;
            }

            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;

            foreach (var name in Names)
            {
                var socket = prefab.transform.Find(name);
                if (socket == null)
                {
                    report.AppendLine($"  {name,-30} MISSING");
                    continue;
                }

                var p = socket.localPosition;
                report.AppendLine($"  {name,-30} {p.x,9:F4} {p.y,9:F4} {p.z,9:F4}");
                minX = Mathf.Min(minX, p.x);
                maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.z);
                maxZ = Mathf.Max(maxZ, p.z);
            }

            if (minX > maxX)
            {
                report.AppendLine();
                continue;
            }

            report.AppendLine($"  -> width X {maxX - minX:F4}   depth Z {maxZ - minZ:F4}   " +
                              $"centre ({((minX + maxX) * 0.5f):F4}, {((minZ + maxZ) * 0.5f):F4})");
            report.AppendLine();
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }
}
