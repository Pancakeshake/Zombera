using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Stages a building, places one room's props, and leaves the result in the scene framed for a camera
///     capture. Unlike the arithmetic diagnostics, this shows what actually renders.
/// </summary>
public static class StagePropPlacementForView
{
    private const string Building =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x4/" +
        "Residential_1_Bedroom_4x4.prefab";

    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(1024);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);
        var session = RoomPropPlacementTool.Stage(
            Building, RoomPropPlacementTool.DefaultCellSize, clearPrevious: true);

        if (session?.Root == null || palette == null)
            return "stage or palette failed";

        RoomScan.RoomCandidate room = null;
        foreach (var r in session.Rooms)
            if (string.Equals(r.RoomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
            {
                room = r;
                break;
            }

        if (room == null)
            return "no bathroom";

        var result = RoomPropPlacementTool.Place(session, room, palette, true);
        sb.AppendLine($"Place ok={result.Ok} placed={result.Placed}");

        // The panel's own plan-view path, so what is captured is what "Frame In Scene" produces.
        var panel = new RoomPropPlacementPanel();
        panel.Load();
        panel.AdoptForDiagnostics(session, room, palette);
        panel.ApplyRoofVisibilityForDiagnostics();
        panel.FrameRoomForDiagnostics();

        sb.AppendLine("framed top-down with roof hidden, via the panel's own code");
        Debug.Log(sb.ToString());

        // Deliberately NOT discarded: the caller captures the scene view, then discards.
        return sb.ToString();
    }

    public static string Cleanup()
    {
        RoomPropPlacementTool.Discard();
        return "discarded";
    }
}
