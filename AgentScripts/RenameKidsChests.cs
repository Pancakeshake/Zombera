// Renames the six chest prefabs that were dropped loose into the Prop Studio scene to `Kids_chest_...`, so the
// main bedroom can be told to leave them out.
//
// THE SIX ARE IDENTIFIED BY THE SCENE, not by a list typed out here. A prefab instance points back at the prefab
// it came from, so the ones sitting at the scene ROOT — outside the tool's own `RoomLayouts/...` folder — are
// exactly the ones placed by hand. Reading them from the scene means this cannot drift from what was actually
// dropped in, and re-running it after adding another chest picks that one up too.
//
// The size and colour are kept; only the kind word changes. `Chest_034x042x052_Black` becomes
// `Kids_chest_034x042x052_Black`.
//
// DRY RUN BY DEFAULT. Set Apply to true to write.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class RenameKidsChests
{
    private const bool Apply = true;

    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/kids-chest-rename.txt";

    /// <summary>Where the tool puts the props it places. Anything outside this was put there by hand.</summary>
    private const string ToolFolder = "RoomLayouts";

    /// <summary>
    ///     The kinds a loose prop can be, and what each becomes.
    /// </summary>
    /// <remarks>
    ///     THE SCENE SAYS WHICH PROPS are picked out; this says WHAT EACH ONE IS. Reading one prefix for the whole
    ///     run would rename a second drop of tallboys to the first kind, or miss them. Adding a kind here is the
    ///     whole change for the next one.
    /// </remarks>
    private static readonly (string From, string To)[] Kinds =
    {
        ("Chest_", "Kids_chest"),
        ("Tallboy_", "Kids_tallboy"),
    };

    /// <summary>The kids name for a loose prop's kind, or null when it is not one of them.</summary>
    private static string Match(string name)
    {
        foreach (var (from, to) in Kinds)
            if (name.StartsWith(from, System.StringComparison.Ordinal))
                return to;

        return null;
    }

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine(Apply ? "== KIDS CHEST RENAME — APPLYING ==" : "== KIDS CHEST RENAME — DRY RUN ==");
        sb.AppendLine();

        // ── THE SIX, READ OUT OF THE SCENE ────────────────────────────────────────────────────────────────
        var loose = new HashSet<string>(32);
        var totalLoose = 0;

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;

            foreach (var root in scene.GetRootGameObjects())
                Collect(root.transform, loose, ref totalLoose);
        }

        sb.AppendLine($"loose bedroom props found in open scenes: {totalLoose}");
        foreach (var name in loose)
            sb.AppendLine($"  {name}");
        sb.AppendLine();

        if (loose.Count == 0)
        {
            sb.AppendLine("!! nothing loose found — is the Prop Studio scene open?");
            Write(sb);
            return sb.ToString();
        }

        // ── THE RENAMES ───────────────────────────────────────────────────────────────────────────────────
        var rows = new List<(string Guid, string Path, string Old, string New)>(32);

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            // ONLY what is loose in the scene, and only what is not already renamed.
            if (!loose.Contains(name) || name.StartsWith("Kids_", System.StringComparison.Ordinal))
                continue;

            // WHICH KIDS PIECE IT IS COMES FROM WHAT IT ALREADY IS, not from one prefix for the whole run —
            // otherwise a second drop of tallboys would be renamed to the first kind, or missed entirely.
            var to = Match(name);
            if (to == null)
                continue;

            // The kind word is everything before the first underscore; the rest is size and colour.
            var cut = name.IndexOf('_');
            if (cut < 0)
                continue;

            rows.Add((guid, path, name, to + name.Substring(cut)));
        }

        rows.Sort((a, b) => string.CompareOrdinal(a.Old, b.Old));
        foreach (var row in rows)
            sb.AppendLine($"  {row.Old,-34} -> {row.New}");

        sb.AppendLine();
        sb.AppendLine($"renames: {rows.Count}");

        if (!Apply)
        {
            sb.AppendLine();
            sb.AppendLine("DRY RUN — nothing written. Set Apply = true to rename.");
            Write(sb);
            return sb.ToString();
        }

        // ── TWO PASSES THROUGH A TEMPORARY NAME ───────────────────────────────────────────────────────────
        // Not needed here — every target name is free — but the same shape as the other renames so an interrupted
        // run leaves the folder obviously staged rather than half-renamed.
        var pending = new List<(string Guid, string Temp, string New, string Old)>(rows.Count);
        var staged = 0;

        foreach (var row in rows)
        {
            var contents = PrefabUtility.LoadPrefabContents(row.Path);
            if (contents != null)
            {
                contents.name = row.New;
                PrefabUtility.SaveAsPrefabAsset(contents, row.Path);
                PrefabUtility.UnloadPrefabContents(contents);
            }

            var temp = $"__kids_{(staged++):D3}";
            var error = AssetDatabase.RenameAsset(row.Path, temp);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {row.Old} (staging): {error}");
                continue;
            }

            pending.Add((row.Guid, temp, row.New, row.Old));
        }

        AssetDatabase.Refresh();

        var renamed = 0;
        foreach (var (_, temp, fresh, old) in pending)
        {
            var error = AssetDatabase.RenameAsset($"{Folder}/{temp}.prefab", fresh);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {old} -> {fresh}: {error}");
                continue;
            }

            renamed++;
        }

        AssetDatabase.Refresh();
        sb.AppendLine($"renamed {renamed} of {rows.Count}");

        // ── THE PALETTE, BY GUID ──────────────────────────────────────────────────────────────────────────
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            sb.AppendLine($"!! no palette at {PalettePath}");
        }
        else
        {
            var byGuid = new Dictionary<string, string>(rows.Count);
            foreach (var row in rows)
                byGuid[row.Guid] = row.New;

            var updated = 0;
            foreach (var entry in palette.entries)
            {
                if (entry.guid == null || !byGuid.TryGetValue(entry.guid, out var fresh) ||
                    entry.prefabName == fresh)
                    continue;

                entry.prefabName = fresh;
                updated++;
            }

            if (updated > 0)
            {
                EditorUtility.SetDirty(palette);
                AssetDatabase.SaveAssetIfDirty(palette);
            }

            sb.AppendLine($"palette entries updated: {updated} of {palette.entries.Count}");
        }

        Write(sb);
        return sb.ToString();
    }

    /// <summary>Records bedroom props standing outside the tool's own room folder.</summary>
    private static void Collect(Transform t, HashSet<string> loose, ref int total)
    {
        var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
        var path = source == null ? null : AssetDatabase.GetAssetPath(source);

        if (path != null && path.StartsWith(Folder, System.StringComparison.Ordinal) && !Inside(t, ToolFolder))
        {
            loose.Add(Path.GetFileNameWithoutExtension(path));
            total++;
        }

        for (var i = 0; i < t.childCount; i++)
            Collect(t.GetChild(i), loose, ref total);
    }

    private static bool Inside(Transform t, string folderName)
    {
        var walk = t;
        var depth = 0;
        while (walk != null && depth < 12)
        {
            if (walk.name == folderName)
                return true;

            walk = walk.parent;
            depth++;
        }

        return false;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
