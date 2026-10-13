using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Measures a props folder with the palette's own measurement pass and reports what it derived, so a
///     palette can be seeded from measured numbers rather than hand-typed ones.
/// </summary>
public static class MeasureFolder
{
    public static string Run()
    {
        const string folder = "Assets/02_Shared/Prefabs/Props/Bathroom";
        var problems = new List<string>(16);
        var entries = RoomPropMeasure.MeasureFolders(new[] { folder }, null, problems);

        var sb = new StringBuilder(4096);
        sb.AppendLine($"=== {folder} ===");
        sb.AppendLine($"{entries.Count} prop(s) measured, {problems.Count} note(s)");
        sb.AppendLine();
        sb.AppendLine("name                 role        run   prot  behind below  wallBack mntH");

        foreach (var e in entries)
            sb.AppendLine($"{e.prefabName,-20} {e.role,-11} {e.run,5:F2} {e.protrusion,5:F2} " +
                          $"{e.behindPivot,6:F2} {e.belowPivot,5:F2}  {e.wallBacked,-8} {e.mountHeight:F2}");

        sb.AppendLine();
        sb.AppendLine("=== notes ===");
        foreach (var p in problems)
            sb.AppendLine("  " + p);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
