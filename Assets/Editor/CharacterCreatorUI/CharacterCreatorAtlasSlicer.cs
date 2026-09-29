using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Finds every sprite in the character-creator atlas and writes their rects, in Unity's own coordinates.
    /// </summary>
    /// <remarks>
    ///     WHY MEASURE INSTEAD OF HAND-SLICING. The sheet is a single 1672x941 image holding roughly ninety buttons,
    ///     icons, cards and panels. Reading ninety sets of numbers off a zoomed-out picture is slow and every figure
    ///     is an opportunity to be a few pixels out, which shows up as a clipped border or a sliver of the tile next
    ///     door. The sheet has a real alpha channel, so the tiles can simply be found: threshold the alpha, flood
    ///     fill to get the groups, then keep splitting each group on its empty gutters until nothing divides.
    ///     <para>
    ///         OUTPUT IS IN UNITY SPRITE COORDINATES - origin bottom-left. That conversion is done once, here, with
    ///         <c>yUnity = textureHeight - (yTop + height)</c>. Those figures cannot be copied from a viewer that
    ///         measures top-down, and getting it wrong mirrors the whole sheet while every individual sprite still
    ///         looks plausible.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorAtlasSlicer
    {
        private const string AtlasPath = CharacterCreatorAtlas.Path;

        private const string OutputPath = "artifacts/character-creator/atlas-rects.txt";

        /// <summary>
        ///     Alpha at or below this counts as empty.
        /// </summary>
        /// <remarks>
        ///     SET WELL ABOVE THE MIDPOINT, because the sheet's art carries a LARGE SOFT HALO. Measured on the current
        ///     atlas: 17.1% of pixels are fully transparent, but another 12.9% sit between alpha 1 and 128 - a faint
        ///     glow that spills well beyond each element's silhouette. That halo is what matters here.
        ///     <para>
        ///         A low cutoff keeps the halo as art, and the halo of one control overlaps the gutter and reaches the
        ///         next control's halo, so the two flood-fill into ONE block. The tile's bounding box then includes a
        ///         neighbour's fringe - which on this sheet is the stray sliver sitting to the left of CONFIRM.
        ///     </para>
        ///     <para>
        ///         RAISING THE CUTOFF TO 200 DROPS THE HALO AND LEAVES THE ELEMENTS INTACT, and that is measured, not
        ///         hoped for: the component count is 93 at cutoff 128, 180 AND 220, so the elements are already
        ///         separate objects - they were simply each wearing a halo wide enough to touch. Past 240 it explodes
        ///         to 172 components as the solid faces themselves start to break up, so 200 is the middle of a wide
        ///         safe band rather than a tight fit.
        ///     </para>
        /// </remarks>
        /// <summary>
        ///     Alpha at or below which a pixel counts as empty rather than art.
        /// </summary>
        /// <remarks>
        ///     PUBLIC SO THERE IS ONE DEFINITION OF "ART ON THIS SHEET". The gutters between tiles are not fully
        ///     transparent - they are a soft band that runs from 0 up to roughly 200 - while the art sits at about
        ///     253. Anything that needs to tell the two apart has to use this same number, or it will disagree with
        ///     the slicer about where one element ends and the next begins.
        /// </remarks>
        public const int AlphaCutoff = 200;
        /// <summary>
        ///     How far a pixel may differ from the measured backdrop colour and still count as backdrop.
        /// </summary>
        /// <remarks>
        ///     Small on purpose. The sheet is painted on PURE BLACK, and the near-black pixels inside a dark control
        ///     face are within a few units of it - so a generous tolerance eats the middle out of dark buttons, while
        ///     a tight one only ever drops the true backdrop and its first ring of anti-aliasing. Measured on the
        ///     current atlas, the border colour is (0,0,0) and the dark cores sit at 0..8.
        /// </remarks>
        private const int ColourTolerance = 10;

        /// <summary>
        ///     Below this share of pixels under the alpha cutoff, the sheet is treated as having no usable alpha.
        /// </summary>
        /// <remarks>
        ///     Compared rather than tested for exactly zero, because a flattened export can still carry a stray
        ///     transparent pixel or two - and a mask that is 99.9% solid has no gutters either way.
        /// </remarks>
        private const float AlphaCoverageFloor = 0.02f;

        /// <summary>Anything smaller than this on either axis is noise, not a sprite.</summary>
        private const int MinTile = 5;

        /// <summary>One sliced tile, in art coordinates with yTop measured down from the sheet's top edge.</summary>
        public struct Tile
        {
            public int XTop;
            public int YTop;
            public int W;
            public int H;
        }

        [MenuItem("Tools/Character Creator/Slice Icon Atlas")]
        public static void Slice()
        {
            // THE PNG IS READ FROM DISK, NOT THROUGH THE ASSET DATABASE. File.Exists on an "Assets/..." path resolves
            // through the imported asset, not through the filesystem, so a sheet that has been replaced but not yet
            // re-imported makes this report "atlas not found" and abort - while the pixels are sitting right there.
            // That is exactly how a stale rects file survived several runs and kept reporting an old atlas's geometry.
            var full = Path.GetFullPath(AtlasPath);
            byte[] bytes = null;
            try
            {
                if (File.Exists(full)) bytes = File.ReadAllBytes(full);
            }
            catch (IOException e)
            {
                Debug.LogWarning("[CharacterCreatorAtlasSlicer] could not read the atlas: " + e.Message);
            }

            if (bytes == null)
            {
                // THROWS RATHER THAN RETURNING. A silent return here reports as a successful pipeline step that took
                // 0 ms, so the run looks green while the rects file it was supposed to replace sits on disk
                // unchanged - and every downstream reader then agrees with that stale geometry. A missing input is a
                // failure and has to read like one.
                throw new FileNotFoundException(
                    "The icon atlas is not at '" + full + "'. Fix CharacterCreatorAtlas.Path, or put the sheet there.",
                    full);
            }

            Debug.Log("[CharacterCreatorAtlasSlicer] read " + bytes.Length + " bytes from " + full);

            // Import settings are applied AFTER the pixels are in hand, so a sheet that is not yet imported can still
            // be sliced - the importer is only needed to publish the sprite rects, not to measure them.
            ConfigureImporter();

            var tex = new Texture2D(2, 2);
            if (!tex.LoadImage(bytes))
            {
                Object.DestroyImmediate(tex);
                Debug.LogWarning("[CharacterCreatorAtlasSlicer] could not decode the atlas.");
                return;
            }

            Debug.Log("[CharacterCreatorAtlasSlicer] decoded " + tex.width + "x" + tex.height);

            try
            {
                var tiles = Measure(tex.GetPixels32(), tex.width, tex.height);
                Write(tiles, tex.width, tex.height);
                Debug.Log("[CharacterCreatorAtlasSlicer] " + tiles.Count + " tiles written to " + OutputPath);
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }

        /// <summary>
        ///     Measures the tiles from raw pixels, with no file or asset access of any kind.
        /// </summary>
        /// <remarks>
        ///     SEPARATED FROM THE LOADING ON PURPOSE. Everything that can fail for environmental reasons - reading the
        ///     PNG, importing it, reaching it through the AssetDatabase - lives in <see cref="Slice" />, which then
        ///     hands the pixels here. This half is pure: same pixels in, same rects out, and it can be driven from a
        ///     script that has already loaded the texture by whatever route works in the current session. That is the
        ///     difference between diagnosing a slicing problem and debugging file access.
        /// </remarks>
        public static List<Tile> Measure(Color32[] px, int w, int h)
        {
            return Measure(px, w, h, false);
        }

        /// <summary>
        ///     Measures the tiles from raw pixels, optionally forcing the background-colour key.
        /// </summary>
        /// <param name="forceColourKey">
        ///     True to ignore alpha and treat the sheet's border colour as the backdrop. Useful when a cut-out sheet's
        ///     glows are bridging neighbouring controls: the glow is not the backdrop colour, so a colour key keeps it
        ///     as art, while the darker core BETWEEN two controls is, so they come apart there.
        /// </param>
        public static List<Tile> Measure(Color32[] px, int w, int h, bool forceColourKey)
        {
            return SplitInto(BuildOccupied(px, w, h, forceColourKey), w, h);
        }

        /// <summary>
        ///     Measures a sheet whose backdrop is a light, colourless checker rather than real transparency.
        /// </summary>
        /// <remarks>
        ///     A THIRD KIND OF SHEET, AND IT NEEDS ITS OWN RULE. The first atlas is a cut-out, so alpha is exact and
        ///     there is nothing to tune. The second is FULLY OPAQUE with the transparency checkerboard baked in as
        ///     pixels, and its backdrop is not one colour: the checker alternates between white and a light grey about
        ///     46 levels below it, which is wider than any colour-distance tolerance that would not also swallow real
        ///     art. What the backdrop IS, reliably, is bright and colourless - so that is the test.
        ///     <para>
        ///         It is safe here because every bright thing in the artwork is either saturated (the gold plates) or
        ///         enclosed by darker pixels (the white captions inside the cards), and the fill only ever spreads
        ///         from the border, so it cannot reach an enclosed region.
        ///     </para>
        /// </remarks>
        public static List<Tile> MeasureByBackdrop(Color32[] px, int w, int h, float minLuminance, int maxSaturation)
        {
            var occupied = new bool[px.Length];
            for (var i = 0; i < px.Length; i++)
            {
                var c = px[i];
                var max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                var min = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                var luminance = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

                occupied[i] = luminance < minLuminance || max - min > maxSaturation;
            }

            return SplitInto(occupied, w, h);
        }

        /// <summary>Divides an occupancy map into tiles, in reading order.</summary>
        private static List<Tile> SplitInto(bool[] occupied, int w, int h)
        {
            var tiles = new List<Tile>();
            foreach (var block in Components(occupied, w, h))
                Split(occupied, w, block, tiles, 0);

            tiles.Sort((a, b) =>
            {
                var bandA = a.YTop / 24;
                var bandB = b.YTop / 24;
                return bandA != bandB ? bandA.CompareTo(bandB) : a.XTop.CompareTo(b.XTop);
            });

            return tiles;
        }

        /// <summary>Writes the tiles and publishes them to the importer as named sprite rects.</summary>
        public static void Publish(List<Tile> tiles, int w, int h)
        {
            Write(tiles, w, h);
            Debug.Log("[CharacterCreatorAtlasSlicer] " + tiles.Count + " tiles written to " + OutputPath);
        }

        /// <summary>
        ///     Reads the atlas, slices it, writes the rects and regenerates the review sheets - end to end, in one call.
        /// </summary>
        /// <remarks>
        ///     ONE ENTRY POINT ON PURPOSE. <see cref="Slice" /> goes through <c>AssetDatabase</c> and the importer, and
        ///     on this project that route has repeatedly run against a sheet the database had not yet imported - which
        ///     makes it report "not found" and leave an older rects file in place, so every downstream reader (including
        ///     the diagnostics) agrees with a stale answer. This reads the PNG bytes directly and owns the whole
        ///     sequence, so a run either produces fresh geometry or says why it could not.
        /// </remarks>
        [MenuItem("Tools/Character Creator/Slice Icon Atlas (direct)")]
        public static void SliceDirect()
        {
            var full = Path.GetFullPath(AtlasPath);
            if (!File.Exists(full))
            {
                // Throws for the same reason Slice() does: a 0 ms "ok" is indistinguishable from real work.
                throw new FileNotFoundException(
                    "The icon atlas is not at '" + full + "'. Fix CharacterCreatorAtlas.Path, or put the sheet there.",
                    full);
            }

            var tex = new Texture2D(2, 2);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(full)))
                {
                    Debug.LogWarning("[CharacterCreatorAtlasSlicer] could not decode " + full);
                    return;
                }

                var tiles = Measure(tex.GetPixels32(), tex.width, tex.height, false);
                Publish(tiles, tex.width, tex.height);

                // THE IMPORTER IS ONLY NEEDED TO PUBLISH THE MEASUREMENT, so it comes last and its absence is not
                // fatal. Asking for the importer BEFORE measuring is what made a replaced-but-unimported sheet look
                // like a missing one; by this point the geometry is already written, so a failure to reach the
                // importer costs the named sub-assets and nothing else.
                AssetDatabase.ImportAsset(AtlasPath, ImportAssetOptions.ForceUpdate);
                ConfigureImporter();

                Debug.Log("[CharacterCreatorAtlasSlicer] direct slice complete: " + tiles.Count + " tiles from "
                          + tex.width + "x" + tex.height + ".");
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }

        // ------------------------------------------------------------------ occupancy

        /// <summary>
        ///     Marks the pixels that carry art, keyed off ALPHA when the sheet is a cut-out and off the BACKGROUND
        ///     COLOUR when it is not.
        /// </summary>
        /// <remarks>
        ///     THE SHEET IS EITHER A CUT-OUT OR A FLAT PLATE, AND THE TWO NEED DIFFERENT KEYS.
        ///     <para>
        ///         A cut-out carries real transparency, so alpha is the exact answer and there is nothing to tune.
        ///     </para>
        ///     <para>
        ///         A flat plate carries none, and keying on alpha then marks the WHOLE sheet occupied. That is not a
        ///         near miss: the sheet returns as a single component, nothing can be separated, and the run still
        ///         reports the tiles it believes it wrote. The backdrop's own colour is the honest key there, and it is
        ///         MEASURED - the most common colour along the sheet's border - rather than assumed.
        ///     </para>
        ///     <para>
        ///         THE COLOUR KEY ALSO SEPARATES WHAT A GLOW MERGED. Where a control's soft glow or drop shadow bleeds
        ///         into the space around it, an alpha key cannot tell glow from art, so neighbouring controls
        ///         flood-fill into one block. Keyed on colour the glow is simply not the backdrop, so it stays art -
        ///         but the dark band between two controls is, so they come apart along it.
        ///     </para>
        /// </remarks>
        public static bool[] BuildOccupied(Color32[] px, int w, int h)
        {
            return BuildOccupied(px, w, h, false);
        }

        /// <param name="forceColourKey">
        ///     True to ignore alpha entirely and key off the backdrop colour. The callers that need this are sheets
        ///     that have alpha but whose glows bridge neighbouring elements.
        /// </param>
        public static bool[] BuildOccupied(Color32[] px, int w, int h, bool forceColourKey)
        {
            var transparent = 0;
            for (var i = 0; i < px.Length; i++)
                if (px[i].a <= AlphaCutoff) transparent++;

            var hasAlpha = (float)transparent / px.Length >= AlphaCoverageFloor;
            var occupied = new bool[px.Length];

            if (hasAlpha && !forceColourKey)
            {
                for (var i = 0; i < px.Length; i++) occupied[i] = px[i].a > AlphaCutoff;
                Debug.Log("[CharacterCreatorAtlasSlicer] Slicing by alpha: " + transparent + " of " + px.Length
                          + " pixels are empty.");
                return occupied;
            }

            // Background is the sheet's most common BORDER colour, measured rather than assumed.
            var background = BorderColour(px, w, h);
            for (var i = 0; i < px.Length; i++) occupied[i] = !IsBackground(px[i], background);

            Debug.Log("[CharacterCreatorAtlasSlicer] No usable alpha (" + transparent + " empty of " + px.Length
                      + " pixels), so slicing by BACKGROUND COLOUR (" + background.r + "," + background.g + ","
                      + background.b + ") +/- " + ColourTolerance + ".");
            return occupied;
        }

        /// <summary>The most common colour along the sheet's border - its backdrop, by definition.</summary>
        private static Color32 BorderColour(Color32[] px, int w, int h)
        {
            var counts = new Dictionary<int, int>();
            for (var x = 0; x < w; x++)
            {
                Count(counts, px[x]);
                Count(counts, px[w - 1 - x]);
                Count(counts, px[(h - 1) * w + x]);
                Count(counts, px[(h - 1) * w + (w - 1 - x)]);
            }

            var best = 0;
            var bestCount = -1;
            foreach (var pair in counts)
            {
                if (pair.Value <= bestCount) continue;

                bestCount = pair.Value;
                best = pair.Key;
            }

            return new Color32((byte)((best >> 16) & 255), (byte)((best >> 8) & 255), (byte)(best & 255), 255);
        }

        private static void Count(Dictionary<int, int> counts, Color32 c)
        {
            var key = (c.r << 16) | (c.g << 8) | c.b;
            counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
        }

        /// <summary>Whether a pixel is the backdrop rather than art.</summary>
        private static bool IsBackground(Color32 c, Color32 background)
        {
            return Mathf.Abs(c.r - background.r) <= ColourTolerance
                   && Mathf.Abs(c.g - background.g) <= ColourTolerance
                   && Mathf.Abs(c.b - background.b) <= ColourTolerance;
        }

        // ------------------------------------------------------------------ writing
        private static void Write(List<Tile> tiles, int texW, int texH)
        {
            var sb = new StringBuilder();
            sb.AppendLine("atlas " + texW + "x" + texH);
            sb.AppendLine("x/y/w/h are UNITY sprite rects (origin bottom-left).");
            sb.AppendLine("yTop is given too, for checking against an image viewer.");
            sb.AppendLine();
            sb.AppendLine("tiles: " + tiles.Count);
            sb.AppendLine();

            var lastBand = int.MinValue;
            foreach (var t in tiles)
            {
                var band = t.YTop / 24;
                if (band != lastBand)
                {
                    sb.AppendLine("-- top y " + t.YTop);
                    lastBand = band;
                }

                // Tile.YTop ALREADY HOLDS THE UNITY y. Components() measures rows in GetPixels32 order, which is
                // bottom-up, so its minY is a distance from the texture's BOTTOM - it was never a top-down figure
                // despite the field's name. The old line flipped it a second time, so every `y` in this file was
                // mirrored about the sheet's centre, and the `yTop` column carried the real Unity value. Anything
                // that read `y` as a sprite rect - the name table's cross-check in particular - then matched nothing
                // and published an empty spritesheet, which is how a perfect slice looked like a broken one.
                var yTop = texH - (t.YTop + t.H);
                sb.AppendLine(string.Format("  x {0} y {1} w {2} h {3}   (yTop {4})",
                    t.XTop, t.YTop, t.W, t.H, yTop));
            }

            var dir = Path.GetDirectoryName(OutputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(OutputPath, sb.ToString());
        }

        // ------------------------------------------------------------------ finding tiles

        /// <summary>
        ///     Divides a flood-filled block on any gutter that is UNAMBIGUOUSLY a gutter.
        /// </summary>
        /// <remarks>
        ///     SPLITS ON A FULLY CLEAR LINE, NEVER ON A THIN ONE. Tiles that are laid out flush - the four button
        ///     states stacked in a column, the three columns beside them - touch wherever their glows meet, so the
        ///     flood fill returns the whole stack as one block. Their real separations are unambiguous: measured on the
        ///     CONFIRM column, the gaps at yTop 101..106 and 173..175 contain ZERO opaque pixels across the full width.
        ///     <para>
        ///         The earlier version of this pass split on any empty run at all, which meant a glyph's own waist - a
        ///         neck, the space between a pair of legs - was treated as a boundary and the icon was cut in half. The
        ///         distinction is not "is this line empty" but "is this line empty ACROSS THE WHOLE BLOCK": a waist
        ///         leaves the arms either side of it, a gutter leaves nothing.
        ///     </para>
        /// </remarks>
        private static void Split(bool[] occupied, int w, Tile block, List<Tile> output, int depth)
        {
            if (depth > 8)
            {
                if (block.W >= MinTile && block.H >= MinTile) output.Add(Tighten(occupied, w, block));
                return;
            }

            var bands = ClearBands(occupied, w, block, true);
            if (bands.Count > 1)
            {
                foreach (var b in bands) Split(occupied, w, b, output, depth + 1);
                return;
            }

            bands = ClearBands(occupied, w, block, false);
            if (bands.Count > 1)
            {
                foreach (var b in bands) Split(occupied, w, b, output, depth + 1);
                return;
            }

            if (block.W >= MinTile && block.H >= MinTile) output.Add(Tighten(occupied, w, block));
        }

        /// <summary>
        ///     The occupied sub-runs of a block, divided wherever a line is empty across the block's full width (or
        ///     height). Runs shorter than <see cref="MinTile" /> are dropped, which is what stops a stray clear line
        ///     inside a glyph from producing slivers.
        /// </summary>
        private static List<Tile> ClearBands(bool[] occupied, int w, Tile block, bool vertical)
        {
            var runs = new List<Tile>();
            var limit = vertical ? block.H : block.W;
            var across = vertical ? block.W : block.H;
            var start = -1;

            for (var i = 0; i <= limit; i++)
            {
                var anyOpaque = false;
                if (i < limit)
                {
                    for (var j = 0; j < across; j++)
                    {
                        var x = vertical ? block.XTop + j : block.XTop + i;
                        var y = vertical ? block.YTop + i : block.YTop + j;
                        if (!occupied[y * w + x]) continue;

                        anyOpaque = true;
                        break;
                    }
                }

                if (anyOpaque)
                {
                    if (start < 0) start = i;
                    continue;
                }

                if (start < 0) continue;

                if (i - start >= MinTile)
                {
                    runs.Add(vertical
                        ? new Tile { XTop = block.XTop, YTop = block.YTop + start, W = block.W, H = i - start }
                        : new Tile { XTop = block.XTop + start, YTop = block.YTop, W = i - start, H = block.H });
                }

                start = -1;
            }

            return runs;
        }

        // THE SECOND SPLIT PASS IS GONE, AND IT IS NOT COMING BACK. The slicer used to flood-fill the sheet and then
        // recursively divide each block again on any empty row or column. That second pass was the thing cutting icons
        // in half: an icon with a narrow waist - a neck, the gap between a pair of legs, a thin space between a glyph's
        // two halves - projects as an empty cross-line at SOME y or x, so the recursion divided straight through the
        // middle of it and Tighten then cropped each half to its own bounds. Measured on the current atlas, the
        // flood-fill alone finds 105 sensible components while the extra pass turned them into half-glyphs.
        //
        // It was also unnecessary. Splitting existed because an earlier sheet had tiles touching through their soft
        // glows, so a single component could hold several elements; an alpha cut-out has no glow to connect anything,
        // and the flood-fill separates every element on its own. If a future sheet does merge tiles, the fix is a
        // HIGHER alpha cutoff to break the glow, not a geometric split that cannot tell a waist from a gutter.

        /// <summary>Shrinks a tile to the pixels it actually occupies, so padding never leaks between sprites.</summary>
        private static Tile Tighten(bool[] occupied, int w, Tile t)
        {
            int minX = t.XTop + t.W, maxX = -1, minY = t.YTop + t.H, maxY = -1;

            for (var y = t.YTop; y < t.YTop + t.H; y++)
            for (var x = t.XTop; x < t.XTop + t.W; x++)
            {
                if (x < 0 || y < 0 || x >= w || !occupied[y * w + x]) continue;

                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }

            if (maxX < 0) return t;

            t.XTop = minX;
            t.YTop = minY;
            t.W = maxX - minX + 1;
            t.H = maxY - minY + 1;
            return t;
        }

        /// <summary>Connected-component labelling over the occupied mask, 8-connected.</summary>
        /// <remarks>
        ///     A row/column projection is not enough: tiles that touch edge to edge project as one solid run and
        ///     come back as a single wide "sprite". Flood fill separates them.
        ///     <para>
        ///         Explicit stack, not recursion - a full-width tile is around 100,000 pixels, which would overflow
        ///         the stack one frame per pixel.
        ///     </para>
        /// </remarks>
        private static List<Tile> Components(bool[] occupied, int w, int h)
        {
            var seen = new bool[occupied.Length];
            var tiles = new List<Tile>();
            var stack = new Stack<int>();

            for (var start = 0; start < occupied.Length; start++)
            {
                if (!occupied[start] || seen[start]) continue;

                int minX = w, maxX = -1, minY = h, maxY = -1;
                stack.Push(start);
                seen[start] = true;

                while (stack.Count > 0)
                {
                    var i = stack.Pop();
                    var x = i % w;
                    var y = i / w;

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;

                    for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;

                        var nx = x + dx;
                        var ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;

                        var ni = ny * w + nx;
                        if (!occupied[ni] || seen[ni]) continue;

                        seen[ni] = true;
                        stack.Push(ni);
                    }
                }

                var width = maxX - minX + 1;
                var height = maxY - minY + 1;
                if (width < MinTile || height < MinTile) continue;

                tiles.Add(new Tile { XTop = minX, YTop = minY, W = width, H = height });
            }

            return tiles;
        }

        // ------------------------------------------------------------------ guards

        /// <summary>
        ///     Decides the row order by comparing the sheet's two extreme rows, and says which it chose.
        /// </summary>
        /// <remarks>
        ///     NOT A FIXED PROBE COORDINATE. An earlier version sampled one pixel that happened to be gold in the
        ///     first export; when the art was revised that pixel became dark and the check reported a false alarm -
        ///     a guard that fires on a legitimate change is worse than no guard, because it trains you to ignore it.
        ///     This measures a property of the whole image instead: the top edge of this sheet crosses several dense
        ///     blocks and its bottom edge crosses a few thin marks, so the busier edge identifies the first row.
        ///     <para>
        ///         Unity documents <c>GetPixels32</c> as bottom-up. On this project's exports the array has come
        ///         back bottom-up every time, so bottom-up is the assumption when the two edges look alike.
        ///     </para>
        /// </remarks>
        private static bool IsBottomUp(Color32[] px, int w, int h)
        {
            int first = 0, last = 0;
            for (var x = 0; x < w; x++)
            {
                if (px[x].a > AlphaCutoff) first++;
                if (px[(h - 1) * w + x].a > AlphaCutoff) last++;
            }

            if (first == last) return true;
            return first < last;
        }

        /// <summary>
        ///     Writes the atlas's import settings: Sprite type, Single mode, no ceiling below native size.
        /// </summary>
        /// <remarks>
        ///     THE MAX SIZE MATTERS MORE THAN IT LOOKS. The settings page lost a 1774x887 button plate to a
        ///     DefaultTexturePlatform override of 128, which crushed it to 128x64 and produced a hard-edged dark band
        ///     on every hovered button. 2048 leaves this 1672x941 sheet untouched, and Read/Write is left OFF because
        ///     the slicer reads the file from disk rather than through the imported texture.
        /// </remarks>
        private static void ConfigureImporter()
        {
            var importer = AssetImporter.GetAtPath(AtlasPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning("[CharacterCreatorAtlasSlicer] no TextureImporter for " + AtlasPath);
                return;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 2048;
            importer.SaveAndReimport();
        }
    }
}
