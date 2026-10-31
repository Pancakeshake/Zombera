// HorseModel gait tests: one press per call, acceleration, braking, hard halt and the fixed-step cap.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseModelGaitTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();
        private readonly RidingSkillEffects _effects = RidingSkillEffects.ForLevel(1);

        [Test]
        public void GaitUp_OnePressPerCall_RaisesOnlyOneGait()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f);
            var input = new HorseInput { GaitUp = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects, 1f);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Walk));
            Assert.That(state.Speed, Is.EqualTo(0.56f).Within(1e-5f));
        }

        [Test]
        public void GaitUp_RepeatedAcrossCalls_ReachesGallopThenStays()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f);
            var input = new HorseInput { GaitUp = true };

            for (var i = 0; i < 5; i++)
            {
                RideTestKit.Step(ref state, in input, _tuning, in _effects);
            }

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Gallop));
        }

        [Test]
        public void GaitDown_StepsBackOneGaitAndStopsAtHalt()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1f);
            var input = new HorseInput { GaitDown = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);
            Assert.That(state.Gait, Is.EqualTo(HorseGait.Halt));

            RideTestKit.Step(ref state, in input, _tuning, in _effects);
            Assert.That(state.Gait, Is.EqualTo(HorseGait.Halt));
        }

        [Test]
        public void BothGaitPressesInOneCall_CancelOut()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1.8f);
            var input = new HorseInput { GaitUp = true, GaitDown = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Walk));
        }

        [Test]
        public void HardHalt_ForcesHaltAndBrakesAtNinePerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 10f);
            var input = new HorseInput { HardHalt = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Halt));
            Assert.That(state.Speed, Is.EqualTo(9.82f).Within(1e-5f));
        }

        [Test]
        public void Acceleration_IsThreePointFivePerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f);
            var input = new HorseInput { GaitUp = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Speed, Is.EqualTo(0.07f).Within(1e-6f));
        }

        [Test]
        public void Deceleration_IsFivePerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 10f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Speed, Is.EqualTo(9.9f).Within(1e-5f));
        }

        [Test]
        public void FixedStepCap_SimulatesAtMostEightSteps()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f);
            var input = new HorseInput { GaitUp = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects, 10f);

            Assert.That(state.Speed, Is.EqualTo(0.56f).Within(1e-5f));
            Assert.That(state.X, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(state.Z, Is.EqualTo(0.0504f).Within(1e-5f));
        }

        [Test]
        public void DeltaBelowOneFixedStep_DoesNotAdvance()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f);
            var input = new HorseInput { GaitUp = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects, 0.01f);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Walk));
            Assert.That(state.Speed, Is.EqualTo(0f));
            Assert.That(state.Z, Is.EqualTo(0f));
        }

        [Test]
        public void TwoShortDeltas_AccumulateIntoOneFixedStep()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f);
            var input = new HorseInput { GaitUp = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects, 0.01f);
            RideTestKit.Step(ref state, in input, _tuning, in _effects, 0.01f);

            Assert.That(state.Speed, Is.EqualTo(0.07f).Within(1e-6f));
        }

        [Test]
        public void Remainder_IsKeptForTheNextCall()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f);
            var input = new HorseInput { GaitUp = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects, 0.03f);
            Assert.That(state.Speed, Is.EqualTo(0.07f).Within(1e-6f));

            var idle = new HorseInput();
            RideTestKit.Step(ref state, in idle, _tuning, in _effects, 0.01f);
            Assert.That(state.Speed, Is.EqualTo(0.14f).Within(1e-6f));
        }

        [Test]
        public void Gallop_SettlesAtTheSkillTopSpeed()
        {
            var state = RideTestKit.Make(HorseGait.Gallop, 0f);
            var input = new HorseInput();

            for (var i = 0; i < 40; i++)
            {
                RideTestKit.Step(ref state, in input, _tuning, in _effects, 0.16f);
            }

            Assert.That(state.Speed, Is.EqualTo(_effects.GallopTopSpeed).Within(1e-5f));
        }

        [Test]
        public void ZeroDelta_DoesNotAdvance()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1f, x: 2f, z: 3f);
            var input = new HorseInput { Steer = 1f };

            RideTestKit.Step(ref state, in input, _tuning, in _effects, 0f);

            Assert.That(state.Speed, Is.EqualTo(1f));
            Assert.That(state.X, Is.EqualTo(2f));
            Assert.That(state.Z, Is.EqualTo(3f));
            Assert.That(state.YawDegrees, Is.EqualTo(0f));
        }
    }
}
