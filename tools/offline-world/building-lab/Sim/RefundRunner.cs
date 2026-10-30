// RefundRunner.cs — §4: interrupt at 40% then resume; cancel at 5% (100%) and 50% (50%) refunds.
using System;
using Zombera.Building;

namespace Zombera.BuildingLab.Sim
{
    internal static class RefundRunner
    {
        public static void Run(LabScenario scenario, LabRunResult result, MetricBag metrics)
        {
            BuildPieceDef wall = BuildCatalog.Get("wall");
            int tier = 1;
            float work = wall.BuildMinutesAt(tier);
            metrics.Add("job.workGameMinutes", work);
            CostMetrics(metrics, "reserved", wall.CostAt(tier));
            int reservedUnits = TotalUnits(wall.CostAt(tier));

            InterruptResume(wall, tier, work, metrics);
            CancelAt(wall, tier, 1.5f, "cancel5", reservedUnits, 1.0, metrics);
            CancelAt(wall, tier, 15f, "cancel50", reservedUnits, 0.5, metrics);
        }

        private static void InterruptResume(BuildPieceDef wall, int tier, float work, MetricBag metrics)
        {
            var counter = new Counter();
            var site = new ConstructionSite(new StructureId(1), wall, tier, counter.Consume);
            site.TryBeginSite();
            site.AddWork(0.4f * work);
            float atInterrupt = site.Progress;
            bool interrupted = site.Interrupt();
            WorkTickResult resumed = site.AddWork(0.6f * work + 0.01f);

            metrics.Add("interrupt.progressAtInterrupt", atInterrupt);
            metrics.Add("interrupt.returned", interrupted);
            metrics.Add("interrupt.keptProgress", MathF.Abs(atInterrupt - 0.4f) < 1e-6f);
            metrics.Add("interrupt.consumedAtInterrupt", counter.Calls);
            metrics.Add("interrupt.resumeResult", resumed.ToString());
            metrics.Add("interrupt.completed", site.State == StructureState.Complete);
            metrics.Add("interrupt.progressAfterResume", site.Progress);
            metrics.Add("interrupt.consumedCallsTotal", counter.Calls);
            metrics.Add("interrupt.consumedOnce", counter.Calls == 1);
        }

        private static void CancelAt(BuildPieceDef wall, int tier, float gameMinutes, string prefix,
            int reservedUnits, double expectedFraction, MetricBag metrics)
        {
            var counter = new Counter();
            var site = new ConstructionSite(new StructureId(2), wall, tier, counter.Consume);
            site.TryBeginSite();
            site.AddWork(gameMinutes);
            float atCancel = site.Progress;
            ItemCost[] refund = site.Cancel();

            metrics.Add(prefix + ".progress", atCancel);
            metrics.Add(prefix + ".refundFraction", expectedFraction);
            metrics.Add(prefix + ".consumedCalls", counter.Calls);
            CostMetrics(metrics, prefix + ".refund", refund);
            int refunded = TotalUnits(refund);
            metrics.Add(prefix + ".totalUnits", refunded);
            metrics.Add(prefix + ".refundRatio", reservedUnits == 0 ? 0d : (double)refunded / reservedUnits);
            metrics.Add(prefix + ".cancelled", site.IsCancelled);
            metrics.Add(prefix + ".state", site.State.ToString());
        }

        private static void CostMetrics(MetricBag metrics, string prefix, ItemCost[] cost)
        {
            int total = 0;
            for (int i = 0; i < cost.Length; i++)
            {
                metrics.Add(prefix + "." + cost[i].ItemId, cost[i].Count);
                total += cost[i].Count;
            }
            metrics.Add(prefix + ".totalUnits", total);
        }

        private static int TotalUnits(ItemCost[] cost)
        {
            int total = 0;
            for (int i = 0; i < cost.Length; i++) total += cost[i].Count;
            return total;
        }

        private sealed class Counter
        {
            public int Calls;

            public bool Consume(ItemCost[] cost)
            {
                Calls++;
                return true;
            }
        }
    }
}
