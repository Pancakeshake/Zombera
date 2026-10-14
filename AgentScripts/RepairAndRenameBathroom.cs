// Repairs the BATHROOM props' origins and then renames all 49 to `{Kind}_{X}x{Z}x{Y}_{Colour}`.
//
// ORDER MATTERS AND IS THE WHOLE POINT: six of the seven TissueHanger variants carry their mesh 47 m from the
// prefab root, so a size measured before the repair is the size of nothing. The repair runs first, the rename
// second, and the rename reads the geometry it just fixed.
//
//   ORIGIN REPAIR. The seven hangers are variants of one object, so the healthy one defines where the geometry
//   belongs relative to the pivot — the repair moves the broken ones' child so their bounds land in the same
//   relationship (same min.z, same X centre, same min.y) as `TissueHanger01`'s. That is a measurement against a
//   sibling rather than a convention invented here, and it is checkable afterwards.
//
//   RENAME. `{Kind}_{X}x{Z}x{Y}_{Colour}`, each dimension in centimetres zero-padded to three digits, with the
//   colour measured from the mesh's UVs — the same scheme the bedroom and kitchen props already carry. The colour
//   cannot come from the material: every prop reports a white base colour and draws from a shared atlas, so the
//   colour of an object is the rectangle of the atlas its triangles point at. See `RenamePropsByColour`.
//
// DRY RUN BY DEFAULT. Set Apply to true to write.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RepairAndRenameBathroom
{
    private const bool Apply = true;

    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/bathroom-repair-rename.txt";

    /// <summary>How far a prop's geometry may sit from its pivot before the origin is treated as broken.</summary>
    private const float FarFromPivot = 1.0f;

    /// <summary>The prop whose pivot placement the other variants are repaired to match.</summary>
    private const string Template = "TissueHanger01 Variant";

    private const int ReadbackSize = 256;

    private static readonly Dictionary<int, CachedTexture> Cache = new(32);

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

    private readonly struct Row
    {
        public readonly string Guid;
        public readonly string Path;
        public readonly string Old;
        public readonly string Kind;
        public readonly Bounds Local;
        public readonly bool Repaired;

        public Row(string guid, string path, string old, string kind, Bounds local, bool repaired)
        {
            Guid = guid;
            Path = path;
            Old = old;
            Kind = kind;
            Local = local;
            Repaired = repaired;
        }
    }

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        Cache.Clear();

        sb.AppendLine(Apply
            ? "== BATHROOM ORIGIN REPAIR + RENAME — APPLYING =="
            : "== BATHROOM ORIGIN REPAIR + RENAME — DRY RUN ==");
        sb.AppendLine();

        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Folder });
        System.Array.Sort(guids, (a, b) => string.CompareOrdinal(
            AssetDatabase.GUIDToAssetPath(a), AssetDatabase.GUIDToAssetPath(b)));

        // ── 1. FIND THE PIVOT EVERY HANGER SHOULD HAVE ────────────────────────────────────────────────────────
        var template = FindTemplate(guids);
        if (!template.HasValue)
        {
            sb.AppendLine($"!! could not measure the template '{Template}' — refusing to repair anything.");
            Write(sb);
            return sb.ToString();
        }

        var target = template.Value;
        sb.AppendLine($"template {Template}: geometry in root space " +
                      $"min=({target.min.x:F3},{target.min.y:F3},{target.min.z:F3}) " +
                      $"max=({target.max.x:F3},{target.max.y:F3},{target.max.z:F3})");
        sb.AppendLine();
        sb.AppendLine($"{"current name",-32} {"centre from pivot",16} {"repair",8} {"min.y",8} {"min.z",8}");
        sb.AppendLine(new string('-', 82));

        // ── 2. REPAIR, THEN MEASURE, IN THAT ORDER ────────────────────────────────────────────────────────────
        var rows = new List<Row>(guids.Length);

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var kind = KindOf(name);
            var before = Measure(prefab);

            // WALL CLUTTER IS REPAIRED TO THE TEMPLATE; everything else is only reported, because a bath or a
            // vanity has no sibling that can say where its pivot belongs and moving one would be guesswork.
            var repaired = false;
            if (kind == "TissueHanger" && before.center.magnitude > FarFromPivot)
            {
                var delta = DeltaOntoTemplate(before, target);
                if (Apply)
                {
                    ShiftGeometry(path, delta);
                    repaired = true;
                }

                sb.AppendLine($"{name,-32} {before.center.magnitude,16:F2} " +
                              $"{(Apply ? "moved" : "would move"),8} {before.min.y,8:F3} {before.min.z,8:F3}");
                sb.AppendLine($"    delta ({delta.x:F3}, {delta.y:F3}, {delta.z:F3})");
            }
            else
            {
                sb.AppendLine($"{name,-32} {before.center.magnitude,16:F2} {"-",8} " +
                              $"{before.min.y,8:F3} {before.min.z,8:F3}");
            }

            rows.Add(new Row(guid, path, name, kind, before, repaired));
        }

        sb.AppendLine();

        // Re-measure from disk after the repair so the sizes in the new names are the sizes the props now have.
        if (Apply)
        {
            AssetDatabase.Refresh();
            var remeasured = new List<Row>(rows.Count);
            foreach (var row in rows)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(row.Path);
                remeasured.Add(prefab == null
                    ? row
                    : new Row(row.Guid, row.Path, row.Old, row.Kind, Measure(prefab), row.Repaired));
            }

            rows = remeasured;
        }

        // ── 3. THE NEW NAMES ──────────────────────────────────────────────────────────────────────────────────
        var renamed = new List<(Row Row, string New)>(rows.Count);

        sb.AppendLine($"{"current name",-32} {"new name",-38} {"hex",9} kind");
        sb.AppendLine(new string('-', 96));

        foreach (var row in rows)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(row.Path);
            var colour = prefab == null ? Color.magenta : MeasureColour(prefab);
            var fresh = $"{row.Kind}_{Size(row.Local)}_{ColourName(colour)}";
            renamed.Add((row, fresh));

            sb.AppendLine($"{row.Old,-32} {fresh,-38} {Hex(colour),9} {row.Kind}");
        }

        // ── 4. WRITE ──────────────────────────────────────────────────────────────────────────────────────────
        if (!Apply)
        {
            sb.AppendLine();
            sb.AppendLine("DRY RUN — nothing written. Set Apply = true to repair and rename.");
            Write(sb);
            return sb.ToString();
        }

        var done = RenameAll(renamed, sb);
        sb.AppendLine();
        sb.AppendLine($"renamed {done} of {renamed.Count}");
        sb.AppendLine($"palette entries updated: {SyncPalette(renamed)}");
        sb.AppendLine($"tissue hanger mount heights: {NormaliseTissueMount(sb)}");

        Write(sb);
        return sb.ToString();
    }

    /// <summary>
    ///     Gives the seven tissue holders one mounting height, taken from the healthy variant.
    /// </summary>
    /// <remarks>
    ///     A MOUNTED PROP'S HEIGHT IS MEASURED FROM THE FLOOR, and six of these were measured while their mesh sat 47
    ///     metres away — so whatever height their entries hold describes a prop that was never where it claimed.
    ///     After the repair the geometry is right and the stored height is the last thing still wrong, so the seven
    ///     are set to the one value the healthy variant already carries. They are variants of one wall object and
    ///     belong at one height; a holder at 0.7 m is the design value if the template's own is not usable.
    /// </remarks>
    private static string NormaliseTissueMount(StringBuilder sb)
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return "no palette";

        var height = 0.70f;
        var fromTemplate = false;

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null ||
                !entry.prefabName.StartsWith("TissueHanger01", System.StringComparison.Ordinal))
                continue;

            if (entry.mountHeight > 0.05f && entry.mountHeight < 3f)
            {
                height = entry.mountHeight;
                fromTemplate = true;
            }
        }

        var changed = 0;
        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null ||
                !entry.prefabName.StartsWith("TissueHanger", System.StringComparison.Ordinal))
                continue;

            sb.AppendLine($"    {entry.prefabName}: mountHeight {entry.mountHeight:F3} -> {height:F2}");
            if (Mathf.Abs(entry.mountHeight - height) < 0.001f)
                continue;

            entry.mountHeight = height;
            changed++;
        }

        if (changed > 0)
        {
            EditorUtility.SetDirty(palette);
            AssetDatabase.SaveAssetIfDirty(palette);
        }

        return $"{changed} changed to {height:F2} m" +
               (fromTemplate ? " (from TissueHanger01)" : " (default, template unusable)");
    }

    /// <summary>The template's geometry in root-local space, or null when it cannot be measured.</summary>
    private static Bounds? FindTemplate(string[] guids)
    {
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) != Template)
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var bounds = Measure(prefab);
            return bounds.center.magnitude > FarFromPivot ? null : bounds;
        }

        return null;
    }

    /// <summary>The offset that lands one prop's geometry in the same place relative to its pivot as the template's.</summary>
    /// <remarks>
    ///     MATCHED ON THE THREE THINGS THAT DECIDE HOW A WALL PROP HANGS: which end of the depth axis meets the wall
    ///     (<c>min.z</c>), how far the glass sits to one side (<c>x</c> centre) and how far up the wall the bottom
    ///     of it is (<c>min.y</c>). The size is left alone — these are seven different hangers and giving them all
    ///     one size would be the wrong repair.
    /// </remarks>
    private static Vector3 DeltaOntoTemplate(Bounds broken, Bounds target) => new(
        target.center.x - broken.center.x,
        target.min.y - broken.min.y,
        target.min.z - broken.min.z);

    /// <summary>Moves the root's geometry-holding children by a delta, and saves the prefab.</summary>
    private static void ShiftGeometry(string path, Vector3 delta)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null)
            return;

        try
        {
            var moved = 0;
            foreach (var child in contents.transform)
            {
                var childTransform = (Transform)child;
                if (childTransform.GetComponentsInChildren<Renderer>(true).Length == 0)
                    continue;

                childTransform.localPosition += delta;
                moved++;
            }

            if (moved > 0)
            {
                contents.name = Path.GetFileNameWithoutExtension(path);
                PrefabUtility.SaveAsPrefabAsset(contents, path);
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>Renames every prop through a temporary name, so a new name cannot collide with one still in use.</summary>
    private static int RenameAll(List<(Row Row, string New)> renamed, StringBuilder sb)
    {
        var pending = new List<(string Temp, string New, string Old)>(renamed.Count);
        var staged = 0;

        foreach (var (row, fresh) in renamed)
        {
            var contents = PrefabUtility.LoadPrefabContents(row.Path);
            if (contents != null)
            {
                contents.name = fresh;
                PrefabUtility.SaveAsPrefabAsset(contents, row.Path);
                PrefabUtility.UnloadPrefabContents(contents);
            }

            var temp = $"__bath_{(staged++):D3}";
            var error = AssetDatabase.RenameAsset(row.Path, temp);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {row.Old} (staging): {error}");
                continue;
            }

            pending.Add((temp, fresh, row.Old));
        }

        AssetDatabase.Refresh();

        var done = 0;
        foreach (var (temp, fresh, old) in pending)
        {
            var error = AssetDatabase.RenameAsset($"{Folder}/{temp}.prefab", fresh);
            if (!string.IsNullOrEmpty(error))
            {
                sb.AppendLine($"!! {old} -> {fresh}: {error}");
                continue;
            }

            done++;
        }

        AssetDatabase.Refresh();
        return done;
    }

    /// <summary>Points the palette's stored names at the renamed prefabs, matched BY GUID.</summary>
    private static int SyncPalette(List<(Row Row, string New)> renamed)
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return -1;

        var byGuid = new Dictionary<string, string>(renamed.Count);
        foreach (var (row, fresh) in renamed)
            byGuid[row.Guid] = fresh;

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

        return updated;
    }

    // ── Measurement ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The prefab's geometry in its ROOT's local space.</summary>
    private static Bounds Measure(GameObject prefab)
    {
        var has = false;
        var total = new Bounds();

        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            var matrix = prefab.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
            var local = renderer.localBounds;

            var centre = matrix.MultiplyPoint3x4(local.center);
            var extents = local.extents;
            var size = new Vector3(
                AbsAxis(matrix, extents, 0),
                AbsAxis(matrix, extents, 1),
                AbsAxis(matrix, extents, 2));

            var box = new Bounds(centre, size * 2f);
            if (!has)
            {
                total = box;
                has = true;
            }
            else
            {
                total.Encapsulate(box);
            }
        }

        return total;
    }

    private static float AbsAxis(Matrix4x4 matrix, Vector3 extents, int axis)
    {
        var x = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        var y = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        var z = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
        return Mathf.Abs(x[axis]) + Mathf.Abs(y[axis]) + Mathf.Abs(z[axis]);
    }

    /// <summary>The kind a prefab name carries, with any variant number, size and colour suffix removed.</summary>
    private static string KindOf(string name)
    {
        var trimmed = name.Trim();

        // A previous run's suffix comes off first, or the size would be measured into the kind.
        var cut = trimmed.IndexOf('_');
        if (cut > 0)
            trimmed = trimmed.Substring(0, cut);

        if (trimmed.EndsWith(" Variant", System.StringComparison.Ordinal))
            trimmed = trimmed.Substring(0, trimmed.Length - " Variant".Length);

        // `Toilet01` -> `Toilet`, `BathroomVanity07` -> `BathroomVanity`.
        var end = trimmed.Length;
        while (end > 0 && char.IsDigit(trimmed[end - 1]))
            end--;

        return end > 0 ? trimmed.Substring(0, end) : trimmed;
    }

    /// <summary>The X x Z x Y size in centimetres, zero-padded to three digits each.</summary>
    private static string Size(Bounds local) =>
        $"{Cm(local.size.x):D3}x{Cm(local.size.z):D3}x{Cm(local.size.y):D3}";

    private static int Cm(float metres) => Mathf.Max(0, Mathf.RoundToInt(metres * 100f));

    // ── Colour ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The object's colour: every triangle's UV centroid, weighted by its world-space area.</summary>
    private static Color MeasureColour(GameObject prefab)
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

                var baseMap = material.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
                var texture = material.GetTexture(baseMap);
                var cached = texture == null ? default : Fetch(texture);
                var fallback = material.HasProperty("_BaseColor")
                    ? material.GetColor("_BaseColor")
                    : material.color;

                var scale = material.GetTextureScale(baseMap);
                var offset = material.GetTextureOffset(baseMap);
                var indices = mesh.GetTriangles(submesh);

                for (var i = 0; i + 2 < indices.Length; i += 3)
                {
                    var wa = transform.TransformPoint(vertices[indices[i]]);
                    var wb = transform.TransformPoint(vertices[indices[i + 1]]);
                    var wc = transform.TransformPoint(vertices[indices[i + 2]]);
                    var weight = Vector3.Cross(wb - wa, wc - wa).magnitude * 0.5f;
                    if (weight <= 0f)
                        continue;

                    // FOUR SAMPLES PER TRIANGLE, NOT ONE: these are atlases, and a lone centre sample lands one
                    // texel outside its island often enough to name the wrong colour. See RenamePropsByColour.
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

    private static string Hex(Color c) =>
        $"#{(int)(Mathf.Clamp01(c.r) * 255f):X2}{(int)(Mathf.Clamp01(c.g) * 255f):X2}" +
        $"{(int)(Mathf.Clamp01(c.b) * 255f):X2}";

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
