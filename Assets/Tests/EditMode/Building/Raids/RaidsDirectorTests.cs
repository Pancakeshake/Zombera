// RaidDirector: hand-computed §7A.2 formula points, night/falloff terms, gates and draw count.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    [TestFixture]
    public sealed class RaidsDirectorTests
    {
        private const float OneMinusEToMinusOne = 0.6321205588f;
        private readonly RaidTuning _tuning = RaidTuning.CreateDefault();

        [Test]
        public void Heat01_AtHeatRef120_IsOneMinusEToMinusOne_0p6321206()
        {
            Assert.That(
                RaidDirector.Heat01(120f, _tuning),
                Is.EqualTo(OneMinusEToMinusOne).Within(RaidsTestSupport.Epsilon));
        }

        [Test]
        public void Value01_AtValueRef2000_IsOneMinusEToMinusOne_0p6321206()
        {
            Assert.That(
                RaidDirector.Value01(2000f, _tuning),
                Is.EqualTo(OneMinusEToMinusOne).Within(RaidsTestSupport.Epsilon));
        }

        [Test]
        public void Chance_HeatOnly_At120_Is0p35Times0p6321206_0p2212422()
        {
            var tuning = _tuning;
            tuning.KValue = 0f;
            tuning.KNight = 0f;
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Heat = 120f;

            Assert.That(
                RaidDirector.Chance01(inputs, tuning),
                Is.EqualTo(0.35f * OneMinusEToMinusOne).Within(RaidsTestSupport.Epsilon));
        }

        [Test]
        public void Chance_ValueOnly_At2000_Is0p30Times0p6321206_0p1896362()
        {
            var tuning = _tuning;
            tuning.KHeat = 0f;
            tuning.KNight = 0f;
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.BaseValue = 2000f;

            Assert.That(
                RaidDirector.Chance01(inputs, tuning),
                Is.EqualTo(0.30f * OneMinusEToMinusOne).Within(RaidsTestSupport.Epsilon));
        }

        [Test]
        public void Chance_NightOnly_PressureClampedAt1_Is0p35()
        {
            // 0.35 * night01(22:00)=1 * pressure01(30 zombies / 20) = 0.35.
            var tuning = _tuning;
            tuning.KHeat = 0f;
            tuning.KValue = 0f;
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Hour = 22f;
            inputs.ZombiesNear = 30f;

            Assert.That(RaidDirector.Chance01(inputs, tuning), Is.EqualTo(0.35f).Within(1e-6f));
        }

        [Test]
        public void Chance_AllTerms_Heat120Value2000NightPressure20_Is0p7608784()
        {
            // 0.2212422 (heat) + 0.1896362 (value) + 0.35 (night) = 0.7608784.
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Heat = 120f;
            inputs.BaseValue = 2000f;
            inputs.Hour = 22f;
            inputs.ZombiesNear = 20f;

            Assert.That(
                RaidDirector.Chance01(inputs, _tuning),
                Is.EqualTo(0.76087836f).Within(RaidsTestSupport.Epsilon));
        }

        [Test]
        public void Chance_ClampsToOne_WhenTheWeightedSumIs3p16()
        {
            var tuning = _tuning;
            tuning.KHeat = 5f;
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Heat = 120f;

            // 5 * 0.6321206 = 3.1606 -> clamp01 -> 1.
            Assert.That(RaidDirector.Chance01(inputs, tuning), Is.EqualTo(1f));
        }

        [Test]
        public void Pressure01_ClampsAtPressureRef_TenOfTwentyIsHalf()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.ZombiesNear = 10f;
            Assert.That(RaidDirector.Pressure01(inputs, _tuning), Is.EqualTo(0.5f));

            inputs.ZombiesNear = 20f;
            Assert.That(RaidDirector.Pressure01(inputs, _tuning), Is.EqualTo(1f));

            inputs.ZombiesNear = 40f;
            Assert.That(RaidDirector.Pressure01(inputs, _tuning), Is.EqualTo(1f));
        }

        [Test]
        public void RuralFalloff_At750m_IsHalf()
        {
            // 1 - 750 / 1500 = 0.5.
            Assert.That(RaidDirector.RuralFalloff(750f, _tuning), Is.EqualTo(0.5f).Within(1e-6f));
        }

        [Test]
        public void RuralFalloff_At1500m_IsZero()
        {
            Assert.That(RaidDirector.RuralFalloff(1500f, _tuning), Is.EqualTo(0f));
        }

        [Test]
        public void RuralFalloff_BeyondCutoff_IsZero()
        {
            Assert.That(RaidDirector.RuralFalloff(1800f, _tuning), Is.EqualTo(0f));
        }

        [Test]
        public void RuralPressure_At750mWith20Pressure_IsHalfOfUrban()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.ZombiesNear = 20f;
            Assert.That(RaidDirector.Pressure01(inputs, _tuning), Is.EqualTo(1f));

            inputs.IsRural = true;
            inputs.NearestSettlementDistanceMetres = 750f;
            // 20 * 0.5 = 10, then 10 / 20 = 0.5.
            Assert.That(RaidDirector.Pressure01(inputs, _tuning), Is.EqualTo(0.5f).Within(1e-6f));
        }

        [Test]
        public void Night01_Boundaries_20IsNight_05IsDay_19p999IsDay_0IsNight()
        {
            Assert.That(RaidDirector.Night01(20f, _tuning), Is.EqualTo(1f));
            Assert.That(RaidDirector.Night01(5f, _tuning), Is.EqualTo(0f));
            Assert.That(RaidDirector.Night01(19.999f, _tuning), Is.EqualTo(0f));
            Assert.That(RaidDirector.Night01(0f, _tuning), Is.EqualTo(1f));
            Assert.That(RaidDirector.Night01(4.999f, _tuning), Is.EqualTo(1f));
        }

        [Test]
        public void Size_Heat120Value2000Night_Is28_8Plus6p3212Plus7p5854Plus6Rounded()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Heat = 120f;
            inputs.BaseValue = 2000f;
            inputs.Hour = 22f;

            // 8 + 10*0.6321206 (6.321206) + 12*0.6321206 (7.585447) + 6 = 27.90665 -> 28.
            Assert.That(RaidDirector.SizeBeforeTurnedCap(inputs, _tuning), Is.EqualTo(28));
        }

        [Test]
        public void Size_ClampsUpToMinimum6_WhenEveryTermIsZero()
        {
            var tuning = _tuning;
            tuning.SizeBase = 0f;
            tuning.SizeHeat = 0f;
            tuning.SizeValue = 0f;
            tuning.SizeNight = 0f;
            var inputs = RaidsTestSupport.EligibleInputs();

            Assert.That(RaidDirector.SizeBeforeTurnedCap(inputs, tuning), Is.EqualTo(6));
        }

        [Test]
        public void Size_ClampsDownToMaximum40_WhenBaseIs100()
        {
            var tuning = _tuning;
            tuning.SizeBase = 100f;
            var inputs = RaidsTestSupport.EligibleInputs();

            Assert.That(RaidDirector.SizeBeforeTurnedCap(inputs, tuning), Is.EqualTo(40));
        }

        [Test]
        public void Gate_PreOutbreak_NoLaunch_ReasonOutbreakInactive()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.OutbreakActive = false;
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var decision = RaidDirector.Evaluate(inputs, _tuning, ref rng);
            Assert.That(decision.Launch, Is.False);
            Assert.That(decision.Reason, Is.EqualTo(RaidReason.OutbreakInactive));
            Assert.That(decision.Size, Is.EqualTo(0));
            Assert.That(decision.Chance, Is.EqualTo(0f));
        }

        [Test]
        public void Gate_Cooldown_GameHour23Until24_NoLaunch_ReasonCooldown()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.GameHour = 23f;
            inputs.CooldownUntilGameHour = 24f;
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var decision = RaidDirector.Evaluate(inputs, _tuning, ref rng);
            Assert.That(decision.Launch, Is.False);
            Assert.That(decision.Reason, Is.EqualTo(RaidReason.Cooldown));
        }

        [Test]
        public void Gate_CooldownBoundary_GameHourEqualsCooldown_IsAllowed()
        {
            var tuning = RaidsTestSupport.ForceHitTuning();
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Heat = 1000000f;
            inputs.GameHour = 24f;
            inputs.CooldownUntilGameHour = 24f;
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var decision = RaidDirector.Evaluate(inputs, tuning, ref rng);
            Assert.That(decision.Launch, Is.True);
            Assert.That(decision.Reason, Is.EqualTo(RaidReason.None));
        }

        [Test]
        public void Gate_NoStructures_NoLaunch_ReasonNoStructures()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.HasStructures = false;
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var decision = RaidDirector.Evaluate(inputs, _tuning, ref rng);
            Assert.That(decision.Launch, Is.False);
            Assert.That(decision.Reason, Is.EqualTo(RaidReason.NoStructures));
        }

        [Test]
        public void Gate_ZeroTurnedAvailable_NoLaunch_ReasonNoTurnedAvailable()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Heat = 1000000f;
            inputs.NearestSettlementTurned = 0;
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var decision = RaidDirector.Evaluate(inputs, RaidsTestSupport.ForceHitTuning(), ref rng);
            Assert.That(decision.Launch, Is.False);
            Assert.That(decision.Reason, Is.EqualTo(RaidReason.NoTurnedAvailable));
        }

        [Test]
        public void Gate_ZeroTurnedAvailable_DoesNotConsumeARandomDraw()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.NearestSettlementTurned = 0;
            var rngA = default(DeterministicRandom);
            var rngB = default(DeterministicRandom);
            rngA.Seed(5, 6, 7);
            rngB.Seed(5, 6, 7);

            RaidDirector.Evaluate(inputs, _tuning, ref rngA);
            Assert.That(rngA.State, Is.EqualTo(rngB.State));
        }

        [Test]
        public void Gate_EligibleEvaluation_ConsumesExactlyOneDraw()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Heat = 120f;
            var rngA = default(DeterministicRandom);
            var rngB = default(DeterministicRandom);
            rngA.Seed(10, 11, 12);
            rngB.Seed(10, 11, 12);

            RaidDirector.Evaluate(inputs, _tuning, ref rngA);
            rngB.NextFloat01();
            Assert.That(rngA.State, Is.EqualTo(rngB.State));
        }

        [Test]
        public void Size_IsCappedByTurnedAvailable_18DownTo10()
        {
            var tuning = _tuning;
            tuning.KHeat = 1f;
            tuning.KValue = 0f;
            tuning.KNight = 0f;
            tuning.HeatRef = 1f;
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Heat = 1000000f; // heat01 = 1, so size = 8 + 10 = 18
            inputs.NearestSettlementTurned = 10;
            var rng = default(DeterministicRandom);
            rng.Seed(3, 4, 5);

            var decision = RaidDirector.Evaluate(inputs, tuning, ref rng);
            Assert.That(decision.Launch, Is.True);
            Assert.That(decision.Size, Is.EqualTo(10));
        }

        [Test]
        public void ChanceZero_NoLaunch_ReasonChanceFailed_AndSizeZero()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.ZombiesNear = 30f; // night term is 0 at noon, so chance stays 0
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var decision = RaidDirector.Evaluate(inputs, _tuning, ref rng);
            Assert.That(decision.Launch, Is.False);
            Assert.That(decision.Reason, Is.EqualTo(RaidReason.ChanceFailed));
            Assert.That(decision.Chance, Is.EqualTo(0f));
            Assert.That(decision.Size, Is.EqualTo(0));
        }

        [Test]
        public void ChanceOne_LaunchesWithTheFormulaSize()
        {
            // Night 22:00, 20 zombies -> pressure 1, kNight 1: chance = 1; size = 8 + sizeNight 6 = 14.
            var tuning = _tuning;
            tuning.KHeat = 0f;
            tuning.KValue = 0f;
            tuning.KNight = 1f;
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Hour = 22f;
            inputs.ZombiesNear = 20f;
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var decision = RaidDirector.Evaluate(inputs, tuning, ref rng);
            Assert.That(decision.Launch, Is.True);
            Assert.That(decision.Chance, Is.EqualTo(1f));
            Assert.That(decision.Size, Is.EqualTo(14));
        }

        [Test]
        public void SameSeed_ProducesTheSameDecision()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.Heat = 120f;
            inputs.BaseValue = 2000f;
            inputs.Hour = 22f;
            inputs.ZombiesNear = 20f;
            var rngA = default(DeterministicRandom);
            var rngB = default(DeterministicRandom);
            rngA.Seed(42, 7, 13);
            rngB.Seed(42, 7, 13);

            var first = RaidDirector.Evaluate(inputs, _tuning, ref rngA);
            var second = RaidDirector.Evaluate(inputs, _tuning, ref rngB);
            Assert.That(second.Launch, Is.EqualTo(first.Launch));
            Assert.That(second.Size, Is.EqualTo(first.Size));
            Assert.That(RaidsTestSupport.Bits(second.Chance), Is.EqualTo(RaidsTestSupport.Bits(first.Chance)));
            Assert.That(second.Reason, Is.EqualTo(first.Reason));
        }

        [Test]
        public void GateOrder_OutbreakIsCheckedBeforeCooldown()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.OutbreakActive = false;
            inputs.GameHour = 0f;
            inputs.CooldownUntilGameHour = 24f;
            var rng = default(DeterministicRandom);
            rng.Seed(1, 2, 3);

            var decision = RaidDirector.Evaluate(inputs, _tuning, ref rng);
            Assert.That(decision.Reason, Is.EqualTo(RaidReason.OutbreakInactive));
        }

        [Test]
        public void RuralAtCutoff_HasNoPressureTerm_ChanceFallsBackToHeatPlusValue()
        {
            var inputs = RaidsTestSupport.EligibleInputs();
            inputs.IsRural = true;
            inputs.NearestSettlementDistanceMetres = 1500f;
            inputs.ZombiesNear = 20f;
            inputs.Hour = 22f;
            inputs.Heat = 120f;

            // Pressure is 0 at the cutoff, so the night term vanishes:
            // 0.35 * 0.6321206 = 0.2212422.
            Assert.That(
                RaidDirector.Chance01(inputs, _tuning),
                Is.EqualTo(0.35f * OneMinusEToMinusOne).Within(RaidsTestSupport.Epsilon));
        }
    }
}
