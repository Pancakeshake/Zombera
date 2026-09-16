#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class BiomeClassifierTests
    {
        /// <summary>
        /// Identifiers retired by the 8-biome geography pivot. They must never reappear in a
        /// classified field: each one used to be an independent region competing for land share,
        /// which is what made the map read as a climate showcase instead of one coherent region.
        /// The environments themselves survive as bands inside a primary biome.
        /// </summary>
        private static readonly string[] RetiredBiomeIds =
        {
            "Desert", "Dunes", "Badlands", "Savanna", "Ashlands",
            "Taiga", "Swamp", "Snow", "AlpineSnow"
        };

        [Test]
        public void Classify_AllOceanEdges_ForcesOceanOnWestEdgeCell()
        {
            var palette = WorldBuilderTestFixtures.CreatePalette();
            var hydrologyProfile = ScriptableObject.CreateInstance<HydrologyProfile>();
            var landformProfile = WorldBuilderTestFixtures.CreateLandformProfile(edgeDepth: 600f);
            var session = WorldMapSession.Create(
                WorldMapSizeTier.Medium,
                seed: 42,
                profileVersion: 1,
                originXZ: Vector2.zero,
                tilesPerSide: 8,
                tileSizeMeters: 1000f);

            var landforms = WorldBuilderTestFixtures.CreateFlatLandforms(8, 8, 125f, 50f);
            var hydrology = new HydrologyPlan(8, 8, 125f, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(hydrology);
            // Ocean is hydrology-owned: in production the all-ocean edge setting carves the ocean
            // trench, and hydrology marks those cells Ocean. The synthetic flat plan has no trench,
            // so mirror that here — otherwise the fixture is dry land the curve model merely called
            // "Ocean", which the biome region allocator correctly reclaims for a land biome.
            for (var z = 0; z < hydrology.Height; z++)
                hydrology.WaterClass[hydrology.Index(0, z)] = WorldWaterClass.Ocean;

            var field = BiomeClassifier.Classify(new BiomeClassifier.ClassifyArgs(landforms, hydrology, new BiomeClassifier.ClassifyProfiles(palette, hydrologyProfile, landformProfile, null), session, 7));

            field.TryGetDominantStableId(0, out var edgeBiome);
            Assert.AreEqual(WorldBiomeIds.Ocean, edgeBiome);
            Assert.IsTrue(field.NoBuild[0]);
            Assert.AreEqual(0f, field.Buildability[0], 0.001f);
        }

        [Test]
        public void Classify_OceanCell_ForcesOceanAndNoBuild()
        {
            var palette = WorldBuilderTestFixtures.CreatePalette();
            var hydrologyProfile = ScriptableObject.CreateInstance<HydrologyProfile>();
            var landformProfile = WorldBuilderTestFixtures.CreateLandformProfile(edgeDepth: 200f);
            var session = WorldMapSession.Create(
                WorldMapSizeTier.Medium,
                seed: 42,
                profileVersion: 1,
                originXZ: Vector2.zero,
                tilesPerSide: 8,
                tileSizeMeters: 1000f);

            var landforms = WorldBuilderTestFixtures.CreateFlatLandforms(8, 8, 125f, 50f);
            var hydrology = new HydrologyPlan(8, 8, 125f, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(hydrology);
            hydrology.WaterClass[hydrology.Index(4, 0)] = WorldWaterClass.Ocean;

            var field = BiomeClassifier.Classify(new BiomeClassifier.ClassifyArgs(landforms, hydrology, new BiomeClassifier.ClassifyProfiles(palette, hydrologyProfile, landformProfile, null), session, 7));

            var cell = hydrology.Index(4, 0);
            field.TryGetDominantStableId(cell, out var oceanBiome);
            Assert.AreEqual(WorldBiomeIds.Ocean, oceanBiome);
            Assert.IsTrue(field.NoBuild[cell]);
        }

        /// <summary>
        /// The pivot's core contract: the palette holds the eight primary biomes plus the CityArea
        /// overlay, and nothing else.
        /// </summary>
        [Test]
        public void ApplyProgrammaticDefaults_ContainsExactlyThePrimaryBiomes()
        {
            var palette = WorldBuilderTestFixtures.CreatePalette();

            Assert.AreEqual(WorldBiomeIds.All.Length, palette.Biomes.Count);
            for (var i = 0; i < WorldBiomeIds.All.Length; i++)
            {
                Assert.IsTrue(
                    palette.TryGetBiome(WorldBiomeIds.All[i], out _),
                    $"Missing primary biome '{WorldBiomeIds.All[i]}'.");
            }

            for (var i = 0; i < RetiredBiomeIds.Length; i++)
            {
                Assert.IsFalse(
                    palette.TryGetBiome(RetiredBiomeIds[i], out _),
                    $"Retired biome '{RetiredBiomeIds[i]}' must not be in the palette.");
            }
        }

        [Test]
        public void ApplyProgrammaticDefaults_LandSharesCanCoverAllLand()
        {
            var palette = WorldBuilderTestFixtures.CreatePalette();

            var floor = 0f;
            var ceiling = 0f;
            for (var i = 0; i < palette.Biomes.Count; i++)
            {
                var record = palette.Biomes[i];
                if (record == null || !record.IsAllocatedLandBiome)
                    continue;
                floor += record.MinLandSharePercent;
                ceiling += record.MaxLandSharePercent;
            }

            // BiomeRegionAllocator.TryValidateLandShares throws outside this window.
            Assert.LessOrEqual(floor, 100f, "Authored land-share floors must fit inside the map.");
            Assert.GreaterOrEqual(ceiling, 100f, "Authored land-share ceilings must be able to cover all land.");
        }

        [Test]
        public void Classify_SeedSweep_AlwaysFindsEveryPrimaryLandBiome()
        {
            var palette = WorldBuilderTestFixtures.CreatePalette();
            var hydrologyProfile = ScriptableObject.CreateInstance<HydrologyProfile>();
            var landformProfile = WorldBuilderTestFixtures.CreateLandformProfile(edgeDepth: 200f);
            var session = WorldMapSession.Create(
                WorldMapSizeTier.Medium,
                seed: 11,
                profileVersion: 1,
                originXZ: Vector2.zero,
                tilesPerSide: 8,
                tileSizeMeters: 1000f);

            var found = new bool[WorldBiomeIds.All.Length];

            for (var biomeSeed = 0; biomeSeed < 32; biomeSeed++)
            {
                var wetHydrology = new HydrologyPlan(8, 8, 125f, Vector2.zero);
                WorldBuilderTestFixtures.FillMoistHydrology(wetHydrology, centerX: 4, centerZ: 4);

                var lowLandforms = WorldBuilderTestFixtures.CreateFlatLandforms(8, 8, 125f, 40f);
                var ridgeLandforms = WorldBuilderTestFixtures.CreateRidgeLandforms(
                    8, 8, 125f, baseHeight: 120f, ridgeHeight: 200f);
                var highLandforms = WorldBuilderTestFixtures.CreateFlatLandforms(8, 8, 125f, 520f);

                var dryHydrology = new HydrologyPlan(8, 8, 125f, Vector2.zero);
                WorldBuilderTestFixtures.FillHydrologyDefaults(dryHydrology);

                ScanField(Classify(lowLandforms, dryHydrology, palette, hydrologyProfile, landformProfile, session, biomeSeed), found);
                ScanField(Classify(lowLandforms, wetHydrology, palette, hydrologyProfile, landformProfile, session, biomeSeed), found);
                ScanField(Classify(ridgeLandforms, dryHydrology, palette, hydrologyProfile, landformProfile, session, biomeSeed), found);
                ScanField(Classify(highLandforms, dryHydrology, palette, hydrologyProfile, landformProfile, session, biomeSeed), found);
            }

            for (var i = 0; i < WorldBiomeIds.AllocatableLand.Length; i++)
            {
                var index = IndexOfStableId(WorldBiomeIds.AllocatableLand[i]);
                Assert.IsTrue(
                    found[index],
                    $"Primary land biome '{WorldBiomeIds.AllocatableLand[i]}' never appeared in the seed sweep.");
            }
        }

        /// <summary>
        /// The regression that keeps the patchwork from creeping back: no classified cell may be
        /// owned by a retired identifier, across a seed sweep.
        /// </summary>
        [Test]
        public void Classify_ProductionShape_FieldContainsNoRetiredBiomeIds()
        {
            var palette = WorldBuilderTestFixtures.CreatePalette();
            var hydrologyProfile = ScriptableObject.CreateInstance<HydrologyProfile>();
            var landformProfile = WorldBuilderTestFixtures.CreateLandformProfile(edgeDepth: 200f);
            var session = WorldMapSession.Create(
                WorldMapSizeTier.Medium,
                seed: 23,
                profileVersion: 1,
                originXZ: Vector2.zero,
                tilesPerSide: 16,
                tileSizeMeters: 1000f);

            var landforms = WorldBuilderTestFixtures.CreateRidgeLandforms(
                16, 16, 125f, baseHeight: 180f, ridgeHeight: 240f);
            var hydrology = new HydrologyPlan(16, 16, 125f, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(hydrology);

            for (var biomeSeed = 0; biomeSeed < 16; biomeSeed++)
            {
                var field = Classify(landforms, hydrology, palette, hydrologyProfile, landformProfile, session, biomeSeed);

                for (var b = 0; b < field.BiomeStableIds.Length; b++)
                {
                    var stableId = field.BiomeStableIds[b];
                    Assert.IsFalse(
                        System.Array.IndexOf(RetiredBiomeIds, stableId) >= 0,
                        $"Retired biome '{stableId}' was classified into the field.");
                }
            }
        }

        private static BiomeField Classify(
            LandformField landforms,
            HydrologyPlan hydrology,
            WorldBiomePalette palette,
            HydrologyProfile hydrologyProfile,
            LandformProfile landformProfile,
            WorldMapSession session,
            int biomeSeed) =>
            BiomeClassifier.Classify(new BiomeClassifier.ClassifyArgs(
                landforms,
                hydrology,
                new BiomeClassifier.ClassifyProfiles(palette, hydrologyProfile, landformProfile, null),
                session,
                biomeSeed));

        private static void ScanField(BiomeField field, bool[] found)
        {
            for (var i = 0; i < field.DominantBiomeIndex.Length; i++)
            {
                field.TryGetDominantStableId(i, out var stableId);
                var index = IndexOfStableId(stableId);
                if (index >= 0)
                    found[index] = true;
            }
        }

        private static int IndexOfStableId(string stableId)
        {
            for (var i = 0; i < WorldBiomeIds.All.Length; i++)
            {
                if (WorldBiomeIds.All[i] == stableId)
                    return i;
            }

            return -1;
        }
    }
}
#endif
