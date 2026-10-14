// Checks the KIDS CHEST RULE: no bedroom with a large bed may be furnished with a `Kids_chest`.
//
// The main bedroom is the largest one in a building, so the check does not need to ask the tool which archetype it
// chose — it can see whether a Kids_chest landed in the largest bedroom, which is the same statement.
//
// Runs many seeds because the storage a room draws is a seeded choice: a rule that holds on one seed and fails on
// the next is not a rule.
//
// Read-only. Writes artifacts/bedroom-kids-rule.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BedroomKidsRuleCheck
{
    private static readonly (string Name, string Path)[] Buildings =
    {
        ("4x3", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
                "Residential_1_Bedroom_4x3.prefab"),
        ("4x6", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
                "Residential_1_Bedroom_4x6_2.prefab"),
    };

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bedroom-kids-rule.txt";

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! no palette";

        sb.AppendLine("== KIDS CHEST RULE ==");
        sb.AppendLine();

        var seeds = 10;
        var mainRooms = 0;
        var mainWithKidsChest = 0;
        var otherWithKidsChest = 0;

        foreach (var (name, path) in Buildings)
        {
            var session = RoomPropPlacementTool.Stage(path, RoomPropPlacementTool.DefaultCellSize, true, out _);
            if (session == null)
            {
                sb.AppendLine($"=== {name}: STAGE FAILED ===");
                continue;
            }

            var bedrooms = new List<RoomScan.RoomCandidate>();
            foreach (var room in session.Rooms)
                if (room.RoomName != null &&
                    room.RoomName.StartsWith("Bedroom", System.StringComparison.OrdinalIgnoreCase))
                    bedrooms.Add(room);

            // The main bedroom is the largest, which is the rule the tool uses.
            RoomScan.RoomCandidate main = null;
            var bestArea = 0f;
            foreach (var bedroom in bedrooms)
            {
                var area = bedroom.Interior.width * bedroom.Interior.height;
                if (main != null && area <= bestArea)
                    continue;

                main = bedroom;
                bestArea = area;
            }

            sb.AppendLine($"=== {name}: {bedrooms.Count} bedroom(s), main is the largest ===");
            foreach (var bedroom in bedrooms)
                sb.AppendLine($"    {bedroom.Label} {bedroom.Interior.width:F2} x " +
                              $"{bedroom.Interior.height:F2} m{(ReferenceEquals(bedroom, main) ? "  <-- MAIN" : "")}");

            for (var seed = 0; seed < seeds; seed++)
            {
                foreach (var bedroom in bedrooms)
                {
                    var result = RoomPropPlacementTool.Place(session, bedroom, palette, true, seed);
                    if (!result.Ok)
                        continue;

                    var folder = RoomPropPlacementTool.FindRoomFolder(session, bedroom);
                    if (folder == null)
                        continue;

                    var storage = new List<string>(8);
                    var kids = 0;
                    for (var i = 0; i < folder.childCount; i++)
                    {
                        var child = folder.GetChild(i).name;
                        if (!IsStorage(child))
                            continue;

                        storage.Add(child);
                        if (child.StartsWith("Kids_chest", System.StringComparison.Ordinal))
                            kids++;
                    }

                    var isMain = ReferenceEquals(bedroom, main);
                    if (isMain)
                    {
                        mainRooms++;
                        mainWithKidsChest += kids;
                    }
                    else
                    {
                        otherWithKidsChest += kids;
                    }

                    var flag = isMain && kids > 0 ? "   <<< VIOLATION" : "";
                    sb.AppendLine($"    seed {seed,-2} {(isMain ? "MAIN " : "other")} " +
                                  $"{bedroom.Label,-10} {storage.Count} storage, kidsChest={kids}{flag}");
                }
            }

            sb.AppendLine();
        }

        sb.AppendLine($"main-bedroom placements checked: {mainRooms}, with a Kids_chest: {mainWithKidsChest}");
        sb.AppendLine($"other-bedroom placements with a Kids_chest: {otherWithKidsChest}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>True for the drawer-role pieces, which is what the kids chest is one of.</summary>
    private static bool IsStorage(string name) =>
        name.StartsWith("Chest", System.StringComparison.Ordinal) ||
        name.StartsWith("Kids_chest", System.StringComparison.Ordinal) ||
        name.StartsWith("Lowboy", System.StringComparison.Ordinal) ||
        name.StartsWith("Tallboy", System.StringComparison.Ordinal) ||
        name.StartsWith("Dresser", System.StringComparison.Ordinal);
}
