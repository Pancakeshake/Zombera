using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        /// <summary>Rings: least-cost loops through six stops in a band around the core.</summary>
        private List<List<Vector2>> RingRoads()
        {
            var core = CellWorld(_coreX - _x0, _coreZ - _z0);
            var distance = new float[_inside.Length];
            var reachList = new List<float>();
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                if (!_inside[i])
                    continue;
                distance[i] = Vector2.Distance(CellWorld(lx, lz), core);
                reachList.Add(distance[i]);
            }

            var roads = new List<List<Vector2>>();
            if (reachList.Count == 0)
                return roads;
            reachList.Sort();
            var reach = reachList[Mathf.Clamp(
                Mathf.RoundToInt(0.9f * (reachList.Count - 1)), 0, reachList.Count - 1)];
            for (var share = 0; share < 2; share++)
                AddRing(roads, core, distance, reach, share == 0 ? 0.35f : 0.7f);
            return roads;
        }

        private void AddRing(List<List<Vector2>> roads, Vector2 core, float[] distance, float reach, float share)
        {
            var radius = share * reach;
            var band = new bool[_inside.Length];
            for (var i = 0; i < band.Length; i++)
                band[i] = _inside[i] && !_water[i] && distance[i] > 0.7f * radius && distance[i] < 1.3f * radius;
            var stops = new List<int>();
            for (var k = 0; k < 6; k++)
            {
                var angle = k * Mathf.PI / 3f;
                var target = core + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                var nearest = NearestInBand(band, target);
                if (nearest >= 0 && Vector2.Distance(CellWorld(nearest % _cols, nearest / _cols), target) < 0.4f * radius)
                    stops.Add(nearest);
            }

            for (var k = 0; k < stops.Count; k++)
            {
                var a = stops[k];
                var b = stops[(k + 1) % stops.Count];
                var tree = LeastCostTree(a, band);
                var cells = PathTo(tree.Prev, b);
                if (cells.Count > 1 && LocalCell(cells[0]) == a)
                    roads.Add(Curve(cells, 3));
            }
        }

        private int NearestInBand(bool[] band, Vector2 target)
        {
            var best = -1;
            var reach = float.MaxValue;
            for (var i = 0; i < band.Length; i++)
            {
                if (!band[i])
                    continue;
                var d = Vector2.Distance(CellWorld(i % _cols, i / _cols), target);
                if (d >= reach)
                    continue;
                reach = d;
                best = i;
            }

            return best;
        }

        /// <summary>Least-cost link from each end of a coast road to the nearest arterial or ring.</summary>
        private List<List<Vector2>> TieIn(List<List<Vector2>> roads, List<List<Vector2>> network)
        {
            var links = new List<List<Vector2>>();
            if (roads.Count == 0 || network.Count == 0)
                return links;
            var net = RasterLines(network, 1);
            for (var r = 0; r < roads.Count; r++)
            {
                AddTie(links, net, roads[r][0]);
                AddTie(links, net, roads[r][^1]);
            }

            return links;
        }

        private void AddTie(List<List<Vector2>> links, bool[] net, Vector2 tip)
        {
            var tree = LeastCostTree(LocalCell(tip), null);
            var goal = -1;
            var best = float.PositiveInfinity;
            for (var i = 0; i < net.Length; i++)
            {
                if (!net[i] || tree.Dist[i] >= best)
                    continue;
                best = tree.Dist[i];
                goal = i;
            }

            if (goal < 0)
                return;
            var cells = PathTo(tree.Prev, goal);
            if (cells.Count > 1 && cells.Count * _cell <= 1500f)
                links.Add(Curve(cells, 3));
        }
        /// <summary>Smoothing moves the middle of a street but not its ends, so a street that met another one
        /// mid-span ends up to a cell off it. Pull each end back onto the nearest other street within reach.</summary>
        private void SnapEnds(List<OrganicStreet> streets)
        {
            var reach = 1.5f * _cell;
            // An end that met another street's end segment is left off it when that end snaps on: repeat.
            for (var pass = 0; pass < 3; pass++)
            for (var s = 0; s < streets.Count; s++)
            {
                var points = streets[s].Points;
                if (points.Length < 2)
                    continue;
                points[0] = NearestOnOtherStreet(streets, s, points[0], reach);
                points[^1] = NearestOnOtherStreet(streets, s, points[^1], reach);
            }
        }

        private static Vector2 NearestOnOtherStreet(List<OrganicStreet> streets, int self, Vector2 end, float reach)
        {
            var best = end;
            var bestDistance = reach;
            for (var o = 0; o < streets.Count; o++)
            {
                var points = streets[o].Points;
                for (var i = 1; i < points.Length && o != self; i++)
                {
                    var segment = points[i] - points[i - 1];
                    var t = Mathf.Clamp01(Vector2.Dot(end - points[i - 1], segment) / Mathf.Max(segment.sqrMagnitude, 1e-6f));
                    var closest = points[i - 1] + segment * t;
                    var distance = Vector2.Distance(end, closest);
                    if (distance < 1e-3f)
                        return end; // already joined
                    if (distance < bestDistance)
                        (best, bestDistance) = (closest, distance);
                }
            }

            return best;
        }
    }
}
