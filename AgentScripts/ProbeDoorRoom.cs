using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Finds the front door in a prefab and reports which room's RoomVolume box contains it.
/// </summary>
/// <remarks>
///     This is the check the ledger could not make: it derives the room from the plan, while this reads the
///     SHIPPED geometry. A door that opens into a bathroom is only visible here.
/// </remarks>
public static class ProbeDoorRoom
{
    private struct Box
    {
        public string Name;
        public Vector3 Min;
        public Vector3 Max;
    }

    public static void Run()
    {
        var prefabPath = File.ReadAllText("artifacts/_last-prefab.txt").Trim().Replace('\\', '/');
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null)
        {
            Debug.LogError("[ProbeDoorRoom] cannot load " + prefabPath);
            return;
        }

        var boxes = new List<Box>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            var comp = FindRoomVolume(t);
            if (comp == null) continue;
            boxes.Add(new Box { Name = comp.roomName, Min = comp.boundsMin, Max = comp.boundsMax });
        }

        var sb = new StringBuilder();
        sb.AppendLine("prefab=" + prefabPath);
        sb.AppendLine("roomVolumes=" + boxes.Count);

        var c = CultureInfo.InvariantCulture;
        var found = 0;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.IndexOf("_Door", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (t.name.IndexOf("DoorFrame", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (t.name.IndexOf("DoorBlocker", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (t.parent != null && t.parent.name == "Internal") { }
            if (!t.name.StartsWith("Wall_L0_", System.StringComparison.Ordinal)) continue;

            found++;
            var p = t.position;
            sb.AppendLine(string.Format(c, "\n{0} world=({1:0.###},{2:0.###},{3:0.###})", t.name, p.x, p.y, p.z));

            var hits = 0;
            foreach (var b in boxes)
            {
                if (p.x < b.Min.x || p.x > b.Max.x) continue;
                if (p.z < b.Min.z || p.z > b.Max.z) continue;
                hits++;
                sb.AppendLine("   -> inside RoomVolume '" + b.Name + "'");
            }

            if (hits == 0) sb.AppendLine("   -> inside NO RoomVolume (on a shared seam)");
        }

        sb.AppendLine("\nexteriorDoorPieces=" + found);
        File.WriteAllText("artifacts/doorroom.txt", sb.ToString());
        Debug.Log("[ProbeDoorRoom] wrote artifacts/doorroom.txt");
    }

    private static Zombera.Data.RoomVolume FindRoomVolume(Transform t)
    {
        var comps = t.GetComponents<Component>();
        for (var i = 0; i < comps.Length; i++)
            if (comps[i] is Zombera.Data.RoomVolume rv)
                return rv;

        return null;
    }
}
