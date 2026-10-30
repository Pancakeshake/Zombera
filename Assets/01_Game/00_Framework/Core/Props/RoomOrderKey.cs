using System;
using System.Collections.Generic;

namespace Zombera.Props
{
    /// <summary>
    ///     A room's geometric identity, used to give every room a stable <c>roomIndex</c> independently of
    ///     the order <c>RoomVolume</c> components happen to be enumerated in.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     ROOM ORDER IS NOT AN INPUT ORDER. <c>RoomScan.FindRooms</c> derives its rooms from
    ///     <c>GetComponentsInChildren&lt;RoomVolume&gt;</c> plus a dictionary, and neither promises a
    ///     canonical order. A <c>roomIndex</c> taken from that list would therefore move when a room is
    ///     added, a hierarchy is re-saved, or a dictionary resizes — and with it every prop's
    ///     <c>propIndex</c>, which is the key a saved container and its loot are stored under.
    ///     </para>
    ///     <para>
    ///     THE ORDER IS (storey, min cell X, min cell Z, room type name ordinal), the same shape House
    ///     Interiors uses for its window indices (storey, side, line, span). A reader can predict it from
    ///     the floor plan without knowing anything about the hierarchy, and two houses with the same plan
    ///     produce the same indices.
    ///     </para>
    ///     <para>
    ///     THE FINAL TIE-BREAK IS A CALLER-SUPPLIED STABLE IDENTITY. Two rooms can share a storey, a min
    ///     cell and a type — two bathrooms in the same corner on different floors do not (storey differs),
    ///     but a test fixture or a hand-built prefab can still produce the tie. The editor supplies the
    ///     room GameObject's sibling path, which is unique for distinct rooms. When even that is equal the
    ///     keys are indistinguishable; <see cref="Assign" /> then uses a stable sort, so the result is
    ///     deterministic for a given input order but the two rooms are interchangeable by definition.
    ///     </para>
    /// </remarks>
    public readonly struct RoomOrderKey
    {
        /// <summary>Floor the room belongs to; 0 is the ground floor.</summary>
        public readonly int Storey;

        /// <summary>Cell index of the room rectangle's minimum X corner.</summary>
        public readonly int MinCellX;

        /// <summary>Cell index of the room rectangle's minimum Z corner.</summary>
        public readonly int MinCellZ;

        /// <summary>Room type name, compared with <see cref="StringComparison.Ordinal" />.</summary>
        public readonly string RoomTypeName;

        /// <summary>
        ///     Documented final tie-break for two rooms whose four geometric fields are equal. The editor
        ///     supplies the room GameObject's hierarchy path, which is unique across the house.
        /// </summary>
        public readonly string TieBreak;

        public RoomOrderKey(
            int storey, int minCellX, int minCellZ, string roomTypeName, string tieBreak = null)
        {
            Storey = storey;
            MinCellX = minCellX;
            MinCellZ = minCellZ;
            RoomTypeName = roomTypeName ?? string.Empty;
            TieBreak = tieBreak ?? string.Empty;
        }

        /// <summary>
        ///     The cell an authored building-local coordinate falls in, on a grid whose cell centres sit at
        ///     <c>index * cellSize</c> — the convention <c>PlaceRoomVolume</c> writes.
        /// </summary>
        /// <remarks>
        ///     A half-cell offset is added before flooring, so a coordinate exactly on a cell boundary maps
        ///     to the cell ABOVE it — the cell whose interval starts there. That is what makes a room's min
        ///     corner land in the room's own cell. The result is only ever used for ORDERING, so any
        ///     monotonic, deterministic mapping would do; matching the generator's grid makes the number
        ///     readable in a log and in a test.
        /// </remarks>
        public static int CellIndex(float metres, float cellSize)
        {
            if (!(cellSize > 0f) || float.IsNaN(metres) || float.IsInfinity(metres))
                return 0;

            var cell = Math.Floor((metres / cellSize) + 0.5);
            if (cell > int.MaxValue)
                return int.MaxValue;
            if (cell < int.MinValue)
                return int.MinValue;

            return (int)cell;
        }

        /// <summary>
        ///     Compares two keys in the documented order: storey, min cell X, min cell Z, room type name
        ///     (ordinal), then the stable tie-break (ordinal).
        /// </summary>
        public static int Compare(in RoomOrderKey left, in RoomOrderKey right)
        {
            var result = left.Storey.CompareTo(right.Storey);
            if (result != 0)
                return result;

            result = left.MinCellX.CompareTo(right.MinCellX);
            if (result != 0)
                return result;

            result = left.MinCellZ.CompareTo(right.MinCellZ);
            if (result != 0)
                return result;

            result = string.CompareOrdinal(left.RoomTypeName, right.RoomTypeName);
            if (result != 0)
                return result;

            return string.CompareOrdinal(left.TieBreak, right.TieBreak);
        }

        /// <summary>
        ///     Gives every input key its position in the sorted order — that position IS the room's
        ///     <c>roomIndex</c>.
        /// </summary>
        /// <param name="keys">One key per room, in any order.</param>
        /// <returns>
        ///     An array parallel to <paramref name="keys" />: <c>result[i]</c> is the zero-based rank of
        ///     <c>keys[i]</c>. Empty when there are no keys.
        /// </returns>
        /// <remarks>
        ///     A stable insertion sort, deliberately: a house has a handful of rooms, so the cost is
        ///     irrelevant next to the allocation and instability of a LINQ sort, and exact-duplicate keys
        ///     keep their input order instead of acquiring an arbitrary one. See the type remarks for what
        ///     an exact duplicate means.
        /// </remarks>
        public static int[] Assign(IReadOnlyList<RoomOrderKey> keys)
        {
            if (keys == null || keys.Count == 0)
                return Array.Empty<int>();

            var order = new int[keys.Count];
            for (var i = 0; i < order.Length; i++)
                order[i] = i;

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

            var result = new int[order.Length];
            for (var i = 0; i < order.Length; i++)
                result[order[i]] = i;

            return result;
        }
    }
}
