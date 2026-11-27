#if UNITY_EDITOR
using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Step 5 seed 1 sat 35+ min in StampInfrastructureTerrain: every guard check walked every road point
    /// (RoadPolyline.BoundsXZ recomputes per call). The old guard takes ~2 min here; the cached one ~ms.
    /// </summary>
    public sealed class RampEmbankmentGuardCostTests
    {
        [Test]
        public void IsProtected_FarFromEveryRoad_DoesNotScaleWithRoadPoints()
        {
            var network = new RoadNetworkRuntime(1);
            for (var r = 0; r < 200; r++)
            {
                var road = new RoadPolyline { id = r, widthMeters = 8f };
                for (var p = 0; p < 2000; p++)
                    road.pointsXZ.Add(new Vector2(r * 50f, p * 2f));
                network.AddRoad(road);
            }

            var guard = new RampEmbankmentGuard(null, network, null, null);
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < 5000; i++)
                Assert.That(guard.IsProtected(new Vector2(-1000f - i, -1000f), -1, out _), Is.False);

            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(1500),
                "5000 guard checks must not walk 400k road points each");
        }
    }
}
#endif
