// BiomeRegionAllocatorTests.cs
// EditMode coverage for the quota-aware biome region allocator: guaranteed presence of every land
// biome, visible contiguous patches on the production Large grid, determinism, authored quota
// bounds, zero-suitability fallback, locked coastal cells, and weight/dominant agreement.

using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.BiomeCoverage
{
    public sealed class BiomeRegionAllocatorTests
    {
        /// <summary>Allocatable natural land biomes; Ocean, Shore, and CityArea are excluded by design.</summary>
        private static readonly string[] LandBiomes =
        {
            "Plains", "Hills", "Mountains", "Desert", "Snow", "Forest", "Wetland", "Badlands",
            "Dunes", "AlpineSnow", "Savanna", "Taiga", "Swamp", "Scrubland", "Ashlands"
        };

        /// <summary>Large production tier: 12 km x 12 km at 16 m planning cells.</summary>
        private const int LargeCellsPerSide = 751;

        private const int FieldCellsPerSide = 96;

        [Test]
        public void Allocate_EveryLandBiomeAppearsInOneField()
        {
            var field = Classify(seed: 12345);

            var missing = string.Empty;
            foreach (var stableId in LandBiomes)
            {
                var index = BiomeAllocationTestFixtures.IndexOf(field, stableId);
                Assert.GreaterOrEqual(index, 0, $"'{stableId}' is not in the field palette.");
                if (BiomeAllocationTestFixtures.CountDominant(field, index) == 0)
                    missing += stableId + " ";
            }

            Assert.IsEmpty(missing, "Land biomes never dominant in the allocated field: " + missing);

            var ocean = BiomeAllocationTestFixtures.IndexOf(field, "Ocean");
            var shore = BiomeAllocationTestFixtures.IndexOf(field, "Shore");
            Assert.GreaterOrEqual(ocean, 0);
            Assert.GreaterOrEqual(shore, 0);
            Assert.AreEqual(LandBiomes.Length + 2, field.BiomeCount,
                "The natural field is exactly the 15 land biomes plus coast-generated Ocean and Shore.");
        }

        [Test]
        public void Allocate_LargeWorldGivesEveryBiomeAVisibleContiguousPatch()
        {
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            var profile = BiomeAllocationTestFixtures.CreateProfile();
            var landforms = BiomeAllocationTestFixtures.CreateFlatLandforms(
                LargeCellsPerSide, LargeCellsPerSide, 180f);
            var hydrology = BiomeAllocationTestFixtures.CreateDryPlan(LargeCellsPerSide, LargeCellsPerSide);

            var field = BiomeAllocationTestFixtures.Classify(
                palette, profile, landforms, hydrology, seed: 12345, tilesPerSide: 12);

            var data = BiomeCoverageAnalyzer.Analyze(field, landforms, 0f, "allocator-large", "test");

            foreach (var stableId in LandBiomes)
            {
                var entry = Find(data, stableId);
                Assert.IsFalse(entry.missing, $"'{stableId}' never won a cell on the Large grid.");
                Assert.IsFalse(
                    entry.fragmented,
                    $"'{stableId}' largest patch is only {entry.largestPatchKm2:0.000} km2 " +
                    "(below the 0.2 km2 visible floor).");
                Assert.AreEqual(
                    entry.dominantCells, entry.largestPatchCells,
                    $"'{stableId}' is split across more than one region; biomes must read as one solid area.");
            }

            CollectionAssert.DoesNotContain(data.missingBiomes, "Plains");
            CollectionAssert.DoesNotContain(data.fragmentedBiomes, "Ashlands");
        }

        [Test]
        public void Allocate_GivesEachBiomeASingleSolidRegion()
        {
            var field = Classify(seed: 777);

            foreach (var stableId in LandBiomes)
            {
                var index = BiomeAllocationTestFixtures.IndexOf(field, stableId);
                var cells = BiomeAllocationTestFixtures.CountDominant(field, index);
                Assert.Greater(cells, 0, $"'{stableId}' is missing from the field.");
                Assert.AreEqual(
                    cells,
                    BiomeAllocationTestFixtures.LargestPatch(field, index),
                    $"'{stableId}' is scattered over more than one patch instead of one solid region.");
            }
        }

        [Test]
        public void ShoresAdoptTheBackingBiomeAsTheirHost()
        {
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            var profile = BiomeAllocationTestFixtures.CreateProfile(coastal: true);
            const int side = 64;
            var landforms = BiomeAllocationTestFixtures.CreateFlatLandforms(side, side, 40f);
            var hydrology = BiomeAllocationTestFixtures.CreateDryPlan(side, side);

            var field = BiomeAllocationTestFixtures.Classify(palette, profile, landforms, hydrology, 909);

            var shoreIndex = BiomeAllocationTestFixtures.IndexOf(field, "Shore");
            Assert.Greater(BiomeAllocationTestFixtures.CountDominant(field, shoreIndex), 0);

            var resolved = 0;
            for (var cell = 0; cell < field.ShoreHostBiomeIndex.Length; cell++)
            {
                if (field.DominantBiomeIndex[cell] != shoreIndex)
                    continue;

                if (!field.TryGetShoreHostStableId(cell, out var host))
                    continue;

                resolved++;
                Assert.Contains(host, LandBiomes, $"Shore cell {cell} adopted non-land host '{host}'.");
            }

            Assert.Greater(resolved, 0, "No Shore cell resolved a backing biome for its beach sand.");
        }

        [Test]
        public void Allocate_SameSeedIsIdenticalAndDifferentSeedVaries()
        {
            var first = Dominants(Classify(seed: 1234));
            var repeated = Dominants(Classify(seed: 1234));
            var other = Dominants(Classify(seed: 9999));

            CollectionAssert.AreEqual(first, repeated, "The same seed must reproduce the field exactly.");
            CollectionAssert.AreNotEqual(first, other, "A different seed must produce a different field.");
        }

        [Test]
        public void ComputeTargets_StayInsideAuthoredRangesAndFillAllLand()
        {
            const int landCells = 250_000;
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            var records = palette.Biomes;
            var biomes = BiomeRegionAllocator.CollectAllocatableBiomes(records);
            Assert.AreEqual(LandBiomes.Length, biomes.Count);

            for (var seed = 0; seed < 8; seed++)
            {
                var targets = BiomeRegionAllocator.ComputeTargets(records, biomes, landCells, seed, out var floors);
                var total = 0;
                for (var i = 0; i < biomes.Count; i++)
                {
                    var record = records[biomes[i]];
                    var low = Mathf.CeilToInt(landCells * record.MinLandSharePercent / 100f);
                    var high = Mathf.Max(low, Mathf.FloorToInt(landCells * record.MaxLandSharePercent / 100f));

                    Assert.GreaterOrEqual(targets[i], low, $"{record.StableId} quota under its minimum.");
                    Assert.LessOrEqual(targets[i], high, $"{record.StableId} quota over its maximum.");
                    Assert.GreaterOrEqual(floors[i], 1, $"{record.StableId} floor must keep at least one cell.");
                    total += targets[i];
                }

                Assert.AreEqual(landCells, total, "Quotas must cover every allocatable land cell.");
            }
        }

        [Test]
        public void AuthoredShares_MatchThePaletteBudget()
        {
            var palette = BiomeAllocationTestFixtures.CreatePalette();

            AssertShare(palette, "Plains", 8f, 14f);
            AssertShare(palette, "Hills", 8f, 14f);
            AssertShare(palette, "Forest", 8f, 14f);
            AssertShare(palette, "Mountains", 4f, 10f);
            AssertShare(palette, "Desert", 4f, 10f);
            AssertShare(palette, "Wetland", 4f, 10f);
            AssertShare(palette, "Badlands", 4f, 10f);
            AssertShare(palette, "Savanna", 4f, 10f);
            AssertShare(palette, "Taiga", 4f, 10f);
            AssertShare(palette, "Scrubland", 4f, 10f);
            AssertShare(palette, "Snow", 2f, 7f);
            AssertShare(palette, "Dunes", 2f, 7f);
            AssertShare(palette, "AlpineSnow", 2f, 7f);
            AssertShare(palette, "Swamp", 2f, 7f);
            AssertShare(palette, "Ashlands", 1f, 3f);

            // Coast-driven biomes and the CityArea overlay never take a land quota.
            AssertShare(palette, "Ocean", 0f, 0f);
            AssertShare(palette, "Shore", 0f, 0f);
            AssertShare(palette, "CityArea", 0f, 0f);

            Assert.IsTrue(
                BiomeRegionAllocator.TryValidateLandShares(palette.Biomes, out var error),
                error);
        }

        [Test]
        public void ValidateLandShares_RejectsBrokenBudgets()
        {
            var missingMinimum = BiomeAllocationTestFixtures.CreatePalette();
            BiomeAllocationTestFixtures.Record(missingMinimum, "Ashlands").MinLandSharePercent = 0f;
            Assert.IsFalse(BiomeRegionAllocator.TryValidateLandShares(missingMinimum.Biomes, out var zeroError));
            StringAssert.Contains("Ashlands", zeroError);

            var inverted = BiomeAllocationTestFixtures.CreatePalette();
            BiomeAllocationTestFixtures.Record(inverted, "Plains").MinLandSharePercent = 40f;
            Assert.IsFalse(BiomeRegionAllocator.TryValidateLandShares(inverted.Biomes, out var invertedError));
            StringAssert.Contains("Plains", invertedError);
            StringAssert.Contains("above", invertedError);

            var overBudget = BiomeAllocationTestFixtures.CreatePalette();
            foreach (var stableId in new[] { "Plains", "Hills" })
            {
                var record = BiomeAllocationTestFixtures.Record(overBudget, stableId);
                record.MinLandSharePercent = 40f;
                record.MaxLandSharePercent = 40f;
            }

            Assert.IsFalse(BiomeRegionAllocator.TryValidateLandShares(overBudget.Biomes, out var overError));
            StringAssert.Contains("exceeds 100%", overError);

            var cannotCover = BiomeAllocationTestFixtures.CreatePalette();
            foreach (var record in cannotCover.Biomes)
            {
                if (record.IsAllocatedLandBiome)
                    record.MaxLandSharePercent = record.MinLandSharePercent;
            }

            Assert.IsFalse(BiomeRegionAllocator.TryValidateLandShares(cannotCover.Biomes, out var thinError));
            StringAssert.Contains("cover the map", thinError);
        }

        [Test]
        public void ZeroSuitabilityBiome_StillReceivesItsGuaranteedRegion()
        {
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            var scrubland = BiomeAllocationTestFixtures.Record(palette, "Scrubland");
            scrubland.Priority = 0f;
            scrubland.TemperatureCurve = AnimationCurve.Constant(0f, 1f, 0f);
            scrubland.MoistureCurve = AnimationCurve.Constant(0f, 1f, 0f);
            scrubland.ElevationCurve = AnimationCurve.Constant(0f, 1f, 0f);
            scrubland.SlopeCurve = AnimationCurve.Constant(0f, 1f, 0f);

            // A flat field means zero slope, so Scrubland's forced boost (which needs slope >= 12)
            // never fires: its suitability really is zero everywhere.
            var field = Classify(palette, seed: 21);

            var index = BiomeAllocationTestFixtures.IndexOf(field, "Scrubland");
            var landCells = field.Width * field.Height;
            var floor = Mathf.CeilToInt(landCells * scrubland.MinLandSharePercent / 100f);

            Assert.GreaterOrEqual(
                BiomeAllocationTestFixtures.CountDominant(field, index), floor,
                "A biome with no ideal habitat must still receive its guaranteed quota.");
            Assert.GreaterOrEqual(
                BiomeAllocationTestFixtures.LargestPatch(field, index), floor,
                "The guaranteed quota must land as one contiguous region.");
        }

        [Test]
        public void OceanCellsStayLockedAndCityAreaNeverEntersTheNaturalField()
        {
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            var profile = BiomeAllocationTestFixtures.CreateProfile();
            const int side = 32;
            var landforms = BiomeAllocationTestFixtures.CreateFlatLandforms(side, side, 200f);
            var hydrology = BiomeAllocationTestFixtures.CreateDryPlan(side, side);

            // A quarter of the map is open ocean.
            for (var z = 0; z < side; z++)
            {
                for (var x = 0; x < side / 4; x++)
                    hydrology.WaterClass[hydrology.Index(x, z)] = WorldWaterClass.Ocean;
            }

            var field = BiomeAllocationTestFixtures.Classify(palette, profile, landforms, hydrology, 808);

            CollectionAssert.DoesNotContain(field.BiomeStableIds, "CityArea");

            var oceanIndex = BiomeAllocationTestFixtures.IndexOf(field, "Ocean");
            for (var z = 0; z < side; z++)
            {
                for (var x = 0; x < side / 4; x++)
                {
                    var cell = hydrology.Index(x, z);
                    Assert.AreEqual(
                        oceanIndex, field.DominantBiomeIndex[cell],
                        $"Ocean cell ({x},{z}) was reallocated to a land biome.");
                    Assert.AreEqual(1f, field.Weights[field.WeightIndex(cell, oceanIndex)], 0.0001f);
                }
            }
        }

        [Test]
        public void CoastalShoreSurvivesAllocation_AndLandCellsAreOneHot()
        {
            var palette = BiomeAllocationTestFixtures.CreatePalette();
            var profile = BiomeAllocationTestFixtures.CreateProfile(coastal: true);
            const int side = 64;
            var landforms = BiomeAllocationTestFixtures.CreateFlatLandforms(side, side, 40f);
            var hydrology = BiomeAllocationTestFixtures.CreateDryPlan(side, side);

            var field = BiomeAllocationTestFixtures.Classify(palette, profile, landforms, hydrology, 606);

            var shoreIndex = BiomeAllocationTestFixtures.IndexOf(field, "Shore");
            Assert.Greater(
                BiomeAllocationTestFixtures.CountDominant(field, shoreIndex), 0,
                "Coastal shore classification must still own cells after allocation.");

            // Every cell dominated by an allocatable land biome must be exactly one-hot: the
            // allocated BiomeField is the single authority the painter reads.
            var landIndices = new System.Collections.Generic.HashSet<int>();
            foreach (var stableId in LandBiomes)
                landIndices.Add(BiomeAllocationTestFixtures.IndexOf(field, stableId));

            for (var cell = 0; cell < field.DominantBiomeIndex.Length; cell++)
            {
                var dominant = field.DominantBiomeIndex[cell];
                if (!landIndices.Contains(dominant))
                    continue;

                for (var b = 0; b < field.BiomeCount; b++)
                {
                    var expected = b == dominant ? 1f : 0f;
                    Assert.AreEqual(
                        expected, field.Weights[field.WeightIndex(cell, b)], 0.0001f,
                        $"Cell {cell} must carry exactly one biome weight after allocation.");
                }
            }
        }

        [Test]
        public void AllocatedWeights_AreNormalisedAndAgreeWithDominantBiomeIndex()
        {
            var field = Classify(seed: 4242);

            for (var cell = 0; cell < field.DominantBiomeIndex.Length; cell++)
            {
                var sum = 0f;
                var best = -1;
                var bestWeight = float.NegativeInfinity;
                for (var b = 0; b < field.BiomeCount; b++)
                {
                    var weight = field.Weights[field.WeightIndex(cell, b)];
                    sum += weight;
                    if (weight <= bestWeight)
                        continue;
                    bestWeight = weight;
                    best = b;
                }

                Assert.AreEqual(1f, sum, 0.001f, $"Cell {cell} weights are not normalised.");
                Assert.AreEqual(best, field.DominantBiomeIndex[cell], $"Cell {cell} dominant mismatch.");
                Assert.Greater(bestWeight, 0f, $"Cell {cell} has no dominant biome weight.");
            }
        }

        // ---------------------------------------------------------------- helpers

        private static BiomeField Classify(int seed) => Classify(BiomeAllocationTestFixtures.CreatePalette(), seed);

        private static BiomeField Classify(WorldBiomePalette palette, int seed)
        {
            var profile = BiomeAllocationTestFixtures.CreateProfile();
            var landforms = BiomeAllocationTestFixtures.CreateFlatLandforms(
                FieldCellsPerSide, FieldCellsPerSide, 150f);
            var hydrology = BiomeAllocationTestFixtures.CreateDryPlan(FieldCellsPerSide, FieldCellsPerSide);
            return BiomeAllocationTestFixtures.Classify(palette, profile, landforms, hydrology, seed);
        }

        private static int[] Dominants(BiomeField field)
        {
            var copy = new int[field.DominantBiomeIndex.Length];
            System.Array.Copy(field.DominantBiomeIndex, copy, copy.Length);
            return copy;
        }

        private static void AssertShare(WorldBiomePalette palette, string stableId, float min, float max)
        {
            var record = BiomeAllocationTestFixtures.Record(palette, stableId);
            Assert.IsNotNull(record, $"Missing biome '{stableId}'.");
            Assert.AreEqual(min, record.MinLandSharePercent, 0.001f, $"{stableId} minimum share.");
            Assert.AreEqual(max, record.MaxLandSharePercent, 0.001f, $"{stableId} maximum share.");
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
