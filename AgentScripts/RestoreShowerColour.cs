// Puts the colour back into one shower's name.
//
// `ShowerSystem_032x048x154_White_b` carries its disambiguator AFTER its colour — `_b` marks the second prop of this
// size and colour, because two of them measure identically. A colour parser that takes the last `_` segment reads
// `b`, so the rename dropped the colour and produced `ShowerSystem_048x032x154_b`.
//
// The parser is corrected here rather than the name being patched blind: a trailing single-character segment is the
// disambiguator, and the colour is the segment before it.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RestoreShowerColour
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/shower-colour-restore.txt";

    private const string Broken = "ShowerSystem_048x032x154_b";
    private const string Fixed = "ShowerSystem_048x032x154_White_b";

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("== RESTORE SHOWER COLOUR ==");
        sb.AppendLine();

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        var path = $"{Folder}/{Broken}.prefab";
        if (!File.Exists(path))
        {
            sb.AppendLine($"{Broken}: not present (already fixed?)");
        }
        else if (File.Exists($"{Folder}/{Fixed}.prefab"))
        {
            sb.AppendLine($"!! {Fixed} already exists — left alone");
        }
        else
        {
            var error = AssetDatabase.RenameAsset(path, Fixed);
            sb.AppendLine(string.IsNullOrEmpty(error)
                ? $"{Broken} -> {Fixed}"
                : $"!! {Broken}: {error}");
            AssetDatabase.Refresh();
        }

        // The palette's stored name is updated by matching the GUID of whatever now holds the file.
        var guid = AssetDatabase.AssetPathToGUID($"{Folder}/{Fixed}.prefab");
        var updated = 0;

        if (!string.IsNullOrEmpty(guid))
            foreach (var entry in palette.entries)
            {
                if (entry?.guid != guid || entry.prefabName == Fixed)
                    continue;

                entry.prefabName = Fixed;
                updated++;
            }

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        sb.AppendLine($"palette names updated: {updated}");
        sb.AppendLine();

        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        sb.AppendLine("showers now:");
        var unresolved = 0;

        foreach (var entry in reread.entries)
        {
            if (entry?.prefabName == null ||
                !entry.prefabName.StartsWith("ShowerSystem", System.StringComparison.Ordinal))
                continue;

            var found = RoomPropPlacementTool.ResolveProp(reread, entry.prefabName, entry.guid) != null;
            if (!found)
                unresolved++;

            sb.AppendLine($"    {entry.prefabName,-40} resolves={found} run={entry.run:F3} " +
                          $"depth={entry.protrusion:F3}");
        }

        sb.AppendLine();
        sb.AppendLine($"unresolvable: {unresolved}");
        sb.AppendLine($"validation: {(reread.Validate().Count == 0 ? "clean" : "PROBLEMS")}");

        Write(sb);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
