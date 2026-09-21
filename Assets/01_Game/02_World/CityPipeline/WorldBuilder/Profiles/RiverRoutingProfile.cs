using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Authored knobs for ROUTING a river course across the landform: the cost model the search minimises,
    /// its safety budget, and the downstream grade the solved water surface may not exceed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     SEPARATE FROM <see cref="RiverCarveTuningProfile" /> on purpose. That asset shapes the ditch the
    ///     route is dug into; this one decides where the route GOES. They change for different reasons and at
    ///     different times, and the cost controls here used to be <c>const</c> fields inside the pad router, so
    ///     every retune was a recompile and the same numbers could not be reused by a second router.
    ///     </para>
    ///     <para>
    ///     ASSIGN IT ON THE HydrologyProfile. While this asset is bound its values are the live cost model; when
    ///     it is not, the compile-time defaults below are used so an unbound profile still routes deterministically.
    ///     </para>
    /// </remarks>
    [CreateAssetMenu(
        fileName = "RiverRouting",
        menuName = "Zombera/World/River Routing")]
    public sealed class RiverRoutingProfile : ScriptableObject
    {
        [Header("Terrain")]
        [Tooltip(
            "Local relief, in metres, above which a cell is a HARD obstacle. Relief is the height spread across " +
            "the cell's own 5x5 neighbourhood - about 75 m - so a cliff face or a slot canyon wall reads enormous " +
            "while ordinary broken ground reads small. " +
            "THIS IS THE CLIFF GUARD, and it exists because a downhill-only cost model cannot see a cliff: a route " +
            "along the top of an 880 m wall descends perfectly happily and produces a river in a slot canyon whose " +
            "waterline is unmeasurable. Measured on seed 1: a course ran at 72 m with 880 m walls 30 m either side. " +
            "The WINDOW IS WHAT THE THRESHOLD MEANS: at 3x3 a source in a 30 m slot read only 67.7 m of relief and " +
            "passed the guard, so the window had to widen; at 5x5 ordinary broken ground lands in the low hundreds " +
            "and a genuine cliff in the high hundreds. Set too low the guard excludes the whole map and NO ROUTE " +
            "EXISTS AT ALL - which is a build that succeeds and produces no water.")]
        [SerializeField, Min(0f)] private float maxLocalReliefMeters = 300f;

        [Tooltip(
            "Cost per metre of local relief on the cell being entered. Softer than the hard exclusion above: it " +
            "steers a route onto gentle ground when a gentle route exists, and lets it cross a rough saddle when " +
            "that is the only way down to the sea.")]
        [SerializeField, Min(0f)] private float reliefPenaltyPerMeter = 0.5f;

        [Tooltip(
            "Largest fall a route may take in ONE cell step, in metres, as a HARD limit. " +
            "THIS IS THE CASCADE GUARD. A river does not drop hundreds of metres between two adjacent cells, so such " +
            "a step is a cliff, not a channel; and because the solved surface must be non-increasing downstream, " +
            "permitting one pins the upstream control to the level below it and the carve then excavates a chasm to " +
            "reach it. Measured on seed 1: a course that stepped 700 m down a cliff put its water at 90 m under an " +
            "800 m plateau and dug 712 m of rock. A deliberate waterfall is authored, never generated.")]
        [SerializeField, Min(0f)] private float maxStepDropMeters = 25f;

        [Header("Cost model (relative weights; only their ratios matter)")]
        [Tooltip(
            "Cost added per metre travelled inside a city pad's APRON (the pad's outer footprint, not its core). " +
            "High enough and the search will spend real distance to stay out of it, which is what keeps a river " +
            "off the graded ground around a town without forbidding a coastal city outright.")]
        [SerializeField, Min(0f)] private float apronPenaltyPerMeter = 40f;

        [Tooltip(
            "Cost added per metre of lateral distance from the authored course. This is the term that PRESERVES " +
            "authored controls: on the authored line it is zero, so an unobstructed authored span costs nothing " +
            "extra and the search leaves it alone. Raise it to hug the authored course harder.")]
        [SerializeField, Min(0f)] private float lateralPenaltyPerMeter = 0.35f;

        [Tooltip(
            "Cost added per metre of RISE onto the next cell. Water does not run uphill, so this is the term that " +
            "makes the route prefer to descend; it is a preference, not a hard rule, because a route sometimes has " +
            "to cross a low saddle to reach the sea at all.")]
        [SerializeField, Min(0f)] private float uphillPenaltyPerMeter = 6f;

        [Tooltip("Cost added per 45 degrees of heading change between consecutive steps, so a route bends rather than zigzags.")]
        [SerializeField, Min(0f)] private float turnPenaltyPer45Degrees = 1.5f;

        [Header("Search budget")]
        [Tooltip(
            "How far from the authored course the route may wander, in metres. This bounds the search WINDOW: the " +
            "expansion is clipped to a box this much larger than the authored course's own bounds, which is what " +
            "keeps a whole-course search affordable on a 750x750 field.")]
        [SerializeField, Min(50f)] private float detourWindowMeters = 900f;

        [Tooltip(
            "Hard ceiling on expanded search states. A pathological field must fail loudly and cheaply rather than " +
            "hang a world build, so exhausting this OMITS the river and records a diagnostic instead of throwing.")]
        [SerializeField, Min(1000)] private int routeSearchBudget = 900000;

        [Header("Water surface")]
        [Tooltip(
            "Maximum fall of the water surface along the course, in metres per metre. The surface is solved " +
            "non-increasing downstream and may not drop faster than this, so a course that runs down a cliff is " +
            "levelled into a stepped-but-continuous surface instead of a waterfall nobody authored. 0.05 is a " +
            "steep mountain river; lower it for a slow lowland one.")]
        [SerializeField, Range(0.0001f, 1f)] private float maxDownstreamGrade = 0.05f;

        [Tooltip(
            "Extra margin added to every hard obstacle before routing, in metres. Zero is the honest minimum: the " +
            "pad wall is already inflated by the river's own swept width plus its bank shoulder.")]
        [SerializeField, Min(0f)] private float obstacleClearanceMeters;

        [Tooltip(
            "How far below sea level the ground must be before a river may END there, in metres. A river terminates " +
            "at the nearest SEA-connected cell the ground is at least this far under, and runs straight out to it. " +
            "Zero restores the old behaviour, which stopped at the first cell below sea level - and on a coastal " +
            "shelf of near-sea-level noise that is a puddle a few metres wide, leaving the mouth hundreds of metres " +
            "short of open water. 2-5 m skips the shoals without demanding a deep harbour.")]
        [SerializeField, Min(0f)] private float minMouthDepthMeters = 3f;

        public float ApronPenaltyPerMeter => Mathf.Max(0f, apronPenaltyPerMeter);
        public float MaxLocalReliefMeters => Mathf.Max(0f, maxLocalReliefMeters);
        public float ReliefPenaltyPerMeter => Mathf.Max(0f, reliefPenaltyPerMeter);

        /// <summary>Largest fall allowed in one cell step, in metres; zero disables the guard.</summary>
        public float MaxStepDropMeters => Mathf.Max(0f, maxStepDropMeters);
        public float LateralPenaltyPerMeter => Mathf.Max(0f, lateralPenaltyPerMeter);
        public float UphillPenaltyPerMeter => Mathf.Max(0f, uphillPenaltyPerMeter);
        public float TurnPenaltyPer45Degrees => Mathf.Max(0f, turnPenaltyPer45Degrees);
        public float DetourWindowMeters => Mathf.Max(50f, detourWindowMeters);
        public int RouteSearchBudget => Mathf.Max(1000, routeSearchBudget);
        public float MaxDownstreamGrade => Mathf.Clamp(maxDownstreamGrade, 0.0001f, 1f);
        public float ObstacleClearanceMeters => Mathf.Max(0f, obstacleClearanceMeters);

        /// <summary>Depth below sea level a river's terminus has to reach. See the field's tooltip.</summary>
        public float MinMouthDepthMeters => Mathf.Max(0f, minMouthDepthMeters);

        // ---------------------------------------------------------------- unbound fallbacks
        // Read by HydrologyProfile when no asset is assigned, so those accessors never have to restate a number.
        // They are the same defaults as the field initialisers above; keeping them here means there is exactly
        // one place each value is written.

        public const float DefaultApronPenaltyPerMeter = 40f;
        public const float DefaultMaxLocalReliefMeters = 300f;
        public const float DefaultReliefPenaltyPerMeter = 0.5f;
        public const float DefaultMaxStepDropMeters = 25f;
        public const float DefaultLateralPenaltyPerMeter = 0.35f;
        public const float DefaultUphillPenaltyPerMeter = 6f;
        public const float DefaultTurnPenaltyPer45Degrees = 1.5f;
        public const float DefaultDetourWindowMeters = 900f;
        public const int DefaultRouteSearchBudget = 900000;
        public const float DefaultMaxDownstreamGrade = 0.05f;
        public const float DefaultMinMouthDepthMeters = 3f;
    }
}
