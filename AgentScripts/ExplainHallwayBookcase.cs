// WHY IS THE HALLWAY BOOKCASE 6.9 cm INTO THE WALL?
//
// Reports, for the one bookcase in the open scene, both sides of the question without modifying anything:
//
//   A. THE GEOMETRY AS BUILT — the bookcase's own faces, the room folder it hangs under, and the wall
//      renderers it overlaps, so the penetration is a number rather than an impression.
//   B. THE PALETTE AS AUTHORED — the Hallway palette's entry for that prefab: wallBackGap, behindPivot, the
//      depth bounds and frontIsNegativeZ. Those are the numbers the placer seats it with, so if the seat is
//      wrong the fault is either in them or in how they are applied.
//
// Read-only: nothing is moved, saved or re-placed. Writes artifacts/hallway-bookcase.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ExplainHallwayBookcase
{
    private const string Token = "Bookcase";
    private const string PaletteName = "Hallway_RoomPropPalette";
    private const string FolderRoot = "RoomLayouts";

    public static string Run()
    {
        var report = new StringBuilder(8192);
        var scene = SceneManager.GetActiveScene();
        report.AppendLine($"scene: {scene.path}");
        report.AppendLine();

        var bookcase = FindBookcase(scene);
        if (bookcase == null)
            return Fail("no bookcase found in the open scene", report);

        var roomFolder = FindAncestor(bookcase, "Hallway");
        var stageRoot = roomFolder != null ? FindStageRoot(roomFolder) : null;

        report.AppendLine("--- A. AS BUILT");
        report.AppendLine($"    bookcase   {bookcase.name}");
        report.AppendLine($"    room folder {(roomFolder == null ? "?" : roomFolder.name)}  " +
                          $"world {(roomFolder == null ? Vector3.zero : roomFolder.position):F4}");

        if (!TryBounds(bookcase.gameObject, out var piece))
            return Fail("the bookcase has no renderers", report);

        report.AppendLine($"    bounds   centre {piece.center:F4}  size {piece.size:F4}");
        report.AppendLine($"             x[{piece.min.x:F4},{piece.max.x:F4}] y[{piece.min.y:F4},{piece.max.y:F4}] " +
                          $"z[{piece.min.z:F4},{piece.max.z:F4}]");

        if (roomFolder != null)
        {
            var localCentre = roomFolder.InverseTransformPoint(piece.center);
            report.AppendLine($"    room-local centre {localCentre:F4}   " +
                              $"back face at room-local z {(localCentre.z - piece.size.z * 0.5f):F4} (yaw " +
                              $"{bookcase.localEulerAngles.y:F0})");
        }

        ReportWalls(stageRoot, piece, report);
        ReportPalette(bookcase.name, report);

        File.WriteAllText("artifacts/hallway-bookcase.txt", report.ToString());
        return report.ToString();
    }

    private static void ReportWalls(Transform stageRoot, in Bounds piece, StringBuilder report)
    {
        if (stageRoot == null)
            return;

        report.AppendLine("    walls it reaches into:");
        var any = false;

        foreach (var renderer in stageRoot.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer.name.IndexOf("Wall", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            if (!piece.Intersects(renderer.bounds))
                continue;

            any = true;
            var wall = renderer.bounds;
            report.AppendLine($"      {renderer.name,-24} x[{wall.min.x:F4},{wall.max.x:F4}] " +
                              $"z[{wall.min.z:F4},{wall.max.z:F4}]   past the face " +
                              $"{Overlap(piece, wall) * 100f:F1} cm");
        }

        if (!any)
            report.AppendLine("      (none — the bookcase is clear)");
    }

    private static void ReportPalette(string prefabName, StringBuilder report)
    {
        report.AppendLine();
        report.AppendLine("--- B. THE PALETTE AS AUTHORED");

        var palette = LoadPalette();
        if (palette == null)
        {
            report.AppendLine($"    {PaletteName} not found");
            return;
        }

        report.AppendLine($"    {palette.name}  roomType {palette.roomTypeName}  " +
                          $"wallBackGap {palette.wallBackGap:F4}  fittedRun {palette.fittedRun}");

        var found = false;
        foreach (var e in palette.entries)
        {
            if (e == null || e.prefabName != prefabName)
                continue;

            found = true;
            report.AppendLine($"    {e.prefabName}");
            report.AppendLine($"      run {e.run:F4}  alongRun [{e.minAlongRun:F4},{e.maxAlongRun:F4}]");
            report.AppendLine($"      depth [{e.minDepth:F4},{e.maxDepth:F4}]  behindPivot {e.behindPivot:F4}  " +
                              $"belowPivot {e.belowPivot:F4}");
            report.AppendLine($"      role {e.role}  wallBacked {e.wallBacked}  freestanding {e.freestanding}  " +
                              $"frontIsNegativeZ {e.frontIsNegativeZ}  enabled {e.enabled}");
            report.AppendLine($"      DEPTH OF THE PIECE {e.maxDepth - e.minDepth:F4} m; " +
                              $"back sits {e.behindPivot:F4} m behind the pivot");
        }

        if (!found)
            report.AppendLine($"    '{prefabName}' is NOT in this palette.");

        // THE CROSS-CHECK THAT MATTERS: the same prefab in another palette, with a different facing.
        report.AppendLine();
        report.AppendLine("    the same prefab elsewhere:");
        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var other = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(AssetDatabase.GUIDToAssetPath(guid));
            if (other == null || other == palette)
                continue;

            foreach (var e in other.entries)
            {
                if (e == null || e.prefabName != prefabName)
                    continue;

                report.AppendLine($"      {other.name,-32} frontIsNegativeZ {e.frontIsNegativeZ}  " +
                                  $"depth [{e.minDepth:F4},{e.maxDepth:F4}]  behindPivot {e.behindPivot:F4}");
            }
        }
    }

    // ---------------------------------------------------------------- helpers

    private static float Overlap(Bounds a, Bounds b)
    {
        var dx = Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x);
        var dy = Mathf.Min(a.max.y, b.max.y) - Mathf.Max(a.min.y, b.min.y);
        var dz = Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z);
        return Mathf.Min(dx, Mathf.Min(dy, dz));
    }

    private static Transform FindBookcase(Scene scene)
    {
        foreach (var root in scene.GetRootGameObjects())
        {
            var hit = Search(root.transform);
            if (hit != null)
                return hit;
        }

        return null;
    }

    private static Transform Search(Transform node)
    {
        if (node.name.IndexOf(Token, System.StringComparison.OrdinalIgnoreCase) >= 0)
            return node;

        for (var i = 0; i < node.childCount; i++)
        {
            var hit = Search(node.GetChild(i));
            if (hit != null)
                return hit;
        }

        return null;
    }

    private static Transform FindAncestor(Transform node, string name)
    {
        for (var t = node.parent; t != null; t = t.parent)
            if (t.name == name)
                return t;

        return null;
    }

    private static Transform FindStageRoot(Transform node)
    {
        for (var t = node.parent; t != null; t = t.parent)
            if (t.parent == null)
                return t;

        return null;
    }

    private static RoomPropPalette LoadPalette()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == PaletteName)
                return AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
        }

        return null;
    }

    private static bool TryBounds(GameObject go, out Bounds bounds)
    {
        bounds = default;
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return false;

        bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return true;
    }

    private static string Fail(string why, StringBuilder report)
    {
        report.AppendLine($"STOPPED: {why}");
        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/hallway-bookcase.txt", report.ToString());
        return report.ToString();
    }
}
