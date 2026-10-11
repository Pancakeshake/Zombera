using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.City;

/// <summary>
///     Checks what each arch actually separates, by reading the room name of the two cells on
///     either side of its seam from the Ceiling_&lt;Room&gt;_L0_x_z names.
/// </summary>
/// <remarks>
///     Room INDICES in the object names are not room TYPES, and the ordering differs per footprint —
///     which is why reading the earlier logs could not settle whether a bedroom ever got an arch.
///     This resolves each arch to the room names it really divides, so a violation is reported as
///     "ARCH between Bedroom and Hallway" rather than as a pair of numbers.
/// </remarks>
public static class ProbeArchRooms
{
    private const float Cell = 3f;
    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        var specs = new[] { (5, 3), (4, 5), (4, 6), (6, 5) };

        foreach (var (w, d) in specs)
        {
            var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(w, d));
            if (string.IsNullOrEmpty(path)) continue;
            AssetDatabase.Refresh();

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null) Report(go, w, d);
            AssetDatabase.DeleteAsset(path);
        }

        File.WriteAllText("artifacts/probe-archrooms.txt", Sb.ToString());
        Debug.Log("ProbeArchRooms wrote artifacts/probe-archrooms.txt");
    }

    private static void Report(GameObject go, int w, int d)
    {
        var cellRoom = new Dictionary<(int, int), string>();
        var archPieces = new List<Transform>();
        var wallPieces = new List<Transform>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;

            if (n.StartsWith("Ceiling_", System.StringComparison.Ordinal))
            {
                var p = n.Split('_');
                if (p.Length == 5 && p[2] == "L0" && int.TryParse(p[3], out var ix) &&
                    int.TryParse(p[4], out var iz))
                    cellRoom[(ix, iz)] = p[1];
                continue;
            }

            if (n.StartsWith("Arch", System.StringComparison.Ordinal)) archPieces.Add(t);
            else if (n.StartsWith("IntWall_", System.StringComparison.Ordinal) &&
                     !n.StartsWith("IntWall_DoorFrame", System.StringComparison.Ordinal))
                wallPieces.Add(t);
        }

        Sb.AppendLine("==== " + w + "x" + d + "   archPieces=" + archPieces.Count +
                      "  wallPieces=" + wallPieces.Count + " ====");

        var roomsPresent = new List<string>();
        foreach (var v in cellRoom.Values)
            if (!roomsPresent.Contains(v)) roomsPresent.Add(v);
        roomsPresent.Sort();
        Sb.AppendLine("    rooms: " + string.Join(", ", roomsPresent.ToArray()));

        var violations = 0;
        var evaluated = 0;

        foreach (var t in archPieces)
        {
            // Header pieces sit above the wall line and are not children of the seam; skip them, the
            // end pieces of the same span report the same pair anyway.
            if (t.name.StartsWith("ArchHeader_", System.StringComparison.Ordinal)) continue;

            if (!SeparatedRooms(t, cellRoom, out var ra, out var rb)) continue;

            evaluated++;
            var bad = IsPrivate(ra) || IsPrivate(rb);
            if (bad) violations++;
            Sb.AppendLine("    " + (bad ? "VIOLATION " : "ok        ") + t.name.PadRight(26) +
                          " separates " + ra + " | " + rb);
        }

        Sb.AppendLine("    evaluated=" + evaluated + "  violations=" + violations);

        // Which walls survive, by the rooms they divide.
        var wallLines = new List<string>();
        foreach (var t in wallPieces)
        {
            if (!SeparatedRooms(t, cellRoom, out var wa, out var wb)) continue;
            wallLines.Add(wa + "|" + wb);
        }
        wallLines.Sort();
        Sb.AppendLine("    surviving walls: " + (wallLines.Count == 0 ? "(none)" : string.Join(", ", wallLines.ToArray())));
        Sb.AppendLine();
    }

    private static bool IsPrivate(string room) =>
        room == "Bedroom" || room == "Bathroom";

    /// <summary>The room names on the two sides of the piece's seam.</summary>
    private static bool SeparatedRooms(Transform t, Dictionary<(int, int), string> cellRoom,
        out string roomA, out string roomB)
    {
        roomA = null;
        roomB = null;

        var e = t.localEulerAngles.y;
        var alongX = Mathf.Abs(Mathf.DeltaAngle(0f, e)) < 45f || Mathf.Abs(Mathf.DeltaAngle(180f, e)) < 45f;
        var p = t.localPosition;

        // The kit is edge-pivoted, so the piece runs from its own origin to +3 along its local X.
        var dir = alongX ? 1f : -1f;
        var seam = alongX ? p.z : p.x;

        var a = Mathf.RoundToInt((seam - Cell * 0.5f) / Cell);
        var b = Mathf.RoundToInt((seam + Cell * 0.5f) / Cell);

        var runCoord = alongX ? p.x + dir * Cell * 0.5f : p.z + dir * Cell * 0.5f;
        var runIndex = Mathf.RoundToInt(runCoord / Cell);

        var keyA = alongX ? (runIndex, a) : (a, runIndex);
        var keyB = alongX ? (runIndex, b) : (b, runIndex);

        if (!cellRoom.TryGetValue(keyA, out roomA)) return false;
        return cellRoom.TryGetValue(keyB, out roomB);
    }

    private static BuildingArchetypeLibrary Library() =>
        AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset");

    private static int OneBedroomIndex()
    {
        var lib = Library();
        if (lib == null) return 0;
        var templates = lib.GetTemplatesForLotType(CityDistrictType.Residential);
        for (var i = 0; i < templates.Length; i++)
            if (templates[i] != null && templates[i].name == "Residential_1BR") return i;
        return 0;
    }

    private static GeneratorSettings MakeSettings(int w, int d) => new()
    {
        BuildingCategoryOverride = CityDistrictType.Residential,
        UseManualGeneration = true,
        FloorCount = 1,
        GroundDoorCount = 1,
        FixedWidthCells = w,
        FixedDepthCells = d,
        MinRoomsPerFloor = 4,
        MaxRoomsPerFloor = 4,
        WindowChance = 0.5f,
        UseFixedRandomSeed = true,
        RandomSeed = 20260518,
        SkipRoofAndCeiling = false,
        ArchetypeLibrary = Library(),
        SelectedTemplateIndex = OneBedroomIndex(),
        GenerateProxyPrefab = false,
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
    };
}
