using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Prints the depth arithmetic the placer will use for each palette module, per wall orientation.
///     Lets the seating rule be checked directly instead of inferred from where props land.
/// </summary>
public static class DiagDepthRule
{
    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/RoomPropPalette_Bathroom.asset";

    public static string Run()
    {
        var sb = new StringBuilder(2048);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset");
        if (palette == null)
            return "no palette";

        sb.AppendLine("module                 wallBack  | alongX (depth on Z): depthMin  depthMax  span  offWall " +
                      "| alongZ (depth on X): depthMin  depthMax  span  offWall");

        foreach (var m in palette.BuildModules())
        {
            var wall = m.WallBacked ? "yes" : "no ";
            sb.AppendLine($"{m.Prefab,-22} {wall,-8} | " +
                          $"ax: {m.DepthMin(true),7:F3} {m.DepthMax(true),7:F3} " +
                          $"{m.ProtrusionOn(true),6:F3} {OffWall(m, true),7:F3} | " +
                          $"az: {m.DepthMin(false),7:F3} {m.DepthMax(false),7:F3} " +
                          $"{m.ProtrusionOn(false),6:F3} {OffWall(m, false),7:F3}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>Mirrors the placer's offWall choice so the two cannot be read differently.</summary>
    private static float OffWall(RoomPropModule m, bool alongX)
    {
        if (m.IsWallMounted)
            return 0.02f;
        if (m.WallBacked)
            return m.BehindPivotOn(alongX) + 0.02f;
        return m.ProtrusionOn(alongX) * 0.5f - m.DepthMin(alongX) * 0.5f + 0.05f;
    }
}
