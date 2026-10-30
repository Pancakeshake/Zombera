using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Props;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     The room-order contract: a room's index is derived from the floor plan, never from the order
    ///     <c>RoomVolume</c> components happen to be enumerated in.
    /// </summary>
    public sealed class RoomOrderKeyTests
    {
        private const int ShuffleCount = 200;
        private const int ShuffleSeed = 246813579;

        private readonly struct PropDef
        {
            public readonly string RoomTie;
            public readonly string Name;
            public readonly float X;

            public PropDef(string roomTie, string name, float x)
            {
                RoomTie = roomTie;
                Name = name;
                X = x;
            }
        }

        [Test]
        public void CellIndex_MapsCellBoundariesToTheirOwnCell()
        {
            Assert.That(RoomOrderKey.CellIndex(0f, 3f), Is.EqualTo(0));
            Assert.That(RoomOrderKey.CellIndex(4.5f, 3f), Is.EqualTo(2));
            Assert.That(RoomOrderKey.CellIndex(7.5f, 3f), Is.EqualTo(3));
            Assert.That(RoomOrderKey.CellIndex(-1.5f, 3f), Is.EqualTo(0));
            Assert.That(RoomOrderKey.CellIndex(-4.5f, 3f), Is.EqualTo(-1));
            Assert.That(RoomOrderKey.CellIndex(1f, 0f), Is.EqualTo(0));
        }

        [Test]
        public void Assign_OrdersByStoreyThenMinCellXThenMinCellZThenTypeThenTieBreak()
        {
            var storeyZero = new RoomOrderKey(0, 0, 0, "Bedroom", "a");
            var nextStorey = new RoomOrderKey(1, -9, -9, "Bathroom", "a");
            var furtherX = new RoomOrderKey(0, 3, 0, "Bedroom", "a");
            var furtherZ = new RoomOrderKey(0, 0, 3, "Bedroom", "a");
            var typeLater = new RoomOrderKey(0, 0, 0, "Kitchen", "a");

            Assert.That(RoomOrderKey.Compare(storeyZero, nextStorey), Is.LessThan(0));
            Assert.That(RoomOrderKey.Compare(storeyZero, furtherX), Is.LessThan(0));
            Assert.That(RoomOrderKey.Compare(storeyZero, furtherZ), Is.LessThan(0));
            Assert.That(RoomOrderKey.Compare(storeyZero, typeLater), Is.LessThan(0));
        }

        [Test]
        public void Assign_ShuffledRoomsAndProps_KeepEveryRoomIndexAndPropIndex()
        {
            var rooms = BuildRooms();
            var props = BuildProps(rooms);
            var expectedRooms = RoomOrderKey.Assign(rooms);
            var expectedProps = AssignProps(props, expectedRooms, rooms);

            var expectedByProp = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < props.Length; i++)
                expectedByProp[Identity(props[i])] = expectedProps[i];

            var random = new Random(ShuffleSeed);
            var roomOrder = new int[rooms.Length];
            var propOrder = new int[props.Length];

            for (var shuffle = 0; shuffle < ShuffleCount; shuffle++)
            {
                Shuffle(roomOrder, random);
                var shuffledRooms = new RoomOrderKey[rooms.Length];
                var indicesByTie = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < roomOrder.Length; i++)
                    shuffledRooms[i] = rooms[roomOrder[i]];

                var shuffledRoomIndices = RoomOrderKey.Assign(shuffledRooms);
                for (var i = 0; i < shuffledRooms.Length; i++)
                    indicesByTie[shuffledRooms[i].TieBreak] = shuffledRoomIndices[i];

                Shuffle(propOrder, random);
                var shuffledProps = new PropDef[props.Length];
                for (var i = 0; i < propOrder.Length; i++)
                    shuffledProps[i] = props[propOrder[i]];

                var actual = AssignProps(shuffledProps, shuffledRoomIndices, shuffledRooms);
                for (var i = 0; i < shuffledProps.Length; i++)
                {
                    var identity = Identity(shuffledProps[i]);
                    Assert.That(actual[i], Is.EqualTo(expectedByProp[identity]),
                        $"shuffle {shuffle}, prop {identity}");
                    Assert.That(actual[i] / PropIndexAssigner.RoomStride,
                        Is.EqualTo(indicesByTie[shuffledProps[i].RoomTie]),
                        $"shuffle {shuffle}, room block {identity}");
                }
            }
        }

        [Test]
        public void Assign_TwoRoomsWithIdenticalGeometricFields_UseTheDocumentedTieBreak()
        {
            var later = new RoomOrderKey(0, 0, 0, "Bathroom", "/1");
            var earlier = new RoomOrderKey(0, 0, 0, "Bathroom", "/0");

            var laterFirst = RoomOrderKey.Assign(new[] { later, earlier });
            var earlierFirst = RoomOrderKey.Assign(new[] { earlier, later });

            // The tie-break is ordinal, so "/0" is room 0 and "/1" is room 1 whichever order arrived.
            Assert.That(laterFirst[0], Is.EqualTo(1));
            Assert.That(laterFirst[1], Is.EqualTo(0));
            Assert.That(earlierFirst[0], Is.EqualTo(0));
            Assert.That(earlierFirst[1], Is.EqualTo(1));
        }

        [Test]
        public void Assign_FullyIdenticalKeys_AreIndistinguishableAndStable()
        {
            var first = new RoomOrderKey(0, 0, 0, "Bathroom", "/same");
            var second = new RoomOrderKey(0, 0, 0, "Bathroom", "/same");

            Assert.That(RoomOrderKey.Compare(first, second), Is.Zero);
            Assert.That(RoomOrderKey.Assign(new[] { first, second }), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(RoomOrderKey.Assign(new[] { second, first }), Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void Assign_HandlesNullAndEmpty()
        {
            Assert.That(RoomOrderKey.Assign(null), Is.Empty);
            Assert.That(RoomOrderKey.Assign(Array.Empty<RoomOrderKey>()), Is.Empty);
        }

        private static RoomOrderKey[] BuildRooms() => new[]
        {
            new RoomOrderKey(0, 0, 0, "Kitchen", "kitchen"),
            new RoomOrderKey(0, 0, 0, "Bathroom", "bathroom"),
            new RoomOrderKey(0, 3, 0, "Bedroom", "bedroom"),
            new RoomOrderKey(0, 0, 6, "LivingRoom", "living"),
            new RoomOrderKey(1, 0, 0, "Bedroom", "bedroom-up"),
            new RoomOrderKey(1, 3, 0, "Office", "office"),
        };

        private static PropDef[] BuildProps(RoomOrderKey[] rooms)
        {
            var names = new[] { "Wardrobe", "Bed", "Shelf", "Lamp" };
            var props = new PropDef[rooms.Length * names.Length];
            var index = 0;
            for (var r = 0; r < rooms.Length; r++)
                for (var p = 0; p < names.Length; p++)
                    props[index++] = new PropDef(rooms[r].TieBreak, names[p], p * 0.5f);

            return props;
        }

        private static int[] AssignProps(
            PropDef[] props, int[] roomIndices, RoomOrderKey[] rooms)
        {
            var indexByTie = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < rooms.Length; i++)
                indexByTie[rooms[i].TieBreak] = roomIndices[i];

            var keys = new PropIndexAssigner.PropSortKey[props.Length];
            for (var i = 0; i < props.Length; i++)
            {
                var prop = props[i];
                keys[i] = new PropIndexAssigner.PropSortKey(
                    indexByTie[prop.RoomTie], HousePropRole.Storage, prop.Name,
                    prop.X, 0f, 0f, 0f, prop.Name, "/" + prop.Name);
            }

            return PropIndexAssigner.Assign(keys);
        }

        private static string Identity(in PropDef prop) => prop.RoomTie + "/" + prop.Name;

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
    }
}
