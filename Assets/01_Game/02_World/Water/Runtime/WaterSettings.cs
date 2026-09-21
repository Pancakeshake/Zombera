using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Everything <c>WorldWaterSystem</c> needs to generate and present water, snapshotted from the profile.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A plain struct rather than direct profile reads, for three reasons. The system is built once per profile bind
    ///     but queried every frame, and a snapshot removes any chance of reading a ScriptableObject mid-edit. The
    ///     assembly boundary is cleaner: only this type needs to know the profile's shape, so a profile field rename
    ///     touches one file. And it makes the generation code testable without a <c>WorldWaterProfile</c> asset at all,
    ///     which is what the mesh and query tests rely on.
    ///     </para>
    ///     <para>
    ///     Defaults here are the shipped defaults. Every one is a value a caller can override, so tests construct a
    ///     settings struct with <c>new WaterSettings()</c> and change only the fields they care about.
    ///     </para>
    /// </remarks>
    public struct WaterSettings
    {
        // ---- Global ---------------------------------------------------------------------------------------

        /// <summary>Sea surface height in world metres. The ocean's whole surface is this one value.</summary>
        public float SeaLevelWorldY;

        /// <summary>Blocks all generation when false. Used by the reset path and by tests.</summary>
        public bool GenerationEnabled;

        // ---- Ocean ----------------------------------------------------------------------------------------

        /// <summary>Grid cells per side of the ocean ring, if the caller wants to override the session's value.</summary>
        public int OceanRingTiles;

        /// <summary>Chunks the ocean sheet is split into, for frustum culling.</summary>
        public int OceanChunkCount;

        /// <summary>Wind speed driving the ocean's wave set, in kph.</summary>
        public float OceanWindSpeedKph;

        /// <summary>Strength weight applied to the ocean's wave set. Zero flattens the sea.</summary>
        public float OceanWaveWeight;

        /// <summary>Wind direction the ocean waves travel toward, in degrees clockwise from +Z.</summary>
        public float WindDirectionDegrees;

        // ---- Lake -----------------------------------------------------------------------------------------

        /// <summary>Strength weight for lake waves. Lakes are normally much calmer than the sea.</summary>
        public float LakeWaveWeight;

        /// <summary>Wind speed driving lake waves, in kph.</summary>
        public float LakeWindSpeedKph;

        // ---- River ----------------------------------------------------------------------------------------

        public float RiverMinimumFlowSpeedMetersPerSecond;
        public float RiverMaximumFlowSpeedMetersPerSecond;

        /// <summary>
        ///     Ribbon half-width in metres for a generated river. Must equal the half-width the carve fitted the terrain to,
        ///     or the rendered water will not sit on the ground that was dug for it.
        /// </summary>
        public float RiverRenderHalfWidthMeters;

        /// <summary>
        ///     Ribbon half-width for a lake, used when a lake record carries no usable outline.
        /// </summary>
        public float LakeRenderHalfWidthMeters;

        /// <summary>
        ///     Extra width beyond the authored rendered half-width that a river's generated surface extends, in metres.
        /// </summary>
        /// <remarks>
        ///     Kept at or near zero by default. The carve deliberately conceals the ribbon's edge under rising ground, so
        ///     a surface that overhangs the authored width would float above the bank the carve raised to hide it.
        /// </remarks>
        public float RiverSurfaceOverlapMeters;

        /// <summary>
        ///     Longitudinal subdivision count for the RENDERED river ribbon, independent of the carve's subdivision
        ///     count. See <see cref="WorldWaterProfile.RiverRenderSubdivisionCount" /> for why the two are separate.
        /// </summary>
        public int RiverRenderSubdivisionCount;

        // ---- Rendering ------------------------------------------------------------------------------------

        /// <summary>
        ///     Colour the water body SCATTERS in the shallows, blended toward <see cref="DeepColor"/> with depth.
        /// </summary>
        /// <remarks>
        ///     This is the water's own colour, not a tint laid over the bed. The shader adds
        ///     <c>scatter * (1 - exp(-absorption * depth))</c> to the transmitted bed, so deep water is entirely this
        ///     colour and shallow water is mostly the bed. Treating it as a multiplier instead is what once turned the
        ///     open sea black and therefore grey, because no multiplier can add the light the water should scatter.
        /// </remarks>
        public Color ShallowColor;

        /// <summary>Colour the water body scatters once it is deeper than <see cref="DepthTintFadeMeters"/>.</summary>
        public Color DeepColor;

        /// <summary>Depth in metres over which scattering blends from <see cref="ShallowColor"/> to <see cref="DeepColor"/>.</summary>
        public float DepthTintFadeMeters;

        /// <summary>
        ///     Per-channel absorption coefficient over the water column. Higher absorbs faster, so it decides how
        ///     quickly the BED stops showing through and the water's own scattered colour takes over.
        /// </summary>
        /// <remarks>
        ///     THIS CONTROLS THE DEEP-WATER HUE, WHICH IS NOT OBVIOUS. In the single-scattering model the deep water
        ///     settles on <see cref="DeepColor"/>, but only once the bed term has decayed; while any of it survives it
        ///     leaks the bed's own colour in. Measured on the built world, green at 0.10 let 37% of a blown-out white
        ///     terrain bed through at 110 m, and because red absorbs hardest that leak arrived green-dominant - so the
        ///     sea read turquoise no matter what <see cref="DeepColor"/> was set to. Keep blue lowest so depth reads
        ///     blue rather than green.
        /// </remarks>
        public Color Absorption;

        /// <summary>How far scene depth is refracted behind the surface, in metres. Zero disables refraction.</summary>
        public float RefractionStrengthMeters;

        /// <summary>Strength of the Fresnel sky reflection.</summary>
        public float ReflectionStrength;

        /// <summary>Roughness of the reflected sky lookup. Lower is a sharper mirror.</summary>
        public float ReflectionRoughness;

        // ---- Foam -----------------------------------------------------------------------------------------

        public bool FoamEnabled;

        /// <summary>Scales both the generated foam and its appearance.</summary>
        public float FoamStrength;

        /// <summary>How far inland from the waterline shoreline foam reaches, in metres.</summary>
        public float FoamShoreWidthMeters;

        // ---- Volume and underwater ------------------------------------------------------------------------

        /// <summary>Grid cell size for the volume registry's broad phase, in metres.</summary>
        public float VolumeGridCellSizeMeters;

        /// <summary>Underwater fog colour. Usually a darkened, blue-shifted form of the shallow tint.</summary>
        public Color UnderwaterFogColor;

        /// <summary>Underwater fog density per metre.</summary>
        public float UnderwaterFogDensity;

        /// <summary>Vertical distance over which the underwater effect fades in across the waterline, in metres.</summary>
        public float UnderwaterTransitionMeters;

        // ---- Quality --------------------------------------------------------------------------------------

        public WorldWaterQualityTier Quality;

        /// <summary>
        ///     Shipped defaults, matching the profile asset the editor factory writes.
        /// </summary>
        public static WaterSettings Default => new()
        {
            SeaLevelWorldY = 0f,
            GenerationEnabled = true,
            OceanRingTiles = 0,
            OceanChunkCount = WaterOceanRingMeshBuilder.DefaultChunkCount,
            OceanWindSpeedKph = 28f,
            OceanWaveWeight = 1f,
            WindDirectionDegrees = 45f,
            LakeWaveWeight = 0.145f,
            LakeWindSpeedKph = 6f,
            RiverMinimumFlowSpeedMetersPerSecond = 0.75f,
            RiverMaximumFlowSpeedMetersPerSecond = 4f,
            RiverRenderHalfWidthMeters = 40f,
            LakeRenderHalfWidthMeters = 20f,
            RiverSurfaceOverlapMeters = 0f,
            RiverRenderSubdivisionCount = 3,
            ShallowColor = new Color(0.16f, 0.85f, 0.70f, 0.80f),
            DeepColor = new Color(0.01f, 0.13f, 0.30f, 0.96f),
            DepthTintFadeMeters = 45f,
            Absorption = new Color(0.70f, 0.22f, 0.18f, 0f),
            RefractionStrengthMeters = 0.35f,
            ReflectionStrength = 0.32f,
            ReflectionRoughness = 0.08f,
            FoamEnabled = true,
            FoamStrength = 0.35f,
            FoamShoreWidthMeters = 20f,
            VolumeGridCellSizeMeters = 128f,
            UnderwaterFogColor = new Color(0.01f, 0.10f, 0.22f, 1f),
            UnderwaterFogDensity = 0.055f,
            UnderwaterTransitionMeters = 1.2f,
            Quality = WorldWaterQualityTier.Medium
        };

        /// <summary>
        ///     Snapshots a profile into these settings.
        /// </summary>
        /// <remarks>
        ///     Tolerates a null profile by returning <see cref="Default"/>, because the pipeline legitimately runs water
        ///     stages on a session whose profile has not been assigned, and failing there would turn a missing asset into
        ///     a failed build instead of a default-looking ocean.
        /// </remarks>
        public static WaterSettings From(WorldWaterProfile water, HydrologyProfile hydrology)
        {
            var settings = Default;
            if (water == null)
            {
                if (hydrology != null)
                    settings.SeaLevelWorldY = hydrology.SeaLevelWorldY;
                return settings;
            }

            // Hydrology wins on sea level when it has one: the carve and the whole hydrology solve use that value, so a
            // water profile that disagreed would put the rendered surface at a different height than the ground it was
            // fitted to.
            settings.SeaLevelWorldY = hydrology != null ? hydrology.SeaLevelWorldY : water.SeaLevelWorldY;

            settings.OceanWindSpeedKph = water.OceanWindSpeedKph;
            settings.OceanWaveWeight = water.OceanWaveWeight;
            settings.WindDirectionDegrees = water.WindDirectionDegrees;
            settings.LakeWaveWeight = water.LakeWaveWeight;
            settings.LakeWindSpeedKph = water.LakeWindSpeedKph;
            settings.RiverRenderHalfWidthMeters = water.RiverRenderHalfWidthMeters;
            settings.LakeRenderHalfWidthMeters = water.LakeRenderHalfWidthMeters;
            settings.RiverMinimumFlowSpeedMetersPerSecond = water.RiverMinimumFlowSpeedMetersPerSecond;
            settings.RiverMaximumFlowSpeedMetersPerSecond = water.RiverMaximumFlowSpeedMetersPerSecond;
            settings.RiverRenderSubdivisionCount = water.RiverRenderSubdivisionCount;

            settings.FoamEnabled = water.EnableFoam;
            settings.FoamStrength = water.FoamStrength;
            settings.FoamShoreWidthMeters = water.FoamShoreWidthMeters;

            settings.ShallowColor = water.ShallowColor;
            settings.DeepColor = water.DeepColor;
            settings.DepthTintFadeMeters = water.DepthTintFadeMeters;
            settings.Absorption = water.Absorption;
            settings.RefractionStrengthMeters = water.RefractionStrengthMeters;
            settings.ReflectionStrength = water.ReflectionStrength;
            settings.ReflectionRoughness = water.ReflectionRoughness;

            settings.UnderwaterFogColor = water.UnderwaterFogColor;
            settings.UnderwaterFogDensity = water.UnderwaterFogDensity;
            settings.UnderwaterTransitionMeters = water.UnderwaterTransitionMeters;

            settings.Quality = water.Quality;
            settings.OceanChunkCount = water.OceanChunkCount;
            settings.VolumeGridCellSizeMeters = water.VolumeGridCellSizeMeters;
            return settings;
        }

        /// <summary>Wave set for the ocean, derived from this snapshot's wind and weight.</summary>
        public WaterWaveSettings ResolveOceanWaves() =>
            WaterWaveSettings.FromWind(OceanWindSpeedKph, OceanWaveWeight, WindDirectionDegrees);

        /// <summary>
        ///     Wave set for lakes. Lakes share the ocean's wind DIRECTION so a single weather state drives both, but carry
        ///     their own speed and weight, which is what keeps an inland lake calm while the sea is rough.
        /// </summary>
        public WaterWaveSettings ResolveLakeWaves() =>
            WaterWaveSettings.FromWind(LakeWindSpeedKph, LakeWaveWeight, WindDirectionDegrees);

        /// <summary>
        ///     Wave count the quality tier allows. Components beyond the tier's budget are dropped rather than scaled, so a
        ///     lower tier is cheaper on the CPU query as well as on the GPU.
        /// </summary>
        public int ResolveWaveCount() =>
            Quality switch
            {
                WorldWaterQualityTier.Low => 2,
                WorldWaterQualityTier.High => WaterWaveParameters.MaxWaves,
                _ => 3
            };
    }
}
