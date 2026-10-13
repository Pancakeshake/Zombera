using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Drives the prop placement tool's own end-to-end path against a real generated building: stage the
///     prefab, list its rooms, place a bathroom's props, and report where every prop landed. This is the
///     PREFAB-side check that the generator's in-memory path cannot make, and it is what proves the window's
///     buttons are wired to something that works.
/// </summary>
public static class VerifyPropPlacementTool
{
    private const string Building =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6.prefab";

    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);

        if (palette == null)
            return "No palette at " + Palette;

        var session = RoomPropPlacementTool.Stage(
            Building, RoomPropPlacementTool.DefaultCellSize, clearPrevious: true);

        if (session == null)
            return "Could not stage " + Building;

        try
        {
            sb.AppendLine(session.Report);

            RoomScan.RoomCandidate bathroom = null;
            foreach (var r in session.Rooms)
                if (string.Equals(r.RoomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
                {
                    bathroom = r;
                    break;
                }

            if (bathroom == null)
            {
                sb.AppendLine("No Bathroom room found in the staged building.");
                return sb.ToString();
            }

            sb.AppendLine($"Palette: {palette.name} room={palette.roomTypeName} " +
                          $"required={palette.requiredRoles} props={palette.entries.Count}");
            sb.AppendLine($"Output folder would be: " +
                          $"{palette.ResolveOutputFolder(bathroom.CellsX, bathroom.CellsZ, false)}");
            sb.AppendLine($"Suggested name: " +
                          $"{RoomPropPlacementTool.DefaultLayoutName(bathroom, "Assets/Temp")}");

            var result = RoomPropPlacementTool.Place(session, bathroom, palette, true);
            sb.AppendLine($"PLACE ok={result.Ok} placed={result.Placed} reason={result.Reason}");

            sb.AppendLine("=== placed props (world) ===");
            var root = session.Root.transform;
            var container = root.Find(
                $"PropPlacement_{RoomPropPlacementTool.Sanitise(bathroom.RoomName)}_L{bathroom.Volume.floorIndex}");

            if (container == null)
            {
                sb.AppendLine("  (no container found)");
                return sb.ToString();
            }

            sb.AppendLine($"  container children = {container.childCount}");
            foreach (Transform child in container)
            {
                var rs = child.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0)
                {
                    sb.AppendLine($"  {child.name,-20} (no renderers)");
                    continue;
                }

                var b = rs[0].bounds;
                for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

                // Room-local position, so it can be compared with the room rectangle directly.
                var local = child.position - new Vector3(
                    bathroom.Interior.xMin, bathroom.FloorY, bathroom.Interior.yMin);

                sb.AppendLine($"  {child.name,-20} pivot=({local.x:F2},{local.y:F2},{local.z:F2}) " +
                              $"bounds x[{b.min.x:F2}..{b.max.x:F2}] " +
                              $"y[{b.min.y:F2}..{b.max.y:F2}] z[{b.min.z:F2}..{b.max.z:F2}]");
            }

            sb.AppendLine($"=== room interior === world x[{bathroom.Interior.xMin:F2}.." +
                          $"{bathroom.Interior.xMax:F2}] z[{bathroom.Interior.yMin:F2}.." +
                          $"{bathroom.Interior.yMax:F2}] floorY={bathroom.FloorY:F2}");

            Debug.Log(sb.ToString());
            return sb.ToString();
        }
        finally
        {
            RoomPropPlacementTool.Discard();
        }
    }
}
