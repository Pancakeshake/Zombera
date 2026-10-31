// PLAN.md §8: registry lifecycle, NonAlloc distance ordering, type filter, tier updates and id helper.
using System.Numerics;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class StationRegistryTests
    {
        private static Vector3 At(float x)
        {
            return new Vector3(x, 0f, 0f);
        }

        [Test]
        public void RegisterThenTryGet()
        {
            var registry = new StationRegistry();
            registry.Register("bench_1", StationTypes.Workbench, 2, At(4f), "base_a");

            StationInfo info;
            Assert.That(registry.TryGet("bench_1", out info), Is.True);
            Assert.That(info.TypeId, Is.EqualTo(StationTypes.Workbench));
            Assert.That(info.Tier, Is.EqualTo(2));
            Assert.That(info.Position, Is.EqualTo(At(4f)));
            Assert.That(info.OwnerBaseId, Is.EqualTo("base_a"));
            Assert.That(registry.Count, Is.EqualTo(1));
        }

        [Test]
        public void ReRegisterSameIdIsIdempotent()
        {
            var registry = new StationRegistry();
            registry.Register("bench_1", StationTypes.Workbench, 1, At(4f), "base_a");
            registry.Register("bench_1", StationTypes.Workbench, 3, At(9f), "base_b");

            StationInfo info;
            registry.TryGet("bench_1", out info);
            Assert.That(registry.Count, Is.EqualTo(1));
            Assert.That(info.Tier, Is.EqualTo(3));
            Assert.That(info.Position, Is.EqualTo(At(9f)));
            Assert.That(info.OwnerBaseId, Is.EqualTo("base_b"));
        }

        [Test]
        public void UnregisterRemovesEntry()
        {
            var registry = new StationRegistry();
            registry.Register("bench_1", StationTypes.Workbench, 1, At(0f), "");
            Assert.That(registry.Unregister("bench_1"), Is.True);
            Assert.That(registry.Unregister("bench_1"), Is.False);
            Assert.That(registry.Count, Is.EqualTo(0));
        }

        [Test]
        public void SetTierUpdatesAndReportsMissing()
        {
            var registry = new StationRegistry();
            registry.Register("bench_1", StationTypes.Workbench, 1, At(0f), "");
            Assert.That(registry.SetTier("bench_1", 2), Is.True);
            StationInfo info;
            registry.TryGet("bench_1", out info);
            Assert.That(info.Tier, Is.EqualTo(2));
            Assert.That(registry.SetTier("missing", 2), Is.False);
        }

        [Test]
        public void FindStationsNearOrdersByDistance()
        {
            var registry = new StationRegistry();
            registry.Register("far", StationTypes.Workbench, 1, At(5f), "");
            registry.Register("near", StationTypes.Workbench, 1, At(1f), "");
            registry.Register("mid", StationTypes.Workbench, 1, At(3f), "");

            var buffer = new StationInfo[4];
            var count = registry.FindStationsNear(Vector3.Zero, 10f, StationTypes.Workbench, buffer);

            Assert.That(count, Is.EqualTo(3));
            Assert.That(buffer[0].StationId, Is.EqualTo("near"));
            Assert.That(buffer[1].StationId, Is.EqualTo("mid"));
            Assert.That(buffer[2].StationId, Is.EqualTo("far"));
        }

        [Test]
        public void FindStationsNearFiltersByRadius()
        {
            var registry = new StationRegistry();
            registry.Register("far", StationTypes.Workbench, 1, At(5f), "");
            registry.Register("near", StationTypes.Workbench, 1, At(1f), "");

            var buffer = new StationInfo[4];
            var count = registry.FindStationsNear(Vector3.Zero, 2f, StationTypes.Workbench, buffer);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(buffer[0].StationId, Is.EqualTo("near"));
        }

        [Test]
        public void FindStationsNearFiltersByType()
        {
            var registry = new StationRegistry();
            registry.Register("bench", StationTypes.Workbench, 1, At(1f), "");
            registry.Register("forge", StationTypes.Forge, 1, At(2f), "");

            var buffer = new StationInfo[4];
            var count = registry.FindStationsNear(Vector3.Zero, 10f, StationTypes.Forge, buffer);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(buffer[0].StationId, Is.EqualTo("forge"));
        }

        [Test]
        public void NullOrEmptyTypeFilterMatchesEveryStation()
        {
            var registry = new StationRegistry();
            registry.Register("bench", StationTypes.Workbench, 1, At(1f), "");
            registry.Register("forge", StationTypes.Forge, 1, At(2f), "");

            var buffer = new StationInfo[4];
            Assert.That(registry.FindStationsNear(Vector3.Zero, 10f, null, buffer), Is.EqualTo(2));
            Assert.That(registry.FindStationsNear(Vector3.Zero, 10f, "", buffer), Is.EqualTo(2));
        }

        [Test]
        public void NoneFilterMatchesNoRegistryStation()
        {
            var registry = new StationRegistry();
            registry.Register("bench", StationTypes.Workbench, 1, At(1f), "");
            var buffer = new StationInfo[4];
            Assert.That(registry.FindStationsNear(Vector3.Zero, 10f, StationTypes.None, buffer), Is.EqualTo(0));
        }

        [Test]
        public void SmallBufferKeepsNearestStations()
        {
            var registry = new StationRegistry();
            registry.Register("far", StationTypes.Workbench, 1, At(5f), "");
            registry.Register("near", StationTypes.Workbench, 1, At(1f), "");
            registry.Register("mid", StationTypes.Workbench, 1, At(3f), "");

            var buffer = new StationInfo[2];
            var count = registry.FindStationsNear(Vector3.Zero, 10f, StationTypes.Workbench, buffer);

            Assert.That(count, Is.EqualTo(2));
            Assert.That(buffer[0].StationId, Is.EqualTo("near"));
            Assert.That(buffer[1].StationId, Is.EqualTo("mid"));
        }

        [Test]
        public void ZeroOrNegativeRadiusReturnsNothing()
        {
            var registry = new StationRegistry();
            registry.Register("bench", StationTypes.Workbench, 1, Vector3.Zero, "");
            var buffer = new StationInfo[2];
            Assert.That(registry.FindStationsNear(Vector3.Zero, 0f, null, buffer), Is.EqualTo(0));
            Assert.That(registry.FindStationsNear(Vector3.Zero, -1f, null, buffer), Is.EqualTo(0));
        }

        [Test]
        public void FoundStationIdIsStableAndUniquePerProp()
        {
            var first = StationRegistry.FoundStationId("house_7", 3);
            var again = StationRegistry.FoundStationId("house_7", 3);
            var other = StationRegistry.FoundStationId("house_7", 4);
            Assert.That(first, Is.EqualTo(again));
            Assert.That(first, Is.Not.EqualTo(other));
        }

        [TestCase(StationTypes.Workbench, 3)]
        [TestCase(StationTypes.Forge, 3)]
        [TestCase(StationTypes.Campfire, 1)]
        [TestCase(StationTypes.SewingTable, 1)]
        [TestCase(StationTypes.None, 1)]
        [TestCase("unknown", 0)]
        public void MaxTierMatchesStationTable(string typeId, int expected)
        {
            Assert.That(StationTypes.MaxTier(typeId), Is.EqualTo(expected));
        }

        [Test]
        public void IsKnownCoversEightStationsAndHand()
        {
            Assert.That(StationTypes.All.Count, Is.EqualTo(8));
            Assert.That(StationTypes.IsKnown(StationTypes.AmmoPress), Is.True);
            Assert.That(StationTypes.IsKnown(StationTypes.None), Is.True);
            Assert.That(StationTypes.IsKnown("anvil"), Is.False);
        }
    }
}
