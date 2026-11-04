using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using UnityEngine;
using Zombera.OfflineCityLayout;

using Zombera.World.Roads;

namespace RealNet
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            var seed = int.Parse(args[0]);
            var outPath = args[1];
            var mode = args.Length > 2 ? args[2] : "head";   // head | nojoin | stack(same dll, join)
            Environment.SetEnvironmentVariable("CITY_LAYOUT_OUT", Path.Combine(Path.GetTempPath(), "rn03lab"));
            var run = CityLayoutDriver.Run(seed, false);
            var s20 = run.Stage20;
            var template = s20.TemplateLayout;
            var settings = s20.Settings;
            var network = new RoadNetworkRuntime(seed);
            var t = typeof(CityMathRoadLayout);
            var genType = typeof(CityMathRoadLayoutGenerator);
            MethodInfo renum = null;
            foreach (var ty in typeof(CityMathRoadLayout).Assembly.GetTypes())
            {
                if (ty.Name != "CityPrefabRoadNetworkBuilder") continue;
                renum = ty.GetMethod("RenumberRoads", BindingFlags.NonPublic | BindingFlags.Static);
                break;
            }
            for (var i = 0; i < s20.Sites.Count; i++)
            {
                var site = s20.Sites[i];
                if (!site.GenerateStreetGrid) continue;
                var layout = new CityMathRoadLayout();
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (f.GetCustomAttribute<NonSerializedAttribute>() == null) f.SetValue(layout, f.GetValue(template));
                }
                layout.centerXZ = site.CenterXZ;
                layout.layoutSeed = site.LayoutSeed;
                layout.generateStreetGrid = true;
                layout.generateArterialRing = true;
                layout.generateHighwayExits = false;
                layout.guaranteedHighwayExitCount = 0;
                layout.randomizeCityExtents = false;
                layout.cityRadiusMeters = Mathf.Max(site.HalfWidthMeters, site.HalfDepthMeters);
                layout.cityHalfWidthMinMeters = site.HalfWidthMeters;
                layout.cityHalfWidthMaxMeters = site.HalfWidthMeters;
                layout.cityHalfDepthMinMeters = site.HalfDepthMeters;
                layout.cityHalfDepthMaxMeters = site.HalfDepthMeters;
                var net = CityMathRoadLayoutGenerator.Generate(layout, settings, site.AreaSeed);
                if (renum != null) renum.Invoke(null, new object[] { net, i * 100000 });
                foreach (var r in net.Roads) network.AddRoad(r);
            }
            var chain = Path.Combine("A:\\Zombera\\artifacts\\offline-world\\chain", "seed-" + seed, "roads-final.json");
            using (var doc = JsonDocument.Parse(File.ReadAllText(chain)))
            {
                foreach (var p in doc.RootElement.GetProperty("polylines").EnumerateArray())
                {
                    if (p.GetProperty("roadClass").GetString() != "Highway") continue;
                    var road = new RoadPolyline
                    {
                        id = p.GetProperty("id").GetInt32(),
                        roadClass = RoadClass.Highway,
                        widthMeters = (float)p.GetProperty("widthMeters").GetDouble()
                    };
                    foreach (var q in p.GetProperty("pointsXZ").EnumerateArray())
                        road.pointsXZ.Add(new Vector2((float)q[0].GetDouble(), (float)q[1].GetDouble()));
                    network.AddRoad(road);
                }
            }
            string joinInfo = "none";
            if (mode != "nojoin")
            {
                var res = HighwayCityJoinBuilder.Apply(network);
                joinInfo = res.Joins + "/" + res.Welded + "/" + res.Unjoined;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            using (var w = new StreamWriter(outPath))
            {
                w.Write("{\"polylines\":[");
                var first = true;
                foreach (var r in network.Roads)
                {
                    if (!first) w.Write(",");
                    first = false;
                    w.Write("{\"id\":" + r.id + ",\"roadClass\":\"" + r.roadClass + "\",\"widthMeters\":" +
                            r.widthMeters.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                            ",\"preserveWorldPath\":" + (r.preserveWorldPath ? "true" : "false") +
                            ",\"curvedMarkers\":false,\"pointsXZ\":[");
                    for (var k = 0; k < r.pointsXZ.Count; k++)
                    {
                        if (k > 0) w.Write(",");
                        w.Write("[" + r.pointsXZ[k].x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                                r.pointsXZ[k].y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "]");
                    }
                    w.Write("]}");
                }
                w.Write("]}\n");
            }
            Console.WriteLine("seed=" + seed + " roads=" + network.Roads.Count + " join=" + joinInfo);
            if (args.Length > 3 && args[3] == "graph")
            {
                var g = Zombera.World.Traffic.TrafficLaneGraphBuilder.Build(
                    network.Roads, new Zombera.World.Traffic.TrafficLaneGraphSettings());
                var metrics = Measure(g, network.Roads, s20.Sites);
                metrics.Seed = seed;
                Console.WriteLine("graph lanes=" + metrics.Lanes + " weak=" + metrics.WeakComponents +
                                  " strong=" + metrics.StrongComponents + " stranded=" + g.StrandedLaneCount +
                                  " largest_weak_pct=" + metrics.LargestWeakShare +
                                  " largest_strong_pct=" + metrics.LargestStrongShare +
                                  " cities=" + metrics.CitiesInLargestStrong + "/" + metrics.Cities);
                if (args.Length > 4)
                    File.WriteAllText(args[4], JsonSerializer.Serialize(metrics,
                        new JsonSerializerOptions { WriteIndented = true }));
            }
            return 0;
        }

        private sealed class GraphMetrics
        {
            public int Seed { get; set; }
            public int Lanes { get; set; }
            public int WeakComponents { get; set; }
            public double LargestWeakShare { get; set; }
            public int StrongComponents { get; set; }
            public double LargestStrongShare { get; set; }
            public int Cities { get; set; }
            public int CitiesInLargestStrong { get; set; }
            public int DeadEndLanes { get; set; }
            public int UTurnOnlyLanes { get; set; }
            public int HighwayEndsUTurnOnly { get; set; }
            public int DuplicateDrops { get; set; }
            public int Junctions { get; set; }
        }

        private static GraphMetrics Measure(
            Zombera.World.Traffic.TrafficLaneGraph graph,
            IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<SiteInfo> sites)
        {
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

            var weakSizes = new Dictionary<int, int>();
            for (var i = 0; i < n; i++)
            {
                var root = Find(weakParent, i);
                weakSizes.TryGetValue(root, out var count);
                weakSizes[root] = count + 1;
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
            var largestWeak = Max(weakSizes.Values);
            var largestStrong = Max(strongSizes);
            var metrics = new GraphMetrics
            {
                Lanes = n,
                WeakComponents = weakSizes.Count,
                LargestWeakShare = Share(largestWeak, n),
                StrongComponents = componentCount,
                LargestStrongShare = Share(largestStrong, n),
                Cities = sites.Count,
                DuplicateDrops = graph.DroppedDuplicateRoadCount,
                Junctions = CountJunctions(graph)
            };

            CountTurns(graph, roads, metrics);
            CountCities(graph, sites, component, largestStrong, metrics);
            return metrics;
        }

        private static void CountTurns(
            Zombera.World.Traffic.TrafficLaneGraph graph,
            IReadOnlyList<RoadPolyline> roads,
            GraphMetrics metrics)
        {
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                var successors = lane.Successors;
                if (successors.Count == 0)
                {
                    metrics.DeadEndLanes++;
                    continue;
                }

                var onlyUTurn = true;
                for (var s = 0; s < successors.Count; s++)
                    if (successors[s].Turn != Zombera.World.Traffic.TrafficTurnKind.UTurn)
                        onlyUTurn = false;
                if (!onlyUTurn)
                    continue;

                metrics.UTurnOnlyLanes++;
                if (roads[lane.RoadIndex].roadClass == RoadClass.Highway)
                    metrics.HighwayEndsUTurnOnly++;
            }
        }

        private static void CountCities(
            Zombera.World.Traffic.TrafficLaneGraph graph,
            IReadOnlyList<SiteInfo> sites,
            int[] component,
            int largestStrong,
            GraphMetrics metrics)
        {
            for (var i = 0; i < sites.Count; i++)
            {
                var center = sites[i].CenterXZ;
                if (!graph.TryGetNearestLane(new Vector3(center.x, 0f, center.y), out var lane, out _))
                    continue;
                var size = 0;
                for (var k = 0; k < component.Length; k++)
                    if (component[k] == component[lane])
                        size++;
                if (size == largestStrong)
                    metrics.CitiesInLargestStrong++;
            }
        }

        private static int CountJunctions(Zombera.World.Traffic.TrafficLaneGraph graph)
        {
            var count = 0;
            for (var i = 0; i < graph.NodeCount; i++)
                if (graph.Nodes[i].Degree >= 3)
                    count++;
            return count;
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

        private static List<int> FinishOrder(Zombera.World.Traffic.TrafficLaneGraph graph)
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

        private static void AssignComponent(
            int start,
            int componentId,
            int[] component,
            List<int>[] reverse)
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

        private static int Max(IEnumerable<int> values)
        {
            var max = 0;
            foreach (var value in values)
                if (value > max)
                    max = value;
            return max;
        }

        private static double Share(int value, int total) =>
            total == 0 ? 0.0 : Math.Round(100.0 * value / total, 4);
    }
}
