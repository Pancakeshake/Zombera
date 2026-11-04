// Tiny 5x7 pixel font so the static PNGs carry readable labels without any dependency.
using System;
using System.Collections.Generic;
using Zombera.NpcDialogueLab.Render;

namespace Zombera.NpcDialogueLab.Lab.Render
{
    public static class PixelFont
    {
        public const int GlyphWidth = 5;
        public const int GlyphHeight = 7;
        public const int GlyphAdvance = 6;

        private static readonly Dictionary<char, string[]> Glyphs = BuildGlyphs();

        public static int Measure(string text, int scale)
        {
            if (string.IsNullOrEmpty(text) || scale <= 0)
            {
                return 0;
            }

            return text.Length * GlyphAdvance * scale - scale;
        }

        /// <summary>Draws uppercase text; lowercase is folded to uppercase, unknown chars become '?'.</summary>
        public static void Draw(Raster raster, int x, int y, string text, int scale, Rgb color)
        {
            if (string.IsNullOrEmpty(text) || scale <= 0)
            {
                return;
            }

            for (int i = 0; i < text.Length; i++)
            {
                char key = char.ToUpperInvariant(text[i]);
                string[] rows;
                if (!Glyphs.TryGetValue(key, out rows))
                {
                    rows = Glyphs['?'];
                }

                int originX = x + i * GlyphAdvance * scale;
                DrawGlyph(raster, originX, y, rows, scale, color);
            }
        }

        private static void DrawGlyph(Raster raster, int x, int y, string[] rows, int scale, Rgb color)
        {
            for (int row = 0; row < GlyphHeight; row++)
            {
                string bits = rows[row];
                for (int column = 0; column < GlyphWidth; column++)
                {
                    if (bits[column] != '1')
                    {
                        continue;
                    }

                    FillBlock(raster, x + column * scale, y + row * scale, scale, color);
                }
            }
        }

        private static void FillBlock(Raster raster, int x, int y, int scale, Rgb color)
        {
            for (int dy = 0; dy < scale; dy++)
            {
                for (int dx = 0; dx < scale; dx++)
                {
                    raster.SetPixel(x + dx, y + dy, color);
                }
            }
        }

