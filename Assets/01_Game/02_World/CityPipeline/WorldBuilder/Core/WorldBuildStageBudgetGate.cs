using System.Collections;
using System.Diagnostics;
using System.Globalization;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Fails a stage that is still yielding past its time budget. Checked at every yield, so a single long
    ///     synchronous call inside a stage still runs to its end before the gate can fire.
    /// </summary>
    public static class WorldBuildStageBudgetGate
    {
        public static float Resolve(WorldGenerationProfile profile, WorldBuildStageId id, out float baselineSeconds)
        {
            baselineSeconds = 0f;
            var budgets = profile != null ? profile.StageBudgets : null;
            return budgets != null ? budgets.BudgetSeconds(id, out baselineSeconds) : 0f;
        }

        /// <summary>The stage enumerator itself when there is no budget, else one that throws once over it.</summary>
        public static IEnumerator Wrap(
            IEnumerator stage, WorldBuildStageId id, float budgetSeconds, float baselineSeconds, Stopwatch clock)
        {
            if (stage == null || budgetSeconds <= 0f)
                return stage;
            return Guard(stage, id, budgetSeconds, baselineSeconds, clock);
        }

        public static string OverBudgetMessage(WorldBuildStageId id, double elapsed, float budget, float baseline) =>
            string.Format(CultureInfo.InvariantCulture, "STAGE OVER BUDGET {0} {1:0.0}s > {2:0.0}s (baseline {3:0.0}s)",
                id, elapsed, budget, baseline);

        /// <summary>" budget=78s" for the stage log line, or empty when the stage ran unbudgeted.</summary>
        public static string LogSuffix(WorldBuildPipelineRunner runner, WorldBuildStageId id)
        {
            if (runner == null || !runner.Records.TryGetValue(id, out var record) || record.BudgetSeconds <= 0f)
                return string.Empty;
            return string.Format(CultureInfo.InvariantCulture, " budget={0:0.#}s", record.BudgetSeconds);
        }

        private static IEnumerator Guard(
            IEnumerator stage, WorldBuildStageId id, float budgetSeconds, float baselineSeconds, Stopwatch clock)
        {
            while (stage.MoveNext())
            {
                var elapsed = clock.Elapsed.TotalSeconds;
                if (elapsed > budgetSeconds)
                    throw new WorldBuildStageException(id, OverBudgetMessage(id, elapsed, budgetSeconds, baselineSeconds));
                yield return stage.Current;
            }
        }
    }
}
