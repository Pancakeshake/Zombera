using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Editor.CharacterCreatorUI;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Publishing half of <see cref="HudPreviewSpriteCutter" />: rects JSON, sprite PNGs, naming and verification.
    /// </summary>
    public static partial class HudPreviewSpriteCutter
    {
        // ------------------------------------------------------------------ rects JSON

        private static void WriteUnityRects(string stem, List<CharacterCreatorAtlasSlicer.Tile> tiles, int sheetHeight)
        {
            var sb = new StringBuilder(tiles.Count * 80 + 8);
            sb.Append("[\n");
            for (var i = 0; i < tiles.Count; i++)
            {
                var tile = tiles[i];
                // YTop is bottom-up; this file's yTop is top-down, matching the offline rects.json.
                var yTop = sheetHeight - (tile.YTop + tile.H);

                if (i > 0) sb.Append(",\n");
                sb.Append("  {\"index\":").Append(i)
                  .Append(",\"xTop\":").Append(tile.XTop)
                  .Append(",\"yTop\":").Append(yTop)
                  .Append(",\"w\":").Append(tile.W)
                  .Append(",\"h\":").Append(tile.H)
                  .Append('}');
            }

            sb.Append("\n]\n");
            WriteText(HudPreviewPaths.UnityRectsFile(stem), sb.ToString());
        }

        private static void WriteText(string projectRelative, string text)
        {
            var full = HudPreviewPaths.Full(projectRelative);
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(full, text);
        }

        // ------------------------------------------------------------------ sprites

        private static int WriteSheetSprites(HudSheetSpec sheet, Texture2D texture,
            List<CharacterCreatorAtlasSlicer.Tile> tiles, Dictionary<int, string> names, HashSet<string> seen,
            List<string> errors)
        {
            foreach (var pair in names)
            {
                if (pair.Key >= 0 && pair.Key < tiles.Count) continue;
                errors.Add("'" + sheet.stem + "' name index " + pair.Key + " ('" + pair.Value
                           + "') is outside Measure's " + tiles.Count + " tiles");
            }

            var written = 0;
            for (var i = 0; i < tiles.Count; i++)
            {
                var name = TileName(sheet, names, i);
                if (WriteNamedSprite(texture, tiles[i], name, sheet.stem + " tile " + i, seen, errors))
                    written++;
            }

            return written;
        }

        /// <summary>
        ///     The manifest's naming rule: <c>&lt;prefix&gt;&lt;Name&gt;</c> when the index is named, otherwise
        ///     <c>&lt;prefix&gt;&lt;stem&gt;_###</c> with a three-digit, zero-padded index.
        /// </summary>
        private static string TileName(HudSheetSpec sheet, Dictionary<int, string> names, int index)
        {
            string mapped;
            if (names.TryGetValue(index, out mapped)) return sheet.prefix + mapped;
            return sheet.prefix + sheet.stem + "_" + index.ToString("000", CultureInfo.InvariantCulture);
        }

        private static int WriteSubrectSprites(HudSheetSpec sheet, Texture2D texture, List<HudSubrect> rects,
            HashSet<string> seen, List<string> errors)
        {
            var written = 0;
            foreach (var rect in rects)
            {
                if (!IsInsideSheet(rect, texture.width, texture.height))
                {
                    errors.Add("subrect '" + rect.Name + "' (" + rect.XTop + "," + rect.YTop + "," + rect.W + ","
                               + rect.H + ") lies outside the " + texture.width + "x" + texture.height + " sheet");
                    continue;
                }

                // subrects.json is top-down; WriteTile wants Tile.YTop, which is bottom-up.
                var tile = new CharacterCreatorAtlasSlicer.Tile
                {
                    XTop = rect.XTop,
                    YTop = texture.height - rect.YTop - rect.H,
                    W = rect.W,
                    H = rect.H
                };
                if (WriteNamedSprite(texture, tile, rect.Name, sheet.stem + " subrect", seen, errors)) written++;
            }

            return written;
        }

        private static bool WriteNamedSprite(Texture2D texture, CharacterCreatorAtlasSlicer.Tile tile, string name,
            string origin, HashSet<string> seen, List<string> errors)
        {
            RegisterName(seen, name, origin);
            var assetPath = HudPreviewPaths.SpriteFolder + "/" + name + ".png";
            if (!CharacterCreatorIconExtractor.WriteTile(texture, tile, HudPreviewPaths.Full(assetPath)))
            {
                errors.Add("could not write '" + name + ".png'");
                return false;
            }

            return true;
        }

        /// <summary>Fails loudly when two tiles, subrects or sheets resolve to the same sprite file name.</summary>
        private static void RegisterName(HashSet<string> seen, string name, string origin)
        {
            if (seen.Add(name)) return;

            throw new System.InvalidOperationException("Duplicate sprite name '" + name + "' from " + origin
                                                       + "; sprite names must be unique across every sheet.");
        }

        private static bool IsInsideSheet(HudSubrect rect, int width, int height)
        {
            return rect.W > 0 && rect.H > 0
                   && rect.XTop >= 0 && rect.YTop >= 0
                   && rect.XTop + rect.W <= width && rect.YTop + rect.H <= height;
        }

        // ------------------------------------------------------------------ verification

        /// <summary>
        ///     Compares this run's rects against the offline cut, index by index, and names the first difference.
        /// </summary>
        /// <remarks>
        ///     THE COMPARISON IS THE POINT OF PUBLISHING unity-rects.json. Measure is deterministic, so a difference
        ///     means the two runs did not see the same sheet - a replaced, re-exported or partially written PNG. That
        ///     is exactly the failure that used to leave every downstream tool agreeing with stale geometry.
        /// </remarks>
        private static string CompareWithOffline(string stem, List<CharacterCreatorAtlasSlicer.Tile> tiles,
            int sheetHeight, List<string> errors)
        {
            var full = HudPreviewPaths.Full(HudPreviewPaths.OfflineRectsFile(stem));
            if (!File.Exists(full)) return "not compared (offline rects.json missing)";

            var offline = HudPreviewSheets.ReadOfflineRects(full, errors);
            if (offline == null) return "not compared (offline rects.json unreadable)";
            if (offline.Count != tiles.Count)
                return "NO (offline has " + offline.Count + " rects, unity has " + tiles.Count + ")";

            for (var i = 0; i < tiles.Count; i++)
            {
                var yTop = sheetHeight - (tiles[i].YTop + tiles[i].H);
                var expected = offline[i];
                var actual = tiles[i];
                if (expected.Index == i && expected.XTop == actual.XTop && expected.YTop == yTop
                    && expected.W == actual.W && expected.H == actual.H) continue;

                return "NO (index " + i + ": offline (" + expected.XTop + "," + expected.YTop + ","
                       + expected.W + "," + expected.H + ") vs unity (" + actual.XTop + "," + yTop + ","
                       + actual.W + "," + actual.H + "))";
            }

            return "yes";
        }

        private static string DescribeSheet(HudSheetSpec sheet, int tiles, int written, string verdict)
        {
            return sheet.stem + ": " + tiles + " tiles, " + written + " written, rects match " + verdict;
        }

        private static string Summarize(int sheets, int tiles, int sprites, int derived, int derivedTotal,
            int overrides, int configured, List<string> reports, List<string> errors)
        {
            var sb = new StringBuilder(512);
            sb.Append("Cut: ").Append(sheets).Append(" sheets; ").Append(tiles).Append(" tiles; ")
              .Append(sprites).Append(" sprites written; derived ").Append(derived).Append('/').Append(derivedTotal)
              .Append(" copied (").Append(overrides).Append(" override); ").Append(configured)
              .Append(" importers configured");
            foreach (var report in reports) sb.Append('\n').Append("  ").Append(report);
            sb.Append(errors.Count == 0 ? "\nerrors: none" : "\nerrors: " + string.Join(" | ", errors));
            return sb.ToString();
        }
    }
}
