using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using UnityEngine;
using Zombera.OfflineCityLayout;
using Zombera.World.Roads;
using Zombera.World.Traffic;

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
                var g = TrafficLaneGraphBuilder.Build(network.Roads, new TrafficLaneGraphSettings());
                var comps = BuildComponents(g);
                var largest = 0;
                for (var c = 0; c < comps.Count; c++)
                    if (comps.LaneCounts[c] > largest) largest = comps.LaneCounts[c];
                Console.WriteLine("graph lanes=" + g.LaneCount + " weak=" + comps.Count + " stranded=" + g.StrandedLaneCount +
                                  " largest_lane_pct=" + (g.LaneCount == 0 ? 0.0 : 100.0 * largest / g.LaneCount));
                if (args.Length > 4) WriteLaneGraph(args[4], seed, g, comps, network.Roads);
            }
            return 0;
        }

        private sealed class LaneComponents
        {
            public int[] LaneComponent;
            public int[] LaneCounts;
            public int Count;
        }

        /// <summary>
        ///     Weak components of the lane graph. Mirrors the original Main union-find exactly: an edge
        ///     is every successor relation, roots are lane ids, and components are numbered by lane count
        ///     descending (id 0 = largest), ties by ascending root id.
        /// </summary>
        private static LaneComponents BuildComponents(TrafficLaneGraph g)
        {
            var n = g.LaneCount;
            var parent = new int[n];
            for (var i = 0; i < n; i++) parent[i] = i;
            Func<int, int> find = null;
            find = x => parent[x] == x ? x : (parent[x] = find(parent[x]));
            for (var i = 0; i < n; i++)
                foreach (var s in g.Lanes[i].Successors)
                {
                    var a = find(i); var b = find(s.LaneId);
                    if (a != b) parent[b] = a;
                }

            var counts = new Dictionary<int, int>();
            for (var i = 0; i < n; i++)
            {
                var r = find(i);
                counts.TryGetValue(r, out var c);
                counts[r] = c + 1;
            }

            var roots = new List<int>(counts.Keys);
            roots.Sort((a, b) =>
            {
                var byCount = counts[b].CompareTo(counts[a]);
                return byCount != 0 ? byCount : a.CompareTo(b);
            });

            var rootToComponent = new Dictionary<int, int>();
            for (var c = 0; c < roots.Count; c++) rootToComponent[roots[c]] = c;

            var result = new LaneComponents
            {
                Count = roots.Count,
                LaneCounts = new int[roots.Count],
                LaneComponent = new int[n]
            };
            for (var c = 0; c < roots.Count; c++) result.LaneCounts[c] = counts[roots[c]];
            for (var i = 0; i < n; i++) result.LaneComponent[i] = rootToComponent[find(i)];
            return result;
        }

        private static void WriteLaneGraph(
            string path,
            int seed,
            TrafficLaneGraph g,
            LaneComponents comps,
            IReadOnlyList<RoadPolyline> roads)
        {
            var roadIds = new SortedSet<int>[comps.Count];
            for (var c = 0; c < comps.Count; c++) roadIds[c] = new SortedSet<int>();
            for (var i = 0; i < g.LaneCount; i++)
            {
                var roadIndex = g.Lanes[i].RoadIndex;
                if (roadIndex < 0 || roadIndex >= roads.Count) continue;
                roadIds[comps.LaneComponent[i]].Add(roads[roadIndex].id);
            }

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            using (var w = new StreamWriter(path))
            {
                w.Write("{\"seed\":" + seed.ToString(CultureInfo.InvariantCulture) +
                        ",\"laneCount\":" + g.LaneCount.ToString(CultureInfo.InvariantCulture) +
                        ",\"nodeCount\":" + g.NodeCount.ToString(CultureInfo.InvariantCulture) +
                        ",\"strandedLaneCount\":" + g.StrandedLaneCount.ToString(CultureInfo.InvariantCulture) +
                        ",\"components\":[");
                for (var c = 0; c < comps.Count; c++)
                {
                    if (c > 0) w.Write(",");
                    w.Write("{\"id\":" + c.ToString(CultureInfo.InvariantCulture) +
                            ",\"laneCount\":" + comps.LaneCounts[c].ToString(CultureInfo.InvariantCulture) +
                            ",\"roadIds\":[");
                    var first = true;
                    foreach (var roadId in roadIds[c])
                    {
                        if (!first) w.Write(",");
                        first = false;
                        w.Write(roadId.ToString(CultureInfo.InvariantCulture));
                    }
                    w.Write("]}");
                }
                w.Write("],\"lanes\":[");
                for (var i = 0; i < g.LaneCount; i++)
                {
                    var lane = g.Lanes[i];
                    var roadIndex = lane.RoadIndex;
                    var roadId = -1;
                    var roadClass = "Local";
                    if (roadIndex >= 0 && roadIndex < roads.Count)
                    {
                        roadId = roads[roadIndex].id;
                        roadClass = roads[roadIndex].roadClass.ToString();
                    }
                    var start = lane.Points.Length > 0 ? lane.Points[0] : Vector3.zero;
                    var end = lane.Points.Length > 0 ? lane.Points[lane.Points.Length - 1] : Vector3.zero;
                    if (i > 0) w.Write(",");
                    w.Write("{\"id\":" + i.ToString(CultureInfo.InvariantCulture) +
                            ",\"roadIndex\":" + roadIndex.ToString(CultureInfo.InvariantCulture) +
                            ",\"roadId\":" + roadId.ToString(CultureInfo.InvariantCulture) +
                            ",\"roadClass\":\"" + roadClass + "\"" +
                            ",\"direction\":" + lane.Direction.ToString(CultureInfo.InvariantCulture) +
                            ",\"component\":" + comps.LaneComponent[i].ToString(CultureInfo.InvariantCulture) +
                            ",\"lengthMeters\":" + Num(lane.Length) +
                            ",\"startXZ\":[" + Num(start.x) + "," + Num(start.z) + "]" +
                            ",\"endXZ\":[" + Num(end.x) + "," + Num(end.z) + "]" +
                            ",\"startNodeId\":" + lane.StartNodeId.ToString(CultureInfo.InvariantCulture) +
                            ",\"endNodeId\":" + lane.EndNodeId.ToString(CultureInfo.InvariantCulture) +
                            ",\"successorCount\":" + lane.Successors.Count.ToString(CultureInfo.InvariantCulture) + "}");
                }
                w.Write("],\"nodes\":[");
                for (var i = 0; i < g.NodeCount; i++)
                {
                    var node = g.Nodes[i];
                    if (i > 0) w.Write(",");
                    w.Write("{\"id\":" + node.Id.ToString(CultureInfo.InvariantCulture) +
                            ",\"x\":" + Num(node.Position.x) +
                            ",\"z\":" + Num(node.Position.z) +
                            ",\"degree\":" + node.Degree.ToString(CultureInfo.InvariantCulture) +
                            ",\"laneStarts\":[");
                    for (var k = 0; k < node.LaneStarts.Count; k++)
                    {
                        if (k > 0) w.Write(",");
                        w.Write(node.LaneStarts[k].ToString(CultureInfo.InvariantCulture));
                    }
                    w.Write("],\"laneEnds\":[");
                    for (var k = 0; k < node.LaneEnds.Count; k++)
                    {
                        if (k > 0) w.Write(",");
                        w.Write(node.LaneEnds[k].ToString(CultureInfo.InvariantCulture));
                    }
                    w.Write("]}");
                }
                w.Write("]}\n");
            }
            Console.WriteLine("graph dump=" + path);
        }

        /// <summary>Invariant JSON number rounded to 0.01, without trailing zeros.</summary>
        private static string Num(float value)
        {
            var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
            if (rounded == 0f) rounded = 0f;
            return rounded.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
