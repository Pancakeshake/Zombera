// Placement poses, openings and wall runs.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>One prop the placer decided to place, in ROOM-LOCAL space.</summary>
    public readonly struct RoomPropPlacement
    {
        public readonly string Prefab;
        public readonly string Guid;
        public readonly Vector3 Pivot;
        public readonly float Yaw;
        public readonly RoomPropRole Role;

        /// <summary>Index of the module in the palette, so the caller can read back the source entry.</summary>
        public readonly int ModuleIndex;

        /// <summary>
        ///     Which LOUNGE this piece belongs to, or 0 for a piece in no lounge.
        /// </summary>
        /// <remarks>
        ///     A LOUNGE IS MANY PROPS AND ONE PIECE OF FURNITURE. The cushion rule dresses every seat it finds,
        ///     and without this the only thing distinguishing one sofa's cushions from the next sofa's was the
        ///     sofa's own position — so a modular run came out with a different cushion on every seat. Every seat
        ///     in one lounge carries the same group, so the cushion rule can pick ONE variant for the lounge
        ///     rather than one per seat.
        /// </remarks>
        public readonly int Group;

        public RoomPropPlacement(
            string prefab, Vector3 pivot, float yaw, RoomPropRole role, int moduleIndex, string guid = null,
            int group = 0)
        {
            Prefab = prefab;
            Pivot = pivot;
            Yaw = yaw;
            Role = role;
            ModuleIndex = moduleIndex;
            Guid = guid;
            Group = group;
        }

        /// <summary>The same placement, stamped into a lounge group.</summary>
        public RoomPropPlacement InGroup(int group) =>
            new(Prefab, Pivot, Yaw, Role, ModuleIndex, Guid, group);
    }

    /// <summary>A doorway the placer has to keep clear, in room-local space.</summary>
    public readonly struct RoomDoorway
    {
        public readonly Vector2 Position;

        public RoomDoorway(Vector2 position)
        {
            Position = position;
        }
    }

    /// <summary>
    ///     A window on a room wall. Floor-standing props may pass under one; wall clutter must not,
    ///     which is why this is tracked separately from a doorway.
    /// </summary>
    public readonly struct RoomWindow
    {
        public readonly Vector2 Position;

        public RoomWindow(Vector2 position)
        {
            Position = position;
        }
    }

    /// <summary>
    ///     One wall of the room, as a run the placer can fill.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A PROP FACES THE ROOM ALONG ITS OWN +Z, so a run's yaw is whatever rotation points local +Z at
    ///     that wall's inward normal. Under Unity's yaw convention — positive Y turns +Z toward +X — that
    ///     is 0 for the -Z wall, 180 for +Z, 270 for +X and 90 for -X.
    ///     </para>
    ///     <para>
    ///     THE TWO ±X YAWS ARE THE LESS OBVIOUS ONES and were inverted here for a long time, which faced
    ///     every prop on those walls away from the room and pushed its front through the wall.
    ///     </para>
    /// </remarks>
    public readonly struct WallRun
    {
        /// <summary>Index used only for a stable tie-break between equal-length walls.</summary>
        public readonly int Id;

        /// <summary>Rotation that makes a module placed here face INTO the room.</summary>
        public readonly float Yaw;

        /// <summary>Room-local coordinate of the wall face along the axis the wall sits on.</summary>
        public readonly float WallCoord;

        /// <summary>Room-local coordinate of the wall face along the axis the wall runs along.</summary>
        public readonly float RunStart;

        public readonly float RunEnd;

        /// <summary>Unit inward normal, pointing from the wall into the room.</summary>
        public readonly Vector2 InwardNormal;

        public WallRun(int id, float yaw, float wallCoord, float runStart, float runEnd, Vector2 inwardNormal)
        {
            Id = id;
            Yaw = yaw;
            WallCoord = wallCoord;
            RunStart = runStart;
            RunEnd = runEnd;
            InwardNormal = inwardNormal;
        }

        public float Length => RunEnd - RunStart;

        /// <summary>True when this run is one of the two walls that run along the X axis.</summary>
        public bool RunsAlongX => Id == 0 || Id == 2;

        /// <summary>The along-wall component of a room-local point, on this run's axis.</summary>
        public float AlongAxis(Vector2 point) => RunsAlongX ? point.x : point.y;

        /// <summary>The off-wall component of a room-local point, on this run's normal axis.</summary>
        public float OffAxis(Vector2 point) => RunsAlongX ? point.y : point.x;
    }

    /// <summary>One floor-facing child a placed prop wants: a basin on a vanity, a TV on a stand.</summary>
    public readonly struct RoomPropChild
    {
        /// <summary>Name of the module whose placement this child follows.</summary>
        public readonly string ParentPrefab;

        /// <summary>Child prefab file name.</summary>
        public readonly string Prefab;

        /// <summary>Authored height above the parent's floor point.</summary>
        public readonly float Height;

        public RoomPropChild(string parentPrefab, string prefab, float height)
        {
            ParentPrefab = parentPrefab;
            Prefab = prefab;
            Height = height;
        }
    }
}
#endif
