using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor.CharacterCreatorUI;
using Object = UnityEngine.Object;
using Tile = Zombera.Editor.CharacterCreatorUI.CharacterCreatorAtlasSlicer.Tile;

namespace Zombera.Editor
{
    /// <summary>
    ///     Cuts a cut-out UI sheet into named sub-sprites, through the workflow the character creator already paid
    ///     for: measure the tiles, publish them to the importer, then prove the write landed.
    /// </summary>
    /// <remarks>
    ///     THE MEASUREMENT IS NOT REIMPLEMENTED, AND THAT IS THE POINT. <see cref="CharacterCreatorAtlasSlicer" />
    ///     exposes <c>Measure</c> as a pure function - same pixels in, same rects out - precisely so another sheet
    ///     can be driven through it, and its remarks record what that flood fill had to learn: an alpha cutoff well
    ///     above the midpoint or a soft halo bridges neighbouring controls, a split only on a line that is empty
    ///     ACROSS THE WHOLE BLOCK or a glyph's own waist cuts an icon in half, and tile rects in Unity coordinates
    ///     or the whole sheet comes back mirrored while every individual sprite still looks plausible. A second
    ///     copy of that would be a second place for those bugs to live.
    ///     <para>
    ///         WHAT DIFFERS BETWEEN SHEETS IS ONLY WHAT THE SHEET IS, and that is all <see cref="UiSheetSpec" />
    ///         carries. Every sheet cut here is a regular N-by-2 grid, so tiles are matched to names by ROW and
    ///         COLUMN rather than by the positional heuristics the character-creator atlas needs, and the row
    ///         carrying the lit state is MEASURED from the art rather than assumed to be the second one.
    ///     </para>
    /// </remarks>
    public static partial class UiSheetSlicer
    {
        /// <summary>
        ///     How much of its region a row has to fill before its tiles' size stops being worth commenting on.
        /// </summary>
        /// <remarks>
        ///     NOT A FAILURE THRESHOLD, and the earlier version of this check got that wrong. It compared the art's
        ///     aspect against the one that exactly fills the region and called anything else a mismatch - which is
        ///     false: NARROWER art is perfectly usable, because a tile's height is fixed and its width simply
        ///     follows its aspect. What narrower art costs is size, and smaller buttons mean the baked lettering
        ///     shrinks with them, which is a judgement about legibility rather than a fact about geometry. So it is
        ///     reported and not failed, and only art that genuinely cannot fit is called out as too wide.
        /// </remarks>
        private const float SparseFill = 0.7f;

        // ── Entry points ──────────────────────────────────────────────────────
        // One menu item and one queue method per sheet, because a MenuItem must take no arguments and an MCP
        // call should read as what it does rather than as which spec it happens to pass.

        [MenuItem("Tools/World/HUD — Slice Tab Button Art", priority = -498)]
        public static void SliceTabsFromMenu()
        {
            RunFromMenu(WorldHudTabArt.Spec);
        }

        [MenuItem("Tools/World/HUD — Slice Pause + Speed Button Art", priority = -497)]
        public static void SliceSpeedButtonsFromMenu()
        {
            RunFromMenu(WorldHudSpeedButtonArt.Spec);
        }

        private static void RunFromMenu(UiSheetSpec spec)
        {
            var report = Slice(spec, out var ok);
            if (ok) Debug.Log("[UiSheetSlicer] " + spec.SheetPath + "\n" + report);
            else Debug.LogError("[UiSheetSlicer] " + spec.SheetPath + "\n" + report);
        }

        /// <summary>
        ///     MCP entry points. QUEUED, not inline: a run decodes a multi-megapixel sheet, flood-fills it, reimports
        ///     a texture and writes a PNG per tile, which AGENTS.md section 9 keeps off the MCP request thread.
        /// </summary>
        /// <remarks>
        ///     IDEMPOTENT. Every run rebuilds the whole spritesheet from measured geometry, so a duplicated request
        ///     does the same thing twice rather than publishing two of anything.
        /// </remarks>
        public static string QueueTabArtSlice()
        {
            return QueueSlice(WorldHudTabArt.Spec);
        }

        public static string QueueSpeedButtonArtSlice()
        {
            return QueueSlice(WorldHudSpeedButtonArt.Spec);
        }

