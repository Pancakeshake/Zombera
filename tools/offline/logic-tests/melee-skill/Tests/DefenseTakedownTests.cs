using System.Reflection;
using NUnit.Framework;
using Zombera.Combat.Melee;
using Zombera.Core;

namespace Zombera.Logic.MeleeSkill
{
    /// <summary>
    /// PLAN §3 block/parry rules, PLAN §5 takedown table and PLAN §3 XP award table.
    /// </summary>
    [TestFixture]
    public sealed class DefenseTakedownTests
    {
        // ---------- MeleeDefenseRules ----------

        [Test]
        public void Defense_BlockArcIsInclusiveAtTheHalfDotBoundary()
        {
            Assert.That(MeleeDefenseRules.IsWithinBlockArc(1f), Is.True);
            Assert.That(MeleeDefenseRules.IsWithinBlockArc(0.5f), Is.True);
            Assert.That(MeleeDefenseRules.IsWithinBlockArc(0.4999f), Is.False);
            Assert.That(MeleeDefenseRules.IsWithinBlockArc(-1f), Is.False);
        }

        [Test]
        public void Defense_AttackDotMeasuresForwardAgainstAttacker()
        {
            Approx.Equal(1f, MeleeDefenseRules.AttackDot(0f, 1f, 0f, 1f));
            Approx.Equal(-1f, MeleeDefenseRules.AttackDot(0f, 1f, 0f, -1f));
            Approx.Equal(0f, MeleeDefenseRules.AttackDot(0f, 1f, 1f, 0f));
            Approx.Equal(0.5f, MeleeDefenseRules.AttackDot(0f, 1f, 0.8660254f, 0.5f));
        }

        [Test]
        public void Defense_AttackDotReturnsZeroForZeroLengthInput()
        {
            // The doc: zero-length vectors return 0 (outside the arc) instead of dividing by zero.
            Approx.Equal(0f, MeleeDefenseRules.AttackDot(0f, 0f, 1f, 1f));
            Approx.Equal(0f, MeleeDefenseRules.AttackDot(1f, 1f, 0f, 0f));
            Approx.Equal(0f, MeleeDefenseRules.AttackDot(0f, 0f, 0f, 0f));
        }

        [Test]
        public void Defense_DamageReductionRunsFromHalfToSixtyFivePercent()
        {
            Approx.Equal(0.50f, MeleeDefenseRules.DamageReduction(1f));
            Approx.Equal(0.599197f, MeleeDefenseRules.DamageReduction(50f));
            Approx.Equal(0.65f, MeleeDefenseRules.DamageReduction(100f));
            Approx.Equal(0.65f, MeleeDefenseRules.DamageReduction(1000f));
        }

        [Test]
        public void Defense_ParryWindowRunsFromTenToTwentyHundredths()
        {
            Approx.Equal(0.10f, MeleeDefenseRules.ParryWindowSeconds(1f));
            Approx.Equal(0.166131f, MeleeDefenseRules.ParryWindowSeconds(50f));
            Approx.Equal(0.20f, MeleeDefenseRules.ParryWindowSeconds(100f));
            Approx.Equal(0.20f, MeleeDefenseRules.ParryWindowSeconds(500f));
        }

        [Test]
        public void Defense_DodgeStaminaRunsFromTwelveToNine()
        {
            Approx.Equal(12f, MeleeDefenseRules.DodgeStaminaCost(1f));
            Approx.Equal(10.01606f, MeleeDefenseRules.DodgeStaminaCost(50f));
            Approx.Equal(9f, MeleeDefenseRules.DodgeStaminaCost(100f));
        }

        [Test]
        public void Defense_BlockStaminaCostAppliesStrengthAndMeleeSkill()
        {
            Approx.Equal(8f, MeleeDefenseRules.BlockStaminaCost(false, 1f, 1f));
            Approx.Equal(14f, MeleeDefenseRules.BlockStaminaCost(true, 1f, 1f));
            Approx.Equal(5.1f, MeleeDefenseRules.BlockStaminaCost(false, 100f, 100f));
            Approx.Equal(8.925f, MeleeDefenseRules.BlockStaminaCost(true, 100f, 100f));
            Approx.Equal(6.8f, MeleeDefenseRules.BlockStaminaCost(false, 100f, 1f));
        }

