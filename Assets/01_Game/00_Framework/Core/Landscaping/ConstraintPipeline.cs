// Fixed constraint order: (1) protection mask, (2) cumulative clamp vs the
// BASELINE patch, (3) two-pass 4-neighbour slope relaxation, (4) 1 mm quantise.
using System;

namespace Zombera.Landscaping
{
    public readonly struct ConstraintLimits
    {
        public readonly float MaxDepth;
        public readonly float MaxHeight;
        public readonly float MaxSlopeDegrees;
        public readonly int SlopePasses;

        public ConstraintLimits(float maxDepth, float maxHeight,
                                float maxSlopeDegrees = LandscapeConstants.MaxSlopeDegrees,
                                int slopePasses = 2)
        {
            MaxDepth = maxDepth < 0f ? 0f : maxDepth;
            MaxHeight = maxHeight < 0f ? 0f : maxHeight;
            MaxSlopeDegrees = maxSlopeDegrees < 0f ? 0f : maxSlopeDegrees;
            SlopePasses = slopePasses < 1 ? 1 : slopePasses;
        }

        public static ConstraintLimits Default()
        {
            return new ConstraintLimits(2f, 2f, LandscapeConstants.MaxSlopeDegrees, 2);
        }
    }

    public struct ConstraintStats
    {
        public int MaskedSamples;
        public int ClampedSamples;
        public int SlopeAdjustedSamples;
        public int TouchedSamples;
    }

    public static class ConstraintPipeline
    {
        /// <summary>
        /// Applies the pipeline and writes this pass's committed incremental delta.
        /// <paramref name="weights"/> is the brush weight buffer; the mask is applied
        /// in place here, so pass brush weights rather than protection-applied weights.
        /// </summary>
        public static void Apply(HeightPatch baseline, HeightPatch current, float[] proposedDelta,
                                 float[] weights, ProtectionMask mask, in ConstraintLimits limits,
                                 float[] committedDelta, out ConstraintStats stats)
        {
            Validate(baseline, current, proposedDelta, weights, committedDelta);
            stats = default;
            int count = baseline.SampleCount;
            var cumulative = new float[count];
            float maxDepth = limits.MaxDepth;
            float maxHeight = limits.MaxHeight;

            for (int i = 0; i < count; i++)
            {
                float protect = mask != null ? mask.GetBlend(i) : 0f;
                float effectiveWeight = weights[i] * (1f - protect);
                weights[i] = effectiveWeight;
                if (protect > 0f)
                {
                    stats.MaskedSamples++;
                }

                float previous = current.Metres[i] - baseline.Metres[i];
                if (effectiveWeight <= 0f)
                {
                    cumulative[i] = previous;
                    continue;
                }

                float target = previous + proposedDelta[i] * (1f - protect);
                if (target < -maxDepth)
                {
                    target = -maxDepth;
                    stats.ClampedSamples++;
                }
                else if (target > maxHeight)
                {
                    target = maxHeight;
                    stats.ClampedSamples++;
                }

                cumulative[i] = target;
            }

            RelaxSlope(baseline, weights, limits, cumulative, ref stats);
            Quantise(current, baseline, cumulative, committedDelta, ref stats);
        }

        /// <summary>Maximum height difference between adjacent samples for a slope limit.</summary>
        public static float MaxStepMeters(float maxSlopeDegrees)
        {
            double radians = maxSlopeDegrees * Math.PI / 180.0;
            return (float)(Math.Tan(radians) * LandscapeConstants.SamplePitchDouble);
        }

        private static void RelaxSlope(HeightPatch baseline, float[] weights, in ConstraintLimits limits,
                                       float[] cumulative, ref ConstraintStats stats)
        {
            float maxStep = MaxStepMeters(limits.MaxSlopeDegrees);
            int width = baseline.Width;
            int height = baseline.Height;
            float[] baseHeights = baseline.Metres;
            for (int pass = 0; pass < limits.SlopePasses; pass++)
            {
                for (int z = 0; z < height; z++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        RelaxSample(baseHeights, weights, limits, cumulative, maxStep,
                                    width, height, x, z, ref stats);
                    }
                }
            }
        }

