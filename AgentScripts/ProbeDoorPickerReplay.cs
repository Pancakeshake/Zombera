using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

/// <summary>
///     Replays the door picker's own segment-to-cell arithmetic against the FINAL room grid read from a
///     generated prefab's RoomVolumes, and reports which segments it would call eligible.
/// </summary>
/// <remarks>
///     Read-only and self-contained: it does not call into the generator, so it cannot inherit the
///     generator's assumptions. If the segment that actually carries the door is shown as NOT eligible here,
///     then the picker did not choose it, and the index was reinterpreted somewhere between the pick and the
///     wall build.
/// </remarks>
public static class ProbeDoorPickerReplay
{
    private const float CellSize = 3f;

    public static void Run()
    {
        var prefabPath = File.ReadAllText("artifacts/_last-prefab.txt").Trim().Replace('\\', '/');
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null)
        {
            Debug.LogError("[DoorReplay] cannot load " + prefabPath);
            return;
        }

        // Rebuild the room grid from the shipped volumes, on the cell-index convention the volumes use:
        // cell (ix,iz) spans [ix*CellSize, (ix+1)*CellSize) on both axes.
        var volumes = new List<RoomVolume>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        foreach (var c in t.GetComponents<Component>())
            if (c is RoomVolume rv)
                volumes.Add(rv);

        if (volumes.Count == 0)
        {
            Debug.LogError("[DoorReplay] no RoomVolume found");
            return;
        }

        var maxIx = 0;
        var maxIz = 0;
        foreach (var v in volumes)
        {
            maxIx = Mathf.Max(maxIx, Mathf.RoundToInt(v.boundsMax.x / CellSize));
            maxIz = Mathf.Max(maxIz, Mathf.RoundToInt(v.boundsMax.z / CellSize));
        }

        var grid = new string[maxIx, maxIz];
        for (var ix = 0; ix < maxIx; ix++)
        for (var iz = 0; iz < maxIz; iz++)
        {
            var probe = new Vector3(ix * CellSize + CellSize * 0.5f, 0f, iz * CellSize + CellSize * 0.5f);
            foreach (var v in volumes)
                if (probe.x >= v.boundsMin.x && probe.x <= v.boundsMax.x &&
                    probe.z >= v.boundsMin.z && probe.z <= v.boundsMax.z)
                {
                    grid[ix, iz] = v.roomName;
                    break;
                }
        }

        var sb = new StringBuilder();
        sb.AppendLine("prefab=" + prefabPath);
        sb.AppendLine("derivedGrid=" + maxIx + "x" + maxIz);
        for (var iz = maxIz - 1; iz >= 0; iz--)
        {
            sb.Append("  iz=").Append(iz).Append("  ");
            for (var ix = 0; ix < maxIx; ix++)
                sb.Append((grid[ix, iz] ?? "?").PadRight(11));
            sb.AppendLine();
        }

        sb.AppendLine();
        sb.AppendLine("segments (index, position, inward cell, room, eligible-to-host):");
        var inv = CultureInfo.InvariantCulture;
        var index = 0;

        // Same order BuildPerimeterSegments uses: z-min row, z-max row, x-min column, x-max column.
        for (var ix = 0; ix < maxIx; ix++)
            sb.AppendLine(Segment(index++, new Vector3(ix * CellSize, 0f, -CellSize * 0.5f), Vector3.forward, grid, inv));
        for (var ix = 0; ix < maxIx; ix++)
            sb.AppendLine(Segment(index++, new Vector3(ix * CellSize, 0f, (maxIz - 1) * CellSize + CellSize * 0.5f), Vector3.back, grid, inv));
        for (var iz = 0; iz < maxIz; iz++)
            sb.AppendLine(Segment(index++, new Vector3(-CellSize * 0.5f, 0f, iz * CellSize), Vector3.right, grid, inv));
        for (var iz = 0; iz < maxIz; iz++)
            sb.AppendLine(Segment(index++, new Vector3((maxIx - 1) * CellSize + CellSize * 0.5f, 0f, iz * CellSize), Vector3.left, grid, inv));

        File.WriteAllText("artifacts/doorreplay.txt", sb.ToString());
        Debug.Log("[DoorReplay] wrote artifacts/doorreplay.txt, grid=" + maxIx + "x" + maxIz);
    }

    private static string Segment(int index, Vector3 pos, Vector3 inward, string[,] grid,
        CultureInfo c)
    {
        var cx = Mathf.FloorToInt((pos.x + inward.x * CellSize * 0.5f) / CellSize);
        var cz = Mathf.FloorToInt((pos.z + inward.z * CellSize * 0.5f) / CellSize);
        var room = cx >= 0 && cx < grid.GetLength(0) && cz >= 0 && cz < grid.GetLength(1)
            ? grid[cx, cz]
            : "OOB";
        var hosts = room == "Hallway" || room == "LivingRoom";

        return string.Format(c, "  seg={0,-3} pos=({1,8:0.###},{2,8:0.###}) cell=({3},{4}) room={5,-11}{6}",
            index, pos.x, pos.z, cx, cz, room ?? "?", hosts ? "HOST" : string.Empty);
    }
}
