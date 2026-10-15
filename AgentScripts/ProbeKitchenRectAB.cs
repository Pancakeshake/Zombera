// A/B on the ONE input the parity fix changes: the rectangle the fitted kitchen is planned against.
//
// Both runs go through RoomPropPlacementTool.Place — the single entry point the generator and the placement
// panel now share — and differ only in RoomCandidate.Interior:
//   MEASURED  = the volume's bounds pulled in to the wall faces. What the panel has always used, and what the
//               generator now uses.
//   AUTHORED  = the volume's bounds verbatim. What the generator used before the fix.
//
// Openings are left empty in BOTH, so the comparison isolates the rectangle and nothing else. The point is to
// check whether the 0.1 m shrink changed the run's shape — in particular whether it introduced overlapping
// wall cupboards.
//
// Read-only apart from the preview scene it creates. Writes artifacts/kitchen-rect-ab.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class ProbeKitchenRectAB
{
    private const string PrefabPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x3/" +
        "Residential_1_Bedroom_5x3_4.prefab";

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    /// <summary>Two pieces whose centres are closer than this are standing in the same place.</summary>
    private const float OverlapDistance = 0.05f;

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);

        if (prefab == null) return "no prefab at " + PrefabPath;
        if (palette == null) return "no palette at " + PalettePath;

        var preview = EditorSceneManager.NewPreviewScene();
        try
        {
            var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var volume = FindKitchenVolume(root);
            if (volume == null) return "no Kitchen RoomVolume in " + PrefabPath;

            var authored = Rect.MinMaxRect(
                volume.boundsMin.x, volume.boundsMin.z, volume.boundsMax.x, volume.boundsMax.z);

            var insets = new float[RoomWallProbe.WallCount];
            var measured = RoomWallProbe.ResolveInterior(
                root.transform, authored, volume.boundsMin.y, insets, out var wallsMeasured);

            sb.AppendLine($"Kitchen volume '{volume.name}', walls measured {wallsMeasured}/4");
            sb.AppendLine($"  authored {authored.width:F3} x {authored.height:F3} m");
            sb.AppendLine($"  measured {measured.width:F3} x {measured.height:F3} m");
            sb.AppendLine();

            var session = new RoomPropPlacementTool.Session { Root = root };
            Measure(sb, "AUTHORED (generator, pre-fix)", session, volume, authored, palette);
            Measure(sb, "MEASURED (panel + generator, post-fix)", session, volume, measured, palette);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        File.WriteAllText("artifacts/kitchen-rect-ab.txt", sb.ToString());
        return sb.ToString();
    }

    private static void Measure(
        StringBuilder sb, string label, RoomPropPlacementTool.Session session, RoomVolume volume,
        in Rect interior, RoomPropPalette palette)
    {
        var candidate = new RoomScan.RoomCandidate
        {
            Volume = volume,
            RoomName = volume.roomName,
            Interior = interior,
            FloorY = volume.boundsMin.y,
            CellsX = Mathf.Max(1, Mathf.CeilToInt(interior.width / 3f - 0.001f)),
            CellsZ = Mathf.Max(1, Mathf.CeilToInt(interior.height / 3f - 0.001f)),
            Doorways = new List<RoomDoorway>(0),
            Windows = new List<RoomWindow>(0),
        };

        // A FIXED SEED, so the two runs differ only by the rectangle. Through Place, which is what the
        // generator now calls too — the fitted branch is inside it, keyed on palette.fittedRun.
        var result = RoomPropPlacementTool.Place(session, candidate, palette, false, 4242);

        sb.AppendLine($"--- {label} ---");
        sb.AppendLine($"  ok={result.Ok}  placed={result.Placed}");
        sb.AppendLine($"  {result.Reason}");

        var folder = FindKitchenFolder(session.Root.transform);
        if (folder == null)
        {
            sb.AppendLine("  no kitchen folder was created.");
            sb.AppendLine();
            return;
        }

        // EVERY PLACED PIECE, by pivot, so two pieces in the same place are visible as two identical rows.
        var seen = new List<(string Name, Vector3 Pivot)>(64);
        for (var i = 0; i < folder.childCount; i++)
        {
            var child = folder.GetChild(i);
            seen.Add((child.name, child.position));
        }

        var clashes = 0;
        for (var i = 0; i < seen.Count; i++)
            for (var j = i + 1; j < seen.Count; j++)
            {
                if (Vector3.Distance(seen[i].Pivot, seen[j].Pivot) > OverlapDistance)
                    continue;

                clashes++;
                sb.AppendLine($"  !! '{seen[i].Name}' and '{seen[j].Name}' share a pivot " +
                              $"({seen[i].Pivot.x:F3}, {seen[i].Pivot.y:F3}, {seen[i].Pivot.z:F3})");
            }

        sb.AppendLine($"  {seen.Count} piece(s), {clashes} coincident pair(s).");
        sb.AppendLine();
    }

    private static RoomVolume FindKitchenVolume(GameObject root)
    {
        var volumes = root.GetComponentsInChildren<RoomVolume>(true);
        for (var i = 0; i < volumes.Length; i++)
            if (volumes[i] != null && !string.IsNullOrEmpty(volumes[i].roomName) &&
                volumes[i].roomName.IndexOf("Kitchen", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return volumes[i];

        return null;
    }

    private static Transform FindKitchenFolder(Transform root)
    {
        var layouts = root.Find(RoomObjectHierarchy.RootName);
        if (layouts == null)
            return null;

        for (var i = 0; i < layouts.childCount; i++)
        {
            var typeFolder = layouts.GetChild(i);
            if (typeFolder.name.IndexOf("Kitchen", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            if (typeFolder.childCount > 0)
                return typeFolder.GetChild(typeFolder.childCount - 1);
        }

        return null;
    }
}
