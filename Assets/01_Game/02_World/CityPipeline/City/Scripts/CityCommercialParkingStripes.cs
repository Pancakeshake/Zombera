using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Emits thin white-paint <see cref="LotSubZone"/> rects for commercial
    ///     carpark stall lines. Horizontal banks are double-loaded (face both
    ///     ways across an aisle) and shortened so side vertical banks + drive
    ///     lanes stay clear. Stalls stay open on the drive-in side.
    /// </summary>
    public static partial class CityCommercialParkingStripes
    {
        public const float StallWidthMeters = 3.5f;
        public const float StripeWidthMeters = 0.55f;
        public const float StallDepthMeters = 5.2f;
        public const float AisleWidthMeters = 6f;
        public const float EdgeMarginMeters = 0.4f;
        public const float MinParkingSpanMeters = 12f;

        /// <summary>
        ///     Gap between the ends of horizontal stall rows and the vertical
        ///     side banks so cars can turn / drive between them.
        /// </summary>
        private const float SideDriveGapMeters = 3.5f;

        /// <summary>
        ///     Smallest stripe dimension still worth emitting. A merged mesh
        ///     builder will happily produce degenerate quads, so this guard stays
        ///     at the source rather than at the mesh.
        /// </summary>
        public const float MinStripeMeters = 0.05f;

        /// <summary>
        ///     One stall row: the band its stalls occupy, which way they nose, and how many fit.
        ///     Rows are the single source both the stripes and the parked cars derive from.
        /// </summary>
        private readonly struct StallRow
        {
            public readonly Rect Row;
            public readonly BlockFace Facing;
            public readonly int StallCount;

            public StallRow(Rect row, BlockFace facing, int stallCount)
            {
                Row = row;
                Facing = facing;
                StallCount = stallCount;
            }
        }

        /// <summary>
        ///     Collects stall dividers + a single head-end stop line (building /
        ///     kerb side) as raw world-space XZ rects. The aisle side stays open
        ///     so cars can drive in.
        ///     <para>
        ///     This is the core entry point, and the one to use for rendering.
        ///     Stripes are <see cref="StripeWidthMeters"/> m wide against a
        ///     splatmap texel of roughly 1.95 m, so they cannot be resolved by an
        ///     alphamap — they have to become geometry.
        ///     </para>
        /// </summary>
        public static void AppendStripeRects(
            Rect parking, BlockFace carFacing, List<Rect> rects,
            IReadOnlyList<Rect> extraExcludedCorridors = null)
        {
            if (rects == null)
                return;
            if (parking.width < MinParkingSpanMeters || parking.height < MinParkingSpanMeters)
                return;

            var corridors = ResolveExcludedCorridors(parking, carFacing, extraExcludedCorridors);
            var rows = new List<StallRow>(16);
            CollectStallRows(parking, carFacing, rows);
            for (var i = 0; i < rows.Count; i++)
            {
                AppendDividersFiltered(rows[i].Row, rows[i].Facing, rows[i].StallCount, corridors, rects);
                AppendHeadLineFiltered(rows[i].Row, rows[i].Facing, rows[i].StallCount, corridors, rects);
            }

            for (var c = 0; c < corridors.Count; c++)
                AppendCrossingZebraRects(corridors[c], carFacing, rects);
        }

        /// <summary>
        ///     The same stall rows <see cref="AppendStripeRects"/> paints, emitted as one centre
        ///     position per stall. A car placed at a slot and yawed to <see cref="ParkingStall.NoseXZ"/>
        ///     sits between the two dividers that bracket it, because both come from one row maths.
        ///     Stalls overlapping a reserved pedestrian crossing corridor are omitted before emission.
        /// </summary>
        public static void AppendStallSlots(
            Rect parking, BlockFace carFacing, List<ParkingStall> stalls,
            IReadOnlyList<Rect> extraExcludedCorridors = null)
        {
            if (stalls == null)
                return;
            if (parking.width < MinParkingSpanMeters || parking.height < MinParkingSpanMeters)
                return;

            var corridors = ResolveExcludedCorridors(parking, carFacing, extraExcludedCorridors);
            var rows = new List<StallRow>(16);
            CollectStallRows(parking, carFacing, rows);
            for (var i = 0; i < rows.Count; i++)
                AppendRowStalls(rows[i], corridors, stalls);
        }

        /// <summary>
        ///     Single source of stall geometry — the ordered row list that both the paint and the
        ///     parked cars are derived from. Emission order is the order the stripes have always
        ///     used (facing bank first, then left bank, then right bank).
        /// </summary>
        private static void CollectStallRows(Rect parking, BlockFace carFacing, List<StallRow> rows)
        {
            AppendFacingRows(parking, carFacing, rows);
            AppendSideRows(parking, carFacing, rows);
        }

        /// <summary>
        ///     Legacy alphamap path: the same stripes as
        ///     <see cref="AppendStripeRects"/>, wrapped in <see cref="LotSubZone"/>s
        ///     for <see cref="CityLotTerrainPainter"/>. A stripe is ~3.5x narrower
        ///     than one splatmap texel, so this cannot actually resolve them —
        ///     retained as a fallback for callers with no mesh path.
        /// </summary>
        public static void AppendStripes(
            Rect parking, BlockFace carFacing, int stripeLayer, List<LotSubZone> zones)
        {
            if (zones == null || stripeLayer < 0)
                return;

            var rects = new List<Rect>(64);
            AppendStripeRects(parking, carFacing, rects);
            for (var i = 0; i < rects.Count; i++)
            {
                zones.Add(new LotSubZone
                {
                    TextureLayerIndex = stripeLayer,
                    Bounds = rects[i],
                    HeightOffset = 0.02f,
                    DisplayName = "ParkingStripe",
                    Sharp = true
                });
            }
        }

        /// <summary>
        ///     Double-loaded horizontal rows: each aisle has stalls facing the
        ///     storefront and an opposing row facing the other way. Rows are
        ///     shortened so they don't collide with the vertical side banks.
        /// </summary>
        private static void AppendFacingRows(
            Rect parking, BlockFace carFacing, List<StallRow> rows)
        {
            var faceNS = IsNorthSouth(carFacing);
            // Leave the side strips for vertical banks + a drive gap.
            var sideClear = StallDepthMeters + SideDriveGapMeters;
            var lane = InsetAlong(parking, carFacing, sideClear);
            var along = faceNS ? lane.width : lane.height;
            var cross = faceNS ? lane.height : lane.width;
            if (along < StallWidthMeters + EdgeMarginMeters * 2f || cross < StallDepthMeters)
                return;

            var stallCount = CountStalls(along);
            // Pair = nose-in toward store + nose-in opposite, sharing one aisle.
            var pairPitch = StallDepthMeters * 2f + AisleWidthMeters;
            var maxPairs = Mathf.Max(1, Mathf.FloorToInt((cross + AisleWidthMeters) / pairPitch));

            for (var pair = 0; pair < maxPairs; pair++)
            {
                var pairStart = pair * pairPitch;
                if (pairStart + StallDepthMeters > cross - EdgeMarginMeters)
                    break;

                // Row A — faces the primary store frontage.
                if (TryBuildStallRow(lane, carFacing, pairStart, StallDepthMeters, out var rowA))
                    rows.Add(new StallRow(rowA, carFacing, stallCount));

                // Row B — faces the opposite way (up/down double-load across aisle).
                var oppositeOffset = pairStart + StallDepthMeters + AisleWidthMeters;
                if (oppositeOffset + StallDepthMeters > cross - EdgeMarginMeters)
                    continue;

                var oppositeFace = Opposite(carFacing);
                if (TryBuildStallRow(lane, carFacing, oppositeOffset, StallDepthMeters, out var rowB))
                    rows.Add(new StallRow(rowB, oppositeFace, stallCount));
            }
        }

        /// <summary>
        ///     Vertical banks along the left/right edges, facing into the lot.
        /// </summary>
        private static void AppendSideRows(
            Rect parking, BlockFace carFacing, List<StallRow> rows)
        {
            var left = carFacing is BlockFace.South or BlockFace.North
                ? BlockFace.West
                : BlockFace.South;
            var right = Opposite(left);

            AppendSideRowBank(parking, left, carFacing, rows);
            AppendSideRowBank(parking, right, carFacing, rows);
        }

        private static void AppendSideRowBank(
            Rect parking, BlockFace sideFacing, BlockFace primaryFacing,
            List<StallRow> rows)
        {
            var alongSide = IsNorthSouth(primaryFacing) ? parking.height : parking.width;
            var crossSide = IsNorthSouth(primaryFacing) ? parking.width : parking.height;
            if (alongSide < MinParkingSpanMeters || crossSide < StallDepthMeters * 2f + AisleWidthMeters)
                return;

            // Clear the first horizontal pair so side banks start deeper in the lot.
            var insetFromPrimary = StallDepthMeters * 2f + AisleWidthMeters;
            if (!TryBuildSideBankRect(parking, sideFacing, primaryFacing, insetFromPrimary,
                    StallDepthMeters, out var bank))
                return;

            var along = IsNorthSouth(sideFacing) ? bank.width : bank.height;
            if (along < StallWidthMeters + EdgeMarginMeters * 2f)
                return;

            var stallCount = CountStalls(along);
            rows.Add(new StallRow(bank, sideFacing, stallCount));
        }

        /// <summary>
        ///     Shrinks the parking rect on the sides perpendicular to
        ///     <paramref name="primaryFacing"/> so horizontal rows leave room
        ///     for vertical banks and drive-through gaps.
        /// </summary>
        private static Rect InsetAlong(Rect parking, BlockFace primaryFacing, float clear)
        {
            if (IsNorthSouth(primaryFacing))
            {
                if (parking.width <= clear * 2f + StallWidthMeters)
                    return parking;
                return Rect.MinMaxRect(
                    parking.xMin + clear, parking.yMin,
                    parking.xMax - clear, parking.yMax);
            }

            if (parking.height <= clear * 2f + StallWidthMeters)
                return parking;
            return Rect.MinMaxRect(
                parking.xMin, parking.yMin + clear,
                parking.xMax, parking.yMax - clear);
        }

        private static bool TryBuildStallRow(
            Rect parking, BlockFace carFacing, float insetFromStore, float depth, out Rect row)
        {
            row = default;
            if (depth < 1f)
                return false;

            row = carFacing switch
            {
                BlockFace.South => Rect.MinMaxRect(
                    parking.xMin, parking.yMin + insetFromStore,
                    parking.xMax, parking.yMin + insetFromStore + depth),
                BlockFace.North => Rect.MinMaxRect(
                    parking.xMin, parking.yMax - insetFromStore - depth,
                    parking.xMax, parking.yMax - insetFromStore),
                BlockFace.West => Rect.MinMaxRect(
                    parking.xMin + insetFromStore, parking.yMin,
                    parking.xMin + insetFromStore + depth, parking.yMax),
                _ => Rect.MinMaxRect(
                    parking.xMax - insetFromStore - depth, parking.yMin,
                    parking.xMax - insetFromStore, parking.yMax)
            };
            return row.width >= 1f && row.height >= 1f;
        }

        private static bool TryBuildSideBankRect(
            Rect parking, BlockFace sideFacing, BlockFace primaryFacing,
            float clearPrimary, float depth, out Rect bank)
        {
            bank = default;
            var core = primaryFacing switch
            {
                BlockFace.South => Rect.MinMaxRect(
                    parking.xMin, parking.yMin + clearPrimary, parking.xMax, parking.yMax),
                BlockFace.North => Rect.MinMaxRect(
                    parking.xMin, parking.yMin, parking.xMax, parking.yMax - clearPrimary),
                BlockFace.West => Rect.MinMaxRect(
                    parking.xMin + clearPrimary, parking.yMin, parking.xMax, parking.yMax),
                _ => Rect.MinMaxRect(
                    parking.xMin, parking.yMin, parking.xMax - clearPrimary, parking.yMax)
            };

            if (core.width < StallDepthMeters || core.height < MinParkingSpanMeters * 0.5f)
                return false;

            return TryBuildStallRow(core, sideFacing, 0f, depth, out bank);
        }

        /// <summary>
        ///     One slot per stall, at the midpoint between the two dividers that bracket it. Shares
        ///     <c>step</c>, <c>EdgeMarginMeters</c> and the along-axis sense with
        ///     <see cref="AppendDividers"/>, so the slot is centred in its bay by construction and
        ///     cannot drift from the paint.
        /// </summary>
        private static void AppendRowStalls(in StallRow row, List<Rect> corridors, List<ParkingStall> stalls)
        {
            if (row.StallCount <= 0)
                return;

            var faceNS = IsNorthSouth(row.Facing);
            var along = faceNS ? row.Row.width : row.Row.height;
            var usable = along - EdgeMarginMeters * 2f;
            if (usable <= 0f)
                return;

            var step = usable / row.StallCount;
            for (var i = 0; i < row.StallCount; i++)
            {
                var bayRect = BuildIndividualStallRect(row.Row, faceNS, step, i);
                if (StallOverlapsAnyCorridor(bayRect, corridors))
                    continue;
                stalls.Add(new ParkingStall(bayRect.center, row.Facing));
            }
        }

        private static Rect BuildIndividualStallRect(Rect row, bool faceNS, float step, int index)
        {
            var t0 = EdgeMarginMeters + index * step;
            var t1 = t0 + step;
            return faceNS
                ? Rect.MinMaxRect(row.xMin + t0, row.yMin, row.xMin + t1, row.yMax)
                : Rect.MinMaxRect(row.xMin, row.yMin + t0, row.xMax, row.yMin + t1);
        }

        private static void AppendDividersFiltered(
            Rect row, BlockFace carFacing, int stallCount, List<Rect> corridors, List<Rect> rects)
        {
            var faceNS = IsNorthSouth(carFacing);
            var along = faceNS ? row.width : row.height;
            var usable = along - EdgeMarginMeters * 2f;
            var step = usable / stallCount;
            var half = StripeWidthMeters * 0.5f;

            var active = new bool[stallCount];
            for (var i = 0; i < stallCount; i++)
                active[i] = !StallOverlapsAnyCorridor(BuildIndividualStallRect(row, faceNS, step, i), corridors);

            for (var i = 0; i <= stallCount; i++)
            {
                var leftActive = i > 0 && active[i - 1];
                var rightActive = i < stallCount && active[i];
                if (!leftActive && !rightActive)
                    continue;

                var t = EdgeMarginMeters + i * step;
                if (faceNS)
                {
                    var x = row.xMin + t;
                    AddStripe(Rect.MinMaxRect(x - half, row.yMin, x + half, row.yMax), rects);
                }
                else
                {
                    var z = row.yMin + t;
                    AddStripe(Rect.MinMaxRect(row.xMin, z - half, row.xMax, z + half), rects);
                }
            }
        }

        /// <summary>
        ///     Single stop line at the nose of each active stall. Opposite edge stays open; reserved
        ///     pedestrian crossing corridors stay completely unpainted by bay stop lines.
        /// </summary>
        private static void AppendHeadLineFiltered(
            Rect row, BlockFace carFacing, int stallCount, List<Rect> corridors, List<Rect> rects)
        {
            var faceNS = IsNorthSouth(carFacing);
            var along = faceNS ? row.width : row.height;
            var usable = along - EdgeMarginMeters * 2f;
            if (usable <= 0f || stallCount <= 0)
                return;

            var step = usable / stallCount;
            var half = StripeWidthMeters * 0.5f;
            for (var i = 0; i < stallCount; i++)
            {
                var bay = BuildIndividualStallRect(row, faceNS, step, i);
                if (StallOverlapsAnyCorridor(bay, corridors))
                    continue;

                switch (carFacing)
                {
                    case BlockFace.South:
                        AddStripe(Rect.MinMaxRect(bay.xMin, bay.yMin - half, bay.xMax, bay.yMin + half), rects);
                        break;
                    case BlockFace.North:
                        AddStripe(Rect.MinMaxRect(bay.xMin, bay.yMax - half, bay.xMax, bay.yMax + half), rects);
                        break;
                    case BlockFace.West:
                        AddStripe(Rect.MinMaxRect(bay.xMin - half, bay.yMin, bay.xMin + half, bay.yMax), rects);
                        break;
                    default:
                        AddStripe(Rect.MinMaxRect(bay.xMax - half, bay.yMin, bay.xMax + half, bay.yMax), rects);
                        break;
                }
            }
        }

        private static int CountStalls(float alongMeters)
        {
            var usable = alongMeters - EdgeMarginMeters * 2f;
            return Mathf.Max(1, Mathf.FloorToInt(usable / StallWidthMeters));
        }

        private static bool IsNorthSouth(BlockFace face) =>
            face is BlockFace.North or BlockFace.South;

        private static BlockFace Opposite(BlockFace face) => face switch
        {
            BlockFace.South => BlockFace.North,
            BlockFace.North => BlockFace.South,
            BlockFace.West => BlockFace.East,
            _ => BlockFace.West
        };

        private static void AddStripe(Rect bounds, List<Rect> rects)
        {
            if (bounds.width < MinStripeMeters || bounds.height < MinStripeMeters)
                return;

            rects.Add(bounds);
        }
    }
}