        [Test]
        public void Defense_BlockBreaksOnlyStrictlyBelowTheCost()
        {
            Assert.That(MeleeDefenseRules.BlockBreaks(7.999f, 8f), Is.True);
            Assert.That(MeleeDefenseRules.BlockBreaks(8f, 8f), Is.False);
            Assert.That(MeleeDefenseRules.BlockBreaks(8.001f, 8f), Is.False);
        }

        [Test]
        public void Defense_OutsideTheArcTakesFullDamageAndSpendsNoStamina()
        {
            var result = MeleeDefenseRules.Resolve(
                incomingDamage: 50f,
                heavy: true,
                meleeLevel: 100f,
                strengthLevel: 100f,
                defenderStamina: 1000f,
                withinArc: false,
                withinParryWindow: true);

            Assert.That(result.Blocked, Is.False);
            Assert.That(result.Broke, Is.False);
            Assert.That(result.Parried, Is.False);
            Approx.Equal(50f, result.DamageTaken);
            Approx.Equal(0f, result.StaminaSpent);
            Approx.Equal(0f, result.AttackerStunSeconds);
            Approx.Equal(0f, result.LockoutSeconds);
        }

        [Test]
        public void Defense_BelowCostBreaksWithFullDamageAndHalfSecondStun()
        {
            var cost = MeleeDefenseRules.BlockStaminaCost(false, 100f, 1f);
            var result = MeleeDefenseRules.Resolve(50f, false, 100f, 1f, cost - 0.001f, true, false);

            Assert.That(result.Blocked, Is.False);
            Assert.That(result.Broke, Is.True);
            Assert.That(result.Parried, Is.False);
            Approx.Equal(50f, result.DamageTaken);
            Approx.Equal(0f, result.StaminaSpent);
            Approx.Equal(MeleeDefenseRules.BlockBreakStunSeconds, result.AttackerStunSeconds);
            Approx.Equal(MeleeDefenseRules.BlockBreakLockoutSeconds, result.LockoutSeconds);
        }

        [Test]
        public void Defense_ExactlyTheCostDoesNotBreakAndReducesDamage()
        {
            var cost = MeleeDefenseRules.BlockStaminaCost(false, 100f, 1f);
            var result = MeleeDefenseRules.Resolve(50f, false, 100f, 1f, cost, true, false);

            Assert.That(result.Blocked, Is.True);
            Assert.That(result.Broke, Is.False);
            Assert.That(result.Parried, Is.False);
            Approx.Equal(17.5f, result.DamageTaken);
            Approx.Equal(cost, result.StaminaSpent);
            Approx.Equal(0f, result.AttackerStunSeconds);
            Approx.Equal(0f, result.LockoutSeconds);
        }

        [Test]
        public void Defense_ParryNegatesDamageAndStunsTheAttacker()
        {
            var cost = MeleeDefenseRules.BlockStaminaCost(true, 100f, 1f);
            var result = MeleeDefenseRules.Resolve(50f, true, 100f, 1f, 100f, true, true);

            Assert.That(result.Blocked, Is.True);
            Assert.That(result.Broke, Is.False);
            Assert.That(result.Parried, Is.True);
            Approx.Equal(0f, result.DamageTaken);
            Approx.Equal(cost, result.StaminaSpent);
            Approx.Equal(MeleeDefenseRules.ParryAttackerStunSeconds, result.AttackerStunSeconds);
            Approx.Equal(MeleeDefenseRules.ParryCooldownSeconds, result.LockoutSeconds);
        }

        [Test]
        public void Defense_ABrokenBlockWinsOverTheParryWindow()
        {
            var cost = MeleeDefenseRules.BlockStaminaCost(false, 1f, 1f);
            var result = MeleeDefenseRules.Resolve(50f, false, 1f, 1f, cost - 0.001f, true, true);

            Assert.That(result.Parried, Is.False);
            Assert.That(result.Broke, Is.True);
            Approx.Equal(50f, result.DamageTaken);
        }

        [Test]
        public void Defense_NormalBlockUsesTheClassReductionAtMeleeHundred()
        {
            var result = MeleeDefenseRules.Resolve(100f, false, 100f, 1f, 100f, true, false);

            Assert.That(result.Blocked, Is.True);
            Assert.That(result.Broke, Is.False);
            Approx.Equal(35f, result.DamageTaken);
        }

