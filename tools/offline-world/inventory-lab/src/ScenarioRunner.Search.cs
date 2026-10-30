using System;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal static partial class ScenarioRunner
    {
        private static ScenarioResult Run4(LabData data, int[] seeds)
        {
            var seed = (uint)seeds[0];
            var low = ExecuteSearch(data, seed, "house:search:low", 1, 0.1f, false);
            var master = ExecuteSearch(data, seed, "house:search:master", 100, 0.25f, false);
            var lowWide = ExecuteSearch(data, seed, "house:search:wide", 1, 0.5f, false);
            if (!low.Ok || !master.Ok || !lowWide.Ok)
            {
                return Fail("S4", "Search timing", "search completes", "begin/tick failed");
            }

            var ratio = low.Duration / master.Duration;
            if (ratio < 2.4f || ratio > 2.5f)
            {
                return Fail("S4", "Search timing", "Scavenging 1/100 duration ~2.45x",
                    "ratio=" + Format(ratio));
            }

            if (low.EarlyCompleted || low.EarlyItemCount != 0)
            {
                return Fail("S4", "Search timing", "no early reveal", "Complete() before 100% revealed items");
            }

            if (low.NoiseCount < 4 || low.NoiseCount > 6)
            {
                return Fail("S4", "Search timing", "5s search publishes 5 +/- 1 noises",
                    "noise=" + low.NoiseCount);
            }

            if (Math.Abs(low.Elapsed - low.Duration) > 0.25f ||
                Math.Abs(master.Elapsed - master.Duration) > 0.3f ||
                Math.Abs(low.Elapsed - lowWide.Elapsed) > 0.6f)
            {
                return Fail("S4", "Search timing", "frame-rate independent",
                    "low=" + Format(low.Elapsed) + " wide=" + Format(lowWide.Elapsed));
            }

            var cancelled = ExecuteSearch(data, seed, "house:search:cancel", 1, 0.1f, true);
            if (!cancelled.Ok || !cancelled.CancelLeftContentsUnchanged ||
                cancelled.CancelResult.Completed || !cancelled.CancelResult.Cancelled)
            {
                return Fail("S4", "Search timing", "Cancel leaves container untouched",
                    "cancelled in " + Format(cancelled.Elapsed));
            }

            return Pass("S4", "Search timing", "duration ratio, cadence, cancel",
                "ratio=" + Format(ratio) + ", noise=" + low.NoiseCount +
                ", elapsed=" + Format(low.Elapsed) + "/" + Format(lowWide.Elapsed) +
                ", radius=" + Format(low.NoiseRadius));
        }

        private static SearchRun ExecuteSearch(
            LabData data,
            uint seed,
            string id,
            int scavenging,
            float dt,
            bool cancel)
        {
            var fixture = LabFixtures.Create(
                data,
                id,
                ContainerKind.Crate,
                ItemOwner.None,
                seed,
                new WorldPoint(5f, 0f, 5f),
                "Storage",
                "Search",
                "lab");
            LabFixtures.Generate(fixture, data, OutbreakStage.PreOutbreak, 1);
            var before = LabFixtures.Signature(fixture.Container);
            var registry = new ContainerRegistry();
            registry.Register(fixture.Record);
            var stages = new MutableStageSource { Stage = OutbreakStage.PreOutbreak };
            var noise = new CountingNoiseSink();
            var search = new ContainerSearch(
                registry,
                data.Kinds,
                data.Tables,
                fixture.Factory,
                stages,
                null,
                noise);
            if (!search.Begin(1, id, scavenging, "searcher"))
            {
                return new SearchRun { Ok = false };
            }

            var duration = search.DurationSeconds(scavenging);
            var early = search.Complete();
            if (cancel)
            {
                var result = search.Cancel();
                return new SearchRun
                {
                    Ok = true,
                    Duration = duration,
                    NoiseCount = noise.Count,
                    NoiseRadius = noise.LastRadiusM,
                    EarlyCompleted = early.Completed,
                    EarlyItemCount = early.ItemCount,
                    CancelResult = result,
                    CancelLeftContentsUnchanged =
                        LabFixtures.Signature(fixture.Container) == before
                };
            }

            var elapsed = 0f;
            var guard = 0;
            while (search.Tick(dt, out _) && guard++ < 100000)
            {
                elapsed += dt;
            }

            var completed = search.Complete();
            return new SearchRun
            {
                Ok = true,
                Duration = duration,
                Elapsed = elapsed,
                NoiseCount = noise.Count,
                NoiseRadius = noise.LastRadiusM,
                EarlyCompleted = early.Completed,
                EarlyItemCount = early.ItemCount,
                RevealedItemCount = completed.ItemCount,
                CancelLeftContentsUnchanged =
                    LabFixtures.Signature(fixture.Container) == before
            };
        }

        private struct SearchRun
        {
            public bool Ok;
            public float Duration;
            public float Elapsed;
            public int NoiseCount;
            public float NoiseRadius;
            public bool EarlyCompleted;
            public int EarlyItemCount;
            public int RevealedItemCount;
            public ContainerSearchResult CancelResult;
            public bool CancelLeftContentsUnchanged;
        }
    }
}
