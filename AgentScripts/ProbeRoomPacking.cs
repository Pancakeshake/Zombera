using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Packs every room of the staged building and prints how many props each one gets — or why it got none.
/// </summary>
/// <remarks>
///     A ROOM THE PLACER DECLINES IS LEFT COMPLETELY BARE, by design: a bathroom with a bath and no toilet reads
///     as broken, so a partial set is worse than an empty room. The consequence is that a required role which
///     does not fit makes a room look like it has no palette at all, and the two are indistinguishable from the
///     scene. This says which it is, per room, and it is pure geometry — nothing is instantiated.
/// </remarks>
public static class ProbeRoomPacking
{
    public static string Run()
    {
        if (!PropStudioScene.IsOpen)
            return "REFUSED: the active scene is not Prop Studio; nothing was touched";

        GameObject staged = null;
        foreach (var candidate in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (candidate != null && candidate.name.EndsWith("_Stage", System.StringComparison.Ordinal))
            {
                staged = candidate;
                break;
            }
        }

        if (staged == null)
            return "no staged building ('*_Stage') in Prop Studio";

        var session = RoomPropPlacementTool.Adopt(staged, RoomPropPlacementTool.DefaultCellSize);
        var sb = new StringBuilder(3072);
        sb.AppendLine($"PACKING every room of '{staged.name}'");
        sb.AppendLine("room                     size (m)   palette                  placed   note");

        foreach (var room in session.Rooms)
        {
            var palette = FindPaletteFor(room.RoomName);
            if (palette == null)
            {
                sb.AppendLine($"{room.Label,-24} {room.Interior.width,4:F1}x{room.Interior.height,-4:F1} " +
                              $"{"(none)",-24} {"-",6}   no palette for '{room.RoomName}'");
                continue;
            }

            var request = RoomPropPlacementTool.BuildRequestForDiagnostics(room, palette, false, 1);
            var placements = new List<RoomPropPlacement>(16);

            var ok = RoomPropPlacer.TryPack(request, palette.BuildModules(), palette.RequiredRoles,
                palette.OptionalRoles, placements, out var reason);

            sb.AppendLine($"{room.Label,-24} {room.Interior.width,4:F1}x{room.Interior.height,-4:F1} " +
                          $"{palette.name,-24} {(ok ? placements.Count.ToString() : "0"),6}   " +
                          $"{(ok ? string.Empty : "REFUSED: " + reason)}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static RoomPropPalette FindPaletteFor(string roomTypeName)
    {
        if (string.IsNullOrEmpty(roomTypeName))
            return null;

        var guids = AssetDatabase.FindAssets("t:RoomPropPalette");
        foreach (var guid in guids)
        {
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
                AssetDatabase.GUIDToAssetPath(guid));

            if (palette != null &&
                string.Equals(palette.roomTypeName, roomTypeName, System.StringComparison.OrdinalIgnoreCase))
                return palette;
        }

        return null;
    }
}
