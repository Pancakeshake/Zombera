// Puts FOUR corner sockets on each sink cabinet, one in each corner of its cutout — the mating half of the
// basin's four corner sockets.
//
// WHY THE MATING HALF WAS MISSING. The cabinets carried a single SnapSocket_Sink at the cutout centre. One point
// cannot describe a rectangle, so a basin could only ever be centred on it: a size mismatch had nowhere to show
// up, and the corner sockets on the basins had nothing to pair with. Four per side makes the registration
// explicit — the basin's FrontLeft lands on the cabinet's FrontLeft, and any disagreement about size or rotation
// becomes a visible gap instead of being absorbed.
//
// EACH CABINET IS MEASURED ON ITS OWN at 160 cells, the resolution where the front lip stops being under-sampled
// (cabinet A read 0.3901 deep at 40 cells and 0.5064 at 160). So every socket really is in ITS OWN gap corner,
// which is what was asked for.
//
// THE CENTRE SOCKET IS KEPT. Existing tooling reads it, and removing it would break those paths for no gain.
// The four corners are the registration set; the centre is a datum.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class AddCabinetHoleCorners
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/cabinet-hole-corners.txt";
    private const string CentreSocket = "SnapSocket_Sink";

    private const int Cells = 160;
    private const float TopBand = 0.05f;
    private const float CapsuleRadius = 0.008f;
    private const float CapsuleHeight = 0.03f;

    private static readonly string[] Families = { "A", "B", "C", "D", "E", "F", "G" };

    private static readonly string[] Names =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(8192);
        var done = 0;

        foreach (var family in Families)
        {
            var path = $"{K}CabinetBase_{family}_Sink Variant.prefab";
            report.AppendLine("=== CabinetBase_" + family + "_Sink");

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

        report.Insert(0, $"[AddCabinetHoleCorners] {done} sink cabinets given four corner sockets.\n" +
                         "Each socket sits in its OWN cabinet's measured gap corner at 160 cells.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static bool DoOne(GameObject contents, string path, StringBuilder report)
    {
        var root = contents.transform;
        if (!TryHeightMap(root, out var map, out var min, out var max))
        {
            report.AppendLine("  !! no geometry");
            return false;
        }

        var threshold = max.y - TopBand;
        var minCol = int.MaxValue;
        var maxCol = int.MinValue;
        var minRow = int.MaxValue;
        var maxRow = int.MinValue;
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

        // Front is -Z on these cabinets, matching the basins, so FL/FR are the low-Z pair.
        var corners = new[]
        {
            new Vector3(x0, max.y, z0),
            new Vector3(x1, max.y, z0),
            new Vector3(x0, max.y, z1),
            new Vector3(x1, max.y, z1),
        };

        for (var i = 0; i < Names.Length; i++)
        {
            var existing = root.Find(Names[i]);
            var socket = existing != null ? existing : new GameObject(Names[i]).transform;
            if (existing == null) socket.SetParent(root, false);

            socket.localPosition = corners[i];
            // Facing UP out of the hole: the basin comes down into it.
            socket.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
            socket.localScale = Vector3.one;

            var capsule = socket.GetComponent<CapsuleCollider>();
            if (capsule == null) capsule = socket.gameObject.AddComponent<CapsuleCollider>();
            capsule.radius = CapsuleRadius;
            capsule.height = CapsuleHeight;
            capsule.direction = 1;
            capsule.isTrigger = true;
            capsule.center = Vector3.zero;
        }

        report.AppendLine($"  gap X=[{x0:F4},{x1:F4}] ({x1 - x0:F4} wide)  Z=[{z0:F4},{z1:F4}] " +
                          $"({z1 - z0:F4} deep)  counter y={max.y:F4}");
        report.AppendLine($"  corners written: FL {corners[0]:F4}  BR {corners[3]:F4}");
        report.AppendLine($"  centre socket {(root.Find(CentreSocket) != null ? "kept as the datum" : "absent")}");

        PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
        return ok;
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

        var triangles = new List<PlanTriangle>(4096);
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
