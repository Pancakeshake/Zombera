// PadRunner.cs — §2: PadRules bands at their exact boundaries.
using System.Globalization;
using Zombera.Building;

namespace Zombera.BuildingLab.Sim
{
    internal static class PadRunner
    {
        private static readonly float[] Errors = { 0.1f, 0.3f, 0.31f, 1.0f, 1.01f };

        public static void Run(LabScenario scenario, LabRunResult result, MetricBag metrics)
        {
            for (int i = 0; i < Errors.Length; i++)
            {
                float error = Errors[i];
                PadDecision decision = PadRules.Decide(error);
                metrics.Add("pad." + Key(error) + ".decision", decision.ToString());
                metrics.Add("pad." + Key(error) + ".code", (int)decision);
            }
            metrics.Add("pad.flattenMaxMeters", PadRules.FlattenImmediateMaxMeters);
            metrics.Add("pad.absorbedMaxMeters", PadRules.AbsorbedMaxMeters);

            metrics.Add("pad.negative.0_3.decision", PadRules.Decide(-0.3f).ToString());
            metrics.Add("pad.exactly.0_3.decision", PadRules.Decide(0.3f).ToString());
            metrics.Add("pad.exactly.1_0.decision", PadRules.Decide(1.0f).ToString());
        }

        private static string Key(float value) =>
            value.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', '_');
    }
}
