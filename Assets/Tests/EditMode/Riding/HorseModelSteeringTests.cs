// HorseModel steering tests: yaw follows speed, in-place turns at halt, blocked turns and yaw wrap.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseModelSteeringTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();
        private readonly RidingSkillEffects _effects = RidingSkillEffects.ForLevel(1);

        [Test]
        public void AtWalkSpeed_SteerTurnsAtOneHundredFortyDegreesPerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1.8f);
            var input = new HorseInput { Steer = 1f };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.YawDegrees, Is.EqualTo(2.8f).Within(1e-4f));
        }

        [Test]
        public void HaltedInPlace_SteerTurnsAtSeventyDegreesPerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f);
            var input = new HorseInput { Steer = 1f };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.YawDegrees, Is.EqualTo(1.4f).Within(1e-4f));
        }

        [Test]
        public void HaltedButStillRolling_UsesTheMovingTurnRate()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 1.8f);
            var input = new HorseInput { Steer = 1f };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.YawDegrees, Is.EqualTo(2.8f).Within(1e-4f));
        }

        [Test]
        public void BlockedAtTrot_HaltsAndTurnsInPlace()
        {
            var state = RideTestKit.Make(HorseGait.Trot, 5f, x: 4f, z: 6f);
            var input = new HorseInput { Steer = 1f };
            var blocked = new TerrainVerdict { Blocked = true, Reason = BlockReason.Tree, SpeedMultiplier = 0f };

            RideTestKit.StepIn(ref state, in input, _tuning, in _effects, in blocked);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Halt));
            Assert.That(state.Speed, Is.EqualTo(0f));
            Assert.That(state.X, Is.EqualTo(4f));
            Assert.That(state.Z, Is.EqualTo(6f));
            Assert.That(state.YawDegrees, Is.EqualTo(1.4f).Within(1e-4f));
        }

        [Test]
        public void BlockedAtGallop_HaltsAndStaysPut()
        {
            var state = RideTestKit.Make(HorseGait.Gallop, 10.5f, x: 4f, z: 6f);
            var input = new HorseInput();
            var blocked = new TerrainVerdict { Blocked = true, Reason = BlockReason.Tree, SpeedMultiplier = 0f };

            RideTestKit.StepIn(ref state, in input, _tuning, in _effects, in blocked);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Halt));
            Assert.That(state.Speed, Is.EqualTo(0f));
            Assert.That(state.X, Is.EqualTo(4f));
            Assert.That(state.Z, Is.EqualTo(6f));
        }

        [Test]
        public void BlockedAtGallop_ThenSteer_TurnsInPlaceAtHalfTheWalkRate()
        {
            var state = RideTestKit.Make(HorseGait.Gallop, 10.5f);
            var idle = new HorseInput();
            var steering = new HorseInput { Steer = 1f };
            var blocked = new TerrainVerdict { Blocked = true, Reason = BlockReason.Tree, SpeedMultiplier = 0f };

            RideTestKit.StepIn(ref state, in idle, _tuning, in _effects, in blocked);
            RideTestKit.StepIn(ref state, in steering, _tuning, in _effects, in blocked);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Halt));
            Assert.That(state.YawDegrees, Is.EqualTo(1.4f).Within(1e-4f));
        }

        [Test]
        public void BlockedAtHalt_CanStillTurnInPlace()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f);
            var input = new HorseInput { Steer = 1f };
            var blocked = new TerrainVerdict { Blocked = true, Reason = BlockReason.Water, SpeedMultiplier = 0f };

            RideTestKit.StepIn(ref state, in input, _tuning, in _effects, in blocked);

            Assert.That(state.YawDegrees, Is.EqualTo(1.4f).Within(1e-4f));
        }

        [Test]
        public void YawZero_MovesAlongPlusZ()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1.8f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.X, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(state.Z, Is.EqualTo(0.036f).Within(1e-5f));
        }

        [Test]
        public void YawNinety_MovesAlongPlusX()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1.8f, yawDegrees: 90f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.X, Is.EqualTo(0.036f).Within(1e-5f));
            Assert.That(state.Z, Is.EqualTo(0f).Within(1e-4f));
        }

        [Test]
        public void YawWrapsPastThreeSixty()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1.8f, yawDegrees: 359f);
            var input = new HorseInput { Steer = 1f };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.YawDegrees, Is.EqualTo(1.8f).Within(1e-4f));
        }

        [Test]
        public void YawWrapsBelowZero()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1.8f, yawDegrees: 1f);
            var input = new HorseInput { Steer = -1f };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.YawDegrees, Is.EqualTo(358.2f).Within(1e-4f));
        }

        [Test]
        public void Steer_IsClampedToPlusMinusOne()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1.8f);
            var hardRight = new HorseInput { Steer = 5f };

            RideTestKit.Step(ref state, in hardRight, _tuning, in _effects);

            Assert.That(state.YawDegrees, Is.EqualTo(2.8f).Within(1e-4f));
        }

        [Test]
        public void SteerNegative_TurnsCounterClockwise()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1.8f, yawDegrees: 10f);
            var hardLeft = new HorseInput { Steer = -1f };

            RideTestKit.Step(ref state, in hardLeft, _tuning, in _effects);

            Assert.That(state.YawDegrees, Is.EqualTo(7.2f).Within(1e-4f));
        }
    }
}
