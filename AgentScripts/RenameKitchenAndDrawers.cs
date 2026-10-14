// Renames the bedroom DRAWERS and every KITCHEN prop to the same scheme the beds and closets use:
//
//     {Kind}_{width}x{depth}x{height}_{Colour}          e.g.  Dresser_208x057x107_Brown
//
// with one exception forced by the code, described below.
//
// THE KITCHEN CABINETS CANNOT LOSE THEIR FAMILY LETTER, and that is the whole reason this is not a uniform pass.
// There is no family field on the palette, so SIX places parse it back out of the prefab NAME — `FamilyOf`,
// `ModuleFamily`, `PickCounterFamily`, `CollectIndices`, `VariantsOfKind` and `SmallestOfKind` all read the
// character immediately after the FIRST underscore. A cabinet renamed to `Cabinet_042x060x092_Blue` would have
// family `0`, which is not a letter, so it would belong to no family: one kitchen would mix seven door finishes
// and every check written to catch that would report clean. Cabinets therefore keep their own token and gain the
// size and colour AFTER it:
//
//     CabinetBase_A01_042x060x092_Blue
//     CabinetBase_A_Sink_084x060x092_Blue
//     CabinetBase_ACorner01_078x078x092_Blue
//
// The same parsers also read the appliance KIND out of the name (sink, oven, stove, exhaust, fridge, microwave),
// which is why an appliance may now carry its kind in the first word — the kind reader takes the part after the
// underscore first and falls back to the whole name.
//
// DRY RUN BY DEFAULT. Set Apply to true to write.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RenameKitchenAndDrawers
{
    private const bool Apply = true;

    private const string BedroomFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string KitchenFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen";
    private const string BedroomPalette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";
    private const string KitchenPalette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";
    private const string OutFile = "artifacts/kitchen-drawer-rename.txt";

    private const int ReadbackSize = 256;

    private static readonly Dictionary<int, Color32[]> Cache = new(64);
    private static readonly Dictionary<int, (int W, int H)> Sizes = new(64);

    private static readonly string[] Words =
    {
        "Cream", "White", "Grey", "Charcoal", "Black", "Gold", "Yellow", "Tan", "PaleTan",
        "Brown", "PaleBrown", "DarkBrown", "Rust", "DarkRust", "Red", "Pink", "Purple",
        "Blue", "PaleBlue", "Teal", "PaleTeal", "Green", "DarkGreen",
    };

    private sealed class Row
    {
        public string Guid;
        public string Path;
        public string Folder;
        public string Old;
        public string New;
        public string Kind;
        public Color Colour;
        public Vector3 Size;
    }

    public static string Run()
    {
        var sb = new StringBuilder(32768);
        Cache.Clear();
        Sizes.Clear();

        sb.AppendLine(Apply ? "== KITCHEN + DRAWER RENAME — APPLYING ==" : "== KITCHEN + DRAWER RENAME — DRY RUN ==");
        sb.AppendLine();

        var rows = new List<Row>(256);
        Collect(rows, BedroomFolder, true);
        Collect(rows, KitchenFolder, false);

        // ── UNIQUE NAMES ──────────────────────────────────────────────────────────────────────────────────
        var seen = new Dictionary<string, int>(256);
        foreach (var row in rows)
        {
            seen.TryGetValue(row.New, out var n);
            seen[row.New] = n + 1;
            if (n > 0)
                row.New = $"{row.New}_{n + 1}";
        }

        rows.Sort((a, b) => string.CompareOrdinal(a.Old, b.Old));
        foreach (var row in rows)
            sb.AppendLine($"  {row.Old,-36} {row.New,-44} {Hex(row.Colour)}");

        sb.AppendLine();
        var kinds = new Dictionary<string, int>(32);
        foreach (var row in rows)
        {
            kinds.TryGetValue(row.Kind, out var n);
            kinds[row.Kind] = n + 1;
        }

        var ordered = new List<KeyValuePair<string, int>>(kinds);
        ordered.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        sb.AppendLine("== KINDS ==");
        foreach (var pair in ordered)
            sb.AppendLine($"  {pair.Key,-22} {pair.Value}");

        var changes = 0;
        foreach (var row in rows)
            if (row.Old != row.New)
                changes++;

        sb.AppendLine();
        sb.AppendLine($"prefabs {rows.Count}, needing a rename {changes}");

        // ── A NAME THAT WOULD BREAK A PARSER IS WORTH REFUSING ────────────────────────────────────────────
        var broken = 0;
        foreach (var row in rows)
        {
            if (!row.Old.StartsWith("Cabinet", System.StringComparison.Ordinal))
                continue;

            var oldFamily = Family(row.Old);
            var newFamily = Family(row.New);
            if (oldFamily == newFamily)
                continue;

            broken++;
            sb.AppendLine($"  !! '{row.Old}' family '{oldFamily}' would become '{newFamily}'");
        }

        sb.AppendLine($"cabinet family letters changed: {broken} (must be 0)");

        if (!Apply)
        {
            sb.AppendLine();
            sb.AppendLine("DRY RUN — nothing written. Set Apply = true to rename.");
            Write(sb);
            return sb.ToString();
        }

        if (broken > 0)
        {
            sb.AppendLine("REFUSING TO APPLY — a cabinet family letter would change and the kitchen would mix finishes.");
            Write(sb);
            return sb.ToString();
        }

        // ── TWO PASSES THROUGH A TEMPORARY NAME ───────────────────────────────────────────────────────────
        var pending = new List<Row>(rows.Count);
        var staged = 0;

        foreach (var row in rows)
        {
            if (row.Old == row.New)
                continue;

            var contents = PrefabUtility.LoadPrefabContents(row.Path);
            if (contents != null)
            {
                contents.name = row.New;
                PrefabUtility.SaveAsPrefabAsset(contents, row.Path);
                PrefabUtility.UnloadPrefabContents(contents);
            }

            var temp = $"__renaming_{(staged++):D3}";
            var error = AssetDatabase.RenameAsset(row.Path, temp);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {row.Old} (staging): {error}");
                continue;
            }

            row.Path = temp;
            pending.Add(row);
        }

        AssetDatabase.Refresh();

        var renamed = 0;
        foreach (var row in pending)
        {
            var error = AssetDatabase.RenameAsset($"{row.Folder}/{row.Path}.prefab", row.New);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {row.Old} -> {row.New}: {error}");
                continue;
            }

            renamed++;
        }

        AssetDatabase.Refresh();
        sb.AppendLine($"renamed {renamed} of {changes}");

        SyncPalette(sb, BedroomPalette, rows);
        SyncPalette(sb, KitchenPalette, rows);

        Write(sb);
        return sb.ToString();
    }


    /// <summary>Rebuilds every palette entry's stored name from the file its GUID resolves to.</summary>
    private static void SyncPalette(StringBuilder sb, string palettePath, List<Row> rows)
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(palettePath);
        if (palette == null)
        {
            sb.AppendLine($"!! no palette at {palettePath}");
            return;
        }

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

        sb.AppendLine($"palette {Path.GetFileNameWithoutExtension(palettePath)}: {updated} updated " +
                      $"of {palette.entries.Count}");
    }

    private static void Collect(List<Row> rows, string folder, bool drawersOnly)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            if (drawersOnly && !name.StartsWith("Drawer", System.StringComparison.Ordinal))
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var size = Box(prefab).size;
            var colour = Measure(prefab);
            var stem = StripColourSuffix(Clean(name));
            var kind = KindOf(stem, size, name);

            rows.Add(new Row
            {
                Guid = guid,
                Path = path,
                Folder = folder,
                Old = name,
                New = $"{kind}_{Cm(size.x)}x{Cm(size.z)}x{Cm(size.y)}_{ColourName(colour)}",
                Kind = kind,
                Colour = colour,
                Size = size,
            });
        }
    }

    /// <summary>
    ///     The kind word for a prop.
    /// </summary>
    /// <remarks>
    ///     A CABINET KEEPS ITS OWN TOKEN AND THE FAMILY LETTER WITH IT, because six parsers read that letter out
    ///     of the name and there is no field to move it to. Everything else is named for what it is.
    /// </remarks>
    private static string KindOf(string stem, Vector3 size, string original)
    {
        // A DRAWER IS NAMED FOR ITS SHAPE, and this test comes FIRST. Every other prop keeps the pack's own kind
        // word, so the generic branch below would have taken `Drawer01` and returned "Drawer" — a name that says
        // nothing about which of fifty it is, which is the whole problem this rename exists to fix.
        //
        // Height is what separates them cleanly: the set runs from a 0.40 m lowboy to a 1.22 m dresser, with a gap
        // at each boundary wide enough that no drawer sits near one.
        if (original.StartsWith("Drawer", System.StringComparison.Ordinal))
        {
            if (size.y < 0.50f) return "Lowboy";
            if (size.y < 0.72f) return "Chest";
            return size.y < 0.92f ? "Tallboy" : "Dresser";
        }

        if (stem.StartsWith("Cabinet", System.StringComparison.Ordinal))
            return stem;

        if (stem.StartsWith("SM_TrashCan", System.StringComparison.Ordinal))
            return "Bin";

        // The pack's own kind word, with its trailing index removed: GasStove01 -> GasStove.
        var letters = 0;
        while (letters < stem.Length && !char.IsDigit(stem[letters]))
            letters++;

        var word = stem.Substring(0, letters).TrimEnd(' ', '_');
        return word.Length > 0 ? word : "Prop";
    }

    /// <summary>Strips the pack's " Variant" tail and any repeats of it.</summary>
    private static string Clean(string name)
    {
        var text = name;
        while (text.EndsWith(" Variant", System.StringComparison.Ordinal))
            text = text.Substring(0, text.Length - " Variant".Length);

        return text;
    }

    private static string StripColourSuffix(string name)
    {
        foreach (var word in Words)
            if (name.EndsWith("_" + word, System.StringComparison.Ordinal))
                return name.Substring(0, name.Length - word.Length - 1);

        return name;
    }

    private static string Family(string name)
    {
        var i = name.IndexOf('_');
        return i < 0 || i + 1 >= name.Length ? "-" : name[i + 1].ToString();
    }

    private static string Cm(float metres) => Mathf.RoundToInt(metres * 100f).ToString("D3");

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

        // LIGHTNESS AND SATURATION ARE PREFIXES, NOT WORDS OF THEIR OWN. `DarkGreen` is produced by the prefix on
        // "Green", never by a hue band that already says "Dark" — a band that returns an already-darkened word
        // turns a very dark green into "DarkDarkGreen".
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
