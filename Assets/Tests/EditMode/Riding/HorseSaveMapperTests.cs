// Horse save mapping: round trip, old saves, dead bodies, garbage numbers, unknown kinds and double apply.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseSaveMapperTests
    {
        private sealed class FakeRegistry : IHorseSaveRegistry
        {
            public readonly List<HorseSaveState> Spawned = new();

            public int DestroyCalls { get; private set; }

            public void DestroyOwnedHorses()
            {
                DestroyCalls++;
                Spawned.Clear();
            }

            public void Spawn(in HorseSaveState state)
            {
                Spawned.Add(state);
            }
        }

        [Test]
        public void RoundTripKeepsEveryField()
        {
            var state = new HorseSaveState(
                "horse-1", 1.5f, 2.25f, -3.75f, 45f, 210f, 62.5f, true, HorseSaveMapper.DefaultKind);

            var row = HorseSaveMapper.ToRow(in state);
            var back = HorseSaveMapper.FromRow(row);

            Assert.That(back.Id, Is.EqualTo("horse-1"));
            Assert.That(back.X, Is.EqualTo(1.5f));
            Assert.That(back.Y, Is.EqualTo(2.25f));
            Assert.That(back.Z, Is.EqualTo(-3.75f));
            Assert.That(back.Yaw, Is.EqualTo(45f));
            Assert.That(back.Health, Is.EqualTo(210f));
            Assert.That(back.Stamina, Is.EqualTo(62.5f));
            Assert.That(back.Owned, Is.True);
            Assert.That(back.Kind, Is.EqualTo(HorseSaveMapper.DefaultKind));
        }

        [Test]
        public void OlderSaveWithNullOrMissingListRestoresNothing()
        {
            var registry = new FakeRegistry();

            HorseSaveMapper.Apply(null, registry);
            Assert.That(registry.DestroyCalls, Is.EqualTo(1), "a null list still replaces the old set");
            Assert.That(registry.Spawned.Count, Is.EqualTo(0));

            HorseSaveMapper.Apply(new List<HorseSaveData>(), registry);
            Assert.That(registry.DestroyCalls, Is.EqualTo(2));
            Assert.That(registry.Spawned.Count, Is.EqualTo(0));
        }

        [Test]
        public void DeadHorseRoundTripsDead()
        {
            var state = new HorseSaveState(
                "horse-dead", 4f, 0f, 8f, 120f, 0f, 0f, true, HorseSaveMapper.DefaultKind);

            var row = HorseSaveMapper.ToRow(in state);
            Assert.That(row.health, Is.EqualTo(0f));

            var registry = new FakeRegistry();
            HorseSaveMapper.Apply(new List<HorseSaveData> { row }, registry);

            Assert.That(registry.Spawned.Count, Is.EqualTo(1));
            Assert.That(registry.Spawned[0].IsDead, Is.True);
        }

        [Test]
        public void GarbageValuesAreClamped()
        {
            var row = new HorseSaveData
            {
                id = "garbage",
                x = float.NaN,
                y = float.PositiveInfinity,
                z = float.NegativeInfinity,
                yaw = float.NaN,
                health = -12f,
                stamina = -4f,
                kind = null
            };

            var state = HorseSaveMapper.FromRow(row);
            Assert.That(state.X, Is.EqualTo(0f));
            Assert.That(state.Y, Is.EqualTo(0f));
            Assert.That(state.Z, Is.EqualTo(0f));
            Assert.That(state.Yaw, Is.EqualTo(0f));
            Assert.That(state.Health, Is.EqualTo(0f));
            Assert.That(state.Stamina, Is.EqualTo(0f));
            Assert.That(state.Kind, Is.EqualTo(HorseSaveMapper.DefaultKind));

            var high = HorseSaveMapper.FromRow(new HorseSaveData { id = "high", stamina = 500f, yaw = -90f });
            Assert.That(high.Stamina, Is.EqualTo(HorseSaveMapper.MaxStamina));
            Assert.That(high.Yaw, Is.EqualTo(270f));

            var fullTurn = HorseSaveMapper.FromRow(new HorseSaveData { id = "turn", yaw = 720f });
            Assert.That(fullTurn.Yaw, Is.EqualTo(0f));

            var registry = new FakeRegistry();
            HorseSaveMapper.Apply(
                new List<HorseSaveData> { row, new HorseSaveData { id = string.Empty } },
                registry);
            Assert.That(registry.Spawned.Count, Is.EqualTo(1), "a row with no id cannot be restored");
        }

        [Test]
        public void UnknownKindStillRestores()
        {
            var row = new HorseSaveData
            {
                id = "horse-future",
                x = 1f,
                y = 0f,
                z = 2f,
                yaw = 10f,
                health = 100f,
                stamina = 50f,
                owned = false,
                kind = "dragon"
            };

            var state = HorseSaveMapper.FromRow(row);
            Assert.That(state.Kind, Is.EqualTo("dragon"), "unknown kinds are preserved for forward compatibility");

            var registry = new FakeRegistry();
            HorseSaveMapper.Apply(new List<HorseSaveData> { row }, registry);

            Assert.That(registry.Spawned.Count, Is.EqualTo(1));
            Assert.That(registry.Spawned[0].Kind, Is.EqualTo("dragon"));
        }

        [Test]
        public void DoubleApplyDoesNotDuplicate()
        {
            var rows = new List<HorseSaveData>
            {
                new() { id = "horse-a", health = 100f, stamina = 50f, owned = true },
                new() { id = "horse-b", health = 0f, stamina = 0f, owned = false },
                new() { id = "horse-a", health = 100f, stamina = 50f, owned = true }
            };

            var registry = new FakeRegistry();
            HorseSaveMapper.Apply(rows, registry);
            HorseSaveMapper.Apply(rows, registry);

            Assert.That(registry.Spawned.Count, Is.EqualTo(2), "one horse per unique id after a double load");
            Assert.That(registry.Spawned[0].Id, Is.EqualTo("horse-a"));
            Assert.That(registry.Spawned[1].Id, Is.EqualTo("horse-b"));
        }

        [Test]
        public void ClaimedStrayId_IsKnownAndSpawnsExactlyOnce()
        {
            HorseKnownIds.Clear();
            var row = new HorseSaveData
            {
                id = "horse-stray-4-9-0", health = 240f, stamina = 80f, owned = true
            };

            HorseKnownIds.RestoreFromRows(new List<HorseSaveData> { row });
            var registry = new FakeRegistry();
            HorseSaveMapper.Apply(new List<HorseSaveData> { row }, registry);

            Assert.That(HorseKnownIds.IsKnown("horse-stray-4-9-0"), Is.True);
            Assert.That(registry.Spawned.Count, Is.EqualTo(1));
            Assert.That(HorseKnownIds.ShouldCullStray(true, true, false, false), Is.False,
                "an owned horse is the saved body, never a stray to cull");
        }

        [Test]
        public void DeadStrayId_IsKnownAndComesBackDead()
        {
            HorseKnownIds.Clear();
            var row = new HorseSaveData
            {
                id = "horse-stray-1-2-1", health = 0f, stamina = 0f, owned = false
            };

            HorseKnownIds.RestoreFromRows(new List<HorseSaveData> { row });
            var registry = new FakeRegistry();
            HorseSaveMapper.Apply(new List<HorseSaveData> { row }, registry);

            Assert.That(HorseKnownIds.IsKnown(row.id), Is.True);
            Assert.That(registry.Spawned.Count, Is.EqualTo(1));
            Assert.That(registry.Spawned[0].IsDead, Is.True);
            Assert.That(HorseKnownIds.ShouldCullStray(true, false, true, false), Is.False,
                "the dead body is restored, not culled");
        }

        [Test]
        public void LoadOrder_StraySpawnedBeforeLoad_IsCulledWhenItsIdIsKnown()
        {
            HorseKnownIds.Clear();

            Assert.That(HorseKnownIds.ShouldCullStray(true, false, false, false), Is.True,
                "an unowned living stray spawned before the save load must go");
            Assert.That(HorseKnownIds.ShouldCullStray(true, true, false, false), Is.False);
            Assert.That(HorseKnownIds.ShouldCullStray(true, false, true, false), Is.False);
            Assert.That(HorseKnownIds.ShouldCullStray(true, false, false, true), Is.False);
            Assert.That(HorseKnownIds.ShouldCullStray(false, false, false, false), Is.False);
        }

        [Test]
        public void OlderGuidIds_StillLoadAndAreKnown()
        {
            HorseKnownIds.Clear();
            var guidId = "horse-" + System.Guid.NewGuid().ToString("N");
            var row = new HorseSaveData { id = guidId, health = 100f, stamina = 40f, owned = true };

            HorseKnownIds.RestoreFromRows(new List<HorseSaveData> { row });
            var registry = new FakeRegistry();
            HorseSaveMapper.Apply(new List<HorseSaveData> { row }, registry);

            Assert.That(HorseKnownIds.IsKnown(guidId), Is.True);
            Assert.That(registry.Spawned.Count, Is.EqualTo(1));
            Assert.That(registry.Spawned[0].Id, Is.EqualTo(guidId));
        }

        [Test]
        public void KnownIds_IgnoreBlankRowsAndClear()
        {
            HorseKnownIds.RestoreFromRows(new List<HorseSaveData>
            {
                new() { id = string.Empty },
                new() { id = "horse-ok" }
            });

            Assert.That(HorseKnownIds.Count, Is.EqualTo(1));
            Assert.That(HorseKnownIds.IsKnown("horse-ok"), Is.True);
            Assert.That(HorseKnownIds.IsKnown(null), Is.False);

            HorseKnownIds.Clear();
            Assert.That(HorseKnownIds.Count, Is.EqualTo(0));
        }
    }
}