        // ---------- MeleeTakedownModel ----------

        [Test]
        public void Takedown_ClassMappingMatchesPlan()
        {
            Assert.That(MeleeTakedownModel.For(MeleeClass.Blade), Is.EqualTo(TakedownKind.Assassinate));
            Assert.That(MeleeTakedownModel.For(MeleeClass.Blunt), Is.EqualTo(TakedownKind.Knockout));
            Assert.That(MeleeTakedownModel.For(MeleeClass.Unarmed), Is.EqualTo(TakedownKind.Knockout));
            Assert.That(MeleeTakedownModel.For(MeleeClass.Improvised), Is.EqualTo(TakedownKind.None));
            Assert.That(MeleeTakedownModel.For((MeleeClass)99), Is.EqualTo(TakedownKind.None));
        }

        [Test]
        public void Takedown_NoiseAndPerformTimesMatchPlan()
        {
            Approx.Equal(2f, MeleeTakedownModel.NoiseRadiusMeters(MeleeClass.Blade));
            Approx.Equal(4f, MeleeTakedownModel.NoiseRadiusMeters(MeleeClass.Blunt));
            Approx.Equal(1f, MeleeTakedownModel.NoiseRadiusMeters(MeleeClass.Unarmed));
            Approx.Equal(0f, MeleeTakedownModel.NoiseRadiusMeters(MeleeClass.Improvised));

            Approx.Equal(1f, MeleeTakedownModel.PerformSeconds(MeleeClass.Blade));
            Approx.Equal(1f, MeleeTakedownModel.PerformSeconds(MeleeClass.Blunt));
            Approx.Equal(2.5f, MeleeTakedownModel.PerformSeconds(MeleeClass.Unarmed));
        }

        [Test]
        public void Takedown_KnockoutDurationRunsFromSixtyToHundredEightySeconds()
        {
            Approx.Equal(60f, MeleeTakedownModel.KnockoutDurationSeconds(1f));
            Approx.Equal(139.3576f, MeleeTakedownModel.KnockoutDurationSeconds(50f));
            Approx.Equal(180f, MeleeTakedownModel.KnockoutDurationSeconds(100f));
            Approx.Equal(180f, MeleeTakedownModel.KnockoutDurationSeconds(500f));
        }

        [Test]
        public void Takedown_OnlyKnockoutClassesDegradeOnAZombie()
        {
            Assert.That(MeleeTakedownModel.DegradesToStagger(MeleeClass.Blunt, TakedownTargetType.Zombie), Is.True);
            Assert.That(MeleeTakedownModel.DegradesToStagger(MeleeClass.Unarmed, TakedownTargetType.Zombie), Is.True);
            Assert.That(MeleeTakedownModel.DegradesToStagger(MeleeClass.Blade, TakedownTargetType.Zombie), Is.False);
            Assert.That(MeleeTakedownModel.DegradesToStagger(MeleeClass.Blunt, TakedownTargetType.Human), Is.False);
            Assert.That(MeleeTakedownModel.DegradesToStagger(MeleeClass.Improvised, TakedownTargetType.Zombie), Is.False);
        }

        [Test]
        public void Takedown_AssassinateSuccessIsLethalOnHumanAndZombie()
        {
            var human = MeleeTakedownModel.Resolve(true, MeleeClass.Blade, TakedownTargetType.Human, 1f);
            Assert.That(human.Kind, Is.EqualTo(TakedownKind.Assassinate));
            Assert.That(human.Lethal, Is.True);
            Assert.That(human.KnockedOut, Is.False);
            Assert.That(human.DegradedToStagger, Is.False);
            Assert.That(human.HeavyStagger, Is.False);
            Approx.Equal(1f, human.DamageMultiplier);
            Approx.Equal(2f, human.NoiseRadiusMeters);
            Approx.Equal(1f, human.PerformSeconds);
            Approx.Equal(0f, human.KnockoutSeconds);

            // PLAN §5.3: assassinate on a zombie is a lethal head blow, not a degradation.
            var zombie = MeleeTakedownModel.Resolve(true, MeleeClass.Blade, TakedownTargetType.Zombie, 1f);
            Assert.That(zombie.Lethal, Is.True);
            Assert.That(zombie.DegradedToStagger, Is.False);
        }

