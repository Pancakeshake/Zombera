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
    ///     <para>
    ///     Retargeted from the removed backend's field names (spec / root / transform counts) onto the owned system's
    ///     body and mesh counts. The compatibility tests are kept because they are the ones that matter most: the perf
    ///     report is written by the HUB and read back by loops that may be older than the writer, so the metrics block has
    ///     to stay additive - absent in an old report, ignored by an old reader, and never fatal when a member is
    ///     missing.
    ///     </para>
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
            created.createdBodies = 1;
            Assert.IsFalse(created.IsNoOp, "creating a body is work");

            var updated = default(WorldWaterBuildMetrics);
            updated.updatedBodies = 1;
            Assert.IsFalse(updated.IsNoOp, "changing a body is work");

            var removed = default(WorldWaterBuildMetrics);
            removed.removedBodies = 1;
            Assert.IsFalse(removed.IsNoOp, "removing a body is work");
        }

        [Test]
        public void IsNoOp_IgnoresUnchangedBodies()
        {
            // Unchanged bodies are the whole point of the fingerprint gate: they are present and correct, not work
            // performed. Counting them would make "no-op" unreachable on any real map.
            var metrics = default(WorldWaterBuildMetrics);
            metrics.unchangedBodies = 250;
            metrics.lakeBodyCount = 200;
            metrics.riverBodyCount = 50;
            metrics.vertexCount = 900000;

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
        public void BodyCount_SumsEveryKind()
        {
            var metrics = default(WorldWaterBuildMetrics);
            metrics.oceanBodyCount = 1;
            metrics.lakeBodyCount = 7;
            metrics.riverBodyCount = 11;

            Assert.AreEqual(19, metrics.BodyCount);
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
                    oceanMs = 11,
                    lakeMs = 22,
                    riverMs = 33,
                    registryMs = 44,
                    reconcileMs = 45,
                    totalMs = 55,
                    oceanBodyCount = 1,
                    lakeBodyCount = 3,
                    riverBodyCount = 6,
                    vertexCount = 70000,
                    triangleCount = 34000,
                    invalidBodySkips = 2,
                    createdBodies = 2,
                    updatedBodies = 3,
                    unchangedBodies = 4,
                    removedBodies = 5,
                    minPointSpacingMeters = 300f,
                    maxPointSpacingMeters = 500f
                }
            };

            var json = JsonUtility.ToJson(entry);
            // Field names are part of the artifact's contract: tooling greps this file.
            StringAssert.Contains("\"unchangedBodies\"", json);
            StringAssert.Contains("\"maxPointSpacingMeters\"", json);
            StringAssert.Contains("\"invalidBodySkips\"", json);

            var back = JsonUtility.FromJson<StageEntryLike>(json);

            Assert.AreEqual("BuildWaterSurfaces", back.stageId);
            Assert.AreEqual(55L, back.water.totalMs);
            Assert.AreEqual(33L, back.water.riverMs);
            Assert.AreEqual(5, back.water.removedBodies);
            Assert.AreEqual(70000, back.water.vertexCount);
            Assert.AreEqual(2, back.water.invalidBodySkips);
            Assert.AreEqual(10, back.water.BodyCount);
            Assert.AreEqual(500f, back.water.maxPointSpacingMeters, 0.001f);
            Assert.IsFalse(back.water.IsNoOp, "the round-trip must not lose the fact that work happened");
        }

        [Test]
        public void Json_LeavesAMissingWaterBlockAtItsDefault()
        {
            // Mirrors a report written BEFORE these metrics existed: the entry simply has no "water" member. Reading it
            // must yield a default block rather than throw, which is exactly why the metrics are an optional field on the
            // existing entry instead of a new required one.
            const string legacy =
                "{\"stageId\":\"BuildWaterSurfaces\",\"displayName\":\"Build Water Surfaces\",\"durationMs\":586}";

            var entry = JsonUtility.FromJson<StageEntryLike>(legacy);

            Assert.AreEqual("BuildWaterSurfaces", entry.stageId);
            Assert.AreEqual(586L, entry.durationMs);
            Assert.IsFalse(entry.water.HasRun, "an absent block must read as 'no run', not as a zero-length run");
            Assert.AreEqual(0, entry.water.BodyCount);
            Assert.AreEqual(0L, entry.water.reconcileMs);
            Assert.IsTrue(entry.water.IsNoOp);
        }
    }
}
#endif
