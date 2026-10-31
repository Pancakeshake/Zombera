// Gaits and stamina scenarios: acceleration to the skill top speed and the gallop-to-trot stamina cycle.
using System;
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal sealed partial class LabRunner
    {
        private ScenarioResult Gaits(int level)
        {
            var result = New("gaits", level);
            var tuning = HorseTuning.Default();
            var effects = RidingSkillEffects.ForLevel(level);
            var top = effects.GallopTopSpeed;
            var state = LabMath.Make(HorseGait.Halt, 0f);
            var seconds = 0.0;
            var secondsToGallop = -1.0;

            for (var i = 0; i < 2000; i++)
            {
                var input = new HorseInput { GaitUp = state.Gait < HorseGait.Gallop };
                LabMath.StepOpen(ref state, in input, tuning, in effects);
                seconds += LabConfig.FixedStep;
                if (secondsToGallop < 0.0 && state.Gait == HorseGait.Gallop)
                {
                    secondsToGallop = seconds;
                }

                if (state.Speed >= top - 1e-4f)
                {
                    break;
                }
            }

            result.Values["topSpeed"] = state.Speed;
            result.Values["secondsToTopSpeed"] = seconds;
            result.Values["secondsToGallop"] = secondsToGallop;
            Add(
                result,
                $"gaits.level{level}.reaches_skill_top_speed",
                Math.Abs(state.Speed - top) <= 0.01f,
                "top " + LabMath.Fmt(state.Speed) + " m/s, expected " + LabMath.Fmt(top));
            Add(
                result,
                $"gaits.level{level}.accelerates_within_ten_seconds",
                seconds < 10.0,
                LabMath.Fmt(seconds) + " s to top speed");

            if (level > 1)
            {
                var previousLevel = level == 100 ? 50 : 1;
                var previous = RidingSkillEffects.ForLevel(previousLevel);
                Add(
                    result,
                    $"gaits.level{level}.faster_than_level{previousLevel}",
                    top > previous.GallopTopSpeed + 1e-4f,
                    "top " + LabMath.Fmt(top) + " vs " + LabMath.Fmt(previous.GallopTopSpeed) + " m/s");
            }

            return result;
        }

        private ScenarioResult Stamina(int level)
        {
            var result = New("stamina", level);
            var tuning = HorseTuning.Default();
            var effects = RidingSkillEffects.ForLevel(level);
            var state = LabMath.Make(HorseGait.Gallop, effects.GallopTopSpeed);
            var input = new HorseInput();
            var gallopSeconds = 0.0;

            while (gallopSeconds < 200.0 && state.Gait == HorseGait.Gallop)
            {
                LabMath.StepOpen(ref state, in input, tuning, in effects);
                gallopSeconds += LabConfig.FixedStep;
            }

            var staminaAtDrop = state.Stamina;

            var recoverySeconds = 0.0;
            var recoveryTarget = tuning.GallopRecoveryStamina + 0.1f;
            var ready = state.Stamina >= recoveryTarget;
            while (!ready && recoverySeconds < 100.0)
            {
                LabMath.StepOpen(ref state, in input, tuning, in effects);
                recoverySeconds += LabConfig.FixedStep;
                ready = state.Stamina >= recoveryTarget;
            }

            var gallopAgain = false;
            for (var press = 0; press < 2 && !gallopAgain; press++)
            {
                var gaitUp = new HorseInput { GaitUp = true };
                LabMath.StepOpen(ref state, in gaitUp, tuning, in effects);
                recoverySeconds += LabConfig.FixedStep;
                gallopAgain = state.Gait == HorseGait.Gallop;
            }

            result.Values["gallopSeconds"] = gallopSeconds;
            result.Values["staminaAtDrop"] = staminaAtDrop;
            result.Values["recoverySeconds"] = recoverySeconds;
            result.Values["staminaAfterRecovery"] = state.Stamina;

            if (level == 1)
            {
                Add(
                    result,
                    "stamina.level1.gallop_about_45_seconds",
                    gallopSeconds >= 43.5 && gallopSeconds <= 46.5,
                    LabMath.Fmt(gallopSeconds) + " s of gallop");
            }
            else
            {
                Add(
                    result,
                    $"stamina.level{level}.outlasts_level1",
                    gallopSeconds > 46.0,
                    LabMath.Fmt(gallopSeconds) + " s vs 45 s at level 1");
            }

            if (level == 100)
            {
                Add(
                    result,
                    "stamina.level100.gallop_about_75_seconds",
                    gallopSeconds >= 72.0 && gallopSeconds <= 78.0,
                    LabMath.Fmt(gallopSeconds) + " s of gallop");
            }

            Add(
                result,
                $"stamina.level{level}.recovers_to_gallop",
                ready && gallopAgain && recoverySeconds >= 18.0 && recoverySeconds <= 22.0,
                LabMath.Fmt(recoverySeconds) + " s to re-reach gallop (ready=" + ready + ")");
            return result;
        }
    }
}
