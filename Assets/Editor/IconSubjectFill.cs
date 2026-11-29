#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Measures the rendered subject bounding-box fill ratio against a solid clear-color backdrop.
    /// </summary>
    internal static class IconSubjectFill
    {
        internal const float MinimumPlausibleFill = 0.30f;

        internal static bool TryMeasureFile(string pngPath, Color backdrop, out float fill, out bool backdropSeen,
            out string error)
        {
            fill = 0f;
            backdropSeen = false;
            error = null;

            if (!System.IO.File.Exists(pngPath))
            {
                error = "no file at " + pngPath;
                return false;
            }

            Texture2D texture = null;
            try
            {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!texture.LoadImage(System.IO.File.ReadAllBytes(pngPath)))
                {
                    error = "LoadImage refused " + pngPath;
                    return false;
                }

                return TryMeasure(texture.GetPixels32(), texture.width, texture.height, (Color32)backdrop,
                    out fill, out backdropSeen, out error);
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
            finally
            {
                if (texture != null)
                    UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        internal static bool TryMeasure(Color32[] pixels, int width, int height, Color32 backdrop,
            out float fill, out bool backdropSeen, out string error)
        {
            fill = 0f;
            backdropSeen = false;
            error = null;

            if (pixels == null || width <= 0 || height <= 0 || pixels.Length < width * height)
            {
                error = "the frame has no readable pixels";
                return false;
            }

            var minX = width;
            var minY = height;
            var maxX = -1;
            var maxY = -1;

            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var x = 0; x < width; x++)
                {
                    if (IsBackdrop(pixels[row + x], backdrop))
                    {
                        backdropSeen = true;
                        continue;
                    }

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (maxX < 0)
            {
                error = "the render is entirely backdrop (nothing was drawn)";
                return false;
            }

            fill = Mathf.Max(maxX - minX + 1, maxY - minY + 1) / (float)width;
            return true;
        }

        private static bool IsBackdrop(Color32 pixel, Color32 backdrop) =>
            Mathf.Abs(pixel.r - backdrop.r) <= 3 &&
            Mathf.Abs(pixel.g - backdrop.g) <= 3 &&
            Mathf.Abs(pixel.b - backdrop.b) <= 3;
    }
}
#endif
