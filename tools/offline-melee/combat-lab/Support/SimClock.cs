// Simulated clock and seeded randomness. The whole harness shares one clock; the UnityEngine.Time shim
// reads it. Recorded design finding: combat timing should take an injectable clock instead of reading
// Time.time / Time.deltaTime statically.

namespace Zombera.OfflineCombat
{
    public sealed class SimClock
    {
        public float Time { get; private set; }
        public float UnscaledTime { get; private set; }
        public float DeltaTime { get; private set; }
        public float TimeScale { get; set; } = 1f;
        public int FrameCount { get; private set; }

        /// <summary>Advances unscaled time by dt and scaled time by dt * TimeScale.</summary>
        public void Step(float unscaledDeltaTime)
        {
            UnscaledTime += unscaledDeltaTime > 0f ? unscaledDeltaTime : 0f;
            DeltaTime = unscaledDeltaTime * TimeScale;
            Time += DeltaTime;
            FrameCount++;
        }

        public void Reset(float timeScale = 1f)
        {
            Time = 0f;
            UnscaledTime = 0f;
            DeltaTime = 0f;
            FrameCount = 0;
            TimeScale = timeScale;
        }
    }

    public static class SimClockHost
    {
        public static SimClock Current { get; set; } = new();
    }

    /// <summary>Deterministic replacement for UnityEngine.Random. The seed is asserted into every message.</summary>
    public static class SimRandom
    {
        private static System.Random _random = new(1);
        private static int _seed = 1;

        public static int Seed => _seed;

        public static void Reseed(int seed)
        {
            _seed = seed;
            _random = new System.Random(seed);
        }

        public static float Value => (float)_random.NextDouble();

        public static float Range(float min, float max)
        {
            return min + (float)_random.NextDouble() * (max - min);
        }

        public static int Range(int min, int max)
        {
            return _random.Next(min, max);
        }
    }
}
