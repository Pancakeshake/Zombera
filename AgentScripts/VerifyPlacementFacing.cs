using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Places a room and reports, per prop, whether it FACES INTO the room and whether it is SEATED
///     against its wall rather than embedded in it. Both are computed from the prop's pivot and thickness
///     rather than from its full bounds, because the bounds include the tank and handle that legitimately
///     reach further back than the body.
/// </summary>
public static class VerifyPlacementFacing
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

        // The room's centre, in the frame the props live in.
        var centre = new Vector3(room.Interior.width * 0.5f, 0f, room.Interior.height * 0.5f);

        var container = RoomPropPlacementTool.FindRoomFolder(session, room);
        if (container == null)
            return sb.ToString() + "\nno room folder";

        sb.AppendLine("prop                 yaw   front dot(centre)   verdict   " +
                      "pivot->wall gap   depth halfSpan");

        foreach (Transform child in container)
        {
            var yaw = child.rotation.eulerAngles.y;

            // The prop's own forward, which is its local +Z.
            var forward = child.rotation * Vector3.forward;

            // ROOM-LOCAL, which is the frame the room rectangle and the placer both work in. Using the
            // child's WORLD pivot against a room-local centre mixes two frames and reports nonsense.
            var pivot = child.localPosition;
            var toCentre = new Vector3(centre.x - pivot.x, 0f, centre.z - pivot.z);

            var dot = toCentre.sqrMagnitude > 0.0001f
                ? Vector3.Dot(forward.normalized, toCentre.normalized)
                : 0f;

            var verdict = dot > 0.5f ? "FACES IN " : dot < -0.5f ? "FACES OUT" : "sideways ";

            // Distance from the pivot to whichever wall it is nearest, and its depth half-span, so a prop
            // sitting in the wall shows as a gap smaller than its half-span.
            var gx = Mathf.Min(pivot.x, room.Interior.width - pivot.x);
            var gz = Mathf.Min(pivot.z, room.Interior.height - pivot.z);
            var wallGap = Mathf.Min(gx, gz);

            var rs = child.GetComponentsInChildren<Renderer>(true);
            var b = new Bounds(child.position, Vector3.zero);
            for (var i = 0; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

            var depthSpan = Mathf.Min(b.size.x, b.size.z);
            var halfSpan = depthSpan * 0.5f;

            sb.AppendLine($"{child.name,-20} {yaw,5:F0}  {dot,7:F2}          {verdict}  " +
                          $"{wallGap,8:F3}          {halfSpan,7:F3}");
        }

        sb.AppendLine();
        sb.AppendLine("A prop is seated when pivot->wall gap is roughly its half-span (minus the mount " +
                      "height for wall clutter). gap well under half-span means it is inside the wall.");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
