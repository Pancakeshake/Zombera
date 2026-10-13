// Compares the BASIN corner-socket rectangle against the CABINET gap-socket rectangle, socket values only.
//
// Reads the four corner sockets from each prefab and prints the rectangle each set defines, then the difference
// for a matched pair. No mesh work and no seating: this answers "do the sockets agree?" directly, rather than
// inferring it from a placement result where several errors can cancel.
//
// X and Z are reported separately because they fail differently. A difference in Z means the basin's landing
// rectangle is a different DEPTH from the gap, which is a shape disagreement; a difference in X is width.
//
// Read-only. Writes artifacts/sink-socket-match.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class CompareSinkSockets
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/sink-socket-match.txt";

    private static readonly string[] Families = { "A", "B", "C", "D", "E", "F", "G" };

    private static readonly string[] Names =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(8192);

        report.AppendLine("══ CABINET gap-socket rectangles ══");
        report.AppendLine("  cab     X width   Z depth    centreX   centreZ   y");
        var cabinet = new Rect7[Families.Length];
        for (var i = 0; i < Families.Length; i++)
        {
            cabinet[i] = Read($"{K}CabinetBase_{Families[i]}_Sink Variant.prefab", Families[i], report);
        }

        report.AppendLine();
        report.AppendLine("══ BASIN corner-socket rectangles ══");
        report.AppendLine("  basin   X width   Z depth    centreX   centreZ   y");
        var basin = new Rect7[7];
        for (var i = 0; i < 7; i++)
        {
            basin[i] = Read($"{K}Sink{i + 1:00} Variant.prefab", $"Sink{i + 1:00}", report);
        }

        report.AppendLine();
        report.AppendLine("══ DIFFERENCE (basin - cabinet), paired by index ══");
        report.AppendLine("  pair        dX (mm)     dZ (mm)     verdict");
        for (var i = 0; i < Families.Length; i++)
        {
            if (!cabinet[i].Found || !basin[i].Found)
            {
                report.AppendLine($"  {Families[i]}/{i + 1:00}       --          --        missing sockets");
                continue;
            }

            var dx = (basin[i].WidthX - cabinet[i].WidthX) * 1000f;
            var dz = (basin[i].DepthZ - cabinet[i].DepthZ) * 1000f;
            var verdict = Mathf.Abs(dx) < 2f && Mathf.Abs(dz) < 2f
                ? "match"
                : Mathf.Abs(dz) > Mathf.Abs(dx) ? "DEPTH disagrees" : "WIDTH disagrees";

            report.AppendLine($"  {Families[i]}/{i + 1:00}   {dx,9:F1}   {dz,9:F1}     {verdict}");
        }

        report.AppendLine();
        report.AppendLine("A NEGATIVE dZ means the basin's landing rectangle is SHALLOWER than the gap it must");
        report.AppendLine("cover. If it is shallower than the gap, the rim cannot reach both edges and the basin");
        report.AppendLine("falls through — that is a shape disagreement no socket placement can fix.");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private struct Rect7
    {
        public bool Found;
        public float WidthX, DepthZ, CentreX, CentreZ, Y;
    }

    private static Rect7 Read(string path, string label, StringBuilder report)
    {
        var result = new Rect7();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            report.AppendLine($"  {label,-7} !! not found");
            return result;
        }

        var minX = float.MaxValue;
        var maxX = float.MinValue;
        var minZ = float.MaxValue;
        var maxZ = float.MinValue;
        var y = 0f;
        var found = 0;

        foreach (var name in Names)
        {
            var socket = prefab.transform.Find(name);
            if (socket == null) continue;

            var p = socket.localPosition;
            minX = Mathf.Min(minX, p.x);
            maxX = Mathf.Max(maxX, p.x);
            minZ = Mathf.Min(minZ, p.z);
            maxZ = Mathf.Max(maxZ, p.z);
            y = p.y;
            found++;
        }

        if (found < 4)
        {
            report.AppendLine($"  {label,-7} !! only {found} of 4 corner sockets");
            return result;
        }

        result.Found = true;
        result.WidthX = maxX - minX;
        result.DepthZ = maxZ - minZ;
        result.CentreX = (minX + maxX) * 0.5f;
        result.CentreZ = (minZ + maxZ) * 0.5f;
        result.Y = y;

        report.AppendLine($"  {label,-7} {result.WidthX,8:F4}  {result.DepthZ,8:F4}  " +
                          $"{result.CentreX,8:F4}  {result.CentreZ,8:F4}  {y,8:F4}");
        return result;
    }
}
