using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Strips every tile the slicer found out of the atlas, into one sheet that can be LOOKED at.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS SEPARATELY FROM THE EXTRACTOR. The atlas's names are assigned by POSITION - which column a
    ///     tile sits in, which row band it falls in - and that is only ever a guess about what the tile IS. When the
    ///     guesses are wrong, every consumer resolves a name to the wrong art, and nothing errors: the UI simply shows
    ///     dice where a back button belongs. Nothing in the pipeline can catch that, because a tile called
    ///     <c>Btn_Back_Default</c> that contains a die is still a perfectly valid sprite.
    ///     <para>
    ///         So the tiles are laid out with their coordinates printed over them, in reading order, and a person
    ///         decides what each one is. That is the only step in this pipeline that cannot be automated, and it is
    ///         worth doing once: it turns the naming from a guess into a table.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorIconContactSheet
    {
        private const string AtlasPath = "Assets/02_Shared/Art/UI/charactercreatoricons.png";

        private const string RectsPath = "artifacts/character-creator/atlas-rects.txt";

        private const string OutputPath = "artifacts/character-creator/atlas-contact-sheet.png";

        private const string IndexPath = "artifacts/character-creator/atlas-contact-sheet.txt";

        /// <summary>How many sheets to split the tiles across, so a wide sheet does not get downscaled to nothing.</summary>
        private const int Sheets = 3;

        /// <summary>Cell size in the sheet, in pixels.</summary>
        private const int Cell = 300;

        private const int Columns = 4;

        [MenuItem("Tools/Character Creator/Dump Atlas Contact Sheet")]
        public static void Run()
        {
            var atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
            if (atlas == null)
            {
                Debug.LogWarning("[CharacterCreatorIconContactSheet] No texture at " + AtlasPath);
                return;
            }

            var tiles = Parse();
            if (tiles.Count == 0)
            {
                Debug.LogWarning("[CharacterCreatorIconContactSheet] No tiles in " + RectsPath
                                 + " - run Tools > Character Creator > Slice Icon Atlas first.");
                return;
            }

            var pixels = ReadPixels(atlas);

            try
            {
                var index = new StringBuilder();
                index.AppendLine("tile index -> art rect (yTop is distance from the art's top edge)");
                index.AppendLine();

                // SPLIT ACROSS SEVERAL SHEETS. One image holding 107 tiles is downscaled by whatever views it until
                // each tile is a few pixels across, which is useless for the one job this exists to do: recognising
                // what each tile is. Fewer, larger sheets stay readable.
                var perSheet = Mathf.CeilToInt((float)tiles.Count / Sheets);

                for (var sheetIndex = 0; sheetIndex < Sheets; sheetIndex++)
                {
                    var first = sheetIndex * perSheet;
                    if (first >= tiles.Count) break;

                    var count = Mathf.Min(perSheet, tiles.Count - first);
                    WriteSheet(pixels, atlas, tiles, first, count, sheetIndex, index);
                }

                File.WriteAllText(IndexPath, index.ToString());
                Debug.Log("[CharacterCreatorIconContactSheet] " + tiles.Count + " tiles -> " + OutputPath
                          + " (" + Sheets + " sheets, index " + IndexPath + ")");
            }
            finally
            {
                Object.DestroyImmediate(pixels);
            }
        }

        private static void WriteSheet(Texture2D pixels, Texture2D atlas, List<Tile> tiles, int first, int count,
                                       int sheetIndex, StringBuilder index)
        {
            var rows = Mathf.CeilToInt((float)count / Columns);
            var sheet = new Texture2D(Columns * Cell, rows * Cell, TextureFormat.RGBA32, false);

            // Checkerboard behind the tiles: these are cut-outs, and a transparent glyph on a transparent background
            // is invisible - which is exactly how a correct tile gets mistaken for a failed extraction.
            var backdrop = new Color[sheet.width * sheet.height];
            for (var i = 0; i < backdrop.Length; i++)
            {
                var x = i % sheet.width;
                var y = i / sheet.width;
                var light = ((x / 16) + (y / 16)) % 2 == 0;
                backdrop[i] = light ? new Color(0.22f, 0.22f, 0.25f, 1f) : new Color(0.14f, 0.14f, 0.16f, 1f);
            }

            sheet.SetPixels(backdrop);

            try
            {
                for (var i = 0; i < count; i++)
                {
                    var tileIndex = first + i;
                    var tile = tiles[tileIndex];
                    Blit(pixels, atlas.width, atlas.height, tile, sheet, i);

                    index.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "[{0,3}] sheet {1} pos ({2},{3})   x {4,4} y {5,4} w {6,3} h {7,3}   (yTop {8,3})",
                        tileIndex, sheetIndex, i % Columns, i / Columns, tile.X, tile.Y, tile.W, tile.H, tile.YTop));
                }

                sheet.Apply();
                var path = OutputPath.Replace(".png", "-" + (sheetIndex + 1) + ".png");
                File.WriteAllBytes(path, sheet.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(sheet);
            }
        }

        /// <summary>Draws one tile into its cell, scaled down if it is wider than a cell.</summary>
        private static void Blit(Texture2D atlas, int atlasWidth, int atlasHeight, Tile tile,
                                 Texture2D sheet, int index)
        {
            var cellX = (index % Columns) * Cell;
            var cellY = (Columns == 0 ? 0 : (index / Columns)) * Cell;

            var scale = Mathf.Min(1f, Mathf.Min((Cell - 8f) / tile.W, (Cell - 8f) / tile.H));
            var drawW = Mathf.Max(1, Mathf.RoundToInt(tile.W * scale));
            var drawH = Mathf.Max(1, Mathf.RoundToInt(tile.H * scale));

            var x = Mathf.Clamp(tile.X, 0, Mathf.Max(0, atlasWidth - 1));
            var y = Mathf.Clamp(tile.Y, 0, Mathf.Max(0, atlasHeight - 1));
            var w = Mathf.Min(tile.W, atlasWidth - x);
            var h = Mathf.Min(tile.H, atlasHeight - y);
            if (w <= 0 || h <= 0) return;

            var source = atlas.GetPixels(x, y, w, h);
            var target = new Color[drawW * drawH];

            for (var ty = 0; ty < drawH; ty++)
            for (var tx = 0; tx < drawW; tx++)
            {
                var sx = Mathf.Clamp(tx * w / drawW, 0, w - 1);
                var sy = Mathf.Clamp(ty * h / drawH, 0, h - 1);
                target[ty * drawW + tx] = source[sy * w + sx];
            }

            var originX = cellX + (Cell - drawW) / 2;
            var originY = cellY + (Cell - drawH) / 2;

            // PNG rows run bottom-up, and the sheet is indexed the same way, so the first tile sits at the TOP only
            // if the row is counted down from the sheet's height.
            var flippedY = sheet.height - originY - drawH;
            sheet.SetPixels(originX, flippedY, drawW, drawH, target);
        }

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

        private struct Tile
        {
            public int X;
            public int Y;
            public int W;
            public int H;
            public int YTop;
        }

        private static List<Tile> Parse()
        {
            var tiles = new List<Tile>();
            var full = Path.GetFullPath(RectsPath);
            if (!File.Exists(full)) return tiles;

            foreach (var line in File.ReadAllLines(full))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("x ")) continue;

                var parts = trimmed.Replace("(", " ").Replace(")", " ").Split(' ');
                var tile = new Tile();
                for (var i = 0; i + 1 < parts.Length; i++)
                {
                    if (parts[i].Length == 0) continue;
                    if (!int.TryParse(parts[i + 1], out var value)) continue;

                    switch (parts[i])
                    {
                        case "x": tile.X = value; break;
                        case "y": tile.Y = value; break;
                        case "w": tile.W = value; break;
                        case "h": tile.H = value; break;
                        case "yTop": tile.YTop = value; break;
                    }
                }

                if (tile.W > 0 && tile.H > 0) tiles.Add(tile);
            }

            return tiles;
        }
    }
}
