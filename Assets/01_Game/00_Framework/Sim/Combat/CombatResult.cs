namespace Zombera.Combat
{
    /// <summary>
    ///     Data-only output of a single combat exchange evaluation.
    /// </summary>
    public readonly struct CombatResult
    {
        public bool DidHit { get; }
        public bool IsCritical { get; }

        /// <summary>
        ///     P2: a graze dealt damage but is not a clean hit. <see cref="DidHit"/> stays false so the
        ///     existing miss/audio branches keep working; consumers that need to tell a graze from a
        ///     miss read this field. Appended, so every pre-P2 constructor call is unchanged.
        /// </summary>
        public bool IsGraze { get; }

        public float Damage { get; }
        public float HitChance01 { get; }
        public readonly float HitRoll01;
        public readonly float CriticalRoll01;

        public CombatResult(
            bool didHit,
            bool isCritical,
            float damage,
            float hitChance01,
            float hitRoll01,
            float criticalRoll01,
            bool isGraze = false)
        {
            DidHit = didHit;
            IsCritical = isCritical;
            IsGraze = isGraze;
            Damage = damage;
            HitChance01 = hitChance01;
            HitRoll01 = hitRoll01;
            CriticalRoll01 = criticalRoll01;
        }
    }
}