// Scope: F0 fire core - ignition, fueling, extinguish and load catch-up rules.
using System;

namespace Zombera.Fire
{
    /// <summary>Pure arithmetic for one fire. Tick lives in FireRules.Tick.cs.</summary>
    public static partial class FireRules
    {
        /// <summary>
        /// Out or Dying starts a fresh Igniting phase. A fire that is already Igniting or Burning
        /// only takes the fuel, matching a player feeding an established fire.
        /// </summary>
        public static void Ignite(ref FireState s, FireTuning t, double nowGameHour, float fuelUnits)
        {
            if (t == null) return;

            if (s.Phase == FirePhase.Igniting || s.Phase == FirePhase.Burning)
            {
                AddFuel(ref s, t, nowGameHour, fuelUnits);
                return;
            }

            s.Phase = FirePhase.Igniting;
            s.Intensity01 = 0f;
            s.PhaseSeconds = 0f;
            s.OutReason = FireOutReason.None;
            s.RainExposure01 = 0f;
            s.BurnEndGameHour = 0.0;
            s.RemainingSeconds = 0f;

            if (t.Permanent) return;
            if (t.TimedSeconds > 0f)
            {
                s.RemainingSeconds = t.TimedSeconds;
                return;
            }

            s.BurnEndGameHour = nowGameHour + (double)fuelUnits * t.BurnGameHoursPerFuel;
        }

        /// <summary>Extends a fuel fire from whichever is later: now or the current end stamp.</summary>
        public static void AddFuel(ref FireState s, FireTuning t, double nowGameHour, float fuelUnits)
        {
            if (t == null) return;
            if (t.Permanent) return;
            if (t.TimedSeconds > 0f) return;

            var start = nowGameHour > s.BurnEndGameHour ? nowGameHour : s.BurnEndGameHour;
            s.BurnEndGameHour = start + (double)fuelUnits * t.BurnGameHoursPerFuel;
        }

        /// <summary>Starts the fade-out. An already-out fire is left alone.</summary>
        public static void Extinguish(ref FireState s, FireOutReason reason)
        {
            if (s.Phase == FirePhase.Out) return;

            s.OutReason = reason;
            if (s.Phase == FirePhase.Dying) return;

            s.Phase = FirePhase.Dying;
            s.PhaseSeconds = 0f;
        }

        /// <summary>
        /// Load/stream-in check. A fuel fire past its end goes Out; permanent and timed fires are
        /// kept. Rain is deliberately not replayed here.
        /// </summary>
        public static bool CatchUp(ref FireState s, FireTuning t, double nowGameHour)
        {
            if (t == null) return false;
            if (s.Phase == FirePhase.Out) return false;
            if (s.Phase == FirePhase.Dying) return false;
            if (t.Permanent) return true;
            if (t.TimedSeconds > 0f) return true;
            if (nowGameHour < s.BurnEndGameHour) return true;

            s.Phase = FirePhase.Out;
            s.Intensity01 = 0f;
            s.PhaseSeconds = 0f;
            s.OutReason = FireOutReason.FuelSpent;
            return false;
        }
    }
}
