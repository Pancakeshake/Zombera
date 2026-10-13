// Answers "which room does the front door open into?" from the SHIPPED geometry, by stepping INWARD
// from the door rather than testing the door's own position (a door sits on the perimeter seam, so
// point-containment on the door itself always reports nothing).
//
// Also dumps every RoomVolume with its bounds, so the room grid implied by the shipped prefab can be
// read directly instead of being inferred from the plan's own labels.
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeDoorOpensInto
{
    public static string Run() => RunOn(
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x4/Residential_1_Bedroom_6x4.prefab");

    /// <summary>Checks the newest generated 3x3, which generation writes as a numbered variant.</summary>
    public static string RunNewest()
    {
        const string dir = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x3";
        var best = string.Empty;
        var bestTime = System.DateTime.MinValue;
        foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { dir }))
        {
            var p = AssetDatabase.GUIDToAssetPath(g);
            var t = System.IO.File.GetLastWriteTime(p);
            if (t <= bestTime) continue;
            bestTime = t;
            best = p;
        }

        return "newest=" + best + "  at=" + bestTime.ToString("HH:mm:ss") + "\n" + RunOn(best);
    }

    public static string RunOn(string path)
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (root == null) return "FAILED to load " + path;

        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("prefab=").Append(path).Append('\n');

        var vols = new List<Zombera.Data.RoomVolume>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            var comps = t.GetComponents<Component>();
            for (var i = 0; i < comps.Length; i++)
                if (comps[i] is Zombera.Data.RoomVolume rv)
                {
                    vols.Add(rv);
                    break;
                }
        }

        sb.Append("roomVolumes=").Append(vols.Count).Append('\n');
        foreach (var v in vols)
        {
            sb.Append("  ").Append(v.roomName)
              .Append("  x[").Append(v.boundsMin.x.ToString("0.##", c)).Append("..").Append(v.boundsMax.x.ToString("0.##", c)).Append(']')
              .Append("  z[").Append(v.boundsMin.z.ToString("0.##", c)).Append("..").Append(v.boundsMax.z.ToString("0.##", c)).Append(']')
              .Append('\n');
        }

        sb.Append("\n-- exterior doors, and the room each opens into --\n");
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Wall_L0_", System.StringComparison.Ordinal)) continue;
            if (t.name.IndexOf("_Door", System.StringComparison.Ordinal) < 0) continue;
            if (t.name.IndexOf("DoorFrame", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.position;
            sb.Append(t.name).Append(" world=(").Append(p.x.ToString("0.##", c)).Append(',')
              .Append(p.z.ToString("0.##", c)).Append(")\n");

            // Step 1.5 m toward the building centre — the cell a person enters.
            var centre = new Vector3(4.5f, 0f, 4.5f);
            var inward = p + (centre - p).normalized * 1.5f;
            inward.y = p.y;
            sb.Append("   step-in (").Append(inward.x.ToString("0.##", c)).Append(',')
              .Append(inward.z.ToString("0.##", c)).Append(") -> ");

            var hit = 0;
            foreach (var v in vols)
            {
                if (inward.x < v.boundsMin.x || inward.x > v.boundsMax.x) continue;
                if (inward.z < v.boundsMin.z || inward.z > v.boundsMax.z) continue;
                if (hit > 0) sb.Append(" + ");
                sb.Append('\'').Append(v.roomName).Append('\'');
                hit++;
            }

            sb.Append(hit == 0 ? "(no room volume)" : string.Empty).Append('\n');
        }

        return sb.ToString();
    }
}
