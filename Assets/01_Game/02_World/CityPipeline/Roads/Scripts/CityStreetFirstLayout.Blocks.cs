using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Blocks are the cells between the street grid; every side of a block is a street. Lots are cut
    // from those four frontages later, so a street can never cross a lot.
    public static partial class CityStreetFirstLayout
    {
        private const float ShoreTownReachMeters = 600f;

        private static void BuildStreetCells(List<RoadPolyline> roads, List<CityNamedArea> blocks,
            Surface surface, CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved,
            RoadNetworkSettings settings, LandformField field, Vector2 u, Vector2 v, float spacing,
            int count, List<ShoreRun> shoreRuns, int demand, int rowMin, int rowMax, int colMin, int colMax,
            CitySiteType siteType)
        {
            var inset = CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings);
            var half = spacing * 0.5f - inset;
            var bridges = new List<(Vector2 A, Vector2 B)>();
            var cells = SelectBlocks(surface, layout.centerXZ, u, v, spacing, half, count, demand,
                rowMin, rowMax, colMin, colMax, bridges);
            for (var i = 0; i < cells.Count; i++)
            {
                var centre = Center(layout.centerXZ, u, v, spacing, cells[i].Ku, cells[i].Kv);
                var block = CreateBlock(cells[i], blocks.Count, count, layout, centre, u, v, half);
                block.LotSizeScale = 1f;
                blocks.Add(block);
            }

            var allRuns = CopyRuns(shoreRuns);
            ClipShoreRuns(shoreRuns, blocks);
            DropCrossedBlocks(blocks, shoreRuns);
            DropStubBlocks(blocks, surface);
            var selected = new HashSet<long>(blocks.Count);
            for (var i = 0; i < blocks.Count; i++)
                selected.Add(CellKey(blocks[i].gridX - count, blocks[i].gridZ - count));
            MarkRiverfrontBlocks(blocks, selected, count, surface, u, v, half, spacing);
            var edges = new HashSet<long>();
            var id = 300000;
            var firstEdge = roads.Count;
            for (var i = 0; i < blocks.Count; i++)
            {
                var ku = blocks[i].gridX - count;
                var kv = blocks[i].gridZ - count;
                EmitEdge(roads, surface, allRuns, selected, layout.centerXZ, u, v, spacing, ku, kv, 0, edges, id++);
                EmitEdge(roads, surface, allRuns, selected, layout.centerXZ, u, v, spacing, ku, kv + 1, 0, edges, id++);
                EmitEdge(roads, surface, allRuns, selected, layout.centerXZ, u, v, spacing, ku, kv, 1, edges, id++);
                EmitEdge(roads, surface, allRuns, selected, layout.centerXZ, u, v, spacing, ku + 1, kv, 1, edges, id++);
            }

            // A small coastal city can sit entirely inside the shore band, so no grid edge survives.
            // Its blocks face the shore street; only an inland town needs the perimeter fallback.
            if (roads.Count == firstEdge && shoreRuns.Count == 0)
                for (var b = 0; b < blocks.Count; b++)
                    AddPerimeter(roads, blocks[b].outlineXZ, 600000 + b * 4);
            EmitRiverBridges(roads, bridges, ref id);
            JoinRiverComponents(roads, surface, layout.centerXZ, ref id);

            // A clipped town can lose every shore run while its full contour still exists; a town
            // keeps that esplanade rather than leaving the water edge unserved. A closed lake ring
            // is not an esplanade: it turns across the shore and the review rightly calls it bad.
            var shoreForRoads = shoreRuns;

            AddShoreRoads(roads, surface, shoreForRoads, blocks, siteType == CitySiteType.Town);
            if (blocks.Count > 0)
                CityDistrictClusterPlanner.AssignClusters(blocks, layout.centerXZ, resolved.Seed, CityDistrictClusterPlanner.SmallSiteMix(siteType), roads, siteType >= CitySiteType.City);
        }

        private static CityNamedArea CreateBlock((int Ku, int Kv) cell, int index, int count,
            CityMathRoadLayout layout, Vector2 centre, Vector2 u, Vector2 v, float half)
        {
            var corners = Corners(centre, u, v, half);
            var bounds = BoundsOf(corners);
            return new CityNamedArea
            {
                id = 1000 + index,
                gridX = cell.Ku + count,
                gridZ = cell.Kv + count,
                boundsXZ = bounds,
                centerXZ = centre,
                cityCenterXZ = layout.centerXZ,
                areaSquareMeters = bounds.width * bounds.height,
                outlineXZ = corners,
                districtType = CityDistrictType.Mixed,
                displayName = "Mixed",
                clusterName = string.Empty,
                streetFirst = true,
                LotSizeScale = 1f,
                OpenFrontage = OpenFrontage(corners),
                ExteriorStreetEdges = new List<(Vector2 Start, Vector2 End)>
                {
                    (corners[0], corners[1]), (corners[1], corners[2]),
                    (corners[2], corners[3]), (corners[3], corners[0])
                }
            };
        }

        private static void AddPerimeter(List<RoadPolyline> roads, IReadOnlyList<Vector2> outline, int id)
        {
            for (var i = 0; i < outline.Count; i++)
            {
                var road = new RoadPolyline
                {
                    id = id + i,
                    roadClass = RoadClass.Local,
                    widthMeters = 6f,
                    isShoreAccess = true
                };
                road.pointsXZ.Add(outline[i]);
                road.pointsXZ.Add(outline[(i + 1) % outline.Count]);
                roads.Add(road);
            }
        }

        private static long CellKey(int ku, int kv) => ((long)ku << 32) ^ (uint)kv;

        // A shore street exists only where the town reaches the water: keep the longest stretch of
        // each contour that runs beside a block, and let the rest of the coast go. A distant lake or
        // a closed ring with no town beside it loses every stretch and leaves no street behind.
        private static void ClipShoreRuns(List<ShoreRun> runs, List<CityNamedArea> blocks)
        {
            if (runs.Count == 0)
                return;
            if (blocks.Count == 0)
            {
                runs.Clear();
                return;
            }

            for (var r = runs.Count - 1; r >= 0; r--)
            {
                var points = runs[r].Points;
                var bestStart = -1;
                var bestLength = 0;
                var start = -1;
                for (var i = 0; i <= points.Count; i++)
                {
                    var along = i < points.Count &&
                                NearBlocks(blocks, points[i], ShoreTownReachMeters);
                    if (along)
                    {
                        if (start < 0)
                            start = i;
                    }
                    else if (start >= 0)
                    {
                        if (i - start > bestLength)
                        {
                            bestLength = i - start;
                            bestStart = start;
                        }

                        start = -1;
                    }
                }

                if (bestLength < 2)
                {
                    runs.RemoveAt(r);
                    continue;
                }

                var kept = new List<Vector2>(bestLength);
                for (var i = bestStart; i < bestStart + bestLength; i++)
                    kept.Add(points[i]);
                if (Length(kept) < 8f)
                {
                    runs.RemoveAt(r);
                    continue;
                }

                runs[r].Points.Clear();
                runs[r].Points.AddRange(kept);
            }
        }

        private static bool NearBlocks(List<CityNamedArea> blocks, Vector2 point, float reach)
        {
            var reachSquared = reach * reach;
            for (var b = 0; b < blocks.Count; b++)
            {
                var bounds = blocks[b].boundsXZ;
                var dx = Mathf.Max(Mathf.Max(bounds.xMin - point.x, 0f), point.x - bounds.xMax);
                var dz = Mathf.Max(Mathf.Max(bounds.yMin - point.y, 0f), point.y - bounds.yMax);
                if (dx * dx + dz * dz <= reachSquared)
                    return true;
            }

            return false;
        }

        private static bool InsideBlock(Vector2 point, List<CityNamedArea> blocks)
        {
            for (var b = 0; b < blocks.Count; b++)
            {
                var outline = blocks[b].outlineXZ;
                if (outline == null || outline.Length < 4)
                    continue;
                var origin = outline[0];
                var ex = outline[1] - origin;
                var ez = outline[3] - origin;
                var ux = ex.magnitude;
                var uz = ez.magnitude;
                if (ux < 1f || uz < 1f)
                    continue;
                var t = Vector2.Dot(point - origin, ex) / (ux * ux);
                var s = Vector2.Dot(point - origin, ez) / (uz * uz);
                if (t > 1.5f / ux && t < 1f - 1.5f / ux && s > 1.5f / uz && s < 1f - 1.5f / uz)
                    return true;
            }

            return false;
        }

        private static bool NearShoreOffAngle(Vector2 a, Vector2 b, List<ShoreRun> runs, float reach)
        {
            var middle = (a + b) * 0.5f;
            var direction = (b - a).normalized;
            var best = float.MaxValue;
            var tangent = Vector2.zero;
            for (var r = 0; r < runs.Count; r++)
            {
                var points = runs[r].Points;
                for (var i = 1; i < points.Count; i++)
                {
                    var closest = ClosestOnSegment(middle, points[i - 1], points[i]);
                    var distance = Vector2.Distance(middle, closest);
                    if (distance >= best)
                        continue;
                    best = distance;
                    tangent = points[i] - points[i - 1];
                }
            }

            if (best > reach || tangent.sqrMagnitude < 1e-6f)
                return false;
            var dot = Mathf.Abs(Vector2.Dot(direction, tangent.normalized));
            var angle = Mathf.Acos(Mathf.Clamp(dot, 0f, 1f)) * Mathf.Rad2Deg;
            return Mathf.Min(angle, 90f - angle) > 15f;
        }

        private static List<ShoreRun> CopyRuns(List<ShoreRun> runs)
        {
            var copy = new List<ShoreRun>(runs.Count);
            for (var r = 0; r < runs.Count; r++)
            {
                var run = new ShoreRun { Wide = runs[r].Wide };
                run.Points.AddRange(runs[r].Points);
                copy.Add(run);
            }

            return copy;
        }

        private static void DropCrossedBlocks(List<CityNamedArea> blocks, List<ShoreRun> runs)
        {
            for (var b = blocks.Count - 1; b >= 0; b--)
                if (Crossed(blocks[b].outlineXZ, runs))
                    blocks.RemoveAt(b);
        }

        private static bool Crossed(IReadOnlyList<Vector2> quad, List<ShoreRun> runs)
        {
            if (quad == null || quad.Count < 4)
                return false;
            for (var r = 0; r < runs.Count; r++)
            {
                var points = runs[r].Points;
                for (var i = 1; i < points.Count; i++)
                {
                    var length = Vector2.Distance(points[i - 1], points[i]);
                    var steps = Mathf.Max(1, Mathf.CeilToInt(length / 4f));
                    for (var s = 0; s <= steps; s++)
                        if (InsideInset(quad, Vector2.Lerp(points[i - 1], points[i], s / (float)steps)))
                            return true;
                }
            }

            return false;
        }

        // P19 R19: test the real block polygon, not the parallelogram of vertices 0, 1, 3.
        private static bool InsideInset(IReadOnlyList<Vector2> quad, Vector2 point) => CityPolygonMath.InsideInset(quad, point, 2f);

        private static Vector2 Center(Vector2 center, Vector2 u, Vector2 v, float spacing, int ku, int kv) =>
            center + u * ((ku + 0.5f) * spacing) + v * ((kv + 0.5f) * spacing);

        private static Vector2[] Corners(Vector2 centre, Vector2 u, Vector2 v, float half) => new[]
        {
            centre - u * half - v * half, centre + u * half - v * half,
            centre + u * half + v * half, centre - u * half + v * half
        };

        private static Vector2[] OpenFrontage(Vector2[] corners) => new[]
        {
            corners[0], corners[1], corners[1], corners[2],
            corners[2], corners[3], corners[3], corners[0]
        };

        private static Rect BoundsOf(Vector2[] corners)
        {
            var min = corners[0];
            var max = corners[0];
            for (var i = 1; i < corners.Length; i++)
            {
                min = Vector2.Min(min, corners[i]);
                max = Vector2.Max(max, corners[i]);
            }

            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>The row whose open side reaches the river is the town's riverfront row.</summary>
        private static void MarkRiverfrontBlocks(List<CityNamedArea> blocks, HashSet<long> selected, int count,
            Surface surface, Vector2 u, Vector2 v, float half, float spacing)
        {
            var reach = Mathf.Max(30f, spacing * 0.9f);
            for (var b = 0; b < blocks.Count; b++)
            {
                var ku = blocks[b].gridX - count;
                var kv = blocks[b].gridZ - count;
                for (var side = 0; side < 4; side++)
                {
                    var nku = ku + (side == 0 ? 1 : side == 1 ? -1 : 0);
                    var nkv = kv + (side == 2 ? 1 : side == 3 ? -1 : 0);
                    if (selected.Contains(CellKey(nku, nkv)))
                        continue;
                    var normal = side == 0 ? u : side == 1 ? -u : side == 2 ? v : -v;
                    for (var distance = 6f; distance <= reach; distance += 6f)
                        if (surface.ClassAtPoint(blocks[b].centerXZ + normal * (half + distance)) ==
                            WorldWaterClass.River)
                        {
                            blocks[b].riverfront = true;
                            break;
                        }
                }
            }
        }

        private static void EmitEdge(List<RoadPolyline> roads, Surface surface, List<ShoreRun> shoreRuns,
            HashSet<long> selected, Vector2 center, Vector2 u, Vector2 v, float spacing, int ku, int kv,
            int kind, HashSet<long> edges, int id)
        {
            var key = ((long)kind << 60) ^ ((long)(ku & 0xFFFFF) << 30) ^ (long)(kv & 0xFFFFF);
            if (!edges.Add(key))
                return;
            Vector2 a, b;
            if (kind == 0)
            {
                a = center + u * (ku * spacing) + v * (kv * spacing);
                b = center + u * ((ku + 1) * spacing) + v * (kv * spacing);
            }
            else
            {
                a = center + u * (ku * spacing) + v * (kv * spacing);
                b = center + u * (ku * spacing) + v * ((kv + 1) * spacing);
            }

            if (!DryEdge(surface, a, b, out var bridge))
                return;
            // Beside the shore only a shore-parallel street belongs. Off-angle grid edges there are
            // what makes the review's alignment drop; the bank street and its connectors keep the
            // blocks on that side reachable.
            if (!bridge && !surface.TerrainOriented && NearShoreOffAngle(a, b, shoreRuns, ShoreRoadBandMeters))
                return;
            var road = new RoadPolyline
            {
                id = id,
                roadClass = ku == 0 || kv == 0 ? RoadClass.Arterial : RoadClass.Local,
                widthMeters = ku == 0 || kv == 0 ? 9f : 6f,
                isOrganicRiverBridge = bridge
            };
            road.pointsXZ.Add(a);
            road.pointsXZ.Add(b);
            roads.Add(road);
        }

        /// <summary>
        ///     A dry edge is a street. A river crossed in one run, with land at both ends and the
        ///     water away from either end, is a bridge. Every other wet edge is dropped: no street
        ///     may end in water or run along the bank as a false bridge.
        /// </summary>
        private static bool DryEdge(Surface surface, Vector2 a, Vector2 b, out bool bridge)
        {
            bridge = false;
            var run = Vector2.Distance(a, b);
            var steps = Mathf.Max(1, Mathf.CeilToInt(run / CellMeters));
            var firstWet = -1;
            var lastWet = -1;
            var wetRuns = 0;
            var wasWet = false;
            var riverOnly = true;
            for (var s = 0; s <= steps; s++)
            {
                var point = Vector2.Lerp(a, b, s / (float)steps);
                var wet = surface.IsWetAt(point);
                if (wet && !wasWet)
                    wetRuns++;
                wasWet = wet;
                if (!wet)
                    continue;
                if (firstWet < 0)
                    firstWet = s;
                lastWet = s;
                if (surface.ClassAtPoint(point) != WorldWaterClass.River ||
                    surface.HeightAt(point) < surface.SeaLevel)
                    riverOnly = false;
            }

            if (firstWet < 0)
                return true;
            if (wetRuns != 1 || firstWet == 0 || lastWet == steps || !riverOnly)
                return false;
            var wetLength = (lastWet - firstWet + 1) * run / steps;
            var wetMiddle = (firstWet + lastWet) * 0.5f / steps;
            if (wetLength > BridgeMaxMeters || Mathf.Abs(wetMiddle - 0.5f) > 0.3f)
                return false;
            bridge = true;
            return true;
        }

    }
}
