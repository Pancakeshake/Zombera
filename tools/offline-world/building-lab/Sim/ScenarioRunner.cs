// ScenarioRunner.cs — one dispatch table, one metric bag, one assertion pass.
using System;
using System.IO;
using System.Text;

namespace Zombera.BuildingLab.Sim
{
    public static class ScenarioRunner
    {
        public static LabRunResult Run(LabScenario scenario)
        {
            var result = new LabRunResult { Name = scenario.Name, ExpectFail = scenario.ExpectFail };
            var metrics = new MetricBag();
            switch (scenario.Kind)
            {
                case ScenarioKinds.PlacementHeatmap:
                    PlacementRunner.Run(scenario, result, metrics);
                    break;
                case ScenarioKinds.PadBands:
                    PadRunner.Run(scenario, result, metrics);
                    break;
                case ScenarioKinds.ConstructionBuilders:
                    ConstructionRunner.Run(scenario, result, metrics);
                    break;
                case ScenarioKinds.InterruptRefund:
                    RefundRunner.Run(scenario, result, metrics);
                    break;
                case ScenarioKinds.BreachDoor:
                    BreachRunner.Run(scenario, result, metrics);
                    break;
                case ScenarioKinds.TileSave:
                    SaveRunner.Run(scenario, result, metrics);
                    break;
                case ScenarioKinds.RaidCurves:
                    RaidRunner.Run(scenario, result, metrics);
                    break;
                case ScenarioKinds.Siege:
                    SiegeRunner.Run(scenario, result, metrics);
                    break;
                case ScenarioKinds.LegacySelection:
                    LegacyRunner.Run(scenario, result, metrics);
                    break;
                default:
                    throw new InvalidDataException("unknown scenario kind '" + scenario.Kind + "'");
            }

            result.Metrics.AddRange(metrics.Items);
            LabAssertions.Evaluate(scenario.Assertions, metrics, result);
            BuildTimeline(result);
            return result;
        }

        private static void BuildTimeline(LabRunResult result)
        {
            var text = new StringBuilder();
            foreach (Metric metric in result.Metrics)
            {
                text.Clear();
                text.Append("{\"metric\":");
                text.Append(ReportWriter.Quote(metric.Key));
                text.Append(",\"value\":");
                text.Append(ReportWriter.Quote(metric.Value));
                text.Append('}');
                result.Timeline.Add(text.ToString());
            }
        }
    }
}
