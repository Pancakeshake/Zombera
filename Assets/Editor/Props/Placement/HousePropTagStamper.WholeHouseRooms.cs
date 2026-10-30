#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Data;
using Zombera.Props;

namespace Zombera.Editor
{
    /// <summary>
    ///     Scope: discovering a whole house's rooms and assigning one prop to exactly one of them.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A MULTI-STOREY PREFAB STACKS ROOMS IN PLAN. A <see cref="RoomVolume" /> is zero-height at its
    ///     floor Y, and an upper storey repeats the lower one's XZ rectangle, so the first rect that
    ///     contains the prop picks whichever stacked room <c>GetComponentsInChildren</c> returned first.
    ///     The choice here is made by FLOOR HEIGHT instead, and every tie is broken by <c>RoomIndex</c>,
    ///     so the result never depends on room or volume discovery order.
    ///     </para>
    /// </remarks>
    public static partial class HousePropTagStamper
    {
        /// <summary>How far above its floor a prop may sit and still belong to that storey.</summary>
        private const float FloorTolerance = 0.5f;

        /// <summary>Two floors closer than this are the same storey when breaking a tie.</summary>
        private const float FloorTieTolerance = 0.01f;

        private sealed class WholeHouseRoom
        {
            public int RoomIndex;
            public string RoomType = string.Empty;

            /// <summary>The LOWEST floor of the room's volumes, in house-local Y.</summary>
            public float FloorY = float.MaxValue;

            public readonly List<RoomVolume> Volumes = new(2);
            public readonly List<Rect> Rects = new(2);
        }

        private static List<WholeHouseRoom> DiscoverRooms(GameObject houseRoot)
        {
            var rooms = new List<WholeHouseRoom>(8);
            var byRoom = new Dictionary<GameObject, WholeHouseRoom>(8);
            var volumes = houseRoot.GetComponentsInChildren<RoomVolume>(true);

            for (var i = 0; i < volumes.Length; i++)
            {
                var volume = volumes[i];
                if (!RoomLayoutFitter.TryResolveRoomRect(volume, out var rect, out var floorY))
                    continue;

                if (!byRoom.TryGetValue(volume.gameObject, out var room))
                {
                    room = new WholeHouseRoom();
                    byRoom.Add(volume.gameObject, room);
                    rooms.Add(room);
                }

                room.Volumes.Add(volume);
                room.Rects.Add(rect);
                room.FloorY = Math.Min(room.FloorY, floorY);
                if (string.IsNullOrEmpty(room.RoomType))
                    room.RoomType = volume.roomName ?? string.Empty;
            }

            var keys = new RoomOrderKey[rooms.Count];
            for (var i = 0; i < rooms.Count; i++)
                keys[i] = RoomKeyOf(rooms[i].Volumes, rooms[i].RoomType, houseRoot.transform);

            var indices = RoomOrderKey.Assign(keys);
            for (var i = 0; i < rooms.Count; i++)
                rooms[i].RoomIndex = indices[i];

            return rooms;
        }

        private static WholeHouseRoom RoomOf(
            Transform houseRoot, IReadOnlyList<WholeHouseRoom> rooms, Transform prop)
        {
            if (prop == null)
                return null;

            var local = houseRoot.InverseTransformPoint(prop.position);
            var point = new Vector2(local.x, local.z);
            var candidates = Candidates(rooms, point, 0f);
            if (candidates.Count == 0)
                candidates = Candidates(rooms, point, RoomContainmentBand);

            return candidates.Count == 0 ? null : SelectByFloor(candidates, local.y + FloorTolerance);
        }

        private static List<WholeHouseRoom> Candidates(
            IReadOnlyList<WholeHouseRoom> rooms, Vector2 point, float band)
        {
            var candidates = new List<WholeHouseRoom>(4);
            for (var i = 0; i < rooms.Count; i++)
            {
                if (Contains(rooms[i], point, band))
                    candidates.Add(rooms[i]);
            }

            return candidates;
        }

        private static bool Contains(WholeHouseRoom room, Vector2 point, float band)
        {
            for (var r = 0; r < room.Rects.Count; r++)
            {
                if (InBand(room.Rects[r], point, band))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     The room on the greatest floor at or below <paramref name="ceiling" />, or the room on the
        ///     smallest floor when every candidate is above it. Floors within
        ///     <see cref="FloorTieTolerance" /> tie, and the smallest <c>RoomIndex</c> wins a tie.
        /// </summary>
        private static WholeHouseRoom SelectByFloor(
            IReadOnlyList<WholeHouseRoom> candidates, float ceiling)
        {
            var highest = float.NegativeInfinity;
            var lowest = float.PositiveInfinity;
            var qualifies = false;
            for (var i = 0; i < candidates.Count; i++)
            {
                var floorY = candidates[i].FloorY;
                lowest = Math.Min(lowest, floorY);
                if (floorY > ceiling)
                    continue;

                qualifies = true;
                highest = Math.Max(highest, floorY);
            }

            return qualifies
                ? LowestRoomIndexAmongTies(candidates, highest, ceiling)
                : LowestRoomIndexAmongTies(candidates, lowest, float.PositiveInfinity);
        }

        private static WholeHouseRoom LowestRoomIndexAmongTies(
            IReadOnlyList<WholeHouseRoom> candidates, float referenceFloor, float maxFloor)
        {
            WholeHouseRoom best = null;
            for (var i = 0; i < candidates.Count; i++)
            {
                var room = candidates[i];
                if (room.FloorY > maxFloor)
                    continue;

                if (Math.Abs(room.FloorY - referenceFloor) >= FloorTieTolerance)
                    continue;

                if (best == null || room.RoomIndex < best.RoomIndex)
                    best = room;
            }

            return best;
        }

        private static bool InBand(in Rect rect, Vector2 point, float band) =>
            point.x >= rect.xMin - band && point.x <= rect.xMax + band &&
            point.y >= rect.yMin - band && point.y <= rect.yMax + band;
    }
}
#endif
