using System;
using System.IO;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureEdgeBugRegressionTests
    {
        [Test]
        public void UncachedTileDropsNullLiveRows()
        {
            var snapshot = new StructureTileStore();
            var live = new StructureTileStore();
            var wall = new StructureRecord { DefId = "wall", Tier = 1 };
            live.GetOrAdd(2, -1, 7).Structures.AddRange(new[] { null, wall, null });

            StructureTileStoreMerge.MergeLiveStructures(snapshot, live);

            var restored = StructureTileStore.Deserialize(snapshot.Serialize());
            Assert.That(restored.TryGet(2, -1, out var tile), Is.True);
            Assert.That(tile.Structures.Count, Is.EqualTo(1));
            Assert.That(tile.Structures[0].DefId, Is.EqualTo("wall"));
        }


        [Test]
        public void NaNMaxHpIsRejected()
        {
            var health = new StructureHealthModel(100f, 1);
            // Unity's bundled NUnit has no Assert.Multiple.
            foreach (var maxHp in new[] { float.NaN })
            {
                Assert.That(() => new StructureHealthModel(maxHp, 1),
                    Throws.TypeOf<ArgumentOutOfRangeException>(), "Construct with " + maxHp);
                Assert.That(() => health.UpgradeTo(maxHp, 2),
                    Throws.TypeOf<ArgumentOutOfRangeException>(), "Upgrade with " + maxHp);
            }
        }
    }
}
