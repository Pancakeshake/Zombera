using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

// Optional coupled month: keep the existing traffic trace shape, add a separately loadable crowd trace
// whose 18 s capture is phase-shifted into each 24 s traffic clip. No viewer culling is applied here.
internal static partial class Program
{
    private static (int Day, int Hour)[] DefaultMonthSlots()
    {
        var slots = new List<(int, int)>(Days * 24 / HoursPerClip);
        for (var day = 1; day <= Days; day++)
        for (var hour = 0; hour < 24; hour += HoursPerClip)
            slots.Add((day, hour));
        return slots.ToArray();
    }

    private static float Mod(float value, float period)
    {
        if (period <= 0.0001f) return 0f;
        var result = value % period;
        return result < 0f ? result + period : result;
    }

    private static float ResolveCrowdPhase(int slotIndex, int sourceDuration, float phaseOverride)
    {
        if (!float.IsNaN(phaseOverride)) return Mod(phaseOverride, sourceDuration);
        var mismatch = ClipSeconds - sourceDuration;
        return Mod(slotIndex * mismatch, sourceDuration);
    }

    private static CrowdDay GetCrowdDay(JsonElement crowd, Dictionary<int, CrowdDay> cache, int day)
    {
        if (cache.TryGetValue(day, out var existing)) return existing;
        var (tracks, duration, minConcurrent) = ReadCrowdTracks(crowd, day);
        var result = new CrowdDay(tracks, duration, minConcurrent);
        cache.Add(day, result);
        return result;
    }

    private static void FillCoupledPeople(List<TrafficPerson> people, IReadOnlyList<CrowdTrack> tracks,
        float sourceSeconds)
    {
        people.Clear();
        for (var i = 0; i < tracks.Count; i++)
        {
            if (!tracks[i].TrySample(sourceSeconds, out var position, out var velocity, out _)) continue;
            people.Add(new TrafficPerson(position, velocity));
        }
    }

    private static CoupledCrowdClip BuildCoupledCrowdClip(int day, int hour, float phase, CrowdDay crowd)
    {
        var clip = new CoupledCrowdClip
        {
            Day = day,
            Hour = hour,
            Duration = ClipSeconds,
            PhaseSeconds = phase,
            SourceDurationSeconds = crowd.DurationSeconds,
            Tracks = new List<CoupledCrowdTrack>()
        };
        foreach (var track in crowd.Tracks)
        {
            var segmentIndex = 0;
            for (var offset = -phase; offset <= ClipSeconds; offset += crowd.DurationSeconds)
            {
                var start = MathF.Max(track.FirstTime, -offset);
                var end = MathF.Min(track.LastTime, ClipSeconds - offset);
                end = MathF.Min(end, crowd.DurationSeconds - 0.0001f);
                if (start > end) continue;
                var segment = new List<float[]>();
                AppendCrowdSample(segment, track, start, offset);
                foreach (var time in track.SampleTimes)
                    if (time > start && time < end)
                        AppendCrowdSample(segment, track, time, offset);
                if (end > start) AppendCrowdSample(segment, track, end, offset);
                AddCrowdSegment(clip, track.Id, segmentIndex++, segment);
            }
        }

        return clip;
    }

    private static void AppendCrowdSample(List<float[]> segment, CrowdTrack track, float time, float offset)
    {
        if (!track.TrySample(time, out var position, out var velocity, out var heading)) return;
        // The capture already carries yaw in radians; only 4-value captures need the old displacement fallback.
        var yaw = CrowdHeading.Resolve(heading, velocity.x, velocity.y, velocity.z);
        segment.Add(new[] { time + offset, position.x, position.y, position.z, yaw });
    }

    private static void AddCrowdSegment(CoupledCrowdClip clip, int sourceId, int segmentIndex,
        List<float[]> segment)
    {
        if (segment.Count == 0) return;
        clip.Tracks.Add(new CoupledCrowdTrack
        {
            Id = sourceId * 100 + segmentIndex,
            Samples = segment
        });
    }

