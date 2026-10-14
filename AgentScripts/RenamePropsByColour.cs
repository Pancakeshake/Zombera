// Appends each prop's measured COLOUR to its name, so furniture can be matched by colour as well as by kind.
//
// THE COLOUR IS MEASURED FROM THE MESH'S UVs, not from the material. Every one of these 150 props reports a white
// base colour and draws from one of four shared atlases, so the colour of an object is the rectangle of the atlas
// its triangles point at — sampling the texture's own dominant colour returns the same near-black for fifty beds
// in a row. See ScanPropColours for the method and the measurements behind it.
//
// DRY RUN BY DEFAULT. Set Apply to true to write.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RenamePropsByColour
{
    private const bool Apply = true;

    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/prop-colour-rename.txt";

    private const int KeepBits = 4;
    private const int ReadbackSize = 256;

    private static readonly Dictionary<int, CachedTexture> Cache = new(64);

    private readonly struct CachedTexture
    {
        public readonly int Width;
        public readonly int Height;
        public readonly Color32[] Pixels;

        public CachedTexture(int width, int height, Color32[] pixels)
        {
            Width = width;
            Height = height;
            Pixels = pixels;
        }
    }

    /// <summary>Every colour word this pass can produce, so a previous run's suffix can be stripped.</summary>
    private static readonly string[] Words =
    {
        "Cream", "White", "Grey", "Charcoal", "Black", "Gold", "Yellow", "Tan", "PaleTan",
        "Brown", "PaleBrown", "DarkBrown", "Rust", "DarkRust", "Red", "Pink", "Purple",
        "Blue", "PaleBlue", "Teal", "PaleTeal", "Green",
    };

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        Cache.Clear();

        sb.AppendLine(Apply ? "== PROP COLOUR RENAME — APPLYING ==" : "== PROP COLOUR RENAME — DRY RUN ==");
        sb.AppendLine();

        var rows = new List<(string Guid, string Path, string Old, string New, Color Colour, bool Changed)>();

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var colour = Measure(prefab);
            var name = StripColourSuffix(Path.GetFileNameWithoutExtension(path));
            var fresh = $"{name}_{ColourName(colour)}";

            rows.Add((guid, path, Path.GetFileNameWithoutExtension(path), fresh, colour,
                fresh != Path.GetFileNameWithoutExtension(path)));
        }

        rows.Sort((a, b) => string.CompareOrdinal(a.Old, b.Old));

        sb.AppendLine($"{"current name",-34} {"new name",-42} hex");
        sb.AppendLine(new string('-', 92));
        foreach (var row in rows)
            sb.AppendLine($"{row.Old,-34} {row.New,-42} {Hex(row.Colour)}");

        sb.AppendLine();
        var counts = new Dictionary<string, int>(32);
        foreach (var row in rows)
        {
            var word = ColourName(row.Colour);
            counts.TryGetValue(word, out var n);
            counts[word] = n + 1;
        }

        var ordered = new List<KeyValuePair<string, int>>(counts);
        ordered.Sort((a, b) => b.Value.CompareTo(a.Value));
        sb.AppendLine("== COLOURS ==");
        foreach (var pair in ordered)
            sb.AppendLine($"  {pair.Key,-14} {pair.Value}");

        var changes = 0;
        foreach (var row in rows)
            if (row.Changed)
                changes++;

        sb.AppendLine();
        sb.AppendLine($"prefabs {rows.Count}, needing a rename {changes}");

        if (!Apply)
        {
            sb.AppendLine();
            sb.AppendLine("DRY RUN — nothing written. Set Apply = true to rename.");
            Write(sb);
            return sb.ToString();
        }

        // ── TWO PASSES THROUGH A TEMPORARY NAME, because a new name can be one a later file still holds ────
        var pending = new List<(string Guid, string Temp, string New, string Old)>(rows.Count);
        var staged = 0;

        foreach (var row in rows)
        {
            if (!row.Changed)
                continue;

            var contents = PrefabUtility.LoadPrefabContents(row.Path);
            if (contents != null)
            {
                contents.name = row.New;
                PrefabUtility.SaveAsPrefabAsset(contents, row.Path);
                PrefabUtility.UnloadPrefabContents(contents);
            }

            var temp = $"__colour_{(staged++):D3}";
            var error = AssetDatabase.RenameAsset(row.Path, temp);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {row.Old} (staging): {error}");
                continue;
            }

            pending.Add((row.Guid, temp, row.New, row.Old));
        }

        AssetDatabase.Refresh();

        var renamed = 0;
        foreach (var (_, temp, fresh, old) in pending)
        {
            var error = AssetDatabase.RenameAsset($"{Folder}/{temp}.prefab", fresh);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {old} -> {fresh}: {error}");
                continue;
            }

            renamed++;
        }

        AssetDatabase.Refresh();
        sb.AppendLine($"renamed {renamed} of {changes}");

        // ── THE PALETTE'S STORED NAMES, BY GUID SO NOTHING DEPENDS ON THE OLD STRING ──────────────────────
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            sb.AppendLine($"!! no palette at {PalettePath}");
        }
        else
        {
            var byGuid = new Dictionary<string, string>(rows.Count);
            foreach (var row in rows)
                byGuid[row.Guid] = row.New;

            var updated = 0;
            foreach (var entry in palette.entries)
            {
                if (entry.guid == null || !byGuid.TryGetValue(entry.guid, out var fresh) ||
                    entry.prefabName == fresh)
                    continue;

                entry.prefabName = fresh;
                updated++;
            }

            if (updated > 0)
            {
                EditorUtility.SetDirty(palette);
                AssetDatabase.SaveAssetIfDirty(palette);
            }

            sb.AppendLine($"palette entries updated: {updated} of {palette.entries.Count}");
        }

        Write(sb);
        return sb.ToString();
    }

    /// <summary>Removes a colour word this pass added on an earlier run, so the rename is repeatable.</summary>
    private static string StripColourSuffix(string name)
    {
        foreach (var word in Words)
            if (name.EndsWith("_" + word, System.StringComparison.Ordinal))
                return name.Substring(0, name.Length - word.Length - 1);

        return name;
    }

    /// <summary>The object's colour: every triangle's UV centroid, weighted by its world-space area.</summary>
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

            var transform = renderer.transform;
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

                var texture = material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") != null
                    ? material.GetTexture("_BaseMap")
                    : material.GetTexture("_MainTex");

                var cached = texture == null ? default : Fetch(texture);
                var fallback = material.HasProperty("_BaseColor")
                    ? material.GetColor("_BaseColor")
                    : material.color;

                var scale = material.GetTextureScale(material.HasProperty("_BaseMap") ? "_BaseMap"
                    : "_MainTex");
                var offset = material.GetTextureOffset(material.HasProperty("_BaseMap") ? "_BaseMap"
                    : "_MainTex");

                var indices = mesh.GetTriangles(submesh);

                for (var i = 0; i + 2 < indices.Length; i += 3)
                {
                    var wa = transform.TransformPoint(vertices[indices[i]]);
                    var wb = transform.TransformPoint(vertices[indices[i + 1]]);
                    var wc = transform.TransformPoint(vertices[indices[i + 2]]);
                    var weight = Vector3.Cross(wb - wa, wc - wa).magnitude * 0.5f;
                    if (weight <= 0f)
                        continue;

                    // FOUR SAMPLES PER TRIANGLE, NOT ONE. These textures are ATLASES, and a single sample at a
                    // triangle's centre sits one texel from the edge of its island often enough to matter: sampled
                    // that way `Bed_Large_191x227x108` came out Blue where sampling its corners as well says
                    // Cream, and the two answers are four different materials' islands apart. Three corners plus
                    // the centre, each worth a quarter of the triangle, cannot all land outside the island the
                    // triangle belongs to.
                    var uva = uvs[indices[i]];
                    var uvb = uvs[indices[i + 1]];
                    var uvc = uvs[indices[i + 2]];
                    var quarter = weight * 0.25f;

                    Accumulate(votes, cached, fallback, uva, scale, offset, quarter);
                    Accumulate(votes, cached, fallback, uvb, scale, offset, quarter);
                    Accumulate(votes, cached, fallback, uvc, scale, offset, quarter);
                    Accumulate(votes, cached, fallback, (uva + uvb + uvc) / 3f, scale, offset, quarter);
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

    /// <summary>Adds one UV sample's colour to the tally, weighted.</summary>
    private static void Accumulate(Dictionary<Color32, float> votes, in CachedTexture cached, Color fallback,
        Vector2 uv, Vector2 scale, Vector2 offset, float weight)
    {
        var mapped = new Vector2(uv.x * scale.x + offset.x, uv.y * scale.y + offset.y);
        var colour = cached.Pixels == null ? fallback : Sample(cached, mapped);
        var key = (Color32)colour;

        votes.TryGetValue(key, out var total);
        votes[key] = total + weight;
    }

    private static Color Sample(in CachedTexture cached, Vector2 uv)
    {
        var u = uv.x - Mathf.Floor(uv.x);
        var v = uv.y - Mathf.Floor(uv.y);

        var x = Mathf.Clamp(Mathf.FloorToInt(u * (cached.Width - 1)), 0, cached.Width - 1);
        var y = Mathf.Clamp(Mathf.FloorToInt(v * (cached.Height - 1)), 0, cached.Height - 1);
        return cached.Pixels[y * cached.Width + x];
    }

    private static CachedTexture Fetch(Texture texture)
    {
        var id = texture.GetInstanceID();
        if (Cache.TryGetValue(id, out var hit))
            return hit;

        CachedTexture result;
        if (texture is Texture2D readable && readable.isReadable)
        {
            result = new CachedTexture(readable.width, readable.height, readable.GetPixels32());
        }
        else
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
                result = new CachedTexture(ReadbackSize, ReadbackSize, readback.GetPixels32());
                Object.DestroyImmediate(readback);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        Cache[id] = result;
        return result;
    }

    /// <summary>The colour word, tuned against the swatch render so each one names what is actually there.</summary>
    private static string ColourName(Color c)
    {
        Color.RGBToHSV(c, out var h, out var s, out var v);

        if (s < 0.10f)
            return v < 0.20f ? "Black" : v < 0.42f ? "Charcoal" : v < 0.68f ? "Grey" : "White";

        var hue = h * 360f;

        // A NEAR-WHITE WOOD IS NOT A PALE BROWN. #F7E3C6 is what a cream-painted carcass looks like, and calling
        // it PaleBrown would put a cream wardrobe in with the oak ones when the whole point is matching them.
        if (v > 0.90f && s < 0.26f && hue is >= 20f and < 60f)
            return "Cream";

        // AND A BRIGHT SATURATED AMBER IS NOT A BROWN EITHER — #E49D21 is a gold handle, not a walnut.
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

    private static string Hex(Color c) =>
        $"#{(int)(Mathf.Clamp01(c.r) * 255f):X2}{(int)(Mathf.Clamp01(c.g) * 255f):X2}" +
        $"{(int)(Mathf.Clamp01(c.b) * 255f):X2}";

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
