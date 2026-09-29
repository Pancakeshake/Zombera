using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     The slider tile: the one part of the atlas that is a picture of a finished control rather than a piece.
    /// </summary>
    /// <remarks>
    ///     SPLIT OUT OF THE MAIN FILE TO KEEP BOTH UNDER THE FILE-SIZE RULE. Nothing here is used by any other part
    ///     of the extraction - it runs for exactly one tile name, writes three files, and sets two 9-slice borders on
    ///     them - so it is a pass of its own in everything but name.
    /// </remarks>
    public static partial class CharacterCreatorIconExtractor
    {
        /// <summary>
        ///     The slider tile the UI is built from. The sheet draws five, differing only in how saturated the fill
        ///     gradient is: 0-2 are the gold ones and 3-4 are a desaturated bronze.
        /// </summary>
        private const string SliderTile = "Slider_Track_0";

        /// <summary>
        ///     Width of the rounded end cap on the slider's groove and fill, in the art's own pixels.
        /// </summary>
        /// <remarks>
        ///     Used as the 9-slice border, so it has to fit inside the shortest piece either sprite is cut to. The
        ///     groove is two mirrored halves and the fill is the run up to the knob, both comfortably wider than this.
        /// </remarks>
        private const int SliderCap = 18;

        /// <summary>
        ///     Pixels discarded either side of the knob when the tile is cut apart.
        /// </summary>
        /// <remarks>
        ///     THE KNOB HAS AN OUTLINE AND A SHADOW, so cutting flush against its measured columns takes that dark
        ///     edging with the cut. On the fill it draws as a bracket at the end of every bar; on the groove, whose
        ///     left half is a mirror of its right, it lands in the middle and shows as a seam with a notch in it.
        ///     Measured at about five pixels, so this clears it with room to spare.
        /// </remarks>
        private const int SliderKnobMargin = 7;

        /// <summary>
        ///     Splits the slider tile into a groove, a fill and a knob, and reports how many files it wrote.
        /// </summary>
        /// <remarks>
        ///     THE TILE IS A PICTURE OF A SLIDER AT ONE VALUE. It draws the dark rounded groove, the gold gradient that
        ///     fills it, and the cream knob - all three flat, with the knob at a fixed 43% along. A uGUI
        ///     <c>Slider</c> supplies its own fill and its own moving knob, so the art has to come apart or the
        ///     stationary knob is drawn underneath the moving one.
        ///     <para>
        ///         THE KNOB IS FOUND BY COLOUR, NOT BY OFFSET. It is the only part of the tile that is pale - bright
        ///         AND close to neutral - while the fill is a saturated gold and the groove is dark. Scanning for pale
        ///         columns finds it without a magic number, which matters because a re-export moves it and a hardcoded
        ///         cut would silently start slicing the gradient in half.
        ///     </para>
        ///     <para>
        ///         THE GROOVE IS REBUILT FROM ITS OWN RIGHT HALF, mirrored and joined. Only the groove to the right of
        ///         the knob is visible in the art - everything left of the knob is covered by the fill - so its left
        ///         cap does not exist as pixels. Mirroring the half that does exist gives both caps from real art with
        ///         nothing invented.
        ///     </para>
        ///     <para>
        ///         The fill keeps its full tile height and starts at the tile's left edge, so the groove's left cap
        ///         comes with it and the gradient lands where the art puts it. Its 9-slice border is the left cap only:
        ///         the right edge is cut square on purpose, because the knob sits over it.
        ///     </para>
        /// </remarks>
        private static int SplitSliderTrack(Texture2D pixels, Rect rect)
        {
            var x = Mathf.Clamp(Mathf.RoundToInt(rect.x), 0, Mathf.Max(0, pixels.width - 1));
            var y = Mathf.Clamp(Mathf.RoundToInt(rect.y), 0, Mathf.Max(0, pixels.height - 1));
            var w = Mathf.Min(Mathf.RoundToInt(rect.width), pixels.width - x);
            var h = Mathf.Min(Mathf.RoundToInt(rect.height), pixels.height - y);
            if (w <= 0 || h <= 0) return 0;

            var block = pixels.GetPixels(x, y, w, h); // row 0 is the BOTTOM of the tile

            var knobFirst = -1;
            var knobLast = -1;
            for (var col = 0; col < w; col++)
            {
                if (PaleShare(block, w, h, col) < 0.5f) continue;
                if (knobFirst < 0) knobFirst = col;
                knobLast = col;
            }

            if (knobFirst < 0 || knobLast - knobFirst < 8)
            {
                Debug.LogWarning("[CharacterCreatorIconExtractor] " + SliderTile
                                 + ": no pale knob found, so the slider art was left whole.");
                return 0;
            }

            var wrote = 0;
            var knobW = knobLast - knobFirst + 1;

            // The knob's own rows, so the handle sprite is the knob and not the tile's full height.
            var rowFirst = -1;
            var rowLast = -1;
            for (var row = 0; row < h; row++)
            {
                if (PaleShareInRow(block, w, h, row, knobFirst, knobW) < 0.5f) continue;
                if (rowFirst < 0) rowFirst = row;
                rowLast = row;
            }

            if (rowFirst < 0) rowFirst = 0;
            if (rowLast < 0) rowLast = h - 1;

            if (Write(pixels, pixels.width,
                      new Rect(x + knobFirst, y + rowFirst, knobW, rowLast - rowFirst + 1),
                      PanelsDir + "/Slider_Handle.png"))
                wrote++;

            // The fill: everything left of the knob, at full tile height, so the groove's left cap travels with it.
            // Stopped short of the knob so the knob's own outline is not carried onto the end of every bar.
            var fillWidth = Mathf.Max(SliderCap * 2, knobFirst - SliderKnobMargin);
            if (Write(pixels, pixels.width, new Rect(x, y, fillWidth, h), PanelsDir + "/Slider_Fill.png")) wrote++;

            wrote += WriteGroove(block, w, h, knobLast + 1 + SliderKnobMargin);

            Debug.Log("[CharacterCreatorIconExtractor] Slider split: knob at columns " + knobFirst + ".." + knobLast
                      + " and rows " + rowFirst + ".." + rowLast + " of " + w + "x" + h + ".");
            return wrote;
        }

        /// <summary>
        ///     Writes the groove as the tile's right half, mirrored and joined to itself.
        /// </summary>
        private static int WriteGroove(Color[] block, int w, int h, int cut)
        {
            var segW = w - cut;
            if (segW < SliderCap * 2) return 0;

            var grooveW = segW * 2;
            var groove = new Color[grooveW * h];

            for (var col = 0; col < grooveW; col++)
            {
                // Mirror the first half so its far end becomes the groove's LEFT cap, then lay the original half
                // down unchanged so its own far end is the right cap.
                var srcCol = col < segW ? cut + segW - 1 - col : cut + col - segW;
                for (var row = 0; row < h; row++) groove[row * grooveW + col] = block[row * w + srcCol];
            }

            Texture2D texture = null;
            try
            {
                texture = new Texture2D(grooveW, h, TextureFormat.RGBA32, false);
                texture.SetPixels(groove);
                texture.Apply();
                File.WriteAllBytes(PanelsDir + "/Slider_Groove.png", texture.EncodeToPNG());
                return 1;
            }
            catch (IOException e)
            {
                Debug.LogWarning("[CharacterCreatorIconExtractor] Could not write the slider groove: " + e.Message);
                return 0;
            }
            finally
            {
                if (texture != null) Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        ///     The share of a column's opaque pixels that are pale - bright and close to neutral.
        /// </summary>
        /// <remarks>
        ///     PALE, NOT BRIGHT. The fill's gold is bright too, so brightness alone cannot separate the knob from the
        ///     gradient it sits on; what separates them is that the knob is nearly grey and the gold is not.
        /// </remarks>
        private static float PaleShare(Color[] block, int w, int h, int col)
        {
            return PaleShareInRow(block, w, h, -1, col, 1);
        }

        /// <summary>
        ///     The same share along a row, or down a single column when <paramref name="row" /> is negative.
        /// </summary>
        private static float PaleShareInRow(Color[] block, int w, int h, int row, int colFirst, int colCount)
        {
            var opaque = 0;
            var pale = 0;

            var count = row < 0 ? h : colCount;
            for (var i = 0; i < count; i++)
            {
                var c = row < 0 ? block[i * w + colFirst] : block[row * w + colFirst + i];
                if (c.a < 0.5f) continue;

                opaque++;
                var max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                var min = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                var luminance = (0.299f * c.r + 0.587f * c.g + 0.114f * c.b) * 255f;
                if (luminance >= 200f && (max - min) * 255f <= 45f) pale++;
            }

            return opaque > 0 ? pale / (float)opaque : 0f;
        }

        /// <summary>
        ///     Rows taken by a chevron at each end of the scrollbar's track tile.
        /// </summary>
        /// <remarks>
        ///     Measured down the tile's centre column: the chevrons and their plates occupy rows 0-26 and 128-151, and
        ///     everything between is flat channel at a constant luminance. The tile is only 151 tall and the bar it is
        ///     drawn into is several hundred, so without this border the chevrons are stretched into long spikes - the
        ///     track has to be sliced vertically even though it is drawn at its own width.
        /// </remarks>
        private const int ScrollbarChevron = 26;

        /// <summary>
        ///     Rows painted either side of the scrollbar handle's measured band, to take its outline with it.
        /// </summary>
        /// <remarks>
        ///     The handle is found by brightness, so its antialiased edge sits just outside the rows that were measured.
        ///     See the paint-out in <c>SplitScrollbar</c>.
        /// </remarks>
        private const int HandleTrim = 4;

        /// <summary>
        ///     Gives the scrollbar's track a vertical 9-slice, so its chevrons stay at the ends.
        /// </summary>
        private static void ApplyScrollbarTrackBorder()
        {
            SetBorder(PanelsDir + "/Scrollbar_Track.png", new Vector4(0f, ScrollbarChevron, 0f, ScrollbarChevron));
        }

        /// <summary>
        ///     Gives the groove and the fill their 9-slice borders, so the rounded caps stay round when stretched.
        /// </summary>
        /// <remarks>
        ///     WITHOUT THIS THE CAPS SMEAR. Both sprites are much narrower than the row they are drawn across, and a
        ///     sliced image left on <c>Simple</c> scales its whole width - which turns an 18-pixel rounded end into a
        ///     100-pixel long curve. The border is what pins the cap at the art's own size and stretches only the
        ///     middle.
        ///     <para>
        ///         The fill gets a LEFT border and nothing else, deliberately: its right edge is a straight cut where
        ///         the knob was removed, and it belongs under the knob, so stretching it is correct.
        ///     </para>
        ///     <para>
        ///         RUNS AFTER THE REFRESH. The importer for a file that has just been written to disk does not exist
        ///         until the AssetDatabase has seen it, so setting the border any earlier silently does nothing.
        ///     </para>
        /// </remarks>
        private static void ApplySliderBorders()
        {
            SetBorder(PanelsDir + "/Slider_Groove.png", new Vector4(SliderCap, 0f, SliderCap, 0f));
            SetBorder(PanelsDir + "/Slider_Fill.png", new Vector4(SliderCap, 0f, 0f, 0f));
        }

        private static void SetBorder(string assetPath, Vector4 border)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;

            if (importer.spriteBorder == border) return;

            importer.spriteBorder = border;
            importer.SaveAndReimport();
        }
    }
}
