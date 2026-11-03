// Scope: F0 fire core - per-tick phase advance, rain exposure, dimming and intensity.
using System;

namespace Zombera.Fire
{
    public static partial class FireRules
    {
        /// <summary>Advances one fire by one director tick and reports any phase edge.</summary>
        public static FireTickResult Tick(ref FireState s, FireTuning t, in FireTickInput input)
        {
            if (t == null) return new FireTickResult(false, s.Phase, s.OutReason);
            if (s.Phase == FirePhase.Out) return new FireTickResult(false, FirePhase.Out, s.OutReason);

            var previousPhase = s.Phase;
            if (input.RealDeltaSeconds > 0f) s.PhaseSeconds += input.RealDeltaSeconds;

            AdvancePhase(ref s, t, in input);
            if (s.Phase != FirePhase.Out) ApplyRain(ref s, t, in input);

            s.Intensity01 = ComputeIntensity(in s, t, input.Rain01);
            return new FireTickResult(s.Phase != previousPhase, s.Phase, s.OutReason);
        }

        private static void AdvancePhase(ref FireState s, FireTuning t, in FireTickInput input)
        {
            if (s.Phase == FirePhase.Igniting)
            {
                AdvanceIgniting(ref s, t, in input);
                return;
            }

            if (s.Phase == FirePhase.Burning)
            {
                HandleClockEnd(ref s, t, in input);
                return;
            }

            if (s.Phase == FirePhase.Dying) AdvanceDying(ref s, t);
        }

        private static void AdvanceIgniting(ref FireState s, FireTuning t, in FireTickInput input)
        {
            if (HandleClockEnd(ref s, t, in input)) return;
            if (s.PhaseSeconds < t.IgniteSeconds) return;

            s.Phase = FirePhase.Burning;
            s.PhaseSeconds = 0f;
        }

        private static void AdvanceDying(ref FireState s, FireTuning t)
        {
            if (s.PhaseSeconds < t.DyingSeconds) return;

            s.Phase = FirePhase.Out;
            s.PhaseSeconds = 0f;
            s.Intensity01 = 0f;
        }

        /// <summary>Fuel fires end on the absolute stamp; timed fires on their real-seconds budget.</summary>
        private static bool HandleClockEnd(ref FireState s, FireTuning t, in FireTickInput input)
        {
            if (t.Permanent) return false;
            if (t.TimedSeconds > 0f) return HandleTimerEnd(ref s, input.RealDeltaSeconds);
            if (input.NowGameHour < s.BurnEndGameHour) return false;

            EnterDying(ref s, FireOutReason.FuelSpent);
            return true;
        }

        private static bool HandleTimerEnd(ref FireState s, float realDeltaSeconds)
        {
            var step = realDeltaSeconds > 0f ? realDeltaSeconds : 0f;
            s.RemainingSeconds -= step;
            if (s.RemainingSeconds > 0f) return false;

            s.RemainingSeconds = 0f;
            EnterDying(ref s, FireOutReason.TimerEnded);
            return true;
        }

        /// <summary>Unsheltered fires soak up rain and dry off at the fast decay rate.</summary>
        private static void ApplyRain(ref FireState s, FireTuning t, in FireTickInput input)
        {
            if (t.Sheltered) return;
            if (t.DouseGameMinutes <= 0f) return;

            var gameMinutes = input.GameHoursDelta * 60.0;
            if (gameMinutes <= 0.0) return;

            var baseDelta = (float)(gameMinutes / t.DouseGameMinutes);
            if (input.Rain01 > 0f)
            {
                s.RainExposure01 += input.Rain01 * baseDelta;
            }
            else
            {
                s.RainExposure01 -= t.DryDecayMultiplier * baseDelta;
            }

            s.RainExposure01 = Clamp01(s.RainExposure01);
            if (s.RainExposure01 < 1f) return;
            if (!t.RainCanDouse) return;
            if (s.Phase == FirePhase.Dying) return;

            EnterDying(ref s, FireOutReason.Rain);
        }

        private static float ComputeIntensity(in FireState s, FireTuning t, float rain01)
        {
            var baseIntensity = ComputeBaseIntensity(in s, t);
            if (!t.Sheltered)
            {
                baseIntensity *= 1f - Clamp01(rain01) * t.RainDimFactor;
            }

            return Clamp01(baseIntensity);
        }

        private static float ComputeBaseIntensity(in FireState s, FireTuning t)
        {
            if (s.Phase == FirePhase.Igniting)
            {
                return t.IgniteSeconds > 0f ? Clamp01(s.PhaseSeconds / t.IgniteSeconds) : 1f;
            }

            if (s.Phase == FirePhase.Burning) return 1f;
            if (s.Phase == FirePhase.Dying)
            {
                return t.DyingSeconds > 0f ? Clamp01(1f - s.PhaseSeconds / t.DyingSeconds) : 0f;
            }

            return 0f;
        }

        private static void EnterDying(ref FireState s, FireOutReason reason)
        {
            s.Phase = FirePhase.Dying;
            s.PhaseSeconds = 0f;
            s.OutReason = reason;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }
    }
}
