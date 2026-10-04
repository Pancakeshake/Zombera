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
