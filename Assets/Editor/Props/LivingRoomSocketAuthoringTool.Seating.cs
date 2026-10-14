#if UNITY_EDITOR
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The SEATING half of the living-room socket authoring: where a sofa's seats are, worked out from its own
    ///     surface rather than from its bounds.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE QUESTION IS NOT "WHERE IS THE MIDDLE OF THE SOFA". A socket that a cushion is mated onto has to
    ///     land at the SEAT SURFACE, on the plane the BACKREST starts from, and in the middle of one SEAT. None of
    ///     those three is derivable from the bounds, and the third is not even a property of the outline — it is
    ///     the count of cushions the piece was modelled with.
    ///     </para>
    ///     <para>
    ///     THE BACK IS FOUND BY HEIGHT, NOT BY CONVENTION, AND THAT IS THE POINT OF THIS FILE. The palette stores
    ///     a per-prop <c>frontIsNegativeZ</c>, and on this pack every sofa is stored with it CLEAR while the
    ///     geometry says the opposite: measured, a sofa's seat and the backrest are at opposite Z ends, and it is
    ///     the BACKREST end that is tall. The two Z ends of a sofa are therefore told apart by comparing how high
    ///     the geometry gets at each — measured within the CENTRAL run, because an arm is tall and runs the whole
    ///     depth, so a comparison that included the arms would find both ends equally tall and answer nothing.
    ///     </para>
    /// </remarks>
    public static partial class LivingRoomSocketAuthoringTool
    {
        /// <summary>How far above the seat a surface has to rise before it counts as the backrest.</summary>
        /// <remarks>
        ///     120 mm. Lower and a thick seat cushion's own crown reads as the back; higher and a low-backed sofa
        ///     has no backrest at all and the socket ends up in the middle of the seat.
        /// </remarks>
        private const float SeatRise = 0.12f;

        /// <summary>One person's share of a sofa's run, used to turn a measured span into a seat count.</summary>
        /// <remarks>
        ///     0.60 m. Measured against the pack: a 2.147 m three-cushion sofa has a 1.85 m span between its arms
        ///     and comes out at exactly three, and the 0.80 m armchair comes out at one.
        /// </remarks>
        private const float SeatWidth = 0.60f;

        private const int MaxSeats = 4;
        private const float EndBandFraction = 0.12f;
        private const float FrontBandFraction = 0.30f;

        /// <summary>The middle half of the run, which is seat rather than arm on every piece in this pack.</summary>
        private static void CentralBand(in Bounds bounds, out float lowX, out float highX)
        {
            lowX = bounds.min.x + bounds.size.x * 0.25f;
            highX = bounds.min.x + bounds.size.x * 0.75f;
        }

        /// <summary>Where a sofa's seats are, in its own local frame.</summary>
        public readonly struct SeatPlan
        {
            /// <summary>True when the BACKREST is at local +Z, so the sofa faces local -Z.</summary>
            public readonly bool BackAtPlusZ;

            /// <summary>The seat surface's height above the prefab origin.</summary>
            public readonly float SeatY;

            /// <summary>The Z at which the backrest starts, which is where a cushion's back belongs.</summary>
            public readonly float BackZ;

            public readonly float SpanMinX;
            public readonly float SpanMaxX;

            /// <summary>How many seats the piece was modelled with.</summary>
            public readonly int Count;

            public SeatPlan(bool backAtPlusZ, float seatY, float backZ, float minX, float maxX, int count)
            {
                BackAtPlusZ = backAtPlusZ;
                SeatY = seatY;
                BackZ = backZ;
                SpanMinX = minX;
                SpanMaxX = maxX;
                Count = count;
            }

            public float Span => SpanMaxX - SpanMinX;

            /// <summary>The middle of seat <paramref name="index" />, along the run.</summary>
            public float SeatCentreX(int index) =>
                SpanMinX + Span * (index + 0.5f) / Mathf.Max(1, Count);

            /// <summary>The seat socket's rotation: forward points OUT of the seat, into the room.</summary>
            public Quaternion SocketRotation =>
                Quaternion.LookRotation(BackAtPlusZ ? Vector3.back : Vector3.forward, Vector3.up);
        }

        /// <summary>Works out a sofa's seats, or returns false when the piece is not a seat at all.</summary>
        public static bool TrySeatPlan(PropSurfaceMap map, out SeatPlan plan)
        {
            plan = default;
            if (map.Bounds.size.z < 0.25f || map.Bounds.size.x < 0.30f)
                return false;

            var backAtPlusZ = TallerEndIsPlusZ(map);
            if (!TrySeatHeight(map, backAtPlusZ, out var seatY))
                return false;

            var backZ = BackPlane(map, backAtPlusZ, seatY);
            if (float.IsNaN(backZ))
                return false;

            if (!TrySeatSpan(map, backAtPlusZ, seatY, backZ, out var minX, out var maxX))
                return false;

            var count = Mathf.Clamp(Mathf.RoundToInt((maxX - minX) / SeatWidth), 1, MaxSeats);
            plan = new SeatPlan(backAtPlusZ, seatY, backZ, minX, maxX, count);
            return true;
        }

        /// <summary>True when the geometry at the +Z end rises higher than at the -Z end, arms excluded.</summary>
        private static bool TallerEndIsPlusZ(PropSurfaceMap map)
        {
            var band = map.Bounds.size.z * EndBandFraction;
            var minZ = map.Bounds.min.z;
            var maxZ = map.Bounds.max.z;
            CentralBand(map.Bounds, out var lowX, out var highX);

            var atMin = float.NaN;
            var atMax = float.NaN;

            for (var row = 0; row < map.Cells; row++)
            {
                var height = RowMaxInBand(map, row, lowX, highX);
                if (float.IsNaN(height))
                    continue;

                var z = map.RowZ(row);
                if (z <= minZ + band)
                    atMin = float.IsNaN(atMin) ? height : Mathf.Max(atMin, height);
                if (z >= maxZ - band)
                    atMax = float.IsNaN(atMax) ? height : Mathf.Max(atMax, height);
            }

            return atMax > atMin;
        }

        /// <summary>The height of the seat's own leading edge, taken from the front of the piece.</summary>
        private static bool TrySeatHeight(PropSurfaceMap map, bool backAtPlusZ, out float seatY)
        {
            var band = map.Bounds.size.z * FrontBandFraction;
            var frontZ = backAtPlusZ ? map.Bounds.min.z : map.Bounds.max.z;
            var inward = backAtPlusZ ? 1f : -1f;

            CentralBand(map.Bounds, out var lowX, out var highX);
            seatY = float.NaN;

            for (var row = 0; row < map.Cells; row++)
            {
                var fromFront = (map.RowZ(row) - frontZ) * inward;
                if (fromFront < 0f || fromFront > band)
                    continue;

                var height = RowMaxInBand(map, row, lowX, highX);
                if (float.IsNaN(height))
                    continue;

                seatY = float.IsNaN(seatY) ? height : Mathf.Max(seatY, height);
            }

            return !float.IsNaN(seatY);
        }

        /// <summary>The Z the backrest starts from: the last row, walking in from the front, that is still seat.</summary>
        private static float BackPlane(PropSurfaceMap map, bool backAtPlusZ, float seatY)
        {
            CentralBand(map.Bounds, out var lowX, out var highX);
            var rise = seatY + SeatRise;
            var cell = map.Bounds.size.z / map.Cells;

            for (var i = 0; i < map.Cells; i++)
            {
                var row = backAtPlusZ ? i : map.Cells - 1 - i;
                var height = RowMaxInBand(map, row, lowX, highX);
                if (float.IsNaN(height) || height <= rise)
                    continue;

                // A cell back toward the front, so the plane sits ON the seat side of the rise rather than
                // inside the backrest by one cell.
                return map.RowZ(row) + (backAtPlusZ ? -cell : cell);
            }

            return float.NaN;
        }

        /// <summary>
        ///     The run between the arms, measured just in front of the backrest — the one line of the plan where
        ///     the arms are certainly present and the seat is certainly between them.
        /// </summary>
        private static bool TrySeatSpan(PropSurfaceMap map, bool backAtPlusZ, float seatY, float backZ,
            out float minX, out float maxX)
        {
            minX = float.MaxValue;
            maxX = float.MinValue;

            // Anything above this is an arm or the backrest; anything below is the plinth or the floor.
            var low = seatY - 0.10f;
            var high = seatY + SeatRise;
            var cell = map.Bounds.size.z / map.Cells;
            var z = backZ + (backAtPlusZ ? -cell : cell);

            for (var col = 0; col < map.Cells; col++)
            {
                var height = ColumnMaxNearZ(map, col, z, cell * 1.5f);
                if (float.IsNaN(height) || height < low || height > high)
                    continue;

                var x = map.ColumnX(col);
                minX = Mathf.Min(minX, x);
                maxX = Mathf.Max(maxX, x);
            }

            return maxX > minX;
        }

        /// <summary>The highest surface in one column, over a short window of Z either side of a point.</summary>
        private static float ColumnMaxNearZ(PropSurfaceMap map, int col, float z, float halfWindow)
        {
            var best = float.NaN;

            for (var row = 0; row < map.Cells; row++)
            {
                if (Mathf.Abs(map.RowZ(row) - z) > halfWindow)
                    continue;

                var height = map.Height(col, row);
                if (float.IsNaN(height))
                    continue;

                best = float.IsNaN(best) ? height : Mathf.Max(best, height);
            }

            return best;
        }

        /// <summary>The highest surface in one row, over the central band of the run.</summary>
        private static float RowMaxInBand(PropSurfaceMap map, int row, float lowX, float highX)
        {
            var best = float.NaN;

            for (var col = 0; col < map.Cells; col++)
            {
                var x = map.ColumnX(col);
                if (x < lowX || x > highX)
                    continue;

                var height = map.Height(col, row);
                if (float.IsNaN(height))
                    continue;

                best = float.IsNaN(best) ? height : Mathf.Max(best, height);
            }

            return best;
        }
    }
}
#endif
