// Shared measurements used by the scenarios: slope, core statistics, touched lots.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Landscaping;

namespace Zombera.LandscapingLab.World
{
    internal static class ScenarioSupport
    {
        public static float MaxSlopeDegrees(HeightPatch patch)
        {
            double max = 0.0;
            int width = patch.Width;
            for (int z = 0; z < patch.Height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = z * width + x;
                    if (x + 1 < width) max = Math.Max(max, Slope(patch.Metres[i], patch.Metres[i + 1]));
                    if (z + 1 < patch.Height) max = Math.Max(max, Slope(patch.Metres[i], patch.Metres[i + width]));
                }
            }

            return (float)max;
        }

        private static double Slope(double a, double b)
        {
            double gradient = Math.Abs(a - b) / LandscapeConstants.SamplePitch;
            return Math.Atan(gradient) * 180.0 / Math.PI;
        }

        public static double VarianceCore(HeightPatch patch, float[] weights)
        {
            double sum = 0.0;
            double squares = 0.0;
            int count = 0;
            for (int i = 0; i < patch.SampleCount; i++)
            {
                if (weights[i] < Ops.CoreWeightThreshold) continue;
                double h = patch.Metres[i];
                sum += h;
                squares += h * h;
                count++;
            }

            if (count == 0) return 0.0;
            double mean = sum / count;
            return squares / count - mean * mean;
        }

        public static int CoreCount(float[] weights)
        {
            int count = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] >= Ops.CoreWeightThreshold) count++;
            }

            return count;
        }

        public static float MaxCoreDeviation(HeightPatch patch, float[] weights, float target)
        {
            float max = 0f;
            for (int i = 0; i < patch.SampleCount; i++)
            {
                if (weights[i] < Ops.CoreWeightThreshold) continue;
                float value = Math.Abs(patch.Metres[i] - target);
                if (value > max) max = value;
            }

            return max;
        }

        public static List<int> LotsTouched(WorldData world, HeightPatch patch, float[] weights, int limit)
        {
            float minX = (float)(patch.OriginX * WorldData.Pitch);
            float minZ = (float)(patch.OriginZ * WorldData.Pitch);
            float maxX = minX + (patch.Width - 1) * WorldData.Pitch;
            float maxZ = minZ + (patch.Height - 1) * WorldData.Pitch;
            var ids = new List<int>();
            foreach (LotRecord lot in world.LotsNear(minX, minZ, maxX, maxZ, 0f))
            {
                if (TouchCount(patch, weights, lot) == 0) continue;
                ids.Add(lot.Id);
                if (ids.Count >= limit) break;
            }

            ids.Sort();
            return ids;
        }

        private static int TouchCount(HeightPatch patch, float[] weights, LotRecord lot)
        {
            int x0 = (int)Math.Ceiling((lot.X - patch.OriginX * WorldData.Pitch) / WorldData.Pitch);
            int z0 = (int)Math.Ceiling((lot.Z - patch.OriginZ * WorldData.Pitch) / WorldData.Pitch);
            int x1 = (int)Math.Floor((lot.X + lot.Width - patch.OriginX * WorldData.Pitch) / WorldData.Pitch);
            int z1 = (int)Math.Floor((lot.Z + lot.Height - patch.OriginZ * WorldData.Pitch) / WorldData.Pitch);
            x0 = Math.Max(0, x0);
            z0 = Math.Max(0, z0);
            x1 = Math.Min(patch.Width - 1, x1);
            z1 = Math.Min(patch.Height - 1, z1);
            int count = 0;
            for (int z = z0; z <= z1; z++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    if (weights[z * patch.Width + x] > 0f) count++;
                }
            }

            return count;
        }

        public static string LotsText(List<int> ids, int total)
        {
            if (ids.Count == 0) return "lotsTouched=0";
            string list = string.Join(",", ids.ConvertAll(id => id.ToString(CultureInfo.InvariantCulture)));
            return "lotsTouched=" + total.ToString(CultureInfo.InvariantCulture) + " ids=" + list
                 + (total > ids.Count ? ",..." : string.Empty);
        }

        public static float[] WeightsInside(float[] proposed)
        {
            var weights = new float[proposed.Length];
            for (int i = 0; i < proposed.Length; i++)
            {
                weights[i] = proposed[i] == 0f ? 0f : 1f;
            }

            return weights;
        }

        public static bool MaskZeroUnderWeights(ProtectionMask mask, float[] weights, float weightThreshold)
        {
            if (mask == null) return true;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] > weightThreshold && mask.GetBlend(i) > 0f) return false;
            }

            return true;
        }
    }
}
