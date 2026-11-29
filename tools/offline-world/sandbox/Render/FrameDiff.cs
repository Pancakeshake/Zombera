// FrameDiff.cs — pixel comparison of two sandbox frames. Unchanged pixels are dimmed; changed pixels are
// red with an intensity from the channel delta. This is only used by `Sandbox.dll diff`.
//
// The frame PNGs are written by PngWriter (8-bit RGB, filter 0), so PngReader is enough; a frame from a
// different encoder is reported as an error note instead of crashing the whole diff.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Zombera.Sandbox.Render
{
    internal sealed class FrameDiffResult
    {
        public string File;
        public int ChangedPixels;
        public int TotalPixels;
        public double ChangedFraction;
        public string Note;
    }

    internal static class FrameDiff
    {
        /// <summary>True when the two frames differ in at least one pixel; unreadable pairs count as no.</summary>
        public static bool HasVisibleChange(string pathA, string pathB)
        {
            try
            {
                var a = PngReader.Load(pathA);
                var b = PngReader.Load(pathB);
                return CountChanged(a, b) > 0;
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
            {
                return false;
            }
        }

        /// <summary>Writes diff-&lt;tick&gt;.png; returns null when the pair cannot be read.</summary>
        public static FrameDiffResult Compare(string pathA, string pathB, int tick, string outDir)
        {
            try
            {
                var a = PngReader.Load(pathA);
                var b = PngReader.Load(pathB);
                if (a.Width != b.Width || a.Height != b.Height)
                {
                    return new FrameDiffResult
                    {
                        Note = "dimensions differ " + a.Width + "x" + a.Height + " vs " + b.Width + "x" + b.Height
                    };
                }

                var pixels = new byte[a.Rgb.Length];
                var marked = new List<int>();
                var changed = 0;
                for (var i = 0; i < pixels.Length; i += 3)
                {
                    var delta = Math.Max(Math.Abs(a.Rgb[i] - b.Rgb[i]),
                        Math.Max(Math.Abs(a.Rgb[i + 1] - b.Rgb[i + 1]), Math.Abs(a.Rgb[i + 2] - b.Rgb[i + 2])));
                    if (delta == 0)
                    {
                        pixels[i] = (byte)(a.Rgb[i] / 3);
                        pixels[i + 1] = (byte)(a.Rgb[i + 1] / 3);
                        pixels[i + 2] = (byte)(a.Rgb[i + 2] / 3);
                        continue;
                    }

                    changed++;
                    marked.Add(i);
                    pixels[i] = (byte)(170 + Math.Min(85, delta));
                    pixels[i + 1] = (byte)Math.Min(90, delta);
                    pixels[i + 2] = (byte)Math.Min(90, delta);
                }

                var raster = Raster.FromRgb(a.Width, a.Height, pixels);
                // A one-pixel difference is invisible at map scale; mark each changed pixel with a small
                // halo so a 10-pixel divergence is actually visible in the diff image.
                foreach (var index in marked)
                    raster.Disk((index / 3) % a.Width, index / 3 / a.Width, 2, new Rgb(255, 60, 60));

                var file = "diff-" + tick + ".png";
                raster.SavePng(Path.Combine(outDir, file));
                return new FrameDiffResult
                {
                    File = file, ChangedPixels = changed, TotalPixels = a.Width * a.Height,
                    ChangedFraction = changed / (double)(a.Width * a.Height)
                };
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
            {
                return new FrameDiffResult { Note = "frame diff failed: " + exception.Message };
            }
        }

        private static int CountChanged(PngImage a, PngImage b)
        {
            if (a.Width != b.Width || a.Height != b.Height) return 1;
            var changed = 0;
            for (var i = 0; i < a.Rgb.Length; i += 3)
                if (a.Rgb[i] != b.Rgb[i] || a.Rgb[i + 1] != b.Rgb[i + 1] || a.Rgb[i + 2] != b.Rgb[i + 2])
                    changed++;
            return changed;
        }
    }
}
