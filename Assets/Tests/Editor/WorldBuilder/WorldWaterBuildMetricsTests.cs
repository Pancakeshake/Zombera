#if UNITY_EDITOR
using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Water metrics: the numbers that answer "did this build actually do anything, and where did the time go".
    /// </summary>
    /// <remarks>
    ///     The compatibility tests matter most. The perf report is written by the HUB and read back by loops that
    ///     may be older than the writer, so the metrics block has to be additive: absent in an old report, ignored
    ///     by an old reader.
    /// </remarks>
    public sealed class WorldWaterBuildMetricsTests
    {
        /// <summary>Stands in for the hub's per-stage report entry, which lives in a non-auto-referenced assembly.</summary>
        [Serializable]
        private sealed class StageEntryLike
        {
            public string stageId;
            public long durationMs;
            public WorldWaterBuildMetrics water;
        }

        [Test]
        public void IsNoOp_IsTrueOnlyWhenReconciliationChangedNothing()
        {
            Assert.IsTrue(default(WorldWaterBuildMetrics).IsNoOp, "a run that changed nothing is a no-op");

            var created = default(WorldWaterBuildMetrics);
            created.createdRoots = 1;
            Assert.IsFalse(created.IsNoOp, "creating a root is work");

            var updated = default(WorldWaterBuildMetrics);
            updated.updatedRoots = 1;
            Assert.IsFalse(updated.IsNoOp, "changing a root is work");

            var removed = default(WorldWaterBuildMetrics);
            removed.removedRoots = 1;
            Assert.IsFalse(removed.IsNoOp, "removing a root is work");
        }

        [Test]
        public void IsNoOp_IgnoresUnchangedRoots()
        {
            // Unchanged roots are the whole point of the fingerprint gate: they are present and correct, not
            // work performed. Counting them would make "no-op" unreachable on any real map.
            var metrics = default(WorldWaterBuildMetrics);
            metrics.unchangedRoots = 250;
            metrics.rootCount = 250;
            metrics.pointCount = 9000;

            Assert.IsTrue(metrics.IsNoOp);
        }

        [Test]
        public void HasRun_DistinguishesNoRunFromAZeroLengthRun()
        {
            Assert.IsFalse(default(WorldWaterBuildMetrics).HasRun, "default means the stage has not run");

            var ran = default(WorldWaterBuildMetrics);
            ran.totalMs = 1;
            Assert.IsTrue(ran.HasRun);
        }

        [Test]
        public void Json_RoundTripsAWaterBlock()
        {
            var entry = new StageEntryLike
            {
                stageId = "BuildWaterSurfaces",
                durationMs = 586,
                water = new WorldWaterBuildMetrics
                {
                    ensureSimulatorMs = 11,
                    specBuildMs = 22,
                    reconcileMs = 33,
                    depthRenderMs = 44,
                    totalMs = 55,
                    specCount = 6,
                    lakeSpecCount = 1,
                    rootCount = 6,
                    pointCount = 700,
                    transformCount = 706,
                    createdRoots = 2,
                    updatedRoots = 3,
                    unchangedRoots = 4,
                    removedRoots = 5,
                    minPointSpacingMeters = 300f,
                    maxPointSpacingMeters = 500f
                }
            };

            var json = JsonUtility.ToJson(entry);
            // Field names are part of the artifact's contract: tooling greps this file.
            StringAssert.Contains("\"unchangedRoots\"", json);
            StringAssert.Contains("\"maxPointSpacingMeters\"", json);

            var back = JsonUtility.FromJson<StageEntryLike>(json);

            Assert.AreEqual("BuildWaterSurfaces", back.stageId);
            Assert.AreEqual(55L, back.water.totalMs);
            Assert.AreEqual(33L, back.water.reconcileMs);
            Assert.AreEqual(5, back.water.removedRoots);
            Assert.AreEqual(706, back.water.transformCount);
            Assert.AreEqual(500f, back.water.maxPointSpacingMeters, 0.001f);
            Assert.IsFalse(back.water.IsNoOp, "the round-trip must not lose the fact that work happened");
        }

        [Test]
        public void Json_LeavesAMissingWaterBlockAtItsDefault()
        {
            // Mirrors a report written BEFORE these metrics existed: the entry simply has no "water" member.
            // Reading it must yield a default block rather than throw, which is exactly why the metrics are an
            // optional field on the existing entry instead of a new required one.
            const string legacy =
                "{\"stageId\":\"BuildWaterSurfaces\",\"displayName\":\"Build Water Surfaces\",\"durationMs\":586}";

            var entry = JsonUtility.FromJson<StageEntryLike>(legacy);

            Assert.AreEqual("BuildWaterSurfaces", entry.stageId);
            Assert.AreEqual(586L, entry.durationMs);
            Assert.IsFalse(entry.water.HasRun, "an absent block must read as 'no run', not as a zero-length run");
            Assert.AreEqual(0, entry.water.rootCount);
            Assert.AreEqual(0L, entry.water.reconcileMs);
            Assert.IsTrue(entry.water.IsNoOp);
        }
    }
}
#endif
