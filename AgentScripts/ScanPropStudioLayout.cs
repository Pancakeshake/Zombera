using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

/// <summary>
///     Dumps the furniture actually present in (a) the building the Prop Studio scene has staged and (b)
///     every saved layout prefab on disk, in the vocabulary the placement tool uses: RoomLayouts root,
///     room-type folder, room-instance folder, furniture leaf.
///
///     Read-only. Writes artifacts/prop-studio-scan.txt and returns a short summary — the detail is far too
///     large for a tool result, and the caller reads the file.
/// </summary>
public static class ScanPropStudioLayout
{
    private const string StudioBuilding =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6_2.prefab";

    private const string LayoutRoot = "Assets/02_Shared/Prefabs/Prop_Placement";

    private const string OutFile = "artifacts/prop-studio-scan.txt";

    public static string Run()
    {
        var sb = new StringBuilder(64 * 1024);

        sb.AppendLine("=== 1. STUDIO BUILDING: " + StudioBuilding);
        var building = AssetDatabase.LoadAssetAtPath<GameObject>(StudioBuilding);
        if (building == null)
            sb.AppendLine("  !! could not load");
        else
        {
            sb.AppendLine($"  root children: {building.transform.childCount}");
            DumpRoomVolumes(sb, building.transform);
            DumpLayouts(sb, building.transform);
        }

        sb.AppendLine();
        sb.AppendLine("=== 2. SAVED LAYOUT PREFABS under " + LayoutRoot);
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { LayoutRoot }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            sb.AppendLine();
            sb.AppendLine("--- " + path);
            var authoring = prefab.GetComponent<Zombera.Editor.RoomPropLayoutAuthoring>();
            if (authoring != null)
                sb.AppendLine($"    tag: room={authoring.roomTypeName} cells={authoring.cellsX}x{authoring.cellsZ} " +
                              $"hand={authoring.handAdjusted} wall={authoring.authoredDoorWall} " +
                              $"variant={authoring.variantLabel}");

            var t = prefab.transform;
            sb.AppendLine($"    children: {t.childCount}");
            for (var i = 0; i < t.childCount; i++)
                DumpLeaf(sb, t.GetChild(i), "      ");
        }

        var full = Path.GetFullPath(OutFile);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? ".");
        File.WriteAllText(full, sb.ToString());

        return $"wrote {OutFile} ({sb.Length} chars)\n" +
               $"studio building loaded={building != null}\n" +
               "read the file for the layout dump";
    }

    /// <summary>Every RoomVolume in the prefab: the authoritative room record.</summary>
    private static void DumpRoomVolumes(StringBuilder sb, Transform root)
    {
        var volumes = root.GetComponentsInChildren<RoomVolume>(true);
        sb.AppendLine($"  RoomVolume components: {volumes.Length}");
        foreach (var v in volumes)
        {
            var centre = (v.boundsMin + v.boundsMax) * 0.5f;
            sb.AppendLine($"    {v.roomName,-12} L{v.floorIndex}  " +
                          $"min=({v.boundsMin.x:F2},{v.boundsMin.y:F2},{v.boundsMin.z:F2}) " +
                          $"max=({v.boundsMax.x:F2},{v.boundsMax.y:F2},{v.boundsMax.z:F2}) " +
                          $"size=({v.Width:F2}x{v.Depth:F2}) centre=({centre.x:F2},{centre.z:F2})");
        }
    }

    /// <summary>The RoomLayouts subtree: room-type folder, room-instance folder, furniture leaves.</summary>
    private static void DumpLayouts(StringBuilder sb, Transform root)
    {
        var layouts = root.Find(Zombera.Editor.RoomObjectHierarchy.RootName);
        if (layouts == null)
        {
            sb.AppendLine("  RoomLayouts: ABSENT — the staged building carries no furniture");
            return;
        }

        sb.AppendLine($"  RoomLayouts: {layouts.childCount} room-type folder(s)");
        for (var i = 0; i < layouts.childCount; i++)
        {
            var typeFolder = layouts.GetChild(i);
            sb.AppendLine($"    [{typeFolder.name}] {typeFolder.childCount} room folder(s)");
            for (var j = 0; j < typeFolder.childCount; j++)
            {
                var roomFolder = typeFolder.GetChild(j);
                sb.AppendLine($"      {roomFolder.name}  localPos={Fmt(roomFolder.localPosition)} " +
                              $"children={roomFolder.childCount}");
                for (var k = 0; k < roomFolder.childCount; k++)
                    DumpLeaf(sb, roomFolder.GetChild(k), "        ");
            }
        }
    }

    /// <summary>One furniture object: its source prefab, local transform, and any nested children.</summary>
    private static void DumpLeaf(StringBuilder sb, Transform t, string indent)
    {
        var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
        var sourcePath = source == null ? "<not a prefab instance>" : AssetDatabase.GetAssetPath(source);

        sb.AppendLine($"{indent}{t.name}  pos={Fmt(t.localPosition)} " +
                      $"rotY={t.localEulerAngles.y:F1}  src={sourcePath}");

        if (t.childCount > 0 && t.childCount <= 6)
            for (var i = 0; i < t.childCount; i++)
                DumpLeaf(sb, t.GetChild(i), indent + "  ");
    }

    private static string Fmt(Vector3 v) => $"({v.x:F2},{v.y:F2},{v.z:F2})";
}
