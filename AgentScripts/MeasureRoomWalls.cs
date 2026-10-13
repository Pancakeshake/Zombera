using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

/// <summary>
///     Measures each wall's finished interior face against the room volume's bound, for the building already
///     staged in Prop Studio.
/// </summary>
/// <remarks>
///     <para>
///     The floor already proved that a <c>RoomVolume</c>'s bounds are not the finished surfaces: its plane sat
///     0.100 below the floor mesh, so every prop was placed inside the floor. The walls are the same question
///     in the other axis, and the answer decides whether seating a prop <c>WallBackGap</c> off the VOLUME's
///     bound puts it against the plaster or inside it.
///     </para>
///     <para>
///     PASS ROOM-LOCAL COORDINATES TO <c>ToWorld</c>, NOT BUILDING-LOCAL ONES. It adds the room's own corner
///     itself, so passing the interior's building-local max lands the probe a whole room out — measured, that
///     is why both an earlier raycast version and its mesh-bounds replacement reported nothing at all: they
///     were probing empty space outside the building, not a wall without colliders.
///     </para>
///     <para>
///     Read from MESH BOUNDS, so it does not care whether the wall's collider is active on a staged prefab.
///     Renamed to <c>RoomWallProbe</c> when this earns a place in the tool; for now it is a diagnostic.
///     </para>
/// </remarks>
public static class MeasureRoomWalls
{
    private const string RoomType = "Bathroom";

    public static string Run()
    {
        if (!PropStudioScene.IsOpen)
            return "REFUSED: the active scene is not Prop Studio; nothing was touched";

        GameObject staged = null;
        foreach (var candidate in SceneManager.GetActiveScene().GetRootGameObjects())
            if (candidate.name.EndsWith("_Stage"))
            {
                staged = candidate;
                break;
            }

        if (staged == null)
            return "no staged building ('*_Stage') in the studio";

        var session = RoomPropPlacementTool.Adopt(staged, RoomPropPlacementTool.DefaultCellSize);
        var room = FindRoom(session, RoomType);
        if (room == null)
            return "no " + RoomType + " room in the staged building";

        var root = staged.transform;
        var w = room.Interior.width;
        var h = room.Interior.height;

        var sb = new StringBuilder(1024);
        sb.AppendLine($"ROOM {room.Label}  interior={room.Interior}  floorY={room.FloorY:F3}");
        sb.AppendLine("wall   volume bound   innermost mesh face    INSET (bound - face)   mesh");
        sb.AppendLine();

        AppendWall(sb, room, root, "+X", w, h * 0.5f);
        AppendWall(sb, room, root, "-X", 0f, h * 0.5f);
        AppendWall(sb, room, root, "+Z", w * 0.5f, h);
        AppendWall(sb, room, root, "-Z", w * 0.5f, 0f);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     The innermost WALL MESH face on one bound line, and how far inside the bound it sits.
    /// </summary>
    /// <param name="localX">Room-local X of the bound line, i.e. 0..width.</param>
    /// <param name="localZ">Room-local Z of the bound line, i.e. 0..height.</param>
    private static void AppendWall(
        StringBuilder sb, RoomScan.RoomCandidate room, Transform root, string label,
        float localX, float localZ)
    {
        var bound = room.ToWorld(root, new Vector3(localX, 0f, localZ));

        var face = float.NaN;
        var name = "nothing";
        var candidates = 0;
        var inward = label is "+X" or "+Z";

        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            var b = r.bounds;

            // Wall-like only: a floor or ceiling spans the room and is short in Y, and a piece that does not
            // stand on this bound line in plan is a different wall entirely.
            if (b.size.y < 1f)
                continue;

            // A WALL IS THIN ACROSS THE AXIS IT FACES. Without this the foundation slab matches every bound
            // line — it spans the whole building — and its building-wide edge is reported as a whole-room
            // inset (measured: 3.000 m on all four walls, all of them SM_Foundation).
            var thinAcross = label is "+X" or "-X" ? b.extents.x <= 0.5f : b.extents.z <= 0.5f;
            if (!thinAcross)
                continue;

            if (Mathf.Abs(b.center.x - bound.x) > b.extents.x + 0.05f ||
                Mathf.Abs(b.center.z - bound.z) > b.extents.z + 0.05f)
                continue;

            candidates++;

            var edge = label switch
            {
                "+X" => b.min.x,
                "-X" => b.max.x,
                "+Z" => b.min.z,
                _ => b.max.z,
            };

            if (float.IsNaN(face) || (inward ? edge < face : edge > face))
            {
                face = edge;
                name = r.transform.name;
            }
        }

        if (float.IsNaN(face))
        {
            sb.AppendLine($"{label,-5}   no wall-like mesh on this line ({candidates} candidate(s))");
            return;
        }

        var boundCoord = label is "+X" or "-X" ? bound.x : bound.z;
        var inset = inward ? boundCoord - face : face - boundCoord;

        sb.AppendLine($"{label,-5} {boundCoord,12:F3} {face,20:F3} {inset,20:F3}   {name}");
    }

    private static RoomScan.RoomCandidate FindRoom(RoomPropPlacementTool.Session session, string type)
    {
        foreach (var room in session.Rooms)
            if (string.Equals(room.RoomName, type, System.StringComparison.OrdinalIgnoreCase))
                return room;

        return null;
    }
}
