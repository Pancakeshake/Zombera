// Prints, for a 3x3 ground floor, the cell every perimeter segment index resolves to under the
// picker's own half-cell step-inward rule, plus the room type at that cell from the SHIPPED
// RoomVolumes. Read-only.
//
// This is the frame check: if index 4 resolves to cell (1,2) and the shipped Bathroom occupies
// (1,2), then a door on index 4 lands in the bathroom and the picker should never have chosen it
// from an eligible set that only contains hallway/living-room segments.
using System.Collections;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbePerimeterCells
{
    private const float CellSize = 3f;

    public static string Run() => RunFor(3, 3);

    /// <summary>
    ///     Replays both the old floor form and the new round form over every perimeter index of a
    ///     WxD grid, so the two can be compared across sizes. Any index where they disagree is a cell
    ///     the door picker and the door placer would have judged differently.
    /// </summary>
    public static string RunFor(int width, int depth)
    {
        var sb = new StringBuilder();

        var perimMethod = typeof(Zombera.Editor.ModularSingleLevelHouseGeneratorTool).GetMethod(
            "BuildPerimeterSegments",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (perimMethod == null) return "BuildPerimeterSegments not found";

        var perim = perimMethod.Invoke(null, new object[] { width, depth, 0f, Vector3.zero }) as IList;
        if (perim == null) return "perimeter null";

        sb.Append("grid ").Append(width).Append('x').Append(depth)
          .Append("  perimeter segments=").Append(perim.Count).Append('\n');

        var disagree = 0;
        var offGrid = 0;
        for (var i = 0; i < perim.Count; i++)
        {
            var seg = perim[i];
            var t = seg.GetType();
            var pos = (Vector3)t.GetField("Position").GetValue(seg);
            var rot = (Quaternion)t.GetField("Rotation").GetValue(seg);
            var inward = rot * Vector3.forward;

            var gx = pos.x + inward.x * CellSize * 0.5f;
            var gz = pos.z + inward.z * CellSize * 0.5f;

            var fx = Mathf.FloorToInt(gx / CellSize);
            var fz = Mathf.FloorToInt(gz / CellSize);
            var rx = Mathf.RoundToInt(gx / CellSize);
            var rz = Mathf.RoundToInt(gz / CellSize);

            var floorOutside = fx < 0 || fx >= width || fz < 0 || fz >= depth;
            var roundOutside = rx < 0 || rx >= width || rz < 0 || rz >= depth;
            if (floorOutside) offGrid++;
            if (fx != rx || fz != rz) disagree++;

            var flag = (fx != rx || fz != rz) ? "   <-- FLOOR DISAGREES" : string.Empty;
            if (floorOutside && !roundOutside) flag = "   <-- FLOOR OFF-GRID, ROUND FIXES";

            sb.Append("  seg ").Append(i.ToString("D2"))
              .Append("  pos=(").Append(pos.x.ToString("0.##")).Append(',').Append(pos.z.ToString("0.##")).Append(')')
              .Append("  floor=(").Append(fx).Append(',').Append(fz).Append(')')
              .Append("  round=(").Append(rx).Append(',').Append(rz).Append(')')
              .Append(flag).Append('\n');
        }

        sb.Append("floorOffGrid=").Append(offGrid)
          .Append("  floorVsRoundDisagreements=").Append(disagree)
          .Append("  of ").Append(perim.Count).Append('\n');
        return sb.ToString();
    }

    /// <summary>Compares the floor form against the round form over several grid sizes at once.</summary>
    public static string RunSweep()
    {
        var sb = new StringBuilder();
        var sizes = new[] { (3, 3), (4, 3), (3, 4), (4, 4), (5, 5), (6, 5), (8, 4) };
        foreach (var (w, d) in sizes)
        {
            var text = RunFor(w, d);
            foreach (var line in text.Split('\n'))
                if (line.StartsWith("grid ") || line.StartsWith("floorOffGrid="))
                    sb.Append(line).Append('\n');
        }

        return sb.ToString();
    }

    public static string Run33()
    {
        var sb = new StringBuilder();

        var perimMethod = typeof(Zombera.Editor.ModularSingleLevelHouseGeneratorTool).GetMethod(
            "BuildPerimeterSegments",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (perimMethod == null) return "BuildPerimeterSegments not found";

        var perim = perimMethod.Invoke(null, new object[] { 3, 3, 0f, Vector3.zero }) as IList;
        if (perim == null) return "perimeter null";

        sb.Append("3x3 perimeter segments=").Append(perim.Count).Append('\n');

        for (var i = 0; i < perim.Count; i++)
        {
            var seg = perim[i];
            var t = seg.GetType();
            var pos = (Vector3)t.GetField("Position").GetValue(seg);
            var rot = (Quaternion)t.GetField("Rotation").GetValue(seg);
            var inward = rot * Vector3.forward;

            var cx = Mathf.FloorToInt((pos.x + inward.x * CellSize * 0.5f) / CellSize);
            var cz = Mathf.FloorToInt((pos.z + inward.z * CellSize * 0.5f) / CellSize);

            sb.Append("  seg ").Append(i.ToString("D2"))
              .Append("  pos=(").Append(pos.x.ToString("0.##")).Append(',').Append(pos.z.ToString("0.##")).Append(')')
              .Append("  inward=(").Append(inward.x.ToString("0.#")).Append(',').Append(inward.z.ToString("0.#")).Append(')')
              .Append("  -> cell (").Append(cx).Append(',').Append(cz).Append(")")
              .Append("  gridPt=(").Append((pos.x + inward.x * CellSize * 0.5f).ToString("0.##")).Append(',')
              .Append((pos.z + inward.z * CellSize * 0.5f).ToString("0.##")).Append(")\n");
        }

        // The shipped room volumes, so the cell->room mapping is the prefab's own, not the plan's.
        const string path =
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x3/Residential_1_Bedroom_3x3.prefab";
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (root == null) return sb.Append("prefab not loaded\n").ToString();

        sb.Append("\nshipped RoomVolumes (world):\n");
        foreach (var tr in root.GetComponentsInChildren<Transform>(true))
        {
            var comps = tr.GetComponents<Component>();
            for (var i = 0; i < comps.Length; i++)
            {
                if (!(comps[i] is Zombera.Data.RoomVolume rv)) continue;
                sb.Append("  ").Append(rv.roomName)
                  .Append("  x[").Append(rv.boundsMin.x.ToString("0.##")).Append("..").Append(rv.boundsMax.x.ToString("0.##")).Append(']')
                  .Append("  z[").Append(rv.boundsMin.z.ToString("0.##")).Append("..").Append(rv.boundsMax.z.ToString("0.##")).Append(']')
                  .Append('\n');
                break;
            }
        }

        return sb.ToString();
    }
}