        [Test]
        public void Takedown_BluntKnockoutSuccessUsesTheStrengthDuration()
        {
            var result = MeleeTakedownModel.Resolve(true, MeleeClass.Blunt, TakedownTargetType.Human, 50f);

            Assert.That(result.Kind, Is.EqualTo(TakedownKind.Knockout));
            Assert.That(result.KnockedOut, Is.True);
            Assert.That(result.DegradedToStagger, Is.False);
            Assert.That(result.HeavyStagger, Is.False);
            Assert.That(result.Lethal, Is.False);
            Approx.Equal(0f, result.DamageMultiplier);
            Approx.Equal(4f, result.NoiseRadiusMeters);
            Approx.Equal(1f, result.PerformSeconds);
            Approx.Equal(139.3576f, result.KnockoutSeconds);
        }

        [Test]
        public void Takedown_ChokeSuccessIsQuieterAndSlowerThanBlunt()
        {
            var result = MeleeTakedownModel.Resolve(true, MeleeClass.Unarmed, TakedownTargetType.Human, 100f);

            Assert.That(result.Kind, Is.EqualTo(TakedownKind.Knockout));
            Assert.That(result.KnockedOut, Is.True);
            Approx.Equal(1f, result.NoiseRadiusMeters);
            Approx.Equal(2.5f, result.PerformSeconds);
            Approx.Equal(180f, result.KnockoutSeconds);
        }

        [Test]
        public void Takedown_KnockoutOnAZombieDegradesToAHeavyStaggerHit()
        {
            var result = MeleeTakedownModel.Resolve(true, MeleeClass.Blunt, TakedownTargetType.Zombie, 100f);

            Assert.That(result.Kind, Is.EqualTo(TakedownKind.Knockout));
            Assert.That(result.KnockedOut, Is.False);
            Assert.That(result.DegradedToStagger, Is.True);
            Assert.That(result.HeavyStagger, Is.True);
            Assert.That(result.Lethal, Is.False);
            Approx.Equal(1f, result.DamageMultiplier);
            Approx.Equal(4f, result.NoiseRadiusMeters);
            Approx.Equal(0f, result.KnockoutSeconds);
        }

        [Test]
        public void Takedown_FailureIsADoubleHitWithAGuaranteedHeavyStagger()
        {
            var blade = MeleeTakedownModel.Resolve(false, MeleeClass.Blade, TakedownTargetType.Human, 1f);
            Assert.That(blade.Kind, Is.EqualTo(TakedownKind.Assassinate));
            Assert.That(blade.KnockedOut, Is.False);
            Assert.That(blade.DegradedToStagger, Is.False);
            Assert.That(blade.HeavyStagger, Is.True);
            Assert.That(blade.Lethal, Is.False);
            Approx.Equal(2f, blade.DamageMultiplier);
            Approx.Equal(2f, blade.NoiseRadiusMeters);
            Approx.Equal(1f, blade.PerformSeconds);
            Approx.Equal(0f, blade.KnockoutSeconds);

            // Failure takes precedence over the zombie KO degradation.
            var bluntOnZombie = MeleeTakedownModel.Resolve(false, MeleeClass.Blunt, TakedownTargetType.Zombie, 1f);
            Assert.That(bluntOnZombie.DegradedToStagger, Is.False);
            Approx.Equal(2f, bluntOnZombie.DamageMultiplier);
        }

        [Test]
        public void Takedown_ImprovisedClassResolvesNothing()
        {
            var success = MeleeTakedownModel.Resolve(true, MeleeClass.Improvised, TakedownTargetType.Human, 100f);
            var failure = MeleeTakedownModel.Resolve(false, MeleeClass.Improvised, TakedownTargetType.Human, 100f);

            foreach (var result in new[] { success, failure })
            {
                Assert.That(result.Kind, Is.EqualTo(TakedownKind.None));
                Assert.That(result.KnockedOut, Is.False);
                Assert.That(result.DegradedToStagger, Is.False);
                Assert.That(result.HeavyStagger, Is.False);
                Assert.That(result.Lethal, Is.False);
                Approx.Equal(0f, result.DamageMultiplier);
                Approx.Equal(0f, result.NoiseRadiusMeters);
                Approx.Equal(0f, result.PerformSeconds);
                Approx.Equal(0f, result.KnockoutSeconds);
            }
        }

