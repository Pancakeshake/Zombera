// Where the kitchen's windows actually sit vertically, and how tall the doorway is.
//
// This decides whether a 0.92 m worktop may run under a window. The wall pieces are 3 m tall and the window
// GLASS is a separate piece inside them, so the wall's own bounds say nothing about the opening - the glazing
// and moulding have to be measured directly.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class KitchenWindowProbe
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

            const float kMinX = 7.50f, kMaxX = 10.50f, kMinZ = -1.50f, kMaxZ = 4.50f;

            sb.AppendLine("=== window and door OPENINGS on the kitchen's planes ===");

            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var name = (r.transform.parent != null ? r.transform.parent.name : "") + "/" + r.transform.name;
                if (name.IndexOf("Window", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("Door", System.StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var b = r.bounds;
                if (b.size == Vector3.zero) continue;

                // Near the kitchen in plan.
                if (b.center.x < kMinX - 1f || b.center.x > kMaxX + 1f) continue;
                if (b.center.z < kMinZ - 1f || b.center.z > kMaxZ + 1f) continue;

                sb.AppendLine($"  '{name}'"
                              + $"  Y {b.min.y:F3}..{b.max.y:F3}"
                              + $"  X {b.min.x:F2}..{b.max.x:F2}"
                              + $"  Z {b.min.z:F2}..{b.max.z:F2}");
            }

            // The ceiling, for the head-room a wall unit needs.
            var ceiling = float.MaxValue;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var b = r.bounds;
                if (b.size == Vector3.zero) continue;
                if (b.center.x < kMinX || b.center.x > kMaxX) continue;
                if (b.center.z < kMinZ || b.center.z > kMaxZ) continue;
                if (b.min.y < 1.5f) continue;
                ceiling = Mathf.Min(ceiling, b.min.y);
            }

            sb.AppendLine();
            sb.AppendLine($"ceiling underside over the kitchen = {ceiling:F3}");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
            AssetDatabase.DeleteAsset(path);
        }

        sb.AppendLine("(probe building deleted)");
        Write(sb);
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "kitchen-window-probe.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenWindowProbe] wrote " + outPath);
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
