using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // R143: a river running along a grid street line drops that street, so two adjacent block rows
    // become two street networks even though the blocks touch. Join those networks with the same
    // legal bridge rule; a network that cannot get one is not part of the town and its blocks go.
    public static partial class CityStreetFirstLayout
    {
        private static void JoinRiverComponents(List<RoadPolyline> roads,
            Surface surface, Vector2 center, ref int id)
        {
            if (roads.Count < 2)
                return;
            var parent = new int[roads.Count];
            var node = new Dictionary<long, int>(roads.Count * 2);
            var owner = new List<int>(roads.Count * 2);
            for (var r = 0; r < roads.Count; r++)
            {
                parent[r] = r;
                var line = roads[r].pointsXZ;
                for (var p = 0; p < line.Count; p++)
                {
                    var key = NodeKey(line[p]);
                    if (!node.TryGetValue(key, out var index))
                    {
                        node[key] = index = owner.Count;
                        owner.Add(r);
                    }
                    else
                    {
                        Union(parent, owner[index], r);
                    }
                }
            }

            var main = MainRoad(roads, center);
            var added = new List<RoadPolyline>();
            var roots = new HashSet<int>();
            for (var r = 0; r < roads.Count; r++)
                roots.Add(Find(parent, r));
            if (roots.Count == roads.Count)
                return;
            for (var r = 0; r < roads.Count; r++)
            {
                if (Find(parent, r) == Find(parent, main))
                    continue;
                if (!TryComponentBridge(roads, parent, main, r, surface, out var a, out var b))
                    continue;
                var bridge = new RoadPolyline
                {
                    id = id++, roadClass = RoadClass.Local, widthMeters = 6f, isOrganicRiverBridge = true
                };
                bridge.pointsXZ.Add(a);
                bridge.pointsXZ.Add(b);
                added.Add(bridge);
                Union(parent, r, main);
            }

            for (var r = 0; r < added.Count; r++)
                roads.Add(added[r]);
        }

        private static int MainRoad(List<RoadPolyline> roads, Vector2 center)
        {
            var best = 0;
            var bestDistance = float.MaxValue;
            for (var r = 0; r < roads.Count; r++)
            {
                var line = roads[r].pointsXZ;
                for (var i = 0; i < line.Count; i++)
                {
                    var distance = (line[i] - center).sqrMagnitude;
                    if (distance >= bestDistance)
                        continue;
                    bestDistance = distance;
                    best = r;
                }
            }

            return best;
        }

        private static bool TryComponentBridge(List<RoadPolyline> roads, int[] parent, int mainRoad,
            int otherRoad, Surface surface, out Vector2 from, out Vector2 to)
        {
            from = to = Vector2.zero;
            var best = float.MaxValue;
            var found = false;
            var main = Find(parent, mainRoad);
            for (var r = 0; r < roads.Count; r++)
            {
                if (Find(parent, r) != Find(parent, otherRoad))
                    continue;
                var line = roads[r].pointsXZ;
                for (var i = 0; i < line.Count; i++)
                for (var m = 0; m < roads.Count; m++)
                {
                    if (Find(parent, m) != main)
                        continue;
                    var target = roads[m].pointsXZ;
                    for (var j = 0; j < target.Count; j++)
                    {
                        var distance = (line[i] - target[j]).sqrMagnitude;
                        if (distance >= best || distance > 400f * 400f ||
                            !LegalBridge(surface, line[i], target[j]))
                            continue;
                        best = distance;
                        from = line[i];
                        to = target[j];
                        found = true;
                    }
                }
            }

            return found;
        }

        private static long NodeKey(Vector2 point) =>            ((long)Mathf.RoundToInt(point.x * 100f) << 32) ^ (uint)Mathf.RoundToInt(point.y * 100f);

        private static int Find(int[] parent, int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }

        private static void Union(int[] parent, int a, int b)
        {
            var root = Find(parent, a);
            var other = Find(parent, b);
            if (root != other)
                parent[other] = root;
        }
    }
}
