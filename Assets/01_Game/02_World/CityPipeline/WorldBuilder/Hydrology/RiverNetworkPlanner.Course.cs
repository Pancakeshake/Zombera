using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Turns a grid flow path into a river course: remove the 8-direction staircase, resample at a fixed
    ///     spacing, and add a lateral meander whose amplitude falls as the local slope steepens.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     SLOPE-SCALED, NOT UNIFORM. A river on a gentle floodplain swings widely; the same discharge in a
    ///     mountain reach is confined to a narrow, straighter channel. Amplitude is therefore interpolated from
    ///     the height change measured over a short window of the course itself, so the meander follows the local
    ///     reach instead of one profile-wide number.
    ///     </para>
    ///     <para>
    ///     THE ENDS DO NOT MOVE. The meander envelope is zero at both controls, so the trailhead source and the
    ///     mouth stay exactly on the flow path the router and the mouth resolver expect.
    ///     </para>
    /// </remarks>
    internal static class RiverNetworkCourse
    {
        /// <summary>Meander wavelength on gentle ground, in metres.</summary>
        private const float MeanderWavelengthMeters = 400f;

        /// <summary>Amplitude on flat ground, in metres. Disabled for guides; the routed course is meandered.</summary>
        private const float MeanderMaxAmplitudeMeters = 0f;

        /// <summary>
        ///     Authored mountain courses keep their steep upper reach straight and meander on the valley floor;
        ///     half the course is therefore a fade-in.
        /// </summary>
        private const float AuthoredSourceRampFraction = 0.5f;

        /// <summary>A bend may step this far up or down the bank. Wider than the flow-derived value because the
        ///     authored courses follow real valley floors, not a D8 staircase.</summary>
        private const float AuthoredMeanderCrossSlopeMeters = 1f;

        /// <summary>Amplitude floor: a steep reach stays straight rather than carving a switchback.</summary>
        private const float MeanderMinAmplitudeMeters = 0f;

        /// <summary>Slope at which the meander is reduced to its floor.</summary>
        private const float MeanderSlopeReference = 0.15f;

        /// <summary>
        ///     Share of the course at the source where the meander fades to zero. Longer than the mouth ramp:
        ///     headwater reaches are the steepest and most constricted, so a bend there is what cut the bank.
        /// </summary>
        private const float MeanderSourceRampFraction = 0.2f;

        /// <summary>Share of the course at the mouth where the meander fades to zero.</summary>
        private const float MeanderMouthRampFraction = 0.1f;

        /// <summary>Resample spacing as a multiple of the terrain cell, so a bend spans several cells.</summary>
        private const float CourseSpacingCells = 2.5f;

        /// <summary>A lateral bend may not step this far up or down the bank, in metres.</summary>
        private const float MaxMeanderCrossSlopeMeters = 0.4f;

        public static List<Vector2> MeanderRiver(List<Vector2> source, RiverNetworkFlow flow, int seed, int phase)
        {
            if (source == null || source.Count < 3 || flow == null || MeanderMaxAmplitudeMeters <= 0f)
                return source ?? new List<Vector2>();

            var smoothed = Smooth(source, 2);
            var spacing = Mathf.Max(flow.Field.CellSize, flow.Field.CellSize * CourseSpacingCells);
            var resampled = Resample(smoothed, spacing);
            if (resampled.Count < 5)
                return resampled;

            var result = new List<Vector2>(resampled.Count);
            var seedPhase = (seed % 6283) * 0.001f + phase * 0.017f;
            var total = MeasureLength(resampled);
            if (total < 1f)
                return resampled;

            var ramp = Mathf.Max(1, Mathf.RoundToInt(resampled.Count * AuthoredSourceRampFraction));
            var mouthRamp = Mathf.Max(1, Mathf.RoundToInt(resampled.Count * MeanderMouthRampFraction));
            var lastIndex = resampled.Count - 1;
            var distance = 0f;
            result.Add(resampled[0]);
            for (var i = 1; i < lastIndex; i++)
            {
                distance += Vector2.Distance(resampled[i - 1], resampled[i]);
                var fraction = distance / total;
                var tangent = resampled[Mathf.Min(lastIndex, i + 1)] - resampled[Mathf.Max(0, i - 1)];
                if (tangent.sqrMagnitude < 0.0001f)
                {
                    result.Add(resampled[i]);
                    continue;
                }

                var slope = MeasureSlope(flow, resampled, i);
                var gentle = Mathf.Clamp01(1f - slope / MeanderSlopeReference);
                var amplitude = Mathf.Lerp(MeanderMinAmplitudeMeters, MeanderMaxAmplitudeMeters, gentle);
                var envelope = EndEnvelope(i, lastIndex, ramp, mouthRamp);
                var wave = Mathf.Sin(2f * Mathf.PI * distance / MeanderWavelengthMeters + seedPhase);
                // A second, slower envelope keeps the bends from reading as a machine-cut sine.
                wave *= 0.7f + 0.3f * Mathf.Sin(distance * 0.0013f + seedPhase * 1.7f);
                var normal = new Vector2(-tangent.y, tangent.x).normalized;
                var offset = normal * (amplitude * envelope * wave);
                result.Add(KeepOnLand(resampled[i] + offset, resampled[i], flow));
            }

            result.Add(resampled[lastIndex]);
            return result;
        }

        /// <summary>
        ///     Meanders an authored course. Same slope scaling as the flow-derived one, but the ground comes
        ///     straight from the landform, because an authored course has no D8 flow graph behind it.
        /// </summary>
        public static List<Vector2> MeanderAuthored(
            List<Vector2> source, LandformField field, bool[] padCore, float seaLevel, int seed, int phase)
        {
            if (source == null || source.Count < 3 || field == null || MeanderMaxAmplitudeMeters <= 0f)
                return source ?? new List<Vector2>();

            var smoothed = Smooth(source, 2);
            var spacing = Mathf.Max(field.CellSize, field.CellSize * CourseSpacingCells);
            var resampled = Resample(smoothed, spacing);
            if (resampled.Count < 5)
                return resampled;

            var result = new List<Vector2>(resampled.Count);
            var seedPhase = (seed % 6283) * 0.001f + phase * 0.017f;
            var total = MeasureLength(resampled);
            if (total < 1f)
                return resampled;

            var ramp = Mathf.Max(1, Mathf.RoundToInt(resampled.Count * AuthoredSourceRampFraction));
            var mouthRamp = Mathf.Max(1, Mathf.RoundToInt(resampled.Count * MeanderMouthRampFraction));
            var lastIndex = resampled.Count - 1;
            var distance = 0f;
            result.Add(resampled[0]);
            for (var i = 1; i < lastIndex; i++)
            {
                distance += Vector2.Distance(resampled[i - 1], resampled[i]);
                var tangent = resampled[Mathf.Min(lastIndex, i + 1)] - resampled[Mathf.Max(0, i - 1)];
                if (tangent.sqrMagnitude < 0.0001f)
                {
                    result.Add(resampled[i]);
                    continue;
                }

                var slope = FieldSlope(field, resampled, i);
                var gentle = Mathf.Clamp01(1f - slope / MeanderSlopeReference);
                var amplitude = Mathf.Lerp(MeanderMinAmplitudeMeters, MeanderMaxAmplitudeMeters, gentle);
                var envelope = EndEnvelope(i, lastIndex, ramp, mouthRamp);
                var wave = Mathf.Sin(2f * Mathf.PI * distance / MeanderWavelengthMeters + seedPhase);
                wave *= 0.7f + 0.3f * Mathf.Sin(distance * 0.0013f + seedPhase * 1.7f);
                var normal = new Vector2(-tangent.y, tangent.x).normalized;
                var offset = normal * (amplitude * envelope * wave);
                result.Add(KeepAuthoredOnLand(field, padCore, seaLevel, resampled[i] + offset, resampled[i]));
            }

            result.Add(resampled[lastIndex]);
            return result;
        }

        private static float FieldSlope(LandformField field, List<Vector2> points, int index)
        {
            var from = Mathf.Max(0, index - 3);
            var to = Mathf.Min(points.Count - 1, index + 3);
            var distance = 0f;
            for (var i = from + 1; i <= to; i++)
                distance += Vector2.Distance(points[i - 1], points[i]);
            if (distance <= 0.01f)
                return 0f;
            return Mathf.Abs(GroundAt(field, points[to]) - GroundAt(field, points[from])) / distance;
        }

        private static float GroundAt(LandformField field, Vector2 point)
        {
            var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return 0f;
            return field.WorldHeights[z * field.Width + x];
        }

        private static Vector2 KeepAuthoredOnLand(
            LandformField field, bool[] padCore, float seaLevel, Vector2 candidate, Vector2 fallback)
        {
            if (IsPad(field, padCore, fallback))
                return fallback;
            // A bend across a slope lifts the water surface over the ground it left; keep the channel on the
            // floodplain instead of carving the bank.
            if (Mathf.Abs(GroundAt(field, candidate) - GroundAt(field, fallback)) > AuthoredMeanderCrossSlopeMeters)
                return fallback;
            if (IsLand(field, seaLevel, candidate))
                return candidate;
            var half = Vector2.Lerp(fallback, candidate, 0.5f);
            return IsLand(field, seaLevel, half) ? half : fallback;
        }

        private static bool IsLand(LandformField field, float seaLevel, Vector2 point) =>
            GroundAt(field, point) > seaLevel + 0.5f;

        private static bool IsPad(LandformField field, bool[] padCore, Vector2 point)
        {
            if (padCore == null)
                return false;
            var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return false;
            var cell = z * field.Width + x;
            return cell < padCore.Length && padCore[cell];
        }

        private static float EndEnvelope(int index, int lastIndex, int sourceRamp, int mouthRamp)        {
            if (index >= lastIndex - mouthRamp)
                return Mathf.Clamp01((lastIndex - index) / (float)mouthRamp);
            if (index <= sourceRamp)
                return Mathf.Clamp01(index / (float)sourceRamp);
            return 1f;
        }

        private static float MeasureSlope(RiverNetworkFlow flow, List<Vector2> points, int index)
        {
            var from = Mathf.Max(0, index - 3);
            var to = Mathf.Min(points.Count - 1, index + 3);
            var distance = 0f;
            for (var i = from + 1; i <= to; i++)
                distance += Vector2.Distance(points[i - 1], points[i]);
            if (distance <= 0.01f)
                return 0f;
            return Mathf.Abs(flow.GroundAt(points[to]) - flow.GroundAt(points[from])) / distance;
        }

        /// <summary>
        ///     Keeps a meander bend on land. A bend that would enter the sea (or leave the grid) is pulled back
        ///     toward the flow path rather than dropped, because dropping it would straighten the reach again.
        ///     Inside a settlement pad the flow path itself is returned, so the channel stays a single strand.
        /// </summary>
        private static Vector2 KeepOnLand(Vector2 candidate, Vector2 fallback, RiverNetworkFlow flow)
        {
            if (flow.IsPad(fallback))
                return fallback;
            if (Mathf.Abs(flow.GroundAt(candidate) - flow.GroundAt(fallback)) > MaxMeanderCrossSlopeMeters)
                return fallback;
            if (IsLand(flow, candidate))
                return candidate;
            var half = Vector2.Lerp(fallback, candidate, 0.5f);
            return IsLand(flow, half) ? half : fallback;
        }

        private static bool IsLand(RiverNetworkFlow flow, Vector2 point)
        {
            var cell = flow.CellAt(point);
            return cell >= 0 && !flow.IsOcean(cell);
        }

        private static List<Vector2> Smooth(List<Vector2> points, int passes)
        {
            var current = new List<Vector2>(points);
            for (var pass = 0; pass < passes; pass++)
            {
                var next = new List<Vector2>(current.Count) { current[0] };
                for (var i = 1; i < current.Count - 1; i++)
                    next.Add(current[i - 1] * 0.25f + current[i] * 0.5f + current[i + 1] * 0.25f);
                next.Add(current[current.Count - 1]);
                current = next;
            }

            return current;
        }

        private static List<Vector2> Resample(List<Vector2> points, float spacing)
        {
            var result = new List<Vector2> { points[0] };
            var sinceLast = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var from = points[i - 1];
                var to = points[i];
                var segment = Vector2.Distance(from, to);
                if (segment < 0.0001f)
                    continue;
                var position = 0f;
                while (sinceLast + (segment - position) >= spacing)
                {
                    position += spacing - sinceLast;
                    result.Add(Vector2.Lerp(from, to, position / segment));
                    sinceLast = 0f;
                }

                sinceLast += segment - position;
            }

            var last = points[points.Count - 1];
            if (Vector2.Distance(result[result.Count - 1], last) > 0.01f)
                result.Add(last);
            return result;
        }

        private static float MeasureLength(List<Vector2> points)
        {
            var length = 0f;
            for (var i = 1; i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }

        /// <summary>
        ///     Declared width per control: narrow at the source, widening downstream, and - on a trunk - opening
        ///     into an estuary over the last tenth of the course. The mouth is 2.2x the authored width so the
        ///     estuary reads as a funnel rather than a constant ribbon.
        /// </summary>
        public static float[] BuildWidths(HydrologyProfile profile, int count, bool estuary)
        {
            var widths = new float[Mathf.Max(0, count)];
            if (widths.Length == 0)
                return widths;
            var riverWidth = profile.RiverWidthMeters;
            var last = Mathf.Max(1, widths.Length - 1);
            var estuaryStart = 1f - EstuaryLengthFraction;
            for (var i = 0; i < widths.Length; i++)
            {
                var t = i / (float)last;
                widths[i] = estuary
                    ? riverWidth * Mathf.Lerp(0.72f, 1f, t)
                    : riverWidth * Mathf.Lerp(0.42f, 0.68f, t);
                if (!estuary || t <= estuaryStart)
                    continue;
                var estuaryT = Mathf.Clamp01((t - estuaryStart) / EstuaryLengthFraction);
                widths[i] = Mathf.Lerp(widths[i], riverWidth * EstuaryWidthFactor, estuaryT * estuaryT);
            }

            return widths;
        }

        public static float[] BuildDepths(HydrologyProfile profile, int count, bool trunk)
        {
            var depths = new float[Mathf.Max(0, count)];
            if (depths.Length == 0)
                return depths;
            var min = profile.MinRiverDepthMeters;
            var max = profile.MaxRiverDepthMeters;
            var last = Mathf.Max(1, depths.Length - 1);
            for (var i = 0; i < depths.Length; i++)
            {
                var t = i / (float)last;
                depths[i] = Mathf.Lerp(min, max, trunk ? Mathf.Lerp(0.15f, 1f, t) : t * 0.6f);
            }

            return depths;
        }

        private const float EstuaryLengthFraction = 0.12f;
        private const float EstuaryWidthFactor = 2.2f;
    }
}
