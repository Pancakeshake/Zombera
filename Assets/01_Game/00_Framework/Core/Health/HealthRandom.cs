// Deterministic xorshift32 roll shared by all pure rules.
namespace Zombera.Health
{
    public static class HealthRandom
    {
        public static float Next01(ref uint state)
        {
            if (state == 0u) state = 0x9E3779B9u;
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state >> 8) * (1f / 16777216f);
        }
    }
}
