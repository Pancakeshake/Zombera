// Generates a real building through ModularSingleLevelHouseGeneratorTool and reports what the PALETTE pass
// dressed, per room — and, decisively, WHETHER EACH PROP LANDED INSIDE ITS OWN ROOM.
//
// That last part is the whole point. The two prop systems disagree about which frame they work in, and both
// have shipped a bug from getting it wrong: a bathroom at x 7.50 whose tub was placed at x 17.35, and a
// doorway converted twice that landed 12 m outside its room. A prop count alone would look identical in
// either frame, so this measures the offset from each room's own centre instead.
//
// Read-only apart from the generated prefab the generator itself writes. Writes artifacts/palette-rooms.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class VerifyPaletteRooms
{
    private const string OutputFolder = "Assets/99_Temp/PaletteRoomVerify";

    public static string Run()
    {
        var settings = new GeneratorSettings
        {
            KitFolder = ModularSingleLevelHouseGeneratorTool.DefaultKitFolder,
            OutputFolder = OutputFolder,
            FloorCount = 1,
            GroundDoorCount = 2,
            MinRoomsPerFloor = 3,
            MaxRoomsPerFloor = 5,
            MinCells = 4,
            MaxCells = 6,
            UseFixedRandomSeed = true,
            RandomSeed = 20260814,
            WindowChance = 0.25f,
            StairPrefabFileName = "Building_Stair.prefab",
            UpperFloorPrefabFileName = string.Empty,
            RoofPrefabPath = string.Empty,
        };

        // A FOLDER SITTING ON DISK BUT NOT IN THE ASSETDATABASE IS THE TRAP HERE: the generator's own
        // EnsureFolderExists sees IsValidFolder == false and calls CreateFolder, which then fails because the
        // directory already exists. Clearing it and refreshing lets the generator build its whole chain itself.
        if (Directory.Exists(OutputFolder))
            Directory.Delete(OutputFolder, true);

        AssetDatabase.Refresh();

        var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
        var report = new StringBuilder(8192);

        report.AppendLine($"generated: {path}");
        report.AppendLine();

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            return report.AppendLine("the generated prefab did not load").ToString();

        var folders = new List<Transform>();
        CollectRoomFolders(prefab.transform, folders);

        if (folders.Count == 0)
        {
            report.AppendLine("NO ROOM FOLDERS WERE CREATED — the palette pass did not run or dressed nothing.");
            report.AppendLine("hierarchy:");
            Dump(prefab.transform, 0, report);
        }

        var total = 0;
        foreach (var folder in folders)
            total += Describe(folder, report);

        report.AppendLine();
        report.AppendLine($"TOTAL {total} palette prop(s) across {folders.Count} room(s).");

        File.WriteAllText("artifacts/palette-rooms.txt", report.ToString());
        return report.ToString();
    }

    /// <summary>Every room-instance folder, which is where the palette pass parents what it places.</summary>
    private static void CollectRoomFolders(Transform node, List<Transform> into)
    {
        // A room folder is the third level under the furniture root: Root/Type/RoomInstance. Identified by its
        // parent being a type folder, itself the child of the hierarchy root — rather than by name, so a room
        // type with no palette cannot be mistaken for one.
        for (var i = 0; i < node.childCount; i++)
        {
            var child = node.GetChild(i);
            if (child.name.StartsWith("RoomLayouts", System.StringComparison.Ordinal))
            {
                for (var t = 0; t < child.childCount; t++)
                {
                    var typeFolder = child.GetChild(t);
                    for (var r = 0; r < typeFolder.childCount; r++)
                        into.Add(typeFolder.GetChild(r));
                }

                continue;
            }

            CollectRoomFolders(child, into);
        }
    }

    /// <summary>Reports one room's props and how far each sits from the room's own centre.</summary>
    private static int Describe(Transform folder, StringBuilder report)
    {
        var type = folder.parent != null ? folder.parent.name : "?";
        var count = folder.childCount;

        report.AppendLine($"=== {type} / {folder.name}");
        report.AppendLine($"    folder localPosition {folder.localPosition:F2}   props {count}");

        if (count == 0)
            return 0;

        // THE FRAME TEST. The folder sits at the room's floor centre, so a prop placed in the right room has a
        // LOCAL position of roughly half a room either side of zero. A prop left in building-local coordinates
        // reads as the room's own distance from the building origin instead — metres, not a metre or two.
        var min = new Vector3(float.MaxValue, 0f, float.MaxValue);
        var max = new Vector3(float.MinValue, 0f, float.MinValue);
        var worst = 0f;
        var worstName = "";

        for (var i = 0; i < count; i++)
        {
            var child = folder.GetChild(i);
            var p = child.localPosition;
            min = Vector3.Min(min, new Vector3(p.x, 0f, p.z));
            max = Vector3.Max(max, new Vector3(p.x, 0f, p.z));

            var off = new Vector2(p.x, p.z).magnitude;
            if (off > worst)
            {
                worst = off;
                worstName = child.name;
            }

            report.AppendLine($"      {child.name,-46} local ({p.x:F2}, {p.y:F2}, {p.z:F2})");
        }

        report.AppendLine($"    local XZ span x[{min.x:F2},{max.x:F2}] z[{min.z:F2},{max.z:F2}]");
        report.AppendLine($"    furthest prop from the room centre: {worst:F2} m  ({worstName})" +
                          (worst > 8f ? "   !! LOOKS LIKE A BUILDING-LOCAL POSITION" : "   ok"));
        return count;
    }

    private static void Dump(Transform node, int depth, StringBuilder report)
    {
        if (depth > 3)
            return;

        report.AppendLine($"    {new string(' ', depth * 2)}{node.name}  ({node.childCount} children)");
        for (var i = 0; i < node.childCount; i++)
            Dump(node.GetChild(i), depth + 1, report);
    }
}
