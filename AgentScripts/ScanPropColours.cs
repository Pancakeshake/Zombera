// Reads the COLOUR of every prop in a folder by sampling the textures AT THE UVs THE MESH USES.
//
// WHY THE OBVIOUS APPROACH IS WRONG. Every bedroom prop reports #FFFFFF from `_BaseColor` and every material
// carries a base map, so the colour is in the texture. All fifty beds then share ONE bed-frame atlas, ONE blanket
// atlas and ONE mattress atlas — so sampling each texture's own dominant colour returns the SAME answer for every
// bed, and did: #121110 for fifty of them, a near-black that no bed in the render actually is. The colour of a bed
// is not the colour of the atlas; it is the colour of the small rectangle of that atlas its UVs point at.
//
// SO THE MESH IS WALKED, not just the material list. Each triangle contributes its 3D WORLD AREA as a weight and
// its UV centroid as a sample point, which is exactly the colour a person sees most of: a bed frame's long side
// outweighs its four small feet, and a blanket that covers half the object outweighs the frame under it.
//
// Read-only. Writes artifacts/prop-colours.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ScanPropColours
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string OutFile = "artifacts/prop-colours.txt";

    /// <summary>Bits kept per channel when bucketing, so near-identical shades count as one colour.</summary>
    private const int KeepBits = 4;

    /// <summary>Readback size when a texture is not CPU-readable. Fine for colour, far too coarse for detail.</summary>
    private const int ReadbackSize = 256;

    private static readonly Dictionary<int, CachedTexture> Cache = new(64);

    private readonly struct CachedTexture
    {
        public readonly int Width;
        public readonly int Height;
        public readonly Color32[] Pixels;
        public readonly string Source;

        public CachedTexture(int width, int height, Color32[] pixels, string source)
        {
            Width = width;
            Height = height;
            Pixels = pixels;
            Source = source;
        }
    }

    public static string Run()
    {
        var sb = new StringBuilder(32768);
        Cache.Clear();

        var rows = new List<(string Name, Color Colour, float Area, int Triangles)>(256);
        var distinct = new Dictionary<string, int>(128);
        var unreadable = new HashSet<string>();

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var votes = new Dictionary<Color32, float>(32);
            var area = 0f;
            var triangles = 0;

            foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
                Accumulate(renderer, votes, ref area, ref triangles, unreadable);

            if (votes.Count == 0)
            {
                rows.Add((Path.GetFileNameWithoutExtension(path), Color.magenta, 0f, 0));
                continue;
            }

            var best = default(Color32);
            var bestWeight = -1f;
            foreach (var pair in votes)
                if (pair.Value > bestWeight)
                {
                    bestWeight = pair.Value;
                    best = pair.Key;
                }

            var colour = (Color)best;
            var name = Path.GetFileNameWithoutExtension(path);
            rows.Add((name, colour, area, triangles));

            var hex = Hex(colour);
            distinct.TryGetValue(hex, out var n);
            distinct[hex] = n + 1;

            if (unreadable.Count > 0)
                foreach (var texture in unreadable)
                {
                    sb.AppendLine($"  (texture '{texture}' is not CPU-readable; sampled through a render target)");
                    unreadable.Clear();
                    break;
                }
        }

        sb.AppendLine($"== PROP COLOURS in {Folder} ==");
        sb.AppendLine($"prefabs measured: {rows.Count}");
        sb.AppendLine();

        sb.AppendLine("== DISTINCT COLOURS ==");
        var ordered = new List<KeyValuePair<string, int>>(distinct);
        ordered.Sort((a, b) => b.Value.CompareTo(a.Value));
        foreach (var pair in ordered)
            sb.AppendLine($"  {pair.Key}  x{pair.Value}");
        sb.AppendLine();

        sb.AppendLine("== PER PREFAB ==");
        sb.AppendLine("  name                            hex       name           hue  sat  val");
        rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        foreach (var row in rows)
        {
            Color.RGBToHSV(row.Colour, out var h, out var s, out var v);
            sb.AppendLine($"  {row.Name,-30} {Hex(row.Colour)}  {ColourName(row.Colour),-14} " +
                          $"{h * 360f,4:F0} {s,4:F2} {v,4:F2}");
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>Votes every triangle of every submesh, weighted by its world-space area.</summary>
    private static void Accumulate(Renderer renderer, Dictionary<Color32, float> votes, ref float area,
        ref int triangles, HashSet<string> unreadable)
    {
        // A MeshFilter IS NOT A RENDERER — it is a separate component beside one — so the mesh comes from the
        // skinned renderer directly, or from the filter that shares the object with the mesh renderer.
        Mesh mesh = null;
        if (renderer is SkinnedMeshRenderer skinned)
            mesh = skinned.sharedMesh;
        else
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter != null)
                mesh = filter.sharedMesh;
        }

        if (mesh == null)
            return;

        var transform = renderer.transform;
        var vertices = mesh.vertices;
        var uvs = mesh.uv;

        if (vertices.Length == 0 || uvs.Length != vertices.Length)
            return;

        var materials = renderer.sharedMaterials;

        for (var submesh = 0; submesh < mesh.subMeshCount && submesh < materials.Length; submesh++)
        {
            var material = materials[submesh];
            if (material == null)
                continue;

            var texture = BaseMapOf(material);
            var fallback = ReadColour(material);
            var cached = texture == null ? default : Fetch(texture, unreadable);

            var scale = material.HasProperty("_BaseMap") ? material.GetTextureScale("_BaseMap")
                : material.GetTextureScale("_MainTex");
            var offset = material.HasProperty("_BaseMap") ? material.GetTextureOffset("_BaseMap")
                : material.GetTextureOffset("_MainTex");

            var indices = mesh.GetTriangles(submesh);

            for (var i = 0; i + 2 < indices.Length; i += 3)
            {
                var a = vertices[indices[i]];
                var b = vertices[indices[i + 1]];
                var c = vertices[indices[i + 2]];

                // The triangle's area IN WORLD SPACE, so a face stretched by the object's scale counts for what it
                // covers on screen rather than for the mesh's local units.
                var wa = transform.TransformPoint(a);
                var wb = transform.TransformPoint(b);
                var wc = transform.TransformPoint(c);
                var weight = Vector3.Cross(wb - wa, wc - wa).magnitude * 0.5f;

                if (weight <= 0f)
                    continue;

                triangles++;

                var uv = (uvs[indices[i]] + uvs[indices[i + 1]] + uvs[indices[i + 2]]) / 3f;
                uv = new Vector2(uv.x * scale.x + offset.x, uv.y * scale.y + offset.y);

                var colour = cached.Pixels == null ? fallback : Sample(cached, uv);
                var key = (Color32)colour;

                votes.TryGetValue(key, out var total);
                votes[key] = total + weight;
                area += weight;
            }
        }
    }

    /// <summary>Bilinear sample of a cached texture at a UV, wrapped the way the shader wraps it.</summary>
    private static Color Sample(in CachedTexture cached, Vector2 uv)
    {
        // Repeat wrap, which is URP's default for these materials. A UV outside 0..1 without this reads the
        // texture's edge and names a prop after a colour it never shows.
        var u = uv.x - Mathf.Floor(uv.x);
        var v = uv.y - Mathf.Floor(uv.y);

        var x = u * (cached.Width - 1);
        var y = v * (cached.Height - 1);

        var x0 = Mathf.Clamp(Mathf.FloorToInt(x), 0, cached.Width - 1);
        var y0 = Mathf.Clamp(Mathf.FloorToInt(y), 0, cached.Height - 1);
        var x1 = Mathf.Min(x0 + 1, cached.Width - 1);
        var y1 = Mathf.Min(y0 + 1, cached.Height - 1);

        var tx = x - x0;
        var ty = y - y0;

        var c00 = cached.Pixels[y0 * cached.Width + x0];
        var c10 = cached.Pixels[y0 * cached.Width + x1];
        var c01 = cached.Pixels[y1 * cached.Width + x0];
        var c11 = cached.Pixels[y1 * cached.Width + x1];

        var top = Color.Lerp(c00, c10, tx);
        var bottom = Color.Lerp(c01, c11, tx);
        return Color.Lerp(top, bottom, ty);
    }

    /// <summary>
    ///     A texture's pixels, straight from the asset when it is readable and through a render target when it is
    ///     not.
    /// </summary>
    /// <remarks>
    ///     READABLE FIRST, because it is exact and free. A texture imported without Read/Write Enabled throws on
    ///     <c>GetPixels32</c>, and turning that flag on would mean reimporting every atlas in the set — so the
    ///     fallback blits to a render target instead, which the GPU is allowed to do either way.
    /// </remarks>
    private static CachedTexture Fetch(Texture texture, HashSet<string> unreadable)
    {
        var id = texture.GetInstanceID();
        if (Cache.TryGetValue(id, out var hit))
            return hit;

        var result = default(CachedTexture);

        if (texture is Texture2D readable && readable.isReadable)
        {
            result = new CachedTexture(readable.width, readable.height,
                readable.GetPixels32(), "asset");
        }
        else
        {
            unreadable.Add(texture.name);
            result = Readback(texture);
        }

        Cache[id] = result;
        return result;
    }

    private static CachedTexture Readback(Texture texture)
    {
        var rt = RenderTexture.GetTemporary(ReadbackSize, ReadbackSize, 0, RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.sRGB);
        var previous = RenderTexture.active;

        try
        {
            Graphics.Blit(texture, rt);
            RenderTexture.active = rt;

            var readback = new Texture2D(ReadbackSize, ReadbackSize, TextureFormat.RGBA32, false);
            readback.ReadPixels(new Rect(0, 0, ReadbackSize, ReadbackSize), 0, 0);
            readback.Apply();

            var pixels = readback.GetPixels32();
            Object.DestroyImmediate(readback);
            return new CachedTexture(ReadbackSize, ReadbackSize, pixels, "render target");
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    private static Texture BaseMapOf(Material material)
    {
        if (material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") != null)
            return material.GetTexture("_BaseMap");

        return material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") : null;
    }

    private static Color ReadColour(Material material)
    {
        if (material.HasProperty("_BaseColor"))
            return material.GetColor("_BaseColor");

        return material.HasProperty("_Color") ? material.GetColor("_Color") : material.color;
    }

    private static string Hex(Color c) =>
        $"#{(int)(Mathf.Clamp01(c.r) * 255f):X2}{(int)(Mathf.Clamp01(c.g) * 255f):X2}" +
        $"{(int)(Mathf.Clamp01(c.b) * 255f):X2}";

    /// <summary>A hue-and-lightness word, which is what a prefab name can carry.</summary>
    private static string ColourName(Color c)
    {
        Color.RGBToHSV(c, out var h, out var s, out var v);
        if (s < 0.10f)
            return v < 0.20f ? "Black" : v < 0.40f ? "Charcoal" : v < 0.65f ? "Grey" : "White";

        var hue = h * 360f;
        var word = hue switch
        {
            < 12f or >= 348f => "Red",
            < 26f => "Rust",
            < 42f => "Brown",
            < 58f => "Tan",
            < 72f => "Yellow",
            < 160f => "Green",
            < 200f => "Teal",
            < 250f => "Blue",
            < 292f => "Purple",
            _ => "Pink",
        };

        // LIGHTNESS AND SATURATION GO IN FRONT, because they are what actually separates the objects: this set is
        // mostly woods, and "DarkBrown" against "PaleBrown" is a real distinction where "Brown" against "Brown"
        // is not.
        if (v < 0.30f)
            return "Dark" + word;

        if (v > 0.72f && s < 0.45f)
            return "Pale" + word;

        return word;
    }
}
