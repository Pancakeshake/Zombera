// Measures the LivingRoom prop pack so the sockets that the user asked for can be AUTHORED FROM GEOMETRY rather
// than guessed: a sofa's seat height and backrest plane, a table's top surface, a cushion's own footprint and a
// TV's box.
//
// WHY VERTEX BINNING AND NOT A HEIGHT MAP. `SinkSocketAuthoringTool` uses a 52x52 height field because a cutout is
// a region whose TOP SURFACE DROPS and only a height field can see a hole. Nothing here needs that: "how high is
// the geometry in this slice" is a max over the vertices that fall in the slice, which is O(triangles) instead of
// O(cells x triangles). The sink tool's own comment records that the cell-major loop ran past the 30 s command
// timeout on fourteen prefabs; there are 111 prefabs in this folder.
//
// Read-only. Writes artifacts/livingroom-survey.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class LivingRoomSurvey
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";
    private const string TvModel = Folder + "/SM_Television 1.fbx";

    /// <summary>Slices per axis in the profiles. 20 over a 2 m sofa is a 100 mm slice.</summary>
    private const int Bins = 20;

    /// <summary>Mean height of the geometry in each tenth of the Z extent, which is what tells a bed's head end.</summary>
    public static string Run()
    {
        var sb = new StringBuilder(32768);

        sb.AppendLine("== TV MODEL ==");
        SurveyOne(AssetDatabase.LoadAssetAtPath<GameObject>(TvModel), "SM_Television", sb);
        sb.AppendLine();

        foreach (var group in new[] { "Sofa", "Cushion", "Table", "Chair" })
        {
            sb.AppendLine($"== {group.ToUpperInvariant()} ==");
            foreach (var guid in AssetDatabase.FindAssets($"{group} t:Prefab", new[] { Folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var name = Path.GetFileNameWithoutExtension(path);
                if (!name.StartsWith(group, System.StringComparison.Ordinal)) continue;
                SurveyOne(AssetDatabase.LoadAssetAtPath<GameObject>(path), name, sb);
            }

            sb.AppendLine();
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/livingroom-survey.txt", sb.ToString());
        return $"wrote artifacts/livingroom-survey.txt ({sb.Length} chars)";
    }

    private static void SurveyOne(GameObject prefab, string label, StringBuilder sb)
    {
        if (prefab == null)
        {
            sb.AppendLine($"!! {label}: not loadable");
            return;
        }

        var instance = Object.Instantiate(prefab);
        instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        try
        {
            var local = LocalSpace(instance);

            var bounds = LocalBounds(instance, local);
            sb.AppendLine($"{label}  box min({F3(bounds.min)}) max({F3(bounds.max)})  " +
                          $"size X={bounds.size.x:F3} Y={bounds.size.y:F3} Z={bounds.size.z:F3}");

            // Height profiles. Max Y per slice says where the tall geometry is; the count says where the mass is.
            sb.AppendLine("    Y max by local Z  : " + Profile(instance, local, bounds, 2));
            sb.AppendLine("    Y max by local X  : " + Profile(instance, local, bounds, 0));

            // Z extents per X slice, which finds a sofa's arms: the slices where the geometry stops short in Z.
            sb.AppendLine("    Z span by local X : " + Span(instance, local, bounds, 0, 2));
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    /// <summary>Max local Y in each slice of the chosen axis, plus the vertex count.</summary>
    private static string Profile(GameObject instance, Matrix4x4 local, Bounds bounds, int axis)
    {
        var max = new float[Bins];
        var count = new int[Bins];
        for (var i = 0; i < Bins; i++) max[i] = float.MinValue;

        var min = bounds.min[axis];
        var span = Mathf.Max(0.0001f, bounds.size[axis]);

        foreach (var v in Vertices(instance, local))
        {
            var bin = Mathf.Clamp((int)((v[axis] - min) / span * Bins), 0, Bins - 1);
            count[bin]++;
            if (v.y > max[bin]) max[bin] = v.y;
        }

        var sb = new StringBuilder(Bins * 8);
        for (var i = 0; i < Bins; i++)
            sb.Append(count[i] == 0 ? "  --" : $"{max[i],4:F2}").Append(i == Bins - 1 ? "" : " ");
        return sb.ToString();
    }

    /// <summary>Min and max local Z within each X slice, which is how a sofa's arms show up.</summary>
    private static string Span(GameObject instance, Matrix4x4 local, Bounds bounds, int axis, int other)
    {
        var lo = new float[Bins];
        var hi = new float[Bins];
        for (var i = 0; i < Bins; i++) { lo[i] = float.MaxValue; hi[i] = float.MinValue; }

        var min = bounds.min[axis];
        var span = Mathf.Max(0.0001f, bounds.size[axis]);

        foreach (var v in Vertices(instance, local))
        {
            var bin = Mathf.Clamp((int)((v[axis] - min) / span * Bins), 0, Bins - 1);
            if (v[other] < lo[bin]) lo[bin] = v[other];
            if (v[other] > hi[bin]) hi[bin] = v[other];
        }

        var sb = new StringBuilder(Bins * 10);
        for (var i = 0; i < Bins; i++)
            sb.Append(lo[i] > hi[i] ? "    --  " : $"{lo[i]:F2}..{hi[i]:F2}").Append(i == Bins - 1 ? "" : " ");
        return sb.ToString();
    }

    private static IEnumerable<Vector3> Vertices(GameObject instance, Matrix4x4 local)
    {
        foreach (var filter in instance.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null) continue;

            var toLocal = local * filter.transform.localToWorldMatrix;
            var vertices = mesh.vertices;
            for (var i = 0; i < vertices.Length; i++)
                yield return toLocal.MultiplyPoint3x4(vertices[i]);
        }
    }

    /// <summary>Root-local matrix, so every measurement is in the prefab root's own frame.</summary>
    private static Matrix4x4 LocalSpace(GameObject instance) => instance.transform.worldToLocalMatrix;

    private static Bounds LocalBounds(GameObject instance, Matrix4x4 local)
    {
        var any = false;
        var bounds = new Bounds();

        foreach (var v in Vertices(instance, local))
        {
            if (!any) { bounds = new Bounds(v, Vector3.zero); any = true; }
            else bounds.Encapsulate(v);
        }

        return bounds;
    }

    private static string F3(Vector3 v) => $"{v.x:F3},{v.y:F3},{v.z:F3}";
}
