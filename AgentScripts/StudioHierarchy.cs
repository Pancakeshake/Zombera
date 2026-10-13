using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Reports the staged building's top-level hierarchy and what the plan-view roof hiding does to it.
/// </summary>
public static class StudioHierarchy
{
    private const string Building =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6.prefab";

    public static string Run()
    {
        var sb = new StringBuilder(2048);

        var session = RoomPropPlacementTool.Stage(
            Building, RoomPropPlacementTool.DefaultCellSize, true, out var message);
        if (session?.Root == null)
            return "stage failed: " + message;

        sb.AppendLine("children of staged root (before):");
        foreach (Transform c in session.Root.transform)
            sb.AppendLine($"  {c.name}{(c.gameObject.activeSelf ? "" : "   [inactive]")}");

        var hid = RoomPropPlacementTool.HideRoofAndCeiling(session);
        sb.AppendLine();
        sb.AppendLine($"HideRoofAndCeiling -> hid {hid}");

        sb.AppendLine("children of staged root (after):");
        foreach (Transform c in session.Root.transform)
            sb.AppendLine($"  {c.name}{(c.gameObject.activeSelf ? "" : "   [HIDDEN]")}");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
