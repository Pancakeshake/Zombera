// Scope: the one owned accuracy profile that carries the mounted spread multiplier into the cone.
using Zombera.Combat.Firearms;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        private FirearmAccuracyProfile _mountedProfileSource;
        private FirearmAccuracyProfile _mountedProfile;

        /// <summary>
        ///     The shared accuracy presets are read-only, so the mount multiplier travels on one owned copy.
        ///     Scaling the base spread scales the cone exactly where the formula's spread sum starts.
        /// </summary>
        private FirearmAccuracyProfile ResolveMountedProfile(FirearmAccuracyProfile source, float multiplier)
        {
            if (source == null || multiplier <= 1.0001f) return source;

            if (!ReferenceEquals(_mountedProfileSource, source))
            {
                _mountedProfileSource = source;
                _mountedProfile = new FirearmAccuracyProfile
                {
                    SkillMultiplierAtSkill0 = source.SkillMultiplierAtSkill0,
                    SkillMultiplierAtSkill1 = source.SkillMultiplierAtSkill1,
                    SkillResponse = source.SkillResponse,
                    MaxHitChance01 = source.MaxHitChance01,
                    PelletCount = source.PelletCount,
                    PelletPatternDegrees = source.PelletPatternDegrees,
                    PelletPatternMultiplierAtSkill1 = source.PelletPatternMultiplierAtSkill1
                };
            }

            _mountedProfile.BaseSpreadDegrees = source.BaseSpreadDegrees * multiplier;
            return _mountedProfile;
        }
    }
}
