using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Looks for the two defects my earlier probes never tested: HOLES along a seam, and interior
///     pieces poking outside the footprint. Ground truth to explain: 6x5 is the only one of the 20
///     that reads as visibly wrong, so whatever this finds has to be an outlier on 6x5.
/// </summary>
public static class ProbeSeamGaps
{
    private const float Cell = 3f;
    private const float MinGap = 0.002f;
    private const float Slop = 0.2f;

    private static readonly StringBuilder Sb = new StringBuilder();
    private static readonly List<Row> Rows = new List<Row>();

    public static void Run()
    {
        Sb.Clear();
        Rows.Clear();

        var root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";
        var files = new List<string>();
        foreach (var f in Directory.GetFiles(root, "*.prefab", SearchOption.AllDirectories))
        {
            var p = f.Replace('\\', '/');
            if (!p.Contains("Proxy")) files.Add(p);
        }

        files.Sort();
        foreach (var p in files) Audit(p);

        Sb.AppendLine();
        Sb.AppendLine("=== PER-BUILDING (gaps first, then out-of-bounds) ===");
        Sb.AppendLine("building | gaps | gapTotalM | outOfBounds | duplicates");
        Rows.Sort((x, y) => y.Gaps.CompareTo(x.Gaps));
        foreach (var r in Rows)
        {
            Sb.AppendLine(r.Name + " | " + r.Gaps + " | " + r.GapTotal.ToString("0.###") + " | " +
                          r.OutOfBounds + " | " + r.Duplicates);
        }

        File.WriteAllText("artifacts/probe-seamgaps.txt", Sb.ToString());
        Debug.Log("ProbeSeamGaps done: " + Rows.Count + " buildings");
    }

    private static void Audit(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null) return;

        var w = 0;
        var d = 0;
        GetSize(go.name, out w, out d);
        var maxX = (w - 1) * Cell + 1.5f + Slop;
        var maxZ = (d - 1) * Cell + 1.5f + Slop;
        var minX = -1.5f - Slop;
        var minZ = -1.5f - Slop;

        var boxes = new List<Box>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;
            var bc = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            var pos = go.transform.InverseTransformPoint(t.position);
            boxes.Add(new Box
            {
                Name = t.name,
                PosX = pos.x,
                PosZ = pos.z,
                MinX = bc.x - e.x,
                MaxX = bc.x + e.x,
                MinZ = bc.z - e.z,
                MaxZ = bc.z + e.z,
                RunsX = e.x >= e.z
            });
        }

        var row = new Row { Name = Path.GetFileNameWithoutExtension(path) };
        var detail = new StringBuilder();
        detail.AppendLine("---- " + row.Name + " ----");

        // Out of bounds: an interior wall should never reach past the perimeter.
        foreach (var b in boxes)
        {
            if (b.MinX < minX || b.MaxX > maxX || b.MinZ < minZ || b.MaxZ > maxZ)
            {
                row.OutOfBounds++;
                detail.AppendLine("  OOB " + b.Name + "  x[" + b.MinX.ToString("0.###") + "," +
                                  b.MaxX.ToString("0.###") + "] z[" + b.MinZ.ToString("0.###") + "," +
                                  b.MaxZ.ToString("0.###") + "]");
            }
        }

        row.Duplicates = CountDuplicates(boxes, detail);
        CollectGaps(boxes, row, detail);

        Rows.Add(row);
        if (row.Gaps > 0 || row.OutOfBounds > 0 || row.Duplicates > 0) Sb.Append(detail);
    }

    /// <summary>
    ///     Groups pieces onto their seam and reports any interval nothing covers.
    /// </summary>
    /// <remarks>
    ///     Grouped by the piece's PLACEMENT position, not by its bounds centre: a door frame is not a
    ///     symmetric box, so its bounds centre sits up to 7 cm off the seam the piece is actually on.
    ///     Grouping by bounds split one seam into several and manufactured gaps that were not there.
    /// </remarks>
    private static void CollectGaps(List<Box> boxes, Row row, StringBuilder detail)
    {
        var groups = new Dictionary<string, List<Box>>();
        foreach (var b in boxes)
        {
            var across = b.RunsX ? b.PosZ : b.PosX;
            var key = (b.RunsX ? "X@" : "Z@") + Mathf.Round(across * 1000f).ToString(CultureInfo.InvariantCulture);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<Box>();
            list.Add(b);
        }

        foreach (var kv in groups)
        {
            var list = kv.Value;
            list.Sort((p, q) => SpanLo(p).CompareTo(SpanLo(q)));

            var coveredTo = SpanLo(list[0]);
            var coveredBy = list[0].Name;
            foreach (var b in list)
            {
                var lo = SpanLo(b);
                var hi = SpanHi(b);
                if (lo - coveredTo > MinGap)
                {
                    row.Gaps++;
                    row.GapTotal += lo - coveredTo;
                    detail.AppendLine("  GAP " + kv.Key + "  " + (lo - coveredTo).ToString("0.###") +
                                      " m at " + coveredTo.ToString("0.###") + ".." + lo.ToString("0.###") +
                                      "   [after " + coveredBy + ", before " + b.Name + "]");
                }

                if (hi > coveredTo)
                {
                    coveredTo = hi;
                    coveredBy = b.Name;
                }
            }
        }
    }

    private static int CountDuplicates(List<Box> boxes, StringBuilder detail)
    {
        var n = 0;
        for (var i = 0; i < boxes.Count; i++)
        for (var j = i + 1; j < boxes.Count; j++)
        {
            if (Mathf.Abs(boxes[i].MinX - boxes[j].MinX) > 0.001f) continue;
            if (Mathf.Abs(boxes[i].MaxX - boxes[j].MaxX) > 0.001f) continue;
            if (Mathf.Abs(boxes[i].MinZ - boxes[j].MinZ) > 0.001f) continue;
            if (Mathf.Abs(boxes[i].MaxZ - boxes[j].MaxZ) > 0.001f) continue;
            n++;
            detail.AppendLine("  DUPLICATE " + boxes[i].Name + " == " + boxes[j].Name);
        }

        return n;
    }

    private static float SpanLo(Box b) => b.RunsX ? b.MinX : b.MinZ;
    private static float SpanHi(Box b) => b.RunsX ? b.MaxX : b.MaxZ;

    private static void GetSize(string name, out int w, out int d)
    {
        w = 0;
        d = 0;
        foreach (var token in name.Split('_'))
        {
            var parts = token.Split('x');
            if (parts.Length != 2) continue;
            if (!int.TryParse(parts[0], out var a)) continue;
            if (!int.TryParse(parts[1], out var b)) continue;
            w = a;
            d = b;
            return;
        }
    }

    private sealed class Row
    {
        public float GapTotal;
        public int Duplicates;
        public int Gaps;
        public string Name;
        public int OutOfBounds;
    }

    private sealed class Box
    {
        public string Name;
        public float PosX;
        public float PosZ;
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;
        public bool RunsX;
    }
}
