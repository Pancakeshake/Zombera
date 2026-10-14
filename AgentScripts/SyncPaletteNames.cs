// Makes the palette's stored names match the files on disk, by GUID.
//
// The colour rename stages every file through a temporary name, and the palette update runs at the very end. When
// that run is interrupted the palette keeps the names from before it, so it can end up pointing at files that were
// renamed while others were not — a mixed state that no amount of re-running the rename will settle, because the
// rename only knows the files, not which entries it already wrote.
//
// A GUID NEVER CHANGES under a rename, so the palette can always be rebuilt from it. This does exactly that and
// nothing else: every entry's stored name is replaced with the name of the file its GUID resolves to.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using Zombera.Editor;

public static class SyncPaletteNames
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(8192);

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"!! no palette at {PalettePath}";

        var updated = 0;
        var missing = 0;
        var already = 0;

        foreach (var entry in palette.entries)
        {
            if (string.IsNullOrEmpty(entry.guid))
            {
                missing++;
                continue;
            }

            var path = AssetDatabase.GUIDToAssetPath(entry.guid);
            if (string.IsNullOrEmpty(path))
            {
                missing++;
                sb.AppendLine($"  !! guid {entry.guid} resolves to no asset (stored name '{entry.prefabName}')");
                continue;
            }

            var fresh = Path.GetFileNameWithoutExtension(path);
            if (entry.prefabName == fresh)
            {
                already++;
                continue;
            }

            if (updated < 10)
                sb.AppendLine($"  '{entry.prefabName}' -> '{fresh}'");

            entry.prefabName = fresh;
            updated++;
        }

        if (updated > 0)
        {
            EditorUtility.SetDirty(palette);
            AssetDatabase.SaveAssetIfDirty(palette);
            AssetDatabase.Refresh();
        }

        sb.AppendLine();
        sb.AppendLine($"entries {palette.entries.Count}: updated {updated}, already correct {already}, " +
                      $"unresolvable {missing}");

        var reloaded = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        var stale = 0;
        foreach (var entry in reloaded.entries)
        {
            var path = AssetDatabase.GUIDToAssetPath(entry.guid);
            if (!string.IsNullOrEmpty(path) &&
                entry.prefabName != Path.GetFileNameWithoutExtension(path))
                stale++;
        }

        sb.AppendLine($"after reload: {stale} entry/ies still disagree with disk");

        var text = new List<string>();
        foreach (var entry in reloaded.entries)
            text.Add(entry.prefabName);

        sb.AppendLine($"sample: {string.Join(", ", text.GetRange(0, 5))}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/palette-sync.txt", sb.ToString());
        return sb.ToString();
    }
}
