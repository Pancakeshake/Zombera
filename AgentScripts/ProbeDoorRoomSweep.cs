using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

/// <summary>
///     For every generated residential prefab, reports which room's RoomVolume contains the front door, and
///     whether that room is one that may host it. Catches the "front door opens into a private room" defect
///     across many builds at once, from shipped geometry only.
/// </summary>
public static class ProbeDoorRoomSweep
{
    private const string Root =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";

    public static void Run()
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Root });
        var sb = new StringBuilder();
        var bad = 0;
        var total = 0;

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null) continue;

            var volumes = new List<RoomVolume>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            foreach (var c in t.GetComponents<Component>())
                if (c is RoomVolume rv)
                    volumes.Add(rv);

            if (volumes.Count == 0) continue;

            // The room grid and footprint, derived from the shipped volumes.
            var maxX = float.MinValue;
            var maxZ = float.MinValue;
            foreach (var v in volumes)
            {
                maxX = Mathf.Max(maxX, v.boundsMax.x);
                maxZ = Mathf.Max(maxZ, v.boundsMax.z);
            }

            var cols = Mathf.RoundToInt(maxX / 3f);
            var rows = Mathf.RoundToInt(maxZ / 3f);

            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("Wall_L0_", System.StringComparison.Ordinal)) continue;
                if (t.name.IndexOf("_Door", System.StringComparison.Ordinal) < 0) continue;
                if (t.name.IndexOf("DoorFrame", System.StringComparison.Ordinal) >= 0) continue;

                var p = t.position;

                // Step one cell INWARD from the wall the door sits on, then read that cell's centre. This is
                // the cell the door opens onto — unlike raw containment, it is unambiguous on a shared edge.
                var cx = Mathf.Clamp(Mathf.FloorToInt(p.x / 3f), 0, cols - 1);
                var cz = Mathf.Clamp(Mathf.FloorToInt(p.z / 3f), 0, rows - 1);
                if (p.x < 0f) cx = 0;
                if (p.z < 0f) cz = 0;
                if (p.x > maxX) cx = cols - 1;
                if (p.z > maxZ) cz = rows - 1;

                var centre = new Vector3(cx * 3f + 1.5f, 0f, cz * 3f + 1.5f);

                string room = null;
                foreach (var v in volumes)
                    if (centre.x >= v.boundsMin.x && centre.x <= v.boundsMax.x &&
                        centre.z >= v.boundsMin.z && centre.z <= v.boundsMax.z)
                    {
                        room = v.roomName;
                        break;
                    }

                total++;
                var hosts = room == "Hallway" || room == "LivingRoom";
                if (!hosts) bad++;

                sb.Append(hosts ? "  ok   " : "  BAD  ").Append(Path.GetFileName(path))
                  .Append("  door=").Append(t.name)
                  .Append(" world=(").Append(p.x.ToString("0.#")).Append(',').Append(p.z.ToString("0.#"))
                  .Append(") cell=(").Append(cx).Append(',').Append(cz)
                  .Append(") room=").Append(room ?? "(none)")
                  .Append(" grid=").Append(cols).Append('x').Append(rows)
                  .AppendLine();
            }
        }

        sb.AppendLine();
        sb.AppendLine("doors=" + total + " notHosting=" + bad);
        File.WriteAllText("artifacts/doorroomsweep.txt", sb.ToString());
        Debug.Log("[DoorRoomSweep] doors=" + total + " notHosting=" + bad);
    }
}