    private static CoupledChecks CheckCoupledClips(List<TrafficClip> traffic, List<CoupledCrowdClip> crowd)
    {
        var result = new CoupledChecks { Clips = new List<CoupledClipCheck>(traffic.Count) };
        var summary = result.Summary;
        summary.Slots = traffic.Count;
        summary.SourceDurationSeconds = 18;
        summary.ClipDurationSeconds = ClipSeconds;
        summary.PhaseStepSeconds = 6;
        summary.MinCars = int.MaxValue;
        summary.MinPeople = int.MaxValue;
        summary.MinCombined = int.MaxValue;
        summary.MinPedestrianGap = float.PositiveInfinity;
        summary.MinCarGap = float.PositiveInfinity;
        for (var i = 0; i < traffic.Count; i++)
        {
            var check = CheckCoupledClip(traffic[i], crowd[i]);
            result.Clips.Add(check);
            summary.MinCars = Math.Min(summary.MinCars, check.MinCars);
            summary.MinPeople = Math.Min(summary.MinPeople, check.MinPeople);
            summary.MinCombined = Math.Min(summary.MinCombined, check.MinCombined);
            summary.PedestrianOverlapPairs += check.PedestrianOverlapPairs;
            summary.CarOverlapPairs += check.CarOverlapPairs;
            if (check.MinPedestrianGap < summary.MinPedestrianGap)
                summary.MinPedestrianGap = check.MinPedestrianGap;
            if (check.MinCarGap < summary.MinCarGap) summary.MinCarGap = check.MinCarGap;
            if (check.PedestrianOverlapPairs > 0) summary.ClipsWithPedestrianOverlap++;
            if (check.CarOverlapPairs > 0) summary.ClipsWithCarOverlap++;
        }

        if (float.IsPositiveInfinity(summary.MinPedestrianGap)) summary.MinPedestrianGap = 0f;
        if (float.IsPositiveInfinity(summary.MinCarGap)) summary.MinCarGap = 0f;
        summary.AllSlotsAtLeast100 = summary.MinCars >= 100 && summary.MinPeople >= 100;
        return result;
    }

    private static CoupledClipCheck CheckCoupledClip(TrafficClip traffic, CoupledCrowdClip crowd)
    {
        var check = new CoupledClipCheck
        {
            Day = traffic.Day,
            Hour = traffic.Hour,
            MinCars = int.MaxValue,
            MinPeople = int.MaxValue,
            MinCombined = int.MaxValue,
            MinPedestrianGap = float.PositiveInfinity,
            MinCarGap = float.PositiveInfinity
        };
        for (var tick = 0; tick <= ClipSeconds * TicksPerSecond; tick++)
        {
            var time = tick / (float)TicksPerSecond;
            var cars = ActiveCarsAt(traffic.Tracks, time);
            var people = ActivePeopleAt(crowd.Tracks, time);
            check.MinCars = Math.Min(check.MinCars, cars.Count);
            check.MinPeople = Math.Min(check.MinPeople, people.Count);
            check.MinCombined = Math.Min(check.MinCombined, cars.Count + people.Count);
            CheckPedestrians(cars, people, check);
            CheckCars(cars, check);
        }

        if (float.IsPositiveInfinity(check.MinPedestrianGap)) check.MinPedestrianGap = 0f;
        if (float.IsPositiveInfinity(check.MinCarGap)) check.MinCarGap = 0f;
        return check;
    }

    private static List<CarPose> ActiveCarsAt(List<ClipTrack> tracks, float time)
    {
        var cars = new List<CarPose>(tracks.Count);
        foreach (var track in tracks)
        {
            if (!TrySample(track.Samples, time, out var position, out var yaw)) continue;
            cars.Add(new CarPose(position, MathF.Sin(yaw), MathF.Cos(yaw)));
        }
        return cars;
    }

    private static List<Vector3> ActivePeopleAt(List<CoupledCrowdTrack> tracks, float time)
    {
        var people = new List<Vector3>(tracks.Count);
        foreach (var track in tracks)
        {
            if (TrySample(track.Samples, time, out var position, out _)) people.Add(position);
        }
        return people;
    }

    private static void CheckPedestrians(List<CarPose> cars, List<Vector3> people, CoupledClipCheck check)
    {
        foreach (var car in cars)
        foreach (var person in people)
        {
            if (MathF.Abs(person.y - car.Position.y) >= 1.5f) continue;
            var dx = person.x - car.Position.x;
            var dz = person.z - car.Position.z;
            var search = MathF.Max(check.MinPedestrianGap, PedestrianRadiusMeters) + 2.3f;
            if (dx * dx + dz * dz > search * search) continue;
            var forward = dx * car.Sin + dz * car.Cos;
            var right = dx * car.Cos - dz * car.Sin;
            var beyondLength = MathF.Max(0f, MathF.Abs(forward) - 2.1f);
            var beyondWidth = MathF.Max(0f, MathF.Abs(right) - 0.9f);
            var gap = MathF.Sqrt(beyondLength * beyondLength + beyondWidth * beyondWidth);
            if (gap < check.MinPedestrianGap) check.MinPedestrianGap = gap;
            if (gap <= 0.3f) check.PedestrianOverlapPairs++;
        }
    }

