using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

/// <summary>
///     Dumps a prefab's shipped interior geometry — room boxes plus every internal wall, door and arch —
///     so a missing door or missing wall can be seen directly instead of inferred from the ledger.
/// </summary>
public static class ProbeRoomSeams
{
    public static void Run()
    {
        var prefabPath = File.ReadAllText("artifacts/_last-prefab.txt").Trim().Replace('\\', '/');
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null)
        {
            Debug.LogError("[Seams] cannot load " + prefabPath);
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("prefab=" + prefabPath);

        sb.AppendLine();
        sb.AppendLine("--- RoomVolumes (local space) ---");
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        foreach (var c in t.GetComponents<Component>())
            if (c is RoomVolume rv)
                sb.AppendLine(string.Format(inv, "  {0,-12} x[{1,7:0.##}..{2,7:0.##}] z[{3,7:0.##}..{4,7:0.##}]",
                    rv.roomName, rv.boundsMin.x, rv.boundsMax.x, rv.boundsMin.z, rv.boundsMax.z));

        sb.AppendLine();
        sb.AppendLine("--- Walls/Internal pieces ---");
        var internalT = root.transform.Find("Walls/Internal");
        if (internalT == null)
        {
            sb.AppendLine("  (no Walls/Internal)");
        }
        else
        {
            for (var i = 0; i < internalT.childCount; i++)
            {
                var t = internalT.GetChild(i);
                var p = t.position;
                var kind = t.name.Contains("DoorFrame") ? "DOORFRAME"
                    : t.name.Contains("_Door") ? "DOOR"
                    : t.name.StartsWith("Arch") ? "ARCH"
                    : "WALL";
                sb.AppendLine(string.Format(inv, "  {0,-9} {1,-26} pos=({2,7:0.##},{3,7:0.##})",
                    kind, t.name, p.x, p.z));
            }
        }

        File.WriteAllText("artifacts/seams.txt", sb.ToString());
        Debug.Log("[Seams] wrote artifacts/seams.txt");
    }
}
