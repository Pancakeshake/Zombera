#if UNITY_EDITOR
// BiomeElevationContractTests.cs
// Guards the authored per-biome elevation response and coastal sand: every biome must point at a
// surface the palette actually knows, only biomes that author a cap strength may cap summits, and
// the sandy / volcanic biomes must resolve to their own rock rather than the alpine snow ladder.

using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class BiomeElevationContractTests
    {
        private const string SurfacePalettePath =
            "Assets/02_Shared/ScriptableObjects/World/Profiles/WorldSurfacePalette.asset";

        private static WorldBiomePalette CreatePalette()
        {
            var palette = ScriptableObject.CreateInstance<WorldBiomePalette>();
            palette.ApplyProgrammaticDefaults();
            return palette;
        }

        [Test]
        public void OnlyBiomesThatAuthorACapStrengthMayCapTheirSummits()
        {
            var palette = CreatePalette();
            foreach (var record in palette.Biomes)
            {
                if (record.PeakCapStrength > 0f)
                    continue;

                Assert.IsTrue(
                    string.IsNullOrEmpty(record.PeakSemantic),
                    $"'{record.StableId}' has a peak surface but no cap strength - it would still cap.");
                Assert.IsFalse(record.HasPeakCap, $"'{record.StableId}' must not cap its summits.");
            }
        }

        [Test]
        public void SandyAndVolcanicBiomesUseTheirOwnRockInsteadOfAlpineSnow()
        {
            var palette = CreatePalette();

            AssertCliff(palette, "Desert", "CliffPink", "CliffRed");
            AssertCliff(palette, "Dunes", "CliffPink", "DesertSand");
            AssertCliff(palette, "Badlands", "CliffRed", "CliffPink");
            AssertCliff(palette, "Ashlands", "LavaRock", "LavaGround");

            foreach (var stableId in new[] { "Desert", "Dunes", "Badlands", "Ashlands" })
            {
                palette.TryGetBiome(stableId, out var record);
                Assert.IsFalse(record.HasPeakCap, $"'{stableId}' must never cap with snow.");
                Assert.AreNotEqual("Snow", record.CliffSemantic, $"'{stableId}' cliff must not be snow.");
                Assert.AreNotEqual("Snow", record.ResolvedHighRockSemantic, $"'{stableId}' high rock must not be snow.");
                Assert.Greater(
                    record.CliffBandOffsetMeters, 0f,
                    $"'{stableId}' ground is already rock or ash, so its cliff band must start higher up " +
                    "or the authored ground gets buried at mid elevation.");
            }
        }

        [Test]
        public void BlackGroundAndSandBiomesDoNotBorrowAlpineSnowOrPinkAccents()
        {
            var palette = CreatePalette();

            palette.TryGetBiome("Ashlands", out var ashlands);
            Assert.AreEqual("LavaGround", ashlands.MidRockSemantic, "Ashlands mid accent must be lava, not pink rock.");
            Assert.AreEqual("LavaRock", ashlands.CliffSemantic);
            Assert.AreEqual(0f, ashlands.PeakCapStrength);

            palette.TryGetBiome("Desert", out var desert);
            Assert.IsEmpty(
                desert.MidRockSemantic,
                "Desert's own cliff already is the pink band, so it must not author a second pink accent.");
        }

        [Test]
        public void AshlandsGroundIsBlackWithLavaAccents()
        {
            var palette = CreatePalette();
            palette.TryGetBiome("Ashlands", out var ashlands);

            var weights = new Dictionary<string, float>();
            foreach (var surface in ashlands.SurfaceWeights)
                weights[surface.SurfaceSemantic] = surface.Weight;

            Assert.IsTrue(weights.ContainsKey("BlackDirt"), "Ashlands needs BlackDirt as its normal ground.");
            Assert.IsTrue(weights.ContainsKey("BlackSand"), "Ashlands needs BlackSand as its beach sand.");
            Assert.IsTrue(weights.ContainsKey("LavaGround"), "Ashlands needs LavaGround.");
            Assert.IsTrue(weights.ContainsKey("LavaRock"), "Ashlands needs LavaRock.");

            foreach (var lava in new[] { "LavaRock", "LavaGround" })
            {
                Assert.Greater(
                    weights["BlackDirt"], weights[lava],
                    $"Black ground must outweigh {lava} in the Ashlands mix.");
            }

            Assert.AreEqual("BlackSand", ashlands.ShoreSandSemantic);
            Assert.AreEqual("BlackSand", ashlands.ShoreWetSandSemantic);
        }

        [Test]
        public void EveryAuthoredSurfaceResolvesInTheSurfacePalette()
        {
            var surfacePalette = AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(SurfacePalettePath);
            Assert.IsNotNull(surfacePalette, $"Missing surface palette at {SurfacePalettePath}.");

            var known = new HashSet<string>();
            foreach (var mapping in surfacePalette.Mappings)
            {
                if (mapping != null && !string.IsNullOrEmpty(mapping.SemanticName))
                    known.Add(mapping.SemanticName);
            }

            var palette = CreatePalette();
            foreach (var record in palette.Biomes)
            {
                AssertKnown(known, record.StableId, "Cliff", record.CliffSemantic);
                AssertKnown(known, record.StableId, "High rock", record.ResolvedHighRockSemantic);
                AssertKnown(known, record.StableId, "Mid rock", record.MidRockSemantic);
                if (!string.IsNullOrEmpty(record.PeakSemantic))
                    AssertKnown(known, record.StableId, "Peak", record.PeakSemantic);
                AssertKnown(known, record.StableId, "Shore sand", record.ShoreSandSemantic);
                AssertKnown(known, record.StableId, "Shore wet sand", record.ShoreWetSandSemantic);

                foreach (var surface in record.SurfaceWeights)
                    AssertKnown(known, record.StableId, "Ground", surface.SurfaceSemantic);
            }
        }

        private static void AssertKnown(HashSet<string> known, string stableId, string role, string semantic)
        {
            if (string.IsNullOrEmpty(semantic))
                return;
            Assert.IsTrue(
                known.Contains(semantic),
                $"'{stableId}' {role} references '{semantic}', which the surface palette does not map.");
        }

        private static void AssertCliff(WorldBiomePalette palette, string stableId, string cliff, string highRock)
        {
            Assert.IsTrue(palette.TryGetBiome(stableId, out var record), $"Missing biome '{stableId}'.");
            Assert.AreEqual(cliff, record.CliffSemantic, $"'{stableId}' cliff surface.");
            Assert.AreEqual(highRock, record.ResolvedHighRockSemantic, $"'{stableId}' high-rock surface.");
        }
    }
}
#endif
