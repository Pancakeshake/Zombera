using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Draws a plan view of each building's interior walls straight from the measured geometry, so the
///     layout can be looked at instead of inferred. No rendering pipeline involved: the rectangles are
///     rasterised into a texture and encoded to PNG.
/// </summary>
public static class ProbePlanSheet
{
    private const float Cell = 3f;
    private const int Panel = 900;

    private static readonly string[] Files =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x5/Residential_1_Bedroom_5x5.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/Residential_1_Bedroom_4x3.prefab"
    };

    private static Color32[] _px;
    private static int _w;
    private static int _h;

    public static void Run()
    {
        _w = Panel * 2;
        _h = Panel * 2;
        _px = new Color32[_w * _h];
        FillAll(new Color32(255, 255, 255, 255));

        for (var i = 0; i < Files.Length; i++)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(Files[i]);
            if (go == null) continue;
            DrawPanel(go, (i % 2) * Panel, (1 - i / 2) * Panel);
        }

        var tex = new Texture2D(_w, _h, TextureFormat.RGBA32, false);
        tex.SetPixels32(_px);
        tex.Apply();
        File.WriteAllBytes("artifacts/plan-sheet.png", tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        Debug.Log("ProbePlanSheet wrote artifacts/plan-sheet.png");
    }

    private static void DrawPanel(GameObject go, int px, int py)
    {
        var w = 0;
        var d = 0;
        GetSize(go.name, out w, out d);

        var x0 = -1.5f;
        var x1 = (w - 1) * Cell + 1.5f;
        var z0 = -1.5f;
        var z1 = (d - 1) * Cell + 1.5f;

        var span = Mathf.Max(x1 - x0, z1 - z0) + 1f;
        var scale = (Panel - 40) / span;
        var ox = x0 - (span - (x1 - x0)) * 0.5f - 0.5f;
        var oz = z0 - (span - (z1 - z0)) * 0.5f - 0.5f;

        // Footprint frame.
        Rect(px, py, ox, oz, scale, x0, z0, x1, z1, new Color32(205, 220, 250, 255), true);

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;

            var isDoor = t.name.Contains("Door");
            var fill = isDoor ? new Color32(235, 130, 20, 255) : new Color32(45, 45, 55, 255);
            var bc = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            Rect(px, py, ox, oz, scale, bc.x - e.x, bc.z - e.z, bc.x + e.x, bc.z + e.z, fill, false);
        }
    }

    private static void Rect(int px, int py, float ox, float oz, float scale,
        float x0, float z0, float x1, float z1, Color32 c, bool outlineOnly)
    {
        var ax = px + Mathf.RoundToInt((x0 - ox) * scale);
        var bx = px + Mathf.RoundToInt((x1 - ox) * scale);
        var ay = py + Mathf.RoundToInt((z0 - oz) * scale);
        var by = py + Mathf.RoundToInt((z1 - oz) * scale);
        if (ax > bx)
        {
            var t = ax;
            ax = bx;
            bx = t;
        }

        if (ay > by)
        {
            var t = ay;
            ay = by;
            by = t;
        }

        for (var y = ay; y <= by; y++)
        for (var x = ax; x <= bx; x++)
        {
            var edge = x == ax || x == bx || y == ay || y == by;
            if (outlineOnly && !edge) continue;
            Plot(x, y, c);
        }
    }

    private static void Plot(int x, int y, Color32 c)
    {
        if (x < 0 || y < 0 || x >= _w || y >= _h) return;
        _px[y * _w + x] = c;
    }

    private static void FillAll(Color32 c)
    {
        for (var i = 0; i < _px.Length; i++) _px[i] = c;
    }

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
}
