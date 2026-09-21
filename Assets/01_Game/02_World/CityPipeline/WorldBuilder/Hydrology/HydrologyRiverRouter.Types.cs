using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Everything the whole-course river router needs: the ground it routes over, the two hard exclusions, the
    ///     authored course it should preserve where it can, and the widths whose swept trench must clear them.
    /// </summary>
    /// <remarks>
    ///     The pad and mountain masks are passed IN rather than rebuilt here, because the solve already owns those
    ///     definitions: <c>HydrologyPadProtection</c> builds the pad core and the solver builds the ocean mask from
    ///     the landform. A router that restated either would be the third definition of "where the water may go".
    /// </remarks>
    public readonly struct RiverRouteRequest
    {
        public readonly LandformField Field;
        public readonly HydrologyProfile Profile;

        /// <summary>Authoritative ocean classification, from the solve. Never rebuilt here.</summary>
        public readonly bool[] OceanMask;

        /// <summary>Pad cores, UN-inflated: the router grows them by the river's own swept width.</summary>
        public readonly bool[] PadCore;

        /// <summary>Pad apron, used as a routing PREFERENCE rather than a wall.</summary>
        public readonly bool[] PadApron;

        /// <summary>Authored controls to preserve where they are valid, or null/empty for an invented course.</summary>
        public readonly Vector2[] AuthoredCourse;

        /// <summary>Wet half-width the swept trench must clear.</summary>
        public readonly float WetHalfWidthMeters;

        /// <summary>Bank shoulder the swept trench must also clear.</summary>
        public readonly float BankShoulderMeters;

        public readonly float SeaLevelWorldY;

        /// <summary>
        ///     How far below sea level the ground must be for a river to be allowed to END there, in metres.
        /// </summary>
        /// <remarks>
        ///     Zero restores "the first cell at or below sea level", which on a coastal shelf of near-sea-level
        ///     noise is the first puddle the course meets - measured on seed 1, 301 m short of open water.
        /// </remarks>
        public readonly float MinMouthDepthMeters;

        /// <summary>Highest land the water may occupy, in world metres.</summary>
        public readonly float WaterCeilingWorldY;

        /// <summary>Per-edge ocean/mountain kinds, so a mountain map edge is a hard wall rather than a coast.</summary>
        public readonly WorldMapBoundaryLayout Boundary;

        public RiverRouteRequest(
            LandformField field,
            HydrologyProfile profile,
            bool[] oceanMask,
            bool[] padCore,
            bool[] padApron,
            Vector2[] authoredCourse,
            float wetHalfWidthMeters,
            float bankShoulderMeters,
            float seaLevelWorldY,
            float waterCeilingWorldY,
            WorldMapBoundaryLayout boundary,
            float minMouthDepthMeters = 0f)
        {
            Field = field;
            Profile = profile;
            OceanMask = oceanMask;
            PadCore = padCore;
            PadApron = padApron;
            AuthoredCourse = authoredCourse;
            WetHalfWidthMeters = wetHalfWidthMeters;
            BankShoulderMeters = bankShoulderMeters;
            SeaLevelWorldY = seaLevelWorldY;
            WaterCeilingWorldY = waterCeilingWorldY;
            Boundary = boundary;
            MinMouthDepthMeters = Mathf.Max(0f, minMouthDepthMeters);
        }

        /// <summary>Radius the swept trench occupies around any control, in metres.</summary>
        public float SweptRadiusMeters =>
            Mathf.Max(0f, WetHalfWidthMeters) + Mathf.Max(0f, BankShoulderMeters);
    }

    /// <summary>
    ///     A routed course: its controls upstream-to-mouth, the resolved mouth, and the numbers a build report
    ///     needs to say what the route did.
    /// </summary>
    public readonly struct RiverRoute
    {
        public readonly Vector2[] Points;

        /// <summary>Per-control flag: this control is inside the ocean, past the shoreline crossing.</summary>
        public readonly bool[] InOcean;

        /// <summary>Sub-cell land/ocean crossing the mouth was resolved at, at exact sea level.</summary>
        public readonly Vector2 MouthXZ;

        /// <summary>True when <see cref="MouthXZ" /> is a real ocean connection.</summary>
        public readonly bool HasOceanMouth;

        /// <summary>Where the source was taken from, for the build report.</summary>
        public readonly string SourceDescription;

        /// <summary>Planar length of the routed course, in metres.</summary>
        public readonly float LengthMeters;

        /// <summary>
        ///     Smallest distance from any routed control to a hard obstacle cell, in metres. Reported, not gated:
        ///     a swept-trench test on a 15 m grid can legitimately read one cell of clearance as zero.
        /// </summary>
        public readonly float MinObstacleClearanceMeters;

        public readonly int SearchStatesExpanded;
        public readonly int SmoothedSpansRetainedUnsmoothed;

        /// <summary>Local relief at the chosen source, in metres, read from the router's own pre-carve mask.</summary>
        public readonly float SourceReliefMeters;

        public RiverRoute(
            Vector2[] points,
            bool[] inOcean,
            Vector2 mouthXZ,
            bool hasOceanMouth,
            string sourceDescription,
            float lengthMeters,
            float minObstacleClearanceMeters,
            int searchStatesExpanded,
            int smoothedSpansRetainedUnsmoothed,
            float sourceReliefMeters)
        {
            Points = points;
            InOcean = inOcean;
            MouthXZ = mouthXZ;
            HasOceanMouth = hasOceanMouth;
            SourceDescription = sourceDescription;
            LengthMeters = lengthMeters;
            MinObstacleClearanceMeters = minObstacleClearanceMeters;
            SearchStatesExpanded = searchStatesExpanded;
            SmoothedSpansRetainedUnsmoothed = smoothedSpansRetainedUnsmoothed;
            SourceReliefMeters = sourceReliefMeters;
        }

        public bool IsValid => Points != null && Points.Length >= 2 && HasOceanMouth;

        /// <summary>Total planar length of a polyline, in metres.</summary>
        public static float MeasureLength(IReadOnlyList<Vector2> points)
        {
            var length = 0f;
            for (var i = 1; points != null && i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }
    }
}
