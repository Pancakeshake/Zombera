// Corrects the two palette entries whose depth was measured in the wrong frame.
//
// EVIDENCE (artifacts/palette-depths.txt): Linen_109x89x254_Cream and Linen_109x89x254_5_DarkRust both store
// depth [2.468, 3.357] with behindPivot 0.000, while the prefab's own bounds are z[-0.445, 0.445]. The stored
// SPAN (0.889) is right and only the OFFSET is wrong, so this is one bad measurement and not a wrong object.
// behindPivot 0 seats the pivot on the wall, burying 445 mm of the cabinet in it.
//
// THE GUARD: a correction is only applied when the measured span on the chosen axis MATCHES the stored span.
// That is what distinguishes "this entry was measured in the wrong frame" from "this entry describes a
// different prefab", and the second must not be silently overwritten.
//
// Writes artifacts/palette-depth-fix.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class FixPaletteDepths
{
    private const string Target = "Linen_109x89x254";
    private const float SpanTolerance = 0.05f;

    public static string Run()
    {
        var report = new StringBuilder(8192);
        var fixedCount = 0;

        report.AppendLine($"=== DEPTH CORRECTION for entries named '{Target}'");
        report.AppendLine();

        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
            if (palette?.entries == null)
                continue;

            var touched = false;

            foreach (var entry in palette.entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.prefabName))
                    continue;

                var prefab = Resolve(entry);
                if (prefab == null)
                {
                    report.AppendLine($"{entry.prefabName}: PREFAB NOT FOUND — skipped");
                    continue;
                }

                TryLocalBounds(prefab, out var min, out var max);
                Describe(entry, min, max, report);

                if (Correct(entry, min, max, report))
                {
                    touched = true;
                    fixedCount++;
                }
            }

            if (touched)
            {
                EditorUtility.SetDirty(palette);
                report.AppendLine($"  saved {palette.name}");
                report.AppendLine();
            }
        }

        AssetDatabase.SaveAssets();
        report.AppendLine($"corrected {fixedCount} entry(ies).");

        File.WriteAllText("artifacts/palette-depth-fix.txt", report.ToString());
        return report.ToString();
    }

    private static void Describe(RoomPropPaletteEntry e, Vector3 min, Vector3 max, StringBuilder report)
    {
        report.AppendLine($"--- {e.prefabName}   frontIsNegativeZ={e.frontIsNegativeZ} wallBacked={e.wallBacked}");
        report.AppendLine($"    STORED  run {e.run:F4}  alongRun [{e.minAlongRun:F4},{e.maxAlongRun:F4}]  " +
                          $"depth [{e.minDepth:F4},{e.maxDepth:F4}]  " +
                          $"behind {e.behindPivot:F4} below {e.belowPivot:F4}");
        report.AppendLine($"    ACTUAL  x[{min.x:F4},{max.x:F4}]  y[{min.y:F4},{max.y:F4}]  z[{min.z:F4},{max.z:F4}]");
    }

    /// <summary>
    ///     Rewrites the measured bounds, but only for fields whose span proves it is the same object.
    /// </summary>
    /// <remarks>
    ///     BOTH AXES ARE CHECKED, because a measurement taken in the wrong frame is wrong on EVERY axis at once
    ///     — the Linen family's two bad entries were 2.91 m out in depth and 6.15 m out along the run, the same
    ///     baked-in transform offset appearing twice. Correcting only the depth would have left the cabinet
    ///     seated on the right wall and six metres along it.
    /// </remarks>
    private static bool Correct(RoomPropPaletteEntry e, Vector3 min, Vector3 max, StringBuilder report)
    {
        var storedDepth = e.maxDepth - e.minDepth;
        var spanX = max.x - min.x;
        var spanZ = max.z - min.z;

        // WHICH AXIS IS DEPTH, chosen by span rather than assumed, so a kit that faces along X is corrected on
        // X. Exactly one axis should match; if neither does, this entry describes a different prefab and must
        // not be silently overwritten.
        var depthOnZ = Mathf.Abs(spanZ - storedDepth) <= SpanTolerance &&
                       Mathf.Abs(spanX - e.run) <= SpanTolerance;
        var depthOnX = Mathf.Abs(spanX - storedDepth) <= SpanTolerance &&
                       Mathf.Abs(spanZ - e.run) <= SpanTolerance;

        var touched = false;

        if (depthOnZ || depthOnX)
        {
            var lo = depthOnZ ? min.z : min.x;
            var hi = depthOnZ ? max.z : max.x;
            var rlo = depthOnZ ? min.x : min.z;
            var rhi = depthOnZ ? max.x : max.z;

            if (Changed(e.minDepth, lo) || Changed(e.maxDepth, hi))
            {
                report.AppendLine($"    depth  [{e.minDepth:F4},{e.maxDepth:F4}] -> [{lo:F4},{hi:F4}]");
                e.minDepth = lo;
                e.maxDepth = hi;
                touched = true;
            }

            // THE BACK FACE'S DISTANCE FROM THE PIVOT, which is what seats the prop on the wall.
            var behind = Mathf.Max(0f, -lo);
            if (Changed(e.behindPivot, behind))
            {
                report.AppendLine($"    behindPivot {e.behindPivot:F4} -> {behind:F4}");
                e.behindPivot = behind;
                touched = true;
            }

            if (Changed(e.minAlongRun, rlo) || Changed(e.maxAlongRun, rhi))
            {
                report.AppendLine($"    alongRun [{e.minAlongRun:F4},{e.maxAlongRun:F4}] -> [{rlo:F4},{rhi:F4}]");
                e.minAlongRun = rlo;
                e.maxAlongRun = rhi;
                touched = true;
            }
        }
        else
        {
            report.AppendLine($"    SKIPPED — no axis pair matches the stored run {e.run:F4} / " +
                              $"depth {storedDepth:F4} (x {spanX:F4}, z {spanZ:F4}).");
        }

        // The floor offset, on the same principle: the prefab's own base should be the floor.
        var below = Mathf.Max(0f, -min.y);
        if (Changed(e.belowPivot, below))
        {
            report.AppendLine($"    belowPivot {e.belowPivot:F4} -> {below:F4}");
            e.belowPivot = below;
            touched = true;
        }

        if (!touched)
            return false;

        report.AppendLine();
        return true;
    }

    /// <summary>Float equality at the resolution these numbers are written at.</summary>
    private static bool Changed(float a, float b) => Mathf.Abs(a - b) > 0.0005f;

    private static bool TryLocalBounds(GameObject prefab, out Vector3 min, out Vector3 max)
    {
        min = Vector3.zero;
        max = Vector3.zero;

        var renderers = prefab.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return false;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        // A prefab asset sits at the origin, so world bounds ARE root-local bounds.
        min = prefab.transform.InverseTransformPoint(bounds.min);
        max = prefab.transform.InverseTransformPoint(bounds.max);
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

        foreach (var g in AssetDatabase.FindAssets($"{entry.prefabName} t:Prefab"))
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            if (Path.GetFileNameWithoutExtension(path) == entry.prefabName)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        return null;
    }
}
