using System;
using System.Collections.Generic;

namespace Zombera.Props
{
    /// <summary>
    ///     Assigns a stable, room-local <c>propIndex</c> to every prop of one house.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE INDEX IS <c>roomIndex * 1000 + localIndex</c>. <c>localIndex</c> is the prop's sort position
    ///     WITHIN ITS OWN ROOM, derived from the finished layout rather than the placer's iteration order. The
    ///     container id <c>ContainerIds.House(houseKey, propIndex)</c> must survive a re-bake of an unchanged
    ///     room, and it must also survive a re-dress of ANOTHER room, because saved loot and crafting
    ///     stations are keyed on it. A house-wide 0..n-1 numbering fails the second half: adding, removing or
    ///     moving one prop in room 2 renumbers every later prop in rooms 3..N, so a saved container would
    ///     attach to the wrong prop after a partial re-bake. Numbering each room in its own 1000-wide block
    ///     makes one room's layout independent of every other room's.
    ///     </para>
    ///     <para>
    ///     A ROOM MAY HOLD AT MOST 999 PROPS, so <c>localIndex</c> is 0..998 and no two rooms can collide.
    ///     <see cref="Assign" /> throws with the offending room and index when a room exceeds 999, and when a
    ///     key's room index is negative or too large for the multiplication to fit in an <see cref="int" />.
    ///     </para>
    ///     <para>
    ///     THE LOCAL KEY IS (role, prefab name, local position to 1 cm, local yaw to 1°, original name,
    ///     sibling path). Position and yaw are quantised so float noise below a centimetre or a degree cannot
    ///     reorder two otherwise identical props. The last two fields are the deterministic tiebreak for
    ///     duplicate keys: two props with the same role, prefab and pose are ordered by their own name and
    ///     then by their sibling path in the hierarchy. <c>roomIndex</c> is still compared first, but only to
    ///     group the props by room — inside one room every key shares it, so it has no effect on the local
    ///     order (the local key is this comparator minus the room index).
    ///     </para>
    ///     <para>
    ///     MOVING ONE PROP BY 10 CM: only the local indices at or after the moved prop's sort position WITHIN
    ///     THAT ROOM may change. The room's prefix before that position is untouched, and every other room is
    ///     untouched in its entirety. If the prop is moved EARLIER than its old position, the affected range
    ///     starts at its NEW position. That is the guarantee the tests exercise.
    ///     </para>
    /// </remarks>
    public static class PropIndexAssigner
    {
        /// <summary>Width of one room's index block: <c>propIndex = roomIndex * RoomStride + localIndex</c>.</summary>
        public const int RoomStride = 1000;

        /// <summary>
        ///     Most props one room may hold. One less than <see cref="RoomStride" />, because local indices
        ///     start at 0 and therefore run 0..998.
        /// </summary>
        public const int MaxPropsPerRoom = RoomStride - 1;

        /// <summary>Largest room index whose block still fits in a positive <see cref="int" />.</summary>
        private const int MaxRoomIndex = (int.MaxValue - MaxPropsPerRoom) / RoomStride;

        /// <summary>
        ///     Everything the sort compares, already in HOUSE-LOCAL space.
        /// </summary>
        /// <remarks>
        ///     A struct rather than a class so the editor stamper can build a temporary array without
        ///     per-prop heap allocation. The strings are the caller's own references, not copies.
        /// </remarks>
        public readonly struct PropSortKey
        {
            public readonly int RoomIndex;
            public readonly HousePropRole Role;
            public readonly string PrefabName;
            public readonly float LocalX;
            public readonly float LocalY;
            public readonly float LocalZ;
            public readonly float LocalYaw;
            public readonly string OriginalName;
            public readonly string SiblingPath;

            public PropSortKey(
                int roomIndex, HousePropRole role, string prefabName,
                float localX, float localY, float localZ, float localYaw,
                string originalName = null, string siblingPath = null)
            {
                RoomIndex = roomIndex;
                Role = role;
                PrefabName = prefabName;
                LocalX = localX;
                LocalY = localY;
                LocalZ = localZ;
                LocalYaw = localYaw;
                OriginalName = originalName;
                SiblingPath = siblingPath;
            }
        }

