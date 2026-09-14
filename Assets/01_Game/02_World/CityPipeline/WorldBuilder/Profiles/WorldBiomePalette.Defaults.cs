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

        private static List<WorldBiomeRecord> BuildDefaultBiomes()
        {
            return new List<WorldBiomeRecord>
            {
                Make(
                    "Ocean",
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
                Make(
                    "Shore",
                    2.2f,
                    0.35f,
                    1.2f,
                    WorldBiomeCurvePresets.Bell(0.55f, 0.5f),
                    WorldBiomeCurvePresets.Bell(0.65f, 0.45f),
                    WorldBiomeCurvePresets.Bell(0.2f, 0.35f),
                    WorldBiomeCurvePresets.SlopeLowToMid(),
                    ("Sand", 0.7f),
                    ("BlackSand", 0.15f),
                    ("Dirt", 0.15f)),
                Make(
                    "Plains",
                    1f,
                    1f,
                    1f,
                    WorldBiomeCurvePresets.Bell(0.55f, 0.4f),
                    WorldBiomeCurvePresets.Bell(0.45f, 0.4f),
                    WorldBiomeCurvePresets.Bell(0.25f, 0.35f),
                    WorldBiomeCurvePresets.SlopeLowToMid(),
                    ("GrassGreen", 0.55f),
                    ("GrassYellow", 0.45f)),
                Make(
                    "Hills",
                    1.15f,
                    0.75f,
                    1.15f,
                    WorldBiomeCurvePresets.Bell(0.5f, 0.45f),
                    WorldBiomeCurvePresets.Bell(0.45f, 0.5f),
                    WorldBiomeCurvePresets.Bell(0.42f, 0.28f),
                    WorldBiomeCurvePresets.Bell(0.45f, 0.35f),
                    ("GrassGreen", 0.5f),
                    ("GrassYellow", 0.35f),
                    ("SparseGrass", 0.15f)),
                Make(
                    "Mountains",
                    1.5f,
                    0.15f,
                    2.2f,
                    WorldBiomeCurvePresets.Bell(0.35f, 0.55f),
                    WorldBiomeCurvePresets.Bell(0.4f, 0.6f),
                    WorldBiomeCurvePresets.HighAbove(0.55f),
                    WorldBiomeCurvePresets.SlopeMidToHigh(),
                    ("CliffDark", 0.45f),
                    ("SnowRock", 0.35f),
                    ("Snow", 0.2f)),
                Make(
                    "Desert",
                    1.1f,
                    0.4f,
                    1.5f,
                    WorldBiomeCurvePresets.HighAbove(0.62f),
                    WorldBiomeCurvePresets.LowBelow(0.32f),
                    WorldBiomeCurvePresets.Bell(0.35f, 0.45f),
                    WorldBiomeCurvePresets.SlopeLowToMid(),
                    ("DesertSand", 0.6f),
                    ("Sand", 0.3f),
                    ("SandCracks", 0.1f)),
                Make(
                    "Snow",
                    1.4f,
                    0.2f,
                    1.8f,
                    WorldBiomeCurvePresets.LowBelow(0.28f),
                    WorldBiomeCurvePresets.Bell(0.45f, 0.7f),
                    WorldBiomeCurvePresets.HighAbove(0.72f),
                    WorldBiomeCurvePresets.SlopeMidToHigh(0.75f),
                    ("Snow", 0.5f),
                    ("SnowRock", 0.35f),
                    ("CliffDark", 0.15f)),
                Make(
                    "Forest",
                    1.2f,
                    0.85f,
                    1.1f,
                    WorldBiomeCurvePresets.Bell(0.52f, 0.35f),
                    WorldBiomeCurvePresets.HighAbove(0.55f),
                    WorldBiomeCurvePresets.Bell(0.38f, 0.35f),
                    WorldBiomeCurvePresets.SlopeLowToMid(0.85f),
                    ("JungleFloor", 0.5f),
                    ("GrassGreen", 0.35f),
                    ("Dirt", 0.15f)),
                Make(
                    "Wetland",
                    1.5f,
                    0.25f,
                    1.6f,
                    WorldBiomeCurvePresets.Bell(0.5f, 0.45f),
                    WorldBiomeCurvePresets.HighAbove(0.78f),
                    WorldBiomeCurvePresets.Bell(0.18f, 0.3f),
                    WorldBiomeCurvePresets.SlopeLowToMid(0.7f),
                    ("SwampMud", 0.45f),
                    ("WetSand", 0.3f),
                    ("GrassGreen", 0.25f)),
                Make(
                    "Badlands",
                    1.25f,
                    0.25f,
                    1.7f,
                    WorldBiomeCurvePresets.HighAbove(0.58f),
                    WorldBiomeCurvePresets.LowBelow(0.28f),
                    WorldBiomeCurvePresets.Bell(0.45f, 0.35f),
                    WorldBiomeCurvePresets.SlopeMidToHigh(),
                    ("BlackDirt", 0.4f),
                    ("CliffRed", 0.35f),
                    ("SandCracks", 0.25f)),
                Make(
                    "Dunes",
                    1.15f,
                    0.35f,
                    1.4f,
                    WorldBiomeCurvePresets.HighAbove(0.68f),
                    WorldBiomeCurvePresets.LowBelow(0.18f),
                    WorldBiomeCurvePresets.Bell(0.22f, 0.3f),
                    WorldBiomeCurvePresets.Bell(0.35f, 0.4f),
                    ("DesertSand", 0.7f),
                    ("Sand", 0.25f),
                    ("SandCracks", 0.05f)),
                Make(
                    "AlpineSnow",
                    1.45f,
                    0.15f,
                    2f,
                    WorldBiomeCurvePresets.LowBelow(0.22f),
                    WorldBiomeCurvePresets.Bell(0.42f, 0.5f),
                    WorldBiomeCurvePresets.HighAbove(0.78f),
                    WorldBiomeCurvePresets.SlopeMidToHigh(),
                    ("Snow", 0.6f),
                    ("SnowRock", 0.3f),
                    ("CliffDark", 0.1f)),
                Make(
                    "Savanna",
                    1.05f,
                    0.9f,
                    1.05f,
                    WorldBiomeCurvePresets.HighAbove(0.62f),
                    WorldBiomeCurvePresets.Bell(0.28f, 0.25f),
                    WorldBiomeCurvePresets.Bell(0.25f, 0.35f),
                    WorldBiomeCurvePresets.SlopeLowToMid(),
                    ("MeadowGrass", 0.6f),
                    ("SparseGrass", 0.4f)),
                Make(
                    "Taiga",
                    1.25f,
                    0.7f,
                    1.2f,
                    WorldBiomeCurvePresets.LowBelow(0.32f),
                    WorldBiomeCurvePresets.Bell(0.52f, 0.45f),
                    WorldBiomeCurvePresets.Bell(0.35f, 0.35f),
                    WorldBiomeCurvePresets.SlopeLowToMid(),
                    ("DryForestFloor", 0.6f),
                    ("SparseGrass", 0.4f)),
                Make(
                    "Swamp",
                    1.55f,
                    0.2f,
                    1.75f,
                    WorldBiomeCurvePresets.Bell(0.58f, 0.35f),
                    WorldBiomeCurvePresets.HighAbove(0.82f),
                    WorldBiomeCurvePresets.LowBelow(0.22f),
                    WorldBiomeCurvePresets.SlopeLowToMid(0.6f),
                    ("SwampMud", 0.7f),
                    ("JungleFloor", 0.3f)),
                Make(
                    "Scrubland",
                    1.1f,
                    0.55f,
                    1.35f,
                    WorldBiomeCurvePresets.HighAbove(0.55f),
                    WorldBiomeCurvePresets.LowBelow(0.35f),
                    WorldBiomeCurvePresets.Bell(0.38f, 0.4f),
                    WorldBiomeCurvePresets.Bell(0.42f, 0.35f),
                    ("SparseGrass", 0.4f),
                    ("MeadowGrass", 0.3f),
                    ("BlackDirt", 0.3f)),
                Make(
                    "Ashlands",
                    1.6f,
                    0.3f,
                    1.9f,
                    WorldBiomeCurvePresets.Bell(0.48f, 0.12f),
                    WorldBiomeCurvePresets.LowBelow(0.25f),
                    WorldBiomeCurvePresets.Bell(0.5f, 0.25f),
                    WorldBiomeCurvePresets.SlopeMidToHigh(0.85f),
                    ("BlackDirt", 0.45f),
                    ("BlackSand", 0.2f),
                    ("LavaGround", 0.2f),
                    ("LavaRock", 0.15f)),
                Make(
                    "CityArea",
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
        /// Authored land-share budget for every default biome: common biomes carry the map,
        /// regional biomes shape it, niche biomes stay rare, and Ashlands is a singular find.
        /// Minima total 61% and maxima total 143%, so every quota set can cover all land.
        /// </summary>
        internal static class LandShareRanges
        {
            private const float CommonMin = 8f;
            private const float CommonMax = 14f;
            private const float RegionalMin = 4f;
            private const float RegionalMax = 10f;
            private const float NicheMin = 2f;
            private const float NicheMax = 7f;
            private const float RareMin = 1f;
            private const float RareMax = 3f;

            internal static void For(string stableId, out float min, out float max)
            {
                switch (stableId)
                {
                    case "Plains":
                    case "Hills":
                    case "Forest":
                        min = CommonMin;
                        max = CommonMax;
                        return;
                    case "Mountains":
                    case "Desert":
                    case "Wetland":
                    case "Badlands":
                    case "Savanna":
                    case "Taiga":
                    case "Scrubland":
                        min = RegionalMin;
                        max = RegionalMax;
                        return;
                    case "Snow":
                    case "Dunes":
                    case "AlpineSnow":
                    case "Swamp":
                        min = NicheMin;
                        max = NicheMax;
                        return;
                    case "Ashlands":
                        min = RareMin;
                        max = RareMax;
                        return;
                    default:
                        // Ocean, Shore, and the CityArea overlay are not quota-allocated.
                        min = 0f;
                        max = 0f;
                        return;
                }
            }
        }

        /// <summary>
        /// Authored elevation response and coastal sand per biome. The shared snow/rock ladder is
        /// gone: steep ground shows the biome's own cliff rock (Desert shows yellow/red canyon rock,
        /// Ashlands shows lava), and only biomes that author a cap strength get summit snow.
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
                    case "Forest":
                        shoreSand = "WetSand";
                        return;
                    case "Savanna":
                        cliff = "CliffRed";
                        return;
                    case "Scrubland":
                        cliff = "CliffRed";
                        highRock = "CliffDark";
                        return;
                    case "Taiga":
                        shoreSand = "WetSand";
                        peak = "Snow";
                        peakStrength = 0.4f;
                        return;
                    case "Wetland":
                    case "Swamp":
                        cliff = "WetRock";
                        highRock = "CliffDark";
                        midRock = "WetRock";
                        shoreSand = "WetSand";
                        return;
                    case "Desert":
                        // Sandy ground owns the surface; yellow/red canyon rock only on real cliffs.
                        cliff = "CliffPink";
                        highRock = "CliffRed";
                        midRock = string.Empty;
                        cliffBandOffset = 200f;
                        shoreSand = "DesertSand";
                        return;
                    case "Dunes":
                        cliff = "CliffPink";
                        highRock = "DesertSand";
                        midRock = string.Empty;
                        cliffBandOffset = 200f;
                        shoreSand = "DesertSand";
                        return;
                    case "Badlands":
                        cliff = "CliffRed";
                        highRock = "CliffPink";
                        midRock = "CliffPink";
                        cliffBandOffset = 260f;
                        return;
                    case "Mountains":
                        highRock = "SnowRock";
                        peak = "Snow";
                        peakStrength = 1f;
                        return;
                    case "Snow":
                    case "AlpineSnow":
                        cliff = "SnowRock";
                        highRock = "CliffDark";
                        shoreSand = "WetSand";
                        peak = "Snow";
                        peakStrength = 1f;
                        return;
                    case "Ashlands":
                        // Black ground holds; lava is a cliff/high-rock accent only.
                        cliff = "LavaRock";
                        highRock = "LavaGround";
                        midRock = "LavaGround";
                        cliffBandOffset = 320f;
                        shoreSand = "BlackSand";
                        shoreWetSand = "BlackSand";
                        return;
                    default:
                        // Ocean, Shore, Plains, Hills and the CityArea overlay use the default above.
                        return;
                }
            }
        }
    }
}
