// Measures DOOR AVOIDANCE in bedrooms: which wall each piece ends up on, whether that wall was reserved, and how
// close anything gets to a doorway.
//
// The reservation is a mask over wall ids, so "did it work" has two separate answers: nothing may stand on a
// reserved wall, and nothing may sit on the keep-clear span of a doorway even on a wall that is not reserved.
// A prop can fail the first and pass the second — standing in front of a door is not the same as standing in it.
//
// Read-only. Writes artifacts/bedroom-doors.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BedroomDoorCheck
{
    private static readonly (string Name, string Path)[] Buildings =
    {
        ("4x3", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
                "Residential_1_Bedroom_4x3.prefab"),
        ("4x6", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
                "Residential_1_Bedroom_4x6_2.prefab"),
    };

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bedroom-doors.txt";

    private static readonly int[] Seeds = { 0, 1, 2, 3 };

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! no palette";

        sb.AppendLine("== BEDROOM DOOR AVOIDANCE (tool toggle OFF, palette demands it) ==");
        sb.AppendLine();

        var totalProps = 0;
        var onReserved = 0;
        var onDoorway = 0;
        var worstApproach = float.MaxValue;

        foreach (var (name, path) in Buildings)
        {
            var session = RoomPropPlacementTool.Stage(path, RoomPropPlacementTool.DefaultCellSize, true, out _);
            if (session == null)
            {
                sb.AppendLine($"=== {name}: STAGE FAILED ===");
                continue;
            }

            foreach (var room in session.Rooms)
            {
                if (room.RoomName == null ||
                    !room.RoomName.StartsWith("Bedroom", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                var request = RoomPropPlacementTool.BuildRequestForDiagnostics(room, palette, false, 0);
                sb.AppendLine($"=== {name} / {room.Label}: {request.Interior.width:F2} x " +
                              $"{request.Interior.height:F2} m, {request.Doorways.Count} doorway(s), " +
                              $"reserved mask {request.BlockedWalls} " +
                              $"[{Describe(request.BlockedWalls)}]");

                foreach (var door in request.Doorways)
                    sb.AppendLine($"    doorway at room-local ({door.Position.x:F2}, {door.Position.y:F2}), " +
                                  $"wall {RoomPropPlacer.WallOf(request.Interior, door.Position, 0.35f)}");

                for (var seed = 0; seed < Seeds.Length; seed++)
                {
                    var result = RoomPropPlacementTool.Place(session, room, palette, false, seed);
                    if (!result.Ok)
                    {
                        sb.AppendLine($"    seed {seed}: EMPTY");
                        continue;
                    }

                    var folder = RoomPropPlacementTool.FindRoomFolder(session, room);
                    if (folder == null)
                        continue;

                    var local = new Vector3(room.Interior.xMin, room.FloorY, room.Interior.yMin);
                    var reserved = 0;
                    var doorway = 0;
                    var nearest = float.MaxValue;
                    var nearestName = "";

                    for (var i = 0; i < folder.childCount; i++)
                    {
                        var child = folder.GetChild(i);
                        var box = Bounds(child.gameObject);
                        if (box.size == Vector3.zero)
                            continue;

                        // Room-local, because the request's rect and doorways are.
                        var min = session.Root.transform.InverseTransformPoint(box.min) - local;
                        var max = session.Root.transform.InverseTransformPoint(box.max) - local;
                        var centre = new Vector2((min.x + max.x) * 0.5f, (min.z + max.z) * 0.5f);

                        totalProps++;

                        // A CORNER PIECE TOUCHES TWO WALLS. Asking which is nearest picks one arbitrarily, and
                        // in a corner beside a doorway that is the reserved one — reporting a violation for a
                        // chest that is doing nothing wrong. A piece only counts as standing on a reserved wall
                        // when it touches that wall AND no unreserved one.
                        var wall = RoomPropPlacer.WallOf(request.Interior, centre, 0.60f);
                        var reservedWall = RoomPropPlacer.IsWallReserved(request.BlockedWalls, wall);
                        var unreservedContact = false;

                        for (var w = 0; w < 4; w++)
                        {
                            if (RoomPropPlacer.IsWallReserved(request.BlockedWalls, w))
                                continue;

                            if (Touches(request.Interior, w, min, max))
                                unreservedContact = true;
                        }

                        if (reservedWall && !unreservedContact)
                        {
                            reserved++;
                            if (reserved <= 3)
                                sb.AppendLine($"      !! seed {seed}: '{child.name}' on reserved wall {wall}");
                        }

                        foreach (var door in request.Doorways)
                        {
                            // How far the doorway is from the piece's FOOTPRINT, not its centre: a 2.5 m wardrobe
                            // whose centre is 1.2 m away may still be standing across the opening.
                            var dx = Mathf.Max(min.x - door.Position.x, door.Position.x - max.x, 0f);
                            var dz = Mathf.Max(min.z - door.Position.y, door.Position.y - max.z, 0f);
                            var gap = Mathf.Sqrt(dx * dx + dz * dz);

                            if (gap < nearest)
                            {
                                nearest = gap;
                                nearestName = child.name;
                            }

                            // Standing ON the opening: the doorway falls inside the footprint.
                            if (door.Position.x >= min.x - 0.02f && door.Position.x <= max.x + 0.02f &&
                                door.Position.y >= min.z - 0.02f && door.Position.y <= max.z + 0.02f)
                                doorway++;
                        }
                    }

                    if (nearest < worstApproach)
                        worstApproach = nearest;

                    onReserved += reserved;
                    onDoorway += doorway;

                    sb.AppendLine($"    seed {seed}: {folder.childCount,2} prop(s), " +
                                  $"onReservedWall={reserved}, onDoorway={doorway}, " +
                                  $"nearest approach {nearest:F2} m ({nearestName})");
                }

                sb.AppendLine();
            }
        }

        sb.AppendLine($"props checked {totalProps}, on a reserved wall {onReserved}, standing on a doorway {onDoorway}");
        sb.AppendLine($"closest approach to any doorway: {worstApproach:F2} m");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>True when a room-local footprint reaches the plane of one wall.</summary>
    private static bool Touches(Rect interior, int wall, Vector3 min, Vector3 max)
    {
        const float contact = 0.05f;

        return wall switch
        {
            0 => min.z <= contact,
            1 => max.x >= interior.width - contact,
            2 => max.z >= interior.height - contact,
            3 => min.x <= contact,
            _ => false,
        };
    }

    private static string Describe(int mask)
    {
        if (mask == 0)
            return "none";

        var parts = new List<string>(4);
        for (var i = 0; i < 4; i++)
            if ((mask & (1 << i)) != 0)
                parts.Add(i.ToString());

        return string.Join(",", parts);
    }

    private static Bounds Bounds(GameObject go)
    {
        var box = new Bounds();
        var any = false;
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { box = renderer.bounds; any = true; }
            else box.Encapsulate(renderer.bounds);
        }

        return box;
    }
}
