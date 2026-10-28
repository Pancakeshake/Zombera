using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Corner (L) run geometry for <see cref="CityCommercialBlockLayoutPlanner"/>.
    ///     A corner has two store bands that cross at the block corner: the primary
    ///     run along the street edge and the secondary run along the perpendicular
    ///     edge. They must meet edge-to-edge there — sharing exactly one boundary and
    ///     no area — or the last primary store lot and the first secondary one are
    ///     emitted on top of each other.
    /// </summary>
    public static partial class CityCommercialBlockLayoutPlanner
    {
        private struct CornerPair
        {
            public Run Primary;
            public Run Secondary;
            public BlockFace SecondFace;
        }

        /// <summary>
        ///     Two runs meeting at one end of the primary street edge. Door faces
        ///     point inward toward the parking courtyard (lot centre), while
        ///     <see cref="CornerPair.SecondFace"/> stays on the street edge for
        ///     walkway/parking insets.
        /// </summary>
        private static CornerPair CornerRuns(Rect block, BlockFace face, bool leftSide)
        {
            var inwardPrimary = OppositeFace(face);
            switch (face)
            {
                case BlockFace.South:
                    if (leftSide)
                        return new CornerPair
                        {
                            Primary = HorizontalRun(inwardPrimary, block, block.xMin + Walkway, block.yMin + Walkway, block.width - Walkway, true),
                            Secondary = VerticalRun(OppositeFace(BlockFace.West), block, CornerStartLow(block.yMin), block.xMin + Walkway, CornerRunLength(block.height), true),
                            SecondFace = BlockFace.West
                        };
                    return new CornerPair
                    {
                        Primary = HorizontalRun(inwardPrimary, block, block.xMax - Walkway, block.yMin + Walkway, block.width - Walkway, false),
                        Secondary = VerticalRun(OppositeFace(BlockFace.East), block, CornerStartLow(block.yMin), block.xMax - Walkway - StoreBandSpan, CornerRunLength(block.height), true),
                        SecondFace = BlockFace.East
                    };

                case BlockFace.North:
                    if (leftSide)
                        return new CornerPair
                        {
                            Primary = HorizontalRun(inwardPrimary, block, block.xMin + Walkway, block.yMax - Walkway - StoreBandSpan, block.width - Walkway, true),
                            Secondary = VerticalRun(OppositeFace(BlockFace.West), block, CornerStartHigh(block.yMax), block.xMin + Walkway, CornerRunLength(block.height), false),
                            SecondFace = BlockFace.West
                        };
                    return new CornerPair
                    {
                        Primary = HorizontalRun(inwardPrimary, block, block.xMax - Walkway, block.yMax - Walkway - StoreBandSpan, block.width - Walkway, false),
                        Secondary = VerticalRun(OppositeFace(BlockFace.East), block, CornerStartHigh(block.yMax), block.xMax - Walkway - StoreBandSpan, CornerRunLength(block.height), false),
                        SecondFace = BlockFace.East
                    };

                case BlockFace.West:
                    if (leftSide)
                        return new CornerPair
                        {
                            Primary = VerticalRun(inwardPrimary, block, block.yMin + Walkway, block.xMin + Walkway, block.height - Walkway, true),
                            Secondary = HorizontalRun(OppositeFace(BlockFace.South), block, CornerStartLow(block.xMin), block.yMin + Walkway, CornerRunLength(block.width), true),
                            SecondFace = BlockFace.South
                        };
                    return new CornerPair
                    {
                        Primary = VerticalRun(inwardPrimary, block, block.yMax - Walkway, block.xMin + Walkway, block.height - Walkway, false),
                        Secondary = HorizontalRun(OppositeFace(BlockFace.North), block, CornerStartLow(block.xMin), block.yMax - Walkway - StoreBandSpan, CornerRunLength(block.width), true),
                        SecondFace = BlockFace.North
                    };

                default:
                    if (leftSide)
                        return new CornerPair
                        {
                            Primary = VerticalRun(inwardPrimary, block, block.yMin + Walkway, block.xMax - Walkway - StoreBandSpan, block.height - Walkway, true),
                            Secondary = HorizontalRun(OppositeFace(BlockFace.South), block, CornerStartHigh(block.xMax), block.yMin + Walkway, CornerRunLength(block.width), false),
                            SecondFace = BlockFace.South
                        };
                    return new CornerPair
                    {
                        Primary = VerticalRun(inwardPrimary, block, block.yMax - Walkway, block.xMax - Walkway - StoreBandSpan, block.height - Walkway, false),
                        Secondary = HorizontalRun(OppositeFace(BlockFace.North), block, CornerStartHigh(block.xMax), block.yMax - Walkway - StoreBandSpan, CornerRunLength(block.width), false),
                        SecondFace = BlockFace.North
                    };
            }
        }

        /// <summary>
        ///     Secondary-run start on the block's low side. It is the primary band's
        ///     far edge (walkway + 12.7 m store band), evaluated with the same
        ///     left-to-right float additions the band itself uses, so the two lots
        ///     share one boundary exactly instead of overlapping by the 0.35 m tail.
        /// </summary>
        private static float CornerStartLow(float low) => low + Walkway + StoreBandSpan;

        /// <summary>Secondary-run start on the block's high side — the primary band's far edge.</summary>
        private static float CornerStartHigh(float high) => high - Walkway - StoreBandSpan;

        /// <summary>Remaining cross length after the primary band has taken its corner.</summary>
        private static float CornerRunLength(float cross) => cross - Walkway - StoreBandSpan;

        /// <summary>Sliver width the float pass may trim; a real band overlap is 0.35 m.</summary>
        private const float SliverOverlapMeters = 1e-3f;

        /// <summary>
        ///     Removes ulp-scale overlaps left where two lots share a boundary. Packing
        ///     computes a slot's far edge as <c>(start + used) + width</c> while the next
        ///     slot's near edge is <c>start + (used + width)</c>, and a centered row then
        ///     adds the same offset to each rect; at large world coordinates those forms
        ///     can differ by one ulp. A 6e-5 m sliver across a 12.7 m band already reads
        ///     as 7.7e-4 m² — above the 1e-4 m² disjointness threshold — so the shared
        ///     edges are snapped after the plan is built. Only slivers (≤ 1 mm) are
        ///     trimmed; the 0.35 m band overlap this fix removes is far above that, so a
        ///     regression cannot be hidden by this pass.
        /// </summary>
        private static void TrimStoreLotSlivers(Plan plan)
        {
            for (var j = 1; j < plan.StoreLots.Count; j++)
            {
                for (var i = 0; i < j; i++)
                    plan.StoreLots[j].Rect = TrimSliver(plan.StoreLots[i].Rect, plan.StoreLots[j].Rect);
            }
        }

        /// <summary>
        ///     Snaps <paramref name="b"/> off <paramref name="a"/> when the two share a
        ///     boundary within <see cref="SliverOverlapMeters"/>; otherwise returns
        ///     <paramref name="b"/> untouched. Trimming the later lot only shrinks it,
        ///     so it cannot create a new overlap with an earlier one.
        /// </summary>
        private static Rect TrimSliver(Rect a, Rect b)
        {
            var xOverlap = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            var yOverlap = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            if (xOverlap <= 0f || yOverlap <= 0f)
                return b;

            if (xOverlap <= yOverlap)
            {
                if (xOverlap > SliverOverlapMeters)
                    return b;
                return b.center.x >= a.center.x
                    ? Rect.MinMaxRect(a.xMax, b.yMin, b.xMax, b.yMax)
                    : Rect.MinMaxRect(b.xMin, b.yMin, a.xMin, b.yMax);
            }

            if (yOverlap > SliverOverlapMeters)
                return b;
            return b.center.y >= a.center.y
                ? Rect.MinMaxRect(b.xMin, a.yMax, b.xMax, b.yMax)
                : Rect.MinMaxRect(b.xMin, b.yMin, b.xMax, a.yMin);
        }
    }
}
