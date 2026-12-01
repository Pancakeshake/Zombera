// GodotStreetscapeDresser.SignAtlas.cs — gate3-r19 #4: crisp procedural shop wordmarks.
// A tiny 5x7 bitmap font renders six 256x64 ImageTextures (bold white letters on a coloured board) so
// 02/05/08 read real names (MARKET/CLINIC/BAKERY/CAFE/TOOLS/CHEMIST) instead of placeholder cream bars.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private static readonly string[] SignWords = { "MARKET", "CLINIC", "BAKERY", "CAFE", "TOOLS", "CHEMIST", "DELI", "HARDWARE" };
        private static readonly Color[] SignWordBg =
        {
            new(0.18f, 0.48f, 0.24f), new(0.72f, 0.19f, 0.14f), new(0.80f, 0.60f, 0.16f),
            new(0.16f, 0.55f, 0.56f), new(0.36f, 0.40f, 0.46f), new(0.17f, 0.32f, 0.66f),
            new(0.42f, 0.22f, 0.52f), new(0.78f, 0.42f, 0.12f),
        };

        // 5x7 glyphs, row-major, bit 4 = leftmost column. Only the letters the six words need.
        private static readonly Dictionary<char, byte[]> Glyphs = new()
        {
            ['A'] = new byte[] { 0b01110, 0b10001, 0b10001, 0b11111, 0b10001, 0b10001, 0b10001 },
            ['D'] = new byte[] { 0b11110, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b11110 },
            ['W'] = new byte[] { 0b10001, 0b10001, 0b10001, 0b10001, 0b10101, 0b10101, 0b01010 },
            ['B'] = new byte[] { 0b11110, 0b10001, 0b10001, 0b11110, 0b10001, 0b10001, 0b11110 },
            ['C'] = new byte[] { 0b01111, 0b10000, 0b10000, 0b10000, 0b10000, 0b10000, 0b01111 },
            ['E'] = new byte[] { 0b11111, 0b10000, 0b10000, 0b11110, 0b10000, 0b10000, 0b11111 },
            ['F'] = new byte[] { 0b11111, 0b10000, 0b10000, 0b11110, 0b10000, 0b10000, 0b10000 },
            ['H'] = new byte[] { 0b10001, 0b10001, 0b10001, 0b11111, 0b10001, 0b10001, 0b10001 },
            ['I'] = new byte[] { 0b11111, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b11111 },
            ['K'] = new byte[] { 0b10001, 0b10010, 0b10100, 0b11000, 0b10100, 0b10010, 0b10001 },
            ['L'] = new byte[] { 0b10000, 0b10000, 0b10000, 0b10000, 0b10000, 0b10000, 0b11111 },
            ['M'] = new byte[] { 0b10001, 0b11011, 0b10101, 0b10101, 0b10001, 0b10001, 0b10001 },
            ['N'] = new byte[] { 0b10001, 0b11001, 0b10101, 0b10011, 0b10001, 0b10001, 0b10001 },
            ['O'] = new byte[] { 0b01110, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01110 },
            ['R'] = new byte[] { 0b11110, 0b10001, 0b10001, 0b11110, 0b10100, 0b10010, 0b10001 },
            ['S'] = new byte[] { 0b01111, 0b10000, 0b10000, 0b01110, 0b00001, 0b00001, 0b11110 },
            ['T'] = new byte[] { 0b11111, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100 },
            ['Y'] = new byte[] { 0b10001, 0b10001, 0b01010, 0b00100, 0b00100, 0b00100, 0b00100 },
        };

        private ImageTexture[] _wordTex;
        private ImageTexture[] WordTextures => _wordTex ??= BuildWordTextures();

        private static ImageTexture[] BuildWordTextures()
        {
            const int w = 256, h = 64, s = 5; // pixel size per glyph cell
            var white = new Color(0.97f, 0.97f, 0.95f);
            var outp = new ImageTexture[SignWords.Length];
            for (var k = 0; k < SignWords.Length; k++)
            {
                var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
                img.Fill(SignWordBg[k % SignWordBg.Length]);
                var word = SignWords[k];
                int cell = 5 * s + s; // 5 cols + one-cell space
                int totalW = word.Length * 5 * s + (word.Length - 1) * s;
                int x0 = (w - totalW) / 2, y0 = (h - 7 * s) / 2, gx = x0;
                foreach (var c in word)
                {
                    if (Glyphs.TryGetValue(c, out var rows))
                        for (var r = 0; r < 7; r++)
                            for (var col = 0; col < 5; col++)
                                if ((rows[r] & (1 << (4 - col))) != 0)
                                    for (var py = 0; py < s; py++)
                                        for (var px = 0; px < s; px++)
                                            img.SetPixel(gx + col * s + px, y0 + r * s + py, white);
                    gx += cell;
                }
                outp[k] = ImageTexture.CreateFromImage(img);
            }
            return outp;
        }
    }
}
