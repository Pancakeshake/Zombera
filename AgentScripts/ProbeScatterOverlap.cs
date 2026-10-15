// Does a generated building get dressed by BOTH the palette pass and the InteriorPropConfig scatter?
//
// The two write to different places — the palette pass parents to RoomLayouts/<Type>/<Room>, the scatter to a
// single InteriorProps object — so a room dressed twice shows as props in both. The guard is supposed to be
// dressedRooms, but the two sides derive a room's key from different conventions and may never agree.
//
// Run BEFORE and AFTER the fix; the InteriorProps count is the number to watch.
//
// Writes artifacts/scatter-overlap.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;
using Zombera.World.City;

public static class ProbeScatterOverlap
{
    private const string OutputFolder = "Assets/99_Temp/ScatterOverlapProbe";

    public static string Run()
    {
        var roomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset");
        var library = AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset");
        var kit = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset");
        var skins = AssetDatabase.LoadAssetAtPath<BuildingSkinTable>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Skins/BuildingSkinTable.asset");

        if (roomSettings == null || library == null || kit == null || skins == null)
            return "the generator's settings did not load";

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
            SkipRoofAndCeiling = false,
            CreateRoomFloorVisuals = true,
            HideInteriorRoofAndCeilingGroups = true,
        };

        if (Directory.Exists(OutputFolder))
            Directory.Delete(OutputFolder, true);

        AssetDatabase.Refresh();

        var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            return "the generated prefab did not load: " + path;

        var sb = new StringBuilder(4096);
        sb.AppendLine($"prefab: {path}");
        sb.AppendLine();

        // ── every RoomVolume, and how the rooms are grouped ────────────────────────────────────────────
        var allVolumes = prefab.GetComponentsInChildren<RoomVolume>(true);
        var byObject = new Dictionary<GameObject, List<RoomVolume>>();

        sb.AppendLine($"RoomVolumes ({allVolumes.Length}):");
        for (var i = 0; i < allVolumes.Length; i++)
        {
            var v = allVolumes[i];
            if (v == null)
                continue;

            if (!byObject.TryGetValue(v.gameObject, out var list))
                byObject[v.gameObject] = list = new List<RoomVolume>(2);

            list.Add(v);

            var c = (v.boundsMin + v.boundsMax) * 0.5f;
            sb.AppendLine($"    {v.roomName,-12} L{v.floorIndex}  x {v.boundsMin.x,7:F2}..{v.boundsMax.x,7:F2}" +
                          $"  z {v.boundsMin.z,7:F2}..{v.boundsMax.z,7:F2}   centre ({c.x:F2}, {c.z:F2})" +
                          $"   on '{v.gameObject.name}'");
        }

        sb.AppendLine();
        sb.AppendLine("Rooms (one GameObject each):");
        foreach (var pair in byObject)
        {
            var biggest = pair.Value[0];
            var bestArea = 0f;
            foreach (var v in pair.Value)
            {
                var a = (v.boundsMax.x - v.boundsMin.x) * (v.boundsMax.z - v.boundsMin.z);
                if (a <= bestArea)
                    continue;

                bestArea = a;
                biggest = v;
            }

            var c = (biggest.boundsMin + biggest.boundsMax) * 0.5f;
            sb.AppendLine($"    {biggest.roomName,-12} L{biggest.floorIndex}  {pair.Value.Count} rect(s)  " +
                          $"largest centre ({c.x:F2}, {c.z:F2})  -> " +
                          $"{RoomObjectHierarchy.RoomFolderName(biggest.roomName, biggest.floorIndex, c)}");
        }

        sb.AppendLine();

        // ── what the PALETTE pass placed ──────────────────────────────────────────────────────────────
        var layouts = prefab.transform.Find(RoomObjectHierarchy.RootName);
        var paletteProps = 0;
        if (layouts != null)
        {
            sb.AppendLine($"{RoomObjectHierarchy.RootName}/ (palette pass):");
            for (var t = 0; t < layouts.childCount; t++)
            {
                var typeFolder = layouts.GetChild(t);
                var inType = 0;
                for (var r = 0; r < typeFolder.childCount; r++)
                    inType += typeFolder.GetChild(r).childCount;

                paletteProps += inType;
                sb.AppendLine($"    {typeFolder.name,-14} {typeFolder.childCount} room(s), {inType} prop(s)");
            }
        }

        sb.AppendLine();

        // ── and what the SCATTER placed ────────────────────────────────────────────────────────────────
        var scatter = prefab.transform.Find("InteriorProps");
        var scatterProps = scatter == null ? 0 : CountDeep(scatter);

        sb.AppendLine("InteriorProps (scatter pass): " +
                      (scatter == null ? "ABSENT — nothing was scattered" : $"{scatterProps} renderer(s)"));
        if (scatter != null)
        {
            // WHICH ROOM each scattered prop landed in. A scattered prop inside a room the palette already
            // dressed is the double-dress; one in a room with no palette is the scatter doing its job.
            var volumes = prefab.GetComponentsInChildren<RoomVolume>(true);

            for (var c = 0; c < scatter.childCount; c++)
            {
                var child = scatter.GetChild(c);
                var p = child.transform.position;
                sb.AppendLine($"    {child.name,-34} at ({p.x:F2}, {p.y:F2}, {p.z:F2})  in " +
                              RoomAt(volumes, p));
            }
        }

        sb.AppendLine();
        sb.AppendLine(scatterProps == 0
            ? "RESULT: only the palette dressed this building."
            : $"RESULT: BOTH passes ran — {paletteProps} palette prop(s) and {scatterProps} scattered. " +
              "A room dressed twice is the defect.");

        var text = sb.ToString();
        File.WriteAllText("artifacts/scatter-overlap.txt", text);
        return text;
    }

    /// <summary>The name of the room whose volume contains a world point, or a note when none does.</summary>
    private static string RoomAt(RoomVolume[] volumes, Vector3 world)
    {
        for (var i = 0; i < volumes.Length; i++)
        {
            var v = volumes[i];
            if (v == null)
                continue;

            var local = v.transform.InverseTransformPoint(world);
            if (local.x < v.boundsMin.x - 0.01f || local.x > v.boundsMax.x + 0.01f ||
                local.z < v.boundsMin.z - 0.01f || local.z > v.boundsMax.z + 0.01f)
                continue;

            return $"{v.roomName} L{v.floorIndex}";
        }

        return "(outside every room volume)";
    }

    private static int CountDeep(Transform node)
    {
        var all = node.GetComponentsInChildren<Renderer>(true);
        var count = 0;
        for (var i = 0; i < all.Length; i++)
        {
            var r = all[i];
            if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            count++;
        }

        return count;
    }
}
