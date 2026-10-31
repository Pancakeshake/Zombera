// HorseModel stamina tests: drain by gait, regen by gait, empty lockout and the level-20 gallop gate.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseModelStaminaTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();
        private readonly RidingSkillEffects _effects = RidingSkillEffects.ForLevel(1);

        [Test]
        public void GallopDrainsOneHundredOverFortyFivePerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Gallop, 10.5f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Stamina, Is.EqualTo(100f - ((100f / 45f) * 0.02f)).Within(1e-4f));
        }

        [Test]
        public void CanterDrainsHalfPerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Canter, 7.5f, stamina: 50f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Stamina, Is.EqualTo(49.99f).Within(1e-4f));
        }

        [Test]
        public void TrotRegensOnePerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Trot, 4f, stamina: 50f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Stamina, Is.EqualTo(50.02f).Within(1e-4f));
        }

        [Test]
        public void WalkRegensThreePerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Walk, 1.8f, stamina: 50f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Stamina, Is.EqualTo(50.06f).Within(1e-4f));
        }

        [Test]
        public void HaltRegensFivePerSecond()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f, stamina: 50f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Stamina, Is.EqualTo(50.1f).Within(1e-4f));
        }

        [Test]
        public void BlockedAtGallop_HaltsAndRegensAtTheHaltRate()
        {
            var state = RideTestKit.Make(HorseGait.Gallop, 10.5f, stamina: 50f);
            var input = new HorseInput();
            var blocked = new TerrainVerdict { Blocked = true, Reason = BlockReason.Water, SpeedMultiplier = 0f };

            RideTestKit.StepIn(ref state, in input, _tuning, in _effects, in blocked);
            Assert.That(state.Gait, Is.EqualTo(HorseGait.Halt));
            Assert.That(state.Stamina, Is.EqualTo(50.1f).Within(1e-4f));

            RideTestKit.StepIn(ref state, in input, _tuning, in _effects, in blocked);
            Assert.That(state.Stamina, Is.EqualTo(50.2f).Within(1e-4f));
            Assert.That(state.Stamina, Is.GreaterThan(50f));
        }

        [Test]
        public void StaminaClampsAtTheMaximum()
        {
            var state = RideTestKit.Make(HorseGait.Halt, 0f, stamina: 99.99f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Stamina, Is.EqualTo(100f));
        }

        [Test]
        public void EmptyStamina_ForcesTrotFromGallop()
        {
            var state = RideTestKit.Make(HorseGait.Gallop, 10.5f, stamina: 0.01f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Stamina, Is.EqualTo(0f));
            Assert.That(state.Gait, Is.EqualTo(HorseGait.Trot));
        }

        [Test]
        public void GallopIsRefusedWhileRecoveringBelowTwenty()
        {
            var state = RideTestKit.Make(HorseGait.Canter, 7.5f, stamina: 19.99f);
            var input = new HorseInput { GaitUp = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Canter));
        }

        [Test]
        public void GallopIsAllowedExactlyAtTwentyStamina()
        {
            var state = RideTestKit.Make(HorseGait.Canter, 7.5f, stamina: 20f);
            var input = new HorseInput { GaitUp = true };

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Gallop));
        }

        [Test]
        public void AlreadyGalloping_IsNotDroppedAtNineteenStamina()
        {
            var state = RideTestKit.Make(HorseGait.Gallop, 10.5f, stamina: 19f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Gait, Is.EqualTo(HorseGait.Gallop));
        }

        [Test]
        public void TerrainMultiplier_ScalesTheTargetSpeed()
        {
            var state = RideTestKit.Make(HorseGait.Trot, 4f);
            var input = new HorseInput();
            var slow = new TerrainVerdict { Blocked = false, Reason = BlockReason.None, SpeedMultiplier = 0.5f };

            RideTestKit.StepIn(ref state, in input, _tuning, in _effects, in slow);

            Assert.That(state.Speed, Is.EqualTo(3.9f).Within(1e-4f));
        }

        [Test]
        public void OpenTerrain_KeepsTheGaitSpeed()
        {
            var state = RideTestKit.Make(HorseGait.Trot, 4f);
            var input = new HorseInput();

            RideTestKit.Step(ref state, in input, _tuning, in _effects);

            Assert.That(state.Speed, Is.EqualTo(4f).Within(1e-4f));
        }
    }
}
