// Authors the sink REGISTRATION socket on ONE sink cabinet and ONE basin, so the pair can be checked by eye.
//
// Written as a standalone script rather than through the editor tool, because a newly created editor file is not
// visible to the in-memory script compiler until the domain reloads — and this needs no new project code, only
// PrefabUtility and Transform. The socket name is a literal for the same reason.
//
// The cabinet socket is MEASURED (cutout centre, on the counter surface, facing up out of the hole). The basin
// socket is an ESTIMATE, because the basins have no flat rim — their topmost geometry is the tap — so the datum
// is the highest height that still covers a decent share of the footprint. The value chosen is printed.
//
// Objects are seated by making the two sockets COINCIDE, not by mating their forwards:
//     PropSnapSockets.TryPlaceSocketAt(basin, "SnapSocket_Sink", cabinetSocket.position, rotation)
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class AuthorOneSinkSocket
{
    private const string SocketName = "SnapSocket_Sink";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/sink-sockets-all.txt";

    private const int Cells = 40;
    private const float TopBand = 0.05f;
    private const float DeckCoverage = 0.15f;

    /// <summary>
    ///     Correction applied to the BASIN socket's local X, in metres.
    /// </summary>
    /// <remarks>
    ///     The socket lands on the basin's bounds centre, which is the wrong datum if the BOWL is not centred
    ///     inside those bounds — the bowl then sits off-centre in the cutout while the bounds look centred. This
    ///     is the single knob for that.
    ///     SIGN, established by test and NOT by reasoning: +0.03 moved the basin the WRONG way and -0.03 is
    ///     correct. My armchair derivation predicted the opposite, from the cabinet's local +X facing world -X
    ///     plus the inverse of the socket offset. Two sign inversions chained, and I got the composition
    ///     backwards. Do not re-derive this — it is measured.
    /// </remarks>
    private const float BasinSocketOffsetX = -0.03f;

    public static string Run()
    {
        var report = new StringBuilder(16384);
        var cabinets = 0;
        var basins = 0;

        foreach (var family in new[] { "A", "B", "C", "D", "E", "F", "G" })
        {
            if (DoCabinet($"{K}CabinetBase_{family}_Sink Variant.prefab", report)) cabinets++;
        }

        for (var i = 1; i <= 7; i++)
        {
            if (DoBasin($"{K}Sink{i:00} Variant.prefab", report)) basins++;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[SinkSockets] {cabinets} sink cabinets and {basins} basins updated.\n" +
                         $"X correction {BasinSocketOffsetX * 1000f:+0.0;-0.0;0.0} mm, tuned on Sink01 only — " +
                         "the other basins inherit it and were NOT individually checked.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static bool DoCabinet(string path, StringBuilder report)
    {
        report.AppendLine("=== " + path);
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null) return false;

        try
        {
            if (!TryHeightMap(contents, out var map, out var min, out var max)) return false;

            var threshold = max.y - TopBand;
            var minCol = int.MaxValue;
            var maxCol = int.MinValue;
            var minRow = int.MaxValue;
            var maxRow = int.MinValue;
            var deepest = float.MaxValue;
            var count = 0;

            for (var row = 0; row < Cells; row++)
            for (var col = 0; col < Cells; col++)
            {
                var y = map[row * Cells + col];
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
                report.AppendLine("  !! no cutout found");
                return false;
            }

            var sizeX = max.x - min.x;
            var sizeZ = max.z - min.z;
            var x0 = min.x + sizeX * minCol / Cells;
            var x1 = min.x + sizeX * (maxCol + 1) / Cells;
            var z1 = max.z - sizeZ * minRow / Cells;
            var z0 = max.z - sizeZ * (maxRow + 1) / Cells;
            var centreX = (x0 + x1) * 0.5f;
            var centreZ = (z0 + z1) * 0.5f;

            WriteSocket(contents.transform, new Vector3(centreX, max.y, centreZ),
                Quaternion.LookRotation(Vector3.up, Vector3.forward), report);

            report.AppendLine($"  cutout X=[{x0:F4},{x1:F4}] ({x1 - x0:F4} wide)  Z=[{z0:F4},{z1:F4}] " +
                              $"({z1 - z0:F4} deep)");
            report.AppendLine($"  centre X={centreX:F4} Z={centreZ:F4}, counter y={max.y:F4}, " +
                              $"recess {max.y - deepest:F4} m deep");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
            return ok;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static bool DoBasin(string path, StringBuilder report)
    {
        report.AppendLine("=== " + path);
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null) return false;

        try
        {
            if (!TryHeightMap(contents, out var map, out var min, out var max)) return false;

            var deckY = FindDeck(map, min, max);
            if (float.IsNaN(deckY))
            {
                report.AppendLine("  !! no deck plateau found");
                return false;
            }

            var sizeX = max.x - min.x;
            var sizeZ = max.z - min.z;
            var minCol = int.MaxValue;
            var maxCol = int.MinValue;
            var minRow = int.MaxValue;
            var maxRow = int.MinValue;

            for (var row = 0; row < Cells; row++)
            for (var col = 0; col < Cells; col++)
            {
                var y = map[row * Cells + col];
                if (float.IsNaN(y) || Mathf.Abs(y - deckY) > 0.02f) continue;
                minCol = Mathf.Min(minCol, col);
                maxCol = Mathf.Max(maxCol, col);
                minRow = Mathf.Min(minRow, row);
                maxRow = Mathf.Max(maxRow, row);
            }

            var centreX = minCol > maxCol ? 0f : min.x + sizeX * (minCol + maxCol + 1) * 0.5f / Cells;
            var centreZ = minRow > maxRow ? 0f : max.z - sizeZ * (minRow + maxRow + 1) * 0.5f / Cells;
            var socketX = centreX + BasinSocketOffsetX;

            WriteSocket(contents.transform, new Vector3(socketX, deckY, centreZ),
                Quaternion.LookRotation(Vector3.down, Vector3.forward), report);

            report.AppendLine($"  deck plane y={deckY:F4} LOCAL — an ESTIMATE (no flat rim; the top is the tap)");
            report.AppendLine($"  deck centre X={centreX:F4} Z={centreZ:F4}; bounds Y=[{min.y:F4},{max.y:F4}]");
            report.AppendLine($"  BASIN X CORRECTION = {BasinSocketOffsetX * 1000f:+0.0;-0.0;0.0} mm  " +
                              $"-> socket X {socketX:F4}  (a positive value moves the basin toward +X in WORLD " +
                              "terms, because the cabinet's local +X faces world -X)");
            report.AppendLine($"  NOTE the basin is {sizeX:F4} x {sizeZ:F4} against the cabinet's cutout — " +
                              "check the sizes before trusting a seat");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
            return ok;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void WriteSocket(Transform root, Vector3 localPosition, Quaternion localRotation,
        StringBuilder report)
    {
        var existing = root.Find(SocketName);
        var socket = existing != null ? existing : new GameObject(SocketName).transform;
        if (existing == null) socket.SetParent(root, false);

        socket.localPosition = localPosition;
        socket.localRotation = localRotation;
        socket.localScale = Vector3.one;
        report.AppendLine($"  {SocketName} {(existing == null ? "added" : "set")} at {localPosition:F4} " +
                          $"fwd={socket.forward:F3}");
    }

    /// <summary>The highest height still covering a decent share of the footprint — the deck, not the tap.</summary>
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

        var needed = Mathf.Max(1, Mathf.RoundToInt(covered * DeckCoverage));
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

    /// <summary>Top surface per plan cell. The plan bounding-box reject is what keeps this off the main thread.</summary>
    private static bool TryHeightMap(GameObject prefab, out float[] map, out Vector3 min, out Vector3 max)
    {
        map = null;
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var triangles = new List<PlanTriangle>(8192);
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
