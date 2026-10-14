// Measures every prefab in a folder: its world box and its colour, by the UV method.
//
// Used to plan names for the drawers and the kitchen props, so the kind thresholds are read off real measurements
// rather than guessed, and so the tokens the kitchen PARSES out of a name can be checked before anything is
// renamed.
//
// Read-only. Writes artifacts/folder-measure.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class MeasureFolders
{
    private const string OutFile = "artifacts/folder-measure.txt";
    private const int ReadbackSize = 256;

    private static readonly Dictionary<int, Color32[]> Cache = new(64);
    private static readonly Dictionary<int, (int W, int H)> Sizes = new(64);

    private static readonly string[] Folders =
    {
        "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom",
        "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen",
    };

    public static string Run()
    {
        var sb = new StringBuilder(32768);
        Cache.Clear();
        Sizes.Clear();

        foreach (var folder in Folders)
        {
            sb.AppendLine($"== {folder} ==");
            sb.AppendLine("  name                              W      D      H      colour      family  appliance");

            var rows = new List<(string Name, Vector3 Size, Color Colour)>(256);
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                rows.Add((Path.GetFileNameWithoutExtension(path), Box(prefab).size, Measure(prefab)));
            }

            rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            foreach (var row in rows)
                sb.AppendLine($"  {row.Name,-32} {row.Size.x,5:F3}  {row.Size.z,5:F3}  {row.Size.y,5:F3}  " +
                              $"{ColourName(row.Colour),-11} {Family(row.Name),-7} {Appliance(row.Name)}");

            sb.AppendLine();
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>The family letter the kitchen parsers read: the character after the FIRST underscore.</summary>
    private static string Family(string name)
    {
        var i = name.IndexOf('_');
        if (i < 0 || i + 1 >= name.Length)
            return "-";

        var c = name[i + 1];
        return char.IsLetter(c) ? char.ToUpperInvariant(c).ToString() : "-";
    }

    /// <summary>The appliance kind the kitchen parsers read, mirroring ApplianceKindOf.</summary>
    private static string Appliance(string name)
    {
        var i = name.IndexOf('_');
        var piece = i >= 0 && i + 1 < name.Length ? name.Substring(i + 1) : name;
        var n = piece.ToLowerInvariant();

        if (n.Contains("microwave")) return "microwave";
        if (n.Contains("exhaust") || n.Contains("hood")) return "hood";
        if (n.Contains("oven")) return "oven";
        if (n.Contains("stove")) return "hob";
        if (n.Contains("fridge") || n.Contains("refrigerator")) return "fridge";
        if (n.Contains("sink")) return "sink";
        return "-";
    }

    private static Bounds Box(GameObject go)
    {
        var box = new Bounds();
        var any = false;
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { box = renderer.bounds; any = true; }
            else box.Encapsulate(renderer.bounds);
        }

        return box;
    }

    private static Color Measure(GameObject prefab)
    {
        var votes = new Dictionary<Color32, float>(32);

        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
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
                continue;

            var t = renderer.transform;
            var vertices = mesh.vertices;
            var uvs = mesh.uv;
            if (vertices.Length == 0 || uvs.Length != vertices.Length)
                continue;

            var materials = renderer.sharedMaterials;

            for (var submesh = 0; submesh < mesh.subMeshCount && submesh < materials.Length; submesh++)
            {
                var material = materials[submesh];
                if (material == null)
                    continue;

                var slot = material.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
                var texture = material.GetTexture(slot);
                var pixels = texture == null ? null : Fetch(texture);
                var size = texture == null ? default : Sizes[texture.GetInstanceID()];
                var fallback = material.HasProperty("_BaseColor")
                    ? material.GetColor("_BaseColor")
                    : material.color;
                var scale = material.GetTextureScale(slot);
                var offset = material.GetTextureOffset(slot);

                var indices = mesh.GetTriangles(submesh);

                for (var i = 0; i + 2 < indices.Length; i += 3)
                {
                    var wa = t.TransformPoint(vertices[indices[i]]);
                    var wb = t.TransformPoint(vertices[indices[i + 1]]);
                    var wc = t.TransformPoint(vertices[indices[i + 2]]);
                    var weight = Vector3.Cross(wb - wa, wc - wa).magnitude * 0.5f;
                    if (weight <= 0f)
                        continue;

                    var uva = uvs[indices[i]];
                    var uvb = uvs[indices[i + 1]];
                    var uvc = uvs[indices[i + 2]];
                    var quarter = weight * 0.25f;

                    Vote(votes, pixels, size, fallback, uva, scale, offset, quarter);
                    Vote(votes, pixels, size, fallback, uvb, scale, offset, quarter);
                    Vote(votes, pixels, size, fallback, uvc, scale, offset, quarter);
                    Vote(votes, pixels, size, fallback, (uva + uvb + uvc) / 3f, scale, offset, quarter);
                }
            }
        }

        if (votes.Count == 0)
            return Color.magenta;

        var best = default(Color32);
        var bestWeight = -1f;
        foreach (var pair in votes)
            if (pair.Value > bestWeight)
            {
                bestWeight = pair.Value;
                best = pair.Key;
            }

        return best;
    }

    private static void Vote(Dictionary<Color32, float> votes, Color32[] pixels, (int W, int H) size,
        Color fallback, Vector2 uv, Vector2 scale, Vector2 offset, float weight)
    {
        Color colour;
        if (pixels == null)
        {
            colour = fallback;
        }
        else
        {
            var u = uv.x * scale.x + offset.x;
            var v = uv.y * scale.y + offset.y;
            u -= Mathf.Floor(u);
            v -= Mathf.Floor(v);

            var x = Mathf.Clamp(Mathf.FloorToInt(u * (size.W - 1)), 0, size.W - 1);
            var y = Mathf.Clamp(Mathf.FloorToInt(v * (size.H - 1)), 0, size.H - 1);
            colour = pixels[y * size.W + x];
        }

        var key = (Color32)colour;
        votes.TryGetValue(key, out var total);
        votes[key] = total + weight;
    }

    private static Color32[] Fetch(Texture texture)
    {
        var id = texture.GetInstanceID();
        if (Cache.TryGetValue(id, out var hit))
            return hit;

        Color32[] pixels;
        int width, height;

        if (texture is Texture2D readable && readable.isReadable)
        {
            width = readable.width;
            height = readable.height;
            pixels = readable.GetPixels32();
        }
        else
        {
            width = ReadbackSize;
            height = ReadbackSize;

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
                pixels = readback.GetPixels32();
                Object.DestroyImmediate(readback);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        Cache[id] = pixels;
        Sizes[id] = (width, height);
        return pixels;
    }

    private static string ColourName(Color c)
    {
        Color.RGBToHSV(c, out var h, out var s, out var v);

        if (s < 0.10f)
            return v < 0.20f ? "Black" : v < 0.42f ? "Charcoal" : v < 0.68f ? "Grey" : "White";

        var hue = h * 360f;

        if (v > 0.90f && s < 0.26f && hue is >= 20f and < 60f)
            return "Cream";

        if (s > 0.60f && v > 0.80f && hue is >= 28f and < 58f)
            return "Gold";

        var word = hue switch
        {
            < 12f or >= 348f => "Red",
            < 24f => "Rust",
            < 40f => "Brown",
            < 56f => "Tan",
            < 72f => "Yellow",
            < 160f => "Green",
            < 200f => "Teal",
            < 250f => "Blue",
            < 292f => "Purple",
            _ => "Pink",
        };

        if (v < 0.34f)
            return "Dark" + word;

        if (v > 0.72f && s < 0.30f)
            return "Pale" + word;

        return word;
    }
}
