// RECOVERS from a colour rename that stopped between its two passes, leaving every prefab staged under a
// temporary name.
//
// The rename runs in two passes because a new name can be one a later file still holds. It stopped after pass one,
// so all 150 prefabs in the folder are called `__colour_NNN` and the mapping from temporary name to intended name
// was never written down.
//
// NOTHING IS LOST, because the two things needed are both recoverable:
//   the OLD name   — the palette still holds it, keyed by the prefab's GUID, which a rename never changes
//   the COLOUR     — measured again from the mesh, and deterministic
//
// AND THIS TIME IT IS ONE PASS, not two: every target name is currently free, because nothing in the folder is
// called anything but `__colour_NNN`. That is the condition the two-pass dance exists to create, and the crash
// left the folder in exactly it.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RecoverColourRename
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";
    private const string OutFile = "artifacts/prop-colour-recover.txt";

    private const int KeepBits = 4;
    private const int ReadbackSize = 256;

    private static readonly Dictionary<int, Color32[]> Cache = new(64);
    private static readonly Dictionary<int, (int W, int H)> Sizes = new(64);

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
        Sizes.Clear();

        // ── THE OLD NAMES, FROM THE PALETTE, BY GUID ──────────────────────────────────────────────────────
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"!! no palette at {PalettePath}";

        var byGuid = new Dictionary<string, string>(256);
        foreach (var entry in palette.entries)
            if (!string.IsNullOrEmpty(entry.guid))
                byGuid[entry.guid] = entry.prefabName;

        sb.AppendLine($"palette entries with a guid: {byGuid.Count}");

        // ── WHAT IS IN THE FOLDER NOW ─────────────────────────────────────────────────────────────────────
        var staged = new List<(string Guid, string Path, string Old, string New)>();

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var file = Path.GetFileNameWithoutExtension(path);

            if (!file.StartsWith("__colour_", System.StringComparison.Ordinal))
            {
                sb.AppendLine($"  (skipping '{file}' — not staged)");
                continue;
            }

            if (!byGuid.TryGetValue(guid, out var old) || string.IsNullOrEmpty(old))
            {
                sb.AppendLine($"  !! '{file}' has no palette entry, so its old name is unknown");
                continue;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                sb.AppendLine($"  !! '{file}' could not be loaded");
                continue;
            }

            var colour = Measure(prefab);
            var stem = StripColourSuffix(old);
            staged.Add((guid, path, old, $"{stem}_{ColourName(colour)}"));
        }

        sb.AppendLine($"staged prefabs recovered: {staged.Count}");
        sb.AppendLine();

        staged.Sort((a, b) => string.CompareOrdinal(a.New, b.New));
        foreach (var row in staged)
            sb.AppendLine($"  {Path.GetFileName(row.Path),-22} -> {row.New}");

        // ── ONE PASS, RENAMING THE ROOT GAMEOBJECT AS WELL ────────────────────────────────────────────────
        var renamed = 0;
        var failed = 0;

        foreach (var (_, path, _, fresh) in staged)
        {
            // The root GameObject still carries its old name — only the FILE was staged — so it is renamed here.
            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents != null)
            {
                contents.name = fresh;
                PrefabUtility.SaveAsPrefabAsset(contents, path);
                PrefabUtility.UnloadPrefabContents(contents);
            }

            var error = AssetDatabase.RenameAsset(path, fresh);
            if (!string.IsNullOrEmpty(error))
            {
                failed++;
                sb.AppendLine($"!! {Path.GetFileName(path)} -> {fresh}: {error}");
                continue;
            }

            renamed++;
        }

        AssetDatabase.Refresh();
        sb.AppendLine();
        sb.AppendLine($"renamed {renamed}, failed {failed}");

        // ── THE PALETTE, BY GUID ──────────────────────────────────────────────────────────────────────────
        var updated = 0;
        var fresh2 = new Dictionary<string, string>(256);
        foreach (var (guid, _, _, name) in staged)
            fresh2[guid] = name;

        foreach (var entry in palette.entries)
        {
            if (entry.guid == null || !fresh2.TryGetValue(entry.guid, out var name) ||
                entry.prefabName == name)
                continue;

            entry.prefabName = name;
            updated++;
        }

        if (updated > 0)
        {
            EditorUtility.SetDirty(palette);
            AssetDatabase.SaveAssetIfDirty(palette);
        }

        sb.AppendLine($"palette entries updated: {updated} of {palette.entries.Count}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    private static string StripColourSuffix(string name)
    {
        foreach (var word in Words)
            if (name.EndsWith("_" + word, System.StringComparison.Ordinal))
                return name.Substring(0, name.Length - word.Length - 1);

        return name;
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

                var pixels = texture == null ? null : Fetch(texture);
                var size = texture == null ? default : Sizes[texture.GetInstanceID()];
                var fallback = material.HasProperty("_BaseColor")
                    ? material.GetColor("_BaseColor")
                    : material.color;

                var slot = material.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
                var scale = material.GetTextureScale(slot);
                var offset = material.GetTextureOffset(slot);

                var indices = mesh.GetTriangles(submesh);

                for (var i = 0; i + 2 < indices.Length; i += 3)
                {
                    var wa = transform.TransformPoint(vertices[indices[i]]);
                    var wb = transform.TransformPoint(vertices[indices[i + 1]]);
                    var wc = transform.TransformPoint(vertices[indices[i + 2]]);
                    var weight = Vector3.Cross(wb - wa, wc - wa).magnitude * 0.5f;
                    if (weight <= 0f)
                        continue;

                    var uva = uvs[indices[i]];
                    var uvb = uvs[indices[i + 1]];
                    var uvc = uvs[indices[i + 2]];
                    var quarter = weight * 0.25f;

                    Accumulate(votes, pixels, size, fallback, uva, scale, offset, quarter);
                    Accumulate(votes, pixels, size, fallback, uvb, scale, offset, quarter);
                    Accumulate(votes, pixels, size, fallback, uvc, scale, offset, quarter);
                    Accumulate(votes, pixels, size, fallback, (uva + uvb + uvc) / 3f, scale, offset, quarter);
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

    private static void Accumulate(Dictionary<Color32, float> votes, Color32[] pixels, (int W, int H) size,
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
