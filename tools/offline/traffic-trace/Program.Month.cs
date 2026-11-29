using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

// Captures short, deterministic ambient-traffic sessions throughout a viewer month.
internal static partial class Program
{
    private const int Days = 30;
    private const int HoursPerClip = 6;
    private const int WarmupSeconds = 30;
    private const int ClipSeconds = 24;
    private const int ClipSampleTicks = 12;
    private const int MinimumSamples = 16;
    private const int TargetVisibleCars = 116;

    private static int WriteMonth(JsonElement scene, JsonElement metadata, List<RoadPolyline> roads,
        TrafficLaneGraph graph, RoadSurface surface, int seed, string crowdPath, string crowdOutPath,
        (int Day, int Hour)[] slots, float phaseOverride)
    {
        var (focus, radius) = ResolveTrafficFocus(scene);
        var settings = new TrafficSimulationSettings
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
                MaxPoseYawRateDegreesPerSecond = 90f
            }
        };
        var coupled = crowdPath != null;
        if (coupled)
        {
            // The standalone replay keeps the historical corridor-off behavior.
            settings.Motion.PeopleCorridorHalfWidthMeters = 1.5f;
        }

        using var crowd = coupled ? JsonDocument.Parse(File.ReadAllBytes(crowdPath)) : null;
        if (coupled) VerifyCrowd(crowd.RootElement, metadata);
        var crowdHash = coupled ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(crowdPath))) : null;
        var crowdDays = new Dictionary<int, CrowdDay>();
        var crowdClips = new List<CoupledCrowdClip>();
        var spawnIndex = new TrafficSpawnIndex(graph);
        var clips = new List<TrafficClip>();
        var selected = slots ?? DefaultMonthSlots();
        foreach (var slot in selected)
        {
            var slotIndex = (slot.Day - 1) * 4 + slot.Hour / 6;
            var randomSeed = unchecked(seed + 104729 * slotIndex);
            var day = coupled ? GetCrowdDay(crowd.RootElement, crowdDays, slot.Day) : null;
            var phase = coupled ? ResolveCrowdPhase(slotIndex, day.DurationSeconds, phaseOverride) : 0f;
            var sim = new TrafficSimulation(graph, roads, settings, randomSeed, spawnIndex,
                settings.MaxActiveCars);
            var candidates = CaptureTraffic(sim, surface, focus, day?.Tracks, phase,
                day?.DurationSeconds ?? 18f);
            var tracks = SelectClearTraffic(candidates, surface, out var minimum);
            if (minimum < 100)
                throw new InvalidDataException($"Only {minimum} clear cars on Day {slot.Day} at {slot.Hour:00}:00 ({candidates.Count} candidates).");
            clips.Add(new TrafficClip(slot.Day, slot.Hour, ClipSeconds, tracks));
            if (coupled)
                crowdClips.Add(BuildCoupledCrowdClip(slot.Day, slot.Hour, phase, day));
            Console.Error.WriteLine($"Day {slot.Day} {slot.Hour:00}:00: {minimum} minimum active, " +
                                    $"{tracks.Count} tracks, {candidates.Count} candidates" +
                                    (coupled ? $", crowd {crowdClips[^1].Tracks.Count} tracks phase {phase:F1}s." : "."));
        }

        CoupledChecks checks = null;
        string pairHash = null;
        if (coupled)
        {
            checks = CheckCoupledClips(clips, crowdClips);
            // Exact pair identity: raw crowd SHA alone cannot separate two exports of the same source.
            pairHash = OutputPairHash(clips, crowdClips);
            var crowdOutput = new CoupledCrowdOutput
            {
                Source = "Production ambient crowd capture · phase-aligned to TrafficSimulation month clips",
                Scenario = selected.Length == 1
                    ? "Separate scripted crossing demonstration; captured pedestrians, not ongoing city combat."
                    : "30 days x 4 slots. 18 s ambient crowd capture repeated into 24 s traffic clips; " +
                      "phase advances by the 6 s period mismatch per slot. All pedestrians retained.",
                Seed = seed,
                SiteIndex = metadata.GetProperty("siteIndex").GetInt32(),
                SceneSha256 = metadata.GetProperty("sceneSha256").GetString(),
                RoadsSha256 = metadata.GetProperty("roadsSha256").GetString(),
                TerrainSha256 = metadata.GetProperty("terrainSha256").GetString(),
                CrowdSha256 = crowdHash,
                PairSha256 = pairHash,
                SourceDurationSeconds = 18,
                ClipDurationSeconds = ClipSeconds,
                PhaseStepSeconds = 6,
                ScriptedCrossingDemo = selected.Length == 1,
                Clips = crowdClips
            };
            var directory = Path.GetDirectoryName(crowdOutPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(crowdOutPath, JsonSerializer.Serialize(crowdOutput,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        }

        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        if (coupled)
        {
            var coupledOutput = new
            {
                source = "TrafficSimulation · WorldBuilder road graph + catalog ambient crowd",
                scenario = "City-wide traffic using production people yielding and phase-aligned crowd clips.",
                seed,
                siteIndex = metadata.GetProperty("siteIndex").GetInt32(),
                sceneSha256 = metadata.GetProperty("sceneSha256").GetString(),
                roadsSha256 = metadata.GetProperty("roadsSha256").GetString(),
                terrainSha256 = metadata.GetProperty("terrainSha256").GetString(),
                coupled = true,
                crowdSha256 = crowdHash,
                pairSha256 = pairHash,
                coupling = checks,
                clips
            };
            Console.WriteLine(JsonSerializer.Serialize(coupledOutput, options));
        }
        else
        {
            var output = new
            {
                source = "TrafficSimulation · WorldBuilder road graph",
                scenario = "City-wide traffic simulation with preview spawn budget and outbreak progress held at zero. Independent clips at six-hour intervals.",
                seed,
                siteIndex = metadata.GetProperty("siteIndex").GetInt32(),
                sceneSha256 = metadata.GetProperty("sceneSha256").GetString(),
                roadsSha256 = metadata.GetProperty("roadsSha256").GetString(),
                terrainSha256 = metadata.GetProperty("terrainSha256").GetString(),
                clips
            };
            Console.WriteLine(JsonSerializer.Serialize(output, options));
        }

        Console.Error.WriteLine($"Seed {seed}: {roads.Count} roads, {graph.LaneCount} lanes, {clips.Count} clips" +
                                (coupled ? $", coupled checks: {checks.Summary.PedestrianOverlapPairs} ped-car pair-samples, " +
                                           $"min combined {checks.Summary.MinCombined}." : "."));
        return 0;
    }

    private static (Vector3 Focus, float Radius) ResolveTrafficFocus(JsonElement scene)
    {
        var rect = scene.GetProperty("pads")[0].GetProperty("rect");
        var halfWidth = rect[2].GetSingle() / 2f;
        var halfDepth = rect[3].GetSingle() / 2f;
        var focus = new Vector3(rect[0].GetSingle() + halfWidth, 0f, rect[1].GetSingle() + halfDepth);
        return (focus, MathF.Sqrt(halfWidth * halfWidth + halfDepth * halfDepth));
    }

    private static List<ClipTrack> CaptureTraffic(TrafficSimulation sim, RoadSurface surface, Vector3 focus,
        IReadOnlyList<CrowdTrack> crowdTracks = null, float phase = 0f, float sourceDuration = 18f)
    {
        var activeTracks = new Dictionary<int, ClipTrack>();
        var captured = new List<ClipTrack>();
        var people = crowdTracks == null ? null : new List<TrafficPerson>(crowdTracks.Count);
        for (var tick = -WarmupSeconds * TicksPerSecond; tick <= ClipSeconds * TicksPerSecond; tick++)
        {
            if (people != null)
            {
                FillCoupledPeople(people, crowdTracks,
                    Mod(tick / (float)TicksPerSecond + phase, sourceDuration));
                sim.SetPeople(people.Count > 0 ? people : null);
            }

            sim.Step(1f / TicksPerSecond, focus, false, default, 0f);
            if (tick < 0 || tick % ClipSampleTicks != 0) continue;
            foreach (var car in sim.Cars)
                CapturePose(sim, car, tick, surface, activeTracks, captured);
        }
        return captured.Where(track => track.Samples.Count >= MinimumSamples).ToList();
    }

    private static void CapturePose(TrafficSimulation sim, TrafficSimCar car, int tick,
        RoadSurface surface, Dictionary<int, ClipTrack> activeTracks, List<ClipTrack> captured)
    {
        var (position, tangent) = PresentationPose(sim, car);
        var yaw = MathF.Atan2(tangent.x, tangent.z);
        if (!TryRoadPose(surface, position.x, position.z, yaw, out var height, out var pitch, out var roll))
        {
            activeTracks.Remove(car.Id);
            return;
        }
        if (!activeTracks.TryGetValue(car.Id, out var track))
        {
            track = new ClipTrack(car.Id, new List<float[]>());
            activeTracks.Add(car.Id, track);
            captured.Add(track);
        }
        track.Samples.Add(new[] { tick / (float)TicksPerSecond, MathF.Round(position.x, 3),
            MathF.Round(height, 3), MathF.Round(position.z, 3),
            MathF.Round(yaw, 4), MathF.Round(pitch, 4), MathF.Round(roll, 4) });
    }

    /// <summary>The single presentation pose seam Unity also reads; gameplay stays on car.Position.</summary>
    private static (Vector3 Position, Vector3 Tangent) PresentationPose(TrafficSimulation sim,
        TrafficSimCar car)
    {
        sim.GetPresentationPose(car, out var position, out var tangent);
        return (position, tangent);
    }

    private static string OutputPairHash(List<TrafficClip> traffic, List<CoupledCrowdClip> crowd)
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { traffic, crowd }, options);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private sealed record TrafficClip(int Day, int Hour, int Duration, List<ClipTrack> Tracks);
    private sealed record ClipTrack(int CarId, List<float[]> Samples);
}
