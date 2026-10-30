// SiegeSim: arrival, weakest-first damage, breach, kill caps, determinism and the negative-stamp guard.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    [TestFixture]
    public sealed class RaidsSiegeSimTests
    {
        private readonly RaidTuning _tuning = RaidTuning.CreateDefault();

        [Test]
        public void Step_AdvancesBySpeedForOneHour_100mAt40Leaves60()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            inputs.ArrivalDistanceMetres = 100f;
            inputs.SpeedMetresPerHour = 40f;
            var state = SiegeState.Create(10, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.Arrived, Is.False);
            Assert.That(state.DistanceRemainingMetres, Is.EqualTo(60f).Within(1e-5f));
            Assert.That(outcome.DamageDealt, Is.EqualTo(0f));
        }

        [Test]
        public void Step_80mAt40_ArrivesOnTheSecondHour()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            inputs.ArrivalDistanceMetres = 80f;
            inputs.SpeedMetresPerHour = 40f;
            var state = SiegeState.Create(10, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var first = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(first.Arrived, Is.False);
            var second = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(second.Arrived, Is.True);
            Assert.That(state.DistanceRemainingMetres, Is.EqualTo(0f));
        }

        [Test]
        public void Step_NoDamageBeforeArrival()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            inputs.ArrivalDistanceMetres = 100f;
            var state = SiegeState.Create(10, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.DamageDealt, Is.EqualTo(0f));
            Assert.That(outcome.DamageByStructure[0], Is.EqualTo(0f));
        }

        [Test]
        public void Step_OnArrival_Applies10RaidersTimes5_50Damage()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            inputs.DamagePerRaiderHour = 5f;
            var state = SiegeState.Create(10, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.DamageDealt, Is.EqualTo(50f));
            Assert.That(outcome.DamageByStructure[0], Is.EqualTo(50f));
            Assert.That(outcome.Breached, Is.False);
        }

        [Test]
        public void Step_DamageGoesToTheWeakestStructureFirst_NotArrayOrder()
        {
            // 20 raiders x 1 damage: the 30 hp second entry is weakest, so only it is hit.
            var inputs = RaidsTestSupport.SiegeAtWall(
                new RaidPerimeterStructure(100f, 0f),
                new RaidPerimeterStructure(30f, 0f));
            inputs.DamagePerRaiderHour = 1f;
            var state = SiegeState.Create(20, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.DamageByStructure[0], Is.EqualTo(0f));
            Assert.That(outcome.DamageByStructure[1], Is.EqualTo(20f));
        }

        [Test]
        public void Step_DamageSpillsToTheNextWeakest_40Splits30Plus10()
        {
            // Weakest has 30 hp; 8 raiders x 5 = 40 damage -> 30 breaks it, 10 spills to the 100 hp wall.
            var inputs = RaidsTestSupport.SiegeAtWall(
                new RaidPerimeterStructure(30f, 0f),
                new RaidPerimeterStructure(100f, 0f));
            inputs.DamagePerRaiderHour = 5f;
            var state = SiegeState.Create(8, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.DamageByStructure[0], Is.EqualTo(30f));
            Assert.That(outcome.DamageByStructure[1], Is.EqualTo(10f));
            Assert.That(outcome.StructuresBroken, Is.EqualTo(1));
            Assert.That(outcome.Breached, Is.True);
        }

        [Test]
        public void Step_BreachFlagTurnsOn_WhenHpReachesZero()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(20f, 0f));
            inputs.DamagePerRaiderHour = 5f;
            var state = SiegeState.Create(5, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.DamageByStructure[0], Is.EqualTo(20f));
            Assert.That(outcome.Breached, Is.True);
            Assert.That(outcome.StructuresBroken, Is.EqualTo(1));
        }

        [Test]
        public void Step_BreachFlagStaysOff_WhenDamageIsBelowHp()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            inputs.DamagePerRaiderHour = 5f;
            var state = SiegeState.Create(5, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.DamageDealt, Is.EqualTo(25f));
            Assert.That(outcome.Breached, Is.False);
        }

        [Test]
        public void Step_BackFacingStructureIsNotDamaged_EvenWhenWeaker()
        {
            // Approach 0 deg; the 10 hp structure faces 180 deg and must be ignored.
            var inputs = RaidsTestSupport.SiegeAtWall(
                new RaidPerimeterStructure(50f, 0f),
                new RaidPerimeterStructure(10f, 180f));
            inputs.DamagePerRaiderHour = 5f;
            var state = SiegeState.Create(4, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.DamageByStructure[0], Is.EqualTo(20f));
            Assert.That(outcome.DamageByStructure[1], Is.EqualTo(0f));
        }

        [Test]
        public void Step_KillsNeverExceedRaiders_TwoRaidersAgainst200Nominal()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            inputs.TrapKillsPerHour = 100f;
            inputs.TowerKillsPerHour = 100f;
            var state = SiegeState.Create(2, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.RaidersKilled, Is.EqualTo(2));
            Assert.That(outcome.RaidersRemaining, Is.EqualTo(0));
            Assert.That(state.RaidersKilled, Is.EqualTo(2));
        }

        [Test]
        public void Step_NominalKillsWithZeroJitter_3TrapsPlus1TowerKills4()
        {
            var tuning = _tuning;
            tuning.SiegeKillJitter = 0f;
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(1000f, 0f));
            inputs.TrapKillsPerHour = 3f;
            inputs.TowerKillsPerHour = 1f;
            var state = SiegeState.Create(8, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Step(ref state, inputs, tuning, ref rng);
            Assert.That(outcome.RaidersKilled, Is.EqualTo(4));
            Assert.That(outcome.RaidersRemaining, Is.EqualTo(4));
        }

        [Test]
        public void Step_AfterRaidersReachZero_NextHourDealsNoDamage()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            inputs.DamagePerRaiderHour = 5f;
            inputs.TrapKillsPerHour = 10f;
            var tuning = _tuning;
            tuning.SiegeKillJitter = 0f;
            var state = SiegeState.Create(1, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var first = SiegeSim.Step(ref state, inputs, tuning, ref rng);
            Assert.That(first.DamageDealt, Is.EqualTo(5f));
            Assert.That(first.RaidersRemaining, Is.EqualTo(0));

            var second = SiegeSim.Step(ref state, inputs, tuning, ref rng);
            Assert.That(second.DamageDealt, Is.EqualTo(0f));
            Assert.That(second.RaidersKilled, Is.EqualTo(0));
        }

        [Test]
        public void Resolve_ThreeHours_RunsThreeStepsAnd30Damage()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(1000f, 0f));
            inputs.DamagePerRaiderHour = 1f;
            var state = SiegeState.Create(10, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Resolve(3f, ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.Steps, Is.EqualTo(3));
            Assert.That(state.StepsTaken, Is.EqualTo(3));
            Assert.That(outcome.DamageDealt, Is.EqualTo(30f));
        }

        [Test]
        public void ExpectFail_CorruptedNegativeStamp_ProducesZeroSteps_NotACrash()
        {
            // PLAN §7B.3 expect-fail control: the §7B.1 "clamped to >= 0" guard must yield a
            // zero-step verdict, so a corrupted negative stamp can never look like a passing run.
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            var state = SiegeState.Create(10, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Resolve(-5f, ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.Steps, Is.EqualTo(0));
            Assert.That(state.StepsTaken, Is.EqualTo(0));
            Assert.That(outcome.DamageDealt, Is.EqualTo(0f));
        }

        [Test]
        public void Resolve_NaNAndZeroStamps_ProduceZeroSteps()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            var state = SiegeState.Create(10, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            Assert.That(SiegeSim.Resolve(float.NaN, ref state, inputs, _tuning, ref rng).Steps, Is.EqualTo(0));
            Assert.That(SiegeSim.Resolve(0f, ref state, inputs, _tuning, ref rng).Steps, Is.EqualTo(0));
            Assert.That(state.StepsTaken, Is.EqualTo(0));
        }

        [Test]
        public void Resolve_InfiniteStamp_IsCappedAtMaxResolveHours_720()
        {
            var inputs = RaidsTestSupport.SiegeAtWall();
            var state = SiegeState.Create(4, inputs);
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var outcome = SiegeSim.Resolve(float.PositiveInfinity, ref state, inputs, _tuning, ref rng);
            Assert.That(outcome.Steps, Is.EqualTo(720));
        }

        [Test]
        public void Resolve_SameSeed_ProducesByteIdenticalOutcomeOver12Hours()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(
                new RaidPerimeterStructure(500f, 0f),
                new RaidPerimeterStructure(300f, 20f));
            inputs.DamagePerRaiderHour = 3f;
            inputs.TrapKillsPerHour = 2f;
            inputs.TowerKillsPerHour = 1f;

            var stateA = SiegeState.Create(12, inputs);
            var stateB = SiegeState.Create(12, inputs);
            var rngA = default(DeterministicRandom);
            var rngB = default(DeterministicRandom);
            rngA.Seed(777, 42, 24);
            rngB.Seed(777, 42, 24);

            var first = SiegeSim.Resolve(12f, ref stateA, inputs, _tuning, ref rngA);
            var second = SiegeSim.Resolve(12f, ref stateB, inputs, _tuning, ref rngB);

            RaidsTestSupport.AssertOutcomeBitsEqual(first, second);
            Assert.That(rngA.State, Is.EqualTo(rngB.State));
        }

        [Test]
        public void Resolve_DifferentSeed_ChangesTheKillSequenceOver24Hours()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(10000f, 0f));
            inputs.DamagePerRaiderHour = 1f;
            inputs.TrapKillsPerHour = 4f;

            var stateA = SiegeState.Create(200, inputs);
            var stateB = SiegeState.Create(200, inputs);
            var rngA = default(DeterministicRandom);
            var rngB = default(DeterministicRandom);
            rngA.Seed(1, 2, 3);
            rngB.Seed(9, 8, 7);

            var first = SiegeSim.Resolve(24f, ref stateA, inputs, _tuning, ref rngA);
            var second = SiegeSim.Resolve(24f, ref stateB, inputs, _tuning, ref rngB);

            var differs = first.RaidersKilled != second.RaidersKilled
                || RaidsTestSupport.Bits(first.DamageDealt) != RaidsTestSupport.Bits(second.DamageDealt);
            Assert.That(differs, Is.True);
        }

        [Test]
        public void Create_ZeroArrivalDistance_StartsArrived()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            var state = SiegeState.Create(5, inputs);
            Assert.That(state.Arrived, Is.True);
            Assert.That(state.DistanceRemainingMetres, Is.EqualTo(0f));
            Assert.That(state.DamageByStructure.Length, Is.EqualTo(1));
        }

        [Test]
        public void Create_ClampsNegativeRaidersToZero()
        {
            var inputs = RaidsTestSupport.SiegeAtWall(new RaidPerimeterStructure(100f, 0f));
            var state = SiegeState.Create(-5, inputs);
            Assert.That(state.RaidersRemaining, Is.EqualTo(0));
        }
    }
}
