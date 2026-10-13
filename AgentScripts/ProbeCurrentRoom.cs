using System.Text;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

/// <summary>
///     Reports the props currently in the studio's bathroom, with their clearance to all four walls.
/// </summary>
/// <remarks>
///     READ-ONLY, AND IT MOVES NOTHING. The placement harness re-places the room with a known seed, so it can
///     only ever describe a room IT made; this describes the one that is on screen, which is what the user is
///     looking at after pressing Place themselves.
/// </remarks>
public static class ProbeCurrentRoom
{
    private const string RoomType = "Bathroom";

    public static string Run()
    {
        if (!PropStudioScene.IsOpen)
            return "REFUSED: the active scene is not Prop Studio; nothing was touched";

        GameObject staged = null;
        foreach (var candidate in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (candidate != null && candidate.name.EndsWith("_Stage", System.StringComparison.Ordinal))
            {
                staged = candidate;
                break;
            }
        }

        if (staged == null)
            return "no staged building ('*_Stage') in Prop Studio";

        var session = RoomPropPlacementTool.Adopt(staged, RoomPropPlacementTool.DefaultCellSize);
        RoomScan.RoomCandidate room = null;
        foreach (var r in session.Rooms)
            if (string.Equals(r.RoomName, RoomType, System.StringComparison.OrdinalIgnoreCase))
                room = r;

        if (room == null)
            return "no " + RoomType + " room in the staged building";

        var root = staged.transform;
        var a = room.ToWorld(root, Vector3.zero);
        var b = room.ToWorld(root, new Vector3(room.Interior.width, 0f, room.Interior.height));
        var minX = Mathf.Min(a.x, b.x);
        var maxX = Mathf.Max(a.x, b.x);
        var minZ = Mathf.Min(a.z, b.z);
        var maxZ = Mathf.Max(a.z, b.z);

        var sb = new StringBuilder(2048);
        sb.AppendLine($"CURRENT ROOM  {room.Label}  floorY={room.FloorY:F3}");
        sb.AppendLine($"  measured plan x=[{minX:F3}..{maxX:F3}] z=[{minZ:F3}..{maxZ:F3}]  " +
                      $"(the door is on -X at z {room.Doorways[0].Position.y + room.Interior.yMin:F2})");
        sb.AppendLine("prop                     size (x, y, z)        floorClr      -X      +X      -Z      +Z");

        var container = RoomPropPlacementTool.FindRoomFolder(session, room);
        if (container == null)
            return sb.Append("no placement folder — the room is empty").ToString();

        foreach (Transform child in container)
        {
            var renderers = child.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                continue;

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            sb.AppendLine($"{child.name,-24} " +
                          $"({bounds.size.x:F2}, {bounds.size.y:F2}, {bounds.size.z:F2})  " +
                          $"{bounds.min.y - room.FloorY,8:F3} " +
                          $"{bounds.min.x - minX,7:F3} {maxX - bounds.max.x,7:F3} " +
                          $"{bounds.min.z - minZ,7:F3} {maxZ - bounds.max.z,7:F3}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
