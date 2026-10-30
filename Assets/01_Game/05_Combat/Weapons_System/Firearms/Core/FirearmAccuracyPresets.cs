// The LOCKED per-class accuracy profiles. Every number here is the one CurveGenerator.cs simulates,
// so the shipped hit-rate curves are the ones the offline grid measured. Do not re-tune here without
// regenerating that grid.
namespace Zombera.Combat.Firearms
{
    public static class FirearmAccuracyPresets
    {
        // BaseSpreadDegrees is the weapon asset's spreadAngle (base cone). The skill multipliers are
        // cone multipliers at skill 0 and skill 1; the response curve is the default
        // InverseSquareRootMultiplier unless a preset says otherwise.
        private static readonly FirearmAccuracyProfile PistolProfile = new FirearmAccuracyProfile
        {
            BaseSpreadDegrees = 2.1f,
            SkillMultiplierAtSkill0 = 1.94f,
            SkillMultiplierAtSkill1 = 0.354f,
            MaxHitChance01 = 0.97f
        };

        private static readonly FirearmAccuracyProfile RifleProfile = new FirearmAccuracyProfile
        {
            BaseSpreadDegrees = 1.25f,
            SkillMultiplierAtSkill0 = 1.80f,
            SkillMultiplierAtSkill1 = 0.298f,
            MaxHitChance01 = 0.90f
        };

        private static readonly FirearmAccuracyProfile SmgProfile = new FirearmAccuracyProfile
        {
            BaseSpreadDegrees = 1.8f,
            SkillMultiplierAtSkill0 = 1.86f,
            SkillMultiplierAtSkill1 = 0.47f,
            MaxHitChance01 = 0.93f
        };

        private static readonly FirearmAccuracyProfile ShotgunProfile = new FirearmAccuracyProfile
        {
            BaseSpreadDegrees = 2.1f,
            SkillMultiplierAtSkill0 = 1.90f,
            SkillMultiplierAtSkill1 = 0.66f,
            MaxHitChance01 = 0.97f,
            PelletCount = 8,
            PelletPatternDegrees = 3.5f,
            PelletPatternMultiplierAtSkill1 = 0.62f
        };

        /// <summary>
        /// Locked profile for a firearm class. Returns null for None (melee/bow/non-firearm data).
        /// The instances are shared and must be treated as read-only.
        /// </summary>
        public static FirearmAccuracyProfile For(FirearmClass firearmClass)
        {
            switch (firearmClass)
            {
                case FirearmClass.Pistol:
                    return PistolProfile;
                case FirearmClass.Rifle:
                    return RifleProfile;
                case FirearmClass.SMG:
                    return SmgProfile;
                case FirearmClass.Shotgun:
                    return ShotgunProfile;
                default:
                    return null;
            }
        }
    }
}
