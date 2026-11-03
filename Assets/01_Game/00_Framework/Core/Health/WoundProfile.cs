// Per-wound-kind profile table.
namespace Zombera.Health
{
    public readonly struct WoundProfile
    {
        public readonly float StunShare;
        public readonly float BleedPerWound;
        public readonly float CritAtL1;
        public readonly float CritAtL100;
        public readonly float DownedMultiplier;
        public readonly WoundBias Bias;

        public WoundProfile(float stunShare, float bleedPerWound, float critAtL1,
            float critAtL100, float downedMultiplier, WoundBias bias)
        {
            StunShare = stunShare;
            BleedPerWound = bleedPerWound;
            CritAtL1 = critAtL1;
            CritAtL100 = critAtL100;
            DownedMultiplier = downedMultiplier;
            Bias = bias;
        }
    }

    public static class WoundProfiles
    {
        private const int ProfileCount = 12;

        private static readonly WoundProfile[] _table = new WoundProfile[ProfileCount];

        static WoundProfiles()
        {
            ResetDefaults();
        }

        public static WoundProfile Get(WoundKind kind)
        {
            int index = (int)kind;
            if ((uint)index >= (uint)_table.Length) return _table[(int)WoundKind.Generic];
            return _table[index];
        }

        public static void Set(WoundKind kind, in WoundProfile profile)
        {
            int index = (int)kind;
            if ((uint)index >= (uint)_table.Length) return;
            _table[index] = profile;
        }

        public static void ResetDefaults()
        {
            _table[(int)WoundKind.Generic] = HealthTuning.GenericProfile;
            _table[(int)WoundKind.Blunt] = HealthTuning.BluntProfile;
            _table[(int)WoundKind.Blade] = HealthTuning.BladeProfile;
            _table[(int)WoundKind.Pierce] = HealthTuning.PierceProfile;
            _table[(int)WoundKind.Bullet] = HealthTuning.BulletProfile;
            _table[(int)WoundKind.Explosive] = HealthTuning.ExplosiveProfile;
            _table[(int)WoundKind.Fire] = HealthTuning.FireProfile;
            _table[(int)WoundKind.Unarmed] = HealthTuning.UnarmedProfile;
            _table[(int)WoundKind.Electric] = HealthTuning.ElectricProfile;
            _table[(int)WoundKind.ZombieClaw] = HealthTuning.ZombieClawProfile;
            _table[(int)WoundKind.ZombieBite] = HealthTuning.ZombieBiteProfile;
            _table[(int)WoundKind.Impact] = HealthTuning.ImpactProfile;
        }
    }
}
