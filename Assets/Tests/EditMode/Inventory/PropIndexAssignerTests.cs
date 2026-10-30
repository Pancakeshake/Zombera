using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;
using Zombera.Props;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     The stability contract behind <c>ContainerIds.House(houseKey, propIndex)</c>: the index is a
    ///     room-local sort position (<c>roomIndex * 1000 + localIndex</c>) in the finished layout, never the
    ///     placer's iteration order.
    /// </summary>
    public sealed class PropIndexAssignerTests
    {
        private const int ShuffleCount = 200;
        private const int ShuffleSeed = 987654321;
        private const int RoomStride = PropIndexAssigner.RoomStride;

        [Test]
        public void Assign_IsIndependentOfInputOrder_PerRoom()
        {
            const int count = 30;
            var keys = new PropIndexAssigner.PropSortKey[count];
            for (var i = 0; i < count; i++)
            {
                keys[i] = new PropIndexAssigner.PropSortKey(
                    i / 6, (HousePropRole)(i % 13), "Prefab" + (i % 7),
                    (i % 5) * 0.37f, (i % 2) * 0.25f, (i % 3) * 0.53f,
                    (i * 17) % 360, "Name" + i, "/" + i);
            }

            var expected = PropIndexAssigner.Assign(keys);
            var random = new Random(ShuffleSeed);
            var order = new int[count];

            for (var shuffle = 0; shuffle < ShuffleCount; shuffle++)
            {
                Shuffle(order, random);

                var shuffled = new PropIndexAssigner.PropSortKey[count];
                for (var i = 0; i < count; i++)
                    shuffled[i] = keys[order[i]];

                var actual = PropIndexAssigner.Assign(shuffled);
                for (var i = 0; i < count; i++)
                {
                    Assert.That(actual[i], Is.EqualTo(expected[order[i]]),
                        $"shuffle {shuffle}, input {i}");

                    // Every prop stays inside its own room's block, whatever the input order.
                    Assert.That(expected[order[i]] / RoomStride,
                        Is.EqualTo(shuffled[i].RoomIndex), $"shuffle {shuffle}, room block {i}");
                }
            }
        }

        [Test]
        public void Assign_NumbersEachRoomInItsOwnThousandBlock()
        {
            const int rooms = 4;
            const int perRoom = 3;
            var keys = new PropIndexAssigner.PropSortKey[rooms * perRoom];
            for (var i = 0; i < keys.Length; i++)
            {
                var room = i / perRoom;
                keys[i] = new PropIndexAssigner.PropSortKey(
                    room, HousePropRole.Storage, "Prefab" + (char)('A' + i), 0f, 0f, 0f, 0f,
                    "Prefab" + (char)('A' + i), "/" + i);
            }

            var indices = PropIndexAssigner.Assign(keys);
            for (var i = 0; i < keys.Length; i++)
            {
                var room = keys[i].RoomIndex;
                var local = i % perRoom;
                Assert.That(indices[i], Is.EqualTo((room * RoomStride) + local), $"prop {i}");
            }
        }

        [Test]
        public void Assign_ReDressingRoomTwo_LeavesOtherRoomsIdentical()
        {
            var baseline = BuildHouse(rooms: 4, perRoom: 4);
            var expected = PropIndexAssigner.Assign(baseline);
            var expectedByRoom = IndexByRoomPath(baseline, expected);

            // Room 2 is re-dressed: one prop is removed, one moves, one is added. Rooms 0, 1 and 3 are
            // handed to the assigner exactly as before.
            var redressed = new List<PropIndexAssigner.PropSortKey>(baseline.Length);
            for (var i = 0; i < baseline.Length; i++)
            {
                var room = baseline[i].RoomIndex;
                if (room != 2 || i % 4 == 2)
                    continue;

                redressed.Add(i % 4 == 0
                    ? Move(baseline[i], x: baseline[i].LocalX + 5f)
                    : baseline[i]);
            }

            redressed.Add(new PropIndexAssigner.PropSortKey(
                2, HousePropRole.Storage, "Wardrobe_New", 0f, 0f, 0f, 0f, "Wardrobe_New", "/new"));

            var actual = PropIndexAssigner.Assign(redressed);
            var actualByRoom = IndexByRoomPath(redressed, actual);

            for (var i = 0; i < redressed.Count; i++)
            {
                var key = redressed[i];
                var identity = RoomPath(key);
                if (key.RoomIndex != 2)
                {
                    Assert.That(actualByRoom[identity], Is.EqualTo(expectedByRoom[identity]),
                        $"room {key.RoomIndex} prop {identity}");
                }
                else
                {
                    Assert.That(actual[i] / RoomStride, Is.EqualTo(2), $"room 2 block, {identity}");
                }
            }

            // The room-2 block is 2000..2003, and no other room's identity was renumbered.
            Assert.That(actualByRoom["2//0"], Is.GreaterThanOrEqualTo(2000));
            Assert.That(actualByRoom["2//0"], Is.LessThan(2004));
        }

        [Test]
        public void Assign_RejectsMoreThan999PropsInOneRoom()
        {
            var keys = new PropIndexAssigner.PropSortKey[1000];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = new PropIndexAssigner.PropSortKey(
                    0, HousePropRole.Storage, "Wardrobe", i * 0.01f, 0f, 0f, 0f,
                    "Wardrobe", "/" + i);
            }

            var error = Assert.Throws<InvalidOperationException>(
                () => PropIndexAssigner.Assign(keys));

            Assert.That(error.Message, Does.Contain("999"));
            Assert.That(error.Message, Does.Contain("room 0"));
        }

        [Test]
        public void Assign_AllowsExactly999PropsInOneRoom()
        {
            var keys = new PropIndexAssigner.PropSortKey[999];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = new PropIndexAssigner.PropSortKey(
                    0, HousePropRole.Storage, "Wardrobe", i * 0.01f, 0f, 0f, 0f,
                    "Wardrobe", "/" + i);
            }

            var indices = PropIndexAssigner.Assign(keys);

            Assert.That(indices[0], Is.Zero);
            Assert.That(indices[keys.Length - 1], Is.EqualTo(998));
        }

        [Test]
        public void Assign_RejectsANegativeRoomIndex()
        {
            var keys = new[]
            {
                new PropIndexAssigner.PropSortKey(0, HousePropRole.Storage, "Wardrobe", 0f, 0f, 0f, 0f),
                new PropIndexAssigner.PropSortKey(-1, HousePropRole.Storage, "Wardrobe", 0f, 0f, 0f, 0f),
            };

            var error = Assert.Throws<ArgumentOutOfRangeException>(
                () => PropIndexAssigner.Assign(keys));

            Assert.That(error.Message, Does.Contain("0 or greater"));
        }

        [Test]
        public void Assign_RoomTwoLocalThree_HasTheContainerIdHouseKey2003()
        {
            var keys = new PropIndexAssigner.PropSortKey[4];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = new PropIndexAssigner.PropSortKey(
                    2, HousePropRole.Storage, "Wardrobe", i, 0f, 0f, 0f, "Wardrobe", "/" + i);
            }

            var indices = PropIndexAssigner.Assign(keys);

            Assert.That(indices[3], Is.EqualTo(2003));
            Assert.That(ContainerIds.House("house-key", indices[3]),
                Is.EqualTo("house:house-key:2003"));
        }

        [Test]
        public void Assign_MovingOnePropTenCentimetres_LeavesThePrefixFixed()
        {
            // Same room, role and prefab, 3 cm apart, so +10 cm moves the prop past three neighbours.
            const int count = 6;
            var keys = new PropIndexAssigner.PropSortKey[count];
            for (var i = 0; i < count; i++)
            {
                keys[i] = new PropIndexAssigner.PropSortKey(
                    0, HousePropRole.Storage, "Wardrobe",
                    i * 0.03f, 0f, 0f, 0f, "Wardrobe", "/" + i);
            }

            var before = PropIndexAssigner.Assign(keys);
            var moved = (PropIndexAssigner.PropSortKey[])keys.Clone();
            moved[2] = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "Wardrobe",
                keys[2].LocalX + 0.10f, 0f, 0f, 0f, "Wardrobe", "/2");

            var after = PropIndexAssigner.Assign(moved);

            // The moved prop starts at local position 2 and lands at 5: everything BEFORE its old position
            // keeps its index; everything at/after that position may shift. That is the documented range.
            Assert.That(before[2], Is.EqualTo(2));
            for (var i = 0; i < count; i++)
            {
                if (i == 2 || before[i] >= before[2])
                    continue;

                Assert.That(after[i], Is.EqualTo(before[i]), $"prefix prop {i}");
            }

            Assert.That(after[2], Is.EqualTo(5));
            Assert.That(after[3], Is.EqualTo(2));
            Assert.That(after[4], Is.EqualTo(3));
            Assert.That(after[5], Is.EqualTo(4));
        }

        [Test]
        public void Assign_DuplicateKeys_UseNameThenSiblingPathDeterministically()
        {
            var keys = new[]
            {
                Key("Wardrobe", "Wardrobe", "1/2"),
                Key("Wardrobe", "Wardrobe", "1/1"),
                Key("Wardrobe", "Wardrobe", "2/1"),
                Key("Wardrobe", "Wardrobe", "0/3"),
                Key("Wardrobe", "Wardrobe", "0/2"),
                Key("Wardrobe", "Wardrobe", "0/1"),
            };

            var expected = PropIndexAssigner.Assign(keys);
            var byIdentity = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < keys.Length; i++)
                byIdentity[keys[i].SiblingPath] = expected[i];

            var random = new Random(ShuffleSeed);
            var order = new int[keys.Length];
            for (var shuffle = 0; shuffle < ShuffleCount; shuffle++)
            {
                Shuffle(order, random);

                var shuffled = new PropIndexAssigner.PropSortKey[order.Length];
                for (var i = 0; i < order.Length; i++)
                    shuffled[i] = keys[order[i]];

                var actual = PropIndexAssigner.Assign(shuffled);
                for (var i = 0; i < order.Length; i++)
                {
                    var identity = shuffled[i].SiblingPath;
                    Assert.That(actual[i], Is.EqualTo(byIdentity[identity]),
                        $"shuffle {shuffle}, identity {identity}");
                }
            }
        }

        [Test]
        public void Assign_QuantisesPositionToOneCentimetreAndYawToOneDegree()
        {
            var origin = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "Wardrobe", 0f, 0f, 0f, 0f);
            var withinPosition = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "Wardrobe", 0.004f, 0f, 0f, 0f);
            var outsidePosition = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "Wardrobe", 0.006f, 0f, 0f, 0f);
            var yawBase = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "Wardrobe", 0f, 0f, 0f, 10f);
            var withinYaw = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "Wardrobe", 0f, 0f, 0f, 10.4f);
            var outsideYaw = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "Wardrobe", 0f, 0f, 0f, 10.6f);

            Assert.That(PropIndexAssigner.Compare(origin, withinPosition), Is.Zero);
            Assert.That(PropIndexAssigner.Compare(origin, outsidePosition), Is.Not.Zero);
            Assert.That(PropIndexAssigner.Compare(yawBase, withinYaw), Is.Zero);
            Assert.That(PropIndexAssigner.Compare(yawBase, outsideYaw), Is.Not.Zero);
        }

        [Test]
        public void Assign_NormalisesYawAcrossTheZeroBoundary()
        {
            var nearZero = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "Wardrobe", 0f, 0f, 0f, 359.7f);
            var justNegative = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "Wardrobe", 0f, 0f, 0f, -0.3f);

            Assert.That(PropIndexAssigner.Compare(nearZero, justNegative), Is.Zero);
        }

        [Test]
        public void Compare_OrdersByRoomRolePrefabThenPose()
        {
            var roomZero = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "A", 0f, 0f, 0f, 0f);
            var roomOne = new PropIndexAssigner.PropSortKey(
                1, HousePropRole.Bathing, "0", 0f, 0f, 0f, 0f);
            var roleLater = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Counter, "A", 0f, 0f, 0f, 0f);
            var prefabLater = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "B", 0f, 0f, 0f, 0f);
            var poseLater = new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, "A", 1f, 0f, 0f, 0f);

            Assert.That(PropIndexAssigner.Compare(roomZero, roomOne), Is.LessThan(0));
            Assert.That(PropIndexAssigner.Compare(roomZero, roleLater), Is.LessThan(0));
            Assert.That(PropIndexAssigner.Compare(roomZero, prefabLater), Is.LessThan(0));
            Assert.That(PropIndexAssigner.Compare(roomZero, poseLater), Is.LessThan(0));
        }

        [Test]
        public void Assign_HandlesNullAndEmpty()
        {
            Assert.That(PropIndexAssigner.Assign(null), Is.Empty);
            Assert.That(PropIndexAssigner.Assign(Array.Empty<PropIndexAssigner.PropSortKey>()), Is.Empty);
        }

        private static PropIndexAssigner.PropSortKey[] BuildHouse(int rooms, int perRoom)
        {
            var keys = new PropIndexAssigner.PropSortKey[rooms * perRoom];
            for (var room = 0; room < rooms; room++)
            {
                for (var local = 0; local < perRoom; local++)
                {
                    var i = (room * perRoom) + local;
                    keys[i] = new PropIndexAssigner.PropSortKey(
                        room, HousePropRole.Storage, "Prefab" + (char)('A' + i), local, 0f, 0f, 0f,
                        "Prefab" + (char)('A' + i), "/" + local);
                }
            }

            return keys;
        }

        private static Dictionary<string, int> IndexByRoomPath(
            IReadOnlyList<PropIndexAssigner.PropSortKey> keys, int[] indices)
        {
            var byIdentity = new Dictionary<string, int>(keys.Count, StringComparer.Ordinal);
            for (var i = 0; i < keys.Count; i++)
                byIdentity[RoomPath(keys[i])] = indices[i];

            return byIdentity;
        }

        private static string RoomPath(in PropIndexAssigner.PropSortKey key) =>
            key.RoomIndex.ToString() + "/" + key.SiblingPath;

        private static PropIndexAssigner.PropSortKey Move(
            in PropIndexAssigner.PropSortKey key, float x) =>
            new(key.RoomIndex, key.Role, key.PrefabName, x, key.LocalY, key.LocalZ, key.LocalYaw,
                key.OriginalName, key.SiblingPath);

        private static void Shuffle(int[] order, Random random)
        {
            for (var i = 0; i < order.Length; i++)
                order[i] = i;

            for (var i = order.Length - 1; i > 0; i--)
            {
                var swap = random.Next(i + 1);
                (order[i], order[swap]) = (order[swap], order[i]);
            }
        }

        private static PropIndexAssigner.PropSortKey Key(string prefab, string name, string path)
        {
            return new PropIndexAssigner.PropSortKey(
                0, HousePropRole.Storage, prefab, 0f, 0f, 0f, 0f, name, path);
        }
    }
}
