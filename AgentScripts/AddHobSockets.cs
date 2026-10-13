// One centre socket on each gas stove and one in the exact middle of each base cabinet's worktop.
//
// WHY ONE AND NOT FOUR. The sink needed four because it drops into a cutout and its rim has to reach every edge;
// a mismatch in size or shape shows up as a corner hanging over the hole. A hob just sits on the worktop, so the
// only question is where its centre goes — and one socket answers that exactly. The stove origins already sit on
// their contact plane (min Y = 0.0000 on all seven), so the vertical part needs no datum at all.
//
// THE CABINET SOCKET IS AT THE MIDDLE OF THE WORKTOP SURFACE, measured from the top surface itself rather than
// from the prefab bounds. The bounds include the door and its overhang, so a bounds centre sits about 11 mm
// forward of the real worktop middle — close enough to look right and wrong enough to matter.
//
// SINK CABINETS ARE EXCLUDED: their worktop has a hole where the socket would land. Corner units are excluded
// too, since a hob does not go on one.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class AddHobSockets
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/hob-sockets.txt";
    private const string SocketName = "SnapSocket_Hob";

    private const int Cells = 96;
    private const float TopBand = 0.02f;
    private const float BaseBand = 0.020f;
    private const float CapsuleRadius = 0.01f;
    private const float CapsuleHeight = 0.04f;

    private static readonly string[] Families = { "A", "B", "C", "D", "E", "F", "G" };

    public static string Run()
    {
        var report = new StringBuilder(12288);
        var cabinets = 0;
        var stoves = 0;

        report.AppendLine("══ CABINETS — one socket at the middle of the worktop surface ══");
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { K.TrimEnd('/') }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            if (!name.StartsWith("CabinetBase_", System.StringComparison.Ordinal)) continue;
            if (name.Contains("_Sink") || name.Contains("Corner")) continue;

            if (DoCabinet(path, name, report)) cabinets++;
        }

        report.AppendLine();
        report.AppendLine("══ GAS STOVES — one socket at the centre of the base contact patch ══");
        for (var i = 1; i <= 7; i++)
        {
            var path = $"{K}GasStove{i:00} Variant.prefab";
            if (DoStove(path, $"GasStove{i:00}", report)) stoves++;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[AddHobSockets] {cabinets} cabinets and {stoves} stoves given a {SocketName} socket.\n" +
                         "Cabinet sockets face UP into the hob; stove sockets face DOWN onto the worktop.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static bool DoCabinet(string path, string label, StringBuilder report)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null) return false;

        try
        {
            if (!TryHeightMap(contents.transform, out var map, out var min, out var max)) return false;

            // The worktop surface: cells within a whisker of the top.
            var threshold = max.y - TopBand;
            var x0 = float.MaxValue;
            var x1 = float.MinValue;
            var z0 = float.MaxValue;
            var z1 = float.MinValue;
            var sizeX = max.x - min.x;
            var sizeZ = max.z - min.z;
            var count = 0;

            for (var row = 0; row < Cells; row++)
            for (var col = 0; col < Cells; col++)
            {
                var y = map[row * Cells + col];
                if (float.IsNaN(y) || y < threshold) continue;

                var x = min.x + sizeX * (col + 0.5f) / Cells;
                var z = max.z - sizeZ * (row + 0.5f) / Cells;
                x0 = Mathf.Min(x0, x);
                x1 = Mathf.Max(x1, x);
                z0 = Mathf.Min(z0, z);
                z1 = Mathf.Max(z1, z);
                count++;
            }

            if (count == 0)
            {
                report.AppendLine($"  {label,-28} !! no worktop surface");
                return false;
            }

            var centreX = (x0 + x1) * 0.5f;
            var centreZ = (z0 + z1) * 0.5f;

            Write(contents.transform, new Vector3(centreX, max.y, centreZ),
                Quaternion.LookRotation(Vector3.up, Vector3.forward), report, label,
                $"worktop X=[{x0:F4},{x1:F4}] Z=[{z0:F4},{z1:F4}]  top y={max.y:F4}");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
            return ok;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static bool DoStove(string path, string label, StringBuilder report)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null) return false;

        try
        {
            var toRoot = contents.transform.worldToLocalMatrix;
            var x0 = float.MaxValue;
            var x1 = float.MinValue;
            var z0 = float.MaxValue;
            var z1 = float.MinValue;
            var minY = float.MaxValue;
            var count = 0;

            var all = new List<Vector3>(8192);
            foreach (var filter in contents.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                foreach (var v in mesh.vertices)
                {
                    var p = matrix.MultiplyPoint3x4(v);
                    all.Add(p);
                    minY = Mathf.Min(minY, p.y);
                }
            }

            if (all.Count == 0) return false;

            // Only the vertices near the bottom: the contact patch, not the widest part of the body.
            var cut = minY + BaseBand;
            foreach (var p in all)
            {
                if (p.y > cut) continue;
                count++;
                x0 = Mathf.Min(x0, p.x);
                x1 = Mathf.Max(x1, p.x);
                z0 = Mathf.Min(z0, p.z);
                z1 = Mathf.Max(z1, p.z);
            }

            if (count == 0)
            {
                report.AppendLine($"  {label,-28} !! no base contact vertices");
                return false;
            }

            var centreX = (x0 + x1) * 0.5f;
            var centreZ = (z0 + z1) * 0.5f;

            Write(contents.transform, new Vector3(centreX, minY, centreZ),
                Quaternion.LookRotation(Vector3.down, Vector3.forward), report, label,
                $"base X=[{x0:F4},{x1:F4}] Z=[{z0:F4},{z1:F4}]  contact y={minY:F4}");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
            return ok;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void Write(Transform root, Vector3 position, Quaternion rotation, StringBuilder report,
        string label, string detail)
    {
        var existing = root.Find(SocketName);
        var socket = existing != null ? existing : new GameObject(SocketName).transform;
        if (existing == null) socket.SetParent(root, false);

        socket.localPosition = position;
        socket.localRotation = rotation;
        socket.localScale = Vector3.one;

        var capsule = socket.GetComponent<CapsuleCollider>();
        if (capsule == null) capsule = socket.gameObject.AddComponent<CapsuleCollider>();
        capsule.radius = CapsuleRadius;
        capsule.height = CapsuleHeight;
        capsule.direction = 1;
        capsule.isTrigger = true;
        capsule.center = Vector3.zero;

        report.AppendLine($"  {label,-28} socket {position:F4}  fwd={socket.forward:F2}");
        report.AppendLine($"  {"",-28} {detail}");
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
