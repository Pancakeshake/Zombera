// Lab helpers: state construction, one fixed step, distance and invariant-culture number formatting.
using System;
using System.Globalization;
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal static class LabMath
    {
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
            in TerrainVerdict verdict)
        {
            HorseModel.Advance(ref state, in input, tuning, in effects, in verdict, LabConfig.FixedStep);
        }

        public static void StepOpen(
            ref HorseState state,
            in HorseInput input,
            HorseTuning tuning,
            in RidingSkillEffects effects)
        {
            HorseModel.Advance(ref state, in input, tuning, in effects, in TerrainVerdict.Open, LabConfig.FixedStep);
        }

        public static double Moved(float fromX, float fromZ, float toX, float toZ)
        {
            var dx = toX - fromX;
            var dz = toZ - fromZ;
            return Math.Sqrt((dx * dx) + (dz * dz));
        }

        public static string Fmt(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
