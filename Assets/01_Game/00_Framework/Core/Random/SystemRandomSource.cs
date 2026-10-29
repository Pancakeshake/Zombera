// Seeded System.Random wrapper: one instance per shooter, allocation-free per draw.
using System;

namespace Zombera.Core
{
    public sealed class SystemRandomSource : IRandomSource
    {
        private const int BucketCount = 1 << 24;
        private const float BucketScale = 1f / BucketCount;

        private readonly Random _random;

        public SystemRandomSource(int seed)
        {
            _random = new Random(seed);
        }

        public float NextFloat01()
        {
            return _random.Next(0, BucketCount) * BucketScale;
        }
    }
}
