using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Import half of <see cref="HudPreviewSpriteCutter" />: derived sprites, the PNG import batch and importer
    ///     settings.
    /// </summary>
    public static partial class HudPreviewSpriteCutter
    {
        // ------------------------------------------------------------------ derived sprites

        /// <summary>
        ///     Copies every name in the manifest's <c>derived</c> list from <c>named_all/</c>, falling back to
        ///     <c>named/</c>, overwriting a same-named sprite cut from a sheet.
        /// </summary>
        /// <remarks>
        ///     THESE ARE NOT CROPS. <c>derive_card_parts.py</c> keys and recolours them, so re-cutting the tile would
        ///     produce a plausible but wrong sprite. A name that also exists as a cut tile is therefore an expected
        ///     override and is logged as one, not reported as a duplicate name.
        /// </remarks>
        private static int CopyDerived(List<string> derived, HashSet<string> cut, List<string> reports,
                                       List<string> errors, out int overrides)
        {
            var copied = 0;
            overrides = 0;
            var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

            foreach (var name in derived)
            {
                if (string.IsNullOrEmpty(name))
                {
                    errors.Add("a 'derived' entry has an empty name");
                    continue;
                }

                if (!seen.Add(name))
                {
                    errors.Add("duplicate derived name '" + name + "'");
                    continue;
                }

                var source = FindDerived(name);
                if (source == null)
                {
                    errors.Add("derived sprite '" + name + "' missing at "
                               + HudPreviewPaths.Full(HudPreviewPaths.DerivedFile(HudPreviewPaths.NamedAllFolder, name))
                               + " or "
                               + HudPreviewPaths.Full(
                                   HudPreviewPaths.DerivedFile(HudPreviewPaths.NamedFallbackFolder, name)));
                    continue;
                }

                File.Copy(source, HudPreviewPaths.Full(HudPreviewPaths.SpriteFolder + "/" + name + ".png"), true);
                var isOverride = cut.Contains(name);
                reports.Add(name + ": derived " + (isOverride ? "override" : "copy"));
                if (isOverride) overrides++;
                copied++;
            }

            return copied;
        }

        private static string FindDerived(string name)
        {
            var preferred = HudPreviewPaths.Full(HudPreviewPaths.DerivedFile(HudPreviewPaths.NamedAllFolder, name));
            if (File.Exists(preferred)) return preferred;

            var fallback = HudPreviewPaths.Full(HudPreviewPaths.DerivedFile(HudPreviewPaths.NamedFallbackFolder, name));
            return File.Exists(fallback) ? fallback : null;
        }

        // ------------------------------------------------------------------ importers

        /// <summary>
        ///     Imports every sprite PNG in ONE <c>StartAssetEditing</c>/<c>StopAssetEditing</c> batch.
        /// </summary>
        /// <remarks>
        ///     The files were just written, so each one is a new asset. Importing them one at a time re-scans the
        ///     folder after every file - hundreds of imports for a run that produces roughly 400 PNGs. The batch
        ///     defers all of it to the single <c>StopAssetEditing</c>.
        /// </remarks>
        private static void ImportSprites(List<string> errors)
        {
            var assets = SpritesOnDisk();
            if (assets.Count == 0) errors.Add("no sprite PNGs found in " + HudPreviewPaths.SpriteFolder);

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var assetPath in assets)
                    AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        /// <summary>
        ///     Applies the sprite settings to every PNG in a second batch, after the import batch has run.
        /// </summary>
        /// <remarks>
        ///     NOT <c>CharacterCreatorIconExtractor.ConfigureSpritesIn</c>. That one is correct for the character
        ///     creator but is not a general sprite setup: it leaves filtering, wrapping and compression at whatever
        ///     the previous importer had. These are pixel-exact UI crops that are drawn at their own size, so bilinear
        ///     filtering, clamped wrapping and no compression are part of the contract. Borders are cleared too, so a
        ///     sprite left 9-sliced by some earlier pass cannot inset the plate.
        /// </remarks>
        private static int ConfigureSprites(List<string> errors)
        {
            var assets = SpritesOnDisk();
            var configured = 0;

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var assetPath in assets)
                {
                    if (!ConfigureSprite(assetPath, errors)) continue;
                    configured++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            return configured;
        }

        private static bool ConfigureSprite(string assetPath, List<string> errors)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                errors.Add("no TextureImporter for " + assetPath);
                return false;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.spriteBorder = Vector4.zero;
            importer.SaveAndReimport();
            return true;
        }

        /// <summary>Every PNG currently in the sprite folder, as asset paths, sorted for a stable run.</summary>
        private static List<string> SpritesOnDisk()
        {
            var folder = HudPreviewPaths.Full(HudPreviewPaths.SpriteFolder);
            var assets = new List<string>();
            if (!Directory.Exists(folder)) return assets;

            foreach (var file in Directory.GetFiles(folder, "*.png"))
                assets.Add(HudPreviewPaths.SpriteFolder + "/" + Path.GetFileName(file));

            assets.Sort(System.StringComparer.Ordinal);
            return assets;
        }

        // ------------------------------------------------------------------ helpers

        private static void EnsureAssetFolder(string assetFolder)
        {
            if (string.IsNullOrEmpty(assetFolder) || AssetDatabase.IsValidFolder(assetFolder)) return;

            var parent = Path.GetDirectoryName(assetFolder);
            if (string.IsNullOrEmpty(parent)) return;

            EnsureAssetFolder(parent.Replace('\\', '/'));
            AssetDatabase.CreateFolder(parent.Replace('\\', '/'), Path.GetFileName(assetFolder));
        }
    }
}
