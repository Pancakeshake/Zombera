using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;
using Tile = Zombera.Editor.CharacterCreatorUI.CharacterCreatorAtlasSlicer.Tile;

namespace Zombera.Editor
{
    /// <summary>
    ///     The evidence half of a slice: the report file, and the crops that let the result be looked at instead of
    ///     trusted.
    /// </summary>
    /// <remarks>
    ///     SPLIT OUT AT THE 500-LINE RULE, along the seam that matters. Everything here runs AFTER the sprites are
    ///     published and cannot change them - it only describes what was published - so a failure in this file is a
    ///     missing picture, never a wrong slice.
    /// </remarks>
    public static partial class UiSheetSlicer
    {
        /// <summary>
        ///     Writes the run's report.
        /// </summary>
        /// <remarks>
        ///     WRITTEN ON FAILURE TOO, and always carrying a <c>state=</c> line. A stale rects file is worse than no
        ///     file, because every reader downstream agrees with it - which is exactly how a broken slice came to
        ///     look like a working one on the character-creator atlas.
        /// </remarks>
        private static void WriteReport(UiSheetSpec spec, string text)
        {
            var directory = Path.GetDirectoryName(spec.RectsPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            File.WriteAllText(spec.RectsPath, text);
        }

        /// <summary>Writes one PNG per tile plus a contact sheet, so the slice can be looked at rather than trusted.</summary>
        private static void WriteCrops(UiSheetSpec spec, Color32[] pixels, int sheetWidth, List<NamedTile> named)
        {
            var directory = Path.GetFullPath(spec.CropFolder);
            Directory.CreateDirectory(directory);

            foreach (var entry in named)
                WritePng(pixels, sheetWidth, entry.TileRect, Path.Combine(directory, entry.Name + ".png"));

            WriteContactSheet(spec, pixels, sheetWidth, named, Path.Combine(directory, "_all.png"));
        }

        private static void WritePng(Color32[] pixels, int sheetWidth, Tile tile, string path)
        {
            var texture = new Texture2D(tile.W, tile.H, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(Crop(pixels, sheetWidth, tile));
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        ///     Copies one tile out of the sheet, row for row.
        /// </summary>
        /// <remarks>
        ///     NO FLIP IS NEEDED, AND ADDING ONE WOULD MIRROR EVERY SPRITE. Both sides are Unity's convention - origin
        ///     bottom-left - because <c>GetPixels32</c> hands back bottom-up rows and the rects came out of the same
        ///     measurement that reads them.
        /// </remarks>
        private static Color32[] Crop(Color32[] pixels, int sheetWidth, Tile tile)
        {
            var cropped = new Color32[tile.W * tile.H];
            for (var y = 0; y < tile.H; y++)
            {
                var source = (tile.YTop + y) * sheetWidth + tile.XTop;
                var destination = y * tile.W;
                for (var x = 0; x < tile.W; x++) cropped[destination + x] = pixels[source + x];
            }

            return cropped;
        }

        /// <summary>
        ///     All sixteen tiles on one image, in sheet order, at half scale - one glance instead of sixteen files.
        /// </summary>
        private static void WriteContactSheet(UiSheetSpec spec, Color32[] pixels, int sheetWidth,
            List<NamedTile> named, string path)
        {
            var columns = spec.Columns.Length;
            var cellWidth = 0;
            var cellHeight = 0;
            foreach (var entry in named)
            {
                if (entry.TileRect.W > cellWidth) cellWidth = entry.TileRect.W;
                if (entry.TileRect.H > cellHeight) cellHeight = entry.TileRect.H;
            }

            cellWidth = (cellWidth + 1) / 2;
            cellHeight = (cellHeight + 1) / 2;

            var sheetWidthPx = cellWidth * columns;
            var sheetHeightPx = cellHeight * 2;
            var sheet = new Color32[sheetWidthPx * sheetHeightPx];

            for (var i = 0; i < named.Count; i++)
            {
                var tile = named[i].TileRect;
                var column = i / 2;

                // Resting on the upper strip and lit on the lower, matching how the sheet itself is laid out. The
                // texture's rows run bottom-up, so the UPPER strip is the one at the larger y.
                var stripBottom = i % 2 == 0 ? cellHeight : 0;

                var width = tile.W / 2;
                var height = tile.H / 2;
                var originX = column * cellWidth + (cellWidth - width) / 2;
                var originY = stripBottom + (cellHeight - height) / 2;

                for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                    sheet[(originY + y) * sheetWidthPx + originX + x] =
                        pixels[(tile.YTop + y * 2) * sheetWidth + tile.XTop + x * 2];
            }

            var texture = new Texture2D(sheetWidthPx, sheetHeightPx, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(sheet);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }
    }
}
