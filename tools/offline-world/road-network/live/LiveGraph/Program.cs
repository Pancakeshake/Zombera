using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace LiveGraph
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            var roadsPath = args[0];
            var sitesPath = args.Length > 1
                ? args[1]
                : @"A:\Zombera\artifacts\offline-world\chain\seed-1\sites.json";
            var roads = LoadRoads(roadsPath);
            var centers = LoadCityCenters(sitesPath);
            var graph = TrafficLaneGraphBuilder.Build(roads, new TrafficLaneGraphSettings());
            var n = graph.LaneCount;
            var weakParent = new int[n];
            var reverse = new List<int>[n];
            for (var i = 0; i < n; i++)
            {
                weakParent[i] = i;
                reverse[i] = new List<int>();
            }

            for (var i = 0; i < n; i++)
                foreach (var successor in graph.Lanes[i].Successors)
                {
                    Union(weakParent, i, successor.LaneId);
                    reverse[successor.LaneId].Add(i);
                }

            var weakRoots = new Dictionary<int, int>();
            for (var i = 0; i < n; i++)
            {
                var root = Find(weakParent, i);
                weakRoots.TryGetValue(root, out var count);
                weakRoots[root] = count + 1;
            }

            var order = FinishOrder(graph);
            var component = new int[n];
            for (var i = 0; i < n; i++)
                component[i] = -1;
            var componentCount = 0;
            for (var i = order.Count - 1; i >= 0; i--)
            {
                var lane = order[i];
                if (component[lane] >= 0)
                    continue;
                AssignComponent(lane, componentCount, component, reverse);
                componentCount++;
            }

            var strongSizes = new int[componentCount];
            for (var i = 0; i < n; i++)
                strongSizes[component[i]]++;
            var largestStrong = 0;
            foreach (var size in strongSizes)
                if (size > largestStrong)
                    largestStrong = size;

            var cities = 0;
            foreach (var center in centers)
            {
                if (!graph.TryGetNearestLane(new Vector3(center.x, 0f, center.y), out var lane, out _))
                    continue;
                if (strongSizes[component[lane]] == largestStrong)
                    cities++;
            }

            var share = n == 0 ? 0.0 : 100.0 * largestStrong / n;
            Console.WriteLine("lanes=" + n + " weak=" + weakRoots.Count + " stranded=" + graph.StrandedLaneCount +
                              " largest_strong_pct=" + share.ToString("0.0", CultureInfo.InvariantCulture) +
                              " cities=" + cities + "/" + centers.Count);
            if (args.Length > 2)
                WriteComponents(args[2], graph, roads, weakParent, component, strongSizes, largestStrong);
            return 0;
        }

        private static void WriteComponents(
            string path,
            TrafficLaneGraph graph,
            List<RoadPolyline> roads,
            int[] weakParent,
            int[] component,
            int[] strongSizes,
            int largestStrong)
        {
            var weak = new Dictionary<int, SortedSet<int>>();
            var strongLargest = new SortedSet<int>();
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var roadId = roads[graph.Lanes[i].RoadIndex].id;
                var root = Find(weakParent, i);
                if (!weak.TryGetValue(root, out var set))
                    weak[root] = set = new SortedSet<int>();
                set.Add(roadId);
                if (strongSizes[component[i]] == largestStrong)
                    strongLargest.Add(roadId);
            }

            using var w = new StreamWriter(path);
            w.Write("{\"weak\":[");
            var first = true;
            foreach (var set in weak.Values)
            {
                if (!first) w.Write(",");
                first = false;
                w.Write("[");
                var firstId = true;
                foreach (var id in set)
                {
                    if (!firstId) w.Write(",");
                    firstId = false;
                    w.Write(id);
                }

                w.Write("]");
            }

            w.Write("],\"largestStrong\":[");
            var firstStrong = true;
            foreach (var id in strongLargest)
            {
                if (!firstStrong) w.Write(",");
                firstStrong = false;
                w.Write(id);
            }

            w.Write("]}\n");
        }

        private static List<RoadPolyline> LoadRoads(string path)
        {
            var roads = new List<RoadPolyline>();
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var p in doc.RootElement.GetProperty("polylines").EnumerateArray())
            {
                var road = new RoadPolyline
                {
                    id = p.GetProperty("id").GetInt32(),
                    roadClass = Enum.Parse<RoadClass>(p.GetProperty("roadClass").GetString()),
                    widthMeters = (float)p.GetProperty("widthMeters").GetDouble()
                };
                foreach (var q in p.GetProperty("pointsXZ").EnumerateArray())
                    road.pointsXZ.Add(new Vector2((float)q[0].GetDouble(), (float)q[1].GetDouble()));
                roads.Add(road);
            }

            return roads;
        }

        private static List<Vector2> LoadCityCenters(string path)
        {
            var centers = new List<Vector2>();
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var site in doc.RootElement.GetProperty("citySites").EnumerateArray())
            {
                var c = site.GetProperty("CenterXZ");
                centers.Add(new Vector2((float)c[0].GetDouble(), (float)c[1].GetDouble()));
            }

            return centers;
        }

        private static List<int> FinishOrder(TrafficLaneGraph graph)
        {
            var order = new List<int>(graph.LaneCount);
            var seen = new bool[graph.LaneCount];
            for (var start = 0; start < graph.LaneCount; start++)
            {
                if (seen[start])
                    continue;
                seen[start] = true;
                var stack = new Stack<(int Lane, int Next)>();
                stack.Push((start, 0));
                while (stack.Count > 0)
                {
                    var (lane, next) = stack.Pop();
                    var successors = graph.Lanes[lane].Successors;
                    if (next < successors.Count)
                    {
                        stack.Push((lane, next + 1));
                        var child = successors[next].LaneId;
                        if (!seen[child])
                        {
                            seen[child] = true;
                            stack.Push((child, 0));
                        }

                        continue;
                    }

                    order.Add(lane);
                }
            }

            return order;
        }

        private static void AssignComponent(int start, int componentId, int[] component, List<int>[] reverse)
        {
            component[start] = componentId;
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var lane = stack.Pop();
                foreach (var parent in reverse[lane])
                {
                    if (component[parent] >= 0)
                        continue;
                    component[parent] = componentId;
                    stack.Push(parent);
                }
            }
        }

        private static int Find(int[] parent, int value)
        {
            while (parent[value] != value)
            {
                parent[value] = parent[parent[value]];
                value = parent[value];
            }

            return value;
        }

        private static void Union(int[] parent, int a, int b)
        {
            var rootA = Find(parent, a);
            var rootB = Find(parent, b);
            if (rootA != rootB)
                parent[rootB] = rootA;
        }
    }
}
