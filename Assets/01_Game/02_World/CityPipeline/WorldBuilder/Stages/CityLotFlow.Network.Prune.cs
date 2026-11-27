using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // After the ground pass, a plan street can have lost its block or its link. Keep the town one
    // built-up area and remove links that now land on open ground.
    public static partial class CityLotFlow
    {
        /// <summary>
        ///     A short street fragment whose end touches nothing is a spur into open ground. A trim
        ///     splits a street at water into pieces; join the piece back to the nearest street.
        /// </summary>
        public static int ConnectDanglingStreetEnds(List<CityNamedArea> blocks, List<RoadPolyline> roads,
            LandformField field, InlandWaterFootprintPlan water, float seaLevel)
        {
            if (blocks == null || blocks.Count == 0 || roads == null)
                return 0;
            var added = 0;
            for (var pass = 0; pass < 2; pass++)
            {
                var changed = 0;
                var existing = roads.Count;
                for (var r = 0; r < existing; r++)
                {
                    var points = roads[r].pointsXZ;
                    if (points == null || points.Count < 2 || PolylineLength(points) > 150f)
                        continue;
                    for (var end = 0; end < 2; end++)
                    {
                        var point = end == 0 ? points[0] : points[points.Count - 1];
                        if (TouchesAnyRoad(roads, r, point))
                            continue;
                        var join = NearestRoadJoin(roads, r, point, blocks, field, water, seaLevel);
                        if (join == null)
                            continue;
                        join.id = 940000 + added++;
                        roads.Add(join);
                        changed++;
                    }
                }

                if (changed == 0)
                    break;
            }

            return added;
        }

        private static RoadPolyline NearestRoadJoin(List<RoadPolyline> roads, int skip, Vector2 end,
            List<CityNamedArea> blocks, LandformField field, InlandWaterFootprintPlan water, float seaLevel)
        {
            RoadPolyline best = null;
            var bestDistance = 60f;
            for (var r = 0; r < roads.Count; r++)
            {
                if (r == skip)
                    continue;
                var points = roads[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                {
                    var closest = ClosestPointOnRoad(end, points[i - 1], points[i]);
                    var distance = Vector2.Distance(end, closest);
                    if (distance >= bestDistance || distance < 1f ||
                        !ConnectorClear(end, closest, blocks, null, field, water, seaLevel))
                        continue;
                    bestDistance = distance;
                    best = new RoadPolyline { roadClass = RoadClass.Local, widthMeters = 7f };
                    best.pointsXZ.Add(end);
                    best.pointsXZ.Add(closest);
                }
            }

            return best;
        }

        /// <summary>A street island with no continuous route to the town is not part of the town.</summary>
        public static void DropDisconnectedComponents(List<CityNamedArea> blocks, List<RoadPolyline> roads)
        {
            DropDanglingLinks(roads);
            // A shore block fronts the shore road; it is not a town block for a road decision.
            var townBlocks = blocks.FindAll(block => !IsShoreBlock(block));
            TrimFarShoreRuns(townBlocks, roads);
            // A shore run on a small town's edge is the only street along that water; dropping it
            // turns the shore into a bare grid. The main city is the one built-up area, so only
            // there does a second island go.
            if (townBlocks.Count < 110)
                return;
            if (roads.Count < 2)
                return;
            var component = RoadComponents(roads, out var count);
            if (count <= 1)
                return;
            var main = MainComponent(townBlocks, roads, component, count);
            for (var r = roads.Count - 1; r >= 0; r--)
                if (component[r] != main && !roads[r].isShoreAccess)
                    roads.RemoveAt(r);
        }

        // The longest link that may join a shore run to a street.
        private const float ShoreLinkReach = 150f;

        /// <summary>
        ///     How many of the nearest pairs a group may try. DropDanglingLinks removes a link over
        ///     ShoreLinkReach to a shore run, so a shore run with a nearer pair tries only those.
        /// </summary>
        private static int PairsInShoreReach(List<RoadPolyline> roads, int[] component, int target,
            List<(float D, int I, int J)> pairs)
        {
            var near = pairs.FindIndex(pair => pair.D > ShoreLinkReach * ShoreLinkReach);
            return IsShoreRun(roads, component, target) && near > 0 ? near : pairs.Count;
        }

        private static bool IsShoreRun(List<RoadPolyline> roads, int[] component, int target)
        {
            for (var r = 0; r < roads.Count; r++)
                if (component[r] == target && roads[r].isShoreAccess)
                    return true;
            return false;
        }

        /// <summary>Where a group may land on the town: street nodes, thinned to a cap. A shore run also gets
        /// the street point nearest each of its own points, since the nodes can all lie past its reach where
        /// the street itself passes close by.</summary>
        private static List<Vector2> SinkPoints(List<RoadPolyline> roads, int[] component, bool[] inMain,
            int target, List<Vector2> sources)
        {
            var sinks = MainPoints(roads, inMain, 240);
            if (!HasWaterfrontRoad(roads, component, target))
                return sinks;
            for (var s = 0; s < sources.Count; s++)
                if (NearestMainPoint(roads, inMain, sources[s], out var nearest))
                    sinks.Add(nearest);
            return sinks;
        }

        // A block perimeter carries the shore flag too; only a road laid along the water has an id in this range.
        private static bool HasWaterfrontRoad(List<RoadPolyline> roads, int[] component, int target)
        {
            for (var r = 0; r < roads.Count; r++)
                if (component[r] == target && roads[r].id >= 500000 && roads[r].id < 580000)
                    return true;
            return false;
        }

        private static bool NearestMainPoint(List<RoadPolyline> roads, bool[] inMain, Vector2 point,
            out Vector2 nearest)
        {
            nearest = default;
            var best = ShoreLinkReach * ShoreLinkReach;
            for (var r = 0; r < roads.Count; r++)
            {
                if (!inMain[r])
                    continue;
                var points = roads[r].pointsXZ;
                for (var p = 1; p < points.Count; p++)
                {
                    var candidate = ClosestPointOnRoad(point, points[p - 1], points[p]);
                    var distance = (candidate - point).sqrMagnitude;
                    if (distance >= best)
                        continue;
                    best = distance;
                    nearest = candidate;
                }
            }

            return best < ShoreLinkReach * ShoreLinkReach;
        }

        /// <summary>
        ///     A shore run keeps the stretch between its first and last point that a link could reach
        ///     from the town; the tails past it, or a run with no such stretch, are not its shore street.
        /// </summary>
        private static void TrimFarShoreRuns(List<CityNamedArea> blocks, List<RoadPolyline> roads)
        {
            for (var r = roads.Count - 1; r >= 0; r--)
            {
                if (!roads[r].isShoreAccess)
                    continue;
                var points = roads[r].pointsXZ;
                var first = points.FindIndex(point => TownWithin(blocks, roads, point));
                var last = points.FindLastIndex(point => TownWithin(blocks, roads, point));
                if (last <= first)
                {
                    roads.RemoveAt(r);
                    continue;
                }

                points.RemoveRange(last + 1, points.Count - last - 1);
                points.RemoveRange(0, first);
            }
        }

        private static bool TownWithin(List<CityNamedArea> blocks, List<RoadPolyline> roads, Vector2 point)
        {
            // A block near the run gets side streets later, and they join it.
            if (BlockDistance(blocks, point) <= ShoreLinkReach)
                return true;
            foreach (var road in roads)
            {
                if (road.isShoreAccess)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    if (PointSegmentDistance(point, road.pointsXZ[i - 1], road.pointsXZ[i]) <= ShoreLinkReach)
                        return true;
            }

            return false;
        }

        /// <summary>A regional link whose far end lands on no street is a road to nowhere.</summary>
        private static void DropDanglingLinks(List<RoadPolyline> roads)
        {
            // A link can end on another link that the same pass removes.
            for (var count = -1; count != roads.Count;)
            {
                count = roads.Count;
                DropDanglingLinksOnce(roads);
            }
        }

        private static void DropDanglingLinksOnce(List<RoadPolyline> roads)
        {
            for (var r = roads.Count - 1; r >= 0; r--)
            {
                var road = roads[r];
                if (road.id < 580000 || road.id >= 590000 || road.pointsXZ.Count < 2)
                    continue;
                if (TouchesAnyRoad(roads, r, road.pointsXZ[0]) &&
                    TouchesAnyRoad(roads, r, road.pointsXZ[road.pointsXZ.Count - 1]))
                {
                    // A long link to a shore run is the diagonal spur across open ground, not a street.
                    if (PolylineLength(road.pointsXZ) > ShoreLinkReach &&
                        (ReachesShore(roads, r, road.pointsXZ[0]) ||
                         ReachesShore(roads, r, road.pointsXZ[road.pointsXZ.Count - 1])))
                    {
                        roads.RemoveAt(r);
                    }

                    continue;
                }

                roads.RemoveAt(r);
            }
        }

        /// <summary>On a shore run, or on a link whose other end is on one: the waterline link the
        /// water trim keeps would otherwise carry a long spur to the run.</summary>
        private static bool ReachesShore(List<RoadPolyline> roads, int index, Vector2 point)
        {
            if (TouchesShoreRoad(roads, index, point))
                return true;
            for (var r = 0; r < roads.Count; r++)
            {
                var link = roads[r];
                if (r == index || link.id < 580000 || link.id >= 590000 || link.pointsXZ.Count != 2)
                    continue;
                for (var e = 0; e < 2; e++)
                    if (Vector2.Distance(link.pointsXZ[e], point) <= 2f &&
                        TouchesShoreRoad(roads, r, link.pointsXZ[1 - e]))
                        return true;
            }

            return false;
        }

        private static bool TouchesShoreRoad(List<RoadPolyline> roads, int index, Vector2 point)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                if (r == index || !roads[r].isShoreAccess)
                    continue;
                var points = roads[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                    if (PointSegmentDistance(point, points[i - 1], points[i]) <= 2f)
                        return true;
            }

            return false;
        }

        private static int MainComponent(List<CityNamedArea> blocks, List<RoadPolyline> roads,
            int[] component, int count)
        {
            var served = new int[count];
            for (var b = 0; b < blocks.Count; b++)
            {
                var seen = new bool[count];
                for (var r = 0; r < roads.Count; r++)
                    if (!seen[component[r]] && BlockHasRoad(blocks[b], roads, r, 25f))
                    {
                        seen[component[r]] = true;
                        served[component[r]]++;
                    }
            }

            var best = 0;
            for (var c = 1; c < count; c++)
                if (served[c] > served[best] ||
                    (served[c] == served[best] &&
                     ComponentLength(roads, component, c) > ComponentLength(roads, component, best)))
                    best = c;
            return best;
        }

        private static float ComponentLength(List<RoadPolyline> roads, int[] component, int target)
        {
            var length = 0f;
            for (var r = 0; r < roads.Count; r++)
                if (component[r] == target)
                    length += PolylineLength(roads[r].pointsXZ);
            return length;
        }
    }
}
