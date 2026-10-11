using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

/// <summary>
///     Names the two rooms each interior piece sits between, by reading the shipped RoomVolumes rather than
///     decomposing coordinates. Room names come from the same data the game uses, so a wall panel and an arch
///     that border the same two rooms are provably on one opening.
/// </summary>
public static class ProbePieceSides
{
    public static void Run()
    {
        var prefabPath = File.ReadAllText("artifacts/_last-prefab.txt").Trim().Replace('\\', '/');
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null)
        {
            Debug.LogError("[Sides] cannot load " + prefabPath);
            return;
        }

        var volumes = new List<RoomVolume>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        foreach (var c in t.GetComponents<Component>())
            if (c is RoomVolume rv)
                volumes.Add(rv);

        var sb = new StringBuilder();
        sb.AppendLine("prefab=" + prefabPath);
        sb.AppendLine("volumes=" + volumes.Count);

        var internalT = root.transform.Find("Walls/Internal");
        if (internalT == null) { sb.AppendLine("no Walls/Internal"); File.WriteAllText("artifacts/sides.txt", sb.ToString()); return; }

        for (var i = 0; i < internalT.childCount; i++)
        {
            var t = internalT.GetChild(i);
            var p = t.position;

            // Walk a short distance either side of the piece, perpendicular to its long axis.
            var rend = t.GetComponentInChildren<MeshRenderer>(true);
            var alongX = rend != null && rend.bounds.size.x >= rend.bounds.size.z;

            var left = alongX ? new Vector3(p.x, p.y, p.z - 1.2f) : new Vector3(p.x - 1.2f, p.y, p.z);
            var right = alongX ? new Vector3(p.x, p.y, p.z + 1.2f) : new Vector3(p.x + 1.2f, p.y, p.z);

            sb.Append("\n").Append(t.name.PadRight(26))
              .Append(" side A=").Append(RoomAt(volumes, left).PadRight(12))
              .Append(" side B=").Append(RoomAt(volumes, right).PadRight(12))
              .Append(" pos=(").Append(p.x.ToString("0.##")).Append(',').Append(p.z.ToString("0.##")).Append(')');
        }

        File.WriteAllText("artifacts/sides.txt", sb.ToString());
        Debug.Log("[Sides] wrote artifacts/sides.txt");
    }

    private static string RoomAt(List<RoomVolume> volumes, Vector3 point)
    {
        foreach (var v in volumes)
            if (point.x >= v.boundsMin.x && point.x <= v.boundsMax.x &&
                point.z >= v.boundsMin.z && point.z <= v.boundsMax.z)
                return v.roomName;

        return "(outside)";
    }
}
