using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    [Serializable]
    public sealed class WorldBiomeSurfaceWeight
    {
        public string SurfaceSemantic = "GrassGreen";
        [Range(0f, 1f)] public float Weight = 1f;
    }

    [Serializable]
    public sealed class WorldBiomeRecord
    {
        public string StableId = "Plains";
        public AnimationCurve TemperatureCurve = AnimationCurve.Linear(0f, 1f, 1f, 1f);
        public AnimationCurve MoistureCurve = AnimationCurve.Linear(0f, 1f, 1f, 1f);
        public AnimationCurve ElevationCurve = AnimationCurve.Linear(0f, 1f, 1f, 1f);
        public AnimationCurve SlopeCurve = AnimationCurve.Linear(0f, 1f, 1f, 0.2f);
        [Min(0f)] public float Priority = 1f;
        [Range(0f, 1f)] public float BuildabilityMultiplier = 1f;
        [Min(0.01f)] public float RoadCostMultiplier = 1f;
        public List<WorldBiomeSurfaceWeight> SurfaceWeights = new();
        public bool IsCityAreaOverlay;

        /// <summary>
        /// Authored floor for this biome's share of allocatable land, in percent. The region
        /// allocator guarantees at least this much contiguous land so the biome is always visible.
        /// Coast-driven biomes (Ocean, Shore) and the CityArea overlay leave this at zero.
        /// </summary>
        [Tooltip("Minimum share of allocatable land this biome must receive (percent). " +
                 "Leave 0 for coast-driven biomes and the CityArea overlay.")]
        [Range(0f, 100f)] public float MinLandSharePercent;

        /// <summary>Authored ceiling for this biome's share of allocatable land, in percent.</summary>
        [Tooltip("Maximum share of allocatable land this biome may receive (percent).")]
        [Range(0f, 100f)] public float MaxLandSharePercent;

        /// <summary>
        /// Surface semantic used on steep faces inside this biome. Replaces the shared rock ladder,
        /// so Desert gets yellow/red canyon rock instead of dark alpine rock.
        /// </summary>
        [Tooltip("Surface painted on steep faces in this biome (e.g. CliffDark, CliffRed, CliffPink, LavaRock).")]
        public string CliffSemantic = "CliffDark";

        /// <summary>Surface used for high, less steep ground. Blank reuses <see cref="CliffSemantic"/>.</summary>
        [Tooltip("Surface painted on high, less steep ground. Leave blank to reuse Cliff Surface.")]
        public string HighRockSemantic = string.Empty;

        /// <summary>Summit cap surface. Blank means this biome never caps its peaks.</summary>
        [Tooltip("Summit cap surface (e.g. Snow). Leave blank so this biome never caps with snow.")]
        public string PeakSemantic = string.Empty;

        /// <summary>
        /// Warm-rock accent for mid elevations. Blank disables the accent, which is what a biome
        /// whose own cliff already uses that surface wants.
        /// </summary>
        [Tooltip("Mid-elevation warm-rock accent (e.g. CliffPink). Leave blank to skip the accent.")]
        public string MidRockSemantic = "CliffPink";

        /// <summary>
        /// Raises where this biome's cliff rock starts, in metres above the shared rock band.
        /// A biome whose normal ground is itself dry rock or sand (Scrubland) uses this so its
        /// authored ground survives lower down and the rock only takes over on real high ground
        /// and steep faces.
        /// </summary>
        [Tooltip("Metres added to the shared rock-band start/full elevations for this biome.")]
        [Min(0f)] public float CliffBandOffsetMeters;

        /// <summary>How strongly the summit cap takes hold; 0 disables it entirely.</summary>
        [Tooltip("Summit cap strength multiplier. 0 disables the cap even when a cap surface is set.")]
        [Range(0f, 1f)] public float PeakCapStrength;

        /// <summary>Dry beach sand this biome lays down when it meets the sea.</summary>
        [Tooltip("Beach sand painted on this biome's coastline (e.g. DesertSand for Scrubland).")]
        public string ShoreSandSemantic = "Sand";

        /// <summary>Waterline sand this biome lays down where the beach meets the water.</summary>
        [Tooltip("Waterline sand painted on this biome's coastline.")]
        public string ShoreWetSandSemantic = "WetSand";

        /// <summary>
        /// Resolved high-rock semantic: the authored value, or the cliff semantic when left blank.
        /// </summary>
        public string ResolvedHighRockSemantic =>
            string.IsNullOrEmpty(HighRockSemantic) ? CliffSemantic : HighRockSemantic;

        /// <summary>True when this biome may cap its summits with <see cref="PeakSemantic"/>.</summary>
        public bool HasPeakCap =>
            PeakCapStrength > 0f && !string.IsNullOrEmpty(PeakSemantic);

        /// <summary>True when the record takes part in quota-based land allocation.</summary>
        public bool IsAllocatedLandBiome =>
            !IsCityAreaOverlay &&
            !string.Equals(StableId, WorldBiomeIds.Ocean, StringComparison.Ordinal) &&
            !string.Equals(StableId, WorldBiomeIds.Shore, StringComparison.Ordinal);
    }

    /// <summary>
    /// Stable identifiers shared by the palette, classifier, and painter.
    ///
    /// These eight are the primary biomes. Every other environment the world needs — snow, swamp,
    /// taiga, dunes, badlands, ashland, desert, savanna, alpine — is a band or an accent *inside*
    /// one of them, expressed through the owning biome's elevation response and surface weights,
    /// and must never return to this list as an independent region.
    /// </summary>
    public static class WorldBiomeIds
    {
        // Coastal water and the coast itself.
        public const string Ocean = "Ocean";
        public const string Shore = "Shore";

        // Land: farmland, rolling countryside, wilderness, wetlands, barrier, dry interior.
        public const string Plains = "Plains";
        public const string Hills = "Hills";
        public const string Forest = "Forest";
        public const string Wetland = "Wetland";
        public const string Mountains = "Mountains";
        public const string Scrubland = "Scrubland";

        // Palette-only overlay: never dominant, never allocated a land share.
        public const string CityArea = "CityArea";

        /// <summary>Every primary biome that takes part in land-share allocation.</summary>
        public static readonly string[] AllocatableLand =
        {
            Plains, Hills, Forest, Wetland, Mountains, Scrubland
        };

        /// <summary>Every primary biome identifier, in palette order, including the overlay.</summary>
        public static readonly string[] All =
        {
            Ocean, Shore, Plains, Hills, Forest, Wetland, Mountains, Scrubland, CityArea
        };
    }

    /// <summary>
    /// Terrain surface semantic names referenced from more than one place. The authoritative
    /// name→layer-index table is <see cref="WorldSurfacePalette"/>; these are just the spellings,
    /// kept here so the palette defaults and the painter cannot drift apart.
    /// </summary>
    public static class WorldSurfaceSemantics
    {
        public const string Snow = "Snow";
    }

    /// <summary>Biome classification rules and natural surface weight tables.</summary>
    [CreateAssetMenu(
        fileName = "WorldBiomePalette",
        menuName = "Zombera/World/World Biome Palette")]
    public sealed partial class WorldBiomePalette : ScriptableObject
    {
        [SerializeField] private List<WorldBiomeRecord> biomes = new();

        /// <summary>
        ///     Width of the coast band the classifier treats as "shore", in metres either side of the
        ///     real ocean contour. This is a paint band, not a carving number: it used to be read
        ///     from <see cref="HydrologyProfile.ShoreBlendWidthMeters"/>, which conflated the two.
        /// </summary>
        [Tooltip("Metres either side of the ocean contour treated as the shore band, for biome classification.")]
        [Min(1f)]
        [SerializeField] private float oceanCoastBandWidthMeters = 18f;

        public IReadOnlyList<WorldBiomeRecord> Biomes => biomes;

        public float OceanCoastBandWidthMeters => Mathf.Max(1f, oceanCoastBandWidthMeters);

        public bool TryGetBiome(string stableId, out WorldBiomeRecord record)
        {
            record = null;
            if (string.IsNullOrEmpty(stableId) || biomes == null) return false;

            for (var i = 0; i < biomes.Count; i++)
            {
                var candidate = biomes[i];
                if (candidate == null || candidate.StableId != stableId) continue;
                record = candidate;
                return true;
            }

            return false;
        }
    }
}
