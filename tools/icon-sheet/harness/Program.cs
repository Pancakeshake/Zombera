using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using Zombera.Editor.CharacterCreatorUI;

namespace IconSheetHarness
{
    /// <summary>
    ///     Runs the project's real <see cref="CharacterCreatorAtlasSlicer.Measure(Color32[], int, int)" />
    ///     offline against a PNG, and writes its tiles as JSON.
    /// </summary>
    /// <remarks>
    ///     THE SLICER IS LINKED, NOT REIMPLEMENTED. The csproj compiles the actual file from
    ///     Assets/Editor/CharacterCreatorUI unmodified. Everything Unity-specific this harness has to
    ///     do is confined to what Measure's call sites need: decode the PNG, hand it over in
    ///     GetPixels32 order (row 0 = BOTTOM), and keep Debug.Log from reaching a native logger that
    ///     does not exist outside the editor.
    /// </remarks>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            // Positional: <sheet.png> <rects.json> [staging.json]. Options select which of the slicer's
            // EXISTING public entry points is called; the default stays Measure(px, w, h) so the
            // original sheet's output is untouched.
            var positionals = new List<string>();
            var entry = "measure";
            var minLuminance = 200f;
            var maxSaturation = 40;

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (arg == "--entry" && i + 1 < args.Length)
                {
                    entry = args[++i];
                }
                else if (arg == "--min-luminance" && i + 1 < args.Length)
                {
                    minLuminance = float.Parse(args[++i], CultureInfo.InvariantCulture);
                }
                else if (arg == "--max-saturation" && i + 1 < args.Length)
                {
                    maxSaturation = int.Parse(args[++i], CultureInfo.InvariantCulture);
                }
                else
                {
                    positionals.Add(arg);
                }
            }

            if (entry != "measure" && entry != "colourkey" && entry != "backdrop")
            {
                Console.Error.WriteLine("unknown --entry '" + entry
                                        + "' (expected measure, colourkey or backdrop)");
                return 2;
            }

            if (positionals.Count != 2 && positionals.Count != 3)
            {
                Console.Error.WriteLine("usage: IconSheetHarness <sheet.png> <rects.json> [staging.json]"
                                        + " [--entry measure|colourkey|backdrop]"
                                        + " [--min-luminance 200] [--max-saturation 40]");
                return 2;
            }

            var pngPath = Path.GetFullPath(positionals[0]);
            var jsonPath = Path.GetFullPath(positionals[1]);
            var stagingPath = positionals.Count == 3 ? Path.GetFullPath(positionals[2]) : null;

            // ---- DEBUG FIRST -------------------------------------------------------------
            // Measure logs (BuildOccupied always logs which key it chose). Outside Unity that
            // call reaches an internal native logger and throws. Disabling the logger is the
            // supported way to stop it; if the property itself throws, that exact exception is
            // reported rather than hidden or worked around by editing the slicer.
            var loggerDisabled = "no";
            try
            {
                UnityEngine.Debug.unityLogger.logEnabled = false;
                loggerDisabled = "yes";
                Console.WriteLine("[harness] UnityEngine.Debug.unityLogger.logEnabled = false");
            }
            catch (Exception e)
            {
                Console.WriteLine("[harness] could not disable UnityEngine.Debug logger: "
                                  + Describe(e));
            }

            // ---- LOAD -------------------------------------------------------------------
            Color32[] pixels;
            int width, height;
            try
            {
                pixels = LoadPng(pngPath, out width, out height);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[harness] PNG load failed: " + Describe(e));
                return 1;
            }

            long zero = 0, high = 0, atOrBelowCutoff = 0;
            for (var i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].a == 0) zero++;
                if (pixels[i].a > 250) high++;
                if (pixels[i].a <= CharacterCreatorAtlasSlicer.AlphaCutoff) atOrBelowCutoff++;
            }

            // Same test BuildOccupied makes internally; printed so the report can name the path taken.
            var hasAlpha = (float)atOrBelowCutoff / pixels.Length >= 0.02f;

            Console.WriteLine("[harness] loaded " + pngPath);
            Console.WriteLine("[harness] size " + width + "x" + height + ", " + pixels.Length + " pixels");
            Console.WriteLine("[harness] alpha==0: " + zero + " (" + Pct(zero, pixels.Length)
                              + "%), alpha>250: " + high + " (" + Pct(high, pixels.Length) + "%)");
            Console.WriteLine("[harness] alpha<=" + CharacterCreatorAtlasSlicer.AlphaCutoff + ": "
                              + atOrBelowCutoff + " (" + Pct(atOrBelowCutoff, pixels.Length) + "%)");
            Console.WriteLine("[harness] BuildOccupied would take: "
                              + (hasAlpha ? "ALPHA" : "COLOUR-KEY") + " path (hasAlpha=" + hasAlpha + ")");
            Console.WriteLine("[harness] row 0 of Color32[] = bottom row of the image");

            // ---- MEASURE (the real thing) -----------------------------------------------
            List<CharacterCreatorAtlasSlicer.Tile> tiles;
            try
            {
                if (entry == "colourkey")
                {
                    Console.WriteLine("[harness] call: Measure(px, w, h, forceColourKey: true)");
                    tiles = CharacterCreatorAtlasSlicer.Measure(pixels, width, height, true);
                }
                else if (entry == "backdrop")
                {
                    Console.WriteLine("[harness] call: MeasureByBackdrop(px, w, h, minLuminance: "
                                      + minLuminance.ToString("0.##", CultureInfo.InvariantCulture)
                                      + ", maxSaturation: " + maxSaturation + ")");
                    tiles = CharacterCreatorAtlasSlicer.MeasureByBackdrop(pixels, width, height, minLuminance,
                        maxSaturation);
                }
                else
                {
                    Console.WriteLine("[harness] call: Measure(px, w, h)");
                    tiles = CharacterCreatorAtlasSlicer.Measure(pixels, width, height);
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[harness] Measure threw: " + Describe(e));
                Console.Error.WriteLine(e);
                return 1;
            }

            Console.WriteLine("[harness] Measure returned " + tiles.Count + " tiles");

            // ---- WRITE ------------------------------------------------------------------
            // Tile.YTop holds the distance from the BOTTOM, because Components() labels rows in
            // GetPixels32 order (see the slicer's own Write()). yTop in the JSON is therefore the
            // top-down figure, yUnity the bottom-left Unity sprite figure:
            //     yTop   = height - (tile.YTop + tile.H)
            //     yUnity = height - (yTop + tile.H) = tile.YTop
            var sb = new StringBuilder();
            sb.Append('[');
            for (var i = 0; i < tiles.Count; i++)
            {
                var t = tiles[i];
                var yTop = height - (t.YTop + t.H);
                var yUnity = height - (yTop + t.H);

                if (i > 0) sb.Append(',');
                sb.Append('\n').Append("  {\"index\":").Append(i)
                  .Append(",\"xTop\":").Append(t.XTop)
                  .Append(",\"yTop\":").Append(yTop)
                  .Append(",\"w\":").Append(t.W)
                  .Append(",\"h\":").Append(t.H)
                  .Append(",\"xUnity\":").Append(t.XTop)
                  .Append(",\"yUnity\":").Append(yUnity)
                  .Append('}');
            }
            sb.Append("\n]\n");

            var writtenPath = jsonPath;
            try
            {
                File.WriteAllText(jsonPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (UnauthorizedAccessException e) when (stagingPath != null)
            {
                // Some sandboxes deny writes under artifacts/ to spawned .NET processes while
                // allowing the shell and Python. Stage it and let Run-Slicer.ps1 place the file.
                Console.WriteLine("[harness] cannot write " + jsonPath + " (" + e.Message
                                  + "); staging to " + stagingPath);
                Directory.CreateDirectory(Path.GetDirectoryName(stagingPath) ?? ".");
                File.WriteAllText(stagingPath, sb.ToString(), new UTF8Encoding(false));
                writtenPath = stagingPath;
            }

            Console.WriteLine("[harness] wrote " + writtenPath);
            if (!string.Equals(writtenPath, jsonPath, StringComparison.OrdinalIgnoreCase))
                Console.WriteLine("[harness] STAGED=" + writtenPath);
            Console.WriteLine("[harness] debug_logger_disabled=" + loggerDisabled);
            return 0;
        }

        /// <summary>Decodes the PNG straight into Unity's Color32, bottom row first.</summary>
        private static Color32[] LoadPng(string path, out int width, out int height)
        {
            using (var bitmap = new Bitmap(path))
            {
                width = bitmap.Width;
                height = bitmap.Height;

                var pixels = new Color32[width * height];
                var rect = new Rectangle(0, 0, width, height);
                var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var stride = data.Stride;
                    var rowBytes = Math.Abs(stride);
                    var row = new byte[rowBytes];

                    // LockBits row 0 is the TOP row (positive stride). GetPixels32 row 0 is the
                    // BOTTOM row, so each decoded row is written to (height - 1 - yTop).
                    for (var yTop = 0; yTop < height; yTop++)
                    {
                        var source = stride >= 0
                            ? IntPtr.Add(data.Scan0, yTop * stride)
                            : IntPtr.Add(data.Scan0, (height - 1 - yTop) * -stride);

                        Marshal.Copy(source, row, 0, rowBytes);

                        var yUnity = height - 1 - yTop;
                        var target = yUnity * width;
                        for (var x = 0; x < width; x++)
                        {
                            var o = x * 4;
                            // Format32bppArgb on disk: B, G, R, A.
                            pixels[target + x] = new Color32(row[o + 2], row[o + 1], row[o], row[o + 3]);
                        }
                    }
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }

                return pixels;
            }
        }

        private static string Pct(long part, long total)
        {
            return total == 0 ? "0" : (100.0 * part / total).ToString("0.0", CultureInfo.InvariantCulture);
        }

        /// <summary>A one-line description that keeps the exception chain, including any native cause.</summary>
        private static string Describe(Exception e)
        {
            var sb = new StringBuilder();
            for (var current = e; current != null; current = current.InnerException)
            {
                if (sb.Length > 0) sb.Append(" <- ");
                sb.Append(current.GetType().FullName).Append(": ").Append(current.Message);
            }
            return sb.ToString();
        }
    }
}
