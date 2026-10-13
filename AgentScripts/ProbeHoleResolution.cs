// Re-measures the seven sink cabinets' cutouts at HIGH resolution, to test whether the 134 mm depth spread is
// real or a sampling artifact.
//
// WHY THIS TEST. The cutout WIDTH came out identical to four decimals on all seven (0.6311) — which is what a
// sound measurement looks like — while the DEPTH ranged 0.3763 to 0.5100. The Z centre had already been caught
// moving between grid sizes (0.2007 at 52 cells, 0.2619 at 40), and the recess's front edge is what both those
// numbers disagree about. So the depth is the suspect.
//
// The same detector is run at 40, 80 and 160 cells. If the spread is real it survives every resolution; if it is
// under-sampling of a thin front lip, the depths converge as the grid refines. The width is printed alongside as
// a CONTROL — it should stay at 0.6311 throughout, and if it moves too then the whole measurement is suspect.
//
// Read-only. Writes artifacts/hole-resolution.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeHoleResolution
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/hole-resolution.txt";
    private const float TopBand = 0.05f;

    private static readonly string[] Families = { "A", "B", "C", "D", "E", "F", "G" };
    private static readonly int[] Resolutions = { 40, 80, 160 };

    public static string Run()
    {
        var report = new StringBuilder(8192);
        report.AppendLine("Cutout per sink cabinet, measured at increasing grid resolution.");
        report.AppendLine("WIDTH is the control: it should hold at 0.6311. DEPTH is the suspect.");
        report.AppendLine();

        foreach (var cells in Resolutions)
        {
            report.AppendLine($"══ {cells} x {cells} cells ══");
            report.AppendLine("  cabinet   width    depth     Z0       Z1      recess");

            foreach (var family in Families)
            {
                var path = $"{K}CabinetBase_{family}_Sink Variant.prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                {
                    report.AppendLine($"  {family}  !! missing");
                    continue;
                }

                if (!TryHeightMap(prefab, cells, out var map, out var min, out var max))
                {
                    report.AppendLine($"  {family}  !! no geometry");
                    continue;
                }

                var threshold = max.y - TopBand;
                var minCol = int.MaxValue;
                var maxCol = int.MinValue;
                var minRow = int.MaxValue;
                var maxRow = int.MinValue;
                var deepest = float.MaxValue;
                var count = 0;

                for (var row = 0; row < cells; row++)
                for (var col = 0; col < cells; col++)
                {
                    var y = map[row * cells + col];
                    if (float.IsNaN(y) || y >= threshold) continue;
                    count++;
                    minCol = Mathf.Min(minCol, col);
                    maxCol = Mathf.Max(maxCol, col);
                    minRow = Mathf.Min(minRow, row);
                    maxRow = Mathf.Max(maxRow, row);
                    deepest = Mathf.Min(deepest, y);
                }

                if (count == 0)
                {
                    report.AppendLine($"  {family}  !! no cutout found");
                    continue;
                }

                var sizeX = max.x - min.x;
                var sizeZ = max.z - min.z;
                var x0 = min.x + sizeX * minCol / cells;
                var x1 = min.x + sizeX * (maxCol + 1) / cells;
                var z1 = max.z - sizeZ * minRow / cells;
                var z0 = max.z - sizeZ * (maxRow + 1) / cells;

                report.AppendLine($"  {family}      {x1 - x0:F4}  {z1 - z0:F4}  {z0:F4}  {z1:F4}  " +
                                  $"{max.y - deepest:F4}");
            }

            report.AppendLine();
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private struct PlanTriangle
    {
        public Vector3 A, B, C;
        public float MinX, MaxX, MinZ, MaxZ;
    }

    private static bool TryHeightMap(GameObject prefab, int cells, out float[] map, out Vector3 min,
        out Vector3 max)
    {
        map = null;
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var triangles = new List<PlanTriangle>(4096);
        var toRoot = prefab.transform.worldToLocalMatrix;

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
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

        map = new float[cells * cells];
        var sizeX = max.x - min.x;
        var sizeZ = max.z - min.z;

        for (var row = 0; row < cells; row++)
        {
            var z = max.z - sizeZ * (row + 0.5f) / cells;
            for (var col = 0; col < cells; col++)
            {
                var x = min.x + sizeX * (col + 0.5f) / cells;
                map[row * cells + col] = TopAt(triangles, x, z);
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
