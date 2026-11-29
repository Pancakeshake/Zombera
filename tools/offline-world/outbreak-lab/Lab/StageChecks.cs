// StageChecks.cs - O4 gates: Stage I-V triggers, the day-30 survivor band and the barricade overrun
// threshold. RulesCatchFaults is the negative control: each check must fail when its rule is broken.

using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.Systems;

namespace Zombera.OutbreakLab
{
    internal static class StageChecks
    {
        // Director default (O4): 5-20% of a city alive or sheltering on day 30, and nobody-alive fails.
        public const float SurvivorMin = 0.05f;
        public const float SurvivorMax = 0.20f;

        private static readonly OutbreakEscalationStage[] Expected =
            { OutbreakEscalationStage.I, OutbreakEscalationStage.II, OutbreakEscalationStage.III, OutbreakEscalationStage.IV, OutbreakEscalationStage.V };

        /// <summary>Over 30 days the stage trigger fires I, II, III, IV, V once each, in order.</summary>
        public static bool TriggersInOrder(Func<int, OutbreakEscalationStage> stageOf = null, bool forget = false)
        {
            stageOf ??= day => OutbreakStages.Resolve(day, OutbreakGateRules.OutbreakStartDay, OutbreakGateRules.RampDays);
            var last = OutbreakEscalationStage.None;
            var fired = new List<OutbreakEscalationStage>();
            for (var day = 1; day <= Program.Days; day++)
            {
                if (forget) last = OutbreakEscalationStage.None;
                var stage = stageOf(day);
                if (OutbreakStages.TryAdvance(ref last, stage)) fired.Add(stage);
            }

            return fired.SequenceEqual(Expected);
        }

        /// <summary>Every seed ends day 30 with survivors in band and somebody still out in the open.</summary>
        public static bool SurvivorBand(IEnumerable<SeedRun> runs) =>
            runs.All(r => r.survivorShare >= SurvivorMin && r.survivorShare <= SurvivorMax && r.days[^1].alive > 0);

        /// <summary>
        /// With the overrun roll forced to succeed, <paramref name="blockRatio"/> stops every overrun,
        /// while the design ratio 1.5 still allows some, later than no threshold at all.
        /// </summary>
        public static bool OverrunThresholdCheck(float blockRatio)
        {
            var design = Overruns(1.5f);
            return Overruns(blockRatio) == 0 && design > 0 && design < Overruns(0f);
        }

        public static bool RulesCatchFaults()
        {
            var untapered = OutbreakSweep.Run(1, Program.Days, Array.Empty<int>(), s => Array.Fill(s.StageCollapseScale, 1f));
            return !TriggersInOrder(forget: true)
                   && !TriggersInOrder(day => (OutbreakEscalationStage)Math.Min((int)OutbreakEscalationStage.III,
                       (int)OutbreakStages.Resolve(day, OutbreakGateRules.OutbreakStartDay, OutbreakGateRules.RampDays)))
                   && !SurvivorBand(new[] { untapered })
                   && !OverrunThresholdCheck(0f)
                   && !HordeLab.SiegeCheck(lab => lab.SiegeKillsBodies = false)
                   && !HordeLab.SiegeCheck(lab => lab.Siege = HordeLab.NewBase(1e7f, 1e7f, 1f, 8));
        }

        // Overrun household-days over the run: the same final count scores lower when it came later.
        private static int Overruns(float ratio) =>
            OutbreakSweep.Run(1, Program.Days, Array.Empty<int>(), s =>
            {
                s.OverrunChancePerTick = 1000f;
                s.OverrunDefenderRatio = ratio;
            }).days.Sum(d => d.overrunHouseholds);
    }
}
