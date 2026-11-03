// Scope: offline tests for ignite, phase advance, fuel, extinguish and catch-up.
using NUnit.Framework;

namespace Zombera.Fire.Tests
{
    [TestFixture]
    public sealed class FireRulesTests
    {
        private const float Epsilon = 1e-4f;

        private static FireTickInput Input(double now, float dt, double gameHoursDelta, float rain01)
        {
            return new FireTickInput(now, dt, gameHoursDelta, rain01);
        }

        private static FireState Burning(FireTuning tuning, double now, float fuel)
        {
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, now, fuel);
            FireRules.Tick(ref state, tuning, Input(now, tuning.IgniteSeconds, 0.0, 0f));
            return state;
        }

        [Test]
        public void Ignite_FromOut_EntersIgniting()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Campfire, 10.0, 1f);

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Igniting));
        }

        [Test]
        public void Ignite_StartsAtZeroIntensity()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Campfire, 10.0, 1f);

            Assert.That(state.Intensity01, Is.EqualTo(0f).Within(Epsilon));
        }

        [Test]
        public void Ignite_FuelFire_UsesFuelHours()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Campfire, 10.0, 2f);

            Assert.That(state.BurnEndGameHour, Is.EqualTo(14.0).Within(1e-9));
        }

        [Test]
        public void Ignite_TimedFire_SetsRemainingSeconds()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Molotov, 10.0, 99f);

            Assert.That(state.RemainingSeconds, Is.EqualTo(15f).Within(Epsilon));
            Assert.That(state.BurnEndGameHour, Is.EqualTo(0.0).Within(1e-9));
        }

        [Test]
        public void Ignite_PermanentFire_LeavesNoClock()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.WreckBig, 10.0, 5f);

            Assert.That(state.BurnEndGameHour, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(state.RemainingSeconds, Is.EqualTo(0f).Within(Epsilon));
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Igniting));
        }

        [Test]
        public void Ignite_ClearsPreviousOutReason()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);
            FireRules.Tick(ref state, tuning, Input(2.0, 0.25f, 0.0, 0f));
            FireRules.Tick(ref state, tuning, Input(2.0, 3f, 0.0, 0f));
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Out));

            FireRules.Ignite(ref state, tuning, 3.0, 1f);

            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.None));
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Igniting));
        }

        [Test]
        public void Ignite_WhileBurning_ExtendsFuelClock()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);
            var endBefore = state.BurnEndGameHour;

            FireRules.Ignite(ref state, tuning, 1.0, 1f);

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
            Assert.That(state.BurnEndGameHour, Is.GreaterThan(endBefore));
            Assert.That(state.BurnEndGameHour, Is.EqualTo(4.0).Within(1e-9));
        }

        [Test]
        public void Igniting_RampsIntensityOverTime()
        {
            var tuning = FireTuning.Campfire;
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, 0.0, 1f);

            FireRules.Tick(ref state, tuning, Input(0.0, 0.75f, 0.0, 0f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Igniting));
            Assert.That(state.Intensity01, Is.EqualTo(0.5f).Within(Epsilon));
        }

        [Test]
        public void Igniting_CompletesToBurning()
        {
            var tuning = FireTuning.Campfire;
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, 0.0, 1f);
            FireRules.Tick(ref state, tuning, Input(0.0, 0.75f, 0.0, 0f));

            var result = FireRules.Tick(ref state, tuning, Input(0.0, 0.75f, 0.0, 0f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
            Assert.That(result.PhaseChanged, Is.True);
            Assert.That(result.NewPhase, Is.EqualTo(FirePhase.Burning));
            Assert.That(state.Intensity01, Is.EqualTo(1f).Within(Epsilon));
        }

        [Test]
        public void Igniting_WithZeroSeconds_BurnsOnFirstTick()
        {
            var tuning = new FireTuning { Tier = FireTier.Small, IgniteSeconds = 0f };
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, 0.0, 1f);

            FireRules.Tick(ref state, tuning, Input(0.0, 0.25f, 0.0, 0f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
        }

        [Test]
        public void Burning_StaysBurningBeforeClockEnd()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);

            var result = FireRules.Tick(ref state, tuning, Input(1.5, 0.25f, 0.0, 0f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
            Assert.That(result.PhaseChanged, Is.False);
            Assert.That(state.Intensity01, Is.EqualTo(1f).Within(Epsilon));
        }

        [Test]
        public void Burning_FuelClockEnd_EntersDying()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);

            var result = FireRules.Tick(ref state, tuning, Input(2.0, 0.25f, 0.0, 0f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Dying));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.FuelSpent));
            Assert.That(result.PhaseChanged, Is.True);
            Assert.That(result.NewPhase, Is.EqualTo(FirePhase.Dying));
        }

        [Test]
        public void Dying_FadesToOut()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);
            FireRules.Tick(ref state, tuning, Input(2.0, 0.25f, 0.0, 0f));

            var result = FireRules.Tick(ref state, tuning, Input(2.0, 3f, 0.0, 0f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Out));
            Assert.That(result.PhaseChanged, Is.True);
            Assert.That(result.OutReason, Is.EqualTo(FireOutReason.FuelSpent));
            Assert.That(state.Intensity01, Is.EqualTo(0f).Within(Epsilon));
        }

        [Test]
        public void Dying_ReportsIntensityFall()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);
            FireRules.Tick(ref state, tuning, Input(2.0, 0.25f, 0.0, 0f));

            FireRules.Tick(ref state, tuning, Input(2.0, 1.5f, 0.0, 0f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Dying));
            Assert.That(state.Intensity01, Is.EqualTo(0.5f).Within(Epsilon));
        }

        [Test]
        public void Extinguish_EntersDyingWithReason()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);

            FireRules.Extinguish(ref state, FireOutReason.Extinguished);

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Dying));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.Extinguished));
        }

        [Test]
        public void Extinguish_OnOutStaysOut()
        {
            var state = new FireState();

            FireRules.Extinguish(ref state, FireOutReason.Removed);

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Out));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.None));
        }

        [Test]
        public void Tick_OnOut_DoesNothing()
        {
            var state = new FireState();
            state.OutReason = FireOutReason.FuelSpent;

            var result = FireRules.Tick(ref state, FireTuning.Campfire, Input(100.0, 1f, 1.0, 1f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Out));
            Assert.That(result.PhaseChanged, Is.False);
            Assert.That(result.OutReason, Is.EqualTo(FireOutReason.FuelSpent));
        }

        [Test]
        public void AddFuel_ExtendsFromCurrentEnd()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Campfire, 0.0, 1f);

            FireRules.AddFuel(ref state, FireTuning.Campfire, 1.0, 1f);

            Assert.That(state.BurnEndGameHour, Is.EqualTo(4.0).Within(1e-9));
        }

        [Test]
        public void AddFuel_ExtendsFromNowWhenLater()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Campfire, 0.0, 1f);

            FireRules.AddFuel(ref state, FireTuning.Campfire, 5.0, 1f);

            Assert.That(state.BurnEndGameHour, Is.EqualTo(7.0).Within(1e-9));
        }

        [Test]
        public void AddFuel_TimedFire_NoOp()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Molotov, 0.0, 1f);

            FireRules.AddFuel(ref state, FireTuning.Molotov, 1.0, 5f);

            Assert.That(state.RemainingSeconds, Is.EqualTo(15f).Within(Epsilon));
        }

        [Test]
        public void AddFuel_PermanentFire_NoOp()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.WreckBig, 0.0, 1f);

            FireRules.AddFuel(ref state, FireTuning.WreckBig, 1.0, 5f);

            Assert.That(state.BurnEndGameHour, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(state.RemainingSeconds, Is.EqualTo(0f).Within(Epsilon));
        }

        [Test]
        public void TimedFire_EndsAfterFifteenSeconds()
        {
            var tuning = FireTuning.Molotov;
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, 0.0, 1f);

            var result = FireRules.Tick(ref state, tuning, Input(0.0, 15f, 0.0, 0f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Dying));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.TimerEnded));
            Assert.That(state.RemainingSeconds, Is.EqualTo(0f).Within(Epsilon));
            Assert.That(result.OutReason, Is.EqualTo(FireOutReason.TimerEnded));
        }

        [Test]
        public void TimedFire_StillBurningAtFourteenSeconds()
        {
            var tuning = FireTuning.Molotov;
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, 0.0, 1f);

            FireRules.Tick(ref state, tuning, Input(0.0, 14f, 0.0, 0f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
            Assert.That(state.RemainingSeconds, Is.EqualTo(1f).Within(Epsilon));
        }

        [Test]
        public void TimedFire_IgnoresFuelUnits()
        {
            var state = new FireState();
            FireRules.Ignite(ref state, FireTuning.Molotov, 0.0, 1000f);

            Assert.That(state.RemainingSeconds, Is.EqualTo(15f).Within(Epsilon));
        }

        [Test]
        public void PermanentFire_NeverEnds()
        {
            var tuning = FireTuning.WreckBig;
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, 0.0, 1f);

            for (var i = 0; i < 100; i++)
            {
                FireRules.Tick(ref state, tuning, Input(i * 100.0, 10f, 100.0, 0f));
            }

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
            Assert.That(state.Intensity01, Is.EqualTo(1f).Within(Epsilon));
        }
    }
}
