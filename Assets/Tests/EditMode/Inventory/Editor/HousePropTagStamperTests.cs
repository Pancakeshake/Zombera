using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;
using Zombera.Inventory;
using Zombera.Props;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     GameObject-level checks for the editor stamper: exactly one tag per prop, room-local index blocks,
    ///     a re-dress of one room leaving the others byte-identical, and the extra-stamper seam Crafting uses.
    ///     The pure sort is covered by <see cref="PropIndexAssignerTests" /> and
    ///     <see cref="RoomOrderKeyTests" />.
    /// </summary>
    public sealed class HousePropTagStamperTests
    {
        private GameObject _house;

        [SetUp]
        public void SetUp()
        {
            HousePropTagStamper.ResetExtraStampers();
            _house = new GameObject("House");
        }

        [TearDown]
        public void TearDown()
        {
            HousePropTagStamper.ResetExtraStampers();
            if (_house != null)
                UnityEngine.Object.DestroyImmediate(_house);
        }

        [Test]
        public void Stamp_AddsOneTagPerProp_AndAssignsAStableRoomLocalIndex()
        {
            var wardrobe = Prop("Wardrobe_194x89x254_Brown", new Vector3(1f, 0f, 0f));
            var fridge = Prop("Refrigerator_093x093x185_White", new Vector3(0f, 0f, 0f));

            HousePropTagStamper.Stamp(_house, new List<HousePropTagStamper.PlacedPropInfo>
            {
                Info(wardrobe, RoomPropRole.Storage, "Wardrobe_194x89x254_Brown", 0),
                Info(fridge, RoomPropRole.Appliance, "Refrigerator_093x093x185_White", 1),
            });

            var wardrobeTag = wardrobe.GetComponent<HousePropTag>();
            var fridgeTag = fridge.GetComponent<HousePropTag>();
            Assert.That(wardrobeTag, Is.Not.Null);
            Assert.That(fridgeTag, Is.Not.Null);

            // Room 0, local 0 for the wardrobe; room 1, local 0 for the fridge — not house-wide 0 and 1.
            Assert.That(wardrobeTag.PropIndex, Is.EqualTo(0));
            Assert.That(fridgeTag.PropIndex, Is.EqualTo(1000));
            Assert.That(wardrobeTag.ContainerKind, Is.EqualTo("Wardrobe"));
            Assert.That(fridgeTag.ContainerKind, Is.EqualTo("Fridge"));
            Assert.That(wardrobeTag.RoomType, Is.EqualTo("Bedroom"));
            Assert.That(wardrobeTag.RoomIndex, Is.EqualTo(0));
            Assert.That(wardrobeTag.Role, Is.EqualTo(HousePropRole.Storage));
            Assert.That(fridgeTag.VolumeOverrideL, Is.Zero);
        }

        [Test]
        public void Stamp_RoomTwoLocalThree_UsesTheContainerIdHouseKey2003()
        {
            var props = new List<HousePropTagStamper.PlacedPropInfo>();
            GameObject last = null;
            for (var i = 0; i < 4; i++)
            {
                var prop = Prop("Wardrobe_194x89x254_Brown", new Vector3(i, 0f, 0f));
                props.Add(Info(prop, RoomPropRole.Storage, "Wardrobe_194x89x254_Brown", 2));
                last = prop;
            }

            HousePropTagStamper.Stamp(_house, props);

            var tag = last.GetComponent<HousePropTag>();
            Assert.That(tag.PropIndex, Is.EqualTo(2003));
            Assert.That(ContainerIds.House("house-key", tag.PropIndex),
                Is.EqualTo("house:house-key:2003"));
        }

        [Test]
        public void Stamp_ReDressingRoomTwo_LeavesRoomsZeroOneThreeByteIdentical()
        {
            var rooms = CreateStampRooms();
            var (tags, indices) = CaptureTags(rooms);

            var added = ReDressRoomTwo(rooms);
            HousePropTagStamper.Stamp(_house, CollectProps(rooms, added, "Bedroom"));

            AssertRoomsUnchanged(rooms, tags, indices, skipRoom: 2);
            AssertRoomBlock(rooms, 2, added);
        }

        private GameObject[][] CreateStampRooms()
        {
            var rooms = new GameObject[4][];
            var props = new List<HousePropTagStamper.PlacedPropInfo>(12);
            for (var r = 0; r < rooms.Length; r++)
            {
                rooms[r] = new GameObject[3];
                for (var l = 0; l < rooms[r].Length; l++)
                {
                    var prop = Prop("Prefab_" + r + "_" + l, new Vector3(l, 0f, r));
                    rooms[r][l] = prop;
                    props.Add(Info(prop, RoomPropRole.Storage, prop.name, r));
                }
            }

            HousePropTagStamper.Stamp(_house, props);
            return rooms;
        }

        private static (HousePropTag[][] Tags, int[][] Indices) CaptureTags(GameObject[][] rooms)
        {
            var tags = new HousePropTag[rooms.Length][];
            var indices = new int[rooms.Length][];
            for (var r = 0; r < rooms.Length; r++)
            {
                tags[r] = new HousePropTag[rooms[r].Length];
                indices[r] = new int[rooms[r].Length];
                for (var l = 0; l < rooms[r].Length; l++)
                {
                    tags[r][l] = rooms[r][l].GetComponent<HousePropTag>();
                    indices[r][l] = tags[r][l].PropIndex;
                }
            }

            return (tags, indices);
        }

        private GameObject ReDressRoomTwo(GameObject[][] rooms)
        {
            UnityEngine.Object.DestroyImmediate(rooms[2][1]);
            rooms[2][1] = null;
            rooms[2][0].transform.localPosition += new Vector3(5f, 0f, 0f);
            return Prop("Wardrobe_New", new Vector3(0f, 0f, 2f));
        }

        private static List<HousePropTagStamper.PlacedPropInfo> CollectProps(
            GameObject[][] rooms, GameObject extra, string roomType)
        {
            var props = new List<HousePropTagStamper.PlacedPropInfo>(12);
            for (var r = 0; r < rooms.Length; r++)
            {
                for (var l = 0; l < rooms[r].Length; l++)
                {
                    var instance = rooms[r][l];
                    if (instance == null)
                        continue;

                    props.Add(new HousePropTagStamper.PlacedPropInfo(
                        instance, r, roomType, RoomPropRole.Storage, instance.name));
                }
            }

            props.Add(new HousePropTagStamper.PlacedPropInfo(
                extra, 2, roomType, RoomPropRole.Storage, extra.name));
            return props;
        }

        private static void AssertRoomsUnchanged(
            GameObject[][] rooms, HousePropTag[][] tags, int[][] indices, int skipRoom)
        {
            for (var r = 0; r < rooms.Length; r++)
            {
                if (r == skipRoom)
                    continue;

                for (var l = 0; l < rooms[r].Length; l++)
                {
                    var tag = rooms[r][l].GetComponent<HousePropTag>();
                    Assert.That(tag, Is.SameAs(tags[r][l]), $"room {r} prop {l} tag was replaced");
                    Assert.That(tag.PropIndex, Is.EqualTo(indices[r][l]),
                        $"room {r} prop {l} index moved");
                }
            }
        }

        private static void AssertRoomBlock(GameObject[][] rooms, int room, GameObject extra)
        {
            for (var l = 0; l < rooms[room].Length; l++)
            {
                var instance = rooms[room][l];
                if (instance == null)
                    continue;

                Assert.That(instance.GetComponent<HousePropTag>().PropIndex / 1000,
                    Is.EqualTo(room), $"room {room} prop {l} left its block");
            }

            var addedIndex = extra.GetComponent<HousePropTag>().PropIndex;
            Assert.That(addedIndex, Is.GreaterThanOrEqualTo(room * 1000));
            Assert.That(addedIndex, Is.LessThan((room * 1000) + 4));
        }

        [Test]
        public void StampRoom_OnlyWritesTheGivenRoom_AndIsIdempotent()
        {
            var (session, folders) = CreateSession("Bedroom", "Kitchen", "Bathroom", "LivingRoom");
            var roomProps = CreateRoomProps(folders, perRoom: 2);

            HousePropTagStamper.StampRoom(session, Array.Empty<RoomPropModule>(), 2);

            for (var r = 0; r < folders.Length; r++)
            {
                for (var l = 0; l < roomProps[r].Length; l++)
                {
                    var tag = roomProps[r][l].GetComponent<HousePropTag>();
                    if (r == 2)
                    {
                        Assert.That(tag, Is.Not.Null, $"room 2 prop {l} was not stamped");
                        Assert.That(tag.PropIndex / PropIndexAssigner.RoomStride,
                            Is.EqualTo(tag.RoomIndex));
                    }
                    else
                    {
                        Assert.That(tag, Is.Null, $"room {r} was stamped by StampRoom(2)");
                    }
                }
            }

            var before = roomProps[2][0].GetComponent<HousePropTag>().PropIndex;
            HousePropTagStamper.StampRoom(session, Array.Empty<RoomPropModule>(), 2);

            Assert.That(roomProps[2][0].GetComponents<HousePropTag>().Length, Is.EqualTo(1));
            Assert.That(roomProps[2][0].GetComponent<HousePropTag>().PropIndex, Is.EqualTo(before));

            // A prop added to room 2 gets the next local index inside 2000..2003, and no other room moves.
            var added = Prop("Wardrobe_New", new Vector3(0f, 0f, 4f), folders[2]);
            HousePropTagStamper.StampRoom(session, Array.Empty<RoomPropModule>(), 2);

            Assert.That(added.GetComponent<HousePropTag>(), Is.Not.Null);
            var addedTag = added.GetComponent<HousePropTag>();
            Assert.That(addedTag.PropIndex / PropIndexAssigner.RoomStride,
                Is.EqualTo(addedTag.RoomIndex));
            Assert.That(addedTag.PropIndex, Is.GreaterThanOrEqualTo(addedTag.RoomIndex * 1000));
            Assert.That(addedTag.PropIndex, Is.LessThan((addedTag.RoomIndex * 1000) + 4));
            Assert.That(roomProps[0][0].GetComponent<HousePropTag>(), Is.Null);
            Assert.That(roomProps[1][0].GetComponent<HousePropTag>(), Is.Null);
            Assert.That(roomProps[3][0].GetComponent<HousePropTag>(), Is.Null);
        }

        [Test]
        public void StampHouse_StampsEachRoomInItsOwnBlock_AndIsIdempotent()
        {
            var (session, folders) = CreateSession("Bedroom", "Kitchen", "Bathroom", "LivingRoom");
            var roomProps = CreateRoomProps(folders, perRoom: 2);

            HousePropTagStamper.StampHouse(session, Array.Empty<RoomPropModule>());

            var before = new int[4][];
            var roomIndices = new HashSet<int>();
            for (var r = 0; r < folders.Length; r++)
            {
                before[r] = new int[roomProps[r].Length];
                for (var l = 0; l < roomProps[r].Length; l++)
                {
                    var tag = roomProps[r][l].GetComponent<HousePropTag>();
                    before[r][l] = tag.PropIndex;
                    roomIndices.Add(tag.RoomIndex);
                    Assert.That(tag.PropIndex / PropIndexAssigner.RoomStride,
                        Is.EqualTo(tag.RoomIndex), $"room {r} prop {l}");
                }
            }

            Assert.That(roomIndices.Count, Is.EqualTo(folders.Length),
                "each room must get its own block");

            HousePropTagStamper.StampHouse(session, Array.Empty<RoomPropModule>());

            for (var r = 0; r < folders.Length; r++)
            {
                for (var l = 0; l < roomProps[r].Length; l++)
                {
                    Assert.That(roomProps[r][l].GetComponents<HousePropTag>().Length, Is.EqualTo(1));
                    Assert.That(roomProps[r][l].GetComponent<HousePropTag>().PropIndex,
                        Is.EqualTo(before[r][l]), $"room {r} prop {l}");
                }
            }
        }

        [Test]
        public void Stamp_FailsClearlyWhenOneRoomExceeds999Props()
        {
            var wardrobe = Prop("Wardrobe_194x89x254_Brown", Vector3.zero);
            var props = new List<HousePropTagStamper.PlacedPropInfo>(1000);
            for (var i = 0; i < 1000; i++)
                props.Add(Info(wardrobe, RoomPropRole.Storage, "Wardrobe_194x89x254_Brown", 0));

            var error = Assert.Throws<InvalidOperationException>(
                () => HousePropTagStamper.Stamp(_house, props));

            Assert.That(error.Message, Does.Contain("999"));
            Assert.That(error.Message, Does.Contain("room 0"));
        }

        [Test]
        public void Stamp_FailsClearlyOnANegativeRoomIndex()
        {
            var wardrobe = Prop("Wardrobe_194x89x254_Brown", Vector3.zero);
            var props = new List<HousePropTagStamper.PlacedPropInfo>
            {
                Info(wardrobe, RoomPropRole.Storage, "Wardrobe_194x89x254_Brown", -1),
            };

            var error = Assert.Throws<ArgumentOutOfRangeException>(
                () => HousePropTagStamper.Stamp(_house, props));

            Assert.That(error.Message, Does.Contain("0 or greater"));
        }

        [Test]
        public void Stamp_ReusesTheExistingTag_AndIsIdempotent()
        {
            var wardrobe = Prop("Wardrobe_194x89x254_Brown", new Vector3(1f, 0f, 0f));
            var props = new List<HousePropTagStamper.PlacedPropInfo>
            {
                Info(wardrobe, RoomPropRole.Storage, "Wardrobe_194x89x254_Brown", 0),
            };

            HousePropTagStamper.Stamp(_house, props);
            var first = wardrobe.GetComponent<HousePropTag>();
            var firstIndex = first.PropIndex;

            HousePropTagStamper.Stamp(_house, props);
            var tags = wardrobe.GetComponents<HousePropTag>();

            Assert.That(tags.Length, Is.EqualTo(1), "re-stamp added a second component");
            Assert.That(tags[0], Is.SameAs(first), "re-stamp replaced the component");
            Assert.That(tags[0].PropIndex, Is.EqualTo(firstIndex));
            Assert.That(tags[0].ContainerKind, Is.EqualTo("Wardrobe"));
            Assert.That(tags[0].Role, Is.EqualTo(HousePropRole.Storage));
        }

        [Test]
        public void Stamp_UsesHouseLocalPose_SoMovingTheHouseDoesNotReorder()
        {
            var wardrobe = Prop("Wardrobe_194x89x254_Brown", new Vector3(1f, 0f, 0f));
            var dresser = Prop("Dresser_157x059x106_White", new Vector3(0f, 0f, 0f));
            var props = new List<HousePropTagStamper.PlacedPropInfo>
            {
                Info(wardrobe, RoomPropRole.Storage, "Wardrobe_194x89x254_Brown", 0),
                Info(dresser, RoomPropRole.Storage, "Dresser_157x059x106_White", 1),
            };

            HousePropTagStamper.Stamp(_house, props);
            var before = wardrobe.GetComponent<HousePropTag>().PropIndex;

            _house.transform.SetPositionAndRotation(new Vector3(50f, 3f, -20f), Quaternion.Euler(0f, 47f, 0f));
            HousePropTagStamper.Stamp(_house, props);

            Assert.That(wardrobe.GetComponent<HousePropTag>().PropIndex, Is.EqualTo(before));
        }

        [Test]
        public void RegisterExtraStamper_RunsOncePerProp_AndIgnoresADuplicateDelegate()
        {
            var wardrobe = Prop("Wardrobe_194x89x254_Brown", new Vector3(1f, 0f, 0f));
            var fridge = Prop("Refrigerator_093x093x185_White", new Vector3(0f, 0f, 0f));
            var calls = 0;
            Action<GameObject, HousePropTag> extra = (gameObject, tag) =>
            {
                Assert.That(gameObject, Is.Not.Null);
                Assert.That(tag, Is.Not.Null);
                calls++;
            };

            HousePropTagStamper.RegisterExtraStamper(extra);
            HousePropTagStamper.RegisterExtraStamper(extra);
            HousePropTagStamper.Stamp(_house, new List<HousePropTagStamper.PlacedPropInfo>
            {
                Info(wardrobe, RoomPropRole.Storage, "Wardrobe_194x89x254_Brown", 0),
                Info(fridge, RoomPropRole.Appliance, "Refrigerator_093x093x185_White", 1),
            });

            Assert.That(calls, Is.EqualTo(2));
        }

        [Test]
        public void Stamp_SkipsNullInstances_AndDoesNothingForAnEmptyHouse()
        {
            var wardrobe = Prop("Wardrobe_194x89x254_Brown", Vector3.zero);
            var props = new List<HousePropTagStamper.PlacedPropInfo>
            {
                new(null, 0, "Bedroom", RoomPropRole.Storage, "Missing"),
                Info(wardrobe, RoomPropRole.Storage, "Wardrobe_194x89x254_Brown", 0),
            };

            Assert.DoesNotThrow(() => HousePropTagStamper.Stamp(_house, props));
            Assert.That(wardrobe.GetComponent<HousePropTag>().PropIndex, Is.EqualTo(0));

            Assert.DoesNotThrow(() => HousePropTagStamper.Stamp(null, props));
            Assert.DoesNotThrow(() => HousePropTagStamper.Stamp(_house, null));
            Assert.DoesNotThrow(() => HousePropTagStamper.Stamp(
                _house, new List<HousePropTagStamper.PlacedPropInfo>()));
        }

        private GameObject Prop(string name, Vector3 localPosition, Transform parent = null)
        {
            var prop = new GameObject(name);
            prop.transform.SetParent(parent != null ? parent : _house.transform, false);
            prop.transform.localPosition = localPosition;
            return prop;
        }

        private (RoomPropPlacementTool.Session Session, Transform[] Folders) CreateSession(
            params string[] roomNames)
        {
            var session = new RoomPropPlacementTool.Session { Root = _house };
            var layoutRoot = RoomObjectHierarchy.EnsureRoot(_house.transform);
            var folders = new Transform[roomNames.Length];
            for (var r = 0; r < roomNames.Length; r++)
            {
                session.Rooms.Add(new RoomScan.RoomCandidate { RoomName = roomNames[r], Volume = null });

                var typeFolder = new GameObject(roomNames[r]);
                typeFolder.transform.SetParent(layoutRoot, false);
                var folder = new GameObject(
                    RoomObjectHierarchy.RoomFolderName(roomNames[r], 0, Vector3.zero));
                folder.transform.SetParent(typeFolder.transform, false);
                folders[r] = folder.transform;
            }

            return (session, folders);
        }

        private static GameObject[][] CreateRoomProps(Transform[] folders, int perRoom)
        {
            var roomProps = new GameObject[folders.Length][];
            for (var r = 0; r < folders.Length; r++)
            {
                roomProps[r] = new GameObject[perRoom];
                for (var l = 0; l < perRoom; l++)
                {
                    var prop = new GameObject("Prefab_" + r + "_" + l);
                    prop.transform.SetParent(folders[r], false);
                    prop.transform.localPosition = new Vector3(l, 0f, 0f);
                    roomProps[r][l] = prop;
                }
            }

            return roomProps;
        }

        private static HousePropTagStamper.PlacedPropInfo Info(
            GameObject instance, RoomPropRole role, string prefabName, int roomIndex)
        {
            return new HousePropTagStamper.PlacedPropInfo(
                instance, roomIndex, "Bedroom", role, prefabName);
        }
    }
}
