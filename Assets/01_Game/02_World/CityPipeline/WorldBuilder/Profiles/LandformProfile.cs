using UnityEngine;
using UnityEngine.Serialization;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Noise and thermal-erosion tuning for base landforms.</summary>
    [CreateAssetMenu(
        fileName = "LandformProfile",
        menuName = "Zombera/World/Landform Profile")]
    public sealed class LandformProfile : ScriptableObject
    {
        [Header("Seed Offsets")]
        [SerializeField] private int continentalnessSeedOffset;
        [SerializeField] private int domainWarpSeedOffset = 17;
        [SerializeField] private int hillsSeedOffset = 31;
        [SerializeField] private int mountainSeedOffset = 53;

        [Header("Scales (world meters)")]
        [SerializeField] private float continentalnessScale = 13000f;
        [SerializeField] private float domainWarpScale = 1800f;
        [SerializeField] private float hillsScale = 560f;
        [SerializeField] private float mountainScale = 1100f;

        [Header("Amplitudes (meters)")]
        [SerializeField] private float continentalnessAmplitude = 120f;
        [SerializeField] private float domainWarpAmplitude = 180f;
        [SerializeField] private float hillsAmplitude = 55f;
        [SerializeField] private float mountainAmplitude = 320f;

        [Header("Shape")]
        [SerializeField] private float plainsBias = 0.15f;
        [Tooltip("Share of the hill lowland that becomes plain. 0 (the unauthored default) switches plains off.")]
        [SerializeField, Range(0f, 1f)] private float plainsShare;
        [Tooltip("World width of the plains mask pattern (meters).")]
        [SerializeField] private float plainsScaleMeters = 3000f;
        [Tooltip("Share of the hill relief kept inside a plain; the rest flattens onto the hills' mean height.")]
        [SerializeField, Range(0f, 1f)] private float plainsRelief = 0.15f;
        [Tooltip("Continentalness SmoothStep low gate for mainland mask (lower = more land).")]
        [SerializeField, Range(0.05f, 0.55f)] private float mainlandMaskLo = 0.28f;
        [Tooltip("Continentalness SmoothStep high gate for mainland mask.")]
        [SerializeField, Range(0.2f, 0.85f)] private float mainlandMaskHi = 0.50f;
        [Tooltip("Highs-only soft approach inland of the beach core toward a dry shoulder. Effective width is clamped to Edge Barrier Depth.")]
        [SerializeField] private float coastFalloffWidthMeters = 2400f;
        [SerializeField] private AnimationCurve mountainMaskCurve = AnimationCurve.EaseInOut(0.45f, 0f, 1f, 1f);

        [Header("Edge Barriers")]
        // Toggles first, under the header, then the knobs they gate. The on/off decision is what a reader looks
        // for; the numbers below only apply once the switch is on. Ordering rule lives in AnnotatedProfileEditor.
        [Tooltip("When true, every map edge is ocean coast. When false, each edge rolls Ocean vs Mountains from Ocean Edge Chance.")]
        [SerializeField] private bool forceOceanOnAllEdges;
        [Tooltip(
            "When false (default), Resolve forces at least one ocean edge so hydrology/Crest always have an outlet. " +
            "Set true only for explicit continental / landlocked experiments.")]
        [SerializeField] private bool allowLandlockedMaps;
        [Tooltip(
            "When true, BiomeClassifier hands every allocatable land cell to the quota-aware biome " +
            "region allocator, which guarantees each land biome a contiguous region inside its " +
            "authored land-share range. When false, biomes fall back to per-cell curve suitability.")]
        [FormerlySerializedAs("useMacroBiomeRegions")]
        [SerializeField] private bool useBiomeRegionAllocation = true;
        [Tooltip(
            "When true each biome collapses to a single region (its largest patch), so biomes read as " +
            "solid areas rather than scattered slivers.")]
        [SerializeField] private bool biomeRegionSinglePatchPerBiome = true;
        [Tooltip("Per-edge probability of Ocean when Force Ocean On All Edges is false.")]
        [SerializeField, Range(0f, 1f)] private float oceanEdgeChance = 0.55f;
        [Tooltip("Smallest visible biome patch in km2. Patches below this are absorbed into their neighbour.")]
        [SerializeField, Min(0f)] private float biomeRegionMinPatchKm2 = 0.2f;
        [Tooltip(
            "How strongly region growth prefers shape over habitat fit. Higher values give more solid " +
            "blobs that transition cleanly; 0 falls back to pure habitat competition.")]
        [SerializeField, Range(0f, 3f)] private float biomeRegionCompactnessBias = 1.2f;
        [SerializeField, Min(0.5f)] private float biomeForcedBoostScale = 1.2f;
        [SerializeField] private float edgeBarrierDepthMeters = 2200f;
        [SerializeField] private float edgeBarrierPeakMeters = 220f;
        [SerializeField] private float edgeBarrierFalloffMeters = 350f;
        [SerializeField] private float edgeBarrierNoiseScaleMeters = 1400f;
        [SerializeField] private float edgeBarrierNoiseAmplitudeMeters = 90f;
        [SerializeField] private int edgeBarrierSeedOffset = 89;

        [Header("Ocean Edge Trenches")]
        [SerializeField] private float oceanOffshoreWidthMeters = 160f;
        [SerializeField] private float oceanShoreShelfWidthMeters = 90f;
        [Tooltip("Dry beach face from shelf toe up to the dry shoulder (meters). Target ~50–100 m.")]
        [SerializeField] private float oceanBeachWidthMeters = 80f;
        [Tooltip("Dry-shoulder / hydrology beach band above sea. Hard coast declines from this shoulder to sea (no berm); soft falloff eases taller inland cliffs down to it.")]
        [SerializeField] private float oceanBeachMaxElevationMeters = 7f;
        [SerializeField] private float oceanTrenchDepthMeters = 80f;
        [SerializeField] private float oceanTrenchSteepness = 1.55f;
        [SerializeField] private float oceanTrenchNoiseAmplitudeMeters = 18f;
        [Tooltip("Water depth (m) at the trench/shelf join (outer shelf).")]
        [SerializeField] private float oceanShelfOuterDepthMeters = 8f;
        [Tooltip("Water depth (m) at the shelf/beach join (inner shelf). Must stay underwater.")]
        [SerializeField] private float oceanShelfInnerDepthMeters = 1f;
        [Tooltip("XZ wavelength for deepen-only shelf reef blotches (meters).")]
        [SerializeField] private float oceanShelfReefNoiseScaleMeters = 180f;
        [Tooltip("Max extra deepen (m) at reef-noise peaks on the shelf.")]
        [SerializeField] private float oceanShelfReefNoiseAmplitudeMeters = 6f;
        [Tooltip("Fraction of shelf cells eligible for reef deepen (higher = more blotches).")]
        [SerializeField, Range(0f, 1f)] private float oceanShelfReefCoverage = 0.32f;
        [Tooltip("How far noise can push the shoreline inland from the square map edge (meters).")]
        [SerializeField] private float oceanCoastErosionAmplitudeMeters = 1200f;
        [Tooltip("Along-coast meander wavelength (meters). Shorter = more visible bay/headland variance.")]
        [SerializeField] private float oceanCoastErosionScaleMeters = 3500f;
        [Tooltip(
            "SIGNED shoreline displacement amplitude as a fraction of the ocean-ring width " +
            "(1000 m on the Large tier). Positive and negative both occur, so the coast grows bays " +
            "inland AND peninsulas seaward. 0 restores the legacy one-way erosion path.")]
        [SerializeField, Range(0f, 2f)] private float oceanCoastDisplacementRingFraction = 0.3f;
        [Tooltip(
            "Authored INLAND (positive) shoreline displacement bias as a fraction of the ocean-ring " +
            "width. NOT DRIVING BEHAVIOUR at 0: the coast is deliberately free to wander as far seaward " +
            "as the signed octaves take it, so land area and ocean share are observations, not targets. " +
            "Retained as an authored lever for a future equilibrium pass; any non-zero value shifts the " +
            "whole coast inland by that fraction of the ring width.")]
        [SerializeField, Range(0f, 1f)] private float oceanCoastInlandBiasRingFraction;
        [Tooltip(
            "Per-edge shoreline displacement amplitude multiplier for the LOWEST-character coast a seed can " +
            "roll, as a multiple of the authored displacement. 1 disables the spread. Each ocean edge draws " +
            "its multiplier deterministically from the world seed within [Min, Max], so different worlds get " +
            "different coast personalities: a low draw gives a straight, cliffy coast, a high draw gives a " +
            "deeply embayed one with long peninsulas.")]
        [SerializeField, Range(0.2f, 2f)] private float oceanCoastPerEdgeAmplitudeMin = 0.55f;
        [Tooltip("Per-edge shoreline displacement amplitude multiplier for the HIGHEST-character coast a seed can roll.")]
        [SerializeField, Range(0.2f, 2f)] private float oceanCoastPerEdgeAmplitudeMax = 1.45f;
        [Tooltip(
            "Hard floor on the warped edge distance as a fraction of the ocean-ring width. This clamp " +
            "is what keeps the geometric map edges wet when the displacement pushes inland.")]
        [SerializeField, Range(0f, 0.9f)] private float oceanCoastMinWetMarginRingFraction = 0.25f;
        [Tooltip(
            "Softness of the wet-margin floor, as a fraction of the ocean-ring width. 0 keeps the plain " +
            "Mathf.Max clamp, which maps EVERY displacement value below the floor onto one distance and so " +
            "flattens the shore into a shelf with an abrupt lip where it stops binding. A positive value " +
            "rounds that corner over this distance - the floor still holds, but the shore approaches it " +
            "instead of pinning to it. Authored as a ring fraction so it reads the same on every tier.")]
        [SerializeField, Range(0f, 0.4f)] private float oceanCoastWetMarginSoftnessRingFraction = 0.05f;
        [Tooltip("Coast domain-warp lookback distance as a fraction of the ocean-ring width.")]
        [SerializeField, Range(0f, 2f)] private float oceanCoastDomainWarpRingFraction = 0.5f;
        [Tooltip(
            "Depression applied to the BASE land height toward an ocean map edge, so the raw landmass " +
            "crosses sea level on a noise-driven contour instead of the ocean being forced into a straight " +
            "trench by the coast profile. Without it the raw height is dry land right to the map edge, so " +
            "the coastline can only ever be a rectangle with wobble. Fades out over EdgeBarrierDepthMeters.")]
        [SerializeField, Range(0f, 600f)] private float oceanMarginDepressionMeters = 140f;
        [Tooltip(
            "Authored, edge-locked shoreline undulation, as a fraction of the ocean-ring width. Along each edge " +
            "the shore is displaced by a sinusoid, so every edge is guaranteed coves and headlands. " +
            "WHY THIS EXISTS: articulation is a property of the 1-D slice of noise that happens to lie along an " +
            "edge, and six levers were measured failing to change it (octave weights, per-edge amplitude, margin " +
            "depression, cove flooding) - seed 1's South edge drew the SECOND-highest per-edge amplitude (1.100) " +
            "and still measured the lowest articulation of the four (path-length ratio 1.26, 4 bay/headland " +
            "pairs against 15-26 elsewhere). A sinusoid cannot be flat, so it is the only guaranteed lever. " +
            "0 disables.")]
        // Default 0 for the same reason as oceanCoastPlainMeters above: opt-in, with the shipped value in
        // LandformProfile.asset. A non-zero default also perturbed coastal SHORE classification in fixtures.
        [SerializeField, Range(0f, 0.5f)] private float oceanCoastEdgeUndulationRingFraction;
        [Tooltip(
            "Low coastal plain held free of interior orogens, measured inland from the wet band (offshore + " +
            "shelf), in meters. Interior ranges only ever had to clear the WET band (250 m), and the keep-out " +
            "deliberately excluded the beach band so ranges could rise straight from the shore. Where a range " +
            "does that, the SEA-LEVEL CONTOUR IS THE MOUNTAIN FOOT and no shoreline displacement can cut bays " +
            "into it. Measured on seed 1: the South edge rose 88 m within 150 m and 310 m within 450 m of the " +
            "shore and articulated into 2 bay/headland pairs, against 15-24 m / 41-76 m of rise and 17-28 pairs " +
            "on the other three edges - a perfect ordering of rise against articulation. Coves need low " +
            "coastal land to cut into.")]
        // DEFAULT 0 ON PURPOSE. Any profile built without touching this field - every test fixture does
        // ScriptableObject.CreateInstance<LandformProfile>() and overrides only a few properties - must keep
        // the behaviour it had before this field existed. A non-zero default here silently moved the interior
        // mountains on every fixture profile and broke LandformGeneratorOrogenTests; the SHIPPED value lives
        // in LandformProfile.asset. Same rule for every generation-affecting field added below.
        [SerializeField, Range(0f, 2500f)] private float oceanCoastPlainMeters;
        [Tooltip(
            "How far a coastal COVE floods below sea level (meters); 0 disables. Water intrudes INTO the land " +
            "wherever a cove-scale noise is negative, which is non-monotone in edge distance, so unlike the " +
            "margin depression it can change the sea-level contour's topology. " +
            "MEASURED AND COUNTERPRODUCTIVE - leave at 0. At the only setting that does anything (80 m flood " +
            "band; a 30 m band is inert because raw coastal land sits near 45 m) it pushes the shore ~77 m " +
            "inland and STRAIGHTENS it: shoreline path length fell 23089 m -> 15858 m and bay/headland pairs " +
            "12 -> 7 at 300 m. Drowning a broad noise-selected band rounds the coast off instead of cutting " +
            "bays. Note it also needs HydrologyPadProtection.PruneOrphanedTributaries to build at all.")]
        [SerializeField, Range(0f, 120f)] private float oceanCoveFloodDepthMeters;
        [Tooltip("Lift inland lows to at least sea + this margin so mainland valleys stay dry. 0 disables. Does not raise ocean trench/beach core.")]
        [SerializeField] private float inlandDryFloorMetersAboveSea = 4f;
        [Tooltip("Soft blend distance inland of the ocean coast strip where the dry floor ramps in (meters).")]
        [SerializeField] private float inlandDryFloorBlendMeters = 180f;

        [Header("Islands / Archipelagos")]
        [Tooltip("World-space scale for island/archipelago ridged peaks (meters). Shorter than continentalness.")]
        [SerializeField] private float islandNoiseScaleMeters = 2800f;
        [Tooltip("Secondary archipelago cluster scale (meters).")]
        [SerializeField] private float archipelagoNoiseScaleMeters = 1400f;
        [SerializeField, Range(0.45f, 0.92f)] private float islandPeakThreshold = 0.58f;
        [SerializeField, Range(0.45f, 0.95f)] private float archipelagoPeakThreshold = 0.64f;

        [Header("Interior Relief / Orogen")]
        // Toggles first: Interior Mountains gates every numeric interior-relief knob below it.
        [SerializeField] private bool interiorMountainsEnabled = true;
        [SerializeField] private int interiorMountainRangeCount = 3;
        [SerializeField] private float interiorMountainPeakMeters = 1700f;
        [SerializeField] private float interiorMountainWidthMeters = 4000f;
        [Tooltip(
            "Length of each mountain range along its own axis, in metres. This is the knob that decides whether " +
            "you get RIDGES or PEAKS: a range short relative to the map reads as an isolated massif, a long one " +
            "as a ridge crossing the world. It used to be implicitly the map width - every range ran from ~2-12% " +
            "inside one edge to ~2-12% inside the opposite edge - so three ranges covered most of a 12 km map and " +
            "no combination of the other knob could produce a single peak. 0 means 'span the interior', the old " +
            "behaviour.")]
        [SerializeField] private float interiorMountainLengthMeters = 3500f;
        [SerializeField, Range(0f, 1f)] private float interiorMountainRuggedness = 0.9f;
        [SerializeField] private int interiorMountainSeedOffset = 101;
        [SerializeField] private float interiorRollingScaleMeters = 2200f;
        [SerializeField] private float interiorRollingAmplitudeMeters = 90f;
        [SerializeField] private float interiorReliefInsetMeters = 80f;
        [SerializeField] private float interiorHillsMultiplier = 1.65f;
        [Tooltip("Bump when compose/orogen algebra changes so saves/rebuilds detect algorithm drift.")]
        [SerializeField] private int landformAlgorithmVersion = 11;
        [Tooltip("Residual ridged detail outside orogen cores (meters). Orogen SDF owns primary mountain height.")]
        [SerializeField] private float residualMountainAmplitudeMeters = 45f;
        [Tooltip("Piedmont skirt width beyond range core half-width (meters).")]
        [SerializeField] private float foothillSkirtMeters = 850f;
        [Tooltip("Cross-section power; higher = sharper crests.")]
        [SerializeField, Range(1.2f, 4f)] private float crestSharpness = 3.1f;
        [Tooltip("How deeply saddles cut along-crest height (0–1).")]
        [SerializeField, Range(0.15f, 0.85f)] private float saddleDepth = 0.55f;
        [Tooltip("Lateral warp of orogen mid-control point as a fraction of range length.")]
        [SerializeField, Range(0f, 0.35f)] private float orogenWarpFraction = 0.25f;
        [Tooltip("Structural valley deepen between ridge limbs (meters).")]
        [SerializeField] private float structuralValleyDepthMeters = 28f;
        [Tooltip("Micro FBM/ridged detail amplitude gated by orogen/foothill (meters).")]
        [SerializeField] private float microDetailAmplitudeMeters = 12f;

        [Header("Gameplay Land Budgets")]
        [SerializeField, Range(0.05f, 0.85f)] private float maxOrogenCoverageFraction = 0.4f;
        [SerializeField, Range(0.15f, 0.95f)] private float minLowlandSlope12Fraction = 0.32f;
        [SerializeField, Min(0)] private int minPassCountPerRange = 1;
        [SerializeField] private float highwayPassMaxSlopeDegrees = 8f;
        [SerializeField] private float passCorridorHalfWidthMeters = 120f;

        [Header("City Passes (brief 33 W)")]
        [Tooltip(
            "When enabled, a low-slope pass is carved between every pair of city-linked pads after the pads " +
            "are reserved and before thermal erosion. Offline the profile loader skips field initializers, " +
            "so an all-zero block (an asset that predates these fields) is read as the documented defaults.")]
        [SerializeField] private bool enableCityPasses = true;
        [Tooltip("Design floor grade of a city pass, in degrees. 6 leaves ~2 degrees of margin for erosion.")]
        [SerializeField, Range(1f, 20f)] private float passDesignGradeDegrees = 6f;
        [Tooltip("Half-width of a pass floor, in meters.")]
        [SerializeField, Min(10f)] private float passFloorHalfWidthMeters = 60f;
        [Tooltip("Pass valley wall slope, in degrees. Must stay under the erosion talus angle.")]
        [SerializeField, Range(5f, 40f)] private float passWallSlopeDegrees = 28f;

        [Header("Thermal Erosion")]
        [SerializeField] private int thermalErosionIterations = 28;
        [SerializeField] private float thermalTalusAngleDegrees = 32f;
        [SerializeField] private float thermalTransferFraction = 0.32f;

        [Header("City Pad Grading")]
        // Toggle first: it decides whether the pad-edge relax knob below is read at all.
        [Tooltip("When enabled, runs scoped thermal relax on pad aprons after flatten + highway re-carve.")]
        [SerializeField] private bool cityPadEdgeRelaxEnabled = true;
        [Tooltip("Bump when pad apron/cone algebra changes so fingerprints detect algorithm drift.")]
        [SerializeField] private int cityPadAlgorithmVersion = 11;
        [Tooltip("Meters beyond the arterial ring kept perfectly flat (planning-field freeze core).")]
        [SerializeField, Min(0f)] private float cityPadFlatMarginMeters = 30f;
        [Tooltip("Noisy eroded plateau escarpment width outside the flat core (meters).")]
        [SerializeField, Min(40f)] private float cityPadPlateauSlopeMeters = 180f;
        [SerializeField, Min(1f)] private float cityPadFalloffMinMeters = 160f;
        [SerializeField, Min(1f)] private float cityPadFalloffMaxMeters = 220f;
        [SerializeField, Range(0f, 0.45f)] private float cityPadCornerRadiusFraction = 0.2f;
        [SerializeField, Min(0f)] private float cityPadHydrologyPruneMarginMeters = 16f;
        [Tooltip("Pad escarpment talus angle (degrees). Higher = steeper natural plateau faces.")]
        [SerializeField, Range(1f, 35f)] private float cityPadApproachSlopeDegrees = 18f;
        [Tooltip("Reject sites / hard-cap cones when uncapped continuity at FalloffMax exceeds this.")]
        [SerializeField, Range(5f, 45f)] private float cityPadMaxContinuityDegrees = 25f;
        [Tooltip("Hard cap on adaptive pad-edge talus iterations (0 = uncapped aside from internal max).")]
        [SerializeField, Min(0)] private int cityPadEdgeRelaxMaxIterations = 40;
        [Tooltip("Minimum pad plateau elevation above sea level (coastal reclaim floor).")]
        [SerializeField, Min(0f)] private float cityPadMinClearanceAboveSeaMeters = 2f;
        [Tooltip("Max water depth (m) that pads/sites may reclaim from Ocean/Lake/River.")]
        [SerializeField, Min(0f)] private float cityPadMaxReclaimDepthMeters = 8f;
        [Tooltip("When false, no stage changes ground height for a city pad: pads keep the natural ground.")]
        [SerializeField] private bool cityPadHeightCut = false;
        [Tooltip("Steepest a stamped town street segment may be, in percent.")]
        [SerializeField, Min(0f)] private float cityStampMaxStreetGradePercent = 10f;
        [Tooltip("Blend width (m) from a stamped town's outermost street or lot back to natural ground.")]
        [SerializeField, Min(0f)] private float cityStampApronMeters = 30f;
        [Tooltip("Steepest ground before the town a stamped block may be planned on, in degrees.")]
        [SerializeField, Min(0f)] private float cityStampMaxNaturalSlopeDegrees = 22f;
        [Tooltip("Steepest a stamped footprint's bank may rise or fall, in metres per metre.")]
        [SerializeField, Range(0.05f, 2f)] private float cityFootprintBankSlopeMetersPerMeter = 0.5f;
        [Tooltip("Furthest a stamped footprint's bank may reach from the footprint, in metres.")]
        [SerializeField, Min(1f)] private float cityFootprintBankMaxMeters = 12f;

        public int ContinentalnessSeedOffset => continentalnessSeedOffset;
        public int DomainWarpSeedOffset => domainWarpSeedOffset;
        public int HillsSeedOffset => hillsSeedOffset;
        public int MountainSeedOffset => mountainSeedOffset;

        public float ContinentalnessScale => continentalnessScale;
        public float DomainWarpScale => domainWarpScale;
        public float HillsScale => hillsScale;
        public float MountainScale => mountainScale;

        public float MainlandMaskLo => Mathf.Min(mainlandMaskLo, mainlandMaskHi - 0.02f);
        public float MainlandMaskHi => Mathf.Max(mainlandMaskHi, mainlandMaskLo + 0.02f);

        public float ContinentalnessAmplitude => continentalnessAmplitude;
        public float DomainWarpAmplitude => domainWarpAmplitude;
        public float HillsAmplitude => hillsAmplitude;
        public float MountainAmplitude => mountainAmplitude;

        public float PlainsBias => plainsBias;
        public float PlainsShare => Mathf.Clamp01(plainsShare);
        public float PlainsScaleMeters => plainsScaleMeters > 0f ? plainsScaleMeters : 3000f;
        public float PlainsRelief => Mathf.Clamp01(plainsRelief);
        public float CoastFalloffWidthMeters => coastFalloffWidthMeters;
        public AnimationCurve MountainMaskCurve => mountainMaskCurve;

        public bool ForceOceanOnAllEdges => forceOceanOnAllEdges;
        public float OceanEdgeChance => oceanEdgeChance;
        public bool AllowLandlockedMaps => allowLandlockedMaps;
        public bool UseBiomeRegionAllocation => useBiomeRegionAllocation;
        public float BiomeRegionMinPatchKm2 => Mathf.Max(0f, biomeRegionMinPatchKm2);
        public float BiomeRegionCompactnessBias => Mathf.Clamp(biomeRegionCompactnessBias, 0f, 3f);
        public bool BiomeRegionSinglePatchPerBiome => biomeRegionSinglePatchPerBiome;
        public float BiomeForcedBoostScale => biomeForcedBoostScale;

        public float EdgeBarrierDepthMeters => edgeBarrierDepthMeters;
        public float EdgeBarrierPeakMeters => edgeBarrierPeakMeters;
        public float EdgeBarrierFalloffMeters => edgeBarrierFalloffMeters;
        public float EdgeBarrierNoiseScaleMeters => edgeBarrierNoiseScaleMeters;
        public float EdgeBarrierNoiseAmplitudeMeters => edgeBarrierNoiseAmplitudeMeters;
        public int EdgeBarrierSeedOffset => edgeBarrierSeedOffset;

        public float OceanOffshoreWidthMeters => oceanOffshoreWidthMeters;
        public float OceanShoreShelfWidthMeters => oceanShoreShelfWidthMeters;
        public float OceanBeachWidthMeters => oceanBeachWidthMeters;
        public float OceanCoastStripWidthMeters =>
            oceanOffshoreWidthMeters + oceanShoreShelfWidthMeters + oceanBeachWidthMeters;
        public float OceanBeachMaxElevationMeters => oceanBeachMaxElevationMeters;
        public float OceanTrenchDepthMeters => oceanTrenchDepthMeters;
        public float OceanTrenchSteepness => oceanTrenchSteepness;
        public float OceanTrenchNoiseAmplitudeMeters => oceanTrenchNoiseAmplitudeMeters;
        public float OceanShelfOuterDepthMeters => Mathf.Max(0.5f, oceanShelfOuterDepthMeters);
        public float OceanShelfInnerDepthMeters =>
            Mathf.Clamp(oceanShelfInnerDepthMeters, 0.25f, OceanShelfOuterDepthMeters);
        public float OceanShelfReefNoiseScaleMeters => Mathf.Max(1f, oceanShelfReefNoiseScaleMeters);
        public float OceanShelfReefNoiseAmplitudeMeters => Mathf.Max(0f, oceanShelfReefNoiseAmplitudeMeters);
        public float OceanShelfReefCoverage => Mathf.Clamp01(oceanShelfReefCoverage);
        public float OceanCoastErosionAmplitudeMeters => oceanCoastErosionAmplitudeMeters;
        public float OceanCoastErosionScaleMeters => oceanCoastErosionScaleMeters;
        public float OceanCoastDisplacementRingFraction =>
            Mathf.Clamp(oceanCoastDisplacementRingFraction, 0f, 2f);
        public float OceanCoastInlandBiasRingFraction =>
            Mathf.Clamp(oceanCoastInlandBiasRingFraction, 0f, 1f);
        public float OceanCoastPerEdgeAmplitudeMin =>
            Mathf.Clamp(oceanCoastPerEdgeAmplitudeMin, 0.2f, 2f);
        public float OceanCoastPerEdgeAmplitudeMax =>
            Mathf.Clamp(oceanCoastPerEdgeAmplitudeMax, 0.2f, 2f);
        public float OceanCoastMinWetMarginRingFraction =>
            Mathf.Clamp(oceanCoastMinWetMarginRingFraction, 0f, 0.9f);
        public float OceanCoastWetMarginSoftnessRingFraction =>
            Mathf.Clamp(oceanCoastWetMarginSoftnessRingFraction, 0f, 0.4f);
        public float OceanMarginDepressionMeters => Mathf.Clamp(oceanMarginDepressionMeters, 0f, 600f);
        public float OceanCoveFloodDepthMeters => Mathf.Clamp(oceanCoveFloodDepthMeters, 0f, 120f);
        public float OceanCoastEdgeUndulationRingFraction =>
            Mathf.Clamp(oceanCoastEdgeUndulationRingFraction, 0f, 0.5f);
        public float OceanCoastPlainMeters => Mathf.Clamp(oceanCoastPlainMeters, 0f, 2500f);
        public float OceanCoastDomainWarpRingFraction =>
            Mathf.Clamp(oceanCoastDomainWarpRingFraction, 0f, 2f);
        public float InlandDryFloorMetersAboveSea => inlandDryFloorMetersAboveSea;
        public float InlandDryFloorBlendMeters => inlandDryFloorBlendMeters;

        public float IslandNoiseScaleMeters => Mathf.Max(200f, islandNoiseScaleMeters);
        public float ArchipelagoNoiseScaleMeters => Mathf.Max(100f, archipelagoNoiseScaleMeters);
        public float IslandPeakThreshold => Mathf.Clamp(islandPeakThreshold, 0.45f, 0.92f);
        public float ArchipelagoPeakThreshold => Mathf.Clamp(archipelagoPeakThreshold, 0.45f, 0.95f);

        public bool InteriorMountainsEnabled => interiorMountainsEnabled;
        public int InteriorMountainRangeCount => interiorMountainRangeCount;
        public float InteriorMountainPeakMeters => interiorMountainPeakMeters;
        public float InteriorMountainWidthMeters => interiorMountainWidthMeters;

        /// <summary>
        ///     Range length along its own axis; 0 spans the interior (the pre-existing map-wide behaviour).
        /// </summary>
        public float InteriorMountainLengthMeters => interiorMountainLengthMeters;
        public float InteriorMountainRuggedness => interiorMountainRuggedness;
        public int InteriorMountainSeedOffset => interiorMountainSeedOffset;
        public float InteriorRollingScaleMeters => interiorRollingScaleMeters;
        public float InteriorRollingAmplitudeMeters => interiorRollingAmplitudeMeters;
        public float InteriorReliefInsetMeters => interiorReliefInsetMeters;
        public float InteriorHillsMultiplier => interiorHillsMultiplier;
        public int LandformAlgorithmVersion => landformAlgorithmVersion;
        public float ResidualMountainAmplitudeMeters => residualMountainAmplitudeMeters;
        public float FoothillSkirtMeters => foothillSkirtMeters;
        public float CrestSharpness => crestSharpness;
        public float SaddleDepth => saddleDepth;
        public float OrogenWarpFraction => orogenWarpFraction;
        public float StructuralValleyDepthMeters => structuralValleyDepthMeters;
        public float MicroDetailAmplitudeMeters => microDetailAmplitudeMeters;
        public float MaxOrogenCoverageFraction => maxOrogenCoverageFraction;
        public float MinLowlandSlope12Fraction => minLowlandSlope12Fraction;
        public int MinPassCountPerRange => minPassCountPerRange;
        public float HighwayPassMaxSlopeDegrees => highwayPassMaxSlopeDegrees;
        public float PassCorridorHalfWidthMeters => passCorridorHalfWidthMeters;

        /// <summary>
        ///     True when the pass block was never authored (all three numerics zero, i.e. an asset older than
        ///     these fields), which the offline loader produces through GetUninitializedObject. Read as the
        ///     documented defaults so the code default reproduces the W variant.
        /// </summary>
        private bool PassSettingsAuthored =>
            passDesignGradeDegrees > 0f || passFloorHalfWidthMeters > 0f || passWallSlopeDegrees > 0f;

        public bool EnableCityPasses => enableCityPasses || !PassSettingsAuthored;
        public float PassDesignGradeDegrees => passDesignGradeDegrees > 0f ? passDesignGradeDegrees : 6f;
        public float PassFloorHalfWidthMeters => passFloorHalfWidthMeters > 0f ? passFloorHalfWidthMeters : 60f;
        public float PassWallSlopeDegrees => passWallSlopeDegrees > 0f ? passWallSlopeDegrees : 28f;

        public int ThermalErosionIterations => thermalErosionIterations;
        public float ThermalTalusAngleDegrees => thermalTalusAngleDegrees;
        public float ThermalTransferFraction => thermalTransferFraction;

        public int CityPadAlgorithmVersion => cityPadAlgorithmVersion;
        public float CityPadFlatMarginMeters => cityPadFlatMarginMeters;
        public float CityPadPlateauSlopeMeters => Mathf.Max(40f, cityPadPlateauSlopeMeters);
        public float CityPadFalloffMinMeters => cityPadFalloffMinMeters;
        public float CityPadFalloffMaxMeters => Mathf.Max(cityPadFalloffMinMeters, cityPadFalloffMaxMeters);
        public float CityPadCornerRadiusFraction => cityPadCornerRadiusFraction;
        public float CityPadHydrologyPruneMarginMeters => cityPadHydrologyPruneMarginMeters;
        public float CityPadApproachSlopeDegrees => cityPadApproachSlopeDegrees;
        public float CityPadMaxContinuityDegrees => cityPadMaxContinuityDegrees;
        public bool CityPadEdgeRelaxEnabled => cityPadEdgeRelaxEnabled;
        public int CityPadEdgeRelaxMaxIterations => cityPadEdgeRelaxMaxIterations;
        public float CityPadMinClearanceAboveSeaMeters => cityPadMinClearanceAboveSeaMeters;
        public float CityPadMaxReclaimDepthMeters => cityPadMaxReclaimDepthMeters;
        public bool CityPadHeightCut => cityPadHeightCut;
        public float CityStampMaxStreetGradePercent => cityStampMaxStreetGradePercent;
        public float CityStampApronMeters => cityStampApronMeters;
        public float CityStampMaxNaturalSlopeDegrees => cityStampMaxNaturalSlopeDegrees;
        // The offline loader skips field initializers, so 0 means an unauthored asset: read the defaults.
        public float CityFootprintBankSlopeMetersPerMeter =>
            cityFootprintBankSlopeMetersPerMeter > 0f ? cityFootprintBankSlopeMetersPerMeter : 0.5f;
        public float CityFootprintBankMaxMeters =>
            cityFootprintBankMaxMeters > 0f ? cityFootprintBankMaxMeters : 12f;
    }
}
