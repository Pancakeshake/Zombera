// Defense tests: PLAN.md §3 hold/block stamina, 120-degree arc, reduction, parry and block break.
using NUnit.Framework;
using Zombera.Combat.Melee;

namespace Zombera.OfflineMelee.Tests
{
    public sealed class DefenseTests
    {
        [Test]
        public void HoldCost_IsTwoStaminaPerSecond()
        {
            Assert.That(MeleeDefenseRules.HoldStaminaPerSecond, Is.EqualTo(2f));
        }

        [Test]
        public void DamageReduction_IsFiftyPercentThenSixtyFivePercent()
        {
            Assert.That(MeleeDefenseRules.DamageReduction(1f), Is.EqualTo(0.50f).Within(1e-5f));
            Assert.That(MeleeDefenseRules.DamageReduction(100f), Is.EqualTo(0.65f).Within(1e-5f));
        }

        [Test]
        public void ParryWindow_IsTenThenTwentyHundredthsOfASecond()
        {
            Assert.That(MeleeDefenseRules.ParryWindowSeconds(1f), Is.EqualTo(0.10f).Within(1e-5f));
            Assert.That(MeleeDefenseRules.ParryWindowSeconds(100f), Is.EqualTo(0.20f).Within(1e-5f));
        }

        [Test]
        public void OutsideThe120DegreeArc_ThereIsNoBlock()
        {
            Assert.That(MeleeDefenseRules.IsWithinBlockArc(0.49f), Is.False);
            Assert.That(MeleeDefenseRules.IsWithinBlockArc(0.5f), Is.True);
            Assert.That(MeleeDefenseRules.IsWithinBlockArc(-1f), Is.False);

            var result = MeleeDefenseRules.Resolve(20f, false, 50f, 50f, 100f, false, false);
            Assert.That(result.Blocked, Is.False);
            Assert.That(result.DamageTaken, Is.EqualTo(20f).Within(1e-5f));
        }

        [Test]
        public void AttackDot_NormalizesAndRejectsZeroLengthVectors()
        {
            Assert.That(MeleeDefenseRules.AttackDot(0f, 1f, 0f, 1f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(MeleeDefenseRules.AttackDot(0f, 1f, 1f, 0f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(MeleeDefenseRules.AttackDot(0f, 1f, 0f, -1f), Is.EqualTo(-1f).Within(1e-5f));
            Assert.That(MeleeDefenseRules.AttackDot(0f, 1f, 1f, 1f), Is.EqualTo(0.7071068f).Within(1e-4f));
            Assert.That(MeleeDefenseRules.AttackDot(0f, 0f, 1f, 0f), Is.EqualTo(0f));
        }

        [Test]
        public void BlockStaminaCost_IsEightLightAndFourteenHeavy_ThenScaled()
        {
            Assert.That(MeleeDefenseRules.BlockStaminaCost(false, 1f, 1f), Is.EqualTo(8f).Within(1e-5f));
            Assert.That(MeleeDefenseRules.BlockStaminaCost(true, 1f, 1f), Is.EqualTo(14f).Within(1e-5f));

            // x(1 - 0.25*s) x(1 - 0.15*m) at both maxed: 8 * .75 * .85 and 14 * .75 * .85.
            Assert.That(MeleeDefenseRules.BlockStaminaCost(false, 100f, 100f), Is.EqualTo(5.1f).Within(1e-4f));
            Assert.That(MeleeDefenseRules.BlockStaminaCost(true, 100f, 100f), Is.EqualTo(8.925f).Within(1e-4f));
        }

        [Test]
        public void BlockBreaks_OnlyWhenStaminaIsStrictlyBelowCost()
        {
            Assert.That(MeleeDefenseRules.BlockBreaks(7.99f, 8f), Is.True);
            Assert.That(MeleeDefenseRules.BlockBreaks(8f, 8f), Is.False);
        }

        [Test]
        public void BrokenBlock_DealsFullDamage_AndAppliesStunAndLockout()
        {
            var result = MeleeDefenseRules.Resolve(20f, false, 1f, 1f, 7f, true, false);

            Assert.That(result.Broke, Is.True);
            Assert.That(result.Blocked, Is.False);
            Assert.That(result.DamageTaken, Is.EqualTo(20f).Within(1e-5f));
            Assert.That(result.AttackerStunSeconds, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(result.LockoutSeconds, Is.EqualTo(1.0f).Within(1e-5f));
        }

        [Test]
        public void NormalBlock_ReducesDamageByTheSkillReduction()
        {
            var result = MeleeDefenseRules.Resolve(20f, false, 1f, 1f, 100f, true, false);

            Assert.That(result.Blocked, Is.True);
            Assert.That(result.Parried, Is.False);
            Assert.That(result.DamageTaken, Is.EqualTo(10f).Within(1e-5f), "20 x (1 - 0.50) at Melee 1");
            Assert.That(result.StaminaSpent, Is.EqualTo(8f).Within(1e-5f));
        }

        [Test]
        public void DodgeStaminaCost_IsTwelveThenAboutTenThenNine()
        {
            // PROVISIONAL: pending the user's stamina decision.
            Assert.That(MeleeDefenseRules.DodgeBaseStaminaCost, Is.EqualTo(12f));
            Assert.That(MeleeDefenseRules.DodgeStaminaCost(1f), Is.EqualTo(12f).Within(1e-4f));
            Assert.That(MeleeDefenseRules.DodgeStaminaCost(50f), Is.EqualTo(10.0f).Within(0.05f));
            Assert.That(MeleeDefenseRules.DodgeStaminaCost(100f), Is.EqualTo(9f).Within(1e-4f));
        }

        [Test]
        public void Parry_DealsZeroDamage_StunsAttackerPointSixSeconds_WithOneSecondCooldown()
        {
            var result = MeleeDefenseRules.Resolve(25f, true, 100f, 1f, 100f, true, true);

            Assert.That(result.Parried, Is.True);
            Assert.That(result.Blocked, Is.True);
            Assert.That(result.DamageTaken, Is.EqualTo(0f));
            Assert.That(result.AttackerStunSeconds, Is.EqualTo(0.6f).Within(1e-5f));
            Assert.That(result.LockoutSeconds, Is.EqualTo(1.0f).Within(1e-5f));
        }
    }
}
