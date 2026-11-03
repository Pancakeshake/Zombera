// Settable wound-profile table: Set, ResetDefaults and unknown-kind fallback.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class WoundProfileTuningTests
    {
        [TearDown]
        public void ResetProfiles()
        {
            WoundProfiles.ResetDefaults();
        }

        [Test]
        public void SetChangesGetForThatKindOnly()
        {
            WoundProfile untouched = WoundProfiles.Get(WoundKind.Bullet);
            var custom = new WoundProfile(0.42f, 0.007f, 0.12f, 0.34f, 1.25f, WoundBias.Kill);
            WoundProfiles.Set(WoundKind.Blade, custom);
            AssertProfile(custom, WoundProfiles.Get(WoundKind.Blade));
            AssertProfile(untouched, WoundProfiles.Get(WoundKind.Bullet));
        }

        [Test]
        public void ResetDefaultsRestoresEveryKind()
        {
            var custom = new WoundProfile(0.11f, 0.001f, 0.02f, 0.03f, 0.4f, WoundBias.Feed);
            for (int i = 0; i < 12; i++) WoundProfiles.Set((WoundKind)i, custom);

            WoundProfiles.ResetDefaults();

            for (int i = 0; i < 12; i++)
                AssertProfile(Expected((WoundKind)i), WoundProfiles.Get((WoundKind)i));
        }

        [Test]
        public void UnknownKindFallsBackToGeneric()
        {
            AssertProfile(WoundProfiles.Get(WoundKind.Generic), WoundProfiles.Get((WoundKind)200));
        }

        private static WoundProfile Expected(WoundKind kind)
        {
            switch (kind)
            {
                case WoundKind.Blunt: return HealthTuning.BluntProfile;
                case WoundKind.Blade: return HealthTuning.BladeProfile;
                case WoundKind.Pierce: return HealthTuning.PierceProfile;
                case WoundKind.Bullet: return HealthTuning.BulletProfile;
                case WoundKind.Explosive: return HealthTuning.ExplosiveProfile;
                case WoundKind.Fire: return HealthTuning.FireProfile;
                case WoundKind.Unarmed: return HealthTuning.UnarmedProfile;
                case WoundKind.Electric: return HealthTuning.ElectricProfile;
                case WoundKind.ZombieClaw: return HealthTuning.ZombieClawProfile;
                case WoundKind.ZombieBite: return HealthTuning.ZombieBiteProfile;
                case WoundKind.Impact: return HealthTuning.ImpactProfile;
                default: return HealthTuning.GenericProfile;
            }
        }

        private static void AssertProfile(WoundProfile expected, WoundProfile actual)
        {
            Assert.AreEqual(expected.StunShare, actual.StunShare, TestHelp.Tol);
            Assert.AreEqual(expected.BleedPerWound, actual.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(expected.CritAtL1, actual.CritAtL1, TestHelp.Tol);
            Assert.AreEqual(expected.CritAtL100, actual.CritAtL100, TestHelp.Tol);
            Assert.AreEqual(expected.DownedMultiplier, actual.DownedMultiplier, TestHelp.Tol);
            Assert.IsTrue(expected.Bias == actual.Bias);
        }
    }
}
