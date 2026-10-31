// HorseModel determinism tests: identical inputs and tuning replay to the identical state.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseModelDeterminismTests
    {
        [Test]
        public void SameInputs_ProduceTheSameState()
        {
            var effects = RidingSkillEffects.ForLevel(50);
            var tuning = HorseTuning.Default();
            var first = RideTestKit.Make(HorseGait.Halt, 0f);
            var second = RideTestKit.Make(HorseGait.Halt, 0f);

            Run(ref first, tuning, in effects);
            Run(ref second, tuning, in effects);

            Assert.That(second.X, Is.EqualTo(first.X));
            Assert.That(second.Z, Is.EqualTo(first.Z));
            Assert.That(second.YawDegrees, Is.EqualTo(first.YawDegrees));
            Assert.That(second.Speed, Is.EqualTo(first.Speed));
            Assert.That(second.Gait, Is.EqualTo(first.Gait));
            Assert.That(second.Stamina, Is.EqualTo(first.Stamina));
        }

        [Test]
        public void Replay_StaysInsideTheStateBounds()
        {
            var effects = RidingSkillEffects.ForLevel(100);
            var tuning = HorseTuning.Default();
            var state = RideTestKit.Make(HorseGait.Halt, 0f);

            Run(ref state, tuning, in effects);

            Assert.That(state.YawDegrees, Is.GreaterThanOrEqualTo(0f));
            Assert.That(state.YawDegrees, Is.LessThan(360f));
            Assert.That(state.Speed, Is.GreaterThanOrEqualTo(0f));
            Assert.That(state.Speed, Is.LessThanOrEqualTo(effects.GallopTopSpeed));
            Assert.That(state.Stamina, Is.GreaterThanOrEqualTo(0f));
            Assert.That(state.Stamina, Is.LessThanOrEqualTo(tuning.StaminaMax));
        }

        private static void Run(ref HorseState state, HorseTuning tuning, in RidingSkillEffects effects)
        {
            for (var i = 0; i < 1000; i++)
            {
                var input = new HorseInput
                {
                    Steer = ((i % 40) - 20) / 20f,
                    GaitUp = i == 0 || i == 2 || i == 4,
                    HardHalt = i == 800
                };
                RideTestKit.Step(ref state, in input, tuning, in effects);
            }
        }
    }
}
