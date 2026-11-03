// Scope: offline tests for the load/stream-in catch-up rules.
using NUnit.Framework;

namespace Zombera.Fire.Tests
{
    [TestFixture]
    public sealed class FireCatchUpTests
    {
        private static FireState Burning(FireTuning tuning, double now, float fuel)
        {
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, now, fuel);
            var input = new FireTickInput(now, tuning.IgniteSeconds, 0.0, 0f);
            FireRules.Tick(ref state, tuning, input);
            return state;
        }

        [Test]
        public void CatchUp_FuelPastEnd_GoesOut()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);

            var stillLit = FireRules.CatchUp(ref state, tuning, 3.0);

            Assert.That(stillLit, Is.False);
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Out));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.FuelSpent));
            Assert.That(state.Intensity01, Is.EqualTo(0f).Within(1e-4f));
        }

        [Test]
        public void CatchUp_FuelBeforeEnd_StaysLit()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);

            var stillLit = FireRules.CatchUp(ref state, tuning, 1.0);

            Assert.That(stillLit, Is.True);
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
        }

        [Test]
        public void CatchUp_ExactlyAtEnd_GoesOut()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);

            var stillLit = FireRules.CatchUp(ref state, tuning, 2.0);

            Assert.That(stillLit, Is.False);
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Out));
        }

        [Test]
        public void CatchUp_Permanent_Kept()
        {
            var tuning = FireTuning.WreckBig;
            var state = Burning(tuning, 0.0, 0f);

            var stillLit = FireRules.CatchUp(ref state, tuning, 100000.0);

            Assert.That(stillLit, Is.True);
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
        }

        [Test]
        public void CatchUp_Timed_Kept()
        {
            var tuning = FireTuning.Molotov;
            var state = Burning(tuning, 0.0, 0f);

            var stillLit = FireRules.CatchUp(ref state, tuning, 100000.0);

            Assert.That(stillLit, Is.True);
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
            Assert.That(state.RemainingSeconds, Is.EqualTo(13.5f).Within(1e-4f));
        }

        [Test]
        public void CatchUp_Out_ReturnsFalse()
        {
            var state = new FireState();
            state.Phase = FirePhase.Out;

            var stillLit = FireRules.CatchUp(ref state, FireTuning.Campfire, 0.0);

            Assert.That(stillLit, Is.False);
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Out));
        }

        [Test]
        public void CatchUp_Dying_ReturnsFalse()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning, 0.0, 1f);
            FireRules.Extinguish(ref state, FireOutReason.Removed);

            var stillLit = FireRules.CatchUp(ref state, tuning, 0.5);

            Assert.That(stillLit, Is.False);
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Dying));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.Removed));
        }
    }
}