        private static string QueueSlice(UiSheetSpec spec)
        {
            return EditorJobQueue.TryBegin(
                spec.JobName,
                () =>
                {
                    var report = Slice(spec, out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure(spec.SheetPath + ": the slice or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        // ── Pipeline ──────────────────────────────────────────────────────────

        /// <summary>
        ///     Runs the whole slice and ALWAYS writes its report, including on failure.
        /// </summary>
        /// <remarks>
        ///     The report carries a <c>state=</c> line for the same reason the character-creator pipeline does: a
        ///     stale rects file is worse than no file, because every reader downstream agrees with it. A failed run
        ///     that left yesterday's geometry in place is how a broken slice looked like a working one.
        /// </remarks>
        private static string Slice(UiSheetSpec spec, out bool ok)
        {
            var report = SliceInternal(spec, out ok);
            report = "state=" + (ok ? "ok" : "failed") + "\n" + report;
            WriteReport(spec, report);
            return report;
        }

        private static string SliceInternal(UiSheetSpec spec, out bool ok)
        {
            ok = false;

            if (!TryReadSheet(spec, out var pixels, out var width, out var height, out var error)) return error;

            // THIS SHEET'S OWN CUTOFF, APPLIED BEFORE THE SHARED MEASUREMENT SEES IT. The measurement's threshold is
            // a constant owned by the character-creator slicer, and moving it there would change how that atlas is
            // cut. Zeroing the alpha below ours first means the shared test - "alpha > 200" - is satisfied only by
            // pixels above our own cutoff, so the two sheets can disagree about their edges without either one
            // having to reach into the other's code. The crops below still use the untouched pixels, so the PNGs
            // written for inspection show the art as drawn rather than as measured.
            var masked = MaskBelow(pixels, spec.AlphaCutoff);
            var tiles = CharacterCreatorAtlasSlicer.Measure(masked, width, height);
            if (tiles.Count != spec.TileCount)
                return "measured " + tiles.Count + " tiles on " + spec.SheetPath + ", expected "
                       + spec.TileCount + ". The sheet has been re-exported with a different grid, or "
                       + "neighbouring buttons are now touching through their glow.";

            if (!TrySplitRows(tiles, out var upper, out var lower, out error)) return error;
            if (!TryOrderColumns(spec, upper, out var upperByColumn, out error)) return error;
            if (!TryOrderColumns(spec, lower, out var lowerByColumn, out error)) return error;

            // WHICH ROW IS THE LIT ONE COMES FROM THE SPEC - see UiSheetSpec.LitRowIndex, which records the two
            // sheets' measurements and why no single statistic separates both. Both rows are still measured and
            // reported, so a declaration that has stopped matching the art is visible rather than silent.
            var litIsUpper = spec.LitRowIndex == 0;
            var upperBrightness = Brightness(spec, masked, width, upper);
            var lowerBrightness = Brightness(spec, masked, width, lower);
            var named = NameTiles(spec, upperByColumn, lowerByColumn, litIsUpper);

            if (!TryPublish(spec, named, width, height, out error)) return error;

            var report = Verify(spec, named, width, height, upperBrightness, lowerBrightness, litIsUpper, out ok);
            WriteCrops(spec, pixels, width, named);
            return report;
        }

        // ── Reading ───────────────────────────────────────────────────────────

        /// <summary>
        ///     Decodes the sheet from the FILE, not through the AssetDatabase.
        /// </summary>
        /// <remarks>
        ///     A sheet that arrived moments ago has no <c>.meta</c> yet, so every AssetDatabase route to it reports
        ///     "not found" while the pixels are sitting right there - which is how the character-creator slicer left
        ///     a stale rects file on disk across several runs. The file is the input; the importer comes later and is
        ///     only needed to PUBLISH the measurement.
        /// </remarks>
        private static bool TryReadSheet(UiSheetSpec spec, out Color32[] pixels, out int width, out int height,
            out string error)
        {
            pixels = null;
            width = 0;
            height = 0;
            error = null;

            var full = Path.GetFullPath(spec.SheetPath);
            if (!File.Exists(full))
            {
                error = "no sheet at " + full + " - fix this sheet's UiSheetSpec, or put the art there.";
                return false;
            }

            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(full)))
                {
                    error = "could not decode " + full;
                    return false;
                }

                width = texture.width;
                height = texture.height;
                pixels = texture.GetPixels32();
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            return true;
        }

        // ── Naming ────────────────────────────────────────────────────────────

        /// <summary>
        ///     Zeroes the alpha of every pixel at or below <paramref name="cutoff" />, leaving the colour alone.
        /// </summary>
        /// <remarks>
        ///     A COPY, so the caller keeps pixels it can still crop from. Colour is left in place because nothing
        ///     downstream reads it once the pixel is transparent - and because zeroing it as well would make the
        ///     masked array a different picture rather than the same one with a stricter edge.
        /// </remarks>
        private static Color32[] MaskBelow(Color32[] pixels, int cutoff)
        {
            var masked = new Color32[pixels.Length];
            for (var i = 0; i < pixels.Length; i++)
            {
                var pixel = pixels[i];
                if (pixel.a <= cutoff) pixel.a = 0;
                masked[i] = pixel;
            }

            return masked;
        }

        private static float CentreY(Tile tile)
        {
            return tile.YTop + tile.H * 0.5f;
        }

        /// <summary>
        ///     Divides the tiles into the sheet's two rows: <paramref name="upper" /> is the row nearer the top of
        ///     the IMAGE.
        /// </summary>
        /// <remarks>
        ///     DESCENDING CENTRE Y, because these rects are in Unity sprite coordinates - origin bottom-left - so
        ///     the row that looks like the top one in an image viewer carries the LARGER y. Taking the order the
        ///     tiles arrive in, or the order a top-down listing prints them, swaps the two states and renames every
        ///     sprite while nothing about the result looks broken.
        /// </remarks>
        private static bool TrySplitRows(List<Tile> tiles, out List<Tile> upper, out List<Tile> lower,
            out string error)
        {
            upper = new List<Tile>();
            lower = new List<Tile>();
            error = null;

            var sorted = new List<Tile>(tiles);
            sorted.Sort((a, b) => CentreY(b).CompareTo(CentreY(a)));

            var half = sorted.Count / 2;
            if (half == 0)
            {
                error = "only " + sorted.Count + " tile(s) to divide into two rows.";
                return false;
            }

            for (var i = 0; i < sorted.Count; i++)
            {
                if (i < half) upper.Add(sorted[i]);
                else lower.Add(sorted[i]);
            }

            // THE SPLIT IS CHECKED, NOT TRUSTED. Halving a list always succeeds, so without this a sheet that had
            // lost its gutter - one tall column of eight merged tiles - would be halved into two rows of four and
            // reported as sixteen sprites.
            var lowestUpper = CentreY(sorted[half - 1]);
            var highestLower = CentreY(sorted[half]);
            if (lowestUpper - highestLower >= sorted[half].H * 0.5f) return true;

            error = "the two rows are not separated: lowest centre y in the upper row is " + lowestUpper.ToString("0")
                    + ", highest in the lower row is " + highestLower.ToString("0") + ".";
            return false;
        }

        /// <summary>Sorts one row left to right and checks the columns really are eight separate lanes.</summary>
        private static bool TryOrderColumns(UiSheetSpec spec, List<Tile> row, out List<Tile> byColumn,
            out string error)
        {
            byColumn = new List<Tile>(row);
            byColumn.Sort((a, b) => a.XTop.CompareTo(b.XTop));
            error = null;

            if (byColumn.Count != spec.Columns.Length)
            {
                error = "a row holds " + byColumn.Count + " tiles, expected " + spec.Columns.Length + ".";
                return false;
            }

            for (var i = 1; i < byColumn.Count; i++)
            {
                var gap = byColumn[i].XTop - byColumn[i - 1].XTop;
                if (gap > byColumn[i].W / 2) continue;

                error = "columns " + (i - 1) + " and " + i + " are out of order or overlapping: pitch " + gap
                        + " px for a " + byColumn[i].W + " px tile.";
                return false;
            }

            return true;
        }

        /// <summary>Mean luminance over a row's opaque pixels: the measure that says which row is the lit one.</summary>
        private static float Brightness(UiSheetSpec spec, Color32[] pixels, int sheetWidth, List<Tile> row)
        {
            long sum = 0;
            long count = 0;

            foreach (var tile in row)
            {
                for (var y = tile.YTop; y < tile.YTop + tile.H; y++)
                {
                    var rowStart = y * sheetWidth;
                    for (var x = tile.XTop; x < tile.XTop + tile.W; x++)
                    {
                        var pixel = pixels[rowStart + x];
                        if (pixel.a <= spec.AlphaCutoff) continue;

                        // Integer weights, so this stays allocation-free and exact on bytes.
                        sum += (pixel.r * 299 + pixel.g * 587 + pixel.b * 114) / 1000;
                        count++;
                    }
                }
            }

            return count == 0 ? 0f : (float)sum / count;
        }

        private static List<NamedTile> NameTiles(UiSheetSpec spec, List<Tile> upper, List<Tile> lower,
            bool litIsUpper)
        {
            var lit = litIsUpper ? upper : lower;
            var resting = litIsUpper ? lower : upper;

            var named = new List<NamedTile>(spec.TileCount);
            for (var column = 0; column < spec.Columns.Length; column++)
            {
                named.Add(new NamedTile(spec.Name(column), resting[column]));
                named.Add(new NamedTile(spec.SelectedName(column), lit[column]));
            }

            return named;
        }

        // ── Publishing ────────────────────────────────────────────────────────

        private static bool TryPublish(UiSheetSpec spec, List<NamedTile> named, int sourceWidth, int sourceHeight,
            out string error)
        {
            error = null;

            // AN UNIMPORTED SHEET HAS NO IMPORTER YET, so it is imported before anything is asked of it. This is
            // also the one place a newly dropped-in PNG is pulled into the database.
            AssetDatabase.ImportAsset(spec.SheetPath, ImportAssetOptions.ForceUpdate);

            if (!(AssetImporter.GetAtPath(spec.SheetPath) is TextureImporter importer))
            {
                error = "no TextureImporter for " + spec.SheetPath;
                return false;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = CeilingFor(spec, sourceWidth, sourceHeight);
            ClearCrushingPlatformOverride(spec, importer);

            var sheet = new List<SpriteMetaData>(named.Count);
            foreach (var entry in named)
                sheet.Add(new SpriteMetaData
                {
                    name = entry.Name,
                    rect = new Rect(entry.TileRect.XTop, entry.TileRect.YTop, entry.TileRect.W, entry.TileRect.H),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                });

            importer.spritesheet = sheet.ToArray();

            // THE MODE IS SET AFTER THE SHEET, NOT BEFORE. Assigning spritesheet re-normalises spriteImportMode, and
            // on a single-element sheet Unity collapses it back to Single and then discards the whole array on the
            // next reimport. That failure is silent - the assignment succeeds, the tile count is reported correctly,
            // and the meta ends up with `sprites: []` and no sub-sprites at all.
            importer.spriteImportMode = SpriteImportMode.Multiple;

            importer.SaveAndReimport();
            return true;
        }

        /// <summary>The smallest power of two that holds the sheet, capped by the importer's ceiling.</summary>
        private static int CeilingFor(UiSheetSpec spec, int width, int height)
        {
            return Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(width, height)), 32, spec.MaxTextureSize);
        }

        /// <summary>
        ///     Drops a per-platform max-size override that would crush the sheet below its native size.
        /// </summary>
        /// <remarks>
        ///     A DefaultTexturePlatform override of 128 silently crushed a 1774x887 button plate on the settings page,
        ///     which showed up as a hard-edged dark band on every hovered button and looked like a shader fault. The
        ///     inspector's own preview still draws the source, so the only place this is visible is the imported
        ///     texture - which is why <see cref="Verify" /> re-reads its size rather than trusting the settings.
        /// </remarks>
        private static void ClearCrushingPlatformOverride(UiSheetSpec spec, TextureImporter importer)
        {
            var platform = importer.GetPlatformTextureSettings("DefaultTexturePlatform");
            if (!platform.overridden) return;
            if (platform.maxTextureSize >= importer.maxTextureSize) return;

            var was = platform.maxTextureSize;
            platform.overridden = false;
            importer.SetPlatformTextureSettings(platform);

            Debug.LogWarning("[WorldHudTabArt] cleared a DefaultTexturePlatform max-size override of " + was + " on "
                             + spec.SheetPath + "; it would have crushed the sheet.");
        }

    }
}
