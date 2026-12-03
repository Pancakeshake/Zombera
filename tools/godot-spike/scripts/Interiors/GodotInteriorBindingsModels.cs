// GodotInteriorBindingsModels.cs — Schema v22 data models & typed NPC socket enums
// for Track D Walkable Interiors (55 props, 9 interaction kinds, 3 blueprints -> 171 props, 11 sockets,
// plus I2-ready Kitchen_Fridge, Gym_Exercise, and Bank_Queue socket types).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public enum GodotInteriorSocketType : byte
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

    public readonly struct InteriorRectXZ
    {
        public readonly float XMin, ZMin, Width, Depth;
        public float XMax => XMin + Width;
        public float ZMax => ZMin + Depth;
        public float CenterX => XMin + Width * 0.5f;
        public float CenterZ => ZMin + Depth * 0.5f;

        public InteriorRectXZ(float xMin, float zMin, float width, float depth) : this(xMin, zMin, width, depth, 0.5f) { }

        internal InteriorRectXZ(float xMin, float zMin, float width, float depth, float minimumSize)
        {
            XMin = xMin;
            ZMin = zMin;
            Width = MathF.Max(minimumSize, width);
            Depth = MathF.Max(minimumSize, depth);
        }
    }

    public sealed class GodotInteractionKindDef
    {
        public string Kind = "";
        public string Clip = "Idle";
        public string Posture = "standing";
        public string Label = "";
        public Color AccentColor = new(0.38f, 0.65f, 0.98f);
    }

    public sealed class GodotPropAnchorDef
    {
        public string Kind = "";
        public Vector3 LocalPos;
        public float LocalYawDeg;
        public string Sex = "male";
    }

    public sealed class GodotInteriorPropDef
    {
        public string Key = "";
        public string PropId = "";
        public string Role = "prop";
        public float YawOffsetDeg;
        public Vector3 Scale = Vector3.One;
        public Vector3 FallbackSize = Vector3.One;
        public string ScreenUi = "";
        public GodotPropAnchorDef[] Anchors = Array.Empty<GodotPropAnchorDef>();

        public Vector3 EffectiveSize => new(FallbackSize.X * Scale.X, FallbackSize.Y * Scale.Y, FallbackSize.Z * Scale.Z);
    }

    public sealed class GodotChildPlacementDef
    {
        public string PropKey = "";
        public Vector3 LocalOffset;
        public float LocalYawDeg;
        public string ScreenUi = "";
    }

    public sealed class GodotRoomPlacementDef
    {
        public string Id = "";
        public string PropKey = "";
        public string RoomId = "";
        public int FloorIndex;
        public bool HasExplicitPos;
        public float Lx;
        public float Lz;
        public string WallSnap = "";
        public bool HasWallPad;
        public float WallPad = 0.14f;
        public bool HasAlong;
        public float Along;
        public int RectIdx;
        public string Face = "S";
        public float YawOffsetDeg;
        public string PairTo = "";
        public string PairMode = "";
        public string Side = "N";
        public float AlongOff;
        public bool SpawnAnchors;
        public GodotChildPlacementDef[] Children = Array.Empty<GodotChildPlacementDef>();
    }

    public sealed class GodotBuildingBlueprintDef
    {
        public string BuildingId = "";
        public int DefaultFloor;
        public GodotRoomPlacementDef[] AllPlacements = Array.Empty<GodotRoomPlacementDef>();
    }

    public sealed class GodotResolvedInteriorProp
    {
        public string Id = "";
        public string PropKey = "";
        public string PropId = "";
        public float PropYawOffsetDeg;
        public string Role = "";
        public string RoomId = "";
        public int FloorLevel;
        public float LayoutX;
        public float LayoutZ;
        public float LocalYawRad;
        public string Face = "S";
        public Vector3 EffectiveSize;
        public Vector3 LocalPosition;
        public Vector3 WorldPosition;
        public Basis WorldBasis;
    }

    public sealed class GodotResolvedNpcSocket
    {
        public string SocketId = "";
        public int BuildingIndex;
        public string BuildingId = "";
        public string RoomId = "";
        public int FloorLevel;
        public GodotInteriorSocketType SocketType;
        public string RawKind = "";
        public string Sex = "male";
        public Vector3 WorldPosition;
        public Vector3 WorldForward;
    }
}
