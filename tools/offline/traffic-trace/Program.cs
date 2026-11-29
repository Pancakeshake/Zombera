using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

internal static partial class Program
{
    private const int TicksPerSecond = 30;
    private const int TicksPerSample = 3;
    private const int RuntimeSeconds = 42;

    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "people") return RunPeopleAdapter(args);
        if (args.Length < 2) return Usage();

        var month = false;
        string crowdPath = null;
        string crowdOutPath = null;
        (int Day, int Hour)[] slots = null;
        var phaseOverride = float.NaN;
        for (var i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--month": month = true; break;
                case "--crowd":
                    if (++i == args.Length) return Usage();
                    crowdPath = args[i];
                    break;
                case "--crowd-out":
                    if (++i == args.Length) return Usage();
                    crowdOutPath = args[i];
                    break;
                case "--slots":
                    if (++i == args.Length) return Usage();
                    slots = ParseSlots(args[i]);
                    break;
                case "--phase":
                    if (++i == args.Length) return Usage();
                    phaseOverride = float.Parse(args[i], CultureInfo.InvariantCulture);
                    break;
                default: return Usage();
            }
        }
        if (!month && args.Length > 2) return Usage();
        if ((crowdPath == null) != (crowdOutPath == null))
        {
            Console.Error.WriteLine("--crowd and --crowd-out must be supplied together.");
            return 2;
        }
        if (crowdPath != null && string.Equals(Path.GetFullPath(crowdPath), Path.GetFullPath(crowdOutPath),
                StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("--crowd-out must differ from the source crowd capture.");
            return 2;
        }

        var scenePath = Path.Combine(args[1], "scene.json");
        var meshPath = Path.Combine(args[1], "road-meshes.json");
        using var scene = JsonDocument.Parse(File.ReadAllBytes(scenePath));
        using var mesh = JsonDocument.Parse(File.ReadAllBytes(meshPath));
        var metadata = mesh.RootElement;
        VerifyHash(args[0], metadata, "roadsSha256");
        VerifyHash(scenePath, metadata, "sceneSha256");
        VerifyHash(Path.Combine(args[1], "terrain.bin"), metadata, "terrainSha256");
        var roadIds = metadata.GetProperty("roadIds").EnumerateArray().Select(id => id.GetInt32()).ToHashSet();
        var roads = ReadRoads(args[0], roadIds);
        var graph = TrafficLaneGraphBuilder.Build(roads, new TrafficLaneGraphSettings());
        var surface = new RoadSurface(metadata.GetProperty("meshes"));
        var seed = metadata.GetProperty("seed").GetInt32();
        if (month)
            return WriteMonth(scene.RootElement, metadata, roads, graph, surface, seed,
                crowdPath, crowdOutPath, slots, phaseOverride);

        var focus = ResolveFocus(scene.RootElement, graph);
        var trace = RunTrace(roads, graph, focus, surface, seed);
        var output = new
        {
            source = "TrafficSimulation • WorldBuilder road graph",
            seed,
            siteIndex = metadata.GetProperty("siteIndex").GetInt32(),
            sceneSha256 = metadata.GetProperty("sceneSha256").GetString(),
            roadsSha256 = metadata.GetProperty("roadsSha256").GetString(),
            terrainSha256 = metadata.GetProperty("terrainSha256").GetString(),
            carId = trace.CarId,
            samples = trace.Samples
        };
        Console.WriteLine(JsonSerializer.Serialize(output));
        Console.Error.WriteLine($"Seed {seed}: {roads.Count} roads, {graph.LaneCount} lanes. Car {trace.CarId}: {trace.Samples.Count} road-supported samples, {trace.Samples[^1][0]:F1} seconds, {trace.Distance:F1} m.");
        return 0;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: TrafficTrace <roads.json> <viewer dataset directory> [--month " +
                                "[--crowd <crowd.json> --crowd-out <crowd.json>] [--slots 2:12,7:12] " +
                                "[--phase <seconds>]]");
        return 2;
    }

    private static void VerifyHash(string path, JsonElement metadata, string property)
    {
        using var stream = File.OpenRead(path);
        var actual = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(actual, metadata.GetProperty(property).GetString(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Road mesh has a different {property} from {path}.");
    }

    private static List<RoadPolyline> ReadRoads(string path, HashSet<int> roadIds)
    {
        using var source = JsonDocument.Parse(File.ReadAllBytes(path));
        var roads = new List<RoadPolyline>(roadIds.Count);
        foreach (var road in source.RootElement.GetProperty("polylines").EnumerateArray())
        {
            var id = road.GetProperty("id").GetInt32();
            if (!roadIds.Remove(id)) continue;
            roads.Add(new RoadPolyline
            {
                id = id,
                roadClass = ReadRoadClass(road.GetProperty("roadClass")),
                widthMeters = road.GetProperty("widthMeters").GetSingle(),
                preserveWorldPath = road.GetProperty("preserveWorldPath").GetBoolean(),
                curvedMarkers = road.GetProperty("curvedMarkers").GetBoolean(),
                pointsXZ = road.GetProperty("pointsXZ").EnumerateArray()
                    .Select(point => new Vector2(point[0].GetSingle(), point[1].GetSingle())).ToList()
            });
        }
        if (roadIds.Count != 0) throw new InvalidDataException($"Missing road ids: {string.Join(", ", roadIds)}.");
        return roads;
    }

    private static RoadClass ReadRoadClass(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.Number
            ? (RoadClass)value.GetInt32()
            : Enum.Parse<RoadClass>(value.GetString(), ignoreCase: true);
    }

    private static Vector3 ResolveFocus(JsonElement scene, TrafficLaneGraph graph)
    {
        var rect = scene.GetProperty("pads")[0].GetProperty("rect");
        var centre = new Vector3(rect[0].GetSingle() + rect[2].GetSingle() / 2f, 0f,
            rect[1].GetSingle() + rect[3].GetSingle() / 2f);
        return graph.Nodes
            .Where(node => node.Degree >= 3)
            .MinBy(node => (node.Position - centre).sqrMagnitude)
            .Position;
    }

    private static Trace RunTrace(List<RoadPolyline> roads, TrafficLaneGraph graph, Vector3 focus, RoadSurface surface, int seed)
    {
        var settings = new TrafficSimulationSettings();
        var sim = new TrafficSimulation(graph, roads, settings, seed);
        var byCar = new Dictionary<int, Trace>();
        var traces = new List<Trace>();
        for (var tick = 0; tick <= RuntimeSeconds * TicksPerSecond; tick++)
        {
            sim.Step(1f / TicksPerSecond, focus, false, default, 0f);
            if (tick % TicksPerSample != 0) continue;
            foreach (var car in sim.Cars)
                RecordSample(sim, car, tick, surface, byCar, traces);
        }

        return traces.Where(trace => trace.Samples.Count >= 100 && trace.Distance >= 80f)
                   .OrderByDescending(trace => trace.Samples.Count)
                   .ThenByDescending(trace => trace.Distance)
                   .FirstOrDefault()
               ?? throw new InvalidDataException("Traffic produced no continuous ten-second road-supported drive.");
    }

    private static void RecordSample(TrafficSimulation sim, TrafficSimCar car, int tick,
        RoadSurface surface, Dictionary<int, Trace> byCar, List<Trace> traces)
    {
        var (position, tangent) = PresentationPose(sim, car);
        if (!surface.TryGetHeight(position.x, position.z, out var y))
        {
            byCar.Remove(car.Id);
            return;
        }
        if (!byCar.TryGetValue(car.Id, out var trace))
        {
            trace = new Trace(car.Id, tick);
            byCar.Add(car.Id, trace);
            traces.Add(trace);
        }

        trace.Add(tick, position, y, MathF.Atan2(tangent.x, tangent.z));
    }

    private sealed class Trace
    {
        private readonly int _startTick;
        private Vector3 _previous;

        public Trace(int carId, int startTick)
        {
            CarId = carId;
            _startTick = startTick;
        }

        public int CarId { get; }
        public float Distance { get; private set; }
        public List<float[]> Samples { get; } = new();

        public void Add(int tick, Vector3 position, float y, float heading)
        {
            if (Samples.Count != 0) Distance += (position - _previous).magnitude;
            _previous = position;
            Samples.Add(new[] { (tick - _startTick) / (float)TicksPerSecond, position.x, y, position.z, heading });
        }
    }
}
