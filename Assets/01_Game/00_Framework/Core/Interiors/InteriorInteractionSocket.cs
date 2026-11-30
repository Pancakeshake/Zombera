// Typed NPC interaction socket definitions, deterministic layout-to-world prop/socket resolver,
// and geometric oracle validator (mirroring interior-room-dresser.js & interior-oracles.js).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public enum InteriorSocketType : byte
    {
        Unknown = 0,
        BehindCounter_Clerk = 1,
        BehindCounter_Receptionist = 2,
        FrontCounter_Customer = 3,
        Browse_Shelf = 4,
        Sleep_Supine = 5,
        Sit_WatchTV = 6,
        Sit_Eat = 7,
        Sit_DeskWork = 8,
        Waiting_Seated = 9,
        Kitchen_Fridge = 10,
        Gym_Exercise = 11,
        Bank_Queue = 12,
        Custom = 255
    }

    public static class InteriorSocketTypeParser
    {
        public static InteriorSocketType Parse(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind)) return InteriorSocketType.Unknown;
            return Enum.TryParse(kind, true, out InteriorSocketType parsed) ? parsed : InteriorSocketType.Custom;
        }
    }

    public struct InteriorBoundsXZ
    {
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;

        public InteriorBoundsXZ(float minX, float maxX, float minZ, float maxZ)
        {
            MinX = minX; MaxX = maxX; MinZ = minZ; MaxZ = maxZ;
        }
    }

    public sealed class InteriorResolvedProp
    {
        public string Id;
        public string ParentId;
        public string PropKey;
        public string PropId;
        public string Role;
        public string RoomId;
        public int FloorLevel;
        public float LayoutX;
        public float LayoutZ;
        public float LocalYawRad;
        public string Face;
        public Vector3 EffectiveSize;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation;
        public Vector3 WorldPosition;
        public Quaternion WorldRotation;
        public InteriorBoundsXZ LocalBoundsXZ;
    }

    public sealed class InteriorInteractionSocket
    {
        public string SocketId;
        public int BuildingInstanceId;
        public string BuildingId;
        public string RoomId;
        public int FloorLevel;
        public string PropId;
        public string PropKey;
        public InteriorSocketType SocketType;
        public string RawKind;
        public string Sex;
        public Vector3 Position;
        public Vector3 Forward;
        public Quaternion Rotation;
        public int ClaimedByAgentId;

        public bool IsClaimed => ClaimedByAgentId != 0;
    }

    public struct InteriorDoorExclusion
    {
        public int FloorLevel;
        public string Label;
        public InteriorBoundsXZ BoundsXZ;
    }

    public enum InteriorViolationKind : byte
    {
        MissingPropDef = 0,
        PropOverlap = 1,
        DoorClearance = 2,
        TabletopOverhang = 3
    }

    public struct InteriorLayoutViolation
    {
        public InteriorViolationKind Kind;
        public string PropId;
        public string OtherId;
        public float Magnitude;
    }

    /// <summary>Deterministic resolver turning canonical prop bindings into world-space props and NPC sockets.</summary>
    public static class InteriorLayoutResolver
    {
        private const float DefaultWallClearance = 0.14f;
        private const float DefaultFloorSlabThickness = 0.12f;

        public static void ResolveBuilding(
            InteriorPropBindingsCatalog catalog,
            InteriorBuildingBlueprintDef blueprint,
            Matrix4x4 buildingLocalToWorld,
            IReadOnlyDictionary<string, Rect[]> roomRects,
            float storeyHeight,
            int buildingInstanceId,
            List<InteriorResolvedProp> outProps,
            List<InteriorInteractionSocket> outSockets,
            Vector2 layoutCenterXZ = default,
            int floorFilter = -1,
            float floorSlabThickness = DefaultFloorSlabThickness)
        {
            if (catalog == null || blueprint == null) return;
            var placedById = new Dictionary<string, InteriorResolvedProp>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < blueprint.AllPlacements.Length; i++)
            {
                var item = blueprint.AllPlacements[i];
                if (floorFilter >= 0 && item.FloorIndex != floorFilter) continue;
                if (!catalog.TryGetProp(item.PropKey, out var propDef)) continue;

                var rect = ResolveRoomRect(roomRects, item.RoomId, item.RectIdx);
                var floorSurfaceY = item.FloorIndex * storeyHeight + floorSlabThickness;
                var resolved = ResolveRootProp(item, propDef, rect, placedById, buildingLocalToWorld, layoutCenterXZ, floorSurfaceY);
                placedById[resolved.Id] = resolved;
                outProps?.Add(resolved);

                ResolveChildProps(catalog, item, resolved, buildingLocalToWorld, outProps);
                if (item.SpawnAnchors && outSockets != null)
                    EmitAnchors(blueprint.BuildingId, buildingInstanceId, item, propDef, resolved, buildingLocalToWorld, outSockets);
            }
        }

        public static float FaceToYawRad(string face)
        {
            if (string.IsNullOrEmpty(face)) return 0f;
            return char.ToUpperInvariant(face[0]) switch
            {
                'N' => Mathf.PI,
                'E' => Mathf.PI * 0.5f,
                'W' => -Mathf.PI * 0.5f,
                _ => 0f
            };
        }

        public static string OppositeFace(string face)
        {
            if (string.IsNullOrEmpty(face)) return "N";
            return char.ToUpperInvariant(face[0]) switch
            {
                'N' => "S",
                'S' => "N",
                'E' => "W",
                'W' => "E",
                _ => "N"
            };
        }

        private static Rect ResolveRoomRect(IReadOnlyDictionary<string, Rect[]> roomRects, string roomId, int rectIdx)
        {
            if (roomRects != null && roomRects.TryGetValue(roomId, out var rects) && rects != null && rects.Length > 0)
                return rects[Mathf.Clamp(rectIdx, 0, rects.Length - 1)];
            return new Rect(0f, 0f, 4f, 4f);
        }

        private static InteriorResolvedProp ResolveRootProp(
            InteriorRoomPropPlacementDef item,
            InteriorPropDef def,
            Rect rect,
            Dictionary<string, InteriorResolvedProp> placedById,
            Matrix4x4 localToWorld,
            Vector2 centerXZ,
            float floorSurfaceY)
        {
            var size = def.EffectiveSize;
            var face = string.IsNullOrEmpty(item.Face) ? "S" : item.Face;
            var yaw = FaceToYawRad(face) + item.YawOffsetDeg * Mathf.Deg2Rad;
            var lx = item.HasExplicitPos ? item.Lx : rect.center.x;
            var lz = item.HasExplicitPos ? item.Lz : rect.center.y;

            if (!string.IsNullOrEmpty(item.PairTo) && placedById.TryGetValue(item.PairTo, out var host))
                ResolvePairedPosition(item, size, host, ref face, ref yaw, ref lx, ref lz);
            else if (!string.IsNullOrEmpty(item.WallSnap))
                ResolveWallSnappedPosition(item, size, rect, yaw, ref lx, ref lz);

            var localPos = LayoutToLocal(lx, floorSurfaceY, lz, centerXZ);
            var localRot = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);
            var worldPos = localToWorld.MultiplyPoint3x4(localPos);
            var worldRot = localToWorld.rotation * localRot;
            var fp = RotatedFootprint(size, yaw);

            return new InteriorResolvedProp
            {
                Id = item.Id,
                PropKey = item.PropKey,
                PropId = def.PropId,
                Role = def.Role,
                RoomId = item.RoomId,
                FloorLevel = item.FloorIndex,
                LayoutX = lx,
                LayoutZ = lz,
                LocalYawRad = yaw,
                Face = face,
                EffectiveSize = size,
                LocalPosition = localPos,
                LocalRotation = localRot,
                WorldPosition = worldPos,
                WorldRotation = worldRot,
                LocalBoundsXZ = new InteriorBoundsXZ(
                    localPos.x - fp.x * 0.5f, localPos.x + fp.x * 0.5f,
                    localPos.z - fp.y * 0.5f, localPos.z + fp.y * 0.5f)
            };
        }

        private static void ResolvePairedPosition(
            InteriorRoomPropPlacementDef item,
            Vector3 size,
            InteriorResolvedProp host,
            ref string face,
            ref float yaw,
            ref float lx,
            ref float lz)
        {
            var dist = host.EffectiveSize.z * 0.5f + size.z * 0.5f + 0.09f;
            if (string.Equals(item.PairMode, "chairInFront", StringComparison.OrdinalIgnoreCase))
            {
                face = OppositeFace(host.Face);
                yaw = FaceToYawRad(face);
                lx = host.LayoutX + Mathf.Sin(host.LocalYawRad) * dist;
                lz = host.LayoutZ - Mathf.Cos(host.LocalYawRad) * dist;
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

        private static void ResolveWallSnappedPosition(
            InteriorRoomPropPlacementDef item, Vector3 size, Rect rect, float yaw, ref float lx, ref float lz)
        {
            var wall = char.ToUpperInvariant(item.WallSnap[0]);
            var pad = item.HasWallPad ? item.WallPad : DefaultWallClearance;
            var fp = RotatedFootprint(size, yaw);
            var rx0 = rect.xMin; var rx1 = rect.xMax;
            var rz0 = rect.yMin; var rz1 = rect.yMax;
            if (wall == 'N')
            {
                lz = rz1 - pad - fp.y * 0.5f;
                lx = ClampMid(item.HasAlong ? item.Along : rect.center.x, rx0 + fp.x * 0.5f + 0.12f, rx1 - fp.x * 0.5f - 0.12f);
            }
            else if (wall == 'S')
            {
                lz = rz0 + pad + fp.y * 0.5f;
                lx = ClampMid(item.HasAlong ? item.Along : rect.center.x, rx0 + fp.x * 0.5f + 0.12f, rx1 - fp.x * 0.5f - 0.12f);
            }
            else if (wall == 'E')
            {
                lx = rx1 - pad - fp.x * 0.5f;
                lz = ClampMid(item.HasAlong ? item.Along : rect.center.y, rz0 + fp.y * 0.5f + 0.12f, rz1 - fp.y * 0.5f - 0.12f);
            }
            else if (wall == 'W')
            {
                lx = rx0 + pad + fp.x * 0.5f;
                lz = ClampMid(item.HasAlong ? item.Along : rect.center.y, rz0 + fp.y * 0.5f + 0.12f, rz1 - fp.y * 0.5f - 0.12f);
            }
        }

        private static void ResolveChildProps(
            InteriorPropBindingsCatalog catalog,
            InteriorRoomPropPlacementDef parentDef,
            InteriorResolvedProp parent,
            Matrix4x4 localToWorld,
            List<InteriorResolvedProp> outProps)
        {
            if (outProps == null || parentDef.Children == null || parentDef.Children.Length == 0) return;
            var cs = Mathf.Cos(parent.LocalYawRad);
            var sn = Mathf.Sin(parent.LocalYawRad);
            for (var i = 0; i < parentDef.Children.Length; i++)
            {
                var ch = parentDef.Children[i];
                if (!catalog.TryGetProp(ch.PropKey, out var chDef)) continue;
                var chYaw = parent.LocalYawRad + ch.LocalYawDeg * Mathf.Deg2Rad;
                var lx = parent.LocalPosition.x + ch.LocalOffset.x * cs + ch.LocalOffset.z * sn;
                var lz = parent.LocalPosition.z - ch.LocalOffset.x * sn + ch.LocalOffset.z * cs;
                var ly = parent.LocalPosition.y + parent.EffectiveSize.y + ch.LocalOffset.y;
                var localPos = new Vector3(lx, ly, lz);
                var localRot = Quaternion.Euler(0f, chYaw * Mathf.Rad2Deg, 0f);
                var chSize = chDef.EffectiveSize;
                var fp = RotatedFootprint(chSize, chYaw);
                outProps.Add(new InteriorResolvedProp
                {
                    Id = $"{parent.Id}_ch_{i}",
                    ParentId = parent.Id,
                    PropKey = ch.PropKey,
                    PropId = chDef.PropId,
                    Role = chDef.Role,
                    RoomId = parent.RoomId,
                    FloorLevel = parent.FloorLevel,
                    LocalYawRad = chYaw,
                    Face = parent.Face,
                    EffectiveSize = chSize,
                    LocalPosition = localPos,
                    LocalRotation = localRot,
                    WorldPosition = localToWorld.MultiplyPoint3x4(localPos),
                    WorldRotation = localToWorld.rotation * localRot,
                    LocalBoundsXZ = new InteriorBoundsXZ(lx - fp.x * 0.5f, lx + fp.x * 0.5f, lz - fp.y * 0.5f, lz + fp.y * 0.5f)
                });
            }
        }

        private static void EmitAnchors(
            string buildingId,
            int buildingInstanceId,
            InteriorRoomPropPlacementDef item,
            InteriorPropDef def,
            InteriorResolvedProp prop,
            Matrix4x4 localToWorld,
            List<InteriorInteractionSocket> outSockets)
        {
            if (def.Anchors == null || def.Anchors.Length == 0) return;
            var cs = Mathf.Cos(prop.LocalYawRad);
            var sn = Mathf.Sin(prop.LocalYawRad);
            for (var i = 0; i < def.Anchors.Length; i++)
            {
                var a = def.Anchors[i];
                var aYaw = prop.LocalYawRad + a.LocalYawDeg * Mathf.Deg2Rad;
                var ax = prop.LocalPosition.x + a.LocalPos.x * cs + a.LocalPos.z * sn;
                var az = prop.LocalPosition.z - a.LocalPos.x * sn + a.LocalPos.z * cs;
                var ay = prop.LocalPosition.y + a.LocalPos.y;
                var localPos = new Vector3(ax, ay, az);
                var localFwd = new Vector3(Mathf.Sin(aYaw), 0f, Mathf.Cos(aYaw));
                var worldPos = localToWorld.MultiplyPoint3x4(localPos);
                var worldFwd = localToWorld.MultiplyVector(localFwd).normalized;
                if (worldFwd.sqrMagnitude < 1e-5f) worldFwd = Vector3.forward;

                outSockets.Add(new InteriorInteractionSocket
                {
                    SocketId = $"{buildingInstanceId}:{prop.Id}:{a.Kind}:{i}",
                    BuildingInstanceId = buildingInstanceId,
                    BuildingId = buildingId,
                    RoomId = item.RoomId,
                    FloorLevel = item.FloorIndex,
                    PropId = prop.Id,
                    PropKey = prop.PropKey,
                    SocketType = InteriorSocketTypeParser.Parse(a.Kind),
                    RawKind = a.Kind,
                    Sex = a.Sex,
                    Position = worldPos,
                    Forward = worldFwd,
                    Rotation = Quaternion.LookRotation(worldFwd, Vector3.up)
                });
            }
        }

        private static Vector3 LayoutToLocal(float lx, float y, float lz, Vector2 centerXZ) =>
            new(lx - centerXZ.x, y, -(lz - centerXZ.y));

        private static Vector2 RotatedFootprint(Vector3 size, float yawRad)
        {
            var c = Mathf.Abs(Mathf.Cos(yawRad));
            var s = Mathf.Abs(Mathf.Sin(yawRad));
            return new Vector2(size.x * c + size.z * s, size.x * s + size.z * c);
        }

        private static float ClampMid(float value, float lo, float hi) =>
            hi < lo ? (lo + hi) * 0.5f : Mathf.Clamp(value, lo, hi);
    }
}
