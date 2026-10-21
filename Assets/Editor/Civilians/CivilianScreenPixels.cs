#if UNITY_EDITOR
// CivilianScreenPixels.cs
// WHAT A RENDER ACTUALLY COVERED: is this pixel background, where is the character's box, and a crop that is
// upscaled WITHOUT smoothing. Three primitives, no Unity objects, so they can be reasoned about on numbers.
//
// WHY THIS IS ONE SHARED FILE. The background test is the test the lineup's control frame has been failing
// runs on since it was written, and CivilianPreviewBounds.cs already records what happens when two tools keep
// their own copy of one measurement: they drift and only one stays right. The distance sheet needs the SAME
// test at 1920x1080 that the portraits use at 640x640, plus the bounding box the portraits never needed -
// so the test moved here and CivilianLineupTool.CountNonBackground delegates to it instead of repeating it.
//
// THE TOLERANCE IS 3, PER CHANNEL, AND IT IS MEASURED, NOT CHOSEN. Background is new Color(0.05, 0.20, 0.05),
// i.e. (13, 51, 13) as bytes, and the clear colour survives the render-target round trip within +-3 of that
// - a clean control frame has measured exactly 0 non-background pixels on both tools. The colour is dark
// green precisely so that no lit pixel of an orange civilian can drift into that window: the model's darkest
// pixels in the portraits sit far above it.
//
// PIXEL ORDER. Everything here is BOTTOM-UP, because that is the order Texture2D.GetPixels32() returns and
// this project has been bitten before by mixing the two (CharacterCreatorAtlasSlicer.cs measures rows in
// GetPixels32 order and carries the warning). RectInt values handed in and out of this file are therefore in
// GetPixels32 space, and the montage converts once, at the point where it places a cell.
//
// THE UPSCALE IS NEAREST-NEIGHBOUR BY CONSTRUCTION. Scaling a Texture2D through its import or FilterMode asks
// a sampler to answer, and a bilinear sampler answers by averaging - which is exactly the one thing a crop
// taken to judge "is the decimation visible at 15 px tall" must not do. Each source pixel is written into an
// exact scale x scale block here, so what is inspected is the pixels the player gets.

using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Background test, subject bounding box, integer nearest-neighbour crop, frame difference.</summary>
    public static class CivilianScreenPixels
    {
        /// <summary>Per-channel slack in the background test. See the header: measured against the clear colour.</summary>
        private const int Tolerance = 3;

        /// <summary>True when the pixel is the flat background, i.e. nothing was drawn there.</summary>
        public static bool IsBackground(Color32 pixel, Color32 background) =>
            Mathf.Abs(pixel.r - background.r) <= Tolerance &&
            Mathf.Abs(pixel.g - background.g) <= Tolerance &&
            Mathf.Abs(pixel.b - background.b) <= Tolerance;

        /// <summary>How many pixels are not background. This is the number the control frame must report as 0.</summary>
        public static int CountNonBackground(Color32[] pixels, Color32 background)
        {
            if (pixels == null) return 0;

            var count = 0;
            for (var i = 0; i < pixels.Length; i++)
                if (!IsBackground(pixels[i], background)) count++;

            return count;
        }

        /// <summary>
        ///     The bounding box of everything that is not background, and how many pixels that is. False when
        ///     nothing was drawn - which the caller must treat as a failure, never as a zero-size subject.
        /// </summary>
        public static bool TryMeasure(Color32[] pixels, int width, int height, Color32 background,
            out RectInt bounds, out int count)
        {
            bounds = default;
            count = 0;
            if (pixels == null || width <= 0 || height <= 0 || pixels.Length != width * height) return false;

            var minX = width;
            var minY = height;
            var maxX = -1;
            var maxY = -1;
            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var x = 0; x < width; x++)
                {
                    if (IsBackground(pixels[row + x], background)) continue;

                    count++;
                    minX = Mathf.Min(minX, x);
                    maxX = Mathf.Max(maxX, x);
                    minY = Mathf.Min(minY, y);
                    maxY = Mathf.Max(maxY, y);
                }
            }

            if (count == 0) return false;

            // +1 because these are inclusive pixel coordinates, not extents.
            bounds = new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
            return true;
        }

        /// <summary>
        ///     Grows a pixel box by <paramref name="margin" /> and clips it to the frame, so a crop can carry a
        ///     small border of background and still never ask for a pixel outside the render.
        /// </summary>
        public static RectInt Expand(RectInt region, int margin, int width, int height)
        {
            var minX = Mathf.Max(0, region.xMin - margin);
            var minY = Mathf.Max(0, region.yMin - margin);
            var maxX = Mathf.Min(width, region.xMax + margin);
            var maxY = Mathf.Min(height, region.yMax + margin);
            return new RectInt(minX, minY, Mathf.Max(0, maxX - minX), Mathf.Max(0, maxY - minY));
        }

        /// <summary>
        ///     Copies <paramref name="region" /> out of the frame with every source pixel written as an exact
        ///     <paramref name="scale" /> x <paramref name="scale" /> block. Nearest-neighbour, by writing pixels;
        ///     no sampler is involved and therefore no averaging can happen.
        /// </summary>
        public static Color32[] CropAndUpscale(Color32[] source, int sourceWidth, RectInt region, int scale,
            out int width, out int height)
        {
            width = region.width * scale;
            height = region.height * scale;
            if (source == null || scale <= 0 || width <= 0 || height <= 0) return null;

            var result = new Color32[width * height];
            for (var y = 0; y < height; y++)
            {
                var sourceRow = (region.y + y / scale) * sourceWidth;
                var targetRow = y * width;
                for (var x = 0; x < width; x++) result[targetRow + x] = source[sourceRow + region.x + x / scale];
            }

            return result;
        }

        /// <summary>
        ///     How much of one frame differs from another: pixels that are non-background in either frame, how
        ///     many of those differ by more than the background tolerance, and the largest channel difference.
        ///     The measurement behind "is the decimation visible at this size", reported with its own caveat at
        ///     the call site: two tiers are framed on their own measured bounds, so sub-pixel framing is included.
        /// </summary>
        public static bool TryCompare(Color32[] candidate, Color32[] baseline, Color32 background,
            out int differing, out int union, out int maxDelta)
        {
            differing = 0;
            union = 0;
            maxDelta = 0;
            if (candidate == null || baseline == null || candidate.Length != baseline.Length) return false;

            for (var i = 0; i < candidate.Length; i++)
            {
                var left = candidate[i];
                var right = baseline[i];
                if (IsBackground(left, background) && IsBackground(right, background)) continue;

                union++;
                var delta = MaxChannelDelta(left, right);
                if (delta > Tolerance) differing++;
                maxDelta = Mathf.Max(maxDelta, delta);
            }

            return true;
        }

        private static int MaxChannelDelta(Color32 left, Color32 right) =>
            Mathf.Max(Mathf.Abs(left.r - right.r), Mathf.Max(Mathf.Abs(left.g - right.g), Mathf.Abs(left.b - right.b)));
    }
}
#endif
