#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UMA;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Resolves ONE texture per overlay channel, chosen by what the channel actually MEANS.
    ///     <para>
    ///     The overlay stage used to write a single texture into every channel:
    ///     <c>for (i = 0; i &lt; channelCount; i++) textureList[i] = texture;</c>. On UMA's
    ///     <c>UMA_Diffuse_Normal_Metallic</c> that put the albedo into the normal slot too, so a flat brick red
    ///     was being used as a normal map - where a flat normal is about (128,128,255). Nothing failed, so
    ///     nothing said so, and the shading was quietly wrong.
    ///     </para>
    ///     <para>
    ///     <b>A channel is identified by its TYPE and its PROPERTY NAME, and it needs both.</b> Measured on
    ///     this project's material:
    ///     </para>
    ///     <code>
    ///     [0] channelType=Texture    materialPropertyName='_BaseMap'           <- diffuse
    ///     [1] channelType=NormalMap  materialPropertyName='_BumpMap'           <- normal
    ///     [2] channelType=Texture    materialPropertyName='_MetallicGlossMap'  <- metallic/gloss
    ///     </code>
    ///     <para>
    ///     Slots 0 and 2 are BOTH <c>ChannelType.Texture</c>, so the type alone cannot separate the diffuse
    ///     from the metallic and matching on it would hand the metallic slot the albedo - the same bug one
    ///     channel over. Reading <c>.material</c> forces <c>UMAMaterial.SetupSRP()</c>, which rewrites
    ///     <c>_MainTex</c> to <c>_BaseMap</c> for SRP, so BOTH naming families are matched.
    ///     </para>
    /// </summary>
    public static class UmaOverlayTextures
    {
        private enum Kind
        {
            Albedo,
            Normal,
            Metallic,
            Neutral
        }

        /// <summary>
        ///     Authored file-name suffixes, most specific first. Matched case-insensitively.
        ///     <para>
        ///     BOTH naming families are listed because the project already contains both. The prefixed form
        ///     (<c>_Albedo</c>, <c>_BaseMap</c>) is the shader-property convention; the separated form
        ///     (<c>Base_Map</c>, <c>Emission_Map</c>) is what the existing authored clothing uses - measured,
        ///     <c>Clothing/Chest/T-Shirt1/Material/</c> holds exactly <c>Base_Map.png</c>, <c>Normal.png</c>
        ///     and <c>Emission_Map.png</c>. <c>Base_Map</c> does NOT end with <c>_BaseMap</c>, so a matcher
        ///     that only knew the prefixed form would silently ignore the one real texture set in the project.
        ///     </para>
        /// </summary>
        private static readonly string[] AlbedoSuffixes =
            { "Base_Map", "_Albedo", "_BaseColor", "_BaseMap", "_Diffuse", "_MainTex", "Albedo" };

        private static readonly string[] NormalSuffixes =
            { "_NormalMap", "_Normal", "_BumpMap", "_Bump", "Normal" };

        private static readonly string[] MetallicSuffixes =
            { "MetallicGloss", "_MetallicSmoothness", "_Metallic", "_Gloss", "Metallic" };

        /// <summary>
        ///     Generated textures live in their own folder so the authored search - which walks the whole
        ///     Material folder, subfolders included - can never pick one up again. The old code wrote its
        ///     placeholder straight into <c>Material/</c>, so the NEXT run found it and logged
        ///     "using authored texture ..._Placeholder.png". An untextured garment then looked textured and
        ///     the warning that would have said otherwise never appeared again.
        /// </summary>
        private const string GeneratedFolderName = "Generated";

        private static readonly Color32 FlatNormal = new Color32(128, 128, 255, 255);
        private static readonly Color32 FlatMetallic = new Color32(0, 0, 0, 128);
        private static readonly Color32 FlatWhite = new Color32(255, 255, 255, 255);
        private static readonly Color32 PlaceholderAlbedo = new Color32(190, 60, 50, 255);
        /// <summary>
        ///     One texture per channel of <paramref name="material" />. Authored textures are picked up by
        ///     file-name suffix from <c>&lt;item&gt;/Material/</c>; anything missing gets a generated flat
        ///     default for its channel. <paramref name="notes" /> receives one line per channel saying which
        ///     happened, because a channel quietly falling back is how this went unnoticed the first time.
        ///     </summary>
        public static Texture[] Resolve(UmaContentContext context, UMAMaterial material, List<string> notes)
        {
            var channels = material.channels;
            var textures = new Texture[channels.Length];
            var materialFolder = context.ItemFolder + "/Material";

            for (var i = 0; i < channels.Length; i++)
            {
                var kind = KindOf(channels[i]);
                var suffixes = SuffixesFor(kind);
                var authored = suffixes == null ? null : FindAuthored(materialFolder, suffixes);

                // A TINTED diffuse channel multiplies its texture by the avatar's shared colour, so its
                // texture has to be a neutral MASK rather than a finished colour. Generating the usual brick
                // red there would tint red x colour and no colour could ever come out right - including
                // white, which is the one that should look untouched.
                var tinted = channels[i].channelType == UMAMaterial.ChannelType.TintedTexture;

                textures[i] = authored != null ? authored : EnsureFlat(context, kind, tinted);

                notes.Add("  [" + i + "] " + channels[i].materialPropertyName + " (" + channels[i].channelType +
                          (tinted ? ", tinted" : string.Empty) + ") <- " +
                          (authored != null ? "authored '" + authored.name + "'"
                                            : "generated '" + textures[i].name + "'"));
            }

            return textures;
        }

        /// <summary>
        ///     Copies the TEXTURES THAT SHIP WITH THE SOURCE MESH into <c>&lt;item&gt;/Material/</c> under the names
        ///     <see cref="FindAuthored" /> matches, so a mesh that arrives with a real albedo never falls back to a
        ///     generated flat.
        ///     <para>
        ///     MEASURED FAILURE THIS FIXES: the Meshy T-shirt shipped a 2.7 MB albedo, a 2.0 MB normal and a 600 KB
        ///     roughness map beside its FBX, and the pipeline ignored all three - the overlay ended up with three 4x4
        ///     placeholder textures (78 bytes each), so every render of the garment read as blank pale fabric no matter
        ///     what the fitter did. The resolver was behaving as designed; nothing had ever put the authored textures
        ///     where it looks for them.
        ///     </para>
        ///     <para>
        ///     Classification is by file-name suffix, because that is the only reliable signal an export gives:
        ///     <c>_normal</c> is the normal map, <c>_metallic</c> the metallic/gloss channel, and any remaining PNG that
        ///     is not <c>_roughness</c> (which UMA's metallic-gloss channel cannot use - it wants smoothness) is treated
        ///     as the albedo. Ties are resolved in sorted order so the result is deterministic.
        ///     </para>
        /// </summary>
        public static List<string> ImportSourceTextures(UmaContentContext context)
        {
            var notes = new List<string>();

            // WHERE THE TEXTURES ACTUALLY SIT. `MeshSourcePath` is the INBOX file for a clothing build, and
            // it is EMPTY for that flow - measured: with the maps sitting in both the inbox and the item's
            // Model folder, this method still returned immediately and printed no note at all, not even the
            // "none found" one, and the overlay fell back to generated flats. So when the source path is
            // absent, fall back to <ItemFolder>/Model, which is where Ingest puts the mesh and is therefore
            // the folder a garment's maps most plausibly live beside.
            var sourcePath = context.MeshSourcePath;
            string folder;
            if (!string.IsNullOrEmpty(sourcePath))
            {
                folder = Path.GetDirectoryName(UmaFolderUtility.ToAbsolute(sourcePath));
            }
            else
            {
                folder = UmaFolderUtility.ToAbsolute(context.ItemFolder + "/Model");
            }

            if (folder == null || !Directory.Exists(folder))
                return notes;

            var candidates = Directory.GetFiles(folder, "*.png", SearchOption.TopDirectoryOnly);
            Array.Sort(candidates, StringComparer.OrdinalIgnoreCase);

            string albedo = null;
            string normal = null;
            string metallic = null;
            string roughness = null;

            for (var i = 0; i < candidates.Length; i++)
            {
                var name = Path.GetFileNameWithoutExtension(candidates[i]).ToLowerInvariant();

                // CONTAINS, NOT EndsWith. Baked map sets name their files `<Asset>_normal_2048.png`, so a
                // suffix test never matched them: measured on the camo pants, the albedo was found and
                // imported while the normal and metallic fell through to generated flats. A substring test
                // accepts both conventions, and the albedo pick below relies on the same exclusions.
                if (name.Contains("_normal")) { normal ??= candidates[i]; continue; }
                if (name.Contains("_metallic")) { metallic ??= candidates[i]; continue; }
                if (name.Contains("_roughness")) { roughness ??= candidates[i]; continue; }
                if (name.Contains("_emission")) continue;

                albedo ??= candidates[i];
            }

            var materialFolder = context.ItemFolder + "/Material";
            UmaFolderUtility.EnsureFolder(materialFolder);

            Copy(albedo, materialFolder + "/Base_Map.png", Kind.Albedo, "albedo", notes);
            Copy(normal, materialFolder + "/Normal.png", Kind.Normal, "normal", notes);

            // SMOOTHNESS IS A FLAT 0.1, BY REQUEST. UMA's metallic-gloss channel is packed as
            // R=metallic, A=smoothness. Two earlier attempts are recorded here because both were wrong in
            // different ways: feeding a Blender `_metallic` map straight in made garments render as glossy
            // plastic (a paint material has metallic ~0, and those values were being read as smoothness),
            // and inverting the `_roughness` map fixed that but left the gloss varying per texel.
            //
            // A constant is what matte cloth wants anyway, and it is cheap: the inversion it replaces
            // decoded and re-encoded 4.2 million pixels per item. An authored roughness map is now
            // OVERRIDDEN, and the note below says so rather than leaving it to be discovered.
            WriteFlatSmoothness(materialFolder + "/Metallic.png", notes);
            if (!string.IsNullOrEmpty(roughness) || !string.IsNullOrEmpty(metallic))
            {
                notes.Add("  source textures: roughness/metallic map present but NOT used - smoothness is"
                          + " the flat " + SmoothnessLevel.ToString("F2") + " this project exports with");
            }

            if (notes.Count == 0)
                notes.Add("  source textures: none found in '" + folder +
                          "'; generated flats will be used");

            return notes;
        }

        /// <summary>
        ///     Smoothness written into the metallic-gloss channel, as a FLAT value on every export.
        ///     <para>
        ///     A constant, not a map, on request: 0.1 reads as matte cloth. It replaces the roughness-derived
        ///     value this used to compute, so an authored `_roughness` map is now deliberately overridden -
        ///     and the build log says so, because silently discarding supplied work is worse than using a
        ///     flat number.
        ///     </para>
        /// </summary>
        public const float SmoothnessLevel = 0.1f;

        /// <summary>
        ///     Write `<Material>/Metallic.png` as a flat metallic-gloss map: R=metallic 0, A=smoothness.
        ///     <para>
        ///     FOUR BY FOUR IS ENOUGH. This is a constant, so the texture only exists because the channel
        ///     needs an asset rather than a float; a 4x4 costs nothing and cannot alias, whereas the 2048
        ///     roughness inversion it replaces was decoding and re-encoding 4.2 million pixels per item.
        ///     </para>
        /// </summary>
        private static void WriteFlatSmoothness(string destination, List<string> notes)
        {
            Texture2D flat = null;
            try
            {
                flat = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                var pixels = new Color[16];
                for (var i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color(0f, 0f, 0f, SmoothnessLevel);
                flat.SetPixels(pixels);
                flat.Apply();

                var destinationPath = UmaFolderUtility.ToAbsolute(destination);
                File.WriteAllBytes(destinationPath, flat.EncodeToPNG());
                AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
                ConfigureImporter(destination, Kind.Metallic);

                notes.Add("  source textures: smoothness = FLAT " + SmoothnessLevel.ToString("F2")
                          + " (metallic 0; any authored roughness map is overridden by design)");
            }
            catch (Exception exception)
            {
                notes.Add("  source textures: flat smoothness FAILED - " + exception.Message);
            }
            finally
            {
                if (flat != null) UnityEngine.Object.DestroyImmediate(flat);
            }
        }

        private static void Copy(string source, string destination, Kind kind, string label, List<string> notes)
        {
            if (string.IsNullOrEmpty(source)) return;

            try
            {
                File.Copy(source, UmaFolderUtility.ToAbsolute(destination), true);
                AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
                ConfigureImporter(destination, kind);
                notes.Add("  source textures: " + label + " <- " + Path.GetFileName(source));
            }
            catch (Exception exception)
            {
                notes.Add("  source textures: " + label + " FAILED (" + exception.GetType().Name + ": " +
                          exception.Message + ")");
            }
        }

        private static Kind KindOf(UMAMaterial.MaterialChannel channel)
        {
            if (channel.channelType == UMAMaterial.ChannelType.NormalMap ||
                channel.channelType == UMAMaterial.ChannelType.DetailNormalMap)
            {
                return Kind.Normal;
            }

            var name = channel.materialPropertyName ?? string.Empty;

            if (Contains(name, "Normal") || Contains(name, "Bump")) return Kind.Normal;
            if (Contains(name, "Metallic") || Contains(name, "Gloss") || Contains(name, "Smooth"))
                return Kind.Metallic;
            if (Contains(name, "Occlusion")) return Kind.Neutral;
            if (Contains(name, "BaseMap") || Contains(name, "MainTex") ||
                Contains(name, "Diffuse") || Contains(name, "BaseColor"))
            {
                return Kind.Albedo;
            }

            // An unrecognised channel gets a neutral white rather than a guess. Feeding a channel we do not
            // understand the garment's albedo is precisely how the original bug produced confident nonsense.
            return Kind.Neutral;
        }

        private static bool Contains(string value, string fragment) =>
            value.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;

        private static string[] SuffixesFor(Kind kind)
        {
            switch (kind)
            {
                case Kind.Albedo: return AlbedoSuffixes;
                case Kind.Normal: return NormalSuffixes;
                case Kind.Metallic: return MetallicSuffixes;
                default: return null;
            }
        }

        /// <summary>
        ///     An authored texture directly in <c>Material/</c> whose file name ends with one of
        ///     <paramref name="suffixes" />. Subfolders are deliberately EXCLUDED.
        /// </summary>
        private static Texture2D FindAuthored(string materialFolder, string[] suffixes)
        {
            if (!AssetDatabase.IsValidFolder(materialFolder))
                return null;

            var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { materialFolder });
            if (guids == null)
                return null;

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);

                // FindAssets() recurses, so without this check the GENERATED textures would be discovered on
                // the next run and reported as authored.
                var directory = Path.GetDirectoryName(path);
                if (directory == null) continue;
                if (!string.Equals(directory.Replace('\\', '/'), materialFolder, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!EndsWithAny(Path.GetFileNameWithoutExtension(path), suffixes)) continue;

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture != null) return texture;
            }

            return null;
        }

        private static bool EndsWithAny(string fileName, string[] suffixes)
        {
            for (var i = 0; i < suffixes.Length; i++)
                if (fileName.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static Texture2D EnsureFlat(UmaContentContext context, Kind kind, bool tinted)
        {
            var folder = context.ItemFolder + "/Material/" + GeneratedFolderName;
            var variant = tinted ? "_Mask" : "_Flat";
            var path = folder + "/" + context.ItemName + "_" + kind + variant + ".png";

            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null)
                return existing;

            // 4x4, not 64x64: the colour is uniform, so every extra texel is bytes that say nothing.
            const int size = 4;
            var colour = ColourFor(kind, tinted);
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = colour;
            texture.SetPixels32(pixels);
            texture.Apply();

            UmaFolderUtility.EnsureFolder(folder);
            File.WriteAllBytes(UmaFolderUtility.ToAbsolute(path), texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            ConfigureImporter(path, kind);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        ///     Import settings matter as much as the pixels. A normal or metallic/gloss map carries DATA, not
        ///     colour, so it must not be sRGB-decoded - and a generated normal map has to be imported AS a
        ///     normal map or Unity will not treat it as one.
        /// </summary>
        private static void ConfigureImporter(string path, Kind kind)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                return;

            var normal = kind == Kind.Normal;
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !(normal || kind == Kind.Metallic);
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = false; // a uniform colour has nothing to mip
            importer.SaveAndReimport();
        }

        private static Color32 ColourFor(Kind kind, bool tinted)
        {
            switch (kind)
            {
                case Kind.Normal: return FlatNormal;
                case Kind.Metallic: return FlatMetallic;
                // White is the identity for a multiply, so a tinted garment with no authored albedo renders
                // as exactly the tint colour the item asks for.
                case Kind.Albedo: return tinted ? FlatWhite : PlaceholderAlbedo;
                default: return FlatWhite;
            }
        }
    }
}
#endif
