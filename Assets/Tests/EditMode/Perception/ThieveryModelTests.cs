// Thieving success/detection curves, owned-house exemption, determinism, pocket seeds and the
// container/burglary v1 rule (now on the shared eased curve, with no 0.95 cap).
using NUnit.Framework;
using Zombera.Core;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class ThieveryModelTests
    {
        private const float Tolerance = 1e-4f;

        private sealed class FixedRandom : IRandomSource
        {
            private readonly float _value;

            public FixedRandom(float value)
            {
                _value = value;
            }

            public float NextFloat01() => _value;
        }

        private static TheftContext Context(TheftKind kind, int skill, float light, AwarenessState awareness,
            float witness)
        {
            return new TheftContext
            {
                Kind = kind,
                ThievingLevel = skill,
                Light01 = light,
                VictimPerceptionLevel = 50,
                VictimAwareness = awareness,
                BestWitnessVisibility01 = witness,
                PlayerOwnedHouse = false
            };
        }

        [Test]
        public void SuccessRisesWithThievingSkill()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext low = Context(TheftKind.Container, 1, 0.6f, AwarenessState.Suspicious, 0f);
            TheftContext mid = Context(TheftKind.Container, 50, 0.6f, AwarenessState.Suspicious, 0f);
            TheftContext high = Context(TheftKind.Container, 100, 0.6f, AwarenessState.Suspicious, 0f);

            Assert.That(ThieveryModel.SuccessChance(in mid, tuning),
                Is.GreaterThan(ThieveryModel.SuccessChance(in low, tuning)));
            Assert.That(ThieveryModel.SuccessChance(in high, tuning),
                Is.GreaterThan(ThieveryModel.SuccessChance(in mid, tuning)));
        }

        [Test]
        public void SuccessFallsWithVictimAwareness()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext calm = Context(TheftKind.Container, 50, 0.6f, AwarenessState.Unaware, 0f);
            TheftContext watched = Context(TheftKind.Container, 50, 0.6f, AwarenessState.Suspicious, 0f);
            TheftContext alarmed = Context(TheftKind.Container, 50, 0.6f, AwarenessState.Alerted, 0f);

            Assert.That(ThieveryModel.SuccessChance(in watched, tuning),
                Is.LessThan(ThieveryModel.SuccessChance(in calm, tuning)));
            Assert.That(ThieveryModel.SuccessChance(in alarmed, tuning),
                Is.LessThan(ThieveryModel.SuccessChance(in watched, tuning)));
        }

        [Test]
        public void DarknessHelpsTheThief()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext lit = Context(TheftKind.Burglary, 1, 1f, AwarenessState.Unaware, 0f);
            TheftContext dark = Context(TheftKind.Burglary, 1, 0f, AwarenessState.Unaware, 0f);

            Assert.That(ThieveryModel.SuccessChance(in dark, tuning),
                Is.GreaterThan(ThieveryModel.SuccessChance(in lit, tuning)));
            Assert.That(ThieveryModel.SuccessChance(in dark, tuning)
                - ThieveryModel.SuccessChance(in lit, tuning),
                Is.EqualTo(tuning.TheftDarknessBonus).Within(Tolerance));
        }

        [Test]
        public void ContainerAndBurglaryCanReachCertainSuccess()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext container = Context(TheftKind.Container, 100, 1f, AwarenessState.Unaware, 0f);
            TheftContext burglary = Context(TheftKind.Burglary, 100, 1f, AwarenessState.Unaware, 0f);

            Assert.That(ThieveryModel.SuccessChance(in container, tuning), Is.EqualTo(1f));
            Assert.That(ThieveryModel.SuccessChance(in burglary, tuning), Is.EqualTo(1f));
        }

        [Test]
        public void CertainSuccessNeverFailsInTwentyThousandTrials()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Context(TheftKind.Container, 100, 1f, AwarenessState.Unaware, 0f);
            var random = new XorShiftPerceptionRandom(4242u);
            int successes = 0;
            const int trials = 20000;
            for (int i = 0; i < trials; i++)
            {
                if (ThieveryModel.Resolve(in context, random, tuning).Success) successes++;
            }

            Assert.That(successes, Is.EqualTo(trials));
        }

        [Test]
        public void DetectionRisesWithWitnessVisibilityAndSkillReducesIt()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext unseen = Context(TheftKind.Burglary, 1, 0.5f, AwarenessState.Unaware, 0f);
            TheftContext seen = Context(TheftKind.Burglary, 1, 0.5f, AwarenessState.Unaware, 1f);
            TheftContext seenByExpert = Context(TheftKind.Burglary, 100, 0.5f, AwarenessState.Unaware, 1f);

            Assert.That(ThieveryModel.DetectChance(in seen, false, tuning),
                Is.GreaterThan(ThieveryModel.DetectChance(in unseen, false, tuning)));
            Assert.That(ThieveryModel.DetectChance(in seenByExpert, false, tuning),
                Is.LessThan(ThieveryModel.DetectChance(in seen, false, tuning)));
            Assert.That(ThieveryModel.DetectChance(in seen, true, tuning), Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void OwnedHouseBurglaryIsFreeAndSilent()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Context(TheftKind.Burglary, 1, 1f, AwarenessState.Alerted, 1f);
            context.PlayerOwnedHouse = true;
            var random = new FixedRandom(0.99f);

            TheftOutcome outcome = ThieveryModel.Resolve(in context, random, tuning);

            Assert.That(outcome.Success, Is.True);
            Assert.That(outcome.Detected, Is.False);
            Assert.That(outcome.IsCrime, Is.False);
            Assert.That(outcome.VictimAlerted, Is.False);
            Assert.That(outcome.ThievingXp, Is.EqualTo(0f));
            Assert.That(outcome.SuccessChance, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(outcome.DetectChance, Is.EqualTo(0f).Within(Tolerance));
            Assert.That(outcome.NoiseRadius, Is.EqualTo(tuning.TheftNoiseRadiusContainer).Within(Tolerance));
        }

        [Test]
        public void OwnedHousePickpocketIsStillACrime()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Context(TheftKind.Pickpocket, 50, 0.5f, AwarenessState.Unaware, 0f);
            context.PlayerOwnedHouse = true;

            TheftOutcome outcome = ThieveryModel.Resolve(in context, new FixedRandom(0f), tuning);

            Assert.That(outcome.IsCrime, Is.True);
            Assert.That(outcome.ThievingXp, Is.GreaterThan(0f));
        }

        [Test]
        public void SameSeedProducesTheSameOutcomeSequence()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Context(TheftKind.Burglary, 40, 0.4f, AwarenessState.Suspicious, 0.5f);
            var first = new XorShiftPerceptionRandom(9876u);
            var second = new XorShiftPerceptionRandom(9876u);

            for (int i = 0; i < 200; i++)
            {
                TheftOutcome a = ThieveryModel.Resolve(in context, first, tuning);
                TheftOutcome b = ThieveryModel.Resolve(in context, second, tuning);
                Assert.That(a.Success, Is.EqualTo(b.Success));
                Assert.That(a.Detected, Is.EqualTo(b.Detected));
                Assert.That(a.NoiseRadius, Is.EqualTo(b.NoiseRadius));
                Assert.That(a.ThievingXp, Is.EqualTo(b.ThievingXp));
            }
        }

        [Test]
        public void ObservedSuccessRateMatchesTheModelWithinTwoPercent()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Context(TheftKind.Container, 50, 0.6f, AwarenessState.Suspicious, 0f);
            float chance = ThieveryModel.SuccessChance(in context, tuning);
            Assert.That(chance, Is.GreaterThan(0.2f));
            Assert.That(chance, Is.LessThan(0.9f));

            var random = new XorShiftPerceptionRandom(777u);
            const int trials = 20000;
            int successes = 0;
            for (int i = 0; i < trials; i++)
            {
                if (ThieveryModel.Resolve(in context, random, tuning).Success) successes++;
            }

            Assert.That(successes / (float)trials, Is.EqualTo(chance).Within(0.02f));
        }

        [Test]
        public void NoiseRadiusDoublesOnFailureAndXpFollowsTheResult()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TheftContext context = Context(TheftKind.Burglary, 1, 1f, AwarenessState.Unaware, 0f);
            context.PlayerOwnedHouse = false;

            TheftOutcome success = ThieveryModel.Resolve(in context, new FixedRandom(0f), tuning);
            TheftOutcome failure = ThieveryModel.Resolve(in context, new FixedRandom(0.999f), tuning);

            Assert.That(success.Success, Is.True);
            Assert.That(failure.Success, Is.False);
            Assert.That(success.NoiseRadius, Is.EqualTo(tuning.TheftNoiseRadiusBurglary).Within(Tolerance));
            Assert.That(failure.NoiseRadius, Is.EqualTo(tuning.TheftNoiseRadiusBurglary * 2f).Within(Tolerance));
            Assert.That(success.ThievingXp, Is.EqualTo(tuning.ThievingXpSuccess).Within(Tolerance));
            Assert.That(failure.ThievingXp, Is.EqualTo(tuning.ThievingXpFail).Within(Tolerance));
        }

        [Test]
        public void PocketSeedIsStablePerPersonAndWorld()
        {
            uint first = ThieveryModel.PocketSeed(7, 42);
            uint again = ThieveryModel.PocketSeed(7, 42);
            uint otherPerson = ThieveryModel.PocketSeed(8, 42);
            uint otherWorld = ThieveryModel.PocketSeed(7, 43);

            Assert.That(first, Is.EqualTo(again));
            Assert.That(first, Is.Not.EqualTo(otherPerson));
            Assert.That(first, Is.Not.EqualTo(otherWorld));
        }
    }
}
