using UnityEngine;
using UnityEngine.Serialization;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Hydrology planning, carving, and water-crossing gate thresholds.</summary>
    [CreateAssetMenu(
        fileName = "HydrologyProfile",
        menuName = "Zombera/World/Hydrology Profile")]
    public sealed class HydrologyProfile : ScriptableObject
    {
        [Header("Planning")]
        [FieldNote("Raises Ocean Sea Level: Default 0", confirmed: true)]
        [Tooltip("Raises Ocean Sea Level: Default 0")]
        [SerializeField] private float seaLevelWorldY;

        [FieldNote(
            "Sharpens every carve. Lowering it increases quality but also time. " +
            "Recommended around 10 for a 11000ms carve run.",
            confirmed: true)]
        [Tooltip(
            "Planning raster cell size in metres. This is the resolution of the landform field AND of the " +
            "hydrology grid built from it: 16 m gives a 750x750 field over a 12 km map. Lowering it sharpens " +
            "every carve, at quadratically more memory and time. Changing it invalidates the whole terrain grid, " +
            "so it needs a full rebuild rather than a live re-run.")]
        [SerializeField] private float cellSizeMeters = 16f;
        [FieldNote("CAP, not a target: how many separate river systems (each a main stem plus its own tributaries) may exist. It cannot make rivers appear - it only ever removes them. Measured on the current map: secondarySystemFlowRatio=0.45 admits FOUR systems, so every value from 4 to 40 gave exactly 4 stems and this knob changed nothing. That ratio is what sets the count: 0.20 gave 12 stems, 0.05 gave 16. Raising this past what the ratio admits does nothing; lowering it deletes whole systems.")]
        [FormerlySerializedAs("maxRiverSystems")]
        [SerializeField, Range(1, 24)] private int maxMainStems = 2;
        [FieldNote("TOTAL river count across the whole map - every main stem AND every tributary. Not a per-system branch limit, which is what it used to be called. It is a hard budget: stems are admitted first so a cap can never delete a main river, then tributaries spend what is left. Measured on one seed: 12 polylines (4 stems + 8 tributaries) is the natural size, so any value at or above that does nothing, and a value of 8 truncates the network.")]
        [FormerlySerializedAs("maxVisibleRiverBranches")]
        [SerializeField, Min(1)] private int maxVisibleRivers = 6;
        [FieldNote("How much FLOW a candidate needs, relative to the strongest system already selected, to be accepted as another system - 0.45 means at least 45 percent of that flow. Despite the old name this compares flow ACCUMULATION, not the sort score. It is the knob that decides how many systems exist: measured on one seed, 0.45 gave 4 systems, 0.20 gave 12 and 0.05 gave 16, while maxMainStems and the separation/length gates changed nothing.")]
        [FormerlySerializedAs("secondarySystemScoreRatio")]
        [SerializeField, Range(0f, 1f)] private float secondarySystemFlowRatio = 0.45f;
        [FieldNote("Minimum spacing between primary outlets, so two main rivers do not leave the map at nearly the same place.", guess: true)]
        [SerializeField, Min(0f)] private float primaryOutletSeparationMeters = 1500f;
        [FieldNote("Shortest length a river must reach to qualify as a primary system rather than a secondary one.", guess: true)]
        [SerializeField, Min(0f)] private float primaryRiverMinimumLengthMeters = 3000f;
        [FieldNote("Shortest traced tributary kept. Shorter ones are dropped instead of added as stubs.", guess: true)]
        [SerializeField, Min(0f)] private float tributaryMinimumLengthMeters = 500f;
        [FieldNote("A tributary must carry at least this fraction of its parent flow to be attached. 0.12 = 12 percent.", guess: true)]
        [SerializeField, Range(0f, 1f)] private float tributaryMinimumFlowFraction = 0.12f;
        [FieldNote("Caps tributaries attached to ONE system, so the real ceiling is this times the system count. It has never bound on a measured run (6 and 8 tributaries were produced across 4 systems), and the gates that actually reject tributaries are tributaryMinimumLengthMeters and tributaryMinimumFlowFraction - neither of which emits a diagnostic.")]
        [SerializeField, Min(0)] private int maxTributariesPerSystem = 4;
        [FieldNote("Lower bound of the within-river flow normalisation, NOT a gate: flow is mapped from here to this river's own outlet to give the 0..1 that drives the width and depth curves. Nothing is hidden or truncated below it, which is what the old name implied. Measured effect at 48 cells is roughly a centimetre of depth.")]
        [FormerlySerializedAs("visibleHeadwaterFlowThreshold")]
        [SerializeField, Min(0f)] private float riverFlowCurveFloor = 48f;
        [Tooltip(
            "Among upstream inflows within this fraction of the strongest candidate flow, " +
            "prefer the lowest terrain cell (valley following).")]
        [SerializeField, Range(0.05f, 1f)] private float valleyFlowPreference = 0.7f;
        [FieldNote("City pads within this distance of water are DROPPED, not relocated - the code increments a dropped count, it does not move them. Read by ApplyCityPads, NOT ReserveCityPads: the registry puts ReserveCityPads before SolveHydrology and the reset nulls the hydrology artifact, so the setback test early-returns there. Pads that already hold a reservation are skipped before the test, so it only fires for a site with no reserved pad.")]
        [SerializeField, Min(0f)] private float cityWaterSetbackMeters = 64f;

        [Header("River Geometry")]
        [Tooltip(
            "Narrowest authored river width in metres, at the head of the network. Together with the maximum it " +
            "defines the range the width curve maps onto; set both to the same value for a uniform width.")]
        [SerializeField] private float minRiverWidthMeters = 4f;

        [Tooltip(
            "Widest authored river width in metres, at the mouth. The rendered ribbon and the carved channel are " +
            "both derived from this, so widening it widens the water AND the trench. Raising only the maximum " +
            "makes rivers taper.")]
        [SerializeField] private float maxRiverWidthMeters = 72f;

        [Tooltip("Shallowest authored river depth in metres, at the head of the network.")]
        [SerializeField] private float minRiverDepthMeters = 0.4f;

        [Tooltip(
            "Deepest authored river depth in metres, at the mouth. The carve holds the bed at least this far " +
            "below the water surface.")]
        [SerializeField] private float maxRiverDepthMeters = 8f;
        [FieldNote("Maps flow accumulation (0 at the head, 1 at the mouth) onto a fraction of the min..max river width. Edit this to change how quickly rivers widen downstream.", guess: true)]
        [SerializeField] private AnimationCurve riverWidthByAccumulation =
            new AnimationCurve(
                new Keyframe(0f, 0.05f),
                new Keyframe(0.5f, 0.35f),
                new Keyframe(1f, 1f));
        [FieldNote("Same mapping for depth: accumulation 0..1 onto a fraction of the min..max river depth.", guess: true)]
        [SerializeField] private AnimationCurve riverDepthByAccumulation =
            new AnimationCurve(
                new Keyframe(0f, 0.05f),
                new Keyframe(0.5f, 0.35f),
                new Keyframe(1f, 1f));

        [Header("Lakes / Shores")]
        // Toggles sit at the TOP of their section, before the knobs that tune them. The on/off decision is read
        // first and the numbers below it only matter while it is on - see the ordering rule in AnnotatedProfileEditor.
        [FieldNote("When ON, a lake must connect to a river to be kept. The shipped profile has this OFF, so closed basins with no outlet are allowed - the C# initialiser used to say true while the asset said false, which made a fresh profile behave differently from the shipped world for no stated reason. Turn it on to reject endorheic basins.")]
        [SerializeField] private bool requireLakeRiverConnection;
        [FieldNote("Smallest lake surface area in square metres. Candidates below it are rejected. 40000 = 200 x 200 m.", guess: true)]
        [SerializeField] private float lakeMinAreaMetersSq = 40000f;
        [FieldNote("Minimum depth a basin must hold to be called a lake, in metres. Shallower depressions are not lakes.", guess: true)]
        [SerializeField] private float lakeMinFillDepthMeters = 0.75f;
        [FieldNote("Minimum water volume for a lake, in cubic metres. Filters out broad but paper-thin basins.", guess: true)]
        [SerializeField, Min(0f)] private float lakeMinimumVolumeMetersCubed = 50000f;
        [FieldNote("Largest single lake as a fraction of the whole map area. 0.005 = half a percent.", guess: true)]
        [SerializeField, Min(0f)] private float lakeMaximumAreaFraction = 0.005f;
        [FieldNote("Largest total lake area as a fraction of the map, so lakes cannot collectively drown the world. 0.01 = one percent.", guess: true)]
        [SerializeField, Min(0f)] private float lakeMaximumTotalAreaFraction = 0.01f;
        [FieldNote("Rejects long thin basins. 6 = a lake may be at most 6 times longer than it is wide.", guess: true)]
        [SerializeField, Min(1f)] private float lakeMaximumAspectRatio = 6f;
        [FieldNote("Caps rendered lakes. Seed 1 selected exactly 3 with this at 3.")]
        [SerializeField, Min(0)] private int maxVisibleLakes = 3;
        [FieldNote("Minimum depth of the carved lake basin, in metres. Separate from lakeMinFillDepthMeters, which decides whether it is a lake at all.", guess: true)]
        [SerializeField, Min(0f)] private float lakeMinimumDepthMeters = 2f;
        [FieldNote("Lakes stay this far from the coast, so a lake is not cut into the shoreline. 0 DISABLES the gate, which is what the shipped profile uses - and at 0 the ocean-distance BFS behind it is not built at all, so enabling this costs a full-grid search per solve. The C# initialiser used to say 300 while the asset said 0. Raise it to keep lakes off the shoreline.")]
        [SerializeField, Min(0f)] private float lakeMinimumCoastDistanceMeters;
        [Tooltip(
            "Width in metres of the shore ramp that rises from the waterline out to dry land. It decides how " +
            "wide the walkable bank around a river or lake is, and how quickly the ground climbs out of the " +
            "water. Too narrow reads as a canal; too wide flattens the terrain around every water body.")]
        [SerializeField] private float shoreBlendWidthMeters = 18f;

        [Tooltip(
            "Authored river carve knobs (channel width fraction, bed depth, banks, seal reaches). While this is " +
            "assigned it OVERRIDES the matching fields below, so the carve can be tuned on its own without " +
            "touching anything that decides where rivers go. Leave null to use this profile's own fields.")]
        [SerializeField] private RiverCarveTuningProfile riverCarveTuning;
        [Tooltip(
            "How far past the rendered water edge the carve's cross-section extends, in metres. This is the " +
            "shoulder the banks sit on: too small leaves a vertical wall at the waterline, too large grinds a " +
            "flat apron far into the surrounding terrain.")]
        [SerializeField] private float carveShoulderWidthMeters = 36f;
        [Tooltip(
            "Concealed edge band at every exposed rendered perimeter: terrain is raised above the " +
            "water surface inside this band so the Crest mesh ends on land, not in open air. " +
            "ABSOLUTE distance, in metres, and it takes precedence over the tuning asset's " +
            "relative edgeBurialFraction whenever it is non-zero. It is 0 on the shipped profile " +
            "ON PURPOSE, which is what activates that fraction so the band scales with each river's " +
            "width instead of being a fixed distance. " +
            "The band can only exist by shrinking the waterline below TargetWetHalfWidthMeters, and " +
            "Crest renders that field (CrestInlandSplineFactory -> ResolveRadiusMultiplier) - so a " +
            "positive value here narrows visible water, and the width adoption in " +
            "InlandWaterFootprintPlan.Fit is what used to carry that into a narrower ribbon each pass. " +
            "That cascade is now floored at AuthoredWetHalfWidthMeters, so a band narrows the WATER " +
            "inside a fixed ribbon rather than the ribbon itself.")]
        [SerializeField, Min(0f)] private float inlandWaterEdgeBurialMeters;
        [Tooltip("Minimum height of raised perimeter terrain above an inland water surface.")]
        [SerializeField, Min(0f)] private float inlandWaterBankFreeboardMeters = 1f;
        [Tooltip(
            "How far a city pad beside water is raised above that water. A pad core is carve-excluded and " +
            "has its inland water class cleared, so nothing digs it - but the plateau still has to sit above " +
            "the surface around it or the city is a pit under the water, and the water plane has to pass " +
            "BELOW the parcel, not through it. Deliberately much larger than InlandWaterBankFreeboardMeters: " +
            "the bank freeboard only has to seal a shoreline, whereas a whole district sits on this, so it " +
            "needs the extra height for the approaches, the shore blend and the water's own mesh.")]
        [SerializeField, Min(0f)] private float cityPadWaterClearanceMeters = 5f;
        [FieldNote("Per-pass dig strength for the carve. The bound riverCarveTuning asset OVERRIDES this, so changing it here has no effect while that is assigned.")]
        [SerializeField] private float riverCarveStrength = 0.9f;
        [FieldNote("How much wider a river gets at its mouth. 1.5 = up to 50 percent wider than its accumulated width.", guess: true)]
        [SerializeField, Min(1f)] private float riverMouthFlareMultiplier = 1.5f;
        [FieldNote("Share of the river length over which the mouth flare is applied. 0.08 = the last 8 percent.", guess: true)]
        [SerializeField, Range(0f, 1f)] private float riverMouthFlareFraction = 0.08f;
        [FieldNote("Caps meander amplitude in multiples of bank width, so a river cannot swing further than this from its course.", guess: true)]
        [SerializeField, Min(0f)] private float meanderMaximumBankWidths = 2.5f;
        [FieldNote("Only ground at or below this slope gets meanders; steeper reaches stay straight.", guess: true)]
        [SerializeField, Min(0f)] private float meanderMinimumValleySlopeDegrees = 5f;
        [FieldNote("Distance between successive meander bends, in metres.", guess: true)]
        [SerializeField, Min(0f)] private float meanderWavelengthMeters = 420f;
        [Tooltip(
            "Upstream river tracing and sea-flood carve stop above sea + this. " +
            "Keeps coast-origin rivers on low land instead of cutting mountains.")]
        [SerializeField, Min(4f)] private float maxRiverLandElevationAboveSeaMeters = 120f;
        [Tooltip(
            "Low-land Crest flood: lake basin bed floor is at most sea − this. " +
            "Only applied on cells within MaxRiverLandElevationAboveSea.")]
        [SerializeField, Min(0.5f)] private float minLakeBedDepthBelowSea = 4f;
        [Tooltip(
            "THE ideal carve radius for every lake: the half-width the basin is excavated to and the Crest " +
            "ribbon is rendered at. One value per world, deliberately NOT fitted per lake - a lake is carved " +
            "to one radius and that radius is a design value, not a measurement. Hand-measured from the " +
            "authored seed-1 lake: Crest Spline radius 20 x RadiusMultiplier 24.6 = 492 m rendered width = " +
            "246 m half-width, with the terrain around it carved to 480 m measured. Zero falls back to the " +
            "area-derived estimate.")]
        [SerializeField, Min(0f)] private float lakeIdealHalfWidthMeters = 246f;
        [Tooltip(
            "Low-land Crest flood: river bed floor is at most sea − this. " +
            "Only applied on cells within MaxRiverLandElevationAboveSea.")]
        [SerializeField, Min(0.25f)] private float minRiverBedDepthBelowSea = 2f;
        [Tooltip("Bumped when carve/bathymetry policy changes so fingerprints invalidate old seeds.")]
        [SerializeField] private int hydrologyAlgorithmVersion = 14;
        [Tooltip("Bumped when ocean water-crossing scan/policy changes so fingerprints invalidate old seeds.")]
        [SerializeField] private int waterCrossingAlgorithmVersion = 3;

        [Header("Ford Gate")]
        [FieldNote("A water crossing counts as a ford when the water is no deeper than this, so shallow water is driven through rather than bridged.", guess: true)]
        [SerializeField] private float fordMaxDepthMeters = 0.3f;
        [FieldNote("A ford is only allowed across water no wider than this. Wider crossings presumably need a bridge.", guess: true)]
        [SerializeField] private float fordMaxWidthMeters = 12f;
        [FieldNote("A ford is only allowed where the bank is no steeper than this, so vehicles can get in and out.", guess: true)]
        [SerializeField] private float fordMaxBankSlopeDegrees = 5f;

        [Header("Causeway Gate (Highway/Arterial)")]
        [FieldNote("A highway or arterial crossing may be a causeway when the water is no deeper than this.", guess: true)]
        [SerializeField] private float causewayMaxDepthMeters = 1.5f;
        [FieldNote("A causeway is only allowed across water no wider than this.", guess: true)]
        [SerializeField] private float causewayMaxWidthMeters = 40f;

        [Header("Bridge Corridor Pathfinding")]
        [Tooltip("Max water depth pathfinding may enter for highway/arterial (committed bridge/causeway spans).")]
        [SerializeField] private float bridgeCorridorMaxDepthMeters = 18f;
        [Tooltip("Soft cost multiplier applied as waterDepth * this value (higher = prefer dry detours).")]
        [SerializeField] private float waterSoftCostPerMeterDepth = 28f;
        [Tooltip("Deck clearance above the higher bank sample when resolving Bridge DeckWorldY.")]
        [SerializeField] private float bridgeDeckClearanceMeters = 1.5f;

        public float SeaLevelWorldY => seaLevelWorldY;
        public float CellSizeMeters => cellSizeMeters;
        public int MaxMainStems => maxMainStems;
        public int MaxVisibleRivers => maxVisibleRivers;
        public float SecondarySystemFlowRatio => secondarySystemFlowRatio;
        public float PrimaryOutletSeparationMeters => primaryOutletSeparationMeters;
        public float PrimaryRiverMinimumLengthMeters => primaryRiverMinimumLengthMeters;
        public float TributaryMinimumLengthMeters => tributaryMinimumLengthMeters;
        public float TributaryMinimumFlowFraction => tributaryMinimumFlowFraction;
        public int MaxTributariesPerSystem => maxTributariesPerSystem;
        public float RiverFlowCurveFloor => riverFlowCurveFloor;
        public float ValleyFlowPreference => valleyFlowPreference;
        public float CityWaterSetbackMeters => cityWaterSetbackMeters;

        public float MinRiverWidthMeters => minRiverWidthMeters;
        public float MaxRiverWidthMeters => maxRiverWidthMeters;
        public float MinRiverDepthMeters => minRiverDepthMeters;
        public float MaxRiverDepthMeters => maxRiverDepthMeters;
        public AnimationCurve RiverWidthByAccumulation => riverWidthByAccumulation;
        public AnimationCurve RiverDepthByAccumulation => riverDepthByAccumulation;

        public float LakeMinAreaMetersSq => lakeMinAreaMetersSq;
        public float LakeMinFillDepthMeters => lakeMinFillDepthMeters;
        public float LakeMinimumVolumeMetersCubed => lakeMinimumVolumeMetersCubed;
        public float LakeMaximumAreaFraction => lakeMaximumAreaFraction;
        public float LakeMaximumTotalAreaFraction => lakeMaximumTotalAreaFraction;
        public float LakeMaximumAspectRatio => lakeMaximumAspectRatio;
        public int MaxVisibleLakes => maxVisibleLakes;
        public float LakeMinimumDepthMeters => lakeMinimumDepthMeters;
        public float LakeMinimumCoastDistanceMeters => lakeMinimumCoastDistanceMeters;
        public bool RequireLakeRiverConnection => requireLakeRiverConnection;
        public float ShoreBlendWidthMeters => shoreBlendWidthMeters;

        /// <summary>Authored carve knobs, or null to fall back to this profile's own fields.</summary>
        public RiverCarveTuningProfile RiverCarveTuning => riverCarveTuning;
        public float CarveShoulderWidthMeters => carveShoulderWidthMeters;
        public float InlandWaterEdgeBurialMeters => inlandWaterEdgeBurialMeters;
        public float InlandWaterBankFreeboardMeters => inlandWaterBankFreeboardMeters;
        public float CityPadWaterClearanceMeters => cityPadWaterClearanceMeters;
        public float RiverCarveStrength => riverCarveStrength;
        public float RiverMouthFlareMultiplier => riverMouthFlareMultiplier;
        public float RiverMouthFlareFraction => riverMouthFlareFraction;
        public float MeanderMaximumBankWidths => meanderMaximumBankWidths;
        public float MeanderMinimumValleySlopeDegrees => meanderMinimumValleySlopeDegrees;
        public float MeanderWavelengthMeters => meanderWavelengthMeters;
        public float MaxRiverLandElevationAboveSeaMeters => maxRiverLandElevationAboveSeaMeters;
        public float MinLakeBedDepthBelowSea => minLakeBedDepthBelowSea;
        public float LakeIdealHalfWidthMeters => lakeIdealHalfWidthMeters;
        public float MinRiverBedDepthBelowSea => minRiverBedDepthBelowSea;
        public int HydrologyAlgorithmVersion => hydrologyAlgorithmVersion;
        public int WaterCrossingAlgorithmVersion => waterCrossingAlgorithmVersion;

        public float FordMaxDepthMeters => fordMaxDepthMeters;
        public float FordMaxWidthMeters => fordMaxWidthMeters;
        public float FordMaxBankSlopeDegrees => fordMaxBankSlopeDegrees;

        public float CausewayMaxDepthMeters => causewayMaxDepthMeters;
        public float CausewayMaxWidthMeters => causewayMaxWidthMeters;

        public float BridgeCorridorMaxDepthMeters => bridgeCorridorMaxDepthMeters;
        public float WaterSoftCostPerMeterDepth => waterSoftCostPerMeterDepth;
        public float BridgeDeckClearanceMeters => bridgeDeckClearanceMeters;
    }
}
