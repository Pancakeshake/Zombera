using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;
using Zombera.Inventory;
using Zombera.Props;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     The whole-house pass: furniture the generator's layout paths instantiate without going through
    ///     <c>RoomPropPlacementTool.Place</c> is stamped, existing tags from a saved layout prefab are
    ///     re-stamped with this house's indices, and the result does not depend on RoomVolume order.
    /// </summary>
    public sealed class HousePropTagStamperWholeHouseTests
    {
        private static readonly RoomPropModule[] _testModules =
        {
            new("Wardrobe_Test", RoomPropRole.Storage, 1f, 1f, 0f, 0f, true),
            new("Bed_Test", RoomPropRole.Sleeping, 2f, 1f, 0f, 0f, true),
            new("Shelf_Test", RoomPropRole.Casegood, 1f, 0.5f, 0f, 0f, true),
        };

        private sealed class HouseRoom
        {
            public string Type;
            public int Floor;
            public Vector3 Min;
            public Vector3 Max;
            public RoomVolume Volume;
            public Transform Folder;
        }

        private GameObject _house;
        private GameObject _roomsRoot;

        [SetUp]
        public void SetUp()
        {
            HousePropTagStamper.ResetExtraStampers();
            _house = new GameObject("House");
            _roomsRoot = null;
        }

        [TearDown]
        public void TearDown()
        {
            HousePropTagStamper.ResetExtraStampers();
            if (_house != null)
                UnityEngine.Object.DestroyImmediate(_house);
        }

        [Test]
        public void StampWholeHouse_ReStampsSavedLayoutPrefabTagsWithHouseIndices()
        {
            var room = AddRoom("Bathroom", 0, 0, 0, 1, 1);
            var layout = new GameObject("BathroomLayout_L0");
            layout.transform.SetParent(room.Folder, false);
            layout.AddComponent<RoomLayoutSet>();

            var wardrobe = Prop("Wardrobe_194x89x254_Brown", Vector3.zero, layout.transform);
            var dresser = Prop("Dresser_157x059x106_White", new Vector3(1f, 0f, 0f), layout.transform);
            ConfigureBogus(wardrobe);
            ConfigureBogus(dresser);

            HousePropTagStamper.StampWholeHouse(_house, Array.Empty<RoomPropModule>());

            Assert.That(layout.GetComponent<HousePropTag>(), Is.Null,
                "the layout prefab instance itself is a container, not a prop");

            foreach (var prop in new[] { wardrobe, dresser })
            {
                var tag = prop.GetComponent<HousePropTag>();
                Assert.That(tag, Is.Not.Null, $"{prop.name} was not stamped");
                Assert.That(prop.GetComponents<HousePropTag>().Length, Is.EqualTo(1));
                Assert.That(tag.RoomIndex, Is.EqualTo(0), $"{prop.name} room");
                Assert.That(tag.PropIndex / PropIndexAssigner.RoomStride, Is.EqualTo(0));
                Assert.That(tag.PropIndex, Is.Not.EqualTo(999), $"{prop.name} kept the prefab index");
                Assert.That(tag.RoomType, Is.EqualTo("Bathroom"));
                Assert.That(tag.Role, Is.EqualTo(HousePropRole.Storage));
            }

            Assert.That(wardrobe.GetComponent<HousePropTag>().PropIndex,
                Is.Not.EqualTo(dresser.GetComponent<HousePropTag>().PropIndex));
        }

        [Test]
        public void StampWholeHouse_StripsThePackedFixtureSuffixForRoleAndKind()
        {
            var room = AddRoom("Bathroom", 0, 0, 0, 1, 1);
            var packed = Prop(
                "Wardrobe_194x89x254_Brown_Bathroom_L0", new Vector3(0.5f, 0f, 0.5f), room.Folder);

            var modules = new[]
            {
                new RoomPropModule(
                    "Wardrobe_194x89x254_Brown", RoomPropRole.Storage, 1f, 1f, 0f, 0f, true),
            };
            HousePropTagStamper.StampWholeHouse(_house, modules);

            var tag = packed.GetComponent<HousePropTag>();
            Assert.That(tag, Is.Not.Null);
            Assert.That(tag.Role, Is.EqualTo(HousePropRole.Storage));
            Assert.That(tag.ContainerKind, Is.EqualTo("Wardrobe"));
            Assert.That(tag.RoomType, Is.EqualTo("Bathroom"));
        }

        [Test]
        public void StampHouseAndStampWholeHouse_HandleALayoutSetContainerTheSameWay()
        {
            var room = AddRoom("Bathroom", 0, 0, 0, 1, 1);
            var layout = new GameObject("BathroomLayout_L0");
            layout.transform.SetParent(room.Folder, false);
            layout.AddComponent<RoomLayoutSet>();

            var wardrobe = Prop("Wardrobe_Test", Vector3.zero, layout.transform);
            var bed = Prop("Bed_Test", new Vector3(1f, 0f, 0f), layout.transform);
            var props = new List<GameObject> { wardrobe, bed };

            HousePropTagStamper.StampHouse(
                SessionOf(new List<HouseRoom> { room }), _testModules);
            Assert.That(layout.GetComponent<HousePropTag>(), Is.Null,
                "StampHouse stamped the layout container");
            var fromHouse = Capture(props);

            DestroyTags();
            HousePropTagStamper.StampWholeHouse(_house, _testModules);
            Assert.That(layout.GetComponent<HousePropTag>(), Is.Null,
                "StampWholeHouse stamped the layout container");
            var fromWholeHouse = Capture(props);

            AssertSameIndices(fromHouse, fromWholeHouse);
        }

        [Test]
        public void StampHouseAndStampWholeHouse_ProduceTheSameIndices()
        {
            var rooms = new List<HouseRoom>
            {
                AddRoom("Bathroom", 0, 0, 0, 1, 1),
                AddRoom("Bedroom", 0, 2, 0, 2, 1),
                AddRoom("Kitchen", 1, 0, 0, 1, 2),
                AddRoom("LivingRoom", 0, 0, 2, 2, 2),
            };

            var session = SessionOf(rooms);
            var props = AddPropsToRooms(rooms);

            HousePropTagStamper.StampHouse(session, _testModules);
            var fromHouse = Capture(props);

            DestroyTags();
            HousePropTagStamper.StampWholeHouse(_house, _testModules);
            var fromWholeHouse = Capture(props);

            AssertSameIndices(fromHouse, fromWholeHouse);
        }

        [Test]
        public void StampWholeHouse_IsIndependentOfRoomVolumeOrder()
        {
            var rooms = new List<HouseRoom>
            {
                AddRoom("Bathroom", 0, 0, 0, 1, 1),
                AddRoom("Bedroom", 0, 3, 0, 2, 1),
                AddRoom("Kitchen", 0, 0, 3, 1, 2),
                AddRoom("LivingRoom", 1, 0, 0, 2, 2),
            };

            var props = AddPropsToRooms(rooms);
            HousePropTagStamper.StampWholeHouse(_house, _testModules);
            var expected = Capture(props);

            var random = new System.Random(424242);
            for (var shuffle = 0; shuffle < 200; shuffle++)
            {
                DestroyTags();
                ShuffleRoomLabels(random);
                HousePropTagStamper.StampWholeHouse(_house, _testModules);
                AssertSameIndices(expected, Capture(props), $"shuffle {shuffle}");
            }
        }

        [Test]
        public void StampWholeHouse_AssignsStackedRoomsByFloor()
        {
            var bathroom = AddRoom("Bathroom", 0, 0, 0, 1, 1);
            var bedroom = AddRoom("Bedroom", 1, 0, 0, 1, 1);
            var bathroomProps = PropsInRoom(bathroom);
            var bedroomProps = PropsInRoom(bedroom);

            var random = new System.Random(90210);
            for (var shuffle = 0; shuffle < 50; shuffle++)
            {
                DestroyTags();
                ShuffleRoomLabels(random);
                HousePropTagStamper.StampWholeHouse(_house, _testModules);
                AssertRoomType(bathroomProps, "Bathroom", shuffle);
                AssertRoomType(bedroomProps, "Bedroom", shuffle);
            }
        }

        private HouseRoom AddRoom(
            string type, int floor, int cellX, int cellZ, int cellsX, int cellsZ)
        {
            if (_roomsRoot == null)
            {
                _roomsRoot = new GameObject("RoomLabels");
                _roomsRoot.transform.SetParent(_house.transform, false);
            }

            var label = new GameObject(type + "_L" + floor);
            label.transform.SetParent(_roomsRoot.transform, false);

            var min = new Vector3((cellX * 3f) - 1.5f, floor * 3f, (cellZ * 3f) - 1.5f);
            var max = min + new Vector3(cellsX * 3f, 0f, cellsZ * 3f);

            var volume = label.AddComponent<RoomVolume>();
            volume.roomName = type;
            volume.floorIndex = floor;
            volume.boundsMin = min;
            volume.boundsMax = max;

            var folder = RoomObjectHierarchy.EnsureRoomFolder(
                _house.transform, type, floor, (min + max) * 0.5f);

            return new HouseRoom
            {
                Type = type, Floor = floor, Min = min, Max = max, Volume = volume, Folder = folder,
            };
        }

        private RoomPropPlacementTool.Session SessionOf(List<HouseRoom> rooms)
        {
            var session = new RoomPropPlacementTool.Session { Root = _house };
            for (var i = 0; i < rooms.Count; i++)
            {
                var room = rooms[i];
                session.Rooms.Add(new RoomScan.RoomCandidate
                {
                    Volume = room.Volume,
                    RoomName = room.Type,
                    Interior = Rect.MinMaxRect(room.Min.x, room.Min.z, room.Max.x, room.Max.z),
                    FloorY = room.Min.y,
                });
            }

            return session;
        }

        private List<GameObject> AddPropsToRooms(List<HouseRoom> rooms)
        {
            var props = new List<GameObject>(rooms.Count * _testModules.Length);
            for (var r = 0; r < rooms.Count; r++)
                props.AddRange(PropsInRoom(rooms[r]));

            return props;
        }

        private List<GameObject> PropsInRoom(HouseRoom room)
        {
            var props = new List<GameObject>(_testModules.Length);
            for (var m = 0; m < _testModules.Length; m++)
            {
                props.Add(Prop(
                    _testModules[m].Prefab,
                    new Vector3(0.5f + (m * 0.4f), 0f, 0.5f),
                    room.Folder));
            }

            return props;
        }

        private static void AssertRoomType(List<GameObject> props, string roomType, int shuffle)
        {
            for (var i = 0; i < props.Count; i++)
            {
                var tag = props[i].GetComponent<HousePropTag>();
                Assert.That(tag, Is.Not.Null,
                    $"shuffle {shuffle} {props[i].name} was not stamped");
                Assert.That(tag.RoomType, Is.EqualTo(roomType),
                    $"shuffle {shuffle} {props[i].name} roomType");
            }
        }

        private static Dictionary<GameObject, (int Room, int Prop, string Type)> Capture(
            List<GameObject> props)
        {
            var captured = new Dictionary<GameObject, (int Room, int Prop, string Type)>(props.Count);
            for (var i = 0; i < props.Count; i++)
            {
                var tag = props[i].GetComponent<HousePropTag>();
                Assert.That(tag, Is.Not.Null, props[i].name + " was not stamped");
                captured[props[i]] = (tag.RoomIndex, tag.PropIndex, tag.RoomType);
            }

            return captured;
        }

        private static void AssertSameIndices(
            Dictionary<GameObject, (int Room, int Prop, string Type)> expected,
            Dictionary<GameObject, (int Room, int Prop, string Type)> actual,
            string context = null)
        {
            foreach (var pair in expected)
            {
                Assert.That(actual.TryGetValue(pair.Key, out var got), Is.True,
                    $"{context} {pair.Key.name} missing");
                Assert.That(got.Room, Is.EqualTo(pair.Value.Room),
                    $"{context} {pair.Key.name} roomIndex");
                Assert.That(got.Prop, Is.EqualTo(pair.Value.Prop),
                    $"{context} {pair.Key.name} propIndex");
                Assert.That(got.Type, Is.EqualTo(pair.Value.Type),
                    $"{context} {pair.Key.name} roomType");
            }
        }

        private void DestroyTags()
        {
            var tags = _house.GetComponentsInChildren<HousePropTag>(true);
            for (var i = 0; i < tags.Length; i++)
                UnityEngine.Object.DestroyImmediate(tags[i]);
        }

        private void ShuffleRoomLabels(System.Random random)
        {
            var labels = new List<Transform>(_roomsRoot.transform.childCount);
            for (var i = 0; i < _roomsRoot.transform.childCount; i++)
                labels.Add(_roomsRoot.transform.GetChild(i));

            for (var i = labels.Count - 1; i > 0; i--)
            {
                var swap = random.Next(i + 1);
                (labels[i], labels[swap]) = (labels[swap], labels[i]);
            }

            for (var i = 0; i < labels.Count; i++)
                labels[i].SetSiblingIndex(i);
        }

        private static void ConfigureBogus(GameObject prop)
        {
            var tag = prop.AddComponent<HousePropTag>();
            tag.Configure(999, 7, "Nowhere", HousePropRole.Storage, "Wardrobe", 0f);
        }

        private GameObject Prop(string name, Vector3 localPosition, Transform parent = null)
        {
            var prop = new GameObject(name);
            prop.transform.SetParent(parent != null ? parent : _house.transform, false);
            prop.transform.localPosition = localPosition;
            return prop;
        }
    }
}
