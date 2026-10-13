using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Prints every palette's validation problems, which <c>Place</c> treats as fatal.
/// </summary>
/// <remarks>
///     <c>RoomPropPlacementTool.Place</c> calls <c>ValidateAndLog</c> and refuses the room outright when it
///     returns false — so a palette with ONE problem entry dresses nothing at all, and the symptom is a room
///     that looks like it has no palette. A measured palette has hundreds of entries and the measurer cannot
///     know which of them an author would accept, so this is where that shows up.
/// </remarks>
public static class ProbePaletteValidation
{
    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var guids = AssetDatabase.FindAssets("t:RoomPropPalette");

        foreach (var guid in guids)
        {
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
                AssetDatabase.GUIDToAssetPath(guid));

            if (palette == null)
                continue;

            var problems = palette.Validate();
            var usable = 0;
            foreach (var e in palette.entries)
                if (e.IsUsable)
                    usable++;

            sb.AppendLine($"{palette.name}: {palette.entries.Count} entr(ies), {usable} usable, " +
                          $"{problems.Count} problem(s)");

            for (var i = 0; i < problems.Count && i < 6; i++)
                sb.AppendLine($"    {problems[i]}");

            if (problems.Count > 6)
                sb.AppendLine($"    ... and {problems.Count - 6} more");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
