// Inventories every kitchen cabinet: root-local bounds, and whether the piece STANDS ON THE FLOOR or is
// mounted up a wall. The split is read from the geometry (a base cabinet's lowest point is the floor; a wall
// cabinet's is not), so a rename can be based on the measurement rather than on a list.
//
// Read-only. Writes artifacts/kitchen-cabinet-inventory.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class KitchenCabinetInventory
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen";
    private const string OutFile = "artifacts/kitchen-cabinet-inventory.txt";

    /// <summary>A piece whose lowest geometry is within this of the floor is standing on it.</summary>
    private const float FloorTolerance = 0.02f;

    public static string Run()
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Folder });
        var rows = new List<Row>(guids.Length);

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) continue;

            if (!TryBoundsInRoot(prefab.transform, out var min, out var max)) continue;

            rows.Add(new Row
            {
                Name = prefab.name,
                Path = path,
                MinY = min.y,
                Height = max.y - min.y,
                Width = max.x - min.x,
                Depth = max.z - min.z,
                MinZ = min.z,
                MaxZ = max.z,
                OnFloor = min.y <= FloorTolerance,
            });
        }

        rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        var sb = new StringBuilder(8192);
        sb.AppendLine($"=== {Folder}  ({rows.Count} prefabs) ===");
        sb.AppendLine("name | lowestY | height | width | depth | Zmin..Zmax | stance");
        sb.AppendLine();

        foreach (var r in rows)
            sb.AppendLine($"{r.Name,-34} y0={r.MinY,7:F4}  h={r.Height,6:F4}  w={r.Width,6:F4}  " +
                          $"d={r.Depth,6:F4}  Z=[{r.MinZ,7:F4},{r.MaxZ,7:F4}]  " +
                          $"{(r.OnFloor ? "FLOOR" : "WALL ")}");

        var floor = rows.FindAll(r => r.OnFloor);
        var wall = rows.FindAll(r => !r.OnFloor);

        sb.AppendLine();
        sb.AppendLine($"=== SUMMARY: {floor.Count} floor-standing, {wall.Count} wall-mounted ===");
        sb.AppendLine("floor-standing:");
        foreach (var r in floor) sb.AppendLine($"  {r.Name}  (y0={r.MinY:F4}, h={r.Height:F4})");
        sb.AppendLine("wall-mounted:");
        foreach (var r in wall) sb.AppendLine($"  {r.Name}  (y0={r.MinY:F4}, h={r.Height:F4})");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    private struct Row
    {
        public string Name;
        public string Path;
        public float MinY;
        public float Height;
        public float Width;
        public float Depth;
        public float MinZ;
        public float MaxZ;
        public bool OnFloor;
    }

    private static bool TryBoundsInRoot(Transform root, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return false;

        var toRoot = root.worldToLocalMatrix;

        foreach (var renderer in renderers)
        {
            var local = renderer.localBounds;
            var matrix = toRoot * renderer.transform.localToWorldMatrix;

            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z);

                var inRoot = matrix.MultiplyPoint3x4(point);
                min = Vector3.Min(min, inRoot);
                max = Vector3.Max(max, inRoot);
            }
        }

        return true;
    }
}
