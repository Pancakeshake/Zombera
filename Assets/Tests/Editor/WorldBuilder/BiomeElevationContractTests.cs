#if UNITY_EDITOR
// BiomeElevationContractTests.cs
// Guards the authored per-biome elevation response and coastal sand: every biome must point at a
// surface the palette actually knows, only biomes that author a cap strength may cap summits, and
// the dry biome must resolve to its own rock instead of the alpine snow ladder it used to borrow.
//
// After the eight-biome geography pivot this is also where the retired biomes' visual identities are
// pinned down: Scrubland carries the dry rock ladder and sand that desert / dunes / badlands /
// savanna / ashlands owned, and Mountains owns the map's only summit snow.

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

        /// <summary>
        /// Mountains is the only biome allowed a summit snow cap. Snow and AlpineSnow were retired as
        /// biomes, so if any other record caps with snow the pivot has been undone.
        /// </summary>
        [Test]
        public void OnlyMountainsCapsItsSummitsWithSnow()
        {
            var palette = CreatePalette();
            foreach (var record in palette.Biomes)
            {
                if (record.StableId == WorldBiomeIds.Mountains)
                {
                    Assert.IsTrue(record.HasPeakCap, "Mountains must cap its summits with snow.");
                    Assert.AreEqual(WorldSurfaceSemantics.Snow, record.PeakSemantic);
                    continue;
                }

                Assert.IsFalse(
                    record.HasPeakCap,
                    $"'{record.StableId}' caps its summits; only Mountains may own the snow cap.");
            }
        }

        /// <summary>
        /// Scrubland inherits the dry rock ladder that Desert, Dunes, Badlands and Ashlands used to
        /// own: red faces on the steepest ground, pink on the high broken ground above them, its own
        /// sand on the coast, and a raised cliff band so the authored dry ground is not buried.
        /// </summary>
        [Test]
        public void ScrublandUsesItsOwnDryRockInsteadOfAlpineSnow()
        {
            var palette = CreatePalette();

            AssertCliff(palette, WorldBiomeIds.Scrubland, "CliffRed", "CliffPink");

            Assert.IsTrue(palette.TryGetBiome(WorldBiomeIds.Scrubland, out var scrubland));
            Assert.IsFalse(scrubland.HasPeakCap, "Scrubland must never cap with snow.");
            Assert.AreNotEqual(
                WorldSurfaceSemantics.Snow, scrubland.CliffSemantic, "Scrubland cliff must not be snow.");
            Assert.AreNotEqual(
                WorldSurfaceSemantics.Snow, scrubland.ResolvedHighRockSemantic,
                "Scrubland high rock must not be snow.");
            Assert.Greater(
                scrubland.CliffBandOffsetMeters, 0f,
                "Scrubland's normal ground is already dry rock and sand, so its cliff band must start " +
                "higher up or the authored ground gets buried at mid elevation.");
            Assert.AreEqual(
                "DesertSand", scrubland.ShoreSandSemantic,
                "Scrubland's coast must publish its own dry sand, not the temperate beach sand.");
        }

        /// <summary>
        /// The dry biome's surface mix is where the retired sandy / black-ground looks now live, so
        /// the mix must actually contain them rather than a single flat grass.
        /// </summary>
        [Test]
        public void ScrublandGroundMixesDryRockSandAndBlackDirt()
        {
            var palette = CreatePalette();
            Assert.IsTrue(palette.TryGetBiome(WorldBiomeIds.Scrubland, out var scrubland));

            var weights = new Dictionary<string, float>();
            foreach (var surface in scrubland.SurfaceWeights)
                weights[surface.SurfaceSemantic] = surface.Weight;

            foreach (var required in new[] { "SparseGrass", "BlackDirt", "DesertSand", "SandCracks", "CliffRed" })
            {
                Assert.IsTrue(
                    weights.ContainsKey(required),
                    $"Scrubland's mix is missing '{required}'; the retired dry looks would stop appearing.");
            }

            // The dry ground must outweigh any single rock face, or the region reads as a canyon
            // rather than as dry open country.
            Assert.Greater(
                weights["SparseGrass"], weights["CliffRed"],
                "Dry open ground must outweigh the rock face in the Scrubland mix.");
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
