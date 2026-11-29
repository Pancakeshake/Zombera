// OverlayLayers.cs — the opt-in map overlays (brief 45B item 6): population density as a heat shade,
// the outbreak front as a cell outline, and sheltering households as a house tint.
//
// The layer set is empty by default, and TopDownMap keeps its original drawing path in that case, so a
// plain run still writes the same PNGs as before (the seed-1 golden). Only `--layers ...` takes the new
// path. The legend uses a 3x5 bitmap font because the renderer has no text primitive and pulling in one
// would be a new dependency.

using System;
using System.Collections.Generic;

namespace Zombera.Sandbox.Render
{
    [Flags]
    internal enum OverlayLayer
    {
        None = 0,
        Density = 1,
        Front = 2,
        Sheltering = 4
    }

    internal static class OverlayLayers
    {
        /// <summary>Parses `density,front,sheltering` (case-insensitive, `none` clears the set).</summary>
        public static OverlayLayer Parse(string value)
        {
            var layers = OverlayLayer.None;
            if (string.IsNullOrWhiteSpace(value)) return layers;
            foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var name = raw.Trim();
                if (name.Equals("none", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("density", StringComparison.OrdinalIgnoreCase)) layers |= OverlayLayer.Density;
                else if (name.Equals("front", StringComparison.OrdinalIgnoreCase)) layers |= OverlayLayer.Front;
                else if (name.Equals("sheltering", StringComparison.OrdinalIgnoreCase))
                    layers |= OverlayLayer.Sheltering;
                else
                    throw new ArgumentException("unknown --layers value '" + name +
                                                "' (known: density, front, sheltering)");
            }

            return layers;
        }

        public static bool Has(this OverlayLayer layers, OverlayLayer wanted)
        {
            return (layers & wanted) != 0;
        }
    }

    /// <summary>3x5 bitmap font, enough for the short overlay labels. No external asset or font file.</summary>
    internal static class TinyFont
    {
        private static readonly Dictionary<char, string[]> Glyphs = BuildGlyphs();

        public static void Draw(Raster raster, int x, int y, string text, int scale, Rgb color)
        {
            var originX = x;
            foreach (var raw in text)
            {
                var character = char.ToUpperInvariant(raw);
                if (character == ' ')
                {
                    originX += 4 * scale;
                    continue;
                }

                if (!Glyphs.TryGetValue(character, out var rows))
                {
                    originX += 4 * scale;
                    continue;
                }

                for (var row = 0; row < rows.Length; row++)
                {
                    for (var column = 0; column < rows[row].Length; column++)
                    {
                        if (rows[row][column] != '1') continue;
                        FillRect(raster, originX + column * scale, y + row * scale, scale, scale, color);
                    }
                }

                originX += 4 * scale;
            }
        }

        private static void FillRect(Raster raster, int x, int y, int width, int height, Rgb color)
        {
            for (var py = 0; py < height; py++)
                for (var px = 0; px < width; px++)
                    raster.SetPixel(x + px, y + py, color);
        }

        private static Dictionary<char, string[]> BuildGlyphs()
        {
            return new Dictionary<char, string[]>
            {
                ['A'] = new[] { "010", "101", "111", "101", "101" },
                ['B'] = new[] { "110", "101", "110", "101", "110" },
                ['C'] = new[] { "011", "100", "100", "100", "011" },
                ['D'] = new[] { "110", "101", "101", "101", "110" },
                ['E'] = new[] { "111", "100", "110", "100", "111" },
                ['F'] = new[] { "111", "100", "110", "100", "100" },
                ['G'] = new[] { "011", "100", "101", "101", "011" },
                ['H'] = new[] { "101", "101", "111", "101", "101" },
                ['I'] = new[] { "111", "010", "010", "010", "111" },
                ['J'] = new[] { "001", "001", "001", "101", "010" },
                ['K'] = new[] { "101", "101", "110", "101", "101" },
                ['L'] = new[] { "100", "100", "100", "100", "111" },
                ['M'] = new[] { "101", "111", "111", "101", "101" },
                ['N'] = new[] { "101", "111", "111", "111", "101" },
                ['O'] = new[] { "010", "101", "101", "101", "010" },
                ['P'] = new[] { "110", "101", "110", "100", "100" },
                ['Q'] = new[] { "010", "101", "101", "110", "011" },
                ['R'] = new[] { "110", "101", "110", "101", "101" },
                ['S'] = new[] { "011", "100", "010", "001", "110" },
                ['T'] = new[] { "111", "010", "010", "010", "010" },
                ['U'] = new[] { "101", "101", "101", "101", "111" },
                ['V'] = new[] { "101", "101", "101", "101", "010" },
                ['W'] = new[] { "101", "101", "111", "111", "101" },
                ['X'] = new[] { "101", "101", "010", "101", "101" },
                ['Y'] = new[] { "101", "101", "010", "010", "010" },
                ['Z'] = new[] { "111", "001", "010", "100", "111" },
                ['0'] = new[] { "111", "101", "101", "101", "111" },
                ['1'] = new[] { "010", "110", "010", "010", "111" },
                ['2'] = new[] { "110", "001", "010", "100", "111" },
                ['3'] = new[] { "110", "001", "010", "001", "110" },
                ['4'] = new[] { "101", "101", "111", "001", "001" },
                ['5'] = new[] { "111", "100", "110", "001", "110" },
                ['6'] = new[] { "011", "100", "111", "101", "111" },
                ['7'] = new[] { "111", "001", "010", "010", "010" },
                ['8'] = new[] { "111", "101", "111", "101", "111" },
                ['9'] = new[] { "111", "101", "111", "001", "110" }
            };
        }
    }
}
