// Shared test rig: a state factory and thin Advance wrappers that default to open ground.
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    internal static class RideTestKit
    {
        public const float Dt = 0.02f;

        public static HorseState Make(
            HorseGait gait,
            float speed,
            float stamina = 100f,
            float yawDegrees = 0f,
            float x = 0f,
            float z = 0f)
        {
            return new HorseState
            {
                X = x,
                Z = z,
                YawDegrees = yawDegrees,
                Speed = speed,
                Gait = gait,
                Stamina = stamina
            };
        }

        public static void Step(
            ref HorseState state,
            in HorseInput input,
            HorseTuning tuning,
            in RidingSkillEffects effects,
            float deltaSeconds = Dt)
        {
            HorseModel.Advance(ref state, in input, tuning, in effects, in TerrainVerdict.Open, deltaSeconds);
        }

        public static void StepIn(
            ref HorseState state,
            in HorseInput input,
            HorseTuning tuning,
            in RidingSkillEffects effects,
            in TerrainVerdict verdict,
            float deltaSeconds = Dt)
        {
            HorseModel.Advance(ref state, in input, tuning, in effects, in verdict, deltaSeconds);
        }
    }
}
