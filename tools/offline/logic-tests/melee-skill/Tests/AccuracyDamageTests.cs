using NUnit.Framework;
using Zombera.Combat.Melee;

namespace Zombera.Logic.MeleeSkill
{
    /// <summary>
    /// PLAN §3 accuracy band and PLAN §4 damage/Strength. Endpoints come from the class table;
    /// the clamp and cap cases come from the documented formulas.
    /// </summary>
    [TestFixture]
    public sealed class AccuracyDamageTests
    {
        // ---------- MeleeAccuracyModel ----------

        [TestCase(MeleeClass.Blade, 0.55f, 0.25f, 0.20f, 0.88f, 0.07f, 0.05f)]
        [TestCase(MeleeClass.Blunt, 0.50f, 0.22f, 0.28f, 0.85f, 0.08f, 0.07f)]
        [TestCase(MeleeClass.Improvised, 0.48f, 0.20f, 0.32f, 0.82f, 0.08f, 0.10f)]
        [TestCase(MeleeClass.Unarmed, 0.60f, 0.25f, 0.15f, 0.90f, 0.05f, 0.05f)]
        public void Accuracy_ClassEndpointsMatchPlanTable(
            MeleeClass meleeClass,
            float hitOne,
            float grazeOne,
            float missOne,
            float hitHundred,
            float grazeHundred,
            float missHundred)
        {
            var profile = MeleeClassProfiles.For(meleeClass);

            Approx.Chances(MeleeAccuracyModel.Compute(profile, 1f, 1f, 1f), hitOne, grazeOne, missOne);
            Approx.Chances(MeleeAccuracyModel.Compute(profile, 100f, 1f, 1f), hitHundred, grazeHundred, missHundred);
        }

        [Test]
        public void Accuracy_LevelsBeyondTheRangeClampToTheEndpoints()
        {
            foreach (MeleeClass meleeClass in new[]
                     { MeleeClass.Blade, MeleeClass.Blunt, MeleeClass.Improvised, MeleeClass.Unarmed })
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                var one = MeleeAccuracyModel.Compute(profile, 1f, 1f, 1f);
                var below = MeleeAccuracyModel.Compute(profile, -500f, -500f, -500f);
                var hundred = MeleeAccuracyModel.Compute(profile, 100f, 1f, 1f);
                var above = MeleeAccuracyModel.Compute(profile, 1000f, 1f, 1f);

                Approx.Chances(below, one.Hit, one.Graze, one.Miss);
                Approx.Chances(above, hundred.Hit, hundred.Graze, hundred.Miss);
            }
        }

        [Test]
        public void Accuracy_StrengthAddsFivePointsAndMaxAgilityRemovesFifteen()
        {
            var blade = MeleeClassProfiles.For(MeleeClass.Blade);

            var strong = MeleeAccuracyModel.Compute(blade, 1f, 100f, 1f);
            Approx.Equal(0.60f, strong.Hit);
            Approx.Equal(0.25f, strong.Graze);
            Approx.Equal(0.15f, strong.Miss);

            var dodger = MeleeAccuracyModel.Compute(blade, 1f, 1f, 100f);
            Approx.Equal(0.40f, dodger.Hit);

            var both = MeleeAccuracyModel.Compute(blade, 1f, 100f, 100f);
            Approx.Equal(0.45f, both.Hit);
        }

        [Test]
        public void Accuracy_HitChanceHasADocumentedFloor()
        {
            var weak = TestProfiles.Accuracy(0f, 0f, 0.25f, 0.25f);
            var chances = MeleeAccuracyModel.Compute(weak, 1f, 100f, 100f);

            Approx.Equal(MeleeAccuracyModel.MinHitChance, chances.Hit);
            Approx.Equal(0.25f, chances.Graze);
            Approx.Equal(0.55f, chances.Miss);
        }

