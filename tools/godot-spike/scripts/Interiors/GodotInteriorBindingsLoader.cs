// GodotInteriorBindingsLoader.cs — Pure System.Text.Json loader & deterministic world-space
// prop/socket resolver for Track D Interiors (interior-prop-bindings.json schema v22:
// 55 prop defs, 9 interaction kinds, 3 blueprints -> 171 props, 11 typed NPC sockets).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    /// <summary>Loads <c>interior-prop-bindings.json</c> (v22) and resolves deterministic room props &amp; NPC sockets.</summary>
    public sealed class GodotInteriorBindingsLoader
    {
        private const float DefaultWallClearance = 0.14f;
        private const float DefaultFloorSlabThickness = 0.12f;

        private readonly Dictionary<string, GodotInteractionKindDef> _kinds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GodotInteriorPropDef> _props = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GodotBuildingBlueprintDef> _blueprints = new(StringComparer.OrdinalIgnoreCase);

        public int SchemaVersion { get; private set; }
        public IReadOnlyDictionary<string, GodotInteractionKindDef> InteractionKinds => _kinds;
        public IReadOnlyDictionary<string, GodotInteriorPropDef> Props => _props;
        public IReadOnlyDictionary<string, GodotBuildingBlueprintDef> Blueprints => _blueprints;

        public static GodotInteriorBindingsLoader LoadFromFile(string jsonPath)
        {
            if (string.IsNullOrEmpty(jsonPath) || !File.Exists(jsonPath)) return new GodotInteriorBindingsLoader();
            return Parse(File.ReadAllText(jsonPath));
        }

        public static GodotInteriorBindingsLoader Parse(string json)
        {
            var loader = new GodotInteriorBindingsLoader();
            if (string.IsNullOrWhiteSpace(json)) return loader;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            loader.SchemaVersion = ReadInt(root, "schemaVersion", 0);
            if (root.TryGetProperty("interactionKinds", out var kindsEl)) loader.ParseKinds(kindsEl);
            if (root.TryGetProperty("props", out var propsEl)) loader.ParseProps(propsEl);
            if (root.TryGetProperty("buildingBlueprints", out var bpEl)) loader.ParseBlueprints(bpEl);
            return loader;
        }

        public string ResolvePropId(string propKey) =>
            !string.IsNullOrWhiteSpace(propKey) && _props.TryGetValue(propKey, out var d) ? d.PropId : (propKey ?? "");

        public GodotInteriorPropDef TryGetPropDef(string propKey) =>
            !string.IsNullOrWhiteSpace(propKey) && _props.TryGetValue(propKey, out var d) ? d : null;

        public static bool IsResidentialUse(string keyOrUse)
        {
            if (string.IsNullOrWhiteSpace(keyOrUse)) return false;
            var lower = keyOrUse.ToLowerInvariant();
            if (lower.Contains("courthouse") || lower.Contains("warehouse") || lower.Contains("funeral-home") || lower.Contains("funeral home")) return false;
            return lower.Contains("house") || lower.Contains("residential") || lower.Contains("home")
                || lower.Contains("cottage") || lower.Contains("bungalow") || lower.Contains("villa")
                || lower.Contains("apartment") || lower.Contains("cabin");
        }

        public bool TryResolveBlueprint(string keyOrUse, out GodotBuildingBlueprintDef bp)
        {
            bp = null;
            if (string.IsNullOrWhiteSpace(keyOrUse)) return false;
            if (IsResidentialUse(keyOrUse))
                return _blueprints.TryGetValue("house-two-storey", out bp);
            if (_blueprints.TryGetValue(keyOrUse, out bp)) return true;

            var lower = keyOrUse.ToLowerInvariant();
            if (lower.Contains("clinic") || lower.Contains("hospital") || lower.Contains("medical"))
                return _blueprints.TryGetValue("clinic", out bp);
            if (lower.Contains("shop") || lower.Contains("commercial") || lower.Contains("market") || lower.Contains("store"))
                return _blueprints.TryGetValue("corner-shop", out bp);
            return _blueprints.TryGetValue("house-two-storey", out bp);
        }

        public void ResolveBuilding(
            GodotBuildingBlueprintDef blueprint, int buildingIndex, Vector3 buildingOrigin, float buildingYawRad,
            float storeyHeight, IReadOnlyDictionary<string, InteriorRectXZ[]> roomRects, Vector2 layoutCenterXZ,
            List<GodotResolvedInteriorProp> outProps, List<GodotResolvedNpcSocket> outSockets)
        {
            if (blueprint == null) return;
            var placedById = new Dictionary<string, GodotResolvedInteriorProp>(StringComparer.OrdinalIgnoreCase);
            var bRot = Basis.FromEuler(new Vector3(0f, buildingYawRad, 0f));

            for (var i = 0; i < blueprint.AllPlacements.Length; i++)
            {
                var item = blueprint.AllPlacements[i];
                if (!_props.TryGetValue(item.PropKey, out var propDef)) continue;

                var rect = ResolveRoomRect(roomRects, item.RoomId, item.RectIdx);
                var floorY = item.FloorIndex * storeyHeight + DefaultFloorSlabThickness;
                var resolved = ResolveRootProp(item, propDef, rect, placedById, buildingOrigin, bRot, layoutCenterXZ, floorY);
                placedById[resolved.Id] = resolved;
                outProps?.Add(resolved);

                ResolveChildren(item, resolved, buildingOrigin, bRot, outProps);
                if (item.SpawnAnchors && outSockets != null)
                    EmitSockets(blueprint.BuildingId, buildingIndex, item, propDef, resolved, buildingOrigin, bRot, outSockets);
            }
        }

        public static GodotInteriorSocketType ParseSocketType(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind)) return GodotInteriorSocketType.Unknown;
            return Enum.TryParse(kind, true, out GodotInteriorSocketType parsed) ? parsed : GodotInteriorSocketType.Custom;
        }

        private static GodotResolvedInteriorProp ResolveRootProp(
            GodotRoomPlacementDef item, GodotInteriorPropDef def, InteriorRectXZ rect,
            Dictionary<string, GodotResolvedInteriorProp> placedById, Vector3 bOrigin, Basis bRot, Vector2 centerXZ, float floorY)
        {
            var size = def.EffectiveSize;
            var face = string.IsNullOrEmpty(item.Face) ? "S" : item.Face;
            var yaw = FaceToYawRad(face) + Mathf.DegToRad(item.YawOffsetDeg);
            var lx = item.HasExplicitPos ? item.Lx : rect.CenterX;
            var lz = item.HasExplicitPos ? item.Lz : rect.CenterZ;

            if (!string.IsNullOrEmpty(item.PairTo) && placedById.TryGetValue(item.PairTo, out var host))
                ResolvePairedPos(item, size, host, ref face, ref yaw, ref lx, ref lz);
            else if (!string.IsNullOrEmpty(item.WallSnap))
                ResolveWallSnappedPos(item, size, rect, yaw, ref lx, ref lz);

            var localPos = new Vector3(lx - centerXZ.X, floorY, -(lz - centerXZ.Y));
            return new GodotResolvedInteriorProp
            {
                Id = item.Id, PropKey = item.PropKey, PropId = def.PropId, PropYawOffsetDeg = def.YawOffsetDeg,
                Role = def.Role, RoomId = item.RoomId, FloorLevel = item.FloorIndex,
                LayoutX = lx, LayoutZ = lz, LocalYawRad = yaw, Face = face, EffectiveSize = size,
                LocalPosition = localPos, WorldPosition = bOrigin + bRot * localPos,
                WorldBasis = bRot * Basis.FromEuler(new Vector3(0f, yaw, 0f))
            };
        }

        private void ResolveChildren(
            GodotRoomPlacementDef parentDef, GodotResolvedInteriorProp parent,
            Vector3 bOrigin, Basis bRot, List<GodotResolvedInteriorProp> outProps)
        {
            if (outProps == null || parentDef.Children.Length == 0) return;
            var cs = MathF.Cos(parent.LocalYawRad);
            var sn = MathF.Sin(parent.LocalYawRad);
            for (var i = 0; i < parentDef.Children.Length; i++)
            {
                var ch = parentDef.Children[i];
                if (!_props.TryGetValue(ch.PropKey, out var chDef)) continue;
                var chYaw = parent.LocalYawRad + Mathf.DegToRad(ch.LocalYawDeg);
                var lx = parent.LocalPosition.X + ch.LocalOffset.X * cs + ch.LocalOffset.Z * sn;
                var lz = parent.LocalPosition.Z - ch.LocalOffset.X * sn + ch.LocalOffset.Z * cs;
                var ly = parent.LocalPosition.Y + parent.EffectiveSize.Y + ch.LocalOffset.Y;
                var localPos = new Vector3(lx, ly, lz);
                outProps.Add(new GodotResolvedInteriorProp
                {
                    Id = $"{parent.Id}_ch_{i}", PropKey = ch.PropKey, PropId = chDef.PropId, PropYawOffsetDeg = chDef.YawOffsetDeg,
                    Role = chDef.Role,
                    RoomId = parent.RoomId, FloorLevel = parent.FloorLevel, LocalYawRad = chYaw, Face = parent.Face,
                    EffectiveSize = chDef.EffectiveSize, LocalPosition = localPos,
                    WorldPosition = bOrigin + bRot * localPos, WorldBasis = bRot * Basis.FromEuler(new Vector3(0f, chYaw, 0f))
                });
            }
        }

        private static void EmitSockets(
            string buildingId, int buildingIndex, GodotRoomPlacementDef item, GodotInteriorPropDef def,
            GodotResolvedInteriorProp prop, Vector3 bOrigin, Basis bRot, List<GodotResolvedNpcSocket> outSockets)
        {
            if (def.Anchors.Length == 0) return;
            var cs = MathF.Cos(prop.LocalYawRad);
            var sn = MathF.Sin(prop.LocalYawRad);
            for (var i = 0; i < def.Anchors.Length; i++)
            {
                var a = def.Anchors[i];
                var aYaw = prop.LocalYawRad + Mathf.DegToRad(a.LocalYawDeg);
                var localPos = new Vector3(
                    prop.LocalPosition.X + a.LocalPos.X * cs + a.LocalPos.Z * sn,
                    prop.LocalPosition.Y + a.LocalPos.Y,
                    prop.LocalPosition.Z - a.LocalPos.X * sn + a.LocalPos.Z * cs);
                var worldFwd = (bRot * new Vector3(MathF.Sin(aYaw), 0f, MathF.Cos(aYaw))).Normalized();
                outSockets.Add(new GodotResolvedNpcSocket
                {
                    SocketId = $"{buildingIndex}:{prop.Id}:{a.Kind}:{i}", BuildingIndex = buildingIndex,
                    BuildingId = buildingId, RoomId = item.RoomId, FloorLevel = item.FloorIndex,
                    SocketType = ParseSocketType(a.Kind), RawKind = a.Kind, Sex = a.Sex,
                    WorldPosition = bOrigin + bRot * localPos,
                    WorldForward = worldFwd.LengthSquared() > 1e-4f ? worldFwd : Vector3.Forward
                });
            }
        }

        private static void ResolvePairedPos(
            GodotRoomPlacementDef item, Vector3 size, GodotResolvedInteriorProp host,
            ref string face, ref float yaw, ref float lx, ref float lz)
        {
            var dist = host.EffectiveSize.Z * 0.5f + size.Z * 0.5f + 0.09f;
            if (string.Equals(item.PairMode, "chairInFront", StringComparison.OrdinalIgnoreCase))
            {
                face = OppositeFace(host.Face);
                yaw = FaceToYawRad(face);
                lx = host.LayoutX + MathF.Sin(host.LocalYawRad) * dist;
                lz = host.LayoutZ - MathF.Cos(host.LocalYawRad) * dist;
            }
            else if (string.Equals(item.PairMode, "diningSide", StringComparison.OrdinalIgnoreCase))
            {
                var side = string.IsNullOrEmpty(item.Side) ? "N" : item.Side.ToUpperInvariant();
                face = OppositeFace(side);
                yaw = FaceToYawRad(face);
                lx = host.LayoutX + item.AlongOff;
                lz = host.LayoutZ + (side == "N" ? dist : -dist);
            }
        }

        private static void ResolveWallSnappedPos(
            GodotRoomPlacementDef item, Vector3 size, InteriorRectXZ rect, float yaw, ref float lx, ref float lz)
        {
            var wall = char.ToUpperInvariant(item.WallSnap[0]);
            var pad = item.HasWallPad ? item.WallPad : DefaultWallClearance;
            var c = MathF.Abs(MathF.Cos(yaw));
            var s = MathF.Abs(MathF.Sin(yaw));
            var fpX = size.X * c + size.Z * s;
            var fpZ = size.X * s + size.Z * c;
            if (wall == 'N') { lz = rect.ZMax - pad - fpZ * 0.5f; lx = ClampMid(item.HasAlong ? item.Along : rect.CenterX, rect.XMin + fpX * 0.5f + 0.12f, rect.XMax - fpX * 0.5f - 0.12f); }
            else if (wall == 'S') { lz = rect.ZMin + pad + fpZ * 0.5f; lx = ClampMid(item.HasAlong ? item.Along : rect.CenterX, rect.XMin + fpX * 0.5f + 0.12f, rect.XMax - fpX * 0.5f - 0.12f); }
            else if (wall == 'E') { lx = rect.XMax - pad - fpX * 0.5f; lz = ClampMid(item.HasAlong ? item.Along : rect.CenterZ, rect.ZMin + fpZ * 0.5f + 0.12f, rect.ZMax - fpZ * 0.5f - 0.12f); }
            else if (wall == 'W') { lx = rect.XMin + pad + fpX * 0.5f; lz = ClampMid(item.HasAlong ? item.Along : rect.CenterZ, rect.ZMin + fpZ * 0.5f + 0.12f, rect.ZMax - fpZ * 0.5f - 0.12f); }
        }

        private void ParseKinds(JsonElement el)
        {
            foreach (var p in el.EnumerateObject())
            {
                _kinds[p.Name] = new GodotInteractionKindDef
                {
                    Kind = p.Name, Clip = ReadStr(p.Value, "clip", "Idle"), Posture = ReadStr(p.Value, "posture", "standing"),
                    Label = ReadStr(p.Value, "label", p.Name), AccentColor = ParseHex(ReadStr(p.Value, "accent", "#60a5fa"))
                };
            }
        }

        private void ParseProps(JsonElement el)
        {
            foreach (var p in el.EnumerateObject())
            {
                var v = p.Value;
                _props[p.Name] = new GodotInteriorPropDef
                {
                    Key = p.Name, PropId = ReadStr(v, "id", p.Name), Role = ReadStr(v, "role", "prop"),
                    YawOffsetDeg = ReadF(v, "yawOffsetDeg", 0f),
                    Scale = new Vector3(ReadF(v, "scaleX", 1f), ReadF(v, "scaleY", 1f), ReadF(v, "scaleZ", 1f)),
                    FallbackSize = ReadVec3(v, "fallbackSize", Vector3.One),
                    ScreenUi = ReadStr(v, "screenUi", ""), Anchors = ParseAnchors(v)
                };
            }
        }

        private void ParseBlueprints(JsonElement el)
        {
            foreach (var b in el.EnumerateObject())
            {
                var all = new List<GodotRoomPlacementDef>(64);
                if (b.Value.TryGetProperty("rooms", out var roomsEl))
                {
                    foreach (var r in roomsEl.EnumerateObject())
                    {
                        var floor = ParseFloor(r.Name);
                        var idx = 0;
                        foreach (var item in r.Value.EnumerateArray())
                            all.Add(ParsePlacement(item, r.Name, floor, idx++));
                    }
                }
                _blueprints[b.Name] = new GodotBuildingBlueprintDef
                {
                    BuildingId = b.Name, DefaultFloor = ReadInt(b.Value, "defaultFloor", 0), AllPlacements = all.ToArray()
                };
            }
        }

        private static GodotRoomPlacementDef ParsePlacement(JsonElement el, string roomId, int floor, int idx)
        {
            var key = ReadStr(el, "prop", "");
            return new GodotRoomPlacementDef
            {
                Id = ReadStr(el, "id", $"{roomId}_{key}_{idx}"), PropKey = key, RoomId = roomId, FloorIndex = floor,
                HasExplicitPos = el.TryGetProperty("lx", out _) && el.TryGetProperty("lz", out _),
                Lx = ReadF(el, "lx", 0f), Lz = ReadF(el, "lz", 0f),
                WallSnap = ReadStr(el, "wallSnap", ""), HasWallPad = el.TryGetProperty("wallPad", out _),
                WallPad = ReadF(el, "wallPad", DefaultWallClearance), HasAlong = el.TryGetProperty("along", out _),
                Along = ReadF(el, "along", 0f), RectIdx = ReadInt(el, "rectIdx", 0), Face = ReadStr(el, "face", "S"),
                YawOffsetDeg = ReadF(el, "yawOffsetDeg", 0f), PairTo = ReadStr(el, "pairTo", ""),
                PairMode = ReadStr(el, "pairMode", ""), Side = ReadStr(el, "side", "N"),
                AlongOff = ReadF(el, "alongOff", 0f), SpawnAnchors = ReadBool(el, "spawnAnchors", false),
                Children = ParseChildren(el)
            };
        }

        private static GodotPropAnchorDef[] ParseAnchors(JsonElement el)
        {
            if (!el.TryGetProperty("anchors", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return Array.Empty<GodotPropAnchorDef>();
            var list = new List<GodotPropAnchorDef>(arr.GetArrayLength());
            foreach (var a in arr.EnumerateArray())
                list.Add(new GodotPropAnchorDef
                {
                    Kind = ReadStr(a, "kind", ""), LocalPos = ReadVec3(a, "localPos", Vector3.Zero),
                    LocalYawDeg = ReadF(a, "localYawDeg", 0f), Sex = ReadStr(a, "sex", "male")
                });
            return list.ToArray();
        }

        private static GodotChildPlacementDef[] ParseChildren(JsonElement el)
        {
            if (!el.TryGetProperty("children", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return Array.Empty<GodotChildPlacementDef>();
            var list = new List<GodotChildPlacementDef>(arr.GetArrayLength());
            foreach (var c in arr.EnumerateArray())
                list.Add(new GodotChildPlacementDef
                {
                    PropKey = ReadStr(c, "prop", ""), LocalOffset = ReadVec3(c, "localOffset", Vector3.Zero),
                    LocalYawDeg = ReadF(c, "localYawDeg", 0f), ScreenUi = ReadStr(c, "screenUi", "")
                });
            return list.ToArray();
        }

        private static InteriorRectXZ ResolveRoomRect(IReadOnlyDictionary<string, InteriorRectXZ[]> map, string roomId, int rectIdx)
        {
            if (map != null)
            {
                if (map.TryGetValue(roomId, out var rects) && rects != null && rects.Length > 0)
                    return rects[Math.Clamp(rectIdx, 0, rects.Length - 1)];
                var alias = string.Equals(roomId, "l0_dining", StringComparison.OrdinalIgnoreCase) ? "l0_kitchen" : "";
                if (!string.IsNullOrEmpty(alias) && map.TryGetValue(alias, out var alt) && alt != null && alt.Length > 0)
                    return alt[0];
            }
            return new InteriorRectXZ(0f, 0f, 4.5f, 4.5f);
        }

        private static float FaceToYawRad(string face) => string.IsNullOrEmpty(face) ? 0f : char.ToUpperInvariant(face[0]) switch
        {
            'N' => MathF.PI, 'E' => MathF.PI * 0.5f, 'W' => -MathF.PI * 0.5f, _ => 0f
        };

        private static string OppositeFace(string face) => string.IsNullOrEmpty(face) ? "N" : char.ToUpperInvariant(face[0]) switch
        {
            'N' => "S", 'S' => "N", 'E' => "W", 'W' => "E", _ => "N"
        };

        private static int ParseFloor(string roomId)
        {
            if (string.IsNullOrEmpty(roomId) || roomId.Length < 2 || (roomId[0] != 'l' && roomId[0] != 'L') || !char.IsDigit(roomId[1])) return 0;
            var end = 1;
            while (end < roomId.Length && char.IsDigit(roomId[end])) end++;
            return int.TryParse(roomId.AsSpan(1, end - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
        }

        private static float ClampMid(float v, float lo, float hi) => hi < lo ? (lo + hi) * 0.5f : Math.Clamp(v, lo, hi);
        private static string ReadStr(JsonElement e, string k, string d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? d : d;
        private static int ReadInt(JsonElement e, string k, int d) => e.TryGetProperty(k, out var v) && v.TryGetInt32(out var r) ? r : d;
        private static float ReadF(JsonElement e, string k, float d) => e.TryGetProperty(k, out var v) && v.TryGetSingle(out var r) ? r : d;
        private static bool ReadBool(JsonElement e, string k, bool d) => e.TryGetProperty(k, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : d;
        private static Vector3 ReadVec3(JsonElement e, string k, Vector3 d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() >= 3 ? new Vector3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle()) : d;
        private static Color ParseHex(string hex) { try { return Color.FromHtml(hex); } catch { return new Color(0.38f, 0.65f, 0.98f); } }
    }
}
