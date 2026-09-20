using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Reroutes a river course AROUND city-pad cores instead of truncating it at the pad boundary, so a pad
    /// costs a bend rather than severing the waterway.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY. The previous behaviour split the course at every pad and kept only the longest pad-free run,
    ///     reporting the rest. A city sited on the river therefore ended the water at the town edge and resumed
    ///     it on the far side with nothing joining the two - a river that visibly stops, which reads as a bug
    ///     because it is one. Rerouting keeps ONE continuous course and moves only the obstructed span.
    ///     </para>
    ///     <para>
    ///     DETERMINISM IS A CONTRACT. The same field, pads and course must produce the same detour on every
    ///     machine and every run, because the result feeds a fingerprint that decides whether a build mutates
    ///     the scene. That is why the neighbour order is a fixed table, the heap breaks ties all the way down
    ///     (f, then h, then g, then cell index), and nothing here iterates a Dictionary or a HashSet.
    ///     </para>
    ///     <para>
    ///     All-or-nothing: if ANY obstructed span cannot be routed within budget, nothing is returned, so the
    ///     caller falls back to the old split rather than shipping a partially rerouted river.
    ///     </para>
    /// </remarks>
    public static partial class HydrologyPadRouting
    {
        /// <summary>How far from the authored route a detour may wander, in metres.</summary>
        public const float MaxDetourMeters = 500f;

        /// <summary>Hard ceiling on expanded search states, so a pathological pad can never hang a build.</summary>
        public const int MaxSearchStates = 250000;

        // Penalty weights. Shape, not magic: the apron is strongly discouraged, lateral drift mildly, rising
        // ground moderately, and heading changes gently, so the search prefers a short straight-ish detour on
        // ground it is already allowed to dig.
        //
        // Taken from RiverRoutingProfile rather than restated. These were the ONLY copy until routing became
        // authored, and a second copy here would let the pad-reroute path and the whole-course router disagree
        // about the same cost model without either one changing behaviour visibly.
        private const float ApronPenaltyPerMeter = RiverRoutingProfile.DefaultApronPenaltyPerMeter;
        private const float LateralPenaltyPerMeter = RiverRoutingProfile.DefaultLateralPenaltyPerMeter;
        private const float UphillPenaltyPerMeter = RiverRoutingProfile.DefaultUphillPenaltyPerMeter;
        private const float TurnPenaltyPer45Degrees = RiverRoutingProfile.DefaultTurnPenaltyPer45Degrees;
        private const float StraightStep = 1f;
        private const float DiagonalStep = 1.4142136f;

        /// <summary>
        ///     Fixed neighbour order: E, NE, N, NW, W, SW, S, SE. This order is part of the contract - it is the
        ///     first tie-break the search applies, so changing it changes every detour.
        /// </summary>
        private static readonly int[] StepX = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] StepZ = { 0, 1, 1, 1, 0, -1, -1, -1 };

        /// <summary>Everything the router needs about one authored course.</summary>
        public readonly struct RoutingRequest
        {            public readonly LandformField Field;
            public readonly IReadOnlyList<CityFlattenPad> Pads;

            /// <summary>The hard wall: pad cores, before this router inflates them by the water's own width.</summary>
            public readonly bool[] PadCore;

            public readonly Vector2[] Course;
            public readonly float[] Widths;
            public readonly float[] Depths;
            public readonly bool[] Blocked;

            /// <summary>Wet half-width the detour must clear, in metres.</summary>
            public readonly float WetHalfWidthMeters;

            /// <summary>Bank shoulder the detour must also clear, in metres.</summary>
            public readonly float BankShoulderMeters;

            public RoutingRequest(
                LandformField field,
                IReadOnlyList<CityFlattenPad> pads,
                bool[] padCore,
                Vector2[] course,
                float[] widths,
                float[] depths,
                bool[] blocked,
                float wetHalfWidthMeters,
                float bankShoulderMeters)
            {
                Field = field;
                Pads = pads;
                PadCore = padCore;
                Course = course;
                Widths = widths;
                Depths = depths;
                Blocked = blocked;
                WetHalfWidthMeters = wetHalfWidthMeters;
                BankShoulderMeters = bankShoulderMeters;
            }
        }

        /// <summary>A rerouted course: the authored geometry with every obstructed span replaced by a detour.</summary>
        public readonly struct RoutedCourse
        {
            public readonly Vector2[] Points;
            public readonly float[] Widths;
            public readonly float[] Depths;

            public RoutedCourse(Vector2[] points, float[] widths, float[] depths)
            {
                Points = points;
                Widths = widths;
                Depths = depths;
            }
        }

        /// <summary>True when any cell of the course sits inside pad protection.</summary>
        public static bool HasBlockedSpan(bool[] blocked)
        {
            if (blocked == null)
                return false;
            for (var i = 0; i < blocked.Length; i++)
            {
                if (blocked[i])
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Reroutes every obstructed span of <paramref name="request" /> in one pass.
        /// </summary>
        /// <returns>
        ///     True only when a complete rerouted course was produced. False with a null
        ///     <paramref name="error" /> means there was nothing to reroute; false with an error means a span
        ///     could not be routed and the caller should keep its old behaviour.
        /// </returns>
        public static bool TryRerouteAll(
            in RoutingRequest request,
            out RoutedCourse course,
            out string error)
        {
            course = default;
            error = null;
            if (!HasBlockedSpan(request.Blocked))
                return false;

            var field = request.Field;
            if (field == null || request.Course == null || request.Course.Length < 2)
            {
                error = "router needs a field and a course of at least two points";
                return false;
            }

            var hard = BuildInflatedHardMask(request);
            var apron = HydrologyPadProtection.BuildMask(
                field, request.Pads, 0f, HydrologyPadProtection.PadFootprint.Apron);

            // EFFECTIVE OBSTRUCTION, not the raw pad-core flag. A control whose own trench would overlap a pad is
            // obstructed even though its centre sits outside the core, so the replaced interval must include the
            // approach controls as well. This is what makes "inflate the core by the swept width" mean something:
            // the detour then runs ENTIRELY outside the inflated wall, instead of being pinned to a portal that
            // the wall has already swallowed.
            var obstructed = new bool[request.Course.Length];
            for (var c = 0; c < obstructed.Length; c++)
                obstructed[c] = IsObstructed(field, hard, request.Course[c]);

            var points = new List<Vector2>(request.Course.Length);
            var widths = new List<float>(request.Course.Length);
            var depths = new List<float>(request.Course.Length);

            var i = 0;
            while (i < request.Course.Length)
            {
                if (!obstructed[i])
                {
                    AppendSource(points, widths, depths, request, i);
                    i++;
                    continue;
                }

                var lo = i;
                while (i < request.Course.Length && obstructed[i])
                    i++;
                var hi = i - 1;

                // A span reaching either end has no authored geometry to route between, and the endpoint itself
                // is load-bearing: it carries the source or the ocean mouth.
                if (lo == 0 || hi == request.Course.Length - 1)
                {
                    error = "obstructed span " + lo + ".." + hi + " touches a course endpoint";
                    return false;
                }

                if (!TryAppendDetour(points, widths, depths, request, hard, apron, lo, hi, out error))
                    return false;
            }

            if (points.Count < 2)
            {
                error = "rerouting left fewer than two control points";
                return false;
            }

            course = new RoutedCourse(points.ToArray(), widths.ToArray(), depths.ToArray());
            return true;
        }

        /// <summary>
        ///     Grows the pad-core wall by the water's swept half-width plus the bank shoulder, so a detour clears
        ///     the whole trench it is about to dig rather than only the pad's own outline.
        /// </summary>
        private static bool[] BuildInflatedHardMask(in RoutingRequest request)
        {
            var field = request.Field;
            var core = request.PadCore;
            if (core == null || core.Length != field.Width * field.Height)
                return new bool[field.Width * field.Height];

            var radiusMeters = Mathf.Max(0f, request.WetHalfWidthMeters) +
                               Mathf.Max(0f, request.BankShoulderMeters);
            var radiusCells = Mathf.CeilToInt(radiusMeters / Mathf.Max(0.01f, field.CellSize));
            if (radiusCells <= 0)
                return core;

            var inflated = new bool[core.Length];
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    if (core[field.Index(x, z)])
                        StampDisc(inflated, field, x, z, radiusCells);
                }
            }

            return inflated;
        }

        /// <summary>Marks every in-grid cell within <paramref name="radiusCells"/> of (x, z), disc-shaped.</summary>
        private static void StampDisc(bool[] mask, LandformField field, int x, int z, int radiusCells)
        {
            var radiusSq = radiusCells * radiusCells;
            for (var dz = -radiusCells; dz <= radiusCells; dz++)
            {
                var nz = z + dz;
                if (nz < 0 || nz >= field.Height)
                    continue;
                for (var dx = -radiusCells; dx <= radiusCells; dx++)
                {
                    var nx = x + dx;
                    if (dx * dx + dz * dz > radiusSq || nx < 0 || nx >= field.Width)
                        continue;
                    mask[field.Index(nx, nz)] = true;
                }
            }
        }

        /// <summary>True when a course control's cell lies inside the inflated pad wall.</summary>
        private static bool IsObstructed(LandformField field, bool[] hard, Vector2 worldXZ)
        {
            var x = Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize);
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return false;
            return hard[field.Index(x, z)];
        }

        private static void AppendSource(
            List<Vector2> points,
            List<float> widths,
            List<float> depths,
            in RoutingRequest request,
            int index)
        {
            points.Add(request.Course[index]);
            widths.Add(request.Widths != null && index < request.Widths.Length ? request.Widths[index] : 0f);
            depths.Add(request.Depths != null && index < request.Depths.Length ? request.Depths[index] : 0f);
        }
    }
}
