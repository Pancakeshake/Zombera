// Takedown rules: the design table, the guaranteed frontiers, every refusal reason, one draw and the
// consequences of success / failure.
using NUnit.Framework;
using Zombera.Core;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class TakedownRulesTests
    {
        private const float Day = 1f;
        private const float Night = 0.08f;

        private static TakedownContext Context(int skill = 100, int perception = 1, float light = Day,
            AwarenessState awareness = AwarenessState.Unaware, TakedownTargetType type = TakedownTargetType.Civilian,
            TakedownMode mode = TakedownMode.Assassinate, TakedownWeaponClass weapon = TakedownWeaponClass.Blade,
            PerceptionPosture posture = PerceptionPosture.Crouching, bool downed = false, bool hostile = false,
            float reach = 1.8f, float attackerZ = -1f)
        {
            return new TakedownContext
            {
                TakedownLevel = skill,
                TargetPerceptionLevel = perception,
                TargetAwareness = awareness,
                TargetType = type,
                Mode = mode,
                Weapon = weapon,
                AttackerPosture = posture,
                AttackerPos = new PVec2(0f, attackerZ),
                TargetPos = new PVec2(0f, 0f),
                TargetFacingYaw = 0f,
                WeaponReach = reach,
                TargetDowned = downed,
                TargetHostile = hostile,
                Light01 = light
            };
        }

        private static float Chance(in TakedownContext context)
        {
            return TakedownRules.Evaluate(in context, PerceptionTestKit.Tuning()).Success01;
        }

        [TestCase(1, 1, Day, TakedownTargetType.Civilian, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 0.55f)]
        [TestCase(1, 1, Night, TakedownTargetType.Civilian, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 0.73f)]
        [TestCase(50, 50, Night, TakedownTargetType.Civilian, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 0.80f)]
        [TestCase(50, 50, Night, TakedownTargetType.Civilian, TakedownMode.Knockout, TakedownWeaponClass.Unarmed, 0.70f)]
        [TestCase(100, 1, Day, TakedownTargetType.Civilian, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 1.00f)]
        [TestCase(100, 50, Night, TakedownTargetType.Civilian, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 0.99f)]
        [TestCase(100, 50, Night, TakedownTargetType.Civilian, TakedownMode.Knockout, TakedownWeaponClass.Unarmed, 0.89f)]
        [TestCase(100, 100, Night, TakedownTargetType.Civilian, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 0.83f)]
        [TestCase(100, 50, Night, TakedownTargetType.ArmedGuard, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 0.79f)]
        [TestCase(100, 50, Night, TakedownTargetType.ArmedGuard, TakedownMode.Knockout, TakedownWeaponClass.Blunt, 0.74f)]
        [TestCase(1, 1, Day, TakedownTargetType.Zombie, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 0.55f)]
        [TestCase(50, 1, Day, TakedownTargetType.Zombie, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 0.91f)]
        [TestCase(100, 1, Day, TakedownTargetType.Zombie, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 1.00f)]
        [TestCase(100, 1, Day, TakedownTargetType.HeavyZombie, TakedownMode.Assassinate, TakedownWeaponClass.Blade, 0.80f)]
        public void TableRowsMatchTheDesignWithinHalfAPercentagePoint(int skill, int perception, float light,
            TakedownTargetType type, TakedownMode mode, TakedownWeaponClass weapon, float expected)
        {
            Assert.That(Chance(Context(skill, perception, light, AwarenessState.Unaware, type, mode, weapon)),
                Is.EqualTo(expected).Within(0.005f));
        }

        [Test]
        public void SuspiciousTargetAppliesItsExactPenalty()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            float calm = Chance(Context(50, 50, Night));
            float suspicious = Chance(Context(50, 50, Night, AwarenessState.Suspicious));

            Assert.That(calm, Is.LessThan(1f));
            Assert.That(calm - suspicious, Is.EqualTo(tuning.TakedownSuspiciousPenalty).Within(0.005f));
        }

        [Test]
        public void NightGuaranteedFrontiersForBladeBluntAndChoke()
        {
            Assert.That(Chance(Context(100, 47, Night, mode: TakedownMode.Assassinate)), Is.EqualTo(1f));
            Assert.That(Chance(Context(100, 48, Night, mode: TakedownMode.Assassinate)), Is.LessThan(1f));
            Assert.That(Chance(Context(100, 37, Night, mode: TakedownMode.Knockout,
                weapon: TakedownWeaponClass.Blunt)), Is.EqualTo(1f));
            Assert.That(Chance(Context(100, 38, Night, mode: TakedownMode.Knockout,
                weapon: TakedownWeaponClass.Blunt)), Is.LessThan(1f));
            Assert.That(Chance(Context(100, 28, Night, mode: TakedownMode.Knockout,
                weapon: TakedownWeaponClass.Unarmed)), Is.EqualTo(1f));
            Assert.That(Chance(Context(100, 29, Night, mode: TakedownMode.Knockout,
                weapon: TakedownWeaponClass.Unarmed)), Is.LessThan(1f));
        }

        [Test]
        public void SkillEightyBladeFrontierIsPerception38()
        {
            Assert.That(Chance(Context(80, 38, Night)), Is.EqualTo(1f));
            Assert.That(Chance(Context(80, 39, Night)), Is.LessThan(1f));
        }

        [Test]
        public void ZombiesAreGuaranteedFromSkillSeventyDayOrNight()
        {
            Assert.That(Chance(Context(70, 100, Day, type: TakedownTargetType.Zombie)), Is.EqualTo(1f));
            Assert.That(Chance(Context(60, 100, Day, type: TakedownTargetType.Zombie)),
                Is.EqualTo(0.97f).Within(0.005f));
        }

        [Test]
        public void EveryBlockReasonIsReachableInPriorityOrder()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(Evaluate(Context(posture: PerceptionPosture.Upright), tuning).BlockReason,
                Is.EqualTo(TakedownBlockReason.NotInStealthPosture));
            Assert.That(Evaluate(Context(downed: true, posture: PerceptionPosture.Upright), tuning).BlockReason,
                Is.EqualTo(TakedownBlockReason.NotInStealthPosture));
            Assert.That(Evaluate(Context(downed: true, attackerZ: -5f), tuning).BlockReason,
                Is.EqualTo(TakedownBlockReason.TargetDowned));
            Assert.That(Evaluate(Context(attackerZ: -5f), tuning).BlockReason,
                Is.EqualTo(TakedownBlockReason.OutOfReach));
            Assert.That(Evaluate(Context(attackerZ: 1f), tuning).BlockReason,
                Is.EqualTo(TakedownBlockReason.NotBehind));
            Assert.That(Evaluate(Context(attackerZ: -5f, awareness: AwarenessState.Searching), tuning).BlockReason,
                Is.EqualTo(TakedownBlockReason.OutOfReach));
            Assert.That(Evaluate(Context(awareness: AwarenessState.Searching), tuning).BlockReason,
                Is.EqualTo(TakedownBlockReason.TargetAware));
            Assert.That(Evaluate(Context(awareness: AwarenessState.Alerted), tuning).BlockReason,
                Is.EqualTo(TakedownBlockReason.TargetAware));
            Assert.That(Evaluate(Context(type: TakedownTargetType.Zombie, mode: TakedownMode.Knockout,
                weapon: TakedownWeaponClass.Blunt), tuning).BlockReason,
                Is.EqualTo(TakedownBlockReason.NoKnockoutOnZombie));
            Assert.That(Evaluate(Context(mode: TakedownMode.Knockout, weapon: TakedownWeaponClass.Blade), tuning)
                .BlockReason, Is.EqualTo(TakedownBlockReason.NoWeaponForMode));
            Assert.That(Evaluate(Context(mode: TakedownMode.Assassinate, weapon: TakedownWeaponClass.Blunt), tuning)
                .BlockReason, Is.EqualTo(TakedownBlockReason.NoWeaponForMode));
        }

        [Test]
        public void RefusedTakedownsHaveNoChance()
        {
            TakedownOpportunity opportunity = TakedownRules.Evaluate(Context(attackerZ: 1f),
                PerceptionTestKit.Tuning());
            Assert.That(opportunity.Allowed, Is.False);
            Assert.That(opportunity.Success01, Is.EqualTo(0f));
        }

        [Test]
        public void RearConeIsSixtyDegreesFromTheBack()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            Assert.That(TakedownRules.IsBehind(Context(attackerZ: -1f), tuning), Is.True);
            Assert.That(TakedownRules.IsBehind(Context(attackerZ: 1f), tuning), Is.False);

            var atBackEdge = new TakedownContext
            {
                AttackerPosture = PerceptionPosture.Crouching,
                AttackerPos = new PVec2(MathBoundaryX(120f), MathBoundaryZ(120f)),
                TargetPos = new PVec2(0f, 0f),
                TargetFacingYaw = 0f
            };
            Assert.That(TakedownRules.IsBehind(in atBackEdge, tuning), Is.True);

            var outside = atBackEdge;
            outside.AttackerPos = new PVec2(MathBoundaryX(119f), MathBoundaryZ(119f));
            Assert.That(TakedownRules.IsBehind(in outside, tuning), Is.False);
        }

        [Test]
        public void AllowedResolveDrawsExactlyOnceAndRefusedDrawsNone()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var random = new CountingRandom();

            TakedownRules.Resolve(Context(skill: 50, perception: 50, light: Night), random, tuning);
            Assert.That(random.Calls, Is.EqualTo(1));

            random.Calls = 0;
            TakedownRules.Resolve(Context(attackerZ: 1f), random, tuning);
            Assert.That(random.Calls, Is.EqualTo(0));
        }

        [Test]
        public void SuccessfulKnifeCarriesNoiseXpAndCivilianStanding()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TakedownOutcome outcome = TakedownRules.Resolve(Context(100, 1, Night),
                new FixedRandom(0f), tuning);

            Assert.That(outcome.Allowed, Is.True);
            Assert.That(outcome.Success, Is.True);
            Assert.That(outcome.NoiseRadius, Is.EqualTo(2f).Within(0.001f));
            Assert.That(outcome.ShoutRadius, Is.EqualTo(0f));
            Assert.That(outcome.ActWindowSeconds, Is.EqualTo(0f));
            Assert.That(outcome.Xp, Is.EqualTo(tuning.TakedownXpSuccess).Within(0.001f));
            Assert.That(outcome.TargetAlerted, Is.False);
            Assert.That(outcome.StandingDelta, Is.EqualTo(-15));
        }

        [Test]
        public void SuccessfulChokeHasAWindowAndKnockoutStanding()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TakedownOutcome outcome = TakedownRules.Resolve(
                Context(100, 1, Night, mode: TakedownMode.Knockout, weapon: TakedownWeaponClass.Unarmed),
                new FixedRandom(0f), tuning);

            Assert.That(outcome.Success, Is.True);
            Assert.That(outcome.NoiseRadius, Is.EqualTo(1f).Within(0.001f));
            Assert.That(outcome.ActWindowSeconds, Is.EqualTo(2.5f).Within(0.001f));
            Assert.That(outcome.StandingDelta, Is.EqualTo(-5));
        }

        [Test]
        public void FailedTakedownStrugglesShoutsAndAlertsTheTarget()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TakedownOutcome human = TakedownRules.Resolve(Context(50, 50, Night), new FixedRandom(0.999f), tuning);
            TakedownOutcome zombie = TakedownRules.Resolve(
                Context(50, 1, Day, type: TakedownTargetType.Zombie), new FixedRandom(0.999f), tuning);

            Assert.That(human.Success, Is.False);
            Assert.That(human.TargetAlerted, Is.True);
            Assert.That(human.NoiseRadius, Is.EqualTo(tuning.TakedownFailNoise).Within(0.001f));
            Assert.That(human.ShoutRadius, Is.EqualTo(tuning.TakedownFailShoutHuman).Within(0.001f));
            Assert.That(human.Xp, Is.EqualTo(tuning.TakedownXpFail).Within(0.001f));
            Assert.That(zombie.ShoutRadius, Is.EqualTo(tuning.TakedownFailShoutZombie).Within(0.001f));
            Assert.That(zombie.StandingDelta, Is.EqualTo(0));
        }

        [Test]
        public void HostileCiviliansCarryNoStandingChange()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TakedownOutcome outcome = TakedownRules.Resolve(Context(100, 1, Night, hostile: true),
                new FixedRandom(0f), tuning);
            Assert.That(outcome.StandingDelta, Is.EqualTo(0));
        }

        [Test]
        public void RefusedResolveIsInert()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            TakedownOutcome outcome = TakedownRules.Resolve(Context(attackerZ: 1f), new FixedRandom(0f), tuning);

            Assert.That(outcome.Allowed, Is.False);
            Assert.That(outcome.Success, Is.False);
            Assert.That(outcome.NoiseRadius, Is.EqualTo(0f));
            Assert.That(outcome.Xp, Is.EqualTo(0f));
            Assert.That(outcome.StandingDelta, Is.EqualTo(0));
        }

        [Test]
        public void ImprovisedIsAppendedAndHasNoTakedownInEitherMode()
        {
            // Melee's Improvised class (its value 2) is appended here as value 3 so no existing value moves.
            Assert.That((int)TakedownWeaponClass.Improvised, Is.EqualTo(3));

            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            Assert.That(Evaluate(Context(mode: TakedownMode.Assassinate, weapon: TakedownWeaponClass.Improvised), tuning)
                .BlockReason, Is.EqualTo(TakedownBlockReason.NoWeaponForMode));
            Assert.That(Evaluate(Context(mode: TakedownMode.Knockout, weapon: TakedownWeaponClass.Improvised), tuning)
                .BlockReason, Is.EqualTo(TakedownBlockReason.NoWeaponForMode));
        }

        [Test]
        public void ImprovisedResolveIsInert()
        {
            TakedownOutcome outcome = TakedownRules.Resolve(
                Context(mode: TakedownMode.Knockout, weapon: TakedownWeaponClass.Improvised),
                new FixedRandom(0f), PerceptionTestKit.Tuning());

            Assert.That(outcome.Allowed, Is.False);
            Assert.That(outcome.Success, Is.False);
            Assert.That(outcome.NoiseRadius, Is.EqualTo(0f));
            Assert.That(outcome.Xp, Is.EqualTo(0f));
        }

        private static float MathBoundaryX(float degrees) =>
            System.MathF.Sin(degrees * System.MathF.PI / 180f) * 2f;

        private static float MathBoundaryZ(float degrees) =>
            System.MathF.Cos(degrees * System.MathF.PI / 180f) * 2f;

        private static TakedownOpportunity Evaluate(in TakedownContext context, PerceptionTuning tuning)
        {
            return TakedownRules.Evaluate(in context, tuning);
        }

        private sealed class CountingRandom : IRandomSource
        {
            public int Calls;

            public float NextFloat01()
            {
                Calls++;
                return 0f;
            }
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
