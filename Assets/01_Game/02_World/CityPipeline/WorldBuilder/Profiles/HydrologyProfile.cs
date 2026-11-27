using UnityEngine;
using UnityEngine.Serialization;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The six knobs that author inland water, plus the carve detail that shapes the ditch.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     DELIBERATELY SMALL. This profile used to carry 57 serialized fields: 12 that only existed to TRACE a
    ///     course, 11 that only existed to INVENT a lake, 3 meander controls, and two accumulation curves. All
    ///     of that answered "where should the water go?", which is now answered by an authored spline. The
    ///     tracer, the lake selector and their knobs are gone.
    ///     </para>
    ///     <para>
    ///     What remains is either the water's shape (width, length, level) or the ditch's cross-section. Every
    ///     measure is REPORTED rather than configured: actual length, highest water point, pad cells hit, and
    ///     whether the bed seals are diagnostics, not inputs.
    ///     </para>
    /// </remarks>
    [CreateAssetMenu(
        fileName = "HydrologyProfile",
        menuName = "Zombera/World/Hydrology Profile")]
    public sealed class HydrologyProfile : ScriptableObject
    {
        [Header("Water (authored)")]
        [FieldNote("Raises Ocean Sea Level: Default 0", confirmed: true)]
        [Tooltip("Raises Ocean Sea Level: Default 0")]
        [SerializeField] private float seaLevelWorldY;

        [Tooltip(
            "Planning raster cell size in metres. This is the resolution of the landform field AND of the " +
            "hydrology grid built from it: 16 m gives a 750x750 field over a 12 km map. Lowering it sharpens " +
            "every carve, at quadratically more memory and time. Changing it invalidates the whole terrain grid, " +
            "so it needs a full rebuild rather than a live re-run.")]
        [SerializeField] private float cellSizeMeters = 16f;

        [Tooltip(
            "The width every authored river is CARVED and RENDERED at, in metres - the spline radius. One value " +
            "for the whole course; a river that should change width does it by the spline itself widening, not " +
            "by a curve. The carve trench and the Crest ribbon are both derived from this, so they cannot " +
            "disagree: a ribbon wider than its trench spreads over undug ground and the banks bury it.")]
        [SerializeField, Min(1f)] private float riverWidthMeters = 40f;

        [Tooltip(
            "The width of the TERRAIN OPENING the river is carved into, in metres. Deliberately NARROWER than " +
            "River Width, so the outer half-overlap on each bank can be concealed under rising ground: the Crest " +
            "ribbon renders 40 m while the waterline the carve digs is 39 m, and the extra 0.5 m a side ends " +
            "buried in land instead of in open air. Setting this EQUAL to River Width leaves the ribbon's edge " +
            "exactly on the waterline, which reads as a mesh floating above the shore. Setting it WIDER than " +
            "River Width spreads water over undug ground and the banks bury it.")]
        [SerializeField, Min(1f)] private float carveOpeningWidthMeters = 39f;

        [Tooltip(
            "The width the water reaches where the spline widens into a lake, in metres. A lake is a wide " +
            "section of the SAME system, not a separate body, so it needs no basin record, no spill outlet and " +
            "no waterline fitting - the bed profile you author through it is the lake bed.")]
        [SerializeField, Min(1f)] private float lakeWidthMeters = 200f;

        [Tooltip(
            "Concealed rim at every exposed rendered perimeter, in metres: terrain inside this band is raised " +
            "above the water so the Crest mesh ends on land rather than in open air. The band can only exist by " +
            "narrowing visible water below the carve width, so raising it trims the water's edge inward.")]
        [SerializeField, Min(0f)] private float edgeBurialMeters = 4f;

        [Tooltip(
            "Highest water surface this profile will allow, in metres above sea. A GUARD, not a target: with an " +
            "authored spline the route is the author's choice, and this only refuses a course drawn through high " +
            "ground so the carve cannot cut a canyon over a mountain.")]
        [SerializeField, Min(0f)] private float maxWaterSurfaceElevationAboveSeaMeters = 250f;

        [Tooltip(
            "How deep the ditch is cut below the terrain it follows, in metres. This is the light, uniform " +
            "channel the whole course is dug to - NOT a maximum. The bank shoulder and shore blend then carry " +
            "the ground back up to the surrounding terrain, so the ditch sits in the landscape instead of " +
            "cutting a canyon through it.")]
        [SerializeField, Min(0.5f)] private float ditchDepthMeters = 5f;

        [Tooltip(
            "When ON, the water surface follows the terrain down the course instead of being forced to descend " +
            "monotonically. This is what keeps the ditch a uniform depth along a spline, which is what makes it " +
            "read as a light ditch blended into the land. Turn it OFF for physical drainage, where water may " +
            "never flow uphill: the carve then lowers every point to the lowest downstream level and the ditch " +
            "becomes DEEPER wherever the ground falls away, which is correct for a river and wrong for a " +
            "hand-drawn channel.")]
        [SerializeField] private bool followTerrain = true;

        [Header("Carve / city (ditch cross-section, not water placement)")]
        [Tooltip(
            "Shared bed-depth clamps. Low-land crest flood: the bed floor is held at most this far below the " +
            "water surface, and only on cells at or below the max water surface above.")]
        [SerializeField, Min(0.25f)] private float minRiverBedDepthBelowSea = 2f;
        [SerializeField, Min(0.5f)] private float minLakeBedDepthBelowSea = 4f;

        [Tooltip("How far a city pad beside water is raised above that water, so the district is not a pit.")]
        [SerializeField, Min(0f)] private float cityPadWaterClearanceMeters = 5f;

        [FieldNote("City pads within this distance of water are DROPPED, not relocated. Read by ApplyCityPads.")]
        [SerializeField, Min(0f)] private float cityWaterSetbackMeters = 64f;

        [Tooltip("Seeded chance for a reserved organic city to permit the river router through its pad.")]
        [SerializeField, Range(0f, 1f)] private float organicCityRiverChance = 0.75f;

        [Tooltip("Maximum supplemental rivers targeting inland organic settlements. Coastal outlets are planned separately.")]
        [SerializeField, Min(0)] private int additionalTownRivers = 3;

        [Header("Road crossings (belongs to the water-crossing stage, not to water placement)")]
        [Tooltip("A water crossing counts as a ford when the water is no deeper than this.")]
        [SerializeField] private float fordMaxDepthMeters = 0.3f;
        [Tooltip("A ford is only allowed across water no wider than this.")]
        [SerializeField] private float fordMaxWidthMeters = 12f;
        [Tooltip("A ford is only allowed where the bank is no steeper than this.")]
        [SerializeField] private float fordMaxBankSlopeDegrees = 5f;
        [Tooltip("A highway or arterial crossing may be a causeway when the water is no deeper than this.")]
        [SerializeField] private float causewayMaxDepthMeters = 1.5f;
        [Tooltip("A causeway is only allowed across water no wider than this.")]
        [SerializeField] private float causewayMaxWidthMeters = 40f;
        [Tooltip("Max water depth pathfinding may enter for committed bridge/causeway spans.")]
        [SerializeField] private float bridgeCorridorMaxDepthMeters = 18f;
        [Tooltip("Soft cost multiplier applied as waterDepth * this value (higher = prefer dry detours).")]
        [SerializeField] private float waterSoftCostPerMeterDepth = 28f;
        [Tooltip("LEGACY. Used to raise the deck above the higher bank sample. The deck now meets the roads, so " +
                 "the bridge rule reads neither this nor the inland value; both stay serialized so existing " +
                 "profile assets keep their authored numbers. See BridgeDeckMinWaterClearanceMeters.")]
        [SerializeField] private float bridgeDeckClearanceMeters = 1.5f;
        [Tooltip("LEGACY. Sea variant of the old bank clearance; no longer read by the bridge rule.")]
        [SerializeField] private float inlandBridgeDeckClearanceMeters = 0.6f;

        [Tooltip("Minimum gap kept between the deck UNDERSIDE and the water surface at every metre of the span. " +
                 "When a sample would dip below it the WHOLE deck is raised (both ends equally), so both road " +
                 "joints step up by the shortfall - reported as a follow-up, never ramped.")]
        [SerializeField, Min(0f)] private float bridgeDeckMinWaterClearanceMeters = 1f;
        [Tooltip("Steepest deck grade (rise over run) accepted. A steeper span has its LOW end raised to this cap, " +
                 "so that one joint steps up by the difference - reported as a follow-up, never ramped. 12% " +
                 "because R200016's banks differ by 7.01 m over 61.8 m (11.3% natural), which is drivable, and " +
                 "the user ruled out walls and ramps: an 8% cap stepped that joint 2.07 m for no gain. " +
                 "Initialised from BridgeDeckSpanSolver.DefaultMaxGrade, the one place the literal lives.")]
        [SerializeField, Min(0f)] private float bridgeDeckMaxGrade = BridgeDeckSpanSolver.DefaultMaxGrade;

        /// <summary>
        ///     Bumped when carve or bathymetry policy changes, so fingerprints invalidate old worlds.
        /// </summary>
        /// <remarks>
        ///     A const rather than a field: it is a code-side revision, not a tuning value, and exposing it in
        ///     the inspector only invited it to be edited by accident. Bump it in code when the carve changes.
        /// </remarks>
        private const int HydrologyAlgorithmVersionValue = 19;

        /// <summary>
        ///     Bumped in code when the water-crossing scan or policy changes.
        /// </summary>
        /// <remarks>
        ///     v4: the scan admits Lake and River, not just Ocean, so inland reaches now produce crossings and
        ///     bridges. Worlds built under v3 have no crossings over any river and must not be reused.
        /// </remarks>
        private const int WaterCrossingAlgorithmVersionValue = 4;

        public float SeaLevelWorldY => seaLevelWorldY;
        public float CellSizeMeters => cellSizeMeters;
        public float RiverWidthMeters => riverWidthMeters;

        /// <summary>Full width of the carved terrain opening (the waterline), in metres.</summary>
        public float CarveOpeningWidthMeters => Mathf.Max(1f, carveOpeningWidthMeters);

        /// <summary>Half of <see cref="CarveOpeningWidthMeters"/>, which is what the cross-section works in.</summary>
        public float CarveOpeningHalfWidthMeters => CarveOpeningWidthMeters * 0.5f;

        /// <summary>
        ///     Concealed overlap per bank, in metres: how much of the RENDERED ribbon on each side lies over ground
        ///     the carve deliberately holds at or above the water, so the mesh ends buried in land.
        /// </summary>
        /// <remarks>
        ///     DERIVED, never authored separately. Two independent widths and a third "overlap" number is three
        ///     values that can disagree; rendering 40 m over a 39 m opening leaves exactly 0.5 m a side by
        ///     construction. A negative result - an opening wider than the ribbon - clamps to zero, because water
        ///     spread over undug ground is a worse failure than an exposed edge.
        /// </remarks>
        public float ConcealedEdgeOverlapMeters =>
            Mathf.Max(0f, (riverWidthMeters - CarveOpeningWidthMeters) * 0.5f);

        // Route-search cost model, resolved through the optional asset. Each falls back to the same constant the
        // asset's own field initialiser uses, so an unbound profile and a freshly created asset agree exactly.
        public float RouteApronPenaltyPerMeter => riverRouting != null
            ? riverRouting.ApronPenaltyPerMeter
            : RiverRoutingProfile.DefaultApronPenaltyPerMeter;

        public float RouteLateralPenaltyPerMeter => riverRouting != null
            ? riverRouting.LateralPenaltyPerMeter
            : RiverRoutingProfile.DefaultLateralPenaltyPerMeter;

        /// <summary>Local relief above which a cell is a hard obstacle, in metres.</summary>
        public float RouteMaxLocalReliefMeters => riverRouting != null
            ? riverRouting.MaxLocalReliefMeters
            : RiverRoutingProfile.DefaultMaxLocalReliefMeters;

        /// <summary>Cost per metre of local relief on a cell the route enters.</summary>
        public float RouteReliefPenaltyPerMeter => riverRouting != null
            ? riverRouting.ReliefPenaltyPerMeter
            : RiverRoutingProfile.DefaultReliefPenaltyPerMeter;

        /// <summary>Largest fall a route may take in one cell step, in metres; zero disables the guard.</summary>
        public float RouteMaxStepDropMeters => riverRouting != null
            ? riverRouting.MaxStepDropMeters
            : RiverRoutingProfile.DefaultMaxStepDropMeters;

        public float RouteUphillPenaltyPerMeter => riverRouting != null
            ? riverRouting.UphillPenaltyPerMeter
            : RiverRoutingProfile.DefaultUphillPenaltyPerMeter;

        public float RouteTurnPenaltyPer45Degrees => riverRouting != null
            ? riverRouting.TurnPenaltyPer45Degrees
            : RiverRoutingProfile.DefaultTurnPenaltyPer45Degrees;

        public float RouteDetourWindowMeters => riverRouting != null
            ? riverRouting.DetourWindowMeters
            : RiverRoutingProfile.DefaultDetourWindowMeters;

        public int RouteSearchBudget => riverRouting != null
            ? riverRouting.RouteSearchBudget
            : RiverRoutingProfile.DefaultRouteSearchBudget;

        /// <summary>Maximum fall of the solved water surface, in metres per metre of travel.</summary>
        public float MaxDownstreamGrade => riverRouting != null
            ? riverRouting.MaxDownstreamGrade
            : RiverRoutingProfile.DefaultMaxDownstreamGrade;

        public float RouteObstacleClearanceMeters => riverRouting != null
            ? riverRouting.ObstacleClearanceMeters
            : 0f;

        /// <summary>Depth below sea level a river's terminus has to reach, from the routing asset.</summary>
        public float RouteMinMouthDepthMeters => riverRouting != null
            ? riverRouting.MinMouthDepthMeters
            : RiverRoutingProfile.DefaultMinMouthDepthMeters;
        public float LakeWidthMeters => lakeWidthMeters;
        public float EdgeBurialMeters => edgeBurialMeters;
        public float DitchDepthMeters => ditchDepthMeters;
        public bool FollowTerrain => followTerrain;
        public float MaxWaterSurfaceElevationAboveSeaMeters => maxWaterSurfaceElevationAboveSeaMeters;

        /// <summary>
        ///     Legacy name for <see cref="MaxWaterSurfaceElevationAboveSeaMeters" />.
        /// </summary>
        /// <remarks>
        ///     Kept as one alias because the carve and the rasteriser still ask in the old vocabulary ("how high
        ///     may land be and still be river?"). It is deliberately NOT a second field: two serialized values
        ///     for one limit is exactly how the profile drifted before, and the asset carried 950 while the
        ///     initialiser said 250.
        /// </remarks>
        public float MaxRiverLandElevationAboveSeaMeters => maxWaterSurfaceElevationAboveSeaMeters;

        public float MinRiverBedDepthBelowSea => minRiverBedDepthBelowSea;
        public float MinLakeBedDepthBelowSea => minLakeBedDepthBelowSea;
        public float CityPadWaterClearanceMeters => cityPadWaterClearanceMeters;
        public float CityWaterSetbackMeters => cityWaterSetbackMeters;
        public float OrganicCityRiverChance => Mathf.Clamp01(organicCityRiverChance);
        public int AdditionalTownRivers => Mathf.Max(0, additionalTownRivers);

        public float FordMaxDepthMeters => fordMaxDepthMeters;
        public float FordMaxWidthMeters => fordMaxWidthMeters;
        public float FordMaxBankSlopeDegrees => fordMaxBankSlopeDegrees;
        public float CausewayMaxDepthMeters => causewayMaxDepthMeters;
        public float CausewayMaxWidthMeters => causewayMaxWidthMeters;
        public float BridgeCorridorMaxDepthMeters => bridgeCorridorMaxDepthMeters;
        public float WaterSoftCostPerMeterDepth => waterSoftCostPerMeterDepth;
        public float BridgeDeckClearanceMeters => bridgeDeckClearanceMeters;
        public float InlandBridgeDeckClearanceMeters => inlandBridgeDeckClearanceMeters;
        public float BridgeDeckMinWaterClearanceMeters => bridgeDeckMinWaterClearanceMeters;
        public float BridgeDeckMaxGrade => bridgeDeckMaxGrade;

        public int HydrologyAlgorithmVersion => HydrologyAlgorithmVersionValue;
        public int WaterCrossingAlgorithmVersion => WaterCrossingAlgorithmVersionValue;

        // ---------------------------------------------------------------- legacy delegates
        // These names are the vocabulary the CARVE still speaks. Each one DELEGATES to a surviving control
        // rather than owning a serialized field, so there is exactly one place a value can be set. They exist
        // so the carve, the validator and the Crest builders keep working untouched while the authored-spline
        // path replaces the tracer; they are deleted with the tracer, not before.

        /// <summary>One authored width, so head and mouth cannot disagree.</summary>
        public float MinRiverWidthMeters => riverWidthMeters;

        /// <inheritdoc cref="MinRiverWidthMeters" />
        public float MaxRiverWidthMeters => riverWidthMeters;

        /// <summary>
        ///     Authored river depth band, in metres.
        /// </summary>
        /// <remarks>
        ///     Constants rather than fields. Bed DEPTH is a cross-section value and the carve already owns the
        ///     real one (<c>RiverCarveTuningProfile.bedClearanceMeters</c>, the live ditch), so exposing a second
        ///     depth pair here was a knob that could disagree with the asset that actually digs. These remain
        ///     only to satisfy the polyline's depth arrays, which presentation still reads.
        /// </remarks>
        public float MinRiverDepthMeters => MinRiverDepthConstant;

        /// <inheritdoc cref="MinRiverDepthMeters" />
        public float MaxRiverDepthMeters => MaxRiverDepthConstant;

        private const float MinRiverDepthConstant = 0.4f;
        private const float MaxRiverDepthConstant = 4.5f;

        /// <summary>Resolved from the carve tuning asset; see <see cref="CarveShoulderWidthMeters" />.</summary>
        public float ShoreBlendWidthMeters => DefaultShoreBlendMeters;

        /// <summary>
        ///     Concealed edge band, in ABSOLUTE metres.
        /// </summary>
        /// <remarks>
        ///     Distinct from <see cref="EdgeBurialMeters" />, which is the same idea expressed as a fraction of
        ///     each feature's width. The carve reads this one; a non-zero value takes precedence over the
        ///     fraction. Both are real controls, so this is not an alias.
        /// </remarks>
        public float InlandWaterEdgeBurialMeters => edgeBurialMeters;

        /// <summary>Authored carve knobs; the carve reads the asset, so these values ARE the live ditch.</summary>
        public float RiverCarveStrength =>
            riverCarveTuning != null ? riverCarveTuning.CarveStrength : DefaultCarveStrength;

        private const float DefaultShoreBlendMeters = 32f;
        private const float DefaultCarveStrength = 0.65f;

        // ---------------------------------------------------------------- carve geometry

        /// <summary>Authored carve knobs, or null to fall back to the defaults below.</summary>
        public RiverCarveTuningProfile RiverCarveTuning => riverCarveTuning;

        [Tooltip(
            "Authored river carve knobs (channel width fraction, bed depth, banks, seal reaches). While this is " +
            "assigned it OVERRIDES the matching values below, and the carve reads the ASSET, so the numbers " +
            "there are the live ditch. Assign it on this asset.")]
        [SerializeField] private RiverCarveTuningProfile riverCarveTuning;

        /// <summary>
        ///     Authored route-search cost model, or null to fall back to the compile-time defaults on
        ///     <see cref="RiverRoutingProfile" />.
        /// </summary>
        /// <remarks>
        ///     The pad router's cost weights used to be <c>const</c> fields inside it, so retuning the search meant
        ///     recompiling and a second router could not reuse the same numbers. They live on the asset now; this
        ///     property is the only way the solve reads them, so there is exactly one place each value is set.
        /// </remarks>
        public RiverRoutingProfile RiverRouting => riverRouting;

        [Tooltip(
            "Authored river ROUTING cost model (apron/lateral/uphill/turn weights, search budget, maximum " +
            "downstream grade). While this is assigned its values are the live search; when it is not, the " +
            "built-in defaults apply so an unbound profile still routes deterministically. Assign it on this asset.")]
        [SerializeField] private RiverRoutingProfile riverRouting;

        /// <summary>
        ///     How far past the rendered water edge the carve's cross-section extends, in metres.
        /// </summary>
        /// <remarks>
        ///     Resolved from the carve tuning asset when one is bound, because the asset's own
        ///     <c>bankShoulderMeters</c> is the live value and the carve reads it there. The fallback keeps an
        ///     unbound profile working instead of silently digging a zero-width shoulder.
        /// </remarks>
        public float CarveShoulderWidthMeters =>
            riverCarveTuning != null ? riverCarveTuning.BankShoulderMeters : DefaultBankShoulderMeters;

        /// <summary>Freeboard held above an inland water surface, resolved from the carve tuning asset.</summary>
        public float InlandWaterBankFreeboardMeters =>
            riverCarveTuning != null ? riverCarveTuning.BankFreeboardMeters : DefaultBankFreeboardMeters;

        private const float DefaultBankShoulderMeters = 32f;
        private const float DefaultBankFreeboardMeters = 1f;
    }
}
