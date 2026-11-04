// Lattice-exact cut / fill volume from a signed delta buffer (metres).
using System;

namespace Zombera.Landscaping
{
    public readonly struct VolumeResult
    {
        public readonly float CutM3;
        public readonly float FillM3;
        public readonly float MovedM3;

        public VolumeResult(float cutM3, float fillM3)
        {
            CutM3 = cutM3;
            FillM3 = fillM3;
            MovedM3 = cutM3 + fillM3;
        }

        public float NetM3 => FillM3 - CutM3;
    }

    public static class VolumeMeter
    {
        public static VolumeResult Measure(float[] delta)
        {
            if (delta == null)
            {
                throw new ArgumentNullException(nameof(delta));
            }

            return Measure(delta, 0, delta.Length);
        }

        public static VolumeResult Measure(float[] delta, int offset, int count)
        {
            if (delta == null)
            {
                throw new ArgumentNullException(nameof(delta));
            }

            if (offset < 0 || count < 0 || offset + count > delta.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            double cut = 0.0;
            double fill = 0.0;
            for (int i = 0; i < count; i++)
            {
                float value = delta[offset + i];
                if (value < 0f)
                {
                    cut -= value;
                }
                else
                {
                    fill += value;
                }
            }

            return new VolumeResult((float)(cut * LandscapeConstants.SampleArea),
                                    (float)(fill * LandscapeConstants.SampleArea));
        }
    }
}
