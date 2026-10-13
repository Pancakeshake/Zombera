using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Places a room through the tool and prints the resulting hierarchy, so the shared
///     RoomLayouts &gt; RoomType &gt; Room shape can be confirmed rather than assumed.
/// </summary>
public static class VerifyRoomHierarchy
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
            return "stage or palette failed: " + (palette == null ? "no palette" : "no session");

        RoomScan.RoomCandidate room = null;
        foreach (var r in session.Rooms)
            if (r.RoomName == "Bathroom") { room = r; break; }

        if (room == null)
            return "no bathroom";

        var result = RoomPropPlacementTool.Place(session, room, palette, true);
        sb.AppendLine($"Place ok={result.Ok} placed={result.Placed}");

        sb.AppendLine();
        sb.AppendLine("HIERARCHY:");
        Dump(session.Root.transform, sb, 0);

        // And the save path must find that same folder without creating one.
        var found = RoomPropPlacementTool.FindRoomFolder(session, room);
        sb.AppendLine();
        sb.AppendLine($"FindRoomFolder -> {(found == null ? "NULL" : found.name)}");
        sb.AppendLine($"folder depth under root: {Depth(found, session.Root.transform)}");

        var imported = RoomPropPlacementTool.SavePlacementToPrefab(
            session, room, palette,
            "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/3x6",
            "HierarchyProbe", handAdjusted: true, overwrite: true);
        sb.AppendLine($"save -> {imported}");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Dump(Transform t, StringBuilder sb, int depth)
    {
        sb.Append(new string(' ', depth * 2)).Append("- ").Append(t.name).AppendLine();
        if (depth >= 3)
            return;

        foreach (Transform c in t)
            Dump(c, sb, depth + 1);
    }

    private static int Depth(Transform t, Transform root)
    {
        var d = 0;
        while (t != null && t != root) { t = t.parent; d++; }
        return d;
    }
}
