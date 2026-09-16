using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed partial class WorldBiomePalette
    {
        /// <summary>Rebuilds biome records with tuned curves and surface weights.</summary>
        public void ApplyProgrammaticDefaults()
        {
            biomes = BuildDefaultBiomes();
        }

        /// <summary>
        /// The eight primary biomes plus the CityArea overlay.
        ///
        /// Geography beats climate variety: one coherent region whose character comes from terrain,
        /// moisture, elevation, slope and land use, not from adjacent climate zones. Everything the
        /// old palette expressed as a separate region (snow, swamp, taiga, dunes, badlands, ashlands,
        /// desert, savanna, alpine) is now a band or an accent *inside* one of these eight, driven by
        /// the per-biome elevation response and surface weight lists below.
        /// </summary>
        private static List<WorldBiomeRecord> BuildDefaultBiomes()
        {
            return new List<WorldBiomeRecord>
            {
                // ── Coastal water ────────────────────────────────────────────────
                Make(
                    WorldBiomeIds.Ocean,
                    4f,
                    0f,
                    99f,
                    WorldBiomeCurvePresets.LowBelow(0.99f),
                    WorldBiomeCurvePresets.Bell(0.5f, 1f),
                    WorldBiomeCurvePresets.LowBelow(0.2f),
                    WorldBiomeCurvePresets.Bell(0.1f, 0.4f),
                    ("Sand", 0.7f),
                    ("WetSand", 0.2f),
                    ("Dirt", 0.1f)),

                // ── Coast: beach, rocky coast, marsh coast ───────────────────────
                // Host-biome sand (ShoreSandSemantic) decides whether a given stretch reads as
                // sand, black sand or wet mud, so one coastal system covers every coast type.
                Make(
                    WorldBiomeIds.Shore,
                    2.2f,
                    0.35f,
                    1.2f,
                    WorldBiomeCurvePresets.Bell(0.55f, 0.5f),
                    WorldBiomeCurvePresets.Bell(0.65f, 0.45f),
                    WorldBiomeCurvePresets.Bell(0.2f, 0.35f),
                    WorldBiomeCurvePresets.SlopeLowToMid(),
                    ("Sand", 0.6f),
                    ("WetSand", 0.2f),
                    ("BlackSand", 0.1f),
                    ("Dirt", 0.1f)),

                // ── Farmland, fields, outskirts, city expansion ──────────────────
                Make(
                    WorldBiomeIds.Plains,
                    1f,
                    1f,
                    1f,
                    WorldBiomeCurvePresets.Bell(0.55f, 0.45f),
                    WorldBiomeCurvePresets.Bell(0.45f, 0.45f),
                    WorldBiomeCurvePresets.Bell(0.25f, 0.38f),
                    WorldBiomeCurvePresets.SlopeLowToMid(),
                    ("GrassGreen", 0.5f),
                    ("GrassYellow", 0.35f),
                    ("MeadowGrass", 0.1f),
                    ("Dirt", 0.05f)),

                // ── Rolling countryside and transitional terrain ─────────────────
                Make(
                    WorldBiomeIds.Hills,
                    1.15f,
                    0.75f,
                    1.15f,
                    WorldBiomeCurvePresets.Bell(0.5f, 0.5f),
                    WorldBiomeCurvePresets.Bell(0.45f, 0.55f),
                    WorldBiomeCurvePresets.Bell(0.42f, 0.32f),
                    WorldBiomeCurvePresets.Bell(0.45f, 0.38f),
                    ("GrassGreen", 0.45f),
                    ("GrassYellow", 0.3f),
                    ("SparseGrass", 0.15f),
                    ("MeadowGrass", 0.1f)),

                // ── Main wilderness ──────────────────────────────────────────────
                // Taiga folded in: the cold/dry end of this biome's own moisture range now shows
                // DryForestFloor instead of becoming a separate climate region.
                Make(
                    WorldBiomeIds.Forest,
                    1.2f,
                    0.85f,
                    1.1f,
                    WorldBiomeCurvePresets.Bell(0.5f, 0.42f),
                    WorldBiomeCurvePresets.HighAbove(0.52f),
                    WorldBiomeCurvePresets.Bell(0.38f, 0.38f),
                    WorldBiomeCurvePresets.SlopeLowToMid(0.85f),
                    ("JungleFloor", 0.4f),
                    ("GrassGreen", 0.3f),
                    ("DryForestFloor", 0.2f),
                    ("Dirt", 0.1f)),

                // ── Rivers, floodplains, lakes, marshes ──────────────────────────
                // Swamp folded in: the wettest, flattest end of this biome now owns SwampMud
                // outright rather than splitting off a second wetland region.
                Make(
                    WorldBiomeIds.Wetland,
                    1.5f,
                    0.25f,
                    1.6f,
                    WorldBiomeCurvePresets.Bell(0.5f, 0.5f),
                    WorldBiomeCurvePresets.HighAbove(0.76f),
                    WorldBiomeCurvePresets.Bell(0.18f, 0.34f),
                    WorldBiomeCurvePresets.SlopeLowToMid(0.7f),
                    ("SwampMud", 0.5f),
                    ("WetSand", 0.25f),
                    ("GrassGreen", 0.15f),
                    ("WetRock", 0.1f)),

                // ── Major geographical barrier ───────────────────────────────────
                // Snow and AlpineSnow folded in: SummitSnowSemantic + PeakCapStrength 1 make
                // snow the summit band of one mountain range instead of two alpine regions.
                Make(
                    WorldBiomeIds.Mountains,
                    1.5f,
                    0.15f,
                    2.2f,
                    WorldBiomeCurvePresets.Bell(0.35f, 0.6f),
                    WorldBiomeCurvePresets.Bell(0.4f, 0.65f),
                    WorldBiomeCurvePresets.HighAbove(0.55f),
                    WorldBiomeCurvePresets.SlopeMidToHigh(),
                    ("CliffDark", 0.35f),
                    ("SnowRock", 0.3f),
                    ("Snow", 0.2f),
                    ("CliffBright", 0.15f)),

                // ── Dry / open transitional terrain ──────────────────────────────
                // Absorbs Desert, Dunes, Savanna, Badlands and Ashlands. The dry-rock ladder
                // (CliffRed → CliffPink) plus DesertSand / SandCracks / BlackDirt carry the
                // identities those five used to own as regions.
                Make(
                    WorldBiomeIds.Scrubland,
                    1.1f,
                    0.55f,
                    1.35f,
                    WorldBiomeCurvePresets.HighAbove(0.5f),
                    WorldBiomeCurvePresets.LowBelow(0.38f),
                    WorldBiomeCurvePresets.Bell(0.38f, 0.44f),
                    WorldBiomeCurvePresets.Bell(0.42f, 0.4f),
                    ("SparseGrass", 0.28f),
                    ("MeadowGrass", 0.2f),
                    ("BlackDirt", 0.18f),
                    ("DesertSand", 0.12f),
                    ("SandCracks", 0.12f),
                    ("CliffRed", 0.1f)),

                // ── City overlay (never dominant, never allocated) ───────────────
                Make(
                    WorldBiomeIds.CityArea,
                    3f,
                    1f,
                    1f,
                    WorldBiomeCurvePresets.Bell(0.5f, 1f),
                    WorldBiomeCurvePresets.Bell(0.5f, 1f),
                    WorldBiomeCurvePresets.Bell(0.5f, 1f),
                    WorldBiomeCurvePresets.Bell(0.2f, 0.8f))
            };
        }

        private static WorldBiomeRecord Make(
            string stableId,
            float priority,
            float buildability,
            float roadCost,
            AnimationCurve temp,
            AnimationCurve moisture,
            AnimationCurve elevation,
            AnimationCurve slope,
            params (string semantic, float weight)[] surfaces)
        {
            LandShareRanges.For(stableId, out var minShare, out var maxShare);
            ElevationResponse.For(
                stableId,
                out var cliff,
                out var highRock,
                out var peak,
                out var peakStrength,
                out var midRock,
                out var cliffBandOffset,
                out var shoreSand,
                out var shoreWetSand);
            var record = new WorldBiomeRecord
            {
                StableId = stableId,
                Priority = priority,
                BuildabilityMultiplier = buildability,
                RoadCostMultiplier = roadCost,
                TemperatureCurve = temp,
                MoistureCurve = moisture,
                ElevationCurve = elevation,
                SlopeCurve = slope,
                IsCityAreaOverlay = stableId == WorldBiomeIds.CityArea,
                MinLandSharePercent = minShare,
                MaxLandSharePercent = maxShare,
                CliffSemantic = cliff,
                HighRockSemantic = highRock,
                PeakSemantic = peak,
                PeakCapStrength = peakStrength,
                MidRockSemantic = midRock,
                CliffBandOffsetMeters = cliffBandOffset,
                ShoreSandSemantic = shoreSand,
                ShoreWetSandSemantic = shoreWetSand
            };

            for (var i = 0; i < surfaces.Length; i++)
            {
                record.SurfaceWeights.Add(new WorldBiomeSurfaceWeight
                {
                    SurfaceSemantic = surfaces[i].semantic,
                    Weight = surfaces[i].weight
                });
            }

            return record;
        }

        /// <summary>
        /// Authored land-share budget for the seven allocatable land biomes. The common biomes
        /// carry the region, Scrubland and Wetland shape it, and Mountains stay a barrier.
        ///
        /// <see cref="BiomeRegionAllocator.TryValidateLandShares"/> throws unless the minima total
        /// at most 100% and the maxima total at least 100%. Current totals: 71% / 125%.
        /// </summary>
        internal static class LandShareRanges
        {
            private const float CommonMin = 14f;
            private const float CommonMax = 22f;
            private const float DryMin = 9f;
            private const float DryMax = 16f;
            private const float RegionalMin = 8f;
            private const float RegionalMax = 15f;

            internal static void For(string stableId, out float min, out float max)
            {
                switch (stableId)
                {
                    case WorldBiomeIds.Plains:
                    case WorldBiomeIds.Hills:
                    case WorldBiomeIds.Forest:
                        min = CommonMin;
                        max = CommonMax;
                        return;
                    case WorldBiomeIds.Scrubland:
                        min = DryMin;
                        max = DryMax;
                        return;
                    case WorldBiomeIds.Wetland:
                    case WorldBiomeIds.Mountains:
                        min = RegionalMin;
                        max = RegionalMax;
                        return;
                    default:
                        // Ocean, Shore and the CityArea overlay are not quota-allocated.
                        min = 0f;
                        max = 0f;
                        return;
                }
            }
        }

        /// <summary>
        /// Authored elevation response per biome: which rock shows on steep faces, which shows on
        /// high ground, which summit caps the peaks, and which sand the biome lays on its own coast.
        ///
        /// This table is where the retired biomes' identities now live. Forest carries taiga's dark
        /// rock, Scrubland carries the dry rock ladder that desert / dunes / badlands / savanna /
        /// ashlands used to own, and Mountains owns the only summit snow on the map.
        /// </summary>
        internal static class ElevationResponse
        {
            internal static void For(
                string stableId,
                out string cliff,
                out string highRock,
                out string peak,
                out float peakStrength,
                out string midRock,
                out float cliffBandOffset,
                out string shoreSand,
                out string shoreWetSand)
            {
                // Temperate default: dark rock faces shade into light cliff on the high, less steep
                // ground above them, dry sand beach, no summit cap.
                cliff = "CliffDark";
                highRock = "CliffBright";
                peak = string.Empty;
                peakStrength = 0f;
                midRock = "CliffPink";
                cliffBandOffset = 0f;
                shoreSand = "Sand";
                shoreWetSand = "WetSand";

                switch (stableId)
                {
                    case WorldBiomeIds.Forest:
                        // Cold forest ground is wet; its coast reads as wet sand, not dry beach.
                        shoreSand = "WetSand";
                        return;

                    case WorldBiomeIds.Wetland:
                        // Soft banks: wet rock instead of dry cliff, and no warm mid accent.
                        cliff = "WetRock";
                        highRock = "CliffDark";
                        midRock = "WetRock";
                        shoreSand = "WetSand";
                        return;

                    case WorldBiomeIds.Mountains:
                        // The map's only summit snow.
                        highRock = "SnowRock";
                        peak = WorldSurfaceSemantics.Snow;
                        peakStrength = 1f;
                        return;

                    case WorldBiomeIds.Scrubland:
                        // Dry rock ladder: red faces on the steepest ground, pink on the high
                        // broken ground above them, sand own the surface and the coast. The base
                        // offset is raised so authored dry ground survives lower down and rock only
                        // takes over on real high ground and true cliff faces.
                        cliff = "CliffRed";
                        highRock = "CliffPink";
                        midRock = "CliffPink";
                        cliffBandOffset = 240f;
                        shoreSand = "DesertSand";
                        return;

                    case WorldBiomeIds.Hills:
                        // Warm mid accent on the rolling dry ground; otherwise the temperate default.
                        return;

                    default:
                        // Ocean, Shore, Plains and the CityArea overlay use the default above.
                        return;
                }
            }
        }
    }
}
