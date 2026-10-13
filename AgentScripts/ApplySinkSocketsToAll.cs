// Applies Sink01's four-corner socket pattern to the remaining sinks, each with a capsule collider.
//
// SINK01 IS SKIPPED — it already has hand-tuned values and nothing here should touch them.
//
// HOW THE CORNERS ARE FOUND, and why not from the bounds. Bounds include the TAP, which on Sink01 added 70 mm
// on +X and made the basin look far wider than the hole it drops into. The first attempt at trimming the tap
// used deck-height coverage and collapsed to a 55 mm blob, so this uses a different property:
//
//     THE RIM IS A LARGE HORIZONTAL SURFACE; THE TAP IS NOT.
//
// So the plan surface is histogrammed by height and the DOMINANT plane — the height with the most surface
// beneath it — is taken as the rim. Its plan extent is then the basin's rectangle, and the tap is excluded by
// construction rather than by a coverage threshold that has to be guessed.
//
// The dominant plane's height and the measured rectangle are printed for EVERY sink, so a wrong one is obvious
// in the report before it is seen in the scene. Values are a starting point for hand-adjustment, not a verdict.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ApplySinkSocketsToAll
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/sink-corner-sockets.txt";

    private const int Cells = 48;
    private const float PlaneBand = 0.025f;
    private const float CapsuleRadius = 0.008f;
    private const float CapsuleHeight = 0.03f;

    /// <summary>
    ///     Minimum share of the plan footprint a height must cover to be the RIM rather than the tap.
    /// </summary>
    /// <remarks>
    ///     THE RIM IS THE HIGHEST WIDE PLANE, because above it only the tap rises. Sink01's tap covers about
    ///     1.4% of its footprint, so 8% sits comfortably clear of it while still catching a rim that a 15% bar
    ///     missed — Sink04 has no plane at 15% between its top and its bowl floor, which is why an earlier
    ///     attempt put its socket at -0.1624 and floated the basin 161.5 mm.
    ///     Each basin is measured on its own; these are NOT assumed to be the same sink.
    /// </remarks>
    private const float RimCoverage = 0.08f;

    private static readonly string[] Names =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(8192);
        var done = 0;

        // 01 is deliberately absent: it is already hand-tuned.
        for (var i = 2; i <= 7; i++)
        {
            var path = $"{K}Sink{i:00} Variant.prefab";
            report.AppendLine("=== " + path);

            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null)
            {
                report.AppendLine("  !! could not load");
                report.AppendLine();
                continue;
            }

            try
            {
                if (DoOne(contents, path, report)) done++;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }

            report.AppendLine();
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[ApplySinkSocketsToAll] {done} sinks socketed. Sink01 left untouched.\n" +
                         "Corners are on the DOMINANT horizontal surface (the rim), so the tap is excluded.\n" +
                         "These are a starting point for hand-adjustment.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static bool DoOne(GameObject contents, string path, StringBuilder report)
    {
        var root = contents.transform;
        if (!TryHeightMap(root, out var map, out var min, out var max))
        {
            report.AppendLine("  !! no renderers");
            return false;
        }

        var planeY = HighestRimPlane(map, min, max, out var coverage);
        if (float.IsNaN(planeY))
        {
            report.AppendLine("  !! no plane reached the rim coverage bar — needs a hand-set Y");
            return false;
        }

        var x0 = float.MaxValue;
        var x1 = float.MinValue;
        var z0 = float.MaxValue;
        var z1 = float.MinValue;
        var cells = 0;

        var sizeX = max.x - min.x;
        var sizeZ = max.z - min.z;

        for (var row = 0; row < Cells; row++)
        for (var col = 0; col < Cells; col++)
        {
            var y = map[row * Cells + col];
            if (float.IsNaN(y) || Mathf.Abs(y - planeY) > PlaneBand) continue;

            cells++;
            var x = min.x + sizeX * (col + 0.5f) / Cells;
            var z = max.z - sizeZ * (row + 0.5f) / Cells;
            x0 = Mathf.Min(x0, x);
            x1 = Mathf.Max(x1, x);
            z0 = Mathf.Min(z0, z);
            z1 = Mathf.Max(z1, z);
        }

        if (cells == 0)
        {
            report.AppendLine("  !! dominant plane has no surface");
            return false;
        }

        report.AppendLine($"  bounds          X=[{min.x:F4},{max.x:F4}] Z=[{min.z:F4},{max.z:F4}]");
        report.AppendLine($"  RIM plane       y={planeY:F4}  ({coverage:F1}% of the footprint's covered " +
                          $"cells sit at this height)");
        report.AppendLine($"  BASIN rectangle X=[{x0:F4},{x1:F4}] ({x1 - x0:F4})  Z=[{z0:F4},{z1:F4}] " +
                          $"({z1 - z0:F4})");
        report.AppendLine($"  the tap added   {(max.x - x1) * 1000f:F1} mm on +X, " +
                          $"{(x0 - min.x) * 1000f:F1} mm on -X, " +
                          $"{(z1 - max.z) * 1000f:F1} mm on +Z, {(min.z - z0) * 1000f:F1} mm on -Z");

        var corners = new[]
        {
            new Vector3(x0, planeY, z0),
            new Vector3(x1, planeY, z0),
            new Vector3(x0, planeY, z1),
            new Vector3(x1, planeY, z1),
        };

        for (var i = 0; i < Names.Length; i++)
        {
            var existing = root.Find(Names[i]);
            var socket = existing != null ? existing : new GameObject(Names[i]).transform;
            if (existing == null) socket.SetParent(root, false);

            socket.localPosition = corners[i];
            socket.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            socket.localScale = Vector3.one;

            var capsule = socket.GetComponent<CapsuleCollider>();
            if (capsule == null) capsule = socket.gameObject.AddComponent<CapsuleCollider>();
            capsule.radius = CapsuleRadius;
            capsule.height = CapsuleHeight;
            capsule.direction = 1;
            capsule.isTrigger = true;
            capsule.center = Vector3.zero;
        }

        report.AppendLine($"  sockets written: {corners[0]:F4} .. {corners[3]:F4}");

        PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
        return ok;
    }

    /// <summary>
    ///     The HIGHEST plane whose plan coverage reaches <see cref="RimCoverage" /> — the rim, not the tap and
    ///     not the bowl floor.
    /// </summary>
    private static float HighestRimPlane(float[] map, Vector3 min, Vector3 max, out float coverage)
    {
        const int bins = 240;
        coverage = 0f;
        var span = max.y - min.y;
        if (span <= 0f) return float.NaN;

        var histogram = new int[bins];
        var covered = 0;

        foreach (var y in map)
        {
            if (float.IsNaN(y)) continue;
            covered++;
            histogram[Mathf.Clamp((int)((y - min.y) / span * (bins - 1)), 0, bins - 1)]++;
        }

        if (covered == 0) return float.NaN;

        var needed = Mathf.Max(1, Mathf.RoundToInt(covered * RimCoverage));
        for (var bin = bins - 1; bin >= 0; bin--)
        {
            if (histogram[bin] < needed) continue;
            coverage = histogram[bin] * 100f / covered;
            return min.y + span * bin / (bins - 1);
        }

        return float.NaN;
    }

    private struct PlanTriangle
    {
        public Vector3 A, B, C;
        public float MinX, MaxX, MinZ, MaxZ;
    }

    private static bool TryHeightMap(Transform root, out float[] map, out Vector3 min, out Vector3 max)
    {
        map = null;
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var triangles = new List<PlanTriangle>(8192);
        var toRoot = root.worldToLocalMatrix;

        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null) continue;

            var matrix = toRoot * filter.transform.localToWorldMatrix;
            var vertices = mesh.vertices;
            var indices = mesh.triangles;

            for (var i = 0; i + 2 < indices.Length; i += 3)
            {
                var a = matrix.MultiplyPoint3x4(vertices[indices[i]]);
                var b = matrix.MultiplyPoint3x4(vertices[indices[i + 1]]);
                var c = matrix.MultiplyPoint3x4(vertices[indices[i + 2]]);

                triangles.Add(new PlanTriangle
                {
                    A = a, B = b, C = c,
                    MinX = Mathf.Min(a.x, Mathf.Min(b.x, c.x)),
                    MaxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x)),
                    MinZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z)),
                    MaxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z)),
                });

                min = Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c)));
                max = Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c)));
            }
        }

        if (triangles.Count == 0) return false;

        map = new float[Cells * Cells];
        var sizeX = max.x - min.x;
        var sizeZ = max.z - min.z;

        for (var row = 0; row < Cells; row++)
        {
            var z = max.z - sizeZ * (row + 0.5f) / Cells;
            for (var col = 0; col < Cells; col++)
            {
                var x = min.x + sizeX * (col + 0.5f) / Cells;
                map[row * Cells + col] = TopAt(triangles, x, z);
            }
        }

        return true;
    }

    private static float TopAt(List<PlanTriangle> triangles, float x, float z)
    {
        var best = float.NaN;

        for (var i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            if (x < t.MinX || x > t.MaxX || z < t.MinZ || z > t.MaxZ) continue;

            var denom = (t.B.z - t.C.z) * (t.A.x - t.C.x) + (t.C.x - t.B.x) * (t.A.z - t.C.z);
            if (Mathf.Abs(denom) < 1e-9f) continue;

            var w1 = ((t.B.z - t.C.z) * (x - t.C.x) + (t.C.x - t.B.x) * (z - t.C.z)) / denom;
            var w2 = ((t.C.z - t.A.z) * (x - t.C.x) + (t.A.x - t.C.x) * (z - t.C.z)) / denom;
            var w3 = 1f - w1 - w2;

            if (w1 < -0.001f || w2 < -0.001f || w3 < -0.001f) continue;

            var y = w1 * t.A.y + w2 * t.B.y + w3 * t.C.y;
            if (float.IsNaN(best) || y > best) best = y;
        }

        return best;
    }
}
