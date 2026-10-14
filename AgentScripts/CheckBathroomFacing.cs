// Which way round each BATHROOM prop faces, decided from the geometry rather than from the front flag.
//
// WHY THIS EXISTS. `RoomPropModule.FrontIsNegativeZ` decides whether `FacingYaw` turns a prop through 180 degrees,
// so a wrong value seats a prop in the right place facing the wall. The bathroom palette carries 0 on all 49
// entries, and an earlier round "confirmed" that by noting `behindPivot == |minDepth|` for a toilet — which proves
// nothing, because the measurer DERIVES behindPivot as `|minDepth|`. It cannot disagree with itself.
//
// TWO INDEPENDENT TESTS, both stated as numbers so they can be read rather than trusted:
//
//   THE TALL END. A fixture's BACK is the plain, tall, flat side that goes against the wall — a toilet's tank, a
//   basin's upstand. The front is the lower, working end: the bowl, the rim, the drawer bank.
//
//   THE DETAILED END. The front carries the drawers, doors, handles, seats and flush mechanisms, so it is the
//   busier side of the silhouette. This is the test that settled the hallway dressers, at 2:1.
//
// Read-only. Writes artifacts/bathroom-facing.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class CheckBathroomFacing
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bathroom-facing.txt";

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        sb.AppendLine("== BATHROOM FACING ==");
        sb.AppendLine("z<0 / z>0 are the two ends of the DEPTH axis, split at the geometry's own centre.");
        sb.AppendLine("A fixture's back is its TALL side and its plain side; its front is the LOW, BUSY side.");
        sb.AppendLine();
        sb.AppendLine($"{"prefab",-36} {"flag",4} {"verts -Z:+Z",14} {"maxY -Z:+Z",14} " +
                      $"{"tall=back",10} {"busy=front",11}");
        sb.AppendLine(new string('-', 100));

        var byKind = new Dictionary<string, int>(8);

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null)
                continue;

            var path = AssetDatabase.GUIDToAssetPath(entry.guid);
            var prefab = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                sb.AppendLine($"{entry.prefabName,-36} !! not found");
                continue;
            }

            Sample(prefab, out var backVerts, out var frontVerts, out var backTop, out var frontTop,
                out var centreZ);

            // The back is the TALL end, so the front is -Z when the +Z end is the taller one.
            var tallEndIsFront = backTop > frontTop;
            // The front is the BUSY end, so the front is -Z when -Z carries more vertices.
            var busyEndIsFront = backVerts > frontVerts;

            var verdict = tallEndIsFront == busyEndIsFront
                ? tallEndIsFront ? "FRONT is -Z (flag 1)" : "FRONT is +Z (flag 0)"
                : "AMBIGUOUS";

            if (verdict.StartsWith("FRONT", System.StringComparison.Ordinal))
            {
                var kind = KindOf(entry.prefabName);
                byKind.TryGetValue(kind + "|" + verdict, out var n);
                byKind[kind + "|" + verdict] = n + 1;
            }

            sb.AppendLine($"{entry.prefabName,-36} {(entry.frontIsNegativeZ ? 1 : 0),4} " +
                          $"{backVerts,6}:{frontVerts,-6} {backTop,6:F2}:{frontTop,-6:F2} " +
                          $"{(backTop > frontTop ? "-Z" : "+Z"),10} " +
                          $"{(backVerts > frontVerts ? "-Z" : "+Z"),11}   {verdict}   z0={centreZ:F3}");
        }

        sb.AppendLine();
        sb.AppendLine("== VERDICT BY KIND ==");
        var keys = new List<string>(byKind.Keys);
        keys.Sort(System.StringComparer.Ordinal);
        foreach (var key in keys)
        {
            var split = key.IndexOf('|');
            sb.AppendLine($"    {key.Substring(0, split),-18} {key.Substring(split + 1),-24} {byKind[key]}");
        }

        Write(sb);
        return sb.ToString();
    }

    /// <summary>Vertex counts and top height on each side of the geometry's own depth centre.</summary>
    private static void Sample(
        GameObject prefab, out int backVerts, out int frontVerts, out float backTop, out float frontTop,
        out float centreZ)
    {
        backVerts = 0;
        frontVerts = 0;
        backTop = float.MinValue;
        frontTop = float.MinValue;
        centreZ = 0f;

        var points = new List<Vector3>(4096);
        var minZ = float.MaxValue;
        var maxZ = float.MinValue;

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            var matrix = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            foreach (var vertex in mesh.vertices)
            {
                var local = matrix.MultiplyPoint3x4(vertex);
                points.Add(local);
                minZ = Mathf.Min(minZ, local.z);
                maxZ = Mathf.Max(maxZ, local.z);
            }
        }

        if (points.Count == 0)
        {
            backTop = 0f;
            frontTop = 0f;
            return;
        }

        centreZ = (minZ + maxZ) * 0.5f;

        foreach (var point in points)
        {
            if (point.z < centreZ)
            {
                backVerts++;
                backTop = Mathf.Max(backTop, point.y);
            }
            else
            {
                frontVerts++;
                frontTop = Mathf.Max(frontTop, point.y);
            }
        }
    }

    /// <summary>The kind a renamed prefab carries — the part before the first underscore.</summary>
    private static string KindOf(string name)
    {
        var cut = name.IndexOf('_');
        return cut > 0 ? name.Substring(0, cut) : name;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
