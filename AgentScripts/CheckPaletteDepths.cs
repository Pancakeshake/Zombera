// Compares every palette entry's STORED depth measurements against the prefab they describe.
//
// WHY. A wall-backed prop is seated by its measured depth: the placer stands its BACK plane on the wall and
// leaves WallBackGap. If an entry's minDepth / maxDepth / behindPivot are stale — measured before the prefab
// was rebuilt, or measured off the wrong axis — the prop is offset by too little and ends up set into the
// wall. That is the reported symptom: a closet in a hallway standing too far in.
//
// This is an OUTSIDE check: it measures the prefab's own renderers rather than re-running the measurer, so it
// cannot agree with a stale entry by construction.
//
// Read-only. Writes artifacts/palette-depths.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class CheckPaletteDepths
{
    /// <summary>Report anything further out than this, in metres. Below it is measurement noise.</summary>
    private const float Tolerance = 0.02f;

    public static string Run()
    {
        var report = new StringBuilder(16384);
        var guids = AssetDatabase.FindAssets("t:RoomPropPalette");

        report.AppendLine($"=== PALETTE DEPTH AUDIT — stored minDepth/maxDepth vs the prefab's own bounds");
        report.AppendLine($"    a wall-backed prop is seated by these numbers, so a wrong one sets it into the wall");
        report.AppendLine();

        var palettes = 0;
        var entries = 0;
        var bad = 0;

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
            if (palette == null || palette.entries == null)
                continue;

            palettes++;
            var rows = new StringBuilder(1024);
            var flagged = 0;

            foreach (var entry in palette.entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.prefabName) || !entry.IsUsable)
                    continue;

                var prefab = Resolve(entry);
                if (prefab == null)
                {
                    rows.AppendLine($"    {entry.prefabName,-46} PREFAB NOT FOUND");
                    flagged++;
                    continue;
                }

                entries++;

                if (!TryLocalBounds(prefab, out var min, out var max, out var centre))
                    continue;

                // Depth lives on one axis and the run on the other, and A MEASUREMENT TAKEN IN THE WRONG FRAME
                // IS WRONG ON BOTH AT ONCE. Checking only the depth let two entries through that were also
                // 6.15 m out along their own run — the same baked-in transform offset, reported once.
                var depthX = Mathf.Max(Mathf.Abs(min.x - entry.minDepth), Mathf.Abs(max.x - entry.maxDepth));
                var depthZ = Mathf.Max(Mathf.Abs(min.z - entry.minDepth), Mathf.Abs(max.z - entry.maxDepth));
                var depthOnZ = depthZ <= depthX;

                var depth = depthOnZ ? depthZ : depthX;
                var run = depthOnZ
                    ? Mathf.Max(Mathf.Abs(min.x - entry.minAlongRun), Mathf.Abs(max.x - entry.maxAlongRun))
                    : Mathf.Max(Mathf.Abs(min.z - entry.minAlongRun), Mathf.Abs(max.z - entry.maxAlongRun));
                var worst = Mathf.Max(depth, run);

                if (worst <= Tolerance)
                    continue;

                bad++;
                flagged++;

                rows.AppendLine($"    {entry.prefabName,-46} stored run [{entry.minAlongRun:F3},{entry.maxAlongRun:F3}] " +
                                $"depth [{entry.minDepth:F3},{entry.maxDepth:F3}] behindPivot {entry.behindPivot:F3}");
                rows.AppendLine($"    {"",-46} actual x[{min.x:F3},{max.x:F3}] y[{min.y:F3},{max.y:F3}] " +
                                $"z[{min.z:F3},{max.z:F3}]  depth out {depth:F3} m, run out {run:F3} m");
            }

            if (flagged > 0)
            {
                report.AppendLine($"--- {palette.name}  (roomType {palette.roomTypeName}, {flagged} flagged)");
                report.Append(rows);
                report.AppendLine();
            }
        }

        report.AppendLine($"SUMMARY {palettes} palette(s), {entries} usable entry(ies), {bad} with a depth mismatch.");
        report.AppendLine(bad == 0
            ? "  OK — every stored depth matches the prefab it describes."
            : "  !! A stale depth seats its prop into the wall by that much. Re-measure the palette.");

        File.WriteAllText("artifacts/palette-depths.txt", report.ToString());
        return report.ToString();
    }

    /// <summary>The prefab's bounds in its own root space, from its renderers.</summary>
    private static bool TryLocalBounds(GameObject prefab, out Vector3 min, out Vector3 max, out Vector3 centre)
    {
        min = Vector3.zero;
        max = Vector3.zero;
        centre = Vector3.zero;

        var renderers = prefab.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return false;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        // A prefab asset sits at the origin, so world bounds ARE root-local bounds.
        min = prefab.transform.InverseTransformPoint(bounds.min);
        max = prefab.transform.InverseTransformPoint(bounds.max);
        centre = prefab.transform.InverseTransformPoint(bounds.center);
        return true;
    }

    private static GameObject Resolve(RoomPropPaletteEntry entry)
    {
        if (!string.IsNullOrEmpty(entry.guid))
        {
            var byGuid = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(entry.guid));
            if (byGuid != null)
                return byGuid;
        }

        foreach (var guid in AssetDatabase.FindAssets($"{entry.prefabName} t:Prefab"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == entry.prefabName)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        return null;
    }
}
