// RenderFitOverlay.cs
// Draws the FITTED garment on top of the body it was fitted to, as a frontal and a lateral projection, so the
// placement can be judged by eye and not only by the residual number.
//
// WHY A SOFTWARE PLOT AND NOT A CAMERA RENDER. The first two attempts used a real camera and both were wrong for
// reasons that had nothing to do with the fit: the first was dominated by every UMA avatar left lying around in the
// scene, and the second was a top-down view because the mesh space is Z-up. Neither failure was visible from the
// numbers. A flat projection has no lights, no shaders, no culling mask and no camera roll, so what is on the image
// is exactly the vertex positions the fitter produced - which is the thing being judged.
//
// COLOURS. Body silhouette dark blue; garment vertices that CLEAR the target are amber; those closer than the target
// but still outside are green; anything with a negative signed distance - i.e. inside the body - is red. Red on this
// image is penetration, full stop.
//
// Runs as an EditorJobQueue job because loading a race body instantiates UMA machinery in the open scene.
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;

public static class RenderFitOverlay
{
    private const string JobName = "render-fit-overlay";
    private const string ReportRelative = "artifacts/uma-fit/fit-overlay.txt";
    private const string OutputName = "fit-overlay.png";

    private const string AlignedPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/" +
        "Meshy_Test_TShirt_FittedAligned.asset";