    private static void CheckCars(List<CarPose> cars, CoupledClipCheck check)
    {
        for (var a = 0; a < cars.Count; a++)
        for (var b = a + 1; b < cars.Count; b++)
        {
            var first = cars[a];
            var second = cars[b];
            var chassisA = new Chassis(first.Position.x, first.Position.y, first.Position.z,
                MathF.Atan2(first.Sin, first.Cos));
            var chassisB = new Chassis(second.Position.x, second.Position.y, second.Position.z,
                MathF.Atan2(second.Sin, second.Cos));
            var centreGap = Vector3.Distance(first.Position, second.Position);
            if (centreGap < check.MinCarGap) check.MinCarGap = centreGap;
            if (chassisA.Intersects(chassisB)) check.CarOverlapPairs++;
        }
    }

    private static bool TrySample(List<float[]> samples, float time, out Vector3 position, out float yaw)
    {
        position = default;
        yaw = 0f;
        if (samples == null || samples.Count == 0 || time < samples[0][0] || time > samples[^1][0])
            return false;
        var index = 0;
        while (index + 1 < samples.Count && samples[index + 1][0] <= time) index++;
        var a = samples[index];
        var b = index + 1 < samples.Count ? samples[index + 1] : a;
        var span = b[0] - a[0];
        var t = span > 0.00001f ? Mathf.Clamp01((time - a[0]) / span) : 0f;
        position = new Vector3(Mathf.Lerp(a[1], b[1], t), Mathf.Lerp(a[2], b[2], t),
            Mathf.Lerp(a[3], b[3], t));
        var angle = b[4] - a[4];
        yaw = a[4] + t * MathF.Atan2(MathF.Sin(angle), MathF.Cos(angle));
        return true;
    }

    private readonly struct CarPose
    {
        public CarPose(Vector3 position, float sin, float cos)
        {
            Position = position;
            Sin = sin;
            Cos = cos;
        }

        public Vector3 Position { get; }
        public float Sin { get; }
        public float Cos { get; }
    }

    private sealed class CrowdDay
    {
        public CrowdDay(List<CrowdTrack> tracks, int durationSeconds, int minConcurrent)
        {
            Tracks = tracks;
            DurationSeconds = durationSeconds;
            MinConcurrent = minConcurrent;
        }

        public List<CrowdTrack> Tracks { get; }
        public int DurationSeconds { get; }
        public int MinConcurrent { get; }
    }

    private sealed class CoupledCrowdTrack
    {
        public int Id { get; set; }
        public List<float[]> Samples { get; set; }
    }

    private sealed class CoupledCrowdClip
    {
        public int Day { get; set; }
        public int Hour { get; set; }
        public int Duration { get; set; }
        public float PhaseSeconds { get; set; }
        public int SourceDurationSeconds { get; set; }
        public List<CoupledCrowdTrack> Tracks { get; set; }
    }

    private sealed class CoupledCrowdOutput
    {
        public string Source { get; set; }
        public string Scenario { get; set; }
        public int Seed { get; set; }
        public int SiteIndex { get; set; }
        public string SceneSha256 { get; set; }
        public string RoadsSha256 { get; set; }
        public string TerrainSha256 { get; set; }
        public string CrowdSha256 { get; set; }
        public string PairSha256 { get; set; }
        public int SourceDurationSeconds { get; set; }
        public int ClipDurationSeconds { get; set; }
        public int PhaseStepSeconds { get; set; }
        public bool ScriptedCrossingDemo { get; set; }
        public List<CoupledCrowdClip> Clips { get; set; }
    }

    private sealed class CoupledSummary
    {
        public int Slots { get; set; }
        public int SourceDurationSeconds { get; set; }
        public int ClipDurationSeconds { get; set; }
        public int PhaseStepSeconds { get; set; }
        public int MinCars { get; set; }
        public int MinPeople { get; set; }
        public int MinCombined { get; set; }
        public long PedestrianOverlapPairs { get; set; }
        public int ClipsWithPedestrianOverlap { get; set; }
        public float MinPedestrianGap { get; set; }
        public long CarOverlapPairs { get; set; }
        public int ClipsWithCarOverlap { get; set; }
        public float MinCarGap { get; set; }
        public bool AllSlotsAtLeast100 { get; set; }
    }

    private sealed class CoupledClipCheck
    {
        public int Day { get; set; }
        public int Hour { get; set; }
        public int MinCars { get; set; }
        public int MinPeople { get; set; }
        public int MinCombined { get; set; }
        public long PedestrianOverlapPairs { get; set; }
        public float MinPedestrianGap { get; set; }
        public long CarOverlapPairs { get; set; }
        public float MinCarGap { get; set; }
    }

    private sealed class CoupledChecks
    {
        public CoupledSummary Summary { get; } = new();
        public List<CoupledClipCheck> Clips { get; set; }
    }
}
