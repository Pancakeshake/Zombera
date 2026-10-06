using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     The single owner of the two bars' background surface: the sheet it comes from and how its importer must
    ///     be configured.
    /// </summary>
    /// <remarks>
    ///     NOT A SLICED SHEET, AND THAT IS THE WHOLE DIFFERENCE. The tab and pause sheets are grids of buttons that
    ///     have to be measured, separated and named; this is one grunge material with no frame, no repeated element
    ///     and no alpha, so there is nothing to slice and <see cref="UiSheetSlicer" /> has nothing to say about it.
    ///     Running it through the slicer anyway would report a single tile and mean nothing.
    ///     <para>
    ///         IT IS STRETCHED TO EACH BAR rather than tiled at native scale. The texture is 2171x724, the top bar
    ///         is 1920x120, and the bottom bar runs between roughly 42 and 200 tall - so the vertical squeeze varies
    ///         from about 3.6x to 16x. That sounds worse than it looks: on a grunge material it reads as horizontal
    ///         grain, and it keeps the artist's whole composition, including the bright top edge that gives the bars
    ///         their form. Tiling at native size instead would show an arbitrary slice of a 724 px tall image and
    ///         repeat the grain at full contrast, competing with the buttons sitting on top of it.
    ///     </para>
    ///     <para>
    ///         THE BOTTOM BAR'S VARYING HEIGHT IS WHAT THAT COSTS. Because the surface follows the bar's rect, the
    ///         grain's density changes when the bar expands or collapses - at 42 px tall it is almost too fine to
    ///         read, at 200 px it is close to the top bar's. <c>Image.type = Tiled</c> is the fix if that shows: it
    ///         holds the grain at native size and lets the bar reveal more or less of it, at the cost of the two
    ///         bars no longer sharing a grain scale.
    ///     </para>
    /// </remarks>
    public static class WorldHudBarSurface
    {
        /// <summary>The bars' surface. This is the ONLY place its path is written down.</summary>
        public const string SheetPath = "Assets/02_Shared/Art/UI/Topbar.png";

        /// <summary>Name the imported sprite carries, which is the file name.</summary>
        public const string SpriteName = "Topbar";

        /// <summary>Ceiling the importer may not go below, or the sheet is silently crushed.</summary>
        /// <remarks>
        ///     4096 because the sheet is 2171 px wide and the sprite sheets' 2048 does not hold it - at that cap it
        ///     would be downscaled to fit, silently, since the inspector preview still draws the source.
        /// </remarks>
        public const int MaxTextureSize = 4096;

        private static Sprite _cached;

        /// <summary>
        ///     Writes the importer settings and returns the sprite, importing the file if it is brand new.
        /// </summary>
        /// <remarks>
        ///     IDEMPOTENT, and it has to be: the prefab patch that calls this can be re-run at any time, and the
        ///     sheet may not have been imported at all the first time. <c>ImportAsset</c> before asking for anything,
        ///     because a file that arrived moments ago has no importer yet.
        /// </remarks>
        public static Sprite Apply()
        {
            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceUpdate);

            if (AssetImporter.GetAtPath(SheetPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Bilinear;
                importer.maxTextureSize = MaxTextureSize;
                ClearCrushingPlatformOverride(importer);
                importer.SaveAndReimport();
            }

            _cached = null;
            return Sprite();
        }

        /// <summary>The imported sprite, or null if the sheet is missing or failed to import as one.</summary>
        public static Sprite Sprite()
        {
            if (_cached != null) return _cached;

            _cached = AssetDatabase.LoadAssetAtPath<Sprite>(SheetPath);
            return _cached;
        }

        /// <summary>
        ///     The sprite the bars are ACTUALLY wearing, read off the HUD rather than assumed from the path.
        /// </summary>
        /// <remarks>
        ///     A panel that is meant to match the bars must not look the texture up independently, or the two
        ///     can drift: retarget the bars and the panel silently keeps the old sheet. Reading it off the bar
        ///     makes the panel wrong only when the bars are wrong. The owned sheet is the fallback for the case
        ///     where neither bar has a sprite yet.
        /// </remarks>
        public static Sprite ResolveFromHud(GameObject hudRoot)
        {
            if (hudRoot != null)
            {
                var bottomBar = hudRoot.transform.Find("BottomBar");
                if (bottomBar != null)
                {
                    var image = bottomBar.GetComponent<Image>();
                    if (image != null && image.sprite != null) return image.sprite;
                }

                var topBar = hudRoot.transform.Find("TopBar");
                if (topBar != null)
                {
                    var image = topBar.GetComponent<Image>();
                    if (image != null && image.sprite != null) return image.sprite;
                }
            }

            return Sprite();
        }

        /// <summary>
        ///     Drops a per-platform max-size override that would crush the sheet below its native size.
        /// </summary>
        /// <remarks>
        ///     The same guard the button sheets carry, for the same reason: an override of 128 once crushed a
        ///     1774x887 plate on the settings page into a hard-edged dark band that read as a shader fault.
        /// </remarks>
        private static void ClearCrushingPlatformOverride(TextureImporter importer)
        {
            var platform = importer.GetPlatformTextureSettings("DefaultTexturePlatform");
            if (!platform.overridden) return;
            if (platform.maxTextureSize >= importer.maxTextureSize) return;

            var was = platform.maxTextureSize;
            platform.overridden = false;
            importer.SetPlatformTextureSettings(platform);

            Debug.LogWarning("[WorldHudBarSurface] cleared a DefaultTexturePlatform max-size override of " + was
                             + " on " + SheetPath + "; it would have crushed the sheet.");
        }
    }
}
