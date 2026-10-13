using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Measures the real gap between wall-backed props and the wall geometry they sit against, and where
///     the wall's own surface actually is. Separates "the placer is aiming at the wrong plane" from "the
///     placer is aiming correctly at a plane the wall does not reach".
/// </summary>
public static class DiagWallGap
{
    private const string Building =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6.prefab";

    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(2048);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);
        var session = RoomPropPlacementTool.Stage(
            Building, RoomPropPlacementTool.DefaultCellSize, true, out _);
        if (session?.Root == null || palette == null)
            return "stage or palette failed";

        RoomScan.RoomCandidate room = null;
        foreach (var r in session.Rooms)
            if (r.RoomName == "Bathroom") { room = r; break; }
        if (room == null)
            return "no bathroom";

        var result = RoomPropPlacementTool.Place(session, room, palette, true);
        sb.AppendLine($"placed={result.Placed}");

        // The room rect the placer aims at, in world space.
        var corner = room.ToWorld(session.Root.transform, Vector3.zero);
        var minX = corner.x;
        var maxX = corner.x + room.Interior.width;
        var minZ = corner.z;
        var maxZ = corner.z + room.Interior.height;

        sb.AppendLine($"ROOM RECT (what the placer aims at):");
        sb.AppendLine($"  x = [{minX:F3} .. {maxX:F3}]   z = [{minZ:F3} .. {maxZ:F3}]");

        // Where the WALL GEOMETRY actually reaches, near the bathroom. Walls live under Walls/External and
        // Walls/Internal as separate kit pieces.
        sb.AppendLine();
        sb.AppendLine("WALL SURFACE near the bathroom (XZ extent of every wall piece within 2 m of the room):");

        var walls = session.Root.transform.Find("Walls");
        if (walls == null)
        {
            sb.AppendLine("  no Walls group");
        }
        else
        {
            var nearest = 999f;
            var nearestName = "-";
            Bounds nearestBounds = default;

            foreach (var r in walls.GetComponentsInChildren<Renderer>(true))
            {
                var b = r.bounds;
                var cx = Mathf.Clamp(b.center.x, minX, maxX);
                var cz = Mathf.Clamp(b.center.z, minZ, maxZ);
                var d = Vector2.Distance(new Vector2(b.center.x, b.center.z), new Vector2(cx, cz));
                if (d >= nearest)
                    continue;

                nearest = d;
                nearestName = r.transform.name;
                nearestBounds = b;
            }

            sb.AppendLine($"  nearest wall piece: {nearestName}");
            sb.AppendLine($"    bounds x=[{nearestBounds.min.x:F3} .. {nearestBounds.max.x:F3}] " +
                          $"z=[{nearestBounds.min.z:F3} .. {nearestBounds.max.z:F3}]");
            sb.AppendLine($"    distance from room rect: {nearest:F3} m");
        }

        // And the props the placer seated against a wall.
        sb.AppendLine();
        sb.AppendLine("PLACED PROPS — gap to the room rect on the axis they back onto:");
        var container = RoomPropPlacementTool.FindRoomFolder(session, room);
        if (container == null)
            return sb.ToString() + "\nno room folder";

        foreach (Transform child in container)
        {
            var rs = child.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0)
                continue;

            var b = rs[0].bounds;
            for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

            // Which room edge is this prop nearest, and by how much.
            var gaps = new[]
            {
                ("-X", b.min.x - minX), ("+X", maxX - b.max.x),
                ("-Z", b.min.z - minZ), ("+Z", maxZ - b.max.z),
            };

            var best = 0;
            for (var i = 1; i < gaps.Length; i++)
                if (Mathf.Abs(gaps[i].Item2) < Mathf.Abs(gaps[best].Item2))
                    best = i;

            sb.AppendLine($"  {child.name,-20} nearest edge {gaps[best].Item1} " +
                          $"gap={gaps[best].Item2 * 100f:F1} cm   " +
                          $"x=[{b.min.x:F2}..{b.max.x:F2}] z=[{b.min.z:F2}..{b.max.z:F2}]");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
