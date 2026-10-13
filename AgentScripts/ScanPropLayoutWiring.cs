using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

/// <summary>
///     Reports whether the authored-layout path is actually WIRED: what RoomSettings.LayoutSets holds, and
///     for every prefab under the layout tree, whether it carries the RoomLayoutSet component the generator
///     looks for and what footprint it claims.
///
///     Read-only. Writes artifacts/prop-layout-wiring.txt and returns a short summary.
/// </summary>
public static class ScanPropLayoutWiring
{
    private const string RoomSettingsPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset";

    private const string LayoutRoot = "Assets/02_Shared/Prefabs/Prop_Placement";

    private const string OutFile = "artifacts/prop-layout-wiring.txt";

    public static string Run()
    {
        var sb = new StringBuilder(16 * 1024);

        var settings = AssetDatabase.LoadAssetAtPath<RoomSettings>(RoomSettingsPath);
        sb.AppendLine("=== RoomSettings: " + RoomSettingsPath);
        if (settings == null)
        {
            sb.AppendLine("  !! NOT FOUND");
        }
        else
        {
            var sets = settings.LayoutSets;
            sb.AppendLine($"  LayoutSets: {(sets == null ? "null" : sets.Length.ToString())} entries");
            if (sets != null)
                for (var i = 0; i < sets.Length; i++)
                {
                    var s = sets[i];
                    if (s == null)
                    {
                        sb.AppendLine($"    [{i}] <null / missing asset>");
                        continue;
                    }

                    sb.AppendLine($"    [{i}] {s.name,-28} {s.cellsX}x{s.cellsZ} " +
                                  $"wall={s.authoredDoorWall} opposite={s.seatOppositeDoorWall} " +
                                  $"square={s.IsSquare} variant={s.variantLabel} " +
                                  $"path={AssetDatabase.GetAssetPath(s)}");
                }
        }

        sb.AppendLine();
        sb.AppendLine("=== every prefab under " + LayoutRoot);
        var withSet = 0;
        var without = new List<string>();
        var byRoom = new Dictionary<string, List<string>>();

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { LayoutRoot }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var set = prefab.GetComponent<RoomLayoutSet>();
            var authoring = prefab.GetComponent<Zombera.Editor.RoomPropLayoutAuthoring>();
            var room = Zombera.Editor.RoomLayoutSetup.RoomTypeOf(path) ?? "<NO ROOM FOLDER>";
            var leaves = prefab.transform.childCount;

            if (set == null)
            {
                without.Add($"{path}  ({leaves} children, authoring={(authoring != null)})");
                continue;
            }

            withSet++;
            sb.AppendLine($"  {path}");
            sb.AppendLine($"      RoomLayoutSet: {set.cellsX}x{set.cellsZ} wall={set.authoredDoorWall} " +
                          $"opposite={set.seatOppositeDoorWall} square={set.IsSquare} " +
                          $"variant={set.variantLabel} doorClear={set.doorClearanceRadius} " +
                          $"margin={set.footprintMargin}");
            sb.AppendLine($"      children={leaves}  authoring={(authoring != null)}  room={room}");

            if (!byRoom.TryGetValue(room, out var list))
                byRoom[room] = list = new List<string>();
            list.Add($"{prefab.name} ({set.cellsX}x{set.cellsZ})");
        }

        sb.AppendLine();
        sb.AppendLine($"  -> {withSet} prefab(s) carry RoomLayoutSet (these are what the generator can use)");
        sb.AppendLine($"  -> {without.Count} prefab(s) do NOT:");

        foreach (var w in without)
            sb.AppendLine("       " + w);

        sb.AppendLine();
        sb.AppendLine("=== wired by room (only prefabs WITH RoomLayoutSet)");
        foreach (var kv in byRoom)
            sb.AppendLine($"  {kv.Key}: {kv.Value.Count} -> {string.Join(", ", kv.Value)}");

        var full = Path.GetFullPath(OutFile);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? ".");
        File.WriteAllText(full, sb.ToString());

        return sb.ToString();
    }
}
