using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

// Offline adapter: feed real seed-42 catalog crowd captures to the production TrafficSimulation through
// its existing TrafficSimulation.SetPeople / TrafficPeopleAhead seam. The simulation still owns every
// traffic rule; this file only parcels captured positions into the people list and measures the result.
internal static partial class Program
{
    private const int AdapterTicksPerSecond = 30;
    private const float PedestrianRadiusMeters = 0.3f;
    private const float AdapterCarHalfLength = 2.1f;
    private const float AdapterCarHalfWidth = 0.9f;

    private static int RunPeopleAdapter(string[] args)
    {
        if (args.Length < 4)
        {
            Console.Error.WriteLine("Usage: TrafficTrace people <roads.json> <dataset dir> <crowd.json> " +
                                    "[--slots 2:12,7:12] [--cars 116] [--warmup 30] [--seconds 18]");
            return 2;
        }

        var roadsPath = args[1];
        var dataset = args[2];
        var crowdPath = args[3];
        var slots = new[] { (Day: 2, Hour: 12), (Day: 7, Hour: 12) };
        var cars = 116;
        var warmup = 30;
        var seconds = 18;
        for (var i = 4; i < args.Length; i++)
        {
            var option = args[i];
            if (++i == args.Length) throw new ArgumentException($"Missing value for {option}.");
            switch (option)
            {
                case "--slots": slots = ParseSlots(args[i]); break;
                case "--cars": cars = int.Parse(args[i], CultureInfo.InvariantCulture); break;
                case "--warmup": warmup = int.Parse(args[i], CultureInfo.InvariantCulture); break;
                case "--seconds": seconds = int.Parse(args[i], CultureInfo.InvariantCulture); break;
                default: throw new ArgumentException($"Unknown people adapter option {option}.");
            }
        }
        if (cars is < 1 or > 174 || warmup < 0 || seconds < 1)
            throw new ArgumentOutOfRangeException(nameof(args), "Expected 1–174 cars, nonnegative warmup and positive duration.");

        var scenePath = Path.Combine(dataset, "scene.json");
        var meshPath = Path.Combine(dataset, "road-meshes.json");
        using var scene = JsonDocument.Parse(File.ReadAllBytes(scenePath));
        using var mesh = JsonDocument.Parse(File.ReadAllBytes(meshPath));
        using var crowd = JsonDocument.Parse(File.ReadAllBytes(crowdPath));
        var metadata = mesh.RootElement;
        VerifyHash(roadsPath, metadata, "roadsSha256");
        VerifyHash(scenePath, metadata, "sceneSha256");
        VerifyHash(Path.Combine(dataset, "terrain.bin"), metadata, "terrainSha256");
        VerifyCrowd(crowd.RootElement, metadata);

        var roadIds = metadata.GetProperty("roadIds").EnumerateArray().Select(id => id.GetInt32()).ToHashSet();
        var roads = ReadRoads(roadsPath, roadIds);
        var graph = TrafficLaneGraphBuilder.Build(roads, new TrafficLaneGraphSettings());
        var spawnIndex = new TrafficSpawnIndex(graph);
        var (focus, radius) = ResolveTrafficFocus(scene.RootElement);
        var seed = metadata.GetProperty("seed").GetInt32();
        var crowdHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(crowdPath)));

        var output = new AdapterOutput
        {
            Source = "production TrafficSimulation + seed-42 catalog crowd capture",
            Scenario = "Day-aligned clip-local replay; cars simulated by production rules, pedestrians from the published capture.",
            Seed = seed,
            SiteIndex = metadata.GetProperty("siteIndex").GetInt32(),
            RoadsSha256 = metadata.GetProperty("roadsSha256").GetString(),
            SceneSha256 = metadata.GetProperty("sceneSha256").GetString(),
            TerrainSha256 = metadata.GetProperty("terrainSha256").GetString(),
            CrowdSha256 = crowdHash,
            CarBudget = cars,
            WarmupSeconds = warmup,
            ClipSeconds = seconds
        };

        foreach (var slot in slots)
        {
            var (tracks, duration, minConcurrent) = ReadCrowdTracks(crowd.RootElement, slot.Day);
            if (seconds > duration)
                throw new ArgumentException($"Requested {seconds}s exceeds the {duration}s crowd clip for day {slot.Day}.");
            var slotOutput = new AdapterSlot
            {
                Day = slot.Day,
                Hour = slot.Hour,
                CrowdDay = slot.Day,
                CrowdDurationSeconds = duration,
                CrowdMinConcurrent = minConcurrent,
                CrowdTracks = tracks.Count,
                CarSeed = unchecked(seed + 104729 * ((slot.Day - 1) * 4 + slot.Hour / 6))
            };
            slotOutput.Baseline = RunAdapterSlot(roads, graph, spawnIndex, focus, radius, seed, slot.Day,
                slot.Hour, cars, warmup, seconds, tracks, peopleEnabled: false);
            slotOutput.Capture = RunAdapterSlot(roads, graph, spawnIndex, focus, radius, seed, slot.Day,
                slot.Hour, cars, warmup, seconds, tracks, peopleEnabled: true);
            slotOutput.Verify();
            output.Slots.Add(slotOutput);
        }

        Console.WriteLine(JsonSerializer.Serialize(output, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        }));
        return 0;
    }

    private static (int Day, int Hour)[] ParseSlots(string value)
    {
        var slots = new List<(int, int)>();
        foreach (var item in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split(':');
            if (parts.Length != 2) throw new FormatException($"slot '{item}' is not day:hour");
            var day = int.Parse(parts[0], CultureInfo.InvariantCulture);
            var hour = int.Parse(parts[1], CultureInfo.InvariantCulture);
            if (day < 1 || hour is not (0 or 6 or 12 or 18))
                throw new FormatException($"slot '{item}' requires a positive day and hour 0, 6, 12 or 18");
            slots.Add((day, hour));
        }

        if (slots.Count == 0) throw new FormatException("at least one slot is required");
        return slots.ToArray();
    }

    private static void VerifyCrowd(JsonElement crowd, JsonElement metadata)
    {
        if (crowd.GetProperty("seed").GetInt32() != metadata.GetProperty("seed").GetInt32())
            throw new InvalidDataException("crowd capture seed does not match the road/terrain dataset");
        if (crowd.GetProperty("siteIndex").GetInt32() != metadata.GetProperty("siteIndex").GetInt32())
            throw new InvalidDataException("crowd capture siteIndex does not match the road/terrain dataset");
        VerifyMetadataString(crowd, metadata, "roadsSha256");
        VerifyMetadataString(crowd, metadata, "sceneSha256");
        VerifyMetadataString(crowd, metadata, "terrainSha256");
    }

    private static void VerifyMetadataString(JsonElement source, JsonElement metadata, string property)
    {
        var expected = metadata.GetProperty(property).GetString();
        var actual = source.GetProperty(property).GetString();
        if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"crowd capture {property} does not match the road/terrain dataset");
    }

    private static (List<CrowdTrack> Tracks, int Duration, int MinConcurrent) ReadCrowdTracks(
        JsonElement crowd, int day)
    {
        var tracks = new List<CrowdTrack>();
        foreach (var clip in crowd.GetProperty("clips").EnumerateArray())
        {
            if (clip.GetProperty("day").GetInt32() != day) continue;

            var duration = clip.TryGetProperty("duration", out var durationElement)
                ? durationElement.GetInt32()
                : 18;
            var minConcurrent = clip.TryGetProperty("minConcurrent", out var concurrentElement)
                ? concurrentElement.GetInt32()
                : 0;
            foreach (var track in clip.GetProperty("tracks").EnumerateArray())
            {
                var samples = track.GetProperty("samples");
                var times = new List<float>(samples.GetArrayLength());
                var xs = new List<float>(samples.GetArrayLength());
                var ys = new List<float>(samples.GetArrayLength());
                var zs = new List<float>(samples.GetArrayLength());
                var headings = new List<float>(samples.GetArrayLength());
                foreach (var sample in samples.EnumerateArray())
                {
                    // Capture layout: [clip-local seconds, x, terrain y, z, heading?]; old captures have four values.
                    if (sample.GetArrayLength() < 4)
                        throw new InvalidDataException("Crowd samples require time and XYZ.");
                    var time = sample[0].GetSingle();
                    if (times.Count > 0 && time <= times[^1])
                        throw new InvalidDataException($"crowd track {track.GetProperty("id").GetInt32()} samples are not time ordered");
                    times.Add(time);
                    xs.Add(sample[1].GetSingle());
                    ys.Add(sample[2].GetSingle());
                    zs.Add(sample[3].GetSingle());
                    headings.Add(sample.GetArrayLength() >= 5 ? sample[4].GetSingle() : float.NaN);
                }

                if (times.Count == 0) continue;
                tracks.Add(new CrowdTrack(tracks.Count, times.ToArray(),
                    xs.ToArray(), ys.ToArray(), zs.ToArray(), headings.ToArray()));
            }

            if (tracks.Count == 0)
                throw new InvalidDataException($"crowd capture day {day} has no tracks");
            return (tracks, duration, minConcurrent);
        }

        throw new InvalidDataException($"crowd capture has no clip for day {day}");
    }

    private static SlotMetrics RunAdapterSlot(
        List<RoadPolyline> roads, TrafficLaneGraph graph, TrafficSpawnIndex spawnIndex,
        Vector3 focus, float radius, int seed, int day, int hour, int cars, int warmupSeconds,
        int clipSeconds, IReadOnlyList<CrowdTrack> crowdTracks, bool peopleEnabled)
    {
        var settings = AdapterSettings(radius, peopleEnabled);
        var randomSeed = unchecked(seed + 104729 * ((day - 1) * 4 + hour / 6));
        var sim = new TrafficSimulation(graph, roads, settings, randomSeed, spawnIndex,
            settings.MaxActiveCars);
        sim.DesiredCount = Mathf.Clamp(cars, 1, settings.MaxActiveCars);
        var people = new List<TrafficPerson>(crowdTracks.Count);
        var personIds = new List<int>(crowdTracks.Count);
        var metrics = new SlotMetrics();
        var waits = new Dictionary<int, PersonWait>();
        var overlaps = new OverlapState();

        for (var tick = -warmupSeconds * AdapterTicksPerSecond;
             tick <= clipSeconds * AdapterTicksPerSecond; tick++)
        {
            if (tick >= 0)
            {
                FillPeople(people, personIds, crowdTracks, tick / (float)AdapterTicksPerSecond);
                if (peopleEnabled) sim.SetPeople(people.Count > 0 ? people : null);
            }

            sim.Step(1f / AdapterTicksPerSecond, focus, false, default, 0f);
            if (tick < 0) continue;
            MeasureAdapterTick(sim, people, personIds, metrics, waits, overlaps, tick);
        }

        metrics.Finish(sim);
        return metrics;
    }

    private static TrafficSimulationSettings AdapterSettings(float radius, bool peopleEnabled)
    {
        return new TrafficSimulationSettings
        {
            MaxActiveCars = 174,
            SpawnIntervalSeconds = 0.065f,
            SpawnRingInnerMeters = 0f,
            SpawnRingOuterMeters = radius,
            DespawnSoftRadiusMeters = radius,
            DespawnHardRadiusMeters = radius + 100f,
            Motion = new TrafficMotionSettings
            {
                CornerRoundingHalfWindowMeters = 5f,
                MaxHeadingRateDegreesPerSecond = 30f,
                MaxPoseYawRateDegreesPerSecond = 90f,
                PeopleCorridorHalfWidthMeters = peopleEnabled ? 1.5f : 0f
            }
        };
    }

    private static void FillPeople(List<TrafficPerson> people, List<int> personIds,
        IReadOnlyList<CrowdTrack> tracks, float clipSeconds)
    {
        people.Clear();
        personIds.Clear();
        for (var i = 0; i < tracks.Count; i++)
        {
            if (!tracks[i].TrySample(clipSeconds, out var position, out var velocity, out _)) continue;
            people.Add(new TrafficPerson(position, velocity));
            personIds.Add(tracks[i].Id);
        }
    }

    private sealed class CrowdTrack
    {
        public CrowdTrack(int id, float[] times, float[] xs, float[] ys, float[] zs, float[] headings)
        {
            Id = id;
            Times = times;
            Xs = xs;
            Ys = ys;
            Zs = zs;
            Headings = headings;
        }

        public int Id { get; }
        public float FirstTime => Times[0];
        public float LastTime => Times[^1];
        public IReadOnlyList<float> SampleTimes => Times;
        private float[] Times { get; }
        private float[] Xs { get; }
        private float[] Ys { get; }
        private float[] Zs { get; }
        private float[] Headings { get; }

        public bool TrySample(float time, out Vector3 position, out Vector3 velocity, out float heading)
        {
            position = default;
            velocity = default;
            heading = float.NaN;
            if (time < Times[0] || time > Times[^1]) return false;
            if (Times.Length == 1)
            {
                position = new Vector3(Xs[0], Ys[0], Zs[0]);
                heading = Headings[0];
                return true;
            }

            var low = 0;
            var high = Times.Length - 1;
            while (low < high)
            {
                var middle = (low + high + 1) / 2;
                if (Times[middle] <= time) low = middle;
                else high = middle - 1;
            }

            var current = low;
            var start = new Vector3(Xs[current], Ys[current], Zs[current]);
            position = start;
            heading = Headings[current];
            if (current >= Times.Length - 1) return true;
            var span = Times[current + 1] - Times[current];
            if (span <= 0.0001f) return true;
            var fraction = Mathf.Clamp01((time - Times[current]) / span);
            var next = new Vector3(Xs[current + 1], Ys[current + 1], Zs[current + 1]);
            position = Vector3.Lerp(position, next, fraction);
            velocity = (next - start) / span;
            heading = float.IsFinite(heading) && float.IsFinite(Headings[current + 1])
                ? CrowdHeading.Interpolate(heading, Headings[current + 1], fraction)
                : float.NaN;
            return true;
        }
    }

}
