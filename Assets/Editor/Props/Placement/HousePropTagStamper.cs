#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Inventory;
using Zombera.Props;

namespace Zombera.Editor
{
    /// <summary>
    ///     Stamps one <see cref="HousePropTag" /> per prop and assigns the room-local
    ///     <c>propIndex</c> (<c>roomIndex * 1000 + localIndex</c>). The room index is GEOMETRIC — see
    ///     <see cref="RoomOrderKey" /> — never the position of a room in a dictionary walk.
    /// </summary>
    public static partial class HousePropTagStamper
    {
        private const float RoomOrderCellSize = RoomPropPlacementTool.DefaultCellSize;
        private const string InteriorPropsName = "InteriorProps";
        private const float RoomContainmentBand = 0.75f;

        private static readonly List<Action<GameObject, HousePropTag>> _extraStampers = new(4);

        /// <summary>One placed prop with the room metadata the tag needs.</summary>
        public readonly struct PlacedPropInfo
        {
            public readonly GameObject Instance;
            public readonly int RoomIndex;
            public readonly string RoomType;
            public readonly RoomPropRole Role;
            public readonly string PrefabName;

            public PlacedPropInfo(
                GameObject instance, int roomIndex, string roomType, RoomPropRole role, string prefabName)
            {
                Instance = instance;
                RoomIndex = roomIndex;
                RoomType = roomType;
                Role = role;
                PrefabName = prefabName;
            }
        }

        public static void RegisterExtraStamper(Action<GameObject, HousePropTag> stamper)
        {
            if (stamper == null || _extraStampers.Contains(stamper))
                return;

            _extraStampers.Add(stamper);
        }

        /// <summary>Clears extra stampers. For tests and a deliberate tool reset.</summary>
        public static void ResetExtraStampers() => _extraStampers.Clear();

        public static void StampHouse(
            RoomPropPlacementTool.Session session, IReadOnlyList<RoomPropModule> modules)
        {
            if (session?.Root == null || modules == null)
                return;

            var roomIndices = AssignRoomIndices(session);
            var roles = new RoleLookup(modules);
            for (var r = 0; r < session.Rooms.Count; r++)
                StampRoomAt(session, roles, r, roomIndices[r]);
        }

        public static void StampRoom(
            RoomPropPlacementTool.Session session, IReadOnlyList<RoomPropModule> modules, int roomIndex)
        {
            if (session?.Root == null || modules == null)
                return;

            if (roomIndex < 0 || roomIndex >= session.Rooms.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(roomIndex), roomIndex,
                    "HousePropTagStamper: roomIndex must be one of the session's " +
                    session.Rooms.Count + " room(s).");
            }

            var roomIndices = AssignRoomIndices(session);
            StampRoomAt(session, new RoleLookup(modules), roomIndex, roomIndices[roomIndex]);
        }

        private static void StampRoomAt(
            RoomPropPlacementTool.Session session, RoleLookup roles, int roomListIndex, int roomIndex)
        {
            var room = session.Rooms[roomListIndex];
            var folder = RoomPropPlacementTool.FindRoomFolder(session, room);
            if (folder == null)
                return;

            var roomType = room.RoomName ?? string.Empty;
            var objects = new List<GameObject>(folder.childCount);
            CollectRoomFolderProps(folder, objects, new HashSet<GameObject>());
            var props = new List<PlacedPropInfo>(objects.Count);
            for (var c = 0; c < objects.Count; c++)
                props.Add(InfoFor(objects[c], roomIndex, roomType, roles));

            Stamp(session.Root, props);
        }

        public static void StampWholeHouse(
            GameObject houseRoot, IReadOnlyList<RoomPropModule> modules = null)
        {
            if (houseRoot == null)
                return;

            var rooms = DiscoverRooms(houseRoot);
            var props = CollectProps(houseRoot);
            if (rooms.Count == 0 || props.Count == 0)
                return;

            var roles = new RoleLookup(modules);
            var infos = new List<PlacedPropInfo>(props.Count);
            for (var i = 0; i < props.Count; i++)
            {
                var room = RoomOf(houseRoot.transform, rooms, props[i].transform);
                if (room == null)
                    continue;

                infos.Add(InfoFor(props[i], room.RoomIndex, room.RoomType, roles));
            }

            Stamp(houseRoot, infos);
        }

        private static int[] AssignRoomIndices(RoomPropPlacementTool.Session session)
        {
            var keys = new RoomOrderKey[session.Rooms.Count];
            for (var i = 0; i < keys.Length; i++)
                keys[i] = RoomKeyOf(session.Rooms[i], session.Root.transform);

            return RoomOrderKey.Assign(keys);
        }
        private static RoomOrderKey RoomKeyOf(RoomScan.RoomCandidate room, Transform houseRoot)
        {
            if (room?.Volume != null)
                return RoomKeyOf(room.Volume.GetComponents<RoomVolume>(), room.RoomName, houseRoot);

            var interior = room?.Interior ?? default;
            return new RoomOrderKey(
                0,
                RoomOrderKey.CellIndex(interior.xMin, RoomOrderCellSize),
                RoomOrderKey.CellIndex(interior.yMin, RoomOrderCellSize),
                room?.RoomName ?? string.Empty,
                room?.RoomName ?? string.Empty);
        }

