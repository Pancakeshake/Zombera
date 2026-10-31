// Day-one melee equality and the improvement range at a maxed speciality.
using System;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;

namespace Zombera.Specialities.Tests
{
    public sealed class MeleeSpecialityTests
    {
        private static readonly MeleeClass[] Classes =
        {
            MeleeClass.Blade,
            MeleeClass.Blunt,
            MeleeClass.Improvised,
            MeleeClass.Unarmed
        };

        private static readonly int[] Grid = { 1, 10, 50, 100 };

        [Test]
        public void DayOne_IsByteIdenticalToComputeAtTheBaseLevel()
        {
            foreach (var meleeClass in Classes)
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                foreach (var melee in Grid)
                {
                    var effective = SpecialityRules.EffectiveLevel(melee, 1);
                    foreach (var strength in Grid)
                    {
                        foreach (var agility in Grid)
                        {
                            var baseline = MeleeAccuracyModel.Compute(in profile, melee, strength, agility);
                            var withSpeciality = MeleeAccuracyModel.Compute(in profile, effective, strength,
                                agility);
                            AssertSameBits(baseline.Hit, withSpeciality.Hit,
                                meleeClass + " hit m=" + melee + " s=" + strength + " a=" + agility);
                            AssertSameBits(baseline.Graze, withSpeciality.Graze,
                                meleeClass + " graze m=" + melee + " s=" + strength + " a=" + agility);
                            AssertSameBits(baseline.Miss, withSpeciality.Miss,
                                meleeClass + " miss m=" + melee + " s=" + strength + " a=" + agility);
                        }
                    }
                }
            }
        }

        [Test]
        public void SpecialityHundred_NeverLowersHitAndStaysInsideTheCaps()
        {
            foreach (var meleeClass in Classes)
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                foreach (var melee in Grid)
                {
                    var one = SpecialityRules.EffectiveLevel(melee, 1);
                    var hundred = SpecialityRules.EffectiveLevel(melee, 100);
                    Assert.That(hundred, Is.GreaterThanOrEqualTo(one), meleeClass + " effective level");

                    foreach (var strength in Grid)
                    {
                        foreach (var agility in Grid)
                        {
                            var baseline = MeleeAccuracyModel.Compute(in profile, one, strength, agility);
                            var improved = MeleeAccuracyModel.Compute(in profile, hundred, strength, agility);
                            var where = meleeClass + " m=" + melee + " s=" + strength + " a=" + agility;

                            Assert.That(improved.Hit, Is.GreaterThanOrEqualTo(baseline.Hit - 1e-6f),
                                where + " hit dropped");
                            Assert.That(improved.Hit, Is.LessThanOrEqualTo(MeleeAccuracyModel.MaxHitChance + 1e-6f),
                                where + " hit above MaxHitChance");
                            Assert.That(improved.Miss, Is.GreaterThanOrEqualTo(MeleeAccuracyModel.MinMissChance - 1e-6f),
                                where + " miss below MinMissChance");
                        }
                    }
                }
            }
        }

        private static void AssertSameBits(float expected, float actual, string message)
        {
            Assert.That(BitConverter.SingleToInt32Bits(actual),
                Is.EqualTo(BitConverter.SingleToInt32Bits(expected)), message);
        }
    }
}
