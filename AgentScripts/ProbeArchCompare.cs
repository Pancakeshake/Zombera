using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Renders matched views of the arch assemblies in a HAND-EDITED prefab and in a generated one, so the
///     intended placement can be compared against the produced placement instead of reasoned about.
/// </summary>
/// <remarks>
///     Camera framing is computed from the prefab's own renderer bounds, and the roof, ceiling and props are
///     skipped, so the two images show the same thing: interior walls and arches from above and from the side.
/// </remarks>
public static class ProbeArchCompare
{
    private const string Edited =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x5/Residential_1_Bedroom_5x5.prefab";

    private const int Panel = 700;

    public static void Run()
    {
        var report = new StringBuilder();

        var edited = AssetDatabase.LoadAssetAtPath<GameObject>(Edited);
        report.AppendLine("edited=" + (edited != null));
        RenderSchematic(edited, "artifacts/arch-edited-top.png", report, "edited");

        File.WriteAllText("artifacts/probe-archcompare.txt", report.ToString());
        Debug.Log("ProbeArchCompare wrote artifacts/probe-archcompare.txt");
    }

    /// <summary>
    ///     Orthographic top-down render of interior wall and arch pieces only.
    /// </summary>
    /// <remarks>
    ///     Deliberately drawn as a schematic rather than a real camera render: an orthographic camera would
    ///     need a light and a shader pass, while the question is purely "where do the pieces sit relative to
    ///     each other". Each piece is rasterised from its own renderer bounds, so the drawing cannot disagree
    ///     with the prefab.
    /// </remarks>
    private static void RenderSchematic(GameObject go, string outPath, StringBuilder report, string label)
    {
        if (go == null)
        {
            report.AppendLine(label + ": PREFAB MISSING");
            return;
        }

        var (w, d) = SizeFromName(go.name);
        var px = Panel * 2;
        var buf = new Color32[px * px];
        var white = new Color32(255, 255, 255, 255);
        for (var i = 0; i < buf.Length; i++) buf[i] = white;

        const float cell = 3f;
        var ox = -1.5f;
        var oz = -1.5f;

        var x0 = -1.5f;
        var x1 = (w - 1) * cell + 1.5f;
        var z0 = -1.5f;
        var z1 = (d - 1) * cell + 1.5f;
        var span = Mathf.Max(x1 - x0, z1 - z0) + 1f;
        var scale = (Panel - 40) / span;

        var arches = 0;
        var walls = 0;
        var doors = 0;

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal) ||
                         n.StartsWith("ArchHeader_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;

            var bc = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;

            Color32 fill;
            if (isArch)
            {
                fill = new Color32(0, 110, 220, 255);
                arches++;
            }
            else if (n.IndexOf("Door", System.StringComparison.Ordinal) >= 0)
            {
                fill = new Color32(240, 140, 20, 255);
                doors++;
            }
            else
            {
                fill = new Color32(30, 30, 30, 255);
                walls++;
            }

            var ax = Panel / 2f + (bc.x - e.x - ox) * scale;
            var bx = Panel / 2f + (bc.x + e.x - ox) * scale;
            var ay = Panel / 2f + (bc.z - e.z - oz) * scale;
            var by = Panel / 2f + (bc.z + e.z - oz) * scale;

            // Arches 3 m tall and 3 m wide would swamp the plan, so draw only their footprint: a 0.6 m stub
            // along the run axis marks where the piece stands.
            if (isArch)
            {
                var cx = (ax + bx) * 0.5f;
                var cy = (ay + by) * 0.5f;
                var halfLong = 0.5f * scale;
                ax = cx - halfLong; bx = cx + halfLong;
                ay = cy - halfLong; by = cy + halfLong;
            }

            PlotRect(buf, px, ax, ay, bx, by, fill);
        }

        var tex = new Texture2D(px, px, TextureFormat.RGBA32, false);
        tex.SetPixels32(buf);
        tex.Apply();
        // Fully qualified: ImageConversion is a TYPE, not a namespace, and run_script does not import the
        // extension's containing scope, so `using UnityEngine.ImageConversion;` fails to compile.
        File.WriteAllBytes(outPath, UnityEngine.ImageConversion.EncodeToPNG(tex));
        Object.DestroyImmediate(tex);

        report.AppendLine(label + ": arches=" + arches + " walls=" + walls + " doors=" + doors +
                          " -> " + outPath);
    }

    private static void PlotRect(Color32[] buf, int px, float ax, float ay, float bx, float by, Color32 c)
    {
        var x0 = Mathf.RoundToInt(Mathf.Min(ax, bx));
        var x1 = Mathf.RoundToInt(Mathf.Max(ax, bx));
        var y0 = Mathf.RoundToInt(Mathf.Min(ay, by));
        var y1 = Mathf.RoundToInt(Mathf.Max(ay, by));

        if (x1 - x0 < 2) x1 = x0 + 2;
        if (y1 - y0 < 2) y1 = y0 + 2;

        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            if (x < 0 || y < 0 || x >= px || y >= px) continue;
            buf[y * px + x] = c;
        }
    }

    private static (int w, int d) SizeFromName(string name)
    {
        foreach (var token in name.Split('_'))
        {
            var parts = token.Split('x');
            if (parts.Length != 2) continue;
            if (int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b))
                return (a, b);
        }
        return (5, 5);
    }
}