        private static RoomOrderKey RoomKeyOf(
            IReadOnlyList<RoomVolume> volumes, string roomType, Transform houseRoot)
        {
            var storey = int.MaxValue;
            var minCellX = int.MaxValue;
            var minCellZ = int.MaxValue;
            Transform identity = null;

            for (var i = 0; i < volumes.Count; i++)
            {
                var volume = volumes[i];
                if (volume == null)
                    continue;

                identity ??= volume.transform;
                storey = Math.Min(storey, volume.floorIndex);
                minCellX = Math.Min(
                    minCellX, RoomOrderKey.CellIndex(volume.boundsMin.x, RoomOrderCellSize));
                minCellZ = Math.Min(
                    minCellZ, RoomOrderKey.CellIndex(volume.boundsMin.z, RoomOrderCellSize));
            }

            if (identity == null)
                return default;

            return new RoomOrderKey(
                storey == int.MaxValue ? 0 : storey,
                minCellX == int.MaxValue ? 0 : minCellX,
                minCellZ == int.MaxValue ? 0 : minCellZ,
                roomType ?? string.Empty,
                SiblingPath(identity, houseRoot));
        }
        private static List<GameObject> CollectProps(GameObject houseRoot)
        {
            var props = new List<GameObject>(16);
            var seen = new HashSet<GameObject>();

            var layoutRoot = houseRoot.transform.Find(RoomObjectHierarchy.RootName);
            if (layoutRoot != null)
            {
                for (var t = 0; t < layoutRoot.childCount; t++)
                {
                    var typeFolder = layoutRoot.GetChild(t);
                    for (var r = 0; r < typeFolder.childCount; r++)
                        CollectRoomFolderProps(typeFolder.GetChild(r), props, seen);
                }
            }

            var interior = houseRoot.transform.Find(InteriorPropsName);
            if (interior != null)
                for (var i = 0; i < interior.childCount; i++)
                    AddProp(interior.GetChild(i).gameObject, props, seen);

            // Anything already carrying a tag is a prop by definition, wherever it lives.
            var tagged = houseRoot.GetComponentsInChildren<HousePropTag>(true);
            for (var i = 0; i < tagged.Length; i++)
                AddProp(tagged[i].gameObject, props, seen);

            return props;
        }

        private static void CollectRoomFolderProps(
            Transform roomFolder, List<GameObject> props, HashSet<GameObject> seen)
        {
            for (var i = 0; i < roomFolder.childCount; i++)
            {
                var child = roomFolder.GetChild(i);
                if (child.name == RoomPropPlacementTool.FloorClutterGroupName)
                    continue;
                if (child.GetComponent<RoomLayoutSet>() == null)
                {
                    AddProp(child.gameObject, props, seen);
                    continue;
                }

                for (var j = 0; j < child.childCount; j++)
                    AddProp(child.GetChild(j).gameObject, props, seen);
            }
        }

        private static void AddProp(GameObject prop, List<GameObject> props, HashSet<GameObject> seen)
        {
            if (prop == null || prop.GetComponent<RoomLayoutSet>() != null || !seen.Add(prop))
                return;

            props.Add(prop);
        }

        private sealed class RoleLookup
        {
            private readonly Dictionary<string, RoomPropRole> _roles = new(StringComparer.Ordinal);
            private readonly HashSet<string> _palettes = new(StringComparer.OrdinalIgnoreCase);

            public RoleLookup(IReadOnlyList<RoomPropModule> modules)
            {
                if (modules == null)
                    return;

                for (var i = 0; i < modules.Count; i++)
                    if (!string.IsNullOrEmpty(modules[i].Prefab))
                        _roles[modules[i].Prefab] = modules[i].Role;
            }

