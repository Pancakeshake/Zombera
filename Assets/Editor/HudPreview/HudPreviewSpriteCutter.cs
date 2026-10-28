using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Zombera.Editor.CharacterCreatorUI;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Cuts every sheet listed in <c>tools/icon-sheet/sheets.json</c> into the sprite files the HUD preview
    ///     binds to.
    /// </summary>
    /// <remarks>
    ///     THE PROJECT'S OWN CUTTER DECIDES EVERY TILE RECT. <see cref="CharacterCreatorAtlasSlicer.Measure" /> is the
    ///     real slicer - it is what the character creator's atlas is cut with - so the preview's sprites and the
    ///     offline <c>artifacts/icon-sheet/sheets/&lt;stem&gt;/rects.json</c> come from one algorithm rather than two
    ///     that happen to agree today. This class only loads the pixels, publishes the result and gives the rects
    ///     names.
    ///     <para>
    ///         EVERY TILE MEASURE FINDS IS WRITTEN. A tile the manifest names becomes <c>&lt;prefix&gt;&lt;Name&gt;</c>;
    ///         an unnamed tile becomes <c>&lt;prefix&gt;&lt;stem&gt;_###</c> with a three-digit, zero-padded index.
    ///         Subrects (declared only by Icon_Sheet today) are written unprefixed under their own names. Names must
    ///         be unique across every sheet, and a collision throws rather than silently overwriting a PNG.
    ///     </para>
    ///     <para>
    ///         TWO COORDINATE SYSTEMS MEET HERE AND THEY ARE NOT THE SAME. <c>Tile.YTop</c> is a UNITY y - a distance
    ///         from the texture's BOTTOM - even though the field is called YTop, because <c>Measure</c> reads rows in
    ///         <c>GetPixels32</c> order. The published JSON and <c>subrects.json</c> are TOP-DOWN. So the JSON writer
    ///         flips (<c>height - (YTop + H)</c>) and the subrect reader flips the other way, and both flips are
    ///         commented at the line that performs them. Doing neither, or both, mirrors every sprite and still
    ///         leaves each one looking plausible.
    ///     </para>
    /// </remarks>
    public static partial class HudPreviewSpriteCutter
    {
        /// <summary>Cuts, names, imports and verifies every sheet. Returns a multi-line summary.</summary>
        public static string Cut()
        {
            var errors = new List<string>();
            var sheets = HudPreviewSheets.Read();
            EnsureAssetFolder(HudPreviewPaths.SpriteFolder);

            // Nothing is reserved: a derived sprite is expected to override a same-named tile cut from a sheet.
            // Ordinal-ignore-case because the sprite files land on a case-insensitive Windows filesystem.
            var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

            var reports = new List<string>();
            var tiles = 0;
            var sprites = 0;

            foreach (var sheet in sheets)
            {
                int sheetTiles;
                int sheetWritten;
                ProcessSheet(sheet, seen, reports, errors, out sheetTiles, out sheetWritten);
                tiles += sheetTiles;
                sprites += sheetWritten;
            }

            var derived = HudPreviewSheets.ReadDerived(errors);
            int overrides;
            var derivedCopies = CopyDerived(derived, seen, reports, errors, out overrides);
            ImportSprites(errors);
            var configured = ConfigureSprites(errors);

            var summary = Summarize(sheets.Count, tiles, sprites, derivedCopies, derived.Count, overrides, configured,
                reports, errors);
            Debug.Log("[HudPreviewSpriteCutter] " + summary);
            return summary;
        }

        /// <summary>Measures, names, writes and verifies one sheet, appending its report line.</summary>
        private static void ProcessSheet(HudSheetSpec sheet, HashSet<string> seen, List<string> reports,
                                         List<string> errors, out int tiles, out int written)
        {
            tiles = 0;
            written = 0;

            var full = HudPreviewPaths.Full(sheet.path);
            if (!File.Exists(full))
                throw new FileNotFoundException("The sheet '" + sheet.stem + "' is not at '" + full + "'.", full);

            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(full)))
                    throw new InvalidDataException("Could not decode the sheet '" + sheet.stem + "' at '" + full + "'.");

                var measured = CharacterCreatorAtlasSlicer.Measure(texture.GetPixels32(), texture.width, texture.height);
                tiles = measured.Count;
                WriteUnityRects(sheet.stem, measured, texture.height);

                written = WriteSheetSprites(sheet, texture, measured, HudPreviewSheets.ReadNames(sheet, errors), seen,
                    errors);
                written += WriteSubrectSprites(sheet, texture, HudPreviewSheets.ReadSubrects(sheet, errors), seen,
                    errors);

                reports.Add(DescribeSheet(sheet, tiles, written,
                    CompareWithOffline(sheet.stem, measured, texture.height, errors)));
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }
    }
}
