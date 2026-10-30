// Immutable per-shot accuracy inputs gathered by the Unity adapter.
namespace Zombera.Combat.Firearms
{
    public readonly struct FirearmAccuracyInputs
    {
        /// <summary>Shooting skill already passed through SkillProgressionCurve.Eased, 0..1.</summary>
        public readonly float Skill01;
        public readonly float Perception01;
        public readonly float BaseSpreadDegrees;
        public readonly float MoveSpeedRatio;
        public readonly bool IsSprinting;
        public readonly FirearmStance Stance;
        public readonly float StaminaRatio;
        public readonly bool IsAiming;
        public readonly float BloomDegrees;

        public FirearmAccuracyInputs(
            float skill01,
            float perception01,
            float baseSpreadDegrees,
            float moveSpeedRatio,
            bool isSprinting,
            FirearmStance stance,
            float staminaRatio,
            bool isAiming,
            float bloomDegrees)
        {
            Skill01 = skill01;
            Perception01 = perception01;
            BaseSpreadDegrees = baseSpreadDegrees;
            MoveSpeedRatio = moveSpeedRatio;
            IsSprinting = isSprinting;
            Stance = stance;
            StaminaRatio = staminaRatio;
            IsAiming = isAiming;
            BloomDegrees = bloomDegrees;
        }
    }
}
