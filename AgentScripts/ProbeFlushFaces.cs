using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Counts interior end-caps landing in the SAME PLANE as a perpendicular neighbour's face, and
///     ranks each building so the prediction can be checked against what is actually visible.
/// </summary>
/// <remarks>
///     Two coplanar faces z-fight over their overlap; the overlap here is the moving wall's thickness
///     (0.101 m) by its height (3 m), i.e. a floor-to-ceiling stripe about 10 cm wide. Ranked by
///     wall-versus-wall joints first, because two identical walls are the most visible case, and a
///     door frame is a different mesh that may simply occlude the joint.
/// </remarks>
public static class ProbeFlushFaces
{
    private const float Eps = 5e-4f;
    private const float FullThickness = 0.05f;

    private static readonly StringBuilder Sb = new StringBuilder();
    private static readonly List<Result> Results = new List<Result>();

    public static void Run()
    {
        Sb.Clear();
        Results.Clear();

        var root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";
        var files = new List<string>();
        foreach (var f in Directory.GetFiles(root, "*.prefab", SearchOption.AllDirectories))
        {
            var p = f.Replace('\\', '/');
            if (!p.Contains("Proxy")) files.Add(p);
        }

        files.Sort();
        var perpendicularPairs = 0;
        foreach (var p in files) perpendicularPairs += Audit(p);

        Results.Sort((x, y) =>
        {
            var c = y.WallVsWall.CompareTo(x.WallVsWall);
            if (c != 0) return c;
            c = y.Full.CompareTo(x.Full);
            return c != 0 ? c : string.CompareOrdinal(x.Name, y.Name);
        });

        Sb.AppendLine();
        Sb.AppendLine("=== RANKED PREDICTION (worst first) ===");
        Sb.AppendLine("building | wallVsWall | wallVsDoor | full | sliver | cleanButts");
        var totalFull = 0;
        var totalWalls = 0;
        var totalButts = 0;
        foreach (var r in Results)
        {
            totalFull += r.Full;
            totalWalls += r.WallVsWall;
            totalButts += r.Butt;
            Sb.AppendLine(r.Name + " | " + r.WallVsWall + " | " + r.WallVsDoor + " | " +
                          r.Full + " | " + r.Sliver + " | " + r.Butt);
        }

        Sb.AppendLine();
        Sb.AppendLine("TOTALS files=" + Results.Count + " perpendicularPairs=" + perpendicularPairs +
                      " zFightingEndCaps=" + totalFull + " ofWhichWallVsWall=" + totalWalls +
                      " cleanButtJoints=" + totalButts);
        File.WriteAllText("artifacts/probe-flushfaces.txt", Sb.ToString());
        Debug.Log("ProbeFlushFaces flush=" + totalFull + " wallVsWall=" + totalWalls +
                  " pairs=" + perpendicularPairs);
    }

    private static int Audit(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null) return 0;

        var boxes = new List<Box>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;
            var bc = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            boxes.Add(new Box
            {
                Name = t.name,
                MinX = bc.x - e.x,
                MaxX = bc.x + e.x,
                MinZ = bc.z - e.z,
                MaxZ = bc.z + e.z,
                RunsX = e.x >= e.z
            });
        }

        if (boxes.Count == 0) return 0;

        var res = new Result { Name = Path.GetFileNameWithoutExtension(path) };
        var detail = new StringBuilder();
        var pairs = 0;

        for (var i = 0; i < boxes.Count; i++)
        for (var j = i + 1; j < boxes.Count; j++)
        {
            if (boxes[i].RunsX == boxes[j].RunsX) continue;
            pairs++;
            var a = boxes[i].RunsX ? boxes[i] : boxes[j];
            var b = boxes[i].RunsX ? boxes[j] : boxes[i];
            var kind = TryFlush(a, b, out var overlap, out var detailText);
            if (kind == Flush.None) continue;
            if (kind == Flush.Butt)
            {
                res.Butt++;
                continue;
            }

            if (overlap >= FullThickness)
            {
                res.Full++;
                if (IsDoor(a.Name) || IsDoor(b.Name)) res.WallVsDoor++;
                else res.WallVsWall++;
            }
            else res.Sliver++;

            detail.AppendLine("  fight(" + overlap.ToString("0.####") + ") " + detailText);
        }

        if (detail.Length > 0)
        {
            Sb.AppendLine("---- " + res.Name + " ----");
            Sb.Append(detail);
        }

        Results.Add(res);
        return pairs;
    }

    private static bool IsDoor(string name) => name.IndexOf("Door", System.StringComparison.Ordinal) >= 0;

    /// <summary>
    ///     <paramref name="a" /> runs along X and <paramref name="b" /> along Z.
    /// </summary>
    /// <remarks>
    ///     ONLY same-facing coplanar faces z-fight. A wall's end cap landing on a neighbour's NEAR face
    ///     puts two faces in one plane pointing at each other; backface culling removes one of them, so
    ///     that is a correct butt joint, not a defect. The defect is the cap landing on the neighbour's
    ///     FAR face — same plane, SAME normal — where both faces are front-facing and fight. A first
    ///     version of this probe accepted all four combinations and so counted every clean butt as a
    ///     fault; the two cases are separated here and reported separately.
    /// </remarks>
    private static Flush TryFlush(Box a, Box b, out float overlap, out string detail)
    {
        overlap = 0f;
        detail = null;

        var zOverlap = Mathf.Min(a.MaxZ, b.MaxZ) - Mathf.Max(a.MinZ, b.MinZ);
        if (zOverlap > Eps)
        {
            if (Mathf.Abs(a.MaxX - b.MaxX) < Eps)
            {
                overlap = zOverlap;
                detail = a.Name + " endX(+) vs " + b.Name + " faceX(+)";
                return Flush.Fight;
            }

            if (Mathf.Abs(a.MinX - b.MinX) < Eps)
            {
                overlap = zOverlap;
                detail = a.Name + " endX(-) vs " + b.Name + " faceX(-)";
                return Flush.Fight;
            }

            if (Mathf.Abs(a.MaxX - b.MinX) < Eps || Mathf.Abs(a.MinX - b.MaxX) < Eps)
            {
                overlap = zOverlap;
                detail = a.Name + " endX vs " + b.Name + " nearFaceX";
                return Flush.Butt;
            }
        }

        var xOverlap = Mathf.Min(a.MaxX, b.MaxX) - Mathf.Max(a.MinX, b.MinX);
        if (xOverlap <= Eps) return Flush.None;

        if (Mathf.Abs(b.MaxZ - a.MaxZ) < Eps)
        {
            overlap = xOverlap;
            detail = b.Name + " endZ(+) vs " + a.Name + " faceZ(+)";
            return Flush.Fight;
        }

        if (Mathf.Abs(b.MinZ - a.MinZ) < Eps)
        {
            overlap = xOverlap;
            detail = b.Name + " endZ(-) vs " + a.Name + " faceZ(-)";
            return Flush.Fight;
        }

        if (Mathf.Abs(b.MaxZ - a.MinZ) < Eps || Mathf.Abs(b.MinZ - a.MaxZ) < Eps)
        {
            overlap = xOverlap;
            detail = b.Name + " endZ vs " + a.Name + " nearFaceZ";
            return Flush.Butt;
        }

        return Flush.None;
    }

    private enum Flush
    {
        None,
        Fight,
        Butt
    }

    private sealed class Result
    {
        public string Name;
        public int Butt;
        public int Full;
        public int Sliver;
        public int WallVsDoor;
        public int WallVsWall;
    }

    private sealed class Box
    {
        public string Name;
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;
        public bool RunsX;
    }
}
