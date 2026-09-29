using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Takes the four category cards - and only those - out of the second icon sheet.
    /// </summary>
    /// <remarks>
    ///     A SECOND SHEET, AND A DIFFERENT KIND OF ONE. <c>charactercreatoricons.png</c> is a cut-out, so the slicer
    ///     keys off its alpha channel. This one is FULLY OPAQUE with the transparency checkerboard baked into the
    ///     pixels as flat grey, so keying on alpha marks the entire image as art and returns it as one tile. It is
    ///     sliced by background COLOUR instead - see <see cref="CharacterCreatorAtlasSlicer.Measure" />, which already
    ///     supports that and measures the backdrop rather than assuming it.
    ///     <para>
    ///         ONLY THE CARDS ARE TAKEN. The sheet also carries buttons, gender tiles, row icons, portraits and dice,
    ///         all of which the first atlas already supplies; re-extracting them would replace art that is already
    ///         wired up with art that has been re-drawn, which is a much larger change than the one asked for.
    ///     </para>
    ///     <para>
    ///         EIGHT TILES, IN TWO ROWS OF FOUR. The upper row is the unselected card and the lower is the same four
    ///         in gold, which is what the rail shows for the current category. Which row is gold is MEASURED - the
    ///         warmer row wins - rather than assumed from the order, so a sheet that ever draws them the other way up
    ///         does not silently swap selected for idle.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorCardExtractor
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/CharacterCreatoricon2.png";

        public const string ReportPath = "artifacts/character-creator/card-sheet-tiles.txt";

        private const string OutputDir = "Assets/02_Shared/Art/UI/CharacterCreator/Icons";

        /// <summary>The four categories, left to right as the sheet draws them.</summary>
        private static readonly string[] Categories = { "Body", "Hair", "Skin", "Presets" };

        /// <summary>Rows of the sheet the cards occupy, as a fraction of its height.</summary>
        private const float BandTop = 0.68f;

        /// <summary>Left-hand share of the sheet the cards occupy.</summary>
        private const float BandRight = 0.62f;

        /// <summary>
        ///     Smallest thing in the card band that is a card.
        /// </summary>
        /// <remarks>
        ///     MEASURED. The eight cards come out between 21,000 and 24,000 pixels and nothing else in the band comes
        ///     near - the next largest is a few hundred, which is a caption fragment. A floor well below the cards and
        ///     well above the fragments keeps the band's contents unambiguous.
        /// </remarks>
        private const int MinCardArea = 10000;

        /// <summary>Backdrop test: bright and colourless is the checker, anything else is art.</summary>
        private const float BackdropLuminance = 200f;

        private const int BackdropSaturation = 40;

        /// <summary>
        ///     How much of the sheet must be transparent before alpha is trusted as the key.
        /// </summary>
        /// <remarks>
        ///     The same floor the slicer uses for the first atlas. A sheet that is nearly all opaque has an alpha
        ///     channel that is present but carries no information - the usual result of exporting a flattened image -
        ///     and keying on it would mark the whole sheet as art.
        /// </remarks>
        private const float AlphaShare = 0.02f;

        /// <summary>
        ///     Height of the band that decides which row a tile belongs to.
        /// </summary>
        /// <remarks>
        ///     Wide enough to absorb the pixel or two of drift between cards drawn in the same row, and far narrower
        ///     than the gap between rows - the cards are 100 tall and their rows sit 112 apart. The slicer groups the
        ///     same way when it orders its own output.
        /// </remarks>
        private const int RowBand = 24;

        [MenuItem("Tools/Character Creator/Extract Category Cards")]
        public static void Extract()
        {
            var full = Path.GetFullPath(SheetPath);
            if (!File.Exists(full))
            {
                throw new FileNotFoundException("The second icon sheet is not at '" + full + "'.", full);
            }

            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(full)))
                    throw new InvalidOperationException("Could not decode " + full + ".");

                var pixels = texture.GetPixels32();
                var tiles = MeasureSheet(pixels, texture.width, texture.height);
                var cards = Cards(tiles, texture.height, texture.width);

                Write(report: Describe(tiles, texture.height));
                if (cards.Count != Categories.Length * 2)
                {
                    throw new InvalidOperationException(
                        "Expected " + Categories.Length * 2 + " cards in the sheet's lower-left, found " + cards.Count
                        + ". The sheet has probably been re-exported onto a different layout. Full tile list: "
                        + ReportPath);
                }

                var goldInSecondHalf = GoldIsInSecondHalf(cards, texture);
                var written = WriteCards(texture, cards, goldInSecondHalf);

                CharacterCreatorIconExtractor.ConfigureSpritesIn(OutputDir);
                Debug.Log("[CharacterCreatorCardExtractor] Wrote " + written + " card tiles; the "
                          + (goldInSecondHalf ? "upper" : "lower") + " row of the sheet is the selected one.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        ///     Measures the sheet with whichever rule its backdrop actually needs.
        /// </summary>
        /// <remarks>
        ///     THE SHEET HAS BEEN THROUGH BOTH KINDS. As first delivered it was FULLY OPAQUE with the transparency
        ///     checkerboard baked in as pixels, which leaves alpha with nothing to say and forces a colour judgement
        ///     on every edge. Re-exported with a real alpha channel it needs no judgement at all.
        ///     <para>
        ///         So the rule is chosen from the image: if enough of it is transparent to be a cut-out, alpha is
        ///         exact and is used; otherwise the backdrop is found by being bright and colourless. Both are
        ///         measured, and neither is assumed, so a re-export either way still cuts.
        ///     </para>
        /// </remarks>
        private static List<CharacterCreatorAtlasSlicer.Tile> MeasureSheet(Color32[] pixels, int width, int height)
        {
            var transparent = 0;
            foreach (var pixel in pixels)
                if (pixel.a <= CharacterCreatorAtlasSlicer.AlphaCutoff) transparent++;

            var cutOut = (float)transparent / pixels.Length >= AlphaShare;

            if (cutOut) return CharacterCreatorAtlasSlicer.Measure(pixels, width, height);

            Debug.LogWarning("[CharacterCreatorCardExtractor] The card sheet has no usable alpha (" + transparent
                             + " of " + pixels.Length + " pixels are transparent), so it is being keyed off its "
                             + "backdrop colour. Re-export it with a transparent background for an exact cut.");
            return CharacterCreatorAtlasSlicer.MeasureByBackdrop(pixels, width, height, BackdropLuminance,
                BackdropSaturation);
        }

        /// <summary>
        ///     The card tiles: those inside the sheet's lower-left region, ordered by row then by x.
        /// </summary>
        /// <remarks>
        ///     THE TOP EDGE IS COMPUTED, NOT READ OFF <c>YTop</c>. A tile from this slicer carries a UNITY y - a
        ///     distance from the texture's bottom - because the pixels arrive bottom-up. Testing "is YTop past 68% of
        ///     the height" therefore selects the sheet's TOP, and did: the band came back holding the button grid
        ///     rather than the cards. Converting to a top-down figure first makes the test say what it means.
        /// </remarks>
        private static List<CharacterCreatorAtlasSlicer.Tile> Cards(List<CharacterCreatorAtlasSlicer.Tile> tiles,
                                                                    int height, int width)
        {
            var found = new List<CharacterCreatorAtlasSlicer.Tile>();
            var band = height * BandTop;
            var edge = width * BandRight;

            foreach (var tile in tiles)
            {
                var top = height - (tile.YTop + tile.H);
                if (top < band || tile.XTop > edge || tile.W * tile.H < MinCardArea) continue;

                found.Add(tile);
            }

            // ROWS ARE BANDS, NOT EXACT Y. The four cards in a row are not pixel-aligned with each other - the gold
            // row measured YTop 18, 19, 19, 19 - so sorting on the raw figure splits a row and rotates the whole
            // assignment: the card one pixel high sorts ahead of its neighbours and every category after it takes the
            // wrong tile. Grouping into bands first makes the row the unit, and x orders within it.
            found.Sort((a, b) =>
            {
                var bandA = a.YTop / RowBand;
                var bandB = b.YTop / RowBand;
                return bandA != bandB ? bandA.CompareTo(bandB) : a.XTop.CompareTo(b.XTop);
            });

            return found;
        }

        /// <summary>
        ///     Whether the gold cards are the second half of the sorted tiles.
        /// </summary>
        /// <remarks>
        ///     GOLD IS RED AND GREEN WITH LITTLE BLUE. Averaging (r + g) / 2 - b over each half separates the two
        ///     cleanly whatever else the art does, and it is a property of the image rather than of the order the tiles
        ///     happen to be in - so a sheet that ever draws the selected row first does not silently swap the two.
        ///     <para>
        ///         THE HALVES ARE THE SORTED ONES, NOT THE VISUAL ONES. Tiles are ordered by <c>YTop</c> ascending, and
        ///         that is a distance from the BOTTOM, so the FIRST half is the sheet's LOWER row. Naming these after
        ///         the visual rows is what made the first version's log line report the wrong one.
        ///     </para>
        /// </remarks>
        private static bool GoldIsInSecondHalf(List<CharacterCreatorAtlasSlicer.Tile> cards, Texture2D texture)
        {
            var half = cards.Count / 2;
            return Warmth(cards, half, half, texture) > Warmth(cards, 0, half, texture);
        }

        private static float Warmth(List<CharacterCreatorAtlasSlicer.Tile> cards, int start, int count,
                                    Texture2D texture)
        {
            var total = 0f;
            var samples = 0;

            for (var i = start; i < start + count && i < cards.Count; i++)
            {
                var tile = cards[i];

                // Tile.YTop is already a Unity y, so it is handed to GetPixels as it stands - see WriteTile.
                var block = texture.GetPixels(tile.XTop, tile.YTop, tile.W, tile.H);

                // Sampled on a stride: this only has to separate two rows, and a card is tens of thousands of pixels.
                for (var p = 0; p < block.Length; p += 17)
                {
                    total += (block[p].r + block[p].g) * 0.5f - block[p].b;
                    samples++;
                }
            }

            return samples > 0 ? total / samples : 0f;
        }

        /// <summary>Writes the two tiles for each category, overwriting the cards already in place.</summary>
        private static int WriteCards(Texture2D texture, List<CharacterCreatorAtlasSlicer.Tile> cards,
                                      bool goldInSecondHalf)
        {
            var half = cards.Count / 2;
            var idleRow = goldInSecondHalf ? 0 : half;
            var goldRow = goldInSecondHalf ? half : 0;
            var written = 0;

            for (var i = 0; i < Categories.Length; i++)
            {
                if (CharacterCreatorIconExtractor.WriteTile(texture, cards[idleRow + i], PathFor(i, false))) written++;
                if (CharacterCreatorIconExtractor.WriteTile(texture, cards[goldRow + i], PathFor(i, true))) written++;

                // LOGGED, BECAUSE A ROTATED ROW IS INVISIBLE OTHERWISE. Every tile is a plausible card, so a
                // mis-assignment produces eight files that all look right in isolation and only read as wrong when a
                // selected category shows another one's art. Naming the rect each file came from makes that a line in
                // the log rather than a hunt.
                Debug.Log("[CharacterCreatorCardExtractor] " + Categories[i]
                          + ": idle from " + Where(cards[idleRow + i])
                          + ", gold from " + Where(cards[goldRow + i]));
            }

            return written;
        }

        /// <summary>A tile's rect, for the log line that records which file came from where.</summary>
        private static string Where(CharacterCreatorAtlasSlicer.Tile tile)
        {
            return "x" + tile.XTop + " yTop" + tile.YTop + " " + tile.W + "x" + tile.H;
        }

        /// <summary>The file a category's card is written to - the same names the rail already asks for.</summary>
        private static string PathFor(int index, bool selected)
        {
            return OutputDir + "/Card_" + Categories[index] + (selected ? "_Selected" : "") + ".png";
        }

        private static string Describe(List<CharacterCreatorAtlasSlicer.Tile> tiles, int height)
        {
            var sb = new StringBuilder();
            sb.AppendLine("every tile the second sheet measured, keyed off its backdrop colour");
            sb.AppendLine("tiles: " + tiles.Count);
            sb.AppendLine();

            foreach (var tile in tiles)
                sb.AppendLine(string.Format("  x {0} yTop {1} w {2} h {3}", tile.XTop, tile.YTop, tile.W, tile.H));

            return sb.ToString();
        }

        private static void Write(string report)
        {
            var dir = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ReportPath, report);
        }
    }
}
