// Accuracy/graze band tests: PLAN.md §1 endpoints, §3 formula, roll bands and seeded distribution.
using NUnit.Framework;
using Zombera.Combat.Melee;
using Zombera.Core;

namespace Zombera.OfflineMelee.Tests
{
    public sealed class AccuracyTests
    {
        private static readonly MeleeClass[] Classes =
        {
            MeleeClass.Blade,
            MeleeClass.Blunt,
            MeleeClass.Improvised,
            MeleeClass.Unarmed
        };

        [TestCase(MeleeClass.Blade, 0.55f, 0.25f, 0.20f, 0.88f, 0.07f, 0.05f)]
        [TestCase(MeleeClass.Blunt, 0.50f, 0.22f, 0.28f, 0.85f, 0.08f, 0.07f)]
        [TestCase(MeleeClass.Improvised, 0.48f, 0.20f, 0.32f, 0.82f, 0.08f, 0.10f)]
        [TestCase(MeleeClass.Unarmed, 0.60f, 0.25f, 0.15f, 0.90f, 0.05f, 0.05f)]
        public void EveryClass_ChancesAtMeleeOneAndHundred_MatchPlanTable(
            MeleeClass meleeClass,
            float hitAtOne,
            float grazeAtOne,
            float missAtOne,
            float hitAtHundred,
            float grazeAtHundred,
            float missAtHundred)
        {
            var profile = MeleeClassProfiles.For(meleeClass);
            var atOne = MeleeAccuracyModel.Compute(in profile, 1f, 1f, 1f);
            var atHundred = MeleeAccuracyModel.Compute(in profile, 100f, 1f, 1f);

            Assert.That(atOne.Hit, Is.EqualTo(hitAtOne).Within(1e-4), meleeClass + " hit @ Melee 1");
            Assert.That(atOne.Graze, Is.EqualTo(grazeAtOne).Within(1e-4), meleeClass + " graze @ Melee 1");
            Assert.That(atOne.Miss, Is.EqualTo(missAtOne).Within(1e-4), meleeClass + " miss @ Melee 1");
            Assert.That(atHundred.Hit, Is.EqualTo(hitAtHundred).Within(1e-4), meleeClass + " hit @ Melee 100");
            Assert.That(atHundred.Graze, Is.EqualTo(grazeAtHundred).Within(1e-4), meleeClass + " graze @ Melee 100");
            Assert.That(atHundred.Miss, Is.EqualTo(missAtHundred).Within(1e-4), meleeClass + " miss @ Melee 100");
        }

        [Test]
        public void EveryClass_ChancesSumToOne_AndMissIsAtLeastFivePercent()
        {
            foreach (var meleeClass in Classes)
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                for (var level = 1; level <= 100; level++)
                {
                    var chances = MeleeAccuracyModel.Compute(in profile, level, 1f, 1f);
                    Assert.That(chances.Hit + chances.Graze + chances.Miss, Is.EqualTo(1f).Within(1e-5),
                        meleeClass + " shares sum to 1 at Melee " + level);
                    Assert.That(chances.Miss, Is.GreaterThanOrEqualTo(0.05f - 1e-6f),
                        meleeClass + " miss >= 5% at Melee " + level);
                    Assert.That(chances.Hit + chances.Graze, Is.LessThanOrEqualTo(0.95f + 1e-6f),
                        meleeClass + " hit + graze <= 95% at Melee " + level);
                }
            }
        }