        /// <summary>
        ///     Assigns one room-local index to every key: <c>RoomIndex * RoomStride + localIndex</c>.
        /// </summary>
        /// <param name="keys">One key per prop, in any order and from any rooms.</param>
        /// <returns>
        ///     An array parallel to <paramref name="keys" />: <c>result[i]</c> is the stable index for
        ///     <c>keys[i]</c>. Empty when there are no keys.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        ///     A key's <see cref="PropSortKey.RoomIndex" /> is negative or too large to multiply by
        ///     <see cref="RoomStride" />.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        ///     One room has more than <see cref="MaxPropsPerRoom" /> props.
        /// </exception>
        /// <remarks>
        ///     The sort is a stable insertion sort. For n props of one house that is comfortably cheap (a
        ///     house has tens of props, not thousands) and it avoids the allocation and instability of a
        ///     LINQ sort. Exact duplicates — every field including sibling path equal — keep their input
        ///     order; they are indistinguishable, so no field can distinguish them.
        ///     <para>
        ///     Sorting by room first makes each room a contiguous block, so walking the sorted order is
        ///     enough to give every prop the position it has within its own room. Keys from different rooms
        ///     never interact, which is what keeps a re-dress of one room from moving another room's indices.
        ///     </para>
        /// </remarks>
        public static int[] Assign(IReadOnlyList<PropSortKey> keys)
        {
            if (keys == null || keys.Count == 0)
                return Array.Empty<int>();

            ValidateRoomIndices(keys);

            var order = new int[keys.Count];
            for (var i = 0; i < order.Length; i++)
                order[i] = i;

            StableSort(keys, order);

            var result = new int[order.Length];
            var room = -1;
            var localIndex = 0;
            for (var i = 0; i < order.Length; i++)
            {
                var key = keys[order[i]];
                if (key.RoomIndex != room)
                {
                    room = key.RoomIndex;
                    localIndex = 0;
                }
                else
                {
                    localIndex++;
                    if (localIndex >= MaxPropsPerRoom)
                    {
                        throw new InvalidOperationException(
                            "PropIndexAssigner: room " + room + " has more than " + MaxPropsPerRoom +
                            " props, so its local index cannot fit the room-local scheme " +
                            "(propIndex = roomIndex * " + RoomStride + " + localIndex, localIndex 0.." +
                            (MaxPropsPerRoom - 1) + "). Split the room or reduce its props.");
                    }
                }

                result[order[i]] = (room * RoomStride) + localIndex;
            }

            return result;
        }

        /// <summary>
        ///     Compares two keys in the documented order. Exposed so tests and diagnostics can reason about
        ///     the sort position of one prop without duplicating the comparator.
        /// </summary>
        /// <remarks>
        ///     <c>roomIndex</c> comes first only to group keys by room; the room-local order is this
        ///     comparator with the room index removed.
        /// </remarks>
        public static int Compare(in PropSortKey left, in PropSortKey right)
        {
            var result = left.RoomIndex.CompareTo(right.RoomIndex);
            if (result != 0)
                return result;

            result = ((int)left.Role).CompareTo((int)right.Role);
            if (result != 0)
                return result;

            result = string.CompareOrdinal(left.PrefabName ?? string.Empty, right.PrefabName ?? string.Empty);
            if (result != 0)
                return result;

            result = QuantiseCentimetres(left.LocalX).CompareTo(QuantiseCentimetres(right.LocalX));
            if (result != 0)
                return result;

            result = QuantiseCentimetres(left.LocalY).CompareTo(QuantiseCentimetres(right.LocalY));
            if (result != 0)
                return result;

            result = QuantiseCentimetres(left.LocalZ).CompareTo(QuantiseCentimetres(right.LocalZ));
            if (result != 0)
                return result;

            result = QuantiseYaw(left.LocalYaw).CompareTo(QuantiseYaw(right.LocalYaw));
            if (result != 0)
                return result;

            result = string.CompareOrdinal(left.OriginalName ?? string.Empty, right.OriginalName ?? string.Empty);
            if (result != 0)
                return result;

            return string.CompareOrdinal(left.SiblingPath ?? string.Empty, right.SiblingPath ?? string.Empty);
        }

        private static void ValidateRoomIndices(IReadOnlyList<PropSortKey> keys)
        {
            for (var i = 0; i < keys.Count; i++)
            {
                var roomIndex = keys[i].RoomIndex;
                if (roomIndex < 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(PropSortKey.RoomIndex), roomIndex,
                        "PropIndexAssigner: a prop's roomIndex must be 0 or greater; propIndex = " +
                        "roomIndex * " + RoomStride + " + localIndex.");
                }

                if (roomIndex > MaxRoomIndex)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(PropSortKey.RoomIndex), roomIndex,
                        "PropIndexAssigner: roomIndex is too large for the room-local scheme; the largest " +
                        "supported room index is " + MaxRoomIndex + ".");
                }
            }
        }

        private static void StableSort(IReadOnlyList<PropSortKey> keys, int[] order)
        {
            for (var i = 1; i < order.Length; i++)
            {
                var current = order[i];
                var j = i - 1;
                while (j >= 0 && Compare(keys[order[j]], keys[current]) > 0)
                {
                    order[j + 1] = order[j];
                    j--;
                }

                order[j + 1] = current;
            }
        }

        private static long QuantiseCentimetres(float metres)
        {
            if (float.IsNaN(metres) || float.IsInfinity(metres))
                return 0L;

            return (long)Math.Round(metres * 100.0, MidpointRounding.AwayFromZero);
        }

        private static int QuantiseYaw(float yaw)
        {
            if (float.IsNaN(yaw) || float.IsInfinity(yaw))
                return 0;

            var normalised = yaw % 360f;
            if (normalised < 0f)
                normalised += 360f;

            var rounded = (int)Math.Round(normalised, MidpointRounding.AwayFromZero);
            return rounded >= 360 ? 0 : rounded;
        }
    }
}
