// Confirms the colour rename landed everywhere it has to: the file name, the prefab's ROOT GameObject, and the
// palette's stored name.
//
// A rename that reaches the file but not the root leaves every scene instance labelled with the old name, and one
// that reaches both but not the palette leaves the palette's name fallback pointing at a file that is gone.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class VerifyColourRename
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        var rootMismatch = 0;
        var files = 0;
        var byName = new Dictionary<string, int>(256);
        var colourCounts = new Dictionary<string, int>(256);

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var file = Path.GetFileNameWithoutExtension(path);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            files++;
            if (prefab.name != file)
            {
                rootMismatch++;
                if (rootMismatch <= 6)
                    sb.AppendLine($"  !! root '{prefab.name}' != file '{file}'");
            }

            byName[file] = 1;

            var underscore = file.LastIndexOf('_');
            var word = underscore < 0 ? "?" : file.Substring(underscore + 1);
            colourCounts.TryGetValue(word, out var n);
            colourCounts[word] = n + 1;
        }

        sb.AppendLine($"prefabs            : {files}");
        sb.AppendLine($"root name mismatches: {rootMismatch}");
        sb.AppendLine();

        sb.AppendLine("== COLOURS ==");
        var ordered = new List<KeyValuePair<string, int>>(colourCounts);
        ordered.Sort((a, b) => b.Value.CompareTo(a.Value));
        foreach (var pair in ordered)
            sb.AppendLine($"  {pair.Key,-12} {pair.Value}");

        // The palette, checked by GUID so it is compared against what the files ARE rather than what they were.
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        var stale = 0;
        if (palette != null)
            foreach (var entry in palette.entries)
            {
                var path = AssetDatabase.GUIDToAssetPath(entry.guid);
                if (!string.IsNullOrEmpty(path) &&
                    entry.prefabName != Path.GetFileNameWithoutExtension(path))
                    stale++;
            }

        sb.AppendLine();
        sb.AppendLine($"palette entries {palette?.entries.Count ?? 0}, disagreeing with disk: {stale}");

        return sb.ToString();
    }
}
