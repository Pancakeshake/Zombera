// Measures where a GENERATED kitchen's run actually sits, against BOTH rectangles the placer could have
// used: the authored RoomVolume bounds, and the bounds pulled in to the measured wall faces.
//
// This is the decisive reading for the generator/panel parity fix. The panel path has always planned
// against the measured rect (RoomScan applies RoomWallProbe); the generator planned against the authored
// bounds. If the fix works, the run's back face lands on the MEASURED face and stands (inset) clear of the
// authored bound. If it did not, the run is flush to the authored bound and (inset) inside the plaster.
//
// Read-only. Writes artifacts/kitchen-wall-seat.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class ProbeKitchenWallSeat
{
    private const string Folder =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x3";

    /// <summary>Past this a piece is not standing on the plane being tested.</summary>
    private const float FlushTolerance = 0.02f;

    /// <summary>
    ///     The most recently written 5x3 building, so this reads whatever the last generation produced rather
    ///     than a path that has to be edited after every run.
    /// </summary>
    private static string NewestPrefab()
    {
        var best = (string)null;
        var bestTime = System.DateTime.MinValue;

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var written = System.IO.File.GetLastWriteTime(path);
            if (written <= bestTime)
                continue;

            bestTime = written;
            best = path;
        }

        return best;
    }

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var path = NewestPrefab();
        if (path == null)
            return "no building prefab under " + Folder;

        sb.AppendLine("prefab: " + path);
        sb.AppendLine();

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            return "no prefab at " + path;

        var preview = EditorSceneManager.NewPreviewScene();
        try
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var volumes = instance.GetComponentsInChildren<RoomVolume>(true);
            for (var v = 0; v < volumes.Length; v++)
            {
                var volume = volumes[v];
                if (volume == null || string.IsNullOrEmpty(volume.roomName))
                    continue;

                if (volume.roomName.IndexOf("Kitchen", System.StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                Describe(instance.transform, volume, sb);
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        if (sb.Length == 0)
            sb.AppendLine("no Kitchen room in " + path);

        File.WriteAllText("artifacts/kitchen-wall-seat.txt", sb.ToString());
        return sb.ToString();
    }

    private static void Describe(Transform root, RoomVolume volume, StringBuilder sb)
    {
        var authored = Rect.MinMaxRect(
            volume.boundsMin.x, volume.boundsMin.z, volume.boundsMax.x, volume.boundsMax.z);

        var insets = new float[RoomWallProbe.WallCount];
        var measured = RoomWallProbe.ResolveInterior(
            root, authored, volume.boundsMin.y, insets, out var wallsMeasured);

        sb.AppendLine($"=== Kitchen '{volume.name}' ===");
        sb.AppendLine($"  walls measured      {wallsMeasured}/4");
        sb.AppendLine($"  authored  x[{authored.xMin:F3}, {authored.xMax:F3}]  z[{authored.yMin:F3}, {authored.yMax:F3}]" +
                      $"   {authored.width:F3} x {authored.height:F3} m");
        sb.AppendLine($"  measured  x[{measured.xMin:F3}, {measured.xMax:F3}]  z[{measured.yMin:F3}, {measured.yMax:F3}]" +
                      $"   {measured.width:F3} x {measured.height:F3} m");
        sb.AppendLine($"  insets    -Z {insets[0]:F4}   +X {insets[1]:F4}   +Z {insets[2]:F4}   -X {insets[3]:F4}");

        if (Mathf.Approximately(authored.width, measured.width) &&
            Mathf.Approximately(authored.height, measured.height))
        {
            sb.AppendLine("  *** the measured rect EQUALS the authored one, so this room cannot tell the " +
                          "two paths apart — the fix is a no-op here. ***");
        }

        var folder = FindKitchenFolder(root);
        if (folder == null)
        {
            sb.AppendLine("  no RoomLayouts/Kitchen folder — nothing was placed.");
            return;
        }

        if (!TryBoundsOf(folder, out var run))
        {
            sb.AppendLine("  the kitchen folder holds no renderers.");
            return;
        }

        sb.AppendLine($"  run bounds x[{run.min.x:F3}, {run.max.x:F3}]  z[{run.min.z:F3}, {run.max.z:F3}]" +
                      $"   {run.size.x:F3} x {run.size.z:F3} m");

        // Four walls, in RoomWallProbe's own id order: -Z, +X, +Z, -X. For each, the distance from the
        // run's face to the authored bound and to the measured face. Zero means "flush with that plane".
        Report(sb, "-Z", run.min.z - authored.yMin, run.min.z - measured.yMin);
        Report(sb, "+X", authored.xMax - run.max.x, measured.xMax - run.max.x);
        Report(sb, "+Z", authored.yMax - run.max.z, measured.yMax - run.max.z);
        Report(sb, "-X", run.min.x - authored.xMin, run.min.x - measured.xMin);
        sb.AppendLine();
    }

    /// <summary>
    ///     One wall's two readings. The SMALLER of the pair is the plane the run is actually standing on.
    /// </summary>
    private static void Report(StringBuilder sb, string wall, float toAuthored, float toMeasured)
    {
        var onAuthored = Mathf.Abs(toAuthored) <= FlushTolerance;
        var onMeasured = Mathf.Abs(toMeasured) <= FlushTolerance;

        var verdict = onMeasured ? "FLUSH ON THE MEASURED FACE (panel behaviour)"
            : onAuthored ? "FLUSH ON THE AUTHORED BOUND  <-- generator behaviour, pre-fix"
            : "flush with neither";

        sb.AppendLine($"    wall {wall,-3} run face is {toAuthored * 1000f,8:F1} mm from the authored bound, " +
                      $"{toMeasured * 1000f,8:F1} mm from the measured face   {verdict}");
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
                return typeFolder.GetChild(0);
        }

        return null;
    }

    private static bool TryBoundsOf(Transform node, out Bounds bounds)
    {
        bounds = default;
        var renderers = node.GetComponentsInChildren<Renderer>(true);
        var first = true;

        for (var i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            if (first) { bounds = r.bounds; first = false; }
            else bounds.Encapsulate(r.bounds);
        }

        return !first;
    }
}