        private static void RelaxSample(float[] baseHeights, float[] weights, in ConstraintLimits limits,
                                        float[] cumulative, float maxStep, int width, int height,
                                        int x, int z, ref ConstraintStats stats)
        {
            int index = z * width + x;
            if (weights[index] <= 0f)
            {
                return;
            }

            float lower = float.NegativeInfinity;
            float upper = float.PositiveInfinity;
            if (x > 0)
            {
                Include(baseHeights[index - 1] + cumulative[index - 1], maxStep, ref lower, ref upper);
            }

            if (x < width - 1)
            {
                Include(baseHeights[index + 1] + cumulative[index + 1], maxStep, ref lower, ref upper);
            }

            if (z > 0)
            {
                Include(baseHeights[index - width] + cumulative[index - width], maxStep, ref lower, ref upper);
            }

            if (z < height - 1)
            {
                Include(baseHeights[index + width] + cumulative[index + width], maxStep, ref lower, ref upper);
            }

            float heightNow = baseHeights[index] + cumulative[index];
            float relaxed = ClampToInterval(heightNow, lower, upper);
            if (relaxed == heightNow)
            {
                return;
            }

            float value = relaxed - baseHeights[index];
            if (value < -limits.MaxDepth)
            {
                value = -limits.MaxDepth;
            }
            else if (value > limits.MaxHeight)
            {
                value = limits.MaxHeight;
            }

            cumulative[index] = value;
            stats.SlopeAdjustedSamples++;
        }

        private static void Include(float neighbourHeight, float maxStep, ref float lower, ref float upper)
        {
            float high = neighbourHeight + maxStep;
            if (high < upper)
            {
                upper = high;
            }

            float low = neighbourHeight - maxStep;
            if (low > lower)
            {
                lower = low;
            }
        }

        private static float ClampToInterval(float value, float lower, float upper)
        {
            if (lower > upper)
            {
                return 0.5f * (lower + upper);
            }

            if (value > upper)
            {
                return upper;
            }

            if (value < lower)
            {
                return lower;
            }

            return value;
        }

        private static void Quantise(HeightPatch current, HeightPatch baseline, float[] cumulative,
                                     float[] committedDelta, ref ConstraintStats stats)
        {
            int count = cumulative.Length;
            for (int i = 0; i < count; i++)
            {
                float previous = current.Metres[i] - baseline.Metres[i];
                int previousMm = ToMillimetres(previous);
                int cumulativeMm = ToMillimetres(cumulative[i]);
                int deltaMm = cumulativeMm - previousMm;
                committedDelta[i] = deltaMm * 0.001f;
                if (deltaMm != 0)
                {
                    stats.TouchedSamples++;
                }
            }
        }

        private static int ToMillimetres(float metres)
        {
            return (int)Math.Round((double)metres * 1000.0, MidpointRounding.AwayFromZero);
        }

        private static void Validate(HeightPatch baseline, HeightPatch current, float[] proposedDelta,
                                     float[] weights, float[] committedDelta)
        {
            if (baseline == null)
            {
                throw new ArgumentNullException(nameof(baseline));
            }

            if (current == null)
            {
                throw new ArgumentNullException(nameof(current));
            }

            if (proposedDelta == null)
            {
                throw new ArgumentNullException(nameof(proposedDelta));
            }

            if (weights == null)
            {
                throw new ArgumentNullException(nameof(weights));
            }

            if (committedDelta == null)
            {
                throw new ArgumentNullException(nameof(committedDelta));
            }

            if (baseline.Width != current.Width || baseline.Height != current.Height ||
                baseline.OriginX != current.OriginX || baseline.OriginZ != current.OriginZ)
            {
                throw new ArgumentException("Baseline and current patches must match.");
            }

            int count = baseline.SampleCount;
            if (proposedDelta.Length < count || weights.Length < count || committedDelta.Length < count)
            {
                throw new ArgumentException("Constraint buffers are too small.");
            }
        }
    }
}
