// Slope and river scenarios: ramps rising past the limit, water deepening past the limit, and speed falloff.
using System;
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal sealed partial class LabRunner
    {
        private ScenarioResult Slope(int level)
        {
            var result = New("slope", level);
            var tuning = HorseTuning.Default();
            var effects = RidingSkillEffects.ForLevel(level);
            var state = LabMath.Make(HorseGait.Gallop, effects.GallopTopSpeed);
            var input = new HorseInput();
            var distance = 0.0;
            var stopAngle = 45.0;
            var maxMovingAngle = 0.0;
            var speedBeforeBlock = state.Speed;

            for (var i = 0; i < 40000; i++)
            {
                var angle = Math.Min(45.0, distance * 0.2);
                var sample = new TerrainSample { GroundKnown = true, SlopeDegrees = (float)angle };
                var verdict = TerrainRules.Evaluate(in sample, tuning);
                if (verdict.Blocked)
                {
                    stopAngle = angle;
                    speedBeforeBlock = state.Speed;
                    LabMath.Step(ref state, in input, tuning, in effects, in verdict);
                    break;
                }

                var fromX = state.X;
                var fromZ = state.Z;
                LabMath.Step(ref state, in input, tuning, in effects, in verdict);
                var moved = LabMath.Moved(fromX, fromZ, state.X, state.Z);
                if (moved > 1e-6)
                {
                    maxMovingAngle = Math.Max(maxMovingAngle, angle);
                }

                distance += moved;
            }

            result.Values["stopAngleDegrees"] = stopAngle;
            result.Values["maxMovingAngleDegrees"] = maxMovingAngle;
            result.Values["distanceAtStop"] = distance;
            result.Values["speedBeforeBlock"] = speedBeforeBlock;

            Add(
                result,
                $"slope.level{level}.stops_after_38_degrees",
                stopAngle > 38.0 && stopAngle <= 38.2,
                "stops at " + LabMath.Fmt(stopAngle) + " degrees");
            Add(
                result,
                $"slope.level{level}.never_moves_above_38_degrees",
                maxMovingAngle <= 38.0 + 1e-3,
                "max moving angle " + LabMath.Fmt(maxMovingAngle) + " degrees");
            Add(
                result,
                $"slope.level{level}.slows_on_the_ramp",
                speedBeforeBlock < effects.GallopTopSpeed - 0.1f,
                "speed before block " + LabMath.Fmt(speedBeforeBlock) + " m/s");
            return result;
        }

        private ScenarioResult River(int level)
        {
            var result = New("river", level);
            var tuning = HorseTuning.Default();
            var effects = RidingSkillEffects.ForLevel(level);
            var top = effects.GallopTopSpeed;
            var state = LabMath.Make(HorseGait.Gallop, top);
            var input = new HorseInput();
            var distance = 0.0;
            var stopDepth = 1.5;
            var maxMovingDepth = 0.0;
            var speedAt06 = 0.0;
            var speedAt09 = 0.0;
            var speedAtLimit = 0.0;
            var has06 = false;
            var has09 = false;

            for (var i = 0; i < 40000; i++)
            {
                var depth = Math.Min(1.5, distance * 0.1);
                var sample = new TerrainSample { GroundKnown = true, WaterDepth = (float)depth };
                var verdict = TerrainRules.Evaluate(in sample, tuning);
                if (verdict.Blocked)
                {
                    stopDepth = depth;
                    LabMath.Step(ref state, in input, tuning, in effects, in verdict);
                    break;
                }

                var fromX = state.X;
                var fromZ = state.Z;
                LabMath.Step(ref state, in input, tuning, in effects, in verdict);
                var moved = LabMath.Moved(fromX, fromZ, state.X, state.Z);
                if (moved > 1e-6)
                {
                    maxMovingDepth = Math.Max(maxMovingDepth, depth);
                }

                if (!has06 && depth >= 0.6)
                {
                    speedAt06 = state.Speed;
                    has06 = true;
                }

                if (!has09 && depth >= 0.9)
                {
                    speedAt09 = state.Speed;
                    has09 = true;
                }

                speedAtLimit = state.Speed;
                distance += moved;
            }

            result.Values["stopDepthMeters"] = stopDepth;
            result.Values["maxMovingDepthMeters"] = maxMovingDepth;
            result.Values["speedAt0.6"] = speedAt06;
            result.Values["speedAt0.9"] = speedAt09;
            result.Values["speedAtLimit"] = speedAtLimit;
            result.Values["targetSpeedAt0.6"] = top * WaterMultiplier(0.6f, tuning);
            result.Values["targetSpeedAt0.9"] = top * WaterMultiplier(0.9f, tuning);
            result.Values["targetSpeedAt1.2"] = top * WaterMultiplier(1.2f, tuning);

            Add(
                result,
                $"river.level{level}.stops_after_1_2_m",
                stopDepth > 1.2 && stopDepth <= 1.22,
                "stops at " + LabMath.Fmt(stopDepth) + " m");
            Add(
                result,
                $"river.level{level}.never_moves_above_1_2_m",
                maxMovingDepth <= 1.2 + 1e-4,
                "max moving depth " + LabMath.Fmt(maxMovingDepth) + " m");
            Add(
                result,
                $"river.level{level}.slows_with_depth",
                has06 && has09 && speedAt06 > speedAt09 && speedAt09 > speedAtLimit,
                LabMath.Fmt(speedAt06) + " > " + LabMath.Fmt(speedAt09) + " > "
                    + LabMath.Fmt(speedAtLimit) + " m/s");
            return result;
        }

        private static float WaterMultiplier(float depth, HorseTuning tuning)
        {
            var sample = new TerrainSample { GroundKnown = true, WaterDepth = depth };
            return TerrainRules.Evaluate(in sample, tuning).SpeedMultiplier;
        }
    }
}
