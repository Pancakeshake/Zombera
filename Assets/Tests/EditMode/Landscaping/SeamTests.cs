// The seam test: one world height function, two 513 patches, one shared-edge brush.
using System;
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class SeamTests
    {
        private const int Edge = 512;
        private const int TileSamples = 513;

        [Test]
        public void SharedEdgeBrush_WritesBitIdenticalColumnsOnBothTiles()
        {
            const int originWorldX = 480;
            const int width = 64;
            const int originZ = 240;
            const int height = 24;
            float[] delta = BuildWorldDelta(originWorldX, originZ, width, height);

            var tileA = new HeightPatch(0, 0, TileSamples, TileSamples);
            var tileB = new HeightPatch(Edge, 0, TileSamples, TileSamples);
            FillFromWorld(tileA);
            FillFromWorld(tileB);

            for (int z = 0; z < height; z++)
            {
                int worldZ = originZ + z;
                int row = worldZ * TileSamples;
                for (int x = 0; x < width; x++)
                {
                    int worldX = originWorldX + x;
                    float value = delta[z * width + x];
                    WorldSampleGrid.WorldToTile(worldX, out int tileX, out int localX);
                    if (tileX == 0)
                    {
                        tileA.Metres[row + localX] += value;
                    }
                    else if (tileX == 1)
                    {
                        tileB.Metres[row + localX] += value;
                    }

                    if (WorldSampleGrid.TryGetSecondaryOwner(worldX, out int ownerTile, out int ownerLocal) &&
                        ownerTile == 0)
                    {
                        tileA.Metres[row + ownerLocal] += value;
                    }
                }
            }

            for (int z = 0; z < height; z++)
            {
                int row = (originZ + z) * TileSamples;
                int a = BitConverter.SingleToInt32Bits(tileA.Metres[row + Edge]);
                int b = BitConverter.SingleToInt32Bits(tileB.Metres[row + 0]);
                Assert.AreEqual(a, b, "shared edge differs at z=" + (originZ + z));
                Assert.AreNotEqual(BitConverter.SingleToInt32Bits(WorldHeight(Edge, originZ + z)), a,
                                   "brush did not change the shared edge at z=" + (originZ + z));
            }
        }

        private static float[] BuildWorldDelta(int originWorldX, int originZ, int width, int height)
        {
            var brush = BrushShape.Circle(Edge * LandscapeConstants.SamplePitch,
                                          WorldSampleGrid.MetresFromSample(250), 30f, 8f);
            var weights = new float[width * height];
            var delta = new float[width * height];
            brush.FillWeights(originWorldX, originZ, width, height, weights);
            for (int i = 0; i < delta.Length; i++)
            {
                delta[i] = 2f * weights[i];
            }

            return delta;
        }

        private static void FillFromWorld(HeightPatch patch)
        {
            for (int z = 0; z < TileSamples; z++)
            {
                for (int x = 0; x < TileSamples; x++)
                {
                    patch.Metres[z * TileSamples + x] =
                        WorldHeight(patch.OriginX + x, patch.OriginZ + z);
                }
            }
        }

        private static float WorldHeight(int worldX, int worldZ)
        {
            double wave = Math.Sin(worldX * 0.05) * 0.5;
            return (float)(10.0 + 0.001 * worldX + 0.002 * worldZ + wave);
        }
    }
}
