// The pickpocket v2 skill contest: the design table, its 100% frontiers, the daytime crowd case,
// victim awareness terms, geometry, determinism and the shared eased perception curve.
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class PickpocketModelTests
    {
        private const float Day = 1f;
        private const float Night = 0.08f;
        private const float Dusk = 0.4f;

        private static TheftContext Chance(int thieving, int perception, float light,
            AwarenessState awareness = AwarenessState.Unaware, bool behind = false, bool crouched = false,
            int bystanders = 0)
        {
            return new TheftContext
            {
                Kind = TheftKind.Pickpocket,
                ThievingLevel = thieving,
                VictimPerceptionLevel = perception,
                Light01 = light,
                VictimAwareness = awareness,
                ThiefBehindVictim = behind,
                ThiefCrouched = crouched,
                BystandersNearVictim = bystanders
            };
        }

        private static float Chance(in TheftContext context)
        {
            return ThieveryModel.SuccessChance(in context, PerceptionTestKit.Tuning());
        }

        // 17 table rows from artifacts/stealth/PICKPOCKET.md (the awareness row splits into three).
        [TestCase(1, 1, Day, false, false, 0, 0.30f)]
        [TestCase(50, 50, Day, false, false, 0, 0.30f)]
        [TestCase(50, 50, Night, false, false, 0, 0.58f)]
        [TestCase(100, 1, Day, false, false, 0, 0.80f)]
        [TestCase(100, 1, Day, true, true, 0, 0.95f)]
        [TestCase(100, 1, Day, true, true, 3, 1.00f)]
        [TestCase(100, 15, Night, true, false, 0, 1.00f)]
        [TestCase(100, 30, Night, true, false, 0, 0.96f)]
        [TestCase(100, 30, Night, true, true, 0, 1.00f)]
        [TestCase(100, 50, Night, true, true, 0, 0.90f)]
        [TestCase(100, 100, Night, true, true, 0, 0.73f)]
        [TestCase(1, 100, Night, true, true, 0, 0.23f)]
        [TestCase(75, 20, Night, true, false, 0, 0.98f)]
        [TestCase(75, 20, Dusk, false, false, 0, 0.78f)]
        public void TableRowsMatchTheDesignWithinHalfAPercentagePoint(int thieving, int perception, float light,
            bool behind, bool crouched, int bystanders, float expected)
        {
            float chance = Chance(Chance(thieving, perception, light, AwarenessState.Unaware, behind, crouched,
                bystanders));
            Assert.That(chance, Is.EqualTo(expected).Within(0.005f));
        }

        [TestCase(AwarenessState.Suspicious, 0.78f)]
        [TestCase(AwarenessState.Searching, 0.48f)]
        [TestCase(AwarenessState.Alerted, 0.00f)]
        public void NightAwarenessRowsMatchTheDesign(AwarenessState awareness, float expected)
        {
            float chance = Chance(Chance(100, 1, Night, awareness));
            Assert.That(chance, Is.EqualTo(expected).Within(0.005f));
        }

        [Test]
        public void NightGuaranteedFrontierStandingIsPerception24()
        {
            Assert.That(Chance(Chance(100, 24, Night, behind: true)), Is.EqualTo(1f));
            Assert.That(Chance(Chance(100, 25, Night, behind: true)), Is.LessThan(1f));
        }

        [Test]
        public void NightGuaranteedFrontierCrouchedIsPerception32()
        {
            Assert.That(Chance(Chance(100, 32, Night, behind: true, crouched: true)), Is.EqualTo(1f));
            Assert.That(Chance(Chance(100, 33, Night, behind: true, crouched: true)), Is.LessThan(1f));
        }

        [Test]
        public void NightGuaranteedFrontierAtSkill80StandingIsPerception19()
        {
            Assert.That(Chance(Chance(80, 19, Night, behind: true)), Is.EqualTo(1f));
            Assert.That(Chance(Chance(80, 20, Night, behind: true)), Is.LessThan(1f));
        }

        [Test]
        public void DaytimeCrowdBystandersRaiseTheChance()
        {
            Assert.That(Chance(Chance(100, 1, Day, behind: true, crouched: true)), Is.EqualTo(0.95f).Within(0.005f));
            Assert.That(Chance(Chance(100, 1, Day, behind: true, crouched: true, bystanders: 1)),
                Is.EqualTo(0.98f).Within(0.005f));
        }

        [Test]
        public void DaytimeCrowdTwoBystandersReachHundredOnlyAtPerceptionTwoOrLess()
        {
            Assert.That(Chance(Chance(100, 2, Day, behind: true, crouched: true, bystanders: 2)), Is.EqualTo(1f));
            Assert.That(Chance(Chance(100, 3, Day, behind: true, crouched: true, bystanders: 2)), Is.LessThan(1f));
        }

        [Test]
        public void DaytimeCrowdThreeBystandersReachHundredUpToPerceptionSix()
        {
            Assert.That(Chance(Chance(100, 6, Day, behind: true, crouched: true, bystanders: 3)), Is.EqualTo(1f));
            Assert.That(Chance(Chance(100, 7, Day, behind: true, crouched: true, bystanders: 3)), Is.LessThan(1f));
        }

        [Test]
        public void BystandersAreCappedAtThree()
        {
            float three = Chance(Chance(50, 50, Night, bystanders: 3));
            float ten = Chance(Chance(50, 50, Night, bystanders: 10));
            Assert.That(ten, Is.EqualTo(three).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void AlertedVictimCannotBePickpocketedAtAll()
        {
            Assert.That(Chance(Chance(100, 1, Night, AwarenessState.Alerted, behind: true, crouched: true,
                bystanders: 3)), Is.EqualTo(0f));
            Assert.That(Chance(Chance(1, 100, Day, AwarenessState.Alerted)), Is.EqualTo(0f));
        }

        [Test]
        public void SuspiciousAndSearchingSubtractTheirExactPenalties()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            float unaware = Chance(Chance(60, 40, Night));
            float suspicious = Chance(Chance(60, 40, Night, AwarenessState.Suspicious));
            float searching = Chance(Chance(60, 40, Night, AwarenessState.Searching));

            Assert.That(unaware, Is.LessThan(1f));
            Assert.That(unaware - suspicious, Is.EqualTo(tuning.PickpocketSuspiciousPenalty).Within(0.005f));
            Assert.That(unaware - searching, Is.EqualTo(tuning.PickpocketSearchingPenalty).Within(0.005f));
        }

        [Test]
        public void AwarenessStateTermsAreMonotonic()
        {
            float unaware = Chance(Chance(60, 40, Night));
            float suspicious = Chance(Chance(60, 40, Night, AwarenessState.Suspicious));
            float searching = Chance(Chance(60, 40, Night, AwarenessState.Searching));
            float alerted = Chance(Chance(60, 40, Night, AwarenessState.Alerted));

            Assert.That(suspicious, Is.LessThan(unaware));
            Assert.That(searching, Is.LessThan(suspicious));
            Assert.That(alerted, Is.EqualTo(0f));
        }

        [Test]
        public void IsBehindUsesThePeripheralCone()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var victim = new PVec2(0f, 0f);

            Assert.That(PickpocketRules.IsBehind(victim, 0f, new PVec2(0f, 10f), tuning), Is.False);
            Assert.That(PickpocketRules.IsBehind(victim, 0f, new PVec2(10f, 0f), tuning), Is.False);
            Assert.That(PickpocketRules.IsBehind(victim, 0f, new PVec2(0f, -10f), tuning), Is.True);
            Assert.That(PickpocketRules.IsBehind(victim, 0f, new PVec2(7f, -7f), tuning), Is.True);
            Assert.That(PickpocketRules.IsBehind(victim, 90f, new PVec2(-10f, 0f), tuning), Is.True);
        }

        [Test]
        public void FixedSeedProducesTheSameOutcomeSequence()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Chance(40, 40, 0.4f, behind: true);
            var first = new XorShiftPerceptionRandom(9876u);
            var second = new XorShiftPerceptionRandom(9876u);

            for (int i = 0; i < 200; i++)
            {
                TheftOutcome a = ThieveryModel.Resolve(in context, first, tuning);
                TheftOutcome b = ThieveryModel.Resolve(in context, second, tuning);
                Assert.That(a.Success, Is.EqualTo(b.Success));
                Assert.That(a.Detected, Is.EqualTo(b.Detected));
                Assert.That(a.VictimAlerted, Is.EqualTo(b.VictimAlerted));
                Assert.That(a.NoiseRadius, Is.EqualTo(b.NoiseRadius));
                Assert.That(a.ShoutRadius, Is.EqualTo(b.ShoutRadius));
            }
        }

        [Test]
        public void ObservedRateOverTwentyThousandTrialsStaysWithinOnePercentOfChance()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Chance(50, 50, Night);
            float chance = ThieveryModel.SuccessChance(in context, tuning);

            float observed = Rate(in context, tuning, 20000, 777u);

            Assert.That(observed, Is.EqualTo(chance).Within(0.01f));
        }

        [Test]
        public void GuaranteedCasesSucceedInEveryOneOfTwentyThousandTrials()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Chance(100, 1, Night, behind: true, crouched: true);
            Assert.That(ThieveryModel.SuccessChance(in context, tuning), Is.EqualTo(1f));

            int successes = 0;
            var random = new XorShiftPerceptionRandom(4242u);
            for (int i = 0; i < 20000; i++)
            {
                if (ThieveryModel.Resolve(in context, random, tuning).Success) successes++;
            }

            Assert.That(successes, Is.EqualTo(20000));
        }

        [Test]
        public void FailedPickpocketAlertsTheVictimAndShoutsTwelveMetres()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Chance(50, 50, Night);
            TheftOutcome failure = ThieveryModel.Resolve(in context, new FixedRandom(0.999f), tuning);
            TheftOutcome success = ThieveryModel.Resolve(in context, new FixedRandom(0f), tuning);

            Assert.That(failure.Success, Is.False);
            Assert.That(failure.VictimAlerted, Is.True);
            Assert.That(failure.ShoutRadius, Is.EqualTo(tuning.PickpocketFailShoutRadius).Within(0.001f));
            Assert.That(success.Success, Is.True);
            Assert.That(success.VictimAlerted, Is.False);
            Assert.That(success.ShoutRadius, Is.EqualTo(0f));
        }

        [Test]
        public void PerceptionSkillMultiplierRunsFromOneToTheConfiguredCap()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(PerceptionSkillModel.DetectionMultiplier(1, tuning), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(PerceptionSkillModel.DetectionMultiplier(100, tuning), Is.EqualTo(1.75f).Within(0.0001f));
            Assert.That(PerceptionSkillModel.DetectionMultiplier(50, tuning), Is.EqualTo(1.496f).Within(0.001f));
        }

        [Test]
        public void SharedCurveMidpointAndEndpoints()
        {
            Assert.That(SkillProgressionCurve.Eased(1), Is.EqualTo(0f));
            Assert.That(SkillProgressionCurve.Eased(100), Is.EqualTo(1f));
            Assert.That(SkillProgressionCurve.Eased(50), Is.EqualTo(0.661f).Within(0.001f));
        }

        private static float Rate(in TheftContext context, PerceptionTuning tuning, int trials, uint seed)
        {
            var random = new XorShiftPerceptionRandom(seed);
            int successes = 0;
            for (int i = 0; i < trials; i++)
            {
                if (ThieveryModel.Resolve(in context, random, tuning).Success) successes++;
            }
            return successes / (float)trials;
        }

        private sealed class FixedRandom : IRandomSource
        {
            private readonly float _value;

            public FixedRandom(float value)
            {
                _value = value;
            }

            public float NextFloat01() => _value;
        }
    }
}
