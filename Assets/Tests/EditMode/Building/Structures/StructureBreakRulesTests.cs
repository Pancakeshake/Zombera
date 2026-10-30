// StructureBreakRules tests: the exactly-once live-break transition and its survival through stream-out.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureBreakRulesTests
    {
        [Test]
        public void MarkBroken_FirstCall_SetsBrokenAndZeroHp_ReturnsTrue()
        {
            var record = CreateCompleteRecord(300f);

            Assert.That(StructureBreakRules.MarkBroken(record), Is.True);
            Assert.That(record.State, Is.EqualTo(StructureState.Broken));
            Assert.That(record.Hp, Is.EqualTo(0f));
        }

        [Test]
        public void MarkBroken_SecondCall_ReturnsFalse()
        {
            var record = CreateCompleteRecord(300f);

            Assert.That(StructureBreakRules.MarkBroken(record), Is.True);
            Assert.That(StructureBreakRules.MarkBroken(record), Is.False);
        }

        [Test]
        public void MarkBroken_Null_ReturnsFalse()
        {
            Assert.That(StructureBreakRules.MarkBroken(null), Is.False);
        }

        [Test]
        public void ApplyReleasedWithoutRoot_NotKilled_LeavesRecord()
        {
            var record = CreateCompleteRecord(175f);

            StructureBreakRules.ApplyReleasedWithoutRoot(record, killed: false);

            Assert.That(record.State, Is.EqualTo(StructureState.Complete));
            Assert.That(record.Hp, Is.EqualTo(175f));
        }

        [Test]
        public void ApplyReleasedWithoutRoot_Killed_MarksBroken()
        {
            var record = CreateCompleteRecord(300f);

            StructureBreakRules.ApplyReleasedWithoutRoot(record, killed: true);

            Assert.That(record.State, Is.EqualTo(StructureState.Broken));
            Assert.That(record.Hp, Is.EqualTo(0f));
        }

        [Test]
        public void LiveKill_RequestsExactlyOneRebake()
        {
            var record = CreateCompleteRecord(300f);
            var trackBrokenCalls = 0;
            Action fakeNavSink = () => trackBrokenCalls++;

            // The Destroyed event fires twice for the same piece; only the first record transition may
            // reach the NavMesh host.
            Action destroyed = () =>
            {
                if (StructureBreakRules.MarkBroken(record)) fakeNavSink();
            };

            destroyed();
            destroyed();

            Assert.That(trackBrokenCalls, Is.EqualTo(1));
            Assert.That(record.State, Is.EqualTo(StructureState.Broken));
        }

        [Test]
        public void DestroyedPiece_PersistsAsBroken_AcrossStreamOutAndIn()
        {
            var store = new StructureTileStore();
            var record = CreateCompleteRecord(300f);
            var tile = new StructureTileRecord(6, -2, 4242);
            tile.Structures.Add(record);
            store.Add(tile);

            // Live kill, then a tile stream-out that only has the record left to write.
            Assert.That(StructureBreakRules.MarkBroken(record), Is.True);
            StructureBreakRules.ApplyReleasedWithoutRoot(record, killed: true);

            var restored = StructureTileStore.Deserialize(store.Serialize());
            Assert.That(restored.TryGet(6, -2, out var reloaded), Is.True);
            Assert.That(reloaded.Structures.Count, Is.EqualTo(1));

            var reloadedRecord = reloaded.Structures[0];
            Assert.That(reloadedRecord.State, Is.EqualTo(StructureState.Broken));
            Assert.That(reloadedRecord.Hp, Is.EqualTo(0f));
        }

        [Test]
        public void ReleasedWithoutRoot_KilledButAlreadyBroken_StaysBroken()
        {
            var record = CreateCompleteRecord(300f);
            Assert.That(StructureBreakRules.MarkBroken(record), Is.True);

            StructureBreakRules.ApplyReleasedWithoutRoot(record, killed: true);

            Assert.That(record.State, Is.EqualTo(StructureState.Broken));
            Assert.That(record.Hp, Is.EqualTo(0f));
        }

        private static StructureRecord CreateCompleteRecord(float hp) =>
            new(
                new StructureId(7L),
                "wall",
                2,
                new Vec3(1f, 0f, 2f),
                0f,
                hp,
                StructureState.Complete,
                1f,
                true,
                Array.Empty<ItemCost>(),
                null,
                null,
                null,
                false);
    }
}
