// Strength model tests: PLAN.md §4 approved numbers, caps and below-requirement shortfall penalties.
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Combat.Melee;

namespace Zombera.OfflineMelee.Tests
{
    public sealed class StrengthTests
    {
        private static readonly MeleeClass[] Classes =
        {
            MeleeClass.Blade,
            MeleeClass.Blunt,
            MeleeClass.Improvised,
            MeleeClass.Unarmed
        };

        [Test]
        public void DamageMultiplier_IsOneThenAboutOnePointSixSixThenTwo()
        {
            Assert.That(MeleeStrengthModel.DamageMultiplier(1f), Is.EqualTo(1.00f).Within(1e-4f));
            Assert.That(MeleeStrengthModel.DamageMultiplier(50f), Is.EqualTo(1.66f).Within(0.01f));
            Assert.That(MeleeStrengthModel.DamageMultiplier(100f), Is.EqualTo(2.00f).Within(1e-4f));
        }

        [Test]
        public void StaminaMultiplier_IsOneThenAboutPointEightThreeFiveThenPointSevenFive()
        {
            Assert.That(MeleeStrengthModel.SwingStaminaMultiplier(1f, 0f), Is.EqualTo(1.00f).Within(1e-4f));
            Assert.That(MeleeStrengthModel.SwingStaminaMultiplier(50f, 0f), Is.EqualTo(0.835f).Within(0.001f));
            Assert.That(MeleeStrengthModel.SwingStaminaMultiplier(100f, 0f), Is.EqualTo(0.75f).Within(1e-4f));
        }

        [Test]
        public void KnockbackMultiplier_IsHalfThenAboutOnePointOneSixThenOnePointFive()
        {
            Assert.That(MeleeStrengthModel.KnockbackMultiplier(1f), Is.EqualTo(0.50f).Within(1e-4f));
            Assert.That(MeleeStrengthModel.KnockbackMultiplier(50f), Is.EqualTo(1.16f).Within(0.01f));
            Assert.That(MeleeStrengthModel.KnockbackMultiplier(100f), Is.EqualTo(1.50f).Within(1e-4f));
        }

        [Test]
        public void StaggerDuration_NeverExceedsOnePointTwoSeconds_AndBluntCaps()
        {
            foreach (var meleeClass in Classes)
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                for (var strength = 1; strength <= 100; strength++)
                {
                    var seconds = MeleeStrengthModel.StaggerDurationSeconds(strength, profile.StaggerDurationMultiplier);
                    Assert.That(seconds, Is.LessThanOrEqualTo(1.2f + 1e-6f),
                        meleeClass + " stagger duration at Strength " + strength);
                }
            }

            var blunt = MeleeClassProfiles.For(MeleeClass.Blunt);
            Assert.That(
                MeleeStrengthModel.StaggerDurationSeconds(100f, blunt.StaggerDurationMultiplier),
                Is.EqualTo(1.2f).Within(1e-5f),
                "blunt is capped at 1.2 s");
            var blade = MeleeClassProfiles.For(MeleeClass.Blade);
            Assert.That(
                MeleeStrengthModel.StaggerDurationSeconds(1f, blade.StaggerDurationMultiplier),
                Is.EqualTo(0.5f).Within(1e-5f));
        }

        [Test]
        public void StaggerChance_IsBasePlusTwentyTwoPoints_ClampedAtSixtyFive()
        {
            Assert.That(MeleeStrengthModel.StaggerChance(0.05f, 1f), Is.EqualTo(0.05f).Within(1e-5f));
            Assert.That(MeleeStrengthModel.StaggerChance(0.05f, 100f), Is.EqualTo(0.27f).Within(1e-5f));
            Assert.That(MeleeStrengthModel.StaggerChance(0.60f, 100f), Is.EqualTo(0.65f).Within(1e-5f));
        }

        [Test]
        public void Shortfall_IsZeroAtOrAboveRequirement_AndExactBelow()
        {
            Assert.That(MeleeStrengthModel.Shortfall(40f, 40), Is.EqualTo(0f));
            Assert.That(MeleeStrengthModel.Shortfall(80f, 40), Is.EqualTo(0f));
            Assert.That(MeleeStrengthModel.Shortfall(1f, 40), Is.EqualTo(39f).Within(1e-5f));
        }

        [Test]
        public void ShortfallPenalties_RespectTheirCaps()
        {
            Assert.That(MeleeStrengthModel.SwingTimeMultiplier(1000f), Is.EqualTo(1.5f).Within(1e-5f));
            Assert.That(MeleeStrengthModel.HitChancePenalty(1000f), Is.EqualTo(-0.20f).Within(1e-5f));
            Assert.That(MeleeStrengthModel.StaminaPenaltyMultiplier(1000f), Is.EqualTo(1.75f).Within(1e-5f));
        }

        [Test]
        public void AtOrAboveRequirement_NoShortfallPenaltyApplies()
        {
            Assert.That(MeleeStrengthModel.SwingTimeMultiplier(0f), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(MeleeStrengthModel.HitChancePenalty(0f), Is.EqualTo(0f).Within(1e-6f));
            Assert.That(MeleeStrengthModel.StaminaPenaltyMultiplier(0f), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(MeleeStrengthModel.SwingStaminaMultiplier(50f, 0f),
                Is.EqualTo(MeleeStrengthModel.SwingStaminaMultiplier(50f, -5f)).Within(1e-6f),
                "negative shortfall is treated as no shortfall");
        }

        [Test]
        public void SledgeAtStrengthOne_TakesOnePointFiveTimesLonger_AndOnePointThreeNineStamina()
        {
            var blunt = MeleeClassProfiles.For(MeleeClass.Blunt);
            const float shortfall = 39f;

            Assert.That(MeleeStrengthModel.SwingTimeMultiplier(shortfall), Is.EqualTo(1.5f).Within(1e-5f));
            // PLAN §4's example is the 0.733 s blunt LIGHT swing: x1.5 -> 1.10 s.
            Assert.That(blunt.LightSwingSeconds * MeleeStrengthModel.SwingTimeMultiplier(shortfall),
                Is.EqualTo(1.10f).Within(0.01f));
            Assert.That(MeleeStrengthModel.SwingStamina(22f, 1f, shortfall), Is.EqualTo(30.58f).Within(0.02f));
        }
    }
}
