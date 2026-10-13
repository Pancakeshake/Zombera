// Sizes every basin's four corner sockets to the CABINET HOLE, and re-measures the cabinet sockets at the
// resolution that was shown to matter.
//
// WHAT CHANGED AND WHY. The hole depth was previously read at 40 cells, where a thin front lip falls between
// sample points: cabinet A measured 0.3901 there and 0.5064 at 160 cells. At 160 the six ordinary cabinets
// agree on depth to 13.8 mm (0.4926-0.5064) and the width is 0.6311 on all seven, so there is ONE hole size
// plus one real exception — CabinetBase_G_Sink at 0.3835, which held at every resolution.
//
// So the basins are now socketed to the COMMON hole, not to their own rim:
//     width 0.6311 (X)   depth 0.4995 (Z)   the middle of the six
// X is anchored at each basin's own left rim edge and runs right for exactly 0.6311, per the instruction;
// Z is centred on that basin's own rim. Each basin keeps its OWN measured rim height.
//
// G IS NOT RESOLVED BY THIS. Its hole is 110 mm shallower than the common one, and a basin that fits the common
// hole cannot also fit G. That needs either a mesh change on that cabinet or a separate socket set; a socket
// cannot normalise geometry.
//
// Sink01 IS INCLUDED this time, because the hole-sized rule supersedes the hand-tuned value. Its before/after is
// printed so the change is visible.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class SizeSinkSocketsToHole
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/sink-sockets-holesized.txt";

    /// <summary>The common hole, measured at 160 cells across the six ordinary sink cabinets.</summary>
    private const float HoleWidth = 0.6311f;
    private const float HoleDepth = 0.4995f;

    private const int CabinetCells = 160;
    private const int BasinCells = 64;
    private const float TopBand = 0.05f;
    private const float RimCoverage = 0.08f;
    private const float PlaneBand = 0.025f;
    private const float CapsuleRadius = 0.008f;
    private const float CapsuleHeight = 0.03f;

    private static readonly string[] Names =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    private static readonly string[] Families = { "A", "B", "C", "D", "E", "F", "G" };

    public static string Run()
    {
        var report = new StringBuilder(12288);

        report.AppendLine("══ CABINETS: centre socket re-measured at 160 cells ══");
        foreach (var family in Families)
            ReauthorCabinet($"{K}CabinetBase_{family}_Sink Variant.prefab", family, report);

        report.AppendLine();
        report.AppendLine($"══ BASINS: four corners sized to the hole {HoleWidth:F4} x {HoleDepth:F4} ══");
        for (var i = 1; i <= 7; i++)
            ReauthorBasin($"{K}Sink{i:00} Variant.prefab", $"Sink{i:00}", report);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, "[SizeSinkSocketsToHole] cabinets and basins updated.\n" +
                         $"Basin corners now form the COMMON hole: {HoleWidth:F4} x {HoleDepth:F4}.\n" +
                         "CabinetBase_G_Sink is a genuine outlier (0.3835 deep) and is NOT covered by that.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static void ReauthorCabinet(string path, string label, StringBuilder report)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null)
        {
            report.AppendLine($"  {label}  !! could not load");
            return;
        }

        try
        {
            if (!TryHeightMap(contents.transform, CabinetCells, out var map, out var min, out var max))
            {
                report.AppendLine($"  {label}  !! no geometry");
                return;
            }

            var threshold = max.y - TopBand;
            var minCol = int.MaxValue;
            var maxCol = int.MinValue;
            var minRow = int.MaxValue;
            var maxRow = int.MinValue;
            var count = 0;

            for (var row = 0; row < CabinetCells; row++)
            for (var col = 0; col < CabinetCells; col++)
            {
                var y = map[row * CabinetCells + col];
                if (float.IsNaN(y) || y >= threshold) continue;
                count++;
                minCol = Mathf.Min(minCol, col);
                maxCol = Mathf.Max(maxCol, col);
                minRow = Mathf.Min(minRow, row);
                maxRow = Mathf.Max(maxRow, row);
            }

            if (count == 0)
            {
                report.AppendLine($"  {label}  !! no cutout");
                return;
            }

            var sizeX = max.x - min.x;
            var sizeZ = max.z - min.z;
            var x0 = min.x + sizeX * minCol / CabinetCells;
            var x1 = min.x + sizeX * (maxCol + 1) / CabinetCells;
            var z1 = max.z - sizeZ * minRow / CabinetCells;
            var z0 = max.z - sizeZ * (maxRow + 1) / CabinetCells;

            var socket = contents.transform.Find("SnapSocket_Sink");
            var before = socket != null ? socket.localPosition : Vector3.zero;
            if (socket == null)
            {
                socket = new GameObject("SnapSocket_Sink").transform;
                socket.SetParent(contents.transform, false);
            }

            socket.localPosition = new Vector3((x0 + x1) * 0.5f, max.y, (z0 + z1) * 0.5f);
            socket.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
            socket.localScale = Vector3.one;

            var differs = Mathf.Abs(z1 - z0 - HoleDepth) > 0.02f;
            report.AppendLine($"  {label}  hole {x1 - x0:F4} x {z1 - z0:F4}  centre Z {(z0 + z1) * 0.5f:F4} " +
                              $"(was {before.z:F4}){(differs ? "   <-- OUTLIER, differs from the common hole" : "")}");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out _);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void ReauthorBasin(string path, string label, StringBuilder report)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null)
        {
            report.AppendLine($"  {label}  !! could not load");
            return;
        }

        try
        {
            if (!TryHeightMap(contents.transform, BasinCells, out var map, out var min, out var max))
            {
                report.AppendLine($"  {label}  !! no geometry");
                return;
            }

            var planeY = HighestRimPlane(map, min, max, out var coverage);
            if (float.IsNaN(planeY))
            {
                report.AppendLine($"  {label}  !! no rim plane — needs a hand-set Y");
                return;
            }

            // The basin's own rim extent, which is what the hole-sized rectangle is anchored into.
            var x0 = float.MaxValue;
            var x1 = float.MinValue;
            var z0 = float.MaxValue;
            var z1 = float.MinValue;
            var sizeX = max.x - min.x;
            var sizeZ = max.z - min.z;

            for (var row = 0; row < BasinCells; row++)
            for (var col = 0; col < BasinCells; col++)
            {
                var y = map[row * BasinCells + col];
                if (float.IsNaN(y) || Mathf.Abs(y - planeY) > PlaneBand) continue;

                var x = min.x + sizeX * (col + 0.5f) / BasinCells;
                var z = max.z - sizeZ * (row + 0.5f) / BasinCells;
                x0 = Mathf.Min(x0, x);
                x1 = Mathf.Max(x1, x);
                z0 = Mathf.Min(z0, z);
                z1 = Mathf.Max(z1, z);
            }

            if (x0 > x1)
            {
                report.AppendLine($"  {label}  !! rim plane has no surface");
                return;
            }

            // Hole-sized: X anchored at the LEFT rim edge running right, Z centred on the rim.
            var left = x0;
            var right = x0 + HoleWidth;
            var centreZ = (z0 + z1) * 0.5f;
            var front = centreZ - HoleDepth * 0.5f;
            var back = centreZ + HoleDepth * 0.5f;

            var corners = new[]
            {
                new Vector3(left, planeY, front),
                new Vector3(right, planeY, front),
                new Vector3(left, planeY, back),
                new Vector3(right, planeY, back),
            };

            var beforeX0 = 0f;
            var beforeX1 = 0f;
            var existingFirst = contents.transform.Find(Names[0]);
            if (existingFirst != null)
            {
                beforeX0 = existingFirst.localPosition.x;
                var existingSecond = contents.transform.Find(Names[1]);
                if (existingSecond != null) beforeX1 = existingSecond.localPosition.x;
            }

            for (var i = 0; i < Names.Length; i++)
            {
                var existing = contents.transform.Find(Names[i]);
                var socket = existing != null ? existing : new GameObject(Names[i]).transform;
                if (existing == null) socket.SetParent(contents.transform, false);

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

            report.AppendLine($"  {label}  rim {x1 - x0:F4} x {z1 - z0:F4} at y={planeY:F4} ({coverage:F1}%)");
            report.AppendLine($"        X {beforeX0:F4}..{beforeX1:F4} " +
                              $"({beforeX1 - beforeX0:F4}) -> {left:F4}..{right:F4} ({HoleWidth:F4})");
            report.AppendLine($"        Z {front:F4}..{back:F4} ({HoleDepth:F4})");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out _);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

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

    private static bool TryHeightMap(Transform root, int cells, out float[] map, out Vector3 min,
        out Vector3 max)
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
