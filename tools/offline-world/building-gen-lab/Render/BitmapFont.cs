using System;
using System.Collections.Generic;
using Zombera.Sandbox.Render;

namespace Zombera.BuildingGenLab
{
    /// <summary>
    ///     A tiny 5x7 bitmap font: upper-case letters, digits, and the punctuation labels need
    ///     (<c>- _ / . : = x</c>). Lower-case maps to upper-case. Not a general text renderer.
    /// </summary>
    public static class BitmapFont
    {
        public const int GlyphWidth = 5;
        public const int GlyphHeight = 7;
        public const int Advance = 6;

        private static readonly Dictionary<char, string[]> Glyphs = Build();

        public static int Measure(string text, int scale) =>
            text == null ? 0 : text.Length * Advance * scale;

        public static void Draw(Raster raster, int x, int y, string text, Rgb color, int scale = 1)
        {
            if (raster == null || string.IsNullOrEmpty(text))
                return;
            scale = scale < 1 ? 1 : scale;
            var cursor = x;
            foreach (var raw in text)
            {
                var ch = char.ToUpperInvariant(raw);
                if (ch == ' ')
                {
                    cursor += Advance * scale;
                    continue;
                }

                if (Glyphs.TryGetValue(ch, out var glyph))
                    DrawGlyph(raster, cursor, y, glyph, color, scale);
                cursor += Advance * scale;
            }
        }

        public static void DrawCentered(Raster raster, int centerX, int y, string text, Rgb color, int scale = 1)
        {
            Draw(raster, centerX - Measure(text, scale) / 2, y, text, color, scale);
        }

        private static void DrawGlyph(Raster raster, int x, int y, string[] glyph, Rgb color, int scale)
        {
            for (var row = 0; row < GlyphHeight; row++)
            for (var column = 0; column < GlyphWidth; column++)
            {
                if (glyph[row][column] != '#')
                    continue;
                for (var dy = 0; dy < scale; dy++)
                for (var dx = 0; dx < scale; dx++)
                    raster.SetPixel(x + column * scale + dx, y + row * scale + dy, color);
            }
        }

        private static Dictionary<char, string[]> Build()
        {
            var map = new Dictionary<char, string[]>(64);
            Add(map, 'A', ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
            Add(map, 'B', "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####.");
            Add(map, 'C', ".####", "#....", "#....", "#....", "#....", "#....", ".####");
            Add(map, 'D', "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####.");
            Add(map, 'E', "#####", "#....", "#....", "####.", "#....", "#....", "#####");
            Add(map, 'F', "#####", "#....", "#....", "####.", "#....", "#....", "#....");
            Add(map, 'G', ".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".###.");
            Add(map, 'H', "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
            Add(map, 'I', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####");
            Add(map, 'J', "..###", "...#.", "...#.", "...#.", "...#.", "#..#.", ".##..");
            Add(map, 'K', "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#");
            Add(map, 'L', "#....", "#....", "#....", "#....", "#....", "#....", "#####");
            Add(map, 'M', "#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#", "#...#");
            Add(map, 'N', "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#");
            Add(map, 'O', ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
            Add(map, 'P', "####.", "#...#", "#...#", "####.", "#....", "#....", "#....");
            Add(map, 'Q', ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#");
            Add(map, 'R', "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#");
            Add(map, 'S', ".####", "#....", "#....", ".###.", "....#", "....#", "####.");
            Add(map, 'T', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
            Add(map, 'U', "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
            Add(map, 'V', "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#..");
            Add(map, 'W', "#...#", "#...#", "#...#", "#...#", "#.#.#", "##.##", "#...#");
            Add(map, 'X', "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#");
            Add(map, 'Y', "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#..");
            Add(map, 'Z', "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####");
            Add(map, '0', ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###.");
            Add(map, '1', "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###.");
            Add(map, '2', ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####");
            Add(map, '3', "####.", "....#", "....#", ".###.", "....#", "....#", "####.");
            Add(map, '4', "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#.");
            Add(map, '5', "#####", "#....", "####.", "....#", "....#", "#...#", ".###.");
            Add(map, '6', "..##.", ".#...", "#....", "####.", "#...#", "#...#", ".###.");
            Add(map, '7', "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#...");
            Add(map, '8', ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###.");
            Add(map, '9', ".###.", "#...#", "#...#", ".####", "....#", "...#.", ".##..");
            Add(map, '-', ".....", ".....", ".....", "#####", ".....", ".....", ".....");
            Add(map, '_', ".....", ".....", ".....", ".....", ".....", ".....", "#####");
            Add(map, '/', "....#", "....#", "...#.", "..#..", ".#...", "#....", "#....");
            Add(map, '.', ".....", ".....", ".....", ".....", ".....", ".##..", ".##..");
            Add(map, ':', ".....", ".##..", ".##..", ".....", ".##..", ".##..", ".....");
            Add(map, '=', ".....", ".....", "#####", ".....", "#####", ".....", ".....");
            return map;
        }

        private static void Add(Dictionary<char, string[]> map, char ch, params string[] rows)
        {
            if (rows.Length != GlyphHeight)
                throw new ArgumentException("glyph " + ch + " needs " + GlyphHeight + " rows");
            map[ch] = rows;
        }
    }
}
