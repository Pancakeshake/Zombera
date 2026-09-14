// BiomeClassifierInputRegressionTests.cs
// Regression cover for the classifier inputs corrected alongside the region allocator:
// central-difference slope span, Snow vs AlpineSnow summit competition, and independent
// Desert / Dunes / Badlands suitability gates.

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
        public void SummitBand_KeepsSnowCompetitiveWithAlpineSnow()
        {
            // 600 m above sea gives ElevNorm ~0.86, comfortably inside the AlpineSnow band. The old
            // early return abandoned Snow to its (near-zero) slope curve up there; Snow must now
            // stay a real contender so the allocator can honour both quotas.
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            var profile = BiomeAllocationTestFixtures.CreateProfile(regionAllocation: false);
            const int side = 48;
            var landforms = BiomeAllocationTestFixtures.CreateFlatLandforms(side, side, 600f);
            var hydrology = BiomeAllocationTestFixtures.CreateDryPlan(side, side);

            var field = BiomeAllocationTestFixtures.Classify(palette, profile, landforms, hydrology, 5);

            var snow = BiomeAllocationTestFixtures.IndexOf(field, "Snow");
            var alpine = BiomeAllocationTestFixtures.IndexOf(field, "AlpineSnow");
            var cell = 0;
            var snowWeight = field.Weights[field.WeightIndex(cell, snow)];
            var alpineWeight = field.Weights[field.WeightIndex(cell, alpine)];

            Assert.Greater(alpineWeight, 0f, "AlpineSnow must own the summit band.");
            Assert.Greater(snowWeight, 0f, "Snow must not be starved out of the summit band.");
            Assert.Greater(
                snowWeight / alpineWeight, 0.4f,
                "Snow must stay within striking distance of AlpineSnow above the AlpineSnow threshold.");
        }

        [Test]
        public void AridBiomes_HaveIndependentOverlappingSuitabilityGates()
        {
            // Suitability is exercised with allocation OFF so the curve/boost gates decide on their
            // own. The three arid curves are flattened to zero, which makes each biome's weight
            // exactly its forced boost — so a cell where two of them are non-zero proves the gates
            // are independent. The old implementation used one shared aridity window followed by
            // mutually exclusive branches, which could never boost two arid biomes in one cell.
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            Flatten(BiomeAllocationTestFixtures.Record(palette, "Desert"));
            Flatten(BiomeAllocationTestFixtures.Record(palette, "Dunes"));
            Flatten(BiomeAllocationTestFixtures.Record(palette, "Badlands"));

            var profile = BiomeAllocationTestFixtures.CreateProfile(regionAllocation: false);
            const int side = 24;
            var landforms = CreateAridTerrain(side);
            var hydrology = BiomeAllocationTestFixtures.CreateDryPlan(side, side);

            var desert = BiomeAllocationTestFixtures.IndexOf(palette.Biomes, "Desert");
            var dunes = BiomeAllocationTestFixtures.IndexOf(palette.Biomes, "Dunes");
            var badlands = BiomeAllocationTestFixtures.IndexOf(palette.Biomes, "Badlands");

            var foundDesert = false;
            var foundDunes = false;
            var foundBadlands = false;
            var maxSimultaneous = 0;

            for (var seed = 0; seed < 160; seed++)
            {
                var field = BiomeAllocationTestFixtures.Classify(
                    palette, profile, landforms, hydrology, seed);

                for (var cell = 0; cell < field.DominantBiomeIndex.Length; cell++)
                {
                    var simultaneous = 0;
                    if (field.Weights[field.WeightIndex(cell, desert)] > 0f)
                    {
                        simultaneous++;
                        foundDesert = true;
                    }

                    if (field.Weights[field.WeightIndex(cell, dunes)] > 0f)
                    {
                        simultaneous++;
                        foundDunes = true;
                    }

                    if (field.Weights[field.WeightIndex(cell, badlands)] > 0f)
                    {
                        simultaneous++;
                        foundBadlands = true;
                    }

                    if (simultaneous > maxSimultaneous)
                        maxSimultaneous = simultaneous;
                }

                if (maxSimultaneous >= 2 && foundDesert && foundDunes && foundBadlands)
                    break;
            }

            Assert.IsTrue(foundDesert, "Desert never received arid habitat across the seed sweep.");
            Assert.IsTrue(foundDunes, "Dunes never received arid habitat across the seed sweep.");
            Assert.IsTrue(foundBadlands, "Badlands never received arid habitat across the seed sweep.");
            Assert.GreaterOrEqual(
                maxSimultaneous, 2,
                "Desert, Dunes and Badlands must share overlapping habitat instead of one exclusive gate.");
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

        /// <summary>Three horizontal bands tuned to the Desert / Dunes / Badlands slope gates.</summary>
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
