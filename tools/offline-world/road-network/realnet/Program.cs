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
                var roots = new Dictionary<int, int>();
                for (var i = 0; i < n; i++)
                {
                    var r = find(i);
                    roots.TryGetValue(r, out var c);
                    roots[r] = c + 1;
                }
                var largest = 0;
                foreach (var kv in roots) if (kv.Value > largest) largest = kv.Value;
                Console.WriteLine("graph lanes=" + n + " weak=" + roots.Count + " stranded=" + g.StrandedLaneCount +
                                  " largest_lane_pct=" + (n == 0 ? 0.0 : 100.0 * largest / n));
            }
            return 0;
        }
    }
}
