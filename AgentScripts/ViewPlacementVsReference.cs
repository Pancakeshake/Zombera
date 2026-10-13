using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Puts MY placement and a hand-authored reference layout side by side in one top-down view, so a
///     single capture shows what actually renders rather than only the arithmetic.
/// </summary>
/// <remarks>
///     The reference is instanced OUTSIDE the building, offset toward -Z, because the layouts are authored
///     in a centred room frame: dropping one at the room's centre aligns it with a room of the same
///     footprint. The roof is hidden through the panel's own path, or a top-down view shows only roof.
/// </remarks>
public static class ViewPlacementVsReference
{
    private const string Building =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x5/" +
        "Residential_1_Bedroom_5x5.prefab";

    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    private const string Reference =
        "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/3x6/BathroomLayout_C.prefab";

    /// <summary>How far toward -Z the reference is dropped, clear of the building.</summary>
    private const float ReferenceOffset = 11f;

    public static string Run()
    {
        var sb = new StringBuilder(1024);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);
        var session = RoomPropPlacementTool.Stage(
            Building, RoomPropPlacementTool.DefaultCellSize, true, out var studio);

        if (session?.Root == null || palette == null)
            return "stage or palette failed: " + studio;

        RoomScan.RoomCandidate room = null;
        foreach (var r in session.Rooms)
            if (string.Equals(r.RoomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
            {
                room = r;
                break;
            }

        if (room == null)
            return "no bathroom in the 5x5";

        // Seed 0 is what the tool itself places with, so this is the layout a user sees.
        var result = RoomPropPlacementTool.Place(session, room, palette, true, 0);
        sb.AppendLine($"MINE  ok={result.Ok} placed={result.Placed}");

        var corner = room.ToWorld(session.Root.transform, Vector3.zero);
        var centre = new Vector3(
            corner.x + room.Interior.width * 0.5f, room.FloorY,
            corner.z + room.Interior.height * 0.5f);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Reference);
        if (prefab == null)
        {
            sb.AppendLine("no reference prefab at " + Reference);
            return sb.ToString();
        }

        var reference = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        reference.name = "REFERENCE_" + prefab.name;
        reference.transform.position = centre + new Vector3(0f, 0f, -ReferenceOffset);
        sb.AppendLine($"REFERENCE {prefab.name} at {reference.transform.position}");

        var panel = new RoomPropPlacementPanel();
        panel.Load();
        panel.AdoptForDiagnostics(session, room, palette);
        panel.ApplyRoofVisibilityForDiagnostics();

        _mineCentre = centre;
        sb.AppendLine(FrameMine() ? "framed TIGHT on the bathroom" : "NO SCENE VIEW to frame");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static Vector3 _mineCentre;

    /// <summary>
    ///     Re-frames to show the bathroom and the reference together, without re-staging: the props from
    ///     <see cref="Run"/> are still in the scene, so one script run yields both captures.
    /// </summary>
    public static string FrameBoth()
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null)
            return "NO SCENE VIEW to frame";

        var pivot = new Vector3(_mineCentre.x, _mineCentre.y, _mineCentre.z - ReferenceOffset * 0.5f);
        Apply(view, pivot, 9f);
        return $"framed BOTH (pivot z={pivot.z:F1}, size 9)";
    }

    public static string Cleanup()
    {
        foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (go != null && go.name.StartsWith("REFERENCE_"))
                Object.DestroyImmediate(go);

        RoomPropPlacementTool.Discard();
        return "reference removed and session discarded";
    }

    /// <summary>
    ///     Frames the bathroom alone. Tight enough that a 0.34 m toilet is ~30 px across, which is what it
    ///     takes to see which way its bowl points — a whole-building view cannot show facing at all.
    /// </summary>
    private static bool FrameMine()
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null)
            return false;

        Apply(view, _mineCentre, 4f);
        return true;
    }

    private static void Apply(SceneView view, Vector3 pivot, float size)
    {
        view.orthographic = true;
        view.pivot = pivot;
        view.size = size;
        view.rotation = Quaternion.Euler(90f, 0f, 0f);
        view.Repaint();
    }
}
