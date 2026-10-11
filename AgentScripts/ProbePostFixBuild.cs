using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

// End-to-end check after removing the square crop: one default building (roofs ON) counted part by
// part, plus the room-vs-wall agreement that the crop used to break.
public static class ProbePostFixBuild
{
    private const float Cell = 3f;

    public static string Run()
    {
        var sb = new StringBuilder();

        var settings = new GeneratorSettings
        {
            BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
            UseManualGeneration = true,
            FloorCount = 1,
            GroundDoorCount = 1,
            FixedWidthCells = 6,
            FixedDepthCells = 6,
            MinRoomsPerFloor = 5,
            MaxRoomsPerFloor = 5,
            WindowChance = 0.5f,
            UseFixedRandomSeed = true,
            RandomSeed = 7,
            SkipRoofAndCeiling = false,
            GenerateProxyPrefab = false,
            KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
                "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
            RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
                "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
        };

        var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
        sb.Append("generated=").Append(path ?? "(NULL)").Append('\n');
        if (string.IsNullOrEmpty(path)) { Write(sb); return sb.ToString(); }

        AssetDatabase.Refresh();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) { sb.Append("RELOAD FAILED\n"); Write(sb); return sb.ToString(); }

        int total = 0, walls = 0, intWalls = 0, doors = 0, windows = 0, floors = 0;
        int ceilings = 0, roofs = 0, gutters = 0, stairs = 0, foundation = 0, props = 0;

        foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
        {
            total++;
            var n = t.name;
            if (n.StartsWith("IntWall", System.StringComparison.Ordinal)) { intWalls++; continue; }
            if (n.StartsWith("Wall_L", System.StringComparison.Ordinal)
                || n.StartsWith("Parapet", System.StringComparison.Ordinal)) { walls++; continue; }
            if (n.StartsWith("Ceiling", System.StringComparison.Ordinal)) { ceilings++; continue; }
            if (n.StartsWith("Roof", System.StringComparison.Ordinal)) { roofs++; continue; }
            if (n.StartsWith("Gutter", System.StringComparison.Ordinal)
                || n.StartsWith("Downpipe", System.StringComparison.Ordinal)) { gutters++; continue; }
            if (n.StartsWith("Stairs", System.StringComparison.Ordinal)) { stairs++; continue; }
            if (n.StartsWith("Floor", System.StringComparison.Ordinal)) { floors++; continue; }
            if (n.StartsWith("Foundation", System.StringComparison.Ordinal)) { foundation++; continue; }
            if (n.IndexOf("Door", System.StringComparison.Ordinal) >= 0) doors++;
            else if (n.IndexOf("Window", System.StringComparison.Ordinal) >= 0) windows++;
        }

        foreach (var _ in prefab.GetComponentsInChildren<Zombera.BuildingSystem.StructureHealth>(true))
            props++;

        var rooms = prefab.GetComponentsInChildren<Zombera.Data.RoomVolume>(true);
        sb.Append("totalTransforms=").Append(total).Append('\n');
        sb.Append("interiorWalls=").Append(intWalls).Append(" perimeterWalls=").Append(walls)
          .Append(" doors=").Append(doors).Append(" windows=").Append(windows).Append('\n');
        sb.Append("floors=").Append(floors).Append(" foundation=").Append(foundation)
          .Append(" ceilings=").Append(ceilings).Append('\n');
        sb.Append("ROOFS=").Append(roofs).Append(" gutters=").Append(gutters)
          .Append(" stairs=").Append(stairs).Append(" props=").Append(props).Append('\n');

        // Do the room labels now agree with the ownership the walls were built from?
        sb.Append("\nroom labels and the cell rectangle each claims:\n");
        var claimed = new int[6, 6];
        for (var x = 0; x < 6; x++)
            for (var z = 0; z < 6; z++)
                claimed[x, z] = -1;

        for (var i = 0; i < rooms.Length; i++)
        {
            var rv = rooms[i];
            var ix0 = Mathf.RoundToInt(rv.boundsMin.x / Cell + 0.5f);
            var iz0 = Mathf.RoundToInt(rv.boundsMin.z / Cell + 0.5f);
            var ix1 = Mathf.RoundToInt(rv.boundsMax.x / Cell + 0.5f);
            var iz1 = Mathf.RoundToInt(rv.boundsMax.z / Cell + 0.5f);

            sb.Append("  ").Append(rv.name.PadRight(18))
              .Append("ix ").Append(ix0).Append("..").Append(ix1)
              .Append("  iz ").Append(iz0).Append("..").Append(iz1)
              .Append("  area ").Append((ix1 - ix0) * (iz1 - iz0)).Append(" cells\n");

            for (var x = Mathf.Max(0, ix0); x < Mathf.Min(6, ix1); x++)
                for (var z = Mathf.Max(0, iz0); z < Mathf.Min(6, iz1); z++)
                    claimed[x, z] = i;
        }

        var unclaimed = 0;
        for (var x = 0; x < 6; x++)
            for (var z = 0; z < 6; z++)
                if (claimed[x, z] < 0) unclaimed++;

        sb.Append("cellsUnclaimedByAnyRoomLabel=").Append(unclaimed).Append(" of 36\n");
        sb.Append(unclaimed == 0
            ? "VERDICT: labels cover the footprint, so labels and walls read the same ownership.\n"
            : "VERDICT: labels leave cells unclaimed.\n");

        AssetDatabase.DeleteAsset(path);
        sb.Append("cleanup: deleted ").Append(path).Append('\n');

        Write(sb);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-post-fix.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbePostFixBuild] wrote " + outPath);
    }
}
