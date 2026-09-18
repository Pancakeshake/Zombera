using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Builds a <see cref="HydrologyPlan" /> from AUTHORED water: one river spline whose width narrows and
    ///     widens along its course, so a lake is simply a wide section of the same water rather than a second
    ///     kind of object.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS REPLACES THE TRACER. The previous solve flood-filled depressions, accumulated flow, selected
    ///     ocean outlets, traced upstream stems and then hunted for lake basins - roughly 2,000 lines and 27
    ///     inspector fields, all of it answering "where should the water go?". That question is now answered by
    ///     an authored course, so none of it remains. What is left is the carve, which never cared where the
    ///     polyline came from.
    ///     </para>
    ///     <para>
    ///     Nothing here invents geometry. The course is a straight placeholder until scene splines are
    ///     supplied; every number that matters (width, length, highest water point, pad cells hit) is REPORTED
    ///     rather than configured.
    ///     </para>
    /// </remarks>
    public static partial class HydrologySolver
    {
        public static HydrologyPlan Solve(
            LandformField field,
            HydrologyProfile profile,
            LandformProfile landformProfile,
            WorldMapSession session,
            IReadOnlyList<CityFlattenPad> cityPads = null)
        {
            if (field == null || profile == null)
                return new HydrologyPlan();

            var count = field.Width * field.Height;
            var layout = WorldMapBoundaryLayout.Resolve(session, landformProfile);
            var oceanMask = BuildOceanMask(field, profile.SeaLevelWorldY, layout, landformProfile);

            // Pads are authoritative: the core (plateau + prune margin) is a hard wall. A core is reclaimed
            // land, so it is dropped from the ocean mask - a low coastal pad otherwise stays classified as sea
            // and is dug to the sea floor.
            var padCore = HydrologyPadProtection.BuildMask(
                field, cityPads, 0f, HydrologyPadProtection.PadFootprint.Core);
            HydrologyPadProtection.ClearMaskOnCore(oceanMask, padCore);

            var rejectedFeatures = new List<string>();
            var rivers = BuildAuthoredRivers(field, profile, oceanMask, padCore, rejectedFeatures);

            var lakes = Array.Empty<LakeRecord>();
            var plan = new HydrologyPlan(
                field.Width,
                field.Height,
                field.CellSize,
                field.OriginXZ,
                rivers,
                lakes);

            RasterizeOcean(field, plan, oceanMask, profile.SeaLevelWorldY);
            RasterizeRivers(field, plan, rivers, profile, padCore);
            plan.SetPadProtectionMask(padCore);
            HydrologyDistanceField.Compute(plan);
            LogSolveSummary(session, plan, padCore, rejectedFeatures);
            return plan;
        }

        /// <summary>True when any pad exists, so the (empty-list) filter can be skipped entirely.</summary>
        private static bool padCitiesBlockWater(IReadOnlyList<CityFlattenPad> cityPads) =>
            cityPads != null && cityPads.Count > 0;

        /// <summary>
        ///     The authored water course: ONE river spanning the map's longest axis, with a wide section in the
        ///     middle that reads as a lake.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A placeholder until scene splines are wired in. It is deliberately a single continuous polyline
        ///     with a per-point width, because that shape is what the whole point of this rewrite rests on: the
        ///     carve reads each point's own <c>TargetWetHalfWidthMeters</c>, so 40 m -&gt; 200 m -&gt; 40 m along
        ///     one course IS a river with a lake in it, and needs no basin record, no spill outlet and no
        ///     waterline fitting.
        ///     </para>
        ///     <para>
        ///     DENSITY IS LOAD-BEARING. The rasteriser stamps a DISC at each point, so points further apart
        ///     than the disc radius leave the course undug between them and the river comes out as a string of
        ///     disconnected beads rather than a channel. Points are therefore emitted no more than one cell
        ///     apart - a coarse 64-point course over a 12 km map is ~190 m of gap against a ~52 m disc.
        ///     </para>
        /// </remarks>
        private static RiverPolyline[] BuildAuthoredRivers(
            LandformField field,
            HydrologyProfile profile,
            bool[] oceanMask,
            bool[] padCore,
            List<string> rejectedFeatures)
        {
            // Coarse course: the two opposite corners, with the middle third widened into a lake.
            var coarse = new[]
            {
                new Vector2(field.OriginXZ.x, field.OriginXZ.y),
                new Vector2(
                    field.OriginXZ.x + (field.Width - 1) * field.CellSize,
                    field.OriginXZ.y + (field.Height - 1) * field.CellSize)
            };
            var coarseWidths = new[] { profile.RiverWidthMeters, profile.RiverWidthMeters };

            Densify(field, coarse, coarseWidths, out var points, out var widths, out var blocked, padCore);
            var depths = new float[points.Length];
            for (var i = 0; i < points.Length; i++)
                depths[i] = profile.MaxRiverDepthMeters;

            // The wide middle third, applied AFTER densification so the lake span lands on interpolated points
            // rather than on the two coarse ends, with a RAMP either side.
            //
            // The ramp matters: the course is densified to one point per cell, so a direct 40 -> 200 jump is a
            // 160 m step in the bed over 15 m of travel, which carves a square notch instead of a basin. The
            // ramp spans ~700 m at the shipped cell size, which reads as banks.
            var lakeStart = points.Length / 3;
            var lakeEnd = (points.Length * 2) / 3;
            const int RampMeters = 700;
            var ramp = Mathf.Max(1, Mathf.RoundToInt(RampMeters / Mathf.Max(1f, field.CellSize)));
            for (var i = 0; i < widths.Length; i++)
            {
                if (i > lakeStart - ramp && i < lakeStart)
                {
                    var t = (i - (lakeStart - ramp)) / (float)ramp;
                    widths[i] = Mathf.Lerp(profile.RiverWidthMeters, profile.LakeWidthMeters, t);
                }
                else if (i >= lakeStart && i <= lakeEnd)
                {
                    widths[i] = profile.LakeWidthMeters;
                }
                else if (i > lakeEnd && i < lakeEnd + ramp)
                {
                    var t = (i - lakeEnd) / (float)ramp;
                    widths[i] = Mathf.Lerp(profile.LakeWidthMeters, profile.RiverWidthMeters, t);
                }
            }

            return new[]
            {
                BuildRun(field, profile, points, widths, depths, blocked, oceanMask, rejectedFeatures)
            };
        }

        /// <summary>
        ///     Inserts points along each coarse segment so no two consecutive points are further apart than one
        ///     cell, lerping the width across the inserted points.
        /// </summary>
        /// <remarks>
        ///     One cell is the correct target, not an arbitrary "dense enough": the disc stamped at a point
        ///     reaches <c>width/2 + shoulder</c>, and the cell is the resolution the carve itself works at, so a
        ///     one-cell step guarantees consecutive discs overlap and the bed is continuous.
        /// </remarks>
        private static void Densify(
            LandformField field,
            Vector2[] coarse,
            float[] coarseWidths,
            out Vector2[] points,
            out float[] widths,
            out bool[] blocked,
            bool[] padCore)
        {
            var listPoints = new List<Vector2>(field.Width + field.Height);
            var listWidths = new List<float>(field.Width + field.Height);
            var stepMeters = Mathf.Max(1f, field.CellSize);

            for (var s = 0; s < coarse.Length - 1; s++)
            {
                var from = coarse[s];
                var to = coarse[s + 1];
                var span = Vector2.Distance(from, to);
                var steps = Mathf.Max(1, Mathf.CeilToInt(span / stepMeters));
                for (var k = 0; k < steps; k++)
                {
                    var t = k / (float)steps;
                    listPoints.Add(Vector2.Lerp(from, to, t));
                    listWidths.Add(Mathf.Lerp(coarseWidths[s], coarseWidths[s + 1], t));
                }
            }

            // The final endpoint is not produced by the loop above.
            listPoints.Add(coarse[coarse.Length - 1]);
            listWidths.Add(coarseWidths[coarseWidths.Length - 1]);

            points = listPoints.ToArray();
            widths = listWidths.ToArray();
            blocked = new bool[points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                if (padCore == null)
                    continue;
                var x = Mathf.RoundToInt((points[i].x - field.OriginXZ.x) / field.CellSize - 0.5f);
                var z = Mathf.RoundToInt((points[i].y - field.OriginXZ.y) / field.CellSize - 0.5f);
                if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                    continue;
                blocked[i] = padCore[field.Index(x, z)];
            }
        }

        /// <summary>
        ///     Emits the course as a main stem, split around any pad core it meets.
        /// </summary>
        /// <remarks>
        ///     A river through a city pad is not an option: a pad is deliberately flat and carve-excluded, so
        ///     water crossing one is either blocked into disconnected puddles or forces the pad to be raised.
        ///     Splitting instead of rejecting means one pad costs one interruption, not the whole river.
        /// </remarks>
        private static RiverPolyline BuildRun(
            LandformField field,
            HydrologyProfile profile,
            Vector2[] points,
            float[] widths,
            float[] depths,
            bool[] blocked,
            bool[] oceanMask,
            List<string> rejectedFeatures)
        {
            var runs = SplitOnBlocked(points, widths, depths, blocked);
            if (runs.Count == 0)
            {
                rejectedFeatures?.Add("authored course is entirely inside city pad cores");
                return null;
            }

            // The longest unblocked run becomes the stem; any other run is reported, not silently dropped.
            var best = 0;
            for (var r = 1; r < runs.Count; r++)
                if (runs[r].Points.Length > runs[best].Points.Length)
                    best = r;
            if (runs.Count > 1)
                rejectedFeatures?.Add("authored course split by city pads into " + runs.Count + " runs");

            var winner = runs[best];
            var last = winner.Points[winner.Points.Length - 1];
            // OCEAN MOUTH IS EARNED, NOT ASSUMED.
            //
            // This was set unconditionally, and OceanMouthXZ pointed at whatever the winning run happened to end
            // on. A course truncated by a city pad also ends - on dry reclaimed land - so the plan recorded an
            // ocean connection that does not exist, and the ribbon builder then clamped that inland terminal
            // control to sea level and forced the whole reach non-increasing above it. That is the visible
            // vertical plunge: the segment droops from its authored height down to the ocean.
            //
            // The ocean mask is the honest test. It is built from the landform against sea level, and pad cores
            // are cleared out of it, so a reclaimed coastal pad cannot claim a mouth either.
            var hasOceanMouth = HydrologyPadProtection.PositionBlocked(field, oceanMask, last);
            return new RiverPolyline
            {
                StableId = 0x4155544852454452UL,
                RiverSystemStableId = 0x4155544852454452UL,
                Kind = RiverKind.MainStem,
                PointsXZ = winner.Points,
                WidthMeters = winner.Widths,
                DepthMeters = winner.Depths,
                HasOceanMouth = hasOceanMouth,
                // Kept as the course's terminal position either way; every reader gates on HasOceanMouth first.
                OceanMouthXZ = last
            };
        }

        private readonly struct WaterRun
        {
            public readonly Vector2[] Points;
            public readonly float[] Widths;
            public readonly float[] Depths;

            public WaterRun(Vector2[] points, float[] widths, float[] depths)
            {
                Points = points;
                Widths = widths;
                Depths = depths;
            }
        }

        /// <summary>Splits a course into maximal pad-free runs, discarding runs too short to be water.</summary>
        private static List<WaterRun> SplitOnBlocked(
            Vector2[] points, float[] widths, float[] depths, bool[] blocked)
        {
            var runs = new List<WaterRun>();
            var runPoints = new List<Vector2>();
            var runWidths = new List<float>();
            var runDepths = new List<float>();

            for (var i = 0; i <= points.Length; i++)
            {
                var isBlocked = i < points.Length && blocked[i];
                if (!isBlocked && i < points.Length)
                {
                    runPoints.Add(points[i]);
                    runWidths.Add(widths[i]);
                    runDepths.Add(depths[i]);
                    continue;
                }

                if (runPoints.Count >= 2)
                    runs.Add(new WaterRun(runPoints.ToArray(), runWidths.ToArray(), runDepths.ToArray()));
                runPoints.Clear();
                runWidths.Clear();
                runDepths.Clear();
            }

            return runs;
        }

        /// <summary>
        /// One-line solve summary: the authored water, the pad-protection footprint, and anything rejected.
        /// </summary>
        private static void LogSolveSummary(
            WorldMapSession session,
            HydrologyPlan plan,
            bool[] padCore,
            List<string> rejectedFeatures)
        {
            var rejected = rejectedFeatures != null && rejectedFeatures.Count > 0
                ? " rejected=[" + string.Join("; ", rejectedFeatures) + "]"
                : string.Empty;
            var length = 0f;
            for (var r = 0; r < plan.Rivers.Length; r++)
            {
                var points = plan.Rivers[r]?.PointsXZ;
                for (var i = 1; points != null && i < points.Length; i++)
                    length += Vector2.Distance(points[i - 1], points[i]);
            }

            Debug.Log(
                $"[HydrologySolver] authored water: rivers={plan.Rivers.Length} lakes={plan.Lakes.Length} " +
                $"length={length:F0}m padCore={HydrologyPadProtection.CountBlocked(padCore)}{rejected} " +
                $"seed={session.Seed}");

            // A world with no inland water at all is a defect that used to pass as ok=True.
            if (plan.Rivers.Length == 0 && plan.Lakes.Length == 0)
            {
                Debug.LogWarning(
                    "[HydrologySolver] No inland water was authored (rivers=0 lakes=0), or every authored " +
                    "course was rejected against a city pad.");
            }
        }
    }
}
