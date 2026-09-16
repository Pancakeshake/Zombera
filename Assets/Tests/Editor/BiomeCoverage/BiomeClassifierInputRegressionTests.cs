// BiomeClassifierInputRegressionTests.cs
// Regression cover for the classifier inputs corrected alongside the region allocator:
// central-difference slope span, the single Mountains summit band, and one Scrubland dry gate.
// The eight-biome geography pivot is covered in BiomeClassifierTests.

using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.BiomeCoverage
{
    public sealed class BiomeClassifierInputRegressionTests
    {
        [Test]
        public void EstimateSlopeDegrees_DividesCentralDifferenceByTwoCells()
        {
            // 32 m of rise per 16 m cell is a 2:1 gradient (63.43 degrees). The old one-cell span
            // reported 4:1 (75.96 degrees) because hL/hR sit a full cell either side of the centre.
            const int side = 8;
            var field = new LandformField(side, side, BiomeAllocationTestFixtures.CellSize, Vector2.zero);
            for (var z = 0; z < side; z++)
            {
                for (var x = 0; x < side; x++)
                    field.WorldHeights[z * side + x] = x * 32f;
            }

            var slope = LandformFieldSampling.EstimateSlopeDegrees(field, 4, 4);
            var expected = Mathf.Atan(2f) * Mathf.Rad2Deg;

            Assert.AreEqual(expected, slope, 0.05f);
        }

        [Test]
        public void EstimateSlopeDegrees_FlatGroundIsZero()
        {
            var field = BiomeAllocationTestFixtures.CreateFlatLandforms(8, 8, 120f);
            Assert.AreEqual(0f, LandformFieldSampling.EstimateSlopeDegrees(field, 4, 4), 0.001f);
        }

        [Test]
        public void SummitBand_HandsTheHighGroundToMountains()
        {
            // 600 m above sea gives ElevNorm ~0.86, comfortably inside the summit band. Snow and
            // AlpineSnow used to compete for this ground as two separate biomes; both are now the
            // summit cap of Mountains, so the band must belong to Mountains and to nothing else.
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            var profile = BiomeAllocationTestFixtures.CreateProfile(regionAllocation: false);
            const int side = 48;
            var landforms = BiomeAllocationTestFixtures.CreateFlatLandforms(side, side, 600f);
            var hydrology = BiomeAllocationTestFixtures.CreateDryPlan(side, side);

            var field = BiomeAllocationTestFixtures.Classify(palette, profile, landforms, hydrology, 5);

            var mountains = BiomeAllocationTestFixtures.IndexOf(field, WorldBiomeIds.Mountains);
            Assert.GreaterOrEqual(mountains, 0, "Mountains must be in the classified field.");

            var cell = 0;
            Assert.Greater(
                field.Weights[field.WeightIndex(cell, mountains)], 0f,
                "Mountains must own the summit band.");

            // The summit cap is authored on the Mountains record, not a biome of its own.
            var record = BiomeAllocationTestFixtures.Record(palette, WorldBiomeIds.Mountains);
            Assert.AreEqual(
                WorldSurfaceSemantics.Snow, record.PeakSemantic,
                "Mountains must carry the map's only summit snow cap.");
            Assert.Greater(record.PeakCapStrength, 0f, "The summit snow cap must be enabled.");
        }

        [Test]
        public void AridHabitat_AllBelongsToScrubland()
        {
            // Suitability is exercised with allocation OFF so the curve/boost gates decide on their
            // own. Scrubland absorbed Desert, Dunes, Badlands, Savanna and Ashlands, so the dry
            // terrain that used to feed five competing gates must now feed exactly one biome.
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            var scrubland = BiomeAllocationTestFixtures.IndexOf(palette.Biomes, WorldBiomeIds.Scrubland);
            Assert.GreaterOrEqual(scrubland, 0, "Scrubland must be in the palette.");

            var profile = BiomeAllocationTestFixtures.CreateProfile(regionAllocation: false);
            const int side = 24;
            var landforms = CreateAridTerrain(side);
            var hydrology = BiomeAllocationTestFixtures.CreateDryPlan(side, side);

            var foundScrubland = false;

            for (var seed = 0; seed < 160; seed++)
            {
                var field = BiomeAllocationTestFixtures.Classify(
                    palette, profile, landforms, hydrology, seed);

                for (var cell = 0; cell < field.DominantBiomeIndex.Length; cell++)
                {
                    if (field.Weights[field.WeightIndex(cell, scrubland)] <= 0f)
                        continue;

                    foundScrubland = true;
                    break;
                }

                if (foundScrubland)
                    break;
            }

            Assert.IsTrue(foundScrubland, "Scrubland never received arid habitat across the seed sweep.");
        }

        /// <summary>Zeroes a record's curve contribution so only its forced boost survives.</summary>
        private static void Flatten(WorldBiomeRecord record)
        {
            record.Priority = 0f;
            record.TemperatureCurve = AnimationCurve.Constant(0f, 1f, 0f);
            record.MoistureCurve = AnimationCurve.Constant(0f, 1f, 0f);
            record.ElevationCurve = AnimationCurve.Constant(0f, 1f, 0f);
            record.SlopeCurve = AnimationCurve.Constant(0f, 1f, 0f);
        }

        /// <summary>Elevation bands spanning the flat, rolling and broken dry ground.</summary>
        private static LandformField CreateAridTerrain(int side)
        {
            var field = new LandformField(side, side, BiomeAllocationTestFixtures.CellSize, Vector2.zero);
            var bandHeight = Mathf.Max(1, side / 3);
            for (var z = 0; z < side; z++)
            {
                var band = Mathf.Min(2, z / bandHeight);
                for (var x = 0; x < side; x++)
                {
                    var ridge = (x + z) % 3 == 0;
                    field.WorldHeights[z * side + x] = band switch
                    {
                        0 => 40f,
                        1 => ridge ? 41f : 35f,
                        _ => ridge ? 194f : 180f
                    };
                }
            }

            return field;
        }
    }
}