        [Test]
        public void Accuracy_HitChanceHasADocumentedCeilingAndMissKeepsFivePercent()
        {
            var perfect = TestProfiles.Accuracy(0.99f, 0.99f, 0.30f, 0.30f);
            var chances = MeleeAccuracyModel.Compute(perfect, 1f, 1f, 1f);

            Approx.Equal(MeleeAccuracyModel.MaxHitChance, chances.Hit);
            Approx.Equal(0f, chances.Graze, "the 5% miss floor leaves no room for a graze");
            Approx.Equal(0.05f, chances.Miss);
        }

        [Test]
        public void Accuracy_GrazeChanceIsClampedToItsDocumentedBounds()
        {
            var noGraze = TestProfiles.Accuracy(0.50f, 0.50f, 0f, 0f);
            Approx.Equal(MeleeAccuracyModel.MinGrazeChance,
                MeleeAccuracyModel.Compute(noGraze, 1f, 1f, 1f).Graze);

            var hugeGraze = TestProfiles.Accuracy(0.50f, 0.50f, 0.90f, 0.90f);
            Approx.Equal(MeleeAccuracyModel.MaxGrazeChance,
                MeleeAccuracyModel.Compute(hugeGraze, 1f, 1f, 1f).Graze);
        }

        [Test]
        public void Accuracy_ChancesStayInRangeAndSumToOneAcrossTheWholeCurve()
        {
            foreach (MeleeClass meleeClass in new[]
                     { MeleeClass.Blade, MeleeClass.Blunt, MeleeClass.Improvised, MeleeClass.Unarmed })
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                foreach (var melee in new[] { -100f, 1f, 25f, 50f, 75f, 100f, 1000f })
                {
                    AssertAccuracyRange(profile, meleeClass, melee);
                }
            }
        }

        private static void AssertAccuracyRange(MeleeClassProfile profile, MeleeClass meleeClass, float melee)
        {
            foreach (var strength in new[] { 1f, 50f, 100f })
            foreach (var agility in new[] { 1f, 50f, 100f })
            {
                var chances = MeleeAccuracyModel.Compute(profile, melee, strength, agility);
                var because = meleeClass + " m" + melee + " s" + strength + " a" + agility;
                Assert.That(chances.Hit, Is.InRange(MeleeAccuracyModel.MinHitChance,
                    MeleeAccuracyModel.MaxHitChance), because);
                Assert.That(chances.Graze, Is.InRange(0f, MeleeAccuracyModel.MaxGrazeChance), because);
                Assert.That(chances.Miss, Is.GreaterThanOrEqualTo(MeleeAccuracyModel.MinMissChance - 1e-5f), because);
                Approx.Equal(1f, chances.Hit + chances.Graze + chances.Miss, because);
            }
        }

        [Test]
        public void Accuracy_HitRisesAndGrazeFallsWithMeleeSkill()
        {
            foreach (MeleeClass meleeClass in new[]
                     { MeleeClass.Blade, MeleeClass.Blunt, MeleeClass.Improvised, MeleeClass.Unarmed })
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                var previousHit = -1f;
                var previousGraze = 1f;
                foreach (var level in new[] { 1f, 10f, 25f, 50f, 75f, 100f })
                {
                    var chances = MeleeAccuracyModel.Compute(profile, level, 1f, 1f);
                    Assert.That(chances.Hit, Is.GreaterThanOrEqualTo(previousHit), meleeClass + " " + level);
                    Assert.That(chances.Graze, Is.LessThanOrEqualTo(previousGraze), meleeClass + " " + level);
                    previousHit = chances.Hit;
                    previousGraze = chances.Graze;
                }
            }
        }

        [TestCase(0f, MeleeOutcome.Hit)]
        [TestCase(0.4999f, MeleeOutcome.Hit)]
        [TestCase(0.5f, MeleeOutcome.Graze)]
        [TestCase(0.6999f, MeleeOutcome.Graze)]
        [TestCase(0.7f, MeleeOutcome.Miss)]
        [TestCase(0.9999f, MeleeOutcome.Miss)]
        public void Accuracy_RollUsesTheDocumentedBandBoundaries(float roll, MeleeOutcome expected)
        {
            var chances = new MeleeChances(0.5f, 0.2f, 0.3f);
            var random = new FixedRandom(roll);

            Assert.That(MeleeAccuracyModel.Roll(chances, random), Is.EqualTo(expected));
            Assert.That(random.Calls, Is.EqualTo(1), "one uniform draw per swing");
        }

        // ---------- MeleeDamageModel ----------

        [Test]
        public void Damage_OutcomeScaleIsHitOneGrazeFractionMissZero()
        {
            var blade = MeleeClassProfiles.For(MeleeClass.Blade);
            Assert.That(MeleeDamageModel.OutcomeScale(blade, MeleeOutcome.Hit), Is.EqualTo(1f));
            Assert.That(MeleeDamageModel.OutcomeScale(blade, MeleeOutcome.Graze), Is.EqualTo(0.50f));
            Assert.That(MeleeDamageModel.OutcomeScale(blade, MeleeOutcome.Miss), Is.EqualTo(0f));
            Assert.That(MeleeDamageModel.OutcomeScale(blade, (MeleeOutcome)99), Is.EqualTo(0f));
        }

        [Test]
        public void Damage_FinalDamageAppliesStrengthAndGrazeFraction()
        {
            Approx.Equal(18f, MeleeDamageModel.FinalDamage(18f, 1f, 0.5f, MeleeOutcome.Hit));
            Approx.Equal(9f, MeleeDamageModel.FinalDamage(18f, 1f, 0.5f, MeleeOutcome.Graze));
            Approx.Equal(0f, MeleeDamageModel.FinalDamage(18f, 1f, 0.5f, MeleeOutcome.Miss));
            Approx.Equal(36f, MeleeDamageModel.FinalDamage(18f, 100f, 0.5f, MeleeOutcome.Hit));
            Approx.Equal(18f, MeleeDamageModel.FinalDamage(18f, 100f, 0.5f, MeleeOutcome.Graze));
            Approx.Equal(0f, MeleeDamageModel.FinalDamage(0f, 100f, 0.5f, MeleeOutcome.Hit));
        }

        [Test]
        public void Damage_SwingDamageUsesTheClassLightAndHeavyBase()
        {
            var blade = MeleeClassProfiles.For(MeleeClass.Blade);
            var unarmed = MeleeClassProfiles.For(MeleeClass.Unarmed);

            Approx.Equal(18f, MeleeDamageModel.SwingDamage(blade, false, 1f, MeleeOutcome.Hit));
            Approx.Equal(27f, MeleeDamageModel.SwingDamage(blade, true, 1f, MeleeOutcome.Hit));
            Approx.Equal(9f, MeleeDamageModel.SwingDamage(blade, false, 1f, MeleeOutcome.Graze));
            Approx.Equal(8f, MeleeDamageModel.SwingDamage(unarmed, false, 1f, MeleeOutcome.Hit));
            Approx.Equal(12f, MeleeDamageModel.SwingDamage(unarmed, true, 1f, MeleeOutcome.Hit));
            Approx.Equal(24f, MeleeDamageModel.SwingDamage(unarmed, true, 100f, MeleeOutcome.Hit));
        }

        [Test]
        public void Damage_StaysBoundedByBaseAndTheApprovedTwoTimesCeiling()
        {
            foreach (MeleeClass meleeClass in new[]
                     { MeleeClass.Blade, MeleeClass.Blunt, MeleeClass.Improvised, MeleeClass.Unarmed })
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                foreach (var heavy in new[] { false, true })
                {
                    AssertDamageBounds(profile, meleeClass, heavy);
                }
            }
        }

        private static void AssertDamageBounds(MeleeClassProfile profile, MeleeClass meleeClass, bool heavy)
        {
            var baseDamage = heavy ? profile.HeavyDamage : profile.LightDamage;
            foreach (var strength in new[] { -25f, 1f, 50f, 100f, 250f })
            {
                var hit = MeleeDamageModel.SwingDamage(profile, heavy, strength, MeleeOutcome.Hit);
                var graze = MeleeDamageModel.SwingDamage(profile, heavy, strength, MeleeOutcome.Graze);
                var miss = MeleeDamageModel.SwingDamage(profile, heavy, strength, MeleeOutcome.Miss);
                var because = meleeClass + " heavy=" + heavy + " strength=" + strength;

                Assert.That(hit, Is.GreaterThanOrEqualTo(baseDamage - Approx.Tolerance), because);
                Assert.That(hit, Is.LessThanOrEqualTo((baseDamage * 2f) + Approx.Tolerance), because);
                Assert.That(graze, Is.GreaterThanOrEqualTo(0f), because);
                Assert.That(graze, Is.LessThanOrEqualTo(hit + Approx.Tolerance), because);
                Assert.That(miss, Is.EqualTo(0f), because);
            }
        }

        [Test]
        public void Damage_TakedownFailureIsDoubleANormalHit()
        {
            Approx.Equal(36f, MeleeDamageModel.TakedownFailureDamage(18f));
            Approx.Equal(15f, MeleeDamageModel.TakedownFailureDamage(7.5f));
            Approx.Equal(0f, MeleeDamageModel.TakedownFailureDamage(0f));
        }

        // ---------- MeleeStrengthModel ----------

        [Test]
        public void Strength_DamageMultiplierRunsFromOneToTheApprovedTwoTimesCeiling()
        {
            Approx.Equal(1f, MeleeStrengthModel.DamageMultiplier(1f));
            Approx.Equal(1.661314f, MeleeStrengthModel.DamageMultiplier(50f));
            Approx.Equal(2f, MeleeStrengthModel.DamageMultiplier(100f));
            Approx.Equal(1f, MeleeStrengthModel.DamageMultiplier(0f));
            Approx.Equal(2f, MeleeStrengthModel.DamageMultiplier(250f));
        }

        [Test]
        public void Strength_DamageMultiplierIsMonotonic()
        {
            var previous = 0f;
            for (var level = 1; level <= 100; level++)
            {
                var multiplier = MeleeStrengthModel.DamageMultiplier(level);
                Assert.That(multiplier, Is.GreaterThanOrEqualTo(previous), "level " + level);
                previous = multiplier;
            }
        }

        [Test]
        public void Strength_KnockbackRunsFromHalfToThreeHalves()
        {
            Approx.Equal(0.5f, MeleeStrengthModel.KnockbackMultiplier(1f));
            Approx.Equal(1.161314f, MeleeStrengthModel.KnockbackMultiplier(50f));
            Approx.Equal(1.5f, MeleeStrengthModel.KnockbackMultiplier(100f));
            Approx.Equal(1.5f, MeleeStrengthModel.KnockbackMultiplier(500f));
        }

        [Test]
        public void Strength_StaggerChanceAddsPerPointAndCapsAtSixtyFivePercent()
        {
            Approx.Equal(0.05f, MeleeStrengthModel.StaggerChance(0.05f, 1f));
            Approx.Equal(0.195489f, MeleeStrengthModel.StaggerChance(0.05f, 50f));
            Approx.Equal(0.27f, MeleeStrengthModel.StaggerChance(0.05f, 100f));
            Approx.Equal(0.37f, MeleeStrengthModel.StaggerChance(0.15f, 100f));
            Approx.Equal(0.25f, MeleeStrengthModel.StaggerChance(0.03f, 100f));
            Approx.Equal(0.24f, MeleeStrengthModel.StaggerChance(0.02f, 100f));
            Approx.Equal(MeleeStrengthModel.MaxStaggerChance,
                MeleeStrengthModel.StaggerChance(0.50f, 100f));
            Approx.Equal(0f, MeleeStrengthModel.StaggerChance(-1f, 1f));
        }

        [Test]
        public void Strength_StaggerDurationCapsAtOnePointTwoSeconds()
        {
            Approx.Equal(0.5f, MeleeStrengthModel.StaggerDurationSeconds(1f, 1f));
            Approx.Equal(0.896788f, MeleeStrengthModel.StaggerDurationSeconds(50f, 1f));
            Approx.Equal(1.1f, MeleeStrengthModel.StaggerDurationSeconds(100f, 1f));
            Approx.Equal(1.2f, MeleeStrengthModel.StaggerDurationSeconds(100f, 1.4f));
            Approx.Equal(0.88f, MeleeStrengthModel.StaggerDurationSeconds(100f, 0.8f));
        }

        [Test]
        public void Strength_ShortfallOnlyCountsPointsBelowTheRequirement()
        {
            Approx.Equal(39f, MeleeStrengthModel.Shortfall(1f, 40));
            Approx.Equal(0f, MeleeStrengthModel.Shortfall(10f, 10));
            Approx.Equal(0f, MeleeStrengthModel.Shortfall(50f, 10));
            Approx.Equal(0f, MeleeStrengthModel.Shortfall(1f, 0));
        }

        [Test]
        public void Strength_SwingTimePenaltyCapsAtOneAndAHalf()
        {
            Approx.Equal(1f, MeleeStrengthModel.SwingTimeMultiplier(0f));
            Approx.Equal(1.2f, MeleeStrengthModel.SwingTimeMultiplier(10f));
            Approx.Equal(1.5f, MeleeStrengthModel.SwingTimeMultiplier(25f));
            Approx.Equal(1.5f, MeleeStrengthModel.SwingTimeMultiplier(39f));
            Approx.Equal(1f, MeleeStrengthModel.SwingTimeMultiplier(-5f));

            // PLAN §4: Sledge (req 40) at Strength 1 is x1.5, 0.733 s -> 1.10 s.
            Approx.Equal(1.0995f, 0.733f * MeleeStrengthModel.SwingTimeMultiplier(
                MeleeStrengthModel.Shortfall(1f, 40)));
        }

        [Test]
        public void Strength_HitPenaltyCapsAtTwentyPoints()
        {
            Approx.Equal(0f, MeleeStrengthModel.HitChancePenalty(0f));
            Approx.Equal(-0.05f, MeleeStrengthModel.HitChancePenalty(10f));
            Approx.Equal(-0.20f, MeleeStrengthModel.HitChancePenalty(40f));
            Approx.Equal(-0.20f, MeleeStrengthModel.HitChancePenalty(100f));
            Approx.Equal(0f, MeleeStrengthModel.HitChancePenalty(-5f));
        }

        [Test]
        public void Strength_StaminaPenaltyCapsAtOnePointSevenFive()
        {
            Approx.Equal(1f, MeleeStrengthModel.StaminaPenaltyMultiplier(0f));
            Approx.Equal(1.4f, MeleeStrengthModel.StaminaPenaltyMultiplier(40f));
            Approx.Equal(1.75f, MeleeStrengthModel.StaminaPenaltyMultiplier(100f));
            Approx.Equal(1f, MeleeStrengthModel.StaminaPenaltyMultiplier(-5f));
        }

        [Test]
        public void Strength_SwingStaminaCombinesSkillDiscountAndShortfallPenalty()
        {
            Approx.Equal(1f, MeleeStrengthModel.SwingStaminaMultiplier(1f, 0f));
            Approx.Equal(0.75f, MeleeStrengthModel.SwingStaminaMultiplier(100f, 0f));
            Approx.Equal(1.39f, MeleeStrengthModel.SwingStaminaMultiplier(1f, 39f));
            Approx.Equal(22f, MeleeStrengthModel.SwingStamina(22f, 1f, 0f));
            Approx.Equal(30.58f, MeleeStrengthModel.SwingStamina(22f, 1f, 39f));
            Approx.Equal(16.5f, MeleeStrengthModel.SwingStamina(22f, 100f, 0f));
            Approx.Equal(6f, MeleeStrengthModel.SwingStamina(8f, 100f, 0f));
        }
    }
}
