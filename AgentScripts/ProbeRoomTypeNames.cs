using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

/// <summary>
///     Prints the RAW room type names in the staged building next to each palette's declared room type.
/// </summary>
/// <remarks>
///     A palette is matched to a room by STRING EQUALITY on <c>RoomPropPalette.roomTypeName</c>, so a name that
///     differs by a space or a word is a room with no palette — and the only visible symptom is a room that
///     stays empty. The panel shows a formatted label, not the raw name, so the two cannot be compared by eye.
/// </remarks>
public static class ProbeRoomTypeNames
{
    public static string Run()
    {
        var sb = new StringBuilder(2048);

        sb.AppendLine("PALETTES");
        var guids = AssetDatabase.FindAssets("t:RoomPropPalette");
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
            if (palette == null)
                continue;

            sb.AppendLine($"  asset '{palette.name}'   roomTypeName = '{palette.roomTypeName}'   " +
                          $"({palette.entries.Count} entries, required '{palette.requiredRoles}')");
        }

        if (!PropStudioScene.IsOpen)
        {
            sb.AppendLine();
            sb.AppendLine("(Prop Studio is not open, so no staged rooms to compare)");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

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
        {
            sb.AppendLine();
            sb.AppendLine("(no staged building)");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        sb.AppendLine();
        sb.AppendLine($"STAGED ROOMS in '{staged.name}'");

        var seen = new System.Collections.Generic.List<string>(8);
        foreach (var volume in staged.GetComponentsInChildren<RoomVolume>(true))
        {
            if (volume == null)
                continue;

            var raw = volume.roomName ?? string.Empty;
            var key = raw + "|" + volume.floorIndex;
            if (seen.Contains(key))
                continue;

            seen.Add(key);

            // Exactly what the panel's lookup does, so this reports the same answer the tool would get.
            var match = FindPaletteFor(raw);
            sb.AppendLine($"  roomName = '{raw}'  L{volume.floorIndex}  ->  " +
                          (match == null ? "NO PALETTE MATCHES" : $"'{match.name}'"));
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
