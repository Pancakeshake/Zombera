// Canonical runtime catalog for Track D Interiors (interior-prop-bindings.json).
// Pure data + MiniJson parser (no UnityEngine.Object dependency on Parse) so runtime, editor sync,
// and headless tests share one deterministic source of truth under Resources/Interiors/.

using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Zombera.Interiors
{
    public sealed class InteriorInteractionKindDef
    {
        public string Kind;
        public string Clip;
        public string Posture;
        public string Label;
        public string AccentHex;
        public string OutfitPreset;
    }

    public sealed class InteriorPropAnchorDef
    {
        public string Kind;
        public Vector3 LocalPos;
        public float LocalYawDeg;
        public string Sex;
    }

    public sealed class InteriorPropDef
    {
        public string Key;
        public string PropId;
        public string Role;
        public string AlignMode;
        public bool BackHigh;
        public float YawOffsetDeg;
        public Vector3 Scale = Vector3.one;
        public Vector3 FallbackSize = Vector3.one;
        public string ScreenUi;
        public InteriorPropAnchorDef[] Anchors = Array.Empty<InteriorPropAnchorDef>();

        public Vector3 EffectiveSize => new(
            FallbackSize.x * Scale.x,
            FallbackSize.y * Scale.y,
            FallbackSize.z * Scale.z);
    }

    public sealed class InteriorChildPlacementDef
    {
        public string PropKey;
        public Vector3 LocalOffset;
        public float LocalYawDeg;
        public string ScreenUi;
        public string PlateVariant;
    }

    public sealed class InteriorRoomPropPlacementDef
    {
        public string Id;
        public string PropKey;
        public string RoomId;
        public int FloorIndex;
        public bool HasExplicitPos;
        public float Lx;
        public float Lz;
        public string WallSnap;
        public bool HasWallPad;
        public float WallPad;
        public bool HasAlong;
        public float Along;
        public int RectIdx;
        public string Face = "S";
        public float YawOffsetDeg;
        public string PairTarget;
        public string PairTo;
        public string PairMode;
        public string Side;
        public float AlongOff;
        public bool SpawnAnchors;
        public bool DressBookcase;
        public bool DressKitchen;
        public string RugColor;
        public InteriorChildPlacementDef[] Children = Array.Empty<InteriorChildPlacementDef>();
    }

    public sealed class InteriorBuildingBlueprintDef
    {
        public string BuildingId;
        public int DefaultFloor;
        public Dictionary<string, InteriorRoomPropPlacementDef[]> Rooms = new(StringComparer.OrdinalIgnoreCase);
        public InteriorRoomPropPlacementDef[] AllPlacements = Array.Empty<InteriorRoomPropPlacementDef>();
    }

    /// <summary>Loads and queries canonical interior prop bindings and typed NPC interaction kinds.</summary>
    public sealed class InteriorPropBindingsCatalog
    {
        public const string DefaultResourcePath = "Interiors/interior-prop-bindings";

        private static InteriorPropBindingsCatalog _default;

        public int SchemaVersion { get; private set; }
        public string Description { get; private set; }
        public IReadOnlyDictionary<string, InteriorInteractionKindDef> InteractionKinds => _interactionKinds;
        public IReadOnlyDictionary<string, InteriorPropDef> Props => _props;
        public IReadOnlyDictionary<string, InteriorBuildingBlueprintDef> Buildings => _buildings;

        private readonly Dictionary<string, InteriorInteractionKindDef> _interactionKinds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, InteriorPropDef> _props = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, InteriorBuildingBlueprintDef> _buildings = new(StringComparer.OrdinalIgnoreCase);

        public static InteriorPropBindingsCatalog Default => _default ??= LoadFromResources();

        public static void ClearCache() => _default = null;

        public static InteriorPropBindingsCatalog LoadFromResources(string resourcePath = DefaultResourcePath)
        {
            var asset = Resources.Load<TextAsset>(resourcePath);
            if (asset == null || string.IsNullOrEmpty(asset.text))
            {
                Debug.LogWarning("[InteriorPropBindingsCatalog] Resource not found: Resources/" + resourcePath);
                return new InteriorPropBindingsCatalog();
            }

            return Parse(asset.text);
        }

        public static InteriorPropBindingsCatalog Parse(string json)
        {
            var catalog = new InteriorPropBindingsCatalog();
            if (string.IsNullOrWhiteSpace(json)) return catalog;
            if (MiniJson.Parse(json) is not Dictionary<string, object> root) return catalog;

            catalog.SchemaVersion = ReadInt(root, "schemaVersion", 0);
            catalog.Description = ReadString(root, "description", string.Empty);
            catalog.ParseInteractionKinds(GetObj(root, "interactionKinds"));
            catalog.ParseProps(GetObj(root, "props"));
            catalog.ParseBuildings(GetObj(root, "buildingBlueprints"));
            return catalog;
        }

        public bool TryGetProp(string propKey, out InteriorPropDef def)
        {
            def = null;
            return !string.IsNullOrEmpty(propKey) && _props.TryGetValue(propKey, out def);
        }

        /// <summary>Resolves exact blueprint IDs or normalizes Unity prefab archetype names.</summary>
        public bool TryResolveBlueprint(string archetypeOrBuildingId, out InteriorBuildingBlueprintDef blueprint)
        {
            blueprint = null;
            if (string.IsNullOrWhiteSpace(archetypeOrBuildingId)) return false;
            if (_buildings.TryGetValue(archetypeOrBuildingId, out blueprint)) return true;

            var normalized = NormalizeKey(archetypeOrBuildingId);
            foreach (var kvp in _buildings)
            {
                if (string.Equals(NormalizeKey(kvp.Key), normalized, StringComparison.Ordinal))
                {
                    blueprint = kvp.Value;
                    return true;
                }
            }

            return TryResolveFuzzyAlias(normalized, out blueprint);
        }

        private bool TryResolveFuzzyAlias(string normalized, out InteriorBuildingBlueprintDef blueprint)
        {
            blueprint = null;
            if (normalized.Contains("cornershop") || normalized.Contains("commercialshop") || normalized.Contains("market"))
                return _buildings.TryGetValue("corner-shop", out blueprint);
            if (normalized.Contains("clinic") || normalized.Contains("hospital") || normalized.Contains("medical"))
                return _buildings.TryGetValue("clinic", out blueprint);
            if (normalized.Contains("housetwostorey") || normalized.Contains("residential"))
                return _buildings.TryGetValue("house-two-storey", out blueprint);
            return false;
        }

        private void ParseInteractionKinds(Dictionary<string, object> map)
        {
            if (map == null) return;
            foreach (var kvp in map)
            {
                if (kvp.Value is not Dictionary<string, object> obj) continue;
                _interactionKinds[kvp.Key] = new InteriorInteractionKindDef
                {
                    Kind = kvp.Key,
                    Clip = ReadString(obj, "clip", "Idle"),
                    Posture = ReadString(obj, "posture", "standing"),
                    Label = ReadString(obj, "label", kvp.Key),
                    AccentHex = ReadString(obj, "accent", "#60a5fa"),
                    OutfitPreset = ReadString(obj, "outfitPreset", string.Empty)
                };
            }
        }

        private void ParseProps(Dictionary<string, object> map)
        {
            if (map == null) return;
            foreach (var kvp in map)
            {
                if (kvp.Value is not Dictionary<string, object> obj) continue;
                _props[kvp.Key] = new InteriorPropDef
                {
                    Key = kvp.Key,
                    PropId = ReadString(obj, "id", kvp.Key),
                    Role = ReadString(obj, "role", "prop"),
                    AlignMode = ReadString(obj, "alignMode", "wideX"),
                    BackHigh = ReadBool(obj, "backHigh", false),
                    YawOffsetDeg = ReadFloat(obj, "yawOffsetDeg", 0f),
                    Scale = new Vector3(
                        ReadFloat(obj, "scaleX", 1f),
                        ReadFloat(obj, "scaleY", 1f),
                        ReadFloat(obj, "scaleZ", 1f)),
                    FallbackSize = ReadVec3(obj, "fallbackSize", Vector3.one),
                    ScreenUi = ReadString(obj, "screenUi", string.Empty),
                    Anchors = ParseAnchors(GetList(obj, "anchors"))
                };
            }
        }

        private static InteriorPropAnchorDef[] ParseAnchors(List<object> list)
        {
            if (list == null || list.Count == 0) return Array.Empty<InteriorPropAnchorDef>();
            var anchors = new List<InteriorPropAnchorDef>(list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is not Dictionary<string, object> obj) continue;
                anchors.Add(new InteriorPropAnchorDef
                {
                    Kind = ReadString(obj, "kind", string.Empty),
                    LocalPos = ReadVec3(obj, "localPos", Vector3.zero),
                    LocalYawDeg = ReadFloat(obj, "localYawDeg", 0f),
                    Sex = ReadString(obj, "sex", "male")
                });
            }

            return anchors.ToArray();
        }

        private void ParseBuildings(Dictionary<string, object> map)
        {
            if (map == null) return;
            foreach (var kvp in map)
            {
                if (kvp.Value is not Dictionary<string, object> obj) continue;
                var bp = new InteriorBuildingBlueprintDef
                {
                    BuildingId = kvp.Key,
                    DefaultFloor = ReadInt(obj, "defaultFloor", 0)
                };
                var all = new List<InteriorRoomPropPlacementDef>(64);
                var roomsObj = GetObj(obj, "rooms");
                if (roomsObj != null) ParseBlueprintRooms(roomsObj, bp, all);
                bp.AllPlacements = all.ToArray();
                _buildings[kvp.Key] = bp;
            }
        }

        private static void ParseBlueprintRooms(
            Dictionary<string, object> roomsObj,
            InteriorBuildingBlueprintDef bp,
            List<InteriorRoomPropPlacementDef> all)
        {
            foreach (var roomKvp in roomsObj)
            {
                if (roomKvp.Value is not List<object> itemList) continue;
                var floorIndex = ParseFloorIndexFromRoomId(roomKvp.Key);
                var roomArr = new List<InteriorRoomPropPlacementDef>(itemList.Count);
                for (var i = 0; i < itemList.Count; i++)
                {
                    if (itemList[i] is not Dictionary<string, object> itemObj) continue;
                    var placement = ParsePlacement(itemObj, roomKvp.Key, floorIndex, i);
                    roomArr.Add(placement);
                    all.Add(placement);
                }

                bp.Rooms[roomKvp.Key] = roomArr.ToArray();
            }
        }

        private static InteriorRoomPropPlacementDef ParsePlacement(
            Dictionary<string, object> obj, string roomId, int floorIndex, int index)
        {
            var propKey = ReadString(obj, "prop", string.Empty);
            return new InteriorRoomPropPlacementDef
            {
                Id = ReadString(obj, "id", $"{roomId}_{propKey}_{index}"),
                PropKey = propKey,
                RoomId = roomId,
                FloorIndex = floorIndex,
                HasExplicitPos = obj.ContainsKey("lx") && obj.ContainsKey("lz"),
                Lx = ReadFloat(obj, "lx", 0f),
                Lz = ReadFloat(obj, "lz", 0f),
                WallSnap = ReadString(obj, "wallSnap", string.Empty),
                HasWallPad = obj.ContainsKey("wallPad"),
                WallPad = ReadFloat(obj, "wallPad", 0.14f),
                HasAlong = obj.ContainsKey("along"),
                Along = ReadFloat(obj, "along", 0f),
                RectIdx = ReadInt(obj, "rectIdx", 0),
                Face = ReadString(obj, "face", "S"),
                YawOffsetDeg = ReadFloat(obj, "yawOffsetDeg", 0f),
                PairTarget = ReadString(obj, "pairTarget", string.Empty),
                PairTo = ReadString(obj, "pairTo", string.Empty),
                PairMode = ReadString(obj, "pairMode", string.Empty),
                Side = ReadString(obj, "side", "N"),
                AlongOff = ReadFloat(obj, "alongOff", 0f),
                SpawnAnchors = ReadBool(obj, "spawnAnchors", false),
                DressBookcase = ReadBool(obj, "dressBookcase", false),
                DressKitchen = ReadBool(obj, "dressKitchen", false),
                RugColor = ReadString(obj, "rugColor", string.Empty),
                Children = ParseChildren(GetList(obj, "children"))
            };
        }

        private static InteriorChildPlacementDef[] ParseChildren(List<object> list)
        {
            if (list == null || list.Count == 0) return Array.Empty<InteriorChildPlacementDef>();
            var items = new List<InteriorChildPlacementDef>(list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is not Dictionary<string, object> obj) continue;
                items.Add(new InteriorChildPlacementDef
                {
                    PropKey = ReadString(obj, "prop", string.Empty),
                    LocalOffset = ReadVec3(obj, "localOffset", Vector3.zero),
                    LocalYawDeg = ReadFloat(obj, "localYawDeg", 0f),
                    ScreenUi = ReadString(obj, "screenUi", string.Empty),
                    PlateVariant = ReadString(obj, "plateVariant", string.Empty)
                });
            }

            return items.ToArray();
        }

        public static int ParseFloorIndexFromRoomId(string roomId)
        {
            if (string.IsNullOrEmpty(roomId) || roomId.Length < 3) return 0;
            if ((roomId[0] == 'l' || roomId[0] == 'L') && char.IsDigit(roomId[1]))
            {
                var end = 1;
                while (end < roomId.Length && char.IsDigit(roomId[end])) end++;
                if (int.TryParse(roomId.Substring(1, end - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    return parsed;
            }

            return 0;
        }

        private static string NormalizeKey(string value)
        {
            var chars = new char[value.Length];
            var len = 0;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (char.IsLetterOrDigit(c)) chars[len++] = char.ToLowerInvariant(c);
            }

            return new string(chars, 0, len);
        }

        private static Dictionary<string, object> GetObj(Dictionary<string, object> d, string k) =>
            d.TryGetValue(k, out var v) ? v as Dictionary<string, object> : null;

        private static List<object> GetList(Dictionary<string, object> d, string k) =>
            d.TryGetValue(k, out var v) ? v as List<object> : null;

        private static string ReadString(Dictionary<string, object> d, string k, string fallback) =>
            d.TryGetValue(k, out var v) && v is string s ? s : fallback;

        private static bool ReadBool(Dictionary<string, object> d, string k, bool fallback) =>
            d.TryGetValue(k, out var v) && v is bool b ? b : fallback;

        private static int ReadInt(Dictionary<string, object> d, string k, int fallback) =>
            d.TryGetValue(k, out var v) && v is double num ? (int)Math.Round(num) : fallback;

        private static float ReadFloat(Dictionary<string, object> d, string k, float fallback) =>
            d.TryGetValue(k, out var v) && v is double num ? (float)num : fallback;

        private static Vector3 ReadVec3(Dictionary<string, object> d, string k, Vector3 fallback)
        {
            var list = GetList(d, k);
            if (list == null || list.Count < 3) return fallback;
            var x = list[0] is double dx ? (float)dx : fallback.x;
            var y = list[1] is double dy ? (float)dy : fallback.y;
            var z = list[2] is double dz ? (float)dz : fallback.z;
            return new Vector3(x, y, z);
        }
    }
}
