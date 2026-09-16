#if UNITY_EDITOR
using NUnit.Framework;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Crest;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Phase 4 of <c>Assets/Plans/branching-river-lake-topology-plan.md</c>: only the run that actually
    /// reaches the sea may be clamped to sea level.
    ///
    /// WHY IT EXISTS. A logical river split by city-pad protection becomes several footprint runs. The
    /// builder used to look up one feature per logical river and clamp that feature's last control to sea
    /// level whenever the river had an ocean mouth. Once every run is rendered, that same rule would drag
    /// the downstream end of an INLAND fragment down to the ocean, sloping the reach into the ground. The
    /// rollback here still has to be deliberately loud, because this classification is also what decides
    /// where a pad-split river's earlier runs are allowed to sit.
    /// </summary>
    public sealed class CrestRiverRunClampTests
    {
        [Test]
        public void IsMouthRun_LastRunOfSplitRiver_IsTheMouth()
        {
            var feature = CreateRun(runIndex: 2, runCount: 3);

            Assert.IsTrue(CrestRiverSplineBuilder.IsMouthRun(feature));
        }

        [Test]
        public void IsMouthRun_EarlierRunOfSplitRiver_IsNotTheMouth()
        {
            for (var runIndex = 0; runIndex < 2; runIndex++)
            {
                var feature = CreateRun(runIndex, runCount: 3);

                Assert.IsFalse(
                    CrestRiverSplineBuilder.IsMouthRun(feature),
                    $"run {runIndex} of 3 ends at a protected boundary inland, not at the sea.");
            }
        }

        [Test]
        public void IsMouthRun_SingleRunRiver_IsTheMouth()
        {
            Assert.IsTrue(CrestRiverSplineBuilder.IsMouthRun(CreateRun(runIndex: 0, runCount: 1)));
        }

        /// <summary>
        /// A lake carries RunCount 0 and must keep the pre-existing behaviour, since it is not a split run.
        /// </summary>
        [Test]
        public void IsMouthRun_NonRunFeature_KeepsLegacyBehaviour()
        {
            var lake = new InlandWaterFootprintPlan.Feature
            {
                StableId = 11UL,
                Kind = InlandWaterFootprintPlan.FeatureKind.Lake,
                SourceRiverStableId = 0UL,
                RunCount = 0
            };

            Assert.IsTrue(CrestRiverSplineBuilder.IsMouthRun(lake));
            Assert.IsTrue(CrestRiverSplineBuilder.IsMouthRun(null));
        }

        private static InlandWaterFootprintPlan.Feature CreateRun(int runIndex, int runCount) =>
            new()
            {
                StableId = 100UL + (ulong)runIndex,
                SourceRiverStableId = 99UL,
                Kind = InlandWaterFootprintPlan.FeatureKind.River,
                RunIndex = runIndex,
                RunCount = runCount
            };
    }
}
#endif
