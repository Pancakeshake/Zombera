using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using UnityEngine;
using Zombera.World.Traffic;

// Metrics half of the offline people adapter. Read-only over the production simulation: no rule is
// duplicated here, only overlap/waits/concurrency accounting.
internal static partial class Program
{
    private static void MeasureAdapterTick(TrafficSimulation sim, List<TrafficPerson> people,
        List<int> personIds, SlotMetrics metrics, Dictionary<int, PersonWait> waits,
        OverlapState overlaps, int tick)
    {
        var cars = sim.Cars;
        metrics.Ticks++;
        metrics.CarTicks += cars.Count;
        metrics.PersonTicks += people.Count;
        metrics.SumCars += cars.Count;
        metrics.SumPeople += people.Count;
        metrics.MinCars = metrics.Ticks == 1 ? cars.Count : Math.Min(metrics.MinCars, cars.Count);
        metrics.MinPeople = metrics.Ticks == 1 ? people.Count : Math.Min(metrics.MinPeople, people.Count);
        var combined = cars.Count + people.Count;
        metrics.MinCombined = metrics.Ticks == 1 ? combined : Math.Min(metrics.MinCombined, combined);

        overlaps.Active.Clear();
        var pedOverlapsThisTick = 0;
        var personStopsThisTick = 0;
        var junctionWaitsThisTick = 0;
        for (var c = 0; c < cars.Count; c++)
        {
            var car = cars[c];
            metrics.SumSpeed += car.Kinematics.Speed;
            if (car.State == TrafficMotionState.WaitingAtJunction)
            {
                metrics.WaitingAtJunctionTicks++;
                junctionWaitsThisTick++;
            }
            if (car.State == TrafficMotionState.StoppedForPerson && car.Kinematics.Speed <= 0.05f)
            {
                metrics.StoppedForPersonTicks++;
                personStopsThisTick++;
                if (!waits.TryGetValue(car.Id, out var wait))
                {
                    wait = new PersonWait();
                    waits[car.Id] = wait;
                }

                wait.Seconds += 1f / AdapterTicksPerSecond;
                if (wait.Seconds > metrics.MaxPersonWaitSeconds) metrics.MaxPersonWaitSeconds = wait.Seconds;
                if (!wait.Counted && wait.Seconds >= 1f)
                {
                    wait.Counted = true;
                    metrics.StoppedForPersonEpisodes++;
                }
            }
            else if (waits.TryGetValue(car.Id, out var reset))
            {
                reset.Seconds = 0f;
                reset.Counted = false;
            }

            for (var p = 0; p < people.Count; p++)
            {
                var distance = DistanceToCar(car.Position, car.Tangent, people[p].Position);
                if (distance < metrics.MinPedCarDistance) metrics.MinPedCarDistance = distance;
                if (distance > PedestrianRadiusMeters) continue;
                metrics.PedCarOverlapTicks++;
                pedOverlapsThisTick++;
                var key = ((long)car.Id << 32) ^ (uint)personIds[p];
                overlaps.Active.Add(key);
                if (!overlaps.Previous.Contains(key)) metrics.PedCarOverlapEpisodes++;
            }

            for (var other = c + 1; other < cars.Count; other++)
            {
                var a = new Chassis(car.Position.x, car.Position.y, car.Position.z,
                    Mathf.Atan2(car.Tangent.x, car.Tangent.z));
                var b = new Chassis(cars[other].Position.x, cars[other].Position.y,
                    cars[other].Position.z, Mathf.Atan2(cars[other].Tangent.x, cars[other].Tangent.z));
                if (!a.Intersects(b)) continue;
                metrics.CarCarOverlapTicks++;
                var centreDistance = Vector3.Distance(car.Position, cars[other].Position);
                if (centreDistance < metrics.MinCarCarDistance) metrics.MinCarCarDistance = centreDistance;
            }
        }

        // Compare next tick against this tick's pairs.
        (overlaps.Previous, overlaps.Active) = (overlaps.Active, overlaps.Previous);

        if (tick % AdapterTicksPerSecond == 0)
        {
            metrics.Seconds.Add(new SecondSample
            {
                Second = tick / AdapterTicksPerSecond,
                Cars = cars.Count,
                People = people.Count,
                PedCarOverlaps = metrics.SecondPedOverlaps,
                PersonStops = metrics.SecondPersonStops,
                JunctionWaits = metrics.SecondJunctionWaits
            });
            metrics.SecondPedOverlaps = 0;
            metrics.SecondPersonStops = 0;
            metrics.SecondJunctionWaits = 0;
        }

        metrics.SecondPedOverlaps += pedOverlapsThisTick;
        metrics.SecondPersonStops += personStopsThisTick;
        metrics.SecondJunctionWaits += junctionWaitsThisTick;
    }

