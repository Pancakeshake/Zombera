#if UNITY_EDITOR
// CivilianLineupTool.DistanceMontage.cs
// THE PICTURE THE WHOLE TASK EXISTS FOR: one sheet, rows = tiers, columns = distances, every cell the
// nearest-neighbour crop for that (tier, distance). Plus the PNG writer every artefact in this mode goes
// through, including the true-size frames and the individual crops.
//
// WHY THE SHEET IS BUILT BY HAND. There is no image-composition utility in this project - the HUD art tools
// each write one texture - and the cells cannot be a fixed size: every distance gets its own INTEGER scale so
// its crop lands around 500 px tall, which is the point (the pixels are meant to be inspected, so they must not
// be resampled between the render and the sheet). So the layout is measured first (widest cell per column,
// tallest per row), then each cell is centred in its box and copied pixel for pixel. Nothing is scaled here.
//
// WHY A FAILED MONTAGE DOES NOT FAIL THE RUN. The individual crops are written BEFORE this runs and the report
// names them, so a sheet that cannot be built - a missing crop, an absurd size - is a logged warning. The brief
// for this mode says so explicitly: a clear set of named images beats a broken montage.
//
// WHY NO TEXT IS DRAWN INTO THE SHEET. A legacy TextMesh is world-space and cannot be blitted into a texture
// without rendering a second scene per label; a hand-rolled bitmap font would be a page of glyph data for four
// distance headers. The mapping is carried by the table in distance-sheet.txt and by the per-cell file names,
// which are unambiguous where a small unlabelled caption would not be. Cell (row, column) is documented there:
// rows are the roster in order, columns are 10 / 30 / 60 / 120 m in ascending order.
//
// PIXEL ORDER, ONCE. Crop pixels are bottom-up (GetPixels32 order) and Unity textures are bottom-up, so a cell
// is placed by converting its TOP edge into a bottom-up Y. That conversion happens in PlaceCell and nowhere
// else, which is the one place it can be read and checked.

