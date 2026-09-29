#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

#endregion

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Cuts the portrait block off the second icon sheet so the Hair and Beard rows can offer pressable icons.
    /// </summary>
    /// <remarks>
    ///     THE COLOUR TEST IS WHAT SEPARATES THE TWO SETS, NOT THE GEOMETRY. The portrait block sits in the same
    ///     horizontal band as the body-row icons and its tiles are the same order of size and shape, so neither position
    ///     nor dimensions tells them apart. What does: the row icons are a neutral white glyph on near-black and measure
    ///     a chroma of 1 to 4, while the portraits are skin and measure 42 to 59. Nothing measured lands between, so a
    ///     single threshold survives a re-export that moves the block by a few pixels, where a tighter pair of
    ///     fractions would not.
    ///     <para>
    ///         THE ICONS ARE NAMED BY READING ORDER, NOT BY WHAT THEY DEPICT. Which portrait suits which hairstyle is a
    ///         judgement about the art, and the rows pick an icon by index - so the names say where a tile came from
    ///         (<c>OptionIcon_03</c>) rather than claiming a meaning they cannot verify. There are more hairstyles in
    ///         the UMA library than there are portraits here, so the rows wrap around the set.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorOptionIconExtractor
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/CharacterCreatoricon2.png";

        private const string OutputDir = "Assets/02_Shared/Art/UI/CharacterCreator/Icons";

        private const string ReportPath = "artifacts/character-creator/option-icons.txt";

        /// <summary>Top edge of the portrait block, as a distance down from the sheet's top.</summary>
        private const float BlockTop = 480f;

        /// <summary>Bottom edge of the portrait block, as a distance down from the sheet's top.</summary>
        private const float BlockBottom = 720f;

        /// <summary>Left edge of the portrait block, in sheet pixels.</summary>
        private const float BlockLeft = 900f;

        /// <summary>Smallest tile that can be a portrait.</summary>
        private const int MinimumArea = 6000;

        /// <summary>
        ///     Mean channel spread, over a tile's opaque pixels, below which it is not a portrait.
        /// </summary>
        /// <remarks>
        ///     Measured: the row icons come out at 1 to 4 and the portraits at 42 to 59, so 35 sits in a gap forty
        ///     points wide rather than next to either set.
        /// </remarks>
        private const float MinimumChroma = 35f;

        /// <summary>
        ///     The Skin tab's three header glyphs, in the order the sheet draws them.
        /// </summary>
        /// <remarks>
        ///     NAMED BY POSITION, like the portraits, because nothing in the art says which glyph is which. They are the
        ///     bare squares - HAIR, SKIN and BEARD each also carry a word pill beneath, and the pill is deliberately NOT
        ///     composed in: these replace that word on the panel rather than repeating it.
        /// </remarks>
        private static readonly string[] HeaderNames = { "Icon_Hair", "Icon_Skin", "Icon_Beard" };

        /// <summary>Top edge of the header-glyph band, measured down from the sheet's top.</summary>
        private const float HeaderTop = 200f;

        /// <summary>Bottom edge of the header-glyph band.</summary>
        private const float HeaderBottom = 300f;

        /// <summary>
        ///     Right-hand limit of the header band, which has to stop before the body-row icons begin.
        /// </summary>
        /// <remarks>
        ///     HEIGHT sits about 130 pixels further right and is otherwise identical in size, colour and shape, so
        ///     without this bound it would be cut and named as BEARD.
        /// </remarks>
        private const float HeaderRight = 1330f;

        /// <summary>
        ///     Colour limit for a header glyph. Wider than the row icons' because the SKIN swatch is a colour, not a
        ///     white glyph - measured at 19.5 against the others' 2 to 6, and still far below the portraits' 42 to 59.
        /// </summary>
        private const float HeaderMaxChroma = 30f;

        public static void Extract()
        {
            var full = Path.GetFullPath(SheetPath);
            if (!File.Exists(full))
            {
                throw new FileNotFoundException("The second icon sheet is not at '" + full + "'.", full);
            }

            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(full)))
                    throw new InvalidOperationException("Could not decode " + full + ".");

                var pixels = texture.GetPixels32();
                var portraits = Portraits(pixels, texture.width, texture.height);
                portraits = ReadOrder(portraits, texture.height);

                Write(Report(portraits, texture.height));

                if (portraits.Count == 0)
                {
                    throw new InvalidOperationException(
                        "No portraits found on " + SheetPath + ". Full tile list: " + ReportPath);
                }

                var written = 0;
                for (var i = 0; i < portraits.Count; i++)
                {
                    var name = "OptionIcon_" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                    if (Write(pixels, texture.width, portraits[i], OutputDir + "/" + name + ".png")) written++;
                }

                CharacterCreatorIconExtractor.ConfigureSpritesIn(OutputDir);

                var headers = HeaderGlyphs(pixels, texture.width, texture.height);
                for (var i = 0; i < headers.Count && i < HeaderNames.Length; i++)
                {
                    Write(pixels, texture.width, headers[i], OutputDir + "/" + HeaderNames[i] + ".png");
                }

                if (headers.Count < HeaderNames.Length)
                {
                    throw new InvalidOperationException(
                        "Expected " + HeaderNames.Length + " header glyphs on " + SheetPath + " but found "
                        + headers.Count + ". Full tile list: " + ReportPath);
                }

                Debug.Log("[CharacterCreatorOptionIconExtractor] Wrote " + written + " option icons and "
                          + headers.Count + " header glyphs to " + OutputDir
                          + ". The Hair and Beard rows wrap around them when the library offers more styles.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>The tiles inside the portrait block: big enough, far enough right, and coloured.</summary>
        private static List<CharacterCreatorAtlasSlicer.Tile> Portraits(Color32[] pixels, int sheetWidth, int height)
        {
            var tiles = CharacterCreatorAtlasSlicer.Measure(pixels, sheetWidth, height);
            var found = new List<CharacterCreatorAtlasSlicer.Tile>();

            foreach (var tile in tiles)
            {
                // A tile from this slicer carries a UNITY y - a distance from the texture's bottom - so it is converted
                // before being compared against a top-down band.
                var top = height - (tile.YTop + tile.H);
                if (top < BlockTop || top > BlockBottom) continue;
                if (tile.XTop < BlockLeft) continue;
                if (tile.W * tile.H < MinimumArea) continue;
                if (Chroma(pixels, sheetWidth, tile) < MinimumChroma) continue;

                found.Add(tile);
            }

            return found;
        }

        /// <summary>
        ///     The three Skin-tab header glyphs: the squares left of the body-row icons, in reading order.
        /// </summary>
        private static List<CharacterCreatorAtlasSlicer.Tile> HeaderGlyphs(Color32[] pixels, int sheetWidth, int height)
        {
            var tiles = CharacterCreatorAtlasSlicer.Measure(pixels, sheetWidth, height);
            var found = new List<CharacterCreatorAtlasSlicer.Tile>();

            foreach (var tile in tiles)
            {
                var top = height - (tile.YTop + tile.H);
                if (top < HeaderTop || top > HeaderBottom) continue;
                if (tile.XTop < BlockLeft || tile.XTop > HeaderRight) continue;
                if (tile.W * tile.H < MinimumArea) continue;
                if (Chroma(pixels, sheetWidth, tile) > HeaderMaxChroma) continue;

                found.Add(tile);
            }

            found.Sort((a, b) => a.XTop.CompareTo(b.XTop));
            return found;
        }

        /// <summary>The mean channel spread of a tile's opaque pixels - high for skin, near zero for white on black.</summary>
        private static float Chroma(Color32[] pixels, int sheetWidth, CharacterCreatorAtlasSlicer.Tile tile)
        {
            var total = 0f;
            var count = 0;

            for (var row = 0; row < tile.H; row++)
            {
                var line = (tile.YTop + row) * sheetWidth + tile.XTop;
                for (var col = 0; col < tile.W; col++)
                {
                    var c = pixels[line + col];
                    if (c.a < CharacterCreatorAtlasSlicer.AlphaCutoff) continue;

                    total += Mathf.Max(c.r, Mathf.Max(c.g, c.b)) - Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                    count++;
                }
            }

            return count > 0 ? total / count : 0f;
        }

        /// <summary>
        ///     Reading order: the top row left to right, then the bottom row.
        /// </summary>
        /// <remarks>
        ///     ROWS ARE FOUND BY CLUSTERING, NOT BY DIVIDING. Tiles across one row do not share an edge exactly - measured,
        ///     the two rows start at 516 and 615 and neighbours differ by a pixel or two within a row - so a fixed
        ///     divisor can put two neighbours in different bands and reverse the order.
        /// </remarks>
        private static List<CharacterCreatorAtlasSlicer.Tile> ReadOrder(List<CharacterCreatorAtlasSlicer.Tile> tiles,
                                                                        int height)
        {
            var ordered = new List<CharacterCreatorAtlasSlicer.Tile>(tiles);
            ordered.Sort((a, b) =>
            {
                var rowA = height - (a.YTop + a.H);
                var rowB = height - (b.YTop + b.H);
                if (Mathf.Abs(rowA - rowB) > 20) return rowA.CompareTo(rowB);
                return a.XTop.CompareTo(b.XTop);
            });

            return ordered;
        }

        private static bool Write(Color32[] source, int sourceWidth, CharacterCreatorAtlasSlicer.Tile tile, string path)
        {
            var full = Path.GetFullPath(path);
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var composed = new Color32[tile.W * tile.H];
            for (var row = 0; row < tile.H; row++)
            {
                Array.Copy(source, (tile.YTop + row) * sourceWidth + tile.XTop,
                    composed, row * tile.W, tile.W);
            }

            Texture2D texture = null;
            try
            {
                texture = new Texture2D(tile.W, tile.H, TextureFormat.RGBA32, false);
                texture.SetPixels32(composed);
                texture.Apply();
                File.WriteAllBytes(full, texture.EncodeToPNG());
                return true;
            }
            catch (IOException e)
            {
                Debug.LogWarning("[CharacterCreatorOptionIconExtractor] Could not write " + full + ": " + e.Message);
                return false;
            }
            finally
            {
                if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static string Report(List<CharacterCreatorAtlasSlicer.Tile> portraits, int height)
        {
            var sb = new StringBuilder();
            sb.AppendLine("option portraits on " + SheetPath + " (sheet is " + height + " tall)");
            sb.AppendLine("bands are Unity y from the BOTTOM; 'top' is the same edge measured down from the top");
            sb.AppendLine();
            sb.AppendLine("portraits found: " + portraits.Count);

            for (var i = 0; i < portraits.Count; i++)
            {
                var t = portraits[i];
                sb.AppendLine("  [" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + "] x "
                              + t.XTop + " y " + t.YTop + "  " + t.W + "x" + t.H
                              + "  top " + (height - (t.YTop + t.H)));
            }

            return sb.ToString();
        }

        private static void Write(string text)
        {
            var dir = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ReportPath, text);
        }
    }
}
