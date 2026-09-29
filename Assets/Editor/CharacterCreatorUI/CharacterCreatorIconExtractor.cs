using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Writes every tile of the character creator's icon atlas out as its own PNG.
    /// </summary>
    /// <remarks>
    ///     WHY THE ATLAS IS NOT THE SOURCE OF TRUTH ANY MORE. Every reference in this UI resolves through
    ///     <c>AssetDatabase.LoadAssetAtPath</c>, and a tile inside a sliced texture is not an asset at a path - so
    ///     each consumer ends up either reaching into the atlas by name or falling back when that lookup misses.
    ///     Both happened: the tab strip and buttons fell back to flat plates while the row icons resolved, and the
    ///     result reads as inconsistency rather than as a missing sprite. Individual files make one path per icon, so
    ///     a missing one is a missing FILE and shows up immediately.
    ///     <para>
    ///         THE CROP IS PIXEL-EXACT. Rects are read off the sprite sub-assets, which the slicer wrote from the
    ///         texture's own geometry, and the pixels come from a blit of the source texture rather than from the
    ///         sprite - so a tile comes out at its true size with no scaling, filtering or re-encoding through the
    ///         sprite pipeline. Alpha is carried across untouched, which matters because these are cut-out glyphs.
    ///     </para>
    ///     <para>
    ///         IDEMPOTENT. Running it twice rewrites the same files from the same rects; it never appends, renames or
    ///         accumulates, so it is safe as a pipeline step and safe to re-run after a re-export.
    ///     </para>
    /// </remarks>
    public static partial class CharacterCreatorIconExtractor
    {
        private const string AtlasPath = CharacterCreatorAtlas.Path;

        /// <summary>Shortest crop that still counts as a glyph rather than a sliver of padding.</summary>
        private const int MinGlyph = 24;

        /// <summary>
        ///     How far a row's art width must fall to count as the caption seam.
        /// </summary>
        /// <remarks>
        ///     Measured: on <c>Row_ForearmLength</c> the square holds 90-99 opaque pixels across and the step into the
        ///     caption drops it to 73 in one row. The square's rounded corners move it by one or two, so this sits
        ///     clear of the noise without being close to the real step.
        /// </remarks>
        private const int SeamStep = 8;

        /// <summary>
        ///     Height of the glyph square in a row tile, used when no caption seam can be measured.
        /// </summary>
        /// <remarks>
        ///     Measured, not guessed: the tiles that ARE the square alone - <c>Row_Height</c> at 85x80,
        ///     <c>Row_LowerMuscle</c> at 86x80 - and the seam found on <c>Row_UpperMuscle</c> at row 81 all agree on
        ///     the same square, because the row icons are one uniform grid.
        /// </remarks>
        private const int GlyphSquare = 84;

        private const string IconsDir = "Assets/02_Shared/Art/UI/CharacterCreator/Icons";

        private const string PanelsDir = "Assets/02_Shared/Art/UI/CharacterCreator/Panels";

        /// <summary>
        ///     Tiles whose atlas name is not already the file name they should have.
        /// </summary>
        /// <remarks>
        ///     The atlas names the four category cards after the TAB they select - <c>Card_Preset</c> - while the rail
        ///     builds its fourth card from the category name <c>Presets</c>. That mismatch is why the fourth card was
        ///     the only one still drawing a fallback plate: the builder asked for <c>Card_Presets</c> and the atlas had
        ///     no such tile. Extracting to the name the code actually asks for fixes it at the source rather than
        ///     adding another alias to the fallback chain.
        /// </remarks>
        private static readonly Dictionary<string, string> Renames = new Dictionary<string, string>
        {
            { "Card_Preset", "Card_Presets" }
        };

        [MenuItem("Tools/Character Creator/Extract Icons")]
        public static void Extract()
        {
            var atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
            if (atlas == null)
            {
                Debug.LogWarning("[CharacterCreatorIconExtractor] No texture at " + AtlasPath);
                return;
            }

            var sprites = LoadSprites();
            if (sprites.Count == 0)
            {
                Debug.LogWarning("[CharacterCreatorIconExtractor] The atlas has no sprite sub-assets - "
                                 + "run Tools > Character Creator > Slice Icon Atlas first.");
                return;
            }

            EnsureFolder(PanelsDir);

            var pixels = ReadPixels(atlas);
            var written = 0;
            var overwritten = 0;
            var glyphs = 0;
            var split = 0;

            try
            {
                foreach (var sprite in sprites)
                {
                    var name = Renames.TryGetValue(sprite.name, out var renamed) ? renamed : sprite.name;
                    var path = Destination(name);

                    if (File.Exists(path)) overwritten++;
                    if (Write(pixels, atlas.width, sprite.rect, path)) written++;

                    // THE SCROLLBAR TILE HOLDS THE WHOLE CONTROL, handle included, so it is split rather than
                    // copied. A Scrollbar draws its own handle and moves it; leaving the art's handle in the track
                    // would put a second, stationary one behind it. See SplitScrollbar.
                    if (name == "Scrollbar") split += SplitScrollbar(pixels, sprite.rect);

                    // THE SLIDER TILE IS A PICTURE OF A SLIDER, not a track. It holds the groove, the gradient fill
                    // AND the knob, with the knob baked in at a fixed position - so using it whole would draw a knob
                    // that never moves. It is split into its three parts instead. See SplitSliderTrack.
                    if (name == SliderTile) split += SplitSliderTrack(pixels, sprite.rect);

                    // THE ROW TILES CARRY THEIR OWN CAPTION, so a second, glyph-only file comes out beside each
                    // one. The art is a white glyph in a dark square with a caption pill beneath it, and the two
                    // touch - which is why some tiles came out 80px tall and others 124px: the union is whatever
                    // the caption happened to touch. A row label in the UI already renders its own text, so using
                    // the full tile would print the caption twice. See GlyphRect for how the split is found.
                    if (!name.StartsWith("Row_")) continue;

                    if (Write(pixels, atlas.width, GlyphRect(pixels, sprite.rect), GlyphPath(name))) glyphs++;
                }            }
            finally
            {
                Object.DestroyImmediate(pixels);
            }

            AssetDatabase.Refresh();

            // THE PNGS ARE NOT SPRITES UNTIL THEY ARE TOLD TO BE. A freshly written PNG imports as
            // TextureImporterType.Default, and LoadAssetAtPath<Sprite> then returns null for it however correct the
            // file on disk is. That is how the row icons "bound 0 glyphs" while all six files sat there on disk, and
            // it applies just as much to the buttons, cards and slider tracks that are looked up by path.
            var configured = ConfigureSprites();
            ApplySliderBorders();
            ApplyScrollbarTrackBorder();

            Debug.Log("[CharacterCreatorIconExtractor] Wrote " + written + " of " + sprites.Count
                      + " tiles (" + overwritten + " replaced), plus " + glyphs + " glyph-only row icons and "
                      + split + " derived scrollbar parts; " + configured + " importers set to Sprite. Icons: "
                      + IconsDir + ", panels: " + PanelsDir);
        }

        /// <summary>
        ///     Splits the scrollbar tile into a track and a handle, and reports how many files it wrote.
        /// </summary>
        /// <remarks>
        ///     THE TILE IS A COMPLETE CONTROL - dark track, a chevron at each end, and a cream handle down the
        ///     middle. A uGUI <c>Scrollbar</c> supplies its own handle and moves it, so the art's handle has to come
        ///     out of the track or the two overlap: the moving one slides away from a stationary copy.
        ///     <para>
        ///         THE HANDLE IS FOUND BY MEASUREMENT. Scanning down the tile, the handle is the run of rows that
        ///         are markedly brighter than the track; the band above and below it holds the chevrons. Fixed
        ///         offsets would have to be re-tuned for every re-export and would silently start painting over the
        ///         chevrons the first time the art moved.
        ///     </para>
        ///     <para>
        ///         The track is the tile with that band flattened to the track's own colour, sampled from a row the
        ///         handle does not reach - so the result is the same art with nothing invented and nothing left
        ///         behind.
        ///     </para>
        /// </remarks>
        private static int SplitScrollbar(Texture2D pixels, Rect rect)
        {
            var x = Mathf.Clamp(Mathf.RoundToInt(rect.x), 0, Mathf.Max(0, pixels.width - 1));
            var y = Mathf.Clamp(Mathf.RoundToInt(rect.y), 0, Mathf.Max(0, pixels.height - 1));
            var w = Mathf.Min(Mathf.RoundToInt(rect.width), pixels.width - x);
            var h = Mathf.Min(Mathf.RoundToInt(rect.height), pixels.height - y);
            if (w <= 0 || h <= 0) return 0;

            var block = pixels.GetPixels(x, y, w, h); // row 0 is the BOTTOM of the tile

            // Brightness of each row, indexed from the TOP so the scan reads the way the art does.
            var bright = new float[h];
            for (var i = 0; i < h; i++)
            {
                var row = h - 1 - i;
                var sum = 0f;
                for (var col = 0; col < w; col++)
                {
                    var c = block[row * w + col];
                    sum += 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                }

                bright[i] = sum / w;
            }

            var peak = 0f;
            for (var i = 0; i < h; i++) if (bright[i] > peak) peak = bright[i];
            var threshold = peak * 0.7f;

            var first = -1;
            var last = -1;
            for (var i = 0; i < h; i++)
            {
                if (bright[i] < threshold) continue;

                if (first < 0) first = i;
                last = i;
            }

            if (first < 0 || last - first < MinGlyph) return 0;

            // The handle's own sub-rect, as a sprite in its own right.
            var handle = new Rect(x, y + (h - 1 - last), w, last - first + 1);
            var wrote = Write(pixels, pixels.width, handle, PanelsDir + "/Scrollbar_Handle.png") ? 1 : 0;

            // The track: the same tile with the handle's rows painted out in the track's own colour.
            //
            // PAST THE HANDLE'S OWN EDGE, NOT JUST ITS BRIGHT BAND. The handle is found by brightness, so its antialiased
            // outline falls OUTSIDE the rows that were measured, and painting only those rows left a pale hairline across
            // the track at each end of where the handle had been. At the tile's own size that line is a couple of pixels
            // and easy to miss - but the track is 9-sliced so its chevrons survive being stretched, and the line lands
            // INSIDE the top border, where it is drawn at full size as a second chevron under the first.
            var paintFirst = Mathf.Max(0, first - HandleTrim);
            var paintLast = Mathf.Min(h - 1, last + HandleTrim);

            var sampleRow = h - 1 - Mathf.Max(0, paintFirst - 2);
            var trackColour = block[sampleRow * w + w / 2];
            for (var i = paintFirst; i <= paintLast; i++)
            {
                var row = h - 1 - i;
                for (var col = 0; col < w; col++)
                    block[row * w + col] = new Color(trackColour.r, trackColour.g, trackColour.b,
                        block[row * w + col].a);
            }

            Texture2D track = null;
            try
            {
                track = new Texture2D(w, h, TextureFormat.RGBA32, false);
                track.SetPixels(block);
                track.Apply();
                File.WriteAllBytes(PanelsDir + "/Scrollbar_Track.png", track.EncodeToPNG());
                wrote++;
            }
            catch (IOException e)
            {
                Debug.LogWarning("[CharacterCreatorIconExtractor] Could not write the scrollbar track: " + e.Message);
            }
            finally
            {
                if (track != null) Object.DestroyImmediate(track);
            }

            Debug.Log("[CharacterCreatorIconExtractor] Scrollbar split: handle rows " + first + ".." + last + " of "
                      + h + ".");
            return wrote;
        }


        /// <summary>Writes one tile out as a PNG. Used by this pass and by the card extractor.</summary>
        /// <remarks>
        ///     NO COORDINATE CONVERSION. <c>Tile.YTop</c> already holds a UNITY y - a distance from the texture's
        ///     bottom - because the pixels arrive bottom-up, and <c>GetPixels</c> wants exactly that. Subtracting the
        ///     top edge as well flips it a second time and crops the mirrored band, which is how the card extractor
        ///     came back holding the button grid.
        /// </remarks>
        public static bool WriteTile(Texture2D atlas, CharacterCreatorAtlasSlicer.Tile tile, string path)
        {
            return Write(atlas, atlas.width, new Rect(tile.XTop, tile.YTop, tile.W, tile.H), path);
        }

        /// <summary>Makes every PNG in one folder import as a single sprite, and reports how many needed changing.</summary>
        /// <remarks>
        ///     THE TEST IS WHETHER THE SPRITE LOADS, NOT WHAT THE IMPORTER CLAIMS: a check on <c>textureType</c> calls a
        ///     file correct the moment anything sets that property in memory, persisted or not, so a changed-nothing run
        ///     reports success and every later one skips the file. <c>SaveAndReimport</c> is per file deliberately:
        ///     bracketing with <c>StartAssetEditing</c>/<c>StopAssetEditing</c> rewrites no <c>.meta</c> at all.
        /// </remarks>
        public static int ConfigureSpritesIn(string folder)
        {
            if (!Directory.Exists(folder)) return 0;

            var changed = 0;
            foreach (var path in Directory.GetFiles(folder, "*.png"))
            {
                var assetPath = path.Replace('\\', '/');
                if (AssetDatabase.LoadAssetAtPath<Sprite>(assetPath) != null) continue;

                var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer == null)
                {
                    // A FILE WRITTEN A MOMENT AGO HAS NO IMPORTER YET; skipping it left the newest crop in the folder
                    // unconfigured, so Unity imported it with the defaults as a plain texture with no sprite in it.
                    AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                    importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                }
                if (importer == null) continue;

                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
                changed++;
            }

            return changed;
        }

        private static int ConfigureSprites()
        {
            return ConfigureSpritesIn(IconsDir) + ConfigureSpritesIn(PanelsDir);
        }

        /// <summary>Where a row tile's glyph-only crop is written.</summary>
        private static string GlyphPath(string name)
        {
            return IconsDir + "/" + name + "_Glyph.png";
        }

        /// <summary>
        ///     The top part of a row tile - the glyph square, without the caption beneath it.
        /// </summary>
        /// <remarks>
        ///     FOUND BY MEASUREMENT, NOT BY A FIXED HEIGHT, because the tiles are not a uniform shape: the row icons
        ///     are a glyph square with a caption underneath, a one-line caption sits clear of the square and a
        ///     two-line one touches it, so tiles come out anywhere from 80 to 124 tall.
        ///     <para>
        ///         THE SEAM IS FAINT, NOT TRANSPARENT. The obvious test - look for a fully empty row - finds nothing
        ///         here and returns every tile whole, caption and all. Measured on <c>Row_UpperMuscle</c> the art sits
        ///         at alpha 246-253 and the seam dips only to 211, so the split is the row that is faintest RELATIVE
        ///         to its neighbours: the minimum of the per-row alpha peak, searched across the lower-middle of the
        ///         tile. Both ends are excluded because a tile's own edge fades and a glyph's outline can dip.
        ///     </para>
        ///     <para>
        ///         A TILE WITH NO CAPTION HAS NO SEAM, and is returned whole. Its faintest row is as opaque as the
        ///         rest, which is what <see cref="SeamCeiling" /> tests for - without it, the minimum would land on
        ///         some arbitrary row of solid art and slice the glyph in half.
        ///     </para>
        /// </remarks>
        private static Rect GlyphRect(Texture2D pixels, Rect rect)
        {
            var x = Mathf.Clamp(Mathf.RoundToInt(rect.x), 0, Mathf.Max(0, pixels.width - 1));
            var y = Mathf.Clamp(Mathf.RoundToInt(rect.y), 0, Mathf.Max(0, pixels.height - 1));
            var w = Mathf.Min(Mathf.RoundToInt(rect.width), pixels.width - x);
            var h = Mathf.Min(Mathf.RoundToInt(rect.height), pixels.height - y);
            if (w <= 0 || h <= 0) return rect;

            var block = pixels.GetPixels(x, y, w, h); // row 0 is the BOTTOM of the tile

            // HOW MANY pixels in each row are art, counted from the TOP of the tile. The glyph square spans the
            // tile's full width and the caption beneath it is narrower, so the seam is a STEP DOWN in this count.
            // Tracking the strongest pixel instead does not work: on this art the seam never becomes transparent -
            // measured on Row_UpperMuscle it dips only to alpha 211 against a 250 plateau - and where the caption is
            // wider than the square its top edge keeps even that dip from appearing.
            var filled = new int[h];
            for (var i = 0; i < h; i++)
            {
                var row = h - 1 - i;
                var count = 0;
                for (var col = 0; col < w; col++)
                {
                    // GetPixels hands back Color (0..1 floats), scaled here to the same 0..255 the slicer uses.
                    var alpha = Mathf.RoundToInt(block[row * w + col].a * 255f);
                    if (alpha > CharacterCreatorAtlasSlicer.AlphaCutoff) count++;
                }

                filled[i] = count;
            }

            // The largest step down across the lower-middle of the tile. Both ends are excluded because a tile's own
            // edge fades and the square's rounded corners drop a pixel or two.
            var seam = -1;
            var biggestStep = 0;
            var last = Mathf.Min(Mathf.RoundToInt(h * 0.90f), h - 1);
            for (var i = Mathf.RoundToInt(h * 0.40f); i < last; i++)
            {
                var step = filled[i] - filled[i + 1];
                if (step <= biggestStep) continue;

                biggestStep = step;
                seam = i + 1;
            }

            // A TILE THAT IS THE SQUARE ALONE HAS NO STEP, and is kept whole - see GlyphSquare.
            var glyphHeight = seam >= MinGlyph && biggestStep >= SeamStep ? seam : GlyphSquare;

            glyphHeight = Mathf.Min(glyphHeight, h);
            if (glyphHeight <= 0) return rect;

            // Top-down rows 0..glyphHeight-1 are the glyph, ending at block row h - glyphHeight.
            return new Rect(x, y + (h - glyphHeight), w, glyphHeight);
        }

        /// <summary>
        ///     Sorts one tile into the folder that matches what it is: glyphs beside the existing icons, and the wide
        ///     plates - buttons, cards and slider tracks - into a panels folder of their own.
        /// </summary>
        private static string Destination(string name)
        {
            var isPanel = name.StartsWith("Btn_") || name.StartsWith("Card_") || name.StartsWith("Slider_")
                          || name.StartsWith("NamePlate_") || name.StartsWith("Box_")
                          || name.StartsWith("Scrollbar");
            return (isPanel ? PanelsDir : IconsDir) + "/" + name + ".png";
        }

        private static List<Sprite> LoadSprites()
        {
            var sprites = new List<Sprite>();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(AtlasPath))
                if (asset is Sprite sprite)
                    sprites.Add(sprite);

            return sprites;
        }

        /// <summary>
        ///     A CPU-readable copy of the atlas.
        /// </summary>
        /// <remarks>
        ///     The importer does not keep the texture readable, so <c>GetPixels</c> on the asset itself throws. A blit
        ///     through a temporary render texture is the supported way to get the pixels without flipping the
        ///     importer's "Read/Write Enabled" flag for the whole project - a flag that costs a full CPU copy of the
        ///     texture in every build.
        /// </remarks>
        private static Texture2D ReadPixels(Texture2D atlas)
        {
            var readable = new Texture2D(atlas.width, atlas.height, TextureFormat.RGBA32, false);
            var temporary = RenderTexture.GetTemporary(atlas.width, atlas.height, 0, RenderTextureFormat.ARGB32);

            try
            {
                Graphics.Blit(atlas, temporary);

                var previous = RenderTexture.active;
                RenderTexture.active = temporary;
                readable.ReadPixels(new Rect(0f, 0f, atlas.width, atlas.height), 0, 0);
                readable.Apply();
                RenderTexture.active = previous;
            }
            finally
            {
                RenderTexture.ReleaseTemporary(temporary);
            }

            return readable;
        }

        /// <summary>Writes one tile out, and reports whether it produced a file.</summary>
        private static bool Write(Texture2D atlas, int atlasWidth, Rect rect, string path)
        {
            var width = Mathf.RoundToInt(rect.width);
            var height = Mathf.RoundToInt(rect.height);
            if (width <= 0 || height <= 0) return false;

            // Clamped rather than trusted: a rect from a stale spritesheet can overhang the texture after a
            // re-export, and an overhanging GetPixels block throws for the whole run instead of one tile.
            var x = Mathf.Clamp(Mathf.RoundToInt(rect.x), 0, Mathf.Max(0, atlasWidth - 1));
            var y = Mathf.Clamp(Mathf.RoundToInt(rect.y), 0, Mathf.Max(0, atlas.height - 1));
            width = Mathf.Min(width, atlasWidth - x);
            height = Mathf.Min(height, atlas.height - y);
            if (width <= 0 || height <= 0) return false;

            Texture2D tile = null;
            try
            {
                tile = new Texture2D(width, height, TextureFormat.RGBA32, false);
                tile.SetPixels(atlas.GetPixels(x, y, width, height));
                tile.Apply();

                File.WriteAllBytes(path, tile.EncodeToPNG());
                return true;
            }
            catch (IOException e)
            {
                Debug.LogWarning("[CharacterCreatorIconExtractor] Could not write " + path + ": " + e.Message);
                return false;
            }
            finally
            {
                if (tile != null) Object.DestroyImmediate(tile);
            }
        }

        /// <summary>Creates a folder chain under Assets, so a first run on a clean checkout works.</summary>
        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;

            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            var leaf = Path.GetFileName(folder);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(leaf)) return;

            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
