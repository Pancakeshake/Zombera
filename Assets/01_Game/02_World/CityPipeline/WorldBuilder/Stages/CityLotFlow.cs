using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Stage 17-19 town lot flow: the pad filter, the dry/water block trim, denser residential lots
    ///     and the edge blocks that give a town back the lots the trim, the river belt and the steep
    ///     ground took. Shared by the WorldBuilder stages and the offline map review.
    /// </summary>
    public static partial class CityLotFlow
    {
        private const float EdgeBlockWidth = 72f;
        private const float EdgeBlockDepth = 56f;
        private const float EdgeBlockGap = 6f;

        /// <summary>The full grid's lot capacity: every later filter can only remove lots.</summary>
        public static int CountLayoutLots(IReadOnlyList<CityNamedArea> blocks, int seed)
        {
            var rng = new System.Random(seed ^ 0x5eed);
            var total = 0;
            for (var i = 0; i < blocks.Count; i++)
                total += CityLotSubdivision.Plan(blocks[i], rng).Count;
            return total;
        }

        public static void SetLotScale(CityNamedArea block, float scale) => block.LotSizeScale = scale;

        public static bool CellOnPad(LandformField field, InlandWaterFootprintPlan water, byte[] waterMask,
            float seaLevel, byte[] sites, Vector2 point, byte mask)
        {
            var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return false;
            var index = z * field.Width + x;
            if (sites[index] == mask)
                return true;
            // The final terrace pass stops at the shoreline: a block or road keeps its sea cells,
            // and the harbour frontage stays where it was planned. Inland water was never a pad cell either.
            if (field.WorldHeights[index] <= seaLevel || (waterMask != null && waterMask[index] != 0))
                return true;
            var plan = water?.SourcePlan;
            return plan?.WaterClass != null && plan.WaterClass[index] != WorldWaterClass.None;
        }

        public static bool RoadOnPad(LandformField field, InlandWaterFootprintPlan water, byte[] waterMask,
            float seaLevel, byte[] sites, RoadPolyline road, byte mask)
        {
            var points = road.pointsXZ;
            if (points.Count < 2)
                return false;
            var half = Mathf.Max(1f, road.widthMeters * 0.5f) + field.CellSize;
            for (var i = 1; i < points.Count; i++)
            {
                var from = points[i - 1];
                var to = points[i];
                var length = Vector2.Distance(from, to);
                if (length <= 0.001f)
                    continue;
                var direction = (to - from) / length;
                var perpendicular = new Vector2(-direction.y, direction.x);
                var steps = Mathf.Max(1, Mathf.CeilToInt(length / (field.CellSize * 0.5f)));
                for (var step = 0; step <= steps; step++)
                {
                    var at = Vector2.Lerp(from, to, (float)step / steps);
                    if (!CellOnPad(field, water, waterMask, seaLevel, sites, at, mask) ||
                        !CellOnPad(field, water, waterMask, seaLevel, sites, at + perpendicular * half, mask) ||
                        !CellOnPad(field, water, waterMask, seaLevel, sites, at - perpendicular * half, mask) ||
                        !CellOnPad(field, water, waterMask, seaLevel, sites, at + direction * half, mask) ||
                        !CellOnPad(field, water, waterMask, seaLevel, sites, at - direction * half, mask))
                        return false;
                }
            }
            return true;
        }

        public static bool BlockOnPad(LandformField field, InlandWaterFootprintPlan water, byte[] waterMask,
            float seaLevel, byte[] sites, CityNamedArea block, byte mask)
        {
            var bounds = block.boundsXZ;
            var x0 = Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize);
            var x1 = Mathf.FloorToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize);
            var z0 = Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize);
            var z1 = Mathf.FloorToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                    return false;
                if (!CellOnPad(field, water, waterMask, seaLevel, sites, field.CellCenterXZ(x, z), mask))
                    return false;
            }
            return true;
        }

        public static IReadOnlyList<CityNamedArea> TrimBlocksToDry(LandformField field,
            InlandWaterFootprintPlan water, byte[] waterMask, float seaLevel,
            (byte[] Sites, byte[] Tiers)? terrace, int siteIndex, IReadOnlyList<CityNamedArea> blocks)
        {
            if (field?.WorldHeights == null || blocks.Count == 0)
                return blocks;
            var sites = terrace is { } maps && System.Array.IndexOf(maps.Sites, (byte)(siteIndex + 1)) >= 0
                ? maps.Sites
                : null;
            var mask = sites != null ? (byte)(siteIndex + 1) : (byte)0;
            var plan = water?.SourcePlan;
            var kept = new List<CityNamedArea>(blocks.Count);
            for (var i = 0; i < blocks.Count; i++)
                if (TryTrimBlock(field, plan, waterMask, seaLevel, sites, mask, blocks[i]))
                    kept.Add(blocks[i]);
            return kept;
        }

        private static bool TryTrimBlock(LandformField field, HydrologyPlan plan, byte[] waterMask, float seaLevel,
            byte[] sites, byte mask, CityNamedArea block)
        {
            var points = block.outlineXZ;
            if (points == null || points.Length < 3)
                return false;
            // A street-first block is a rotated face of the grid. Reshaping it to an axis-aligned
            // dry rectangle would put a street through its lots, so keep it whole or drop it.
            if (block.streetFirst)
                return StreetFirstBlockDry(field, plan, waterMask, seaLevel, sites, mask, block);
            var bounds = block.boundsXZ;
            var x0 = Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize);
            var x1 = Mathf.FloorToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize);
            var z0 = Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize);
            var z1 = Mathf.FloorToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize);
            if (x1 < x0 || z1 < z0)
                return false;
            var width = x1 - x0 + 1;
            var height = z1 - z0 + 1;
            var dry = new bool[width * height];
            var anyWet = false;
            for (var z = 0; z < height; z++)
            for (var x = 0; x < width; x++)
            {
                var dryCell = InGrid(field, x0 + x, z0 + z) &&
                              IsDryCell(field, plan, waterMask, seaLevel, sites, mask, (z0 + z) * field.Width + x0 + x);
                dry[z * width + x] = dryCell;
                anyWet |= !dryCell && WetUnderBlock(field, plan, seaLevel, points, x0 + x, z0 + z);
            }
            if (!anyWet)
                return true;

            // The block keeps only the largest all-dry cell rectangle under it; a fully off-shore block has no
            // ground left. A settlement without a terrace has no flat pad to snap to, so it loses that block.
            if (!LargestDryRect(dry, width, height, out var bx0, out var bz0, out var bx1, out var bz1))
                return mask != 0 && SnapBlockToShore(field, plan, waterMask, seaLevel, sites, mask, block);
            return SetBlockToRect(field, block, x0 + bx0, z0 + bz0, x0 + bx1, z0 + bz1);
        }

        /// <summary>
        ///     Whether a wet cell in the block's box trims it. An organic (non-quad) block ignores the open sea
        ///     beside it, so the waterfront keeps its own outline; other water still trims as before.
        /// </summary>
        private static bool WetUnderBlock(LandformField field, HydrologyPlan plan, float seaLevel,
            IReadOnlyList<Vector2> points, int x, int z)
        {
            var index = z * field.Width + x;
            var sea = field.WorldHeights[index] <= seaLevel ||
                      plan?.WaterClass != null && plan.WaterClass[index] == WorldWaterClass.Ocean;
            if (points.Count <= 4 || !sea)
                return true;
            return CityNamedAreaPolygonUtility.ContainsPoint(points, field.CellCenterXZ(x, z));
        }

        private static bool LargestDryRect(bool[] dry, int width, int height,
            out int bx0, out int bz0, out int bx1, out int bz1)
        {
            bx0 = bz0 = bx1 = bz1 = 0;
            var best = 0;
            var heights = new int[width];
            var stack = new int[width + 1];
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                    heights[x] = dry[z * width + x] ? heights[x] + 1 : 0;
                var top = 0;
                for (var x = 0; x <= width; x++)
                {
                    var at = x < width ? heights[x] : 0;
                    while (top > 0 && heights[stack[top - 1]] >= at)
                    {
                        var h = heights[stack[--top]];
                        var left = top > 0 ? stack[top - 1] + 1 : 0;
                        var area = h * (x - left);
                        if (area <= best)
                            continue;
                        best = area;
                        bx0 = left;
                        bx1 = x - 1;
                        bz1 = z;
                        bz0 = z - h + 1;
                    }
                    stack[top++] = x;
                }
            }
            return best > 0;
        }

        private static bool SetBlockToRect(LandformField field, CityNamedArea block, int x0, int z0, int x1, int z1)
        {
            // Half a metre inside the cell boundary: a polygon edge exactly on the boundary rasterises the
            // neighbouring cell on the far side of the shoreline.
            var left = field.OriginXZ.x + x0 * field.CellSize + 0.5f;
            var top = field.OriginXZ.y + z0 * field.CellSize + 0.5f;
            var right = field.OriginXZ.x + (x1 + 1) * field.CellSize - 0.5f;
            var bottom = field.OriginXZ.y + (z1 + 1) * field.CellSize - 0.5f;
            block.outlineXZ = new[]
            {
                new Vector2(left, top), new Vector2(right, top),
                new Vector2(right, bottom), new Vector2(left, bottom)
            };
            block.boundsXZ = Rect.MinMaxRect(left, top, right, bottom);
            block.centerXZ = new Vector2((left + right) * 0.5f, (top + bottom) * 0.5f);
            block.areaSquareMeters = (right - left) * (bottom - top);
            return true;
        }

        private static bool SnapBlockToShore(LandformField field, HydrologyPlan plan, byte[] waterMask, float seaLevel,
            byte[] sites, byte mask, CityNamedArea block)
        {
            var cx = Mathf.FloorToInt((block.centerXZ.x - field.OriginXZ.x) / field.CellSize);
            var cz = Mathf.FloorToInt((block.centerXZ.y - field.OriginXZ.y) / field.CellSize);
            for (var radius = 0; radius <= 60; radius++)
            for (var dz = -radius; dz <= radius; dz++)
            for (var dx = -radius; dx <= radius; dx++)
            {
                if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != radius)
                    continue;
                var x = cx + dx;
                var z = cz + dz;
                if (InGrid(field, x, z) && IsDryCell(field, plan, waterMask, seaLevel, sites, mask, z * field.Width + x))
                    return SetBlockToCell(field, block, x, z);
            }
            return false;
        }

        private static bool SetBlockToCell(LandformField field, CityNamedArea block, int x, int z)
        {
            if (!InGrid(field, x, z))
                return false;
            var left = field.OriginXZ.x + (x + 0.05f) * field.CellSize;
            var top = field.OriginXZ.y + (z + 0.05f) * field.CellSize;
            var right = left + field.CellSize * 0.9f;
            var bottom = top + field.CellSize * 0.9f;
            block.outlineXZ = new[]
            {
                new Vector2(left, top), new Vector2(right, top),
                new Vector2(right, bottom), new Vector2(left, bottom)
            };
            block.boundsXZ = Rect.MinMaxRect(left, top, right, bottom);
            block.centerXZ = new Vector2((left + right) * 0.5f, (top + bottom) * 0.5f);
            block.areaSquareMeters = (right - left) * (bottom - top);
            return true;
        }

        internal static bool InGrid(LandformField field, int x, int z) =>
            x >= 0 && z >= 0 && x < field.Width && z < field.Height;

        internal static bool IsDryCell(LandformField field, HydrologyPlan plan, byte[] waterMask, float seaLevel,
            byte[] sites, byte mask, int index)
        {
            if (field.WorldHeights[index] <= seaLevel)
                return false;
            if (waterMask != null && waterMask[index] != 0)
                return false;
            if (plan?.WaterClass != null && plan.WaterClass[index] != WorldWaterClass.None)
                return false;
            return mask == 0 || sites[index] == mask;
        }

        /// <summary>New residential blocks on flat dry ground at the town's edge, up to the lot target.</summary>
        public static int AddEdgeBlocks(
            LandformField field, LandformField natural, InlandWaterFootprintPlan water, byte[] waterMask,
            float seaLevel, (byte[] Sites, byte[] Tiers)? terrace, int siteIndex,
            List<RoadPolyline> roads, List<(Vector2 A, Vector2 B)> rail, Vector2 center,            List<CityNamedArea> blocks,
            List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned,
            List<CityGroundLot> groundLots, System.Random rng, int target,
            System.Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>, (Vector2 Start, Vector2 End)?> onLot = null,
            List<Rect> edgePlacement = null)
        {
            var extent = UnionBounds(blocks);
            if (extent.width <= 0f || extent.height <= 0f)
                return 0;

            var candidates = CollectEdgeCandidates(field, natural, water?.SourcePlan, waterMask, seaLevel,
                blocks, roads, rail, extent, edgePlacement);
            candidates.Sort((a, b) =>
                ((a.center - center).sqrMagnitude).CompareTo((b.center - center).sqrMagnitude));
            var added = 0;
            foreach (var rect in candidates)
            {
                if (groundLots.Count >= target)
                    break;
                if (TryAddEdgeBlock(field, water, waterMask, seaLevel, terrace, siteIndex, blocks, planned,
                        groundLots, center, rect, rng, onLot, edgePlacement, roads))
                    added++;
            }
            return added;
        }

        private static List<Rect> CollectEdgeCandidates(LandformField field, LandformField natural,
            HydrologyPlan plan, byte[] waterMask, float seaLevel, List<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads, List<(Vector2 A, Vector2 B)> rail, Rect extent,
            List<Rect> edgePlacement)
        {
            var search = Expand(extent, 600f);
            var minX = field.OriginXZ.x;
            var minZ = field.OriginXZ.y;
            var maxX = minX + (field.Width - 1) * field.CellSize;
            var maxZ = minZ + (field.Height - 1) * field.CellSize;
            var candidates = new List<Rect>(512);
            for (var z = Mathf.Max(search.yMin, minZ); z + EdgeBlockDepth <= Mathf.Min(search.yMax, maxZ);
                 z += EdgeBlockDepth + EdgeBlockGap)
            for (var x = Mathf.Max(search.xMin, minX); x + EdgeBlockWidth <= Mathf.Min(search.xMax, maxX);
                 x += EdgeBlockWidth + EdgeBlockGap)
            {
                var rect = Rect.MinMaxRect(x, z, x + EdgeBlockWidth, z + EdgeBlockDepth);
                if (OverlapsBlock(rect, blocks, 2f) || EdgePlacementOverlaps(rect, edgePlacement) ||
                    !EdgeGroundDryFlat(field, natural, plan, waterMask, seaLevel, rect) ||
                    RoadsOrRailInside(roads, rail, rect, 20f))
                    continue;
                candidates.Add(rect);
            }
            return candidates;
        }

        private static bool TryAddEdgeBlock(LandformField field, InlandWaterFootprintPlan water, byte[] waterMask,
            float seaLevel, (byte[] Sites, byte[] Tiers)? terrace, int siteIndex, List<CityNamedArea> blocks,
            List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned,
            List<CityGroundLot> groundLots, Vector2 center, Rect rect, System.Random rng,
            System.Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>, (Vector2 Start, Vector2 End)?> onLot,
            List<Rect> edgePlacement, List<RoadPolyline> roads)
        {
            var block = new CityNamedArea
            {
                id = 700000 + siteIndex * 1000 + blocks.Count,
                displayName = "Residential",
                clusterName = string.Empty,
                districtType = CityDistrictType.Residential,
                boundsXZ = rect,
                centerXZ = rect.center,
                areaSquareMeters = rect.width * rect.height,
                roundedCorners = CityBlockCornerMask.None,
                outlineXZ = new[]
                {
                    new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMax, rect.yMin),
                    new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMin, rect.yMax)
                },
                cityCenterXZ = center
            };
            // The new estate's two long sides become its streets, so both lot rows face one.
            block.OpenFrontage = new[]
            {
                new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMax, rect.yMin),
                new Vector2(rect.xMin, rect.yMax), new Vector2(rect.xMax, rect.yMax)
            };
            SetLotScale(block, 0.5f);
            var lots = CityLotSubdivision.Plan(block, rng, onLot);
            if (lots.Count == 0)
                return false;
            lots = new List<CityGroundLot>(CityRiverBelt.ReserveLots(
                lots, block, field, water, waterMask, seaLevel, terrace, siteIndex));
            if (lots.Count == 0)
                return false;
            blocks.Add(block);
            AddEdgeBlockStreets(roads, rect, siteIndex, blocks.Count);
            edgePlacement?.Add(rect);
            planned.Add((block, lots));
            groundLots.AddRange(lots);
            return true;
        }

        private static bool EdgePlacementOverlaps(Rect rect, List<Rect> edgePlacement)
        {
            if (edgePlacement == null)
                return false;
            var area = Rect.MinMaxRect(rect.xMin - 2f, rect.yMin - 2f, rect.xMax + 2f, rect.yMax + 2f);
            for (var i = 0; i < edgePlacement.Count; i++)
                if (area.Overlaps(edgePlacement[i]))
                    return true;
            return false;
        }

        private static Rect UnionBounds(IReadOnlyList<CityNamedArea> blocks)
        {
            if (blocks.Count == 0)
                return default;
            var result = blocks[0].boundsXZ;
            for (var i = 1; i < blocks.Count; i++)
            {
                var b = blocks[i].boundsXZ;
                result = Rect.MinMaxRect(Mathf.Min(result.xMin, b.xMin), Mathf.Min(result.yMin, b.yMin),
                    Mathf.Max(result.xMax, b.xMax), Mathf.Max(result.yMax, b.yMax));
            }
            return result;
        }

        private static bool OverlapsBlock(Rect rect, IReadOnlyList<CityNamedArea> blocks, float margin)
        {
            var area = Expand(rect, margin);
            for (var i = 0; i < blocks.Count; i++)
                if (area.Overlaps(blocks[i].boundsXZ))
                    return true;
            return false;
        }

        private static bool EdgeGroundDryFlat(LandformField field, LandformField natural, HydrologyPlan plan,
            byte[] waterMask, float seaLevel, Rect rect)
        {
            if (field?.WorldHeights == null)
                return false;
            if (plan?.WaterClass != null && CityRiverBelt.Overlaps(plan, rect, CityRiverBelt.BankMarginMeters))
                return false;
            var x0 = Mathf.FloorToInt((rect.xMin - field.OriginXZ.x) / field.CellSize);
            var z0 = Mathf.FloorToInt((rect.yMin - field.OriginXZ.y) / field.CellSize);
            var x1 = Mathf.FloorToInt((rect.xMax - field.OriginXZ.x) / field.CellSize);
            var z1 = Mathf.FloorToInt((rect.yMax - field.OriginXZ.y) / field.CellSize);
            var low = float.MaxValue;
            var high = float.MinValue;
            var fieldLow = float.MaxValue;
            var fieldHigh = float.MinValue;
            // Keep new blocks well off water: their perimeter street is a rectangle, not a
            // shore-following esplanade, so a block in the shore review window would misalign it.
            const int waterMarginCells = 10;
            for (var z = z0 - waterMarginCells; z <= z1 + waterMarginCells; z++)
            for (var x = x0 - waterMarginCells; x <= x1 + waterMarginCells; x++)
            {
                if (!InGrid(field, x, z))
                    return false;
                var index = z * field.Width + x;
                var graded = field.WorldHeights[index];
                if (graded <= seaLevel + 0.1f)
                    return false;
                if (waterMask != null && waterMask[index] != 0)
                    return false;
                if (plan?.WaterClass != null && plan.WaterClass[index] != WorldWaterClass.None)
                    return false;
                if (x < x0 || x > x1 || z < z0 || z > z1)
                    continue;
                var height = natural != null ? natural.WorldHeights[index] : graded;
                low = Mathf.Min(low, height);
                high = Mathf.Max(high, height);
                fieldLow = Mathf.Min(fieldLow, graded);
                fieldHigh = Mathf.Max(fieldHigh, graded);
            }
            // The graded ground under the block is what the buildings pad; the natural range may be a
            // slope because each lot still gets its own level 16 m footprint.
            return high - low <= 30f && fieldHigh - fieldLow <= 12f;
        }

        private static bool RoadsOrRailInside(IReadOnlyList<RoadPolyline> roads,
            List<(Vector2 A, Vector2 B)> rail, Rect rect, float margin)
        {
            var area = Expand(rect, margin);
            for (var i = 0; i < roads.Count; i++)
            {
                var points = roads[i].pointsXZ;
                for (var p = 0; p < points.Count; p++)
                    if (area.Contains(points[p]))
                        return true;
            }
            for (var i = 0; i < rail.Count; i++)
                if (area.Contains(rail[i].A) || area.Contains(rail[i].B))
                    return true;
            return false;
        }

        private static Rect Expand(Rect rect, float meters) =>
            Rect.MinMaxRect(rect.xMin - meters, rect.yMin - meters, rect.xMax + meters, rect.yMax + meters);
    }
}
