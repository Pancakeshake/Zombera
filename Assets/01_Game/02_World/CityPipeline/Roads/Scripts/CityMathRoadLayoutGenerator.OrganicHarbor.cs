using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Uses local shoreline transects to lay out a dry quay road and waterfront parcels.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float HarborParcelDepth = 32f;

        private static void AddOrganicHarbor(OrganicStreetLayout streets, HydrologyPlan coast, Vector2 shore,
            Vector2 seaward, Rect bounds, float width, InlandWaterFootprintPlan water)
        {
            var rivers = CollectOrganicCityRivers(water, ExpandCoastBounds(bounds, HarborReachMeters));
            var tangent = new Vector2(-seaward.y, seaward.x);
            var roads = ReadOrganicRiverRoads(streets);
            if (TryOrganicHarborAtShore(streets, roads, coast, rivers, shore, seaward, bounds, width))
                return;

            var search = new Rect(shore - Vector2.one * 180f, Vector2.one * 360f);
            foreach (var offset in new[] { 125f, -125f, 250f, -250f, 365f, -365f })
            {
                var focus = shore + tangent * offset;
                if (TryFindOrganicHarborShore(coast, search, focus, out var alternate, out var direction) &&
                    TryOrganicHarborAtShore(streets, roads, coast, rivers, alternate, direction, bounds, width))
                    return;
            }

            // Near a river mouth the road may fit where its seaward parcels do not.
            TryOrganicHarborAtShore(streets, roads, coast, rivers, shore, seaward, bounds, width,
                extraSetback: coast.CellSizeMeters * 0.5f);
        }

        private static bool TryOrganicHarborAtShore(OrganicStreetLayout streets, List<OrganicRiverRoad> roads,
            HydrologyPlan coast, List<OrganicRiverSegment> rivers, Vector2 shore, Vector2 seaward, Rect bounds,
            float width, float extraSetback = 0f)
        {
            var tangent = new Vector2(-seaward.y, seaward.x);
            var stationStep = Mathf.Max(48f, coast.CellSizeMeters * 2f);
            var offset = Mathf.Max(54f, coast.CellSizeMeters * 2f + width) + extraSetback;
            var count = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(bounds.width, bounds.height) * 0.22f / stationStep), 2, 6);
            var runs = TraceOrganicHarborRoad(coast, rivers, shore, seaward, tangent, stationStep, offset, count, width);
            foreach (var run in runs)
                if (TryBuildOrganicHarbor(streets, roads, coast, rivers, run, seaward, width))
                    return true;
            return false;
        }

        private static List<List<Vector2>> TraceOrganicHarborRoad(HydrologyPlan coast,
            List<OrganicRiverSegment> rivers, Vector2 shore, Vector2 seaward, Vector2 tangent,
            float step, float offset, int count, float width)
        {
            var runs = new List<List<Vector2>>();
            var run = new List<Vector2>();
            for (var i = -count; i <= count; i++)
            {
                var frame = shore + tangent * (i * step);
                if (!TrySampleOrganicHarborStation(coast, frame, seaward, offset, out var point))
                {
                    PushOrganicHarborRun(runs, ref run);
                    continue;
                }
                if (run.Count > 0 && !OrganicHarborSegmentIsDry(coast, rivers, run[^1], point, width * 0.5f))
                    PushOrganicHarborRun(runs, ref run);
                run.Add(point);
            }
            PushOrganicHarborRun(runs, ref run);
            runs.Sort((a, b) =>
                CityPerimeterBandGeometry.DistancePointToSegment(shore, a[0], a[^1]).CompareTo(
                CityPerimeterBandGeometry.DistancePointToSegment(shore, b[0], b[^1])));
            return runs;
        }

        private static void PushOrganicHarborRun(List<List<Vector2>> runs, ref List<Vector2> run)
        {
            if (run.Count >= 2)
                runs.Add(run);
            run = new List<Vector2>();
        }

        private static bool TrySampleOrganicHarborStation(
            HydrologyPlan coast, Vector2 frame, Vector2 seaward, float offset, out Vector2 station)
        {
            station = default;
            var step = coast.CellSizeMeters * 0.5f;
            var reach = Mathf.Max(110f, step * 8f);
            var foundOcean = false;
            for (var d = reach; d >= -reach; d -= step)
            {
                var point = frame + seaward * d;
                if (!OrganicCoastSegmentIsDry(coast, point, point, 0f))
                {
                    foundOcean = true;
                    continue;
                }
                if (!foundOcean)
                    continue;
                station = point - seaward * offset;
                return true;
            }
            return false;
        }

        private static bool OrganicHarborSegmentIsDry(HydrologyPlan coast, List<OrganicRiverSegment> rivers,
            Vector2 a, Vector2 b, float clearance) =>
            OrganicCoastSegmentIsDry(coast, a, b, clearance) &&
            !OrganicSegmentTouchesRiver(a, b, rivers, clearance);

        private static bool TryBuildOrganicHarbor(OrganicStreetLayout streets, List<OrganicRiverRoad> roads,
            HydrologyPlan coast, List<OrganicRiverSegment> rivers, List<Vector2> run, Vector2 seaward, float width)
        {
            if (!TryJoinOrganicHarbor(streets, roads, coast, rivers, run, width, out var station, out var join))
                return false;

            var harborPaths = new List<List<Vector2>> { run };
            if ((station - join).sqrMagnitude > 0.25f)
                harborPaths.Add(new List<Vector2> { join, station });

            var lotClearance = width * 0.5f;
            var survivors = streets.Blocks.FindAll(block => ClearsOrganicHarborPaths(harborPaths, block.Outline, lotClearance));
            var blocks = BuildOrganicHarborBlocks(streets, coast, rivers, run, seaward, lotClearance);
            blocks.RemoveAll(block => !IsOrganicHarborParcelClear(block.Outline, survivors) ||
                (harborPaths.Count > 1 && OrganicBankEntersBlock(harborPaths[1], block.Outline, lotClearance)));
            if (blocks.Count == 0)
                return false;

            streets.Blocks.Clear();
            streets.Blocks.AddRange(survivors);
            streets.Blocks.AddRange(blocks);
            WriteOrganicHarborJunctions(streets, roads, harborPaths, width);
            return true;
        }

        private static bool ClearsOrganicHarborPaths(List<List<Vector2>> paths, List<Vector2> outline, float clearance)
        {
            foreach (var path in paths)
                if (OrganicBankEntersBlock(path, outline, clearance))
                    return false;
            return true;
        }

        private static bool IsOrganicHarborParcelClear(List<Vector2> outline, List<OrganicStreetBlock> blocks)
        {
            var bounds = CityNamedAreaPolygonUtility.ComputeBounds(outline);
            foreach (var block in blocks)
                if (bounds.Overlaps(CityNamedAreaPolygonUtility.ComputeBounds(block.Outline)) &&
                    !HasFrontageSeparatingEdge(outline, block.Outline) &&
                    !HasFrontageSeparatingEdge(block.Outline, outline))
                    return false;
            return true;
        }

        private static void WriteOrganicHarborJunctions(OrganicStreetLayout streets, List<OrganicRiverRoad> roads,
            List<List<Vector2>> harbor, float width)
        {
            var knots = new List<List<OrganicRiverKnot>>(harbor.Count);
            streets.Streets.Clear();
            streets.DetailStreets.Clear();
            foreach (var road in roads)
                SplitOrganicHarborConnection(streets, road, harbor, width);
            foreach (var path in harbor)
                knots.Add(CollectOrganicFrontageKnots(streets, path));
            for (var i = 0; i < harbor.Count; i++)
            {
                AddOrganicHarborIntersection(harbor, knots[i], i);
                for (var j = 1; j < knots[i].Count; j++)
                    AddOrganicHarborStreet(streets, SliceOrganicRiverPath(harbor[i], knots[i][j - 1], knots[i][j]), width);
            }
        }

        private static void AddOrganicHarborIntersection(
            List<List<Vector2>> harbor, List<OrganicRiverKnot> knots, int path)
        {
            if (harbor.Count < 2)
                return;
            AddOrganicRiverIntersections(harbor[path], harbor[1 - path], knots);
            SortOrganicRiverKnots(knots);
        }

        private static void SplitOrganicHarborConnection(OrganicStreetLayout streets, OrganicRiverRoad road,
            List<List<Vector2>> harbor, float width)
        {
            var knots = OrganicRiverEndKnots(road.Points);
            foreach (var path in harbor)
                AddOrganicRiverIntersections(road.Points, path, knots);
            SortOrganicRiverKnots(knots);
            if (knots.Count == 2 && road.Source != null)
            {
                streets.DetailStreets.Add(road.Source);
                return;
            }
            for (var i = 1; i < knots.Count; i++)
                WriteOrganicRiverRoad(streets, SliceOrganicRiverPath(road.Points, knots[i - 1], knots[i]),
                    i == knots.Count - 1 ? road.Source : null, road.Source?.isOrganicRiverBridge == true, width);
        }

        private static bool TryJoinOrganicHarbor(OrganicStreetLayout streets, List<OrganicRiverRoad> roads,
            HydrologyPlan coast, List<OrganicRiverSegment> rivers, List<Vector2> run, float width,
            out Vector2 station, out Vector2 join)
        {
            station = join = default;
            var knots = CollectOrganicFrontageKnots(streets, run);
            if (knots.Count > 2)
            {
                station = join = knots[1].Point;
                return true;
            }

            var best = HarborReachMeters * HarborReachMeters * 1.8f;
            foreach (var candidate in run)
            foreach (var road in roads)
                PickOrganicHarborJoin(coast, rivers, candidate, road.Points, width, ref best, ref station, ref join);
            return best < HarborReachMeters * HarborReachMeters * 1.8f;
        }

        private static void PickOrganicHarborJoin(HydrologyPlan coast, List<OrganicRiverSegment> rivers,
            Vector2 candidate, List<Vector2> road, float width, ref float best, ref Vector2 station, ref Vector2 join)
        {
            for (var i = 1; i < road.Count; i++)
            {
                var a = road[i - 1];
                var b = road[i];
                var nearest = Vector2.Lerp(a, b, ResolveRiverSegmentProjection(b - a, candidate - a));
                var distance = (nearest - candidate).sqrMagnitude;
                if (distance >= best || !OrganicHarborSegmentIsDry(coast, rivers, candidate, nearest, width * 0.5f))
                    continue;
                best = distance;
                station = candidate;
                join = nearest;
            }
        }

        private static List<OrganicStreetBlock> BuildOrganicHarborBlocks(OrganicStreetLayout streets,
            HydrologyPlan coast, List<OrganicRiverSegment> rivers, List<Vector2> run,
            Vector2 seaward, float clearance)
        {
            var blocks = new List<OrganicStreetBlock>();
            var knots = CollectOrganicFrontageKnots(streets, run);
            for (var i = 1; i < knots.Count; i++)
            {
                var span = SliceOrganicRiverPath(run, knots[i - 1], knots[i]);
                for (var j = 1; j < span.Count; j++)
                    AddOrganicHarborBlock(blocks, streets, coast, rivers, span[j - 1], span[j], seaward, clearance);
            }
            return blocks;
        }

        private static void AddOrganicHarborBlock(List<OrganicStreetBlock> blocks, OrganicStreetLayout streets,
            HydrologyPlan coast, List<OrganicRiverSegment> rivers, Vector2 a, Vector2 b,
            Vector2 seaward, float clearance)
        {
            var delta = b - a;
            if (delta.magnitude < 36f)
                return;
            var direction = delta.normalized;
            var normal = new Vector2(-direction.y, direction.x);
            if (Vector2.Dot(normal, seaward) < 0f)
                (a, b, direction, normal) = (b, a, -direction, -normal);

            var frontA = a + direction * 6f + normal * (clearance + 0.2f);
            var frontB = b - direction * 6f + normal * (clearance + 0.2f);
            var outline = new List<Vector2>
            {
                frontA, frontA + normal * HarborParcelDepth, frontB + normal * HarborParcelDepth, frontB
            };
            if (!OrganicCoastOutlineIsDry(coast, outline, 1f) ||
                OrganicOutlineTouchesWater(outline, rivers, 4f) ||
                !OrganicHarborBlockClearsStreets(streets, outline, clearance) ||
                !IsOrganicHarborParcelClear(outline, blocks))
                return;
            var block = new OrganicStreetBlock(blocks.Count, OrganicHarborRow, outline) { IsHarborFrontage = true };
            for (var i = 1; i < outline.Count; i++)
                block.OpenEdges.Add((outline[i - 1], outline[i]));
            blocks.Add(block);
        }

        private static bool OrganicHarborBlockClearsStreets(
            OrganicStreetLayout streets, List<Vector2> outline, float clearance)
        {
            for (var i = 0; i < outline.Count; i++)
                if (!OrganicFrontageEdgeClearsRoads(streets, outline[i], outline[(i + 1) % outline.Count], clearance))
                    return false;
            return true;
        }

        private static void AddOrganicHarborStreet(OrganicStreetLayout streets, List<Vector2> points, float width) =>
            streets.DetailStreets.Add(new RoadPolyline
            {
                roadClass = RoadClass.Local,
                widthMeters = width,
                preserveWorldPath = true,
                isOrganicHarborAccess = true,
                pointsXZ = points
            });
    }
}