using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    public static partial class CivilianLineupTool
    {
        /// <summary>Dark neutral gutters, so the green cells read as separate pictures rather than one field.</summary>
        private static readonly Color32 SheetBackground = new(16, 16, 16, 255);

        /// <summary>A light outline around each cell: without it a dark crop edge disappears into the gutter.</summary>
        private static readonly Color32 SheetBorderColour = new(150, 150, 150, 255);

        private const int SheetGutter = 10;
        private const int SheetBorder = 2;

        /// <summary>Refuse to build a texture this large. Four columns of 500 px crops is ~2500: nowhere near it.</summary>
        private const int MaxSheetSide = 8192;

        /// <summary>
        ///     Writes a pixel array as a PNG artefact. Null means it COULD NOT BE WRITTEN - never that the image was
        ///     empty - so a caller that needs the file must treat null as a failure.
        /// </summary>
        private static string WritePng(string fileName, Color32[] pixels, int width, int height)
        {
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length != width * height) return null;

            Texture2D texture = null;
            try
            {
                texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                return WriteArtifact(fileName, texture.EncodeToPNG());
            }
            finally
            {
                if (texture != null) Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        ///     Composes the contact sheet and writes it. Returns its path, or null with a reason in
        ///     <paramref name="error" /> - the caller logs that and the run continues on its named crops.
        /// </summary>
        private static string TryComposeDistanceSheet(List<DistanceCell> cells, int rows, int columns,
            out string error)
        {
            error = null;
            var missing = MissingCrops(cells);
            if (missing > 0)
            {
                error = missing + " cell(s) have no crop, so the sheet would have holes";
                return null;
            }

            var columnWidths = ColumnWidths(cells, columns);
            var rowHeights = RowHeights(cells, rows);
            var width = Total(columnWidths, columns);
            var height = Total(rowHeights, rows);
            if (width > MaxSheetSide || height > MaxSheetSide)
            {
                error = "the sheet would be " + width + "x" + height + " px";
                return null;
            }

            var sheet = Filled(width, height);
            var columnOffsets = Offsets(columnWidths);
            var rowOffsets = Offsets(rowHeights);
            for (var i = 0; i < cells.Count; i++)
                PlaceCell(sheet, width, height, cells[i], columnOffsets, rowOffsets, columnWidths, rowHeights);

            return WritePng(DistanceSheetName + ".png", sheet, width, height);
        }

        private static int MissingCrops(List<DistanceCell> cells)
        {
            var missing = 0;
            for (var i = 0; i < cells.Count; i++)
                if (cells[i].Crop == null)
                    missing++;

            return missing;
        }

        private static int[] ColumnWidths(List<DistanceCell> cells, int columns)
        {
            var widths = new int[columns];
            for (var i = 0; i < cells.Count; i++)
                widths[cells[i].Column] = Mathf.Max(widths[cells[i].Column], cells[i].CropWidth);

            return widths;
        }

        private static int[] RowHeights(List<DistanceCell> cells, int rows)
        {
            var heights = new int[rows];
            for (var i = 0; i < cells.Count; i++)
                heights[cells[i].Row] = Mathf.Max(heights[cells[i].Row], cells[i].CropHeight);

            return heights;
        }

        /// <summary>The sheet's extent across <paramref name="count" /> lanes, with a gutter on both outer edges.</summary>
        private static int Total(int[] sizes, int count)
        {
            var total = SheetGutter * (count + 1);
            for (var i = 0; i < count && i < sizes.Length; i++) total += sizes[i];
            return total;
        }

        /// <summary>Where each lane starts, with the first gutter included. Row offsets are measured from the TOP.</summary>
        private static int[] Offsets(int[] sizes)
        {
            var offsets = new int[sizes.Length];
            var running = SheetGutter;
            for (var i = 0; i < sizes.Length; i++)
            {
                offsets[i] = running;
                running += sizes[i] + SheetGutter;
            }

            return offsets;
        }

        private static Color32[] Filled(int width, int height)
        {
            var pixels = new Color32[width * height];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = SheetBackground;
            return pixels;
        }

        /// <summary>
        ///     Centres one crop in its cell box and copies it whole. This is the ONLY place a top-down row offset
        ///     becomes a bottom-up Y, which is why the conversion is spelled out rather than folded into Blit.
        /// </summary>
        private static void PlaceCell(Color32[] sheet, int sheetWidth, int sheetHeight, DistanceCell cell,
            int[] columnOffsets, int[] rowOffsets, int[] columnWidths, int[] rowHeights)
        {
            var x = columnOffsets[cell.Column] + (columnWidths[cell.Column] - cell.CropWidth) / 2;
            var top = rowOffsets[cell.Row] + (rowHeights[cell.Row] - cell.CropHeight) / 2;
            var y = sheetHeight - top - cell.CropHeight;
            Blit(cell.Crop, cell.CropWidth, cell.CropHeight, sheet, sheetWidth, sheetHeight, x, y);
            DrawBorder(sheet, sheetWidth, sheetHeight, new RectInt(x, y, cell.CropWidth, cell.CropHeight));
        }

        /// <summary>Row-by-row copy with no resampling: the sheet is a placement of pixels, not a render of them.</summary>
        private static void Blit(Color32[] source, int sourceWidth, int sourceHeight, Color32[] target,
            int targetWidth, int targetHeight, int x0, int y0)
        {
            for (var y = 0; y < sourceHeight; y++)
            {
                var targetY = y0 + y;
                if (targetY < 0 || targetY >= targetHeight) continue;

                var sourceRow = y * sourceWidth;
                var targetRow = targetY * targetWidth;
                for (var x = 0; x < sourceWidth; x++)
                {
                    var targetX = x0 + x;
                    if (targetX < 0 || targetX >= targetWidth) continue;

                    target[targetRow + targetX] = source[sourceRow + x];
                }
            }
        }

        /// <summary>An outline <see cref="SheetBorder" /> px thick, inside the cell's own rect.</summary>
        private static void DrawBorder(Color32[] target, int width, int height, RectInt rect)
        {
            for (var x = rect.xMin; x < rect.xMax; x++)
            for (var thickness = 0; thickness < SheetBorder; thickness++)
            {
                Plot(target, width, height, x, rect.yMin + thickness, SheetBorderColour);
                Plot(target, width, height, x, rect.yMax - 1 - thickness, SheetBorderColour);
            }

            for (var y = rect.yMin; y < rect.yMax; y++)
            for (var thickness = 0; thickness < SheetBorder; thickness++)
            {
                Plot(target, width, height, rect.xMin + thickness, y, SheetBorderColour);
                Plot(target, width, height, rect.xMax - 1 - thickness, y, SheetBorderColour);
            }
        }

        private static void Plot(Color32[] target, int width, int height, int x, int y, Color32 colour)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;

            target[y * width + x] = colour;
        }
    }
}
#endif
