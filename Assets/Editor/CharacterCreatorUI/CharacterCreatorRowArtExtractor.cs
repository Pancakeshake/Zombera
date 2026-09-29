using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Cuts the ten body-row entries out of the second icon sheet and writes each one as a single, labelled sprite.
    /// </summary>
    /// <remarks>
    ///     THE SHEET DRAWS A ROW AS AN ICON SQUARE AND A WORD PILL. The two usually do not touch, so the slicer returns
    ///     them as separate tiles - and a row wants one image, so this pairs them back up and composes the pair into a
    ///     single PNG with the icon on top and its pill beneath. Some entries on this sheet DO touch, and arrive as one
    ///     tall tile; those are used as they are.
    ///     <para>
    ///         GREYSCALE IS WHAT SEPARATES THE ROW ENTRIES FROM THEIR NEIGHBOURS. The band holding them also holds a
    ///         grid of face portraits, and the two are otherwise alike - about a hundred wide, about eighty tall, and
    ///         of similar area - so neither position nor size tells them apart. The row entries are a white glyph and
    ///         white text on near-black and are almost perfectly neutral; the portraits are skin, and are not. Measuring
    ///         the colour is what makes the cut survive a re-export, where a tighter pair of fractions would not.
    ///     </para>
    ///     <para>
    ///         THE SHEET'S OWN ORDER IS THE ONLY ORDER THIS MAY ASSUME. It draws ten entries - BEARD, HEIGHT, UPPER
    ///         MUSCLE, LOWER MUSCLE and HAND SIZE across the first row, ARM LENGTH last on it, then FOREARM LENGTH,
    ///         LEG SEPARATION, FEET SIZE and HEAD SIZE across the second - and every name written comes from that
    ///         reading, not from the catalog's list. BEARD and HAND SIZE are cut and never written: the panel has a
    ///         row for neither, BEARD being a wardrobe slot and HAND SIZE simply absent from the catalog.
    ///     </para>
    ///     <para>
    ///         THIS REPLACES A LIST THAT STARTED AT HEIGHT, and that is worth the paragraph because of how it failed.
    ///         Naming the tiles by the CATALOG's order worked only while the sheet happened to agree with it. The sheet
    ///         gained a leading BEARD tile, every tile after it was therefore named one place early, and the result was
    ///         a beard drawn on the Height row with a matching word pill under it - which reads as "there is a beard
    ///         slider in the Body tab" and is nothing of the sort. The code was silently consistent; only the picture
    ///         was wrong.
    ///     </para>
    ///     <para>
    ///         SO THE REPORT NAMES EVERY FILE IT WROTE. A shift is invisible in a count and obvious in a mapping, and
    ///         the report is the one artifact that can be checked against the sheet without a screenshot.
    ///     </para>
    /// </remarks>
    public static partial class CharacterCreatorRowArtExtractor
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/CharacterCreatoricon2.png";

        private const string OutputDir = "Assets/02_Shared/Art/UI/CharacterCreator/Icons";

        private const string ReportPath = "artifacts/character-creator/row-sheet-tiles.txt";

        /// <summary>Left edge of the row-entry block, as a fraction of the sheet's width.</summary>
        private const float BandLeft = 0.62f;

        /// <summary>Top edge of the row-entry block, as a fraction of the sheet's height measured DOWNWARD.</summary>
        /// <remarks>
        ///     MEASURED, AND IT HAS TO CLEAR THE FIRST ROW'S ICON SQUARES. On this export the block's top edge is 241
        ///     of the sheet's 821 - 0.294 of the height. A top edge of 0.3 lands at 246, six pixels BELOW it, and that
        ///     is how a re-export which nudged the block up dropped the whole first row: six icons and their pills
        ///     fell outside the band, and the six that remained were named as though they were the first six.
        /// </remarks>
        private const float BandTop = 0.25f;

        /// <summary>
        ///     Bottom edge of the row-entry block, as a fraction of the sheet's height measured DOWNWARD.
        /// </summary>
        /// <remarks>
        ///     THE BLOCK IS BOUNDED ON BOTH SIDES, because being neutral is not enough to be a row entry. The radio
        ///     marks and checkboxes are white on black like everything else here and measure 46x42 and 44x40 - above
        ///     the area floor, square enough to pass for an icon - so they arrive as entries with nothing beneath
        ///     them. They sit at 724 and the block ends at 505, so 0.68 keeps them out.
        /// </remarks>
        private const float BandBottom = 0.68f;

        /// <summary>
        ///     Smallest tile that can be part of a row entry.
        /// </summary>
        /// <remarks>
        ///     SET BY THE SMALLEST PILL, not by the icons. On this export that is HEIGHT's at 82x28 - 2,296 pixels -
        ///     so any floor below that keeps the row set whole. It is NOT what keeps the checkboxes out, whatever
        ///     this used to say: those measure 1,932 and 1,760 here rather than the few hundred they measure
        ///     elsewhere, which is why the band is bounded at the bottom instead. A floor of four thousand, tried
        ///     once, silently dropped HEIGHT's pill while keeping the two-line ones.
        /// </remarks>
        private const int MinTileArea = 1500;

        /// <summary>
        ///     Mean channel spread, over a tile's opaque pixels, above which it is not a row entry.
        /// </summary>
        /// <remarks>
        ///     Measured: the row entries are a neutral white on near-black and come out under 20, while the face
        ///     portraits sitting in the same band carry skin tones and come out well over 40. Nothing measured lands
        ///     between, so the exact figure is not delicate.
        /// </remarks>
        private const float MaxChroma = 34f;

        /// <summary>
        ///     Height over width below which a tile is a word pill rather than an icon square.
        /// </summary>
        /// <remarks>
        ///     MEASURED, AND ON THIS EXPORT THE TWO SETS COME CLOSE. The icon squares are 93 to 119 wide and 78 to 86
        ///     tall, so 0.655 to 0.72; the word pills are 80 to 102 wide and 27 to 48 tall, so 0.27 to 0.59. What
        ///     closes the gap is the two-line labels - at 81x48 ARM LENGTH's pill measures 0.593, so a line at 0.6
        ///     would separate it from FEET SIZE's square at 0.655 by seven thousandths and flip on a one-pixel
        ///     re-export. 0.62 is the midpoint of that gap. A merged icon and pill is taller still and is used whole.
        /// </remarks>
        private const float PillAspect = 0.62f;

        /// <summary>How far a pill's centre may sit from its icon's before it is taken to belong to another row.</summary>
        private const float PairSlack = 24f;

        /// <summary>
        ///     How much taller than the shortest icon a tile must be before it counts as already holding its pill.
        /// </summary>
        /// <remarks>
        ///     Measured on this export: the bare squares are 78 to 86 tall and NOTHING is merged, so the shortest -
        ///     78 - puts the line at 93.6 and the tallest bare square, 86, clears it by eight pixels. That is not a
        ///     wide margin, and it is the one thing here that could reasonably be widened. A previous export of this
        ///     sheet drew some entries with the pill touching the square, and those arrived at 112 to 129, which is
        ///     where the ratio comes from. A sheet on which every entry were merged would simply produce no pairs,
        ///     which is the correct answer for it.
        /// </remarks>
        private const float MergedRatio = 1.2f;

        /// <summary>Blank rows left between the icon and its pill when the two are composed.</summary>
        private const int Gap = 6;

        /// <summary>
        ///     How far a composed entry's outline is softened, in pixels.
        /// </summary>
        /// <remarks>
        ///     THE TILE IS A DARK SQUARE ON A DARK PLATE, so its edge is not a colour difference but a SEAM - the two
        ///     darks do not match, and where they meet the eye reads a hard rectangle sitting on the panel rather than
        ///     a control that belongs to it. Feathering the coverage removes the seam and keeps the glyph, because the
        ///     glyph is colour on an opaque tile rather than a shape of its own. See CharacterCreatorSpriteFeather.
        /// </remarks>
        private const int FeatherRadius = 4;

        /// <summary>
        ///     The entries in reading order: six across the first row, then four across the second.
        /// </summary>
        /// <remarks>
        ///     THE NAMES DESCRIBE THE SHEET'S ORDER, NOT THE PANEL'S. HEAD SIZE is drawn last while the catalog lists
        ///     it fifth; every tile is named after what it actually draws, and the panel finds its row by name later.
        ///     <para>
        ///         SO THE FIRST NAME IS BEARD, BECAUSE THE FIRST TILE IS A BEARD. This list is read off the sheet and is
        ///         only ever extended at the position the sheet actually draws - see the class remarks for what happens
        ///         when it is instead derived from the catalog.
        ///     </para>
        /// </remarks>
        private static readonly string[] Order =
        {
            "Beard", "Height", "UpperMuscle", "LowerMuscle", "HandSize",
            "ArmLength", "ForearmLength", "LegSeparation", "FeetSize", "HeadSize"
        };

        /// <summary>
        ///     Entries that are cut for completeness but never written, because the panel has no row for them.
        /// </summary>
        /// <remarks>
        ///     BEARD IS THE HAIR TAB'S BUSINESS. It is a wardrobe slot rather than a DNA control, and the Body tab
        ///     iterates the catalog's DNA controls - so there is no row it could belong to, and writing it as a row
        ///     sprite is precisely what put a beard on the Height row.
        ///     <para>
        ///         BELLY IS THE REVERSE CASE AND IS DELIBERATELY NOT HERE, because it is a row the panel DOES have -
        ///         there is simply no BELLY tile on this export of the sheet. That row resolves no art at all and falls
        ///         back to drawing its own name (see <c>CharacterCreatorBodyTabHelper.ApplyRowLabel</c>), which is the
        ///         honest result: a blank row would look like a layout fault, and another row's picture would look like
        ///         a beard on the Height row all over again.
        ///     </para>
        /// </remarks>
        private static readonly string[] Unwritten = { "Beard", "HandSize" };

        /// <summary>
        ///     Whether an entry is cut for completeness rather than written as a row sprite.
        /// </summary>
        /// <remarks>
        ///     AN UNNAMED ENTRY COUNTS AS UNWRITTEN. Entries past <see cref="Order" />'s length carry no name, and the
        ///     count check that reports that as a failure runs after the cut - so returning true here is what keeps the
        ///     failure reportable instead of writing a file called <c>Row__Labeled.png</c>.
        /// </remarks>
        private static bool IsUnwritten(Entry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Name)) return true;

            foreach (var name in Unwritten)
                if (name == entry.Name)
                    return true;

            return false;
        }

        private sealed class Entry
        {
            public CharacterCreatorAtlasSlicer.Tile Icon;
            public CharacterCreatorAtlasSlicer.Tile Pill;

            /// <summary>
            ///     Whether <see cref="Pill" /> was found, rather than being the struct's default.
            /// </summary>
            /// <remarks>
            ///     A FLAG, NOT A NULL CHECK. <c>Tile</c> is a struct, so a missing pill and a pill at the origin are the
            ///     same value - and the origin is a real position on this sheet, so the two cannot be told apart by
            ///     comparing against a default.
            /// </remarks>
            public bool HasPill;

            public string Name;

            public int Height
            {
                get { return HasPill ? Icon.H + Gap + Pill.H : Icon.H; }
            }
        }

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
                var tiles = CharacterCreatorAtlasSlicer.Measure(pixels, texture.width, texture.height);
                var candidates = Band(pixels, texture.width, tiles, texture.width, texture.height);

                var icons = new List<CharacterCreatorAtlasSlicer.Tile>();
                var pills = new List<CharacterCreatorAtlasSlicer.Tile>();
                foreach (var tile in candidates)
                {
                    if (tile.H / (float)tile.W < PillAspect) pills.Add(tile);
                    else icons.Add(tile);
                }

                icons = ReadOrder(icons, texture.height);
                pills = ReadOrder(pills, texture.height);

                var entries = Pair(icons, pills, texture.height);
                Write(Report(candidates, icons, pills, entries, texture.height));

                if (entries.Count != Order.Length)
                {
                    throw new InvalidOperationException(
                        "Expected " + Order.Length + " row entries in the sheet's row block, found " + entries.Count
                        + " (" + icons.Count + " icons, " + pills.Count + " pills). The sheet has probably been"
                        + " re-exported onto a different layout. Full tile list: " + ReportPath);
                }

                var written = WriteEntries(pixels, texture.width, entries);
                CharacterCreatorIconExtractor.ConfigureSpritesIn(OutputDir);

                Debug.Log("[CharacterCreatorRowArtExtractor] Wrote " + written + " labelled row entries from "
                          + Order.Length + " entries; " + string.Join(", ", Unwritten)
                          + " were cut but not written because the panel has no such row. Mapping: " + ReportPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        ///     The tiles that could be row entries: inside the block, big enough, and neutral in colour.
        /// </summary>
        /// <remarks>
        ///     THE TOP EDGE IS COMPUTED, NOT READ OFF <c>YTop</c>. A tile from this slicer carries a UNITY y - a
        ///     distance from the texture's bottom - so testing <c>YTop</c> against a top-down fraction selects the
        ///     wrong end of the sheet. Converting first makes the test say what it means.
        /// </remarks>
        private static List<CharacterCreatorAtlasSlicer.Tile> Band(Color32[] pixels, int sheetWidth,
                                                                   List<CharacterCreatorAtlasSlicer.Tile> tiles,
                                                                   int width, int height)
        {
            var found = new List<CharacterCreatorAtlasSlicer.Tile>();
            var top = height * BandTop;
            var bottom = height * BandBottom;
            var left = width * BandLeft;

            foreach (var tile in tiles)
            {
                var tileTop = height - (tile.YTop + tile.H);
                if (tileTop < top) continue;
                if (tileTop > bottom) continue;
                if (tile.XTop < left) continue;
                if (tile.W * tile.H < MinTileArea) continue;
                if (Chroma(pixels, sheetWidth, tile) > MaxChroma) continue;

                found.Add(tile);
            }

            return found;
        }

        /// <summary>The mean channel spread of a tile's opaque pixels - near zero for white on black.</summary>
        private static float Chroma(Color32[] pixels, int sheetWidth, CharacterCreatorAtlasSlicer.Tile tile)
        {
            var total = 0f;
            var count = 0;

            for (var row = 0; row < tile.H; row++)
            {
                var line = (tile.YTop + row) * sheetWidth + tile.XTop;
                for (var col = 0; col < tile.W; col++)
                {
                    var c = pixels[line + col];
                    if (c.a < CharacterCreatorAtlasSlicer.AlphaCutoff) continue;

                    var max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                    var min = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                    total += max - min;
                    count++;
                }
            }

            return count > 0 ? total / count : 0f;
        }

        /// <summary>
        ///     Orders tiles into reading order: the sheet's rows top to bottom, and left to right within each.
        /// </summary>
        /// <remarks>
        ///     ROWS ARE FOUND BY CLUSTERING, NOT BY DIVIDING. A band of "the top divided by forty" looks equivalent and
        ///     is not: tiles across one row do not share an edge exactly - measured, the six entries of the first row
        ///     start at 319 and 320 - so a divisor can put two neighbours in different bands and reverse the row.
        ///     Walking the sorted tops and starting a new row only when one is more than a row's spacing below the last
        ///     cannot be broken by where a boundary happens to fall.
        ///     <para>
        ///         THE TOP EDGE IS USED, NOT <c>YTop</c>. <c>YTop</c> is a distance from the bottom, so a tall entry has
        ///         a SMALLER one than a short entry beside it: the first row measured 372 to 417 across a spread of
        ///         forty-five, which sorts one row into three.
        ///     </para>
        /// </remarks>
        private static List<CharacterCreatorAtlasSlicer.Tile> ReadOrder(List<CharacterCreatorAtlasSlicer.Tile> tiles,
                                                                        int height)
        {
            const int RowGap = 40;

            var placed = new List<Placed>();
            foreach (var tile in tiles) placed.Add(new Placed { Tile = tile, Top = height - (tile.YTop + tile.H) });
            placed.Sort((a, b) => a.Top.CompareTo(b.Top));

            var row = 0;
            for (var i = 0; i < placed.Count; i++)
            {
                if (i > 0 && placed[i].Top - placed[i - 1].Top > RowGap) row++;
                placed[i].Row = row;
            }

            placed.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Tile.XTop.CompareTo(b.Tile.XTop));

            var ordered = new List<CharacterCreatorAtlasSlicer.Tile>();
            foreach (var entry in placed) ordered.Add(entry.Tile);
            return ordered;
        }

        private sealed class Placed
        {
            public CharacterCreatorAtlasSlicer.Tile Tile;
            public int Top;
            public int Row;
        }

        /// <summary>
        ///     Pairs every icon with the pill drawn beneath it, naming the pairs in reading order.
        /// </summary>
        /// <remarks>
        ///     AN ICON WITH NO PILL IS ALREADY COMPLETE. Some entries on this sheet are drawn with the pill touching
        ///     the square, and the slicer returns the pair as one tall tile - so there is nothing to find beneath it and
        ///     the tile is used whole. That is decided by measurement, not by which name is expected to be which.
        /// </remarks>
        private static List<Entry> Pair(List<CharacterCreatorAtlasSlicer.Tile> icons,
                                        List<CharacterCreatorAtlasSlicer.Tile> pills, int height)
        {
            var taken = new bool[pills.Count];
            var entries = new List<Entry>();

            // THE SHORTEST ICON IS A BARE SQUARE, and anything much taller already carries its own pill. This is read
            // off the sheet rather than fixed, because it is the only thing that separates the two cases: FEET SIZE
            // arrives as one tile holding both halves, and a genuine, unrelated element happens to sit just below it -
            // far enough down to pass any "is it underneath?" test, and near enough in x to look like its label.
            var bare = int.MaxValue;
            foreach (var icon in icons) bare = Mathf.Min(bare, icon.H);

            foreach (var icon in icons)
            {
                var entry = new Entry { Icon = icon };
                var pill = icon.H > bare * MergedRatio ? -1 : Beneath(icon, pills, taken, height);

                if (pill >= 0)
                {
                    taken[pill] = true;
                    entry.Pill = pills[pill];
                    entry.HasPill = true;
                }

                if (entries.Count < Order.Length) entry.Name = Order[entries.Count];
                entries.Add(entry);
            }

            return entries;
        }

        /// <summary>The index of the unused pill drawn under an icon, or -1 when the icon carries its own.</summary>
        private static int Beneath(CharacterCreatorAtlasSlicer.Tile icon, List<CharacterCreatorAtlasSlicer.Tile> pills,
                                   bool[] taken, int height)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            var centre = icon.XTop + icon.W * 0.5f;
            var foot = height - icon.YTop;

            for (var i = 0; i < pills.Count; i++)
            {
                if (taken[i]) continue;

                // STRICTLY BELOW THE ICON, with no slack at all. Four pixels of slack looked harmless and was not:
                // FEET SIZE's tile is one of the merged ones and already contains its own pill, and something else on
                // the sheet starts a few pixels above that tile's foot - near enough to be taken for a second label and
                // stacked under the real one. A genuine pill begins just clear of the square, so requiring that is
                // enough to tell them apart.
                if (height - (pills[i].YTop + pills[i].H) < foot) continue;

                var distance = Mathf.Abs(pills[i].XTop + pills[i].W * 0.5f - centre);
                if (distance > PairSlack || distance >= bestDistance) continue;

                bestDistance = distance;
                best = i;
            }

            return best;
        }

        /// <summary>
        ///     Composes each entry onto a shared canvas and writes it, reporting how many files it wrote.
        /// </summary>
        /// <remarks>
        ///     EVERY ENTRY IS DRAWN ON THE SAME CANVAS. Fitting each sprite to the row height instead would size its
        ///     icon by whatever its own pill's height happened to be - and the pills are one line for HEIGHT and two
        ///     for UPPER MUSCLE - so the icons would come out at a different size on every row. A shared canvas with
        ///     the icon pinned to its top edge makes every icon identical and lets a tall pill hang below.
        /// </remarks>
        private static int WriteEntries(Color32[] pixels, int sheetWidth, List<Entry> entries)
        {
            var canvasWidth = 0;
            var canvasHeight = 0;
            foreach (var entry in entries)
            {
                if (IsUnwritten(entry)) continue;

                canvasWidth = Mathf.Max(canvasWidth, entry.HasPill
                    ? Mathf.Max(entry.Icon.W, entry.Pill.W)
                    : entry.Icon.W);
                canvasHeight = Mathf.Max(canvasHeight, entry.Height);
            }

            var written = 0;
            foreach (var entry in entries)
            {
                if (IsUnwritten(entry)) continue;

                var path = OutputDir + "/Row_" + entry.Name + "_Labeled.png";
                if (Compose(pixels, sheetWidth, entry, canvasWidth, canvasHeight, path)) written++;
            }

            return written;
        }

        /// <summary>
        ///     Draws one entry onto the canvas, its icon pinned to the top edge.
        /// </summary>
        /// <remarks>
        ///     ROW 0 IS THE BOTTOM, because the pixels arrive from <c>GetPixels32</c> bottom-up and the tile's
        ///     <c>YTop</c> is measured the same way. Pinning the icon to the canvas's top therefore means giving it the
        ///     HIGHER y, and the pill hangs below it at the lower one - which looks inverted next to a screen
        ///     coordinate and is right.
        /// </remarks>
        private static bool Compose(Color32[] pixels, int sheetWidth, Entry entry, int canvasWidth, int canvasHeight,
                                    string path)
        {
            var composed = new Color32[canvasWidth * canvasHeight];
            var iconY = canvasHeight - entry.Icon.H;

            Blit(pixels, sheetWidth, entry.Icon, composed, canvasWidth,
                 (canvasWidth - entry.Icon.W) / 2, iconY);

            if (entry.HasPill)
            {
                Blit(pixels, sheetWidth, entry.Pill, composed, canvasWidth,
                     (canvasWidth - entry.Pill.W) / 2, iconY - Gap - entry.Pill.H);
            }

            CharacterCreatorSpriteFeather.Apply(composed, canvasWidth, canvasHeight, FeatherRadius);

            Texture2D texture = null;
            try
            {
                texture = new Texture2D(canvasWidth, canvasHeight, TextureFormat.RGBA32, false);
                texture.SetPixels32(composed);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return true;
            }
            catch (IOException e)
            {
                Debug.LogWarning("[CharacterCreatorRowArtExtractor] Could not write " + path + ": " + e.Message);
                return false;
            }
            finally
            {
                if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void Blit(Color32[] source, int sourceWidth, CharacterCreatorAtlasSlicer.Tile tile,
                                 Color32[] target, int targetWidth, int x, int y)
        {
            for (var row = 0; row < tile.H; row++)
            {
                var from = (tile.YTop + row) * sourceWidth + tile.XTop;
                var to = (y + row) * targetWidth + x;
                Array.Copy(source, from, target, to, tile.W);
            }
        }

    }
}
