using UnityEngine;
using UnityEngine.Serialization;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Owned ocean, lake and river settings for WorldBuilder water generation and presentation.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Sections mirror the owned system's responsibilities: <b>Ocean</b>, <b>Lake</b>, <b>River</b>,
    ///     <b>Carve</b>, <b>Rendering</b>, <b>Foam</b>, <b>Volume</b>, <b>Underwater</b> and <b>Quality</b>. There is no
    ///     longer any reference to a third-party water backend, its prefabs, its spectra, or its depth cache.
    ///     </para>
    ///     <para>
    ///     THE CARVE FIELDS ARE STILL LOAD-BEARING and are grouped under <b>Carve</b>. <c>CarveWaterFeaturesStage</c>
    ///     derives its option set from them and hard-fails the build when the carved field cannot support the ribbon
    ///     that will be rendered, so they are authored water geometry rather than presentation and must not be removed
    ///     alongside a backend. <c>InlandWaterFootprintOptions.FromWater</c> and
    ///     <c>WaterRibbonValidationSettings.FromWater</c> are their consumers.
    ///     </para>
    ///     <para>
    ///     Renamed fields carry <see cref="FormerlySerializedAsAttribute"/> so an existing profile asset keeps the
    ///     values somebody actually tuned. Fields whose meaning genuinely changed are NEW rather than reusing an old
    ///     name, so a stale value cannot silently survive as a wrong one.
    ///     </para>
    /// </remarks>
    [CreateAssetMenu(
        fileName = "WorldWaterProfile",
        menuName = "Zombera/World/World Water Profile")]
    public sealed class WorldWaterProfile : ScriptableObject
    {
        // =====================================================================================================
        // Global
        // =====================================================================================================

        [Header("Global")]
        [SerializeField]
        [Tooltip("Sea surface height in world metres. The hydrology profile's own sea level wins when it has one.")]
        private float seaLevelWorldY;

        // =====================================================================================================
        // Ocean
        // =====================================================================================================

        [Header("Ocean")]
        [SerializeField, Min(0f)]
        [Tooltip("Wind speed driving the ocean's generated wave set, in kph. Zero flattens the open sea.")]
        [FormerlySerializedAs("outerWindSpeedKph")]
        private float oceanWindSpeedKph = 28f;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("Strength weight applied to the ocean's wave set on top of the wind speed.")]
        [FormerlySerializedAs("outerWaveWeight")]
        private float oceanWaveWeight = 1f;

        [SerializeField, Range(0f, 360f)]
        [Tooltip("Direction the wind blows TOWARD, in degrees clockwise from +Z. Drives ocean and lake waves together.")]
        private float windDirectionDegrees = 45f;

        [SerializeField, Range(1, 64)]
        [Tooltip(
            "Chunks the ocean ring is split into. Each chunk has its own bounds, so this is what lets frustum culling " +
            "drop the ocean behind the camera. One chunk means the whole ocean is always submitted.")]
        private int oceanChunkCount = 16;

        // =====================================================================================================
        // Lake
        // =====================================================================================================

        [Header("Lake")]
        [SerializeField, Min(0f)]
        [Tooltip("Wind speed driving lake waves, in kph. Lakes normally sit far calmer than the open sea.")]
        [FormerlySerializedAs("coastalWindSpeedKph")]
        private float lakeWindSpeedKph = 8f;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("Strength weight for lake waves. This is what keeps an inland lake calm while the sea is rough.")]
        [FormerlySerializedAs("pointWaveWeight")]
        private float lakeWaveWeight = 0.145f;

        [SerializeField, Min(1f)]
        [Tooltip(
            "Half-width in metres of the water surface generated for a lake, used when a lake record carries no usable " +
            "outline and the body has to fall back to a uniform ribbon.")]
        [FormerlySerializedAs("lakeSplineRadius")]
        private float lakeRenderHalfWidthMeters = 20f;

        // =====================================================================================================
        // River
        // =====================================================================================================

        [Header("River")]
        [SerializeField, Min(1f)]
        [Tooltip(
            "Half-width in metres of a generated river's water surface. This is a WIDTH, not a height: the ribbon's " +
            "surface Y follows the reach's own gradient, so this only sets how far it reaches sideways. It must agree " +
            "with the half-width the carve fitted the terrain to, or the water will overhang its own bank.")]
        [FormerlySerializedAs("riverSplineRadius")]
        private float riverRenderHalfWidthMeters = 40f;

        [SerializeField, Min(0f)]
        [Tooltip("Minimum downstream flow speed assigned to river controls, in metres per second.")]
        private float riverMinimumFlowSpeedMetersPerSecond = 0.75f;

        [SerializeField, Min(0f)]
        [Tooltip("Maximum downstream flow speed assigned to river controls, in metres per second.")]
        private float riverMaximumFlowSpeedMetersPerSecond = 4f;

        [SerializeField, Range(0, WaterRibbonSampler.MaxSubdivisions)]
        [Tooltip(
            "Longitudinal subdivision count for the RENDERED river ribbon. The ribbon is sampled every " +
            "16 / 2^(subdivisions + 1) metres along the course, so 0 is 8 m, 1 is 4 m, 2 is 2 m and 3 is 1 m. " +
            "PRESENTATION ONLY, and deliberately separate from the carve's own subdivision count: the carve samples " +
            "the same curve coarsely because every sample it validates costs, while the render needs it sampled " +
            "finely because every sample it does NOT take is a straight facet you can see. One value used to drive " +
            "both, pinned at 1 - a 4 m step on a 40 m wide river - which is why a river reads as a chain of " +
            "overlapping straight segments instead of one smooth curve.")]
        private int riverRenderSubdivisionCount = 3;

        // =====================================================================================================
        // Carve - consumed by CarveWaterFeaturesStage, not by presentation. Do not remove with a backend.
        // =====================================================================================================

        [Header("Carve")]
        [SerializeField, Min(0f)]
        [Tooltip("Maximum bank-height deviation accepted when validating a water footprint (metres).")]
        private float bankHeightTolerance = 0.25f;

        [SerializeField, Min(0f)]
        [Tooltip("Maximum allowed footprint-edge fitting error (metres).")]
        private float maximumEdgeError = 8f;

        [SerializeField, Min(0f)]
        [Tooltip("Minimum vertical clearance maintained between the water surface and carved bed (metres).")]
        private float minimumBedClearance = 0.5f;

        [SerializeField, Min(0)]
        [Tooltip("Maximum number of footprint repair passes.")]
        private int repairPassLimit = 2;

        [SerializeField, Min(0f)]
        [Tooltip(
            "Minimum spacing between generated footprint controls (metres). THIS IS THE CARVE COST KNOB: each control " +
            "is a cross-section the carver evaluates, and the footprint is rebuilt on every pass of the repair loop.")]
        private float minPointSpacing = 300f;

        [SerializeField, Min(0f)]
        [Tooltip(
            "Maximum spacing between generated footprint controls (metres). Long spans are subdivided straight back " +
            "down to this, so it is a hard cap on how sparse the plan may get.")]
        private float maxPointSpacing = 500f;

        // =====================================================================================================
        // Rendering
        // =====================================================================================================

        [Header("Rendering")]
        [SerializeField]
        [Tooltip("Water tint where the body is shallow, blended toward the deep colour with depth.")]
        private Color shallowColor = new(0.23f, 0.55f, 0.58f, 0.72f);

        [SerializeField]
        [Tooltip("Water tint where the body is deep.")]
        private Color deepColor = new(0.02f, 0.13f, 0.20f, 0.92f);

        [SerializeField, Min(0.1f)]
        [Tooltip("Depth in metres at which the tint has fully reached the deep colour.")]
        private float depthTintFadeMeters = 26f;

        [SerializeField]
        [Tooltip(
            "Per-channel absorption coefficient. Higher absorbs that channel faster, so open water darkens and shifts " +
            "colour with distance. The alpha channel is unused.")]
        private Color absorption = new(0.35f, 0.09f, 0.06f, 0f);

        [SerializeField, Min(0f)]
        [Tooltip("How far scene depth behind the surface is refracted, in metres. Zero disables refraction.")]
        private float refractionStrengthMeters = 0.35f;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("Strength of the Fresnel sky reflection.")]
        private float reflectionStrength = 0.85f;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("Roughness of the reflected sky lookup. Lower is a sharper, mirror-like reflection.")]
        private float reflectionRoughness = 0.08f;

        // =====================================================================================================
        // Foam
        // =====================================================================================================

        [Header("Foam")]
        [SerializeField]
        [Tooltip("Toggle first: the two foam knobs below are read only while this is on.")]
        private bool enableFoam = true;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("Scales both the generated foam and its appearance (0 = none, 1 = heavy).")]
        private float foamStrength = 0.35f;

        [SerializeField, Min(0f)]
        [Tooltip("How far inland from the waterline shoreline foam reaches, in metres.")]
        private float foamShoreWidthMeters = 20f;

        // =====================================================================================================
        // Volume
        // =====================================================================================================

        [Header("Volume")]
        [SerializeField, Min(8f)]
        [Tooltip(
            "Grid cell size for the water volume registry's broad phase, in metres. Smaller cells mean fewer bodies " +
            "tested per query but more cells to index; the default suits a kilometre-scale tile.")]
        private float volumeGridCellSizeMeters = 128f;

        // =====================================================================================================
        // Underwater
        // =====================================================================================================

        [Header("Underwater")]
        [SerializeField]
        [Tooltip("Underwater fog colour. Usually a darkened, blue-shifted form of the shallow tint.")]
        private Color underwaterFogColor = new(0.03f, 0.16f, 0.22f, 1f);

        [SerializeField, Min(0f)]
        [Tooltip("Underwater fog density per metre.")]
        private float underwaterFogDensity = 0.055f;

        [SerializeField, Min(0f)]
        [Tooltip("Vertical distance over which the underwater effect fades in across the waterline, in metres.")]
        private float underwaterTransitionMeters = 1.2f;

        // =====================================================================================================
        // Quality
        // =====================================================================================================

        [Header("Quality")]
        [SerializeField]
        [Tooltip(
            "Presentation tier. Runtime water generation is identical at every tier - only the drawn wave count and " +
            "shading cost change, so a query answer never depends on a graphics setting.")]
        private WorldWaterQualityTier quality = WorldWaterQualityTier.Medium;

        // =====================================================================================================
        // Accessors
        // =====================================================================================================

        public float SeaLevelWorldY => seaLevelWorldY;

        public float OceanWindSpeedKph => oceanWindSpeedKph;
        public float OceanWaveWeight => oceanWaveWeight;
        public float WindDirectionDegrees => windDirectionDegrees;
        public int OceanChunkCount => oceanChunkCount;

        public float LakeWindSpeedKph => lakeWindSpeedKph;
        public float LakeWaveWeight => lakeWaveWeight;
        public float LakeRenderHalfWidthMeters => lakeRenderHalfWidthMeters;

        public float RiverRenderHalfWidthMeters => riverRenderHalfWidthMeters;

        /// <summary>
        ///     Longitudinal subdivision count for the rendered river ribbon. See the field's own remark for why this is
        ///     a render knob rather than the carve's.
        /// </summary>
        public int RiverRenderSubdivisionCount =>
            Mathf.Clamp(riverRenderSubdivisionCount, 0, WaterRibbonSampler.MaxSubdivisions);
        public float RiverMinimumFlowSpeedMetersPerSecond => riverMinimumFlowSpeedMetersPerSecond;
        public float RiverMaximumFlowSpeedMetersPerSecond => riverMaximumFlowSpeedMetersPerSecond;

        public float BankHeightTolerance => bankHeightTolerance;
        public float MaximumEdgeError => maximumEdgeError;
        public float MinimumBedClearance => minimumBedClearance;
        public int RepairPassLimit => repairPassLimit;
        public float MinPointSpacing => minPointSpacing;
        public float MaxPointSpacing => maxPointSpacing;

        public Color ShallowColor => shallowColor;
        public Color DeepColor => deepColor;
        public float DepthTintFadeMeters => depthTintFadeMeters;
        public Color Absorption => absorption;
        public float RefractionStrengthMeters => refractionStrengthMeters;
        public float ReflectionStrength => reflectionStrength;
        public float ReflectionRoughness => reflectionRoughness;

        public bool EnableFoam => enableFoam;
        public float FoamStrength => foamStrength;
        public float FoamShoreWidthMeters => foamShoreWidthMeters;

        public float VolumeGridCellSizeMeters => volumeGridCellSizeMeters;

        public Color UnderwaterFogColor => underwaterFogColor;
        public float UnderwaterFogDensity => underwaterFogDensity;
        public float UnderwaterTransitionMeters => underwaterTransitionMeters;

        public WorldWaterQualityTier Quality => quality;

        /// <summary>Carve/fit/repair options derived from this profile.</summary>
        public InlandWaterFootprintOptions FootprintOptions => InlandWaterFootprintOptions.FromWater(this);

        /// <summary>Ribbon sampling settings derived from this profile, for carve-time validation.</summary>
        public WaterRibbonValidationSettings RibbonSettings => WaterRibbonValidationSettings.FromWater(this);
    }
}
