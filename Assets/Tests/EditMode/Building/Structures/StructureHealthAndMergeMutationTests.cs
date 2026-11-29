using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureHealthMutationTests
    {
        [TestCase(0)]
        [TestCase(5)]
        public void ConstructorRejectsUnsupportedTiers(int tier)
        {
            AssertRangeError(() => new StructureHealthModel(100f, tier), "tier", "Tier must be 1..4.");
        }

        [Test]
        public void ConstructorReportsWhyZeroCapacityIsInvalid()
        {
            AssertRangeError(() => new StructureHealthModel(0f, 1), "maxHp", "Max HP must be positive.");
        }

        [TestCase(-1f, 0f, false)]
        [TestCase(0.25f, 0.25f, false)]
        [TestCase(2f, 1f, true)]
        public void FromFractionRestoresClampedHealthAtTopTier(float saved, float expected, bool intact)
        {
            var wall = BuildCatalog.Get("wall");
            var health = StructureHealthModel.FromFraction(wall, 4, saved);

            Assert.That(health.Hp, Is.EqualTo(expected * wall.MaxHpAt(4)));
            Assert.That(health.IsIntact, Is.EqualTo(intact));
        }

        [Test]
        public void CatalogueOperationsIdentifyMissingDefinition()
        {
            var health = new StructureHealthModel(100f, 1);
            Assert.That(() => StructureHealthModel.ForTier(null, 1),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("def"));
            Assert.That(() => StructureHealthModel.FromFraction(null, 1, 0.5f),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("def"));
            Assert.That(() => health.UpgradeTo(null, 2),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("def"));
        }

        [TestCase(0)]
        [TestCase(5)]
        public void UnsupportedUpgradeLeavesHealthUnchanged(int tier)
        {
            var health = new StructureHealthModel(40f, 100f, 2);
            AssertRangeError(() => health.UpgradeTo(200f, tier), "newTier", "Tier must be 1..4.");
            Assert.That(health.Tier, Is.EqualTo(2));
            Assert.That(health.MaxHp, Is.EqualTo(100f));
            Assert.That(health.Hp, Is.EqualTo(40f));
        }

        [TestCase(1)]
        [TestCase(4)]
        public void ExplicitTierChangePreservesFractionAtBothEndpoints(int tier)
        {
            var health = new StructureHealthModel(25f, 100f, 2);
            health.UpgradeTo(200f, tier);
            Assert.That(health.Tier, Is.EqualTo(tier));
            Assert.That(health.Hp, Is.EqualTo(50f));
        }

        [Test]
        public void ZeroUpgradeCapacityIsRejectedBeforeApplyingTier()
        {
            var health = new StructureHealthModel(100f, 1);
            AssertRangeError(() => health.UpgradeTo(0f, 2), "newMaxHp", "Max HP must be positive.");
            Assert.That(health.Tier, Is.EqualTo(1));
        }

        [Test]
        public void InvalidAmountsAreRejectedBeforeChangingHealth()
        {
            var health = new StructureHealthModel(50f, 100f, 1);
            AssertRangeError(() => health.TakeDamage(-1f), "amount", "Amount must be non-negative.");
            AssertRangeError(() => health.Heal(float.NaN), "amount", "Amount must be non-negative.");
            Assert.That(health.Hp, Is.EqualTo(50f));
        }

        [Test]
        public void SignedZeroAmountsReportZeroAppliedAndLeaveHealthUnchanged()
        {
            var health = new StructureHealthModel(50f, 100f, 1);
            Assert.That(BitConverter.SingleToInt32Bits(health.TakeDamage(-0.0f)), Is.Zero);
            Assert.That(BitConverter.SingleToInt32Bits(health.Heal(-0.0f)), Is.Zero);
            Assert.That(health.Hp, Is.EqualTo(50f));
        }

        [Test]
        public void DamageToBrokenStructurePreservesRestoredHpBits()
        {
            var health = new StructureHealthModel(-0.0f, 100f, 1);
            Assert.That(BitConverter.SingleToInt32Bits(health.TakeDamage(10f)), Is.Zero);
            Assert.That(BitConverter.SingleToInt32Bits(health.Hp), Is.EqualTo(int.MinValue));
        }

        [Test]
        public void FullStructureWithUnboundedCapacityReportsZeroHealing()
        {
            var health = new StructureHealthModel(float.PositiveInfinity, 1);
            Assert.That(health.Heal(1f), Is.Zero);
            Assert.That(health.Hp, Is.EqualTo(float.PositiveInfinity));
        }

        private static void AssertRangeError(TestDelegate action, string parameter, string reason)
        {
            var error = Assert.Throws<ArgumentOutOfRangeException>(action);
            Assert.That(error.ParamName, Is.EqualTo(parameter));
            Assert.That(error.Message, Does.Contain(reason));
        }
    }

    public sealed class StructureTileStoreMergeMutationTests
    {
        private static StructureRecord Wall(long id, float hp = 50f) =>
            new() { StructureId = new StructureId(id), DefId = "wall", Hp = hp, Tier = 1 };

        [Test]
        public void FindRecord_RequiresAnAssignedIdAndSearchesPastNullEntries()
        {
            var snapshot = new StructureTileStore();
            var wall = Wall(9);
            snapshot.GetOrAdd(2, -1, 7).Structures.AddRange(new[] { Wall(0), null, wall });

            Assert.That(StructureTileStoreMerge.FindRecord(null, 2, -1, 9), Is.Null);
            Assert.That(StructureTileStoreMerge.FindRecord(snapshot, 2, -1, 0), Is.Null);
            Assert.That(StructureTileStoreMerge.FindRecord(snapshot, 2, -1, 8), Is.Null);
            Assert.That(StructureTileStoreMerge.FindRecord(snapshot, 2, -1, 9), Is.SameAs(wall));
        }

        [Test]
        public void MergeLiveStructures_UpdatesFirstMatchingRowAndAppendsNewIds()
        {
            var snapshot = new StructureTileStore();
            var cached = snapshot.GetOrAdd(2, -1, 7).Structures;
            var untouched = Wall(3);
            var duplicate = Wall(9);
            cached.AddRange(new[] { untouched, Wall(9), duplicate });

            var live = new StructureTileStore();
            var damaged = Wall(9, 8f);
            var added = Wall(10);
            StructureTileStoreMerge.AddLiveRecord(snapshot, live, 2, -1, 7, damaged);
            StructureTileStoreMerge.AddLiveRecord(snapshot, live, 2, -1, 7, added);
            StructureTileStoreMerge.MergeLiveStructures(snapshot, live);

            Assert.That(cached, Is.EqualTo(new[] { untouched, damaged, duplicate, added }));
        }

        [Test]
        public void MergeLiveStructures_NullLiveRowLeavesExistingTileSerializable()
        {
            var snapshot = new StructureTileStore();
            snapshot.GetOrAdd(2, -1, 7).Structures.Add(Wall(9));
            var live = new StructureTileStore();
            StructureTileStoreMerge.AddLiveRecord(snapshot, live, 2, -1, 7, null);

            StructureTileStoreMerge.MergeLiveStructures(snapshot, live);

            var restored = StructureTileStore.Deserialize(snapshot.Serialize());
            Assert.That(restored.TryGet(2, -1, out var tile), Is.True);
            Assert.That(tile.Structures.Count, Is.EqualTo(1));
            Assert.That(tile.Structures[0].StructureId.Value, Is.EqualTo(9L));
        }

        [Test]
        public void MergeLiveStructures_NewTileSurvivesSaveAndLoad()
        {
            var snapshot = new StructureTileStore();
            var live = new StructureTileStore();
            live.GetOrAdd(-2, 4, 7).Structures.Add(Wall(11, 32f));

            StructureTileStoreMerge.MergeLiveStructures(snapshot, live);

            var restored = StructureTileStore.Deserialize(snapshot.Serialize(), 7);
            Assert.That(restored.TryGet(-2, 4, out var tile), Is.True);
            Assert.That(tile.Structures.Count, Is.EqualTo(1));
            Assert.That(tile.Structures[0].StructureId.Value, Is.EqualTo(11L));
            Assert.That(tile.Structures[0].Hp, Is.EqualTo(32f));
        }
    }
}
