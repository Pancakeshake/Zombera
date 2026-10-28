using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The off-thread graph build: input is copied before the worker starts, the result is published
    ///     exactly once, and a throwing builder surfaces as an error instead of an unobserved task.
    /// </summary>
    [TestFixture]
    public sealed class BackgroundGraphBuildTests
    {
        private static List<RoadPolyline> Roads()
        {
            return new List<RoadPolyline>
            {
                new()
                {
                    id = 7,
                    roadClass = RoadClass.Local,
                    widthMeters = 8f,
                    pointsXZ = new List<Vector2> { new(0f, 0f), new(100f, 0f) }
                }
            };
        }

        [Test]
        public void StartCopiesTheInputAndPublishesTheResultOnce()
        {
            var roads = Roads();
            var release = new ManualResetEventSlim(false);
            string seen = null;
            var build = new BackgroundGraphBuild<string>(snapshot =>
            {
                release.Wait(5000);
                seen = snapshot.Length + ":" + snapshot[0].pointsXZ.Count;
                return seen;
            });

            Assert.IsTrue(build.Start(roads, 3));
            Assert.IsTrue(build.IsRunning);
            Assert.IsFalse(build.Start(roads, 4), "a second build must not start while one is running");
            Assert.IsFalse(build.TryPublish(out _, out _), "an unfinished build has nothing to publish");

            // Mutating the live polyline now must not reach the worker's snapshot.
            roads[0].pointsXZ.Add(new Vector2(200f, 0f));
            release.Set();

            var watch = Stopwatch.StartNew();
            while (!build.HasPendingResult && watch.Elapsed.TotalSeconds < 5.0) Thread.Sleep(1);

            Assert.IsTrue(build.TryPublish(out var graph, out var version));
            Assert.AreEqual("1:2", graph);
            Assert.AreEqual("1:2", seen);
            Assert.AreEqual(3, version);
            Assert.IsNull(build.Error);
            Assert.IsFalse(build.TryPublish(out _, out _), "a published result must not be published twice");

            // A finished build may be started again with a fresh input.
            Assert.IsTrue(build.Start(roads, 5));
            release.Set();
            while (!build.HasPendingResult && watch.Elapsed.TotalSeconds < 10.0) Thread.Sleep(1);
            Assert.IsTrue(build.TryPublish(out var second, out var secondVersion));
            Assert.AreEqual("1:3", second);
            Assert.AreEqual(5, secondVersion);
        }

        [Test]
        public void ThrowingBuilderSurfacesAsAnErrorAndStillPublishesOnce()
        {
            var build = new BackgroundGraphBuild<string>(_ => throw new System.InvalidOperationException("boom"));

            Assert.IsTrue(build.Start(Roads(), 9));
            var watch = Stopwatch.StartNew();
            while (!build.HasPendingResult && watch.Elapsed.TotalSeconds < 5.0) Thread.Sleep(1);

            Assert.IsTrue(build.TryPublish(out var graph, out var version));
            Assert.IsNull(graph);
            Assert.AreEqual(9, version);
            Assert.IsNotNull(build.Error);
            StringAssert.Contains("boom", build.Error.Message);
            Assert.IsFalse(build.TryPublish(out _, out _));
        }
    }
}
