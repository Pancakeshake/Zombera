// Per-sample delta for raise / lower / flatten / smooth (PLAN 2.3). No allocation:
// the caller owns the weight and delta buffers.
using System;

namespace Zombera.Landscaping
{
    public static class Ops
    {
        public const float CoreWeightThreshold = 0.999f;

        public static void ComputeDelta(LandscapeOp op, in OpParams parameters, HeightPatch current,
                                        float[] weights, float[] delta)
        {
            if (current == null)
            {
                throw new ArgumentNullException(nameof(current));
            }

            if (weights == null)
            {
                throw new ArgumentNullException(nameof(weights));
            }

            if (delta == null)
            {
                throw new ArgumentNullException(nameof(delta));
            }

            int count = current.SampleCount;
            if (weights.Length < count || delta.Length < count)
            {
                throw new ArgumentException("Weight or delta buffer is too small.");
            }

            switch (op)
            {
                case LandscapeOp.Raise:
                    FillRaise(current, Math.Abs(parameters.Amount), weights, delta);
                    break;
                case LandscapeOp.Lower:
                    FillRaise(current, -Math.Abs(parameters.Amount), weights, delta);
                    break;
                case LandscapeOp.Flatten:
                    FillFlatten(current, parameters, weights, delta);
                    break;
                case LandscapeOp.Smooth:
                    FillSmooth(current, parameters.Strength, weights, delta);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(op));
            }
        }

        /// <summary>Mean of the sample heights where the brush weight is effectively 1.</summary>
        public static float AutoFlattenTarget(HeightPatch current, float[] weights)
        {
            if (current == null)
            {
                throw new ArgumentNullException(nameof(current));
            }

            if (weights == null)
            {
                throw new ArgumentNullException(nameof(weights));
            }

            int count = current.SampleCount;
            if (weights.Length < count)
            {
                throw new ArgumentException("Weight buffer is too small.", nameof(weights));
            }

            float[] heights = current.Metres;
            double coreSum = 0.0;
            int coreCount = 0;
            double allSum = 0.0;
            int allCount = 0;
            for (int i = 0; i < count; i++)
            {
                float weight = weights[i];
                if (weight <= 0f)
                {
                    continue;
                }

                allSum += heights[i];
                allCount++;
                if (weight >= CoreWeightThreshold)
                {
                    coreSum += heights[i];
                    coreCount++;
                }
            }

            if (coreCount > 0)
            {
                return (float)(coreSum / coreCount);
            }

            if (allCount > 0)
            {
                return (float)(allSum / allCount);
            }

            return heights[count / 2];
        }

        private static void FillRaise(HeightPatch current, float amount, float[] weights, float[] delta)
        {
            int count = current.SampleCount;
            for (int i = 0; i < count; i++)
            {
                delta[i] = amount * weights[i];
            }
        }

        private static void FillFlatten(HeightPatch current, in OpParams parameters,
                                        float[] weights, float[] delta)
        {
            float target = parameters.HasTarget
                ? parameters.TargetHeight
                : AutoFlattenTarget(current, weights);
            float[] heights = current.Metres;
            int count = current.SampleCount;
            for (int i = 0; i < count; i++)
            {
                delta[i] = (target - heights[i]) * weights[i];
            }
        }

        private static void FillSmooth(HeightPatch current, float strength, float[] weights, float[] delta)
        {
            float[] heights = current.Metres;
            int width = current.Width;
            int height = current.Height;
            for (int z = 0; z < height; z++)
            {
                int z0 = z > 0 ? z - 1 : 0;
                int z2 = z < height - 1 ? z + 1 : height - 1;
                for (int x = 0; x < width; x++)
                {
                    int x0 = x > 0 ? x - 1 : 0;
                    int x2 = x < width - 1 ? x + 1 : width - 1;
                    double sum = heights[z0 * width + x0] + heights[z0 * width + x] + heights[z0 * width + x2]
                               + heights[z * width + x0] + heights[z * width + x] + heights[z * width + x2]
                               + heights[z2 * width + x0] + heights[z2 * width + x] + heights[z2 * width + x2];
                    int index = z * width + x;
                    float blur = (float)(sum / 9.0);
                    delta[index] = (blur - heights[index]) * weights[index] * strength;
                }
            }
        }
    }
}
