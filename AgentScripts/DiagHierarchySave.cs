using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Narrows down a NullReferenceException inside the save path by reporting each value it touches.
/// </summary>
public static class DiagHierarchySave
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

        RoomPropPlacementTool.Place(session, room, palette, true);

        sb.AppendLine("HIERARCHY:");
        Dump(session.Root.transform, sb, 0);

        var folder = RoomPropPlacementTool.FindRoomFolder(session, room);
        sb.AppendLine($"FindRoomFolder -> {(folder == null ? "NULL" : folder.name)}");
        if (folder == null)
            return sb.ToString();

        sb.AppendLine($"folder childCount  = {folder.childCount}");
        sb.AppendLine($"folder parent      = {(folder.parent == null ? "NULL" : folder.parent.name)}");
        sb.AppendLine($"palette asset path = {AssetDatabase.GetAssetPath(palette)}");
        sb.AppendLine($"room.RoomName      = {room.RoomName}");
        sb.AppendLine($"room.Cells         = {room.CellsX}x{room.CellsZ}");

        var existing = folder.GetComponent<RoomPropLayoutAuthoring>();
        sb.AppendLine($"existing authoring = {(existing == null ? "none" : "present")}");

        var added = folder.gameObject.AddComponent<RoomPropLayoutAuthoring>();
        sb.AppendLine($"AddComponent       = {(added == null ? "NULL" : "ok")}");
        if (added != null)
        {
            added.roomTypeName = room.RoomName;
            sb.AppendLine("assigned roomTypeName ok");
        }

        // Leave the probe component off the scene object again.
        if (added != null)
            Object.DestroyImmediate(added);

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
}