        [Test]
        public void EveryClass_HitChanceIsMonotonicOverLevelsOneToHundred()
        {
            foreach (var meleeClass in Classes)
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                var previous = MeleeAccuracyModel.Compute(in profile, 1f, 1f, 1f).Hit;
                for (var level = 2; level <= 100; level++)
                {
                    var hit = MeleeAccuracyModel.Compute(in profile, level, 1f, 1f).Hit;
                    Assert.That(hit, Is.GreaterThanOrEqualTo(previous - 1e-6f),
                        meleeClass + " hit dropped at Melee " + level);
                    previous = hit;
                }
            }
        }

        [Test]
        public void EveryClass_Melee50HitGainIsTwoThirdsOfMeleeOneToHundredGain()
        {
            foreach (var meleeClass in Classes)
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                var hitAtOne = MeleeAccuracyModel.Compute(in profile, 1f, 1f, 1f).Hit;
                var hitAtFifty = MeleeAccuracyModel.Compute(in profile, 50f, 1f, 1f).Hit;
                var hitAtHundred = MeleeAccuracyModel.Compute(in profile, 100f, 1f, 1f).Hit;

                var totalGain = hitAtHundred - hitAtOne;
                var halfGain = hitAtFifty - hitAtOne;
                Assert.That(halfGain / totalGain, Is.EqualTo(2.0 / 3.0).Within(0.01),
                    meleeClass + " Melee-50 ease-out shape");
            }
        }

        [TestCase(MeleeClass.Blade)]
        [TestCase(MeleeClass.Blunt)]
        [TestCase(MeleeClass.Improvised)]
        [TestCase(MeleeClass.Unarmed)]
        public void DefenderAgility100_LowersHitByExactlyFifteenPoints(MeleeClass meleeClass)
        {
            var profile = MeleeClassProfiles.For(meleeClass);
            foreach (var meleeLevel in new[] { 1f, 50f, 100f })
            {
                var noDodge = MeleeAccuracyModel.Compute(in profile, meleeLevel, 1f, 1f).Hit;
                var maxDodge = MeleeAccuracyModel.Compute(in profile, meleeLevel, 1f, 100f).Hit;
                Assert.That(noDodge - maxDodge, Is.EqualTo(0.15f).Within(1e-5),
                    meleeClass + " Agility 100 penalty at Melee " + meleeLevel);
            }
        }

        [TestCase(MeleeClass.Blade)]
        [TestCase(MeleeClass.Blunt)]
        [TestCase(MeleeClass.Improvised)]
        [TestCase(MeleeClass.Unarmed)]
        public void StrengthAddsAtMostFivePercentagePoints(MeleeClass meleeClass)
        {
            var profile = MeleeClassProfiles.For(meleeClass);
            foreach (var meleeLevel in new[] { 1f, 50f, 100f })
            {
                var noStrength = MeleeAccuracyModel.Compute(in profile, meleeLevel, 1f, 1f).Hit;
                var maxStrength = MeleeAccuracyModel.Compute(in profile, meleeLevel, 100f, 1f).Hit;
                Assert.That(maxStrength - noStrength, Is.LessThanOrEqualTo(0.05f + 1e-6f),
                    meleeClass + " Strength bonus at Melee " + meleeLevel);
                Assert.That(maxStrength - noStrength, Is.EqualTo(0.05f).Within(1e-5),
                    meleeClass + " Strength bonus is exactly +5 pp below the cap at Melee " + meleeLevel);
            }
        }

        [Test]
        public void Roll_AtExactBandBoundaries_ReturnsSpecifiedOutcomes()
        {
            var chances = new MeleeChances(0.60f, 0.25f, 0.15f);

            Assert.That(RollAt(0.599f, chances), Is.EqualTo(MeleeOutcome.Hit), "just below hit");
            Assert.That(RollAt(0.60f, chances), Is.EqualTo(MeleeOutcome.Graze), "exactly hit -> graze");
            Assert.That(RollAt(0.849f, chances), Is.EqualTo(MeleeOutcome.Graze), "just below hit + graze");
            Assert.That(RollAt(0.85f, chances), Is.EqualTo(MeleeOutcome.Miss), "exactly hit + graze -> miss");
            Assert.That(RollAt(0.851f, chances), Is.EqualTo(MeleeOutcome.Miss), "just above hit + graze");
        }

        [Test]
        public void Roll_UsesExactlyOneDrawPerSwing()
        {
            var chances = new MeleeChances(0.50f, 0.25f, 0.25f);
            var rng = new CountingRandomSource(0.10f);

            var outcome = MeleeAccuracyModel.Roll(in chances, rng);

            Assert.That(outcome, Is.EqualTo(MeleeOutcome.Hit));
            Assert.That(rng.Draws, Is.EqualTo(1), "one NextFloat01 per swing");
        }

        [Test]
        public void TwoHundredThousandSeededRolls_PerClassAndLevel_MatchComputeWithinHalfPoint()
        {
            const int rolls = 200000;
            foreach (var meleeClass in Classes)
            {
                var profile = MeleeClassProfiles.For(meleeClass);
                foreach (var level in new[] { 1f, 50f, 100f })
                {
                    var expected = MeleeAccuracyModel.Compute(in profile, level, 1f, 1f);
                    var rng = new SystemRandomSource(1234 + ((int)meleeClass * 100) + (int)level);
                    var hits = 0;
                    var grazes = 0;
                    for (var i = 0; i < rolls; i++)
                    {
                        var outcome = MeleeAccuracyModel.Roll(in expected, rng);
                        if (outcome == MeleeOutcome.Hit)
                        {
                            hits++;
                        }
                        else if (outcome == MeleeOutcome.Graze)
                        {
                            grazes++;
                        }
                    }

                    var hitRate = (float)hits / rolls;
                    var grazeRate = (float)grazes / rolls;
                    Assert.That(hitRate, Is.EqualTo(expected.Hit).Within(0.005f),
                        meleeClass + " seeded hit rate at Melee " + level);
                    Assert.That(grazeRate, Is.EqualTo(expected.Graze).Within(0.005f),
                        meleeClass + " seeded graze rate at Melee " + level);
                }
            }
        }

        private static MeleeOutcome RollAt(float roll, in MeleeChances chances)
        {
            var rng = new FixedSequenceRandomSource(roll);
            return MeleeAccuracyModel.Roll(in chances, rng);
        }
    }
}
