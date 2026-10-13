// Measures a generated building's KITCHEN room: its clear span, which wall carries the doorway, and where the
// openings are. This is the input the kitchen layout has to be authored against, and the first verification run
// showed it is not the 2x2-cell room an earlier seed produced.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class KitchenRoomSurvey
{
    public static void Run()
    {
        var sb = new StringBuilder();
        var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings());

        if (string.IsNullOrEmpty(path))
        {
            Write(sb.AppendLine("GENERATE FAILED"));
            return;
        }

        AssetDatabase.Refresh();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            Write(sb.AppendLine("not loadable: " + path));
            return;
        }

        var preview = EditorSceneManager.NewPreviewScene();
        var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
        root.transform.position = Vector3.zero;

        try
        {
            Physics.SyncTransforms();

            var volume = FindKitchen(root);
            if (volume == null)
            {
                Write(sb.AppendLine("no Kitchen RoomVolume in " + path));
                return;
            }

            var min = volume.boundsMin;
            var max = volume.boundsMax;

            sb.AppendLine("building = " + path);
            sb.AppendLine($"kitchen volume  min={min.ToString("F2")}  max={max.ToString("F2")}"
                          + $"  size={(max.x - min.x):F2} x {(max.z - min.z):F2} m"
                          + $"  cells={(max.x - min.x) / 3f:F2} x {(max.z - min.z) / 3f:F2}");

            // The visible floor, which is what a fixture stands on and what bounds the room in practice.
            var floorY = RoomFloorProbe.ResolveFloorY(root.transform,
                Rect.MinMaxRect(min.x, min.z, max.x, max.z), min.y, out var columns);
            sb.AppendLine($"floor: authored plane y={min.y:F3}  resolved y={floorY:F3}  columnsHit={columns}");

            // Half a cell outside the volume on each side: a wall's inner face sits on the volume plane, and its
            // body is the 0.10 m beyond it. Reporting every opening on the four planes says which wall the room is
            // entered from and which is free for a counter run.
            sb.AppendLine();
            sb.AppendLine("wall pieces on the kitchen's four planes:");
            var renderers = root.GetComponentsInChildren<Renderer>(true);

            foreach (var r in renderers)
            {
                var b = r.bounds;
                if (b.size == Vector3.zero) continue;
                if (b.size.y < 2.0f) continue;
                if (b.size.x > 0.8f && b.size.z > 0.8f) continue;

                var plane = PlaneOf(b, min, max);
                if (plane == null) continue;

                sb.AppendLine($"  {plane,-14} '{Parent(r.transform)}'"
                              + $"  span={SpanOn(plane, b)}"
                              + $"  centre=({b.center.x:F2}, {b.center.z:F2})");
            }

            // The clear span actually available: from the wall face on one side to the wall face on the other.
            sb.AppendLine();
            sb.AppendLine("clear span measured from geometry:");
            ReportSpan(sb, renderers, min.x, max.x, true, min.z, max.z);
            ReportSpan(sb, renderers, min.z, max.z, false, min.x, max.x);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
            AssetDatabase.DeleteAsset(path);
        }

        sb.AppendLine();
        sb.AppendLine("(probe building deleted)");
        Write(sb);
    }

    private static void ReportSpan(StringBuilder sb, Renderer[] renderers,
        float planeMin, float planeMax, bool onX, float otherMin, float otherMax)
    {
        var faceMin = float.MinValue;
        var faceMax = float.MaxValue;

        foreach (var r in renderers)
        {
            var b = r.bounds;
            if (b.size == Vector3.zero) continue;
            if (b.size.y < 2.0f) continue;
            if (b.size.x > 0.8f && b.size.z > 0.8f) continue;

            var along = onX ? b.center.z : b.center.x;
            var otherLow = onX ? otherMin : otherMin;
            var otherHigh = onX ? otherMax : otherMax;
            _ = otherLow;
            _ = otherHigh;
            if (along < (onX ? otherMin : otherMin) - 0.6f || along > (onX ? otherMax : otherMax) + 0.6f)
                continue;

            var onThisMin = Mathf.Abs((onX ? b.center.x : b.center.z) - planeMin) < 0.5f;
            var onThisMax = Mathf.Abs((onX ? b.center.x : b.center.z) - planeMax) < 0.5f;
            if (!onThisMin && !onThisMax) continue;

            if (onThisMin) faceMin = Mathf.Max(faceMin, onX ? b.max.x : b.max.z);
            if (onThisMax) faceMax = Mathf.Min(faceMax, onX ? b.min.x : b.min.z);
        }

        var axis = onX ? "X" : "Z";
        sb.AppendLine($"  {axis}: min-wall face at {(faceMin == float.MinValue ? float.NaN : faceMin):F3}"
                      + $"   max-wall face at {(faceMax == float.MaxValue ? float.NaN : faceMax):F3}"
                      + $"   clear = {(faceMin == float.MinValue || faceMax == float.MaxValue ? float.NaN : faceMax - faceMin):F3} m");
    }

    private static string PlaneOf(Bounds b, Vector3 min, Vector3 max)
    {
        if (Mathf.Abs(b.center.x - min.x) < 0.5f) return "X-min";
        if (Mathf.Abs(b.center.x - max.x) < 0.5f) return "X-max";
        if (Mathf.Abs(b.center.z - min.z) < 0.5f) return "Z-min";
        if (Mathf.Abs(b.center.z - max.z) < 0.5f) return "Z-max";
        return null;
    }

    private static string SpanOn(string plane, Bounds b) =>
        plane.StartsWith("X") ? $"{b.min.z:F2}..{b.max.z:F2}" : $"{b.min.x:F2}..{b.max.x:F2}";

    private static string Parent(Transform t) => (t.parent != null ? t.parent.name : "?") + "/" + t.name;

    private static RoomVolume FindKitchen(GameObject root)
    {
        foreach (var v in root.GetComponentsInChildren<RoomVolume>(true))
            if (string.Equals(v.roomName, "Kitchen", System.StringComparison.OrdinalIgnoreCase))
                return v;

        return null;
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "kitchen-room-survey.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenRoomSurvey] wrote " + outPath);
    }

    private static GeneratorSettings MakeSettings()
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
            FixedWidthCells = 4,
            FixedDepthCells = 6,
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