    private static float DistanceToCar(Vector3 carPosition, Vector3 tangent, Vector3 person)
    {
        if (MathF.Abs(person.y - carPosition.y) >= 1.5f) return float.PositiveInfinity;
        var yaw = MathF.Atan2(tangent.x, tangent.z);
        var sin = MathF.Sin(yaw);
        var cos = MathF.Cos(yaw);
        var dx = person.x - carPosition.x;
        var dz = person.z - carPosition.z;
        var forward = dx * sin + dz * cos;
        var right = dx * cos - dz * sin;
        var beyondLength = MathF.Max(0f, MathF.Abs(forward) - AdapterCarHalfLength);
        var beyondWidth = MathF.Max(0f, MathF.Abs(right) - AdapterCarHalfWidth);
        return MathF.Sqrt(beyondLength * beyondLength + beyondWidth * beyondWidth);
    }

    private sealed class PersonWait
    {
        public float Seconds;
        public bool Counted;
    }

    private sealed class OverlapState
    {
        public HashSet<long> Active { get; set; } = new();
        public HashSet<long> Previous { get; set; } = new();
    }

    private sealed class SecondSample
    {
        public int Second { get; set; }
        public int Cars { get; set; }
        public int People { get; set; }
        public long PedCarOverlaps { get; set; }
        public long PersonStops { get; set; }
        public long JunctionWaits { get; set; }
    }

    private sealed class SlotMetrics
    {
        public int Ticks { get; set; }
        public long CarTicks { get; set; }
        public long PersonTicks { get; set; }
        public double SumCars { get; set; }
        public double SumPeople { get; set; }
        public double SumSpeed { get; set; }
        public int MinCars { get; set; }
        public int MinPeople { get; set; }
        public int MinCombined { get; set; }
        public long PedCarOverlapTicks { get; set; }
        public int PedCarOverlapEpisodes { get; set; }
        public float MinPedCarDistance { get; set; } = float.PositiveInfinity;
        public long CarCarOverlapTicks { get; set; }
        public float MinCarCarDistance { get; set; } = float.PositiveInfinity;
        public long StoppedForPersonTicks { get; set; }
        public int StoppedForPersonEpisodes { get; set; }
        public float MaxPersonWaitSeconds { get; set; }
        public long WaitingAtJunctionTicks { get; set; }
        public double MeanSpeed { get; set; }
        public double MeanCars { get; set; }
        public double MeanPeople { get; set; }
        public int Honks { get; set; }
        public int UTurnTotal { get; set; }
        public int ReservationTimeouts { get; set; }
        public int DeadEndRecycles { get; set; }
        public List<SecondSample> Seconds { get; } = new();

        [JsonIgnore] public int SecondPedOverlaps { get; set; }
        [JsonIgnore] public int SecondPersonStops { get; set; }
        [JsonIgnore] public int SecondJunctionWaits { get; set; }

        public void Finish(TrafficSimulation sim)
        {
            MeanSpeed = CarTicks > 0 ? SumSpeed / CarTicks : 0;
            MeanCars = Ticks > 0 ? SumCars / Ticks : 0;
            MeanPeople = Ticks > 0 ? SumPeople / Ticks : 0;
            if (float.IsPositiveInfinity(MinPedCarDistance)) MinPedCarDistance = 0f;
            if (float.IsPositiveInfinity(MinCarCarDistance)) MinCarCarDistance = 0f;
            Honks = sim.HonkTotal;
            UTurnTotal = sim.UTurnTotal;
            ReservationTimeouts = sim.ReservationTimeouts;
            DeadEndRecycles = sim.DeadEndRecycles;
        }
    }

    private sealed class AdapterSlot
    {
        public int Day { get; set; }
        public int Hour { get; set; }
        public int CrowdDay { get; set; }
        public int CrowdDurationSeconds { get; set; }
        public int CrowdMinConcurrent { get; set; }
        public int CrowdTracks { get; set; }
        public int CarSeed { get; set; }
        public SlotMetrics Baseline { get; set; }
        public SlotMetrics Capture { get; set; }
        public bool CarsAtLeast100 { get; set; }
        public bool PeopleAtLeast100 { get; set; }
        public bool CombinedAtLeast100 { get; set; }
        public bool CrossLayerOverlap { get; set; }
        public bool PersonWaits { get; set; }

        public void Verify()
        {
            CarsAtLeast100 = Capture.MinCars >= 100;
            PeopleAtLeast100 = Capture.MinPeople >= 100;
            CombinedAtLeast100 = Capture.MinCombined >= 100;
            CrossLayerOverlap = Capture.PedCarOverlapTicks > 0;
            PersonWaits = Capture.StoppedForPersonTicks > 0;
        }
    }

    private sealed class AdapterOutput
    {
        public string Source { get; set; }
        public string Scenario { get; set; }
        public int Seed { get; set; }
        public int SiteIndex { get; set; }
        public string RoadsSha256 { get; set; }
        public string SceneSha256 { get; set; }
        public string TerrainSha256 { get; set; }
        public string CrowdSha256 { get; set; }
        public int CarBudget { get; set; }
        public int WarmupSeconds { get; set; }
        public int ClipSeconds { get; set; }
        public List<AdapterSlot> Slots { get; } = new();
    }
}