    private const int PanelWidth = 700;
    private const int PanelHeight = 760;
    private const int Margin = 24;

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName + " (image: artifacts/uma-fit/" + OutputName + ")";
    }

    private static EditorJobResult Run()
    {
        var sb = new StringBuilder();

        if (EditorApplication.isPlaying)
            return EditorJobResult.Failure("refused: cannot load a race body while in play mode.");

        if (!UmaBodyReference.TryLoad("HumanMale", out var body, out var bodyReason) || body == null)
            return EditorJobResult.Failure("body: " + bodyReason);

        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(AlignedPath);
        if (mesh == null) return EditorJobResult.Failure("no mesh asset at " + AlignedPath);

        var query = UmaBodySurfaceQuery.Build(body);
        var garment = mesh.vertices;

        // Read the clearance the fitter actually used out of the stage's own table rather than assuming it.
        var clearance = UmaFitToBodyStage.DefaultClearance("Chest");

        var colours = new Color32[garment.Length];
        var penetrating = 0;
        var thin = 0;
        var clear = 0;
        var totalSigned = 0f;

        for (var i = 0; i < garment.Length; i++)
        {
            if (!query.TryClosest(garment[i], out var hit))
            {
                colours[i] = new Color32(120, 120, 130, 255);
                continue;
            }

            totalSigned += hit.SignedDistance;
            if (hit.SignedDistance < 0f)
            {
                penetrating++;
                colours[i] = new Color32(255, 40, 40, 255);
            }
            else if (hit.SignedDistance < clearance)
            {
                thin++;
                colours[i] = new Color32(80, 230, 110, 255);
            }
            else
            {
                clear++;
                colours[i] = new Color32(245, 190, 60, 255);
            }
        }

        sb.AppendLine("body: " + body.Describe());
        sb.AppendLine("garment: " + mesh.name + " verts=" + garment.Length + " tris=" + (mesh.triangles.Length / 3));
        sb.AppendLine("clearance target = " + clearance.ToString("F4") + " m");
        sb.AppendLine("garment vertices inside body      = " + penetrating);
        sb.AppendLine("garment vertices closer than target = " + thin);
        sb.AppendLine("garment vertices with real clearance = " + clear);
        sb.AppendLine("mean signed distance = " +
                      (totalSigned / Mathf.Max(1, garment.Length)).ToString("F4") + " m");
        sb.AppendLine("garment bounds = " + Fmt(mesh.bounds.center) + " size " + Fmt(mesh.bounds.size));
        sb.AppendLine("body bounds    = " + Fmt(BoundsOf(body.Vertices).center) + " size " +
                      Fmt(BoundsOf(body.Vertices).size));

        var union = BoundsOf(body.Vertices);
        union.Encapsulate(BoundsOf(garment));

        var front = DrawPanel(body, garment, mesh.triangles, colours, union, 0);
        var side = DrawPanel(body, garment, mesh.triangles, colours, union, 1);

        var image = new Texture2D(PanelWidth * 2, PanelHeight, TextureFormat.RGBA32, false);
        var pixels = new Color32[PanelWidth * 2 * PanelHeight];
        var background = new Color32(26, 26, 32, 255);
        for (var i = 0; i < pixels.Length; i++) pixels[i] = background;

        Blit(pixels, front, 0);
        Blit(pixels, side, PanelWidth);

        image.SetPixels32(pixels);
        image.Apply();

        var directory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", "artifacts", "uma-fit");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, OutputName);
        File.WriteAllBytes(path, image.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(image);

        sb.AppendLine("left = FRONT (x across, z up)   right = SIDE (y across, z up)");
        sb.AppendLine("dark blue = body silhouette, amber = garment surface, red dots = penetrating vertices");
        sb.AppendLine("wrote " + path);

        var report = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", ReportRelative);
        File.WriteAllText(report, sb.ToString());
        return EditorJobResult.Success(sb.ToString());
    }

    /// <summary>Projects every body triangle and every garment vertex into one panel.</summary>
    /// <param name="axis">0 = front (x, z); 1 = side (y, z).</param>
    private static Color32[] DrawPanel(
        UmaBodyReference body, Vector3[] garment, int[] garmentTriangles, Color32[] colours, Bounds union, int axis)
    {
        var pixels = new Color32[PanelWidth * PanelHeight];
        var background = new Color32(26, 26, 32, 255);
        for (var i = 0; i < pixels.Length; i++) pixels[i] = background;

        var scale = FitScale(union);
        var centre = new Vector2(
            axis == 0 ? union.center.x : union.center.y, union.center.z);

        // Body silhouette first, filled, so the garment surface sits on top of it - which is what wearing it looks
        // like from outside, and is the only framing in which a sleeve in the wrong PLACE is obvious.
        var bodyColour = new Color32(58, 76, 110, 255);
        var garmentColour = new Color32(226, 168, 58, 255);
        var vertices = body.Vertices;
        var triangles = body.Triangles;

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var a = ToScreen(Project(vertices[triangles[t]], axis), centre, scale);
            var b = ToScreen(Project(vertices[triangles[t + 1]], axis), centre, scale);
            var c = ToScreen(Project(vertices[triangles[t + 2]], axis), centre, scale);
            FillTriangle(pixels, a, b, c, bodyColour);
        }

        for (var t = 0; t + 2 < garmentTriangles.Length; t += 3)
        {
            var a = ToScreen(Project(garment[garmentTriangles[t]], axis), centre, scale);
            var b = ToScreen(Project(garment[garmentTriangles[t + 1]], axis), centre, scale);
            var c = ToScreen(Project(garment[garmentTriangles[t + 2]], axis), centre, scale);
            FillTriangle(pixels, a, b, c, garmentColour);
        }

        // Penetrating vertices are drawn last so nothing can hide them.
        for (var i = 0; i < garment.Length; i++)
        {
            if (colours[i].r < 200 || colours[i].g > 100) continue;
            var p = ToScreen(Project(garment[i], axis), centre, scale);
            Splat(pixels, p, colours[i]);
        }

        return pixels;
    }

    private static float FitScale(Bounds union)
    {
        var usable = PanelWidth - Margin * 2;
        var usableHeight = PanelHeight - Margin * 2;
        var widest = Mathf.Max(union.size.x, union.size.y, 0.0001f);
        var tallest = Mathf.Max(union.size.z, 0.0001f);
        return Mathf.Min(usable / widest, usableHeight / tallest);
    }

    private static Vector2 Project(Vector3 point, int axis) =>
        new(axis == 0 ? point.x : point.y, point.z);

    private static Vector2 ToScreen(Vector2 projected, Vector2 centre, float scale) =>
        new(PanelWidth * 0.5f + (projected.x - centre.x) * scale,
            PanelHeight * 0.5f + (projected.y - centre.y) * scale);

    private static void FillTriangle(Color32[] pixels, Vector2 a, Vector2 b, Vector2 c, Color32 colour)
    {
        var minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
        var maxX = Mathf.Min(PanelWidth - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
        var minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
        var maxY = Mathf.Min(PanelHeight - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));

        var area = Edge(a, b, c);
        if (Mathf.Abs(area) < 1e-4f) return;
        var sign = area < 0f ? -1f : 1f;

        for (var y = minY; y <= maxY; y++)
        for (var x = minX; x <= maxX; x++)
        {
            var p = new Vector2(x + 0.5f, y + 0.5f);
            if (Edge(a, b, p) * sign < 0f) continue;
            if (Edge(b, c, p) * sign < 0f) continue;
            if (Edge(c, a, p) * sign < 0f) continue;
            pixels[y * PanelWidth + x] = colour;
        }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) =>
        (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

    private static void Splat(Color32[] pixels, Vector2 point, Color32 colour)
    {
        var cx = Mathf.RoundToInt(point.x);
        var cy = Mathf.RoundToInt(point.y);

        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
        {
            // A 3x3 splat with the corners dropped reads as a round dot at this density without leaving gaps.
            if (Mathf.Abs(dx) == 1 && Mathf.Abs(dy) == 1) continue;

            var x = cx + dx;
            var y = cy + dy;
            if (x < 0 || x >= PanelWidth || y < 0 || y >= PanelHeight) continue;
            pixels[y * PanelWidth + x] = colour;
        }
    }

    private static void Blit(Color32[] destination, Color32[] panel, int offsetX)
    {
        for (var y = 0; y < PanelHeight; y++)
        for (var x = 0; x < PanelWidth; x++)
            destination[y * (PanelWidth * 2) + offsetX + x] = panel[y * PanelWidth + x];
    }

    private static Bounds BoundsOf(Vector3[] points)
    {
        if (points.Length == 0) return new Bounds();

        var bounds = new Bounds(points[0], Vector3.zero);
        for (var i = 1; i < points.Length; i++) bounds.Encapsulate(points[i]);
        return bounds;
    }

    private static string Fmt(Vector3 v) =>
        "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";
}
