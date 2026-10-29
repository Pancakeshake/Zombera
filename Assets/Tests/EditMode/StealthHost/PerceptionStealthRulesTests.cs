// Pure rules added by the stealth-host task: the encounter-through-wall guard, the squad-observer scheduler,
// the trespass throttle, witness keying, the combat witness classification and the civilian fallback roll.
using NUnit.Framework;
using Zombera.AI.Perception;
using Zombera.AI.Perception.Actions;
using Zombera.Core.Population;
using Zombera.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class PerceptionEncounterGuardTests
    {
        [Test]
        public void AlertedAlwaysAllowsTheEncounter()
        {
            Assert.That(PerceptionEncounterGuard.Allows(AwarenessState.Alerted, false), Is.True);
            Assert.That(PerceptionEncounterGuard.Allows(AwarenessState.Alerted, true), Is.True);
        }

        [Test]
        public void ChasingTheSameTargetAllowsTheEncounterWithoutSight()
        {
            Assert.That(PerceptionEncounterGuard.Allows(AwarenessState.Unaware, true), Is.True);
            Assert.That(PerceptionEncounterGuard.Allows(AwarenessState.Suspicious, true), Is.True);
        }

        [Test]
        public void MemoryAndUnawareRefuseTheEncounter()
        {
            Assert.That(PerceptionEncounterGuard.Allows(AwarenessState.Unaware, false), Is.False);
            Assert.That(PerceptionEncounterGuard.Allows(AwarenessState.Suspicious, false), Is.False);
            Assert.That(PerceptionEncounterGuard.Allows(AwarenessState.Searching, false), Is.False);
        }
    }

    [TestFixture]
    public sealed class ObserverScheduleTests
    {
        private const float High = 0.25f;
        private const float Low = 1f;

        [Test]
        public void PrioritySelectsTheConfiguredInterval()
        {
            Assert.That(ObserverSchedule.BaseInterval(ObserverPriority.High, High, Low), Is.EqualTo(High));
            Assert.That(ObserverSchedule.BaseInterval(ObserverPriority.Low, High, Low), Is.EqualTo(Low));
        }

        [Test]
        public void BadConfiguredIntervalsFallBackToOneSecond()
        {
            Assert.That(ObserverSchedule.BaseInterval(ObserverPriority.High, 0f, -1f), Is.EqualTo(1f));
            Assert.That(ObserverSchedule.BaseInterval(ObserverPriority.Low, 0.25f, 0f), Is.EqualTo(1f));
        }

        [Test]
        public void BeyondLodDistanceQuadruplesTheInterval()
        {
            Assert.That(ObserverSchedule.EffectiveInterval(ObserverPriority.High, false, High, Low), Is.EqualTo(High));
            Assert.That(ObserverSchedule.EffectiveInterval(ObserverPriority.High, true, High, Low),
                Is.EqualTo(High * ObserverSchedule.LodIntervalMultiplier));
            Assert.That(ObserverSchedule.EffectiveInterval(ObserverPriority.Low, true, High, Low),
                Is.EqualTo(Low * ObserverSchedule.LodIntervalMultiplier));
        }

        [Test]
        public void LodUsesSquaredDistanceAndANonPositiveRadiusDisablesIt()
        {
            Assert.That(ObserverSchedule.IsBeyondLod(60f * 60f, 60f), Is.False);
            Assert.That(ObserverSchedule.IsBeyondLod(60.01f * 60.01f, 60f), Is.True);
            Assert.That(ObserverSchedule.IsBeyondLod(1000f * 1000f, 0f), Is.False);
        }

        [Test]
        public void CapacityAcceptsARegistrationButRefusesANewOneWhenFull()
        {
            Assert.That(ObserverSchedule.HasCapacity(true, 32, 32), Is.True, "re-configuring an existing observer is free");
            Assert.That(ObserverSchedule.HasCapacity(false, 31, 32), Is.True);
            Assert.That(ObserverSchedule.HasCapacity(false, 32, 32), Is.False);
            Assert.That(ObserverSchedule.HasCapacity(false, 0, 0), Is.False);
        }
    }

    [TestFixture]
    public sealed class TrespassThrottleRulesTests
    {
        [Test]
        public void FirstReportAlwaysPasses()
        {
            Assert.That(TrespassThrottleRules.ShouldReport(0f, 100f), Is.True);
            Assert.That(TrespassThrottleRules.ShouldReport(-1f, 100f), Is.True);
        }

        [Test]
        public void ReportsAreTenSecondsApart()
        {
            Assert.That(TrespassThrottleRules.ShouldReport(100f, 109.99f), Is.False);
            Assert.That(TrespassThrottleRules.ShouldReport(100f, 110f), Is.True);
        }

        [Test]
        public void AClockThatWentBackwardsReportsImmediately()
        {
            Assert.That(TrespassThrottleRules.ShouldReport(100f, 50f), Is.True);
        }
    }

    [TestFixture]
    public sealed class WitnessKeyMathTests
    {
        [Test]
        public void APersonObserverKeepsItsPersonKey()
        {
            Assert.That(WitnessKeyMath.ObserverKey(7, 42), Is.EqualTo(PerceptionKeys.Person(7)));
            Assert.That(WitnessKeyMath.VictimKey(7, 42), Is.EqualTo(PerceptionKeys.Person(7)));
        }

        [Test]
        public void AnonymousObserversFallBackToTheUnitKey()
        {
            Assert.That(WitnessKeyMath.ObserverKey(-1, 42), Is.EqualTo(PerceptionKeys.Unit(42)));
            Assert.That(WitnessKeyMath.VictimKey(-1, 42), Is.EqualTo(PerceptionKeys.Unit(42)));
        }

        [Test]
        public void PersonAndUnitKeysNeverCollideForTheSameId()
        {
            Assert.That(WitnessKeyMath.ObserverKey(5, 5), Is.Not.EqualTo(WitnessKeyMath.ObserverKey(-1, 5)));
        }
    }

    [TestFixture]
    public sealed class WitnessClassificationTests
    {
        [Test]
        public void AnAssaultNeedsAHitOnANonHostileNonZombie()
        {
            Assert.That(WitnessClassification.IsAssault(true, true, true, false, false, false, false), Is.True);
        }

        [Test]
        public void MissesSelfHitsZombiesAndHostileTargetsAreNotAssaults()
        {
            Assert.That(WitnessClassification.IsAssault(false, true, true, false, false, false, false), Is.False);
            Assert.That(WitnessClassification.IsAssault(true, false, true, false, false, false, false), Is.False);
            Assert.That(WitnessClassification.IsAssault(true, true, false, false, false, false, false), Is.False);
            Assert.That(WitnessClassification.IsAssault(true, true, true, true, false, false, false), Is.False);
            Assert.That(WitnessClassification.IsAssault(true, true, true, false, true, false, false), Is.False);
            Assert.That(WitnessClassification.IsAssault(true, true, true, false, false, true, false), Is.False);
            Assert.That(WitnessClassification.IsAssault(true, true, true, false, false, false, true), Is.False);
        }

        [Test]
        public void AMurderNeedsAKnownKillerAndANonHostileNonZombieVictim()
        {
            Assert.That(WitnessClassification.IsMurder(true, false, false, false, false, false), Is.True);
            Assert.That(WitnessClassification.IsMurder(false, false, false, false, false, false), Is.False);
            Assert.That(WitnessClassification.IsMurder(true, true, false, false, false, false), Is.False);
            Assert.That(WitnessClassification.IsMurder(true, false, true, false, false, false), Is.False);
            Assert.That(WitnessClassification.IsMurder(true, false, false, true, false, false), Is.False);
            Assert.That(WitnessClassification.IsMurder(true, false, false, false, true, false), Is.False);
            Assert.That(WitnessClassification.IsMurder(true, false, false, false, false, true), Is.False);
        }

        [Test]
        public void TakedownDedupeOnlyCoversTheSameTargetInsideTheWindow()
        {
            Assert.That(WitnessClassification.IsRecentTakedown(true, 10f, 10.5f, 1f), Is.True);
            Assert.That(WitnessClassification.IsRecentTakedown(true, 10f, 11.5f, 1f), Is.False);
            Assert.That(WitnessClassification.IsRecentTakedown(false, 10f, 10.5f, 1f), Is.False);
            Assert.That(WitnessClassification.IsRecentTakedown(true, 10f, 9.5f, 1f), Is.False);
            Assert.That(WitnessClassification.IsRecentTakedown(true, 0f, 0.5f, 1f), Is.False);
        }
    }

    [TestFixture]
    public sealed class CivilianPerceptionRulesTests
    {
        [Test]
        public void FallbackLevelIsStableAndInsideOneToHundred()
        {
            for (var id = 0; id < 200; id++)
            {
                var first = CivilianPerceptionRules.FallbackLevel(id, 4242);
                var second = CivilianPerceptionRules.FallbackLevel(id, 4242);

                Assert.That(first, Is.EqualTo(second), $"civilian {id} is not deterministic");
                Assert.That(first, Is.GreaterThanOrEqualTo(CivilianPerceptionRules.MinLevel));
                Assert.That(first, Is.LessThanOrEqualTo(CivilianPerceptionRules.MaxLevel));
            }
        }

        [Test]
        public void FallbackDiffersBetweenWorldsForAtLeastOneCivilian()
        {
            var differs = false;
            for (var id = 0; id < 20 && !differs; id++)
            {
                differs = CivilianPerceptionRules.FallbackLevel(id, 1) !=
                          CivilianPerceptionRules.FallbackLevel(id, 2);
            }

            Assert.That(differs, Is.True);
        }

        [Test]
        public void APopulationPersonUsesItsRolledPerception()
        {
            const int worldSeed = 777;
            const int personId = 31;
            var rolled = PersonSkills.Roll(personId, worldSeed)[PersonStatKeys.Perception];

            var resolved = CivilianPerceptionRules.Resolve(personId, 99, worldSeed);

            if (rolled > 0) Assert.That(resolved, Is.EqualTo(rolled));
            else Assert.That(resolved, Is.EqualTo(CivilianPerceptionRules.FallbackLevel(99, worldSeed)));
        }

        [Test]
        public void AnAnonymousCivilianUsesTheFallback()
        {
            var resolved = CivilianPerceptionRules.Resolve(-1, 12, 2024);

            Assert.That(resolved, Is.EqualTo(CivilianPerceptionRules.FallbackLevel(12, 2024)));
        }
    }
}
