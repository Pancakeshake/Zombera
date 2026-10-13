// Corrects the five sink cabinets whose gap front edge was mis-detected.
//
// THE USER HAND-CORRECTED CabinetBase_A_Sink AND THAT IS THE REFERENCE. My height-map detector read a recess at
// Z ~ -0.05 on cabinets B-F and called it the gap's front edge, giving depths of 0.4926-0.5064. The user moved
// A's front sockets BACK by 120 mm, to Z = +0.0668, which produces a depth of 0.3864 - and that matches
// CabinetBase_G_Sink's independently measured +0.0694 / 0.3835. So G was right and the other five were wrong:
// the "134 mm spread" across the seven was my detector catching a spurious recess at the front of those
// carcasses, not a real difference in the holes.
//
// Only the FRONT edge is touched. Each cabinet keeps its own back edge (0.4500-0.4532, a 3.2 mm spread that is
// within measurement noise) and G is left exactly as it is, because it already agrees.
//
// A is not touched either - it carries the user's own values.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class FixSinkCabinetFrontEdge
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/sink-cabinet-front-fix.txt";

    /// <summary>The user's corrected front edge on CabinetBase_A_Sink.</summary>
    private const float FrontZ = 0.0668f;

    /// <summary>A is the reference and G already agrees, so neither is rewritten.</summary>
    private static readonly string[] ToFix = { "B", "C", "D", "E", "F" };

    private static readonly string[] FrontNames =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(4096);
        var fixedCount = 0;

        foreach (var family in ToFix)
        {
            var path = $"{K}CabinetBase_{family}_Sink Variant.prefab";
            report.AppendLine("=== CabinetBase_" + family + "_Sink");

            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null)
            {
                report.AppendLine("  !! could not load");
                continue;
            }

            try
            {
                foreach (var name in FrontNames)
                {
                    var socket = contents.transform.Find(name);
                    if (socket == null)
                    {
                        report.AppendLine($"  !! {name} missing");
                        continue;
                    }

                    var before = socket.localPosition;
                    socket.localPosition = new Vector3(before.x, before.y, FrontZ);
                    report.AppendLine($"  {name,-30} Z {before.z,8:F4} -> {FrontZ:F4}  " +
                                      $"({(FrontZ - before.z) * 1000f:+0.0;-0.0;0.0} mm)");
                }

                var back = contents.transform.Find("SnapSocket_SinkBackLeft");
                if (back != null)
                    report.AppendLine($"  back edge stays at Z {back.localPosition.z:F4}  ->  depth " +
                                      $"{back.localPosition.z - FrontZ:F4}");

                PrefabUtility.SaveAsPrefabAsset(contents, path, out _);
                fixedCount++;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }

            report.AppendLine();
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[FixSinkCabinetFrontEdge] {fixedCount} cabinets corrected to the user's front edge " +
                         $"Z={FrontZ:F4}.\nA (user's reference) and G (already agreeing) were not touched.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }
}
