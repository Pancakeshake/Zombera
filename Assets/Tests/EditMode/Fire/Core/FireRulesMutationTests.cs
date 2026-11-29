// Scope: boundary conditions for fire clocks, phase transitions, rain and structure lights.
using NUnit.Framework;

namespace Zombera.Fire.Tests
{
    [TestFixture]
    public sealed class FireRulesMutationTests
    {
        [Test]
        public void MissingTuning_LeavesTheFireUnchanged()
        {
            var state = new FireState { Phase = FirePhase.Dying, PhaseSeconds = 1f, OutReason = FireOutReason.Rain };
            var before = state;

            FireRules.Ignite(ref state, null, 8.0, 2f);
            Assert.That(state, Is.EqualTo(before));
            FireRules.AddFuel(ref state, null, 8.0, 2f);
            Assert.That(state, Is.EqualTo(before));
            Assert.That(FireRules.CatchUp(ref state, null, 8.0), Is.False);

            var result = FireRules.Tick(ref state, null, new FireTickInput(8.0, 1f, 1.0, 1f));
            Assert.That(result.PhaseChanged, Is.False);
            Assert.That(result.NewPhase, Is.EqualTo(before.Phase));
            Assert.That(result.OutReason, Is.EqualTo(before.OutReason));
            Assert.That(state, Is.EqualTo(before));
        }

        [Test]
        public void TimedFire_AddingFuelDoesNotExtendEitherClock()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Molotov, 4.0, 1f);
            FireRules.Tick(ref state, FireTuning.Molotov, new FireTickInput(4.0, 2f, 0.0, 0f));
            var before = state;
            FireRules.AddFuel(ref state, FireTuning.Molotov, 5.0, 3f);
            Assert.That(state, Is.EqualTo(before));
        }

        [Test]
        public void Extinguish_DuringFade_PreservesElapsedFadeTime()
        {
            var state = new FireState { Phase = FirePhase.Dying, PhaseSeconds = 2f };
            FireRules.Extinguish(ref state, FireOutReason.Extinguished);
            Assert.That(state.PhaseSeconds, Is.EqualTo(2f));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.Extinguished));
        }

        [TestCase(false, 1f, 0f, false)]
        [TestCase(true, 0.01f, 0f, true)]
        [TestCase(true, 0f, 0f, false)]
        [TestCase(true, 0.51f, 0.5f, false)]
        [TestCase(true, 0f, 0.05f, true)]
        public void StructureLight_PushesOnFirstLightOrAFullStep(bool lit, float current, float last, bool expected)
        {
            Assert.That(FireRules.ShouldPushStructureLit(lit, current, last), Is.EqualTo(expected));
        }

        [TestCase(false, FireOutReason.FuelSpent)]
        [TestCase(true, FireOutReason.TimerEnded)]
        public void ClockEndDuringInstantIgnition_EntersDyingBeforeAnyFurtherPhaseAdvance(bool timed, FireOutReason reason)
        {
            var tuning = new FireTuning { IgniteSeconds = 0f, DyingSeconds = 0f, TimedSeconds = timed ? 1f : 0f };
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, 0.0, 1f);
            var result = FireRules.Tick(ref state, tuning, new FireTickInput(2.0, 1f, 0.0, 0f));

            Assert.That(result.NewPhase, Is.EqualTo(FirePhase.Dying));
            Assert.That(result.OutReason, Is.EqualTo(reason));
            Assert.That(state.Intensity01, Is.EqualTo(0f));
        }

        [Test]
        public void BurningClockExpiry_ReportsDyingEdgeEvenWithZeroFadeDuration()
        {
            var tuning = new FireTuning { DyingSeconds = 0f };
            var state = new FireState { Phase = FirePhase.Burning, BurnEndGameHour = 1.0 };
            var input = new FireTickInput(1.0, 0f, 0.0, 0f);
            Assert.That(FireRules.Tick(ref state, tuning, input).NewPhase, Is.EqualTo(FirePhase.Dying));
            Assert.That(FireRules.Tick(ref state, tuning, input).NewPhase, Is.EqualTo(FirePhase.Out));
        }

        [Test]
        public void TimedFire_NegativeRealDeltaPreservesTheRemainingTime()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Molotov, 3.0, 1f);
            var before = state;
            FireRules.Tick(ref state, FireTuning.Molotov, new FireTickInput(3.0, -2f, 0.0, 0f));
            Assert.That(state, Is.EqualTo(before));
        }

        [Test]
        public void ZeroDouseDuration_DisablesSoakingInRain()
        {
            var tuning = new FireTuning { Permanent = true, DouseGameMinutes = 0f };
            var state = new FireState { Phase = FirePhase.Burning, RainExposure01 = 0.25f };
            FireRules.Tick(ref state, tuning, new FireTickInput(1.0, 1f, 1.0, 1f));
            Assert.That(state.RainExposure01, Is.EqualTo(0.25f));
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
        }

        [TestCase(0.0)]
        [TestCase(-0.1)]
        public void NonAdvancingGameClock_DoesNotReevaluateASaturatedFire(double delta)
        {
            var state = new FireState { Phase = FirePhase.Burning, BurnEndGameHour = 2.0, RainExposure01 = 1f };
            FireRules.Tick(ref state, FireTuning.Campfire, new FireTickInput(1.0, 0f, delta, 1f));
            Assert.That(state.RainExposure01, Is.EqualTo(1f));
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
        }

        [Test]
        public void RainDuringFade_DoesNotRestartTheFadeOrChangeItsCause()
        {
            var state = new FireState { Phase = FirePhase.Dying, OutReason = FireOutReason.Extinguished };
            FireRules.Tick(ref state, FireTuning.Campfire, new FireTickInput(1.0, 1f, 1.0, 1f));
            Assert.That(state.RainExposure01, Is.EqualTo(1f));
            Assert.That(state.PhaseSeconds, Is.EqualTo(1f));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.Extinguished));
        }

        [Test]
        public void InstantIgnition_WithNegativeElapsedState_StillProducesFullIntensity()
        {
            var tuning = new FireTuning { Permanent = true, IgniteSeconds = 0f };
            var state = new FireState { Phase = FirePhase.Igniting, PhaseSeconds = -1f };
            FireRules.Tick(ref state, tuning, new FireTickInput(1.0, 0f, 0.0, 0f));
            Assert.That(state.Intensity01, Is.EqualTo(1f));
        }
    }
}
