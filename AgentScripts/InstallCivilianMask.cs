using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.Characters
{
    /// <summary>
    /// Copies the baked region mask into the project with the correct import settings and reports the
    /// texture GUIDs a variant material needs.
    /// </summary>
    /// <remarks>
    /// THE MASK MUST BE IMPORTED AS NON-COLOUR, and that is not a detail. Its channels are REGION WEIGHTS -
    /// 0 or 1 flags the skeleton assigned - not colours. Imported as sRGB, Unity applies a gamma curve on
    /// sample, so a weight of 1.0 arrives as 1.0 but a weight of 0.5 arrives as ~0.21, and the blended
    /// pixels along an island edge would be tinted far more weakly than authored. The bake already wrote
    /// Non-Color, and this has to agree with it or the mask means something different in each tool.
    /// </remarks>
    internal static class InstallCivilianMask
    {
        private const string SourcePng = @"A:\Zombera\artifacts\masks\Civilian_Male_mask.png";
        private const string DestFolder = "Assets/01_Game/04_Zombies/Assets/Civilian Zombie";
        private const string DestName = "Civilian_Male_RegionMask.png";

        public static void Apply()
        {
            if (!File.Exists(SourcePng))
            {
                Debug.LogError($"[mask-install] source mask not found: {SourcePng}");
                return;
            }

            var destPath = $"{DestFolder}/{DestName}";
            File.Copy(SourcePng, Path.Combine(Application.dataPath, "..", destPath), true);
            AssetDatabase.ImportAsset(destPath, ImportAssetOptions.ForceUpdate);

            var importer = AssetImporter.GetAtPath(destPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogError($"[mask-install] no TextureImporter for {destPath}");
                return;
            }

            // sRGB OFF - see the remarks above. This is the whole reason the install is a script.
            importer.sRGBTexture = false;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.mipmapEnabled = false;          // region weights must not average across regions
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.isReadable = false;
            importer.SaveAndReimport();

            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(destPath);
            var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(
                $"{DestFolder}/Image_0.jpg");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(
                $"{DestFolder}/normal.png");
            var emission = AssetDatabase.LoadAssetAtPath<Texture2D>(
                $"{DestFolder}/Image_3.jpg");

            Debug.Log($"[mask-install] mask      = {destPath} sRGB={importer.sRGBTexture} " +
                      $"size={(mask != null ? $"{mask.width}x{mask.height}" : "NULL")}");
            Debug.Log($"[mask-install] baseMap   = {(baseMap != null ? baseMap.name : "NULL")}");
            Debug.Log($"[mask-install] normal    = {(normal != null ? normal.name : "NULL")}");
            Debug.Log($"[mask-install] emission  = {(emission != null ? emission.name : "NULL")}");

            var shader = Shader.Find("Zombera/Characters/TintedCharacter");
            Debug.Log($"[mask-install] shader    = {(shader != null ? "found" : "NOT FOUND")}" +
                      (shader != null ? $" supported={shader.isSupported}" : string.Empty));

            if (shader != null && !shader.isSupported)
            {
                // A shader that fails to compile still returns non-null from Shader.Find and renders
                // magenta - which reads as "the mask is wrong". Say it here instead.
                var messages = ShaderUtil.GetShaderMessages(shader);
                foreach (var m in messages)
                    Debug.LogError($"[mask-install] SHADER {m.severity} line {m.line}: {m.message}");
            }

            Debug.Log("DONE_MASK_INSTALL");
        }
    }
}
