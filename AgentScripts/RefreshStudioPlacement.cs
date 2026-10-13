using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

/// <summary>
///     Refreshes the studio the way the tool itself does: adopt the building that is ALREADY staged,
///     clear placed, then place.
/// </summary>
/// <remarks>
///     <para>
///     IT NEVER STAGES. Staging instantiates a second building at the same origin, so a diagnostic and a
///     hand-made reference end up interpenetrating and every prop reads as overlapping and mis-faced —
///     measured: three copies of the same building at the origin with identical bounds.
///     </para>
///     <para>
///     IT REFUSES unless Prop Studio is the ACTIVE scene, so it can never act on a generated world, and it
///     never creates, opens or saves a scene.
///     </para>
/// </remarks>
public static class RefreshStudioPlacement
{
    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    private const string RoomType = "Bathroom";

    /// <summary>How far to slide a staged copy clear of anything already occupying the origin.</summary>
    private const float ClearOffset = 30f;

    public static string Run()
    {
        if (!PropStudioScene.IsOpen)
            return "REFUSED: the active scene is not Prop Studio; nothing was touched";

        var scene = SceneManager.GetActiveScene();
        var staged = FindStaged(scene);
        if (staged == null)
            return "no staged building ('*_Stage') in the studio to place into";

        var sb = new StringBuilder(1024);
        sb.AppendLine(ReportSharing(staged.transform, scene));

        var session = RoomPropPlacementTool.Adopt(staged, RoomPropPlacementTool.DefaultCellSize);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);
        if (session == null || palette == null)
            return sb.ToString() + "adopt or palette load failed";

        var room = FindRoom(session, RoomType);
        if (room == null)
            return sb.ToString() + "no " + RoomType + " room in the staged building";

        // THE CANONICAL FLOW, in the order the panel performs it.
        RoomPropPlacementTool.ClearPlaced(session, room);
        var result = RoomPropPlacementTool.Place(session, room, palette, true, 0);

        sb.AppendLine($"cleared placed, then placed: ok={result.Ok} count={result.Placed} ({result.Reason})");
        sb.AppendLine("the scene was NOT saved");
        return sb.ToString();
    }

    private static GameObject FindStaged(Scene scene)
    {
        foreach (var root in scene.GetRootGameObjects())
            if (root.name.EndsWith("_Stage"))
                return root;

        return null;
    }

    private static RoomScan.RoomCandidate FindRoom(RoomPropPlacementTool.Session session, string type)
    {
        foreach (var room in session.Rooms)
            if (string.Equals(room.RoomName, type, System.StringComparison.OrdinalIgnoreCase))
                return room;

        return null;
    }

    /// <summary>
    ///     Reports any root sharing the staged building's space — and MOVES NOTHING.
    /// </summary>
    /// <remarks>
    ///     An earlier version slid the building aside automatically. That was wrong twice over: it relocated
    ///     objects the user may have arranged deliberately for comparison, and it could not tell a stale
    ///     overlap from a deliberate one, so it slid again on every run. Position is the user's to set; this
    ///     only says what it found.
    /// </remarks>
    private static string ReportSharing(Transform staged, Scene scene)
    {
        var mine = WorldBounds(staged.gameObject);
        if (!mine.HasValue)
            return "the staged building has no renderers, so nothing could be compared";

        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.transform == staged)
                continue;

            var other = WorldBounds(root);
            if (!other.HasValue || !mine.Value.Intersects(other.Value))
                continue;

            return $"NOTE: '{staged.name}' shares space with '{root.name}' — NOT moved; if that is unwanted, " +
                   "move one of them by hand";
        }

        return $"'{staged.name}' is clear of every other root";
    }

    private static Bounds? WorldBounds(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return null;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return bounds;
    }
}
