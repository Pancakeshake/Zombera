// RESTORES the four Sink01 corner sockets to the values the USER set by hand.
//
// The previous run (FitSinkSocketsToBasin) was meant to trim the tap off the corners, and instead collapsed the
// rectangle to a 55 mm blob and overwrote the user's tuned positions. This puts them back verbatim.
//
// The user's numbers already answer the question: FrontRight X was pulled in from 0.3854 to 0.3154, which IS the
// tap being removed from the +X side. The tool had nothing to add and should have left the values alone.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class RestoreSinkSockets
{
    private const string Path = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Sink01 Variant.prefab";
    private const string OutFile = "artifacts/sink-corner-sockets.txt";

    public static string Run()
    {
        var report = new StringBuilder(2048);
        var contents = PrefabUtility.LoadPrefabContents(Path);
        if (contents == null) return "!! could not load " + Path;

        try
        {
            var root = contents.transform;

            // Exactly as the user had them.
            var restored = new (string Name, Vector3 Position)[]
            {
                ("SnapSocket_SinkFrontLeft", new Vector3(-0.3223f, 0.0084f, -0.2264f)),
                ("SnapSocket_SinkFrontRight", new Vector3(0.3154f, 0.0084f, -0.2264f)),
                ("SnapSocket_SinkBackLeft", new Vector3(-0.3223f, 0.0084f, 0.2264f)),
                ("SnapSocket_SinkBackRight", new Vector3(0.3154f, 0.0084f, 0.2164f)),
            };

            report.AppendLine("=== " + Path);
            report.AppendLine("RESTORED to the user's hand-set positions:");
            foreach (var (name, position) in restored)
            {
                var socket = root.Find(name);
                if (socket == null)
                {
                    report.AppendLine($"  !! missing {name}");
                    continue;
                }

                socket.localPosition = position;
                report.AppendLine($"  {name,-30} {position:F4}");
            }

            PrefabUtility.SaveAsPrefabAsset(contents, Path, out var ok);
            report.AppendLine();
            report.AppendLine($"saved={ok}");
            report.AppendLine();
            report.AppendLine("Rect: X [-0.3223, 0.3154] = 0.6377 wide, Z [-0.2264, 0.2264] = 0.4529 deep.");
            report.AppendLine("0.6377 against the cabinet cutout's 0.6311 — the basin rim is only 6.6 mm wider");
            report.AppendLine("than the hole, which is what a drop-in rim should look like. The tap was adding");
            report.AppendLine("the other 70 mm on +X and made the basin look far too big.");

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