            public void AddPalette(string roomType)
            {
                if (string.IsNullOrEmpty(roomType) || !_palettes.Add(roomType))
                    return;

                foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
                {
                    var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
                        AssetDatabase.GUIDToAssetPath(guid));

                    if (palette == null || !string.Equals(
                            palette.roomTypeName, roomType, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var modules = palette.BuildModules();
                    for (var i = 0; i < modules.Count; i++)
                        if (!string.IsNullOrEmpty(modules[i].Prefab) &&
                            !_roles.ContainsKey(modules[i].Prefab))
                            _roles.Add(modules[i].Prefab, modules[i].Role);
                }
            }

            public bool TryGet(string prefabName, string roomType, out RoomPropRole role)
            {
                if (TryGet(prefabName, out role))
                    return true;

                AddPalette(roomType);
                return TryGet(prefabName, out role);
            }

            public bool TryGet(string prefabName, out RoomPropRole role)
            {
                role = default;
                if (string.IsNullOrEmpty(prefabName) || _roles.Count == 0)
                    return false;

                if (_roles.TryGetValue(prefabName, out role))
                    return true;

                var bestLength = -1;
                foreach (var pair in _roles)
                {
                    if (pair.Key.Length <= bestLength ||
                        !prefabName.StartsWith(pair.Key, StringComparison.Ordinal))
                        continue;

                    role = pair.Value;
                    bestLength = pair.Key.Length;
                }

                return bestLength >= 0;
            }
        }
        private static PlacedPropInfo InfoFor(
            GameObject prop, int roomIndex, string roomType, RoleLookup roles)
        {
            var prefabName = PrefabNameOf(prop, roomType);
            var role = prop.GetComponent<HousePropTag>() is { } tag
                ? (RoomPropRole)(int)tag.Role
                : roles.TryGet(prefabName, roomType, out var mapped) ? mapped : RoomPropRole.Decor;
            return new PlacedPropInfo(prop, roomIndex, roomType, role, prefabName);
        }
        private static string PrefabNameOf(GameObject prop, string roomType)
        {
            var name = prop != null ? prop.name : string.Empty;
            if (string.IsNullOrEmpty(name))
                return name;

            const string cloneSuffix = "(Clone)";
            if (name.EndsWith(cloneSuffix, StringComparison.Ordinal))
                name = name.Substring(0, name.Length - cloneSuffix.Length).TrimEnd();

            if (string.IsNullOrEmpty(roomType))
                return name;

            var index = name.LastIndexOf("_" + roomType, StringComparison.Ordinal);
            if (index <= 0)
                return name;

            var after = name.Substring(index + roomType.Length + 1);
            if (after.Length == 0)
                return name.Substring(0, index);

            if (after.Length < 2 || after[0] != '_' || after[1] != 'L' ||
                !int.TryParse(after.Substring(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                return name;

            return name.Substring(0, index);
        }

        public static void Stamp(GameObject houseRoot, IReadOnlyList<PlacedPropInfo> props)
        {
            if (houseRoot == null || props == null || props.Count == 0)
                return;

            var valid = new List<PlacedPropInfo>(props.Count);
            for (var i = 0; i < props.Count; i++)
                if (props[i].Instance != null)
                    valid.Add(props[i]);

            if (valid.Count == 0)
                return;

            var keys = new PropIndexAssigner.PropSortKey[valid.Count];
            for (var i = 0; i < valid.Count; i++)
                keys[i] = BuildKey(houseRoot.transform, valid[i]);

            var indices = PropIndexAssigner.Assign(keys);
            for (var i = 0; i < valid.Count; i++)
                StampOne(valid[i], indices[i]);
        }

        private static PropIndexAssigner.PropSortKey BuildKey(Transform houseRoot, in PlacedPropInfo prop)
        {
            var transform = prop.Instance.transform;
            var local = houseRoot.InverseTransformPoint(transform.position);
            var relative = Quaternion.Inverse(houseRoot.rotation) * transform.rotation;

            return new PropIndexAssigner.PropSortKey(
                prop.RoomIndex,
                (HousePropRole)(int)prop.Role,
                string.IsNullOrEmpty(prop.PrefabName) ? prop.Instance.name : prop.PrefabName,
                local.x, local.y, local.z, relative.eulerAngles.y,
                transform.name,
                SiblingPath(transform, houseRoot));
        }

        private static void StampOne(in PlacedPropInfo prop, int propIndex)
        {
            var prefabName = string.IsNullOrEmpty(prop.PrefabName) ? prop.Instance.name : prop.PrefabName;
            var kind = ContainerKindTable.TryMatch(prefabName, out var matched)
                ? matched.ToString()
                : string.Empty;
            var roomType = prop.RoomType ?? string.Empty;
            var role = (HousePropRole)(int)prop.Role;

            var tag = prop.Instance.GetComponent<HousePropTag>();
            var stamped = tag != null
                          && tag.PropIndex == propIndex
                          && tag.RoomIndex == prop.RoomIndex
                          && string.Equals(tag.RoomType, roomType, StringComparison.Ordinal)
                          && tag.Role == role
                          && string.Equals(tag.ContainerKind, kind, StringComparison.Ordinal)
                          && tag.VolumeOverrideL == 0f;

            if (!stamped)
            {
                if (tag == null)
                    tag = prop.Instance.AddComponent<HousePropTag>();

                tag.Configure(propIndex, prop.RoomIndex, roomType, role, kind, 0f);
            }

            for (var i = 0; i < _extraStampers.Count; i++)
                _extraStampers[i](prop.Instance, tag);
        }

        private static string SiblingPath(Transform transform, Transform root)
        {
            var path = new StringBuilder(32);
            var current = transform;
            while (current != null && current != root)
            {
                path.Insert(0, current.GetSiblingIndex().ToString(CultureInfo.InvariantCulture));
                path.Insert(0, '/');
                current = current.parent;
            }

            return path.ToString();
        }
    }
}
#endif