        private static Dictionary<char, string[]> BuildGlyphs()
        {
            var glyphs = new Dictionary<char, string[]>(80);
            Add(glyphs, ' ', "00000/00000/00000/00000/00000/00000/00000");
            Add(glyphs, 'A', "01110/10001/10001/11111/10001/10001/10001");
            Add(glyphs, 'B', "11110/10001/10001/11110/10001/10001/11110");
            Add(glyphs, 'C', "01110/10001/10000/10000/10000/10001/01110");
            Add(glyphs, 'D', "11110/10001/10001/10001/10001/10001/11110");
            Add(glyphs, 'E', "11111/10000/10000/11110/10000/10000/11111");
            Add(glyphs, 'F', "11111/10000/10000/11110/10000/10000/10000");
            Add(glyphs, 'G', "01110/10001/10000/10111/10001/10001/01110");
            Add(glyphs, 'H', "10001/10001/10001/11111/10001/10001/10001");
            Add(glyphs, 'I', "11111/00100/00100/00100/00100/00100/11111");
            Add(glyphs, 'J', "00111/00010/00010/00010/00010/10010/01100");
            Add(glyphs, 'K', "10001/10010/10100/11000/10100/10010/10001");
            Add(glyphs, 'L', "10000/10000/10000/10000/10000/10000/11111");
            Add(glyphs, 'M', "10001/11011/10101/10101/10001/10001/10001");
            Add(glyphs, 'N', "10001/11001/10101/10011/10001/10001/10001");
            Add(glyphs, 'O', "01110/10001/10001/10001/10001/10001/01110");
            Add(glyphs, 'P', "11110/10001/10001/11110/10000/10000/10000");
            Add(glyphs, 'Q', "01110/10001/10001/10001/10101/10010/01101");
            Add(glyphs, 'R', "11110/10001/10001/11110/10100/10010/10001");
            Add(glyphs, 'S', "01111/10000/10000/01110/00001/00001/11110");
            Add(glyphs, 'T', "11111/00100/00100/00100/00100/00100/00100");
            Add(glyphs, 'U', "10001/10001/10001/10001/10001/10001/01110");
            Add(glyphs, 'V', "10001/10001/10001/10001/10001/01010/00100");
            Add(glyphs, 'W', "10001/10001/10001/10101/10101/11011/10001");
            Add(glyphs, 'X', "10001/10001/01010/00100/01010/10001/10001");
            Add(glyphs, 'Y', "10001/10001/01010/00100/00100/00100/00100");
            Add(glyphs, 'Z', "11111/00001/00010/00100/01000/10000/11111");
            Add(glyphs, '0', "01110/10001/10011/10101/11001/10001/01110");
            Add(glyphs, '1', "00100/01100/00100/00100/00100/00100/01110");
            Add(glyphs, '2', "01110/10001/00001/00010/00100/01000/11111");
            Add(glyphs, '3', "11110/00001/00001/01110/00001/00001/11110");
            Add(glyphs, '4', "00010/00110/01010/10010/11111/00010/00010");
            Add(glyphs, '5', "11111/10000/11110/00001/00001/10001/01110");
            Add(glyphs, '6', "00110/01000/10000/11110/10001/10001/01110");
            Add(glyphs, '7', "11111/00001/00010/00100/01000/01000/01000");
            Add(glyphs, '8', "01110/10001/10001/01110/10001/10001/01110");
            Add(glyphs, '9', "01110/10001/10001/01111/00001/00010/01100");
            Add(glyphs, '.', "00000/00000/00000/00000/00000/00110/00110");
            Add(glyphs, ',', "00000/00000/00000/00000/00110/00110/00100");
            Add(glyphs, '-', "00000/00000/00000/11111/00000/00000/00000");
            Add(glyphs, ':', "00000/00110/00110/00000/00110/00110/00000");
            Add(glyphs, '/', "00001/00010/00010/00100/01000/01000/10000");
            Add(glyphs, '%', "11001/11010/00010/00100/01000/01011/10011");
            Add(glyphs, '+', "00000/00100/00100/11111/00100/00100/00000");
            Add(glyphs, '=', "00000/00000/11111/00000/11111/00000/00000");
            Add(glyphs, '(', "00010/00100/01000/01000/01000/00100/00010");
            Add(glyphs, ')', "01000/00100/00010/00010/00010/00100/01000");
            Add(glyphs, '<', "00010/00100/01000/10000/01000/00100/00010");
            Add(glyphs, '>', "01000/00100/00010/00001/00010/00100/01000");
            Add(glyphs, '?', "01110/10001/00001/00010/00100/00000/00100");
            Add(glyphs, '!', "00100/00100/00100/00100/00100/00000/00100");
            Add(glyphs, '#', "01010/01010/11111/01010/11111/01010/01010");
            Add(glyphs, '\'', "00100/00100/00000/00000/00000/00000/00000");
            Add(glyphs, '"', "01010/01010/00000/00000/00000/00000/00000");
            Add(glyphs, '&', "01100/10010/10100/01000/10101/10010/01101");
            Add(glyphs, '*', "00000/10101/01110/11111/01110/10101/00000");
            Add(glyphs, ';', "00000/00110/00110/00000/00110/00110/00100");
            Add(glyphs, '[', "01110/01000/01000/01000/01000/01000/01110");
            Add(glyphs, ']', "01110/00010/00010/00010/00010/00010/01110");
            Add(glyphs, '$', "00100/01111/10100/01110/00101/11110/00100");
            return glyphs;
        }

        private static void Add(Dictionary<char, string[]> glyphs, char key, string rows)
        {
            glyphs[key] = rows.Split('/');
        }
    }
}
