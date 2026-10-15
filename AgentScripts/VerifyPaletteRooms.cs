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
using Zombera.World.City;

public static class VerifyPaletteRooms
{
    private const string OutputFolder = "Assets/99_Temp/PaletteRoomVerify";

    public static string Run()
    {
        // THE SCRIPTABLE OBJECTS THE TOOL'S OWN BUTTON USES. Hand-building GeneratorSettings produced a
        // DIFFERENT BUILDING: with ArchetypeLibrary null no template applies, so the room mix has no LivingRoom
        // and open plan never runs — which is what made two seeds look like the generator had no living rooms
        // at all. This is the same setup VerifyBathroomLayoutRun uses.
        var roomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset");
        var library = AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset");
        var kit = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset");

        // THE SKIN TABLE IS THE PAINTS, and the floor-visual flag is the coloured room overlays — both are
        // tool overrides on the window, and a run without them builds the right shape in the wrong clothes.
        // Leaving them out here is why a generated test building had bare walls and no room visuals.
        var skins = AssetDatabase.LoadAssetAtPath<BuildingSkinTable>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Skins/BuildingSkinTable.asset");

        if (roomSettings == null || library == null || kit == null || skins == null)
            return "the generator's own RoomSettings / ArchetypeLibrary / BuildingKitConfig / " +
                   "BuildingSkinTable did not load";

        var settings = new GeneratorSettings
        {
            KitConfig = kit,
            RoomSettings = roomSettings,
            ArchetypeLibrary = library,
            SkinTable = skins,
            BuildingCategoryOverride = CityDistrictType.Residential,
            SelectedTemplateIndex = 0,
            UseManualGeneration = true,
            OutputFolder = OutputFolder,
            FloorCount = 1,
            GroundDoorCount = 2,
            MinRoomsPerFloor = 5,
            MaxRoomsPerFloor = 7,
            MinCells = 6,
            MaxCells = 7,
            UseFixedRandomSeed = true,
            RandomSeed = 90210,
            WindowChance = 0.25f,

            // FALSE BUILDS THE ROOF AND CEILINGS. True skips everything above the top floor's walls, which is
            // not the shape a modular building ships in.
            SkipRoofAndCeiling = false,

            // THE TOOL'S WINDOW HAS THIS TICKED, so a run without it is not the building the button makes.
            CreateRoomFloorVisuals = true,

            // "Hide roof & ceilings" — SWITCHES THE GROUPS OFF IN THE SAVED PREFAB, so the interior shell is
            // visible without them. Hidden, not removed: everything stays in the prefab. Also ticked in the
            // window, and the third of the overrides a faithful run has to carry.
            HideInteriorRoofAndCeilingGroups = true,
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
