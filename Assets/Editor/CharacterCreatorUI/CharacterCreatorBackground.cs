using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Importer settings for the character creator's backdrop plate.
    /// </summary>
    /// <remarks>
    ///     THE PLATE HAS TO BE A SPRITE, AND IT WAS NOT. The texture shipped with <c>spriteImportMode: Multiple</c> and
    ///     an EMPTY sprite list - the default for a texture dropped into the project and never sliced - so the asset
    ///     had no <c>Sprite</c> sub-asset at all and there was nothing for a UI Image to be given. A background that
    ///     "could not be assigned" is exactly what that looks like from the panel's side.
    ///     <para>
    ///         The rest of the settings are the ones a full-screen UI plate needs, and each of them is a visible defect
    ///         if it is wrong: mipmaps blur a stretched UI texture at any scale other than 1:1, a non-POT scale
    ///         silently resizes the art, compression puts banding into a dark gradient, and a pivot or border left
    ///         over from sprite slicing offsets the whole plate.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorBackground
    {
        /// <summary>The backdrop texture, relative to the project root.</summary>
        public const string TexturePath = "Assets/02_Shared/Art/UI/charactercreatorbackground.png";

        [MenuItem("Tools/Character Creator/Configure Background Import")]
        public static void Apply()
        {
            var importer = AssetImporter.GetAtPath(TexturePath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning("[CharacterCreatorBackground] No texture importer at " + TexturePath);
                return;
            }

            // Single, not Multiple: this texture IS one image, and Multiple with no sprites is what produced an asset
            // that could not be referenced.
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;

            // The art's own scale, so the sprite's size in units is its size in pixels: a UI Image stretches it to the
            // panel either way, but every other number in this project is in art pixels.
            importer.spritePixelsPerUnit = 100f;
            importer.spritePivot = new Vector2(0.5f, 0.5f);
            importer.spriteBorder = Vector4.zero;

            // UI colour, full rect, and no scaling of any kind.
            importer.sRGBTexture = true;
            importer.alphaIsTransparency = true;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.Uncompressed;

            var settings = new TextureImporterPlatformSettings
            {
                name = "Standalone",
                overridden = true,
                maxTextureSize = 2048,
                format = TextureImporterFormat.RGBA32,
                textureCompression = TextureImporterCompression.Uncompressed
            };
            importer.SetPlatformTextureSettings(settings);

            importer.SaveAndReimport();
            Debug.Log("[CharacterCreatorBackground] Import configured: Single sprite, no mips, uncompressed, 2048 max.");
        }
    }
}
