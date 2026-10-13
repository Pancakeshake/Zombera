// Ground truth for rebuilding the kitchen from parts, in two halves:
//
//  1. Every prefab under 'Props Library/Kitchen': measured local bounds, so the builder can place each
//     module from the geometry it actually has rather than from pivot guesses. The bathroom builder's
//     header records why this matters - six of seven TissueHanger variants carry geometry tens of metres
//     from their own origin, and a pivot-placed prop lands outside the building.
//
//  2. The kitchen room's four boundary walls, identified by prefab name, so the builder knows which
//     planes are solid, which carry a doorway, and which carry a window.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class KitchenPartsAudit
{
    private const string KitchenPrefabs = "Assets/02_Shared/Prefabs/Props Library/Kitchen";

    private const string BuildingPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6_2.prefab";

    public static void Run()
    {
        var sb = new StringBuilder();

        AuditPrefabs(sb);
        AuditWalls(sb);

        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "kitchen-parts-audit.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenPartsAudit] wrote " + outPath);
    }

    /// <summary>Measured local bounds of every prefab in the kitchen library.</summary>
    private static void AuditPrefabs(StringBuilder sb)
    {
        sb.AppendLine("=== Props Library/Kitchen - measured local bounds ===");
        sb.AppendLine("name | width(X) depth(Z) height(Y) | min.y | min.x..max.x  min.z..max.z  min.y..max.y");

        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { KitchenPrefabs });
        var paths = new List<string>(guids.Length);
        foreach (var g in guids) paths.Add(AssetDatabase.GUIDToAssetPath(g));
        paths.Sort(System.StringComparer.OrdinalIgnoreCase);

        sb.AppendLine("count = " + paths.Count);
        sb.AppendLine();

        foreach (var path in paths)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) continue;

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            // The prefab's own local frame: an uninstantiated asset has identity transform, so world
            // bounds ARE local bounds and no matrix conversion is needed.
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var counted = 0;

            foreach (var r in renderers)
            {
                var b = r.bounds;
                if (b.size == Vector3.zero) continue;
                min = Vector3.Min(min, b.min);
                max = Vector3.Max(max, b.max);
                counted++;
            }

            if (counted == 0)
            {
                sb.AppendLine(prefab.name.PadRight(26) + " | (no renderer bounds)  renderers=" + renderers.Length);
                continue;
            }

            var size = max - min;
            sb.AppendLine(prefab.name.PadRight(26)
                          + " | " + size.x.ToString("F2").PadLeft(5) + " " + size.z.ToString("F2").PadLeft(5)
                          + " " + size.y.ToString("F2").PadLeft(5)
                          + " | min.y=" + min.y.ToString("F3").PadLeft(7)
                          + " | x " + min.x.ToString("F2").PadLeft(7) + ".." + max.x.ToString("F2").PadLeft(7)
                          + "  z " + min.z.ToString("F2").PadLeft(7) + ".." + max.z.ToString("F2").PadLeft(7)
                          + "  y " + min.y.ToString("F2").PadLeft(7) + ".." + max.y.ToString("F2").PadLeft(7)
                          + "  renderers=" + counted);
        }
    }

    /// <summary>
    ///     The kitchen's boundary walls, named, so the builder can tell a solid wall from a doorway.
    /// </summary>
    private static void AuditWalls(StringBuilder sb)
    {
        sb.AppendLine();
        sb.AppendLine("=== kitchen room boundaries, wall pieces named ===");

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BuildingPath);
        if (prefab == null)
        {
            sb.AppendLine("MISSING " + BuildingPath);
            return;
        }

        var preview = EditorSceneManager.NewPreviewScene();
        var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
        root.transform.position = Vector3.zero;

        try
        {
            Physics.SyncTransforms();

            // Kitchen volume, measured earlier.
            const float kMinX = 4.50f, kMaxX = 10.50f, kMinZ = -1.50f, kMaxZ = 4.50f;

            sb.AppendLine("volume = (" + kMinX + ", " + kMinZ + ") .. (" + kMaxX + ", " + kMaxZ + ")");
            sb.AppendLine();

            var walls = root.GetComponentsInChildren<Renderer>(true);
            var rows = new List<string>(32);

            for (var i = 0; i < walls.Length; i++)
            {
                var r = walls[i];
                var b = r.bounds;
                if (b.size == Vector3.zero) continue;
                if (b.size.y < 2.0f) continue;          // a wall piece, not a skirting or a prop
                if (b.size.x > 0.8f && b.size.z > 0.8f) continue;   // not a slab

                // Which of the kitchen's four planes does this piece lie on?
                var onMinX = Mathf.Abs(b.center.x - kMinX) < 0.5f && Overlaps(b.min.z, b.max.z, kMinZ, kMaxZ);
                var onMaxX = Mathf.Abs(b.center.x - kMaxX) < 0.5f && Overlaps(b.min.z, b.max.z, kMinZ, kMaxZ);
                var onMinZ = Mathf.Abs(b.center.z - kMinZ) < 0.5f && Overlaps(b.min.x, b.max.x, kMinX, kMaxX);
                var onMaxZ = Mathf.Abs(b.center.z - kMaxZ) < 0.5f && Overlaps(b.min.x, b.max.x, kMinX, kMaxX);

                var plane = onMinX ? "X-min (x=4.5)" : onMaxX ? "X-max (x=10.5)"
                    : onMinZ ? "Z-min (z=-1.5)" : onMaxZ ? "Z-max (z=4.5)" : null;
                if (plane == null) continue;

                rows.Add("  " + plane.PadRight(16)
                         + " '" + ShortName(r.transform) + "'"
                         + " centre=(" + b.center.x.ToString("F2") + ", " + b.center.z.ToString("F2") + ")"
                         + " size=(" + b.size.x.ToString("F2") + ", " + b.size.z.ToString("F2") + ")"
                         + " span=" + SpanOn(plane, b));
            }

            rows.Sort(System.StringComparer.Ordinal);
            sb.AppendLine("wall pieces on the kitchen's planes = " + rows.Count);
            foreach (var row in rows) sb.AppendLine(row);

            // Window and door pieces are what make a wall unusable for cabinets, so call them out.
            sb.AppendLine();
            sb.AppendLine("=== openings named explicitly ===");
            for (var i = 0; i < walls.Length; i++)
            {
                var name = walls[i].transform.name;
                var parent = walls[i].transform.parent;
                var full = (parent != null ? parent.name : "") + "/" + name;
                if (full.IndexOf("Window", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                    full.IndexOf("Door", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                    full.IndexOf("Arch", System.StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var b = walls[i].bounds;
                if (b.size == Vector3.zero) continue;
                if (b.center.x < kMinX - 1f || b.center.x > kMaxX + 1f) continue;
                if (b.center.z < kMinZ - 1f || b.center.z > kMaxZ + 1f) continue;

                sb.AppendLine("  '" + full + "'"
                              + " centre=(" + b.center.x.ToString("F2") + ", " + b.center.y.ToString("F2")
                              + ", " + b.center.z.ToString("F2") + ")"
                              + " size=(" + b.size.x.ToString("F2") + ", " + b.size.y.ToString("F2")
                              + ", " + b.size.z.ToString("F2") + ")");
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }
    }

    private static string SpanOn(string plane, Bounds b) =>
        plane.StartsWith("X") ? b.min.z.ToString("F2") + ".." + b.max.z.ToString("F2")
                              : b.min.x.ToString("F2") + ".." + b.max.x.ToString("F2");

    private static bool Overlaps(float aMin, float aMax, float bMin, float bMax) =>
        aMax > bMin - 0.05f && aMin < bMax + 0.05f;

    private static string ShortName(Transform t)
    {
        var s = t.name;
        var p = t.parent;
        var guard = 0;
        while (p != null && guard++ < 3)
        {
            s = p.name + "/" + s;
            p = p.parent;
        }
        return s;
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "kitchen-parts-audit.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenPartsAudit] wrote " + outPath);
    }
}