        [Test]
        public void Takedown_ModelNeverTakesASuccessRollSource()
        {
            // PLAN §5: melee never rolls takedown success; the success input already came from Stealth.
            var methods = typeof(MeleeTakedownModel).GetMethods(
                BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
            foreach (var method in methods)
            {
                foreach (var parameter in method.GetParameters())
                {
                    Assert.That(typeof(IRandomSource).IsAssignableFrom(parameter.ParameterType),
                        Is.False, method.Name + " parameter " + parameter.Name);
                }
            }
        }

        [Test]
        public void Takedown_UserApprovedInteractionFlagsMatchDecisionFour()
        {
            Assert.That(MeleeTakedownModel.CanLoot, Is.True);
            Assert.That(MeleeTakedownModel.CanTie, Is.False);
            Assert.That(MeleeTakedownModel.CanKill, Is.False);
        }

        // ---------- MeleeXpAwards ----------

        [Test]
        public void Xp_MeleeAwardIsThreeForAHitOneForAGrazeAndZeroForAMiss()
        {
            Approx.Equal(3f, MeleeXpAwards.MeleeXp(MeleeOutcome.Hit, false));
            Approx.Equal(1f, MeleeXpAwards.MeleeXp(MeleeOutcome.Graze, false));
            Approx.Equal(0f, MeleeXpAwards.MeleeXp(MeleeOutcome.Miss, false));
            Approx.Equal(8f, MeleeXpAwards.MeleeXp(MeleeOutcome.Hit, true));
            Approx.Equal(6f, MeleeXpAwards.MeleeXp(MeleeOutcome.Graze, true));
        }

        [Test]
        public void Xp_StrengthHitScalesWithWeaponWeightUpToFourKilograms()
        {
            Approx.Equal(0.75f, MeleeXpAwards.StrengthHitXp(0f));
            Approx.Equal(0.75f, MeleeXpAwards.StrengthHitXp(-2f));
            Approx.Equal(0.875f, MeleeXpAwards.StrengthHitXp(1f));
            Approx.Equal(1.0f, MeleeXpAwards.StrengthHitXp(2f));
            Approx.Equal(1.25f, MeleeXpAwards.StrengthHitXp(4f));
            Approx.Equal(1.25f, MeleeXpAwards.StrengthHitXp(40f));
        }

        [Test]
        public void Xp_StrengthOutcomeHalvesAGrazeAndAddsTwoForAKill()
        {
            Approx.Equal(1.25f, MeleeXpAwards.StrengthXp(MeleeOutcome.Hit, 4f, false));
            Approx.Equal(0.625f, MeleeXpAwards.StrengthXp(MeleeOutcome.Graze, 4f, false));
            Approx.Equal(0f, MeleeXpAwards.StrengthXp(MeleeOutcome.Miss, 4f, false));
            Approx.Equal(3.25f, MeleeXpAwards.StrengthXp(MeleeOutcome.Hit, 4f, true));
            Approx.Equal(2.625f, MeleeXpAwards.StrengthXp(MeleeOutcome.Graze, 4f, true));
        }

        [Test]
        public void Xp_TakedownAwardsTenForAssassinateAndSixForKnockout()
        {
            Approx.Equal(10f, MeleeXpAwards.TakedownMeleeXp(TakedownKind.Assassinate));
            Approx.Equal(6f, MeleeXpAwards.TakedownMeleeXp(TakedownKind.Knockout));
            Approx.Equal(0f, MeleeXpAwards.TakedownMeleeXp(TakedownKind.None));
        }

        [Test]
        public void Xp_EndurancePaysTwoHundredthsPerStaminaSpent()
        {
            Approx.Equal(0.16f, MeleeXpAwards.EnduranceXpFromBlock(8f));
            Approx.Equal(2f, MeleeXpAwards.EnduranceXpFromBlock(100f));
            Approx.Equal(0f, MeleeXpAwards.EnduranceXpFromBlock(0f));
            Approx.Equal(0f, MeleeXpAwards.EnduranceXpFromBlock(-5f));
        }
    }
}
