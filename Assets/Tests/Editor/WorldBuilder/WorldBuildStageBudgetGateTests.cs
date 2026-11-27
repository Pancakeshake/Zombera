#if UNITY_EDITOR
using System.Collections;
using System.Diagnostics;
using System.Threading;
using NUnit.Framework;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class WorldBuildStageBudgetGateTests
    {
        private const WorldBuildStageId Stage = WorldBuildStageId.StampInfrastructureTerrain;

        // budget = max(floor 0.05 s, baseline 0.1 s x 2) = 0.2 s
        private static readonly WorldBuildStageBudgetSettings Budgets =
            new(2f, 0.05f, new WorldBuildStageBudgetSettings.Baseline(nameof(WorldBuildStageId.StampInfrastructureTerrain), 0.1f));

        private static IEnumerator FakeStage(int steps, int sleepMs)
        {
            for (var i = 0; i < steps; i++)
            {
                Thread.Sleep(sleepMs);
                yield return null;
            }
        }

        private static IEnumerator Gated(IEnumerator stage)
        {
            var budget = Budgets.BudgetSeconds(Stage, out var baseline);
            return WorldBuildStageBudgetGate.Wrap(stage, Stage, budget, baseline, Stopwatch.StartNew());
        }

        [Test]
        public void SlowStageFailsWithOverBudgetMessage()
        {
            var gated = Gated(FakeStage(20, 40));
            var ex = Assert.Throws<WorldBuildStageException>(() => { while (gated.MoveNext()) { } });
            Assert.That(ex.Stage, Is.EqualTo(Stage));
            StringAssert.StartsWith("STAGE OVER BUDGET StampInfrastructureTerrain ", ex.Message);
            StringAssert.EndsWith("s > 0.2s (baseline 0.1s)", ex.Message);
        }

        [Test]
        public void StageUnderBudgetPasses()
        {
            var gated = Gated(FakeStage(3, 1));
            var steps = 0;
            while (gated.MoveNext())
                steps++;
            Assert.That(steps, Is.EqualTo(3));
            Assert.That(Budgets.BudgetSeconds(WorldBuildStageId.QueueNavMesh, out _), Is.EqualTo(0f), "no baseline = unbudgeted");
        }
    }
}
#endif
