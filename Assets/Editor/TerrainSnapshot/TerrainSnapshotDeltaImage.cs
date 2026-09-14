// TerrainSnapshotDeltaImage.cs
// Renders a per-terrain change visual: R = alphamap weight gained, G = weight lost, B = height moved.
// Image row 0 is the +Z (north) edge so the PNG reads like a top-down map.

using System.IO;
using UnityEngine;

namespace Zombera.Editor.TerrainSnapshot
{
    internal static class TerrainSnapshotDeltaImage
    {
        private const float HeightBoost = 6f;

        /// <summary>Writes the change PNG next to the compare snapshot and returns its file name.</summary>
        internal static string Write(
            string dir,
            TerrainSnapshotEntry terrain,
            byte[] beforeAlpha,
            byte[] afterAlpha,
            byte[] beforeHeight,
            byte[] afterHeight)
        {
            var width = terrain.alphamapResolution;
            var layers = terrain.layerCount;
            if (width <= 0 || layers <= 0)
                return null;

            var alphaUsable = IsUsable(beforeAlpha, afterAlpha) && beforeAlpha.Length % (width * layers) == 0;
            var heightUsable = IsUsable(beforeHeight, afterHeight)
                               && beforeHeight.Length == terrain.heightmapResolution * terrain.heightmapResolution * sizeof(float);
            if (!alphaUsable && !heightUsable)
                return null;

            var alphaHeight = alphaUsable ? beforeAlpha.Length / (width * layers) : width;
            var pixels = new Color32[width * alphaHeight];
            var heightHeights = heightUsable
                ? TerrainSnapshotPacking.UnpackHeightmap(beforeHeight, terrain.heightmapResolution)
                : null;
            var heightAfter = heightUsable
                ? TerrainSnapshotPacking.UnpackHeightmap(afterHeight, terrain.heightmapResolution)
                : null;

            for (var z = 0; z < alphaHeight; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var gained = 0f;
                    var lost = 0f;
                    if (alphaUsable)
                        AccumulateAlpha(beforeAlpha, afterAlpha, TerrainSnapshotPacking.AlphaOffset(x, z, width, layers), layers, ref gained, ref lost);

                    var moved = heightUsable ? SampleHeightMove(terrain, heightHeights, heightAfter, x, z, width, alphaHeight) : 0f;
                    var row = alphaHeight - 1 - z;
                    pixels[row * width + x] = new Color32(
                        ToChannel(gained),
                        ToChannel(lost),
                        ToChannel(moved * HeightBoost),
                        255);
                }
            }

            var texture = new Texture2D(width, alphaHeight, TextureFormat.RGBA32, false);
            var fileName = terrain.name + "_delta.png";
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply();
                TerrainSnapshotIO.WriteAllBytes(Path.Combine(dir, fileName), texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
            return fileName;
        }

        private static void AccumulateAlpha(byte[] before, byte[] after, int offset, int layers, ref float gained, ref float lost)
        {
            for (var layer = 0; layer < layers; layer++)
            {
                var delta = (after[offset + layer] - before[offset + layer]) / 255f;
                if (delta > 0f)
                    gained += delta;
                else
                    lost -= delta;
            }
        }

        private static float SampleHeightMove(
            TerrainSnapshotEntry terrain,
            float[,] before,
            float[,] after,
            int x,
            int z,
            int alphaWidth,
            int alphaHeight)
        {
            var resolution = terrain.heightmapResolution;
            var hx = Mathf.Clamp(x * resolution / alphaWidth, 0, resolution - 1);
            var hz = Mathf.Clamp(z * resolution / alphaHeight, 0, resolution - 1);
            return Mathf.Abs(after[hz, hx] - before[hz, hx]) * terrain.sizeY;
        }

        private static bool IsUsable(byte[] before, byte[] after)
        {
            return before != null && after != null && before.Length == after.Length && before.Length > 0;
        }

        private static byte ToChannel(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value * 255f), 0, 255);
    }
}
