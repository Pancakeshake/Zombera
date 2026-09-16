#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Phase 0 of <c>Assets/Plans/hydrology-river-flow-simplification-plan.md</c>: lock the split-run regression
    /// down before anything is built on top of it.
    /// <para>
    /// WHY IT EXISTS. A river is split into RUNS wherever its course enters city-pad protection, because pad
    /// cores are carve-excluded and no water exists there. Every run used to be given the SOURCE river's id, and
    /// a collision was resolved by XOR-ing the id with the feature-list position. The renderer addresses a river
    /// through <c>TryGetFeature(RiverPolyline.StableId)</c>, which can only ever return one feature per id - so
    /// every run after the first was unreachable and the river was drawn as a single fragment.
    /// </para>
    /// <para>
    /// MEASURED ON THE PRODUCTION SEED, which is the before-baseline these tests exist to protect:
    /// 12 logical rivers, 20 footprint river runs, 2 rivers resolving to no feature at all, and 1,748 m drawn
    /// from 18,088 m of planned centreline (9.7%).
    /// </para>
    /// </summary>
    public sealed class InlandWaterFootprintRunIdentityTests
    {
        /// <summary>The logical river id every case in this fixture builds against.</summary>
        private const ulong RiverId = 4242UL;

        private const int GridWidth = 48;
        private const int GridHeight = 4;
        private const float Cell = 16f;
        private const float RiverZ = 32f;

        /// <summary>Cells covered by the two protected blocks that cut the river into three runs.</summary>
        private static readonly (int Min, int Max)[] ProtectedBlocks = { (12, 17), (30, 35) };

        /// <summary>Same option shape the sibling footprint suites use, so results are comparable.</summary>
        private static readonly InlandWaterFootprintOptions Options =
            new(0f, 1000f, 8f, 0.05f, 0.25f, 0.25f, 0.5f, 32f, 2);

        [Test]
        public void SplitRiver_IndexesEveryRunUnderItsSourceId()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            try
            {
                var plan = BuildSplitPlan(out _);
                var footprint = InlandWaterFootprintPlan.Build(plan, profile, Options);

                Assert.IsTrue(
                    footprint.TryGetRiverRuns(RiverId, out var runs),
                    "the source river must be reachable through the runs index");
                Assert.GreaterOrEqual(runs.Count, 2, "two protected blocks must split the river into several runs");

                var seen = new HashSet<ulong>();
                for (var i = 0; i < runs.Count; i++)
                {
                    var run = runs[i];
                    Assert.AreEqual(RiverId, run.SourceRiverStableId, "every run must name its source river");
                    Assert.AreEqual(i, run.RunIndex, "runs must be ordered upstream to mouth");
                    Assert.AreEqual(runs.Count, run.RunCount, "each run must know how many runs the river has");
                    Assert.GreaterOrEqual(
                        run.Points.Count, 2,
                        "a run with fewer than two controls cannot build a ribbon and must not be published");
                    Assert.IsTrue(seen.Add(run.StableId), "run ids must be unique within a source river");
                }

                Assert.AreEqual(
                    RiverId, runs[0].StableId,
                    "run 0 keeps the source river id, so every existing source-id lookup still resolves");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        ///     The defect Phase 0 exists to record, stated as an assertion. The renderer looked rivers up by
        ///     source id, which by construction yields one run; this pins that behaviour so Phase 2's change to
        ///     per-run rendering is a deliberate, visible break rather than a silent one.
        /// </summary>
        [Test]
        public void SplitRiver_SourceIdLookupReachesOnlyTheFirstRun()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            try
            {
                var plan = BuildSplitPlan(out _);
                var footprint = InlandWaterFootprintPlan.Build(plan, profile, Options);

                Assert.IsTrue(footprint.TryGetRiverRuns(RiverId, out var runs));
                Assert.Greater(runs.Count, 1, "the fixture must actually split, or this test proves nothing");

                Assert.IsTrue(footprint.TryGetFeature(RiverId, out var bySourceId));
                Assert.AreEqual(
                    runs[0].StableId, bySourceId.StableId,
                    "a source-id lookup resolves run 0 only - the remaining runs have different ids");
                for (var i = 1; i < runs.Count; i++)
                {
                    Assert.AreNotEqual(
                        bySourceId.StableId, runs[i].StableId,
                        "run " + i + " is a different feature, so one source-id lookup cannot reach it");
                }
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        ///     Run identity must be a pure function of the source river and the run index. It used to depend on
        ///     the feature list position, so inserting an unrelated feature earlier in the build changed a run's
        ///     id - which would break save/state identity as well as rendering.
        /// </summary>
        [Test]
        public void SplitRiver_RunIdsAreStableAcrossIndependentBuilds()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            try
            {
                var first = InlandWaterFootprintPlan.Build(BuildSplitPlan(out _), profile, Options);
                var second = InlandWaterFootprintPlan.Build(BuildSplitPlan(out _), profile, Options);

                Assert.IsTrue(first.TryGetRiverRuns(RiverId, out var firstRuns));
                Assert.IsTrue(second.TryGetRiverRuns(RiverId, out var secondRuns));
                Assert.AreEqual(firstRuns.Count, secondRuns.Count, "the same input must split the same way");

                for (var i = 0; i < firstRuns.Count; i++)
                {
                    Assert.AreEqual(
                        firstRuns[i].StableId, secondRuns[i].StableId,
                        "run " + i + " must get the same id in an independent build");
                }
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>A source with no usable run is omitted entirely rather than left as an empty logical root.</summary>
        [Test]
        public void FullyProtectedRiver_PublishesNoRuns()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            try
            {
                var plan = BuildPlan(allProtected: true);
                var footprint = InlandWaterFootprintPlan.Build(plan, profile, Options);

                Assert.IsFalse(
                    footprint.TryGetRiverRuns(RiverId, out var runs),
                    "a river entirely inside pad protection cannot render and must publish no runs");
                Assert.IsTrue(runs == null || runs.Count == 0, "and must leave no empty root behind");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        ///     A straight river across the grid with two protected blocks over it, so the split is deterministic
        ///     and the runs are long enough to survive the adaptive spacing pass.
        /// </summary>
        private static HydrologyPlan BuildSplitPlan(out int protectedCells) =>
            BuildPlan(allProtected: false, out protectedCells);

        private static HydrologyPlan BuildPlan(bool allProtected) => BuildPlan(allProtected, out _);

        private static HydrologyPlan BuildPlan(bool allProtected, out int protectedCells)
        {
            var points = new List<Vector2>();
            for (var x = Cell; x <= (GridWidth - 1) * Cell; x += Cell)
                points.Add(new Vector2(x, RiverZ));

            var river = WorldBuilderTestFixtures.CreateRiver(RiverId, points.ToArray(), 40f, 4f);
            var plan = WorldBuilderTestFixtures.CreateWaterPlan(GridWidth, GridHeight, Cell, new[] { river });

            var mask = new bool[plan.Width * plan.Height];
            protectedCells = 0;
            for (var z = 0; z < plan.Height; z++)
            {
                for (var x = 0; x < plan.Width; x++)
                {
                    var blocked = allProtected || InProtectedBlock(x);
                    if (!blocked)
                        continue;
                    mask[plan.Index(x, z)] = true;
                    protectedCells++;
                }
            }

            plan.SetPadProtectionMask(mask);
            return plan;
        }

        private static bool InProtectedBlock(int x)
        {
            for (var i = 0; i < ProtectedBlocks.Length; i++)
            {
                if (x >= ProtectedBlocks[i].Min && x <= ProtectedBlocks[i].Max)
                    return true;
            }

            return false;
        }
    }
}
#endif
