// Re-places Sink01's four corner sockets onto the SQUARE BASIN, excluding the tap.
//
// WHY THE FIRST PLACEMENT WAS WRONG. The corners came from the renderer BOUNDS, and the bounds include the tap,
// which sticks out past the bowl on one side. So the rectangle was wider than the basin and three of the four
// corners sat off the rim entirely.
//
// WHAT REPLACES IT. The bowl's rim is a large flat surface at the deck height; the tap contributes only a
// NARROW tail beyond it. So the bowl's extent is found from the deck-height surface, column by column, and the
// tap's tail is cut off where the coverage collapses — contiguous run above a threshold, not raw bounds.
//
// THE USER'S Y IS PRESERVED: the existing sockets' local Y is read first and reused, so only X and Z move. The
// report prints before and after for every socket.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class FitSinkSocketsToBasin
{
    private const string Path = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Sink01 Variant.prefab";
    private const string OutFile = "artifacts/sink-corner-sockets.txt";

    private const int Cells = 64;
    private const float DeckBand = 0.02f;

    /// <summary>A column counts as basin, not tap, while it covers at least this share of the widest column.</summary>
    private const float ColumnCoverage = 0.35f;

    private static readonly string[] Names =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(4096);
        var contents = PrefabUtility.LoadPrefabContents(Path);
        if (contents == null) return "!! could not load " + Path;

        try
        {
            var root = contents.transform;

            var sockets = new Transform[Names.Length];
            var before = new Vector3[Names.Length];
            for (var i = 0; i < Names.Length; i++)
            {
                sockets[i] = root.Find(Names[i]);
                before[i] = sockets[i] != null ? sockets[i].localPosition : Vector3.zero;
                if (sockets[i] == null) return "!! missing " + Names[i];
            }

            report.AppendLine("=== " + Path);
            report.AppendLine("YOUR ADJUSTED POSITIONS (what was there before this run):");
            for (var i = 0; i < Names.Length; i++)
                report.AppendLine($"  {Names[i],-30} {before[i]:F4}");

            if (!TryHeightMap(root, out var map, out var min, out var max)) return "!! no renderers";
            var deckY = FindDeck(map, min, max);

            report.AppendLine();
            report.AppendLine($"bounds (includes the tap) X=[{min.x:F4},{max.x:F4}] Z=[{min.z:F4},{max.z:F4}]");
            report.AppendLine($"deck plane y={deckY:F4}");

            var bowl = BasinExtent(map, min, max, deckY);
            report.AppendLine($"BASIN only (tap tail excluded) X=[{bowl.MinX:F4},{bowl.MaxX:F4}] " +
                              $"({bowl.MaxX - bowl.MinX:F4} wide)");
            report.AppendLine($"                              Z=[{bowl.MinZ:F4},{bowl.MaxZ:F4}] " +
                              $"({bowl.MaxZ - bowl.MinZ:F4} deep)");
            report.AppendLine($"  the tap was adding {(max.x - bowl.MaxX) * 1000f:F1} mm on the +X side " +
                              $"and {(bowl.MinX - min.x) * 1000f:F1} mm on the -X side");

            // Keep each socket's OWN Y, so a height the user tuned is not thrown away.
            var y = before[0].y;
            var corners = new[]
            {
                new Vector3(bowl.MinX, y, bowl.MinZ),
                new Vector3(bowl.MaxX, y, bowl.MinZ),
                new Vector3(bowl.MinX, y, bowl.MaxZ),
                new Vector3(bowl.MaxX, y, bowl.MaxZ),
            };

            report.AppendLine();
            report.AppendLine("NEW POSITIONS (X/Z onto the basin, your Y kept):");
            for (var i = 0; i < Names.Length; i++)
            {
                sockets[i].localPosition = corners[i];
                report.AppendLine($"  {Names[i],-30} {before[i]:F4} -> {corners[i]:F4}");
            }

            PrefabUtility.SaveAsPrefabAsset(contents, Path, out var ok);
            report.AppendLine();
            report.AppendLine($"saved={ok}   basin rectangle {bowl.MaxX - bowl.MinX:F4} x {bowl.MaxZ - bowl.MinZ:F4}");

            Directory.CreateDirectory("artifacts");
            File.WriteAllText(OutFile, report.ToString());
            return report.ToString();
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private struct Extent
    {
        public float MinX, MaxX, MinZ, MaxZ;
    }

    /// <summary>
    ///     The basin's rectangle at deck height, found by contiguous coverage rather than by bounds.
    /// </summary>
    /// <remarks>
    ///     A rim in plan is a rectangular RING — outer edge, then the bowl opening — so every column across the
    ///     basin carries a similar number of deck-height cells. The tap is a narrow stalk: the columns past the
    ///     bowl drop to a small fraction of that. Taking the widest contiguous run above 35% of the peak keeps
    ///     the ring and discards the stalk, which raw bounds cannot do.
    /// </remarks>
    private static Extent BasinExtent(float[] map, Vector3 min, Vector3 max, float deckY)
    {
        var columns = new int[Cells];
        var rows = new int[Cells];

        for (var row = 0; row < Cells; row++)
        for (var col = 0; col < Cells; col++)
        {
            var y = map[row * Cells + col];
            if (float.IsNaN(y) || Mathf.Abs(y - deckY) > DeckBand) continue;
            columns[col]++;
            rows[row]++;
        }

        var sizeX = max.x - min.x;
        var sizeZ = max.z - min.z;
        Span(columns, out var firstCol, out var lastCol);
        Span(rows, out var firstRow, out var lastRow);

        return new Extent
        {
            MinX = min.x + sizeX * firstCol / Cells,
            MaxX = min.x + sizeX * (lastCol + 1) / Cells,
            MaxZ = max.z - sizeZ * firstRow / Cells,
            MinZ = max.z - sizeZ * (lastRow + 1) / Cells,
        };
    }

    /// <summary>The longest contiguous run of bins that are at least 35% as full as the fullest.</summary>
    private static void Span(int[] counts, out int first, out int last)
    {
        var peak = 0;
        foreach (var count in counts) peak = Mathf.Max(peak, count);

        var threshold = Mathf.Max(1, Mathf.RoundToInt(peak * ColumnCoverage));
        first = 0;
        last = counts.Length - 1;

        var bestStart = -1;
        var bestLength = 0;
        var start = -1;

        for (var i = 0; i < counts.Length; i++)
        {
            if (counts[i] >= threshold)
            {
                if (start < 0) start = i;
                var length = i - start + 1;
                if (length > bestLength)
                {
                    bestLength = length;
                    bestStart = start;
                }
            }
            else
            {
                start = -1;
            }
        }

        if (bestStart < 0) return;
        first = bestStart;
        last = bestStart + bestLength - 1;
    }

    private static float FindDeck(float[] map, Vector3 min, Vector3 max)
    {
        const int bins = 200;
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

        var needed = Mathf.Max(1, Mathf.RoundToInt(covered * 0.15f));
        for (var bin = bins - 1; bin >= 0; bin--)
            if (histogram[bin] >= needed)
                return min.y + span * bin / (bins - 1);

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
