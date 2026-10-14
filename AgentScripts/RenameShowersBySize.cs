// Rewrites the shower columns' names to the sizes they now measure.
//
// A QUARTER TURN SWAPS THE RUN AND THE DEPTH, so `{Kind}_{X}x{Z}x{Y}` no longer describes the prop: the file called
// `ShowerSystem_032x048x154_White` now measures 0.485 m along its run and 0.321 m deep. The scheme exists to be read,
// so a name that contradicts the geometry is worse than no name.
//
// The palette's stored names are updated BY GUID, so nothing depends on the old string.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RenameShowersBySize
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/shower-rename.txt";

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        sb.AppendLine("== SHOWER RENAME ==");
        sb.AppendLine();

        var wanted = new Dictionary<string, (string New, string Guid)>(8);

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null ||
                !entry.prefabName.StartsWith("ShowerSystem_", System.StringComparison.Ordinal))
                continue;

            var newName = $"ShowerSystem_{Cm(entry.run):D3}x{Cm(entry.protrusion):D3}x" +
                          $"{Cm(Height(entry)):D3}_{ColourOf(entry.prefabName)}";

            wanted[entry.prefabName] = (newName, entry.guid);
            sb.AppendLine($"    {entry.prefabName,-38} -> {newName}");
        }

        sb.AppendLine();

        // ── TWO PASSES THROUGH A TEMPORARY NAME, because a new name can be one a later file still holds ───────
        var staged = new List<(string Temp, string New, string Old)>(wanted.Count);
        var index = 0;

        foreach (var pair in wanted)
        {
            var path = $"{Folder}/{pair.Key}.prefab";
            if (!File.Exists(path))
            {
                sb.AppendLine($"!! {pair.Key}: no file");
                continue;
            }

            if (pair.Key == pair.Value.New)
                continue;

            var temp = $"__shower_{index++:D2}";
            var error = AssetDatabase.RenameAsset(path, temp);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {pair.Key} (staging): {error}");
                continue;
            }

            staged.Add((temp, pair.Value.New, pair.Key));
        }

        AssetDatabase.Refresh();

        var renamed = 0;
        foreach (var (temp, fresh, old) in staged)
        {
            if (File.Exists($"{Folder}/{fresh}.prefab"))
            {
                sb.AppendLine($"!! {old} -> {fresh}: target already exists, left as {temp}");
                continue;
            }

            var error = AssetDatabase.RenameAsset($"{Folder}/{temp}.prefab", fresh);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {old} -> {fresh}: {error}");
                continue;
            }

            renamed++;
        }

        AssetDatabase.Refresh();

        // ── THE PALETTE, BY GUID SO NOTHING DEPENDS ON THE OLD STRING ─────────────────────────────────────────
        var updated = 0;
        var byGuid = new Dictionary<string, string>(wanted.Count);
        foreach (var pair in wanted)
            byGuid[pair.Value.Guid] = pair.Value.New;

        foreach (var entry in palette.entries)
        {
            if (entry?.guid == null || !byGuid.TryGetValue(entry.guid, out var fresh) ||
                entry.prefabName == fresh)
                continue;

            entry.prefabName = fresh;
            updated++;
        }

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        sb.AppendLine($"renamed        : {renamed} of {wanted.Count}");
        sb.AppendLine($"palette names  : {updated} updated");

        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        var unresolved = 0;
        foreach (var entry in reread.entries)
            if (entry != null && entry.enabled &&
                RoomPropPlacementTool.ResolveProp(reread, entry.prefabName, entry.guid) == null)
                unresolved++;

        sb.AppendLine($"unresolvable palette entries: {unresolved}");
        sb.AppendLine($"validation: {(reread.Validate().Count == 0 ? "clean" : "PROBLEMS")}");

        Write(sb);
        return sb.ToString();
    }

    /// <summary>The height a shower entry carries, which the name's third field needs.</summary>
    private static float Height(RoomPropPaletteEntry entry)
    {
        // The name's height field is the prop's own Y size; a shower column's is measured with the rest of it, and
        // the entry stores it nowhere else, so it is re-derived from the extents the name already carried.
        var parts = entry.prefabName.Split('_');
        if (parts.Length < 2)
            return 0f;

        var axes = parts[1].Split('x');
        return axes.Length < 3 || !int.TryParse(axes[2], out var y) ? 0f : y / 100f;
    }

    private static string ColourOf(string name)
    {
        var parts = name.Split('_');
        return parts.Length < 3 ? "White" : parts[parts.Length - 1];
    }

    private static int Cm(float metres) => Mathf.Max(0, Mathf.RoundToInt(metres * 100f));

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
