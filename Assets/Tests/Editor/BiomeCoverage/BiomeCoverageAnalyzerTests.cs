// BiomeCoverageAnalyzerTests.cs
// Edit-mode tests for the biome coverage analyzer: dominant counts, largest-patch detection and
// world bounds, missing/fragmented classification, and the land/ocean split.

using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.BiomeCoverage
{
    public sealed class BiomeCoverageAnalyzerTests
    {
        private static readonly string[] Palette =
        {
            WorldBiomeIds.Ocean, WorldBiomeIds.Shore, WorldBiomeIds.Plains, WorldBiomeIds.Scrubland
        };

        private const float CellSize = 16f;

        [Test]
        public void Analyze_NullField_Throws()
        {
            Assert.Throws<ArgumentNullException>(() =>
                BiomeCoverageAnalyzer.Analyze(null, null, 0f, "t", "scene"));
        }

        [Test]
        public void Analyze_UniformField_ReportsFullCoverageAndNoMissing()
        {
            var (biomes, landforms) = Build(8, 8);
            Fill(biomes, 2);                       // all Plains

            // This fixture asserts coverage/missing classification, not patch visibility: an 8x8 grid at
            // 16 m cells is only 0.016 km2, so the production 0.2 km2 visible-patch floor must be lifted.
            var data = BiomeCoverageAnalyzer.Analyze(
                biomes, landforms, 0f, "uniform", "scene", minVisiblePatchKm2: 0f);

            var plains = Find(data, WorldBiomeIds.Plains);
            Assert.AreEqual(64, plains.dominantCells);
            Assert.AreEqual(64, plains.largestPatchCells);
            Assert.AreEqual(1f, plains.mapShare, 0.0001f);
            Assert.IsFalse(plains.missing);
            Assert.IsFalse(plains.fragmented);

            CollectionAssert.Contains(data.missingBiomes, WorldBiomeIds.Ocean);
            CollectionAssert.Contains(data.missingBiomes, WorldBiomeIds.Scrubland);
            CollectionAssert.DoesNotContain(data.missingBiomes, WorldBiomeIds.Plains);

            Assert.AreEqual(64, data.landCells);
            Assert.AreEqual(0, data.oceanCells);
            Assert.AreEqual(0, data.shoreCells);
        }

        [Test]
        public void Analyze_SeparatesOceanShoreAndLandTotals()
        {
            var (biomes, landforms) = Build(4, 4);
            Fill(biomes, 2);                        // Plains everywhere
            SetBiome(biomes, 0, 0, 0);              // Ocean x4
            SetBiome(biomes, 0, 1, 0);
            SetBiome(biomes, 0, 2, 0);
            SetBiome(biomes, 0, 3, 0);
            SetBiome(biomes, 1, 0, 1);              // Shore x2
            SetBiome(biomes, 1, 1, 1);

            var data = BiomeCoverageAnalyzer.Analyze(biomes, landforms, 0f, "split", "scene");

            Assert.AreEqual(4, data.oceanCells);
            Assert.AreEqual(2, data.shoreCells);
            Assert.AreEqual(10, data.landCells);
            Assert.AreEqual(16, data.totalCells);
        }

        [Test]
        public void Analyze_IsolatedCell_IsFragmented()
        {
            var (biomes, landforms) = Build(8, 8);
            Fill(biomes, 2);
            SetBiome(biomes, 3, 3, 3);              // one lone Scrubland cell

            var data = BiomeCoverageAnalyzer.Analyze(biomes, landforms, 0f, "lone", "scene");

            var scrubland = Find(data, WorldBiomeIds.Scrubland);
            Assert.AreEqual(1, scrubland.dominantCells);
            Assert.AreEqual(1, scrubland.largestPatchCells);
            Assert.IsTrue(scrubland.fragmented);
            CollectionAssert.Contains(data.fragmentedBiomes, WorldBiomeIds.Scrubland);
        }

        [Test]
        public void Analyze_PicksLargestPatchAndConvertsBoundsToWorld()
        {
            var (biomes, landforms) = Build(8, 8);
            Fill(biomes, 2);

            // Two-cell patch at (0,0)-(1,0) and a single isolated cell at (7,7).
            SetBiome(biomes, 3, 0, 0);
            SetBiome(biomes, 3, 1, 0);
            SetBiome(biomes, 3, 7, 7);

            var data = BiomeCoverageAnalyzer.Analyze(biomes, landforms, 0f, "patches", "scene");
            var scrubland = Find(data, WorldBiomeIds.Scrubland);

            Assert.AreEqual(3, scrubland.dominantCells);
            Assert.AreEqual(2, scrubland.largestPatchCells, "must pick the two-cell patch");
            Assert.AreEqual(0, scrubland.patchMinCellX);
            Assert.AreEqual(1, scrubland.patchMaxCellX);
            Assert.AreEqual(0, scrubland.patchMinCellZ);
            Assert.AreEqual(0, scrubland.patchMaxCellZ);

            // Cell centres at origin (0,0) and cell size 16 => 8 m and 24 m.
            Assert.AreEqual(8f, scrubland.patchMinWorldX, 0.001f);
            Assert.AreEqual(24f, scrubland.patchMaxWorldX, 0.001f);
            Assert.AreEqual(8f, scrubland.patchMinWorldZ, 0.001f);
            Assert.AreEqual(8f, scrubland.patchMaxWorldZ, 0.001f);
        }

        [Test]
        public void Analyze_RecordsHabitatRangesWhereBiomeWins()
        {
            var (biomes, landforms) = Build(4, 4);
            Fill(biomes, 2);
            SetBiome(biomes, 3, 1, 1);

            SetSample(biomes, 1, 1, temperature: 0.42f, moisture: 0.18f, slope: 21f);
            landforms.SetHeight(1, 1, -20f + 0.5f * 720f);   // ElevNorm == 0.5

            var data = BiomeCoverageAnalyzer.Analyze(biomes, landforms, 0f, "habitat", "scene");
            var scrubland = Find(data, WorldBiomeIds.Scrubland);

            Assert.AreEqual(0.42f, scrubland.tempMin, 0.001f);
            Assert.AreEqual(0.42f, scrubland.tempMax, 0.001f);
            Assert.AreEqual(0.18f, scrubland.moistureMean, 0.001f);
            Assert.AreEqual(21f, scrubland.slopeMean, 0.001f);
            Assert.AreEqual(0.5f, scrubland.elevNormMean, 0.005f);
        }

        [Test]
        public void Analyze_BuildsAsciiMapUsingGlyphTable()
        {
            var (biomes, landforms) = Build(8, 8);
            Fill(biomes, 0);                        // all Ocean

            var data = BiomeCoverageAnalyzer.Analyze(biomes, landforms, 0f, "map", "scene");

            Assert.IsNotEmpty(data.asciiMap);
            StringAssert.Contains(BiomeCoverageAnalyzer.Glyphs[0], data.asciiMap);
        }

        // ---------------------------------------------------------------- helpers

        private static (BiomeField biomes, LandformField landforms) Build(int width, int height)
        {
            var biomes = new BiomeField(width, height, Palette);
            var landforms = new LandformField(width, height, CellSize, Vector2.zero);
            return (biomes, landforms);
        }

        private static void Fill(BiomeField biomes, int biomeIndex)
        {
            for (var i = 0; i < biomes.DominantBiomeIndex.Length; i++)
                biomes.DominantBiomeIndex[i] = biomeIndex;
        }

        private static void SetBiome(BiomeField biomes, int biomeIndex, int x, int z)
        {
            biomes.DominantBiomeIndex[z * biomes.Width + x] = biomeIndex;
        }

        private static void SetSample(BiomeField biomes, int x, int z, float temperature, float moisture, float slope)
        {
            var cell = z * biomes.Width + x;
            biomes.Temperature[cell] = temperature;
            biomes.Moisture[cell] = moisture;
            biomes.Slope[cell] = slope;
        }

        private static BiomeCoverageEntry Find(BiomeCoverageData data, string stableId)
        {
            foreach (var entry in data.entries)
            {
                if (entry.stableId == stableId)
                    return entry;
            }
            Assert.Fail($"biome '{stableId}' missing from the coverage report");
            return null;
        }
    }
}
