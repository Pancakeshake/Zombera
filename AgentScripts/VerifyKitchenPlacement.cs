// End-to-end verification: generate a 4x6 one-bedroom building and report whether the kitchen layout was
// stamped into it, and where. This is the step that proves the wiring, not just the prefab.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class VerifyKitchenPlacement
{
    private const string Template =
        "Assets/02_Shared/ScriptableObjects/Buildings/Templates/Residential/Residential_1BR.asset";

    public static void Run()
    {
        var sb = new StringBuilder();
        var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings(4, 6));

        if (string.IsNullOrEmpty(path))
        {
            Write(sb.AppendLine("GENERATE FAILED"));
            return;
        }

        AssetDatabase.Refresh();
        var building = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (building == null)
        {
            Write(sb.AppendLine("generated but not loadable: " + path));
            return;
        }

        sb.AppendLine("building = " + path);

        var volumes = building.GetComponentsInChildren<RoomVolume>(true);
        sb.AppendLine($"RoomVolumes = {volumes.Length}");
        foreach (var v in volumes)
            sb.AppendLine($"  {v.roomName,-12} L{v.floorIndex}  size="
                          + $"{(v.boundsMax.x - v.boundsMin.x):F2} x {(v.boundsMax.z - v.boundsMin.z):F2} m"
                          + $"  centre=({((v.boundsMin.x + v.boundsMax.x) * 0.5f):F2},"
                          + $" {((v.boundsMin.z + v.boundsMax.z) * 0.5f):F2})");

        var sets = building.GetComponentsInChildren<RoomLayoutSet>(true);
        sb.AppendLine();
        sb.AppendLine($"ROOM LAYOUTS STAMPED = {sets.Length}");
        foreach (var set in sets)
        {
            var bounds = Combined(set.gameObject);
            sb.AppendLine($"  '{set.name}'  worldPos={set.transform.position.ToString("F2")}"
                          + $"  yaw={set.transform.rotation.eulerAngles.y:F0}"
                          + $"  cells={set.cellsX}x{set.cellsZ}"
                          + $"  seatOpposite={set.seatOppositeDoorWall}"
                          + $"  children={set.transform.childCount}");
            sb.AppendLine($"      extent X {bounds.min.x:F2}..{bounds.max.x:F2}"
                          + $"   Z {bounds.min.z:F2}..{bounds.max.z:F2}"
                          + $"   Y {bounds.min.y:F2}..{bounds.max.y:F2}");
        }

        var kitchen = 0;
        foreach (var t in building.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith("Cabinet", System.StringComparison.Ordinal) ||
                t.name.StartsWith("GasStove", System.StringComparison.Ordinal) ||
                t.name.StartsWith("KitchenExhaust", System.StringComparison.Ordinal))
                kitchen++;

        sb.AppendLine();
        sb.AppendLine($"kitchen module transforms in the building = {kitchen}");

        // The room folders, which is what the placer creates when it decides a room is dressed.
        var layoutsRoot = building.transform.Find("RoomLayouts");
        if (layoutsRoot == null)
        {
            sb.AppendLine("no RoomLayouts folder — nothing was dressed");
        }
        else
        {
            sb.AppendLine("RoomLayouts hierarchy:");
            Walk(layoutsRoot, 1, sb);
        }

        // Leave the project as it was found: the probe's building is a test artifact, not a deliverable.
        AssetDatabase.DeleteAsset(path);
        sb.AppendLine();
        sb.AppendLine("(probe building deleted)");

        Write(sb);
    }

    private static void Walk(Transform t, int depth, StringBuilder sb)
    {
        sb.AppendLine(new string(' ', depth * 2) + t.name + $"  (children={t.childCount})");
        if (depth >= 3)
            return;

        for (var i = 0; i < t.childCount; i++)
            Walk(t.GetChild(i), depth + 1, sb);
    }

    private static Bounds Combined(GameObject go)
    {
        var bounds = new Bounds();
        var started = false;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            var b = r.bounds;
            if (b.size == Vector3.zero) continue;
            if (!started) { bounds = b; started = true; }
            else bounds.Encapsulate(b);
        }

        return bounds;
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "kitchen-placement-verify.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[VerifyKitchenPlacement] wrote " + outPath);
    }

    private static GeneratorSettings MakeSettings(int w, int d)
    {
        var lib = AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset");

        var idx = 0;
        if (lib != null)
        {
            var templates = lib.GetTemplatesForLotType(Zombera.World.City.CityDistrictType.Residential);
            for (var i = 0; i < templates.Length; i++)
                if (templates[i] != null && templates[i].name == "Residential_1BR") idx = i;
        }

        return new GeneratorSettings
        {
            BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
            UseManualGeneration = true,
            FloorCount = 1,
            GroundDoorCount = 1,
            FixedWidthCells = w,
            FixedDepthCells = d,
            MinRoomsPerFloor = 4,
            MaxRoomsPerFloor = 4,
            WindowChance = 0.5f,
            UseFixedRandomSeed = true,
            RandomSeed = 12345,
            SkipRoofAndCeiling = true,
            ArchetypeLibrary = lib,
            SelectedTemplateIndex = idx,
            GenerateProxyPrefab = false,
            KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
                "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
            RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
                "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
        };
    }
}
