namespace Zombera.Vfx
{
    /// <summary>
    ///     One shared permit pool for every fly cloud, whether it comes from a corpse table or a garbage
    ///     anchor. The design cap is six live flies; sharing the pool is what keeps two independent producers
    ///     from each using six. Permits are process-wide because both producers outlive a single scene; the
    ///     director session teardown and the bridge reset clear it.
    /// </summary>
    public static class AmbientVfxFlyBudget
    {
        public const int Capacity = 6;

        private static int _live;

        public static int Live => _live;

        public static bool TryReserve()
        {
            if (_live >= Capacity) return false;
            _live++;
            return true;
        }

        /// <summary>Releases one permit; clamped so a double release cannot drive the pool negative.</summary>
        public static void Release()
        {
            if (_live > 0) _live--;
        }

        public static void Reset() => _live = 0;
    }
}
