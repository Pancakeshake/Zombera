using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // A component link follows the town's grid instead of cutting one diagonal across blocks.
    public static partial class CityLotFlow
    {
        /// <summary>
        ///     A component link is two grid streets, not one diagonal across the blocks. The corner
        ///     follows the town's own block axes; the orientation that crosses fewer blocks wins.
        /// </summary>
        private static void AddGridLink(List<CityNamedArea> blocks,
            List<(Vector2 A, Vector2 B, bool Bridge)> links, Vector2 a, Vector2 b, TownInput input)
        {
            var corner = GridLinkCorner(blocks, a, b, input);
            if (Vector2.Distance(corner, a) < 2f || Vector2.Distance(corner, b) < 2f)
            {
                links.Add((a, b, LinkNeedsBridge(a, b, input)));
                return;
            }

            links.Add((a, corner, LinkNeedsBridge(a, corner, input)));
            links.Add((corner, b, LinkNeedsBridge(corner, b, input)));
        }

        // A link the dangling-link rule removes (a spur over 150 m to a shore run) must not cost a block.
        private static void DropBlocksUnderLinks(List<CityNamedArea> blocks, List<RoadPolyline> roads,
            int first)
        {
            // The road list keeps the doomed link for now: it can be the only street of a block beside it.
            var kept = new List<RoadPolyline>(roads);
            DropDanglingLinks(kept);
            var links = new List<(Vector2 A, Vector2 B, bool Bridge)>();
            for (var r = first; r < kept.Count; r++)
                links.Add((kept[r].pointsXZ[0], kept[r].pointsXZ[1], false));
            DropBlocksCrossed(blocks, links);
        }

        private static Vector2 GridLinkCorner(List<CityNamedArea> blocks, Vector2 a, Vector2 b,
            TownInput input)
        {
            if (blocks == null || blocks.Count == 0)
                return b;
            var outline = blocks[0].outlineXZ;
            if (outline == null || outline.Length < 2)
                return b;
            var u = (outline[1] - outline[0]).normalized;
            var v = new Vector2(-u.y, u.x);
            var firstAlongU = a + u * Vector2.Dot(b - a, u);
            var firstAlongV = a + v * Vector2.Dot(b - a, v);
            var uFirst = GridLinkCrossings(blocks, a, firstAlongU, b) <=
                         GridLinkCrossings(blocks, a, firstAlongV, b);
            var corner = uFirst ? firstAlongU : firstAlongV;
            if (LegsClear(a, corner, b, input))
                return corner;
            // The join tested the straight line only; a leg of the dogleg can run out over the bay.
            var other = uFirst ? firstAlongV : firstAlongU;
            var straight = ClearLink(a, b, input, false) && LegKept(a, b, input);
            if (LegsClear(a, other, b, input) && (!straight ||
                    GridLinkCrossings(blocks, a, other, b) <= GridLinkCrossings(blocks, a, b, b)))
                return other;
            return straight ? b : corner;
        }

        // The link ends may sit on a waterline cell (a shore run), so only the corner end is tested.
        private static bool LegsClear(Vector2 a, Vector2 corner, Vector2 b, TownInput input) =>
            input.Field?.WorldHeights == null ||
            ClearLink(a, corner, input, false) && ClearLink(b, corner, input, false) &&
            LegKept(a, corner, input) && LegKept(corner, b, input);

        // The water trim that follows the plan cuts a leg that is wet away from its ends; a bridge is exempt.
        private static bool LegKept(Vector2 a, Vector2 b, TownInput input) =>
            LinkNeedsBridge(a, b, input) || CityGroundModel.KeepsLink(a, b, input.Water?.SourcePlan);

        // A pair is worth linking only when the dogleg it would get outlives the water trim.
        private static bool LinkKept(List<CityNamedArea> blocks, Vector2 a, Vector2 b, TownInput input)
        {
            var corner = GridLinkCorner(blocks, a, b, input);
            return LegKept(a, corner, input) && LegKept(corner, b, input);
        }

        private static int GridLinkCrossings(List<CityNamedArea> blocks, Vector2 a, Vector2 corner,
            Vector2 b)
        {
            var crossings = 0;
            for (var i = 0; i < blocks.Count; i++)
            {
                var outline = blocks[i].outlineXZ;
                if (SegmentCrosses(a, corner, outline) || SegmentCrosses(corner, b, outline))
                    crossings++;
            }

            return crossings;
        }
    }
}
