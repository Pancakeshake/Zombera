// OutbreakStages.cs - Stage I-V, the outbreak's escalation curve by day. Stages I and II are the
// Incipient and Escalating phases, Stage III the first Saturated days (the peak), Stage IV the
// survivors digging in and Stage V the long tail. OutbreakStep tapers its collapse budget by stage
// and WorldEventSystem fires one horde event on entering each stage.
//
// Unity-free on purpose: the outbreak lab links this file and checks the same rule the game runs.

using System;

namespace Zombera.Systems
{
    public enum OutbreakEscalationStage
    {
        None = 0,
        I = 1,
        II = 2,
        III = 3,
        IV = 4,
        V = 5
    }

    public static class OutbreakStages
    {
        /// <summary>Saturated days spent in Stage III before Stage IV.</summary>
        public const int StageIIIDays = 2;

        /// <summary>Days in Stage IV before Stage V.</summary>
        public const int StageIVDays = 7;

        // Horde event size per stage, as a share of the event's rolled size. Index = (int)stage.
        private static readonly float[] _hordeSizeScales = { 1f, 0.5f, 0.75f, 1f, 1.25f, 1.5f };

        /// <summary>Stage for a day. Reuses the phase rule, so the stage never disagrees with the gate.</summary>
        public static OutbreakEscalationStage Resolve(int day, int outbreakStartDay, float rampDays)
        {
            switch (OutbreakGateRules.ResolvePhase(day, outbreakStartDay, rampDays))
            {
                case OutbreakPhase.Dormant: return OutbreakEscalationStage.None;
                case OutbreakPhase.Incipient: return OutbreakEscalationStage.I;
                case OutbreakPhase.Escalating: return OutbreakEscalationStage.II;
            }

            var saturatedBefore = SaturatedDaysBefore(day, outbreakStartDay, rampDays);
            if (saturatedBefore < StageIIIDays) return OutbreakEscalationStage.III;
            return saturatedBefore < StageIIIDays + StageIVDays ? OutbreakEscalationStage.IV : OutbreakEscalationStage.V;
        }

        /// <summary>
        /// Stage trigger: true once when <paramref name="current"/> is later than <paramref name="last"/>,
        /// which then moves up. A load that lands mid-outbreak fires only the stage it lands in.
        /// </summary>
        public static bool TryAdvance(ref OutbreakEscalationStage last, OutbreakEscalationStage current)
        {
            if (current <= last) return false;
            last = current;
            return true;
        }

        /// <summary>Horde event size for a stage; at least 1 when <paramref name="size"/> is positive.</summary>
        public static int ScaleHordeSize(int size, OutbreakEscalationStage stage)
        {
            if (size <= 0) return 0;
            var index = Math.Max(0, Math.Min(_hordeSizeScales.Length - 1, (int)stage));
            return Math.Max(1, (int)Math.Ceiling(size * _hordeSizeScales[index]));
        }

        // Counts saturated days before this one, capped where the answer stops changing.
        private static int SaturatedDaysBefore(int day, int outbreakStartDay, float rampDays)
        {
            const int cap = StageIIIDays + StageIVDays;
            var count = 0;
            while (count < cap
                   && OutbreakGateRules.ResolvePhase(day - count - 1, outbreakStartDay, rampDays) == OutbreakPhase.Saturated)
            {
                count++;
            }

            return count;
        }
    }
}
