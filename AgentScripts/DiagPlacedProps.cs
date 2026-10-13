using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Places one room through the tool's own path and checks every prop's WORLD bounds against the room's
///     world rectangle. This is the containment check the generator's in-memory path cannot make, because it
///     is the only one that reads the prefab-asset renderers that actually ship.
/// </summary>
public static class DiagPlacedProps
{
    private const string Building =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6.prefab";

    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(3000);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);
        var session = RoomPropPlacementTool.Stage(
            Building, RoomPropPlacementTool.DefaultCellSize, clearPrevious: true);

        if (session?.Root == null || palette == null)
            return "stage or palette failed";

        try
        {
            RoomScan.RoomCandidate room = null;
            foreach (var r in session.Rooms)
                if (string.Equals(r.RoomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
                {
                    room = r;
                    break;
                }

            if (room == null)
                return "no bathroom";

            // The room's own extent in world space: the frame every prop must stay inside.
            var corner = room.ToWorld(session.Root.transform, Vector3.zero);
            var minX = corner.x;
            var maxX = corner.x + room.Interior.width;
            var minZ = corner.z;
            var maxZ = corner.z + room.Interior.height;

            sb.AppendLine($"BATHROOM world x[{minX:F2}..{maxX:F2}] z[{minZ:F2}..{maxZ:F2}] " +
                          $"floorY={corner.y:F2}");

            var result = RoomPropPlacementTool.Place(session, room, palette, true);
            sb.AppendLine($"Place() ok={result.Ok} placed={result.Placed} reason={result.Reason}");

            sb.AppendLine("USED (room-local pivot, from the run that actually instantiated):");
            if (result.Placements != null)
                foreach (var p in result.Placements)
                {
                    var w = room.ToWorld(session.Root.transform, p.Pivot);
                    sb.AppendLine($"  {p.Prefab,-18} pivot=({p.Pivot.x:F2},{p.Pivot.y:F2},{p.Pivot.z:F2}) " +
                                  $"yaw={p.Yaw:F0} -> world ({w.x:F2},{w.y:F2},{w.z:F2})");
                }

            var container = session.Root.transform.Find(
                $"PropPlacement_{RoomPropPlacementTool.Sanitise(room.RoomName)}_L{room.Volume.floorIndex}");

            if (container == null)
                return sb.ToString() + "\nno container";

            Physics.SyncTransforms();

            var violations = 0;
            const float Tolerance = 0.03f;

            foreach (Transform child in container)
            {
                var rs = child.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0)
                {
                    sb.AppendLine($"  {child.name,-18} NO RENDERERS");
                    violations++;
                    continue;
                }

                var b = rs[0].bounds;
                for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

                var outX = b.min.x < minX - Tolerance || b.max.x > maxX + Tolerance;
                var outZ = b.min.z < minZ - Tolerance || b.max.z > maxZ + Tolerance;
                var underFloor = b.min.y < corner.y - Tolerance;
                var bad = outX || outZ || underFloor;
                if (bad) violations++;

                sb.AppendLine($"  {(bad ? "BREACH" : "ok    ")} {child.name,-18} " +
                              $"x[{b.min.x:F2}..{b.max.x:F2}] y[{b.min.y:F2}..{b.max.y:F2}] " +
                              $"z[{b.min.z:F2}..{b.max.z:F2}]" +
                              (outX ? " OUT-X" : "") + (outZ ? " OUT-Z" : "") +
                              (underFloor ? " UNDER-FLOOR" : ""));
            }

            sb.AppendLine(violations == 0
                ? "RESULT: every prop is inside the room."
                : $"RESULT: {violations} prop(s) breach the room.");

            Debug.Log(sb.ToString());
            return sb.ToString();
        }
        finally
        {
            RoomPropPlacementTool.Discard();
        }
    }
}
