// Ground-truth frame check on the 6x4: prints each RoomVolume's world bounds, then every interior
// door / arch tile with its world position and the cell-column and cell-row its position falls in
// under the volume convention cell(ix,iz) = [3ix-1.5 .. 3ix+1.5].
//
// The point is to settle, from the prefab itself, whether the arch and the door the user reports as
// overlapping are on the same boundary — without converting coordinates by hand.
using System.Text;
using UnityEditor;
using UnityEngine;

public static class Probe6x4Frame
{
    public static string Run()
    {
        const string path =
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x4/Residential_1_Bedroom_6x4.prefab";

        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (root == null) return "FAILED to load " + path;

        var sb = new StringBuilder();
        sb.Append("prefab=").Append(path).Append('\n');

        sb.Append("\nRoomVolumes (world bounds):\n");
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            var comps = t.GetComponents<Component>();
            for (var i = 0; i < comps.Length; i++)
            {
                if (!(comps[i] is Zombera.Data.RoomVolume rv)) continue;
                sb.Append("  ").Append(rv.roomName.PadRight(12))
                  .Append(" x[").Append(rv.boundsMin.x.ToString("0.##")).Append("..").Append(rv.boundsMax.x.ToString("0.##")).Append(']')
                  .Append(" z[").Append(rv.boundsMin.z.ToString("0.##")).Append("..").Append(rv.boundsMax.z.ToString("0.##")).Append(']')
                  .Append('\n');
                break;
            }
        }

        sb.Append("\ninterior pieces (world pos -> cell under cell(ix,iz)=[3ix-1.5..3ix+1.5]):\n");
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Arch_") && !t.name.StartsWith("IntWall")) continue;
            if (t.name.StartsWith("Arch_Kit_") || t.name.StartsWith("ArchHeader_")) continue;

            var p = t.position;
            var ix = Mathf.RoundToInt((p.x + 1.5f) / 3f);
            var iz = Mathf.RoundToInt((p.z + 1.5f) / 3f);

            sb.Append("  ").Append(t.name.PadRight(24))
              .Append(" world=(").Append(p.x.ToString("0.##")).Append(',').Append(p.z.ToString("0.##")).Append(')')
              .Append("  -> cell (").Append(ix).Append(',').Append(iz).Append(")\n");
        }

        return sb.ToString();
    }
}
