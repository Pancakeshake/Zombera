// Gun accuracy: day one is exact, a maxed speciality never widens the cone, and the caps stay put.
using System;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Firearms;

namespace Zombera.Specialities.Tests
{
    public sealed class GunSpecialityTests
    {
        private static readonly FirearmClass[] Presets =
        {
            FirearmClass.Pistol,
            FirearmClass.Rifle,
            FirearmClass.SMG,
            FirearmClass.Shotgun
        };

        private static readonly int[] Bases = { 1, 10, 50, 60, 90, 100 };

        [Test]
        public void DayOne_SkillMultiplierIsExactlyTheBaseCurve()
        {
            foreach (var firearmClass in Presets)
            {
                var profile = FirearmAccuracyPresets.For(firearmClass);
                Assert.That(profile, Is.Not.Null, firearmClass + " preset");
                foreach (var baseLevel in Bases)
                {
                    var effective = SpecialityRules.EffectiveLevel(baseLevel, 1);
                    var withSpeciality = profile.SkillMultiplier(SkillProgressionCurve.Eased(effective));
                    var baseline = profile.SkillMultiplier(SkillProgressionCurve.Eased(baseLevel));

                    Assert.That(BitConverter.SingleToInt32Bits(withSpeciality),
                        Is.EqualTo(BitConverter.SingleToInt32Bits(baseline)),
                        firearmClass + " base " + baseLevel + " at speciality 1");
                }
            }
        }

        [Test]
        public void MaxedSpecialityAtBaseHundred_EqualsTheBaseHundredValue()
        {
            foreach (var firearmClass in Presets)
            {
                var profile = FirearmAccuracyPresets.For(firearmClass);
                var effective = SpecialityRules.EffectiveLevel(100, 100);
                Assert.That(effective, Is.EqualTo(100), firearmClass + " effective level");

                var maxed = profile.SkillMultiplier(SkillProgressionCurve.Eased(effective));
                var baseline = profile.SkillMultiplier(SkillProgressionCurve.Eased(100));

                Assert.That(BitConverter.SingleToInt32Bits(maxed),
                    Is.EqualTo(BitConverter.SingleToInt32Bits(baseline)),
                    firearmClass + " base-100 cone moved");
                Assert.That(maxed, Is.EqualTo(profile.SkillMultiplierAtSkill1),
                    firearmClass + " locked cap at base 100");
            }
        }

        [Test]
        public void MaxedSpeciality_NeverWidensTheCone()
        {
            foreach (var firearmClass in Presets)
            {
                var profile = FirearmAccuracyPresets.For(firearmClass);
                foreach (var baseLevel in Bases)
                {
                    var one = SpecialityRules.EffectiveLevel(baseLevel, 1);
                    var hundred = SpecialityRules.EffectiveLevel(baseLevel, 100);
                    var baseline = profile.SkillMultiplier(SkillProgressionCurve.Eased(one));
                    var improved = profile.SkillMultiplier(SkillProgressionCurve.Eased(hundred));

                    Assert.That(improved, Is.LessThanOrEqualTo(baseline + 1e-7f),
                        firearmClass + " base " + baseLevel + " cone widened");
                }
            }
        }
    }
}
