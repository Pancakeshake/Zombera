// Brings the five over-deep basins' corner rectangles down to the corrected gap depth.
//
// WHY ONLY DEPTH. After the cabinet front edges were corrected, every cabinet gap measures 0.3832-0.3864 deep
// (a 3.2 mm spread) and 0.6311 wide on all seven. The widths already agree everywhere, so width needs nothing.
// The depths are the mismatch: Sink04 and Sink07 sit at 0.3795 and already match their cabinets to ~4 mm, while
// Sink01/02/03/05/06 run 0.4495-0.4995 and overhang by 65-113 mm.
//
// EACH BASIN KEEPS ITS OWN CENTRE. Only the half-depth around that centre changes, so a basin that was
// deliberately offset front-to-back stays where its author put it. X is untouched.
//
// SINK04 AND SINK07 ARE NOT TOUCHED - they already agree, and rewriting a correct value is how a working
// measurement gets destroyed.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class FixBasinSocketDepth
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/basin-depth-fix.txt";

    /// <summary>Mean of the seven corrected cabinet gaps: 0.3832, 0.3832, 0.3835, 0.3845, 0.3846, 0.3864, 0.3864.</summary>
    private const float GapDepth = 0.3845f;

    /// <summary>04 and 07 already match their cabinets and are left alone.</summary>
    private static readonly int[] ToFix = { 1, 2, 3, 5, 6 };

    private static readonly string[] Names =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(4096);
        var done = 0;

        foreach (var index in ToFix)
        {
            var path = $"{K}Sink{index:00} Variant.prefab";
            report.AppendLine($"=== Sink{index:00}");

            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null)
            {
                report.AppendLine("  !! could not load");
                report.AppendLine();
                continue;
            }

            try
            {
                var minZ = float.MaxValue;
                var maxZ = float.MinValue;
                foreach (var name in Names)
                {
                    var socket = contents.transform.Find(name);
                    if (socket == null) continue;
                    minZ = Mathf.Min(minZ, socket.localPosition.z);
                    maxZ = Mathf.Max(maxZ, socket.localPosition.z);
                }

                if (minZ > maxZ)
                {
                    report.AppendLine("  !! no corner sockets");
                    report.AppendLine();
                    continue;
                }

                var centre = (minZ + maxZ) * 0.5f;
                var front = centre - GapDepth * 0.5f;
                var back = centre + GapDepth * 0.5f;

                report.AppendLine($"  depth {maxZ - minZ:F4} -> {GapDepth:F4}   centre Z stays {centre:F4}");

                foreach (var name in Names)
                {
                    var socket = contents.transform.Find(name);
                    if (socket == null) continue;

                    var p = socket.localPosition;
                    var isFront = name.Contains("Front");
                    socket.localPosition = new Vector3(p.x, p.y, isFront ? front : back);
                    report.AppendLine($"    {name,-30} Z {p.z,8:F4} -> {(isFront ? front : back):F4}");
                }

                PrefabUtility.SaveAsPrefabAsset(contents, path, out _);
                done++;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }

            report.AppendLine();
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[FixBasinSocketDepth] {done} basins set to the common gap depth {GapDepth:F4}.\n" +
                         "Sink04 and Sink07 already matched and were not touched. X unchanged everywhere.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }
}
