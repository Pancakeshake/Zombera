// RenderPipelineSteps.cs
// One image, four panels, left to right, at the SAME scale: base mesh -> decimated -> fitted -> worn (skinned).
// The point is to make the first wrong step obvious rather than to make a pretty picture.
//
// Software rasteriser (back-face culled, nearest-surface z-buffer, flat shading) because a real camera in this scene has
// already produced two empty frames and one that showed the far side of a single-sided shell.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class RenderPipelineSteps
{
    private const string JobName = "render-pipeline-steps";
    private const string OutputName = "steps-front.png";
    private const string Race = "HumanMale";

    private const string Folder =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/";

    private const string BaseModelPath = Folder + "Model/Meshy_AI_White_T_Shirt_1017133504_texture 1.fbx";
    private const string DecimatedPath = Folder + "Model/Meshy_Test_TShirt_Fitted.asset";
    private const string FittedPath = Folder + "Model/Meshy_Test_TShirt_FittedAligned.asset";
    private const string RecipePath =
        Folder + "UMA_Meshy_Test_TShirt/Meshy_Test_TShirt_Recipe.asset";

    private const int PanelWidth = 470;
    private const int PanelHeight = 820;
    private const int Margin = 20;

    private static readonly Color32 Background = new(24, 24, 30, 255);
    private static readonly Color32 BodyColour = new(196, 158, 130, 255);
    private static readonly Color32 ShirtColour = new(236, 236, 242, 255);
    private static readonly Color32 MeshColour = new(150, 190, 220, 255);

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName + " (image: artifacts/uma-fit/" + OutputName + ")";
    }

    private static EditorJobResult Run()
    {
        if (EditorApplication.isPlaying) return EditorJobResult.Failure("refused: in play mode.");

        var baseMesh = FindMesh(BaseModelPath);
        var decimated = AssetDatabase.LoadAssetAtPath<Mesh>(DecimatedPath);
        var fitted = AssetDatabase.LoadAssetAtPath<Mesh>(FittedPath);

        if (baseMesh == null || decimated == null || fitted == null)
            return EditorJobResult.Failure("missing mesh asset (base/decimated/fitted).");

        if (!UmaBodyReference.TryLoad(Race, out var body, out var bodyReason))
            return EditorJobResult.Failure("body: " + bodyReason);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null) return EditorJobResult.Failure("no UMAGeneratorBuiltin in the open scene.");

        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return EditorJobResult.Failure("no recipe at " + RecipePath);

        var tempRoot = new GameObject("~PipelineSteps");
        var bakedGarment = new Mesh();
        var bakeDone = false;

        try
        {
            var avatar = UmaDressedAvatar.Build(tempRoot.transform, "Steps", Race, recipe, generator);
            var component = avatar != null ? avatar.GetComponent<DynamicCharacterAvatar>() : null;
            if (component?.umaData == null) return EditorJobResult.Failure("the dressed avatar did not build.");

            var renderers = component.umaData.GetRenderers();
            var renderer = renderers != null && renderers.Length > 0 ? renderers[0] : null;
            if (renderer?.sharedMesh == null) return EditorJobResult.Failure("no merged mesh.");

            renderer.BakeMesh(bakedGarment);
            bakeDone = true;

            var sb = new StringBuilder();
            var sheet = new Texture2D(PanelWidth * 4, PanelHeight, TextureFormat.RGB24, false);
            var pixels = new Color32[sheet.width * sheet.height];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = Background;

            // ONE scale for every panel, from the union of all four, so size differences mean something.
            var union = BoundsOf(baseMesh.vertices);
            union.Encapsulate(BoundsOf(decimated.vertices));
            union.Encapsulate(BoundsOf(fitted.vertices));
            union.Encapsulate(BoundsOf(body.Vertices));

            var scale = Mathf.Min((PanelWidth - Margin * 2) / Mathf.Max(union.size.x, 0.01f),
                                  (PanelHeight - Margin * 2) / Mathf.Max(union.size.z, 0.01f));

            Draw(baseMesh, null, null, body, null, pixels, sheet.width, 0, union, scale);
            Draw(decimated, null, null, body, null, pixels, sheet.width, 1, union, scale);
            Draw(fitted, null, null, body, null, pixels, sheet.width, 2, union, scale);

            // The baked mesh comes back in the avatar root rotated frame (height on +Y). Rotate it to stand up for
            // reading; this changes no relative geometry.
            var bakedVerts = bakedGarment.vertices;
            for (var i = 0; i < bakedVerts.Length; i++)
                bakedVerts[i] = new Vector3(bakedVerts[i].x, -bakedVerts[i].z, bakedVerts[i].y);
            bakedGarment.vertices = bakedVerts;

            SplitGarment(bakedGarment, out var wornBody, out var wornBodyTris,
                         out var wornShirt, out var wornShirtTris);
            DrawSplit(wornBody, wornBodyTris, wornShirt, wornShirtTris, pixels, sheet.width, 3, union, scale);

            // Label sits just ABOVE the figure in its own panel, centred, rather than pinned to the sheet edge -
            // otherwise the caption is nowhere near the thing it names.
            // A SOLID WHITE BANNER WITH BLACK TEXT, not light text on a dark background. The previous three attempts
            // drew white glyphs straight onto the dark sheet and were reported as invisible; a filled bar cannot be
            // missed even if the font rendering is, and the contrast is unambiguous.
            const int bannerHeight = 84;
            var bannerTop = PanelHeight - bannerHeight;

            string[] labels = { "1 BASE", "2 DECIMATED", "3 FITTED", "4 WORN" };
            for (var panel = 0; panel < labels.Length; panel++)
            {
                var bannerLeft = panel * PanelWidth;

                for (var y = bannerTop; y < PanelHeight; y++)
                for (var x = bannerLeft; x < bannerLeft + PanelWidth; x++)
                {
                    var index = y * sheet.width + x;
                    if (index < 0 || index >= pixels.Length) continue;
                    pixels[index] = new Color32(248, 248, 250, 255);
                }

                const int labelScale = 5;
                var textWidth = labels[panel].Length * 6 * labelScale - labelScale;
                var labelX = bannerLeft + Mathf.Max(6, (PanelWidth - textWidth) / 2);
                var labelY = bannerTop + (bannerHeight - 7 * labelScale) / 2;
                DrawText(pixels, sheet.width, labelX, labelY, labels[panel], labelScale,
                         new Color32(12, 12, 16, 255));
            }

            sheet.SetPixels32(pixels);
            sheet.Apply();

            var directory = Path.Combine(
                Directory.GetParent(Application.dataPath)?.FullName ?? ".", "artifacts", "uma-fit");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, OutputName);
            File.WriteAllBytes(path, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);

            sb.AppendLine("panels left to right:");
            sb.AppendLine("  1 base imported  tris=" + (baseMesh.triangles.Length / 3) + " verts=" + baseMesh.vertexCount);
            sb.AppendLine("  2 decimated      tris=" + (decimated.triangles.Length / 3) + " verts=" +
                          decimated.vertexCount);
            sb.AppendLine("  3 fitted         tris=" + (fitted.triangles.Length / 3) + " verts=" + fitted.vertexCount);
            sb.AppendLine("  4 worn/skinned   tris=" + (wornShirtTris.Length / 3) + " verts=" + wornShirt.Length);
            sb.AppendLine("panels 3 and 4 are drawn over the body; 1 and 2 are drawn with the body behind them for scale.");
            sb.AppendLine("wrote " + path);
            Write(sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            Write(new StringBuilder("EXCEPTION: " + ex));
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            if (bakeDone) Object.DestroyImmediate(bakedGarment);
            Object.DestroyImmediate(tempRoot);
        }
    }

    private static Mesh FindMesh(string fbxPath)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (prefab == null) return null;
        var filter = prefab.GetComponentInChildren<MeshFilter>(true);
        return filter != null ? filter.sharedMesh : null;
    }

    private static void SplitGarment(
        Mesh baked, out Vector3[] bodyVerts, out int[] bodyTris, out Vector3[] shirtVerts, out int[] shirtTris)
    {
        var all = baked.vertices;
        var bodyIndices = new System.Collections.Generic.List<int>();
        var shirtIndices = new System.Collections.Generic.List<int>();

        for (var s = 0; s < baked.subMeshCount; s++)
        {
            var isGarment = s == baked.subMeshCount - 1;
            var tris = baked.GetTriangles(s);
            for (var t = 0; t < tris.Length; t++)
                (isGarment ? shirtIndices : bodyIndices).Add(tris[t]);
        }

        bodyVerts = all;
        bodyTris = bodyIndices.ToArray();
        shirtVerts = all;
        shirtTris = shirtIndices.ToArray();
    }

    private static void Draw(
        Mesh mesh, int[] unused, Vector3[] unused2, UmaBodyReference body, GameObject unused3,
        Color32[] pixels, int sheetWidth, int panel, Bounds union, float scale)
    {
        DrawSplit(mesh.vertices, mesh.triangles, null, null, pixels, sheetWidth, panel, union, scale,
                  body.Vertices, body.Triangles);
    }

    private static void DrawSplit(
        Vector3[] bodyVerts, int[] bodyTris, Vector3[] shirtVerts, int[] shirtTris,
        Color32[] pixels, int sheetWidth, int panel, Bounds union, float scale,
        Vector3[] referenceVerts = null, int[] referenceTris = null)
    {
        var depths = new float[PanelWidth * PanelHeight];
        for (var i = 0; i < depths.Length; i++) depths[i] = float.MaxValue;

        var offsetX = panel * PanelWidth;

        // Reference body first, so a garment panel always has the wearer behind it.
        if (referenceVerts != null && referenceTris != null)
            Fill(pixels, sheetWidth, depths, offsetX, union, scale, referenceVerts, referenceTris, BodyColour, 0.55f);

        if (shirtVerts != null && shirtTris != null)
            Fill(pixels, sheetWidth, depths, offsetX, union, scale, shirtVerts, shirtTris, ShirtColour, 1f);

        if (bodyTris != null && shirtVerts == null)
            Fill(pixels, sheetWidth, depths, offsetX, union, scale, bodyVerts, bodyTris, MeshColour, 1f);
    }

    private static void Fill(
        Color32[] pixels, int sheetWidth, float[] depths, int offsetX, Bounds union, float scale,
        Vector3[] vertices, int[] triangles, Color32 colour, float brightness)
    {
        var light = new Vector3(0.35f, -0.65f, 0.68f).normalized;

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var a = triangles[t];
            var b = triangles[t + 1];
            var c = triangles[t + 2];
            if (a >= vertices.Length || b >= vertices.Length || c >= vertices.Length) continue;

            var normal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
            if (normal.sqrMagnitude < 1e-14f) continue;
            normal.Normalize();

            // Front view: depth is +y, so a face pointing away has a positive y component.
            // Depth is -y, so the near side is the LARGER y: a face pointing away has normal.y < 0. The previous
            // version culled the other way, which is why every panel showed the character from behind.
            if (normal.y < 0f) continue;

            var shade = (0.30f + 0.70f * Mathf.Abs(Vector3.Dot(normal, light))) * brightness;
            var shaded = new Color32(
                (byte)Mathf.Clamp(colour.r * shade, 0f, 255f),
                (byte)Mathf.Clamp(colour.g * shade, 0f, 255f),
                (byte)Mathf.Clamp(colour.b * shade, 0f, 255f),
                255);

            var pa = ToScreen(vertices[a], union, scale, offsetX);
            var pb = ToScreen(vertices[b], union, scale, offsetX);
            var pc = ToScreen(vertices[c], union, scale, offsetX);

            Rasterise(pixels, sheetWidth, depths, offsetX, pa, pb, pc, shaded);
        }
    }

    private static Vector3 ToScreen(Vector3 point, Bounds union, float scale, int offsetX) =>
        new(PanelWidth * 0.5f - (point.x - union.center.x) * scale,
            PanelHeight * 0.5f + (point.z - union.center.z) * scale,
            -point.y);

    private static void Rasterise(
        Color32[] pixels, int sheetWidth, float[] depths, int offsetX, Vector3 a, Vector3 b, Vector3 c, Color32 colour)
    {
        var minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
        var maxX = Mathf.Min(PanelWidth - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
        var minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
        var maxY = Mathf.Min(PanelHeight - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));

        var area = Edge(a, b, c);
        if (Mathf.Abs(area) < 1e-5f) return;

        var sign = area < 0f ? -1f : 1f;

        for (var y = minY; y <= maxY; y++)
        for (var x = minX; x <= maxX; x++)
        {
            var p = new Vector2(x + 0.5f, y + 0.5f);
            if (Edge(a, b, p) * sign < 0f) continue;
            if (Edge(b, c, p) * sign < 0f) continue;
            if (Edge(c, a, p) * sign < 0f) continue;

            var wa = Edge(b, c, p) * sign / Mathf.Abs(area);
            var wb = Edge(c, a, p) * sign / Mathf.Abs(area);
            var wc = Mathf.Max(0f, 1f - wa - wb);
            var depth = a.z * wa + b.z * wb + c.z * wc;

            var index = y * PanelWidth + x;
            if (depth >= depths[index]) continue;

            depths[index] = depth;
            pixels[y * sheetWidth + offsetX + x] = colour;
        }
    }

    private static float Edge(Vector3 a, Vector3 b, Vector3 p) =>
        (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

    private static float Edge(Vector3 a, Vector3 b, Vector2 p) =>
        (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

    // ------------------------------------------------------------------ labels
    // A 5x7 bitmap font, drawn straight into the sheet. Rendering text through Unity GUI would need a font asset and a
    // separate render pass per label; blitting glyphs is deterministic and works inside a job.
    private static readonly Dictionary<char, string[]> Glyphs = BuildFont();

    private static Dictionary<char, string[]> BuildFont()
    {
        var font = new Dictionary<char, string[]>();

        void Add(char c, params string[] rows) => font[c] = rows;

        Add('A', ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
        Add('B', "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####.");
        Add('C', ".####", "#....", "#....", "#....", "#....", "#....", ".####");
        Add('D', "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####.");
        Add('E', "#####", "#....", "#....", "####.", "#....", "#....", "#####");
        Add('F', "#####", "#....", "#....", "####.", "#....", "#....", "#....");
        Add('I', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####");
        Add('M', "#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#", "#...#");
        Add('N', "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#");
        Add('O', ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
        Add('R', "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#");
        Add('S', ".####", "#....", "#....", ".###.", "....#", "....#", "####.");
        Add('T', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
        Add('W', "#...#", "#...#", "#...#", "#...#", "#.#.#", "##.##", "#...#");
        Add('1', "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###.");
        Add('2', ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####");
        Add('3', "#####", "...#.", "..#..", "...#.", "....#", "#...#", ".###.");
        Add('4', "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#.");
        Add(' ', ".....", ".....", ".....", ".....", ".....", ".....", ".....");
        Add('-', ".....", ".....", ".....", "#####", ".....", ".....", ".....");
        return font;
    }

    /// <summary>Draws text with the glyph's top-left at (x, y), where y counts up from the sheet's bottom.</summary>
    private static void DrawText(
        Color32[] pixels, int sheetWidth, int x, int y, string text, int scale, Color32 colour)
    {
        var cursor = x;

        for (var i = 0; i < text.Length; i++)
        {
            var c = char.ToUpperInvariant(text[i]);
            if (!Glyphs.TryGetValue(c, out var rows)) continue;

            for (var row = 0; row < rows.Length; row++)
            for (var column = 0; column < rows[row].Length; column++)
            {
                if (rows[row][column] != '#') continue;

                for (var dy = 0; dy < scale; dy++)
                for (var dx = 0; dx < scale; dx++)
                {
                    var px = cursor + column * scale + dx;
                    var py = y + (rows.Length - 1 - row) * scale + dy;
                    if (px < 0 || px >= sheetWidth) continue;
                    if (py < 0 || py >= pixels.Length / sheetWidth) continue;
                    pixels[py * sheetWidth + px] = colour;
                }
            }

            cursor += (rows[0].Length + 1) * scale;
        }
    }
    private static Bounds BoundsOf(Vector3[] points)
    {
        if (points == null || points.Length == 0) return new Bounds();
        var bounds = new Bounds(points[0], Vector3.zero);
        for (var i = 1; i < points.Length; i++) bounds.Encapsulate(points[i]);
        return bounds;
    }

    private static void Write(StringBuilder sb)
    {
        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", "artifacts/uma-fit/steps.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
