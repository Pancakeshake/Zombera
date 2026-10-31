// Horse health: a small value type whose damage intake stops at zero and ignores non-positive hits.
namespace Zombera.Riding
{
    /// <summary>Mutable health pool for a mount. A default instance is already dead.</summary>
    public struct HorseHealth
    {
        public float Current;
        public float Max;

        public HorseHealth(float max)
        {
            Max = max > 0f ? max : 0f;
            Current = Max;
        }

        public readonly bool IsDead => Current <= 0f;

        /// <summary>Subtracts positive damage; a dead horse ignores further hits and health never goes below 0.</summary>
        public void Apply(float amount)
        {
            if (amount <= 0f || IsDead)
            {
                return;
            }

            var remaining = Current - amount;
            Current = remaining > 0f ? remaining : 0f;
        }
    }
}
