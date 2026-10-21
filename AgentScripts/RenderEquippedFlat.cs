// RenderEquippedFlat.cs
// A shaded picture of the item EQUIPPED, drawn in software from the assembled UMA avatar's own merged mesh.
//
// WHY SOFTWARE AND NOT A CAMERA. The camera version of this produced an almost empty frame: a lit render depends on the
// layer mask, the materials UMA generated, the light rig and the camera transform all agreeing, and when they do not
// the failure is silent picture-shaped evidence that answers nothing. This draws the vertices and triangles the avatar
// actually generated, with a z-buffer for hidden surfaces, so what is on the image is the geometry that will ship.
//
// The body and the garment are drawn in different colours because the whole question is "is the shirt ON the body, in
// the right place, and does it cover what a shirt should cover".
//
// Runs as an EditorJobQueue job: it instantiates and generates a UMA avatar in the open scene.
using System;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class RenderEquippedFlat
{
    private const string JobName = "render-equipped-flat";
    private const string OutputName = "equipped.png";
    private const string ReportRelative = "artifacts/uma-fit/equipped-flat.txt";
    private const string Race = "HumanMale";

    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/UMA_Meshy_Test_TShirt/" +
        "Meshy_Test_TShirt_Recipe.asset";

    private const int PanelWidth = 520;
    private const int PanelHeight = 900;
    private const int Margin = 30;

    /// <summary>View angles in degrees about the vertical axis: front, three-quarter, side.</summary>
    private static readonly float[] Angles = { 0f, 35f, 90f };

    private static readonly Color32 BodyColour = new(196, 158, 130, 255);
    private static readonly Color32 GarmentColour = new(238, 238, 244, 255);
    private static readonly Color32 Background = new(24, 24, 30, 255);

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName + " (image: artifacts/uma-fit/" + OutputName + ")";
    }

    private static EditorJobResult Run()
    {
        if (EditorApplication.isPlaying) return EditorJobResult.Failure("refused: in play mode.");

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null) return EditorJobResult.Failure("no UMAGeneratorBuiltin in the open scene.");

        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return EditorJobResult.Failure("no recipe at " + RecipePath);

        var tempRoot = new GameObject("~EquippedFlatRender");
        var sb = new StringBuilder();

        try
        {
            var avatar = UmaDressedAvatar.Build(tempRoot.transform, "Equipped", Race, recipe, generator);
            var component = avatar != null ? avatar.GetComponent<DynamicCharacterAvatar>() : null;
            if (component?.umaData == null) return EditorJobResult.Failure("the dressed avatar did not build.");

            var renderers = component.umaData.GetRenderers();
            var renderer = renderers != null && renderers.Length > 0 ? renderers[0] : null;
            if (renderer?.sharedMesh == null) return EditorJobResult.Failure("the dressed avatar produced no mesh.");

            var mesh = renderer.sharedMesh;
            if (mesh.subMeshCount < 2)
                return EditorJobResult.Failure("the merged mesh has one submesh - the recipe did not apply.");

            // RENDER THE SKINNED RESULT, NOT THE BIND DATA. mesh.vertices is what the fitter produced and it looks
            // right; BakeMesh is what the renderer actually draws. Plotting the bind data is why earlier pictures
            // disagreed with what the item looks like equipped - the skinned garment sinks centimetres relative to the
            // body, and only the baked mesh shows that.
            var baked = new Mesh();
            renderer.BakeMesh(baked);
            mesh = baked;

            // BakeMesh comes back in the avatar root s rotated frame (height along +Y). This is a DISPLAY rotation
            // only, to stand the character up for reading; it does not change any relative geometry, which is the
            // thing being judged.
            var vertices = mesh.vertices;
            for (var i = 0; i < vertices.Length; i++)
                vertices[i] = new Vector3(vertices[i].x, -vertices[i].z, vertices[i].y);

            sb.AppendLine("SKINNED merged verts=" + vertices.Length + " submeshes=" + mesh.subMeshCount +
                          " (garment = last)");

            var sheet = new Texture2D(PanelWidth * Angles.Length, PanelHeight, TextureFormat.RGB24, false);
            var pixels = new Color32[sheet.width * sheet.height];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = Background;

            var soloSheet = new Texture2D(PanelWidth * Angles.Length, PanelHeight, TextureFormat.RGB24, false);
            var soloPixels = new Color32[soloSheet.width * soloSheet.height];
            for (var i = 0; i < soloPixels.Length; i++) soloPixels[i] = Background;

            var bounds = BoundsOf(vertices);
            var scale = Mathf.Min((PanelWidth - Margin * 2) / Mathf.Max(bounds.size.x, 0.01f),
                                  (PanelHeight - Margin * 2) / Mathf.Max(bounds.size.z, 0.01f));

            for (var view = 0; view < Angles.Length; view++)
            {
                var drawn = DrawPanel(pixels, sheet.width, vertices, mesh, bounds, scale,
                                      view * PanelWidth, Angles[view], false);
                var solo = DrawPanel(soloPixels, soloSheet.width, vertices, mesh, bounds, scale,
                                      view * PanelWidth, Angles[view], true);
                sb.AppendLine("view " + Angles[view].ToString("F0") + " deg: " + drawn +
                              " triangle(s) with body, " + solo + " garment-only");
            }

            Object.DestroyImmediate(baked);

            sheet.SetPixels32(pixels);
            sheet.Apply();

            var directory = Path.Combine(
                Directory.GetParent(Application.dataPath)?.FullName ?? ".", "artifacts", "uma-fit");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, OutputName);
            File.WriteAllBytes(path, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);

            soloSheet.SetPixels32(soloPixels);
            soloSheet.Apply();
            var soloPath = Path.Combine(directory, "shirt-only.png");
            File.WriteAllBytes(soloPath, soloSheet.EncodeToPNG());
            Object.DestroyImmediate(soloSheet);
            sb.AppendLine("wrote " + soloPath);

            sb.AppendLine("wrote " + path);
            Write(sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
        finally
        {
            Object.DestroyImmediate(tempRoot);
        }
    }

    /// <summary>Rasterises one view with a z-buffer, shading each triangle by a fixed world light.</summary>
    private static int DrawPanel(
        Color32[] pixels, int sheetWidth, Vector3[] vertices, Mesh mesh, Bounds bounds, float scale,
        int offsetX, float angleDegrees, bool garmentOnly)
    {
        var angle = angleDegrees * Mathf.Deg2Rad;
        var cos = Mathf.Cos(angle);
        var sin = Mathf.Sin(angle);

        var depths = new float[PanelWidth * PanelHeight];
        for (var i = 0; i < depths.Length; i++) depths[i] = float.MaxValue;

        var light = new Vector3(0.35f, -0.65f, 0.68f).normalized;
        var drawn = 0;

        for (var s = 0; s < mesh.subMeshCount; s++)
        {
            var isGarment = s == mesh.subMeshCount - 1;
            if (garmentOnly && !isGarment) continue;

            var colour = isGarment ? GarmentColour : BodyColour;
            var triangles = mesh.GetTriangles(s);

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = triangles[t];
                var b = triangles[t + 1];
                var c = triangles[t + 2];
                if (a >= vertices.Length || b >= vertices.Length || c >= vertices.Length) continue;

                var normal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (normal.sqrMagnitude < 1e-14f) continue;
                normal.Normalize();

                // BACK-FACE CULL. The garment is a single-sided shell: without culling, the far side of the
                // shirt competes with the body in the depth buffer and the result looks like a fragmented shirt
                // even when only 1.1% of it is inside the body (measured). Only faces pointing at the camera.
                if (normal.x * sin + normal.y * cos > 0f) continue;

                var shade = 0.30f + 0.70f * Mathf.Abs(Vector3.Dot(normal, light));
                var shaded = new Color32(
                    (byte)Mathf.Clamp(colour.r * shade, 0f, 255f),
                    (byte)Mathf.Clamp(colour.g * shade, 0f, 255f),
                    (byte)Mathf.Clamp(colour.b * shade, 0f, 255f),
                    255);

                var pa = Project(vertices[a], cos, sin, bounds, scale);
                var pb = Project(vertices[b], cos, sin, bounds, scale);
                var pc = Project(vertices[c], cos, sin, bounds, scale);

                if (Rasterise(pixels, sheetWidth, offsetX, depths, pa, pb, pc, shaded)) drawn++;
            }
        }

        return drawn;
    }

    /// <summary>Screen position plus depth: x/y rotated about the vertical axis, z is up, depth is toward the viewer.</summary>
    private static Vector3 Project(Vector3 point, float cos, float sin, Bounds bounds, float scale)
    {
        var horizontal = point.x * cos - point.y * sin;
        var depth = point.x * sin + point.y * cos;

        var centreHorizontal = bounds.center.x * cos - bounds.center.y * sin;

        return new Vector3(
            PanelWidth * 0.5f + (horizontal - centreHorizontal) * scale,
            PanelHeight * 0.5f + (point.z - bounds.center.z) * scale,
            depth);
    }

    private static bool Rasterise(
        Color32[] pixels, int sheetWidth, int offsetX, float[] depths, Vector3 a, Vector3 b, Vector3 c, Color32 colour)
    {
        var minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
        var maxX = Mathf.Min(PanelWidth - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
        var minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
        var maxY = Mathf.Min(PanelHeight - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));

        var area = Edge(a, b, c);
        if (Mathf.Abs(area) < 1e-5f) return false;

        var sign = area < 0f ? -1f : 1f;
        var wrote = false;

        for (var y = minY; y <= maxY; y++)
        for (var x = minX; x <= maxX; x++)
        {
            var p = new Vector2(x + 0.5f, y + 0.5f);
            if (Edge(a, b, p) * sign < 0f) continue;
            if (Edge(b, c, p) * sign < 0f) continue;
            if (Edge(c, a, p) * sign < 0f) continue;

            // Barycentric depth so a triangle is not flat-shaded against its own neighbours across a crease.
            var wa = Edge(b, c, p) * sign / Mathf.Abs(area);
            var wb = Edge(c, a, p) * sign / Mathf.Abs(area);
            var wc = Mathf.Max(0f, 1f - wa - wb);
            var depth = a.z * wa + b.z * wb + c.z * wc;

            var index = y * PanelWidth + x;
            if (depth >= depths[index]) continue;

            depths[index] = depth;
            pixels[y * sheetWidth + offsetX + x] = colour;
            wrote = true;
        }

        return wrote;
    }

    private static float Edge(Vector3 a, Vector3 b, Vector3 p) =>
        (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

    private static float Edge(Vector3 a, Vector3 b, Vector2 p) =>
        (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

    private static Bounds BoundsOf(Vector3[] points)
    {
        if (points.Length == 0) return new Bounds();

        var bounds = new Bounds(points[0], Vector3.zero);
        for (var i = 1; i < points.Length; i++) bounds.Encapsulate(points[i]);
        return bounds;
    }

    private static void Write(StringBuilder sb)
    {
        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
