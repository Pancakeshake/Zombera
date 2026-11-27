using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // R60 part 2: real settlement shapes. A hamlet is roadside lots, a village is a main street
    // with short cross streets, and a town is a small grid centre with cul-de-sac suburbs. All of
    // them use street-front strips: one row of lots facing the street, the back edge open land.
    public static partial class CityStreetFirstLayout
    {
        private const float FrontageDepthMeters = 27f;
        private const float FrontageLotWidthMeters = 19f;

        private static void BuildStreetShapes(Result result, Surface surface, CityMathRoadLayout layout,
            CityMathRoadLayoutResolved resolved, RoadNetworkSettings settings, LandformField field,
            Vector2 shoreU, Vector2 shoreV, float spacing, int count, List<ShoreRun> shoreRuns,
            CitySiteType siteType, bool hamlet, float throughBearing)
        {
            var u = shoreU;
            var v = shoreV;
            // The main street follows the through road; a coastal site keeps the shore angle so its
            // esplanade and main street stay parallel to the water.
            if (!surface.ShoreStreet && !float.IsNaN(throughBearing))
            {
                u = new Vector2(Mathf.Cos(throughBearing), Mathf.Sin(throughBearing));
                v = new Vector2(-u.y, u.x);
            }

            var center = layout.centerXZ;
            var seaSide = 0;
            if (surface.ShoreStreet)
            {
                if (surface.NearOceanOrLake(center + v * 200f, 60f))
                    seaSide = 1;
                else if (surface.NearOceanOrLake(center - v * 200f, 60f))
                    seaSide = -1;
            }

            var roadId = 660000;
            var blockId = 650000;
            var roadStart = result.Roads.Count;
            var blockStart = result.Blocks.Count;
            var fullShoreRuns = CopyRuns(shoreRuns);
            var coreShaped = -1;
            if (hamlet)
                BuildHamlet(result, surface, center, u, v, ref roadId, ref blockId);
            else if (siteType == CitySiteType.Village)
                BuildVillage(result, surface, center, u, v, seaSide, ref roadId, ref blockId);
            else
            {
                // A town is a 3 x 2 grid centre astride its wide main street; the tested pieces then
                // pack the rest of the land edge to edge, including behind the shore street.
                BuildStreetCells(result.Roads, result.Blocks, surface, layout, resolved, settings, field,
                    u, v, spacing, count, shoreRuns, 6, -1, 0, -1, 1, siteType);
                WidenMainStreet(result.Roads, center, u, v, spacing);
                var endsAt = result.Roads.Count;
                AddMainStreetEnds(result, surface, center, u, v, spacing, ref roadId, ref blockId);
                var ends = result.Roads.GetRange(endsAt, result.Roads.Count - endsAt);
                // Pieces must not decide the core shape: remember the streets and blocks the base
                // laid before they join, and let a one-piece district count as no shape at all.
                coreShaped = result.Blocks.Count - blockStart;
                AddTownTemplates(result, surface, center, u, v, ref roadId, ref blockId);
                // The ends are laid first because the pieces are placed around them.
                foreach (var end in ends)
                {
                    if (IsBareEnd(result, end))
                        result.Roads.Remove(end);
                }

                // The tested pieces sit behind the shore row: lay the full unclipped contour last
                // so no piece or fallback can take the esplanade away.
                if (surface.ShoreStreet)
                {
                    // Keep the single longest open water contour beside the built blocks: one
                    // continuous esplanade, not every stub the contour chaining produced.
                    ShoreRun bestRun = null;
                    var bestLength = 0f;
                    for (var s = 0; s < fullShoreRuns.Count; s++)
                    {
                        var points = fullShoreRuns[s].Points;
                        var length = Length(points);
                        if (Vector2.Distance(points[0], points[^1]) <= 30f || length < 120f ||
                            length <= bestLength ||
                            !NearBlocks(result.Blocks, points[points.Count / 2], 60f))
                            continue;
                        bestRun = fullShoreRuns[s];
                        bestLength = length;
                    }

                    if (bestRun != null)
                    {
                        // The grid step laid this contour already, clipped or whole; the full run replaces it.
                        var best = new List<ShoreRun> { bestRun };
                        result.Roads.RemoveAll(road => road.isShoreAccess &&
                                                       road.pointsXZ.TrueForAll(point =>
                                                           DistanceToRuns(point, best) <= 1f));
                        AddShoreRoads(result.Roads, surface, best, result.Blocks, true);
                    }
                    else
                        AddShoreEdgeRoads(result.Roads, surface, result.Blocks, ref roadId);
                }
            }

            // A hamlet whose main street got no frontage has no street at all; it takes the same
            // compact grid fallback as a village rather than staying empty.
            var shaped = result.Blocks.Count - blockStart;
            // A town with fewer than three core blocks has no centre to line, and one lone piece
            // beside it is not a street shape: the compact grid is what the base makes.
            if (coreShaped >= 0 && coreShaped < 3 && result.TemplatePlacements.Count <= 1)
                for (var i = 0; i < result.TemplatePlacements.Count; i++)
                    shaped -= result.TemplatePlacements[i].Lots;
            if ((hamlet && shaped > 0) || shaped >= 4)
            {
                if (hamlet || siteType == CitySiteType.Village)
                {
                    ClipShoreRuns(shoreRuns, result.Blocks);
                    AddShoreRoads(result.Roads, surface, shoreRuns, result.Blocks);
                }

                // No street runs into the water: a cross street that reaches the shore band is
                // dropped with the blocks that lose their only frontage.
                if (surface.ShoreStreet)
                    ClipShoreCrossRoads(result, surface, u, 150f);
                return;
            }

            // A site with no room for a main street keeps the compact R58 grid; there is nothing
            // to line a street with, and the grid is what the shore review already recognises.
            var shapedRoads = result.Roads.GetRange(roadStart, result.Roads.Count - roadStart);
            var shapedBlocks = result.Blocks.GetRange(blockStart, result.Blocks.Count - blockStart);
            result.Roads.RemoveRange(roadStart, result.Roads.Count - roadStart);
            result.Blocks.RemoveRange(blockStart, result.Blocks.Count - blockStart);
            BuildStreetCells(result.Roads, result.Blocks, surface, layout, resolved, settings, field,
                shoreU, shoreV, spacing, count, shoreRuns, TownScale.CoreBlocks(siteType),
                -count, count, -count, count, siteType);
            if (surface.HasCurve)
                CurveLayout(result, center, shoreU, shoreV, spacing, surface);
            if (surface.ShoreStreet)
            {
                ClipShoreCrossRoads(result, surface, shoreU,
                    siteType == CitySiteType.Village ? 0f : 150f);
            }

            // The grid can lose every block it grew to the shore band while the main street still
            // had a frontage; a settlement that would otherwise have no block keeps its street layout.
            if (result.Blocks.Count == blockStart && shapedBlocks.Count > 0)
            {
                result.Roads.RemoveRange(roadStart, result.Roads.Count - roadStart);
                result.Blocks.RemoveRange(blockStart, result.Blocks.Count - blockStart);
                result.Roads.AddRange(shapedRoads);
                result.Blocks.AddRange(shapedBlocks);
                if (surface.ShoreStreet)
                    ClipShoreCrossRoads(result, surface, shoreU, 150f);
            }

            // A coastal village on the grid (or kept on its own shape) still gets its shore street, as the shaped branch does.
            if (siteType == CitySiteType.Village)
            {
                ClipShoreRuns(fullShoreRuns, result.Blocks);
                AddShoreRoads(result.Roads, surface, fullShoreRuns, result.Blocks);
            }

            // The base grid is in place; pieces now join it without being able to replace it.
            if (siteType == CitySiteType.Town)
            {
                AddTownTemplates(result, surface, center, u, v, ref roadId, ref blockId);
                if (surface.ShoreStreet)
                    ClipShoreCrossRoads(result, surface, u, 150f);
            }
        }

        // ---- roadside lots -------------------------------------------------

        private static void BuildHamlet(Result result, Surface surface, Vector2 center, Vector2 u,
            Vector2 v, ref int roadId, ref int blockId)
        {
            const float half = 85f;
            var from = center - u * half;
            var to = center + u * half;
            result.Roads.Add(StraightRoad(roadId++, from, to, 9f));
            AddFrontage(result, surface, from, to, v, 4.5f, 1f, 1f, ref blockId);
            AddFrontage(result, surface, to, from, -v, 4.5f, 1f, 1f, ref blockId);
        }

        private static void BuildVillage(Result result, Surface surface, Vector2 center, Vector2 u,
            Vector2 v, int seaSide, ref int roadId, ref int blockId)
        {
            const float half = 180f;
            const float crossAt = 100f;
            const float crossReach = 190f;
            var mainFrom = center - u * half;
            var mainTo = center + u * half;
            var crossingA = center - u * crossAt;
            var crossingM = center;
            var crossingB = center + u * crossAt;
            // Split the main street at each crossing so the road components share endpoints there.
            result.Roads.Add(StraightRoad(roadId++, mainFrom, crossingA, 11f));
            result.Roads.Add(StraightRoad(roadId++, crossingA, crossingM, 11f));
            result.Roads.Add(StraightRoad(roadId++, crossingM, crossingB, 11f));
            result.Roads.Add(StraightRoad(roadId++, crossingB, mainTo, 11f));
            // One main street with three short straight cross streets through it.
            for (var end = -1; end <= 1; end++)
            {
                var at = center + u * (crossAt * end);
                // Cross-street lots on both sides of each arm, clear of the main street.
                for (var arm = -1; arm <= 1; arm += 2)
                {
                    var from = at + v * (6f * arm);
                    var to = at + v * (crossReach * arm);
                    var laid = result.Blocks.Count;
                    if ((seaSide == 0 || arm != seaSide) && !surface.NearOceanOrLake(to, 150f) &&
                        !surface.NearOceanOrLake((from + to) * 0.5f, 150f))
                    {
                        AddFrontage(result, surface, from, to, u, 3.25f, 0f, 0f, ref blockId);
                        AddFrontage(result, surface, to, from, -u, 3.25f, 0f, 0f, ref blockId);
                    }

                    // An arm that got no lots is a dead street: do not lay it.
                    if (result.Blocks.Count > laid)
                        result.Roads.Add(StraightRoad(roadId++, at, to, 6.5f));
                }
            }

            // Main-street lots in the gaps between the cross-street lots.
            var gap = 3.25f + FrontageDepthMeters + 2f;
            var bounds = new[] { -half, -crossAt, 0f, crossAt, half };
            for (var seg = 0; seg + 1 < bounds.Length; seg++)
            {
                var fromU = bounds[seg] + (seg > 0 ? gap : 0f);
                var toU = bounds[seg + 1] - (seg + 2 < bounds.Length ? gap : 0f);
                if (toU - fromU < 10f)
                    continue;
                var from = center + u * fromU;
                var to = center + u * toU;
                for (var side = -1; side <= 1; side += 2)
                    AddFrontage(result, surface, from, to, v * side, 5.5f, 0f, 0f, ref blockId);
            }
        }

        // ---- town suburbs --------------------------------------------------

        private static void AddMainStreetEnds(Result result, Surface surface, Vector2 center, Vector2 u,
            Vector2 v, float spacing, ref int roadId, ref int blockId)
        {
            // The core main street runs from -2 x to +1 x spacing; extend both real ends.
            for (var side = -1; side <= 1; side += 2)
            {
                var end = side < 0 ? -2f * spacing : spacing;
                var from = center + u * end;
                var to = center + u * (end + 120f * side);
                result.Roads.Add(StraightRoad(roadId++, from, to, 11f));
                AddFrontage(result, surface, from, to, v, 5.5f, 1f, 1f, ref blockId);
                AddFrontage(result, surface, to, from, -v, 5.5f, 1f, 1f, ref blockId);
            }
        }

        /// <summary>An end stub with no lots beside it and no street joining it is a dead street.</summary>
        private static bool IsBareEnd(Result result, RoadPolyline end)
        {
            // The core's own corner lots flank the first metres of every stub: only the outer half counts.
            var outer = new List<Vector2> { (end.pointsXZ[0] + end.pointsXZ[^1]) * 0.5f, end.pointsXZ[^1] };
            foreach (var block in result.Blocks)
            {
                var outline = block.outlineXZ;
                for (var i = 0; i < outline.Length; i++)
                {
                    if (RoadDistance((outline[i] + outline[(i + 1) % outline.Length]) * 0.5f, outer) <= 12f)
                        return false;
                }
            }

            foreach (var road in result.Roads)
            {
                if (road != end && road.pointsXZ.Count >= 2 &&
                    (JoinsPastStart(road.pointsXZ[0], end) || JoinsPastStart(road.pointsXZ[^1], end)))
                    return false;
            }

            return true;
        }

        private static bool JoinsPastStart(Vector2 point, RoadPolyline stub) =>
            Vector2.Distance(point, stub.pointsXZ[0]) > 2f && RoadDistance(point, stub.pointsXZ) <= 2f;

        // ---- shared --------------------------------------------------------

        private static void AddFrontage(Result result, Surface surface, Vector2 from, Vector2 to,
            Vector2 outward, float clear, float startGap, float endGap, ref int blockId)
        {
            var delta = to - from;
            var length = delta.magnitude;
            if (length < 10f)
                return;
            var dir = delta / length;
            var a = from + dir * startGap + outward * clear;
            var b = to - dir * endGap + outward * clear;
            var c = b + outward * FrontageDepthMeters;
            var d = a + outward * FrontageDepthMeters;
            if (!QuadBuildable(surface, a, b, c, d))
                return;
            // A frontage strip may not cut any parcel already laid, template or plain. A shared
            // edge is not a cut, so only a real overlap counts.
            var quad = BoundsOf(new[] { a, b, c, d });
            for (var i = 0; i < result.Blocks.Count; i++)
                if (OverlapArea(result.Blocks[i].boundsXZ, quad) > 1f)
                    return;
            result.Blocks.Add(FrontageBlock(blockId++, a, b, c, d));
        }

        private static float OverlapArea(Rect a, Rect b) =>
            Mathf.Max(0f, Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin)) *
            Mathf.Max(0f, Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin));

        private static bool GroundOk(Surface surface, Vector2 point) =>
            surface.InRegion(point) && surface.StateAt(point) == 1 && !surface.IsWetAt(point);

        private static bool OverlapsByMoreThan(Rect a, Rect b, float meters) =>
            Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin) > meters &&
            Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin) > meters;

        private static bool QuadBuildable(Surface surface, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            if (!surface.ClaimsClear(new[] { a, b, c, d }))
                return false;
            var middle = (a + b + c + d) * 0.25f;
            if (!GroundOk(surface, a) || !GroundOk(surface, b) || !GroundOk(surface, c) ||
                !GroundOk(surface, d) || !GroundOk(surface, middle))
                return false;
            // A dry centre and corners still let a narrow river run through the parcel: refuse the
            // whole river belt here, where the frontage is placed, rather than dropping it later.
            return !surface.BeltOverlaps(BoundsOf(new[] { a, b, c, d }), CityRiverBelt.BankMarginMeters);
        }

        private static CityNamedArea FrontageBlock(int id, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var corners = new[] { a, b, c, d };
            var bounds = BoundsOf(corners);
            return new CityNamedArea
            {
                id = id,
                displayName = "Frontage",
                clusterName = string.Empty,
                districtType = CityDistrictType.Residential,
                boundsXZ = bounds,
                centerXZ = bounds.center,
                areaSquareMeters = bounds.width * bounds.height,
                outlineXZ = corners,
                streetFirst = true,
                LotSizeScale = 0.7f,
                lotScaleExplicit = true,
                frontageOnly = true,
                OpenFrontage = new[] { a, b },
                ExteriorStreetEdges = new List<(Vector2 Start, Vector2 End)>
                {
                    (a, b), (b, c), (c, d), (d, a)
                }
            };
        }

        private static RoadPolyline StraightRoad(int id, Vector2 from, Vector2 to, float width)
        {
            var road = new RoadPolyline { id = id, roadClass = RoadClass.Local, widthMeters = width };
            road.pointsXZ.Add(from);
            road.pointsXZ.Add(to);
            return road;
        }

        private static void WidenMainStreet(List<RoadPolyline> roads, Vector2 center, Vector2 u, Vector2 v,
            float spacing)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                if (points.Count < 2 || roads[r].isShoreAccess || roads[r].roadClass == RoadClass.Highway)
                    continue;
                var direction = (points[points.Count - 1] - points[0]).normalized;
                if (Mathf.Abs(Vector2.Dot(direction, u)) < 0.8f)
                    continue;
                var middle = (points[0] + points[points.Count - 1]) * 0.5f;
                if (Mathf.Abs(Vector2.Dot(middle - center, v)) > spacing * 0.35f)
                    continue;
                roads[r].widthMeters = 11f;
                roads[r].roadClass = RoadClass.Arterial;
            }
        }

        /// <summary>
        ///     A cross street that reaches the shore band is not a street: it would run into the
        ///     water. Drop it, then drop every block whose frontage no longer has a street.
        /// </summary>
        private static void ClipShoreCrossRoads(Result result, Surface surface, Vector2 u, float band)
        {
            for (var r = result.Roads.Count - 1; r >= 0; r--)
            {
                var road = result.Roads[r];
                if (road.isShoreAccess || road.turnaroundRadiusMeters > 0f || road.pointsXZ.Count < 2)
                    continue;
                var direction = (road.pointsXZ[^1] - road.pointsXZ[0]).normalized;
                if (Mathf.Abs(Vector2.Dot(direction, u)) >= 0.7f)
                    continue;
                for (var p = 0; p < road.pointsXZ.Count; p++)
                {
                    if (!surface.NearOceanOrLake(road.pointsXZ[p], band))
                        continue;
                    result.Roads.RemoveAt(r);
                    break;
                }
            }

            for (var b = result.Blocks.Count - 1; b >= 0; b--)
                if (!BlockServed(result.Blocks[b], result.Roads))
                    result.Blocks.RemoveAt(b);
        }

        private static bool BlockServed(CityNamedArea block, List<RoadPolyline> roads)
        {
            var outline = block.outlineXZ;
            var sides = block.frontageOnly ? 1 : outline.Length;
            for (var i = 0; i < sides; i++)
            {
                var middle = (outline[i] + outline[(i + 1) % outline.Length]) * 0.5f;
                var served = false;
                for (var r = 0; r < roads.Count && !served; r++)
                    served = RoadDistance(middle, roads[r].pointsXZ) <= 12f;
                if (!served)
                    return false;
            }

            return true;
        }

        private static float RoadDistance(Vector2 point, List<Vector2> line)
        {
            var best = float.MaxValue;
            for (var i = 1; i < line.Count; i++)
            {
                var a = line[i - 1];
                var b = line[i];
                var delta = b - a;
                var length = delta.sqrMagnitude;
                var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
                best = Mathf.Min(best, Vector2.Distance(point, a + delta * t));
            }
            return best;
        }
    }
}
